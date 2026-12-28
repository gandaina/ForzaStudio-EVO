using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Windows.Forms;
using Matrix = Microsoft.Xna.Framework.Matrix;
using Vector3 = Microsoft.Xna.Framework.Vector3;

namespace ForzaStudio
{
    // Import Model... of the Body Kit Pack window: a 3D file of the user's in place of one part of a kit. What each material of the file is
    // on the car, the place, the turn and the LODs can be changed, and the car is shown as it will be. The project changes only with OK.
    internal sealed class KitModelForm : Form
    {
        private const string LeaveOut = "(leave out)";
        private static readonly System.Text.RegularExpressions.Regex Paint = new System.Text.RegularExpressions.Regex("paint|body|carroz|vernice", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        private readonly BodyKitPack.Project project;
        private readonly BodyKitPack.Kit kit;
        private readonly string part;
        private readonly Label file = new Label();
        private readonly DataGridView grid = new DataGridView();
        private readonly RadioButton asIs = new RadioButton();
        private readonly RadioButton fit = new RadioButton();
        private readonly CheckBox regions = new CheckBox();
        private readonly Dictionary<uint, CheckBox> lods = new Dictionary<uint, CheckBox>();
        private readonly Label status = new Label();
        private readonly Button ok = new Button();
        private readonly PartPreviewControl preview = new PartPreviewControl();
        private readonly Timer wait = new Timer();      // a change is drawn when the user stops
        private readonly ShaderTextures textures;
        private readonly Dictionary<string, Bitmap> looks = new Dictionary<string, Bitmap>();      // material of the file -> its picture, or one pixel of its colour
        private readonly ContextMenuStrip menu = new ContextMenuStrip();
        private const string AsTheCar = "as the car's";
        private string fileName;
        private KitAtlas.Plan plan;
        private readonly ObjMesh old;
        private readonly string usual;                  // the material most of the part has
        private readonly List<string> materials;
        private ObjMesh mesh;
        private Matrix turn = Matrix.Identity;
        private bool filling;

        // The model files with the part changed, by BodyKitPack.ModelFiles.
        public Dictionary<string, byte[]> Made { get; private set; }

        // The atlas files with the colours and pictures of the model, by path in the package.
        public Dictionary<string, byte[]> Pictures { get; private set; }

        public KitModelForm(BodyKitPack.Project project, BodyKitPack.Kit kit, string part, string root)
        {
            this.textures = ShaderTextures.For(root);
            this.project = project;
            this.kit = kit;
            this.part = part;
            this.old = BodyKitPack.Shape(project, part);
            this.materials = BodyKitPack.Materials(project);
            int most = -1;
            foreach (ObjMesh.Material material in (this.old == null) ? new List<ObjMesh.Material>() : this.old.Materials)
            {
                if (material.Triangles.Count > most)
                {
                    most = material.Triangles.Count;
                    this.usual = material.Name;
                }
            }
            this.AutoScaleMode = AutoScaleMode.None;
            this.Text = "Import Model: " + part + " of " + kit.Name.Value;
            this.ClientSize = new Size(1000, 600);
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
            this.file.Text = "OBJ, FBX or glTF with this part alone.";

            this.grid.SetBounds(12, 54, 476, 236);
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
            count.Width = 76;
            DataGridViewComboBoxColumn target = new DataGridViewComboBoxColumn();
            target.HeaderText = "Material of the car";
            target.Width = 190;
            target.FlatStyle = FlatStyle.Flat;
            target.MaxDropDownItems = 20;
            target.Items.Add(LeaveOut);
            target.Items.AddRange(this.materials.ToArray());
            DataGridViewButtonColumn lookColumn = new DataGridViewButtonColumn();
            lookColumn.HeaderText = "Colour / picture";
            lookColumn.Width = 104;
            lookColumn.FlatStyle = FlatStyle.Flat;
            target.Width = 130;
            count.Width = 62;
            this.grid.Columns.AddRange(name, count, target, lookColumn);
            this.grid.CellContentClick += delegate(object sender, DataGridViewCellEventArgs e)
            {
                if (e.ColumnIndex == 3 && e.RowIndex >= 0)
                {
                    this.grid.CurrentCell = this.grid.Rows[e.RowIndex].Cells[3];
                    Rectangle cell = this.grid.GetCellDisplayRectangle(3, e.RowIndex, false);
                    this.menu.Show(this.grid, cell.Left, cell.Bottom);
                }
            };
            this.menu.Items.Add("Picture...", null, delegate { this.PickPicture(); });
            this.menu.Items.Add("One colour...", null, delegate { this.PickColour(); });
            this.menu.Items.Add("As the car's", null, delegate { this.SetLook(this.grid.CurrentCell.RowIndex, null, AsTheCar); });
            this.grid.CurrentCellDirtyStateChanged += delegate
            {
                if (this.grid.IsCurrentCellDirty)
                {
                    this.grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
                }
            };
            this.grid.CellValueChanged += delegate { this.Changed(); };
            this.grid.DataError += delegate(object sender, DataGridViewDataErrorEventArgs e) { e.ThrowException = false; };

            this.asIs.Text = "Place and size as in the file (metres, the car's own axes: what Export Part... writes)";
            this.asIs.SetBounds(12, 302, 476, 22);
            this.asIs.Checked = true;
            this.fit.Text = "At the place and size of the part it replaces";
            this.fit.SetBounds(12, 328, 476, 22);
            this.asIs.CheckedChanged += delegate { this.Changed(); };
            Label turnLabel = new Label();
            turnLabel.Text = "Turn by 90 degrees:";
            turnLabel.SetBounds(12, 364, 130, 20);
            for (int axis = 0; axis < 3; axis++)
            {
                int around = axis;
                Button button = new Button();
                button.Text = "XYZ"[axis].ToString();
                button.SetBounds(146 + (axis * 48), 358, 42, 28);
                button.Click += delegate
                {
                    this.turn *= (around == 0) ? Matrix.CreateRotationX(MathHalf) : (around == 1) ? Matrix.CreateRotationY(MathHalf) : Matrix.CreateRotationZ(MathHalf);
                    this.Changed();
                };
                this.Controls.Add(button);
            }
            this.regions.Text = "Fit the UVs into the car's material regions (a model from another car or game)";
            this.regions.SetBounds(12, 398, 476, 22);
            this.regions.CheckedChanged += delegate { this.Changed(); };

            Label lodLabel = new Label();
            lodLabel.Text = "Into LOD:";
            lodLabel.SetBounds(12, 434, 66, 20);
            int x = 80;
            foreach (uint lod in BodyKitPack.Lods(project, part).Keys)
            {
                CheckBox box = new CheckBox();
                box.Text = lod.ToString(CultureInfo.InvariantCulture);
                box.SetBounds(x, 432, 42, 22);
                box.Checked = true;
                box.CheckedChanged += delegate { this.Changed(); };
                this.lods[lod] = box;
                this.Controls.Add(box);
                x += 46;
            }
            Label far = new Label();
            far.Text = "0 = close up and cockpit, 5 = far away. For lighter far models, import again with only some LODs ticked.";
            far.SetBounds(12, 460, 476, 36);
            this.status.SetBounds(12, 502, 476, 56);
            this.ok.Text = "OK";
            this.ok.Enabled = false;
            this.ok.SetBounds(762, 558, 110, 30);
            this.ok.Click += delegate { this.Finish(); };
            Button cancel = new Button();
            cancel.Text = "Cancel";
            cancel.SetBounds(878, 558, 110, 30);
            cancel.DialogResult = DialogResult.Cancel;
            this.CancelButton = cancel;
            this.preview.SetBounds(500, 12, 488, 534);
            this.Controls.AddRange(new Control[] { browse, this.file, this.grid, this.asIs, this.fit, turnLabel, this.regions, lodLabel, far, this.status, this.ok, cancel, this.preview });
            ForzaTheme.Apply(this);
            ForzaTheme.StyleGrid(this.grid);
            this.wait.Interval = 300;
            this.wait.Tick += delegate { this.Make(); };
            this.Shown += delegate { this.ShowCar(project.Models); };
            this.FormClosed += delegate
            {
                this.wait.Dispose();
                this.menu.Dispose();
                foreach (Bitmap look in this.looks.Values)
                {
                    look.Dispose();
                }
            };
        }

        private const float MathHalf = (float) (Math.PI / 2);

        private void Browse()
        {
            using (OpenFileDialog dialog = new OpenFileDialog())
            {
                dialog.Title = "3D model of " + this.part;
                dialog.Filter = "3D models|*.obj;*.fbx;*.gltf;*.glb";
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    this.Open(dialog.FileName);
                }
            }
        }

