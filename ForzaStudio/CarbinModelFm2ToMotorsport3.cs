namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;
    using Microsoft.Xna.Framework;

    // DIRECT PORTS: an FM2 car model written in FM3's layout straight from the FM2 file, no FM4 form in between (user rule
    // 2026-12-10; prototype E:\DEV\fm4dev\DirectPorts\fm2tofm3, 2026-12-12). The old chain exported the FM2 model to OBJ and imported
    // it onto an FM4 donor's .carbin (Fm2Source), so FM4's geometry rules, the FM4 donor's wheel / undercarriage sections and an
    // estimated tangent frame reached FM3. FM3's car part is FM2's part one field after the other (measured on the Integra Mugen 02,
    // which both games have, and tools/010Templates):
    //   part physics (flag, mean vertex position, detach damage)  = FM3 Unk1c bytes 0..19 (wingrace 1.0 / 0.2 in both games)
    //   glass shards (version, vertices, index version, indices)  = FM3 Unk1c 20..27, A, AfterA, B
    //   HasTransparentMeshes                                       = FM3 VbTest1 high byte (glassF 1, body 0)
    //   meshes (material, LOD 1..5, strip 0xFFFF restarts, u16)    = FM3 subsections (same primitive and index buffer version 3)
    //   per-LOD transparent + opaque draw lists (part << 16 | mesh) = FM3's (10 lists in main files, 2 in close-ups)
    //   header: wheel lighting (4 x 16 floats), emitters (140 bytes, version 2), driver anchors (version 1: the first 6 of FM3's 16)
    // FM3's fixed words: section marker 2, VertexBuffer 2, mesh container 1, VertexBuffer_LOD0 2; subsection 000000020000000002,
    // MaterialIndex 0 + UnpackingData version 1 with zero offsets and unit scales, index buffer 3, mesh flags 0 (every FM3 car file).
    // Vertices: CarbinNeutralFm2 (FM2's 60 bytes) -> WriteMotorsport3Vertices (FM3's 40 bytes): position, UV0, normal, damage word and
    // normal change are FM2's own; the 4 light values = the first 4 of FM2's 16 x LightScale (as LightingFromMotorsport2), an open
    // panel's level where FM2 stores none (glass, interior); the frame Z axis FM2 lacks = -dP/dv of the faces' UVs in the normal's plane
    // (Motorsport3FaceAxes / Motorsport3AxisZ: what the FM3 -> FM4 converter builds for FM3 wheels).
    // FM2 has no LOD 0: the close-up files (_lod0 / _cockpit) are FM2's LOD 1 written as LOD 0 (the chain rebuilt them from LOD 1 too).
    public partial class CarbinModel
    {
        // One FM2 part to write: the model it is in, the part, the name it gets.
        public sealed class Fm2PartSource
        {
            public Fm2CarbinModel Model;
            public Fm2CarbinModel.Part Part;
            public string Name;

            // Optional: the part's meshes and neutral vertices already changed (an FM2 wheel fitted to the car's rim and tyre,
            // FittedMotorsport2WheelPart): written instead of the part's own, with bounds refitted to them.
            public IList<Fm2CarbinModel.Mesh> Meshes;
            public NeutralVertex[] Vertices;

            public Fm2PartSource(Fm2CarbinModel model, Fm2CarbinModel.Part part, string name)
            {
                this.Model = model;
                this.Part = part;
                this.Name = name;
            }
        }

        private static readonly byte[] Motorsport3Fixed56 = HexBytes("0000000000000001000000000000000000000000000000003F8000003F8000003F8000003F80000000000000000000003F8000003F800000");

        private static byte[] HexBytes(string hex)
        {
            byte[] result = new byte[hex.Length / 2];
            for (int i = 0; i < result.Length; i++)
            {
                result[i] = byte.Parse(hex.Substring(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            }
            return result;
        }

        // The kinds of FM3 file: main car file (LODs 1-5 in the Lod buffers, draw lists 1..5 at 0..4), close-up (_lod0 / _cockpit: LOD 1
        // written as LOD 0 in the Lod0 buffers, one list pair) and wheel file (both, 44-byte vertices, lists LOD 0..5 at 0..5).
        public const int Fm2ToMain = 0;
        public const int Fm2ToCloseUp = 1;
        public const int Fm2ToWheel = 2;

        public static CarbinModel Motorsport3FromMotorsport2(IList<Fm2PartSource> parts, bool closeUp, byte[] template, ICollection<string> keep, StringBuilder report)
        {
            return Motorsport3FromMotorsport2(parts, closeUp ? Fm2ToCloseUp : Fm2ToMain, template, keep, report);
        }

        // An FM3 file of that kind from FM2 parts, on an FM3 file of the same kind (template: its header, the word before the sections and
        // the trailer; of its sections only those named in keep stay, as they are, with their draw list entries). The header is the
        // template's until the caller puts the FM2 car's in (Motorsport3HeadFromMotorsport2).
        public static CarbinModel Motorsport3FromMotorsport2(IList<Fm2PartSource> parts, int kind, byte[] template, ICollection<string> keep, StringBuilder report, double lod0WheelRadius = 0)
        {
            CarbinModel model = new CarbinModel(template, true);
            bool lods = kind != Fm2ToCloseUp;
            bool lod0 = kind != Fm2ToMain;
            int pairs = (kind == Fm2ToMain) ? 5 : (kind == Fm2ToCloseUp) ? 1 : 6;
            int stride = (kind == Fm2ToWheel) ? 44 : 40;
            List<Section> kept = new List<Section>();
            List<List<uint>> lists = new List<List<uint>>();
            for (int l = 0; l < pairs * 2; l++)
            {
                lists.Add(new List<uint>());
            }
            Dictionary<int, int> keptIndex = new Dictionary<int, int>();
            for (int s = 0; s < model.Sections.Count; s++)
            {
                if (keep != null && keep.Contains(model.Sections[s].Name.ToLowerInvariant()))
                {
                    keptIndex[s] = kept.Count;
                    kept.Add(model.Sections[s]);
                }
            }
            List<uint[]> templateLists = new List<uint[]>(model.DrawLists);
            model.Sections.Clear();
            // FM2 part -> (section index, sub of each mesh at LODs 1-5, sub of each mesh as LOD 0)
            Dictionary<Fm2CarbinModel, Dictionary<int, int[][]>> written = new Dictionary<Fm2CarbinModel, Dictionary<int, int[][]>>();
            foreach (Fm2PartSource source in parts)
            {
                int[] subOfMesh, subOfMeshLod0;
                Section section = Motorsport3SectionFromMotorsport2(source, lods, lod0, stride, out subOfMesh, out subOfMeshLod0);
                if (section != null && lod0WheelRadius > 0 && section.Lod0 != null)
                {
                    string sized = model.SizeMotorsport2WheelLod0(section, lod0WheelRadius);
                    if (sized != null && report != null)
                    {
                        report.AppendLine(sized);
                    }
                }
                if (section == null)
                {
                    continue;
                }
                Dictionary<int, int[][]> map;
                if (!written.TryGetValue(source.Model, out map))
                {
                    map = new Dictionary<int, int[][]>();
                    written[source.Model] = map;
                }
                map[source.Model.Parts.IndexOf(source.Part)] = new int[][] { new int[] { model.Sections.Count }, subOfMesh, subOfMeshLod0 };
                model.Sections.Add(section);
            }
            // Draw lists in the FM2 model's order: FM2 LOD l (lists l-1 / LodCount + l-1) -> FM3's list of that LOD; FM2's LOD 1 lists
            // again for LOD 0 (close-up and wheel files).
            foreach (KeyValuePair<Fm2CarbinModel, Dictionary<int, int[][]>> pair in written)
            {
                Fm2CarbinModel fm2 = pair.Key;
                for (int target = 0; target < pairs; target++)
                {
                    int fm3Lod = (kind == Fm2ToMain) ? target + 1 : target;
                    int fm2Lod = (fm3Lod == 0) ? 1 : fm3Lod;
                    for (int pass = 0; pass < 2; pass++)
                    {
                        int from = (pass * fm2.LodCount) + fm2Lod - 1;
                        if (fm2Lod > fm2.LodCount || from >= fm2.DrawLists.Count)
                        {
                            continue;
                        }
                        foreach (uint entry in fm2.DrawLists[from])
                        {
                            int[][] at;
                            int mesh = (int) (entry & 0xFFFF);
                            if (!pair.Value.TryGetValue((int) (entry >> 16), out at))
                            {
                                continue;
                            }
                            int[] subs = (fm3Lod == 0) ? at[2] : at[1];
                            if (mesh < subs.Length && subs[mesh] >= 0)
                            {
                                lists[(pass * pairs) + target].Add(((uint) at[0][0] << 16) | (uint) subs[mesh]);
                            }
                        }
                    }
                }
            }
            foreach (KeyValuePair<int, int> pair in keptIndex)
            {
                int index = model.Sections.Count;
                model.Sections.Add(kept[pair.Value]);
                for (int l = 0; l < templateLists.Count && l < lists.Count; l++)
                {
                    foreach (uint entry in templateLists[l])
                    {
                        if ((int) (entry >> 16) == pair.Key)
                        {
                            lists[l].Add(((uint) index << 16) | (entry & 0xFFFF));
                        }
                    }
                }
            }
            model.DrawLists.Clear();
            foreach (List<uint> list in lists)
            {
                model.DrawLists.Add(list.ToArray());
            }
            if (report != null)
            {
                report.AppendFormat(CultureInfo.InvariantCulture, "{0} FM2 part(s) written in FM3's layout{1}{2}\r\n", model.Sections.Count - kept.Count,
                    (kind == Fm2ToCloseUp) ? " (LOD 1 as LOD 0)" : (kind == Fm2ToWheel) ? " (LODs 1-5, LOD 1 again as LOD 0)" : "",
                    (kept.Count > 0) ? ", kept from the FM3 file: " + string.Join(" ", kept.ConvertAll(delegate(Section k) { return k.Name; }).ToArray()) : "");
            }
            return model;
        }


        // An FM2 wheel's LOD 0 sized as FM3 draws a stock wheel (the rule of SizeWheelLod0ForMotorsport3, CarbinModelToMotorsport3.cs:
        // largest rim radius 1.085 x the nominal rim, 251 FM3 stock wheels, band 1.06 - 1.11 left alone; FM2 rims are modelled smaller,
        // 0.958 on the AB Flug RX-7). The radius is measured on the LOD 0 meshes other than the tire (FM2 wheels carry their tire;
        // FM3's LOD 0 has none). Y and Z scaled about the axis, X (width) kept; the buffer is rewritten. Returns a report line or null.
        private string SizeMotorsport2WheelLod0(Section section, double target)
        {
            NeutralVertex[] vertices = ReadNeutral(section, true);
            double radius = 0;
            foreach (SubSection sub in section.SubSections)
            {
                if (sub.Lod != 0 || sub.Name.IndexOf("tire", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    continue;
                }
                foreach (int index in sub.Indices)
                {
                    if (index >= 0 && index < vertices.Length)
                    {
                        double[] p = vertices[index].Position;
                        radius = Math.Max(radius, Math.Sqrt((p[1] * p[1]) + (p[2] * p[2])));
                    }
                }
            }
            double nominal = target / 1.085;
            if (radius < 1e-6 || (radius / nominal >= 1.06 && radius / nominal <= 1.11))
            {
                return null;
            }
            double fit = target / radius;
            foreach (NeutralVertex v in vertices)
            {
                v.Position[1] *= fit;
                v.Position[2] *= fit;
            }
            section.Lod0 = WriteMotorsport3Vertices(section, vertices, 44, null, null);
            return string.Format(CultureInfo.InvariantCulture, "lod0 rim sized for FM3: radius {0:0.0000} ({1:0.000} x the nominal rim) -> {2:0.0000} (1.085 x, as FM3's stock wheels), scale {3:0.000} about the axis (tire included)",
                radius, radius / nominal, target, fit);
        }

        // One FM3 section from one FM2 part (null when nothing is written). lods: FM2's LOD 1-5 meshes into the Lod buffer; lod0: FM2's
        // LOD 1 meshes again as LOD 0 into the Lod0 buffer (vertices compacted, indices renumbered); stride 40 (car part) or 44
        // (wheel file). subOfMesh / subOfMeshLod0: FM2 mesh index -> subsection index (-1 = not written). In a wheel file FM3 puts the
        // LOD 0 subsections first (wheel_black, rim...), as here.
        private static Section Motorsport3SectionFromMotorsport2(Fm2PartSource source, bool lods, bool lod0, int stride, out int[] subOfMesh, out int[] subOfMeshLod0)
        {
            Fm2CarbinModel.Part part = source.Part;
            IList<Fm2CarbinModel.Mesh> meshes = source.Meshes ?? part.Meshes;
            subOfMesh = new int[meshes.Count];
            subOfMeshLod0 = new int[meshes.Count];
            NeutralVertex[] all = source.Vertices ?? source.Model.ReadNeutral(part);
            foreach (NeutralVertex v in all)
            {
                Motorsport3LightFromMotorsport2(v);
            }
            Section section = new Section();
            section.Name = source.Name;
            List<SubSection> subs = new List<SubSection>();
            List<NeutralVertex> lod0Vertices = new List<NeutralVertex>();
            for (int pass = 0; pass < 2; pass++)
            {
                bool zero = pass == 0;
                if ((zero && !lod0) || (!zero && !lods))
                {
                    continue;
                }
                int[] newIndex = new int[all.Length];
                for (int i = 0; i < all.Length; i++)
                {
                    newIndex[i] = zero ? -1 : i;
                }
                for (int m = 0; m < meshes.Count; m++)
                {
                    Fm2CarbinModel.Mesh mesh = meshes[m];
                    if (zero)
                    {
                        subOfMeshLod0[m] = -1;
                    }
                    else
                    {
                        subOfMesh[m] = -1;
                    }
                    if (zero && mesh.Lod != 1)
                    {
                        continue;
                    }
                    SubSection sub = new SubSection();
                    sub.Pre5 = (byte[]) Motorsport3SubHead.Clone();
                    sub.Fixed36 = new byte[0];
                    sub.Name = mesh.MaterialName;
                    sub.Lod = zero ? 0u : mesh.Lod;
                    sub.IndexType = mesh.Primitive;
                    sub.Fixed56 = (byte[]) Motorsport3Fixed56.Clone();
                    sub.Three = 3;
                    sub.IndexSize = mesh.IndexSize;
                    sub.Tail = new byte[4];
                    foreach (int index in mesh.Indices)
                    {
                        bool restart = (mesh.IndexSize == 2) ? index == 0xFFFF : (uint) index == 0xFFFFFFFF;
                        if (restart || index < 0 || index >= all.Length)
                        {
                            sub.Indices.Add(index);
                            continue;
                        }
                        if (newIndex[index] < 0)
                        {
                            newIndex[index] = lod0Vertices.Count;
                            lod0Vertices.Add(all[index]);
                        }
                        sub.Indices.Add(newIndex[index]);
                    }
                    if (zero)
                    {
                        subOfMeshLod0[m] = subs.Count;
                    }
                    else
                    {
                        subOfMesh[m] = subs.Count;
                    }
                    subs.Add(sub);
                }
            }
            if (!lod0)
            {
                for (int m = 0; m < meshes.Count; m++)
                {
                    subOfMeshLod0[m] = -1;
                }
            }
            if (!lods)
            {
                for (int m = 0; m < meshes.Count; m++)
                {
                    subOfMesh[m] = -1;
                }
            }
            if (subs.Count == 0)
            {
                return null;
            }
            section.SubSections = subs;
            section.Marker = new byte[] { 0, 0, 0, 2 };
            section.Bounds = (float[]) part.Bounds.Clone();
            if (source.Vertices != null && all.Length > 0)
            {
                // fitted vertices (moved past FM2's bounds): origin and symmetric bounds of what is written, as the game's sections
                double[] min = { double.MaxValue, double.MaxValue, double.MaxValue };
                double[] max = { double.MinValue, double.MinValue, double.MinValue };
                foreach (NeutralVertex v in all)
                {
                    for (int c = 0; c < 3; c++)
                    {
                        min[c] = Math.Min(min[c], v.Position[c]);
                        max[c] = Math.Max(max[c], v.Position[c]);
                    }
                }
                float[] origin, half;
                SymmetricBounds(min, max, out origin, out half);
                for (int c = 0; c < 3; c++)
                {
                    section.Bounds[c] = origin[c];
                    section.Bounds[3 + c] = -half[c];
                    section.Bounds[6 + c] = half[c];
                }
            }
            section.Unk1c = new byte[28];
            Buffer.BlockCopy(part.Physics, 0, section.Unk1c, 0, Math.Min(20, part.Physics.Length));
            WriteBigEndian(section.Unk1c, 20, part.GlassVersion);
            WriteBigEndian(section.Unk1c, 24, part.GlassVertexListVersion);
            section.ACount = (uint) (part.GlassVertices.Length / 16);
            section.A = (byte[]) part.GlassVertices.Clone();
            section.AfterA = new byte[4];
            WriteBigEndian(section.AfterA, 0, part.GlassIndexListVersion);
            section.BCount = (uint) (part.GlassIndices.Length / 2);
            section.B = (byte[]) part.GlassIndices.Clone();
            section.Pre = new byte[0];
            section.VbTest1 = (part.HasTransparentMeshes != 0) ? 0x01000000u : 0u;
            section.VbTest2 = 0x01000000u;
            section.PostName = new byte[] { 0, 0, 0, 2 };
            section.AfterLod = new byte[] { 0, 0, 0, 1 };
            section.AfterSubs = new byte[] { 0, 0, 0, 2 };
            section.Post9 = new byte[0];
            section.Mid = new byte[0];
            section.DamageLod = new Table();
            section.DamageLod0 = new Table();
            section.Lod = lods ? Motorsport3BufferFromMotorsport2(section, all, stride, false) : new VertexBuffer();
            section.Lod0 = lod0 ? Motorsport3BufferFromMotorsport2(section, lod0Vertices.ToArray(), stride, true) : new VertexBuffer();
            return section;
        }

        // The FM3 buffer of neutral vertices, with the frame Z axis FM2 does not store taken from the faces' UVs of the subsections of
        // that buffer (the written UV halves, as FM3's own wheels are read: Motorsport3FaceAxes / Motorsport3AxisZ). 44-byte wheel
        // vertices store no axis: written once.
        private static VertexBuffer Motorsport3BufferFromMotorsport2(Section section, NeutralVertex[] vertices, int stride, bool lod0)
        {
            VertexBuffer buffer = WriteMotorsport3Vertices(section, vertices, stride, null, null);
            if (stride != 40 || vertices.Length == 0)
            {
                return buffer;
            }
            double[] positions = new double[vertices.Length * 3];
            for (int i = 0; i < vertices.Length; i++)
            {
                for (int c = 0; c < 3; c++)
                {
                    positions[(i * 3) + c] = vertices[i].Position[c];
                }
            }
            Vector3[] bitangents = Motorsport3FaceAxes(section, buffer, positions, lod0);
            for (int i = 0; i < vertices.Length; i++)
            {
                vertices[i].AxisZ = Motorsport3AxisZ(vertices[i].Normal, bitangents[i]);
            }
            return WriteMotorsport3Vertices(section, vertices, stride, null, null);
        }

        // FM3's 4 baked light values from FM2's 16: the first 4 (bands 0-1) x LightScale, the rule LightingFromMotorsport2 applies
        // vertex by vertex in the chain. A vertex FM2 left unlit (all 16 zero: glass, interior) gets an open panel's level facing
        // its way (WriteTail's FM4 / FM3 rule), as the chain's OBJ import gave it.
        private static void Motorsport3LightFromMotorsport2(NeutralVertex v)
        {
            bool any = false;
            if (v.Lighting16 != null)
            {
                for (int k = 0; k < 16; k++)
                {
                    any = any || v.Lighting16[k] != 0;
                }
            }
            if (any)
            {
                for (int k = 0; k < 4; k++)
                {
                    v.Light[k] = Math.Max(-1.0, Math.Min(1.0, v.Lighting16[k] * LightScale));
                }
                return;
            }
            Vector3 d = (v.Normal.LengthSquared() > 1e-12f) ? Vector3.Normalize(v.Normal) : Vector3.UnitY;
            float facing = Math.Max(0f, Math.Min(1f, (d.Y + 1f) / 1.25f));
            float level = 0.50f + (0.33f * facing);
            float length = Math.Max(0f, Math.Min(1f, (1.24f * level) - 0.07f));
            v.Light[0] = level;
            v.Light[1] = -d.Y * length;
            v.Light[2] = d.Z * length;
            v.Light[3] = -d.X * length;
        }

        // FM3's header for a car file built from FM2 (fm3Head = the FM3 template file's own): FM3's layout (body version 1, wheel lighting,
        // ModelSettings 13 / shader 11, emitters, driver controls version 3, then StartLOD..bones = the template's 0xA8 bytes) with
        // the FM2 car's own wheel lighting and emitters (main file only: FM3's close-up files have none) and its 6 driver anchors
        // (wheel position / axis, hands, seat, shifter) as vectors 0-5 and as the LOD 0 points 12-15 (the close-ups are FM2's LOD 1);
        // the LOD 0 grips 6-11 are the template's moved with the steering wheel (CockpitRig's rule). Returns null when the template
        // header is not FM3's layout.
        public static byte[] Motorsport3HeadFromMotorsport2(byte[] fm3Head, Fm2CarbinModel fm2, bool main, StringBuilder report)
        {
            if (fm3Head == null || fm3Head.Length < 0x114 || ReadU32(fm3Head, 0x104) != 0xD || ReadU32(fm3Head, 0x108) != 0xB)
            {
                return null;
            }
            int records = (int) ReadU32(fm3Head, 0x110);
            int driver = 0x114 + (records * 140);
            if (fm3Head.Length != driver + 0x1AC || ReadU32(fm3Head, driver) != 3)
            {
                return null;
            }
            List<byte[]> emitters = new List<byte[]>();
            if (main)
            {
                emitters.AddRange(fm2.Emitters);
            }
            else
            {
                for (int i = 0; i < records; i++)
                {
                    byte[] record = new byte[140];
                    Buffer.BlockCopy(fm3Head, 0x114 + (i * 140), record, 0, 140);
                    emitters.Add(record);
                }
            }
            byte[] head = new byte[0x114 + (emitters.Count * 140) + 0x1AC];
            Buffer.BlockCopy(fm3Head, 0, head, 0, 0x114);
            if (main && fm2.WheelLighting.Length == 0x100)
            {
                Buffer.BlockCopy(fm2.WheelLighting, 0, head, 4, 0x100);
            }
            WriteBigEndian(head, 0x110, (uint) emitters.Count);
            for (int i = 0; i < emitters.Count; i++)
            {
                Buffer.BlockCopy(emitters[i], 0, head, 0x114 + (i * 140), 140);
            }
            int at = 0x114 + (emitters.Count * 140);
            Buffer.BlockCopy(fm3Head, driver, head, at, 0x1AC);
            // FM3 keeps the LOD 1-5 points (vectors 0-5) in the main file and the LOD 0 ones (6-15) in the cockpit file, the others zero
            // (Integra Mugen 02: main 0-5 = FM2's 6 anchors to the digit, 6-15 zero; cockpit 0-5 zero, 6-15 set).
            byte[] anchors = fm2.DriverAnchors;
            int v = at + 4;
            if (main && anchors != null && anchors.Length >= 96)
            {
                Buffer.BlockCopy(anchors, 0, head, v, 96);
                float[] wheel = ReadVec4(head, v);
                if (report != null)
                {
                    report.AppendFormat(CultureInfo.InvariantCulture, "driver points LOD 1-5: the FM2 model's 6 anchors (wheel {0:0.####}, {1:0.####}, {2:0.####})\r\n", wheel[0], wheel[1], wheel[2]);
                }
            }
            float[] templateWheel = ReadVec4(head, v + (12 * 16));
            if (!main && anchors != null && anchors.Length >= 96 && (templateWheel[0] != 0 || templateWheel[1] != 0 || templateWheel[2] != 0))
            {
                float[] oldWheel = templateWheel;
                Buffer.BlockCopy(anchors, 0, head, v + (12 * 16), 32);          // LOD 0 steering pivot + axis = FM2's vectors 0, 1
                Buffer.BlockCopy(anchors, 64, head, v + (14 * 16), 32);         // LOD 0 seat + shifter = FM2's vectors 4, 5
                float[] newWheel = ReadVec4(head, v + (12 * 16));
                for (int g = 6; g < 12; g++)
                {
                    float[] grip = ReadVec4(head, v + (g * 16));
                    for (int c = 0; c < 3; c++)
                    {
                        grip[c] += newWheel[c] - oldWheel[c];
                    }
                    WriteVec4(head, v + (g * 16), grip);
                }
                if (report != null)
                {
                    report.AppendFormat(CultureInfo.InvariantCulture, "driver points LOD 0: the FM2 model's wheel, axis, seat, shifter (wheel {0:0.####}, {1:0.####}, {2:0.####}); LOD 0 grips = the FM3 file's moved {3:0.####}, {4:0.####}, {5:0.####}\r\n",
                        newWheel[0], newWheel[1], newWheel[2], newWheel[0] - oldWheel[0], newWheel[1] - oldWheel[1], newWheel[2] - oldWheel[2]);
                }
            }
            return head;
        }
    }
}
