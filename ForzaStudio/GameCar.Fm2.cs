namespace ForzaStudio
{
    using Microsoft.Xna.Framework;
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Runtime.InteropServices;
    using Bitmap = System.Drawing.Bitmap;

    // The Game view of Forza Motorsport 2 cars: what its database, files and default.xex do differently from FM4 (GameCar,
    // GameCarFiles). Read in the game's default.xex on 2026-12-16 (E:\DEV\fm4dev\GameView_fm2\re), addresses in the comments:
    //   - one .carbin per car with LODs 1-5: no close-up file and no cockpit file, the interior is in it;
    //   - every row is the car's (Ordinal = Data_Car.Id): no List_UpgradeCarBody, no Data_CarBody;
    //   - parts shown 8258F018 + 8256C248, wheel centres 8234DDE0, wheel scales 8255F170, model extents 82561F58, brakes 821ECDF0.
    internal sealed class GameCarFm2 : GameCar
    {
        // The parts a car shows whatever is fitted (8258F018). Any other name shows only when a fitted upgrade lists it.
        private static readonly HashSet<string> Always = new HashSet<string>((
            "body,bumperFrameF,bumperFrameR,mirrorL,mirrorR,trunk,trunk1,grille,wheelLF,wheelLR,wheelRF,wheelRR,interior,seatL,seatR,steering_wheel,"
            + "headlightL,headlightR,headlightLdown,headlightRdown,taillightL,taillightR,"
            + "glassF,glassLF,glassLM,glassLR,glassRF,glassRM,glassRR,glassR,glassLHL,glassRHL,glassLTL,glassRTL,glassT,"
            + "lexanF,lexanLF,lexanLM,lexanLR,lexanRF,lexanRM,lexanRR,lexanR,lexanLHL,lexanRHL,lexanLTL,lexanRTL,lexanT,"
            + "glassFB,glassLFB,glassLMB,glassLRB,glassRFB,glassRMB,glassRRB,glassRB,glassTB,"
            + "lexanFB,lexanLFB,lexanLMB,lexanLRB,lexanRFB,lexanRMB,lexanRRB,lexanRB,lexanTB,"
            + "exhaust,exhaustL,exhaustR,exhausta,exhaustLa,exhaustRa").Split(','), StringComparer.OrdinalIgnoreCase);

        // Combo_Colors.Sequence -> BaseTexture: nodamage.xds, or a picture of that colour alone (stripes).
        internal readonly Dictionary<int, string> BaseTextures = new Dictionary<int, string>();
        private Dictionary<string, double> brakes;

        internal override void ReadCar()
        {
            this.car = this.Numbers("SELECT * FROM Data_Car WHERE Id = ?", this.CarId);
            this.body = this.car;
            foreach (string side in new string[] { "Front", "Rear" })
            {
                // The later games' names, which GameCar.Wheels reads.
                this.car[side + "TireWidthMM"] = Get(this.car, "StockTire-" + side + "Width-mm");
                this.car[side + "TireAspect"] = Get(this.car, "StockTire-" + side + "Aspect-pct");
                this.car[side + "WheelDiameterIN"] = Get(this.car, "StockTire-" + side + "Wheel-in");
            }
            double steer = Get(this.car, "SteerMaxAngle");
            this.MaxSteer = MathHelper.ToRadians((steer > 1 && steer < 80) ? (float) steer : 36f);
            this.FrontCaliper = GameColor.ToColor((long) Get(this.car, "CaliperRGBFront"));
            this.RearCaliper = GameColor.ToColor((long) Get(this.car, "CaliperRGBRear"));
            foreach (object[] row in this.db.Query("SELECT PartsString FROM List_PartsStrings").Rows)
            {
                foreach (string name in Names(row[0] as string))
                {
                    if (!name.StartsWith("-"))
                    {
                        this.kitNames.Add(name);
                    }
                }
            }
            if (this.HasTable("CarTrackOffsets"))
            {
                Dictionary<string, double> offsets = this.Numbers("SELECT * FROM CarTrackOffsets WHERE Id = ?", this.CarId);
                this.trackOffsets = new double[] { Get(offsets, "FrontOffset"), Get(offsets, "RearOffset"), 0, 0 };
            }

            this.Options[Slot.BodyKit] = new List<Option>();
            this.Set(Slot.FrontBumper, this.Parts("List_UpgradeFrontBumper", "Ordinal", this.CarId));
            this.Set(Slot.RearBumper, this.Parts("List_UpgradeRearBumper", "Ordinal", this.CarId));
            this.Set(Slot.SideSkirts, this.Parts("List_UpgradeSideSkirt", "Ordinal", this.CarId));
            this.Set(Slot.Hood, this.Parts("List_UpgradeHood", "Ordinal", this.CarId));
            this.Set(Slot.RearWing, this.Parts("List_UpgradeRearWing", "Ordinal", this.CarId));
            this.Set(Slot.Weight, this.Parts("List_UpgradeWeight", "Ordinal", this.CarId));

            List<Option> rims = new List<Option>();
            foreach (object[] row in this.db.Query("SELECT ID, 0, CASE WHEN ID = ? THEN 1 ELSE 0 END, MediaName FROM List_Wheels ORDER BY 3 DESC, MediaName COLLATE NOCASE", (long) Get(this.car, "StockWheelID")).Rows)
            {
                Option rim = Make(row, row[3] as string);
                rim.Name = (row[3] as string) ?? "";
                if (!rim.Stock)
                {
                    rim.Text = rim.Name;
                }
                rims.Add(rim);
            }
            this.Set(Slot.Rims, rims);
            // One row holds front and rear here; the window has a list for each.
            this.Set(Slot.FrontRimSize, this.Values("List_UpgradeRimSize", "FrontWheelDiameter", "Ordinal", this.CarId, "\""));
            this.Set(Slot.RearRimSize, this.Values("List_UpgradeRimSize", "RearWheelDiameter", "Ordinal", this.CarId, "\""));
            this.Set(Slot.FrontTireWidth, this.Values("List_UpgradeTireWidth", "FrontTireWidth", "Ordinal", this.CarId, " mm"));
            this.Set(Slot.RearTireWidth, this.Values("List_UpgradeTireWidth", "RearTireWidth", "Ordinal", this.CarId, " mm"));

            List<Option> compounds = new List<Option>();
            foreach (object[] row in this.db.Query("SELECT Id, Level, IsStock FROM List_UpgradeTireCompound WHERE Ordinal = ? ORDER BY IsStock DESC, Level", this.CarId).Rows)
            {
                compounds.Add(Make(row, "tire" + char.ToUpperInvariant(TireLetter((int) Number(row[1])))));
            }
            this.Set(Slot.TireCompound, compounds);

            List<Option> suspensions = new List<Option>();
            foreach (object[] row in this.db.Query("SELECT u.Id, u.Level, u.IsStock, f.DefRideHeight, r.DefRideHeight, f.StaticCamber, r.StaticCamber FROM List_UpgradeSpringDamper u"
                + " JOIN List_SpringDamperPhysics f ON f.SpringDamperPhysicsID = u.FrontSpringDamperPhysicsID"
                + " JOIN List_SpringDamperPhysics r ON r.SpringDamperPhysicsID = u.RearSpringDamperPhysicsID WHERE u.Ordinal = ? ORDER BY u.IsStock DESC, u.Level", this.CarId).Rows)
            {
                Option suspension = Make(row, string.Format(CultureInfo.InvariantCulture, "ride height {0:0} / {1:0} mm", Number(row[3]) * 1000, Number(row[4]) * 1000));
                suspension.Front = Number(row[3]);
                suspension.Rear = Number(row[4]);
                suspension.FrontCamber = Number(row[5]);
                suspension.RearCamber = Number(row[6]);
                suspensions.Add(suspension);
            }
            this.Set(Slot.Suspension, suspensions);
            this.brakes = this.Numbers("SELECT * FROM List_UpgradeBrakes WHERE Ordinal = ? ORDER BY IsStock DESC, Level LIMIT 1", this.CarId);
        }

        internal override void ReadColorStyles()
        {
            base.ReadColorStyles();
            foreach (object[] row in this.db.Query("SELECT Sequence, BaseTexture FROM Combo_Colors WHERE Ordinal = ?", this.CarId).Rows)
            {
                string file = ((row[1] as string) ?? "").Trim();
                if (file.Length > 0)
                {
                    this.BaseTextures[(int) Number(row[0])] = Path.ChangeExtension(file, ".xds");
                }
            }
        }

        // No body kit brings parts of its own here: every slot stands alone.
        public override void Choose(Slot slot, Option option)
        {
            this.Chosen[slot] = option;
        }

        public override bool Shows(string section)
        {
            bool shown = Always.Contains(section);
            foreach (Option option in this.Chosen.Values)
            {
                foreach (string name in Names((option != null) ? option.Parts : null))
                {
                    if (string.Equals(name, section, StringComparison.OrdinalIgnoreCase))
                    {
                        shown = true;
                    }
                    else if (name.Length > 1 && name[0] == '-' && string.Equals(name.Substring(1), section, StringComparison.OrdinalIgnoreCase))
                    {
                        return false;
                    }
                }
            }
            return shown || section.StartsWith("exhaust", StringComparison.OrdinalIgnoreCase);      // which ones: Exhausts
        }

        // As in FM4; without a bumperR* on show, the ones every car shows.
        public override HashSet<string> Exhausts(ICollection<string> sections)
        {
            return base.Exhausts(sections) ?? Always;
        }

        // The rim's norm offset counts with the car's own rim too, when the tyre's width is not the stock one (8234DDE0).
        public override Wheel[] Wheels()
        {
            Wheel[] wheels = base.Wheels();
            if (this.Pick(Slot.Rims) == null || this.Pick(Slot.Rims).Stock)
            {
                double own = this.NormOffset((long) Get(this.car, "StockWheelID"));
                foreach (Wheel wheel in wheels)
                {
                    double norm = own * ((Get(this.car, (wheel.Front ? "Front" : "Rear") + "TireWidthMM") * 0.001) - wheel.Width) * 0.5;
                    wheel.Centre.X += (float) (wheel.Right ? -norm : norm);
                }
            }
            return wheels;
        }

        // ---- brakes (821ECDF0) ----

        // Media\brakes\<size>_<part>.rmb.carbin. The size is the row's, never more than the rim's inches less four. Empty: none
        // (drums have no caliper).
        internal string BrakeFile(string kind, Wheel wheel)
        {
            string side = wheel.Front ? "Front" : "Rear";
            int size = (int) Math.Min(Get(this.brakes, side + "BrakeSize"), Math.Floor((wheel.RimDiameter / 0.0254) + 0.01) - 4);
            string part = this.db.Scalar("SELECT PartName FROM List_BrakeType WHERE BrakeTypeID = ?", (long) Get(this.brakes, side + "BrakeTypeID")) as string;
            if (string.IsNullOrEmpty(part) || size <= 0)
            {
                return "";
            }
            if (kind == "caliper")
            {
                if (string.Equals(part, "Drum", StringComparison.OrdinalIgnoreCase))
                {
                    return "";
                }
                part = "caliper_" + ((int) Get(this.brakes, side + "CaliperPistons")).ToString(CultureInfo.InvariantCulture);
            }
            return size.ToString(CultureInfo.InvariantCulture) + "_" + part + ".rmb.carbin";
        }

        internal float CaliperAngle(bool front)
        {
            return (float) Get(this.car, front ? "CaliperAngleFront" : "CaliperAngleRear");
        }

        // How far from the rim's middle the brake is drawn, metres towards the car (List_Wheels.BrakeDrawOffset, four rims have one).
        internal float BrakeInwards()
        {
            Option rim = this.Pick(Slot.Rims);
            return (rim == null) ? 0f : (float) -Number(this.db.Scalar("SELECT BrakeDrawOffset FROM List_Wheels WHERE ID = ?", rim.Id));
        }
    }

    internal sealed class GameCarFilesFm2 : GameCarFiles
    {
        // What 82565028 counts as the inside of the car (its two others, bumperFrame and wishbone, are not in the cabin).
        private static readonly string[] Cabin = new string[] { "interior", "seatL", "seatR", "steering_wheel", "cagerace" };

        // The pictures whose alpha is the opacity (the pixel shader's last line, every technique read): grilles, emblem, badge2 and
        // bumper_frame are solid here.
        private static readonly string[] Holes = new string[] { "badge", "wheel_emblem", "white_brake" };

        private GameCarFm2 car;
        private Vector3? paint;                  // the colour shown, linear
        private readonly Dictionary<string, Place> folders = new Dictionary<string, Place>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, List<GameViewForm.Part>> brakes = new Dictionary<string, List<GameViewForm.Part>>(StringComparer.OrdinalIgnoreCase);

        public GameCarFilesFm2(ForzaZip zip, string modelFolder, string media, string gameRoot)
            : base(ForzaGame.Motorsport2, zip, modelFolder, media, gameRoot)
        {
        }

        public override GameCar LoadCar(bool withInstalled, Action<string> progress, out string problem)
        {
            this.car = base.LoadCar(withInstalled, progress, out problem) as GameCarFm2;
            this.brakes.Clear();
            return this.car;
        }

        // ---- models ----

        internal override int FirstLod
        {
            get { return 1; }
        }

        internal override string CockpitFile
        {
            get { return ""; }
        }

        internal override bool InCockpit(string section)
        {
            return Array.Exists(Cabin, delegate(string name) { return string.Equals(name, section, StringComparison.OrdinalIgnoreCase); });
        }

        internal override List<GameViewForm.Part> ReadModel(string file, byte[] data, out GameViewForm.Column column)
        {
            Fm2CarbinModel model = new Fm2CarbinModel(data);
            column = new GameViewForm.Column();
            column.Pivot = Anchor(model, 0);
            column.Axis = Anchor(model, 1);
            float length = column.Axis.Length();
            if (column.Pivot == Vector3.Zero || !(length > 0.5f && length < 2f))
            {
                column = null;
            }
            else
            {
                column.Axis *= ((column.Axis.Z < 0) ? -1f : 1f) / length;
            }
            return Parts(model);
        }

        // The header's driver points: the steering wheel's pivot and axis come first, as in the later games.
        private static Vector3 Anchor(Fm2CarbinModel model, int index)
        {
            return new Vector3(Single(model.DriverAnchors, index * 16), Single(model.DriverAnchors, (index * 16) + 4), Single(model.DriverAnchors, (index * 16) + 8));
        }

        private static float Single(byte[] data, int at)
        {
            return BitConverter.ToSingle(new byte[] { data[at + 3], data[at + 2], data[at + 1], data[at] }, 0);
        }

        // Every mesh of an FM2 file (car, rim, brake) as triangles of its own vertices.
        private static List<GameViewForm.Part> Parts(Fm2CarbinModel model)
        {
            List<GameViewForm.Part> parts = new List<GameViewForm.Part>();
            foreach (Fm2CarbinModel.Part section in model.Parts)
            {
                if (Math.Abs(section.Bounds[0]) > 1000f || Math.Abs(section.Bounds[1]) > 1000f || Math.Abs(section.Bounds[2]) > 1000f)
                {
                    continue;       // an empty box (-1.7E38), all its vertices in one point: four cars have such a part
                }
                double[] positions = model.Positions(section);
                Fm2CarbinModel.VertexBuffer buffer = model.BufferOf(section);
                int count = positions.Length / 3;
                foreach (Fm2CarbinModel.Mesh mesh in section.Meshes)
                {
                    GameViewForm.Part part = new GameViewForm.Part();
                    part.Section = section.Name;
                    part.Material = mesh.MaterialName;
                    part.Technique = mesh.MaterialName;
                    part.Lod = (int) mesh.Lod;
                    int[] own = new int[count];      // vertex of the section -> vertex of the mesh + 1
                    List<int> used = new List<int>();
                    List<int> triangles = new List<int>();
                    foreach (int vertex in Triangles(mesh, count))
                    {
                        if (own[vertex] == 0)
                        {
                            used.Add(vertex);
                            own[vertex] = used.Count;
                        }
                        triangles.Add(own[vertex] - 1);
                    }
                    part.Indices = triangles.ToArray();
                    part.Vertices = new ForzaVertex[used.Count];
                    part.Baked = new Vector4[used.Count];
                    bool lit = false;
                    for (int i = 0; i < used.Count; i++)
                    {
                        int at = model.VertexOffset(section, used[i]), p = used[i] * 3;
                        part.Vertices[i].position = new Vector3((float) positions[p], (float) positions[p + 1], (float) positions[p + 2]);
                        // The viewer's UVs, as ForzaCarSection turns them: u = -value, v = 1 + value.
                        int uv = at + Fm2CarbinModel.VertexUv0;
                        part.Vertices[i].texture0 = new Vector2(-ForzaVertex.Fm2Uv(Word(buffer.Data, uv)), 1f + ForzaVertex.Fm2Uv(Word(buffer.Data, uv + 2)));
                        part.Vertices[i].texture1 = part.Vertices[i].texture0;
                        part.Vertices[i].normal = Normal(buffer.Data, at + Fm2CarbinModel.VertexNormal);
                        // The first 4 of the 16 baked values are FM4's SH0 (CarbinModelLighting).
                        float[] light = new float[4];
                        for (int k = 0; k < 4; k++)
                        {
                            light[k] = MathHelper.Clamp((short) Word(buffer.Data, at + Fm2CarbinModel.VertexLighting + (k * 2)) / 32767f * (float) CarbinModel.LightScale, -1f, 1f);
                            lit |= light[k] != 0f;
                        }
                        part.Baked[i] = new Vector4(light[0], -light[3], -light[1], light[2]);
                    }
                    if (!lit)
                    {
                        part.Baked = null;      // glass and interiors carry none
                    }
                    parts.Add(part);
                }
            }
            return parts;
        }

        private static IEnumerable<int> Triangles(Fm2CarbinModel.Mesh mesh, int count)
        {
            List<int> indices = mesh.Indices;
            int limit = Math.Min(count, (mesh.IndexSize == 2) ? 0xFFFF : 0xFFFFFF);     // the last value starts a new strip
            int start = 0;
            for (int i = 0; i < indices.Count; i++)
            {
                int c = indices[i];
                if (c < 0 || c >= limit)
                {
                    start = i + 1;
                    continue;
                }
                int along = i - start;
                if (along < 2 || (mesh.Primitive == 4 && along % 3 != 2))
                {
                    continue;
                }
                int a = indices[i - 2], b = indices[i - 1];
                if (a == b || b == c || a == c)
                {
                    continue;
                }
                bool turned = mesh.Primitive != 4 && (along & 1) == 1;
                yield return turned ? b : a;
                yield return turned ? a : b;
                yield return c;
            }
        }

        private static ushort Word(byte[] data, int at)
        {
            return (ushort) ((data[at] << 8) | data[at + 1]);
        }

        // 11 / 11 / 10 signed bits, x low.
        private static Vector3 Normal(byte[] data, int at)
        {
            int bits = (data[at] << 24) | (data[at + 1] << 16) | (data[at + 2] << 8) | data[at + 3];
            Vector3 normal = new Vector3(((bits << 21) >> 21) / 1023f, ((bits << 10) >> 21) / 1023f, (bits >> 22) / 511f);
            return (normal.LengthSquared() > 0.0001f) ? Vector3.Normalize(normal) : Vector3.Up;
        }

        private static double Radius(Vector3 p)
        {
            return Math.Sqrt((p.Y * p.Y) + (p.Z * p.Z));
        }

        // 82561F58 measures LOD 1: the mesh "tire" gives width and diameter, "rim", "inner_rim" and "chrome_rim" the rim's.
        internal override GameWheelModel ReadWheel(string name, byte[] data)
        {
            List<GameWheelModel.Mesh> meshes = new List<GameWheelModel.Mesh>();
            double left = double.MaxValue, right = double.MinValue, tire = 0, rim = 0;
            foreach (GameViewForm.Part part in Parts(new Fm2CarbinModel(data)))
            {
                GameWheelModel.Mesh mesh = new GameWheelModel.Mesh();
                mesh.Material = part.Material;
                mesh.Lod = part.Lod;
                mesh.Indices = part.Indices;
                mesh.Vertices = part.Vertices;
                mesh.Baked = part.Baked;
                mesh.Base = Array.ConvertAll<ForzaVertex, Vector3>(part.Vertices, delegate(ForzaVertex vertex) { return vertex.position; });
                meshes.Add(mesh);
                string material = part.Material.ToLowerInvariant();
                bool rubber = material == "tire";
                if (mesh.Lod != 1 || (!rubber && material != "rim" && material != "inner_rim" && material != "chrome_rim"))
                {
                    continue;
                }
                foreach (Vector3 p in mesh.Base)
                {
                    if (rubber)
                    {
                        left = Math.Min(left, p.X);
                        right = Math.Max(right, p.X);
                        tire = Math.Max(tire, Radius(p));
                    }
                    else
                    {
                        rim = Math.Max(rim, Radius(p));
                    }
                }
            }
            return new GameWheelModel(meshes, (right > left) ? right - left : 0, tire, rim);
        }

        // The generic brakes, around the hub. The caliper's model is at the top of a left wheel: it goes round the axle by the car's
        // angle, and is mirrored for the right side (8251A510).
        internal override List<GameViewForm.Part> BrakeModel(string kind, GameCar.Wheel wheel)
        {
            List<GameViewForm.Part> placed = new List<GameViewForm.Part>(), parts;
            string file = (this.car != null) ? this.car.BrakeFile(kind, wheel) : "";
            if (file.Length == 0)
            {
                return placed;
            }
            if (!this.brakes.TryGetValue(file, out parts))
            {
                Place place = this.Folder("brakes");
                ForzaZip.Entry entry = (place != null) ? place.Find(file) : null;
                parts = (entry != null) ? Parts(new Fm2CarbinModel(place.Archive.Read(entry))) : new List<GameViewForm.Part>();     // some sizes have no file: the game shows none either
                this.brakes[file] = parts;
            }
            int lod = int.MaxValue;
            foreach (GameViewForm.Part part in parts)
            {
                lod = Math.Min(lod, part.Lod);
            }
            Matrix turn = ((kind == "caliper") ? Matrix.CreateRotationX(-this.car.CaliperAngle(wheel.Front)) : Matrix.Identity)
                * Matrix.CreateTranslation(this.car.BrakeInwards(), 0f, 0f) * Matrix.CreateScale(wheel.Right ? -1f : 1f, 1f, 1f);
            foreach (GameViewForm.Part part in parts)
            {
                if (part.Lod != lod)
                {
                    continue;
                }
                GameViewForm.Part one = new GameViewForm.Part();
                one.Section = part.Section;
                one.Material = part.Material;
                one.Technique = part.Technique;
                one.Lod = part.Lod;
                one.Indices = (int[]) part.Indices.Clone();
                one.Vertices = (ForzaVertex[]) part.Vertices.Clone();
                one.Baked = null;       // baked around a model that is not turned
                float small = 1f;
                if (part.Material.Equals("hub", StringComparison.OrdinalIgnoreCase))
                {
                    // The hub is one disc for every car (radius 0.289): kept inside the rim that hides it. Assumed, not read.
                    double radius = 0.01;
                    foreach (ForzaVertex vertex in part.Vertices)
                    {
                        radius = Math.Max(radius, Radius(vertex.position));
                    }
                    small = (float) Math.Min(1.0, wheel.RimDiameter * 0.5 / radius);
                }
                for (int i = 0; i < one.Vertices.Length; i++)
                {
                    Vector3 p = one.Vertices[i].position;
                    one.Vertices[i].position = Vector3.Transform(new Vector3(p.X, p.Y * small, p.Z * small), turn);
                    one.Vertices[i].normal = Vector3.TransformNormal(one.Vertices[i].normal, turn);
                }
                for (int i = 0; wheel.Right && i + 2 < one.Indices.Length; i += 3)
                {
                    int swap = one.Indices[i];
                    one.Indices[i] = one.Indices[i + 1];
                    one.Indices[i + 1] = swap;
                }
                placed.Add(one);
            }
            return placed;
        }

        // ---- pictures ----

        // A folder of the game's Media: FM2 has no Shared.zip, the shared files lie in cars\Shared and cars\ShaderSettings.
        private Place Folder(string name)
        {
            Place place;
            if (!this.folders.TryGetValue(name, out place))
            {
                string path = (this.GameRoot == null) ? null : Path.Combine(Path.Combine(this.GameRoot, "Media"), name);
                if (path != null && Directory.Exists(path))
                {
                    place = new Place();
                    place.Archive = ForzaZip.OpenFolder(path);
                    place.Text = name;
                }
                this.folders[name] = place;
            }
            return place;
        }

        internal override Place Shared()
        {
            return this.Folder("cars\\Shared");
        }

        // nodamage.xds, or the picture Combo_Colors gives the colour shown.
        internal override GamePicture Picture(Place place, string file)
        {
            string own;
            if (place == this.Car && this.car != null && string.Equals(file, "nodamage.xds", StringComparison.OrdinalIgnoreCase) && this.car.BaseTextures.TryGetValue(this.colour, out own))
            {
                return base.Picture(place, own) ?? base.Picture(place, file);
            }
            return base.Picture(place, file);
        }

        // ---- materials ----

        // The paint is worked out here, from the car's colour and the numbers: another colour is another material.
        internal override bool SetColour(int sequence, bool isMetallic)
        {
            Vector3? before = this.paint;
            this.paint = null;
            for (int i = 0; this.car != null && i < this.car.ColorStyles.Count && i < this.car.Colors.Count; i++)
            {
                if (this.car.ColorStyles[i].Key == sequence)
                {
                    this.paint = Linear(this.car.Colors[i].Value);
                }
            }
            bool other = sequence != this.colour;
            return base.SetColour(sequence, isMetallic) || other || this.paint != before;
        }

        private static Vector3 Linear(System.Drawing.Color c)
        {
            return new Vector3((float) Math.Pow(c.R / 255.0, 2.2), (float) Math.Pow(c.G / 255.0, 2.2), (float) Math.Pow(c.B / 255.0, 2.2));
        }

        // 8224DC58: ShaderSettings\Normal.xml, Metallic.xml, the car's ShaderSettings.xml, ColorShaderSettings<colour>.xml.
        internal override Numbers CarNumbers()
        {
            if (this.carNumbers == null)
            {
                Place settings = this.Folder("cars\\ShaderSettings");
                this.carNumbers = new Numbers();
                this.carNumbers.Lay(this.SettingsFile(settings, "Normal.xml"));
                if (this.metallic)
                {
                    this.carNumbers.Lay(this.SettingsFile(settings, "Metallic.xml"));
                }
                this.carNumbers.Lay(this.SettingsFile(this.Car, "ShaderSettings.xml"));
                this.carNumbers.Lay(this.ColourFile(this.colour));
            }
            return this.carNumbers;
        }

        private string Technique(string name)
        {
            return ShaderTextures.ForRace(this.GameRoot).TechniqueOf(name, ShaderTextures.Kind.Main);
        }

        // The effect's `missing` technique, for a name it does not have: PaintScale 0, black.
        private static GameMaterial Missing()
        {
            GameMaterial black = new GameMaterial();
            black.PlainColour = true;
            black.Tint = new Vector3(0.004f);
            return black;
        }

        internal override GameMaterial Material(string material, ShaderTextures.Kind kind, System.Drawing.Color? caliperTint)
        {
            string name = (material ?? "").ToLowerInvariant(), technique = this.Technique(name);
            if (technique == null)
            {
                return Missing();
            }
            GameMaterial result = this.Look(technique, this.CarNumbers().Of(technique, null));
            if (!result.PlainColour && result.Colour == null)
            {
                result.Colour = this.CarTexture(name, ShaderTextures.Kind.Main);
            }
            if (caliperTint.HasValue && technique == "caliper")
            {
                result.Tinted = true;
                result.Second = Linear(caliperTint.Value);
            }
            Solid(result);
            this.SetLamp(result, name, technique, kind);
            return result;
        }

        internal override GameMaterial RimMaterial(Place rim, string rimName, string material, int lod, char tire)
        {
            string name = (material ?? "").ToLowerInvariant(), technique = this.Technique(name);
            if (technique == null)
            {
                return Missing();
            }
            if (technique == "tire")
            {
                GameMaterial rubber = this.Rubber();
                rubber.Colour = this.TirePicture(tire);
                return rubber;
            }
            Numbers numbers;
            if (!this.rimNumbers.TryGetValue(rimName, out numbers))
            {
                Place settings = this.Folder("cars\\ShaderSettings");
                numbers = new Numbers();
                numbers.Lay(this.SettingsFile(settings, "Normal.xml"));
                numbers.Lay(this.SettingsFile(settings, "Tire/Normal.xml"));
                numbers.Lay(this.SettingsFile(rim, "ShaderSettings.xml"));
                this.rimNumbers[rimName] = numbers;
            }
            GameMaterial result = this.Look(technique, numbers.Of(technique, null));
            if (!result.PlainColour && result.Colour == null)
            {
                bool own = ShaderTextures.ForRace(this.GameRoot).SamplersOf(technique).Contains("baseSampler");
                result.Colour = own ? this.Picture(rim, "wheel.xds") : this.CarTexture(name, ShaderTextures.Kind.Main);
            }
            if (technique == "rim" || technique == "inner_rim")
            {
                // Painted alloy, the same look as FM4's rims.
                result.Painted = false;
                result.OwnPaint = null;
                result.Metal = 0.75f;
                result.Rough = 0.38f;
                result.Coat = 0.5f;
                result.CoatBase = 0.04f;
            }
            Solid(result);
            return result;
        }

        // FM2's pixel shaders in this renderer's terms. FresnelMin / FresnelMax are what a surface mirrors seen straight on and at a
        // glancing angle. Where a technique has PaintColor, the picture's alpha is the mask between it (times PaintScale) and the
        // picture; only body and body_2 get the car's colour (825601A0).
        private GameMaterial Look(string technique, Values v)
        {
            GameMaterial m = new GameMaterial();
            float highest = MathHelper.Clamp(v.Get("FresnelMax", 0f), 0f, 1f);
            m.Coat = highest;
            m.CoatBase = (highest > 0f) ? MathHelper.Clamp(v.Get("FresnelMin", 0f) / highest, 0.01f, 1f) : 0.04f;
            float power = v.Get("SpecularPower", 20f), amount = v.Get("SpecularAmount", 0f) * Vector3.Dot(Three(v.Tone("SpecularColor", Vector4.One)), new Vector3(0.3f, 0.6f, 0.1f));
            m.Rough = MathHelper.Clamp((float) Math.Pow(2.0 / (Math.Max(1f, power) + 2.0), 0.25), 0.42f, 0.92f);
            m.Shine = MathHelper.Clamp(0.02f + (0.03f * amount), 0.02f, 0.06f);
            m.UvScale = v.Get("GrilleScale", 1f);
            if (Array.IndexOf(Holes, technique) >= 0)
            {
                m.Blended = m.Cutout = m.AlphaIsOpacity = true;
                return m;
            }
            if (Fm2CarbinModel.IsSeeThrough(technique))
            {
                Vector4 glass = v.Tone("GlassColor", new Vector4(0.1f, 0.1f, 0.1f, 0.2f));
                m.Blended = true;
                m.Rough = 0.2f;
                m.MaxOpacity = v.Get("GlassMaxOpacity", 1f);
                m.Opacity = MathHelper.Clamp(glass.W, 0f, 1f);
                if (technique.StartsWith("detail_glass", StringComparison.Ordinal) || technique == "red_glass")
                {
                    // A lit sheet over the lamp: GlassColor times the lamp's picture (detail_glass_* alone), as opaque as GlassColor says.
                    m.Colour = this.Sheet((technique == "red_glass") ? null : this.Picture(this.Car, "Lights.xds"), glass.W);
                    m.Tint = Three(glass);
                    m.AlphaIsOpacity = true;
                    return m;
                }
                m.PlainColour = true;
                m.Tint = Three(glass);
                return m;
            }
            switch (technique)
            {
                case "black":
                    m.PlainColour = true;
                    m.Tint = new Vector3(0.006f);
                    m.Rough = 0.85f;
                    return m;
                case "black_glass":
                    m.PlainColour = true;
                    m.Tint = new Vector3(0.004f);
                    return m;
                case "chrome":
                case "chrome_2":
                case "chrome_rim":
                case "badge_chrome":
                    m.PlainColour = true;
                    m.Tint = new Vector3(0.78f);
                    m.Metal = 1f;
                    m.Rough = 0.07f;
                    return m;
                case "carbon_fiber":
                    m.PlainColour = true;
                    m.Normal = this.Picture(this.Shared(), "carbonFiberNormal.xds");
                    m.NormalScale = m.UvScale = v.Get("CarbonFiberScale", 250f);
                    m.Tint = Three(v.Tone("CarbonFiberDiffuseColor", new Vector4(0.01f, 0.01f, 0.01f, 0f)));
                    m.Shine = 0.06f;
                    m.Rough = 0.42f;
                    m.Coat = 1f;
                    m.CoatBase = 0.04f;
                    return m;
                case "textured_reflector":
                case "reflector":
                    m.Metal = 0.7f;
                    m.Rough = 0.3f;
                    m.Tint = new Vector3(1.4f);
                    m.Coat = Math.Min(m.Coat, 0.4f);
                    return m;
                case "tail_light":
                case "tail_light_on":
                case "reverse_light":
                case "head_light":
                case "head_light2":
                    m.Rough = 0.3f;
                    m.Glow = 0.06f;
                    m.Coat = Math.Min(m.Coat, 0.6f);
                    m.CoatBase = Math.Max(m.CoatBase, 0.04f);
                    return m;
                case "caliper":
                case "rotor":
                case "hub":
                    m.Colour = this.Picture(this.Shared(), "rotor0.xds");       // 821ECDF0
                    m.Tint = new Vector3(v.Get("PaintScale", 0.5f));
                    m.Metal = (technique == "rotor") ? 0.35f : 0f;
                    return m;
            }
            if (v.Set != null && v.Set.ContainsKey("PaintColor"))
            {
                bool body = technique == "body" || technique == "body_2";
                Vector3? own = body ? this.paint : Three(v.Tone("PaintColor", new Vector4(0f, 0f, 0f, 1f)));
                m.Painted = true;
                if (own.HasValue)
                {
                    m.OwnPaint = own.Value * MathHelper.Clamp(v.Get("PaintScale", 1f), 0f, 4f) * Saturation(own.Value, v);
                }
                Tones(m, v);
                if (body)
                {
                    m.Rough = 0.55f;
                    m.Flakes = new Vector4(v.Get("SpecularAmount2", 0f), Math.Max(1f, v.Get("SpecularPower2", 4f)), 0f, 1f);
                }
            }
            if (technique == "interior")
            {
                // FinalScale (0.2) dims the whole cabin: four times that here, or nothing is seen of it. This viewer's choice, not the game's.
                m.Tint = Three(v.Tone("FinalScale", new Vector4(0.2f, 0.2f, 0.2f, 0f))) * 4f;
                m.Coat = 0f;
            }
            return m;
        }

        // The paint shaders dim a strong colour more than a grey one: ColorClamp for greys down to ColorScale for a pure primary
        // (by the largest less the middle component).
        private static float Saturation(Vector3 c, Values v)
        {
            if (!v.Set.ContainsKey("ColorScale"))
            {
                return 1f;
            }
            float max = Math.Max(c.X, Math.Max(c.Y, c.Z)), min = Math.Min(c.X, Math.Min(c.Y, c.Z)), middle = c.X + c.Y + c.Z - max - min;
            float grey = v.Get("ColorClamp", 0.9f);
            return grey + ((v.Get("ColorScale", 0.6f) - grey) * (max - middle));
        }

        // The picture (none: white) with one opacity all over, kept with the others.
        private GamePicture Sheet(GamePicture picture, float opacity)
        {
            int alpha = (int) Math.Round(MathHelper.Clamp(opacity, 0f, 1f) * 255);
            string key = "sheet|" + ((picture != null) ? "lights|" : "") + alpha.ToString(CultureInfo.InvariantCulture);
            GamePicture sheet;
            if (!this.bitmaps.TryGetValue(key, out sheet))
            {
                if (picture != null)
                {
                    sheet = new GamePicture(picture.File, alpha / 255f);
                }
                else
                {
                    Bitmap white = new Bitmap(1, 1, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                    white.SetPixel(0, 0, System.Drawing.Color.FromArgb(alpha, 255, 255, 255));
                    sheet = new GamePicture(white);
                }
                this.bitmaps[key] = sheet;
            }
            return sheet;
        }

        // tail_light's pixel shader adds brakeReverseAmount x the lamp's picture x BrakeColor; white_brake has WhiteBrakeColor,
        // reverse_light ReverseLightColor. The cars' own ShaderSettings.xml set them (0.6 to 20).
        internal override void SetLamp(GameMaterial result, string material, string technique, ShaderTextures.Kind kind)
        {
            string number = (technique == "tail_light" || technique == "tail_light_on") ? "BrakeColor"
                : (technique == "white_brake") ? "WhiteBrakeColor" : (technique == "reverse_light") ? "ReverseLightColor" : null;
            if (number != null)
            {
                result.Lamp = (technique == "reverse_light") ? GameLamp.Reverse : GameLamp.Brake;
                result.LampColour = Three(this.CarNumbers().Of(technique, null).Tone(number, new Vector4(4.5f, 0.25f, 0.25f, 1f)));
            }
        }
    }
}
