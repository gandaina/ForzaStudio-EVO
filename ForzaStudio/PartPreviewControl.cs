namespace ForzaStudio
{
    using Microsoft.Xna.Framework;
    using Microsoft.Xna.Framework.Graphics;
    using System;
    using System.Collections.Generic;
    using System.Windows.Forms;

    // Copy Part From Another Car: the source car in a small viewport next to the part list, drawn like the editor's
    // viewport (RenderScene: materials, lights; no textures, user 2026-11-16), with the highlighted and ticked parts
    // shown as selected (orange). Mouse as in the viewport: left drag or Alt + middle drag turns, middle drag moves,
    // the wheel zooms.
    public sealed class PartPreviewControl : Panel
    {
        private readonly TreeView models = new TreeView();     // never shown: the scene draws its ticked meshes
        private readonly Dictionary<string, List<ForzaMesh>> partMeshes = new Dictionary<string, List<ForzaMesh>>(StringComparer.Ordinal);
        private RenderScene scene;
        private Vector3 center;
        private float radius = 1f;
        private System.Drawing.Point lastMouse;
        private readonly Label note = new Label();
        private const string Help = "  Drag: turn   Middle drag: move   Wheel: zoom   I: part only   F: frame";

        // "Part only" (user 2026-11-17): the other parts get ForzaMesh.Hidden, so the scene simply skips them (no
        // reload, fewer draws), and the camera frames the chosen parts. Kept while the dialog is open.
        private readonly Dictionary<string, Microsoft.Xna.Framework.BoundingBox> partBounds = new Dictionary<string, Microsoft.Xna.Framework.BoundingBox>(StringComparer.Ordinal);
        private readonly HashSet<string> wanted = new HashSet<string>(StringComparer.Ordinal);
        private readonly CheckBox partOnlyBox = new CheckBox();
        private readonly Button frameButton = new Button();
        private Vector3 carCenter;
        private float carRadius = 1f;

        // Fix material window (user 2026-11-29): textures on the parts, no orange selection, the part alone, and a mesh's
        // material swapped for a look at a fix. The bitmaps belong to the caller (its cache), not to this control.
        public delegate System.Drawing.Bitmap TextureFor(string material, bool lod0);

        public bool Highlight = true;           // the chosen parts in orange (Copy Part); false: drawn as they are
        private TextureFor textureFor;
        private Func<string, Dictionary<string, float[]>> settingsFor;
        private string modelName;
        private readonly Dictionary<ForzaMesh, System.Drawing.Bitmap> meshImages = new Dictionary<ForzaMesh, System.Drawing.Bitmap>();
        private readonly Dictionary<ForzaMesh, string> ownTechnique = new Dictionary<ForzaMesh, string>();

        // Fix material window (user 2026-11-29, "mi fa vedere tutto il cockpit"): with Part only, only the meshes of this
        // material in the chosen parts are drawn and framed (null: every mesh of the parts).
        public string OnlyMaterial;
        private readonly Dictionary<ForzaMesh, Microsoft.Xna.Framework.BoundingBox> meshBounds = new Dictionary<ForzaMesh, Microsoft.Xna.Framework.BoundingBox>();

        // Meshes of a part's other LODs (FH traffic main models have exhaustLa_LOD1 / _LOD2 / _LOD3...): never drawn with the car,
        // only when the row's material (OnlyMaterial) is theirs (user 2026-11-30: the Fix material window showed the LOD 0
        // placeholder triangles for every _LODn row).
        private readonly HashSet<ForzaMesh> otherLod = new HashSet<ForzaMesh>();

        private bool Shown(string part, ForzaMesh mesh)
        {
            if (this.otherLod.Contains(mesh))
            {
                return this.wanted.Contains(part) && this.OnlyMaterial != null && string.Equals(mesh.MaterialName, this.OnlyMaterial, StringComparison.OrdinalIgnoreCase);
            }
            return this.wanted.Contains(part) && (this.OnlyMaterial == null || string.Equals(mesh.MaterialName, this.OnlyMaterial, StringComparison.OrdinalIgnoreCase));
        }

        // WS_CLIPCHILDREN: the 3D frame is presented around the help bar and the buttons, not over them (the help bar
        // showed old pixels of other controls mixed with its text, user screenshot 2026-11-29).
        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.Style |= 0x02000000;
                return cp;
            }
        }

        public bool PartOnly
        {
            get { return this.partOnlyBox.Checked; }
            set { this.partOnlyBox.Checked = value; }
        }

        // The car's main model with a texture on each mesh (textureFor: the material's colour texture, or null).
        public void LoadModel(string name, byte[] data, Func<string, Dictionary<string, float[]>> settingsFor, TextureFor textureFor)
        {
            this.LoadModel(name, data, settingsFor, textureFor, null, null);
        }

        public void LoadModel(string name, byte[] data, Func<string, Dictionary<string, float[]>> settingsFor, TextureFor textureFor, string moreName, byte[] moreData)
        {
            this.textureFor = textureFor;
            this.LoadModel(name, data, settingsFor, moreName, moreData);
        }

        // The meshes of these parts drawn with material 'material' (its shader look, settings and texture) in place of
        // their own 'own' one; material null: their own again.
        public void PreviewMaterial(IEnumerable<string> parts, string own, string material)
        {
            bool lod0 = this.modelName != null && this.modelName.EndsWith("_lod0.carbin", StringComparison.OrdinalIgnoreCase);
            foreach (string part in parts)
            {
                List<ForzaMesh> list;
                if (!this.partMeshes.TryGetValue(part, out list))
                {
                    continue;
                }
                foreach (ForzaMesh mesh in list)
                {
                    if (!string.Equals(mesh.MaterialName, own, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    string technique;
                    this.ownTechnique.TryGetValue(mesh, out technique);
                    mesh.Technique = (material != null) ? material : technique;
                    mesh.Settings = (this.settingsFor != null) ? this.settingsFor(mesh.Technique ?? mesh.MaterialName) : null;
                    System.Drawing.Bitmap image = (material != null && this.textureFor != null) ? this.textureFor(material, lod0) : null;
                    if (image == null && this.textureFor != null)
                    {
                        image = this.textureFor(mesh.MaterialName, lod0);   // a fix with no texture of its own keeps the part's
                    }
                    this.SetImage(mesh, image);
                }
            }
            this.Redraw();
        }

        private void SetImage(ForzaMesh mesh, System.Drawing.Bitmap image)
        {
            if (image == null)
            {
                this.meshImages.Remove(mesh);
            }
            else
            {
                this.meshImages[mesh] = image;
            }
            if (this.scene != null)
            {
                this.scene.SetMeshTexture(mesh, image);
            }
        }

        public PartPreviewControl()
        {
            this.SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.Opaque | ControlStyles.UserPaint | ControlStyles.Selectable, true);
            this.BackColor = System.Drawing.Color.FromArgb(75, 75, 70);
            this.note.Dock = DockStyle.Bottom;
            this.note.Height = 18;
            this.note.ForeColor = System.Drawing.Color.Gainsboro;
            this.note.BackColor = System.Drawing.Color.FromArgb(45, 45, 48);
            this.note.Text = Help;
            this.Controls.Add(this.note);

            System.Drawing.Color bar = System.Drawing.Color.FromArgb(45, 45, 48);
            this.partOnlyBox.Appearance = Appearance.Button;
            this.partOnlyBox.Text = "Part only";
            this.partOnlyBox.FlatStyle = FlatStyle.Flat;
            this.partOnlyBox.FlatAppearance.CheckedBackColor = System.Drawing.Color.FromArgb(200, 110, 30);
            this.partOnlyBox.BackColor = bar;
            this.partOnlyBox.ForeColor = System.Drawing.Color.Gainsboro;
            this.partOnlyBox.TextAlign = System.Drawing.ContentAlignment.MiddleCenter;
            this.partOnlyBox.SetBounds(6, 6, 78, 24);
            this.partOnlyBox.TabStop = false;
            this.partOnlyBox.CheckedChanged += (s, e) => this.ApplyPartOnly(true);
            this.frameButton.Text = "Frame";
            this.frameButton.FlatStyle = FlatStyle.Flat;
            this.frameButton.BackColor = bar;
            this.frameButton.ForeColor = System.Drawing.Color.Gainsboro;
            this.frameButton.SetBounds(88, 6, 60, 24);
            this.frameButton.TabStop = false;
            this.frameButton.Click += (s, e) => { this.FrameView(); this.Redraw(); };
            ToolTip tips = new ToolTip();
            tips.SetToolTip(this.partOnlyBox, "Show only the chosen part, framed (I)");
            tips.SetToolTip(this.frameButton, "Frame the chosen part, or the whole car (F)");
            this.Controls.Add(this.partOnlyBox);
            this.Controls.Add(this.frameButton);
        }

        // The car's model, every part at the lowest (most detailed) LOD it has in that file; in a main model (LODs 1-5 in the
        // game) LOD 1 and up first, LOD 0 only for a part with nothing else (FH traffic main models carry LOD 0 placeholder
        // triangles). The other LODs are loaded too, drawn only for their own material (otherLod). settingsFor gives a
        // technique's shadersettings values (the viewport's material look); may be null.
        public void LoadModel(string name, byte[] data, Func<string, Dictionary<string, float[]>> settingsFor)
        {
            this.LoadModel(name, data, settingsFor, null, null);
        }

        // 'moreData' (null: none): a second file of the same car, for the parts the first one does not have (at LOD 0 the hood, the
        // windscreen and the mirrors are in the _cockpit file).
        public void LoadModel(string name, byte[] data, Func<string, Dictionary<string, float[]>> settingsFor, string moreName, byte[] moreData)
        {
            this.DisposeMeshes();
            this.otherLod.Clear();
            this.settingsFor = settingsFor;
            this.modelName = name;
            bool lod0 = name.EndsWith("_lod0.carbin", StringComparison.OrdinalIgnoreCase);
            bool main = !lod0 && name.IndexOf("_cockpit", StringComparison.OrdinalIgnoreCase) < 0;
            TreeNode root = new TreeNode("car");
            Vector3 min = new Vector3(float.MaxValue), max = new Vector3(float.MinValue);
            using (ForzaCarBin bin = new ForzaCarBin(name, data))
            using (ForzaCarBin more = (moreData == null) ? null : new ForzaCarBin(moreName, moreData))
            {
                List<ForzaCarSection> sections = new List<ForzaCarSection>(bin.Sections);
                foreach (ForzaCarSection extra in (more == null) ? new ForzaCarSection[0] : more.Sections)
                {
                    if (!Array.Exists(bin.Sections, delegate(ForzaCarSection own) { return own.Name.Equals(extra.Name, StringComparison.OrdinalIgnoreCase); }))
                    {
                        sections.Add(extra);
                    }
                }
                for (int s = 0; s < sections.Count; s++)
                {
                    ForzaCarSection section = sections[s];
                    int best = int.MaxValue;
                    int bestAboveZero = int.MaxValue;
                    foreach (ForzaCarSubSection sub in section.SubSections)
                    {
                        best = Math.Min(best, sub.Lod);
                        if (sub.Lod > 0)
                        {
                            bestAboveZero = Math.Min(bestAboveZero, sub.Lod);
                        }
                    }
                    if (main && bestAboveZero != int.MaxValue)
                    {
                        best = bestAboveZero;
                    }
                    for (int k = 0; k < section.SubSections.Length; k++)
                    {
                        ForzaCarSubSection sub = section.SubSections[k];
                        if (sub.Indices == null || sub.Vertices == null)
                        {
                            continue;
                        }
                        bool other = sub.Lod != best;
                        ForzaMesh mesh = new ForzaMesh(section.Name + "_" + sub.Name, sub.Name, sub.Indices, sub.Vertices);
                        mesh.SectionIndex = s;
                        mesh.SubIndex = k;
                        mesh.Technique = ShaderSettings.TechniqueName(sub.Name, name);
                        mesh.Settings = (settingsFor != null) ? settingsFor(mesh.Technique ?? mesh.MaterialName) : null;
                        this.ownTechnique[mesh] = mesh.Technique;
                        if (this.textureFor != null)
                        {
                            this.SetImage(mesh, this.textureFor(mesh.MaterialName, lod0));
                        }
                        TreeNode node = new TreeNode(sub.Name);
                        node.Tag = mesh;
                        node.Checked = true;
                        root.Nodes.Add(node);
                        List<ForzaMesh> list;
                        if (!this.partMeshes.TryGetValue(section.Name, out list))
                        {
                            list = new List<ForzaMesh>();
                            this.partMeshes[section.Name] = list;
                        }
                        list.Add(mesh);
                        Microsoft.Xna.Framework.BoundingBox own = new Microsoft.Xna.Framework.BoundingBox(new Vector3(float.MaxValue), new Vector3(float.MinValue));
                        foreach (ForzaVertex v in sub.Vertices)
                        {
                            own.Min = Vector3.Min(own.Min, v.position);
                            own.Max = Vector3.Max(own.Max, v.position);
                        }
                        this.meshBounds[mesh] = own;
                        if (other)
                        {
                            this.otherLod.Add(mesh);
                            mesh.Hidden = true;
                            continue;   // not in the part's box nor the car's framing
                        }
                        Microsoft.Xna.Framework.BoundingBox box;
                        if (!this.partBounds.TryGetValue(section.Name, out box))
                        {
                            box = new Microsoft.Xna.Framework.BoundingBox(new Vector3(float.MaxValue), new Vector3(float.MinValue));
                        }
                        foreach (ForzaVertex v in sub.Vertices)
                        {
                            box.Min = Vector3.Min(box.Min, v.position);
                            box.Max = Vector3.Max(box.Max, v.position);
                        }
                        this.partBounds[section.Name] = box;
                        foreach (ForzaVertex v in sub.Vertices)
                        {
                            min = Vector3.Min(min, v.position);
                            max = Vector3.Max(max, v.position);
                        }
                    }
                }
            }
            this.models.Nodes.Clear();
            this.models.Nodes.Add(root);
            if (this.KeepView && this.turned)
            {
                this.ApplyPartOnly(false);
                return;
            }
            if (this.partMeshes.Count > 0)
            {
                this.center = (min + max) * 0.5f;
                this.radius = Math.Max(0.01f, (max - min).Length() * 0.5f);
            }
            this.carCenter = this.center;
            this.carRadius = this.radius;
            this.FocusCamera();
            this.ApplyPartOnly(true);
        }

        // The parts shown as selected (orange); the others as the viewport draws them.
        public void ShowParts(IEnumerable<string> names)
        {
            HashSet<string> wanted = this.wanted;
            wanted.Clear();
            wanted.UnionWith(names);
            List<string> missing = new List<string>();
            foreach (string name in wanted)
            {
                if (!this.partMeshes.ContainsKey(name))
                {
                    missing.Add(name);
                }
            }
            foreach (KeyValuePair<string, List<ForzaMesh>> pair in this.partMeshes)
            {
                foreach (ForzaMesh mesh in pair.Value)
                {
                    mesh.Selected = this.Highlight && wanted.Contains(pair.Key);
                }
            }
            this.note.Text = (missing.Count > 0) ? "  Not in the main model (lod0 / cockpit only?): " + string.Join(", ", missing.ToArray()) : Help;
            // the framing follows the list only in "Part only"; the whole car view is left where the user put it
            this.ApplyPartOnly(this.partOnlyBox.Checked);
        }

        // Seats / steering wheel window (user 2026-12-26): a model loaded again leaves the view where the user put it.
        public bool KeepView;
        public bool PlainSelected;          // ShowOnly: the orange part without its texture (orange on black cloth stays black)
        private bool turned;

        // These parts framed, now and with F, seen in that direction (degrees; azimuth 270: toward -Z, the nose of an FM4 car). near
        // under 1: closer than it takes to see them whole, so the view is inside the cabin.
        public void FrameParts(ICollection<string> names, float azimuth, float elevation, float near)
        {
            this.EnsureScene();
            if (this.scene != null)
            {
                this.scene.Camera.LookTo(new Vector2(MathHelper.ToRadians(azimuth), MathHelper.ToRadians(elevation)));
            }
            Vector3 min = new Vector3(float.MaxValue), max = new Vector3(float.MinValue);
            foreach (KeyValuePair<string, Microsoft.Xna.Framework.BoundingBox> part in this.partBounds)
            {
                if (names.Contains(part.Key))
                {
                    min = Vector3.Min(min, part.Value.Min);
                    max = Vector3.Max(max, part.Value.Max);
                }
            }
            if (min.X <= max.X)
            {
                this.carCenter = (min + max) * 0.5f;
                this.carRadius = Math.Max(0.02f, (max - min).Length() * 0.5f * near);
                this.FrameView();
                this.Redraw();
            }
        }

        private HashSet<string> seen;       // ShowOnly: the parts drawn; null: all of them ("Part only" decides)

        // Only these parts, one of them in orange (body kits: what the game would show with the kit on). The view stays where it is.
        public void ShowOnly(IEnumerable<string> names, string selected)
        {
            this.seen = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
            this.partOnlyBox.Visible = false;
            this.frameButton.Left = 6;
            this.note.Text = "  Drag: turn   Middle drag: move   Wheel: zoom   F: frame";
            foreach (KeyValuePair<string, List<ForzaMesh>> pair in this.partMeshes)
            {
                foreach (ForzaMesh mesh in pair.Value)
                {
                    mesh.Selected = selected != null && pair.Key.Equals(selected, StringComparison.OrdinalIgnoreCase);
                    System.Drawing.Bitmap image;
                    if (this.PlainSelected && this.scene != null && this.meshImages.TryGetValue(mesh, out image))
                    {
                        this.scene.SetMeshTexture(mesh, mesh.Selected ? null : image);
                    }
                }
            }
            this.ApplyPartOnly(false);
        }

        // Hides every part but the chosen ones while "Part only" is on (nothing chosen = whole car), then frames.
        private void ApplyPartOnly(bool frame)
        {
            bool only = this.seen == null && this.partOnlyBox.Checked && this.HasChosenMesh();
            foreach (KeyValuePair<string, List<ForzaMesh>> pair in this.partMeshes)
            {
                foreach (ForzaMesh mesh in pair.Value)
                {
                    // another LOD's mesh: only when it is the row's material, never over the car's own LOD
                    mesh.Hidden = this.otherLod.Contains(mesh) ? !(only && this.Shown(pair.Key, mesh)) : ((only && !this.Shown(pair.Key, mesh)) || (this.seen != null && !this.seen.Contains(pair.Key)));
                }
            }
            if (frame)
            {
                this.FrameView();
            }
            this.Redraw();
        }

        private bool HasChosenMesh()
        {
            foreach (KeyValuePair<string, List<ForzaMesh>> pair in this.partMeshes)
            {
                foreach (ForzaMesh mesh in pair.Value)
                {
                    if (this.Shown(pair.Key, mesh))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        // "Part only" with a chosen part: frame the chosen parts; otherwise the whole car. The view direction is kept.
        private void FrameView()
        {
            this.center = this.carCenter;
            this.radius = this.carRadius;
            if (this.partOnlyBox.Checked)
            {
                Vector3 min = new Vector3(float.MaxValue), max = new Vector3(float.MinValue);
                bool any = false;
                foreach (KeyValuePair<string, List<ForzaMesh>> pair in this.partMeshes)
                {
                    foreach (ForzaMesh mesh in pair.Value)
                    {
                        Microsoft.Xna.Framework.BoundingBox box;
                        if (this.Shown(pair.Key, mesh) && this.meshBounds.TryGetValue(mesh, out box) && box.Min.X <= box.Max.X)
                        {
                            min = Vector3.Min(min, box.Min);
                            max = Vector3.Max(max, box.Max);
                            any = true;
                        }
                    }
                }
                if (any)
                {
                    this.center = (min + max) * 0.5f;
                    this.radius = Math.Max(0.02f, (max - min).Length() * 0.5f);
                }
            }
            if (this.scene != null && this.partMeshes.Count > 0)
            {
                this.scene.Camera.FocusOn(this.center, this.radius);
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Modifiers != Keys.None)
            {
                return;
            }
            if (e.KeyCode == Keys.I && this.seen == null)
            {
                this.partOnlyBox.Checked = !this.partOnlyBox.Checked;
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.F)
            {
                this.FrameView();
                this.Redraw();
                e.Handled = true;
            }
        }

        private void EnsureScene()
        {
            if (this.scene != null || !this.IsHandleCreated || !this.Visible || this.Width <= 0 || this.Height <= 0)
            {
                return;
            }
            TreeView tree = this.models;
            Panel panel = this;
            this.scene = new RenderScene(ref tree, ref panel);
            this.scene.ShowWireframe = false;
            foreach (KeyValuePair<ForzaMesh, System.Drawing.Bitmap> pair in this.meshImages)
            {
                this.scene.SetMeshTexture(pair.Key, pair.Value);
            }
            this.FocusCamera();
        }

        private void FocusCamera()
        {
            if (this.scene != null && this.partMeshes.Count > 0)
            {
                this.scene.Camera.FocusOn(this.center, this.radius);
                // three-quarter view, a little from above
                this.scene.Camera.Orbit(MathHelper.ToRadians(-35f), MathHelper.ToRadians(-20f), this.center);
                this.turned = true;
            }
        }

        private void Redraw()
        {
            this.EnsureScene();
            if (this.scene == null)
            {
                return;
            }
            this.scene.Update(true);
            this.note.Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            this.Redraw();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            // the scene paints the whole panel
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (this.scene != null && this.Width > 0 && this.Height > 0)
            {
                this.scene.ResetGraphicsDevice();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            this.Focus();
            this.lastMouse = e.Location;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (this.scene == null || e.Button == MouseButtons.None)
            {
                return;
            }
            float dx = e.X - this.lastMouse.X, dy = e.Y - this.lastMouse.Y;
            this.lastMouse = e.Location;
            bool turn = e.Button == MouseButtons.Left || (e.Button == MouseButtons.Middle && (Control.ModifierKeys & Keys.Alt) != 0);
            if (turn)
            {
                this.scene.Camera.Orbit(dx * 0.01f, -dy * 0.01f, this.center);
            }
            else if (e.Button == MouseButtons.Middle)
            {
                this.scene.Camera.PanPixels(dx, dy, Vector3.Distance(this.scene.Camera.EyePosition, this.center));
            }
            else
            {
                return;
            }
            this.Redraw();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (this.scene != null)
            {
                this.scene.Camera.Dolly((e.Delta > 0) ? 1 : -1, this.center);
                this.Redraw();
            }
        }

        private void DisposeMeshes()
        {
            this.partBounds.Clear();
            this.meshImages.Clear();
            this.ownTechnique.Clear();
            this.meshBounds.Clear();
            if (this.scene != null)
            {
                this.scene.ClearTextures();
            }
            foreach (List<ForzaMesh> list in this.partMeshes.Values)
            {
                foreach (ForzaMesh mesh in list)
                {
                    mesh.Dispose();
                }
            }
            this.partMeshes.Clear();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (this.scene != null)
                {
                    this.scene.Dispose();
                    this.scene = null;
                }
                this.DisposeMeshes();
                this.models.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
