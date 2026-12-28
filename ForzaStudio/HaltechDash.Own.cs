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
    // originale ed aggiungere a quello il haltech?"). The game has one page per car: the own dash goes to its left edge, as large
    // as it was, the Haltech page beside it, and every screen reads its own piece (HaltechScreen.ShowOwn, Frame).
    internal sealed class HaltechOwn
    {
        // The cars it is offered for: the others follow once this one is seen in game.
        private static readonly string[] Cars = { "FIA_500AbarthSS_10" };

        public byte[] Fbf, Bgf, Bsg;
        public readonly Dictionary<string, byte[]> Pictures = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);     // name.xds
        public CarbinModel Cockpit;         // with the own screens as the game has them
        public float Shift;                 // page units the own dash moves by, across
        public float Scale, X;              // the Haltech page: its size, the place of its middle (its height is the page's middle)

        // From the car's zip as the game has it (or the open one, when its page is still the car's); null when it cannot be done.
        public static HaltechOwn From(ForzaZip zip, string folder, string car)
        {
            string stem = folder + "digitalgauge/dash_" + car.ToLowerInvariant();
            ForzaZip.Entry fbf = zip.Find(stem + ".fbf"), bgf = zip.Find(stem + ".bgf"), bsg = zip.Find(stem + ".bsg"), cockpit = zip.Find(folder + car.ToLowerInvariant() + "_cockpit.carbin");
            if (fbf == null || bgf == null || bsg == null || cockpit == null || !Array.Exists(Cars, delegate(string c) { return c.Equals(car, StringComparison.OrdinalIgnoreCase); }))
            {
                return null;
            }
            HaltechOwn own = new HaltechOwn();
            own.Fbf = zip.Read(fbf);
            own.Bgf = zip.Read(bgf);
            own.Bsg = zip.Read(bsg);
            own.Cockpit = new CarbinModel(zip.Read(cockpit));
            foreach (AnarkFbf.Record record in AnarkFbf.Read(own.Fbf).Records)
            {
                if (record.Type != T.Image)
                {
                    continue;
                }
                string name = Path.GetFileNameWithoutExtension(record.Path.Replace('/', '\\')).ToLowerInvariant() + ".xds";
                ForzaZip.Entry picture = zip.Find(folder + "digitalgauge/" + name);
                if (picture != null)
                {
                    own.Pictures[name] = zip.Read(picture);
                }
            }
            RectangleF window = HaltechScreen.OwnWindow(own.Cockpit);
            const float Gap = 4;
            float free = HaltechScreen.PageWidth - window.Width - (2 * Gap);
            own.Scale = Math.Min(1, free / HaltechScreen.ViewWidth);
            own.Shift = Gap - (HaltechScreen.PageWidth / 2) - window.Left;
            own.X = (HaltechScreen.PageWidth / 2) - 0.5f - (own.Scale * HaltechScreen.ViewWidth / 2);
            return (window.Width > 0 && own.Scale >= 0.5f) ? own : null;
        }
    }

    // The page of two dashes: the car's own scene stays as it is and the Haltech one is grafted on its layer.
    internal sealed partial class HaltechDash
    {
        private const float PictureWidth = 1280, KeptWidth = 1066.667f;     // the pictures over the whole page, the piece the display shows
        private const int LowGear = -1, HighGear = 7;                       // reverse, neutral, then the gears
        private readonly HaltechOwn own;

        // Own dash and Haltech page together: called when the Haltech page is made.
        private void Join()
        {
            AnarkDash host = new AnarkDash(AnarkFbf.Read(this.own.Fbf), AnarkBgf.Read(this.own.Bgf), AnarkBsg.Read(this.own.Bsg));
            Check(host.Bgf.TailEditable && d.Bgf.TailEditable, "the dash of this car is not understood");
            // the game writes a value to one element only: where the car's dash has the gear, the display takes it from the game's other gear value
            bool gear = Used(host, "TEXT_GEAR");
            Check(!gear || !Used(host, "CONTROL_PROGRESS_BAR_GEAR"), "the car's own dash uses both gear values");
            if (gear)
            {
                this.StepGear();
            }
            this.CutWide();

            uint hostLayer = Layer(host).Element.Id;
            foreach (N child in Layer(host).Children.Where(Seen))
            {
                CheckStill(host, child);
                Pos(child, child.Base.Values[0] + this.own.Shift, child.Base.Values[1], child.Base.Values[2]);
            }
            foreach (N child in Layer(d).Children.Where(Seen))
            {
                CheckStill(d, child);
                float[] v = child.Base.Values;
                // in front of the own dash: its needles reach further than its screen does
                Pos(child, (v[0] * this.own.Scale) + this.own.X, v[1] * this.own.Scale, v[2] - 100);
                Scale(child, v[6] * this.own.Scale, v[7] * this.own.Scale);
            }
            host.Update();
            d.Update();

            Dictionary<string, uint> targets = new Dictionary<string, uint>();       // channel -> element of the new page
            Dictionary<uint, uint> ids = new Dictionary<uint, uint>();
            HashSet<uint> grafted = new HashSet<uint>();
            // one fuel bar for the game, two to see: the display's moves inside the car's own gauge
            if (Used(host, "CONTROL_PROGRESS_BAR_FUEL"))
            {
                N mine = NodeAt("METER_FUEL"), group = Kid(mine, "Group"), gauge = Target(host, "CONTROL_PROGRESS_BAR_FUEL");
                Check(gauge.Element.Type == AnarkBgf.ElementType.Component && gauge.Parent == Layer(host), "the car's own fuel gauge");
                float[] g = gauge.Base.Values, m = mine.Base.Values, p = group.Base.Values;
                Check(g[6] == 1 && g[7] == 1 && g[5] == 0 && p[6] == 1 && p[7] == 1, "the car's own fuel gauge is turned or scaled");
                Pos(group, m[0] + (p[0] * m[6]) - g[0], m[1] + (p[1] * m[7]) - g[1], m[2] + p[2] - g[2]);
                Scale(group, m[6], m[7]);
                Rename(group, "HALTECH_FUEL");
                grafted.Add(mine.Element.Id);
                host = Graft(host, d, group, gauge.Element.Id, ids);
            }
            foreach (N child in Layer(d).Children.Where(Seen).ToList())
            {
                if (!grafted.Contains(child.Element.Id))
                {
                    Check(!host.Nodes.Any(n => n.Parent != null && n.Parent.Element.Id == hostLayer && n.Name == child.Name), "both dashes have a " + child.Name);
                    host = Graft(host, d, child, hostLayer, ids);
                }
            }

            foreach (AnarkBgf.Property p in d.Nodes[1].Element.Properties)
            {
                if (p.Kind != AnarkBgf.ValueKind.String || p.Name == null)
                {
                    continue;
                }
                N from = d.Nodes.FirstOrDefault(n => n.Record != null && n != d.Root && d.PathOf(n) == d.Bgf.GetString(p));
                if (from == null || !ids.ContainsKey(from.Element.Id))
                {
                    continue;
                }
                AnarkBgf.Property into = host.Nodes[1].Element.Properties.Find(q => q.Hash == p.Hash);
                Check(into != null, "the car's own dash has no " + p.Name);
                Check(Target(host, p.Name.Split(' ')[0]) == null, "both dashes show " + p.Name);
                Check(host.SetTarget(host.Nodes[1], into, host.PathOf(host.Nodes.First(n => n.Record != null && n.Element.Id == ids[from.Element.Id]))), p.Name);
            }
            foreach (string name in new string[] { "LONG_MAX_TACH", "LIST_TACH_UNIT", "FLOAT_MAX_FUEL", "FLOAT_MIN_BOOST", "FLOAT_MAX_BOOST", "LIST_BOOST_UNIT", "LONG_MIN_GEAR", "LONG_MAX_GEAR" })
            {
                AnarkBgf.Property into = Parameter(host, name);
                Check(into != null, "the car's own dash has no " + name);
                into.Value = Parameter(d, name).Value;
            }
            d = host;
            d.Update();
            this.Tidy();
            Check(d.LinkProblems() == 0, "links of the page");
            this.Fbf = d.Fbf.Write();
            this.Bgf = b.Write();
            this.Bsg = d.Bsg.Write();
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

        // The gear as texts of a gauge the game moves by the gear, one lit at a time, as the game's own cars have it
        // (GUM_ApolloS_10: -1..6 over the whole PROGRESS slide). In place of the gear text, which goes.
        private void StepGear()
        {
            N text = NodeAt("TEXT.TEXT_GEAR_DATA"), holder = NodeAt("TEXT");
            float[] at = holder.Base.Values;
            uint like = text.Element.Id;
            Clone(NodeAt("METER_BOOST"), "METER_GEAR");
            List<string> old = NodeAt("METER_GEAR.Group").Children.Select(n => n.Name).ToList();
            Pos(NodeAt("METER_GEAR"), at[0], at[1], at[2]);
            Pos(NodeAt("METER_GEAR.Group"), 0, 0, 0);
            uint end = b.SlidesOf(NodeAt("METER_GEAR").Index).Last().Duration;
            float step = end / (float) (HighGear - LowGear);
            for (int gear = LowGear; gear <= HighGear; gear++)
            {
                N n = AddText(NodeAt("METER_GEAR.Group"), ById(like), "GEAR_" + ((gear < 0) ? "R" : gear.ToString(System.Globalization.CultureInfo.InvariantCulture)));
                Check(d.SetText(n, (gear < 0) ? "R" : (gear == 0) ? "N" : gear.ToString(System.Globalization.CultureInfo.InvariantCulture)), "gear text");
                float middle = (gear - LowGear) * step, from = (float) Math.Round(middle - (step / 2)), to = (float) Math.Round(middle + (step / 2));
                List<float[]> keys = new List<float[]>();
                if (gear == LowGear)
                {
                    keys.Add(new float[] { 0, 100 });
                }
                else
                {
                    keys.Add(new float[] { 0, 0 });
                    keys.Add(new float[] { from - 1, 0 });
                    keys.Add(new float[] { from + 1, 100 });
                }
                if (gear < HighGear)
                {
                    keys.Add(new float[] { to - 1, 100 });
                    keys.Add(new float[] { to + 1, 0 });
                }
                Fade(n, keys);
            }
            foreach (string name in old)
            {
                DropPath("METER_GEAR.Group." + name);
            }
            Check(d.SetTarget(d.Nodes[1], Con("TEXT_GEAR"), "Scene.UIContract"), "gear text off");
            Drop(ById(like));
            Feed("CONTROL_PROGRESS_BAR_GEAR", NodeAt("METER_GEAR"));
            Con("LONG_MIN_GEAR").Value = unchecked((uint) LowGear);
            Con("LONG_MAX_GEAR").Value = HighGear;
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
        // gauge of this one. What its old gauge moved, the new one moves over the whole length of its own slide. ids: old -> new.
        private static AnarkDash Graft(AnarkDash host, AnarkDash from, N root, uint parentId, Dictionary<uint, uint> ids)
        {
            AnarkBgf a = host.Bgf, g = from.Bgf;
            N parent = host.Nodes.First(n => n.Record != null && n.Element.Id == parentId);
            int first = root.Index, count = from.Subtree(root).Count, last = first + count, at = parent.Index + host.Subtree(parent).Count, off = at - first;
            Check(from.Subtree(root).Max() == last - 1, "order of " + root.Name);
            Predicate<long> inside = i => i >= first && i < last;
            int hostOwner = AnarkDash.OwnerOf(parent).Index, oldOwner = AnarkDash.OwnerOf(root.Parent).Index;
            List<AnarkBgf.Slide> hostSlides = a.SlidesOf(hostOwner), oldSlides = g.SlidesOf(oldOwner);
            Check(hostSlides.Select(s => s.Label).SequenceEqual(oldSlides.Select(s => s.Label)), "slides of " + parent.Name);
            // the game plays the last one (PROGRESS): its length counts
            uint length = hostSlides.Last().Duration;
            double time = length / (double) oldSlides.Last().Duration;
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
                    else if (time != 1 && moved.Contains(i) && p.NameHash == endtime)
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
                if (time != 1 && moved.Contains(copy.Element))
                {
                    for (int k = 0; k < copy.KeyCount; k++)
                    {
                        Check(copy.Keys[(k * 6) + 2] == 0 && copy.Keys[(k * 6) + 4] == 0, "curve of " + root.Name);
                        copy.Keys[k * 6] = (uint) Math.Round(copy.Keys[k * 6] * time);
                    }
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
                    if (time != 1 && moved.Contains((int) e.Index) && (value[0] & 0x07FFFFFF) == endtime)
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
                hostSlides[s].Entries.AddRange(oldSlides[s].Entries.Where(e => inside(e.Index)).Select(entryCopy));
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

        #endregion
    }
}
