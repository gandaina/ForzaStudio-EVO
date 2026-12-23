using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace ForzaStudio
{
    // Pictures of the user's for the shop (RimPack): the logo of a part maker, from an image or with its name written out, and
    // the icon of a rim from an image. The images come through PictureCut. Sizes and formats are the game's (RimShop).
    // FM4's part makers (221 logos, 2026-12-16): 140 on an opaque white background, the others transparent (the car makes among
    // them); large 220 x 123 with the drawing about 0.66 wide, small 132 x 68 with 0.86.
    public static class MakerLogo
    {
        // size: an index of shop.Logos.
        internal static Bitmap Draw(RimShop shop, Image image, string name, int size, bool white)
        {
            Size area = shop.Logos[size];
            Bitmap bitmap = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppArgb);
            using (Graphics graphics = Graphics.FromImage(bitmap))
            {
                graphics.Clear(white ? Color.White : Color.Transparent);
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                float width = area.Width * shop.LogoWidths[size], height = area.Height * 0.8f;
                if (image != null)
                {
                    Fit(graphics, image, area, width, height);
                }
                else if (!string.IsNullOrEmpty(name))
                {
                    using (GraphicsPath path = new GraphicsPath())
                    using (FontFamily family = new FontFamily("Segoe UI"))
                    {
                        path.AddString(name, family, (int) (FontStyle.Bold | FontStyle.Italic), 100, PointF.Empty, StringFormat.GenericTypographic);
                        RectangleF box = path.GetBounds();
                        if (box.Width > 0 && box.Height > 0)
                        {
                            float scale = Math.Min(width / box.Width, height * 0.6f / box.Height);
                            using (Matrix matrix = new Matrix())
                            {
                                matrix.Translate(area.Width / 2f, area.Height / 2f);
                                matrix.Scale(scale, scale);
                                matrix.Translate(-(box.X + (box.Width / 2)), -(box.Y + (box.Height / 2)));
                                path.Transform(matrix);
                            }
                            graphics.FillPath(white ? Brushes.Black : Brushes.White, path);
                        }
                    }
                }
            }
            return bitmap;
        }

        // Every size the game has, as xds.
        internal static byte[][] Build(RimShop shop, Image image, string name, bool white)
        {
            byte[][] logos = new byte[shop.Logos.Length][];
            for (int i = 0; i < logos.Length; i++)
            {
                using (Bitmap bitmap = Draw(shop, image, name, i, white))
                {
                    logos[i] = shop.MakeLogo(bitmap);
                }
            }
            return logos;
        }

        // A rim's shop icon from an image, as large as the game draws its rims, on the game's background.
        internal static byte[] Icon(RimShop shop, Image image)
        {
            Size area = shop.Icon;
            using (Bitmap bitmap = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppArgb))
            {
                using (Graphics graphics = Graphics.FromImage(bitmap))
                {
                    graphics.Clear(Color.Transparent);
                    Fit(graphics, image, area, area.Width - 8, shop.RimPixels);
                }
                return shop.MakeIcon(RimShop.Pixels(bitmap));
            }
        }

        private static void Fit(Graphics graphics, Image image, Size area, float width, float height)
        {
            float scale = Math.Min(width / image.Width, height / image.Height);
            float w = image.Width * scale, h = image.Height * scale;
            PictureCut.Place(graphics, image, (area.Width - w) / 2, (area.Height - h) / 2, w, h);
        }
    }
}
