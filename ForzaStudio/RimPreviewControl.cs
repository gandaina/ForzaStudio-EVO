namespace ForzaStudio
{
    using Microsoft.Xna.Framework;
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Threading.Tasks;
    using System.Windows.Forms;

    // A rim in 3D (the Game view's picture) with its tyre: the mouse turns it, the buttons pick the LOD, the slider the rim's
    // size in inches, so the size morph of LOD 0 can be looked at.
    internal sealed class RimPreviewControl : UserControl
    {
        private const int Smallest = 13, Largest = 24;      // inches, the sizes of FM4's shop and cars

        private readonly GameViewForm.ViewPanel panel = new GameViewForm.ViewPanel();
        private readonly RadioButton[] lods = new RadioButton[6];
        private readonly TrackBar size = new TrackBar();
        private readonly Label inchesLabel = new Label();
        private readonly Label message = new Label();
        private readonly Timer wait = new Timer();          // the arrow keys through a list do not read every rim
        private readonly List<ForzaMesh> meshes = new List<ForzaMesh>();
        private RimFiles files;
        private Func<RimView> open;
        private RimView rim;
        private int lod;
        private bool aimed, waiting, filling;

        public RimPreviewControl()
        {
            Gpu.Prepare();
            this.Size = new Size(360, 460);
            for (int i = 0; i < this.lods.Length; i++)
            {
                int number = i;
                RadioButton button = this.lods[i] = new RadioButton();
                button.Appearance = Appearance.Button;
                button.FlatStyle = FlatStyle.Flat;
                button.TextAlign = ContentAlignment.MiddleCenter;
                button.Text = (i == 0) ? "LOD 0" : i.ToString();
                button.SetBounds((i == 0) ? 0 : 62 + ((i - 1) * 36), 0, (i == 0) ? 58 : 32, 26);
                button.Enabled = false;
                button.CheckedChanged += delegate
                {
                    if (!this.filling && this.lods[number].Checked)
                    {
                        this.lod = number;
                        this.Rebuild();
                    }
                };
                this.Controls.Add(button);
            }
            this.panel.SetBounds(0, 32, 360, 392);
            this.panel.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            this.message.TextAlign = ContentAlignment.MiddleCenter;
            this.message.SetBounds(0, 32, 360, 392);
            this.message.Anchor = this.panel.Anchor;
            this.size.AutoSize = false;
            this.size.Minimum = Smallest * 2;       // half inches
            this.size.Maximum = Largest * 2;
            this.size.SmallChange = 1;
            this.size.LargeChange = 2;
            this.size.TickFrequency = 2;
            this.size.Value = 34;
            this.size.SetBounds(0, 430, 290, 30);
            this.size.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            this.size.ValueChanged += delegate
            {
                this.ShowInches();
                if (!this.filling)
                {
                    this.Rebuild();
                }
            };
            this.inchesLabel.TextAlign = ContentAlignment.MiddleRight;
            this.inchesLabel.SetBounds(292, 430, 68, 26);
            this.inchesLabel.Anchor = AnchorStyles.Right | AnchorStyles.Bottom;
            this.Controls.AddRange(new Control[] { this.message, this.panel, this.size, this.inchesLabel });
            this.wait.Interval = 120;
            this.wait.Tick += delegate
            {
                this.wait.Stop();
                this.Read();
            };
            this.Say("Select a rim to see it here.");
            this.ShowInches();
        }

        public GameViewForm.ViewPanel Panel
        {
            get { return this.panel; }
        }

        // Reads and shows a rim a moment later (the last one asked for); null: nothing.
        public void ShowRim(RimFiles of, Func<RimView> opener)
        {
            this.wait.Stop();
            this.open = opener;
            if (opener == null)
            {
                this.Drop();
                this.Say("Select a rim to see it here.");
                return;
            }
            if (of != this.files)
            {
                this.Drop();
                this.files = of;
            }
            this.wait.Start();
        }

        // The rim asked for, now.
        public void Read()
        {
            this.wait.Stop();
            Func<RimView> opener = this.open;
            this.open = null;
            if (opener == null || this.files == null)
            {
                return;
            }
            this.Drop();
            try
            {
                this.rim = opener();
            }
            catch (Exception e)
            {
                ErrorLog.Write("rim preview", e.Message, e);
                this.Say("The rim cannot be shown: " + e.Message);
                return;
            }
            if (this.rim == null)
            {
                this.Say("This rim has no model.");
                return;
            }
            this.filling = true;
            for (int i = 0; i < this.lods.Length; i++)
            {
                this.lods[i].Enabled = this.rim.Model.HasLod(i);
            }
            this.lod = this.rim.LodOf(this.lod);
            this.lods[this.lod].Checked = true;
            this.size.Value = Math.Max(this.size.Minimum, Math.Min(this.size.Maximum, (int) Math.Round(this.rim.Inches * 2)));
            this.filling = false;
            this.Rebuild();
        }

        private void ShowInches()
        {
            this.inchesLabel.Text = (this.size.Value / 2.0).ToString("0.#") + " inch";
        }

        private void Say(string text)
        {
            this.message.Text = text ?? "";
            this.message.Visible = text != null;
            this.panel.Visible = text == null;
        }

        private void Drop()
        {
            this.panel.Clear();
            this.panel.ForgetTextures();
            this.DropMeshes();
            if (this.rim != null && this.files != null)
            {
                this.files.Forget(this.rim);
            }
            this.rim = null;
        }

        private void DropMeshes()
        {
            foreach (ForzaMesh mesh in this.meshes)
            {
                mesh.Dispose();
            }
            this.meshes.Clear();
        }

        private void Rebuild()
        {
            if (this.rim == null || !this.Light())
            {
                return;
            }
            double inches = this.size.Value / 2.0;
            this.panel.Clear();
            this.DropMeshes();
            try
            {
                this.files.Meshes(this.rim, this.lod, inches, true, delegate(ForzaMesh mesh, GameMaterial material, Vector4[] baked)
                {
                    this.meshes.Add(mesh);
                    this.panel.Add(mesh, material, baked);
                });
            }
            catch (Exception e)
            {
                ErrorLog.Write("rim preview", this.rim.Name, e);
                this.Say("The rim cannot be shown: " + e.Message);
                return;
            }
            this.Say(null);
            this.panel.SetGround((float) (-this.rim.At(inches).TireDiameter * 0.5));
            this.panel.Redraw();
            if (!this.aimed)
            {
                this.aimed = true;      // the outer face looks towards -X
                this.panel.Camera.LookFrom(new Vector3(-1.05f, 0.18f, -0.45f), Vector3.Zero);
                this.panel.Redraw();
            }
        }

        // The grey studio is worked out once in the program's life, on another thread.
        private bool Light()
        {
            GameScenery studio = GameScenery.Ready(null, null);
            if (studio != null)
            {
                this.panel.SetScenery(studio);
                return true;
            }
            if (!this.waiting)
            {
                this.waiting = true;
                this.Say("Preparing the light...");
                Task.Factory.StartNew(delegate { GameScenery.Get(null, null); }).ContinueWith(delegate(Task done)
                {
                    Exception error = done.Exception;
                    try
                    {
                        this.BeginInvoke((MethodInvoker) delegate
                        {
                            this.waiting = false;
                            if (error != null)
                            {
                                this.Say("The preview cannot be drawn: " + error.GetBaseException().Message);
                                return;
                            }
                            this.Rebuild();
                        });
                    }
                    catch (InvalidOperationException)
                    {
                        // the window was closed meanwhile
                    }
                });
            }
            return false;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                this.wait.Dispose();
                this.Drop();
            }
            base.Dispose(disposing);
        }
    }
}
