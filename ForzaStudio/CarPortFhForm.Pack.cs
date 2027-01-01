namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Text;
    using System.Windows.Forms;

    // Create DLC Package for FH1 / FH2 (FhPack): the pack's list, Trial Pack (the cars ported one after the other into a stage built from what
    // the game really reads), then Build DLC Package (Xenia), Build for Xbox 360 or Add To Package from that stage.
    internal sealed partial class CarPortFhForm
    {
        private readonly List<PackItem> pack = new List<PackItem>();
        private TextBox xeniaBox;
        private Label xeniaInfo;
        private ListView packList;
        private TextBox packName;
        private TextBox packOffer;
        private TextBox packFirstCar;
        private Label packInfo;
        private Button addToPack;
        private Button removeFromPack;
        private Button newPack;
        private Button packTrial;
        private Button buildXenia;
        private Button buildXbox;
        private Button addToPackage;
        private Button removeXenia;
        private Button uninstall;
        private FhPack trialPack;       // the last Trial Pack's stage
        private bool packReady;         // it holds the pack as it is now

        private void UpdateButtons()
        {
            SourceCar selected = this.SelectedCar();
            // the FH1 <-> FH2 copy keeps the car's name: a car the target has cannot go beside it
            bool copy = this.sourceGame == Other(this.game), possible = selected != null && !selected.NoFiles && !(copy && (selected.InTarget || selected.PortId > 0));
            bool ready = !this.busy && possible && this.donors.SelectedIndex >= 0;
            this.trial.Enabled = ready;
            this.install.Enabled = ready;
            this.load.Enabled = !this.busy;
            this.openTrial.Enabled = !this.busy && this.trialFolder != null && Directory.Exists(this.trialFolder);
            if (this.digitalGauge != null)
            {
                this.EnableChoices(selected);
            }
            if (this.uninstall != null)
            {
                this.uninstall.Enabled = !this.busy && selected != null && selected.PortId > 0;
            }
            if (this.mode != PortMode.Dlc || this.removeXenia == null)
            {
                return;
            }
            bool content = this.XeniaContent() != null, named = this.packName.Text.Trim().Length > 0 && this.Offer() > 0;
            this.addToPack.Enabled = ready;
            this.removeFromPack.Enabled = !this.busy && this.packList.SelectedItems.Count == 1;
            this.newPack.Enabled = !this.busy && this.pack.Count > 0;
            this.packTrial.Enabled = !this.busy && this.pack.Count > 0;
            this.buildXenia.Enabled = !this.busy && this.packReady && content && named;
            this.buildXbox.Enabled = !this.busy && this.packReady && named;
            this.addToPackage.Enabled = !this.busy && this.packReady && content;
            this.removeXenia.Enabled = !this.busy && content && this.OfferInstalled();
            this.packInfo.Text = (this.pack.Count == 0) ? "Select a car on the left, choose its options, then Add (or double-click the car)."
                : !this.packReady ? this.pack.Count + " car(s): Trial Pack, then Build DLC Package."
                : "Trial done: Build DLC Package for Xenia, or the Xbox 360 package.";
        }

        private string offerSeen;       // the offer and folder the answer below is for
        private bool offerInstalled;

        // Whether a pack made here with the typed offer is in Xenia (the packages are opened only when something changed).
        private bool OfferInstalled()
        {
            string content = this.XeniaContent();
            int offer = this.Offer();
            if (content == null || offer == 0)
            {
                return false;
            }
            string seen = offer + "|" + string.Join("|", Directory.GetFiles(content));
            if (seen != this.offerSeen)
            {
                bool other;
                this.offerInstalled = FhPack.FindOffer(content, offer, out other) != null;
                this.offerSeen = seen;
            }
            return this.offerInstalled;
        }

        // The last trial is out of date: its stage goes.
        private void DropTrial()
        {
            this.packReady = false;
            FhPack old = this.trialPack;
            this.trialPack = null;
            if (old != null)
            {
                try
                {
                    old.Clean();
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }

        // Add / remove between the two lists, as in the FM4 window.
        private Panel BuildTransfer()
        {
            Panel transfer = new Panel();
            transfer.Dock = DockStyle.Left;
            transfer.Width = 112;
            this.addToPack = new Button();
            this.addToPack.Text = "Add  →";
            this.addToPack.Size = new Size(96, 30);
            this.addToPack.Click += delegate { this.AddToPack(); };
            new ToolTip().SetToolTip(this.addToPack, "Put the selected car, with its template car, into the pack (or double-click the car)");
            this.removeFromPack = new Button();
            this.removeFromPack.Text = "←  Remove";
            this.removeFromPack.Size = new Size(96, 30);
            this.removeFromPack.Click += delegate { this.RemoveFromPack(); };
            transfer.Controls.Add(this.addToPack);
            transfer.Controls.Add(this.removeFromPack);
            transfer.Layout += delegate
            {
                int middle = transfer.ClientSize.Height / 2;
                this.addToPack.Location = new Point(8, middle - 36);
                this.removeFromPack.Location = new Point(8, middle + 6);
            };
            this.cars.DoubleClick += delegate
            {
                if (this.addToPack.Enabled)
                {
                    this.AddToPack();
                }
            };
            return transfer;
        }

        // The pack (right): name, offer, the cars, then the Xenia folder and the actions from the bottom, as in the FM4 window.
        private Panel BuildPackPanel()
        {
            Panel packPanel = new Panel();
            packPanel.Dock = DockStyle.Fill;
            Label nameLabel = new Label();
            nameLabel.Text = "Name:";
            nameLabel.Location = new Point(8, 39);
            nameLabel.AutoSize = true;
            this.packName = new TextBox();
            this.packName.Location = new Point(58, 37);
            this.packName.Width = 300;
            this.packName.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            this.packName.Text = AppSettings.Get(this.key + ".PackName", "ForzaStudio EVO pack");
            this.packName.TextChanged += delegate { AppSettings.Set(this.key + ".PackName", this.packName.Text); this.UpdateButtons(); };
            Label offerLabel = new Label();
            offerLabel.Text = "Offer id:";
            offerLabel.Location = new Point(8, 69);
            offerLabel.AutoSize = true;
            this.packOffer = new TextBox();
            this.packOffer.Location = new Point(58, 66);
            this.packOffer.Width = 70;
            this.packOffer.MaxLength = 5;
            this.packOffer.Text = AppSettings.Get(this.key + ".PackOffer", "");
            this.packOffer.TextChanged += delegate { AppSettings.Set(this.key + ".PackOffer", this.packOffer.Text.Trim()); this.UpdateButtons(); };
            new ToolTip().SetToolTip(this.packOffer, "The package's offer number (1-65535). A pack made here with this number already in Xenia is replaced by the build; the number of another package is refused.");
            Button suggest = new Button();
            suggest.Text = "Free";
            suggest.Location = new Point(134, 65);
            suggest.Size = new Size(46, 24);
            new ToolTip().SetToolTip(suggest, "Put the first number the game's database and Xenia's packages do not use");
            suggest.Click += delegate { this.SuggestOffer(); };
            this.BuildFirstCarRow(packPanel);     // D4: First car id + Free
            this.packList = new ListView();
            this.packList.Location = new Point(8, 100);
            this.packList.Size = new Size(350, 150);
            this.packList.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            this.packList.View = View.Details;
            this.packList.FullRowSelect = true;
            this.packList.MultiSelect = false;
            this.packList.HideSelection = false;
            this.packList.Columns.Add("Car", 140);
            this.packList.Columns.Add("Media name", 120);
            this.packList.Columns.Add("Template", 100);
            this.packList.Columns.Add("Review", 70);     // after Trial Pack: "ok" / "N to see", as the FM4 window (user 2026-11-29)
            this.packList.SelectedIndexChanged += delegate { this.UpdateButtons(); this.ShowPackReview(); };
            CarPortFm3Form.StyleList(this.packList);

            this.newPack = PackButton(packPanel, "New Pack", 8, 0, 100);
            this.newPack.Click += delegate { this.NewPack(); };
            Label xeniaLabel = new Label();
            // Xenia is set in one place only, Tools > Settings > Folders (user 2026-11-08): here it is shown, with a way there,
            // as in the FM4 window (2026-11-28; was a box to type in with a "..." button).
            xeniaLabel.Text = "Xenia (DLC packs):";
            xeniaLabel.AutoSize = true;
            this.xeniaBox = new TextBox();
            this.xeniaBox.Width = 312;
            this.xeniaBox.ReadOnly = true;
            this.xeniaBox.TabStop = false;
            this.xeniaBox.BorderStyle = BorderStyle.None;
            this.xeniaBox.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            this.xeniaBox.Text = AppSettings.Get(SettingsForm.XeniaKey, "");
            this.xeniaInfo = new Label();
            this.xeniaInfo.AutoEllipsis = true;
            this.xeniaInfo.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            Button xeniaBrowse = new Button();
            xeniaBrowse.Text = "Settings...";
            xeniaBrowse.Size = new Size(80, 24);
            xeniaBrowse.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            new ToolTip().SetToolTip(xeniaBrowse, "Tools > Settings > Folders: the game folders and Xenia");
            xeniaBrowse.Click += delegate
            {
                if (PortWindowParts.OpenFolderSettings(this))
                {
                    this.xeniaBox.Text = AppSettings.Get(SettingsForm.XeniaKey, "");
                    PortWindowParts.FillSourceGames(this.sourceBox, this.game);
                    this.UpdateXeniaInfo();
                    this.UpdateSourceInfo();
                    this.UpdateButtons();
                }
            };
            this.xeniaBox.Visible = false;      // holds the folder for XeniaContent(); the label shows it
            packPanel.Controls.Add(this.xeniaInfo);
            this.UpdateXeniaInfo();
            this.packTrial = PackButton(packPanel, "Trial Pack", 8, 0, 100);
            this.packTrial.Click += delegate { this.RunPackTrial(); };
            this.buildXenia = PackButton(packPanel, "Build DLC Package", 114, 0, 130);
            this.buildXenia.Click += delegate { this.BuildForXenia(); };
            this.removeXenia = PackButton(packPanel, "Remove Pack", 250, 0, 108);
            this.removeXenia.Click += delegate { this.RemoveFromXenia(); };
            this.buildXbox = PackButton(packPanel, "Build for Xbox 360...", 8, 0, 238);
            this.addToPackage = PackButton(packPanel, "Add To Package...", 250, 0, 120);     // the last Trial Pack's cars into a package already in Xenia
            new ToolTip().SetToolTip(this.addToPackage, "Put the cars of the last Trial Pack into a package made with this window that is already in Xenia: it keeps its offer, name and cars");
            this.addToPackage.Click += delegate { this.AddToPackage(); };
            this.buildXbox.Click += delegate { this.BuildForXbox(); };
            this.packInfo = new Label();
            this.packInfo.Size = new Size(350, 48);
            this.packInfo.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            this.packInfo.ForeColor = SystemColors.GrayText;
            packPanel.Controls.Add(this.packInfo);
            packPanel.Controls.Add(xeniaLabel);
            packPanel.Controls.Add(this.xeniaBox);
            packPanel.Controls.Add(xeniaBrowse);
            packPanel.Controls.Add(nameLabel);
            packPanel.Controls.Add(this.packName);
            packPanel.Controls.Add(offerLabel);
            packPanel.Controls.Add(this.packOffer);
            packPanel.Controls.Add(suggest);
            packPanel.Controls.Add(this.packList);
            packPanel.Controls.Add(CarPortForm.SectionHeader("DLC pack (Xenia / Xbox 360)"));
            packPanel.Layout += delegate
            {
                int h = packPanel.ClientSize.Height;
                int w = packPanel.ClientSize.Width;
                int up = (h < PortWindowParts.LowPackPanel) ? 32 : 0;
                this.packInfo.Bounds = new Rectangle(8, h - 52 + up, w - 16, 48 - up);
                this.buildXbox.Top = this.addToPackage.Top = h - 84 + up;
                this.packTrial.Top = this.buildXenia.Top = this.removeXenia.Top = h - 116 + up;
                this.xeniaInfo.Bounds = new Rectangle(8, h - 146 + up, w - 104, 20);
                xeniaBrowse.Location = new Point(w - 88, h - 150 + up);
                xeniaLabel.Location = new Point(8, h - 168 + up);
                this.newPack.Location = (up > 0) ? new Point(w - 196, h - 176 + up) : new Point(8, h - 204);
                this.packName.Width = w - 76;
                this.packList.Bounds = new Rectangle(8, this.packList.Top, w - 16, Math.Max(40, h - ((up > 0) ? 148 : 212) - this.packList.Top));
            };
            return packPanel;
        }

        private void BuildFirstCarRow(Panel panel)
        {
            Label label = new Label();
            label.Text = "First car id:";
            label.Location = new Point(190, 69);
            label.AutoSize = true;
            this.packFirstCar = new TextBox();
            this.packFirstCar.Location = new Point(262, 66);
            this.packFirstCar.Width = 50;
            this.packFirstCar.MaxLength = 6;
            this.packFirstCar.Text = AppSettings.Get(this.key + ".PackFirstCar", "");
            this.packFirstCar.TextChanged += delegate
            {
                AppSettings.Set(this.key + ".PackFirstCar", this.packFirstCar.Text.Trim());
                this.DropTrial();
                this.UpdateButtons();
            };
            new ToolTip().SetToolTip(this.packFirstCar, "The pack's first car id: the cars take the next free ones from it, never one of the " + this.tag + " folder or of another installed pack (empty: the first free id)");
            Button free = new Button();
            free.Text = "Free";
            free.Location = new Point(316, 65);
            free.Size = new Size(46, 24);
            new ToolTip().SetToolTip(free, "Put the first car id above " + this.tag + "'s own that neither the " + this.tag + " folder nor an installed pack uses");
            free.Click += delegate { this.SuggestFirstCar(); };
            panel.Controls.Add(label);
            panel.Controls.Add(this.packFirstCar);
            panel.Controls.Add(free);
        }

        private long FirstCar()
        {
            long id;
            return (this.packFirstCar != null && long.TryParse(this.packFirstCar.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0) ? id : 0;
        }

        // The first id above the game's, the folder's and the installed packages'.
        private void SuggestFirstCar()
        {
            string target = this.targetBox.Text.Trim();
            if (!File.Exists(Db(target)))
            {
                return;
            }
            try
            {
                string content = this.XeniaContent();
                long id = Math.Max(DbIds.InstallFirstCar, GameIdLimits.MaxCar(this.game) + 1);
                using (SqliteDatabase db = SqliteDatabase.FromBytes(File.ReadAllBytes(Db(target))))
                {
                    id = Math.Max(id, Number(db.Scalar("SELECT max(Id) FROM Data_Car")) + 1);
                }
                foreach (string file in (content == null) ? new string[0] : Directory.GetFiles(content))
                {
                    foreach (byte[] merge in StfsReader.IsPackage(file) ? ModCarDb.PackageMerges(file) : new List<byte[]>())
                    {
                        using (SqliteDatabase db = SqliteDatabase.FromBytes(merge))
                        {
                            id = Math.Max(id, DbIds.HasTable(db, "Data_Car") ? Number(db.Scalar("SELECT max(Id) FROM Data_Car")) + 1 : 0);
                        }
                    }
                }
                this.packFirstCar.Text = id.ToString(CultureInfo.InvariantCulture);
            }
            catch (Exception e)
            {
                this.status.Text = "The free car id was not found: " + e.Message;
            }
        }

        // The Xenia line of the pack panel: the folder of Settings and whether it is there (as the FM4 window).
        private void UpdateXeniaInfo()
        {
            bool problem;
            this.xeniaInfo.Text = PortWindowParts.XeniaInfo(out problem);
            this.xeniaInfo.ForeColor = problem ? ForzaTheme.Yellow : ForzaTheme.TextDim;
        }

        private static Button PackButton(Panel parent, string text, int x, int y, int width)
        {
            Button button = new Button();
            button.Text = text;
            button.Size = new Size(width, 26);
            button.Location = new Point(x, y);
            button.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            parent.Controls.Add(button);
            return button;
        }

        private void SuggestOffer()
        {
            Cursor previous = this.Cursor;
            this.Cursor = Cursors.WaitCursor;
            try
            {
                this.packOffer.Text = ModPack.FreeOfferHorizon(this.XeniaContent()).ToString(CultureInfo.InvariantCulture);
            }
            catch (Exception e)
            {
                this.status.Text = "No free offer found: " + e.Message;
            }
            finally
            {
                this.Cursor = previous;
            }
        }

        private string TitleId
        {
            get { return InstalledDlc.TitleId(this.game).ToString("X8", CultureInfo.InvariantCulture); }
        }

        // The game's package folder in Xenia, or null (Xenia not set, or the game never started in it).
        private string XeniaContent()
        {
            string xenia = (this.xeniaBox == null) ? AppSettings.Get(SettingsForm.XeniaKey, "").Trim() : this.xeniaBox.Text.Trim();
            if (xenia.Length == 0 || !Directory.Exists(xenia))
            {
                return null;
            }
            try
            {
                return DlcPackage.XeniaContent(xenia, this.TitleId);
            }
            catch (Exception)
            {
                return null;
            }
        }

        // New Pack: the list and the trial start over.
        private void NewPack()
        {
            this.pack.Clear();
            this.PackChanged();
            this.report.Clear();
        }

        private int Offer()
        {
            int offer;
            return int.TryParse(this.packOffer.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out offer) && offer > 0 && offer < 0xFFFF ? offer : 0;
        }

        private void AddToPack()
        {
            if (this.cars.SelectedItems.Count != 1)
            {
                return;
            }
            SourceCar car = (SourceCar) this.cars.SelectedItems[0].Tag;
            if (this.pack.Exists(delegate(PackItem item) { return string.Equals(item.Car.MediaName, car.MediaName, StringComparison.OrdinalIgnoreCase); }))
            {
                this.status.Text = car.MediaName + " is in the pack already.";
                return;
            }
            PackItem added = new PackItem();
            added.Car = car;
            added.Donor = this.SelectedDonor();
            added.Choices = this.ChoicesFor(car);
            this.pack.Add(added);
            this.PackChanged();
        }

        private void RemoveFromPack()
        {
            if (this.packList.SelectedItems.Count != 1)
            {
                return;
            }
            this.pack.Remove((PackItem) this.packList.SelectedItems[0].Tag);
            this.PackChanged();
        }

        // The pack's cars changed: the trial is out of date.
        private void PackChanged()
        {
            this.DropTrial();
            this.FillPackList();
            this.status.Text = this.pack.Count + " car(s) in the pack. Trial Pack next.";
            this.SavePack();      // D5: the pack is remembered between sessions
            this.UpdateButtons();
        }

        // The pack's rows; Review = the Review tab's count of the car's last Trial Pack, as the FM4 window's pack list:
        // empty before a trial, "ok" with nothing to fix, else "N to see" (user 2026-11-29).
        private void FillPackList()
        {
            PackItem selected = (this.packList.SelectedItems.Count == 1) ? (PackItem) this.packList.SelectedItems[0].Tag : null;
            this.packList.BeginUpdate();
            this.packList.Items.Clear();
            foreach (PackItem item in this.pack)
            {
                ListViewItem row = new ListViewItem(item.Car.Name);
                row.Tag = item;
                row.SubItems.Add(item.Car.MediaName);
                row.SubItems.Add(item.Donor ?? "nearest");
                row.SubItems.Add(CarPortFm3Form.ReviewText(item.Review));
                row.Selected = item == selected;
                this.packList.Items.Add(row);
            }
            this.packList.EndUpdate();
        }

        private void ShowPackReview()
        {
            List<string[]> known;
            if (this.packList.SelectedItems.Count == 1 && this.reviewOf.TryGetValue(((PackItem) this.packList.SelectedItems[0].Tag).Car.MediaName, out known))
            {
                this.FillReview(known);
            }
        }

        // Every car of the list into a new stage; replaced: the installed package the pack takes the place of, or null. Off the UI thread.
        // reviews: each car's lines to see. On an error the stage is removed.
        private FhPack MakeStage(List<PackItem> items, List<CarMakeSpec> makes, string source, string target, string content, string replaced, long firstCar, Dictionary<string, List<string[]>> reviews, StringBuilder text)
        {
            string stage = Path.Combine(Path.GetTempPath(), "ForzaStudio\\Pack" + this.tag + "\\pack_" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture));
            FhPack made = new FhPack(this.game, target, content, stage, replaced);
            made.FirstCarId = firstCar;
            string now = "the game's database";
            try
            {
                made.Prepare();
                foreach (CarMakeSpec make in makes)
                {
                    now = "make " + make.Name;
                    made.AddMake(make);
                }
                foreach (PackItem item in items)
                {
                    now = item.Car.MediaName;
                    made.Report.AppendLine().AppendLine("=== " + item.Car.Name + " (" + item.Car.MediaName + "), template " + (item.Donor ?? "the nearest car"));
                    Exception stopped = null;
                    try
                    {
                        made.AddCar(source, item.Car.Root, item.Car.MediaName, item.Donor, item.Choices);
                    }
                    catch (Exception e)
                    {
                        stopped = e;
                    }
                    reviews[item.Car.MediaName] = ReviewRows(item.Car.Name, made.LastReport, stopped);
                    if (stopped != null)
                    {
                        throw stopped;
                    }
                }
                text.Append(made.Report);
                return made;
            }
            catch (Exception e)
            {
                text.Append(made.Report);
                made.Clean();
                throw new InvalidOperationException(now + ": " + e.Message, e);
            }
        }

        // The pack items with what the window knows now (the Upgrades tab may have changed after Add).
        private List<PackItem> ItemsNow()
        {
            foreach (PackItem item in this.pack)
            {
                this.Complete(item.Choices, item.Car);
            }
            return new List<PackItem>(this.pack);
        }

        // The installed pack of this offer (null: none); false when the number belongs to a package not made here.
        private bool OfferFree(string content, int offer, out string replaced)
        {
            bool other;
            List<string> packs = FhPack.FindOffers(content, offer, out other);
            replaced = packs.Count > 0 ? packs[0] : null;
            if (other)
            {
                MessageBox.Show(this, "Offer " + offer + " is the number of a package in Xenia that was not made with Create DLC Package: it is never replaced.\n\nChoose another number (Free).", this.Text, MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
            }
            if (!other && packs.Count > 1 && !this.KeepNewest(packs))
            {
                return false;
            }
            return !other;
        }

        // Two packs with one offer, left by Build for Xbox 360 into Xenia's own folder before 2027-01-02: the newest stays (packs: newest first).
        private bool KeepNewest(List<string> packs)
        {
            string newest = FhPack.Marker(packs[0])["cars"].Replace(",", ", ");
            string older = string.Join("\n", packs.Skip(1).Select(p => FhPack.Marker(p)["cars"].Replace(",", ", ")).ToArray());
            if (MessageBox.Show(this, "Xenia has " + packs.Count + " packs with the same offer.\n\nKeep the newest one:\n" + newest + "\n\nand delete:\n" + older + "\n\n"
                + (BackupPolicy.Enabled ? "What is deleted is kept in bak\\ first." : "Backups are off: what is deleted is not kept."), this.Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes
                || !XeniaGuard.Confirm(this, this.Text, this.tag + "'s DLC packages"))
            {
                return false;
            }
            foreach (string pack in packs.Skip(1))
            {
                if (BackupPolicy.Enabled)
                {
                    string backup = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "bak");
                    Directory.CreateDirectory(backup);
                    BackupPolicy.Copy(pack, Path.Combine(backup, DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + "_bak_" + Path.GetFileName(pack)));
                }
                File.Delete(pack);
            }
            return true;
        }

        private void RunPackTrial()
        {
            string source = this.sourceBox.Text.Trim(), target = this.targetBox.Text.Trim(), content = this.XeniaContent(), replaced;
            if (this.pack.Count == 0 || !this.OfferFree(content, this.Offer(), out replaced))
            {
                return;
            }
            this.DropTrial();
            List<PackItem> items = this.ItemsNow();
            List<CarMakeSpec> makes = new List<CarMakeSpec>(this.pendingMakes);
            long firstCar = this.FirstCar();
            this.report.Text = string.Format("Pack trial: {0} car(s){1}\r\n", items.Count, (replaced == null) ? "" : ", in place of the pack with offer " + this.Offer());
            this.status.Text = "Trial Pack: " + items.Count + " car(s)...";
            this.Background(delegate
            {
                StringBuilder text = new StringBuilder();
                Dictionary<string, List<string[]>> reviews = new Dictionary<string, List<string[]>>(StringComparer.OrdinalIgnoreCase);
                FhPack made = null;
                string failed = null;
                try
                {
                    made = this.MakeStage(items, makes, source, target, content, replaced, firstCar, reviews, text);
                }
                catch (Exception e)
                {
                    failed = e.Message;
                }
                return delegate
                {
                    List<string[]> all = new List<string[]>();
                    foreach (PackItem item in this.pack)
                    {
                        List<string[]> rows;
                        item.Review = reviews.TryGetValue(item.Car.MediaName, out rows) ? rows.Count : -1;
                        if (rows != null)
                        {
                            this.reviewOf[item.Car.MediaName] = rows;
                            all.AddRange(rows);
                        }
                    }
                    this.FillPackList();
                    this.FillReview(all);
                    this.trialPack = made;
                    this.packReady = made != null;
                    this.report.Text += Lines(text.ToString()) + ((failed != null) ? "\r\nFAILED: " + failed + "\r\n" : "\r\npack trial done\r\n");
                    this.status.Text = (failed != null) ? "The trial failed, see the report. Change that car's options or take it out of the pack." : "Trial done: name the pack, then Build DLC Package or Build for Xbox 360.";
                    this.report.SelectionStart = this.report.TextLength;
                    this.report.ScrollToCaret();
                };
            });
        }

        // The trial was made beside the packages installed then: when the offer now names another one, the cars' ids and names may not fit.
        private bool TrialFits(string replaced)
        {
            if (string.Equals(replaced, this.trialPack.Replaced, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            this.DropTrial();
            this.status.Text = "The offer now names another package than at the trial: Trial Pack again.";
            this.UpdateButtons();
            return false;
        }

        private void BuildForXenia()
        {
            string content = this.XeniaContent(), name = this.packName.Text.Trim(), replaced;
            int offer = this.Offer();
            if (content == null || !this.packReady || offer == 0 || name.Length == 0 || !this.OfferFree(content, offer, out replaced) || !this.TrialFits(replaced)
                || !XeniaGuard.Confirm(this, this.Text, this.tag + "'s DLC packages"))
            {
                return;
            }
            this.RunBuild(offer, name, content, null, replaced, "Pack " + name + " built for Xenia (offer " + offer + ").", "Start " + this.tag + " in Xenia.");
        }

        private void BuildForXbox()
        {
            string name = this.packName.Text.Trim(), replaced, settings = "CarPort.XboxOut." + this.tag, output;
            int offer = this.Offer();
            if (!this.packReady || offer == 0 || name.Length == 0 || !this.OfferFree(this.XeniaContent(), offer, out replaced) || !this.TrialFits(replaced))
            {
                return;
            }
            using (FolderBrowserDialog dialog = new FolderBrowserDialog())
            {
                dialog.Description = "Folder for the Xbox 360 package file (saved directly in it)";
                string start = DlcPackage.PackageOutputStart(settings, this.TitleId);
                if (start != null)
                {
                    dialog.SelectedPath = start;
                }
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }
                output = dialog.SelectedPath;
            }
            string foreign = DlcPackage.ForeignTitleFolder(output, this.TitleId);
            if (foreign != null)
            {
                MessageBox.Show(this, output + " is the content folder of another game (title " + foreign + ").\n\nThis is a " + GameInfo.Name(this.game) + " package (title " + this.TitleId + "): choose its own folder.", this.Text, MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
                return;
            }
            AppSettings.Set(settings, output);
            string xenia = this.XeniaContent();
            if (xenia != null && string.Equals(Path.GetFullPath(output).TrimEnd('\\'), Path.GetFullPath(xenia).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            {
                // Xenia's own folder: as Build DLC Package, in place of the pack with this offer
                if (XeniaGuard.Confirm(this, this.Text, this.tag + "'s DLC packages"))
                {
                    this.RunBuild(offer, name, xenia, null, replaced, "Pack " + name + " built for Xenia (offer " + offer + ").", "Start " + this.tag + " in Xenia.");
                }
                return;
            }
            this.RunBuild(offer, name, null, output, replaced, "Xbox 360 package built in " + output, "");
        }

        // One package from the trial's stage: into Xenia's content folder (content) or into 'output'.
        private void RunBuild(int offer, string name, string content, string output, string replaced, string done, string next)
        {
            FhPack made = this.trialPack;
            this.report.Text = string.Format("Building the pack \"{0}\" (offer {1}) into {2}\r\n", name, offer, content ?? output);
            this.status.Text = "Building the package...";
            this.Background(delegate
            {
                string error = null, work = Path.Combine(Path.GetTempPath(), "ForzaStudio\\Build" + this.tag + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture));
                made.Report.Length = 0;
                try
                {
                    string file = made.Build(offer, name, output ?? work, null);
                    if (content != null)
                    {
                        made.Replaced = FhPack.Install(file, content, replaced);     // built again from this trial: in place of this one
                    }
                }
                catch (Exception e)
                {
                    error = e.Message;
                }
                finally
                {
                    if (Directory.Exists(work))
                    {
                        Directory.Delete(work, true);
                    }
                }
                return delegate
                {
                    this.report.Text += Lines(made.Report.ToString()) + ((error != null) ? "\r\nFAILED: " + error + "\r\n" : "\r\nDone. " + next + "\r\n");
                    this.status.Text = (error != null) ? "The package failed, see the report." : done;
                };
            });
        }

        // The last Trial Pack's cars into a package made here that is already in Xenia.
        private void AddToPackage()
        {
            string content = this.XeniaContent(), source = this.sourceBox.Text.Trim(), target = this.targetBox.Text.Trim();
            if (!this.packReady || content == null)
            {
                return;
            }
            List<object[]> rows = new List<object[]>();
            foreach (string file in Directory.GetFiles(content))
            {
                Dictionary<string, string> marker = FhPack.Marker(file);
                if (marker != null)
                {
                    rows.Add(new object[] { file, marker["name"], marker["offer"], marker["cars"].Replace(",", ", ") });
                }
            }
            if (rows.Count == 0)
            {
                MessageBox.Show(this, "Xenia's " + this.tag + " content folder has no package made with Create DLC Package:\n" + content, this.Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string into;
            using (PickDialog dialog = new PickDialog(this.Text + " - choose the package", new string[] { "Path", "Package", "Offer", "Cars" }, new int[] { 0, 220, 60, 300 }, rows, null))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK || dialog.SelectedKey == null)
                {
                    return;
                }
                into = Convert.ToString(dialog.SelectedKey, CultureInfo.InvariantCulture);
            }
            bool other;
            List<string> same = FhPack.FindOffers(content, int.Parse(FhPack.Marker(into)["offer"], CultureInfo.InvariantCulture), out other);
            if (same.Count > 1)
            {
                if (!this.KeepNewest(same))
                {
                    return;
                }
                into = same[0];
            }
            string label = Convert.ToString(rows.Find(delegate(object[] r) { return string.Equals((string) r[0], into, StringComparison.OrdinalIgnoreCase); })[1], CultureInfo.InvariantCulture);
            if (MessageBox.Show(this, "Add the " + this.pack.Count + " car(s) of the last Trial Pack to the package \"" + label + "\"?\n\nIt keeps its offer, its name and its cars; the new cars' rows, strings and files are added. "
                + (BackupPolicy.Enabled ? "The original is kept in bak\\ first." : "Backups are off: the original is not kept."), this.Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes
                || !XeniaGuard.Confirm(this, this.Text, this.tag + "'s DLC packages"))
            {
                return;
            }
            FhPack made = this.trialPack;
            List<PackItem> items = this.ItemsNow();
            List<CarMakeSpec> makes = new List<CarMakeSpec>(this.pendingMakes);
            long firstCar = this.FirstCar();
            this.status.Text = "Adding the cars to " + label + "...";
            this.Background(delegate
            {
                StringBuilder text = new StringBuilder("Add To Package: " + label + "\r\n");
                string failed = null, work = Path.Combine(Path.GetTempPath(), "ForzaStudio\\Add" + this.tag + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture));
                FhPack own = null;
                try
                {
                    FhPack from = made;
                    if (made.Replaced != null || same.Count > 1)
                    {
                        // that trial left an installed pack out, or read one deleted now; this package must be read with every other one in place
                        from = own = this.MakeStage(items, makes, source, target, content, null, firstCar, new Dictionary<string, List<string[]>>(), text);
                    }
                    from.Report.Length = 0;
                    string file = from.Build(0, null, work, null, into);
                    text.Append(from.Report);
                    if (BackupPolicy.Enabled)
                    {
                        string backup = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "bak");
                        Directory.CreateDirectory(backup);
                        BackupPolicy.Copy(into, Path.Combine(backup, DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + "_bak_" + Path.GetFileName(into)));
                    }
                    FhPack.Install(file, content, into);
                }
                catch (Exception e)
                {
                    failed = e.Message;
                }
                finally
                {
                    if (own != null)
                    {
                        own.Clean();
                    }
                    if (Directory.Exists(work))
                    {
                        Directory.Delete(work, true);
                    }
                }
                return delegate
                {
                    this.report.Text = ((failed != null) ? "ADD TO PACKAGE FAILED: " + failed + "\r\nThe package was not changed.\r\n\r\n" : "") + Lines(text.ToString());
                    this.status.Text = (failed != null) ? "Add To Package failed: " + failed : "The cars are in " + label + ". Start " + this.tag + " in Xenia.";
                    if (failed == null)
                    {
                        this.DropTrial();       // its cars are installed now
                    }
                };
            });
        }

        private void RemoveFromXenia()
        {
            string content = this.XeniaContent(), package;
            int offer = this.Offer();
            if (content == null || offer == 0 || !this.OfferFree(content, offer, out package))
            {
                return;
            }
            if (package == null)
            {
                this.status.Text = "No pack with offer " + offer + " in Xenia.";
                return;
            }
            Dictionary<string, string> marker = FhPack.Marker(package);
            if (!XeniaGuard.Confirm(this, this.Text, this.tag + "'s DLC packages")
                || MessageBox.Show(this, "Delete the pack \"" + marker["name"] + "\" (offer " + offer + ") from Xenia?\n\nCars: " + marker["cars"].Replace(",", ", ") + "\n" + package + "\n\nIf you own one of these cars in a garage, sell it first: the saved car can crash the game.", this.Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
            {
                return;
            }
            File.Delete(package);
            this.DropTrial();
            this.status.Text = "Pack " + offer + " removed from Xenia.";
            this.UpdateButtons();
        }

        #region The pack kept between sessions

        private const char PackField = '|';

        private void SavePack()
        {
            AppSettings.Set(this.key + ".PackSource", this.sourceBox.Text.Trim());
            PortWindowParts.KeepPackFiles(this.key, this.packFiles, this.pack.Exists(delegate(PackItem i) { return !string.IsNullOrEmpty(i.Car.Dlc); }));
            int old;
            int.TryParse(AppSettings.Get(this.key + ".PackCars", "0"), NumberStyles.None, CultureInfo.InvariantCulture, out old);
            for (int i = 0; i < Math.Max(old, this.pack.Count); i++)
            {
                string[] fields = new string[0];
                if (i < this.pack.Count)
                {
                    PackItem item = this.pack[i];
                    CarPortToFh.Choices c = item.Choices;
                    Dictionary<string, object> chosen;
                    this.fixes.TryGetValue(item.Car.MediaName, out chosen);
                    fields = new string[]
                    {
                        item.Car.MediaName, item.Car.Dlc ?? "", item.Donor ?? "", c.Arcade ? "1" : "0", c.MakeId.HasValue ? c.MakeId.Value.ToString(CultureInfo.InvariantCulture) : "", c.SoundFrom ?? "",
                        (c.Brakes != null) ? c.Brakes.ToString() : "", CarPortFm3Form.FixesText(chosen), c.Price.HasValue ? c.Price.Value.ToString(CultureInfo.InvariantCulture) : "",
                        c.Tires, c.DigitalGauge ? "1" : "0", c.ColoursFrom ?? "", c.NightColour ?? ""
                    };
                }
                AppSettings.Set(this.key + ".PackCar" + i.ToString(CultureInfo.InvariantCulture), string.Join(PackField.ToString(), fields));
            }
            AppSettings.Set(this.key + ".PackCars", this.pack.Count.ToString(CultureInfo.InvariantCulture));
        }

        // After Load Cars: the pack saved for this source folder (another source: an empty pack, the saved one left as it is).
        private void RestorePack(List<SourceCar> list, string source)
        {
            if (!string.Equals(AppSettings.Get(this.key + ".PackSource", ""), source, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            int count;
            int.TryParse(AppSettings.Get(this.key + ".PackCars", "0"), NumberStyles.None, CultureInfo.InvariantCulture, out count);
            List<PackItem> restored = new List<PackItem>();
            StringBuilder notes = new StringBuilder();
            for (int i = 0; i < count; i++)
            {
                string[] f = AppSettings.Get(this.key + ".PackCar" + i.ToString(CultureInfo.InvariantCulture), "").Split(PackField);
                if (f.Length < 12)
                {
                    continue;
                }
                SourceCar car = list.Find(delegate(SourceCar c) { return string.Equals(c.MediaName, f[0], StringComparison.OrdinalIgnoreCase) && string.Equals(c.Dlc ?? "", f[1], StringComparison.OrdinalIgnoreCase); });
                if (car == null)
                {
                    notes.AppendLine("pack: " + f[0] + (f[1].Length > 0 ? " (" + f[1] + ")" : "") + " is not in the source any more, left out");
                    continue;
                }
                long value;
                PackItem item = new PackItem();
                item.Car = car;
                item.Donor = (f[2].Length > 0) ? f[2] : null;
                item.Choices = new CarPortToFh.Choices();
                item.Choices.Arcade = f[3] != "0";
                item.Choices.MakeId = long.TryParse(f[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out value) ? (long?) value : null;
                item.Choices.SoundFrom = (f[5].Length > 0) ? f[5] : null;
                item.Choices.Brakes = (f[6].Length > 0) ? CarPort.BrakeChoice.Parse(f[6]) : null;
                item.Choices.Price = long.TryParse(f[8], NumberStyles.Integer, CultureInfo.InvariantCulture, out value) ? (long?) value : null;
                item.Choices.Tires = f[9];
                item.Choices.DigitalGauge = f[10] == "1";
                item.Choices.ColoursFrom = (f[11].Length > 0) ? f[11] : null;
                item.Choices.NightColour = (f.Length > 12 && f[12].Length > 0) ? f[12] : null;
                Dictionary<string, object> chosen = CarPortFm3Form.ParseFixes(f[7]);
                if (chosen.Count > 0)
                {
                    this.fixes[car.MediaName] = chosen;
                }
                restored.Add(item);
            }
            if (restored.Count == 0 && notes.Length == 0)
            {
                return;
            }
            this.pack.Clear();
            this.pack.AddRange(restored);
            string status = this.status.Text;
            this.PackChanged();
            this.status.Text = restored.Count + " car(s) in the pack (kept from before). " + status;
            if (notes.Length > 0)
            {
                this.report.AppendText("\r\n" + Lines(notes.ToString()));
            }
        }

        #endregion
    }
}
