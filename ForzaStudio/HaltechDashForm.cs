namespace ForzaStudio
{
    using System;
    using System.Drawing;
    using System.Windows.Forms;

    // Add Haltech Display... (PART tab): the page with its rev scale, and what becomes of the car's own digital dash.
    internal sealed class HaltechDashForm : Form
    {
        private readonly ForzaZip donor;
        private readonly string car;
        private readonly HaltechOwn own;
        private readonly Label left = new Label();
        private Label careful;
        private readonly PictureBox picture = new PictureBox();
        private readonly NumericUpDown max = new NumericUpDown(), red = new NumericUpDown();
        private readonly RadioButton keep = new RadioButton(), both = new RadioButton(), off = new RadioButton(), show = new RadioButton();
        private readonly ComboBox skins = new ComboBox(), colours = new ComboBox();
        private readonly Panel colour = new Panel();
        private Color custom = Color.FromArgb(14, 168, 192);
        private readonly Label problem = new Label();
        private readonly Button add = new Button();
        private readonly Timer wait = new Timer();

        public HaltechDash Dash { get; private set; }       // null when the car keeps its own

        // The car's own dash, when the page holds it too; else null.
        public HaltechOwn Own
        {
            get { return this.both.Checked ? this.own : null; }
        }

        public bool SwitchOwnOff
        {
            get { return this.off.Checked; }
        }

        // own: the car's own dash, to go on the page too; null: noOwn says why not (null as well: it has none to show).
        // scale: the end of the rev scale of the Haltech page the car has already, 0 = none. ownOff: its own screens are off. hasDash: the car has a page of its own; ownScreens: its cockpit has screens that show it; hasPart: the display is there already.
        public HaltechDashForm(ForzaZip donor, string car, double redline, bool hasDash, bool ownScreens, bool hasPart, int scale, bool ownOff, HaltechOwn own, string noOwn)
        {
            this.donor = donor;
            this.car = car;
            this.own = own;
            int top, zone;
            HaltechDash.Suggest(redline, out top, out zone);
            if (scale > 0)
            {
                top = scale;
                zone = Math.Min(zone, scale - 500);
            }
            this.AutoScaleMode = AutoScaleMode.None;
            this.Text = (hasPart ? "Haltech / MoTeC Display: " : "Add Haltech / MoTeC Display: ") + car;
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = this.MinimizeBox = this.ShowInTaskbar = false;
            this.StartPosition = FormStartPosition.CenterParent;
            this.picture.SetBounds(12, 12, 640, 360);
            this.picture.SizeMode = PictureBoxSizeMode.Zoom;
            this.picture.BackColor = Color.Black;
            this.Controls.Add(this.picture);

            this.Caption("Rev scale up to:", 12, 384, 104);
            Number(this.max, HaltechDash.MinScale, HaltechDash.MaxScale, 1000, top, 118);
            this.Caption("Red zone from:", 224, 384, 100);
            Number(this.red, 1000, HaltechDash.MaxScale - 100, 100, zone, 326);
            this.Caption("Skin:", 442, 384, 36);
            this.skins.DropDownStyle = ComboBoxStyle.DropDownList;
            this.skins.SetBounds(480, 384, 172, 24);
            this.skins.Items.AddRange(HaltechSkin.All);
            this.skins.SelectedIndex = 0;
            this.skins.MaxDropDownItems = HaltechSkin.All.Length;
            this.Controls.AddRange(new Control[] { this.max, this.red, this.skins });

            // the background of the half moon LCD
            this.Caption("Race LCD background:", 334, 414, 142);
            this.colours.DropDownStyle = ComboBoxStyle.DropDownList;
            this.colours.SetBounds(480, 414, 144, 24);
            foreach (System.Collections.Generic.KeyValuePair<string, Color[]> each in HaltechSkin.MoonColours)
            {
                this.colours.Items.Add(each.Key);
            }
            this.colours.Items.Add("Another colour...");
            this.colours.SelectedIndex = 0;
            this.colours.MaxDropDownItems = this.colours.Items.Count;
            this.colours.DropDownWidth = 180;
            this.colour.SetBounds(628, 414, 24, 24);
            this.colour.BorderStyle = BorderStyle.FixedSingle;
            this.Controls.AddRange(new Control[] { this.colours, this.colour });

            int y = 448;
            if (own != null)
            {
                try
                {
                    new HaltechDash(donor, car, top, zone, (HaltechSkin) this.skins.SelectedItem, own);
                }
                catch (Exception e)
                {
                    noOwn = e.Message;
                    this.own = own = null;
                }
            }
            if (hasDash || ownScreens)
            {
                this.Caption((scale > 0) ? "This car has a Haltech or MoTeC page already:" : "This car has a digital dash of its own. The game has one per car, for every body of it:", 12, y, 640);
                y += 24;
                y = this.Choice(this.keep, (scale > 0) ? "Leave its page as it is" : "Keep it: the new display shows the car's page, not this one", hasDash, y);
                y = this.Choice(this.both, (own == null) ? "Keep the car's own dash and add this display: not for this car (" + noOwn + ")"
                    : "Keep the car's own dash and add this display: both work, this one at " + Math.Round(own.Scale * 100) + "% of its sharpness" + ((own.Size < 0.995f) ? ", the car's at " + Math.Round(own.Size * 100) + "%" : ""), own != null || noOwn != null, y);
                this.both.Enabled = own != null;
                y = this.Choice(this.off, "Use this page and switch the car's own screens off", ownScreens, y);
                if (ownScreens)
                {
                    // the display is a part of weight reduction 2 and 3, the screens are the car's for every body (user 2026-12-31)
                    this.careful = this.Caption("Careful: they are black on the stock car too, where this display is not there (it comes with weight reduction 2 and 3).", 38, y - 4, 614);
                    y += 20;
                }
                y = this.Choice(this.show, "Use this page on the car's own screens too (each shows its piece of it)", true, y);
                ((own != null) ? this.both : (scale > 0) ? (ownOff ? this.off : this.show) : hasDash ? this.keep : this.off).Checked = true;
            }
            else
            {
                this.show.Checked = true;
            }
            string text = hasPart ? "The display is already in the cockpit and stays where you put it: the page changes, and its body when the page has another one."
                : "The display starts in front of the dash, by the steering wheel. Then move, turn and scale it in the PART tab like any other part.";
            Label note = this.Caption(text + " It comes with weight reduction 2 and 3. The SHIFT strip follows the car's own limit. Oil, water and battery are made up from the rpm: the game does not give them.", 12, y + 4, 640);
            note.Height = 52;       // three lines
            y += 60;
            this.left.SetBounds(12, y, 640, 32);
            this.left.Visible = own != null;        // empty it covered Add and Cancel
            this.Controls.Add(this.left);
            y += (own != null) ? 36 : 0;
            this.problem.SetBounds(12, y + 6, 420, 34);
            this.problem.ForeColor = ForzaTheme.Red;
            this.add.Text = hasPart ? "Apply" : "Add";
            this.add.DialogResult = DialogResult.OK;
            this.add.SetBounds(432, y + 6, 106, 30);
            Button cancel = new Button();
            cancel.Text = "Cancel";
            cancel.DialogResult = DialogResult.Cancel;
            cancel.SetBounds(546, y + 6, 106, 30);
            this.Controls.AddRange(new Control[] { this.problem, this.add, cancel });
            this.ClientSize = new Size(664, y + 48);
            this.AcceptButton = this.add;
            this.CancelButton = cancel;

            this.wait.Interval = 350;
            this.wait.Tick += delegate { this.Draw(); };
            EventHandler changed = delegate { this.wait.Stop(); this.wait.Start(); };
            this.max.ValueChanged += changed;
            this.red.ValueChanged += changed;
            this.skins.SelectedIndexChanged += changed;
            this.skins.SelectedIndexChanged += delegate { this.Enable(); };
            this.colours.SelectedIndexChanged += changed;
            this.colours.SelectionChangeCommitted += delegate { this.PickColour(); };
            this.both.CheckedChanged += changed;
            this.keep.CheckedChanged += delegate { this.Enable(); };
            this.Enable();
            ForzaTheme.Apply(this);
            this.problem.ForeColor = ForzaTheme.Red;
            if (this.careful != null)
            {
                this.careful.ForeColor = ForzaTheme.Red;
            }
            this.Draw();
        }

        private void Enable()
        {
            this.max.Enabled = this.red.Enabled = this.skins.Enabled = !this.keep.Checked;
            this.colours.Enabled = !this.keep.Checked && ((HaltechSkin) this.skins.SelectedItem).Page == HaltechSkin.Look.Moon;
        }

        private bool IsCustom
        {
            get { return this.colours.SelectedIndex == HaltechSkin.MoonColours.Length; }
        }

        private void PickColour()
        {
            if (!this.IsCustom)
            {
                return;
            }
            using (ColorDialog dialog = new ColorDialog())
            {
                dialog.FullOpen = true;
                dialog.Color = this.custom;
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    this.custom = dialog.Color;
                }
            }
            this.wait.Stop();
            this.wait.Start();
        }

        // The skin on screen, the half moon with its background.
        private HaltechSkin Skin()
        {
            HaltechSkin skin = (HaltechSkin) this.skins.SelectedItem;
            Color[] pair = this.IsCustom ? null : HaltechSkin.MoonColours[this.colours.SelectedIndex].Value;
            this.colour.BackColor = (pair == null) ? this.custom : pair[0];
            return (skin.Page != HaltechSkin.Look.Moon) ? skin : (pair == null) ? HaltechSkin.Moon(this.custom, null) : HaltechSkin.Moon(pair[0], pair[1]);
        }

        private Label Caption(string text, int x, int y, int width)
        {
            Label label = new Label();
            label.Text = text;
            label.SetBounds(x, y + 4, width, 18);
            this.Controls.Add(label);
            return label;
        }

        private static void Number(NumericUpDown box, int from, int to, int step, int value, int x)
        {
            box.Minimum = from;
            box.Maximum = to;
            box.Increment = step;
            box.Value = value;
            box.SetBounds(x, 384, 84, 24);
        }

        private int Choice(RadioButton button, string text, bool offered, int y)
        {
            if (!offered)
            {
                return y;
            }
            button.Text = text;
            button.SetBounds(20, y, 632, 22);
            this.Controls.Add(button);
            return y + 24;
        }

        // The page for the numbers on screen, or why there is none.
        private void Draw()
        {
            this.wait.Stop();
            this.Dash = null;
            this.problem.Text = this.left.Text = "";
            Cursor.Current = Cursors.WaitCursor;
            try
            {
                HaltechDash dash = new HaltechDash(this.donor, this.car, (int) Math.Round(this.max.Value / 1000) * 1000, (int) this.red.Value, this.Skin(), this.Own);
                Image old = this.picture.Image;
                this.picture.Image = dash.Preview();
                if (old != null)
                {
                    old.Dispose();
                }
                this.Dash = dash;
                if (dash.Left.Count > 0)
                {
                    this.left.Text = "Only on the car's own dash, the game gives them to one of the two: " + string.Join(", ", dash.Left.ToArray()) + "." + (dash.Left.Contains("rpm bar") ? " Without the rpm bar go oil, water and battery too." : "");
                }
            }
            catch (Exception exception)
            {
                this.problem.Text = exception.Message;
            }
            finally
            {
                Cursor.Current = Cursors.Default;
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (this.DialogResult == DialogResult.OK)
            {
                if (this.keep.Checked)
                {
                    this.Dash = null;
                }
                else
                {
                    if (this.wait.Enabled || this.Dash == null)
                    {
                        this.Draw();        // a number just typed
                    }
                    e.Cancel = this.Dash == null;
                }
            }
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                this.wait.Dispose();
                if (this.picture.Image != null)
                {
                    this.picture.Image.Dispose();
                }
            }
            base.Dispose(disposing);
        }
    }
}
