using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace ForzaStudio
{
    // Rim packs (user 2026-12-16), step 1: rims of cars sold in the upgrade shop, for every car, in a small DLC package of their own.
    // FM2, FM3, FM4, FH1 and FH2; the rims come from the cars of any of the five games (RimSource, RimConvert). The game's files are
    // never changed. What differs per game is in RimShop; below is FM4.
    //
    // How the shop finds a rim (the SQL in default.xex, the same condition in the five games):
    //   SELECT ... PartManufacturerID AS ManufacturerID, Price ... FROM List_Wheels WHERE Price != 0 AND PartManufacturerID != 0
    // first one tile per maker (name List_PartManufacturer.PartManufacturer, logo Car_Parts_Logos\<LogoPath>), then the maker's
    // rims by price, each with List_Wheels.DisplayName and UI4\Upgrades\Tires_Rims\Licensed_Rims\<IconPath>. IsStock is not read.
    // The game's aftermarket rims have their names as plain text, so the rims need no string table. The makers do: the shop sorts
    // them with COLLATE LOCALIZED, where a plain text is empty (in game 2026-12-16: "Mine's" came first, without its name). A car
    // make taken as maker points at the make's own string; a maker made by the user gets a string of its own (MakerStrings).
    //
    // The package is written as the mod packs (ModPack): one STFS file, one <offer>_pri_999.zip with lower case names:
    //   media/wheels/<rim>/...                                             the rim's files, renamed
    //   media/ui/textures/ui4/upgrades/tires_rims/licensed_rims/<rim>.xds  the shop icon (RimIcon)
    //   media/ui/textures/ui4/logos/car_parts_logos[_sm]/<logo>.xds        a maker FM4 lacks (RUF, Holden...) or made by the user
    //   beside it StringTables_pri_<P>.zip with List_PartManufacturer.str of every language, only with makers made by the user
    //   media/db/patch/<offer>000_merge.slt                                List_Wheels (+ List_PartManufacturer)
    // Its marker carries rims=<count>, so Mod Packs lists and uninstalls it. Built again under the same name, a pack keeps its
    // offer and the rims their ids: the savegames hold the rim's id.
    public sealed class RimPack : IDisposable
    {
        public const string RimsKey = "rims";
        private const string IconsKey = "icons";            // marker: the rims whose icon is the user's image
        private const string EmptyKey = "empty";            // marker: the empty rims
        private const string OwnTag = "OWN";                // marker, in sources: a model of the user's (From = Unknown)
        private const string SourcesKey = "sources";        // marker: the rims from another game, "<rim>:<FM2>"
        private const string OwnLogo = "fs_own_";
        private const string MakerTable = "List_PartManufacturer";
        private const string NormTable = "WheelNormOffsets";
        private const string RightSide = "_rightside";      // two cars of FM4: LAM_Reventon_08, MER_SLR_05
        public const long DefaultPrice = 3600;      // the game's: 3200 to 3800
        private const string Suffix = "_Rim";

        public sealed class Maker
        {
            public long Id;                 // List_PartManufacturer.Id, 0 = a new row
            public string Name;             // as the game shows it
            public string Reference;        // PartManufacturer ("_&<string>", FM2 plain text)
            public string Logo;             // LogoPath
            public string MakeIcon;         // the car make whose logo is shipped (List_CarMake.IconPathBase), null: the game has the logo
            public byte[][] OwnLogos;       // a maker made by the user: its logos (large, small)

            // A maker the pack carries: its row and its logos.
            public bool Carried
            {
                get { return this.MakeIcon != null || this.OwnLogos != null; }
            }

            public override string ToString()
            {
                return this.Name;
            }
        }

        public sealed class Rim
        {
            public long Id;                 // List_Wheels.ID, 0 = not given yet
            public string Media;
            public string Name;
            public Maker Maker;
            public long Price = DefaultPrice;
            public string Source;
            public ForzaGame From;          // the game the rim comes from
            public double? NormOffset;      // WheelNormOffsets: sideways place, from FM2 only (its stock rims have one, the others' do not)
            public WheelScale.Status Scale;
            public Dictionary<string, object> Row = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, byte[]> Files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);   // names relative to the rim's folder
            public Dictionary<string, byte[]> RightFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);     // <rim>_rightside: the right wheels' own model; empty for nearly every rim
            public byte[] Icon;             // xds
            public bool OwnIcon;            // an image of the user's instead of the model
            public bool Placeholder;        // an empty rim, waiting for a model

            public string Model
            {
                get { return this.Media.ToLowerInvariant() + ".carbin"; }
            }

            public string RightModel
            {
                get { return this.Media.ToLowerInvariant() + RightSide + ".carbin"; }
            }

            internal Rim Copy()
            {
                Rim copy = (Rim) this.MemberwiseClone();
                copy.Files = new Dictionary<string, byte[]>(this.Files, StringComparer.OrdinalIgnoreCase);
                return copy;
            }

            // What SetModel made on a copy.
            internal void Take(Rim made)
            {
                this.Files = made.Files;
                this.RightFiles = made.RightFiles;
                this.Icon = made.Icon;
                this.Scale = made.Scale;
                this.Placeholder = made.Placeholder;
                this.From = made.From;
                this.Source = made.Source;
            }
        }

        // A stock rim of the game with the cars that wear it.
        public sealed class Stock
        {
            public long WheelId;
            public string Media;
            public string Cars;
            public string Model;            // the first car's short name: the rim's name in the shop
            public long MakeId;
            public long CarId;
            internal byte[] Database;       // the game's or the package's that has the rim
            internal RimSource Source;
        }

        public readonly ForzaGame Game;
        public readonly string Root;                // the game folder, only read
        public readonly string Content;             // Xenia's content folder of the game, may be null or not there yet
        internal readonly RimShop Shop;
        public readonly List<Maker> Makers = new List<Maker>();
        private readonly RimSource own;             // the pack's game
        private readonly Dictionary<ForzaGame, RimSource> sources = new Dictionary<ForzaGame, RimSource>();
        private readonly byte[] gameDb;
        private readonly Dictionary<string, Maker> makerOfMake = new Dictionary<string, Maker>(StringComparer.CurrentCultureIgnoreCase);     // by the make's name
        private HashSet<string> packMedia;          // the rims of the installed packs, read when a rim is added

        public RimPack(string root, string content)
        {
            this.Root = root;
            this.Content = content;
            this.own = new RimSource(root, content);
            this.Game = this.own.Game;
            this.Shop = this.own.Shop;
            this.gameDb = this.own.Database;
            this.sources[this.Game] = this.own;
            using (SqliteDatabase db = SqliteDatabase.FromBytes(this.gameDb))
            {
                this.ReadMakers(db);
            }
            // The makers the user made for the rim packs installed: they can be picked for another pack too.
            foreach (string file in Installed(content).Values)
            {
                try
                {
                    DlcSource source = DlcSource.OpenPackage(file, true);
                    using (SqliteDatabase db = SqliteDatabase.FromBytes(source.Merge()))
                    {
                        this.ReadPackMakers(source, db);
                    }
                }
                catch (Exception)
                {
                    // a pack that cannot be read: Load tells why when it is opened
                }
            }
            if (this.Makers.Count == 0)
            {
                throw new InvalidDataException("No maker logo was found in Media\\UI\\Textures.zip of " + root + ".");
            }
        }

        #region The game's rims and makers

        // The stock rims of the pack's own game.
        public List<Stock> Stocks
        {
            get { return this.own.Stocks; }
        }

        // The rims of a game; null when its folder is not set (Settings).
        internal RimSource Source(ForzaGame game)
        {
            RimSource source;
            if (!this.sources.TryGetValue(game, out source))
            {
                string folder = GameInfo.ConfiguredFolder(game);
                source = (folder == null) ? null : new RimSource(folder, InstalledDlc.ContentFolder(game));
                this.sources[game] = source;
            }
            return source;
        }

        private bool HasLogo(string logo)
        {
            return !string.IsNullOrEmpty(logo) && this.Shop.Find(this.Shop.LogoFile(0, logo)) != null;
        }

        // The part makers whose logo the game has, plus one per car make: the part maker of that name (most car makes are one
        // already), or a new row with the make's own name and logo (RUF, GMC, Holden...).
        private void ReadMakers(SqliteDatabase db)
        {
            Dictionary<string, Maker> byName = new Dictionary<string, Maker>(StringComparer.CurrentCultureIgnoreCase);
            List<Maker> bare = new List<Maker>();
            foreach (object[] row in db.Query("SELECT Id, PartManufacturer, LogoPath FROM List_PartManufacturer WHERE Id <> 0 ORDER BY Id").Rows)
            {
                Maker maker = new Maker();
                maker.Id = Convert.ToInt64(row[0], CultureInfo.InvariantCulture);
                maker.Reference = row[1] as string;
                maker.Name = this.own.Text("List_PartManufacturer", "PartManufacturer", row[1]);
                maker.Logo = this.Shop.LogoName(row[2] as string);
                if (maker.Name.Length == 0)
                {
                    continue;
                }
                if (!this.HasLogo(maker.Logo))
                {
                    bare.Add(maker);
                }
                else if (!byName.ContainsKey(maker.Name))
                {
                    byName[maker.Name] = maker;
                    this.Makers.Add(maker);
                }
            }
            foreach (object[] row in db.Query(RimSource.MakeQuery(db) + " ORDER BY ID").Rows)
            {
                string name = this.own.Text("List_CarMake", "DisplayName", row[1]);
                string icon = row[2] as string;
                Maker maker;
                if (name.Length == 0)
                {
                    continue;
                }
                if (!byName.TryGetValue(name, out maker))
                {
                    if (this.own.MakeLogo(0, icon) == null)
                    {
                        continue;
                    }
                    maker = bare.Find(delegate(Maker m) { return !string.IsNullOrEmpty(m.Logo) && string.Equals(m.Name, name, StringComparison.CurrentCultureIgnoreCase); });
                    if (maker == null)
                    {
                        maker = new Maker();
                        maker.Name = name;
                        maker.Reference = this.Shop.MakerStrings ? row[1] as string : name;
                        string plain = Regex.Replace(RimShop.FileName(icon), "^L_MAN_|_Logo$", "", RegexOptions.IgnoreCase);
                        maker.Logo = "fs_" + Regex.Replace(plain.ToLowerInvariant(), "[^a-z0-9]", "");
                    }
                    maker.MakeIcon = icon;
                    byName[name] = maker;
                    this.Makers.Add(maker);
                }
                this.makerOfMake[name] = maker;
            }
            this.SortMakers();
        }

        private void SortMakers()
        {
            this.Makers.Sort(delegate(Maker a, Maker b) { return string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase); });
        }

        // Why a new maker cannot have this name, or null. except: the maker being edited.
        public string MakerProblem(string name, Maker except)
        {
            if (string.IsNullOrEmpty(name))
            {
                return "Give the maker a name.";
            }
            if (name.StartsWith("_&", StringComparison.Ordinal))
            {
                return "The name cannot start with _& (the game reads it as a text number).";
            }
            return this.Makers.Exists(delegate(Maker m) { return m != except && string.Equals(m.Name, name, StringComparison.CurrentCultureIgnoreCase); })
                ? name + " is already in the list of makers." : null;
        }

        // A maker made by the user, with its logos (MakerLogo.Build). Its string is written by Build.
        public Maker AddMaker(string name, byte[][] logos)
        {
            string problem = this.MakerProblem(name, null);
            if (problem != null)
            {
                throw new InvalidOperationException(problem);
            }
            Maker maker = new Maker();
            maker.Name = name;
            string plain = Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]", "");
            string file = OwnLogo + ((plain.Length > 20) ? plain.Substring(0, 20) : plain);
            maker.Logo = file;
            for (int n = 2; this.Makers.Exists(delegate(Maker m) { return string.Equals(m.Logo, maker.Logo, StringComparison.OrdinalIgnoreCase); }); n++)
            {
                maker.Logo = file + "_" + n.ToString(CultureInfo.InvariantCulture);
            }
            maker.OwnLogos = logos;
            this.Makers.Add(maker);
            this.SortMakers();
            return maker;
        }

        // Another name or logo for a maker made by the user; its id stays.
        public void EditMaker(Maker maker, string name, byte[][] logos)
        {
            string problem = this.MakerProblem(name, maker);
            if (problem != null || maker.OwnLogos == null)
            {
                throw new InvalidOperationException(problem ?? maker.Name + " is a maker of the game.");
            }
            maker.Name = name;
            maker.OwnLogos = logos;
            this.SortMakers();
        }

        // The makers a pack carries: their ids, and the ones made by the user with their logos.
        private void ReadPackMakers(DlcSource source, SqliteDatabase db)
        {
            if (!DbIds.HasTable(db, "List_PartManufacturer"))
            {
                return;
            }
            foreach (object[] row in db.Query("SELECT Id, PartManufacturer, LogoPath FROM List_PartManufacturer").Rows)
            {
                string reference = row[1] as string ?? "";
                string logo = this.Shop.LogoName(row[2] as string) ?? "";
                Maker maker = this.Makers.Find(delegate(Maker m) { return m.Carried && m.Reference == reference && m.Logo == logo; });
                string name = reference;
                if (maker == null && reference.StartsWith("_&", StringComparison.Ordinal))
                {
                    name = logo.StartsWith(OwnLogo, StringComparison.OrdinalIgnoreCase) ? PackString(source, reference) : "";
                }
                if (maker == null && name.Length > 0)
                {
                    byte[][] logos = new byte[this.Shop.LogoFolders.Length][];
                    for (int size = 0; size < logos.Length; size++)
                    {
                        logos[size] = source.ReadMounted(this.Shop.LogoFile(size, logo));
                    }
                    if (Array.Exists(logos, delegate(byte[] one) { return one == null; }))
                    {
                        continue;
                    }
                    maker = new Maker();
                    maker.Name = name;
                    maker.Reference = reference;
                    maker.Logo = logo;
                    maker.OwnLogos = logos;
                    this.Makers.Add(maker);
                    this.SortMakers();
                }
                if (maker != null)
                {
                    maker.Id = Convert.ToInt64(row[0], CultureInfo.InvariantCulture);
                }
            }
        }

        // The English text of a maker's string in the pack's own table.
        private static string PackString(DlcSource source, string reference)
        {
            foreach (KeyValuePair<string, byte[]> table in source.StringFiles("EN"))
            {
                if (table.Key.Equals(MakerTable, StringComparison.OrdinalIgnoreCase))
                {
                    StrFile.Entry entry = Find(new StrFile(table.Value), Key(reference));
                    return (entry == null) ? "" : entry.Text;
                }
            }
            return "";
        }

        private static int Key(string reference)
        {
            return (int) (uint.Parse(reference.Substring(2), CultureInfo.InvariantCulture) & 0xFFFF);
        }

        private static StrFile.Entry Find(StrFile file, int key)
        {
            return file.Entries.Find(delegate(StrFile.Entry entry) { return entry.Key == key; });
        }

        #endregion

        #region Rims of the pack

        // A copy of a stock rim under a name of its own, in the form of the pack's game, ready for the pack. rims: those of the pack.
        public Rim FromStock(Stock stock, List<Rim> rims)
        {
            RimSource source = stock.Source;
            Rim rim = new Rim();
            rim.Media = this.FreeMedia(stock.Media + Suffix, rims);
            rim.Name = stock.Model;
            rim.Source = stock.Media;
            rim.From = source.Game;
            for (int side = 0; side < 2; side++)
            {
                RimConvert.Wheel wheel = source.Open(stock, (side == 0) ? null : RightSide);
                if (wheel == null && side == 0)
                {
                    throw new FileNotFoundException("Media\\wheels\\" + stock.Media + ".zip is not in the game folder, nor in an installed package.");
                }
                if (wheel != null)
                {
                    wheel = RimConvert.Convert(wheel, source.Game, this.Game, this.own.AnyZip(), this.own.NativeRim);
                    foreach (KeyValuePair<string, byte[]> file in wheel.Files)
                    {
                        AddRenamed(rim, (side == 0) ? rim.Files : rim.RightFiles, file.Key, file.Value, stock.Media);
                    }
                }
            }
            using (SqliteDatabase db = SqliteDatabase.FromBytes(stock.Database))
            {
                rim.Row = ReadRow(db, "List_Wheels", "ID", stock.WheelId);
                if (source.Game == ForzaGame.Motorsport2 && this.Game != ForzaGame.Motorsport2 && DbIds.HasTable(db, NormTable))
                {
                    object norm = db.Scalar("SELECT NormOffset FROM " + NormTable + " WHERE Id = ?", stock.WheelId);
                    rim.NormOffset = (norm == null || norm == DBNull.Value) ? (double?) null : Convert.ToDouble(norm, CultureInfo.InvariantCulture);
                }
            }
            rim.Maker = this.MakerOf(stock);
            this.Refresh(rim);
            return rim;
        }

        // A rim that waits for a model of the user's: a disc with a picture that says so, its LOD written on it.
        public Rim NewEmpty(string name, Maker maker, List<Rim> rims)
        {
            const string Frame = "BBS_RK";
            Rim rim = new Rim();
            string plain = Regex.Replace(name.Normalize(NormalizationForm.FormD), "[^A-Za-z0-9 _-]", "");
            plain = Regex.Replace(plain.Trim(), "[ _-]+", "_");
            rim.Media = this.FreeMedia("Own_" + ((plain.Length == 0) ? "Rim" : plain.Substring(0, Math.Min(24, plain.Length))) + Suffix, rims);
            rim.Name = name;
            rim.Source = "";
            rim.From = ForzaGame.Unknown;
            rim.Placeholder = true;
            rim.Maker = maker;
            rim.Files[rim.Model] = RimModel.Empty(this.own.NativeRim(), this.Game);
            using (System.Drawing.Bitmap picture = RimPictures.Placeholder())
            {
                this.SetPicture(rim, RimPictures.Wheel(this.Shop, picture, false));
            }
            using (SqliteDatabase db = SqliteDatabase.FromBytes(this.gameDb))
            {
                List<object[]> found = db.Query("SELECT ID FROM List_Wheels WHERE MediaName = ? COLLATE NOCASE", Frame).Rows;
                if (found.Count == 0)
                {
                    throw new InvalidDataException("The game's database has no rim " + Frame + ".");
                }
                rim.Row = ReadRow(db, "List_Wheels", "ID", Convert.ToInt64(found[0][0], CultureInfo.InvariantCulture));
            }
            this.SetTurning(rim);
            this.Refresh(rim);
            return rim;
        }

        // The rim with its tyre as an OBJ, at its best LOD: to work on, or as a guide to the size.
        internal void ExportModel(Rim rim, string path)
        {
            byte[] data = rim.Files[rim.Model];
            if (this.Game != ForzaGame.Motorsport2)
            {
                CarbinModel model = new CarbinModel(data, true);
                // LOD 1 has the tyre
                ObjMesh.ExportLod(model.Sections[0], 1, path, rim.Name, rim.Media + ".mtl");
                return;
            }
            string folder = PartObjImport.TempFolder();
            try
            {
                CarModelFolder.ExportLegacy(data, "model.carbin", folder, "part");
                File.Copy(Path.Combine(Path.Combine(folder, "lod1"), new Fm2CarbinModel(data).Parts[0].Name + ".obj"), path, true);
            }
            finally
            {
                PartObjImport.DropFolder(folder);
            }
        }

        // The user's model in a rim of the pack. picture: null = the rim keeps its own; painted: it takes the rim paint of the game.
        internal void SetModel(Rim rim, RimModel model, ICollection<uint> lods, System.Drawing.Bitmap picture, bool painted)
        {
            Dictionary<string, byte[]> files = new Dictionary<string, byte[]>(rim.Files, StringComparer.OrdinalIgnoreCase);
            Dictionary<string, byte[]> right = rim.RightFiles;
            try
            {
                rim.Files[rim.Model] = model.Into(rim.Files[rim.Model], this.Game, lods, (picture == null) ? (Microsoft.Xna.Framework.Vector2?) null : RimPictures.Spot(picture));
                rim.RightFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);      // the old rim's
                if (picture != null)
                {
                    this.SetPicture(rim, RimPictures.Wheel(this.Shop, picture, painted));
                }
                this.SetTurning(rim);
                this.Refresh(rim);
            }
            catch (Exception)
            {
                rim.Files = files;      // as it was
                rim.RightFiles = right;
                throw;
            }
            rim.Placeholder = false;
            rim.From = ForzaGame.Unknown;
            rim.Source = "";
        }

        private void SetPicture(Rim rim, byte[] texture)
        {
            rim.Files["wheel.xds"] = texture;
            if (this.Game != ForzaGame.Motorsport2)
            {
                rim.Files["wheel_lod0.xds"] = texture;
            }
        }

        // What the game shows while the wheel turns, and on LODs 4 and 5: the rim photographed from the front.
        private void SetTurning(Rim rim)
        {
            RimShop shop = this.Shop.Front(RimPictures.FrontSize);
            byte[] front = null;
            RimView view = this.Wheels.Open(rim.Media, rim.Files);
            try
            {
                if (!this.noGpu)
                {
                    try
                    {
                        using (RimIconGpu gpu = new RimIconGpu(shop))
                        {
                            front = gpu.Pixels(this.Wheels, view);
                        }
                    }
                    catch (Exception e)
                    {
                        ErrorLog.Write("turning rim", rim.Media, e);
                    }
                }
                front = front ?? RimIcon.Render(shop, view.Model, delegate(string texture)
                {
                    byte[] data;
                    return rim.Files.TryGetValue(texture, out data) ? data : null;
                });
            }
            finally
            {
                this.Wheels.Forget(view);
            }
            foreach (KeyValuePair<string, byte[]> file in RimPictures.Turning(this.Shop, front))
            {
                rim.Files[file.Key] = file.Value;
                if (this.Game == ForzaGame.Motorsport3)
                {
                    rim.Files[file.Key.Replace(".xds", "_lod0.xds")] = file.Value;
                }
            }
        }

        // The part maker of the rim's car make; one the game does not have is made with the name and the logo of the source game.
        private Maker MakerOf(Stock stock)
        {
            System.Drawing.Bitmap logo;
            string name = stock.Source.MakeOf(stock, out logo);
            using (logo)
            {
                Maker maker;
                if (string.IsNullOrEmpty(name) || name.StartsWith("_&", StringComparison.Ordinal))
                {
                    return this.Makers[0];
                }
                if (this.makerOfMake.TryGetValue(name, out maker))
                {
                    return maker;
                }
                // the same make under a longer or shorter name in the other game (FM2 Mercedes, the others Mercedes-Benz)
                maker = this.Makers.Find(delegate(Maker m) { return string.Equals(m.Name, name, StringComparison.CurrentCultureIgnoreCase); });
                foreach (KeyValuePair<string, Maker> make in this.makerOfMake)
                {
                    maker = maker ?? ((Begins(make.Key, name) || Begins(name, make.Key)) ? make.Value : null);
                }
                if (maker == null)
                {
                    using (System.Drawing.Bitmap cut = (logo == null) ? null : PictureCut.Prepare(logo, true))
                    {
                        maker = this.AddMaker(name, MakerLogo.Build(this.Shop, cut, name, cut == null || !PictureCut.IsLight(cut)));
                    }
                }
                return maker;
            }
        }

        private static bool Begins(string whole, string start)
        {
            return whole.Length > start.Length && whole.StartsWith(start, StringComparison.CurrentCultureIgnoreCase) && !char.IsLetterOrDigit(whole[start.Length]);
        }

        // Two packs with the same rim need a folder each: one pack's model would hide the other's (same path, same priority).
        private string FreeMedia(string wanted, List<Rim> rims)
        {
            if (this.packMedia == null)
            {
                this.packMedia = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string file in DbIds.PackDatabases(this.Content))
                {
                    using (SqliteDatabase db = SqliteDatabase.FromBytes(File.ReadAllBytes(file)))
                    {
                        if (DbIds.HasTable(db, "List_Wheels"))
                        {
                            foreach (object[] row in db.Query("SELECT MediaName FROM List_Wheels").Rows)
                            {
                                this.packMedia.Add(row[0] as string ?? "");
                            }
                        }
                    }
                }
            }
            string media = wanted;
            for (int n = 2; this.packMedia.Contains(media) || rims.Exists(delegate(Rim rim) { return rim.Media.Equals(media, StringComparison.OrdinalIgnoreCase); }); n++)
            {
                media = wanted + n.ToString(CultureInfo.InvariantCulture);
            }
            return media;
        }

        // The rim's new name in its file names and text files (as Duplicate Car does for a copy's own wheel).
        private static void AddRenamed(Rim rim, Dictionary<string, byte[]> files, string name, byte[] data, string from)
        {
            Regex old = new Regex(Regex.Escape(from), RegexOptions.IgnoreCase);
            string lower = rim.Media.ToLowerInvariant();
            string extension = Path.GetExtension(name).ToLowerInvariant();
            if (extension == ".html")
            {
                return;     // the build report: the game does not read it
            }
            if (extension == ".xml" || extension == ".txt")
            {
                Encoding bytes = Encoding.GetEncoding(28591);
                data = bytes.GetBytes(old.Replace(bytes.GetString(data), lower));
            }
            files[old.Replace(name, lower).ToLowerInvariant()] = data;
        }

        // The scale status and the shop icon, from the model as it is now.
        private void Refresh(Rim rim)
        {
            rim.Scale = RimConvert.Check(rim.Files[rim.Model], this.Game);
            if (!rim.OwnIcon)
            {
                DrawIcon(rim);
            }
        }

        // The icon from the model (again).
        public void DrawIcon(Rim rim)
        {
            rim.OwnIcon = false;
            for (int attempt = 0; attempt < 2 && !this.noGpu; attempt++)
            {
                RimView view = null;
                try
                {
                    this.iconGpu = this.iconGpu ?? new RimIconGpu(this.Shop);
                    view = this.Wheels.Open(rim.Media, rim.Files);
                    rim.Icon = this.Shop.MakeIcon(this.iconGpu.Pixels(this.Wheels, view));
                    return;
                }
                catch (Exception e)
                {
                    ErrorLog.Write("rim icon", rim.Media, e);
                    this.DropIconGpu();
                    this.noGpu = attempt > 0;      // once more with a new device, then on the processor
                }
                finally
                {
                    if (view != null)
                    {
                        this.Wheels.Forget(view);
                    }
                }
            }
            rim.Icon = this.Shop.MakeIcon(RimIcon.Render(this.Shop, this.Wheels.Open(rim.Media, rim.Files).Model, delegate(string texture)
            {
                byte[] data;
                return rim.Files.TryGetValue(texture, out data) ? data : null;
            }));
        }

        private RimIconGpu iconGpu;
        private bool noGpu;

        // The game's wheels for the preview and the icons.
        internal RimFiles Wheels
        {
            get { return this.own.Wheels; }
        }

        private void DropIconGpu()
        {
            if (this.iconGpu != null)
            {
                RimIconGpu old = this.iconGpu;
                this.iconGpu = null;
                try
                {
                    old.Dispose();
                }
                catch (Exception)
                {
                    // a device that is already gone
                }
            }
        }

        public void Dispose()
        {
            this.DropIconGpu();
            foreach (RimSource source in this.sources.Values)
            {
                if (source != null)
                {
                    source.Dispose();
                }
            }
        }

        // USER RULE 2026-12-16: a rim that becomes aftermarket is always scalable (all 114 of FM4 are, of the stock ones about half),
        // so a rim pack converts it without asking. Elsewhere Make Rim Scalable stays a button (USER RULE 2026-11-17).
        private void EnsureScalable(Rim rim)
        {
            foreach (KeyValuePair<string, Dictionary<string, byte[]>> side in new KeyValuePair<string, Dictionary<string, byte[]>>[]
                { new KeyValuePair<string, Dictionary<string, byte[]>>(rim.Model, rim.Files), new KeyValuePair<string, Dictionary<string, byte[]>>(rim.RightModel, rim.RightFiles) })
            {
                byte[] model;
                if (!side.Value.TryGetValue(side.Key, out model))
                {
                    continue;
                }
                model = RimConvert.Scaled(model, this.Game) ?? model;
                WheelScale.Status status = RimConvert.Check(model, this.Game);
                if (!status.Scalable)
                {
                    throw new InvalidOperationException(rim.Name + ": " + status.Reason);
                }
                side.Value[side.Key] = model;
                rim.Scale = (side.Value == rim.Files) ? status : rim.Scale;
            }
        }

        private static Dictionary<string, object> ReadRow(SqliteDatabase db, string table, string key, long id)
        {
            Dictionary<string, object> values = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            List<object[]> columns = db.Query("PRAGMA table_info(" + SqliteDatabase.Quote(table) + ")").Rows;
            List<object[]> rows = db.Query("SELECT * FROM " + SqliteDatabase.Quote(table) + " WHERE " + SqliteDatabase.Quote(key) + " = ?", id).Rows;
            if (rows.Count == 0)
            {
                throw new InvalidOperationException(table + " has no row " + id.ToString(CultureInfo.InvariantCulture) + ".");
            }
            for (int i = 0; i < columns.Count; i++)
            {
                values[(string) columns[i][1]] = rows[0][i];
            }
            return values;
        }

        #endregion

        #region Installed packs

        // FM2, FM3, FM4, FH1, FH2 (GameInfo.Tag says FH for the first Horizon).
        public static string Tag(ForzaGame game)
        {
            return (game == ForzaGame.Horizon1) ? "FH1" : GameInfo.Tag(game);
        }

        // The game of such a tag; Unknown for another.
        public static ForzaGame GameOfTag(string tag)
        {
            foreach (ForzaGame game in new ForzaGame[] { ForzaGame.Motorsport2, ForzaGame.Motorsport3, ForzaGame.Motorsport4, ForzaGame.Horizon1, ForzaGame.Horizon2 })
            {
                if (Tag(game) == tag)
                {
                    return game;
                }
            }
            return ForzaGame.Unknown;
        }

        // The rim packs of the content folder: name -> file.
        public static SortedDictionary<string, string> Installed(string content)
        {
            SortedDictionary<string, string> packs = new SortedDictionary<string, string>(StringComparer.CurrentCultureIgnoreCase);
            foreach (KeyValuePair<string, Dictionary<string, string>> pack in ModPack.List(content))
            {
                if (pack.Value.ContainsKey(RimsKey))
                {
                    packs[pack.Value["car"]] = pack.Key;
                }
            }
            return packs;
        }

        // The rims of an installed pack, with the files they have there (a model imported into the pack is kept).
        public List<Rim> Load(string file)
        {
            DlcSource source = DlcSource.OpenPackage(file, true);
            byte[] merge = source.Merge();      // Problem is about cars: a rim pack has none
            if (merge == null)
            {
                throw new InvalidDataException(source.Problem ?? "The package has no database.");
            }
            List<Rim> rims = new List<Rim>();
            string icons, from;
            Dictionary<string, string> marker = ModPack.Marker(file);
            marker.TryGetValue(IconsKey, out icons);
            marker.TryGetValue(SourcesKey, out from);
            string empty;
            marker.TryGetValue(EmptyKey, out empty);
            List<string> placeholders = new List<string>((empty ?? "").Split(','));
            List<string> ownIcons = new List<string>((icons ?? "").Split(','));
            Dictionary<string, ForzaGame> fromGame = new Dictionary<string, ForzaGame>(StringComparer.OrdinalIgnoreCase);
            foreach (string one in (from ?? "").Split(','))
            {
                string[] pair = one.Split(':');
                if (pair.Length == 2)
                {
                    fromGame[pair[0]] = GameOfTag(pair[1]);
                }
            }
            using (SqliteDatabase db = SqliteDatabase.FromBytes(merge))
            {
                this.ReadPackMakers(source, db);
                foreach (object[] row in db.Query("SELECT ID FROM List_Wheels ORDER BY ID").Rows)
                {
                    Rim rim = new Rim();
                    rim.Id = Convert.ToInt64(row[0], CultureInfo.InvariantCulture);
                    rim.Row = ReadRow(db, "List_Wheels", "ID", rim.Id);
                    rim.Media = (string) rim.Row["MediaName"];
                    rim.Name = rim.Row["DisplayName"] as string ?? "";
                    rim.Price = Convert.ToInt64(rim.Row["Price"], CultureInfo.InvariantCulture);
                    long makerId = Convert.ToInt64(rim.Row["PartManufacturerID"], CultureInfo.InvariantCulture);
                    rim.Maker = this.Makers.Find(delegate(Maker m) { return m.Id == makerId; });
                    if (rim.Maker == null)
                    {
                        throw new InvalidDataException("The maker " + makerId.ToString(CultureInfo.InvariantCulture) + " of " + rim.Name + " is not in the game.");
                    }
                    ForzaGame origin;
                    rim.From = fromGame.TryGetValue(rim.Media, out origin) ? origin : this.Game;
                    rim.Placeholder = placeholders.Contains(rim.Media.ToLowerInvariant());
                    if (DbIds.HasTable(db, NormTable))
                    {
                        object norm = db.Scalar("SELECT NormOffset FROM " + NormTable + " WHERE Id = ?", rim.Id);
                        rim.NormOffset = (norm == null || norm == DBNull.Value) ? (double?) null : Convert.ToDouble(norm, CultureInfo.InvariantCulture);
                    }
                    rim.Source = Regex.Replace(rim.Media, Suffix + "[0-9]*$", "", RegexOptions.IgnoreCase);
                    RimSource.ReadFolder(source, "media/wheels/" + rim.Media + "/", rim.Files);
                    RimSource.ReadFolder(source, "media/wheels/" + rim.Media + RightSide + "/", rim.RightFiles);
                    if (!rim.Files.ContainsKey(rim.Model))
                    {
                        throw new InvalidDataException(rim.Name + " has no model in the package.");
                    }
                    byte[] icon = ownIcons.Contains(rim.Media.ToLowerInvariant()) ? source.ReadMounted(this.Shop.IconFolder + rim.Media.ToLowerInvariant() + ".xds") : null;
                    if (icon != null)
                    {
                        rim.Icon = icon;
                        rim.OwnIcon = true;
                    }
                    Refresh(rim);
                    rims.Add(rim);
                }
            }
            return rims;
        }

        #endregion

        #region Build

        // What keeps the pack from being built, or null.
        public static string Problem(string name, List<Rim> rims)
        {
            if (string.IsNullOrEmpty(name) || name.Trim().Length == 0)
            {
                return "Give the pack a name.";
            }
            if (rims.Count == 0)
            {
                return "The pack has no rim. Press Add From Cars...";
            }
            Dictionary<string, bool> media = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (Rim rim in rims)
            {
                if (string.IsNullOrEmpty(rim.Name) || rim.Name.Trim().Length == 0)
                {
                    return "The rim from " + rim.Source + " has no name.";
                }
                if (rim.Name.TrimStart().StartsWith("_&", StringComparison.Ordinal))
                {
                    return "A rim's name cannot start with _& (the game reads it as a text number).";
                }
                if (rim.Price <= 0)
                {
                    return rim.Name + ": the price must be above 0, the shop leaves out rims without a price.";
                }
                if (media.ContainsKey(rim.Media))
                {
                    return rim.Name + " is in the pack twice (" + rim.Media + ").";
                }
                media[rim.Media] = true;
            }
            return null;
        }

        // Writes the pack into Xenia's content folder; the pack of the same name is replaced. Returns the file.
        public string Build(string name, List<Rim> rims, StringBuilder report)
        {
            if (this.Content == null)
            {
                throw new InvalidOperationException("The Xenia content folder is not set (Tools > Settings > Folders).");
            }
            string problem = Problem(name, rims);
            if (problem != null)
            {
                throw new InvalidOperationException(problem);
            }
            name = name.Trim();
            Directory.CreateDirectory(this.Content);        // Xenia makes it with the game's first DLC
            string old;
            Installed(this.Content).TryGetValue(name, out old);
            int offer = 0;
            List<string> others = new List<string>(DbIds.PackDatabases(this.Content));
            if (old != null)
            {
                // The pack being replaced is not another pack: its copy of the merge is named <hash>_<file>_merge.slt (DbIds).
                int.TryParse(ModPack.Marker(old)["offer"], NumberStyles.None, CultureInfo.InvariantCulture, out offer);
                string own = "_" + Path.GetFileName(old) + "_merge.slt";
                others.RemoveAll(delegate(string file) { return file.EndsWith(own, StringComparison.OrdinalIgnoreCase); });
            }
            if (offer <= 0)
            {
                offer = this.Shop.FreeOffer(this.Content, this.Root);
            }
            string offerText = offer.ToString(CultureInfo.InvariantCulture);

            Dictionary<string, byte[]> files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            Strings strings = this.MakerStrings(rims, (old == null) ? null : Path.GetFileName(old), report);
            byte[] merge = this.Merge(rims, others, offer, files, report);
            DbIntegrity.Result check = DbIntegrity.CheckMerge(this.gameDb, others, WithoutSharedMakers(merge, others), this.Game);
            if (!check.Ok)
            {
                throw new InvalidOperationException("The database check failed, nothing was written:\r\n" + string.Join("\r\n", check.Errors.ToArray()));
            }
            files[this.Shop.MergeName(offer)] = merge;
            foreach (Rim rim in rims)
            {
                EnsureScalable(rim);     // a model imported into the pack since
                string folder = "media/wheels/" + rim.Media.ToLowerInvariant() + "/";
                foreach (KeyValuePair<string, byte[]> file in rim.Files)
                {
                    files[folder + file.Key.ToLowerInvariant()] = file.Value;
                }
                foreach (KeyValuePair<string, byte[]> file in rim.RightFiles)
                {
                    files["media/wheels/" + rim.Media.ToLowerInvariant() + RightSide + "/" + file.Key.ToLowerInvariant()] = file.Value;
                }
                files[this.Shop.IconFolder + rim.Media.ToLowerInvariant() + ".xds"] = rim.Icon;
            }

            string work = Path.Combine(Path.Combine(Path.GetTempPath(), "ForzaStudio"), "RimPack_" + DateTime.Now.Ticks.ToString(CultureInfo.InvariantCulture));
            try
            {
                string package = Path.Combine(work, "package");
                string mediaFolder = Path.Combine(package, "Media");
                string stage = Path.Combine(work, "files"), zips = Path.Combine(mediaFolder, "DLCZips");
                foreach (KeyValuePair<string, byte[]> file in files)
                {
                    string path = Path.Combine(stage, file.Key.Replace('/', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    File.WriteAllBytes(path, file.Value);
                }
                Directory.CreateDirectory(zips);
                DlcPackage.WriteStoredZip(stage, Path.Combine(zips, this.Shop.LayerName(offer)), null, this.Shop.Deflate);
                if (strings != null)
                {
                    strings.Write(Path.Combine(mediaFolder, "DLCZips"), report);
                }
                if (this.Shop.LicenseMasks == 0)
                {
                    File.WriteAllBytes(Path.Combine(mediaFolder, offerText + ".puboffer"), new byte[] { 0x20, 0x0D, 0x0A });
                }
                for (int i = 1; i <= this.Shop.LicenseMasks; i++)
                {
                    // as the mod packs: a mask that buys nothing
                    Directory.CreateDirectory(Path.Combine(mediaFolder, "LicenseMasks"));
                    File.WriteAllText(Path.Combine(Path.Combine(mediaFolder, "LicenseMasks"), i.ToString("00000000", CultureInfo.InvariantCulture) + ".sql"), "UPDATE Data_Car SET IsPurchased=1 WHERE 0;", Encoding.ASCII);
                }
                string count = rims.Count.ToString(CultureInfo.InvariantCulture);
                StringBuilder marker = new StringBuilder();
                marker.Append("game=" + Tag(this.Game) + "\r\n");
                marker.Append("car=" + name + "\r\n");
                marker.Append(RimsKey + "=" + count + "\r\n");
                marker.Append("offer=" + offerText + "\r\n");
                marker.Append("source=" + count + " rims added to the shop\r\n");
                marker.Append(IconsKey + "=" + string.Join(",", rims.FindAll(delegate(Rim rim) { return rim.OwnIcon; }).ConvertAll<string>(delegate(Rim rim) { return rim.Media.ToLowerInvariant(); }).ToArray()) + "\r\n");
                marker.Append(EmptyKey + "=" + string.Join(",", rims.FindAll(delegate(Rim rim) { return rim.Placeholder; }).ConvertAll<string>(delegate(Rim rim) { return rim.Media.ToLowerInvariant(); }).ToArray()) + "\r\n");
                marker.Append(SourcesKey + "=" + string.Join(",", rims.FindAll(delegate(Rim rim) { return rim.From != this.Game; }).ConvertAll<string>(delegate(Rim rim) { return rim.Media.ToLowerInvariant() + ":" + ((rim.From == ForzaGame.Unknown) ? OwnTag : Tag(rim.From)); }).ToArray()) + "\r\n");
                marker.Append("standalone=1\r\n");
                marker.Append("written=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "\r\n");
                marker.Append("Made by ForzaStudio EVO: rims for the upgrade shop. Put other rims on your cars before you delete the package.\r\n");
                File.WriteAllText(Path.Combine(package, ModPack.MarkerName), marker.ToString());
                string temp = Path.Combine(work, "package.stfs");
                string id = StfsPackage.Write(package, temp, InstalledDlc.TitleId(this.Game), 2, name, "ForzaStudio EVO rim pack: " + count + " rims",
                    DlcPackage.GameTitle(this.Game), null);
                string target = Path.Combine(this.Content, id);
                if (File.Exists(target))
                {
                    File.Delete(target);
                }
                File.Move(temp, target);
                // The old pack goes only once the new one is in place.
                if (old != null && !string.Equals(Path.GetFullPath(old), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
                {
                    File.Delete(old);
                }
                this.packMedia = null;
                report.AppendLine(string.Format(CultureInfo.InvariantCulture, "package: {0} (offer {1}, {2} files)", target, offer, files.Count));
                return target;
            }
            finally
            {
                if (Directory.Exists(work))
                {
                    Directory.Delete(work, true);
                }
            }
        }

        // The makers' string table of every language, the game's with every installed pack's strings and the new ones (a pack's
        // table replaces the whole table).
        private sealed class Strings
        {
            public int Priority;
            public ForzaZip Model;
            public SortedDictionary<string, StrFile> Tables = new SortedDictionary<string, StrFile>(StringComparer.Ordinal);      // by language

            public void Write(string folder, StringBuilder report)
            {
                string name = "StringTables_pri_" + this.Priority.ToString(CultureInfo.InvariantCulture) + ".zip";
                ForzaZip.KeepGameMethod(this.Model);
                ForzaZip archive = ForzaZip.CreateLike(this.Model);
                foreach (KeyValuePair<string, StrFile> table in this.Tables)
                {
                    archive.Add(table.Key + "/" + MakerTable + ".str", table.Value.ToBytes());
                }
                archive.Save(Path.Combine(folder, name));
                DlcPackage.WriteXml(Path.Combine(folder, "zipmount.xml"), "zipmount", new string[] { "   <zip Name=\"" + name + "\" Mount=\"game:\\Media\\StringTables\\\"  /> " });
                DlcPackage.WriteXml(Path.Combine(folder, "stringtables.xml"), "stringtables", new string[] { "   <table Name=\"" + MakerTable + "\" /> " });
                report.AppendLine(name + ": " + MakerTable + " in " + this.Tables.Count.ToString(CultureInfo.InvariantCulture) + " languages");
            }
        }

        // Gives every maker made by the user its string (Maker.Reference). Null when the pack has none. old: the file being replaced.
        private Strings MakerStrings(List<Rim> rims, string old, StringBuilder report)
        {
            List<Maker> own = new List<Maker>();
            foreach (Rim rim in rims)
            {
                if (rim.Maker.OwnLogos != null && !own.Contains(rim.Maker))
                {
                    own.Add(rim.Maker);
                }
            }
            if (!this.Shop.MakerStrings)
            {
                own.ForEach(delegate(Maker maker) { maker.Reference = maker.Name; });
                own.Clear();
            }
            if (own.Count == 0)
            {
                return null;
            }
            string temp = Path.Combine(Path.Combine(Path.GetTempPath(), "ForzaStudio"), "RimStrings_" + DateTime.Now.Ticks.ToString(CultureInfo.InvariantCulture));
            try
            {
                List<DlcPackage.StringLayer> layers = DlcPackage.StringLayer.Installed(this.Content, temp, new StringBuilder(), this.Game);
                if (old != null)
                {
                    layers.RemoveAll(delegate(DlcPackage.StringLayer layer) { return layer.Label.IndexOf(old, StringComparison.OrdinalIgnoreCase) >= 0; });
                }
                Strings strings = new Strings();
                strings.Priority = this.Shop.FirstStringPriority;
                foreach (DlcPackage.StringLayer layer in layers)
                {
                    strings.Priority = Math.Max(strings.Priority, layer.Priority);
                }
                // The names pack is not a layer (it is made again from the others), but the game reads the highest priority: at the same
                // number its table, without the new maker, may win (FM3, 2026-12-29: both at 999, the maker was missing in the shop).
                strings.Priority = Math.Max(strings.Priority, DlcPackage.InstalledNamesPriority(this.Content, this.Game));
                strings.Priority++;
                foreach (string zip in Directory.GetFiles(Path.Combine(Path.Combine(this.Root, "Media"), "StringTables"), "*.zip"))
                {
                    ForzaZip game = new ForzaZip(zip);
                    ForzaZip.Entry entry = game.Find(MakerTable + ".str");
                    if (entry != null)
                    {
                        string language = Path.GetFileNameWithoutExtension(zip);
                        StrFile table = new StrFile(game.Read(entry));
                        DlcPackage.StringLayer.Merge(table, layers, language, MakerTable + ".str");
                        strings.Tables[language] = table;
                        strings.Model = strings.Model ?? game;
                    }
                }
                if (strings.Tables.Count == 0)
                {
                    throw new InvalidOperationException("The game folder has no " + MakerTable + ".str in Media\\StringTables.");
                }
                List<StrFile> tables = new List<StrFile>(strings.Tables.Values);
                uint high = this.MakerTableId();
                foreach (Maker maker in own)
                {
                    int key = (maker.Reference != null && maker.Reference.StartsWith("_&", StringComparison.Ordinal)) ? Key(maker.Reference) : 0;
                    StrFile.Entry present = (key == 0) ? null : Find(tables[0], key);
                    if (key == 0 || (present != null && present.Name != OwnName(maker)))
                    {
                        key = DlcPackage.FreeKey(tables, 0xFFFD);
                        maker.Reference = "_&" + ((high << 16) | (uint) key).ToString(CultureInfo.InvariantCulture);
                    }
                    foreach (StrFile table in tables)
                    {
                        table.Set(key, maker.Name, OwnName(maker));
                    }
                    report.AppendLine(string.Format(CultureInfo.InvariantCulture, "maker string: {0} = {1} (key {2:X4})", maker.Name, maker.Reference, key));
                }
                return strings;
            }
            finally
            {
                if (Directory.Exists(temp))
                {
                    Directory.Delete(temp, true);
                }
            }
        }

        // The string's own name: by the maker's logo file, which stays when the maker is renamed.
        private static string OwnName(Maker maker)
        {
            return "IDS_PartManufacturer_" + maker.Logo;
        }

        // The number of the table in "_&<id>": the high half of the game's own references.
        private uint MakerTableId()
        {
            using (SqliteDatabase db = SqliteDatabase.FromBytes(this.gameDb))
            {
                string reference = db.Scalar("SELECT PartManufacturer FROM List_PartManufacturer WHERE PartManufacturer LIKE '\\_&%' ESCAPE '\\' LIMIT 1") as string;
                return uint.Parse(reference.Substring(2), CultureInfo.InvariantCulture) >> 16;
            }
        }

        // The rows of the pack; the ids are given here. The logos of new makers go into 'files'.
        private byte[] Merge(List<Rim> rims, List<string> others, int offer, Dictionary<string, byte[]> files, StringBuilder report)
        {
            string packContent = DbIds.PackContent;
            DbIds.PackContent = this.Content;       // the ids the packs of this game use
            try
            {
                return this.Rows(rims, others, offer, files, report);
            }
            finally
            {
                DbIds.PackContent = packContent;
            }
        }

        // The ids in the other copy of the game: <folder> and its test copy <folder>_DEV share Xenia's content folder, so a pack made
        // with one runs with the other too. FM2 has no keys and only adds rows: a car port's rim or maker with the same id doubled the
        // pack's in the shop (2026-12-29: 6 of 12 rims and the maker itself).
        private void TwinIds(HashSet<long> makers, HashSet<long> rims)
        {
            string root = this.Root.TrimEnd('\\', '/');
            string twin = root.EndsWith("_DEV", StringComparison.OrdinalIgnoreCase) ? root.Substring(0, root.Length - 4) : root + "_DEV";
            string file = Path.Combine(twin, @"Media\DB\gamedb.slt");
            if (!File.Exists(file) || GameInfo.Detect(twin) != this.Game)
            {
                return;
            }
            using (SqliteDatabase db = SqliteDatabase.FromBytes(File.ReadAllBytes(file)))
            {
                AddIds(db, "List_PartManufacturer", "Id", makers);
                AddIds(db, "List_Wheels", "ID", rims);
            }
        }

        private static void AddIds(SqliteDatabase db, string table, string column, HashSet<long> ids)
        {
            foreach (object[] row in db.Query("SELECT " + column + " FROM " + table + " WHERE " + column + " IS NOT NULL").Rows)
            {
                ids.Add(Convert.ToInt64(row[0], CultureInfo.InvariantCulture));
            }
        }

        private static long Above(HashSet<long> ids)
        {
            long top = 0;
            foreach (long id in ids)
            {
                top = Math.Max(top, id);
            }
            return top + 1;
        }

        private byte[] Rows(List<Rim> rims, List<string> others, int offer, Dictionary<string, byte[]> files, StringBuilder report)
        {
            using (SqliteDatabase game = SqliteDatabase.FromBytes(this.gameDb))
            using (SqliteDatabase merge = SqliteDatabase.FromBytes(new byte[0]))
            {
                merge.Execute("PRAGMA page_size = 1024");
                if (this.Game == ForzaGame.Motorsport3)
                {
                    DlcPackage.AddFm3Offer(game, merge, offer, new StringBuilder());
                }
                List<Maker> makers = new List<Maker>();
                foreach (Rim rim in rims)
                {
                    if (rim.Maker.Carried && !makers.Contains(rim.Maker))
                    {
                        makers.Add(rim.Maker);
                    }
                }
                HashSet<long> takenMakers = new HashSet<long>(), takenRims = new HashSet<long>();
                this.TwinIds(takenMakers, takenRims);
                AddIds(game, "List_Wheels", "ID", takenRims);
                long nextMaker = Math.Max(DbIds.Next(game, "List_PartManufacturer", "Id", this.Game), Above(takenMakers));
                List<string> columns = null;
                List<object[]> rows = new List<object[]>();
                foreach (Maker maker in makers)
                {
                    bool inGame = maker.Id > 0 && Convert.ToInt64(game.Scalar("SELECT count(*) FROM List_PartManufacturer WHERE Id = ?", maker.Id), CultureInfo.InvariantCulture) > 0;
                    if (inGame ? maker.OwnLogos != null : takenMakers.Contains(maker.Id))
                    {
                        maker.Id = 0;       // a pack made before the other copy of the game was looked at
                        inGame = false;
                    }
                    if (!inGame)
                    {
                        if (maker.Id == 0)
                        {
                            long shared = SharedMaker(others, maker.Reference, this.Shop.LogoValue(maker.Logo));    // another pack's row of the same maker: one tile in the shop
                            maker.Id = (shared > 0 && !takenMakers.Contains(shared)) ? shared : nextMaker++;
                        }
                        columns = DlcPackage.CreateLike(game, merge, "List_PartManufacturer");
                        Dictionary<string, object> values = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                        values["Id"] = maker.Id;
                        values["PartManufacturer"] = maker.Reference;
                        values["LogoPath"] = this.Shop.LogoValue(maker.Logo);
                        rows.Add(DlcPackage.RowOf(columns, values));
                        report.AppendLine("new maker: " + maker.Name + " (List_PartManufacturer " + maker.Id.ToString(CultureInfo.InvariantCulture) + ")");
                    }
                    byte[][] logos = maker.OwnLogos ?? this.MakeLogos(maker.MakeIcon);
                    for (int size = 0; size < logos.Length; size++)
                    {
                        files[this.Shop.LogoFile(size, maker.Logo)] = logos[size];
                    }
                }
                if (rows.Count > 0)
                {
                    DlcPackage.Insert(merge, MakerTable, columns, rows);
                }

                long nextRim = Math.Max(DbIds.Next(game, "List_Wheels", "ID", this.Game), Above(takenRims));
                if (this.Game == ForzaGame.Horizon1)
                {
                    nextRim = Math.Max(nextRim, 15021);     // the title update's database has a rim 15020 the game folder's does not
                }
                foreach (Rim rim in rims)
                {
                    if (takenRims.Contains(rim.Id))
                    {
                        report.AppendLine("rim: " + rim.Name.Trim() + " gets a new number, " + rim.Id.ToString(CultureInfo.InvariantCulture) + " is a rim of the game folder");
                        rim.Id = 0;
                    }
                    nextRim = Math.Max(nextRim, rim.Id + 1);
                }
                columns = DlcPackage.CreateLike(game, merge, "List_Wheels");
                rows = new List<object[]>();
                foreach (Rim rim in rims)
                {
                    if (rim.Id == 0)
                    {
                        rim.Id = nextRim++;
                    }
                    rim.Row["ID"] = rim.Id;
                    rim.Row["MediaName"] = rim.Media;
                    rim.Row["IconPath"] = this.Shop.IconValue(rim.Media);
                    rim.Row["DisplayName"] = rim.Name.Trim();
                    rim.Row["PartManufacturerID"] = rim.Maker.Id;
                    rim.Row["Price"] = rim.Price;
                    rim.Row["IsStock"] = 0L;
                    if (this.Game != ForzaGame.Motorsport4)
                    {
                        rim.Row["Type"] = "street";     // as on every aftermarket rim
                    }
                    rows.Add(DlcPackage.RowOf(columns, rim.Row));
                    report.AppendLine(string.Format(CultureInfo.InvariantCulture, "rim: {0} {1} (List_Wheels {2}, {3}, price {4})", rim.Maker.Name, rim.Name.Trim(), rim.Id, rim.Media, rim.Price));
                }
                DlcPackage.Insert(merge, "List_Wheels", columns, rows);
                List<Rim> placed = rims.FindAll(delegate(Rim rim) { return rim.NormOffset.HasValue && this.Game != ForzaGame.Motorsport2; });
                if (placed.Count > 0)
                {
                    columns = DlcPackage.CreateLike(game, merge, NormTable);
                    DlcPackage.Insert(merge, NormTable, columns, placed.ConvertAll<object[]>(delegate(Rim rim)
                    {
                        Dictionary<string, object> values = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                        values["Id"] = rim.Id;
                        values["NormOffset"] = rim.NormOffset.Value;
                        return DlcPackage.RowOf(columns, values);
                    }));
                }
                return merge.ToBytes();
            }
        }

        // A car make's logo as a part maker's: the game's file where the sizes are the same, else drawn again.
        private byte[][] MakeLogos(string icon)
        {
            byte[][] logos = new byte[this.Shop.Logos.Length][];
            byte[] large = this.Shop.Read(this.own.MakeLogo(0, icon));
            for (int size = 0; size < logos.Length; size++)
            {
                ForzaZip.Entry entry = this.own.MakeLogo(size, icon);
                logos[size] = (entry == null) ? large : this.Shop.Read(entry);
            }
            if (this.Game == ForzaGame.Horizon1 || this.Game == ForzaGame.Horizon2)
            {
                using (System.Drawing.Bitmap whole = new XdsTexture(large).GetLevelBitmap(0))
                using (System.Drawing.Bitmap cut = PictureCut.Prepare(whole, true))
                {
                    logos = MakerLogo.Build(this.Shop, cut, null, !PictureCut.IsLight(cut));
                }
            }
            return logos;
        }

        // For the check only: a maker another pack ships with the same row is not a clash (the official packs repeat shared rows
        // too). The pack itself keeps the row, so it works without the other one.
        private static byte[] WithoutSharedMakers(byte[] merge, List<string> others)
        {
            using (SqliteDatabase db = SqliteDatabase.FromBytes(merge))
            {
                if (!DbIds.HasTable(db, "List_PartManufacturer"))
                {
                    return merge;
                }
                foreach (object[] row in db.Query("SELECT Id, PartManufacturer, LogoPath FROM List_PartManufacturer").Rows)
                {
                    if (SharedMaker(others, row[1] as string, row[2] as string) == Convert.ToInt64(row[0], CultureInfo.InvariantCulture))
                    {
                        db.Execute("DELETE FROM List_PartManufacturer WHERE Id = ?", row[0]);
                    }
                }
                return db.ToBytes();
            }
        }

        // The id of the same maker in another pack, 0 when none has it.
        private static long SharedMaker(List<string> others, string reference, string logo)
        {
            foreach (string file in others)
            {
                using (SqliteDatabase db = SqliteDatabase.FromBytes(File.ReadAllBytes(file)))
                {
                    object id = DbIds.HasTable(db, "List_PartManufacturer")
                        ? db.Scalar("SELECT Id FROM List_PartManufacturer WHERE PartManufacturer = ? AND LogoPath = ?", reference, logo) : null;
                    if (id != null && id != DBNull.Value)
                    {
                        return Convert.ToInt64(id, CultureInfo.InvariantCulture);
                    }
                }
            }
            return 0;
        }

        #endregion
    }
}
