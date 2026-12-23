using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace ForzaStudio
{
    // New Maker... and Edit Maker... of the Rim Pack window: a name and a logo (an image, or the name written out), shown as
    // in the shop. An edited maker keeps its logo until another is chosen.
    internal sealed class NewMakerForm : Form
    {
        private readonly RimPack pack;
        private readonly RimPack.Maker edited;
        private readonly TextBox name = new TextBox();
        private readonly PictureBox preview = new PictureBox();
        private readonly CheckBox white = new CheckBox();
        private readonly Button useName = new Button();
        private readonly Label problem = new Label();
        private readonly Button ok = new Button();
        private Image image;
        private bool keepLogo;

        public RimPack.Maker Maker { get; private set; }

        // edited: null = a new maker.
        public NewMakerForm(RimPack pack, RimPack.Maker edited)
        {
            this.pack = pack;
            this.edited = edited;
            this.keepLogo = edited != null;
            this.AutoScaleMode = AutoScaleMode.None;
            this.Text = (edited == null) ? "New Maker" : "Edit Maker";
            this.ClientSize = new Size(420, 310);
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.ShowInTaskbar = false;
            this.StartPosition = FormStartPosition.CenterParent;

            Label nameLabel = new Label();
            nameLabel.Text = "Name:";
            nameLabel.SetBounds(12, 18, 56, 20);
            this.name.SetBounds(72, 14, 336, 24);
            this.name.MaxLength = 40;
            this.name.Text = (edited == null) ? "" : edited.Name;
            Label logoLabel = new Label();
            logoLabel.Text = "Logo:";
            logoLabel.SetBounds(12, 54, 56, 20);
            this.preview.SetBounds(72, 52, 222, 125);
            this.preview.BorderStyle = BorderStyle.FixedSingle;
            this.preview.SizeMode = PictureBoxSizeMode.Zoom;
            Button choose = new Button();
            choose.Text = "Choose Image...";
            choose.SetBounds(302, 52, 106, 30);
            choose.Click += delegate
            {
                Bitmap picked = PickImage(this, "Logo of the maker", true);
                if (picked != null)
                {
                    this.white.Checked = !PictureCut.IsLight(picked);
                    this.SetImage(picked);
                }
            };
            this.useName.Text = "Use Name";
            this.useName.SetBounds(302, 88, 106, 30);
            this.useName.Click += delegate { this.SetImage(null); };
            this.white.Text = "White background, as most of the game's";
            this.white.Checked = true;
            this.white.SetBounds(72, 186, 336, 22);
            this.problem.SetBounds(12, 220, 396, 40);
            this.ok.Text = (edited == null) ? "Create" : "OK";
            this.ok.SetBounds(188, 268, 106, 30);
            this.ok.Click += delegate { this.Accept(); };
            Button cancel = new Button();
            cancel.Text = "Cancel";
            cancel.SetBounds(302, 268, 106, 30);
            cancel.DialogResult = DialogResult.Cancel;
            this.AcceptButton = this.ok;
            this.CancelButton = cancel;
            this.Controls.AddRange(new Control[] { nameLabel, this.name, logoLabel, this.preview, choose, this.useName, this.white, this.problem, this.ok, cancel });
            ForzaTheme.Apply(this);
            this.problem.ForeColor = ForzaTheme.Yellow;
            this.name.TextChanged += delegate { this.Changed(); };
            this.white.CheckedChanged += delegate { this.Changed(); };
            this.Changed();
        }

        private void Changed()
        {
            string text = this.name.Text.Trim();
            string wrong = this.pack.MakerProblem(text, this.edited);
            this.ok.Enabled = wrong == null;
            this.problem.Text = (text.Length == 0) ? "" : wrong ?? "";
            this.useName.Enabled = this.keepLogo || this.image != null;
            this.white.Enabled = !this.keepLogo;
            Image old = this.preview.Image;
            this.preview.Image = this.keepLogo ? RimIcon.Preview(this.edited.OwnLogos[0]) : MakerLogo.Draw(this.pack.Shop, this.image, text, 0, this.white.Checked);
            if (old != null)
            {
                old.Dispose();
            }
        }

        // An image file of the user's without its background and empty border (PictureCut), or null. The file is not kept open.
        public static Bitmap PickImage(IWin32Window owner, string title, bool logo)
        {
            using (OpenFileDialog dialog = new OpenFileDialog())
            {
                dialog.Title = title;
                dialog.Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff";
                if (dialog.ShowDialog(owner) != DialogResult.OK)
                {
                    return null;
                }
                try
                {
                    using (MemoryStream stream = new MemoryStream(File.ReadAllBytes(dialog.FileName)))
                    using (Image file = Image.FromStream(stream))
                    {
                        return PictureCut.Prepare(file, logo);
                    }
                }
                catch (Exception e)
                {
                    MessageBox.Show(owner, "The image cannot be read: " + e.Message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return null;
                }
            }
        }

        private void SetImage(Image value)
        {
            if (this.image != null)
            {
                this.image.Dispose();
            }
            this.image = value;
            this.keepLogo = false;
            this.Changed();
        }

        private void Accept()
        {
            string text = this.name.Text.Trim();
            byte[][] logos = this.keepLogo ? this.edited.OwnLogos : MakerLogo.Build(this.pack.Shop, this.image, text, this.white.Checked);
            if (this.edited == null)
            {
                this.Maker = this.pack.AddMaker(text, logos);
            }
            else
            {
                this.pack.EditMaker(this.edited, text, logos);
                this.Maker = this.edited;
            }
            this.DialogResult = DialogResult.OK;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (this.image != null)
                {
                    this.image.Dispose();
                    this.image = null;
                }
                if (this.preview.Image != null)
                {
                    this.preview.Image.Dispose();
                    this.preview.Image = null;
                }
            }
            base.Dispose(disposing);
        }
    }
}
