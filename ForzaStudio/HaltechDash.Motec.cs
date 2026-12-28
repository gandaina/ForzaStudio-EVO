namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Drawing.Drawing2D;
    using System.Drawing.Imaging;
    using System.Linq;
    using E = ForzaStudio.AnarkBgf.ElementType;
    using N = ForzaStudio.AnarkDash.Node;

    // The second page of the display (user 2026-12-26: "facciamo anche il motec dash"): in the manner of a MoTeC C127, rev bar over
    // the whole width, the gear in the middle, numbers with small labels on both sides, lap band below. Same donor, channels and
    // helpers as the Haltech page (HaltechDash.Page.cs); its pictures are drawn here, nothing of MoTeC's is copied. Fan-made.
    internal sealed partial class HaltechDash
    {
        // on the 800 x 480 screen
        private static readonly RectangleF RevBar = new RectangleF(14, 22, 772, 62);
        private const float BarLeft = 60, BarStep = 430, BarWidth = 250, BarY = 455, BarHeight = 13;

        private void BuildMotec(ForzaZip donor)
        {
            Func<string, byte[]> part = delegate(string x)
            {
                ForzaZip.Entry e = donor.Entries.FirstOrDefault(q => q.Name.Replace('\\', '/').ToLowerInvariant() == "digitalgauge/dash_" + DonorCar.ToLowerInvariant() + "." + x);
                Check(e != null, "no " + x + " dash in " + DonorCar + ".zip");
                return donor.Read(e);
            };
            d = new AnarkDash(AnarkFbf.Read(part("fbf")), AnarkBgf.Read(part("bgf")), AnarkBsg.Read(part("bsg")));
            Color value = HaltechSkin.Lift(this.skin.Values), accent = HaltechSkin.Lift(this.skin.Accent);
            foreach (string p in new[] { "TEXT2", "TEXT3", "TEXT4", "Blocking1", "Blocking2", "Blocking3", "Blocking4", "Blocking5" }) DropPath("Background.Static_Graphics." + p);
            foreach (string p in new[] { "TEXT.TEXT_WATER_TEMP_DATA", "TEXT.LINE", "TEXT.TEXT_TACH_MIN", "TEXT.TEXT_TACH_MAX", "TEXT.LAP_TEXT.TEXT_LAP_LABEL", "TEXT.LAP_TEXT.TEXT_PLACE_LABEL", "Template_Overlay" }) DropPath(p);

            // boost and fuel: two bars that grow to the right
            Clone(NodeAt("METER_TACH"), "METER_BOOST");
            foreach (string p in new[] { "Base", "LCD_Mask", "Tach_Dial", "Tach_End_Piece2" }) DropPath("METER_BOOST.Group." + p);
            N fill = NodeAt("METER_BOOST.Group.Tach_End_Piece");
            Rename(fill, "Fill");
            this.Grow(fill, accent, BarWidth * 4 / 3, BarHeight * 4 / 3);
            Pos(fill, 0, 0, 0);
            Pos(NodeAt("METER_BOOST"), SX(BarLeft), SY(BarY), -5);
            this.Again();
            Clone(NodeAt("METER_BOOST"), "METER_FUEL");
            Pos(NodeAt("METER_FUEL"), SX(BarLeft + BarStep), SY(BarY), -5);

            // the rev bar: up to the red zone in the skin's colour, then a red piece of its own
            foreach (string p in new[] { "Base", "LCD_Mask", "Tach_Dial", "Tach_End_Piece2" }) DropPath("METER_TACH.Group." + p);
            Pos(NodeAt("METER_TACH"), 0, -40, -10);
            N rev = NodeAt("METER_TACH.Group.Tach_End_Piece");
            Rename(rev, "FILL_RPM");
            this.Grow(rev, HaltechSkin.Lift(this.skin.Dial), RevBar.Width * 4 / 3, RevBar.Height * 4 / 3);
            this.Again();
            Dup(NodeAt("METER_TACH.Group.FILL_RPM"), "FILL_RPM_RED");
            float zone = (float) this.red / Max, middle = SY(RevBar.Y + (RevBar.Height / 2)) + 40;
            N low = NodeAt("METER_TACH.Group.FILL_RPM"), high = NodeAt("METER_TACH.Group.FILL_RPM_RED");
            Pos(low, SX(RevBar.X), middle, 6);
            Pos(high, SX(RevBar.X + (RevBar.Width * zone)), middle, 5);
            Check(d.SetColor(high.Children[0], HaltechSkin.Lift(this.skin.Zone)), "red bar");
            float at = (float) Math.Round(this.red * TMax);
            this.GrowKeys(low, new List<float[]> { new float[] { 0, 0 }, new float[] { at, zone }, new float[] { 4600, zone } });
            this.GrowKeys(high, new List<float[]> { new float[] { 0, 0 }, new float[] { at, 0 }, new float[] { 4600, 1 - zone } });

            // pictures: the page, then the scale over the bar
            Pos(NodeAt("Background"), 0, 0, 0);
            N still = NodeAt("Background.Static_Graphics");
            Pos(still, 0, 0, 0);
            N plate = Kid(still, "Base");
            Pos(plate, 0, 0, 0);
            Flat(plate, HaltechSkin.Lift(this.Ground), 1280, 720);
            N page = Kid(still, "TEXT1");
            Rename(page, "Screen");
            Picture(page, "background", 1280, 640);
            Pos(page, 0, -40, -1);
            N scale = Dup(page, "RevScale");
            Picture(scale, "bar", RevBar.Width * 4 / 3, RevBar.Height * 4 / 3);
            Pos(scale, 0, SY(RevBar.Y + (RevBar.Height / 2)), -20);

            Pos(NodeAt("TEXT"), 0, 0, -30);
            Pos(NodeAt("TEXT.LAP_TEXT"), 0, 0, 0);
            const float Lx = 20, Rx = 780, Row1 = 146, Row2 = 222, Row3 = 298, Laps = 384;
            At(NodeAt("TEXT.TEXT_GEAR_DATA"), "4", 110, 1.2f, 1, value, 400, 206);          // 110: the largest text of the game's own dashes
            At(NodeAt("TEXT.TEXT_TACH_DATA"), "5.400", 56, 0.72f, 1, value, 400, 296);
            At(NodeAt("TEXT.TEXT_SPEEDO_DATA"), "187", 66, 0.72f, 0, value, Lx, Row1);
            At(NodeAt("TEXT.TEXT_LAP_TIME_DATA"), "00:27,699", 56, 0.66f, 2, value, Rx, Laps);
            N best = Dup(NodeAt("TEXT.TEXT_LAP_TIME_DATA"), "TEXT_BEST_LAP_DATA");
            At(best, "01:27,699", 56, 0.66f, 0, value, Lx, Laps);
            uint bestId = best.Element.Id;
            N fuel = Dup(ById(bestId), "TEXT_FUEL_DATA");
            At(fuel, "62,0", 66, 0.66f, 2, value, Rx, Row3);
            uint fuelId = fuel.Element.Id;
            N boost = Dup(ById(fuelId), "TEXT_BOOST_DATA");
            At(boost, "1,16", 66, 0.66f, 0, value, Lx, Row3);
            uint boostId = boost.Element.Id;
            At(NodeAt("TEXT.LAP_TEXT.TEXT_PLACE_MIN"), "3", 56, 0.66f, 2, value, 350, Laps);
            At(NodeAt("TEXT.LAP_TEXT.TEXT_PLACE_MAX"), "8", 56, 0.66f, 0, value, 362, Laps);
            N slash = NodeAt("TEXT.LAP_TEXT.TEXT_PLACE_SLASH");
            Picture(slash, "slash", 40, 40);
            Pos(slash, SX(356), SY(Laps), 0);
            At(NodeAt("TEXT.LAP_TEXT.TEXT_LAP_MIN"), "2", 56, 0.66f, 1, value, 452, Laps);
            // the total of the laps is empty without a lap count: off the page, as on the Haltech
            At(NodeAt("TEXT.LAP_TEXT.TEXT_LAP_MAX"), "5", 10, 0.5f, 0, value, 3000, Laps);
            N away = NodeAt("TEXT.LAP_TEXT.TEXT_LAP_SLASH");
            Picture(away, "slash", 1, 1);
            Pos(away, 3000, 0, 0);

            for (int i = 0; i < Lamps.Length; i++)
            {
                N lamp = NodeAt("METER_" + Lamps[i].ToUpperInvariant());
                Pos(lamp, SX(LampX(i)), SY(LampY), -5);
                Picture(lamp.Children.First(x => x.Record != null).Children[0], Lamps[i], 80, 40);
            }
            this.WhiteSpot();
            this.LightRow();

            Number("OIL_P", boostId, OilP, .2f, "0.0", 66, .66f, 2, value, Rx, Row1);
            Number("OIL_T", boostId, OilT, 1, "0", 66, .66f, 2, value, Rx, Row2);
            Number("WATER_T", boostId, Water, 1, "0", 66, .66f, 0, value, Lx, Row2);

            Feed("TEXT_BEST_LAP_TIME", ById(bestId));
            Feed("TEXT_FUEL", ById(fuelId));
            Feed("TEXT_BOOST", ById(boostId));
            Feed("CONTROL_PROGRESS_BAR_BOOST", NodeAt("METER_BOOST"));
            Feed("CONTROL_PROGRESS_BAR_FUEL", NodeAt("METER_FUEL"));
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

        private static readonly string[] Lamps = { "tcs", "stm", "abs" };
        private const float LampY = 126;

        private static float LampX(int i)
        {
            return 340 + (60 * i);
        }

        private void Again()
        {
            b.UpdateHeader();
            d = new AnarkDash(d.Fbf, d.Bgf, d.Bsg);
        }

        // A piece that turned becomes a flat bar that grows from its left end.
        private void Grow(N node, Color color, float width, float height)
        {
            List<AnarkBgf.Property> all = node.Element.Properties;
            foreach (char axis in "xyz")
            {
                all[all.IndexOf(node.Element.Find("rotation." + axis))].Hash = HF("scale." + axis);
            }
            foreach (char axis in "xyz")
            {
                Put(node, "rotation." + axis, 0);
                Put(node, "scale." + axis, 1);
            }
            Drive(node, "scale", new float[] { 0, 1, 1 }, new float[] { 1, 1, 1 });
            Pos(node.Children[0], width / 2, 0, 0);
            Flat(node.Children[0], color, width, height);
        }

        private void GrowKeys(N node, List<float[]> keys)
        {
            List<AnarkBgf.Track> tracks = b.AnimationTracks.Where(t => t.Element == node.Index).ToList();
            Check(tracks.Count == 3, "bar tracks");
            tracks.Single(t => (t.Hash & 0x07FFFFFF) == (HF("scale.x") & 0x07FFFFFF)).Keys = Keys(keys);
            Put(node, "scale.x", keys[0][1]);
        }

        // The 15 shift lights and the SHIFT strip, as on the Haltech page.
        private void LightRow()
        {
            string group = "METER_SHIFT_LIGHTS.Group.";
            Pos(NodeAt("METER_SHIFT_LIGHTS"), 0, 320, -10);
            string[][] extra = { new[] { "GREEN_4", "GREEN_5" }, new[] { "YELLOW_2", "YELLOW_3" }, new[] { "YELLOW_3", "YELLOW_4" }, new[] { "YELLOW_4", "YELLOW_5" }, new[] { "RED_2", "RED_3" }, new[] { "RED_3", "RED_4" }, new[] { "RED_4", "RED_5" } };
            foreach (string[] pair in extra)
            {
                N copy = Dup(NodeAt(group + pair[0]), pair[1]);
                foreach (N c in copy.Children.Where(c => c.Name.StartsWith("TEXTURE_O")))
                {
                    Rename(c, c.Name.StartsWith("TEXTURE_ON") ? "TEXTURE_ON" : "TEXTURE_OFF");
                    Rename(AnarkDash.MaterialOf(c), "Material41");
                }
            }
            string[] names = { "GREEN", "YELLOW", "RED" };
            for (int k = this.lights; k < 15; k++)
            {
                DropPath(group + names[k / 5] + "_" + ((k % 5) + 1));
            }
            for (int k = 0; k < this.lights; k++)
            {
                N g = NodeAt(group + names[k / 5] + "_" + ((k % 5) + 1));
                Put(g, "scale.x", 1);
                Put(g, "scale.y", 1);
                PointF at = this.LightAt(k);
                Pos(g, at.X, at.Y, 0);
                N on = Kid(g, "TEXTURE_ON"), off = Kid(g, "TEXTURE_OFF");
                Picture(on, LightName(k, true), 80, 80);
                Picture(off, LightName(k, false), 80, 80);
                Put(off, "opacity", 100);
                foreach (AnarkBgf.Slide s in b.SlidesOf(NodeAt("METER_SHIFT_LIGHTS").Index).Skip(1))
                {
                    foreach (uint[] item in s.Entries.First(e => e.Index == off.Index).Items.Where(i => i[0] == HF("opacity")))
                    {
                        item[1] = Bits(100);
                    }
                }
                List<AnarkBgf.Track> track = b.AnimationTracks.Where(t => t.Element == on.Index && t.KeyCount == 2).ToList();
                Check(track.Count == 1, "light track");
                uint end = (uint) Math.Round(2000 * (LightStep(k) + 1) / (double) this.LightSteps);
                track[0].Keys[0] = end - 10;
                track[0].Keys[6] = end;
            }
            N sign = Dup(NodeAt(group + "GREEN_1"), "SHIFT_SIGN");
            Drop(sign.Children.First(c => c.Name.StartsWith("TEXTURE_OFF")));
            sign = NodeAt(group + "SHIFT_SIGN");
            Pos(sign, (this.skin.Page == HaltechSkin.Look.Moon) ? Away : 0, -640, -50);      // the half moon has none
            N lit = sign.Children.Single();
            Rename(lit, "TEXTURE_ON");
            Picture(lit, "shift", 1280, 80);
            List<AnarkBgf.Track> strip = b.AnimationTracks.Where(t => t.Element == lit.Index).ToList();
            Check(strip.Count == 2, "strip tracks");
            AnarkBgf.Track first = strip.Single(t => t.KeyCount == 2);
            first.Keys[1] = first.Keys[3] = first.Keys[5] = first.Keys[7] = Bits(0);
        }

        #region Its pictures

        private Color Ground
        {
            get { return this.skin.Light ? Color.FromArgb(226, 228, 232) : Color.FromArgb(5, 5, 6); }
        }

        // Drawn four times larger in the units of the 800 x 480 screen, then averaged and lifted.
        private static Bitmap Drawn(int width, int height, RectangleF units, Color ground, Action<Graphics> draw)
        {
            using (Bitmap large = new Bitmap(width * Q, height * Q, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(large))
                {
                    g.Clear(ground);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                    g.ScaleTransform(width * Q / units.Width, height * Q / units.Height);
                    g.TranslateTransform(-units.X, -units.Y);
                    draw(g);
                }
                int[] from = Pixels(large), to = new int[width * height];
                for (int i = 0; i < to.Length; i++)
                {
                    int x = i % width * Q, y = i / width * Q, a = 0, r = 0, gr = 0, bl = 0;
                    for (int k = 0; k < Q * Q; k++)
                    {
                        int p = from[((y + (k / Q)) * width * Q) + x + (k % Q)], w = (p >> 24) & 255;
                        a += w;
                        r += ((p >> 16) & 255) * w;
                        gr += ((p >> 8) & 255) * w;
                        bl += (p & 255) * w;
                    }
                    Color c = (a == 0) ? Color.FromArgb(0, 0, 0) : HaltechSkin.Lift(Color.FromArgb(r / a, gr / a, bl / a));
                    to[i] = ((a / (Q * Q)) << 24) | (c.R << 16) | (c.G << 8) | c.B;
                }
                Bitmap small = new Bitmap(width, height, PixelFormat.Format32bppArgb);
                BitmapData data = small.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                System.Runtime.InteropServices.Marshal.Copy(to, 0, data.Scan0, to.Length);
                small.UnlockBits(data);
                return small;
            }
        }

        private static void Write(Graphics g, string text, float size, FontStyle style, Color color, float x, float y, StringAlignment align)
        {
            using (Font font = new Font("Arial", size, style, GraphicsUnit.Pixel))
            using (Brush brush = new SolidBrush(color))
            using (StringFormat format = new StringFormat(StringFormat.GenericTypographic))
            {
                format.Alignment = align;
                format.LineAlignment = StringAlignment.Center;
                g.DrawString(text, font, brush, x, y, format);
            }
        }

        private static GraphicsPath Rounded(RectangleF r, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            path.AddArc(r.X, r.Y, radius * 2, radius * 2, 180, 90);
            path.AddArc(r.Right - (radius * 2), r.Y, radius * 2, radius * 2, 270, 90);
            path.AddArc(r.Right - (radius * 2), r.Bottom - (radius * 2), radius * 2, radius * 2, 0, 90);
            path.AddArc(r.X, r.Bottom - (radius * 2), radius * 2, radius * 2, 90, 90);
            path.CloseFigure();
            return path;
        }

        private Bitmap MotecPage()
        {
            bool day = this.skin.Light;
            Color label = this.skin.Accent, dim = day ? Color.FromArgb(120, 122, 128) : Color.FromArgb(150, 152, 156), line = day ? Color.FromArgb(150, 152, 158) : Color.FromArgb(84, 86, 92);
            Bitmap page = Drawn(1024, 512, new RectangleF(-80, 0, 960, 480), this.Ground, delegate(Graphics g)
            {
                FontStyle style = FontStyle.Bold | FontStyle.Italic;
                Write(g, "RPM x1000", 12, style, dim, 400, 12, StringAlignment.Center);
                using (Brush empty = new SolidBrush(this.skin.Tint))
                {
                    g.FillRectangle(empty, RevBar);
                }
                // the tab under the bar
                using (LinearGradientBrush tab = new LinearGradientBrush(new RectangleF(0, 85, 1, 26), day ? Color.FromArgb(190, 192, 198) : Color.FromArgb(70, 72, 78), day ? Color.FromArgb(214, 216, 220) : Color.FromArgb(22, 22, 26), 90f))
                {
                    g.FillPolygon(tab, new PointF[] { new PointF(262, 86), new PointF(538, 86), new PointF(512, 110), new PointF(288, 110) });
                }
                Write(g, "RACE", 17, style, this.skin.Values, 400, 98, StringAlignment.Center);
                string[] left = { "SPEED  KPH", "WATER TMP  \u00b0C", "BOOST  BAR" }, right = { "OIL PRESS  BAR", "OIL TMP  \u00b0C", "FUEL  %" };
                for (int i = 0; i < 3; i++)
                {
                    Write(g, left[i], 17, style, label, 20, 113 + (76 * i), StringAlignment.Near);
                    Write(g, right[i], 17, style, label, 780, 113 + (76 * i), StringAlignment.Far);
                }
                Write(g, "RPM", 14, style, label, 400, 264, StringAlignment.Center);
                // the lap band
                using (LinearGradientBrush band = new LinearGradientBrush(new RectangleF(0, 331, 1, 90), day ? Color.FromArgb(196, 198, 204) : Color.FromArgb(62, 64, 70), day ? Color.FromArgb(216, 218, 222) : Color.FromArgb(16, 16, 19), 90f))
                {
                    g.FillRectangle(band, 0, 332, 800, 86);
                }
                using (Pen edge = new Pen(line, 1.5f))
                {
                    g.DrawLine(edge, 0, 332, 800, 332);
                    g.DrawLine(edge, 270, 342, 270, 408);
                    g.DrawLine(edge, 530, 342, 530, 408);
                }
                Write(g, "BEST LAP", 17, style, label, 20, 348, StringAlignment.Near);
                Write(g, "POSITION", 17, style, label, 356, 348, StringAlignment.Center);
                Write(g, "LAP", 17, style, label, 452, 348, StringAlignment.Center);
                Write(g, "RUNNING LAP", 17, style, label, 780, 348, StringAlignment.Far);
                // boost and fuel bars
                string[] names = { "BOOST", "FUEL" }, from = { "LOW", "E" }, to = { "HIGH", "F" };
                for (int i = 0; i < 2; i++)
                {
                    float x = BarLeft + (BarStep * i);
                    using (Brush slot = new SolidBrush(day ? Color.FromArgb(180, 182, 188) : Color.FromArgb(34, 34, 38)))
                    {
                        g.FillRectangle(slot, x, BarY - (BarHeight / 2), BarWidth, BarHeight);
                    }
                    Write(g, names[i], 14, style, label, x + (BarWidth / 2), BarY - 18, StringAlignment.Center);
                    Write(g, from[i], 12, style, dim, x - 8, BarY, StringAlignment.Far);
                    Write(g, to[i], 12, style, dim, x + BarWidth + 8, BarY, StringAlignment.Near);
                }
                using (GraphicsPath box = Rounded(new RectangleF(367, 438, 66, 24), 5))
                using (Pen edge = new Pen(day ? Color.FromArgb(60, 60, 66) : Color.FromArgb(215, 215, 218), 1.6f))
                {
                    g.DrawPath(edge, box);
                }
                Write(g, "MoTeC", 18, style, day ? Color.FromArgb(30, 30, 34) : Color.FromArgb(235, 235, 238), 400, 450.5f, StringAlignment.Center);
            });
            // the warning lights when they are off: the shapes of the lit ones
            using (Graphics g = Graphics.FromImage(page))
            {
                for (int i = 0; i < Lamps.Length; i++)
                {
                    using (Bitmap lamp = Stored("srz98_" + Lamps[i]))
                    {
                        Color off = HaltechSkin.Lift(day ? Color.FromArgb(178, 180, 186) : Color.FromArgb(44, 44, 48));
                        for (int y = 0; y < lamp.Height; y++)
                        {
                            for (int x = 0; x < lamp.Width; x++)
                            {
                                lamp.SetPixel(x, y, Color.FromArgb(lamp.GetPixel(x, y).A, off));
                            }
                        }
                        g.DrawImage(lamp, new RectangleF(512 + ((LampX(i) - 400) * 16 / 15) - 32, (LampY * 16 / 15) - 16, 64, 32), new RectangleF(0, 0, lamp.Width, lamp.Height), GraphicsUnit.Pixel);
                    }
                }
            }
            return page;
        }

        // The scale that lies over the rev bar: marks, numbers, the edge of the red zone.
        private Bitmap MotecScale()
        {
            return Drawn(1024, 128, RevBar, Color.Transparent, delegate(Graphics g)
            {
                float step = RevBar.Width / this.Max;
                int every = (this.Max > 12000) ? 2 : 1;
                using (Brush zone = new SolidBrush(this.skin.Zone))
                using (Brush ink = new SolidBrush(this.skin.Ink))
                {
                    g.FillRectangle(zone, RevBar.X + (this.red * step), RevBar.Y, RevBar.Right - RevBar.X - (this.red * step), 7);
                    for (int k = 0; k <= this.Max / 100; k++)
                    {
                        float x = RevBar.X + (k * 100 * step), wide = (k % 10 == 0) ? 3 : 1.4f, high = (k % 10 == 0) ? 22 : (k % 5 == 0) ? 15 : 9;
                        if (k % 5 == 0 || this.Max <= 10000)
                        {
                            g.FillRectangle(ink, Math.Max(RevBar.X, Math.Min(RevBar.Right - wide, x - (wide / 2))), RevBar.Bottom - high, wide, high);
                        }
                    }
                }
                for (int k = 0; k <= this.Max / 1000; k += every)
                {
                    float x = RevBar.X + (k * 1000 * step);
                    Write(g, k.ToString(System.Globalization.CultureInfo.InvariantCulture), 25, FontStyle.Bold | FontStyle.Italic, this.skin.Ink,
                        (k == 0) ? x + 5 : (k * 1000 == this.Max) ? x - 5 : x, RevBar.Y + 25, (k == 0) ? StringAlignment.Near : (k * 1000 == this.Max) ? StringAlignment.Far : StringAlignment.Center);
                }
                using (Pen edge = new Pen(this.skin.Ink, 2))
                {
                    g.DrawRectangle(edge, RevBar.X + 1, RevBar.Y + 1, RevBar.Width - 2, RevBar.Height - 2);
                }
            });
        }

        #endregion
    }
}
