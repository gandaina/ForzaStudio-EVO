using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace ForzaStudio
{
    // Copy Part From Another Car > "Bring the donor's interior texture" (user 2026-12-25: "un uv mapper per spostare uv tra
    // sedile/volante source sul target"). A seat or steering wheel copied from another FM4 car keeps the donor's UVs, but in
    // the cockpit its materials (cloth, leather, plastic, badge...) read the CAR'S OWN interior atlas, interior_lod0.xds
    // (sampler CockpitInteriorHiSampler): the copy showed this car's pictures at the donor's places. Here the donor's pictures
    // come along:
    //   1. the UVs of the copied part's faces whose material reads interior_lod0.xds, in the donor's atlas, are rasterised on a
    //      grid; touching cells make one island (a rectangle of the donor's atlas);
    //   2. the cells this car's own meshes use (every part of every model file given, the copied parts left out) are taken;
    //      each island goes into the first free rectangle (largest first); when they do not all fit, all are made smaller
    //      (x0.85 steps, down to half size);
    //   3. the donor's pixels of each island are drawn at its new place in this car's atlas, and the island's UVs move there
    //      (UvSession, the file's own encoding);
    //   4. the atlas is written in its own format; every block no island touches stays the game's own at every mip level
    //      (as KitAtlas does for the body atlas).
    // FM4 cars only (both). The user tunes the result in MESH > UV Mapper, the atlas behind the UVs.
    internal static class InteriorAtlas
    {
        public const string AtlasFile = "interior_lod0.xds";
        // Copy Part: the atlas grows (512, 1024, 2048) until the donor's pictures keep their pixels; at 1024 the Recaro of the M3 E30 was
        // blurred in FH1 (user 2027-01-01).
        private const int Largest = 2048;
        private const int Grid = 128;          // cells per side: 8 pixels on a 1024 atlas (two DXT blocks)

        public sealed class Result
        {
            public Dictionary<string, byte[]> Models = new Dictionary<string, byte[]>();     // file key -> model with the moved UVs
            public byte[] Atlas;                                                               // this car's interior_lod0.xds
            public List<string> Log = new List<string>();
        }

        // One island: its cells in the donor's atlas and its place in this car's.
        private sealed class Island
        {
            public Rectangle From;      // cells of the donor's atlas
            public Rectangle To;        // cells of this car's atlas (size = From's x Scale, rounded up)
        }

        // models: every model file of this car (key "" / "_lod0" / "_cockpit") as it will be (the copied parts in it);
        // carried: per file key, the copied parts whose UVs are the donor's; reads(fileKey, material): does that material read
        // interior_lod0.xds in that file. Null when nothing is carried (no face reads the atlas); throws with the reason when
        // it cannot be done (nothing is changed then).
        public static Result Carry(Dictionary<string, byte[]> models, Dictionary<string, List<string>> carried, byte[] targetAtlas, byte[] donorAtlas, Func<string, string, bool> reads, string texconv)
        {
            using (Bitmap donor = new XdsTexture((byte[]) donorAtlas.Clone()).GetLevelBitmap(0))
            {
                try
                {
                    return Carry(models, carried, targetAtlas, donor, reads, texconv, 0.5, Largest);
                }
                catch (NoRoomException)
                {
                    // no room at half the size: as Add Seats does, smaller still on a larger texture (Dan 2027-01-01)
                    return Carry(models, carried, targetAtlas, donor, reads, texconv, 0.12, Largest);
                }
            }
        }

        private sealed class NoRoomException : InvalidOperationException
        {
            public NoRoomException(string message) : base(message)
            {
            }
        }

        // The same with the donor's pictures as a bitmap (a 3D model's own ones, CabinParts), made smaller down to 'smallest'. largest: the
        // atlas may grow to that side (0: never) when the pictures would lose more than a quarter of their pixels. The UVs are fractions,
        // so nothing moves: the car's own pictures are the same with more pixels (the game's atlases are 512 to 2048).
        public static Result Carry(Dictionary<string, byte[]> models, Dictionary<string, List<string>> carried, byte[] targetAtlas, Bitmap from, Func<string, string, bool> reads, string texconv, double smallest, int largest, double start = 1)
        {
            Result result = new Result();
            // 1. the copied faces that read the atlas, per file: a UV session each (shared vertices split off)
            Dictionary<string, UvSession> sessions = new Dictionary<string, UvSession>();
            bool[,] donorCells = new bool[Grid, Grid];
            int carriedFaces = 0;
            foreach (KeyValuePair<string, List<string>> pair in carried)
            {
                byte[] data;
                if (!models.TryGetValue(pair.Key, out data))
                {
                    continue;
                }
                CarbinModel model = new CarbinModel(data, true);     // in its own game's layout: FM3, FM4, FH
                List<int[]> meshes = new List<int[]>();
                for (int s = 0; s < model.Sections.Count; s++)
                {
                    if (!pair.Value.Contains(model.Sections[s].Name))
                    {
                        continue;
                    }
                    for (int m = 0; m < model.Sections[s].SubSections.Count; m++)
                    {
                        if (reads(pair.Key, model.Sections[s].SubSections[m].Name))
                        {
                            meshes.Add(new int[] { s, m });
                        }
                    }
                }
                if (meshes.Count == 0)
                {
                    continue;
                }
                List<List<int>> faces = new List<List<int>>();
                foreach (int[] mesh in meshes)
                {
                    faces.Add(null);
                }
                UvSession session = UvSession.Create(model, meshes, faces, 0, true);
                sessions[pair.Key] = session;
                foreach (UvSession.Part part in session.Parts)
                {
                    foreach (int f in part.EditFaces)
                    {
                        int[] t = part.Faces[f];
                        foreach (int v in t)
                        {
                            if (part.U[v] < -0.001f || part.U[v] > 1.001f || part.V[v] < -0.001f || part.V[v] > 1.001f)
                            {
                                throw new InvalidOperationException(string.Format("{0}: its texture repeats (UVs outside 0..1), so it cannot be moved into the atlas. Nothing was changed; the part keeps the donor's UVs.", part.Label));
                            }
                        }
                        Mark(donorCells, part.U[t[0]], part.V[t[0]], part.U[t[1]], part.V[t[1]], part.U[t[2]], part.V[t[2]]);
                        carriedFaces++;
                    }
                }
            }
            if (carriedFaces == 0)
            {
                return null;
            }

            // 2. islands of the donor's atlas: touching cells, grown by one cell (the pixels around the UVs bleed in at a distance)
            bool[,] grown = Grow(donorCells);
            List<Island> islands = new List<Island>();
            int[,] owner = new int[Grid, Grid];
            for (int y = 0; y < Grid; y++)
            {
                for (int x = 0; x < Grid; x++)
                {
                    owner[x, y] = -1;
                }
            }
            for (int y = 0; y < Grid; y++)
            {
                for (int x = 0; x < Grid; x++)
                {
                    if (grown[x, y] && owner[x, y] < 0)
                    {
                        islands.Add(new Island { From = Flood(grown, owner, x, y, islands.Count) });
                    }
                }
            }
            // merging islands whose rectangles overlap (an L-shaped island's box covers a neighbour): one rectangle each
            bool merged = true;
            while (merged)
            {
                merged = false;
                for (int a = 0; a < islands.Count && !merged; a++)
                {
                    for (int b = a + 1; b < islands.Count && !merged; b++)
                    {
                        if (islands[a].From.IntersectsWith(islands[b].From))
                        {
                            islands[a].From = Rectangle.Union(islands[a].From, islands[b].From);
                            islands.RemoveAt(b);
                            merged = true;
                        }
                    }
                }
            }

            // this car's used cells: every mesh reading the atlas in every model file, the copied parts left out
            bool[,] used = new bool[Grid, Grid];
            foreach (KeyValuePair<string, byte[]> pair in models)
            {
                CarbinModel model = new CarbinModel(pair.Value, true);
                List<string> skip;
                carried.TryGetValue(pair.Key, out skip);
                foreach (CarbinModel.Section section in model.Sections)
                {
                    if (skip != null && skip.Contains(section.Name))
                    {
                        continue;
                    }
                    foreach (CarbinModel.SubSection sub in section.SubSections)
                    {
                        if (sub.Stripped != null || !reads(pair.Key, sub.Name))     // stripped (FH): no triangles in the file
                        {
                            continue;
                        }
                        CarbinModel.VertexBuffer buffer = (sub.Lod == 0) ? section.Lod0 : section.Lod;
                        int before = (DebugFolder != null) ? Count(used) : 0;
                        foreach (int[] t in Triangles(sub))
                        {
                            if (t[0] >= buffer.Count || t[1] >= buffer.Count || t[2] >= buffer.Count)
                            {
                                continue;
                            }
                            Microsoft.Xna.Framework.Vector2 a = Wrap(CarbinModel.LayoutUv(section, buffer, t[0], sub, 0));
                            Microsoft.Xna.Framework.Vector2 b = Wrap(CarbinModel.LayoutUv(section, buffer, t[1], sub, 0));
                            Microsoft.Xna.Framework.Vector2 c = Wrap(CarbinModel.LayoutUv(section, buffer, t[2], sub, 0));
                            Mark(used, a.X, a.Y, b.X, b.Y, c.X, c.Y);
                        }
                        if (DebugFolder != null)
                        {
                            File.AppendAllText(Path.Combine(DebugFolder, "used.txt"), string.Format("{0}\t{1}\t{2}\tLOD{3}\t+{4} celle\r\n", PartImport.FileLabel(pair.Key), section.Name, sub.Name, sub.Lod, Count(used) - before));
                        }
                    }
                }
            }
            used = Grow(used);

            if (DebugFolder != null)
            {
                SaveMask(Path.Combine(DebugFolder, "used.png"), used, null);
                SaveMask(Path.Combine(DebugFolder, "donor.png"), grown, islands);
            }

            // 3. places, largest first; all smaller when they do not fit
            islands.Sort(delegate(Island p, Island q) { return (q.From.Width * q.From.Height).CompareTo(p.From.Width * p.From.Height); });
            double scale = start;      // under 1: room is left for the pieces that come after (CabinPartsForm)
            bool placed = false;
            for (; scale >= smallest && !placed; scale *= 0.85)
            {
                bool[,] taken = (bool[,]) used.Clone();
                placed = true;
                foreach (Island island in islands)
                {
                    int w = Math.Max(1, (int) Math.Ceiling(island.From.Width * scale)), h = Math.Max(1, (int) Math.Ceiling(island.From.Height * scale));
                    Rectangle spot;
                    if (!Find(taken, w, h, out spot))
                    {
                        placed = false;
                        break;
                    }
                    island.To = spot;
                    for (int y = spot.Top; y < spot.Bottom; y++)
                    {
                        for (int x = spot.Left; x < spot.Right; x++)
                        {
                            taken[x, y] = true;
                        }
                    }
                }
                if (placed)
                {
                    break;
                }
            }
            if (!placed)
            {
                throw new NoRoomException("This car's interior atlas has no free room for the donor's pictures, even made smaller. Nothing was changed; the part keeps the donor's UVs (move them by hand in MESH > UV Mapper).");
            }

            // 4. pixels and UVs
            XdsTexture old = new XdsTexture((byte[]) targetAtlas.Clone()), made = new XdsTexture((byte[]) targetAtlas.Clone());
            int grow = 1;
            while (old.Width * grow * 2 <= largest && scale * old.Width * grow < 0.75 * from.Width)
            {
                grow *= 2;
            }
            if (grow > 1)
            {
                made = XdsTexture.Create(old.Width * grow, old.Height * grow, old.Codec, old.IsGamma, old.LevelCount + ((grow == 2) ? 1 : 2));
            }
            string png = Path.Combine(Path.GetTempPath(), "ForzaStudio_interior_" + Guid.NewGuid().ToString("N") + ".png");
            try
            {
                using (Bitmap own = old.GetLevelBitmap(0))
                using (Bitmap picture = new Bitmap(own.Width * grow, own.Height * grow, PixelFormat.Format32bppArgb))
                {
                    // Own resampling, each channel on its own: the interior atlas keeps a mask in its alpha, and GDI+ scales in
                    // premultiplied alpha, so every pixel of alpha 0 came out black (test 2026-12-25, Megane seat on the Supra RZ).
                    int[] fromPixels = Pixels(from), toPixels = new int[picture.Width * picture.Height];
                    Resample(Pixels(own), own.Width, own.Height, new Rectangle(0, 0, own.Width, own.Height), toPixels, picture.Width, new Rectangle(0, 0, picture.Width, picture.Height));
                    foreach (Island island in islands)
                    {
                        Resample(fromPixels, from.Width, from.Height, CellsToPixels(island.From, from.Width, from.Height),
                            toPixels, picture.Width, CellsToPixels(island.To, picture.Width, picture.Height));
                    }
                    SetPixels(picture, toPixels);
                    picture.Save(png, ImageFormat.Png);
                }
                made.ImportImage(png, texconv);
            }
            finally
            {
                File.Delete(png);
            }
            for (int level = 0; grow == 1 && level < made.LevelCount; level++)
            {
                XdsTexture.Level info = made.GetLevel(level);
                byte[] before = old.ReadLevelBlocks(level), after = made.ReadLevelBlocks(level);
                int bytes = made.BytesPerBlock, side = made.BlockSize;
                for (int y = 0; y < info.HeightBlocks; y++)
                {
                    for (int x = 0; x < info.WidthBlocks; x++)
                    {
                        RectangleF block = new RectangleF((float) x * side * Grid / info.Width, (float) y * side * Grid / info.Height, (float) side * Grid / info.Width, (float) side * Grid / info.Height);
                        if (!islands.Exists(delegate(Island i) { return block.IntersectsWith(i.To); }))
                        {
                            int o = ((y * info.WidthBlocks) + x) * bytes;
                            Buffer.BlockCopy(before, o, after, o, bytes);
                        }
                    }
                }
                made.WriteLevelBlocks(level, after);
            }
            result.Atlas = made.ToBytes();

            foreach (KeyValuePair<string, UvSession> pair in sessions)
            {
                foreach (UvSession.Part part in pair.Value.Parts)
                {
                    bool[] done = new bool[part.U.Length];
                    foreach (int f in part.EditFaces)
                    {
                        int[] t = part.Faces[f];
                        // U0 / V0: a neighbour face has moved some of these points already (2026-12-26: with U / V such a face was
                        // looked for between its old and new place, and its other points stayed behind)
                        Island island = IslandOf(islands, (part.U0[t[0]] + part.U0[t[1]] + part.U0[t[2]]) / 3, (part.V0[t[0]] + part.V0[t[1]] + part.V0[t[2]]) / 3);
                        foreach (int v in t)
                        {
                            if (done[v] || island == null)
                            {
                                continue;
                            }
                            done[v] = true;
                            float k = (float) island.To.Width / island.From.Width;
                            part.U[v] = ((float) island.To.Left / Grid) + ((part.U[v] - ((float) island.From.Left / Grid)) * k);
                            part.V[v] = ((float) island.To.Top / Grid) + ((part.V[v] - ((float) island.From.Top / Grid)) * ((float) island.To.Height / island.From.Height));
                        }
                    }
                }
                pair.Value.Commit();
                result.Models[pair.Key] = pair.Value.ToBytes();
            }
            result.Log.Add(string.Format("Interior texture of the donor: {0} island(s) copied into this car's {1}{2}, UVs of {3} face(s) moved ({4}).",
                islands.Count, AtlasFile + ((grow > 1) ? " (now " + made.Width + " x " + made.Height + ")" : ""), (scale < 0.999) ? string.Format(" at {0:0}% size (not enough room at full size)", scale * grow * old.Width / from.Width * 100) : "", carriedFaces,
                string.Join(", ", new List<string>(sessions.Keys).ConvertAll(PartImport.FileLabel).ToArray())));
            foreach (Island island in islands)
            {
                result.Log.Add(string.Format("  donor {0} -> here {1} (UV)", UvText(island.From), UvText(island.To)));
            }
            return result;
        }

        // Does this material of this model file ("" / "_lod0" / "_cockpit") draw from interior_lod0.xds? Only the cockpit's
        // do (cloth, leather, metal, badge, solid, bump_stitching...: CockpitInteriorHiSampler); in the main and lod0 files the
        // same materials read the body atlas (nodamage). The mirrors are left out: the table names the interior atlas for
        // mirrorLeft / mirrorRight, but they show the reflection with UVs over the whole square (they took the Supra RZ's
        // whole atlas, 2026-12-25).
        public static bool Reads(ShaderTextures table, string fileKey, string material)
        {
            if (material.StartsWith("mirror", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            ShaderTextures.Kind kind = (fileKey == "_cockpit") ? ShaderTextures.Kind.Cockpit : (fileKey == "_lod0") ? ShaderTextures.Kind.Lod0 : ShaderTextures.Kind.Main;
            Predicate<ShaderTextures.Texture> atlas = delegate(ShaderTextures.Texture t)
            {
                return t.Where == ShaderTextures.Place.Car && string.Equals(t.File, AtlasFile, StringComparison.OrdinalIgnoreCase);
            };
            // plastic names interior_s_LOD0.xds, which no car looked at has: it shows interior_lod0.xds in its place (2026-12-26:
            // it was not counted, so the donor's pictures could land on the car's own plastics)
            return table.AllTextures(material, kind).Exists(atlas) || (table.ColourTextures(material, kind).Exists(atlas)
                && table.ColourTextures(material, kind)[0].File.StartsWith("interior", StringComparison.OrdinalIgnoreCase));
        }

        // Tests only (E:\DEV\fm4dev\InteriorAtlas): the cell masks as pictures when set.
        internal static string DebugFolder = null;

        private static int Count(bool[,] cells)
        {
            int n = 0;
            foreach (bool c in cells)
            {
                n += c ? 1 : 0;
            }
            return n;
        }

        private static void SaveMask(string path, bool[,] cells, List<Island> islands)
        {
            using (Bitmap b = new Bitmap(Grid * 4, Grid * 4))
            using (Graphics g = Graphics.FromImage(b))
            {
                g.Clear(Color.Black);
                for (int y = 0; y < Grid; y++)
                {
                    for (int x = 0; x < Grid; x++)
                    {
                        if (cells[x, y])
                        {
                            g.FillRectangle(Brushes.White, x * 4, y * 4, 4, 4);
                        }
                    }
                }
                if (islands != null)
                {
                    foreach (Island island in islands)
                    {
                        g.DrawRectangle(Pens.Red, island.From.X * 4, island.From.Y * 4, (island.From.Width * 4) - 1, (island.From.Height * 4) - 1);
                    }
                }
                b.Save(path, ImageFormat.Png);
            }
        }

        private static string UvText(Rectangle cells)
        {
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.000},{1:0.000} {2:0.000}x{3:0.000}", (float) cells.Left / Grid, (float) cells.Top / Grid, (float) cells.Width / Grid, (float) cells.Height / Grid);
        }

        private static int[] Pixels(Bitmap bitmap)
        {
            BitmapData data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int[] pixels = new int[bitmap.Width * bitmap.Height];
                for (int y = 0; y < bitmap.Height; y++)
                {
                    System.Runtime.InteropServices.Marshal.Copy(new IntPtr(data.Scan0.ToInt64() + ((long) y * data.Stride)), pixels, y * bitmap.Width, bitmap.Width);
                }
                return pixels;
            }
            finally
            {
                bitmap.UnlockBits(data);
            }
        }

        private static void SetPixels(Bitmap bitmap, int[] pixels)
        {
            BitmapData data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try
            {
                for (int y = 0; y < bitmap.Height; y++)
                {
                    System.Runtime.InteropServices.Marshal.Copy(pixels, y * bitmap.Width, new IntPtr(data.Scan0.ToInt64() + ((long) y * data.Stride)), bitmap.Width);
                }
            }
            finally
            {
                bitmap.UnlockBits(data);
            }
        }

        // The source rectangle drawn into the target rectangle, bilinear, A R G B each on its own (no premultiplying), the
        // samples clamped to the source rectangle (nothing from outside the island bleeds in).
        private static void Resample(int[] from, int fromWidth, int fromHeight, Rectangle source, int[] to, int toWidth, Rectangle target)
        {
            for (int y = 0; y < target.Height; y++)
            {
                double sy = source.Top + ((y + 0.5) * source.Height / target.Height) - 0.5;
                sy = Math.Max(source.Top, Math.Min(source.Bottom - 1, sy));
                int y0 = (int) Math.Floor(sy), y1 = Math.Min(source.Bottom - 1, y0 + 1);
                double fy = sy - y0;
                for (int x = 0; x < target.Width; x++)
                {
                    double sx = source.Left + ((x + 0.5) * source.Width / target.Width) - 0.5;
                    sx = Math.Max(source.Left, Math.Min(source.Right - 1, sx));
                    int x0 = (int) Math.Floor(sx), x1 = Math.Min(source.Right - 1, x0 + 1);
                    double fx = sx - x0;
                    int p00 = from[(y0 * fromWidth) + x0], p10 = from[(y0 * fromWidth) + x1], p01 = from[(y1 * fromWidth) + x0], p11 = from[(y1 * fromWidth) + x1];
                    int pixel = 0;
                    for (int shift = 0; shift < 32; shift += 8)
                    {
                        double c = ((((p00 >> shift) & 255) * (1 - fx)) + (((p10 >> shift) & 255) * fx)) * (1 - fy)
                            + ((((p01 >> shift) & 255) * (1 - fx)) + (((p11 >> shift) & 255) * fx)) * fy;
                        pixel |= Math.Max(0, Math.Min(255, (int) Math.Round(c))) << shift;
                    }
                    to[((target.Top + y) * toWidth) + target.Left + x] = pixel;
                }
            }
        }

        private static Island IslandOf(List<Island> islands, float u, float v)
        {
            int x = Math.Max(0, Math.Min(Grid - 1, (int) (u * Grid))), y = Math.Max(0, Math.Min(Grid - 1, (int) (v * Grid)));
            foreach (Island island in islands)
            {
                if (island.From.Contains(x, y))
                {
                    return island;
                }
            }
            return null;
        }

        private static Rectangle CellsToPixels(Rectangle cells, int width, int height)
        {
            int left = cells.Left * width / Grid, top = cells.Top * height / Grid;
            return new Rectangle(left, top, (cells.Right * width / Grid) - left, (cells.Bottom * height / Grid) - top);
        }

        // UVs of the car's own meshes outside 0..1 (a repeated texture) are taken where they land in the atlas.
        private static Microsoft.Xna.Framework.Vector2 Wrap(Microsoft.Xna.Framework.Vector2 uv)
        {
            return new Microsoft.Xna.Framework.Vector2(uv.X - (float) Math.Floor(uv.X), uv.Y - (float) Math.Floor(uv.Y));
        }

        private static List<int[]> Triangles(CarbinModel.SubSection sub)
        {
            if (sub.IndexType != CarbinModel.PrimitiveTriangleList)
            {
                return CarbinModel.StripTriangles(sub);
            }
            List<int[]> faces = new List<int[]>();
            for (int i = 0; i + 2 < sub.Indices.Count; i += 3)
            {
                faces.Add(new int[] { sub.Indices[i], sub.Indices[i + 1], sub.Indices[i + 2] });
            }
            return faces;
        }

        // The cells a triangle touches: a cell of its box counts when the triangle and the cell's square overlap (a corner of
        // either inside the other, or two edges crossing). The box alone marked far too much for long slanted triangles: the
        // Supra RZ's interior atlas came out full.
        internal static void Mark(bool[,] cells, float u0, float v0, float u1, float v1, float u2, float v2)
        {
            double[] tx = { u0 * Grid, u1 * Grid, u2 * Grid }, ty = { v0 * Grid, v1 * Grid, v2 * Grid };
            int x0 = Clamp((int) Math.Floor(Math.Min(tx[0], Math.Min(tx[1], tx[2])))), x1 = Clamp((int) Math.Floor(Math.Max(tx[0], Math.Max(tx[1], tx[2]))));
            int y0 = Clamp((int) Math.Floor(Math.Min(ty[0], Math.Min(ty[1], ty[2])))), y1 = Clamp((int) Math.Floor(Math.Max(ty[0], Math.Max(ty[1], ty[2]))));
            for (int y = y0; y <= y1; y++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    if (!cells[x, y] && Overlaps(tx, ty, x, y))
                    {
                        cells[x, y] = true;
                    }
                }
            }
        }

        private static bool Overlaps(double[] tx, double[] ty, int cx, int cy)
        {
            // a triangle corner in the cell
            for (int k = 0; k < 3; k++)
            {
                if (tx[k] >= cx && tx[k] <= cx + 1 && ty[k] >= cy && ty[k] <= cy + 1)
                {
                    return true;
                }
            }
            // a cell corner in the triangle
            double[] qx = { cx, cx + 1, cx + 1, cx }, qy = { cy, cy, cy + 1, cy + 1 };
            for (int k = 0; k < 4; k++)
            {
                if (Inside(tx, ty, qx[k], qy[k]))
                {
                    return true;
                }
            }
            // an edge of the triangle crossing an edge of the cell
            for (int i = 0; i < 3; i++)
            {
                int j = (i + 1) % 3;
                for (int k = 0; k < 4; k++)
                {
                    int l = (k + 1) % 4;
                    if (Cross(tx[i], ty[i], tx[j], ty[j], qx[k], qy[k], qx[l], qy[l]))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool Inside(double[] tx, double[] ty, double px, double py)
        {
            double d1 = Side(px, py, tx[0], ty[0], tx[1], ty[1]), d2 = Side(px, py, tx[1], ty[1], tx[2], ty[2]), d3 = Side(px, py, tx[2], ty[2], tx[0], ty[0]);
            bool negative = d1 < 0 || d2 < 0 || d3 < 0, positive = d1 > 0 || d2 > 0 || d3 > 0;
            return !(negative && positive);
        }

        private static double Side(double px, double py, double ax, double ay, double bx, double by)
        {
            return ((px - bx) * (ay - by)) - ((ax - bx) * (py - by));
        }

        private static bool Cross(double ax, double ay, double bx, double by, double cx, double cy, double dx, double dy)
        {
            double d1 = Side(cx, cy, ax, ay, bx, by), d2 = Side(dx, dy, ax, ay, bx, by), d3 = Side(ax, ay, cx, cy, dx, dy), d4 = Side(bx, by, cx, cy, dx, dy);
            return ((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0)) && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0));
        }

        private static int Clamp(int c)
        {
            return Math.Max(0, Math.Min(Grid - 1, c));
        }

        private static bool[,] Grow(bool[,] cells)
        {
            bool[,] grown = new bool[Grid, Grid];
            for (int y = 0; y < Grid; y++)
            {
                for (int x = 0; x < Grid; x++)
                {
                    if (!cells[x, y])
                    {
                        continue;
                    }
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = x + dx, ny = y + dy;
                            if (nx >= 0 && ny >= 0 && nx < Grid && ny < Grid)
                            {
                                grown[nx, ny] = true;
                            }
                        }
                    }
                }
            }
            return grown;
        }

        // The touching cells from (x, y): their bounding rectangle.
        private static Rectangle Flood(bool[,] cells, int[,] owner, int x, int y, int id)
        {
            int left = x, top = y, right = x, bottom = y;
            Stack<int> stack = new Stack<int>();
            stack.Push((y * Grid) + x);
            owner[x, y] = id;
            while (stack.Count > 0)
            {
                int c = stack.Pop(), cx = c % Grid, cy = c / Grid;
                left = Math.Min(left, cx);
                right = Math.Max(right, cx);
                top = Math.Min(top, cy);
                bottom = Math.Max(bottom, cy);
                int[] nx = { cx - 1, cx + 1, cx, cx }, ny = { cy, cy, cy - 1, cy + 1 };
                for (int k = 0; k < 4; k++)
                {
                    if (nx[k] >= 0 && ny[k] >= 0 && nx[k] < Grid && ny[k] < Grid && cells[nx[k], ny[k]] && owner[nx[k], ny[k]] < 0)
                    {
                        owner[nx[k], ny[k]] = id;
                        stack.Push((ny[k] * Grid) + nx[k]);
                    }
                }
            }
            return Rectangle.FromLTRB(left, top, right + 1, bottom + 1);
        }

        // First free w x h rectangle (top-left first), summed-area table.
        private static bool Find(bool[,] taken, int w, int h, out Rectangle spot)
        {
            spot = Rectangle.Empty;
            if (w > Grid || h > Grid)
            {
                return false;
            }
            int[,] sum = new int[Grid + 1, Grid + 1];
            for (int y = 0; y < Grid; y++)
            {
                for (int x = 0; x < Grid; x++)
                {
                    sum[x + 1, y + 1] = (taken[x, y] ? 1 : 0) + sum[x, y + 1] + sum[x + 1, y] - sum[x, y];
                }
            }
            for (int y = 0; y + h <= Grid; y++)
            {
                for (int x = 0; x + w <= Grid; x++)
                {
                    if (sum[x + w, y + h] - sum[x, y + h] - sum[x + w, y] + sum[x, y] == 0)
                    {
                        spot = new Rectangle(x, y, w, h);
                        return true;
                    }
                }
            }
            return false;
        }
    }
}
