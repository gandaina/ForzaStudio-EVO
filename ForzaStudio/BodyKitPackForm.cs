using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Text;
using System.Windows.Forms;

namespace ForzaStudio
{
    // Cars > Body Kit Pack (FM4) (user 2026-12-25): the kits of one car on top, the parts of the kit selected below, the car with that
    // kit on the right. Build DLC Package writes them into Xenia's content folder (BodyKitPack); an installed pack is opened again from
    // the list on top.
    internal sealed class BodyKitPackForm : Form
    {
        private const string NewPack = "(new pack)";
        private const string DefaultName = "My Body Kits";
        private const int ColumnName = 0, ColumnText = 1, ColumnMaker = 2, ColumnPrice = 3, ColumnFront = 4, ColumnRear = 5, ColumnRoom = 6;
        private static readonly string[] States = { "Stock", "Of the kit", "Hidden" };      // BodyKitPack.State

        private readonly BodyKitPack pack;
        private readonly List<RimPack.Maker> knownMakers;
        private readonly Func<List<SaveCatalog.Entry>> cars;
        private BodyKitPack.Project project;
        private List<KeyValuePair<long, string>> makers;
        private readonly ComboBox installed = new ComboBox();
        private readonly TextBox name = new TextBox();
        private readonly Button car = new Button();
        private readonly Label carName = new Label();
        private readonly DataGridView kits = new DataGridView();
        private readonly DataGridView parts = new DataGridView();
        private readonly DataGridViewComboBoxColumn makerColumn = new DataGridViewComboBoxColumn();
        private readonly Button empty = new Button();
        private readonly Button import = new Button();
        private readonly Button export = new Button();
        private readonly Button remove = new Button();
        private readonly Button uninstall = new Button();
        private readonly Button build = new Button();
        private readonly Label status = new Label();
        private readonly PartPreviewControl preview = new PartPreviewControl();
        private byte[] shownModel, shownCockpit;
        private bool filling;
        private bool changed;
        private int opened;

