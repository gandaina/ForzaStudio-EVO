namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Drawing;
    using System.Globalization;
    using System.IO;
    using System.Threading;
    using System.Windows.Forms;

    // Tools > Savegame Editor (user 2026-12-08: "aggiungi un savegame editor, da fm2 a fh2"; 2026-12-24: "deve diventare più
    // completo possibile"): the career savegame of FM2, FM3, FM4, FH1 and FH2 in a Xenia profile (SaveGame).
    //   CAREER      credits, level and experience, the car in use
    //   GARAGE      the cars the game has (SaveCatalog: game folder, title update, installed packages) and those owned
    //   CHECKS      what is wrong in the save; Repair takes out the cars the game no longer has
    //   ALL FIELDS  every value of the profile's first block
    //   BACKUPS     the copies made before each write, and Restore
    //   PHOTOS      the photos the game saved, read only: preview and Export as JPEG (SavePhotos.cs)
    // Every write asks first, backs up the files it changes into <profile>\Backup-Forza-Editor\<game>\<time> and reads them
    // back. Xenia open = asked first (XeniaGuard).
    // Keys: F5 reload, Insert add, Delete remove, Ctrl+M move, Ctrl+D drive, Ctrl+S save (Career, All fields).
    public sealed class SaveGameForm : Form
    {
        private readonly ComboBox gameBox = new ComboBox();
        private readonly ComboBox profileBox = new ComboBox();
        private readonly ComboBox folderBox = new ComboBox();
        private readonly Label banner = new Label();
        private readonly Button repair = new Button();
        private readonly TabControl tabs = new TabControl();
        private readonly Label status = new Label();

        private readonly NumericUpDown creditsBox = new NumericUpDown();
        private readonly NumericUpDown levelBox = new NumericUpDown();
        private readonly NumericUpDown xpBox = new NumericUpDown();
        private readonly Label xpLabel = new Label();
        private readonly Label levelHint = new Label();
        private readonly ComboBox carBox = new ComboBox();
        private readonly CheckBox rewarded = new CheckBox();
        private readonly Button saveCareer = new Button();

        private readonly Label catalogLabel = new Label();
        private readonly TextBox filterBox = new TextBox();
        private readonly ListView catalogList = new ListView();
        private readonly Button add = new Button();
        private readonly Label garageLabel = new Label();
        private readonly ListView garageList = new ListView();
        private readonly Button drive = new Button();
        private readonly Button move = new Button();
        private readonly Button remove = new Button();

        private readonly ListView checkList = new ListView();
        private readonly TextBox fieldFilter = new TextBox();
        private readonly ListView fieldList = new ListView();
        private readonly TextBox fieldValue = new TextBox();
        private readonly Button setField = new Button();
        private readonly Button saveFields = new Button();
        private readonly ListView backupList = new ListView();
        private readonly Button restore = new Button();

        private SaveGame save;
        private SavePhotosTab photos;        // Photos page (SavePhotos.cs)
        private SaveGame.Career career;
        private bool hasGarage;
        private SaveCatalog catalog;
        private string catalogKey = "";
        private int loading;                 // a newer Reload makes an older catalogue load useless
        private bool filling;
        private string problems = "";
        private List<SaveGame.Car> owned = new List<SaveGame.Car>();
        private readonly Dictionary<string, string> edits = new Dictionary<string, string>();

        private sealed class CarItem
        {
            public SaveGame.Car Car;
            public string Text;

            public override string ToString()
            {
                return this.Text;
            }
        }

        public SaveGameForm()
            : this(null)
        {
        }

        // game: FM2, FM3, FM4, FH1, FH2; null = the last one used.
        public SaveGameForm(string game)
        {
            this.AutoScaleMode = AutoScaleMode.None;
            this.Text = "Savegame Editor";
            this.ClientSize = new Size(1080, 700);
            this.MinimumSize = new Size(1044, 560);
            this.StartPosition = FormStartPosition.CenterParent;
            this.ShowInTaskbar = false;
            this.KeyPreview = true;

            this.gameBox.DropDownStyle = ComboBoxStyle.DropDownList;
            this.gameBox.Items.AddRange(SaveGame.Games);
            this.gameBox.SetBounds(56, 10, 70, 24);
            this.profileBox.DropDownStyle = ComboBoxStyle.DropDownList;
            this.profileBox.SetBounds(226, 10, 600, 24);
            this.profileBox.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            Button browse = MakeButton("Folder...", 836, 8, 100, delegate { this.BrowseProfile(); });
            browse.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            Button reload = MakeButton("Reload (F5)", 946, 8, 124, delegate { this.Reload(true); });
            reload.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            this.folderBox.DropDownStyle = ComboBoxStyle.DropDownList;
            this.folderBox.SetBounds(226, 42, 600, 24);
            this.folderBox.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            Button browseGame = MakeButton("Folder...", 836, 40, 100, delegate { this.BrowseGame(); });
            browseGame.Anchor = AnchorStyles.Top | AnchorStyles.Right;

            this.banner.Font = ForzaTheme.Bold;
            this.banner.AutoEllipsis = true;
            this.banner.TextAlign = ContentAlignment.MiddleLeft;
            this.banner.SetBounds(10, 76, 926, 28);
            this.banner.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            Setup(this.repair, "Repair...", 946, 76, 124, delegate { this.Run(this.Repair); });
            this.repair.Anchor = AnchorStyles.Top | AnchorStyles.Right;

            Panel body = new Panel();
            body.SetBounds(10, 112, 1060, 548);
            body.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            foreach (string name in new string[] { "Career", "Garage", "Checks", "All fields", "Backups", "Photos" })
            {
                TabPage page = new TabPage(name);
                page.Size = new Size(1052, 510);     // the anchors below count from this size
                this.tabs.TabPages.Add(page);
            }
            this.BuildCareer(this.tabs.TabPages[0]);
            this.BuildGarage(this.tabs.TabPages[1]);
            this.BuildChecks(this.tabs.TabPages[2]);
            this.BuildFields(this.tabs.TabPages[3]);
            this.BuildBackups(this.tabs.TabPages[4]);
            this.photos = new SavePhotosTab(this.tabs.TabPages[5]);
            body.Controls.Add(TabHost(this.tabs));

            this.status.AutoEllipsis = true;
            this.status.SetBounds(10, 668, 1060, 24);
            this.status.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;

            this.Controls.AddRange(new Control[]
            {
                MakeLabel("Game:", 10, 14, 44), this.gameBox, MakeLabel("Xenia profile:", 140, 14, 84), this.profileBox, browse, reload,
                MakeLabel("Game folder:", 140, 46, 84), this.folderBox, browseGame, this.banner, this.repair, body, this.status,
            });
            ForzaTheme.Apply(this);

            this.FillProfiles(AppSettings.Get("SaveGame.Profile", ""));
            string start = game ?? AppSettings.Get("SaveGame.Game", "FM4");
            this.gameBox.SelectedItem = Array.IndexOf(SaveGame.Games, start) >= 0 ? start : "FM4";
            this.FillFolders(null);
            this.gameBox.SelectedIndexChanged += delegate { this.FillFolders(null); this.Reload(false); };
            this.profileBox.SelectedIndexChanged += delegate { this.Reload(false); };
            this.folderBox.SelectedIndexChanged += delegate
            {
                if (!this.filling)
                {
                    AppSettings.Set("SaveGame.Folder." + this.Game, this.GameFolder ?? "");
                    this.Reload(false);
                }
            };
            this.Load += delegate { this.Reload(false); };
            this.FormClosed += delegate
            {
                this.loading++;
                this.DropCatalog();
            };
        }

        // ---- building ----

        // The game-style strip over the tabs, whose border is hidden past the edges. A UserControl: ScreenFit gives scroll
        // bars to a Panel whose children reach past it.
        private static Control TabHost(TabControl tabs)
        {
            UserControl host = new UserControl();
            host.Dock = DockStyle.Fill;
            ForzaTabStrip strip = new ForzaTabStrip(tabs);
            strip.Dock = DockStyle.None;
            host.Resize += delegate
            {
                strip.Bounds = new Rectangle(0, 0, host.Width, strip.Height);
                tabs.Bounds = new Rectangle(-4, strip.Height - 4, host.Width + 8, host.Height - strip.Height + 8);
            };
            host.Controls.Add(tabs);
            host.Controls.Add(strip);
            strip.BringToFront();
            return host;
        }

        private static void Setup(Button button, string text, int x, int y, int width, EventHandler click)
        {
            button.Text = text;
            button.SetBounds(x, y, width, 28);
            button.Click += click;
        }

        private static Button MakeButton(string text, int x, int y, int width, EventHandler click)
        {
            Button button = new Button();
            Setup(button, text, x, y, width, click);
            return button;
        }

        private static Label MakeLabel(string text, int x, int y, int width)
        {
            Label label = new Label();
            label.Text = text;
            label.SetBounds(x, y, width, 20);
            return label;
        }

        private static void SetupList(ListView list, bool many, params object[] columns)
        {
            list.View = View.Details;
            list.FullRowSelect = true;
            list.MultiSelect = many;
            list.HideSelection = false;
            for (int i = 0; i < columns.Length; i += 2)
            {
                list.Columns.Add((string) columns[i], (int) columns[i + 1]);
            }
        }

        private const AnchorStyles All = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        private const AnchorStyles BottomLeft = AnchorStyles.Bottom | AnchorStyles.Left;

        private static void SetupNumber(NumericUpDown box, int y, decimal top)
        {
            box.Maximum = top;
            box.ThousandsSeparator = true;
            box.SetBounds(180, y, 180, 24);
            box.BackColor = ForzaTheme.Surface;
            box.ForeColor = ForzaTheme.Text;
        }

        private void BuildCareer(TabPage page)
        {
            SetupNumber(this.creditsBox, 24, 999999999);
            SetupNumber(this.levelBox, 64, 9999);
            SetupNumber(this.xpBox, 104, uint.MaxValue);
            this.levelBox.ValueChanged += delegate { this.LevelChanged(); };
            this.xpBox.ValueChanged += delegate { this.PointsChanged(); };
            this.xpLabel.Text = "Experience:";
            this.xpLabel.SetBounds(20, 108, 150, 20);
            this.levelHint.ForeColor = ForzaTheme.TextDim;
            this.levelHint.SetBounds(376, 68, 640, 20);
            this.carBox.DropDownStyle = ComboBoxStyle.DropDownList;
            this.carBox.SetBounds(180, 144, 520, 24);
            this.rewarded.Text = "Mark the gift cars up to this level as already given";
            this.rewarded.SetBounds(180, 182, 520, 24);
            Setup(this.saveCareer, "Save Career (Ctrl+S)", 180, 224, 180, delegate { this.Run(this.ChangeCareer); });
            page.Controls.AddRange(new Control[]
            {
                MakeLabel("Credits:", 20, 28, 150), this.creditsBox, MakeLabel("Driver level:", 20, 68, 150), this.levelBox, this.levelHint,
                this.xpLabel, this.xpBox, MakeLabel("Car in use:", 20, 148, 150), this.carBox, this.rewarded, this.saveCareer,
            });
        }

        private void BuildGarage(TabPage page)
        {
            this.catalogLabel.Font = this.garageLabel.Font = ForzaTheme.Bold;
            this.catalogLabel.ForeColor = this.garageLabel.ForeColor = ForzaTheme.TextDim;
            this.catalogLabel.AutoEllipsis = true;
            this.catalogLabel.SetBounds(6, 12, 270, 20);
            this.filterBox.SetBounds(290, 10, 210, 24);
            this.filterBox.TextChanged += delegate { this.Filter(); };
            SetupList(this.catalogList, true, "Id", 56, "Car", 268, "From", 160);
            this.catalogList.SetBounds(6, 38, 494, 428);
            this.catalogList.Anchor = AnchorStyles.Top | BottomLeft;
            this.catalogList.SelectedIndexChanged += delegate { this.UpdateButtons(); };
            this.catalogList.DoubleClick += delegate { this.Run(this.Add); };
            Setup(this.add, "Add to Garage (Ins)", 6, 474, 170, delegate { this.Run(this.Add); });
            this.garageLabel.SetBounds(512, 12, 500, 20);
            SetupList(this.garageList, true, "Slot", 50, "Id", 56, "Car", 280, "From", 140);
            this.garageList.SetBounds(512, 38, 534, 428);
            this.garageList.Anchor = All;
            this.garageList.SelectedIndexChanged += delegate { this.UpdateButtons(); };
            this.garageList.DoubleClick += delegate { this.Run(this.Drive); };
            Setup(this.drive, "Drive This Car (Ctrl+D)", 512, 474, 180, delegate { this.Run(this.Drive); });
            Setup(this.move, "Move Slot... (Ctrl+M)", 700, 474, 166, delegate { this.Run(this.MoveCar); });
            Setup(this.remove, "Remove (Del)", 874, 474, 130, delegate { this.Run(this.RemoveCars); });
            foreach (Button button in new Button[] { this.add, this.drive, this.move, this.remove })
            {
                button.Anchor = BottomLeft;
            }
            page.Controls.AddRange(new Control[] { this.catalogLabel, this.filterBox, this.catalogList, this.add, this.garageLabel, this.garageList, this.drive, this.move, this.remove });
        }

        private void BuildChecks(TabPage page)
        {
            SetupList(this.checkList, false, "Kind", 90, "What", 900);
            this.checkList.SetBounds(6, 10, 1040, 492);
            this.checkList.Anchor = All;
            page.Controls.Add(this.checkList);
        }

        private void BuildFields(TabPage page)
        {
            this.fieldFilter.SetBounds(60, 10, 260, 24);
            this.fieldFilter.TextChanged += delegate { this.FillFields(); };
            SetupList(this.fieldList, false, "Field", 420, "Value", 220, "New value", 220, "Type", 120);
            this.fieldList.SetBounds(6, 38, 1040, 428);
            this.fieldList.Anchor = All;
            this.fieldList.SelectedIndexChanged += delegate { this.FieldSelected(); };
            this.fieldValue.SetBounds(60, 478, 260, 24);
            this.fieldValue.Anchor = BottomLeft;
            this.fieldValue.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    this.Run(this.SetField);
                }
            };
            Setup(this.setField, "Set (Enter)", 330, 474, 110, delegate { this.Run(this.SetField); });
            Setup(this.saveFields, "Save Fields (Ctrl+S)", 450, 474, 180, delegate { this.Run(this.ChangeFields); });
            this.setField.Anchor = this.saveFields.Anchor = BottomLeft;
            Label value = MakeLabel("Value:", 6, 480, 50);
            value.Anchor = BottomLeft;
            page.Controls.AddRange(new Control[] { MakeLabel("Filter:", 6, 12, 50), this.fieldFilter, this.fieldList, value, this.fieldValue, this.setField, this.saveFields });
        }

        private void BuildBackups(TabPage page)
        {
            SetupList(this.backupList, false, "When", 200, "Files", 700);
            this.backupList.SetBounds(6, 10, 1040, 456);
            this.backupList.Anchor = All;
            this.backupList.SelectedIndexChanged += delegate { this.UpdateButtons(); };
            Setup(this.restore, "Restore...", 6, 474, 120, delegate { this.Run(this.RestoreBackup); });
            Button open = MakeButton("Open Folder", 136, 474, 120, delegate { this.OpenBackups(); });
            this.restore.Anchor = open.Anchor = BottomLeft;
            page.Controls.AddRange(new Control[] { this.backupList, this.restore, open });
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            bool typing = this.ActiveControl is TextBoxBase || this.ActiveControl is UpDownBase;
            int tab = this.tabs.SelectedIndex;
            switch (keyData)
            {
                case Keys.F5:
                    this.Reload(true);
                    return true;
                case Keys.Control | Keys.S:
                    if (tab == 0 && this.saveCareer.Enabled)
                    {
                        this.Run(this.ChangeCareer);
                    }
                    else if (tab == 3 && this.saveFields.Enabled)
                    {
                        this.Run(this.ChangeFields);
                    }
                    return true;
                case Keys.Insert:
                case Keys.Control | Keys.M:
                case Keys.Control | Keys.D:
                case Keys.Delete:
                    Button button = (keyData == Keys.Insert) ? this.add : (keyData == Keys.Delete) ? this.remove : (keyData == (Keys.Control | Keys.M)) ? this.move : this.drive;
                    if (tab != 1 || (typing && keyData == Keys.Delete))
                    {
                        break;
                    }
                    if (button.Enabled)
                    {
                        button.PerformClick();
                    }
                    return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // ---- game, profile, folder ----

        private string Game
        {
            get { return (this.gameBox.SelectedItem as string) ?? "FM4"; }
        }

        private string Profile
        {
            get { return this.profileBox.SelectedItem as string; }
        }

        private string GameFolder
        {
            get { return this.folderBox.SelectedItem as string; }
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

        private List<string> Folders(string chosen)
        {
            ForzaGame which;
            switch (this.Game)
            {
                case "FM2": which = ForzaGame.Motorsport2; break;
                case "FM3": which = ForzaGame.Motorsport3; break;
                case "FM4": which = ForzaGame.Motorsport4; break;
                case "FH1": which = ForzaGame.Horizon1; break;
                default: which = ForzaGame.Horizon2; break;
            }
            return SaveCatalog.Folders(GameInfo.ConfiguredFolder(which), this.Game, chosen);
        }

        private void FillFolders(string chosen)
        {
            this.filling = true;
            string saved = chosen ?? AppSettings.Get("SaveGame.Folder." + this.Game, "");
            List<string> list = this.Folders(saved);
            this.folderBox.Items.Clear();
            foreach (string folder in list)
            {
                this.folderBox.Items.Add(folder);
            }
            string pick = list.Find(delegate(string f) { return string.Equals(f, saved, StringComparison.OrdinalIgnoreCase); });
            this.folderBox.SelectedItem = pick ?? (list.Count > 0 ? list[0] : null);
            this.filling = false;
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
                this.Reload(false);
            }
        }

        private void BrowseGame()
        {
            using (FolderBrowserDialog dialog = new FolderBrowserDialog())
            {
                dialog.Description = "The " + this.Game + " folder Xenia starts (it holds default.xex and Media)";
                dialog.SelectedPath = this.GameFolder ?? "";
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }
                string path = dialog.SelectedPath.TrimEnd('\\');
                if (!File.Exists(SaveCatalog.DatabaseOf(path)))
                {
                    MessageBox.Show(this, "No Media\\db\\gamedb.slt in this folder.", this.Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                AppSettings.Set("SaveGame.Folder." + this.Game, path);
                this.FillFolders(path);
                this.Reload(false);
            }
        }

        // ---- reading ----

        private void DropCatalog()
        {
            if (this.catalog != null)
            {
                this.catalog.Dispose();
                this.catalog = null;
            }
            this.catalogKey = "";
        }

        // again = the catalogue is read again too (packages installed or removed meanwhile).
        private void Reload(bool again)
        {
            AppSettings.Set("SaveGame.Game", this.Game);
            if (this.Profile != null)
            {
                AppSettings.Set("SaveGame.Profile", this.Profile);
            }
            this.save = (this.Profile == null) ? null : new SaveGame(this.Profile, this.Game);
            this.ReadSave();
            this.photos.Show(this.Profile, this.Game, again);
            string content = (this.Profile == null) ? null : Path.Combine(Path.GetDirectoryName(this.Profile), "0000000000000000");
            string folder = this.GameFolder;
            string key = this.Game + "|" + folder + "|" + content;
            if (!again && key == this.catalogKey && this.catalog != null)
            {
                this.Fill();
                return;
            }
            this.DropCatalog();
            int turn = ++this.loading;
            this.Fill();
            if (folder == null)
            {
                this.status.Text = "Set the " + this.Game + " game folder (Folder...) to see its cars and check the garage. " + this.problems;
                return;
            }
            string game = this.Game;
            List<string> others = this.Folders(folder);
            this.status.Text = "Reading the cars of " + Path.GetFileName(folder) + ", its packages and title update...";
            ThreadPool.QueueUserWorkItem(delegate
            {
                SaveCatalog loaded = null;
                string error = null;
                try
                {
                    loaded = SaveCatalog.Load(game, folder, content, others);
                }
                catch (Exception e)
                {
                    error = e.Message;
                }
                try
                {
                    this.BeginInvoke(new MethodInvoker(delegate
                    {
                        if (turn != this.loading)
                        {
                            if (loaded != null)
                            {
                                loaded.Dispose();
                            }
                            return;
                        }
                        this.catalog = loaded;
                        this.catalogKey = (loaded == null) ? "" : key;
                        this.Fill();
                        this.status.Text = (error != null) ? "Cars of the game: " + error
                            : (loaded.Notes.Count > 0) ? "Not read: " + string.Join("   ", loaded.Notes.ToArray()) : "Ready. Close the game in Xenia before saving. " + this.problems;
                    }));
                }
                catch (InvalidOperationException)     // the window was closed
                {
                    if (loaded != null)
                    {
                        loaded.Dispose();
                    }
                }
            });
        }

        private void ReadSave()
        {
            this.career = null;
            this.hasGarage = false;
            this.owned = new List<SaveGame.Car>();
            this.edits.Clear();
            List<string> wrong = new List<string>();
            if (this.save == null)
            {
                wrong.Add("No Xenia profile: set the Xenia content folder in Tools > Settings > Folders, or pick the profile with Folder...");
            }
            else
            {
                try
                {
                    this.career = this.save.ReadCareer();
                }
                catch (Exception e)
                {
                    wrong.Add("Profile: " + e.Message);
                }
                try
                {
                    this.owned = this.save.Cars();
                    this.hasGarage = true;
                }
                catch (Exception e)
                {
                    wrong.Add("Garage: " + e.Message);
                }
            }
            this.problems = string.Join("   ", wrong.ToArray());
        }

        // Reads the save again after a write, keeping the catalogue.
        private void After(string message, long? select)
        {
            this.ReadSave();
            this.Fill();
            if (select.HasValue)
            {
                this.FillGarage(select);
            }
            this.status.Text = message;
        }

        private void Fill()
        {
            this.FillCareer();
            this.FillGarage(null);
            this.Filter();
            this.FillChecks();
            this.FillFields();
            this.FillBackups();
            this.UpdateButtons();
        }

        private string Model(long id)
        {
            SaveCatalog.Entry car;
            return (this.catalog != null && this.catalog.Cars.TryGetValue(id, out car)) ? car.Name : (this.catalog == null) ? "Car " + id : "NOT INSTALLED";
        }

        // ---- career ----

        private void FillCareer()
        {
            this.filling = true;
            bool ok = this.career != null;
            bool levels = this.catalog != null && this.catalog.Levels.Count > 1;
            this.creditsBox.Enabled = this.levelBox.Enabled = this.xpBox.Enabled = this.carBox.Enabled = this.saveCareer.Enabled = ok;
            this.levelBox.Maximum = levels ? Math.Max(this.catalog.Levels.Count - 1, ok ? this.career.Level : 0) : 9999;
            this.creditsBox.Value = ok ? Math.Min(this.career.Credits, this.creditsBox.Maximum) : 0;
            this.levelBox.Value = ok ? Math.Min(this.career.Level, this.levelBox.Maximum) : 0;
            this.xpBox.Enabled = ok && this.career.Xp.HasValue;
            this.xpBox.Value = (ok && this.career.Xp.HasValue) ? this.career.Xp.Value : 0;
            this.xpLabel.Text = (this.Game == "FM2") ? "Career winnings:" : "Experience:";
            this.rewarded.Visible = ok && this.career.RewardedLevel.HasValue;
            this.rewarded.Checked = false;
            this.carBox.Items.Clear();
            foreach (SaveGame.Car car in this.owned)
            {
                CarItem item = new CarItem { Car = car, Text = "Slot " + car.Slot + "  ·  " + this.Model(car.CarId) };
                this.carBox.Items.Add(item);
                if (ok && car.Slot == this.career.Car)
                {
                    this.carBox.SelectedItem = item;
                }
            }
            this.filling = false;
            this.ShowLevelHint();
        }

        private void ShowLevelHint()
        {
            if (this.catalog == null || this.catalog.Levels.Count < 2)
            {
                this.levelHint.Text = "";
                return;
            }
            int level = (int) this.levelBox.Value;
            this.levelHint.Text = "0 to " + (this.catalog.Levels.Count - 1) + (level + 1 < this.catalog.Levels.Count ? ".  Next level at " + this.catalog.Levels[level + 1].ToString("N0", CultureInfo.InvariantCulture) : ".  Top level");
        }

        // Level and points go together: a new level takes its lowest points, unless the present ones already fit it.
        private void LevelChanged()
        {
            if (!this.filling && this.catalog != null && this.xpBox.Enabled && this.levelBox.Value < this.catalog.Levels.Count
                && this.catalog.LevelOf((long) this.xpBox.Value) != (long) this.levelBox.Value)
            {
                this.filling = true;
                this.xpBox.Value = this.catalog.Levels[(int) this.levelBox.Value];
                this.filling = false;
            }
            this.ShowLevelHint();
        }

        private void PointsChanged()
        {
            if (!this.filling && this.catalog != null && this.catalog.Levels.Count > 1)
            {
                this.filling = true;
                this.levelBox.Value = Math.Min(this.catalog.LevelOf((long) this.xpBox.Value), this.levelBox.Maximum);
                this.filling = false;
                this.ShowLevelHint();
            }
        }

        private static string Number(decimal value)
        {
            return value.ToString("0", CultureInfo.InvariantCulture);
        }

        private void ChangeCareer()
        {
            Dictionary<string, string> values = new Dictionary<string, string>();
            List<string> lines = new List<string>();
            if (this.creditsBox.Value != this.career.Credits)
            {
                values["Main/Credits"] = Number(this.creditsBox.Value);
                lines.Add("Credits: " + this.career.Credits.ToString("N0", CultureInfo.InvariantCulture) + " to " + this.creditsBox.Value.ToString("N0", CultureInfo.InvariantCulture));
            }
            if (this.levelBox.Value != this.career.Level)
            {
                values["Main/Level"] = Number(this.levelBox.Value);
                lines.Add("Level: " + this.career.Level + " to " + Number(this.levelBox.Value));
            }
            if (this.career.Xp.HasValue && this.xpBox.Value != this.career.Xp.Value)
            {
                values[(this.Game == "FM2") ? "Main/TotalWinnings" : "Main/XP"] = Number(this.xpBox.Value);
                lines.Add(this.xpLabel.Text + " " + this.career.Xp.Value.ToString("N0", CultureInfo.InvariantCulture) + " to " + this.xpBox.Value.ToString("N0", CultureInfo.InvariantCulture));
            }
            if (this.rewarded.Visible && this.rewarded.Checked && this.levelBox.Value != this.career.RewardedLevel.Value)
            {
                values["Main/LastRewardedLevel"] = Number(this.levelBox.Value);
                lines.Add("Gift cars: marked as given up to level " + Number(this.levelBox.Value));
            }
            CarItem car = this.carBox.SelectedItem as CarItem;
            if (car != null && car.Car.Slot != this.career.Car)
            {
                this.RequireInstalled(car.Car);
                values["Main/CareerCar"] = car.Car.Slot.ToString(CultureInfo.InvariantCulture);
                lines.Add("Car in use: " + car.Text);
            }
            if (values.Count == 0)
            {
                this.status.Text = "Nothing to save: the career is already like this.";
                return;
            }
            this.WriteProfile(values, lines);
        }

        private void WriteProfile(IDictionary<string, string> values, List<string> lines)
        {
            if (!this.Ask("Save these changes to the " + this.Game + " career?\n\n" + string.Join("\n", lines.ToArray()) + "\n\nThe profile is backed up first."))
            {
                return;
            }
            string backup = this.save.WriteFields(this.career, values);
            this.After((backup == null) ? "Nothing changed." : "Saved and checked. Backup: " + backup, null);
        }

        private void RequireInstalled(SaveGame.Car car)
        {
            SaveGame.Require(this.catalog == null || this.catalog.Cars.ContainsKey(car.CarId), "Car " + car.CarId + " is not installed: the game could not start with it.");
        }

        // ---- garage ----

        private void FillGarage(long? select)
        {
            this.garageList.BeginUpdate();
            this.garageList.Items.Clear();
            foreach (SaveGame.Car car in this.owned)
            {
                bool active = this.career != null && car.Slot == this.career.Car;
                SaveCatalog.Entry entry = null;
                bool missing = this.catalog != null && !this.catalog.Cars.TryGetValue(car.CarId, out entry);
                ListViewItem item = new ListViewItem(car.Slot.ToString(CultureInfo.InvariantCulture));
                item.SubItems.Add(car.CarId.ToString(CultureInfo.InvariantCulture));
                item.SubItems.Add(this.Model(car.CarId) + (active ? "  (in use)" : ""));
                item.SubItems.Add((entry != null) ? entry.Origin : missing ? "nowhere" : "");
                item.Tag = car;
                if (missing)
                {
                    item.ForeColor = ForzaTheme.Red;
                }
                else if (active)
                {
                    item.ForeColor = ForzaTheme.Green;
                }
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
            HashSet<long> have = new HashSet<long>();
            foreach (SaveGame.Car car in this.owned)
            {
                have.Add(car.CarId);
            }
            ListViewItem exact = null;
            if (this.catalog != null)
            {
                foreach (SaveCatalog.Entry car in this.catalog.Cars.Values)
                {
                    string id = car.Id.ToString(CultureInfo.InvariantCulture);
                    if (query.Length > 0 && (id + " " + car.Name + " " + car.Media + " " + car.Origin).IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        continue;
                    }
                    ListViewItem item = new ListViewItem(id);
                    item.SubItems.Add(car.Name);
                    item.SubItems.Add(car.Origin);
                    item.Tag = car.Id;
                    if (have.Contains(car.Id))
                    {
                        item.ForeColor = ForzaTheme.TextDim;    // already in the garage
                    }
                    this.catalogList.Items.Add(item);
                    if (id == query)
                    {
                        exact = item;
                    }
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
            this.catalogLabel.Text = (this.catalog == null) ? "CARS OF THE GAME" : "CARS OF THE GAME · " + this.catalog.Cars.Count.ToString(CultureInfo.InvariantCulture);
            this.UpdateButtons();
        }

        private void UpdateButtons()
        {
            int cars = this.garageList.SelectedItems.Count;
            this.add.Enabled = this.hasGarage && this.catalog != null && this.catalogList.SelectedItems.Count > 0;
            this.drive.Enabled = cars == 1 && this.career != null;
            this.move.Enabled = cars == 1 && this.career != null;
            this.remove.Enabled = cars > 0 && this.career != null;
            this.restore.Enabled = this.backupList.SelectedItems.Count == 1;
            this.setField.Enabled = this.fieldList.SelectedItems.Count == 1;
            this.saveFields.Enabled = this.edits.Count > 0;
        }

        private List<SaveGame.Car> SelectedCars()
        {
            List<SaveGame.Car> cars = new List<SaveGame.Car>();
            foreach (ListViewItem item in this.garageList.SelectedItems)
            {
                cars.Add((SaveGame.Car) item.Tag);
            }
            return cars;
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

        private bool Ask(string question)
        {
            return MessageBox.Show(this, question, this.Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes
                && XeniaGuard.Confirm(this, this.Text, "this profile's " + this.Game + " savegame");
        }

        private string Describe(SaveGame.Car car)
        {
            return "Slot " + car.Slot + ": " + this.Model(car.CarId) + " (Id " + car.CarId + ")";
        }

        // The first lines of a list, for a message box.
        private static string Lines(List<string> lines)
        {
            return (lines.Count <= 15) ? string.Join("\n", lines.ToArray()) : string.Join("\n", lines.GetRange(0, 14).ToArray()) + "\n... and " + (lines.Count - 14) + " more";
        }

        private void Add()
        {
            List<long> ids = new List<long>();
            List<string> lines = new List<string>();
            foreach (ListViewItem item in this.catalogList.SelectedItems)
            {
                long id = (long) item.Tag;
                ids.Add(id);
                lines.Add(this.Model(id) + " (Id " + id + ")" + (this.owned.Exists(delegate(SaveGame.Car c) { return c.CarId == id; }) ? ", already owned" : ""));
            }
            if (ids.Count == 0 || !this.add.Enabled || !this.Ask("Add to the " + this.Game + " career garage, as stock cars?\n\n" + Lines(lines) + "\n\nThe garage is backed up first."))
            {
                return;
            }
            string backup;
            List<long> slots = this.save.Add(this.catalog.Db, ids, true, out backup);
            this.After(ids.Count + (ids.Count == 1 ? " car" : " cars") + " added (slot " + slots[0] + (slots.Count > 1 ? " to " + slots[slots.Count - 1] : "") + "). Backup: " + backup, slots[0]);
        }

        private void Drive()
        {
            List<SaveGame.Car> cars = this.SelectedCars();
            if (cars.Count != 1 || this.career == null)
            {
                return;
            }
            if (cars[0].Slot == this.career.Car)
            {
                this.status.Text = "This car is already the one in use.";
                return;
            }
            this.RequireInstalled(cars[0]);
            Dictionary<string, string> values = new Dictionary<string, string>();
            values["Main/CareerCar"] = cars[0].Slot.ToString(CultureInfo.InvariantCulture);
            this.WriteProfile(values, new List<string> { "Car in use: " + this.Describe(cars[0]) });
        }

        private SaveGame.Car FirstInstalled(List<SaveGame.Car> except)
        {
            return this.owned.Find(delegate(SaveGame.Car c)
            {
                return !except.Exists(delegate(SaveGame.Car e) { return e.Slot == c.Slot; }) && (this.catalog == null || this.catalog.Cars.ContainsKey(c.CarId));
            });
        }

        private void RemoveCars()
        {
            this.TakeOut(this.SelectedCars(), "Remove from the " + this.Game + " career garage?");
        }

        // Removes the cars; when the one in use goes, the player gets the first installed car that stays.
        private void TakeOut(List<SaveGame.Car> cars, string question)
        {
            if (cars.Count == 0 || this.career == null)
            {
                return;
            }
            SaveGame.Car next = null;
            if (cars.Exists(delegate(SaveGame.Car c) { return c.Slot == this.career.Car; }) || !this.owned.Exists(delegate(SaveGame.Car c) { return c.Slot == this.career.Car; }))
            {
                next = this.FirstInstalled(cars);
                SaveGame.Require(next != null, "No installed car would be left to drive: add one first (Garage, Add to Garage).");
            }
            List<string> lines = cars.ConvertAll<string>(this.Describe);
            if (!this.Ask(question + "\n\n" + Lines(lines) + (next == null ? "" : "\n\nThe car in use becomes " + this.Describe(next) + ".") + "\n\nThe save is backed up first."))
            {
                return;
            }
            string backup = this.save.Remove(cars, (next == null) ? (long?) null : next.Slot);
            this.After(cars.Count + (cars.Count == 1 ? " car" : " cars") + " removed. Backup: " + backup, null);
        }

        private void MoveCar()
        {
            List<SaveGame.Car> cars = this.SelectedCars();
            if (cars.Count != 1)
            {
                return;
            }
            SaveGame.Car car = cars[0];
            long free = 1;
            while (this.owned.Exists(delegate(SaveGame.Car c) { return c.Slot == free; }))
            {
                free++;
            }
            long target;
            if (!AskSlot(this, this.Describe(car) + "\n\nTarget slot:", free, out target) || target == car.Slot)
            {
                return;
            }
            SaveGame.Car other = this.owned.Find(delegate(SaveGame.Car c) { return c.Slot == target; });
            if (!this.Ask(((other == null) ? "Move to the empty slot " + target + "?\n\n" + this.Describe(car) : "Swap these cars?\n\n" + this.Describe(car) + "\n" + this.Describe(other))
                + "\n\nThe garage, the profile and the car's thumbnail and livery files are backed up first."))
            {
                return;
            }
            string backup = this.save.Move(car.Slot, car.CarId, target, (other == null) ? (long?) null : other.CarId);
            this.After("Car " + car.CarId + " in slot " + target + ". Backup: " + backup, target);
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

        // ---- checks ----

        private List<SaveGame.Car> Missing()
        {
            return (this.catalog == null) ? new List<SaveGame.Car>() : this.owned.FindAll(delegate(SaveGame.Car c) { return !this.catalog.Cars.ContainsKey(c.CarId); });
        }

        private bool NoCarInUse
        {
            get { return this.career != null && this.hasGarage && !this.owned.Exists(delegate(SaveGame.Car c) { return c.Slot == this.career.Car; }); }
        }

        private void FillChecks()
        {
            this.checkList.Items.Clear();
            List<SaveGame.Finding> found = new List<SaveGame.Finding>();
            if (this.problems.Length > 0)
            {
                found.Add(new SaveGame.Finding { Serious = true, Text = this.problems });
            }
            if (this.career != null && this.hasGarage)
            {
                try
                {
                    found.AddRange(this.save.Check(this.career, this.catalog));
                }
                catch (Exception e)
                {
                    found.Add(new SaveGame.Finding { Serious = true, Text = e.Message });
                }
            }
            int serious = 0;
            foreach (SaveGame.Finding finding in found)
            {
                serious += finding.Serious ? 1 : 0;
                ListViewItem item = new ListViewItem(finding.Serious ? "Problem" : "Note");
                item.SubItems.Add(finding.Text);
                item.ForeColor = finding.Serious ? ForzaTheme.Red : ForzaTheme.Yellow;
                this.checkList.Items.Add(item);
            }
            this.repair.Enabled = this.career != null && (this.Missing().Count > 0 || this.NoCarInUse);
            if (serious > 0)
            {
                SaveGame.Finding first = found.Find(delegate(SaveGame.Finding f) { return f.Serious && f.Text.Contains("CAR IN USE"); }) ?? found.Find(delegate(SaveGame.Finding f) { return f.Serious; });
                this.banner.ForeColor = ForzaTheme.Red;
                this.banner.Text = first.Text + (serious > 1 ? "  (+" + (serious - 1) + ", see Checks)" : "");
            }
            else
            {
                this.banner.ForeColor = (this.catalog == null) ? ForzaTheme.TextDim : ForzaTheme.Green;
                this.banner.Text = (this.catalog == null) ? "Garage not checked yet." : "The save is fine: every car is installed." + (found.Count > 0 ? "  " + found.Count + " notes in Checks." : "");
                if (this.checkList.Items.Count == 0 && this.catalog != null)
                {
                    ListViewItem item = new ListViewItem("OK");
                    item.SubItems.Add("Signature, garage database, cars installed, car in use, level.");
                    item.ForeColor = ForzaTheme.Green;
                    this.checkList.Items.Add(item);
                }
            }
        }

        private void Repair()
        {
            List<SaveGame.Car> missing = this.Missing();
            if (missing.Count > 0)
            {
                this.TakeOut(missing, "Take out the cars that " + Path.GetFileName(this.catalog.Folder) + " does not have?\n(To keep them, install their package again instead.)"
                    + (this.catalog.Notes.Count > 0 ? "\n\nCAREFUL: some packages could not be read, these cars may be in them:\n" + Lines(this.catalog.Notes) : ""));
                return;
            }
            if (this.NoCarInUse)
            {
                SaveGame.Car next = this.FirstInstalled(missing);
                SaveGame.Require(next != null, "The garage has no installed car: add one first (Garage, Add to Garage).");
                Dictionary<string, string> values = new Dictionary<string, string>();
                values["Main/CareerCar"] = next.Slot.ToString(CultureInfo.InvariantCulture);
                this.WriteProfile(values, new List<string> { "Car in use: " + this.Describe(next) });
            }
        }

        // ---- all fields ----

        private void FillFields()
        {
            this.fieldList.BeginUpdate();
            this.fieldList.Items.Clear();
            if (this.career != null)
            {
                string query = this.fieldFilter.Text.Trim();
                foreach (ProfileTree.Node node in this.career.Fields.Nodes)
                {
                    if (query.Length > 0 && node.Path.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        continue;
                    }
                    string changed;
                    ListViewItem item = new ListViewItem(node.Path);
                    item.SubItems.Add(this.career.Fields.Text(node));
                    item.SubItems.Add(this.edits.TryGetValue(node.Path, out changed) ? changed : "");
                    item.SubItems.Add(node.Kind);
                    item.Tag = node;
                    if (changed != null)
                    {
                        item.ForeColor = ForzaTheme.Yellow;
                    }
                    this.fieldList.Items.Add(item);
                }
            }
            this.fieldList.EndUpdate();
            this.UpdateButtons();
        }

        private void FieldSelected()
        {
            if (this.fieldList.SelectedItems.Count == 1)
            {
                ProfileTree.Node node = (ProfileTree.Node) this.fieldList.SelectedItems[0].Tag;
                string changed;
                this.fieldValue.Text = this.edits.TryGetValue(node.Path, out changed) ? changed : this.career.Fields.Text(node);
            }
            this.UpdateButtons();
        }

        private void SetField()
        {
            if (this.fieldList.SelectedItems.Count != 1)
            {
                return;
            }
            ListViewItem item = this.fieldList.SelectedItems[0];
            ProfileTree.Node node = (ProfileTree.Node) item.Tag;
            string text = this.fieldValue.Text.Trim();
            ProfileTree.Put(new byte[node.Offset + node.Size], node, text);     // refuses what does not fit
            if (text == this.career.Fields.Text(node))
            {
                this.edits.Remove(node.Path);
                item.SubItems[2].Text = "";
                item.ForeColor = ForzaTheme.Text;
            }
            else
            {
                this.edits[node.Path] = text;
                item.SubItems[2].Text = text;
                item.ForeColor = ForzaTheme.Yellow;
            }
            this.UpdateButtons();
        }

        private void ChangeFields()
        {
            List<string> lines = new List<string>();
            foreach (KeyValuePair<string, string> edit in this.edits)
            {
                lines.Add(edit.Key + ": " + this.career.Fields.Text(this.career.Fields.Find(edit.Key)) + " to " + edit.Value);
            }
            this.WriteProfile(new Dictionary<string, string>(this.edits), new List<string> { Lines(lines) });
        }

        // ---- backups ----

        private void FillBackups()
        {
            this.backupList.BeginUpdate();
            this.backupList.Items.Clear();
            if (this.save != null)
            {
                foreach (string folder in this.save.Backups())
                {
                    string name = Path.GetFileName(folder);
                    DateTime when;
                    bool dated = name.Length >= 15 && DateTime.TryParseExact(name.Substring(0, 15), "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out when);
                    ListViewItem item = new ListViewItem(dated ? DateTime.ParseExact(name.Substring(0, 15), "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) : name);
                    List<string> files = new List<string>();
                    foreach (string file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
                    {
                        if (!file.EndsWith("spostamento.json", StringComparison.OrdinalIgnoreCase))
                        {
                            files.Add(file.Substring(folder.Length + 1));
                        }
                    }
                    item.SubItems.Add(string.Join(", ", files.ToArray()));
                    item.Tag = folder;
                    this.backupList.Items.Add(item);
                }
            }
            this.backupList.EndUpdate();
        }

        private void RestoreBackup()
        {
            if (this.backupList.SelectedItems.Count != 1)
            {
                return;
            }
            ListViewItem item = this.backupList.SelectedItems[0];
            if (!this.Ask("Put the " + this.Game + " files of " + item.Text + " back?\n\n" + item.SubItems[1].Text + "\n\nA backup holds only the files that write was about to change. The present ones are backed up first."))
            {
                return;
            }
            string backup = this.save.Restore((string) item.Tag);
            this.After("Restored. The files it replaced are in " + backup, null);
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
