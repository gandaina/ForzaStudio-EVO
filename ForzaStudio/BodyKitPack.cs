using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace ForzaStudio
{
    // Body kit packs of FM4 (user 2026-12-25): kits of one car sold in the upgrade shop, in a DLC package of their own. The game's files
    // are never changed. The rules were found by hand on the Supra RZ (three kits) and the RX-7 97 (two), both checked in game:
    //
    //   A kit is one more body of the car: a row of List_UpgradeCarBody (IsStock 0) and one of Data_CarBody, Id = car * 1000 + n.
    //   Every table List_UpgradeCarBody<X> has rows per body: the stock body's are copied, Id + 100 * n. Hood, bumpers and skirts have
    //   only the stock row, whose PartsStringId is a text of the kit: the shop's own bumpers do not go on a kit.
    //   The parts of every kit are in the car's three models under one more letter (bodyx, bumperFx). List_PartsStrings says what is
    //   seen: "Hoodx,-body,bodyx" shows hoodx and bodyx and hides body. A part no text names is ALWAYS seen, so the parts of a kit
    //   taken out leave the models too (Clean). Texts of up to 82 characters are proven (MaxText).
    //   The shop shows a tile per row of Upgrades (TypeId 38), found by its Level: each kit has a level no other kit of any car has.
    //   CameraOverrides: with more than one body row the game does not read CarPartPositions (823C3A10) and the cockpit camera ends at
    //   0,0,0, without a kit too. The car's override = its steering wheel point (PartId 9) + the offset it had.
    //   Upgrades.str goes whole into the pack: it is the game's with every installed pack's strings and the title update's.
    //   The rows are copied from the title update's gamedb.slt when there is one: it replaces the game's and may have more rows.
    //
    // FM3, FH1 and FH2 (goal 22, 2026-12-29) have the same tables, rows and part names, and none of their cars has a second body: the same
    // rows are written. The project keeps the models in FM4's form (GameForm); Build puts the changed parts into the car's own files.
    // FM3 has no CarPartPositions row for the steering wheel: its camera row is not touched. None of the three seen in game yet.
    //
    // The package is written as the rim packs are (RimPack): one STFS file, <offer>_pri_999.zip. Its marker has kits=<count>, kitcar=<car>.
    internal sealed class BodyKitPack
    {
        public const string KitsKey = "kits";
        public const string CarKey = "kitcar";
        private const string EmptyKey = "empty";
        private const string ModPackKey = "modpack", ModPackInside = "ForzaStudioModPack.bin";      // the mod pack the kits are made on, in the package: it comes back with Uninstall
        public const int MaxText = 82;
        public const long DefaultPrice = 5000;
        private const string TextTable = "Upgrades";
        private const long BodyType = 38, BodyUpgrade = 144;        // UpgradeTypes "body kit", Upgrades of its level 1
        private const string KitIcon = "\\Kits\\bodykit";
        private const string BodyTable = "List_UpgradeCarBody";
        private const string WingTable = "List_UpgradeRearWing";
        private static readonly string[] Slots = { "Hood", "FrontBumper", "RearBumper", "SideSkirt" };
        private static readonly string[] SlotParts = { "hood", "bumperF", "bumperR", "skirt" };
        public static readonly string[] ModelFiles = { "", "_lod0", "_cockpit" };
        private static readonly Regex Lettered = new Regex("^(bumperF|bumperR|skirtL|skirtR|hood|wing|exhaust|exhaustL|exhaustR|undercarriage)([a-z])$");

        public enum State { Stock, Kit, Hidden }

        // A part of the car a kit can replace: the stock one, or (Stock false) one of the shop's when the stock car has none (skirts).
        public sealed class Piece
        {
            public string Name;         // in the models
            public string Base;         // without the letter: the kit's is Base + letter
            public bool Stock;
        }

        public sealed class Text
        {
            public int Key;                 // in Upgrades.str, 0 = not given yet
            public string Entry;            // the string's own name
            public string Value;
            public Dictionary<string, string> Other;       // by language, as read from a pack; null: Value in every language
        }

        public sealed class Kit
        {
            public long Body, Level, Upgrade;       // 0 = not given yet
            public long[] TextIds;                  // List_PartsStrings
            public string[] Texts;                  // as they are in the pack; null: made again from Show and Hide
            public char Letter;
            public Text Name = new Text(), Description = new Text();
            public long Maker;
            public long Price = DefaultPrice;
            public double Front, Rear;              // Data_CarBody.ModelFrontTrackOuter / ModelRearTrackOuter, metres
            public List<string> Show = new List<string>();      // the kit's parts
            public List<string> Hide = new List<string>();      // stock parts
        }

        public sealed class Project
        {
            public string File;             // the installed package (a file or a folder), null = new
            public int Offer;
            public string Media;
            public long Car;
            public bool InGame;             // the car is in the game folder, not in a package
            public double Front, Rear;      // the stock body's
            public List<Kit> Kits = new List<Kit>();
            public Dictionary<string, byte[]> Stock = new Dictionary<string, byte[]>();      // by ModelFiles
            internal readonly Dictionary<string, byte[]> Native = new Dictionary<string, byte[]>(), Form = new Dictionary<string, byte[]>();     // the car's own files (the game's or the pack's), and them in FM4's form
            public Dictionary<string, byte[]> Models = new Dictionary<string, byte[]>();     // with the parts of the kits
            public Dictionary<string, byte[]> Others = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);    // what else the package holds, by path
            public List<Piece> Pieces = new List<Piece>();
            public HashSet<string> Empty = new HashSet<string>(StringComparer.OrdinalIgnoreCase);    // parts that wait for a model
            public HashSet<string> Loose = new HashSet<string>(StringComparer.OrdinalIgnoreCase);    // parts the package came with that no kit names: always seen, not ours to drop
            public byte[] Settings;         // shadersettings.xml of the car, for the preview
            public Dictionary<string, byte[]> Atlas = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);     // the car's own nodamage*.xds and damage*.xds, by name
            internal byte[] Database;       // the game's with the car's own package, and with the mod pack's rows
            internal byte[] ModPackFile;    // the mod pack the kits are made on, whole; null = the car as the game has it
            internal string ModPackName;    // its file name
            internal byte[] ModPackRows;    // its database, null when it has none
            internal HashSet<string> Added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);      // parts of the mod pack the game's car does not have

            public bool OnModPack
            {
                get { return this.ModPackFile != null; }
            }
        }

        public readonly ForzaGame Game;
        public readonly string Root;
        public readonly string Content;
        internal string Output;                     // for the checks: where Build writes instead of Content
        public readonly bool TitleUpdate;           // its database is the one used
        private readonly byte[] gameDb;
        private readonly Dictionary<string, byte[]> updateTexts = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);     // Upgrades.str by language
        private List<KeyValuePair<string, DlcSource>> packages;

        public BodyKitPack(string root, string content, ForzaGame game)
        {
            this.Game = game;
            this.Root = root;
            this.Content = content;
            string db = Path.Combine(Path.Combine(Path.Combine(root, "Media"), "db"), "gamedb.slt");
            if (!File.Exists(db))
            {
                throw new InvalidDataException("The game's gamedb.slt was not found (" + db + ").");
            }
            byte[] update = this.ReadTitleUpdate();
            this.TitleUpdate = update != null;
            this.gameDb = update ?? File.ReadAllBytes(db);
        }

        internal byte[] Database
        {
            get { return this.gameDb; }
        }

        // The title update's gamedb.slt (null: none) and its Upgrades.str.
        private byte[] ReadTitleUpdate()
        {
            byte[] found = null;
            string texts = "^stringtables/([^/]+)/" + TextTable.ToLowerInvariant() + "\\.str$";
            foreach (KeyValuePair<string, byte[]> file in ForzaStudio.TitleUpdate.Read(this.Content, delegate(string path) { return path == ForzaStudio.TitleUpdate.Database || Regex.IsMatch(path, texts); }))
            {
                Match text = Regex.Match(file.Key, texts);
                if (text.Success)
                {
                    this.updateTexts[text.Groups[1].Value] = file.Value;
                }
                else
                {
                    found = file.Value;
                }
            }
            return found;
        }

        #region The installed packages

        // Every package of the content folder that can be read, the mod packs too: file (or folder) and source.
        private List<KeyValuePair<string, DlcSource>> Packages()
        {
            if (this.packages == null)
            {
                this.packages = new List<KeyValuePair<string, DlcSource>>();
                if (this.Content != null && Directory.Exists(this.Content))
                {
                    foreach (string item in Directory.GetFileSystemEntries(this.Content))
                    {
                        try
                        {
                            DlcSource source = OpenAny(item);
                            if (source != null)
                            {
                                this.packages.Add(new KeyValuePair<string, DlcSource>(item, source));
                            }
                        }
                        catch (Exception)
                        {
                            // a package that cannot be read holds no car for this window
                        }
                    }
                }
            }
            return this.packages;
        }

        private static DlcSource OpenAny(string item)
        {
            return Directory.Exists(item) ? DlcSource.Open(item) : StfsReader.IsPackage(item) ? DlcSource.OpenPackage(item, true) : null;
        }

        // A package a car comes from: FM4's disc 2 (no database of its own) or a pack whose database has the car. Any other one with the
        // car's files changes a car that is elsewhere (mod packs, kits).
        private static bool IsOrigin(KeyValuePair<string, DlcSource> package, string media)
        {
            if (File.Exists(package.Key) && ModPack.IsModPack(package.Key))
            {
                return false;
            }
            byte[] merge = package.Value.Merge();
            if (merge == null)
            {
                return true;
            }
            using (SqliteDatabase db = SqliteDatabase.FromBytes(merge))
            {
                return DbIds.HasTable(db, "Data_Car") && db.Scalar("SELECT 1 FROM Data_Car WHERE MediaName = ? COLLATE NOCASE", media) != null;
            }
        }

        private List<KeyValuePair<string, DlcSource>> With(string media)
        {
            return this.Packages().FindAll(delegate(KeyValuePair<string, DlcSource> p)
            {
                return p.Value.CarFolders().Exists(delegate(string c) { return c.Equals(media, StringComparison.OrdinalIgnoreCase); });
            });
        }

        // The cars whose models are at hand, in the game folder or in an installed package.
        public HashSet<string> CarsAtHand()
        {
            HashSet<string> cars = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string folder = Path.Combine(Path.Combine(this.Root, "Media"), "cars");
            if (Directory.Exists(folder))
            {
                foreach (string zip in Directory.GetFiles(folder, "*.zip"))
                {
                    cars.Add(Path.GetFileNameWithoutExtension(zip));
                }
                foreach (string sub in Directory.GetDirectories(folder))
                {
                    cars.Add(Path.GetFileName(sub));
                }
            }
            foreach (KeyValuePair<string, DlcSource> package in this.Packages())
            {
                foreach (string car in package.Value.CarFolders())
                {
                    if (!cars.Contains(car) && IsOrigin(package, car))
                    {
                        cars.Add(car);
                    }
                }
            }
            return cars;
        }

        // Another package that changes the same car, or null: only one of the two would be seen in game.
        public string Rival(Project project)
        {
            foreach (KeyValuePair<string, DlcSource> package in this.With(project.Media))
            {
                if (!SamePath(package.Key, project.File) && !IsOrigin(package, project.Media))
                {
                    string name = package.Value.Title;
                    return string.IsNullOrEmpty(name) ? Path.GetFileName(package.Key) : name;
                }
            }
            return null;
        }

        private static bool SamePath(string a, string b)
        {
            return a != null && b != null && string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
        }

        // The kit packs of the content folder: name -> file. A package with more bodies for a car and no marker (made by hand) counts too.
        public SortedDictionary<string, string> Installed()
        {
            SortedDictionary<string, string> found = new SortedDictionary<string, string>(StringComparer.CurrentCultureIgnoreCase);
            foreach (KeyValuePair<string, DlcSource> package in this.Packages())
            {
                Dictionary<string, string> marker = File.Exists(package.Key) ? ModPack.Marker(package.Key) : null;
                if (marker != null)
                {
                    if (marker.ContainsKey(KitsKey))
                    {
                        found[marker["car"]] = package.Key;
                    }
                    continue;
                }
                if (!Directory.Exists(package.Key))
                {
                    continue;
                }
                byte[] merge = package.Value.Merge();
                if (merge == null)
                {
                    continue;
                }
                using (SqliteDatabase db = SqliteDatabase.FromBytes(merge))
                {
                    if (DbIds.HasTable(db, BodyTable) && !DbIds.HasTable(db, "Data_Car") && db.Scalar("SELECT 1 FROM " + BodyTable + " WHERE IsStock = 0") != null)
                    {
                        string name = string.IsNullOrEmpty(package.Value.Title) ? Path.GetFileName(package.Key) : package.Value.Title;
                        found[found.ContainsKey(name) ? name + " (" + Path.GetFileName(package.Key) + ")" : name] = package.Key;
                    }
                }
            }
            return found;
        }

        // Another look at the content folder.
        public void Refresh()
        {
            this.packages = null;
        }

        #endregion

        // The part makers for the list: those whose logo the game has (known, from RimPack) and any other a kit of the project uses.
        public List<KeyValuePair<long, string>> Makers(List<RimPack.Maker> known, Project project)
        {
            List<KeyValuePair<long, string>> makers = new List<KeyValuePair<long, string>>();
            foreach (RimPack.Maker maker in known)
            {
                if (maker.Id > 0 && !maker.Carried)
                {
                    makers.Add(new KeyValuePair<long, string>(maker.Id, maker.Name));
                }
            }
            if (project != null)
            {
                StringTable texts = null;
                foreach (Kit kit in project.Kits)
                {
                    if (makers.Exists(delegate(KeyValuePair<long, string> m) { return m.Key == kit.Maker; }))
                    {
                        continue;
                    }
                    using (SqliteDatabase db = SqliteDatabase.FromBytes(project.Database))
                    {
                        texts = texts ?? StringTable.Load(this.Root, "EN");
                        string name = texts.Lookup("List_PartManufacturer", "PartManufacturer", db.Scalar("SELECT PartManufacturer FROM List_PartManufacturer WHERE Id = ?", kit.Maker) as string);
                        makers.Add(new KeyValuePair<long, string>(kit.Maker, string.IsNullOrEmpty(name) ? "Maker " + Str(kit.Maker) : name));
                    }
                }
            }
            makers.Sort(delegate(KeyValuePair<long, string> a, KeyValuePair<long, string> b) { return string.Compare(a.Value, b.Value, StringComparison.CurrentCultureIgnoreCase); });
            return makers;
        }

        #region A project

        // The car without kits: as its mod pack has it when one is installed (user 2026-12-31: the game shows one package per car, so the
        // kit pack takes the mod pack's place with all it holds), else as it is in the game.
        public Project Start(string media)
        {
            string mod = ModPack.Find(this.Content, media);
            if (mod == null || ModPack.Marker(mod).ContainsKey(KitsKey))
            {
                return this.Start(media, null, null);
            }
            Project project = this.Start(media, File.ReadAllBytes(mod), mod);
            project.File = mod;         // Build writes in its place
            return project;
        }

        // modPack: the mod pack to start from, name: its file; null = the game's car.
        private Project Start(string media, byte[] modPack, string name)
        {
            Project project = new Project();
            project.Media = media;
            string path = GamePaths.FindCar(this.Root, media);
            Dictionary<string, Func<byte[]>> files = new Dictionary<string, Func<byte[]>>(StringComparer.OrdinalIgnoreCase);
            project.Database = this.gameDb;
            if (path != null)
            {
                project.InGame = true;
                ForzaZip zip = Directory.Exists(path) ? ForzaZip.OpenFolder(path) : new ForzaZip(path);
                foreach (ForzaZip.Entry entry in zip.Entries)
                {
                    ForzaZip.Entry one = entry;
                    files[entry.Name.Replace('\\', '/')] = delegate { return zip.Read(one); };
                }
            }
            else
            {
                List<KeyValuePair<string, DlcSource>> origins = this.With(media).FindAll(delegate(KeyValuePair<string, DlcSource> p) { return IsOrigin(p, media); });
                if (origins.Count == 0)
                {
                    throw new InvalidDataException(media + " is neither in the game folder nor in an installed package.");
                }
                DlcSource source = origins[0].Value;
                string folder = "media/cars/" + media + "/";
                foreach (KeyValuePair<string, Func<byte[]>> file in source.GameFiles())
                {
                    if (file.Key.StartsWith(folder, StringComparison.OrdinalIgnoreCase))
                    {
                        files[file.Key.Substring(folder.Length)] = file.Value;
                    }
                }
                byte[] merge = source.Merge();
                if (merge != null)
                {
                    project.Database = ModCarDb.Apply(this.gameDb, new List<byte[]> { merge });
                }
            }
            if (modPack != null)
            {
                this.StartFrom(project, files, modPack, name);
            }
            foreach (string key in ModelFiles)
            {
                Func<byte[]> read;
                if (files.TryGetValue(media + key + ".carbin", out read))
                {
                    project.Native[key] = read();
                    project.Form[key] = project.Stock[key] = project.Models[key] = GameForm.ToMotorsport4(project.Native[key]);
                }
            }
            if (!project.Stock.ContainsKey(""))
            {
                throw new InvalidDataException(media + " has no model (" + media + ".carbin).");
            }
            foreach (KeyValuePair<string, Func<byte[]>> file in files)
            {
                if (KitAtlas.IsAtlas(file.Key))
                {
                    project.Atlas[file.Key.ToLowerInvariant()] = file.Value();
                }
            }
            Func<byte[]> settings;
            project.Settings = files.TryGetValue("shadersettings.xml", out settings) ? settings() : null;
            using (SqliteDatabase db = SqliteDatabase.FromBytes(project.Database))
            {
                project.Car = NewPart.CarId(db, media);
                Dictionary<string, object> body = ReadRow(db, "Data_CarBody", "Id", StockBody(db, project.Car));
                project.Front = Convert.ToDouble(body["ModelFrontTrackOuter"], CultureInfo.InvariantCulture);
                project.Rear = Convert.ToDouble(body["ModelRearTrackOuter"], CultureInfo.InvariantCulture);
            }
            FindPieces(project);
            return project;
        }

        // The mod pack's files over the game's, its rows in the database; what it holds besides the models goes in the kit pack as it is.
        private void StartFrom(Project project, Dictionary<string, Func<byte[]>> files, byte[] modPack, string name)
        {
            string folder = Path.Combine(Path.Combine(Path.GetTempPath(), "ForzaStudio"), "KitModPack"), file;
            Directory.CreateDirectory(folder);
            using (System.Security.Cryptography.SHA1 hash = System.Security.Cryptography.SHA1.Create())
            {
                file = Path.Combine(folder, BitConverter.ToString(hash.ComputeHash(modPack)).Replace("-", ""));
            }
            if (!File.Exists(file) || new FileInfo(file).Length != modPack.Length)
            {
                File.WriteAllBytes(file, modPack);
            }
            Dictionary<string, string> marker = ModPack.Marker(file);
            DlcSource source = OpenAny(file);
            if (marker == null || source == null)
            {
                throw new InvalidDataException("The mod pack of " + project.Media + " cannot be read.");
            }
            project.ModPackFile = modPack;
            project.ModPackName = Path.GetFileName(name);
            project.ModPackRows = ModPack.ReadMerge(file);
            string offer;
            int.TryParse(marker.TryGetValue("offer", out offer) ? offer : "", NumberStyles.None, CultureInfo.InvariantCulture, out project.Offer);
            if (project.ModPackRows != null)
            {
                project.Database = ModCarDb.Apply(project.Database, new List<byte[]> { project.ModPackRows });
            }
            HashSet<string> game = new HashSet<string>(StringComparer.OrdinalIgnoreCase), own = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string car = "media/cars/" + project.Media.ToLowerInvariant() + "/";
            foreach (string key in ModelFiles)
            {
                Func<byte[]> read;
                string model = project.Media + key + ".carbin";
                if (files.TryGetValue(model, out read))
                {
                    game.UnionWith(NewPart.Names(read()));
                }
            }
            foreach (KeyValuePair<string, Func<byte[]>> one in source.GameFiles())
            {
                string path = one.Key.ToLowerInvariant();
                if (path.StartsWith("media/db/", StringComparison.Ordinal) || path.IndexOf("stringtables/", StringComparison.Ordinal) >= 0 || path.IndexOf('/') < 0)
                {
                    continue;       // the rows are written with the kits'; the names of a DLC car are in its own package
                }
                string inside = path.StartsWith(car, StringComparison.Ordinal) ? path.Substring(car.Length) : null;
                string key = (inside == null) ? null : Array.Find(ModelFiles, delegate(string k) { return inside.Equals(project.Media + k + ".carbin", StringComparison.OrdinalIgnoreCase); });
                if (inside != null)
                {
                    files[inside] = one.Value;
                }
                if (key != null)
                {
                    own.UnionWith(NewPart.Names(one.Value()));
                }
                else
                {
                    project.Others[path] = one.Value();
                }
            }
            own.ExceptWith(game);
            project.Added = own;
        }

        private static long StockBody(SqliteDatabase db, long car)
        {
            object id = db.Scalar("SELECT CarBodyID FROM " + BodyTable + " WHERE Ordinal = ? AND IsStock = 1", car);
            if (id == null || id == DBNull.Value)
            {
                throw new InvalidDataException("The car " + car.ToString(CultureInfo.InvariantCulture) + " has no stock body in " + BodyTable + ".");
            }
            return Convert.ToInt64(id, CultureInfo.InvariantCulture);
        }

        private static Dictionary<string, object> ReadRow(SqliteDatabase db, string table, string key, object value)
        {
            List<Dictionary<string, object>> rows = ReadRows(db, table, SqliteDatabase.Quote(key) + " = ?", value);
            if (rows.Count == 0)
            {
                throw new InvalidDataException(table + " has no row " + key + " = " + value + ".");
            }
            return rows[0];
        }

        private static List<Dictionary<string, object>> ReadRows(SqliteDatabase db, string table, string where, params object[] values)
        {
            SqliteDatabase.Result result = db.Query("SELECT * FROM " + SqliteDatabase.Quote(table) + " WHERE " + where, values);
            return result.Rows.ConvertAll<Dictionary<string, object>>(delegate(object[] row)
            {
                Dictionary<string, object> read = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < result.Columns.Length; i++)
                {
                    read[result.Columns[i]] = row[i];
                }
                return read;
            });
        }

        // What a kit can replace: every part the stock car shows. The shop's own parts and the race ones, the needles and the tyre stay out.
        private static void FindPieces(Project project)
        {
            List<string> names = new List<string>();
            foreach (string key in ModelFiles)
            {
                if (project.Stock.ContainsKey(key))
                {
                    foreach (string name in NewPart.Names(project.Stock[key]))
                    {
                        if (!Has(names, name))
                        {
                            names.Add(name);
                        }
                    }
                }
            }
            foreach (string name in names)
            {
                if (project.Added.Contains(name) || name.EndsWith("race", StringComparison.OrdinalIgnoreCase) || name.StartsWith("lexan", StringComparison.OrdinalIgnoreCase)
                    || name.Equals("wheel", StringComparison.OrdinalIgnoreCase) || (name.IndexOf('_') >= 0 && !name.Equals("steering_wheel", StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }
                Match lettered = Lettered.Match(name);
                Piece piece = new Piece();
                piece.Name = name;
                piece.Base = lettered.Success ? lettered.Groups[1].Value : name;
                piece.Stock = !lettered.Success || lettered.Groups[2].Value == "a";
                if (!piece.Stock && (Has(names, piece.Base + "a") || project.Pieces.Exists(delegate(Piece p) { return p.Base == piece.Base; })))
                {
                    continue;       // one of the shop's, next to the stock one
                }
                project.Pieces.Add(piece);
            }
            project.Pieces.Sort(delegate(Piece a, Piece b)
            {
                int order = Order(a) - Order(b);
                return (order != 0) ? order : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });
        }

        private static readonly string[] Outside = { "body", "hood", "trunk", "bumperF", "bumperR", "skirtL", "skirtR", "wing", "mirrorL", "mirrorR", "headlight", "taillight", "exhaust", "undercarriage", "glass", "bumperFrame" };

        private static int Order(Piece piece)
        {
            int best = Outside.Length;
            for (int i = 0; i < Outside.Length; i++)
            {
                if (piece.Base.Equals(Outside[i], StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
                if (piece.Base.StartsWith(Outside[i], StringComparison.OrdinalIgnoreCase) && (Outside[i].Length > 5))
                {
                    best = i;
                }
            }
            return best;
        }

        // Proposed for a new kit: the panels; the lights, the glass and the cabin stay the car's.
        public static bool Usual(Piece piece)
        {
            return Order(piece) <= 9;
        }

        private static bool Has(List<string> names, string name)
        {
            return names.Exists(delegate(string n) { return n.Equals(name, StringComparison.OrdinalIgnoreCase); });
        }

        private static bool Remove(List<string> names, string name)
        {
            return names.RemoveAll(delegate(string n) { return n.Equals(name, StringComparison.OrdinalIgnoreCase); }) > 0;
        }

        private static int SlotOf(string part)
        {
            Match match = Regex.Match(part, "^(hood|bumperF|bumperR|skirt[LR]?)[a-z]$", RegexOptions.IgnoreCase);
            return match.Success ? Array.FindIndex(SlotParts, delegate(string s) { return match.Groups[1].Value.StartsWith(s, StringComparison.OrdinalIgnoreCase); }) : -1;
        }

        // The kit's part in place of the piece, or null. Any letter: two kits may share a part (the RX-7's interiorx).
        public static string Shown(Kit kit, Piece piece)
        {
            string own = piece.Base + kit.Letter;
            return kit.Show.Find(delegate(string n) { return n.Equals(own, StringComparison.OrdinalIgnoreCase); })
                ?? kit.Show.Find(delegate(string n) { return n.Length == piece.Base.Length + 1 && n.StartsWith(piece.Base, StringComparison.OrdinalIgnoreCase); });
        }

        public static State StateOf(Kit kit, Piece piece)
        {
            return (Shown(kit, piece) != null) ? State.Kit : Has(kit.Hide, piece.Name) ? State.Hidden : State.Stock;
        }

        // The parts a kit shows that stand for no single part of the car (the RX-7's headlightRx: four of the car's in one).
        public static List<string> Extra(Project project, Kit kit)
        {
            return kit.Show.FindAll(delegate(string name)
            {
                return !project.Pieces.Exists(delegate(Piece piece) { return name.Equals(Shown(kit, piece), StringComparison.OrdinalIgnoreCase); });
            });
        }

        // The main model's parts seen with the kit on (null: the stock car).
        public static List<string> Seen(Project project, Kit kit)
        {
            List<string> seen = (kit == null) ? new List<string>() : new List<string>(kit.Show);
            foreach (string name in NewPart.Names(project.Stock[""]))
            {
                Match lettered = Lettered.Match(name);
                if (project.Added.Contains(name) || name.EndsWith("race", StringComparison.OrdinalIgnoreCase) || name.StartsWith("lexan", StringComparison.OrdinalIgnoreCase) || (lettered.Success && lettered.Groups[2].Value != "a"))
                {
                    continue;
                }
                Piece piece = project.Pieces.Find(delegate(Piece p) { return p.Name.Equals(name, StringComparison.OrdinalIgnoreCase); });
                if (kit != null && (Has(kit.Hide, name) || (piece != null && StateOf(kit, piece) != State.Stock) || (SlotOf(name) >= 0 && kit.Show.Exists(delegate(string s) { return SlotOf(s) == SlotOf(name); }))))
                {
                    continue;
                }
                seen.Add(name);
            }
            return seen;
        }

        public void SetState(Project project, Kit kit, Piece piece, State state)
        {
            if (StateOf(kit, piece) == state)
            {
                return;
            }
            string shown = Shown(kit, piece), own = piece.Base + kit.Letter;
            if (state == State.Kit)
            {
                this.Copy(project, new List<Piece> { piece }, kit.Letter, false);
            }
            if (shown != null)
            {
                Remove(kit.Show, shown);
            }
            Remove(kit.Hide, piece.Name);
            if (state == State.Kit)
            {
                kit.Show.Add(own);
            }
            if (state != State.Stock && piece.Stock)
            {
                kit.Hide.Add(piece.Name);
            }
            kit.Texts = null;
        }

        // The first letter no part of the car and no kit has, from x: the letters the shop's parts start from (a, b...) come last.
        private static char FreeLetter(Project project)
        {
            List<string> names = new List<string>();
            foreach (byte[] model in project.Models.Values)
            {
                names.AddRange(NewPart.Names(model));
            }
            foreach (char letter in "xwyzvutsrqponmlkjihgfedcb")
            {
                if (!project.Kits.Exists(delegate(Kit k) { return k.Letter == letter; })
                    && !project.Pieces.Exists(delegate(Piece p) { return Has(names, p.Base + letter); }))
                {
                    return letter;
                }
            }
            throw new InvalidOperationException("The car has no free letter for another kit.");
        }

        // An empty kit: copies of the car's own parts, with IMPORT ME on the panels when sign is on.
        public Kit AddEmpty(Project project, string name, long maker, List<Piece> pieces, bool sign)
        {
            Kit kit = new Kit();
            kit.Letter = FreeLetter(project);
            kit.Name.Value = name;
            kit.Description.Value = name;
            kit.Maker = maker;
            kit.Front = project.Front;
            kit.Rear = project.Rear;
            this.Copy(project, pieces, kit.Letter, sign);
            foreach (Piece piece in pieces)
            {
                kit.Show.Add(piece.Base + kit.Letter);
                if (piece.Stock)
                {
                    kit.Hide.Add(piece.Name);
                }
            }
            project.Kits.Add(kit);
            return kit;
        }

        // The pieces under the kit's letter in every model that has them; a part that is there already stays.
        private void Copy(Project project, List<Piece> pieces, char letter, bool sign)
        {
            Dictionary<string, byte[]> made = new Dictionary<string, byte[]>();
            foreach (KeyValuePair<string, byte[]> file in project.Models)
            {
                CarbinModel model = new CarbinModel(file.Value, true);
                bool changed = false;
                foreach (Piece piece in pieces)
                {
                    string source = FindSection(model, piece.Name), own = piece.Base + letter;
                    if (source == null || FindSection(model, own) != null)
                    {
                        continue;
                    }
                    model.DuplicateSection(source, own);
                    changed = true;
                    if (sign && NewPart.HasSignPlace(piece.Base))
                    {
                        NewPart.Sign(model, piece.Base, own);
                    }
                    if (sign)
                    {
                        project.Empty.Add(own);
                    }
                }
                if (changed)
                {
                    made[file.Key] = model.ToBytes();
                }
            }
            foreach (KeyValuePair<string, byte[]> file in made)
            {
                project.Models[file.Key] = file.Value;
            }
        }

        private static string FindSection(CarbinModel model, string name)
        {
            CarbinModel.Section section = model.Sections.Find(delegate(CarbinModel.Section s) { return s.Name.Equals(name, StringComparison.OrdinalIgnoreCase); });
            return (section == null) ? null : section.Name;
        }

        // The model files that have the part, and the LODs it has there.
        public static SortedDictionary<uint, bool> Lods(Project project, string part)
        {
            SortedDictionary<uint, bool> lods = new SortedDictionary<uint, bool>();
            foreach (byte[] data in project.Models.Values)
            {
                CarbinModel model = new CarbinModel(data, true);
                string name = FindSection(model, part);
                if (name != null)
                {
                    model.Find(name).SubSections.ForEach(delegate(CarbinModel.SubSection sub) { lods[sub.Lod] = true; });
                }
            }
            return lods;
        }

        // The materials the car's models use.
        public static List<string> Materials(Project project)
        {
            SortedDictionary<string, bool> found = new SortedDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (byte[] data in project.Models.Values)
            {
                foreach (CarbinModel.Section section in new CarbinModel(data, true).Sections)
                {
                    section.SubSections.ForEach(delegate(CarbinModel.SubSection sub) { found[sub.Name] = true; });
                }
            }
            return new List<string>(found.Keys);
        }

        // A part of a kit with another shape, in every model file that has it. map: material of the file -> material of the car (null = left out).
        // Returns the files changed; the project changes only when all went well.
        public static Dictionary<string, byte[]> WithShape(Project project, string part, ObjMesh mesh, Dictionary<string, string> map, bool fitUv, ICollection<uint> lods)
        {
            Dictionary<string, byte[]> made = new Dictionary<string, byte[]>();
            foreach (KeyValuePair<string, byte[]> file in project.Models)
            {
                CarbinModel model = new CarbinModel(file.Value, true);
                string name = FindSection(model, part);
                if (name != null && model.ReplaceGeometry(name, mesh, map, fitUv, lods, false) != null)
                {
                    made[file.Key] = model.ToBytes();
                }
            }
            return made;
        }

        // The nearest LOD of the part, in the place it has on the car.
        public static ObjMesh Shape(Project project, string part)
        {
            foreach (string key in new string[] { "_lod0", "_cockpit", "" })
            {
                byte[] data;
                if (!project.Models.TryGetValue(key, out data))
                {
                    continue;
                }
                CarbinModel model = new CarbinModel(data, true);
                string name = FindSection(model, part);
                if (name != null)
                {
                    CarbinModel.Section section = model.Find(name);
                    uint lod = uint.MaxValue;
                    section.SubSections.ForEach(delegate(CarbinModel.SubSection sub) { lod = Math.Min(lod, sub.Lod); });
                    ObjMesh mesh = ObjMesh.FromLod(section, lod);
                    if (mesh.TriangleCount > 0)
                    {
                        return mesh;
                    }
                }
            }
            return null;
        }

        // The models without the parts of kits that are gone: a part no text names is always seen.
        private static Dictionary<string, byte[]> Clean(Project project, StringBuilder report)
        {
            Dictionary<string, byte[]> clean = new Dictionary<string, byte[]>();
            foreach (KeyValuePair<string, byte[]> file in project.Models)
            {
                List<string> stock = NewPart.Names(project.Stock.ContainsKey(file.Key) ? project.Stock[file.Key] : project.Stock[""]);
                List<string> gone = NewPart.Names(file.Value).FindAll(delegate(string n)
                {
                    return !Has(stock, n) && !project.Loose.Contains(n) && !project.Kits.Exists(delegate(Kit k) { return Has(k.Show, n); });
                });
                byte[] data = file.Value;
                if (gone.Count > 0)
                {
                    CarbinModel model = new CarbinModel(data, true);
                    gone.ForEach(model.RemoveSection);
                    data = model.ToBytes();
                    report.AppendLine(project.Media + file.Key + ".carbin: taken out, no kit shows them: " + string.Join(", ", gone.ToArray()));
                }
                clean[file.Key] = data;
            }
            if (project.Loose.Count > 0)
            {
                report.AppendLine("kept from the package, no kit names them (always seen): " + string.Join(", ", new List<string>(project.Loose).ToArray()));
            }
            return clean;
        }

        #endregion

        #region Opening a pack

        public Project Load(string file)
        {
            DlcSource source = OpenAny(file);
            byte[] merge = (source == null) ? null : source.Merge();
            if (merge == null)
            {
                throw new InvalidDataException(((source == null) ? null : source.Problem) ?? "The package has no database.");
            }
            using (SqliteDatabase db = SqliteDatabase.FromBytes(merge))
            {
                List<Dictionary<string, object>> bodies = ReadRows(db, BodyTable, "IsStock = 0 ORDER BY Id");
                List<string> cars = new List<string>();
                foreach (Dictionary<string, object> body in bodies)
                {
                    string car = Str(body["Ordinal"]);
                    if (!cars.Contains(car))
                    {
                        cars.Add(car);
                    }
                }
                if (cars.Count != 1)
                {
                    throw new InvalidDataException("The package has kits for " + cars.Count.ToString(CultureInfo.InvariantCulture) + " cars; this window works on one car a pack.");
                }
                Dictionary<string, Func<byte[]>> files = source.GameFiles();
                string media = null;
                foreach (string path in files.Keys)
                {
                    Match match = Regex.Match(path, "^media/cars/([^/]+)/\\1\\.carbin$", RegexOptions.IgnoreCase);
                    media = match.Success ? match.Groups[1].Value : media;
                }
                if (media == null)
                {
                    throw new InvalidDataException("The package has no car model.");
                }
                using (SqliteDatabase game = SqliteDatabase.FromBytes(this.gameDb))
                {
                    media = game.Scalar("SELECT MediaName FROM Data_Car WHERE MediaName = ? COLLATE NOCASE", media) as string ?? media;      // written as the game does
                }
                Dictionary<string, string> kits = File.Exists(file) ? ModPack.Marker(file) : null;
                Project project = this.Start(media, (kits == null) ? null : ModPackIn(file), (kits != null && kits.ContainsKey(ModPackKey)) ? kits[ModPackKey] : null);
                if (project.Car.ToString(CultureInfo.InvariantCulture) != cars[0])
                {
                    throw new InvalidDataException("The kits are for the car " + cars[0] + ", the models are of " + media + ".");
                }
                project.File = file;
                project.Offer = source.Offer;
                this.ReadFiles(project, files);
                Dictionary<string, StrFile> texts = new Dictionary<string, StrFile>(StringComparer.OrdinalIgnoreCase);
                foreach (KeyValuePair<string, Func<byte[]>> one in files)
                {
                    Match match = Regex.Match(one.Key, "^media/stringtables/([^/]+)/" + TextTable + "\\.str$", RegexOptions.IgnoreCase);
                    if (match.Success)
                    {
                        texts[match.Groups[1].Value] = new StrFile(one.Value());
                    }
                }
                foreach (Dictionary<string, object> body in bodies)
                {
                    project.Kits.Add(ReadKit(project, db, body, texts));
                }
                foreach (KeyValuePair<string, byte[]> model in project.Models)
                {
                    List<string> stock = NewPart.Names(project.Stock.ContainsKey(model.Key) ? project.Stock[model.Key] : project.Stock[""]);
                    project.Loose.UnionWith(NewPart.Names(model.Value).FindAll(delegate(string n)
                    {
                        return !Has(stock, n) && !project.Kits.Exists(delegate(Kit k) { return Has(k.Show, n); });
                    }));
                }
                if (File.Exists(file))
                {
                    Dictionary<string, string> marker = ModPack.Marker(file);
                    string empty;
                    if (marker != null && marker.TryGetValue(EmptyKey, out empty))
                    {
                        project.Empty.UnionWith(empty.Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries));
                    }
                }
                this.RefuseMore(project, db);
                return project;
            }
        }

        // The mod pack a kit pack is made on, or null.
        private static byte[] ModPackIn(string file)
        {
            StfsReader package = StfsReader.Open(file);
            return package.Files().Exists(delegate(string f) { return f.Equals(ModPackInside, StringComparison.OrdinalIgnoreCase); }) ? package.ReadFile(ModPackInside) : null;
        }

        // Takes a kit pack away; the mod pack it was made on comes back in its place. Returns its file, null when there was none.
        public static string Uninstall(string item)
        {
            byte[] mod = File.Exists(item) ? ModPackIn(item) : null;
            string back = null;
            if (mod != null)
            {
                Dictionary<string, string> marker = ModPack.Marker(item);
                back = Path.Combine(Path.GetDirectoryName(item), Path.GetFileName(marker[ModPackKey]));
                if (!File.Exists(back))
                {
                    File.WriteAllBytes(back, mod);
                }
            }
            RemovePackage(item);
            return back;
        }

        private void ReadFiles(Project project, Dictionary<string, Func<byte[]>> files)
        {
            string folder = "media/cars/" + project.Media + "/";
            foreach (KeyValuePair<string, Func<byte[]>> file in files)
            {
                string path = file.Key.ToLowerInvariant();
                string model = Array.Find(ModelFiles, delegate(string key) { return path.Equals(folder + project.Media + key + ".carbin", StringComparison.OrdinalIgnoreCase); });
                if (model != null)
                {
                    project.Native[model] = file.Value();
                    project.Form[model] = project.Models[model] = GameForm.ToMotorsport4(project.Native[model]);
                }
                else if (!path.StartsWith("media/db/", StringComparison.Ordinal) && !path.StartsWith("media/stringtables/", StringComparison.Ordinal))
                {
                    project.Others[path] = file.Value();
                }
            }
        }

        private static Kit ReadKit(Project project, SqliteDatabase db, Dictionary<string, object> body, Dictionary<string, StrFile> texts)
        {
            Kit kit = new Kit();
            kit.Body = Long(body["CarBodyID"]);
            kit.Level = Long(body["Level"]);
            kit.Maker = Long(body["ManufacturerID"]);
            kit.Price = Long(body["Price"]);
            Dictionary<string, object> shape = ReadRow(db, "Data_CarBody", "Id", kit.Body);
            kit.Front = Convert.ToDouble(shape["ModelFrontTrackOuter"], CultureInfo.InvariantCulture);
            kit.Rear = Convert.ToDouble(shape["ModelRearTrackOuter"], CultureInfo.InvariantCulture);
            List<Dictionary<string, object>> upgrade = ReadRows(db, "Upgrades", "CAST(TypeId AS INTEGER) = ? AND Level = ?", BodyType, kit.Level);
            if (upgrade.Count == 1)
            {
                kit.Upgrade = Long(upgrade[0]["id"]);
                ReadText(kit.Name, upgrade[0]["Name"] as string, texts);
                ReadText(kit.Description, upgrade[0]["Description"] as string, texts);
            }
            kit.TextIds = new long[Slots.Length];
            kit.Texts = new string[Slots.Length];
            List<string> sections = new List<string>();
            foreach (byte[] model in project.Models.Values)
            {
                sections.AddRange(NewPart.Names(model));
            }
            bool[] stockSlot = new bool[Slots.Length];
            for (int slot = 0; slot < Slots.Length; slot++)
            {
                List<Dictionary<string, object>> rows = ReadRows(db, BodyTable + Slots[slot], "CarBodyID = ?", kit.Body);
                if (rows.Count != 1)
                {
                    throw new InvalidDataException("The kit " + kit.Name.Value + " has " + rows.Count.ToString(CultureInfo.InvariantCulture) + " rows in " + BodyTable + Slots[slot] + " instead of one.");
                }
                kit.TextIds[slot] = Long(rows[0]["PartsStringId"]);
                object text = db.Scalar("SELECT PartsString FROM List_PartsStrings WHERE Id = ?", kit.TextIds[slot]);
                kit.Texts[slot] = text as string ?? "";
                foreach (string word in kit.Texts[slot].Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    bool hide = word.StartsWith("-", StringComparison.Ordinal);
                    string name = hide ? word.Substring(1) : word;
                    name = sections.Find(delegate(string s) { return s.Equals(name, StringComparison.OrdinalIgnoreCase); }) ?? name;
                    Piece stock = project.Pieces.Find(delegate(Piece p) { return p.Stock && p.Name.Equals(name, StringComparison.OrdinalIgnoreCase); });
                    int of = SlotOf(name);
                    if (hide)
                    {
                        kit.Hide.Add(name);
                    }
                    else if (of >= 0 && (stock != null || !Has(sections, name)))
                    {
                        stockSlot[of] = true;       // the car's own hood, bumper or skirts, named by the kit's text
                    }
                    else
                    {
                        kit.Show.Add(name);
                    }
                }
            }
            foreach (Piece piece in project.Pieces)
            {
                int slot = SlotOf(piece.Name);
                if (piece.Stock && slot >= 0 && !stockSlot[slot])
                {
                    Remove(kit.Hide, piece.Name);
                    kit.Hide.Add(piece.Name);      // not named by the kit's text: not seen
                }
            }
            kit.Letter = LetterOf(kit, project);
            return kit;
        }

        // The letter most of the kit's parts end with.
        private static char LetterOf(Kit kit, Project project)
        {
            Dictionary<char, int> count = new Dictionary<char, int>();
            char best = 'x';
            int most = 0;
            foreach (string name in kit.Show)
            {
                char letter = name[name.Length - 1];
                int n;
                count.TryGetValue(letter, out n);
                count[letter] = n + 1;
                if (n + 1 > most)
                {
                    most = n + 1;
                    best = letter;
                }
            }
            return best;
        }

        private static void ReadText(Text text, string reference, Dictionary<string, StrFile> tables)
        {
            uint number;
            if (reference == null || !reference.StartsWith("_&", StringComparison.Ordinal) || !uint.TryParse(reference.Substring(2), NumberStyles.None, CultureInfo.InvariantCulture, out number))
            {
                text.Value = reference ?? "";
                return;
            }
            text.Key = (int) (number & 0xFFFF);
            text.Other = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, StrFile> table in tables)
            {
                StrFile.Entry entry = table.Value.Entries.Find(delegate(StrFile.Entry e) { return e.Key == text.Key; });
                if (entry != null)
                {
                    text.Entry = entry.Name;
                    text.Other[table.Key] = entry.Text;
                    if (text.Value == null || table.Key.Equals("EN", StringComparison.OrdinalIgnoreCase))
                    {
                        text.Value = entry.Text;
                    }
                }
            }
            text.Value = text.Value ?? "";
        }

        // Build would drop what this window does not know (interiors by weight level, dashboards...): such a pack is not opened.
        private void RefuseMore(Project project, SqliteDatabase old)
        {
            List<string> more = new List<string>();
            using (SqliteDatabase made = SqliteDatabase.FromBytes(WithModPack(project, this.Rows(project, new List<string>(), new StringBuilder()))))
            {
                foreach (KeyValuePair<string, List<string>> table in DbIds.Schema(old))
                {
                    if (table.Key.Equals("UpgradeTypes", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    HashSet<string> ids = new HashSet<string>();
                    string key = SqliteDatabase.Quote(table.Value[0]), from = " FROM " + SqliteDatabase.Quote(table.Key);
                    if (DbIds.HasTable(made, table.Key))
                    {
                        made.Query("SELECT " + key + from).Rows.ForEach(delegate(object[] row) { ids.Add(Str(row[0])); });
                    }
                    if (table.Key.Equals("List_PartsStrings", StringComparison.OrdinalIgnoreCase))
                    {
                        from += " WHERE PartsString NOT LIKE 'wing%,-wing%'";      // WingRows makes them again
                    }
                    int missing = old.Query("SELECT " + key + from).Rows.FindAll(delegate(object[] row) { return !ids.Contains(Str(row[0])); }).Count;
                    if (missing > 0)
                    {
                        more.Add(table.Key + " (" + missing.ToString(CultureInfo.InvariantCulture) + ")");
                    }
                }
            }
            if (more.Count > 0)
            {
                throw new InvalidDataException("This package was made by hand and has more than body kits: " + string.Join(", ", more.ToArray()) + ". This window would lose it, so the package is not opened.");
            }
        }

        private static string Str(object value)
        {
            return Convert.ToString(value, CultureInfo.InvariantCulture);
        }

        private static long Long(object value)
        {
            return (value == null || value == DBNull.Value) ? 0 : Convert.ToInt64(value, CultureInfo.InvariantCulture);
        }

        #endregion

        #region Build

        // The four texts of a kit (hood, front bumper, rear bumper, skirts): each names its own part, the others go where there is room.
        public static string[] Compose(Project project, Kit kit)
        {
            if (kit.Texts != null)
            {
                return kit.Texts;
            }
            string[] texts = new string[Slots.Length];
            List<string> free = new List<string>();
            for (int slot = 0; slot < Slots.Length; slot++)
            {
                List<string> own = kit.Show.FindAll(delegate(string n) { return SlotOf(n) == slot; });
                if (own.Count == 0)
                {
                    // the car's own, unless hidden; a car without one keeps the game's name for it, as its own rows do
                    foreach (string side in (slot == 3) ? new string[] { "SkirtL", "SkirtR" } : new string[] { new string[] { "Hood", "BumperF", "BumperR" }[slot] })
                    {
                        if (!Has(kit.Hide, side + "a"))
                        {
                            own.Add(side + "a");
                        }
                    }
                }
                texts[slot] = string.Join(",", own.ToArray());
            }
            foreach (string name in kit.Show)
            {
                if (SlotOf(name) < 0)
                {
                    free.Add(name);
                }
            }
            foreach (string name in kit.Hide)
            {
                if (SlotOf(name) < 0)
                {
                    free.Add("-" + name);
                }
            }
            free.Sort(delegate(string a, string b) { return (a.Length != b.Length) ? b.Length - a.Length : string.CompareOrdinal(a, b); });
            foreach (string word in free)
            {
                int best = -1;
                for (int slot = 0; slot < Slots.Length; slot++)
                {
                    if (texts[slot].Length + 1 + word.Length <= MaxText && (best < 0 || texts[slot].Length < texts[best].Length))
                    {
                        best = slot;
                    }
                }
                if (best < 0)
                {
                    throw new InvalidOperationException(kit.Name.Value + " changes too many parts: the game has room for four texts of " + MaxText.ToString(CultureInfo.InvariantCulture)
                        + " characters with their names. Set some parts back to Stock.");
                }
                texts[best] += ((texts[best].Length > 0) ? "," : "") + word;
            }
            return texts;
        }

        // How full the four texts are, 0 - 100 and more.
        public static int Room(Kit kit)
        {
            int length = 0;
            kit.Show.ForEach(delegate(string n) { length += n.Length + 1; });
            kit.Hide.ForEach(delegate(string n) { length += (SlotOf(n) < 0) ? n.Length + 2 : 0; });
            return length * 100 / (Slots.Length * MaxText);
        }

        // What keeps the pack from being built, or null.
        public string Problem(string name, Project project)
        {
            if (string.IsNullOrEmpty(name) || name.Trim().Length == 0)
            {
                return "Give the pack a name.";
            }
            if (project == null)
            {
                return "Choose the car first.";
            }
            using (SqliteDatabase db = SqliteDatabase.FromBytes(project.Database))
            {
                if (db.Scalar("SELECT 1 FROM Data_Car WHERE MediaName = ? COLLATE NOCASE", name.Trim()) != null)
                {
                    return "The pack cannot have the name of a car's file (" + name.Trim() + "): the mod pack of that car would replace it.";
                }
            }
            if (project.Kits.Count == 0)
            {
                return "The pack has no kit. Press Empty Kit...";
            }
            List<string> sections = new List<string>();
            foreach (byte[] model in project.Models.Values)
            {
                sections.AddRange(NewPart.Names(model));
            }
            foreach (Kit kit in project.Kits)
            {
                string title = kit.Name.Value ?? "";
                if (title.Trim().Length == 0)
                {
                    return "A kit has no name.";
                }
                if (title.TrimStart().StartsWith("_&", StringComparison.Ordinal))
                {
                    return "A kit's name cannot start with _& (the game reads it as a text number).";
                }
                if (kit.Price <= 0)
                {
                    return title + ": the price must be above 0.";
                }
                if (kit.Front < 1 || kit.Front > 3 || kit.Rear < 1 || kit.Rear > 3)
                {
                    return title + ": the track is in metres, between 1 and 3 (this car: " + project.Front.ToString("0.000", CultureInfo.InvariantCulture) + " front, " + project.Rear.ToString("0.000", CultureInfo.InvariantCulture) + " rear).";
                }
                if (kit.Show.Count == 0)
                {
                    return title + " has no part of its own.";
                }
                foreach (string part in kit.Show)
                {
                    if (!Has(sections, part))
                    {
                        return title + " shows " + part + ", which is in no model of the car.";
                    }
                }
                try
                {
                    Compose(project, kit);
                }
                catch (InvalidOperationException e)
                {
                    return e.Message;
                }
            }
            string rival = this.Rival(project);
            if (rival != null)
            {
                return "\"" + rival + "\" is installed and changes the same car: the game would show only one of the two. Uninstall it first.";
            }
            return null;
        }

        // Writes the pack into Xenia's content folder in place of the one it was opened from. Returns the file.
        public string Build(string name, Project project, StringBuilder report)
        {
            string content = this.Output ?? this.Content;
            if (content == null)
            {
                throw new InvalidOperationException("The Xenia content folder is not set (Tools > Settings > Folders).");
            }
            string problem = this.Problem(name, project);
            if (problem != null)
            {
                throw new InvalidOperationException(problem);
            }
            name = name.Trim();
            Directory.CreateDirectory(content);
            string old = project.File;
            List<string> others = new List<string>(DbIds.PackDatabases(this.Content));
            if (old != null)
            {
                // the pack being replaced is not another pack (its merge is a copy named <hash>_<file or layer zip>_merge.slt, DbIds)
                string layer = this.LayerName(project.Offer);
                string own = "_" + (Directory.Exists(old) ? layer : Path.GetFileName(old)) + "_merge.slt", folder = Path.GetFullPath(old).TrimEnd('\\') + "\\";
                others.RemoveAll(delegate(string file) { return file.EndsWith(own, StringComparison.OrdinalIgnoreCase) || Path.GetFullPath(file).StartsWith(folder, StringComparison.OrdinalIgnoreCase); });
            }
            if (project.Offer <= 0)
            {
                project.Offer = (this.Game == ForzaGame.Motorsport3) ? ModPack.FreeOfferFm3(this.Content, this.Root)
                    : ModPack.IsHorizon(this.Game) ? ModPack.FreeOfferHorizon(this.Content) : ModPack.FreeOffer(this.Content, this.Root);
            }
            string offer = project.Offer.ToString(CultureInfo.InvariantCulture);
            string temp = Path.Combine(Path.Combine(Path.GetTempPath(), "ForzaStudio"), "BodyKitPack_" + DateTime.Now.Ticks.ToString(CultureInfo.InvariantCulture));
            try
            {
                string package = Path.Combine(temp, "package"), media = Path.Combine(package, "Media"), zips = Path.Combine(media, "DLCZips"), stage = Path.Combine(temp, "files");
                Directory.CreateDirectory(zips);
                this.WriteTexts(project, zips, Path.Combine(temp, "texts"), report);        // gives the kits their keys: before the rows
                byte[] merge = this.Rows(project, others, report);
                string taken = Taken(project.Database, others, merge);
                if (taken != null)
                {
                    throw new InvalidOperationException("The database check failed, nothing was written:\r\n" + taken);
                }
                Dictionary<string, byte[]> files = new Dictionary<string, byte[]>(project.Others, StringComparer.OrdinalIgnoreCase);
                files["media/db/patch/" + offer + ((this.Game == ForzaGame.Motorsport3) ? "005" : "000") + "_merge.slt"] = WithModPack(project, merge);
                Dictionary<string, byte[]> models = Clean(project, report), native = new Dictionary<string, byte[]>();
                foreach (KeyValuePair<string, byte[]> model in models)
                {
                    native[model.Key] = GameForm.Back(project.Native[model.Key], project.Form[model.Key], model.Value);
                    files[("media/cars/" + project.Media + "/" + project.Media + model.Key + ".carbin").ToLowerInvariant()] = native[model.Key];
                    if (ModPack.IsHorizon(this.Game))
                    {
                        files[("media/cars/" + project.Media + "/stripped_" + project.Media + model.Key + ".carbin").ToLowerInvariant()] = CarbinModelToHorizon.StrippedBytes(native[model.Key]);
                    }
                }
                foreach (KeyValuePair<string, byte[]> file in files)
                {
                    string path = Path.Combine(stage, file.Key.Replace('/', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    File.WriteAllBytes(path, file.Value);
                }
                DlcPackage.WriteStoredZip(stage, Path.Combine(zips, this.LayerName(project.Offer)));
                if (this.Game == ForzaGame.Motorsport3)
                {
                    // as the mod packs: a mask that buys nothing
                    Directory.CreateDirectory(Path.Combine(media, "LicenseMasks"));
                    File.WriteAllText(Path.Combine(Path.Combine(media, "LicenseMasks"), "00000001.sql"), "UPDATE Data_Car SET IsPurchased=1 WHERE 0;", Encoding.ASCII);
                }
                else
                {
                    File.WriteAllBytes(Path.Combine(media, offer + ".puboffer"), new byte[] { 0x20, 0x0D, 0x0A });
                }
                string count = project.Kits.Count.ToString(CultureInfo.InvariantCulture);
                HashSet<string> empty = new HashSet<string>(project.Empty, StringComparer.OrdinalIgnoreCase);
                empty.RemoveWhere(delegate(string part) { return !project.Kits.Exists(delegate(Kit k) { return Has(k.Show, part); }); });
                StringBuilder marker = new StringBuilder();
                marker.Append("game=" + RimPack.Tag(this.Game) + "\r\n");
                marker.Append("car=" + name + "\r\n");
                marker.Append(KitsKey + "=" + count + "\r\n");
                marker.Append(CarKey + "=" + project.Media + "\r\n");
                marker.Append("offer=" + offer + "\r\n");
                marker.Append("source=" + count + " body kits for " + project.Media + "\r\n");
                marker.Append(EmptyKey + "=" + string.Join(",", new List<string>(empty).ToArray()) + "\r\n");
                marker.Append("standalone=" + (project.InGame ? "1" : "0") + "\r\n");
                marker.Append("written=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "\r\n");
                marker.Append("Made by ForzaStudio EVO: body kits for the upgrade shop. Take the kit off your cars before you delete the package.\r\n");
                if (project.OnModPack)
                {
                    marker.Insert(0, ModPackKey + "=" + project.ModPackName + "\r\n");
                    File.WriteAllBytes(Path.Combine(package, ModPackInside), project.ModPackFile);
                    report.AppendLine("made on the mod pack " + project.ModPackName + ": its files and rows are in this package");
                }
                File.WriteAllText(Path.Combine(package, ModPack.MarkerName), marker.ToString());
                string stfs = Path.Combine(temp, "package.stfs");
                string id = StfsPackage.Write(package, stfs, InstalledDlc.TitleId(this.Game), 2, name, "ForzaStudio EVO body kits: " + count + " for " + project.Media,
                    DlcPackage.GameTitle(this.Game), null);
                string target = Path.Combine(content, id);
                if (File.Exists(target))
                {
                    File.Delete(target);
                }
                File.Move(stfs, target);
                // The old pack goes only once the new one is in place.
                if (this.Output == null && old != null && !SamePath(old, target))
                {
                    RemovePackage(old);
                }
                foreach (KeyValuePair<string, byte[]> model in models)
                {
                    project.Form[model.Key] = project.Models[model.Key] = GameForm.ToMotorsport4(native[model.Key]);
                    project.Native[model.Key] = native[model.Key];
                }
                project.File = target;
                this.packages = null;
                report.AppendLine(string.Format(CultureInfo.InvariantCulture, "package: {0} (offer {1}, {2} files)", target, offer, files.Count));
                return target;
            }
            finally
            {
                if (Directory.Exists(temp))
                {
                    Directory.Delete(temp, true);
                }
            }
        }

        private string LayerName(int offer)
        {
            return offer.ToString((this.Game == ForzaGame.Motorsport3) ? "X4" : "D", CultureInfo.InvariantCulture) + "_pri_" + ModPack.Priority.ToString(CultureInfo.InvariantCulture) + ".zip";
        }

        // The rows of the pack that have the key of a row of the game or of another pack, or null. Not DbIntegrity: it wants every new Id
        // above the game's largest, a kit's are in its car's own range. The camera row takes the place of the game's.
        private static string Taken(byte[] game, List<string> others, byte[] merge)
        {
            StringBuilder taken = new StringBuilder();
            using (SqliteDatabase pack = SqliteDatabase.FromBytes(merge))
            {
                List<byte[]> databases = new List<byte[]> { game };
                others.ForEach(delegate(string file) { databases.Add(File.ReadAllBytes(file)); });
                Dictionary<string, List<string>> schema = DbIds.Schema(pack);
                for (int i = 0; i < databases.Count; i++)
                {
                    using (SqliteDatabase other = SqliteDatabase.FromBytes(databases[i]))
                    {
                        foreach (KeyValuePair<string, List<string>> table in schema)
                        {
                            // these two replace rows the car has, in the game or in its own package
                            bool replaces = table.Key.Equals("CameraOverrides", StringComparison.OrdinalIgnoreCase) || table.Key.Equals(WingTable, StringComparison.OrdinalIgnoreCase);
                            if (replaces || !DbIds.HasTable(other, table.Key))
                            {
                                continue;
                            }
                            string sql = "SELECT 1 FROM " + SqliteDatabase.Quote(table.Key) + " WHERE " + SqliteDatabase.Quote(table.Value[0]) + " = ?";
                            foreach (object[] row in pack.Query("SELECT " + SqliteDatabase.Quote(table.Value[0]) + " FROM " + SqliteDatabase.Quote(table.Key)).Rows)
                            {
                                if (other.Scalar(sql, row[0]) != null)
                                {
                                    taken.AppendLine(table.Key + " " + Str(row[0]) + " is already in " + ((i == 0) ? "the game" : Path.GetFileName(others[i - 1])));
                                }
                            }
                        }
                        if (i > 0 && DbIds.HasTable(other, "Upgrades"))
                        {
                            foreach (object[] row in pack.Query("SELECT Level FROM Upgrades").Rows)
                            {
                                if (other.Scalar("SELECT 1 FROM Upgrades WHERE CAST(TypeId AS INTEGER) = ? AND Level = ?", BodyType, row[0]) != null)
                                {
                                    taken.AppendLine("the shop level " + Str(row[0]) + " is already in " + Path.GetFileName(others[i - 1]));
                                }
                            }
                        }
                    }
                }
            }
            return (taken.Length > 0) ? taken.ToString().Trim() : null;
        }

        // Deletes an installed pack: a file, or a folder with the header Xenia keeps for it.
        public static void RemovePackage(string item)
        {
            if (File.Exists(item))
            {
                File.Delete(item);
            }
            else if (Directory.Exists(item))
            {
                string full = Path.GetFullPath(item).TrimEnd('\\'), type = Path.GetDirectoryName(full);
                string header = Path.Combine(Path.Combine(Path.Combine(Path.GetDirectoryName(type), "Headers"), Path.GetFileName(type)), Path.GetFileName(full) + ".header");
                Directory.Delete(full, true);
                File.Delete(header);
            }
        }

        // The kits' rows with those of the mod pack they are made on; where both have a row the kits' wins (camera, wings: made from the mod pack's).
        private static byte[] WithModPack(Project project, byte[] rows)
        {
            if (project.ModPackRows == null)
            {
                return rows;
            }
            using (SqliteDatabase game = SqliteDatabase.FromBytes(project.Database))
            using (SqliteDatabase kits = SqliteDatabase.FromBytes(rows))
            using (SqliteDatabase merge = SqliteDatabase.FromBytes(project.ModPackRows))
            {
                foreach (KeyValuePair<string, List<string>> table in DbIds.Schema(kits))
                {
                    List<string> columns = DlcPackage.CreateLike(DbIds.HasTable(game, table.Key) ? game : kits, merge, table.Key);
                    string key = ModCarDb.PrimaryKey(game, table.Key) ?? table.Value[0], name = SqliteDatabase.Quote(table.Key);
                    List<Dictionary<string, object>> all = ReadRows(kits, table.Key, "1 = 1");
                    foreach (Dictionary<string, object> row in all)
                    {
                        merge.Execute("DELETE FROM " + name + " WHERE " + SqliteDatabase.Quote(key) + " = ?", row[key]);
                    }
                    DlcPackage.Insert(merge, table.Key, columns, all.ConvertAll<object[]>(delegate(Dictionary<string, object> row) { return DlcPackage.RowOf(columns, row); }));
                }
                return merge.ToBytes();
            }
        }

        private byte[] Rows(Project project, List<string> others, StringBuilder report)
        {
            string packContent = DbIds.PackContent;
            DbIds.PackContent = this.Content;       // the ids the installed packs use
            try
            {
                using (SqliteDatabase game = SqliteDatabase.FromBytes(project.Database))
                using (SqliteDatabase merge = SqliteDatabase.FromBytes(new byte[0]))
                {
                    merge.Execute("PRAGMA page_size = 1024");
                    this.GiveIds(project, game, others);
                    this.WriteRows(project, game, merge, report);
                    if (this.Game == ForzaGame.Motorsport3)
                    {
                        DlcPackage.AddFm3Offer(game, merge, project.Offer, report);
                    }
                    return merge.ToBytes();
                }
            }
            finally
            {
                DbIds.PackContent = packContent;
            }
        }

        private void GiveIds(Project project, SqliteDatabase game, List<string> others)
        {
            long body = StockBody(game, project.Car), level = 1, upgrade = 0, text = DbIds.Next(game, "List_PartsStrings", "Id", this.Game);
            const string Levels = "SELECT max(Level) FROM Upgrades WHERE CAST(TypeId AS INTEGER) = ?";
            // Upgrades: above the game's own rows (270 at most), not above the title update's, which keep growing from 22901 on
            const string Tiles = "SELECT max(id) FROM Upgrades WHERE id < 10000";
            level = Math.Max(level, Long(game.Scalar(Levels, BodyType)));
            upgrade = Long(game.Scalar(Tiles)) + 1;
            foreach (string file in others)
            {
                using (SqliteDatabase db = SqliteDatabase.FromBytes(File.ReadAllBytes(file)))
                {
                    if (DbIds.HasTable(db, "Upgrades"))
                    {
                        level = Math.Max(level, Long(db.Scalar(Levels, BodyType)));
                        upgrade = Math.Max(upgrade, Long(db.Scalar(Tiles)) + 1);
                    }
                }
            }
            foreach (Kit kit in project.Kits)
            {
                body = Math.Max(body, kit.Body);
                level = Math.Max(level, kit.Level);
                upgrade = Math.Max(upgrade, kit.Upgrade + 1);
                foreach (long id in kit.TextIds ?? new long[0])
                {
                    text = Math.Max(text, id + 1);
                }
            }
            foreach (Kit kit in project.Kits)
            {
                kit.Body = (kit.Body > 0) ? kit.Body : ++body;
                kit.Level = (kit.Level > 0) ? kit.Level : ++level;
                kit.Upgrade = (kit.Upgrade > 0) ? kit.Upgrade : upgrade++;
                if (kit.TextIds == null)
                {
                    kit.TextIds = new long[] { text, text + 1, text + 2, text + 3 };
                    text += 4;
                }
                if (kit.Body - StockBody(game, project.Car) > 9)
                {
                    throw new InvalidOperationException("A car takes nine kits at most.");
                }
            }
        }

        // The rear wing belongs to the car, not to its body: a wing of the shop was seen together with the kit's (user 2026-12-25). Every wing
        // to buy now takes the kits' wings away ("WingRace,-wingx": a name with a minus wins); the stock wing gives the kit's back.
        private void WingRows(Project project, SqliteDatabase game, Action<string, List<Dictionary<string, object>>> put, StringBuilder report)
        {
            List<string> wings = new List<string>();
            project.Kits.ForEach(delegate(Kit kit) { wings.AddRange(kit.Show.FindAll(delegate(string name) { return name.StartsWith("wing", StringComparison.OrdinalIgnoreCase) && !Has(wings, name); })); });
            if (wings.Count == 0)
            {
                return;
            }
            long next = DbIds.Next(game, "List_PartsStrings", "Id", this.Game);
            project.Kits.ForEach(delegate(Kit kit) { next = Math.Max(next, kit.TextIds[kit.TextIds.Length - 1] + 1); });
            Dictionary<string, long> made = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            List<Dictionary<string, object>> texts = new List<Dictionary<string, object>>(), rows = ReadRows(game, WingTable, "Ordinal = ? AND IsStock = 0 ORDER BY Id", project.Car);
            foreach (Dictionary<string, object> row in rows)
            {
                string own = game.Scalar("SELECT PartsString FROM List_PartsStrings WHERE Id = ?", Long(row["PartsStringId"])) as string ?? "";
                string text = own + ",-" + string.Join(",-", wings.ToArray());
                if (own.Length == 0 || text.Length > MaxText)
                {
                    throw new InvalidOperationException("The rear wings of the shop cannot take the place of the kits' wings: " + ((own.Length == 0) ? "one has no name." : "too many kits have a wing."));
                }
                if (!made.ContainsKey(text))
                {
                    made[text] = next++;
                    Dictionary<string, object> line = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                    line["Id"] = made[text];
                    line["PartsString"] = text;
                    texts.Add(line);
                    report.AppendLine("rear wing of the shop: " + text);
                }
                row["PartsStringId"] = (row["PartsStringId"] is string) ? (object) Str(made[text]) : made[text];
            }
            put("List_PartsStrings", texts);
            put(WingTable, rows);
        }

        private void WriteRows(Project project, SqliteDatabase game, SqliteDatabase merge, StringBuilder report)
        {
            long stock = StockBody(game, project.Car);
            Action<string, List<Dictionary<string, object>>> put = delegate(string table, List<Dictionary<string, object>> rows)
            {
                if (rows.Count > 0)
                {
                    List<string> columns = DlcPackage.CreateLike(game, merge, table);
                    DlcPackage.Insert(merge, table, columns, rows.ConvertAll<object[]>(delegate(Dictionary<string, object> row) { return DlcPackage.RowOf(columns, row); }));
                }
            };
            List<string> tables = new List<string>();
            foreach (KeyValuePair<string, List<string>> table in DbIds.Schema(game))
            {
                if (table.Key.StartsWith(BodyTable, StringComparison.OrdinalIgnoreCase) && table.Key.Length > BodyTable.Length && Has(table.Value, "CarBodyId"))
                {
                    tables.Add(table.Key);
                }
            }
            WingRows(project, game, put, report);
            string icon = game.Scalar("SELECT ImagePath FROM UpgradeTypes WHERE id = ?", BodyType) as string ?? "";
            foreach (Kit kit in project.Kits)
            {
                long offset = kit.Body - stock;
                string[] texts = Compose(project, kit);
                List<Dictionary<string, object>> rows = new List<Dictionary<string, object>>();
                for (int slot = 0; slot < texts.Length; slot++)
                {
                    Dictionary<string, object> text = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                    text["Id"] = kit.TextIds[slot];
                    text["PartsString"] = texts[slot];
                    rows.Add(text);
                    report.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0}, {1}: {2} ({3} characters)", kit.Name.Value, Slots[slot], texts[slot], texts[slot].Length));
                }
                put("List_PartsStrings", rows);

                Dictionary<string, object> body = ReadRow(game, "Data_CarBody", "Id", stock);
                body["Id"] = kit.Body;
                body["ModelFrontTrackOuter"] = kit.Front;
                body["ModelRearTrackOuter"] = kit.Rear;
                put("Data_CarBody", new List<Dictionary<string, object>> { body });

                Dictionary<string, object> own = ReadRows(game, BodyTable, "Ordinal = ? AND IsStock = 1", project.Car)[0];
                own["Id"] = own["CarBodyID"] = kit.Body;
                own["Level"] = kit.Level;
                own["IsStock"] = 0L;
                own["ManufacturerID"] = kit.Maker;
                own["Price"] = kit.Price;
                put(BodyTable, new List<Dictionary<string, object>> { own });

                foreach (string table in tables)
                {
                    int slot = Array.FindIndex(Slots, delegate(string s) { return table.Equals(BodyTable + s, StringComparison.OrdinalIgnoreCase); });
                    rows = ReadRows(game, table, "CarBodyId = ?" + ((slot >= 0) ? " AND IsStock = 1" : "") + " ORDER BY Id", stock);
                    if (slot >= 0 && rows.Count != 1)
                    {
                        throw new InvalidOperationException(table + " has " + rows.Count.ToString(CultureInfo.InvariantCulture) + " stock rows for this car instead of one.");
                    }
                    foreach (Dictionary<string, object> row in rows)
                    {
                        row["Id"] = Long(row["Id"]) + (100 * offset);
                        row["CarBodyId"] = kit.Body;
                        if (slot >= 0)
                        {
                            row["PartsStringId"] = (row["PartsStringId"] is string) ? (object) Str(kit.TextIds[slot]) : kit.TextIds[slot];     // text in FM4
                        }
                    }
                    put(table, rows);
                }

                Dictionary<string, object> tile = ReadRow(game, "Upgrades", "id", BodyUpgrade);
                uint high = uint.Parse(((string) tile["Name"]).Substring(2), CultureInfo.InvariantCulture) >> 16;
                object logo = game.Scalar("SELECT LogoPath FROM List_PartManufacturer WHERE Id = ?", kit.Maker);
                if (logo == null || logo == DBNull.Value)
                {
                    throw new InvalidOperationException("The maker " + kit.Maker.ToString(CultureInfo.InvariantCulture) + " of " + kit.Name.Value + " is not in the game.");
                }
                tile["id"] = kit.Upgrade;
                tile["Level"] = kit.Level;
                tile["Name"] = Reference(high, kit.Name);
                tile["Description"] = Reference(high, kit.Description);
                tile["IconPath"] = "GAME:\\Media\\UI\\Textures\\UI4\\Logos\\Car_Parts_Logos\\" + logo + ".tga";
                if (icon.IndexOf(KitIcon, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    tile["ImagePath"] = icon;       // the title update has a picture for the kits; the game alone keeps its body picture
                }
                put("Upgrades", new List<Dictionary<string, object>> { tile });
            }
            if (this.Game != ForzaGame.Motorsport3)
            {
                put("CameraOverrides", new List<Dictionary<string, object>> { this.Camera(project, game) });
            }
        }

        private static string Reference(uint high, Text text)
        {
            return "_&" + ((high << 16) | (uint) text.Key).ToString(CultureInfo.InvariantCulture);
        }

        private string CameraSettings()
        {
            string media = Path.Combine(this.Root, "Media"), file = Path.Combine(Path.Combine(media, "Camera"), "CameraSettings.ini"), zip = Path.Combine(media, "camera.zip");
            byte[] data;
            if (!File.Exists(file) && File.Exists(zip))
            {
                ForzaZip archive = new ForzaZip(zip);       // FH
                data = archive.Read(archive.Find("CameraSettings.ini"));
            }
            else
            {
                data = File.ReadAllBytes(file);
            }
            return Encoding.GetEncoding("iso-8859-1").GetString(data);
        }

        // The car's camera row with the steering wheel's point in it (see above). All zero = the game takes CameraSettings.ini's offset.
        private Dictionary<string, object> Camera(Project project, SqliteDatabase game)
        {
            List<Dictionary<string, object>> own = ReadRows(game, "CameraOverrides", "CarId = ?", project.Car);
            Dictionary<string, object> row = (own.Count > 0) ? own[0] : new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            if (own.Count == 0)
            {
                // 9 FH1 and 3 FH2 traffic cars have no row: a new one, no override (as CarCamera and the ports do)
                foreach (object[] column in game.Query("PRAGMA table_info(CameraOverrides)").Rows)
                {
                    string name = Convert.ToString(column[1], CultureInfo.InvariantCulture);
                    row[name] = name.Equals("CarId", StringComparison.OrdinalIgnoreCase) ? project.Car : 0L;
                }
            }
            List<Dictionary<string, object>> wheel = ReadRows(game, "CarPartPositions", "Ordinal = ? AND PartId = 9", project.Car);
            if (wheel.Count == 0)
            {
                throw new InvalidOperationException("The car has no steering wheel point (CarPartPositions, PartId 9): the cockpit camera cannot be placed.");
            }
            string settings = null;
            foreach (string pre in new string[] { "", "Splitscreen" })
            {
                double[] offset = new double[3];
                for (int i = 0; i < 3; i++)
                {
                    offset[i] = Convert.ToDouble(row[pre + "CamCockpitOffset" + "XYZ"[i]], CultureInfo.InvariantCulture);
                }
                if (offset[0] == 0 && offset[1] == 0 && offset[2] == 0)
                {
                    settings = settings ?? this.CameraSettings();
                    for (int i = 0; i < 3; i++)
                    {
                        Match value = Regex.Match(settings, "\\\\" + pre + "DefaultOffsetFromSteeringWheel" + "XYZ"[i] + "\\s+(-?[\\d.]+)");
                        if (!value.Success)
                        {
                            throw new InvalidDataException("CameraSettings.ini has no " + pre + "DefaultOffsetFromSteeringWheel" + "XYZ"[i] + ".");
                        }
                        offset[i] = double.Parse(value.Groups[1].Value, CultureInfo.InvariantCulture);
                    }
                }
                for (int i = 0; i < 3; i++)
                {
                    row[pre + "CamCockpitOffset" + "XYZ"[i]] = Math.Round(Convert.ToDouble(wheel[0]["PartPos" + "XYZ"[i]], CultureInfo.InvariantCulture) + offset[i], 6);
                }
            }
            return row;
        }

        // Upgrades.str of every language with the kits' names: the game's, every other pack's strings, then the title update's (a pack made
        // before the update carries the older texts).
        private void WriteTexts(Project project, string folder, string temp, StringBuilder report)
        {
            List<DlcPackage.StringLayer> layers = DlcPackage.StringLayer.Installed(this.Content, temp, new StringBuilder(), this.Game);
            if (project.File != null)
            {
                string own = Path.GetFileName(project.File.TrimEnd('\\'));
                layers.RemoveAll(delegate(DlcPackage.StringLayer layer) { return layer.Label.IndexOf(own, StringComparison.OrdinalIgnoreCase) >= 0; });
            }
            int priority = (this.Game == ForzaGame.Motorsport3) ? 998 : 50000;      // RimShop.FirstStringPriority
            layers.ForEach(delegate(DlcPackage.StringLayer layer) { priority = Math.Max(priority, layer.Priority); });
            if (this.Game != ForzaGame.Motorsport4)
            {
                priority = Math.Max(priority, DlcPackage.InstalledNamesPriority(this.Content, this.Game));     // RimPack.MakerStrings
            }
            priority++;
            SortedDictionary<string, StrFile> tables = new SortedDictionary<string, StrFile>(StringComparer.Ordinal);
            ForzaZip like = null;
            foreach (string zip in Directory.GetFiles(Path.Combine(Path.Combine(this.Root, "Media"), "StringTables"), "*.zip"))
            {
                ForzaZip game = new ForzaZip(zip);
                ForzaZip.Entry entry = game.Find(TextTable + ".str");
                if (entry == null)
                {
                    continue;
                }
                string language = Path.GetFileNameWithoutExtension(zip);
                StrFile table = new StrFile(game.Read(entry));
                DlcPackage.StringLayer.Merge(table, layers, language, TextTable + ".str");
                byte[] update;
                if (this.updateTexts.TryGetValue(language, out update))
                {
                    new StrFile(update).Entries.ForEach(delegate(StrFile.Entry e) { table.Set(e.Key, e.Text, e.Name); });
                }
                else if (this.updateTexts.TryGetValue("EN", out update))
                {
                    // a language the update has no texts for: English instead of a blank
                    new StrFile(update).Entries.ForEach(delegate(StrFile.Entry e) { if (!table.Contains(e.Key)) { table.Set(e.Key, e.Text, e.Name); } });
                }
                tables[language] = table;
                like = like ?? game;
            }
            if (tables.Count == 0)
            {
                throw new InvalidOperationException("The game folder has no " + TextTable + ".str in Media\\StringTables.");
            }
            List<StrFile> all = new List<StrFile>(tables.Values);
            foreach (Kit kit in project.Kits)
            {
                string own = "IDS_BodyKit_" + project.Car.ToString(CultureInfo.InvariantCulture) + "_" + kit.Letter;
                foreach (Text text in new Text[] { kit.Name, kit.Description })
                {
                    text.Entry = text.Entry ?? own + ((text == kit.Name) ? "_Name" : "_Description");
                    if (text.Key == 0 || all.Exists(delegate(StrFile t) { return t.Entries.Exists(delegate(StrFile.Entry e) { return e.Key == text.Key && e.Name != text.Entry; }); }))
                    {
                        text.Key = DlcPackage.FreeKey(all, 0xFFFD);
                    }
                    foreach (KeyValuePair<string, StrFile> table in tables)
                    {
                        string value;
                        table.Value.Set(text.Key, (text.Other != null && text.Other.TryGetValue(table.Key, out value)) ? value : text.Value, text.Entry);
                    }
                }
            }
            string name = "StringTables_pri_" + priority.ToString(CultureInfo.InvariantCulture) + ".zip";
            ForzaZip.KeepGameMethod(like);
            ForzaZip archive = ForzaZip.CreateLike(like);
            foreach (KeyValuePair<string, StrFile> table in tables)
            {
                archive.Add(table.Key + "/" + TextTable + ".str", table.Value.ToBytes());
            }
            archive.Save(Path.Combine(folder, name));
            DlcPackage.WriteXml(Path.Combine(folder, "zipmount.xml"), "zipmount", new string[] { "   <zip Name=\"" + name + "\" Mount=\"game:\\Media\\StringTables\\\"  /> " });
            DlcPackage.WriteXml(Path.Combine(folder, "stringtables.xml"), "stringtables", new string[] { "   <table Name=\"" + TextTable + "\" /> " });
            report.AppendLine(name + ": " + TextTable + " in " + tables.Count.ToString(CultureInfo.InvariantCulture) + " languages");
        }

        #endregion
    }
}