        public BodyKitPackForm(BodyKitPack pack, List<RimPack.Maker> knownMakers, Func<List<SaveCatalog.Entry>> cars)
        {
            this.pack = pack;
            this.knownMakers = knownMakers;
            this.cars = cars;
            this.AutoScaleMode = AutoScaleMode.None;
            this.Text = "Body Kit Pack (" + RimPack.Tag(pack.Game) + ")";
            this.ClientSize = new Size(1240, 700);
            this.MinimumSize = new Size(1100, 580);
            this.ShowInTaskbar = false;
            this.StartPosition = FormStartPosition.CenterParent;

            Label head = new Label();
            head.Text = "Body kits of one car, added to the upgrade shop under Conversion > Body Kit. The game's own files are not changed.";
            head.SetBounds(12, 10, 1216, 20);
            Label openLabel = Caption("Open:", 12, 46);
            this.installed.DropDownStyle = ComboBoxStyle.DropDownList;
            this.installed.SetBounds(60, 38, 240, 24);
            this.installed.SelectedIndexChanged += delegate { this.OpenInstalled(); };
            Label nameLabel = Caption("Pack name:", 316, 78);
            this.name.SetBounds(396, 38, 220, 24);
            this.name.MaxLength = 60;
            this.name.TextChanged += delegate { this.changed |= !this.filling && this.project != null; };
            Button(this.uninstall, "Uninstall...", 626, 100, delegate { this.Uninstall(); });
            Button(this.car, "Choose Car...", 742, 112, delegate { this.ChooseCar(); });
            this.uninstall.Top = this.car.Top = 35;
            this.carName.SetBounds(862, 42, 366, 20);
            this.carName.AutoEllipsis = true;
            this.carName.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

            Button(this.empty, "Empty Kit...", 12, 106, delegate { this.AddEmpty(); });
            Button(this.remove, "Remove Kit", 122, 100, delegate { this.RemoveKit(); });
            Button(this.import, "Import Model...", 238, 118, delegate { this.ImportModel(); });
            Button(this.export, "Export Part...", 360, 110, delegate { this.ExportPart(); });
            Button(this.build, "Build DLC Package", 1078, 150, delegate { this.Build(); });
            this.build.Anchor = AnchorStyles.Top | AnchorStyles.Right;

            Setup(this.kits);
            this.kits.SetBounds(12, 114, 760, 190);
            this.kits.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            this.kits.Columns.Add(TextColumn("Name in the shop", 150, false));
            this.kits.Columns.Add(TextColumn("Description", 150, false));
            this.kits.Columns[ColumnText].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            this.makerColumn.HeaderText = "Maker";
            this.makerColumn.Width = 140;
            this.makerColumn.FlatStyle = FlatStyle.Flat;
            this.makerColumn.DisplayStyleForCurrentCellOnly = true;
            this.makerColumn.MaxDropDownItems = 20;
            this.kits.Columns.Add(this.makerColumn);
            this.kits.Columns.Add(TextColumn("Price", 62, false));
            this.kits.Columns.Add(TextColumn("Front track", 74, false));
            this.kits.Columns.Add(TextColumn("Rear track", 74, false));
            this.kits.Columns.Add(TextColumn("Names", 54, true));
            this.kits.Columns[ColumnFront].ToolTipText = this.kits.Columns[ColumnRear].ToolTipText = "Distance between the outer faces of the tyres, in metres: a wider kit wants a larger one.";
            this.kits.Columns[ColumnRoom].ToolTipText = "How much of the room the game has for the names of the kit's parts is taken.";
            this.kits.CellValueChanged += this.KitChanged;
            this.kits.SelectionChanged += delegate
            {
                if (!this.filling)
                {
                    this.FillParts();
                }
            };

            Setup(this.parts);
            this.parts.SetBounds(12, 312, 760, 348);
            this.parts.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            this.parts.Columns.Add(TextColumn("Part of the car", 180, true));
            DataGridViewComboBoxColumn state = new DataGridViewComboBoxColumn();
            state.HeaderText = "With this kit";
            state.Width = 130;
            state.FlatStyle = FlatStyle.Flat;
            state.Items.AddRange(States);
            this.parts.Columns.Add(state);
            this.parts.Columns.Add(TextColumn("What is seen", 200, true));
            this.parts.Columns[2].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            this.parts.CurrentCellDirtyStateChanged += delegate
            {
                if (this.parts.IsCurrentCellDirty)
                {
                    this.parts.CommitEdit(DataGridViewDataErrorContexts.Commit);
                }
            };
            this.parts.CellValueChanged += this.StateChanged;
            this.parts.SelectionChanged += delegate
            {
                if (!this.filling)
                {
                    this.EnableButtons();
                    this.ShowPreview();
                }
            };

            this.preview.SetBounds(782, 114, 446, 546);
            this.preview.Anchor = AnchorStyles.Top | AnchorStyles.Right | AnchorStyles.Bottom;
            this.status.SetBounds(12, 670, 1216, 20);
            this.status.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            this.status.AutoEllipsis = true;

            this.Controls.AddRange(new Control[] { head, openLabel, this.installed, nameLabel, this.name, this.uninstall, this.car, this.carName, this.empty, this.remove, this.import, this.export, this.build,
                this.kits, this.parts, this.preview, this.status });
            ForzaTheme.Apply(this);
            ForzaTheme.StyleGrid(this.kits);
            ForzaTheme.StyleGrid(this.parts);
            this.FillInstalled(null);
            this.SetProject(null, DefaultName);
            this.status.Text = (pack.Content == null) ? "The Xenia folder is not set (Tools > Settings > Folders): the pack cannot be built."
                : "Choose Car... starts a pack" + (pack.TitleUpdate ? "; the title update's database is used." : ".");
            this.FormClosing += delegate(object sender, FormClosingEventArgs e) { e.Cancel = !this.MayDiscard(); };
        }

        private static Label Caption(string text, int x, int width)
        {
            Label label = new Label();
            label.Text = text;
            label.SetBounds(x, 42, width, 20);
            return label;
        }

        private static void Button(Button button, string text, int x, int width, EventHandler click)
        {
            button.Text = text;
            button.SetBounds(x, 74, width, 30);
            button.Click += click;
        }

        private static void Setup(DataGridView grid)
        {
            grid.AllowUserToAddRows = false;
            grid.AllowUserToDeleteRows = false;
            grid.AllowUserToResizeRows = false;
            grid.RowHeadersVisible = false;
            grid.AutoGenerateColumns = false;
            grid.MultiSelect = false;
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            grid.EditMode = DataGridViewEditMode.EditOnEnter;
            grid.DataError += delegate(object sender, DataGridViewDataErrorEventArgs e) { e.ThrowException = false; };
        }

        private static DataGridViewTextBoxColumn TextColumn(string title, int width, bool readOnly)
        {
            DataGridViewTextBoxColumn column = new DataGridViewTextBoxColumn();
            column.HeaderText = title;
            column.Width = width;
            column.ReadOnly = readOnly;
            column.SortMode = DataGridViewColumnSortMode.NotSortable;
            return column;
        }

