namespace ForzaStudio
{
    using Microsoft.Xna.Framework;
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Windows.Forms;

    // The editor's viewport with the materials and the light of the Game view (user 2026-12-16): GameRenderer draws the parts on
    // show in the grey studio, then the editor's own things go over them as ever: grid, axes, selection, wireframe, points, handles.
    // Whoever owns the scene says what each mesh is made of (RealLookOf); without it, or without the studio's light yet, the
    // simple look is drawn.
    public partial class RenderScene
    {
        internal sealed class RealLook
        {
            public GameMaterial Material;
            public Vector4[] Baked;
        }

        private sealed class RealMesh
        {
            public RealLook Look;
            public GameRenderer.Item Item;
            public ForzaVertex[] Vertices;
            public int[] Indices;
            public int Edition;
            public bool Dragged;
            public Matrix Placed;
            public bool Forced, SecondUv, Unused;
            public string Material;
            public Bitmap Image;
        }

        // Null = the simple look. Null for one mesh: that one is drawn the simple way over the others.
        internal Func<ForzaMesh, RealLook> RealLookOf;
        public float? RealGround;               // where the tyres stand; null = the lowest point of the model
        public bool HeadLamps, BrakeLamps;
        public float RealBrighter = 1f;

        private readonly Dictionary<ForzaMesh, RealMesh> realMeshes = new Dictionary<ForzaMesh, RealMesh>();
        private readonly List<ForzaMesh> realShown = new List<ForzaMesh>();
        private readonly List<ForzaMesh> realPlain = new List<ForzaMesh>();
        private List<GameRenderer.Item> realItems = new List<GameRenderer.Item>();
        private GameRenderer realRenderer;
        private Timer realStill;                // the picture gets better while nothing moves
        private bool realDrawing, realBroken;
        private float realGroundAt;
        private Vector2 realUnder;

        public bool IsRealistic
        {
            get { return this.RealLookOf != null && this.UseShaderLook && !this.realBroken; }
        }

        // The files changed, or the pictures are about to be disposed: every look is asked for again.
        internal void ForgetRealLooks()
        {
            foreach (RealMesh real in this.realMeshes.Values)
            {
                real.Look = null;
            }
            if (this.realRenderer != null)
            {
                this.realRenderer.Show(new List<GameRenderer.Item>());
                this.realRenderer.ForgetTextures();
            }
            this.realItems.Clear();
        }

        // The numbers of the materials changed (shadersettings.xml), their pictures did not.
        internal void RenewRealLooks()
        {
            foreach (RealMesh real in this.realMeshes.Values)
            {
                real.Look = null;
            }
        }

        private void DropRealRenderer()
        {
            if (this.realStill != null)
            {
                this.realStill.Stop();
            }
            if (this.realRenderer == null)
            {
                return;
            }
            GameRenderer old = this.realRenderer;
            this.realRenderer = null;
            this.realItems.Clear();
            try
            {
                old.Show(new List<GameRenderer.Item>());
                foreach (RealMesh real in this.realMeshes.Values)
                {
                    if (real.Item != null)
                    {
                        GameRenderer.Release(real.Item);
                    }
                }
                old.Dispose();
            }
            catch (Exception)
            {
                // of a device that is gone
            }
            this.realMeshes.Clear();
        }

        private static System.Threading.Tasks.Task studio;

        // The studio's light, worked out once in the life of the program: begun when the program starts, so that no model waits for it.
        internal static void PrepareStudio()
        {
            if (studio == null)
            {
                studio = System.Threading.Tasks.Task.Factory.StartNew(delegate { GameScenery.Get(null, null); });
            }
        }

        // Waits for it rather than showing the simple look first (user 2026-12-16).
        private bool RealReady()
        {
            if (!this.IsRealistic)
            {
                return false;
            }
            try
            {
                PrepareStudio();
                studio.Wait();
                return true;
            }
            catch (AggregateException e)
            {
                ErrorLog.Write("realistic look", e.InnerException.Message, e.InnerException);
                this.RealFailed();
                return false;
            }
        }

        internal Action RealGone;               // the simple look is all there is: it needs its textures

        private void RealFailed()
        {
            this.realBroken = true;
            if (this.RealGone != null)
            {
                this.Viewport.BeginInvoke(this.RealGone);
            }
        }

        private void RealVisible(TreeNodeCollection nodes)
        {
            foreach (TreeNode node in nodes)
            {
                this.RealVisible(node.Nodes);
                ForzaMesh mesh = node.Tag as ForzaMesh;
                if (node.Checked && mesh != null && !mesh.Hidden && mesh.HasFaces && !this.undrawable.Contains(mesh))
                {
                    this.realShown.Add(mesh);
                }
            }
        }

