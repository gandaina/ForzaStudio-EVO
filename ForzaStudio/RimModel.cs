using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;
using System.IO;

namespace ForzaStudio
{
    // A rim made from a 3D file of the user's, or the placeholder that waits for one (rim packs, step 2, user 2026-12-16: "creare il
    // pack con i cerchi vuoti ... carbin rotondi con texture simpatica dove indichiamo che vanno importati i modelli 3d").
    // The frame is a rim the game already has: the tyre of LODs 1 to 5, the seat of LOD 0 and, unless the file brings its own, the
    // barrel stay; the rim itself is replaced. How the game draws a rim (study 2026-12-17, BBS_RK in the five games):
    //   rim, inner_rim, outer_rim   wheel.xds (LOD 0: wheel_lod0.xds); its alpha: 0 = takes the rim's paint, 255 = the picture as it is
    //   chrome_rim                  no picture
    //   blur_rim                    a flat picture of the rim, wheel0.xds still to wheel3.xds full speed, alpha = the gaps: what is seen
    //                               while the wheel turns, and the only spokes of LODs 4 and 5 at all speeds
    // So a file for LODs 0 to 3 is enough: the flat pictures and LODs 4 and 5 are made from it (RimPictures).
    internal sealed class RimModel
    {
        internal enum Role
        {
            Rim,
            Chrome,
            Barrel,
            LeaveOut,
        }

        internal sealed class Piece
        {
            public string Name;
            public Role Role;
            public readonly List<ObjMesh.Corner[]> Triangles = new List<ObjMesh.Corner[]>();
        }

        public const int FlatFrom = 4;              // the first LOD with flat spokes only
        private const double Deep = 0.14;           // metres: deeper than this the file has the barrel too
        public readonly List<Piece> Pieces = new List<Piece>();
        public bool TurnAround;                     // the file's outer face is on the other side

        #region The user's file

        // OBJ, FBX or glTF: every mesh of the file, by material.
        public static RimModel Load(string path)
        {
            RimModel model = new RimModel();
            if (Path.GetExtension(path).Equals(".obj", StringComparison.OrdinalIgnoreCase))
            {
                ObjMesh.Load(path).Materials.ForEach(model.Add);
            }
            else
            {
                foreach (ModelSceneNode node in CarModelFbx.LoadScene(path))
                {
                    if (node.HasMesh)
                    {
                        node.Read(node.Name).ForEach(model.Add);
                    }
                }
            }
            model.Pieces.RemoveAll(delegate(Piece piece) { return piece.Triangles.Count == 0; });
            if (model.Pieces.Count == 0)
            {
                throw new InvalidDataException(Path.GetFileName(path) + " has no triangles.");
            }
            if (model.Pieces.TrueForAll(delegate(Piece piece) { return piece.Role == Role.LeaveOut; }))
            {
                model.Pieces.ForEach(delegate(Piece piece) { piece.Role = Role.Rim; });
            }
            model.Upright();
            return model;
        }

        private void Add(ObjMesh.Material material)
        {
            Piece piece = this.Pieces.Find(delegate(Piece p) { return p.Name.Equals(material.Name ?? "", StringComparison.OrdinalIgnoreCase); });
            if (piece == null)
            {
                piece = new Piece();
                piece.Name = material.Name ?? "";
                piece.Role = Guess(piece.Name);
                this.Pieces.Add(piece);
            }
            piece.Triangles.AddRange(material.Triangles);
        }

        private static Role Guess(string name)
        {
            name = name.ToLowerInvariant();
            foreach (string out_ in new string[] { "tire", "tyre", "outer_rim", "blur", "brake", "caliper", "rotor", "gomma" })
            {
                if (name.Contains(out_))
                {
                    return Role.LeaveOut;
                }
            }
            return name.Contains("chrome") ? Role.Chrome : (name.Contains("inner") || name.Contains("barrel")) ? Role.Barrel : Role.Rim;
        }

        public int Triangles
        {
            get
            {
                int count = 0;
                this.Used().ForEach(delegate(Piece piece) { count += piece.Triangles.Count; });
                return count;
            }
        }

