using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Vector2 = Microsoft.Xna.Framework.Vector2;

namespace ForzaStudio
{
    // The look of an imported kit part, made the way FM4's own LOD 0 has it (user 2026-12-25):
    //  - the colour of what is not painted (badges, plastics, meshes) is in the car's atlas, nodamage_lod0.xds, opaque (alpha 255); where
    //    its alpha is 0 the paint of the player shows. The pictures and colours of the model go into places of the atlas nobody uses,
    //    at the same place in nodamage / damage and their LOD 0 and paint variants (all share their UVs);
    //  - the ambient occlusion is NOT in the atlas (white under the paint): it is the baked light of every vertex (Light).
    internal static class KitAtlas
    {
        private const int Grid = 256;       // cells per side: 8 pixels of a 2048 atlas, 4 (a block) of the 1024 one
        private const int Mask = 1024;
        private const int Largest = 1024;   // pixels of the LOD 0 atlas a picture may take, per side

        public sealed class Place
        {
            public Bitmap Picture;
            public RectangleF Uv;           // of the picture (V down), may repeat it
            public Rectangle Cells;         // with a cell of border on every side
        }

        public sealed class Plan
        {
            public ObjMesh Mesh;            // its UVs in the atlas
            public List<Place> Places = new List<Place>();
            public float Shrunk = 1;        // the smallest scale a picture had to take
        }

        // The car's atlas files, by the name in its folder.
        public static bool IsAtlas(string name)
        {
            name = name.ToLowerInvariant();
            return name.IndexOf('/') < 0 && name.EndsWith(".xds", StringComparison.Ordinal) && (name.StartsWith("nodamage", StringComparison.Ordinal) || (name.StartsWith("damage", StringComparison.Ordinal) && !name.StartsWith("damagelights", StringComparison.Ordinal)));
        }

        private static string PathOf(BodyKitPack.Project project, string name)
        {
            return ("media/cars/" + project.Media + "/" + name).ToLowerInvariant();
        }

        public static byte[] Current(BodyKitPack.Project project, string name)
        {
            byte[] data;
            return project.Others.TryGetValue(PathOf(project, name), out data) || project.Atlas.TryGetValue(name, out data) ? data : null;
        }

        // Does the game draw this material from the car's atlas at LOD 0?
        public static bool Reads(ShaderTextures table, string material)
        {
            return table.AllTextures(material, ShaderTextures.Kind.Lod0).Exists(delegate(ShaderTextures.Texture t) { return t.File.StartsWith("nodamage", StringComparison.OrdinalIgnoreCase); });
        }

        // The mesh with the UVs of the materials in 'looks' moved to free places of the atlas; null when they do not fit.
        public static Plan Make(BodyKitPack.Project project, ShaderTextures table, string part, ICollection<uint> lods, ObjMesh mesh, Dictionary<string, Bitmap> looks)
        {
            Plan plan = new Plan();
            plan.Mesh = new ObjMesh();
            bool[,] used = null;
            byte[] atlas = Current(project, "nodamage_lod0.xds") ?? Current(project, "nodamage.xds");
            if (atlas == null)
            {
                throw new InvalidDataException(project.Media + " has no nodamage.xds: colours and pictures have no place to go.");
            }
            XdsTexture size = new XdsTexture(atlas);
            List<KeyValuePair<ObjMesh.Material, Place>> wanted = new List<KeyValuePair<ObjMesh.Material, Place>>();
            foreach (ObjMesh.Material material in mesh.Materials)
            {
                Bitmap picture;
                if (!looks.TryGetValue(material.Name, out picture) || picture == null)
                {
                    plan.Mesh.Materials.Add(material);
                    continue;
                }
                Place place = new Place();
                place.Picture = picture;
                place.Uv = (picture.Width * picture.Height == 1) ? new RectangleF(0, 0, 1, 1) : Bounds(material);
                if (place.Uv.Width > 8 || place.Uv.Height > 8)
                {
                    throw new InvalidDataException("The picture of " + material.Name + " is repeated " + Math.Ceiling(Math.Max(place.Uv.Width, place.Uv.Height)).ToString(CultureInfo.InvariantCulture)
                        + " times on the model: the atlas has no room for that. Give it one colour, or a material of the car such as a grille.");
                }
                wanted.Add(new KeyValuePair<ObjMesh.Material, Place>(material, place));
            }
            wanted.Sort(delegate(KeyValuePair<ObjMesh.Material, Place> a, KeyValuePair<ObjMesh.Material, Place> b) { return (Pixels(b.Value).Width * Pixels(b.Value).Height).CompareTo(Pixels(a.Value).Width * Pixels(a.Value).Height); });
            foreach (KeyValuePair<ObjMesh.Material, Place> one in wanted)
            {
                used = used ?? Used(project, table, part, lods);
                SizeF pixels = Pixels(one.Value);
                float scale = 1;
                bool colour = one.Value.Picture.Width * one.Value.Picture.Height == 1;
                for (; ; scale *= 0.85f)
                {
                    int wide = Math.Max(1, (int) Math.Ceiling(pixels.Width * scale * Grid / size.Width)), high = Math.Max(1, (int) Math.Ceiling(pixels.Height * scale * Grid / size.Height));
                    if (Find(used, wide + 2, high + 2, out one.Value.Cells))
                    {
                        break;
                    }
                    if (colour || (wide <= 2 && high <= 2))
                    {
                        return null;
                    }
                }
                plan.Shrunk = Math.Min(plan.Shrunk, scale);
                Rectangle c = one.Value.Cells;
                for (int y = c.Top; y < c.Bottom; y++)
                {
                    for (int x = c.Left; x < c.Right; x++)
                    {
                        used[x, y] = true;
                    }
                }
                plan.Places.Add(one.Value);
                plan.Mesh.Materials.Add(Moved(one.Key, one.Value, colour));
            }
            return plan;
        }

