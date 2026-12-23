using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Text;
using System.Windows.Forms;

namespace ForzaStudio
{
    // Cars > Rim pack for (user 2026-12-16): the rims of a pack of one game in a list (icon, name, maker, price), taken from the
    // cars of any game. Build DLC Package writes them into Xenia's content folder (RimPack); an installed pack is opened again from the
    // list on top. The rims are made scalable by RimPack.
    internal sealed class RimPackForm : Form
    {
        private const string NewPack = "(new pack)";
        private const int ColumnIcon = 0, ColumnName = 1, ColumnMaker = 2, ColumnPrice = 3, ColumnSource = 4;

        private readonly RimPack pack;
        private readonly List<RimPack.Rim> rims = new List<RimPack.Rim>();
        private readonly ComboBox installed = new ComboBox();
        private readonly TextBox name = new TextBox();
        private readonly DataGridView grid = new DataGridView();
        private readonly Button add = new Button();
        private readonly Button empty = new Button();
        private readonly Button import = new Button();
        private readonly Button export = new Button();
        private readonly Button remove = new Button();
        private readonly Button newMaker = new Button();
        private readonly Button editMaker = new Button();
        private readonly Button changeIcon = new Button();
        private readonly Button modelIcon = new Button();
        private readonly DataGridViewComboBoxColumn makers = new DataGridViewComboBoxColumn();
        private readonly Button uninstall = new Button();
        private readonly Button build = new Button();
        private readonly Label status = new Label();
        private readonly RimPreviewControl preview = new RimPreviewControl();
        private bool filling;
        private bool changed;