        private List<Piece> Used()
        {
            return this.Pieces.FindAll(delegate(Piece piece) { return piece.Role != Role.LeaveOut; });
        }

        // The wheel's axis is the side the file is thinnest on: turned to the game's, along X with the outer face at -X. The face is
        // where the middle of the wheel (the hub) is.
        private void Upright()
        {
            Vector3 min, max;
            Box(this.Used(), out min, out max);
            Vector3 size = max - min;
            int axis = (size.X <= size.Y && size.X <= size.Z) ? 0 : (size.Y <= size.Z) ? 1 : 2;
            if (axis != 0)
            {
                // Y: (y, z, x); Z, a file that looks to the front: (-z, y, x). Rotations, not mirrors.
                this.Move(delegate(Vector3 p) { return (axis == 1) ? new Vector3(p.Y, p.Z, p.X) : new Vector3(-p.Z, p.Y, p.X); }, true);
                Box(this.Used(), out min, out max);
            }
            float y = (min.Y + max.Y) / 2, z = (min.Z + max.Z) / 2, radius = Math.Max(max.Y - min.Y, max.Z - min.Z) / 2;
            this.Move(delegate(Vector3 p) { return new Vector3(p.X, p.Y - y, p.Z - z); }, false);
            double hub = 0;
            int count = 0;
            foreach (Piece piece in this.Used())
            {
                foreach (ObjMesh.Corner[] triangle in piece.Triangles)
                {
                    foreach (ObjMesh.Corner corner in triangle)
                    {
                        if ((corner.Position.Y * corner.Position.Y) + (corner.Position.Z * corner.Position.Z) < radius * radius * 0.2)
                        {
                            hub += corner.Position.X;
                            count++;
                        }
                    }
                }
            }
            this.TurnAround = count > 0 && hub / count > ((min.X + max.X) / 2) + (0.02 * radius);
        }

        private void Move(Func<Vector3, Vector3> move, bool normals)
        {
            HashSet<ObjMesh.Corner> done = new HashSet<ObjMesh.Corner>();
            foreach (Piece piece in this.Pieces)
            {
                foreach (ObjMesh.Corner[] triangle in piece.Triangles)
                {
                    foreach (ObjMesh.Corner corner in triangle)
                    {
                        if (done.Add(corner))
                        {
                            corner.Position = move(corner.Position);
                            corner.Normal = normals ? move(corner.Normal) : corner.Normal;
                        }
                    }
                }
            }
        }

        private static void Box(List<Piece> pieces, out Vector3 min, out Vector3 max)
        {
            min = new Vector3(float.MaxValue);
            max = new Vector3(float.MinValue);
            foreach (Piece piece in pieces)
            {
                foreach (ObjMesh.Corner[] triangle in piece.Triangles)
                {
                    foreach (ObjMesh.Corner corner in triangle)
                    {
                        min = Vector3.Min(min, corner.Position);
                        max = Vector3.Max(max, corner.Position);
                    }
                }
            }
        }

        public bool HasBarrel
        {
            get
            {
                List<Piece> used = this.Used();
                if (used.Count == 0)
                {
                    return false;
                }
                Vector3 min, max;
                Box(used, out min, out max);
                return used.Exists(delegate(Piece piece) { return piece.Role == Role.Barrel; })
                    || (max.X - min.X) * 0.226 / Radius(used) > Deep;
            }
        }

        private static double Radius(List<Piece> pieces)
        {
            double radius = 1e-6;
            foreach (Piece piece in pieces)
            {
                foreach (ObjMesh.Corner[] triangle in piece.Triangles)
                {
                    foreach (ObjMesh.Corner corner in triangle)
                    {
                        radius = Math.Max(radius, Math.Sqrt((corner.Position.Y * corner.Position.Y) + (corner.Position.Z * corner.Position.Z)));
                    }
                }
            }
            return radius;
        }

