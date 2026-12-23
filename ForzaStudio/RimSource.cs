using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;

namespace ForzaStudio
{
    // The stock rims of a game's cars (rim packs): the list with the cars that wear them, and their files from Media\wheels or from
    // an installed package (disc 2, DLC). The game may be another than the pack's (RimConvert). Nothing is written.
    internal sealed class RimSource : IDisposable
    {
        public readonly ForzaGame Game;
        public readonly string Root;
        public readonly string Content;             // Xenia's content folder of the game, may be null
        public readonly byte[] Database;
        public readonly RimShop Shop;
        private readonly StringTable strings;
        private List<RimPack.Stock> stocks;
        private Dictionary<string, KeyValuePair<DlcSource, string>> packaged;       // rim -> package and folder
        private readonly List<DlcSource> packages = new List<DlcSource>();
        private RimFiles wheels;

        public RimSource(string root, string content)
        {
            this.Game = GameInfo.Detect(root);
            this.Root = root;
            this.Content = content;
            string media = Path.Combine(root, "Media");
            this.Database = File.ReadAllBytes(Path.Combine(Path.Combine(media, "db"), "gamedb.slt"));
            string ui = Path.Combine(Path.Combine(media, "UI"), "Textures.zip");
            this.Shop = new RimShop(this.Game, File.Exists(ui) ? new ForzaZip(ui) : null);
            this.strings = StringTable.Load(root, "EN");
        }

        public string Text(string table, string column, object value)
        {
            string raw = value as string;
            return this.strings.Lookup(table, column, raw) ?? raw ?? "";
        }

        // The wheels for the preview and the icons.
        public RimFiles Wheels
        {
            get { return this.wheels = this.wheels ?? new RimFiles(this.Root); }
        }

        public List<RimPack.Stock> Stocks
        {
            get
            {
                if (this.stocks == null)
                {
                    this.stocks = new List<RimPack.Stock>();
                    HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    this.ReadStocks(this.Database, null, seen);
                    this.Packaged();
                    foreach (DlcSource package in this.packages)
                    {
                        byte[] merge = package.Merge();
                        if (merge != null)
                        {
                            this.ReadStocks(merge, package, seen);
                        }
                    }
                    this.stocks.Sort(delegate(RimPack.Stock a, RimPack.Stock b) { return string.Compare(a.Cars, b.Cars, StringComparison.CurrentCultureIgnoreCase); });
                }
                return this.stocks;
            }
        }

        // A rim shared by several cars takes its name and maker from the car it is named after. package: the cars of a DLC that are
        // not in the game's own database (FH1, FM2).
        private void ReadStocks(byte[] database, DlcSource package, HashSet<string> seen)
        {
            using (SqliteDatabase db = SqliteDatabase.FromBytes(database))
            {
                if (!DbIds.HasTable(db, "Data_Car") || !DbIds.HasTable(db, "List_Wheels"))
                {
                    return;
                }
                StringTable own = this.strings;
                if (package != null)
                {
                    own = StringTable.Load(this.Root, "EN");
                    foreach (KeyValuePair<string, byte[]> table in package.StringFiles("EN"))
                    {
                        own.Overlay(Path.GetFileNameWithoutExtension(table.Key), table.Value);
                    }
                }
                // FM2 and the Horizons name the cars without the make
                Dictionary<long, string> makes = new Dictionary<long, string>();
                if (this.Game != ForzaGame.Motorsport3 && this.Game != ForzaGame.Motorsport4)
                {
                    using (SqliteDatabase game = SqliteDatabase.FromBytes(this.Database))
                    {
                        foreach (object[] row in game.Query("SELECT ID, DisplayName FROM List_CarMake").Rows)
                        {
                            makes[Convert.ToInt64(row[0], CultureInfo.InvariantCulture)] = this.Text("List_CarMake", "DisplayName", row[1]);
                        }
                    }
                }
                Dictionary<long, RimPack.Stock> found = new Dictionary<long, RimPack.Stock>();
                foreach (object[] row in db.Query("SELECT w.ID, w.MediaName, c.DisplayName, c.MediaName, c.MakeID, c.ModelShort, c.Id FROM Data_Car c JOIN List_Wheels w ON w.ID = c.StockWheelID ORDER BY (c.MediaName <> w.MediaName COLLATE NOCASE), c.Id").Rows)
                {
                    string media = row[1] as string;
                    if (string.IsNullOrEmpty(media))
                    {
                        continue;
                    }
                    long id = Convert.ToInt64(row[0], CultureInfo.InvariantCulture);
                    string car = Name(own, "DisplayName", row[2], row[3] as string ?? "");
                    long makeId = (row[4] == null || row[4] == DBNull.Value) ? 0 : Convert.ToInt64(row[4], CultureInfo.InvariantCulture);
                    string make, named = car;
                    if (makes.TryGetValue(makeId, out make) && make.Length > 0 && !make.StartsWith("_&", StringComparison.Ordinal) && car.IndexOf(make, StringComparison.CurrentCultureIgnoreCase) < 0)
                    {
                        named = make + " " + car;
                    }
                    RimPack.Stock stock;
                    if (found.TryGetValue(id, out stock))
                    {
                        stock.Cars += ", " + named;
                        continue;
                    }
                    if (!seen.Add(media))
                    {
                        continue;
                    }
                    stock = new RimPack.Stock();
                    stock.WheelId = id;
                    stock.Media = media;
                    stock.Cars = named;
                    stock.Model = Name(own, "ModelShort", row[5], car);
                    stock.MakeId = makeId;
                    stock.CarId = Convert.ToInt64(row[6], CultureInfo.InvariantCulture);
                    stock.Database = database;
                    stock.Source = this;
                    found[id] = stock;
                    this.stocks.Add(stock);
                }
            }
        }

