namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Text;

    // Create DLC Package for FH1 / FH2 (Dan 2027-01-01): cars ported by CarPortToFh as a package, the game folder only read.
    //   Prepare   a stage laid out as the game folder with what the game really reads: the title update's gamedb.slt (FH1 195 cars, FH2
    //             221: not the folder's 176 / 216) with the merges of every installed package, and the Data_ / List_ string tables with
    //             the installed packages' and the title update's strings. A copy of it stays beside the stage (<stage>_base);
    //   AddCar    one port into the stage: each car reads what the cars before it left there;
    //   Build     what the cars added to the stage, as one STFS file (Xenia and a modded console read the same file).
    // Layout = the official FH1 packs': Media\<offer>.puboffer, DLCZips\<offer>_pri_65.zip (media/cars, wheels, audio, UI, db/patch/
    // <offer>000_merge.slt), the .fsb banks loose in DLCZips\<offer>_pri_65\Media\audio, StringTables_pri_<P>.zip with whole tables,
    // stringtables.xml, zipmount.xml, one ContentOffers row and a ContentOffersMapping row per car (AddOffer): the game lists the cars
    // without an offer BEFORE it reads the packages' merges (FH1 default.xex 824843E8: 824FE938, then 82484300), so a new car without one is
    // never in the shop (user 2027-01-01, Kia Stinger and 360 Modena). A mod pack needs none: its car is the game's.
    public sealed class FhPack
    {
        public const string MarkerName = "ForzaStudioPack.txt";

        public readonly StringBuilder Report = new StringBuilder();
        public readonly Dictionary<string, long> Cars = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);    // media name -> id, this session's

        public long FirstCarId;         // the id of the first car (0: the first free one); the next ones take the next free
        public string LastReport = "";  // the last car's own

        private const string Offers = "ContentOffers";

        private readonly ForzaGame game;
        private readonly string root, content, stage, start;
        private string replaced;                // the package file this pack takes the place of (null: a new one)
        private readonly Dictionary<string, long> oldIds = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        private int stringPriority = 50000;

        // The package file this pack takes the place of: set again after Install, when the pack is built a second time from the same stage.
        public string Replaced
        {
            get { return this.replaced; }
            set { this.replaced = value; }
        }

        // content: the game's ...\<title id>\00000002 folder (may not exist yet); stage: a new folder of this pack.
        public FhPack(ForzaGame game, string root, string content, string stage, string replaced)
        {
            if (!ModPack.IsHorizon(game) || GameInfo.Detect(root) != game)
            {
                throw new InvalidOperationException("The folder is not " + GameInfo.Name(game) + ": " + root);
            }
            this.game = game;
            this.root = root.TrimEnd('\\');
            this.content = content;
            this.stage = stage.TrimEnd('\\');
            this.start = this.stage + "_base";
            this.replaced = replaced;
        }

        private static string Db(string root)
        {
            return Path.Combine(root, "Media\\db\\gamedb.slt");
        }

        private static string Strings(string root)
        {
            return Path.Combine(root, "Media\\StringTables");
        }

        private static bool IsFile(string file, string other)
        {
            return other != null && string.Equals(Path.GetFullPath(file), Path.GetFullPath(other), StringComparison.OrdinalIgnoreCase);
        }

        public void Prepare()
        {
            if (Directory.Exists(this.stage) || Directory.Exists(this.start))
            {
                throw new IOException("The work folder already exists: " + this.stage);
            }
            Dictionary<string, byte[]> update;
            bool updated;
            int packages, merges;
            Write(Db(this.start), this.World(this.replaced, out update, out updated, out packages, out merges));
            this.PrepareStrings(update);
            foreach (string file in Directory.GetFiles(this.start, "*", SearchOption.AllDirectories))
            {
                Write(this.stage + file.Substring(this.start.Length), File.ReadAllBytes(file));
            }
            this.Report.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0}: database {1}, {2} installed package(s), {3} merge(s){4}", GameInfo.Name(this.game),
                updated ? "of the title update" : "of the game folder (no title update installed)", packages, merges, this.oldIds.Count > 0 ? "; replaces a pack of " + this.oldIds.Count + " car(s), their ids kept" : ""));
        }

        // The database the game reads: the title update's (else the folder's) with the merges of the update and of every installed package
        // but one.
        private byte[] World(string without, out Dictionary<string, byte[]> update, out bool updated, out int packages, out int mergeCount)
        {
            update = TitleUpdate.Read(this.content, delegate(string path)
            {
                return path == TitleUpdate.Database || TitleUpdate.IsMerge(path) || (path.StartsWith("stringtables/", StringComparison.Ordinal) && IsCarTable(Path.GetFileNameWithoutExtension(path)));
            });
            byte[] database;
            updated = update.TryGetValue(TitleUpdate.Database, out database);
            if (!updated)
            {
                database = File.ReadAllBytes(Db(this.root));
            }
            List<byte[]> merges = new List<byte[]>(update.Where(f => TitleUpdate.IsMerge(f.Key)).OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => f.Value));
            List<byte[]> mods = new List<byte[]>();
            packages = 0;
            foreach (string file in Directory.Exists(this.content ?? "") ? Directory.GetFiles(this.content) : new string[0])
            {
                if (!StfsReader.IsPackage(file))
                {
                    continue;
                }
                List<byte[]> own = ModCarDb.PackageMerges(file);
                if (IsFile(file, without))
                {
                    foreach (byte[] merge in own)
                    {
                        this.ReadIds(merge);
                    }
                    continue;
                }
                packages++;
                (ModPack.IsModPack(file) ? mods : merges).AddRange(own);      // the mod packs' rows win in game (priority 999): applied last
            }
            merges.AddRange(mods);
            mergeCount = merges.Count;
            return merges.Count == 0 ? database : ModCarDb.Apply(database, merges);
        }

        private void ReadIds(byte[] merge)
        {
            using (SqliteDatabase db = SqliteDatabase.FromBytes(merge))
            {
                if (DbIds.HasTable(db, "Data_Car"))
                {
                    foreach (object[] row in db.Query("SELECT MediaName, Id FROM Data_Car").Rows)
                    {
                        this.oldIds[Convert.ToString(row[0], CultureInfo.InvariantCulture)] = Convert.ToInt64(row[1], CultureInfo.InvariantCulture);
                    }
                }
            }
        }

        // The tables a car's rows name strings of.
        private static bool IsCarTable(string table)
        {
            return table.Equals(Offers, StringComparison.OrdinalIgnoreCase) || table.StartsWith("Data_", StringComparison.OrdinalIgnoreCase) || table.StartsWith("List_", StringComparison.OrdinalIgnoreCase);
        }

        private void PrepareStrings(Dictionary<string, byte[]> update)
        {
            string temp = this.stage + "_layers";
            try
            {
                List<DlcPackage.StringLayer> layers = DlcPackage.StringLayer.Installed(this.content, temp, new StringBuilder(), this.game);
                if (this.replaced != null)
                {
                    string own = Path.GetFileName(this.replaced);
                    layers.RemoveAll(delegate(DlcPackage.StringLayer layer) { return layer.Label.IndexOf(own, StringComparison.OrdinalIgnoreCase) >= 0; });
                }
                layers.ForEach(delegate(DlcPackage.StringLayer layer) { this.stringPriority = Math.Max(this.stringPriority, layer.Priority); });
                this.stringPriority = Math.Max(this.stringPriority, DlcPackage.InstalledNamesPriority(this.content, this.game)) + 1;
                foreach (string zip in Directory.GetFiles(Strings(this.root), "*.zip"))
                {
                    string language = Path.GetFileNameWithoutExtension(zip);
                    ForzaZip archive = new ForzaZip(zip);
                    foreach (ForzaZip.Entry entry in new List<ForzaZip.Entry>(archive.Entries))
                    {
                        string name = Path.GetFileName(entry.Name);
                        if (!name.EndsWith(".str", StringComparison.OrdinalIgnoreCase) || !IsCarTable(name))
                        {
                            continue;
                        }
                        StrFile table = new StrFile(archive.Read(entry));
                        byte[] before = table.ToBytes();
                        DlcPackage.StringLayer.Merge(table, layers, language, name);
                        byte[] own;
                        if (update.TryGetValue("stringtables/" + language.ToLowerInvariant() + "/" + name.ToLowerInvariant(), out own))
                        {
                            new StrFile(own).Entries.ForEach(delegate(StrFile.Entry e) { table.Set(e.Key, e.Text, e.Name); });     // a pack made before the update has older texts
                        }
                        byte[] after = table.ToBytes();
                        if (!after.SequenceEqual(before))
                        {
                            archive.Replace(entry, after);
                        }
                    }
                    string output = Path.Combine(Strings(this.start), Path.GetFileName(zip));
                    Directory.CreateDirectory(Path.GetDirectoryName(output));
                    archive.Save(output);
                }
            }
            finally
            {
                if (Directory.Exists(temp))
                {
                    Directory.Delete(temp, true);
                }
            }
        }

        // One car into the stage; donor null: the nearest car. Returns its id. After an exception the stage is no good any more.
        public long AddCar(string source, string media, string donor)
        {
            return this.AddCar(source, null, media, donor, null);
        }

        // packRoot: the staged DLC package the source car comes from, or null; choices: the window's, or null.
        public long AddCar(string source, string packRoot, string media, string donor, CarPortToFh.Choices choices)
        {
            CarPortToFh port = new CarPortToFh();
            port.SourceRoot = source;
            port.PackRoot = packRoot;
            port.Chosen = choices;
            port.FirstCarId = this.FirstCarId;
            port.TargetRoot = this.root;
            port.OutputRoot = this.stage;
            port.MediaName = media;
            port.DonorMediaName = donor;
            port.XeniaContent = this.ContentRoot();
            port.ReplacedPackage = this.replaced;
            port.ForPack = true;
            long old;
            port.WantedCarId = this.oldIds.TryGetValue((choices == null || string.IsNullOrEmpty(choices.RenameTo)) ? media : choices.RenameTo, out old) ? old : 0;
            port.ReservedIds = this.oldIds.Values;
            bool written = packRoot != null && DlcSource.Materialize(packRoot, media);
            try
            {
                port.Run();
            }
            finally
            {
                if (written)
                {
                    DlcSource.Release(packRoot, media);
                }
                this.LastReport = port.Report.ToString();
                this.Report.AppendLine().Append(port.Report);
            }
            this.Cars[port.CarName] = port.CarId;
            return port.CarId;
        }

        // A make of the window's "+" for the pack's cars, before the cars that take it. Returns its id.
        public long AddMake(CarMakeSpec spec)
        {
            return CarMake.Create(spec, this.root, this.stage, Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "texconv.exe"), this.Report);
        }

        // ...\content\0000000000000000 of ...\content\0000000000000000\<title id>\00000002, as HorizonDlc wants it.
        private string ContentRoot()
        {
            return string.IsNullOrEmpty(this.content) ? null : Path.GetDirectoryName(Path.GetDirectoryName(Path.GetFullPath(this.content).TrimEnd('\\')));
        }

        // The package file, written into 'output' under its content id. The replaced package is not touched here (Install does it).
        public string Build(int offer, string name, string output, byte[] thumbnail)
        {
            return this.Build(offer, name, output, thumbnail, null);
        }

        // into: an installed pack of this class the cars are added to (it was installed when Prepare ran, so its cars, strings and ids are in
        // the stage): the new file has its cars and files too, its offer and its name; offer and name are not used then.
        public string Build(int offer, string name, string output, byte[] thumbnail, string into)
        {
            Dictionary<string, string> old = (into == null) ? null : Marker(into);
            if (into != null)
            {
                if (old == null)
                {
                    throw new InvalidOperationException("Not a package made with Create DLC Package: " + into);
                }
                offer = int.Parse(old["offer"], CultureInfo.InvariantCulture);
                name = old["name"];
            }
            if (this.Cars.Count == 0)
            {
                throw new InvalidOperationException("The pack has no car.");
            }
            string offerText = offer.ToString(CultureInfo.InvariantCulture);
            string work = this.stage + "_package", temp = this.stage + ".stfs";
            if (Directory.Exists(work))
            {
                Directory.Delete(work, true);
            }
            try
            {
                string package = Path.Combine(work, "package"), zips = Path.Combine(package, "Media\\DLCZips"), layer = Path.Combine(work, offerText + "_pri_65"), loose = Path.Combine(layer, "media");
                Directory.CreateDirectory(zips);
                Directory.CreateDirectory(loose);
                this.Report.AppendLine().AppendLine("package: database");
                byte[] before = File.ReadAllBytes(Db(this.start));
                if (into != null)
                {
                    Dictionary<string, byte[]> update;
                    bool updated;
                    int packages, merges;
                    before = this.World(into, out update, out updated, out packages, out merges);
                    this.Unpack(into, offerText, layer);
                }
                byte[] merge = DlcPackage.BuildMerge(before, File.ReadAllBytes(Db(this.stage)), offer, this.Report, false, false);
                int nameKey, textKey;
                this.FreeOfferKeys(out nameKey, out textKey);
                merge = this.AddOffer(before, merge, offer, nameKey, textKey);
                Write(Path.Combine(loose, "db\\patch\\" + offerText + "000_merge.slt"), merge);
                Dictionary<string, bool> whole = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
                using (SqliteDatabase db = SqliteDatabase.FromBytes(merge))
                {
                    foreach (string table in new string[] { "Data_Car", "List_Wheels" })
                    {
                        foreach (object[] row in DbIds.HasTable(db, table) ? db.Query("SELECT MediaName FROM " + table).Rows : new List<object[]>())
                        {
                            string media = Convert.ToString(row[0], CultureInfo.InvariantCulture);
                            whole[media] = whole["TireA" + media] = whole["TireB" + media] = whole["TireC" + media] = true;
                        }
                    }
                }
                Dictionary<string, long> makeIds = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                Dictionary<string, List<long>> unlockIds = new Dictionary<string, List<long>>(StringComparer.OrdinalIgnoreCase);
                using (SqliteDatabase db = SqliteDatabase.FromBytes(merge))
                {
                    DlcPackage.MakeRuleIds(db, makeIds, unlockIds);
                }
                this.Report.AppendLine("package: files");
                DlcPackage.CopyPortedFiles(this.root, this.stage, loose, whole, offer, new List<string>(), makeIds, unlockIds, this.Report);
                this.DropInstalled(layer, into);
                this.WriteStrings(zips, merge, offer, name, nameKey, textKey);
                DlcPackage.WriteStoredZip(layer, Path.Combine(zips, offerText + "_pri_65.zip"), ".fsb");
                foreach (string bank in Directory.GetFiles(layer, "*.fsb", SearchOption.AllDirectories))
                {
                    Write(Path.Combine(zips, offerText + "_pri_65\\Media") + bank.Substring(loose.Length), File.ReadAllBytes(bank));
                }
                Write(Path.Combine(package, "Media\\" + offerText + ".puboffer"), new byte[] { 0x20, 0x0D, 0x0A });
                StringBuilder marker = new StringBuilder();
                marker.Append("game=" + RimPack.Tag(this.game) + "\r\noffer=" + offerText + "\r\nname=" + name + "\r\n");
                if (old != null)
                {
                    foreach (string car in old["ports"].Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        marker.Append("port=" + car + "\r\n");
                    }
                }
                foreach (KeyValuePair<string, long> car in this.Cars)
                {
                    marker.Append("port=" + car.Key + " " + car.Value.ToString(CultureInfo.InvariantCulture) + "\r\n");
                }
                marker.Append("Made by ForzaStudio EVO (Create DLC Package).\r\n");
                Write(Path.Combine(package, MarkerName), Encoding.UTF8.GetBytes(marker.ToString()));
                string id = StfsPackage.Write(package, temp, InstalledDlc.TitleId(this.game), 2, name, "ForzaStudio EVO DLC pack", DlcPackage.GameTitle(this.game), thumbnail);
                Directory.CreateDirectory(output);
                string file = Path.Combine(output, id);
                if (File.Exists(file))
                {
                    File.Delete(file);
                }
                File.Move(temp, file);
                foreach (string hidden in DlcPackage.ShadowedBy(this.root, whole.Keys))
                {
                    if (!Directory.Exists(Path.Combine(layer, hidden.Substring(0, hidden.Length - ".zip".Length))))
                    {
                        continue;       // the pack does not carry it: the game's own
                    }
                    this.Report.AppendLine("WARNING the game folder has " + hidden + " (an earlier import): the game shows that one, not the pack's. Uninstall it there first.");
                }
                this.Report.AppendLine(string.Format(CultureInfo.InvariantCulture, "package {0} \"{1}\": offer {2}, {3} car(s), {4:0.0} MB", file, name, offer, this.Cars.Count, new FileInfo(file).Length / 1048576.0));
                return file;
            }
            finally
            {
                if (Directory.Exists(work))
                {
                    Directory.Delete(work, true);
                }
                if (File.Exists(temp))
                {
                    File.Delete(temp);
                }
            }
        }

        private string Title()
        {
            return InstalledDlc.TitleId(this.game).ToString("X8", CultureInfo.InvariantCulture);
        }

        // Two ContentOffers.str keys free in every language, for the pack's name and description.
        private void FreeOfferKeys(out int nameKey, out int textKey)
        {
            List<StrFile> tables = new List<StrFile>();
            foreach (string zip in Directory.GetFiles(Strings(this.stage), "*.zip"))
            {
                ForzaZip archive = new ForzaZip(zip);
                foreach (ForzaZip.Entry entry in archive.Entries)
                {
                    if (Path.GetFileName(entry.Name).Equals(Offers + ".str", StringComparison.OrdinalIgnoreCase))
                    {
                        tables.Add(new StrFile(archive.Read(entry)));
                    }
                }
            }
            if (tables.Count == 0)
            {
                throw new InvalidOperationException("The game's string tables have no " + Offers + ".str.");
            }
            nameKey = DlcPackage.FreeKey(tables, 0xFFFE);
            textKey = DlcPackage.FreeKey(tables, nameKey - 1);
        }

        // The pack's offer and its cars' mapping rows into the merge. An offer of the same pack that came with its rows (Add To Package) is
        // made again with all the cars.
        private byte[] AddOffer(byte[] before, byte[] merge, int offer, int nameKey, int textKey)
        {
            using (SqliteDatabase game = SqliteDatabase.FromBytes(before))
            using (SqliteDatabase db = SqliteDatabase.FromBytes(merge))
            {
                foreach (string table in new string[] { Offers, "ContentOffersMapping" })
                {
                    if (DbIds.HasTable(db, table))
                    {
                        db.Execute("DROP TABLE " + SqliteDatabase.Quote(table));
                    }
                }
                List<long> cars = new List<long>();
                foreach (object[] row in db.Query("SELECT Id FROM Data_Car ORDER BY Id").Rows)
                {
                    cars.Add(Convert.ToInt64(row[0], CultureInfo.InvariantCulture));
                }
                DlcPackage.AddOffer(game, db, offer, cars, this.Report, this.Title());
                string like = Convert.ToString(game.Scalar("SELECT DisplayName FROM ContentOffers WHERE DisplayName LIKE '\\_&%' ESCAPE '\\' LIMIT 1"), CultureInfo.InvariantCulture);
                uint table16;
                if (like.Length < 3 || !uint.TryParse(like.Substring(2), NumberStyles.None, CultureInfo.InvariantCulture, out table16))
                {
                    throw new InvalidOperationException("The game database has no ContentOffers string to take the table id from.");
                }
                table16 &= 0xFFFF0000;
                // the game's own picture, as its base offers have
                db.Execute("UPDATE ContentOffers SET DisplayName = ?, Description = ?, ImagePath = ?, ThumbPath = ?",
                    "_&" + (table16 | (uint) nameKey).ToString(CultureInfo.InvariantCulture), "_&" + (table16 | (uint) textKey).ToString(CultureInfo.InvariantCulture),
                    "GAME:\\Media\\UI\\Textures\\UI4\\Marketplace\\PREORDER_LG.tga", "GAME:\\Media\\UI\\Textures\\UI4\\Marketplace\\PREORDER_SM.tga");
                return db.ToBytes();
            }
        }

        // The files of an installed pack into the new one's layer (its database merge and strings are made again).
        private void Unpack(string file, string offer, string layer)
        {
            StfsReader package = StfsReader.Open(file);
            foreach (string name in package.Files())
            {
                string inner = offer + "_pri_65\\Media\\";
                int at = name.IndexOf(inner, StringComparison.OrdinalIgnoreCase);
                if (at >= 0)
                {
                    Write(Path.Combine(layer, "media\\" + name.Substring(at + inner.Length)), package.ReadFile(name));
                }
                else if (Path.GetFileName(name).Equals(offer + "_pri_65.zip", StringComparison.OrdinalIgnoreCase))
                {
                    string entryName = name, mount = "fhpack|" + file + "|" + Guid.NewGuid().ToString("N");
                    ForzaZip.Mount(mount, delegate { return package.OpenFile(entryName); });
                    ForzaZip zip = new ForzaZip(mount);
                    foreach (ForzaZip.Entry entry in zip.Entries)
                    {
                        if (!entry.IsDirectory)
                        {
                            Write(Path.Combine(layer, entry.Name.Replace('/', '\\')), zip.Read(entry));
                        }
                    }
                }
            }
        }

        // The pack of this offer number in the content folder: its file, or null. other: a package that is not one of this class has it.
        public static string FindOffer(string content, int offer, out bool other)
        {
            List<string> found = FindOffers(content, offer, out other);
            return found.Count > 0 ? found[0] : null;
        }

        // Every pack of this class with this offer, the newest first. More than one: the same cars twice.
        public static List<string> FindOffers(string content, int offer, out bool other)
        {
            List<string> found = new List<string>();
            other = false;
            string wanted = offer.ToString(CultureInfo.InvariantCulture) + ".puboffer";
            foreach (string file in Directory.Exists(content ?? "") ? Directory.GetFiles(content) : new string[0])
            {
                if (StfsReader.IsPackage(file) && StfsReader.Open(file).Files().Exists(delegate(string f) { return Path.GetFileName(f).Equals(wanted, StringComparison.OrdinalIgnoreCase); }))
                {
                    if (Marker(file) != null)
                    {
                        found.Add(file);
                    }
                    else
                    {
                        other = true;
                    }
                }
            }
            return found.OrderByDescending(f => File.GetLastWriteTimeUtc(f)).ToList();
        }

        // Files an installed package has under the same name (wheels, tunings, banks of a DLC car) stay that package's: at the same priority
        // the game would take either one.
        private void DropInstalled(string layer, string into)
        {
            HorizonDlc dlc = new HorizonDlc(this.game, this.ContentRoot(), into ?? this.replaced);
            List<string> dropped = new List<string>();
            foreach (string file in Directory.GetFiles(layer, "*", SearchOption.AllDirectories))
            {
                string name = file.Substring(layer.Length + 1).Replace('\\', '/').ToLowerInvariant();
                if (dlc.Entries.Contains(name) && !name.StartsWith("media/cars/", StringComparison.Ordinal))
                {
                    File.Delete(file);
                    dropped.Add(name.Substring("media/".Length));
                }
            }
            if (dropped.Count > 0)
            {
                this.Report.AppendLine("  " + dropped.Count + " file(s) left to the installed DLC that has them (the pack needs it): " + string.Join(", ", dropped.Take(8).ToArray()) + (dropped.Count > 8 ? " ..." : ""));
            }
        }

        // Every table the pack's rows name strings of, whole, when it is not the game's own any more: also when the strings were there already
        // because a newer pack was built on this one's (that pack may be removed; this one keeps its names).
        private void WriteStrings(string zips, byte[] merge, int offer, string name, int nameKey, int textKey)
        {
            SortedDictionary<string, byte[]> files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
            SortedDictionary<string, bool> tables = new SortedDictionary<string, bool>(StringComparer.Ordinal);
            List<string> named;
            using (SqliteDatabase db = SqliteDatabase.FromBytes(merge))
            {
                named = new List<string>(DbIds.Schema(db).Keys);
            }
            ForzaZip like = null;
            foreach (string zip in Directory.GetFiles(Strings(this.stage), "*.zip"))
            {
                ForzaZip now = new ForzaZip(zip), game = new ForzaZip(Path.Combine(Strings(this.root), Path.GetFileName(zip)));
                like = like ?? game;
                foreach (ForzaZip.Entry entry in now.Entries)
                {
                    string table = Path.GetFileNameWithoutExtension(entry.Name);
                    if (!entry.IsDirectory && table.Equals(Offers, StringComparison.OrdinalIgnoreCase))
                    {
                        // the pack's name, with the names of the installed packages' offers (a package's table replaces the whole one)
                        StrFile texts = new StrFile(now.Read(entry));
                        string id = DlcPackage.OfferId(offer, this.Title());
                        texts.Set(nameKey, name, "IDS_DisplayName_" + id);
                        texts.Set(textKey, name, "IDS_Description_" + id);
                        files[Path.GetFileNameWithoutExtension(zip) + "/" + table + ".str"] = texts.ToBytes();
                        tables[table] = true;
                        continue;
                    }
                    ForzaZip.Entry own = game.Find(entry.Name);
                    if (!entry.IsDirectory && named.Exists(t => t.Equals(table, StringComparison.OrdinalIgnoreCase)) && (own == null || own.Crc != entry.Crc || own.UncompressedSize != entry.UncompressedSize))
                    {
                        files[Path.GetFileNameWithoutExtension(zip) + "/" + table + ".str"] = now.Read(entry);
                        tables[table] = true;
                    }
                }
            }
            if (files.Count == 0)
            {
                this.Report.AppendLine("package: no new string");
                return;
            }
            string archiveName = "StringTables_pri_" + this.stringPriority.ToString(CultureInfo.InvariantCulture) + ".zip";
            ForzaZip.KeepGameMethod(like);
            ForzaZip archive = ForzaZip.CreateLike(like);
            foreach (KeyValuePair<string, byte[]> file in files)
            {
                archive.Add(file.Key, file.Value);
            }
            archive.Save(Path.Combine(zips, archiveName));
            DlcPackage.WriteXml(Path.Combine(zips, "zipmount.xml"), "zipmount", new string[] { "   <zip Name=\"" + archiveName + "\" Mount=\"game:\\Media\\StringTables\\\"  /> " });
            DlcPackage.WriteXml(Path.Combine(zips, "stringtables.xml"), "stringtables", tables.Keys.Select(t => "   <table Name=\"" + t + "\" /> ").ToArray());
            this.Report.AppendLine("package: strings " + archiveName + ": " + string.Join(", ", tables.Keys.ToArray()) + " (" + files.Count + " files)");
        }

        // The package file into the game's content folder, in place of the one it replaces. Returns the installed file.
        public static string Install(string file, string content, string replaced)
        {
            Directory.CreateDirectory(content);
            string target = Path.Combine(content, Path.GetFileName(file));
            if (!string.Equals(Path.GetFullPath(file), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(file, target, true);
            }
            if (replaced != null && File.Exists(replaced) && !string.Equals(Path.GetFullPath(replaced), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(replaced);
            }
            return target;
        }

        // The marker's lines of a pack this class made ("name", "offer", "cars" = media names, comma separated), or null.
        public static Dictionary<string, string> Marker(string file)
        {
            try
            {
                if (!StfsReader.IsPackage(file))
                {
                    return null;
                }
                StfsReader package = StfsReader.Open(file);
                if (!package.Files().Exists(delegate(string f) { return f.Equals(MarkerName, StringComparison.OrdinalIgnoreCase); }))
                {
                    return null;
                }
                Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                List<string> cars = new List<string>(), ports = new List<string>();
                foreach (string line in Encoding.UTF8.GetString(package.ReadFile(MarkerName)).Split('\n'))
                {
                    int equals = line.IndexOf('=');
                    if (equals > 0 && line.StartsWith("port=", StringComparison.Ordinal))
                    {
                        ports.Add(line.Substring(equals + 1).Trim());
                        cars.Add(line.Substring(equals + 1).Trim().Split(' ')[0]);
                    }
                    else if (equals > 0)
                    {
                        values[line.Substring(0, equals).Trim()] = line.Substring(equals + 1).Trim();
                    }
                }
                values["cars"] = string.Join(",", cars.ToArray());
                values["ports"] = string.Join(",", ports.ToArray());
                return values;
            }
            catch (Exception)
            {
                return null;
            }
        }

        // The stage and its copies.
        public void Clean()
        {
            foreach (string folder in new string[] { this.stage, this.start })
            {
                if (Directory.Exists(folder))
                {
                    Directory.Delete(folder, true);
                }
            }
        }

        private static void Write(string path, byte[] data)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, data);
        }
    }
}
