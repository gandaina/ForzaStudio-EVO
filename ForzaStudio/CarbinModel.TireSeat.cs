using System;
using System.Collections.Generic;
using System.Globalization;

namespace ForzaStudio
{
    // The tire seat ring FM3 needs on a wheel's LOD 0 (user 2026-11-22: FM2-born wheels in FM3 showed bare rims, no tire).
    // FM3 has no tire mesh in LOD 0: it draws its generic tire (tirea / TireB / TireC) and, unlike FM4, whose wheel header holds
    // the 12 tire measures, it can only take them from the geometry: the LOD 0 'wheel_black' mesh. On FM3's own wheels that mesh
    // is always a ring 2-4 mm wide on the inner side (x from the LOD 0 minimum) at the LOD 0 rim's largest radius, ~160 vertices
    // (E:\DEV\fm4dev\FHtoFM3\wblack.exe, 25 wheels). FM2 has no LOD 0; the LOD 0 rebuilt from LOD 1 has no wheel_black.
    // Here, on the FM4-form wheel before it becomes FM3's, a wheel_black LOD 0 mesh is made of the LOD 0 vertices already on that
    // ring (inner side, largest radius): a copy of a LOD 0 mesh (its material slot, UV range and flags) renamed wheel_black, with
    // triangles between neighbouring ring vertices by angle. No vertex is added or moved.
    public partial class CarbinModel
    {
        private const double TireSeatWidth = 0.004;      // FM3's rings: 0.002-0.004 wide along the axis
        private const double TireSeatRadiusSlack = 0.004;

