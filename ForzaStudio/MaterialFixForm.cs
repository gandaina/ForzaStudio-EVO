namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.IO;
    using System.Windows.Forms;

    // Port windows, double-click on a material row (user 2026-11-29): the row's part alone in a viewport, drawn with its
    // texture and shader look (no orange selection), next to a grid of every part to fix and the fix choices of the one
    // picked. FM4 / FM3: the Review tab and the car of the last trial; FM2: the Materials tab and the source car (or its
    // wheel), which its trial plans from. A click on a choice writes it into the row's combo cell at once (no Apply: the
    // grid's own CellValueChanged keeps it) and the part is drawn with that material, to see what the fix looks like.
    public sealed class MaterialFixForm : Form
    {
        public delegate bool Recommended(DataGridViewRow row, object label);

        public delegate string ZipOf(DataGridViewRow row);

        // One carbin of a zip: its name, bytes, section names and the materials of each section.
        private sealed class Model
        {
            public string Zip;
            public string Name;
            public byte[] Data;
            public HashSet<string> Sections;
            public Dictionary<string, HashSet<string>> Materials = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

            public override string ToString()
            {
                return this.Name;
            }
        }

        private const string LeaveAsIs = "(leave as is)";

        private readonly DataGridView grid;         // the port window's grid (its combo cells take the choice)
        private readonly ZipOf zipOf;
        private readonly Recommended recommended;
        private readonly string gameRoot;           // the game whose texture table (textures.xml, Shared.zip) is used
        private readonly int partsColumn;
        private readonly int problemColumn;
        private readonly int comboColumn;
        private readonly PartPreviewControl preview = new PartPreviewControl();
        private readonly DataGridView rows = new DataGridView();    // the parts to fix, one line per row of 'grid'
        private readonly Label problem = new Label();
        private readonly ListBox choices = new ListBox();
        private readonly Label noModel = new Label();
        private readonly ComboBox modelBox = new ComboBox();        // the carbin shown: picked by the row's material, or by hand
        private readonly Panel modelBar = new Panel();
        private readonly Dictionary<string, List<Model>> modelsOf = new Dictionary<string, List<Model>>(StringComparer.OrdinalIgnoreCase);   // zip -> its carbins (main first)
        private readonly Dictionary<string, string> errorOf = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ForzaZip> zips = new Dictionary<string, ForzaZip>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ShaderSettings> settingsOf = new Dictionary<string, ShaderSettings>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Bitmap> images = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);   // zip|file -> decoded (null: none)
        private Model loaded;       // the carbin on show
        private List<string> shownParts = new List<string>();
        private string shownMaterial;
        private int rowIndex;
        private bool filling;

        // A traffic car (placeholder close-ups in the source) or an FM2 car (none): _lod0 / _cockpit are not listed nor searched. Its _lod0 /
        // _cockpit are placeholders in the source and rebuilt from the main model by the port, so a fix there is the main
        // one's (user 2026-11-29). Set before ShowDialog.
        public bool MainModelOnly { get; set; }

        // FM4 / FM3 Review grid: Where (parts) / Problem / Fix; carZip: the car's zip in the trial folder (null or missing:
        // the choices only, no picture).
        public MaterialFixForm(DataGridView grid, int row, string carZip, string gameRoot, Recommended recommended)
            : this(grid, row, delegate(DataGridViewRow r) { return carZip; }, gameRoot, recommended, 0, 1, 2)
        {
        }

        public MaterialFixForm(DataGridView grid, int row, ZipOf zipOf, string gameRoot, Recommended recommended, int partsColumn, int problemColumn, int comboColumn)
        {
            this.grid = grid;
            this.zipOf = zipOf;
            this.gameRoot = gameRoot;
            this.recommended = recommended;
            this.partsColumn = partsColumn;
            this.problemColumn = problemColumn;
            this.comboColumn = comboColumn;
            this.rowIndex = row;
            this.Text = "Fix material";
            this.Font = ForzaTheme.Regular;
            try
            {
                this.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch (ArgumentException)
            {
            }
            this.StartPosition = FormStartPosition.CenterParent;
            this.Size = new Size(1280, 760);
            this.MinimumSize = new Size(800, 460);
            this.ShowInTaskbar = false;

            // right: the parts to fix (grid), the picked one's problem, its fix choices
            Panel side = new Panel();
            side.Dock = DockStyle.Right;
            side.Width = 520;
            side.Padding = new Padding(8);
            this.rows.Dock = DockStyle.Fill;
            this.rows.ReadOnly = true;
            this.rows.AllowUserToAddRows = false;
            this.rows.AllowUserToDeleteRows = false;
            this.rows.AllowUserToResizeRows = false;
            this.rows.RowHeadersVisible = false;
            this.rows.MultiSelect = false;
            this.rows.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            this.rows.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            this.rows.Columns.Add("parts", "Part");
            this.rows.Columns.Add("material", "Material");
            this.rows.Columns.Add("fix", "Fix");
            this.rows.Columns[0].FillWeight = 40;
            this.rows.Columns[1].FillWeight = 30;
            this.rows.Columns[2].FillWeight = 30;
            this.rows.SelectionChanged += delegate
            {
                if (!this.filling && this.rows.CurrentRow != null)
                {
                    this.ShowRow(this.rows.CurrentRow.Index);
                }
            };
            Panel lower = new Panel();
            lower.Dock = DockStyle.Bottom;
            lower.Height = 300;
            this.problem.Dock = DockStyle.Top;
            this.problem.Height = 56;
            this.problem.Padding = new Padding(0, 6, 0, 0);
            this.problem.ForeColor = ForzaTheme.TextDim;
            Label pick = new Label();
            pick.Dock = DockStyle.Top;
            pick.Height = 22;
            pick.Text = "Fix (green: recommended). A click sets it in the row and shows it on the part.";
            this.choices.Dock = DockStyle.Fill;
            this.choices.IntegralHeight = false;
            this.choices.DrawMode = DrawMode.OwnerDrawFixed;
            this.choices.ItemHeight = 20;
            this.choices.DrawItem += this.DrawChoice;
            this.choices.SelectedIndexChanged += delegate { this.ChoiceChanged(); };
            Button close = new Button();
            close.Text = "Close (Esc)";
            close.Dock = DockStyle.Bottom;
            close.Height = 30;
            close.Click += delegate { this.Close(); };
            this.CancelButton = close;
            lower.Controls.Add(this.choices);
            lower.Controls.Add(pick);
            lower.Controls.Add(this.problem);
            lower.Controls.Add(close);
            side.Controls.Add(this.rows);
            side.Controls.Add(lower);

            this.preview.Dock = DockStyle.Fill;
            this.preview.Highlight = false;     // the part as the game draws it, no orange
            this.preview.PartOnly = true;       // the part alone, framed
            this.noModel.Dock = DockStyle.Fill;
            this.noModel.TextAlign = ContentAlignment.MiddleCenter;
            this.noModel.ForeColor = ForzaTheme.TextDim;
            this.noModel.Visible = false;
            // above the viewport: which carbin of the zip is shown (main, _lod0, _cockpit...)
            this.modelBar.Dock = DockStyle.Top;
            this.modelBar.Height = 32;
            Label modelLabel = new Label();
            modelLabel.Text = "Model:";
            modelLabel.AutoSize = true;
            modelLabel.Location = new Point(8, 8);
            this.modelBox.DropDownStyle = ComboBoxStyle.DropDownList;
            this.modelBox.FlatStyle = FlatStyle.Flat;
            this.modelBox.SetBounds(60, 4, 320, 24);
            this.modelBox.SelectedIndexChanged += delegate
            {
                Model model = this.modelBox.SelectedItem as Model;
                if (!this.filling && model != null)
                {
                    this.ShowModel(model);
                }
            };
            this.modelBar.Controls.Add(this.modelBox);
            this.modelBar.Controls.Add(modelLabel);
            this.Controls.Add(this.preview);
            this.Controls.Add(this.noModel);
            this.Controls.Add(this.modelBar);
            this.Controls.Add(side);
            this.BackColor = ForzaTheme.Background;
            this.ForeColor = ForzaTheme.Text;
            ForzaTheme.Apply(this);

            this.FillRows();
            this.Shown += delegate
            {
                this.filling = true;
                if (this.rowIndex < this.rows.Rows.Count)
                {
                    this.rows.CurrentCell = this.rows.Rows[this.rowIndex].Cells[0];
                }
                this.filling = false;
                this.ShowRow(this.rowIndex);
            };
        }

        // The car zip of a trial folder: Media\Cars\<media>.zip, or the car ported under another name (<media>_FM4 ...).
        public static string TrialCarZip(string folder, string mediaName)
        {
            if (string.IsNullOrEmpty(folder) || string.IsNullOrEmpty(mediaName))
            {
                return null;
            }
            string cars = Path.Combine(Path.Combine(folder, "Media"), "Cars");
            if (!Directory.Exists(cars))
            {
                return null;
            }
            string own = Path.Combine(cars, mediaName + ".zip");
            if (File.Exists(own))
            {
                return own;
            }
            foreach (string file in Directory.GetFiles(cars, "*.zip"))
            {
                if (Path.GetFileNameWithoutExtension(file).StartsWith(mediaName + "_", StringComparison.OrdinalIgnoreCase))
                {
                    return file;
                }
            }
            return null;
        }

        private void FillRows()
        {
            this.filling = true;
            this.rows.Rows.Clear();
            foreach (DataGridViewRow row in this.grid.Rows)
            {
                this.rows.Rows.Add(Convert.ToString(row.Cells[this.partsColumn].Value), this.OwnMaterial(row), Convert.ToString(row.Cells[this.comboColumn].Value));
            }
            this.filling = false;
        }

        // The material a row is about: "material:<name>" of a port issue, else the problem column (FM2: the material).
        private string OwnMaterial(DataGridViewRow row)
        {
            CarPort.Issue issue = row.Tag as CarPort.Issue;
            if (issue != null)
            {
                return (issue.Key != null && issue.Key.StartsWith("material:", StringComparison.Ordinal)) ? issue.Key.Substring("material:".Length) : issue.Value;
            }
            return Convert.ToString(row.Cells[this.problemColumn].Value);
        }

        // The material a choice stands for (null: leave as is).
        private static string ChoiceMaterial(DataGridViewRow row, object label)
        {
            string text = label as string;
            if (text == null || text == LeaveAsIs)
            {
                return null;
            }
            CarPort.Issue issue = row.Tag as CarPort.Issue;
            if (issue != null)
            {
                CarPort.Choice choice = issue.Choices.Find(delegate(CarPort.Choice c) { return c.Label == text; });
                return (choice != null && choice.Value != null) ? Convert.ToString(choice.Value, System.Globalization.CultureInfo.InvariantCulture) : null;
            }
            return text;
        }

        private ForzaZip Zip(string path)
        {
            ForzaZip zip;
            if (!this.zips.TryGetValue(path, out zip))
            {
                zip = new ForzaZip(path);
                this.zips[path] = zip;
            }
            return zip;
        }

        // Every carbin of a zip (main, _lod0, _cockpit...; calipers and rotors left out), the main one first, read once.
        private List<Model> ModelsOf(string zipPath)
        {
            List<Model> models;
            if (this.modelsOf.TryGetValue(zipPath, out models))
            {
                return models;
            }
            models = new List<Model>();
            try
            {
                ForzaZip zip = this.Zip(zipPath);
                string main = Path.GetFileNameWithoutExtension(zipPath) + ".carbin";
                foreach (ForzaZip.Entry entry in zip.Entries)
                {
                    string name = entry.Name;
                    bool isMain = string.Equals(name, main, StringComparison.OrdinalIgnoreCase);
                    if (!name.EndsWith(".carbin", StringComparison.OrdinalIgnoreCase)
                        || name.IndexOf("_caliper", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("_rotor", StringComparison.OrdinalIgnoreCase) >= 0
                        || (this.MainModelOnly && (name.IndexOf("_lod0", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("_cockpit", StringComparison.OrdinalIgnoreCase) >= 0)))
                    {
                        continue;
                    }
                    Model model = new Model();
                    model.Zip = zipPath;
                    model.Name = name;
                    model.Data = zip.Read(entry);
                    model.Sections = new HashSet<string>(StringComparer.Ordinal);
                    try
                    {
                        using (ForzaCarBin bin = new ForzaCarBin(name, model.Data))
                        {
                            foreach (ForzaCarSection section in bin.Sections)
                            {
                                model.Sections.Add(section.Name);
                                HashSet<string> materials;
                                if (!model.Materials.TryGetValue(section.Name, out materials))
                                {
                                    materials = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                                    model.Materials[section.Name] = materials;
                                }
                                foreach (ForzaCarSubSection sub in section.SubSections)
                                {
                                    materials.Add(sub.Name);
                                }
                            }
                        }
                    }
                    catch (Exception)
                    {
                        continue;   // a carbin this reader does not take: left out of the list
                    }
                    models.Insert(isMain ? 0 : models.Count, model);
                }
            }
            catch (Exception e)
            {
                models.Clear();
                this.errorOf[zipPath] = "The car's model could not be read: " + e.Message;
            }
            this.modelsOf[zipPath] = models;
            return models;
        }

        // The car's shadersettings.xml (the viewport's material look), null without one.
        private ShaderSettings SettingsOf(string zipPath)
        {
            ShaderSettings settings;
            if (!this.settingsOf.TryGetValue(zipPath, out settings))
            {
                try
                {
                    ForzaZip zip = this.Zip(zipPath);
                    ForzaZip.Entry entry = zip.Find("shadersettings.xml");
                    settings = (entry != null) ? ShaderSettings.Parse(zip.Read(entry)) : null;
                }
                catch (Exception)
                {
                    settings = null;    // the default look of each material
                }
                this.settingsOf[zipPath] = settings;
            }
            return settings;
        }

        // The colour texture the game draws a material with, as the editor's automatic textures: the game's texture
        // table (the car zip or Shared.zip), else the car's own files by the names every Forza car zip uses.
        private Bitmap TextureOf(string zipPath, string material, ShaderTextures.Kind kind)
        {
            if (string.IsNullOrEmpty(material))
            {
                return null;
            }
            bool lod0 = kind != ShaderTextures.Kind.Main;
            ShaderTextures table = ShaderTextures.For(this.gameRoot);
            if (table.Problem == null)
            {
                foreach (ShaderTextures.Texture texture in table.ColourTextures(material, kind))
                {
                    Bitmap image = null;
                    if (texture.Where == ShaderTextures.Place.Shared && table.SharedZipPath != null && File.Exists(table.SharedZipPath))
                    {
                        image = this.Image(table.SharedZipPath, texture.File);
                    }
                    if (image == null && (texture.Where == ShaderTextures.Place.Car || texture.Where == ShaderTextures.Place.Shared))
                    {
                        image = this.Image(zipPath, texture.File);  // a shared texture a ported car carries in its own zip
                    }
                    if (image != null)
                    {
                        return image;
                    }
                }
                return null;
            }
            string name = material.ToLowerInvariant();
            List<string> files = new List<string>();
            if (kind == ShaderTextures.Kind.Cockpit && name.StartsWith("interior"))
            {
                files.Add("interior_lod0.xds");
            }
            if (name.Contains("light"))
            {
                files.Add(lod0 ? "lights_lod0.xds" : "lights.xds");
            }
            files.Add(lod0 ? "nodamage_lod0.xds" : "nodamage.xds");
            files.Add(lod0 ? "nodamage.xds" : "nodamage_lod0.xds");
            foreach (string file in files)
            {
                Bitmap image = this.Image(zipPath, file);
                if (image != null)
                {
                    return image;
                }
            }
            return null;
        }

        private Bitmap Image(string zipPath, string file)
        {
            string key = zipPath + "|" + file;
            Bitmap image;
            if (this.images.TryGetValue(key, out image))
            {
                return image;
            }
            try
            {
                ForzaZip zip = this.Zip(zipPath);
                ForzaZip.Entry entry = zip.Find(file);
                if (entry != null)
                {
                    byte[] data = zip.Read(entry);
                    image = file.EndsWith(".tga", StringComparison.OrdinalIgnoreCase) ? new TgaImage(data).ToBitmap() : new XdsTexture(data).GetLevelBitmap(0);
                }
            }
            catch (Exception)
            {
                image = null;
            }
            this.images[key] = image;
            return image;
        }

        private void ShowRow(int index)
        {
            if (index < 0 || index >= this.grid.Rows.Count)
            {
                return;
            }
            this.rowIndex = index;
            DataGridViewRow row = this.grid.Rows[index];
            string partsText = Convert.ToString(row.Cells[this.partsColumn].Value);
            this.problem.Text = Convert.ToString(row.Cells[this.problemColumn].Value);
            this.Text = string.Format("Fix material: {0} ({1} of {2})", this.OwnMaterial(row), index + 1, this.grid.Rows.Count);

            this.filling = true;
            this.choices.Items.Clear();
            DataGridViewComboBoxCell cell = row.Cells[this.comboColumn] as DataGridViewComboBoxCell;
            if (cell != null)
            {
                foreach (object item in cell.Items)
                {
                    this.choices.Items.Add(item);
                }
                this.choices.SelectedItem = cell.Value;
            }
            this.filling = false;

            CarPort.Issue issue = row.Tag as CarPort.Issue;
            if (issue != null && issue.Kind == "database")
            {
                this.ShowNote("A database value: no part to show.");   // a Horizon car's FM4 form
            }
            else
            {
                string zip = this.zipOf(row);
                List<Model> models = (zip != null && File.Exists(zip)) ? this.ModelsOf(zip) : null;
                string error;
                if (models == null || models.Count == 0)
                {
                    this.ShowNote((zip != null && this.errorOf.TryGetValue(zip, out error)) ? error
                        : "No model to show (its file is gone?): run the trial again.");
                }
                else
                {
                    this.ShowParts(models, new List<string>(partsText.Split(new char[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries)), this.OwnMaterial(row));
                }
            }
        }

        private void ShowNote(string text)
        {
            this.noModel.Text = text;
            this.filling = true;
            this.modelBox.Items.Clear();
            this.filling = false;
            this.noModel.Visible = true;
            this.preview.Visible = false;
        }

        // The model whose parts carry the row's material (user 2026-11-29: z_gauge_emissive_alpha sits on the _cockpit
        // file's steering_wheel / interior, the main file has parts of the same names without it); then the one holding
        // most of the parts; the main one first on a tie.
        private static Model BestModel(List<Model> models, List<string> parts, string material)
        {
            Model best = models[0];
            int bestScore = -1;
            foreach (Model model in models)
            {
                int score = 0;
                foreach (string part in parts)
                {
                    HashSet<string> materials;
                    if (model.Materials.TryGetValue(part, out materials))
                    {
                        score += (material != null && materials.Contains(material)) ? 1000 : 1;
                    }
                }
                if (score > bestScore)
                {
                    best = model;
                    bestScore = score;
                }
            }
            return best;
        }

        // The row's models in the Model list, the best one picked (the user can pick another).
        private void ShowParts(List<Model> models, List<string> parts, string material)
        {
            Model best = BestModel(models, parts, material);
            this.filling = true;
            this.modelBox.Items.Clear();
            foreach (Model model in models)
            {
                this.modelBox.Items.Add(model);
            }
            this.modelBox.SelectedItem = best;
            this.filling = false;
            this.shownParts = parts;
            this.shownMaterial = material;
            this.ShowModel(best);
        }

        // The parts alone in this model.
        private void ShowModel(Model best)
        {
            List<string> parts = this.shownParts;
            try
            {
                this.noModel.Visible = false;
                this.preview.Visible = true;
                if (this.loaded != best)
                {
                    ShaderSettings settings = this.SettingsOf(best.Zip);
                    string zip = best.Zip;
                    ShaderTextures.Kind kind = (best.Name.IndexOf("_cockpit", StringComparison.OrdinalIgnoreCase) >= 0) ? ShaderTextures.Kind.Cockpit
                        : best.Name.EndsWith("_lod0.carbin", StringComparison.OrdinalIgnoreCase) ? ShaderTextures.Kind.Lod0 : ShaderTextures.Kind.Main;
                    this.preview.LoadModel(best.Name, best.Data,
                        delegate(string technique) { return ArchiveEditorForm.ShaderValues(settings, technique); },
                        delegate(string material, bool lod0) { return this.TextureOf(zip, material, kind); });
                    this.loaded = best;
                }
                // only the row's material on those parts (the cockpit's "interior" is the whole cabin), when this model has it there
                bool carries = false;
                foreach (string part in parts)
                {
                    HashSet<string> materials;
                    carries |= this.shownMaterial != null && best.Materials.TryGetValue(part, out materials) && materials.Contains(this.shownMaterial);
                }
                this.preview.OnlyMaterial = carries ? this.shownMaterial : null;
                this.preview.ShowParts(parts);
                this.PreviewChoice();
            }
            catch (Exception e)
            {
                this.loaded = null;
                this.ShowNote("The car's model could not be drawn: " + e.Message);
            }
        }

        // The part drawn with the fix chosen in the row (leave as is: its own material).
        private void PreviewChoice()
        {
            if (this.loaded == null || !this.preview.Visible || this.rowIndex >= this.grid.Rows.Count)
            {
                return;
            }
            DataGridViewRow row = this.grid.Rows[this.rowIndex];
            try
            {
                this.preview.PreviewMaterial(this.shownParts, this.OwnMaterial(row), ChoiceMaterial(row, row.Cells[this.comboColumn].Value));
            }
            catch (Exception)
            {
                // the picture stays as it was
            }
        }

        private void ChoiceChanged()
        {
            if (this.filling || this.choices.SelectedItem == null || this.rowIndex >= this.grid.Rows.Count)
            {
                return;
            }
            DataGridViewCell cell = this.grid.Rows[this.rowIndex].Cells[this.comboColumn];
            if (!object.Equals(cell.Value, this.choices.SelectedItem))
            {
                if (this.grid.IsCurrentCellInEditMode)
                {
                    this.grid.EndEdit();
                }
                cell.Value = this.choices.SelectedItem;    // the grid's CellValueChanged stores the fix
            }
            if (this.rowIndex < this.rows.Rows.Count)
            {
                this.rows.Rows[this.rowIndex].Cells[2].Value = Convert.ToString(cell.Value);
            }
            this.PreviewChoice();
        }

        private void DrawChoice(object sender, DrawItemEventArgs e)
        {
            e.DrawBackground();
            if (e.Index < 0)
            {
                return;
            }
            object item = this.choices.Items[e.Index];
            bool green = this.recommended != null && this.rowIndex < this.grid.Rows.Count && this.recommended(this.grid.Rows[this.rowIndex], item);
            bool selected = (e.State & DrawItemState.Selected) != 0;
            using (SolidBrush back = new SolidBrush(selected ? ForzaTheme.Selection : this.choices.BackColor))
            {
                e.Graphics.FillRectangle(back, e.Bounds);
            }
            TextRenderer.DrawText(e.Graphics, Convert.ToString(item), this.choices.Font, new Rectangle(e.Bounds.X + 4, e.Bounds.Y, e.Bounds.Width - 4, e.Bounds.Height),
                green ? ForzaTheme.Green : ForzaTheme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix);
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);   // the viewport (and its GPU copies of the bitmaps) first
            if (disposing)
            {
                foreach (Bitmap image in this.images.Values)
                {
                    if (image != null)
                    {
                        image.Dispose();
                    }
                }
                this.images.Clear();
            }
        }
    }
}
