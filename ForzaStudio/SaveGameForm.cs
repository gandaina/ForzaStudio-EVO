namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Drawing;
    using System.Globalization;
    using System.IO;
    using System.Windows.Forms;

    // Tools > Savegame Editor (user 2026-12-08: "aggiungi un savegame editor, da fm2 a fh2"): the career savegame of
    // FM2, FM3, FM4, FH1 and FH2 in a Xenia profile (SaveGame). Credits; the game's cars on the left (its gamedb.slt,
    // from the game folder of Tools > Settings > Folders), the career garage on the right: add a stock car, move a car
    // to another slot (or swap two), remove one. Every write asks first, backs up the files it changes into
    // <profile>\Backup-Forza-Editor\<game>\<time> and reads them back. Xenia open = asked first (XeniaGuard).
    // Keys: F5 reload, Insert add, Delete remove, Ctrl+M move.
    public sealed class SaveGameForm : Form
    {
        private readonly ComboBox gameBox;
        private readonly ComboBox profileBox;
        private readonly TextBox creditsBox;
        private readonly Button saveCredits;
        private readonly TextBox filterBox;
        private readonly Label catalogLabel;
        private readonly ListView catalogList;
        private readonly Button add;
        private readonly Label garageLabel;
        private readonly ListView garageList;
        private readonly Button move;
        private readonly Button remove;
        private readonly Label status;

        private SaveGame save;
        private long? credits;
        private bool hasGarage;
        private string catalogPath;
        private readonly SortedDictionary<long, string> models = new SortedDictionary<long, string>();
        private List<SaveGame.Car> owned = new List<SaveGame.Car>();

        public SaveGameForm()
            : this(null)
        {
        }

        // game: FM2, FM3, FM4, FH1, FH2; null = the last one used.
        public SaveGameForm(string game)
        {
            this.AutoScaleMode = AutoScaleMode.None;
            this.Text = "Savegame Editor";
            this.ClientSize = new Size(980, 660);
            this.MinimumSize = new Size(820, 520);
            this.StartPosition = FormStartPosition.CenterParent;
            this.ShowInTaskbar = false;
            this.KeyPreview = true;

            Label gameLabel = new Label();
            gameLabel.Text = "Game:";
            gameLabel.SetBounds(10, 14, 44, 20);
            this.gameBox = new ComboBox();
            this.gameBox.DropDownStyle = ComboBoxStyle.DropDownList;
            this.gameBox.Items.AddRange(SaveGame.Games);
            this.gameBox.SetBounds(56, 10, 70, 24);

            Label profileLabel = new Label();
            profileLabel.Text = "Xenia profile:";
            profileLabel.SetBounds(140, 14, 84, 20);
            this.profileBox = new ComboBox();
            this.profileBox.DropDownStyle = ComboBoxStyle.DropDownList;
            this.profileBox.SetBounds(226, 10, 360, 24);
            this.profileBox.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            Button browse = new Button();
            browse.Text = "Folder...";
            browse.SetBounds(596, 8, 90, 28);
            browse.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            browse.Click += delegate { this.BrowseProfile(); };
            Button reload = new Button();
            reload.Text = "Reload (F5)";
            reload.SetBounds(696, 8, 120, 28);
            reload.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            reload.Click += delegate { this.Reload(); };
            Button backups = new Button();
            backups.Text = "Open Backups";
            backups.SetBounds(826, 8, 144, 28);
            backups.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            backups.Click += delegate { this.OpenBackups(); };

            Label creditsLabel = new Label();
            creditsLabel.Text = "CREDITS";
            creditsLabel.Font = ForzaTheme.Bold;
            creditsLabel.ForeColor = ForzaTheme.TextDim;
            creditsLabel.SetBounds(10, 54, 70, 20);
            this.creditsBox = new TextBox();
            this.creditsBox.SetBounds(84, 50, 140, 24);
            this.saveCredits = new Button();
            this.saveCredits.Text = "Save Credits";
            this.saveCredits.SetBounds(234, 48, 120, 28);
            this.saveCredits.Click += delegate { this.Run(this.ChangeCredits); };

            this.catalogLabel = new Label();
            this.catalogLabel.Font = ForzaTheme.Bold;
            this.catalogLabel.ForeColor = ForzaTheme.TextDim;
            this.catalogLabel.AutoEllipsis = true;
            this.catalogLabel.SetBounds(10, 94, 250, 20);
            this.filterBox = new TextBox();
            this.filterBox.SetBounds(264, 90, 200, 24);
            this.filterBox.TextChanged += delegate { this.Filter(); };
            this.catalogList = new ListView();
            this.catalogList.View = View.Details;
            this.catalogList.FullRowSelect = true;
            this.catalogList.MultiSelect = false;
            this.catalogList.HideSelection = false;
            this.catalogList.Columns.Add("Id", 60);
            this.catalogList.Columns.Add("Car", 370);
            this.catalogList.SetBounds(10, 120, 454, 452);
            this.catalogList.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left;
            this.catalogList.SelectedIndexChanged += delegate { this.UpdateButtons(); };
            this.catalogList.DoubleClick += delegate { this.Run(this.Add); };
            this.add = new Button();
            this.add.Text = "Add to Garage (Ins)";
            this.add.SetBounds(10, 580, 180, 30);
            this.add.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            this.add.Click += delegate { this.Run(this.Add); };

            this.garageLabel = new Label();
            this.garageLabel.Font = ForzaTheme.Bold;
            this.garageLabel.ForeColor = ForzaTheme.TextDim;
            this.garageLabel.SetBounds(480, 94, 300, 20);
            this.garageList = new ListView();
            this.garageList.View = View.Details;
            this.garageList.FullRowSelect = true;
            this.garageList.MultiSelect = false;
            this.garageList.HideSelection = false;
            this.garageList.Columns.Add("Slot", 50);
            this.garageList.Columns.Add("Id", 60);
            this.garageList.Columns.Add("Car", 360);
            this.garageList.SetBounds(480, 120, 490, 452);
            this.garageList.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            this.garageList.SelectedIndexChanged += delegate { this.UpdateButtons(); };
            this.move = new Button();
            this.move.Text = "Move Slot... (Ctrl+M)";
            this.move.SetBounds(480, 580, 180, 30);
            this.move.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            this.move.Click += delegate { this.Run(this.MoveCar); };
            this.remove = new Button();
            this.remove.Text = "Remove (Del)";
            this.remove.SetBounds(670, 580, 140, 30);
            this.remove.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            this.remove.Click += delegate { this.Run(this.RemoveCar); };

            this.status = new Label();
            this.status.AutoEllipsis = true;
            this.status.SetBounds(10, 624, 960, 26);
            this.status.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;

            this.Controls.AddRange(new Control[]
            {
                gameLabel, this.gameBox, profileLabel, this.profileBox, browse, reload, backups,
                creditsLabel, this.creditsBox, this.saveCredits,
                this.catalogLabel, this.filterBox, this.catalogList, this.add,
                this.garageLabel, this.garageList, this.move, this.remove, this.status,
            });
            ForzaTheme.Apply(this);

            this.FillProfiles(AppSettings.Get("SaveGame.Profile", ""));
            string start = game ?? AppSettings.Get("SaveGame.Game", "FM4");
            this.gameBox.SelectedItem = Array.IndexOf(SaveGame.Games, start) >= 0 ? start : "FM4";
            this.gameBox.SelectedIndexChanged += delegate { this.Reload(); };
            this.profileBox.SelectedIndexChanged += delegate { this.Reload(); };
            this.Load += delegate { this.Reload(); };
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            bool typing = this.ActiveControl is TextBox;
            switch (keyData)
            {
                case Keys.F5:
                    this.Reload();
                    return true;
                case Keys.Insert:
                    if (this.add.Enabled)
                    {
                        this.Run(this.Add);
                    }
                    return true;
                case Keys.Delete:
                    if (!typing && this.remove.Enabled)
                    {
                        this.Run(this.RemoveCar);
                        return true;
                    }
                    break;
                case Keys.Control | Keys.M:
                    if (this.move.Enabled)
                    {
                        this.Run(this.MoveCar);
                    }
                    return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private string Game
        {
            get { return (this.gameBox.SelectedItem as string) ?? "FM4"; }
        }

        private string Profile
        {
            get { return this.profileBox.SelectedItem as string; }
        }

        // The profile folders next to the Xenia content folder of Tools > Settings (CarPort.Xenia), plus the one chosen.
        private void FillProfiles(string chosen)
        {
            List<string> list = SaveGame.Profiles(AppSettings.Get("CarPort.Xenia", ""));
            if (!string.IsNullOrEmpty(chosen) && Directory.Exists(chosen) && !list.Exists(delegate(string p) { return string.Equals(p, chosen, StringComparison.OrdinalIgnoreCase); }))
            {
                list.Add(chosen);
            }
            this.profileBox.Items.Clear();
            foreach (string p in list)
            {
                this.profileBox.Items.Add(p);
            }
            string pick = list.Find(delegate(string p) { return string.Equals(p, chosen, StringComparison.OrdinalIgnoreCase); });
            if (pick == null && list.Count > 0)
            {
                pick = list[0];
            }
            this.profileBox.SelectedItem = pick;
        }

        private void BrowseProfile()
        {
            using (FolderBrowserDialog dialog = new FolderBrowserDialog())
            {
                dialog.Description = "Xenia's profile folder (content\\<16 hex digits>, e.g. E0300000446B4F63)";
                dialog.SelectedPath = this.Profile ?? "";
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }
                string path = dialog.SelectedPath.TrimEnd('\\');
                if (SaveContainer.Hex(Path.GetFileName(path)) == null || Path.GetFileName(path).Length != 16)
                {
                    MessageBox.Show(this, "Pick the profile folder itself: its name is 16 hex digits (content\\E0300000446B4F63).", this.Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                this.FillProfiles(path);
                this.Reload();
            }
        }

        // The game's database: the game folder of Tools > Settings > Folders.
        private static string CatalogPath(string game)
        {
            ForzaGame which;
            switch (game)
            {
                case "FM2": which = ForzaGame.Motorsport2; break;
                case "FM3": which = ForzaGame.Motorsport3; break;
                case "FM4": which = ForzaGame.Motorsport4; break;
                case "FH1": which = ForzaGame.Horizon1; break;
                default: which = ForzaGame.Horizon2; break;
            }
            string folder = GameInfo.ConfiguredFolder(which);
            if (folder == null)
            {
                return null;
            }
            string path = Path.Combine(Path.Combine(Path.Combine(folder, "Media"), "db"), "gamedb.slt");
            return File.Exists(path) ? path : null;
        }

        private void Reload()
        {
            AppSettings.Set("SaveGame.Game", this.Game);
            if (this.Profile != null)
            {
                AppSettings.Set("SaveGame.Profile", this.Profile);
            }
            this.save = (this.Profile == null) ? null : new SaveGame(this.Profile, this.Game);
            this.credits = null;
            this.hasGarage = false;
            this.owned = new List<SaveGame.Car>();
            this.models.Clear();
            List<string> problems = new List<string>();
            if (this.save == null)
            {
                problems.Add("No Xenia profile: set the Xenia content folder in Tools > Settings > Folders, or pick the profile with Folder...");
            }
            else
            {
                try
                {
                    this.credits = this.save.Credits();
                }
                catch (Exception e)
                {
                    problems.Add("Credits: " + e.Message);
                }
                try
                {
                    this.owned = this.save.Cars();
                    this.hasGarage = true;
                }
                catch (Exception e)
                {
                    problems.Add("Garage: " + e.Message);
                }
            }
            this.catalogPath = CatalogPath(this.Game);
            if (this.catalogPath == null)
            {
                problems.Add("Catalogue: set the " + this.Game + " game folder in Tools > Settings > Folders.");
                this.catalogLabel.Text = "CARS OF THE GAME";
            }
            else
            {
                try
                {
                    using (SqliteDatabase db = SqliteDatabase.FromBytes(File.ReadAllBytes(this.catalogPath)))
                    {
                        foreach (object[] row in db.Query("SELECT Id, MediaName FROM Data_Car ORDER BY Id").Rows)
                        {
                            this.models[Convert.ToInt64(row[0])] = Convert.ToString(row[1], CultureInfo.InvariantCulture);
                        }
                    }
                    this.catalogLabel.Text = "CARS OF " + Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(this.catalogPath)))).ToUpperInvariant();
                }
                catch (Exception e)
                {
                    problems.Add("Catalogue: " + e.Message);
                }
            }
            this.creditsBox.Text = this.credits.HasValue ? this.credits.Value.ToString(CultureInfo.InvariantCulture) : "";
            this.saveCredits.Enabled = this.credits.HasValue;
            this.FillGarage(null);
            this.Filter();
            this.status.Text = (problems.Count > 0) ? string.Join("   ", problems.ToArray()) : "Ready. Close the game in Xenia before saving.";
        }

        private string Model(long id)
        {
            string name;
            return this.models.TryGetValue(id, out name) ? name : "-";
        }

        private void FillGarage(long? select)
        {
            this.garageList.BeginUpdate();
            this.garageList.Items.Clear();
            foreach (SaveGame.Car car in this.owned)
            {
                ListViewItem item = new ListViewItem(car.Slot.ToString(CultureInfo.InvariantCulture));
                item.SubItems.Add(car.CarId.ToString(CultureInfo.InvariantCulture));
                item.SubItems.Add(this.Model(car.CarId));
                item.Tag = car;
                this.garageList.Items.Add(item);
                if (select.HasValue && car.Slot == select.Value)
                {
                    item.Selected = true;
                    item.EnsureVisible();
                }
            }
            this.garageList.EndUpdate();
            this.garageLabel.Text = "CAREER GARAGE · " + this.owned.Count.ToString(CultureInfo.InvariantCulture) + " CARS";
        }

        private void Filter()
        {
            string query = this.filterBox.Text.Trim();
            this.catalogList.BeginUpdate();
            this.catalogList.Items.Clear();
            ListViewItem exact = null;
            foreach (KeyValuePair<long, string> model in this.models)
            {
                string id = model.Key.ToString(CultureInfo.InvariantCulture);
                if (query.Length > 0 && id.IndexOf(query, StringComparison.Ordinal) < 0 && (model.Value ?? "").IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }
                ListViewItem item = new ListViewItem(id);
                item.SubItems.Add(model.Value ?? "");
                item.Tag = model.Key;
                if (this.owned.Exists(delegate(SaveGame.Car c) { return c.CarId == model.Key; }))
                {
                    item.ForeColor = ForzaTheme.TextDim;    // already in the garage
                }
                this.catalogList.Items.Add(item);
                if (id == query)
                {
                    exact = item;
                }
            }
            if (exact == null && this.catalogList.Items.Count == 1)
            {
                exact = this.catalogList.Items[0];
            }
            if (exact != null)
            {
                exact.Selected = true;
                exact.EnsureVisible();
            }
            this.catalogList.EndUpdate();
            this.UpdateButtons();
        }

        private void UpdateButtons()
        {
            long? id = this.SelectedCatalog();
            this.add.Enabled = this.hasGarage && this.catalogPath != null && id.HasValue && !this.owned.Exists(delegate(SaveGame.Car c) { return c.CarId == id.Value; });
            bool car = this.garageList.SelectedItems.Count > 0;
            this.move.Enabled = car;
            this.remove.Enabled = car;
        }

        private long? SelectedCatalog()
        {
            return (this.catalogList.SelectedItems.Count == 0) ? (long?) null : (long) this.catalogList.SelectedItems[0].Tag;
        }

        private SaveGame.Car SelectedGarage()
        {
            return (this.garageList.SelectedItems.Count == 0) ? null : (SaveGame.Car) this.garageList.SelectedItems[0].Tag;
        }

        private void Run(Action action)
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                MessageBox.Show(this, e.Message, this.Text + " (" + this.Game + ")", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private bool XeniaClosed()
        {
            return XeniaGuard.Confirm(this, this.Text, "this profile's " + this.Game + " savegame");
        }

        private void ChangeCredits()
        {
            long value;
            string text = this.creditsBox.Text.Trim().Replace(".", "").Replace(",", "").Replace(" ", "");
            SaveGame.Require(long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value), "Type the balance as a number.");
            if (!this.XeniaClosed())
            {
                return;
            }
            string backup = this.save.SetCredits(value, this.credits.Value);
            this.Reload();
            this.status.Text = (backup == null) ? "The balance is already " + value.ToString("N0", CultureInfo.InvariantCulture) + "."
                : "Credits saved and checked. Backup: " + backup;
        }

        private void Add()
        {
            long? id = this.SelectedCatalog();
            if (!id.HasValue || !this.add.Enabled)
            {
                return;
            }
            if (MessageBox.Show(this, "Add " + this.Model(id.Value) + " (Id " + id.Value.ToString(CultureInfo.InvariantCulture) + ") to the " + this.Game + " career garage?\n\nThe garage is backed up first.",
                this.Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes || !this.XeniaClosed())
            {
                return;
            }
            string backup;
            long slot = this.save.Add(this.catalogPath, id.Value, out backup);
            this.Reload();
            this.FillGarage(slot);
            this.status.Text = "Car " + id.Value.ToString(CultureInfo.InvariantCulture) + " added in slot " + slot.ToString(CultureInfo.InvariantCulture) + ". Backup: " + backup;
        }

        private void RemoveCar()
        {
            SaveGame.Car car = this.SelectedGarage();
            if (car == null)
            {
                return;
            }
            if (MessageBox.Show(this, "Remove " + this.Model(car.CarId) + " (Id " + car.CarId.ToString(CultureInfo.InvariantCulture) + ") from slot " + car.Slot.ToString(CultureInfo.InvariantCulture) + "?\n\nThe garage is backed up first.",
                this.Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes || !this.XeniaClosed())
            {
                return;
            }
            string backup = this.save.Remove(car.Slot, car.CarId);
            this.Reload();
            this.status.Text = "Car " + car.CarId.ToString(CultureInfo.InvariantCulture) + " removed from slot " + car.Slot.ToString(CultureInfo.InvariantCulture) + ". Backup: " + backup;
        }

        private void MoveCar()
        {
            SaveGame.Car car = this.SelectedGarage();
            if (car == null)
            {
                return;
            }
            long free = 1;
            while (this.owned.Exists(delegate(SaveGame.Car c) { return c.Slot == free; }))
            {
                free++;
            }
            long target;
            if (!AskSlot(this, this.Model(car.CarId) + " · Id " + car.CarId.ToString(CultureInfo.InvariantCulture) + " · slot " + car.Slot.ToString(CultureInfo.InvariantCulture) + "\n\nTarget slot:", free, out target) || target == car.Slot)
            {
                return;
            }
            SaveGame.Car other = this.owned.Find(delegate(SaveGame.Car c) { return c.Slot == target; });
            string prompt = (other == null)
                ? "Move " + this.Model(car.CarId) + " from slot " + car.Slot.ToString(CultureInfo.InvariantCulture) + " to the empty slot " + target.ToString(CultureInfo.InvariantCulture) + "?"
                : "Swap " + this.Model(car.CarId) + " (slot " + car.Slot.ToString(CultureInfo.InvariantCulture) + ") with " + this.Model(other.CarId) + " (slot " + target.ToString(CultureInfo.InvariantCulture) + ")?";
            if (MessageBox.Show(this, prompt + "\n\nThe garage, the profile and the car's thumbnail and livery files are backed up first.", this.Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes || !this.XeniaClosed())
            {
                return;
            }
            string backup = this.save.Move(car.Slot, car.CarId, target, (other == null) ? (long?) null : other.CarId);
            this.Reload();
            this.FillGarage(target);
            this.status.Text = "Car " + car.CarId.ToString(CultureInfo.InvariantCulture) + " in slot " + target.ToString(CultureInfo.InvariantCulture) + ". Backup: " + backup;
        }

        private static bool AskSlot(IWin32Window owner, string prompt, long initial, out long value)
        {
            value = 0;
            using (Form form = new Form())
            {
                form.Text = "Move Slot";
                form.AutoScaleMode = AutoScaleMode.None;
                form.ClientSize = new Size(380, 150);
                form.FormBorderStyle = FormBorderStyle.FixedDialog;
                form.StartPosition = FormStartPosition.CenterParent;
                form.MinimizeBox = false;
                form.MaximizeBox = false;
                form.ShowInTaskbar = false;
                Label label = new Label();
                label.Text = prompt;
                label.SetBounds(12, 10, 356, 60);
                NumericUpDown number = new NumericUpDown();
                number.Minimum = 1;
                number.Maximum = int.MaxValue - 1;
                number.Value = Math.Min(Math.Max(initial, 1), int.MaxValue - 1);
                number.SetBounds(12, 76, 120, 24);
                Button ok = new Button();
                ok.Text = "OK";
                ok.DialogResult = DialogResult.OK;
                ok.SetBounds(192, 110, 84, 28);
                Button cancel = new Button();
                cancel.Text = "Cancel";
                cancel.DialogResult = DialogResult.Cancel;
                cancel.SetBounds(284, 110, 84, 28);
                form.AcceptButton = ok;
                form.CancelButton = cancel;
                form.Controls.AddRange(new Control[] { label, number, ok, cancel });
                ForzaTheme.Apply(form);
                if (form.ShowDialog(owner) != DialogResult.OK)
                {
                    return false;
                }
                value = (long) number.Value;
                return true;
            }
        }

        private void OpenBackups()
        {
            if (this.save == null || !Directory.Exists(this.save.BackupRoot))
            {
                MessageBox.Show(this, "The backups appear here after the first save from this editor:\n" + ((this.save == null) ? "<profile>\\Backup-Forza-Editor\\" + this.Game : this.save.BackupRoot), this.Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            Process.Start("explorer.exe", "\"" + this.save.BackupRoot + "\"");
        }
    }
}
