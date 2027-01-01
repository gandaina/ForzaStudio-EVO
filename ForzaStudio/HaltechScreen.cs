namespace ForzaStudio
{
    using Microsoft.Xna.Framework;
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.IO;

    // The Haltech display in the cockpit (user 2026-12-25: "ogni pezzo che aggiungiamo deve restare spostabile e ridimensionabile"):
    // a part of its own, so the PART tab moves, turns and scales it until the pack is made. The shape is the one made for the Supra
    // RZ kits and seen in game (E:\DEV\fm4dev\InteriorKit\seats\display.cs): body with bevels, six buttons, the screen, the strip of
    // the shift lights over it, a stem to the steering column. It starts where the Supra has it, measured from the steering wheel.
    // Second shape (user 2026-12-26: "troppo grosso", "mancano i loghi sui bottoni"): the outline and the keys of the photos of the
    // real iC-7, the signs on the keys, three quarters of the size: at 186 mm it covered the whole gauge pod of the Abarth 500 (246).
    internal static class HaltechScreen
    {
        // Must contain "interior", or the game does not draw the dash on it (seen in game, kits of 2026-12-17). A part that a
        // List_PartsStrings row names is seen only when a row of the car's own calls it, and that table is one for all the cars
        // and packages: with the Supra kits installed (their rows 162 and 163 name interiorlcd) a display of that name was missing
        // on the Abarth 500 (user 2026-12-26). So a name of its own, for no row to use.
        public const string Part = "interiorhaltech";
        private const string OldPart = "interiorlcd";
        public const string Material = "digital_gauge";
        private const string BodyMaterial = "plastic";
        private const float Width = 0.1035f, Smaller = 0.75f, Above = 0.0009f;       // of the screen, metres; the second shape by the first
        public const float WhiteX = -526, WhiteY = 353;             // the white spot of the page, for the signs on the keys (HaltechDash.WhiteSpot)

        // From the middle of the Supra's steering wheel: the screen, the driver's eye, the foot of the stem.
        private static readonly Vector3 FromWheel = new Vector3(0.006f, 0.058f, -0.099f), EyeFromWheel = new Vector3(0, 0.197f, 0.531f);
        private const float FootFromWheel = -0.028f;

        public static bool Has(CarbinModel cockpit)
        {
            return cockpit.Find(Part) != null;
        }

        // A display with the name of the first version (and of the Supra kits).
        public static bool HasOld(CarbinModel cockpit)
        {
            return cockpit.Find(OldPart) != null && !Has(cockpit);
        }

        // The same display, where it is, under the name that is always seen.
        public static byte[] RenameOld(byte[] file)
        {
            CarbinModel model = new CarbinModel(file);
            model.DuplicateSection(OldPart, Part);
            model.RemoveSection(OldPart);
            return model.ToBytes();
        }

        // The car's own screens (not the part above).
        public static bool HasOwnScreens(CarbinModel cockpit)
        {
            return OwnScreens(cockpit).Count > 0;
        }

        private static List<int[]> OwnScreens(CarbinModel cockpit)
        {
            List<int[]> meshes = new List<int[]>();
            for (int s = 0; s < cockpit.Sections.Count; s++)
            {
                for (int m = 0; m < cockpit.Sections[s].SubSections.Count; m++)
                {
                    if (cockpit.Sections[s].Name != Part && cockpit.Sections[s].Name != OldPart && cockpit.Sections[s].SubSections[m].Name == Material)
                    {
                        meshes.Add(new int[] { s, m });
                    }
                }
            }
            return meshes;
        }

        // Points of the car's interior texture for the body, the keys and, when the page is not ours, the signs on the keys.
        public sealed class Tones
        {
            public Vector2 Body = new Vector2(0.5f, 0.5f), Keys = new Vector2(0.5f, 0.5f);
            public Vector2? Signs;

            public static Tones Of(byte[] atlas, bool ourPage)
            {
                Tones tones = new Tones();
                if (atlas != null)
                {
                    tones.Body = TonePoint(atlas, 44);
                    tones.Keys = TonePoint(atlas, 12);
                    tones.Signs = ourPage ? (Vector2?) null : TonePoint(atlas, 235);
                }
                return tones;
            }
        }

        // The cockpit with the display added.
        public static byte[] Add(byte[] file, Kind kind, Tones tones)
        {
            CarbinModel model = new CarbinModel(file);
            if (model.IsHorizon || CarbinModel.IsMotorsport3File(file))
            {
                throw new NotSupportedException("The Haltech display is for FM4 cars.");
            }
            CarbinModel.Section wheel = model.Sections.Find(delegate(CarbinModel.Section s) { return s.Name.StartsWith("steering_wheel", StringComparison.OrdinalIgnoreCase); });
            if (wheel == null)
            {
                throw new InvalidDataException("The cockpit has no steering_wheel part to place the display by.");
            }
            CarbinModel.Section like = Template(model);
            if (like == null)
            {
                throw new InvalidDataException("The cockpit has no part with only LOD 0 to start from.");
            }
            Vector3 middle = new Vector3(wheel.Bounds[0], wheel.Bounds[1], wheel.Bounds[2]);
            // turned to the eye up and down only
            Vector3 front = EyeFromWheel - FromWheel, right = Vector3.UnitX;
            front.X = 0;
            front.Normalize();
            Vector3 up = Vector3.Normalize(Vector3.Cross(front, right));
            up = (up.Y < 0) ? -up : up;
            ObjMesh mesh = new Shape(kind, middle + FromWheel, right, up, front, Width, (FromWheel.Y - FootFromWheel) / up.Y, tones).Mesh;
            model.DuplicateSection(like.Name, Part);
            return Build(model, mesh);
        }

        // The bodies: the first one of 2026-12-25, the one of the real iC-7, the half moon of the game's race cars.
        public enum Kind { None, First, Haltech, Moon }

        public static Kind KindOf(byte[] file)
        {
            CarbinModel.Section part = new CarbinModel(file).Find(Part);
            if (part == null)
            {
                return Kind.None;
            }
            int page = 0, all = 0;
            foreach (CarbinModel.SubSection mesh in part.SubSections)
            {
                int triangles = new List<int[]>(CarbinModel.StripTriangles(mesh)).Count;
                all += triangles;
                page += (mesh.Name == Material) ? triangles : 0;
            }
            return (page == 4 && all > 400) ? Kind.First : (page > 60) ? Kind.Moon : Kind.Haltech;
        }

        // Another body for the display: where it is, turned as it is, as large as it is (the first one was too large: Smaller).
        public static byte[] Reshape(byte[] file, Kind kind, Tones tones)
        {
            CarbinModel model = new CarbinModel(file);
            CarbinModel.Section part = model.Find(Part);
            NeutralVertex[] vertices = model.ReadNeutral(part, true);
            Func<int, Vector3> at = delegate(int v) { return new Vector3((float) vertices[v].Position[0], (float) vertices[v].Position[1], (float) vertices[v].Position[2]); };
            List<Vector3> places = new List<Vector3>(), body = new List<Vector3>();
            List<Vector2> page = new List<Vector2>();
            foreach (CarbinModel.SubSection mesh in part.SubSections)
            {
                foreach (int[] triangle in CarbinModel.StripTriangles(mesh))
                {
                    foreach (int v in triangle)
                    {
                        if (mesh.Name == Material)
                        {
                            places.Add(at(v));
                            page.Add(CarbinModel.VertexUv(part.Lod0, v, mesh, 0));
                        }
                        else
                        {
                            body.Add(at(v));
                        }
                    }
                }
            }
            // both lower corners of the screen, and one over the left one for the way up (the signs on the keys stand further out)
            float left = float.MaxValue, rightmost = float.MinValue, bottom = float.MinValue;
            foreach (Vector2 uv in page)
            {
                left = Math.Min(left, uv.X);
                rightmost = Math.Max(rightmost, uv.X);
                bottom = Math.Max(bottom, uv.Y);
            }
            Func<float, float, int> find = delegate(float u, float v) { return page.FindIndex(delegate(Vector2 uv) { return Math.Abs(uv.X - u) < 0.001f && Math.Abs(uv.Y - v) < 0.001f; }); };
            int a = find(left, bottom), b = find(rightmost, bottom), c = page.FindIndex(delegate(Vector2 uv) { return Math.Abs(uv.X - left) < 0.001f && uv.Y < bottom - 0.1f; });
            if (a < 0 || b < 0 || c < 0)
            {
                throw new InvalidDataException("The display in this cockpit is not the one made here: it cannot be made again.");
            }
            Vector3 right = places[b] - places[a], up = places[c] - places[a];
            float seen = right.Length(), width = seen * ((KindOf(file) == Kind.First) ? Smaller : 1), foot = 0;
            right.Normalize();
            up = Vector3.Normalize(up - (right * Vector3.Dot(up, right)));
            Vector3 front = Vector3.Normalize(Vector3.Cross(right, up)), middle = ((places[a] + places[b]) / 2) + (up * (0.3f * seen)) - (front * (5 * Above * seen));        // the screen is a little in front of the body
            foreach (Vector3 p in body)
            {
                foot = Math.Max(foot, -Vector3.Dot(p - middle, up));
            }
            return Build(model, new Shape(kind, middle, right, up, front, width, foot, tones).Mesh);
        }

        // The shape in place of what the part has.
        private static byte[] Build(CarbinModel model, ObjMesh mesh)
        {
            Dictionary<uint, ObjMesh> lods = new Dictionary<uint, ObjMesh>();
            lods[0] = mesh;
            model.RebuildLods(Part, lods, null, false);

            // the page is read with the first UV set (see SwitchOwnOff); the second one the same, as on the Supra seen in game
            int section = model.Sections.IndexOf(model.Find(Part));
            List<int[]> meshes = new List<int[]>();
            for (int m = 0; m < model.Sections[section].SubSections.Count; m++)
            {
                meshes.Add(new int[] { section, m });
            }
            UvSession second = Session(model, meshes, 1, true), first = Session(model, meshes, 0, false);
            for (int p = 0; p < second.Parts.Count; p++)
            {
                foreach (int v in second.Parts[p].UsedVerts)
                {
                    second.Parts[p].U[v] = first.Parts[p].U0[v];
                    second.Parts[p].V[v] = first.Parts[p].V0[v];
                }
            }
            second.Commit();
            return second.ToBytes();
        }

        // The car's own screens on an empty corner of the Haltech page (its dark plate, over the shift lights): they look off.
        // The first UV set: on the Abarth 500 the game showed the piece of the page of set 0, with set 1 already moved (2026-12-26).
        public static byte[] SwitchOwnOff(byte[] file)
        {
            CarbinModel model = new CarbinModel(file, true);        // FM3 and FH too, in their own form
            List<int[]> meshes = OwnScreens(model);
            if (meshes.Count == 0)
            {
                return file;
            }
            UvSession page = Session(model, meshes, 0, true);
            foreach (UvSession.Part part in page.Parts)
            {
                foreach (int v in part.UsedVerts)
                {
                    part.U[v] = 0.5f - (620f / 1280f);
                    part.V[v] = 0.5f - (340f / 720f);
                }
            }
            page.Commit();
            return page.ToBytes();
        }

        // The page, and the piece of it the display shows, in its units (Shape: the screen and the strip of the lights).
        public const float PageWidth = 1280, PageHeight = 720, ViewWidth = 1065, ViewHeight = 718.6f;

        // The piece of the page the car's own screens show, in its units (origin in the middle, y down).
        public static RectangleF OwnWindow(CarbinModel cockpit)
        {
            float left = float.MaxValue, top = float.MaxValue, right = float.MinValue, bottom = float.MinValue;
            foreach (UvSession.Part part in Session(cockpit, OwnScreens(cockpit), 0, false).Parts)
            {
                foreach (int v in part.UsedVerts)
                {
                    left = Math.Min(left, part.U[v]);
                    right = Math.Max(right, part.U[v]);
                    top = Math.Min(top, part.V[v]);
                    bottom = Math.Max(bottom, part.V[v]);
                }
            }
            return (left > right) ? RectangleF.Empty : RectangleF.FromLTRB((left - 0.5f) * PageWidth, (top - 0.5f) * PageHeight, (right - 0.5f) * PageWidth, (bottom - 0.5f) * PageHeight);
        }

        // The car's own screens on their own dash again, wherever they looked: as in the original, at size times it round the page's middle and
        // moved across by shift page units.
        // The second set goes back to the original's too (the first version of SwitchOwnOff moved it).
        public static byte[] ShowOwn(byte[] file, CarbinModel original, float size, float shift)
        {
            return ReadAs(ReadAs(file, original, 1, 1, 0), original, 0, size, shift);
        }

        private static byte[] ReadAs(byte[] file, CarbinModel original, int set, float size, float shift)
        {
            CarbinModel model = new CarbinModel(file);
            UvSession page = Session(model, OwnScreens(model), set, true), old = Session(original, OwnScreens(original), set, false);
            foreach (UvSession.Part part in page.Parts)
            {
                string name = model.Sections[part.Section].Name;
                uint lod = model.Sections[part.Section].SubSections[part.Sub].Lod;
                List<UvSession.Part> from = old.Parts.FindAll(delegate(UvSession.Part p) { return original.Sections[p.Section].Name == name && original.Sections[p.Section].SubSections[p.Sub].Lod == lod; });
                foreach (int v in part.UsedVerts)
                {
                    // the same point of the original: the numbers of the vertices may have changed
                    double best = double.MaxValue;
                    foreach (UvSession.Part p in from)
                    {
                        foreach (int w in p.UsedVerts)
                        {
                            double x = p.Positions[w * 3] - part.Positions[v * 3], y = p.Positions[(w * 3) + 1] - part.Positions[(v * 3) + 1], z = p.Positions[(w * 3) + 2] - part.Positions[(v * 3) + 2];
                            double far = (x * x) + (y * y) + (z * z);
                            if (far < best)
                            {
                                best = far;
                                part.U[v] = 0.5f + ((p.U[w] - 0.5f) * size) + (shift / PageWidth);
                                part.V[v] = 0.5f + ((p.V[w] - 0.5f) * size);
                            }
                        }
                    }
                    if (best > 1e-6)
                    {
                        throw new InvalidDataException("The car's own screen (" + name + ") is not where the game has it: its piece of the page cannot be found.");
                    }
                }
            }
            page.Commit();
            return page.ToBytes();
        }

        // The display on a piece of the page: size 1 and middle 0 = the Haltech page alone. The same file when it is there already.
        public static byte[] Frame(byte[] file, float size, float x)
        {
            CarbinModel model = new CarbinModel(file);
            int section = model.Sections.IndexOf(model.Find(Part));
            List<int[]> meshes = new List<int[]>();
            for (int m = 0; section >= 0 && m < model.Sections[section].SubSections.Count; m++)
            {
                if (model.Sections[section].SubSections[m].Name == Material)
                {
                    meshes.Add(new int[] { section, m });
                }
            }
            bool changed = false;
            // the screen's left, right and bottom edges are the ends of the piece; the strip of the lights does not reach its top
            float width = size * ViewWidth / PageWidth, height = size * ViewHeight / PageHeight, left = 0.5f + (x / PageWidth) - (width / 2), bottom = 0.5f + (height / 2);
            for (int set = 0; set < 2 && meshes.Count > 0; set++)
            {
                UvSession page = Session(model, meshes, set, false);
                float u0 = float.MaxValue, u1 = float.MinValue, v1 = float.MinValue;
                foreach (UvSession.Part part in page.Parts)
                {
                    foreach (int v in part.UsedVerts)
                    {
                        u0 = Math.Min(u0, part.U[v]);
                        u1 = Math.Max(u1, part.U[v]);
                        v1 = Math.Max(v1, part.V[v]);
                    }
                }
                if (u1 - u0 < 0.01f || (Math.Abs(u0 - left) < 0.001f && Math.Abs(v1 - bottom) < 0.001f && Math.Abs(u1 - u0 - width) < 0.001f))
                {
                    continue;
                }
                foreach (UvSession.Part part in page.Parts)
                {
                    foreach (int v in part.UsedVerts)
                    {
                        part.U[v] = left + ((part.U[v] - u0) * width / (u1 - u0));
                        part.V[v] = bottom + ((part.V[v] - v1) * width / (u1 - u0));
                    }
                }
                page.Commit();
                model = new CarbinModel(page.ToBytes());
                changed = true;
            }
            return changed ? model.ToBytes() : file;
        }

        // SwitchOwnOff was done on every screen of the car.
        public static bool OwnAreOff(CarbinModel cockpit)
        {
            List<int[]> meshes = OwnScreens(cockpit);
            return meshes.Count > 0 && meshes.TrueForAll(delegate(int[] at)
            {
                CarbinModel.Section section = cockpit.Sections[at[0]];
                CarbinModel.SubSection mesh = section.SubSections[at[1]];
                if (mesh.Lod != 0)
                {
                    return true;
                }
                foreach (int[] triangle in CarbinModel.StripTriangles(mesh))
                {
                    foreach (int v in triangle)
                    {
                        Vector2 uv = CarbinModel.VertexUv(section.Lod0, v, mesh, 0);
                        if (Math.Abs(uv.X - 0.0156f) > 0.002f || Math.Abs(uv.Y - 0.0278f) > 0.002f)
                        {
                            return false;
                        }
                    }
                }
                return true;
            });
        }

        private static UvSession Session(CarbinModel model, List<int[]> meshes, int set, bool split)
        {
            return UvSession.Create(model, meshes, meshes.ConvertAll<List<int>>(delegate { return null; }), set, split);
        }

        // The part the new one starts as a copy of (its vertices all go): a seat, else any with LOD 0 alone.
        private static CarbinModel.Section Template(CarbinModel model)
        {
            Predicate<CarbinModel.Section> alone = delegate(CarbinModel.Section s) { return s != null && s.Lod0.Count > 0 && s.SubSections.Count > 0 && s.SubSections.TrueForAll(delegate(CarbinModel.SubSection m) { return m.Lod == 0; }); };
            foreach (string name in new string[] { "seatR", "seatL" })
            {
                if (alone(model.Find(name)))
                {
                    return model.Find(name);
                }
            }
            return model.Sections.Find(delegate(CarbinModel.Section s) { return alone(s) && !s.IsDeformable; }) ?? model.Sections.Find(alone);
        }

        // The middle of the even patch (9 x 9 pixels) of the interior texture nearest to a grey (0-255).
        private static Vector2 TonePoint(byte[] atlas, int grey)
        {
            using (Bitmap picture = new XdsTexture(atlas).GetLevelBitmap(0))
            {
                System.Drawing.Rectangle all = new System.Drawing.Rectangle(0, 0, picture.Width, picture.Height);
                System.Drawing.Imaging.BitmapData data = picture.LockBits(all, System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                int[] pixels = new int[picture.Width * picture.Height];
                System.Runtime.InteropServices.Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
                picture.UnlockBits(data);
                int best = int.MaxValue;
                Vector2 at = new Vector2(0.5f, 0.5f);
                for (int y = 4; y < picture.Height - 4; y += 2)
                {
                    for (int x = 4; x < picture.Width - 4; x += 2)
                    {
                        int low = 255, high = 0, sum = 0;
                        for (int k = 0; k < 81; k++)
                        {
                            int p = pixels[((y - 4 + (k / 9)) * picture.Width) + x - 4 + (k % 9)];
                            for (int shift = 0; shift < 24; shift += 8)
                            {
                                int v = (p >> shift) & 255;
                                low = Math.Min(low, v);
                                high = Math.Max(high, v);
                                sum += v;
                            }
                        }
                        // an uneven or coloured patch counts as further away
                        int score = Math.Abs((sum / 243) - grey) + ((high - low) * 2);
                        if (score < best)
                        {
                            best = score;
                            at = new Vector2((x + 0.5f) / picture.Width, (y + 0.5f) / picture.Height);
                        }
                    }
                }
                return at;
            }
        }

        // Measures in widths of the screen, from the front photo of the real unit; origin in the middle of the screen.
        private sealed class Shape
        {
            private const float ScreenTop = 0.3f, Depth = 0.15f, KeyHalf = 0.043f, KeyFront = 0.018f;
            private const float StripLow = 300, StripHigh = 340;            // page units: the row of the lights, clear of the white spot

            // the right half of the outline, from the top down
            private static readonly Vector2[] Half =
            {
                new Vector2(0.53f, 0.448f), new Vector2(0.605f, 0.36f), new Vector2(0.655f, 0.355f), new Vector2(0.68f, 0.32f),
                new Vector2(0.68f, -0.255f), new Vector2(0.655f, -0.29f), new Vector2(0.605f, -0.295f), new Vector2(0.53f, -0.384f),
            };

            public readonly ObjMesh Mesh = new ObjMesh();
            private readonly Vector3 middle, right, up, front;
            private readonly float unit;
            private readonly Tones tones;

            // foot: metres from the middle down to the end of the stem.
            public Shape(Kind kind, Vector3 middle, Vector3 right, Vector3 up, Vector3 front, float width, float foot, Tones tones)
            {
                this.middle = middle;
                this.right = right;
                this.up = up;
                this.front = front;
                this.unit = width;
                this.tones = tones;
                if (kind == Kind.Moon)
                {
                    this.Moon(foot / width);
                    return;
                }

                List<Vector2> outline = new List<Vector2>(Half);
                for (int i = Half.Length - 1; i >= 0; i--)
                {
                    outline.Add(new Vector2(-Half[i].X, Half[i].Y));
                }
                this.Prism(outline.ToArray(), -Depth, 0, 0.022f, true, tones.Body);
                this.Lip(0.5f, ScreenTop, 0.013f, 0.008f);
                for (int side = -1; side <= 1; side += 2)
                {
                    for (int i = 0; i < 3; i++)
                    {
                        Vector2 key = new Vector2(side * 0.6f, 0.134f - (0.1585f * i));
                        this.Prism(Outline(key.X - KeyHalf, key.Y - KeyHalf, key.X + KeyHalf, key.Y + KeyHalf, 0.012f), 0, KeyFront, KeyFront, false, tones.Keys);
                        this.Sign(key, (side < 0) ? i : i + 3);
                    }
                }
                this.Screen(-0.5f, -ScreenTop, 0.5f, ScreenTop, -359.3f, 279.5f);
                float half = (StripHigh - StripLow) / (2 * ViewWidth);
                this.Screen(-0.5f, 0.374f - half, 0.5f, 0.374f + half, StripLow, StripHigh);
                if (foot / width > 0.4f)
                {
                    this.Prism(Outline(-0.1f, -foot / width, 0.1f, -0.36f, 0.02f), -Depth * 0.85f, -0.05f, 0.015f, true, tones.Body);
                }
            }

            // The half moon: the glass, a raised edge around it, a window over every light, a stem.
            private void Moon(float foot)
            {
                Converter<PointF, Vector2> place = delegate(PointF p) { return new Vector2(p.X / ViewWidth, (p.Y + 40) / ViewWidth); };
                Vector2[] glass = Array.ConvertAll(HaltechMoon.Outline(0, 0).ToArray(), place), edge = Array.ConvertAll(HaltechMoon.Outline(13, 13).ToArray(), place);
                this.Prism(Array.ConvertAll(HaltechMoon.Outline(46, 92).ToArray(), place), -Depth, 0, 0.022f, true, this.tones.Body);
                const float High = 0.01f;
                for (int i = 0; i < glass.Length; i++)
                {
                    int j = (i + 1) % glass.Length;
                    Vector2 o = ((edge[i] + edge[j]) - (glass[i] + glass[j])) / 2;
                    Vector3 outside = (this.right * o.X) + (this.up * o.Y);
                    this.Quad(this.At(glass[i].X, glass[i].Y, 0), this.At(glass[j].X, glass[j].Y, 0), this.At(glass[j].X, glass[j].Y, High), this.At(glass[i].X, glass[i].Y, High), -outside, this.tones.Keys);
                    this.Quad(this.At(glass[i].X, glass[i].Y, High), this.At(glass[j].X, glass[j].Y, High), this.At(edge[j].X, edge[j].Y, 0), this.At(edge[i].X, edge[i].Y, 0), (outside * 100) + this.front, this.tones.Keys);
                }
                this.Window(glass);
                for (int k = 0; k < HaltechMoon.Lights; k++)
                {
                    PointF at = HaltechMoon.Light(k);
                    Vector2[] round = new Vector2[8];
                    for (int i = 0; i < round.Length; i++)
                    {
                        double a = (i + 0.5) * Math.PI / 4;
                        round[i] = place(new PointF(at.X + (float) (24 * Math.Cos(a)), at.Y + (float) (24 * Math.Sin(a))));
                    }
                    this.Window(round);
                }
                if (foot > 0.4f)
                {
                    this.Prism(Outline(-0.1f, -foot, 0.1f, -0.33f, 0.02f), -Depth * 0.85f, -0.05f, 0.015f, true, this.tones.Body);
                }
            }

            // A convex piece of the page, where it is on the page.
            private void Window(Vector2[] outline)
            {
                Converter<Vector2, Vector2> uv = delegate(Vector2 p) { return PageUv(p.X * ViewWidth, (p.Y * ViewWidth) - 40); };
                for (int i = 1; i < outline.Length - 1; i++)
                {
                    Vector2 a = outline[0], b = outline[i], c = outline[i + 1];
                    this.Triangle(Material, this.At(a.X, a.Y, Above * 5), this.At(b.X, b.Y, Above * 5), this.At(c.X, c.Y, Above * 5), this.front, uv(a), uv(b), uv(c));
                }
            }

            private Vector3 At(float x, float y, float z)
            {
                return this.middle + (((this.right * x) + (this.up * y) + (this.front * z)) * this.unit);
            }

            private void Triangle(string material, Vector3 a, Vector3 b, Vector3 c, Vector3 outside, Vector2 ua, Vector2 ub, Vector2 uc)
            {
                Vector3 normal = Vector3.Cross(b - a, c - a);
                if (normal.LengthSquared() < 1e-18f)
                {
                    return;
                }
                normal.Normalize();
                bool turn = Vector3.Dot(normal, outside) < 0;
                normal = turn ? -normal : normal;
                ObjMesh.Material into = this.Mesh.Materials.Find(delegate(ObjMesh.Material m) { return m.Name == material; });
                if (into == null)
                {
                    into = new ObjMesh.Material();
                    into.Name = material;
                    this.Mesh.Materials.Add(into);
                }
                into.Triangles.Add(new ObjMesh.Corner[] { Corner(a, ua, normal), turn ? Corner(c, uc, normal) : Corner(b, ub, normal), turn ? Corner(b, ub, normal) : Corner(c, uc, normal) });
            }

            private static ObjMesh.Corner Corner(Vector3 position, Vector2 uv, Vector3 normal)
            {
                ObjMesh.Corner corner = new ObjMesh.Corner();
                corner.Position = position;
                corner.Uv = new Vector2(uv.X, 1 - uv.Y);
                corner.Normal = normal;
                corner.HasUv = corner.HasNormal = true;
                return corner;
            }

            private void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outside, Vector2 tone)
            {
                this.Triangle(BodyMaterial, a, b, c, outside, tone, tone, tone);
                this.Triangle(BodyMaterial, a, c, d, outside, tone, tone, tone);
            }

            // An outline (clockwise from the front, every corner seen from its middle) from z0 behind to z1 in front, its front
            // edge bevelled; a bevel as deep as the prism has no straight side.
            private void Prism(Vector2[] outline, float z0, float z1, float bevel, bool back, Vector2 tone)
            {
                int n = outline.Length;
                Vector2 centre = Vector2.Zero;
                foreach (Vector2 p in outline)
                {
                    centre += p / n;
                }
                Vector2[] outward = new Vector2[n], inner = new Vector2[n];
                for (int i = 0; i < n; i++)
                {
                    Vector2 along = Vector2.Normalize(outline[(i + 1) % n] - outline[i]);
                    outward[i] = new Vector2(-along.Y, along.X);
                }
                for (int i = 0; i < n; i++)
                {
                    Vector2 a = outward[(i + n - 1) % n], b = outward[i];
                    inner[i] = outline[i] - ((a + b) * (bevel * 0.7f / (1 + Vector2.Dot(a, b))));
                }
                for (int i = 0; i < n; i++)
                {
                    int j = (i + 1) % n;
                    Vector2 a = outline[i], b = outline[j];
                    Vector3 outside = (this.right * outward[i].X) + (this.up * outward[i].Y);
                    if (z1 - bevel > z0)
                    {
                        this.Quad(this.At(a.X, a.Y, z0), this.At(b.X, b.Y, z0), this.At(b.X, b.Y, z1 - bevel), this.At(a.X, a.Y, z1 - bevel), outside, tone);
                    }
                    this.Quad(this.At(a.X, a.Y, z1 - bevel), this.At(b.X, b.Y, z1 - bevel), this.At(inner[j].X, inner[j].Y, z1), this.At(inner[i].X, inner[i].Y, z1), outside + this.front, tone);
                    this.Triangle(BodyMaterial, this.At(centre.X, centre.Y, z1), this.At(inner[i].X, inner[i].Y, z1), this.At(inner[j].X, inner[j].Y, z1), this.front, tone, tone, tone);
                    if (back)
                    {
                        this.Triangle(BodyMaterial, this.At(centre.X, centre.Y, z0), this.At(a.X, a.Y, z0), this.At(b.X, b.Y, z0), -this.front, tone, tone, tone);
                    }
                }
            }

            // Clockwise from the front.
            private static Vector2[] Outline(float x0, float y0, float x1, float y1, float cut)
            {
                return new Vector2[]
                {
                    new Vector2(x0 + cut, y1), new Vector2(x1 - cut, y1), new Vector2(x1, y1 - cut), new Vector2(x1, y0 + cut),
                    new Vector2(x1 - cut, y0), new Vector2(x0 + cut, y0), new Vector2(x0, y0 + cut), new Vector2(x0, y1 - cut),
                };
            }

            // The raised edge around the screen.
            private void Lip(float x, float y, float wide, float high)
            {
                Vector2[] corner = { new Vector2(-1, 1), new Vector2(1, 1), new Vector2(1, -1), new Vector2(-1, -1) };
                for (int i = 0; i < 4; i++)
                {
                    Vector2 a = corner[i], b = corner[(i + 1) % 4], o = (a + b) / 2;
                    Vector3 outside = (this.right * o.X) + (this.up * o.Y);
                    Func<Vector2, float, float, Vector3> at = delegate(Vector2 c, float more, float z) { return this.At(c.X * (x + more), c.Y * (y + more), z); };
                    this.Quad(at(a, 0, 0), at(b, 0, 0), at(b, 0, high), at(a, 0, high), -outside, this.tones.Keys);
                    this.Quad(at(a, 0, high), at(b, 0, high), at(b, wide, 0), at(a, wide, 0), outside + this.front, this.tones.Keys);
                }
            }

            // Up, down, cross on the left; plus, minus, circle on the right.
            private void Sign(Vector2 key, int which)
            {
                const float R = 0.0215f, T = 0.0036f;       // half its size, half the thickness of its lines
                Action<float, float, float, float, float, float> triangle = delegate(float ax, float ay, float bx, float by, float cx, float cy)
                {
                    const float Z = KeyFront + (Above * 2);
                    Vector2 white = this.tones.Signs ?? PageUv(WhiteX, WhiteY);
                    this.Triangle(this.tones.Signs.HasValue ? BodyMaterial : Material, this.At(key.X + ax, key.Y + ay, Z), this.At(key.X + bx, key.Y + by, Z), this.At(key.X + cx, key.Y + cy, Z), this.front, white, white, white);
                };
                Action<double> bar = delegate(double degrees)
                {
                    float x = (float) Math.Cos(degrees * Math.PI / 180), y = (float) Math.Sin(degrees * Math.PI / 180);
                    float lx = x * R, ly = y * R, tx = -y * T, ty = x * T;
                    triangle(-lx - tx, -ly - ty, lx - tx, ly - ty, lx + tx, ly + ty);
                    triangle(-lx - tx, -ly - ty, lx + tx, ly + ty, -lx + tx, -ly + ty);
                };
                switch (which)
                {
                    case 0:
                        triangle(-R, -R * 0.7f, R, -R * 0.7f, 0, R * 0.8f);
                        break;
                    case 1:
                        triangle(-R, R * 0.7f, R, R * 0.7f, 0, -R * 0.8f);
                        break;
                    case 2:
                        bar(45);
                        bar(-45);
                        break;
                    case 3:
                        bar(0);
                        bar(90);
                        break;
                    case 4:
                        bar(0);
                        break;
                    default:
                        const int Sides = 12;
                        for (int i = 0; i < Sides; i++)
                        {
                            double a = i * 2 * Math.PI / Sides, b = (i + 1) * 2 * Math.PI / Sides;
                            const float In = R - (2 * T);
                            float ax = (float) Math.Cos(a), ay = (float) Math.Sin(a), bx = (float) Math.Cos(b), by = (float) Math.Sin(b);
                            triangle(ax * In, ay * In, ax * R, ay * R, bx * R, by * R);
                            triangle(ax * In, ay * In, bx * R, by * R, bx * In, by * In);
                        }
                        break;
                }
            }

            private static Vector2 PageUv(float x, float y)
            {
                return new Vector2(0.5f + (x / PageWidth), 0.5f - (y / PageHeight));
            }

            // A piece of the page, as wide as the display shows, just in front of the body.
            private void Screen(float x0, float y0, float x1, float y1, float py0, float py1)
            {
                const float Z = Above * 5, P = ViewWidth / 2;
                Vector3 a = this.At(x0, y0, Z), b = this.At(x1, y0, Z), c = this.At(x1, y1, Z), d = this.At(x0, y1, Z);
                this.Triangle(Material, a, b, c, this.front, PageUv(-P, py0), PageUv(P, py0), PageUv(P, py1));
                this.Triangle(Material, a, c, d, this.front, PageUv(-P, py0), PageUv(P, py1), PageUv(-P, py1));
            }
        }
    }
}
