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

    // The Upgrades and Review tabs of the FH windows, as the FM3 window's: the source's swaps left out or put back, FH engines added as
    // swaps (CarPortToFh.Choices.Fixes), and the lines of the last run worth a look.
    internal sealed partial class CarPortFhForm
    {
        private ListView swapList;
        private Button addSwap;
        private Button removeSwap;
        private ComboBox driveChoice;
        private Label driveStock;
        private SourceCar swapCar;
        private bool fillingSwaps;

        private sealed class SwapRow
        {
            public long Engine;
            public bool Stock;
            public bool Added;      // an FH engine added in this tab
        }

        private TabPage BuildReviewPage()
        {
            TabPage page = new TabPage("Review");
            Label title = new Label();
            title.Dock = DockStyle.Top;
            title.Height = 24;
            title.Font = ForzaTheme.Bold;
            title.Padding = new Padding(6, 5, 0, 0);
            title.Text = "What the port into " + this.tag + " could not do as it should, or chose by itself (the whole log is in Report).";
            this.reviewList = new ListView();
            this.reviewList.Dock = DockStyle.Fill;
            this.reviewList.View = View.Details;
            this.reviewList.FullRowSelect = true;
            this.reviewList.MultiSelect = false;
            this.reviewList.HideSelection = false;
            this.reviewList.Columns.Add("Car", 190);
            this.reviewList.Columns.Add("Where", 180);
            this.reviewList.Columns.Add("What", 700);
            CarPortFm3Form.StyleList(this.reviewList);
            page.Controls.Add(this.reviewList);
            page.Controls.Add(title);
            this.reviewPage = page;
            return page;
        }

        // The warnings of a port's report, and what stopped it.
        private static List<string[]> ReviewRows(string car, string report, Exception error)
        {
            List<string[]> rows = new List<string[]>();
            if (error != null)
            {
                rows.Add(new string[] { car, "stopped", error.Message });
            }
            foreach (string raw in report.Replace("\r\n", "\n").Split('\n'))
            {
                string line = raw.Trim();
                int at = line.IndexOf("WARNING", StringComparison.Ordinal);
                if (at < 0)
                {
                    continue;
                }
                string where = line.Substring(0, at).Trim().TrimEnd(':'), what = line.Substring(at + "WARNING".Length).Trim(' ', ':');
                int colon = what.IndexOf(':');
                if (where.Length == 0 && colon > 0 && colon < 32)
                {
                    where = what.Substring(0, colon);
                    what = what.Substring(colon + 1).Trim();
                }
                rows.Add(new string[] { car, (where.Length == 0) ? "port" : where, what });
            }
            return rows;
        }

        private void FillReview(List<string[]> rows)
        {
            this.reviewList.BeginUpdate();
            this.reviewList.Items.Clear();
            foreach (string[] row in rows)
            {
                ListViewItem item = new ListViewItem(row);
                item.ForeColor = ForzaTheme.Yellow;
                this.reviewList.Items.Add(item);
            }
            this.reviewList.EndUpdate();
            this.reviewPage.Text = (rows.Count > 0) ? "Review (" + rows.Count + " to see)" : "Review";
        }

        private TabPage BuildUpgradesPage()
        {
            TabPage page = new TabPage("Upgrades");
            this.upgradesTitle = new Label();
            this.upgradesTitle.Dock = DockStyle.Top;
            this.upgradesTitle.Height = 24;
            this.upgradesTitle.Font = ForzaTheme.Bold;
            this.upgradesTitle.Padding = new Padding(6, 5, 0, 0);
            this.upgradesTitle.Text = "Select a car.";
            this.upgradesList = new ListView();
            this.upgradesList.Dock = DockStyle.Fill;
            this.upgradesList.View = View.Details;
            this.upgradesList.FullRowSelect = true;
            this.upgradesList.MultiSelect = false;
            this.upgradesList.HideSelection = false;
            this.upgradesList.Columns.Add("Part", 220);
            this.upgradesList.Columns.Add("Levels", 90);
            this.upgradesList.Columns.Add("In " + this.tag, 600);
            CarPortFm3Form.StyleList(this.upgradesList);
            page.Controls.Add(this.upgradesList);
            page.Controls.Add(this.BuildSwapPanel());
            page.Controls.Add(this.upgradesTitle);
            return page;
        }

        private void ShowUpgrades()
        {
            SourceCar car = this.SelectedCar();
            this.ShowSwaps(car);
            this.upgradesList.Items.Clear();
            this.upgradesTitle.Text = (car == null) ? "Select a car." : car.Name + ": the upgrades " + GameInfo.Name(this.sourceGame) + " has for it, and the engine swaps it gets in " + this.tag;
            if (car == null)
            {
                return;
            }
            string[][] parts =
            {
                new string[] { "List_UpgradeDrivetrain", "Drivetrain", "the stock one (" + this.tag + "'s shop has no conversions)" },
                new string[] { "List_UpgradeBrakes", "Brakes", "" },
                new string[] { "List_UpgradeTireCompound", "Tire compound", "" },
                new string[] { "List_UpgradeSpringDamper", "Springs and dampers", "" },
                new string[] { "List_UpgradeAntiSwayFront", "Anti-roll bar, front", "" },
                new string[] { "List_UpgradeAntiSwayRear", "Anti-roll bar, rear", "" },
                new string[] { "List_UpgradeRimSizeFront", "Rim size, front", "" },
                new string[] { "List_UpgradeRimSizeRear", "Rim size, rear", "" },
                new string[] { "List_UpgradeRearWing", "Rear wing", "" },
                new string[] { "List_UpgradeCarBodyWeight", "Weight reduction", "" }
            };
            try
            {
                using (SqliteDatabase db = SqliteDatabase.FromBytes(File.ReadAllBytes(this.CarDb(car))))
                {
                    foreach (string[] part in parts)
                    {
                        long count = DbIds.HasTable(db, part[0]) ? Number(db.Scalar("SELECT count(*) FROM " + part[0] + " WHERE Ordinal = ?", car.Id)) : 0;
                        if (count > 0)
                        {
                            this.upgradesList.Items.Add(new ListViewItem(new string[] { part[1], count.ToString(CultureInfo.InvariantCulture), (part[2].Length > 0) ? part[2] : (this.sourceGame == Other(this.game)) ? "copied as they are" : "written in " + this.tag + "'s layout (the report lists the changes)" }));
                        }
                    }
                }
            }
            catch (Exception e)
            {
                this.upgradesTitle.Text = car.Name + ": the upgrades could not be read (" + e.Message + ")";
            }
        }

        private Panel BuildSwapPanel()
        {
            Panel panel = new Panel();
            panel.Dock = DockStyle.Top;
            panel.Height = 178;

            Panel swaps = new Panel();
            swaps.Dock = DockStyle.Fill;
            this.swapList = new ListView();
            this.swapList.Dock = DockStyle.Fill;
            this.swapList.View = View.Details;
            this.swapList.FullRowSelect = true;
            this.swapList.MultiSelect = false;
            this.swapList.HideSelection = false;
            this.swapList.Columns.Add("Level", 50);
            this.swapList.Columns.Add("Engine", 260);
            this.swapList.Columns.Add("Media name", 150);
            this.swapList.Columns.Add("Swap", 380);
            this.swapList.SelectedIndexChanged += delegate { this.UpdateSwapButtons(); };
            CarPortFm3Form.StyleList(this.swapList);
            Panel buttons = new Panel();
            buttons.Dock = DockStyle.Bottom;
            buttons.Height = 34;
            this.addSwap = new Button();
            this.addSwap.Text = "Add " + this.tag + " Engine...";
            this.addSwap.Size = new Size(140, 26);
            this.addSwap.Location = new Point(6, 4);
            new ToolTip().SetToolTip(this.addSwap, "Add an engine " + this.tag + " has as a swap (next free level; its parts and sound are " + this.tag + "'s)");
            this.addSwap.Click += delegate { this.AddTargetSwap(); };
            this.removeSwap = new Button();
            this.removeSwap.Text = "Remove";
            this.removeSwap.Size = new Size(110, 26);
            this.removeSwap.Location = new Point(152, 4);
            this.removeSwap.Click += delegate { this.ToggleSwap(); };
            buttons.Controls.Add(this.addSwap);
            buttons.Controls.Add(this.removeSwap);
            swaps.Controls.Add(this.swapList);
            swaps.Controls.Add(buttons);
            swaps.Controls.Add(CarPortForm.SectionHeader("Engine swaps"));

            Panel side = new Panel();
            side.Dock = DockStyle.Right;
            side.Width = 360;
            side.Padding = new Padding(10, 0, 0, 0);
            Control header = CarPortForm.SectionHeader("Drive type");
            header.Dock = DockStyle.None;
            header.Bounds = new Rectangle(10, 0, 340, 28);
            this.driveStock = new Label();
            this.driveStock.Location = new Point(14, 36);
            this.driveStock.AutoSize = true;
            this.driveChoice = new ComboBox();
            this.driveChoice.DropDownStyle = ComboBoxStyle.DropDownList;
            this.driveChoice.Location = new Point(14, 58);
            this.driveChoice.Width = 330;
            new ToolTip().SetToolTip(side, this.tag + " has no drive type conversions");
            Label note = new Label();
            note.Location = new Point(14, 90);
            note.Size = new Size(336, 80);
            note.ForeColor = ForzaTheme.TextDim;
            note.Text = this.tag + "'s shop has no drive type conversions: its database has the stock drivetrain only, for every car. The engine swaps are used by the next trial run, the install and the DLC pack.";
            side.Controls.Add(header);
            side.Controls.Add(this.driveStock);
            side.Controls.Add(this.driveChoice);
            side.Controls.Add(note);

            panel.Controls.Add(swaps);
            panel.Controls.Add(side);
            this.ShowSwaps(null);
            return panel;
        }

        // The car's own choices (the review's fixes and the Upgrades tab's), made when first written.
        private Dictionary<string, object> ChoicesOf(SourceCar car)
        {
            Dictionary<string, object> chosen;
            if (!this.fixes.TryGetValue(car.MediaName, out chosen))
            {
                chosen = new Dictionary<string, object>();
                this.fixes[car.MediaName] = chosen;
            }
            return chosen;
        }

        private void ShowSwaps(SourceCar car)
        {
            if (this.swapList == null)
            {
                return;
            }
            this.swapCar = car;
            this.fillingSwaps = true;
            this.swapList.Items.Clear();
            this.driveChoice.Items.Clear();
            this.addSwap.Enabled = car != null;
            this.driveChoice.Enabled = false;
            this.driveStock.Text = "";
            if (car == null)
            {
                this.fillingSwaps = false;
                this.UpdateSwapButtons();
                return;
            }
            Dictionary<string, object> chosen;
            if (!this.fixes.TryGetValue(car.MediaName, out chosen))
            {
                chosen = new Dictionary<string, object>();
            }
            string stock = "?";
            {
                try
                {
                    using (SqliteDatabase db = SqliteDatabase.FromBytes(File.ReadAllBytes(this.CarDb(car))))
                    {
                        foreach (object[] row in db.Query("SELECT u.Level, u.EngineID, e.EngineName, e.MediaName FROM List_UpgradeEngine u LEFT JOIN Data_Engine e ON e.EngineID = u.EngineID WHERE u.Ordinal = ? ORDER BY u.Level", car.Id).Rows)
                        {
                            long level = Convert.ToInt64(row[0], CultureInfo.InvariantCulture);
                            long engine = Convert.ToInt64(row[1], CultureInfo.InvariantCulture);
                            SwapRow tag = new SwapRow();
                            tag.Engine = engine;
                            tag.Stock = level == 0;
                            bool removed = chosen.ContainsKey(CarPort.SwapRemoveKey + engine.ToString(CultureInfo.InvariantCulture));
                            string media = row[3] as string;
                            string present;
                            bool inTarget = media != null && this.targetEngines.TryGetValue(engine, out present) && string.Equals(present, media, StringComparison.OrdinalIgnoreCase);
                            ListViewItem item = new ListViewItem(level.ToString(CultureInfo.InvariantCulture));
                            item.SubItems.Add(string.IsNullOrEmpty(row[2] as string) ? "engine " + engine : (string) row[2]);
                            item.SubItems.Add(media ?? "");
                            item.SubItems.Add(tag.Stock ? "stock engine" : removed ? "left out (Put Back to keep it)" : "the source's swap" + (inTarget ? " (" + this.tag + " has this engine)" : ", copied into " + this.tag + " by the port"));
                            item.Tag = tag;
                            if (removed)
                            {
                                item.ForeColor = ForzaTheme.TextDim;
                            }
                            this.swapList.Items.Add(item);
                        }
                        object type = db.Scalar("SELECT d.DrivetypeID FROM List_UpgradeDrivetrain u JOIN Data_Drivetrain d ON d.DrivetrainID = u.DrivetrainID WHERE u.Ordinal = ? AND u.Level = 0", car.Id);
                        stock = (type == null || type is DBNull) ? "?" : DriveName(Convert.ToInt64(type, CultureInfo.InvariantCulture));
                    }
                }
                catch (Exception e)
                {
                    this.swapList.Items.Add(new ListViewItem(new string[] { "", "the source's swaps not read: " + e.Message, "", "" }));
                }
            }
            foreach (KeyValuePair<string, object> fix in chosen)
            {
                long engine;
                if (!fix.Key.StartsWith(CarPortToFh.SwapAddKey, StringComparison.Ordinal)
                    || !long.TryParse(fix.Key.Substring(CarPortToFh.SwapAddKey.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out engine))
                {
                    continue;
                }
                string media;
                this.targetEngines.TryGetValue(engine, out media);
                ListViewItem item = new ListViewItem("+");
                item.SubItems.Add(this.tag + " engine " + engine);
                item.SubItems.Add(media ?? "");
                item.SubItems.Add(string.Format(CultureInfo.InvariantCulture, this.tag + " engine added here, {0} Cr (next free level)", fix.Value));
                SwapRow tag = new SwapRow();
                tag.Engine = engine;
                tag.Added = true;
                item.Tag = tag;
                this.swapList.Items.Add(item);
            }
            this.driveStock.Text = "Stock: " + stock + ".";
            this.driveChoice.Items.Add("No conversion (not in " + this.tag + "'s shop)");
            this.driveChoice.SelectedIndex = 0;
            this.driveChoice.Enabled = false;
            this.fillingSwaps = false;
            this.UpdateSwapButtons();
        }

        private static string DriveName(long type)
        {
            return (type == 1) ? "FWD" : (type == 2) ? "RWD" : (type == 3) ? "AWD" : "?";
        }

        private SwapRow SelectedSwap
        {
            get { return (this.swapList.SelectedItems.Count == 1) ? this.swapList.SelectedItems[0].Tag as SwapRow : null; }
        }

        private void UpdateSwapButtons()
        {
            SwapRow row = this.SelectedSwap;
            Dictionary<string, object> chosen;
            bool removed = row != null && this.swapCar != null && this.fixes.TryGetValue(this.swapCar.MediaName, out chosen)
                && chosen.ContainsKey(CarPort.SwapRemoveKey + row.Engine.ToString(CultureInfo.InvariantCulture));
            this.removeSwap.Enabled = row != null && !row.Stock;
            this.removeSwap.Text = removed ? "Put Back" : "Remove";
        }

        // Remove: an added FH engine goes, a source swap is left out (or put back).
        private void ToggleSwap()
        {
            SwapRow row = this.SelectedSwap;
            SourceCar car = this.swapCar;
            if (row == null || row.Stock || car == null)
            {
                return;
            }
            Dictionary<string, object> chosen = this.ChoicesOf(car);
            string engine = row.Engine.ToString(CultureInfo.InvariantCulture);
            if (row.Added)
            {
                chosen.Remove(CarPortToFh.SwapAddKey + engine);
            }
            else if (!chosen.Remove(CarPort.SwapRemoveKey + engine))
            {
                chosen[CarPort.SwapRemoveKey + engine] = true;
            }
            this.SwapsChanged(car);
        }

        private void AddTargetSwap()
        {
            SourceCar car = this.swapCar;
            string target = this.targetBox.Text.Trim();
            if (car == null || !Directory.Exists(target))
            {
                return;
            }
            List<object[]> rows = new List<object[]>();
            using (SqliteDatabase db = SqliteDatabase.FromBytes(File.ReadAllBytes(Db(target))))
            {
                foreach (object[] engine in db.Query("SELECT e.EngineID, e.EngineName, e.MediaName, e.[EngineMass-kg], (SELECT count(DISTINCT Ordinal) FROM List_UpgradeEngine u WHERE u.EngineID = e.EngineID) FROM Data_Engine e ORDER BY e.EngineName").Rows)
                {
                    rows.Add(engine);
                }
            }
            Panel extra = new Panel();
            extra.Size = new Size(520, 50);
            NumericUpDown price = PickDialog.NumberField(extra, "Price (credits)", 0, 6800, 10000000, 0);
            using (PickDialog dialog = new PickDialog("Add " + this.tag + " Engine Swap - " + car.Name, new string[] { "Id", "Engine", "Media name", "Mass (kg)", "Cars" }, new int[] { 50, 300, 150, 70, 45 }, rows, extra))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK || dialog.SelectedKey == null)
                {
                    return;
                }
                long engine = Convert.ToInt64(dialog.SelectedKey, CultureInfo.InvariantCulture);
                foreach (ListViewItem item in this.swapList.Items)
                {
                    SwapRow row = item.Tag as SwapRow;
                    if (row != null && row.Engine == engine && (row.Added || this.targetEngines.ContainsKey(engine)))
                    {
                        MessageBox.Show(this, "The car has that engine already.", this.Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }
                }
                this.ChoicesOf(car)[CarPortToFh.SwapAddKey + engine.ToString(CultureInfo.InvariantCulture)] = (long) price.Value;
            }
            this.SwapsChanged(car);
        }

        // A choice made: shown again; a pack car's trial no longer holds.
        private void SwapsChanged(SourceCar car)
        {
            this.ShowSwaps(car);
            if (this.mode == PortMode.Dlc && this.packReady && this.pack.Exists(delegate(PackItem p) { return p.Car == car; }))
            {
                this.DropTrial();
                this.status.Text = car.Name + ": upgrades changed, Trial Pack again.";
            }
            else
            {
                this.status.Text = car.Name + ": upgrades changed, used by the next trial run" + ((this.mode == PortMode.Dlc) ? " and the pack." : " and the install.");
            }
            if (this.mode == PortMode.Dlc)
            {
                this.SavePack();
            }
            this.UpdateButtons();
        }
    }
}