        // What is on show, with the card's copies of the meshes that changed made again.
        private void RealCollect()
        {
            this.realShown.Clear();
            this.realPlain.Clear();
            this.RealVisible(this.Models.Nodes);
            foreach (TreeNode root in this.ExtraRoots)
            {
                this.RealVisible(root.Nodes);
            }
            List<ForzaMesh> gone = new List<ForzaMesh>();
            foreach (KeyValuePair<ForzaMesh, RealMesh> pair in this.realMeshes)
            {
                if (pair.Key.Vertices == null)
                {
                    gone.Add(pair.Key);
                }
            }
            foreach (ForzaMesh mesh in gone)
            {
                if (this.realMeshes[mesh].Item != null)
                {
                    GameRenderer.Release(this.realMeshes[mesh].Item);
                }
                this.realMeshes.Remove(mesh);
            }
            bool moved = false;
            List<GameRenderer.Item> items = new List<GameRenderer.Item>();
            foreach (ForzaMesh mesh in this.realShown)
            {
                RealMesh real;
                if (!this.realMeshes.TryGetValue(mesh, out real))
                {
                    this.realMeshes[mesh] = real = new RealMesh();
                }
                Bitmap image = mesh.ForceTexture ? this.GetMeshTexture(mesh) : null;
                bool dragged = mesh.PreviewVertices != null && mesh.PreviewVertices.Length > 0;
                bool look = real.Look == null || real.Forced != mesh.ForceTexture || real.SecondUv != mesh.UseSecondUV || real.Image != image || real.Unused != mesh.Unused || real.Material != mesh.MaterialName;
                if (look)
                {
                    real.Look = this.RealLookOf(mesh) ?? new RealLook();
                    real.Forced = mesh.ForceTexture;
                    real.SecondUv = mesh.UseSecondUV;
                    real.Image = image;
                    real.Unused = mesh.Unused;
                    real.Material = mesh.MaterialName;
                    if (image != null && real.Look.Material != null)
                    {
                        // Picked by hand: shown as it is.
                        GameMaterial plain = new GameMaterial();
                        plain.Colour = new GamePicture(image);
                        plain.ColourSecondUv = mesh.UseSecondUV;
                        plain.Rough = 0.6f;
                        real.Look.Material = plain;
                    }
                }
                if (real.Look.Material == null)
                {
                    this.realPlain.Add(mesh);
                    continue;
                }
                if (look || real.Item == null || dragged || real.Dragged || real.Vertices != mesh.Vertices || real.Indices != mesh.Indices || real.Edition != mesh.Edition)
                {
                    if (real.Item != null)
                    {
                        GameRenderer.Release(real.Item);
                    }
                    real.Item = null;
                    real.Item = this.realRenderer.Make(mesh, real.Look.Material, (real.Look.Baked != null && real.Look.Baked.Length == mesh.Vertices.Length) ? real.Look.Baked : null);
                    real.Vertices = mesh.Vertices;
                    real.Indices = mesh.Indices;
                    real.Edition = mesh.Edition;
                    real.Dragged = dragged;
                }
                moved |= real.Placed != mesh.PreviewTransform;
                real.Placed = mesh.PreviewTransform;
                items.Add(real.Item);
            }
            bool same = items.Count == this.realItems.Count;
            for (int i = 0; same && i < items.Count; i++)
            {
                same = items[i] == this.realItems[i];
            }
            if (!same)
            {
                this.realItems = items;
                this.realRenderer.Show(items);
                this.RealFloor();
            }
            else if (moved)
            {
                this.realRenderer.Moved();
            }
        }

        // The studio's floor. It stays where it is while a part is dragged.
        private void RealFloor()
        {
            Vector3 min = new Vector3(float.MaxValue), max = new Vector3(float.MinValue);
            foreach (GameRenderer.Item item in this.realItems)
            {
                min = Vector3.Min(min, item.Min);
                max = Vector3.Max(max, item.Max);
            }
            this.realGroundAt = this.RealGround ?? ((min.X <= max.X) ? min.Y : 0f);
            this.realUnder = (min.X <= max.X) ? new Vector2((min.X + max.X) * 0.5f, (min.Z + max.Z) * 0.5f) : Vector2.Zero;
            this.realRenderer.SetGround(this.realGroundAt, this.realUnder);
        }

