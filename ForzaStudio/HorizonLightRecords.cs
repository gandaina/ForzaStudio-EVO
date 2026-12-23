namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Linq;

    // DIRECT PORTS INTO FH1, W4 (2026-12-11, prototype E:\DEV\fm4dev\DirectPorts\toFH1\w4w5, README there): the light
    // block of an FH main model (u32 E at header 0x154, then E records of 0x20 bytes; docs/FH_vs_FM4_CARBIN.md section 8)
    // built from the SOURCE car's own lamp parts, in any game's layout (FM4 / FH / FM3 through CarbinModel.Positions,
    // FM2 through Fm2CarbinModel.Positions). Nothing is copied from an FH car.
    //
    // Record (big endian): float x, y, -z | S16 x 3 beam direction (unit x 32767) | b18 element number | b19 headlight kind
    // (front type 01: 1 hidhead, 2 xenonhead, 3 oldhead, 4 road beam; rear type 01: 4) | b20 side 1 left (x < 0), 2 right |
    // b21 type 01 headlight / rear position lamp, 02 + 04 rear red lamps, 08 indicator, 10 reverse | b22-24 RGB | b25
    // strength | b26 glow texture number (hypothesis) | b27-29 small S8 offset | b30, b31 cone inner / outer degrees.
    //
    // Measured on the 176 FH1 cars (w4stat.txt) and the 77 cars FH1 and FM4 share (w4check.txt):
    //  - position: the lamp's own lamp-material cluster (single linkage 2.5 cm, clusters within 8 cm merged; x / y = the
    //    cluster's bounding box centre, z = its frontmost z on headlights, its box centre on rear lamps: best of the
    //    link / merge / z variants in w4sweep.txt);
    //    direction (0, 0, +1) front, (0, 0, -1) rear (FH: 5304 / 5304 unit, z sign = front / rear, x mostly 0);
    //  - layout most cars use: front elements (type 01, b19 = kind), rear position lamp (type 01, b19 4, b18 2) on the
    //    first rear element, types 02 and 04 on every rear element, road beam (type 01, b19 4) on the main headlight
    //    2 cm ahead of it (118 / 350 beams exactly +20 mm, 270 / 350 at the element's x / y), reverse (type 10);
    //    left record before right, groups in that order;
    //  - values = the FH1 mode of each group: elements 9B8C5F / DCDCFF / A0A08C by kind, b25 13 / 0F / 0F, b26 2 / 1 / 4,
    //    cone 30/50; beam 9696FF (kind 1, 2) or E6E67D (kind 3), b25 B3, b26 7, cone 30/70; rear position 640000 b25 39
    //    b26 7 30/50; 02 / 04 FF0000 b25 20 b26 5 30/50; reverse 808080 b25 0F b26 6 255/255; b27-29 = 0.
    // Kind: an FH source names it (hidhead / xenonhead / oldhead materials); otherwise by the car's year (FH1: kind 3 on
    // 56 + 38 + 28 + 12 + 46 cars of the 1960s-2000s, kind 2 / 1 on 2000s-2010s): year >= 2000 -> 2, else 3.
    // Not decoded (U2): what tells 02 from 04 (FH puts both on the same lamps on most cars), b25's unit, b27-29.
    // Checked against FH1's own records (w4check.txt), built from the FM4 model of the 77 shared cars: 621 / 1016 records
    // within 5 cm of a built record of the same type and side, 870 within 15 cm; type / side / direction right on every
    // matched record, kind 88 %, colour 68 %, b26 87 %, cone 57 %, b25 54 %; beam and rear position pair counts equal on
    // 73 / 74 of 77 cars, front elements 28, 02 / 04 40 / 41 (FH often has 1 lamp where the model has 2-3 clusters);
    // FH1 has no reverse record on 34 of the cars whose model has reverse_light (written anyway). Indicators (08, 122 of
    // 5304 FH records) are not written. FM3 source (52 cars): 422 / 699 within 5 cm, 601 within 15 cm.
    public static class HorizonLightRecords
    {
        public const int RecordSize = 0x20;

        // clustering and placement (w4check.txt)
        private const double LinkDistance = 0.025;
        private const double MergeDistance = 0.08;
        private const bool FrontZOutermost = true;
        private const bool RearZOutermost = false;

        public enum Lamp
        {
            None,
            Head,
            Tail,
            Reverse,
        }

        // A vertex of a lamp material, in car space (metres; front = -z, as FM4 / FH / FM3 / FM2 models).
        public struct LampPoint
        {
            public double X, Y, Z;
            public Lamp Lamp;
            public int Kind;          // FH material names only: 1 hidhead, 2 xenonhead, 3 oldhead; 0 unknown
            public bool LampPart;     // the vertex is in a headlight* / taillight* part
        }

        private sealed class Cluster
        {
            public List<LampPoint> Points = new List<LampPoint>();
            public double X, Y, Z;
            public int Kind;
        }

        // Lamp class of a material name: FM4 / FM3 / FM2 names (head_light, tail_light, reverse_light) and FH1's
        // (hidhead, xenonhead, oldhead, fullbeam, taillight2S, taillightst, reverse_light). Lenses, reflectors and
        // detail_glass_* are not lamps (the records sit on the lamp's own emissive mesh, lightsrc.txt).
        public static Lamp LampOf(string material, out int kind)
        {
            kind = 0;
            string m = (material ?? string.Empty).ToLowerInvariant();
            if (m.StartsWith("hidhead", StringComparison.Ordinal))
            {
                kind = 1;
                return Lamp.Head;
            }
            if (m.StartsWith("xenonhead", StringComparison.Ordinal))
            {
                kind = 2;
                return Lamp.Head;
            }
            if (m.StartsWith("oldhead", StringComparison.Ordinal))
            {
                kind = 3;
                return Lamp.Head;
            }
            if (m.StartsWith("head_light", StringComparison.Ordinal) || m.StartsWith("headlight_lamp", StringComparison.Ordinal) || m.StartsWith("fullbeam", StringComparison.Ordinal))
            {
                return Lamp.Head;
            }
            if (m.StartsWith("tail_light", StringComparison.Ordinal) || m.StartsWith("taillight", StringComparison.Ordinal))
            {
                return Lamp.Tail;
            }
            if (m.StartsWith("reverse_light", StringComparison.Ordinal))
            {
                return Lamp.Reverse;
            }
            return Lamp.None;
        }

        // The lamp vertices of a main model in its own layout (FM4, FH, or FM3 opened with allowMotorsport3): subsections of
        // LOD 1 (the main model's top LOD). Interior / cockpit parts are skipped (dash lamps).
        public static List<LampPoint> LampPointsOf(CarbinModel main)
        {
            List<LampPoint> points = new List<LampPoint>();
            foreach (CarbinModel.Section section in main.Sections)
            {
                if (IsInterior(section.Name) || section.Lod == null || section.Lod.Count == 0)
                {
                    continue;
                }
                double[] positions = null;
                foreach (CarbinModel.SubSection sub in section.SubSections)
                {
                    int kind;
                    Lamp lamp = LampOf(sub.Name, out kind);
                    if (sub.Lod != 1 || lamp == Lamp.None)
                    {
                        continue;
                    }
                    if (positions == null)
                    {
                        positions = CarbinModel.Positions(section, section.Lod);
                    }
                    AddPoints(points, positions, sub.Indices, section.Lod.Count, 0, lamp, kind, IsLampPart(section.Name));
                }
            }
            return points;
        }

        // FM2: mesh indices are relative to the part's first vertex; LOD 1 meshes.
        public static List<LampPoint> LampPointsOf(Fm2CarbinModel main)
        {
            List<LampPoint> points = new List<LampPoint>();
            foreach (Fm2CarbinModel.Part part in main.Parts)
            {
                if (IsInterior(part.Name) || part.VertexCount == 0)
                {
                    continue;
                }
                double[] positions = null;
                foreach (Fm2CarbinModel.Mesh mesh in part.Meshes)
                {
                    int kind;
                    Lamp lamp = LampOf(mesh.MaterialName, out kind);
                    if (mesh.Lod != 1 || lamp == Lamp.None)
                    {
                        continue;
                    }
                    if (positions == null)
                    {
                        positions = main.Positions(part);
                    }
                    AddPoints(points, positions, mesh.Indices, part.VertexCount, 0, lamp, kind, IsLampPart(part.Name));
                }
            }
            return points;
        }

        public static byte[] LightBlockFrom(CarbinModel main, int year)
        {
            return Build(LampPointsOf(main), year);
        }

        public static byte[] LightBlockFrom(Fm2CarbinModel main, int year)
        {
            return Build(LampPointsOf(main), year);
        }

        // The car's year from its media name (..._98 -> 1998, ..._10 -> 2010); 0 when the name does not end in two digits.
        public static int YearOf(string mediaName)
        {
            if (string.IsNullOrEmpty(mediaName) || mediaName.Length < 3)
            {
                return 0;
            }
            string tail = mediaName.Substring(mediaName.Length - 2);
            int yy;
            if (mediaName[mediaName.Length - 3] != '_' || !int.TryParse(tail, out yy))
            {
                return 0;
            }
            return (yy < 30) ? 2000 + yy : 1900 + yy;
        }

        // u32 E + E records. E = 0 when the model has no lamp material (the game then shows no car lights).
        public static byte[] Build(List<LampPoint> points, int year)
        {
            List<Cluster>[] head = Sides(points, Lamp.Head, 3);
            List<Cluster>[] tail = Sides(points, Lamp.Tail, 3);
            List<Cluster>[] reverse = Sides(points, Lamp.Reverse, 1);
            int kind = 0;
            foreach (LampPoint p in points)
            {
                if (p.Lamp == Lamp.Head && p.Kind != 0)
                {
                    kind = p.Kind;
                    break;
                }
            }
            if (kind == 0)
            {
                kind = (year >= 2000) ? 2 : 3;
            }
            List<byte[]> records = new List<byte[]>();

            // front elements: the main (biggest) headlight is element 1, the others 0, 2, 3 (FH1: 1 on 278, 0 on 226)
            int elements = Math.Max(head[0].Count, head[1].Count);
            for (int e = 0; e < elements; e++)
            {
                int number = (e == 0) ? 1 : (e == 1) ? 0 : e;
                for (int side = 0; side < 2; side++)
                {
                    Cluster c = Pick(head, side, e);
                    int k = (c.Kind != 0) ? c.Kind : kind;
                    uint rgb = (k == 1) ? 0xA0A08Cu : (k == 2) ? 0xDCDCFFu : 0x9B8C5Fu;
                    records.Add(Record(c, side, 0, number, k, 1, rgb, (k == 3) ? 0x13 : 0x0F, (k == 1) ? 4 : (k == 2) ? 1 : 2, 30, 50));
                }
            }

            // rear position lamp on the first rear element (b18 2, b19 4: 346 / 348 FH1 records)
            int rears = Math.Max(tail[0].Count, tail[1].Count);
            if (rears > 0)
            {
                for (int side = 0; side < 2; side++)
                {
                    records.Add(Record(Pick(tail, side, 0), side, 0, 2, 4, 1, 0x640000, 0x39, 7, 30, 50));
                }
            }

            // rear red lamps: type 02, then 04, on every rear element
            foreach (int type in new[] { 2, 4 })
            {
                for (int e = 0; e < rears; e++)
                {
                    for (int side = 0; side < 2; side++)
                    {
                        records.Add(Record(Pick(tail, side, e), side, 0, e, 0, type, 0xFF0000, 0x20, 5, 30, 50));
                    }
                }
            }

            // road beam on the main headlight, 2 cm ahead of it
            if (elements > 0)
            {
                for (int side = 0; side < 2; side++)
                {
                    records.Add(Record(Pick(head, side, 0), side, -0.02, 1, 4, 1, (kind == 3) ? 0xE6E67Du : 0x9696FFu, 0xB3, 7, 30, 70));
                }
            }

            // reverse lamps
            if (Math.Max(reverse[0].Count, reverse[1].Count) > 0)
            {
                for (int side = 0; side < 2; side++)
                {
                    records.Add(Record(Pick(reverse, side, 0), side, 0, 0, 0, 0x10, 0x808080, 0x0F, 6, 255, 255));
                }
            }

            byte[] block = new byte[4 + (records.Count * RecordSize)];
            PutU32(block, 0, (uint) records.Count);
            for (int i = 0; i < records.Count; i++)
            {
                Buffer.BlockCopy(records[i], 0, block, 4 + (i * RecordSize), RecordSize);
            }
            return block;
        }

        // The cluster for a side; a side the model lacks takes the other side's lamp mirrored (lamps are symmetric).
        private static Cluster Pick(List<Cluster>[] sides, int side, int element)
        {
            List<Cluster> own = sides[side];
            if (element < own.Count)
            {
                return own[element];
            }
            List<Cluster> other = sides[1 - side];
            Cluster source = (element < other.Count) ? other[element] : (own.Count > 0 ? own[own.Count - 1] : other[other.Count - 1]);
            if ((source.X < 0) == (side == 0))
            {
                return source;
            }
            return new Cluster { X = -source.X, Y = source.Y, Z = source.Z, Kind = source.Kind, Points = source.Points };
        }

        // dz: offset along the car's length, metres, negative = forward (the beam).
        private static byte[] Record(Cluster c, int side, double dz, int element, int b19, int type, uint rgb, int b25, int b26, int coneIn, int coneOut)
        {
            byte[] r = new byte[RecordSize];
            bool front = c.Z < 0;
            PutF32(r, 0, (float) c.X);
            PutF32(r, 4, (float) c.Y);
            PutF32(r, 8, (float) -(c.Z + dz));
            PutS16(r, 16, front ? 32767 : -32767);
            r[18] = (byte) element;
            r[19] = (byte) b19;
            r[20] = (byte) (side + 1);
            r[21] = (byte) type;
            r[22] = (byte) (rgb >> 16);
            r[23] = (byte) (rgb >> 8);
            r[24] = (byte) rgb;
            r[25] = (byte) b25;
            r[26] = (byte) b26;
            r[30] = (byte) coneIn;
            r[31] = (byte) coneOut;
            return r;
        }

        // Clusters of one lamp class, left (x < 0) and right, biggest first, at most max per side.
        private static List<Cluster>[] Sides(List<LampPoint> all, Lamp lamp, int max)
        {
            List<LampPoint> points = all.Where(p => p.Lamp == lamp).ToList();
            // lamp parts (headlightL, taillightR ...) win over the same material elsewhere (bumper fog lamps, trunk strips)
            if (points.Any(p => p.LampPart))
            {
                points = points.Where(p => p.LampPart).ToList();
            }
            List<Cluster>[] result = new List<Cluster>[2];
            for (int side = 0; side < 2; side++)
            {
                List<LampPoint> own = points.Where(p => (p.X < 0) == (side == 0)).ToList();
                result[side] = Clusters(own, front: lamp == Lamp.Head).Take(max).ToList();
            }
            return result;
        }

        // Single linkage at 4 cm, then clusters whose boxes' centres are within 8 cm merged; clusters on the middle of the
        // car (|x| < 0.2 m: high brake lamps, plate lamps) and of fewer than 3 vertices are dropped. Duplicated part
        // variants (bumperFa / bumperFrace) fall into the same cluster.
        private static List<Cluster> Clusters(List<LampPoint> points, bool front)
        {
            int n = points.Count;
            int[] parent = Enumerable.Range(0, n).ToArray();
            Func<int, int> find = null;
            find = i => parent[i] == i ? i : (parent[i] = find(parent[i]));
            double link = LinkDistance * LinkDistance;
            for (int i = 0; i < n; i++)
            {
                for (int j = i + 1; j < n; j++)
                {
                    double dx = points[i].X - points[j].X, dy = points[i].Y - points[j].Y, dz = points[i].Z - points[j].Z;
                    if ((dx * dx) + (dy * dy) + (dz * dz) < link)
                    {
                        parent[find(i)] = find(j);
                    }
                }
            }
            Dictionary<int, Cluster> byRoot = new Dictionary<int, Cluster>();
            for (int i = 0; i < n; i++)
            {
                Cluster c;
                if (!byRoot.TryGetValue(find(i), out c))
                {
                    byRoot[find(i)] = c = new Cluster();
                }
                c.Points.Add(points[i]);
            }
            List<Cluster> clusters = byRoot.Values.ToList();
            foreach (Cluster c in clusters)
            {
                Place(c, front);
            }
            bool merged = true;
            while (merged)
            {
                merged = false;
                for (int i = 0; i < clusters.Count && !merged; i++)
                {
                    for (int j = i + 1; j < clusters.Count && !merged; j++)
                    {
                        double dx = clusters[i].X - clusters[j].X, dy = clusters[i].Y - clusters[j].Y, dz = clusters[i].Z - clusters[j].Z;
                        if ((dx * dx) + (dy * dy) + (dz * dz) < MergeDistance * MergeDistance)
                        {
                            clusters[i].Points.AddRange(clusters[j].Points);
                            clusters.RemoveAt(j);
                            Place(clusters[i], front);
                            merged = true;
                        }
                    }
                }
            }
            return clusters.Where(c => c.Points.Count >= 3 && Math.Abs(c.X) >= 0.2).OrderByDescending(c => c.Points.Count).ToList();
        }

        // x / y: bounding box centre; z: frontmost on headlights, box centre on rear lamps (FrontZOutermost / RearZOutermost).
        private static void Place(Cluster c, bool front)
        {
            double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue, maxY = double.MinValue, minZ = double.MaxValue, maxZ = double.MinValue;
            foreach (LampPoint p in c.Points)
            {
                minX = Math.Min(minX, p.X);
                maxX = Math.Max(maxX, p.X);
                minY = Math.Min(minY, p.Y);
                maxY = Math.Max(maxY, p.Y);
                minZ = Math.Min(minZ, p.Z);
                maxZ = Math.Max(maxZ, p.Z);
                if (p.Kind != 0)
                {
                    c.Kind = p.Kind;
                }
            }
            c.X = (minX + maxX) / 2;
            c.Y = (minY + maxY) / 2;
            c.Z = (front ? FrontZOutermost : RearZOutermost) ? (front ? minZ : maxZ) : (minZ + maxZ) / 2;
        }

        private static void AddPoints(List<LampPoint> points, double[] positions, List<int> indices, int count, int first, Lamp lamp, int kind, bool lampPart)
        {
            HashSet<int> seen = new HashSet<int>();
            foreach (int raw in indices)
            {
                int i = raw - first;
                if (i < 0 || i >= count || !seen.Add(i))
                {
                    continue;   // strip restart markers
                }
                points.Add(new LampPoint { X = positions[i * 3], Y = positions[(i * 3) + 1], Z = positions[(i * 3) + 2], Lamp = lamp, Kind = kind, LampPart = lampPart });
            }
        }

        private static bool IsInterior(string part)
        {
            string p = (part ?? string.Empty).ToLowerInvariant();
            return p.StartsWith("interior", StringComparison.Ordinal) || p.Contains("cockpit") || p.StartsWith("dash", StringComparison.Ordinal);
        }

        private static bool IsLampPart(string part)
        {
            string p = (part ?? string.Empty).ToLowerInvariant();
            return p.StartsWith("headlight", StringComparison.Ordinal) || p.StartsWith("taillight", StringComparison.Ordinal);
        }

        private static void PutU32(byte[] d, int o, uint v)
        {
            d[o] = (byte) (v >> 24);
            d[o + 1] = (byte) (v >> 16);
            d[o + 2] = (byte) (v >> 8);
            d[o + 3] = (byte) v;
        }

        private static void PutF32(byte[] d, int o, float v)
        {
            PutU32(d, o, BitConverter.ToUInt32(BitConverter.GetBytes(v), 0));
        }

        private static void PutS16(byte[] d, int o, int v)
        {
            d[o] = (byte) (v >> 8);
            d[o + 1] = (byte) v;
        }
    }
}
