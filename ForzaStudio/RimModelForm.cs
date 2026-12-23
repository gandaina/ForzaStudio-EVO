using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

namespace ForzaStudio
{
    // Import Model... of the Rim Pack window: a 3D file of the user's in place of the selected rim. The size, the axis and the place
    // are found by RimModel; what each material of the file is, the picture and the LODs can be changed, and the rim is shown as it
    // will be. The rim of the pack changes only with OK.
    internal sealed class RimModelForm : Form
    {
        private static readonly string[] Roles = { "Rim", "Chrome", "Inside (barrel)", "Leave out" };      // RimModel.Role

        private readonly RimPack pack;
        private readonly RimPack.Rim rim;
        private readonly Label file = new Label();
        private readonly DataGridView grid = new DataGridView();
        private readonly RadioButton plain = new RadioButton();
        private readonly RadioButton image = new RadioButton();
        private readonly RadioButton keep = new RadioButton();
        private readonly Button colour = new Button();
        private readonly Button choose = new Button();
        private readonly CheckBox paint = new CheckBox();
        private readonly CheckBox turn = new CheckBox();
        private readonly CheckBox[] lods = new CheckBox[RimModel.FlatFrom];
        private readonly Label status = new Label();
        private readonly Button ok = new Button();
        private readonly RimPreviewControl preview = new RimPreviewControl();
        private readonly Timer wait = new Timer();      // a change is drawn when the user stops
        private RimModel model;
        private Bitmap picture;
        private Color plainColour = Color.FromArgb(190, 190, 194);
        private RimPack.Rim made;
        private bool filling;

