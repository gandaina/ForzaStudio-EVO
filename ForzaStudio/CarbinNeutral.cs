namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using Microsoft.Xna.Framework;

    // DIRECT PORTS, phase 1 (2026-12-10, user rule: no port goes through FM4 any more; docs/DIRECT_PORTS.md).
    // The neutral vertex: what a car model vertex MEANS, read from any game's layout, so every target game can write its
    // own layout from it without an FM4 form in between. Values in car space, metres:
    //   position          FM4 / FH: 4 x S16 (unit direction x radius / S) around the section's bounds centre; FM3: 4 halves
    //   UV sets           absolute (FM4 / FH: u16 with the subsection's offset / scale; FM3: halves)
    //   normal, axis Z    FM4 / FH: X and Z axes of the tangent frame quaternion; FM3: the 11:11:10 normal (+16) and the
    //                     word at +36 (the frame's Z axis, as ConvertMotorsport3ToMotorsport4 builds it)
    //   light             the 4 baked values FM4 keeps (FM4 S16 / 32767, FH S8 / 127, FM3 the same 4 S16 at +20)
    //   damage move       metres, decoded with the game's own formula (DamageWords); NoMove when the part does not deform
    //   normal change     FM3 +32 / FM2 +24 (x 2); FM4 / FH have none
    // Wheels and brakes (FM4 / FH 32 / 28 bytes) read like car parts: their morph table stays in the section. FM2 next.
    // FM3 wheels (44 bytes) / brakes (16 bytes): one UV set, axis Z from the faces' UVs as the FM3 -> FM4 converter builds it
    // (they store none); wheels keep the 4 S16 light values (+16) and the rim morph word (+24) in DamageWord, not deforming.
    public class NeutralVertex
    {
        public double[] Position = new double[3];
        public float[] Uv = new float[4];      // u0, v0, u1, v1
        public int UvSets;
        public Vector3 Normal;
        public Vector3 AxisZ;
        public double[] Light = new double[4];  // FM4 / FM3 S16 / 32767, FH S8 / 127 (min -1, as WidenVertices)
        public double[] Lighting16;             // FM2 only: the 16 SNORM16 baked lighting values / 32767 (CarbinNeutralFm2)
        public bool Deforms;                    // the section has damage data for this vertex
        public double[] Move = new double[3];   // metres, fully crushed
        public uint DamageWord;                 // the word as stored, so a target of the same family copies it unchanged
        public bool DamageHorizon;              // DamageWord in FH's form (2xyz) rather than FM2/FM3/FM4's
        public Vector3 NormalChange;
    }

    public partial class CarbinModel
    {
        // The neutral vertices of one buffer of a section (lod0 = the section's Lod0 buffer), in whatever layout this model
        // is open in (FM4, FH, or FM3 with the FM3 opt-in): strides 28 (FH), 32 (FM4), 40 (FM3 car parts), 44 (FM3 wheels),
        // 16 (FM3 brakes).
        public NeutralVertex[] ReadNeutral(Section section, bool lod0)
        {
            VertexBuffer buffer = lod0 ? section.Lod0 : section.Lod;
            NeutralVertex[] result = new NeutralVertex[buffer.Count];
            if (buffer.Count == 0)
            {
                return result;
            }
            bool fm3 = IsMotorsport3Layout(section, buffer);
            int stride = buffer.Stride;
            if (!fm3 && stride != 0x20 && stride != 0x1c)   // FM3: 40, 44 or 16 (IsMotorsport3Layout)
            {
                throw new NotSupportedException(string.Format("{0}: vertex size {1} is not a car part layout this reader knows yet.", section.Name, stride));
            }
            bool horizon = !fm3 && stride == 0x1c;
            double[] positions = Positions(section, buffer);
            Vector3[] faceAxes = (fm3 && stride != 40) ? Motorsport3FaceAxes(section, buffer, positions, lod0) : null;
            SubSection[] owners = fm3 ? null : Owners(section, lod0);
            Table damage = lod0 ? section.DamageLod0 : section.DamageLod;
            bool table = !fm3 && section.IsDeformable && damage.Stride == 4 && damage.Data != null;
            SubSection plain = new SubSection();
            plain.Uv = new float[] { 0, 1, 0, 1, 0, 1, 0, 1 };
            for (int i = 0; i < buffer.Count; i++)
            {
                int o = i * stride;
                NeutralVertex v = new NeutralVertex();
                v.Position[0] = positions[i * 3];
                v.Position[1] = positions[(i * 3) + 1];
                v.Position[2] = positions[(i * 3) + 2];
                v.UvSets = 2;
                if (fm3 && stride != 40)
                {
                    // FM3 wheels (44 bytes) and brakes (16 bytes): position, uv0 (+8), normal (+12); one UV set. Checked 2026-12-11
                    // against ReadNeutral after ConvertMotorsport3ToMotorsport4 on all FM3 wheels (389 files, 4 749 935 vertices)
                    // and brakes (120 files, 51 873): positions <= 17 um, UV <= 0.5 FM4 u16 step, normal / axis Z <= 0.04 deg
                    // (the FM4 form's rounding), light identical (E:\DEV\fm4dev\DirectPorts\fm3wheelneutral).
                    v.UvSets = 1;
                    v.Uv[0] = (float) Half(buffer.Data, o + 8);
                    v.Uv[1] = (float) Half(buffer.Data, o + 10);
                    v.Normal = Packed111110(buffer.Data, o + 12);
                    v.AxisZ = Motorsport3AxisZ(v.Normal, faceAxes[i]);
                    if (stride == 44)
                    {
                        for (int k = 0; k < 4; k++)
                        {
                            v.Light[k] = S16(buffer.Data, o + 16 + (k * 2)) / 32767.0;
                        }
                        // +24 = the rim morph word (11:11:10, 000003FF = still; Motorsport3WheelMorph decodes it), kept as
                        // stored; not a damage word: the vertex does not deform, as an FM4 / FH wheel read here
                        v.DamageWord = ReadU32(buffer.Data, o + 24);
                    }
                    else
                    {
                        // FM3 brakes store no light: the values ConvertMotorsport3ToMotorsport4 writes (WriteTail)
                        byte[] tail = new byte[0x20];
                        WriteTail(tail, v.Normal, 0x20);
                        for (int k = 0; k < 4; k++)
                        {
                            v.Light[k] = S16(tail, 24 + (k * 2)) / 32767.0;
                        }
                    }
                }
                else if (fm3)
                {
                    for (int c = 0; c < 4; c++)
                    {
                        v.Uv[c] = (float) Half(buffer.Data, o + 8 + (c * 2));
                    }
                    v.Normal = Packed111110(buffer.Data, o + 16);
                    v.AxisZ = Packed111110(buffer.Data, o + 36);
                    for (int k = 0; k < 4; k++)
                    {
                        v.Light[k] = S16(buffer.Data, o + 20 + (k * 2)) / 32767.0;
                    }
                    uint word = ReadU32(buffer.Data, o + 28);
                    v.Deforms = true;
                    v.DamageWord = word;
                    v.Move = DamageWords.MotorsportMove(word);
                    v.NormalChange = Packed111110(buffer.Data, o + 32) * 2f;
                }
                else
                {
                    SubSection sub = owners[i] ?? plain;   // a vertex no strip uses: raw / 65535, as the FM3 writer always did
                    {
                        Vector2 uv0 = VertexUv(buffer, i, sub, 0);
                        Vector2 uv1 = VertexUv(buffer, i, sub, 1);
                        v.Uv[0] = uv0.X;
                        v.Uv[1] = uv0.Y;
                        v.Uv[2] = uv1.X;
                        v.Uv[3] = uv1.Y;
                    }
                    Quaternion q = Frame(buffer, i);
                    v.Normal = Vector3.Transform(Vector3.UnitX, q);
                    v.AxisZ = Vector3.Transform(Vector3.UnitZ, q);
                    for (int k = 0; k < 4; k++)
                    {
                        v.Light[k] = horizon ? Math.Max(-1.0, ((sbyte) buffer.Data[o + 24 + k]) / 127.0) : S16(buffer.Data, o + 24 + (k * 2)) / 32767.0;
                    }
                    if (table && i < damage.Count && (i * 4) + 4 <= damage.Data.Length)
                    {
                        uint word = ReadU32(damage.Data, i * 4);
                        v.Deforms = true;
                        v.DamageWord = word;
                        v.DamageHorizon = horizon;
                        // 28-byte vertices = an FH file as read (ConvertSectionsToMotorsport4 widens them and converts the words)
                        v.Move = horizon ? DamageWords.HorizonMove(word) : DamageWords.MotorsportMove(word);
                    }
                }
                result[i] = v;
            }
            return result;
        }

        // FM3 wheel / brake vertices (44 / 16 bytes) store no frame axis. ConvertMotorsport3ToMotorsport4 takes dP/dv from the
        // UVs of the faces (Motorsport3Vertices); this is that loop as it stands there, per vertex the sum over the faces of
        // the buffer's LOD group that use it.
        private static Vector3[] Motorsport3FaceAxes(Section section, VertexBuffer buffer, double[] positions, bool lod0)
        {
            int stride = buffer.Stride;
            Vector3[] bitangents = new Vector3[buffer.Count];
            foreach (SubSection sub in section.SubSections)
            {
                if ((sub.Lod == 0) != lod0)
                {
                    continue;
                }
                foreach (int[] face in StripTriangles(sub))
                {
                    if (face[0] >= buffer.Count || face[1] >= buffer.Count || face[2] >= buffer.Count)
                    {
                        continue;
                    }
                    Vector3[] p = new Vector3[3];
                    float[] u = new float[3];
                    float[] v = new float[3];
                    for (int k = 0; k < 3; k++)
                    {
                        int i = face[k];
                        p[k] = new Vector3((float) positions[i * 3], (float) positions[(i * 3) + 1], (float) positions[(i * 3) + 2]);
                        u[k] = (float) Half(buffer.Data, (i * stride) + 8);
                        v[k] = (float) Half(buffer.Data, (i * stride) + 10);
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

        // The frame's Z axis WriteFrame builds from a normal and dP/dv (Z = -dP/dv in the normal's plane, the same fallback
        // without UVs), as a vector rather than a quaternion: what ReadNeutral returns for the converted FM4 vertex, unrounded.
        private static Vector3 Motorsport3AxisZ(Vector3 n, Vector3 bitangent)
        {
            if (n.LengthSquared() < 1e-12f)
            {
                n = Vector3.UnitY;
            }
            n.Normalize();
            Vector3 v = bitangent - (n * Vector3.Dot(n, bitangent));
            if (v.LengthSquared() < 1e-12f)
            {
                Vector3 axis = (Math.Abs(n.Z) < 0.9f) ? Vector3.UnitZ : Vector3.UnitX;
                v = -(axis - (n * Vector3.Dot(n, axis)));
            }
            v.Normalize();
            return -v;
        }

        // FM3's car part vertex (40 bytes) from neutral vertices: same bytes as the old FM4 -> FM3 buffer writer (neutralchk,
        // Supra). Damage: an FM2/FM3/FM4 word is copied as it is; an FH word is converted from its move
        // (DamageWords.MotorsportWord); no damage data = 3FF.
        public static VertexBuffer WriteMotorsport3Vertices(Section section, NeutralVertex[] vertices)
        {
            return WriteMotorsport3Vertices(section, vertices, 40, null, null);
        }

        // FM3's vertices of any kind from neutral vertices (FM4 or FH source alike, direct ports 2026-12-10):
        //  - 40 bytes, car parts: position (4 halves: unit direction from the bounds centre + distance), UV0 + UV1 halves, the
        //    normal (11:11:10), the 4 light values (S16), the damage word, the normal change, the frame's Z axis;
        //  - 16 bytes, brakes: position, UV0, normal;
        //  - 44 bytes, wheels: position, UV0, normal, the 4 light values, FM3's constant 20 bytes, the rim morph word at +24
        //    when the wheel keeps its morph (morphMove, Motorsport3MorphWord).
        // positions: null = the vertices' own; else 3 doubles per vertex (a wheel lod0 resized or baked for FM3).
        public static VertexBuffer WriteMotorsport3Vertices(Section section, NeutralVertex[] vertices, int stride, double[] positions, double[] morphMove)
        {
            VertexBuffer result = new VertexBuffer();
            if (vertices.Length == 0)
            {
                return result;     // FM3 writes an empty buffer with stride 0
            }
            if (stride != 40 && stride != 16 && stride != 44)
            {
                throw new ArgumentException("FM3 vertex size " + stride + " is not known.");
            }
            result.Count = vertices.Length;
            result.Stride = stride;
            result.Data = new byte[vertices.Length * stride];
            for (int i = 0; i < vertices.Length; i++)
            {
                NeutralVertex v = vertices[i];
                int o = i * stride;
                double[] d = new double[3];
                double length = 0;
                for (int c = 0; c < 3; c++)
                {
                    double center = (section.Bounds[3 + c] + section.Bounds[6 + c]) / 2;
                    double p = (positions != null) ? positions[(i * 3) + c] : v.Position[c];
                    d[c] = p - section.Bounds[c] - center;
                    length += d[c] * d[c];
                }
                length = Math.Sqrt(length);
                for (int c = 0; c < 3; c++)
                {
                    WriteHalf(result.Data, o + (c * 2), (length > 1e-12) ? d[c] / length : 0);
                }
                WriteHalf(result.Data, o + 6, length);
                int uvs = (stride == 40) ? 4 : 2;
                for (int c = 0; c < uvs; c++)
                {
                    WriteHalf(result.Data, o + 8 + (c * 2), v.Uv[c]);
                }
                if (stride == 40)
                {
                    WritePacked111110(result.Data, o + 16, v.Normal);
                    WriteLight(result.Data, o + 20, v.Light);
                    uint word = Motorsport3PlainDamage;
                    if (v.Deforms)
                    {
                        word = v.DamageHorizon ? DamageWords.MotorsportWord(v.Move) : v.DamageWord;
                    }
                    WriteBigU32(result.Data, o + 28, word);
                    WritePacked111110(result.Data, o + 32, v.NormalChange * 0.5f);
                    WritePacked111110(result.Data, o + 36, v.AxisZ);
                    continue;
                }
                WritePacked111110(result.Data, o + 12, v.Normal);
                if (stride == 44)
                {
                    WriteLight(result.Data, o + 16, v.Light);
                    Buffer.BlockCopy(Motorsport3WheelTail, 0, result.Data, o + 24, 20);
                    if (morphMove != null && morphMove.Length == vertices.Length * 3)
                    {
                        // +28 (the normal change of the morph) stays 0: on FM3's own wheels no rule from the move predicts it
                        // better than 0 (fm43 study, 962 880 vertices: mean error 0.057 with 0, 0.054-0.071 with scale rules).
                        WriteBigU32(result.Data, o + 24, Motorsport3MorphWord(morphMove[i * 3], morphMove[(i * 3) + 1], morphMove[(i * 3) + 2]));
                    }
                }
            }
            return result;
        }

        private static void WriteLight(byte[] data, int offset, double[] light)
        {
            for (int k = 0; k < 4; k++)
            {
                int s = (int) Math.Round(light[k] * 32767.0);
                WriteS16(data, offset + (k * 2), Math.Max(-32768, Math.Min(32767, s)));
            }
        }
    }
}
