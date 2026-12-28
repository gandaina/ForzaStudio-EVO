namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Drawing.Drawing2D;
    using System.Drawing.Imaging;
    using System.IO;
    using System.Reflection;
    using System.Runtime.InteropServices;

    // Add Haltech Display (PART tab, user 2026-12-25): the files of the page (this file and HaltechDash.Page.cs); the screen in
    // the cockpit is HaltechScreen.cs. The pictures are tools\HaltechDash\png, inside the program; the rev scale of the
    // background is drawn again when it is not the drawn one (0-9000, red from 7000), as tools\HaltechDash\draw.py draws it.
    internal sealed partial class HaltechDash
    {
        public const string DonorCar = "CHE_55_FLM09_10";
        public const int MinScale = 4000, MaxScale = 16000;
        private const string Resource = "HaltechDash.", Background = "srz98_background", RevScale = "srz98_bar";
        private const int DrawnMax = 9000, DrawnRed = 7000;

        public byte[] Fbf, Bgf, Bsg;
        private readonly int red;
        private readonly HaltechSkin skin;

        // max: end of the scale, whole thousands; red: start of the red zone, below it.
        // own: the car's own dash, to go on the same page (HaltechDash.Own.cs); null: the Haltech page alone.
        public HaltechDash(ForzaZip donor, string car, int max, int red, HaltechSkin skin, HaltechOwn own)
        {
            this.own = own;
            if (max < MinScale || max > MaxScale || max % 1000 != 0 || red <= 0 || red >= max)
            {
                throw new ArgumentException("The rev scale must end on a whole thousand from 4000 to 16000, with the red zone below its end.");
            }
            this.Car = car.ToUpperInvariant();
            this.Max = max;
            this.TMax = 4600f / max;
            this.red = red;
            this.skin = skin;
            if (skin.Motec)
            {
                this.BuildMotec(donor);
            }
            else if (skin.Page != HaltechSkin.Look.Usual)
            {
                this.BuildRace(donor);
            }
            else
            {
                this.Build(donor);
            }
            if (own != null)
            {
                this.Join();
            }
        }

        // Scale and red zone to start from, for the rpm at which the car's red zone starts (Data_Car.SimRedlineAngVel): room for
        // the camshafts of the shop. The Supra RZ (6800) gets the 9000 / 7000 seen in game.
        public static void Suggest(double redline, out int max, out int red)
        {
            red = (int) Math.Round(redline / 500) * 500;
            max = (int) Math.Ceiling(redline * 1.25 / 1000) * 1000;
            max = Math.Max(MinScale, Math.Min(MaxScale, max));
            red = Math.Max(1000, Math.Min(max - 500, red));
        }

        // The end of the rev scale of a car's page, when it is a Haltech one (a new skin keeps it); 0: not one.
        public static int ScaleOf(byte[] page)
        {
            AnarkBgf file = AnarkBgf.Read(page);
            AnarkBgf.Property scale = (file.Elements.Count < 2) ? null : file.Elements[1].Properties.Find(delegate(AnarkBgf.Property p) { return p.Name != null && p.Name.StartsWith("LONG_MAX_TACH", StringComparison.Ordinal); });
            int value = (scale == null) ? 0 : (int) scale.Value;
            return (value >= MinScale && value <= MaxScale && value % 1000 == 0) ? value : 0;
        }

        #region Files

        // Every file of the digitalgauge folder, by name.
        public Dictionary<string, byte[]> Files(string texconv)
        {
            Dictionary<string, byte[]> files = new Dictionary<string, byte[]>();
            string stem = "dash_" + this.Car.ToLowerInvariant();
            files[stem + ".fbf"] = this.Fbf;
            files[stem + ".bgf"] = this.Bgf;
            files[stem + ".bsg"] = this.Bsg;
            string folder = Path.Combine(Path.GetTempPath(), "ForzaStudio_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                foreach (string name in PictureNames())
                {
                    string png = Path.Combine(folder, name + ".png");
                    using (Bitmap picture = this.PictureOf(name))
                    {
                        picture.Save(png, ImageFormat.Png);
                        XdsTexture texture = XdsTexture.Create(picture.Width, picture.Height, DxtFormat.Dxt5, true, 1);
                        texture.ImportImage(png, texconv);
                        files[name + ".xds"] = texture.ToBytes();
                    }
                }
            }
            finally
            {
                Directory.Delete(folder, true);
            }
            return files;
        }

        private List<string> PictureNames()
        {
            List<string> names = new List<string>();
            foreach (string name in Assembly.GetExecutingAssembly().GetManifestResourceNames())
            {
                if (name.StartsWith(Resource, StringComparison.Ordinal) && name.EndsWith(".png", StringComparison.Ordinal))
                {
                    names.Add(name.Substring(Resource.Length, name.Length - Resource.Length - 4));
                }
            }
            if (this.skin.Motec || this.skin.Page != HaltechSkin.Look.Usual)
            {
                names.RemoveAll(delegate(string n) { return n == "srz98_needle" || n == "srz98_segments" || n == "srz98_databox"; });
                if (this.skin.Motec || this.skin.Page == HaltechSkin.Look.Boxes)
                {
                    names.Add(RevScale);
                }
            }
            names.RemoveAll(delegate(string n) { return n.StartsWith("srz98_light_", StringComparison.Ordinal); });
            for (int k = 0; k < this.LightSteps; k++)
            {
                names.Add("srz98_" + LightName(k, true));
                names.Add("srz98_" + LightName(k, false));
            }
            names.Sort(StringComparer.Ordinal);
            return names;
        }

        private static Bitmap Stored(string name)
        {
            Bitmap copy;
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(Resource + name + ".png"))
            {
                if (stream == null)
                {
                    return null;
                }
                using (Bitmap picture = new Bitmap(stream))
                {
                    copy = picture.Clone(new Rectangle(0, 0, picture.Width, picture.Height), PixelFormat.Format32bppArgb);
                }
            }
            return copy;
        }

        // The picture as this page uses it.
        private Bitmap PictureOf(string name)
        {
            byte[] file;
            if (this.own != null && this.own.Pictures.TryGetValue(name + ".xds", out file))
            {
                return new XdsTexture(file).GetLevelBitmap(0);
            }
            Bitmap picture = this.Drawn(name);
            return (this.own != null && picture != null && (name == Background || name == "srz98_shift")) ? Cut(picture) : picture;
        }

        private Bitmap Drawn(string name)
        {
            if (this.skin.Motec && name == Background)
            {
                return this.MotecPage();
            }
            if (this.skin.Motec && name == RevScale)
            {
                return this.MotecScale();
            }
            if (this.skin.Page != HaltechSkin.Look.Usual)
            {
                Bitmap race = this.RacePicture(name);
                if (race != null)
                {
                    return race;
                }
            }
            bool light = name.StartsWith("srz98_light_", StringComparison.Ordinal);
            Bitmap copy = Stored(light ? "srz98_light_green" + (name.EndsWith("_on", StringComparison.Ordinal) ? "_on" : "_off") : name);
            if (copy == null)
            {
                return null;
            }
            if (!this.skin.IsOriginal || light)
            {
                int[] pixels = Pixels(copy);
                this.skin.Paint(name, pixels, copy.Width);
                BitmapData data = copy.LockBits(new Rectangle(0, 0, copy.Width, copy.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
                copy.UnlockBits(data);
            }
            if (name == Background && (this.Max != DrawnMax || this.red != DrawnRed || !this.skin.IsOriginal))
            {
                this.DrawScale(copy);
            }
            return copy;
        }

        // The row of lights is the same from both ends to its middle: with 15 of them 8 colours, 8 steps.
        private int LightSteps
        {
            get { return (this.lights + 1) / 2; }
        }

        private int LightStep(int light)
        {
            return Math.Min(light, this.lights - 1 - light);
        }

        private string LightName(int light, bool on)
        {
            return "light_" + LightStep(light).ToString(System.Globalization.CultureInfo.InvariantCulture) + (on ? "_on" : "_off");
        }

        // A small white square in a corner over the lights, where the display shows nothing: the signs on its keys are drawn with it.
        private void WhiteSpot()
        {
            AnarkDash.Node spot = Dup(NodeAt("Background.Static_Graphics.Base"), "White_Spot");
            Flat(spot, Color.White, 12, 12);
            Pos(spot, HaltechScreen.WhiteX, HaltechScreen.WhiteY, -2);
        }

        #endregion

        #region The rev scale (draw.py)

        private const int Q = 4;                    // drawn 4 times larger, then averaged
        private const float S = 64f / 15f;          // pixels of the large drawing per unit of the 800 x 480 screen
        private const float Outer = 208, Inner = 136, Line = 125;

        // A grey of the drawing as the skin has it.
        private Color Grey(int v, int blue)
        {
            return this.skin.IsOriginal ? Color.FromArgb(v, v, blue) : this.skin.Grey(v, 0.5);
        }

        // Degrees clockwise from the right: 0 rpm at the bottom, the end of the scale at the right.
        private float AngleOf(float rpm)
        {
            return 90 + (270 * rpm / this.Max);
        }

        private void DrawScale(Bitmap picture)
        {
            const int Half = 226;                   // pixels of the picture around the middle of the dial (512, 256)
            const int Side = Half * 2;
            int[] large;
            using (Bitmap work = new Bitmap(Side * Q, Side * Q, PixelFormat.Format32bppArgb))
            {
                this.DrawDial(work, Half * Q);
                large = Pixels(work);
            }
            int[] now = Pixels(picture);
            for (int y = 0; y < Side; y++)
            {
                for (int x = 0; x < Side; x++)
                {
                    float ux = (x + 0.5f - Half) * Q / S, uy = (y + 0.5f - Half) * Q / S;       // units from the middle
                    double radius = Math.Sqrt((ux * ux) + (uy * uy));
                    bool ring = radius > Inner - 1 && radius < Outer + 1.5, line = radius > Line - 5 && radius < Line + 1.5;
                    if ((!ring && !line) || (ux > 6 && uy > 8))
                    {
                        continue;       // the rest of the picture stays, and so does the data box in the free quarter
                    }
                    int r = 0, g = 0, b = 0;
                    for (int k = 0; k < Q * Q; k++)
                    {
                        int p = large[(((y * Q) + (k / Q)) * Side * Q) + (x * Q) + (k % Q)];
                        r += (p >> 16) & 255;
                        g += (p >> 8) & 255;
                        b += p & 255;
                    }
                    now[((y + 256 - Half) * picture.Width) + x + 512 - Half] = (255 << 24) | (Lift(r) << 16) | (Lift(g) << 8) | Lift(b);
                }
            }
            BitmapData data = picture.LockBits(new Rectangle(0, 0, picture.Width, picture.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            Marshal.Copy(now, 0, data.Scan0, now.Length);
            picture.UnlockBits(data);
        }

        // The game darkens the page: every colour is made lighter by as much.
        private static int Lift(int sum)
        {
            return (int) Math.Round(255 * Math.Pow(Math.Round(sum / (double) (Q * Q)) / 255, 1 / 1.6));
        }

        private void DrawDial(Bitmap work, float middle)
        {
            Func<float, float, PointF> at = delegate(float radius, float degrees)
            {
                double a = degrees * Math.PI / 180;
                return new PointF(middle + (float) (radius * S * Math.Cos(a)), middle + (float) (radius * S * Math.Sin(a)));
            };
            Func<float, RectangleF> circle = delegate(float radius) { return new RectangleF(middle - (radius * S), middle - (radius * S), 2 * radius * S, 2 * radius * S); };
            float redAt = this.AngleOf(this.red), end = this.AngleOf(this.Max);
            using (Graphics g = Graphics.FromImage(work))
            {
                g.Clear(this.Grey(6, 7));
                using (Brush yellow = new SolidBrush(this.skin.Dial))
                using (Brush zone = new SolidBrush(this.skin.Zone))
                {
                    g.FillPie(yellow, Rectangle.Round(circle(Outer)), 90, redAt - 90);
                    g.FillPie(zone, Rectangle.Round(circle(Outer)), redAt, end - redAt);
                }
            }
            // the ring's light: 226, 255, 236 of 255 from the top of the picture to 0.4 and to its bottom
            int[] pixels = Pixels(work);
            for (int y = 0; y < work.Height; y++)
            {
                float t = (y - middle + (240 * S)) / (480 * S);
                float light = ((t < 0.4f) ? 226 + (29 * Math.Max(0, t) / 0.4f) : 255 - (19 * Math.Min(1, (t - 0.4f) / 0.6f))) / 255;
                for (int x = y * work.Width; x < (y + 1) * work.Width; x++)
                {
                    int p = pixels[x];
                    pixels[x] = (255 << 24) | ((int) (((p >> 16) & 255) * light) << 16) | ((int) (((p >> 8) & 255) * light) << 8) | (int) ((p & 255) * light);
                }
            }
            BitmapData data = work.LockBits(new Rectangle(0, 0, work.Width, work.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
            work.UnlockBits(data);

            float space = 9000f / this.Max;         // the drawn scale has a thousand every 30 degrees
            float narrow = Math.Min(1, space);
            using (Graphics g = Graphics.FromImage(work))
            using (Brush ink = new SolidBrush(this.skin.Ink))
            using (Pen thin = new Pen(this.skin.Ink, 1.3f * S))
            using (Pen thick = new Pen(this.skin.Ink, 2.6f * S))
            using (Pen rim = new Pen(this.skin.Ink, 2 * S))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                if (this.skin.Blocks)
                {
                    using (Pen gap = new Pen(this.Grey(6, 7), 3.2f * S))
                    {
                        for (int k = 0; k <= this.Max / 200; k++)
                        {
                            g.DrawLine(gap, at(Inner - 2, this.AngleOf(k * 200)), at(Outer + 2, this.AngleOf(k * 200)));
                        }
                    }
                    using (Brush inside = new SolidBrush(this.Grey(12, 13)))     // the numbers on an even ground inside the blocks
                    {
                        g.FillEllipse(inside, circle(181));
                    }
                }
                for (int k = 0; k <= (this.skin.Blocks ? -1 : this.Max / 100); k++)
                {
                    float a = this.AngleOf(k * 100);
                    if (k % 10 == 0)
                    {
                        g.FillPolygon(ink, new PointF[] { at(Outer + 1, a - (2.6f * narrow)), at(Outer + 1, a + (2.6f * narrow)), at(Outer - 19, a) });
                    }
                    else
                    {
                        g.DrawLine((k % 5 == 0) ? thick : thin, at(Outer, a), at(Outer - ((k % 5 == 0) ? 13 : 6), a));
                    }
                }
                g.DrawArc(rim, circle(Outer), 90, 270);
                using (Brush zoneInk = new SolidBrush(this.skin.ZoneInk))
                using (FontFamily family = Family())
                using (Font font = new Font(family, 47 * S * Math.Min(1, 0.3f + (0.7f * narrow)), FontStyle.Regular, GraphicsUnit.Pixel))
                using (StringFormat centred = new StringFormat(StringFormat.GenericTypographic))
                {
                    centred.Alignment = centred.LineAlignment = StringAlignment.Center;
                    for (int k = 0; k <= this.Max / 1000; k++)
                    {
                        // the first and the last number inside the ring, the one at the red zone clear of its edge
                        float off = ((k == 0) ? 9 : (k == this.Max / 1000) ? -9 : (k * 1000 == this.red) ? 6 : 0) * narrow;
                        g.DrawString(k.ToString(System.Globalization.CultureInfo.InvariantCulture), font, (k * 1000 >= this.red) ? zoneInk : ink, at(this.skin.Blocks ? 160 : 165, this.AngleOf(k * 1000) + off), centred);
                    }
                }
            }
            // the disc inside the ring, then the thin line that follows it
            using (Graphics g = Graphics.FromImage(work))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (Brush black = new SolidBrush(this.Grey(6, 7)))
                {
                    g.FillEllipse(black, circle(Inner));
                }
                using (LinearGradientBrush disc = new LinearGradientBrush(new RectangleF(0, middle - (240 * S), 1, 480 * S), Color.Black, Color.Black, 90f))
                {
                    ColorBlend blend = new ColorBlend(5);
                    blend.Positions = new float[] { 0, 0.3f, 0.5f, 0.75f, 1 };
                    blend.Colors = Array.ConvertAll(new int[] { 14, 30, 20, 10, 8 }, delegate(int v) { return this.Grey(v, v + 2); });
                    disc.InterpolationColors = blend;
                    g.FillEllipse(disc, circle(Inner - 4));
                }
                using (Pen yellow = new Pen(this.skin.Accent, 3.4f * S))
                using (Pen zone = new Pen(this.skin.Zone, 3.4f * S))
                {
                    g.DrawArc(yellow, circle(Line - 1.7f), 90, redAt - 90);
                    g.DrawArc(zone, circle(Line - 1.7f), redAt, end - redAt);
                }
            }
        }

        private static FontFamily Family()
        {
            foreach (string name in new string[] { "Bahnschrift SemiBold SemiConden", "Bahnschrift SemiCondensed", "Bahnschrift", "Arial Narrow" })
            {
                try
                {
                    return new FontFamily(name);
                }
                catch (ArgumentException)
                {
                    // not in this Windows: the next one
                }
            }
            return new FontFamily(System.Drawing.Text.GenericFontFamilies.SansSerif);
        }

        private static int[] Pixels(Bitmap picture)
        {
            BitmapData data = picture.LockBits(new Rectangle(0, 0, picture.Width, picture.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            int[] pixels = new int[picture.Width * picture.Height];
            Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
            picture.UnlockBits(data);
            return pixels;
        }

        #endregion

        #region Preview

        // The page about as the game shows it, at 0.6 of the scale (tools\HaltechDash\render.cs).
        public Bitmap Preview()
        {
            AnarkBgf page = AnarkBgf.Read(this.Bgf);
            AnarkDash dash = new AnarkDash(AnarkFbf.Read(this.Fbf), page, AnarkBsg.Read(this.Bsg));
            foreach (AnarkDash.Node node in dash.Nodes)
            {
                if (node.Element.Type != AnarkBgf.ElementType.Component)
                {
                    continue;
                }
                bool lamp = node.Name == "METER_ABS" || node.Name == "METER_TCS" || node.Name == "METER_STM";
                foreach (AnarkBgf.Slide slide in page.SlidesOf(node.Index))
                {
                    if (slide.Label == (lamp ? "OFF" : "PROGRESS"))
                    {
                        Play(page, slide, (node.Name == "METER_BOOST") ? 0.58f : (node.Name == "METER_FUEL" || node.Name == "Gauge_Fuel") ? 0.62f : (node.Name == "METER_GEAR") ? 3f / (HighGear - LowGear) : 0.6f);
                    }
                }
            }
            foreach (AnarkDash.Node node in dash.Nodes)
            {
                // the game turns the other way round, and draws text 4/3 of its size and lower
                AnarkBgf.Property turn = node.Element.Find("rotation.z");
                if (turn != null)
                {
                    turn.Float = -turn.Float;
                }
                if (node.Base != null)
                {
                    node.Base.Values[5] = -node.Base.Values[5];
                }
                if (node.Record != null && node.Record.Type == AnarkFbf.RecordType.Text)
                {
                    AnarkBgf.Property size = node.Element.Find("size"), y = node.Element.Find("position.y");
                    float down = (0.73f * size.Float) - 31;
                    size.Float = size.Float * 4 / 3;
                    if (y != null)
                    {
                        y.Float -= down;
                    }
                    if (node.Base != null)
                    {
                        node.Base.Values[1] -= down;
                    }
                }
            }
            dash.Update();
            using (AnarkDashCanvas canvas = new AnarkDashCanvas())
            {
                canvas.SetDash(dash, delegate(string path) { return this.PictureOf(Path.GetFileNameWithoutExtension(path.Replace('/', '\\')).ToLowerInvariant()); });
                Bitmap drawn = canvas.RenderPage();
                canvas.SetDash(null, null);         // drops the pictures
                int[] pixels = Pixels(drawn);
                int[] dark = new int[256];
                for (int v = 0; v < 256; v++)
                {
                    dark[v] = (int) Math.Round(255 * Math.Pow(v / 255.0, 1.6));
                }
                for (int i = 0; i < pixels.Length; i++)
                {
                    int p = pixels[i];
                    pixels[i] = (255 << 24) | (dark[(p >> 16) & 255] << 16) | (dark[(p >> 8) & 255] << 8) | dark[p & 255];
                }
                BitmapData data = drawn.LockBits(new Rectangle(0, 0, drawn.Width, drawn.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
                drawn.UnlockBits(data);
                return drawn;
            }
        }

        // The slide at a part (0..1) of its length: its fixed values, then its tracks.
        private static void Play(AnarkBgf page, AnarkBgf.Slide slide, float part)
        {
            foreach (AnarkBgf.SlideEntry entry in slide.Entries)
            {
                AnarkBgf.Element element = page.Elements[(int) entry.Index];
                foreach (uint[] item in entry.Items)
                {
                    SetValue(element, item[0], item[1]);
                }
                foreach (uint reference in entry.Refs)
                {
                    if ((reference >> 24) == 0)
                    {
                        AnarkBgf.Track track = page.AnimationTracks[(int) (reference & 0xFFFF)];
                        SetValue(element, track.Hash, Bits(ValueAt(track, part * slide.Duration)));
                    }
                }
            }
        }

        private static void SetValue(AnarkBgf.Element element, uint hash, uint value)
        {
            foreach (AnarkBgf.Property property in element.Properties)
            {
                if (property.NameHash == (hash & 0x07FFFFFF))
                {
                    property.Value = value;
                    return;
                }
            }
            element.Properties.Add(new AnarkBgf.Property { Hash = (hash & 0x07FFFFFF) | (3u << 27), Value = value });
        }

        private static float ValueAt(AnarkBgf.Track track, float time)
        {
            Func<int, float> f = delegate(int i) { return BitConverter.ToSingle(BitConverter.GetBytes(track.Keys[i]), 0); };
            if (time <= track.Keys[0])
            {
                return f(1);
            }
            for (int i = 0; i + 1 < track.KeyCount; i++)
            {
                float a = track.Keys[i * 6], b = track.Keys[(i * 6) + 6];
                if (time <= b)
                {
                    float u = (b > a) ? (time - a) / (b - a) : 1, w = 1 - u;
                    return (w * w * w * f((i * 6) + 1)) + (3 * w * w * u * f((i * 6) + 3)) + (3 * w * u * u * f((i * 6) + 5)) + (u * u * u * f((i * 6) + 7));
                }
            }
            return f(((track.KeyCount - 1) * 6) + 1);
        }

        #endregion
    }
}
