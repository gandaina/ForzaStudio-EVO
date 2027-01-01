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

    // Import a car from another Forza into FH1 / FH2, and Create DLC Package for them (Dan 2027-01-01: the same window as FM4's, each game
    // with its own rules). The layout is the FM3 window's (CarPortFm3Form), the engine CarPortToFh (direct ports, FH1 <-> FH2 as a copy) and
    // FhPack for the packages. Import: Trial Run writes into a temp folder, Install copies the result over the FH folder with backups,
    // Uninstall takes a ported car out again. DLC: the game folder is only read.
    // What FH cannot have: no drive type conversions in its shop (List_UpgradeDrivetrain has level 0 only in both games).
    internal sealed partial class CarPortFhForm : Form
    {
        private sealed class SourceCar
        {
            public long Id;
            public string MediaName;
            public string Name;
            public long Year;
            public string Root;         // the staged DLC pack the car comes from, or null for the game folder itself
            public string Dlc;          // the pack's name, or ""
            public bool InTarget;       // the FH game (or its official DLC) has a car of that name
            public bool Traffic;        // FH traffic car: placeholder close-up models, rebuilt by the port (yellow)
            public double Pi = -1;
            public string Class = "";
            public long PortId;         // a car a port put in the FH folder: its id, for Uninstall; else 0
            public string PortMedia;    // that car's MediaName in FH (the source's, or <name>_FM4 / _FM3 / _FM2)
            public string InPack;       // the installed DLC pack that has a car of this name
            public bool NoFiles;        // the source folder has its rows but not its zip (disc 2 and DLC cars): the package has it
            public bool GameRows;       // files from the package, rows from the game folder (the second disc's cars)
            public int? CaliperRgb;

            public string TargetText
            {
                get
                {
                    return (this.PortId > 0) ? "ported, car " + this.PortId.ToString(CultureInfo.InvariantCulture) + (string.Equals(this.PortMedia, this.MediaName, StringComparison.OrdinalIgnoreCase) ? "" : " as " + this.PortMedia)
                        : this.NoFiles ? "no files here: its package (Include the game's DLC)" : this.InTarget ? "yes" : (this.InPack != null) ? "in the DLC pack \"" + this.InPack + "\"" : "";
                }
            }
        }

        private sealed class PackItem
        {
            public SourceCar Car;
            public string Donor;        // null: the nearest car, the port chooses
            public CarPortToFh.Choices Choices;
            public int Review = -1;     // after a Trial Pack: the car's lines to see; -1: no trial yet
        }

        private readonly ForzaGame game;        // Horizon1 / Horizon2
        private readonly string tag;            // "FH1" / "FH2"
        private readonly string key;            // of the settings: PortFH1 / PortFH2
        private readonly PortMode mode;
        private readonly ComboBox sourceBox;
        private readonly Label sourceInfo;
        private System.Windows.Forms.Timer sourceInfoTimer;
        private readonly ToolTip showInTargetTip = new ToolTip();
        private readonly Button openTrial;
        private string trialFolder;
        private readonly TextBox targetBox;
        private readonly Button load;
        private readonly TextBox search;
        private readonly CheckBox showInTarget;
        private readonly CheckBox includeDlc;
        private ListView reviewList;
        private TabPage reviewPage;
        private readonly Dictionary<string, List<string[]>> reviewOf = new Dictionary<string, List<string[]>>(StringComparer.OrdinalIgnoreCase);   // car -> its last run's lines
        private ListView upgradesList;
        private Label upgradesTitle;
        private Dictionary<long, string> targetEngines = new Dictionary<long, string>();
        private readonly ListView cars;
        private readonly ComboBox donors;
        private readonly Button trial;
        private readonly Button install;
        private readonly TextBox report;
        private readonly ToolStripStatusLabel status;
        private readonly List<string> packFiles = new List<string>();
        private bool packFilesKept;     // the kept pack's files were added (once: a window opened again)
        private readonly List<ListViewItem> items = new List<ListViewItem>();
        private readonly Dictionary<string, Dictionary<string, object>> fixes = new Dictionary<string, Dictionary<string, object>>(StringComparer.OrdinalIgnoreCase);       // car -> the Upgrades tab's choices
        private ForzaGame sourceGame = ForzaGame.Motorsport4;
        private bool busy;

        public CarPortFhForm(ForzaGame game, PortMode mode)
        {
            this.game = game;
            this.tag = CarPortToFh.GameName(game);
            this.key = "Port" + this.tag;
            this.mode = mode;
            this.Text = this.WindowTitle(null);
            PortWindowParts.SizeToScreen(this);     // as the FM4 window (was a fixed 1360 x 900)
            this.Font = ForzaTheme.Regular;
            try
            {
                this.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch (ArgumentException)
            {
            }

            // Brand bar, as in the FM4 window.
            MenuStrip header = new MenuStrip();
            ToolStripLabel forza = new ToolStripLabel("FORZA");
            forza.Font = new Font("Segoe UI", 11f, FontStyle.Bold | FontStyle.Italic);
            forza.ForeColor = ForzaTheme.Red;
            forza.Margin = new Padding(6, 1, 0, 2);
            ToolStripLabel studio = new ToolStripLabel("STUDIO EVO");
            studio.Font = new Font("Segoe UI Light", 11f, FontStyle.Italic);
            studio.Margin = new Padding(0, 1, 18, 2);
            ToolStripLabel title = new ToolStripLabel((mode == PortMode.Dlc) ? "CREATE A DLC PACKAGE FOR " + GameInfo.Name(game).ToUpperInvariant() : "IMPORT A CAR FROM FORZA MOTORSPORT 2 / 3 / 4 OR " + GameInfo.Name(Other(game)).ToUpperInvariant() + " INTO " + GameInfo.Name(game).ToUpperInvariant());
            title.Font = ForzaTheme.Bold;
            title.ForeColor = ForzaTheme.TextDim;
            header.Items.Add(forza);
            header.Items.Add(studio);
            header.Items.Add(title);

            StatusStrip statusStrip = new StatusStrip();
            this.status = new ToolStripStatusLabel("Choose the two game folders and load the cars.");
            this.status.Spring = true;
            this.status.TextAlign = ContentAlignment.MiddleLeft;
            statusStrip.Items.Add(this.status);

            GameBanner banner = new GameBanner(GameInfo.Name(game).ToUpperInvariant(), (mode == PortMode.Dlc) ? "DLC PACKAGE" : "FROM  FM4 / FM3 / FM2 / " + CarPortToFh.GameName(Other(game)), PortLook.Accent(game));
            banner.Dock = DockStyle.Top;

            // Game folders: the start values come from the settings.
            Panel folders = new Panel();
            folders.Dock = DockStyle.Top;
            folders.Height = 92;
            folders.Width = this.ClientSize.Width;   // the rows are placed and anchored from this width (a Panel starts 200 wide)
            // The source as in the FM4 window: the games of Tools > Settings in a list, and a line saying what was found.
            this.sourceBox = PortWindowParts.SourceRow(this, folders, 10, this.DefaultSource(), this.game, delegate { this.SourceInfoLater(); }, delegate { this.ChoosePackages(); },
                "DLC package files of the source game (Xbox 360): their cars are listed with the game's. Press again to add more.");
            this.sourceInfo = PortWindowParts.SourceInfo(folders);
            this.targetBox = this.FolderRow(folders, GameInfo.Name(game) + ":", 60, this.DefaultTarget(), false);
            this.load = new Button();
            this.load.Text = "Load Cars";
            this.load.Size = new Size(110, 74);
            this.load.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            this.load.Location = new Point(folders.Width - 122, 9);
            this.load.Click += delegate { this.LoadCars(); };
            folders.Controls.Add(this.load);

            // Cars (left): search, list, then the selected car's options.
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
            this.showInTarget = new CheckBox();
            this.showInTarget.Text = "Also show cars already in target";     // + " (N hidden)", as the FM4 window (Filter)
            this.showInTarget.Location = new Point(338, 7);
            this.showInTarget.AutoSize = true;
            this.showInTarget.CheckedChanged += delegate { this.Filter(); };
            filter.Controls.Add(find);
            filter.Controls.Add(this.search);
            this.includeDlc = new CheckBox();
            this.includeDlc.Text = "Include the game's DLC";
            this.includeDlc.Checked = AppSettings.Get(this.key + ".IncludeDlc", "0") == "1";
            this.includeDlc.Location = new Point(620, 7);
            this.includeDlc.AutoSize = true;
            this.includeDlc.CheckedChanged += delegate
            {
                AppSettings.Set(this.key + ".IncludeDlc", this.includeDlc.Checked ? "1" : "0");
                this.UpdateSourceInfo();
                if (this.items.Count > 0 && !this.busy)
                {
                    this.LoadCars();    // the DLC are read with the cars
                }
            };
            filter.Controls.Add(this.showInTarget);
            filter.Controls.Add(this.includeDlc);
            filter.Resize += delegate { PortWindowParts.FitFilter(filter, this.search, this.showInTarget, this.includeDlc); };

            this.cars = new ListView();
            this.cars.Dock = DockStyle.Fill;
            this.cars.View = View.Details;
            this.cars.FullRowSelect = true;
            this.cars.MultiSelect = false;
            this.cars.HideSelection = false;
            this.cars.Columns.Add("Id", 56);
            this.cars.Columns.Add("Car", 220);
            this.cars.Columns.Add("Year", 50);
            this.cars.Columns.Add("Media name", 180);
            this.cars.Columns.Add("PI", 60);        // "PI FM4" / "PI FH" / "PI FM2" once the source is known (D1, as the FM2 / FM4 windows)
            this.cars.Columns.Add("Class", 76);
            this.cars.Columns.Add("DLC", 170);
            this.cars.Columns.Add("In " + this.tag, 220);
            this.cars.SelectedIndexChanged += delegate { this.CarSelected(); };
            CarPortFm3Form.StyleList(this.cars);
            PortWindowParts.Sortable(this.cars, this.items, delegate { this.Filter(); });

            Panel options = new Panel();
            options.Dock = DockStyle.Fill;
            Label donorLabel = new Label();
            donorLabel.Text = this.tag + " template car, for what the car lacks in " + this.tag + " (your choice, or the nearest one; cars of the game folder):";
            donorLabel.Location = new Point(8, 8);
            donorLabel.AutoSize = true;
            this.donors = new ComboBox();
            this.donors.DropDownStyle = ComboBoxStyle.DropDownList;
            this.donors.Location = new Point(8, 28);
            this.donors.Width = 460;
            this.donors.MaxDropDownItems = 24;
            this.donors.SelectedIndexChanged += delegate { this.UpdateButtons(); };
            this.BuildChoices(options);     // arcade, make (+), engine sound, brakes: as the FM4 window
            this.trial = new Button();
            this.trial.Text = "Trial Run";
            this.trial.Size = new Size(100, 26);
            this.trial.Location = new Point(8, 150);
            this.trial.Click += delegate { this.Port(false); };
            this.install = new Button();
            this.install.Text = "Install In " + this.tag + "...";
            this.install.Size = new Size(120, 26);
            this.install.Location = new Point(114, 150);
            this.install.Click += delegate { this.Port(true); };
            // The last trial's files, as the FM4 window's button (the row: Trial Run, Install, Open Trial Folder, Uninstall).
            this.openTrial = new Button();
            this.openTrial.Text = "Open Trial Folder";
            this.openTrial.Size = new Size(130, 26);
            this.openTrial.Location = new Point(240, 150);
            this.openTrial.Click += delegate
            {
                if (this.trialFolder != null && Directory.Exists(this.trialFolder))
                {
                    System.Diagnostics.Process.Start("explorer.exe", "\"" + this.trialFolder + "\"");
                }
            };
            options.Controls.Add(donorLabel);
            options.Controls.Add(this.donors);
            if (mode == PortMode.Import)
            {
                options.Controls.Add(this.trial);
                options.Controls.Add(this.install);
                options.Controls.Add(this.openTrial);
                this.BuildUninstallButton(options);     // D2: a ported car out of the FH folder again
            }
            Panel selectedCar = new Panel();
            selectedCar.Dock = DockStyle.Bottom;
            selectedCar.Height = 212;
            selectedCar.Controls.Add(options);
            selectedCar.Controls.Add(CarPortForm.SectionHeader("Selected car"));

            Panel carsArea = new Panel();
            carsArea.Dock = DockStyle.Fill;
            carsArea.Controls.Add(this.cars);
            carsArea.Controls.Add(selectedCar);
            carsArea.Controls.Add(filter);
            ScreenFit.ShareWithList(selectedCar, carsArea, selectedCar.Height);   // 720p: the car list keeps room
            Control carsHeader = CarPortForm.SectionHeader("Cars");
            // The colours of the car list at the right of the header, as the FM4 window draws them (user 2026-11-22; the dim
            // rows named too, 2026-11-28). This list has no blue rows (FM4's "FM2 car"), so the legend has none.
            PortWindowParts.Legend(carsHeader, new string[] { "Traffic car (close-up rebuilt)", "In target / no files" }, new Color[] { ForzaTheme.Yellow, ForzaTheme.TextDim });
            carsArea.Controls.Add(carsHeader);

            // Report under both areas, as a tab like the FM4 window's.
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
            bottomTabs.TabPages.Add(this.BuildReviewPage());
            bottomTabs.TabPages.Add(this.BuildUpgradesPage());

            SplitContainer top = new SplitContainer();
            top.Dock = DockStyle.Fill;
            top.FixedPanel = FixedPanel.Panel2;
            top.Panel1.Controls.Add(carsArea);
            if (mode == PortMode.Dlc)
            {
                Panel transfer = this.BuildTransfer();
                top.Panel2.Controls.Add(this.BuildPackPanel());
                top.Panel2.Controls.Add(transfer);
            }
            else
            {
                top.Panel2Collapsed = true;     // no pack here
            }
            SplitContainer body = new SplitContainer();
            body.Dock = DockStyle.Fill;
            body.Orientation = Orientation.Horizontal;
            body.FixedPanel = FixedPanel.Panel2;
            body.Panel1.Controls.Add(top);
            body.Panel2.Controls.Add(CarPortForm.TabHost(bottomTabs));
            this.Load += delegate
            {
                body.SplitterDistance = Math.Max(200, body.Height - ((body.Height < 600) ? 150 : 230));   // 720p screens: a lower report pane
                if (mode == PortMode.Dlc)
                {
                    // The pack panel wide by default (user 2026-11-29): 45% of the room, at least 380.
                    top.SplitterDistance = Math.Max(400, top.Width - Math.Max(380, (top.Width - 112) * 45 / 100) - 112);
                }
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
            PortLook.Apply(this, this.load, this.install, this.buildXenia);
            this.UpdateButtons();
        }

        private string WindowTitle(string source)
        {
            return ((this.mode == PortMode.Dlc) ? "Create DLC Package: " : "Import Car From Another Forza: ") + (source == null ? "" : source + " > ") + this.tag;   // GameInfo.Tag says FH for FH1
        }

        private static ForzaGame Other(ForzaGame game)
        {
            return (game == ForzaGame.Horizon2) ? ForzaGame.Horizon1 : ForzaGame.Horizon2;
        }

        private string DefaultSource()
        {
            string last = AppSettings.Get(this.key + ".Source", "");
            return (last.Length > 0 && Directory.Exists(last)) ? last : GameInfo.ConfiguredFolder(ForzaGame.Motorsport4) ?? "";
        }

        // DLC: always the folder of Tools > Settings, the game the packs are built against. Import: the last one used here, else the test copy
        // (<folder>_DEV) when there is one.
        private string DefaultTarget()
        {
            string configured = GameInfo.ConfiguredFolder(this.game) ?? "";
            if (this.mode == PortMode.Dlc)
            {
                return configured;
            }
            string last = AppSettings.Get(this.key + ".Target", "");
            if (last.Length > 0 && Directory.Exists(last))
            {
                return last;
            }
            string dev = configured.TrimEnd('\\') + "_DEV";
            return (configured.Length > 0 && Directory.Exists(dev)) ? dev : configured;
        }

        // F5 Load Cars, Ctrl+F search, Ctrl+T Trial Run / Trial Pack, Ctrl+I Install, Ctrl+O Open Trial Folder, Ctrl+U Uninstall.
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            Button button = null;
            switch (keyData)
            {
                case Keys.F5: button = this.load; break;
                case Keys.Control | Keys.T: button = (this.mode == PortMode.Dlc) ? this.packTrial : this.trial; break;
                case Keys.Control | Keys.I: button = (this.mode == PortMode.Dlc) ? null : this.install; break;
                case Keys.Control | Keys.O: button = (this.mode == PortMode.Dlc) ? null : this.openTrial; break;
                case Keys.Control | Keys.U: button = this.uninstall; break;
                case Keys.Control | Keys.F:
                    this.search.Focus();
                    this.search.SelectAll();
                    return true;
            }
            if (button != null && button.Enabled)
            {
                button.PerformClick();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            this.DropTrial();
            base.OnFormClosed(e);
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

        // The line under the source, worked out a moment after the text stops changing (as the FM4 window).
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
            this.sourceInfo.Text = PortWindowParts.DescribeSource(this.sourceBox.Text.Trim(), this.includeDlc == null || this.includeDlc.Checked, this.game, this.packFiles.Count, out problem);
            this.sourceInfo.ForeColor = problem ? ForzaTheme.Yellow : ForzaTheme.TextDim;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (this.busy)
            {
                e.Cancel = true;
            }
            base.OnFormClosing(e);
        }

        // A folder row as in the FM4 window: caption, box, Folder... (and Package... for the source).
        private TextBox FolderRow(Panel parent, string caption, int y, string value, bool packages)
        {
            Label label = new Label();
            label.Text = caption;
            label.Location = new Point(10, y + 4);
            label.AutoSize = true;
            TextBox box = new TextBox();
            box.Location = new Point(215, y);
            box.Width = parent.Width - 215 - 282;
            box.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            box.Text = value;
            Button browse = new Button();
            browse.Text = "Folder...";
            browse.Size = new Size(72, 24);
            browse.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            browse.Location = new Point(parent.Width - 276, y - 2);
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
            if (packages)
            {
                Button package = new Button();
                package.Text = "Package...";
                package.Size = new Size(72, 24);
                package.Anchor = AnchorStyles.Top | AnchorStyles.Right;
                package.Location = new Point(parent.Width - 200, y - 2);
                new ToolTip().SetToolTip(package, "DLC package files of the source game (Xbox 360): their cars are listed with the game's. Press again to add more.");
                package.Click += delegate { this.ChoosePackages(); };
                parent.Controls.Add(package);
            }
            return box;
        }

        private void ChoosePackages()
        {
            using (OpenFileDialog dialog = new OpenFileDialog())
            {
                dialog.Title = "DLC packages of the source game (Xbox 360 package files)";
                dialog.Multiselect = true;
                dialog.CheckFileExists = true;
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }
                foreach (string file in dialog.FileNames)
                {
                    if (!this.packFiles.Contains(file))
                    {
                        this.packFiles.Add(file);
                    }
                }
            }
            this.status.Text = this.packFiles.Count + " DLC package(s) added: Load Cars lists their cars with the source game's.";
            this.UpdateSourceInfo();
            if (Directory.Exists(this.sourceBox.Text) && Directory.Exists(this.targetBox.Text))
            {
                this.LoadCars();
            }
        }

        private void LoadCars()
        {
            string source = this.sourceBox.Text.Trim(), target = this.targetBox.Text.Trim();
            ForzaGame from = GameInfo.Detect(source);
            if ((from != ForzaGame.Motorsport4 && from != ForzaGame.Motorsport3 && from != ForzaGame.Motorsport2 && from != Other(this.game)) || GameInfo.Detect(target) != this.game)
            {
                MessageBox.Show(this, "The source must be a Forza Motorsport 2, 3, 4 or " + GameInfo.Name(Other(this.game)) + " folder and the target a " + GameInfo.Name(this.game) + " folder.\n\nFound: "
                    + (GameInfo.Name(from) ?? "no Forza game") + " and " + (GameInfo.Name(GameInfo.Detect(target)) ?? "no Forza game") + ".", this.Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            AppSettings.Set(this.key + ".Source", source);
            if (this.mode != PortMode.Dlc)
            {
                AppSettings.Set(this.key + ".Target", target);
            }
            if (this.mode == PortMode.Dlc && !this.packFilesKept)
            {
                this.packFilesKept = true;
                PortWindowParts.RestorePackFiles(this.key, source, this.packFiles);
            }
            List<string> files = new List<string>(this.packFiles);
            bool includeNow = this.includeDlc.Checked;
            string installedHere = this.XeniaContent();
            this.status.Text = "Reading the databases...";
            this.Background(delegate
            {
                StringBuilder notes = new StringBuilder();
                List<SourceCar> list = new List<SourceCar>();
                List<string[]> donorList = new List<string[]>();
                List<TargetCar> colourList = new List<TargetCar>();
                HashSet<string> inTarget = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                Dictionary<string, long> ported = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                Dictionary<long, string> engines = new Dictionary<long, string>();
                using (SqliteDatabase to = SqliteDatabase.FromBytes(File.ReadAllBytes(Db(target))))
                {
                    StringTable names = StringTableOrNull(target);
                    foreach (object[] row in to.Query("SELECT EngineID, MediaName FROM Data_Engine").Rows)
                    {
                        engines[Convert.ToInt64(row[0], CultureInfo.InvariantCulture)] = Convert.ToString(row[1], CultureInfo.InvariantCulture);
                    }
                    long ownMax = GameIdLimits.MaxCarBase(this.game);
                    foreach (object[] row in to.Query("SELECT MediaName, DisplayName, Id, MakeID, Year, (SELECT count(*) FROM Combo_Colors c WHERE c.Ordinal = Data_Car.Id) FROM Data_Car ORDER BY MediaName").Rows)
                    {
                        string media = row[0] as string;
                        if (media == null)
                        {
                            continue;
                        }
                        inTarget.Add(media);
                        long id = Convert.ToInt64(row[2], CultureInfo.InvariantCulture);
                        if (ownMax > 0 && id > ownMax && DlcCatalog.PackOf(this.game, media) == null)
                        {
                            ported[media] = id;     // a car a port added: Uninstall
                        }
                        string name = (names != null) ? names.Lookup("Data_Car", "DisplayName", row[1] as string) : null;
                        name = string.IsNullOrEmpty(name) ? media : name;
                        TargetCar own = new TargetCar();
                        own.MediaName = media;
                        own.Name = name;
                        own.Make = Number(row[3]);
                        own.Year = Number(row[4]);
                        own.Colours = Number(row[5]);
                        if (own.Colours > 0)
                        {
                            colourList.Add(own);
                        }
                        if (GamePaths.FindMedia(target, "cars", media) != null)
                        {
                            donorList.Add(new[] { media, name });
                        }
                    }
                }
                donorList.Sort(delegate(string[] x, string[] y) { return string.Compare(x[1], y[1], StringComparison.OrdinalIgnoreCase); });
                foreach (DlcCatalog.Pack official in DlcCatalog.All)
                {
                    if (official.Game == this.game)
                    {
                        official.Cars.ForEach(delegate(DlcCatalog.CarRow row) { inTarget.Add(row.MediaName); });
                    }
                }
                List<CarPort.Choice> makeList = CarPortForm.Makes(target);
                Dictionary<string, string> inPacks = PackCars(installedHere);
                this.ReadCars(source, null, "", list, inTarget, notes);
                // The packages chosen with Package..., then the source game's DLC installed in Xenia.
                List<DlcSource> packs = new List<DlcSource>();
                HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string file in files)
                {
                    try
                    {
                        seen.Add(Path.GetFullPath(file));
                        packs.Add(DlcSource.OpenPackage(file, true));
                    }
                    catch (Exception e)
                    {
                        notes.AppendLine(Path.GetFileName(file) + ": left out, " + e.Message);
                    }
                }
                string content = includeNow ? InstalledDlc.ContentFolder(from) : null;
                if (content != null)
                {
                    uint title = InstalledDlc.TitleId(from);
                    foreach (string file in Directory.GetFiles(content))
                    {
                        try
                        {
                            if (seen.Add(Path.GetFullPath(file)) && StfsReader.IsPackage(file))
                            {
                                DlcSource installed = DlcSource.OpenPackage(file, true);
                                if (installed.TitleId == title)
                                {
                                    packs.Add(installed);
                                }
                            }
                        }
                        catch (Exception e)
                        {
                            notes.AppendLine(Path.GetFileName(file) + ": left out, " + e.Message);
                        }
                    }
                    foreach (string folder in Directory.GetDirectories(content))
                    {
                        packs.AddRange(DlcSource.Find(folder));
                    }
                }
                foreach (DlcSource pack in packs)
                {
                    string label = !string.IsNullOrEmpty(pack.Title) ? pack.Title : Path.GetFileName(pack.Folder);
                    try
                    {
                        if (pack.Problem != null || pack.Game != from)
                        {
                            notes.AppendLine(label + ": left out, " + (pack.Problem ?? "not an " + CarPortToFh.GameName(from) + " package"));
                            continue;
                        }
                        string root = pack.Stage(notes);
                        this.ReadCars(root, root, label, list, inTarget, notes);
                        // the second disc's packages hold files only: their cars' rows are the game's own
                        foreach (string media in pack.CarFolders())
                        {
                            SourceCar own = list.Find(delegate(SourceCar c) { return c.NoFiles && string.Equals(c.MediaName, media, StringComparison.OrdinalIgnoreCase); });
                            if (own != null)
                            {
                                own.Root = root;
                                own.Dlc = label;
                                own.NoFiles = false;
                                own.GameRows = true;
                            }
                        }
                    }
                    catch (Exception e)
                    {
                        notes.AppendLine(label + ": left out, " + e.Message);
                    }
                }
                foreach (SourceCar car in list)
                {
                    inPacks.TryGetValue(car.MediaName, out car.InPack);
                    foreach (string name in new string[] { car.MediaName, Renamed(car.MediaName, from) })
                    {
                        long id;
                        if (ported.TryGetValue(name, out id))
                        {
                            car.PortId = id;
                            car.PortMedia = name;
                            break;
                        }
                    }
                }
                Dictionary<string, Color> badgeColors = PortWindowParts.ClassColors(source, target);
                return delegate
                {
                    this.sourceGame = from;
                    this.targetEngines = engines;
                    this.colourCars = colourList;
                    this.items.Clear();
                    this.cars.Columns[4].Text = "PI " + CarPortToFh.GameName(from);
                    this.Text = this.WindowTitle(CarPortToFh.GameName(from));
                    CarPortFm3Form.BadgeColors = badgeColors;
                    foreach (SourceCar car in list)
                    {
                        ListViewItem item = new ListViewItem(car.Id.ToString(CultureInfo.InvariantCulture));
                        item.Tag = car;
                        item.SubItems.Add(car.Name);
                        item.SubItems.Add((car.Year > 0) ? car.Year.ToString(CultureInfo.InvariantCulture) : "");
                        item.SubItems.Add(car.MediaName);
                        item.SubItems.Add((car.Pi >= 0) ? car.Pi.ToString("0.000", CultureInfo.InvariantCulture) : "");
                        item.SubItems.Add(car.Class);
                        item.SubItems.Add(car.Dlc);
                        item.SubItems.Add(car.TargetText);
                        item.ForeColor = RowColor(car);
                        this.items.Add(item);
                    }
                    donorList.Insert(0, new string[] { null, "the nearest " + this.tag + " car (the port chooses)" });
                    this.donors.Items.Clear();
                    foreach (string[] donor in donorList)
                    {
                        this.donors.Items.Add((donor[0] == null) ? donor[1] : donor[1] + "  (" + donor[0] + ")");
                    }
                    this.donors.Tag = donorList;
                    this.donors.SelectedIndex = 0;
                    this.FillChoices(makeList, donorList.GetRange(1, donorList.Count - 1));
                    this.Filter();
                    if (this.mode == PortMode.Dlc && this.packOffer.Text.Trim().Length == 0)
                    {
                        this.SuggestOffer();
                    }
                    this.status.Text = string.Format(CultureInfo.InvariantCulture, "{0} {2} cars, {1} {3} template cars. Choose a car.", list.Count, donorList.Count - 1, GameInfo.Name(from), this.tag);
                    if (notes.Length > 0)
                    {
                        this.report.Text = "DLC packages:\r\n" + notes.ToString().Replace("\r\n", "\n").Replace("\n", "\r\n");
                    }
                    if (this.mode == PortMode.Dlc)
                    {
                        this.RestorePack(list, source);
                    }
                };
            });
        }

        private static Color RowColor(SourceCar car)
        {
            return car.InTarget || car.NoFiles || car.PortId > 0 ? ForzaTheme.TextDim : car.Traffic ? ForzaTheme.Yellow : ForzaTheme.Text;
        }

        private static long Number(object value)
        {
            return (value == null || value is DBNull) ? 0 : Convert.ToInt64(value, CultureInfo.InvariantCulture);
        }

        // The name a car of another Forza takes beside FH's own car of the same name.
        internal static string Renamed(string media, ForzaGame from)
        {
            string suffix = "_" + CarPortToFh.GameName(from);
            return ((media.Length + suffix.Length <= 40) ? media : media.Substring(0, 40 - suffix.Length)) + suffix;
        }

        // car name -> the installed package that adds it (not the official ones: those are in DlcCatalog).
        private static Dictionary<string, string> PackCars(string content)
        {
            Dictionary<string, string> found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string file in Directory.Exists(content ?? "") ? Directory.GetFiles(content) : new string[0])
            {
                try
                {
                    if (!StfsReader.IsPackage(file))
                    {
                        continue;
                    }
                    Dictionary<string, string> marker = FhPack.Marker(file);
                    string label = (marker != null) ? marker["name"] : Path.GetFileName(file);
                    foreach (byte[] merge in ModCarDb.PackageMerges(file))
                    {
                        using (SqliteDatabase db = SqliteDatabase.FromBytes(merge))
                        {
                            foreach (object[] row in DbIds.HasTable(db, "Data_Car") ? db.Query("SELECT MediaName FROM Data_Car").Rows : new List<object[]>())
                            {
                                found[Convert.ToString(row[0], CultureInfo.InvariantCulture)] = label;
                            }
                        }
                    }
                }
                catch (Exception)
                {
                    // a package that cannot be read adds no name here; the port checks the installed ones itself
                }
            }
            return found;
        }

        // The cars of one FM4 folder or staged pack: those FH does not have under that name come first as new, the others are shown on request.
        private void ReadCars(string root, string packRoot, string pack, List<SourceCar> into, HashSet<string> inTarget, StringBuilder notes)
        {
            string db = (packRoot == null) ? Db(root) : null;
            byte[] data = null;
            if (packRoot != null)
            {
                data = DlcSource.IsStage(root) ? ReadStageMerge(root) : null;
            }
            else
            {
                data = File.ReadAllBytes(db);
            }
            if (data == null)
            {
                notes.AppendLine(pack + ": no database with cars");
                return;
            }
            StringTable names = StringTableOrNull(root);
            HashSet<string> listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (SourceCar already in into)
            {
                listed.Add(already.MediaName);
            }
            using (SqliteDatabase source = SqliteDatabase.FromBytes(data))
            {
                if (!DbIds.HasTable(source, "Data_Car"))
                {
                    return;
                }
                // the FM2 game folder: only the cars with a zip in Media\cars (step 1 lays the car out from it), as the FM4 window lists them
                bool needsZip = packRoot == null && GameInfo.Detect(root) == ForzaGame.Motorsport2;
                // an FM2 package's stage holds the whole FM2 database (the game's + the package's): only the package's own cars
                Dictionary<string, KeyValuePair<bool, string>> own = (packRoot != null && DlcSource.IsFm2Raw(root)) ? DlcSource.LazyCars(root) : null;
                // FH traffic cars (FH1 / FH2 folder or a staged FH package), yellow as in the FM4 window
                bool horizonSource = CarPortViaFm4.IsHorizon(root);
                Dictionary<string, KeyValuePair<bool, string>> lazy = horizonSource ? DlcSource.LazyCars(root) : null;
                int noFiles = 0;
                bool hasPi = false;
                bool hasCaliper = false;
                foreach (string column in source.Query("SELECT * FROM Data_Car LIMIT 0").Columns)
                {
                    hasPi |= string.Equals(column, "PerformanceIndex", StringComparison.OrdinalIgnoreCase);
                    hasCaliper |= string.Equals(column, "CaliperRGBFront", StringComparison.OrdinalIgnoreCase);
                }
                foreach (object[] row in source.Query("SELECT Id, MediaName, DisplayName, Year, " + (hasPi ? "PerformanceIndex" : "NULL") + ", " + (hasCaliper ? "CaliperRGBFront" : "NULL") + " FROM Data_Car ORDER BY Id").Rows)
                {
                    if (!(row[1] is string))
                    {
                        continue;
                    }
                    if (needsZip && GamePaths.FindMedia(root, "cars", (string) row[1]) == null)
                    {
                        noFiles++;
                        continue;
                    }
                    if (own != null && own.Count > 0 && !own.ContainsKey((string) row[1]))
                    {
                        continue;
                    }
                    if (!listed.Add((string) row[1]))
                    {
                        // the game's own row, or the same car in another package: listed once; but a car whose files are only here takes them from here
                        int at = (packRoot == null) ? -1 : into.FindIndex(delegate(SourceCar c) { return c.NoFiles && string.Equals(c.MediaName, (string) row[1], StringComparison.OrdinalIgnoreCase); });
                        if (at < 0 || !PackHas(root, (string) row[1]))
                        {
                            continue;
                        }
                        into.RemoveAt(at);
                    }
                    SourceCar car = new SourceCar();
                    car.Id = Convert.ToInt64(row[0], CultureInfo.InvariantCulture);
                    car.MediaName = (string) row[1];
                    string name = (names != null) ? names.Lookup("Data_Car", "DisplayName", row[2] as string) : null;
                    car.Name = string.IsNullOrEmpty(name) ? car.MediaName : name;
                    car.Year = (row[3] == null) ? 0 : Convert.ToInt64(row[3], CultureInfo.InvariantCulture);
                    car.Root = packRoot;
                    car.Dlc = pack;
                    car.NoFiles = packRoot == null && GamePaths.FindMedia(root, "cars", car.MediaName) == null;
                    car.InTarget = inTarget.Contains(car.MediaName);
                    car.Traffic = horizonSource && CarPortFm3Form.IsTraffic(root, car.MediaName, lazy);
                    if (row[4] != null && !(row[4] is DBNull))
                    {
                        // the PI and class badge the source game shows (D1); FH's are computed by the port (its log)
                        car.Pi = Convert.ToDouble(row[4], CultureInfo.InvariantCulture);
                        car.Class = CarPortForm.OwnClass(source, car.Pi, car.Id);
                    }
                    if (row[5] != null && !(row[5] is DBNull))
                    {
                        long rgb = Convert.ToInt64(row[5], CultureInfo.InvariantCulture);
                        car.CaliperRgb = (rgb >= 0 && rgb <= 0xFFFFFF) ? (int?) rgb : null;
                    }
                    into.Add(car);
                }
                if (noFiles > 0)
                {
                    notes.AppendLine(noFiles + " cars of the source database have no car zip in its folder: left out");
                }
            }
        }

        // The database with the car's rows.
        private string CarDb(SourceCar car)
        {
            return Db((car.Root == null || car.GameRows) ? this.sourceBox.Text.Trim() : car.Root);
        }

        // Whether a staged package holds the car's own files.
        private static bool PackHas(string root, string media)
        {
            return DlcSource.LazyCars(root).ContainsKey(media) || GamePaths.FindMedia(root, "cars", media) != null;
        }

        // A staged pack keeps its merge database under Media\db\patch (or the stage's own db): the first one with a Data_Car table.
        private static byte[] ReadStageMerge(string root)
        {
            string db = Db(root);
            if (File.Exists(db))
            {
                return File.ReadAllBytes(db);
            }
            return null;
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

        private void Filter()
        {
            string text = this.search.Text.Trim();
            List<ListViewItem> shown = new List<ListViewItem>();
            int hidden = 0;     // the cars the default filter hides, counted on the box as in the FM4 window (UF-001)
            foreach (ListViewItem item in this.items)
            {
                SourceCar car = (SourceCar) item.Tag;
                if (text.Length > 0 && item.SubItems[1].Text.IndexOf(text, StringComparison.OrdinalIgnoreCase) < 0 && car.MediaName.IndexOf(text, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }
                if ((car.InTarget || car.NoFiles) && !this.showInTarget.Checked)
                {
                    hidden++;
                    continue;
                }
                shown.Add(item);
            }
            this.showInTarget.Text = "Also show cars already in target" + ((hidden > 0) ? " (" + hidden + " hidden)" : "");
            this.showInTargetTip.SetToolTip(this.showInTarget, (hidden > 0) ? "Hidden now: " + hidden + " car(s) " + this.tag + " already has (the \"In " + this.tag + "\" column says which), or without files in the source folder.\nTick to show them." : "No car hidden.");
            PortWindowParts.FitFilter(this.search.Parent, this.search, this.showInTarget, this.includeDlc);
            this.cars.BeginUpdate();
            this.cars.Items.Clear();
            this.cars.Items.AddRange(shown.ToArray());
            this.cars.EndUpdate();
            this.UpdateButtons();
        }

        private string SelectedDonor()
        {
            List<string[]> list = this.donors.Tag as List<string[]>;
            return (list != null && this.donors.SelectedIndex > 0) ? list[this.donors.SelectedIndex][0] : null;     // the first one: null, the nearest car
        }

        // One car into 'folder' (OutputRoot; the FH folder is only read): the report, and the exception that stopped it (null: done).
        internal static string RunCar(string source, string packRoot, string target, string folder, string mediaName, string donor, CarPortToFh.Choices choices, long wantedId, out Exception error)
        {
            error = null;
            CarPortToFh port = new CarPortToFh();
            port.SourceRoot = source;
            port.PackRoot = packRoot;
            port.TargetRoot = target;
            port.OutputRoot = folder;
            port.MediaName = mediaName;
            port.DonorMediaName = donor;
            port.Chosen = choices;
            port.WantedCarId = wantedId;
            bool written = false;
            try
            {
                Directory.CreateDirectory(folder);
                written = packRoot != null && DlcSource.Materialize(packRoot, mediaName);
                port.Run();
            }
            catch (Exception e)
            {
                error = e;
            }
            finally
            {
                if (written)
                {
                    DlcSource.Release(packRoot, mediaName);
                }
            }
            return port.Report.ToString();
        }

        private void Port(bool installing)
        {
            SourceCar car = this.SelectedCar();
            if (car == null)
            {
                return;
            }
            string source = this.sourceBox.Text.Trim(), target = this.targetBox.Text.Trim(), donor = this.SelectedDonor();
            bool update = installing && car.PortId > 0;
            if (installing)
            {
                if (target.TrimEnd('\\').EndsWith("_Extracted", StringComparison.OrdinalIgnoreCase))
                {
                    MessageBox.Show(this, Path.GetFileName(target.TrimEnd('\\')) + " is the clean game and is never written: use a test copy (" + this.tag + "_Extracted_DEV).", this.Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                if (!XeniaGuard.Confirm(this, this.Text, "the " + GameInfo.Name(this.game) + " files"))
                {
                    return;
                }
                if (MessageBox.Show(this, "Install " + car.MediaName + " into\n" + target + "\n\n"
                    + (update ? "This car is already ported there (car " + car.PortId.ToString(CultureInfo.InvariantCulture) + ", " + car.PortMedia + "): it is UPDATED. The port is checked first; then the old port is uninstalled and the new one takes its id.\n\n" : "")
                    + (BackupPolicy.Enabled ? "Every file it replaces is saved to bak\\ first." : "Backups are off ([Backup] Enabled in ForzaStudio.ini): replaced files are NOT saved."),
                    this.Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
                {
                    return;
                }
            }
            string folder = Path.Combine(Path.GetTempPath(), "ForzaStudio\\CarPort" + this.tag + "\\" + car.MediaName + "_" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture));
            this.report.Text = string.Format("{0} {1} -> {2}, template {3}...\r\n", installing ? "Installing" : "Trial run:", car.MediaName, target, donor ?? "the nearest car");
            this.status.Text = car.Name + ": porting...";
            CarPortToFh.Choices choices = this.ChoicesFor(car);
            if (!installing && car.PortId > 0)
            {
                choices = WithName(choices, CheckName(car.PortMedia));      // the earlier port holds the name
            }
            this.Background(delegate
            {
                Exception error;
                string text;
                if (update)
                {
                    // the earlier port holds the name: the new one is tried under another name before the old one goes
                    CarUninstall old = new CarUninstall();
                    old.TargetRoot = target;
                    old.MediaName = car.PortMedia;
                    text = RunCar(source, car.Root, target, folder, car.MediaName, donor, WithName(choices, CheckName(car.PortMedia)), 0, out error);
                    if (error == null)
                    {
                        Directory.Delete(folder, true);
                        old.Run();
                        string saved = "UPDATE: the earlier port " + car.PortMedia + " (car " + car.PortId + ") uninstalled first, the new port takes its id:\r\n" + old.Report + "\r\n";
                        text = saved + RunCar(source, car.Root, target, folder, car.MediaName, donor, choices, car.PortId, out error);
                    }
                    else
                    {
                        text += "\r\nthe new port failed: " + car.PortMedia + " was left in " + target + " as it is.";
                    }
                }
                else
                {
                    text = RunCar(source, car.Root, target, folder, car.MediaName, donor, choices, 0, out error);
                }
                if (error == null && installing)
                {
                    text += "\r\nInstalled: " + CarPortFm3Form.CopyWithBackup(folder, target, car.MediaName) + " file(s) copied into " + target + ".";
                }
                else if (error == null)
                {
                    text += "\r\nTrial run only: the files are in " + folder;
                }
                else
                {
                    text += "\r\nFAILED: " + error.Message + ((error is NotSupportedException || error is InvalidOperationException) ? "" : "\r\n" + error.StackTrace);
                }
                string media = string.IsNullOrEmpty(choices.RenameTo) ? car.MediaName : choices.RenameTo;
                long id = (error == null && installing) ? PortedId(target, media) : 0;
                return delegate
                {
                    this.report.Text = Lines(text);
                    this.reviewOf[car.MediaName] = ReviewRows(car.Name, text, error);
                    this.FillReview(this.reviewOf[car.MediaName]);
                    this.status.Text = (error != null) ? car.MediaName + ": failed, see the report." : installing ? car.MediaName + " installed in " + this.tag + "." : car.MediaName + ": trial run OK.";
                    if (error == null && !installing)
                    {
                        this.trialFolder = folder;
                    }
                    if (error == null && installing)
                    {
                        car.PortId = Math.Max(1, id);
                        car.PortMedia = media;
                        car.InTarget = true;
                        this.RefreshRow(car);
                    }
                };
            });
        }

        // A name the target does not have, to try an update's port before the earlier one goes.
        private static string CheckName(string media)
        {
            return ((media.Length > 36) ? media.Substring(0, 36) : media) + "_UPD";
        }

        private static CarPortToFh.Choices WithName(CarPortToFh.Choices choices, string name)
        {
            CarPortToFh.Choices copy = choices.Copy();
            copy.RenameTo = name;
            return copy;
        }

        private static string Lines(string text)
        {
            return text.Replace("\r\n", "\n").Replace("\n", "\r\n");
        }

        private static long PortedId(string target, string mediaName)
        {
            using (SqliteDatabase db = SqliteDatabase.FromBytes(File.ReadAllBytes(Db(target))))
            {
                return Number(db.Scalar("SELECT Id FROM Data_Car WHERE MediaName = ? COLLATE NOCASE", mediaName));
            }
        }

        private SourceCar SelectedCar()
        {
            return (this.cars.SelectedItems.Count == 1) ? (SourceCar) this.cars.SelectedItems[0].Tag : null;
        }

        private void RefreshRow(SourceCar car)
        {
            foreach (ListViewItem item in this.items)
            {
                if (item.Tag == car)
                {
                    item.SubItems[7].Text = car.TargetText;
                    item.ForeColor = RowColor(car);
                }
            }
            this.Filter();
        }

        private void BuildUninstallButton(Panel options)
        {
            this.uninstall = new Button();
            this.uninstall.Text = "Uninstall...";
            this.uninstall.Size = new Size(100, 26);
            this.uninstall.Location = new Point(this.openTrial.Right + 6, this.install.Top);
            new ToolTip().SetToolTip(this.uninstall, "Take this ported car out of the " + this.tag + " folder again (never one of " + this.tag + "'s own cars): the report lists what goes first");
            this.uninstall.Click += delegate { this.Uninstall(); };
            options.Controls.Add(this.uninstall);
        }

        private void Uninstall()
        {
            SourceCar car = (this.cars.SelectedItems.Count == 1) ? (SourceCar) this.cars.SelectedItems[0].Tag : null;
            string target = this.targetBox.Text.Trim();
            if (car == null || car.PortId <= 0 || !Directory.Exists(target))
            {
                return;
            }
            CarUninstall job = new CarUninstall();
            job.TargetRoot = target;
            job.MediaName = car.PortMedia;
            this.report.Text = string.Format("Uninstall {0} (car {1}) from {2}: what goes\r\n", job.MediaName, car.PortId, target);
            this.status.Text = "Listing what goes with " + car.Name + "...";
            this.Background(delegate
            {
                List<string> plan = job.Plan();
                return delegate
                {
                    this.report.Text += string.Join("\r\n", plan.ToArray()) + "\r\n";
                    if (MessageBox.Show(this, string.Format("Uninstall {0} (car {1}, {2}) from the " + this.tag + " folder?\n\n{3}\n\nThe report lists every database row, string and file that goes (only what the port added and no other car uses). Every file is backed up first to\n{4}\n\nIf you own this car in an " + this.tag + " garage, sell it first: the saved car can crash the game.",
                        car.Name, car.PortId, car.PortMedia, target, job.BackupFolder), this.Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK)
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
                            if (string.Equals(car.PortMedia, car.MediaName, StringComparison.OrdinalIgnoreCase))
                            {
                                car.InTarget = false;
                            }
                            car.PortId = 0;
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