        public RimPackForm(RimPack pack)
        {
            this.pack = pack;
            this.AutoScaleMode = AutoScaleMode.None;
            this.Text = "Rim Pack (" + RimPack.Tag(pack.Game) + ")";
            this.ClientSize = new Size(1180, 640);
            this.MinimumSize = new Size(1196, 520);
            this.ShowInTaskbar = false;
            this.StartPosition = FormStartPosition.CenterParent;

            Label head = new Label();
            head.Text = "Rims added to the upgrade shop, for every car. The shop groups them by maker. The game's own files are not changed.";
            head.SetBounds(12, 10, 1156, 20);

            Label installedLabel = new Label();
            installedLabel.Text = "Open:";
            installedLabel.SetBounds(12, 42, 46, 20);
            this.installed.DropDownStyle = ComboBoxStyle.DropDownList;
            this.installed.SetBounds(60, 38, 260, 24);
            this.installed.SelectedIndexChanged += delegate { this.OpenInstalled(); };
            Label nameLabel = new Label();
            nameLabel.Text = "Pack name:";
            nameLabel.SetBounds(344, 42, 76, 20);
            this.name.SetBounds(422, 38, 300, 24);
            this.name.MaxLength = 60;
            this.name.TextChanged += delegate { this.changed |= !this.filling; };

            Button(this.add, "Add From Cars...", 12, 122, delegate { this.AddFromCars(); });
            Button(this.empty, "Empty Rim...", 138, 96, delegate { this.AddEmpty(); });
            Button(this.import, "Import Model...", 238, 112, delegate { this.ImportModel(); });
            Button(this.export, "Export Model...", 354, 112, delegate { this.ExportModel(); });
            Button(this.remove, "Remove", 470, 74, delegate { this.RemoveSelected(); });
            Button(this.newMaker, "New Maker...", 560, 98, delegate { this.NewMaker(); });
            Button(this.editMaker, "Edit Maker...", 662, 98, delegate { this.EditMaker(); });
            Button(this.changeIcon, "Change Icon...", 776, 106, delegate { this.ChangeIcon(); });
            Button(this.modelIcon, "Icon From Model", 886, 118, delegate { this.IconFromModel(); });
            Button(this.build, "Build DLC Package", 1018, 150, delegate { this.Build(); });
            this.build.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            Button(this.uninstall, "Uninstall...", 732, 100, delegate { this.Uninstall(); });
            this.uninstall.Top = 35;

            this.grid.SetBounds(12, 114, 776, 486);
            this.preview.SetBounds(798, 114, 370, 486);
            this.preview.Anchor = AnchorStyles.Top | AnchorStyles.Right | AnchorStyles.Bottom;
            this.grid.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            this.grid.AllowUserToAddRows = false;
            this.grid.AllowUserToDeleteRows = false;
            this.grid.AllowUserToResizeRows = false;
            this.grid.RowHeadersVisible = false;
            this.grid.AutoGenerateColumns = false;
            this.grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            this.grid.EditMode = DataGridViewEditMode.EditOnEnter;
            this.grid.RowTemplate.Height = 66;
            DataGridViewImageColumn icon = new DataGridViewImageColumn();
            icon.HeaderText = "Icon";
            icon.Width = 118;
            icon.ImageLayout = DataGridViewImageCellLayout.Zoom;
            icon.DefaultCellStyle.NullValue = null;
            this.grid.Columns.Add(icon);
            this.grid.Columns.Add(TextColumn("Name in the shop", 200, false));
            this.makers.HeaderText = "Maker";
            this.makers.Width = 180;
            this.makers.FlatStyle = FlatStyle.Flat;
            this.makers.DisplayStyleForCurrentCellOnly = true;
            this.makers.MaxDropDownItems = 20;
            this.FillMakers();
            this.grid.Columns.Add(this.makers);
            this.grid.Columns.Add(TextColumn("Price", 70, false));
            this.grid.Columns.Add(TextColumn("From", 180, true));
            this.grid.Columns[ColumnSource].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            this.grid.CellValueChanged += this.CellChanged;
            this.grid.SelectionChanged += delegate { this.EnableButtons(); this.ShowPreview(); };
            this.grid.DataError += delegate(object sender, DataGridViewDataErrorEventArgs e) { e.ThrowException = false; };

            this.status.SetBounds(12, 610, 1156, 20);
            this.status.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            this.status.AutoEllipsis = true;

            this.Controls.AddRange(new Control[] { head, installedLabel, this.installed, nameLabel, this.name, this.add, this.empty, this.import, this.export, this.remove, this.newMaker, this.editMaker, this.changeIcon, this.modelIcon, this.uninstall, this.build, this.grid, this.preview, this.status });
            ForzaTheme.Apply(this);
            ForzaTheme.StyleGrid(this.grid);
            this.FillInstalled(null);
            this.name.Text = "My Rims";
            this.changed = false;
            this.EnableButtons();
            this.status.Text = (pack.Content == null) ? "The Xenia folder is not set (Tools > Settings > Folders): the pack cannot be built." : "Add From Cars... picks rims of the games; Empty Rim... makes one for a model of yours.";
            this.FormClosing += delegate(object sender, FormClosingEventArgs e) { e.Cancel = !this.MayDiscard(); };
        }

