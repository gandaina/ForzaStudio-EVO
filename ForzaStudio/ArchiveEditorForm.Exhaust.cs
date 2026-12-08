namespace ForzaStudio
{
    using Microsoft.Xna.Framework;
    using Microsoft.Xna.Framework.Graphics;
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Globalization;
    using System.Windows.Forms;

    // The exhaust locators of the main car carbin (CarbinModel.SetExhaustTips): the points the backfire flames come
    // out of. Drawn as crosses with an arrow along the flame direction while the EXHAUST tab is open, edited one by one
    // (position, add, delete, mirror to the other side) and written into the archive with Apply (pending until
    // File > Save). Positions are in model axes, as the carbin stores them (Z points to the rear). The flame direction
    // is one per car, in carattribs.xml (CarAttribsBackfire): the carbin emitter matrices' rotation is ignored by the
    // game (DEV Supra tests 2026-12-04, E:\DEV\fm4dev\Backfire).
    public partial class ArchiveEditorForm
    {
        private Label lblExhInfo;
        private ListBox lstExhaust;
        private NumericUpDown[] numExhPos;
        private CheckBox chkExhShow;
        private Button btnExhAdd;
        private Button btnExhDelete;
        private Button btnExhMirror;
        private Button btnExhApply;
        private CheckBox chkExhDir;
        private NumericUpDown numExhYaw;
        private NumericUpDown numExhPitch;

        private ForzaZip.Entry exhEntry;
        private List<float[]> exhTips;
        private bool fillingExh;
        private bool exhDirty;

        // The car's flame direction (carattribs.xml <General>, CarAttribsBackfire), degrees in the editor.
        private ForzaZip.Entry exhAttrEntry;
        private bool exhDirOn;
        private decimal exhYaw;
        private decimal exhPitch;

        private void AddExhaustControls(FlowLayoutPanel side)
        {
            this.lblExhInfo = SideNote("Open a car model.");
            this.lblExhInfo.ForeColor = this.ForeColor;

            this.lstExhaust = new ListBox();
            this.lstExhaust.Size = new Size(SideWidth, 90);
            this.lstExhaust.IntegralHeight = false;
            this.lstExhaust.SelectedIndexChanged += delegate
            {
                this.FillExhaustControls();
                this.UpdateViewOverlay();
            };

            FlowLayoutPanel position = this.NumberRow(out this.numExhPos, -20, 20, 3, 0.01m, 0);
            foreach (NumericUpDown number in this.numExhPos)
            {
                number.ValueChanged -= new EventHandler(this.PartEditValueChanged);
                number.ValueChanged += delegate { this.ExhaustValueChanged(); };
            }

            this.chkExhShow = new CheckBox();
            this.chkExhShow.Text = "Show points in the view";
            this.chkExhShow.Checked = true;
            this.chkExhShow.Size = new Size(SideWidth, 22);
            this.chkExhShow.CheckedChanged += delegate { this.UpdateViewOverlay(); };

            this.btnExhAdd = new Button();
            this.btnExhAdd.Text = "Add";
            this.btnExhAdd.Click += delegate { this.AddExhaustPoint(); };
            this.btnExhDelete = new Button();
            this.btnExhDelete.Text = "Delete";
            this.btnExhDelete.Click += delegate { this.DeleteExhaustPoint(); };
            this.btnExhMirror = new Button();
            this.btnExhMirror.Text = "Mirror";
            this.btnExhMirror.Click += delegate { this.MirrorExhaustPoint(); };
            this.btnExhApply = SideWideButton("Apply to Model", delegate { this.ApplyExhaust(); });

            this.chkExhDir = new CheckBox();
            this.chkExhDir.Text = "Custom flame direction";
            this.chkExhDir.Size = new Size(SideWidth, 22);
            this.chkExhDir.CheckedChanged += delegate { this.ExhaustDirectionChanged(); };
            FlowLayoutPanel angles = new FlowLayoutPanel();
            angles.Size = new Size(SideWidth + 4, 28);
            angles.Margin = new Padding(0);
            this.numExhYaw = ExhaustAngle(angles, "Yaw");
            this.numExhPitch = ExhaustAngle(angles, "Pitch");

            side.Controls.Add(SideHeading("Exhaust", true));
            side.Controls.Add(this.lblExhInfo);
            side.Controls.Add(this.lstExhaust);
            side.Controls.Add(SideCaption("Pipe tip (m, model axes)"));
            side.Controls.Add(position);
            side.Controls.Add(SideButtonRow(this.btnExhAdd, this.btnExhDelete, this.btnExhMirror));
            side.Controls.Add(this.chkExhShow);
            side.Controls.Add(SideHeading("Flame direction", false));
            side.Controls.Add(this.chkExhDir);
            side.Controls.Add(angles);
            side.Controls.Add(SideHeading("Write", false));
            side.Controls.Add(this.btnExhApply);
            side.Controls.Add(SideNote("The exhaust emitters of the car (CCarEmitterData in the model header): the backfire flames (Media\\Effects\\Backfire.xml) start at these points. Yellow: the selected one, orange: the others, the arrow is the flame direction. Z is the model axis (positive to the rear). Add copies the selected point, Mirror copies it to the other side (X negated)."));
            side.Controls.Add(SideNote("Flame direction: one for the whole car, in carattribs.xml (<General Version=\"3\"> OverrideBackireDirection, BackfireYaw, BackirePitch). Off: every flame goes to the rear. Yaw 90 turns it to the car's right, -90 to the left; positive Pitch points it up. Apply writes the points into the car file and the direction into carattribs.xml, pending until File > Save."));
            this.EnableExhaustEdit();
        }

        private float[] SelectedExhaust
        {
            get
            {
                int index = (this.lstExhaust == null) ? -1 : this.lstExhaust.SelectedIndex;
                return (this.exhTips != null && index >= 0 && index < this.exhTips.Count) ? this.exhTips[index] : null;
            }
        }

        private void EnableExhaustEdit()
        {
            bool point = this.SelectedExhaust != null;
            foreach (NumericUpDown number in this.numExhPos)
            {
                number.Enabled = point;
            }
            this.btnExhDelete.Enabled = point;
            this.btnExhMirror.Enabled = point;
            this.btnExhAdd.Enabled = this.exhTips != null;
            this.btnExhApply.Enabled = this.exhTips != null && this.exhDirty;
            this.chkExhDir.Enabled = this.exhAttrEntry != null;
            this.numExhYaw.Enabled = this.exhAttrEntry != null && this.exhDirOn;
            this.numExhPitch.Enabled = this.exhAttrEntry != null && this.exhDirOn;
        }

        private NumericUpDown ExhaustAngle(FlowLayoutPanel row, string text)
        {
            Label label = new Label();
            label.Text = text;
            label.AutoSize = false;
            label.Size = new Size(38, 22);
            label.TextAlign = ContentAlignment.MiddleLeft;
            label.Margin = new Padding(0, 2, 0, 0);
            NumericUpDown number = new NumericUpDown();
            number.Width = 68;
            number.Minimum = -360;
            number.Maximum = 360;
            number.DecimalPlaces = 1;
            number.Increment = 5;
            number.BorderStyle = BorderStyle.FixedSingle;
            number.Margin = new Padding(0, 2, 8, 0);
            number.ValueChanged += delegate { this.ExhaustDirectionChanged(); };
            row.Controls.Add(label);
            row.Controls.Add(number);
            return number;
        }

        // The car's carattribs.xml (any folder of the zip, not deleted) and its flame direction.
        private void LoadExhaustDirection()
        {
            this.exhAttrEntry = null;
            this.exhDirOn = false;
            this.exhYaw = 0;
            this.exhPitch = 0;
            if (this.exhTips != null)
            {
                foreach (ForzaZip.Entry entry in this.zip.Entries)
                {
                    if (CarAttribsBackfire.IsEntry(entry.Name) && !entry.IsDeleted)
                    {
                        this.exhAttrEntry = entry;
                        break;
                    }
                }
            }
            if (this.exhAttrEntry != null)
            {
                try
                {
                    float pitch;
                    float yaw;
                    this.exhDirOn = CarAttribsBackfire.Read(CarAttribsBackfire.Decode(this.zip.Read(this.exhAttrEntry)), out pitch, out yaw);
                    this.exhYaw = ExhaustDegrees(yaw);
                    this.exhPitch = ExhaustDegrees(pitch);
                }
                catch (Exception)
                {
                    this.exhAttrEntry = null;
                }
            }
            this.fillingExh = true;
            this.chkExhDir.Checked = this.exhDirOn;
            this.numExhYaw.Value = this.exhYaw;
            this.numExhPitch.Value = this.exhPitch;
            this.fillingExh = false;
        }

        private static decimal ExhaustDegrees(float radians)
        {
            return Math.Max(-360m, Math.Min(360m, Math.Round((decimal) (radians * 180.0 / Math.PI), 1)));
        }

        private void ExhaustDirectionChanged()
        {
            if (this.fillingExh || this.exhAttrEntry == null)
            {
                return;
            }
            this.exhDirOn = this.chkExhDir.Checked;
            this.exhYaw = this.numExhYaw.Value;
            this.exhPitch = this.numExhPitch.Value;
            this.MarkExhaustEdited();
            this.EnableExhaustEdit();
            this.UpdateViewOverlay();
        }

        // Called with every model shown: the main carbin of a car with an FM4 exhaust locator block.
        private void LoadExhaust()
        {
            this.exhEntry = null;
            this.exhTips = null;
            this.exhDirty = false;
            this.lblExhInfo.Text = "";
            this.lblExhInfo.ForeColor = this.ForeColor;
            this.lstExhaust.Items.Clear();
            string name = (this.currentEntry != null) ? this.currentEntry.Name.ToLowerInvariant() : "";
            bool main = name.EndsWith(".carbin") && !name.Contains("_caliper") && !name.Contains("_rotor") && !name.EndsWith("_lod0.carbin") && !name.EndsWith("_cockpit.carbin");
            if (main)
            {
                try
                {
                    CarbinModel model = new CarbinModel(this.zip.Read(this.currentEntry));
                    if (model.HasExhaustLocators)
                    {
                        this.exhEntry = this.currentEntry;
                        this.exhTips = new List<float[]>();
                        for (int i = 0; i < model.ExhaustCount; i++)
                        {
                            this.exhTips.Add(model.GetExhaustTip(i));
                        }
                    }
                }
                catch (Exception)
                {
                }
            }
            this.LoadExhaustDirection();
            this.SetExhaustTabVisible(this.exhTips != null);
            this.FillExhaustList(0);
        }

        private void FillExhaustList(int select)
        {
            this.fillingExh = true;
            this.lstExhaust.Items.Clear();
            if (this.exhTips != null)
            {
                for (int i = 0; i < this.exhTips.Count; i++)
                {
                    this.lstExhaust.Items.Add(ExhaustText(i, this.exhTips[i]));
                }
                if (this.lstExhaust.Items.Count > 0)
                {
                    this.lstExhaust.SelectedIndex = Math.Max(0, Math.Min(select, this.lstExhaust.Items.Count - 1));
                }
                this.lblExhInfo.Text = this.exhTips.Count + " exhaust emitter" + (this.exhTips.Count == 1 ? "" : "s") + (this.exhDirty ? "\nedited, not applied" : "");
            }
            this.fillingExh = false;
            this.FillExhaustControls();
            this.UpdateViewOverlay();
        }

        private static string ExhaustText(int index, float[] tip)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0}: {1:0.###}, {2:0.###}, {3:0.###}", index + 1, tip[0], tip[1], tip[2]);
        }

        private void FillExhaustControls()
        {
            float[] tip = this.SelectedExhaust;
            this.fillingExh = true;
            for (int i = 0; i < 3; i++)
            {
                this.numExhPos[i].Value = (tip == null) ? 0 : Math.Max(this.numExhPos[i].Minimum, Math.Min(this.numExhPos[i].Maximum, (decimal) Math.Round(tip[i], 3)));
            }
            this.fillingExh = false;
            this.EnableExhaustEdit();
        }

        private void ExhaustValueChanged()
        {
            float[] tip = this.SelectedExhaust;
            if (this.fillingExh || tip == null)
            {
                return;
            }
            for (int i = 0; i < 3; i++)
            {
                tip[i] = (float) this.numExhPos[i].Value;
            }
            int index = this.lstExhaust.SelectedIndex;
            this.fillingExh = true;
            this.lstExhaust.Items[index] = ExhaustText(index, tip);
            this.fillingExh = false;
            this.MarkExhaustEdited();
            this.UpdateViewOverlay();
        }

        private void MarkExhaustEdited()
        {
            this.exhDirty = true;
            this.lblExhInfo.ForeColor = ForzaTheme.Red;
            if (!this.lblExhInfo.Text.EndsWith("not applied"))
            {
                this.lblExhInfo.Text += "\nedited, not applied";
            }
            this.btnExhApply.Enabled = true;
        }

        private void AddExhaustPoint()
        {
            float[] tip = this.SelectedExhaust ?? new float[] { 0f, 0.35f, 2.2f };
            this.exhTips.Add((float[]) tip.Clone());
            this.FillExhaustList(this.exhTips.Count - 1);
            this.MarkExhaustEdited();
        }

        private void DeleteExhaustPoint()
        {
            int index = this.lstExhaust.SelectedIndex;
            if (this.SelectedExhaust == null)
            {
                return;
            }
            this.exhTips.RemoveAt(index);
            this.FillExhaustList(index);
            this.MarkExhaustEdited();
        }

        private void MirrorExhaustPoint()
        {
            float[] tip = this.SelectedExhaust;
            if (tip == null)
            {
                return;
            }
            this.exhTips.Add(new float[] { -tip[0], tip[1], tip[2] });
            this.FillExhaustList(this.exhTips.Count - 1);
            this.MarkExhaustEdited();
        }

        private void ApplyExhaust()
        {
            if (this.exhEntry == null || this.exhTips == null)
            {
                return;
            }
            try
            {
                CarbinModel model = new CarbinModel(this.zip.Read(this.exhEntry));
                int old = model.ExhaustCount;
                // carattribs.xml first: an error there leaves both files untouched.
                byte[] attrData = null;
                if (this.exhAttrEntry != null)
                {
                    byte[] original = this.zip.Read(this.exhAttrEntry);
                    string xml = CarAttribsBackfire.Decode(original);
                    string written = CarAttribsBackfire.Write(xml, this.exhDirOn, (float) ((double) this.exhPitch * Math.PI / 180.0), (float) ((double) this.exhYaw * Math.PI / 180.0));
                    if (written != xml)
                    {
                        attrData = CarAttribsBackfire.Encode(written, original);
                    }
                }
                model.SetExhaustTips(this.exhTips);
                this.zip.Replace(this.exhEntry, model.ToBytes());
                this.RefreshEntryNode(this.exhEntry);
                if (attrData != null)
                {
                    this.zip.Replace(this.exhAttrEntry, attrData);
                    this.RefreshEntryNode(this.exhAttrEntry);
                }
                this.exhDirty = false;
                this.lblExhInfo.ForeColor = this.ForeColor;
                this.FillExhaustList(Math.Max(0, this.lstExhaust.SelectedIndex));
                string direction = this.exhDirOn ? string.Format(CultureInfo.InvariantCulture, "yaw {0:0.#}, pitch {1:0.#}", this.exhYaw, this.exhPitch) : "to the rear";
                this.SetStatus("Exhaust points: " + old + " -> " + this.exhTips.Count + ", flames " + direction + (attrData != null ? " (carattribs.xml changed)" : "") + " (pending: Save to write the archive)");
            }
            catch (Exception exception)
            {
                MessageBox.Show(this, exception.Message, "Exhaust", MessageBoxButtons.OK, MessageBoxIcon.Hand);
            }
        }

        // A cross at every point and an arrow along the flame direction (+Z, the rear, without the custom direction).
        private List<VertexPositionColor> ExhaustOverlayLines()
        {
            if (this.exhTips == null || !this.chkExhShow.Checked)
            {
                return null;
            }
            float[] d = CarAttribsBackfire.Direction(this.exhDirOn, (float) ((double) this.exhPitch * Math.PI / 180.0), (float) ((double) this.exhYaw * Math.PI / 180.0));
            Vector3 direction = new Vector3(d[0], d[1], d[2]);
            List<VertexPositionColor> lines = new List<VertexPositionColor>();
            float[] selected = this.SelectedExhaust;
            foreach (float[] tip in this.exhTips)
            {
                if (tip != selected)
                {
                    AddExhaustMark(lines, tip, direction, new Microsoft.Xna.Framework.Graphics.Color(255, 150, 40, 255));
                }
            }
            if (selected != null)
            {
                AddExhaustMark(lines, selected, direction, new Microsoft.Xna.Framework.Graphics.Color(255, 230, 40, 255));
            }
            return lines;
        }

        private static void AddExhaustMark(List<VertexPositionColor> lines, float[] tip, Vector3 direction, Microsoft.Xna.Framework.Graphics.Color color)
        {
            Vector3 p = new Vector3(tip[0], tip[1], tip[2]);
            const float arm = 0.06f;
            foreach (Vector3 axis in new Vector3[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ })
            {
                lines.Add(new VertexPositionColor(p - (axis * arm), color));
                lines.Add(new VertexPositionColor(p + (axis * arm), color));
            }
            // shaft 0.4 m, head 0.08 m back from the end, opened sideways (or along X when the arrow is vertical)
            Vector3 end = p + (direction * 0.4f);
            Vector3 side = Vector3.Cross(direction, Vector3.UnitY);
            if (side.LengthSquared() < 0.01f)
            {
                side = Vector3.UnitX;
            }
            side.Normalize();
            Vector3 back = end - (direction * 0.08f);
            lines.Add(new VertexPositionColor(p, color));
            lines.Add(new VertexPositionColor(end, color));
            lines.Add(new VertexPositionColor(end, color));
            lines.Add(new VertexPositionColor(back + (side * 0.04f), color));
            lines.Add(new VertexPositionColor(end, color));
            lines.Add(new VertexPositionColor(back - (side * 0.04f), color));
        }
    }
}
