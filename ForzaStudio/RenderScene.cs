/*
    This is applicate to all source code of all project
    
    Forza Studio: Forza Motorsport resource extraction tool.

    Copyright (C) 2012 Mike Davis (http://codeescape.com/)

    Permission is hereby granted, free of charge, to any person 
    obtaining a copy of this software and associated documentation
    files (the "Software"), to deal in the Software without restriction,
    including without limitation the rights to use, copy, modify, merge,
    publish, distribute, sublicense, and/or sell copies of the Software,
    and to permit persons to whom the Software is furnished to do so,
    subject to the following conditions:

    The above copyright notice and this permission notice shall be included 
    in all copies or substantial portions of the Software.

    THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS
    OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
    FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL
    THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
    LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING
    FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER
    DEALINGS IN THE SOFTWARE.
*/

namespace ForzaStudio
{
    using Microsoft.Xna.Framework;
    using Microsoft.Xna.Framework.Graphics;
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Windows.Forms;
    using Color = Microsoft.Xna.Framework.Graphics.Color;

    public partial class RenderScene : IDisposable
    {
        private EditorCanvas canvas;
        private bool GraphicsDisabled;

        public RenderScene(ref TreeView models, ref Panel viewport)
        {
            if ((models == null) || (viewport == null))
            {
                throw new ArgumentNullException();
            }
            this.Viewport = viewport;
            this.Models = models;
            this.Camera = new ForzaStudio.Camera(viewport);
            try
            {
                this.InitializeGraphicsDevice();
                this.Update(true);
            }
            catch (Exception)
            {
                this.GraphicsDisabled = true;
                MessageBox.Show("Graphics card incompatibility detected. The model viewport will remain disabled.");
            }
        }

        // Display images per mesh; the canvas keeps their copies on the card.
        // Materials drawn from the game's shader classes (ShaderLook) instead of one flat grey.
        public bool UseShaderLook = true;
        public Vector3? BodyColorOverride;   // colour picked from the viewport menu; replaces Viewer.BodyColor until reset
        private bool drawGlass;
        private Vector3 bodyColor = new Vector3(140f / 255f, 140f / 255f, 140f / 255f);   // paint materials without a texture

        private Dictionary<ForzaMesh, Bitmap> meshImages = new Dictionary<ForzaMesh, Bitmap>();

        public void SetMeshTexture(ForzaMesh mesh, Bitmap image)
        {
            if (image == null)
            {
                this.meshImages.Remove(mesh);
            }
            else
            {
                this.meshImages[mesh] = image;
            }
        }

        public void ClearTextures()
        {
            this.ForgetRealLooks();
            this.undrawable.Clear();
            this.meshImages.Clear();
        }

        // Call when the bitmaps passed to SetMeshTexture are disposed or replaced.
        public void ReleaseGpuTextures()
        {
            this.ForgetRealLooks();
            if (this.canvas != null)
            {
                this.canvas.ForgetTextures();
            }
        }

        private Bitmap GetMeshTexture(ForzaMesh mesh)
        {
            Bitmap image;
            return this.meshImages.TryGetValue(mesh, out image) ? image : null;
        }

        public void Dispose()
        {
            this.StopRetrying();
            this.DropCanvas();
        }

        private void DropCanvas()
        {
            this.DropRealRenderer();
            if (this.canvas != null)
            {
                EditorCanvas old = this.canvas;
                this.canvas = null;
                try
                {
                    old.Dispose();
                }
                catch (Exception)
                {
                    // of a device that is gone
                }
            }
        }

        // Nodes drawn with the tree but not in it: the other model files of the car in the game LOD preview
        // (ArchiveEditorForm.GameLod). Read-only: no tool picks or edits them.
        public readonly List<TreeNode> ExtraRoots = new List<TreeNode>();

        private int perfVertices;   // vertices drawn this frame (all passes), for the [perf] log

        private void DrawAllModels(FillMode fill)
        {
            this.DrawCheckedModels(this.Models.Nodes, fill);
            foreach (TreeNode root in this.ExtraRoots)
            {
                this.DrawCheckedModels(root.Nodes, fill);
            }
        }

