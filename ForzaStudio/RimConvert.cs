using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ForzaStudio
{
    // A rim alone from any of the five games to any other, in memory (rim packs, user 2026-12-16: "il source non deve essere il
    // gioco stesso ... fm2 a fm4 con generazione lod0 e da fh1 a fm2 con solo lod 1..5"). The conversions are the car ports' own,
    // each pair direct: FM4 only when it is the source or the target. The result always follows the car's rim size:
    //   FM3, FM4, FH   LOD 0 at the 15" reference with the size morph (a rim that has the game's own keeps it)
    //   FM2            has no LOD 0 and needs nothing: the game resizes every rim from the tyre and rim meshes of LOD 1
    // Rim UVs, materials and triangles stay the source's. Study and trial of every rim of the five games:
    // E:\DEV\fm4dev\RimPack\study\convert\REPORT.md.
    internal static class RimConvert
    {
        private const double Growth = (WheelScale.Reference + 0.1301) / WheelScale.Reference;      // LOD 0 -> its morph target

        // A wheel folder: <media>.carbin and its textures.
        internal sealed class Wheel
        {
            public string Media;
            public Dictionary<string, byte[]> Files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            public double NominalRim, TireOuter;        // metres, radii of a car that wears it; FM2 sources only
            public readonly List<string> Log = new List<string>();

            public byte[] Model
            {
                get { return this.Files[this.Media + ".carbin"]; }
                set { this.Files[this.Media + ".carbin"] = value; }
            }
        }

        private static bool IsHorizon(ForzaGame game)
        {
            return game == ForzaGame.Horizon1 || game == ForzaGame.Horizon2;
        }

        // anyZip: an archive of one of the games (a ForzaZip cannot be made from nothing). nativeRim: a rim model of the target game,
        // needed to FM2 and from FM2 to FM3 (header, draw order, tyre texture layout).
        public static Wheel Convert(Wheel source, ForzaGame from, ForzaGame to, ForzaZip anyZip, Func<byte[]> nativeRim)
        {
            Wheel wheel = new Wheel();
            wheel.Media = source.Media;
            wheel.NominalRim = source.NominalRim;
            wheel.TireOuter = source.TireOuter;
            bool settings = to != ForzaGame.Motorsport2 && to != ForzaGame.Motorsport3;
            foreach (KeyValuePair<string, byte[]> file in source.Files)
            {
                string extension = Path.GetExtension(file.Key).ToLowerInvariant();
                if (from == to || extension == ".xds" || extension == ".carbin" || (settings && file.Key.Equals("shadersettings.xml", StringComparison.OrdinalIgnoreCase)))
                {
                    wheel.Files[file.Key] = file.Value;
                }
            }
            if (!wheel.Files.ContainsKey(wheel.Media + ".carbin"))
            {
                throw new InvalidDataException(wheel.Media + " has no " + wheel.Media + ".carbin.");
            }
            Model(wheel, from, to, anyZip, nativeRim);
            if (from != to)
            {
                Textures(wheel, from, to);
            }
            if (to != ForzaGame.Motorsport2)
            {
                Copy(wheel, "wheel");
            }
            WheelScale.Status status = Check(wheel.Model, to);
            if (!status.Scalable)
            {
                throw new InvalidOperationException(status.Reason);
            }
            return wheel;
        }

        // A model of the pack made scalable where it is (one imported by the user into the pack); null when it is already.
        public static byte[] Scaled(byte[] data, ForzaGame game)
        {
            if (game == ForzaGame.Motorsport2 || Check(data, game).Scalable)
            {
                return null;
            }
            CarbinModel model = new CarbinModel(data, true);
            Scale(model);
            data = model.ToBytes();
            return IsHorizon(game) ? CarbinModelToHorizon.WithContentIds(data).ToBytes() : data;
        }

        #region Does a rim follow the car's rim size

        public static WheelScale.Status Check(byte[] data, ForzaGame game)
        {
            return (game == ForzaGame.Motorsport2) ? CheckMotorsport2(data) : Measure(new CarbinModel(data, true));
        }

        // What FM2 looks for when it loads a rim (82561F58): the tyre and the rim among LOD 1's meshes.
        private static WheelScale.Status CheckMotorsport2(byte[] data)
        {
            WheelScale.Status status = new WheelScale.Status();
            bool tire = false, rim = false;
            foreach (Fm2CarbinModel.Part part in new Fm2CarbinModel(data).Parts)
            {
                foreach (Fm2CarbinModel.Mesh mesh in part.Meshes)
                {
                    if (mesh.Lod == 1)
                    {
                        string name = mesh.MaterialName.ToLowerInvariant();
                        tire |= name == "tire";
                        rim |= name == "rim" || name == "inner_rim" || name == "chrome_rim";
                    }
                }
            }
            status.IsWheel = true;
            status.Scalable = tire && rim;
            status.Reason = !tire ? "LOD 1 has no mesh called tire" : !rim ? "LOD 1 has no mesh called rim, inner_rim or chrome_rim" : "";
            return status;
        }

        // The size morph in any of the newer layouts: FM3 a word in each vertex, FM4 and FH the 16-byte table.
        private static WheelScale.Status Measure(CarbinModel model)
        {
            WheelScale.Status status = new WheelScale.Status();
            status.IsWheel = model.Sections.Count > 0;
            bool all = status.IsWheel;
            foreach (CarbinModel.Section section in model.Sections)
            {
                NeutralVertex[] vertices = model.ReadNeutral(section, true);
                HashSet<int> used = Used(section, vertices.Length);
                if (used.Count == 0)
                {
                    continue;
                }
                bool has = false;
                foreach (int i in used)
                {
                    status.Lod0Radius = Math.Max(status.Lod0Radius, Radius(vertices[i]));
                }
                if (model.IsMotorsport3)
                {
                    has = section.Lod0.Stride == 44;
                    bool moves = false;
                    for (int i = 0; has && i < vertices.Length; i++)
                    {
                        if (!used.Contains(i))
                        {
                            continue;
                        }
                        byte[] d = section.Lod0.Data;
                        int o = (i * 44) + 24;
                        uint word = (uint) ((d[o] << 24) | (d[o + 1] << 16) | (d[o + 2] << 8) | d[o + 3]);
                        double ty = vertices[i].Position[1], tz = vertices[i].Position[2];
                        if (word != 0x3FF)
                        {
                            moves = true;
                            double x = Signed(word & 0x7FF, 11), y = Signed((word >> 11) & 0x7FF, 11), z = Signed((word >> 22) & 0x3FF, 10), length = 2 * y;
                            ty += Math.Sqrt(Math.Max(0, 1 - (x * x) - (z * z))) * length;
                            tz += z * length;
                        }
                        status.TargetRadius = Math.Max(status.TargetRadius, Math.Sqrt((ty * ty) + (tz * tz)));
                    }
                    has &= moves;
                }
                else
                {
                    CarbinModel.Table table = section.DamageLod0;
                    has = table != null && table.Stride == 16 && table.Count == vertices.Length;
                    if (has)
                    {
                        foreach (int i in used)
                        {
                            double length = Half(table.Data, (i * 16) + 4), y = Half(table.Data, i * 16) * length, z = Half(table.Data, (i * 16) + 6) * length;
                            status.TargetRadius = Math.Max(status.TargetRadius, Math.Sqrt((y * y) + (z * z)));
                        }
                    }
                }
                all &= has;
            }
            status.Scalable = all && status.Lod0Radius > 0 && status.TargetRadius > status.Lod0Radius + 0.01;
            status.Reason = status.Scalable ? "" : (status.Lod0Radius <= 0) ? "the model has no LOD 0" : "LOD 0 has no size morph";
            return status;
        }

        private static double Radius(NeutralVertex v)
        {
            return Math.Sqrt((v.Position[1] * v.Position[1]) + (v.Position[2] * v.Position[2]));
        }

        // The vertices LOD 0 draws.
        private static HashSet<int> Used(CarbinModel.Section section, int count)
        {
            HashSet<int> used = new HashSet<int>();
            foreach (CarbinModel.SubSection sub in section.SubSections)
            {
                if (sub.Lod != 0)
                {
                    continue;
                }
                foreach (int index in sub.Indices)
                {
                    if (!CarbinModel.IsRestart(sub, index) && index >= 0 && index < count)
                    {
                        used.Add(index);
                    }
                }
            }
            return used;
        }

        private static double Signed(uint value, int bits)
        {
            int n = (int) value;
            if ((n & (1 << (bits - 1))) != 0)
            {
                n -= 1 << bits;
            }
            return Math.Max(-1, n / (double) ((1 << (bits - 1)) - 1));
        }

        private static double Half(byte[] d, int o)
        {
            int h = (d[o] << 8) | d[o + 1], sign = (h >> 15) != 0 ? -1 : 1, e = (h >> 10) & 31, m = h & 1023;
            return (e == 0) ? sign * m * Math.Pow(2, -24) : sign * (1 + (m / 1024.0)) * Math.Pow(2, e - 15);
        }

        #endregion

        #region The model

        private static void Model(Wheel wheel, ForzaGame from, ForzaGame to, ForzaZip anyZip, Func<byte[]> nativeRim)
        {
            if (from == ForzaGame.Motorsport2)
            {
                FromMotorsport2(wheel, to, anyZip, nativeRim);
                return;
            }
            if (to == ForzaGame.Motorsport2)
            {
                ToMotorsport2(wheel, from, nativeRim);
                return;
            }
            StringBuilder report = new StringBuilder();
            if (IsHorizon(from))
            {
                // FH traffic cars' rims have a placeholder for LOD 0
                Archived(wheel, anyZip, delegate(ForzaZip zip) { CarPort.HorizonWheelLod0(zip, wheel.Media, report); });
            }
            CarbinModel model = new CarbinModel(wheel.Model, true);
            if (from == to || (IsHorizon(from) && IsHorizon(to)))
            {
                if (!Measure(model).Scalable)
                {
                    Scale(model);
                    byte[] scaled = model.ToBytes();
                    wheel.Model = IsHorizon(to) ? CarbinModelToHorizon.WithContentIds(scaled).ToBytes() : scaled;
                }
                return;
            }
            if (from == ForzaGame.Motorsport3)
            {
                if (to == ForzaGame.Motorsport4)
                {
                    model.ConvertMotorsport3ToMotorsport4();
                }
                else
                {
                    model = CarbinModelToHorizon.ConvertMotorsport3ToHorizon(model, null, null);
                }
                Scale(model);
            }
            else if (to == ForzaGame.Motorsport3)
            {
                // the writer makes FM3's morph words from the table, so the table comes first
                Scale(model);
                model.AddTireSeatRing();
                if (IsHorizon(from))
                {
                    model.ConvertHorizonToMotorsport3();
                }
                else
                {
                    model.ConvertMotorsport4ToMotorsport3();
                }
            }
            else if (to == ForzaGame.Motorsport4)
            {
                model.ConvertHorizonToMotorsport4();
                Scale(model);
            }
            else
            {
                Scale(model);
                model = CarbinModelToHorizon.ConvertMotorsport4ToHorizon(model, null, null);
            }
            byte[] data = model.ToBytes();
            wheel.Model = IsHorizon(to) ? CarbinModelToHorizon.WithContentIds(data).ToBytes() : data;
        }

        // A rim edited in FM4's form (RimModel: FM3's file is edited that way, the others in their own) back in the game's, scalable.
        internal static byte[] Finish(CarbinModel model, ForzaGame game)
        {
            Scale(model);
            if (game == ForzaGame.Motorsport3)
            {
                model.AddTireSeatRing();
                model.ConvertMotorsport4ToMotorsport3();
            }
            byte[] data = model.ToBytes();
            return IsHorizon(game) ? CarbinModelToHorizon.WithContentIds(data).ToBytes() : data;
        }

        // Nothing to do when the rim has the game's own morph.
        private static void Scale(CarbinModel model)
        {
            if (Measure(model).Scalable)
            {
                return;
            }
            if (model.IsMotorsport3)
            {
                model.MakeMotorsport3WheelMorph(WheelScale.Reference, Growth - 1);
            }
            else
            {
                WheelScale.MakeScalable(model);
            }
        }

        private static void FromMotorsport2(Wheel wheel, ForzaGame to, ForzaZip anyZip, Func<byte[]> nativeRim)
        {
            if (to == ForzaGame.Motorsport2)
            {
                return;
            }
            StringBuilder report = new StringBuilder();
            Fm2CarbinModel source = new Fm2CarbinModel(wheel.Model);
            if (to != ForzaGame.Motorsport3)
            {
                CarbinModel made = (to == ForzaGame.Motorsport4) ? CarbinModel.WheelFromMotorsport2(source, wheel.NominalRim, wheel.TireOuter, wheel.Log)
                    : CarbinModel.HorizonWheelFromMotorsport2(source, wheel.NominalRim, wheel.TireOuter, wheel.Log);
                wheel.Model = made.ToBytes();
                Archived(wheel, anyZip, delegate(ForzaZip zip) { CarPort.Motorsport2WheelLod0(zip, wheel.Media, report); });
                if (IsHorizon(to))
                {
                    wheel.Model = CarbinModelToHorizon.WithContentIds(wheel.Model).ToBytes();
                }
                return;
            }
            // FM3: the car port leaves LOD 0 at its true size with the tyre in it; a rim for the shop gets the same LOD 0 as in FM4.
            List<CarbinModel.Fm2PartSource> parts = new List<CarbinModel.Fm2PartSource> { CarbinModel.FittedMotorsport2WheelPart(source, wheel.NominalRim, wheel.TireOuter, wheel.Log) };
            CarbinModel model = CarbinModel.Motorsport3FromMotorsport2(parts, CarbinModel.Fm2ToWheel, nativeRim(), null, report);
            foreach (CarbinModel.Section section in model.Sections)
            {
                TireToSeat(section, model.ReadNeutral(section, true));
            }
            double before = Measure(model).Lod0Radius;
            model.RoundRimEdgeLod0(0);
            double edge = Measure(model).Lod0Radius / before;
            model.MakeMotorsport3WheelMorph(WheelScale.Reference * edge, Growth - 1);
            Array.Clear(model.Head, 4, 16);     // no brake pivot: the header is the native rim's, its pivot is not this one's
            model.AddTireSeatRing();
            wheel.Model = model.ToBytes();
        }

        // LOD 0's tyre becomes outer_rim, a ring without area on its inner edge: the game puts its own tyre there.
        private static void TireToSeat(CarbinModel.Section section, NeutralVertex[] vertices)
        {
            foreach (CarbinModel.SubSection sub in section.SubSections)
            {
                if (sub.Lod != 0 || (!sub.Name.Equals("tire", StringComparison.OrdinalIgnoreCase) && !sub.Name.Equals("tyre", StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }
                double inner = double.MaxValue;
                List<int> used = new List<int>();
                HashSet<int> seen = new HashSet<int>();
                foreach (int index in sub.Indices)
                {
                    if (!CarbinModel.IsRestart(sub, index) && index >= 0 && index < vertices.Length && seen.Add(index))
                    {
                        used.Add(index);
                        inner = Math.Min(inner, Radius(vertices[index]));
                    }
                }
                sub.Name = "outer_rim";
                sub.Indices = new List<int>();
                foreach (int index in used)
                {
                    if (Radius(vertices[index]) <= inner + 0.01)
                    {
                        sub.Indices.AddRange(new int[] { index, index, index });
                    }
                }
            }
        }

        // LODs 1 to 5 on a native FM2 rim's frame, with FM2's baked light; the tyre's UVs are laid out for FM2's tyre texture.
        private static void ToMotorsport2(Wheel wheel, ForzaGame from, Func<byte[]> nativeRim)
        {
            CarbinModel model = PartSource.NativeForMotorsport2(wheel.Model, wheel.Log, new Dictionary<string, List<string>>());
            HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (CarbinModel.Section section in model.Sections)
            {
                // a few rims have two sections of one name: the second would be taken for the first again
                string name = section.Name;
                for (int n = 2; !names.Add(section.Name); n++)
                {
                    section.Name = name + n;
                }
            }
            byte[] native = nativeRim();
            Fm2CarbinModel target = new Fm2CarbinModel(native);
            wheel.Log.AddRange(target.ReplaceWholeModel(model, IsHorizon(from), null, true));
            wheel.Log.Add(target.FitTireUvs(new Fm2CarbinModel(native)));
            byte[] data = target.ToBytes();
            List<string> problems = new List<string>(new Fm2CarbinModel(data).Check());
            if (problems.Count > 0)
            {
                throw new InvalidDataException("The FM2 model is not right: " + problems[0]);
            }
            wheel.Model = data;
        }

        // The car ports' LOD 0 rebuild works on a wheel zip.
        private static void Archived(Wheel wheel, ForzaZip anyZip, Action<ForzaZip> work)
        {
            ForzaZip zip = ForzaZip.CreateLike(anyZip);
            foreach (KeyValuePair<string, byte[]> file in wheel.Files)
            {
                zip.Add(file.Key, file.Value);
            }
            work(zip);
            wheel.Files.Clear();
            foreach (ForzaZip.Entry entry in zip.Entries)
            {
                wheel.Files[entry.Name] = zip.Read(entry);
            }
        }

        #endregion

        #region Textures

        // FM2 and FM3 keep their colours as sRGB, FM4 and FH in the console's own curve.
        private static bool IsGamma(ForzaGame game)
        {
            return game == ForzaGame.Motorsport4 || IsHorizon(game);
        }

        private static void Textures(Wheel wheel, ForzaGame from, ForzaGame to)
        {
            foreach (string name in new List<string>(wheel.Files.Keys))
            {
                if (!name.EndsWith(".xds", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (to == ForzaGame.Motorsport2 && name.EndsWith("_lod0.xds", StringComparison.OrdinalIgnoreCase))
                {
                    wheel.Files.Remove(name);
                    continue;
                }
                byte[] data = wheel.Files[name];
                if (!IsGamma(from) && IsGamma(to))
                {
                    data = CarPort.ConvertMotorsport3Texture(data, Path.GetFileName(name));
                }
                else if (IsGamma(from) && !IsGamma(to))
                {
                    data = Fm3Textures.FromMotorsport4(data, name);
                }
                if (from == ForzaGame.Motorsport2)
                {
                    int levels;
                    byte[] mips = CarPort.WheelTextureMips(data, out levels);
                    data = (mips == null) ? data : (to == ForzaGame.Motorsport3) ? Fm3Textures.PlainHeader(mips) : mips;
                }
                if (to == ForzaGame.Motorsport2 && name.Equals("wheel.xds", StringComparison.OrdinalIgnoreCase))
                {
                    data = CarPortToFm2.OpaqueAlpha(data);      // FM2 reads that alpha as the paint mask
                }
                wheel.Files[name] = data;
            }
            if (to == ForzaGame.Motorsport3)
            {
                for (int i = 0; i < 4; i++)
                {
                    Copy(wheel, "wheel" + i);
                }
            }
        }

        // <name>_lod0.xds when the source has none.
        private static void Copy(Wheel wheel, string name)
        {
            byte[] data;
            if (wheel.Files.TryGetValue(name + ".xds", out data) && !wheel.Files.ContainsKey(name + "_lod0.xds"))
            {
                wheel.Files[name + "_lod0.xds"] = data;
            }
        }

        #endregion
    }
}
