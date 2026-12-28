namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Drawing.Drawing2D;
    using System.Linq;
    using N = ForzaStudio.AnarkDash.Node;

    // Three more pages of the display (user 2026-12-26): the half moon LCD that many race cars of the game have (Viper GTS-R, CCGT,
    // Zonda GR) with its background to choose, the TFT with orange boxes and the KFC one, both after photos of the user. Same
    // donor, channels and helpers as the other two pages; the pictures are drawn here, no logo or picture of theirs is copied.

    // The half moon, in page units (origin in the middle, y up): for the page and for the display's body (HaltechScreen).
    internal static class HaltechMoon
    {
        public const float Bottom = -359.3f, Half = 532.5f;         // as the Haltech page: the display shows as wide a piece
        public const int Lights = 10;

        // the left half of the edge, from the lower corner to the top
        private static readonly PointF[] Points =
        {
            new PointF(-532.5f, -172), new PointF(-507, -100), new PointF(-468, -42), new PointF(-386, 33), new PointF(-255, 97), new PointF(-124, 121), new PointF(0, 126),
        };

        private static readonly PointF[] Edge = Smooth();

        // A point more between each two.
        private static PointF[] Smooth()
        {
            PointF[] all = new PointF[(Points.Length * 2) - 1];
            for (int i = 0; i < all.Length; i++)
            {
                all[i] = HaltechDash.Along(Points, i / (float) (all.Length - 1));
            }
            return all;
        }

        // The whole edge, clockwise from the lower left corner, moved outwards: by side at the sides, by top at the top.
        public static List<PointF> Outline(float side, float top)
        {
            List<PointF> left = new List<PointF>();
            for (int i = 0; i < Edge.Length; i++)
            {
                left.Add(Out(i, side, top));
            }
            List<PointF> all = new List<PointF> { new PointF(-Half - side, Bottom - side) };
            all.AddRange(left);
            for (int i = Edge.Length - 2; i >= 0; i--)
            {
                all.Add(new PointF(-left[i].X, left[i].Y));
            }
            all.Add(new PointF(Half + side, Bottom - side));
            return all;
        }

        private static PointF Out(int i, float side, float top)
        {
            PointF a = Edge[Math.Max(0, i - 1)], b = (i + 1 < Edge.Length) ? Edge[i + 1] : new PointF(-Edge[i - 1].X, Edge[i - 1].Y);
            double dx = b.X - a.X, dy = b.Y - a.Y, length = Math.Sqrt((dx * dx) + (dy * dy));
            double nx = -dy / length, ny = dx / length, by = side + ((top - side) * ny);
            return (i == 0) ? new PointF(Edge[0].X - side, Edge[0].Y) : new PointF((float) (Edge[i].X + (nx * by)), (float) (Edge[i].Y + (ny * by)));
        }

        // The middle of a light, 0 to 9 from the left: over the edge.
        public static PointF Light(int k)
        {
            float x = new float[] { 331, 275, 216, 155, 94 }[Math.Min(k, 9 - k)];
            int i = Array.FindLastIndex(Edge, delegate(PointF p) { return p.X <= -x; });
            float t = (-x - Edge[i].X) / (Edge[i + 1].X - Edge[i].X), y = Edge[i].Y + (t * (Edge[i + 1].Y - Edge[i].Y));
            double dx = Edge[i + 1].X - Edge[i].X, dy = Edge[i + 1].Y - Edge[i].Y, length = Math.Sqrt((dx * dx) + (dy * dy));
            float px = -x - (float) (dy / length * 46), py = y + (float) (dx / length * 46);
            return new PointF((k < 5) ? px : -px, py);
        }
    }

    internal sealed partial class HaltechDash
    {
        private int lights = 15;                    // of the row of shift lights
        private const float Away = 3000;            // a place off the page, for what a page does not show
        private const int Segments = 38;            // of the half moon's rev arc

        // The body the display needs for this page.
        public HaltechScreen.Kind Body
        {
            get { return (this.skin.Page == HaltechSkin.Look.Moon) ? HaltechScreen.Kind.Moon : HaltechScreen.Kind.Haltech; }
        }

        private void BuildRace(ForzaZip donor)
        {
            Func<string, byte[]> part = delegate(string x)
            {
                ForzaZip.Entry e = donor.Entries.FirstOrDefault(q => q.Name.Replace('\\', '/').ToLowerInvariant() == "digitalgauge/dash_" + DonorCar.ToLowerInvariant() + "." + x);
                Check(e != null, "no " + x + " dash in " + DonorCar + ".zip");
                return donor.Read(e);
            };
            d = new AnarkDash(AnarkFbf.Read(part("fbf")), AnarkBgf.Read(part("bgf")), AnarkBsg.Read(part("bsg")));
            bool moon = this.skin.Page == HaltechSkin.Look.Moon, boxes = this.skin.Page == HaltechSkin.Look.Boxes;
            Color value = HaltechSkin.Lift(this.skin.Values);
            this.lights = moon ? HaltechMoon.Lights : boxes ? 8 : 15;
            foreach (string p in new[] { "TEXT2", "TEXT3", "TEXT4", "Blocking1", "Blocking2", "Blocking3", "Blocking4", "Blocking5" }) DropPath("Background.Static_Graphics." + p);
            foreach (string p in new[] { "TEXT.TEXT_WATER_TEMP_DATA", "TEXT.LINE", "TEXT.TEXT_TACH_MIN", "TEXT.TEXT_TACH_MAX", "TEXT.LAP_TEXT.TEXT_LAP_LABEL", "TEXT.LAP_TEXT.TEXT_PLACE_LABEL", "Template_Overlay" }) DropPath(p);

            // boost and fuel have no bar on these pages; the gauges stay, off the page: the page of two dashes needs them (Join)
            Clone(NodeAt("METER_TACH"), "METER_BOOST");
            foreach (string p in new[] { "Base", "LCD_Mask", "Tach_Dial", "Tach_End_Piece2" }) DropPath("METER_BOOST.Group." + p);
            N fill = NodeAt("METER_BOOST.Group.Tach_End_Piece");
            Rename(fill, "Fill");
            this.Grow(fill, value, 1, 1);
            Pos(fill, 0, 0, 0);
            Pos(NodeAt("METER_BOOST"), Away, 0, -5);
            this.Again();
            Clone(NodeAt("METER_BOOST"), "METER_FUEL");

            foreach (string p in new[] { "Base", "LCD_Mask", "Tach_Dial", "Tach_End_Piece2" }) DropPath("METER_TACH.Group." + p);
            Pos(NodeAt("METER_TACH"), 0, -40, -10);

            Pos(NodeAt("Background"), 0, 0, 0);
            N still = NodeAt("Background.Static_Graphics");
            Pos(still, 0, 0, 0);
            N plate = Kid(still, "Base");
            Pos(plate, 0, 0, 0);
            Flat(plate, HaltechSkin.Lift(Color.FromArgb(8, 8, 9)), 1280, 720);
            N page = Kid(still, "TEXT1");
            Rename(page, "Screen");
            Picture(page, "background", 1280, 640);
            Pos(page, 0, -40, -1);

            Pos(NodeAt("TEXT"), 0, 0, -30);
            Pos(NodeAt("TEXT.LAP_TEXT"), 0, 0, 0);
            foreach (string name in new[] { "TEXT.LAP_TEXT.TEXT_PLACE_SLASH", "TEXT.LAP_TEXT.TEXT_LAP_SLASH" })
            {
                N slash = NodeAt(name);
                Picture(slash, "slash", 1, 1);
                Pos(slash, Away, 0, 0);
            }
            // off the page until a page places them
            foreach (string name in new[] { "TEXT.TEXT_TACH_DATA", "TEXT.TEXT_LAP_TIME_DATA", "TEXT.LAP_TEXT.TEXT_LAP_MAX", "TEXT.LAP_TEXT.TEXT_LAP_MIN", "TEXT.LAP_TEXT.TEXT_PLACE_MIN", "TEXT.LAP_TEXT.TEXT_PLACE_MAX" })
            {
                At(NodeAt(name), "5", 10, 0.5f, 0, value, Away, 100);
            }
            if (moon)
            {
                this.MoonGauges();
            }
            else if (boxes)
            {
                this.BoxGauges(value);
            }
            else
            {
                this.KfcGauges(value);
            }
            this.PlaceLamps();
            this.WhiteSpot();
            this.LightRow();
            Con("LONG_MAX_TACH").Value = (uint) Max;
            Con("LIST_SPEED_UNIT").Value = 1;
            Con("FLOAT_MAX_FUEL").Float = 100;
            Con("FLOAT_MIN_BOOST").Float = 0;
            Con("FLOAT_MAX_BOOST").Float = 2;
            Con("LIST_BOOST_UNIT").Value = 0;
            d.Update();
            Tidy();
            this.Fbf = d.Fbf.Write();
            this.Bgf = b.Write();
            this.Bsg = d.Bsg.Write();
        }

        // Where a light of the row is, from the middle of the gauge (0, 320 of the page).
        private PointF LightAt(int k)
        {
            if (this.skin.Page == HaltechSkin.Look.Moon)
            {
                PointF p = HaltechMoon.Light(k);
                return new PointF(p.X, p.Y - 320);
            }
            return new PointF((this.lights == 15) ? (k - 7) * 70 : (k - ((this.lights - 1) / 2f)) * 66, 0);
        }

        private PointF RaceLamp(int i)
        {
            switch (this.skin.Page)
            {
                case HaltechSkin.Look.Moon: return MoonPoint(new float[] { 234, 334, 285 }[i], new float[] { 17, -107, -47 }[i]);
                case HaltechSkin.Look.Boxes: return new PointF(28, 24 + (40 * i));
                default: return new PointF(606, 286 + (46 * i));
            }
        }

        // The warning lights, on the 800 x 480 screen: Lamps' order.
        private void PlaceLamps()
        {
            for (int i = 0; i < Lamps.Length; i++)
            {
                N lamp = NodeAt("METER_" + Lamps[i].ToUpperInvariant());
                PointF at = this.RaceLamp(i);
                Pos(lamp, SX(at.X), SY(at.Y), -5);
                Picture(lamp.Children.First(x => x.Record != null).Children[0], Lamps[i], 80, 40);
            }
        }

        // The extra texts: copies of the lap time, each with its channel.
        private uint ExtraText(string name, string channel, string text, float size, float wide, int align, Color color, float x, float y)
        {
            N n = Dup(NodeAt("TEXT.TEXT_LAP_TIME_DATA"), name);
            At(n, text, size, wide, align, color, x, y);
            uint id = n.Element.Id;
            Feed(channel, ById(id));
            return id;
        }

        #region Half moon

        // A point of the game's own page (Viper GTS-R) on the 800 x 480 screen, as large as the display.
        private const float MoonSize = 1.268f;

        private static PointF MoonPoint(float x, float y)
        {
            float px = x * MoonSize, py = ((y + 213) * MoonSize) + HaltechMoon.Bottom;
            return new PointF(400 + (px * 3 / 4), (280 - py) * 3 / 4);
        }

        // The rev arc, outer and inner edge, on the game's page: from 0 to the end of the scale.
        private static readonly PointF[] ArcOuter = { new PointF(-370, -75), new PointF(-338, -4), new PointF(-280, 55), new PointF(-190, 104), new PointF(-95, 127), new PointF(5, 132), new PointF(140, 110) };
        private static readonly PointF[] ArcInner = { new PointF(-338, -90), new PointF(-306, -34), new PointF(-255, 11), new PointF(-176, 48), new PointF(-88, 70), new PointF(5, 74), new PointF(124, 52) };

        internal static PointF Along(PointF[] line, float t)
        {
            float at = t * (line.Length - 1);
            int i = Math.Min((int) at, line.Length - 2);
            float u = at - i;
            PointF p0 = line[Math.Max(0, i - 1)], p1 = line[i], p2 = line[i + 1], p3 = line[Math.Min(line.Length - 1, i + 2)];
            Func<float, float, float, float, float> f = delegate(float a, float c, float e, float g)
            {
                return 0.5f * ((2 * c) + ((e - a) * u) + (((2 * a) - (5 * c) + (4 * e) - g) * u * u) + (((3 * c) - a - (3 * e) + g) * u * u * u));
            };
            return new PointF(f(p0.X, p1.X, p2.X, p3.X), f(p0.Y, p1.Y, p2.Y, p3.Y));
        }

        private struct Segment
        {
            public PointF Middle;       // on the 800 x 480 screen
            public float Width, Height, Angle;      // Angle: of its length, degrees up from the right
        }

        private static Segment SegmentAt(int k)
        {
            float t = (k + 0.5f) / Segments, half = 0.5f / Segments;
            Func<PointF[], float, PointF> at = delegate(PointF[] line, float u) { PointF p = Along(line, u); return MoonPoint(p.X, p.Y); };
            PointF o = at(ArcOuter, t), i = at(ArcInner, t), a = at(ArcInner, t - half), z = at(ArcInner, t + half);
            Segment s = new Segment();
            s.Middle = new PointF((o.X + i.X) / 2, (o.Y + i.Y) / 2);
            s.Height = (float) Math.Sqrt(((o.X - i.X) * (o.X - i.X)) + ((o.Y - i.Y) * (o.Y - i.Y)));
            s.Width = (float) Math.Sqrt(((z.X - a.X) * (z.X - a.X)) + ((z.Y - a.Y) * (z.Y - a.Y))) * 0.74f;
            s.Angle = (float) (Math.Atan2(i.Y - o.Y, o.X - i.X) * 180 / Math.PI);
            return s;
        }

        private void MoonGauges()
        {
            Color ink = HaltechSkin.Lift(this.skin.Ink);
            // one flat piece per segment, each lit from its own rpm on: no picture has to turn behind a mask, as in the game's
            // page, which would reach over the car's own dash beside it
            N piece = NodeAt("METER_TACH.Group.Tach_End_Piece");
            this.Stop(piece);
            foreach (char axis in "xyz")
            {
                Put(piece, "rotation." + axis, 0);
                Put(piece, "scale." + axis, 1);
            }
            Pos(piece.Children[0], 0, 0, 0);
            Rename(piece, "SEGMENT_0");
            this.Again();
            for (int k = 1; k < Segments; k++)
            {
                Dup(NodeAt("METER_TACH.Group.SEGMENT_0"), "SEGMENT_" + k);
            }
            for (int k = 0; k < Segments; k++)
            {
                Segment s = SegmentAt(k);
                N group = NodeAt("METER_TACH.Group.SEGMENT_" + k);
                Pos(group, SX(s.Middle.X), SY(s.Middle.Y) + 40, 0);
                Put(group, "rotation.z", (float) ((s.Angle - 90) * Math.PI / 180));        // the game turns to the left as it grows (Drive of the needle)
                Flat(group.Children[0], ink, s.Width * 4 / 3, s.Height * 4 / 3);
                float from = (float) Math.Round(Math.Max(2, (k + 0.5f) / Segments * 4600));
                Fade(group.Children[0], new List<float[]> { new float[] { 0, 0 }, new float[] { from - 1, 0 }, new float[] { from + 1, 100 } });
            }
            this.MoonText("TEXT.TEXT_SPEEDO_DATA", "128", 72, 2, -67, -33);
            this.MoonText("TEXT.TEXT_GEAR_DATA", "4", 86, 2, 83, -14);
            this.MoonText("TEXT.LAP_TEXT.TEXT_PLACE_MIN", "3", 46, 2, -222, -140);
            this.MoonText("TEXT.LAP_TEXT.TEXT_PLACE_MAX", "8", 46, 0, -185, -140);
            this.MoonText("TEXT.LAP_TEXT.TEXT_LAP_MIN", "5", 46, 1, 60, -140);
            N slash = NodeAt("TEXT.LAP_TEXT.TEXT_PLACE_SLASH");
            Picture(slash, "slash", 48, 48);
            PointF at = MoonPoint(-203, -140);
            Pos(slash, SX(at.X), SY(at.Y), 0);
        }

        // A number with the game's LCD letters, where the game's page has it.
        private void MoonText(string path, string text, float size, int align, float x, float y)
        {
            N n = NodeAt(path);
            PointF at = MoonPoint(x, y - ((0.73f * size) - 33));
            At(n, text, size * MoonSize, 1, align, HaltechSkin.Lift(this.skin.Ink), at.X, at.Y);
            Check(d.SetFont(n, "dg2_lcd bold"), "font of " + path);
            n.Record.Font = "dg2_lcd bold";
        }

        // No track moves it any more.
        private void Stop(N n)
        {
            var refs = Bind();
            foreach (AnarkBgf.Slide s in b.SlidesOf(AnarkDash.OwnerOf(n).Index))
            {
                s.Entries.First(e => e.Index == n.Index).Items.RemoveAll(i => (i[0] >> 27) == 3);
            }
            Unbind(refs, b.AnimationTracks.Where(t => t.Element != n.Index).ToList());
        }

        private Bitmap MoonPage()
        {
            Color back = this.skin.Tint, ink = this.skin.Ink;
            Func<double, Color> mix = delegate(double part) { return Color.FromArgb((int) (back.R + ((ink.R - back.R) * part)), (int) (back.G + ((ink.G - back.G) * part)), (int) (back.B + ((ink.B - back.B) * part))); };
            return Drawn(1024, 512, new RectangleF(-80, 0, 960, 480), Color.FromArgb(8, 8, 9), delegate(Graphics g)
            {
                // the lit glass, a little past the edge of the body's window
                PointF[] glass = HaltechMoon.Outline(8, 8).ConvertAll(delegate(PointF p) { return new PointF(400 + (p.X * 3 / 4), (280 - p.Y) * 3 / 4); }).ToArray();
                using (Brush lit = new SolidBrush(back))
                {
                    g.FillPolygon(lit, glass);
                }
                // the segments that are off, the two ends, the red zone
                using (Brush off = new SolidBrush(mix(0.14)))
                using (Pen line = new Pen(ink, 2.2f))
                {
                    for (int k = 0; k < Segments; k++)
                    {
                        Segment s = SegmentAt(k);
                        GraphicsState was = g.Save();
                        g.TranslateTransform(s.Middle.X, s.Middle.Y);
                        g.RotateTransform(90 - s.Angle);
                        g.FillRectangle(off, -s.Width / 2, -s.Height / 2, s.Width, s.Height);
                        g.Restore(was);
                    }
                    List<PointF> inner = new List<PointF>(), zone = new List<PointF>();
                    for (int k = 0; k <= 60; k++)
                    {
                        PointF p = Along(ArcInner, k / 60f), o = Along(ArcOuter, k / 60f);
                        inner.Add(MoonPoint(p.X + ((p.X - o.X) * 0.07f), p.Y + ((p.Y - o.Y) * 0.07f)));
                        if (k / 60f >= (float) this.red / this.Max)
                        {
                            zone.Add(MoonPoint(o.X + ((o.X - p.X) * 0.12f), o.Y + ((o.Y - p.Y) * 0.12f)));
                        }
                    }
                    g.DrawLines(line, inner.ToArray());
                    if (zone.Count > 1)
                    {
                        line.Width = 5;
                        g.DrawLines(line, zone.ToArray());
                    }
                    int every = (this.Max > 10000) ? 2000 : 1000;
                    for (int rpm = 0; rpm <= this.Max; rpm += every)
                    {
                        PointF p = Along(ArcInner, rpm / (float) this.Max), o = Along(ArcOuter, rpm / (float) this.Max);
                        PointF at = MoonPoint(p.X + ((p.X - o.X) * 0.33f), p.Y + ((p.Y - o.Y) * 0.33f));
                        this.Label(g, (rpm / 1000).ToString(System.Globalization.CultureInfo.InvariantCulture), 15, ink, at.X, at.Y, StringAlignment.Center);
                    }
                }
                Action<string, float, float> label = delegate(string text, float x, float y) { PointF p = MoonPoint(x, y); this.Label(g, text, 19, ink, p.X, p.Y, StringAlignment.Center); };
                label("KM/H", -30, -66);
                label("GEAR", 118, -66);
                label("PLACE", -205, -180);
                label("LAP", 60, -180);
                for (int i = 0; i < Lamps.Length; i++)
                {
                    this.Label(g, Lamps[i].ToUpperInvariant(), 30, mix(0.12), this.RaceLamp(i).X, this.RaceLamp(i).Y, StringAlignment.Center);
                }
            });
        }

        // TCS, ABS and STM are words on the LCD.
        private Bitmap MoonLamp(string name)
        {
            return Drawn(128, 64, new RectangleF(-30, -15, 60, 30), Color.Transparent, delegate(Graphics g) { this.Label(g, name.ToUpperInvariant(), 30, this.skin.Ink, 0, 0, StringAlignment.Center); });
        }

        private void Label(Graphics g, string text, float size, Color color, float x, float y, StringAlignment align)
        {
            using (FontFamily family = Family())
            using (Font font = new Font(family, size, FontStyle.Italic, GraphicsUnit.Pixel))
            using (Brush brush = new SolidBrush(color))
            using (StringFormat format = new StringFormat(StringFormat.GenericTypographic))
            {
                format.Alignment = align;
                format.LineAlignment = StringAlignment.Center;
                g.DrawString(text, font, brush, x, y, format);
            }
        }

        // A round lamp of the row.
        private static Bitmap RoundLight(Color color, bool on)
        {
            return Drawn(64, 64, new RectangleF(-30, -30, 60, 60), Color.Transparent, delegate(Graphics g)
            {
                if (on)
                {
                    for (int r = 27; r > 13; r -= 2)
                    {
                        using (Brush glow = new SolidBrush(Color.FromArgb(16, color)))
                        {
                            g.FillEllipse(glow, -r, -r, 2 * r, 2 * r);
                        }
                    }
                }
                using (Brush body = new SolidBrush(on ? color : Color.FromArgb(16 + (color.R / 7), 16 + (color.G / 7), 16 + (color.B / 7))))
                using (Pen rim = new Pen(Color.FromArgb(120, 122, 128), 1.6f))
                using (Brush shine = new SolidBrush(Color.FromArgb(on ? 170 : 46, 255, 255, 255)))
                {
                    g.FillEllipse(body, -12, -12, 24, 24);
                    g.DrawEllipse(rim, -12, -12, 24, 24);
                    g.FillEllipse(shine, -7, -9, 12, 8);
                }
            });
        }

        #endregion

        #region Orange boxes

        private static readonly RectangleF BoxArc = new RectangleF(60, 0, 696, 145);
        private const float ArcLeft = 69, ArcRight = 747;
        private static readonly PointF[] BoxOuter = { new PointF(69, 137), new PointF(100, 96), new PointF(137, 70), new PointF(211, 43), new PointF(300, 22), new PointF(389, 15), new PointF(489, 14), new PointF(611, 17), new PointF(747, 31) };
        private static readonly PointF[] BoxInner = { new PointF(747, 70), new PointF(611, 53), new PointF(489, 48), new PointF(389, 49), new PointF(300, 55), new PointF(211, 70), new PointF(137, 96), new PointF(81, 137) };
        private static readonly string[] BoxNames = { "BATTERY", "BOOST", "FUEL LEVEL", "OIL PRES", "WATER TEMP", "OIL TEMP" }, BoxUnits = { "V", "BAR", "%", "BAR", "\u00b0C", "\u00b0C" };

        private static RectangleF Box(int i)
        {
            return new RectangleF(3 + (266 * (i % 3)), 226 + (126 * (i / 3)), 262, 122);
        }

        private void BoxGauges(Color value)
        {
            // the bar grows behind a picture with a hole in the shape of the arc
            this.RevFill(ArcLeft, ArcRight - ArcLeft, 72, 144);
            N hole = Dup(NodeAt("Background.Static_Graphics.Screen"), "Rev_Arc");
            Picture(hole, "bar", BoxArc.Width * 4 / 3, BoxArc.Height * 4 / 3);
            Pos(hole, SX(BoxArc.X + (BoxArc.Width / 2)), SY(BoxArc.Y + (BoxArc.Height / 2)), -20);

            At(NodeAt("TEXT.TEXT_TACH_DATA"), "5.400", 84, 0.8f, 2, value, 356, 164);
            At(NodeAt("TEXT.TEXT_SPEEDO_DATA"), "187", 84, 0.8f, 2, value, 584, 164);
            At(NodeAt("TEXT.TEXT_GEAR_DATA"), "4", 84, 0.8f, 1, value, 742, 164);
            Func<int, PointF> at = delegate(int i) { return new PointF(Box(i).X + 128, Box(i).Y + 76); };
            uint boost = this.ExtraText("TEXT_BOOST_DATA", "TEXT_BOOST", "1,16", 62, 0.72f, 1, value, at(1).X, at(1).Y);
            this.ExtraText("TEXT_FUEL_DATA", "TEXT_FUEL", "62,0", 62, 0.72f, 1, value, at(2).X, at(2).Y);
            Number("VOLT", boost, Volt, .1f, "0.0", 62, .72f, 1, value, at(0).X, at(0).Y);
            Number("OIL_P", boost, OilP, .2f, "0.0", 62, .72f, 1, value, at(3).X, at(3).Y);
            Number("WATER_T", boost, Water, 1, "0", 62, .72f, 1, value, at(4).X, at(4).Y);
            Number("OIL_T", boost, OilT, 1, "0", 62, .72f, 1, value, at(5).X, at(5).Y);
        }

        // The rev bar: in the skin's colour up to the red zone, then a red piece of its own (as on the MoTeC page).
        private void RevFill(float left, float width, float middle, float height)
        {
            N rev = NodeAt("METER_TACH.Group.Tach_End_Piece");
            Rename(rev, "FILL_RPM");
            this.Grow(rev, HaltechSkin.Lift(this.skin.Dial), width * 4 / 3, height * 4 / 3);
            this.Again();
            Dup(NodeAt("METER_TACH.Group.FILL_RPM"), "FILL_RPM_RED");
            float zone = (float) this.red / Max;
            N low = NodeAt("METER_TACH.Group.FILL_RPM"), high = NodeAt("METER_TACH.Group.FILL_RPM_RED");
            Pos(low, SX(left), SY(middle) + 40, 6);
            Pos(high, SX(left + (width * zone)), SY(middle) + 40, 5);
            Check(d.SetColor(high.Children[0], HaltechSkin.Lift(this.skin.Zone)), "red bar");
            float at = (float) Math.Round(this.red * TMax);
            this.GrowKeys(low, new List<float[]> { new float[] { 0, 0 }, new float[] { at, zone }, new float[] { 4600, zone } });
            this.GrowKeys(high, new List<float[]> { new float[] { 0, 0 }, new float[] { at, 0 }, new float[] { 4600, 1 - zone } });
        }

        private static GraphicsPath BoxArcPath()
        {
            GraphicsPath path = new GraphicsPath();
            path.AddCurve(BoxOuter, 0.5f);
            path.AddCurve(BoxInner, 0.5f);
            path.CloseFigure();
            return path;
        }

        private Bitmap BoxPage()
        {
            Bitmap page = Drawn(1024, 512, new RectangleF(-80, 0, 960, 480), this.skin.Tint, delegate(Graphics g)
            {
                using (Brush empty = new SolidBrush(Color.FromArgb(92, 88, 94)))
                {
                    g.FillRectangle(empty, BoxArc.X + 2, BoxArc.Y + 2, BoxArc.Width - 4, BoxArc.Height - 4);
                }
                Color dim = Color.FromArgb(150, 152, 176);
                Write(g, "RPM", 20, FontStyle.Bold, dim, 122, 164, StringAlignment.Center);
                Write(g, "km/h", 20, FontStyle.Bold, dim, 402, 164, StringAlignment.Center);
                Write(g, "GEAR", 20, FontStyle.Bold, dim, 656, 164, StringAlignment.Center);
                for (int i = 0; i < 6; i++)
                {
                    RectangleF box = Box(i);
                    using (Brush head = new SolidBrush(this.skin.Accent))
                    using (Pen edge = new Pen(this.skin.Accent, 2.4f))
                    {
                        g.FillRectangle(head, box.X, box.Y, box.Width, 32);
                        g.DrawRectangle(edge, box.X + 1.2f, box.Y + 1.2f, box.Width - 2.4f, box.Height - 2.4f);
                    }
                    Write(g, BoxNames[i], 21, FontStyle.Bold, Color.White, box.X + (box.Width / 2), box.Y + 17, StringAlignment.Center);
                    Write(g, BoxUnits[i], 20, FontStyle.Bold, Color.White, box.Right - 9, box.Y + 78, StringAlignment.Far);
                }
            });
            return this.LampsOff(page, Color.FromArgb(42, 42, 46));
        }

        private Bitmap BoxHole()
        {
            return Drawn(1024, 256, BoxArc, this.skin.Tint, delegate(Graphics g)
            {
                using (GraphicsPath arc = BoxArcPath())
                using (Brush none = new SolidBrush(Color.FromArgb(0, this.skin.Tint)))
                {
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.FillPath(none, arc);
                }
            });
        }

        // The warning lights when they are off: the shapes of the lit ones.
        private Bitmap LampsOff(Bitmap page, Color dark)
        {
            using (Graphics g = Graphics.FromImage(page))
            {
                for (int i = 0; i < Lamps.Length; i++)
                {
                    using (Bitmap lamp = Stored("srz98_" + Lamps[i]))
                    {
                        Color off = HaltechSkin.Lift(dark);
                        for (int y = 0; y < lamp.Height; y++)
                        {
                            for (int x = 0; x < lamp.Width; x++)
                            {
                                lamp.SetPixel(x, y, Color.FromArgb(lamp.GetPixel(x, y).A, off));
                            }
                        }
                        PointF at = this.RaceLamp(i);
                        g.DrawImage(lamp, new RectangleF(512 + ((at.X - 400) * 16 / 15) - 32, (at.Y * 16 / 15) - 16, 64, 32), new RectangleF(0, 0, lamp.Width, lamp.Height), GraphicsUnit.Pixel);
                    }
                }
            }
            return page;
        }

        #endregion

        #region KFC

        private static readonly string[] KfcLeft = { "OIL PRESS", "WATER TEMP", "OIL TEMP" }, KfcRight = { "BOOST", "FUEL LVL", "VOLTS" };

        private static float KfcRow(int i)
        {
            return 286 + (46 * i);
        }

        private void KfcGauges(Color value)
        {
            this.RevFill(20, 760, 446, 30);
            At(NodeAt("TEXT.TEXT_TACH_DATA"), "5.400", 78, 0.8f, 2, value, 610, 42);
            At(NodeAt("TEXT.TEXT_SPEEDO_DATA"), "187", 62, 0.8f, 2, value, 610, 100);
            At(NodeAt("TEXT.TEXT_GEAR_DATA"), "4", 96, 0.9f, 1, value, 716, 66);
            uint boost = this.ExtraText("TEXT_BOOST_DATA", "TEXT_BOOST", "1,16", 44, 0.75f, 2, value, 568, KfcRow(0));
            this.ExtraText("TEXT_FUEL_DATA", "TEXT_FUEL", "62,0", 44, 0.75f, 2, value, 568, KfcRow(1));
            Number("VOLT", boost, Volt, .1f, "0.0", 44, .75f, 2, value, 568, KfcRow(2));
            Number("OIL_P", boost, OilP, .2f, "0.0", 44, .75f, 2, value, 292, KfcRow(0));
            Number("WATER_T", boost, Water, 1, "0", 44, .75f, 2, value, 292, KfcRow(1));
            Number("OIL_T", boost, OilT, 1, "0", 44, .75f, 2, value, 292, KfcRow(2));
        }

        private Bitmap KfcPage()
        {
            Color red = this.skin.Accent, black = Color.FromArgb(18, 16, 16);
            Bitmap page = Drawn(1024, 512, new RectangleF(-80, 0, 960, 480), this.skin.Tint, delegate(Graphics g)
            {
                using (Brush paint = new SolidBrush(red))
                {
                    g.FillPolygon(paint, new PointF[] { new PointF(8, 8), new PointF(296, 8), new PointF(268, 250), new PointF(36, 250) });
                }
                Rooster(g, 152, 134);
                Write(g, "RPM", 36, FontStyle.Bold, black, 312, 42, StringAlignment.Near);
                Write(g, "SPEED", 26, FontStyle.Bold, black, 312, 100, StringAlignment.Near);
                Write(g, "KM/H", 15, FontStyle.Bold, black, 424, 104, StringAlignment.Near);
                Write(g, "GEAR", 18, FontStyle.Bold, black, 716, 118, StringAlignment.Center);
                Write(g, "KFC", 122, FontStyle.Bold | FontStyle.Italic, red, 452, 194, StringAlignment.Center);
                for (int i = 0; i < 3; i++)
                {
                    Drumstick(g, 24, KfcRow(i), 0.8f);
                    Drumstick(g, 322, KfcRow(i), 0.8f);
                    Write(g, KfcLeft[i], 21, FontStyle.Bold, black, 46, KfcRow(i), StringAlignment.Near);
                    Write(g, KfcRight[i], 21, FontStyle.Bold, black, 344, KfcRow(i), StringAlignment.Near);
                }
                Bucket(g, 716, 296, red);
                using (Brush empty = new SolidBrush(Color.FromArgb(206, 204, 202)))
                {
                    g.FillRectangle(empty, 20, 431, 760, 30);
                }
            });
            return this.LampsOff(page, Color.FromArgb(222, 220, 218));
        }

        // A drumstick, its middle at x, y.
        private static void Drumstick(Graphics g, float x, float y, float size)
        {
            GraphicsState was = g.Save();
            g.TranslateTransform(x, y);
            g.ScaleTransform(size, size);
            g.RotateTransform(-40);
            using (Brush bone = new SolidBrush(Color.FromArgb(236, 222, 196)))
            using (Pen edge = new Pen(Color.FromArgb(120, 62, 14), 1.6f))
            using (Brush meat = new SolidBrush(Color.FromArgb(206, 118, 32)))
            using (Brush light = new SolidBrush(Color.FromArgb(236, 164, 70)))
            {
                g.FillRectangle(bone, 4, -2.6f, 17, 5.2f);
                g.FillEllipse(bone, 17, -6.5f, 7, 7);
                g.FillEllipse(bone, 17, -0.5f, 7, 7);
                g.FillEllipse(meat, -19, -10, 27, 20);
                g.DrawEllipse(edge, -19, -10, 27, 20);
                g.FillEllipse(light, -14, -7, 12, 6);
            }
            g.Restore(was);
        }

        // A striped bucket full of chicken, its middle at x, y.
        private static void Bucket(Graphics g, float x, float y, Color red)
        {
            const float Top = 68, Low = 50, High = 150;
            float y0 = y - 62, y1 = y0 + High;
            for (int i = 0; i < 5; i++)
            {
                Drumstick(g, x - 48 + (24 * i), y0 - 14 - ((i % 2) * 14), 1.9f);
            }
            for (int i = 0; i < 7; i++)
            {
                float a = -1 + (2 * i / 7f), z = -1 + (2 * (i + 1) / 7f);
                using (Brush stripe = new SolidBrush((i % 2 == 0) ? red : Color.White))
                {
                    g.FillPolygon(stripe, new PointF[] { new PointF(x + (a * Top), y0), new PointF(x + (z * Top), y0), new PointF(x + (z * Low), y1), new PointF(x + (a * Low), y1) });
                }
            }
            using (Pen edge = new Pen(Color.FromArgb(120, 10, 18), 2))
            using (Brush rim = new SolidBrush(Color.White))
            {
                g.DrawPolygon(edge, new PointF[] { new PointF(x - Top, y0), new PointF(x + Top, y0), new PointF(x + Low, y1), new PointF(x - Low, y1) });
                g.FillRectangle(rim, x - Top - 4, y0 - 6, (2 * Top) + 8, 13);
                g.DrawRectangle(edge, x - Top - 4, y0 - 6, (2 * Top) + 8, 13);
            }
        }

        // A rooster with glasses and a string tie, its head's middle at x, y.
        private static void Rooster(Graphics g, float x, float y)
        {
            GraphicsState was = g.Save();
            g.TranslateTransform(x, y);
            using (Brush white = new SolidBrush(Color.FromArgb(252, 250, 246)))
            using (Brush comb = new SolidBrush(Color.FromArgb(120, 6, 16)))
            using (Brush beak = new SolidBrush(Color.FromArgb(255, 178, 20)))
            using (Brush black = new SolidBrush(Color.FromArgb(18, 16, 16)))
            using (Pen line = new Pen(Color.FromArgb(18, 16, 16), 4.5f))
            using (Pen tie = new Pen(Color.FromArgb(18, 16, 16), 7))
            {
                g.FillEllipse(comb, -34, -104, 30, 44);
                g.FillEllipse(comb, -14, -116, 32, 52);
                g.FillEllipse(comb, 10, -102, 28, 42);
                g.FillPolygon(white, new PointF[] { new PointF(-44, 20), new PointF(44, 20), new PointF(82, 108), new PointF(-82, 108) });
                g.FillEllipse(white, -54, -78, 108, 124);
                g.DrawEllipse(line, -44, -40, 38, 34);
                g.DrawEllipse(line, 6, -40, 38, 34);
                g.DrawLine(line, -6, -25, 6, -25);
                g.FillEllipse(black, -29, -29, 11, 13);
                g.FillEllipse(black, 19, -29, 11, 13);
                g.FillPolygon(beak, new PointF[] { new PointF(-17, -4), new PointF(17, -4), new PointF(0, 26) });
                g.FillEllipse(comb, -9, 24, 18, 24);
                g.DrawLine(tie, 0, 56, -28, 48);
                g.DrawLine(tie, 0, 56, 28, 48);
                g.DrawLine(tie, 0, 56, -16, 98);
                g.DrawLine(tie, 0, 56, 16, 98);
            }
            g.Restore(was);
        }

        #endregion

        // The pictures of these three pages; null: the stored one, painted as for the others.
        private Bitmap RacePicture(string name)
        {
            string kind = name.Substring(name.IndexOf('_') + 1);
            HaltechSkin.Look page = this.skin.Page;
            if (name == Background)
            {
                return (page == HaltechSkin.Look.Moon) ? this.MoonPage() : (page == HaltechSkin.Look.Boxes) ? this.BoxPage() : this.KfcPage();
            }
            if (name == RevScale && page == HaltechSkin.Look.Boxes)
            {
                return this.BoxHole();
            }
            if (page == HaltechSkin.Look.Moon && Array.IndexOf(Lamps, kind) >= 0)
            {
                return this.MoonLamp(kind);
            }
            if (page != HaltechSkin.Look.Kfc && kind.StartsWith("light_", StringComparison.Ordinal))
            {
                return RoundLight(this.skin.Lights[kind[6] - '0'], kind.EndsWith("_on", StringComparison.Ordinal));
            }
            if (page == HaltechSkin.Look.Moon && kind == "slash")
            {
                return Drawn(32, 32, new RectangleF(-10, -10, 20, 20), Color.Transparent, delegate(Graphics g)
                {
                    using (Pen line = new Pen(this.skin.Ink, 2.6f))
                    {
                        g.DrawLine(line, -4, 9, 4, -9);
                    }
                });
            }
            return null;
        }
    }
}
