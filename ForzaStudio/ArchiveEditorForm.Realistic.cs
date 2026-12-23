namespace ForzaStudio
{
    using Microsoft.Xna.Framework;
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Windows.Forms;

    // The viewport's "Realistic" look (user 2026-12-16): what each mesh of the open model is made of, from the same tables as the Game
    // view (GameCarFiles). The "Realistic" / "Simple" button of the viewport bar; Simple is the look the editor always had.
    public partial class ArchiveEditorForm
    {
        private ToolStripButton btnRealistic;
        private GameCarFiles realFiles;                 // of the model on show; null = none of its looks was asked for yet
        private GameCar realCar;
        private bool realTried;                         // realFiles could not be made: simple
        private Timer realCarTimer;
        private byte[] realModelData;                   // the file on show, for its baked light
        private readonly Dictionary<ForzaMesh, byte[]> gameLodData = new Dictionary<ForzaMesh, byte[]>();
        private readonly Dictionary<byte[], CarbinModel> realModels = new Dictionary<byte[], CarbinModel>();
        private ToolStripMenuItem mnuBrakeLamps, mnuHeadLamps;

        private ToolStripButton BuildRealisticButton()
        {
            bool on = AppSettings.Get("Viewer.Realistic", "1") != "0";
            this.btnRealistic = new ToolStripButton(on ? "Realistic" : "Simple");
            this.btnRealistic.CheckOnClick = true;
            this.btnRealistic.Checked = on;
            if (on)
            {
                Gpu.Prepare();
                RenderScene.PrepareStudio();
            }
            this.btnRealistic.ToolTipText = "Realistic: the game's materials, reflections and shadow, as in the Game view. Simple: plain materials, best to see the shape.";
            this.btnRealistic.CheckedChanged += delegate
            {
                this.btnRealistic.Text = this.btnRealistic.Checked ? "Realistic" : "Simple";
                AppSettings.Set("Viewer.Realistic", this.btnRealistic.Checked ? "1" : "0");
                this.RealisticChanged();
                this.LoadRealCar();
                this.ApplyTextures();       // the simple look has its own
            };
            return this.btnRealistic;
        }

        // Another model, or the button.
        private void RealisticChanged()
        {
            if (this.scene == null || this.btnRealistic == null)
            {
                return;
            }
            this.scene.RealLookOf = (this.btnRealistic.Checked && this.RealisticModel()) ? this.RealLookOf : (Func<ForzaMesh, RenderScene.RealLook>) null;
            this.scene.RealBrighter = (this.currentEntry != null && this.currentEntry.Name.EndsWith("_cockpit.carbin", StringComparison.OrdinalIgnoreCase)) ? 2.2f : 1f;
            this.scene.RealGone = this.ApplyTextures;
            if (this.scene.RealLookOf == null)
            {
                return;
            }
            if (this.realCar == null && !this.OnWheelModel())
            {
                // The car's rows: ShowModel reads them before the first picture, this is for files that changed since.
                if (this.realCarTimer == null)
                {
                    this.realCarTimer = new Timer();
                    this.realCarTimer.Interval = 30;
                    this.realCarTimer.Tick += delegate
                    {
                        this.realCarTimer.Stop();
                        this.LoadRealCar();
                    };
                }
                this.realCarTimer.Stop();
                this.realCarTimer.Start();
            }
        }

        private bool RealisticModel()
        {
            string name = (this.currentEntry != null) ? this.currentEntry.Name.ToLowerInvariant() : "";
            return this.zip != null && name.EndsWith(".carbin", StringComparison.Ordinal) && GameInfo.Detect(this.GameRoot) != ForzaGame.Unknown;
        }

        private bool OnWheelModel()
        {
            string path = ((this.zip.FilePath ?? "") + "/" + this.currentEntry.Name).Replace('\\', '/');
            return path.IndexOf("/wheels/", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // Called when a model is about to be shown.
        private void RealisticModelOpened(byte[] data)
        {
            this.ForgetRealistic();
            if (this.scene != null)
            {
                this.scene.RealGround = null;
            }
            this.realModelData = data;
            this.RealisticChanged();
        }

        // The model is closed, or its files changed: materials and pictures are read again.
        private void ForgetRealistic()
        {
            if (this.realCarTimer != null)
            {
                this.realCarTimer.Stop();
            }
            if (this.scene != null)
            {
                this.scene.ForgetRealLooks();
            }
            if (this.realCar != null)
            {
                this.realCar.Dispose();
                this.realCar = null;
            }
            if (this.realFiles != null)
            {
                this.realFiles.Dispose();
                this.realFiles = null;
            }
            this.realTried = false;
            this.realModels.Clear();
        }

        // Nothing here may write a part move still in preview (ForzaZip.BeforeRead): the viewport is being drawn.
        private T Quietly<T>(Func<T> work)
        {
            ForzaZip archive = this.zip;
            bool before = archive.ReadsAsIs;
            archive.ReadsAsIs = true;
            try
            {
                return work();
            }
            finally
            {
                archive.ReadsAsIs = before;
            }
        }

        private bool MakeRealFiles()
        {
            if (this.realFiles == null && !this.realTried)
            {
                this.realTried = true;
                try
                {
                    this.realFiles = GameCarFiles.Open(this.zip, this.ModelFolder, CarMediaName(this.currentEntry.Name), this.GameRoot);
                }
                catch (Exception e)
                {
                    ErrorLog.Write("realistic look", e.Message, e);
                }
            }
            return this.realFiles != null;
        }

        private void LoadRealCar()
        {
            if (this.realCarTimer != null)
            {
                this.realCarTimer.Stop();
            }
            if (this.zip == null || this.currentEntry == null || this.scene == null || !this.scene.IsRealistic || this.realCar != null || this.OnWheelModel() || !this.MakeRealFiles())
            {
                return;
            }
            System.Diagnostics.Stopwatch perf = PerfLog.Start();
            try
            {
                string problem;
                this.realCar = this.Quietly(delegate { return this.realFiles.LoadCar(false, null, out problem); });
            }
            catch (Exception)
            {
                this.realCar = null;
            }
            if (this.realCar == null)
            {
                return;     // a car no database has: its own lowest point, the colour of the settings
            }
            float ground = float.MaxValue;
            foreach (GameCar.Wheel wheel in this.realCar.Wheels())
            {
                ground = Math.Min(ground, wheel.Centre.Y - (float) (wheel.TireDiameter * 0.5));
            }
            if (Math.Abs(ground) < 3f)
            {
                this.scene.RealGround = ground;
            }
            if (!this.scene.BodyColorOverride.HasValue && this.realCar.Colors.Count > 0)
            {
                this.SetCarColor(this.realCar.Colors[0].Value);
                this.firstColorOn = true;           // not one the user picked: another car drops it
            }
            else
            {
                this.RealColourChanged();
                this.scene.Update(true);
            }
            PerfLog.Write("realistic.car", this.realFiles.Media, perf);
        }

        // A metallic colour and some single colours have shader numbers of their own.
        private void RealColourChanged()
        {
            if (this.realCar == null || this.realFiles == null || this.scene == null || !this.scene.BodyColorOverride.HasValue)
            {
                return;
            }
            Vector3 wanted = this.scene.BodyColorOverride.Value * 255f;
            for (int i = 0; i < this.realCar.Colors.Count && i < this.realCar.ColorStyles.Count; i++)
            {
                System.Drawing.Color color = this.realCar.Colors[i].Value;
                if (Math.Abs(color.R - wanted.X) < 0.6f && Math.Abs(color.G - wanted.Y) < 0.6f && Math.Abs(color.B - wanted.Z) < 0.6f)
                {
                    if (this.realFiles.SetColour(this.realCar.ColorStyles[i].Key, this.realCar.ColorStyles[i].Value))
                    {
                        this.scene.ForgetRealLooks();
                    }
                    return;
                }
            }
        }

        private RenderScene.RealLook RealLookOf(ForzaMesh mesh)
        {
            RenderScene.RealLook look = new RenderScene.RealLook();
            if (this.zip == null || this.currentEntry == null || !this.MakeRealFiles())
            {
                return look;
            }
            try
            {
                look.Material = mesh.Unused ? MaterialRule.Black() : this.Quietly(delegate { return this.RealMaterial(mesh); });
                look.Baked = this.RealBaked(mesh);
                if (look.Material != null && !this.btnTextures.Checked)
                {
                    look.Material = look.Material.Copy();
                    if (look.Material.Colour != null && !look.Material.Painted)
                    {
                        look.Material.Tint = new Vector3(0.25f);        // plain grey
                    }
                    look.Material.Colour = look.Material.Normal = null;
                    look.Material.AlphaIsOpacity = look.Material.AlphaFromNormal = false;
                    look.Material.Blended &= !look.Material.Cutout;
                    look.Material.Cutout = false;
                }
            }
            catch (Exception e)
            {
                ErrorLog.Write("realistic look", mesh.Name + ": " + e.Message, e);
                look.Material = null;
            }
            return look;
        }

        private GameMaterial RealMaterial(ForzaMesh mesh)
        {
            ShaderTextures.Kind kind = this.TextureKind(mesh, this.realLods ?? (this.realLods = this.MeshLods()));
            if (!this.OnWheelModel())
            {
                return this.realFiles.Material(mesh.MaterialName, kind);
            }
            GameCarFiles.Place place = new GameCarFiles.Place();
            place.Archive = this.zip;
            place.Folder = this.ModelFolder;
            place.Text = "";
            string name = Path.GetFileNameWithoutExtension(this.currentEntry.Name);
            string lower = name.ToLowerInvariant();
            if (lower.Length == 5 && lower.StartsWith("tire", StringComparison.Ordinal))
            {
                return this.realFiles.TireMaterial(place, mesh.MaterialName, lower[4]);
            }
            return this.realFiles.RimMaterial(place, name, mesh.MaterialName, (kind == ShaderTextures.Kind.Lod0) ? 0 : 1, 'a');
        }

        private Dictionary<ForzaMesh, int> realLods;        // of the model on show

        private Vector4[] RealBaked(ForzaMesh mesh)
        {
            byte[] data;
            if (!this.gameLodData.TryGetValue(mesh, out data))
            {
                data = this.realModelData;
            }
            if (data == null || mesh.SectionIndex < 0 || mesh.SubIndex < 0 || mesh.Vertices == null)
            {
                return null;
            }
            CarbinModel model;
            if (!this.realModels.TryGetValue(data, out model))
            {
                try
                {
                    model = new CarbinModel(data, CarbinModel.IsMotorsport3File(data));
                }
                catch (Exception)
                {
                    model = null;       // drawn without its baked light
                }
                this.realModels[data] = model;
            }
            if (model == null || mesh.SectionIndex >= model.Sections.Count || mesh.SubIndex >= model.Sections[mesh.SectionIndex].SubSections.Count)
            {
                return null;
            }
            CarbinModel.Section section = model.Sections[mesh.SectionIndex];
            CarbinModel.SubSection sub = section.SubSections[mesh.SubIndex];
            return GameWheelModel.BakedLight(sub, (sub.Lod == 0) ? section.Lod0 : section.Lod, mesh.Vertices.Length);
        }

        // ---- lamps ----

        private void AddLampsMenu(ContextMenuStrip menu)
        {
            this.mnuBrakeLamps = new ToolStripMenuItem("Brake Lights", null, delegate { this.SwitchLamps(true); });
            this.mnuHeadLamps = new ToolStripMenuItem("Headlights", null, delegate { this.SwitchLamps(false); });
            menu.Items.Add(this.mnuBrakeLamps);
            menu.Items.Add(this.mnuHeadLamps);
        }

        private void UpdateLampsMenu()
        {
            bool real = this.scene != null && this.scene.IsRealistic;
            ForzaGame game = GameInfo.Detect(this.GameRoot);
            this.mnuBrakeLamps.Visible = real;
            this.mnuHeadLamps.Visible = real && (game == ForzaGame.Horizon1 || game == ForzaGame.Horizon2);
            this.mnuBrakeLamps.Checked = real && this.scene.BrakeLamps;
            this.mnuHeadLamps.Checked = real && this.scene.HeadLamps;
        }

        private void SwitchLamps(bool brake)
        {
            if (brake)
            {
                this.scene.BrakeLamps = !this.scene.BrakeLamps;
            }
            else
            {
                this.scene.HeadLamps = !this.scene.HeadLamps;
            }
            this.scene.Update(true);
        }
    }
}
