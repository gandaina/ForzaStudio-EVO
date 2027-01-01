namespace ForzaStudio
{
    using System;
    using System.Drawing;
    using System.Drawing.Drawing2D;
    using System.Drawing.Imaging;
    using System.IO;
    using System.Linq;
    using System.Runtime.InteropServices;

    // interior_emissive_LOD0.xds (Dan 2026-12-31: every port into FH must make it). The FH shaders cockpit_gauge_emissive and
    // cockpit_gauge_emissive_alpha light the gauges from a texture of their own (CockpitGaugeEmissiveSampler), which FM4, FM3 and FM2
    // do not have: there the interior atlas itself glows. Measured 2027-01-01: 157 FH1 and 213 FH2 car zips have it (all the drivable
    // cars but FH2's TOY_YarisS_08), always 512x512 DXT1 with its mipmaps, one per car. 74 cars are in FM4 and FH1, 69 of them with the same
    // interior_LOD0.xds byte for byte: where the emissive is lit its value is the atlas's own (medians 129 / 173 / 247 for an atlas of
    // 128-143 / 176-191 / 240-255), the dark faces behind the figures are black. The night tint (BMW red, Camaro green) is
    // the artists' choice and is in no FM4 file: the port keeps the atlas's colours, or gives the lit part the window's Night colour
    // (Choices.NightColour, Dan 2027-01-01): a colour, or the average one of an FH car's own emissive.
    public sealed partial class CarPortToFh
    {
        internal const string EmissiveName = "interior_emissive_LOD0.xds";
        private const int EmissiveSize = 512;
        private const double EmissiveOff = 56, EmissiveFull = 128;     // atlas brightness: black below, the atlas's colour above

        // Whether the zip changed.
        private bool AddEmissive(ForzaZip car)
        {
            Color? night = this.NightTint();
            ForzaZip.Entry own = car.Entries.FirstOrDefault(e => Eq(e.Name, EmissiveName));
            if (own != null)
            {
                if (night.HasValue)
                {
                    car.Replace(own, EmissiveFrom(car.Read(own), night, true));     // an FH car: what it lights, in the chosen colour
                }
                return night.HasValue;
            }
            ForzaZip.Entry atlas = car.Entries.FirstOrDefault(e => Eq(e.Name, "interior_LOD0.xds")) ?? car.Entries.FirstOrDefault(e => Eq(e.Name, "interior.xds"));
            car.Add(EmissiveName, EmissiveFrom(atlas == null ? null : car.Read(atlas), night, false));
            this.Line("car zip: {0} {1}", EmissiveName, atlas == null ? "black: the car has no interior atlas" : "made from " + atlas.Name + " (the figures " + (night.HasValue ? "in the chosen night colour" : "keep the atlas's colours") + ", the faces are off)");
            return true;
        }

        // The window's Night colour: "#RRGGBB", or an FH car's MediaName. Null: the source's own.
        private Color? NightTint()
        {
            string wanted = (this.Chosen == null) ? null : this.Chosen.NightColour;
            if (string.IsNullOrEmpty(wanted))
            {
                return null;
            }
            Color? tint = wanted.StartsWith("#", StringComparison.Ordinal) ? (Color?) ColorTranslator.FromHtml(wanted) : NightOf(Find(Media(this.TargetRoot, "cars"), wanted + ".zip"));
            this.Line(tint.HasValue ? "night colour: #{1:X2}{2:X2}{3:X2} ({0}, the window's choice)" : "WARNING night colour: {0} has no lit gauges of its own; the source's colours kept",
                wanted.StartsWith("#", StringComparison.Ordinal) ? "chosen" : wanted, tint.GetValueOrDefault().R, tint.GetValueOrDefault().G, tint.GetValueOrDefault().B);
            return tint;
        }

        // The average colour of what an FH car's emissive lights, at full strength; null: no zip, no emissive or nothing lit.
        internal static Color? NightOf(string zip)
        {
            ForzaZip car = (zip == null) ? null : new ForzaZip(zip);
            ForzaZip.Entry entry = (car == null) ? null : car.Entries.FirstOrDefault(e => Eq(e.Name, EmissiveName));
            if (entry == null)
            {
                return null;
            }
            byte[] pixels = new byte[EmissiveSize * EmissiveSize * 4];
            Read(car.Read(entry), pixels);
            double[] sum = new double[3];
            for (int i = 0; i < pixels.Length; i += 4)
            {
                if (Math.Max(pixels[i], Math.Max(pixels[i + 1], pixels[i + 2])) >= 90)
                {
                    for (int c = 0; c < 3; c++)
                    {
                        sum[c] += pixels[i + c];
                    }
                }
            }
            double most = sum.Max();
            return (most <= 0) ? null : (Color?) Color.FromArgb((int) Math.Round(sum[2] * 255 / most), (int) Math.Round(sum[1] * 255 / most), (int) Math.Round(sum[0] * 255 / most));
        }

        // atlas null: all black (nothing lit). tint: the lit part in that colour, as bright as it is; lit: the atlas is an emissive already.
        internal static byte[] EmissiveFrom(byte[] atlas, Color? tint, bool lit)
        {
            byte[] pixels = new byte[EmissiveSize * EmissiveSize * 4];
            using (Bitmap picture = new Bitmap(EmissiveSize, EmissiveSize, PixelFormat.Format32bppArgb))
            {
                if (atlas != null)
                {
                    Read(atlas, pixels);
                }
                for (int i = 0; i < pixels.Length; i += 4)
                {
                    double t = (Math.Max(pixels[i], Math.Max(pixels[i + 1], pixels[i + 2])) - EmissiveOff) / (EmissiveFull - EmissiveOff);
                    t = lit ? 1 : Math.Max(0, Math.Min(1, t));
                    t = t * t * (3 - 2 * t);
                    int bright = Math.Max(pixels[i], Math.Max(pixels[i + 1], pixels[i + 2]));
                    for (int c = 0; c < 3; c++)
                    {
                        double full = !tint.HasValue ? pixels[i + c] : bright * ((c == 0) ? tint.Value.B : (c == 1) ? tint.Value.G : tint.Value.R) / 255.0;
                        pixels[i + c] = (byte) Math.Round(full * t);
                    }
                    pixels[i + 3] = 255;
                }
                BitmapData data = picture.LockBits(new Rectangle(0, 0, EmissiveSize, EmissiveSize), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
                picture.UnlockBits(data);
                string folder = Path.Combine(Path.GetTempPath(), "ForzaStudio_emissive_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(folder);
                try
                {
                    string png = Path.Combine(folder, "emissive.png");
                    picture.Save(png, ImageFormat.Png);
                    XdsTexture made = XdsTexture.Create(EmissiveSize, EmissiveSize, DxtFormat.Dxt1, true, 10);
                    made.ImportImage(png, Path.Combine(Path.GetDirectoryName(typeof(CarPort).Assembly.Location), "texconv.exe"));
                    return made.ToBytes();
                }
                finally
                {
                    Directory.Delete(folder, true);
                }
            }
        }

        // The atlas's colours at 512x512, alpha left out first: most of the gauges have alpha 0 (the shine's mask, not a transparency).
        private static void Read(byte[] atlas, byte[] pixels)
        {
            XdsTexture texture = new XdsTexture(atlas);
            using (Bitmap level = texture.GetLevelBitmap(0))
            {
                byte[] own = new byte[level.Width * level.Height * 4];
                BitmapData data = level.LockBits(new Rectangle(0, 0, level.Width, level.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                for (int y = 0; y < level.Height; y++)
                {
                    Marshal.Copy(new IntPtr(data.Scan0.ToInt64() + (long) y * data.Stride), own, y * level.Width * 4, level.Width * 4);
                }
                level.UnlockBits(data);
                for (int i = 3; i < own.Length; i += 4)
                {
                    own[i] = 255;
                }
                if (level.Width == EmissiveSize && level.Height == EmissiveSize)
                {
                    Buffer.BlockCopy(own, 0, pixels, 0, own.Length);
                    return;
                }
                using (Bitmap opaque = new Bitmap(level.Width, level.Height, PixelFormat.Format32bppArgb))
                using (Bitmap scaled = new Bitmap(EmissiveSize, EmissiveSize, PixelFormat.Format32bppArgb))
                {
                    data = opaque.LockBits(new Rectangle(0, 0, opaque.Width, opaque.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                    Marshal.Copy(own, 0, data.Scan0, own.Length);
                    opaque.UnlockBits(data);
                    using (Graphics graphics = Graphics.FromImage(scaled))
                    {
                        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        graphics.DrawImage(opaque, new Rectangle(0, 0, EmissiveSize, EmissiveSize));
                    }
                    data = scaled.LockBits(new Rectangle(0, 0, EmissiveSize, EmissiveSize), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                    Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
                    scaled.UnlockBits(data);
                }
            }
        }
    }
}
