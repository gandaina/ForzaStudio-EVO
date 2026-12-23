using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;

namespace ForzaStudio
{
    // The pictures of a rim made in the app (RimModel): the placeholder's, the user's, and the four flat ones the game shows while
    // the wheel turns.
    internal static class RimPictures
    {
        private const int Flat = 256;               // wheel0 to wheel3.xds, as every rim of the games
        private const int Side = 1024;              // the placeholder: 3 x 3 round pictures, one per LOD, a plain one last

        #region The placeholder

        private static readonly System.Drawing.Color[] Colours =
        {
            System.Drawing.Color.FromArgb(214, 40, 40), System.Drawing.Color.FromArgb(240, 120, 20), System.Drawing.Color.FromArgb(225, 180, 0),
            System.Drawing.Color.FromArgb(50, 160, 70), System.Drawing.Color.FromArgb(30, 120, 210), System.Drawing.Color.FromArgb(140, 70, 190),
        };

        // Middle and radius of a LOD's picture, as OBJ UVs (v from the bottom).
        public static Vector3 Tile(int lod)
        {
            return new Vector3(((lod % 3) + 0.5f) / 3, 1 - (((lod / 3) + 0.5f) / 3), 0.5f / 3 * 0.98f);
        }

        public static Vector2 PlainTile
        {
            get { return new Vector2(Tile(8).X, Tile(8).Y); }
        }

        public static Bitmap Placeholder()
        {
            Bitmap bitmap = new Bitmap(Side, Side, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bitmap))
            {
                g.Clear(System.Drawing.Color.FromArgb(70, 70, 74));
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                for (int lod = 0; lod < Colours.Length; lod++)
                {
                    Vector3 tile = Tile(lod);
                    g.ResetTransform();
                    g.TranslateTransform(tile.X * Side, (1 - tile.Y) * Side);
                    Draw(g, tile.Z * Side, lod);
                }
            }
            return bitmap;
        }

        private static void Draw(Graphics g, float r, int lod)
        {
            using (Brush colour = new SolidBrush(Colours[lod]))
            using (Brush dark = new SolidBrush(System.Drawing.Color.FromArgb(38, 38, 42)))
            using (Pen line = new Pen(System.Drawing.Color.White, r * 0.02f))
            using (Pen dashes = new Pen(System.Drawing.Color.FromArgb(120, 255, 255, 255), r * 0.012f))
            using (Font big = new Font("Segoe UI", r * 0.34f, FontStyle.Bold, GraphicsUnit.Pixel))
            using (Font text = new Font("Segoe UI", r * 0.155f, FontStyle.Bold, GraphicsUnit.Pixel))
            using (StringFormat middle = new StringFormat())
            {
                middle.Alignment = middle.LineAlignment = StringAlignment.Center;
                g.FillEllipse(colour, -r * 1.02f, -r * 1.02f, r * 2.04f, r * 2.04f);
                dashes.DashStyle = DashStyle.Dash;
                for (int i = 0; i < 5; i++)
                {
                    // where the spokes will be
                    GraphicsState state = g.Save();
                    g.RotateTransform((i * 72) + 36);
                    g.DrawLine(dashes, -r * 0.09f, -r * 0.42f, -r * 0.05f, -r * 0.66f);
                    g.DrawLine(dashes, r * 0.09f, -r * 0.42f, r * 0.05f, -r * 0.66f);
                    g.Restore(state);
                }
                g.DrawEllipse(line, -r * 0.94f, -r * 0.94f, r * 1.88f, r * 1.88f);
                g.FillEllipse(dark, -r * 0.40f, -r * 0.40f, r * 0.80f, r * 0.80f);
                g.DrawEllipse(line, -r * 0.40f, -r * 0.40f, r * 0.80f, r * 0.80f);
                g.DrawString("LOD", text, Brushes.White, new RectangleF(-r * 0.4f, -r * 0.35f, r * 0.8f, r * 0.24f), middle);
                g.DrawString(lod.ToString(CultureInfo.InvariantCulture), big, Brushes.White, new RectangleF(-r * 0.4f, -r * 0.18f, r * 0.8f, r * 0.50f), middle);
                Around(g, "IMPORT YOUR RIM HERE", text, r * 0.79f, true);
                Around(g, "3D MODEL WANTED :)", text, r * 0.79f, false);
            }
        }

        // A line of text on a circle, over the middle or under it.
        private static void Around(Graphics g, string text, Font font, float radius, bool over)
        {
            List<float> widths = new List<float>();
            float whole = 0;
            foreach (char c in text)
            {
                float width = (c == ' ') ? font.Size * 0.32f : g.MeasureString(c.ToString(), font, 1000, StringFormat.GenericTypographic).Width + (font.Size * 0.05f);
                widths.Add(width);
                whole += width;
            }
            float at = -whole / 2;
            for (int i = 0; i < text.Length; i++)
            {
                float angle = (at + (widths[i] / 2)) / radius * 180f / (float) Math.PI;
                at += widths[i];
                GraphicsState state = g.Save();
                g.RotateTransform(over ? angle : -angle);
                g.TranslateTransform(0, over ? -radius : radius);
                g.DrawString(text[i].ToString(), font, Brushes.White, -widths[i] / 2, -font.Size * 0.66f, StringFormat.GenericTypographic);
                g.Restore(state);
            }
        }

        #endregion

        #region The user's picture

