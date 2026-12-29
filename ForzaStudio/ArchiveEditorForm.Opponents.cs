namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using System.Windows.Forms;

    // Cars > Add To Opponents... (user 2026-12-12): the car selected becomes an AI opponent of the events ticked (the
    // events of its class ticked to start with). Where the rows go:
    //   - a car of the game folder (installed, ported): the database open (the game's gamedb.slt, the DEV copy), pending
    //     until Save, Undo takes it back;
    //   - the database open is a car's own copy (File > Database of This Car): that database, as above (Save = mod pack);
    //   - a car of a home-made package: not supported yet (its merge has no events to copy);
    //   - a car of an ORIGINAL DLC / disc 2 package (user rule: originals are never written): its mod pack in Xenia
    //     (priority 999), written at once; the car's existing mod pack keeps its files and rows and gets the new ones
    //     (FM2 / FM3 / FM4: FH mod packs do not exist yet).
    // All 5 games, with the game's own rule (OpponentRoster): FM2 / FM3 / FM4 / FH1 a copy of an event row, FH2 the car's
    // category (Data_Car_Buckets), because FH2 picks its AI cars by category.
    public partial class ArchiveEditorForm
    {
        private Button btnCarOpponents;

        // FH2: the car's category, picked in a list (the one it has, else the one of the most similar cars, selected).
        private void AddToOpponentsBucket(long car, string media)
        {
            const string Title = "Add To Opponents";
            long current = OpponentRoster.CarBucket(this.gameDb, car);
            long suggested = (current >= 0) ? current : OpponentRoster.SuggestBucket(this.gameDb, car);
            List<object[]> rows = new List<object[]>();
            SqliteDatabase.Result buckets = this.gameDb.Sql.Query(
                "SELECT b.Id, b.Name, (SELECT p.Name FROM CarBuckets p WHERE p.Id = b.ParentBucketId), (SELECT count(*) FROM Data_Car_Buckets d WHERE d.CarBucket = b.Id) FROM CarBuckets b ORDER BY b.ParentBucketId, b.SortPriority, b.Id");
            string currentName = null;
            foreach (object[] row in buckets.Rows)
            {
                string name = this.gameDb.Text("CarBuckets", "Name", row[1]) ?? GameDatabase.FormatValue(row[1]);
                string parent = (row[2] == null) ? "" : (this.gameDb.Text("CarBuckets", "Name", row[2]) ?? GameDatabase.FormatValue(row[2]));
                rows.Add(new object[] { row[0], name, parent, row[3] });
                if (row[0] is long && (long) row[0] == current)
                {
                    currentName = name;
                }
            }
            if (rows.Count == 0)
            {
                MessageBox.Show(this, "This database has no car categories (CarBuckets).", Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            Label hint = new Label();
            hint.Dock = DockStyle.Fill;
            hint.Text = (current >= 0)
                ? "FH2 picks its AI cars by category (Data_Car_Buckets), not per event: " + media + " already races as an opponent in the events of its category, " + currentName + ". Pick another category to move it."
                : "FH2 picks its AI cars by category (Data_Car_Buckets), not per event: " + media + " has none, so it never races as an opponent. Selected: the category of the most similar cars.";
            Panel extra = new Panel();
            extra.Height = 58;
            extra.Controls.Add(hint);
            using (PickDialog dialog = new PickDialog("Add To Opponents: category of " + media, new string[] { "Id", "Category", "Group", "Cars" }, new int[] { 45, 260, 200, 50 }, rows, extra))
            {
                dialog.DoubleClickAccepts = false;
                if (suggested >= 0)
                {
                    dialog.Preselect = suggested;
                }
                dialog.AcceptLabel = delegate(int n) { return "Put in this category"; };
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }
                long bucket = Convert.ToInt64(dialog.SelectedKey, CultureInfo.InvariantCulture);
                if (bucket == current)
                {
                    this.SetStatus(media + ": category unchanged.");
                    return;
                }
                try
                {
                    OpponentRoster.SetBucket(this.gameDb, car, bucket);
                    this.OnGameDbEdited(null, EventArgs.Empty);
                    this.ShowCar(car);
                    this.SetStatus(string.Format(CultureInfo.InvariantCulture, "{0}: category {1} (Data_Car_Buckets), an AI opponent in its events. Save writes it; Undo takes it back.", media, bucket));
                }
                catch (Exception exception)
                {
                    MessageBox.Show(this, exception.Message, Title, MessageBoxButtons.OK, MessageBoxIcon.Hand);
                }
            }
        }

        private Button BuildOpponentsButton()
        {
            this.btnCarOpponents = new Button();
            this.btnCarOpponents.Text = "Add To Opponents...";
            this.btnCarOpponents.AutoSize = true;
            this.btnCarOpponents.Click += delegate { this.AddToOpponents(); };
            this.carHeaderTip.SetToolTip(this.btnCarOpponents, "Makes this car an AI opponent of career events (EventParticipants). A DLC car goes into its mod pack, never into the original package.");
            return this.btnCarOpponents;
        }

        private void AddToOpponents()
        {
            if (this.gameDb == null || this.dbCarId < 0)
            {
                return;
            }
            const string Title = "Add To Opponents";
            long car = this.dbCarId;
            string media = this.gameDb.Sql.Scalar("SELECT MediaName FROM Data_Car WHERE Id = ?", car) as string;
            if (string.IsNullOrEmpty(media))
            {
                return;
            }
            if (!OpponentRoster.Supported(this.gameDb))
            {
                MessageBox.Show(this, "This database has no career opponents list (EventParticipants and Events).", Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            // the database open holds the car itself: a car's own copy, or a home-made DLC's merge with its cars
            ModCar openMod = (this.zip == null) ? null : ModCarOf(this.zip.FilePath);
            bool carCopyDb = openMod != null && this.gameDbEntry != null && string.Equals(this.gameDbEntry.Name, ModCarDb.EntryName, StringComparison.OrdinalIgnoreCase);
            bool ownCar = carCopyDb || this.OwnMedia("cars", media) != null;
            string root = this.GameRoot;
            if (!ownCar && root != null && (this.gameDb.DlcCars.ContainsKey(car) || GamePaths.FindCar(root, media) == null))
            {
                bool scanning;
                PackageCar package = this.PackageOfCar(root, media, out scanning);
                if (package == null && scanning)
                {
                    MessageBox.Show(this, media + " is not in the game folder and the installed packages are still being read. Try again in a moment.", Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                if (package != null)
                {
                    if (!IsOriginalPackage(package.File))
                    {
                        // its rows would belong in the package's own merge, which holds no events to copy: not done yet
                        MessageBox.Show(this, media + " belongs to the home-made package " + package.Title + ".\n\nAdd To Opponents works for cars of the game folder and of the original DLC (mod pack); home-made packages are not supported yet.",
                            Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }
                    DlcCatalog.Pack original = DlcCatalog.Find(DlcCatalog.ReadHeader(package.File));
                    if (!ModPackGame(original.Game) || ModPack.IsHorizon(original.Game))
                    {
                        MessageBox.Show(this, media + " belongs to the original package " + package.Title + ". Its rows can only go into a mod pack, and that is done for FM2, FM3 and FM4 only.",
                            Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }
                    this.AddToOpponentsModPack(car, media, root, package);
                    return;
                }
            }
            if (this.gameDb.ReadOnly)
            {
                MessageBox.Show(this, "This view holds the game plus its installed DLC packages and is read-only. Turn the DLC button off in the toolbar to add a car of the game to the opponents.",
                    Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (OpponentRoster.ByBucket(this.gameDb))
            {
                this.AddToOpponentsBucket(car, media);
                return;
            }
            List<long> events = this.PickOpponentEvents(this.gameDb, car, null);
            if (events == null)
            {
                return;
            }
            try
            {
                StringBuilder report = new StringBuilder();
                int added = OpponentRoster.Add(this.gameDb, car, events, report);
                this.OnGameDbEdited(null, EventArgs.Empty);
                this.ShowCar(car);
                this.SetStatus(string.Format(CultureInfo.InvariantCulture, "{0}: AI opponent in {1} more event(s) (EventParticipants). Save writes it{2}; Undo takes it back.",
                    media, added, carCopyDb ? " into the car's mod pack" : ""));
            }
            catch (Exception exception)
            {
                MessageBox.Show(this, exception.Message, Title, MessageBoxButtons.OK, MessageBoxIcon.Hand);
            }
        }

        // The events window: every event the car is not in yet, the ones of its class ticked. Null = cancelled.
        // names: the database whose string tables name the events (null = db).
        private List<long> PickOpponentEvents(GameDatabase db, long car, GameDatabase names)
        {
            names = names ?? db;
            long carClass = OpponentRoster.CarClass(db, car);
            string classText = names.LookupName("class.short", carClass) ?? carClass.ToString(CultureInfo.InvariantCulture);
            List<object[]> rows = new List<object[]>();
            List<object> ticked = new List<object>();
            int already = 0;
            int empty = 0;
            foreach (OpponentRoster.EventRow ev in OpponentRoster.Events(db, car))
            {
                if (ev.HasCar)
                {
                    already++;
                    continue;
                }
                if (ev.Opponents == 0)
                {
                    empty++;    // no list of its own: the game picks the cars, there is no slot to copy
                    continue;
                }
                string name = names.Text("Events", "Name", ev.Name) ?? GameDatabase.FormatValue(ev.Name);
                string cls = (ev.Class >= 0) ? (names.LookupName("class.short", ev.Class) ?? ev.Class.ToString(CultureInfo.InvariantCulture)) : "";
                rows.Add(new object[] { ev.Id, name, cls, ev.Drivers, ev.Opponents });
                if (carClass >= 0 && ev.Class == carClass)
                {
                    ticked.Add(ev.Id);
                }
            }
            string carName = this.gameDb.Text("Data_Car", "DisplayName", this.gameDb.Sql.Scalar("SELECT DisplayName FROM Data_Car WHERE Id = ?", car)) ?? car.ToString(CultureInfo.InvariantCulture);
            if (rows.Count == 0)
            {
                MessageBox.Show(this, carName + " is already an opponent in every event.", "Add To Opponents", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return null;
            }
            Label hint = new Label();
            hint.Dock = DockStyle.Fill;
            hint.Text = string.Format(CultureInfo.InvariantCulture, "Ticked: the {0} events of the car's class ({1}). Each event gets a copy of the row of one of its cars of that class (same slot and driver), only the car changes.{2}{3}",
                ticked.Count, classText,
                (already > 0) ? string.Format(CultureInfo.InvariantCulture, " {0} event(s) where it already races are not listed.", already) : "",
                (empty > 0) ? string.Format(CultureInfo.InvariantCulture, " {0} event(s) without an opponents list (the game picks those cars) are not listed.", empty) : "");
            Panel extra = new Panel();
            extra.Height = 58;
            extra.Controls.Add(hint);
            using (PickDialog dialog = new PickDialog("Add To Opponents: " + carName, new string[] { "Id", "Event", "Class", "Drivers", "AI cars now" }, new int[] { 50, 300, 50, 60, 80 }, rows, extra))
            {
                dialog.MultiSelect = true;
                dialog.DoubleClickAccepts = false;
                dialog.PreTicked.AddRange(ticked);
                dialog.AcceptLabel = delegate(int n) { return "Add to " + n.ToString(CultureInfo.InvariantCulture) + (n == 1 ? " event" : " events"); };
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return null;
                }
                List<long> events = new List<long>();
                foreach (object key in dialog.SelectedKeys)
                {
                    events.Add(Convert.ToInt64(key, CultureInfo.InvariantCulture));
                }
                return events;
            }
        }

        // A car of an original package: the rows go into its mod pack (with the car's files, as File > Save of its copy
        // would write it). The car's database = game + its packages + its mod pack's merge (ModCarDb), the rows added there.
        private void AddToOpponentsModPack(long car, string media, string root, PackageCar package)
        {
            const string Title = "Add To Opponents";
            DlcCatalog.Pack pack = DlcCatalog.Find(DlcCatalog.ReadHeader(package.File));
            string content = InstalledDlc.ContentFolder(pack.Game) ?? Path.GetDirectoryName(Path.GetFullPath(package.File));
            string copy = Path.Combine(Path.Combine(PackageCarsRoot, Path.GetFileName(package.File)), media + ".zip");
            ModCar known = ModCarOf(copy);
            if ((this.zip != null && string.Equals(Path.GetFullPath(this.zip.FilePath ?? ""), Path.GetFullPath(copy), StringComparison.OrdinalIgnoreCase)) || (known != null && known.Pending))
            {
                MessageBox.Show(this, media + " is open in the editor (or its mod pack is still to be written). Save it first, then use File > Database of This Car and Add To Opponents there.",
                    Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            GameDatabase working = null;
            try
            {
                Cursor.Current = Cursors.WaitCursor;
                this.SetStatus("Building the database of " + media + " (game database + its packages + its mod pack)...");
                byte[] reference = ModCarDb.Reference(root, package.File, media, content);
                string modFile = ModPack.Find(content, media);
                working = new GameDatabase(ModCarDb.Working(reference, (modFile == null) ? null : ModPack.ReadMerge(modFile)));
                object id = working.Sql.Scalar("SELECT Id FROM Data_Car WHERE MediaName = ? COLLATE NOCASE", media);
                if (!(id is long))
                {
                    throw new InvalidOperationException(media + " has no Data_Car row in its package's database.");
                }
                long modCar = (long) id;
                Cursor.Current = Cursors.Default;
                List<long> events = this.PickOpponentEvents(working, modCar, this.gameDb);
                if (events == null)
                {
                    this.SetStatus("");
                    return;
                }
                if (!XeniaGuard.Confirm(this, Title, "the DLC packages (" + media + "'s mod pack)"))
                {
                    this.SetStatus(media + ": nothing written (Xenia is open).");
                    return;
                }
                Cursor.Current = Cursors.WaitCursor;
                StringBuilder rows = new StringBuilder();
                int added = OpponentRoster.Add(working, modCar, events, rows);
                if (added == 0)
                {
                    this.SetStatus(media + ": already an opponent in those events, nothing written.");
                    return;
                }
                this.SetStatus("Writing the mod pack of " + media + "...");
                // the car's files: its mod pack's version if there is one, else the package's
                Directory.CreateDirectory(Path.GetDirectoryName(copy));
                string carZip = (modFile != null) ? ModPack.ExtractCar(modFile, media, copy) : PackageCarZip(null, package.File, media);
                if (carZip == null)
                {
                    throw new InvalidOperationException(media + " was not found in the package " + package.Title + ".");
                }
                ForzaZip files = new ForzaZip(carZip);
                ModPack.CarDatabase database = new ModPack.CarDatabase();
                database.Working = working.ToBytes();
                database.Reference = reference;
                ModPack.Standalone standalone = (ModPack.GameOf(root) == ForzaGame.Motorsport4) ? ModPack.StandaloneFrom(package.File, media, root) : null;
                string written = ModPack.Write(content, root, media, files, standalone, package.Title, package.File, CarPortForm.PackThumbnail(this.Icon), database);
                this.SetStatus(string.Format(CultureInfo.InvariantCulture, "{0}: AI opponent in {1} more event(s), written into its mod pack {2} (priority {3}); {4} is not touched. The DLC view shows them after the packages are read again.",
                    media, added, Path.GetFileName(written), ModPack.Priority, package.Title));
                if (database.Report.ToString().IndexOf("WARNING", StringComparison.Ordinal) >= 0)
                {
                    MessageBox.Show(this, "The mod pack is written. Some database changes cannot go into a mod pack:\n\n" + database.Report.ToString().Trim(), Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
            catch (Exception exception)
            {
                MessageBox.Show(this, "The mod pack was not written:\n\n" + exception.Message, Title, MessageBoxButtons.OK, MessageBoxIcon.Hand);
            }
            finally
            {
                Cursor.Current = Cursors.Default;
                if (working != null)
                {
                    working.Dispose();
                }
            }
        }
    }
}