        private static void Button(Button button, string text, int x, int width, EventHandler click)
        {
            button.Text = text;
            button.SetBounds(x, 74, width, 30);
            button.Click += click;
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

        private bool MayDiscard()
        {
            return !this.changed || MessageBox.Show(this, "The changes to this pack are not built yet. Drop them?", this.Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
        }

        private void FillInstalled(string selected)
        {
            this.filling = true;
            this.installed.Items.Clear();
            this.installed.Items.Add(NewPack);
            foreach (string one in RimPack.Installed(this.pack.Content).Keys)
            {
                this.installed.Items.Add(one);
            }
            this.installed.SelectedItem = selected ?? NewPack;
            this.opened = this.installed.SelectedIndex;
            this.filling = false;
        }

        private int opened;

        private void OpenInstalled()
        {
            if (this.filling)
            {
                return;
            }
            string picked = (string) this.installed.SelectedItem;
            this.grid.EndEdit();
            if (!this.MayDiscard())
            {
                this.filling = true;
                this.installed.SelectedIndex = this.opened;
                this.filling = false;
                return;
            }
            this.Run("Open", delegate
            {
                List<RimPack.Rim> loaded = new List<RimPack.Rim>();
                string file;
                if (picked != NewPack && RimPack.Installed(this.pack.Content).TryGetValue(picked, out file))
                {
                    loaded = this.pack.Load(file);
                }
                this.rims.Clear();
                this.rims.AddRange(loaded);
                this.filling = true;
                this.name.Text = (picked == NewPack) ? "My Rims" : picked;
                this.filling = false;
                this.opened = this.installed.SelectedIndex;
                this.changed = false;
                this.FillGrid();
                this.status.Text = (picked == NewPack) ? "New pack." : picked + ": " + loaded.Count + " rims.";
            });
            if (this.installed.SelectedIndex != this.opened)
            {
                this.filling = true;    // not opened (the error was shown): back to the pack in the list
                this.installed.SelectedIndex = this.opened;
                this.filling = false;
            }
        }

        private void FillGrid()
        {
            this.filling = true;
            foreach (DataGridViewRow row in this.grid.Rows)
            {
                Image image = row.Cells[ColumnIcon].Value as Image;
                if (image != null)
                {
                    image.Dispose();
                }
            }
            this.grid.Rows.Clear();
            this.FillMakers();
            foreach (RimPack.Rim rim in this.rims)
            {
                int at = this.grid.Rows.Add(RimIcon.Preview(rim.Icon), rim.Name, rim.Maker.Name, rim.Price.ToString(CultureInfo.InvariantCulture), this.Origin(rim));
                this.grid.Rows[at].Tag = rim;
            }
            this.filling = false;
            this.EnableButtons();
            this.ShowPreview();
        }

        private string Origin(RimPack.Rim rim)
        {
            return rim.Placeholder ? "(empty: Import Model...)" : (rim.From == ForzaGame.Unknown) ? "(your model)"
                : rim.Source + ((rim.From == this.pack.Game) ? "" : " (" + RimPack.Tag(rim.From) + ")");
        }

        private void AddEmpty()
        {
            this.grid.EndEdit();
            List<RimPack.Rim> selected = this.Selected();
            using (NewRimForm form = new NewRimForm(this.pack, (selected.Count > 0) ? selected[0].Maker : null))
            {
                if (form.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }
                this.Run("Empty Rim", delegate
                {
                    RimPack.Maker maker = this.pack.Makers.Find(delegate(RimPack.Maker m) { return m.Name == form.MakerName; });
                    this.rims.Add(this.pack.NewEmpty(form.RimName, maker, this.rims));
                    this.changed = true;
                    this.FillGrid();
                    this.SelectLast();
                    this.status.Text = form.RimName + " added. Import Model... puts your 3D model in it, now or after a look in the game.";
                });
            }
        }

        private void ImportModel()
        {
            this.grid.EndEdit();
            DataGridViewRow row = this.grid.SelectedRows[0];
            RimPack.Rim rim = (RimPack.Rim) row.Tag;
            using (RimModelForm form = new RimModelForm(this.pack, rim))
            {
                if (form.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }
            }
            this.filling = true;
            row.Cells[ColumnSource].Value = this.Origin(rim);
            this.filling = false;
            this.ShowIcons();
            this.ShowPreview();
            this.status.Text = "Your model is in " + rim.Name + ".";
        }

        private void ExportModel()
        {
            RimPack.Rim rim = this.Selected()[0];
            using (SaveFileDialog dialog = new SaveFileDialog())
            {
                dialog.Title = "Export the rim";
                dialog.Filter = "Wavefront OBJ|*.obj";
                dialog.FileName = rim.Media + ".obj";
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    this.Run("Export Model", delegate
                    {
                        this.pack.ExportModel(rim, dialog.FileName);
                        this.status.Text = "Written with the tyre (material tire, left out again by Import Model...): " + dialog.FileName;
                    });
                }
            }
        }

        private void SelectLast()
        {
            if (this.grid.Rows.Count > 0)
            {
                this.grid.ClearSelection();
                this.grid.FirstDisplayedScrollingRowIndex = this.grid.Rows.Count - 1;
                this.grid.Rows[this.grid.Rows.Count - 1].Selected = true;
            }
        }

        private void ShowPreview()
        {
            List<RimPack.Rim> selected = this.Selected();
            if (this.filling || selected.Count == 0)
            {
                if (this.rims.Count == 0)
                {
                    this.preview.ShowRim(null, null);
                }
                return;
            }
            RimPack.Rim rim = selected[selected.Count - 1];
            this.preview.ShowRim(this.pack.Wheels, delegate { return this.pack.Wheels.Open(rim.Media, rim.Files); });
        }

        private void FillMakers()
        {
            foreach (RimPack.Maker maker in this.pack.Makers)
            {
                if (!this.makers.Items.Contains(maker.Name))
                {
                    int at = 0;
                    while (at < this.makers.Items.Count && string.Compare((string) this.makers.Items[at], maker.Name, StringComparison.CurrentCultureIgnoreCase) < 0)
                    {
                        at++;
                    }
                    this.makers.Items.Insert(at, maker.Name);
                }
            }
        }

        private List<RimPack.Rim> Selected()
        {
            List<RimPack.Rim> selected = new List<RimPack.Rim>();
            foreach (DataGridViewRow row in this.grid.SelectedRows)
            {
                if (row.Tag != null)
                {
                    selected.Add((RimPack.Rim) row.Tag);
                }
            }
            return selected;
        }

        // Name and logo of a maker made by the user.
        private void EditMaker()
        {
            this.grid.EndEdit();
            RimPack.Maker maker = this.Selected()[0].Maker;
            using (NewMakerForm form = new NewMakerForm(this.pack, maker))
            {
                if (form.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }
            }
            this.changed = true;
            this.filling = true;
            this.grid.Rows.Clear();
            this.makers.Items.Clear();
            this.filling = false;
            this.FillGrid();
            this.status.Text = maker.Name + " changed. Build the pack, and any other pack with this maker, to see it in the game.";
        }

        private void ChangeIcon()
        {
            RimPack.Rim rim = this.Selected()[0];
            using (Image image = NewMakerForm.PickImage(this, "Shop icon of " + rim.Name, false))
            {
                if (image == null)
                {
                    return;
                }
                rim.Icon = MakerLogo.Icon(this.pack.Shop, image);
                rim.OwnIcon = true;
            }
            this.ShowIcons();
        }

        private void IconFromModel()
        {
            this.Run("Icon From Model", delegate
            {
                foreach (RimPack.Rim rim in this.Selected())
                {
                    if (rim.OwnIcon)
                    {
                        this.pack.DrawIcon(rim);
                    }
                }
            });
            this.ShowIcons();
        }

        // The selected rows' icons again.
        private void ShowIcons()
        {
            this.filling = true;
            foreach (DataGridViewRow row in this.grid.SelectedRows)
            {
                Image old = row.Cells[ColumnIcon].Value as Image;
                row.Cells[ColumnIcon].Value = RimIcon.Preview(((RimPack.Rim) row.Tag).Icon);
                if (old != null)
                {
                    old.Dispose();
                }
            }
            this.filling = false;
            this.changed = true;
            this.EnableButtons();
        }

        // The new maker goes into the list of makers and onto the selected rims.
        private void NewMaker()
        {
            this.grid.EndEdit();
            using (NewMakerForm form = new NewMakerForm(this.pack, null))
            {
                if (form.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }
                this.FillMakers();
                foreach (DataGridViewRow row in this.grid.SelectedRows)
                {
                    row.Cells[ColumnMaker].Value = form.Maker.Name;
                }
                this.status.Text = form.Maker.Name + " added to the makers" + ((this.grid.SelectedRows.Count > 0) ? " and given to " + this.grid.SelectedRows.Count + " selected rims." : ".");
                this.EnableButtons();
            }
        }

        private void EnableButtons()
        {
            this.remove.Enabled = this.grid.SelectedRows.Count > 0;
            List<RimPack.Rim> selected = this.Selected();
            this.editMaker.Enabled = selected.Count > 0 && selected.TrueForAll(delegate(RimPack.Rim rim) { return rim.Maker == selected[0].Maker && rim.Maker.OwnLogos != null; });
            this.changeIcon.Enabled = this.import.Enabled = this.export.Enabled = selected.Count == 1;
            this.modelIcon.Enabled = selected.Exists(delegate(RimPack.Rim rim) { return rim.OwnIcon; });
            this.uninstall.Enabled = (string) this.installed.SelectedItem != NewPack;
            this.build.Enabled = this.pack.Content != null && this.rims.Count > 0;
        }

        private void CellChanged(object sender, DataGridViewCellEventArgs e)
        {
            if (this.filling || e.RowIndex < 0)
            {
                return;
            }
            DataGridViewRow row = this.grid.Rows[e.RowIndex];
            RimPack.Rim rim = (RimPack.Rim) row.Tag;
            string value = (Convert.ToString(row.Cells[e.ColumnIndex].Value, CultureInfo.CurrentCulture) ?? "").Trim();
            if (e.ColumnIndex == ColumnName)
            {
                rim.Name = value;
            }
            else if (e.ColumnIndex == ColumnMaker)
            {
                rim.Maker = this.pack.Makers.Find(delegate(RimPack.Maker m) { return m.Name == value; }) ?? rim.Maker;
            }
            else if (e.ColumnIndex == ColumnPrice)
            {
                long price;
                if (long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out price) && price > 0 && price <= 9999999)
                {
                    rim.Price = price;
                }
                else
                {
                    this.filling = true;
                    row.Cells[ColumnPrice].Value = rim.Price.ToString(CultureInfo.InvariantCulture);
                    this.filling = false;
                    this.status.Text = "The price is a whole number from 1 to 9999999.";
                    return;
                }
            }
            this.changed = true;
        }