        private static string Metres(double value)
        {
            return value.ToString("0.0###", CultureInfo.InvariantCulture);
        }

        private bool MayDiscard()
        {
            return !this.changed || MessageBox.Show(this, "The changes to this pack are not built yet. Drop them?", this.Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
        }

        private void FillInstalled(string selected)
        {
            this.filling = true;
            this.installed.Items.Clear();
            this.installed.Items.Add(NewPack);
            foreach (string one in this.pack.Installed().Keys)
            {
                this.installed.Items.Add(one);
            }
            this.installed.SelectedItem = selected ?? NewPack;
            this.opened = this.installed.SelectedIndex;
            this.filling = false;
        }

        private void BackToOpened()
        {
            this.filling = true;
            this.installed.SelectedIndex = this.opened;
            this.filling = false;
        }

        private void OpenInstalled()
        {
            if (this.filling || this.installed.SelectedIndex == this.opened)
            {
                return;
            }
            string picked = (string) this.installed.SelectedItem;
            this.EndEdits();
            if (!this.MayDiscard())
            {
                this.BackToOpened();
                return;
            }
            this.Run("Open", delegate
            {
                string file;
                BodyKitPack.Project loaded = (picked != NewPack && this.pack.Installed().TryGetValue(picked, out file)) ? this.pack.Load(file) : null;
                this.opened = this.installed.SelectedIndex;
                this.SetProject(loaded, (loaded == null) ? DefaultName : picked);
                this.status.Text = (loaded == null) ? "New pack." : picked + ": " + loaded.Kits.Count + " kits for " + loaded.Media + ".";
            });
            if (this.installed.SelectedIndex != this.opened)
            {
                this.BackToOpened();        // not opened (the error was shown)
            }
        }

        private void SetProject(BodyKitPack.Project next, string title)
        {
            this.project = next;
            this.shownModel = null;
            this.filling = true;
            this.name.Text = title;
            this.filling = false;
            this.changed = false;
            this.carName.Text = (next == null) ? "no car yet" : next.Media + "  (stock track " + Metres(next.Front) + " / " + Metres(next.Rear) + " m)";
            this.FillKits(0);
        }

        private BodyKitPack.Kit Kit
        {
            get { return (this.kits.SelectedRows.Count > 0) ? this.kits.SelectedRows[0].Tag as BodyKitPack.Kit : null; }
        }

        // The part of the kit on the selected row, or null when the row shows the car's own.
        private string KitPart
        {
            get
            {
                BodyKitPack.Kit kit = this.Kit;
                if (kit == null || this.parts.SelectedRows.Count == 0)
                {
                    return null;
                }
                object tag = this.parts.SelectedRows[0].Tag;
                BodyKitPack.Piece piece = tag as BodyKitPack.Piece;
                return (piece != null) ? BodyKitPack.Shown(kit, piece) : tag as string;
            }
        }

        private void FillKits(int select)
        {
            this.filling = true;
            this.kits.Rows.Clear();
            this.makers = this.pack.Makers(this.knownMakers, this.project);
            this.makerColumn.Items.Clear();
            foreach (KeyValuePair<long, string> maker in this.makers)
            {
                this.makerColumn.Items.Add(maker.Value);
            }
            if (this.project != null)
            {
                foreach (BodyKitPack.Kit kit in this.project.Kits)
                {
                    int at = this.kits.Rows.Add(kit.Name.Value, kit.Description.Value, this.makers.Find(delegate(KeyValuePair<long, string> m) { return m.Key == kit.Maker; }).Value,
                        kit.Price.ToString(CultureInfo.InvariantCulture), Metres(kit.Front), Metres(kit.Rear), BodyKitPack.Room(kit) + "%");
                    this.kits.Rows[at].Tag = kit;
                }
                if (select >= 0 && select < this.kits.Rows.Count)
                {
                    this.kits.ClearSelection();
                    this.kits.CurrentCell = this.kits.Rows[select].Cells[0];
                    this.kits.Rows[select].Selected = true;
                }
            }
            this.filling = false;
            this.FillParts();
        }

        private void FillParts()
        {
            BodyKitPack.Kit kit = this.Kit;
            this.filling = true;
            int first = this.parts.FirstDisplayedScrollingRowIndex, selected = (this.parts.SelectedRows.Count > 0) ? this.parts.SelectedRows[0].Index : 0;
            this.parts.Rows.Clear();
            if (kit != null)
            {
                foreach (BodyKitPack.Piece piece in this.project.Pieces)
                {
                    int at = this.parts.Rows.Add(piece.Stock ? piece.Name : piece.Base + "  (none on the stock car)", States[(int) BodyKitPack.StateOf(kit, piece)], this.SeenText(kit, piece));
                    this.parts.Rows[at].Tag = piece;
                }
                foreach (string extra in BodyKitPack.Extra(this.project, kit))
                {
                    int at = this.parts.Rows.Add("(more, by the kit)", States[(int) BodyKitPack.State.Kit], this.PartText(extra));
                    this.parts.Rows[at].Tag = extra;
                    this.parts.Rows[at].Cells[1].ReadOnly = true;
                }
                selected = Math.Min(selected, this.parts.Rows.Count - 1);
                this.parts.ClearSelection();
                this.parts.CurrentCell = this.parts.Rows[selected].Cells[0];
                this.parts.Rows[selected].Selected = true;
                if (first >= 0 && first < this.parts.Rows.Count)
                {
                    this.parts.FirstDisplayedScrollingRowIndex = first;
                }
            }
            this.filling = false;
            this.EnableButtons();
            this.ShowPreview();
        }

        private string SeenText(BodyKitPack.Kit kit, BodyKitPack.Piece piece)
        {
            switch (BodyKitPack.StateOf(kit, piece))
            {
                case BodyKitPack.State.Kit: return this.PartText(BodyKitPack.Shown(kit, piece));
                case BodyKitPack.State.Hidden: return "nothing";
                default: return piece.Stock ? "the car's own" : "nothing";
            }
        }

        private string PartText(string part)
        {
            return part + (this.project.Empty.Contains(part) ? "  (a copy of the car's own: Import Model...)" : "");
        }

        private void EnableButtons()
        {
            bool any = this.project != null && this.project.Kits.Count > 0;
            this.empty.Enabled = this.project != null;
            this.remove.Enabled = this.Kit != null;
            this.import.Enabled = this.export.Enabled = this.KitPart != null;
            this.build.Enabled = any && this.pack.Content != null;
            this.uninstall.Enabled = this.installed.SelectedIndex > 0;
        }

        private void ShowPreview()
        {
            this.preview.Visible = this.project != null;
            if (this.project == null)
            {
                return;
            }
            byte[] model = PreviewModel(this.project.Models);
            byte[] cockpit;
            this.project.Models.TryGetValue("_cockpit", out cockpit);
            if (this.shownModel != model || this.shownCockpit != cockpit)
            {
                LoadPreview(this.preview, this.project, this.project.Models, ShaderTextures.For(this.pack.Root), null);
                this.shownModel = model;
                this.shownCockpit = cockpit;
            }
            this.preview.ShowOnly(BodyKitPack.Seen(this.project, this.Kit), this.KitPart);
        }

        // The close-up model, the one the player looks at in the garage; the main one for a car without it.
        private static byte[] PreviewModel(Dictionary<string, byte[]> models)
        {
            return models.ContainsKey("_lod0") ? models["_lod0"] : models[""];
        }

        // With the car's atlas on what is not painted; 'plan': the pictures an import is about to put in it.
        internal static void LoadPreview(PartPreviewControl preview, BodyKitPack.Project project, Dictionary<string, byte[]> models, ShaderTextures table, KitAtlas.Plan plan)
        {
            byte[] model = PreviewModel(models), atlas = KitAtlas.Current(project, "nodamage_lod0.xds") ?? KitAtlas.Current(project, "nodamage.xds");
            Bitmap picture = null;
            if (atlas != null)
            {
                picture = new XdsTexture(atlas).GetLevelBitmap(0);
                if (plan != null)
                {
                    KitAtlas.Paint(picture, plan);
                }
            }
            ShaderSettings settings = null;
            try
            {
                settings = (project.Settings == null) ? null : ShaderSettings.Parse(project.Settings);
            }
            catch (Exception)
            {
                // the materials' default look
            }
            preview.LoadModel(project.Media + (models.ContainsKey("_lod0") ? "_lod0" : "") + ".carbin", model, delegate(string technique) { return ArchiveEditorForm.ShaderValues(settings, technique); },
                delegate(string material, bool lod0)
                {
                    return (picture != null && !material.StartsWith("body", StringComparison.OrdinalIgnoreCase)
                        && KitAtlas.Shows(table, material)) ? picture : null;
                }, project.Media + "_cockpit.carbin", (models.ContainsKey("_lod0") && models.ContainsKey("_cockpit")) ? models["_cockpit"] : null);
        }

        private void KitChanged(object sender, DataGridViewCellEventArgs e)
        {
            if (this.filling || e.RowIndex < 0)
            {
                return;
            }
            DataGridViewRow row = this.kits.Rows[e.RowIndex];
            BodyKitPack.Kit kit = (BodyKitPack.Kit) row.Tag;
            string value = (Convert.ToString(row.Cells[e.ColumnIndex].Value, CultureInfo.CurrentCulture) ?? "").Trim();
            string back = null;
            switch (e.ColumnIndex)
            {
                case ColumnName:
                    kit.Name.Value = value;
                    kit.Name.Other = null;
                    break;
                case ColumnText:
                    kit.Description.Value = value;
                    kit.Description.Other = null;
                    break;
                case ColumnMaker:
                    int at = this.makers.FindIndex(delegate(KeyValuePair<long, string> m) { return m.Value == value; });
                    kit.Maker = (at >= 0) ? this.makers[at].Key : kit.Maker;
                    break;
                case ColumnPrice:
                    long price;
                    if (long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out price) && price > 0 && price <= 9999999)
                    {
                        kit.Price = price;
                    }
                    else
                    {
                        back = kit.Price.ToString(CultureInfo.InvariantCulture);
                        this.status.Text = "The price is a whole number from 1 to 9999999.";
                    }
                    break;
                case ColumnFront:
                case ColumnRear:
                    double metres;
                    if (double.TryParse(value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out metres) && metres >= 1 && metres <= 3)
                    {
                        kit.Front = (e.ColumnIndex == ColumnFront) ? metres : kit.Front;
                        kit.Rear = (e.ColumnIndex == ColumnRear) ? metres : kit.Rear;
                        back = Metres(metres);
                    }
                    else
                    {
                        back = Metres((e.ColumnIndex == ColumnFront) ? kit.Front : kit.Rear);
                        this.status.Text = "The track is in metres, from 1 to 3.";
                    }
                    break;
            }
            if (back != null)
            {
                this.filling = true;
                row.Cells[e.ColumnIndex].Value = back;
                this.filling = false;
            }
            this.changed = true;
        }

