namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Text;
    using System.Threading;
    using System.Windows.Forms;

    // Tools > Import car from another Forza, into: FH1 / FH2 (CarPortToFh, direct ports 2026-12-12). The same screen as the FM3 window
    // (CarPortFm3Form): brand bar and game banner, the two game folders, the cars, the selected car's FH template car, the report
    // under them. Sources: FM4 (port) and the other FH game (CarPortToFh COPY route). FM3 / FM2 cars are listed too; CarPortToFh refuses them with its MissingFor text until their writer
    // exists (shown in the report when the cars load and on a run). The FH folder starts from Tools > Settings (Folder.FH1 /
    // Folder.FH2, its test copy <folder>_DEV when there is one) or the last one used here. Trial Run writes the port into a temp folder
    // (CarPortToFh.OutputRoot, the FH folder is only read); Install runs the same into a new temp folder and copies it over the FH folder
    // with backups (CarPortFm3Form.CopyWithBackup) after the Xenia check; Uninstall takes a car this window ported out again (CarUninstall).
    internal sealed class CarPortFhForm : Form
    {
        private sealed class SourceCar
        {
            public long Id;
            public string MediaName;
            public string Name;
            public long Year;
            public double Pi = -1;      // the source game's Data_Car.PerformanceIndex; -1: none
            public string Class = "";   // the source game's class and shown PI ("B 441")
            public bool InTarget;       // the FH folder has a car of that name (CarPortToFh refuses it)
            public long PortId;         // a car a port put in the FH folder (id above the game's own, not a DLC car): its id, for Uninstall; else 0

            public string TargetText
            {
                get
                {
                    return (this.PortId > 0) ? "ported, car " + this.PortId.ToString(CultureInfo.InvariantCulture) : this.InTarget ? "yes" : "";
                }
            }
        }

        private readonly ForzaGame game;        // Horizon1 / Horizon2
        private readonly string tag;            // "FH1" / "FH2" (CarPortToFh.GameName)
        private readonly ComboBox sourceBox;
        private readonly Label sourceInfo;
        private System.Windows.Forms.Timer sourceInfoTimer;
        private readonly TextBox targetBox;
        private readonly Button load;
        private readonly TextBox search;
        private readonly CheckBox showInTarget;
        private readonly ToolTip showInTargetTip = new ToolTip();
        private readonly ListView cars;
        private readonly ComboBox donors;
        private readonly Button trial;
        private readonly Button install;
        private readonly Button openTrial;
        private readonly Button uninstall;
        private readonly TextBox report;
        private readonly ToolStripStatusLabel status;
        private readonly List<ListViewItem> items = new List<ListViewItem>();
        private ForzaGame sourceGame = ForzaGame.Motorsport4;
        private string trialFolder;
        private bool busy;

        public CarPortFhForm(ForzaGame game)
        {
            this.game = game;
            this.tag = CarPortToFh.GameName(game);
            this.Text = "Import Car From Another Forza: " + this.tag;   // as PortWindowParts.Title, with FH1 / FH2 (GameInfo.Tag says FH for FH1)
            PortWindowParts.SizeToScreen(this);
            this.Font = ForzaTheme.Regular;
            this.KeyPreview = true;
            try
            {
                this.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch (ArgumentException)
            {
            }

            // Brand bar, as in the FM3 window.
            MenuStrip header = new MenuStrip();
            ToolStripLabel forza = new ToolStripLabel("FORZA");
            forza.Font = new Font("Segoe UI", 11f, FontStyle.Bold | FontStyle.Italic);
            forza.ForeColor = ForzaTheme.Red;
            forza.Margin = new Padding(6, 1, 0, 2);
            ToolStripLabel studio = new ToolStripLabel("STUDIO EVO");
            studio.Font = new Font("Segoe UI Light", 11f, FontStyle.Italic);
            studio.Margin = new Padding(0, 1, 18, 2);
            ToolStripLabel title = new ToolStripLabel("IMPORT A CAR FROM FORZA MOTORSPORT 2 / 3 / 4 OR " + GameInfo.Name(Other(game)).ToUpperInvariant() + " INTO " + GameInfo.Name(game).ToUpperInvariant());
            title.Font = ForzaTheme.Bold;
            title.ForeColor = ForzaTheme.TextDim;
            header.Items.Add(forza);
            header.Items.Add(studio);
            header.Items.Add(title);

            StatusStrip statusStrip = new StatusStrip();
            this.status = new ToolStripStatusLabel("Choose the two game folders and load the cars (F5).");
            this.status.Spring = true;
            this.status.TextAlign = ContentAlignment.MiddleLeft;
            statusStrip.Items.Add(this.status);

            GameBanner banner = new GameBanner(GameInfo.Name(game).ToUpperInvariant(), "FROM  FM2 / FM3 / FM4 / " + CarPortToFh.GameName(Other(game)), (game == ForzaGame.Horizon2) ? Color.FromArgb(40, 160, 210) : Color.FromArgb(235, 120, 30));
            banner.Dock = DockStyle.Top;

            // Game folders: the start values come from the settings.
            Panel folders = new Panel();
            folders.Dock = DockStyle.Top;
            folders.Height = 92;
            folders.Width = this.ClientSize.Width;
            this.sourceBox = PortWindowParts.SourceRow(this, folders, 10, DefaultSource(game), game, delegate { this.SourceInfoLater(); }, null, null);
            foreach (Control control in new List<Control>(folders.Controls.Cast<Control>()))
            {
                if (control is Button && control.Text == "Package...")
                {
                    folders.Controls.Remove(control);   // the game folder's cars only (no DLC package source for FH yet)
                }
            }
            this.sourceInfo = PortWindowParts.SourceInfo(folders);
            this.targetBox = this.FolderRow(folders, GameInfo.Name(game) + ":", 60, DefaultTarget(game));
            this.load = new Button();
            this.load.Text = "Load Cars";
            this.load.Size = new Size(110, 74);
            this.load.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            this.load.Location = new Point(folders.Width - 122, 9);
            this.load.Click += delegate { this.LoadCars(); };
            new ToolTip().SetToolTip(this.load, "Read the cars of both folders (F5)");
            folders.Controls.Add(this.load);

            // Cars: search, list, then the selected car's template and buttons.
            Panel filter = new Panel();
            filter.Dock = DockStyle.Top;
            filter.Height = 32;
            Label find = new Label();
            find.Text = "Search:";
            find.Location = new Point(8, 9);
            find.AutoSize = true;
            this.search = new TextBox();
            this.search.Location = new Point(62, 7);
            this.search.Width = 260;
            this.search.TextChanged += delegate { this.Filter(); };
            new ToolTip().SetToolTip(this.search, "Car name or media name (Ctrl+F)");
            this.showInTarget = new CheckBox();
            this.showInTarget.Text = "Also show cars already in target";
            this.showInTarget.Location = new Point(338, 7);
            this.showInTarget.AutoSize = true;
            this.showInTarget.CheckedChanged += delegate { this.Filter(); };
            filter.Controls.Add(find);
            filter.Controls.Add(this.search);
            filter.Controls.Add(this.showInTarget);

            this.cars = new ListView();
            this.cars.Dock = DockStyle.Fill;
            this.cars.View = View.Details;
            this.cars.FullRowSelect = true;
            this.cars.MultiSelect = false;
            this.cars.HideSelection = false;
            this.cars.Columns.Add("Id", 56);
            this.cars.Columns.Add("Car", 260);
            this.cars.Columns.Add("Year", 50);
            this.cars.Columns.Add("Media name", 200);
            this.cars.Columns.Add("PI", 60);
            this.cars.Columns.Add("Class", 76);
            this.cars.Columns.Add("In " + this.tag, 220);
            this.cars.SelectedIndexChanged += delegate { this.UpdateButtons(); };
            CarPortFm3Form.StyleList(this.cars);

            Panel options = new Panel();
            options.Dock = DockStyle.Fill;
            Label donorLabel = new Label();
            donorLabel.Text = this.tag + " template car, for what the car lacks in " + this.tag + " (your choice; game cars):";
            donorLabel.Location = new Point(8, 8);
            donorLabel.AutoSize = true;
            this.donors = new ComboBox();
            this.donors.DropDownStyle = ComboBoxStyle.DropDownList;
            this.donors.Location = new Point(8, 28);
            this.donors.Width = 460;
            this.donors.MaxDropDownItems = 24;
            this.donors.SelectedIndexChanged += delegate { this.UpdateButtons(); };
            this.trial = new Button();
            this.trial.Text = "Trial Run";
            this.trial.Size = new Size(100, 28);
            this.trial.Location = new Point(8, 64);
            this.trial.Click += delegate { this.Port(false); };
            new ToolTip().SetToolTip(this.trial, "Port the car into a temp folder only; the " + this.tag + " folder is not written (Ctrl+T)");
            this.install = new Button();
            this.install.Text = "Install In " + this.tag + "...";
            this.install.Size = new Size(120, 28);
            this.install.Location = new Point(114, 64);
            this.install.Click += delegate { this.Port(true); };
            new ToolTip().SetToolTip(this.install, "Port the car and copy it into the " + this.tag + " folder; every file it replaces is backed up first (Ctrl+I)");
            this.openTrial = new Button();
            this.openTrial.Text = "Open Trial Folder";
            this.openTrial.Size = new Size(130, 28);
            this.openTrial.Location = new Point(240, 64);
            this.openTrial.Click += delegate { this.OpenTrialFolder(); };
            new ToolTip().SetToolTip(this.openTrial, "The last trial run's files (Ctrl+O)");
            this.uninstall = new Button();
            this.uninstall.Text = "Uninstall...";
            this.uninstall.Size = new Size(100, 28);
            this.uninstall.Location = new Point(376, 64);
            this.uninstall.Click += delegate { this.Uninstall(); };
            new ToolTip().SetToolTip(this.uninstall, "Take this ported car out of the " + this.tag + " folder again (never one of " + this.tag + "'s own cars): the report lists what goes first (Ctrl+U)");
            options.Controls.Add(donorLabel);
            options.Controls.Add(this.donors);
            options.Controls.Add(this.trial);
            options.Controls.Add(this.install);
            options.Controls.Add(this.openTrial);
            options.Controls.Add(this.uninstall);
            Panel selectedCar = new Panel();
            selectedCar.Dock = DockStyle.Bottom;
            selectedCar.Height = 132;
            selectedCar.Controls.Add(options);
            selectedCar.Controls.Add(CarPortForm.SectionHeader("Selected car"));

            Panel carsArea = new Panel();
            carsArea.Dock = DockStyle.Fill;
            carsArea.Controls.Add(this.cars);
            carsArea.Controls.Add(selectedCar);
            carsArea.Controls.Add(filter);
            ScreenFit.ShareWithList(selectedCar, carsArea, selectedCar.Height);
            Control carsHeader = CarPortForm.SectionHeader("Cars");
            PortWindowParts.Legend(carsHeader, new string[] { "In target / no files" }, new Color[] { ForzaTheme.TextDim });
            carsArea.Controls.Add(carsHeader);

            // Report under the cars, as a tab like the FM3 window's.
            this.report = new TextBox();
            this.report.Dock = DockStyle.Fill;
            this.report.Multiline = true;
            this.report.ReadOnly = true;
            this.report.ScrollBars = ScrollBars.Both;
            this.report.WordWrap = false;
            this.report.Font = new Font("Consolas", 9f);
            TabControl bottomTabs = new TabControl();
            TabPage reportPage = new TabPage("Report");
            reportPage.Controls.Add(this.report);
            bottomTabs.TabPages.Add(reportPage);

            SplitContainer body = new SplitContainer();
            body.Dock = DockStyle.Fill;
            body.Orientation = Orientation.Horizontal;
            body.FixedPanel = FixedPanel.Panel2;
            body.Panel1.Controls.Add(carsArea);
            body.Panel2.Controls.Add(CarPortForm.TabHost(bottomTabs));
            this.Load += delegate
            {
                body.SplitterDistance = Math.Max(200, body.Height - ((body.Height < 600) ? 150 : 230));   // 720p screens: a lower report pane
            };

            this.Controls.Add(body);
            this.Controls.Add(folders);
            this.Controls.Add(statusStrip);
            this.Controls.Add(banner);
            this.Controls.Add(header);
            this.MainMenuStrip = header;
            this.BackColor = ForzaTheme.Background;
            this.ForeColor = ForzaTheme.Text;
            ForzaTheme.Apply(this);
            ForzaTheme.GreenItems(this.donors);
            this.UpdateButtons();
        }

        // ----- the settings give the start values -----

        // The other FH game (the COPY route's source).
        private static ForzaGame Other(ForzaGame game)
        {
            return (game == ForzaGame.Horizon2) ? ForzaGame.Horizon1 : ForzaGame.Horizon2;
        }

        private static string Key(ForzaGame game, string what)
        {
            return "Port" + CarPortToFh.GameName(game) + "." + what;    // PortFH1.Source, PortFH2.Target
        }

        // The source: the last one used here, else FM4 of Tools > Settings (the port target).
        private static string DefaultSource(ForzaGame game)
        {
            string last = AppSettings.Get(Key(game, "Source"), "");
            if (last.Length > 0 && Directory.Exists(last))
            {
                return last;
            }
            return GameInfo.ConfiguredFolder(ForzaGame.Motorsport4) ?? "";
        }

        // The FH folder: the last one used here, else the Folder.FH1 / Folder.FH2 test copy (<folder>_DEV) when there is one, never
        // the clean game (as the FM3 window).
        private static string DefaultTarget(ForzaGame game)
        {
            string last = AppSettings.Get(Key(game, "Target"), "");
            if (last.Length > 0 && Directory.Exists(last))
            {
                return last;
            }
            string configured = GameInfo.ConfiguredFolder(game);
            if (configured == null)
            {
                return "";
            }
            string dev = configured.TrimEnd('\\') + "_DEV";
            return (!configured.TrimEnd('\\').EndsWith("_DEV", StringComparison.OrdinalIgnoreCase) && Directory.Exists(dev)) ? dev : configured;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            this.UpdateSourceInfo();
            if (Directory.Exists(this.sourceBox.Text) && Directory.Exists(this.targetBox.Text))
            {
                this.LoadCars();
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (this.busy)
            {
                e.Cancel = true;
            }
            base.OnFormClosing(e);
        }

        // Buttons and their keys: F5 Load Cars, Ctrl+F search, Ctrl+T Trial Run, Ctrl+I Install, Ctrl+O Open Trial Folder, Ctrl+U Uninstall.
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            Button button = null;
            switch (keyData)
            {
                case Keys.F5: button = this.load; break;
                case Keys.Control | Keys.T: button = this.trial; break;
                case Keys.Control | Keys.I: button = this.install; break;
                case Keys.Control | Keys.O: button = this.openTrial; break;
                case Keys.Control | Keys.U: button = this.uninstall; break;
                case Keys.Control | Keys.F:
                    this.search.Focus();
                    this.search.SelectAll();
                    return true;
            }
            if (button != null)
            {
                if (button.Enabled)
                {
                    button.PerformClick();
                }
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void SourceInfoLater()
        {
            if (this.sourceInfo == null)
            {
                return;
            }
            if (this.sourceInfoTimer == null)
            {
                this.sourceInfoTimer = new System.Windows.Forms.Timer();
                this.sourceInfoTimer.Interval = 300;
                this.sourceInfoTimer.Tick += delegate
                {
                    this.sourceInfoTimer.Stop();
                    this.UpdateSourceInfo();
                };
            }
            this.sourceInfoTimer.Stop();
            this.sourceInfoTimer.Start();
        }

        private void UpdateSourceInfo()
        {
            if (this.sourceInfo == null)
            {
                return;
            }
            bool problem;
            // the game folder's cars only here: no DLC box, no Package... button
            this.sourceInfo.Text = PortWindowParts.DescribeSource(this.sourceBox.Text.Trim(), false, this.game, 0, out problem)
                .Replace("  DLC: not included (box below).", "").Replace(", or Folder... / Package...", ", or Folder...");
            this.sourceInfo.ForeColor = problem ? ForzaTheme.Yellow : ForzaTheme.TextDim;
        }

        // A folder row as in the FM3 window: caption, box, Folder....
        private TextBox FolderRow(Panel parent, string caption, int y, string value)
        {
            Label label = new Label();
            label.Text = caption;
            label.Location = new Point(10, y + 4);
            label.AutoSize = true;
            TextBox box = new TextBox();
            box.Location = new Point(215, y);
            box.Width = parent.Width - 215 - 290;
            box.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            box.Text = value;
            Button browse = new Button();
            browse.Text = "Folder...";
            browse.Size = new Size(72, 26);
            browse.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            browse.Location = new Point(parent.Width - 282, y - 2);
            browse.Click += delegate
            {
                using (FolderBrowserDialog dialog = new FolderBrowserDialog())
                {
                    dialog.SelectedPath = box.Text;
                    if (dialog.ShowDialog(this) == DialogResult.OK)
                    {
                        box.Text = dialog.SelectedPath;
                    }
                }
            };
            parent.Controls.Add(label);
            parent.Controls.Add(box);
            parent.Controls.Add(browse);
            return box;
        }

        private static string Db(string root)
        {
            return Path.Combine(Path.Combine(Path.Combine(root, "Media"), "db"), "gamedb.slt");
        }

        private static StringTable StringTableOrNull(string root)
        {
            try
            {
                return StringTable.Load(root, "EN");
            }
            catch (Exception)
            {
                return null;
            }
        }

        // ----- cars -----

        private void LoadCars()
        {
            string source = this.sourceBox.Text.Trim();
            string target = this.targetBox.Text.Trim();
            if (!File.Exists(Db(source)) || !File.Exists(Db(target)))
            {
                this.status.Text = "Both folders need Media\\db\\gamedb.slt.";
                return;
            }
            ForzaGame sourceGame = GameInfo.Detect(source);
            ForzaGame targetGame = GameInfo.Detect(target);
            if (targetGame != this.game)
            {
                this.status.Text = "The " + this.tag + " folder is not " + GameInfo.Name(this.game) + ".";
                return;
            }
            AppSettings.Set(Key(this.game, "Source"), source);
            AppSettings.Set(Key(this.game, "Target"), target);
            this.status.Text = "Loading the cars...";
            ForzaGame fh = this.game;
            this.Background(delegate
            {
                List<SourceCar> list = new List<SourceCar>();
                List<string[]> donorList = new List<string[]>();
                Dictionary<string, long> inTarget = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);   // media -> port id (0: the game's)
                using (SqliteDatabase to = SqliteDatabase.FromBytes(File.ReadAllBytes(Db(target))))
                {
                    StringTable names = StringTableOrNull(target);
                    long ownMax = GameIdLimits.MaxCarBase(fh);
                    foreach (object[] row in to.Query("SELECT MediaName, DisplayName, Id FROM Data_Car ORDER BY MediaName").Rows)
                    {
                        string media = row[0] as string;
                        if (media == null)
                        {
                            continue;
                        }
                        long id = Convert.ToInt64(row[2], CultureInfo.InvariantCulture);
                        inTarget[media] = (ownMax > 0 && id > ownMax && DlcCatalog.PackOf(fh, media) == null) ? id : 0;   // a car a port added: Uninstall
                        if (GamePaths.FindMedia(target, "cars", media) != null)
                        {
                            string name = (names != null) ? names.Lookup("Data_Car", "DisplayName", row[1] as string) : null;
                            donorList.Add(new[] { media, string.IsNullOrEmpty(name) ? media : name });
                        }
                    }
                }
                int noFiles = 0;
                using (SqliteDatabase from = SqliteDatabase.FromBytes(File.ReadAllBytes(Db(source))))
                {
                    StringTable names = StringTableOrNull(source);
                    bool hasPi = false;
                    foreach (string column in from.Query("SELECT * FROM Data_Car LIMIT 0").Columns)
                    {
                        hasPi |= string.Equals(column, "PerformanceIndex", StringComparison.OrdinalIgnoreCase);
                    }
                    bool needsZip = sourceGame == ForzaGame.Motorsport2;   // the FM2 folder: only the cars with a zip in Media\cars
                    foreach (object[] row in from.Query("SELECT Id, MediaName, DisplayName, Year, " + (hasPi ? "PerformanceIndex" : "NULL") + " FROM Data_Car ORDER BY Id").Rows)
                    {
                        if (!(row[1] is string))
                        {
                            continue;
                        }
                        if (needsZip && GamePaths.FindMedia(source, "cars", (string) row[1]) == null)
                        {
                            noFiles++;
                            continue;
                        }
                        SourceCar car = new SourceCar();
                        car.Id = Convert.ToInt64(row[0], CultureInfo.InvariantCulture);
                        car.MediaName = (string) row[1];
                        string name = (names != null) ? names.Lookup("Data_Car", "DisplayName", row[2] as string) : null;
                        car.Name = string.IsNullOrEmpty(name) ? car.MediaName : name;
                        car.Year = (row[3] == null || row[3] is DBNull) ? 0 : Convert.ToInt64(row[3], CultureInfo.InvariantCulture);
                        long port;
                        car.InTarget = inTarget.TryGetValue(car.MediaName, out port);
                        car.PortId = port;
                        if (row[4] != null && !(row[4] is DBNull))
                        {
                            car.Pi = Convert.ToDouble(row[4], CultureInfo.InvariantCulture);
                            car.Class = CarPortForm.OwnClass(from, car.Pi, car.Id);
                        }
                        list.Add(car);
                    }
                }
                donorList.Sort(delegate(string[] a, string[] b) { return string.Compare(a[1], b[1], StringComparison.OrdinalIgnoreCase); });
                Dictionary<string, Color> badges = PortWindowParts.ClassColors(source, target);
                return delegate
                {
                    this.sourceGame = sourceGame;
                    this.Text = "Import Car From Another Forza: " + CarPortToFh.GameName(sourceGame) + " > " + this.tag;
                    this.cars.Columns[4].Text = "PI " + CarPortToFh.GameName(sourceGame);
                    CarPortFm3Form.BadgeColors = badges;
                    this.items.Clear();
                    foreach (SourceCar car in list)
                    {
                        ListViewItem item = new ListViewItem(car.Id.ToString(CultureInfo.InvariantCulture));
                        item.SubItems.Add(car.Name);
                        item.SubItems.Add((car.Year > 0) ? car.Year.ToString(CultureInfo.InvariantCulture) : "");
                        item.SubItems.Add(car.MediaName);
                        item.SubItems.Add((car.Pi >= 0) ? car.Pi.ToString("0.###", CultureInfo.InvariantCulture) : "");
                        item.SubItems.Add(car.Class);
                        item.SubItems.Add(car.TargetText);
                        item.ForeColor = car.InTarget ? ForzaTheme.TextDim : ForzaTheme.Text;
                        item.Tag = car;
                        this.items.Add(item);
                    }
                    string selected = this.SelectedDonor();
                    this.donors.Items.Clear();
                    List<string> keys = new List<string>();
                    this.donors.Items.Add("the nearest " + this.tag + " car (the port chooses)");
                    keys.Add(null);
                    foreach (string[] donor in donorList)
                    {
                        this.donors.Items.Add(donor[1] + "  (" + donor[0] + ")");
                        keys.Add(donor[0]);
                    }
                    this.donors.Tag = keys;
                    int keep = keys.IndexOf(selected);
                    this.donors.SelectedIndex = (keep >= 0) ? keep : 0;
                    this.Filter();
                    if (sourceGame == ForzaGame.Motorsport3 || sourceGame == ForzaGame.Motorsport2)
                    {
                        // FM3 / FM2 sources (direct since 2026-12-12): what the port does not do yet, before a run
                        this.report.Text = CarPortToFh.GameName(sourceGame) + " -> " + this.tag + ", open points: " + CarPortToFh.MissingFor(sourceGame);
                    }
                    this.status.Text = list.Count + " cars in " + CarPortToFh.GameName(sourceGame) + ", " + inTarget.Count + " in " + this.tag
                        + ((noFiles > 0) ? "; " + noFiles + " cars of the source database have no car zip: left out" : "") + ".";
                };
            });
        }

        private void Filter()
        {
            string text = this.search.Text.Trim();
            List<ListViewItem> shown = new List<ListViewItem>();
            int hidden = 0;
            foreach (ListViewItem item in this.items)
            {
                SourceCar car = (SourceCar) item.Tag;
                if (text.Length > 0 && item.SubItems[1].Text.IndexOf(text, StringComparison.OrdinalIgnoreCase) < 0 && car.MediaName.IndexOf(text, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }
                if (car.InTarget && !this.showInTarget.Checked)
                {
                    hidden++;
                    continue;
                }
                shown.Add(item);
            }
            this.showInTarget.Text = "Also show cars already in target" + ((hidden > 0) ? " (" + hidden + " hidden)" : "");
            this.showInTargetTip.SetToolTip(this.showInTarget, (hidden > 0) ? "Hidden now: " + hidden + " car(s) " + this.tag + " already has (the \"In " + this.tag + "\" column says which).\nTick to show them." : "No car hidden.");
            this.cars.BeginUpdate();
            this.cars.Items.Clear();
            this.cars.Items.AddRange(shown.ToArray());
            this.cars.EndUpdate();
            this.UpdateButtons();
        }

        private SourceCar SelectedCar()
        {
            return (this.cars.SelectedItems.Count == 1) ? (SourceCar) this.cars.SelectedItems[0].Tag : null;
        }

        // The template car chosen, or null for the nearest one (CarPortToFh.ChooseDonor).
        private string SelectedDonor()
        {
            List<string> keys = this.donors.Tag as List<string>;
            return (keys != null && this.donors.SelectedIndex >= 0 && this.donors.SelectedIndex < keys.Count) ? keys[this.donors.SelectedIndex] : null;
        }

        private void UpdateButtons()
        {
            SourceCar selected = this.SelectedCar();
            bool ready = !this.busy && selected != null && !selected.InTarget && this.donors.SelectedIndex >= 0;   // a car FH has: CarPortToFh refuses it
            this.load.Enabled = !this.busy;
            this.trial.Enabled = ready;
            this.install.Enabled = ready;
            this.openTrial.Enabled = !this.busy && this.trialFolder != null && Directory.Exists(this.trialFolder);
            this.uninstall.Enabled = !this.busy && selected != null && selected.PortId > 0;   // a ported car only, never one of FH's own
        }

        private void OpenTrialFolder()
        {
            if (this.trialFolder != null && Directory.Exists(this.trialFolder))
            {
                System.Diagnostics.Process.Start("explorer.exe", "\"" + this.trialFolder + "\"");
            }
        }

        // ----- port, install, uninstall -----

        private void Port(bool installing)
        {
            SourceCar car = this.SelectedCar();
            if (car == null || car.InTarget)
            {
                return;
            }
            string source = this.sourceBox.Text.Trim();
            string target = this.targetBox.Text.Trim();
            string donor = this.SelectedDonor();
            if (installing)
            {
                string folderName = Path.GetFileName(target.TrimEnd('\\'));
                if (folderName.EndsWith("_Extracted", StringComparison.OrdinalIgnoreCase))
                {
                    MessageBox.Show(this, folderName + " is the clean game and is never written: use the test copy " + folderName + "_DEV.", this.Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                if (!XeniaGuard.Confirm(this, this.Text, this.tag + "'s game files"))
                {
                    return;
                }
                if (MessageBox.Show(this, "Install " + car.MediaName + " into\n" + target + "\n\n"
                    + (BackupPolicy.Enabled ? "Every file it replaces is saved to bak\\ first." : "Backups are off ([Backup] Enabled in ForzaStudio.ini): replaced files are NOT saved."),
                    this.Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
                {
                    return;
                }
            }
            string folder = Path.Combine(Path.Combine(Path.Combine(Path.GetTempPath(), "ForzaStudio"), "CarPort" + this.tag), car.MediaName + "_" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture));
            this.report.Text = string.Format("{0} {1} -> {2}, template {3}...\r\n", installing ? "Installing" : "Trial run:", car.MediaName, target, donor ?? "the nearest car");
            this.status.Text = (installing ? "Installing " : "Trial run of ") + car.Name + "...";
            this.Background(delegate
            {
                Exception error;
                string result = RunCar(source, target, folder, car.MediaName, donor, out error);
                if (error == null && installing)
                {
                    int copied = CarPortFm3Form.CopyWithBackup(folder, target, car.MediaName);
                    result += "\r\nInstalled: " + copied + " file(s) copied into " + target + ".";
                }
                else if (error == null)
                {
                    result += "\r\nTrial run only: the files are in " + folder;
                }
                else
                {
                    result += "\r\nFAILED: " + error.Message + ((error is NotSupportedException) ? "" : "\r\n" + error.StackTrace);
                }
                return delegate
                {
                    this.report.Text = result.Replace("\r\n", "\n").Replace("\n", "\r\n");
                    bool failed = error != null;
                    this.status.Text = failed ? car.MediaName + ": failed, see the report." : (installing ? car.MediaName + " installed in " + this.tag + "." : car.MediaName + ": trial run OK.");
                    if (!failed && !installing)
                    {
                        this.trialFolder = folder;      // Open Trial Folder
                    }
                    if (!failed && installing)
                    {
                        car.InTarget = true;
                        car.PortId = Math.Max(1, PortedId(target, car.MediaName));
                        this.RefreshRow(car);
                    }
                };
            });
        }

        // One car through CarPortToFh into 'folder' (OutputRoot): the report, and the exception that stopped it (null: done). Also the
        // harness's entry (E:\DEV\fm4dev\DirectPorts\uiwork).
        internal static string RunCar(string source, string target, string folder, string mediaName, string donor, out Exception error)
        {
            error = null;
            CarPortToFh port = new CarPortToFh();
            port.SourceRoot = source;
            port.TargetRoot = target;
            port.OutputRoot = folder;
            port.MediaName = mediaName;
            port.DonorMediaName = donor;
            try
            {
                Directory.CreateDirectory(folder);
                port.Run();
            }
            catch (Exception e)
            {
                error = e;
            }
            return port.Report.ToString();
        }

        private static long PortedId(string target, string mediaName)
        {
            using (SqliteDatabase db = SqliteDatabase.FromBytes(File.ReadAllBytes(Db(target))))
            {
                object id = db.Scalar("SELECT Id FROM Data_Car WHERE MediaName = ? COLLATE NOCASE", mediaName);
                return (id == null || id is DBNull) ? 0 : Convert.ToInt64(id, CultureInfo.InvariantCulture);
            }
        }

        private void RefreshRow(SourceCar car)
        {
            foreach (ListViewItem item in this.items)
            {
                if (item.Tag == car)
                {
                    item.SubItems[6].Text = car.TargetText;
                    item.ForeColor = car.InTarget ? ForzaTheme.TextDim : ForzaTheme.Text;
                }
            }
            this.Filter();
        }

        // A car this window (or another port) put in the FH folder out again: CarUninstall lists what goes, then removes it with backups.
        private void Uninstall()
        {
            SourceCar car = this.SelectedCar();
            string target = this.targetBox.Text.Trim();
            if (car == null || car.PortId <= 0 || !Directory.Exists(target))
            {
                return;
            }
            CarUninstall job = new CarUninstall();
            job.TargetRoot = target;
            job.MediaName = car.MediaName;
            this.report.Text = string.Format("Uninstall {0} (car {1}) from {2}: what goes\r\n", job.MediaName, car.PortId, target);
            this.status.Text = "Listing what goes with " + car.Name + "...";
            this.Background(delegate
            {
                List<string> plan = job.Plan();
                return delegate
                {
                    this.report.Text += string.Join("\r\n", plan.ToArray()) + "\r\n";
                    if (MessageBox.Show(this, string.Format("Uninstall {0} (car {1}) from the {2} folder?\n\n{3}\n\nThe report lists every database row, string and file that goes (only what the port added and no other car uses). Every file is backed up first to\n{4}\n\nIf you own this car in a {2} garage, sell it first: the saved car can crash the game.",
                        car.Name, car.PortId, this.tag, target, job.BackupFolder), this.Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK)
                    {
                        this.report.Text += "\r\ncancelled, nothing changed\r\n";
                        this.status.Text = "Uninstall cancelled.";
                        return;
                    }
                    if (!XeniaGuard.Confirm(this, this.Text, "the " + GameInfo.Name(this.game) + " files"))
                    {
                        return;
                    }
                    this.status.Text = "Uninstalling " + car.Name + "...";
                    this.Background(delegate
                    {
                        job.Report = new StringBuilder();
                        job.Run();
                        return delegate
                        {
                            this.report.Text += "\r\n" + job.Report.ToString().Replace("\r\n", "\n").Replace("\n", "\r\n") + "\r\nuninstalled\r\n";
                            this.report.SelectionStart = this.report.TextLength;
                            this.report.ScrollToCaret();
                            long id = car.PortId;
                            car.PortId = 0;
                            car.InTarget = false;
                            this.RefreshRow(car);
                            this.status.Text = car.Name + " (car " + id + ") is out of the " + this.tag + " folder: it can be ported again.";
                        };
                    });
                };
            });
        }

        private void Background(Func<MethodInvoker> work)
        {
            this.busy = true;
            this.UseWaitCursor = true;
            this.UpdateButtons();
            Thread thread = new Thread(delegate()
            {
                MethodInvoker done;
                try
                {
                    done = work();
                }
                catch (Exception e)
                {
                    string message = e.Message;
                    done = delegate { this.status.Text = "Failed: " + message; this.report.Text = message; };
                }
                this.BeginInvoke((MethodInvoker) delegate
                {
                    this.busy = false;
                    this.UseWaitCursor = false;
                    done();
                    this.UpdateButtons();
                });
            });
            thread.IsBackground = true;
            thread.Start();
        }
    }
}