        private void DrawCheckedModels(TreeNodeCollection nodes, FillMode fill)
        {
            foreach (TreeNode node in nodes)
            {
                this.DrawCheckedModels(node.Nodes, fill);
                if ((node.Checked && (node.Tag != null)) && (node.Tag.GetType() == typeof(ForzaMesh)) && !(node.Tag as ForzaMesh).Hidden)
                {
                    ForzaMesh mesh = node.Tag as ForzaMesh;
                    if (this.undrawable.Contains(mesh)) { continue; }
                    ShaderLookValues look = default(ShaderLookValues);
                    bool styled = fill == FillMode.Solid && this.UseShaderLook;
                    if (styled)
                    {
                        // engine passes (shadow, depth...) and the black fallback stay visible as plain parts
                        look = ShaderLook.Look(ShaderLook.For(mesh.Technique ?? mesh.MaterialName));
                        if (look.Kind == ShaderKind.Pass) { look = ShaderLook.Look(ShaderKind.Generic); }
                        look = ShaderLook.Apply(look, mesh.Settings);
                        if (mesh.Unused) { look = ShaderLook.Look(ShaderKind.Missing); }
                        if ((look.Alpha < 1f) != this.drawGlass) { continue; }
                    }
                    else if (this.drawGlass)
                    {
                        continue;
                    }
                    this.drawing = mesh;
                    // Paint (body) shows its nodamage texture too (nodamage_LOD0 on LOD 0), tinted by the paint colour below.
                    Bitmap texture = (fill == FillMode.Solid && (!styled || look.UseTexture || mesh.ForceTexture || look.Kind == ShaderKind.Glass || look.Kind == ShaderKind.Paint)) ? this.GetMeshTexture(mesh) : null;
                    bool paintTexture = styled && look.Kind == ShaderKind.Paint && texture != null && !mesh.ForceTexture;
                    if (mesh.Frozen && fill == FillMode.Solid)
                    {
                        texture = null;
                    }
                    bool glassTexture = styled && look.Kind == ShaderKind.Glass && texture != null;
                    if (glassTexture && !look.OpacitySet) { look.Alpha = Math.Max(look.Alpha, ShaderLookValues.TexturedGlassAlpha); }
                    MeshStyle style = new MeshStyle();
                    style.Texture = texture;
                    style.Alpha = styled ? look.Alpha : 1f;
                    style.Emissive = styled ? new Vector3(look.Emissive.X, look.Emissive.Y, look.Emissive.Z) : Vector3.Zero;
                    style.Specular = styled ? new Vector3(look.Specular.X, look.Specular.Y, look.Specular.Z) : new Vector3(0.55f, 0.55f, 0.55f);
                    style.SpecularPower = styled ? look.SpecularPower : 25f;
                    if (fill == FillMode.Solid)
                    {
                        // A colour picked from the viewport menu wins over the car's shadersettings PaintColor.
                        bool picked = styled && look.Kind == ShaderKind.Paint && this.BodyColorOverride.HasValue;
                        style.Diffuse = (texture != null && !paintTexture) ? Vector3.One : picked ? this.bodyColor : (styled && look.HasPaintColor) ?new Vector3(look.PaintColor.X, look.PaintColor.Y, look.PaintColor.Z) : ((styled && look.Kind == ShaderKind.Paint) ? this.bodyColor : new Vector3(140f / 255f, 140f / 255f, 140f / 255f));
                        if (styled && !(glassTexture && !look.GlassTinted) && !(mesh.ForceTexture && texture != null))
                        {
                            style.Diffuse *= new Vector3(look.Diffuse.X, look.Diffuse.Y, look.Diffuse.Z);
                        }
                        if (mesh.ForceTexture && texture != null)
                        {
                            // A texture picked by hand is shown as it is: no glow on top (gauges, LEDs and lights are
                            // emissive and would wash it out to white), no tint from the material.
                            style.Emissive = Vector3.Zero;
                        }
                        if (mesh.Frozen)
                        {
                            style.Diffuse = new Vector3(0.32f, 0.32f, 0.35f);
                        }
                        if (mesh.Selected)
                        {
                            // Selected in the tree: orange and glowing, whatever the material looks like.
                            style.Diffuse = style.Diffuse * new Vector3(1f, 0.6f, 0.2f) + new Vector3(0.25f, 0.1f, 0f);
                            style.Emissive = new Vector3(0.55f, 0.22f, 0f);
                        }
                        if (mesh.Highlight)
                        {
                            // Part being edited: Forza red tint.
                            style.Diffuse *= new Vector3(1f, 0.45f, 0.4f);
                        }
                    }
                    mesh.UvScale = (styled && !mesh.ForceTexture) ? look.UvScale : 0f;
                    if (mesh.Vertices != null) { this.perfVertices += mesh.Vertices.Length; }   // [perf] verts per frame
                    style.Reflection = styled ? ShaderLook.Reflectivity(look.Kind) : 0f;
                    this.canvas.Mesh(mesh, mesh.PreviewTransform * this.Camera.World, style, fill == FillMode.WireFrame, false);
                    this.drawing = null;
                }
            }
        }