        // The file's rim at the frame's size: the edge on the frame's, a whole rim over the frame's width, a face alone at its place.
        private ObjMesh At(Frame frame)
        {
            List<Piece> used = this.Used();
            if (used.Count == 0)
            {
                throw new InvalidOperationException("Every material of the file is left out.");
            }
            Vector3 min, max;
            Box(used, out min, out max);
            double scale = (this.HasBarrel ? frame.Whole : frame.Radius) / Radius(used), depth = max.X - min.X;
            float turn = this.TurnAround ? -1f : 1f, front = this.TurnAround ? max.X : min.X;
            double along = (this.HasBarrel && depth > 1e-6) ? (frame.Back - frame.Front) / depth : scale;
            ObjMesh mesh = new ObjMesh();
            foreach (Piece piece in used)
            {
                string name = (piece.Role == Role.Chrome) ? "chrome_rim" : (piece.Role == Role.Barrel) ? "inner_rim" : "rim";
                ObjMesh.Material material = Material(mesh, name);
                foreach (ObjMesh.Corner[] triangle in piece.Triangles)
                {
                    ObjMesh.Corner[] made = new ObjMesh.Corner[3];
                    for (int i = 0; i < 3; i++)
                    {
                        ObjMesh.Corner from = triangle[i], to = new ObjMesh.Corner();
                        // turned around: half a turn about Y, so nothing is mirrored
                        to.Position = new Vector3((float) (frame.Front + ((from.Position.X - front) * turn * along)), (float) (from.Position.Y * scale), (float) (from.Position.Z * turn * scale));
                        Vector3 normal = new Vector3((float) (from.Normal.X * turn / along), (float) (from.Normal.Y / scale), (float) (from.Normal.Z * turn / scale));
                        to.HasNormal = from.HasNormal && normal.LengthSquared() > 1e-12f;
                        to.Normal = to.HasNormal ? Vector3.Normalize(normal) : Vector3.Zero;
                        to.HasUv = true;
                        to.Uv = from.HasUv ? from.Uv : new Vector2(0.5f, 0.5f);
                        made[i] = to;
                    }
                    material.Triangles.Add(made);
                }
            }
            return mesh;
        }

        #endregion

        #region The frame: what stays of the rim in the pack

        private sealed class Frame
        {
            public double Radius, Front, Back;      // the rim's edge; the outer face and the back along X
            public double Whole;                    // the edge with the barrel and the seat
        }

        private static ObjMesh.Material Material(ObjMesh mesh, string name)
        {
            ObjMesh.Material material = mesh.Materials.Find(delegate(ObjMesh.Material m) { return m.Name == name; });
            if (material == null)
            {
                material = new ObjMesh.Material();
                material.Name = name;
                mesh.Materials.Add(material);
            }
            return material;
        }

        private static bool IsTire(string name)
        {
            return name.Equals("tire", StringComparison.OrdinalIgnoreCase) || name.Equals("tyre", StringComparison.OrdinalIgnoreCase);
        }

        private static Frame Measure(ObjMesh lod)
        {
            Frame frame = new Frame();
            frame.Front = double.MaxValue;
            frame.Back = double.MinValue;
            double any = 0;
            foreach (ObjMesh.Material material in lod.Materials)
            {
                if (IsTire(material.Name))
                {
                    continue;
                }
                bool edge = !material.Name.Equals("inner_rim", StringComparison.OrdinalIgnoreCase) && !material.Name.Equals("outer_rim", StringComparison.OrdinalIgnoreCase);
                foreach (ObjMesh.Corner[] triangle in material.Triangles)
                {
                    foreach (ObjMesh.Corner corner in triangle)
                    {
                        double r = Math.Sqrt((corner.Position.Y * corner.Position.Y) + (corner.Position.Z * corner.Position.Z));
                        any = Math.Max(any, r);
                        frame.Radius = edge ? Math.Max(frame.Radius, r) : frame.Radius;
                        frame.Front = Math.Min(frame.Front, corner.Position.X);
                        frame.Back = Math.Max(frame.Back, corner.Position.X);
                    }
                }
            }
            frame.Whole = any;
            // only the flat spokes of a far LOD are smaller than the edge
            frame.Radius = (frame.Radius < any * 0.9) ? any : frame.Radius;
            return frame;
        }

