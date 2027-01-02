namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Text;
    using System.Windows.Forms;

    // A pack of FM4, FM3 or FM2 built again into Xenia's own content folder takes the place of the one with the same offer. Build DLC
    // Package makes a folder, Build for Xbox 360 and Duplicate Car's package file make a file named after its bytes: a new build was a new
    // name, and the old one stayed next to it with the same cars (seen in FH1, user 2027-01-01; FH has FhPack.Install).
    // The old ones are set aside BEFORE the build, which must not read their ids and strings, and come back when it fails.
    internal sealed class PackSwap
    {
        private const string Ours = "ForzaStudio EVO DLC pack";      // the description of DlcPackage.BuildConsolePackage

        private readonly string content;
        private readonly List<string> old = new List<string>();                                      // files and folders of 'content'
        private readonly List<KeyValuePair<string, string>> moved = new List<KeyValuePair<string, string>>();    // from, held
        private string hold;

        private PackSwap(string content)
        {
            this.content = content;
        }

        public int Count
        {
            get { return this.old.Count; }
        }

        // The packs to replace in 'folder', after asking; null: do not build (the user said no, or the offer is another package's).
        // A folder that is not the game's content folder (a build for the console) has nothing to replace.
        // folders: also the folder Build DLC Package makes (that button replaces or refuses it itself).
        public static PackSwap Ask(IWin32Window owner, string caption, string folder, string title, int offer, bool folders)
        {
            PackSwap swap = new PackSwap(Path.GetFullPath(folder).TrimEnd('\\'));
            if (!IsContent(swap.content, title))
            {
                return swap;
            }
            List<string> names = new List<string>();
            string other = swap.Find(title, offer, folders, names);
            if (other != null)
            {
                MessageBox.Show(owner, "Offer " + offer + " is used by another package in Xenia: " + other + ".\n\nChoose another offer id, then Trial Pack again.", caption, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return null;
            }
            if (swap.old.Count == 0)
            {
                return swap;
            }
            if (MessageBox.Show(owner, "Xenia already has a pack with offer " + offer + ":\n\n" + string.Join("\n", names.ToArray()) + "\n\nReplace it with this build? Both together would be the same cars twice.\n\n"
                + (BackupPolicy.Enabled ? "The old one is kept in bak\\." : "Backups are off: the old one is not kept."), caption, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes
                || !XeniaGuard.Confirm(owner, caption, "the DLC packages"))
            {
                return null;
            }
            return swap;
        }

        // Our pack with 'offer' that is installed now, and the ids its cars have. A car built again keeps its id: the one bought in the
        // game is found by it (as FhPack; FM2 and FM3 gave a new one, seen 2027-01-02).
        internal sealed class Old
        {
            public readonly List<string> Items = new List<string>();         // files and folders, for DbIds.Replacing
            public readonly Dictionary<string, long> Ids = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

            public Old(string content, string title, int offer)
            {
                if (content == null || offer <= 0 || !IsContent(Path.GetFullPath(content).TrimEnd('\\'), title))
                {
                    return;
                }
                PackSwap swap = new PackSwap(Path.GetFullPath(content).TrimEnd('\\'));
                if (swap.Find(title, offer, true, new List<string>()) != null)
                {
                    return;      // another package's offer: the build refuses it
                }
                List<string> all = DbIds.PackDatabases(content);
                this.Items.AddRange(swap.old);
                foreach (string database in all.Except(this.Without(content), StringComparer.OrdinalIgnoreCase).ToList())
                {
                    foreach (KeyValuePair<long, string> car in DbIds.PackCarIds(new List<string> { database }))
                    {
                        this.Ids[car.Value] = car.Key;
                    }
                }
            }

            // The databases of the other packages.
            public List<string> Without(string content)
            {
                List<string> before = DbIds.Replacing;
                DbIds.Replacing = this.Items;
                try
                {
                    return DbIds.PackDatabases(content);
                }
                finally
                {
                    DbIds.Replacing = before;
                }
            }

            // The id 'media' had, when it is still free in 'db' and the other packs; 0: none.
            public long Keep(SqliteDatabase db, string media, Dictionary<long, string> packCars)
            {
                long id;
                return (this.Ids.TryGetValue(media, out id) && !packCars.ContainsKey(id) && !DbIds.Taken(db, id)) ? id : 0;
            }

            // packCars and the old ids: what a car that was not in the old pack must leave free.
            public Dictionary<long, string> Reserved(Dictionary<long, string> packCars)
            {
                Dictionary<long, string> all = new Dictionary<long, string>(packCars);
                foreach (KeyValuePair<string, long> car in this.Ids)
                {
                    all[car.Value] = car.Key;
                }
                return all;
            }
        }

        // The trial took its ids as if the pack with its offer were not there. When the offer changed since (or the cars go into another
        // package: offer 0), that pack stays, and a car id of the trial may be one of its cars'.
        public static bool TrialFits(IWin32Window owner, string caption, string content, string title, int offer, string trial, string target)
        {
            string made = Path.Combine(trial, "Media\\db\\gamedb.slt"), game = Path.Combine(target, "Media\\db\\gamedb.slt");
            if (content == null || !File.Exists(made) || !File.Exists(game))
            {
                return true;      // the build itself says what is missing
            }
            Dictionary<long, string> cars = DbIds.PackCarIds(new List<string> { made }), own = DbIds.PackCarIds(new List<string> { game });
            Dictionary<long, string> others = DbIds.PackCarIds(new Old(content, title, offer).Without(content));
            foreach (KeyValuePair<long, string> car in cars)
            {
                string used;
                if (!own.ContainsKey(car.Key) && others.TryGetValue(car.Key, out used))
                {
                    MessageBox.Show(owner, "Car id " + car.Key + " of " + car.Value + " is used by " + used + " of a pack that stays in Xenia.\n\nChoose an offer no pack has (Free), then Trial Pack again.", caption, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return false;
                }
            }
            return true;
        }

        // ...\<title id>\00000002
        private static bool IsContent(string folder, string title)
        {
            return Directory.Exists(folder) && Path.GetFileName(folder) == "00000002"
                && string.Equals(Path.GetFileName(Path.GetDirectoryName(folder)), title, StringComparison.OrdinalIgnoreCase);
        }

        // The start of the offer's layer zip: <offer>_pri_ (FM4), <offer as 4 hex digits>_pri_ (FM3), DLC<offer>_pri_ (FM2).
        private static string Layer(string title, int offer)
        {
            return "Media\\DLCZips\\" + ((title == DlcPackage.TitleIdFm3) ? offer.ToString("X4", CultureInfo.InvariantCulture)
                : ((title == DlcPackage.TitleIdFm2) ? "DLC" : "") + offer.ToString(CultureInfo.InvariantCulture)) + "_pri_";
        }

        // Fills 'old'; returns the name of a package with this offer that is not a pack of ours (an official one, a mod pack), or null.
        private string Find(string title, int offer, bool folders, List<string> names)
        {
            string layer = Layer(title, offer);
            string other = null;
            foreach (string file in Directory.GetFiles(this.content))
            {
                try
                {
                    if (!StfsReader.IsPackage(file))
                    {
                        continue;
                    }
                    StfsReader package = StfsReader.Open(file);
                    List<string> inside = package.Files();
                    if (!inside.Exists(f => f.StartsWith(layer, StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
                    }
                    string description = Encoding.BigEndianUnicode.GetString(package.Header, 0xD11, 0x80).Split('\0')[0];
                    if (description != Ours || inside.Exists(f => f.StartsWith("ForzaStudio", StringComparison.OrdinalIgnoreCase)))
                    {
                        other = package.DisplayName;
                        continue;
                    }
                    this.old.Add(file);
                    names.Add("\"" + package.DisplayName + "\", " + File.GetLastWriteTime(file).ToString("g", CultureInfo.CurrentCulture));
                }
                catch (InvalidDataException)
                {
                    // not a package this program reads: not one of ours
                }
            }
            string folder = (title == DlcPackage.TitleIdFm3) ? DlcPackage.PackagePathFm3(this.content, offer)
                : (title == DlcPackage.TitleIdFm2) ? DlcPackage.PackagePathFm2(this.content, offer) : DlcPackage.PackagePath(this.content, offer);
            if (folders && Directory.Exists(folder))
            {
                this.old.Add(folder);
                names.Add("folder " + Path.GetFileName(folder) + ", " + Directory.GetLastWriteTime(folder).ToString("g", CultureInfo.CurrentCulture));
                string header = (title == DlcPackage.TitleIdFm3) ? DlcPackage.HeaderPathFm3(this.content, offer)
                    : (title == DlcPackage.TitleIdFm2) ? DlcPackage.HeaderPathFm2(this.content, offer) : DlcPackage.HeaderPath(this.content, offer);
                if (File.Exists(header))
                {
                    this.old.Add(header);
                }
            }
            return other;
        }

        // Before the build: the old packs out of the content folder, next to it (the same drive: a move, at once).
        public void Take()
        {
            if (this.old.Count == 0)
            {
                return;
            }
            this.hold = Path.Combine(Path.GetDirectoryName(this.content), "ForzaStudio_old_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture));
            Directory.CreateDirectory(this.hold);
            foreach (string item in this.old)
            {
                string held = Path.Combine(this.hold, Path.GetFileName(item));
                Move(item, held);
                this.moved.Add(new KeyValuePair<string, string>(item, held));
            }
        }

        // The build is there: the old packs into bak\ (Backup on), then away.
        public void Done(StringBuilder report)
        {
            if (this.moved.Count == 0)
            {
                return;
            }
            try
            {
                if (BackupPolicy.Enabled)
                {
                    string backup = Path.Combine(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "bak"), Path.GetFileName(this.hold));
                    Copy(this.hold, backup);
                    report.AppendLine("the old pack with this offer: kept in " + backup);
                }
                Directory.Delete(this.hold, true);
                report.AppendLine("the old pack with this offer: replaced");
            }
            catch (Exception e)
            {
                if (!(e is IOException) && !(e is UnauthorizedAccessException))
                {
                    throw;
                }
                report.AppendLine("the old pack with this offer: replaced, but left in " + this.hold + " (" + e.Message + ")");     // the game does not read it there
            }
            this.moved.Clear();
        }

        // The build failed: the old packs back where they were.
        public void Undo(StringBuilder report)
        {
            if (this.hold == null)
            {
                return;
            }
            try
            {
                foreach (KeyValuePair<string, string> item in this.moved.ToArray())
                {
                    Move(item.Value, item.Key);
                    this.moved.Remove(item);
                }
                if (Directory.Exists(this.hold))
                {
                    Directory.Delete(this.hold, false);
                }
                report.AppendLine("the old pack with this offer: back in Xenia");
            }
            catch (Exception e)
            {
                if (!(e is IOException) && !(e is UnauthorizedAccessException))
                {
                    throw;
                }
                report.AppendLine("THE OLD PACK COULD NOT GO BACK, it is in " + this.hold + ": " + e.Message);
            }
        }

        private static void Move(string from, string to)
        {
            if (Directory.Exists(from))
            {
                Directory.Move(from, to);
            }
            else
            {
                File.Move(from, to);
            }
        }

        private static void Copy(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (string file in Directory.GetFiles(from))
            {
                File.Copy(file, Path.Combine(to, Path.GetFileName(file)), true);
            }
            foreach (string folder in Directory.GetDirectories(from))
            {
                Copy(folder, Path.Combine(to, Path.GetFileName(folder)));
            }
        }
    }
}
