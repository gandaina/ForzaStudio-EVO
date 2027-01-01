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

    // The selected car's choices of the FH windows, at the FM4 window's places: template, arcade, digital gauge, make (+), engine sound,
    // tires, brakes, disc, calipers' colour, price, colours. CarPortToFh.Choices carries them (CarPortToFh.Choices.cs, .Extras.cs).
    internal sealed partial class CarPortFhForm
    {
        private sealed class TargetCar
        {
            public string MediaName;
            public string Name;
            public long Make;
            public long Year;
            public long Colours;
        }

        private TextBox price;
        private CheckBox arcade;
        private CheckBox digitalGauge;
        private ComboBox makes;
        private ComboBox sounds;
        private ComboBox tires;
        private ComboBox colours;
        private ComboBox night;
        private Button newMakeButton;
        private ComboBox frontCaliper;
        private ComboBox rearCaliper;
        private TextBox frontAngle;
        private TextBox rearAngle;
        private ComboBox rotor;
        private CaliperColourPicker caliperColour;
        private List<TargetCar> colourCars = new List<TargetCar>();
        private readonly List<CarMakeSpec> pendingMakes = new List<CarMakeSpec>();      // the "+" makes of the DLC pack: written into the trial before the cars

        // The controls under the template car, at the FM4 window's places.
        private void BuildChoices(Panel options)
        {
            this.arcade = new CheckBox();
            this.arcade.Text = "Also in arcade mode";
            new ToolTip().SetToolTip(this.arcade, "Sets Data_Car.IsArcade, so the car shows in " + this.tag + "'s arcade car list too");
            this.arcade.Checked = true;
            this.arcade.Location = new Point(484, 30);
            this.arcade.AutoSize = true;
            options.Controls.Add(this.arcade);

            Label makeLabel = new Label();
            makeLabel.Text = "Make:";
            makeLabel.Location = new Point(8, 63);
            makeLabel.AutoSize = true;
            this.makes = new ComboBox();
            this.makes.DropDownStyle = ComboBoxStyle.DropDownList;
            this.makes.Location = new Point(52, 60);
            this.makes.Width = 150;
            this.makes.DropDownWidth = 260;
            this.makes.MaxDropDownItems = 24;
            new ToolTip().SetToolTip(this.makes, "The " + this.tag + " make the car goes under; the source's own make by default (added to " + this.tag + " when " + this.tag + " lacks it)");
            this.newMakeButton = new Button();
            this.newMakeButton.Text = "+";
            this.newMakeButton.Location = new Point(206, 59);
            this.newMakeButton.Size = new Size(30, 24);
            new ToolTip().SetToolTip(this.newMakeButton, "New make: create a car make " + this.tag + " lacks, in the game's database or in the DLC pack");
            this.newMakeButton.Click += delegate { this.NewMake(); };
            Label soundLabel = new Label();
            soundLabel.Text = "Engine sound:";
            soundLabel.Location = new Point(244, 63);
            soundLabel.AutoSize = true;
            this.sounds = new ComboBox();
            this.sounds.DropDownStyle = ComboBoxStyle.DropDownList;
            this.sounds.Location = new Point(332, 60);
            this.sounds.Width = 260;
            this.sounds.MaxDropDownItems = 24;
            new ToolTip().SetToolTip(this.sounds, "The " + this.tag + " car whose engine sound files (_ET and _CMT) the car takes; by default its own sound, converted for " + this.tag);
            options.Controls.Add(makeLabel);
            options.Controls.Add(this.makes);
            options.Controls.Add(this.newMakeButton);
            options.Controls.Add(soundLabel);
            options.Controls.Add(this.sounds);

            this.digitalGauge = new CheckBox();
            this.digitalGauge.Text = "Digital gauge (Bertone)";
            new ToolTip().SetToolTip(this.digitalGauge, "A car without a digital dash: the program's digital gauge (Service\\DigitalGauge, the Bertone Mantide's screen and dash)\nis put in the cockpit behind the steering wheel. Off for a car that has a dash of its own: that one is kept.");
            this.digitalGauge.Location = new Point(640, 30);
            this.digitalGauge.AutoSize = true;
            this.digitalGauge.Enabled = false;
            options.Controls.Add(this.digitalGauge);
            Label tiresLabel = new Label();
            tiresLabel.Text = "Tires:";
            tiresLabel.Location = new Point(604, 63);
            tiresLabel.AutoSize = true;
            this.tires = new ComboBox();
            this.tires.DropDownStyle = ComboBoxStyle.DropDownList;
            this.tires.Location = new Point(646, 60);
            this.tires.Width = 120;
            this.tires.Items.AddRange(new object[] { "Normal", "Offroad", "Small", "Offroad Big" });
            this.tires.SelectedIndex = 0;
            new ToolTip().SetToolTip(this.tires, "Normal: the tire models the source car has, else " + this.tag + "'s generic tires.\nOffroad: the program's own offroad tire models (Service\\OffroadTires, same size as the normal tires) put under this car's name.\nSmall: the program's own small tire models (Service\\SmallTires, FM4's C1 tires).\nOffroad Big: FM4's H1 tires (Service\\OffroadBigTires, bigger than the normal tires)");
            options.Controls.Add(tiresLabel);
            options.Controls.Add(this.tires);
            Label coloursLabel = new Label();
            coloursLabel.Text = "Colours:";
            coloursLabel.Location = new Point((this.mode == PortMode.Dlc) ? 8 : 544, 155);
            coloursLabel.AutoSize = true;
            this.colours = new ComboBox();
            this.colours.DropDownStyle = ComboBoxStyle.DropDownList;
            this.colours.Location = new Point((this.mode == PortMode.Dlc) ? 66 : 646, 152);
            this.colours.Width = 290;
            this.colours.MaxDropDownItems = 24;
            new ToolTip().SetToolTip(this.colours, "The paint colours the car is offered in (Combo_Colors): the source's own, or the whole list of an " + this.tag + " car\n(same make first, nearest year first). The textures stay the car's own.");
            options.Controls.Add(coloursLabel);
            options.Controls.Add(this.colours);
            Label nightLabel = new Label();
            bool pack = this.mode == PortMode.Dlc;      // beside Colours there, where the pane is narrow
            nightLabel.Text = pack ? "Night:" : "Night colour:";
            nightLabel.Location = pack ? new Point(364, 155) : new Point(748, 127);
            nightLabel.AutoSize = true;
            this.night = new ComboBox();
            this.night.DropDownStyle = ComboBoxStyle.DropDownList;
            this.night.Location = pack ? new Point(408, 152) : new Point(830, 124);
            this.night.Width = pack ? 128 : 166;
            this.night.DropDownWidth = 330;
            this.night.MaxDropDownItems = 24;
            new ToolTip().SetToolTip(this.night, "The light of the gauges at night (interior_emissive_LOD0.xds): in the interior's own colours, in a colour of your\nchoice, or in the one of an " + this.tag + " car (same make first, nearest year first).");
            this.night.SelectionChangeCommitted += delegate { this.PickNight(); };
            options.Controls.Add(nightLabel);
            options.Controls.Add(this.night);

            Label brakeLabel = new Label();
            brakeLabel.Text = "FRONT brakes (if the car has none):";
            brakeLabel.Location = new Point(8, 99);
            brakeLabel.AutoSize = true;
            this.frontCaliper = CarPortForm.BrakeCombo(options, 236, 96, new string[] { "from the car", "2 pistons", "4 pistons", "6 pistons" });
            Label frontAngleLabel = new Label();
            frontAngleLabel.Text = "caliper angle, degrees:";
            frontAngleLabel.Location = new Point(344, 99);
            frontAngleLabel.AutoSize = true;
            this.frontAngle = CarPortForm.BrakeAngle(options, 480, 96, "");
            Label rearLabel = new Label();
            rearLabel.Text = "REAR brakes (if the car has none):";
            rearLabel.Location = new Point(8, 127);
            rearLabel.AutoSize = true;
            this.rearCaliper = CarPortForm.BrakeCombo(options, 236, 124, new string[] { "from the car", "2 pistons", "4 pistons", "6 pistons" });
            Label rearAngleLabel = new Label();
            rearAngleLabel.Text = "caliper angle, degrees:";
            rearAngleLabel.Location = new Point(344, 127);
            rearAngleLabel.AutoSize = true;
            this.rearAngle = CarPortForm.BrakeAngle(options, 480, 124, "");
            Label priceLabel = new Label();
            priceLabel.Text = "Price, credits:";
            priceLabel.Location = new Point(544, 127);
            priceLabel.AutoSize = true;
            this.price = CarPortForm.PriceBox(options, 646, 124);
            Label rotorLabel = new Label();
            rotorLabel.Text = "disc:";
            rotorLabel.Location = new Point(544, 99);
            rotorLabel.AutoSize = true;
            this.rotor = CarPortForm.RotorCombo(options, 646, 96);
            Label caliperLabel = new Label();
            caliperLabel.Text = "calipers:";
            caliperLabel.Location = new Point(748, 99);
            caliperLabel.AutoSize = true;
            // DLC: in the last row, free of buttons there, as the FM4 window
            caliperLabel.Location = (this.mode == PortMode.Dlc) ? new Point(544, 155) : caliperLabel.Location;
            this.caliperColour = (this.mode == PortMode.Dlc) ? new CaliperColourPicker(options, 600, 152) : new CaliperColourPicker(options, 812, 96);
            options.Controls.Add(rotorLabel);
            options.Controls.Add(caliperLabel);
            options.Controls.Add(priceLabel);
            options.Controls.Add(brakeLabel);
            options.Controls.Add(frontAngleLabel);
            options.Controls.Add(rearLabel);
            options.Controls.Add(rearAngleLabel);
        }

        private void FillChoices(List<CarPort.Choice> makeList, List<string[]> soundCars)
        {
            this.makes.Items.Clear();
            this.makes.Items.AddRange(makeList.ToArray());
            this.AddPendingMakeChoices();
            this.makes.SelectedIndex = 0;
            this.sounds.Items.Clear();
            this.sounds.Items.Add(new CarPort.Choice { Value = null, Label = "its own" });
            foreach (string[] car in soundCars)
            {
                this.sounds.Items.Add(new CarPort.Choice { Value = car[0], Label = car[1] + "  (" + car[0] + ")" });
            }
            this.sounds.SelectedIndex = 0;
            this.FillColours(null);
        }

        // The source's colours, then the FH cars': the same make first, the nearest year first.
        private void FillColours(SourceCar car)
        {
            this.colours.Items.Clear();
            this.colours.Items.Add(new CarPort.Choice { Value = null, Label = "the source's" });
            if (car != null)
            {
                string code = car.MediaName.Split('_')[0] + "_";
                foreach (TargetCar own in this.colourCars.OrderBy(c => c.MediaName.StartsWith(code, StringComparison.OrdinalIgnoreCase) ? Math.Abs(c.Year - car.Year) : 100000).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase))
                {
                    this.colours.Items.Add(new CarPort.Choice { Value = own.MediaName, Label = string.Format(CultureInfo.InvariantCulture, "{0}  ({1}, {2} colour{3})", own.Name, own.MediaName, own.Colours, own.Colours == 1 ? "" : "s") });
                }
            }
            this.colours.SelectedIndex = 0;
            this.night.Items.Clear();
            this.night.Items.Add(new CarPort.Choice { Value = null, Label = "as the interior" });
            this.night.Items.Add(new CarPort.Choice { Value = null, Label = PickColour });
            foreach (CarPort.Choice own in this.colours.Items.Cast<CarPort.Choice>().Skip(1))
            {
                this.night.Items.Add(new CarPort.Choice { Value = own.Value, Label = own.Label.Substring(0, own.Label.LastIndexOf(", ", StringComparison.Ordinal)) + ")" });
            }
            this.night.SelectedIndex = 0;
        }

        private const string PickColour = "choose a colour...";

        // The second entry of the list: Windows' colour dialog; the entry then is that colour.
        private void PickNight()
        {
            if (this.night.SelectedIndex != 1)
            {
                return;
            }
            string before = ((CarPort.Choice) this.night.Items[1]).Value as string;
            using (ColorDialog dialog = new ColorDialog())
            {
                dialog.FullOpen = true;
                dialog.Color = (before == null) ? Color.White : ColorTranslator.FromHtml(before);
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    this.SetNight(dialog.Color);
                }
                else if (before == null)
                {
                    this.night.SelectedIndex = 0;
                }
            }
        }

        private void SetNight(Color colour)
        {
            string text = string.Format(CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}", colour.R, colour.G, colour.B);
            this.night.Items[1] = new CarPort.Choice { Value = text, Label = text + "  (click to change)" };
            this.night.SelectedIndex = 1;
        }

        // A new car in the list: make, sound, price, colours and the calipers' colour back to its own, as the FM4 window.
        private void CarSelected()
        {
            SourceCar car = this.SelectedCar();
            foreach (ComboBox box in new ComboBox[] { this.makes, this.sounds })
            {
                if (box.Items.Count > 0)
                {
                    box.SelectedIndex = 0;
                }
            }
            this.price.Text = "";
            this.FillColours(car);
            this.ShowSourceCaliper();
            this.ShowSourcePi();
            this.ShowUpgrades();
            List<string[]> known;
            this.FillReview((car != null && this.reviewOf.TryGetValue(car.MediaName, out known)) ? known : new List<string[]>());
            this.hasDash = car != null && PortWindowParts.HasDash(car.Root ?? this.sourceBox.Text.Trim(), car.MediaName);
            this.UpdateButtons();
        }

        private bool hasDash;       // the selected car has a digital dash of its own

        // Generic brakes: only for a car with none of its own (FM2 and traffic cars).
        private bool NeedsBrakes(SourceCar car)
        {
            return car != null && (this.sourceGame == ForzaGame.Motorsport2 || car.Traffic);
        }

        private void EnableChoices(SourceCar car)
        {
            bool brakes = !this.busy && this.NeedsBrakes(car);
            foreach (Control control in new Control[] { this.frontCaliper, this.rearCaliper, this.frontAngle, this.rearAngle, this.rotor })
            {
                control.Enabled = brakes;
            }
            this.caliperColour.Enabled = brakes;
            this.digitalGauge.Enabled = !this.busy && car != null && !this.hasDash;
        }

        private static long? MakeOf(ComboBox makes)
        {
            CarPort.Choice make = makes.SelectedItem as CarPort.Choice;
            return (make != null && make.Value != null) ? (long?) Convert.ToInt64(make.Value, CultureInfo.InvariantCulture) : null;
        }

        private static string ValueOf(ComboBox box)
        {
            CarPort.Choice choice = box.SelectedItem as CarPort.Choice;
            return (choice == null) ? null : choice.Value as string;
        }

        private static double? Angle(TextBox box)
        {
            double angle;
            return (box.Enabled && double.TryParse(box.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out angle)) ? (double?) angle : null;
        }

        // What the window says for this car now (the selected one).
        private CarPortToFh.Choices ChoicesFor(SourceCar car)
        {
            CarPortToFh.Choices choices = new CarPortToFh.Choices();
            choices.Arcade = this.arcade.Checked;
            choices.MakeId = MakeOf(this.makes);
            choices.SoundFrom = ValueOf(this.sounds);
            choices.ColoursFrom = ValueOf(this.colours);
            choices.NightColour = ValueOf(this.night);
            choices.Price = CarPortForm.PriceChoice(this.price);
            choices.Tires = new string[] { "normal", "offroad", "small", "offroadbig" }[Math.Max(0, this.tires.SelectedIndex)];
            choices.DigitalGauge = this.digitalGauge.Enabled && this.digitalGauge.Checked;
            if (this.NeedsBrakes(car))
            {
                CarPort.BrakeChoice brakes = new CarPort.BrakeChoice();
                brakes.FrontPistons = Math.Max(0, this.frontCaliper.SelectedIndex) * 2;
                brakes.RearPistons = Math.Max(0, this.rearCaliper.SelectedIndex) * 2;
                brakes.FrontAngle = Angle(this.frontAngle);
                brakes.RearAngle = Angle(this.rearAngle);
                brakes.Rotor = CarPortForm.RotorChoice(this.rotor);
                brakes.Caliper = this.caliperColour.Choice;
                choices.Brakes = brakes;
            }
            this.Complete(choices, car);
            return choices;
        }

        // The Upgrades tab's choices, and the name beside FH's own car (FM sources; the FH1 <-> FH2 copy keeps the car's name).
        private void Complete(CarPortToFh.Choices choices, SourceCar car)
        {
            Dictionary<string, object> chosen;
            choices.Fixes = this.fixes.TryGetValue(car.MediaName, out chosen) ? new Dictionary<string, object>(chosen) : null;
            bool own = car.InTarget && !(car.PortId > 0 && string.Equals(car.PortMedia, car.MediaName, StringComparison.OrdinalIgnoreCase));
            choices.RenameTo = (own && this.sourceGame != Other(this.game)) ? Renamed(car.MediaName, this.sourceGame) : null;
        }

        #region New make

        private void NewMake()
        {
            string target = this.targetBox.Text.Trim();
            if (this.busy || !File.Exists(CarMake.DatabasePath(target)) || GameInfo.Detect(target) != this.game)
            {
                return;
            }
            List<long> taken = new List<long>();
            foreach (CarMakeSpec pending in this.pendingMakes)
            {
                taken.Add(pending.Id);
            }
            NewMakeForm form;
            try
            {
                form = new NewMakeForm(target, this.XeniaContent(), taken, this.mode == PortMode.Import, this.mode == PortMode.Dlc);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, this.Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            using (form)
            {
                if (form.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }
                CarMakeSpec spec = form.Spec;
                if (!form.InGame)
                {
                    this.pendingMakes.Add(spec);
                    this.DropTrial();
                    this.AddPendingMakeChoice(spec, true);
                    this.UpdateButtons();
                    this.report.Text = string.Format(CultureInfo.InvariantCulture, "Make {0} \"{1}\" ({2}) added to the pack: it is written into the next trial, and with it into the pack. The game folder is untouched.\r\n", spec.Id, spec.Name, spec.Code);
                    this.status.Text = "New make added to the pack: choose it for a car, then Trial Pack.";
                    return;
                }
                if (target.TrimEnd('\\').EndsWith("_Extracted", StringComparison.OrdinalIgnoreCase))
                {
                    MessageBox.Show(this, Path.GetFileName(target.TrimEnd('\\')) + " is the clean game and is never written: use a test copy (" + this.tag + "_Extracted_DEV).", this.Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                if (!XeniaGuard.Confirm(this, this.Text, this.tag + "'s game files (the make is written into them)"))
                {
                    return;
                }
                this.report.Text = string.Format(CultureInfo.InvariantCulture, "Creating make {0} \"{1}\" in {2}...\r\n", spec.Id, spec.Name, target);
                this.Background(delegate
                {
                    StringBuilder text = new StringBuilder();
                    Exception error = null;
                    try
                    {
                        CarMake.Create(spec, target, null, Path.Combine(Application.StartupPath, "texconv.exe"), text);
                    }
                    catch (Exception ex)
                    {
                        error = ex;
                    }
                    List<CarPort.Choice> list = CarPortForm.Makes(target);
                    return delegate
                    {
                        this.report.Text += text.ToString().Replace("\r\n", "\n").Replace("\n", "\r\n");
                        if (error != null)
                        {
                            this.report.Text += "\r\nFAILED: " + error.Message + "\r\n";
                            this.status.Text = "The make was not created (see the report).";
                            return;
                        }
                        this.RefreshMakeChoices(list, spec.Id);
                        this.status.Text = string.Format("Make \"{0}\" is in the " + this.tag + " folder. Put a car under it with the Make choice.", spec.Name);
                    };
                });
            }
        }

        private void AddPendingMakeChoice(CarMakeSpec spec, bool select)
        {
            CarPort.Choice choice = new CarPort.Choice { Value = spec.Id, Label = spec.Name + "  (" + spec.Code + ")  - new, for the pack", Recommended = true };
            this.makes.Items.Add(choice);
            if (select)
            {
                this.makes.SelectedItem = choice;
            }
        }

        private void AddPendingMakeChoices()
        {
            foreach (CarMakeSpec spec in this.pendingMakes)
            {
                this.AddPendingMakeChoice(spec, false);
            }
        }

        private void RefreshMakeChoices(List<CarPort.Choice> list, long selectId)
        {
            this.makes.Items.Clear();
            this.makes.Items.AddRange(list.ToArray());
            this.AddPendingMakeChoices();
            this.makes.SelectedIndex = 0;
            foreach (object item in this.makes.Items)
            {
                CarPort.Choice choice = item as CarPort.Choice;
                if (choice != null && choice.Value is long && (long) choice.Value == selectId)
                {
                    this.makes.SelectedItem = item;
                }
            }
        }

        #endregion

        // A new car: the calipers' colour back to its own CaliperRGBFront (CaliperColourPicker), as the price is cleared.
        private void ShowSourceCaliper()
        {
            SourceCar car = (this.cars.SelectedItems.Count == 1) ? (SourceCar) this.cars.SelectedItems[0].Tag : null;
            this.caliperColour.SetSource((car != null) ? car.CaliperRgb : null);
        }

        private void ShowSourcePi()
        {
            SourceCar car = (this.cars.SelectedItems.Count == 1) ? (SourceCar) this.cars.SelectedItems[0].Tag : null;
            if (car == null || car.Pi < 0)
            {
                return;
            }
            string tag = GameInfo.Tag(this.sourceGame);
            this.status.Text = string.Format(CultureInfo.InvariantCulture, "{0} ({1}, id {2}): {3}PI {1} {4:0.000} (" + this.tag + "'s PI and class are computed by the port: its log).{5}",
                car.Name, tag, car.Id, (car.Class.Length > 0) ? car.Class + ", " : "", car.Pi, (car.PortId > 0) ? "  In " + this.tag + ": " + car.TargetText + "." : "");
        }
    }
}
