namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Drawing.Drawing2D;
    using System.Drawing.Imaging;
    using System.Globalization;
    using System.IO;
    using System.Linq;

    // Generic brakes on the car's own LOD 0 atlas (user idea 2026-11-30, checked in game on the FM2 Cupra GT the same day;
    // test harness E:\DEV\fm4dev\AtlasExtend). The game's generic brake models (Media\brakes) are UV-mapped on the
    // 512x512 page of Shared.zip rotor0.xds (four 256 discs: top left drilled, top right slotted, bottom left standard,
    // bottom right carbon; the disc edge across the centre; small caliper swatches), but in a car zip they read the
    // car's nodamage_LOD0 / damage_LOD0, so they showed a stretched piece of the body. Here:
    //  - every nodamage*_lod0.xds / damage*_lod0.xds of the car (paint variants too) gets a strip on the right a quarter
    //    of its width wide (1024x1024 -> 1280x1024) holding the pieces of rotor0 the car's generic brakes use, with the
    //    chosen disc (BrakeChoice.Rotor) in the place of the slotted one the LOD 0 rotor model is mapped on;
    //  - every part of the _lod0 / _cockpit models that reads nodamage_LOD0 keeps its place: U x 0.8 (offset and scale
    //    of the subsection, no vertex changes); the car's wheel section never reads it in game (user) and is left;
    //  - every UV island of a generic brake is moved onto its piece (vertex UVs rewritten, one parameter set per buffer).
    // FM4 draws non power of 2 textures with mips on car models (F430 digital_gauge 1280x720, Shared dirt_mask 400x100);
    // FM3 too (F430 Scuderia, R10 digital_gauge 1280x720): the FM3 route keeps the atlas (AtlasExtend README step 4).
    // The calipers' pieces are kept apart from the rotors' and hubs' and take the caliper colour (user 2026-11-30): the
    // window's (BrakeChoice.Caliper) or the source car's CaliperRGBFront, shading kept; the colour used is written to
    // Data_Car.CaliperRGBFront / CaliperRGBRear so the database says what the texture shows.
    public partial class CarPort
    {
        private readonly HashSet<string> genericBrakeFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Direct FH -> FM3 (HorizonTrafficBrakes): the rotor page in the stage's texture form (FM3's own rotor0.xds, colour-encoded as
        // the FH textures it is pasted into are; the car's textures then go to FM3's form with it) and the game whose material ->
        // texture table describes the stage's models (FH's: they are still FH models). Null: Shared.zip of TargetRoot and TargetRoot's table.
        private byte[] rotorPageOverride;
        private string atlasTableRoot;

        public bool BrakeAtlasOn = true;   // off for an FM4-form step towards another game (CarPortViaFm4): checked in FM4 only

        // Direct FM2 -> FM3 (Motorsport3Brakes): the car zip already holds FM3 models (FM3 vertex layout, UVs as halves without a
        // range per mesh) and FM3-form textures (FM2's own, FM3's header and curve): the generic brakes stay FM3's files as they are,
        // the atlas is painted in FM3's form (FM3 rotor0.xds as it is, the caliper colour through FM3's curve) and keeps FM3's header.
        private bool motorsport3Form;

        // A texture the atlas made, in the car's form (FM3: FM3's header, Fm3Textures.PlainHeader).
        private byte[] AtlasBytes(XdsTexture made)
        {
            return this.motorsport3Form ? Fm3Textures.PlainHeader(made.ToBytes()) : made.ToBytes();
        }

        // U x factor on a mesh: FM4 / FH meshes through their UV range (sub.Uv: no vertex change); FM3 meshes have no range (the UV
        // itself is in the vertex), so every vertex the mesh draws gets U x factor, once per buffer ('done': a vertex two meshes share).
        private static void ScaleAtlasU(CarbinModel.Section section, CarbinModel.SubSection sub, float factor, Dictionary<CarbinModel.VertexBuffer, HashSet<int>> done)
        {
            CarbinModel.VertexBuffer buffer = (sub.Lod == 0) ? section.Lod0 : section.Lod;
            if (!CarbinModel.IsMotorsport3Buffer(section, buffer))
            {
                sub.Uv[0] *= factor;
                sub.Uv[1] *= factor;
                return;
            }
            HashSet<int> scaled;
            if (!done.TryGetValue(buffer, out scaled))
            {
                scaled = new HashSet<int>();
                done[buffer] = scaled;
            }
            foreach (int index in sub.Indices)
            {
                if (index < 0 || index >= buffer.Count || CarbinModel.IsRestart(sub, index) || !scaled.Add(index))
                {
                    continue;
                }
                Microsoft.Xna.Framework.Vector2 uv = CarbinModel.LayoutUv(section, buffer, index, sub, 0);
                CarbinModel.WriteLayoutUv(section, buffer, index, sub, 0, uv.X * factor, uv.Y);
            }
        }

        private sealed class AtlasIsland
        {
            public CarbinModel.Section Section;
            public CarbinModel.SubSection Sub;
            public bool Caliper;            // from a caliper file: its own pieces, coloured
            public List<int> Vertices = new List<int>();
            public float X0 = float.MaxValue, Y0 = float.MaxValue, X1 = float.MinValue, Y1 = float.MinValue;
        }

        private sealed class AtlasPiece
        {
            public int X0, Y0, X1, Y1;      // rotor0 pixels
            public int DX, DY;              // place in the strip, atlas pixels
            public float K;                 // rotor0 pixel -> atlas pixel
            public bool Caliper;            // used by calipers only (never shared with a rotor or hub piece)

            public int Width { get { return this.X1 - this.X0; } }
            public int Height { get { return this.Y1 - this.Y0; } }
            public int DestWidth { get { return (int) Math.Floor(this.Width * this.K); } }
            public int DestHeight { get { return (int) Math.Floor(this.Height * this.K); } }
        }

        private const int RotorPage = 512;
        private const int AtlasPad = 2;

        // Top left corner of the chosen disc in rotor0.xds.
        private static Point RotorQuadrant(string rotor)
        {
            switch ((rotor ?? "").ToLowerInvariant())
            {
                case "drilled": return new Point(0, 0);
                case "standard": return new Point(0, 256);
                case "carbon": return new Point(256, 256);
                default: return new Point(256, 0);   // slotted, the LOD 0 rotor model's own
            }
        }

        // The caliper pieces in the colour 0xRRGGBB with their shading: each pixel = colour x (its brightness / the pieces'
        // mean brightness), at most twice the colour, alpha kept. The pieces' mean comes out as the colour itself.
        private static void TintCalipers(Bitmap atlas, List<Rectangle> rects, int rgb)
        {
            if (rects.Count == 0)
            {
                return;
            }
            Rectangle all = new Rectangle(0, 0, atlas.Width, atlas.Height);
            BitmapData data = atlas.LockBits(all, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                byte[] px = new byte[data.Stride * atlas.Height];
                System.Runtime.InteropServices.Marshal.Copy(data.Scan0, px, 0, px.Length);
                double sum = 0;
                long count = 0;
                foreach (Rectangle r in rects)
                {
                    for (int y = r.Top; y < r.Bottom && y < atlas.Height; y++)
                    {
                        for (int x = r.Left; x < r.Right && x < atlas.Width; x++)
                        {
                            int o = (y * data.Stride) + (x * 4);
                            sum += (0.114 * px[o]) + (0.587 * px[o + 1]) + (0.299 * px[o + 2]);
                            count++;
                        }
                    }
                }
                double mean = Math.Max(1.0, sum / Math.Max(1, count));
                int[] colour = { rgb & 0xFF, (rgb >> 8) & 0xFF, (rgb >> 16) & 0xFF };   // B, G, R as the bitmap stores them
                foreach (Rectangle r in rects)
                {
                    for (int y = r.Top; y < r.Bottom && y < atlas.Height; y++)
                    {
                        for (int x = r.Left; x < r.Right && x < atlas.Width; x++)
                        {
                            int o = (y * data.Stride) + (x * 4);
                            double shade = Math.Min(2.0, ((0.114 * px[o]) + (0.587 * px[o + 1]) + (0.299 * px[o + 2])) / mean);
                            for (int c = 0; c < 3; c++)
                            {
                                px[o + c] = (byte) Math.Max(0, Math.Min(255, (int) Math.Round(colour[c] * shade)));
                            }
                        }
                    }
                }
                System.Runtime.InteropServices.Marshal.Copy(px, 0, data.Scan0, px.Length);
            }
            finally
            {
                atlas.UnlockBits(data);
            }
        }

        private static string RgbText(object value)
        {
            return (value == null || value is DBNull) ? "none" : Convert.ToInt64(value, CultureInfo.InvariantCulture).ToString("X6", CultureInfo.InvariantCulture);
        }

        private static float AtlasUv(CarbinModel.Section section, CarbinModel.VertexBuffer buffer, int v, CarbinModel.SubSection sub, int axis)
        {
            if (CarbinModel.IsMotorsport3Buffer(section, buffer))
            {
                Microsoft.Xna.Framework.Vector2 uv = CarbinModel.LayoutUv(section, buffer, v, sub, 0);   // FM3: the UV itself as halves
                return (axis == 0) ? uv.X : uv.Y;
            }
            int o = (v * buffer.Stride) + 8 + (axis * 2);
            return ((((buffer.Data[o] << 8) | buffer.Data[o + 1]) / 65535f) * sub.Uv[(axis * 2) + 1]) + sub.Uv[axis * 2];
        }

        // rotor0.xds at 512x512: FM3's and FM4's are; FH1's and FH2's is the same page at 256x256.
        private static Bitmap RotorPageBitmap(XdsTexture rotor)
        {
            Bitmap page = rotor.GetLevelBitmap(0);
            if (page.Width == RotorPage)
            {
                return page;
            }
            Bitmap full = new Bitmap(RotorPage, RotorPage, PixelFormat.Format32bppArgb);
            using (page)
            using (Graphics g = Graphics.FromImage(full))
            using (ImageAttributes edges = new ImageAttributes())
            {
                edges.SetWrapMode(WrapMode.TileFlipXY);
                g.CompositingMode = CompositingMode.SourceCopy;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(page, new Rectangle(0, 0, RotorPage, RotorPage), 0, 0, page.Width, page.Height, GraphicsUnit.Pixel, edges);
            }
            return full;
        }

        private void BrakeAtlas(ForzaZip car, string prefix)
        {
            List<ForzaZip.Entry> brakes = car.Entries.Where(e => this.genericBrakeFiles.Contains(e.Name)).ToList();
            if (brakes.Count == 0)
            {
                return;
            }
            if (!this.BrakeAtlasOn)
            {
                this.Line("  brake atlas: off for this step (another target game), the generic brakes read the car's LOD 0 atlas as they are");
                return;
            }
            List<ForzaZip.Entry> textures = car.Entries.Where(e =>
            {
                string n = e.Name.ToLowerInvariant();
                return n.IndexOf('/') < 0 && n.EndsWith("_lod0.xds") && (n.StartsWith("nodamage") || n.StartsWith("damage")) && !n.StartsWith("damagelights");
            }).ToList();
            string sharedPath = Path.Combine(Path.Combine(Path.Combine(this.TargetRoot, "Media"), "cars"), "Shared.zip");
            ForzaZip.Entry rotorEntry = null;
            ForzaZip shared = File.Exists(sharedPath) ? new ForzaZip(sharedPath) : null;
            if (shared != null)
            {
                rotorEntry = shared.Find("rotor0.xds");
            }
            byte[] rotorData = this.rotorPageOverride ?? ((rotorEntry != null) ? shared.Read(rotorEntry) : null);
            if (textures.Count == 0 || rotorData == null)
            {
                this.Line("  brake atlas: {0}; the generic brakes read the car's LOD 0 atlas as they are", (rotorData == null) ? "no rotor0.xds in Shared.zip" : "no nodamage_lod0.xds");
                return;
            }
            XdsTexture first = new XdsTexture(car.Read(textures.FirstOrDefault(e => e.Name.ToLowerInvariant().StartsWith("nodamage")) ?? textures[0]));
            int width = first.Width;
            int height = first.Height;
            if (textures.Any(e => { XdsTexture t = new XdsTexture(car.Read(e)); return t.Width != width || t.Height != height; }) || width % 16 != 0)
            {
                this.Line("  brake atlas: the _lod0 textures differ in size (or {0} is not a multiple of 16), left as they are", width);
                return;
            }
            int strip = width / 4;
            int newWidth = width + strip;
            float scale = strip / 256f;     // rotor0 pixel -> atlas pixel (1 on a 1024 atlas)

            // 1. the UV islands of the generic brakes, in rotor0 pixels
            Dictionary<string, CarbinModel> models = new Dictionary<string, CarbinModel>();
            List<AtlasIsland> islands = new List<AtlasIsland>();
            int? caliperRgb = this.Brakes.Caliper ?? this.sourceCaliperRgb;   // null: no colour known, the calipers keep rotor0's swatches
            foreach (ForzaZip.Entry entry in brakes)
            {
                bool caliperFile = caliperRgb.HasValue && entry.Name.ToLowerInvariant().Contains("_caliper");
                CarbinModel model = new CarbinModel(car.Read(entry), this.motorsport3Form);
                models[entry.Name] = model;
                foreach (CarbinModel.Section section in model.Sections)
                {
                    foreach (CarbinModel.SubSection sub in section.SubSections)
                    {
                        CarbinModel.VertexBuffer buffer = section.Lod0;
                        int[] parent = Enumerable.Range(0, buffer.Count).ToArray();
                        Func<int, int> find = null;
                        find = x => (parent[x] == x) ? x : (parent[x] = find(parent[x]));
                        List<int[]> faces = CarbinModel.StripTriangles(sub).Where(f => f.All(i => i < buffer.Count)).ToList();
                        foreach (int[] f in faces)
                        {
                            parent[find(f[1])] = find(f[0]);
                            parent[find(f[2])] = find(f[0]);
                        }
                        Dictionary<int, AtlasIsland> byRoot = new Dictionary<int, AtlasIsland>();
                        foreach (int v in faces.SelectMany(f => f).Distinct())
                        {
                            AtlasIsland island;
                            if (!byRoot.TryGetValue(find(v), out island))
                            {
                                island = new AtlasIsland { Section = section, Sub = sub, Caliper = caliperFile };
                                byRoot[find(v)] = island;
                            }
                            island.Vertices.Add(v);
                            float x = AtlasUv(section, buffer, v, sub, 0) * RotorPage;
                            float y = AtlasUv(section, buffer, v, sub, 1) * RotorPage;
                            island.X0 = Math.Min(island.X0, x);
                            island.X1 = Math.Max(island.X1, x);
                            island.Y0 = Math.Min(island.Y0, y);
                            island.Y1 = Math.Max(island.Y1, y);
                        }
                        islands.AddRange(byRoot.Values);
                    }
                }
            }

            // 2. pieces: padded island boxes, those inside another dropped, small overlapping ones merged (caliper pieces
            // only with caliper pieces, so their colour never reaches a rotor or hub)
            Func<int, int> clamp = v => Math.Max(0, Math.Min(RotorPage, v));
            List<AtlasPiece> pieces = islands.Select(i => new AtlasPiece
            {
                X0 = clamp((int) Math.Floor(i.X0) - AtlasPad), Y0 = clamp((int) Math.Floor(i.Y0) - AtlasPad),
                X1 = clamp((int) Math.Ceiling(i.X1) + AtlasPad), Y1 = clamp((int) Math.Ceiling(i.Y1) + AtlasPad),
                Caliper = i.Caliper,
            }).ToList();
            bool changed = true;
            while (changed)
            {
                changed = false;
                List<AtlasPiece> kept = new List<AtlasPiece>();
                for (int k = 0; k < pieces.Count; k++)
                {
                    AtlasPiece p = pieces[k];
                    bool inside = false;
                    for (int j = 0; j < pieces.Count && !inside; j++)
                    {
                        AtlasPiece q = pieces[j];
                        bool contains = q.Caliper == p.Caliper && q.X0 <= p.X0 && q.Y0 <= p.Y0 && q.X1 >= p.X1 && q.Y1 >= p.Y1;
                        bool same = q.X0 == p.X0 && q.Y0 == p.Y0 && q.X1 == p.X1 && q.Y1 == p.Y1;
                        inside = j != k && contains && !(same && j > k);
                    }
                    if (!inside)
                    {
                        kept.Add(p);
                    }
                }
                pieces = kept;
                for (int a = 0; a < pieces.Count && !changed; a++)
                {
                    for (int b = a + 1; b < pieces.Count && !changed; b++)
                    {
                        AtlasPiece p = pieces[a];
                        AtlasPiece q = pieces[b];
                        if (p.Caliper != q.Caliper || p.X0 > q.X1 || q.X0 > p.X1 || p.Y0 > q.Y1 || q.Y0 > p.Y1)
                        {
                            continue;
                        }
                        AtlasPiece m = new AtlasPiece { X0 = Math.Min(p.X0, q.X0), Y0 = Math.Min(p.Y0, q.Y0), X1 = Math.Max(p.X1, q.X1), Y1 = Math.Max(p.Y1, q.Y1), Caliper = p.Caliper };
                        if (m.Width <= 64 && m.Height <= 128)
                        {
                            pieces[a] = m;
                            pieces.RemoveAt(b);
                            changed = true;
                        }
                    }
                }
            }

            // 3. shelf packing into the strip (a piece wider than 256 rotor0 pixels, a padded disc, shrinks a little)
            int sx = 0, sy = 0, shelf = 0;
            int gap = Math.Max(1, (int) Math.Round(AtlasPad * scale));
            foreach (AtlasPiece p in pieces)
            {
                p.K = Math.Min(1f, 256f / Math.Max(p.Width, p.Height)) * scale;
            }
            foreach (AtlasPiece p in pieces.OrderByDescending(p => p.DestHeight).ThenByDescending(p => p.DestWidth))
            {
                if (sx + p.DestWidth > strip)
                {
                    sx = 0;
                    sy += shelf + gap;
                    shelf = 0;
                }
                p.DX = sx;
                p.DY = sy;
                sx += p.DestWidth + gap;
                shelf = Math.Max(shelf, p.DestHeight);
                if (p.DY + p.DestHeight > height)
                {
                    this.Line("  brake atlas: the brake pieces do not fit a {0}x{1} strip, the generic brakes read the car's LOD 0 atlas as they are", strip, height);
                    return;
                }
            }

            // 4. the rotor0 page with the chosen disc in the slotted one's place, then every _lod0 texture
            Point quadrant = RotorQuadrant(this.Brakes.Rotor);
            XdsTexture rotor = new XdsTexture(rotorData);
            string texconv = Path.Combine(Path.GetDirectoryName(typeof(CarPort).Assembly.Location), "texconv.exe");   // next to the program
            string temp = Path.Combine(Path.GetTempPath(), "ForzaStudio_atlas_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try
            {
                using (Bitmap page = RotorPageBitmap(rotor))
                {
                    if (quadrant.X != 256 || quadrant.Y != 0)
                    {
                        using (Bitmap disc = page.Clone(new Rectangle(quadrant.X, quadrant.Y, 256, 256), PixelFormat.Format32bppArgb))
                        using (Graphics g = Graphics.FromImage(page))
                        {
                            g.CompositingMode = CompositingMode.SourceCopy;
                            g.DrawImageUnscaled(disc, 256, 0);
                        }
                    }
                    foreach (ForzaZip.Entry entry in textures)
                    {
                        XdsTexture old = new XdsTexture(car.Read(entry));
                        string png = Path.Combine(temp, "atlas.png");
                        using (Bitmap source = old.GetLevelBitmap(0))
                        using (Bitmap atlas = new Bitmap(newWidth, height, PixelFormat.Format32bppArgb))
                        {
                            using (Graphics g = Graphics.FromImage(atlas))
                            using (ImageAttributes edges = new ImageAttributes())
                            {
                                edges.SetWrapMode(WrapMode.TileFlipXY);
                                g.CompositingMode = CompositingMode.SourceCopy;
                                g.PixelOffsetMode = PixelOffsetMode.Half;
                                g.Clear(Color.FromArgb(255, 128, 128, 128));
                                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                                g.DrawImage(source, new Rectangle(0, 0, width, height), 0, 0, width, height, GraphicsUnit.Pixel);
                                foreach (AtlasPiece p in pieces)
                                {
                                    g.InterpolationMode = (Math.Abs(p.K - 1f) > 1e-4f) ? InterpolationMode.HighQualityBicubic : InterpolationMode.NearestNeighbor;
                                    g.DrawImage(page, new Rectangle(width + p.DX, p.DY, p.DestWidth, p.DestHeight), p.X0, p.Y0, p.Width, p.Height, GraphicsUnit.Pixel, edges);
                                }
                            }
                            if (caliperRgb.HasValue)
                            {
                                TintCalipers(atlas, pieces.Where(p => p.Caliper).Select(p => new Rectangle(width + p.DX, p.DY, p.DestWidth, p.DestHeight)).ToList(),
                                    this.motorsport3Form ? Fm3Textures.ColourFromMotorsport4(caliperRgb.Value) : caliperRgb.Value);   // FM3 form: the colour in FM3's curve
                            }
                            atlas.Save(png, ImageFormat.Png);
                        }
                        XdsTexture made = XdsTexture.Create(newWidth, height, old.Codec, old.IsGamma, old.LevelCount);
                        made.ImportImage(png, texconv);
                        car.Replace(entry, this.AtlasBytes(made));
                    }
                }
            }
            finally
            {
                try
                {
                    Directory.Delete(temp, true);
                }
                catch (IOException)
                {
                }
            }

            // 5. the generic brakes: each island onto its piece
            foreach (IGrouping<CarbinModel.Section, AtlasIsland> group in islands.GroupBy(i => i.Section))
            {
                CarbinModel.VertexBuffer buffer = group.Key.Lod0;
                Dictionary<int, float[]> uv = new Dictionary<int, float[]>();
                foreach (AtlasIsland island in group)
                {
                    float ix0 = Math.Max(0, island.X0), ix1 = Math.Min(RotorPage, island.X1), iy0 = Math.Max(0, island.Y0), iy1 = Math.Min(RotorPage, island.Y1);
                    AtlasPiece p = pieces.Where(q => q.Caliper == island.Caliper && q.X0 <= ix0 + 0.5f && q.X1 >= ix1 - 0.5f && q.Y0 <= iy0 + 0.5f && q.Y1 >= iy1 - 0.5f)
                        .OrderBy(q => q.Width * q.Height).First();
                    foreach (int v in island.Vertices)
                    {
                        if (uv.ContainsKey(v))
                        {
                            continue;
                        }
                        float x = Math.Max(p.X0, Math.Min(p.X1, AtlasUv(group.Key, buffer, v, island.Sub, 0) * RotorPage));
                        float y = Math.Max(p.Y0, Math.Min(p.Y1, AtlasUv(group.Key, buffer, v, island.Sub, 1) * RotorPage));
                        uv[v] = new float[] { (width + p.DX + ((x - p.X0) * p.K)) / newWidth, (p.DY + ((y - p.Y0) * p.K)) / height };
                    }
                }
                if (CarbinModel.IsMotorsport3Buffer(group.Key, buffer))
                {
                    // FM3 vertices hold the UV itself (halves, no range per mesh): each vertex gets its place in the strip
                    foreach (KeyValuePair<int, float[]> kv in uv)
                    {
                        CarbinModel.WriteLayoutUv(group.Key, buffer, kv.Key, group.First().Sub, 0, kv.Value[0], kv.Value[1]);
                    }
                    continue;
                }
                float u0 = uv.Values.Min(q => q[0]), u1 = uv.Values.Max(q => q[0]);
                float v0 = uv.Values.Min(q => q[1]), v1 = uv.Values.Max(q => q[1]);
                float su = Math.Max(u1 - u0, 1e-6f), sv = Math.Max(v1 - v0, 1e-6f);
                foreach (KeyValuePair<int, float[]> kv in uv)
                {
                    int o = (kv.Key * buffer.Stride) + 8;
                    int ru = Math.Max(0, Math.Min(65535, (int) Math.Round((kv.Value[0] - u0) / su * 65535)));
                    int rv = Math.Max(0, Math.Min(65535, (int) Math.Round((kv.Value[1] - v0) / sv * 65535)));
                    buffer.Data[o] = (byte) (ru >> 8);
                    buffer.Data[o + 1] = (byte) ru;
                    buffer.Data[o + 2] = (byte) (rv >> 8);
                    buffer.Data[o + 3] = (byte) rv;
                }
                foreach (CarbinModel.SubSection sub in group.Key.SubSections)
                {
                    sub.Uv[0] = u0;
                    sub.Uv[1] = su;
                    sub.Uv[2] = v0;
                    sub.Uv[3] = sv;
                }
            }
            foreach (KeyValuePair<string, CarbinModel> model in models)
            {
                car.Replace(car.Find(model.Key), model.Value.ToBytes());
            }

            // 6. everything else on nodamage_LOD0 (body, cockpit, the car's own brakes): U x width / newWidth
            ShaderTextures table = ShaderTextures.For(this.atlasTableRoot ?? this.TargetRoot);
            int scaled = 0;
            float factor = (float) width / newWidth;
            foreach (ForzaZip.Entry entry in car.Entries.ToList())
            {
                string n = entry.Name.ToLowerInvariant();
                if (n.IndexOf('/') >= 0 || this.genericBrakeFiles.Contains(entry.Name) || !n.StartsWith(prefix))
                {
                    continue;
                }
                ShaderTextures.Kind kind;
                if (n.EndsWith("_lod0.carbin"))
                {
                    kind = ShaderTextures.Kind.Lod0;
                }
                else if (n.EndsWith("_cockpit.carbin"))
                {
                    kind = ShaderTextures.Kind.Cockpit;
                }
                else
                {
                    continue;
                }
                CarbinModel model = new CarbinModel(car.Read(entry), this.motorsport3Form);
                Dictionary<CarbinModel.VertexBuffer, HashSet<int>> done = new Dictionary<CarbinModel.VertexBuffer, HashSet<int>>();
                int here = 0;
                foreach (CarbinModel.Section section in model.Sections)
                {
                    if (section.Name.StartsWith("wheel", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;   // never reads nodamage in game (user 2026-11-30)
                    }
                    foreach (CarbinModel.SubSection sub in section.SubSections)
                    {
                        if (table == null || !table.AllTextures(sub.Name, kind).Any(t => t.File.Equals("nodamage_LOD0.xds", StringComparison.OrdinalIgnoreCase)))
                        {
                            continue;
                        }
                        ScaleAtlasU(section, sub, factor, done);
                        here++;
                    }
                }
                if (here > 0)
                {
                    car.Replace(entry, model.ToBytes());
                    scaled += here;
                }
            }
            this.Line("  brake atlas: {0} _lod0 textures {1}x{2} -> {3}x{2}, {4} pieces of Shared rotor0.xds ({5} disc) in the strip, {6} brake files remapped, {7} other LOD 0 / cockpit parts U x {8:0.###}",
                textures.Count, width, height, newWidth, pieces.Count, string.IsNullOrEmpty(this.Brakes.Rotor) ? "slotted" : this.Brakes.Rotor, models.Count, scaled, factor);

            // 7. and 8. the same widening on LODs 1-5 and on the livery masks (user 2026-12-05, urgent): the livery is one for
            // every LOD, so LOD 0 alone at U x 0.8 put it in two places between LOD 0 and LODs 1-5 (Corolla in game).
            this.WidenMainAtlas(car, prefix, factor, table);
            this.WidenLiveryMasks(car, factor);
            if (caliperRgb.HasValue)
            {
                object front = null, rear = null;
                try
                {
                    front = this.target.Scalar("SELECT CaliperRGBFront FROM Data_Car WHERE Id = ?", this.carId);
                    rear = this.target.Scalar("SELECT CaliperRGBRear FROM Data_Car WHERE Id = ?", this.carId);
                    this.target.Execute("UPDATE Data_Car SET CaliperRGBFront = ?, CaliperRGBRear = ? WHERE Id = ?", (long) caliperRgb.Value, (long) caliperRgb.Value, this.carId);
                }
                catch (Exception)
                {
                    // a database without the columns: the texture alone carries the colour
                }
                this.Line("  brake atlas: calipers coloured {0:X6} ({1}), {2} caliper pieces; Data_Car CaliperRGBFront / Rear {3} / {4} -> {0:X6}",
                    caliperRgb.Value, this.Brakes.Caliper.HasValue ? "port window" : "the source's CaliperRGBFront", pieces.Count(p => p.Caliper),
                    RgbText(front), RgbText(rear));
            }
            else
            {
                this.Line("  brake atlas: calipers keep rotor0's colours (the source car has no CaliperRGBFront and none was chosen)");
            }
            this.donorContent.Add("brake atlas: pieces of the game's Shared.zip rotor0.xds put next to the car's _lod0 textures for the generic brakes");
        }
    }
}
