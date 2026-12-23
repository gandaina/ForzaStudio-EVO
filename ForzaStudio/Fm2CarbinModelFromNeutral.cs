namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using Microsoft.Xna.Framework;

    // Direct ports (docs/DIRECT_PORTS.md, prototype 2026-12-11, E:\DEV\fm4dev\DirectPorts\fm2neutral): an FM2 part from
    // the NEUTRAL vertices of any game's section (FM4, FM3 in its own layout, FH as read), the part writer of every port
    // and Copy Part into FM2. Same rules, same bytes as FromMotorsport4 had on FM4 sources (checked on 10 random FM4 cars,
    // fm2neutral\README.md); FromMotorsport4 is now this writer on CarbinModel.ReadNeutral.
    //
    // section: the source section (its name and subsections: material, LOD, strip indices; the topology is the same
    //          object in every game's CarbinModel); lod: its neutral LOD 1-5 vertices (ReadNeutral(section, false)).
    // Subsections of LOD 0 and stripped FH subsections (no index list, PartSource.WithoutStripped) are left out.
    // Damage: borrowDamage = this car's nearest vertex gives the word (the FH rule until now); else the neutral word
    // (Motorsport2DamageWord: FM2 / FM3 / FM4 words as they are, FH words converted from their move).
    public partial class Fm2CarbinModel
    {
        // FromMotorsport4 on the neutral reader (the body that replaces the FM4-form one, same bytes).
        public Part FromMotorsport4Neutral(CarbinModel source, string name, string newName, bool borrowDamage, List<string> notes, out byte[] vertices, string preferPart, string replacedPart, bool computeLighting)
        {
            CarbinModel.Section section = source.Find(name);
            if (section == null)
            {
                throw new ArgumentException("The source model has no part " + name + ".");
            }
            NeutralVertex[] lod = source.ReadNeutral(section, false);
            // FromMotorsport4 took the damage table only when it covers the whole buffer (ReadNeutral: vertex by vertex)
            // An FM3 section in its own layout keeps its words in the vertex (no table): deformable when any LOD 0-5 vertex has a word
            // other than 000003FF, the rule of the FM3 -> FM4 conversion (ConvertMotorsport3Section), so the words are the same.
            bool deformable = source.IsMotorsport3 ? (Motorsport3Deforms(section.Lod) || Motorsport3Deforms(section.Lod0))
                : (section.DamageLod.Count == section.Lod.Count && section.DamageLod.Stride == 4 && section.IsDeformable);
            if (!deformable)
            {
                foreach (NeutralVertex v in lod)
                {
                    v.Deforms = false;
                }
            }
            return this.FromNeutral(section, lod, newName, borrowDamage, notes, out vertices, preferPart, replacedPart, computeLighting);
        }

        private static bool Motorsport3Deforms(CarbinModel.VertexBuffer buffer)
        {
            if (buffer == null || buffer.Stride != 40 || buffer.Data == null)
            {
                return false;
            }
            for (int i = 0; i < buffer.Count; i++)
            {
                int o = (i * 40) + 28;
                if (buffer.Data[o] != 0 || buffer.Data[o + 1] != 0 || buffer.Data[o + 2] != 3 || buffer.Data[o + 3] != 0xFF)
                {
                    return true;
                }
            }
            return false;
        }

        public Part FromNeutral(CarbinModel.Section section, NeutralVertex[] lod, string newName, bool borrowDamage, List<string> notes, out byte[] vertices, string preferPart, string replacedPart, bool computeLighting)
        {
            string name = section.Name;
            int bufferCount = lod.Length;
            // vertices the LOD 1-5 meshes use, in order; the others are left out
            bool[] used = new bool[bufferCount];
            CarbinModel.SubSection[] owner = new CarbinModel.SubSection[bufferCount];
            List<CarbinModel.SubSection> subs = new List<CarbinModel.SubSection>();
            foreach (CarbinModel.SubSection sub in section.SubSections)
            {
                if (sub.Lod == 0 || sub.Stripped != null)
                {
                    continue;
                }
                subs.Add(sub);
                foreach (int index in sub.Indices)
                {
                    if (index >= 0 && index < bufferCount)
                    {
                        used[index] = true;
                        if (owner[index] == null)
                        {
                            owner[index] = sub;
                        }
                    }
                }
            }
            if (subs.Count == 0)
            {
                throw new InvalidOperationException(name + ": no LOD 1-5 meshes (an FM2 car has only LODs 1-5).");
            }
            int[] map = new int[bufferCount];
            int count = 0;
            for (int i = 0; i < bufferCount; i++)
            {
                map[i] = used[i] ? count++ : -1;
            }
            if (count >= 0xFFFF)
            {
                throw new InvalidOperationException(string.Format("{0}: {1} vertices, an FM2 part holds at most 65534.", name, count));
            }
            double[] positions = new double[count * 3];
            float[][] uv = new float[count][];
            float[] uvMin = { float.MaxValue, float.MaxValue };
            float[] uvMax = { float.MinValue, float.MinValue };
            for (int i = 0; i < bufferCount; i++)
            {
                if (map[i] < 0)
                {
                    continue;
                }
                int n = map[i];
                positions[n * 3] = lod[i].Position[0];
                positions[(n * 3) + 1] = lod[i].Position[1];
                positions[(n * 3) + 2] = lod[i].Position[2];
                // carbon fibre: FM4 puts the weave's tiling in the UVs, 250 times FM2's (same parts of the 60 cars both games
                // have: span ratio 250.06 U / 249.99 V over 113 meshes, every other material 1.00; fm2t\uvscale.txt)
                float scale = IsCarbonFibre(owner[i].Name) ? CarbonFibreScale : 1f;
                uv[n] = new float[] { -lod[i].Uv[0] / scale, -lod[i].Uv[1] / scale };
                for (int c = 0; c < 2; c++)
                {
                    uvMin[c] = Math.Min(uvMin[c], uv[n][c]);
                    uvMax[c] = Math.Max(uvMax[c], uv[n][c]);
                }
            }
            // Whole-number UV shift (user choice b), per island: vertices joined by the strips' triangles. One island never
            // gets two shifts, so no vertex is split; an island wider than 50 cannot be written. A part inside +-25 as a
            // whole keeps its UVs exactly.
            // A piece wider than that (a long strip of tiled texture: race wings, race bumpers) gets a shift per triangle,
            // in steps of 20 so neighbours mostly share one; its meshes are written one triangle per strip (same winding)
            // and a vertex on the border of two shifts is written twice. Only a single triangle wider than 50 is refused.
            int[] islandOf = null;
            Dictionary<int, int[]> islandShift = new Dictionary<int, int[]>();
            HashSet<int> wide = new HashSet<int>();
            if (uvMin[0] < -UvLimit || uvMax[0] > UvLimit || uvMin[1] < -UvLimit || uvMax[1] > UvLimit)
            {
                islandOf = Islands(subs, map, count, bufferCount);
                Dictionary<int, float[]> range = new Dictionary<int, float[]>();
                for (int n = 0; n < count; n++)
                {
                    float[] r;
                    if (!range.TryGetValue(islandOf[n], out r))
                    {
                        r = new float[] { float.MaxValue, float.MaxValue, float.MinValue, float.MinValue };
                        range[islandOf[n]] = r;
                    }
                    for (int c = 0; c < 2; c++)
                    {
                        r[c] = Math.Min(r[c], uv[n][c]);
                        r[2 + c] = Math.Max(r[2 + c], uv[n][c]);
                    }
                }
                foreach (KeyValuePair<int, float[]> pair in range)
                {
                    int[] s = new int[2];
                    bool fits = true;
                    for (int c = 0; c < 2; c++)
                    {
                        float lo = pair.Value[c], hi = pair.Value[2 + c];
                        if (lo >= -UvLimit && hi <= UvLimit)
                        {
                            continue;
                        }
                        s[c] = (int) Math.Round((lo + hi) / 2);
                        fits &= lo - s[c] >= -UvLimit && hi - s[c] <= UvLimit;
                    }
                    if (fits)
                    {
                        islandShift[pair.Key] = s;
                    }
                    else
                    {
                        wide.Add(pair.Key);
                    }
                }
            }

            // The FM2 vertices: (kept vertex, U shift, V shift). Every kept vertex outside the wide pieces first, in order
            // (with nothing wide: the kept vertices themselves, in order).
            List<int> outVertex = new List<int>();
            List<int[]> outShift = new List<int[]>();
            Dictionary<long, int> outIndex = new Dictionary<long, int>();
            Func<int, int[], int> output = delegate(int n, int[] s)
            {
                long key = ((long) n << 32) | ((long) (s[0] & 0xFFFF) << 16) | (long) (s[1] & 0xFFFF);
                int at;
                if (!outIndex.TryGetValue(key, out at))
                {
                    at = outVertex.Count;
                    outIndex[key] = at;
                    outVertex.Add(n);
                    outShift.Add(s);
                }
                return at;
            };
            int[] none = new int[2];
            Func<int, int[]> shiftOf = delegate(int n)
            {
                int[] s;
                return (islandOf != null && islandShift.TryGetValue(islandOf[n], out s)) ? s : none;
            };
            for (int n = 0; n < count; n++)
            {
                if (islandOf == null || !wide.Contains(islandOf[n]))
                {
                    output(n, shiftOf(n));
                }
            }
            List<List<int>> meshIndices = new List<List<int>>();
            int splitTriangles = 0;
            int squeezedTriangles = 0;
            foreach (CarbinModel.SubSection sub in subs)
            {
                List<int> indices = new List<int>();
                bool rewrite = false;
                if (wide.Count > 0)
                {
                    foreach (int index in sub.Indices)
                    {
                        rewrite |= index >= 0 && index < bufferCount && map[index] >= 0 && wide.Contains(islandOf[map[index]]);
                    }
                }
                if (!rewrite)
                {
                    foreach (int index in sub.Indices)
                    {
                        indices.Add((index >= 0 && index < bufferCount && map[index] >= 0) ? output(map[index], shiftOf(map[index])) : 0xFFFF);
                    }
                }
                else
                {
                    // the strip's triangles in their winding (odd ones swap the first two corners), one strip each
                    List<int> run = new List<int>();
                    List<int> strip = new List<int>(sub.Indices);
                    strip.Add(-1);
                    foreach (int index in strip)
                    {
                        int n = (index >= 0 && index < bufferCount) ? map[index] : -1;
                        if (n >= 0)
                        {
                            run.Add(n);
                            continue;
                        }
                        for (int k = 2; k < run.Count; k++)
                        {
                            int a = run[k - 2], b = run[k - 1], c = run[k];
                            if (a == b || b == c || a == c)
                            {
                                continue;
                            }
                            if ((k % 2) == 1)
                            {
                                int t = a;
                                a = b;
                                b = t;
                            }
                            int[] corners = { a, b, c };
                            int[] s = null;
                            if (wide.Contains(islandOf[a]) || wide.Contains(islandOf[b]) || wide.Contains(islandOf[c]))
                            {
                                s = TriangleShift(uv, corners, name, ref squeezedTriangles);
                                splitTriangles++;
                            }
                            if (indices.Count > 0)
                            {
                                indices.Add(0xFFFF);
                            }
                            foreach (int corner in corners)
                            {
                                indices.Add(output(corner, (s != null && wide.Contains(islandOf[corner])) ? s : shiftOf(corner)));
                            }
                        }
                        run.Clear();
                    }
                }
                meshIndices.Add(indices);
            }
            // only vertices a mesh draws (FM2: the highest index is the part's last vertex, Check)
            bool[] referenced = new bool[outVertex.Count];
            foreach (List<int> indices in meshIndices)
            {
                foreach (int index in indices)
                {
                    if (index != 0xFFFF)
                    {
                        referenced[index] = true;
                    }
                }
            }
            int[] renumber = new int[outVertex.Count];
            List<int> keptVertex = new List<int>();
            List<int[]> keptShift = new List<int[]>();
            for (int v = 0; v < outVertex.Count; v++)
            {
                renumber[v] = referenced[v] ? keptVertex.Count : -1;
                if (referenced[v])
                {
                    keptVertex.Add(outVertex[v]);
                    keptShift.Add(outShift[v]);
                }
            }
            if (keptVertex.Count != outVertex.Count)
            {
                foreach (List<int> indices in meshIndices)
                {
                    for (int k = 0; k < indices.Count; k++)
                    {
                        if (indices[k] != 0xFFFF)
                        {
                            indices[k] = renumber[indices[k]];
                        }
                    }
                }
                outVertex = keptVertex;
                outShift = keptShift;
            }
            if (outVertex.Count >= 0xFFFF)
            {
                throw new InvalidOperationException(string.Format("{0}: {1} vertices after fitting its UVs, an FM2 part holds at most 65534.", name, outVertex.Count));
            }
            int shiftedPieces = 0;
            foreach (int[] s in islandShift.Values)
            {
                shiftedPieces += (s[0] != 0 || s[1] != 0) ? 1 : 0;
            }
            if (notes != null && (shiftedPieces > 0 || splitTriangles > 0))
            {
                notes.Add(string.Format("{0}: UVs moved by whole numbers to fit FM2's +-25 ({1} connected piece{2}{3}); a tiled texture looks the same", newName, shiftedPieces, (shiftedPieces == 1) ? "" : "s",
                    (splitTriangles > 0) ? string.Format(", {0} triangles of wider pieces one by one, {1} vertices written twice", splitTriangles, outVertex.Count - count) : ""));
            }
            if (notes != null && squeezedTriangles > 0)
            {
                notes.Add(string.Format("{0}: {1} triangles of a tiled texture wider than FM2's 50: centred, their UVs held at +-25 (fewer repeats on those triangles only)", newName, squeezedTriangles));
            }

            int[] bufferIndex = new int[count];
            for (int i = 0; i < bufferCount; i++)
            {
                if (map[i] >= 0)
                {
                    bufferIndex[map[i]] = i;
                }
            }
            Donor donor = new Donor(this, preferPart);
            int[] nearest = new int[count];
            byte[][] tail = new byte[count][];     // bytes 24..59 per source vertex (split copies share them)
            for (int n = 0; n < count; n++)
            {
                nearest[n] = -2;
            }
            vertices = new byte[outVertex.Count * VertexStride];
            double[] outPositions = new double[outVertex.Count * 3];
            for (int v = 0; v < outVertex.Count; v++)
            {
                int n = outVertex[v];
                int i = bufferIndex[n];
                NeutralVertex source = lod[i];
                int o = v * VertexStride;
                for (int c = 0; c < 3; c++)
                {
                    outPositions[(v * 3) + c] = positions[(n * 3) + c];
                }
                for (int c = 0; c < 2; c++)
                {
                    ushort raw = ForzaVertex.Fm2UvWord(uv[n][c] - outShift[v][c]);
                    vertices[o + VertexUv0 + (c * 2)] = (byte) (raw >> 8);
                    vertices[o + VertexUv0 + (c * 2) + 1] = (byte) raw;
                }
                Vector3 normal = source.Normal;
                CarbinModel.WritePacked111110Big(vertices, o + VertexNormal, (normal.LengthSquared() > 1e-12f) ? Vector3.Normalize(normal) : Vector3.UnitY);
                if (nearest[n] == -2)
                {
                    tail[n] = new byte[VertexStride];
                    nearest[n] = donor.Fill(new Vector3((float) positions[n * 3], (float) positions[(n * 3) + 1], (float) positions[(n * 3) + 2]), normal,
                        IsSeeThrough(owner[i].Name), tail[n], 0);
                }
                int near = nearest[n];
                if (near >= 0)
                {
                    Buffer.BlockCopy(tail[n], VertexLighting, vertices, o + VertexLighting, VertexStride - VertexLighting);
                }
                // bytes 24..27 (normal change) stay 0: FM4 / FH have no such word and a donor vertex's belongs to another
                // shape (2026-11-27); an FM3 source's +32 word is not used either (as before: the FM4 form dropped it)
                if (borrowDamage && near >= 0)
                {
                    Buffer.BlockCopy(donor.Data(near), donor.Offset(near) + VertexDamage, vertices, o + VertexDamage, 4);
                }
                else
                {
                    WriteU32(vertices, o + VertexDamage, Motorsport2DamageWord(source));
                }
            }

            Part part = new Part();
            Part template = (this.Parts.Count > 0) ? this.Parts[0] : null;
            if (template != null)
            {
                part.PhysicsVersion = template.PhysicsVersion;
                part.GlassVersion = template.GlassVersion;
                part.GlassVertexListVersion = template.GlassVertexListVersion;
                part.GlassIndexListVersion = template.GlassIndexListVersion;
                part.Version = template.Version;
                part.Vertices.Version = template.Vertices.Version;
                part.Vertices.DataVersion = template.Vertices.DataVersion;
                part.Vertices.Stride = template.Vertices.Stride;
                part.MeshListVersion = template.MeshListVersion;
            }
            part.Name = newName;
            for (int k = 0; k < subs.Count; k++)
            {
                Mesh mesh = new Mesh();
                Mesh like = (template != null && template.Meshes.Count > 0) ? template.Meshes[0] : null;
                if (like != null)
                {
                    mesh.MaterialVersion = like.MaterialVersion;
                    mesh.Version = like.Version;
                    mesh.IndexBufferVersion = like.IndexBufferVersion;
                }
                mesh.MaterialName = subs[k].Name;
                mesh.Primitive = 6;
                mesh.Lod = subs[k].Lod;
                mesh.IndexSize = 2;
                mesh.Indices = meshIndices[k];
                part.Meshes.Add(mesh);
            }
            EncodePositions(part, vertices, outPositions);
            if (computeLighting)
            {
                // 2026-11-21: baked lighting computed by rays (Fm2CarbinModelLighting.cs); the donor's values stay only where
                // nothing opaque draws the vertex
                string fitted;
                int lit = this.ComputeLighting(part, vertices, replacedPart, out fitted);
                if (notes != null)
                {
                    notes.Add(string.Format("{0}: baked lighting computed on {1} vertices ({2})", newName, lit, fitted));
                }
            }
            return part;
        }
    }
}
