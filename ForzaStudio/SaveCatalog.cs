namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text.RegularExpressions;

    // The cars a career can hold, as the running game knows them: the database of the game folder, or the title update's
    // when it has its own, with the merges of the installed packages on top. The Savegame Editor adds cars from here and
    // checks the garage against it: a car of an uninstalled package stops the game (FM3, 2026-12-24).
    public sealed class SaveCatalog : IDisposable
    {
        public sealed class Entry
        {
            public long Id;
            public string Name;       // "Toyota Supra RZ (1998)"
            public string Media;      // "TOY_SupraRZ_98"
            public string Origin;     // Game, Title update, or the package's name
        }

        public readonly string Folder;
        public readonly SortedDictionary<long, Entry> Cars = new SortedDictionary<long, Entry>();
        public readonly List<long> Levels = new List<long>();      // points needed for level i
        public readonly List<string> Notes = new List<string>();   // packages that could not be read
        public SqliteDatabase Db { get; private set; }

        private readonly List<string> others;
        private Dictionary<string, HashSet<long>> elsewhere;

        // The tables a stock garage row is made from (SaveStockCar).
        private static readonly Regex Needed = new Regex("^(Data_Car|StockGarage|Data_Engine|Combo_Colors|List_CarMake|List_Upgrade.*)$", RegexOptions.IgnoreCase);

        private SaveCatalog(string folder, List<string> others)
        {
            this.Folder = folder;
            this.others = others;
        }

        public static string DatabaseOf(string folder)
        {
            return Path.Combine(Path.Combine(Path.Combine(folder, "Media"), "db"), "gamedb.slt");
        }

        // The game folders to choose from: the one in Settings and its neighbours with the same name, with and without _DEV.
        // A plain copy comes first: it is the game as the emulator starts it with packages and title updates.
        public static List<string> Folders(string configured, string game, string saved)
        {
            List<string> found = new List<string>();
            Action<string> add = delegate(string path)
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(DatabaseOf(path)) && !found.Exists(delegate(string f) { return string.Equals(f, path, StringComparison.OrdinalIgnoreCase); }))
                {
                    found.Add(path);
                }
            };
            if (!string.IsNullOrEmpty(configured))
            {
                string path = configured.TrimEnd('\\', '/');
                string plain = path.EndsWith("_DEV", StringComparison.OrdinalIgnoreCase) ? path.Substring(0, path.Length - 4) : path;
                add(plain);
                add(path);
                add(plain + "_DEV");
            }
            add(saved);
            return found;
        }

        // content = ...\content\0000000000000000 (packages and title updates of every profile), or null.
        public static SaveCatalog Load(string game, string folder, string content, List<string> others)
        {
            SaveCatalog catalog = new SaveCatalog(folder, others);
            try
            {
                catalog.Read(game, content);
                return catalog;
            }
            catch (Exception)
            {
                catalog.Dispose();
                throw;
            }
        }

        private void Read(string game, string content)
        {
            this.Db = SqliteDatabase.FromBytes(File.ReadAllBytes(DatabaseOf(this.Folder)));
            this.ReadCars(this.Db, "Game");
            string title = (content == null) ? null : Path.Combine(content, SaveGame.TitleId(game));
            if (title == null || !Directory.Exists(title))
            {
                this.Notes.Add("no package folder (" + (title ?? "content\\0000000000000000") + ")");
                title = null;
            }
            if (title != null)
            {
                foreach (string file in FilesOf(Path.Combine(title, "000B0000")))
                {
                    this.Package(file, delegate(string name) { return name.EndsWith("gamedb.slt", StringComparison.OrdinalIgnoreCase); }, delegate(byte[] data, string origin)
                    {
                        this.Db.Dispose();
                        this.Db = SqliteDatabase.FromBytes(data);
                        // the title update's database takes the place of the game's
                        List<long> gone = new List<long>(this.Cars.Keys);
                        this.ReadCars(this.Db, "Title update");
                        foreach (long id in gone)
                        {
                            if (this.Db.Scalar("SELECT 1 FROM Data_Car WHERE Id = ?", id) == null)
                            {
                                this.Cars.Remove(id);
                            }
                        }
                    });
                }
                this.Db.Begin();
                foreach (string file in FilesOf(Path.Combine(title, "00000002")))
                {
                    this.Package(file, delegate(string name) { return name.EndsWith("_merge.slt", StringComparison.OrdinalIgnoreCase); }, this.Merge);
                }
                this.Db.Commit();
            }
            foreach (object[] row in this.Db.Query("SELECT XP FROM PlayerLevelDef ORDER BY Id").Rows)
            {
                this.Levels.Add(Convert.ToInt64(row[0], CultureInfo.InvariantCulture));
            }
            this.ReadNames();
        }

        private static List<string> FilesOf(string folder)
        {
            List<string> files = new List<string>();
            if (Directory.Exists(folder))
            {
                files.AddRange(Directory.GetFiles(folder, "*", SearchOption.AllDirectories));
                files.Sort(StringComparer.OrdinalIgnoreCase);
            }
            return files;
        }

        // Every wanted database of a package: an STFS file, or a loose file or zip of a package kept as a folder.
        private void Package(string file, Predicate<string> wanted, Action<byte[], string> use)
        {
            try
            {
                if (wanted(file))
                {
                    use(File.ReadAllBytes(file), Path.GetFileNameWithoutExtension(file));
                }
                else if (LayerZip(file))
                {
                    Zip(file, wanted, use, Path.GetFileNameWithoutExtension(file));
                }
                else if (StfsReader.IsPackage(file))
                {
                    StfsReader package = StfsReader.Open(file);
                    string origin = (package.DisplayName ?? "").Trim();
                    foreach (string name in package.Files())
                    {
                        if (wanted(name))
                        {
                            use(package.ReadFile(name), origin);
                        }
                        else if (LayerZip(name))
                        {
                            string inner = name;
                            string mount = "save-catalog:" + file + "|" + name;
                            ForzaZip.Mount(mount, delegate { return package.OpenFile(inner); });
                            Zip(mount, wanted, use, origin);
                        }
                    }
                }
            }
            catch (Exception e)
            {
                this.Notes.Add(Path.GetFileName(file) + ": " + e.Message);
            }
        }

        private static bool LayerZip(string name)
        {
            return name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && name.IndexOf("StringTables", StringComparison.OrdinalIgnoreCase) < 0;
        }

        private static void Zip(string path, Predicate<string> wanted, Action<byte[], string> use, string origin)
        {
            ForzaZip zip = new ForzaZip(path);
            foreach (ForzaZip.Entry entry in zip.Entries)
            {
                if (wanted(entry.Name))
                {
                    use(zip.Read(entry), origin);
                }
            }
        }

        private static List<string> ColumnsOf(SqliteDatabase db, string table)
        {
            List<string> columns = new List<string>();
            foreach (object[] row in db.Query("PRAGMA table_info(" + SqliteDatabase.Quote(table) + ")").Rows)
            {
                columns.Add((string) row[1]);
            }
            return columns;
        }

        // A package's rows over the catalogue's, the way the game does it: the same Id is replaced.
        private void Merge(byte[] data, string origin)
        {
            using (SqliteDatabase merge = SqliteDatabase.FromBytes(data))
            {
                foreach (object[] found in merge.Query("SELECT name FROM sqlite_master WHERE type = 'table'").Rows)
                {
                    string table = (string) found[0];
                    if (!Needed.IsMatch(table))
                    {
                        continue;
                    }
                    List<string> own = ColumnsOf(this.Db, table);
                    List<string> shared = ColumnsOf(merge, table).FindAll(delegate(string c) { return own.Exists(delegate(string o) { return string.Equals(o, c, StringComparison.OrdinalIgnoreCase); }); });
                    if (shared.Count == 0)
                    {
                        continue;
                    }
                    string quoted = SqliteDatabase.Quote(table);
                    string keyName = table.Equals("Data_Engine", StringComparison.OrdinalIgnoreCase) ? "EngineID" : "Id";
                    int key = shared.FindIndex(delegate(string c) { return string.Equals(c, keyName, StringComparison.OrdinalIgnoreCase); });
                    if (key >= 0)
                    {
                        this.Db.Execute("CREATE INDEX IF NOT EXISTS " + SqliteDatabase.Quote("save_" + table) + " ON " + quoted + " (" + SqliteDatabase.Quote(shared[key]) + ")");
                    }
                    string list = string.Join(", ", shared.ConvertAll<string>(SqliteDatabase.Quote).ToArray());
                    string insert = "INSERT OR REPLACE INTO " + quoted + " (" + list + ") VALUES (" + string.Join(", ", shared.ConvertAll<string>(delegate(string c) { return "?"; }).ToArray()) + ")";
                    foreach (object[] row in merge.Query("SELECT " + list + " FROM " + quoted).Rows)
                    {
                        if (key >= 0)
                        {
                            this.Db.Execute("DELETE FROM " + quoted + " WHERE " + SqliteDatabase.Quote(shared[key]) + " = ?", row[key]);
                        }
                        this.Db.Execute(insert, row);
                    }
                }
                if (merge.Scalar("SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'Data_Car'") != null)
                {
                    this.ReadCars(merge, origin.Length > 0 ? origin : "Package");
                }
            }
        }

        private void ReadCars(SqliteDatabase db, string origin)
        {
            foreach (object[] row in db.Query("SELECT Id, MediaName FROM Data_Car").Rows)
            {
                long id = Convert.ToInt64(row[0], CultureInfo.InvariantCulture);
                string media = Convert.ToString(row[1], CultureInfo.InvariantCulture);
                Entry before;
                if (origin == "Title update" && this.Cars.TryGetValue(id, out before))
                {
                    before.Media = media;
                    continue;
                }
                this.Cars[id] = new Entry { Id = id, Media = media, Name = media, Origin = origin };
            }
        }

        // The names the game shows, for its own cars; the others keep their media name (their texts are in the packages).
        private void ReadNames()
        {
            List<string> languages = StringTable.Languages(this.Folder);
            string language = languages.Contains("EN") ? "EN" : (languages.Count > 0 ? languages[0] : null);
            if (language == null)
            {
                return;
            }
            try
            {
                StringTable texts = StringTable.Load(this.Folder, language);
                Dictionary<long, string> makes = new Dictionary<long, string>();
                foreach (object[] row in this.Db.Query("SELECT ID, DisplayName FROM List_CarMake").Rows)
                {
                    makes[Convert.ToInt64(row[0])] = texts.Lookup("List_CarMake", "DisplayName", row[1] as string);
                }
                foreach (object[] row in this.Db.Query("SELECT Id, DisplayName, MakeID, Year FROM Data_Car").Rows)
                {
                    Entry car;
                    string name = texts.Lookup("Data_Car", "DisplayName", row[1] as string);
                    if (string.IsNullOrEmpty(name) || !this.Cars.TryGetValue(Convert.ToInt64(row[0]), out car) || car.Origin != "Game")
                    {
                        continue;
                    }
                    string make;
                    if (row[2] != null && makes.TryGetValue(Convert.ToInt64(row[2]), out make) && !string.IsNullOrEmpty(make) && !name.StartsWith(make, StringComparison.OrdinalIgnoreCase))
                    {
                        name = make + " " + name;
                    }
                    string year = Convert.ToString(row[3], CultureInfo.InvariantCulture);
                    car.Name = name.StartsWith(year, StringComparison.Ordinal) ? name : name + " (" + year + ")";
                }
            }
            catch (Exception e)
            {
                this.Notes.Add("Car names: " + e.Message);
            }
        }

        // The level of an amount of points.
        public long LevelOf(long points)
        {
            int level = 0;
            for (int i = 1; i < this.Levels.Count && this.Levels[i] <= points; i++)
            {
                level = i;
            }
            return level;
        }

        // The name of another copy of the game that has the car ("FM3_Extracted_DEV"), or null.
        public string FoundElsewhere(long id)
        {
            if (this.elsewhere == null)
            {
                this.elsewhere = new Dictionary<string, HashSet<long>>();
                foreach (string other in this.others ?? new List<string>())
                {
                    if (string.Equals(other, this.Folder, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    HashSet<long> ids = new HashSet<long>();
                    try
                    {
                        using (SqliteDatabase db = SqliteDatabase.FromBytes(File.ReadAllBytes(DatabaseOf(other))))
                        {
                            foreach (object[] row in db.Query("SELECT Id FROM Data_Car").Rows)
                            {
                                ids.Add(Convert.ToInt64(row[0]));
                            }
                        }
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                    this.elsewhere[Path.GetFileName(other)] = ids;
                }
            }
            foreach (KeyValuePair<string, HashSet<long>> copy in this.elsewhere)
            {
                if (copy.Value.Contains(id))
                {
                    return copy.Key;
                }
            }
            return null;
        }

        public void Dispose()
        {
            if (this.Db != null)
            {
                this.Db.Dispose();
                this.Db = null;
            }
        }
    }
}
