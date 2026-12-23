namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Drawing.Drawing2D;
    using System.Drawing.Imaging;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Text;

    // Forza Motorsport 2 as a port source (2026-10-21). FM2 files are not in FM4's form (a .carbin chunk tree, a much
    // older database), so one FM2 car is first laid out as a DlcSource-style stage CarPort reads like the FM3 / FH ones:
    //   model     the FM2 main .carbin written directly in FM4 form (CarbinModel.FromMotorsport2, direct ports 2026-12-12),
    //             its stock wheel as the "wheel" part; no donor model (no undercarriage: FM2 cars have none);
    //             no _lod0 / _cockpit (the port rebuilds them from LOD 1, as for traffic cars);
    //   textures  FM2's nodamage / damage / lights / damagelights (CarPort.ConvertMotorsport3Texture);
    //   wheel     the car's own wheel (FM2 StockWheelID -> List_Wheels) rebuilt on the donor's wheel, a new List_Wheels row;
    //   thumbnail FM2's 256x128 DXT5 picture on FM4's 768x288 A8R8G8B8 canvas (Thumbnail_<new id>.xds, CarPort);
    //   exhaust   exhaust.txt: the donor's backfire points moved to this car's rear end and ride height (an estimate,
    //             the EXHAUST tab of the model view edits them);
    //   files     brakes, carattribs, shadersettings, physics, liverymasks, versiondata: the donor's;
    //   database  a copy of the FM4 database whose donor row is renamed to the FM2 car (MediaName, DisplayName, ModelShort,
    //             Year, Thumbnail): CarPort.Fm2Data then replaces the rows with the car's own FM2 values.
    // The values of the car itself (Fm2CarData / Fm2CarUpgrades / Fm2CarPowertrain) are applied by CarPort.
    public static class Fm2Source
    {
        public const uint TitleId = 0x4D5307EA;

        private const int ThumbnailWidth = 768;
        private const int ThumbnailHeight = 288;

        // The stage folder of one FM2 car; log gets one line per step.
        // overlay: the stage of an FM2 DLC package (DlcSource), whose car zip, merged database and wheels come before the
        // game's (fm2Root); null for the game itself.
        public static void Stage(string fm2Root, string fm4Root, string car, string donor, string stageDir, List<string> log, string overlay)
        {
            Stage(fm2Root, fm4Root, car, donor, stageDir, log, overlay, null);
        }

        // donorRoot: the donor is a car of an installed FM4 pack (disc 2): that pack laid out as a game folder (CarPort.ResolveDonor),
        // where its car and wheel zips are; its database rows are the FM4 folder's. null: the donor is in the FM4 folder.
        public static void Stage(string fm2Root, string fm4Root, string car, string donor, string stageDir, List<string> log, string overlay, string donorRoot)
        {
            string carLow = car.ToLowerInvariant();
            string donorLow = donor.ToLowerInvariant();
            if (Directory.Exists(stageDir))
            {
                Directory.Delete(stageDir, true);
            }
            string media = Path.Combine(stageDir, "Media");
            Directory.CreateDirectory(media);
            string work = stageDir + "_work";
            if (Directory.Exists(work))
            {
                Directory.Delete(work, true);
            }
            string fm2Zip = Path.Combine(Path.Combine(Path.Combine(fm2Root, "Media"), "cars"), carLow + ".zip");
            string fm2DbPath = Path.Combine(Path.Combine(Path.Combine(fm2Root, "Media"), "DB"), "gamedb.slt");
            if (overlay != null)
            {
                string overlayZip = Path.Combine(Path.Combine(Path.Combine(overlay, "Media"), "cars"), carLow + ".zip");
                if (File.Exists(overlayZip))
                {
                    fm2Zip = overlayZip;
                }
                fm2DbPath = Path.Combine(Path.Combine(Path.Combine(overlay, "Media"), "db"), "gamedb.slt");
            }
            string fm4DbPath = Path.Combine(Path.Combine(Path.Combine(fm4Root, "Media"), "db"), "gamedb.slt");
            ForzaZip source = new ForzaZip(fm2Zip);
            ForzaZip.Entry carbinEntry = source.Find(carLow + ".carbin");
            if (carbinEntry == null)
            {
                throw new InvalidOperationException(car + ".zip has no " + carLow + ".carbin.");
            }
            string donorZipPath = ((donorRoot != null) ? GamePaths.FindCar(donorRoot, donor) : null)
                ?? Path.Combine(Path.Combine(Path.Combine(fm4Root, "Media"), "cars"), donor + ".zip");
            using (SqliteDatabase fm4Check = SqliteDatabase.FromBytes(File.ReadAllBytes(fm4DbPath)))
            {
                if (Convert.ToInt64(fm4Check.Scalar("SELECT count(*) FROM Data_Car WHERE MediaName = ? COLLATE NOCASE", donor)) == 0)
                {
                    throw new InvalidOperationException("The donor " + donor + " has no row in the FM4 database (a car of an official DLC car pack: its rows are in the pack). Pick another donor.");
                }
            }
            ForzaZip donorZip = new ForzaZip(donorZipPath);
            try
            {
                // --- model: the FM2 .carbin written directly in FM4 form (CarbinModel.FromMotorsport2, direct ports 2026-12-12,
                // docs/DIRECT_PORTS.md): FM2's parts, meshes, positions, UVs, normals, damage words, baked light, glass shards,
                // emitters and LOD 1..5 driver anchors; tangent frames from the faces' UVs; the FM2 stock wheel as the "wheel"
                // part. No donor model and no OBJ round trip (before: ExportLegacy + CarModelFolder onto the donor's main model,
                // LightingFromMotorsport2, DriverPointsFromFm2).
                Fm2CarbinModel fm2Model = new Fm2CarbinModel(source.Read(carbinEntry));
                List<string> modelNotes = new List<string>();
                CarbinModel main = CarbinModel.FromMotorsport2(fm2Model, StockWheelModel(fm2Root, overlay, fm2DbPath, car, log), modelNotes);
                log.AddRange(modelNotes);
                // The donor's model only for the last fallback of the backfire points (a car without exhaust parts and
                // without FM2 emitters).
                CarbinModel donorMain = new CarbinModel(donorZip.Read(donorZip.Find(donorLow + ".carbin")));
                float donorRear = RearEnd(donorMain);
                List<float[]> donorTips = new List<float[]>();
                for (int i = 0; i < donorMain.ExhaustCount; i++)
                {
                    donorTips.Add(donorMain.GetExhaustTip(i));
                }
                float rear = RearEnd(main);

                string carFolder = Path.Combine(Path.Combine(media, "cars"), car);
                Directory.CreateDirectory(carFolder);

                // --- exhaust: the donor's points at this car's rear end and ride height (estimate, editable)
                double donorRide = 0;
                double ride = 0;
                using (SqliteDatabase fm2Db = SqliteDatabase.FromBytes(File.ReadAllBytes(fm2DbPath)))
                using (SqliteDatabase fm4Db = SqliteDatabase.FromBytes(File.ReadAllBytes(fm4DbPath)))
                {
                    donorRide = ToDouble(fm4Db.Scalar("SELECT FrontStockRideHeight FROM Data_Car WHERE MediaName = ? COLLATE NOCASE", donor));
                    ride = ToDouble(fm2Db.Scalar("SELECT ModelFrontStockRideHeight FROM Data_Car WHERE MediaName = ? COLLATE NOCASE", car));
                }
                // The points come from the car's own exhaust parts (CarbinModel.ExhaustTipsFromParts: rear or side exits;
                // 2026-12-04 it replaced a rule that took Bounds[5], the pipe's FRONT end). The donor's are only the
                // fallback for a car without exhaust parts.
                List<float[]> modelTips = main.ExhaustTipsFromParts();
                if (modelTips.Count > 0)
                {
                    StringBuilder tips = new StringBuilder();
                    tips.AppendLine("# backfire points, x y z (model axes): the rear end of each of the car's own exhaust pipes.");
                    tips.AppendLine("# Edit them in the EXHAUST tab of the model view or here (one line per pipe).");
                    foreach (float[] tip in modelTips)
                    {
                        tips.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0:0.####} {1:0.####} {2:0.####}", tip[0], tip[1], tip[2]));
                    }
                    File.WriteAllText(Path.Combine(stageDir, "exhaust.txt"), tips.ToString());
                    log.Add(string.Format(CultureInfo.InvariantCulture, "exhaust.txt: {0} point(s) computed from the car's exhaust parts", modelTips.Count));
                }
                else if (main.ExhaustCount > 0)
                {
                    // the FM2 model's own emitter records (now in the FM4 header as they are)
                    StringBuilder tips = new StringBuilder();
                    tips.AppendLine("# backfire points, x y z (model axes): the FM2 model's own exhaust emitters.");
                    tips.AppendLine("# Edit them in the EXHAUST tab of the model view or here (one line per pipe).");
                    for (int i = 0; i < main.ExhaustCount; i++)
                    {
                        float[] tip = main.GetExhaustTip(i);
                        tips.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0:0.####} {1:0.####} {2:0.####}", tip[0], tip[1], tip[2]));
                    }
                    File.WriteAllText(Path.Combine(stageDir, "exhaust.txt"), tips.ToString());
                    log.Add(string.Format(CultureInfo.InvariantCulture, "exhaust.txt: {0} point(s) of the FM2 model's own emitters (the car has no exhaust parts)", main.ExhaustCount));
                }
                else if (donorTips.Count > 0)
                {
                    log.Add("exhaust: the car has no exhaust parts; the donor's points moved to its rear end and ride height (an estimate)");
                    StringBuilder tips = new StringBuilder();
                    tips.AppendLine("# backfire points, x y z (model axes): the donor's moved to this car's rear end (z) and ride height (y).");
                    tips.AppendLine("# An estimate: edit them in the EXHAUST tab of the model view or here (one line per pipe).");
                    foreach (float[] tip in donorTips)
                    {
                        tips.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0:0.####} {1:0.####} {2:0.####}", tip[0], tip[1] + (donorRide - ride), tip[2] + (rear - donorRear)));
                    }
                    File.WriteAllText(Path.Combine(stageDir, "exhaust.txt"), tips.ToString());
                    log.Add(string.Format(CultureInfo.InvariantCulture, "exhaust.txt: {0} point(s) of the donor, z {1:+0.###;-0.###}, y {2:+0.###;-0.###}", donorTips.Count, rear - donorRear, donorRide - ride));
                }
                byte[] mainBytes = main.ToBytes();
                new CarbinModel(mainBytes);     // reread check
                File.WriteAllBytes(Path.Combine(carFolder, carLow + ".carbin"), mainBytes);

                // --- textures
                foreach (string texture in new string[] { "nodamage", "damage", "lights", "damagelights" })
                {
                    ForzaZip.Entry entry = source.Find(texture + ".xds");
                    if (entry == null)
                    {
                        log.Add("  no " + texture + ".xds in the FM2 car");
                        continue;
                    }
                    File.WriteAllBytes(Path.Combine(carFolder, texture + ".xds"), CarPort.ConvertMotorsport3Texture(source.Read(entry), texture + ".xds"));
                }
                // The paint variants the car's colours name (Combo_Colors BaseTexture / DamageTexture, e.g. nodamagewhite.tga ->
                // NodamageWhite.xds in the FM2 zip): the port keeps FM2's colours (Fm2CarData.ApplyColors), so their textures too.
                using (SqliteDatabase fm2Db = SqliteDatabase.FromBytes(File.ReadAllBytes(fm2DbPath)))
                {
                    List<string> variants = new List<string>();
                    if (fm2Db.Scalar("SELECT name FROM sqlite_master WHERE type = 'table' AND name = 'Combo_Colors'") != null)
                    {
                        foreach (object[] row in fm2Db.Query("SELECT c.BaseTexture, c.DamageTexture FROM Combo_Colors c JOIN Data_Car d ON d.Id = c.Ordinal WHERE d.MediaName = ? COLLATE NOCASE", car).Rows)
                        {
                            foreach (object value in row)
                            {
                                string texture = Path.GetFileNameWithoutExtension(Convert.ToString(value, CultureInfo.InvariantCulture).Trim()).ToLowerInvariant();
                                if (texture.Length > 0 && texture != "nodamage" && texture != "damage" && !variants.Contains(texture))
                                {
                                    variants.Add(texture);
                                }
                            }
                        }
                    }
                    foreach (string texture in variants)
                    {
                        ForzaZip.Entry entry = source.Find(texture + ".xds");
                        if (entry == null)
                        {
                            log.Add("  colour texture " + texture + ".xds named by the car's colours is not in the FM2 car");
                            continue;
                        }
                        File.WriteAllBytes(Path.Combine(carFolder, texture + ".xds"), CarPort.ConvertMotorsport3Texture(source.Read(entry), texture + ".xds"));
                        log.Add("  colour texture " + texture + ".xds");
                    }
                }

                // --- the car's own livery masks (user 2026-12-10: "assolutamente devi portare i mask dal source"; the donor's
                // put the Lingenfelter's front bumper layer on its left side): FM2's Masks.xml as it is, its A8R8G8B8 .xds as
                // the game's tga. Only when the FM2 car has none that read are the donor's taken.
                bool ownMasks = OwnLiveryMasks(source, carFolder, log);

                // --- the car's own files (direct ports 2026-12-12; before: the donor's brakes, carattribs, shadersettings,
                // physics and versiondata): FM2's ShaderSettings.xml as it is (the port keeps the parameters FM4 has for the
                // materials the models use), FM2's Physics\MAXData.xml in FM4's form, carattribs.xml = FM4's standard (FM2 has
                // no per-car carattribs, only the game-wide Media\cars\GlobalCarAttribs.xml). No brake files: FM2 cars have none,
                // the port adds FM4's generic brakes with the FM2 car's own pistons (ReplacePlaceholderBrakes, fm2Stage).
                OwnCarFiles(source, carFolder, log);
                // --- from the donor only: its livery masks when the FM2 car has none that read (versiondata.xml, build
                // metadata FM2 has none of, is added by the port as for every source without one)
                foreach (ForzaZip.Entry entry in donorZip.Entries)
                {
                    string name = entry.Name.ToLowerInvariant();
                    if (!(name.StartsWith("liverymasks/") && !ownMasks))
                    {
                        continue;
                    }
                    string target = entry.Name;
                    string path = Path.Combine(carFolder, target.Replace('/', '\\'));
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    File.WriteAllBytes(path, donorZip.Read(entry));
                }
                DlcPackage.WriteStoredZip(carFolder, carFolder + ".zip");
                Directory.Delete(carFolder, true);

                // --- database
                string dbDir = Path.Combine(media, "db");
                Directory.CreateDirectory(dbDir);
                string db = Path.Combine(dbDir, "gamedb.slt");
                File.Copy(fm4DbPath, db);
                using (SqliteDatabase fm2Db = SqliteDatabase.FromBytes(File.ReadAllBytes(fm2DbPath)))
                using (SqliteDatabase stageDb = SqliteDatabase.FromBytes(File.ReadAllBytes(db)))
                {
                    SqliteDatabase.Result row = fm2Db.Query("SELECT Id, DisplayName, ModelShort, Year, StockWheelID FROM Data_Car WHERE MediaName = ? COLLATE NOCASE", car);
                    if (row.Rows.Count == 0)
                    {
                        throw new InvalidOperationException("The FM2 database has no car " + car + ".");
                    }
                    object[] fm2Row = row.Rows[0];
                    long fm2Id = Convert.ToInt64(fm2Row[0]);
                    // A car of this name already in the target (ported earlier): not the one the port reads. Not when the
                    // donor has the car's own name (FM4's FER_GTO_84 as donor of FM2's): that row is the donor itself.
                    if (!string.Equals(car, donor, StringComparison.OrdinalIgnoreCase))
                    {
                        stageDb.Execute("DELETE FROM Data_Car WHERE MediaName = ? COLLATE NOCASE", car);
                    }
                    string thumbnail = "game:\\Media\\UI\\Textures\\Thumbnails\\Thumbnail_" + fm2Id.ToString(CultureInfo.InvariantCulture) + ".xds";
                    stageDb.Execute("UPDATE Data_Car SET MediaName = ?, DisplayName = ?, ModelShort = ?, Year = ?, Thumbnail = ? WHERE MediaName = ? COLLATE NOCASE", car, fm2Row[1], fm2Row[2], fm2Row[3], thumbnail, donor);
                    log.Add(string.Format("database: donor row renamed to {0} ({1} / {2}, {3})", car, fm2Row[1], fm2Row[2], fm2Row[3]));
                    StageWheel(overlay, fm2Root, fm4Root, fm2Db, stageDb, media, work, car, donor, fm2Row[4], log, donorRoot);
                    File.WriteAllBytes(db, stageDb.ToBytes());
                    Thumbnail(overlay, fm2Root, media, fm2Id, log);
                }

                // --- strings (FM2's), audio (FM2's engine sound converted, StageSound), marker
                string tables = Path.Combine(media, "StringTables");
                Directory.CreateDirectory(tables);
                string tablesRoot = (overlay != null && Directory.Exists(Path.Combine(Path.Combine(overlay, "Media"), "StringTables"))) ? overlay : fm2Root;
                foreach (string zip in Directory.GetFiles(Path.Combine(Path.Combine(tablesRoot, "Media"), "StringTables"), "*.zip"))
                {
                    File.Copy(zip, Path.Combine(tables, Path.GetFileName(zip).ToUpperInvariant().Replace(".ZIP", ".zip")));
                }
                string audio = Path.Combine(Path.Combine(media, "audio"), "cars");
                string engines = Path.Combine(audio, "Engines");
                // The FM2 car's own engine sound for FM4 (Fm2SoundToNewer): ET / HTs / CMT in the stage zips, the banks loose in
                // Engines\Soundbanks\LOD1; CarPort.PortSound imports them as from any FM4 source. Empty zips when FM2 has none.
                Dictionary<string, Dictionary<string, byte[]>> sound = StageSound(fm2Root, overlay, fm4Root, car, fm2DbPath, Path.Combine(Path.Combine(engines, "Soundbanks"), "LOD1"), log);
                foreach (string folder in new string[] { Path.Combine(audio, "CarModelTuning"), Path.Combine(engines, "EngineTuning"), Path.Combine(engines, "HarmonicTuning") })
                {
                    Directory.CreateDirectory(folder);
                    Dictionary<string, byte[]> entries = sound[Path.GetFileName(folder)];
                    foreach (KeyValuePair<string, byte[]> entry in entries)
                    {
                        File.WriteAllBytes(Path.Combine(folder, entry.Key), entry.Value);
                    }
                    if (entries.Count == 0)
                    {
                        File.WriteAllText(Path.Combine(folder, "readme.txt"), "empty");
                    }
                    DlcPackage.WriteStoredZip(folder, folder + ".zip");
                    Directory.Delete(folder, true);
                }
                File.WriteAllLines(Path.Combine(stageDir, DlcSource.Marker), new string[] { "title=" + TitleId.ToString("X8", CultureInfo.InvariantCulture), "offer=0", "package=" + fm2Zip });
                log.Add("stage ready: " + stageDir);
            }
            finally
            {
                if (Directory.Exists(work))
                {
                    Directory.Delete(work, true);
                }
            }
        }

        // The car's own wheel: FM2 StockWheelID -> List_Wheels.MediaName, rebuilt on the FM4 donor's wheel (its LOD 0 is
        // dropped, the port rebuilds it from LOD 1), a List_Wheels row (the id of the same wheel in the target, else the
        // next free one) and its WheelNormOffsets. A car without a findable wheel keeps the donor's.
        // The FM2 car's LiveryMasks (Masks.xml + front / back / top / left / right / wing .xds, A8R8G8B8 Size x Size) written
        // into the staged car folder as FM4 keeps them (Masks.xml + lowercase .tga). False, nothing written, when the car has
        // no Masks.xml or a mask its Masks.xml calls valid is missing or does not read: the donor's are taken then.
        // (internal: also the FM2 -> FH port, CarPortToFh.Sources.cs)
        internal static bool OwnLiveryMasks(ForzaZip source, string carFolder, List<string> log)
        {
            ForzaZip.Entry xml = null;
            foreach (ForzaZip.Entry entry in source.Entries)
            {
                if (string.Equals(entry.Name.Replace('\\', '/'), "LiveryMasks/Masks.xml", StringComparison.OrdinalIgnoreCase))
                {
                    xml = entry;
                }
            }
            if (xml == null)
            {
                log.Add("  livery masks: the FM2 car has none, the donor's taken");
                return false;
            }
            byte[] xmlBytes = source.Read(xml);
            Dictionary<string, byte[]> tgas = new Dictionary<string, byte[]>();
            try
            {
                System.Xml.XmlDocument doc = new System.Xml.XmlDocument();
                doc.LoadXml(System.Text.Encoding.UTF8.GetString(xmlBytes).Trim('﻿', ' ', '\r', '\n', '\t', '\0'));
                foreach (string view in LiveryMaskGenerator.Views)
                {
                    System.Xml.XmlElement element = doc.DocumentElement.SelectSingleNode(view) as System.Xml.XmlElement;
                    if (element == null || !string.Equals(element.GetAttribute("valid"), "true", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    ForzaZip.Entry file = null;
                    foreach (ForzaZip.Entry entry in source.Entries)
                    {
                        if (string.Equals(entry.Name.Replace('\\', '/'), "LiveryMasks/" + view + ".xds", StringComparison.OrdinalIgnoreCase))
                        {
                            file = entry;
                        }
                    }
                    XdsTexture texture = (file == null) ? null : new XdsTexture(source.Read(file));
                    if (texture == null || texture.Codec != DxtFormat.A8R8G8B8 || texture.Width != LiveryMaskGenerator.Size || texture.Height != LiveryMaskGenerator.Size)
                    {
                        log.Add("  livery masks: the FM2 car's " + view + " is missing or not " + LiveryMaskGenerator.Size + " x " + LiveryMaskGenerator.Size + " A8R8G8B8, the donor's taken");
                        return false;
                    }
                    tgas[view.ToLowerInvariant()] = LiveryMaskGenerator.GameTga(texture.ReadLevelBlocks(0));
                }
            }
            catch (Exception ex)
            {
                log.Add("  livery masks: the FM2 car's do not read (" + ex.Message + "), the donor's taken");
                return false;
            }
            string folder = Path.Combine(carFolder, "LiveryMasks");
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, "Masks.xml"), xmlBytes);
            foreach (KeyValuePair<string, byte[]> tga in tgas)
            {
                File.WriteAllBytes(Path.Combine(folder, tga.Key + ".tga"), tga.Value);
            }
            log.Add("  livery masks: the FM2 car's own (" + string.Join(", ", new List<string>(tgas.Keys).ToArray()) + ")");
            return true;
        }

        // The car zip's own files from the FM2 car (direct ports 2026-12-12, E:\DEV\fm4dev\DirectPorts\fm2tofm4 README round 2).
        internal static void OwnCarFiles(ForzaZip source, string carFolder, List<string> log)
        {
            ForzaZip.Entry shader = FindEntry(source, "ShaderSettings.xml");
            if (shader != null)
            {
                File.WriteAllBytes(Path.Combine(carFolder, "shadersettings.xml"), source.Read(shader));
                log.Add("  shadersettings.xml: the FM2 car's own");
            }
            else
            {
                File.WriteAllText(Path.Combine(carFolder, "shadersettings.xml"), "<ShaderSettings>\r\n</ShaderSettings>\r\n");
                log.Add("  shadersettings.xml: the FM2 car has none, an empty one (every material at its shader's default)");
            }
            File.WriteAllText(Path.Combine(carFolder, "carattribs.xml"), Fm4StandardCarAttribs);
            log.Add("  carattribs.xml: FM4's standard (the most common value of every element over FM4's 313 cars; FM2 has no per-car file)");
            ForzaZip.Entry max = FindEntry(source, "Physics/MAXData.xml");
            if (max == null)
            {
                throw new InvalidOperationException("The FM2 car has no Physics\\MAXData.xml (its collision).");
            }
            Directory.CreateDirectory(Path.Combine(carFolder, "physics"));
            File.WriteAllText(Path.Combine(carFolder, Path.Combine("physics", "maxdata.xml")), MaxDataToMotorsport4(source.Read(max), log));
        }

        private static ForzaZip.Entry FindEntry(ForzaZip zip, string name)
        {
            foreach (ForzaZip.Entry entry in zip.Entries)
            {
                if (string.Equals(entry.Name.Replace('\\', '/'), name, StringComparison.OrdinalIgnoreCase))
                {
                    return entry;
                }
            }
            return null;
        }

        // FM4's per-car carattribs.xml made of the most common value of every element and attribute over FM4's 313 car files
        // (fm2tofm4 attrsurvey, 2026-12-12): shares 97-100% except Damage (249-273 of 301, FM4's standard curve) and the gauges'
        // tick counts (0 on 116-280 of 301: FM2 cars have no analogue needles). DriverHandsOffset is set by the port from the
        // steering wheel (DriverHandsFromSteeringWheel); the Driver offsets stay 0 for FM2 cars (NeutralDriverOffsets). The
        // part drop list = FM4's Media\cars\CarAttribs.xml (the game-wide default) and the most common per-car list.
        private const string Fm4StandardCarAttribs =
            "<CarAttributes Version=\"15\">\r\n" +
            "  <DriverHandsSteeringWheelOverride value=\"0.000000\" />\r\n" +
            "  <Use10_2Animations value=\"0\" />\r\n" +
            "  <SteeringWheelAngleOverride value=\"0.000000\" />\r\n" +
            "  <CockpitNearPlane value=\"0.100000\" />\r\n" +
            "  <DriverHandsOffset value.x=\"0.000000\" value.y=\"0.000000\" value.z=\"0.000000\" value.w=\"0.000000\" />\r\n" +
            "  <DriverHandsScale value=\"1.000000\" />\r\n" +
            "  <CockpitShadowScale value=\"0.500000\" />\r\n" +
            "  <Gauges>\r\n" +
            "    <Speed NumTicks=\"0\" />\r\n" +
            "    <Tach NumTicks=\"0\" />\r\n" +
            "    <Fuel NumTicks=\"0\" />\r\n" +
            "    <Boost NumTicks=\"0\" />\r\n" +
            "  </Gauges>\r\n" +
            "  <CarDebris>\r\n" +
            "    <Mechanical MaxDropCount_DamageCosmetic=\"1000\" MaxDropCount_DamageLimited=\"1000\" MaxDropCount_DamageFull=\"1000\" MinDropForce=\"1.000000\" MaxDropForce=\"100.000000\" Area=\"\" />\r\n" +
            "    <Fiber MaxDropCount_DamageCosmetic=\"1000\" MaxDropCount_DamageLimited=\"1000\" MaxDropCount_DamageFull=\"1000\" MinDropForce=\"1.000000\" MaxDropForce=\"100.000000\" Area=\"\" />\r\n" +
            "    <Frame MaxDropCount_DamageCosmetic=\"1000\" MaxDropCount_DamageLimited=\"1000\" MaxDropCount_DamageFull=\"1000\" MinDropForce=\"1.000000\" MaxDropForce=\"100.000000\" Area=\"\" />\r\n" +
            "    <Crumb MaxDropCount_DamageCosmetic=\"1000\" MaxDropCount_DamageLimited=\"1000\" MaxDropCount_DamageFull=\"1000\" MinDropForce=\"1.000000\" MaxDropForce=\"100.000000\" Area=\"\" />\r\n" +
            "  </CarDebris>\r\n" +
            "  <UseDamageValues />\r\n" +
            "  <Damage Version=\"3\" value=\"1.000000\">\r\n" +
            "    <DamageScalars speed=\"5.000000\" radius=\"0.300000\" damage=\"0.500000\" />\r\n" +
            "    <DamageScalars speed=\"35.000000\" radius=\"1.300000\" damage=\"1.500000\" />\r\n" +
            "    <DamageScalars speed=\"98.000000\" radius=\"3.200000\" damage=\"2.500000\" />\r\n" +
            "    <PartDropValues>\r\n" +
            "      <partDrop partName=\"bumperF\" dropValue=\"0.400000\" />\r\n" +
            "      <partDrop partName=\"bumperR\" dropValue=\"0.300000\" />\r\n" +
            "      <partDrop partName=\"exhaust\" dropValue=\"0.400000\" />\r\n" +
            "      <partDrop partName=\"exhaustL\" dropValue=\"0.400000\" />\r\n" +
            "      <partDrop partName=\"exhaustR\" dropValue=\"0.400000\" />\r\n" +
            "      <partDrop partName=\"mirrorL\" dropValue=\"0.100000\" />\r\n" +
            "      <partDrop partName=\"mirrorR\" dropValue=\"0.100000\" />\r\n" +
            "      <partDrop partName=\"wing\" dropValue=\"0.300000\" />\r\n" +
            "    </PartDropValues>\r\n" +
            "    <PartDropGlobalScalar value=\"1.000000\" />\r\n" +
            "    <DamageScrape ScrapeMinSpeed=\"0.010000\" ScrapeMaxSpeed=\"0.300000\" ScrapeRadius=\"1.300000\" ScrapeDamage=\"0.080000\" DamageBias=\"0.750000\" ScrapeBias=\"0.700000\" GlassDamageCausingBreak=\"0.005000\" />\r\n" +
            "  </Damage>\r\n" +
            "  <Tires FrontTireScale=\"1.000000\" RearTireScale=\"1.000000\" />\r\n" +
            "  <Driver Version=\"6\" BodyLean=\"0.000000\" ButtOffset.x=\"0.000000\" ButtOffset.y=\"0.000000\" ButtOffset.z=\"0.000000\" ButtOffset.w=\"0.000000\" BodyScale=\"1.000000\" " +
            "LeftHandOffset.x=\"0.000000\" LeftHandOffset.y=\"0.000000\" LeftHandOffset.z=\"0.000000\" LeftHandOffset.w=\"0.000000\" RightHandOffset.x=\"0.000000\" RightHandOffset.y=\"0.000000\" RightHandOffset.z=\"0.000000\" RightHandOffset.w=\"0.000000\" " +
            "ShifterOffset.x=\"0.000000\" ShifterOffset.y=\"0.000000\" ShifterOffset.z=\"0.000000\" ShifterOffset.w=\"0.000000\" HandBrakeOffset.x=\"0.000000\" HandBrakeOffset.y=\"0.000000\" HandBrakeOffset.z=\"0.000000\" HandBrakeOffset.w=\"0.000000\" " +
            "HasPaddleShifter=\"0\" HasNoHandBrake=\"0\" ForwardAccelerationScale=\"0.500000\" LateralAccelerationScale=\"1.000000\" IKGuideScale.x=\"2.000000\" IKGuideScale.y=\"1.000000\" IKGuideScale.z=\"-2.000000\" IKGuideScale.w=\"0.000000\" " +
            "IKGuideTranslation.x=\"0.000000\" IKGuideTranslation.y=\"-0.500000\" IKGuideTranslation.z=\"0.000000\" IKGuideTranslation.w=\"0.000000\" ButtOffsetLOD0.x=\"0.000000\" ButtOffsetLOD0.y=\"0.000000\" ButtOffsetLOD0.z=\"0.000000\" ButtOffsetLOD0.w=\"0.000000\" " +
            "LeftHandOffsetLOD0.x=\"0.000000\" LeftHandOffsetLOD0.y=\"0.000000\" LeftHandOffsetLOD0.z=\"0.000000\" LeftHandOffsetLOD0.w=\"0.000000\" RightHandOffsetLOD0.x=\"0.000000\" RightHandOffsetLOD0.y=\"0.000000\" RightHandOffsetLOD0.z=\"0.000000\" RightHandOffsetLOD0.w=\"0.000000\" />\r\n" +
            "  <General OpenCockpit=\"0\" />\r\n" +
            "</CarAttributes>\r\n";

        // FM4's contact spheres (Flags 1, radius 0.05) in the car's bounding box: medians over the 219 FM4 cars with 12 of them
        // (fm2tofm4 contact; quartiles within 0.01-0.05 of the box), left and right averaged; x / half width, (y - MinY) /
        // height, (z - MinZ) / length (z forward). Order as FM4 lists them: left low front, low rear, mid front, mid rear, top
        // front, top rear, then the right side mirrored in reverse.
        private static readonly double[][] Fm4ContactLayout = new double[][]
        {
            new double[] { -0.946, 0.135, 0.986 }, new double[] { -0.948, 0.145, 0.013 }, new double[] { -0.946, 0.510, 0.974 },
            new double[] { -0.943, 0.696, 0.025 }, new double[] { -0.594, 0.957, 0.542 }, new double[] { -0.591, 0.961, 0.320 },
            new double[] { 0.591, 0.961, 0.320 }, new double[] { 0.594, 0.957, 0.542 }, new double[] { 0.943, 0.696, 0.025 },
            new double[] { 0.946, 0.510, 0.974 }, new double[] { 0.948, 0.145, 0.013 }, new double[] { 0.946, 0.135, 0.986 },
        };

        // FM2's Physics\MAXData.xml in FM4's form (the reverse of CarPortToFm2.MaxDataToFm2; fm2tofm4 maxsurvey on the 79 cars both
        // games have): Misc, BottomCenterWheelbasePos, CollSpheres scales and the box as FM2 has them; FM2's spheres are FM4's
        // body spheres (Flags 2: on 57 of the 79 cars FM4 has exactly FM2's 20); FM4's 12 contact spheres (Flags 1, every FM4
        // car has 12-23) laid out in the box (Fm4ContactLayout); BoundingBox MinY = FM4's rule, the ground: - ride height
        // + 0.004 (median over FM4's 313 cars, MinY + FrontStockRideHeight), FM2's MinY being the body's bottom.
        private static string MaxDataToMotorsport4(byte[] data, List<string> log)
        {
            System.Xml.XmlDocument doc = new System.Xml.XmlDocument();
            doc.LoadXml(Encoding.UTF8.GetString(data).Trim('\uFEFF', ' ', '\r', '\n', '\t', '\0'));
            System.Xml.XmlElement misc = (System.Xml.XmlElement) doc.SelectSingleNode("/MAXData/Misc");
            System.Xml.XmlElement box = (System.Xml.XmlElement) doc.SelectSingleNode("/MAXData/Collision/BoundingBox");
            System.Xml.XmlElement spheres = (System.Xml.XmlElement) doc.SelectSingleNode("/MAXData/Collision/CollSpheres");
            if (misc == null || box == null || spheres == null)
            {
                throw new InvalidOperationException("The FM2 car's MAXData.xml has no Misc, BoundingBox or CollSpheres.");
            }
            StringBuilder xml = new StringBuilder();
            xml.Append("<MAXData>\r\n  <Misc").Append(Attributes(misc, null, null)).Append(">\r\n");
            System.Xml.XmlElement centre = (System.Xml.XmlElement) misc.SelectSingleNode("BottomCenterWheelbasePos");
            if (centre != null)
            {
                xml.Append("    <BottomCenterWheelbasePos").Append(Attributes(centre, null, null)).Append("/>\r\n");
            }
            xml.Append("  </Misc>\r\n  <Collision>\r\n");
            double ride = MaxValue(misc, "FrontStockRideHeight", double.NaN);
            double minY = double.IsNaN(ride) ? MaxValue(box, "MinY", 0) : -ride + 0.004;
            string minYText = minY.ToString("0.000000", CultureInfo.InvariantCulture);
            xml.Append("    <BoundingBox").Append(Attributes(box, "MinY", minYText)).Append("/>\r\n");
            xml.Append("    <CollSpheres").Append(Attributes(spheres, null, null)).Append(">\r\n");
            int n = 0;
            foreach (System.Xml.XmlNode node in spheres.ChildNodes)
            {
                System.Xml.XmlElement sphere = node as System.Xml.XmlElement;
                if (sphere == null)
                {
                    continue;
                }
                xml.AppendFormat(CultureInfo.InvariantCulture, "      <Sphere{0}{1} Flags=\"2\"/>\r\n", n++, Attributes(sphere, "Flags", null));
            }
            int body = n;
            double minX = MaxValue(box, "MinX", 0), maxX = MaxValue(box, "MaxX", 0), maxY = MaxValue(box, "MaxY", 0), minZ = MaxValue(box, "MinZ", 0), maxZ = MaxValue(box, "MaxZ", 0);
            double cx = 0, hw = (maxX - minX) / 2;   // FM4 lays its contact spheres out mirrored about x = 0 (BMW_M3E30_91: +-0.8)
            foreach (double[] c in Fm4ContactLayout)
            {
                xml.AppendFormat(CultureInfo.InvariantCulture, "      <Sphere{0} Radius=\"0.050000\" PosX=\"{1:0.000000}\" PosY=\"{2:0.000000}\" PosZ=\"{3:0.000000}\" Flags=\"1\"/>\r\n",
                    n++, cx + (c[0] * hw), minY + (c[1] * (maxY - minY)), minZ + (c[2] * (maxZ - minZ)));
            }
            xml.Append("    </CollSpheres>\r\n  </Collision>\r\n</MAXData>\r\n");
            log.Add(string.Format(CultureInfo.InvariantCulture, "  physics/maxdata.xml: the FM2 car's own collision in FM4's form: {0} body spheres (Flags 2), 12 contact spheres by FM4's layout in its box (Flags 1), box MinY {1} -> {2} (- ride height {3:0.000000} + 0.004)", body, box.GetAttribute("MinY"), minYText, ride));
            return xml.ToString();
        }

        // The element's attributes as text, ' name="value"' each, one replaced (value null: left out).
        private static string Attributes(System.Xml.XmlElement element, string replace, string value)
        {
            StringBuilder text = new StringBuilder();
            foreach (System.Xml.XmlAttribute attribute in element.Attributes)
            {
                if (replace != null && attribute.Name == replace)
                {
                    if (value != null)
                    {
                        text.AppendFormat(" {0}=\"{1}\"", attribute.Name, value);
                    }
                    continue;
                }
                text.AppendFormat(" {0}=\"{1}\"", attribute.Name, System.Security.SecurityElement.Escape(attribute.Value));
            }
            return text.ToString();
        }

        private static double MaxValue(System.Xml.XmlElement element, string name, double missing)
        {
            double value;
            return double.TryParse(element.GetAttribute(name), NumberStyles.Float, CultureInfo.InvariantCulture, out value) ? value : missing;
        }

        // The FM2 model of the car's stock wheel (FM2 Data_Car.StockWheelID -> List_Wheels.MediaName, Media\wheels; the DLC
        // overlay's first), for the "wheel" part of the main model (CarbinModel.FromMotorsport2). null when it is not found.
        internal static Fm2CarbinModel StockWheelModel(string fm2Root, string overlay, string fm2DbPath, string car, List<string> log)
        {
            try
            {
                string media;
                using (SqliteDatabase fm2Db = SqliteDatabase.FromBytes(File.ReadAllBytes(fm2DbPath)))
                {
                    media = fm2Db.Scalar("SELECT w.MediaName FROM Data_Car c JOIN List_Wheels w ON w.ID = c.StockWheelID WHERE c.MediaName = ? COLLATE NOCASE", car) as string;
                }
                if (string.IsNullOrEmpty(media))
                {
                    log.Add("main model: the FM2 car's stock wheel is not in the FM2 database");
                    return null;
                }
                string low = media.ToLowerInvariant();
                string zip = Path.Combine(Path.Combine(Path.Combine(fm2Root, "Media"), "wheels"), low + ".zip");
                if (overlay != null && File.Exists(Path.Combine(Path.Combine(Path.Combine(overlay, "Media"), "wheels"), low + ".zip")))
                {
                    zip = Path.Combine(Path.Combine(Path.Combine(overlay, "Media"), "wheels"), low + ".zip");
                }
                if (!File.Exists(zip))
                {
                    log.Add("main model: the FM2 stock wheel " + media + " has no zip");
                    return null;
                }
                ForzaZip wheel = new ForzaZip(zip);
                ForzaZip.Entry entry = wheel.Find(low + ".carbin");
                return (entry == null || !Fm2CarbinModel.CanRead(wheel.Read(entry))) ? null : new Fm2CarbinModel(wheel.Read(entry));
            }
            catch (Exception exception)
            {
                log.Add("main model: the FM2 stock wheel is not read (" + exception.Message + ")");
                return null;
            }
        }

        private static void StageWheel(string overlay, string fm2Root, string fm4Root, SqliteDatabase fm2Db, SqliteDatabase stageDb, string media, string work, string car, string donor, object stockWheel, List<string> log, string donorRoot)
        {
            SqliteDatabase.Result wheel = fm2Db.Query("SELECT MediaName, Mass FROM List_Wheels WHERE ID = ?", stockWheel);
            if (wheel.Rows.Count == 0 || !(wheel.Rows[0][0] is string))
            {
                log.Add("wheel: the FM2 car's wheel is not in the FM2 database, the donor's stays");
                return;
            }
            string wheelMedia = (string) wheel.Rows[0][0];
            string wheelLow = wheelMedia.ToLowerInvariant();
            string fm2WheelZip = Path.Combine(Path.Combine(Path.Combine(fm2Root, "Media"), "wheels"), wheelLow + ".zip");
            if (overlay != null && File.Exists(Path.Combine(Path.Combine(Path.Combine(overlay, "Media"), "wheels"), wheelLow + ".zip")))
            {
                fm2WheelZip = Path.Combine(Path.Combine(Path.Combine(overlay, "Media"), "wheels"), wheelLow + ".zip");
            }
            if (!File.Exists(fm2WheelZip))
            {
                log.Add("wheel: " + wheelMedia + "'s zip is missing, the donor's stays");
                return;
            }
            ForzaZip wheelSource = new ForzaZip(fm2WheelZip);
            ForzaZip.Entry wheelCarbin = wheelSource.Find(wheelLow + ".carbin");
            if (wheelCarbin == null)
            {
                log.Add("wheel: " + wheelMedia + " has no carbin, the donor's stays");
                return;
            }
            // The FM2 wheel written directly in FM4 form (CarbinModel.WheelFromMotorsport2, direct ports 2026-12-12): FM2's own
            // rim AND tire (its tire UVs are FM4's tire layout), sized for the car's declared rim / tire by the rules the OBJ route
            // applied (rim seat, FM4's 1.084 x rim, tire to the declared radius); no donor wheel. FM2 models its rims smaller than
            // the car's declared size (AB Flug RX-7 18": rim 0.967 x the nominal radius, FM4's stock wheels 1.084 x, tire 0.955 x
            // the declared tire, FM4's 1.000 x; FHtoFM3\wheel4.exe, 337 FM4 wheels, 2026-11-22). LOD 0: the port rebuilds it.
            double nominal = 0, tireOuter = 0;
            SqliteDatabase.Result spec = fm2Db.Query("SELECT \"StockTire-FrontWheel-in\", \"StockTire-FrontWidth-mm\", \"StockTire-FrontAspect-pct\" FROM Data_Car WHERE MediaName = ? COLLATE NOCASE", car);
            if (spec.Rows.Count > 0 && spec.Rows[0][0] != null && !(spec.Rows[0][0] is DBNull))
            {
                nominal = Convert.ToDouble(spec.Rows[0][0], CultureInfo.InvariantCulture) * 0.0127;
                tireOuter = (spec.Rows[0][1] is DBNull || spec.Rows[0][2] is DBNull) ? 0
                    : nominal + (Convert.ToDouble(spec.Rows[0][1], CultureInfo.InvariantCulture) / 1000 * Convert.ToDouble(spec.Rows[0][2], CultureInfo.InvariantCulture) / 100);
            }
            List<string> wheelNotes = new List<string>();
            CarbinModel model;
            try
            {
                model = CarbinModel.WheelFromMotorsport2(new Fm2CarbinModel(wheelSource.Read(wheelCarbin)), nominal, tireOuter, wheelNotes);
            }
            catch (Exception exception)
            {
                // 407 of FM2's 411 wheel zips convert (fm2tofm4 wheelcheck): por_550_56 has 64-byte vertices, three
                // aftermarket wheels (5zigen_hyper_5zr_02, enkei_rs5, mht_crossover_wheel) another header.
                log.Add("wheel: " + wheelMedia + " cannot be read as an FM2 wheel (" + exception.Message + "), the donor's stays");
                return;
            }
            log.AddRange(wheelNotes);
            // The wheel is sized for this car's declared tire. When another FM2 car uses the same wheel with a different tire
            // (RX-7 AB Flug 245/40 R18 and Supra S900 255/35 R18; 6 FM2 wheels, 2026-11-22), one wheel zip for both made the
            // last staged car win: this car gets its own wheel, named after the car as FM2 names its wheels and as
            // Duplicate Car names an own wheel.
            string stagedMedia = wheelMedia;
            if (!string.Equals(wheelMedia, car, StringComparison.OrdinalIgnoreCase) && SharedWithOtherTire(fm2Db, stockWheel, car))
            {
                stagedMedia = car;
                log.Add("wheel: " + wheelMedia + " is shared with an FM2 car of another tire size, this car gets its own wheel " + stagedMedia);
            }
            string stagedLow = stagedMedia.ToLowerInvariant();
            string wheelFolder = Path.Combine(Path.Combine(media, "wheels"), stagedMedia);
            Directory.CreateDirectory(wheelFolder);
            File.WriteAllBytes(Path.Combine(wheelFolder, stagedLow + ".carbin"), model.ToBytes());
            foreach (string texture in new string[] { "wheel", "wheel0", "wheel1", "wheel2", "wheel3" })
            {
                ForzaZip.Entry entry = wheelSource.Find(texture + ".xds");
                if (entry != null)
                {
                    byte[] xds = CarPort.ConvertMotorsport3Texture(wheelSource.Read(entry), texture + ".xds");
                    // R5 (2026-12-15): FM2 wheel textures have no mipmaps, every FM4 native wheel texture has the full chain (survey of
                    // 442 FM4 wheel zips: same size and codec, 256 -> 9 levels, 512 -> 10): made again with the gamma flag the
                    // conversion set (CarPort.WheelTextureMips).
                    int mipLevels;
                    byte[] mipped = CarPort.WheelTextureMips(xds, out mipLevels);
                    if (mipped != null)
                    {
                        xds = mipped;
                        log.Add("wheel: " + texture + ".xds mipmaps made (" + mipLevels + " levels)");
                    }
                    File.WriteAllBytes(Path.Combine(wheelFolder, texture + ".xds"), xds);
                }
            }
            DlcPackage.WriteStoredZip(wheelFolder, wheelFolder + ".zip");
            Directory.Delete(wheelFolder, true);

            // List_Wheels: the id the same wheel already has in the target (a reinstall), else the next free one.
            long id;
            using (SqliteDatabase target = SqliteDatabase.FromBytes(File.ReadAllBytes(Path.Combine(Path.Combine(Path.Combine(fm4Root, "Media"), "db"), "gamedb.slt"))))
            {
                object known = target.Scalar("SELECT ID FROM List_Wheels WHERE MediaName = ? COLLATE NOCASE", stagedMedia);
                id = (known != null) ? Convert.ToInt64(known) : DbIds.Next(target, "List_Wheels", "ID");
            }
            stageDb.Execute("DELETE FROM List_Wheels WHERE MediaName = ? COLLATE NOCASE OR ID = ?", stagedMedia, id);
            stageDb.Execute("INSERT INTO List_Wheels (ID, MediaName, PartManufacturerID, Mass, Price, IsStock, Lip, CenterCap, Logo, RGB, BrakeDrawOffset, IconPath) VALUES (?, ?, 0, ?, 0, 1, 0, 0, 0, 0, 0, ?)", id, stagedMedia, wheel.Rows[0][1] ?? (object) 40.0, stagedMedia);
            stageDb.Execute("UPDATE Data_Car SET StockWheelID = ? WHERE MediaName = ? COLLATE NOCASE", id, car);
            SqliteDatabase.Result offset = fm2Db.Query("SELECT NormOffset FROM WheelNormOffsets WHERE Id = ?", stockWheel);
            if (offset.Rows.Count > 0)
            {
                stageDb.Execute("DELETE FROM WheelNormOffsets WHERE Id = ?", id);
                stageDb.Execute("INSERT INTO WheelNormOffsets (Id, NormOffset) VALUES (?, ?)", id, offset.Rows[0][0]);
            }
            log.Add("wheel: " + stagedMedia + " written directly from the FM2 wheel (no donor wheel), List_Wheels " + id);
        }

        // Another FM2 car uses this wheel with a different declared front tire (rim, width or aspect).
        private static bool SharedWithOtherTire(SqliteDatabase fm2Db, object stockWheel, string car)
        {
            object others = fm2Db.Scalar(
                "SELECT count(*) FROM Data_Car o JOIN Data_Car c ON c.MediaName = ? COLLATE NOCASE " +
                "WHERE o.StockWheelID = ? AND o.MediaName <> c.MediaName AND (o.\"StockTire-FrontWheel-in\" IS NOT c.\"StockTire-FrontWheel-in\" " +
                "OR o.\"StockTire-FrontWidth-mm\" IS NOT c.\"StockTire-FrontWidth-mm\" OR o.\"StockTire-FrontAspect-pct\" IS NOT c.\"StockTire-FrontAspect-pct\")",
                car, stockWheel);
            return others != null && Convert.ToInt64(others) > 0;
        }

        // FM2's thumbnail (Media\UI\Textures.zip, Thumbnails\Thumbnail_<id>.xds) in FM4's format, loose in the stage where
        // the database row points.
        private static void Thumbnail(string overlay, string fm2Root, string media, long fm2Id, List<string> log)
        {
            // An FM2 DLC package has its pictures loose (Media\UI\Textures\Thumbnails\Thumbnail_<id>.xds).
            string loose = (overlay == null) ? null : Path.Combine(Path.Combine(Path.Combine(Path.Combine(Path.Combine(overlay, "Media"), "UI"), "Textures"), "Thumbnails"), "Thumbnail_" + fm2Id.ToString(CultureInfo.InvariantCulture) + ".xds");
            if (loose != null && File.Exists(loose))
            {
                byte[] picture = ThumbnailToMotorsport4(File.ReadAllBytes(loose));
                string target = Path.Combine(Path.Combine(Path.Combine(media, "UI"), "Textures"), "Thumbnails");
                Directory.CreateDirectory(target);
                File.WriteAllBytes(Path.Combine(target, "Thumbnail_" + fm2Id.ToString(CultureInfo.InvariantCulture) + ".xds"), picture);
                log.Add("thumbnail: from the DLC package, " + new XdsTexture(picture));
                return;
            }
            string zipPath = Path.Combine(Path.Combine(Path.Combine(fm2Root, "Media"), "UI"), "Textures.zip");
            if (!File.Exists(zipPath))
            {
                log.Add("thumbnail: " + zipPath + " not found");
                return;
            }
            ForzaZip.Entry entry = new ForzaZip(zipPath).Find("Thumbnails/Thumbnail_" + fm2Id.ToString(CultureInfo.InvariantCulture) + ".xds");
            if (entry == null)
            {
                log.Add("thumbnail: Thumbnail_" + fm2Id + ".xds is not in the FM2 UI textures");
                return;
            }
            byte[] converted = ThumbnailToMotorsport4(new ForzaZip(zipPath).Read(entry));
            string folder = Path.Combine(Path.Combine(Path.Combine(media, "UI"), "Textures"), "Thumbnails");
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, "Thumbnail_" + fm2Id.ToString(CultureInfo.InvariantCulture) + ".xds"), converted);
            log.Add("thumbnail: FM2 " + new XdsTexture(new ForzaZip(zipPath).Read(entry)) + " -> FM4 " + new XdsTexture(converted));
        }

        // The FM2 car's own engine sound for the FM4 stage (fm2sound study, docs/DIRECT_PORTS.md): every stock engine of the car with an
        // FM2 DSPTuning (Data_Engine.MediaName; Fm2CarPowertrain gives the FM4 car that engine name) -> <engine>_ET.xml + role HTs +
        // FSB4 XMA2 banks (FM2's XMA frames, no re-encode) written to bankFolder; the car's ED -> <car>_CMT.xml. Values FM2 has no place
        // for = FM4's median (Fm2SoundToNewer); FM2 has no burbles: the HTs carry FM4's most common Burble block (logged). Returns the
        // entries per zip folder name (CarModelTuning, EngineTuning, HarmonicTuning); empty when FM2 has nothing (CarPort: donor's sound).
        private static Dictionary<string, Dictionary<string, byte[]>> StageSound(string fm2Root, string overlay, string fm4Root, string car, string fm2DbPath, string bankFolder, List<string> log)
        {
            Dictionary<string, Dictionary<string, byte[]>> zips = new Dictionary<string, Dictionary<string, byte[]>>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in new string[] { "CarModelTuning", "EngineTuning", "HarmonicTuning" })
            {
                zips[name] = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            }
            List<string> engines = new List<string>();
            using (SqliteDatabase fm2Db = SqliteDatabase.FromBytes(File.ReadAllBytes(fm2DbPath)))
            {
                foreach (object[] row in fm2Db.Query("SELECT DISTINCT e.MediaName FROM Data_Car c JOIN List_UpgradeEngine u ON u.Ordinal = c.Id JOIN Data_Engine e ON e.EngineID = u.EngineID WHERE c.MediaName = ? COLLATE NOCASE AND u.IsStock = 1", car).Rows)
                {
                    if (row[0] is string)
                    {
                        engines.Add((string) row[0]);
                    }
                }
            }
            Fm2SoundToNewer converter = new Fm2SoundToNewer();
            converter.Fm2Root = fm2Root;
            converter.Fm2PackRoot = overlay;
            converter.TargetRoot = fm4Root;
            converter.Target = ForzaGame.Motorsport4;
            converter.Banks = Fm2SoundToNewer.BankFormat.Auto;   // FM4: FSB4 XMA2
            converter.Log = delegate(string line) { log.Add(line); };
            // FM4's own tuning of an engine name is kept (an FM4 car of that name uses it): nothing staged for it, the port does as before.
            HashSet<string> fm4Own = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string fm4Engines = Path.Combine(Path.Combine(Path.Combine(Path.Combine(fm4Root, "Media"), "audio"), "cars"), "Engines");
            string fm4Et = Directory.Exists(fm4Engines) ? Directory.GetFiles(fm4Engines).FirstOrDefault(delegate(string f) { return string.Equals(Path.GetFileName(f), "EngineTuning.zip", StringComparison.OrdinalIgnoreCase); }) : null;
            if (fm4Et != null)
            {
                foreach (ForzaZip.Entry entry in new ForzaZip(fm4Et).Entries)
                {
                    fm4Own.Add(Path.GetFileName(entry.Name.Replace('/', '\\')));
                }
            }
            bool cmt = false;
            foreach (string engine in engines)
            {
                if (fm4Own.Contains(engine + "_ET.xml"))
                {
                    log.Add("sound: FM4 has its own " + engine + "_ET.xml (an FM4 car of that name): FM2's not staged for that engine");
                    continue;
                }
                Fm2SoundToNewer.Result result;
                try
                {
                    result = converter.Convert(engine, cmt ? null : car, engine, car);
                }
                catch (Exception e)   // no DSPTuning / HT / bank for this engine, or a file that does not parse: never stops the port
                {
                    log.Add("sound: " + e.Message + ": the port takes the donor's sound for engine " + engine);
                    continue;
                }
                cmt = cmt || result.CarModelTunings.Count > 0;
                foreach (KeyValuePair<string, byte[]> kv in result.EngineTunings) zips["EngineTuning"][kv.Key] = kv.Value;
                foreach (KeyValuePair<string, byte[]> kv in result.HarmonicTunings) zips["HarmonicTuning"][kv.Key] = kv.Value;
                foreach (KeyValuePair<string, byte[]> kv in result.CarModelTunings) zips["CarModelTuning"][kv.Key] = kv.Value;
                Directory.CreateDirectory(bankFolder);
                foreach (KeyValuePair<string, byte[]> kv in result.SoundBanks)
                {
                    File.WriteAllBytes(Path.Combine(bankFolder, kv.Key), kv.Value);
                }
                log.Add(string.Format("sound: FM2 engine {0}: {1} HTs, {2} banks ({3:0.0} MB) staged; burbles: FM2 has none, the HTs carry FM4's most common Burble block",
                    engine, result.HarmonicTunings.Count, result.SoundBanks.Count, result.SoundBanks.Values.Sum(delegate(byte[] b) { return (long) b.Length; }) / 1048576.0));
            }
            if (engines.Count == 0)
            {
                log.Add("sound: the FM2 car has no stock engine row: the port takes the donor's sound");
            }
            return zips;
        }

        // The FM4 list thumbnail is 768x288 A8R8G8B8 (the FM2 one 256x128 DXT5): the picture scaled to the height,
        // centred on a transparent canvas.
        public static byte[] ThumbnailToMotorsport4(byte[] fm2Xds)
        {
            XdsTexture source = new XdsTexture(fm2Xds);
            using (Bitmap picture = source.GetLevelBitmap(0))
            using (Bitmap canvas = new Bitmap(ThumbnailWidth, ThumbnailHeight, PixelFormat.Format32bppArgb))
            {
                using (Graphics graphics = Graphics.FromImage(canvas))
                {
                    graphics.Clear(Color.Transparent);
                    graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    graphics.CompositingMode = CompositingMode.SourceCopy;
                    int width = Math.Min(ThumbnailWidth, picture.Width * ThumbnailHeight / picture.Height);
                    graphics.DrawImage(picture, new Rectangle((ThumbnailWidth - width) / 2, 0, width, ThumbnailHeight));
                }
                return CanvasToXds(canvas);
            }
        }

        // The list picture of a car without one: a dark plate with the word, same 768x288 A8R8G8B8 as the others.
        public static byte[] GenericThumbnail()
        {
            using (Bitmap canvas = new Bitmap(ThumbnailWidth, ThumbnailHeight, PixelFormat.Format32bppArgb))
            {
                using (Graphics graphics = Graphics.FromImage(canvas))
                using (Font font = new Font("Segoe UI", 40f, FontStyle.Bold, GraphicsUnit.Pixel))
                using (Brush text = new SolidBrush(Color.FromArgb(200, 200, 200, 200)))
                using (StringFormat centre = new StringFormat())
                {
                    graphics.Clear(Color.FromArgb(160, 24, 24, 28));
                    graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    centre.Alignment = StringAlignment.Center;
                    centre.LineAlignment = StringAlignment.Center;
                    graphics.DrawString("NO PICTURE", font, text, new RectangleF(0, 0, ThumbnailWidth, ThumbnailHeight), centre);
                }
                return CanvasToXds(canvas);
            }
        }

        private static byte[] CanvasToXds(Bitmap canvas)
        {
            byte[] bgra = new byte[ThumbnailWidth * ThumbnailHeight * 4];
            BitmapData data = canvas.LockBits(new Rectangle(0, 0, ThumbnailWidth, ThumbnailHeight), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            for (int y = 0; y < ThumbnailHeight; y++)
            {
                System.Runtime.InteropServices.Marshal.Copy(new IntPtr(data.Scan0.ToInt64() + ((long) y * data.Stride)), bgra, y * ThumbnailWidth * 4, ThumbnailWidth * 4);
            }
            canvas.UnlockBits(data);
            XdsTexture result = XdsTexture.Create(ThumbnailWidth, ThumbnailHeight, DxtFormat.A8R8G8B8, false, 1);
            result.WriteLevelBlocks(0, bgra);
            return result.ToBytes();
        }

        // The model's rear end: the largest z of its parts' boxes (Section.Bounds = centre x y z, half extents x y z; z
        // points to the rear), wheels and brakes left out.
        private static float RearEnd(CarbinModel model)
        {
            float rear = float.MinValue;
            foreach (CarbinModel.Section section in model.Sections)
            {
                string name = section.Name.ToLowerInvariant();
                if (name.StartsWith("wheel") || name.StartsWith("undercarriage") || name.StartsWith("caliper") || name.StartsWith("rotor"))
                {
                    continue;
                }
                rear = Math.Max(rear, section.Bounds[2] + section.Bounds[5]);
            }
            return rear;
        }

        private static double ToDouble(object value)
        {
            return (value == null) ? 0 : Convert.ToDouble(value, CultureInfo.InvariantCulture);
        }
    }
}
