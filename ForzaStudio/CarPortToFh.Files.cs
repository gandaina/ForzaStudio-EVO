namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Text;
    using System.Text.RegularExpressions;
    using System.Xml;

    // The files of a car ported into FH (measured on FH1 / FH2 zips: toFH1\README.md section 1, port\README.md):
    //  - car zip: every .carbin in FH form (CarbinModelToHorizon: type 5, 28-byte vertices, CRC buffer ids), the main file with light
    //    records built from its lamp parts (HorizonLightRecords.LightBlockFrom), headlight* parts of _lod0 moved to _cockpit (FH1:
    //    160 cars cockpit only), a stripped_<name>.carbin beside each (1883 / 1883 FH1 files rebuilt byte for byte), physicsdefinition.bin
    //    from maxdata.xml + the main model (FhPhysicsDefinitionWriter), versiondata.xml left out (no FH car has one); textures,
    //    liverymasks (always the source's), ShaderSettings.xml, CarAttribs.xml (FH1 loads version 15 / 17 files: 9 of its own cars),
    //    physics\maxdata.xml, BuildNumber.txt and the gr2 files as they are; the digital dash in FH's Anark layout (0x3F0);
    //  - wheel zip: FH's own when FH has the wheel, else the FM4 one with its carbin in FH form;
    //  - strings, thumbnail (768x288 in FM4 and FH: copied; FM3 512x256 / FM2 256x128 rescaled onto that canvas), sound (ET / HT /
    //    CMT / banks), zipmanifest.xml.
    // FM3 / FM2 sources: the car zip, wheel carbins, FM3 tuning completion and FM2 sound are in CarPortToFh.Sources.cs.
    public sealed partial class CarPortToFh
    {
        #region Strings

        // Every "_&n" value of the rows taken from FM4 (DisplayName, ModelShort ...): key n & 0xFFFF of <table>.str. FH has the same
        // text under that key = kept; the key is free in every FH language and in the installed DLC's tables = kept, text added; else a
        // free key from FFFE down (value: FM4's high bits + key). Languages FM4 lacks (FH1: DA FI NB SV) get the English text.
        private void PortStrings()
        {
            string targetTables = Media(this.TargetRoot, "stringtables");
            string sourceTables = Media(this.SourceRoot, "stringtables");
            Dictionary<string, Dictionary<string, StrFile>> targetFiles = new Dictionary<string, Dictionary<string, StrFile>>(StringComparer.OrdinalIgnoreCase);   // table -> language -> file
            Dictionary<string, Dictionary<string, StrFile>> sourceFiles = new Dictionary<string, Dictionary<string, StrFile>>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, Dictionary<string, StrFile>> packFiles = new Dictionary<string, Dictionary<string, StrFile>>(StringComparer.OrdinalIgnoreCase);
            int added = 0;
            HashSet<string> touched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Row row in this.rows.Where(r => r.FromSource))
            {
                for (int c = 0; c < row.Columns.Length; c++)
                {
                    string value = row.Values[c] as string;
                    uint n;
                    if (row.Fixed[c] || value == null || !value.StartsWith("_&") || !uint.TryParse(value.Substring(2), NumberStyles.None, CultureInfo.InvariantCulture, out n))
                    {
                        continue;
                    }
                    string table = row.Table;
                    Dictionary<string, StrFile> tf = this.StrFiles(targetFiles, targetTables, table, true);
                    Dictionary<string, StrFile> sf = this.StrFiles(sourceFiles, sourceTables, table, false);
                    int key = (int) (n & 0xFFFF);
                    Dictionary<string, StrFile> pf = (this.PackRoot == null) ? null : this.StrFiles(packFiles, Media(this.PackRoot, "stringtables"), table, false);
                    if (pf != null && Entry(pf, "EN", key) != null)
                    {
                        sf = pf;    // the package's own table holds its cars' names
                    }
                    StrFile.Entry en = Entry(sf, "EN", key);
                    if (en == null || tf.Count == 0)
                    {
                        this.Line("strings: WARNING {0}.{1} {2}: no {4} text or no {3} table", table, row.Columns[c], value, table, GameName(this.sourceGame));
                        continue;
                    }
                    StrFile.Entry targetEn = Entry(tf, "EN", key);
                    if (targetEn != null && targetEn.Text == en.Text)
                    {
                        this.Line("strings: {0}.{1} key {2:X4} '{3}': {4} has the same text", table, row.Columns[c], key, en.Text, GameName(this.targetGame));
                        continue;
                    }
                    int use = key;
                    if (tf.Values.Any(f => f.Contains(use)) || this.dlc.KeyUsed(table, use))
                    {
                        for (use = 0xFFFE; use > 0 && (tf.Values.Any(f => f.Contains(use)) || this.dlc.KeyUsed(table, use)); use--)
                        {
                        }
                        string newValue = "_&" + ((n & 0xFFFF0000u) | (uint) use).ToString(CultureInfo.InvariantCulture);
                        this.db.Execute("UPDATE " + Q(table) + " SET " + Q(row.Columns[c]) + " = ? WHERE " + Q(row.Columns[c]) + " = ? AND " + Q(row.Columns[0]) + " = ?", newValue, value, row.Values[0]);
                        row.Values[c] = newValue;
                    }
                    foreach (KeyValuePair<string, StrFile> language in tf)
                    {
                        StrFile.Entry text = Entry(sf, language.Key, key) ?? en;
                        language.Value.Set(use, text.Text, text.Name);
                    }
                    added++;
                    touched.Add(table);
                    this.Line("strings: {0}.{1} '{2}' -> key {3:X4} ({4}) in {5} languages", table, row.Columns[c], en.Text, use, use == key ? GameName(this.sourceGame) + "'s key, free in " + GameName(this.targetGame) + " and its DLC" : GameName(this.sourceGame) + "'s key is taken", tf.Count);
                }
            }
            foreach (KeyValuePair<string, Dictionary<string, StrFile>> table in targetFiles.Where(t => touched.Contains(t.Key)))
            {
                foreach (KeyValuePair<string, StrFile> language in table.Value)
                {
                    string zip = Find(targetTables, language.Key + ".zip");
                    ForzaZip archive = new ForzaZip(this.Read(zip));
                    ForzaZip.Entry entry = archive.Entries.First(e => Eq(Path.GetFileName(e.Name), table.Key + ".str"));
                    archive.Replace(entry, language.Value.ToBytes());
                    string output = this.Out(zip);
                    Directory.CreateDirectory(Path.GetDirectoryName(output));
                    archive.Save(output);
                    if (!this.changedZips.Contains(zip))
                    {
                        this.changedZips.Add(zip);
                    }
                }
            }
            this.Line("strings: {0} key(s) written", added);
        }

        // <table>.str of every language zip of a folder (target: only languages whose zip has the table).
        private Dictionary<string, StrFile> StrFiles(Dictionary<string, Dictionary<string, StrFile>> cache, string folder, string table, bool target)
        {
            Dictionary<string, StrFile> files;
            if (cache.TryGetValue(table, out files))
            {
                return files;
            }
            files = new Dictionary<string, StrFile>(StringComparer.OrdinalIgnoreCase);
            foreach (string zip in Directory.Exists(folder) ? Directory.GetFiles(folder, "*.zip") : new string[0])
            {
                ForzaZip archive = new ForzaZip(target ? this.Read(zip) : zip);
                ForzaZip.Entry entry = archive.Entries.FirstOrDefault(e => Eq(Path.GetFileName(e.Name), table + ".str"));
                if (entry != null)
                {
                    files[Path.GetFileNameWithoutExtension(zip).ToUpperInvariant()] = new StrFile(archive.Read(entry));
                }
            }
            cache[table] = files;
            return files;
        }

        private static StrFile.Entry Entry(Dictionary<string, StrFile> files, string language, int key)
        {
            StrFile file;
            return files.TryGetValue(language, out file) ? file.Entries.FirstOrDefault(e => e.Key == key) : null;
        }

        #endregion

        #region Thumbnail

        // media\ui\Textures.zip Thumbnails/Thumbnail_<id>.xds: FM4's own picture (768x288 A8R8G8B8 = 884788 bytes, FH's size on 153 FH1 cars).
        private void PortThumbnail()
        {
            string thumb = S(this.source.Scalar("SELECT Thumbnail FROM Data_Car WHERE Id = ?", this.sourceId)).Replace('\\', '/');
            int at = thumb.IndexOf("Thumbnails/", StringComparison.OrdinalIgnoreCase);
            byte[] data = ((at < 0) ? null : this.SourcePicture(thumb.Substring(at))) ?? this.DrawnPicture(thumb);
            string zip = Find(Media(this.TargetRoot, "ui"), "Textures.zip");
            ForzaZip to = new ForzaZip(this.Read(zip));
            string name = "Thumbnails/Thumbnail_" + this.carId.ToString(CultureInfo.InvariantCulture) + ".xds";
            string rescaled;
            data = this.ThumbnailForHorizon(data, out rescaled);   // FM2 / FM3 pictures: FH's 768x288 canvas
            if (this.ForPack)
            {
                this.LooseThumbnail(name, data);
                return;
            }
            ForzaZip.Entry old = to.Entries.FirstOrDefault(e => Eq(e.Name, name));
            if (old != null)
            {
                to.Replace(old, data);
            }
            else
            {
                to.Add(name, data);
            }
            string output = this.Out(zip);
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            to.Save(output);
            this.changedZips.Add(zip);
            this.Line("thumbnail: {0} ({1} bytes{3}) -> Textures.zip {2}", thumb, data.Length, name, rescaled != null ? ", " + rescaled : "");
        }

        // A car without a picture in its game (the traffic cars): drawn by the Game view, else the generic plate of the other ports.
        private byte[] DrawnPicture(string thumb)
        {
            string zip = this.FindSource("cars", this.MediaName + ".zip");
            string problem = "its zip was not found";
            byte[] data = (zip == null) ? null : GameViewForm.Photo(this.SourceRoot, zip, this.MediaName, out problem);
            this.Line((data != null) ? "thumbnail: {0} has no {1}: drawn from the car's model" : "thumbnail: {0} has no {1} and it could not be drawn ({2}): a generic picture is put",
                GameName(this.sourceGame), (thumb.Length > 0) ? thumb : "picture", problem);
            return data ?? Fm2Source.GenericThumbnail();
        }

        private void LooseThumbnail(string name, byte[] data)
        {
            this.Write(Path.Combine(this.TargetRoot, "Media\\UI\\Textures\\" + name.Replace('/', '\\')), data);
            this.Line("thumbnail: {0} ({1} bytes)", name, data.Length);
        }

        #endregion

        #region Car zip

        private void BuildCarZip()
        {
            if (this.Motorsport3Source)
            {
                this.BuildCarZipMotorsport3();   // CarPortToFh.Sources.cs
                return;
            }
            if (this.Motorsport2Source)
            {
                this.BuildCarZipMotorsport2();
                return;
            }
            string path = this.FindSource("cars", this.MediaName + ".zip");
            if (path == null)
            {
                throw new InvalidOperationException("FM4 has no zip for " + this.MediaName + " (a disc 2 / DLC car: open its package first).");
            }
            ForzaZip from = new ForzaZip(path);
            string donorPath = Find(Media(this.TargetRoot, "cars"), this.donorMedia + ".zip");
            ForzaZip car = ForzaZip.CreateLike(new ForzaZip(donorPath));
            string prefix = this.MediaName.ToLowerInvariant();
            Dictionary<string, CarbinModel> models = new Dictionary<string, CarbinModel>(StringComparer.OrdinalIgnoreCase);
            foreach (ForzaZip.Entry e in from.Entries)
            {
                if (e.Name.EndsWith(".carbin", StringComparison.OrdinalIgnoreCase))
                {
                    models[e.Name] = new CarbinModel(from.Read(e), true);
                }
            }
            CarbinModel main = Model(models, prefix + ".carbin"), lod0 = Model(models, prefix + "_lod0.carbin"), cockpit = Model(models, prefix + "_cockpit.carbin");
            if (main == null)
            {
                throw new InvalidOperationException("The FM4 zip has no " + prefix + ".carbin.");
            }
            if (lod0 != null && cockpit != null)
            {
                List<string> moved = CarbinModelToHorizon.MoveHeadlightsToCockpit(lod0, cockpit);
                this.Line("car zip: headlight parts _lod0 -> _cockpit (FH keeps them there): {0}", moved.Count == 0 ? "none" : string.Join(", ", moved.ToArray()));
            }
            // light records and the hull from the FM4-form main model, before it is converted
            int year = (int) L(this.source.Scalar("SELECT Year FROM Data_Car WHERE Id = ?", this.sourceId));
            byte[] lights = HorizonLightRecords.LightBlockFrom(main, year);
            List<double[]> points = FhPhysicsDefinitionWriter.ModelPoints(main);
            this.Line("car zip: light records {0} (built from the lamp parts, year {1})", (lights.Length - 4) / 0x20, year);

            int carbins = 0, others = 0, dropped = 0;
            bool hasPhysics = false;
            foreach (ForzaZip.Entry e in from.Entries)
            {
                string lower = e.Name.ToLowerInvariant();
                string name = Regex.Replace(e.Name, Regex.Escape(this.MediaName), this.carName, RegexOptions.IgnoreCase);
                if (lower == "versiondata.xml" || lower.StartsWith("stripped_") || lower == "physicsdefinition.bin")
                {
                    dropped++;
                    continue;
                }
                if (lower.EndsWith(".carbin"))
                {
                    CarbinModel model = models[e.Name];
                    if (model.IsHorizon)
                    {
                        throw new InvalidOperationException(e.Name + " is already in FH form.");
                    }
                    byte[] block = (model == main) ? lights : null;
                    byte[] fh = CarbinModelToHorizon.ConvertMotorsport4ToHorizon(model, block, null).ToBytes();
                    car.Add(name, fh);
                    car.Add("stripped_" + name.ToLowerInvariant(), CarbinModelToHorizon.StrippedBytes(fh));
                    carbins++;
                    continue;
                }
                byte[] data = from.Read(e);
                if (lower.StartsWith("digitalgauge/") && lower.EndsWith(".fbf"))
                {
                    if (!this.KeepDigitalDash)
                    {
                        dropped++;
                        continue;
                    }
                    int layers, samples;
                    ForzaZip.Entry graph = from.Find(e.Name.Substring(0, e.Name.Length - 4) + ".bgf");
                    data = DashToHorizon(data, (graph != null) ? from.Read(graph) : null, this.MediaName, this.carName, out layers, out samples);
                    this.Line("car zip: dash {0} in FH's Anark layout 0x3F0 ({1} text layers, {2} with FH's sample text from the .bgf + its width)", name, layers, samples);
                }
                else if (lower.StartsWith("digitalgauge/") && !this.KeepDigitalDash)
                {
                    dropped++;
                    continue;
                }
                else if (lower == "physics/maxdata.xml")
                {
                    hasPhysics = this.AddPhysicsDefinition(car, data, points);
                }
                car.Add(name, data);
                others++;
            }
            if (!hasPhysics)
            {
                this.Line("car zip: WARNING no physicsdefinition.bin (no usable physics/maxdata.xml): FH loads every car with one");
            }
            this.CompleteCar(car, false);
            string target = Path.Combine(Media(this.TargetRoot, "cars"), this.carName + ".zip");
            this.SaveNew(car, target, donorPath);
            this.Line("car zip: {0} carbins in FH form + {0} stripped_, {1} other entries as FM4 has them, {2} left out (versiondata.xml ...); {3} entries, headers like {4}", carbins, others, dropped, car.Entries.Count, this.donorMedia);
        }

        private static CarbinModel Model(Dictionary<string, CarbinModel> models, string name)
        {
            CarbinModel m;
            return models.TryGetValue(name, out m) ? m : null;
        }

        private bool AddPhysicsDefinition(ForzaZip car, byte[] maxdata, List<double[]> points)
        {
            XmlDocument doc = new XmlDocument();
            try
            {
                using (MemoryStream stream = new MemoryStream(maxdata))
                {
                    doc.Load(stream);
                }
            }
            catch (XmlException)
            {
                return false;
            }
            byte[] bin = FhPhysicsDefinitionWriter.Build(doc, points);
            if (bin == null)
            {
                return false;
            }
            car.Add("physicsdefinition.bin", bin);
            this.Line("car zip: physicsdefinition.bin {0} bytes (FhPhysicsDefinitionWriter: maxdata spheres + hull from the main model)", bin.Length);
            return true;
        }

        // DashToHorizon (FM4 Anark layout 0x3EF -> FH 0x3F0, sample texts + widths): CarPortToFh.Dash.cs.

        private void SaveNew(ForzaZip archive, string targetPath, string likePath)
        {
            string output = this.Out(targetPath);
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            archive.Save(output);
            this.newZips[targetPath] = likePath;
        }

        // port_log.txt in the car zip (R7, 2026-12-15), as the FM4 / FM3 ports write theirs: the report so far (everything up to the
        // sound). Uninstall reads from it only the "wheel zip: <name>.zip, n carbin(s)" line, the one thing the FH database cannot
        // tell: FH can have the List_Wheels row of a wheel without its zip (FH1 10745 AUD_R8LMS_09), the port then writes the zip.
        private void SaveLog()
        {
            string output = this.Out(Path.Combine(Media(this.TargetRoot, "cars"), this.carName + ".zip"));
            ForzaZip car = new ForzaZip(output);
            ForzaZip.Entry earlier = car.Find("port_log.txt");     // the source is a ported car itself: its record is of the other port
            if (earlier != null)
            {
                car.Remove(earlier);
            }
            car.Add("port_log.txt", Encoding.UTF8.GetBytes(this.Report.ToString()));
            car.Save(output);
            this.Line("car zip: + port_log.txt (this report up to here; Uninstall reads its wheel zip line)");
        }

        #endregion

        #region Wheel zip

        private void BuildWheelZip()
        {
            if (this.wheelFromTarget)
            {
                this.Line("wheel zip: {0}'s own {1}.zip", GameName(this.targetGame), this.wheelName);
                return;
            }
            string path = this.FindSource("wheels", this.wheelName + ".zip");
            if (path == null)
            {
                throw new InvalidOperationException(GameName(this.sourceGame) + " has no wheel zip " + this.wheelName + ".");
            }
            ForzaZip from = new ForzaZip(path);
            object donorWheel = this.target.Scalar("SELECT w.MediaName FROM List_Wheels w JOIN Data_Car c ON c.StockWheelID = w.ID WHERE c.Id = ?", this.donorId);
            string likePath = (donorWheel == null) ? null : Find(Media(this.TargetRoot, "wheels"), S(donorWheel) + ".zip");
            ForzaZip wheel = (likePath == null) ? ForzaZip.CreateLike(from) : ForzaZip.CreateLike(new ForzaZip(likePath));
            int carbins = 0;
            foreach (ForzaZip.Entry e in from.Entries)
            {
                string lower = e.Name.ToLowerInvariant();
                if (lower == "versiondata.xml" || (this.Motorsport2Source && !lower.EndsWith(".carbin") && !lower.EndsWith(".xds")))
                {
                    continue;   // FM2 wheel zips: the model and its textures (Fm2Source.StageWheel)
                }
                byte[] data = from.Read(e);
                if (lower.EndsWith(".carbin"))
                {
                    data = this.WheelCarbinToHorizon(data);   // FM4 / FM3 / FM2 wheel in FH form; FH wheel zips: no stripped files
                    carbins++;
                }
                else if (lower.EndsWith(".xds") && (this.Motorsport3Source || this.Motorsport2Source))
                {
                    data = CarPort.ConvertMotorsport3Texture(data, Path.GetFileName(lower));   // FM3 / FM2 sRGB -> the 360 gamma curve
                }
                wheel.Add(e.Name, data);
            }
            if (this.Motorsport2Source)
            {
                // R4: FM2 wheels have LOD 1-5 only; FH draws LOD 0 up close. Rebuilt from LOD 1 as the FM2 -> FM4 port does, then the
                // FH buffer IDs again (the rebuild changes the buffers).
                CarPort.Motorsport2WheelLod0(wheel, this.wheelName, this.Report);
                foreach (ForzaZip.Entry e in new List<ForzaZip.Entry>(wheel.Entries))
                {
                    if (e.Name.EndsWith(".carbin", StringComparison.OrdinalIgnoreCase))
                    {
                        wheel.Replace(e, CarbinModelToHorizon.WithContentIds(wheel.Read(e)).ToBytes());
                    }
                }
                this.WheelMips(wheel);
            }
            string target = Path.Combine(Media(this.TargetRoot, "wheels"), this.wheelName + ".zip");
            if (File.Exists(target) && !this.ForceWheelConversion)
            {
                throw new InvalidOperationException(GameName(this.targetGame) + " has a wheel zip " + this.wheelName + " without its List_Wheels row: check before overwriting.");
            }
            this.SaveNew(wheel, target, likePath);
            this.Line("wheel zip: {0}.zip, {1} carbin(s) in FH form, {2} entries", this.wheelName, carbins, wheel.Entries.Count);
        }

        // R5 (2026-12-13): FM2 wheel textures have no mipmaps (59 / 60 FM2 wheel zips: wheel.xds, wheel0-3 = level 0 only); every
        // FH1 / FH2 wheel (and FM3 / FM4's) has the full chain (256 -> mip max 8, 512 -> 9). Mip-less wheel textures in FH: the
        // blur ring and rim (fine lines of wheel.xds) shimmer and break up away from the camera. Each mip-less wheel texture is
        // made again at its size, codec and gamma flag with the full chain (texconv, as the brake atlas does).
        private void WheelMips(ForzaZip wheel)
        {
            // The rebuild itself is shared with the FM2 -> FM3 / FM4 wheel zips (CarPort.WheelTextureMips, 2026-12-15).
            List<string> done = CarPort.WheelZipMips(wheel);
            if (done.Count > 0)
            {
                this.Line("wheel zip: mipmaps made (FM2 wheel textures have none, FH's have the full chain): {0}", string.Join(", ", done.ToArray()));
            }
        }

        #endregion

        #region Sound

        // Data_Engine.MediaName -> Engines\EngineTuning.zip <m>_ET.xml -> HarmonicTuning.zip *_HT.xml -> loose Engines\Soundbanks\LOD1\*.fsb;
        // CarModelTuning.zip <car>_CMT.xml. FM4 and FH have the same layout; the banks of the W6 samples are byte-identical. The FH attributes
        // FM4's ETs lack (VolumeAdjustments@ShiftVolume, ExhaustReflection@VolumeModifier) are absent from 636 / 712 of FH1's own ETs: optional,
        // FM4's file stays as it is. A same-name file FH has is ALWAYS kept (user rule 2026-12-15, R33: FH ships its own re-tuned ET / CMT
        // even of cars it does not have, e.g. BMW_M5_09 0.49 against FM3's 0.28); only files FH lacks are ported.
        private void PortSound()
        {
            if (this.Motorsport2Source)
            {
                this.PortSoundMotorsport2();   // CarPortToFh.Sources.cs: no FM2 -> FH converter
                return;
            }
            string sa = Media(this.SourceRoot, "audio", "cars"), ta = Media(this.TargetRoot, "audio", "cars");
            List<string> engines = this.source.Query("SELECT DISTINCT e.MediaName FROM List_UpgradeEngine u JOIN Data_Engine e ON e.EngineID = u.EngineID WHERE u.Ordinal = ?" + ((this.SoundFrom == null) ? "" : " AND u.Level > 0"), this.sourceId).Rows.Select(r => S(r[0])).ToList();   // another car's sound chosen: only the swaps' tunings
            List<string> hts = new List<string>(), banks = new List<string>();
            this.Tunings(sa, ta, "Engines", "EngineTuning.zip", engines.Select(m => new string[] { m + "_ET.xml", m + "_ET.xml" }).ToList(), delegate(string text)
            {
                foreach (Match m in Regex.Matches(text, "\"([^\"]+_HT\\.xml)\"", RegexOptions.IgnoreCase))
                {
                    if (!hts.Contains(m.Groups[1].Value, StringComparer.OrdinalIgnoreCase)) hts.Add(m.Groups[1].Value);
                }
            }, this.CompleteMotorsport3Tuning);
            this.Tunings(sa, ta, "Engines", "HarmonicTuning.zip", hts.Select(h => new string[] { h, h }).ToList(), delegate(string text)
            {
                foreach (Match m in Regex.Matches(text, "Soundbank name=\"([^\"]+)\"", RegexOptions.IgnoreCase))
                {
                    if (!banks.Contains(m.Groups[1].Value, StringComparer.OrdinalIgnoreCase)) banks.Add(m.Groups[1].Value);
                }
            });
            this.Tunings(sa, ta, null, "CarModelTuning.zip", new List<string[]> { new string[] { this.MediaName + "_CMT.xml", this.carName + "_CMT.xml" } }, null);
            int copied = 0, same = 0, kept = 0;
            string packBanks = (this.PackRoot == null) ? null : Path.Combine(Media(this.PackRoot, "audio", "cars"), "Engines\\Soundbanks\\LOD1");
            string sourceBanks = Path.Combine(Path.Combine(Path.Combine(sa, "Engines"), "Soundbanks"), "LOD1");
            string targetBanks = Path.Combine(Path.Combine(Path.Combine(ta, "Engines"), "Soundbanks"), "LOD1");
            foreach (string bank in banks)
            {
                string s = ((packBanks == null) ? null : Find(packBanks, bank)) ?? Find(sourceBanks, bank), t = Find(targetBanks, bank);
                if (s == null)
                {
                    this.Line("sound: WARNING bank {0} is in neither game's LOD1 folder as {1} names it", bank, GameName(this.sourceGame));
                    continue;
                }
                if (t == null)
                {
                    this.Write(Path.Combine(targetBanks, bank), File.ReadAllBytes(s));
                    copied++;
                }
                else if (File.ReadAllBytes(s).SequenceEqual(File.ReadAllBytes(t)))
                {
                    same++;
                }
                else
                {
                    kept++;
                    this.Line("sound: bank {0} differs in {1}: {1}'s kept (its cars use that name)", bank, GameName(this.targetGame));
                }
            }
            this.Line("sound: banks {0} copied (loose, Soundbanks\\LOD1), {1} byte-identical in {2}, {3} {2}'s kept", copied, same, GameName(this.targetGame), kept);
        }

        // names: { source entry, target entry }; follow: called with the text of the file the car ends up using.
        // transform (may be null): the source file as the target gets it (FM3 engine tunings completed, CompleteMotorsport3Tuning).
        private void Tunings(string sa, string ta, string sub, string zipName, List<string[]> names, Action<string> follow, Func<string, byte[], byte[]> transform = null)
        {
            string sourceZip = Find(sub == null ? sa : Path.Combine(sa, sub), zipName), targetZip = Find(sub == null ? ta : Path.Combine(ta, sub), zipName);
            if (sourceZip == null || targetZip == null)
            {
                this.Line("sound: WARNING {0} missing in {1}", zipName, sourceZip == null ? GameName(this.sourceGame) : GameName(this.targetGame));
                return;
            }
            ForzaZip from = new ForzaZip(sourceZip);
            string packFolder = (this.PackRoot == null) ? null : Media(this.PackRoot, "audio", "cars");
            string packZip = (packFolder == null) ? null : Find(sub == null ? packFolder : Path.Combine(packFolder, sub), zipName);
            ForzaZip pack = (packZip == null) ? null : new ForzaZip(packZip);
            ForzaZip to = new ForzaZip(this.Read(targetZip));
            bool changed = false;
            foreach (string[] n in names)
            {
                ForzaZip.Entry packed = (pack == null) ? null : pack.Entries.FirstOrDefault(e => Eq(Path.GetFileName(e.Name), n[0]));
                ForzaZip.Entry se = packed ?? from.Entries.FirstOrDefault(e => Eq(Path.GetFileName(e.Name), n[0]));
                ForzaZip.Entry te = to.Entries.FirstOrDefault(e => Eq(Path.GetFileName(e.Name), n[1]));
                if (se == null)
                {
                    if (te != null && follow != null) follow(Encoding.UTF8.GetString(to.Read(te)));
                    this.Line("sound: {0} {1}: not in {3}{2}", zipName, n[0], te != null ? ", " + GameName(this.targetGame) + "'s" : "", GameName(this.sourceGame));
                    continue;
                }
                byte[] data = ((packed != null) ? pack : from).Read(se);
                if (transform != null)
                {
                    data = transform(n[1], data);
                }
                string users = (te == null) ? "" : this.SoundUsers(to, n[1]);
                if (te != null && te.Crc == ForzaZip.Crc32(data) && te.UncompressedSize == data.Length)
                {
                    this.Line("sound: {0} {1}: same in {2}", zipName, n[1], GameName(this.targetGame));
                }
                else if (te != null)
                {
                    // USER RULE 2026-12-15 (R33): a sound file the target already has is never touched; only missing ones are ported.
                    data = to.Read(te);
                    this.Line("sound: {0} {1}: {2}'s kept ({3})", zipName, n[1], GameName(this.targetGame), users.Length > 0 ? "used by " + users : "it already has the file");
                }
                else
                {
                    if (te != null)
                    {
                        to.Replace(te, data);
                    }
                    else
                    {
                        to.Add(n[1], data);
                    }
                    changed = true;
                    this.Line("sound: {0} {1}: {3}'s {2}", zipName, n[1], te == null ? "added" : "replaces " + GameName(this.targetGame) + "'s unused one", GameName(this.sourceGame));
                }
                if (follow != null)
                {
                    follow(Encoding.UTF8.GetString(data));
                }
            }
            if (changed)
            {
                string output = this.Out(targetZip);
                Directory.CreateDirectory(Path.GetDirectoryName(output));
                to.Save(output);
                this.changedZips.Add(targetZip);
            }
        }

        // FH cars whose sound uses a tuning file: <engine>_ET.xml = an FH car's Data_Engine.MediaName; *_HT.xml = named by such an ET;
        // <car>_CMT.xml = an FH car. "" = none.
        private string SoundUsers(ForzaZip zip, string name)
        {
            if (name.EndsWith("_CMT.xml", StringComparison.OrdinalIgnoreCase))
            {
                return S(this.target.Scalar("SELECT MediaName FROM Data_Car WHERE MediaName = ? COLLATE NOCASE", name.Substring(0, name.Length - 8))).Replace("NULL", "");
            }
            List<string> used = this.target.Query("SELECT DISTINCT e.MediaName FROM List_UpgradeEngine u JOIN Data_Engine e ON e.EngineID = u.EngineID JOIN Data_Car c ON c.Id = u.Ordinal").Rows.Select(r => S(r[0])).ToList();
            if (name.EndsWith("_ET.xml", StringComparison.OrdinalIgnoreCase))
            {
                string engine = name.Substring(0, name.Length - 7);
                return used.Contains(engine, StringComparer.OrdinalIgnoreCase) ? engine : "";
            }
            string et = Find(Media(this.TargetRoot, "audio", "cars", "Engines"), "EngineTuning.zip");
            ForzaZip ets = new ForzaZip(et);
            List<string> users = new List<string>();
            foreach (string engine in used)
            {
                ForzaZip.Entry e = ets.Entries.FirstOrDefault(x => Eq(Path.GetFileName(x.Name), engine + "_ET.xml"));
                if (e != null && Encoding.UTF8.GetString(ets.Read(e)).IndexOf("\"" + name + "\"", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    users.Add(engine);
                }
            }
            return users.Count == 0 ? "" : string.Join(" ", users.Take(3).ToArray()) + (users.Count > 3 ? " +" + (users.Count - 3) : "");
        }

        #endregion

        #region Manifest

        // Media\zipmanifest.xml (version 3, as FM4's): Update for the zips changed, Add for the new ones with the line of a like zip (the donor's).
        private void UpdateManifest()
        {
            string manifest = this.Out(ZipManifest.PathFor(this.TargetRoot));
            if (!File.Exists(manifest))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(manifest));
                File.Copy(Find(Media(this.TargetRoot), "zipmanifest.xml"), manifest);
            }
            foreach (string path in this.changedZips.Distinct())
            {
                if (!ZipManifest.Update(manifest, ZipManifest.GamePath(this.TargetRoot, path), this.Out(path)))
                {
                    this.Line("zipmanifest.xml: WARNING no line for {0}", path);
                }
            }
            foreach (KeyValuePair<string, string> zip in this.newZips)
            {
                if (zip.Value == null || !ZipManifest.Add(manifest, ZipManifest.GamePath(this.TargetRoot, zip.Key), this.Out(zip.Key), ZipManifest.GamePath(this.TargetRoot, zip.Value)))
                {
                    this.Line("zipmanifest.xml: WARNING no line added for {0}", zip.Key);
                }
            }
            this.Line("zipmanifest.xml: {0} lines updated, {1} added", this.changedZips.Distinct().Count(), this.newZips.Count);
        }

        #endregion
    }
}
