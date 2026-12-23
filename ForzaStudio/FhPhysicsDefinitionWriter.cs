namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Xml;

    // DIRECT PORTS INTO FH1, W5 (2026-12-11, prototype E:\DEV\fm4dev\DirectPorts\toFH1\w4w5, README there): the
    // physicsdefinition.bin an FH car zip needs, built from the SOURCE car (physics/maxdata.xml + its main model; FM games
    // keep their collision in maxdata.xml only). The reverse of FhPhysicsDefinition.ReadSpheres; layout (big endian,
    // floats too), every rule below holds on 176 / 176 FH1 files (w5hull.txt):
    //   u32 1, u32 13, u32 1 | 30 floats | u32 shape count | shapes | trailer u32 1, u16 0, u32 0xFFFFFFFF
    //   sphere: u32 0, u16 flags (2 body, 1 contact point, as maxdata Flags), float x, y, z, radius (maxdata frame)
    //   hull:   u32 2, u32 size, blob (one per file):
    //     +0x00 02 04 00 00 + 12 zero bytes | +0x10 4 x 4 identity matrix | +0x50 u32 offsets: vertices, vertex records,
    //     edges, faces | +0x60 u8 V, E, F, 0 | +0x64 u32 size | +0x68 zeros, 0x18 + 16 x (F / 2) bytes |
    //     vertices V x (x, y, z, 0) | vertex records V x (u32 list A, u32 list B, u8 2 x degree, u8 degree, 0, 0), the
    //     lists right after the records: A = the vertex's edges ascending, then for each of its faces the edge leaving the
    //     vertex in that face's order; B = its faces ascending | edges E x (u8, u8) | faces F x (u32 list, u8 count, 0, 0, 0)
    //     then the vertex lists (clockwise seen from outside: the right-hand normal points inwards on 176 / 176).
    //     V - E + F = 2; size = faces offset + 8F + 2E.
    // The 30 floats (f00-f29), measured (w5frame.txt / w5check.txt):
    //   f00 = 0.01 (the game rescales by the real mass);
    //   f01-f09 = A = m x the solid hull's unit-mass inertia tensor about a point q: free fit < 1 % on 156 / 176 cars,
    //     m = 0.0111 (median, p10-p90 0.0101-0.0119), q = hull box centre + (0.307, -0.263, -1.052) (medians, MAD 0.016 /
    //     0.029 / 0.081: q.x is off the symmetry plane on every FH car, hence A's non-zero xy / xz terms);
    //   f10-f18 = A inverse (exact on every car);
    //   f27-29 = P: x = sphere box centre x + 0.2955 (MAD 0.026), y = sphere box centre y (exact on most cars),
    //     z = hull box centre z - 0.964 (MAD 0.026);
    //   f19-21 = half extents of the box centred on P holding every sphere (exact, 1 mm, 176 / 176);
    //   f22, f23-25: NOT decoded (U4): FH1 regressions f22 = 1.2538 f21 + 0.4576 (r 0.966), f23 = 0.4821 f29 (r 0.878),
    //     f24 = -0.32258 f29 - 0.47255 (r 0.72), f25 = -1.3463 f29 + 0.0743 (r 0.907); f26 = 0.
    // Hull: FH's is a convex "station" body of 20-24 vertices inside maxdata's BoundingBox (x within 1.3 cm, top 4.1 cm
    // below MaxY, centre z = box centre z + BottomCenterWheelbasePos.z, MAD 1.3 cm), flat bottom 0.30 m above the model's
    // lowest point (MAD 2.3 cm); 157 / 176 have 6 cross-sections. Built here: those 6 sections placed and sized from the
    // source's own BoundingBox by the FH1 median ratios below, the convex hull of their 24 corners. (Sections measured on
    // the model instead were tried first: mirrors, wings and bumper corners made A 34 % off; the box ratios give 5 %.)
    // Checked (w5check.txt, 175 FH1 cars from their own maxdata + model): hull volume / FH 1.006 median (p10-p90 0.92-1.10),
    // A 4.8 % median (p90 11 %), B 4.8 %, P 2.6 / 0 / 3.1 cm, f19-21 3.6 / 0 / 4.7 cm on cars with a valid maxdata;
    // every built file re-reads with FhPhysicsDefinition.ReadSpheres and passes all hull rules above (w5hull_built.txt).
    public static class FhPhysicsDefinitionWriter
    {
        public const double HullMass = 0.0111;
        private static readonly double[] QOffset = { 0.307, -0.263, -1.052 };
        // FH1 hull sections (157 / 176 hulls have exactly 6, w5stations.txt), medians: position along the box (front = 0,
        // z from BoundingBox + BottomCenterWheelbasePos.z), half width / box half width, top above the bottom / box top
        // above the bottom.
        private static readonly double[] StationZ = { 0.011, 0.080, 0.337, 0.529, 0.902, 0.989 };
        private static readonly double[] StationHalfWidth = { 0.674, 0.965, 0.981, 0.984, 0.946, 0.577 };
        private static readonly double[] StationTop = { 0.603, 0.734, 0.965, 0.963, 0.551, 0.386 };
        private const double BottomAboveModel = 0.30;   // FH1: hull bottom - model's lowest point, median (MAD 0.023)
        private const double BottomAboveBox = 0.082;    // no model: hull bottom - box MinY, median (p10-p90 -0.07..0.18)

        // physicsdefinition.bin from the source car's maxdata.xml and main-model vertices (car space, metres; see
        // ModelPoints). Returns null when maxdata.xml has no BoundingBox or no valid sphere.
        public static byte[] Build(XmlDocument maxdata, List<double[]> modelPoints)
        {
            XmlElement box = maxdata.SelectSingleNode("//Collision/BoundingBox") as XmlElement;
            XmlElement bottom = maxdata.SelectSingleNode("//Misc/BottomCenterWheelbasePos") as XmlElement;
            List<FhPhysicsDefinition.Sphere> spheres = SpheresOf(maxdata.SelectSingleNode("//Collision/CollSpheres") as XmlElement);
            if (box == null || spheres.Count == 0)
            {
                return null;
            }
            double[] min = { Number(box, "MinX"), Number(box, "MinY"), Number(box, "MinZ") };
            double[] max = { Number(box, "MaxX"), Number(box, "MaxY"), Number(box, "MaxZ") };
            double shiftZ = (bottom == null) ? 0 : Number(bottom, "z");
            List<double[]> hull = HullPoints(min, max, shiftZ, modelPoints);
            List<int[]> faces;
            List<double[]> vertices = ConvexHull(hull, out faces);
            return Write(spheres, vertices, faces);
        }

        // Main-model vertices: LOD 1 subsections of every section (FM4 / FH / FM3 layouts, CarbinModel.Positions).
        public static List<double[]> ModelPoints(CarbinModel main)
        {
            List<double[]> points = new List<double[]>();
            foreach (CarbinModel.Section section in main.Sections)
            {
                if (section.Lod == null || section.Lod.Count == 0)
                {
                    continue;
                }
                double[] positions = null;
                HashSet<int> seen = new HashSet<int>();
                foreach (CarbinModel.SubSection sub in section.SubSections)
                {
                    if (sub.Lod != 1)
                    {
                        continue;
                    }
                    positions = positions ?? CarbinModel.Positions(section, section.Lod);
                    foreach (int i in sub.Indices)
                    {
                        if (i >= 0 && i < section.Lod.Count && seen.Add(i))
                        {
                            points.Add(new double[] { positions[i * 3], positions[(i * 3) + 1], positions[(i * 3) + 2] });
                        }
                    }
                }
            }
            return points;
        }

        // FM2: LOD 1 meshes (indices relative to the part's first vertex).
        public static List<double[]> ModelPoints(Fm2CarbinModel main)
        {
            List<double[]> points = new List<double[]>();
            foreach (Fm2CarbinModel.Part part in main.Parts)
            {
                if (part.VertexCount == 0)
                {
                    continue;
                }
                double[] positions = null;
                HashSet<int> seen = new HashSet<int>();
                foreach (Fm2CarbinModel.Mesh mesh in part.Meshes)
                {
                    if (mesh.Lod != 1)
                    {
                        continue;
                    }
                    positions = positions ?? main.Positions(part);
                    foreach (int i in mesh.Indices)
                    {
                        if (i >= 0 && i < part.VertexCount && seen.Add(i))
                        {
                            points.Add(new double[] { positions[i * 3], positions[(i * 3) + 1], positions[(i * 3) + 2] });
                        }
                    }
                }
            }
            return points;
        }

        // maxdata CollSpheres with PosOffset / PosScale / RadiusScale applied; Flags kept (2 when missing).
        public static List<FhPhysicsDefinition.Sphere> SpheresOf(XmlElement collSpheres)
        {
            List<FhPhysicsDefinition.Sphere> list = new List<FhPhysicsDefinition.Sphere>();
            if (collSpheres == null)
            {
                return list;
            }
            double ox = Number(collSpheres, "PosOffsetX", 0), oy = Number(collSpheres, "PosOffsetY", 0), oz = Number(collSpheres, "PosOffsetZ", 0);
            double ps = Number(collSpheres, "PosScale", 1), rs = Number(collSpheres, "RadiusScale", 1);
            foreach (XmlNode node in collSpheres.ChildNodes)
            {
                XmlElement e = node as XmlElement;
                if (e == null)
                {
                    continue;
                }
                double r = Number(e, "Radius", double.NaN) * rs;
                double x = Number(e, "PosX", double.NaN), y = Number(e, "PosY", double.NaN), z = Number(e, "PosZ", double.NaN);
                if (!(r > 0) || double.IsInfinity(r) || double.IsNaN(x) || double.IsNaN(y) || double.IsNaN(z))
                {
                    continue;
                }
                int flags = (int) Number(e, "Flags", 2);
                list.Add(new FhPhysicsDefinition.Sphere { Flags = flags, X = (x * ps) + ox, Y = (y * ps) + oy, Z = (z * ps) + oz, Radius = r });
            }
            return list;
        }

        // The 24 section corners: x = +-half width, y = flat bottom / section top, z = section position. Sections from the
        // box (FH1 medians); the bottom from the model's lowest point when there is a model (tighter than from the box).
        private static List<double[]> HullPoints(double[] boxMin, double[] boxMax, double shiftZ, List<double[]> model)
        {
            double z0 = boxMin[2] + shiftZ, z1 = boxMax[2] + shiftZ, length = z1 - z0;
            double half = Math.Max(Math.Abs(boxMin[0]), Math.Abs(boxMax[0]));
            double bottom = (model != null && model.Count > 0) ? model.Min(p => p[1]) + BottomAboveModel : boxMin[1] + BottomAboveBox;
            bottom = Math.Min(Math.Max(bottom, boxMin[1]), boxMax[1] - 0.2);
            double height = boxMax[1] - bottom;
            List<double[]> points = new List<double[]>();
            for (int s = 0; s < StationZ.Length; s++)
            {
                double z = z0 + (StationZ[s] * length);
                foreach (double sx in new double[] { -1, 1 })
                {
                    points.Add(new double[] { sx * half * StationHalfWidth[s], bottom, z });
                    points.Add(new double[] { sx * half * StationHalfWidth[s], bottom + (height * StationTop[s]), z });
                }
            }
            return points;
        }

        // Convex hull of a few points (brute force over point triples, fine for 24): the hull's corner points and its
        // faces as vertex loops, clockwise seen from outside (FH's winding). Coplanar triangles form one polygon.
        public static List<double[]> ConvexHull(List<double[]> input, out List<int[]> faces)
        {
            const double Eps = 1e-5;
            List<double[]> pts = new List<double[]>();
            foreach (double[] p in input)
            {
                if (!pts.Any(q => Dist2(p, q) < 1e-10))
                {
                    pts.Add(p);
                }
            }
            double[] centre = new double[3];
            foreach (double[] p in pts)
            {
                for (int c = 0; c < 3; c++)
                {
                    centre[c] += p[c] / pts.Count;
                }
            }
            List<double[]> planes = new List<double[]>();   // outward unit normal + d
            List<List<int>> onPlane = new List<List<int>>();
            int n = pts.Count;
            for (int i = 0; i < n; i++)
            {
                for (int j = i + 1; j < n; j++)
                {
                    for (int k = j + 1; k < n; k++)
                    {
                        double[] nn = Cross(Sub(pts[j], pts[i]), Sub(pts[k], pts[i]));
                        double len = Math.Sqrt(Dot(nn, nn));
                        if (len < 1e-9)
                        {
                            continue;
                        }
                        for (int c = 0; c < 3; c++)
                        {
                            nn[c] /= len;
                        }
                        double d = Dot(nn, pts[i]);
                        if (Dot(nn, centre) > d)
                        {
                            for (int c = 0; c < 3; c++)
                            {
                                nn[c] = -nn[c];
                            }
                            d = -d;
                        }
                        if (pts.Any(p => Dot(nn, p) - d > Eps))
                        {
                            continue;
                        }
                        if (planes.Any(pl => Math.Abs(pl[0] - nn[0]) + Math.Abs(pl[1] - nn[1]) + Math.Abs(pl[2] - nn[2]) < 1e-6 && Math.Abs(pl[3] - d) < Eps))
                        {
                            continue;
                        }
                        planes.Add(new double[] { nn[0], nn[1], nn[2], d });
                        onPlane.Add(Enumerable.Range(0, n).Where(t => Math.Abs(Dot(nn, pts[t]) - d) <= Eps).ToList());
                    }
                }
            }
            // each face: its points' 2D convex hull (drops points on an edge), ordered clockwise seen from outside
            List<int[]> loops = new List<int[]>();
            for (int f = 0; f < planes.Count; f++)
            {
                loops.Add(PlanarLoop(pts, onPlane[f], planes[f]));
            }
            // keep only corner points, renumber
            List<int> used = loops.SelectMany(l => l).Distinct().OrderBy(t => t).ToList();
            Dictionary<int, int> map = new Dictionary<int, int>();
            List<double[]> vertices = new List<double[]>();
            foreach (int t in used)
            {
                map[t] = vertices.Count;
                vertices.Add(pts[t]);
            }
            faces = loops.Select(l => l.Select(t => map[t]).ToArray()).ToList();
            return vertices;
        }

        private static int[] PlanarLoop(List<double[]> pts, List<int> ids, double[] plane)
        {
            double[] nn = { plane[0], plane[1], plane[2] };
            double[] u = Math.Abs(nn[0]) < 0.9 ? Cross(nn, new double[] { 1, 0, 0 }) : Cross(nn, new double[] { 0, 1, 0 });
            double ul = Math.Sqrt(Dot(u, u));
            for (int c = 0; c < 3; c++)
            {
                u[c] /= ul;
            }
            double[] v = Cross(nn, u);
            // 2D monotone chain; (u, v, n) right handed, so counter-clockwise in (u, v) = counter-clockwise seen from outside
            List<int> sorted = ids.OrderBy(t => Dot(pts[t], u)).ThenBy(t => Dot(pts[t], v)).ToList();
            Func<int, int, int, double> turn = (a, b, c) =>
            {
                double ax = Dot(pts[b], u) - Dot(pts[a], u), ay = Dot(pts[b], v) - Dot(pts[a], v);
                double bx = Dot(pts[c], u) - Dot(pts[a], u), by = Dot(pts[c], v) - Dot(pts[a], v);
                return (ax * by) - (ay * bx);
            };
            List<int> hull = new List<int>();
            for (int pass = 0; pass < 2; pass++)
            {
                int start = hull.Count;
                foreach (int t in sorted)
                {
                    while (hull.Count >= start + 2 && turn(hull[hull.Count - 2], hull[hull.Count - 1], t) <= 1e-9)
                    {
                        hull.RemoveAt(hull.Count - 1);
                    }
                    hull.Add(t);
                }
                hull.RemoveAt(hull.Count - 1);
                sorted.Reverse();
            }
            hull.Reverse();   // clockwise seen from outside
            return hull.ToArray();
        }

        // The file: header, the 30 floats, the spheres (maxdata order), the hull, the trailer.
        public static byte[] Write(List<FhPhysicsDefinition.Sphere> spheres, List<double[]> vertices, List<int[]> faces)
        {
            double[] f = Floats(spheres, vertices, faces);
            byte[] blob = HullBlob(vertices, faces);
            List<byte> o = new List<byte>();
            PutU32(o, 1);
            PutU32(o, 13);
            PutU32(o, 1);
            foreach (double x in f)
            {
                PutF32(o, x);
            }
            PutU32(o, (uint) (spheres.Count + 1));
            foreach (FhPhysicsDefinition.Sphere s in spheres)
            {
                PutU32(o, 0);
                o.Add((byte) (s.Flags >> 8));
                o.Add((byte) s.Flags);
                PutF32(o, s.X);
                PutF32(o, s.Y);
                PutF32(o, s.Z);
                PutF32(o, s.Radius);
            }
            PutU32(o, 2);
            PutU32(o, (uint) blob.Length);
            o.AddRange(blob);
            PutU32(o, 1);
            o.Add(0);
            o.Add(0);
            PutU32(o, 0xFFFFFFFF);
            return o.ToArray();
        }

        public static double[] Floats(List<FhPhysicsDefinition.Sphere> spheres, List<double[]> vertices, List<int[]> faces)
        {
            double[] f = new double[30];
            f[0] = 0.01;
            double[] hmin = new double[3], hmax = new double[3], smin = new double[3], smax = new double[3];
            for (int c = 0; c < 3; c++)
            {
                hmin[c] = vertices.Min(v => v[c]);
                hmax[c] = vertices.Max(v => v[c]);
                smin[c] = spheres.Min(s => Coord(s, c) - s.Radius);
                smax[c] = spheres.Max(s => Coord(s, c) + s.Radius);
            }
            double[] q = new double[3];
            for (int c = 0; c < 3; c++)
            {
                q[c] = ((hmin[c] + hmax[c]) / 2) + QOffset[c];
            }
            double[,] a = UnitInertia(vertices, faces, q);
            for (int i = 0; i < 3; i++)
            {
                for (int j = 0; j < 3; j++)
                {
                    a[i, j] *= HullMass;
                    f[1 + (i * 3) + j] = a[i, j];
                }
            }
            double[,] b = Inverse(a);
            for (int i = 0; i < 3; i++)
            {
                for (int j = 0; j < 3; j++)
                {
                    f[10 + (i * 3) + j] = b[i, j];
                }
            }
            double[] p = { ((smin[0] + smax[0]) / 2) + 0.2955, (smin[1] + smax[1]) / 2, ((hmin[2] + hmax[2]) / 2) - 0.964 };
            for (int c = 0; c < 3; c++)
            {
                f[27 + c] = p[c];
                f[19 + c] = spheres.Max(s => Math.Abs(Coord(s, c) - p[c]) + s.Radius);
            }
            f[22] = (1.2538 * f[21]) + 0.4576;
            f[23] = 0.4821 * f[29];
            f[24] = (-0.32258 * f[29]) - 0.47255;
            f[25] = (-1.3463 * f[29]) + 0.0743;
            f[26] = 0;
            return f;
        }

        private static byte[] HullBlob(List<double[]> vertices, List<int[]> faces)
        {
            int v = vertices.Count, fc = faces.Count;
            // edges: unique vertex pairs, in face order; stored as traversed by the later face (FH: most edges)
            List<int[]> edges = new List<int[]>();
            foreach (int[] face in faces)
            {
                for (int t = 0; t < face.Length; t++)
                {
                    int a = face[t], b = face[(t + 1) % face.Length];
                    int e = edges.FindIndex(x => (x[0] == a && x[1] == b) || (x[0] == b && x[1] == a));
                    if (e < 0)
                    {
                        edges.Add(new int[] { b, a });
                    }
                    else
                    {
                        edges[e] = new int[] { a, b };
                    }
                }
            }
            int ec = edges.Count;
            if (v > 255 || ec > 255 || fc > 255 || v - ec + fc != 2)
            {
                throw new InvalidOperationException(string.Format("Collision hull: V {0} E {1} F {2} is not a closed hull FH can store.", v, ec, fc));
            }
            Func<int, int, int> edgeOf = (a, b) => edges.FindIndex(x => (x[0] == a && x[1] == b) || (x[0] == b && x[1] == a));
            int ov = 0x68 + 0x18 + (16 * (fc / 2));
            int orc = ov + (16 * v);
            int lists = orc + (12 * v);
            int oe = lists + (6 * ec);
            int of = oe + (2 * ec);
            int size = of + (8 * fc) + (2 * ec);
            byte[] d = new byte[size];
            d[0] = 2;
            d[1] = 4;
            for (int i = 0; i < 4; i++)
            {
                Put(d, 0x10 + (i * 20), 1f);
            }
            Put(d, 0x50, (uint) ov);
            Put(d, 0x54, (uint) orc);
            Put(d, 0x58, (uint) oe);
            Put(d, 0x5C, (uint) of);
            d[0x60] = (byte) v;
            d[0x61] = (byte) ec;
            d[0x62] = (byte) fc;
            Put(d, 0x64, (uint) size);
            int at = lists;
            for (int i = 0; i < v; i++)
            {
                Put(d, ov + (i * 16), (float) vertices[i][0]);
                Put(d, ov + (i * 16) + 4, (float) vertices[i][1]);
                Put(d, ov + (i * 16) + 8, (float) vertices[i][2]);
                List<int> myEdges = Enumerable.Range(0, ec).Where(e => edges[e][0] == i || edges[e][1] == i).ToList();
                List<int> myFaces = Enumerable.Range(0, fc).Where(x => faces[x].Contains(i)).ToList();
                int r = orc + (i * 12);
                Put(d, r, (uint) at);
                Put(d, r + 4, (uint) (at + (2 * myFaces.Count)));
                d[r + 8] = (byte) (2 * myFaces.Count);
                d[r + 9] = (byte) myFaces.Count;
                foreach (int e in myEdges)
                {
                    d[at++] = (byte) e;
                }
                foreach (int x in myFaces)
                {
                    int[] face = faces[x];
                    int t = Array.IndexOf(face, i);
                    d[at++] = (byte) edgeOf(i, face[(t + 1) % face.Length]);
                }
                foreach (int x in myFaces)
                {
                    d[at++] = (byte) x;
                }
            }
            for (int e = 0; e < ec; e++)
            {
                d[oe + (2 * e)] = (byte) edges[e][0];
                d[oe + (2 * e) + 1] = (byte) edges[e][1];
            }
            at = of + (8 * fc);
            for (int x = 0; x < fc; x++)
            {
                Put(d, of + (8 * x), (uint) at);
                d[of + (8 * x) + 4] = (byte) faces[x].Length;
                foreach (int t in faces[x])
                {
                    d[at++] = (byte) t;
                }
            }
            return d;
        }

        // Unit-mass inertia tensor of the solid polyhedron about q (fan tetrahedra; faces any winding, sign fixed).
        public static double[,] UnitInertia(List<double[]> v, List<int[]> faces, double[] q)
        {
            double vol = 0;
            double[,] m2 = new double[3, 3];
            foreach (int[] fc in faces)
            {
                for (int t = 1; t + 1 < fc.Length; t++)
                {
                    double[] a = Sub(v[fc[0]], q), b = Sub(v[fc[t]], q), c = Sub(v[fc[t + 1]], q);
                    double det = Dot(a, Cross(b, c));
                    vol += det / 6;
                    for (int i = 0; i < 3; i++)
                    {
                        for (int j = 0; j < 3; j++)
                        {
                            m2[i, j] += det / 120 * ((2 * ((a[i] * a[j]) + (b[i] * b[j]) + (c[i] * c[j]))) + (a[i] * b[j]) + (a[j] * b[i]) + (a[i] * c[j]) + (a[j] * c[i]) + (b[i] * c[j]) + (b[j] * c[i]));
                        }
                    }
                }
            }
            double tr = (m2[0, 0] + m2[1, 1] + m2[2, 2]) / vol;
            double[,] inertia = new double[3, 3];
            for (int i = 0; i < 3; i++)
            {
                for (int j = 0; j < 3; j++)
                {
                    inertia[i, j] = ((i == j) ? tr : 0) - (m2[i, j] / vol);
                }
            }
            return inertia;
        }

        private static double[,] Inverse(double[,] m)
        {
            double det = (m[0, 0] * ((m[1, 1] * m[2, 2]) - (m[1, 2] * m[2, 1]))) - (m[0, 1] * ((m[1, 0] * m[2, 2]) - (m[1, 2] * m[2, 0]))) + (m[0, 2] * ((m[1, 0] * m[2, 1]) - (m[1, 1] * m[2, 0])));
            double[,] r = new double[3, 3];
            for (int i = 0; i < 3; i++)
            {
                for (int j = 0; j < 3; j++)
                {
                    int i1 = (j + 1) % 3, i2 = (j + 2) % 3, j1 = (i + 1) % 3, j2 = (i + 2) % 3;
                    r[i, j] = ((m[i1, j1] * m[i2, j2]) - (m[i1, j2] * m[i2, j1])) / det;
                }
            }
            return r;
        }

        private static double Coord(FhPhysicsDefinition.Sphere s, int c)
        {
            return (c == 0) ? s.X : (c == 1) ? s.Y : s.Z;
        }

        private static double Number(XmlElement e, string name, double fallback = 0)
        {
            double value;
            return double.TryParse(e.GetAttribute(name), NumberStyles.Float, CultureInfo.InvariantCulture, out value) ? value : fallback;
        }

        private static double Dist2(double[] a, double[] b)
        {
            double[] d = Sub(a, b);
            return Dot(d, d);
        }

        private static double[] Sub(double[] a, double[] b)
        {
            return new double[] { a[0] - b[0], a[1] - b[1], a[2] - b[2] };
        }

        private static double Dot(double[] a, double[] b)
        {
            return (a[0] * b[0]) + (a[1] * b[1]) + (a[2] * b[2]);
        }

        private static double[] Cross(double[] a, double[] b)
        {
            return new double[] { (a[1] * b[2]) - (a[2] * b[1]), (a[2] * b[0]) - (a[0] * b[2]), (a[0] * b[1]) - (a[1] * b[0]) };
        }

        private static void PutU32(List<byte> o, uint v)
        {
            o.Add((byte) (v >> 24));
            o.Add((byte) (v >> 16));
            o.Add((byte) (v >> 8));
            o.Add((byte) v);
        }

        private static void PutF32(List<byte> o, double v)
        {
            PutU32(o, BitConverter.ToUInt32(BitConverter.GetBytes((float) v), 0));
        }

        private static void Put(byte[] d, int at, uint v)
        {
            d[at] = (byte) (v >> 24);
            d[at + 1] = (byte) (v >> 16);
            d[at + 2] = (byte) (v >> 8);
            d[at + 3] = (byte) v;
        }

        private static void Put(byte[] d, int at, float v)
        {
            Put(d, at, BitConverter.ToUInt32(BitConverter.GetBytes(v), 0));
        }
    }
}
