using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using Microsoft.Xna.Framework;

namespace ForzaStudio
{
    // PART > Add Boss Kit (2026-12-29, user: "bisogna creare un boss kit per il volante che fluttua", with the Top Secret Silvia as the
    // example): an aftermarket wheel is flat, so on a car whose own wheel has a deep hub it hangs in front of the column. The hub is made
    // here (a turned piece of ours, no game data), as long as the distance to the column, and becomes part of the wheel: it turns with it.
    internal static class BossKit
    {
        public const float Least = 0.008f, Most = 0.25f;                // metres: a shorter gap is not seen, a longer one is no column
        private const float Inner = 0.022f, Outer = 0.05f, Into = 0.03f, Slice = 0.004f;

        // Distances along the steering axis from the rim's plane, towards the driver positive.
        public struct Span
        {
            public float Hub, Column;
            public bool Found;                  // the cabin has something behind the wheel

            public float Gap
            {
                get { return this.Hub - this.Column; }
            }
        }

        // radius in metres at a place from the hub (0) to the column (1); two radii at one place are a step
        private static readonly float[][] Turned =
        {
            new float[] { 0, 0 }, new float[] { 0, 0.036f }, new float[] { 0.12f, 0.036f }, new float[] { 0.16f, 0.030f }, new float[] { 0.38f, 0.030f }, new float[] { 0.42f, 0.039f },
            new float[] { 0.52f, 0.039f }, new float[] { 0.54f, 0.036f }, new float[] { 0.58f, 0.036f }, new float[] { 0.60f, 0.039f }, new float[] { 0.72f, 0.039f }, new float[] { 0.78f, 0.033f }, new float[] { 1, 0.033f }
        };

        private static readonly float[][] Plain = { new float[] { 0, 0 }, new float[] { 0, 0.036f }, new float[] { 1, 0.034f } };

