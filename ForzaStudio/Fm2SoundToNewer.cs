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

    // FM2 engine sound -> FM3 / FM4 / FH1 / FH2 (fm2sound study 2026-12-12, E:\DEV\fm4dev\DirectPorts\fm2sound\README.md): the FM2 car
    // keeps ITS OWN recordings and tuning instead of the target donor's. The reverse of Fm2SoundPort.
    //
    // FM2 (per car, keyed by Data_Engine.MediaName):
    //   Engines\DSPTuning.zip <engine>_DSPTuning.xml: <Car audio_rpm_min/max (or _idle/_redline) drivetrain_*> GlobalCarVolume,
    //     Exhaust/Upgrade level 0-3 (Tuning = HT, VolumeAdjustment + Transmission/Turbo/SuperCharger/Suspension volumes,
    //     Volume/PEQ/Lowpass = exhaust DSP, Engine/Upgrade level 0-3/EngineA|EngineB Volume/PEQ/Lowpass = engine DSP)
    //   Engines\HarmonicTuning.zip <bank>_HT.xml: ONE bank per exhaust level with EngineA, EngineB, ExhaustL (+ ExhaustR) loops
    //   Engines\Soundbanks\LOD1\<bank>.fsb: FSB3 XMA1 mono (Fm2SoundBanks); LOD2 = half rate, no newer game has it
    //   EmitterData.zip <car>_ED.xml: emitters EngineA/EngineB/ExhaustL/ExhaustR/Transmission + 4 CarListener
    // Newer games:
    //   Engines\EngineTuning.zip <engine>_ET.xml: EngineSettings, VolumeAdjustments, GlobalCarVolume, IntakeChuffVolume,
    //     EngineAmbient L0 / EngineIntake L0-L3 / Exhaust L0-L3 = HT names; FM4 / FH also HarmonicTunings EmissionGroup0/1/2
    //     (= intake / ambient / exhaust DSP, equal to the HTs' DSP) and the effect blocks FM2 has no place for
    //   Engines\HarmonicTuning.zip: one HT per bank and role (_Exh = ExhaustL/R, _Int = EngineIntake, _EngAmb = EngineAmbient)
    //     with the loops and a <DSP>
    //   CarModelTuning.zip <car>_CMT.xml: Chassis emitters + Listener Basic/Advanced Front/Follow/Cockpit/Default
    // Mapping (the reverse of Fm2SoundPort, checked on the cars FM2 shares with each game: README "fit"):
    //   EngineA -> EngineIntake, EngineB -> EngineAmbient, ExhaustL/R -> ExhaustL/R; ET Exhaust Lk = the exhaust HT of FM2's
    //   level-k bank, EngineIntake Lk = the intake HT of the same bank, EngineAmbient L0 = the ambient HT of the stock bank;
    //   a level FM2 lacks takes the nearest level (lower first, as Fm2SoundPort.UpgradeHt). Each FM2 bank is split into the
    //   three role banks <bank>_Exh.fsb / _Int.fsb / _EngAmb.fsb (FM3's own layout), loops re-indexed, audio untouched.
    //   Values FM2 has no place for: the TARGET game's median over its own files (the Fm2SoundPort rule), never a donor's.
    public sealed class Fm2SoundToNewer
    {
        public enum BankFormat
        {
            Auto,       // FM3: FSB3 (FM3 ships 160 such banks); FM4 / FH1 / FH2: FSB4 XMA2 (all they ship)
            Fsb3,       // FM2's XMA1 streams byte for byte (the FMOD of FM4 / FH1 still knows FSB3: in-game test)
            Fsb4Xma2    // same frames, XMA2 packet headers + FSB4 records (vgmstream decodes it equal to the FSB3)
        }

        public string Fm2Root;          // FM2 game folder (Media\Audio\Cars below)
        public string Fm2PackRoot;      // optional FM2 DLC folder, searched first (its .fsb are loose)
        public string TargetRoot;       // target game folder (read only: shapes and medians)
        public ForzaGame Target;
        public BankFormat Banks = BankFormat.Auto;
        public int Cylinders;           // EngineSettings num_cylinders when > 0 (FM4 / FH); 0 = the target's median
        public bool StockBankOnly;      // every ET level on FM2's stock bank (FM2 has one bank PER exhaust level: median 3.7 MB per engine for all four)
        public Action<string> Log = delegate(string s) { };

        public sealed class Result
        {
            public Dictionary<string, byte[]> EngineTunings = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, byte[]> HarmonicTunings = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, byte[]> SoundBanks = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, byte[]> CarModelTunings = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            public string BankFolder;   // relative to the target root, the target's own casing (Media\Audio\Cars\Engines\Soundbanks\LOD1)

            // Dry-run layout: zip name\entry for the tunings, the bank folder for the banks.
            public Dictionary<string, byte[]> Files
            {
                get
                {
                    Dictionary<string, byte[]> f = new Dictionary<string, byte[]>();
                    foreach (KeyValuePair<string, byte[]> kv in this.EngineTunings) f[Path.Combine("EngineTuning.zip", kv.Key)] = kv.Value;
                    foreach (KeyValuePair<string, byte[]> kv in this.HarmonicTunings) f[Path.Combine("HarmonicTuning.zip", kv.Key)] = kv.Value;
                    foreach (KeyValuePair<string, byte[]> kv in this.CarModelTunings) f[Path.Combine("CarModelTuning.zip", kv.Key)] = kv.Value;
                    foreach (KeyValuePair<string, byte[]> kv in this.SoundBanks) f[Path.Combine(this.BankFolder, kv.Key)] = kv.Value;
                    return f;
                }
            }
        }

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private static readonly string[] Roles = { "Exh", "Int", "EngAmb" };

        private sealed class Level
        {
            public int Index;           // FM2 exhaust level
            public string Ht;           // FM2 HT name
            public string Bank;         // FM2 bank (HT Soundbank@name)
            public string[] HtNames = new string[3];   // new HT per role
        }

        // engineMedia: FM2 Data_Engine.MediaName (the DSPTuning name); carMedia: FM2 car MediaName (the ED name);
        // engineName / carName: the names the target looks up (<engineName>_ET.xml, <carName>_CMT.xml).
        public Result Convert(string engineMedia, string carMedia, string engineName, string carName)
        {
            Result result = new Result();
            XmlDocument dsp = this.Fm2Xml(@"Engines\DSPTuning.zip", engineMedia + "_DSPTuning.xml");
            if (dsp == null)
            {
                throw new FileNotFoundException("FM2 has no " + engineMedia + "_DSPTuning.xml");
            }
            Dictionary<string, string> fm2 = Leaves(dsp);
            // exhaust levels present -> HT; missing levels take the nearest (lower first on a tie)
            Dictionary<int, string> tuning = new Dictionary<int, string>();
            foreach (XmlElement up in dsp.SelectNodes("/Car/Exhaust/Upgrade"))
            {
                int level;
                if (int.TryParse(up.GetAttribute("level"), out level) && up.GetAttribute("Tuning").Length > 0)
                {
                    tuning[level] = up.GetAttribute("Tuning");
                }
            }
            if (tuning.Count == 0)
            {
                throw new InvalidDataException(engineMedia + "_DSPTuning.xml has no exhaust level with a Tuning");
            }
            int[] levelOf = new int[4];
            for (int k = 0; k < 4; k++)
            {
                levelOf[k] = Nearest(tuning.Keys, k);
            }
            int stock = levelOf[0];
            if (this.StockBankOnly)
            {
                levelOf = new int[] { stock, stock, stock, stock };   // one bank set: about a quarter of the bank bytes
            }
            this.Log(string.Format("sound: FM2 {0}_DSPTuning.xml: exhaust levels {1}; ET L0-L3 = FM2 levels {2}", engineMedia,
                string.Join(",", tuning.Keys.OrderBy(x => x).Select(x => x.ToString(Inv)).ToArray()), string.Join("/", levelOf.Select(x => x.ToString(Inv)).ToArray())));

            // ---- harmonic tunings and banks, per FM2 level used ----
            ZipSet targetHt = this.TargetZip(@"Engines\HarmonicTuning.zip");
            Dictionary<string, XmlDocument> htSkeleton = new Dictionary<string, XmlDocument>();
            Dictionary<string, List<Fm2SoundBanks.Sample>> bankSamples = new Dictionary<string, List<Fm2SoundBanks.Sample>>(StringComparer.OrdinalIgnoreCase);
            Dictionary<int, Level> levels = new Dictionary<int, Level>();
            Dictionary<string, string> htByContent = new Dictionary<string, string>();
            result.BankFolder = this.TargetBankFolder();
            string[][] roleSources = { new[] { "ExhaustL", "ExhaustR" }, new[] { "EngineA" }, new[] { "EngineB" } };
            string[][] roleTargets = { new[] { "ExhaustL", "ExhaustR" }, new[] { "EngineIntake" }, new[] { "EngineAmbient" } };
            foreach (int k in levelOf.Distinct())
            {
                Level lv = new Level();
                lv.Index = k;
                lv.Ht = tuning[k];
                XmlDocument ht = this.Fm2Xml(@"Engines\HarmonicTuning.zip", lv.Ht);
                if (ht == null)
                {
                    throw new FileNotFoundException("FM2 has no " + lv.Ht);
                }
                lv.Bank = ht.DocumentElement.GetAttribute("name");
                if (!bankSamples.ContainsKey(lv.Bank))
                {
                    string file = this.Fm2Bank(lv.Bank);
                    if (file == null)
                    {
                        throw new FileNotFoundException("FM2 bank " + lv.Bank + ".fsb is missing (Soundbanks\\LOD1)");
                    }
                    bankSamples[lv.Bank] = Fm2SoundBanks.ReadFsb3(File.ReadAllBytes(file));
                }
                List<Fm2SoundBanks.Sample> samples = bankSamples[lv.Bank];
                // 34 of FM2's 235 HTs have an ExhaustR whose waves are past the end of a bank with ONE exhaust set ("Exh0_" waves,
                // ExhaustR = ExhaustL index + its count, same rpm points): no recording behind it. Left out, as the 77 of FM4's 279
                // exhaust HTs without ExhaustR (the exhaust then plays from ExhaustL only).
                XmlElement right = ht.DocumentElement["ExhaustR"];
                if (right != null && right.SelectNodes("Loop").Cast<XmlElement>().Any(l => WaveIndex(l) >= samples.Count))
                {
                    ht.DocumentElement.RemoveChild(right);
                    this.Log(string.Format("sound: {0}: ExhaustR points past the {1} waves of {2} (one exhaust recorded): left out", lv.Ht, samples.Count, lv.Bank));
                }
                for (int r = 0; r < 3; r++)
                {
                    if (r == 2 && k != stock)
                    {
                        continue;   // the ET names an ambient HT for L0 only: no unused HT / bank for the other levels
                    }
                    string bankName = lv.Bank + "_" + Roles[r] + ".fsb";
                    List<int> used = new List<int>();
                    foreach (string source in roleSources[r])
                    {
                        XmlElement src = ht.DocumentElement[source];
                        if (src == null)
                        {
                            continue;
                        }
                        foreach (XmlElement loop in src.SelectNodes("Loop"))
                        {
                            int index = WaveIndex(loop);
                            if (index < 0 || index >= samples.Count)
                            {
                                throw new InvalidDataException(string.Format("{0}: wave {1} is not in bank {2} ({3} samples)", lv.Ht, index, lv.Bank, samples.Count));
                            }
                            if (!used.Contains(index))
                            {
                                used.Add(index);
                            }
                        }
                    }
                    if (used.Count == 0)
                    {
                        this.Log(string.Format("sound: WARNING {0} has no {1} loops", lv.Ht, string.Join("/", roleSources[r])));
                        continue;
                    }
                    // the role HT: the target's skeleton of that role (median values), FM2's loops, FM2's DSP of this level
                    XmlDocument skeleton;
                    string role = roleTargets[r][0];
                    if (!htSkeleton.TryGetValue(role, out skeleton))
                    {
                        skeleton = Skeleton(targetHt, "_HT.xml", role, d => d.DocumentElement[role] != null);
                        htSkeleton[role] = skeleton;
                    }
                    XmlDocument doc = (XmlDocument) skeleton.CloneNode(true);
                    doc.DocumentElement.SetAttribute("name", bankName);
                    foreach (string t in new[] { "ExhaustL", "ExhaustR", "EngineIntake", "EngineAmbient", "EngineA", "EngineB" })
                    {
                        XmlElement old = doc.DocumentElement[t];
                        if (old != null && Array.IndexOf(roleTargets[r], t) < 0)
                        {
                            doc.DocumentElement.RemoveChild(old);
                        }
                    }
                    for (int s = 0; s < roleSources[r].Length; s++)
                    {
                        XmlElement src = ht.DocumentElement[roleSources[r][s]];
                        XmlElement dst = doc.DocumentElement[roleTargets[r][s]];
                        if (src == null)
                        {
                            if (dst != null)
                            {
                                doc.DocumentElement.RemoveChild(dst);   // FM2 car without a right exhaust
                            }
                            continue;
                        }
                        if (dst == null)
                        {
                            dst = doc.CreateElement(roleTargets[r][s]);
                            XmlElement after = s == 0 ? null : doc.DocumentElement[roleTargets[r][0]];
                            if (after == null) doc.DocumentElement.PrependChild(dst); else doc.DocumentElement.InsertAfter(dst, after);
                        }
                        dst.RemoveAll();
                        foreach (XmlElement loop in src.SelectNodes("Loop"))
                        {
                            XmlElement n = doc.CreateElement("Loop");
                            n.SetAttribute("wavebankindex", used.IndexOf(WaveIndex(loop)).ToString(Inv));
                            foreach (string a in new[] { "rpm_min", "rpm_sample", "rpm_max", "volume", "pitch", "pitchMin", "pitchMax" })
                            {
                                if (loop.HasAttribute(a))
                                {
                                    n.SetAttribute(a, loop.GetAttribute(a));
                                }
                            }
                            dst.AppendChild(n);
                        }
                    }
                    int engineLevel = Nearest(EngineLevels(dsp, k), k);
                    int set = 0;
                    foreach (string[] m in HtDspMap(fm2.Keys, r, k, engineLevel))
                    {
                        set += this.Put(doc, "HT" + r.ToString(Inv), m[1], fm2[m[0]]) ? 1 : 0;
                    }
                    XmlElement gain = doc.DocumentElement["EngineSettings"];
                    if (gain != null && gain.HasAttribute("audio_rpm_idle_gain_reset"))
                    {
                        gain.SetAttribute("audio_rpm_idle_gain_reset", RpmIdle(dsp));
                    }
                    // one HT per distinct content: levels sharing a bank and DSP share the file
                    string text = Encoding.UTF8.GetString(XmlBytes(doc));
                    string name;
                    if (!htByContent.TryGetValue(text, out name))
                    {
                        name = engineName + "_" + Roles[r] + "_HT.xml";   // per engine: FM2 cars share banks but not DSP
                        if (result.HarmonicTunings.ContainsKey(name))
                        {
                            name = engineName + "_L" + k.ToString(Inv) + "_" + Roles[r] + "_HT.xml";   // another level with other loops or DSP
                        }
                        htByContent[text] = name;
                        result.HarmonicTunings[name] = XmlBytes(doc);
                        if (targetHt.Find(name) != null)
                        {
                            this.Log("sound: WARNING the target already has " + name + " (replaced by the FM2 one)");
                        }
                        this.Log(string.Format("sound: {0} from FM2 {1} level {2} ({3} loops, {4} DSP values from FM2, the rest the target's median)",
                            name, lv.Ht, k, doc.SelectNodes("//Loop").Count, set));
                    }
                    lv.HtNames[r] = name;
                    if (!result.SoundBanks.ContainsKey(bankName))
                    {
                        List<Fm2SoundBanks.Sample> part = used.Select(i => samples[i]).ToList();
                        result.SoundBanks[bankName] = this.WriteBank(part, bankName);
                        this.Log(string.Format("sound: bank {0}: {1} of {2}'s {3} samples, {4} bytes ({5})", bankName, part.Count, lv.Bank, samples.Count,
                            result.SoundBanks[bankName].Length, this.Format()));
                    }
                }
                levels[k] = lv;
            }

            // ---- engine tuning ----
            ZipSet targetEt = this.TargetZip(@"Engines\EngineTuning.zip");
            XmlDocument et = (XmlDocument) Skeleton(targetEt, "_ET.xml", null, null).CloneNode(true);
            int etSet = 0;
            int stockEngine = Nearest(EngineLevels(dsp, stock), stock);
            foreach (string[] m in EtMap(fm2.Keys, stock, stockEngine))
            {
                string v = fm2[m[0]];
                if (m[1].EndsWith("@drivetrain_spring_enabled"))
                {
                    v = (v == "true" || v == "1") ? "1" : "0";
                }
                etSet += this.Put(et, "ET", m[1], v) ? 1 : 0;
            }
            XmlElement settings = (XmlElement) et.SelectSingleNode("/Engine/EngineSettings");
            if (settings != null && this.Cylinders > 0 && settings.HasAttribute("num_cylinders"))
            {
                settings.SetAttribute("num_cylinders", this.Cylinders.ToString(Inv));
            }
            string[] roleElement = { "Exhaust", "EngineIntake", "EngineAmbient" };
            for (int r = 0; r < 3; r++)
            {
                XmlElement up = (XmlElement) et.SelectSingleNode("/Engine/" + roleElement[r] + "/Upgrade");
                if (up == null)
                {
                    continue;
                }
                for (int k = 0; k < (r == 2 ? 1 : 4); k++)
                {
                    string ht = levels[levelOf[k]].HtNames[r];
                    if (ht != null)
                    {
                        up.SetAttribute("L" + k.ToString(Inv), ht);
                    }
                }
            }
            result.EngineTunings[engineName + "_ET.xml"] = XmlBytes(et);
            this.Log(string.Format("sound: {0}_ET.xml from FM2 {1}_DSPTuning.xml ({2} values from FM2 at level {3}, the rest the {4} median of {5} files)",
                engineName, engineMedia, etSet, stock, this.Target, targetEt.Count("_ET.xml")));

            // ---- car model tuning ----
            if (carMedia != null)
            {
                byte[] cmt = this.CarModelTuning(carMedia, carName);
                if (cmt != null)
                {
                    result.CarModelTunings[carName + "_CMT.xml"] = cmt;
                }
            }
            return result;
        }

        // <carName>_CMT.xml from FM2's <carMedia>_ED.xml (emitters, listener volumes and pans; the rest the target's median), or null
        // when FM2 has no ED for the car. Also on its own: a port whose engine sound is the target's own still wants the car's CMT.
        public byte[] CarModelTuning(string carMedia, string carName)
        {
            XmlDocument ed = this.Fm2Xml("EmitterData.zip", carMedia + "_ED.xml");
            if (ed == null)
            {
                this.Log("sound: FM2 has no " + carMedia + "_ED.xml: the CMT is not converted (the port keeps its own rule)");
                return null;
            }
            ZipSet targetCmt = this.TargetZip("CarModelTuning.zip");
            XmlDocument cmt = (XmlDocument) Skeleton(targetCmt, "_CMT.xml", null, null).CloneNode(true);
            Dictionary<string, string> edLeaves = Leaves(ed);
            int cmtSet = 0;
            foreach (string[] m in CmtMap(edLeaves.Keys))
            {
                cmtSet += this.Put(cmt, "CMT", m[1], edLeaves[m[0]]) ? 1 : 0;
            }
            this.Log(string.Format("sound: {0}_CMT.xml from FM2 {1}_ED.xml ({2} values from FM2, the rest the {3} median of {4} files)",
                carName, carMedia, cmtSet, this.Target, targetCmt.Count("_CMT.xml")));
            return XmlBytes(cmt);
        }

        private string Format()
        {
            return this.EffectiveFormat() == BankFormat.Fsb3 ? "FSB3 XMA1, FM2's streams byte for byte" : "FSB4 XMA2, FM2's frames";
        }

        private BankFormat EffectiveFormat()
        {
            if (this.Banks != BankFormat.Auto)
            {
                return this.Banks;
            }
            return this.Target == ForzaGame.Motorsport3 ? BankFormat.Fsb3 : BankFormat.Fsb4Xma2;
        }

        private byte[] WriteBank(List<Fm2SoundBanks.Sample> samples, string name)
        {
            if (this.EffectiveFormat() == BankFormat.Fsb3)
            {
                return Fm2SoundBanks.WriteFsb3(samples);
            }
            bool fm3 = this.Target == ForzaGame.Motorsport3;
            return Fm2SoundBanks.WriteFsb4Xma2(samples, !fm3, fm3 ? 0x20u : 0x40u, name);
        }

        // ---- mapping (FM2 leaf path -> target leaf path); paths as Leaves writes them ----

        // ET: settings, volumes and (FM4 / FH) the emission group DSP of exhaust level k / engine level e.
        public static IEnumerable<string[]> EtMap(IEnumerable<string> fm2, int k, int e)
        {
            string up = "/Car/Exhaust/Upgrade[" + k.ToString(Inv) + "]";
            string eng = up + "/Engine/Upgrade[" + e.ToString(Inv) + "]/";
            foreach (string p in fm2)
            {
                string t = null;
                Match m;
                if (p == "/Car@audio_rpm_min" || p == "/Car@audio_rpm_idle") t = "/Engine/EngineSettings@audio_rpm_idle";
                else if (p == "/Car@audio_rpm_max" || p == "/Car@audio_rpm_redline") t = "/Engine/EngineSettings@audio_rpm_redline";
                else if (p == "/Car@drivetrain_spring_enable") t = "/Engine/EngineSettings@drivetrain_spring_enabled";
                else if ((m = Regex.Match(p, @"^/Car@((drivetrain_\w+)|clutch_engage_point)$")).Success) t = "/Engine/EngineSettings@" + m.Groups[1].Value;
                else if (p.StartsWith("/Car/GlobalCarVolume/")) t = "/Engine" + p.Substring(4);
                else if (p == up + "@VolumeAdjustment") t = "/Engine/VolumeAdjustments@EngineVolume";
                else if ((m = Regex.Match(p, "^" + Regex.Escape(up) + "@(TransmissionVolume|TurboVolume|SuperChargerVolume|SuspensionVolume)$")).Success) t = "/Engine/VolumeAdjustments@" + m.Groups[1].Value;
                else if ((m = Regex.Match(p, "^" + Regex.Escape(up) + "/((Volume|PEQ|Lowpass).*)$")).Success) t = "/Engine/HarmonicTunings/EmissionGroup2/" + m.Groups[1].Value;
                else if (p.StartsWith(eng + "EngineA/")) t = "/Engine/HarmonicTunings/EmissionGroup0/" + p.Substring(eng.Length + 8);
                else if (p.StartsWith(eng + "EngineB/")) t = "/Engine/HarmonicTunings/EmissionGroup1/" + p.Substring(eng.Length + 8);
                if (t != null)
                {
                    yield return new[] { p, t };
                }
            }
        }

        // HT <DSP> of role r (0 exhaust, 1 intake = EngineA, 2 ambient = EngineB) at exhaust level k / engine level e.
        public static IEnumerable<string[]> HtDspMap(IEnumerable<string> fm2, int r, int k, int e)
        {
            string up = "/Car/Exhaust/Upgrade[" + k.ToString(Inv) + "]/";
            string from = r == 0 ? up : up + "Engine/Upgrade[" + e.ToString(Inv) + "]/" + (r == 1 ? "EngineA/" : "EngineB/");
            foreach (string p in fm2)
            {
                if (p.StartsWith(from) && Regex.IsMatch(p.Substring(from.Length), "^(Volume|PEQ|Lowpass)"))
                {
                    yield return new[] { p, "/Soundbank/DSP/" + p.Substring(from.Length) };
                }
            }
        }

        // CMT from the ED: emitters (positions, orientations, cones, distances) and the 4 listeners into Basic AND Advanced.
        public static IEnumerable<string[]> CmtMap(IEnumerable<string> fm2)
        {
            string[] listeners = { "Front", "Follow", "Cockpit", "Default" };
            foreach (string p in fm2)
            {
                Match m = Regex.Match(p, @"^/Car/(EngineA|EngineB|ExhaustL|ExhaustR|Transmission)/(OriginPosition|OriginOrientation|Cone)@(\w+)$");
                if (m.Success)
                {
                    yield return new[] { p, "/Car/Chassis/" + Emitter(m.Groups[1].Value) + "/" + m.Groups[2].Value + "@" + m.Groups[3].Value };
                    continue;
                }
                m = Regex.Match(p, @"^/Car/(EngineA|EngineB|ExhaustL|ExhaustR)/[Dd]istance@(minDist|maxDist)$");
                if (m.Success)
                {
                    yield return new[] { p, "/Car/Chassis/" + Emitter(m.Groups[1].Value) + "/Distance/Gameplay@" + m.Groups[2].Value };
                    continue;
                }
                m = Regex.Match(p, @"^/Car/CarListener#(\d)/(\w+)@(\w+)$");
                if (!m.Success || int.Parse(m.Groups[1].Value) >= listeners.Length)
                {
                    continue;
                }
                string el = m.Groups[2].Value, at = m.Groups[3].Value, tel = null, tat = at;
                if (el == "OriginPosition") { tel = el; tat = at == "x" ? "i" : at == "y" ? "j" : at == "z" ? "k" : null; }
                else if (el == "OriginForward") { tel = "OriginOrientation"; tat = at == "i" ? "x" : at == "j" ? "y" : at == "k" ? "z" : null; }
                else if (el == "EmissionGroupVolumes") { tel = el; tat = Emitter(at); }
                else if (el == "OtherVolumes") tel = el;
                else if (el.StartsWith("SurroundPan")) tel = "SurroundPan" + Emitter(el.Substring(11));
                if (tel == null || tat == null)
                {
                    continue;
                }
                foreach (string level in new[] { "Basic", "Advanced" })
                {
                    yield return new[] { p, "/Car/Listener/" + level + "/" + listeners[int.Parse(m.Groups[1].Value)] + "/" + tel + "@" + tat };
                }
            }
        }

        private static string Emitter(string fm2)
        {
            return fm2 == "EngineA" ? "EngineIntake" : fm2 == "EngineB" ? "EngineAmbient" : fm2;
        }

        // ---- xml helpers ----

        // Leaf attributes by path: elements with a level attribute as Name[level], repeated siblings as Name#i (CarListener#2).
        public static Dictionary<string, string> Leaves(XmlDocument d)
        {
            Dictionary<string, string> r = new Dictionary<string, string>(StringComparer.Ordinal);
            Walk(d.DocumentElement, string.Empty, delegate(string p, string v) { if (v != null) r[p] = v; });
            return r;
        }

        public static void Walk(XmlElement el, string parent, Action<string, string> visit)
        {
            string name = el.Name;
            if (el.HasAttribute("level"))
            {
                name += "[" + el.GetAttribute("level") + "]";
            }
            else if (el.Name != "Loop" && el.ParentNode is XmlElement && el.ParentNode.SelectNodes(el.Name).Count > 1)
            {
                int i = 0;
                for (XmlNode s = el.PreviousSibling; s != null; s = s.PreviousSibling)
                {
                    if (s.Name == el.Name) i++;
                }
                name += "#" + i.ToString(Inv);
            }
            string p = parent + "/" + name;
            visit(p, null);
            foreach (XmlAttribute at in el.Attributes)
            {
                if (at.Name != "level")
                {
                    visit(p + "@" + at.Name, at.Value);
                }
            }
            foreach (XmlNode c in el.ChildNodes)
            {
                if (c is XmlElement)
                {
                    Walk((XmlElement) c, p, visit);
                }
            }
        }

        // FM2's value through the fit (Fm2SoundFit): 1 = as it is, 0 = left at the target's median, else scaled to the target's level.
        public bool UseFit = true;

        private bool Put(XmlDocument d, string kind, string path, string value)
        {
            double f = this.UseFit ? Fm2SoundFit.Factor(this.Target, kind + ":" + path) : 1.0;
            if (f == 0)
            {
                return false;
            }
            double x;
            if (f != 1.0 && double.TryParse(value, NumberStyles.Float, Inv, out x))
            {
                value = (x * f).ToString("0.000000", Inv);
            }
            return SetPath(d, path, value);
        }

        // Sets an existing attribute (the target's shape decides what exists); false when the element or attribute is absent.
        private static bool SetPath(XmlDocument d, string path, string value)
        {
            int at = path.LastIndexOf('@');
            string[] parts = path.Substring(1, at - 1).Split('/');
            XmlElement el = d.DocumentElement;
            if (el == null || el.Name != parts[0])
            {
                return false;
            }
            for (int i = 1; i < parts.Length && el != null; i++)
            {
                el = el[parts[i]];
            }
            string attr = path.Substring(at + 1);
            if (el == null || !el.HasAttribute(attr))
            {
                return false;
            }
            el.SetAttribute(attr, value);
            return true;
        }

        // The target's typical file: the one closest to the paths most files have, every numeric attribute set to the median over
        // all files (keeping the text of the median value), paths fewer than half the files have removed.
        private static readonly Dictionary<string, XmlDocument> SkeletonCache = new Dictionary<string, XmlDocument>(StringComparer.OrdinalIgnoreCase);

        private static XmlDocument Skeleton(ZipSet zips, string suffix, string role, Func<XmlDocument, bool> filter)
        {
            string key = string.Join("|", zips.Paths.ToArray()) + "|" + suffix + "|" + role;
            XmlDocument cached;
            if (!SkeletonCache.TryGetValue(key, out cached))
            {
                cached = BuildSkeleton(zips, suffix, filter);
                SkeletonCache[key] = cached;
            }
            return cached;
        }

        private static XmlDocument BuildSkeleton(ZipSet zips, string suffix, Func<XmlDocument, bool> filter)
        {
            List<XmlDocument> docs = new List<XmlDocument>();
            foreach (XmlDocument d in zips.Documents(suffix))
            {
                if (filter == null || filter(d))
                {
                    docs.Add(d);
                }
            }
            if (docs.Count == 0)
            {
                throw new FileNotFoundException("the target game has no " + suffix + " files to learn the shape from");
            }
            Dictionary<string, int> freq = new Dictionary<string, int>(StringComparer.Ordinal);
            Dictionary<string, List<KeyValuePair<double, string>>> values = new Dictionary<string, List<KeyValuePair<double, string>>>(StringComparer.Ordinal);
            List<HashSet<string>> shapes = new List<HashSet<string>>();
            foreach (XmlDocument d in docs)
            {
                HashSet<string> one = new HashSet<string>(StringComparer.Ordinal);
                Walk(d.DocumentElement, string.Empty, delegate(string p, string v)
                {
                    string key = Regex.Replace(p, "#[0-9]+", string.Empty);
                    one.Add(key);
                    double x;
                    if (v != null)
                    {
                        List<KeyValuePair<double, string>> l;
                        if (!values.TryGetValue(key, out l)) values[key] = l = new List<KeyValuePair<double, string>>();
                        l.Add(new KeyValuePair<double, string>(double.TryParse(v, NumberStyles.Float, Inv, out x) ? x : double.NaN, v));   // text: NaN
                    }
                });
                shapes.Add(one);
                foreach (string p in one)
                {
                    int c;
                    freq.TryGetValue(p, out c);
                    freq[p] = c + 1;
                }
            }
            int half = (docs.Count + 1) / 2;
            int best = 0, bestScore = int.MinValue;
            for (int i = 0; i < docs.Count; i++)
            {
                int score = 0;
                foreach (string p in shapes[i])
                {
                    score += freq[p] >= half ? 1 : -2;
                }
                foreach (KeyValuePair<string, int> kv in freq)
                {
                    if (kv.Value >= half && !shapes[i].Contains(kv.Key)) score -= 2;
                }
                if (score > bestScore)
                {
                    bestScore = score;
                    best = i;
                }
            }
            XmlDocument skeleton = (XmlDocument) docs[best].CloneNode(true);
            Median(skeleton.DocumentElement, string.Empty, freq, values, half);
            return skeleton;
        }

        private static void Median(XmlElement el, string parent, Dictionary<string, int> freq, Dictionary<string, List<KeyValuePair<double, string>>> values, int half)
        {
            string p = parent + "/" + el.Name + (el.HasAttribute("level") ? "[" + el.GetAttribute("level") + "]" : string.Empty);
            foreach (XmlAttribute at in el.Attributes.Cast<XmlAttribute>().ToList())
            {
                string key = p + "@" + at.Name;
                int c;
                if (!freq.TryGetValue(key, out c) || c < half)
                {
                    el.Attributes.Remove(at);
                    continue;
                }
                List<KeyValuePair<double, string>> l;
                double mine;
                if (!values.TryGetValue(key, out l))
                {
                    continue;
                }
                if (double.TryParse(at.Value, NumberStyles.Float, Inv, out mine))
                {
                    List<KeyValuePair<double, string>> sorted = l.Where(v => !double.IsNaN(v.Key)).OrderBy(v => v.Key).ToList();
                    if (sorted.Count > 0) at.Value = sorted[sorted.Count / 2].Value;
                }
                else
                {
                    // text (a shared Burble wavebank, ...): the value most files have, not the typical file's own (FM3's was an NSX pops bank)
                    at.Value = l.Where(v => double.IsNaN(v.Key)).GroupBy(v => v.Value).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).Select(g => g.Key).DefaultIfEmpty(at.Value).First();
                }
            }
            foreach (XmlElement c in el.ChildNodes.OfType<XmlElement>().ToList())
            {
                string cp = p + "/" + c.Name + (c.HasAttribute("level") ? "[" + c.GetAttribute("level") + "]" : string.Empty);
                int n;
                if (!freq.TryGetValue(cp, out n) || n < half)
                {
                    el.RemoveChild(c);
                    continue;
                }
                Median(c, p, freq, values, half);
            }
        }

        private static byte[] XmlBytes(XmlDocument doc)
        {
            MemoryStream stream = new MemoryStream();
            XmlWriterSettings settings = new XmlWriterSettings();
            settings.OmitXmlDeclaration = true;
            settings.Indent = true;
            settings.IndentChars = "  ";
            settings.Encoding = new UTF8Encoding(false);
            using (XmlWriter writer = XmlWriter.Create(stream, settings))
            {
                doc.Save(writer);
            }
            return stream.ToArray();
        }

        private static int WaveIndex(XmlElement loop)
        {
            string v = loop.HasAttribute("wavebankindex") ? loop.GetAttribute("wavebankindex") : loop.GetAttribute("WaveBankIndex");
            int i;
            return int.TryParse(v, NumberStyles.Integer, Inv, out i) ? i : -1;
        }

        private static string RpmIdle(XmlDocument dsp)
        {
            XmlElement car = dsp.DocumentElement;
            return car.HasAttribute("audio_rpm_idle") ? car.GetAttribute("audio_rpm_idle") : car.GetAttribute("audio_rpm_min");
        }

        private static IEnumerable<int> EngineLevels(XmlDocument dsp, int exhaustLevel)
        {
            List<int> l = new List<int>();
            foreach (XmlElement up in dsp.SelectNodes("/Car/Exhaust/Upgrade[@level='" + exhaustLevel.ToString(Inv) + "']/Engine/Upgrade"))
            {
                int v;
                if (int.TryParse(up.GetAttribute("level"), out v)) l.Add(v);
            }
            return l.Count > 0 ? l : new List<int> { exhaustLevel };
        }

        private static int Nearest(IEnumerable<int> present, int k)
        {
            return present.OrderBy(x => Math.Abs(x - k)).ThenBy(x => x).First();
        }

        // ---- files ----

        private sealed class ZipSet
        {
            public List<ForzaZip> Zips = new List<ForzaZip>();
            public List<string> Paths = new List<string>();

            public ForzaZip.Entry Find(string name)
            {
                foreach (ForzaZip z in this.Zips)
                {
                    foreach (ForzaZip.Entry e in z.Entries)
                    {
                        if (string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase)) return e;
                    }
                }
                return null;
            }

            public XmlDocument Xml(string name)
            {
                foreach (ForzaZip z in this.Zips)
                {
                    foreach (ForzaZip.Entry e in z.Entries)
                    {
                        if (string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase)) return Parse(z.Read(e));
                    }
                }
                return null;
            }

            public int Count(string suffix)
            {
                return this.Zips.Sum(z => z.Entries.Count(e => e.Name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)));
            }

            public IEnumerable<XmlDocument> Documents(string suffix)
            {
                foreach (ForzaZip z in this.Zips)
                {
                    foreach (ForzaZip.Entry e in z.Entries)
                    {
                        if (!e.Name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) continue;
                        XmlDocument d = Parse(z.Read(e));
                        if (d != null) yield return d;
                    }
                }
            }
        }

        private static XmlDocument Parse(byte[] data)
        {
            XmlDocument d = new XmlDocument();
            try
            {
                d.LoadXml(Encoding.UTF8.GetString(data).TrimStart('\uFEFF'));
                return d;
            }
            catch (XmlException)
            {
                return null;
            }
        }

        // A path below <root>\Media\Audio\Cars, each folder / file matched without case (FM4 writes lower case).
        private static string Find(string root, string relative)
        {
            if (root == null) return null;
            string path = Path.Combine(root, "Media");
            foreach (string part in ("Audio\\Cars\\" + relative).Split('\\'))
            {
                string next = Directory.Exists(path) ? Directory.GetFileSystemEntries(path).FirstOrDefault(d => string.Equals(Path.GetFileName(d), part, StringComparison.OrdinalIgnoreCase)) : null;
                if (next == null) return null;
                path = next;
            }
            return path;
        }

        // Zips opened once per path (a port converts several engines; the harness all of FM2's). The game folders are never written here.
        private static readonly Dictionary<string, ForzaZip> ZipCache = new Dictionary<string, ForzaZip>(StringComparer.OrdinalIgnoreCase);

        public static void ClearCache()
        {
            ZipCache.Clear();
            SkeletonCache.Clear();
        }

        private static ForzaZip OpenZip(string path)
        {
            ForzaZip z;
            if (!ZipCache.TryGetValue(path, out z))
            {
                z = new ForzaZip(path);
                ZipCache[path] = z;
            }
            return z;
        }

        private XmlDocument Fm2Xml(string zip, string entry)
        {
            foreach (string root in new[] { this.Fm2PackRoot, this.Fm2Root })
            {
                string z = Find(root, zip);
                if (z == null) continue;
                ZipSet set = new ZipSet();
                set.Zips.Add(OpenZip(z));
                XmlDocument d = set.Xml(entry);
                if (d != null) return d;
            }
            return null;
        }

        private string Fm2Bank(string bank)
        {
            foreach (string root in new[] { this.Fm2PackRoot, this.Fm2Root })
            {
                string f = Find(root, @"Engines\Soundbanks\LOD1\" + bank + ".fsb");
                if (f != null) return f;
            }
            return null;
        }

        private ZipSet TargetZip(string relative)
        {
            ZipSet set = new ZipSet();
            string z = Find(this.TargetRoot, relative);
            if (z != null)
            {
                set.Zips.Add(OpenZip(z));
                set.Paths.Add(z);
            }
            return set;
        }

        private string TargetBankFolder()
        {
            string f = Find(this.TargetRoot, @"Engines\Soundbanks\LOD1");
            if (f == null)
            {
                return @"Media\Audio\Cars\Engines\Soundbanks\LOD1";
            }
            return f.Substring(Path.GetFullPath(this.TargetRoot).TrimEnd('\\').Length + 1);
        }
    }
}