        public RimModelForm(RimPack pack, RimPack.Rim rim)
        {
            this.pack = pack;
            this.rim = rim;
            this.AutoScaleMode = AutoScaleMode.None;
            this.Text = "Import Model: " + rim.Name;
            this.ClientSize = new Size(900, 560);
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.ShowInTaskbar = false;
            this.StartPosition = FormStartPosition.CenterParent;

            Button browse = new Button();
            browse.Text = "3D File...";
            browse.SetBounds(12, 12, 110, 30);
            browse.Click += delegate { this.Browse(); };
            this.file.SetBounds(132, 18, 356, 20);
            this.file.AutoEllipsis = true;
            this.file.Text = "OBJ, FBX or glTF: the rim alone, any size.";

            this.grid.SetBounds(12, 54, 476, 176);
            this.grid.AllowUserToAddRows = false;
            this.grid.AllowUserToDeleteRows = false;
            this.grid.AllowUserToResizeRows = false;
            this.grid.RowHeadersVisible = false;
            this.grid.EditMode = DataGridViewEditMode.EditOnEnter;
            DataGridViewTextBoxColumn name = new DataGridViewTextBoxColumn();
            name.HeaderText = "Material of the file";
            name.ReadOnly = true;
            name.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            DataGridViewTextBoxColumn count = new DataGridViewTextBoxColumn();
            count.HeaderText = "Triangles";
            count.ReadOnly = true;
            count.Width = 80;
            DataGridViewComboBoxColumn role = new DataGridViewComboBoxColumn();
            role.HeaderText = "In the game";
            role.Width = 140;
            role.FlatStyle = FlatStyle.Flat;
            role.Items.AddRange(Roles);
            this.grid.Columns.AddRange(name, count, role);
            this.grid.CurrentCellDirtyStateChanged += delegate
            {
                if (this.grid.IsCurrentCellDirty)
                {
                    this.grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
                }
            };
            this.grid.CellValueChanged += delegate(object sender, DataGridViewCellEventArgs e)
            {
                if (!this.filling && e.RowIndex >= 0 && e.ColumnIndex == 2)
                {
                    this.model.Pieces[e.RowIndex].Role = (RimModel.Role) Array.IndexOf(Roles, (string) this.grid.Rows[e.RowIndex].Cells[2].Value);
                    this.Changed();
                }
            };
            this.grid.DataError += delegate(object sender, DataGridViewDataErrorEventArgs e) { e.ThrowException = false; };

            Label lookLabel = new Label();
            lookLabel.Text = "Picture of the rim:";
            lookLabel.SetBounds(12, 240, 200, 20);
            Panel look = new Panel();
            look.SetBounds(12, 258, 476, 118);
            this.plain.Text = "One colour";
            this.plain.SetBounds(12, 24, 130, 22);
            this.colour.Text = "Colour...";
            this.colour.SetBounds(150, 20, 100, 28);
            this.colour.Click += delegate { this.PickColour(); };
            this.image.Text = "An image";
            this.image.SetBounds(12, 56, 130, 22);
            this.choose.Text = "Image...";
            this.choose.SetBounds(150, 52, 100, 28);
            this.choose.Click += delegate { this.PickPicture(); };
            this.keep.Text = "The one this rim has";
            this.keep.SetBounds(276, 24, 190, 22);
            this.keep.Enabled = !rim.Placeholder;
            this.paint.Text = "Takes the rim paint of the game (off: seen as it is)";
            this.paint.SetBounds(12, 94, 440, 22);
            look.Controls.AddRange(new Control[] { this.plain, this.colour, this.image, this.choose, this.keep, this.paint });
            this.plain.Checked = rim.Placeholder;
            this.keep.Checked = !rim.Placeholder;
            this.paint.Checked = true;

            Label lodLabel = new Label();
            lodLabel.Text = "Into LOD:";
            lodLabel.SetBounds(12, 386, 66, 20);
            this.Controls.Add(lodLabel);
            for (int lod = 0; lod < this.lods.Length; lod++)
            {
                CheckBox box = new CheckBox();
                box.Text = lod.ToString(CultureInfo.InvariantCulture);
                box.SetBounds(80 + (lod * 46), 384, 42, 22);
                box.Checked = box.Enabled = lod > 0 || pack.Game != ForzaGame.Motorsport2;
                box.CheckedChanged += delegate { this.Changed(); };
                this.lods[lod] = box;
                this.Controls.Add(box);
            }
            this.turn.Text = "Turn the rim around";
            this.turn.SetBounds(300, 384, 190, 22);
            this.turn.CheckedChanged += delegate
            {
                if (!this.filling && this.model != null)
                {
                    this.model.TurnAround = this.turn.Checked;
                    this.Changed();
                }
            };
            Label far = new Label();
            far.Text = "LODs 4 and 5 and the rim while it turns are drawn from the model. For a lighter far model, import again with only some LODs ticked.";
            far.SetBounds(12, 414, 476, 36);

            this.status.SetBounds(12, 458, 476, 50);
            this.ok.Text = "OK";
            this.ok.SetBounds(662, 518, 110, 30);
            this.ok.Click += delegate { this.Accept(); };
            Button cancel = new Button();
            cancel.Text = "Cancel";
            cancel.SetBounds(778, 518, 110, 30);
            cancel.DialogResult = DialogResult.Cancel;
            this.CancelButton = cancel;
            this.preview.SetBounds(500, 12, 388, 494);
            this.Controls.AddRange(new Control[] { browse, this.file, this.grid, lookLabel, look, this.turn, far, this.status, this.ok, cancel, this.preview });
            ForzaTheme.Apply(this);
            ForzaTheme.StyleGrid(this.grid);
            foreach (RadioButton button in new RadioButton[] { this.plain, this.image, this.keep })
            {
                button.CheckedChanged += delegate(object sender, EventArgs e)
                {
                    if (((RadioButton) sender).Checked)
                    {
                        this.paint.Checked = sender == this.plain;
                        if (sender == this.image && this.picture == null)
                        {
                            this.PickPicture();
                        }
                        this.Changed();
                    }
                };
            }
            this.paint.CheckedChanged += delegate { this.Changed(); };
            this.wait.Interval = 250;
            this.wait.Tick += delegate { this.Make(); };
            this.Shown += delegate { this.preview.ShowRim(pack.Wheels, delegate { return pack.Wheels.Open(rim.Media, rim.Files); }); };
            this.Changed();
        }