        // Floor grid on the XZ plane (Y is up) with the X axis in red and the Z axis in blue.
        private void DrawGrid(int size, float spacing, float height = 0f)
        {
            Color gridColor = this.realDrawing ? new Color(62, 62, 60, 255) : new Color(105, 105, 100, 255);      // on the studio's light floor
            Color xColor = new Color(170, 60, 60, 255);
            Color zColor = new Color(60, 90, 180, 255);
            float x = (size * spacing) / 2f;
            List<VertexPositionColor> lines = new List<VertexPositionColor>();
            for (int i = 0; i <= size; i++)
            {
                float z = -x + (i * spacing);
                bool axis = Math.Abs(z) < (spacing / 2f);
                Color along = axis ? xColor : gridColor;
                Color across = axis ? zColor : gridColor;
                lines.Add(new VertexPositionColor(new Vector3(-x, height, z), along));
                lines.Add(new VertexPositionColor(new Vector3(x, height, z), along));
                lines.Add(new VertexPositionColor(new Vector3(z, height, -x), across));
                lines.Add(new VertexPositionColor(new Vector3(z, height, x), across));
            }
            this.canvas.Lines(lines.ToArray(), false);
        }

        // X (red), Y (green) and Z (blue) axes from the origin, drawn over the model so they stay visible.
        private void DrawAxes(float length)
        {
            Color red = new Color(235, 70, 70, 255);
            Color green = new Color(90, 210, 90, 255);
            Color blue = new Color(80, 130, 255, 255);
            VertexPositionColor[] lines = new VertexPositionColor[]
            {
                new VertexPositionColor(Vector3.Zero, red), new VertexPositionColor(new Vector3(length, 0f, 0f), red),
                new VertexPositionColor(Vector3.Zero, green), new VertexPositionColor(new Vector3(0f, length, 0f), green),
                new VertexPositionColor(Vector3.Zero, blue), new VertexPositionColor(new Vector3(0f, 0f, length), blue)
            };
            this.canvas.Lines(lines, true);
        }

        private bool resizeLate;                    // asked for in the middle of a picture: done before the next one

        // The panel has another size, or the viewport shows nothing any more.
        public void ResetGraphicsDevice()
        {
            if (Gpu.Postponed(this.Viewport))
            {
                this.resizeLate = true;
                return;
            }
            this.resizeLate = false;
            try
            {
                if (this.canvas != null && !this.recovering)
                {
                    this.canvas.Resize(this.Viewport.Width, this.Viewport.Height);
                }
                else
                {
                    this.InitializeGraphicsDevice();
                }
            }
            catch (Exception e)
            {
                if (this.recovering)
                {
                    throw;
                }
                this.Failed(e);
                return;
            }
            this.Update(true);
        }

        private void InitializeGraphicsDevice()
        {
            this.DropCanvas();
            if (!this.GraphicsDisabled)
            {
                Gpu.Work(delegate { this.canvas = new EditorCanvas(this.Viewport.Handle, this.Viewport.Width, this.Viewport.Height); });
            }
        }

