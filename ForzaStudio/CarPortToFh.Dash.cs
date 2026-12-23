using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace ForzaStudio
{
    // Digital dashes in a port into FH1 / FH2 (R3, 2026-12-12; study E:\DEV\fm4dev\DirectPorts\dash, README).
    //
    // FH's .fbf (version 0x3F0) differs from FM4's (0x3EF) only in the text records: on the 37 dashes FH1 and FM4 share, an FM4
    // dash made FH-shaped by the 0x3EF -> 0x3F0 layout change equals FH's own record for record (images, materials, meshes,
    // .bsg) except, in EVERY text record, (1) the sample text, which FH keeps and FM4 leaves empty, and (2) the float FH keeps
    // after tail byte 32: the width of that sample text. FH's sample = the .bgf `textstring` of the element (861 of 862 FH text
    // records), the width = the sample measured in the record's font at its size (FH: 0 only with an empty sample). The port
    // writes both: the sample from the .bgf, the width from per-character advances fitted on FH's own dashes (DashTextWidth).
    //
    // An FM3 source keeps its dash outside the car zip (Data_Car.GaugeID -> List_DigitalGauges.MediaName ->
    // Media\DigitalGauges\<name>.zip, images in Media\UI\Textures.zip): before, the FH car had no dash at all (blank
    // digital_gauge screen, e.g. BMW_M5_09). AddMotorsport3Dash brings it in as the FM3 -> FM4 port does (CarPort
    // .ConvertMotorsport3Dash, DashFonts), then makes it FH-shaped like an FM4 dash.
    public sealed partial class CarPortToFh
    {
        // FM4 Anark layout 0x3EF -> FH 0x3F0, the inverse of CarPort.ConvertAnarkLayout: each text record's tail gets 4 bytes
        // back after byte 32 (FH = FM4 bytes 0-32 + width float + FM4 byte 33). bgf (may be null): the dash's .bgf, for the
        // sample texts. fromName / toName (may be null): image paths GAME:\MEDIA\CARS\<fromName>\ are turned to toName (a
        // renamed port loads its own textures). samples: text records that got a sample text and width.
        public static byte[] DashToHorizon(byte[] fm4, byte[] bgf, string fromName, string toName, out int layers, out int samples)
        {
            layers = 0;
            samples = 0;
            AnarkFbf fbf = AnarkFbf.Read(fm4);
            if (fbf.Version != AnarkFbf.VersionFM4)
            {
                return fm4;
            }
            AnarkBgf graph = null;
            if (bgf != null)
            {
                try
                {
                    graph = AnarkBgf.Read(bgf);
                }
                catch (Exception)
                {
                    graph = null;
                }
            }
            fbf.Version = AnarkFbf.VersionFH2;
            string fromPath = string.IsNullOrEmpty(fromName) ? null : @"GAME:\MEDIA\CARS\" + fromName + @"\";
            bool rename = fromPath != null && !string.IsNullOrEmpty(toName) && !string.Equals(fromName, toName, StringComparison.OrdinalIgnoreCase);
            foreach (AnarkFbf.Record record in fbf.Records)
            {
                if (rename && record.Type == AnarkFbf.RecordType.Image && record.Path != null && record.Path.StartsWith(fromPath, StringComparison.OrdinalIgnoreCase))
                {
                    record.Path = @"GAME:\MEDIA\CARS\" + toName.ToUpperInvariant() + @"\" + record.Path.Substring(fromPath.Length);
                }
                if (record.Type != AnarkFbf.RecordType.Text || record.TextTail.Length != 34)
                {
                    continue;
                }
                byte[] tail = new byte[38];
                Array.Copy(record.TextTail, 0, tail, 0, 33);
                tail[37] = record.TextTail[33];
                string sample = SampleText(graph, record.Id);
                if (!string.IsNullOrEmpty(sample))
                {
                    float size = (record.TextTail[0] << 24) | (record.TextTail[1] << 16) | (record.TextTail[2] << 8) | record.TextTail[3];
                    byte[] width = BitConverter.GetBytes((float) DashTextWidth(record.Font, size, sample));
                    if (BitConverter.IsLittleEndian)
                    {
                        Array.Reverse(width);
                    }
                    Array.Copy(width, 0, tail, 33, 4);
                    record.Text = sample;
                    samples++;
                }
                record.TextTail = tail;
                layers++;
            }
            return fbf.Write();
        }

        // The .bgf textstring of the text element with this id, or null.
        private static string SampleText(AnarkBgf graph, uint id)
        {
            if (graph == null)
            {
                return null;
            }
            foreach (AnarkBgf.Element element in graph.Elements)
            {
                if (element.Id == id && element.Type == AnarkBgf.ElementType.Text)
                {
                    AnarkBgf.Property text = element.Find("textstring");
                    return (text != null) ? graph.GetString(text) : null;
                }
            }
            return null;
        }

        #region Text width

        // FH's font names -> font (fontmap.xml of FH1 Media\UI\Fonts.zip; FH2 adds C and DG5_quartzms). The game matches the
        // name's start, so "dg1_arial bold" is DG1_arial: the longest name the font starts with wins.
        private static readonly string[,] HorizonFontMap =
        {
            { "Horizon_A", "A" }, { "Horizon_B", "B" }, { "Horizon_C", "A" }, { "Horizon_D", "D" }, { "Horizon_E", "E" },
            { "Horizon_DG1", "DG1" }, { "Horizon_DG2", "DG2" }, { "Horizon_DG3", "DG3" }, { "Horizon_DG4", "DG4" }, { "Horizon_DG5", "DG5" },
            { "Horizon_DG6", "DG6" }, { "Horizon_SYM", "SYM" }, { "A", "A" }, { "B", "B" }, { "D", "D" }, { "E", "E" }, { "SYM", "SYM" },
            { "DG1", "DG1" }, { "DG2", "DG2" }, { "DG3", "DG3" }, { "DG4", "DG4" }, { "DG5", "DG5" }, { "DG6", "DG6" },
            { "DG1_arial", "DG1" }, { "DG2_lcd", "DG2" }, { "DG3_moire", "DG3" }, { "DG4_pf_ronda", "DG4" }, { "DG5_quartz", "DG5" },
            { "arial", "DG1" }, { "lcd", "DG2" }, { "moire", "DG3" }, { "pf_ronda", "DG4" }, { "quartz", "DG5" },
            { "Dbold", "D" }, { "Ebold", "E" }, { "ForzaSymbol", "SYM" }, { "A_Endurance", "A" }, { "B_Endurance", "B" },
            { "D_Endurance", "D" }, { "E_Endurance", "E" }, { "A_Helvetica", "A" }, { "B_Helvetica", "B" }, { "D_Helvetica", "D" },
            { "E_Helvetica", "E" }, { "A_Swiss_721_Bold_Condensed", "A" }, { "B_Swiss_721_Medium", "B" },
            { "D_Swiss_721_Roman_Condensed", "A" }, { "E_Italian_Garamond_Roman", "E" }, { "A_Trade", "A" }
        };

        // Character advance (fraction of the text size) per font, least squares on the width FH stores against size x sum of the
        // advances, over every text record of FH1's 94 and FH2's 103 dashes (fm4dev\DirectPorts\dash\fit.cs; mean error DG1
        // 1.2 px on 486 records, DG2 2.4, DG3 3.9, DG4 3.3, DG5 3.5, A 4.6). Key: "<font> <mean advance>", value: "code=advance ...".
        private static readonly string[,] HorizonAdvances =
        {
            { "A 0.744", "43=0.798 47=0.673 67=0.784 104=0.673 107=0.673 109=0.673" },
            { "DG1 0.700", "32=0.768 46=0.388 48=0.746 49=0.714 50=0.744 51=0.739 52=0.731 53=0.748 54=0.741 55=0.744 56=0.749 57=0.730 58=0.457 65=0.768 67=0.990 68=0.995 76=0.866 77=0.768 78=0.961 79=1.022 80=0.889 82=0.965 101=0.587 104=0.871 105=0.416 107=0.783 108=0.587 109=1.007 111=0.789 112=0.700 114=0.529 115=0.587 116=0.529" },
            { "DG2 0.681", "46=0.402 48=0.721 49=0.659 50=0.770 51=0.631 52=0.725 53=0.712 54=0.676 55=0.740 56=0.739 57=0.764 58=0.412 82=0.958 99=0.316" },
            { "DG3 0.757", "46=0.158 48=0.875 49=0.685 50=0.768 51=0.732 52=0.847 53=0.724 54=0.864 55=0.777 56=0.823 57=0.988 58=0.408 68=0.969 77=1.832 78=1.015 80=0.890 82=0.969" },
            { "DG4 0.727", "32=0.501 46=0.535 48=0.775 49=0.688 50=0.741 51=0.727 52=0.760 53=0.703 54=0.704 55=0.773 56=0.738 57=0.805 58=0.453 65=0.677 66=0.716 67=0.966 68=0.861 70=0.860 72=1.114 73=0.677 77=1.114 78=0.960 79=1.090 80=0.799 82=0.958 84=0.514 99=0.691 101=0.655 105=0.626 109=0.789 110=0.702 111=0.707 112=0.564 114=0.514 115=0.681 116=0.392 117=0.702" },
            { "DG5 0.749", "46=0.315 48=0.816 49=0.804 50=0.904 51=1.029 52=0.745 53=0.707 54=0.794 55=0.841 56=0.883 57=0.944 58=0.094" }
        };

        private static Dictionary<string, KeyValuePair<double, Dictionary<char, double>>> advances;

        private static Dictionary<string, KeyValuePair<double, Dictionary<char, double>>> Advances()
        {
            if (advances == null)
            {
                Dictionary<string, KeyValuePair<double, Dictionary<char, double>>> all = new Dictionary<string, KeyValuePair<double, Dictionary<char, double>>>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < HorizonAdvances.GetLength(0); i++)
                {
                    string[] key = HorizonAdvances[i, 0].Split(' ');
                    Dictionary<char, double> table = new Dictionary<char, double>();
                    foreach (string pair in HorizonAdvances[i, 1].Split(' '))
                    {
                        string[] kv = pair.Split('=');
                        table[(char) int.Parse(kv[0], CultureInfo.InvariantCulture)] = double.Parse(kv[1], CultureInfo.InvariantCulture);
                    }
                    all[key[0]] = new KeyValuePair<double, Dictionary<char, double>>(double.Parse(key[1], CultureInfo.InvariantCulture), table);
                }
                advances = all;
            }
            return advances;
        }

        // FH's font for a dash font name (fontmap, longest matching start), or null.
        public static string HorizonFont(string font)
        {
            string best = null;
            int length = -1;
            if (string.IsNullOrEmpty(font))
            {
                return null;
            }
            for (int i = 0; i < HorizonFontMap.GetLength(0); i++)
            {
                string name = HorizonFontMap[i, 0];
                if (name.Length > length && font.StartsWith(name, StringComparison.OrdinalIgnoreCase))
                {
                    best = HorizonFontMap[i, 1];
                    length = name.Length;
                }
            }
            return best;
        }

        // The width FH stores for a sample text (pixels, rounded as FH's): size x the advances of its characters in that font;
        // a character the font's table lacks takes DG1's (the most measured font), else the font's mean advance.
        public static int DashTextWidth(string font, double size, string text)
        {
            if (string.IsNullOrEmpty(text) || size <= 0)
            {
                return 0;
            }
            Dictionary<string, KeyValuePair<double, Dictionary<char, double>>> all = Advances();
            KeyValuePair<double, Dictionary<char, double>> dg1 = all["DG1"];
            KeyValuePair<double, Dictionary<char, double>> own;
            string target = HorizonFont(font);
            if (target == null || !all.TryGetValue(target, out own))
            {
                own = dg1;
            }
            double sum = 0;
            foreach (char c in text)
            {
                double a;
                if (!own.Value.TryGetValue(c, out a) && !dg1.Value.TryGetValue(c, out a))
                {
                    a = own.Key;
                }
                sum += a;
            }
            return (int) Math.Round(size * sum, MidpointRounding.AwayFromZero);
        }

        #endregion

        #region FM3 dash

        // An FM3 car's dash into the FH car zip as digitalgauge/dash_<car>.fbf/.bgf/.bsg + its images (see the class comment).
        private void AddMotorsport3Dash(ForzaZip car)
        {
            object gauge = this.Has(this.sourceSchema, "Data_Car", "GaugeID") ? this.source.Scalar("SELECT GaugeID FROM Data_Car WHERE Id = ?", this.sourceId) : null;
            if (gauge == null || gauge is DBNull || Convert.ToInt64(gauge, CultureInfo.InvariantCulture) <= 0)
            {
                this.Line("car zip: digital dash: none (FM3 GaugeID {0})", gauge ?? "-");
                return;
            }
            string media = (this.source.Scalar("SELECT name FROM sqlite_master WHERE type = 'table' AND name = 'List_DigitalGauges'") != null)
                ? Convert.ToString(this.source.Scalar("SELECT MediaName FROM List_DigitalGauges WHERE GaugeID = ?", gauge), CultureInfo.InvariantCulture) : null;
            if (string.IsNullOrEmpty(media))
            {
                this.Line("car zip: WARNING digital dash: FM3 gauge {0} not in List_DigitalGauges, the car goes without it", gauge);
                return;
            }
            string zipPath = Find(Media(this.SourceRoot, "DigitalGauges"), media + ".zip");
            if (zipPath == null)
            {
                this.Line("car zip: WARNING digital dash: {0}.zip not found in FM3's Media\\DigitalGauges, the car goes without it", media);
                return;
            }
            ForzaZip gauges = new ForzaZip(zipPath);
            List<string> stems = gauges.Entries.Where(e => e.Name.EndsWith(".fbf", StringComparison.OrdinalIgnoreCase)).Select(e => e.Name.Substring(0, e.Name.Length - 4)).ToList();
            // the one named after the car, else after the zip, else the only one (CarPort.AddMotorsport3Dash's rule)
            string stem = stems.FirstOrDefault(s => Eq(Path.GetFileName(s), "dash_" + this.MediaName)) ?? stems.FirstOrDefault(s => Eq(Path.GetFileName(s), media));
            if (stem == null && stems.Count == 1)
            {
                stem = stems[0];
            }
            ForzaZip.Entry bgfEntry = (stem != null) ? gauges.Find(stem + ".bgf") : null;
            ForzaZip.Entry bsgEntry = (stem != null) ? gauges.Find(stem + ".bsg") : null;
            if (bgfEntry == null || bsgEntry == null)
            {
                this.Line("car zip: WARNING digital dash: no complete dash in {0} ({1} .fbf files), the car goes without it", Path.GetFileName(zipPath), stems.Count);
                return;
            }
            string texturesPath = Find(Media(this.SourceRoot, "UI"), "Textures.zip");
            ForzaZip textures = (texturesPath != null) ? new ForzaZip(texturesPath) : null;
            Dictionary<string, byte[]> images = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            List<string> missing = new List<string>();
            byte[] fm4 = CarPort.ConvertMotorsport3Dash(gauges.Read(gauges.Find(stem + ".fbf")), this.carName, delegate(string path)
            {
                // GAME:\MEDIA\UI\TEXTURES\<rest>.TGA -> Textures.zip <rest>.xds
                const string ui = @"GAME:\MEDIA\UI\TEXTURES\";
                if (!path.StartsWith(ui, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
                string rest = path.Substring(ui.Length).Replace('\\', '/');
                string name = Path.GetFileNameWithoutExtension(rest);
                if (images.ContainsKey(name))
                {
                    return true;
                }
                ForzaZip.Entry texture = (textures != null) ? textures.Find(Path.ChangeExtension(rest, ".xds")) : null;
                if (texture == null)
                {
                    missing.Add(path);
                    return false;
                }
                images[name] = CarPort.ConvertMotorsport3Texture(textures.Read(texture), texture.Name);
                return true;
            });
            int fonts;
            List<string> unknown = new List<string>();
            byte[] bgf = DashFonts.Fix(gauges.Read(bgfEntry), out fonts, unknown);
            int layers, samples;
            byte[] fbf = DashToHorizon(fm4, bgf, null, null, out layers, out samples);
            string prefix = "digitalgauge/dash_" + this.carName.ToLowerInvariant();
            car.Add(prefix + ".fbf", fbf);
            car.Add(prefix + ".bgf", bgf);
            car.Add(prefix + ".bsg", gauges.Read(bsgEntry));
            foreach (KeyValuePair<string, byte[]> image in images)
            {
                car.Add("digitalgauge/" + image.Key.ToLowerInvariant() + ".xds", image.Value);
            }
            this.Line("car zip: digital dash: FM3 gauge {0} {1}/{2} -> {3}.fbf/.bgf/.bsg in FH's layout ({4} text layers, {5} with FH's sample text + width), {6} images from Media\\UI\\Textures.zip, {7} font names changed",
                gauge, Path.GetFileName(zipPath), Path.GetFileName(stem), prefix, layers, samples, images.Count, fonts);
            if (unknown.Count > 0)
            {
                this.Line("car zip: WARNING digital dash: fonts FH has no name for (generic font in game): {0}", string.Join(", ", unknown.Distinct().ToArray()));
            }
            if (missing.Count > 0)
            {
                this.Line("car zip: WARNING digital dash: {0} images not found, left pointing at FM3's path: {1}", missing.Count, string.Join(", ", missing.ToArray()));
            }
        }

        #endregion
    }
}
