namespace ForzaStudio
{
    using System;
    using System.Drawing;
    using System.Globalization;
    using System.Windows.Forms;

    // The calipers' colour of the generic brakes in the port windows (FM4 and FM3, user 2026-11-30): CarPort.BrakeChoice.Caliper,
    // painted on the caliper pieces of the brake atlas (CarPort.BrakeAtlas) and written to Data_Car.CaliperRGBFront / Rear.
    // A square in the colour (click: Windows' colour dialog), its value beside it ("808080 (source)" = the source car's
    // CaliperRGBFront, kept when nothing is chosen) and "Source" to go back to it. A PictureBox and a Label, which ForzaTheme
    // leaves in their own colours. The choice is per car: SetSource on every new car.
    internal sealed class CaliperColourPicker
    {
        private readonly PictureBox swatch;
        private readonly Label value;
        private readonly Button reset;
        private int? source;
        private int? chosen;

        public CaliperColourPicker(Control parent, int x, int y)
        {
            this.swatch = new PictureBox();
            this.swatch.Location = new Point(x, y + 1);
            this.swatch.Size = new Size(22, 20);
            this.swatch.BorderStyle = BorderStyle.FixedSingle;
            this.swatch.Cursor = Cursors.Hand;
            this.swatch.Click += delegate { this.Pick(); };
            this.value = new Label();
            this.value.Location = new Point(x + 26, y + 3);
            this.value.AutoSize = true;
            this.value.Cursor = Cursors.Hand;
            this.value.Click += delegate { this.Pick(); };
            this.reset = new Button();
            this.reset.Text = "Source";
            this.reset.Location = new Point(x + 150, y - 1);
            this.reset.Size = new Size(64, 24);
            this.reset.Click += delegate
            {
                this.chosen = null;
                this.Show();
            };
            string tip = "The calipers' colour of the game's generic brakes, for all four wheels (FM2 and traffic cars, which get the generic brakes).\n"
                + "It is painted on the caliper pieces next to the car's _lod0 textures (shading kept) and written to Data_Car CaliperRGBFront / Rear.\n"
                + "Default: the source car's CaliperRGBFront. Click the square to choose another; Source goes back to the car's own.";
            ToolTip tips = new ToolTip();
            tips.SetToolTip(this.swatch, tip);
            tips.SetToolTip(this.value, tip);
            tips.SetToolTip(this.reset, tip);
            parent.Controls.Add(this.swatch);
            parent.Controls.Add(this.value);
            parent.Controls.Add(this.reset);
            this.Show();
        }

        // The colour chosen in the window, or null for the source car's own (BrakeChoice.Caliper).
        public int? Choice
        {
            get { return this.chosen; }
        }

        public bool Enabled
        {
            set
            {
                this.enabled = value;
                this.swatch.Enabled = value;
                this.value.Enabled = value;
                this.Show();
            }
        }

        private bool enabled = true;

        // A new car: its own CaliperRGBFront (null: none known), the window's choice cleared.
        public void SetSource(int? rgb)
        {
            this.source = rgb;
            this.chosen = null;
            this.Show();
        }

        private void Pick()
        {
            using (ColorDialog dialog = new ColorDialog())
            {
                int? current = this.chosen ?? this.source;
                dialog.FullOpen = true;
                if (current.HasValue)
                {
                    dialog.Color = Color.FromArgb((current.Value >> 16) & 0xFF, (current.Value >> 8) & 0xFF, current.Value & 0xFF);
                }
                if (dialog.ShowDialog(this.swatch.FindForm()) == DialogResult.OK)
                {
                    this.chosen = (dialog.Color.R << 16) | (dialog.Color.G << 8) | dialog.Color.B;
                    this.Show();
                }
            }
        }

        private void Show()
        {
            int? shown = this.chosen ?? this.source;
            this.swatch.BackColor = shown.HasValue ? Color.FromArgb((shown.Value >> 16) & 0xFF, (shown.Value >> 8) & 0xFF, shown.Value & 0xFF) : Color.Transparent;
            this.value.Text = this.chosen.HasValue ? this.chosen.Value.ToString("X6", CultureInfo.InvariantCulture)
                : this.source.HasValue ? this.source.Value.ToString("X6", CultureInfo.InvariantCulture) + " (source)" : "none (rotor0's)";
            this.reset.Enabled = this.enabled && this.chosen.HasValue;
        }
    }
}