        // The file's image as a texture: sides that are powers of two, as the game's. painted: the rim takes the paint of the game
        // (alpha 0), else the picture is seen as it is.
        public static byte[] Wheel(RimShop shop, Bitmap image, bool painted)
        {
            int most = (shop.Game == ForzaGame.Motorsport2) ? 512 : 1024;
            int w = Power(image.Width, most), h = Power(image.Height, most);
            using (Bitmap sized = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(sized))
                using (System.Drawing.Imaging.ImageAttributes edge = new System.Drawing.Imaging.ImageAttributes())
                {
                    edge.SetWrapMode(WrapMode.TileFlipXY);
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.DrawImage(image, new System.Drawing.Rectangle(0, 0, w, h), 0, 0, image.Width, image.Height, GraphicsUnit.Pixel, edge);
                }
                byte[] pixels = RimShop.Pixels(sized);
                for (int i = 3; i < pixels.Length; i += 4)
                {
                    pixels[i] = (byte) (painted ? 0 : 255);
                }
                return shop.MakeTexture(pixels, w, h);
            }
        }

        private static int Power(int size, int most)
        {
            int power = 64;
            while (power < most && power * 1.5 <= size)
            {
                power *= 2;
            }
            return power;
        }

        public static Bitmap Plain(System.Drawing.Color colour)
        {
            Bitmap bitmap = new Bitmap(64, 64, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bitmap))
            {
                g.Clear(colour);
            }
            return bitmap;
        }

        // The place of the picture that is plainest and nearest to a dark metal, for the rim's inside (OBJ UV).
        public static Vector2 Spot(Bitmap image)
        {
            const int n = 32;
            using (Bitmap small = new Bitmap(n, n, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(small))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                    g.DrawImage(image, 0, 0, n, n);
                }
                byte[] p = RimShop.Pixels(small);
                double best = double.MaxValue;
                Vector2 spot = new Vector2(0.5f, 0.5f);
                for (int y = 1; y < n - 1; y++)
                {
                    for (int x = 1; x < n - 1; x++)
                    {
                        double rough = 0, far = 0;
                        for (int c = 0; c < 3; c++)
                        {
                            int mid = p[(((y * n) + x) * 4) + c];
                            far += Math.Abs(mid - 80);
                            for (int d = 0; d < 9; d++)
                            {
                                rough += Math.Abs(p[((((y + (d / 3) - 1) * n) + x + (d % 3) - 1) * 4) + c] - mid);
                            }
                        }
                        if (far + rough < best)
                        {
                            best = far + rough;
                            spot = new Vector2((x + 0.5f) / n, 1 - ((y + 0.5f) / n));
                        }
                    }
                }
                return spot;
            }
        }

        #endregion

        #region The turning wheel

        // wheel0 to wheel3.xds from the rim seen from the front (BGRA, straight alpha, Flat x Flat): still, then turned over a wider and
        // wider angle while the picture is taken, the last one all the way round.
        public static Dictionary<string, byte[]> Turning(RimShop shop, byte[] front)
        {
            double[] turns = { 0, 24, 60, 360 };
            Dictionary<string, byte[]> files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            for (int speed = 0; speed < turns.Length; speed++)
            {
                files["wheel" + speed + ".xds"] = shop.MakeTexture(Turned(front, turns[speed]), Flat, Flat);
            }
            return files;
        }

        private static byte[] Turned(byte[] from, double degrees)
        {
            int steps = (degrees == 0) ? 1 : Math.Min(120, (int) (degrees * 1.5));
            double[] cos = new double[steps], sin = new double[steps];
            for (int i = 0; i < steps; i++)
            {
                double angle = (steps == 1) ? 0 : ((i / (double) (steps - 1)) - 0.5) * degrees * Math.PI / 180;
                cos[i] = Math.Cos(angle);
                sin[i] = Math.Sin(angle);
            }
            byte[] made = new byte[from.Length];
            const double middle = (Flat - 1) / 2.0;
            System.Threading.Tasks.Parallel.For(0, Flat, delegate(int y)
            {
                double[] sum = new double[4];
                for (int x = 0; x < Flat; x++)
                {
                    Array.Clear(sum, 0, 4);
                    double dx = x - middle, dy = y - middle;
                    for (int i = 0; i < steps; i++)
                    {
                        int sx = (int) Math.Round(middle + (dx * cos[i]) - (dy * sin[i])), sy = (int) Math.Round(middle + (dx * sin[i]) + (dy * cos[i]));
                        if (sx < 0 || sy < 0 || sx >= Flat || sy >= Flat)
                        {
                            continue;
                        }
                        int o = ((sy * Flat) + sx) * 4;
                        double a = from[o + 3];
                        sum[0] += from[o] * a;
                        sum[1] += from[o + 1] * a;
                        sum[2] += from[o + 2] * a;
                        sum[3] += a;
                    }
                    int at = ((y * Flat) + x) * 4;
                    for (int c = 0; c < 3 && sum[3] > 0; c++)
                    {
                        made[at + c] = (byte) Math.Min(255, sum[c] / sum[3]);
                    }
                    made[at + 3] = (byte) Math.Min(255, sum[3] / steps);
                }
            });
            return made;
        }

        // The size RimIconGpu and RimIcon draw the front at.
        public static Size FrontSize
        {
            get { return new Size(Flat, Flat); }
        }

        #endregion
    }
}
