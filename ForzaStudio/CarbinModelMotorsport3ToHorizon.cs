namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;

    // DIRECT PORTS into FH (2026-12-12, prototype E:\DEV\fm4dev\DirectPorts\toFH1\srcfm3fm2, README there): an FM3 .carbin
    // (car main / _lod0 / _cockpit, brake, wheel; read with CarbinModel(data, true)) written in FH1's form straight from the FM3
    // file, with no FM4 form in between (user rule 2026-12-10). The FM3 rules are those of ConvertMotorsport3ToMotorsport4
    // (measured there on the 119 cars, 244 wheels and 120 brakes FM3 and FM4 share), with FH's values where FH differs
    // (CarbinModelToHorizon: the FM4 / FH differences measured on all FH1 cars):
    //  - header: FM3's prefix (type byte 5 / 1 / 3), on car models the 0x50 bytes FM4 and FH both hold before the format block
    //    (0x4C zeros + 1), then the FH light block (u32 E + E x 0x20, main files only), then the format block with FH's word
    //    0x11 (FM3 0xD) and 0x10 (FM3 0xB), FM3's records and 0x114 bytes, FM3's 4 blocks + 11 default ones, the end floats
    //    (FM4's brake values where FM3 brakes have 0), the closing words; wheels: the 12 tyre fit floats measured on the FM3
    //    wheel (WheelMeasures) in front of the format block;
    //  - sections: marker 5, Pre = FM3's word before VbTest2, PostName / AfterSubs / Mid 3, Post9 (deformable flag, FH word 3),
    //    Unk1c 1.0 + the mean vertex position; subsections: Pre5 0000000300, UV offset / scale per group of subsections sharing
    //    vertices (Motorsport3UvGroups), the fixed 36 bytes, Three 4, IndexWord 0; absurd FM3 bounds collapsed, zero bounds
    //    (FM3 brakes) set from the vertices, bounds grown where FM3 vertices lie outside them;
    //  - vertices: FM3's own read into the neutral vertex (CarbinNeutral.ReadNeutral: 40-byte car, 44-byte wheel, 16-byte
    //    brake layouts), written as FH 28-byte vertices (CarbinModelToHorizon.WriteHorizonVertices -> EncodeVertex24);
    //  - damage: a part deforms when any FM3 damage word is not 000003FF; its FH table = the FH word of each vertex's move
    //    (DamageWords: FM3 words decoded with the FM2 / FM3 / FM4 formula, written with FH's 2xyz one);
    //  - wheels: the LOD 0 morph table (16 bytes, the same in FM4 and FH) from FM3's rim morph word or the 15" reference scale
    //    (Motorsport3WheelMorph / WheelMorphTable), as the FM3 -> FM4 converter builds it.
    public partial class CarbinModel
    {
        // The model in place: FM3 layout -> FH layout (ToBytes then writes FH blocks with content IDs). lightBlock: u32 E + E x 0x20
        // bytes for a car main model (null = no records, E = 0); ignored on brakes and wheels. Returns one line per section.
        internal string WriteMotorsport3AsHorizon(byte[] lightBlock)
        {
            if (!this.IsMotorsport3)
            {
                throw new InvalidOperationException("Not a Forza Motorsport 3 model.");
            }
            StringBuilder report = new StringBuilder();
            bool brake = this.Type == 1 && ReadU32(this.Head, 4) == 0xD;
            bool wheel = this.Type == 2;
            // the header first: the wheel measures (and wheelMorph) are read from the FM3 vertices
            this.wheelMorph = 1;
            this.Head = this.HorizonHeadFromMotorsport3(brake, wheel, (brake || wheel) ? null : lightBlock);
            foreach (Section section in this.Sections)
            {
                this.Motorsport3SectionToHorizon(section, report);
            }
            this.Type = wheel ? 3u : (brake ? 1u : 5u);
            this.motorsport3 = false;
            this.horizon = true;
            return report.ToString();
        }

        private byte[] HorizonHeadFromMotorsport3(bool brake, bool wheel, byte[] lightBlock)
        {
            byte[] head = this.Head;
            int format = brake ? 4 : (wheel ? 0x18 : 0x104);
            int records = (int) ReadU32(head, format + 12);
            int tail = format + 16 + (records * 140);
            if (ReadU32(head, format) != 0xD || ReadU32(head, format + 4) != 0xB || head.Length != tail + 0x1AC)
            {
                throw new NotSupportedException("FM3 header layout not recognised.");
            }
            using (MemoryStream output = new MemoryStream())
            {
                byte[] prefix = new byte[format];
                Buffer.BlockCopy(head, 0, prefix, 0, format);
                prefix[3] = (byte) (wheel ? 3 : (brake ? 1 : 5));
                output.Write(prefix, 0, prefix.Length);
                if (wheel)
                {
                    foreach (float value in this.WheelMeasures())
                    {
                        WriteF32(output, value);
                    }
                }
                else if (!brake)
                {
                    output.Write(new byte[0x4C], 0, 0x4C);
                    WriteU32(output, 1);
                    byte[] lights = (lightBlock != null && lightBlock.Length >= 4) ? lightBlock : new byte[4];
                    output.Write(lights, 0, lights.Length);
                }
                WriteU32(output, 0x11);   // FH's format word (FM3 0xD, FM4 0x10)
                WriteU32(output, 0x10);
                output.Write(head, format + 8, 8 + (records * 140) + 0x114);
                int blocks = tail + 0x114;
                output.Write(head, blocks, 0x88);
                for (int i = 0; i < 11; i++)
                {
                    foreach (float value in new float[] { 0, 0, 0, 0, 0, 1, 0, 0, 1 })
                    {
                        WriteF32(output, value);
                    }
                }
                float x = ReadF32(head, blocks + 0x88);
                float y = ReadF32(head, blocks + 0x8C);
                if (brake && x == 0 && y == 0)
                {
                    x = BrakeEndX;
                    y = BrakeEndY;
                }
                WriteF32(output, x);
                WriteF32(output, y);
                WriteU32(output, (brake || wheel) ? 0u : 1u);
                WriteU32(output, 1);
                WriteU32(output, 0);
                output.Write(head, blocks + 0x90, 8);
                return output.ToArray();
            }
        }

        private void Motorsport3SectionToHorizon(Section section, StringBuilder report)
        {
            if (CollapseAbsurdBounds(section))
            {
                report.AppendFormat(CultureInfo.InvariantCulture, "{0}: FM3 bounds hold absurd values (about 1.7e38), part made a 1 mm speck like FM4's placeholder parts\r\n", section.Name);
            }
            // the FM3 vertices as they mean (still in FM3's buffers and around FM3's origin)
            NeutralVertex[] lod = this.ReadNeutral(section, false);
            NeutralVertex[] lod0 = this.ReadNeutral(section, true);
            double[] lodPositions = Motorsport3Positions(section, section.Lod);
            double[] lod0Positions = Motorsport3Positions(section, section.Lod0);
            if (IsZeroBounds(section.Bounds))
            {
                SetBounds(section, lodPositions, lod0Positions);   // FM3 brakes carry no bounds
            }
            else if (Escapes(section.Bounds, lodPositions) || Escapes(section.Bounds, lod0Positions))
            {
                GrowBounds(section, lodPositions, lod0Positions);
                report.AppendFormat(CultureInfo.InvariantCulture, "{0}: vertices outside the FM3 bounds, bounds grown\r\n", section.Name);
            }

            bool deformable = HasMotorsport3Damage(section.Lod) || HasMotorsport3Damage(section.Lod0);
            bool morph = this.wheelMorph != 1;
            Table ownMorph = null;
            if (morph)
            {
                ownMorph = Motorsport3WheelMorph(section.Lod0, lod0Positions, this.wheelMorph);
                section.DamageLod = WheelMorphTable(lodPositions, 1);
                section.DamageLod0 = ownMorph ?? WheelMorphTable(lod0Positions, this.wheelMorph);
            }
            else
            {
                section.DamageLod = deformable ? HorizonDamageTable(lod) : new Table();
                section.DamageLod0 = deformable ? HorizonDamageTable(lod0) : new Table();
            }

            foreach (SubSection sub in section.SubSections)
            {
                sub.Pre5 = new byte[] { 0, 0, 0, 3, 0 };
                sub.Fixed36 = new byte[0x24];
                sub.Fixed36[0x23] = 2;
                sub.Uv = new float[8];
                if (sub.Three == 3)
                {
                    sub.Three = 4;
                }
                sub.IndexWord = 0;
            }
            int[] groupOf;
            Motorsport3UvGroups(section, false, out groupOf);   // writes each subsection's UV offset / scale (FM3 halves)
            Motorsport3UvGroups(section, true, out groupOf);

            section.Lod = CarbinModelToHorizon.WriteHorizonVertices(section, lod, null, false);
            section.Lod0 = CarbinModelToHorizon.WriteHorizonVertices(section, lod0, null, true);
            // an empty buffer keeps stride 0, as in FH1's own files (and the FM3 -> FM4 -> FH chain)

            section.Marker = new byte[] { 0, 0, 0, 5 };
            section.Unk1c[0] = 0x3F;
            section.Unk1c[1] = 0x80;
            section.Unk1c[2] = 0;
            section.Unk1c[3] = 0;
            double[] mean = (lod0Positions.Length > 0) ? lod0Positions : lodPositions;
            if (mean.Length > 0)
            {
                for (int c = 0; c < 3; c++)
                {
                    double sum = 0;
                    for (int i = c; i < mean.Length; i += 3)
                    {
                        sum += mean[i];
                    }
                    byte[] value = BitConverter.GetBytes((float) ((sum / (mean.Length / 3)) - section.Bounds[c]));
                    for (int k = 0; k < 4; k++)
                    {
                        section.Unk1c[4 + (c * 4) + k] = value[3 - k];
                    }
                }
            }
            section.Pre = new byte[] { (byte) (section.VbTest1 >> 24), (byte) (section.VbTest1 >> 16), (byte) (section.VbTest1 >> 8), (byte) section.VbTest1 };
            section.VbTest1 = 0;
            foreach (byte[] word in new byte[][] { section.PostName, section.AfterSubs })
            {
                if (word != null && word.Length >= 4 && ReadU32(word, 0) == 2)
                {
                    word[3] = 3;
                }
            }
            section.Post9 = new byte[] { 0, 0, 0, 1, (byte) ((deformable || morph) ? 1 : 0), 0, 0, 0, 3 };
            section.Mid = new byte[] { 0, 0, 0, 3 };
            report.AppendFormat(CultureInfo.InvariantCulture, "{0}: lod {1} lod0 {2} vertices{3}{4}\r\n", section.Name, section.Lod.Count, section.Lod0.Count, deformable ? ", deformable (FH damage words from the FM3 moves)" : "",
                !morph ? "" : (ownMorph != null) ? ", lod0 morph target from the FM3 morph word" : string.Format(CultureInfo.InvariantCulture, ", lod0 morph target x{0:0.###}", this.wheelMorph));
        }

        // FH damage table (4 bytes per vertex, big-endian): the FH word of each vertex's move; 0 (no move) where the vertex has none.
        internal static Table HorizonDamageTable(NeutralVertex[] vertices)
        {
            Table table = new Table();
            if (vertices == null || vertices.Length == 0)
            {
                return table;
            }
            table.Count = vertices.Length;
            table.Stride = 4;
            table.Data = new byte[vertices.Length * 4];
            for (int i = 0; i < vertices.Length; i++)
            {
                NeutralVertex v = vertices[i];
                uint word = !v.Deforms ? 0u : v.DamageHorizon ? v.DamageWord : DamageWords.HorizonWord(v.Move);
                table.Data[i * 4] = (byte) (word >> 24);
                table.Data[(i * 4) + 1] = (byte) (word >> 16);
                table.Data[(i * 4) + 2] = (byte) (word >> 8);
                table.Data[(i * 4) + 3] = (byte) word;
            }
            return table;
        }
    }
}
