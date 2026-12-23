using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace ForzaStudio
{
    // An image of the user's made ready for a shop picture (user 2026-12-16: "sistemala bene e scala per farla bella"): a
    // background of one colour becomes transparent with soft edges, the empty border is cut off. A photo without such a
    // background keeps its whole picture.
    public static class PictureCut
    {
        private const int Largest = 1024;       // pixels: more are not seen in a picture of 220
        private const int Same = 18, Other = 70, Flat = 6;    // distance from the background's colour: still background, nothing of it left

        // logo: a light drawing on a dark background loses the background inside its letters too.
        public static Bitmap Prepare(Image image, bool logo)
        {
            double scale = Math.Min(1.0, (double) Largest / Math.Max(image.Width, image.Height));
            int w = Math.Max(1, (int) Math.Round(image.Width * scale)), h = Math.Max(1, (int) Math.Round(image.Height * scale));
            using (Bitmap bitmap = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            {
                using (Graphics graphics = Graphics.FromImage(bitmap))
                {
                    graphics.Clear(Color.Transparent);
                    Place(graphics, image, 0, 0, w, h);
                }
                byte[] pixels = Read(bitmap);
                int[] back = Background(pixels, w, h);
                if (back != null)
                {
                    byte[] all = logo ? Remove(pixels, w, h, back, true, false) : null;
                    pixels = (logo && IsLight(all)) ? all : Remove(pixels, w, h, back, false, !logo);
                }
                Rectangle box = Box(pixels, w, h);
                Write(bitmap, pixels);
                return bitmap.Clone(box, PixelFormat.Format32bppArgb);
            }
        }

        // Scales without the grey line GDI+ leaves round an image.
        public static void Place(Graphics graphics, Image image, float x, float y, float width, float height)
        {
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            graphics.CompositingQuality = CompositingQuality.HighQuality;
            using (ImageAttributes attributes = new ImageAttributes())
            {
                attributes.SetWrapMode(WrapMode.TileFlipXY);
                PointF[] corners = { new PointF(x, y), new PointF(x + width, y), new PointF(x, y + height) };
                graphics.DrawImage(image, corners, new RectangleF(0, 0, image.Width, image.Height), GraphicsUnit.Pixel, attributes);
            }
        }

        // What is drawn is mostly white or very light: it would not be seen on a white background.
        public static bool IsLight(Bitmap bitmap)
        {
            return IsLight(Read(bitmap));
        }

        private static bool IsLight(byte[] pixels)
        {
            long light = 0, seen = 0, clear = 0;
            for (int i = 0; i < pixels.Length; i += 4)
            {
                if (pixels[i + 3] < 128)
                {
                    clear++;
                    continue;
                }
                seen++;
                light += (pixels[i] + pixels[i + 1] + pixels[i + 2]) / 3;
            }
            return seen > 0 && clear * 20 > seen && light / seen > 200;
        }

        // The one opaque colour along the border (B, G, R), or null.
        private static int[] Background(byte[] pixels, int w, int h)
        {
            List<int> border = new List<int>();
            for (int x = 0; x < w; x++)
            {
                border.Add(x * 4);
                border.Add((((h - 1) * w) + x) * 4);
            }
            for (int y = 0; y < h; y++)
            {
                border.Add(y * w * 4);
                border.Add(((y * w) + w - 1) * 4);
            }
            int[] colour = new int[3];
            for (int c = 0; c < 3; c++)
            {
                List<byte> values = border.ConvertAll<byte>(delegate(int at) { return pixels[at + c]; });
                values.Sort();
                colour[c] = values[values.Count / 2];
            }
            int same = border.FindAll(delegate(int at) { return pixels[at + 3] > 250 && Distance(pixels, at, colour) <= Same; }).Count;
            return (same >= border.Count * 0.9) ? colour : null;      // the drawing may touch the border
        }

        private static int Distance(byte[] pixels, int at, int[] colour)
        {
            return Math.Max(Math.Abs(pixels[at] - colour[0]), Math.Max(Math.Abs(pixels[at + 1] - colour[1]), Math.Abs(pixels[at + 2] - colour[2])));
        }

        // everywhere: not only where the background reaches from the border. holes: also the larger patches of exactly its
        // colour (between the spokes of a rim; a shine on the metal is smaller or not of one colour).
        private static byte[] Remove(byte[] source, int w, int h, int[] colour, bool everywhere, bool holes)
        {
            byte[] pixels = (byte[]) source.Clone();
            bool[] known = new bool[w * h];
            Queue<int> next = new Queue<int>();
            for (int i = 0; i < w * h; i++)
            {
                int x = i % w, y = i / w;
                if (everywhere || x == 0 || y == 0 || x == w - 1 || y == h - 1)
                {
                    known[i] = true;
                    next.Enqueue(i);
                }
            }
            if (holes)
            {
                bool[] seen = new bool[w * h];
                for (int i = 0; i < w * h; i++)
                {
                    if (seen[i] || Distance(source, i * 4, colour) > Flat)
                    {
                        continue;
                    }
                    List<int> patch = new List<int>();
                    seen[i] = true;
                    patch.Add(i);
                    for (int n = 0; n < patch.Count; n++)
                    {
                        int one = patch[n], x = one % w;
                        foreach (int near in new int[] { (x > 0) ? one - 1 : -1, (x < w - 1) ? one + 1 : -1, one - w, one + w })
                        {
                            if (near >= 0 && near < w * h && !seen[near] && Distance(source, near * 4, colour) <= Flat)
                            {
                                seen[near] = true;
                                patch.Add(near);
                            }
                        }
                    }
                    if (patch.Count >= w * h / 2000 && !known[i])
                    {
                        known[i] = true;
                        next.Enqueue(i);
                    }
                }
            }
            while (next.Count > 0)
            {
                int i = next.Dequeue(), at = i * 4, distance = Distance(source, at, colour);
                if (distance >= Other)
                {
                    continue;
                }
                double cover = (distance <= Same) ? 0 : (distance - Same) / (double) (Other - Same);
                for (int c = 0; c < 3; c++)
                {
                    // The background's share of a pixel of the edge goes, or a thin line in its colour would stay.
                    pixels[at + c] = (cover <= 0) ? (byte) 0 : (byte) Math.Max(0, Math.Min(255, (source[at + c] - (colour[c] * (1 - cover))) / cover));
                }
                pixels[at + 3] = (byte) (source[at + 3] * cover);
                if (distance > Same || everywhere)
                {
                    continue;
                }
                int px = i % w, py = i / w;
                if (px > 0) { Visit(i - 1, known, next); }
                if (px < w - 1) { Visit(i + 1, known, next); }
                if (py > 0) { Visit(i - w, known, next); }
                if (py < h - 1) { Visit(i + w, known, next); }
            }
            return pixels;
        }

        private static void Visit(int i, bool[] known, Queue<int> next)
        {
            if (!known[i])
            {
                known[i] = true;
                next.Enqueue(i);
            }
        }

        // What is not empty; a row or a column with one or two specks counts as empty. The whole picture when nothing is left.
        private static Rectangle Box(byte[] pixels, int w, int h)
        {
            int[] rows = new int[h], columns = new int[w];
            for (int i = 0; i < w * h; i++)
            {
                if (pixels[(i * 4) + 3] > 24)
                {
                    rows[i / w]++;
                    columns[i % w]++;
                }
            }
            int top = Array.FindIndex(rows, Enough), bottom = Array.FindLastIndex(rows, Enough);
            int left = Array.FindIndex(columns, Enough), right = Array.FindLastIndex(columns, Enough);
            return (top < 0 || left < 0) ? new Rectangle(0, 0, w, h) : Rectangle.FromLTRB(left, top, right + 1, bottom + 1);
        }

        private static bool Enough(int count)
        {
            return count > 2;
        }

        private static byte[] Read(Bitmap bitmap)
        {
            byte[] pixels = new byte[bitmap.Width * bitmap.Height * 4];
            BitmapData data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);     // 32 bits: rows without padding
            bitmap.UnlockBits(data);
            return pixels;
        }

        private static void Write(Bitmap bitmap, byte[] pixels)
        {
            BitmapData data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
            bitmap.UnlockBits(data);
        }
    }
}
