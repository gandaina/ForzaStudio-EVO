namespace ForzaStudio
{
    using Microsoft.Xna.Framework;
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using System.Windows.Forms;

    // Add Haltech Display... of the PART tab (user 2026-12-25): the display as a part of the cockpit (HaltechScreen) and its page
    // as the car's digital dash (HaltechDash). One undo step; Save writes both, in the mod pack too (ModPack takes every file).
    public partial class ArchiveEditorForm
    {
        private void ShowHaltechDisplay()
        {
            const string Title = "Haltech Display";
            if (this.zip == null || this.currentEntry == null || !this.currentEntry.Name.EndsWith(".carbin", StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, "Open a car's model first.", Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string done;
            ForzaZip.Entry cockpit;
            try
            {
                Cursor.Current = Cursors.WaitCursor;
                this.CommitPartEdit(PartReload.Now);
                byte[] shown = this.zip.Read(this.currentEntry);
                string folder = this.ModelFolder;
                Dictionary<string, ForzaZip.Entry> models = this.CarModelFiles(this.zip, folder);
                if (!GameForm.Handles(shown) || !models.TryGetValue("_cockpit", out cockpit))
                {
                    MessageBox.Show(this, "The Haltech display is for FM3, FM4, FH1 and FH2 cars with a cockpit model.", Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                CarbinFamily family = GameForm.Family(shown);
                ModCar mod = ModCarOf(this.zip.FilePath);
                if (family != CarbinFamily.Motorsport4 && mod == null)
                {
                    MessageBox.Show(this, OnlyFromDatabase, Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                string root = (family == CarbinFamily.Motorsport4) ? GameInfo.ConfiguredFolder(ForzaGame.Motorsport4) : mod.Root;
                string donor = GamePaths.FindCar(GameInfo.ConfiguredFolder(ForzaGame.Motorsport4), HaltechDash.DonorCar);
                if (donor == null)
                {
                    MessageBox.Show(this, "The page is made from the dash of the game's own " + HaltechDash.DonorCar + ", not found. Set the Forza Motorsport 4 folder (Tools > Settings > Folders).", Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                string cockpitName = cockpit.Name.Substring(folder.Length), car = cockpitName.Substring(0, cockpitName.Length - "_cockpit.carbin".Length);
                byte[] native = this.zip.Read(cockpit), before = GameForm.ToMotorsport4(native);
                CarbinModel model = new CarbinModel(before);
                // the kits' own package names interiorlcd in its rows: there it keeps its name
                bool old = HaltechScreen.HasOld(model), rename = old && this.OpenMerge() == null, has = old || HaltechScreen.Has(model);
                string stem = folder + "digitalgauge/dash_" + car.ToLowerInvariant();
                WeightDb rowsOf = this.OpenWeightDb(mod, root, car);
                string cannot = rowsOf.Cannot, media = rowsOf.Media;
                if (cannot != null && !(old && !rename))
                {
                    MessageBox.Show(this, "The Haltech display always comes with weight reduction 2 and 3, and its rows cannot be written here: " + cannot + ".", Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                int scale = 0;
                if (this.zip.Find(folder + "digitalgauge/srz98_background.xds") != null && this.zip.Find(stem + ".bgf") != null)
                {
                    scale = HaltechDash.ScaleOf(this.zip.Read(this.zip.Find(stem + ".bgf")));
                }
                // the car's own dash: from the open car while its page is still that, else as the game has it
                HaltechOwn own = null;
                string noOwn = null;
                try
                {
                    Func<string, byte[]> files = CarFiles(this.zip, folder), game = (scale > 0) ? OriginalFiles(root, (mod == null) ? null : mod.PackageFile, car) : files;
                    own = (game == null) ? null : (family == CarbinFamily.Motorsport3) ? HaltechOwn.FromFm3(root, Fm3GaugeOf(rowsOf, car), car, game(car.ToLowerInvariant() + "_cockpit.carbin")) : HaltechOwn.From(game, car);
                    noOwn = (own == null && HaltechScreen.HasOwnScreens(model)) ? ((game == null) ? "its files are not at hand" : "its screens leave no room on the page, or its dash is not in its files") : null;
                }
                catch (Exception e)
                {
                    noOwn = e.Message;
                }
                using (HaltechDashForm form = new HaltechDashForm(Directory.Exists(donor) ? ForzaZip.OpenFolder(donor) : new ForzaZip(donor), (mod != null) ? mod.Media : car, this.RedlineOf(mod, root, car),
                    this.zip.Find(stem + ".fbf") != null || (family == CarbinFamily.Motorsport3 && HasFm3Gauge(rowsOf)), HaltechScreen.HasOwnScreens(model), has, scale, HaltechScreen.OwnAreOff(model), own, noOwn))
                {
                    form.Icon = this.Icon;
                    if (form.ShowDialog(this) != DialogResult.OK)
                    {
                        return;
                    }
                    Cursor.Current = Cursors.WaitCursor;
                    // everything is made before the first file of the zip changes
                    byte[] after = before;
                    if (rename)
                    {
                        after = HaltechScreen.RenameOld(after);
                    }
                    // the body goes with the page (the half moon has its own; a display of the first shape becomes the new one)
                    HaltechScreen.Kind body = (form.Dash != null) ? form.Dash.Body : HaltechScreen.Kind.Haltech, now = HaltechScreen.KindOf(after);
                    bool reshape = now != HaltechScreen.Kind.None && form.Dash != null && now != body;
                    if (!has || reshape)
                    {
                        ForzaZip.Entry atlas = this.zip.Find(folder + InteriorAtlas.AtlasFile);
                        HaltechScreen.Tones tones = HaltechScreen.Tones.Of((atlas == null) ? null : this.zip.Read(atlas), form.Dash != null);
                        after = has ? HaltechScreen.Reshape(after, body, tones) : HaltechScreen.Add(after, body, tones);
                    }
                    if (form.Dash != null)
                    {
                        after = (form.Own != null) ? HaltechScreen.Frame(after, form.Own.Scale, form.Own.X) : HaltechScreen.Frame(after, 1, 0);
                    }
                    if (form.Dash != null && form.Own != null)
                    {
                        after = HaltechScreen.ShowOwn(after, form.Own.Cockpit, form.Own.Size, form.Own.Shift);
                    }
                    byte[] written = GameForm.Back(native, before, after);
                    if (form.Dash != null && form.Own == null && form.SwitchOwnOff)
                    {
                        written = HaltechScreen.SwitchOwnOff(written);
                    }
                    Dictionary<string, byte[]> files = (form.Dash == null) ? new Dictionary<string, byte[]>()
                        : form.Dash.Files(Path.Combine(System.Windows.Forms.Application.StartupPath, "texconv.exe"));
                    if (form.Dash != null && form.Own != null && form.Own.InCar)
                    {
                        foreach (KeyValuePair<string, byte[]> picture in form.Own.Pictures)
                        {
                            files[picture.Key] = picture.Value;
                        }
                    }
                    files = GameForm.Dash(files, family, car);
                    byte[] rows = null;
                    List<string> report = new List<string>();
                    if (cannot == null && !(old && !rename))
                    {
                        rows = this.BuildWeightRows(rowsOf, delegate(byte[] full, byte[] into, HashSet<long> taken) { return HaltechRows.Write(full, into, media, taken, report); });
                    }
                    if (family == CarbinFamily.Motorsport3 && form.Dash != null)
                    {
                        rows = GameForm.Fm3GaugeRows(rows ?? rowsOf.Database, media) ?? rows;
                    }
                    if (written == native && files.Count == 0 && rows == null)
                    {
                        this.SetStatus("Haltech display: nothing to change.");
                        return;
                    }
                    if (written != native)
                    {
                        this.zip.Replace(cockpit, written);
                    }
                    foreach (KeyValuePair<string, byte[]> file in files)
                    {
                        this.PutDashFile(folder + "digitalgauge/" + file.Key, file.Value);
                    }
                    if (rows != null)
                    {
                        this.PutDashFile(rowsOf.Name, rows);
                    }
                    done = (rename ? "Haltech display: now " + HaltechScreen.Part + ", in the same place" : has ? "Haltech display: page made again" : HaltechScreen.Part + ": new part in " + cockpitName)
                        + (reshape ? "; the body that goes with it, in the same place" : "")
                        + ((form.Dash == null) ? "; the car keeps its own page" : (form.Own != null) ? "; the car keeps its own dash beside it" : has ? "" : ", with the Haltech page")
                        + ((report.Count > 0) ? "; weight reduction " + string.Join(", ", report.ToArray()) : "")
                        + ". Move, turn and scale it here; Save writes it all   (Ctrl+Z: undo)";
                }
            }
            catch (Exception exception)
            {
                MessageBox.Show(this, exception.Message + "\n\nNothing was changed.", Title, MessageBoxButtons.OK, MessageBoxIcon.Hand);
                return;
            }
            finally
            {
                Cursor.Current = Cursors.Default;
            }
            // the cockpit is shown: the display is only there
            this.editSection = null;
            this.ClearPreviewCache();
            this.PopulateTree();
            this.SelectEntry(cockpit.Name);
            this.ReloadModelKeepingView();
            TreeNode node = FindPart(this.tvModel.Nodes, HaltechScreen.Part);
            if (node != null)
            {
                node.Checked = true;
                this.tvModel.SelectedNode = node;
                node.EnsureVisible();
            }
            this.UpdateTitle();
            this.SetStatus(done);
        }

        private const string OnlyFromDatabase = "Open this car with Open Car Model, from the game's database: the piece needs rows in the database, and Save then writes a mod pack with the model and the rows.";

        // The files of a car by their name in its folder; null: no such file.
        private static Func<string, byte[]> CarFiles(ForzaZip zip, string folder)
        {
            return delegate(string name)
            {
                ForzaZip.Entry entry = zip.Find(folder + name);
                return (entry == null) ? null : zip.Read(entry);
            };
        }

        // The car as the game or its own package (a DLC's file, may be null) has it, whatever was done to the open one; null when it is in neither.
        private static Func<string, byte[]> OriginalFiles(string root, string package, string car)
        {
            string path = GamePaths.FindCar(root, car);
            if (path != null)
            {
                return CarFiles(Directory.Exists(path) ? ForzaZip.OpenFolder(path) : new ForzaZip(path), "");
            }
            if (package == null || !File.Exists(package) || ModPack.IsModPack(package))
            {
                return null;
            }
            Dictionary<string, Func<byte[]>> files = new Dictionary<string, Func<byte[]>>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, Func<byte[]>> file in DlcSource.OpenPackage(package, true).GameFiles())
            {
                files[file.Key.Replace('\\', '/')] = file.Value;
            }
            return delegate(string name)
            {
                Func<byte[]> read;
                return files.TryGetValue("media/cars/" + car + "/" + name, out read) ? read() : null;
            };
        }

        // The name of the FM3 car's own dash: the game's row, or the car's name (all but one) when the row is already our page's.
        private static string Fm3GaugeOf(WeightDb rows, string car)
        {
            string name = null;
            if (rows.Database != null)
            {
                using (SqliteDatabase db = SqliteDatabase.FromBytes(rows.Database))
                {
                    name = db.Scalar("SELECT g.MediaName FROM Data_Car c JOIN List_DigitalGauges g ON g.GaugeID = c.GaugeID WHERE c.MediaName = ? COLLATE NOCASE", rows.Media) as string;
                }
            }
            return (string.IsNullOrEmpty(name) || name.Equals(GameForm.Fm3Gauge(car), StringComparison.OrdinalIgnoreCase)) ? "Dash_" + car : name;
        }

        // The FM3 car has a dash, of the game or of its own mod pack.
        private static bool HasFm3Gauge(WeightDb rows)
        {
            using (SqliteDatabase db = SqliteDatabase.FromBytes(rows.Database))
            {
                return Convert.ToInt64(db.Scalar("SELECT count(*) FROM Data_Car c JOIN List_DigitalGauges g ON g.GaugeID = c.GaugeID WHERE c.MediaName = ? COLLATE NOCASE", rows.Media), CultureInfo.InvariantCulture) > 0;
            }
        }

        // The car's database, where a part becomes an upgrade of the weight reduction (Haltech display, seats, steering wheel).
        private sealed class WeightDb
        {
            public byte[] Database;             // the car's whole one; null when it cannot be written
            public ForzaZip.Entry Merge;        // the open package's own database
            public string NewMerge;             // the one made for a mod pack that has none
            public int Offer;
            public string Media, Content, Own;  // Own: the package of this very car, its Ids are not taken
            public string Cannot;               // why the rows cannot be written

            public string Name
            {
                get { return (this.Merge != null) ? this.Merge.Name : this.NewMerge ?? ModCarDb.EntryName; }
            }
        }

        // As New Part does (ArchiveEditorForm.NewPart.cs).
        private WeightDb OpenWeightDb(ModCar mod, string root, string car)
        {
            WeightDb db = new WeightDb();
            db.Merge = (mod == null) ? this.OpenMerge() : null;
            db.Media = (mod != null) ? mod.Media : car;
            db.Content = (mod != null) ? mod.Content : RimContent(ForzaGame.Motorsport4);
            db.Cannot = "open the car with Open Car Model, so that Save writes a mod pack";
            ForzaZip.Entry copy = (mod == null) ? null : this.zip.Find(ModCarDb.EntryName);
            string modFile = (mod == null) ? null : ModPack.Find(mod.Content, mod.Media);
            db.Own = modFile ?? this.PackageOfOpenZip(db.Content);
            // a mod pack opened as a package that has no database yet (it had only models): its merge is made here (Abarth, user 2026-12-26)
            if (mod == null && db.Merge == null)
            {
                Dictionary<string, string> marker = (db.Own == null) ? null : ModPack.Marker(db.Own);
                string number;
                if (marker != null && marker["car"].Equals(car, StringComparison.OrdinalIgnoreCase) && marker.TryGetValue("offer", out number)
                    && int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out db.Offer) && db.Offer > 0)
                {
                    db.NewMerge = "media/db/patch/" + number + "000_merge.slt";
                }
            }
            if (mod == null && db.Merge == null && db.NewMerge == null)
            {
                return db;
            }
            byte[] database = (copy != null) ? this.zip.Read(copy)
                : (mod != null) ? ModCarDb.Working(ModCarDb.Reference(mod.Root, mod.PackageFile, mod.Media, mod.Content), (modFile == null) ? null : ModPack.ReadMerge(modFile))
                : ModCarDb.Working(ModCarDb.Reference(root, null, null, null), (db.Merge == null) ? null : this.zip.Read(db.Merge));
            using (SqliteDatabase sql = SqliteDatabase.FromBytes(database))
            {
                bool known = sql.Scalar("SELECT Id FROM Data_Car WHERE MediaName = ? COLLATE NOCASE", db.Media) is long;
                db.Cannot = !known ? "this car's rows are in another package, open it with Open Car Model" : HaltechRows.Possible(sql, db.Media) ? null : "this car has none";
            }
            db.Database = (db.Cannot == null) ? database : null;
            return db;
        }

        // write(the whole database, where the rows go or null for the same, the text Ids of the other packages): HaltechRows.Write.
        private byte[] BuildWeightRows(WeightDb db, Func<byte[], byte[], HashSet<long>, byte[]> write)
        {
            byte[] rows = write(db.Database, (db.Merge != null) ? this.zip.Read(db.Merge) : null, HaltechRows.Taken(db.Content, db.Own));
            return (rows != null && db.NewMerge != null) ? ModCarDb.BuildMerge(rows, db.Database, db.Offer, db.Media, false, new StringBuilder()) : rows;
        }

        // The installed package that holds the open zip (its offer number is in both names), or null: its own Ids are not taken.
        private string PackageOfOpenZip(string content)
        {
            string name = Path.GetFileName(this.zip.FilePath ?? "");
            foreach (string file in (content != null && Directory.Exists(content)) ? Directory.GetFiles(content) : new string[0])
            {
                if (StfsReader.IsPackage(file) && StfsReader.Open(file).Files().Exists(delegate(string f) { return Path.GetFileName(f.Replace('/', '\\')).Equals(name, StringComparison.OrdinalIgnoreCase); }))
                {
                    return file;
                }
            }
            return null;
        }

        // The rpm at which the car's red zone starts, by its database; the Supra's when it cannot be read (a proposal in a window).
        private double RedlineOf(ModCar mod, string root, string car)
        {
            try
            {
                ForzaZip.Entry copy = this.zip.Find(ModCarDb.EntryName);
                byte[] database = (copy != null) ? this.zip.Read(copy) : ModCarDb.Reference((mod != null) ? mod.Root : root, (mod != null) ? mod.PackageFile : null, (mod != null) ? mod.Media : null, (mod != null) ? mod.Content : null);
                using (SqliteDatabase db = SqliteDatabase.FromBytes(database))
                {
                    object value = db.Scalar("SELECT SimRedlineAngVel FROM Data_Car WHERE MediaName = ? COLLATE NOCASE", car);
                    double rpm = (value == null || value is DBNull) ? 0 : Convert.ToDouble(value, CultureInfo.InvariantCulture) * 30 / Math.PI;
                    return (rpm > 1000) ? rpm : 6800;
                }
            }
            catch (Exception)
            {
                return 6800;
            }
        }
    }
}
