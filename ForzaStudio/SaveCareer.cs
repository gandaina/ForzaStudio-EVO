namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using System.Text.RegularExpressions;

    // The first block of ForzaProfile, the same in the five games: a tree of named values. u32 count, then for each one
    // u32 name length, name, u32 32, u32 0, u8 type and the value: 0 / 1 one byte, 3 / 7 u32, 4 u64, 9 float, 15 a group
    // (u32 count and its entries). The blocks after it are the game's own (options, unlocks): kept as they are.
    public sealed class ProfileTree
    {
        public sealed class Node
        {
            public string Path;      // "Main/Credits"
            public byte Type;
            public int Offset;       // of the value in the profile's body
            public int Size;

            public string Kind
            {
                get
                {
                    switch (this.Type)
                    {
                        case 0: return "yes / no";
                        case 1: return "byte";
                        case 4: return "64 bit";
                        case 9: return "decimal";
                        default: return "number";
                    }
                }
            }
        }

        public readonly List<Node> Nodes = new List<Node>();
        private readonly Dictionary<string, Node> byPath = new Dictionary<string, Node>(StringComparer.Ordinal);
        private byte[] body;
        private int at;

        public static ProfileTree Read(byte[] body)
        {
            ProfileTree tree = new ProfileTree();
            tree.body = body;
            tree.Group("", 0);
            return tree;
        }

        public Node Find(string path)
        {
            Node node;
            return this.byPath.TryGetValue(path, out node) ? node : null;
        }

        private uint Word()
        {
            SaveGame.Require(this.at + 4 <= this.body.Length, "The profile's fields are damaged.");
            uint value = SaveContainer.BigEndian(this.body, this.at);
            this.at += 4;
            return value;
        }

        private void Group(string path, int depth)
        {
            uint count = this.Word();
            SaveGame.Require(count <= 4096 && depth < 8, "The profile's fields are damaged.");
            for (uint i = 0; i < count; i++)
            {
                uint length = this.Word();
                SaveGame.Require(length > 0 && length <= 256 && this.at + length + 9 <= this.body.Length, "The profile's fields are damaged.");
                string name = path + Encoding.ASCII.GetString(this.body, this.at, (int) length);
                this.at += (int) length;
                SaveGame.Require(this.Word() == 32 && this.Word() == 0, "Profile field not recognised: " + name);
                byte type = this.body[this.at++];
                if (type == 15)
                {
                    this.Group(name + "/", depth + 1);
                    continue;
                }
                int size = (type == 0 || type == 1) ? 1 : (type == 4) ? 8 : (type == 3 || type == 7 || type == 9) ? 4 : 0;
                SaveGame.Require(size > 0 && this.at + size <= this.body.Length, "Profile field not recognised: " + name);
                Node node = new Node { Path = name, Type = type, Offset = this.at, Size = size };
                this.Nodes.Add(node);
                this.byPath[name] = node;
                this.at += size;
            }
        }

        public string Text(Node node)
        {
            ulong value = 0;
            for (int i = 0; i < node.Size; i++)
            {
                value = (value << 8) | this.body[node.Offset + i];
            }
            if (node.Type == 9)
            {
                return BitConverter.ToSingle(BitConverter.GetBytes((uint) value), 0).ToString("R", CultureInfo.InvariantCulture);
            }
            return (node.Type == 4) ? "0x" + value.ToString("X16", CultureInfo.InvariantCulture) : value.ToString(CultureInfo.InvariantCulture);
        }

        // Writes text as the node's value into data (a copy of the body).
        public static void Put(byte[] data, Node node, string text)
        {
            text = (text ?? "").Trim();
            ulong value;
            bool ok;
            if (node.Type == 9)
            {
                float number;
                ok = float.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out number) && !float.IsNaN(number) && !float.IsInfinity(number);
                value = BitConverter.ToUInt32(BitConverter.GetBytes(number), 0);
            }
            else if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                ok = ulong.TryParse(text.Substring(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);
            }
            else
            {
                ok = ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
            }
            ulong top = (node.Type == 0) ? 1UL : (node.Size == 1) ? 255UL : (node.Size == 4) ? uint.MaxValue : ulong.MaxValue;
            SaveGame.Require(ok && value <= top, node.Path + ": \"" + text + "\" is not a valid value (" + node.Kind + ").");
            for (int i = node.Size - 1; i >= 0; i--)
            {
                data[node.Offset + i] = (byte) value;
                value >>= 8;
            }
        }
    }

    // Career values, cars added and removed, checks and backups (2026-12-24, user: "auto selezionata, livello, soldi,
    // garage"; an FM3 career whose car in use came from an uninstalled package no longer started).
    public sealed partial class SaveGame
    {
        public sealed class Career
        {
            public byte[] Raw;            // the file as shown: a write stops when the game saved since
            public long Credits;
            public long Level;
            public long Car;              // slot of the car in use
            public long? Xp;              // FM2 has none: its level follows TotalWinnings (PlayerLevelDef holds credits)
            public long? RewardedLevel;   // FM4 and later: the last level whose gift cars were given
            public ProfileTree Fields;
        }

        public Career ReadCareer()
        {
            string path;
            SaveContainer profile = this.Read(false, out path);
            Career career = new Career();
            career.Raw = profile.Raw;
            career.Fields = ProfileTree.Read(profile.Body);
            career.Credits = SaveContainer.BigEndian(profile.Body, profile.Field("Credits"));
            career.Level = SaveContainer.BigEndian(profile.Body, profile.Field("Level"));
            career.Car = SaveContainer.BigEndian(profile.Body, profile.Field("CareerCar"));
            string xp = (this.Game == "FM2") ? "TotalWinnings" : "XP";
            career.Xp = profile.HasField(xp) ? (long?) SaveContainer.BigEndian(profile.Body, profile.Field(xp)) : null;
            career.RewardedLevel = profile.HasField("LastRewardedLevel") ? (long?) SaveContainer.BigEndian(profile.Body, profile.Field("LastRewardedLevel")) : null;
            return career;
        }

        // Writes profile fields (path -> text) in one go. Returns the backup folder, null when nothing changes.
        public string WriteFields(Career shown, IDictionary<string, string> values)
        {
            using (this.Lock())
            {
                string path;
                SaveContainer profile = this.Read(false, out path);
                Require(SaveContainer.Same(profile.Raw, shown.Raw), "The game saved meanwhile: reload and try again.");
                ProfileTree tree = ProfileTree.Read(profile.Body);
                byte[] body = (byte[]) profile.Body.Clone();
                foreach (KeyValuePair<string, string> value in values)
                {
                    ProfileTree.Node node = tree.Find(value.Key);
                    Require(node != null, "Profile field not recognised: " + value.Key);
                    ProfileTree.Put(body, node, value.Value);
                }
                if (values.ContainsKey("Main/CareerCar"))
                {
                    long slot = SaveContainer.BigEndian(body, tree.Find("Main/CareerCar").Offset);
                    Require(this.Cars().Exists(delegate(Car c) { return c.Slot == slot; }), "No car in garage slot " + slot + ".");
                }
                if (SaveContainer.Same(body, profile.Body))
                {
                    return null;
                }
                byte[] raw = profile.Encode(body);
                Require(SaveContainer.Same(profile.Reopen(raw).Body, body), "The profile did not read back.");
                return this.Install(path, profile.Raw, raw);
            }
        }

        // Every table that names a garage slot: the garage, the bought parts and those a title update adds
        // (Career_Nitrous, Career_TuParts...: any table with a GarageId column).
        private static List<string[]> SlotTables(SqliteDatabase db)
        {
            List<string[]> found = new List<string[]>();
            found.Add(new string[] { "Career_Garage", "Id" });
            foreach (object[] row in db.Query("SELECT name FROM sqlite_master WHERE type = 'table' ORDER BY name").Rows)
            {
                string table = (string) row[0];
                foreach (object[] column in db.Query("PRAGMA table_info(" + SqliteDatabase.Quote(table) + ")").Rows)
                {
                    if (string.Equals(column[1] as string, "GarageId", StringComparison.OrdinalIgnoreCase))
                    {
                        found.Add(new string[] { table, "GarageId" });
                    }
                }
            }
            return found;
        }

        // Adds the stock car carId (from the game's gamedb.slt) to the garage. Returns the slot; backup = its folder.
        public long Add(string gameDb, long carId, out string backup)
        {
            using (SqliteDatabase catalog = SqliteDatabase.FromBytes(File.ReadAllBytes(gameDb)))
            {
                return this.Add(catalog, new long[] { carId }, false, out backup)[0];
            }
        }

        // Adds stock cars, one new slot each, in one write. again = a car already owned may come a second time.
        public List<long> Add(SqliteDatabase catalog, IEnumerable<long> carIds, bool again, out string backup)
        {
            using (this.Lock())
            {
                string path;
                SaveContainer garage = this.Read(true, out path);
                List<long> slots = new List<long>();
                using (SqliteDatabase db = UnpackDb(garage.Body))
                {
                    foreach (long carId in carIds)
                    {
                        Require(again || db.Scalar("SELECT 1 FROM Career_Garage WHERE CarId = ?", carId) == null, "This car is already in the garage.");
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
                        slots.Add(slot);
                    }
                    Require(slots.Count > 0, "No car chosen.");
                    backup = this.WriteGarage(path, garage, db);
                }
                return slots;
            }
        }

        // Removes the car of a slot (and its bought parts). Not the car in use, not the last one.
        public string Remove(long slot, long carId)
        {
            return this.Remove(new Car[] { new Car { Slot = slot, CarId = carId } }, null);
        }

        // Removes cars with everything that names their slots. next = the slot the player drives afterwards, needed when the
        // car in use is one of them. Garage and profile change together, through the journal of Move.
        public string Remove(IList<Car> cars, long? next)
        {
            using (this.Lock())
            {
                this.Recover();
                string profilePath, garagePath;
                SaveContainer profile = this.Read(false, out profilePath);
                SaveContainer garage = this.Read(true, out garagePath);
                Dictionary<string, byte[][]> changes = new Dictionary<string, byte[][]>(StringComparer.OrdinalIgnoreCase);
                HashSet<long> gone = new HashSet<long>();
                using (SqliteDatabase db = UnpackDb(garage.Body))
                {
                    List<string[]> tables = SlotTables(db);
                    foreach (Car car in cars)
                    {
                        Require(db.Execute("DELETE FROM Career_Garage WHERE Id = ? AND CarId = ?", car.Slot, car.CarId) == 1, "The slot changed: reload the garage.");
                        foreach (string[] table in tables)
                        {
                            db.Execute("DELETE FROM " + SqliteDatabase.Quote(table[0]) + " WHERE " + SqliteDatabase.Quote(table[1]) + " = ?", car.Slot);
                        }
                        gone.Add(car.Slot);
                    }
                    Require(Convert.ToInt64(db.Scalar("SELECT count(*) FROM Career_Garage")) > 0, "The garage must keep at least one car.");
                    byte[] body = (byte[]) profile.Body.Clone();
                    long active = SaveContainer.BigEndian(body, profile.Field("CareerCar"));
                    if (gone.Contains(active) || next.HasValue)
                    {
                        Require(next.HasValue, "This car is in use: pick another car first (Drive This Car).");
                        Require(db.Scalar("SELECT 1 FROM Career_Garage WHERE Id = ?", next.Value) != null, "No car in garage slot " + next.Value + ".");
                        SaveContainer.PutBigEndian(body, profile.Field("CareerCar"), (uint) next.Value);
                        active = next.Value;
                    }
                    // FH: the car the running statistics belong to, FH2: the last one driven online (0 = none).
                    foreach (string field in new string[] { "CurrentStatsCar", "LastMultiplayerCar" })
                    {
                        if (profile.HasField(field) && gone.Contains(SaveContainer.BigEndian(body, profile.Field(field))))
                        {
                            SaveContainer.PutBigEndian(body, profile.Field(field), (field == "CurrentStatsCar") ? (uint) active : 0);
                        }
                    }
                    byte[] encoded = garage.Encode(PackDb(db));
                    CheckGarage(garage.Reopen(encoded), db);
                    changes["PlayerDatabase"] = new byte[][] { garage.Raw, encoded };
                    if (!SaveContainer.Same(body, profile.Body))
                    {
                        byte[] raw = profile.Encode(body);
                        Require(SaveContainer.Same(profile.Reopen(raw).Body, body), "The profile did not read back.");
                        changes["ForzaProfile"] = new byte[][] { profile.Raw, raw };
                    }
                }
                return this.Commit(changes);
            }
        }

        public sealed class Finding
        {
            public bool Serious;     // the game may not start or load the garage
            public string Text;
        }

        // What is wrong in the save, against the cars the game has (catalog null = only what the save says of itself).
        public List<Finding> Check(Career career, SaveCatalog catalog)
        {
            List<Finding> found = new List<Finding>();
            Action<bool, string> add = delegate(bool serious, string text) { found.Add(new Finding { Serious = serious, Text = text }); };
            string path;
            SaveContainer garage = this.Read(true, out path);
            using (SqliteDatabase db = UnpackDb(garage.Body))
            {
                if (Convert.ToString(db.Scalar("PRAGMA integrity_check"), CultureInfo.InvariantCulture) != "ok")
                {
                    add(true, "The garage database is damaged (integrity check).");
                }
                List<object[]> rows = db.Query("SELECT Id, CarId, Thumbnail, LiveryFileName FROM Career_Garage ORDER BY Id").Rows;
                bool driving = false;
                foreach (object[] row in rows)
                {
                    long slot = Convert.ToInt64(row[0]), id = Convert.ToInt64(row[1]);
                    driving |= slot == career.Car;
                    if (catalog != null && !catalog.Cars.ContainsKey(id))
                    {
                        string where = catalog.FoundElsewhere(id);
                        add(true, "Slot " + slot + ": car " + id + " is not in the game, its packages or its title update" + (where == null ? "" : " (only in " + where + ")")
                            + (slot == career.Car ? ". It is the CAR IN USE: the game cannot start the career." : "."));
                    }
                    foreach (int column in new int[] { 2, 3 })
                    {
                        Match file = Regex.Match((row[column] as string) ?? "", @"^(?:([0-9A-Fa-f]{16}):\\)?((?:Thumbnails|Liveries)\\[^\\]+)$");
                        if (file.Success && !File.Exists(Path.Combine(this.Folder, file.Groups[2].Value)))
                        {
                            add(false, "Slot " + slot + ": " + file.Groups[2].Value + " is missing.");
                        }
                    }
                }
                if (catalog != null && catalog.Notes.Count > 0)
                {
                    add(false, "Some packages could not be read, their cars look missing: " + string.Join("; ", catalog.Notes.ToArray()));
                }
                if (rows.Count == 0)
                {
                    add(true, "The garage is empty.");
                }
                else if (!driving)
                {
                    add(true, "The car in use is slot " + career.Car + ", which is empty.");
                }
                foreach (string[] table in SlotTables(db))
                {
                    if (table[0] == "Career_Garage")
                    {
                        continue;
                    }
                    long lost = Convert.ToInt64(db.Scalar("SELECT count(*) FROM " + SqliteDatabase.Quote(table[0]) + " WHERE " + SqliteDatabase.Quote(table[1]) + " NOT IN (SELECT Id FROM Career_Garage)"));
                    if (lost > 0)
                    {
                        add(false, table[0] + ": " + lost + " rows of cars no longer in the garage.");
                    }
                }
            }
            if (catalog != null && career.Xp.HasValue && catalog.Levels.Count > 1)
            {
                long level = catalog.LevelOf(career.Xp.Value);
                if (level != career.Level && !(career.Level < catalog.Levels.Count && catalog.Levels[(int) career.Level] == career.Xp.Value))
                {
                    add(false, "Level " + career.Level + " does not match the experience: " + career.Xp.Value.ToString("N0", CultureInfo.InvariantCulture) + " points are level " + level + ".");
                }
            }
            return found;
        }

        // The backups of this game, newest first.
        public List<string> Backups()
        {
            List<string> folders = new List<string>();
            if (Directory.Exists(this.BackupRoot))
            {
                folders.AddRange(Directory.GetDirectories(this.BackupRoot));
                folders.Sort(delegate(string a, string b) { return string.CompareOrdinal(b, a); });
            }
            return folders;
        }

        // Puts the files of a backup back (the present ones are backed up first). Returns the new backup folder.
        // The profile and the garage must be readable: a damaged copy never replaces a good one.
        public string Restore(string backup)
        {
            using (this.Lock())
            {
                this.Recover();
                Require(string.Equals(Path.GetDirectoryName(Path.GetFullPath(backup)), Path.GetFullPath(this.BackupRoot), StringComparison.OrdinalIgnoreCase), "Backup path not valid.");
                Dictionary<string, byte[][]> changes = new Dictionary<string, byte[][]>(StringComparer.OrdinalIgnoreCase);
                bool differs = false;
                foreach (string file in Directory.GetFiles(backup, "*", SearchOption.AllDirectories))
                {
                    string name = file.Substring(backup.TrimEnd('\\').Length + 1);
                    if (name.Equals("spostamento.json", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    byte[] data = File.ReadAllBytes(file);
                    if (name.Equals("ForzaProfile", StringComparison.OrdinalIgnoreCase) || name.Equals("PlayerDatabase", StringComparison.OrdinalIgnoreCase))
                    {
                        new SaveContainer(this.Game, this.Xuid, data, name.Equals("PlayerDatabase", StringComparison.OrdinalIgnoreCase));
                    }
                    byte[] now = ReadOrNull(Path.Combine(this.Folder, name));
                    differs |= !SaveContainer.Same(now, data);
                    changes[name] = new byte[][] { now, data };
                }
                Require(changes.Count > 0, "This backup holds no files.");
                Require(differs, "The save is already as in this backup.");
                return this.Commit(changes);
            }
        }
    }
}
