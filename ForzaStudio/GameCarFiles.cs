namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Drawing.Imaging;
    using System.Runtime.InteropServices;
    using System.IO;

    // Where the Game view finds a car's rows and files: what belongs to the car first (the open zip or folder, the pack it is
    // in, its merge databases), then the game, then the packages installed in Xenia. Only reads; what it takes out of an
    // installed package goes to %TEMP%\ForzaStudio\GameView.
    internal partial class GameCarFiles : IDisposable
    {
        // A folder of files: a zip or a disk folder, and the path inside it ("" or "media/wheels/x/").
        public sealed class Place
        {
            public ForzaZip Archive;
            public string Folder = "";
            public string Text;              // shown in the window
            public readonly List<Place> Over = new List<Place>();   // what replaces its files: the last one that has a file wins

            // Where a file of this place really is.
            public Place Of(string name)
            {
                for (int i = this.Over.Count - 1; i >= 0; i--)
                {
                    if (this.Over[i].Find(name) != null)
                    {
                        return this.Over[i];
                    }
                }
                return this;
            }

            public ForzaZip.Entry Find(string name)
            {
                ForzaZip.Entry entry = this.Archive.Find(this.Folder + name);
                return (entry == null || entry.IsDirectory || entry.IsDeleted) ? null : entry;
            }
        }

        public readonly string Media;
        public readonly string GameRoot;
        public readonly ForzaGame Game;
        public readonly Place Car;
        internal readonly List<string> packZips = new List<string>();        // the other zips of the pack the car's zip is in
        internal List<InstalledDlc> installed;
        internal readonly Dictionary<InstalledDlc, Place> packCars = new Dictionary<InstalledDlc, Place>();      // the car's folder of an installed package, null = none
        internal readonly Dictionary<string, Place> wheels = new Dictionary<string, Place>(StringComparer.OrdinalIgnoreCase);
        internal readonly Dictionary<string, GamePicture> bitmaps = new Dictionary<string, GamePicture>(StringComparer.OrdinalIgnoreCase);

        // FM4 is this class; what another game does differently is in its subclass.
        public static GameCarFiles Open(ForzaZip zip, string modelFolder, string media, string gameRoot)
        {
            ForzaGame game = GameInfo.Detect(gameRoot);
            switch (game)
            {
                case ForzaGame.Motorsport2:
                    return new GameCarFilesFm2(zip, modelFolder, media, gameRoot);
                case ForzaGame.Motorsport3:
                    return new GameCarFilesFm3(zip, modelFolder, media, gameRoot);
                case ForzaGame.Horizon1:
                    return new GameCarFilesFh1(zip, modelFolder, media, gameRoot);
                case ForzaGame.Horizon2:
                    return new GameCarFilesFh2(zip, modelFolder, media, gameRoot);
                default:
                    return new GameCarFiles(ForzaGame.Motorsport4, zip, modelFolder, media, gameRoot);
            }
        }

        internal GameCarFiles(ForzaGame game, ForzaZip zip, string modelFolder, string media, string gameRoot)
        {
            this.Media = media;
            this.GameRoot = gameRoot;
            this.Game = game;
            this.Car = new Place();
            this.Car.Archive = zip;
            this.Car.Folder = modelFolder;
            this.Car.Text = Path.GetFileName(zip.FilePath.TrimEnd('\\', '/'));
            // <offer>_pri_<n>.zip: the cars, the wheels and the database of a pack may be in different zips of one folder.
            string folder = zip.IsFolder ? null : Path.GetDirectoryName(zip.FilePath);
            if (!string.IsNullOrEmpty(folder) && Path.GetFileName(zip.FilePath).IndexOf("_pri_", StringComparison.OrdinalIgnoreCase) > 0 && Directory.Exists(folder))
            {
                foreach (string file in Directory.GetFiles(folder, "*_pri_*.zip"))
                {
                    if (!string.Equals(file, zip.FilePath, StringComparison.OrdinalIgnoreCase))
                    {
                        this.packZips.Add(file);
                    }
                }
            }
        }

        // A car stands in the places of its own game (user 2026-12-19).
        public string SceneryRoot
        {
            get { return this.GameRoot ?? GameInfo.ConfiguredFolder(this.Game); }
        }

        // Where the car's files are from, for the window.
        public string CarText
        {
            get
            {
                string text = this.Car.Text;
                foreach (Place place in this.Car.Over)
                {
                    text += " + " + place.Text;
                }
                return text;
            }
        }

        public virtual void Dispose()
        {
            this.ForgetTextures();
        }

        // The files may have been edited since: their pictures are read again.
        public virtual void ForgetTextures()
        {
            foreach (GamePicture bitmap in this.bitmaps.Values)
            {
                if (bitmap != null)
                {
                    bitmap.Dispose();
                }
            }
            this.bitmaps.Clear();
            this.wheels.Clear();
            this.ForgetSettings();
        }

        // ---- database ----

        // The car's rows: the car copy's own database; gamedb.slt + the merges of the car's pack; gamedb.slt + the installed
        // packages that have the car. withInstalled: those packages even when the game itself has the car (a mod pack
        // replaces its rows). Null and the reason in problem when nothing has it.
        public virtual GameCar LoadCar(bool withInstalled, Action<string> progress, out string problem)
        {
            problem = null;
            this.Car.Over.Clear();
            this.carNumbers = null;
            List<byte[]> none = new List<byte[]>();
            ForzaZip.Entry copy = this.Car.Archive.Find(ModCarDb.EntryName);
            if (copy != null && !copy.IsDeleted)
            {
                GameCar own = GameCar.Load(this.Game, this.Car.Archive.Read(copy), none, this.Media, "the car copy's own database");
                if (own != null)
                {
                    return own;
                }
            }
            string path = (this.GameRoot == null) ? null : Path.Combine(Path.Combine(Path.Combine(this.GameRoot, "Media"), "db"), "gamedb.slt");
            if (path == null || !File.Exists(path))
            {
                problem = "The game's Media\\db\\gamedb.slt was not found: open the car from the game folder, or set the game's folder in Tools > Settings.";
                return null;
            }
            byte[] game = File.ReadAllBytes(path);
            List<byte[]> merges = new List<byte[]>();
            List<string> names = new List<string>();
            this.OwnMerges(merges, names);
            string text = "gamedb.slt" + ((names.Count > 0) ? " + " + string.Join(" + ", names.ToArray()) : "");
            GameCar car = GameCar.Load(this.Game, game, merges, this.Media, text);
            if (car != null && !withInstalled)
            {
                return car;
            }
            int before = merges.Count;
            foreach (InstalledDlc dlc in this.Installed(progress))
            {
                bool ownRow;
                if (dlc.Merge != null && GameCar.MergeHasCar(dlc.Merge, this.Media, (car != null) ? car.CarId : 0, out ownRow))
                {
                    merges.Add(dlc.Merge);
                    text += " + " + dlc.Name;
                    // As in the game, the package's files take the place of the car's (a body kit is in its .carbin). Not those of the
                    // package the car itself comes from: what is open may be an edited copy of them.
                    Place place = (car != null) ? this.PackCar(dlc) : null;
                    if (place != null)
                    {
                        this.Car.Over.Add(place);
                    }
                }
            }
            if (merges.Count > before)
            {
                if (car != null)
                {
                    car.Dispose();
                }
                car = GameCar.Load(this.Game, game, merges, this.Media, text);
            }
            if (car == null)
            {
                problem = this.Media + " is in no database: not in gamedb.slt, in the pack's merge or in the packages installed in Xenia.";
            }
            return car;
        }

        // Where a package's files are laid out. One folder per running program: two of them wrote and read the same files, and the one
        // that came second showed the car without its body kits, saying nothing (2026-12-18). TempCleanup takes the old ones away.
        private static string ExtractFolder(InstalledDlc dlc)
        {
            string own = "GameView_" + System.Diagnostics.Process.GetCurrentProcess().Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return Path.Combine(Path.Combine(Path.Combine(Path.GetTempPath(), "ForzaStudio"), own), Path.GetFileName(dlc.File));
        }

        internal virtual Place PackCar(InstalledDlc dlc)
        {
            Place place = null;
            if (dlc.Source == null || this.packCars.TryGetValue(dlc, out place))
            {
                return place;
            }
            try
            {
                string folder = ExtractFolder(dlc);
                string zip = dlc.Source.ExtractMedia("cars", this.Media, folder, this.Media);
                if (zip != null)
                {
                    place = new Place();
                    place.Archive = new ForzaZip(zip);
                    place.Text = dlc.Name;
                }
            }
            catch (Exception e)
            {
                place = null;       // the rows count all the same
                ErrorLog.Write("game view", "the car files of " + dlc.Name + " could not be read", e);
            }
            this.packCars[dlc] = place;
            return place;
        }

        internal static bool IsMerge(string name)
        {
            return name.Replace('\\', '/').IndexOf("db/patch/", StringComparison.OrdinalIgnoreCase) >= 0 && name.EndsWith("_merge.slt", StringComparison.OrdinalIgnoreCase);
        }

        internal virtual void OwnMerges(List<byte[]> merges, List<string> names)
        {
            SortedDictionary<string, byte[]> found = new SortedDictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            MergesOf(this.Car.Archive, found);
            foreach (string file in this.packZips)
            {
                try
                {
                    MergesOf(GamePaths.OpenZip(file), found);
                }
                catch (Exception)
                {
                    // Not a readable zip: the others may have the database.
                }
            }
            // A DLC development folder: Media\db\patch above the car.
            string root = GamePaths.FindRoot(this.Car.Archive.FilePath);
            string patch = (root == null) ? null : Path.Combine(Path.Combine(Path.Combine(root, "Media"), "db"), "patch");
            if (patch != null && Directory.Exists(patch))
            {
                foreach (string file in Directory.GetFiles(patch, "*_merge.slt"))
                {
                    if (!found.ContainsKey(Path.GetFileName(file)))
                    {
                        found[Path.GetFileName(file)] = File.ReadAllBytes(file);
                    }
                }
            }
            foreach (KeyValuePair<string, byte[]> merge in found)
            {
                names.Add(merge.Key);
                merges.Add(merge.Value);
            }
        }

        internal static void MergesOf(ForzaZip zip, SortedDictionary<string, byte[]> found)
        {
            foreach (ForzaZip.Entry entry in zip.Entries)
            {
                string name = entry.FullPath ?? entry.Name;
                if (!entry.IsDirectory && !entry.IsDeleted && IsMerge(name))
                {
                    found[Path.GetFileName(name.Replace('/', '\\'))] = zip.Read(entry);
                }
            }
        }

        // The FM4 packages in Xenia's content folder (Settings), read once per window.
        internal virtual List<InstalledDlc> Installed(Action<string> progress)
        {
            if (this.installed == null)
            {
                string folder = InstalledDlc.ContentFolder(this.Game);
                this.installed = (folder != null) ? InstalledDlc.Scan(this.Game, folder, progress) : new List<InstalledDlc>();
            }
            return this.installed;
        }

        // ---- models: what a game without FM4's files does instead (FM2) ----

        // The LOD of the best model: 0 = the game has close-up files.
        internal virtual int FirstLod
        {
            get { return 0; }
        }

        // The file the cockpit is in (what follows the car's name), and which of its parts are the cockpit's.
        internal virtual string CockpitFile
        {
            get { return "_cockpit"; }
        }

        internal virtual bool InCockpit(string section)
        {
            return true;
        }

        // A car file's meshes and where its steering wheel turns. Null: the window reads it with CarbinModel and ForzaCarBin.
        internal virtual List<GameViewForm.Part> ReadModel(string file, byte[] data, out GameViewForm.Column column)
        {
            column = null;
            return null;
        }

        internal virtual GameWheelModel ReadWheel(string name, byte[] data)
        {
            return new GameWheelModel(name, data);
        }

        // The caliper or rotor of a wheel, around its hub and turned for its side. Null: the car's own file for that corner.
        internal virtual List<GameViewForm.Part> BrakeModel(string kind, GameCar.Wheel wheel)
        {
            return null;
        }

        // ---- files ----

        // A close-up part with no more vertices than this only holds the place (FH traffic cars: boxes); 0 = the game has none.
        internal virtual int StandInVertices
        {
            get { return 0; }
        }

        // Media\wheels\<name>: the car's own archive, its pack, the wheels folder beside the car's, the game's, an installed
        // package's (a disc 2 car has its rows in gamedb.slt and its rims only there). optional: a file most cars do not
        // have, not worth reading the installed packages for. Null when nothing has it.
        public virtual Place Wheels(string name, bool optional)
        {
            Place place;
            if (string.IsNullOrEmpty(name))
            {
                return null;
            }
            if (!this.wheels.TryGetValue(name, out place))
            {
                place = this.FindWheels(name, optional);
                this.wheels[name] = place;
            }
            return place;
        }

        internal virtual Place FindWheels(string name, bool optional)
        {
            Place place = Inside(this.Car.Archive, name);
            if (place != null)
            {
                return place;
            }
            foreach (string file in this.packZips)
            {
                try
                {
                    place = Inside(GamePaths.OpenZip(file), name);
                }
                catch (Exception)
                {
                    place = null;
                }
                if (place != null)
                {
                    return place;
                }
            }
            // <media>\cars\X.zip or <media>\cars\X\ -> <media>\wheels\<name>
            string own = GamePaths.FindRoot(this.Car.Archive.FilePath);
            foreach (string root in new string[] { own, this.GameRoot })
            {
                place = (root == null) ? null : OnDisk(Path.Combine(Path.Combine(Path.Combine(root, "Media"), "wheels"), name));
                if (place != null)
                {
                    return place;
                }
            }
            if (this.installed != null || !optional)
            {
                foreach (InstalledDlc dlc in this.Installed(null))
                {
                    if (dlc.Source == null)
                    {
                        continue;
                    }
                    try
                    {
                        string folder = ExtractFolder(dlc);
                        string zip = dlc.Source.ExtractMedia("wheels", name, folder, name);
                        if (zip != null)
                        {
                            place = OnDisk(Path.Combine(folder, name));
                            if (place != null)
                            {
                                place.Text = dlc.Name + ": " + name;
                                return place;
                            }
                        }
                    }
                    catch (Exception)
                    {
                        // The next package may have it.
                    }
                }
            }
            return null;
        }

        internal static Place OnDisk(string path)
        {
            try
            {
                Place place = new Place();
                place.Text = "wheels\\" + Path.GetFileName(path);
                place.Archive = File.Exists(path + ".zip") ? GamePaths.OpenZip(path + ".zip") : Directory.Exists(path) ? ForzaZip.OpenFolder(path) : null;
                return (place.Archive != null) ? place : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        internal static Place Inside(ForzaZip zip, string name)
        {
            string key = "wheels/" + name + "/";
            foreach (ForzaZip.Entry entry in zip.Entries)
            {
                int at = entry.Name.IndexOf(key, StringComparison.OrdinalIgnoreCase);
                if (at == 0 || (at > 0 && entry.Name[at - 1] == '/'))
                {
                    Place place = new Place();
                    place.Archive = zip;
                    place.Folder = entry.Name.Substring(0, at + key.Length);
                    place.Text = Path.GetFileName(zip.FilePath.TrimEnd('\\', '/')) + ": " + name;
                    return place;
                }
            }
            return null;
        }

        // Where the 16 vectors of CDriverControls start in a car file's header (CarbinModel.DriverControlNames), -1 = not there.
        internal virtual int DriverVectors(CarbinModel model)
        {
            CarbinModel.HeaderLayout layout = CarbinModel.HeaderLayout.Walk(model.Head);
            return (layout != null) ? layout.DriverVector(0) : -1;
        }

        // What follows the car's name in the file of a brake: "_caliperLF_LOD0". kind: caliper, rotor; corner: LF, RF, LR, RR.
        internal virtual string BrakeSuffix(string kind, string corner)
        {
            return "_" + kind + corner + "_LOD0";
        }

        // The rim's (or tyre's) model in its folder: <name>.carbin, not the showroom one (_s).
        public static ForzaZip.Entry WheelModel(Place place, string name)
        {
            ForzaZip.Entry found = place.Find(name + ".carbin");
            foreach (ForzaZip.Entry entry in place.Archive.Entries)
            {
                if (found != null)
                {
                    break;
                }
                if (!entry.IsDirectory && !entry.IsDeleted && entry.Name.StartsWith(place.Folder, StringComparison.OrdinalIgnoreCase)
                    && entry.Name.EndsWith(".carbin", StringComparison.OrdinalIgnoreCase) && !entry.Name.EndsWith("_s.carbin", StringComparison.OrdinalIgnoreCase))
                {
                    found = entry;
                }
            }
            return found;
        }

        internal virtual Place Shared()
        {
            string path = ShaderTextures.ForRace(this.GameRoot).SharedZipPath;
            if (path == null || !File.Exists(path))
            {
                return null;
            }
            Place place = new Place();
            place.Archive = GamePaths.OpenZip(path);
            place.Text = "Shared.zip";
            return place;
        }

        // ---- textures: which file each model draws with ----

        // Body, kits, brakes, cockpit: the material's technique and Shared.zip\textures.xml (ShaderTextures). kind decides
        // nodamage.xds (LODs 1-5) / nodamage_LOD0.xds (close-up files) / interior_LOD0.xds (cockpit).
        public virtual GamePicture CarTexture(string material, ShaderTextures.Kind kind)
        {
            ShaderTextures table = ShaderTextures.ForRace(this.GameRoot);
            if (table.Problem != null)
            {
                string close = (kind == ShaderTextures.Kind.Main) ? "nodamage.xds" : "nodamage_lod0.xds";
                return this.Picture(this.Car, close) ?? this.Picture(this.Car, "nodamage.xds");
            }
            // <name>_s_LOD0.xds are the showroom's (SuperLOD in textures.xml), read by its own techniques: only when nothing else is there.
            List<ShaderTextures.Texture> wanted = new List<ShaderTextures.Texture>(), showroom = new List<ShaderTextures.Texture>();
            foreach (ShaderTextures.Texture texture in table.ColourTextures(material, kind))
            {
                (IsShowroom(texture.File) ? showroom : wanted).Add(texture);
            }
            wanted.AddRange(showroom);
            foreach (ShaderTextures.Texture texture in wanted)
            {
                GamePicture bitmap = null;
                if (texture.Where == ShaderTextures.Place.Shared)
                {
                    bitmap = this.Picture(this.Shared(), texture.File);
                }
                if (bitmap == null && texture.Where != ShaderTextures.Place.Wheel)
                {
                    bitmap = this.Picture(this.Car, texture.File);   // also a shared one a ported car carries itself
                }
                if (bitmap != null)
                {
                    return bitmap;
                }
            }
            return null;
        }

        internal static bool IsShowroom(string file)
        {
            return file.EndsWith("_s_LOD0.xds", StringComparison.OrdinalIgnoreCase);
        }

        internal virtual GamePicture Picture(Place place, string file)
        {
            if (place == null)
            {
                return null;
            }
            place = place.Of(file);
            string key = place.Archive.FilePath + "|" + place.Folder + file;
            GamePicture bitmap;
            if (this.bitmaps.TryGetValue(key, out bitmap))
            {
                return bitmap;
            }
            ForzaZip.Entry entry = place.Find(file);
            if (entry != null)
            {
                try
                {
                    bitmap = new GamePicture(new XdsTexture(place.Archive.Read(entry)));
                }
                catch (Exception)
                {
                    bitmap = null;
                }
            }
            this.bitmaps[key] = bitmap;
            return bitmap;
        }
    }
}
