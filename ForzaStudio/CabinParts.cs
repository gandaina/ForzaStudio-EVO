namespace ForzaStudio
{
    using Microsoft.Xna.Framework;
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Drawing.Imaging;
    using System.Globalization;
    using System.IO;

    // Seats and steering wheel as upgrades (user 2026-12-26: "ora passiamo ai sedili e al volante", "possiamo caricare da altro carbin
    // oppure da modello 3d mio"). Each new one is a part of its own (seatLa, seatRa, steering_wheela...) next to the car's, in the
    // cockpit AND in the main model (seen from outside), so the PART tab moves, turns and scales it; the weight rows (CabinRows) call
    // it and hide the car's own.
    // Names (default.xex, E:\DEV\fm4dev\InteriorKit\RICERCA_XEX.md): the game turns every part whose name holds "steering_wheel", all
    // around ONE pivot and axis of the car (header of the model file); steering_wheel_x would always be on, so a letter and no "_".
    internal static class CabinParts
    {
        public const string Wheel = "steering_wheel";
        public static readonly string[] Slots = { "seatL", "seatR", Wheel };

        public const string Full = "the car's interior texture is full: plain colours of the car, no pictures";

        public enum Place { AsIs, OwnSize, SameSize }

        // Where the parts come from: a car's model files (FM4 form, keys "" / "_lod0" / "_cockpit") or one 3D model.
        public sealed class Source
        {
            public string Label;
            public Dictionary<string, byte[]> Models;
            public Bitmap Interior, Body;                   // interior_lod0.xds and nodamage.xds of the car; Interior: of the 3D model, by Compose
            public Func<string, byte[]> File;               // another texture of the car, null when it has none
            public byte[] Settings;                         // the car's shadersettings.xml
            public ObjMesh Mesh;                            // the 3D model, its UVs in Interior
            public Dictionary<string, string> Map;          // its material -> the cockpit's
        }

        public sealed class Wanted
        {
            public string Slot, Name, From;                 // seatL, seatLa, the part of the source car
        }

        public sealed class Target
        {
            public Dictionary<string, byte[]> Models = new Dictionary<string, byte[]>();
            public byte[] Interior, Body;
            public Predicate<string> HasFile;
            public byte[] Settings;                         // shadersettings.xml, null when it has none
            public CarbinFamily Family = CarbinFamily.Motorsport4;      // of the car's game; Models are in FM4's form (GameForm)
            public double Scale = 1;                        // of the pictures, at most: less leaves room for other pieces
        }

        public sealed class Result
        {
            public Dictionary<string, byte[]> Models = new Dictionary<string, byte[]>();      // changed files only
            public byte[] Interior;                                                             // null: as it was
            public Dictionary<string, byte[]> Files = new Dictionary<string, byte[]>();       // textures the car did not have
            public List<string> Log = new List<string>();
            public List<string> Warnings = new List<string>();
        }

        // seatLa -> seatL, steering_wheelc -> steering_wheel; null: not one of ours (seatL itself neither).
        public static string SlotOf(string part)
        {
            foreach (string slot in Slots)
            {
                if (part.Length == slot.Length + 1 && part.StartsWith(slot, StringComparison.OrdinalIgnoreCase) && char.IsLetter(part[slot.Length]))
                {
                    return slot;
                }
            }
            return null;
        }

        // The first free name for a slot: seatLa, seatLb... not in the model files nor in the names given.
        public static string FreeName(string slot, IEnumerable<byte[]> models, ICollection<string> taken)
        {
            HashSet<string> used = new HashSet<string>(taken, StringComparer.OrdinalIgnoreCase);
            foreach (byte[] model in models)
            {
                new CarbinModel(model).Sections.ForEach(delegate(CarbinModel.Section s) { used.Add(s.Name); });
            }
            for (char letter = 'a'; letter <= 'z'; letter++)
            {
                if (!used.Contains(slot + letter))
                {
                    return slot + letter;
                }
            }
            throw new InvalidDataException("No free name is left for another " + slot + ".");
        }

        // The seat by the steering wheel.
        public static string DriverSeat(CarbinModel cockpit)
        {
            CarbinModel.Section wheel = cockpit.Find(Wheel), left = cockpit.Find("seatL"), right = cockpit.Find("seatR");
            if (left == null || right == null || wheel == null)
            {
                return (left != null) ? "seatL" : "seatR";
            }
            Vector3 w = Middle(Points(wheel)), l = Middle(Points(left)), r = Middle(Points(right));
            return (Math.Abs(l.X - w.X) <= Math.Abs(r.X - w.X)) ? "seatL" : "seatR";
        }

        public static Result Build(Target car, Source source, List<Wanted> wanted, Place place, ShaderTextures table, string texconv)
        {
            Result result = new Result();
            CarbinModel cockpit = new CarbinModel(car.Models["_cockpit"]);
            CarbinModel main = car.Models.ContainsKey("") ? new CarbinModel(car.Models[""]) : null;
            CarbinModel fromMain = (source.Models != null && source.Models.ContainsKey("")) ? new CarbinModel(source.Models[""]) : null;
            CarbinModel fromCockpit = (source.Models != null && source.Models.ContainsKey("_cockpit")) ? new CarbinModel(source.Models["_cockpit"]) : null;
            Bitmap picture = source.Interior;               // what the UVs of the cockpit part lie on
            if (source.Models != null && fromCockpit == null)
            {
                // no cockpit model (FM2...): the main model's LOD 1 up close, as Copy Part does (PartImport.SourceModel)
                fromCockpit = fromMain.CloseUpFromLod1(cockpit.Head, delegate(string name) { return wanted.Exists(delegate(Wanted w) { return w.From == name; }); });
                fromCockpit.Sections.ForEach(delegate(CarbinModel.Section s) { Lod0Fill.CloseUpMaterials(s, "_cockpit"); });
                picture = source.Body;
                result.Warnings.Add("the source has no cockpit model: its far model is used up close");
            }
            List<string> names = new List<string>(), inMain = new List<string>();
            Dictionary<string, Bitmap> mainPicture = new Dictionary<string, Bitmap>();
            foreach (Wanted want in wanted)
            {
                CarbinModel.Section own = cockpit.Find(want.Slot);
                if (own == null)
                {
                    throw new InvalidDataException("The car's cockpit has no " + want.Slot + " to put another in place of.");
                }
                ObjMesh placed;             // the new part of the cockpit, for a main model the source does not have
                if (source.Mesh != null)
                {
                    Matrix move = Move(want.Slot, MeshPoints(source.Mesh), null, Points(own), PivotOf(cockpit, true), place);
                    placed = Moved(source.Mesh, move);
                    cockpit.DuplicateSection(want.Slot, want.Name);
                    cockpit.ReplaceGeometry(want.Name, placed, source.Map, false);
                    ObjMesh kept = new ObjMesh();       // the materials left out stay out of the main model too
                    placed.Materials.ForEach(delegate(ObjMesh.Material m) { string to; if (source.Map.TryGetValue(m.Name, out to) && !string.IsNullOrEmpty(to)) { kept.Materials.Add(m); } });
                    placed = kept;
                }
                else
                {
                    CarbinModel.Section from = fromCockpit.Find(want.From);
                    if (from == null)
                    {
                        throw new InvalidDataException("The source has no part " + want.From + " in its cockpit model.");
                    }
                    cockpit.ImportSection(fromCockpit, want.From, want.Name, false);
                    cockpit.TransformSection(want.Name, Move(want.Slot, Points(from), PivotOf(fromCockpit, true), Points(own), PivotOf(cockpit, true), place));
                    placed = ObjMesh.FromLod(cockpit.Find(want.Name), 0);
                }
                names.Add(want.Name);

                CarbinModel.Section ownMain = (main == null) ? null : main.Find(want.Slot);
                if (ownMain == null)
                {
                    result.Warnings.Add(want.Slot + " is not in the car's main model: from outside " + want.Name + " is not seen");
                    continue;
                }
                CarbinModel.Section far = (fromMain == null) ? null : fromMain.Find(want.From);
                if (far != null)
                {
                    main.ImportSection(fromMain, want.From, want.Name, false);
                    main.TransformSection(want.Name, Move(want.Slot, Points(far), PivotOf(fromMain, false), Points(ownMain), PivotOf(main, false), place));
                    if (new List<CarbinModel.SubSection>(main.Find(want.Name).SubSections).Exists(delegate(CarbinModel.SubSection s) { return s.Name != "badge"; }))
                    {
                        main.RemoveSubSections(want.Name, "badge");     // writing of the donor's: this car's atlas has none of it
                    }
                    mainPicture[want.Name] = source.Body;
                }
                else
                {
                    // made from the close-up one: as many triangles as the car's own part has at each LOD, in its most used material
                    string most = null;
                    int count = -1;
                    Dictionary<uint, ObjMesh> lods = new Dictionary<uint, ObjMesh>();
                    Dictionary<string, string> map = new Dictionary<string, string>();
                    foreach (uint lod in PartImport.Lods(ownMain))
                    {
                        ObjMesh had = ObjMesh.FromLod(ownMain, lod);
                        foreach (ObjMesh.Material m in had.Materials)
                        {
                            if (m.Triangles.Count > count && Colour(table, m.Name, ShaderTextures.Kind.Main))
                            {
                                count = m.Triangles.Count;
                                most = m.Name;
                            }
                        }
                        lods[lod] = Lighter(Moved(placed, Between(want.Slot, cockpit, main)), Math.Max(80, had.TriangleCount * 3 / 2));
                    }
                    if (most == null)
                    {
                        result.Warnings.Add(want.Slot + " of the main model has no material with a colour: from outside " + want.Name + " is not seen");
                        continue;
                    }
                    placed.Materials.ForEach(delegate(ObjMesh.Material m) { map[m.Name] = most; });
                    main.DuplicateSection(want.Slot, want.Name);
                    main.RebuildLods(want.Name, lods, map, false);
                    mainPicture[want.Name] = picture;
                }
                inMain.Add(want.Name);
            }

            byte[] cockpitBytes = cockpit.ToBytes();
            Func<string, string, bool> reads = delegate(string key, string material) { return InteriorAtlas.Reads(table, key, material); };
            if (car.Interior == null)
            {
                result.Warnings.Add("no " + InteriorAtlas.AtlasFile + " in this car: the colours stay as the UVs find them");
            }
            else if (picture == null)
            {
                // a .carbin alone: its UVs mean nothing on this car's texture
                using (Bitmap has = new XdsTexture((byte[]) car.Interior.Clone()).GetLevelBitmap(0))
                using (Bitmap dark = Dark())
                {
                    cockpitBytes = Flatten(cockpitBytes, names, delegate(string n) { return dark; }, has, delegate(string material) { return reads("_cockpit", material); });
                }
                result.Warnings.Add("the source has no " + InteriorAtlas.AtlasFile + " (it goes in the same folder as the .carbin): plain dark grey");
            }
            else
            {
                cockpitBytes = Tidy(cockpitBytes, names, picture, delegate(string material) { return reads("_cockpit", material); });
                Dictionary<string, byte[]> all = new Dictionary<string, byte[]>();
                all["_cockpit"] = cockpitBytes;
                byte[] lod0;
                if (car.Models.TryGetValue("_lod0", out lod0))
                {
                    all["_lod0"] = lod0;
                }
                Dictionary<string, List<string>> carried = new Dictionary<string, List<string>>();
                carried["_cockpit"] = names;
                try
                {
                    InteriorAtlas.Result moved = InteriorAtlas.Carry(all, carried, car.Interior, picture, reads, texconv, 0.12, 1024, car.Scale);
                    if (moved != null)
                    {
                        cockpitBytes = moved.Models["_cockpit"];
                        result.Interior = moved.Atlas;
                        result.Log.AddRange(moved.Log);
                    }
                }
                catch (InvalidOperationException)
                {
                    // no room at all: each piece in the nearest colour the car has
                    using (Bitmap has = new XdsTexture((byte[]) car.Interior.Clone()).GetLevelBitmap(0))
                    {
                        cockpitBytes = Flatten(cockpitBytes, names, delegate(string n) { return picture; }, has, delegate(string material) { return reads("_cockpit", material); });
                    }
                    result.Warnings.Add(Full);
                }
            }
            result.Models["_cockpit"] = Checked(cockpitBytes, names);
            if (inMain.Count > 0)
            {
                byte[] mainBytes = DropTwin(main, result.Log);
                if (car.Body == null)
                {
                    result.Warnings.Add("no nodamage.xds in this car: from outside the colours stay as the UVs find them");
                }
                else
                {
                    using (Bitmap has = new XdsTexture((byte[]) car.Body.Clone()).GetLevelBitmap(0))
                    using (Bitmap dark = Dark())
                    {
                        mainBytes = Flatten(mainBytes, inMain, delegate(string n) { return mainPicture[n] ?? dark; }, has, delegate(string material) { return Colour(table, material, ShaderTextures.Kind.Main); });
                    }
                }
                result.Models[""] = Checked(mainBytes, inMain);
            }

            // textures the new materials read from the car's own folder and this car lacks (leather2_nrm.xds, wood.xds...)
            foreach (CarbinModel.Section section in new CarbinModel(cockpitBytes).Sections)
            {
                foreach (CarbinModel.SubSection sub in names.Contains(section.Name) ? section.SubSections : new List<CarbinModel.SubSection>())
                {
                    foreach (ShaderTextures.Texture texture in table.AllTextures(sub.Name, ShaderTextures.Kind.Cockpit))
                    {
                        string file = texture.File.ToLowerInvariant();
                        if (texture.Where == ShaderTextures.Place.Car && source.File != null && !result.Files.ContainsKey(file) && !car.HasFile(file))
                        {
                            byte[] data = source.File(file);
                            if (data != null)
                            {
                                result.Files[file] = data;
                                result.Log.Add(file + ": copied, " + sub.Name + " reads it");
                            }
                        }
                    }
                }
            }
            CarrySettings(car, source, new CarbinModel(cockpitBytes), names, result);
            return result;
        }

        // What the source car says of its materials (shadersettings.xml): without it the Zonda's wheel, "mottled" nearly without shine there,
        // was white in the M3 (user 2026-12-31). A material other parts of the cockpit use stays as this car has it.
        private static void CarrySettings(Target car, Source source, CarbinModel cockpit, List<string> names, Result result)
        {
            if (source.Models == null || source.Settings == null)
            {
                return;
            }
            const string File = "shadersettings.xml", Cockpit = "_cockpit.carbin";
            ShaderSettings from = ShaderSettings.Parse(source.Settings), into = (car.Settings == null) ? new ShaderSettings() : ShaderSettings.Parse(car.Settings);
            HashSet<string> done = new HashSet<string>();
            bool changed = false;
            foreach (CarbinModel.Section section in cockpit.Sections.FindAll(delegate(CarbinModel.Section s) { return names.Contains(s.Name); }))
            {
                foreach (CarbinModel.SubSection sub in section.SubSections)
                {
                    string material = sub.Name, technique = ShaderSettings.TechniqueName(material, Cockpit);
                    if (!done.Add(material))
                    {
                        continue;
                    }
                    ShaderSettings.Entry has = into.Find(technique), wanted = from.Find(technique);
                    if (Text(has) == Text(wanted))
                    {
                        continue;
                    }
                    CarbinModel.Section other = cockpit.Sections.Find(delegate(CarbinModel.Section s) { return !names.Contains(s.Name) && s.SubSections.Exists(delegate(CarbinModel.SubSection x) { return x.Name == material; }); });
                    if (other != null)
                    {
                        result.Log.Add(material + ": looks as in this car, " + other.Name + " has it too");
                        continue;
                    }
                    if (has != null)
                    {
                        into.Entries[into.Entries.IndexOf(has)] = (wanted == null) ? new ShaderSettings.Entry { Name = technique } : wanted.Copy(technique);
                    }
                    else
                    {
                        into.Entries.Add(wanted.Copy(technique));
                    }
                    changed = true;
                    result.Log.Add(material + ": looks as in its own car (" + File + ")");
                }
            }
            if (changed)
            {
                result.Files[File] = into.ToBytes();
            }
        }

        private static string Text(ShaderSettings.Entry entry)
        {
            return (entry == null) ? "" : string.Join("", entry.Parameters.ConvertAll<string>(delegate(ShaderSettings.Parameter p) { return p.Xml; }).ToArray());
        }

        // The 3D model alone as a part of the cockpit, for a look at it before it is used: its UVs lie on source.Interior.
        public static byte[] Look(byte[] cockpitFile, Source source, string slot, string name, Place place)
        {
            CarbinModel cockpit = new CarbinModel(cockpitFile);
            Matrix move = Move(slot, MeshPoints(source.Mesh), null, Points(cockpit.Find(slot)), PivotOf(cockpit, true), place);
            cockpit.DuplicateSection(slot, name);
            cockpit.ReplaceGeometry(name, Moved(source.Mesh, move), source.Map, false);
            return cockpit.ToBytes();
        }

        // The 500 Abarth's main model has steering_wheel001, the same wheel in the same place: it would stay when steering_wheel is hidden.
        private static byte[] DropTwin(CarbinModel main, List<string> log)
        {
            CarbinModel.Section own = main.Find(Wheel);
            foreach (CarbinModel.Section twin in main.Sections.FindAll(delegate(CarbinModel.Section s) { return s != own && s.Name.StartsWith(Wheel, StringComparison.OrdinalIgnoreCase) && char.IsDigit(s.Name[s.Name.Length - 1]); }))
            {
                Vector3 a, b, c, d;
                Box(Points(own), out a, out b);
                Box(Points(twin), out c, out d);
                if ((a - c).Length() < 0.002f && (b - d).Length() < 0.002f)
                {
                    main.RemoveSection(twin.Name);
                    log.Add("main: " + twin.Name + ", a second copy of steering_wheel, removed");
                }
            }
            return main.ToBytes();
        }

        private static Bitmap Dark()
        {
            Bitmap dark = new Bitmap(1, 1);
            dark.SetPixel(0, 0, System.Drawing.Color.FromArgb(255, 40, 40, 42));
            return dark;
        }

        private static byte[] Checked(byte[] data, List<string> names)
        {
            CarbinModel check = new CarbinModel(data);
            check.CheckDrawLists();
            foreach (string name in names)
            {
                if (check.Sections.FindAll(delegate(CarbinModel.Section s) { return s.Name == name; }).Count != 1)
                {
                    throw new InvalidDataException(name + " is not once in the model.");
                }
            }
            return data;
        }

        // ---- place ----

        private struct Pivot
        {
            public Vector3 At, Axis;
        }

        // The point and the axis the game turns the wheel around, of that file. Null when the header has none.
        private static Pivot? PivotOf(CarbinModel model, bool closeUp)
        {
            CarbinModel.HeaderLayout layout = (model.Head == null) ? null : CarbinModel.HeaderLayout.Walk(model.Head);
            int at = (model.Head != null && (model.IsHorizon || model.IsMotorsport3)) ? OtherDriverVectors(model) + ((closeUp ? 12 : 0) * 16)
                : (layout != null) ? layout.DriverVector(closeUp ? 12 : 0) : (closeUp && model.Head != null && model.Head.Length >= 0x300) ? 0x168 + (12 * 16) : -1;
            if (at < 0 || at + 28 > model.Head.Length)
            {
                return null;
            }
            Pivot pivot = new Pivot { At = Read(model.Head, at), Axis = Read(model.Head, at + 16) };
            if (pivot.At.Length() < 0.01f || Math.Abs(pivot.Axis.Length() - 1) > 0.05f)
            {
                return null;
            }
            pivot.Axis.Normalize();
            return pivot;
        }

        // The first of the 16 driver vectors (the same in every game, 2026-12-29: 311 FM3, 176 FH1 and 216 FH2 cars). FM3: a shorter start
        // of the header, and 4 gauges after them instead of 15. FH: the light flares (32 bytes each) come before the exhaust tips.
        private static int OtherDriverVectors(CarbinModel model)
        {
            byte[] head = model.Head;
            int tips;
            if (model.IsHorizon)
            {
                tips = 0x164 + (Whole(head, 0x154) * 0x20);
            }
            else
            {
                tips = 16 + ((Whole(head, 4) == 0xD) ? 0 : (Whole(head, 0) == 1) ? 0x100 : 20);
            }
            return tips + 4 + (Whole(head, tips) * CarbinModel.HeaderLayout.EmitterSize) + 4;
        }

        private static int Whole(byte[] head, int at)
        {
            return (at < 0 || at + 4 > head.Length) ? 0 : (head[at] << 24) | (head[at + 1] << 16) | (head[at + 2] << 8) | head[at + 3];
        }

        private static Vector3 Read(byte[] head, int at)
        {
            float[] v = new float[3];
            for (int i = 0; i < 3; i++)
            {
                v[i] = BitConverter.ToSingle(new byte[] { head[at + (i * 4) + 3], head[at + (i * 4) + 2], head[at + (i * 4) + 1], head[at + (i * 4)] }, 0);
            }
            return new Vector3(v[0], v[1], v[2]);
        }

        // The source part at the place of the car's own. Seats: middle and floor. Wheel: pivot on pivot, axis on axis, rim at the same depth.
        private static Matrix Move(string slot, List<Vector3> from, Pivot? fromPivot, List<Vector3> to, Pivot? toPivot, Place place)
        {
            if (place == Place.AsIs)
            {
                return Matrix.Identity;
            }
            Vector3 a, b, c, d;
            Box(from, out a, out b);
            Box(to, out c, out d);
            if (slot != Wheel)
            {
                float scale = 1;
                if (place == Place.SameSize)
                {
                    Vector3 s = b - a, t = d - c;
                    scale = Math.Min(t.X / Math.Max(1e-4f, s.X), Math.Min(t.Y / Math.Max(1e-4f, s.Y), t.Z / Math.Max(1e-4f, s.Z)));
                }
                return Matrix.CreateTranslation(-new Vector3((a.X + b.X) / 2, a.Y, (a.Z + b.Z) / 2)) * Matrix.CreateScale(scale) * Matrix.CreateTranslation(new Vector3((c.X + d.X) / 2, c.Y, (c.Z + d.Z) / 2));
            }
            Vector3 axis = toPivot.HasValue ? toPivot.Value.Axis : Normal(to), fromAxis = fromPivot.HasValue ? fromPivot.Value.Axis : Normal(from);
            if (Vector3.Dot(axis, fromAxis) < 0)
            {
                fromAxis = -fromAxis;
            }
            if (!fromPivot.HasValue && Vector3.Dot(axis, fromAxis) < 0.5f)
            {
                fromAxis = axis;        // a deep hub, or a model turned another way: left as it is, the user turns it
            }
            Vector3 rim, fromRim;
            float radius = Circle(to, axis, out rim), fromRadius = Circle(from, fromAxis, out fromRim);
            float size = (place == Place.SameSize) ? radius / Math.Max(1e-4f, fromRadius) : 1;
            Vector3 centre = toPivot.HasValue ? OnAxis(rim, toPivot.Value) : rim;
            Vector3 fromCentre = fromPivot.HasValue ? OnAxis(fromRim, fromPivot.Value) : fromRim;
            return Matrix.CreateTranslation(-fromCentre) * Matrix.CreateScale(size) * Turn(fromAxis, axis) * Matrix.CreateTranslation(centre);
        }

        // From the place in the cockpit to the one in the main model, which has its own driver's rig (docs\DRIVER_POSITION.md).
        private static Matrix Between(string slot, CarbinModel cockpit, CarbinModel main)
        {
            return Move(slot, Points(cockpit.Find(slot)), PivotOf(cockpit, true), Points(main.Find(slot)), PivotOf(main, false), Place.OwnSize);
        }

        // What brings a wheel moved by hand back on the car's steering axis; identity when it is there already or the file has no axis.
        public static Matrix Centred(CarbinModel model, string part, bool closeUp)
        {
            Pivot? pivot = PivotOf(model, closeUp);
            CarbinModel.Section section = model.Find(part);
            if (pivot == null || section == null)
            {
                return Matrix.Identity;
            }
            Vector3 rim;
            Circle(Points(section), pivot.Value.Axis, out rim);
            Vector3 move = OnAxis(rim, pivot.Value) - rim;
            return (move.Length() < 0.0005f) ? Matrix.Identity : Matrix.CreateTranslation(move);
        }

        // The steering axis of the file and how far along it the wheel's rim lies (BossKit). False when the header has none.
        internal static bool WheelAxis(CarbinModel model, CarbinModel.Section wheel, bool closeUp, out Vector3 at, out Vector3 axis, out float rim)
        {
            Pivot? pivot = PivotOf(model, closeUp);
            at = axis = Vector3.Zero;
            rim = 0;
            if (pivot == null)
            {
                return false;
            }
            Vector3 centre;
            at = pivot.Value.At;
            axis = (pivot.Value.Axis.Z < 0) ? -pivot.Value.Axis : pivot.Value.Axis;
            Circle(Points(wheel), axis, out centre);
            rim = Vector3.Dot(centre - at, axis);
            return true;
        }

        private static Vector3 OnAxis(Vector3 point, Pivot pivot)
        {
            return pivot.At + (pivot.Axis * Vector3.Dot(point - pivot.At, pivot.Axis));
        }

        private static Matrix Turn(Vector3 from, Vector3 to)
        {
            Vector3 around = Vector3.Cross(from, to);
            float sine = around.Length();
            return (sine < 1e-5f) ? Matrix.Identity : Matrix.CreateFromAxisAngle(around / sine, (float) Math.Atan2(sine, Vector3.Dot(from, to)));
        }

        // The direction a wheel is thinnest in: the smallest spread of its points (inverse iteration on the 3 x 3 covariance).
        internal static Vector3 Normal(List<Vector3> points)
        {
            Vector3 middle = Middle(points);
            double xx = 0, xy = 0, xz = 0, yy = 0, yz = 0, zz = 0;
            foreach (Vector3 p in points)
            {
                Vector3 q = p - middle;
                xx += q.X * q.X; xy += q.X * q.Y; xz += q.X * q.Z; yy += q.Y * q.Y; yz += q.Y * q.Z; zz += q.Z * q.Z;
            }
            double more = (xx + yy + zz) * 1e-6;
            xx += more; yy += more; zz += more;
            double[] n = { 0.05, 0.2, 1 };
            for (int i = 0; i < 40; i++)
            {
                double a = (yy * zz) - (yz * yz), b = (xz * yz) - (xy * zz), c = (xy * yz) - (xz * yy), e = (xx * zz) - (xz * xz), f = (xy * xz) - (xx * yz), g = (xx * yy) - (xy * xy);
                double[] m = { (a * n[0]) + (b * n[1]) + (c * n[2]), (b * n[0]) + (e * n[1]) + (f * n[2]), (c * n[0]) + (f * n[1]) + (g * n[2]) };
                double length = Math.Sqrt((m[0] * m[0]) + (m[1] * m[1]) + (m[2] * m[2]));
                if (length < 1e-30)
                {
                    break;
                }
                n = new double[] { m[0] / length, m[1] / length, m[2] / length };
            }
            Vector3 normal = new Vector3((float) n[0], (float) n[1], (float) n[2]);
            return (normal.Z < 0) ? -normal : normal;
        }

        // The rim as a circle around that axis: the farthest point of every 5 degrees, a circle by least squares, the points well inside it
        // (a flat bottom, a yoke's gaps) left out. Returns the radius.
        internal static float Circle(List<Vector3> points, Vector3 axis, out Vector3 centre)
        {
            Vector3 u = Vector3.Normalize(Vector3.Cross(Math.Abs(axis.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY, axis)), v = Vector3.Cross(axis, u);
            double left = double.MaxValue, right = double.MinValue, low = double.MaxValue, high = double.MinValue;
            List<double[]> flat = new List<double[]>();
            foreach (Vector3 p in points)
            {
                double[] q = { Vector3.Dot(p, u), Vector3.Dot(p, v), Vector3.Dot(p, axis) };
                flat.Add(q);
                left = Math.Min(left, q[0]); right = Math.Max(right, q[0]); low = Math.Min(low, q[1]); high = Math.Max(high, q[1]);
            }
            double x = (left + right) / 2, y = (low + high) / 2, r = Math.Max(right - left, high - low) / 2, depth = 0;
            for (int pass = 0; pass < 6; pass++)
            {
                double[][] far = new double[72][];
                double[] distance = new double[72];
                foreach (double[] q in flat)
                {
                    double dx = q[0] - x, dy = q[1] - y, d = Math.Sqrt((dx * dx) + (dy * dy));
                    int sector = Math.Min(71, (int) ((Math.Atan2(dy, dx) + Math.PI) / (2 * Math.PI) * 72));
                    if (d > distance[sector])
                    {
                        distance[sector] = d;
                        far[sector] = q;
                    }
                }
                List<double[]> rim = new List<double[]>();
                for (int i = 0; i < 72; i++)
                {
                    if (far[i] != null && distance[i] > r * ((pass < 2) ? 0.85 : 0.96))
                    {
                        rim.Add(far[i]);
                    }
                }
                if (rim.Count < 12)
                {
                    break;
                }
                // x2 + y2 + Dx + Ey + F = 0, around the last centre
                double sx = 0, sy = 0, sxx = 0, syy = 0, sxy = 0, sxz = 0, syz = 0, sz = 0;
                depth = 0;
                foreach (double[] q in rim)
                {
                    double px = q[0] - x, py = q[1] - y, pz = (px * px) + (py * py);
                    sx += px; sy += py; sxx += px * px; syy += py * py; sxy += px * py; sxz += px * pz; syz += py * pz; sz += pz;
                    depth += q[2] / rim.Count;
                }
                double n = rim.Count, a = sxx - (sx * sx / n), b = sxy - (sx * sy / n), c = syy - (sy * sy / n), e = (sxz - (sx * sz / n)) / 2, f = (syz - (sy * sz / n)) / 2, det = (a * c) - (b * b);
                if (Math.Abs(det) < 1e-12)
                {
                    break;
                }
                double cx = ((e * c) - (f * b)) / det, cy = ((a * f) - (b * e)) / det;
                r = Math.Sqrt(Math.Max(1e-8, (sz / n) - (2 * cx * sx / n) - (2 * cy * sy / n) + (cx * cx) + (cy * cy)));
                x += cx;
                y += cy;
            }
            centre = (u * (float) x) + (v * (float) y) + (axis * (float) depth);
            return (float) r;
        }

        // The points of the part's best LOD.
        internal static List<Vector3> Points(CarbinModel.Section section)
        {
            List<uint> lods = PartImport.Lods(section);
            lods.Sort();
            return (lods.Count == 0) ? new List<Vector3>() : MeshPoints(ObjMesh.FromLod(section, lods[0]));
        }

        internal static List<Vector3> MeshPoints(ObjMesh mesh)
        {
            HashSet<Vector3> points = new HashSet<Vector3>();
            foreach (ObjMesh.Material material in mesh.Materials)
            {
                foreach (ObjMesh.Corner[] triangle in material.Triangles)
                {
                    foreach (ObjMesh.Corner corner in triangle)
                    {
                        points.Add(corner.Position);
                    }
                }
            }
            return new List<Vector3>(points);
        }

        internal static void Box(List<Vector3> points, out Vector3 min, out Vector3 max)
        {
            min = new Vector3(float.MaxValue);
            max = new Vector3(float.MinValue);
            foreach (Vector3 p in points)
            {
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }
        }

        private static Vector3 Middle(List<Vector3> points)
        {
            Vector3 min, max;
            Box(points, out min, out max);
            return (min + max) / 2;
        }

        private static ObjMesh Moved(ObjMesh mesh, Matrix move)
        {
            return Each(mesh, delegate(ObjMesh.Corner[] t)
            {
                return Array.ConvertAll(t, delegate(ObjMesh.Corner c)
                {
                    Vector3 normal = c.HasNormal ? Vector3.TransformNormal(c.Normal, move) : c.Normal;
                    if (c.HasNormal && normal.LengthSquared() > 1e-12f)
                    {
                        normal.Normalize();
                    }
                    return new ObjMesh.Corner { Position = Vector3.Transform(c.Position, move), Normal = normal, HasNormal = c.HasNormal, Uv = c.Uv, HasUv = c.HasUv };
                });
            });
        }

        private static ObjMesh Each(ObjMesh mesh, Func<ObjMesh.Corner[], ObjMesh.Corner[]> made)
        {
            ObjMesh result = new ObjMesh();
            foreach (ObjMesh.Material material in mesh.Materials)
            {
                ObjMesh.Material into = new ObjMesh.Material { Name = material.Name, Exact = material.Exact };
                foreach (ObjMesh.Corner[] triangle in material.Triangles)
                {
                    ObjMesh.Corner[] one = made(triangle);
                    if (one != null)
                    {
                        into.Triangles.Add(one);
                    }
                }
                if (into.Triangles.Count > 0)
                {
                    result.Materials.Add(into);
                }
            }
            return result;
        }

        // A lighter mesh for far away: points of the same small cube become one, the cube as large as it takes. Same shape, rougher.
        internal static ObjMesh Lighter(ObjMesh mesh, int triangles)
        {
            if (mesh.TriangleCount <= triangles)
            {
                return mesh;
            }
            ObjMesh best = mesh;
            float low = 0.002f, high = 0.4f;
            for (int i = 0; i < 9; i++)
            {
                float side = (float) Math.Sqrt(low * high);
                Dictionary<Vector3, Vector4> cubes = new Dictionary<Vector3, Vector4>();
                Func<Vector3, Vector3> cube = delegate(Vector3 p) { return new Vector3((float) Math.Floor(p.X / side), (float) Math.Floor(p.Y / side), (float) Math.Floor(p.Z / side)); };
                foreach (Vector3 p in MeshPoints(mesh))
                {
                    Vector4 sum;
                    cubes.TryGetValue(cube(p), out sum);
                    cubes[cube(p)] = sum + new Vector4(p, 1);
                }
                HashSet<string> seen = new HashSet<string>();
                ObjMesh light = Each(mesh, delegate(ObjMesh.Corner[] t)
                {
                    Vector3[] at = Array.ConvertAll(t, delegate(ObjMesh.Corner c) { return cube(c.Position); });
                    if (at[0] == at[1] || at[1] == at[2] || at[0] == at[2])
                    {
                        return null;
                    }
                    int first = (Less(at[1], at[0]) && !Less(at[2], at[1])) ? 1 : (Less(at[2], at[0]) && Less(at[2], at[1])) ? 2 : 0;
                    if (!seen.Add(at[first] + "|" + at[(first + 1) % 3] + "|" + at[(first + 2) % 3]))
                    {
                        return null;
                    }
                    ObjMesh.Corner[] one = new ObjMesh.Corner[3];
                    for (int k = 0; k < 3; k++)
                    {
                        Vector4 sum = cubes[at[k]];
                        one[k] = new ObjMesh.Corner { Position = new Vector3(sum.X, sum.Y, sum.Z) / sum.W, Normal = t[k].Normal, HasNormal = t[k].HasNormal, Uv = t[k].Uv, HasUv = t[k].HasUv };
                    }
                    return one;
                });
                if (light.TriangleCount > triangles)
                {
                    low = side;
                }
                else
                {
                    high = side;
                    best = (light.TriangleCount > 0) ? light : best;
                }
            }
            return best;
        }

        private static bool Less(Vector3 a, Vector3 b)
        {
            return (a.X != b.X) ? a.X < b.X : (a.Y != b.Y) ? a.Y < b.Y : a.Z < b.Z;
        }

        // ---- colours ----

        internal static bool Colour(ShaderTextures table, string material, ShaderTextures.Kind kind)
        {
            List<ShaderTextures.Texture> textures = table.ColourTextures(material, kind);
            return textures.Count > 0 && textures[0].Where == ShaderTextures.Place.Car && textures[0].File.StartsWith("nodamage", StringComparison.OrdinalIgnoreCase);
        }

        internal sealed class Pixels
        {
            public readonly int Width, Height;
            private readonly int[] data;

            public Pixels(Bitmap bitmap)
            {
                this.Width = bitmap.Width;
                this.Height = bitmap.Height;
                this.data = new int[this.Width * this.Height];
                BitmapData bits = bitmap.LockBits(new System.Drawing.Rectangle(0, 0, this.Width, this.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                for (int y = 0; y < this.Height; y++)
                {
                    System.Runtime.InteropServices.Marshal.Copy(new IntPtr(bits.Scan0.ToInt64() + ((long) y * bits.Stride)), this.data, y * this.Width, this.Width);
                }
                bitmap.UnlockBits(bits);
            }

            public System.Drawing.Color At(double u, double v)
            {
                u -= Math.Floor(u);
                v -= Math.Floor(v);
                return System.Drawing.Color.FromArgb(this.data[(Math.Min(this.Height - 1, (int) (v * this.Height)) * this.Width) + Math.Min(this.Width - 1, (int) (u * this.Width))]);
            }
        }

        // The pieces of a mesh whose UVs hang together, with the mean colour each shows.
        private sealed class Piece
        {
            public List<int> Points = new List<int>();
            public double R, G, B, Area;
            public double[] Best;           // a point of the picture with that colour
        }

        private static List<Piece> Pieces(UvSession.Part part, Pixels picture)
        {
            Dictionary<int, int> up = new Dictionary<int, int>();
            Func<int, int> top = delegate(int v) { while (up[v] != v) { up[v] = up[up[v]]; v = up[v]; } return v; };
            foreach (int f in part.EditFaces)
            {
                foreach (int v in part.Faces[f])
                {
                    if (!up.ContainsKey(v))
                    {
                        up[v] = v;
                    }
                }
                up[top(part.Faces[f][1])] = top(part.Faces[f][0]);
                up[top(part.Faces[f][2])] = top(part.Faces[f][0]);
            }
            Dictionary<int, Piece> pieces = new Dictionary<int, Piece>();
            foreach (int v in new List<int>(up.Keys))
            {
                Piece piece;
                if (!pieces.TryGetValue(top(v), out piece))
                {
                    pieces[top(v)] = piece = new Piece();
                }
                piece.Points.Add(v);
            }
            // two passes: the mean colour, weighed by the size of the face in space, then the sampled point nearest to it
            double[][] inside = { new double[] { 1 / 3.0, 1 / 3.0 }, new double[] { 0.6, 0.2 }, new double[] { 0.2, 0.6 }, new double[] { 0.2, 0.2 } };
            Dictionary<Piece, double> near = new Dictionary<Piece, double>();
            for (int pass = 0; pass < 2; pass++)
            {
                foreach (int f in part.EditFaces)
                {
                    int[] t = part.Faces[f];
                    Piece piece = pieces[top(t[0])];
                    Vector3 a = Position(part, t[0]), b = Position(part, t[1]), c = Position(part, t[2]);
                    double area = Math.Max(1e-9, Vector3.Cross(b - a, c - a).Length()) / inside.Length;
                    foreach (double[] w in inside)
                    {
                        double u = (part.U[t[0]] * w[0]) + (part.U[t[1]] * w[1]) + (part.U[t[2]] * (1 - w[0] - w[1])), v = (part.V[t[0]] * w[0]) + (part.V[t[1]] * w[1]) + (part.V[t[2]] * (1 - w[0] - w[1]));
                        System.Drawing.Color colour = picture.At(u, v);
                        if (pass == 0)
                        {
                            piece.R += colour.R * area;
                            piece.G += colour.G * area;
                            piece.B += colour.B * area;
                            piece.Area += area;
                        }
                        else
                        {
                            double off = Off(colour, piece.R / piece.Area, piece.G / piece.Area, piece.B / piece.Area), had;
                            if (!near.TryGetValue(piece, out had) || off < had)
                            {
                                near[piece] = off;
                                piece.Best = new double[] { u - Math.Floor(u), v - Math.Floor(v) };
                            }
                        }
                    }
                }
            }
            return new List<Piece>(pieces.Values);
        }

        private static double Off(System.Drawing.Color c, double r, double g, double b)
        {
            return ((c.R - r) * (c.R - r)) + ((c.G - g) * (c.G - g)) + ((c.B - b) * (c.B - b));
        }

        private static Vector3 Position(UvSession.Part part, int v)
        {
            return new Vector3((float) part.Positions[v * 3], (float) part.Positions[(v * 3) + 1], (float) part.Positions[(v * 3) + 2]);
        }

        private static UvSession Session(CarbinModel model, List<string> names, Predicate<string> reads)
        {
            List<int[]> meshes = new List<int[]>();
            List<List<int>> faces = new List<List<int>>();
            for (int s = 0; s < model.Sections.Count; s++)
            {
                for (int m = 0; names.Contains(model.Sections[s].Name) && m < model.Sections[s].SubSections.Count; m++)
                {
                    if (reads(model.Sections[s].SubSections[m].Name))
                    {
                        meshes.Add(new int[] { s, m });
                        faces.Add(null);
                    }
                }
            }
            return (meshes.Count == 0) ? null : UvSession.Create(model, meshes, faces, 0, true);
        }

        // UVs the atlas can take: a piece out of 0..1 is brought in by whole steps; one that repeats the picture shows its mean colour.
        private static byte[] Tidy(byte[] data, List<string> names, Bitmap picture, Predicate<string> reads)
        {
            UvSession session = Session(new CarbinModel(data), names, reads);
            if (session == null)
            {
                return data;
            }
            Pixels pixels = new Pixels(picture);
            bool any = false;
            foreach (UvSession.Part part in session.Parts)
            {
                foreach (Piece piece in Pieces(part, pixels))
                {
                    float left = float.MaxValue, right = float.MinValue, low = float.MaxValue, high = float.MinValue;
                    foreach (int v in piece.Points)
                    {
                        left = Math.Min(left, part.U[v]); right = Math.Max(right, part.U[v]); low = Math.Min(low, part.V[v]); high = Math.Max(high, part.V[v]);
                    }
                    if (left >= 0 && right <= 1 && low >= 0 && high <= 1)
                    {
                        continue;
                    }
                    any = true;
                    float du = (float) Math.Floor(left + 0.001f), dv = (float) Math.Floor(low + 0.001f);
                    bool fits = right - du <= 1.001f && high - dv <= 1.001f;
                    foreach (int v in piece.Points)
                    {
                        part.U[v] = fits ? Math.Max(0, Math.Min(1, part.U[v] - du)) : (float) piece.Best[0];
                        part.V[v] = fits ? Math.Max(0, Math.Min(1, part.V[v] - dv)) : (float) piece.Best[1];
                    }
                }
            }
            if (!any)
            {
                return data;
            }
            session.Commit();
            return session.ToBytes();
        }

        // Every piece in the plain colour of this car's texture nearest to the one it had: only of the zones the car's own cabin shows.
        private static byte[] Flatten(byte[] data, List<string> names, Func<string, Bitmap> picture, Bitmap has, Predicate<string> reads)
        {
            CarbinModel model = new CarbinModel(data);
            const int Cells = 128;
            bool[,] used = new bool[Cells, Cells];
            foreach (CarbinModel.Section section in model.Sections)
            {
                if (names.Contains(section.Name) || !(section.Name.StartsWith("seat", StringComparison.OrdinalIgnoreCase) || section.Name.StartsWith(Wheel, StringComparison.OrdinalIgnoreCase) || section.Name.StartsWith("interior", StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }
                foreach (uint lod in PartImport.Lods(section))
                {
                    foreach (ObjMesh.Material material in ObjMesh.FromLod(section, lod).Materials)
                    {
                        foreach (ObjMesh.Corner[] t in reads(material.Name) ? material.Triangles : new List<ObjMesh.Corner[]>())
                        {
                            InteriorAtlas.Mark(used, In(t[0].Uv.X), In(1 - t[0].Uv.Y), In(t[1].Uv.X), In(1 - t[1].Uv.Y), In(t[2].Uv.X), In(1 - t[2].Uv.Y));      // ObjMesh has V up
                        }
                    }
                }
            }
            Pixels own = new Pixels(has);
            List<KeyValuePair<double[], System.Drawing.Color>> plain = new List<KeyValuePair<double[], System.Drawing.Color>>(), any = new List<KeyValuePair<double[], System.Drawing.Color>>();
            for (int y = 0; y < Cells; y++)
            {
                for (int x = 0; x < Cells; x++)
                {
                    if (!used[x, y])
                    {
                        continue;
                    }
                    double u = (x + 0.5) / Cells, v = (y + 0.5) / Cells;
                    int[] low = { 255, 255, 255 }, high = { 0, 0, 0 };
                    for (int k = 0; k < 9; k++)
                    {
                        System.Drawing.Color c = own.At(u + (((k % 3) - 1) * 0.004), v + (((k / 3) - 1) * 0.004));
                        int[] rgb = { c.R, c.G, c.B };
                        for (int i = 0; i < 3; i++)
                        {
                            low[i] = Math.Min(low[i], rgb[i]);
                            high[i] = Math.Max(high[i], rgb[i]);
                        }
                    }
                    KeyValuePair<double[], System.Drawing.Color> point = new KeyValuePair<double[], System.Drawing.Color>(new double[] { u, v }, own.At(u, v));
                    any.Add(point);
                    if (high[0] - low[0] < 30 && high[1] - low[1] < 30 && high[2] - low[2] < 30)
                    {
                        plain.Add(point);
                    }
                }
            }
            plain = (plain.Count > 0) ? plain : any;
            if (plain.Count == 0)
            {
                return data;
            }
            byte[] made = data;
            foreach (string name in names)
            {
                UvSession session = Session(new CarbinModel(made), new List<string> { name }, reads);
                if (session == null)
                {
                    continue;
                }
                Pixels pixels = new Pixels(picture(name));
                foreach (UvSession.Part part in session.Parts)
                {
                    foreach (Piece piece in Pieces(part, pixels))
                    {
                        double best = double.MaxValue;
                        double[] at = null;
                        foreach (KeyValuePair<double[], System.Drawing.Color> point in plain)
                        {
                            double off = Off(point.Value, piece.R / piece.Area, piece.G / piece.Area, piece.B / piece.Area);
                            if (off < best)
                            {
                                best = off;
                                at = point.Key;
                            }
                        }
                        foreach (int v in piece.Points)
                        {
                            part.U[v] = (float) at[0];
                            part.V[v] = (float) at[1];
                        }
                    }
                }
                session.Commit();
                made = session.ToBytes();
            }
            return made;
        }

        private static float In(float value)
        {
            return value - (float) Math.Floor(value);
        }

        // The pictures and colours of a 3D model on one sheet, its UVs moved there (ObjMesh has V up, the sheet down). alpha: the mask the car's own
        // interior texture has. A picture repeated more than four times shows its mean colour.
        public static Bitmap Compose(ObjMesh mesh, Dictionary<string, Bitmap> looks, int alpha, out ObjMesh laid)
        {
            const int Side = 1024;
            Bitmap sheet = new Bitmap(Side, Side, PixelFormat.Format32bppArgb);
            laid = new ObjMesh();
            int across = 1;
            while (across * across < mesh.Materials.Count)
            {
                across++;
            }
            float cell = 1f / across, border = 12f / Side;
            using (Graphics g = Graphics.FromImage(sheet))
            {
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
                for (int i = 0; i < mesh.Materials.Count; i++)
                {
                    ObjMesh.Material material = mesh.Materials[i];
                    Bitmap look = looks[material.Name];
                    float left = (i % across) * cell, top = (i / across) * cell, room = cell - (2 * border);
                    bool plain = look.Width == 1 && look.Height == 1;
                    float wide = 1, high = 1;
                    foreach (ObjMesh.Corner[] t in material.Triangles)
                    {
                        plain |= !t[0].HasUv || !t[1].HasUv || !t[2].HasUv;
                        wide = Math.Max(wide, Math.Max(t[0].Uv.X, Math.Max(t[1].Uv.X, t[2].Uv.X)) - Floor(t, true));
                        high = Math.Max(high, 1 - Math.Min(t[0].Uv.Y, Math.Min(t[1].Uv.Y, t[2].Uv.Y)) - Floor(t, false));
                    }
                    wide = (float) Math.Ceiling(wide - 0.001f);
                    high = (float) Math.Ceiling(high - 0.001f);
                    plain |= wide > 4 || high > 4;
                    RectangleF at = new RectangleF((left + border) * Side, (top + border) * Side, room * Side, room * Side);
                    using (Bitmap one = new Bitmap(1, 1))
                    {
                        using (Graphics small = Graphics.FromImage(one))
                        {
                            small.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
                            small.DrawImage(look, new System.Drawing.Rectangle(0, 0, 1, 1), 0, 0, look.Width, look.Height, GraphicsUnit.Pixel);
                        }
                        using (SolidBrush brush = new SolidBrush(System.Drawing.Color.FromArgb(255, plain && look.Width == 1 ? look.GetPixel(0, 0) : one.GetPixel(0, 0))))
                        {
                            g.FillRectangle(brush, left * Side, top * Side, cell * Side, cell * Side);
                        }
                    }
                    for (int k = 0; !plain && k < (int) (wide * high); k++)
                    {
                        g.DrawImage(look, new RectangleF(at.X + ((k % (int) wide) * at.Width / wide), at.Y + ((k / (int) wide) * at.Height / high), at.Width / wide, at.Height / high));
                    }
                    ObjMesh.Material into = new ObjMesh.Material { Name = material.Name };
                    foreach (ObjMesh.Corner[] t in material.Triangles)
                    {
                        float du = Floor(t, true), dv = Floor(t, false);
                        into.Triangles.Add(Array.ConvertAll(t, delegate(ObjMesh.Corner c)
                        {
                            Vector2 uv = plain ? new Vector2(left + (cell / 2), top + (cell / 2)) : new Vector2(left + border + ((c.Uv.X - du) / wide * room), top + border + ((1 - c.Uv.Y - dv) / high * room));
                            return new ObjMesh.Corner { Position = c.Position, Normal = c.Normal, HasNormal = c.HasNormal, Uv = new Vector2(uv.X, 1 - uv.Y), HasUv = true };
                        }));
                    }
                    laid.Materials.Add(into);
                }
            }
            // the mask, over every pixel
            BitmapData bits = sheet.LockBits(new System.Drawing.Rectangle(0, 0, Side, Side), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            int[] row = new int[Side];
            for (int y = 0; y < Side; y++)
            {
                IntPtr line = new IntPtr(bits.Scan0.ToInt64() + ((long) y * bits.Stride));
                System.Runtime.InteropServices.Marshal.Copy(line, row, 0, Side);
                for (int x = 0; x < Side; x++)
                {
                    row[x] = (row[x] & 0xFFFFFF) | (alpha << 24);
                }
                System.Runtime.InteropServices.Marshal.Copy(row, 0, line, Side);
            }
            sheet.UnlockBits(bits);
            return sheet;
        }

        private static float Floor(ObjMesh.Corner[] t, bool u)
        {
            float least = u ? Math.Min(t[0].Uv.X, Math.Min(t[1].Uv.X, t[2].Uv.X)) : 1 - Math.Max(t[0].Uv.Y, Math.Max(t[1].Uv.Y, t[2].Uv.Y));
            return (float) Math.Floor(least + 0.001f);
        }

        // The mask (alpha) most of the car's own seats and wheel have in the interior texture.
        public static int Mask(CarbinModel cockpit, Bitmap interior, Predicate<string> reads)
        {
            int[] count = new int[256];
            Pixels pixels = new Pixels(interior);
            foreach (string slot in Slots)
            {
                CarbinModel.Section section = cockpit.Find(slot);
                foreach (ObjMesh.Material material in (section == null) ? new List<ObjMesh.Material>() : ObjMesh.FromLod(section, 0).Materials)
                {
                    foreach (ObjMesh.Corner[] t in reads(material.Name) ? material.Triangles : new List<ObjMesh.Corner[]>())
                    {
                        count[pixels.At((t[0].Uv.X + t[1].Uv.X + t[2].Uv.X) / 3, 1 - ((t[0].Uv.Y + t[1].Uv.Y + t[2].Uv.Y) / 3)).A]++;
                    }
                }
            }
            int all = 0, sum = 0, middle = 0;
            Array.ForEach(count, delegate(int n) { all += n; });
            for (; middle < 255 && (sum += count[middle]) * 2 < all; middle++)
            {
            }
            return middle;
        }
    }

    // What the weight rows call of the seats and the steering wheel, by level (HaltechRows writes them).
    internal static class CabinRows
    {
        public const string Own = "", None = "-";

        // choices: level -> what changes there. The levels and slots not in it stay as they are.
        public static void Change(int level, List<string> names, Dictionary<int, Dictionary<string, string>> choices)
        {
            Dictionary<string, string> choice;
            if (choices.TryGetValue(level, out choice))
            {
                Change(level, names, new int[] { level }, choice);
            }
        }

        // choice: slot -> the new part, Own (the car's again) or None (nothing there), at those levels. The rest of the row stays.
        public static void Change(int level, List<string> names, ICollection<int> levels, Dictionary<string, string> choice)
        {
            if (!levels.Contains(level))
            {
                return;
            }
            foreach (KeyValuePair<string, string> one in choice)
            {
                Predicate<string> about = delegate(string n)
                {
                    n = n.Trim();
                    return n.Equals("-" + one.Key, StringComparison.OrdinalIgnoreCase) || string.Equals(CabinParts.SlotOf(n), one.Key, StringComparison.OrdinalIgnoreCase);
                };
                HashSet<string> has = new HashSet<string>(names.FindAll(about).ConvertAll(delegate(string n) { return n.Trim(); }), StringComparer.OrdinalIgnoreCase), want = new HashSet<string>();
                if (one.Value != Own)
                {
                    want.Add("-" + one.Key);
                    if (one.Value != None)
                    {
                        want.Add(one.Value);
                    }
                }
                if (has.SetEquals(want))
                {
                    continue;       // so already: the row keeps its text
                }
                names.RemoveAll(about);
                if (one.Value != Own)
                {
                    int at = 0;
                    if (one.Value != None)
                    {
                        names.Insert(at++, one.Value);
                    }
                    names.Insert(at, "-" + one.Key);
                }
            }
        }

        public static bool IsOurs(string name)
        {
            return CabinParts.SlotOf(name.Trim()) != null;
        }

        // What a slot shows at a level now: Own, None or the part's name.
        public static string Now(string row, string slot)
        {
            string found = Own;
            foreach (string name in Array.ConvertAll(row.Split(','), delegate(string n) { return n.Trim(); }))
            {
                if (string.Equals(CabinParts.SlotOf(name), slot, StringComparison.OrdinalIgnoreCase))
                {
                    return name;
                }
                found = name.Equals("-" + slot, StringComparison.OrdinalIgnoreCase) ? None : found;
            }
            return found;
        }

        // The seats and wheels of the models that no row calls once the choice is made: they would be a dead weight, or always seen.
        public static List<string> Orphans(List<KeyValuePair<int, string>> rows, Dictionary<int, Dictionary<string, string>> choices, IEnumerable<byte[]> models)
        {
            HashSet<string> called = new HashSet<string>(StringComparer.OrdinalIgnoreCase), before = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<int, string> row in rows)
            {
                List<string> names = new List<string>(row.Value.Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries)).ConvertAll(delegate(string n) { return n.Trim(); });
                before.UnionWith(names);
                Change(row.Key, names, choices);
                called.UnionWith(names);
            }
            HashSet<string> orphans = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (byte[] model in models)
            {
                foreach (CarbinModel.Section section in new CarbinModel(model).Sections)
                {
                    if (IsOurs(section.Name) && before.Contains(section.Name) && !called.Contains(section.Name))
                    {
                        orphans.Add(section.Name);
                    }
                }
            }
            return new List<string>(orphans);
        }
    }
}