        private ForzaGame from = ForzaGame.Unknown;      // the game last picked in Add From Cars

        private void AddFromCars()
        {
            this.grid.EndEdit();
            List<RimPack.Stock> picked = null;
            this.Run("Add From Cars", delegate
            {
                this.status.Text = "Looking for the rims of the game and of the installed packages...";
                this.status.Refresh();
                Dictionary<string, bool> have = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
                foreach (RimPack.Rim rim in this.rims)
                {
                    have[RimPack.Tag(rim.From) + "|" + rim.Source] = true;
                }
                using (RimPickForm form = new RimPickForm(this.pack, have, this.from))
                {
                    this.Cursor = Cursors.Default;
                    if (form.ShowDialog(this) == DialogResult.OK)
                    {
                        picked = form.Picked;
                    }
                    this.from = form.Game;
                }
            });
            this.status.Text = "";
            if (picked == null || picked.Count == 0)
            {
                return;
            }
            List<string> failed = new List<string>();
            int added = 0;
            this.Run("Add From Cars", delegate
            {
                foreach (RimPack.Stock stock in picked)
                {
                    this.status.Text = string.Format("Adding {0} of {1}: {2}", added + failed.Count + 1, picked.Count, stock.Model);
                    this.status.Refresh();
                    try
                    {
                        this.rims.Add(this.pack.FromStock(stock, this.rims));
                        added++;
                    }
                    catch (Exception e)
                    {
                        failed.Add(stock.Media + ": " + e.Message);
                    }
                }
                this.changed |= added > 0;
                this.FillGrid();
                this.SelectLast();
            });
            this.status.Text = added + " rims added.";
            if (failed.Count > 0)
            {
                MessageBox.Show(this, "Not added:\r\n\r\n" + string.Join("\r\n", failed.ToArray()), this.Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void RemoveSelected()
        {
            foreach (DataGridViewRow row in this.grid.SelectedRows)
            {
                this.rims.Remove((RimPack.Rim) row.Tag);
            }
            this.changed = true;
            this.FillGrid();
        }

        private void Build()
        {
            this.grid.EndEdit();
            string title = this.name.Text.Trim();
            string problem = RimPack.Problem(title, this.rims);
            if (problem != null)
            {
                MessageBox.Show(this, problem, this.Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string current = (string) this.installed.SelectedItem;
            if (RimPack.Installed(this.pack.Content).ContainsKey(title) && !string.Equals(title, current, StringComparison.CurrentCultureIgnoreCase)
                && MessageBox.Show(this, "A rim pack called " + title + " is installed. Replace it with this one?", this.Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }
            // Another name = another pack: its rims need ids of their own (the opened pack stays installed).
            bool copy = current != NewPack && !string.Equals(title, current, StringComparison.CurrentCultureIgnoreCase);
            if (copy)
            {
                MessageBox.Show(this, "The opened pack is called " + current + ". To rename a pack, uninstall it first; two packs with the same rims are not built.",
                    this.Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string many = this.ManyOfOne();
            if (many != null && MessageBox.Show(this, many, this.Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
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
                StringBuilder report = new StringBuilder();
                string file = this.pack.Build(title, this.rims, report);
                this.changed = false;
                this.FillInstalled(title);
                this.status.Text = "Installed: " + file;
                MessageBox.Show(this, title + " is installed in Xenia: " + this.rims.Count + " rims in the shop, under Tires and Rims > Rim Style.\r\n\r\n"
                    + "To remove it: Open it here and press Uninstall. Put other rims on your cars first.", this.Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            });
        }

        // A maker with more rims than the game is known to take, or null.
        private string ManyOfOne()
        {
            Dictionary<RimPack.Maker, int> count = new Dictionary<RimPack.Maker, int>();
            foreach (RimPack.Rim rim in this.rims)
            {
                int n;
                count.TryGetValue(rim.Maker, out n);
                count[rim.Maker] = n + 1;
                if (n + 1 > this.pack.Shop.ManyRims)
                {
                    return rim.Maker.Name + " has more than " + this.pack.Shop.ManyRims + " rims in this pack. " + GameInfo.Name(this.pack.Game)
                        + " loads all the rims of a maker when it is opened, and was never seen with so many: it may run out of memory. Build it anyway?";
                }
            }
            return null;
        }

        // Deletes the opened pack from Xenia.
        private void Uninstall()
        {
            string title = (string) this.installed.SelectedItem, file;
            if (!RimPack.Installed(this.pack.Content).TryGetValue(title, out file)
                || MessageBox.Show(this, "Uninstall " + title + "?\r\n\r\nPut other rims on the cars that wear one of its rims first: their savegame would name a rim the game no longer has.",
                    this.Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes
                || !XeniaGuard.Confirm(this, this.Text, "the DLC packages"))
            {
                return;
            }
            this.Run("Uninstall", delegate
            {
                System.IO.File.Delete(file);
                this.changed = false;
                this.rims.Clear();
                this.FillInstalled(null);
                this.filling = true;
                this.name.Text = "My Rims";
                this.filling = false;
                this.FillGrid();
                this.status.Text = title + " is uninstalled.";
            });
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

    // Add From Cars...: the stock rims of a game, one line per rim with the cars that wear it. Ticks stay while the filter or the
    // game changes, so rims of several games can be added at once.
    internal sealed class RimPickForm : Form
    {
        private readonly TextBox filter = new TextBox();
        private readonly ListView list = new ListView();
        private readonly Button add = new Button();
        private readonly Label count = new Label();
        private readonly RimPreviewControl preview = new RimPreviewControl();
        private readonly ComboBox game = new ComboBox();
        private readonly RimPack pack;
        private readonly Dictionary<string, bool> have;
        private readonly List<ForzaGame> games = new List<ForzaGame>();
        private readonly Dictionary<ForzaGame, List<ListViewItem>> all = new Dictionary<ForzaGame, List<ListViewItem>>();
        private List<ListViewItem> items = new List<ListViewItem>();
        private bool filling;

        // The ticks are kept here, not read from the items: ListViewItem.Checked throws while the list is being filled.
        private readonly HashSet<RimPack.Stock> ticked = new HashSet<RimPack.Stock>();

        public List<RimPack.Stock> Picked
        {
            get
            {
                List<RimPack.Stock> picked = new List<RimPack.Stock>();
                foreach (List<ListViewItem> list in this.all.Values)
                {
                    foreach (ListViewItem item in list)
                    {
                        if (this.ticked.Contains((RimPack.Stock) item.Tag))
                        {
                            picked.Add((RimPack.Stock) item.Tag);
                        }
                    }
                }
                return picked;
            }
        }

        // The game shown.
        public ForzaGame Game
        {
            get { return this.games[this.game.SelectedIndex]; }
        }

        // have: the rims already in the pack ("<FM2>|<rim>", left out of the list). from: the game to show first.
        public RimPickForm(RimPack pack, Dictionary<string, bool> have, ForzaGame from)
        {
            this.pack = pack;
            this.have = have;
            this.AutoScaleMode = AutoScaleMode.None;
            this.Text = "Add Rims From Cars";
            this.ClientSize = new Size(1120, 560);
            this.MinimumSize = new Size(920, 460);
            this.ShowInTaskbar = false;
            this.MinimizeBox = false;
            this.StartPosition = FormStartPosition.CenterParent;

            Label label = new Label();
            label.Text = "Search:";
            label.SetBounds(12, 16, 54, 20);
            this.filter.SetBounds(68, 12, 320, 24);
            Label gameLabel = new Label();
            gameLabel.Text = "Cars of:";
            gameLabel.SetBounds(424, 16, 60, 20);
            this.game.DropDownStyle = ComboBoxStyle.DropDownList;
            this.game.SetBounds(486, 12, 262, 24);
            foreach (ForzaGame one in new ForzaGame[] { ForzaGame.Motorsport2, ForzaGame.Motorsport3, ForzaGame.Motorsport4, ForzaGame.Horizon1, ForzaGame.Horizon2 })
            {
                // only the games whose folder is set
                if (one == pack.Game || GameInfo.ConfiguredFolder(one) != null)
                {
                    this.games.Add(one);
                    this.game.Items.Add(GameInfo.Name(one));
                }
            }
            this.game.SelectedIndex = Math.Max(0, this.games.IndexOf(this.games.Contains(from) ? from : pack.Game));
            this.game.SelectedIndexChanged += delegate { this.ShowGame(); };
            this.filter.TextChanged += delegate { this.Fill(); };

            this.list.SetBounds(12, 46, 736, 464);
            this.list.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            this.list.View = View.Details;
            this.list.CheckBoxes = true;
            this.list.FullRowSelect = true;
            this.list.HideSelection = false;
            this.list.Columns.Add("Car", 380);
            this.list.Columns.Add("Rim", 190);
            this.list.Columns.Add("In", 140);
            this.list.ItemCheck += this.Tick;
            this.list.SelectedIndexChanged += delegate
            {
                if (this.filling || this.list.SelectedItems.Count == 0)
                {
                    return;
                }
                RimPack.Stock stock = (RimPack.Stock) this.list.SelectedItems[0].Tag;
                this.preview.ShowRim(stock.Source.Wheels, delegate { return stock.Source.Wheels.Open(stock.Media, stock.Source.WheelFiles(stock.Media)); });
            };
            this.preview.SetBounds(758, 46, 350, 464);
            this.preview.Anchor = AnchorStyles.Top | AnchorStyles.Right | AnchorStyles.Bottom;

            this.add.Text = "Add";
            this.add.SetBounds(888, 520, 106, 30);
            this.add.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            this.add.DialogResult = DialogResult.OK;
            Button cancel = new Button();
            cancel.Text = "Cancel";
            cancel.SetBounds(1002, 520, 106, 30);
            cancel.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            cancel.DialogResult = DialogResult.Cancel;
            this.CancelButton = cancel;
            this.count.SetBounds(12, 526, 480, 20);
            this.count.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;

            this.Controls.AddRange(new Control[] { label, this.filter, gameLabel, this.game, this.list, this.preview, this.count, this.add, cancel });
            ForzaTheme.Apply(this);
            this.ShowGame();
        }

        private int missing;

        // The rims of the game picked, read the first time.
        private void ShowGame()
        {
            this.Cursor = Cursors.WaitCursor;
            try
            {
                this.missing = 0;
                RimSource source = this.pack.Source(this.Game);
                if (!this.all.TryGetValue(this.Game, out this.items))
                {
                    this.items = new List<ListViewItem>();
                    foreach (RimPack.Stock stock in source.Stocks)
                    {
                        if (source.Where(stock) != null && !this.have.ContainsKey(RimPack.Tag(this.Game) + "|" + stock.Media))
                        {
                            ListViewItem item = new ListViewItem(stock.Cars);
                            item.SubItems.Add(stock.Media);
                            item.SubItems.Add(source.Where(stock));
                            item.Tag = stock;
                            this.items.Add(item);
                        }
                    }
                    this.all[this.Game] = this.items;
                }
                this.missing = source.Stocks.FindAll(delegate(RimPack.Stock stock) { return source.Where(stock) == null; }).Count;
            }
            catch (Exception e)
            {
                this.items = new List<ListViewItem>();
                MessageBox.Show(this, "The rims of " + GameInfo.Name(this.Game) + " cannot be read: " + e.Message, this.Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                this.Cursor = Cursors.Default;
            }
            this.Fill();
        }

        private void Fill()
        {
            this.filling = true;
            this.list.BeginUpdate();
            this.list.Items.Clear();
            string wanted = this.filter.Text.Trim();
            List<ListViewItem> shown = this.items.FindAll(delegate(ListViewItem item)
            {
                return wanted.Length == 0 || item.Text.IndexOf(wanted, StringComparison.CurrentCultureIgnoreCase) >= 0 || item.SubItems[1].Text.IndexOf(wanted, StringComparison.OrdinalIgnoreCase) >= 0;
            });
            foreach (ListViewItem item in shown)
            {
                item.Checked = this.ticked.Contains((RimPack.Stock) item.Tag);
            }
            this.list.Items.AddRange(shown.ToArray());
            this.list.EndUpdate();
            this.filling = false;
            this.ShowCount();
        }

        private void Tick(object sender, ItemCheckEventArgs e)
        {
            if (this.filling)
            {
                return;
            }
            RimPack.Stock stock = (RimPack.Stock) this.list.Items[e.Index].Tag;
            if (e.NewValue == CheckState.Checked)
            {
                this.ticked.Add(stock);
            }
            else
            {
                this.ticked.Remove(stock);
            }
            this.ShowCount();
        }

        private void ShowCount()
        {
            this.add.Enabled = this.ticked.Count > 0;
            this.count.Text = this.ticked.Count + " ticked" + ((this.missing > 0) ? ". " + this.missing + " rims left out: their model is not installed (disc 2, DLC)." : "");
        }
    }
}