        private static ObjMesh.Material Moved(ObjMesh.Material material, Place place, bool colour)
        {
            ObjMesh.Material moved = new ObjMesh.Material();
            moved.Name = material.Name;
            moved.Exact = true;
            float x0 = (place.Cells.X + 1f) / Grid, y0 = (place.Cells.Y + 1f) / Grid, wide = (place.Cells.Width - 2f) / Grid, high = (place.Cells.Height - 2f) / Grid;
            Dictionary<ObjMesh.Corner, ObjMesh.Corner> done = new Dictionary<ObjMesh.Corner, ObjMesh.Corner>();
            foreach (ObjMesh.Corner[] triangle in material.Triangles)
            {
                moved.Triangles.Add(Array.ConvertAll(triangle, delegate(ObjMesh.Corner corner)
                {
                    ObjMesh.Corner made;
                    if (!done.TryGetValue(corner, out made))
                    {
                        made = new ObjMesh.Corner();
                        made.Position = corner.Position;
                        made.Normal = corner.Normal;
                        made.HasNormal = corner.HasNormal;
                        made.HasUv = true;
                        float u = colour ? 0.5f : (corner.Uv.X - place.Uv.X) / place.Uv.Width, v = colour ? 0.5f : (1 - corner.Uv.Y - place.Uv.Y) / place.Uv.Height;
                        made.Uv = new Vector2(x0 + (u * wide), 1 - (y0 + (v * high)));
                        done[corner] = made;
                    }
                    return made;
                }));
            }
            return moved;
        }

        // The part of the picture the material shows, V down as pictures are; moved by whole pictures next to 0.
        private static RectangleF Bounds(ObjMesh.Material material)
        {
            float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
            foreach (ObjMesh.Corner[] triangle in material.Triangles)
            {
                foreach (ObjMesh.Corner corner in triangle)
                {
                    if (!corner.HasUv)
                    {
                        throw new InvalidDataException(material.Name + " has no UVs: it can have one colour, not a picture.");
                    }
                    x0 = Math.Min(x0, corner.Uv.X);
                    x1 = Math.Max(x1, corner.Uv.X);
                    y0 = Math.Min(y0, 1 - corner.Uv.Y);
                    y1 = Math.Max(y1, 1 - corner.Uv.Y);
                }
            }
            return new RectangleF(x0, y0, Math.Max(1e-4f, x1 - x0), Math.Max(1e-4f, y1 - y0));
        }

        private static SizeF Pixels(Place place)
        {
            float wide = Math.Max(1, place.Uv.Width * place.Picture.Width), high = Math.Max(1, place.Uv.Height * place.Picture.Height), scale = Math.Min(1, Largest / Math.Max(wide, high));
            return new SizeF(wide * scale, high * scale);
        }