        // The tyre, its seat and, when barrel, the rim's inside. spot: where the new picture is plain, for what keeps no place in it.
        private static void Keep(ObjMesh from, ObjMesh into, bool barrel, Vector2? spot)
        {
            foreach (ObjMesh.Material material in from.Materials)
            {
                bool inner = material.Name.Equals("inner_rim", StringComparison.OrdinalIgnoreCase), seat = material.Name.Equals("outer_rim", StringComparison.OrdinalIgnoreCase);
                if (!IsTire(material.Name) && !seat && !(inner && barrel))
                {
                    continue;
                }
                into.Materials.Add(material);
                if (spot == null || IsTire(material.Name))
                {
                    continue;
                }
                foreach (ObjMesh.Corner[] triangle in material.Triangles)
                {
                    foreach (ObjMesh.Corner corner in triangle)
                    {
                        // not one point: the tangents need a direction
                        corner.Uv = spot.Value + new Vector2(corner.Position.Z * 0.01f, corner.Position.Y * 0.01f);
                    }
                }
            }
        }

        // The spokes drawn flat over the rim (wheel0 to wheel3.xds).
        private static void AddFlat(ObjMesh into, Frame frame, int sides)
        {
            ObjMesh.Material material = Material(into, "blur_rim");
            for (int i = 0; i < sides; i++)
            {
                material.Triangles.Add(new ObjMesh.Corner[] { FlatCorner(frame, 0, 0), FlatCorner(frame, 1, i * 2 * Math.PI / sides), FlatCorner(frame, 1, (i + 1) * 2 * Math.PI / sides) });
            }
        }

        private static ObjMesh.Corner FlatCorner(Frame frame, double share, double angle)
        {
            double y = Math.Cos(angle) * share, z = Math.Sin(angle) * share;
            ObjMesh.Corner corner = new ObjMesh.Corner();
            corner.Position = new Vector3((float) (frame.Front + 0.004), (float) (y * frame.Radius * 0.995), (float) (z * frame.Radius * 0.995));
            corner.Uv = new Vector2((float) (0.5 + (z * 0.5)), (float) (0.5 + (y * 0.5)));
            corner.Normal = -Vector3.UnitX;
            corner.HasUv = corner.HasNormal = true;
            return corner;
        }

        #endregion

        #region The placeholder

        // A dished disc; its picture is a round one around tile's middle, tile.Z its radius (UVs from the bottom left).
        private static ObjMesh Disc(Frame frame, Vector3 tile, int sides)
        {
            double[] share = { 0, 0.30, 0.34, 0.86, 0.93, 0.97, 1 }, depth = { 0.020, 0.020, 0.030, 0.022, 0.012, 0, 0.004 };
            ObjMesh mesh = new ObjMesh();
            ObjMesh.Material material = Material(mesh, "rim");
            for (int ring = 0; ring + 1 < share.Length; ring++)
            {
                for (int i = 0; i < sides; i++)
                {
                    ObjMesh.Corner[] quad = new ObjMesh.Corner[4];
                    for (int k = 0; k < 4; k++)
                    {
                        int at = ring + (k >> 1);
                        double angle = (i + (k & 1)) * 2 * Math.PI / sides, y = Math.Cos(angle) * share[at], z = Math.Sin(angle) * share[at];
                        double slope = (depth[ring + 1] - depth[ring]) / ((share[ring + 1] - share[ring]) * frame.Radius);
                        ObjMesh.Corner corner = new ObjMesh.Corner();
                        corner.Position = new Vector3((float) (frame.Front + depth[at]), (float) (y * frame.Radius), (float) (z * frame.Radius));
                        corner.Normal = Vector3.Normalize(new Vector3(-1, (float) (slope * Math.Cos(angle)), (float) (slope * Math.Sin(angle))));
                        corner.Uv = new Vector2((float) (tile.X + (z * tile.Z)), (float) (tile.Y + (y * tile.Z)));
                        corner.HasUv = corner.HasNormal = true;
                        quad[k] = corner;
                    }
                    if (ring > 0)
                    {
                        material.Triangles.Add(new ObjMesh.Corner[] { quad[0], quad[1], quad[2] });
                    }
                    material.Triangles.Add(new ObjMesh.Corner[] { quad[1], quad[3], quad[2] });
                }
            }
            return mesh;
        }

        private static readonly int[] Sides = { 64, 48, 40, 32, 24, 16 };

