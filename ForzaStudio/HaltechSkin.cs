namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;

    // The looks of the Haltech page (user 2026-12-26: "genera delle skin"): the same page in other colours. The pictures are the
    // tool's (yellow, red, greys): each pixel is read as white + yellow + red and put together again with the skin's own, so the
    // edges stay clean; the dial is drawn again. Colours are as seen in game (the game darkens the page, Lift makes up for it).
    internal sealed class HaltechSkin
    {
        public string Name;
        public Color Accent;                        // logo, units, bars, thin line
        public Color Values;                        // the numbers in the panels
        public Color Dial, Ink;                     // the ring of the rev counter, its numbers and marks
        public Color Zone, ZoneInk = Color.White;   // its red zone
        public Color Needle, Shift = ShiftRed;
        public Color Tint = Color.White;            // of the grey panels
        public Color[] Lights;                      // three groups of the shift lights, from the ends to the middle; null = the real iC-7's colours

        public static readonly Color Yellow = Color.FromArgb(250, 218, 20), Red = Color.FromArgb(222, 26, 34), Black = Color.FromArgb(10, 10, 10);
        private static readonly Color NeedleRed = Color.FromArgb(236, 26, 34), ShiftRed = Color.FromArgb(214, 14, 22);
        private static readonly Color LightDrawn = Color.FromArgb(30, 226, 60);

        // The lights of the real iC-7 (photo of the user, 2026-12-26), from the ends of the row to its middle.
        private static readonly Color[] LightsOf =
        {
            Color.FromArgb(0, 176, 255), Color.FromArgb(40, 224, 226), Color.FromArgb(46, 226, 70), Color.FromArgb(255, 222, 20),
            Color.FromArgb(255, 30, 44), Color.FromArgb(176, 44, 255), Color.FromArgb(236, 232, 255), Color.FromArgb(70, 96, 255),
        };

        public enum Back { Plain, Carbon, Grid }

        // The page: the Haltech or MoTeC one, or one of HaltechDash.Race.cs. Moon: Tint is the background, Ink all that is on it;
        // Boxes and Kfc: Accent boxes or red, Values the numbers, Dial the rev bar, Tint the background.
        public enum Look { Usual, Moon, Boxes, Kfc }

        public Look Page;

        public Back Pattern;                        // behind the panels
        public Color? Low;                          // the panels' tint at the bottom, when it fades
        public bool Blocks;                         // the rev counter's ring in blocks, as the old LCD dashes
        public bool Motec;                          // the other page: a MoTeC (HaltechDash.Motec.cs). Accent: labels and small bars, Dial: rev bar, Tint: its empty part
        public bool Light;                          // light panels with dark writing

        // The first one is the page as it was (its lights aside). Ideas from the winners of Haltech's own "Design a Dash"
        // contest of 2025 (carbon, green grid, amber blocks, light panel) and from the Defi gauges; nothing of theirs is copied.
        public static readonly HaltechSkin[] All =
        {
            Make("Haltech Yellow", Yellow, Yellow, Yellow, Black, Red, NeedleRed, Color.White),
            new HaltechSkin { Name = "Carbon Stealth", Accent = C(250, 200, 30), Values = C(245, 245, 245), Dial = C(20, 20, 22), Ink = C(240, 240, 240), Zone = Red, Needle = C(250, 218, 20), Tint = C(185, 185, 190), Pattern = Back.Carbon },
            Make("Track White", C(235, 40, 40), C(245, 245, 245), C(238, 238, 236), Black, Red, C(236, 26, 34), Color.White),
            new HaltechSkin { Name = "Racing Red", Accent = C(240, 40, 46), Values = C(245, 245, 245), Dial = C(190, 16, 24), Ink = C(255, 255, 255), Zone = C(245, 245, 245), ZoneInk = C(200, 16, 24), Needle = C(255, 255, 255), Tint = C(255, 205, 205), Pattern = Back.Carbon },
            new HaltechSkin { Name = "Ice Blue", Accent = C(40, 180, 255), Values = C(150, 220, 255), Dial = C(24, 140, 235), Ink = C(4, 12, 24), Zone = Red, Needle = C(255, 255, 255), Tint = C(165, 205, 255), Lights = new Color[] { C(30, 140, 255), C(235, 245, 255), C(255, 34, 34) } },
            new HaltechSkin { Name = "Acid Green", Accent = C(150, 240, 30), Values = C(170, 245, 60), Dial = C(130, 220, 24), Ink = Black, Zone = C(20, 20, 22), ZoneInk = C(150, 240, 30), Needle = C(236, 26, 34), Tint = C(200, 215, 200), Pattern = Back.Carbon },
            Make("Burnt Orange", C(255, 120, 14), C(255, 160, 60), C(245, 110, 12), Black, C(150, 12, 18), C(255, 255, 255), C(255, 225, 200)),
            new HaltechSkin { Name = "JDM Night", Accent = C(255, 60, 24), Values = C(255, 90, 50), Dial = C(14, 12, 12), Ink = C(255, 70, 30), Zone = C(110, 8, 8), ZoneInk = C(255, 200, 180), Needle = C(255, 255, 255), Tint = C(170, 130, 125) },
            new HaltechSkin { Name = "Neon Sunset", Accent = C(40, 230, 240), Values = C(150, 245, 250), Dial = C(110, 30, 190), Ink = C(255, 255, 255), Zone = C(255, 40, 140), Needle = C(40, 230, 240), Tint = C(110, 90, 255), Low = C(255, 80, 130), Shift = C(230, 20, 120), Lights = new Color[] { C(40, 230, 240), C(150, 60, 255), C(255, 40, 140) } },
            new HaltechSkin { Name = "Turbo Retro", Accent = C(40, 230, 60), Values = C(255, 200, 40), Dial = C(30, 215, 50), Ink = C(70, 240, 90), Zone = C(230, 24, 24), ZoneInk = C(255, 60, 50), Needle = C(255, 255, 255), Tint = C(80, 130, 90), Pattern = Back.Grid, Blocks = true },
            new HaltechSkin { Name = "Amber LCD", Accent = C(255, 140, 10), Values = C(255, 150, 20), Dial = C(255, 150, 16), Ink = C(255, 160, 30), Zone = C(225, 36, 10), ZoneInk = C(255, 70, 30), Needle = C(255, 240, 210), Tint = C(120, 85, 45), Blocks = true, Lights = new Color[] { C(255, 190, 20), C(255, 120, 10), C(255, 34, 34) } },
            new HaltechSkin { Name = "Future White", Accent = C(240, 90, 10), Values = C(24, 24, 44), Dial = C(60, 180, 205), Ink = C(16, 16, 34), Zone = C(240, 90, 10), ZoneInk = C(225, 70, 0), Needle = C(20, 20, 40), Tint = C(228, 230, 240), Blocks = true, Light = true },
            OfMotec("MoTeC Blue", C(40, 170, 240), C(40, 170, 240), C(238, 238, 240), Black),
            OfMotec("MoTeC Orange", C(255, 140, 20), C(255, 150, 24), C(238, 238, 240), Black),
            OfMotec("MoTeC Green", C(40, 225, 40), C(30, 235, 40), C(238, 238, 240), Black),
            OfMotec("MoTeC Red", C(255, 60, 50), C(250, 200, 30), C(238, 238, 240), Black),
            OfMotec("MoTeC Night", C(255, 150, 40), C(210, 100, 14), C(26, 26, 30), C(245, 245, 245)),
            new HaltechSkin { Name = "MoTeC Day", Motec = true, Light = true, Accent = C(200, 24, 24), Values = C(16, 16, 20), Dial = C(40, 150, 225), Tint = C(250, 250, 250), Ink = Black, Zone = Red },
            Moon(C(14, 168, 192), null),
            new HaltechSkin { Name = "TFT Orange", Page = Look.Boxes, Accent = C(246, 88, 30), Values = C(245, 245, 245), Dial = C(255, 224, 24), Tint = C(9, 9, 12), Ink = C(245, 245, 245), Zone = C(236, 30, 30), Needle = Red, Lights = new Color[] { C(60, 230, 70), C(255, 214, 30), C(255, 120, 20), C(255, 34, 34) } },
            new HaltechSkin { Name = "KFC", Page = Look.Kfc, Accent = C(214, 14, 40), Values = C(206, 12, 36), Dial = C(18, 16, 16), Tint = C(250, 249, 247), Ink = Black, Zone = C(214, 14, 40), Needle = Red, Shift = C(214, 14, 40), Lights = new Color[] { C(255, 34, 40), C(255, 240, 238), C(255, 34, 40) } },
        };

        // The backgrounds of the half moon: the game's own blue first, then those of other LCDs, then dark TFTs with lit digits.
        public static readonly KeyValuePair<string, Color[]>[] MoonColours =
        {
            MoonOf("Blue (as in the game)", C(14, 168, 192), Black), MoonOf("Olive (McLaren F1 GTR)", C(168, 174, 70), Black), MoonOf("Green", C(96, 200, 84), Black),
            MoonOf("Amber", C(255, 164, 28), Black), MoonOf("Orange", C(255, 104, 20), Black), MoonOf("Red", C(226, 40, 34), Black),
            MoonOf("Violet", C(158, 104, 236), Black), MoonOf("White", C(226, 232, 236), Black), MoonOf("Grey", C(150, 160, 156), Black),
            MoonOf("Black, white digits", C(10, 11, 13), C(240, 242, 245)), MoonOf("Black, blue digits", C(8, 10, 14), C(60, 190, 255)),
            MoonOf("Black, green digits", C(8, 11, 9), C(70, 240, 90)), MoonOf("Black, amber digits", C(12, 9, 6), C(255, 160, 30)), MoonOf("Black, red digits", C(12, 7, 7), C(255, 50, 40)),
        };

        private static KeyValuePair<string, Color[]> MoonOf(string name, Color back, Color ink)
        {
            return new KeyValuePair<string, Color[]>(name, new Color[] { back, ink });
        }

        // The half moon with a background; ink: what is on it, null = black or white, whichever is read better.
        public static HaltechSkin Moon(Color back, Color? ink)
        {
            bool dark = (0.3 * back.R) + (0.59 * back.G) + (0.11 * back.B) < 70;
            Color on = ink ?? (dark ? C(240, 242, 245) : Black), green = C(40, 230, 60), amber = C(255, 176, 20), red = C(255, 36, 36);
            return new HaltechSkin { Name = "Race LCD (half moon)", Page = Look.Moon, Tint = back, Ink = on, Values = on, Accent = on, Dial = on, Zone = Red, Needle = on, Lights = new Color[] { green, green, amber, red, red } };
        }

        private static Color C(int r, int g, int b)
        {
            return Color.FromArgb(r, g, b);
        }

        private static HaltechSkin Make(string name, Color accent, Color values, Color dial, Color ink, Color zone, Color needle, Color tint)
        {
            return new HaltechSkin { Name = name, Accent = accent, Values = values, Dial = dial, Ink = ink, Zone = zone, Needle = needle, Tint = tint };
        }

        private static HaltechSkin OfMotec(string name, Color label, Color bar, Color empty, Color ink)
        {
            return new HaltechSkin { Name = name, Motec = true, Accent = label, Values = C(245, 245, 245), Dial = bar, Tint = empty, Ink = ink, Zone = Red };
        }

        public bool IsOriginal
        {
            get { return this == All[0]; }
        }

        // The writing of the data box and the plate behind the page.
        public Color Text
        {
            get { return this.Light ? this.Values : Color.White; }
        }

        public Color Plate
        {
            get { return this.Light ? Lift(this.Grey(6, 0.5)) : Color.FromArgb(24, 24, 26); }
        }

        // A grey of the page (0-255, as seen) in this skin. down: 0 at the top of the page, 1 at the bottom.
        public Color Grey(double value, double down)
        {
            double r, g, b;
            this.Grey(value / 255, down, 0, out r, out g, out b);
            return C((int) Math.Min(255, r), (int) Math.Min(255, g), (int) Math.Min(255, b));
        }

        private void Grey(double white, double down, double mark, out double r, out double g, out double b)
        {
            Color low = this.Low ?? this.Tint;
            double tr = this.Tint.R + (down * (low.R - this.Tint.R)), tg = this.Tint.G + (down * (low.G - this.Tint.G)), tb = this.Tint.B + (down * (low.B - this.Tint.B));
            if (this.Light)
            {
                // the greys the other way round: panels (0.1-0.25) light, labels dark
                double t = Math.Max(0, Math.Min(1, (white - 0.05) / 0.8)), shade = 1 - (0.25 * Math.Min(1, t * 2));
                r = (tr * shade * (1 - t)) + (this.Values.R * t);
                g = (tg * shade * (1 - t)) + (this.Values.G * t);
                b = (tb * shade * (1 - t)) + (this.Values.B * t);
                return;
            }
            // the darker greys are the panels and take the tint, the lighter ones are the labels and stay white
            double k = Math.Max(0, Math.Min(1, (0.75 - white) / 0.35)), lit = white;
            if (this.Pattern == Back.Carbon)
            {
                lit *= 1 + (0.45 * mark * k);
            }
            r = lit * (255 + (k * (tr - 255)));
            g = lit * (255 + (k * (tg - 255)));
            b = lit * (255 + (k * (tb - 255)));
            if (this.Pattern == Back.Grid && mark > 0)
            {
                r += (this.Accent.R * 0.28 * k) * mark;
                g += (this.Accent.G * 0.28 * k) * mark;
                b += (this.Accent.B * 0.28 * k) * mark;
            }
        }

        // The pattern at a pixel of the background: -1 to 1. None on the bars' frames (they are pictures of their own, used at
        // several places) nor on the dial.
        private double Mark(int x, int y)
        {
            int dx = x - 512, dy = y - 256;
            if (this.Pattern == Back.Plain || (x >= 84 && x < 132) || (x >= 892 && x < 940) || (dx * dx) + (dy * dy) < 252 * 252)
            {
                return 0;
            }
            if (this.Pattern == Back.Grid)
            {
                return (x % 16 == 4 || y % 16 == 4) ? 1 : 0;
            }
            // twill: each row of threads one step further
            return (((x / 4) + (y / 4)) % 4 < 2) ? ((x % 4 == 0 || y % 4 == 3) ? 0.3 : 1) : -1;
        }

        // A text's colour in the page's file, lighter than it is seen.
        public static Color Lift(Color c)
        {
            return Color.FromArgb(Lift(c.R), Lift(c.G), Lift(c.B));
        }

        private static int Lift(double v)
        {
            return (int) Math.Round(255 * Math.Pow(Math.Max(0, Math.Min(255, v)) / 255, 1 / 1.6));
        }

        // The colours of a picture of the page (32 bit pixels, as in the file).
        public void Paint(string picture, int[] pixels, int width)
        {
            string name = picture.Substring(picture.IndexOf('_') + 1);
            Color[] from = { Color.White, Yellow, Red }, to = { Color.White, this.Accent, this.Zone };
            bool panels = false;
            if (name.StartsWith("light_", StringComparison.Ordinal))
            {
                int step = name["light_".Length] - '0';
                from = new Color[] { Color.White, LightDrawn, C(0, 0, 255) };      // blue: only to have three
                to = new Color[] { Color.White, (this.Lights == null) ? LightsOf[step] : this.Lights[Math.Min(2, step / 3)], C(0, 0, 255) };
                if (name.EndsWith("_off", StringComparison.Ordinal))
                {
                    Color off = Lift(C(10 + (to[1].R / 9), 10 + (to[1].G / 9), 10 + (to[1].B / 9)));
                    for (int i = 0; i < pixels.Length; i++)
                    {
                        pixels[i] = (pixels[i] & unchecked((int) 0xFF000000)) | (off.ToArgb() & 0xFFFFFF);
                    }
                    return;
                }
            }
            else if (name == "needle")
            {
                from[2] = NeedleRed;
                to[2] = this.Needle;
            }
            else if (name == "shift")
            {
                from[2] = ShiftRed;
                to[2] = this.Shift;
            }
            else if (name == "slash")
            {
                to[1] = this.Values;
            }
            else if (name == "background" || name == "databox" || name == "segments")
            {
                panels = true;
            }
            else
            {
                return;             // the warning lights are amber in every skin
            }
            double[] back = Inverse(from);
            double[] seen = new double[256];
            for (int v = 0; v < 256; v++)
            {
                seen[v] = 255 * Math.Pow(v / 255.0, 1.6);
            }
            for (int i = 0; i < pixels.Length; i++)
            {
                int x = i % width, y = i / width, rgb = pixels[i] & 0xFFFFFF;
                double r = seen[rgb >> 16], g = seen[(rgb >> 8) & 255], b = seen[rgb & 255];
                double white = (back[0] * r) + (back[1] * g) + (back[2] * b), one = (back[3] * r) + (back[4] * g) + (back[5] * b), two = (back[6] * r) + (back[7] * g) + (back[8] * b);
                double wr = white * 255, wg = wr, wb = wr;
                if (panels)
                {
                    // the data box is the lower middle piece of the background; the bars' frames are at every height
                    double down = (name == "background") ? y / 511.0 : (name == "databox") ? (y + 256) / 511.0 : 0.5;
                    if (this.Low != null && name == "background" && ((x >= 84 && x < 132) || (x >= 892 && x < 940)))
                    {
                        down = 0.5;
                    }
                    double cover = Math.Max(0, Math.Min(1, one + two));     // a grey under a colour is not a panel
                    this.Grey(white, down, (name == "background") ? this.Mark(x, y) : 0, out wr, out wg, out wb);
                    if (this.Light)
                    {
                        wr *= 1 - cover;
                        wg *= 1 - cover;
                        wb *= 1 - cover;
                    }
                }
                pixels[i] = (pixels[i] & unchecked((int) 0xFF000000)) | (Lift(wr + (one * to[1].R) + (two * to[2].R)) << 16) | (Lift(wg + (one * to[1].G) + (two * to[2].G)) << 8) | Lift(wb + (one * to[1].B) + (two * to[2].B));
            }
        }

        // How much of each of the three colours a colour is made of.
        private static double[] Inverse(Color[] c)
        {
            double a = c[0].R, b = c[1].R, d = c[2].R, e = c[0].G, f = c[1].G, g = c[2].G, h = c[0].B, i = c[1].B, j = c[2].B;
            double det = (a * ((f * j) - (g * i))) - (b * ((e * j) - (g * h))) + (d * ((e * i) - (f * h)));
            return new double[]
            {
                ((f * j) - (g * i)) / det, ((d * i) - (b * j)) / det, ((b * g) - (d * f)) / det,
                ((g * h) - (e * j)) / det, ((a * j) - (d * h)) / det, ((d * e) - (a * g)) / det,
                ((e * i) - (f * h)) / det, ((b * h) - (a * i)) / det, ((a * f) - (b * e)) / det,
            };
        }

        public override string ToString()
        {
            return this.Name;
        }
    }
}
