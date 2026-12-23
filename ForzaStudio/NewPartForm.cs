using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace ForzaStudio
{
    // New Part... (PART tab): what the new part is, the part of the car it starts from, its maker and price in the shop.
    internal sealed class NewPartForm : Form
    {
        private readonly ComboBox kind = new ComboBox();
        private readonly ComboBox from = new ComboBox();
        private readonly ComboBox maker = new ComboBox();
        private readonly NumericUpDown price = new NumericUpDown();
        private readonly CheckBox sign = new CheckBox();
        private readonly Label result = new Label();
        private readonly Button create = new Button();
        private readonly List<string[]> endings = new List<string[]>();     // of each kind
        private readonly List<char> letters = new List<char>();             // the free one of each kind
        private readonly List<KeyValuePair<long, string>> makers;

        public NewPart.Kind Kind
        {
            get { return NewPart.Kinds[this.kind.SelectedIndex]; }
        }

        public string From
        {
            get { return this.endings[this.kind.SelectedIndex][this.from.SelectedIndex]; }
        }

        public char Letter
        {
            get { return this.letters[this.kind.SelectedIndex]; }
        }

        public long MakerId
        {
            get { return this.makers[this.maker.SelectedIndex].Key; }
        }

        public long Price
        {
            get { return (long) this.price.Value; }
        }

        public bool Sign
        {
            get { return this.sign.Checked; }
        }

        public NewPartForm(string car, SqliteDatabase db, List<byte[]> models, List<KeyValuePair<long, string>> makers)
        {
            long id = NewPart.CarId(db, car);
            this.makers = makers;
            this.AutoScaleMode = AutoScaleMode.None;
            this.Text = "New Part: " + car;
            this.ClientSize = new Size(460, 304);
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.ShowInTaskbar = false;
            this.StartPosition = FormStartPosition.CenterParent;
            foreach (NewPart.Kind one in NewPart.Kinds)
            {
                List<string> has = NewPart.Endings(one, models);
                this.endings.Add(has.ToArray());
                this.letters.Add(NewPart.FreeLetter(one, db, id, has));
                this.kind.Items.Add(one.Title);
            }
            this.Row("Part:", this.kind, 14);
            this.Row("Start from:", this.from, 50);
            this.Row("Maker:", this.maker, 86);
            foreach (KeyValuePair<long, string> one in makers)
            {
                this.maker.Items.Add(one.Value);
            }
            this.maker.SelectedIndex = (makers.Count > 0) ? 0 : -1;
            this.Caption("Price:", 122);
            this.price.Maximum = 1000000;
            this.price.Increment = 100;
            this.price.Value = 600;
            this.price.SetBounds(104, 122, 120, 24);
            this.sign.Text = "Write IMPORT ME on it until your model is in";
            this.sign.Checked = true;
            this.sign.SetBounds(104, 156, 344, 24);
            this.result.SetBounds(12, 188, 436, 62);
            this.create.Text = "Create";
            this.create.DialogResult = DialogResult.OK;
            this.create.SetBounds(228, 260, 106, 30);
            Button cancel = new Button();
            cancel.Text = "Cancel";
            cancel.DialogResult = DialogResult.Cancel;
            cancel.SetBounds(342, 260, 106, 30);
            this.Controls.AddRange(new Control[] { this.price, this.sign, this.result, this.create, cancel });
            this.AcceptButton = this.create;
            this.CancelButton = cancel;
            this.kind.SelectedIndexChanged += delegate { this.ShowKind(); };
            this.kind.SelectedIndex = 0;
            ForzaTheme.Apply(this);
        }

        private void Caption(string text, int y)
        {
            Label label = new Label();
            label.Text = text;
            label.SetBounds(12, y + 4, 88, 20);
            this.Controls.Add(label);
        }

        private void Row(string text, ComboBox box, int y)
        {
            this.Caption(text, y);
            box.DropDownStyle = ComboBoxStyle.DropDownList;
            box.SetBounds(104, y, 344, 24);
            this.Controls.Add(box);
        }

        private void ShowKind()
        {
            NewPart.Kind now = this.Kind;
            this.from.Items.Clear();
            foreach (string ending in this.endings[this.kind.SelectedIndex])
            {
                this.from.Items.Add(string.Join(" + ", Array.ConvertAll(now.Parts, delegate(string p) { return p + ending; })) + ((ending == "a") ? "  (stock)" : ""));
            }
            bool any = this.from.Items.Count > 0, free = this.Letter != '\0';
            if (any)
            {
                this.from.SelectedIndex = 0;
            }
            this.create.Enabled = any && free && this.makers.Count > 0;
            this.result.Text = !any ? "This car has no " + now.Title.ToLowerInvariant() + " of its own to start from."
                : !free ? "All the 26 names the game has for this part are taken on this car."
                : string.Join(" + ", Array.ConvertAll(now.Parts, delegate(string p) { return p + this.Letter; })) + ": a copy in every model file that has the part"
                    + ((now.Parts[0] == "hood") ? " (the cockpit too)" : "") + ", and a street part in the upgrade shop. Then select it and press Import OBJ... to put your model in it.";
        }
    }
}
