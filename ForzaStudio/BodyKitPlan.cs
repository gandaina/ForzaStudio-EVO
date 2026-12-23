using System;
using System.Collections.Generic;
using System.Linq;

namespace ForzaStudio
{
    // Body kits (2026-12-16), step 1: how a donor car (already in the target game's form) fits on the target car, and which
    // of its parts differ from the stock ones. Reads only. Method proven by hand on the FM4 Supra RZ with three FM2 kits.
    public sealed class BodyKitPlan
    {
        public sealed class Part
        {
            public string Name;            // in the donor
            public string Stock;           // same part of the target (null = the target has none)
            public double Changed;         // share of its vertices farther than Same from the stock part (1 when there is none)
            public double Farthest;        // metres
            public bool Use { get { return this.Stock == null || this.Changed > 0.02; } }
        }

        public const double Same = 0.006;      // metres: FM2 and FM4 meshes of the same panel differ by less
        public const double MaxSpread = 0.008; // metres: more = the donor is not built on the target car

        // The greenhouse is what a kit leaves alone: it gives the offset, and the disagreement tells a wrong base car.
        private static readonly string[] Anchors = { "glassf", "glassr", "glasslf", "glassrf", "glasslr", "glassrr" };

        public double[] Offset = new double[3];   // add to the donor's positions
        public double Spread;                     // largest disagreement between the anchors used
        public List<string> AnchorsUsed = new List<string>();
        public List<string> AnchorsLeftOut = new List<string>();
        public List<Part> Parts = new List<Part>();

        public bool Fits
        {
            get { return this.AnchorsUsed.Count >= 2 && this.Spread <= MaxSpread; }
        }

        public static BodyKitPlan Analyse(CarbinModel donor, CarbinModel target)
        {
            BodyKitPlan plan = new BodyKitPlan();
            plan.Align(donor, target);
            if (plan.AnchorsUsed.Count > 0)
            {
                plan.Compare(donor, target);
            }
            return plan;
        }

