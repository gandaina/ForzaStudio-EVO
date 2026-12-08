namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.IO.Compression;
    using System.Security.Cryptography;
    using System.Text;
    using System.Text.RegularExpressions;
    using System.Threading;

    // Savegame of FM2, FM3, FM4, FH1 and FH2 as Xenia keeps it: plain files in
    // content\<profile XUID>\<title id>\00000001\ForzaProfile\ (no STFS package, nothing to resign).
    //   ForzaProfile     the profile: credits, the car in use (CareerCar), ...
    //   PlayerDatabase   the garage: an SQLite database, deflate-compressed in blocks.
    // Both are AES-CBC encrypted and HMAC signed (SHA1 FM2/FM3, SHA256 FM4/FH1/FH2); the keys are the game's, mixed with
    // the 8 bytes of the profile XUID. FM3 and later wrap the data in a "cmss" header inside a fixed-size file; FM2 has no
    // header. Ported 2026-12-08 from the user's own Python editor (savecore.py, stockcar.py, slotmove.py, formats.json):
    // the backups (<profile>\Backup-Forza-Editor\<game>\<time>) and the slot-move journal (spostamento.pending) are the
    // Python tool's, so each tool recovers what the other left half done.
    public sealed class SaveContainer
    {
        // game -> AES key, HMAC key (profile); AES key, rotation, step and HMAC key, rotation, step (garage). formats.json.
        private sealed class Keys
        {
            public string Aes, Mac, GarageAes, GarageMac;
            public int GarageAesRotation, GarageAesStep, GarageMacRotation, GarageMacStep;
        }

        private static readonly Dictionary<string, Keys> Formats = new Dictionary<string, Keys>
        {
            { "FM2", new Keys { Aes = "1e22866211760b113054097c1ebc59eb", Mac = "7ae7107e39cf3fff1d33876273698fdf",
                GarageAes = "247ebdeab1d11151859dc0c8d202fa86", GarageAesRotation = 3, GarageAesStep = 0,
                GarageMac = "ce8ece2798e95e26f8a79ed2a1f0e500", GarageMacRotation = 2, GarageMacStep = 0 } },
            { "FM3", new Keys { Aes = "2750379d348c47ae095aa3c471b12ed4", Mac = "8ff654fc40646a75688deee89e245858",
                GarageAes = "2fb614ef196f8a449235b79de6648ce9", GarageAesRotation = 3, GarageAesStep = 0,
                GarageMac = "ecf6ae8a8116f5a8fdbd1ffa651b1270", GarageMacRotation = 2, GarageMacStep = 0 } },
            { "FM4", new Keys { Aes = "b4eb7fb9a9ac0592ab8e42abcc61d0c0", Mac = "82f41a4f034565012f739c4d8e63a91fb92b9d4ee1119147d43cc6883fc7fc70",
                GarageAes = "ba240e38e9fdb3c10d3a7f7901cdada4", GarageAesRotation = 3, GarageAesStep = 0,
                GarageMac = "b60f93913c1c57112521600c6efb73b93136b3f8a5b16f567f0f3460d5161a6f", GarageMacRotation = 2, GarageMacStep = 0 } },
            { "FH1", new Keys { Aes = "20756e61626c6520746f20636f6e6e65", Mac = "44756520746f20636f6e666c696374696e67204e41542073657474696e67732c",
                GarageAes = "20617420746869732074696d652e0044", GarageAesRotation = 3, GarageAesStep = 2,
                GarageMac = "637420746f20746865206f7468657220706c61796572277320636f6e736f6c65", GarageMacRotation = 7, GarageMacStep = 2 } },
            { "FH2", new Keys { Aes = "20756e61626c6520746f20636f6e6e65", Mac = "706c61796572277320636f6e736f6c6520617420746869732074696d652e0044",
                GarageAes = "20617420746869732074696d652e0044", GarageAesRotation = 3, GarageAesStep = 2,
                GarageMac = "637420746f20746865206f7468657220706c61796572277320636f6e736f6c65", GarageMacRotation = 7, GarageMacStep = 2 } },
        };

        private readonly string game;
        private readonly string xuid;
        private readonly bool garage;
        private readonly byte[] aes;
        private readonly byte[] mac;
        private readonly int start;
        private readonly bool sha1;
        private readonly byte[] iv;
        private readonly byte[] padding;

        public readonly byte[] Raw;
        public readonly byte[] Body;

        // xuid: the profile folder's name (16 hex digits). garage: PlayerDatabase, else ForzaProfile.
        public SaveContainer(string game, string xuid, byte[] raw, bool garage)
        {
            this.game = game;
            this.xuid = xuid;
            this.garage = garage;
            this.Raw = raw;
            byte[] owner = Hex(xuid);
            SaveGame.Require(owner != null && owner.Length == 8, "Pick Xenia's profile folder (16 hex digits, e.g. E0300000446B4F63).");
            Keys keys;
            SaveGame.Require(Formats.TryGetValue(game, out keys), "Unknown game: " + game);
            bool horizon = game.StartsWith("FH", StringComparison.Ordinal);
            this.aes = garage ? Derive(keys.GarageAes, owner, keys.GarageAesRotation, keys.GarageAesStep) : Derive(keys.Aes, owner, horizon ? -2 : 1, horizon ? 2 : 0);
            this.mac = garage ? Derive(keys.GarageMac, owner, keys.GarageMacRotation, keys.GarageMacStep) : Derive(keys.Mac, owner, horizon ? -4 : 0, horizon ? 2 : 0);
            this.start = (game == "FM2") ? 0 : 8;
            SaveGame.Require(raw.Length >= this.start + 52, "The save file is too short.");
            SaveGame.Require(this.start == 0 || Encoding.ASCII.GetString(raw, 0, 4) == "cmss", "Unknown save format (no cmss header).");
            this.sha1 = (game == "FM2" || game == "FM3");
            int h = this.start + (this.sha1 ? 20 : 32);
            uint size = 0;
            for (int i = 0; i < 5; i++)
            {
                size ^= BigEndian(raw, h + i * 4);
            }
            long end = h + 20 + (((long) size + 15) / 16) * 16;
            SaveGame.Require(size > 0 && end <= raw.Length, "The save file's length is not valid.");
            this.iv = Slice(raw, h + 4, 16);
            byte[] signature = Sign(this.mac, raw, h, (int) end - h);
            SaveGame.Require(Same(signature, 0, raw, this.start, h - this.start), "Integrity check failed: check the profile folder and the game version.");
            byte[] plain = Crypt(false, this.aes, this.iv, Slice(raw, h + 20, (int) end - h - 20));
            this.Body = Slice(plain, 0, (int) size);
            this.padding = Slice(plain, (int) size, plain.Length - (int) size);
        }

        // The file with body in place of the old one: same length = same IV and padding (only the changed bytes differ).
        public byte[] Encode(byte[] body)
        {
            bool same = body.Length == this.Body.Length;
            byte[] ivNew = same ? this.iv : Random(16);
            byte[] pad = same ? this.padding : Random((16 - body.Length % 16) % 16);
            byte[] plain = new byte[body.Length + pad.Length];
            Buffer.BlockCopy(body, 0, plain, 0, body.Length);
            Buffer.BlockCopy(pad, 0, plain, body.Length, pad.Length);
            byte[] cipher = Crypt(true, this.aes, ivNew, plain);
            uint word = (uint) body.Length;
            for (int i = 0; i < 4; i++)
            {
                word ^= BigEndian(ivNew, i * 4);
            }
            byte[] payload = new byte[20 + cipher.Length];
            PutBigEndian(payload, 0, word);
            Buffer.BlockCopy(ivNew, 0, payload, 4, 16);
            Buffer.BlockCopy(cipher, 0, payload, 20, cipher.Length);
            byte[] signature = Sign(this.mac, payload, 0, payload.Length);
            byte[] signed = new byte[signature.Length + payload.Length];
            Buffer.BlockCopy(signature, 0, signed, 0, signature.Length);
            Buffer.BlockCopy(payload, 0, signed, signature.Length, payload.Length);
            if (this.start == 0)
            {
                return signed;
            }
            int used = 8 + signed.Length;
            SaveGame.Require(used <= this.Raw.Length, "No room left in the game's save file.");
            byte[] result = (byte[]) this.Raw.Clone();
            if (!same)
            {
                result[0] = (byte) 'c';
                result[1] = (byte) 'm';
                result[2] = (byte) 's';
                result[3] = (byte) 's';
                PutBigEndian(result, 4, (uint) signed.Length);
            }
            Buffer.BlockCopy(signed, 0, result, 8, signed.Length);
            return result;
        }

        // The same file read back: what every write checks before it goes to disk.
        public SaveContainer Reopen(byte[] raw)
        {
            return new SaveContainer(this.game, this.xuid, raw, this.garage);
        }

        // A profile field "<u32 length><name><u32 32><u32 0><u8 3>" followed by its u32 value: its value's offset.
        public int Field(string name)
        {
            byte[] marker = Marker(name);
            int at = IndexOf(this.Body, marker, 0);
            SaveGame.Require(at >= 0 && IndexOf(this.Body, marker, at + 1) < 0, "Profile field not recognised: " + name);
            return at + marker.Length;
        }

        public bool HasField(string name)
        {
            return IndexOf(this.Body, Marker(name), 0) >= 0;
        }

        private static byte[] Marker(string name)
        {
            byte[] text = Encoding.ASCII.GetBytes(name);
            byte[] marker = new byte[4 + text.Length + 9];
            PutBigEndian(marker, 0, (uint) text.Length);
            Buffer.BlockCopy(text, 0, marker, 4, text.Length);
            PutBigEndian(marker, 4 + text.Length, 32);
            PutBigEndian(marker, 8 + text.Length, 0);
            marker[12 + text.Length] = 3;
            return marker;
        }

        private static byte[] Derive(string hex, byte[] owner, int rotation, int step)
        {
            byte[] data = Hex(hex);
            for (int i = 0; i < data.Length; i++)
            {
                data[i] = (byte) (((data[i] ^ owner[(((i + rotation) % 8) + 8) % 8]) + step * i) & 255);
            }
            return data;
        }

        private byte[] Sign(byte[] key, byte[] data, int offset, int count)
        {
            using (HMAC hmac = this.sha1 ? (HMAC) new HMACSHA1(key) : new HMACSHA256(key))
            {
                return hmac.ComputeHash(data, offset, count);
            }
        }

        private static byte[] Crypt(bool encrypt, byte[] key, byte[] iv, byte[] data)
        {
            using (AesCryptoServiceProvider aes = new AesCryptoServiceProvider())
            {
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.None;
                using (ICryptoTransform transform = encrypt ? aes.CreateEncryptor(key, iv) : aes.CreateDecryptor(key, iv))
                {
                    return transform.TransformFinalBlock(data, 0, data.Length);
                }
            }
        }

        private static byte[] Random(int count)
        {
            byte[] data = new byte[count];
            using (RandomNumberGenerator rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(data);
            }
            return data;
        }

        internal static byte[] Hex(string hex)
        {
            if (hex == null || hex.Length % 2 != 0)
            {
                return null;
            }
            byte[] data = new byte[hex.Length / 2];
            for (int i = 0; i < data.Length; i++)
            {
                if (!byte.TryParse(hex.Substring(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out data[i]))
                {
                    return null;
                }
            }
            return data;
        }

        internal static uint BigEndian(byte[] data, int at)
        {
            return ((uint) data[at] << 24) | ((uint) data[at + 1] << 16) | ((uint) data[at + 2] << 8) | data[at + 3];
        }

        internal static void PutBigEndian(byte[] data, int at, uint value)
        {
            data[at] = (byte) (value >> 24);
            data[at + 1] = (byte) (value >> 16);
            data[at + 2] = (byte) (value >> 8);
            data[at + 3] = (byte) value;
        }

        internal static byte[] Slice(byte[] data, int at, int count)
        {
            byte[] part = new byte[count];
            Buffer.BlockCopy(data, at, part, 0, count);
            return part;
        }

        internal static bool Same(byte[] a, int aAt, byte[] b, int bAt, int count)
        {
            if (aAt + count > a.Length || bAt + count > b.Length)
            {
                return false;
            }
            int diff = 0;
            for (int i = 0; i < count; i++)
            {
                diff |= a[aAt + i] ^ b[bAt + i];
            }
            return diff == 0;
        }

        internal static bool Same(byte[] a, byte[] b)
        {
            if (a == null || b == null)
            {
                return a == b;
            }
            return a.Length == b.Length && Same(a, 0, b, 0, a.Length);
        }

        internal static int IndexOf(byte[] data, byte[] pattern, int from)
        {
            for (int i = from; i <= data.Length - pattern.Length; i++)
            {
                int j = 0;
                while (j < pattern.Length && data[i + j] == pattern[j])
                {
                    j++;
                }
                if (j == pattern.Length)
                {
                    return i;
                }
            }
            return -1;
        }
    }

    // One game's savegame in a Xenia profile folder (content\<XUID>): credits, the career garage.
    public sealed class SaveGame
    {
        public static readonly string[] Games = { "FM2", "FM3", "FM4", "FH1", "FH2" };

        public readonly string Root;     // content\<XUID>
        public readonly string Game;     // FM2, FM3, FM4, FH1, FH2
        public readonly string Folder;   // ...\<title id>\00000001\ForzaProfile

        public sealed class Car
        {
            public long Slot;
            public long CarId;
        }

        public SaveGame(string root, string game)
        {
            this.Root = Path.GetFullPath(root).TrimEnd('\\');
            this.Game = game;
            this.Folder = Path.Combine(Path.Combine(Path.Combine(this.Root, TitleId(game)), "00000001"), "ForzaProfile");
        }

        public string Xuid
        {
            get { return Path.GetFileName(this.Root); }
        }

        public string BackupRoot
        {
            get { return Path.Combine(Path.Combine(this.Root, "Backup-Forza-Editor"), this.Game); }
        }

        public static string TitleId(string game)
        {
            switch (game)
            {
                case "FM2": return "4D5307EA";
                case "FM3": return "4D53084D";
                case "FM4": return "4D530910";
                case "FH1": return "4D5309C9";
                case "FH2": return "4D530AA4";
            }
            throw new InvalidOperationException("Unknown game: " + game);
        }

        public static string Tag(ForzaGame game)
        {
            switch (game)
            {
                case ForzaGame.Motorsport2: return "FM2";
                case ForzaGame.Motorsport3: return "FM3";
                case ForzaGame.Motorsport4: return "FM4";
                case ForzaGame.Horizon1: return "FH1";
                case ForzaGame.Horizon2: return "FH2";
            }
            return null;
        }

        public static void Require(bool ok, string message)
        {
            if (!ok)
            {
                throw new InvalidOperationException(message);
            }
        }

        // Xenia's profile folders (16 hex digits, not the all-zero marketplace one) next to content\0000000000000000,
        // from the CarPort.Xenia setting (any level of the content path).
        public static List<string> Profiles(string xenia)
        {
            List<string> found = new List<string>();
            if (string.IsNullOrEmpty(xenia))
            {
                return found;
            }
            string dir = xenia.TrimEnd('\\', '/');
            string content = null;
            for (int up = 0; up < 6 && !string.IsNullOrEmpty(dir); up++)
            {
                if (string.Equals(Path.GetFileName(dir), "content", StringComparison.OrdinalIgnoreCase))
                {
                    content = dir;
                    break;
                }
                if (up == 0 && Directory.Exists(Path.Combine(dir, "content")))
                {
                    content = Path.Combine(dir, "content");   // the emulator's own folder
                    break;
                }
                dir = Path.GetDirectoryName(dir);
            }
            if (content == null || !Directory.Exists(content))
            {
                return found;
            }
            foreach (string sub in Directory.GetDirectories(content))
            {
                string name = Path.GetFileName(sub);
                if (name.Length == 16 && name != "0000000000000000" && SaveContainer.Hex(name) != null)
                {
                    found.Add(sub);
                }
            }
            return found;
        }

        // The profile the Savegame Editor used last, else the first one next to CarPort.Xenia; null when none.
        public static string DefaultProfile()
        {
            string chosen = AppSettings.Get("SaveGame.Profile", "");
            if (chosen.Length > 0 && Directory.Exists(chosen))
            {
                return chosen;
            }
            List<string> found = Profiles(AppSettings.Get("CarPort.Xenia", ""));
            return (found.Count > 0) ? found[0] : null;
        }

        // The profile (garage = false) or the garage, after finishing a slot move another run left half done.
        public SaveContainer Read(bool garage, out string path)
        {
            this.RecoverPending();
            path = Path.Combine(this.Folder, garage ? "PlayerDatabase" : "ForzaProfile");
            Require(File.Exists(path), "No " + this.Game + " savegame in this profile (" + path + ").");
            return new SaveContainer(this.Game, this.Xuid, File.ReadAllBytes(path), garage);
        }

        public long Credits()
        {
            string path;
            SaveContainer profile = this.Read(false, out path);
            return SaveContainer.BigEndian(profile.Body, profile.Field("Credits"));
        }

        // Writes the new balance; expected = the balance shown, so a game save in between is not overwritten. Returns the
        // backup folder, or null when the balance was already that.
        public string SetCredits(long value, long expected)
        {
            Require(value >= 0 && value <= 999999999, "Type a balance from 0 to 999,999,999.");
            using (this.Lock())
            {
                string path;
                SaveContainer profile = this.Read(false, out path);
                int at = profile.Field("Credits");
                Require(SaveContainer.BigEndian(profile.Body, at) == expected, "The balance changed: reload before saving.");
                if (expected == value)
                {
                    return null;
                }
                byte[] body = (byte[]) profile.Body.Clone();
                SaveContainer.PutBigEndian(body, at, (uint) value);
                byte[] raw = profile.Encode(body);
                SaveContainer check = profile.Reopen(raw);
                Require(SaveContainer.Same(check.Body, body) && SaveContainer.BigEndian(check.Body, check.Field("Credits")) == value, "The new balance did not read back.");
                return this.Install(path, profile.Raw, raw);
            }
        }

        public List<Car> Cars()
        {
            string path;
            SaveContainer garage = this.Read(true, out path);
            using (SqliteDatabase db = UnpackDb(garage.Body))
            {
                List<Car> cars = new List<Car>();
                foreach (object[] row in db.Query("SELECT Id, CarId FROM Career_Garage ORDER BY Id").Rows)
                {
                    cars.Add(new Car { Slot = Convert.ToInt64(row[0]), CarId = Convert.ToInt64(row[1]) });
                }
                return cars;
            }
        }

        // Adds the stock car carId (from the game's gamedb.slt) to the garage. Returns the slot; backup = its folder.
        public long Add(string gameDb, long carId, out string backup)
        {
            using (this.Lock())
            {
                string path;
                SaveContainer garage = this.Read(true, out path);
                using (SqliteDatabase db = UnpackDb(garage.Body))
                using (SqliteDatabase catalog = SqliteDatabase.FromBytes(File.ReadAllBytes(gameDb)))
                {
                    Require(db.Scalar("SELECT 1 FROM Career_Garage WHERE CarId = ?", carId) == null, "This car is already in the garage.");
                    long slot = Convert.ToInt64(db.Scalar("SELECT coalesce(max(Id), 0) + 1 FROM Career_Garage"));
                    if (db.Scalar("SELECT 1 FROM sqlite_master WHERE name = 'LastUsedGarageId'") != null)
                    {
                        SqliteDatabase.Result last = db.Query("SELECT * FROM LastUsedGarageId");
                        Require(last.Rows.Count == 1 && last.Columns.Length == 1, "Garage counter (LastUsedGarageId) not recognised.");
                        slot = Math.Max(slot, Convert.ToInt64(last.Rows[0][0]) + 1);
                        db.Execute("UPDATE LastUsedGarageId SET " + SqliteDatabase.Quote(last.Columns[0]) + " = ?", slot);
                    }
                    List<KeyValuePair<string, object>> row = SaveStockCar.Row(db, catalog, this.Game, carId, slot);
                    List<string> names = row.ConvertAll<string>(delegate(KeyValuePair<string, object> p) { return SqliteDatabase.Quote(p.Key); });
                    List<string> marks = row.ConvertAll<string>(delegate(KeyValuePair<string, object> p) { return "?"; });
                    List<object> values = row.ConvertAll<object>(delegate(KeyValuePair<string, object> p) { return p.Value; });
                    db.Execute("INSERT INTO Career_Garage (" + string.Join(", ", names.ToArray()) + ") VALUES (" + string.Join(", ", marks.ToArray()) + ")", values.ToArray());
                    Require(Convert.ToInt64(db.Scalar("SELECT CarId FROM Career_Garage WHERE Id = ?", slot)) == carId, "The new garage row did not read back.");
                    backup = this.WriteGarage(path, garage, db);
                    return slot;
                }
            }
        }

        // Removes the car of a slot (and its bought parts). Not the car in use, not the last one.
        public string Remove(long slot, long carId)
        {
            using (this.Lock())
            {
                string profilePath;
                SaveContainer profile = this.Read(false, out profilePath);
                long active = SaveContainer.BigEndian(profile.Body, profile.Field("CareerCar"));
                Require(slot != active, "This car is in use: pick another car in the game, save, close the game, then try again.");
                string path;
                SaveContainer garage = this.Read(true, out path);
                using (SqliteDatabase db = UnpackDb(garage.Body))
                {
                    Require(Convert.ToInt64(db.Scalar("SELECT count(*) FROM Career_Garage")) > 1, "The garage must keep at least one car.");
                    Require(db.Execute("DELETE FROM Career_Garage WHERE Id = ? AND CarId = ?", slot, carId) == 1, "The slot changed: reload the garage.");
                    db.Execute("DELETE FROM Career_PurchasedParts WHERE GarageId = ?", slot);
                    Require(SaveContainer.Same(File.ReadAllBytes(profilePath), profile.Raw), "The profile changed: reload the garage.");
                    return this.WriteGarage(path, garage, db);
                }
            }
        }

        // Moves the car of slot source to target, or swaps it with expected (the car shown in target; null = empty).
        // Garage, bought parts, thumbnail and livery files and the profile's car fields change together, through the
        // journal: an interrupted move is put back on the next read.
        public string Move(long source, long carId, long target, long? expected)
        {
            Require(target > 0 && target < int.MaxValue && source != target, "Pick a positive slot other than the current one.");
            using (this.Lock())
            {
                this.Recover();
                string profilePath, garagePath;
                SaveContainer profile = this.Read(false, out profilePath);
                SaveContainer garage = this.Read(true, out garagePath);
                Dictionary<string, byte[][]> changes = new Dictionary<string, byte[][]>(StringComparer.OrdinalIgnoreCase);
                Dictionary<long, long> moves = new Dictionary<long, long>();
                using (SqliteDatabase db = UnpackDb(garage.Body))
                {
                    List<object[]> rows = db.Query("SELECT Id, CarId, Thumbnail, LiveryFileName FROM Career_Garage").Rows;
                    Dictionary<long, long> cars = new Dictionary<long, long>();
                    foreach (object[] r in rows)
                    {
                        cars[Convert.ToInt64(r[0])] = Convert.ToInt64(r[1]);
                    }
                    long at;
                    bool sourceOk = cars.TryGetValue(source, out at) && at == carId;
                    bool targetOk = expected.HasValue ? (cars.TryGetValue(target, out at) && at == expected.Value) : !cars.ContainsKey(target);
                    Require(cars.Count == rows.Count && sourceOk && targetOk, "The selection changed: reload the garage.");
                    moves[source] = target;
                    if (expected.HasValue)
                    {
                        moves[target] = source;
                    }
                    foreach (string[] t in new string[][] { new string[] { "Career_Garage", "Id" }, new string[] { "Career_PurchasedParts", "GarageId" } })
                    {
                        string table = t[0], column = t[1];
                        if (!expected.HasValue && table == "Career_PurchasedParts")
                        {
                            Require(db.Scalar("SELECT 1 FROM Career_PurchasedParts WHERE GarageId = ?", target) == null, "The target slot has bought parts without a car.");
                        }
                        Require(db.Scalar("SELECT 1 FROM " + table + " WHERE " + column + " = -1") == null, "Temporary slot -1 already in use.");
                        db.Execute("UPDATE " + table + " SET " + column + " = -1 WHERE " + column + " = ?", source);
                        if (expected.HasValue)
                        {
                            db.Execute("UPDATE " + table + " SET " + column + " = ? WHERE " + column + " = ?", source, target);
                        }
                        db.Execute("UPDATE " + table + " SET " + column + " = ? WHERE " + column + " = -1", target);
                    }
                    if (db.Scalar("SELECT 1 FROM sqlite_master WHERE name = 'LastUsedGarageId'") != null)
                    {
                        db.Execute("UPDATE LastUsedGarageId SET LastUsedGarageId = max(LastUsedGarageId, ?)", target);
                    }
                    string[][] fields =
                    {
                        new string[] { "Thumbnail", @"^([^:]+:\\)?Thumbnails\\Thumbnail_(\d+)\.xdc$", @"Thumbnails\Thumbnail_{0}.xdc" },
                        new string[] { "LiveryFileName", @"^([^:]+:\\)?Liveries\\(\d+)\.liv$", @"Liveries\{0}.liv" },
                    };
                    int fieldIndex = 1;
                    foreach (string[] f in fields)
                    {
                        fieldIndex++;
                        string field = f[0];
                        Dictionary<string, byte[]> copies = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
                        List<string> sources = new List<string>();
                        foreach (object[] r in rows)
                        {
                            long src = Convert.ToInt64(r[0]);
                            if (!moves.ContainsKey(src))
                            {
                                continue;
                            }
                            string value = (r[fieldIndex] as string) ?? "";
                            Match match = Regex.Match(value, f[1], RegexOptions.IgnoreCase);
                            if (!match.Success)
                            {
                                continue;
                            }
                            string drive = match.Groups[1].Value;
                            Require(long.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture) == src
                                && (drive.Length == 0 || string.Equals(drive.Substring(0, drive.Length - 2), this.Xuid, StringComparison.OrdinalIgnoreCase)),
                                "Custom file reference: " + value);
                            string oldName = string.Format(CultureInfo.InvariantCulture, f[2], src);
                            string newName = string.Format(CultureInfo.InvariantCulture, f[2], moves[src]);
                            byte[] data = ReadOrNull(Path.Combine(this.Folder, oldName));
                            Require(data != null, "Garage file missing: " + oldName);
                            if (!sources.Contains(oldName))
                            {
                                sources.Add(oldName);
                            }
                            copies[newName] = data;
                            db.Execute("UPDATE Career_Garage SET " + field + " = ? WHERE Id = ?", drive + newName, moves[src]);
                        }
                        List<string> names = new List<string>(sources);
                        foreach (string n in copies.Keys)
                        {
                            if (!names.Exists(delegate(string x) { return string.Equals(x, n, StringComparison.OrdinalIgnoreCase); }))
                            {
                                names.Add(n);
                            }
                        }
                        foreach (string name in names)
                        {
                            foreach (object[] r in rows)
                            {
                                string other = (r[fieldIndex] as string) ?? "";
                                Require(moves.ContainsKey(Convert.ToInt64(r[0])) || !other.EndsWith(name, StringComparison.OrdinalIgnoreCase), "File shared with another slot: " + name);
                            }
                            byte[] copy;
                            copies.TryGetValue(name, out copy);
                            changes[name] = new byte[][] { ReadOrNull(Path.Combine(this.Folder, name)), copy };
                        }
                    }
                    byte[] encoded = garage.Encode(PackDb(db));
                    CheckGarage(garage.Reopen(encoded), db);
                    changes["PlayerDatabase"] = new byte[][] { garage.Raw, encoded };
                }
                byte[] body = (byte[]) profile.Body.Clone();
                foreach (string field in new string[] { "CareerCar", "CurrentStatsCar", "LastMultiplayerCar" })
                {
                    if (field != "CareerCar" && !profile.HasField(field))
                    {
                        continue;
                    }
                    int pos = profile.Field(field);
                    long value = SaveContainer.BigEndian(body, pos);
                    long moved;
                    if (moves.TryGetValue(value, out moved))
                    {
                        SaveContainer.PutBigEndian(body, pos, (uint) moved);
                    }
                }
                byte[] profileRaw = profile.Encode(body);
                Require(SaveContainer.Same(profile.Reopen(profileRaw).Body, body), "The profile did not read back.");
                changes["ForzaProfile"] = new byte[][] { profile.Raw, profileRaw };
                return this.Commit(changes);
            }
        }

        // ---- garage database: u32 total, then blocks of (u32 compressed, u32 plain) raw deflate, 2 MB each ----

        public static SqliteDatabase UnpackDb(byte[] body)
        {
            uint total = SaveContainer.BigEndian(body, 0);
            Require(total > 0 && total <= 64 * 1024 * 1024, "Garage database size not supported.");
            byte[] data = new byte[total];
            int filled = 0;
            int pos = 4;
            while (pos < body.Length)
            {
                Require(pos + 8 <= body.Length, "Garage database block damaged.");
                uint length = SaveContainer.BigEndian(body, pos);
                uint size = SaveContainer.BigEndian(body, pos + 4);
                pos += 8;
                Require(size > 0 && size <= 0x200000 && pos + (long) length <= body.Length && filled + (long) size <= total, "Garage database block damaged.");
                using (DeflateStream inflate = new DeflateStream(new MemoryStream(body, pos, (int) length), CompressionMode.Decompress))
                {
                    int read = 0, n;
                    while (read < size && (n = inflate.Read(data, filled + read, (int) size - read)) > 0)
                    {
                        read += n;
                    }
                    Require(read == size && inflate.ReadByte() < 0, "Garage database compression not valid.");
                }
                filled += (int) size;
                pos += (int) length;
            }
            Require(filled == total, "Garage database incomplete.");
            return SqliteDatabase.FromBytes(data);
        }

        public static byte[] PackDb(SqliteDatabase db)
        {
            byte[] data = db.ToBytes();
            using (MemoryStream result = new MemoryStream())
            {
                byte[] word = new byte[8];
                SaveContainer.PutBigEndian(word, 0, (uint) data.Length);
                result.Write(word, 0, 4);
                for (int offset = 0; offset < data.Length; offset += 0x200000)
                {
                    int count = Math.Min(0x200000, data.Length - offset);
                    byte[] packed;
                    using (MemoryStream block = new MemoryStream())
                    {
                        using (DeflateStream deflate = new DeflateStream(block, CompressionLevel.Optimal, true))
                        {
                            deflate.Write(data, offset, count);
                        }
                        packed = block.ToArray();
                    }
                    SaveContainer.PutBigEndian(word, 0, (uint) packed.Length);
                    SaveContainer.PutBigEndian(word, 4, (uint) count);
                    result.Write(word, 0, 8);
                    result.Write(packed, 0, packed.Length);
                }
                return result.ToArray();
            }
        }

        private static void CheckGarage(SaveContainer written, SqliteDatabase db)
        {
            using (SqliteDatabase back = UnpackDb(written.Body))
            {
                Require(SaveContainer.Same(back.ToBytes(), db.ToBytes()) && Convert.ToString(back.Scalar("PRAGMA integrity_check"), CultureInfo.InvariantCulture) == "ok",
                    "The garage database did not read back.");
            }
        }

        private string WriteGarage(string path, SaveContainer garage, SqliteDatabase db)
        {
            byte[] raw = garage.Encode(PackDb(db));
            CheckGarage(garage.Reopen(raw), db);
            return this.Install(path, garage.Raw, raw);
        }

        // ---- files: backup, temporary copy, replace, read back ----

        private string Install(string path, byte[] old, byte[] data)
        {
            Require(SaveContainer.Same(File.ReadAllBytes(path), old), "The game saved meanwhile: reload and try again.");
            string folder = Path.Combine(this.BackupRoot, Stamp());
            Directory.CreateDirectory(folder);
            string backup = Path.Combine(folder, Path.GetFileName(path));
            File.WriteAllBytes(backup, old);
            Require(SaveContainer.Same(File.ReadAllBytes(backup), old), "The backup did not read back.");
            string temp = Path.Combine(Path.GetDirectoryName(path), Guid.NewGuid().ToString() + ".tmp");
            try
            {
                WriteFlushed(temp, data);
                Require(SaveContainer.Same(File.ReadAllBytes(temp), data) && SaveContainer.Same(File.ReadAllBytes(path), old), "The file changed while saving.");
                File.Replace(temp, path, null);
                Require(SaveContainer.Same(File.ReadAllBytes(path), data), "The final check failed. Backup: " + backup);
            }
            finally
            {
                if (File.Exists(temp))
                {
                    File.Delete(temp);
                }
            }
            return folder;
        }

        private static string Stamp()
        {
            DateTime now = DateTime.Now;
            return now.ToString("yyyyMMdd-HHmmss-", CultureInfo.InvariantCulture) + (now.Ticks % TimeSpan.TicksPerSecond / 10).ToString("000000", CultureInfo.InvariantCulture);
        }

        private static void WriteFlushed(string path, byte[] data)
        {
            using (FileStream file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                file.Write(data, 0, data.Length);
                file.Flush(true);
            }
        }

        private static byte[] ReadOrNull(string path)
        {
            return File.Exists(path) ? File.ReadAllBytes(path) : null;
        }

        // data null = the file goes.
        private static void Put(string path, byte[] data)
        {
            if (data == null)
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = Path.Combine(Path.GetDirectoryName(path), Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                WriteFlushed(temp, data);
                if (File.Exists(path))
                {
                    File.Replace(temp, path, null);
                }
                else
                {
                    File.Move(temp, path);
                }
            }
            finally
            {
                if (File.Exists(temp))
                {
                    File.Delete(temp);
                }
            }
        }

        private static string Digest(byte[] data)
        {
            if (data == null)
            {
                return null;
            }
            using (SHA256 sha = SHA256.Create())
            {
                return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant();
            }
        }

        // ---- slot move journal (slotmove.py): <backup root>\spostamento.pending = {"backup": dir, "files": {name: [before, after]}} ----

        private string Journal
        {
            get { return Path.Combine(this.BackupRoot, "spostamento.pending"); }
        }

        private void RecoverPending()
        {
            if (File.Exists(this.Journal))
            {
                using (this.Lock())
                {
                    this.Recover();
                }
            }
        }

        private void Recover()
        {
            if (!File.Exists(this.Journal))
            {
                return;
            }
            string text = File.ReadAllText(this.Journal, Encoding.UTF8);
            Match backupName = Regex.Match(text, "\"backup\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
            Require(backupName.Success, "Slot move journal not readable: " + this.Journal);
            string folder = Path.Combine(this.BackupRoot, JsonUnescape(backupName.Groups[1].Value));
            Require(string.Equals(Path.GetDirectoryName(Path.GetFullPath(folder)), Path.GetFullPath(this.BackupRoot), StringComparison.OrdinalIgnoreCase), "Backup path not valid.");
            List<KeyValuePair<string, byte[]>> restore = new List<KeyValuePair<string, byte[]>>();
            string full = Path.GetFullPath(this.Folder) + "\\";
            foreach (Match entry in Regex.Matches(text, "\"((?:[^\"\\\\]|\\\\.)*)\"\\s*:\\s*\\[\\s*(null|\"[0-9a-f]*\")\\s*,\\s*(null|\"[0-9a-f]*\")\\s*\\]"))
            {
                string name = JsonUnescape(entry.Groups[1].Value);
                string before = (entry.Groups[2].Value == "null") ? null : entry.Groups[2].Value.Trim('"');
                string after = (entry.Groups[3].Value == "null") ? null : entry.Groups[3].Value.Trim('"');
                string path = Path.GetFullPath(Path.Combine(this.Folder, name));
                Require(path.StartsWith(full, StringComparison.OrdinalIgnoreCase), "Garage path not valid.");
                string current = Digest(ReadOrNull(path));
                if (current == before)
                {
                    continue;
                }
                byte[] data = ReadOrNull(Path.Combine(folder, name));
                Require(current == after && Digest(data) == before, "Recovery stopped: the savegame changed. Backup: " + folder);
                restore.Add(new KeyValuePair<string, byte[]>(path, data));
            }
            foreach (KeyValuePair<string, byte[]> r in restore)
            {
                Put(r.Key, r.Value);
            }
            File.Delete(this.Journal);
        }

        private string Commit(Dictionary<string, byte[][]> changes)
        {
            string directory = Path.Combine(this.BackupRoot, Stamp());
            Directory.CreateDirectory(directory);
            StringBuilder files = new StringBuilder();
            List<string> written = new List<string>();
            foreach (KeyValuePair<string, byte[][]> change in changes)
            {
                byte[] old = change.Value[0], data = change.Value[1];
                Require(SaveContainer.Same(ReadOrNull(Path.Combine(this.Folder, change.Key)), old), "The garage changed: reload and try again.");
                if (SaveContainer.Same(old, data))
                {
                    continue;
                }
                if (old != null)
                {
                    Put(Path.Combine(directory, change.Key), old);
                    Require(SaveContainer.Same(ReadOrNull(Path.Combine(directory, change.Key)), old), "The backup did not read back.");
                }
                files.Append(files.Length == 0 ? "" : ", ").Append(JsonString(change.Key)).Append(": [")
                    .Append(JsonHash(Digest(old))).Append(", ").Append(JsonHash(Digest(data))).Append("]");
                written.Add(change.Key);
            }
            string manifest = "{\"backup\": " + JsonString(Path.GetFileName(directory)) + ", \"files\": {" + files + "}}";
            byte[] bytes = new UTF8Encoding(false).GetBytes(manifest);
            Put(Path.Combine(directory, "spostamento.json"), bytes);
            Require(!File.Exists(this.Journal), "Another slot move is in progress.");
            Put(this.Journal, bytes);
            try
            {
                foreach (string name in written)
                {
                    byte[][] change = changes[name];
                    string path = Path.Combine(this.Folder, name);
                    Require(SaveContainer.Same(ReadOrNull(path), change[0]), "A file changed during the move.");
                    Put(path, change[1]);
                    Require(SaveContainer.Same(ReadOrNull(path), change[1]), "The move did not read back.");
                }
                File.Delete(this.Journal);
            }
            catch (Exception)
            {
                this.Recover();
                throw;
            }
            return directory;
        }

        private static string JsonHash(string digest)
        {
            return (digest == null) ? "null" : "\"" + digest + "\"";
        }

        private static string JsonString(string text)
        {
            return "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        }

        private static string JsonUnescape(string text)
        {
            return Regex.Replace(text, @"\\(u[0-9a-fA-F]{4}|.)", delegate(Match m)
            {
                string e = m.Groups[1].Value;
                if (e.Length == 5)
                {
                    return ((char) int.Parse(e.Substring(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToString();
                }
                switch (e)
                {
                    case "n": return "\n";
                    case "t": return "\t";
                    case "r": return "\r";
                    default: return e;
                }
            });
        }

        // The same named mutex as slotmove.py: one write at a time on a profile's garage, from either tool.
        private IDisposable Lock()
        {
            string name;
            using (SHA256 sha = SHA256.Create())
            {
                name = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(Path.GetFullPath(this.Folder).ToLowerInvariant()))).Replace("-", "").ToLowerInvariant();
            }
            Mutex mutex = new Mutex(false, "ForzaEditor-" + name);
            bool owned;
            try
            {
                owned = mutex.WaitOne(3000);
            }
            catch (AbandonedMutexException)
            {
                owned = true;
            }
            if (!owned)
            {
                mutex.Dispose();
                throw new InvalidOperationException("Another operation is running on this garage.");
            }
            return new Held(mutex);
        }

        private sealed class Held : IDisposable
        {
            private Mutex mutex;

            public Held(Mutex mutex)
            {
                this.mutex = mutex;
            }

            public void Dispose()
            {
                if (this.mutex != null)
                {
                    this.mutex.ReleaseMutex();
                    this.mutex.Dispose();
                    this.mutex = null;
                }
            }
        }
    }

    // The Career_Garage row of a stock car, from the game's catalogue (stockcar.py): the car's stats, the stock part of
    // every upgrade family (-1 = none), no tuning, no history. FM2 reads StockGarage and its own family names.
    internal static class SaveStockCar
    {
        private static readonly Dictionary<string, string> EngineNames = new Dictionary<string, string>
        {
            { "SingleTurbo", "TurboSingle" }, { "TwinTurbo", "TurboTwin" }, { "QuadTurbo", "TurboQuad" },
            { "SuperchargerCSC", "CSC" }, { "SuperchargerDSC", "DSC" },
        };
        private static readonly HashSet<string> Engine = Set("Camshaft Valves Displacement PistonsCompression FuelSystem Ignition Exhaust Intake Flywheel Manifold RestrictorPlate OilCooling SingleTurbo TwinTurbo QuadTurbo SuperchargerCSC SuperchargerDSC Intercooler");
        private static readonly HashSet<string> Drive = Set("Clutch Transmission Driveline Differential");
        private static readonly Dictionary<string, string> Body = new Dictionary<string, string>
        {
            { "FrontBumper", "FrontBumper" }, { "RearBumper", "RearBumper" }, { "Hood", "Hood" }, { "SideSkirts", "SideSkirt" },
            { "TireWidthFront", "TireWidthFront" }, { "TireWidthRear", "TireWidthRear" }, { "WeightReduction", "Weight" }, { "ChassisStiffness", "ChassisStiffness" },
        };
        private static readonly HashSet<string> Fm2Engine = Set("Block CamValves Exhaust FuelSystem Ignition Intake Intercooler SuperchargerCSC SuperchargerDSC Turbo");
        private static readonly HashSet<string> Zero = Set("Lvl XP UpgradeRarityBonus PartsValue DistanceDriven TimeDriven TotalWinnings TotalRepairs NumVictories NumPodiums NumRaces NumTimesSold CurOwnerNumRaces CurOwnerWinnings Favorite SharedID NumSkillPointsEarned");
        private static readonly string[] Stats = "ClassID PerformanceIndex CurbWeight WeightDistribution SpeedRating AccelerationRating LaunchRating BrakingRating HandlingRating SimPeakPower SimPeakAngVel SimPeakTorque SimPeakTorqueAngVel SimRedlineAngVel Thumbnail".Split(' ');

        private static HashSet<string> Set(string words)
        {
            return new HashSet<string>(words.Split(' '));
        }

        private static Dictionary<string, object> RowOf(SqliteDatabase.Result result, int index)
        {
            Dictionary<string, object> row = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < result.Columns.Length; i++)
            {
                row[result.Columns[i]] = result.Rows[index][i];
            }
            return row;
        }

        private static object Get(Dictionary<string, object> row, string column, string table)
        {
            object value;
            SaveGame.Require(row.TryGetValue(column, out value), "Catalogue not compatible: " + table + "." + column + " missing.");
            return value;
        }

        public static List<KeyValuePair<string, object>> Row(SqliteDatabase db, SqliteDatabase catalog, string game, long carId, long slot)
        {
            bool early = game == "FM2";
            string carTable = early ? "StockGarage" : "Data_Car";
            SqliteDatabase.Result found = catalog.Query("SELECT * FROM " + SqliteDatabase.Quote(carTable) + " WHERE Id = ?", carId);
            SaveGame.Require(found.Rows.Count > 0, "Car " + carId + " is not in " + carTable + ".");
            Dictionary<string, object> car = RowOf(found, 0);
            List<string> cols = new List<string>();
            foreach (object[] r in db.Query("PRAGMA table_info(Career_Garage)").Rows)
            {
                cols.Add(Convert.ToString(r[1], CultureInfo.InvariantCulture));
            }
            Dictionary<string, object> values = new Dictionary<string, object>();
            foreach (string stat in Stats)
            {
                if (cols.Contains(stat))
                {
                    values[stat] = Get(car, stat, carTable);
                }
            }
            object owner = db.Scalar("SELECT OriginalOwner FROM Career_Garage WHERE NumOwners = 1 AND OriginalOwner <> '' GROUP BY OriginalOwner ORDER BY count(*) DESC LIMIT 1");
            values["Id"] = slot;
            values["CarId"] = carId;
            values["NumOwners"] = 1L;
            values["OriginalOwner"] = owner ?? "";
            values["Flags"] = early ? 16L : 8L;
            values["Guid"] = early ? (object) 0L : (game == "FM3" ? "0" : Guid.NewGuid().ToString());
            values["AspirationTypeId"] = Get(car, early ? "AspirationID_Stock" : "AspirationTypeId", carTable);
            object rarity;
            values["Rarity"] = car.TryGetValue("BaseRarity", out rarity) ? rarity : 0L;
            values["MirroredPerformanceIndex"] = Get(car, "PerformanceIndex", carTable);
            values["LiveryFileName"] = "";
            values["CarGroup"] = null;
            values["TireBrand"] = early ? (object) (-1L) : null;
            values["WheelStyle"] = -1L;
            DateTime now = DateTime.Now;
            values["CurOwnerPurchaseDate"] = ((long) (now.Year - 1980) << 25) | ((long) now.Month << 21) | ((long) now.Day << 16) | ((long) now.Hour << 11) | ((long) now.Minute << 5) | (long) (now.Second / 2);
            object color = catalog.Scalar("SELECT min(Sequence) FROM Combo_Colors WHERE Ordinal = ?", carId);
            values["DefaultManufacturerColorIndex"] = color ?? 1L;

            Dictionary<string, object> ids = new Dictionary<string, object>();
            ids["Ordinal"] = carId;
            Func<string, string, Dictionary<string, object>> part = delegate(string name, string group)
            {
                string table = "List_Upgrade" + name;
                HashSet<string> schema = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (object[] r in catalog.Query("PRAGMA table_info(" + SqliteDatabase.Quote(table) + ")").Rows)
                {
                    schema.Add(Convert.ToString(r[1], CultureInfo.InvariantCulture));
                }
                SaveGame.Require(schema.Contains(group), "Catalogue not compatible: " + table);
                object id;
                if (!ids.TryGetValue(group, out id) || id == null)
                {
                    return null;
                }
                string criterion = schema.Contains("IsStock") ? "IsStock = 1" : "Level = 0";
                SqliteDatabase.Result parts = catalog.Query("SELECT * FROM " + SqliteDatabase.Quote(table) + " WHERE " + SqliteDatabase.Quote(group) + " = ? AND " + criterion, id);
                SaveGame.Require(parts.Rows.Count <= 1, "More than one stock part in " + table);
                return (parts.Rows.Count == 0) ? null : RowOf(parts, 0);
            };
            foreach (string component in early ? new string[] { "Engine" } : new string[] { "Engine", "Drivetrain", "CarBody", "Motor" })
            {
                if (!cols.Contains(component))
                {
                    continue;
                }
                Dictionary<string, object> record = part(component, "Ordinal");
                if (component == "CarBody" || component == "Drivetrain")
                {
                    SaveGame.Require(record != null, "Stock configuration incomplete: " + component);
                }
                ids[component + "ID"] = (record == null) ? null : Get(record, component + "ID", "List_Upgrade" + component);
                values[component] = (record == null) ? (object) (-1L) : Get(record, "Id", "List_Upgrade" + component);
            }
            object engineId, motorId;
            ids.TryGetValue("EngineID", out engineId);
            ids.TryGetValue("MotorID", out motorId);
            SaveGame.Require(engineId != null || motorId != null, "No stock engine.");
            // stock boost in bar -> psi; no engine row = 0
            values["PeakIntakePSI"] = 0L;
            if (engineId != null)
            {
                SqliteDatabase.Result boost = catalog.Query("SELECT [StockBoost-bar] FROM Data_Engine WHERE EngineID = ?", engineId);
                if (boost.Rows.Count > 0)
                {
                    double bar = (boost.Rows[0][0] == null) ? 0.0 : Convert.ToDouble(boost.Rows[0][0], CultureInfo.InvariantCulture);
                    values["PeakIntakePSI"] = Math.Max(0.0, bar * 14.5037738);
                }
            }

            int first = cols.IndexOf(early ? "AntiSway" : "Engine");
            int last = cols.IndexOf("DefaultManufacturerColorIndex");
            SaveGame.Require(first >= 0 && last > first, "Garage schema not supported (part columns).");
            for (int i = first; i < last; i++)
            {
                string col = cols[i];
                if (values.ContainsKey(col))
                {
                    continue;
                }
                string table = col, group = "Ordinal";
                string renamed;
                if (early)
                {
                    if (Fm2Engine.Contains(col))
                    {
                        table = "Engine" + (EngineNames.TryGetValue(col, out renamed) ? renamed : col);
                        group = "EngineID";
                    }
                    else if (col == "WeightReduction")
                    {
                        table = "Weight";
                    }
                }
                else if (Engine.Contains(col))
                {
                    table = "Engine" + (EngineNames.TryGetValue(col, out renamed) ? renamed : col);
                    group = "EngineID";
                }
                else if (Drive.Contains(col))
                {
                    table = "Drivetrain" + col;
                    group = "DrivetrainID";
                }
                else if (Body.ContainsKey(col))
                {
                    table = "CarBody" + Body[col];
                    group = "CarBodyID";
                }
                else if (col == "MotorParts")
                {
                    group = "MotorID";
                }
                Dictionary<string, object> option = part(table, group);
                values[col] = (option == null) ? (object) (-1L) : Get(option, "Id", "List_Upgrade" + table);
            }
            foreach (string col in cols)
            {
                if (col.StartsWith("Tuning_", StringComparison.Ordinal))
                {
                    values[col] = -1.0;
                }
                else if (Zero.Contains(col))
                {
                    values[col] = 0L;
                }
            }
            List<string> missing = cols.FindAll(delegate(string c) { return !values.ContainsKey(c); });
            SaveGame.Require(missing.Count == 0, "Garage schema not supported: " + string.Join(", ", missing.ToArray()));
            List<KeyValuePair<string, object>> row = new List<KeyValuePair<string, object>>();
            foreach (string col in cols)
            {
                row.Add(new KeyValuePair<string, object>(col, values[col]));
            }
            return row;
        }
    }
}