        // The frame with a disc at every LOD, each with its own part of the picture (RimPictures.Placeholder).
        public static byte[] Empty(byte[] frame, ForzaGame game)
        {
            return Rebuild(frame, game, new uint[] { 0, 1, 2, 3, 4, 5 }, RimPictures.PlainTile, true, delegate(uint lod, Frame size)
            {
                return Disc(size, RimPictures.Tile((int) lod), Sides[lod]);
            });
        }

        #endregion

        #region Into the game's model

        // The rim's model with this file's on the LODs given (of 0 to 3). spot: a plain place of the new picture; null: the rim keeps
        // its picture, and the barrel its place in it.
        public byte[] Into(byte[] rim, ForzaGame game, ICollection<uint> lods, Vector2? spot)
        {
            List<uint> all = new List<uint>(lods);
            for (uint far = FlatFrom; far <= 5; far++)
            {
                all.Add(far);
            }
            Dictionary<Frame, ObjMesh> made = new Dictionary<Frame, ObjMesh>();
            return Rebuild(rim, game, all, spot, !this.HasBarrel, delegate(uint lod, Frame frame)
            {
                if (lod >= FlatFrom)
                {
                    return new ObjMesh();
                }
                ObjMesh mesh = this.At(frame);
                mesh.Materials.ForEach(delegate(ObjMesh.Material m) { m.Exact = true; });
                return mesh;
            });
        }

        private static byte[] Rebuild(byte[] data, ForzaGame game, IEnumerable<uint> lods, Vector2? spot, bool barrel, Func<uint, Frame, ObjMesh> spokes)
        {
            bool fm2 = game == ForzaGame.Motorsport2;
            Fm2CarbinModel old = fm2 ? new Fm2CarbinModel(data) : null;
            CarbinModel model = fm2 ? null : new CarbinModel(PartSource.Motorsport3AsMotorsport4(data), true);
            string part = fm2 ? old.Parts[0].Name : model.Sections[0].Name;
            string folder = fm2 ? PartObjImport.TempFolder() : null;
            try
            {
                Func<uint, ObjMesh> read = delegate(uint lod)
                {
                    return (fm2 ? PartObjImport.Motorsport2Lod(data, folder, part, lod) : ObjMesh.FromLod(model.Sections[0], lod)) ?? new ObjMesh();
                };
                // LODs 1 to 5 are one size: the one LOD 1 has
                Frame near = Measure(read(1));
                Dictionary<uint, ObjMesh> meshes = new Dictionary<uint, ObjMesh>();
                foreach (uint lod in lods)
                {
                    if (fm2 && lod == 0)
                    {
                        continue;
                    }
                    ObjMesh had = read(lod);
                    if (had.TriangleCount == 0)
                    {
                        continue;
                    }
                    Frame frame = (lod == 0) ? Measure(had) : near;
                    ObjMesh mesh = spokes(lod, frame);
                    // a far LOD always needs an inside: there it is the only one
                    Keep(had, mesh, barrel || lod >= FlatFrom, spot);
                    AddFlat(mesh, frame, Sides[lod]);
                    meshes[lod] = mesh;
                }
                if (fm2)
                {
                    old.RebuildFromObj(part, null, meshes, new List<uint>());
                    byte[] made = old.ToBytes();
                    List<string> problems = new List<string>(new Fm2CarbinModel(made).Check());
                    if (problems.Count > 0)
                    {
                        throw new InvalidDataException("The FM2 model is not right: " + problems[0]);
                    }
                    return made;
                }
                CarbinModel.Section section = model.Sections[0];
                if (meshes.ContainsKey(0))
                {
                    section.DamageLod0 = new CarbinModel.Table();       // the size morph of the old vertices: made again by Finish
                }
                foreach (CarbinModel.SubSection sub in section.SubSections)
                {
                    if (!meshes.ContainsKey(sub.Lod))
                    {
                        meshes[sub.Lod] = null;     // stays
                    }
                }
                model.RebuildLods(part, meshes, null, false);
                return RimConvert.Finish(model, game);
            }
            finally
            {
                PartObjImport.DropFolder(folder);
            }
        }

        #endregion
    }
}