        private static Vector3 RealColour(Vector3 shown)
        {
            return new Vector3((float) Math.Pow(shown.X, 2.2), (float) Math.Pow(shown.Y, 2.2), (float) Math.Pow(shown.Z, 2.2));
        }

        // better: nothing moved, one more picture to average with those before.
        private void DrawRealistic(bool better)
        {
            this.realDrawing = true;
            if (this.realRenderer == null)
            {
                this.realRenderer = new GameRenderer(IntPtr.Zero, this.Viewport.Width, this.Viewport.Height);
                this.realRenderer.SetScenery(GameScenery.Ready(null, null));
                better = false;
            }
            this.realRenderer.Resize(this.Viewport.Width, this.Viewport.Height);
            if (!better)
            {
                this.RealCollect();
                if (this.RealGround.HasValue && this.RealGround.Value != this.realGroundAt)
                {
                    this.RealFloor();
                }
            }
            this.realRenderer.Brighter = this.RealBrighter;
            this.realRenderer.Paint = RealColour(this.bodyColor);
            this.realRenderer.SetLamps(this.HeadLamps, this.BrakeLamps);
            this.realRenderer.Draw(this.Camera, !better);

            this.canvas.Begin(new Microsoft.Xna.Framework.Graphics.Color(75, 75, 70, 255), this.Camera.View, this.Camera.Projection, EyeOf(this.Camera.View), this.Camera.ForwardDirection);
            this.realRenderer.ShowOn(this.canvas.Target);
            this.canvas.Bind();
            foreach (ForzaMesh mesh in this.realShown)
            {
                RealMesh real;
                if (this.realMeshes.TryGetValue(mesh, out real) && real.Item != null && (!real.Look.Material.Blended || real.Look.Material.Cutout))
                {
                    this.canvas.Depth(mesh, mesh.PreviewTransform);
                }
            }
            this.DrawGrid(10, 1f, this.realGroundAt);
            this.RealMarks();
            this.DrawOver();
            this.canvas.End();
            this.realDrawing = false;
            if (this.realRenderer.Unfinished)
            {
                this.RealLater();
            }
        }

        // Frozen parts grey, the selection orange, the part being edited red, over their materials.
        private void RealMarks()
        {
            foreach (ForzaMesh mesh in this.realPlain)
            {
                MeshStyle plain = new MeshStyle();
                plain.Diffuse = new Vector3(0.5f);
                plain.Specular = new Vector3(0.2f);
                plain.SpecularPower = 25f;
                plain.Alpha = 1f;
                plain.Texture = this.GetMeshTexture(mesh);
                this.canvas.Mesh(mesh, mesh.PreviewTransform, plain, false, false);
            }
            foreach (ForzaMesh mesh in this.realShown)
            {
                if (!mesh.Frozen && !mesh.Selected && !mesh.Highlight)
                {
                    continue;
                }
                MeshStyle style = new MeshStyle();
                style.SpecularPower = 25f;
                style.Over = true;
                if (mesh.Frozen)
                {
                    style.Diffuse = new Vector3(0.32f, 0.32f, 0.35f);
                    style.Specular = new Vector3(0.2f);
                    style.Alpha = 1f;
                }
                if (mesh.Selected)
                {
                    style.Diffuse = new Vector3(0.75f, 0.40f, 0.10f);
                    style.Emissive = new Vector3(0.50f, 0.20f, 0f);
                    style.Alpha = 0.75f;
                }
                else if (mesh.Highlight)
                {
                    style.Diffuse = new Vector3(0.80f, 0.15f, 0.12f);
                    style.Emissive = new Vector3(0.25f, 0.03f, 0.02f);
                    style.Alpha = 0.45f;
                }
                this.canvas.Mesh(mesh, mesh.PreviewTransform, style, false, false);
            }
        }

        private void RealLater()
        {
            if (this.realStill == null)
            {
                this.realStill = new Timer();
                this.realStill.Interval = 15;
                this.realStill.Tick += delegate
                {
                    if (this.realRenderer == null || this.canvas == null || !this.realRenderer.Unfinished || !this.IsRealistic || this.loading > 0 || !this.Viewport.Visible
                        || (this.retry != null && this.retry.Enabled))
                    {
                        this.realStill.Stop();
                        return;
                    }
                    if (Gpu.Busy)
                    {
                        return;
                    }
                    try
                    {
                        Gpu.Work(delegate { this.DrawRealistic(true); });
                    }
                    catch (Exception e)
                    {
                        this.realStill.Stop();
                        this.Failed(e);
                    }
                };
            }
            this.realStill.Start();
        }
    }
}
