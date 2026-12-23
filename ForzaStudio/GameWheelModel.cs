namespace ForzaStudio
{
    using Microsoft.Xna.Framework;
    using System;
    using System.Collections.Generic;

    // A rim or tyre .carbin with the sizes the game resizes it by (FM4, default.xex 828ECFD0 and 828FB2E8, 2026-12-15).
    //
    // LODs 1-5 hold rim and tyre at the size of one car. The wheel header has their extents: tyre min / max x, rim and tyre
    // largest radius, each for LOD 0 and LOD 1. Along the axle the model is scaled to the tyre width; across it, what lies
    // inside rim + 0.3 x side wall follows the rim size and the rest the tyre's diameter. The rim's diameter is its largest
    // radius less half an inch of lip.
    //
    // LOD 0 rims without a tyre. Most are stored small, with a 16-byte table per vertex: two more positions of it (A, B) the
    // vertex shader blends to. Rims: A = the largest rim, B = the vertex itself. Tyre models (Media\wheels\Tire?.zip, one
    // unit wide): A = the largest tread, B = the largest rim. The blend factors are the shader's and were NOT read: they are
    // taken so that the lip and the tread reach the radius LODs 1-5 get, which is what keeps the LODs alike.
    internal sealed class GameWheelModel
    {
        public const double Lip = 0.0127;            // 82D92B18
        public const double SideWallShare = 0.3;     // 82D92A70

        public sealed class Mesh
        {
            public string Material;
            public int Lod;
            public int[] Indices;
            public ForzaVertex[] Vertices;           // UVs and normals; the positions are Base's
            public Vector3[] Base;
            public Vector3[] TargetA;                // null: no table
            public Vector3[] TargetB;
            public Vector4[] Baked;                  // GameWheelModel.BakedLight
        }

        public readonly List<Mesh> Meshes = new List<Mesh>();
        public readonly double TireWidth;            // of LODs 1-5, metres
        public readonly double TireRadius;
        public readonly double RimRadius;            // with the lip
        // The game measures LOD 0 apart from LODs 1-5 (828FB2E8): its width and middle (floats 6 and 8 of the header), and the
        // lip of a LOD 0 rim without a morph table, often modelled at another size than LOD 1.
        private readonly double closeWidth;
        private readonly double closeMiddle;
        private readonly double closeRadius;         // 0 = the rim is blended, to LOD 1's lip

        public GameWheelModel(string name, byte[] data)
        {
            CarbinModel model = new CarbinModel(data, CarbinModel.IsMotorsport3File(data));
            using (ForzaCarBin bin = new ForzaCarBin(name, data))
            {
                for (int s = 0; s < bin.Sections.Length; s++)
                {
                    CarbinModel.Section section = model.Sections[s];
                    for (int lod0 = 0; lod0 < 2; lod0++)
                    {
                        CarbinModel.VertexBuffer buffer = (lod0 == 0) ? section.Lod0 : section.Lod;
                        CarbinModel.Table table = (lod0 == 0) ? section.DamageLod0 : section.DamageLod;
                        if (buffer.Count == 0)
                        {
                            continue;
                        }
                        // ForzaCarBin stretches each buffer to the section's box, so a small LOD 0 rim comes out at the tyre's
                        // size: the positions are CarbinModel's, the file's own.
                        double[] positions = CarbinModel.Positions(section, buffer);
                        bool morph = lod0 == 0 && table.Stride == 16 && table.Data.Length == buffer.Count * 16;
                        bool words = lod0 == 0 && HasMoves(buffer);
                        for (int k = 0; k < section.SubSections.Count; k++)
                        {
                            CarbinModel.SubSection raw = section.SubSections[k];
                            ForzaCarSubSection sub = bin.Sections[s].SubSections[k];
                            if ((raw.Lod == 0) != (lod0 == 0) || sub.Vertices.Length == 0)
                            {
                                continue;
                            }
                            Mesh mesh = Read(raw, sub, positions, morph ? table.Data : null, words ? buffer.Data : null);
                            mesh.Baked = BakedLight(raw, buffer, sub.Vertices.Length);
                            this.Meshes.Add(mesh);
                        }
                    }
                }
            }
            if (data.Length >= 72)
            {
                double left = Single(data, 11 * 4), right = Single(data, 13 * 4);
                this.TireWidth = right - left;
                this.RimRadius = Single(data, 15 * 4);
                this.TireRadius = Single(data, 17 * 4);
            }
            if (!(this.TireWidth > 0.05 && this.TireWidth < 1 && this.RimRadius > 0.05 && this.RimRadius < 1 && this.TireRadius > 0.05 && this.TireRadius < 1))
            {
                // No extents in the header (tyre models, broken rims): measured on LOD 1 as the game does for old files.
                double min = double.MaxValue, max = double.MinValue, rim = 0, tire = 0;
                foreach (Mesh mesh in this.Meshes)
                {
                    if (mesh.Lod != 1)
                    {
                        continue;
                    }
                    bool rubber = IsTire(mesh.Material);
                    foreach (Vector3 p in mesh.Base)
                    {
                        double r = Math.Sqrt((p.Y * p.Y) + (p.Z * p.Z));
                        if (rubber)
                        {
                            min = Math.Min(min, p.X);
                            max = Math.Max(max, p.X);
                            tire = Math.Max(tire, r);
                        }
                        else
                        {
                            rim = Math.Max(rim, r);
                        }
                    }
                }
                this.TireWidth = (max > min) ? max - min : 0;
                this.RimRadius = rim;
                this.TireRadius = tire;
            }
            this.closeWidth = this.TireWidth;
            if (data.Length >= 72)
            {
                double left = Single(data, 6 * 4), right = Single(data, 8 * 4);
                if (right - left > this.TireWidth * 0.7 && right - left < this.TireWidth * 1.4)
                {
                    this.closeWidth = right - left;
                    this.closeMiddle = (left + right) / 2;
                }
            }
            foreach (Mesh mesh in this.Meshes)
            {
                if (mesh.Lod == 0 && mesh.TargetA != null)
                {
                    this.closeRadius = 0;
                    break;
                }
                if (mesh.Lod == 0 && !IsTire(mesh.Material) && !IsBlur(mesh.Material))
                {
                    this.closeRadius = Math.Max(this.closeRadius, MaxRadius(mesh.Base));
                }
            }
        }

        // LODs 1-5 read and measured by the caller (a game whose files CarbinModel does not read).
        internal GameWheelModel(List<Mesh> meshes, double tireWidth, double tireRadius, double rimRadius)
        {
            this.Meshes = meshes;
            this.TireWidth = this.closeWidth = tireWidth;
            this.TireRadius = tireRadius;
            this.RimRadius = rimRadius;
        }

        public static bool IsTire(string material)
        {
            string name = (material ?? "").ToLowerInvariant();
            return name.StartsWith("tire") || name.StartsWith("tread") || name.StartsWith("sidewall");
        }

        // The materials of the 418 rims of FM4: rim, inner_rim, outer_rim, wheel_black, wheel_emblem, blur_rim, blur_lip and
        // chrome_rim, chrome_blur_rim, chrome_blur_lip.
        // The wheel turns: rim, chrome_rim and wheel_emblem fade out while the blur ones fade in (blurRimGeomTexBlend is in both shaders).
        public static bool Fades(string material)
        {
            string name = (material ?? "").ToLowerInvariant();
            return !IsBlur(name) && (name == "rim" || name.StartsWith("rim_", StringComparison.Ordinal) || name == "chrome_rim" || name == "wheel_emblem" || name == "lug_nut");
        }

        // The blur ones fade in over the others as the wheel spins up (GeomBlendStart / End, 828EBF30).
        public static bool IsBlur(string material)
        {
            return (material ?? "").IndexOf("blur", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public bool HasLod(int lod)
        {
            return this.Meshes.Exists(delegate(Mesh mesh) { return mesh.Lod == lod && mesh.Vertices.Length > 24; });    // an FH rim without that LOD keeps 3 or 4 vertices
        }

        // LOD 0 is missing or its rim has no more than this many vertices (GameCarFiles.StandInVertices; 0 = never asked).
        public bool IsStandIn(int most)
        {
            return most > 0 && !this.Meshes.Exists(delegate(Mesh mesh) { return mesh.Lod == 0 && !IsTire(mesh.Material) && !IsBlur(mesh.Material) && mesh.Vertices.Length > most; });
        }

        // The lip's radius on the car: what a LOD 0 rim and its tyre are blended to.
        public double LipRadius(GameCar.Wheel wheel)
        {
            double own = (this.closeRadius > Lip) ? this.closeRadius : this.RimRadius;
            return (own > Lip) ? own * wheel.RimDiameter / (2 * (own - Lip)) : (wheel.RimDiameter * 0.5) + Lip;
        }

        // A mesh of this rim at the wheel's size, around (0,0,0), outer face towards -X.
        public ForzaVertex[] Size(Mesh mesh, GameCar.Wheel wheel)
        {
            double width = (mesh.Lod == 0) ? this.closeWidth : this.TireWidth;
            double across = (width > 0) ? wheel.Width / width : 1;
            float middle = (mesh.Lod == 0) ? (float) this.closeMiddle : 0f;
            double lip = (mesh.Lod == 0 && this.closeRadius > Lip) ? this.closeRadius : this.RimRadius;
            double rim = (lip > Lip) ? wheel.RimDiameter / (2 * (lip - Lip)) : 1;
            double tire = (this.TireRadius > 0) ? wheel.TireDiameter / (2 * this.TireRadius) : 1;
            if (mesh.Lod == 0 && mesh.TargetA != null)
            {
                double small = 0, large = 0;
                foreach (Mesh other in this.Meshes)
                {
                    if (other.Lod == 0 && other.TargetA != null)
                    {
                        small = Math.Max(small, MaxRadius(other.Base));
                        large = Math.Max(large, MaxRadius(other.TargetA));
                    }
                }
                double blend = (large - small > 0.001) ? (this.LipRadius(wheel) - small) / (large - small) : 0;
                return Place(mesh, delegate(int i)
                {
                    Vector3 p = mesh.Base[i] + ((mesh.TargetA[i] - mesh.Base[i]) * (float) blend);
                    return new Vector3((float) ((p.X - middle) * across), p.Y, p.Z);
                });
            }
            double limit = (this.RimRadius - Lip) + (SideWallShare * (this.TireRadius - (this.RimRadius - Lip)));
            return Place(mesh, delegate(int i)
            {
                Vector3 p = mesh.Base[i];
                double r = Math.Sqrt((p.Y * p.Y) + (p.Z * p.Z));
                float scale = (float) ((mesh.Lod == 0 || r < limit) ? rim : tire);
                return new Vector3((float) ((p.X - middle) * across), p.Y * scale, p.Z * scale);
            });
        }

        // A mesh of this tyre model (one unit wide) around a rim whose lip has that radius.
        public ForzaVertex[] SizeTire(Mesh mesh, GameCar.Wheel wheel, double lipRadius)
        {
            if (mesh.TargetA == null)
            {
                double radius = MaxRadius(mesh.Base);
                float scale = (radius > 0) ? (float) (wheel.TireDiameter * 0.5 / radius) : 1f;
                return Place(mesh, delegate(int i) { return new Vector3(mesh.Base[i].X * (float) wheel.Width, mesh.Base[i].Y * scale, mesh.Base[i].Z * scale); });
            }
            double tread = 0, treadLarge = 0, bead = double.MaxValue, beadLarge = double.MaxValue;
            foreach (Mesh other in this.Meshes)
            {
                if (other.Lod != 0 || other.TargetA == null)
                {
                    continue;
                }
                tread = Math.Max(tread, MaxRadius(other.Base));
                treadLarge = Math.Max(treadLarge, MaxRadius(other.TargetA));
                for (int i = 0; i < other.Base.Length; i++)
                {
                    double r = Radius(other.Base[i]);
                    if (r < bead)
                    {
                        bead = r;
                        beadLarge = Radius(other.TargetB[i]);
                    }
                }
            }
            float outside = (treadLarge - tread > 0.001) ? (float) (((wheel.TireDiameter * 0.5) - tread) / (treadLarge - tread)) : 0f;
            float inside = (beadLarge - bead > 0.001) ? (float) ((lipRadius - bead) / (beadLarge - bead)) : 0f;
            return Place(mesh, delegate(int i)
            {
                Vector3 p = mesh.Base[i] + ((mesh.TargetA[i] - mesh.Base[i]) * outside) + ((mesh.TargetB[i] - mesh.Base[i]) * inside);
                return new Vector3(p.X * (float) wheel.Width, p.Y, p.Z);
            });
        }

        // The ambient light baked in FM4's vertices (SH0, bytes 24-31: a level, then a direction whose axes are -y, z, -x of the
        // model), in the order of ForzaCarSubSection's vertices. Null: the file has none.
        // FM3 has the same four numbers at 20 of a car's 40 bytes and at 16 of a wheel's 44.
        // FH1 and FH2: one byte each, bytes 24-27 of 28.
        public static Vector4[] BakedLight(CarbinModel.SubSection raw, CarbinModel.VertexBuffer buffer, int count)
        {
            int stride = buffer.Stride, place = (stride == 32) ? 24 : (stride == 40) ? 20 : (stride == 44) ? 16 : (stride == 28) ? 24 : -1;
            if (place < 0 || buffer.Data == null || buffer.Data.Length < buffer.Count * stride)
            {
                return null;
            }
            Vector4[] baked = new Vector4[count];
            bool[] seen = new bool[buffer.Count];
            int met = 0;
            foreach (int index in raw.Indices)
            {
                if (index < 0 || index >= seen.Length || index == (raw.IndexSize == 2 ? 0xFFFF : 0xFFFFFF) || seen[index])
                {
                    continue;
                }
                seen[index] = true;
                if (met == count)
                {
                    return null;
                }
                int at = (index * stride) + place;
                if (stride == 28)
                {
                    baked[met++] = new Vector4(Small(buffer.Data[at]), -Small(buffer.Data[at + 3]), -Small(buffer.Data[at + 1]), Small(buffer.Data[at + 2]));
                    continue;
                }
                baked[met++] = new Vector4(Norm(buffer.Data, at), -Norm(buffer.Data, at + 6), -Norm(buffer.Data, at + 2), Norm(buffer.Data, at + 4));
            }
            return (met == count) ? baked : null;
        }

        private static float Small(byte value)
        {
            return Math.Max(-1f, (sbyte) value / 127f);
        }

        private static float Norm(byte[] data, int offset)
        {
            return Math.Max(-1f, (short) ((data[offset] << 8) | data[offset + 1]) / 32767f);
        }

        // The baked light of a wheel mounted on the right, whose model is turned half a turn.
        public static Vector4[] Turned(Vector4[] baked, bool turn)
        {
            if (baked == null || !turn)
            {
                return baked;
            }
            Vector4[] result = new Vector4[baked.Length];
            for (int i = 0; i < baked.Length; i++)
            {
                result[i] = new Vector4(baked[i].X, -baked[i].Y, baked[i].Z, -baked[i].W);
            }
            return result;
        }

        // The sized wheel on the car: the files are left wheels (outer face -X), the right ones are turned half a turn.
        public static void Mount(ForzaVertex[] vertices, GameCar.Wheel wheel, bool turn)
        {
            Matrix place = (turn ? Matrix.CreateRotationY(MathHelper.Pi) : Matrix.Identity) * Matrix.CreateRotationZ(wheel.Camber) * Matrix.CreateTranslation(wheel.Centre);
            for (int i = 0; i < vertices.Length; i++)
            {
                vertices[i].position = Vector3.Transform(vertices[i].position, place);
                vertices[i].normal = Vector3.TransformNormal(vertices[i].normal, place);
            }
        }

        private static ForzaVertex[] Place(Mesh mesh, Func<int, Vector3> position)
        {
            ForzaVertex[] vertices = (ForzaVertex[]) mesh.Vertices.Clone();
            for (int i = 0; i < vertices.Length; i++)
            {
                vertices[i].position = position(i);
            }
            return vertices;
        }

        // ForzaCarSubSection numbers its vertices in the order the raw indices meet them (Utilities.GenerateVertices): the
        // same walk gives the buffer's vertex behind each one.
        private static Mesh Read(CarbinModel.SubSection raw, ForzaCarSubSection sub, double[] positions, byte[] table, byte[] words)
        {
            Mesh mesh = new Mesh();
            mesh.Material = sub.Name;
            mesh.Lod = sub.Lod;
            mesh.Indices = sub.Indices;
            mesh.Vertices = sub.Vertices;
            int count = sub.Vertices.Length, met = 0, limit = positions.Length / 3;
            bool[] seen = new bool[limit];
            mesh.Base = new Vector3[count];
            mesh.TargetA = (table != null || words != null) ? new Vector3[count] : null;
            mesh.TargetB = (table != null || words != null) ? new Vector3[count] : null;
            foreach (int index in raw.Indices)
            {
                if (index < 0 || index >= limit || index == (raw.IndexSize == 2 ? 0xFFFF : 0xFFFFFF) || seen[index])
                {
                    continue;
                }
                seen[index] = true;
                if (met == count)
                {
                    throw new InvalidDataException(sub.Name);
                }
                mesh.Base[met] = new Vector3((float) positions[index * 3], (float) positions[(index * 3) + 1], (float) positions[(index * 3) + 2]);
                if (table != null)
                {
                    mesh.TargetA[met] = Polar(table, index * 16);
                    mesh.TargetB[met] = Polar(table, (index * 16) + 8);
                }
                else if (words != null)
                {
                    mesh.TargetA[met] = mesh.Base[met] + Move(words, (index * WordStride) + 24);
                    mesh.TargetB[met] = mesh.Base[met] + Move(words, (index * WordStride) + 36);
                }
                met++;
            }
            if (met != count)
            {
                throw new InvalidDataException(sub.Name);
            }
            return mesh;
        }

        // FM3 keeps the same two targets inside its 44-byte wheel vertex, as moves: TEXCOORD5 at 24 (the rim's, the tyre's tread) and
        // TEXCOORD8 at 36 (the tyre's bead). 11:11:10 words: the move is 2 y (x, sqrt(1 - x x - z z), z), 000003FF = none. Read in the
        // vertex shaders of techniques rim and sidewall (shaders_v11.fxobj): they add them times wheelMorph, as FM4's do.
        private const int WordStride = 44;
        private const uint NoMove = 0x3FF;

        private static bool HasMoves(CarbinModel.VertexBuffer buffer)
        {
            for (int i = 0; buffer.Stride == WordStride && i < buffer.Count; i++)
            {
                if (Word(buffer.Data, (i * WordStride) + 24) != NoMove || Word(buffer.Data, (i * WordStride) + 36) != NoMove)
                {
                    return true;
                }
            }
            return false;
        }

        private static uint Word(byte[] data, int offset)
        {
            return ((uint) data[offset] << 24) | ((uint) data[offset + 1] << 16) | ((uint) data[offset + 2] << 8) | data[offset + 3];
        }

        private static Vector3 Move(byte[] data, int offset)
        {
            uint word = Word(data, offset);
            if (word == NoMove)
            {
                return Vector3.Zero;
            }
            float x = Math.Max(-1f, ((int) (word << 21) >> 21) / 1023f), y = Math.Max(-1f, ((int) (word << 10) >> 21) / 1023f), z = Math.Max(-1f, ((int) word >> 22) / 511f);
            return new Vector3(x, (float) Math.Sqrt(Math.Max(0f, 1f - (x * x) - (z * z))), z) * (2f * y);
        }

        private sealed class InvalidDataException : Exception
        {
            public InvalidDataException(string mesh) : base("The wheel's mesh " + mesh + " is not read alike by the two readers.")
            {
            }
        }

        // Four halves: y / L, x / L, L, z / L.
        private static Vector3 Polar(byte[] data, int offset)
        {
            float length = Half(data, offset + 4);
            return new Vector3(Half(data, offset + 2) * length, Half(data, offset) * length, Half(data, offset + 6) * length);
        }

        private static float Half(byte[] data, int offset)
        {
            int bits = (data[offset] << 8) | data[offset + 1];
            int exponent = (bits >> 10) & 31, mantissa = bits & 1023;
            double value = (exponent == 0) ? mantissa * Math.Pow(2, -24) : (1 + (mantissa / 1024.0)) * Math.Pow(2, exponent - 15);
            return (float) (((bits & 0x8000) != 0) ? -value : value);
        }

        private static double Single(byte[] data, int offset)
        {
            return BitConverter.ToSingle(new byte[] { data[offset + 3], data[offset + 2], data[offset + 1], data[offset] }, 0);
        }

        private static double Radius(Vector3 p)
        {
            return Math.Sqrt((p.Y * p.Y) + (p.Z * p.Z));
        }

        private static double MaxRadius(Vector3[] points)
        {
            double max = 0;
            foreach (Vector3 p in points)
            {
                max = Math.Max(max, Radius(p));
            }
            return max;
        }
    }
}
