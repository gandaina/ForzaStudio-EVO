namespace ForzaStudio
{
    using Microsoft.Xna.Framework;
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Globalization;
    using System.IO;
    using System.Windows.Forms;

    // Viewport menu > Car Colour: the paint the car's body materials (body, misc, engine...) are drawn with, picked
    // from the car's factory colours in the game database (Combo_Colors) or any colour (override). It only changes
    // the viewport; Reset goes back to Viewer.BodyColor of Tools > Settings.
    public partial class ArchiveEditorForm
    {
        private ToolStripMenuItem mnuViewColor;

        private void AddCarColorMenu(ContextMenuStrip menu)
        {
            this.mnuViewColor = new ToolStripMenuItem("Car Colour");
            this.mnuViewColor.DropDownOpening += delegate { this.FillCarColorMenu(); };
            this.mnuViewColor.DropDownItems.Add(new ToolStripMenuItem("..."));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(this.mnuViewColor);
        }

        private void FillCarColorMenu()
        {
            ToolStripItemCollection items = this.mnuViewColor.DropDownItems;
            items.Clear();
            foreach (KeyValuePair<string, Color> chip in this.CarFactoryColors())
            {
                Color color = chip.Value;
                ToolStripMenuItem item = new ToolStripMenuItem(chip.Key + "  " + GameColor.Hex(color), SwatchOf(color), delegate { this.PickedCarColor(color); });
                items.Add(item);
            }
            if (items.Count > 0)
            {
                items.Add(new ToolStripSeparator());
            }
            items.Add(new ToolStripMenuItem("Other Colour (override)...", null, delegate { this.PickCarColor(); }));
            ToolStripMenuItem reset = new ToolStripMenuItem("Default (Settings)", null, delegate { this.PickedCarColor(null); });
            reset.Enabled = this.scene != null && this.scene.BodyColorOverride.HasValue;
            items.Add(reset);
            ForzaTheme.Apply(this.mnuViewColor.DropDown);
        }

        private static Bitmap SwatchOf(Color color)
        {
            Bitmap bitmap = new Bitmap(16, 16);
            using (Graphics g = Graphics.FromImage(bitmap))
            {
                g.Clear(color);
                g.DrawRectangle(Pens.Gray, 0, 0, 15, 15);
            }
            return bitmap;
        }

        // The open car's rows of Combo_Colors (name from its colour class), none when no database has the car. Looked up
        // in: the open package's merge database (or gamedb.slt), then gamedb.slt, then the merge database of the
        // installed package that holds the car (a DLC car opened with Open Car Model from the game folder).
        private List<KeyValuePair<string, Color>> CarFactoryColors()
        {
            List<KeyValuePair<string, Color>> list = new List<KeyValuePair<string, Color>>();
            string name = (this.currentEntry != null) ? this.currentEntry.Name : "";
            if (!name.ToLowerInvariant().EndsWith(".carbin"))
            {
                return list;
            }
            string media = CarMediaName(name);
            try
            {
                string path;
                if (FactoryColors(this.ReadGameDbFile(out path), media, list))
                {
                    return list;
                }
                if (this.MergeEntry() != null && this.GameRoot != null)
                {
                    // a pack whose merge lacks the car (FM4 disc 2, FM3 second disc: rows in the disc 1 database)
                    string gamedb = Path.Combine(Path.Combine(Path.Combine(this.GameRoot, "Media"), "db"), "gamedb.slt");
                    if (File.Exists(gamedb) && FactoryColors(File.ReadAllBytes(gamedb), media, list))
                    {
                        return list;
                    }
                }
            }
            catch (Exception)
            {
            }
            try
            {
                bool scanning;
                PackageCar package = (this.GameRoot != null) ? this.PackageOfCar(this.GameRoot, media, out scanning) : null;
                DlcSource source = (package != null) ? DlcSource.OpenPackage(package.File, true) : null;
                if (source != null)
                {
                    FactoryColors(source.Merge(), media, list);
                }
            }
            catch (Exception)
            {
            }
            return list;
        }

        // Adds the car's Combo_Colors rows of one database to list; false when the database lacks the car or the table.
        // FM2 has no ColorClassId (its rows have Metallic instead); FM3, FM4 and FH name the colour class.
        private static bool FactoryColors(byte[] data, string media, List<KeyValuePair<string, Color>> list)
        {
            if (data == null)
            {
                return false;
            }
            using (SqliteDatabase db = SqliteDatabase.FromBytes(data))
            {
                return FactoryColors(db, media, list);
            }
        }

        internal static bool FactoryColors(SqliteDatabase db, string media, List<KeyValuePair<string, Color>> list)
        {
            if (db.Scalar("SELECT name FROM sqlite_master WHERE type = 'table' AND name = 'Combo_Colors'") == null)
            {
                return false;
            }
            object id = db.Scalar("SELECT Id FROM Data_Car WHERE MediaName = ? COLLATE NOCASE", media);
            if (id == null)
            {
                return false;
            }
            bool hasClass = false;
            bool hasMetallic = false;
            foreach (object[] column in db.Query("PRAGMA table_info(Combo_Colors)").Rows)
            {
                string col = Convert.ToString(column[1], CultureInfo.InvariantCulture);
                hasClass |= string.Equals(col, "ColorClassId", StringComparison.OrdinalIgnoreCase);
                hasMetallic |= string.Equals(col, "Metallic", StringComparison.OrdinalIgnoreCase);
            }
            string sql = "SELECT Sequence, RGB, " + (hasClass ? "ColorClassId" : "NULL") + ", " + (hasMetallic ? "Metallic" : "NULL")
                + " FROM Combo_Colors WHERE Ordinal = ? ORDER BY Sequence";
            int before = list.Count;
            foreach (object[] row in db.Query(sql, Convert.ToInt64(id, CultureInfo.InvariantCulture)).Rows)
            {
                if (row[1] == null)
                {
                    continue;
                }
                string label = "#" + Convert.ToString(row[0], CultureInfo.InvariantCulture);
                try
                {
                    object cls = (row[2] == null) ? null : db.Scalar("SELECT ColorClass FROM List_ColorClass WHERE ColorClassId = ?", Convert.ToInt64(row[2], CultureInfo.InvariantCulture));
                    if (cls != null)
                    {
                        label += " " + Convert.ToString(cls, CultureInfo.InvariantCulture);
                    }
                    else if (!hasClass && row[3] != null && Convert.ToInt64(row[3], CultureInfo.InvariantCulture) != 0)
                    {
                        label += " Metallic";
                    }
                }
                catch (Exception)
                {
                }
                list.Add(new KeyValuePair<string, Color>(label, GameColor.ToColor(Convert.ToInt64(row[1], CultureInfo.InvariantCulture))));
            }
            return list.Count > before;
        }

        private void PickCarColor()
        {
            using (ColorDialog dialog = new ColorDialog())
            {
                dialog.FullOpen = true;
                if (this.scene != null && this.scene.BodyColorOverride.HasValue)
                {
                    Vector3 c = this.scene.BodyColorOverride.Value;
                    dialog.Color = Color.FromArgb((int) (c.X * 255f + 0.5f), (int) (c.Y * 255f + 0.5f), (int) (c.Z * 255f + 0.5f));
                }
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    this.PickedCarColor(dialog.Color);
                }
            }
        }

        // A car opened from the database (Open Car Model) shows its first factory colour (user 2026-12-16) until a colour is
        // picked in the menu. Another car goes back to what the menu / Settings say.
        private string firstColorCar;       // MediaName of the car opened from the database
        private Color? firstColor;
        private bool firstColorOn;          // the scene's colour is firstColor, not one the user picked

        private void RememberFirstColor(string media)
        {
            this.firstColorCar = null;
            try
            {
                List<KeyValuePair<string, Color>> colors = new List<KeyValuePair<string, Color>>();
                if (this.gameDb != null && !string.IsNullOrEmpty(media) && FactoryColors(this.gameDb.Sql, media, colors))
                {
                    this.firstColorCar = media;
                    this.firstColor = colors[0].Value;
                }
            }
            catch (Exception)
            {
                // No colour rows in this database: the Settings colour stays.
            }
        }

        // Called while a model is loading, before its one redraw.
        private void ShowFirstColor(string entryName)
        {
            if (this.scene == null)
            {
                return;
            }
            bool wanted = this.firstColorCar != null && entryName.EndsWith(".carbin", StringComparison.OrdinalIgnoreCase)
                && string.Equals(CarMediaName(entryName), this.firstColorCar, StringComparison.OrdinalIgnoreCase);
            if (wanted)
            {
                this.SetCarColor(this.firstColor);
                this.firstColorOn = true;
            }
            else if (this.firstColorOn)
            {
                this.SetCarColor(null);
                this.firstColorOn = false;
            }
        }

        private void PickedCarColor(Color? color)
        {
            this.firstColorCar = null;
            this.firstColorOn = false;
            this.SetCarColor(color);
        }

        private void SetCarColor(Color? color)
        {
            if (this.scene == null)
            {
                return;
            }
            this.scene.BodyColorOverride = color.HasValue ? new Vector3(color.Value.R / 255f, color.Value.G / 255f, color.Value.B / 255f) : (Vector3?) null;
            this.RealColourChanged();
            this.scene.Update(true);
        }
    }
}
