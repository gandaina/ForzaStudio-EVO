namespace ForzaStudio
{
    using System;
    using Microsoft.Xna.Framework;

    // Direct ports (docs/DIRECT_PORTS.md, prototype 2026-12-11, E:\DEV\fm4dev\DirectPorts\fm2neutral): FM2's 60-byte car
    // vertex <-> the neutral vertex (CarbinNeutral.cs), so no port to or from FM2 goes through the FM4 form.
    //
    // FM2 vertex (Fm2CarbinModel header, tools/010Templates/FM2_CarBin.bt) -> neutral:
    //   +0  position, 4 halves around the part's origin  -> Position (car space, metres)
    //   +8  UV0, 2 offset-binary words                    -> Uv[0], Uv[1] in FM4's meaning (= - FM2 value, ForzaVertex.Fm2Uv),
    //                                                        x CarbonFibreScale on carbon fibre meshes (FM4 puts the weave's
    //                                                        tiling in the UVs; FromMotorsport4 divides it out again)
    //   +12 UV1, always 0 in FM2                          -> not read (UvSets 1); written 0
    //   +16 normal 11:11:10                               -> Normal (as stored, not normalised: the round trip stays exact)
    //   +20 damage word, FM3 / FM4 encoding                -> DamageWord (copied as is), Move (DamageWords.MotorsportMove)
    //   +24 normal change 11:11:10, x 2                   -> NormalChange (same scale as FM3's +32)
    //   +28 16 SNORM16 baked spherical harmonics          -> Lighting16 (/ 32767); FM2 only, Light[] stays 0
    // FM2 has no tangent frame (AxisZ stays 0) and no LOD 0 (user rule: Copy Part like for like).
    public partial class Fm2CarbinModel
    {
        // The neutral vertices of one part (its vertex numbers = its mesh indices).
        public NeutralVertex[] ReadNeutral(Part part)
        {
            int count = part.VertexCount;
            NeutralVertex[] result = new NeutralVertex[count];
            if (count == 0)
            {
                return result;
            }
            if (this.BufferOf(part).Stride != VertexStride)
            {
                // wheels\por_550_56: 64-byte vertices, the one FM2 model of another layout
                throw new NotSupportedException(string.Format("{0}: vertex size {1} is not FM2's car vertex ({2}).", part.Name, this.BufferOf(part).Stride, VertexStride));
            }
            byte[] d = this.BufferOf(part).Data;
            double[] positions = this.Positions(part);
            bool[] carbon = CarbonFibreVertices(part, count);
            for (int i = 0; i < count; i++)
            {
                int o = this.VertexOffset(part, i);
                NeutralVertex v = new NeutralVertex();
                v.Position[0] = positions[i * 3];
                v.Position[1] = positions[(i * 3) + 1];
                v.Position[2] = positions[(i * 3) + 2];
                v.UvSets = 1;
                float scale = carbon[i] ? CarbonFibreScale : 1f;
                v.Uv[0] = (0f - ForzaVertex.Fm2Uv((ushort) ReadU16(d, o + VertexUv0))) * scale;
                v.Uv[1] = (0f - ForzaVertex.Fm2Uv((ushort) ReadU16(d, o + VertexUv0 + 2))) * scale;
                v.Normal = CarbinModel.ReadPacked111110(d, o + VertexNormal);
                uint word = ReadU32(d, o + VertexDamage);
                v.Deforms = true;
                v.DamageWord = word;
                v.Move = DamageWords.MotorsportMove(word);
                v.NormalChange = CarbinModel.ReadPacked111110(d, o + VertexUnknown) * 2f;
                v.Lighting16 = new double[16];
                for (int k = 0; k < 16; k++)
                {
                    v.Lighting16[k] = ((short) ReadU16(d, o + VertexLighting + (k * 2))) / 32767.0;
                }
                result[i] = v;
            }
            return result;
        }

        // FM2 vertices (60 bytes each) for 'part' from neutral vertices, in the order given.
        //  keepBounds: positions around the part's present origin (Bounds[0..2], the round trip / a part edited in place);
        //              else new bounds as the port writer sets them (EncodePositions: box centre, min = -max).
        //  UV0 = - Uv / CarbonFibreScale on carbon fibre meshes of 'part' (as FromMotorsport4); UV1 0.
        //  Damage: an FM2 / FM3 / FM4 word as it is, an FH word converted from its move, no damage data = 000003FF.
        //  +24: NormalChange / 2 (0 from FM4 / FH sources, which have none). Lighting16 null (not an FM2 source): 0, the
        //  caller fills it (donor or computed lighting).
        public static byte[] WriteMotorsport2Vertices(Part part, NeutralVertex[] vertices, bool keepBounds)
        {
            byte[] local = new byte[vertices.Length * VertexStride];
            if (vertices.Length == 0)
            {
                return local;
            }
            bool[] carbon = CarbonFibreVertices(part, vertices.Length);
            double[] positions = new double[vertices.Length * 3];
            for (int i = 0; i < vertices.Length; i++)
            {
                NeutralVertex v = vertices[i];
                int o = i * VertexStride;
                for (int c = 0; c < 3; c++)
                {
                    positions[(i * 3) + c] = v.Position[c];
                }
                float scale = carbon[i] ? CarbonFibreScale : 1f;
                for (int c = 0; c < 2; c++)
                {
                    ushort raw = ForzaVertex.Fm2UvWord((0f - v.Uv[c]) / scale);
                    local[o + VertexUv0 + (c * 2)] = (byte) (raw >> 8);
                    local[o + VertexUv0 + (c * 2) + 1] = (byte) raw;
                }
                CarbinModel.WritePacked111110Big(local, o + VertexNormal, v.Normal);
                WriteU32(local, o + VertexDamage, Motorsport2DamageWord(v));
                if (v.NormalChange != Vector3.Zero)
                {
                    CarbinModel.WritePacked111110Big(local, o + VertexUnknown, v.NormalChange * 0.5f);
                }
                if (v.Lighting16 != null)
                {
                    for (int k = 0; k < 16; k++)
                    {
                        int s = Math.Max(-32768, Math.Min(32767, (int) Math.Round(v.Lighting16[k] * 32767.0)));
                        local[o + VertexLighting + (k * 2)] = (byte) (s >> 8);
                        local[o + VertexLighting + (k * 2) + 1] = (byte) s;
                    }
                }
            }
            if (keepBounds)
            {
                EncodePositionsAround(part, local, positions);
            }
            else
            {
                EncodePositions(part, local, positions);
            }
            return local;
        }

        // The damage word an FM2 vertex gets from a neutral vertex (FM2 = FM3 = FM4 encoding).
        public static uint Motorsport2DamageWord(NeutralVertex v)
        {
            if (!v.Deforms)
            {
                return DamageWords.MotorsportNone;
            }
            return v.DamageHorizon ? DamageWords.MotorsportWord(v.Move) : v.DamageWord;
        }

        // Positions written as 4 halves around the part's origin, bounds unchanged: w = the distance as a half (or the half
        // just below / above it), xyz = offset / w; of the three the w whose origin + xyz * w lands nearest the position
        // (the distance's own half on a tie). On a position read from FM2 that gives the stored halves back (the game's
        // xyz are not exactly unit length, so its w is sometimes one step off the distance).
        private static void EncodePositionsAround(Part part, byte[] local, double[] positions)
        {
            int count = local.Length / VertexStride;
            byte[] h = new byte[8];
            byte[] best = new byte[8];
            for (int i = 0; i < count; i++)
            {
                int o = i * VertexStride;
                double[] d = new double[3];
                double length = 0;
                for (int c = 0; c < 3; c++)
                {
                    d[c] = positions[(i * 3) + c] - part.Bounds[c];
                    length += d[c] * d[c];
                }
                length = Math.Sqrt(length);
                CarbinModel.WriteHalfBig(h, 6, length);
                int w0 = (h[6] << 8) | h[7];
                double bestError = double.MaxValue;
                foreach (int step in new int[] { 0, -1, 1 })
                {
                    int raw = w0 + step;
                    if (raw < 0 || raw >= 0x7C00)
                    {
                        continue;
                    }
                    h[6] = (byte) (raw >> 8);
                    h[7] = (byte) raw;
                    double w = Half(h, 6);
                    double error = 0;
                    for (int c = 0; c < 3; c++)
                    {
                        CarbinModel.WriteHalfBig(h, c * 2, (w > 1e-12) ? d[c] / w : 0);
                        error += Math.Abs((Half(h, c * 2) * w) - d[c]);
                    }
                    if (error < bestError)
                    {
                        bestError = error;
                        Buffer.BlockCopy(h, 0, best, 0, 8);
                    }
                }
                Buffer.BlockCopy(best, 0, local, o, 8);
            }
        }

        // Per vertex of the part: true when the first mesh (in mesh order) that uses it is carbon fibre (the owner rule of
        // FromMotorsport4).
        private static bool[] CarbonFibreVertices(Part part, int count)
        {
            bool[] carbon = new bool[count];
            bool[] owned = new bool[count];
            foreach (Mesh mesh in part.Meshes)
            {
                bool cf = IsCarbonFibre(mesh.MaterialName);
                foreach (int index in mesh.Indices)
                {
                    if (index >= 0 && index < count && !owned[index])
                    {
                        owned[index] = true;
                        carbon[index] = cf;
                    }
                }
            }
            return carbon;
        }

        private static int ReadU16(byte[] d, int o)
        {
            return (d[o] << 8) | d[o + 1];
        }

        private static uint ReadU32(byte[] d, int o)
        {
            return (uint) ((d[o] << 24) | (d[o + 1] << 16) | (d[o + 2] << 8) | d[o + 3]);
        }

        private static void WriteU32(byte[] d, int o, uint value)
        {
            d[o] = (byte) (value >> 24);
            d[o + 1] = (byte) (value >> 16);
            d[o + 2] = (byte) (value >> 8);
            d[o + 3] = (byte) value;
        }
    }
}
