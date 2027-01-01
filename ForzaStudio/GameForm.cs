namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;

    // The interior tools (seats, steering wheel, displays) work on FM4's form of a model. For FM3, FH1 and FH2 (goal 22, 2026-12-29) the
    // car's files are read in that form, in memory only, and what the tool changed goes back into the car's own file part by part: every
    // other part keeps every byte. docs\INTERIORS_OTHER_GAMES.md.
    internal static class GameForm
    {
        public static CarbinFamily Family(byte[] carbin)
        {
            return CarbinFormat.Identify(carbin).Family;
        }

        // FM3, FM4, FH: the games with a cockpit model the tools can work on.
        public static bool Handles(byte[] carbin)
        {
            CarbinFamily family = Family(carbin);
            return family == CarbinFamily.Motorsport3 || family == CarbinFamily.Motorsport4 || family == CarbinFamily.Horizon;
        }

        // The model in FM4's form, part and material names as they are.
        public static byte[] ToMotorsport4(byte[] carbin)
        {
            switch (Family(carbin))
            {
                case CarbinFamily.Motorsport3:
                    return PartSource.Motorsport3AsMotorsport4(carbin);
                case CarbinFamily.Horizon:
                    CarbinModel model = new CarbinModel(PartSource.WithoutStripped(carbin), true);
                    model.ConvertHorizonToMotorsport4();
                    return model.ToBytes();
            }
            return carbin;
        }

        // own: the car's file. before: its FM4 form. after: that form as the tool left it. The parts that differ go into the car's file.
        public static byte[] Back(byte[] own, byte[] before, byte[] after)
        {
            CarbinFamily family = Family(own);
            if (family == CarbinFamily.Motorsport4)
            {
                return after;
            }
            CarbinModel old = new CarbinModel(before), made = new CarbinModel(after), model = new CarbinModel(own, true);
            HashSet<string> changed = new HashSet<string>(StringComparer.Ordinal);
            foreach (CarbinModel.Section section in made.Sections)
            {
                CarbinModel.Section was = old.Find(section.Name);
                if (was == null || !Same(was, section))
                {
                    changed.Add(section.Name);
                }
            }
            List<string> gone = old.Sections.ConvertAll(delegate(CarbinModel.Section s) { return s.Name; }).FindAll(delegate(string name) { return changed.Contains(name) || made.Find(name) == null; });
            if (changed.Count == 0 && gone.Count == 0)
            {
                return own;
            }
            gone.ForEach(delegate(string name) { model.RemoveSection(name); });
            if (changed.Count > 0)
            {
                // the parts that stay as they are do not need to be converted
                foreach (string name in made.Sections.ConvertAll(delegate(CarbinModel.Section s) { return s.Name; }))
                {
                    if (!changed.Contains(name))
                    {
                        made.RemoveSection(name);
                    }
                }
                List<string> names = made.Sections.ConvertAll(delegate(CarbinModel.Section s) { return s.Name; });
                if (family == CarbinFamily.Motorsport3)
                {
                    names.ForEach(delegate(string name) { made.ConvertPartToMotorsport3(name, name); });
                }
                else
                {
                    made = CarbinModelToHorizon.ConvertMotorsport4ToHorizon(made, null, null);
                }
                names.ForEach(delegate(string name) { model.ImportSection(made, name, name, false); });
            }
            model.CheckDrawLists();
            return model.ToBytes();
        }

        private static bool Same(CarbinModel.Section a, CarbinModel.Section b)
        {
            if (!a.Bounds.SequenceEqual(b.Bounds) || a.SubSections.Count != b.SubSections.Count || !Same(a.Lod, b.Lod) || !Same(a.Lod0, b.Lod0))
            {
                return false;
            }
            for (int i = 0; i < a.SubSections.Count; i++)
            {
                CarbinModel.SubSection x = a.SubSections[i], y = b.SubSections[i];
                if (x.Name != y.Name || x.Lod != y.Lod || !x.Uv.SequenceEqual(y.Uv) || !x.Indices.SequenceEqual(y.Indices))
                {
                    return false;
                }
            }
            return true;
        }

        private static bool Same(CarbinModel.VertexBuffer a, CarbinModel.VertexBuffer b)
        {
            return a.Count == b.Count && a.Stride == b.Stride && a.Data.SequenceEqual(b.Data);
        }

        // A texture of a car of one game for a car of another: FM3 keeps its colours in another scale (docs\FM3).
        public static byte[] Texture(byte[] data, string name, CarbinFamily from, CarbinFamily to)
        {
            bool old = from == CarbinFamily.Motorsport3, wanted = to == CarbinFamily.Motorsport3;
            if (data == null || old == wanted || from == CarbinFamily.Motorsport2)
            {
                return data;
            }
            return wanted ? Fm3Textures.FromMotorsport4(data, name) : CarPort.ConvertMotorsport3Texture(data, name);
        }

        // ---- the digital dash ----

        // FM3 finds a dash by the car's GaugeID, in List_DigitalGauges, and its files are not in the car's folder: in its packs they are
        // media/digitalgauges/<name>/<name>.bgf and media/ui/textures/ui4/dashboards/<car>/*.xds. In the open car they stay in
        // digitalgauge/ as in the other games; the mod pack puts them in their place (Fm3Path) and gives them back (Fm3Name). A name of
        // our own, so that the game's own dash of the car is left alone.
        private const string Folder = "digitalgauge/", Gauges = "media/digitalgauges/", Pictures = "media/ui/textures/ui4/dashboards/", Ours = "_fse";
        public const long FirstGauge = 20000;           // + Data_Car.Id: the game and its packs are below

        public static string Fm3Gauge(string media)
        {
            return "Dash_" + media + "_FSE";
        }

        // Where a file of the open FM3 car (name in the car's folder) goes in a package; null: it stays in the car's folder.
        public static string Fm3Path(string media, string name)
        {
            name = name.Replace('\\', '/').ToLowerInvariant();
            if (!name.StartsWith(Folder, StringComparison.Ordinal))
            {
                return null;
            }
            string file = name.Substring(Folder.Length), gauge = Fm3Gauge(media).ToLowerInvariant();
            return file.EndsWith(".xds", StringComparison.Ordinal) ? Pictures + media.ToLowerInvariant() + Ours + "/" + file : Gauges + gauge + "/" + gauge + Path.GetExtension(file);
        }

        // The path of a picture of our own dash, as the page of an FM3 car names it.
        public static string Fm3Picture(string media, string path)
        {
            return @"GAME:\MEDIA\UI\TEXTURES\UI4\DASHBOARDS\" + (media + Ours + "\\" + Path.GetFileNameWithoutExtension(path.Replace('/', '\\'))).ToUpperInvariant() + ".TGA";
        }

        // The other way: the name in the car's folder of a package's file; null: not of this car's dash.
        public static string Fm3Name(string media, string path)
        {
            path = path.Replace('\\', '/').ToLowerInvariant();
            string gauge = Gauges + Fm3Gauge(media).ToLowerInvariant() + "/", pictures = Pictures + media.ToLowerInvariant() + Ours + "/";
            return path.StartsWith(gauge, StringComparison.Ordinal) ? Folder + "dash_" + media.ToLowerInvariant() + Path.GetExtension(path)
                : path.StartsWith(pictures, StringComparison.Ordinal) ? Folder + path.Substring(pictures.Length) : null;
        }

        // The files of a dash made for FM4 (names in the digitalgauge folder), as the car's game reads them.
        public static Dictionary<string, byte[]> Dash(Dictionary<string, byte[]> files, CarbinFamily to, string media)
        {
            if (to != CarbinFamily.Motorsport3 && to != CarbinFamily.Horizon)
            {
                return files;
            }
            Dictionary<string, byte[]> made = new Dictionary<string, byte[]>();
            foreach (KeyValuePair<string, byte[]> file in files)
            {
                string end = Path.GetExtension(file.Key).ToLowerInvariant();
                byte[] graph, data = file.Value;
                files.TryGetValue(Path.ChangeExtension(file.Key, ".bgf"), out graph);
                if (end == ".fbf" && to == CarbinFamily.Horizon)
                {
                    int layers, samples;
                    data = CarPortToFh.DashToHorizon(data, graph, null, null, out layers, out samples);
                }
                else if (to == CarbinFamily.Motorsport3)
                {
                    List<string> unknown = new List<string>();
                    int fonts;
                    if (end == ".fbf")
                    {
                        AnarkBgf bgf = AnarkBgf.Read(graph);
                        List<string> cannot = Fm3Dash.Fm4OnlyProperties(bgf);
                        if (cannot.Count > 0)
                        {
                            throw new NotSupportedException("This page uses what no dash of Forza Motorsport 3 has (" + string.Join(", ", cannot.ToArray()) + ").");
                        }
                        data = Fm3Dash.ToMotorsport3(data, bgf, path => Fm3Picture(media, path), unknown);
                    }
                    else if (end == ".bgf")
                    {
                        data = DashFonts.Fix(data, out fonts, unknown, true);
                    }
                    else if (end == ".xds")
                    {
                        data = Fm3Textures.FromMotorsport4(data, file.Key);
                    }
                    if (unknown.Count > 0)
                    {
                        throw new NotSupportedException("Forza Motorsport 3 has no font for " + string.Join(", ", unknown.ToArray()) + ".");
                    }
                }
                made[file.Key] = data;
            }
            return made;
        }

        // The rows that give an FM3 car the dash of its own mod pack; null when they are there.
        public static byte[] Fm3GaugeRows(byte[] database, string media)
        {
            using (SqliteDatabase db = SqliteDatabase.FromBytes(database))
            {
                string name = Fm3Gauge(media);
                long car = NewPart.CarId(db, media), gauge = FirstGauge + car;
                if (Convert.ToInt64(db.Scalar("SELECT count(*) FROM Data_Car c JOIN List_DigitalGauges g ON g.GaugeID = c.GaugeID WHERE c.Id = ? AND g.MediaName = ?", car, name)) > 0)
                {
                    return null;
                }
                db.Execute("DELETE FROM List_DigitalGauges WHERE GaugeID = " + gauge);
                db.Execute("INSERT INTO List_DigitalGauges (GaugeID, MediaName) VALUES (?, ?)", gauge, name);
                db.Execute("UPDATE Data_Car SET GaugeID = ? WHERE Id = ?", gauge, car);
                return db.ToBytes();
            }
        }
    }
}
