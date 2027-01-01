namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Drawing.Drawing2D;
    using System.Drawing.Imaging;
    using System.IO;
    using System.Linq;
    using N = ForzaStudio.AnarkDash.Node;
    using T = ForzaStudio.AnarkFbf.RecordType;

    // The car's own digital dash and the piece of the page its screens show (user 2026-12-26: "non possiamo tenere il digital dash
    // originale ed aggiungere a quello il haltech?"; for every car since 2026-12-31). The game has one page per car: the own dash goes
    // to its left edge, the Haltech page beside it, and every screen reads its own piece (HaltechScreen.ShowOwn, Frame).
    internal sealed class HaltechOwn
    {
        private const float Gap = 4, Least = 0.5f;      // the display is never smaller than half: a wide own dash shrinks instead

        public byte[] Fbf, Bgf, Bsg;                    // in the form of the car's game
        public readonly Dictionary<string, byte[]> Pictures = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);     // name.xds
        public CarbinModel Cockpit;         // with the own screens as the game has them (FM4's form)
        public float Shift, Size;           // the own dash: page units it moves by across, once at its size (1 = as it was)
        public float Scale, X;              // the Haltech page: its size, the place of its middle (its height is the page's middle)

        public bool InCar = true;           // the pictures go with the page, in the car's folder; FM3's stay where the game has them

        // From the car's files as the game has them (or the open ones, while the page is still the car's): read gives a file by its name in
        // the car's folder, null when there is none. Null when the car has no dash or no screen of its own.
        public static HaltechOwn From(Func<string, byte[]> read, string car)
        {
            string stem = "digitalgauge/dash_" + car.ToLowerInvariant();
            return From(read(stem + ".fbf"), read(stem + ".bgf"), read(stem + ".bsg"), read(car.ToLowerInvariant() + "_cockpit.carbin"), delegate(string path)
            {
                return read("digitalgauge/" + Path.GetFileNameWithoutExtension(path.Replace('/', '\\')).ToLowerInvariant() + ".xds");
            });
        }

        // An FM3 car's: the game keeps it in Media\DigitalGauges\<name>.zip (List_DigitalGauges) and its pictures in Media\UI\Textures.zip.
        public static HaltechOwn FromFm3(string root, string gauge, string car, byte[] cockpit)
        {
            string media = Path.Combine(root, "Media"), file = Path.Combine(Path.Combine(media, "DigitalGauges"), gauge + ".zip"), pictures = Path.Combine(Path.Combine(media, "UI"), "Textures.zip");
            if (!File.Exists(file) || cockpit == null)
            {
                return null;
            }
            ForzaZip zip = new ForzaZip(file), textures = File.Exists(pictures) ? new ForzaZip(pictures) : null;
            List<string> stems = zip.Entries.Where(e => e.Name.EndsWith(".fbf", StringComparison.OrdinalIgnoreCase)).Select(e => e.Name.Substring(0, e.Name.Length - 4)).ToList();
            string stem = stems.Find(s => Path.GetFileName(s).Equals("dash_" + car, StringComparison.OrdinalIgnoreCase)) ?? stems.Find(s => Path.GetFileName(s).Equals(gauge, StringComparison.OrdinalIgnoreCase))
                ?? ((stems.Count == 1) ? stems[0] : null);
            Func<string, byte[]> read = delegate(string end)
            {
                ForzaZip.Entry entry = (stem == null) ? null : zip.Find(stem + end);
                return (entry == null) ? null : zip.Read(entry);
            };
            HaltechOwn own = From(read(".fbf"), read(".bgf"), read(".bsg"), cockpit, delegate(string path)
            {
                const string Ui = @"GAME:\MEDIA\UI\TEXTURES\";
                ForzaZip.Entry texture = (textures == null || !path.StartsWith(Ui, StringComparison.OrdinalIgnoreCase)) ? null : textures.Find(Path.ChangeExtension(path.Substring(Ui.Length).Replace('\\', '/'), ".xds"));
                return (texture == null) ? null : CarPort.ConvertMotorsport3Texture(textures.Read(texture), texture.Name);
            });
            if (own != null)
            {
                own.InCar = false;
            }
            return own;
        }

        // picture: a texture of the dash by the path its record has, null when it is not there.
        private static HaltechOwn From(byte[] fbf, byte[] bgf, byte[] bsg, byte[] cockpit, Func<string, byte[]> picture)
        {
            if (fbf == null || bgf == null || bsg == null || cockpit == null)
            {
                return null;
            }
            HaltechOwn own = new HaltechOwn();
            own.Fbf = fbf;
            own.Bgf = bgf;
            own.Bsg = bsg;
            own.Cockpit = new CarbinModel(GameForm.ToMotorsport4(cockpit));
            if (!HaltechScreen.HasOwnScreens(own.Cockpit))
            {
                return null;
            }
            foreach (AnarkFbf.Record record in AnarkFbf.Read(own.Fbf).Records)
            {
                if (record.Type != T.Image)
                {
                    continue;
                }
                string name = Path.GetFileNameWithoutExtension(record.Path.Replace('/', '\\')).ToLowerInvariant() + ".xds";
                byte[] data = own.Pictures.ContainsKey(name) ? null : picture(record.Path);
                if (data != null)
                {
                    own.Pictures[name] = data;
                }
            }
            RectangleF window = HaltechScreen.OwnWindow(own.Cockpit);
            if (window.Width <= 0 || window.Width > HaltechScreen.PageWidth * 1.1f)
            {
                return null;
            }
            float free = HaltechScreen.PageWidth - (2 * Gap);
            own.Scale = Math.Max(Least, Math.Min(1, (free - window.Width) / HaltechScreen.ViewWidth));
            own.Size = Math.Min(1, (free - (own.Scale * HaltechScreen.ViewWidth)) / window.Width);
            own.Shift = Gap - (HaltechScreen.PageWidth / 2) - (window.Left * own.Size);
            own.X = (HaltechScreen.PageWidth / 2) - 0.5f - (own.Scale * HaltechScreen.ViewWidth / 2);
            return own;
        }
    }

    // The page of two dashes: the car's own scene stays as it is and the Haltech one is grafted on its layer. The game writes a value to
    // one element only. What both dashes show: a gauge of the display goes inside the car's own (the same range of values, Fit), the speed
    // and the gear come from the game's other value for them (StepSpeed, StepGear); the rest stays on the car's own dash alone (Left).
    internal sealed partial class HaltechDash
    {
        private const float PictureWidth = 1280, KeptWidth = 1066.667f;     // the pictures over the whole page, the piece the display shows
        private const int LowGear = -1, HighGear = 7;                       // reverse, neutral, then the gears
        private const double KmPerMile = 1.609344;
        private const string Bar = "CONTROL_PROGRESS_BAR_", Ours = "HALTECH_";
        private readonly HaltechOwn own;
        private double topSpeed;                                            // km/h at the end of the stepped speed

        // What the display does not show because the car's own dash has it, in words.
        public readonly List<string> Left = new List<string>();

        // Values low..high of the display's gauge on the car's own one, which goes from Low to High.
        private sealed class Range
        {
            public double From, To, Low, High;

            public Range(double from, double to, double low, double high)
            {
                this.From = from;
                this.To = to;
                this.Low = low;
                this.High = high;
            }
        }

        // Own dash and Haltech page together: called when the Haltech page is made.
        private void Join()
        {
            AnarkDash host = new AnarkDash(AnarkFbf.Read(this.own.Fbf), AnarkBgf.Read(this.own.Bgf), AnarkBsg.Read(this.own.Bsg));
            Check(host.Bgf.TailEditable && d.Bgf.TailEditable, "the dash of this car is not understood");
            if (Used(host, "TEXT_GEAR"))
            {
                this.StepGear();
            }
            // a dash in miles: the display's own numbers stay in km/h
            bool miles = Number(host, "LIST_SPEED_UNIT") == 0 && (Used(host, Bar + "SPEED") || Used(host, "TEXT_ODOMETER") || Used(host, "TEXT_TRIPMETER"));
            if (Used(host, "TEXT_SPEED") || miles)
            {
                this.StepSpeed(Number(host, "LIST_SPEED_UNIT") == 0);
            }
            this.CutWide();

            // where every value of the display goes
            Dictionary<string, uint> feeds = new Dictionary<string, uint>();
            Dictionary<string, Range> fits = new Dictionary<string, Range>();
            HashSet<uint> without = new HashSet<uint>();
            foreach (string name in d.Nodes[1].Element.Properties.Where(p => p.Kind == AnarkBgf.ValueKind.String && p.Name != null).Select(p => p.Name.Split(' ')[0]).ToList())
            {
                N to = Target(d, name);
                if (to == null)
                {
                    continue;
                }
                Range fit = null;
                bool gauge = to.Element.Type == AnarkBgf.ElementType.Component && to.Parent == Layer(d), used = Used(host, name);
                if (Parameter(host, name) != null && !(used && !gauge) && !OtherUnit(host, name) && (!used || (fit = this.Fit(host, to, name)) != null))
                {
                    feeds[name] = to.Element.Id;
                    if (used)
                    {
                        fits[name] = fit;
                    }
                    continue;
                }
                this.Leave(name);
                Check(d.SetTarget(d.Nodes[1], Con(name), "Scene.UIContract"), name + " off");
                if (gauge)
                {
                    without.Add(to.Element.Id);
                }
                else
                {
                    Drop(to);
                }
            }
            foreach (KeyValuePair<string, string> slash in new Dictionary<string, string> { { "TEXT_RACE_POSITION", "TEXT_PLACE_SLASH" }, { "TEXT_CURRENT_LAP", "TEXT_LAP_SLASH" } })
            {
                N line = feeds.ContainsKey(slash.Key) ? null : d.Nodes.FirstOrDefault(n => n.Record != null && n.Record.Type == T.Model && n.Name == slash.Value);
                if (line != null)
                {
                    Drop(line);
                }
            }

            foreach (N child in Layer(host).Children.Where(Seen))
            {
                Move(host, child, this.own.Size, this.own.Shift, 0);
            }
            foreach (N child in Layer(d).Children.Where(Seen))
            {
                CheckStill(d, child);
                // in front of the own dash: its needles reach further than its screen does
                Move(d, child, this.own.Scale, this.own.X, -100);
                if (Layer(host).Children.Any(n => n.Name == child.Name))
                {
                    Rename(child, Ours + child.Name);
                }
            }
            host.Update();
            d.Update();
            this.LikeHost(host.Fbf);

            uint hostLayer = Layer(host).Element.Id;
            Dictionary<uint, uint> ids = new Dictionary<uint, uint>();
            HashSet<uint> grafted = new HashSet<uint>(without);
            foreach (KeyValuePair<string, Range> each in fits)
            {
                N mine = ById(feeds[each.Key]), group = mine.Children.Single(n => n.Record != null), gauge = Target(host, each.Key);
                float x, y, z, sx, sy;
                Check(Where(gauge, out x, out y, out z, out sx, out sy), "the car's own " + each.Key);
                float[] m = mine.Base.Values, p = group.Base.Values;
                Pos(group, (m[0] + (p[0] * m[6]) - x) / sx, (m[1] + (p[1] * m[7]) - y) / sy, m[2] + p[2] - z);
                Scale(group, m[6] * p[6] / sx, m[7] * p[7] / sy);
                Rename(group, Ours + each.Key.Substring(each.Key.LastIndexOf('_') + 1));
                grafted.Add(mine.Element.Id);
                feeds.Remove(each.Key);
                host = Graft(host, d, group, gauge.Element.Id, ids, each.Value);
            }
            foreach (N child in Layer(d).Children.Where(Seen).ToList())
            {
                if (!grafted.Contains(child.Element.Id))
                {
                    host = Graft(host, d, child, hostLayer, ids, null);
                }
            }

            // the ranges of what the car's own dash does not use
            bool tach = Used(host, Bar + "TACH"), boost = Used(host, Bar + "BOOST");
            this.Give(host, !tach, "LONG_MAX_TACH");
            this.Give(host, !tach && !Used(host, "TEXT_TACH"), "LIST_TACH_UNIT");
            this.Give(host, !Used(host, "TEXT_FUEL"), "FLOAT_MAX_FUEL");
            this.Give(host, !boost, "FLOAT_MIN_BOOST", "FLOAT_MAX_BOOST");
            this.Give(host, !boost && !Used(host, "TEXT_BOOST"), "LIST_BOOST_UNIT");
            this.Give(host, !Used(host, Bar + "GEAR"), "LONG_MIN_GEAR", "LONG_MAX_GEAR");
            this.Give(host, !Used(host, Bar + "SPEED"), "LONG_MAX_SPEED");
            this.Give(host, !Used(host, Bar + "SPEED") && !Used(host, "TEXT_SPEED") && !miles, "LIST_SPEED_UNIT");
            foreach (KeyValuePair<string, uint> feed in feeds)
            {
                uint id = ids[feed.Value];
                Check(host.SetTarget(host.Nodes[1], Parameter(host, feed.Key), host.PathOf(host.Nodes.First(n => n.Record != null && n.Element.Id == id))), feed.Key);
            }
            d = host;
            d.Update();
            this.Tidy();
            Check(d.LinkProblems() == 0, "links of the page");
            this.Fbf = d.Fbf.Write();
            this.Bgf = b.Write();
            this.Bsg = d.Bsg.Write();
        }

        private void Give(AnarkDash host, bool free, params string[] names)
        {
            foreach (string name in names)
            {
                AnarkBgf.Property into = Parameter(host, name), from = Parameter(d, name);
                if (free && into != null && from != null)
                {
                    into.Value = from.Value;
                }
            }
        }

        // The display's records in the form of the car's game: the two dashes are one file.
        private void LikeHost(AnarkFbf host)
        {
            byte[] made = null;
            if (host.IsFH2)
            {
                int layers, samples;
                made = CarPortToFh.DashToHorizon(d.Fbf.Write(), b.Write(), null, null, out layers, out samples);
            }
            else if (host.IsFM3)
            {
                List<string> unknown = new List<string>();
                made = Fm3Dash.ToMotorsport3(d.Fbf.Write(), b, path => GameForm.Fm3Picture(this.Car, path), unknown);
                Check(unknown.Count == 0, "Forza Motorsport 3 has no font for " + string.Join(", ", unknown.ToArray()));
            }
            if (made != null)
            {
                d = new AnarkDash(AnarkFbf.Read(made), d.Bgf, d.Bsg);
            }
        }

        private static readonly Dictionary<string, string> Words = new Dictionary<string, string>
        {
            { "TEXT_SPEED", "speed" }, { Bar + "SPEED", "speed" }, { "TEXT_GEAR", "gear" }, { Bar + "GEAR", "gear" }, { "TEXT_TACH", "rpm number" }, { Bar + "TACH", "rpm bar" },
            { "TEXT_FUEL", "fuel number" }, { Bar + "FUEL", "fuel bar" }, { "TEXT_BOOST", "boost number" }, { Bar + "BOOST", "boost bar" }, { "TEXT_CURRENT_LAP_TIME", "lap time" },
            { "TEXT_BEST_LAP_TIME", "best lap" }, { "TEXT_RACE_POSITION", "position" }, { "TEXT_MAX_RACE_POSITION", "position" }, { "TEXT_CURRENT_LAP", "lap" }, { "TEXT_MAX_LAPS", "lap" },
            { "CONTROL_COCKPIT_LIGHT_ABS", "ABS light" }, { "CONTROL_COCKPIT_LIGHT_STM", "STM light" }, { "CONTROL_COCKPIT_LIGHT_TCS", "TCS light" }, { "CONTROL_SHIFT_LIGHTS", "shift lights" }
        };

        private void Leave(string name)
        {
            string word;
            word = Words.TryGetValue(name, out word) ? word : name;
            if (!this.Left.Contains(word))
            {
                this.Left.Add(word);
            }
        }

        private static double Number(AnarkDash dash, string name)
        {
            AnarkBgf.Property p = Parameter(dash, name);
            return (p == null) ? 0 : (p.Kind == AnarkBgf.ValueKind.Float) ? p.Float : (int) p.Value;
        }

        // The boost in the unit of the car's own dash, which the display's figures are not in.
        private static bool OtherUnit(AnarkDash host, string name)
        {
            return (name == "TEXT_BOOST" || name == Bar + "BOOST") && (Used(host, "TEXT_BOOST") || Used(host, Bar + "BOOST")) && Number(host, "LIST_BOOST_UNIT") != 0;
        }

        // How the display's gauge goes inside the car's own; null when it cannot.
        private Range Fit(AnarkDash host, N mine, string name)
        {
            N gauge = Target(host, name);
            float x, y, z, sx, sy;
            if (gauge.Element.Type != AnarkBgf.ElementType.Component || !Where(gauge, out x, out y, out z, out sx, out sy) || mine.Children.Count(n => n.Record != null) != 1
                || !host.Bgf.SlidesOf(gauge.Index).Select(s => s.Label).OrderBy(s => s, StringComparer.Ordinal).SequenceEqual(b.SlidesOf(mine.Index).Select(s => s.Label).OrderBy(s => s, StringComparer.Ordinal)))
            {
                return null;
            }
            Range range = new Range(0, 1, 0, 1);
            if (name == Bar + "TACH")
            {
                range = new Range(0, this.Max, 0, Number(host, "LONG_MAX_TACH"));
            }
            else if (name == Bar + "BOOST")
            {
                range = new Range(Number(d, "FLOAT_MIN_BOOST"), Number(d, "FLOAT_MAX_BOOST"), Number(host, "FLOAT_MIN_BOOST"), Number(host, "FLOAT_MAX_BOOST"));
            }
            else if (name == Bar + "SPEED")
            {
                range = new Range(0, this.topSpeed, 0, Number(host, "LONG_MAX_SPEED") * ((Number(host, "LIST_SPEED_UNIT") == 0) ? KmPerMile : 1));
            }
            else if (name == Bar + "GEAR")
            {
                range = new Range(LowGear, HighGear, Number(host, "LONG_MIN_GEAR"), Number(host, "LONG_MAX_GEAR"));
                if (range.Low > LowGear || range.High < 6)
                {
                    return null;        // most only tell reverse from neutral
                }
            }
            return (range.High > range.Low && range.To > range.From) ? range : null;
        }

        // The node's own space on the page; false when it is turned, there or above. position + R * S * (p - pivot), as AnarkDash.
        private static bool Where(N node, out float x, out float y, out float z, out float sx, out float sy)
        {
            List<N> chain = new List<N>();
            for (N n = node; n != null && n.Record != null && n.Record.Type != T.Layer; n = n.Parent)
            {
                chain.Insert(0, n);
            }
            x = y = z = 0;
            sx = sy = 1;
            foreach (N n in chain)
            {
                if (n.Base == null)
                {
                    return false;
                }
                float[] v = n.Base.Values;
                if (v[3] != 0 || v[4] != 0 || v[5] != 0 || v[8] != 1 || Math.Abs(v[6]) < 0.01f || Math.Abs(v[7]) < 0.01f)
                {
                    return false;
                }
                x += sx * v[0];
                y += sy * v[1];
                z += v[2];
                sx *= v[6];
                sy *= v[7];
                x -= sx * v[9];
                y -= sy * v[10];
                z -= v[11];
            }
            return true;
        }

        // A child of the layer at a size and place of the page: its own values, its tracks and what the slides give it.
        private static void Move(AnarkDash dash, N node, float size, float x, float z)
        {
            float[] v = node.Base.Values;
            Pos(node, (v[0] * size) + x, v[1] * size, v[2] + z);
            Scale(node, v[6] * size, v[7] * size);
            Dictionary<uint, float> plus = new Dictionary<uint, float>();
            foreach (string name in new string[] { "position.x", "position.y", "scale.x", "scale.y" })
            {
                plus[AnarkBgf.HashName(name)] = (name == "position.x") ? x : 0;
            }
            Func<uint, float, uint> to = (bits, add) => Bits((BitConverter.ToSingle(BitConverter.GetBytes(bits), 0) * size) + add);
            float more;
            foreach (AnarkBgf.Track track in dash.Bgf.AnimationTracks.Where(t => t.Element == node.Index))
            {
                if (plus.TryGetValue(track.Hash & 0x07FFFFFF, out more))
                {
                    for (int k = 0; k < track.KeyCount; k++)
                    {
                        track.Keys[(k * 6) + 1] = to(track.Keys[(k * 6) + 1], more);
                        if (k < track.KeyCount - 1)         // the last key has no curve
                        {
                            track.Keys[(k * 6) + 3] = to(track.Keys[(k * 6) + 3], more);
                            track.Keys[(k * 6) + 5] = to(track.Keys[(k * 6) + 5], more);
                        }
                    }
                }
            }
            foreach (uint[] item in dash.Bgf.SlidesOf(AnarkDash.OwnerOf(node.Parent).Index).SelectMany(s => s.Entries).Where(e => e.Index == node.Index).SelectMany(e => e.Items))
            {
                if (plus.TryGetValue(item[0] & 0x07FFFFFF, out more))
                {
                    item[1] = to(item[1], more);
                }
            }
        }

        private static AnarkBgf.Property Parameter(AnarkDash dash, string name)
        {
            return dash.Nodes[1].Element.Properties.Find(p => p.Name != null && p.Name.Split(' ')[0] == name);
        }

        // The element a value of the game goes to; null when the dash does not use it.
        private static N Target(AnarkDash dash, string channel)
        {
            AnarkBgf.Property p = Parameter(dash, channel);
            string path = (p == null) ? null : dash.Bgf.GetString(p);
            return (path == null || !path.StartsWith("parent.", StringComparison.Ordinal)) ? null : dash.Nodes.FirstOrDefault(n => n.Record != null && n != dash.Root && dash.PathOf(n) == path);
        }

        private static bool Used(AnarkDash dash, string channel)
        {
            return Target(dash, channel) != null;
        }

        private static N Layer(AnarkDash dash)
        {
            return dash.Root.Children.Single(n => n.Record != null && n.Record.Type == T.Layer);
        }

        private static bool Seen(N node)
        {
            return node.Base != null && node.Record.Type != T.Light && node.Record.Type != T.Camera;
        }

        // Nothing but its own values places the node: no track and no slide does.
        private static void CheckStill(AnarkDash dash, N node)
        {
            Check(!dash.Bgf.AnimationTracks.Any(t => t.Element == node.Index), node.Name + " is animated");
            HashSet<uint> place = new HashSet<uint>(new string[] { "position.x", "position.y", "position.z", "scale.x", "scale.y" }.Select(p => AnarkBgf.HashName(p)));
            Check(!dash.Bgf.SlidesOf(AnarkDash.OwnerOf(node.Parent).Index).Any(s => s.Entries.Any(e => e.Index == node.Index && e.Items.Any(i => place.Contains(i[0] & 0x07FFFFFF)))), node.Name + " is placed by a slide");
        }

        // A gauge without pictures at the place of a text, for its values one lit at a time. Its group, empty but for the copy's old pieces (old).
        private uint StepGauge(string name, N text, out List<string> old)
        {
            float x, y, z, sx, sy;
            Check(Where(text.Parent, out x, out y, out z, out sx, out sy) && sx == 1 && sy == 1, "place of " + text.Name);
            Clone(NodeAt("METER_BOOST"), name);
            old = NodeAt(name + ".Group").Children.Select(n => n.Name).ToList();
            Pos(NodeAt(name), x, y, z);
            Pos(NodeAt(name + ".Group"), 0, 0, 0);
            return b.SlidesOf(NodeAt(name).Index).Last().Duration;
        }

        // The gauge in place of the text: channel now moves it.
        private void StepDone(string name, List<string> old, uint like, string text, string channel)
        {
            foreach (string piece in old)
            {
                DropPath(name + ".Group." + piece);
            }
            Check(d.SetTarget(d.Nodes[1], Con(text), "Scene.UIContract"), text + " off");
            Drop(ById(like));
            Feed(channel, NodeAt(name));
        }

        // The gear as texts of a gauge the game moves by the gear, one lit at a time, as the game's own cars have it
        // (GUM_ApolloS_10: -1..6 over the whole PROGRESS slide). In place of the gear text, which goes.
        private void StepGear()
        {
            uint like = Target(d, "TEXT_GEAR").Element.Id;
            List<string> old;
            uint end = this.StepGauge("METER_GEAR", ById(like), out old);
            float step = end / (float) (HighGear - LowGear);
            for (int gear = LowGear; gear <= HighGear; gear++)
            {
                string shown = (gear < 0) ? "R" : (gear == 0) ? "N" : gear.ToString(System.Globalization.CultureInfo.InvariantCulture);
                N n = AddText(NodeAt("METER_GEAR.Group"), ById(like), "GEAR_" + ((gear == 0) ? "0" : shown));
                Check(d.SetText(n, shown), "gear text");
                float middle = (gear - LowGear) * step;
                Fade(n, Lit(new List<float[]> { new float[] { (gear == LowGear) ? 0 : middle - (step / 2), (gear == HighGear) ? end : middle + (step / 2) } }, end));
            }
            this.StepDone("METER_GEAR", old, like, "TEXT_GEAR", Bar + "GEAR");
            Con("LONG_MIN_GEAR").Value = unchecked((uint) LowGear);
            Con("LONG_MAX_GEAR").Value = HighGear;
        }

        // The speed as three digits of a gauge the game moves by the speed. The units are one text per digit and hundred: no track of
        // the game's own dashes has more than 47 keys. miles: the unit of the car's own dash; the digits are km/h all the same.
        private void StepSpeed(bool miles)
        {
            uint top = miles ? 300u : 480u;
            this.topSpeed = miles ? top * KmPerMile : top;
            uint like = Target(d, "TEXT_SPEED").Element.Id;
            N text = ById(like);
            float size = text.Element.Find("size").Float, x = text.Base.Values[0], wide = 0.746f * size * text.Base.Values[6];     // a digit of dg1_arial bold
            uint align = text.Element.Find("horzalign").Value;
            float first = (align == 0) ? x + (wide / 2) : (align == 1) ? x - wide : x - (2.5f * wide);
            List<string> old;
            uint end = this.StepGauge("METER_SPEED", text, out old);
            float unit = (float) (end / this.topSpeed);
            int last = (int) Math.Ceiling(this.topSpeed);
            for (int place = 0; place < 3; place++)
            {
                int each = (place == 0) ? 100 : (place == 1) ? 10 : 1;
                for (int part = 0; part * 100 <= ((place == 2) ? last : 0); part++)
                {
                    for (int digit = 0; digit < 10; digit++)
                    {
                        List<float[]> lit = new List<float[]>();
                        for (int from = digit * each; from <= last; from += each * 10)
                        {
                            // no zeros in front, and the units by their hundred
                            if ((place < 2 && digit == 0 && from < each * 10) || (place == 2 && from / 100 != part))
                            {
                                continue;
                            }
                            lit.Add(new float[] { (from == 0) ? 0 : from * unit, Math.Min(end, (from + each) * unit) });
                        }
                        if (lit.Count == 0)
                        {
                            continue;
                        }
                        N n = AddText(NodeAt("METER_SPEED.Group"), ById(like), "SPEED_" + each + "_" + part + "_" + digit);
                        Check(d.SetText(n, digit.ToString(System.Globalization.CultureInfo.InvariantCulture)), "speed text");
                        n.Element.Find("horzalign").Value = 1;
                        W32(n.Record.TextTail, 4, 1);
                        Put(n, "position.x", first + (place * wide));
                        Fade(n, Lit(lit, end));
                    }
                }
            }
            this.StepDone("METER_SPEED", old, like, "TEXT_SPEED", Bar + "SPEED");
            Con("LONG_MAX_SPEED").Value = top;
        }

        // Keys of an opacity that is full between each from and to (0..end).
        private static List<float[]> Lit(List<float[]> ranges, uint end)
        {
            List<float[]> keys = new List<float[]>();
            foreach (float[] range in ranges)
            {
                float from = (float) Math.Round(range[0]), to = (float) Math.Round(range[1]);
                if (from <= 0)
                {
                    keys.Add(new float[] { 0, 100 });
                }
                else
                {
                    if (keys.Count == 0)
                    {
                        keys.Add(new float[] { 0, 0 });
                    }
                    keys.Add(new float[] { from - 1, 0 });
                    keys.Add(new float[] { from + 1, 100 });
                }
                if (to < end)
                {
                    keys.Add(new float[] { to - 1, 100 });
                    keys.Add(new float[] { to + 1, 0 });
                }
            }
            return keys;
        }

        // The pictures as wide as the page end where the display does: beside them is the car's own dash (their files: PictureOf).
        private void CutWide()
        {
            foreach (N model in d.Nodes.Where(n => n.Record != null && n.Record.Type == T.Model && n.Base != null && Math.Abs(n.Base.Values[6] - (PictureWidth / 100)) < 0.01f))
            {
                Scale(model, KeptWidth / 100, model.Base.Values[7]);
            }
        }

        // The middle of a picture that goes over the whole page, as large as the picture was.
        private static Bitmap Cut(Bitmap picture)
        {
            Bitmap cut = new Bitmap(picture.Width, picture.Height, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(cut))
            using (ImageAttributes edge = new ImageAttributes())
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.CompositingMode = CompositingMode.SourceCopy;
                edge.SetWrapMode(WrapMode.TileFlipXY);
                float wide = picture.Width * KeptWidth / PictureWidth;
                g.DrawImage(picture, new PointF[] { new PointF(0, 0), new PointF(picture.Width, 0), new PointF(0, picture.Height) },
                    new RectangleF((picture.Width - wide) / 2, 0, wide, picture.Height), GraphicsUnit.Pixel, edge);
            }
            picture.Dispose();
            return cut;
        }

        #region Graft

        // The references of the slides as the tracks and actions themselves, so that both lists can change.
        private static Dictionary<AnarkBgf.SlideEntry, List<KeyValuePair<uint, object>>> References(AnarkBgf file)
        {
            List<AnarkBgf.EventAction> actions = file.AllActions();
            Dictionary<AnarkBgf.SlideEntry, List<KeyValuePair<uint, object>>> all = new Dictionary<AnarkBgf.SlideEntry, List<KeyValuePair<uint, object>>>();
            foreach (AnarkBgf.SlideEntry entry in file.Slides.SelectMany(s => s.Entries))
            {
                all[entry] = entry.Refs.Select(r => new KeyValuePair<uint, object>(r & 0xFFFF0000, ((r >> 24) == 0) ? (object) file.AnimationTracks[(int) (r & 0xFFFF)] : actions[(int) (r & 0xFFFF)])).ToList();
            }
            return all;
        }

        // A subtree of another dash, with its gauges, behaviours, tracks, events and slides, as the last child of a layer or a
        // gauge of this one. What its old gauge moved, the new one moves over the whole length of its own slide; range: its values on
        // the new gauge's PROGRESS, which may go from and to others. ids: old -> new.
        private static AnarkDash Graft(AnarkDash host, AnarkDash from, N root, uint parentId, Dictionary<uint, uint> ids, Range range)
        {
            AnarkBgf a = host.Bgf, g = from.Bgf;
            N parent = host.Nodes.First(n => n.Record != null && n.Element.Id == parentId);
            int first = root.Index, count = from.Subtree(root).Count, last = first + count, at = parent.Index + host.Subtree(parent).Count, off = at - first;
            Check(from.Subtree(root).Max() == last - 1, "order of " + root.Name);
            Predicate<long> inside = i => i >= first && i < last;
            int hostOwner = AnarkDash.OwnerOf(parent).Index, oldOwner = AnarkDash.OwnerOf(root.Parent).Index;
            List<AnarkBgf.Slide> hostSlides = a.SlidesOf(hostOwner), oldSlides = g.SlidesOf(oldOwner);
            // the slide of the old gauge each slide of the new one takes: of the same name; the scene has one, whatever its name
            int[] like = hostSlides.Select((s, i) => (range != null) ? oldSlides.FindIndex(o => o.Label == s.Label) : (i == 0) ? 0 : oldSlides.Count - 1).ToArray();
            Check(hostSlides.Count > 0 && oldSlides.Count > 1 && !like.Contains(-1), "slides of " + parent.Name);
            // the game plays the last one (PROGRESS): its length counts
            uint length = hostSlides.Last().Duration;
            bool other = hostSlides.Where((s, i) => i > 0 && s.Duration != oldSlides[like[i]].Duration).Any() || (range != null && (range.From != range.Low || range.To != range.High));
            HashSet<int> moved = new HashSet<int>(oldSlides.SelectMany(s => s.Entries).Select(e => (int) e.Index).Where(i => inside(i)));      // moved by the outer gauge
            Dictionary<AnarkBgf.SlideEntry, List<KeyValuePair<uint, object>>> hostRefs = References(a), oldRefs = References(g);

            uint id = Math.Max(Math.Max(host.Fbf.Records.Max(r => r.Id), a.Elements.Max(e => e.Id)), host.Bsg.Nodes.Max(n => n.Id));
            uint endtime = AnarkBgf.HashName("endtime");
            List<AnarkBgf.Element> added = new List<AnarkBgf.Element>();
            List<KeyValuePair<int, AnarkFbf.Record>> records = new List<KeyValuePair<int, AnarkFbf.Record>>();
            Func<uint, uint> text = delegate(uint s)
            {
                a.Strings.Add(g.Strings[(int) s]);
                return (uint) a.Strings.Count - 1;
            };
            for (int i = first; i < last; i++)
            {
                AnarkBgf.Element old = g.Elements[i], copy = old.Copy();
                copy.Parent = (i == first) ? parent.Index : old.Parent + off;
                foreach (AnarkBgf.Property p in copy.Properties)
                {
                    if (p.Kind == AnarkBgf.ValueKind.String)
                    {
                        p.Value = text(p.Value);
                    }
                    else if (other && moved.Contains(i) && p.NameHash == endtime)
                    {
                        p.Value = length;
                    }
                }
                added.Add(copy);
                if (old.Type == AnarkBgf.ElementType.Behaviour)
                {
                    continue;
                }
                copy.Id = ids[old.Id] = ++id;
                AnarkFbf.Record record = from.Fbf.Find(old.Id), into = record.Copy();
                into.Id = id;
                if (into.Type == T.Image)
                {
                    into.Owner = ids[record.Owner];
                }
                if (into.Type == T.Material)
                {
                    AnarkFbf.SetModelOf(into, ids[AnarkFbf.ModelOf(record)]);
                }
                if (into.Type == T.Model)
                {
                    W32(into.Body, 0, (uint) host.Fbf.CloneMesh(from.Fbf, AnarkFbf.MeshOf(record)));
                }
                records.Add(new KeyValuePair<int, AnarkFbf.Record>(from.Fbf.Records.IndexOf(record), into));
                if (into.Type == T.Material || into.Type == T.Image)
                {
                    host.Bsg.AddToTable(id, (byte) ((into.Type == T.Material) ? 6 : 7));
                    continue;
                }
                AnarkBsg.Node place = from.Bsg.Find(old.Id);
                Check(place != null, "place of " + record.Name);
                place = place.Copy();
                place.Id = id;
                AnarkBsg.Node under = host.Bsg.Find((i == first) ? parentId : ids[g.Elements[old.Parent].Id]);
                Check(under != null, "place above " + record.Name);
                place.Parent = host.Bsg.Nodes.IndexOf(under);
                host.Bsg.Nodes.Add(place);
            }
            // a group's record comes after those of its children, the layer's before them
            records.Sort((p, q) => p.Key.CompareTo(q.Key));
            host.Fbf.Records.InsertRange(host.Fbf.Records.IndexOf((parent.Record.Type == T.Layer) ? host.Root.Record : parent.Record), records.Select(p => p.Value));
            host.Fbf.RepackMeshes();

            // the tail
            a.InsertElements(at, added);
            Dictionary<object, object> copyOf = new Dictionary<object, object>();
            List<AnarkBgf.Track> tracks = a.AnimationTracks.ToList();
            foreach (AnarkBgf.Track track in g.AnimationTracks.Where(t => inside(t.Element)))
            {
                AnarkBgf.Track copy = track.Copy();
                if (other && moved.Contains(copy.Element))
                {
                    int slide = oldSlides.FindIndex(1, x => x.Entries.Any(e => oldRefs[e].Any(p => p.Value == track))), into = Array.FindIndex(like, 1, x => x == slide);
                    Check(slide > 0 && into > 0, "slide of " + root.Name);
                    Retime(copy, oldSlides[slide].Duration, hostSlides[into].Duration, (oldSlides[slide].Label == "PROGRESS") ? range : null);
                }
                copy.Element += off;
                copyOf[track] = copy;
                tracks.Add(copy);
            }
            foreach (AnarkBgf.EventGroup events in g.EventGroups)
            {
                List<AnarkBgf.EventAction> actions = events.Events.SelectMany(e => e.Actions).ToList();
                if (!inside(events.Owner))
                {
                    Check(!actions.Any(x => inside(x.Target) || inside(x.Context)), "events of " + root.Name);
                    continue;
                }
                Check(actions.All(x => inside(x.Target) && inside(x.Context)), "events of " + root.Name);
                AnarkBgf.EventGroup copy = new AnarkBgf.EventGroup { Owner = events.Owner + off };
                foreach (AnarkBgf.Event e in events.Events)
                {
                    AnarkBgf.Event ev = new AnarkBgf.Event { Hash = e.Hash };
                    foreach (AnarkBgf.EventAction x in e.Actions)
                    {
                        AnarkBgf.EventAction act = new AnarkBgf.EventAction { Target = x.Target + off, Context = x.Context + off, Command = x.Command, Arg1 = x.Arg1, Arg2 = x.Arg2 };
                        copyOf[x] = act;
                        ev.Actions.Add(act);
                    }
                    copy.Events.Add(ev);
                }
                a.EventGroups.Add(copy);
            }
            a.EventGroups = a.EventGroups.OrderBy(e => e.Owner).ToList();
            foreach (AnarkBgf.DeclaredEvents declared in g.Declared.Where(x => inside(x.Element)))
            {
                a.Declared.Add(new AnarkBgf.DeclaredEvents { Element = declared.Element + off, Strings = declared.Strings.Select(s => (int) text((uint) s)).ToList() });
            }
            a.Declared = a.Declared.OrderBy(x => x.Element).ToList();
            Func<AnarkBgf.SlideEntry, AnarkBgf.SlideEntry> entryCopy = delegate(AnarkBgf.SlideEntry e)
            {
                AnarkBgf.SlideEntry copy = new AnarkBgf.SlideEntry { Index = (uint) (e.Index + off), Flag = e.Flag };
                foreach (uint[] item in e.Items)
                {
                    uint[] value = (uint[]) item.Clone();
                    if (other && moved.Contains((int) e.Index) && (value[0] & 0x07FFFFFF) == endtime)
                    {
                        value[1] = length;
                    }
                    copy.Items.Add(value);
                }
                hostRefs[copy] = oldRefs[e].Select(r => new KeyValuePair<uint, object>(r.Key, copyOf[r.Value])).ToList();
                return copy;
            };
            for (int s = 0; s < hostSlides.Count; s++)
            {
                // SlidesOf gave the same objects: their entries moved with InsertElements
                hostSlides[s].Entries.AddRange(oldSlides[like[s]].Entries.Where(e => inside(e.Index)).Select(entryCopy));
                hostSlides[s].Entries = hostSlides[s].Entries.OrderBy(e => e.Index).ToList();
            }
            foreach (AnarkBgf.Slide slide in g.Slides.Where(s => s.Entries.Count > 0 && inside(s.Entries[0].Index)))
            {
                AnarkBgf.Slide copy = new AnarkBgf.Slide { Name = (byte[]) slide.Name.Clone(), Duration = slide.Duration };
                copy.Entries.AddRange(slide.Entries.Select(entryCopy));
                a.Slides.Add(copy);
            }
            foreach (AnarkBgf.Slide slide in a.Slides)
            {
                slide.SetOwnerFromEntries();
            }
            a.AnimationTracks = tracks.Select((t, i) => new KeyValuePair<int, AnarkBgf.Track>(i, t)).OrderBy(p => p.Value.Element).ThenBy(p => p.Key).Select(p => p.Value).ToList();
            Dictionary<object, int> number = new Dictionary<object, int>();
            for (int i = 0; i < a.AnimationTracks.Count; i++)
            {
                number[a.AnimationTracks[i]] = i;
            }
            List<AnarkBgf.EventAction> now = a.AllActions();
            for (int i = 0; i < now.Count; i++)
            {
                number[now[i]] = i;
            }
            foreach (KeyValuePair<AnarkBgf.SlideEntry, List<KeyValuePair<uint, object>>> pair in hostRefs)
            {
                pair.Key.Refs = pair.Value.Select(r => r.Key | (uint) number[r.Value]).ToList();
            }
            a.UpdateHeader();
            return new AnarkDash(host.Fbf, a, host.Bsg);
        }

        // The keys of a track on a slide of another length, and on a gauge of another range: what lies outside it is cut.
        private static void Retime(AnarkBgf.Track track, uint old, uint length, Range range)
        {
            double size = (range == null) ? 1 : (range.To - range.From) / (range.High - range.Low), start = (range == null) ? 0 : (range.From - range.Low) / (range.High - range.Low);
            Func<double, double> to = t => (start + (t / old * size)) * length, back = t => ((t / length) - start) / size * old;
            AnarkBgf.Track was = track.Copy();
            int count = track.KeyCount;
            double first = to(was.Keys[0]), end = to(was.Keys[(count - 1) * 6]);
            bool still = first >= 0 && end <= length + 0.5;
            List<float[]> keys = new List<float[]>();
            for (int k = 0; k < count; k++)
            {
                Check(track.Keys[(k * 6) + 2] == 0 && track.Keys[(k * 6) + 4] == 0, "curve of the display");
                double t = to(was.Keys[k * 6]);
                if (still)
                {
                    uint at = (uint) Math.Round(t);
                    track.Keys[k * 6] = (k > 0) ? Math.Max(at, track.Keys[(k - 1) * 6] + 1) : at;
                }
                else if (t > 0 && t < length)
                {
                    float at = (float) Math.Round(t);
                    keys.Add(new float[] { (keys.Count > 0) ? Math.Max(at, keys[keys.Count - 1][0] + 1) : Math.Max(1, at), BitConverter.ToSingle(BitConverter.GetBytes(was.Keys[(k * 6) + 1]), 0) });
                }
            }
            if (still)
            {
                return;
            }
            keys.RemoveAll(k => k[0] >= length);
            keys.Insert(0, new float[] { 0, ValueAt(was, (float) Math.Max(0, back(0))) });
            keys.Add(new float[] { length, ValueAt(was, (float) back(length)) });
            track.Keys = Keys(keys);
        }

        #endregion
    }
}
