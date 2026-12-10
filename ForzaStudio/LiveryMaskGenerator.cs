namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using Microsoft.Xna.Framework;

    // Livery masks (LiveryMasks\front|back|top|left|right|wing.tga + Masks.xml) computed from a car's own model, for a car
    // whose source has none: FH1 traffic cars, FH2 Presents Fast & Furious' Cuda / RoadRunner / Ghibli / Charger 15 (their
    // Masks.xml calls all six views invalid and the zip has no tga). Studied 2026-12-04 (E:\DEV\fm4dev\FaF\NOTES.md):
    // - the livery space is the UV set 0 of the paint materials (body, body_2, body_3): the masks are the car's own body
    //   atlas, one island per view (Supra, Cuda, Corolla checked by drawing);
    // - a mask is 1024 x 1024, 32 bit RLE (type 10, bottom-left origin, no footer): inside the view's rectangle RGB white with
    //   alpha 255 on the view's triangles and 0 elsewhere, outside the rectangle all 0;
    // - Masks.xml: the rectangle in pixels about the centre (left = x min - 512, right = x max - 512, top = 512 - y max,
    //   bottom = 512 - y min, rows top-down), the origin its centre (1662 / 1662 FM4 views), the model axes along the
    //   mask's x and y and a rotation (FM4: Front -x +y 0, Back +x +y 0, Top -z +x 0, Left -z +y 0, Right -z -y 180,
    //   Wing -z +x 90 on almost every car, the few others in RotationOf);
    // - views: Right +X, Left -X, Front -Z, Back +Z, Top +Y (model axes); no Wing view is made (189 / 316 FM4 cars have none).
    // Each UV island (triangles joined by shared vertices) goes to the view its area-weighted stored normal faces most, then
    // to the view whose area holds it. Checked against FM4's own masks on its 313 cars (E:\DEV\fm4dev\FaF\masktest):
    // pixel overlap (IoU) Top 0.88, Left / Right 0.86, Back 0.79, Front 0.72; axes as FM4's on 97-99 %.
    public class LiveryMaskGenerator
    {
        public static readonly string[] Views = { "Front", "Back", "Top", "Left", "Right", "Wing" };
        public static readonly string[] PaintMaterials = { "body", "body_2", "body_3" };
        public const int Size = 1024;

        public class Result
        {
            public bool[][] Masks = new bool[Views.Length][];
            public int[][] Rect = new int[Views.Length][];         // left, right, top, bottom (Masks.xml), null = invalid
            public string[] XAxis = new string[Views.Length];
            public string[] YAxis = new string[Views.Length];
            public int[] Rotation = new int[Views.Length];
            public int[] XScale = new int[Views.Length];
            public int[] YScale = new int[Views.Length];
            public int[] Triangles = new int[Views.Length];
            public List<string> Log = new List<string>();

            public bool Valid(int view)
            {
                return this.Rect[view] != null;
            }

            public bool AnyValid
            {
                get
                {
                    foreach (int[] rect in this.Rect)
                    {
                        if (rect != null)
                        {
                            return true;
                        }
                    }
                    return false;
                }
            }

            // The view's TGA as the game's own files are written.
            public byte[] Tga(int view)
            {
                byte[] bgra = new byte[Size * Size * 4];
                int[] rect = this.Rect[view];
                if (rect != null)
                {
                    bool[] mask = this.Masks[view];
                    int x0 = rect[0] + 512, x1 = rect[1] + 512, y0 = 512 - rect[3], y1 = 512 - rect[2];
                    for (int y = y0; y <= y1; y++)
                    {
                        for (int x = x0; x <= x1; x++)
                        {
                            int i = ((y * Size) + x) * 4;
                            bgra[i] = bgra[i + 1] = bgra[i + 2] = 0xFF;
                            bgra[i + 3] = mask[(y * Size) + x] ? (byte) 0xFF : (byte) 0;
                        }
                    }
                }
                TgaImage image = new TgaImage(EmptyTga());
                image.SetPixels(bgra);
                return image.ToBytes();
            }

            public byte[] Xml()
            {
                StringBuilder text = new StringBuilder();
                text.Append("<?xml version=\"1.0\" ?>\r\n<LiveryMasks >\r\n");
                for (int v = 0; v < Views.Length; v++)
                {
                    int[] r = this.Rect[v];
                    if (r == null)
                    {
                        text.AppendFormat("\t<{0} valid=\"false\" />\r\n", Views[v]);
                        continue;
                    }
                    text.AppendFormat(CultureInfo.InvariantCulture,
                        "\t<{0} valid=\"true\" xorigin=\"{1:0.000000}\" yorigin=\"{2:0.000000}\" top=\"{3:0.000000}\" bottom=\"{4:0.000000}\" left=\"{5:0.000000}\" right=\"{6:0.000000}\" xAxis=\"{7}\" yAxis=\"{8}\" xScale=\"{9}\" yScale=\"{10}\" rotation=\"{11}\" />\r\n",
                        Views[v], (r[0] + r[1]) / 2.0, (r[2] + r[3]) / 2.0, (double) r[2], (double) r[3], (double) r[0], (double) r[1], this.XAxis[v], this.YAxis[v], this.XScale[v], this.YScale[v], this.Rotation[v]);
                }
                text.Append("</LiveryMasks>\r\n");
                return Encoding.ASCII.GetBytes(text.ToString());
            }
        }

        // A mask's pixels (BGRA rows from the top, Size x Size) as the game's own tga files are written: FM2's masks are
        // A8R8G8B8 .xds of these same pixels (2026-12-10, the FM2 Lingenfelter's own masks ported to FM4).
        public static byte[] GameTga(byte[] bgra)
        {
            TgaImage image = new TgaImage(EmptyTga());
            image.SetPixels(bgra);
            return image.ToBytes();
        }

        // A 1024 x 1024 32 bit RLE TGA of zeros, bottom-left origin, no alpha bits declared: the header of the game's masks.
        private static byte[] EmptyTga()
        {
            int packets = (Size * Size) / 128;
            byte[] file = new byte[18 + (packets * 5)];
            file[2] = 10;
            file[12] = (byte) (Size & 0xFF);
            file[13] = (byte) (Size >> 8);
            file[14] = (byte) (Size & 0xFF);
            file[15] = (byte) (Size >> 8);
            file[16] = 32;
            for (int p = 0; p < packets; p++)
            {
                file[18 + (p * 5)] = 0xFF;
            }
            return file;
        }

        private static bool IsPaint(string material)
        {
            return Array.IndexOf(PaintMaterials, material.ToLowerInvariant()) >= 0;
        }

        // The stock body panels (no upgrade-kit or race variants): hood(a), trunk(a), door, fender, roof, the bumpers' and
        // skirts' a parts.
        private static readonly System.Text.RegularExpressions.Regex Panel = new System.Text.RegularExpressions.Regex(
            "^(hood|trunk|door[lr]?|fender[lr]?|roof|bumperf|bumperr|skirtl|skirtr)a?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        private static bool IsPanel(string section)
        {
            return Panel.IsMatch(section);
        }

        private static bool IsWing(string section)
        {
            return section.StartsWith("wing", StringComparison.OrdinalIgnoreCase);
        }

        private class Island
        {
            public List<Vector3[]> Positions = new List<Vector3[]>();
            public List<Vector2[]> Uvs = new List<Vector2[]>();
            public Vector3 Normal;
            public bool Wing;
            public string Section;
            public double Area;
            public double UvArea;
            public float U0 = 9, U1 = -9, V0 = 9, V1 = -9;
            public int View;
            public Vector3 Centroid;
            public bool[] Allowed;
            public bool Decisive;
            public bool Borrowed;      // a stock panel without paint, its biggest material
        }

        // Pixel box (x0, x1, y0, y1, rows top-down) of the views' islands so far.
        private static int[] Grow(int[] box, Island island)
        {
            int[] r = { (int) (island.U0 * Size), (int) (island.U1 * Size), (int) (island.V0 * Size), (int) (island.V1 * Size) };
            if (box == null)
            {
                return r;
            }
            return new int[] { Math.Min(box[0], r[0]), Math.Max(box[1], r[1]), Math.Min(box[2], r[2]), Math.Max(box[3], r[3]) };
        }

        public static bool Verbose;
        // Pixels added around the paint: the game's masks have a margin; 3 matched FM4's own best (0 / 3 / 6 / 9 tried).
        public static int Bleed = 3;

        // The main model (LOD 1..5 file): the first LOD of each part is used.
        public static Result Generate(CarbinModel model)
        {
            return Generate(model, 1f);
        }

        // uScale: the U scale the car's LOD 0 / cockpit parts were given when its nodamage_LOD0 was widened (CarPort.BrakeAtlas,
        // 0.8): the masks follow the widened atlas (user 2026-12-04, Corolla), 1 = as the model's own UVs.
        public static Result Generate(CarbinModel model, float uScale)
        {
            Result result = new Result();
            List<Island> islands = new List<Island>();
            foreach (CarbinModel.Section section in model.Sections)
            {
                CarbinModel.VertexBuffer buffer = section.Lod0.Count > 0 ? section.Lod0 : section.Lod;
                if (buffer.Count == 0)
                {
                    continue;
                }
                uint lod = uint.MaxValue;
                foreach (CarbinModel.SubSection sub in section.SubSections)
                {
                    if (IsPaint(sub.Name))
                    {
                        lod = Math.Min(lod, sub.Lod);
                    }
                }
                // A stock body panel with no paint at all (PLY_CudaFast7_70's hooda is plastic2, in LOD 1 and in the
                // cockpit's LOD 0 alike) still has its place in the atlas (the Cuda's hood fills the top view's gap):
                // its biggest material stands for its surface.
                string panelMaterial = null;
                if (lod == uint.MaxValue && IsPanel(section.Name))
                {
                    Dictionary<string, int> count = new Dictionary<string, int>();
                    uint first = uint.MaxValue;
                    foreach (CarbinModel.SubSection sub in section.SubSections)
                    {
                        first = Math.Min(first, sub.Lod);
                    }
                    foreach (CarbinModel.SubSection sub in section.SubSections)
                    {
                        if (sub.Lod == first)
                        {
                            int c;
                            count.TryGetValue(sub.Name, out c);
                            count[sub.Name] = c + sub.Indices.Count;
                        }
                    }
                    foreach (KeyValuePair<string, int> pair in count)
                    {
                        if (panelMaterial == null || pair.Value > count[panelMaterial])
                        {
                            panelMaterial = pair.Key;
                        }
                    }
                    lod = first;
                }
                if (lod == uint.MaxValue)
                {
                    continue;
                }
                double[] positions = CarbinModel.Positions(section, buffer);
                int[] parent = new int[buffer.Count];
                for (int i = 0; i < parent.Length; i++)
                {
                    parent[i] = i;
                }
                List<int[]> faces = new List<int[]>();
                List<CarbinModel.SubSection> owners = new List<CarbinModel.SubSection>();
                foreach (CarbinModel.SubSection sub in section.SubSections)
                {
                    if (sub.Lod != lod || !(panelMaterial == null ? IsPaint(sub.Name) : sub.Name == panelMaterial))
                    {
                        continue;
                    }
                    foreach (int[] f in CarbinModel.StripTriangles(sub))
                    {
                        if (f[0] >= buffer.Count || f[1] >= buffer.Count || f[2] >= buffer.Count)
                        {
                            continue;
                        }
                        faces.Add(f);
                        owners.Add(sub);
                        Union(parent, f[0], f[1]);
                        Union(parent, f[1], f[2]);
                    }
                }
                Dictionary<int, Island> byRoot = new Dictionary<int, Island>();
                for (int n = 0; n < faces.Count; n++)
                {
                    int[] f = faces[n];
                    int root = Find(parent, f[0]);
                    Island island;
                    if (!byRoot.TryGetValue(root, out island))
                    {
                        island = new Island();
                        island.Wing = IsWing(section.Name);
                        island.Section = section.Name;
                        island.Borrowed = panelMaterial != null;
                        byRoot[root] = island;
                        islands.Add(island);
                    }
                    Vector3[] p = new Vector3[3];
                    Vector2[] uv = new Vector2[3];
                    Vector3 stored = Vector3.Zero;
                    for (int k = 0; k < 3; k++)
                    {
                        p[k] = new Vector3((float) positions[f[k] * 3], (float) positions[(f[k] * 3) + 1], (float) positions[(f[k] * 3) + 2]);
                        uv[k] = CarbinModel.VertexUv(buffer, f[k], owners[n], 0);
                        uv[k].X *= uScale;
                        stored += CarbinModel.VertexNormal(buffer, f[k]);
                    }
                    island.Positions.Add(p);
                    island.Uvs.Add(uv);
                    // The stored vertex normals, weighted by the face's area: the winding of some parts is mirrored
                    // (DOD_ChallengerFast7_15: by the face winding its front bumper looked backwards).
                    if (stored.LengthSquared() > 0)
                    {
                        stored.Normalize();
                    }
                    island.Normal += stored * (Vector3.Cross(p[1] - p[0], p[2] - p[0]).Length() / 2);
                }
            }

            List<Vector3>[] viewPositions = new List<Vector3>[Views.Length];
            List<Vector2>[] viewUvs = new List<Vector2>[Views.Length];
            for (int v = 0; v < Views.Length; v++)
            {
                result.Masks[v] = new bool[Size * Size];
                viewPositions[v] = new List<Vector3>();
                viewUvs[v] = new List<Vector2>();
            }
            // Texel density (atlas pixels per square metre) of each island: parts that take their colour from one spot of the
            // atlas (mirror caps, small trim: a few pixels for a whole part) are no livery surface and would stretch the
            // rectangles across the atlas. Kept: islands with at least a tenth of the paint's median density.
            List<double> densities = new List<double>();
            Vector3 low = new Vector3(float.MaxValue), high = new Vector3(float.MinValue);
            foreach (Island island in islands)
            {
                for (int t = 0; t < island.Uvs.Count; t++)
                {
                    Vector3[] p = island.Positions[t];
                    Vector2[] uv = island.Uvs[t];
                    float face = Vector3.Cross(p[1] - p[0], p[2] - p[0]).Length() / 2;
                    island.Area += face;
                    island.Centroid += (p[0] + p[1] + p[2]) * (face / 3);
                    for (int k = 0; k < 3; k++)
                    {
                        low = Vector3.Min(low, p[k]);
                        high = Vector3.Max(high, p[k]);
                    }
                    island.UvArea += Math.Abs(((uv[1].X - uv[0].X) * (uv[2].Y - uv[0].Y)) - ((uv[2].X - uv[0].X) * (uv[1].Y - uv[0].Y))) * Size * Size / 2.0;
                    for (int k = 0; k < 3; k++)
                    {
                        island.U0 = Math.Min(island.U0, uv[k].X);
                        island.U1 = Math.Max(island.U1, uv[k].X);
                        island.V0 = Math.Min(island.V0, uv[k].Y);
                        island.V1 = Math.Max(island.V1, uv[k].Y);
                    }
                }
                if (island.Area > 0 && !island.Borrowed)
                {
                    densities.Add(island.UvArea / island.Area);
                }
            }
            // Where an island may go by its place on the car: Front only in the front half, Back in the rear half, Left and
            // Right on their own side (the inner faces of PLY_CudaFast7_70's front bumper look backwards).
            Vector3 middle = (low + high) / 2;
            foreach (Island island in islands)
            {
                Vector3 c = island.Area > 0 ? island.Centroid / (float) island.Area : middle;
                island.Allowed = new bool[] { c.Z <= middle.Z, c.Z >= middle.Z, true, c.X <= middle.X, c.X >= middle.X, true };
            }
            densities.Sort();
            double median = densities.Count > 0 ? densities[densities.Count / 2] : 0;
            List<Island> kept = new List<Island>();
            int dropped = 0;
            foreach (Island island in islands)
            {
                if (island.Area <= 0 || island.UvArea / island.Area < median / 10)
                {
                    dropped++;
                    continue;
                }
                // A panel without paint counts only when it lies in the atlas (UVs inside 0..1) at about the paint's scale
                // (a quarter to four times: the Cuda's plastic hood is 2.7 times): carbon panels have a tiled texture of
                // their own, UVs up to +-400 (KOE_CCGT_08, PAG_ZondaCinque_09, LAM_SestoElemento_11).
                bool inAtlas = island.U0 >= 0 && island.U1 <= 1 && island.V0 >= 0 && island.V1 <= 1;
                if (island.Borrowed && (!inAtlas || island.UvArea / island.Area < median / 4 || island.UvArea / island.Area > median * 4))
                {
                    if (Verbose)
                    {
                        result.Log.Add(string.Format(CultureInfo.InvariantCulture, "panel island {0} ({1} tris, {2:0.000}..{3:0.000} / {4:0.000}..{5:0.000}) left out: density {6:0}", island.Section, island.Uvs.Count, island.U0, island.U1, island.V0, island.V1, island.UvArea / island.Area));
                    }
                    dropped++;
                    continue;
                }
                kept.Add(island);
            }
            result.Log.Add(string.Format(CultureInfo.InvariantCulture, "paint islands {0}, {1} left out (one spot of the atlas for a whole part; median {2:0} px/m2)", islands.Count, dropped, median));

            // No Wing view is made (valid="false", as on 189 / 316 FM4 cars): measured against FM4's own masks, which cars
            // have one and where could not be told from the model (IoU 0.42, 60 cars with a wing mask where the wing's
            // paint did not stand apart, 19 the other way). A wing's paint inside another view's area goes by its normal
            // like the rest; one apart from every view is left out.
            // An island whose normals do not agree (|area-weighted normal| under half its area: tubes, curled lips, slivers
            // with no area) is placed only by where it lies, in the second pass (PLY_CudaFast7_70: such bits had made the
            // thin front bumper's view reach across the atlas).
            int[][] others = new int[Views.Length][];
            foreach (Island island in kept)
            {
                island.Decisive = island.Area > 0 && island.Normal.Length() >= island.Area / 2;
                if (!island.Wing)
                {
                    island.View = island.Decisive ? ViewOf(island) : -1;
                    if (island.View >= 0)
                    {
                        others[island.View] = Grow(others[island.View], island);
                    }
                }
            }
            foreach (Island island in kept)
            {
                if (!island.Wing)
                {
                    continue;
                }
                float cu = (island.U0 + island.U1) * Size / 2, cv = (island.V0 + island.V1) * Size / 2;
                island.View = -1;
                for (int v = 0; v < 5; v++)
                {
                    int[] r = others[v];
                    if (r != null && cu >= r[0] && cu <= r[1] && cv >= r[2] && cv <= r[3])
                    {
                        island.View = ViewOf(island);
                        break;
                    }
                }
            }
            // Second pass, by place: each view's core is the box of its big islands (at least a fifth of its biggest one:
            // hood, roof and trunk lid on top; not the arch lips and frame strips that face forward from inside the side
            // and top islands, CHE_CamaroSS_69); an island goes to the view whose core holds its centre (a fuel cap sits
            // inside the side), by its normal among several, and stays out when no core holds it.
            int[][] core = new int[Views.Length][];
            for (int v = 0; v < Views.Length; v++)
            {
                double biggest = 0;
                foreach (Island i in kept)
                {
                    if (i.View == v && i.Decisive)
                    {
                        biggest = Math.Max(biggest, i.UvArea);
                    }
                }
                // Front and Back (thin bumper strips) grow from the biggest island outwards: a big island joins only when it
                // lies within 48 pixels of the core so far (PLY_CudaFast7_70: a forward-facing strip at the foot of the left
                // side had pulled the front's core there; Front IoU 0.761 -> 0.779, Back 0.794 -> 0.825 on FM4's cars). Top
                // and the sides take all their big islands: hood, roof and trunk lie apart, across the glass.
                List<Island> big = kept.FindAll(delegate(Island i) { return i.View == v && i.Decisive && i.UvArea >= biggest / 5; });
                big.Sort(delegate(Island a, Island b) { return b.UvArea.CompareTo(a.UvArea); });
                int reach = v <= 1 ? 48 : Size;
                bool grown = big.Count > 0;
                if (grown)
                {
                    core[v] = Grow(null, big[0]);
                    big.RemoveAt(0);
                }
                while (grown)
                {
                    grown = false;
                    for (int k = 0; k < big.Count; k++)
                    {
                        int[] r = Grow(null, big[k]);
                        int[] c = core[v];
                        if (r[0] <= c[1] + reach && r[1] >= c[0] - reach && r[2] <= c[3] + reach && r[3] >= c[2] - reach)
                        {
                            core[v] = Grow(c, big[k]);
                            big.RemoveAt(k);
                            grown = true;
                            break;
                        }
                    }
                }
            }
            int outside = 0;
            List<Island> strips = new List<Island>();
            foreach (Island island in kept)
            {
                float cu = (island.U0 + island.U1) * Size / 2, cv = (island.V0 + island.V1) * Size / 2;
                List<int> holders = new List<int>();
                for (int v = 0; v < Views.Length; v++)
                {
                    int[] r = core[v];
                    if (r != null && cu >= r[0] && cu <= r[1] && cv >= r[2] && cv <= r[3])
                    {
                        holders.Add(v);
                    }
                }
                if (holders.Count == 0)
                {
                    // A thin strip (box 4:1 or longer) outside every core waits for the views' final boxes, below.
                    island.View = -1;
                    int[] b = Grow(null, island);
                    int w = b[1] - b[0] + 1, h = b[3] - b[2] + 1;
                    if (Math.Max(w, h) >= 4 * Math.Min(w, h))
                    {
                        strips.Add(island);
                        continue;
                    }
                    // Outside every core: the nearest core within 64 pixels (the upper rear of TOY_CorollaDX_95 sits just
                    // above its thin back core), else left out.
                    int nearest = 64;
                    for (int v = 0; v < Views.Length; v++)
                    {
                        int[] r = core[v];
                        if (r == null)
                        {
                            continue;
                        }
                        int dx = Math.Max(0, Math.Max(r[0] - b[1], b[0] - r[1]));
                        int dy = Math.Max(0, Math.Max(r[2] - b[3], b[2] - r[3]));
                        int d = Math.Max(dx, dy);
                        if (d <= nearest)
                        {
                            nearest = d;
                            island.View = v;
                        }
                    }
                    if (island.View < 0)
                    {
                        outside++;
                    }
                }
                else if (!holders.Contains(island.View))
                {
                    island.View = holders.Count == 1 ? holders[0] : BestOf(island, holders);
                }
            }
            // Thin strips outside every core: the nearest core within 64 pixels as above, but left out when they would
            // overhang that view's final box (core and the islands placed above) by more than 64 pixels along their length
            // (across it is a strip lying along the box, BMW_M6_10's sills on the sides): a long strip touching a core at
            // one end (TOY_CorollaDX_95's hood front strip, VOL_XC70_12's u 0.96 strip) had stretched the Right rectangle
            // to twice the Left's height. Strips along a big island placed above still join it (DEL_DMC12_82's louvre
            // frame on Top).
            int[][] box = new int[Views.Length][];
            foreach (Island island in kept)
            {
                if (island.View >= 0 && !strips.Contains(island))
                {
                    box[island.View] = Grow(box[island.View], island);
                }
            }
            int vetoed = 0;
            foreach (Island island in strips)
            {
                int[] b = Grow(null, island);
                int nearest = 64;
                for (int v = 0; v < Views.Length; v++)
                {
                    int[] r = core[v];
                    if (r == null)
                    {
                        continue;
                    }
                    int dx = Math.Max(0, Math.Max(r[0] - b[1], b[0] - r[1]));
                    int dy = Math.Max(0, Math.Max(r[2] - b[3], b[2] - r[3]));
                    int d = Math.Max(dx, dy);
                    if (d <= nearest)
                    {
                        nearest = d;
                        island.View = v;
                    }
                }
                // Not moved to another view when its nearest one is refused (AUD_Q7_09's wing ends would land on Top).
                int[] f = island.View >= 0 ? box[island.View] : null;
                if (f != null && (b[1] - b[0] >= b[3] - b[2] ? Math.Max(f[0] - b[0], b[1] - f[1]) : Math.Max(f[2] - b[2], b[3] - f[3])) > 64)
                {
                    if (Verbose)
                    {
                        result.Log.Add(string.Format(CultureInfo.InvariantCulture, "strip {0} ({1} tris, u {2:0.000}..{3:0.000} v {4:0.000}..{5:0.000}) would stretch {6}, left out", island.Section, island.Uvs.Count, island.U0, island.U1, island.V0, island.V1, Views[island.View]));
                    }
                    island.View = -1;
                    vetoed++;
                }
                else if (island.View < 0)
                {
                    outside++;
                }
            }
            if (vetoed > 0)
            {
                result.Log.Add(vetoed + " long strips that would stretch a view, left out");
            }
            if (outside > 0)
            {
                result.Log.Add(outside + " islands outside every view, left out");
            }
            foreach (Island island in kept)
            {
                int view = island.View;
                if (view < 0)
                {
                    continue;
                }
                if (Verbose)
                {
                    result.Log.Add(string.Format(CultureInfo.InvariantCulture, "island {0,-6} {1,-14} tris {2,5} u {3:0.000}..{4:0.000} v {5:0.000}..{6:0.000} n {7:0.00} {8:0.00} {9:0.00} density {10:0}", Views[view], island.Section, island.Uvs.Count, island.U0, island.U1, island.V0, island.V1, island.Normal.X, island.Normal.Y, island.Normal.Z, island.UvArea / island.Area));
                }
                for (int t = 0; t < island.Uvs.Count; t++)
                {
                    Fill(result.Masks[view], island.Uvs[t]);
                    result.Triangles[view]++;
                    for (int k = 0; k < 3; k++)
                    {
                        viewPositions[view].Add(island.Positions[t][k]);
                        viewUvs[view].Add(island.Uvs[t][k]);
                    }
                }
            }
            for (int v = 0; v < Views.Length; v++)
            {
                result.Masks[v] = Dilate(result.Masks[v], Bleed);
                result.Rect[v] = Bounds(result.Masks[v]);
                if (result.Rect[v] == null)
                {
                    result.Log.Add(Views[v] + ": no paint faces, invalid");
                    continue;
                }
                // Axes and rotation: FM4's own for the view (Top 308, Left 309, Right 305, Front 294, Back 295 of the 316
                // cars). The axes read from the model agree on 97-99 % of the cars for Top / Left / Right but not on the
                // bumpers (their UVs are often mirrored left on right), so they are only reported when they differ.
                string x, y;
                Axes(v, viewPositions[v], viewUvs[v], out x, out y);
                result.XAxis[v] = StandardX[v];
                result.YAxis[v] = StandardY[v];
                result.Rotation[v] = StandardRotation[v];
                result.XScale[v] = 1;
                result.YScale[v] = 1;
                int[] r = result.Rect[v];
                result.Log.Add(string.Format(CultureInfo.InvariantCulture, "{0}: {1} triangles, rectangle x {2}..{3} y {4}..{5}, axes {6} {7}, rotation {8}{9}", Views[v], result.Triangles[v], r[0], r[1], r[2], r[3], StandardX[v], StandardY[v], StandardRotation[v],
                    (x == StandardX[v] && y == StandardY[v]) ? "" : " (the model reads " + x + " " + y + ")"));
            }
            return result;
        }

        private static int Find(int[] parent, int i)
        {
            while (parent[i] != i)
            {
                parent[i] = parent[parent[i]];
                i = parent[i];
            }
            return i;
        }

        private static void Union(int[] parent, int a, int b)
        {
            a = Find(parent, a);
            b = Find(parent, b);
            if (a != b)
            {
                parent[b] = a;
            }
        }

        // Front -Z, Back +Z, Top +Y, Left -X, Right +X, among the views the island's place allows; a face looking down
        // counts for the side it leans to.
        private static int ViewOf(Island island)
        {
            return BestOf(island, new List<int>(new int[] { 0, 1, 2, 3, 4 }));
        }

        private static int BestOf(Island island, List<int> views)
        {
            Vector3 n = island.Normal;
            float[] score = { -n.Z, n.Z, n.Y, -n.X, n.X, n.Y };
            int best = -1;
            foreach (int v in views)
            {
                if (island.Allowed[v] && (best < 0 || score[v] > score[best]))
                {
                    best = v;
                }
            }
            if (best < 0)
            {
                best = views[0];
                foreach (int v in views)
                {
                    if (score[v] > score[best])
                    {
                        best = v;
                    }
                }
            }
            return best;
        }

        // Grows a mask by 'radius' pixels (square), the bleed the game's masks have around the paint.
        private static bool[] Dilate(bool[] mask, int radius)
        {
            if (radius <= 0)
            {
                return mask;
            }
            bool[] rows = new bool[mask.Length];
            for (int y = 0; y < Size; y++)
            {
                int last = -100000;
                for (int x = 0; x < Size; x++)
                {
                    if (mask[(y * Size) + x])
                    {
                        last = x;
                    }
                    if (x - last <= radius)
                    {
                        rows[(y * Size) + x] = true;
                    }
                }
                last = 100000;
                for (int x = Size - 1; x >= 0; x--)
                {
                    if (mask[(y * Size) + x])
                    {
                        last = x;
                    }
                    if (last - x <= radius)
                    {
                        rows[(y * Size) + x] = true;
                    }
                }
            }
            bool[] grown = new bool[mask.Length];
            for (int x = 0; x < Size; x++)
            {
                int last = -100000;
                for (int y = 0; y < Size; y++)
                {
                    if (rows[(y * Size) + x])
                    {
                        last = y;
                    }
                    if (y - last <= radius)
                    {
                        grown[(y * Size) + x] = true;
                    }
                }
                last = 100000;
                for (int y = Size - 1; y >= 0; y--)
                {
                    if (rows[(y * Size) + x])
                    {
                        last = y;
                    }
                    if (last - y <= radius)
                    {
                        grown[(y * Size) + x] = true;
                    }
                }
            }
            return grown;
        }

        // Pixels whose centre is inside the triangle (u, v in 0..1, rows top-down), plus the corners so slivers leave a mark.
        private static void Fill(bool[] mask, Vector2[] uv)
        {
            float[] x = new float[3], y = new float[3];
            for (int k = 0; k < 3; k++)
            {
                x[k] = uv[k].X * Size;
                y[k] = uv[k].Y * Size;
                int px = (int) Math.Floor(x[k]), py = (int) Math.Floor(y[k]);
                if (px >= 0 && px < Size && py >= 0 && py < Size)
                {
                    mask[(py * Size) + px] = true;
                }
            }
            int minY = Math.Max(0, (int) Math.Floor(Math.Min(y[0], Math.Min(y[1], y[2]))));
            int maxY = Math.Min(Size - 1, (int) Math.Ceiling(Math.Max(y[0], Math.Max(y[1], y[2]))));
            int minX = Math.Max(0, (int) Math.Floor(Math.Min(x[0], Math.Min(x[1], x[2]))));
            int maxX = Math.Min(Size - 1, (int) Math.Ceiling(Math.Max(x[0], Math.Max(x[1], x[2]))));
            float area = ((x[1] - x[0]) * (y[2] - y[0])) - ((x[2] - x[0]) * (y[1] - y[0]));
            if (Math.Abs(area) < 1e-9f)
            {
                return;
            }
            for (int py = minY; py <= maxY; py++)
            {
                float cy = py + 0.5f;
                for (int px = minX; px <= maxX; px++)
                {
                    float cx = px + 0.5f;
                    float w0 = ((x[1] - cx) * (y[2] - cy)) - ((x[2] - cx) * (y[1] - cy));
                    float w1 = ((x[2] - cx) * (y[0] - cy)) - ((x[0] - cx) * (y[2] - cy));
                    float w2 = ((x[0] - cx) * (y[1] - cy)) - ((x[1] - cx) * (y[0] - cy));
                    if ((w0 >= 0 && w1 >= 0 && w2 >= 0) || (w0 <= 0 && w1 <= 0 && w2 <= 0))
                    {
                        mask[(py * Size) + px] = true;
                    }
                }
            }
        }

        // left, right, top, bottom in Masks.xml's coordinates, or null for an empty mask.
        private static int[] Bounds(bool[] mask)
        {
            int x0 = Size, x1 = -1, y0 = Size, y1 = -1;
            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    if (mask[(y * Size) + x])
                    {
                        x0 = Math.Min(x0, x);
                        x1 = Math.Max(x1, x);
                        y0 = Math.Min(y0, y);
                        y1 = Math.Max(y1, y);
                    }
                }
            }
            return x1 < 0 ? null : new int[] { x0 - 512, x1 - 512, 512 - y1, 512 - y0 };
        }

        // The model axis (with its sign) the mask's x follows best, then the one its y follows best (Masks.xml y grows up).
        // The view's own axis (the one it looks along) is never one of them: Front / Back z, Left / Right x, Top / Wing y.
        private static void Axes(int view, List<Vector3> positions, List<Vector2> uvs, out string x, out string y)
        {
            int along = view <= 1 ? 3 : (view == 3 || view == 4) ? 1 : 2;
            double[] mx = new double[uvs.Count], my = new double[uvs.Count];
            for (int i = 0; i < uvs.Count; i++)
            {
                mx[i] = uvs[i].X;
                my[i] = -uvs[i].Y;
            }
            // Masks.xml counts z the game's way, against the model's (the nose is at model -Z, the database's Z = - model Z):
            // on the sides and the top u grows from nose to tail and FM4 writes -z; x and y as they are (Front -x, Back +x).
            int xAxis = BestAxis(positions, mx, along, -1);
            x = AxisName(xAxis);
            int yAxis = BestAxis(positions, my, along, Math.Abs(xAxis));
            y = AxisName(yAxis);
        }

        private static string AxisName(int axis)
        {
            int a = Math.Abs(axis);
            bool positive = (axis > 0) != (a == 3);
            return (positive ? "+" : "-") + "xyz"[a - 1];
        }

        // 1..3 for +x..+z, -1..-3 for -x..-z: the strongest correlation, skipping the axis already taken.
        private static int BestAxis(List<Vector3> positions, double[] value, int skip, int skip2)
        {
            int best = 0;
            double bestCorrelation = 0;
            for (int axis = 1; axis <= 3; axis++)
            {
                if (axis == skip || axis == skip2)
                {
                    continue;
                }
                double[] p = new double[positions.Count];
                for (int i = 0; i < p.Length; i++)
                {
                    p[i] = axis == 1 ? positions[i].X : axis == 2 ? positions[i].Y : positions[i].Z;
                }
                double c = Correlation(p, value);
                if (best == 0 || Math.Abs(c) > Math.Abs(bestCorrelation))
                {
                    best = axis;
                    bestCorrelation = c;
                }
            }
            return bestCorrelation < 0 ? -best : best;
        }

        private static double Correlation(double[] a, double[] b)
        {
            int n = a.Length;
            if (n < 2)
            {
                return 0;
            }
            double ma = 0, mb = 0;
            for (int i = 0; i < n; i++)
            {
                ma += a[i];
                mb += b[i];
            }
            ma /= n;
            mb /= n;
            double sab = 0, saa = 0, sbb = 0;
            for (int i = 0; i < n; i++)
            {
                sab += (a[i] - ma) * (b[i] - mb);
                saa += (a[i] - ma) * (a[i] - ma);
                sbb += (b[i] - mb) * (b[i] - mb);
            }
            return (saa <= 0 || sbb <= 0) ? 0 : sab / Math.Sqrt(saa * sbb);
        }

        // FM4's own axes and rotation per view (Front, Back, Top, Left, Right, Wing), the most common on its 316 cars.
        private static readonly string[] StandardX = { "-x", "+x", "-z", "-z", "-z", "-z" };
        private static readonly string[] StandardY = { "+y", "+y", "+x", "+y", "-y", "+x" };
        private static readonly int[] StandardRotation = { 0, 0, 0, 0, 180, 90 };
    }
}
