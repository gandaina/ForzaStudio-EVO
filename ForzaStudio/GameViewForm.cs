namespace ForzaStudio
{
    using Microsoft.Xna.Framework;
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Globalization;
    using System.IO;
    using System.Windows.Forms;

    // The whole car as FM4 mounts it, in its own window (user 2026-12-15): the open model file by default (_lod0 = LOD 0,
    // _cockpit = the cockpit, the main file = LOD 1), the LOD chosen by hand like "FM4 LOD Live", never by distance; rims,
    // tyres, positions, body kits and tyre compound from the database. Nothing is written: the menus only change the view.
    internal sealed partial class GameViewForm : Form
    {
        private const int Cockpit = 6;      // views 0-5 = LODs

        private static readonly Dictionary<GameCar.Slot, string> SlotNames = new Dictionary<GameCar.Slot, string>
        {
            { GameCar.Slot.BodyKit, "Body kit" }, { GameCar.Slot.FrontBumper, "Front bumper" }, { GameCar.Slot.RearBumper, "Rear bumper" },
            { GameCar.Slot.SideSkirts, "Side skirts" }, { GameCar.Slot.Hood, "Hood" }, { GameCar.Slot.RearWing, "Rear wing" },
            { GameCar.Slot.RollCage, "Roll cage" }, { GameCar.Slot.Weight, "Weight reduction" }, { GameCar.Slot.Rims, "Rims" },
            { GameCar.Slot.FrontRimSize, "Front rim size" }, { GameCar.Slot.RearRimSize, "Rear rim size" },
            { GameCar.Slot.FrontTireWidth, "Front tire width" }, { GameCar.Slot.RearTireWidth, "Rear tire width" },
            { GameCar.Slot.TireCompound, "Tire compound" }, { GameCar.Slot.Suspension, "Suspension" }
        };

        internal sealed class Part
        {
            public string Section;
            public string Material;
            public string Technique;
            public int Lod;
            public int[] Indices;
            public ForzaVertex[] Vertices;
            public Vector4[] Baked;
        }

        // Where a file's steering wheel turns: CDriverControls' pivot and axis, the cockpit file's for LOD 0, the main file's for
        // LODs 1-5 (docs/DRIVER_POSITION.md).
        internal sealed class Column
        {
            public Vector3 Pivot;
            public Vector3 Axis;
        }

        // A mesh the steering moves: round the wheel's upright axis, or round the steering column.
        private sealed class Steered
        {
            public ForzaMesh Mesh;
            public Vector3 Pivot;
            public Vector3 Axis;
            public bool Column;
        }

        private const float ColumnTurn = MathHelper.PiOver2;    // the game turns the steering wheel 90 degrees at full lock (82D5A43C)

        private readonly GameCarFiles files;
        private readonly int openedView;
        private int view;
        private GameCar car;
        private ShaderSettings settings;
        private readonly Dictionary<string, List<Part>> models = new Dictionary<string, List<Part>>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, GameWheelModel> wheelModels = new Dictionary<string, GameWheelModel>(StringComparer.OrdinalIgnoreCase);
        private readonly List<ForzaMesh> meshes = new List<ForzaMesh>();
        private readonly List<string> notes = new List<string>();
        private readonly Dictionary<string, Column> columns = new Dictionary<string, Column>(StringComparer.OrdinalIgnoreCase);
        private readonly List<Steered> steered = new List<Steered>();
        private Matrix stance = Matrix.Identity;   // the car tilted onto all four tyres (Ground)
        private bool filling;

        private readonly ViewPanel viewport = new ViewPanel();
        private readonly List<Button> viewButtons = new List<Button>();
        private readonly CheckBox interiorBox = new CheckBox();
        private readonly CheckBox installedBox = new CheckBox();
        private readonly Dictionary<GameCar.Slot, ComboBox> combos = new Dictionary<GameCar.Slot, ComboBox>();
        private readonly ComboBox colorBox = new ComboBox();
        private readonly Panel colorSwatch = new Panel();
        private readonly ComboBox sceneryBox = new ComboBox();
        private readonly HashSet<string> preparing = new HashSet<string>();
        private readonly Label sceneryLabel = new Label();
        private readonly Label steerLabel = new Label();
        private readonly TrackBar steerBar = new TrackBar();
        private readonly CheckBox brakeBox = new CheckBox();
        private readonly ComboBox speedBox = new ComboBox();
        private readonly CheckBox headBox = new CheckBox();
        private readonly Label sourceLabel = new Label();
        private readonly Label infoLabel = new Label();

        public GameViewForm(ForzaZip zip, ForzaZip.Entry entry, string modelFolder, string media, string gameRoot)
        {
            Gpu.Prepare();
            this.files = GameCarFiles.Open(zip, modelFolder, media, gameRoot);
            string name = entry.Name.ToLowerInvariant();
            this.openedView = name.EndsWith("_cockpit.carbin") ? Cockpit : name.EndsWith("_lod0.carbin") ? 0 : 1;
            this.view = this.openedView;
            this.Text = "Game view - " + media;
            this.ClientSize = new Size(1280, 760);
            this.MinimumSize = new Size(800, 520);
            this.StartPosition = FormStartPosition.CenterParent;
            this.KeyPreview = true;
            this.BuildControls();
            ForzaTheme.Apply(this);
            this.Load += delegate { this.LoadCar(); };
        }

        // ---- window ----

        private void BuildControls()
        {
            TableLayoutPanel page = new TableLayoutPanel();
            page.Dock = DockStyle.Fill;
            page.ColumnCount = 2;
            page.RowCount = 3;
            page.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 280f));
            page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            page.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            page.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            page.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            FlowLayoutPanel bar = new FlowLayoutPanel();
            bar.Dock = DockStyle.Fill;
            bar.AutoSize = true;
            bar.Padding = new Padding(6, 6, 6, 2);
            ToolTip tips = new ToolTip();
            for (int i = 0; i <= Cockpit; i++)
            {
                int wanted = i;
                Button button = new Button();
                button.Text = (i == Cockpit) ? "Cockpit" : "LOD " + i;
                button.AutoSize = true;
                button.MinimumSize = new Size(64, 28);
                button.Click += delegate { this.ShowView(wanted); };
                button.Enabled = i >= this.files.FirstLod;
                tips.SetToolTip(button, (i != Cockpit) ? "Key " + i : (this.files.CockpitFile.Length > 0) ? "The cockpit file (C)" : "The inside alone (C)");
                this.viewButtons.Add(button);
                bar.Controls.Add(button);
            }
            Button back = new Button();
            back.Text = "Opened file";
            back.AutoSize = true;
            back.MinimumSize = new Size(64, 28);
            back.Margin = new Padding(16, 3, 3, 3);
            back.Click += delegate { this.ShowView(this.openedView); };
            tips.SetToolTip(back, "Back to the file open in the editor (Esc)");
            bar.Controls.Add(back);
            Button reload = new Button();
            reload.Text = "Reload";
            reload.AutoSize = true;
            reload.MinimumSize = new Size(64, 28);
            reload.Click += delegate { this.Reload(); };
            tips.SetToolTip(reload, "Read the car again, with the changes made in the editor (F5)");
            bar.Controls.Add(reload);
            this.interiorBox.Text = "Interior on LOD 0";
            this.interiorBox.Checked = true;
            this.interiorBox.AutoSize = true;
            this.interiorBox.Margin = new Padding(16, 9, 3, 3);
            this.interiorBox.CheckedChanged += delegate { this.Rebuild(); };
            tips.SetToolTip(this.interiorBox, "The game draws the cockpit file together with _lod0: some parts, often the hood, are only there.");
            bar.Controls.Add(this.interiorBox);
            this.installedBox.Text = "Installed packs";
            this.installedBox.AutoSize = true;
            this.installedBox.Margin = new Padding(10, 9, 3, 3);
            this.installedBox.CheckedChanged += delegate
            {
                if (!this.filling)
                {
                    this.Reload();      // a pack may bring models and pictures of its own
                }
            };
            tips.SetToolTip(this.installedBox, "Also apply the DLC and mod packs installed in Xenia that carry this car or parts of it (body kits): their rows, models and pictures. A car only they have is found anyway.");
            bar.Controls.Add(this.installedBox);
            this.brakeBox.Text = "Brake lights";
            this.brakeBox.AutoSize = true;
            this.brakeBox.Margin = new Padding(16, 9, 3, 3);
            this.brakeBox.CheckedChanged += delegate { this.LampsSwitched(); };
            tips.SetToolTip(this.brakeBox, "The brakes pressed (B)");
            bar.Controls.Add(this.brakeBox);
            this.headBox.Text = "Headlights";
            this.headBox.AutoSize = true;
            this.headBox.Margin = new Padding(10, 9, 3, 3);
            this.headBox.Visible = this.files.Game == ForzaGame.Horizon1 || this.files.Game == ForzaGame.Horizon2;
            this.headBox.CheckedChanged += delegate { this.LampsSwitched(); };
            tips.SetToolTip(this.headBox, "Headlights and position lamps (H): only the Horizon cars have them");
            bar.Controls.Add(this.headBox);
            page.Controls.Add(bar, 0, 0);
            page.SetColumnSpan(bar, 2);

            Panel side = new Panel();
            side.Dock = DockStyle.Fill;
            side.AutoScroll = true;
            TableLayoutPanel list = new TableLayoutPanel();
            list.Dock = DockStyle.Top;
            list.AutoSize = true;
            list.ColumnCount = 1;
            list.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            list.Padding = new Padding(8, 0, 8, 8);
            this.sceneryLabel.Text = "Scenery";
            this.sceneryLabel.AutoSize = true;
            this.sceneryLabel.Margin = new Padding(0, 6, 0, 1);
            this.sceneryBox.DropDownStyle = ComboBoxStyle.DropDownList;
            this.sceneryBox.Dock = DockStyle.Fill;
            this.sceneryBox.Margin = new Padding(0);
            string[] sceneries = GameScenery.Names(this.files.SceneryRoot);
            this.sceneryBox.Items.AddRange(sceneries);
            this.sceneryBox.SelectedIndex = Math.Max(0, Array.IndexOf(sceneries, AppIni.GetApp("GameView.Scenery", sceneries[0])));
            this.sceneryBox.SelectedIndexChanged += delegate { this.SceneryChosen(); };
            tips.SetToolTip(this.sceneryBox, "What is around the car, its light and what the paint mirrors (E = the next one)");
            list.Controls.Add(this.sceneryLabel);
            list.Controls.Add(this.sceneryBox);
            Label colorLabel = new Label();
            colorLabel.Text = "Colour";
            colorLabel.AutoSize = true;
            colorLabel.Margin = new Padding(0, 6, 0, 1);
            this.colorBox.DropDownStyle = ComboBoxStyle.DropDownList;
            this.colorBox.Dock = DockStyle.Fill;
            this.colorBox.Margin = new Padding(0);
            this.colorBox.SelectedIndexChanged += delegate { this.ShowColor(true); };
            this.colorSwatch.Height = 8;
            this.colorSwatch.Dock = DockStyle.Fill;
            this.colorSwatch.Margin = new Padding(0, 2, 0, 2);
            list.Controls.Add(colorLabel);
            list.Controls.Add(this.colorBox);
            list.Controls.Add(this.colorSwatch);
            this.steerLabel.AutoSize = true;
            this.steerLabel.Margin = new Padding(0, 6, 0, 1);
            this.steerBar.Minimum = -SteerSteps;
            this.steerBar.Maximum = SteerSteps;
            this.steerBar.SmallChange = 2;
            this.steerBar.LargeChange = 10;
            this.steerBar.TickFrequency = SteerSteps;
            this.steerBar.AutoSize = false;
            this.steerBar.Height = 30;
            this.steerBar.Dock = DockStyle.Fill;
            this.steerBar.Margin = new Padding(0);
            this.steerBar.ValueChanged += delegate { this.Steer(); };
            tips.SetToolTip(this.steerBar, "Turns the front wheels and the steering wheel (A and D, S = straight)");
            Button straight = new Button();
            straight.Text = "Straight";
            straight.AutoSize = true;
            straight.MinimumSize = new Size(64, 26);
            straight.Margin = new Padding(0, 0, 0, 4);
            straight.Click += delegate { this.steerBar.Value = 0; };
            tips.SetToolTip(straight, "Front wheels straight (S)");
            list.Controls.Add(this.steerLabel);
            list.Controls.Add(this.steerBar);
            list.Controls.Add(straight);
            Label speedLabel = new Label();
            speedLabel.Text = "Wheels";
            speedLabel.AutoSize = true;
            speedLabel.Margin = new Padding(0, 6, 0, 1);
            this.speedBox.DropDownStyle = ComboBoxStyle.DropDownList;
            this.speedBox.Dock = DockStyle.Fill;
            this.speedBox.Margin = new Padding(0);
            this.speedBox.Items.AddRange(new object[] { "Still", "Turning: slow blur", "Turning: medium blur", "Turning: full blur" });
            this.speedBox.SelectedIndex = 0;
            this.speedBox.SelectedIndexChanged += delegate
            {
                this.files.WheelSpeed = this.speedBox.SelectedIndex;
                this.Rebuild();
            };
            tips.SetToolTip(this.speedBox, "The rims as the game draws them while they turn: their blur meshes with wheel1, wheel2 or wheel3.xds (W = the next one)");
            list.Controls.Add(speedLabel);
            list.Controls.Add(this.speedBox);
            foreach (GameCar.Slot slot in GameCar.Slots)
            {
                GameCar.Slot one = slot;
                Label label = new Label();
                label.Text = SlotNames[slot];
                label.AutoSize = true;
                label.Margin = new Padding(0, 6, 0, 1);
                ComboBox combo = new ComboBox();
                combo.DropDownStyle = ComboBoxStyle.DropDownList;
                combo.Dock = DockStyle.Fill;
                combo.Margin = new Padding(0);
                combo.SelectedIndexChanged += delegate { this.OptionChosen(one, combo); };
                this.combos[slot] = combo;
                list.Controls.Add(label);
                list.Controls.Add(combo);
            }
            Button stock = new Button();
            stock.Text = "All stock";
            stock.AutoSize = true;
            stock.MinimumSize = new Size(64, 28);
            stock.Margin = new Padding(0, 12, 0, 0);
            stock.Click += delegate { this.AllStock(); };
            list.Controls.Add(stock);
            side.Controls.Add(list);
            page.Controls.Add(side, 0, 1);

            this.viewport.Dock = DockStyle.Fill;
            page.Controls.Add(this.viewport, 1, 1);

            FlowLayoutPanel bottom = new FlowLayoutPanel();
            bottom.Dock = DockStyle.Fill;
            bottom.AutoSize = true;
            bottom.FlowDirection = FlowDirection.TopDown;
            bottom.WrapContents = false;
            bottom.Padding = new Padding(6, 4, 6, 6);
            this.sourceLabel.AutoSize = true;
            this.infoLabel.AutoSize = true;
            bottom.Controls.Add(this.sourceLabel);
            bottom.Controls.Add(this.infoLabel);
            page.Controls.Add(bottom, 0, 2);
            page.SetColumnSpan(bottom, 2);
            this.Controls.Add(page);
        }

        private void LampsSwitched()
        {
            this.viewport.SetLamps(this.headBox.Checked, this.brakeBox.Checked);
        }

        protected override bool ProcessCmdKey(ref Message message, Keys key)
        {
            bool typing = this.ActiveControl is ComboBox && ((ComboBox) this.ActiveControl).DroppedDown;
            if (!typing)
            {
                if (key >= Keys.D0 && key <= Keys.D5)
                {
                    this.ShowView(key - Keys.D0);
                    return true;
                }
                if (key >= Keys.NumPad0 && key <= Keys.NumPad5)
                {
                    this.ShowView(key - Keys.NumPad0);
                    return true;
                }
                if (key == Keys.C && !(this.ActiveControl is ComboBox))
                {
                    this.ShowView(Cockpit);
                    return true;
                }
                if (key == Keys.Escape)
                {
                    this.ShowView(this.openedView);
                    return true;
                }
                if ((key == Keys.A || key == Keys.D) && !(this.ActiveControl is ComboBox))
                {
                    int value = this.steerBar.Value + ((key == Keys.D) ? 5 : -5);
                    this.steerBar.Value = Math.Max(-SteerSteps, Math.Min(SteerSteps, value));
                    return true;
                }
                if (key == Keys.W && !(this.ActiveControl is ComboBox))
                {
                    this.speedBox.SelectedIndex = (this.speedBox.SelectedIndex + 1) % this.speedBox.Items.Count;
                    return true;
                }
                if (key == Keys.E && !(this.ActiveControl is ComboBox))
                {
                    this.sceneryBox.SelectedIndex = (this.sceneryBox.SelectedIndex + 1) % this.sceneryBox.Items.Count;
                    return true;
                }
                if (key == Keys.B && !(this.ActiveControl is ComboBox))
                {
                    this.brakeBox.Checked = !this.brakeBox.Checked;
                    return true;
                }
                if (key == Keys.H && this.headBox.Visible && !(this.ActiveControl is ComboBox))
                {
                    this.headBox.Checked = !this.headBox.Checked;
                    return true;
                }
                if (key == Keys.S && !(this.ActiveControl is ComboBox))
                {
                    this.steerBar.Value = 0;
                    return true;
                }
                if (key == Keys.F5)
                {
                    this.Reload();
                    return true;
                }
                if (key == Keys.F && !(this.ActiveControl is ComboBox))
                {
                    this.viewport.Frame();
                    return true;
                }
            }
            return base.ProcessCmdKey(ref message, key);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                this.ClearMeshes();
                this.files.Dispose();
                if (this.car != null)
                {
                    this.car.Dispose();
                    this.car = null;
                }
            }
            base.Dispose(disposing);
        }

        // ---- car ----

        private void LoadCar()
        {
            Cursor.Current = Cursors.WaitCursor;
            string problem;
            GameCar loaded;
            try
            {
                loaded = this.files.LoadCar(this.installedBox.Checked, delegate(string file)
                {
                    this.sourceLabel.Text = "Reading the installed packages: " + file;
                    this.sourceLabel.Update();
                }, out problem);
            }
            catch (Exception e)
            {
                loaded = null;
                problem = "The database could not be read: " + e.Message;
            }
            if (this.car != null)
            {
                this.car.Dispose();
            }
            this.car = loaded;
            this.FillColors();
            this.FillCombos();
            this.sourceLabel.Text = (this.car != null) ? "Database: " + this.car.DatabaseText + "   |   car files: " + this.files.CarText
                : problem + "  The model is shown without wheels, with every kit part.";
            this.Rebuild();
        }

        // The car's factory colours, the first one to begin with; a colour chosen before a reload stays.
        private void FillColors()
        {
            this.filling = true;
            int before = Math.Max(0, this.colorBox.SelectedIndex);
            this.colorBox.Items.Clear();
            if (this.car != null)
            {
                foreach (KeyValuePair<string, System.Drawing.Color> color in this.car.Colors)
                {
                    this.colorBox.Items.Add(color.Key + "  " + GameColor.Hex(color.Value));
                }
            }
            this.colorBox.Enabled = this.colorBox.Items.Count > 1;
            this.colorBox.SelectedIndex = (before < this.colorBox.Items.Count) ? before : this.colorBox.Items.Count - 1;
            this.filling = false;
            this.ShowColor(false);
        }

        private void ShowColor(bool redraw)
        {
            if (this.filling)
            {
                return;
            }
            int index = this.colorBox.SelectedIndex;
            System.Drawing.Color? color = (this.car != null && index >= 0) ? this.car.Colors[index].Value : (System.Drawing.Color?) null;
            this.colorSwatch.BackColor = color ?? ForzaTheme.Raised;
            this.viewport.SetBodyColor(color);
            bool styled = this.car != null && index >= 0 && index < this.car.ColorStyles.Count;
            if (this.files.SetColour(styled ? this.car.ColorStyles[index].Key : 0, styled && this.car.ColorStyles[index].Value) && redraw)
            {
                this.Rebuild();     // another paint style: metallic, or a file of its own
                return;
            }
            if (redraw)
            {
                this.viewport.Redraw();
            }
        }

        private void FillCombos()
        {
            this.filling = true;
            try
            {
                foreach (KeyValuePair<GameCar.Slot, ComboBox> pair in this.combos)
                {
                    ComboBox combo = pair.Value;
                    List<GameCar.Option> options = null;
                    if (this.car != null)
                    {
                        this.car.Options.TryGetValue(pair.Key, out options);
                    }
                    combo.BeginUpdate();
                    combo.Items.Clear();
                    if (options != null)
                    {
                        combo.Items.AddRange(options.ToArray());
                    }
                    GameCar.Option chosen = null;
                    if (this.car != null)
                    {
                        this.car.Chosen.TryGetValue(pair.Key, out chosen);
                    }
                    combo.SelectedItem = chosen;
                    combo.Enabled = combo.Items.Count > 1;
                    combo.EndUpdate();
                }
            }
            finally
            {
                this.filling = false;
            }
        }

        private void OptionChosen(GameCar.Slot slot, ComboBox combo)
        {
            if (this.filling || this.car == null)
            {
                return;
            }
            this.car.Choose(slot, combo.SelectedItem as GameCar.Option);
            if (slot == GameCar.Slot.BodyKit)
            {
                this.FillCombos();   // the kit brings its own bumpers, skirts, hood and widths
            }
            this.Rebuild();
        }

        private void AllStock()
        {
            if (this.car == null)
            {
                return;
            }
            foreach (GameCar.Slot slot in GameCar.Slots)
            {
                List<GameCar.Option> options;
                if (this.car.Options.TryGetValue(slot, out options))
                {
                    this.car.Choose(slot, (options.Count > 0) ? options[0] : null);
                }
            }
            this.FillCombos();
            this.Rebuild();
        }

        private void Reload()
        {
            this.ClearMeshes();
            this.models.Clear();
            this.columns.Clear();
            this.wheelModels.Clear();
            this.settings = null;
            this.viewport.ForgetTextures();
            this.files.ForgetTextures();
            this.LoadCar();
        }

        public void ShowView(int wanted)
        {
            if (wanted != this.view)
            {
                this.view = wanted;
                this.Rebuild();
            }
        }

        // ---- scene ----

        private void ClearMeshes()
        {
            this.viewport.Clear();
            foreach (ForzaMesh mesh in this.meshes)
            {
                mesh.Dispose();
            }
            this.meshes.Clear();
            this.steered.Clear();
        }

        private void Rebuild()
        {
            Cursor.Current = Cursors.WaitCursor;
            System.Diagnostics.Stopwatch perf = PerfLog.Start();
            this.ClearMeshes();
            this.notes.Clear();
            this.view = Math.Max(this.view, this.files.FirstLod);
            foreach (Button button in this.viewButtons)
            {
                bool on = this.viewButtons.IndexOf(button) == this.view;
                button.BackColor = on ? ForzaTheme.Selection : ForzaTheme.Raised;
            }
            this.interiorBox.Enabled = this.view == 0;
            this.PutScenery();
            string wheels = "";
            try
            {
                if (this.view == Cockpit && !this.IsHollow("_cockpit"))
                {
                    this.AddModel(this.files.CockpitFile, this.files.FirstLod, ShaderTextures.Kind.Cockpit, null);
                }
                else if (this.view == 0 && this.HasModel("_lod0") && !this.IsHollow("_lod0"))
                {
                    HashSet<string> shown = this.AddModel("_lod0", 0, ShaderTextures.Kind.Lod0, null);
                    if (this.interiorBox.Checked && this.HasModel("_cockpit") && !this.IsHollow("_cockpit"))
                    {
                        this.AddModel("_cockpit", 0, ShaderTextures.Kind.Cockpit, shown);
                    }
                }
                else
                {
                    bool hollow = this.view == Cockpit || (this.view == 0 && (this.files.StandInVertices > 0 || this.HasModel("_lod0")));
                    if (hollow)
                    {
                        this.notes.Add("this car has no close-up model of its own: LOD 1 is shown");
                    }
                    this.AddModel("", hollow ? 1 : this.view, ShaderTextures.Kind.Main, null);
                }
                if (this.view != Cockpit && this.car != null)
                {
                    wheels = this.AddWheels();
                }
            }
            catch (Exception e)
            {
                this.notes.Add(e.Message);
            }
            int faces = 0;
            foreach (ForzaMesh mesh in this.meshes)
            {
                faces += mesh.FaceCount;
            }
            this.infoLabel.Text = ((this.view == Cockpit) ? "Cockpit" : "LOD " + this.view) + string.Format(CultureInfo.InvariantCulture, ": {0:N0} faces", faces) + wheels
                + ((this.notes.Count > 0) ? "   |   " + string.Join("; ", this.notes.ToArray()) : "");
            float ground = this.Ground();      // also sets the stance PlaceSteered puts on every mesh
            this.PlaceSteered();
            this.viewport.SetGround(ground);
            this.viewport.Redraw();
            if (this.viewport.Problem != null)
            {
                this.infoLabel.Text += "   |   not drawn: " + this.viewport.Problem;
            }
            PerfLog.Write("gameview.show", this.files.Media, perf, "view=" + this.view + " meshes=" + this.meshes.Count);
        }

        private void SceneryChosen()
        {
            AppIni.SetApp("GameView.Scenery", (string) this.sceneryBox.SelectedItem);
            if (!this.PutScenery())
            {
                return;
            }
            this.viewport.Redraw();
        }

        // The chosen scenery, when it is made; otherwise it is made on another thread, the one shown stays and SceneryChosen comes
        // back by itself.
        private bool PutScenery()
        {
            if (this.photo)
            {
                return false;       // GameViewForm.Photo.cs
            }
            string name = (string) this.sceneryBox.SelectedItem;
            GameScenery scenery = GameScenery.Ready(name, this.files.SceneryRoot);
            if (scenery != null && scenery.IsSpent && !this.viewport.Shows(scenery))
            {
                scenery.Forget();       // read again, on the other thread
                scenery = null;
            }
            if (scenery != null)
            {
                this.sceneryLabel.Text = "Scenery";
                this.viewport.SetScenery(scenery);
                return true;
            }
            if (!this.viewport.HasScenery)
            {
                this.viewport.SetScenery(GameScenery.Get(null, null));
            }
            this.sceneryLabel.Text = "Scenery (being prepared...)";
            if (this.preparing.Add(name))
            {
                System.Threading.Tasks.Task.Factory.StartNew(delegate { GameScenery.Get(name, this.files.SceneryRoot); }).ContinueWith(delegate(System.Threading.Tasks.Task task)
                {
                    string problem = (task.Exception == null) ? null : task.Exception.GetBaseException().Message;
                    try
                    {
                        this.BeginInvoke((MethodInvoker) delegate
                        {
                            this.preparing.Remove(name);
                            if (name != (string) this.sceneryBox.SelectedItem)
                            {
                                return;
                            }
                            if (problem != null)
                            {
                                this.sceneryLabel.Text = "Scenery: " + problem;
                                return;
                            }
                            this.SceneryChosen();
                        });
                    }
                    catch (InvalidOperationException)
                    {
                        // The window was closed meanwhile.
                    }
                });
            }
            return false;
        }

        // ---- steering ----

        private const int SteerSteps = 100;

        private void Steer()
        {
            this.PlaceSteered();
            this.viewport.Moved();
        }

        // Both follow the same value, as in the game: the wheels to the car's SteerMaxAngle, the steering wheel to 90 degrees. (Above
        // 1 mph the game turns the steering wheel sooner, up to 2.25 times at 70 mph: the car stands still here.)
        private void PlaceSteered()
        {
            float share = this.steerBar.Value / (float) SteerSteps;
            float wheels = share * ((this.car != null) ? this.car.MaxSteer : 0f), column = share * ColumnTurn;
            foreach (ForzaMesh mesh in this.meshes)
            {
                mesh.PreviewTransform = this.stance;
            }
            foreach (Steered one in this.steered)
            {
                // Right = the front of the wheel towards +X, the steering wheel clockwise for the driver, who looks towards -Z.
                one.Mesh.PreviewTransform = Matrix.CreateTranslation(-one.Pivot) * Matrix.CreateFromAxisAngle(one.Axis, one.Column ? -column : -wheels) * Matrix.CreateTranslation(one.Pivot) * this.stance;
            }
            string side = (share == 0f) ? "straight" : string.Format(CultureInfo.InvariantCulture, "{0:0} degrees {1}", Math.Abs(MathHelper.ToDegrees(wheels)), (share > 0f) ? "right" : "left");
            this.steerLabel.Text = "Steering: " + side;
        }

        private void AddSteered(ForzaMesh mesh, Vector3 pivot, Vector3 axis, bool column)
        {
            Steered one = new Steered();
            one.Mesh = mesh;
            one.Pivot = pivot;
            one.Axis = axis;
            one.Column = column;
            this.steered.Add(one);
        }

        // Pivot and axis in a file's header; null when they are not set.
        private Column ReadColumn(CarbinModel model, bool cockpit)
        {
            int vectors = this.files.DriverVectors(model);
            if (vectors < 0)
            {
                return null;
            }
            Column column = new Column();
            column.Pivot = ReadPoint(model.Head, vectors + ((cockpit ? 12 : 0) * 16));
            column.Axis = ReadPoint(model.Head, vectors + ((cockpit ? 13 : 1) * 16));
            float length = column.Axis.Length();
            if (column.Pivot == Vector3.Zero || !(length > 0.5f && length < 2f))
            {
                return null;
            }
            column.Axis = column.Axis * (((column.Axis.Z < 0) ? -1f : 1f) / length);     // always towards the driver
            return column;
        }

        private static Vector3 ReadPoint(byte[] data, int offset)
        {
            float[] v = new float[3];
            for (int i = 0; i < 3; i++)
            {
                int at = offset + (i * 4);
                v[i] = BitConverter.ToSingle(new byte[] { data[at + 3], data[at + 2], data[at + 1], data[at] }, 0);
            }
            return new Vector3(v[0], v[1], v[2]);
        }

        // Where the tyres stand; without the car's rows, the lowest point of the model. Also sets the stance: when the front and rear
        // tyres do not end at the same height (ride heights and tyre sizes of the axles differ: 918 Spyder 22 mm), the car is tilted
        // about the lower axle's contact line until the other axle touches the ground too, as the game stands it on all four tyres.
        // Before, the ground went under the lower axle and the other one floated over its shadow (thumbnails, user 2026-12-21).
        private float Ground()
        {
            float ground = float.MaxValue;
            this.stance = Matrix.Identity;
            if (this.car != null)
            {
                float frontY = 0f, frontZ = 0f, rearY = 0f, rearZ = 0f;
                int front = 0, rear = 0;
                foreach (GameCar.Wheel wheel in this.car.Wheels())
                {
                    float bottom = wheel.Centre.Y - (float) (wheel.TireDiameter * 0.5);
                    ground = Math.Min(ground, bottom);
                    if (wheel.Front)
                    {
                        frontY += bottom;
                        frontZ += wheel.Centre.Z;
                        front++;
                    }
                    else
                    {
                        rearY += bottom;
                        rearZ += wheel.Centre.Z;
                        rear++;
                    }
                }
                if (front > 0 && rear > 0 && this.view != Cockpit)
                {
                    frontY /= front;
                    frontZ /= front;
                    rearY /= rear;
                    rearZ /= rear;
                    float run = frontZ - rearZ;
                    if (Math.Abs(run) > 0.01f && Math.Abs(frontY - rearY) > 0.0001f)
                    {
                        // About X through the lower contact line: y' = y cos a - z sin a, so the other line comes level with tan a = dy / dz.
                        Vector3 pivot = (rearY <= frontY) ? new Vector3(0f, rearY, rearZ) : new Vector3(0f, frontY, frontZ);
                        float angle = (float) Math.Atan((frontY - rearY) / run);
                        this.stance = Matrix.CreateTranslation(-pivot) * Matrix.CreateRotationX(angle) * Matrix.CreateTranslation(pivot);
                        ground = pivot.Y;
                    }
                }
                return ground;
            }
            foreach (ForzaMesh mesh in this.meshes)
            {
                foreach (ForzaVertex vertex in mesh.Vertices)
                {
                    ground = Math.Min(ground, vertex.position.Y);
                }
            }
            return (ground < float.MaxValue) ? ground : 0f;
        }

        private byte[] CarFile(string name)
        {
            GameCarFiles.Place place = this.files.Car.Of(name);
            ForzaZip.Entry entry = place.Find(name);
            return (entry != null) ? place.Archive.Read(entry) : null;
        }

        private bool HasModel(string suffix)
        {
            string name = this.files.Media + suffix + ".carbin";
            return this.files.Car.Of(name).Find(name) != null && !this.IsStandIn(suffix);
        }

        // The file only holds the place, the game never shows it: its body (some have a real undercarriage), or every part.
        private bool IsStandIn(string suffix)
        {
            int most = this.files.StandInVertices;
            List<Part> parts = (most > 0) ? this.Model(suffix) : null;
            if (parts == null)
            {
                return false;
            }
            List<Part> body = parts.FindAll(delegate(Part part) { return string.Equals(part.Section, "body", StringComparison.OrdinalIgnoreCase); });
            return !((body.Count > 0) ? body : parts).Exists(delegate(Part part) { return part.Vertices.Length > most; });
        }

        // One part of a file that has real ones: a box, its material named after it (headlightL_LOD1).
        private bool HoldsPlace(Part part)
        {
            return part.Vertices.Length <= this.files.StandInVertices && part.Material.StartsWith(part.Section + "_LOD", StringComparison.OrdinalIgnoreCase);
        }

        // A traffic car's close-up files hold nothing but placeholders.
        private bool IsHollow(string suffix)
        {
            List<Part> parts = this.Model(suffix);
            if (parts == null)
            {
                return false;
            }
            bool body = false, any = false;
            foreach (Part part in parts)
            {
                bool real = !this.files.IsPlaceholder(part.Section, part.Material, part.Vertices.Length);
                if (string.Equals(part.Section, "body", StringComparison.OrdinalIgnoreCase) || string.Equals(part.Section, "interior", StringComparison.OrdinalIgnoreCase))
                {
                    if (real)
                    {
                        return false;
                    }
                    body = true;
                }
                any |= real;
            }
            return body || (!any && parts.Count > 0);
        }

        private List<Part> Model(string suffix)
        {
            List<Part> parts;
            if (this.models.TryGetValue(suffix, out parts))
            {
                return parts;
            }
            string file = this.files.Media + suffix + ".carbin";
            byte[] data = this.CarFile(file);
            if (data == null)
            {
                return null;
            }
            Column steering;
            parts = this.files.ReadModel(file, data, out steering);
            if (parts != null)
            {
                this.columns[suffix] = steering;
                this.models[suffix] = parts;
                return parts;
            }
            parts = new List<Part>();
            CarbinModel raw = null;
            try
            {
                raw = new CarbinModel(data, CarbinModel.IsMotorsport3File(data));
                this.columns[suffix] = ReadColumn(raw, string.Equals(suffix, "_cockpit", StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception)
            {
                raw = null;     // drawn without its baked light
            }
            using (ForzaCarBin bin = new ForzaCarBin(file, data))
            {
                for (int s = 0; s < bin.Sections.Length; s++)
                {
                    ForzaCarSection section = bin.Sections[s];
                    for (int k = 0; k < section.SubSections.Length; k++)
                    {
                        ForzaCarSubSection sub = section.SubSections[k];
                        if (IsBroken(sub.Vertices))
                        {
                            continue;       // 4 vertices without bounds (two FM3 cars): nothing to draw
                        }
                        Part part = new Part();
                        part.Section = section.Name;
                        part.Material = sub.Name;
                        part.Technique = ShaderSettings.TechniqueName(sub.Name, file);
                        part.Lod = sub.Lod;
                        part.Indices = sub.Indices;
                        part.Vertices = sub.Vertices;
                        if (raw != null && s < raw.Sections.Count && k < raw.Sections[s].SubSections.Count)
                        {
                            CarbinModel.SubSection rawSub = raw.Sections[s].SubSections[k];
                            part.Baked = GameWheelModel.BakedLight(rawSub, (rawSub.Lod == 0) ? raw.Sections[s].Lod0 : raw.Sections[s].Lod, sub.Vertices.Length);
                        }
                        parts.Add(part);
                    }
                }
            }
            this.models[suffix] = parts;
            return parts;
        }

        private static bool IsBroken(ForzaVertex[] vertices)
        {
            return vertices.Length > 0 && !(Math.Abs(vertices[0].position.X) < 1e6f && Math.Abs(vertices[0].position.Y) < 1e6f && Math.Abs(vertices[0].position.Z) < 1e6f);
        }

        // One LOD of a car file, only the parts the fitted upgrades show. skip: kit parts another file already drew. Returns the
        // parts drawn.
        private HashSet<string> AddModel(string suffix, int lod, ShaderTextures.Kind kind, HashSet<string> skip)
        {
            HashSet<string> shown = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<Part> parts = this.Model(suffix);
            if (parts == null)
            {
                this.notes.Add(this.files.Media + suffix + ".carbin is not in the car's files");
                return shown;
            }
            if (this.settings == null)
            {
                byte[] text = this.CarFile("shadersettings.xml");
                if (text != null)
                {
                    try
                    {
                        this.settings = ShaderSettings.Parse(text);
                    }
                    catch (Exception)
                    {
                        this.settings = null;
                    }
                }
            }
            HashSet<string> sections = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Part part in parts)
            {
                sections.Add(part.Section);
            }
            HashSet<string> exhausts = (this.car != null) ? this.car.Exhausts(sections) : null;
            foreach (Part part in parts)
            {
                if (this.view == Cockpit && !this.files.InCockpit(part.Section))
                {
                    continue;
                }
                if (exhausts != null && part.Section.StartsWith("exhaust", StringComparison.OrdinalIgnoreCase) && !exhausts.Contains(part.Section))
                {
                    continue;
                }
                // "wheel" in a car file is the old wheel at the model's origin: the game draws Media\wheels instead.
                if (part.Lod != lod || part.Vertices.Length == 0 || this.HoldsPlace(part) || this.files.IsPlaceholder(part.Section, part.Material, part.Vertices.Length) || IsHiddenPart(part.Section) || string.Equals(part.Section, "wheel", StringComparison.OrdinalIgnoreCase)
                    || (this.car != null && (!this.car.Shows(part.Section) || this.car.IsOtherState(part.Section, sections))) || (skip != null && skip.Contains(part.Section) && this.car != null && this.car.IsKitPart(part.Section)))
                {
                    continue;
                }
                shown.Add(part.Section);
                ForzaMesh mesh = new ForzaMesh(part.Section + "_" + part.Material, part.Material, part.Indices, part.Vertices);
                mesh.Technique = part.Technique;
                mesh.Settings = ArchiveEditorForm.ShaderValues(this.settings, part.Technique ?? part.Material);
                this.Add(mesh, this.Draws(0, false, this.files.Media + suffix + ".carbin", lod, part.Section, part.Material) ? this.files.Material(part.Material, kind) : MaterialRule.Black(), part.Baked);
                Column column;
                if (part.Section.StartsWith("steering_wheel", StringComparison.OrdinalIgnoreCase) && this.columns.TryGetValue(suffix, out column) && column != null)
                {
                    this.AddSteered(mesh, column.Pivot, column.Axis, true);
                }
            }
            if (shown.Count == 0)
            {
                this.notes.Add("no part of " + this.files.Media + suffix + ".carbin has LOD" + lod);
            }
            return shown;
        }

        // The cockpit file's copy of the body around the windscreen: over the real body it only gets in the way (user 2026-12-16).
        private static bool IsHiddenPart(string section)
        {
            return string.Equals(section, "a_pillar", StringComparison.OrdinalIgnoreCase);
        }

        private bool Draws(int type, bool wheels, string file, int lod, string part, string material)
        {
            return MaterialRule.IsUsed(ShaderProfiles.ForGame(this.files.Game), type, wheels, file, lod, part, material);
        }

        private void Add(ForzaMesh mesh, GameMaterial material, Vector4[] baked)
        {
            this.meshes.Add(mesh);
            this.viewport.Add(mesh, material, baked);
        }

        private GameWheelModel Wheel(GameCarFiles.Place place, string name)
        {
            string key = place.Archive.FilePath + "|" + place.Folder;
            GameWheelModel model;
            if (!this.wheelModels.TryGetValue(key, out model))
            {
                ForzaZip.Entry entry = GameCarFiles.WheelModel(place, name);
                model = (entry == null) ? null : this.files.ReadWheel(entry.Name, place.Archive.Read(entry));
                this.wheelModels[key] = model;
            }
            return model;
        }

        // Rims, tyres and brakes. Returns the text for the info line.
        private string AddWheels()
        {
            string media = this.car.RimMedia;
            GameCarFiles.Place rimPlace = this.files.Wheels(media, false);
            GameWheelModel rim = (rimPlace != null) ? this.Wheel(rimPlace, media) : null;
            if (rim == null)
            {
                this.notes.Add("rim " + media + " not found, the game shows NUL_Car_00");
                media = "NUL_Car_00";
                rimPlace = this.files.Wheels(media, true);
                rim = (rimPlace != null) ? this.Wheel(rimPlace, media) : null;
                if (rim == null)
                {
                    return "";
                }
            }
            // <rim>_rightside: its own model for the right wheels (two cars of the game have one).
            GameCarFiles.Place rightPlace = this.files.Wheels(media + "_rightside", true);
            GameWheelModel right = (rightPlace != null) ? this.Wheel(rightPlace, media + "_rightside") : null;
            int lod = this.view;
            if (lod == 0 && rim.IsStandIn(this.files.StandInVertices))
            {
                lod = 1;
            }
            while (lod > 0 && !rim.HasLod(lod))
            {
                lod--;
            }
            while (lod < 5 && !rim.HasLod(lod))
            {
                lod++;      // a rim without LOD 0: LOD 1, which brings its tyre
            }
            char letter = this.car.TireModel;
            GameCarFiles.Place tirePlace = (lod == 0) ? this.files.Wheels(this.files.TireName(letter), true) : null;
            GameWheelModel tire = (tirePlace != null) ? this.Wheel(tirePlace, this.files.TireName(letter)) : null;
            if (lod == 0 && tire == null)
            {
                this.notes.Add("tire model Tire" + char.ToUpperInvariant(letter) + " not found");
            }
            GameCar.Wheel[] wheels = this.car.Wheels();
            foreach (GameCar.Wheel wheel in wheels)
            {
                bool own = wheel.Right && right != null;
                GameWheelModel model = own ? right : rim;
                GameCarFiles.Place place = own ? rightPlace : rimPlace;
                bool blurred = model.Meshes.Exists(delegate(GameWheelModel.Mesh mesh) { return mesh.Lod == lod && GameWheelModel.IsBlur(mesh.Material); });
                bool still = model.Meshes.Exists(delegate(GameWheelModel.Mesh mesh) { return mesh.Lod == lod && GameWheelModel.Fades(mesh.Material); });
                bool blur = blurred && (this.files.WheelSpeed > 0 || !still);       // LODs 4 and 5 have no other spokes: the still picture on them
                foreach (GameWheelModel.Mesh mesh in model.Meshes)
                {
                    if (mesh.Lod != lod || (GameWheelModel.IsBlur(mesh.Material) ? !blur : (blur && GameWheelModel.Fades(mesh.Material))))
                    {
                        continue;
                    }
                    this.AddWheelMesh("rim" + wheel.Name, mesh, model.Size(mesh, wheel), wheel, this.Draws(0, true, media, lod, "wheel", mesh.Material) ? (GameWheelModel.IsBlur(mesh.Material) ? this.files.BlurMaterial(place, own ? media + "_rightside" : media, mesh.Material, lod, letter) : this.files.RimMaterial(place, own ? media + "_rightside" : media, mesh.Material, lod, letter)) : MaterialRule.Black());
                }
                if (tire != null)
                {
                    foreach (GameWheelModel.Mesh mesh in tire.Meshes)
                    {
                        if (mesh.Lod == 0)
                        {
                            this.AddWheelMesh("tire" + wheel.Name, mesh, tire.SizeTire(mesh, wheel, model.LipRadius(wheel)), wheel, this.Draws(0, true, "", 0, "wheel", mesh.Material) ? this.files.TireMaterial(tirePlace, mesh.Material, letter) : MaterialRule.Black());
                        }
                    }
                }
                if (this.view == this.files.FirstLod)
                {
                    this.AddBrake("caliper", wheel);
                    this.AddBrake("rotor", wheel);
                }
            }
            return "   |   " + media + " (" + rimPlace.Text + ")   |   Tire" + char.ToUpperInvariant(letter) + "  front " + SizeText(wheels[0]) + ", rear " + SizeText(wheels[2]);
        }

        private static string SizeText(GameCar.Wheel wheel)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0:0}/{1:0} R{2:0.#}", wheel.Width * 1000, wheel.Aspect, wheel.RimDiameter / 0.0254);
        }

        private void AddWheelMesh(string name, GameWheelModel.Mesh source, ForzaVertex[] vertices, GameCar.Wheel wheel, GameMaterial material)
        {
            GameWheelModel.Mount(vertices, wheel, wheel.Right);
            ForzaMesh mesh = new ForzaMesh(name + "_" + source.Material, source.Material, source.Indices, vertices);
            mesh.ForceTexture = GameWheelModel.IsTire(source.Material) || name.StartsWith("tire", StringComparison.Ordinal);   // the rubber look would paint it plain black
            this.Add(mesh, material, GameWheelModel.Turned(source.Baked, wheel.Right));
            if (wheel.Front)
            {
                this.AddSteered(mesh, wheel.Centre, Vector3.Up, false);
            }
        }

        // <car>_caliperLF_LOD0.carbin...: one file per corner, modelled around the hub for its own side.
        private void AddBrake(string kind, GameCar.Wheel wheel)
        {
            string suffix = this.files.BrakeSuffix(kind, wheel.Name);
            List<Part> parts = this.files.BrakeModel(kind, wheel) ?? this.Model(suffix);
            if (parts == null || this.IsStandIn(suffix))
            {
                return;
            }
            foreach (Part part in parts)
            {
                if (part.Vertices.Length == 0 || this.files.IsPlaceholder(kind + wheel.Name, part.Material, part.Vertices.Length))
                {
                    continue;
                }
                ForzaVertex[] vertices = (ForzaVertex[]) part.Vertices.Clone();
                GameWheelModel.Mount(vertices, wheel, false);
                ForzaMesh mesh = new ForzaMesh(kind + wheel.Name + "_" + part.Material, part.Material, part.Indices, vertices);
                mesh.Technique = part.Technique;
                mesh.Settings = ArchiveEditorForm.ShaderValues(this.settings, part.Technique ?? part.Material);
                this.Add(mesh, this.Draws(1, false, kind, 0, kind, part.Material) ? this.files.Material(part.Material, ShaderTextures.Kind.Lod0, wheel.Front ? this.car.FrontCaliper : this.car.RearCaliper) : MaterialRule.Black(), part.Baked);
                if (wheel.Front)
                {
                    this.AddSteered(mesh, wheel.Centre, Vector3.Up, false);
                }
            }
        }

        // The 3D view (GameRenderer): drag turns, middle drag moves, wheel zooms, F frames the car.
        internal sealed partial class ViewPanel : Panel
        {
            private sealed class Item
            {
                public ForzaMesh Mesh;
                public GameMaterial Material;
                public Vector4[] Baked;
            }

            private readonly List<Item> items = new List<Item>();
            private readonly Timer resized = new Timer();
            private readonly Timer still = new Timer();         // the picture gets better while nothing moves
            private readonly Camera camera;
            private GameRenderer renderer;
            private Vector3? bodyColor;
            private GameScenery scenery;
            private float ground;
            private Vector2 under;
            private Vector3 center;
            private float radius;
            private bool framed;
            private int remade;
            private System.Drawing.Point lastMouse;

            public ViewPanel()
            {
                this.SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.Opaque | ControlStyles.Selectable, true);
                this.TabStop = true;
                this.camera = new Camera(this);
                this.resized.Interval = 60;
                this.resized.Tick += delegate
                {
                    if (Gpu.Busy)
                    {
                        return;     // at the next tick
                    }
                    this.resized.Stop();
                    if (this.renderer != null && this.Width > 0 && this.Height > 0)
                    {
                        this.Try(delegate { this.renderer.Resize(this.Width, this.Height); });
                        this.Redraw();
                    }
                };
                this.still.Interval = 15;
                this.still.Tick += delegate
                {
                    if (Gpu.Busy)
                    {
                        return;
                    }
                    if (this.renderer == null || !this.renderer.Unfinished || !this.Visible)
                    {
                        this.still.Stop();
                        return;
                    }
                    this.DrawOnce(false);
                };
            }

            // Why nothing is drawn; null = it is.
            public string Problem { get; private set; }

            public Camera Camera
            {
                get { return this.camera; }
            }

            public void ForgetTextures()
            {
                if (this.renderer != null)
                {
                    this.renderer.ForgetTextures();
                }
            }

            public void Moved()
            {
                if (this.renderer != null)
                {
                    this.renderer.Moved();
                }
                this.Redraw();
            }

            private bool headLamps, brakeLamps;

            public void SetLamps(bool head, bool brake)
            {
                this.headLamps = head;
                this.brakeLamps = brake;
                this.Redraw();
            }

            public void SetBodyColor(System.Drawing.Color? color)
            {
                this.bodyColor = color.HasValue ? new Vector3(Linear(color.Value.R), Linear(color.Value.G), Linear(color.Value.B)) : (Vector3?) null;
            }

            private static float Linear(byte shown)
            {
                return (float) Math.Pow(shown / 255.0, 2.2);
            }

            public bool HasScenery
            {
                get { return this.scenery != null; }
            }

            public bool Shows(GameScenery wanted)
            {
                return this.scenery == wanted;
            }

            public void SetScenery(GameScenery wanted)
            {
                if (wanted != this.scenery)
                {
                    wanted = wanted.Fresh();
                }
                this.scenery = wanted;
                if (this.renderer != null)
                {
                    this.Try(delegate { this.renderer.SetScenery(wanted); });
                }
            }

            // The car stands on the ground at this height.
            public void SetGround(float height)
            {
                Vector3 min, max;
                this.Bounds3(out min, out max);
                this.ground = height;
                this.under = (min.X <= max.X) ? new Vector2((min.X + max.X) / 2, (min.Z + max.Z) / 2) : Vector2.Zero;
                if (this.renderer != null)
                {
                    this.renderer.SetGround(this.ground, this.under);
                }
            }

            public void Clear()
            {
                if (this.renderer != null)
                {
                    this.renderer.Clear();
                }
                this.items.Clear();
            }

            public void Add(ForzaMesh mesh, GameMaterial material, Vector4[] baked)
            {
                Item item = new Item();
                item.Mesh = mesh;
                item.Material = material;
                item.Baked = baked;
                this.items.Add(item);
                if (this.renderer != null)
                {
                    this.renderer.Add(mesh, material, baked);
                }
            }

            public void Frame()
            {
                this.Measure();
                if (this.radius > 0)
                {
                    this.camera.FocusOn(this.center, this.radius * 0.62f);   // the car is long and low: the whole sphere would leave it small
                    this.Redraw();
                }
            }

            private void Bounds3(out Vector3 min, out Vector3 max)
            {
                min = new Vector3(float.MaxValue);
                max = new Vector3(float.MinValue);
                foreach (Item item in this.items)
                {
                    foreach (ForzaVertex vertex in item.Mesh.Vertices)
                    {
                        min = Vector3.Min(min, vertex.position);
                        max = Vector3.Max(max, vertex.position);
                    }
                }
            }

            private void Measure()
            {
                Vector3 min, max;
                this.Bounds3(out min, out max);
                this.radius = 0;
                if (min.X <= max.X)
                {
                    this.center = (min + max) * 0.5f;
                    this.radius = Math.Max(0.1f, (max - min).Length() * 0.5f);
                }
            }

            // Runs it; an error is written down and shown in the place of the car.
            private bool Try(MethodInvoker work)
            {
                try
                {
                    Gpu.Work(delegate { work(); });
                    return true;
                }
                catch (Exception e)
                {
                    this.Problem = e.Message;
                    ErrorLog.Write("game view", e.Message, e);
                    this.DropRenderer();
                    return false;
                }
            }

            private void DropRenderer()
            {
                this.still.Stop();
                if (this.renderer != null)
                {
                    GameRenderer old = this.renderer;
                    this.renderer = null;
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

            private void MakeRenderer()
            {
                this.Problem = null;
                this.renderer = new GameRenderer(this.Handle, this.Width, this.Height);
                if (this.scenery != null)
                {
                    this.scenery = this.scenery.Fresh();
                    this.renderer.SetScenery(this.scenery);
                }
                this.renderer.SetGround(this.ground, this.under);
                foreach (Item item in this.items)
                {
                    this.renderer.Add(item.Mesh, item.Material, item.Baked);
                }
            }

            public void Redraw()
            {
                if (this.Width <= 0 || this.Height <= 0 || this.IsDisposed || this.FindForm() == null || !this.FindForm().IsHandleCreated)
                {
                    return;
                }
                if (Gpu.Postponed(this))
                {
                    return;
                }
                if (!this.framed && this.items.Count > 0)
                {
                    this.framed = true;
                    this.Measure();
                    this.camera.FocusOn(this.center, this.radius * 0.62f);
                    this.camera.Orbit(MathHelper.ToRadians(-35f), MathHelper.ToRadians(12f), this.center);
                }
                if (this.renderer == null && !this.Try(this.MakeRenderer))
                {
                    this.Again();
                    return;
                }
                this.DrawOnce(true);
            }

            // Never under the floor (user 2026-12-16) nor through the walls.
            private const float EyeOver = 0.10f;

            // Up and down round the car, as far as the floor lets.
            private void Tilt(float angle)
            {
                float lowest = this.ground + EyeOver;
                bool over = this.camera.EyePosition.Y >= lowest - 0.001f;
                this.camera.Orbit(0f, angle, this.center);
                if (!over || this.camera.EyePosition.Y >= lowest)
                {
                    return;
                }
                float good = 0f, bad = angle, at = angle;
                for (int i = 0; i < 10; i++)
                {
                    float next = (good + bad) / 2f;
                    this.camera.Orbit(0f, next - at, this.center);
                    at = next;
                    if (this.camera.EyePosition.Y >= lowest) { good = next; } else { bad = next; }
                }
                this.camera.Orbit(0f, good - at, this.center);
            }

            private void KeepInside()
            {
                Vector3 eye = this.camera.EyePosition, kept = eye;
                kept.Y = Math.Max(kept.Y, this.ground + EyeOver);
                if (this.scenery != null)
                {
                    Vector3 middle = new Vector3(this.under.X, this.ground, this.under.Y), away = kept - middle;
                    float far = this.scenery.Reach;
                    if (away.Length() > far)
                    {
                        kept = middle + (away * (far / away.Length()));
                        kept.Y = Math.Max(kept.Y, this.ground + EyeOver);
                    }
                }
                if (kept != eye)
                {
                    this.camera.MoveTo(kept);
                }
            }

            // It failed: once more, then with another device, but not for ever.
            private void Again()
            {
                if (++this.remade > 1)
                {
                    Gpu.Forget();
                }
                if (this.remade <= 4)
                {
                    this.BeginInvoke((MethodInvoker) this.Redraw);
                }
                else
                {
                    this.Invalidate();
                }
            }

            private void DrawOnce(bool moved)
            {
                bool shown = true;
                System.Diagnostics.Stopwatch perf = PerfLog.Enabled ? PerfLog.Start() : null;
                bool drawn = this.Try(delegate
                {
                    this.KeepInside();
                    this.camera.Update(this.Width, this.Height);
                    this.renderer.Paint = this.bodyColor ?? new Vector3(0.26f);
                    this.renderer.SetLamps(this.headLamps, this.brakeLamps);
                    this.renderer.Draw(this.camera, moved);
                    if (perf != null && moved)
                    {
                        PerfLog.Frame(perf.Elapsed.TotalMilliseconds, 0);
                    }
                    shown = this.renderer.Present();
                });
                if (!drawn || !shown)
                {
                    this.DropRenderer();
                    this.Again();
                    return;
                }
                if (moved)
                {
                    this.remade = 0;
                }
                if (this.renderer.Unfinished && !this.still.Enabled)
                {
                    this.still.Start();
                }
            }

            // The finished picture at the panel's size.
            public Bitmap Picture()
            {
                this.Redraw();
                return (this.renderer != null) ? this.renderer.Picture(this.camera) : null;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                if (this.Problem != null && this.remade > 4)
                {
                    e.Graphics.Clear(ForzaTheme.Raised);
                    TextRenderer.DrawText(e.Graphics, "The Game view cannot be drawn: " + this.Problem, this.Font, this.ClientRectangle, System.Drawing.Color.White, TextFormatFlags.WordBreak | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                    return;
                }
                this.Redraw();
            }

            protected override void OnPaintBackground(PaintEventArgs e)
            {
                // the renderer paints the whole panel
            }

            protected override void OnResize(EventArgs e)
            {
                base.OnResize(e);
                this.resized.Stop();
                this.resized.Start();
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                this.Focus();
                this.lastMouse = e.Location;
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                if (e.Button == MouseButtons.None)
                {
                    return;
                }
                float dx = e.X - this.lastMouse.X, dy = e.Y - this.lastMouse.Y;
                this.lastMouse = e.Location;
                if (e.Button == MouseButtons.Left || (e.Button == MouseButtons.Middle && (Control.ModifierKeys & Keys.Alt) != 0))
                {
                    this.camera.Orbit(dx * 0.01f, 0f, this.center);
                    this.Tilt(-dy * 0.01f);
                }
                else if (e.Button == MouseButtons.Middle)
                {
                    this.camera.PanPixels(dx, dy, Vector3.Distance(this.camera.EyePosition, this.center));
                }
                else
                {
                    return;
                }
                this.Redraw();
            }

            protected override void OnMouseWheel(MouseEventArgs e)
            {
                base.OnMouseWheel(e);
                this.camera.Dolly((e.Delta > 0) ? 1 : -1, this.center);
                this.Redraw();
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    this.resized.Dispose();
                    this.DropRenderer();
                    this.still.Dispose();
                }
                base.Dispose(disposing);
            }
        }
    }
}
