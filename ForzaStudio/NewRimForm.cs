using System;
using System.Drawing;
using System.Windows.Forms;

namespace ForzaStudio
{
    // Empty Rim... of the Rim Pack window: the name in the shop and the maker of a rim still to be modelled.
    internal sealed class NewRimForm : Form
    {
        private readonly TextBox name = new TextBox();
        private readonly ComboBox maker = new ComboBox();

        public string RimName
        {
            get { return this.name.Text.Trim(); }
        }

        public string MakerName
        {
            get { return (string) this.maker.SelectedItem; }
        }

        public NewRimForm(RimPack pack, RimPack.Maker like)
        {
            this.AutoScaleMode = AutoScaleMode.None;
            this.Text = "Empty Rim";
            this.ClientSize = new Size(420, 186);
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.ShowInTaskbar = false;
            this.StartPosition = FormStartPosition.CenterParent;
            Label about = new Label();
            about.Text = "A disc that says IMPORT YOUR RIM HERE, with its LOD written on it. Put your model in it with Import Model...";
            about.SetBounds(12, 10, 396, 36);
            Label nameLabel = new Label();
            nameLabel.Text = "Name:";
            nameLabel.SetBounds(12, 58, 56, 20);
            this.name.SetBounds(72, 54, 336, 24);
            this.name.MaxLength = 40;
            Label makerLabel = new Label();
            makerLabel.Text = "Maker:";
            makerLabel.SetBounds(12, 94, 56, 20);
            this.maker.DropDownStyle = ComboBoxStyle.DropDownList;
            this.maker.Sorted = true;
            this.maker.SetBounds(72, 90, 336, 24);
            foreach (RimPack.Maker one in pack.Makers)
            {
                if (!this.maker.Items.Contains(one.Name))
                {
                    this.maker.Items.Add(one.Name);
                }
            }
            this.maker.SelectedItem = (like ?? pack.Makers[0]).Name;
            Button create = new Button();
            create.Text = "Create";
            create.Enabled = false;
            create.DialogResult = DialogResult.OK;
            create.SetBounds(188, 142, 106, 30);
            Button cancel = new Button();
            cancel.Text = "Cancel";
            cancel.DialogResult = DialogResult.Cancel;
            cancel.SetBounds(302, 142, 106, 30);
            this.name.TextChanged += delegate { create.Enabled = this.RimName.Length > 0 && !this.RimName.StartsWith("_&", StringComparison.Ordinal); };
            this.AcceptButton = create;
            this.CancelButton = cancel;
            this.Controls.AddRange(new Control[] { about, nameLabel, this.name, makerLabel, this.maker, create, cancel });
            ForzaTheme.Apply(this);
        }
    }
}