        // Is the atlas what this material shows? Undercarriage and bumper_frame read it too but show their own texture: their UVs lie over
        // the game's own badges and writing (a tenth of the atlas on 4 cars, 2026-12-25), so they take no room.
        public static bool Shows(ShaderTextures table, string material)
        {
            foreach (ShaderTextures.Kind kind in new ShaderTextures.Kind[] { ShaderTextures.Kind.Lod0, ShaderTextures.Kind.Main, ShaderTextures.Kind.Cockpit })
            {
                List<ShaderTextures.Texture> textures = table.ColourTextures(material, kind);
                if (textures.Count > 0 && textures[0].File.StartsWith("nodamage", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        // Cells some part draws from (every model file, kit and LOD but the one being replaced) or where the car's own atlas has a drawing.
        private static bool[,] Used(BodyKitPack.Project project, ShaderTextures table, string part, ICollection<uint> lods)
        {
            bool[,] used = new bool[Grid, Grid];
            using (Bitmap mask = new Bitmap(Mask, Mask, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(mask))
                using (Pen pen = new Pen(Color.White, 3))
                {
                    Dictionary<string, bool> reads = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
                    foreach (byte[] data in project.Models.Values)
                    {
                        foreach (CarbinModel.Section section in new CarbinModel(data, true).Sections)
                        {
                            if (section.Name.Equals("wheel", StringComparison.OrdinalIgnoreCase))
                            {
                                continue;       // drawn with the textures of the rim
                            }
                            HashSet<uint> all = new HashSet<uint>();
                            section.SubSections.ForEach(delegate(CarbinModel.SubSection sub) { all.Add(sub.Lod); });
                            foreach (uint lod in all)
                            {
                                if (section.Name.Equals(part, StringComparison.OrdinalIgnoreCase) && (lods == null || lods.Contains(lod)))
                                {
                                    continue;
                                }
                                foreach (ObjMesh.Material material in ObjMesh.FromLod(section, lod).Materials)
                                {
                                    bool atlas;
                                    if (!reads.TryGetValue(material.Name, out atlas))
                                    {
                                        reads[material.Name] = atlas = Shows(table, material.Name);
                                    }
                                    // LODs 4 and 5: a few big triangles of paint over everything, seen from far away
                                    if (atlas && (lod < 4 || !material.Name.StartsWith("body", StringComparison.OrdinalIgnoreCase)))
                                    {
                                        Draw(g, pen, material);
                                    }
                                }
                            }
                        }
                    }
                }
                byte[] pixels = Pixels(mask);
                for (int i = 0; i < Mask * Mask; i++)
                {
                    if (pixels[(i * 4) + 3] != 0)
                    {
                        used[(i % Mask) * Grid / Mask, (i / Mask) * Grid / Mask] = true;
                    }
                }
            }
            // The car's own drawings: brakes and other files read them too. A pack's own old ones are free once no part shows them.
            byte[] own;
            if (project.Atlas.TryGetValue("nodamage_lod0.xds", out own) || project.Atlas.TryGetValue("nodamage.xds", out own))
            {
                XdsTexture texture = new XdsTexture(own);
                byte[] pixels = texture.DecodeLevel(0);
                int opaque = 0, width = texture.Width, height = texture.Height;
                for (int i = 3; i < pixels.Length; i += 4)
                {
                    opaque += (pixels[i] > 8) ? 1 : 0;
                }
                bool livery = opaque < width * height * 0.9;        // else a race car: no paint anywhere, the alpha tells nothing
                for (int cy = 0; cy < Grid; cy++)
                {
                    for (int cx = 0; cx < Grid; cx++)
                    {
                        int[] low = { 255, 255, 255 }, high = { 0, 0, 0 };
                        for (int y = cy * height / Grid; y < (cy + 1) * height / Grid; y++)
                        {
                            for (int x = cx * width / Grid; x < (cx + 1) * width / Grid; x++)
                            {
                                int o = ((y * width) + x) * 4;
                                used[cx, cy] |= livery && pixels[o + 3] > 8;
                                for (int c = 0; c < 3; c++)
                                {
                                    low[c] = Math.Min(low[c], pixels[o + c]);
                                    high[c] = Math.Max(high[c], pixels[o + c]);
                                }
                            }
                        }
                        used[cx, cy] |= !livery && Math.Max(high[0] - low[0], Math.Max(high[1] - low[1], high[2] - low[2])) > 8;
                    }
                }
            }
            return used;
        }

        private static byte[] Pixels(Bitmap bitmap)
        {
            BitmapData data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            byte[] pixels = new byte[bitmap.Width * bitmap.Height * 4];
            System.Runtime.InteropServices.Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
            bitmap.UnlockBits(data);
            return pixels;
        }

        private static void Draw(Graphics g, Pen pen, ObjMesh.Material material)
        {
            foreach (ObjMesh.Corner[] t in material.Triangles)
            {
                float u0 = Math.Min(t[0].Uv.X, Math.Min(t[1].Uv.X, t[2].Uv.X)), u1 = Math.Max(t[0].Uv.X, Math.Max(t[1].Uv.X, t[2].Uv.X));
                float v0 = 1 - Math.Max(t[0].Uv.Y, Math.Max(t[1].Uv.Y, t[2].Uv.Y)), v1 = 1 - Math.Min(t[0].Uv.Y, Math.Min(t[1].Uv.Y, t[2].Uv.Y));
                if (!(u1 - u0 < 4 && v1 - v0 < 4 && Math.Abs(u0) < 1000 && Math.Abs(v0) < 1000))
                {
                    continue;
                }
                for (int du = (int) Math.Floor(u0); du <= (int) Math.Floor(u1); du++)
                {
                    for (int dv = (int) Math.Floor(v0); dv <= (int) Math.Floor(v1); dv++)
                    {
                        PointF[] points = Array.ConvertAll(t, delegate(ObjMesh.Corner c) { return new PointF((c.Uv.X - du) * Mask, (1 - c.Uv.Y - dv) * Mask); });
                        g.FillPolygon(Brushes.White, points);
                        g.DrawPolygon(pen, points);
                    }
                }
            }
        }

        private static bool Find(bool[,] used, int wide, int high, out Rectangle found)
        {
            int[,] sum = new int[Grid + 1, Grid + 1];
            for (int y = 0; y < Grid; y++)
            {
                for (int x = 0; x < Grid; x++)
                {
                    sum[x + 1, y + 1] = sum[x, y + 1] + sum[x + 1, y] - sum[x, y] + (used[x, y] ? 1 : 0);
                }
            }
            for (int y = 0; y + high <= Grid; y++)
            {
                for (int x = 0; x + wide <= Grid; x++)
                {
                    if (sum[x + wide, y + high] - sum[x, y + high] - sum[x + wide, y] + sum[x, y] == 0)
                    {
                        found = new Rectangle(x, y, wide, high);
                        return true;
                    }
                }
            }
            found = Rectangle.Empty;
            return false;
        }

        // The atlas with the pictures of the plan in it, their edges carried on into the border.
        public static void Paint(Bitmap atlas, Plan plan)
        {
            using (Graphics g = Graphics.FromImage(atlas))
            {
                g.CompositingMode = CompositingMode.SourceCopy;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                foreach (Place place in plan.Places)
                {
                    float cw = (float) atlas.Width / Grid, ch = (float) atlas.Height / Grid;
                    int x0 = (int) Math.Round(place.Cells.X * cw), y0 = (int) Math.Round(place.Cells.Y * ch), wide = (int) Math.Round(place.Cells.Width * cw), high = (int) Math.Round(place.Cells.Height * ch);
                    if (place.Picture.Width * place.Picture.Height == 1)
                    {
                        using (SolidBrush brush = new SolidBrush(place.Picture.GetPixel(0, 0)))
                        {
                            g.FillRectangle(brush, x0, y0, wide, high);
                        }
                        continue;
                    }
                    int inWide = Math.Max(1, (int) Math.Round((place.Cells.Width - 2) * cw)), inHigh = Math.Max(1, (int) Math.Round((place.Cells.Height - 2) * ch));
                    using (Bitmap inside = Crop(place, inWide, inHigh))
                    using (Bitmap whole = new Bitmap(wide, high, PixelFormat.Format32bppArgb))
                    {
                        int bx = (wide - inWide) / 2, by = (high - inHigh) / 2;
                        byte[] from = Pixels(inside), to = new byte[wide * high * 4];
                        for (int y = 0; y < high; y++)
                        {
                            for (int x = 0; x < wide; x++)
                            {
                                int sx = Math.Max(0, Math.Min(inWide - 1, x - bx)), sy = Math.Max(0, Math.Min(inHigh - 1, y - by));
                                Buffer.BlockCopy(from, ((sy * inWide) + sx) * 4, to, ((y * wide) + x) * 4, 4);
                            }
                        }
                        BitmapData data = whole.LockBits(new Rectangle(0, 0, wide, high), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                        System.Runtime.InteropServices.Marshal.Copy(to, 0, data.Scan0, to.Length);
                        whole.UnlockBits(data);
                        g.DrawImage(whole, new Rectangle(x0, y0, wide, high), 0, 0, wide, high, GraphicsUnit.Pixel);
                    }
                }
            }
        }

        // What the material shows of its picture, repeated where its UVs repeat it.
        private static Bitmap Crop(Place place, int wide, int high)
        {
            Bitmap crop = new Bitmap(wide, high, PixelFormat.Format32bppArgb);
            float tileWide = wide / place.Uv.Width, tileHigh = high / place.Uv.Height;
            using (Graphics g = Graphics.FromImage(crop))
            using (ImageAttributes wrap = new ImageAttributes())
            {
                wrap.SetWrapMode(WrapMode.TileFlipXY);      // no dark line where two pictures meet
                g.CompositingMode = CompositingMode.SourceCopy;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                for (int ty = (int) Math.Floor(place.Uv.Top); ty < place.Uv.Bottom; ty++)
                {
                    for (int tx = (int) Math.Floor(place.Uv.Left); tx < place.Uv.Right; tx++)
                    {
                        float x = (tx - place.Uv.X) * tileWide, y = (ty - place.Uv.Y) * tileHigh;
                        PointF[] corners = { new PointF(x, y), new PointF(x + tileWide, y), new PointF(x, y + tileHigh) };
                        g.DrawImage(place.Picture, corners, new RectangleF(0, 0, place.Picture.Width, place.Picture.Height), GraphicsUnit.Pixel, wrap);
                    }
                }
            }
            return crop;
        }

        // Every atlas file of the car with the plan's pictures: path in the package -> bytes. The blocks the pictures do not touch stay
        // the game's own at every level.
        public static Dictionary<string, byte[]> Write(BodyKitPack.Project project, Plan plan, string texconv)
        {
            Dictionary<string, byte[]> made = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            if (plan.Places.Count == 0)
            {
                return made;
            }
            try
            {
                Parallel.ForEach(new List<string>(project.Atlas.Keys), new ParallelOptions { MaxDegreeOfParallelism = 4 }, delegate(string name)
                {
                    byte[] result = WriteOne(Current(project, name), plan, texconv);
                    lock (made)
                    {
                        made[PathOf(project, name)] = result;
                    }
                });
            }
            catch (AggregateException e)
            {
                throw e.InnerExceptions[0];
            }
            return made;
        }

        private static byte[] WriteOne(byte[] data, Plan plan, string texconv)
        {
            XdsTexture old = new XdsTexture((byte[]) data.Clone()), made = new XdsTexture((byte[]) data.Clone());
            string png = Path.Combine(Path.GetTempPath(), "ForzaStudio_kit_" + Guid.NewGuid().ToString("N") + ".png");
            try
            {
                using (Bitmap picture = old.GetLevelBitmap(0))
                {
                    lock (plan)
                    {
                        Paint(picture, plan);       // the files are made side by side, the pictures are shared
                    }
                    picture.Save(png, ImageFormat.Png);
                }
                made.ImportImage(png, texconv);
            }
            finally
            {
                File.Delete(png);
            }
            for (int level = 0; level < made.LevelCount; level++)
            {
                XdsTexture.Level info = made.GetLevel(level);
                byte[] before = old.ReadLevelBlocks(level), after = made.ReadLevelBlocks(level);
                int bytes = made.BytesPerBlock, side = made.BlockSize;
                for (int y = 0; y < info.HeightBlocks; y++)
                {
                    for (int x = 0; x < info.WidthBlocks; x++)
                    {
                        RectangleF block = new RectangleF((float) x * side * Grid / info.Width, (float) y * side * Grid / info.Height, (float) side * Grid / info.Width, (float) side * Grid / info.Height);
                        if (!plan.Places.Exists(delegate(Place p) { return block.IntersectsWith(p.Cells); }))
                        {
                            int o = ((y * info.WidthBlocks) + x) * bytes;
                            Buffer.BlockCopy(before, o, after, o, bytes);
                        }
                    }
                }
                made.WriteLevelBlocks(level, after);
            }
            return made.ToBytes();
        }

        // The baked light of the part's new vertices, computed on the car with this kit on. Changes 'made' (WithShape's files).
        public static string Light(BodyKitPack.Project project, BodyKitPack.Kit kit, string part, Dictionary<string, byte[]> made)
        {
            HashSet<string> seen = new HashSet<string>(BodyKitPack.Seen(project, kit), StringComparer.OrdinalIgnoreCase);
            seen.Add(part);
            StringBuilder report = new StringBuilder();
            foreach (string key in new List<string>(made.Keys))
            {
                CarbinModel.LightingState state = new CarbinModel(project.Stock[key], true).BeginLighting();
                state.KeepOnly(new CarbinModel(project.Models[key], true), part);
                CarbinModel model = new CarbinModel(made[key], true);
                model.LightSeen = seen;
                string line = model.FinishLighting(state);
                if (line != null)
                {
                    made[key] = model.ToBytes();
                    report.AppendLine(project.Media + key + ": " + line);
                }
            }
            return report.ToString();
        }
    }
}