        private static CarbinModel.Section Find(CarbinModel model, string name)
        {
            return model.Sections.FirstOrDefault(s => s.Lod.Count > 0 && string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
        }

        private static double Median(IEnumerable<double> values)
        {
            double[] v = values.OrderBy(q => q).ToArray();
            return v.Length == 0 ? 0 : (v.Length % 2 == 1) ? v[v.Length / 2] : (v[(v.Length / 2) - 1] + v[v.Length / 2]) / 2;
        }

        // Per anchor, six differences (min and max of each axis). An anchor the kit changed (a smaller rear glass) is left out.
        private void Align(CarbinModel donor, CarbinModel target)
        {
            Dictionary<string, double[]> diffs = new Dictionary<string, double[]>();
            foreach (string name in Anchors)
            {
                CarbinModel.Section a = Find(donor, name), b = Find(target, name);
                if (a == null || b == null)
                {
                    continue;
                }
                double[] p = Box(a), q = Box(b);
                diffs[name] = Enumerable.Range(0, 6).Select(i => q[i] - p[i]).ToArray();
            }
            if (diffs.Count == 0)
            {
                return;
            }
            double[] middle = Enumerable.Range(0, 3).Select(c => Median(diffs.Values.SelectMany(d => new[] { d[c], d[c + 3] }))).ToArray();
            foreach (KeyValuePair<string, double[]> d in diffs)
            {
                double worst = Enumerable.Range(0, 6).Max(i => Math.Abs(d.Value[i] - middle[i % 3]));
                if (worst <= MaxSpread)
                {
                    this.AnchorsUsed.Add(d.Key);
                    this.Spread = Math.Max(this.Spread, worst);
                }
                else
                {
                    this.AnchorsLeftOut.Add(string.Format("{0} ({1:0.0} cm)", d.Key, worst * 100));
                }
            }
            List<double[]> used = this.AnchorsUsed.Select(n => diffs[n]).ToList();
            this.Offset = Enumerable.Range(0, 3).Select(c => used.Count == 0 ? middle[c] : Median(used.SelectMany(d => new[] { d[c], d[c + 3] }))).ToArray();
        }

        private static double[] Box(CarbinModel.Section s)
        {
            double[] p = CarbinModel.Positions(s, s.Lod);
            double[] box = { 99, 99, 99, -99, -99, -99 };
            foreach (int v in Lod1Vertices(s))
            {
                for (int c = 0; c < 3; c++)
                {
                    box[c] = Math.Min(box[c], p[(v * 3) + c]);
                    box[c + 3] = Math.Max(box[c + 3], p[(v * 3) + c]);
                }
            }
            return box;
        }

        private static List<int[]> Lod1Faces(CarbinModel.Section s)
        {
            uint lod = s.SubSections.Where(q => q.Lod > 0).Select(q => q.Lod).DefaultIfEmpty(1u).Min();
            return s.SubSections.Where(q => q.Lod == lod).SelectMany(q => CarbinModel.StripTriangles(q)).Where(f => f.All(v => v < s.Lod.Count)).ToList();
        }

        private static List<int> Lod1Vertices(CarbinModel.Section s)
        {
            return Lod1Faces(s).SelectMany(f => f).Distinct().ToList();
        }

        private void Compare(CarbinModel donor, CarbinModel target)
        {
            foreach (CarbinModel.Section s in donor.Sections.Where(q => q.Lod.Count > 0))
            {
                CarbinModel.Section t = Find(target, s.Name);
                Part part = new Part { Name = s.Name, Stock = t == null ? null : t.Name, Changed = 1 };
                this.Parts.Add(part);
                if (t == null)
                {
                    continue;
                }
                double[] p = CarbinModel.Positions(s, s.Lod), q = CarbinModel.Positions(t, t.Lod);
                List<int> vertices = Lod1Vertices(s);
                int step = Math.Max(1, vertices.Count / 600), seen = 0, far = 0;
                List<int[]> faces = Lod1Faces(t);
                for (int i = 0; i < vertices.Count; i += step)
                {
                    int v = vertices[i] * 3;
                    double d = Distance(faces, q, p[v] + this.Offset[0], p[v + 1] + this.Offset[1], p[v + 2] + this.Offset[2]);
                    seen++;
                    far += d > Same ? 1 : 0;
                    part.Farthest = Math.Max(part.Farthest, d);
                }
                part.Changed = seen == 0 ? 0 : (double)far / seen;
            }
        }

        private static double Distance(List<int[]> faces, double[] q, double x, double y, double z)
        {
            double best = double.MaxValue;
            foreach (int[] f in faces)
            {
                best = Math.Min(best, SquaredDistance(q, f[0] * 3, f[1] * 3, f[2] * 3, x, y, z));
            }
            return Math.Sqrt(best);
        }

        // Point to triangle, squared (Ericson, Real-Time Collision Detection 5.1.5).
        private static double SquaredDistance(double[] q, int a, int b, int c, double x, double y, double z)
        {
            double abx = q[b] - q[a], aby = q[b + 1] - q[a + 1], abz = q[b + 2] - q[a + 2];
            double acx = q[c] - q[a], acy = q[c + 1] - q[a + 1], acz = q[c + 2] - q[a + 2];
            double apx = x - q[a], apy = y - q[a + 1], apz = z - q[a + 2];
            double d1 = (abx * apx) + (aby * apy) + (abz * apz), d2 = (acx * apx) + (acy * apy) + (acz * apz);
            double s, t;
            double bpx = x - q[b], bpy = y - q[b + 1], bpz = z - q[b + 2];
            double d3 = (abx * bpx) + (aby * bpy) + (abz * bpz), d4 = (acx * bpx) + (acy * bpy) + (acz * bpz);
            double cpx = x - q[c], cpy = y - q[c + 1], cpz = z - q[c + 2];
            double d5 = (abx * cpx) + (aby * cpy) + (abz * cpz), d6 = (acx * cpx) + (acy * cpy) + (acz * cpz);
            double va = (d3 * d6) - (d5 * d4), vb = (d5 * d2) - (d1 * d6), vc = (d1 * d4) - (d3 * d2);
            if (d1 <= 0 && d2 <= 0) { s = 0; t = 0; }
            else if (d3 >= 0 && d4 <= d3) { s = 1; t = 0; }
            else if (d6 >= 0 && d5 <= d6) { s = 0; t = 1; }
            else if (vc <= 0 && d1 >= 0 && d3 <= 0) { s = d1 / (d1 - d3); t = 0; }
            else if (vb <= 0 && d2 >= 0 && d6 <= 0) { s = 0; t = d2 / (d2 - d6); }
            else if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0) { t = (d4 - d3) / ((d4 - d3) + (d5 - d6)); s = 1 - t; }
            else { double n = 1 / (va + vb + vc); s = vb * n; t = vc * n; }
            double dx = apx - (abx * s) - (acx * t), dy = apy - (aby * s) - (acy * t), dz = apz - (abz * s) - (acz * t);
            double r = (dx * dx) + (dy * dy) + (dz * dz);
            return double.IsNaN(r) ? double.MaxValue : r;
        }
    }
}