        private static string Name(StringTable strings, string column, object value, string other)
        {
            string raw = value as string, text = strings.Lookup("Data_Car", column, raw) ?? raw ?? "";
            return (text.Length == 0 || text.StartsWith("_&", StringComparison.Ordinal)) ? other : text;
        }

        // The name and the logo's path of a car make: FM4 and FH name the logo (IconPathBase), FM2 and FM3 have its path.
        public static string MakeQuery(SqliteDatabase db)
        {
            bool named = DbIds.Schema(db)["List_CarMake"].Exists(delegate(string c) { return c.Equals("IconPathBase", StringComparison.OrdinalIgnoreCase); });
            return "SELECT ID, DisplayName, " + (named ? "IconPathBase" : "IconPath") + " FROM List_CarMake";
        }

        // The entry of a car make's logo, large (0) or small (1).
        public ForzaZip.Entry MakeLogo(int size, string icon)
        {
            if (string.IsNullOrEmpty(icon))
            {
                return null;
            }
            if (icon.IndexOf('\\') < 0)
            {
                return this.Shop.Find("UI4/Logos/" + ((size == 0) ? "Manufacturer_Logos" : "Manufacturer_Logos_SM") + "/L_MAN_" + icon + "_Logo.xds");
            }
            return this.Shop.Find((size == 0) ? icon : icon.Replace(@"\Manufacturer_Logos\", @"\Manufacturer_Logos_SM\"));
        }

        // The stock rim's car make as the game shows it, and its logo; null when the game has none.
        public string MakeOf(RimPack.Stock stock, out Bitmap logo)
        {
            logo = null;
            using (SqliteDatabase db = SqliteDatabase.FromBytes(this.Database))
            {
                foreach (object[] row in db.Query(MakeQuery(db) + " WHERE ID = ?", stock.MakeId).Rows)
                {
                    ForzaZip.Entry entry = this.MakeLogo(0, row[2] as string);
                    logo = (entry == null) ? null : new XdsTexture(this.Shop.Read(entry)).GetLevelBitmap(0);
                    return this.Text("List_CarMake", "DisplayName", row[1]);
                }
            }
            return null;
        }

        #region Files

        private string WheelZip(string media)
        {
            return Path.Combine(Path.Combine(Path.Combine(this.Root, "Media"), "wheels"), media + ".zip");
        }

        // The rims of the packages in Xenia's content folder (the disc 2 cars' rims are only there), read once. Our own mod packs
        // are left out.
        private Dictionary<string, KeyValuePair<DlcSource, string>> Packaged()
        {
            if (this.packaged != null)
            {
                return this.packaged;
            }
            this.packaged = new Dictionary<string, KeyValuePair<DlcSource, string>>(StringComparer.OrdinalIgnoreCase);
            if (this.Content == null || !Directory.Exists(this.Content))
            {
                return this.packaged;
            }
            foreach (string file in Directory.GetFiles(this.Content))
            {
                try
                {
                    if (!StfsReader.IsPackage(file) || ModPack.IsModPack(file))
                    {
                        continue;
                    }
                    DlcSource source = DlcSource.OpenPackage(file, true);
                    bool any = false;
                    foreach (string path in source.MountedPaths())
                    {
                        string[] part = path.Replace('\\', '/').Split('/');
                        if (part.Length == 4 && part[1].Equals("wheels", StringComparison.OrdinalIgnoreCase) && part[3].EndsWith(".carbin", StringComparison.OrdinalIgnoreCase)
                            && !this.packaged.ContainsKey(part[2]))
                        {
                            this.packaged[part[2]] = new KeyValuePair<DlcSource, string>(source, part[0] + "/" + part[1] + "/" + part[2] + "/");
                            any = true;
                        }
                    }
                    if (any)
                    {
                        this.packages.Add(source);
                    }
                }
                catch (Exception)
                {
                    // a package that cannot be read holds no rim for the list
                }
            }
            return this.packaged;
        }

        // Where the rim's model is: "Game", the package's name, or null when it is not installed.
        public string Where(RimPack.Stock stock)
        {
            if (File.Exists(this.WheelZip(stock.Media)))
            {
                return "Game";
            }
            KeyValuePair<DlcSource, string> package;
            return this.Packaged().TryGetValue(stock.Media, out package) ? (string.IsNullOrEmpty(package.Key.Title) ? "DLC" : package.Key.Title) : null;
        }

        // The files of a folder of media/wheels, from the game's zip or an installed package; empty when neither has it.
        public Dictionary<string, byte[]> WheelFiles(string media)
        {
            Dictionary<string, byte[]> files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            string zipPath = this.WheelZip(media);
            KeyValuePair<DlcSource, string> package;
            if (File.Exists(zipPath))
            {
                ForzaZip zip = new ForzaZip(zipPath);
                foreach (ForzaZip.Entry entry in zip.Entries)
                {
                    if (!entry.IsDirectory)
                    {
                        files[entry.Name.Replace('\\', '/')] = zip.Read(entry);
                    }
                }
            }
            else if (this.Packaged().TryGetValue(media, out package))
            {
                ReadFolder(package.Key, package.Value, files);
            }
            return files;
        }

        public static void ReadFolder(DlcSource source, string folder, Dictionary<string, byte[]> files)
        {
            foreach (string path in source.MountedPaths())
            {
                string name = path.Replace('\\', '/');
                if (name.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && name.Length > folder.Length)
                {
                    files[name.Substring(folder.Length)] = source.ReadMounted(path);
                }
            }
        }

        // An archive of the game's wheels, and a rim's model the conversions take as native one.
        public ForzaZip AnyZip()
        {
            string native = this.WheelZip("BBS_RK");
            return new ForzaZip(File.Exists(native) ? native : Directory.GetFiles(Path.GetDirectoryName(native), "*.zip")[0]);
        }

        public byte[] NativeRim()
        {
            Dictionary<string, byte[]> files = this.WheelFiles("BBS_RK");
            byte[] model;
            if (!files.TryGetValue("BBS_RK.carbin", out model))
            {
                throw new FileNotFoundException("Media\\wheels\\BBS_RK.zip is not in " + this.Root + ": a rim of the game is needed as the frame of the converted one.");
            }
            return model;
        }

        // The rim's files, ready to convert. right: the right wheels' own model, or null.
        public RimConvert.Wheel Open(RimPack.Stock stock, string right)
        {
            RimConvert.Wheel wheel = new RimConvert.Wheel();
            wheel.Media = stock.Media + (right ?? "");
            foreach (KeyValuePair<string, byte[]> file in this.WheelFiles(wheel.Media))
            {
                wheel.Files[file.Key] = file.Value;
            }
            if (wheel.Files.Count == 0)
            {
                return null;
            }
            if (this.Game == ForzaGame.Motorsport2)
            {
                using (SqliteDatabase db = SqliteDatabase.FromBytes(stock.Database))
                {
                    object[] tyre = db.Query("SELECT \"StockTire-FrontWheel-in\", \"StockTire-FrontWidth-mm\", \"StockTire-FrontAspect-pct\" FROM Data_Car WHERE Id = ?", stock.CarId).Rows[0];
                    if (tyre[0] != null && !(tyre[0] is DBNull))
                    {
                        wheel.NominalRim = Convert.ToDouble(tyre[0], CultureInfo.InvariantCulture) * 0.0127;
                        if (tyre[1] != null && tyre[2] != null && !(tyre[1] is DBNull) && !(tyre[2] is DBNull))
                        {
                            wheel.TireOuter = wheel.NominalRim + (Convert.ToDouble(tyre[1], CultureInfo.InvariantCulture) / 1000 * Convert.ToDouble(tyre[2], CultureInfo.InvariantCulture) / 100);
                        }
                    }
                }
            }
            return wheel;
        }

        #endregion

        public void Dispose()
        {
            if (this.wheels != null)
            {
                this.wheels.Dispose();
                this.wheels = null;
            }
        }
    }
}