        private void Browse()
        {
            using (OpenFileDialog dialog = new OpenFileDialog())
            {
                dialog.Title = "3D model of the rim";
                dialog.Filter = "3D models|*.obj;*.fbx;*.gltf;*.glb";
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
                this.model = RimModel.Load(path);
            }
            catch (Exception e)
            {
                MessageBox.Show(this, Path.GetFileName(path) + " cannot be read: " + e.Message, this.Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            finally
            {
                this.Cursor = Cursors.Default;
            }
            this.file.Text = Path.GetFileName(path);
            this.filling = true;
            this.grid.Rows.Clear();
            foreach (RimModel.Piece piece in this.model.Pieces)
            {
                this.grid.Rows.Add(piece.Name, piece.Triangles.Count.ToString("N0", CultureInfo.CurrentCulture), Roles[(int) piece.Role]);
            }
            this.turn.Checked = this.model.TurnAround;
            this.filling = false;
            this.Changed();
        }

        private void PickColour()
        {
            using (ColorDialog dialog = new ColorDialog())
            {
                dialog.FullOpen = true;
                dialog.Color = this.plainColour;
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    this.plainColour = dialog.Color;
                    this.plain.Checked = true;
                    this.paint.Checked = false;
                    this.Changed();
                }
            }
        }

        private void PickPicture()
        {
            using (OpenFileDialog dialog = new OpenFileDialog())
            {
                dialog.Title = "Picture of the rim (its UV layout)";
                dialog.Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff";
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }
                try
                {
                    using (MemoryStream stream = new MemoryStream(File.ReadAllBytes(dialog.FileName)))
                    using (Image read = Image.FromStream(stream))
                    {
                        Bitmap old = this.picture;
                        this.picture = new Bitmap(read);
                        if (old != null)
                        {
                            old.Dispose();
                        }
                    }
                }
                catch (Exception e)
                {
                    MessageBox.Show(this, Path.GetFileName(dialog.FileName) + " is not an image that can be read: " + e.Message, this.Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
                this.image.Checked = true;
                this.Changed();
            }
        }

        private List<uint> Lods()
        {
            List<uint> ticked = new List<uint>();
            for (int lod = 0; lod < this.lods.Length; lod++)
            {
                if (this.lods[lod].Checked)
                {
                    ticked.Add((uint) lod);
                }
            }
            return ticked;
        }

        private void Changed()
        {
            if (this.filling)
            {
                return;
            }
            this.paint.Enabled = !this.keep.Checked;
            this.turn.Enabled = this.model != null;
            this.made = null;
            this.ok.Enabled = false;
            this.wait.Stop();
            string wrong = (this.model == null) ? "Choose the 3D file." : (this.Lods().Count == 0) ? "Tick at least one LOD."
                : (this.image.Checked && this.picture == null) ? "Choose the image." : null;
            this.Say(wrong ?? "Making the rim...", false);
            if (wrong == null)
            {
                this.wait.Start();
            }
        }

        private void Say(string text, bool bad)
        {
            this.status.ForeColor = bad ? ForzaTheme.Yellow : this.ForeColor;
            this.status.Text = text;
        }

        // The rim as it will be, on a copy.
        private void Make()
        {
            this.wait.Stop();
            this.Cursor = Cursors.WaitCursor;
            Bitmap plainPicture = this.plain.Checked ? RimPictures.Plain(this.plainColour) : null;
            try
            {
                RimPack.Rim copy = this.rim.Copy();
                this.pack.SetModel(copy, this.model, this.Lods(), this.keep.Checked ? null : plainPicture ?? this.picture, this.paint.Checked);
                this.made = copy;
                this.ok.Enabled = true;
                this.preview.ShowRim(this.pack.Wheels, delegate { return this.pack.Wheels.Open(copy.Media, copy.Files); });
                int triangles = this.model.Triangles;
                this.Say(triangles.ToString("N0", CultureInfo.CurrentCulture) + " triangles" + (this.model.HasBarrel ? ", with its own barrel" : ", on the barrel of the game's rim")
                    + ((triangles > 20000) ? ". Heavy: the game's own rims have 2,000 to 5,000 near the camera, and every car carries four." : "."), triangles > 20000);
            }
            catch (Exception e)
            {
                this.Say(e.Message, true);
            }
            finally
            {
                if (plainPicture != null)
                {
                    plainPicture.Dispose();
                }
                this.Cursor = Cursors.Default;
            }
        }

        private void Accept()
        {
            if (this.made != null)
            {
                this.rim.Take(this.made);
                this.DialogResult = DialogResult.OK;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                this.wait.Dispose();
                if (this.picture != null)
                {
                    this.picture.Dispose();
                    this.picture = null;
                }
            }
            base.Dispose(disposing);
        }
    }
}
