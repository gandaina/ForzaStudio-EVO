namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Reflection;
    using System.Text;

    // DIRECT PORTS, phase 5 (2026-12-11, PROTOTYPE outside the app: E:\DEV\fm4dev\DirectPorts\toFH1\writer, README there):
    // a car model (main / _lod0 / _cockpit), brake (type 1) or wheel (type 3) .carbin written in FH1's form, from the source
    // game's form directly (user rule: no FM4 form in between; an FM4 source is itself a direct route). Vertices go through
    // the neutral vertex (CarbinNeutral.cs). Sources (2026-12-12, prototype toFH1\srcfm3fm2):
    //  - FM4: ConvertMotorsport4ToHorizon (below);
    //  - FM3: ConvertMotorsport3ToHorizon (CarbinModelMotorsport3ToHorizon.cs: FM3 header / sections / subsections straight into
    //    FH's, vertices EncodeVertex24 from ReadNeutral, damage as FH words, wheel morph tables);
    //  - FM2: CarbinModel.HorizonFromMotorsport2 / HorizonWheelFromMotorsport2 (CarbinModelFromMotorsport2.cs: the FM2 parts'
    //    topology, frames and light rules of the FM2 -> FM4 writer, written in FH's layout).
    // Rules measured on all FH1 cars (study: toFH1\README.md section 2; reverse of ConvertHorizonToMotorsport4):
    //  - type 2 -> 5; header bytes 4..0x154 kept (or the caller's), then the FH light block (u32 E + E x 0x20 records:
    //    main files only, built elsewhere or copied from an FH file), then the 12 version bytes with word 0x10 -> 0x11;
    //    brakes (type 1) word at 4 and wheels (type 3) word at 0x48: 0x10 -> 0x11;
    //  - sections: PostName / AfterSubs / Mid 2 -> 3, Post9[8] 2 -> 3; subsections Three 3 -> 4, IndexWord 0;
    //  - vertices 32 -> 28 bytes: bytes 0-23 as FM4 (FM4 / FH source: copied; any other: encoded from the neutral vertex),
    //    tail = the 4 light values as SNORM8 (x 127);
    //  - damage tables (4 bytes per vertex): FH words = 2 x move (DamageWords.HorizonWord of the neutral move; an FH source
    //    word is copied); wheel morph tables (16 bytes) kept;
    //  - buffer flag + ID: 00000000 empty, else 00000001 + BufferId (W3: CRC-32 of the buffer's little-endian form + count +
    //    stride, 21771 / 21771 FH1 IDs reproduced).
    // Stripped copies (stripped_*.carbin, W2): Strip / StrippedBytes, 1883 / 1883 FH1 files byte-identical.
    public static class CarbinModelToHorizon
    {
        // Converts an FM4-form model (type 2 car model, type 1 brake, type 3 wheel) to FH1's form and returns the FH model
        // (re-read from its bytes, with content IDs). lightBlock: u32 E + E x 0x20 bytes (null = no records, E = 0; main
        // files only in FH1). headWords: 0x150 bytes for header 4..0x154 (null = keep the source's).
        public static CarbinModel ConvertMotorsport4ToHorizon(CarbinModel model, byte[] lightBlock, byte[] headWords)
        {
            if (model.IsHorizon || model.IsMotorsport3)
            {
                throw new InvalidOperationException("Not a Forza Motorsport 4 model.");
            }
            // neutral vertices first, while the model is still in its own layout
            Dictionary<CarbinModel.Section, NeutralVertex[][]> neutral = new Dictionary<CarbinModel.Section, NeutralVertex[][]>();
            foreach (CarbinModel.Section section in model.Sections)
            {
                neutral[section] = new NeutralVertex[][] { ReadNeutralOrNull(model, section, false), ReadNeutralOrNull(model, section, true) };
            }
            model.Head = HorizonHead(model.Type, model.Head, lightBlock, headWords);
            if (model.Type == 2)
            {
                model.Type = 5;
            }
            foreach (CarbinModel.Section section in model.Sections)
            {
                ConvertSection(section, neutral[section][0], neutral[section][1]);
            }
            SetHorizonLayout(model);
            return WithContentIds(model.ToBytes());
        }

        // An FM3 model (car main / _lod0 / _cockpit, brake, wheel; CarbinModel(data, true)) in FH1's form, directly from the FM3
        // file (no FM4 form in between): see CarbinModelMotorsport3ToHorizon.cs. lightBlock as above (car main models only).
        // report (may be null): one line per section. Returns the FH model re-read from its bytes, with content IDs.
        public static CarbinModel ConvertMotorsport3ToHorizon(CarbinModel model, byte[] lightBlock, StringBuilder report)
        {
            if (!model.IsMotorsport3)
            {
                throw new InvalidOperationException("Not a Forza Motorsport 3 model.");
            }
            string lines = model.WriteMotorsport3AsHorizon(lightBlock);
            if (report != null)
            {
                report.Append(lines);
            }
            return WithContentIds(model.ToBytes());
        }

        // The header of the FH file. FM4 car model: 0..0x154, then (FH) u32 E + records, then the 12 version bytes and the
        // rest. Brakes / wheels: the format word only.
        public static byte[] HorizonHead(uint type, byte[] head, byte[] lightBlock, byte[] headWords)
        {
            byte[] result;
            if (type == 2)
            {
                using (MemoryStream o = new MemoryStream())
                {
                    o.Write(new byte[] { 0, 0, 0, 5 }, 0, 4);
                    o.Write((headWords != null) ? headWords : head, (headWords != null) ? 0 : 4, 0x150);
                    byte[] lights = (lightBlock != null) ? lightBlock : new byte[4];
                    o.Write(lights, 0, lights.Length);
                    byte[] version = new byte[12];
                    Buffer.BlockCopy(head, 0x154, version, 0, 12);
                    if (U32(version, 0) == 0x10)
                    {
                        version[3] = 0x11;
                    }
                    o.Write(version, 0, 12);
                    o.Write(head, 0x160, head.Length - 0x160);
                    return o.ToArray();
                }
            }
            result = (byte[]) head.Clone();
            int word = (type == 3) ? 0x48 : (type == 1) ? 4 : -1;
            if (word >= 0 && U32(result, word) == 0x10)
            {
                result[word + 3] = 0x11;
            }
            return result;
        }

        private static void ConvertSection(CarbinModel.Section section, NeutralVertex[] lod, NeutralVertex[] lod0)
        {
            foreach (byte[] w in new byte[][] { section.PostName, section.AfterSubs, section.Mid })
            {
                if (w != null && w.Length >= 4 && U32(w, 0) == 2)
                {
                    w[3] = 3;
                }
            }
            if (section.Post9.Length == 9 && section.Post9[8] == 2)
            {
                section.Post9[8] = 3;
            }
            foreach (CarbinModel.SubSection sub in section.SubSections)
            {
                if (sub.Three == 3)
                {
                    sub.Three = 4;
                }
                sub.IndexWord = 0;
            }
            CarbinModel.VertexBuffer oldLod = section.Lod, oldLod0 = section.Lod0;
            section.Lod = (lod != null) ? WriteHorizonVertices(section, lod, oldLod, false) : oldLod;
            section.Lod0 = (lod0 != null) ? WriteHorizonVertices(section, lod0, oldLod0, true) : oldLod0;
            section.DamageLod = WriteHorizonDamage(section.DamageLod, lod, oldLod.Count);
            section.DamageLod0 = WriteHorizonDamage(section.DamageLod0, lod0, oldLod0.Count);
        }

        // FH 28-byte vertices from neutral vertices. sameFamily: the source buffer when it is FM4 (32) or FH (28): its bytes
        // 0-23 are FH's as they are; otherwise (FM3 / FM2 sources) bytes 0-23 are encoded from the neutral vertex
        // (EncodeVertex24). Tail = the 4 light values x 127 (SNORM8).
        public static CarbinModel.VertexBuffer WriteHorizonVertices(CarbinModel.Section section, NeutralVertex[] vertices, CarbinModel.VertexBuffer sameFamily, bool lod0)
        {
            CarbinModel.VertexBuffer result = new CarbinModel.VertexBuffer();
            if (vertices.Length == 0)
            {
                result.Stride = (sameFamily != null) ? sameFamily.Stride : 0;   // FM4 / FH keep the stride of an empty buffer
                return result;
            }
            bool copy = sameFamily != null && sameFamily.Count == vertices.Length && (sameFamily.Stride == 0x20 || sameFamily.Stride == 0x1c);
            CarbinModel.SubSection[] owners = copy ? null : Owners(section, lod0, vertices.Length);
            result.Count = vertices.Length;
            result.Stride = 0x1c;
            result.Data = new byte[vertices.Length * 0x1c];
            for (int i = 0; i < vertices.Length; i++)
            {
                int o = i * 0x1c;
                if (copy)
                {
                    Buffer.BlockCopy(sameFamily.Data, i * sameFamily.Stride, result.Data, o, 24);
                }
                else
                {
                    EncodeVertex24(section, owners[i], vertices[i], result.Data, o);
                }
                for (int k = 0; k < 4; k++)
                {
                    result.Data[o + 24 + k] = (byte) (sbyte) Math.Max(-127, Math.Min(127, (int) Math.Round(vertices[i].Light[k] * 127)));
                }
            }
            return result;
        }

        // FH damage table from neutral vertices: FH word = 2 x move (an FH source word as it is). A table that does not
        // match its buffer is converted word by word; other strides (wheel morph, 16 bytes) are kept.
        public static CarbinModel.Table WriteHorizonDamage(CarbinModel.Table source, NeutralVertex[] vertices, int bufferCount)
        {
            CarbinModel.Table result = new CarbinModel.Table();
            result.Count = source.Count;
            result.Stride = source.Stride;
            result.Data = (source.Data != null) ? (byte[]) source.Data.Clone() : new byte[0];
            if (source.Stride != 4 || result.Data.Length == 0)
            {
                return result;
            }
            if (vertices == null || vertices.Length != bufferCount || source.Count != bufferCount || Array.Exists(vertices, v => !v.Deforms))
            {
                DamageWords.ConvertTable(result.Data, 4, false);
                return result;
            }
            for (int i = 0; i < vertices.Length && (i * 4) + 4 <= result.Data.Length; i++)
            {
                NeutralVertex v = vertices[i];
                uint word = v.DamageHorizon ? v.DamageWord : DamageWords.HorizonWord(v.Move);
                result.Data[i * 4] = (byte) (word >> 24);
                result.Data[(i * 4) + 1] = (byte) (word >> 16);
                result.Data[(i * 4) + 2] = (byte) (word >> 8);
                result.Data[(i * 4) + 3] = (byte) word;
            }
            return result;
        }

        // Bytes 0-23 of an FM4 / FH vertex from the neutral vertex (for sources of another family): position = 4 x S16
        // (unit direction from the bounds centre, distance / Scale), UV0 / UV1 = u16 through the owner subsection's offset /
        // scale, tangent frame quaternion (X = normal, Z = AxisZ) 4 x S16 with w >= 0 (as WriteFrame).
        public static void EncodeVertex24(CarbinModel.Section section, CarbinModel.SubSection owner, NeutralVertex v, byte[] data, int o)
        {
            double scale = 0;
            for (int c = 0; c < 3; c++)
            {
                double half = (section.Bounds[6 + c] - section.Bounds[3 + c]) / 2;
                scale += half * half;
            }
            scale = Math.Sqrt(scale);
            double[] q = new double[3];
            double length = 0;
            for (int c = 0; c < 3; c++)
            {
                double center = (section.Bounds[3 + c] + section.Bounds[6 + c]) / 2;
                q[c] = (scale > 1e-12) ? (v.Position[c] - section.Bounds[c] - center) / scale : 0;
                length += q[c] * q[c];
            }
            length = Math.Sqrt(length);
            if (length < 1e-12)
            {
                S16(data, o, 32767);
                S16(data, o + 2, 0);
                S16(data, o + 4, 0);
                S16(data, o + 6, 0);
            }
            else
            {
                for (int c = 0; c < 3; c++)
                {
                    S16(data, o + (c * 2), Clamp16((int) Math.Round((q[c] / length) * 32767)));
                }
                S16(data, o + 6, Clamp16((int) Math.Round(Math.Min(length, 1.0) * 32767)));
            }
            float[] uv = (owner != null) ? owner.Uv : new float[] { 0, 1, 0, 1, 0, 1, 0, 1 };
            for (int c = 0; c < 4; c++)
            {
                float off = uv[(c / 2 * 4) + ((c % 2) * 2)];
                float sc = uv[(c / 2 * 4) + ((c % 2) * 2) + 1];
                double raw = (Math.Abs(sc) > 1e-12) ? (v.Uv[c] - off) / sc * 65535.0 : 0;
                int r = Math.Max(0, Math.Min(65535, (int) Math.Round(raw)));
                data[o + 8 + (c * 2)] = (byte) (r >> 8);
                data[o + 9 + (c * 2)] = (byte) r;
            }
            double[] x = Unit(v.Normal.X, v.Normal.Y, v.Normal.Z, new double[] { 0, 1, 0 });
            double[] z = new double[] { v.AxisZ.X, v.AxisZ.Y, v.AxisZ.Z };
            double d = (x[0] * z[0]) + (x[1] * z[1]) + (x[2] * z[2]);
            z = Unit(z[0] - (x[0] * d), z[1] - (x[1] * d), z[2] - (x[2] * d), null);
            if (z == null || double.IsNaN(z[0] + z[1] + z[2]))
            {
                // Z zero, NaN or along the normal (FM2 vertices without a frame whose face axis is degenerate): the axis of FM4's
                // WriteFrame (Z, or X when the normal is near Z) projected into the normal's plane. The bare axis was used before and
                // the frame was not a rotation: the normal came out wrong (Viper FM2 -> FH wheel: 355 / 6912 vertices, up to 0.6 off,
                // R5 "blur texture corrupted in LOD 1", 2026-12-12).
                double[] axis = Math.Abs(x[2]) < 0.9 ? new double[] { 0, 0, 1 } : new double[] { 1, 0, 0 };
                double e = (x[0] * axis[0]) + (x[1] * axis[1]) + (x[2] * axis[2]);
                z = Unit(axis[0] - (x[0] * e), axis[1] - (x[1] * e), axis[2] - (x[2] * e), new double[] { 0, 0, 1 });
            }
            double[] y = { (z[1] * x[2]) - (z[2] * x[1]), (z[2] * x[0]) - (z[0] * x[2]), (z[0] * x[1]) - (z[1] * x[0]) };
            double[] quat = QuaternionFromRows(x, y, z);
            for (int k = 0; k < 4; k++)
            {
                S16(data, o + 16 + (k * 2), Clamp16((int) Math.Round(quat[k] * 32767)));
            }
        }

        // W3: FH1's buffer ID = CRC-32 (zlib: reflected 0xEDB88320, init and xorout FFFFFFFF) of the buffer as a
        // little-endian (PC) tool holds it, then count and stride as little-endian u32. Little-endian form: 28-byte
        // vertices = 12 x u16 swapped + the 4 tail bytes as they are; 4-byte tables = u32 swapped; 16-byte wheel morph
        // tables = 2 x u64 swapped; 32-byte (FM4 layout) = 16 x u16. Measured: 21771 / 21771 FH1 IDs (cars, wheels, brakes).
        public static uint BufferId(byte[] data, int count, int stride)
        {
            uint crc = 0xFFFFFFFF;
            int[] elements = LittleEndianElements(stride);
            byte[] element = new byte[8];
            for (int o = 0; o + stride <= data.Length; o += stride)
            {
                int p = o;
                foreach (int e in elements)
                {
                    for (int k = e - 1; k >= 0; k--)
                    {
                        crc = CrcTable[(crc ^ data[p + k]) & 0xFF] ^ (crc >> 8);
                    }
                    p += e;
                }
            }
            for (int k = 0; k < 8; k++)
            {
                int v = (k < 4) ? count : stride;
                crc = CrcTable[(crc ^ (byte) (v >> ((k % 4) * 8))) & 0xFF] ^ (crc >> 8);
            }
            return crc ^ 0xFFFFFFFF;
        }

        // The element sizes of one record, in order (each element is byte-reversed for the little-endian form).
        private static int[] LittleEndianElements(int stride)
        {
            List<int> e = new List<int>();
            if (stride == 0x1c)
            {
                for (int i = 0; i < 12; i++) e.Add(2);
                for (int i = 0; i < 4; i++) e.Add(1);
            }
            else if (stride == 16)
            {
                e.Add(8);
                e.Add(8);
            }
            else if (stride == 0x20)
            {
                for (int i = 0; i < 16; i++) e.Add(2);
            }
            else if (stride % 4 == 0)
            {
                for (int i = 0; i < stride / 4; i++) e.Add(4);
            }
            else
            {
                for (int i = 0; i < stride; i++) e.Add(1);
            }
            return e.ToArray();
        }

        private static readonly uint[] CrcTable = MakeCrcTable();

        private static uint[] MakeCrcTable()
        {
            uint[] t = new uint[256];
            for (uint i = 0; i < 256; i++)
            {
                uint c = i;
                for (int j = 0; j < 8; j++)
                {
                    c = ((c & 1) != 0) ? 0xEDB88320 ^ (c >> 1) : c >> 1;
                }
                t[i] = c;
            }
            return t;
        }

        // Flag + ID of every buffer and table of an FH model from its data (same data -> same ID, as in FH1's files,
        // across buffers of one file and across cars).
        public static void AssignBufferIds(CarbinModel model)
        {
            foreach (CarbinModel.Section section in model.Sections)
            {
                SetId(section.Lod.Extra, section.Lod.Data, section.Lod.Count, section.Lod.Stride, e => section.Lod.Extra = e);
                SetId(section.Lod0.Extra, section.Lod0.Data, section.Lod0.Count, section.Lod0.Stride, e => section.Lod0.Extra = e);
                SetId(section.DamageLod.Extra, section.DamageLod.Data, section.DamageLod.Count, section.DamageLod.Stride, e => section.DamageLod.Extra = e);
                SetId(section.DamageLod0.Extra, section.DamageLod0.Data, section.DamageLod0.Count, section.DamageLod0.Stride, e => section.DamageLod0.Extra = e);
            }
        }

        private static void SetId(byte[] extra, byte[] data, int count, int stride, Action<byte[]> set)
        {
            if (count == 0)
            {
                set(new byte[4]);
                return;
            }
            if (extra.Length == 8 && extra[3] == 3)
            {
                return;   // stripped: the ID of the original, no data to hash
            }
            uint id = BufferId(data, count, stride);
            set(new byte[] { 0, 0, 0, 1, (byte) (id >> 24), (byte) (id >> 16), (byte) (id >> 8), (byte) id });
        }

        // An FH file's bytes re-read with content IDs. Re-reading ties each Extra to its data, so ToBytes keeps the IDs
        // (BufferExtra keeps an ID while the buffer holds the data it was read with).
        // (BufferExtra now gives every rebuilt buffer its BufferId too: the re-read only ties the IDs to the data read.)
        public static CarbinModel WithContentIds(byte[] horizonFile)
        {
            CarbinModel fh = new CarbinModel(horizonFile, true);
            AssignBufferIds(fh);
            return fh;
        }

        // W2: an FH model in place -> its stripped_* form: every buffer / table with flag 1 gets flag 3, keeps its ID and loses
        // its data (empty ones stay 00000000); every subsection gets IndexWord 2 + (index count, index size) and loses its
        // indices. Header, draw lists, sections, bounds, counts and strides unchanged. Run on the FINAL model (IDs shared).
        public static void Strip(CarbinModel model)
        {
            if (!model.IsHorizon)
            {
                throw new InvalidOperationException("Stripped copies exist in FH files only.");
            }
            foreach (CarbinModel.Section section in model.Sections)
            {
                if (StripExtra(section.Lod.Extra)) section.Lod.Data = new byte[0];
                if (StripExtra(section.Lod0.Extra)) section.Lod0.Data = new byte[0];
                if (StripExtra(section.DamageLod.Extra)) section.DamageLod.Data = new byte[0];
                if (StripExtra(section.DamageLod0.Extra)) section.DamageLod0.Data = new byte[0];
                foreach (CarbinModel.SubSection sub in section.SubSections)
                {
                    if (sub.Stripped != null)
                    {
                        continue;
                    }
                    int count = sub.Indices.Count;
                    sub.Stripped = new byte[] { (byte) (count >> 24), (byte) (count >> 16), (byte) (count >> 8), (byte) count, 0, 0, 0, (byte) sub.IndexSize };
                    sub.IndexWord = 2;
                    sub.Indices.Clear();
                    sub.IndexSize = 0;
                }
            }
        }

        private static bool StripExtra(byte[] extra)
        {
            if (extra.Length == 8 && extra[0] == 0 && extra[1] == 0 && extra[2] == 0 && extra[3] == 1)
            {
                extra[3] = 3;
                return true;
            }
            return false;
        }

        // The stripped_<name>.carbin bytes of a finished FH file.
        public static byte[] StrippedBytes(byte[] horizonFile)
        {
            CarbinModel m = new CarbinModel(horizonFile, true);
            Strip(m);
            return m.ToBytes();
        }

        // FH car models: the light block (u32 E + E x 0x20) of an FH main file, to copy into a port of the same car (T1).
        public static byte[] LightBlockOf(byte[] horizonFile)
        {
            int e = (int) U32(horizonFile, 0x154);
            byte[] block = new byte[4 + (e * 0x20)];
            Buffer.BlockCopy(horizonFile, 0x154, block, 0, block.Length);
            return block;
        }

        // FH car models: header bytes 4..0x154 (the U1 float groups and exporter words) of an FH file.
        public static byte[] HeadWordsOf(byte[] horizonFile)
        {
            byte[] words = new byte[0x150];
            Buffer.BlockCopy(horizonFile, 4, words, 0, 0x150);
            return words;
        }

        // FH1 keeps headlight* parts in the _cockpit file (160 cars cockpit only), FM4 in _lod0 (reverse of
        // MoveSectionsToLod0). Both models in the source form, before the conversion. Returns the parts moved.
        public static List<string> MoveHeadlightsToCockpit(CarbinModel lod0, CarbinModel cockpit)
        {
            List<string> moved = new List<string>();
            foreach (CarbinModel.Section s in new List<CarbinModel.Section>(lod0.Sections))
            {
                if (s.Name.StartsWith("headlight", StringComparison.OrdinalIgnoreCase) && cockpit.Find(s.Name) == null)
                {
                    moved.Add(s.Name);
                }
            }
            foreach (string name in moved)
            {
                cockpit.ImportSection(lod0, name, name, false);
                lod0.RemoveSection(name);
            }
            return moved;
        }

        #region helpers

        private static NeutralVertex[] ReadNeutralOrNull(CarbinModel model, CarbinModel.Section section, bool lod0)
        {
            CarbinModel.VertexBuffer b = lod0 ? section.Lod0 : section.Lod;
            if (b.Count > 0 && b.Stride != 0x20 && b.Stride != 0x1c)
            {
                return null;     // not a vertex layout the neutral reader knows: kept as it is
            }
            return model.ReadNeutral(section, lod0);
        }

        // The model writes FH blocks (flag / ID words, index word) from now on.
        private static void SetHorizonLayout(CarbinModel model)
        {
            model.MarkHorizonLayout();
        }

        // The subsection drawing each vertex (for its UV offset / scale), as CarbinNeutral's Owners. count: the vertices written (the
        // section's buffer may still be the source's, or empty in a section being built: FM2 writer).
        private static CarbinModel.SubSection[] Owners(CarbinModel.Section section, bool lod0, int count)
        {
            CarbinModel.SubSection[] owner = new CarbinModel.SubSection[count];
            foreach (CarbinModel.SubSection sub in section.SubSections)
            {
                if ((sub.Lod == 0) != lod0)
                {
                    continue;
                }
                foreach (int index in sub.Indices)
                {
                    bool restart = (sub.IndexSize == 2) ? index == 0xFFFF : (index < 0 || index >= 0xFFFFFF);
                    if (!restart && index < owner.Length && owner[index] == null)
                    {
                        owner[index] = sub;
                    }
                }
            }
            return owner;
        }

        private static double[] Unit(double x, double y, double z, double[] fallback)
        {
            double l = Math.Sqrt((x * x) + (y * y) + (z * z));
            return (l < 1e-12) ? fallback : new double[] { x / l, y / l, z / l };
        }

        // Quaternion (x, y, z, w) of the rotation whose rows are the frame axes X, Y, Z (as XNA's CreateFromRotationMatrix
        // with M11..M13 = X, M21..M23 = Y, M31..M33 = Z), normalised, w >= 0.
        private static double[] QuaternionFromRows(double[] x, double[] y, double[] z)
        {
            double m11 = x[0], m12 = x[1], m13 = x[2], m21 = y[0], m22 = y[1], m23 = y[2], m31 = z[0], m32 = z[1], m33 = z[2];
            double[] q = new double[4];
            double trace = m11 + m22 + m33;
            if (trace > 0)
            {
                double s = Math.Sqrt(trace + 1.0);
                q[3] = s * 0.5;
                s = 0.5 / s;
                q[0] = (m23 - m32) * s;
                q[1] = (m31 - m13) * s;
                q[2] = (m12 - m21) * s;
            }
            else if (m11 >= m22 && m11 >= m33)
            {
                double s = Math.Sqrt(1.0 + m11 - m22 - m33);
                double h = 0.5 / s;
                q[0] = 0.5 * s;
                q[1] = (m12 + m21) * h;
                q[2] = (m13 + m31) * h;
                q[3] = (m23 - m32) * h;
            }
            else if (m22 > m33)
            {
                double s = Math.Sqrt(1.0 + m22 - m11 - m33);
                double h = 0.5 / s;
                q[0] = (m21 + m12) * h;
                q[1] = 0.5 * s;
                q[2] = (m32 + m23) * h;
                q[3] = (m31 - m13) * h;
            }
            else
            {
                double s = Math.Sqrt(1.0 + m33 - m11 - m22);
                double h = 0.5 / s;
                q[0] = (m31 + m13) * h;
                q[1] = (m32 + m23) * h;
                q[2] = 0.5 * s;
                q[3] = (m12 - m21) * h;
            }
            double l = Math.Sqrt((q[0] * q[0]) + (q[1] * q[1]) + (q[2] * q[2]) + (q[3] * q[3]));
            double sign = (q[3] < 0) ? -1 : 1;
            for (int k = 0; k < 4; k++)
            {
                q[k] = (l > 1e-12) ? q[k] / l * sign : 0;
            }
            return q;
        }

        private static uint U32(byte[] d, int o)
        {
            return (uint) ((d[o] << 24) | (d[o + 1] << 16) | (d[o + 2] << 8) | d[o + 3]);
        }

        private static void S16(byte[] d, int o, int v)
        {
            d[o] = (byte) (v >> 8);
            d[o + 1] = (byte) v;
        }

        private static int Clamp16(int v)
        {
            return Math.Max(-32767, Math.Min(32767, v));
        }

        #endregion
    }
}