        // Returns a report line, or null when the wheel has its wheel_black LOD 0 mesh already (or nothing to build it on).
        public string AddTireSeatRing()
        {
            if (this.Sections.Count == 0)
            {
                return null;
            }
            int sectionIndex = 0;
            Section section = this.Sections[sectionIndex];
            int template = -1;
            for (int k = 0; k < section.SubSections.Count; k++)
            {
                SubSection sub = section.SubSections[k];
                if (sub.Lod != 0)
                {
                    continue;
                }
                if (string.Equals(sub.Name, "wheel_black", StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }
                if (template < 0 || string.Equals(sub.Name, "inner_rim", StringComparison.OrdinalIgnoreCase))
                {
                    template = k;
                }
            }
            if (template < 0 || section.Lod0 == null || section.Lod0.Count == 0)
            {
                return null;
            }
            // FM4 form (the port, before conversion) or FM3 itself (a built pack's wheel, mended in place)
            double[] p = this.motorsport3 ? Motorsport3Positions(section, section.Lod0) : Positions(section, section.Lod0);
            int count = p.Length / 3;
            // The LOD 0 vertices the meshes use: the ring is measured on them only.
            HashSet<int> used = new HashSet<int>();
            foreach (SubSection sub in section.SubSections)
            {
                if (sub.Lod != 0)
                {
                    continue;
                }
                foreach (int index in sub.Indices)
                {
                    if (!IsRestart(sub, index) && index < count)
                    {
                        used.Add(index);
                    }
                }
            }
            double xMin = double.MaxValue;
            double rMax = 0;
            foreach (int i in used)
            {
                xMin = Math.Min(xMin, p[i * 3]);
                rMax = Math.Max(rMax, Radius(p, i));
            }
            // The ring: vertices at the largest radius near the inner side. Widened step by step if too few.
            List<int> ring = new List<int>();
            for (double width = TireSeatWidth; width <= 0.05 && ring.Count < 8; width *= 2)
            {
                ring.Clear();
                foreach (int i in used)
                {
                    if (p[i * 3] <= xMin + width && Radius(p, i) >= rMax - TireSeatRadiusSlack)
                    {
                        ring.Add(i);
                    }
                }
            }
            if (ring.Count < 3)
            {
                return string.Format("tire seat: no LOD 0 vertices at the rim's edge (radius {0:0.000}): wheel_black not made, FM3 may draw no tire", rMax);
            }
            ring.Sort(delegate(int a, int b) { return Angle(p, a).CompareTo(Angle(p, b)); });
            int copyIndex = this.DuplicateSubSection(sectionIndex, template);
            SubSection copy = section.SubSections[copyIndex];
            copy.Name = "wheel_black";
            int restart = Restart(copy);
            List<int> indices = new List<int>();
            // A fan of thin triangles round the ring: each neighbour pair with the next vertex, one strip each.
            for (int i = 0; i < ring.Count; i++)
            {
                if (indices.Count > 0)
                {
                    indices.Add(restart);
                }
                indices.Add(ring[i]);
                indices.Add(ring[(i + 1) % ring.Count]);
                indices.Add(ring[(i + 2) % ring.Count]);
            }
            copy.Indices.Clear();
            copy.Indices.AddRange(indices);
            double ringMin = double.MaxValue;
            double ringMax = double.MinValue;
            foreach (int i in ring)
            {
                ringMin = Math.Min(ringMin, p[i * 3]);
                ringMax = Math.Max(ringMax, p[i * 3]);
            }
            return string.Format("tire seat: wheel_black LOD 0 made (FM3 fits its tire on it) from {0} rim vertices, x {1:0.000}..{2:0.000}, radius {3:0.000}, on the slot of {4}",
                ring.Count, ringMin, ringMax, rMax, section.SubSections[template].Name);
        }

        // The same LOD 0 sizing as the FM4 -> FM3 conversion (SizeWheelLod0ForMotorsport3), on a wheel already in FM3 form (a
        // built pack mended in place): LOD 0 scaled about the axis to 'radius' when outside FM3's band; both buffers written again
        // (FM3 positions hang on the bounds' centre, which may grow). Returns the report line, or null when nothing changed.
        public string SizeMotorsport3WheelLod0(double radius)
        {
            if (!this.motorsport3 || this.Sections.Count == 0)
            {
                throw new InvalidOperationException("Not an FM3 wheel model.");
            }
            Section section = this.Sections[0];
            double[] lod = Motorsport3Positions(section, section.Lod);
            double[] lod0 = Motorsport3Positions(section, section.Lod0);
            this.Motorsport3WheelRadius = radius;
            string line = this.SizeWheelLod0ForMotorsport3(section, lod0);
            if (line == null)
            {
                return null;
            }
            if (OutsideBounds(section.Bounds, lod0))
            {
                GrowBounds(section, lod, lod0);
            }
            Motorsport3Encode(section, section.Lod, lod);
            Motorsport3Encode(section, section.Lod0, lod0);
            return line;
        }

        // A LOD 0 rebuilt from an FM2 LOD 1 (user 2026-11-30: see-through line between tire and rim close up, FM2 -> FM4/FM3):
        // its rim edge has 30 sides (sag 1.0 mm at the 15" reference), FM4's own 80-90 (0.15 mm, 8 wheels), and the game's
        // round tire sits at the rim's largest radius, so a crescent opens between two edge vertices. Here the LOD 0 vertices
        // within 1 mm of the rim's largest radius go out by 1 / cos(pi / sides): every side's middle is then at the old
        // largest radius, under the tire. Header floats untouched. 'morph': the LOD 0 morph table's scale (MakeWheelMorph),
        // the table is rebuilt; 0 = no table. FM4 form, or FM3 itself (a built FM3 wheel mended in place, no morph).
        // Returns the report line, or null when nothing changed.
        public string RoundRimEdgeLod0(double morph)
        {
            if (this.Sections.Count == 0)
            {
                return null;
            }
            Section section = this.Sections[0];
            if (section.Lod0 == null || section.Lod0.Count == 0)
            {
                return null;
            }
            double[] lod = this.motorsport3 ? Motorsport3Positions(section, section.Lod) : Positions(section, section.Lod);
            double[] lod0 = this.motorsport3 ? Motorsport3Positions(section, section.Lod0) : Positions(section, section.Lod0);
            double rMax;
            HashSet<int> all;
            int sides = RimEdgeSides(section, lod0, out rMax, out all);
            if (sides == 0)
            {
                return null;
            }
            double grow = 1 / Math.Cos(Math.PI / sides);
            // Under 12 sides it is not the edge's polygon but a few vertices that stand out (9 of 281 FM2 rims, FER_62_F430GT_06: the
            // edge went out by 24%, 2026-12-16): left as it is.
            if ((grow - 1) * rMax < 0.0003 || sides < 12)
            {
                return null;
            }
            int moved = 0;
            foreach (int i in all)
            {
                if (Radius(lod0, i) >= rMax - 0.001)
                {
                    lod0[(i * 3) + 1] *= grow;
                    lod0[(i * 3) + 2] *= grow;
                    moved++;
                }
            }
            if (this.motorsport3)
            {
                // as SizeMotorsport3WheelLod0: FM3 positions hang on the bounds' centre, which may grow
                if (OutsideBounds(section.Bounds, lod0))
                {
                    GrowBounds(section, lod, lod0);
                }
                Motorsport3Encode(section, section.Lod, lod);
                Motorsport3Encode(section, section.Lod0, lod0);
                return string.Format(CultureInfo.InvariantCulture, "rim edge LOD 0 (FM3): {0} sides, {1} vertices at radius {2:0.0000} moved out x{3:0.0000} (sides' middles at the tire's radius)", sides, moved, rMax, grow);
            }
            if (morph > 0 && section.DamageLod0 != null && section.DamageLod0.Stride == 16 && section.DamageLod0.Count == section.Lod0.Count)
            {
                section.DamageLod0 = WheelMorphTable(lod0, morph);
            }
            Reencode(section, lod, lod0);
            return string.Format(CultureInfo.InvariantCulture, "rim edge LOD 0: {0} sides, {1} vertices at radius {2:0.0000} moved out x{3:0.0000} (sides' middles at the tire's radius)", sides, moved, rMax, grow);
        }

        // How far a LOD 0 rim edge's sides' middles are inside its largest vertex radius: rMax x (1 - cos(pi / sides)) when that is
        // 0.3 mm or more (a rim RoundRimEdgeLod0 moved out, or a coarse one), else 0 (FM4's own rims, 80-90 sides: 0.15 mm).
        internal static double RimEdgeSag(Section section, double[] lod0)
        {
            double rMax;
            HashSet<int> all;
            int sides = RimEdgeSides(section, lod0, out rMax, out all);
            if (sides == 0)
            {
                return 0;
            }
            double sag = rMax * (1 - Math.Cos(Math.PI / sides));
            return (sag < 0.0003) ? 0 : sag;
        }

        // The fewest sides of the LOD 0 rim materials reaching the rim's largest radius (rMax); 'all' = every LOD 0 vertex of
        // the rim materials and outer_rim. 0 when there is no rim edge.
        private static int RimEdgeSides(Section section, double[] lod0, out double rMax, out HashSet<int> all)
        {
            int count = lod0.Length / 3;
            // LOD 0 rim vertices per material (no tire, no blur, no outer_rim: on a rebuilt LOD 0 it is the zero-area ring)
            Dictionary<string, HashSet<int>> rims = new Dictionary<string, HashSet<int>>(StringComparer.OrdinalIgnoreCase);
            all = new HashSet<int>();
            rMax = 0;
            foreach (SubSection sub in section.SubSections)
            {
                string name = sub.Name.ToLowerInvariant();
                if (sub.Lod != 0 || name == "tire" || name == "tyre" || name.StartsWith("blur"))
                {
                    continue;
                }
                foreach (int index in sub.Indices)
                {
                    if (IsRestart(sub, index) || index < 0 || index >= count)
                    {
                        continue;
                    }
                    all.Add(index);
                    if (name != "outer_rim")
                    {
                        if (!rims.ContainsKey(name))
                        {
                            rims[name] = new HashSet<int>();
                        }
                        rims[name].Add(index);
                    }
                }
            }
            foreach (HashSet<int> set in rims.Values)
            {
                foreach (int i in set)
                {
                    rMax = Math.Max(rMax, Radius(lod0, i));
                }
            }
            if (rMax <= 0)
            {
                return 0;
            }
            // the fewest sides of the materials that reach the edge
            int sides = int.MaxValue;
            foreach (HashSet<int> set in rims.Values)
            {
                HashSet<long> angles = new HashSet<long>();
                foreach (int i in set)
                {
                    if (Radius(lod0, i) >= rMax - 0.001)
                    {
                        angles.Add((long) Math.Round(Angle(lod0, i) * 1800 / Math.PI));
                    }
                }
                if (angles.Count >= 3)
                {
                    sides = Math.Min(sides, angles.Count);
                }
            }
            return (sides == int.MaxValue) ? 0 : sides;
        }

        private static double Radius(double[] p, int i)
        {
            return Math.Sqrt((p[(i * 3) + 1] * p[(i * 3) + 1]) + (p[(i * 3) + 2] * p[(i * 3) + 2]));
        }

        private static double Angle(double[] p, int i)
        {
            return Math.Atan2(p[(i * 3) + 2], p[(i * 3) + 1]);
        }
    }
}
