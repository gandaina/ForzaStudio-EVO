namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Globalization;
    using System.IO;
    using System.Windows.Forms;
    using Matrix = Microsoft.Xna.Framework.Matrix;
    using Vector3 = Microsoft.Xna.Framework.Vector3;

    // Seats / Steering Wheel... (PART tab; made again 2026-12-26, user: "è abbastanza complicato da usare", "vorrei vedere anteprima di che
    // pezzo sto prendendo dall'auto donor", "i sedili devono essere separati"). A table: steering wheel, driver's seat, passenger's seat by
    // weight reduction 1, 2, 3, each cell with a piece of its own. Left: the piece where it comes from, before it is taken; right: the car
    // at the chosen level. Nothing is written before Apply; the cells not touched keep their rows and pieces as they are.
    internal sealed class CabinPartsForm : Form
    {
        private const string LeaveOut = "(leave out)", LookName = "newpiece";

        // Where pieces can come from: this car (no Source and no Mesh), a car or loose .carbin (Source), a 3D model (Mesh).
        internal sealed class Donor
        {
            public int Id, Version;
            public string Label, File;
            public CabinParts.Source Source;
            public ObjMesh Mesh;
            public bool IsWheel;                    // the 3D model looks like one
            public Matrix Turn = Matrix.Identity;
            public Dictionary<string, Bitmap> Looks = new Dictionary<string, Bitmap>();
            public Dictionary<string, string> LookText = new Dictionary<string, string>(), Map = new Dictionary<string, string>();
            public CabinParts.Source Made;          // the 3D model laid out for the car, of MadeVersion
            public int MadeVersion = -1;

            public override string ToString()
            {
                return this.Label;
            }
        }

        // What a cell holds. Never changed once made: two cells with the same Key are one part in the car.
        internal sealed class Pick
        {
            public Donor From;                      // null: this car
            public string Part;                     // of the donor; of this car: "" (its own), "-" (nothing), seatLa...
            public CabinParts.Place Place = CabinParts.Place.OwnSize;

            public string Key
            {
                get { return (this.From == null) ? "car:" + this.Part.ToLowerInvariant() : this.From.Id + ":" + this.From.Version + ":" + this.Part + ":" + this.Place; }
            }
        }

        // One Build of the chain and what the car was after it, kept while nothing before it changes.
        private sealed class Step
        {
            public string Key;
            public CabinParts.Target After;
            public CabinParts.Result Made;
        }

        private readonly CabinParts.Target car;
        private readonly ShaderTextures table;
        private readonly string media;
        private readonly List<KeyValuePair<int, string>> rows;
        private readonly CarbinModel cockpit;
        private readonly string driver;
        private readonly string[] slots;                                        // the order of the table: wheel, driver, passenger
        private readonly HashSet<int> has = new HashSet<int>();                 // the levels the car has
        private readonly Button[,] cells = new Button[3, 4];
        private readonly Pick[,] picks = new Pick[3, 4], before = new Pick[3, 4];
        private int row, level;                                                 // the cell chosen
        private readonly List<Donor> donors = new List<Donor>();
        private readonly Donor thisCar = new Donor { Label = "This car" };

        private readonly ComboBox donor = new ComboBox(), part = new ComboBox(), place = new ComboBox();
        private readonly Button use = new Button(), copy = new Button(), own = new Button(), none = new Button(), apply = new Button();
        private readonly CheckBox both = new CheckBox(), donorCabin = new CheckBox(), cabin = new CheckBox();
        private readonly Label fromTitle = new Label(), hint = new Label(), status = new Label(), empty = new Label();
        private readonly RadioButton[] levelTabs = new RadioButton[4];
        private readonly DataGridView grid = new DataGridView();
        private readonly List<Button> turns = new List<Button>();
        private readonly ContextMenuStrip menu = new ContextMenuStrip();
        private readonly PartPreviewControl donorView = new PartPreviewControl { KeepView = true, PlainSelected = true }, carView = new PartPreviewControl { KeepView = true };
        private readonly Timer wait = new Timer();
        private readonly Func<CabinParts.Source> pickCar;
        private readonly Func<string, CabinParts.Source> openCarbin;
        private readonly List<Step> chain = new List<Step>();
        private List<KeyValuePair<int, string>> after;                          // the rows with the table's choices
        private List<string> donorParts = new List<string>(), carParts = new List<string>();
        private string donorShown;                                              // the model on the left preview
        private Bitmap donorPicture, carPicture;
        private bool filling, framed;

        public CabinParts.Result Result { get; private set; }
        public Dictionary<int, Dictionary<string, string>> Choices { get; private set; }     // level -> slot -> new part, CabinRows.Own or None
        public List<string> NewParts { get; private set; }

        // pickCar: the editor's list of cars (null: cancelled). openCarbin: a loose .carbin with the files next to it.
        public CabinPartsForm(CabinParts.Target car, ShaderTextures table, string media, List<KeyValuePair<int, string>> rows, Func<CabinParts.Source> pickCar, Func<string, CabinParts.Source> openCarbin)
        {
            this.car = car;
            this.table = table;
            this.media = media;
            this.rows = rows;
            this.after = rows;
            this.pickCar = pickCar;
            this.openCarbin = openCarbin;
            this.cockpit = new CarbinModel(car.Models["_cockpit"]);
            this.driver = CabinParts.DriverSeat(this.cockpit);
            this.slots = new string[] { CabinParts.Wheel, this.driver, (this.driver == "seatL") ? "seatR" : "seatL" };
            this.AutoScaleMode = AutoScaleMode.None;
            this.Text = "Seats / Steering Wheel: " + media;
            this.ClientSize = new Size(1180, 742);
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = this.MinimizeBox = this.ShowInTaskbar = false;
            this.StartPosition = FormStartPosition.CenterParent;

            // the table
            for (int l = 1; l <= 3; l++)
            {
                int at = l;
                if (rows.Exists(delegate(KeyValuePair<int, string> r) { return r.Key == at; }))
                {
                    this.has.Add(l);
                }
                this.Caption("Weight reduction " + l + (this.has.Contains(l) ? "" : " (not on this car)"), 136 + ((l - 1) * 216), 10, 210);
            }
            for (int r = 0; r < 3; r++)
            {
                string slot = this.slots[r];
                this.Caption(NameOf(r), 12, 44 + (r * 46), 120);
                for (int l = 1; l <= 3; l++)
                {
                    int atRow = r, atLevel = l;
                    string calls = this.rows.Find(delegate(KeyValuePair<int, string> one) { return one.Key == atLevel; }).Value ?? "";
                    this.picks[r, l] = this.before[r, l] = new Pick { Part = CabinRows.Now(calls, slot) };
                    Button cell = new Button();
                    cell.SetBounds(136 + ((l - 1) * 216), 30 + (r * 46), 210, 42);
                    cell.Enabled = this.has.Contains(l) && this.cockpit.Find(slot) != null;
                    cell.Click += delegate { this.Choose(atRow, atLevel); };
                    this.cells[r, l] = cell;
                    this.Controls.Add(cell);
                }
            }
            this.copy.Text = "Same on the Other Levels";
            this.copy.SetBounds(800, 30, 180, 30);
            this.copy.Click += delegate { this.CopyToLevels(); };
            this.own.Text = "Back to the Car's Own";
            this.own.SetBounds(988, 30, 180, 30);
            this.own.Click += delegate { this.Put(new Pick { Part = CabinRows.Own }, false); };
            this.none.Text = "Take the Seat Out";
            this.none.SetBounds(800, 66, 180, 30);
            this.none.Click += delegate { this.Put(new Pick { Part = CabinRows.None }, false); };
            this.hint.SetBounds(800, 104, 368, 64);
            this.hint.ForeColor = ForzaTheme.TextDim;
            this.hint.Text = "Click a cell, choose a piece on the left, then \"Use It\". Cells you do not touch stay as they are.";

            // left: where the piece comes from
            this.fromTitle.SetBounds(12, 178, 568, 20);
            this.donor.DropDownStyle = this.part.DropDownStyle = this.place.DropDownStyle = ComboBoxStyle.DropDownList;
            this.donor.SetBounds(12, 201, 330, 24);
            this.donor.Items.Add(this.thisCar);
            this.donor.SelectedIndexChanged += delegate { this.DonorChanged(null); };
            Button fromCar = new Button(), fromFile = new Button();
            fromCar.Text = "Another Car...";
            fromCar.SetBounds(348, 199, 100, 28);
            fromCar.Click += delegate { this.PickCar(); };
            fromFile.Text = "Carbin / 3D File...";
            fromFile.SetBounds(454, 199, 126, 28);
            fromFile.Click += delegate { this.Browse(); };
            this.part.SetBounds(12, 233, 330, 24);
            this.part.MaxDropDownItems = 24;
            this.part.SelectedIndexChanged += delegate { this.PartChanged(); };
            this.place.SetBounds(348, 233, 232, 24);
            this.place.SelectedIndexChanged += delegate { this.PlaceChanged(); };
            this.empty.SetBounds(12, 263, 568, 326);
            this.empty.TextAlign = ContentAlignment.MiddleCenter;
            this.empty.ForeColor = ForzaTheme.TextDim;
            this.donorCabin.Text = "Show it in its cabin (in orange)";
            this.donorCabin.SetBounds(12, 594, 240, 24);
            this.donorCabin.CheckedChanged += delegate { this.ShowDonorPart(); };
            this.both.Text = "Both seats";
            this.both.SetBounds(262, 594, 100, 24);
            this.both.CheckedChanged += delegate { this.Relabel(); };
            this.use.SetBounds(12, 622, 568, 34);
            this.use.Click += delegate { this.Put(this.Draft(), true); };

            // of a 3D model only
            for (int axis = 0; axis < 3; axis++)
            {
                int around = axis;
                Button button = new Button();
                button.Text = "Turn 90° " + "XYZ"[axis];
                button.SetBounds(12 + (axis * 92), 474, 88, 24);
                button.Click += delegate
                {
                    const float Quarter = (float) (Math.PI / 2);
                    this.Current.Turn *= (around == 0) ? Matrix.CreateRotationX(Quarter) : (around == 1) ? Matrix.CreateRotationY(Quarter) : Matrix.CreateRotationZ(Quarter);
                    this.MeshChanged();
                };
                this.turns.Add(button);
                this.Controls.Add(button);
            }
            this.grid.SetBounds(12, 502, 568, 88);
            this.grid.AllowUserToAddRows = this.grid.AllowUserToDeleteRows = this.grid.AllowUserToResizeRows = false;
            this.grid.RowHeadersVisible = false;
            this.grid.EditMode = DataGridViewEditMode.EditOnEnter;
            DataGridViewTextBoxColumn name = new DataGridViewTextBoxColumn { HeaderText = "Material of the 3D file", ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill };
            DataGridViewTextBoxColumn count = new DataGridViewTextBoxColumn { HeaderText = "Triangles", ReadOnly = true, Width = 66 };
            DataGridViewComboBoxColumn target = new DataGridViewComboBoxColumn { HeaderText = "Material of the car", Width = 140, FlatStyle = FlatStyle.Flat, MaxDropDownItems = 20 };
            target.Items.Add(LeaveOut);
            target.Items.AddRange(this.Materials().ToArray());
            DataGridViewButtonColumn look = new DataGridViewButtonColumn { HeaderText = "Colour / picture", Width = 120, FlatStyle = FlatStyle.Flat };
            this.grid.Columns.AddRange(name, count, target, look);
            this.grid.CellContentClick += delegate(object sender, DataGridViewCellEventArgs e)
            {
                if (e.ColumnIndex == 3 && e.RowIndex >= 0)
                {
                    this.grid.CurrentCell = this.grid.Rows[e.RowIndex].Cells[3];
                    Rectangle at = this.grid.GetCellDisplayRectangle(3, e.RowIndex, false);
                    this.menu.Show(this.grid, at.Left, at.Bottom);
                }
            };
            this.grid.CurrentCellDirtyStateChanged += delegate
            {
                if (this.grid.IsCurrentCellDirty)
                {
                    this.grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
                }
            };
            this.grid.CellValueChanged += delegate(object sender, DataGridViewCellEventArgs e)
            {
                if (!this.filling && e.ColumnIndex == 2 && e.RowIndex >= 0)
                {
                    string to = this.grid.Rows[e.RowIndex].Cells[2].Value as string;
                    this.Current.Map[(string) this.grid.Rows[e.RowIndex].Cells[0].Value] = (to == LeaveOut) ? "" : to;
                    this.MeshChanged();
                }
            };
            this.grid.DataError += delegate(object sender, DataGridViewDataErrorEventArgs e) { e.ThrowException = false; };
            this.menu.Items.Add("Picture...", null, delegate { this.PickPicture(); });
            this.menu.Items.Add("One colour...", null, delegate { this.PickColour(); });

            // right: the car as it will be
            this.Caption("On your car, with weight reduction", 600, 178, 230);
            for (int l = 1; l <= 3; l++)
            {
                RadioButton tab = new RadioButton();
                tab.Appearance = Appearance.Button;
                tab.TextAlign = ContentAlignment.MiddleCenter;
                tab.Text = l.ToString(CultureInfo.InvariantCulture);
                tab.SetBounds(600 + ((l - 1) * 66), 199, 60, 28);
                tab.Enabled = this.has.Contains(l);
                tab.CheckedChanged += delegate { this.ShowCar(); };
                this.levelTabs[l] = tab;
                this.Controls.Add(tab);
            }
            this.carView.SetBounds(600, 233, 568, 356);
            this.cabin.Text = "Show the rest of the cabin";
            this.cabin.SetBounds(600, 594, 300, 24);
            this.cabin.CheckedChanged += delegate
            {
                this.ShowCar();
                this.FrameCar();
            };
            this.status.SetBounds(600, 622, 568, 76);

            Label note = this.Caption("Every new piece stays a part of its own: move, turn and scale it in the PART tab until you save.", 12, 712, 620);
            note.ForeColor = ForzaTheme.TextDim;
            this.apply.Text = "Apply";
            this.apply.Enabled = false;
            this.apply.SetBounds(942, 702, 110, 30);
            this.apply.DialogResult = DialogResult.OK;
            Button cancel = new Button();
            cancel.Text = "Cancel";
            cancel.SetBounds(1058, 702, 110, 30);
            cancel.DialogResult = DialogResult.Cancel;
            this.CancelButton = cancel;
            this.Controls.AddRange(new Control[] { this.copy, this.own, this.none, this.hint, this.fromTitle, this.donor, fromCar, fromFile, this.part, this.place, this.donorView, this.empty,
                this.donorCabin, this.both, this.use, this.grid, this.carView, this.cabin, this.status, this.apply, cancel });
            this.LayLeft(false);
            ForzaTheme.Apply(this);
            ForzaTheme.StyleGrid(this.grid);
            this.fromTitle.Font = ForzaTheme.Bold;
            for (int l = 1; l <= 3; l++)
            {
                this.levelTabs[l].FlatStyle = FlatStyle.Flat;
                this.levelTabs[l].FlatAppearance.BorderColor = ForzaTheme.Line;
                this.levelTabs[l].FlatAppearance.CheckedBackColor = ForzaTheme.Selection;
            }
            this.wait.Interval = 200;
            this.wait.Tick += delegate { this.Make(); };
            this.Shown += delegate
            {
                for (int r = 0; r < 3; r++)
                {
                    for (int l = 1; l <= 3; l++)
                    {
                        if (this.cells[r, l].Enabled)
                        {
                            this.Choose(r, l);
                            this.Make();
                            return;
                        }
                    }
                }
            };
            this.FormClosed += delegate
            {
                this.wait.Dispose();
                this.menu.Dispose();
                foreach (Donor one in this.donors)
                {
                    foreach (Bitmap picture in one.Looks.Values)
                    {
                        picture.Dispose();
                    }
                    foreach (CabinParts.Source source in new CabinParts.Source[] { one.Source, one.Made })
                    {
                        foreach (Bitmap picture in (source == null) ? new Bitmap[0] : new Bitmap[] { source.Interior, source.Body })
                        {
                            if (picture != null)
                            {
                                picture.Dispose();
                            }
                        }
                    }
                }
            };
        }

        private static string NameOf(int row)
        {
            return (row == 0) ? "Steering wheel" : (row == 1) ? "Driver's seat" : "Passenger's seat";
        }

        private Donor Current
        {
            get { return (this.donor.SelectedItem as Donor) ?? this.thisCar; }
        }

        private Label Caption(string text, int x, int y, int width)
        {
            Label label = new Label();
            label.Text = text;
            label.SetBounds(x, y, width, 18);
            this.Controls.Add(label);
            return label;
        }

        // ---- the table ----

        // A cell clicked: its piece on the left, its level on the right.
        internal void Choose(int row, int level)
        {
            int kind = this.row;
            this.row = row;
            this.level = level;
            this.levelTabs[level].Checked = true;
            if (this.cabin.Checked && kind != row)
            {
                this.FrameCar();
            }
            Pick pick = this.picks[row, level];
            this.filling = true;
            this.donor.SelectedItem = pick.From ?? this.thisCar;
            this.filling = false;
            this.DonorChanged(pick);
        }

        // The piece on the left as a cell would hold it; null: there is none.
        private Pick Draft()
        {
            Donor from = this.Current;
            string name = this.part.SelectedItem as string;
            if (from.Mesh == null && name == null)
            {
                return null;
            }
            if (from == this.thisCar)
            {
                return new Pick { Part = (CabinParts.SlotOf(name) == null) ? CabinRows.Own : name };
            }
            return new Pick { From = from, Part = (from.Mesh != null) ? "" : name, Place = (CabinParts.Place) ((this.place.SelectedIndex + 1) % 3) };
        }

        // The same piece for the seat on the other side: seatR for seatL. Null: the donor has none.
        private Pick ForOther(Pick pick)
        {
            string slot = this.slots[this.row], other = this.slots[3 - this.row];
            if (pick.From != null && pick.From.Mesh != null)
            {
                return pick;
            }
            if (pick.Part == CabinRows.Own || pick.Part == CabinRows.None)
            {
                return pick;
            }
            string name = pick.Part.StartsWith(slot, StringComparison.OrdinalIgnoreCase) ? other + pick.Part.Substring(slot.Length) : null;
            string found = (name == null) ? null : ((pick.From == null) ? Names(this.cockpit) : Names(pick.From)).Find(delegate(string n) { return n.Equals(name, StringComparison.OrdinalIgnoreCase); });
            return (found == null) ? null : new Pick { From = pick.From, Part = found, Place = pick.Place };
        }

        private bool BothSeats
        {
            get { return this.both.Checked && this.row > 0 && this.cells[3 - this.row, this.level].Enabled; }
        }

        internal void Put(Pick pick, bool withOther)
        {
            if (pick == null)
            {
                return;
            }
            this.picks[this.row, this.level] = pick;
            string missing = null;
            if (withOther && this.BothSeats)
            {
                Pick other = this.ForOther(pick);
                if (other != null)
                {
                    this.picks[3 - this.row, this.level] = other;
                }
                else
                {
                    missing = "There is no matching seat for the other side: only the " + NameOf(this.row).ToLowerInvariant() + " was changed.";
                }
            }
            this.Choose(this.row, this.level);
            this.Changed();
            if (missing != null)
            {
                MessageBox.Show(this, missing, this.Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        internal void CopyToLevels()
        {
            foreach (int l in this.has)
            {
                this.picks[this.row, l] = this.picks[this.row, this.level];
            }
            this.Changed();
        }

        private bool IsChanged(int r, int l)
        {
            return this.picks[r, l].Key != this.before[r, l].Key;
        }

        // The label without the game and package in brackets.
        private static string Short(string label)
        {
            int at = label.IndexOf(" (", StringComparison.Ordinal);
            return (at > 0) ? label.Substring(0, at) : label;
        }

        // The words and colours of the table and the buttons.
        private void Relabel()
        {
            for (int r = 0; r < 3; r++)
            {
                for (int l = 1; l <= 3; l++)
                {
                    Pick pick = this.picks[r, l];
                    Button cell = this.cells[r, l];
                    cell.Text = !cell.Enabled ? "-" : (pick.From != null) ? Short(pick.From.Label) + ((pick.Part.Length > 0) ? "\n" + pick.Part : "")
                        : (pick.Part == CabinRows.Own) ? "The car's own" : (pick.Part == CabinRows.None) ? "Taken out" : pick.Part + "\n(already on the car)";
                    bool chosen = r == this.row && l == this.level;
                    cell.BackColor = chosen ? ForzaTheme.Selection : ForzaTheme.Raised;
                    cell.ForeColor = (cell.Enabled && this.IsChanged(r, l)) ? ForzaTheme.Yellow : ForzaTheme.Text;
                }
            }
            if (this.level == 0)
            {
                return;
            }
            Pick now = this.picks[this.row, this.level], draft = this.Draft();
            this.fromTitle.Text = "Choose a piece for: " + NameOf(this.row) + ", weight reduction " + this.level;
            this.both.Visible = this.row > 0;
            this.none.Enabled = this.row == 2 && now.Part != CabinRows.None;
            this.own.Enabled = now.From != null || now.Part != CabinRows.Own;
            this.copy.Enabled = new List<int>(this.has).Exists(delegate(int l) { return this.picks[this.row, l].Key != now.Key; });
            Pick other = (draft != null && this.BothSeats) ? this.ForOther(draft) : null;
            bool same = draft != null && draft.Key == now.Key && (other == null || other.Key == this.picks[3 - this.row, this.level].Key);
            this.use.Enabled = draft != null;          // greyed words cannot be read: pressed again it changes nothing
            this.use.ForeColor = same ? ForzaTheme.TextDim : ForzaTheme.Text;
            this.use.BackColor = same ? ForzaTheme.Raised : ForzaTheme.RedDark;
            this.use.Text = same ? "This piece is in use here" : "Use It: " + (this.BothSeats ? "both seats" : NameOf(this.row).ToLowerInvariant()) + ", weight reduction " + this.level;
        }

        // ---- left: where the piece comes from ----

        private void PickCar()
        {
            CabinParts.Source picked = this.pickCar();
            if (picked != null)
            {
                this.Use(picked);
            }
        }

        private void Browse()
        {
            using (OpenFileDialog dialog = new OpenFileDialog())
            {
                dialog.Title = "Seat or steering wheel";
                dialog.Filter = "Forza model or 3D model|*.carbin;*.obj;*.fbx;*.gltf;*.glb|Forza model (*.carbin)|*.carbin|3D model (*.obj;*.fbx;*.gltf;*.glb)|*.obj;*.fbx;*.gltf;*.glb";
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    this.Open(dialog.FileName);
                }
            }
        }

        internal void Open(string path)
        {
            this.Cursor = Cursors.WaitCursor;
            try
            {
                if (path.EndsWith(".carbin", StringComparison.OrdinalIgnoreCase))
                {
                    this.Use(this.openCarbin(path));
                }
                else
                {
                    this.Use(path, KitModelForm.Read(path, CabinParts.Slots[0]));
                }
            }
            catch (Exception e)
            {
                MessageBox.Show(this, Path.GetFileName(path) + " cannot be read: " + e.Message, this.Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                this.Cursor = Cursors.Default;
            }
        }

        // A car or a loose .carbin: shown on the left, in no cell yet.
        internal void Use(CabinParts.Source picked)
        {
            this.AddDonor(new Donor { Label = picked.Label, Source = picked });
        }

        // A 3D model: its materials with the colours and pictures of the .mtl.
        internal void Use(string path, ObjMesh read)
        {
            Dictionary<string, KeyValuePair<string, Color>> library = path.EndsWith(".obj", StringComparison.OrdinalIgnoreCase) ? Mtl(path) : new Dictionary<string, KeyValuePair<string, Color>>();
            Donor made = new Donor { Label = Path.GetFileName(path), File = path, Mesh = read };
            Vector3 size = SizeOf(read);
            float large = Math.Max(size.X, Math.Max(size.Y, size.Z));
            // a wheel is as high as wide (or nearly) and flat; a seat is not. In any unit
            float thin = Math.Min(size.X, Math.Min(size.Y, size.Z)), middle = size.X + size.Y + size.Z - large - thin;
            made.IsWheel = thin < large * 0.6f && middle > large * 0.8f;
            List<string> materials = this.Materials();
            string usual = materials.Find(delegate(string m) { return m == (made.IsWheel ? "leather" : "cloth"); }) ?? materials.Find(delegate(string m) { return m == "leather" || m == "plastic"; }) ?? ((materials.Count > 0) ? materials[0] : "");
            foreach (ObjMesh.Material material in read.Materials)
            {
                KeyValuePair<string, Color> has;
                Bitmap picture = null;
                Color colour = Color.FromArgb(48, 48, 50);
                if (library.TryGetValue(material.Name, out has))
                {
                    picture = (has.Key == null) ? null : ReadPicture(has.Key);
                    colour = has.Value;
                }
                made.Looks[material.Name] = picture ?? OnePixel(colour);
                made.LookText[material.Name] = (picture == null) ? "colour" : Path.GetFileName(has.Key);
                made.Map[material.Name] = materials.Find(delegate(string m) { return m.Equals(material.Name, StringComparison.OrdinalIgnoreCase); }) ?? usual;
            }
            this.AddDonor(made);
        }

        private static Vector3 SizeOf(ObjMesh mesh)
        {
            Vector3 min, max;
            CabinParts.Box(CabinParts.MeshPoints(mesh), out min, out max);
            return max - min;
        }

        private void AddDonor(Donor made)
        {
            made.Id = this.donors.Count + 1;
            this.donors.Add(made);
            this.donor.Items.Add(made);
            this.donor.SelectedItem = made;
        }

        private static List<string> Names(CarbinModel model)
        {
            return model.Sections.ConvertAll(delegate(CarbinModel.Section s) { return s.Name; });
        }

        private static List<string> Names(Donor from)
        {
            byte[] model;
            return Names(new CarbinModel(from.Source.Models.TryGetValue("_cockpit", out model) ? model : from.Source.Models[""]));
        }

        // Another donor on the left, or another cell: its pieces of the kind first, the cell's or the likeliest chosen.
        private void DonorChanged(Pick held)
        {
            if (this.filling || this.level == 0)
            {
                return;
            }
            Donor from = this.Current;
            string slot = this.slots[this.row], kind = (slot == CabinParts.Wheel) ? slot : "seat", chosen = null;
            this.filling = true;
            this.part.Items.Clear();
            this.place.Items.Clear();
            this.grid.Rows.Clear();
            if (from == this.thisCar)
            {
                List<string> mine = Names(this.cockpit).FindAll(delegate(string n) { return n.Equals(slot, StringComparison.OrdinalIgnoreCase) || slot.Equals(CabinParts.SlotOf(n), StringComparison.OrdinalIgnoreCase); });
                mine.Sort(StringComparer.OrdinalIgnoreCase);
                this.part.Items.AddRange(mine.ToArray());
                chosen = mine.Find(delegate(string n) { return held != null && n.Equals(held.Part, StringComparison.OrdinalIgnoreCase); }) ?? mine.Find(delegate(string n) { return n.Equals(slot, StringComparison.OrdinalIgnoreCase); });
            }
            else
            {
                this.place.Items.AddRange(new object[] { "In its own size", "As large as the car's" });
                CabinParts.Place at = CabinParts.Place.OwnSize;
                if (from.Mesh != null)
                {
                    this.place.Items.Add("As in the file (metres)");
                    Vector3 size = SizeOf(from.Mesh);
                    float large = Math.Max(size.X, Math.Max(size.Y, size.Z));
                    at = (large < 0.25f || large > 2) ? CabinParts.Place.SameSize : at;             // not metres
                    foreach (ObjMesh.Material material in from.Mesh.Materials)
                    {
                        string to = from.Map[material.Name];
                        this.grid.Rows.Add(material.Name, material.Triangles.Count.ToString("N0", CultureInfo.CurrentCulture), string.IsNullOrEmpty(to) ? LeaveOut : to, from.LookText[material.Name]);
                    }
                }
                else
                {
                    List<string> all = Names(from);
                    all.Sort(StringComparer.OrdinalIgnoreCase);
                    List<string> first = all.FindAll(delegate(string n) { return n.StartsWith(kind, StringComparison.OrdinalIgnoreCase); });
                    this.part.Items.AddRange(first.ToArray());
                    this.part.Items.AddRange(all.FindAll(delegate(string n) { return !first.Contains(n); }).ToArray());
                    chosen = (held != null) ? held.Part : first.Find(delegate(string n) { return n.Equals(slot, StringComparison.OrdinalIgnoreCase); }) ?? ((first.Count > 0) ? first[0] : null);
                }
                this.place.SelectedIndex = ((int) ((held != null) ? held.Place : at) + 2) % 3;
            }
            this.part.SelectedItem = chosen;
            this.part.Visible = from.Mesh == null;
            this.place.Visible = from != this.thisCar;
            this.filling = false;
            this.LayLeft(from.Mesh != null);
            this.DrawDonor();
            this.Relabel();
        }

        // The options of a 3D model are there only with one.
        private void LayLeft(bool model)
        {
            this.donorView.SetBounds(12, 263, 568, model ? 206 : 326);
            this.empty.Bounds = this.donorView.Bounds;
            this.grid.Visible = model;
            this.turns.ForEach(delegate(Button b) { b.Visible = model; });
        }

        private void PartChanged()
        {
            if (!this.filling)
            {
                this.ShowDonorPart();
                this.Relabel();
            }
        }

        // A size chosen for a piece in use goes to every cell of the row that has it.
        private void PlaceChanged()
        {
            if (this.filling)
            {
                return;
            }
            Pick now = this.picks[this.row, this.level], draft = this.Draft();
            if (draft != null && now.From == draft.From && now.Part == draft.Part && now.Key != draft.Key)
            {
                string old = now.Key;
                for (int l = 1; l <= 3; l++)
                {
                    this.picks[this.row, l] = (this.picks[this.row, l].Key == old) ? draft : this.picks[this.row, l];
                }
                this.Changed();
            }
            if (this.Current.Mesh != null)
            {
                this.DrawDonor();
            }
            this.Relabel();
        }

        // Turned, another material or picture: every cell with this file follows.
        private void MeshChanged()
        {
            Donor from = this.Current;
            from.Version++;
            this.DrawDonor();
            foreach (Pick pick in this.picks)
            {
                if (pick != null && pick.From == from)
                {
                    this.Changed();
                    return;
                }
            }
        }

        private void DrawDonor()
        {
            Donor from = this.Current;
            string key = from.Id + ":" + from.Version + ((from.Mesh != null) ? this.slots[this.row] + this.place.SelectedIndex : "");
            if (key != this.donorShown)
            {
                this.donorShown = null;
                this.donorParts.Clear();
                this.Cursor = Cursors.WaitCursor;
                Bitmap old = this.donorPicture;
                try
                {
                    byte[] model = null, interior = null;
                    bool closeUp = true;
                    if (from == this.thisCar)
                    {
                        model = this.car.Models["_cockpit"];
                        interior = this.car.Interior;
                    }
                    else if (from.Mesh != null)
                    {
                        CabinParts.Source made = this.Laid(from);
                        if (made == null)
                        {
                            this.NothingToShow("Every material of the file is left out.");
                            return;
                        }
                        model = CabinParts.Look(this.car.Models["_cockpit"], made, this.slots[this.row], LookName, this.Draft().Place);
                        interior = this.car.Interior;
                    }
                    else
                    {
                        closeUp = from.Source.Models.TryGetValue("_cockpit", out model);
                        model = closeUp ? model : from.Source.Models[""];
                    }
                    Bitmap picture = (interior != null) ? new XdsTexture((byte[]) interior.Clone()).GetLevelBitmap(0)
                        : (from.Source != null) ? Copy(closeUp ? from.Source.Interior : from.Source.Body) : null;
                    Bitmap sheet = (from.Mesh != null) ? Copy(from.Made.Interior) : null;
                    this.donorPicture = sheet ?? picture;
                    this.donorView.LoadModel(((from == this.thisCar || from.Mesh != null) ? this.media : "donor") + (closeUp ? "_cockpit.carbin" : ".carbin"), model, delegate(string technique) { return ArchiveEditorForm.ShaderValues(null, technique); },
                        delegate(string material, bool lod0) { return (closeUp ? InteriorAtlas.Reads(this.table, "_cockpit", material) : CabinParts.Colour(this.table, material, ShaderTextures.Kind.Main)) ? (sheet ?? picture) : null; });
                    if (sheet != null && picture != null)
                    {
                        picture.Dispose();
                    }
                    this.donorParts = Names(new CarbinModel(model));
                    this.donorShown = key;
                }
                catch (Exception e)
                {
                    this.NothingToShow("It cannot be shown: " + e.Message);
                    return;
                }
                finally
                {
                    if (old != null && old != this.donorPicture)
                    {
                        old.Dispose();
                    }
                    this.Cursor = Cursors.Default;
                }
            }
            this.ShowDonorPart();
        }

        private static Bitmap Copy(Bitmap picture)
        {
            return (picture == null) ? null : new Bitmap(picture);
        }

        private void NothingToShow(string text)
        {
            this.empty.Text = text;
            this.donorView.Visible = false;
        }

        // The chosen piece alone with its textures, or in orange in its cabin.
        private void ShowDonorPart()
        {
            if (this.filling || this.donorShown == null)
            {
                return;
            }
            bool model = this.Current.Mesh != null;
            string name = model ? LookName : this.part.SelectedItem as string;
            if (name == null || !this.donorParts.Contains(name))
            {
                this.NothingToShow("No piece to show: choose one from the list, another car or a file.");
                return;
            }
            this.donorView.Visible = true;
            string slot = this.slots[this.row];
            List<string> see = this.donorCabin.Checked ? this.donorParts.FindAll(delegate(string n)
            {
                // the car's own pieces of the same kind would lie on the new one
                return n == name || (!Covers(n) && (model ? n != slot && CabinParts.SlotOf(n) == null : this.Current != this.thisCar || (n != slot && CabinParts.SlotOf(n) != slot)));
            }) : new List<string> { name };
            this.donorView.ShowOnly(see, this.donorCabin.Checked ? name : null);
            this.Frame(this.donorView, name, this.donorCabin.Checked);
        }

        // The dark glass and the hood of a cockpit model would hide the pieces.
        private static bool Covers(string part)
        {
            return Array.Exists(new string[] { "glass", "lexan", "hood" }, delegate(string n) { return part.StartsWith(n, StringComparison.OrdinalIgnoreCase); });
        }

        // The wheel as the driver sees it; a seat from the front, from the dashboard when the cabin is around it.
        private void Frame(PartPreviewControl view, string part, bool inside)
        {
            if (this.row == 0)
            {
                view.FrameParts(new List<string> { part }, 270, -12, inside ? 1.2f : 1);
            }
            else
            {
                view.FrameParts(new List<string> { part }, inside ? 90 : 65, inside ? -28 : -14, inside ? 0.5f : 0.9f);
            }
        }

        // The 3D model with its pictures on one sheet; null when every material is left out.
        private CabinParts.Source Laid(Donor from)
        {
            if (from.MadeVersion == from.Version)
            {
                return from.Made;
            }
            if (from.Made != null)
            {
                from.Made.Interior.Dispose();
            }
            from.Made = null;
            from.MadeVersion = from.Version;
            ObjMesh used = new ObjMesh();
            used.Materials.AddRange(from.Mesh.Materials.FindAll(delegate(ObjMesh.Material m) { return !string.IsNullOrEmpty(from.Map[m.Name]); }));
            if (used.Materials.Count == 0)
            {
                return null;
            }
            int mask = 255;
            if (this.car.Interior != null)
            {
                using (Bitmap interior = new XdsTexture((byte[]) this.car.Interior.Clone()).GetLevelBitmap(0))
                {
                    mask = CabinParts.Mask(this.cockpit, interior, delegate(string material) { return InteriorAtlas.Reads(this.table, "_cockpit", material); });
                }
            }
            CabinParts.Source made = new CabinParts.Source { Label = from.Label, Map = new Dictionary<string, string>(from.Map) };
            made.Interior = CabinParts.Compose(KitModelForm.Placed(used, from.Turn, null), from.Looks, mask, out made.Mesh);
            return from.Made = made;
        }

        private void PickPicture()
        {
            using (OpenFileDialog dialog = new OpenFileDialog())
            {
                dialog.Title = "Picture of " + this.grid.CurrentRow.Cells[0].Value;
                dialog.Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff";
                dialog.InitialDirectory = Path.GetDirectoryName(this.Current.File);
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    Bitmap picture = ReadPicture(dialog.FileName);
                    if (picture == null)
                    {
                        MessageBox.Show(this, Path.GetFileName(dialog.FileName) + " cannot be read.", this.Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                        return;
                    }
                    this.SetLook(picture, Path.GetFileName(dialog.FileName));
                }
            }
        }

        private void PickColour()
        {
            using (ColorDialog dialog = new ColorDialog())
            {
                dialog.FullOpen = true;
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    this.SetLook(OnePixel(dialog.Color), "colour");
                }
            }
        }

        private void SetLook(Bitmap picture, string text)
        {
            Donor from = this.Current;
            string name = (string) this.grid.CurrentRow.Cells[0].Value;
            from.Looks[name].Dispose();
            from.Looks[name] = picture;
            from.LookText[name] = text;
            this.grid.CurrentRow.Cells[3].Value = text;
            this.MeshChanged();
        }

        // The cockpit materials that show the interior texture, so a picture or a colour can be given to them.
        private List<string> Materials()
        {
            List<string> found = new List<string>();
            foreach (CarbinModel.Section section in this.cockpit.Sections)
            {
                foreach (CarbinModel.SubSection sub in section.SubSections)
                {
                    if (!found.Contains(sub.Name) && InteriorAtlas.Reads(this.table, "_cockpit", sub.Name))
                    {
                        found.Add(sub.Name);
                    }
                }
            }
            found.Sort(StringComparer.OrdinalIgnoreCase);
            return found;
        }

        // The .mtl next to an OBJ: material -> its picture (null: none) and its colour.
        private static Dictionary<string, KeyValuePair<string, Color>> Mtl(string obj)
        {
            Dictionary<string, KeyValuePair<string, Color>> found = new Dictionary<string, KeyValuePair<string, Color>>();
            string folder = Path.GetDirectoryName(Path.GetFullPath(obj)), name = null;
            string file = Beside(folder, Path.GetFileNameWithoutExtension(obj) + ".mtl");
            foreach (string line in File.ReadLines(obj))
            {
                if (line.StartsWith("mtllib ", StringComparison.Ordinal))
                {
                    file = Beside(folder, line.Substring(7).Trim()) ?? file;
                    break;
                }
            }
            foreach (string raw in (file == null) ? new string[0] : File.ReadAllLines(file))
            {
                string line = raw.Trim();
                string[] words = line.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (words.Length < 2)
                {
                    continue;
                }
                KeyValuePair<string, Color> had;
                if (words[0] == "newmtl")
                {
                    name = line.Substring(6).Trim();
                    found[name] = new KeyValuePair<string, Color>(null, Color.Gray);
                }
                else if (name != null && words[0] == "Kd" && words.Length >= 4)
                {
                    had = found[name];
                    found[name] = new KeyValuePair<string, Color>(had.Key, Color.FromArgb(Part(words[1]), Part(words[2]), Part(words[3])));
                }
                else if (name != null && words[0].Equals("map_Kd", StringComparison.OrdinalIgnoreCase))
                {
                    had = found[name];
                    found[name] = new KeyValuePair<string, Color>(Beside(folder, line.Substring(6).Trim()) ?? Beside(folder, words[words.Length - 1]), had.Value);
                }
            }
            return found;
        }

        private static int Part(string text)
        {
            float value;
            float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
            return (int) (Math.Max(0, Math.Min(1, value)) * 255);
        }

        private static string Beside(string folder, string name)
        {
            try
            {
                string alone = Path.GetFileName(name.Replace('/', '\\'));
                return Array.Find(new string[] { Path.Combine(folder, name), Path.Combine(folder, alone), Path.Combine(Path.Combine(folder, "textures"), alone) }, File.Exists);
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        // A copy, so the file is not held; null when Windows cannot read it (dds, tga).
        private static Bitmap ReadPicture(string path)
        {
            try
            {
                using (Image image = Image.FromFile(path))
                {
                    return new Bitmap(image);
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static Bitmap OnePixel(Color colour)
        {
            Bitmap pixel = new Bitmap(1, 1);
            pixel.SetPixel(0, 0, Color.FromArgb(255, colour));
            return pixel;
        }

        // ---- right: the car as it will be ----

        private void Changed()
        {
            this.apply.Enabled = false;
            this.Result = null;
            this.Relabel();
            this.wait.Stop();
            this.wait.Start();
        }

        // Everything made, nothing written: the result is what Apply puts in the archive.
        internal void Make()
        {
            this.wait.Stop();
            this.apply.Enabled = false;
            this.Result = null;
            this.Cursor = Cursors.WaitCursor;
            try
            {
                List<string> named = new List<string>();
                this.rows.ForEach(delegate(KeyValuePair<int, string> r) { named.AddRange(Array.ConvertAll(r.Value.Split(','), delegate(string n) { return n.Trim(); })); });
                Dictionary<int, Dictionary<string, string>> choices = new Dictionary<int, Dictionary<string, string>>();
                Dictionary<string, string> made = new Dictionary<string, string>();        // slot + pick -> the new part's name
                List<KeyValuePair<Pick, List<CabinParts.Wanted>>> builds = new List<KeyValuePair<Pick, List<CabinParts.Wanted>>>();
                this.NewParts = new List<string>();
                for (int r = 0; r < 3; r++)
                {
                    for (int l = 1; l <= 3; l++)
                    {
                        if (!this.cells[r, l].Enabled || !this.IsChanged(r, l))
                        {
                            continue;
                        }
                        Pick pick = this.picks[r, l];
                        string slot = this.slots[r], name = pick.Part;
                        if (pick.From != null && !made.TryGetValue(slot + "|" + pick.Key, out name))
                        {
                            name = CabinParts.FreeName(slot, this.car.Models.Values, named);
                            named.Add(name);
                            made[slot + "|" + pick.Key] = name;
                            this.NewParts.Add(name);
                            // the pieces of one donor in one go: they share its pictures
                            KeyValuePair<Pick, List<CabinParts.Wanted>> build = builds.Find(delegate(KeyValuePair<Pick, List<CabinParts.Wanted>> b) { return b.Key.From == pick.From && b.Key.Place == pick.Place; });
                            if (build.Value == null)
                            {
                                builds.Add(build = new KeyValuePair<Pick, List<CabinParts.Wanted>>(pick, new List<CabinParts.Wanted>()));
                            }
                            build.Value.Add(new CabinParts.Wanted { Slot = slot, Name = name, From = pick.Part });
                        }
                        if (!choices.ContainsKey(l))
                        {
                            choices[l] = new Dictionary<string, string>();
                        }
                        choices[l][slot] = name;
                    }
                }
                List<string> orphans = CabinRows.Orphans(this.rows, choices, this.car.Models.Values);
                List<KeyValuePair<int, string>> after = new List<KeyValuePair<int, string>>();
                foreach (KeyValuePair<int, string> had in this.rows)
                {
                    List<string> names = new List<string>(had.Value.Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries));
                    CabinRows.Change(had.Key, names, choices);
                    string text = string.Join(",", names.ToArray());
                    if (text.Length > HaltechRows.LongestText && text != had.Value)
                    {
                        throw new InvalidDataException("Weight reduction " + had.Key + " would call too many parts (" + text + ").");
                    }
                    after.Add(new KeyValuePair<int, string>(had.Key, text));
                }

                // all the pictures at full size when there is room; else smaller from the first piece on, so the last ones get some too
                Step last = null;
                    foreach (double most in new double[] { 1, 0.6, 0.36, 0.22 })
                {
                    Step tried = this.Run(orphans, builds, most);
                    bool full = tried.Made.Warnings.Contains(CabinParts.Full);
                    if (last == null || !full)
                    {
                        last = tried;
                    }
                    if (!full)
                    {
                        break;
                    }
                }
                this.after = after;
                this.DrawCar(last.After);
                if (choices.Count == 0)
                {
                    this.status.Text = "Nothing changed yet.";
                    return;
                }
                this.Choices = choices;
                this.Result = last.Made;
                this.status.Text = this.Say(made, orphans, last.Made);
                this.apply.Enabled = true;
            }
            catch (Exception e)
            {
                this.status.Text = "This cannot be made: " + e.Message;
            }
            finally
            {
                this.Cursor = Cursors.Default;
            }
        }

        // The builds one after the other, each on the car the one before left. Those already made are taken as they are.
        private Step Run(List<string> orphans, List<KeyValuePair<Pick, List<CabinParts.Wanted>>> builds, double scale)
        {
            string key = scale.ToString(CultureInfo.InvariantCulture) + "|" + string.Join(",", orphans.ToArray());
            Step step = this.chain.Find(delegate(Step s) { return s.Key == key; });
            if (step == null)
            {
                step = new Step { Key = key, Made = new CabinParts.Result(), After = new CabinParts.Target { Interior = this.car.Interior, Body = this.car.Body, Settings = this.car.Settings, HasFile = this.car.HasFile, Scale = scale } };
                foreach (KeyValuePair<string, byte[]> model in this.car.Models)
                {
                    byte[] left = Without(model.Value, orphans);
                    step.After.Models[model.Key] = left;
                    if (left != model.Value)
                    {
                        step.Made.Models[model.Key] = left;         // only a piece no level has any more was taken out
                    }
                }
            }
            List<Step> used = new List<Step> { step };
            foreach (KeyValuePair<Pick, List<CabinParts.Wanted>> build in builds)
            {
                key += "|" + build.Key.From.Id + ":" + build.Key.From.Version + ":" + build.Key.Place;
                build.Value.ForEach(delegate(CabinParts.Wanted w) { key += ":" + w.From + ">" + w.Name; });
                Step next = this.chain.Find(delegate(Step s) { return s.Key == key; });
                if (next == null)
                {
                    CabinParts.Source source = (build.Key.From.Mesh != null) ? this.Laid(build.Key.From) : build.Key.From.Source;
                    if (source == null)
                    {
                        throw new InvalidDataException("every material of " + build.Key.From.Label + " is left out.");
                    }
                    CabinParts.Result one = CabinParts.Build(step.After, source, build.Value, build.Key.Place, this.table, Path.Combine(Application.StartupPath, "texconv.exe"));
                    CabinParts.Result all = new CabinParts.Result { Interior = one.Interior ?? step.Made.Interior };
                    CabinParts.Target now = new CabinParts.Target { Interior = one.Interior ?? step.After.Interior, Body = this.car.Body, Scale = scale };
                    foreach (Dictionary<string, byte[]> models in new Dictionary<string, byte[]>[] { step.Made.Models, one.Models })
                    {
                        foreach (KeyValuePair<string, byte[]> model in models)
                        {
                            all.Models[model.Key] = model.Value;
                        }
                    }
                    foreach (KeyValuePair<string, byte[]> model in step.After.Models)
                    {
                        now.Models[model.Key] = one.Models.ContainsKey(model.Key) ? one.Models[model.Key] : model.Value;
                    }
                    foreach (Dictionary<string, byte[]> files in new Dictionary<string, byte[]>[] { step.Made.Files, one.Files })
                    {
                        foreach (KeyValuePair<string, byte[]> file in files)
                        {
                            all.Files[file.Key] = file.Value;
                        }
                    }
                    now.Settings = one.Files.ContainsKey("shadersettings.xml") ? one.Files["shadersettings.xml"] : step.After.Settings;
                    all.Log.AddRange(step.Made.Log);
                    all.Log.AddRange(one.Log);
                    all.Warnings.AddRange(step.Made.Warnings);
                    all.Warnings.AddRange(one.Warnings.FindAll(delegate(string w) { return !all.Warnings.Contains(w); }));
                    now.HasFile = delegate(string name) { return all.Files.ContainsKey(name) || this.car.HasFile(name); };
                    next = new Step { Key = key, After = now, Made = all };
                    this.chain.Add(next);
                }
                used.Add(step = next);
            }
            // the steps of other choices are let go: each holds the models and the texture
            while (this.chain.Count > 12)
            {
                int old = this.chain.FindIndex(delegate(Step s) { return !used.Contains(s); });
                if (old < 0)
                {
                    break;
                }
                this.chain.RemoveAt(old);
            }
            return step;
        }

        private static byte[] Without(byte[] data, List<string> names)
        {
            CarbinModel model = new CarbinModel(data);
            bool any = false;
            foreach (string name in names)
            {
                if (model.Find(name) != null)
                {
                    model.RemoveSection(name);
                    any = true;
                }
            }
            return any ? model.ToBytes() : data;
        }

        private string Say(Dictionary<string, string> made, List<string> orphans, CabinParts.Result result)
        {
            List<string> lines = new List<string>();
            if (made.Count > 0)
            {
                lines.Add("New parts: " + string.Join(", ", this.NewParts.ToArray()) + ".");
            }
            if (orphans.Count > 0)
            {
                lines.Add("No level uses them any more, they will be removed: " + string.Join(", ", orphans.ToArray()) + ".");
            }
            if (lines.Count == 0)
            {
                lines.Add("Ready: only what the weight reductions call changes.");
            }
            int least = 100;
            foreach (string line in result.Log)
            {
                int end = line.IndexOf("% size", StringComparison.Ordinal), start = line.LastIndexOf(" at ", Math.Max(0, end), StringComparison.Ordinal), percent;
                if (end > 0 && start >= 0 && int.TryParse(line.Substring(start + 4, end - start - 4), out percent))
                {
                    least = Math.Min(least, percent);
                }
            }
            if (result.Warnings.Contains(CabinParts.Full))
            {
                lines.Add("WARNING: too many different pieces for the car's interior texture: some get plain colours, no pictures.");
            }
            else if (least < 100)
            {
                lines.Add("Pictures down to " + least + "% of their size, to fit in the car's interior texture" + ((least < 40) ? ": they will look blurred. Fewer different pieces make them sharper." : "."));
            }
            result.Warnings.FindAll(delegate(string w) { return w != CabinParts.Full; }).ForEach(delegate(string w) { lines.Add("Note: " + w + "."); });
            return string.Join("\n", lines.ToArray());
        }

        private void DrawCar(CabinParts.Target made)
        {
            Bitmap old = this.carPicture;
            byte[] model = made.Models["_cockpit"];
            this.carPicture = (made.Interior == null) ? null : new XdsTexture((byte[]) made.Interior.Clone()).GetLevelBitmap(0);
            this.carView.LoadModel(this.media + "_cockpit.carbin", model, delegate(string technique) { return ArchiveEditorForm.ShaderValues(null, technique); },
                delegate(string material, bool lod0) { return InteriorAtlas.Reads(this.table, "_cockpit", material) ? this.carPicture : null; });
            this.carParts = Names(new CarbinModel(model));
            this.ShowCar();
            if (!this.framed)
            {
                this.framed = true;
                this.FrameCar();
            }
            if (old != null)
            {
                old.Dispose();
            }
        }

        // The three places together; with the cabin around them, the one of the chosen cell from inside.
        private void FrameCar()
        {
            if (this.cabin.Checked)
            {
                this.Frame(this.carView, this.slots[this.row], true);
            }
            else
            {
                this.carView.FrameParts(new List<string>(CabinParts.Slots), 55, -18, 0.75f);
            }
        }

        // What the game shows at the level of the tab, with the rest of the cabin when asked.
        private void ShowCar()
        {
            int at = Array.FindIndex(this.levelTabs, delegate(RadioButton tab) { return tab != null && tab.Checked; });
            string calls = this.after.Find(delegate(KeyValuePair<int, string> r) { return r.Key == at; }).Value ?? "";
            HashSet<string> called = new HashSet<string>(Array.ConvertAll(calls.Split(','), delegate(string n) { return n.Trim(); }), StringComparer.OrdinalIgnoreCase);
            this.carView.ShowOnly(this.carParts.FindAll(delegate(string name)
            {
                if (called.Contains("-" + name))
                {
                    return false;
                }
                if (CabinParts.SlotOf(name) != null || name.Equals(HaltechScreen.Part, StringComparison.OrdinalIgnoreCase))
                {
                    return called.Contains(name);           // parts the rows call: seen only then
                }
                return (this.cabin.Checked && !Covers(name)) || Array.IndexOf(CabinParts.Slots, name) >= 0;
            }), null);
        }
    }
}