        // Where the wheel's hub ends and where the cabin starts behind it. Null when the file has no steering axis or no such wheel.
        public static Span? Measure(CarbinModel cockpit, string wheel)
        {
            Vector3 at, axis;
            float rim;
            CarbinModel.Section section = cockpit.Find(wheel);
            if (section == null || !CabinParts.WheelAxis(cockpit, section, true, out at, out axis, out rim))
            {
                return null;
            }
            // the deepest place where the wheel goes all around the axis: a thin pin off the centre is no hub (the Supra RZ kit's wheel)
            Vector3 u = Vector3.Normalize(Vector3.Cross(Vector3.UnitX, axis)), v = Vector3.Cross(axis, u);
            SortedDictionary<int, int> around = new SortedDictionary<int, int>();       // 4 mm slices -> the eighths of the circle with something in
            Each(section, delegate(Vector3 p)
            {
                float along = Vector3.Dot(p - at, axis);
                Vector3 off = p - at - (axis * along);
                float away = off.Length();
                if (away > Inner && away < Outer)
                {
                    int slice = (int) Math.Floor((along - rim) / Slice), eighth = (int) Math.Floor((Math.Atan2(Vector3.Dot(off, v), Vector3.Dot(off, u)) / (Math.PI / 4)) + 4) & 7, seen;
                    around.TryGetValue(slice, out seen);
                    around[slice] = seen | (1 << eighth);
                }
            });
            float back = 0;                     // a wheel without a middle: from the rim
            foreach (KeyValuePair<int, int> slice in around)
            {
                int full = 0;
                for (int k = 0; k < 8; k++)
                {
                    full += (slice.Value >> k) & 1;
                }
                if (full >= 7)
                {
                    back = slice.Key * Slice;
                    break;
                }
            }
            Span span = new Span { Hub = back, Column = float.MinValue };
            foreach (CarbinModel.Section other in cockpit.Sections)
            {
                if (!other.Name.StartsWith("interior", StringComparison.OrdinalIgnoreCase) || other.Name.StartsWith(HaltechScreen.Part, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                Each(other, delegate(Vector3 p)
                {
                    float along = Vector3.Dot(p - at, axis), away = (p - at - (axis * along)).Length();
                    along -= rim;
                    if (away < Outer && along < 0.05f && along > back - Most)
                    {
                        span.Column = Math.Max(span.Column, along);
                        span.Found = true;
                    }
                });
            }
            return span;
        }

        // The model file with the hub in its wheel; null when it has no such wheel. FM3: made on the FM4 form of the file, then only the wheel
        // goes back into the FM3 file, as Import OBJ does (PartObjImport): the other parts keep every byte.
        public static byte[] AddTo(byte[] file, string wheel, bool closeUp, Span span, Bitmap picture)
        {
            bool old = CarbinModel.IsMotorsport3File(file);
            CarbinModel model = new CarbinModel(old ? PartSource.Motorsport3AsMotorsport4(file) : file);
            if (model.Find(wheel) == null)
            {
                return null;
            }
            Add(model, wheel, closeUp, span, picture);
            if (!old)
            {
                return model.ToBytes();
            }
            CarModelFolder.Plan plan = new CarModelFolder.Plan();
            plan.Parts.Add(new CarModelFolder.PartPlan { Kind = CarModelFolder.Main, Part = wheel });
            return CarModelFolder.ToMotorsport3(plan, CarModelFolder.Main, model, file, new System.Text.StringBuilder());
        }

        // The hub added to the wheel of that model file, in every LOD the wheel has there. picture: the texture its colours are in.
        private static void Add(CarbinModel model, string wheel, bool closeUp, Span span, Bitmap picture)
        {
            Vector3 at, axis;
            float rim;
            CarbinModel.Section section = model.Find(wheel);
            if (!CabinParts.WheelAxis(model, section, closeUp, out at, out axis, out rim))
            {
                throw new InvalidOperationException("The file has no steering axis.");
            }
            string material = Material(section);
            Vector2 uv = Colour(model, section, material, picture);
            bool turned = Turns(section);
            Vector3 from = at + (axis * (rim + span.Hub + 0.002f)), to = at + (axis * (rim + span.Column - Into));
            Dictionary<uint, ObjMesh> lods = new Dictionary<uint, ObjMesh>();
            foreach (uint lod in PartImport.Lods(section))
            {
                lods[lod] = Turn(from, to, (lod == 0) ? Turned : Plain, (lod == 0) ? 32 : (lod == 1) ? 12 : 6, material, uv, turned);
            }
            string extra = wheel + "boss";
            model.DuplicateSection(wheel, extra);
            model.RebuildLods(extra, lods, null, false);
            model.MergeSection(extra, wheel);
        }

        private static ObjMesh Turn(Vector3 from, Vector3 to, float[][] shape, int sides, string material, Vector2 uv, bool turned)
        {
            Vector3 along = to - from, axis = Vector3.Normalize(along);
            Vector3 u = Vector3.Normalize(Vector3.Cross(Math.Abs(axis.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY, axis)), v = Vector3.Cross(axis, u);
            ObjMesh mesh = new ObjMesh();
            ObjMesh.Material into = new ObjMesh.Material { Name = material, Exact = true };
            mesh.Materials.Add(into);
            float length = along.Length();
            for (int i = 1; i < shape.Length; i++)
            {
                float[] a = shape[i - 1], b = shape[i];
                float run = (b[0] - a[0]) * length, rise = b[1] - a[1], slope = (float) Math.Sqrt((run * run) + (rise * rise));
                if (slope < 1e-6f)
                {
                    continue;
                }
                for (int s = 0; s < sides; s++)
                {
                    ObjMesh.Corner[] c = new ObjMesh.Corner[4];
                    for (int k = 0; k < 4; k++)
                    {
                        float[] ring = (k < 2) ? a : b;
                        double angle = Math.PI * 2 * (s + (k % 2)) / sides;
                        Vector3 outwards = (u * (float) Math.Cos(angle)) + (v * (float) Math.Sin(angle));
                        c[k] = new ObjMesh.Corner { Position = from + (along * ring[0]) + (outwards * ring[1]), Normal = Vector3.Normalize((outwards * (run / slope)) - (axis * (rise / slope))), HasNormal = true, Uv = uv, HasUv = true };
                    }
                    foreach (int[] t in new int[][] { new int[] { 0, 1, 2 }, new int[] { 1, 3, 2 } })
                    {
                        ObjMesh.Corner x = c[t[0]], y = c[t[1]], z = c[t[2]];
                        Vector3 face = Vector3.Cross(y.Position - x.Position, z.Position - x.Position);
                        if (face.LengthSquared() < 1e-16f)
                        {
                            continue;           // the point in the middle of the lid
                        }
                        bool same = Vector3.Dot(face, x.Normal + y.Normal + z.Normal) > 0;
                        into.Triangles.Add((same == turned) ? new ObjMesh.Corner[] { x, y, z } : new ObjMesh.Corner[] { x, z, y });
                    }
                }
            }
            return mesh;
        }

        // True when the file's triangles turn as their normals say.
        private static bool Turns(CarbinModel.Section section)
        {
            int with = 0, against = 0;
            foreach (ObjMesh.Material material in ObjMesh.FromLod(section, PartImport.Lods(section)[0]).Materials)
            {
                foreach (ObjMesh.Corner[] t in material.Triangles)
                {
                    float dot = Vector3.Dot(Vector3.Cross(t[1].Position - t[0].Position, t[2].Position - t[0].Position), t[0].Normal + t[1].Normal + t[2].Normal);
                    with += (dot > 0) ? 1 : 0;
                    against += (dot < 0) ? 1 : 0;
                }
            }
            return with >= against;
        }

        private static string Material(CarbinModel.Section section)
        {
            List<ObjMesh.Material> all = ObjMesh.FromLod(section, PartImport.Lods(section)[0]).Materials;
            foreach (string wanted in new string[] { "metal", "plastic", "bump_plastic", "mottled", "chrome" })
            {
                if (all.Exists(delegate(ObjMesh.Material m) { return m.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase); }))
                {
                    return wanted;
                }
            }
            all.Sort(delegate(ObjMesh.Material a, ObjMesh.Material b) { return b.Triangles.Count.CompareTo(a.Triangles.Count); });
            return all[0].Name;
        }

        // A point of the texture with an even dark grey, among those the wheel (or else the cabin) shows in that material already.
        private static Vector2 Colour(CarbinModel model, CarbinModel.Section wheel, string material, Bitmap picture)
        {
            Vector2 first = Vector2.Zero, best = Vector2.Zero;
            double least = double.MaxValue;
            bool any = false;
            CabinParts.Pixels pixels = (picture == null) ? null : new CabinParts.Pixels(picture);
            foreach (CarbinModel.Section section in model.Sections)
            {
                if (section != wheel && !section.Name.StartsWith("interior", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                foreach (uint lod in PartImport.Lods(section))
                {
                    ObjMesh.Material found = ObjMesh.FromLod(section, lod).Materials.Find(delegate(ObjMesh.Material m) { return m.Name.Equals(material, StringComparison.OrdinalIgnoreCase); });
                    foreach (ObjMesh.Corner[] t in (found == null) ? new List<ObjMesh.Corner[]>() : found.Triangles)
                    {
                        Vector2 uv = (t[0].Uv + t[1].Uv + t[2].Uv) / 3;
                        if (!any || section == wheel && first == Vector2.Zero)
                        {
                            first = uv;
                            any = true;
                        }
                        if (pixels == null || uv.X < 0 || uv.X > 1 || uv.Y < 0 || uv.Y > 1)
                        {
                            continue;
                        }
                        double off = 0;
                        for (int k = 0; k < 9; k++)
                        {
                            System.Drawing.Color c = pixels.At(uv.X + (((k % 3) - 1) * 0.003), 1 - uv.Y + (((k / 3) - 1) * 0.003));
                            off = Math.Max(off, Math.Abs(c.R - 48) + Math.Abs(c.G - 48) + Math.Abs(c.B - 50));
                        }
                        if (off < least)
                        {
                            least = off;
                            best = uv;
                        }
                    }
                }
            }
            return (least < double.MaxValue) ? best : first;
        }

        // Points all over the closest LOD's faces, 1 cm apart at most near the wheel's middle.
        private static void Each(CarbinModel.Section section, Action<Vector3> at)
        {
            foreach (ObjMesh.Material material in ObjMesh.FromLod(section, PartImport.Lods(section)[0]).Materials)
            {
                foreach (ObjMesh.Corner[] t in material.Triangles)
                {
                    Vector3 a = t[0].Position, b = t[1].Position - a, c = t[2].Position - a;
                    int steps = Math.Max(1, Math.Min(40, (int) Math.Ceiling(Math.Max(b.Length(), Math.Max(c.Length(), (b - c).Length())) / 0.01f)));
                    for (int i = 0; i <= steps; i++)
                    {
                        for (int j = 0; i + j <= steps; j++)
                        {
                            at(a + (b * ((float) i / steps)) + (c * ((float) j / steps)));
                        }
                    }
                }
            }
        }

        public static string Centimetres(float metres)
        {
            return (metres * 100).ToString("0.0", CultureInfo.CurrentCulture) + " cm";
        }
    }
}