        // What the viewport shows.
        public Bitmap Picture()
        {
            return (this.canvas != null) ? this.canvas.Picture() : null;
        }

        // While a model loads every panel (textures, cameras, collision, exhaust, driver, gauges) asks for a redraw of its
        // own, and each Present waits for the monitor: a dozen frames nobody sees. Between BeginLoad and EndLoad nothing is
        // drawn; EndLoad draws the finished model once.
        private int loading;

        public void BeginLoad()
        {
            this.loading++;
        }

        public void EndLoad()
        {
            if (this.loading > 0 && --this.loading == 0)
            {
                this.Update(true);
            }
        }

        private static Vector3 EyeOf(Matrix view)
        {
            return Matrix.Invert(view).Translation;
        }

        public void Update(bool forceRedraw = false)
        {
            if (this.retry != null && this.retry.Enabled && !this.recovering)
            {
                return;     // the device is gone: the timer tries again
            }
            if (Gpu.Busy)
            {
                if (forceRedraw || this.Camera.HasChanged)
                {
                    Gpu.Postponed(this.Viewport);
                }
                return;
            }
            if (this.resizeLate)
            {
                this.ResetGraphicsDevice();     // it draws too
                return;
            }
            try
            {
                if (!this.GraphicsDisabled)
                {
                    this.Camera.Update((float) this.Viewport.Width, (float) this.Viewport.Height);
                    if (this.loading > 0)
                    {
                        return;
                    }
                    if (forceRedraw || this.Camera.HasChanged)
                    {
                        if (this.canvas == null)
                        {
                            throw new InvalidOperationException("there is no graphics device");
                        }
                        int[] rgb = AppSettings.GetRgb("Viewer.BodyColor", "8C8C8C");   // ForzaStudio.ini [App], Tools > Settings > Viewer
                        this.bodyColor = this.BodyColorOverride.HasValue ? this.BodyColorOverride.Value : new Vector3(rgb[0] / 255f, rgb[1] / 255f, rgb[2] / 255f);
                        System.Diagnostics.Stopwatch perfFrame = PerfLog.Enabled ? PerfLog.Start() : null;
                        this.perfVertices = 0;
                        Gpu.Work(delegate
                        {
                            if (this.RealReady())
                            {
                                this.DrawRealistic(false);
                                if (perfFrame != null)
                                {
                                    PerfLog.Frame(perfFrame.Elapsed.TotalMilliseconds, this.perfVertices);
                                }
                            }
                            else
                            {
                                this.DrawSimple(perfFrame);
                            }
                        });
                    }
                }
            }
            catch (Exception e)
            {
                this.lastFailed = true;
                this.Failed(e);
            }
        }

        // Flat colours and the materials' textures, no studio.
        private void DrawSimple(System.Diagnostics.Stopwatch perfFrame)
        {
            this.canvas.Begin(new Color(75, 75, 70, 255), this.Camera.View, this.Camera.Projection, EyeOf(this.Camera.View), this.Camera.ForwardDirection);
            this.DrawGrid(10, 1f);
            this.drawGlass = false;
            this.DrawAllModels(FillMode.Solid);
            if (this.UseShaderLook)
            {
                // translucent parts last, without writing depth
                this.drawGlass = true;
                this.DrawAllModels(FillMode.Solid);
                this.drawGlass = false;
            }
            this.DrawOver();
            if (perfFrame != null)
            {
                PerfLog.Frame(perfFrame.Elapsed.TotalMilliseconds, this.perfVertices);
            }
            this.canvas.End();
        }

