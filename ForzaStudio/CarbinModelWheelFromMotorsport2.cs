namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;

    // DIRECT PORTS (docs/DIRECT_PORTS.md, 2026-12-12): the FM2 wheel model -> the FM4 wheel model (type 3) without an FM4 donor
    // wheel. Before, Fm2Source.StageWheel exported the FM2 wheel to OBJ, edited the OBJ files (ClampRimToTireSeat, SizeFm2Wheel,
    // DonorTires: the donor's FM4 tire stretched onto the FM2 one) and rebuilt them on the donor's wheel model. Prototype and
    // measurements: E:\DEV\fm4dev\DirectPorts\fm2tofm4 (README.md, round 2).
    //
    // Model: FM2's "wheel" part (every FM2 wheel has one, LODs 1-5) as the one section, through the same writer as the car
    // parts (SectionFromMotorsport2: positions, UVs, normals, baked light, frames from the faces' UVs). LOD 0 is left empty
    // with its two draw lists: the port always rebuilds an FM2 stage wheel's LOD 0 from LOD 1 with the 15" morph table
    // (CarPort.RebuildWheelLod0, fm2Stage).
    // The three wheel rules of the old route, now on the FM2 vertices instead of OBJ files, per LOD, in the same order:
    //   1. rim seat (ClampRimToTireSeat): rim vertices past the tire seat by at most 8 mm come down to it;
    //   2. rim size (SizeFm2Wheel): the whole LOD scaled about the axle so the rim is FM4's 1.084 x the declared rim, when
    //      outside FM4's 1.056 - 1.126 band;
    //   3. tire: FM2's OWN tire, stretched radially to the declared tire (inner edge under the rim edge's chords, outer = the
    //      declared tire radius), as the donor's tire was. Its UVs are kept: measured (fm2tofm4 tireuv), FM2's tire UVs in FM4's
    //      meaning ARE FM4's tire layout (tread V 0..0.44, sidewall -X V 0.51..0.72, +X 0.75..0.97, U = repeats around): the
    //      FM4 Supra RZ wheel and the FM2 one give the same bands. The old note "FM4's tire technique does not read FM2's tire
    //      UVs" came from the OBJ route's UVs.
    // Vertices one LOD shares with another, or a tire mesh with a rim mesh, are duplicated first, so each rule moves only its
    // own LOD / material class (the OBJ files kept them apart the same way).
    // Header (924 bytes): the layout of every FM4 wheel (420 / 420 type-3 wheels, fm2tofm4 wheelhdr): constants, the 12 tyre
    // fit floats at 0x18 empty (3.4e38: the port rebuilds them from LOD 1, as before), the two floats at 0x380 = FM4's mean
    // over its 435 wheels (-0.3280 / 0.6632, sd 0.0018 / 0.0041), 0x004..0x013 0 (the most common value, 279 / 420).
    public partial class CarbinModel
    {
        private const double WheelRimRatio = 1.084;          // FM4 stock wheels: LOD 1 inner_rim radius / nominal rim radius (median)
        private const double WheelRimBandLow = 1.056;
        private const double WheelRimBandHigh = 1.126;
        private const double WheelTireSeatMaxClamp = 0.008;
        private const float Motorsport4MeanWheelFloat0 = -0.3280f;
        private const float Motorsport4MeanWheelFloat1 = 0.6632f;

        // nominalRim: the car's declared front rim radius (FrontWheel-in x 0.0127), 0 = unknown (no sizing);
        // tireOuter: the declared tire's outer radius (rim + width x aspect), 0 = unknown (the tire keeps FM2's outer radius).
        public static CarbinModel WheelFromMotorsport2(Fm2CarbinModel source, double nominalRim, double tireOuter, List<string> notes)
        {
            return WheelModelFromMotorsport2(source, nominalRim, tireOuter, notes, false);
        }

        // The FH wheel model (type 3) of an FM2 wheel, written directly in FH's layout (direct ports into FH 2026-12-12, prototype
        // E:\DEV\fm4dev\DirectPorts\toFH1\srcfm3fm2): the same part, rim / tire rules and header as WheelFromMotorsport2 with FH's
        // words and 28-byte vertices (SectionFromMotorsport2 horizon), format word 0x11 at 0x48, and the 12 tyre fit floats at 0x18
        // rebuilt from LOD 1 (the rule of CarPort.TireHeader: tire / inner_rim extents; no FH port step rebuilds them later).
        // LOD 0 is left empty here with its draw lists; the FH port rebuilds it from LOD 1 (CarPort.Motorsport2WheelLod0, R4: FH draws
        // a wheel's LOD 0 up close). Returned re-read with content IDs.
        public static CarbinModel HorizonWheelFromMotorsport2(Fm2CarbinModel source, double nominalRim, double tireOuter, List<string> notes)
        {
            CarbinModel model = WheelModelFromMotorsport2(source, nominalRim, tireOuter, notes, true);
            return CarbinModelToHorizon.WithContentIds(model.ToBytes());
        }

        // The FM2 wheel part with the rim / tire rules of WheelFromMotorsport2 applied to LODs 1-5 (rim pulled onto the tire seat,
        // sized to 1.084 x the nominal rim outside the 1.056 - 1.126 band, FM2's tire stretched to the declared tyre), for the direct
        // FM2 -> FM3 wheel (CarPortToFm3.Motorsport2WheelZip, R18 2026-12-12: FM2's own sizes were too small in FM3, rim 0.943 x
        // the nominal on the VeilSide Supra where FM3's stock wheels are 1.085 x). The source of Motorsport3FromMotorsport2.
        public static Fm2PartSource FittedMotorsport2WheelPart(Fm2CarbinModel source, double nominalRim, double tireOuter, List<string> notes)
        {
            Fm2CarbinModel.Part part = Motorsport2WheelPart(source);
            List<NeutralVertex> vertices;
            List<Fm2CarbinModel.Mesh> meshes = FittedMotorsport2Wheel(source, part, nominalRim, tireOuter, notes, out vertices);
            Fm2PartSource result = new Fm2PartSource(source, part, part.Name);
            result.Meshes = meshes;
            result.Vertices = vertices.ToArray();
            return result;
        }

        // The part an FM2 wheel model is written from: "wheel", else the first part with meshes.
        public static Fm2CarbinModel.Part Motorsport2WheelPart(Fm2CarbinModel source)
        {
            Fm2CarbinModel.Part part = source.Parts.Find(delegate(Fm2CarbinModel.Part p) { return string.Equals(p.Name, "wheel", StringComparison.OrdinalIgnoreCase) && p.Meshes.Count > 0; })
                ?? source.Parts.Find(delegate(Fm2CarbinModel.Part p) { return p.Meshes.Count > 0; });
            if (part == null)
            {
                throw new InvalidOperationException("The FM2 wheel model has no part with meshes.");
            }
            return part;
        }

        private static List<Fm2CarbinModel.Mesh> FittedMotorsport2Wheel(Fm2CarbinModel source, Fm2CarbinModel.Part part, double nominalRim, double tireOuter, List<string> notes, out List<NeutralVertex> vertices)
        {
            NeutralVertex[] read = source.ReadNeutral(part);
            vertices = new List<NeutralVertex>();
            List<Fm2CarbinModel.Mesh> meshes = SplitByLodAndTire(part, read, vertices);
            for (uint lod = 1; lod <= 5; lod++)
            {
                ClampRimToTireSeat(meshes, vertices, lod, notes);
                SizeRim(meshes, vertices, lod, nominalRim, notes);
                StretchTire(meshes, vertices, lod, tireOuter, notes);
            }
            return meshes;
        }

        private static CarbinModel WheelModelFromMotorsport2(Fm2CarbinModel source, double nominalRim, double tireOuter, List<string> notes, bool horizon)
        {
            Fm2CarbinModel.Part part = Motorsport2WheelPart(source);
            List<NeutralVertex> vertices;
            List<Fm2CarbinModel.Mesh> meshes = FittedMotorsport2Wheel(source, part, nominalRim, tireOuter, notes, out vertices);
            int duplicated = vertices.Count - part.VertexCount;
            int grown = 0, unlit = 0, deformable = 0;
            Section section = SectionFromMotorsport2(part, meshes, vertices.ToArray(), true, horizon, ref grown, ref unlit, ref deformable);
            section.Pre[0] = 1;   // every FM4 wheel (420 / 420)

            CarbinModel model = new CarbinModel();
            model.Type = 3;
            if (horizon)
            {
                model.MarkHorizonLayout();
            }
            model.Sections.Add(section);
            // 6 lists per pass (LOD 0-5) as on every FM4 wheel; LOD 0 empty until the port rebuilds it
            int perPass = source.DrawLists.Count / 2;
            for (int pass = 0; pass < 2; pass++)
            {
                for (int lod = 0; lod < LodsPerPass; lod++)
                {
                    List<uint> list = new List<uint>();
                    int l = lod - 1;
                    if (l >= 0 && l < perPass)
                    {
                        // FM2 part p mesh k -> section 0 mesh k (the meshes keep their order)
                        foreach (uint entry in source.DrawLists[(pass * perPass) + l])
                        {
                            if (source.Parts[(int) (entry >> 16)] == part)
                            {
                                list.Add(entry & 0xFFFF);
                            }
                        }
                    }
                    model.DrawLists.Add(list.ToArray());
                }
            }
            model.Head = Motorsport4WheelHead();
            if (horizon)
            {
                model.Head = CarbinModelToHorizon.HorizonHead(3, model.Head, null, null);   // format word 0x11 at 0x48
                string fit = WheelTireFitFromLod1(model);
                Note(notes, "FH wheel: tyre fit floats from LOD 1 {0}", fit ?? "not set (no tire / inner_rim mesh in LOD 1)");
            }
            model.BeforeSections = new byte[] { 0, 0, 0, 1 };
            model.Trailer = new byte[] { 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0 };
            if (notes != null)
            {
                notes.Add(string.Format(CultureInfo.InvariantCulture,
                    "wheel model written directly in " + (horizon ? "FH" : "FM4") + " form from FM2's \"{0}\" part: {1} meshes, {2} vertices ({3} duplicated so each LOD / tire is moved on its own), {4} unlit in FM2 (open-panel estimate); tire = FM2's own; " + "LOD 0 left to the port",
                    part.Name, section.SubSections.Count, section.Lod.Count, duplicated, unlit));
            }
            return model;
        }

        private static bool IsTire(string material)
        {
            string name = (material ?? "").ToLowerInvariant();
            return name == "tire" || name == "tyre";
        }

        // Copies of the part's meshes whose vertices are owned by one (LOD, tire or not) class each: a vertex used by two classes
        // gets a copy per extra class (index lists remapped; restart markers kept).
        private static List<Fm2CarbinModel.Mesh> SplitByLodAndTire(Fm2CarbinModel.Part part, NeutralVertex[] read, List<NeutralVertex> vertices)
        {
            vertices.AddRange(read);
            Dictionary<int, uint> owner = new Dictionary<int, uint>();
            Dictionary<long, int> copies = new Dictionary<long, int>();
            List<Fm2CarbinModel.Mesh> result = new List<Fm2CarbinModel.Mesh>();
            foreach (Fm2CarbinModel.Mesh mesh in part.Meshes)
            {
                Fm2CarbinModel.Mesh copy = new Fm2CarbinModel.Mesh();
                copy.MaterialName = mesh.MaterialName;
                copy.Primitive = mesh.Primitive;
                copy.Lod = mesh.Lod;
                copy.IndexSize = mesh.IndexSize;
                uint key = (mesh.Lod * 2) + (IsTire(mesh.MaterialName) ? 1u : 0u);
                foreach (int index in mesh.Indices)
                {
                    if (index == 0xFFFF || index < 0 || index >= read.Length)
                    {
                        copy.Indices.Add(index);
                        continue;
                    }
                    uint has;
                    if (!owner.TryGetValue(index, out has))
                    {
                        owner[index] = key;
                        copy.Indices.Add(index);
                    }
                    else if (has == key)
                    {
                        copy.Indices.Add(index);
                    }
                    else
                    {
                        long id = ((long) key << 32) | (uint) index;
                        int made;
                        if (!copies.TryGetValue(id, out made))
                        {
                            made = vertices.Count;
                            vertices.Add(CopyNeutral(read[index]));
                            copies[id] = made;
                        }
                        copy.Indices.Add(made);
                    }
                }
                result.Add(copy);
            }
            return result;
        }

        private static NeutralVertex CopyNeutral(NeutralVertex v)
        {
            NeutralVertex c = (NeutralVertex) typeof(NeutralVertex).GetMethod("MemberwiseClone", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(v, null);
            c.Position = (double[]) v.Position.Clone();
            c.Uv = (float[]) v.Uv.Clone();
            c.Light = (double[]) v.Light.Clone();
            c.Move = (double[]) v.Move.Clone();
            c.Lighting16 = (v.Lighting16 != null) ? (double[]) v.Lighting16.Clone() : null;
            return c;
        }

        // The vertices of one LOD's meshes, tire or not (all: both).
        private static HashSet<int> LodVertices(List<Fm2CarbinModel.Mesh> meshes, int count, uint lod, bool? tire, string onlyMaterial)
        {
            HashSet<int> set = new HashSet<int>();
            foreach (Fm2CarbinModel.Mesh mesh in meshes)
            {
                if (mesh.Lod != lod || (tire.HasValue && IsTire(mesh.MaterialName) != tire.Value) || (onlyMaterial != null && !string.Equals(mesh.MaterialName, onlyMaterial, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }
                foreach (int index in mesh.Indices)
                {
                    if (index != 0xFFFF && index >= 0 && index < count)
                    {
                        set.Add(index);
                    }
                }
            }
            return set;
        }

        private static double AxleRadius(NeutralVertex v)
        {
            return Math.Sqrt((v.Position[1] * v.Position[1]) + (v.Position[2] * v.Position[2]));
        }

        private static void ScaleAboutAxle(NeutralVertex v, double k)
        {
            v.Position[1] *= k;
            v.Position[2] *= k;
        }

        // Fm2Source.ClampRimToTireSeat's rule: seat = the larger of the tire's inner radius and the 'rim' material's outer one;
        // non-tire vertices past it come down to it when the rim goes past by at most 8 mm.
        private static void ClampRimToTireSeat(List<Fm2CarbinModel.Mesh> meshes, List<NeutralVertex> vertices, uint lod, List<string> notes)
        {
            HashSet<int> tire = LodVertices(meshes, vertices.Count, lod, true, null);
            if (tire.Count == 0)
            {
                return;
            }
            double seat = double.MaxValue;
            foreach (int i in tire)
            {
                seat = Math.Min(seat, AxleRadius(vertices[i]));
            }
            foreach (int i in LodVertices(meshes, vertices.Count, lod, false, "rim"))
            {
                seat = Math.Max(seat, AxleRadius(vertices[i]));
            }
            HashSet<int> rim = LodVertices(meshes, vertices.Count, lod, false, null);
            double rimMax = 0;
            foreach (int i in rim)
            {
                rimMax = Math.Max(rimMax, AxleRadius(vertices[i]));
            }
            if (rimMax <= seat + 1e-5)
            {
                return;
            }
            if (rimMax - seat > WheelTireSeatMaxClamp)
            {
                Note(notes, "wheel LOD {0}: rim {1:0.####} goes {2:0.#} mm past the tire seat {3:0.####}, more than {4} mm: left as it is", lod, rimMax, (rimMax - seat) * 1000, seat, WheelTireSeatMaxClamp * 1000);
                return;
            }
            int clamped = 0;
            foreach (int i in rim)
            {
                double r = AxleRadius(vertices[i]);
                if (r > seat)
                {
                    ScaleAboutAxle(vertices[i], seat / r);
                    clamped++;
                }
            }
            Note(notes, "wheel LOD {0}: {1} rim vertices past the tire seat {2:0.####} (up to {3:0.####}) brought down to it", lod, clamped, seat, rimMax);
        }

        // Fm2Source.SizeFm2Wheel's rule: the rim = inner_rim when there is one, else every material but the tire.
        private static void SizeRim(List<Fm2CarbinModel.Mesh> meshes, List<NeutralVertex> vertices, uint lod, double nominal, List<string> notes)
        {
            if (nominal < 0.1)
            {
                return;
            }
            HashSet<int> rim = LodVertices(meshes, vertices.Count, lod, false, "inner_rim");
            if (rim.Count == 0)
            {
                rim = LodVertices(meshes, vertices.Count, lod, false, null);
            }
            double r = 0;
            foreach (int i in rim)
            {
                r = Math.Max(r, AxleRadius(vertices[i]));
            }
            double ratio = r / nominal;
            if (r <= 0 || (ratio >= WheelRimBandLow && ratio <= WheelRimBandHigh))
            {
                return;
            }
            double fit = WheelRimRatio * nominal / r;
            foreach (int i in LodVertices(meshes, vertices.Count, lod, null, null))
            {
                ScaleAboutAxle(vertices[i], fit);
            }
            Note(notes, "wheel LOD {0}: rim {1:0.###} = {2:0.###} x the declared rim radius {3:0.####}, scaled x{4:0.###} about the axle to FM4's {5} x", lod, r, ratio, nominal, fit, WheelRimRatio);
        }

        // FM2's own tire stretched radially: inner radius under the rim edge's innermost chord (0.5 mm), outer = the declared
        // tire; along the axle as it is. UVs, normals and baked light kept.
        private static void StretchTire(List<Fm2CarbinModel.Mesh> meshes, List<NeutralVertex> vertices, uint lod, double tireOuter, List<string> notes)
        {
            HashSet<int> tire = LodVertices(meshes, vertices.Count, lod, true, null);
            if (tire.Count == 0)
            {
                return;
            }
            double a0 = double.MaxValue, a1 = 0;
            foreach (int i in tire)
            {
                double r = AxleRadius(vertices[i]);
                a0 = Math.Min(a0, r);
                a1 = Math.Max(a1, r);
            }
            if (a1 - a0 < 1e-4)
            {
                return;
            }
            double b0 = a0, b1 = a1;
            if (tireOuter > a0 + 0.02)
            {
                b1 = tireOuter;
            }
            double edge = RimEdgeChord(meshes, vertices, lod);
            if (edge > 0 && edge - 0.0005 < a0)
            {
                b0 = edge - 0.0005;
            }
            if (Math.Abs(b0 - a0) < 1e-6 && Math.Abs(b1 - a1) < 1e-6)
            {
                return;
            }
            double radial = (b1 - b0) / (a1 - a0);
            foreach (int i in tire)
            {
                double r = AxleRadius(vertices[i]);
                if (r > 1e-6)
                {
                    ScaleAboutAxle(vertices[i], (b0 + ((r - a0) * radial)) / r);
                }
            }
            Note(notes, "wheel LOD {0}: tire = FM2's own, radius {1:0.###}..{2:0.###} -> {3:0.###}..{4:0.###} (x{5:0.##})", lod, a0, a1, b0, b1, radial);
        }

        // Fm2Source.RimEdgeChord on the neutral vertices: per rim material (not tire, not blur) reaching within 1 mm of the rim's
        // outer radius, that radius x cos(pi / sides), sides = distinct angles (0.1 degree) of its vertices within 1 mm of it.
        private static double RimEdgeChord(List<Fm2CarbinModel.Mesh> meshes, List<NeutralVertex> vertices, uint lod)
        {
            Dictionary<string, HashSet<int>> byMaterial = new Dictionary<string, HashSet<int>>(StringComparer.OrdinalIgnoreCase);
            foreach (Fm2CarbinModel.Mesh mesh in meshes)
            {
                string name = mesh.MaterialName.ToLowerInvariant();
                if (mesh.Lod != lod || IsTire(name) || name.StartsWith("blur"))
                {
                    continue;
                }
                if (!byMaterial.ContainsKey(name))
                {
                    byMaterial[name] = LodVertices(meshes, vertices.Count, lod, false, name);
                }
            }
            double rmax = 0;
            Dictionary<string, double> outer = new Dictionary<string, double>();
            foreach (KeyValuePair<string, HashSet<int>> m in byMaterial)
            {
                double r = 0;
                foreach (int i in m.Value)
                {
                    r = Math.Max(r, AxleRadius(vertices[i]));
                }
                outer[m.Key] = r;
                rmax = Math.Max(rmax, r);
            }
            if (rmax <= 0)
            {
                return 0;
            }
            double edge = rmax;
            foreach (KeyValuePair<string, HashSet<int>> m in byMaterial)
            {
                if (outer[m.Key] < rmax - 0.001)
                {
                    continue;
                }
                HashSet<int> angles = new HashSet<int>();
                foreach (int i in m.Value)
                {
                    if (AxleRadius(vertices[i]) >= outer[m.Key] - 0.001)
                    {
                        angles.Add((int) Math.Round(Math.Atan2(vertices[i].Position[2], vertices[i].Position[1]) * 1800 / Math.PI));
                    }
                }
                if (angles.Count >= 3)
                {
                    edge = Math.Min(edge, outer[m.Key] * Math.Cos(Math.PI / angles.Count));
                }
            }
            return edge;
        }

        private static void Note(List<string> notes, string format, params object[] args)
        {
            if (notes != null)
            {
                notes.Add(string.Format(CultureInfo.InvariantCulture, format, args));
            }
        }

        // The 12 tyre fit floats at 0x18 of a wheel model from its LOD 1 (the rule of CarPort.TireHeader, which the FM4 port runs on
        // an FM2 stage wheel): 0, 4, 5 tire x min, 1 inner_rim x min, 2, 3 inner_rim x max, 6 tire x min + 3 mm (bead seat), 7 tire
        // x max, 8, 9, 10 inner_rim radius, 11 tire radius. Returns the values written, or null without tire / inner_rim meshes.
        private static string WheelTireFitFromLod1(CarbinModel wheel)
        {
            float[] tire = null, rim = null;
            foreach (Section section in wheel.Sections)
            {
                double[] positions = null;
                foreach (SubSection sub in section.SubSections)
                {
                    bool isTire = IsTire(sub.Name);
                    if (sub.Lod != 1 || (!isTire && !string.Equals(sub.Name, "inner_rim", StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
                    }
                    positions = positions ?? Positions(section, section.Lod);
                    foreach (int index in sub.Indices)
                    {
                        if (index < 0 || index >= section.Lod.Count)
                        {
                            continue;
                        }
                        float x = (float) positions[index * 3];
                        float r = (float) Math.Sqrt((positions[(index * 3) + 1] * positions[(index * 3) + 1]) + (positions[(index * 3) + 2] * positions[(index * 3) + 2]));
                        float[] e = isTire ? tire : rim;
                        if (e == null)
                        {
                            e = new float[] { x, x, r };
                            if (isTire) tire = e; else rim = e;
                        }
                        e[0] = Math.Min(e[0], x);
                        e[1] = Math.Max(e[1], x);
                        e[2] = Math.Max(e[2], r);
                    }
                }
            }
            if (tire == null || rim == null)
            {
                return null;
            }
            float[] values = { tire[0], rim[0], rim[1], rim[1], tire[0], tire[0], tire[0] + 0.003f, tire[1], rim[2], rim[2], rim[2], tire[2] };
            for (int i = 0; i < 12; i++)
            {
                WriteF32(wheel.Head, 0x18 + (i * 4), values[i]);
            }
            return string.Join(" ", Array.ConvertAll(values, v => v.ToString("F4", CultureInfo.InvariantCulture)));
        }

        // The 924-byte header of every FM4 wheel model (fm2tofm4 wheelhdr, 420 type-3 wheels): the car model's CBaseCarModelData
        // fields from 0x48 (0x10, 0x10, emitter container 1 with 0 emitters, CDriverControls 3 with vector 1 = vector 13 =
        // 0 0 1 0, StartLOD 0, EndLOD 5, 15 gauges 0 0 0 0 / 0 1 0 0 / 1), the two floats, 0, 1, 0, 4, 4.
        private static byte[] Motorsport4WheelHead()
        {
            byte[] head = new byte[924];
            WriteBigEndian(head, 0x000, 3);
            for (int i = 0; i < 12; i++)
            {
                WriteF32(head, 0x18 + (i * 4), 3.4e38f);   // tyre fit: rebuilt by the port from LOD 1
            }
            WriteBigEndian(head, 0x048, 0x10);
            WriteBigEndian(head, 0x04C, 0x10);
            WriteBigEndian(head, 0x050, 1);
            WriteBigEndian(head, 0x058, 3);
            WriteF32(head, 0x05C + (1 * 16) + 8, 1f);
            WriteF32(head, 0x05C + (13 * 16) + 8, 1f);
            WriteBigEndian(head, 0x160, 5);
            for (int g = 0; g < CarGauges.Count; g++)
            {
                int o = 0x164 + (g * CarGauges.RecordSize);
                WriteF32(head, o + 20, 1f);
                WriteF32(head, o + 32, 1f);
            }
            WriteF32(head, 0x380, Motorsport4MeanWheelFloat0);
            WriteF32(head, 0x384, Motorsport4MeanWheelFloat1);
            WriteBigEndian(head, 0x38C, 1);
            WriteBigEndian(head, 0x394, 4);
            WriteBigEndian(head, 0x398, 4);
            return head;
        }
    }
}