        private void StateChanged(object sender, DataGridViewCellEventArgs e)
        {
            BodyKitPack.Kit kit = this.Kit;
            if (this.filling || e.RowIndex < 0 || e.ColumnIndex != 1 || kit == null)
            {
                return;
            }
            DataGridViewRow row = this.parts.Rows[e.RowIndex];
            BodyKitPack.Piece piece = row.Tag as BodyKitPack.Piece;
            int state = Array.IndexOf(States, row.Cells[1].Value as string);
            if (piece == null || state < 0)
            {
                return;
            }
            this.Run("Part", delegate { this.pack.SetState(this.project, kit, piece, (BodyKitPack.State) state); });
            this.changed = true;
            this.filling = true;
            row.Cells[1].Value = States[(int) BodyKitPack.StateOf(kit, piece)];
            row.Cells[2].Value = this.SeenText(kit, piece);
            this.kits.SelectedRows[0].Cells[ColumnRoom].Value = BodyKitPack.Room(kit) + "%";
            this.filling = false;
            this.EnableButtons();
            this.ShowPreview();
        }

        private void ChooseCar()
        {
            this.EndEdits();
            if (!this.MayDiscard())
            {
                return;
            }
            string media = null;
            this.Run("Choose Car", delegate
            {
                this.status.Text = "Reading the cars of the game and of the installed packages...";
                this.status.Refresh();
                using (KitCarForm form = new KitCarForm(this.cars()))
                {
                    this.Cursor = Cursors.Default;
                    media = (form.ShowDialog(this) == DialogResult.OK) ? form.Media : null;
                }
                this.status.Text = "";
                if (media == null)
                {
                    return;
                }
                this.Cursor = Cursors.WaitCursor;
                BodyKitPack.Project next = this.pack.Start(media);
                string rival = this.pack.Rival(next);
                if (rival != null)
                {
                    MessageBox.Show(this, "\"" + rival + "\" is installed and changes this car. The game shows only one package per car: open it above if it is a kit pack, or uninstall it before you build this one.",
                        this.Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                this.opened = 0;
                this.BackToOpened();
                this.SetProject(next, DefaultName + " " + media);
                this.status.Text = (next.OnModPack ? "Made on the mod pack installed for this car: this pack takes its place, with all it holds. " : "") + "Empty Kit... makes a kit from copies of the car's own parts.";
            });
        }

        private void AddEmpty()
        {
            this.EndEdits();
            using (NewKitForm form = new NewKitForm(this.project, this.makers))
            {
                if (form.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }
                this.Run("Empty Kit", delegate
                {
                    this.pack.AddEmpty(this.project, form.KitName, form.Maker, form.Pieces, form.Sign);
                    this.changed = true;
                    this.FillKits(this.project.Kits.Count - 1);
                    this.status.Text = form.KitName + " added. Select a part and press Import Model... to put yours in it; Export Part... gives you the car's own to work on.";
                });
            }
        }

        private void RemoveKit()
        {
            this.EndEdits();
            BodyKitPack.Kit kit = this.Kit;
            if (kit.Body > 0 && MessageBox.Show(this, "Remove " + kit.Name.Value + "?\r\n\r\nIf a car in your garage wears it, take it off in the game first: the savegame would name a kit the game no longer has.",
                this.Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            {
                return;
            }
            this.project.Kits.Remove(kit);
            this.changed = true;
            this.FillKits(0);
        }

        private void ImportModel()
        {
            this.EndEdits();
            string part = this.KitPart;
            using (KitModelForm form = new KitModelForm(this.project, this.Kit, part, this.pack.Root))
            {
                if (form.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }
                foreach (KeyValuePair<string, byte[]> model in form.Made)
                {
                    this.project.Models[model.Key] = model.Value;
                }
                foreach (KeyValuePair<string, byte[]> picture in form.Pictures)
                {
                    this.project.Others[picture.Key] = picture.Value;
                }
            }
            this.project.Empty.Remove(part);
            this.changed = true;
            this.FillParts();
            this.status.Text = "Your model is in " + part + ".";
        }

        private void ExportPart()
        {
            string part = this.KitPart;
            using (SaveFileDialog dialog = new SaveFileDialog())
            {
                dialog.Title = "Export the part";
                dialog.Filter = "Wavefront OBJ|*.obj";
                dialog.FileName = this.project.Media + "_" + part + ".obj";
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    this.Run("Export Part", delegate
                    {
                        ObjMesh mesh = BodyKitPack.Shape(this.project, part);
                        if (mesh == null)
                        {
                            throw new InvalidOperationException(part + " has nothing to export.");
                        }
                        mesh.Save(dialog.FileName, part, this.project.Media + ", metres, at its place on the car", null);
                        this.status.Text = "Written at its place on the car, in metres: " + dialog.FileName;
                    });
                }
            }
        }

        private void Build()
        {
            this.EndEdits();
            string title = this.name.Text.Trim(), problem = null, current = (string) this.installed.SelectedItem;
            this.Run("Build DLC Package", delegate { this.pack.Refresh(); problem = this.pack.Problem(title, this.project); });
            if (problem != null)
            {
                MessageBox.Show(this, problem, this.Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string other;
            if (this.pack.Installed().TryGetValue(title, out other) && !string.Equals(other, this.project.File, StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, "A kit pack called " + title + " is installed. Open it to change it, or give this one another name.", this.Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            List<string> waiting = new List<string>();
            foreach (BodyKitPack.Kit kit in this.project.Kits)
            {
                waiting.AddRange(kit.Show.FindAll(delegate(string part) { return this.project.Empty.Contains(part); }));
            }
            if (waiting.Count > 0 && MessageBox.Show(this, "These parts are still copies of the car's own, without a model of yours:\r\n\r\n" + string.Join(", ", waiting.ToArray()) + "\r\n\r\nBuild anyway, to see the kit in the game?",
                this.Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }
            if (this.project.File != null && System.IO.Directory.Exists(this.project.File)
                && MessageBox.Show(this, current + " was installed by hand, as a folder. Build writes it as one file and deletes the folder:\r\n\r\n" + this.project.File + "\r\n\r\nKeep a copy of it if you want to go back. Go on?",
                    this.Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            {
                return;
            }
            if (this.project.OnModPack && ModPack.Find(this.pack.Content, this.project.Media) != null
                && MessageBox.Show(this, "This car has a mod pack. The game shows only one package per car, so the kit pack takes its place, with the mod pack's files and rows in it. The mod pack is kept inside: Uninstall puts it back as it was.\r\n\r\n"
                    + "To change the car itself later: Uninstall here, change and Save the car, then make the kits again on the new mod pack.\r\n\r\nGo on?", this.Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }
            if (!XeniaGuard.Confirm(this, this.Text, "the DLC packages"))
            {
                return;
            }
            this.Run("Build DLC Package", delegate
            {
                this.status.Text = "Building...";
                this.status.Refresh();
                string file = this.pack.Build(title, this.project, new StringBuilder());
                this.changed = false;
                this.FillInstalled(title);
                this.EnableButtons();
                this.status.Text = "Installed: " + file;
                MessageBox.Show(this, title + " is installed in Xenia: " + this.project.Kits.Count + " kits for " + this.project.Media + ", in the upgrade shop under Conversion > Body Kit.\r\n\r\n"
                    + "To remove it: Open it here and press Uninstall. Take the kits off your cars first.", this.Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            });
        }

        private void Uninstall()
        {
            string title = (string) this.installed.SelectedItem, file;
            if (!this.pack.Installed().TryGetValue(title, out file)
                || MessageBox.Show(this, "Uninstall " + title + "?\r\n\r\n" + file + "\r\n\r\nTake its kits off the cars in your garage first: their savegame would name a kit the game no longer has.",
                    this.Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes
                || !XeniaGuard.Confirm(this, this.Text, "the DLC packages"))
            {
                return;
            }
            this.Run("Uninstall", delegate
            {
                string back = BodyKitPack.Uninstall(file);
                this.pack.Refresh();
                this.FillInstalled(null);
                this.SetProject(null, DefaultName);
                this.status.Text = title + " is uninstalled." + ((back == null) ? "" : " The mod pack it was made on is back: " + System.IO.Path.GetFileName(back) + ".");
            });
        }

        private void EndEdits()
        {
            this.kits.EndEdit();
            this.parts.EndEdit();
        }

        private void Run(string what, MethodInvoker work)
        {
            this.Cursor = Cursors.WaitCursor;
            try
            {
                work();
            }
            catch (Exception e)
            {
                this.status.Text = what + " failed.";
                MessageBox.Show(this, e.Message, what, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                this.Cursor = Cursors.Default;
            }
        }
    }

    // Choose Car...: the cars whose models are at hand.
    internal sealed class KitCarForm : Form
    {
        private readonly TextBox filter = new TextBox();
        private readonly ListView list = new ListView();
        private readonly Button ok = new Button();
        private readonly List<ListViewItem> all = new List<ListViewItem>();

        public string Media
        {
            get { return (this.list.SelectedItems.Count > 0) ? (string) this.list.SelectedItems[0].Tag : null; }
        }

        public KitCarForm(List<SaveCatalog.Entry> cars)
        {
            this.AutoScaleMode = AutoScaleMode.None;
            this.Text = "Choose the Car";
            this.ClientSize = new Size(720, 520);
            this.MinimumSize = new Size(520, 360);
            this.ShowInTaskbar = false;
            this.MinimizeBox = false;
            this.StartPosition = FormStartPosition.CenterParent;
            Label label = new Label();
            label.Text = "Search:";
            label.SetBounds(12, 16, 54, 20);
            this.filter.SetBounds(68, 12, 320, 24);
            this.filter.TextChanged += delegate { this.Fill(); };
            this.list.SetBounds(12, 46, 696, 424);
            this.list.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            this.list.View = View.Details;
            this.list.FullRowSelect = true;
            this.list.HideSelection = false;
            this.list.MultiSelect = false;
            this.list.Columns.Add("Car", 340);
            this.list.Columns.Add("File", 190);
            this.list.Columns.Add("From", 140);
            this.list.SelectedIndexChanged += delegate { this.ok.Enabled = this.Media != null; };
            this.list.DoubleClick += delegate { this.ok.PerformClick(); };
            this.ok.Text = "OK";
            this.ok.Enabled = false;
            this.ok.DialogResult = DialogResult.OK;
            this.ok.SetBounds(488, 480, 106, 30);
            Button cancel = new Button();
            cancel.Text = "Cancel";
            cancel.DialogResult = DialogResult.Cancel;
            cancel.SetBounds(602, 480, 106, 30);
            this.ok.Anchor = cancel.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            this.AcceptButton = this.ok;
            this.CancelButton = cancel;
            this.Controls.AddRange(new Control[] { label, this.filter, this.list, this.ok, cancel });
            foreach (SaveCatalog.Entry car in cars)
            {
                ListViewItem item = new ListViewItem(car.Name);
                item.SubItems.Add(car.Media);
                item.SubItems.Add(car.Origin);
                item.Tag = car.Media;
                this.all.Add(item);
            }
            this.all.Sort(delegate(ListViewItem a, ListViewItem b) { return string.Compare(a.Text, b.Text, StringComparison.CurrentCultureIgnoreCase); });
            ForzaTheme.Apply(this);
            this.Fill();
        }

        private void Fill()
        {
            string wanted = this.filter.Text.Trim();
            this.list.BeginUpdate();
            this.list.Items.Clear();
            this.list.Items.AddRange(this.all.FindAll(delegate(ListViewItem item)
            {
                return wanted.Length == 0 || item.Text.IndexOf(wanted, StringComparison.CurrentCultureIgnoreCase) >= 0 || item.SubItems[1].Text.IndexOf(wanted, StringComparison.OrdinalIgnoreCase) >= 0;
            }).ToArray());
            this.list.EndUpdate();
            this.ok.Enabled = this.Media != null;
        }
    }

    // Empty Kit...: the name, the maker and the parts the kit has of its own.
    internal sealed class NewKitForm : Form
    {
        private readonly TextBox name = new TextBox();
        private readonly ComboBox maker = new ComboBox();
        private readonly CheckedListBox list = new CheckedListBox();
        private readonly CheckBox sign = new CheckBox();
        private readonly Button create = new Button();
        private readonly List<BodyKitPack.Piece> pieces;
        private readonly List<KeyValuePair<long, string>> makers;

        public string KitName
        {
            get { return this.name.Text.Trim(); }
        }

        public long Maker
        {
            get { return this.makers[this.maker.SelectedIndex].Key; }
        }

        public bool Sign
        {
            get { return this.sign.Checked; }
        }

        public List<BodyKitPack.Piece> Pieces
        {
            get
            {
                List<BodyKitPack.Piece> ticked = new List<BodyKitPack.Piece>();
                foreach (int index in this.list.CheckedIndices)
                {
                    ticked.Add(this.pieces[index]);
                }
                return ticked;
            }
        }

        public NewKitForm(BodyKitPack.Project project, List<KeyValuePair<long, string>> makers)
        {
            this.pieces = project.Pieces;
            this.makers = makers;
            this.AutoScaleMode = AutoScaleMode.None;
            this.Text = "Empty Kit: " + project.Media;
            this.ClientSize = new Size(460, 520);
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.ShowInTaskbar = false;
            this.StartPosition = FormStartPosition.CenterParent;
            Label nameLabel = new Label();
            nameLabel.Text = "Name:";
            nameLabel.SetBounds(12, 18, 60, 20);
            this.name.SetBounds(76, 14, 372, 24);
            this.name.MaxLength = 40;
            Label makerLabel = new Label();
            makerLabel.Text = "Maker:";
            makerLabel.SetBounds(12, 52, 60, 20);
            this.maker.DropDownStyle = ComboBoxStyle.DropDownList;
            this.maker.SetBounds(76, 48, 372, 24);
            foreach (KeyValuePair<long, string> one in makers)
            {
                this.maker.Items.Add(one.Value);
            }
            this.maker.SelectedIndex = (makers.Count > 0) ? 0 : -1;
            Label about = new Label();
            about.Text = "Parts the kit has of its own. Each starts as a copy of the car's; the others stay the car's. You can change this later.";
            about.SetBounds(12, 82, 436, 36);
            this.list.SetBounds(12, 122, 436, 312);
            this.list.CheckOnClick = true;
            this.list.IntegralHeight = false;
            foreach (BodyKitPack.Piece piece in this.pieces)
            {
                this.list.Items.Add(piece.Stock ? piece.Name : piece.Base + "  (from " + piece.Name + ", a part of the shop)", BodyKitPack.Usual(piece));
            }
            this.sign.Text = "Write IMPORT ME on the panels until your models are in";
            this.sign.Checked = true;
            this.sign.SetBounds(12, 442, 436, 24);
            this.create.Text = "Create";
            this.create.Enabled = false;
            this.create.DialogResult = DialogResult.OK;
            this.create.SetBounds(228, 478, 106, 30);
            Button cancel = new Button();
            cancel.Text = "Cancel";
            cancel.DialogResult = DialogResult.Cancel;
            cancel.SetBounds(342, 478, 106, 30);
            this.name.TextChanged += delegate { this.Check(0); };
            this.list.ItemCheck += delegate(object sender, ItemCheckEventArgs e) { this.Check((e.NewValue == CheckState.Checked ? 1 : 0) - (e.CurrentValue == CheckState.Checked ? 1 : 0)); };
            this.AcceptButton = this.create;
            this.CancelButton = cancel;
            this.Controls.AddRange(new Control[] { nameLabel, this.name, makerLabel, this.maker, about, this.list, this.sign, this.create, cancel });
            ForzaTheme.Apply(this);
        }

        // more: the tick being changed, not counted yet
        private void Check(int more)
        {
            this.create.Enabled = this.KitName.Length > 0 && !this.KitName.StartsWith("_&", StringComparison.Ordinal) && this.maker.SelectedIndex >= 0 && this.list.CheckedIndices.Count + more > 0;
        }
    }
}