        // What goes over the model: wireframe, axes, the tools' marks.
        private void DrawOver()
        {
            if (this.ShowWireframe)
            {
                this.DrawAllModels(FillMode.WireFrame);
            }
            this.DrawAxes(1f);
            if (this.OverlayFaces != null && this.OverlayFaces.Length >= 3)
            {
                this.canvas.Faces(this.OverlayFaces);
            }
            if (this.OverlayPoints != null && this.OverlayPoints.Length >= 1)
            {
                this.canvas.Dots(this.OverlayPoints, 4f, false);      // hidden by the model in front of them
            }
            if (this.Overlay != null && this.Overlay.Length >= 2)
            {
                this.canvas.Lines(this.Overlay, true);
            }
            if (this.OverlayPointsOnTop != null && this.OverlayPointsOnTop.Length >= 1)
            {
                this.canvas.Dots(this.OverlayPointsOnTop, 7f, true);
            }
        }

        // ---- a frame that failed ----
        // Until 2026-12-16 the exception was dropped here: after a lost device (the driver restarted, the PC asleep) every later
        // frame failed too and the
        // viewport stayed dead until it was resized. Now the reason goes to errors.log, a mesh that cannot be drawn is left
        // out, and the device is made again, at once and then every half second while that does not work.

        private ForzaMesh drawing;                  // the mesh DrawCheckedModels is at
        private readonly HashSet<ForzaMesh> undrawable = new HashSet<ForzaMesh>();
        private bool recovering;
        private Timer retry;
        private string lastFailure;

        private void Failed(Exception e)
        {
            bool lost = this.canvas == null || this.canvas.Gpu.Dead || this.canvas.Gpu.Device.DeviceRemovedReason.Failure;
            ForzaMesh mesh = this.drawing;
            this.drawing = null;
            bool real = this.realDrawing;
            this.realDrawing = false;
            if (real && this.recovering && !lost)
            {
                this.RealFailed();     // on a device just made too: the simple look, which draws
            }
            string failure = e.GetType().Name + ": " + e.Message + ((mesh != null) ? " (" + mesh.Name + ")" : "");
            if (failure != this.lastFailure)
            {
                this.lastFailure = failure;
                ErrorLog.Write("viewport", failure, e);
            }
            // Only when it fails on a device just made: the first time the fault may be an earlier frame's.
            if (this.recovering && !lost && mesh != null && !(e is OutOfMemoryException))
            {
                this.undrawable.Add(mesh);
            }
            if (this.recovering)
            {
                return;     // the call that is making the device again goes on
            }
            this.recovering = true;
            try
            {
                for (int attempt = 0; attempt < 4; attempt++)
                {
                    this.lastFailed = false;
                    if (lost || attempt > 1)
                    {
                        Gpu.Forget();
                    }
                    this.ResetGraphicsDevice();
                    if (!this.lastFailed)
                    {
                        this.StopRetrying();
                        return;
                    }
                }
            }
            catch (Exception again)
            {
                if (again.GetType().Name != this.lastFailure)
                {
                    this.lastFailure = again.GetType().Name;
                    ErrorLog.Write("viewport", "the device could not be made again", again);
                }
            }
            finally
            {
                this.recovering = false;
            }
            this.RetryLater();
        }

        private bool lastFailed;

        private void RetryLater()
        {
            if (this.retry == null)
            {
                this.retry = new Timer();
                this.retry.Interval = 500;
                this.retry.Tick += delegate
                {
                    this.StopRetrying();
                    if (!this.Viewport.IsDisposed)
                    {
                        this.Update(true);
                    }
                };
            }
            this.retry.Stop();
            this.retry.Start();
        }

        private void StopRetrying()
        {
            if (this.retry != null)
            {
                this.retry.Stop();
            }
        }

        public ForzaStudio.Camera Camera { get; private set; }

        public TreeView Models { get; private set; }

        public bool ShowWireframe { get; set; }

        // Line pairs drawn over the model (no depth test), e.g. the cockpit camera markers.
        public VertexPositionColor[] Overlay { get; set; }

        // Triangles drawn over the model with blending (their colour carries the alpha), e.g. the selected faces.
        public VertexPositionColor[] OverlayFaces { get; set; }

        // Dots a few pixels wide: the mesh's points (depth tested) and the selected ones (always on top).
        public VertexPositionColor[] OverlayPoints { get; set; }

        public VertexPositionColor[] OverlayPointsOnTop { get; set; }

        public Panel Viewport { get; private set; }
    }
}