        internal void Open(string path)
        {
            ObjMesh read;
            this.Cursor = Cursors.WaitCursor;
            try
            {
                read = Read(path, this.part);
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
            this.mesh = read;
            this.fileName = path;
            this.file.Text = Path.GetFileName(path);
            foreach (Bitmap look in this.looks.Values)
            {
                look.Dispose();
            }
            this.looks.Clear();
            Dictionary<string, KeyValuePair<string, Color>> library = Path.GetExtension(path).Equals(".obj", StringComparison.OrdinalIgnoreCase) ? ReadMtl(path) : new Dictionary<string, KeyValuePair<string, Color>>();
            this.filling = true;
            this.turn = Matrix.Identity;
            this.grid.Rows.Clear();
            foreach (ObjMesh.Material material in read.Materials)
            {
                this.grid.Rows.Add(material.Name, material.Triangles.Count.ToString("N0", CultureInfo.CurrentCulture),
                    this.materials.Find(delegate(string m) { return m.Equals(material.Name, StringComparison.OrdinalIgnoreCase); }) ?? this.usual ?? LeaveOut, AsTheCar);
                // What the file says of a material the car does not have: its picture, else its colour.
                KeyValuePair<string, Color> own;
                if (Paint.IsMatch(material.Name) && this.materials.Contains("body"))
                {
                    this.grid.Rows[this.grid.Rows.Count - 1].Cells[2].Value = "body";       // painted by the player
                }
                else if (library.TryGetValue(material.Name, out own) && !this.materials.Exists(delegate(string m) { return m.Equals(material.Name, StringComparison.OrdinalIgnoreCase); }))
                {
                    Bitmap picture = (own.Key == null) ? null : ReadPicture(own.Key);
                    this.SetLook(this.grid.Rows.Count - 1, picture ?? OnePixel(own.Value), (picture == null) ? "colour" : Path.GetFileName(own.Key));
                }
            }
            // Far from the part or of another size: not made on this car.
            Vector3 min, max, oldMin, oldMax;
            Box(read, out min, out max);
            bool away = false;
            if (this.old != null)
            {
                Box(this.old, out oldMin, out oldMax);
                float size = (oldMax - oldMin).Length(), now = (max - min).Length();
                away = now > size * 2 || now < size / 2 || ((max + min) - (oldMax + oldMin)).Length() / 2 > size * 0.6f;
            }
            this.fit.Checked = away;
            this.asIs.Checked = !away;
            this.filling = false;
            this.Changed();
        }

        // The .mtl next to an OBJ: material -> its picture (null: none) and its colour. Empty when there is none.
        private static Dictionary<string, KeyValuePair<string, Color>> ReadMtl(string obj)
        {
            Dictionary<string, KeyValuePair<string, Color>> found = new Dictionary<string, KeyValuePair<string, Color>>();
            string folder = Path.GetDirectoryName(Path.GetFullPath(obj)), mtl = null;
            foreach (string line in File.ReadLines(obj))
            {
                if (line.StartsWith("mtllib ", StringComparison.Ordinal))
                {
                    mtl = Beside(folder, line.Substring(7).Trim());
                    break;
                }
                if (line.StartsWith("f ", StringComparison.Ordinal))
                {
                    break;
                }
            }
            string name = null;
            foreach (string raw in (mtl == null) ? new string[0] : File.ReadAllLines(mtl))
            {
                string line = raw.Trim();
                string[] words = line.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                float r, g, b;
                if (words.Length < 2)
                {
                    continue;
                }
                if (words[0] == "newmtl")
                {
                    name = line.Substring(6).Trim();
                }
                else if (name != null && words[0] == "Kd" && words.Length >= 4 && Number(words[1], out r) && Number(words[2], out g) && Number(words[3], out b))
                {
                    KeyValuePair<string, Color> had;
                    found.TryGetValue(name, out had);
                    found[name] = new KeyValuePair<string, Color>(had.Key, Color.FromArgb((int) (r * 255), (int) (g * 255), (int) (b * 255)));
                }
                else if (name != null && words[0].Equals("map_Kd", StringComparison.OrdinalIgnoreCase))
                {
                    KeyValuePair<string, Color> had;
                    string picture = Beside(folder, line.Substring(6).Trim()) ?? Beside(folder, words[words.Length - 1]);     // options come first
                    found[name] = new KeyValuePair<string, Color>(picture, found.TryGetValue(name, out had) ? had.Value : Color.Gray);
                }
            }
            return found;
        }

        private static bool Number(string text, out float value)
        {
            bool read = float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
            value = Math.Max(0, Math.Min(1, value));
            return read;
        }

        // The file as named, or by its name alone next to the model or in its "textures" folder.
        private static string Beside(string folder, string name)
        {
            try
            {
                string alone = Path.GetFileName(name.Replace('/', '\\'));
                return Array.Find(new string[] { Path.Combine(folder, name), Path.Combine(folder, alone), Path.Combine(Path.Combine(folder, "textures"), alone) }, File.Exists);
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        // A copy, so the file is not held; null when Windows cannot read it (dds, tga).
        private static Bitmap ReadPicture(string path)
        {
            try
            {
                using (Image image = Image.FromFile(path))
                {
                    return new Bitmap(image);
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static Bitmap OnePixel(Color colour)
        {
            Bitmap pixel = new Bitmap(1, 1);
            pixel.SetPixel(0, 0, Color.FromArgb(255, colour));
            return pixel;
        }

        private void PickPicture()
        {
            int row = this.grid.CurrentCell.RowIndex;
            using (OpenFileDialog dialog = new OpenFileDialog())
            {
                dialog.Title = "Picture of " + this.grid.Rows[row].Cells[0].Value;
                dialog.Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff";
                dialog.InitialDirectory = Path.GetDirectoryName(this.fileName);
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    Bitmap picture = ReadPicture(dialog.FileName);
                    if (picture == null)
                    {
                        MessageBox.Show(this, Path.GetFileName(dialog.FileName) + " cannot be read.", this.Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                        return;
                    }
                    this.SetLook(row, picture, Path.GetFileName(dialog.FileName));
                }
            }
        }

        private void PickColour()
        {
            int row = this.grid.CurrentCell.RowIndex;
            using (ColorDialog dialog = new ColorDialog())
            {
                dialog.FullOpen = true;
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    this.SetLook(row, OnePixel(dialog.Color), "colour");
                }
            }
        }

        // A colour or picture needs a material the game draws from the car's atlas, and not the paint.
        internal void SetLook(int row, Bitmap picture, string text)
        {
            string name = (string) this.grid.Rows[row].Cells[0].Value, target = this.grid.Rows[row].Cells[2].Value as string;
            if (picture != null && (target == null || target == LeaveOut || target.StartsWith("body", StringComparison.OrdinalIgnoreCase) || !KitAtlas.Reads(this.textures, target)))
            {
                target = Array.Find(new string[] { "matte_colors", "misc", "plastic2", "emblem", "badge" }, delegate(string m) { return this.materials.Contains(m) && KitAtlas.Reads(this.textures, m); });
                if (target == null)
                {
                    picture.Dispose();
                    this.status.Text = "This car has no material that can show a colour or a picture of yours.";
                    return;
                }
                this.grid.Rows[row].Cells[2].Value = target;
            }
            Bitmap had;
            if (this.looks.TryGetValue(name, out had))
            {
                had.Dispose();
                this.looks.Remove(name);
            }
            if (picture != null)
            {
                this.looks[name] = picture;
            }
            this.grid.Rows[row].Cells[3].Value = text;
            this.Changed();
        }

        // OBJ, FBX or glTF: every mesh of the file, by material.
        internal static ObjMesh Read(string path, string part)
        {
            ObjMesh read = new ObjMesh();
            List<ObjMesh.Material> all = new List<ObjMesh.Material>();
            if (Path.GetExtension(path).Equals(".obj", StringComparison.OrdinalIgnoreCase))
            {
                all = ObjMesh.Load(path).Materials;
            }
            else
            {
                foreach (ModelSceneNode node in Chosen(CarModelFbx.LoadScene(path), part))
                {
                    all.AddRange(node.Read(node.Name));
                }
            }
            foreach (ObjMesh.Material material in all)
            {
                string name = material.Name ?? "";
                ObjMesh.Material into = read.Materials.Find(delegate(ObjMesh.Material m) { return m.Name == name; });
                if (into == null && material.Triangles.Count > 0)
                {
                    into = new ObjMesh.Material();
                    into.Name = name;
                    read.Materials.Add(into);
                }
                if (into != null)
                {
                    into.Triangles.AddRange(material.Triangles);
                }
            }
            if (read.TriangleCount == 0)
            {
                throw new InvalidDataException("it has no triangles.");
            }
            return read;
        }

        // Every mesh of the file. Of a whole car as the editor exports it (main, lod0, cockpit > LOD0... > part > meshes) only the part
        // that is wanted, when it is there, and that at its best LOD only.
        private static List<ModelSceneNode> Chosen(List<ModelSceneNode> nodes, string part)
        {
            List<ModelSceneNode> meshes = nodes.FindAll(delegate(ModelSceneNode node) { return node.HasMesh; });
            List<ModelSceneNode> own = meshes.FindAll(delegate(ModelSceneNode node) { return Above(node, delegate(string name) { return name.Equals(part, StringComparison.OrdinalIgnoreCase); }) != null; });
            meshes = (own.Count > 0) ? own : meshes;
            ModelSceneNode best = null;
            int bestRank = int.MaxValue;
            foreach (ModelSceneNode node in meshes)
            {
                ModelSceneNode group = LodGroup(node);
                if (group != null)
                {
                    int rank = (int.Parse(group.Name.Substring(3), CultureInfo.InvariantCulture) * 2)
                        + ((group.Parent != null && string.Equals(group.Parent.Name, CarModelFolder.KindName(CarModelFolder.Cockpit), StringComparison.OrdinalIgnoreCase)) ? 1 : 0);
                    if (rank < bestRank)
                    {
                        bestRank = rank;
                        best = group;
                    }
                }
            }
            return (best == null) ? meshes : meshes.FindAll(delegate(ModelSceneNode node) { return LodGroup(node) == best; });
        }

        private static ModelSceneNode LodGroup(ModelSceneNode node)
        {
            return Above(node, delegate(string name) { return name.Length == 4 && name.StartsWith("LOD", StringComparison.OrdinalIgnoreCase) && char.IsDigit(name[3]); });
        }

        private static ModelSceneNode Above(ModelSceneNode node, Predicate<string> wanted)
        {
            for (ModelSceneNode up = node.Parent; up != null; up = up.Parent)
            {
                if (wanted(up.Name ?? ""))
                {
                    return up;
                }
            }
            return null;
        }

        private static void Box(ObjMesh mesh, out Vector3 min, out Vector3 max)
        {
            min = new Vector3(float.MaxValue);
            max = new Vector3(float.MinValue);
            foreach (ObjMesh.Material material in mesh.Materials)
            {
                foreach (ObjMesh.Corner[] triangle in material.Triangles)
                {
                    foreach (ObjMesh.Corner corner in triangle)
                    {
                        min = Vector3.Min(min, corner.Position);
                        max = Vector3.Max(max, corner.Position);
                    }
                }
            }
        }

        // The mesh turned around its own middle, then (fit) at the middle and size of the part it replaces.
        internal static ObjMesh Placed(ObjMesh mesh, Matrix turn, ObjMesh at)
        {
            if (turn == Matrix.Identity && at == null)
            {
                return mesh;
            }
            Vector3 min, max;
            Box(mesh, out min, out max);
            Matrix move = Matrix.CreateTranslation(-(min + max) / 2) * turn;
            Vector3 middle = (min + max) / 2;
            float scale = 1;
            if (at != null)
            {
                Vector3 oldMin, oldMax, size = Vector3.TransformNormal(max - min, turn);
                Box(at, out oldMin, out oldMax);
                scale = Math.Max(oldMax.X - oldMin.X, Math.Max(oldMax.Y - oldMin.Y, oldMax.Z - oldMin.Z))
                    / Math.Max(1e-6f, Math.Max(Math.Abs(size.X), Math.Max(Math.Abs(size.Y), Math.Abs(size.Z))));
                middle = (oldMin + oldMax) / 2;
            }
            move *= Matrix.CreateScale(scale) * Matrix.CreateTranslation(middle);
            ObjMesh placed = new ObjMesh();
            Dictionary<ObjMesh.Corner, ObjMesh.Corner> done = new Dictionary<ObjMesh.Corner, ObjMesh.Corner>();
            foreach (ObjMesh.Material material in mesh.Materials)
            {
                ObjMesh.Material into = new ObjMesh.Material();
                into.Name = material.Name;
                into.Exact = material.Exact;
                placed.Materials.Add(into);
                foreach (ObjMesh.Corner[] triangle in material.Triangles)
                {
                    into.Triangles.Add(Array.ConvertAll(triangle, delegate(ObjMesh.Corner corner)
                    {
                        ObjMesh.Corner moved;
                        if (!done.TryGetValue(corner, out moved))
                        {
                            moved = new ObjMesh.Corner();
                            moved.Position = Vector3.Transform(corner.Position, move);
                            moved.Normal = Vector3.TransformNormal(corner.Normal, turn);
                            moved.Uv = corner.Uv;
                            moved.HasUv = corner.HasUv;
                            moved.HasNormal = corner.HasNormal;
                            done[corner] = moved;
                        }
                        return moved;
                    }));
                }
            }
            return placed;
        }

        private void Changed()
        {
            if (this.filling || this.mesh == null)
            {
                return;
            }
            this.ok.Enabled = false;
            this.Made = null;
            this.wait.Stop();
            this.wait.Start();
        }

        private void Make()
        {
            this.wait.Stop();
            Dictionary<string, string> map = new Dictionary<string, string>();
            bool any = false;
            foreach (DataGridViewRow row in this.grid.Rows)
            {
                string to = row.Cells[2].Value as string;
                map[(string) row.Cells[0].Value] = (to == LeaveOut) ? null : to;
                any |= to != null && to != LeaveOut;
            }
            List<uint> into = new List<uint>();
            foreach (KeyValuePair<uint, CheckBox> box in this.lods)
            {
                if (box.Value.Checked)
                {
                    into.Add(box.Key);
                }
            }
            if (!any || into.Count == 0)
            {
                this.status.Text = any ? "Tick at least one LOD." : "Every material of the file is left out.";
                return;
            }
            this.Cursor = Cursors.WaitCursor;
            try
            {
                ObjMesh placed = Placed(this.mesh, this.turn, this.fit.Checked ? this.old : null);
                List<uint> only = (into.Count == this.lods.Count) ? null : into;
                Dictionary<string, Bitmap> shown = new Dictionary<string, Bitmap>();
                foreach (KeyValuePair<string, Bitmap> look in this.looks)
                {
                    if (map[look.Key] != null)
                    {
                        if (!KitAtlas.Reads(this.textures, map[look.Key]))
                        {
                            this.status.Text = map[look.Key] + " cannot show a colour or a picture of yours: choose matte_colors, misc, plastic2 or emblem for " + look.Key + ".";
                            return;
                        }
                        shown[look.Key] = look.Value;
                    }
                }
                this.plan = null;
                if (shown.Count > 0)
                {
                    this.plan = KitAtlas.Make(this.project, this.textures, this.part, only, placed, shown);
                    if (this.plan == null)
                    {
                        this.status.Text = "The car's texture has no free place left for this. Use fewer colours or pictures.";
                        return;
                    }
                    placed = this.plan.Mesh;
                }
                this.Made = BodyKitPack.WithShape(this.project, this.part, placed, map, this.regions.Checked, only);
                Dictionary<string, byte[]> models = new Dictionary<string, byte[]>(this.project.Models);
                foreach (KeyValuePair<string, byte[]> model in this.Made)
                {
                    models[model.Key] = model.Value;
                }
                this.ShowCar(models);
                this.ok.Enabled = this.Made.Count > 0;
                Vector3 min, max;
                Box(placed, out min, out max);
                this.status.Text = string.Format(CultureInfo.CurrentCulture, "{0:N0} triangles, {1:0.00} x {2:0.00} x {3:0.00} m (wide, high, long).", placed.TriangleCount, max.X - min.X, max.Y - min.Y, max.Z - min.Z)
                    + ((this.plan != null && this.plan.Shrunk < 0.99f) ? string.Format(CultureInfo.CurrentCulture, " Pictures at {0:0}% of their size: that is the room the car's texture has.", this.plan.Shrunk * 100) : "")
                    + ((placed.TriangleCount > 60000) ? " This is a lot for one part: the game's whole cars have about 100,000." : "");
            }
            catch (Exception e)
            {
                this.status.Text = e.Message;
            }
            finally
            {
                this.Cursor = Cursors.Default;
            }
        }

        // OK: the pictures into the car's textures, and the baked light of the new vertices.
        internal void Finish()
        {
            this.Cursor = Cursors.WaitCursor;
            this.status.Text = "Writing the textures and computing the baked light...";
            this.status.Refresh();
            try
            {
                this.Pictures = (this.plan == null) ? new Dictionary<string, byte[]>() : KitAtlas.Write(this.project, this.plan, Path.Combine(Application.StartupPath, "texconv.exe"));
                this.Report = KitAtlas.Light(this.project, this.kit, this.part, this.Made);
                this.DialogResult = DialogResult.OK;
            }
            catch (Exception e)
            {
                this.status.Text = e.Message;
                this.Changed();
            }
            finally
            {
                this.Cursor = Cursors.Default;
            }
        }

        public string Report { get; private set; }

        private void ShowCar(Dictionary<string, byte[]> models)
        {
            BodyKitPackForm.LoadPreview(this.preview, this.project, models, this.textures, this.plan);
            this.preview.ShowOnly(BodyKitPack.Seen(this.project, this.kit), this.part);
        }
    }
}
