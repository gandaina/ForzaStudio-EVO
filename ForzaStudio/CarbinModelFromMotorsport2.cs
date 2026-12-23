namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using Microsoft.Xna.Framework;

    // DIRECT PORTS (docs/DIRECT_PORTS.md, user rule 2026-12-10): FM2 -> FM4 car model without an FM4 donor model. The FM2
    // main .carbin (LODs 1-5, no LOD 0) is written as an FM4 main .carbin (type 2) from the FM2 file's own data, through the
    // neutral vertex (CarbinNeutralFm2.cs ReadNeutral). Prototype + measurements: E:\DEV\fm4dev\DirectPorts\fm2tofm4 (README.md).
    //
    // FM2 and FM4 are two forms of the same object tree (CarbinFormat.cs, docs/CARBIN_ALL_GAMES.md), so most fields map 1:1:
    //   part             -> section, same order (emitter parent numbers and draw list entries stay valid)
    //   mesh             -> subsection, same order: material name (FM2's own; the port's material step, CarPort.ConvertModel /
    //                       the material review, renames it as for every source), LOD, primitive (6 strip / 4 list), indices
    //                       (FM2's are part-relative = FM4's section-relative, restart 0xFFFF in both)
    //   Bounds           FM2's (origin, min, max; symmetric in all 2342 FM2 parts like FM4's); grown as the FM3 converter does
    //                    when a vertex lies outside (Escapes / GrowBounds)
    //   Physics (20 B)   = CCarPartData's first five floats: float 0 FM4's 1.0 (every FM4 section, CarbinValidator), floats
    //                    1-3 the mean vertex position minus the origin (FM4's rule, = FM2's own value), float 4 FM2's detach
    //   glass shards     FM2's GlassVertices / GlassIndices as they are (same layout, car space, vec4 + u16 triangles)
    //   flag (Pre[0])    FM2's HasTransparentMeshes (equal to FM4's on 2207 of 2218 parts of the 79 cars both games have);
    //                    ToBytes then applies FixTransparentPartFlags / FixDrawListPasses like on every model
    //   draw lists       FM2's (LOD count, transparent lists then opaque, entry = part << 16 | mesh)
    //   emitters         FM2's 140-byte records (version 2 type 0 like FM4's, bytes 12..139 equal on 52 of 77 cars)
    //   driver controls  vectors 0-5 = FM2's six anchors (equal or within 10 cm on 67 of 79 cars); 6-15 as every FM4 main
    //                    model holds them (zero, vector 13 = 0 0 1 0: 313 / 313 FM4 main models)
    // Vertex (FM4 32 bytes, from the neutral vertex):
    //   position         Encode around the section's bounds (FM4 S16 quantisation)
    //   UV set 0         FM2's (neutral = FM4 meaning, carbon fibre tiling in the UV) as u16 with each mesh group's
    //                    offset / range (the groups of meshes sharing vertices, as the FM3 converter's Motorsport3UvGroups)
    //   UV set 1         FM2 has none (its +12 is 0 in every file): 0, range 0
    //   tangent frame    FM2 stores none: normal = FM2's, Z axis = -dP/dv from the faces' UVs (Motorsport3FaceAxes /
    //                    Motorsport3AxisZ / WriteFrame: the FM3 wheel / brake rule, the same fallback without UVs)
    //   baked light      the first 4 of FM2's 16 values x LightScale (CarbinModelLighting.cs: FM4's 4 = bands 0-1 of FM2's
    //                    PRT vector, the rule LightingFromMotorsport2 already applied); vertices FM2 leaves unlit (all 16
    //                    zero: glass, interior) get the open-panel estimate (WriteTail), as LightingFromMotorsport2 left them
    //   damage           FM2's word as stored (FM2 words are FM4 morph words, DamageWords.cs) in the Morph table; a part
    //                    deforms (HasMorphs) when any vertex has a word other than 000003FF (the FM3 rule)
    //   normal change    FM2's +24 has no FM4 slot (dropped, as FM4 / FH sources have none)
    // Header fields FM2 does not have (FM4 constants / means, measured on the 313 FM4 main models, fm2tofm4 survey):
    //   0x004 wheel light 4 x (4 floats; FM4 keeps the bands 0-1 of each wheel there, the other 12 floats of each row are
    //                    leftover memory): FM4's mean over its 313 cars (FM2's 16 per wheel do not give them: see README);
    //   0x104 5 vec4     zero (313 / 313); gauges 15 x (0 0 0 0, 0 1 0 0, 1) (313 / 313 main models); the two floats after
    //                    the gauges: FM4's mean -0.339 / 0.6783 (sd 0.0025 / 0.0052, no relation to the car's size found);
    //   StartLOD 1, EndLOD 5, word 1, BoneMappingTable 1 0, last 8 bytes 00000004 00000004 (313 / 313).
    public partial class CarbinModel
    {
        // FM4 means over the 313 main models of the game (fm2tofm4 dump2, 2026-12-12): per wheel row the 4 values at 0x004.
        private static readonly float[] Motorsport4MeanWheelLight =
        {
            0.9836f, 1.1324f, 0.0989f, -0.4106f,
            0.9823f, 1.1311f, 0.0890f, 0.4121f,
            0.9790f, 1.1230f, -0.1038f, 0.4129f,
            0.9728f, 1.1230f, -0.0896f, -0.4047f,
        };

        private const float Motorsport4MeanFloat0 = -0.339f;
        private const float Motorsport4MeanFloat1 = 0.6783f;

        // An empty model (the direct writers fill it).
        private CarbinModel()
        {
        }

        // The FM4 main model (type 2) of an FM2 car body. stockWheel: the FM2 model of the car's stock wheel (Media\wheels, FM2
        // StockWheelID; null: none): its "wheel" part becomes the main model's "wheel" section, the part every FM4 and FM3 main model
        // holds (the stock wheel at the origin, LODs 1-5: on the Supra RZ the same bounds and meshes as the wheel zip's model)
        // and FM2 car models never have. notes: one line per rule that changed something.
        public static CarbinModel FromMotorsport2(Fm2CarbinModel source, Fm2CarbinModel stockWheel, List<string> notes)
        {
            return MainFromMotorsport2(source, stockWheel, notes, false, null);
        }

        // The FH main model (type 5) of an FM2 car body, written directly in FH's layout (direct ports into FH 2026-12-12, prototype
        // E:\DEV\fm4dev\DirectPorts\toFH1\srcfm3fm2): the same parts, meshes, draw lists, bounds, glass shards, emitters, driver
        // anchors, light and frame rules as FromMotorsport2, with FH's words (PostName / AfterSubs / Mid / Post9 3, subsection 4),
        // 28-byte vertices (CarbinModelToHorizon.EncodeVertex24 from the neutral vertex, baked light x 127), FH damage words
        // (2 x the FM2 move), the header fields 0..0x154 FM4 and FH share (FM2 has no counterpart: the means / constants above)
        // + the FH light block (lightBlock: HorizonLightRecords.LightBlockFrom(source, year); null = none) + format word 0x11.
        // FM2 has no LOD 0 / cockpit / brakes: none are written (like for like). Returned re-read with content IDs.
        public static CarbinModel HorizonFromMotorsport2(Fm2CarbinModel source, Fm2CarbinModel stockWheel, byte[] lightBlock, List<string> notes)
        {
            CarbinModel model = MainFromMotorsport2(source, stockWheel, notes, true, lightBlock);
            return CarbinModelToHorizon.WithContentIds(model.ToBytes());
        }

        private static CarbinModel MainFromMotorsport2(Fm2CarbinModel source, Fm2CarbinModel stockWheel, List<string> notes, bool horizon, byte[] lightBlock)
        {
            if (source.HeaderVersion != 2)
            {
                throw new NotSupportedException("Only an FM2 car body (.carbin header 2) becomes a main model.");
            }
            CarbinModel model = new CarbinModel();
            model.Type = horizon ? 5u : 2u;
            if (horizon)
            {
                model.MarkHorizonLayout();
            }
            int grown = 0, unlit = 0, deformable = 0, vertices = 0;
            foreach (Fm2CarbinModel.Part part in source.Parts)
            {
                Section section = SectionFromMotorsport2(source, part, horizon, ref grown, ref unlit, ref deformable);
                vertices += section.Lod.Count;
                model.Sections.Add(section);
            }
            // draw lists: FM2's (same part / mesh numbers)
            foreach (List<uint> list in source.DrawLists)
            {
                model.DrawLists.Add(list.ToArray());
            }
            string wheelNote = AddMotorsport2Wheel(model, stockWheel, horizon, ref grown, ref unlit, ref deformable);
            model.Head = Motorsport4HeadFromMotorsport2(source, model.DrawLists.Count / 2);
            if (horizon)
            {
                // FH: the same fields 0..0x154, then the light block, then the format word 0x11 (CarbinModelToHorizon.HorizonHead)
                model.Head = CarbinModelToHorizon.HorizonHead(2, model.Head, lightBlock, null);
            }
            model.BeforeSections = new byte[] { 0, 0, 0, 1 };
            model.Trailer = new byte[] { 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0 };
            if (notes != null)
            {
                notes.Add(string.Format(CultureInfo.InvariantCulture,
                    "FM2 model written directly in {5} form: {0} parts, {1} vertices, {2} deformable parts; baked light = the FM2 vertices' own (first 4 of 16 x {3:0.###}), {4} vertices FM2 leaves unlit got the open-panel estimate; tangent frames from the faces' UVs",
                    model.Sections.Count, vertices, deformable, LightScale, unlit, horizon ? "FH" : "FM4"));
                notes.Add(string.Format(CultureInfo.InvariantCulture,
                    "header: {0} exhaust emitters and the LOD 1..5 driver anchors from the FM2 model; wheel light and the 2 floats after the gauges = FM4's mean over its cars (FM2 has no counterpart){1}",
                    source.Emitters.Count, horizon ? string.Format(CultureInfo.InvariantCulture, "; FH light block: {0} records from the FM2 lamp parts", (lightBlock == null || lightBlock.Length < 4) ? 0 : (lightBlock.Length - 4) / 0x20) : ""));
                if (wheelNote != null)
                {
                    notes.Add(wheelNote);
                }
                if (grown > 0)
                {
                    notes.Add(grown + " part(s) with vertices outside their FM2 bounds: bounds grown so FM4's position encoding keeps them");
                }
            }
            return model;
        }

        // The stock wheel's "wheel" part as the last section, its meshes added to the draw lists of their LOD and pass as the
        // wheel model lists them (FM2 wheels: one part "wheel", LODs 1-5, 10 draw lists like the car's).
        private static string AddMotorsport2Wheel(CarbinModel model, Fm2CarbinModel stockWheel, bool horizon, ref int grown, ref int unlit, ref int deformable)
        {
            if (stockWheel == null)
            {
                return null;   // Copy Part: the parts only
            }
            int part = stockWheel.Parts.FindIndex(delegate(Fm2CarbinModel.Part p) { return string.Equals(p.Name, "wheel", StringComparison.OrdinalIgnoreCase) && p.Meshes.Count > 0; });
            if (part < 0)
            {
                return "main model: the FM2 stock wheel has no \"wheel\" part, none added";
            }
            if (model.Find("wheel") != null)
            {
                return "main model: the FM2 car has its own \"wheel\" part, the stock wheel is not added";
            }
            Section section = SectionFromMotorsport2(stockWheel, stockWheel.Parts[part], horizon, ref grown, ref unlit, ref deformable);
            section.Name = "wheel";
            int index = model.Sections.Count;
            model.Sections.Add(section);
            int lists = Math.Min(model.DrawLists.Count, stockWheel.DrawLists.Count);
            int added = 0;
            for (int l = 0; l < lists; l++)
            {
                List<uint> list = new List<uint>(model.DrawLists[l]);
                foreach (uint entry in stockWheel.DrawLists[l])
                {
                    if ((int) (entry >> 16) == part)
                    {
                        list.Add(((uint) index << 16) | (entry & 0xFFFF));
                        added++;
                    }
                }
                model.DrawLists[l] = list.ToArray();
            }
            return string.Format(CultureInfo.InvariantCulture, "main model: \"wheel\" part = the FM2 stock wheel's own ({0} meshes, {1} vertices, {2} draw list entries)", section.SubSections.Count, section.Lod.Count, added);
        }

        private static Section SectionFromMotorsport2(Fm2CarbinModel source, Fm2CarbinModel.Part part, bool horizon, ref int grown, ref int unlit, ref int deformable)
        {
            return SectionFromMotorsport2(part, part.Meshes, source.ReadNeutral(part), false, horizon, ref grown, ref unlit, ref deformable);
        }

        // meshes / lod: the part's meshes and neutral vertices, or edited copies of them (the wheel writer). refitBounds: the
        // vertices moved, so the bounds are the game's (symmetric about the AABB centre, GrowBounds) rather than FM2's.
        private static Section SectionFromMotorsport2(Fm2CarbinModel.Part part, IList<Fm2CarbinModel.Mesh> meshes, NeutralVertex[] lod, bool refitBounds, ref int grown, ref int unlit, ref int deformable)
        {
            return SectionFromMotorsport2(part, meshes, lod, refitBounds, false, ref grown, ref unlit, ref deformable);
        }

        // horizon: FH's layout (words 3, subsection 4, 28-byte vertices from the neutral vertex, FH damage words), else FM4's.
        private static Section SectionFromMotorsport2(Fm2CarbinModel.Part part, IList<Fm2CarbinModel.Mesh> meshes, NeutralVertex[] lod, bool refitBounds, bool horizon, ref int grown, ref int unlit, ref int deformable)
        {
            byte version = (byte) (horizon ? 3 : 2);
            Section section = new Section();
            section.Marker = new byte[] { 0, 0, 0, 5 };
            Array.Copy(part.Bounds, section.Bounds, 9);
            section.Name = part.Name;
            // glass shards: FM2's own, same layout
            section.ACount = (uint) (part.GlassVertices.Length / 16);
            section.A = (byte[]) part.GlassVertices.Clone();
            section.AfterA = new byte[] { 0, 0, 0, 1 };
            section.BCount = (uint) (part.GlassIndices.Length / 2);
            section.B = (byte[]) part.GlassIndices.Clone();
            section.Pre = new byte[] { (byte) (part.HasTransparentMeshes != 0 ? 1 : 0), 0, 0, 0 };
            section.VbTest1 = 0;            // Pre[1..3] + this = u32 0; then TSubModel version 1
            section.VbTest2 = 0x01000000;   // ... and the u32 name length's high bytes (names < 256 bytes)
            section.PostName = new byte[] { 0, 0, 0, version };
            section.AfterLod = new byte[] { 0, 0, 0, 1 };
            section.AfterSubs = new byte[] { 0, 0, 0, version };
            section.Mid = new byte[] { 0, 0, 0, version };
            foreach (Fm2CarbinModel.Mesh mesh in meshes)
            {
                SubSection sub = new SubSection();
                sub.Pre5 = new byte[] { 0, 0, 0, 3, 0 };   // CCarMaterialData version 3, RemoveFromShadow 0 (FM2 has no such flag)
                sub.Uv = new float[8];
                sub.Fixed36 = new byte[0x24];
                sub.Fixed36[0x23] = 2;                      // CCarMeshBase version 2
                sub.Name = mesh.MaterialName;
                sub.Lod = mesh.Lod;
                sub.IndexType = mesh.Primitive;
                sub.Fixed56 = new byte[56];                 // MaterialIndex 0, UnpackingData version 1 and the identity
                WriteBigEndian(sub.Fixed56, 4, 1);
                foreach (int at in new int[] { 24, 28, 32, 36, 48, 52 })
                {
                    WriteF32(sub.Fixed56, at, 1f);
                }
                sub.Three = horizon ? 4u : 3u;
                sub.IndexSize = 2;
                sub.Indices = new List<int>(mesh.Indices);
                sub.Tail = new byte[4];
                section.SubSections.Add(sub);
            }

            double[] positions = new double[lod.Length * 3];
            for (int i = 0; i < lod.Length; i++)
            {
                Array.Copy(lod[i].Position, 0, positions, i * 3, 3);
            }
            if (lod.Length > 0 && refitBounds)
            {
                GrowBounds(section, positions, new double[0]);
            }
            else if (lod.Length > 0 && (Scale(section.Bounds) < 1e-9 || Escapes(section.Bounds, positions)))
            {
                GrowBounds(section, positions, new double[0]);
                grown++;
            }
            bool deforms = false;
            foreach (NeutralVertex v in lod)
            {
                deforms |= v.DamageWord != 0x3FF;
            }
            if (!deforms)
            {
                foreach (NeutralVertex v in lod)
                {
                    v.Deforms = false;
                }
            }
            else
            {
                deformable++;
            }
            foreach (NeutralVertex v in lod)
            {
                if (!LightFromMotorsport2(v))
                {
                    unlit++;
                }
            }
            if (horizon)
            {
                section.Lod = WriteHorizonVerticesFromNeutral(section, lod, false);
                section.DamageLod = deforms ? HorizonDamageTable(lod) : new Table();
            }
            else
            {
                Table morph;
                section.Lod = WriteMotorsport4Vertices(section, lod, false, out morph);
                section.DamageLod = deforms ? morph : new Table();
            }
            section.Lod0 = new VertexBuffer();
            section.DamageLod0 = new Table();
            section.Post9 = new byte[] { 0, 0, 0, 1, (byte) (deforms ? 1 : 0), 0, 0, 0, version };

            // CCarPartData: 1.0, the mean vertex position minus the origin (FM4's rule: UpdateCentroid), FM2's detach value,
            // GlassParticles version 1, Vertices container version 1
            section.Unk1c = new byte[0x1c];
            WriteF32(section.Unk1c, 0, 1f);
            WriteF32(section.Unk1c, 16, ReadF32(part.Physics, 16));
            WriteBigEndian(section.Unk1c, 20, 1);
            WriteBigEndian(section.Unk1c, 24, 1);
            UpdateCentroid(section);
            return section;
        }

        // Neutral Light[] of an FM2 vertex: the first 4 of its 16 values x LightScale (the FM4 / FM3 S16 meaning). False when
        // FM2 leaves the vertex unlit (all 16 values 0): Light[] is then NaN and the FM4 writer puts the open-panel estimate.
        internal static bool LightFromMotorsport2(NeutralVertex v)
        {
            bool lit = false;
            if (v.Lighting16 != null)
            {
                foreach (double value in v.Lighting16)
                {
                    lit |= value != 0;
                }
            }
            for (int k = 0; k < 4; k++)
            {
                v.Light[k] = lit ? Math.Max(-1.0, Math.Min(1.0, v.Lighting16[k] * LightScale)) : double.NaN;
            }
            return lit;
        }

        // FM4 32-byte vertices of one buffer of 'section' from neutral vertices; the subsections (topology) must already be in
        // place: they give the UV groups (offset / range written into their Uv) and the faces of the tangent frames. morph: the
        // damage words (4 bytes per vertex; 000003FF where the vertex does not deform); the caller keeps it when the part deforms.
        //   AxisZ zero (FM2: no frame) -> Z = -dP/dv of the faces (Motorsport3FaceAxes' loop on the neutral values).
        //   Light NaN -> the open-panel estimate (WriteTail).
        internal static VertexBuffer WriteMotorsport4Vertices(Section section, NeutralVertex[] vertices, bool lod0, out Table morph)
        {
            VertexBuffer result = new VertexBuffer();
            morph = new Table();
            if (vertices.Length == 0)
            {
                return result;
            }
            result.Count = vertices.Length;
            result.Stride = 0x20;
            result.Data = new byte[vertices.Length * 0x20];
            double[] positions = new double[vertices.Length * 3];
            for (int i = 0; i < vertices.Length; i++)
            {
                Array.Copy(vertices[i].Position, 0, positions, i * 3, 3);
            }
            Encode(section, result, positions);
            int[] groupOf;
            List<float[]> groups = NeutralUvGroups(section, vertices, lod0, out groupOf);
            Vector3[] bitangents = NeutralFaceAxes(section, vertices, lod0);
            morph.Count = vertices.Length;
            morph.Stride = 4;
            morph.Data = new byte[vertices.Length * 4];
            for (int i = 0; i < vertices.Length; i++)
            {
                NeutralVertex v = vertices[i];
                byte[] vertex = new byte[0x20];
                Buffer.BlockCopy(result.Data, i * 0x20, vertex, 0, 8);
                float[] uv = (groupOf[i] >= 0) ? groups[groupOf[i]] : new float[] { 0, 1, 0, 1, 0, 1, 0, 1 };
                for (int channel = 0; channel < 4; channel++)
                {
                    if (channel >= v.UvSets * 2)
                    {
                        continue;   // no second set: 0
                    }
                    double scale = uv[(channel * 2) + 1];
                    double normalized = (scale > 0) ? (v.Uv[channel] - uv[channel * 2]) / scale : 0;
                    int raw = Math.Max(0, Math.Min(65535, (int) Math.Round(normalized * 65535)));
                    vertex[8 + (channel * 2)] = (byte) (raw >> 8);
                    vertex[9 + (channel * 2)] = (byte) raw;
                }
                Vector3 bitangent = (v.AxisZ.LengthSquared() > 1e-12f) ? -v.AxisZ : bitangents[i];
                WriteFrame(vertex, v.Normal, Vector3.Zero, bitangent);
                if (double.IsNaN(v.Light[0]))
                {
                    WriteTail(vertex, (v.Normal.LengthSquared() < 1e-12f) ? Vector3.UnitY : v.Normal, 0x20);
                }
                else
                {
                    for (int k = 0; k < 4; k++)
                    {
                        WriteS16(vertex, 24 + (k * 2), Clamp((int) Math.Round(v.Light[k] * 32767)));
                    }
                }
                Buffer.BlockCopy(vertex, 0, result.Data, i * 0x20, 0x20);
                uint word = !v.Deforms ? 0x3FFu : v.DamageHorizon ? DamageWords.MotorsportWord(v.Move) : v.DamageWord;
                WriteBigEndian(morph.Data, i * 4, word);
            }
            return result;
        }

        // FH 28-byte vertices of one buffer of 'section' from neutral vertices (direct ports into FH): the same rules as
        // WriteMotorsport4Vertices, written in FH's layout by CarbinModelToHorizon.WriteHorizonVertices (EncodeVertex24):
        //   UV groups -> each subsection's Uv (NeutralUvGroups); AxisZ zero (FM2: no frame) -> Z = -dP/dv of the faces;
        //   Light NaN (unlit FM2 vertex) -> the open-panel estimate (WriteTail's values); the tail = Light x 127 (SNORM8).
        internal static VertexBuffer WriteHorizonVerticesFromNeutral(Section section, NeutralVertex[] vertices, bool lod0)
        {
            if (vertices.Length == 0)
            {
                return new VertexBuffer();
            }
            int[] groupOf;
            NeutralUvGroups(section, vertices, lod0, out groupOf);
            Vector3[] bitangents = NeutralFaceAxes(section, vertices, lod0);
            byte[] tail = new byte[0x20];
            for (int i = 0; i < vertices.Length; i++)
            {
                NeutralVertex v = vertices[i];
                if (v.AxisZ.LengthSquared() <= 1e-12f)
                {
                    v.AxisZ = -bitangents[i];
                }
                if (double.IsNaN(v.Light[0]))
                {
                    WriteTail(tail, (v.Normal.LengthSquared() < 1e-12f) ? Vector3.UnitY : v.Normal, 0x20);
                    for (int k = 0; k < 4; k++)
                    {
                        v.Light[k] = S16(tail, 24 + (k * 2)) / 32767.0;
                    }
                }
            }
            return CarbinModelToHorizon.WriteHorizonVertices(section, vertices, null, lod0);
        }

        // Motorsport3UvGroups on neutral UVs: the meshes of the buffer's LOD group that share vertices form a group; each
        // group's Uv = per channel the minimum and the range (at least 1e-6) of its vertices' values; channels the vertices do
        // not have (UvSets 1: the second set) stay 0, 0.
        private static List<float[]> NeutralUvGroups(Section section, NeutralVertex[] vertices, bool lod0, out int[] groupOf)
        {
            List<SubSection> subs = new List<SubSection>();
            foreach (SubSection sub in section.SubSections)
            {
                if ((sub.Lod == 0) == lod0)
                {
                    subs.Add(sub);
                }
            }
            int[] parent = new int[subs.Count];
            for (int i = 0; i < parent.Length; i++)
            {
                parent[i] = i;
            }
            int[] owner = new int[vertices.Length];
            for (int i = 0; i < owner.Length; i++)
            {
                owner[i] = -1;
            }
            for (int s = 0; s < subs.Count; s++)
            {
                foreach (int index in subs[s].Indices)
                {
                    if (IsRestart(subs[s], index) || index >= vertices.Length)
                    {
                        continue;
                    }
                    if (owner[index] < 0)
                    {
                        owner[index] = s;
                    }
                    else
                    {
                        parent[Root(parent, owner[index])] = Root(parent, s);
                    }
                }
            }
            Dictionary<int, int> groupIndex = new Dictionary<int, int>();
            List<float[]> ranges = new List<float[]>();
            int[] subGroup = new int[subs.Count];
            for (int s = 0; s < subs.Count; s++)
            {
                int root = Root(parent, s);
                int g;
                if (!groupIndex.TryGetValue(root, out g))
                {
                    g = ranges.Count;
                    groupIndex[root] = g;
                    ranges.Add(new float[] { float.MaxValue, float.MinValue, float.MaxValue, float.MinValue, float.MaxValue, float.MinValue, float.MaxValue, float.MinValue });
                }
                subGroup[s] = g;
            }
            groupOf = new int[vertices.Length];
            for (int i = 0; i < vertices.Length; i++)
            {
                groupOf[i] = (owner[i] < 0) ? -1 : subGroup[owner[i]];
                if (groupOf[i] < 0)
                {
                    continue;
                }
                float[] r = ranges[groupOf[i]];
                for (int channel = 0; channel < vertices[i].UvSets * 2; channel++)
                {
                    r[channel * 2] = Math.Min(r[channel * 2], vertices[i].Uv[channel]);
                    r[(channel * 2) + 1] = Math.Max(r[(channel * 2) + 1], vertices[i].Uv[channel]);
                }
            }
            List<float[]> parameters = new List<float[]>();
            foreach (float[] r in ranges)
            {
                float[] uv = new float[8];
                for (int channel = 0; channel < 4; channel++)
                {
                    if (r[channel * 2] <= r[(channel * 2) + 1])
                    {
                        uv[channel * 2] = r[channel * 2];
                        uv[(channel * 2) + 1] = Math.Max(r[(channel * 2) + 1] - r[channel * 2], 1e-6f);
                    }
                }
                parameters.Add(uv);
            }
            for (int s = 0; s < subs.Count; s++)
            {
                subs[s].Uv = (float[]) parameters[subGroup[s]].Clone();
            }
            return parameters;
        }

        // Motorsport3FaceAxes on neutral values: per vertex the sum over the faces of the buffer's LOD group that use it of
        // dP/dv from the faces' UV set 0.
        private static Vector3[] NeutralFaceAxes(Section section, NeutralVertex[] vertices, bool lod0)
        {
            Vector3[] bitangents = new Vector3[vertices.Length];
            foreach (SubSection sub in section.SubSections)
            {
                if ((sub.Lod == 0) != lod0)
                {
                    continue;
                }
                foreach (int[] face in StripTriangles(sub))
                {
                    if (face[0] >= vertices.Length || face[1] >= vertices.Length || face[2] >= vertices.Length)
                    {
                        continue;
                    }
                    Vector3[] p = new Vector3[3];
                    float[] u = new float[3];
                    float[] v = new float[3];
                    for (int k = 0; k < 3; k++)
                    {
                        NeutralVertex n = vertices[face[k]];
                        p[k] = new Vector3((float) n.Position[0], (float) n.Position[1], (float) n.Position[2]);
                        u[k] = n.Uv[0];
                        v[k] = n.Uv[1];
                    }
                    Vector3 e1 = p[1] - p[0];
                    Vector3 e2 = p[2] - p[0];
                    float du1 = u[1] - u[0];
                    float dv1 = v[1] - v[0];
                    float du2 = u[2] - u[0];
                    float dv2 = v[2] - v[0];
                    float det = (du1 * dv2) - (du2 * dv1);
                    if (Math.Abs(det) < 1e-12f)
                    {
                        continue;
                    }
                    Vector3 b = ((e2 * du1) - (e1 * du2)) / det;
                    foreach (int i in face)
                    {
                        bitangents[i] += b;
                    }
                }
            }
            return bitangents;
        }

        // The FM4 main model header (HeaderLayout) for an FM2 car body: see the class comment for each field.
        private static byte[] Motorsport4HeadFromMotorsport2(Fm2CarbinModel source, int lodCount)
        {
            int emitters = source.Emitters.Count;
            int length = HeaderLayout.Emitters + (emitters * HeaderLayout.EmitterSize) + 4 + (HeaderLayout.DriverVectorCount * 16) + 8 + HeaderLayout.GaugesSize + 8 + 4 + 8 + 8;
            byte[] head = new byte[length];
            WriteBigEndian(head, HeaderLayout.ModelDataVersion, 2);
            for (int r = 0; r < 4; r++)
            {
                for (int k = 0; k < 4; k++)
                {
                    WriteF32(head, HeaderLayout.Matrices + (r * 64) + (k * 4), Motorsport4MeanWheelLight[(r * 4) + k]);
                }
            }
            WriteBigEndian(head, HeaderLayout.BaseDataVersion, 0x10);
            WriteBigEndian(head, HeaderLayout.ShaderVersion, 16);
            WriteBigEndian(head, HeaderLayout.EmittersContainer, 1);
            WriteBigEndian(head, HeaderLayout.EmittersContainer + 4, (uint) emitters);
            for (int i = 0; i < emitters; i++)
            {
                Buffer.BlockCopy(source.Emitters[i], 0, head, HeaderLayout.Emitters + (i * HeaderLayout.EmitterSize), HeaderLayout.EmitterSize);
            }
            HeaderLayout layout = HeaderLayout.Walk(head);
            WriteBigEndian(head, layout.DriverControls, 3);
            Buffer.BlockCopy(source.DriverAnchors, 0, head, layout.DriverVector(0), 96);
            WriteF32(head, layout.DriverVector(13) + 8, 1f);
            WriteBigEndian(head, layout.StartLod, 1);
            WriteBigEndian(head, layout.StartLod + 4, (uint) lodCount);
            for (int g = 0; g < CarGauges.Count; g++)
            {
                int o = layout.Gauges + (g * CarGauges.RecordSize);
                WriteF32(head, o + 20, 1f);     // axis 0 1 0 0
                WriteF32(head, o + 32, 1f);     // MaxRotation 1
            }
            WriteF32(head, layout.Floats, Motorsport4MeanFloat0);
            WriteF32(head, layout.Floats + 4, Motorsport4MeanFloat1);
            WriteBigEndian(head, layout.Word, 1);
            WriteBigEndian(head, layout.BoneMappingTable, 1);
            WriteBigEndian(head, layout.Last8, 4);
            WriteBigEndian(head, layout.Last8 + 4, 4);
            return head;
        }
    }
}
