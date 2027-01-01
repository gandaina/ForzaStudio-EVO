namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;

    // DIRECT PORTS: Forza Motorsport 2 -> Forza Motorsport 3 without the FM4 form (user rule 2026-12-10: no port goes through FM4,
    // the source's own values are kept; docs/DIRECT_PORTS.md, prototype E:\DEV\fm4dev\DirectPorts\fm2tofm3, 2026-12-12).
    // Until now an FM2 car reached FM3 through CarPortViaFm4: Fm2Source laid it out on an FM4 donor (database copy of FM4's,
    // FM4 donor's carattribs / brakes / physics / shadersettings, the model imported as OBJ onto the FM4 donor's .carbin), CarPort
    // made the FM4 car, then this class made the FM3 car of it. Here every step reads FM2 and writes FM3:
    //  - database  FM3's database with the FM3 donor's row renamed to the car (FM3's form), then the FM2 car's own values put on it
    //              by the same mappings the FM4 port uses (Fm2CarData / Fm2CarUpgrades / Fm2CarPowertrain write by column name: FM3's
    //              car tables are FM4's), then what FM3 does not take from FM2 (Motorsport2Data, Motorsport2Constants);
    //  - torque    FM2's List_TorqueCurve has FM3's layout (TorqueCurveID EngineID TorqueScale NumTorqueValues v0..v150) and FM2's
    //              camshaft keeps a zero-throttle curve as FM3's does: both curves are FM2's own (the chain rebuilt the zero curve
    //              from an FM3 curve's shape and FM4's scale);
    //  - handling  FM3's own class (Fm3Perf) and FM2 -> FM3 suspension ratios per FM3 class (fit below); FM3's game constants
    //              (steering speeds, assists, ABS, bump stops) where FM2 has a constant of its own;
    //  - car zip   BuildMotorsport2CarZip (models: CarbinModelFm2ToMotorsport3.cs).
    public partial class CarPortToFm3
    {
        private SqliteDatabase motorsport2Db;   // the FM2 game's database (read only)

        private bool IsMotorsport2Source
        {
            get { return this.sourceGame == ForzaGame.Motorsport2; }
        }

        private string Motorsport2DbPath
        {
            get { return Path.Combine(Path.Combine(Path.Combine(this.SourceRoot, "Media"), "DB"), "gamedb.slt"); }
        }

        // The source database of an FM2 car: a copy of FM3's (with the template package's rows when the donor is a package car), the
        // FM3 donor's Data_Car row renamed to the car with FM2's name strings, year and picture. Every other figure is still the
        // FM3 donor's until Motorsport2Data puts the FM2 values on it (after the renumbering).
        private SqliteDatabase Motorsport2SourceDatabase()
        {
            this.motorsport2Db = SqliteDatabase.FromBytes(File.ReadAllBytes(this.Motorsport2DbPath));
            SqliteDatabase.Result row = this.motorsport2Db.Query("SELECT Id, DisplayName, ModelShort, Year, Thumbnail FROM Data_Car WHERE MediaName = ? COLLATE NOCASE", this.MediaName);
            if (row.Rows.Count == 0)
            {
                throw new InvalidOperationException("The FM2 database has no car " + this.MediaName + ".");
            }
            object[] fm2 = row.Rows[0];
            SqliteDatabase db = SqliteDatabase.FromBytes(this.donorDb.ToBytes());
            long donor = Convert.ToInt64(db.Scalar("SELECT Id FROM Data_Car WHERE MediaName = ? COLLATE NOCASE", this.DonorMediaName), CultureInfo.InvariantCulture);
            db.Execute("DELETE FROM Data_Car WHERE MediaName = ? COLLATE NOCASE AND Id <> ?", this.carName, donor);
            db.Execute("UPDATE Data_Car SET MediaName = ?, DisplayName = ?, ModelShort = ?, Year = ?, Thumbnail = ? WHERE Id = ?", this.carName, fm2[1], fm2[2], fm2[3], fm2[4], donor);
            this.Line("FM2 source: FM3's database, the donor {0}'s row (id {1}) renamed to {2} ({3} / {4}, {5}; FM2 id {6})", this.DonorMediaName, donor, this.carName, fm2[1], fm2[2], fm2[3], fm2[0]);
            return db;
        }

        // The FM2 car's own values on its rows (the source copy, renumbered to carId): Data_Car, the upgrade tables, the drivetrain and
        // the engine, as the FM4 port writes them (those classes write by the target's column names and FM3's car tables are FM4's),
        // then the FM3 specifics: FM2's zero-throttle curves (FM3 keeps the curve, FM4 only its scale), the stock wheel.
        private void Motorsport2Data()
        {
            this.Line("FM2 data from {0}:", this.Motorsport2DbPath);
            foreach (string line in Fm2CarData.Apply(this.source, this.motorsport2Db, this.MediaName, null, this.carName))
            {
                this.Line("  {0}", line);
            }
            foreach (string line in Fm2CarUpgrades.Apply(this.source, this.motorsport2Db, this.MediaName, this.carName))
            {
                this.Line("  {0}", line);
            }
            foreach (string line in Fm2CarPowertrain.Apply(this.source, this.motorsport2Db, this.MediaName, this.carName))
            {
                this.Line("  {0}", line);
            }
            this.Motorsport2ZeroThrottleCurves();
            this.Motorsport2StockWheel();
        }

        // CarPartPositions and CameraOverrides of an FM2 car, from FM2's own data (the copied rows are the FM3 donor's). Measured on the
        // 242 cars both games share (harness probe "wx" / "cam", FM3's own rows = truth):
        //   wheels 5-8  z = +-ModelWheelbase / 2 - BottomCenterWheelbasePosz (FM2 Data_Car): exact (p90 error 0.0001 m);
        //               x = ModelFront/RearTrackOuter / 2 - tyre width / 2000: p10..p90 error -0.019..+0.020 m (front), -0.028..+0.017 (rear);
        //               y = tyre radius - ride height: Fm2CarData.WheelHeights (Integra 0.124103 vs FM3's 0.124093);
        //   part 4      = FM2's steering wheel anchor (driver point 0, model Z backward -> DB Z forward): p10..p90 x -0.003..0.002,
        //               y -0.02..0.025, z -0.012..0.07 m;
        //   cockpit eye part 4 + offset - wheel anchor: median (0.001, 0.262, -0.501), p10..p90 y 0.203..0.317, z -0.628..-0.386;
        //   hood        FM3 hood height = wheel anchor y - 0.158 (p10..p90 -0.223..-0.078), hood Z = wheel anchor z - 0.027 (-0.308..0.181);
        //               FM2's own CamHood columns are worse (+0.295 / +0.102 median, z spread 0.6 m);
        //   follow / bumper / pitch: FM2 Data_Car Cam* = FM3 CameraOverrides on 162-242 of 242 cars: copied;
        //   lights 0-3  FM2 has none: the FM4 313-car body box rule HorizonTrafficCameras uses, on the FM2 body part's bounds (FM3 = FM2's).
        private void Motorsport2Positions()
        {
            object[] row = this.motorsport2Db.Query("SELECT ModelWheelbase, ModelFrontTrackOuter, ModelRearTrackOuter, BottomCenterWheelbasePosz FROM Data_Car WHERE MediaName = ? COLLATE NOCASE", this.MediaName).Rows[0];
            object[] tyres = this.target.Query("SELECT FrontTireWidthMM, RearTireWidthMM FROM Data_Car WHERE Id = ?", this.carId).Rows[0];
            double wheelbase = ToDouble(row[0]), front = ToDouble(row[1]), rear = ToDouble(row[2]), centre = ToDouble(row[3]);
            float fx = (float) ((front / 2) - (ToDouble(tyres[0]) / 2000)), rx = (float) ((rear / 2) - (ToDouble(tyres[1]) / 2000));
            float fz = (float) ((wheelbase / 2) - centre), rz = (float) ((-wheelbase / 2) - centre);
            float[] y = new float[9];
            foreach (object[] part in this.target.Query("SELECT PartId, PartPosY FROM CarPartPositions WHERE Ordinal = ? AND PartId BETWEEN 5 AND 8", this.carId).Rows)
            {
                y[Convert.ToInt32(part[0], CultureInfo.InvariantCulture)] = (float) ToDouble(part[1]);
            }
            this.SetPart(5, -fx, y[5], fz, "front wheel L, FM2 track and wheelbase");
            this.SetPart(6, fx, y[6], fz, "front wheel R");
            this.SetPart(7, rx, y[7], rz, "rear wheel R");
            this.SetPart(8, -rx, y[8], rz, "rear wheel L");
            string path = this.FindSourceMedia("cars", this.MediaName);
            Fm2CarbinModel model = null;
            if (path != null)
            {
                ForzaZip zip = new ForzaZip(path);
                ForzaZip.Entry entry = zip.Find(this.MediaName.ToLowerInvariant() + ".carbin");
                model = (entry == null) ? null : new Fm2CarbinModel(zip.Read(entry));
            }
            if (model == null)
            {
                this.Line("  WARNING FM2 positions: no FM2 model read, parts 0-4 and the cockpit / hood cameras stay the FM3 donor's");
                return;
            }
            foreach (Fm2CarbinModel.Part part in model.Parts)
            {
                if (string.Equals(part.Name, "body", StringComparison.OrdinalIgnoreCase))
                {
                    float[] b = part.Bounds;
                    float maxX = Math.Max(Math.Abs(b[0] + b[3]), Math.Abs(b[0] + b[6]));
                    float minY = b[1] + b[4];
                    float nose = -(b[2] + b[5]), tail = -(b[2] + b[8]);   // model Z backward
                    float x = 0.675f * maxX;
                    this.SetPart(0, -x, minY + 0.489f, nose - 0.216f, "front light L, body box rule");
                    this.SetPart(1, x, minY + 0.489f, nose - 0.216f, "front light R");
                    this.SetPart(2, -x, minY + 0.635f, tail + 0.143f, "rear light L");
                    this.SetPart(3, x, minY + 0.635f, tail + 0.143f, "rear light R");
                }
            }
            byte[] a = model.DriverAnchors;
            float wx = ReadFloatBigEndian(a, 0), wy = ReadFloatBigEndian(a, 4), wz = -ReadFloatBigEndian(a, 8);
            if (wx == 0 && wy == 0 && wz == 0)
            {
                this.Line("  WARNING FM2 positions: the FM2 model has no steering wheel anchor, part 4 and the cockpit / hood cameras stay the FM3 donor's");
                return;
            }
            this.SetPart(4, wx, wy, wz, "the FM2 steering wheel anchor");
            List<string> sets = new List<string>();
            List<object> values = new List<object>();
            foreach (string column in new string[] { "CamFollowLowHeightOffset", "CamFollowLowRadiusOffset", "CamFollowLowTargetYOffset", "CamFollowHighHeightOffset",
                "CamFollowHighRadiusOffset", "CamFollowHighTargetYOffset", "CamBumperHighHeightOffset", "CamBumperHighZOffset", "CamBumperLowHeightOffset",
                "CamBumperLowZOffset", "CamHoodPitchOffset" })
            {
                sets.Add(column + " = ?");
                values.Add(this.motorsport2Db.Scalar("SELECT " + column + " FROM Data_Car WHERE MediaName = ? COLLATE NOCASE", this.MediaName));
            }
            double hoodHeight = Math.Round(wy - 0.158, 4), hoodZ = Math.Round(wz - 0.027, 4);
            sets.Add("CamHoodHeightOffset = ?");
            values.Add(hoodHeight);
            sets.Add("CamHoodZOffset = ?");
            values.Add(hoodZ);
            sets.Add("CamCockpitOffsetX = 0");
            sets.Add("CamCockpitOffsetY = 0.262");
            sets.Add("CamCockpitOffsetZ = -0.501");
            values.Add(this.carId);
            this.target.Execute("UPDATE CameraOverrides SET " + string.Join(", ", sets.ToArray()) + " WHERE CarId = ?", values.ToArray());
            this.Line("  cameras: FM2's follow / bumper / hood pitch; hood {0}, {1} and cockpit eye (0, 0.262, -0.501) from the FM2 steering wheel anchor (FM3 medians)", hoodHeight, hoodZ);
        }

        // ArcadeCarList Level (0 = open, 99 = locked) follows the window's arcade choice, never the donor's (the rule CarPort.Database
        // applies on the FM4 stage, which the chain carried to FM3: the FM3 Integra Mugen 02 donor has 99, as 35 of FM3's 215 rows).
        private void Motorsport2ArcadeLevel()
        {
            if (!this.Arcade || this.target.Scalar("SELECT name FROM sqlite_master WHERE type = 'table' AND name = 'ArcadeCarList'") == null)
            {
                return;
            }
            object level = this.target.Scalar("SELECT Level FROM ArcadeCarList WHERE CarId = ?", this.carId);
            if (level == null)
            {
                this.target.Execute("INSERT INTO ArcadeCarList (CarId, Level) VALUES (?, 0)", this.carId);
                this.Line("ArcadeCarList {0}: + Level 0 (open in arcade, the window's choice; the donor has no row)", this.carId);
            }
            else if (Convert.ToInt64(level, CultureInfo.InvariantCulture) != 0)
            {
                this.target.Execute("UPDATE ArcadeCarList SET Level = 0 WHERE CarId = ?", this.carId);
                this.Line("ArcadeCarList {0}: Level {1} -> 0 (open in arcade, the window's choice)", this.carId, level);
            }
        }

        // An FM2 engine swap (a non-stock List_UpgradeEngine row: Fm2CarUpgrades writes FM2's engine ids). FM2 and FM3 share most engine
        // ids, not all (harness probe "eng", the 319 engine ids of FM2's List_UpgradeEngine: 250 name the same engine in FM3, 19 another
        // one: 7 FER_355GTS_94 -> FER_355Berlinetta_94, 16 POR_996GT3_03 -> POR_996GT3_04..., 50 are not in FM3). Matched by FM2's
        // engine name: the FM3 engine of that name, else (returns false) the existing rule takes over (the donor's engine; OPEN: FM2's swap
        // engine rows are not written, Fm2CarPowertrain writes the stock engine only). The stock engine (renumbered) is not FM2's id.
        private bool Motorsport2SwapEngine(long engine, object present)
        {
            object stock = this.target.Scalar("SELECT IsStock FROM List_UpgradeEngine WHERE Ordinal = ? AND EngineID = ? LIMIT 1", this.carId, engine);
            if (stock == null || Convert.ToInt64(stock, CultureInfo.InvariantCulture) != 0)
            {
                return false;
            }
            string fm2 = this.motorsport2Db.Scalar("SELECT MediaName FROM Data_Engine WHERE EngineID = ?", engine) as string;
            if (fm2 == null)
            {
                return false;
            }
            if (present is string && string.Equals((string) present, fm2, StringComparison.OrdinalIgnoreCase))
            {
                this.Line("  engine {0} ({1}): FM2 swap, FM3's own engine of that id and name", engine, fm2);
                return true;
            }
            object same = this.target.Scalar("SELECT EngineID FROM Data_Engine WHERE MediaName = ? COLLATE NOCASE ORDER BY EngineID LIMIT 1", fm2);
            if (same != null)
            {
                this.target.Execute("UPDATE List_UpgradeEngine SET EngineID = ? WHERE Ordinal = ? AND EngineID = ?", same, this.carId, engine);
                this.Line("  engine {0} ({1}): FM2 swap, FM3 has it as engine {2} (FM3's id {0} is {3})", engine, fm2, same, present ?? "free");
                return true;
            }
            this.Line("  WARNING engine {0} ({1}): FM2 swap engine FM3 does not have{2}", engine, fm2, (present != null) ? " (FM3's id " + engine + " is " + present + ")" : "");
            if (present != null)
            {
                // the id names another FM3 engine: never that one; the donor's engine as the rule below does for a missing engine
                object replacement = this.donorDb.Scalar("SELECT EngineID FROM List_UpgradeEngine WHERE Ordinal = ? AND IsStock = 1 LIMIT 1", this.donorId);
                if (replacement != null)
                {
                    this.target.Execute("UPDATE List_UpgradeEngine SET EngineID = ? WHERE Ordinal = ? AND EngineID = ?", replacement, this.carId, engine);
                    this.Line("    the FM3 donor's stock engine {0} used in its place", replacement);
                    return true;
                }
            }
            return false;
        }

        private static double ToDouble(object value)
        {
            return (value == null || value is DBNull) ? 0.0 : Convert.ToDouble(value, CultureInfo.InvariantCulture);
        }

        private static float ReadFloatBigEndian(byte[] data, int offset)
        {
            return BitConverter.ToSingle(new byte[] { data[offset + 3], data[offset + 2], data[offset + 1], data[offset] }, 0);
        }

        // Fm2CarPowertrain writes FM4's camshaft (no zero-throttle curve id; the FM2 zero curve's scale goes to a column FM3 lacks). FM3's
        // camshaft has TorqueCurveZeroThrottleID as FM2's does: the row was filled with FM2's own id, the curve itself is added here
        // (FM2's row as it is, id = the full curve's + 500) and every curve of the engine gets the engine's id (FM3 stores it).
        private void Motorsport2ZeroThrottleCurves()
        {
            int added = 0;
            long engineId = this.carId;
            foreach (object[] cam in this.source.Query("SELECT Id, TorqueCurveFullThrottleID, TorqueCurveZeroThrottleID FROM List_UpgradeEngineCamshaft WHERE EngineID = ?", engineId).Rows)
            {
                long full = Convert.ToInt64(cam[1], CultureInfo.InvariantCulture);
                SqliteDatabase.Result zero = this.motorsport2Db.Query("SELECT * FROM List_TorqueCurve WHERE TorqueCurveID = ?", cam[2]);
                if (zero.Rows.Count == 0)
                {
                    this.Line("  WARNING camshaft {0}: FM2 has no zero-throttle curve {1}", cam[0], cam[2]);
                    continue;
                }
                long zeroId = full + 500;
                this.source.Execute("DELETE FROM List_TorqueCurve WHERE TorqueCurveID = ?", zeroId);
                Dictionary<string, object> extra = new Dictionary<string, object>();
                extra["EngineID"] = engineId;
                Fm2CarUpgrades.Insert(this.source, "List_TorqueCurve", zero, zero.Rows[0], "TorqueCurveID", zeroId, extra);
                this.source.Execute("UPDATE List_UpgradeEngineCamshaft SET TorqueCurveZeroThrottleID = ? WHERE Id = ?", zeroId, cam[0]);
                this.source.Execute("UPDATE List_TorqueCurve SET EngineID = ? WHERE TorqueCurveID = ?", engineId, full);
                added++;
            }
            this.Line("  List_TorqueCurve: {0} FM2 zero-throttle curve(s) as FM2 has them (FM3's camshaft keeps the curve)", added);
        }

        // FM2's stock wheel (Data_Car.StockWheelID -> List_Wheels.MediaName): FM3's own wheel of that name when FM3 has it (226 of the 282
        // stock wheels of FM2's cars), else FM2's List_Wheels row (same 16 columns in both games) under its FM2 id, and BuildWheelZips
        // converts the FM2 wheel model (Motorsport2WheelZip).
        private void Motorsport2StockWheel()
        {
            SqliteDatabase.Result wheel = this.motorsport2Db.Query("SELECT w.* FROM Data_Car c JOIN List_Wheels w ON w.ID = c.StockWheelID WHERE c.MediaName = ? COLLATE NOCASE", this.MediaName);
            if (wheel.Rows.Count == 0)
            {
                this.Line("  WARNING stock wheel: FM2 names none for the car, the FM3 donor's stays");
                return;
            }
            string media = (string) wheel.Rows[0][Array.IndexOf(wheel.Columns, "MediaName")];
            object fm3 = this.source.Scalar("SELECT ID FROM List_Wheels WHERE MediaName = ? COLLATE NOCASE ORDER BY ID LIMIT 1", media);
            if (fm3 != null)
            {
                this.source.Execute("UPDATE Data_Car SET StockWheelID = ? WHERE Id = ?", fm3, this.carId);
                this.Line("  stock wheel {0}: FM3's own (id {1})", media, fm3);
                return;
            }
            long id = Convert.ToInt64(wheel.Rows[0][Array.IndexOf(wheel.Columns, "ID")], CultureInfo.InvariantCulture);
            if (this.source.Scalar("SELECT MediaName FROM List_Wheels WHERE ID = ?", id) != null)
            {
                id = Convert.ToInt64(this.source.Scalar("SELECT max(ID) FROM List_Wheels"), CultureInfo.InvariantCulture) + 1;   // PortWheel moves it out of FM3's range
            }
            Fm2CarUpgrades.Insert(this.source, "List_Wheels", wheel, wheel.Rows[0], "ID", id, null);
            this.source.Execute("UPDATE Data_Car SET StockWheelID = ? WHERE Id = ?", id, this.carId);
            this.motorsport2Wheels[id] = media;
            this.Line("  stock wheel {0}: not in FM3, FM2's List_Wheels row (id {1}); the model is converted with the wheel zips", media, id);
        }

        private readonly Dictionary<long, string> motorsport2Wheels = new Dictionary<long, string>();   // source wheel id -> FM2 wheel MediaName (FM3 lacks it)

        // Game constants: columns that hold ONE value in every FM2 car and ONE (other) value in every FM3 car (survey of FM2's 310 and FM3's
        // car rows, E:\DEV\fm4dev\DirectPorts\fm2tofm3\explore fit.exe: steering speeds 100 / 100 / 200 in FM2, 70 / 140 / 140 in FM3, ABS
        // release 0.85 / 0.71, bump stops 120 / 200, damper clamps 30 / 10 ...). They are each game's tuning, not the car's: FM3's value.
        private static readonly string[][] Motorsport3Constants =
        {
            new string[] { "Data_Car", "Id", "SteerMaxAngVelTurning", "SteerMaxAngVelStraighten", "SteerAngVelCountersteer", "SteerSpeedSensitiveMaxGees", "SteerSpeedSensitiveMinMaxAngle",
                "AssistsTCSSlipDefTakeoff", "AssistsTCSSlipDefMoving", "AssistsSTMSlipDefMax", "FixListingRearFricScale", "FixListingNormSlip0", "TireAeroHackMinSpringLoad", "TireAeroHackMaxSpringLoad" },
            new string[] { "List_UpgradeBrakes", "Ordinal", "ReleasePointABS", "DurationABS", "ReleasePointABSFrontNoSteer", "ReleasePointABSFrontFullSteer", "ReleasePointABSRearNoSteer", "ReleasePointABSRearFullSteer" },
            new string[] { "List_SpringDamperPhysics", "Ordinal", "BumpstopStiffness", "BumpstopDamping", "DampenBumpClamp", "DampenReboundClamp" },
        };

        private void Motorsport2Constants()
        {
            List<string> set = new List<string>();
            foreach (string[] table in Motorsport3Constants)
            {
                for (int i = 2; i < table.Length; i++)
                {
                    object value = this.target.Scalar("SELECT " + SqliteDatabase.Quote(table[i]) + " FROM " + table[0] + " WHERE " + table[1] + " = ? LIMIT 1", this.donorId);
                    if (value == null || value is DBNull)
                    {
                        continue;
                    }
                    this.target.Execute("UPDATE " + table[0] + " SET " + SqliteDatabase.Quote(table[i]) + " = ? WHERE " + table[1] + " = ?", value, this.carId);
                    set.Add(table[i] + " " + Convert.ToString(value, CultureInfo.InvariantCulture));
                }
            }
            this.Line("  FM3 game constants (FM2 has its own): {0}", string.Join(", ", set.ToArray()));
        }

        // Springs, dampers and anti-roll bars from FM2's scale to FM3's by FM3's own class (the class Fm3Perf just stored: its PI reads no
        // spring, damper or bar). Divisors = upper median FM2 / FM3 of the stock rows over the 242 cars both games share (front and rear
        // spring / damper rows, 484 per column; bars 242 per side), per FM3 class (fit E:\DEV\fm4dev\DirectPorts\fm2tofm3\explore
        // fitclass2.exe, 2026-12-12). Rebound = bump in every class. The agreement per car is loose (FM3 retuned its cars: 5-25 % of
        // the cars within 2 % of the median), as for the FM4 / FH tables.
        // FM3 class:                                                 F      E      D      C      B      A      S      R3     R2     R1
        private static readonly double[] Fm2SpringRatio = { 1.097, 1.054, 0.965, 0.905, 0.864, 0.836, 0.715, 0.585, 0.602, 0.666 };
        private static readonly double[] Fm2BumpRatio = { 1.045, 1.022, 0.903, 0.867, 0.826, 0.823, 0.903, 0.877, 0.882, 0.913 };
        private static readonly double[] Fm2SwayFrontRatio = { 1.009, 1.023, 1.004, 1.029, 1.046, 1.042, 1.154, 1.329, 1.503, 1.635 };
        private static readonly double[] Fm2SwayRearRatio = { 1.741, 1.729, 1.456, 1.33, 1.173, 1.061, 1.147, 1.528, 1.495, 1.703 };

        private void TuneSuspensionFromMotorsport2()
        {
            object cls = this.target.Scalar("SELECT ClassID FROM Data_Car WHERE Id = ?", this.carId);
            if (cls == null || cls is DBNull)
            {
                this.Line("  WARNING FM3 handling: no class for the car, springs, dampers and bars left on FM2's scale");
                return;
            }
            int c = (int) Math.Max(0, Math.Min(9, Convert.ToInt64(cls, CultureInfo.InvariantCulture)));
            this.TuneSuspension(c, Fm2SpringRatio, Fm2BumpRatio, Fm2BumpRatio, Fm2SwayFrontRatio, Fm2SwayRearRatio, "FM3 class, from FM2's scale");
        }

        // An FM2 engine copied into FM3 (EnginesAndDrivetrains): its full- and zero-throttle curves are FM2's rows in FM3's layout, copied
        // under ids free in FM3 with the engine's id.
        private void CopyMotorsport2TorqueCurves(Dictionary<string, List<string>> to, long engine)
        {
            List<string> columns = to["List_TorqueCurve"];
            int copied = 0;
            foreach (object[] cam in this.target.Query("SELECT Id, TorqueCurveFullThrottleID, TorqueCurveZeroThrottleID FROM List_UpgradeEngineCamshaft WHERE EngineID = ?", engine).Rows)
            {
                long[] ids = new long[2];
                for (int k = 0; k < 2; k++)
                {
                    SqliteDatabase.Result curve = this.source.Query("SELECT * FROM List_TorqueCurve WHERE TorqueCurveID = ?", cam[1 + k]);
                    if (curve.Rows.Count == 0)
                    {
                        this.Line("  WARNING camshaft {0}: curve {1} missing", cam[0], cam[1 + k]);
                        ids[k] = -1;
                        continue;
                    }
                    ids[k] = DbIds.Next(this.target, "List_TorqueCurve", "TorqueCurveID", ForzaGame.Motorsport3);
                    this.Insert("List_TorqueCurve", columns, this.CurveValues(columns, curve, ids[k], engine, null));
                    copied++;
                }
                if (ids[0] >= 0 && ids[1] >= 0)
                {
                    this.target.Execute("UPDATE List_UpgradeEngineCamshaft SET TorqueCurveFullThrottleID = ?, TorqueCurveZeroThrottleID = ? WHERE Id = ?", ids[0], ids[1], cam[0]);
                }
            }
            this.Line("  List_TorqueCurve: {0} FM2 curves copied for engine {1} (full and zero throttle, FM2's values)", copied, engine);
        }

        // FM2's car textures have FM3's xds header byte for byte (1024 / 512 DXT5 with mipmaps, the same 52-byte head) and the same
        // colour encoding: FM3's nodamage.xds and damage.xds of the Integra Mugen 02 ARE FM2's files (same MD5). They are copied as
        // they are (the chain re-encoded them through FM4's form and widened them for FM4's brake atlas).
        private static readonly string[] Motorsport2Textures = { "nodamage", "damage", "lights", "damagelights" };

        // The car zip of an FM2 car, every file from FM2 but what FM2 does not have:
        //   models     main = every FM2 part (LODs 1-5) + the stock wheel's LOD 1-5 as section "wheel" (FM3 keeps the wheel in its main
        //              and _lod0 files) + the FM3 donor's undercarriage (FM2 has none; the chain kept the FM4 donor's);
        //              _lod0 / _cockpit = FM2's LOD 1 as LOD 0, the parts the FM3 donor keeps in its _cockpit file there (headlights
        //              always in _lod0), the body again as a_pillar in the cockpit (FM3's own cockpit files have it);
        //   textures   FM2's as they are, the _lod0 ones = the same files (the close-ups are FM2's LOD 1 with its UVs);
        //   carattribs FM2's CarAttribs.xml as it is: FM3 reads that very layout (root Version 4, Driver Version 5: BMW_6_M3GTR_01
        //              and 6 more of FM3's own cars have it);
        //   masks      FM2's LiveryMasks (Masks.xml is FM3's layout; the A8R8G8B8 .xds become FM3's .tga);
        //   collision  FM2's MAXData.xml (spheres Flags 2, FM3's attribute) + FM3's box bevels and 12 corner spheres (Flags 1) that FM2
        //              does not have: the FM3 donor's, scaled to the FM2 box;
        //   brakes     FM3's own generic brakes (FM2 cars have no brake models of their own: FM2 draws its generic Media\brakes
        //              ones) on the car's LOD 0 atlas, in FM3's layout and texture form (Motorsport2Brakes, CarPort.Motorsport3Brakes);
        //   from the FM3 donor: shadersettings.xml (and the normal maps it names).
        private void BuildMotorsport2CarZip()
        {
            string path = this.FindSourceMedia("cars", this.MediaName);
            if (path == null)
            {
                throw new InvalidOperationException("The FM2 folder has no zip for " + this.MediaName + ".");
            }
            ForzaZip from = new ForzaZip(path);
            ForzaZip donor = new ForzaZip(this.donorZip);
            ForzaZip car = ForzaZip.CreateLike(donor);
            string oldPrefix = this.MediaName.ToLowerInvariant();
            string newPrefix = this.carName.ToLowerInvariant();
            string donorPrefix = this.DonorMediaName.ToLowerInvariant();
            ForzaZip.Entry carbin = from.Find(oldPrefix + ".carbin");
            if (carbin == null)
            {
                throw new InvalidOperationException(this.MediaName + ".zip has no " + oldPrefix + ".carbin.");
            }
            Fm2CarbinModel fm2 = new Fm2CarbinModel(from.Read(carbin));
            Fm2CarbinModel wheel = this.Motorsport2WheelModel();
            // The FM3 donor's _cockpit part names decide which FM2 parts go there (headlights always _lod0).
            HashSet<string> cockpitParts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            ForzaZip.Entry donorCockpit = donor.Find(donorPrefix + "_cockpit.carbin");
            if (donorCockpit != null)
            {
                foreach (CarbinModel.Section section in new CarbinModel(donor.Read(donorCockpit), true).Sections)
                {
                    if (!section.Name.StartsWith("headlight", StringComparison.OrdinalIgnoreCase))
                    {
                        cockpitParts.Add(section.Name);
                    }
                }
            }
            List<CarbinModel.Fm2PartSource> mainParts = new List<CarbinModel.Fm2PartSource>();
            List<CarbinModel.Fm2PartSource> lod0Parts = new List<CarbinModel.Fm2PartSource>();
            List<CarbinModel.Fm2PartSource> cockpitList = new List<CarbinModel.Fm2PartSource>();
            foreach (Fm2CarbinModel.Part part in fm2.Parts)
            {
                if (part.VertexCount == 0)
                {
                    continue;
                }
                CarbinModel.Fm2PartSource source = new CarbinModel.Fm2PartSource(fm2, part, part.Name);
                mainParts.Add(source);
                (cockpitParts.Contains(part.Name) ? cockpitList : lod0Parts).Add(source);
                if (string.Equals(part.Name, "body", StringComparison.OrdinalIgnoreCase) && cockpitParts.Contains("a_pillar"))
                {
                    cockpitList.Add(new CarbinModel.Fm2PartSource(fm2, part, "a_pillar"));
                }
            }
            if (wheel != null && wheel.Parts.Count > 0)
            {
                CarbinModel.Fm2PartSource source = new CarbinModel.Fm2PartSource(wheel, wheel.Parts[0], "wheel");
                mainParts.Add(source);
                lod0Parts.Add(source);
            }
            HashSet<string> keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in new string[] { "undercarriage", "undercarriagea", "undercarriageb" })
            {
                keep.Add(name);
            }
            if (wheel == null)
            {
                keep.Add("wheel");   // no FM2 wheel model read: the FM3 donor's wheel section stays (reported)
                this.Line("  WARNING models: the FM2 stock wheel model was not read, the main / _lod0 files keep the FM3 donor's wheel section");
            }
            int models = 0;
            foreach (string kind in new string[] { "", "_lod0", "_cockpit" })
            {
                ForzaZip.Entry template = donor.Find(donorPrefix + kind + ".carbin");
                if (template == null)
                {
                    this.Line("  WARNING models: the FM3 donor has no {0}{1}.carbin, the car goes without it", donorPrefix, kind);
                    continue;
                }
                StringBuilder report = new StringBuilder();
                List<CarbinModel.Fm2PartSource> parts = (kind == "") ? mainParts : (kind == "_lod0") ? lod0Parts : cockpitList;
                CarbinModel model = CarbinModel.Motorsport3FromMotorsport2(parts, kind != "", donor.Read(template), kind == "_cockpit" ? null : keep, report);
                byte[] head = CarbinModel.Motorsport3HeadFromMotorsport2(model.Head, fm2, kind == "", report);
                if (head != null)
                {
                    model.Head = head;
                }
                else
                {
                    report.AppendLine("WARNING header: the FM3 donor's is not FM3's layout, kept as it is");
                }
                string name = newPrefix + kind + ".carbin";
                if (kind == "_cockpit")
                {
                    // R17 (2026-12-12): FM2's `interior` (its LOD 1 interior material, on the FM2 nodamage atlas copied as interior_lod0)
                    // drew black in FM3's cockpit view; FM3 uses it in no cockpit seat / wheel / interior (5 a_pillars of 311) and leather
                    // on 234 cockpit interiors. The rule of the other cockpits built from LOD 1 (RebuildCloseUpModels: FH traffic -> FM3,
                    // Fiesta 09 OK in game 2026-12-12; FM2 -> FM4 / FH): interior -> leather.
                    int leather = 0;
                    foreach (CarbinModel.Section section in model.Sections)
                    {
                        foreach (CarbinModel.SubSection sub in section.SubSections)
                        {
                            if (string.Equals(sub.Name, "interior", StringComparison.OrdinalIgnoreCase))
                            {
                                sub.Name = "leather";
                                leather++;
                            }
                        }
                    }
                    if (leather > 0)
                    {
                        report.AppendLine("material interior -> leather on " + leather + " meshes (reads the interior atlas)");
                    }
                    // The hands: the LOD 0 grips on this car's own steering wheel (CarPort.Motorsport3GripsOnRim).
                    CarbinModel parsed = new CarbinModel(model.ToBytes(), true);
                    string grips = CarPort.Motorsport3GripsOnRim(parsed);
                    if (grips != null)
                    {
                        model.Head = parsed.Head;
                        report.AppendLine(grips);
                    }
                    // R30 (2026-12-13): the mirror glass of the other cockpits built from LOD 1 (CarPort.MirrorGlass: the one chrome mesh
                    // of mirrorL / mirrorR / interior -> mirrorLeft / mirrorRight / mirrorMiddle, UV 0..1); this route never ran it
                    // (VeilSide FM3 1730: no mirrors in game). FM3's header has no rear-view mirror box (version 1).
                    List<string> glassLines = new List<string>();
                    if (CarPort.MirrorGlassMeshes(parsed, name, glassLines) > 0)
                    {
                        model = parsed;
                    }
                    foreach (string line in glassLines)
                    {
                        this.Line("{0}", line);
                    }
                }
                if (kind != "")
                {
                    // LOD 1 written as LOD 0: a material FM3 uses only under its _lod0 twin at LOD 0 (tail_light -> tail_light_lod0, both
                    // FM3's own names) takes the twin, as the chain's close-up rebuild did.
                    int twins = 0;
                    string list = Fm4MaterialUse.ListName(false, name, 0);
                    foreach (CarbinModel.Section section in model.Sections)
                    {
                        foreach (CarbinModel.SubSection sub in section.SubSections)
                        {
                            if (!ShaderProfiles.IsUsed(ShaderProfile.Fm3, list, sub.Name) && ShaderProfiles.IsUsed(ShaderProfile.Fm3, list, LodTwin(sub.Name)))
                            {
                                sub.Name = LodTwin(sub.Name);
                                twins++;
                            }
                        }
                    }
                    if (twins > 0)
                    {
                        this.Line("  {0}: {1} LOD 0 mesh(es) on FM3's _lod0 twin material", name, twins);
                    }
                }
                this.RenameMaterials(model, name);
                byte[] data = model.ToBytes();
                MaterialSlots slots = new MaterialSlots(data);
                data = slots.ToBytes();
                car.Add(name, data);
                models++;
                foreach (string line in report.ToString().Replace("\r\n", "\n").Split('\n'))
                {
                    if (line.Length > 0)
                    {
                        this.Line("  {0}: {1}", name, line);
                    }
                }
                if (slots.Fixes.Count > 0)
                {
                    this.Line("  {0}: draw pass / see-through flag as FM3 has them: {1}", name, string.Join(", ", slots.Fixes.ToArray()));
                }
            }
            // Brakes: FM2 cars have none of their own (FM2 draws its generic Media\brakes): FM3's own generic brakes, after the livery
            // masks (Motorsport2Brakes below).
            // Textures: FM2's as they are; the _lod0 ones the same files.
            int textures = 0;
            foreach (string texture in Motorsport2Textures)
            {
                ForzaZip.Entry entry = from.Find(texture + ".xds");
                if (entry == null)
                {
                    this.Line("  no {0}.xds in the FM2 car", texture);
                    continue;
                }
                byte[] data = from.Read(entry);
                car.Add(texture + ".xds", data);
                car.Add(texture + "_lod0.xds", data);
                textures += 2;
            }
            ForzaZip.Entry interior = from.Find("nodamage.xds");
            if (interior != null)
            {
                car.Add("interior_lod0.xds", from.Read(interior));   // FM2 has no interior texture: its interior meshes read the nodamage atlas (OPEN: in-game check)
                textures++;
            }
            foreach (string texture in this.Motorsport2ColourTextures())
            {
                ForzaZip.Entry entry = from.Find(texture + ".xds");
                if (entry != null && car.Find(texture + ".xds") == null)
                {
                    car.Add(texture + ".xds", from.Read(entry));
                    textures++;
                    this.Line("  colour texture {0}.xds (named by the car's FM2 colours)", texture);
                }
            }
            // shadersettings.xml and the textures it names: the FM3 donor's (FM2 has no such file).
            ForzaZip.Entry shaders = donor.Find("shadersettings.xml");
            if (shaders != null)
            {
                byte[] data = donor.Read(shaders);
                car.Add("shadersettings.xml", data);
                string text = Encoding.UTF8.GetString(data).ToLowerInvariant();
                foreach (ForzaZip.Entry entry in donor.Entries)
                {
                    string name = entry.Name.ToLowerInvariant();
                    if (name.EndsWith(".xds") && !name.Contains("/") && car.Find(name) == null && text.Contains(Path.GetFileNameWithoutExtension(name)))
                    {
                        car.Add(name, donor.Read(entry));
                        this.Line("  {0}: the FM3 donor's (named by its shadersettings.xml)", name);
                    }
                }
                this.Line("shadersettings.xml: the FM3 donor's (FM2 has none)");
            }
            // carattribs: FM2's file as it is (FM3's own short layout).
            ForzaZip.Entry attribs = FindIgnoreCase(from, "CarAttribs.xml");
            if (attribs != null)
            {
                car.Add("carattribs.xml", from.Read(attribs));
                this.Line("carattribs.xml: FM2's own as it is (root Version 4: a layout FM3 reads, 7+ FM3 cars have it)");
            }
            this.Motorsport2LiveryMasks(from, car, donor);
            models += this.Motorsport2Brakes(car, newPrefix);
            this.Motorsport2Collision(from, car, donor);
            this.Line("car zip: {0} models, {1} textures, {2} entries (FM2 source; headers of {3})", models, textures, car.Entries.Count, this.DonorMediaName);
            string target = Path.Combine(Path.Combine(Path.Combine(this.TargetRoot, "Media"), "Cars"), this.carName + ".zip");
            this.ReviewMaterials();
            ForzaZip dash = this.ProgramGauge(car, false);
            this.SaveNew(car, target, null);
            if (dash != null)
            {
                this.PortDash(dash, false);
                return;
            }
            // FM2 cars have no digital dash: no gauge row (the FM3 donor's would show its dash).
            this.target.Execute("UPDATE Data_Car SET GaugeID = -1 WHERE Id = ?", this.carId);
            this.Line("dash: FM2 cars have none, GaugeID -1 (not the donor's)");
        }

        // The brakes of an FM2 car in FM3: FM3's own generic brakes as the car's eight brake files and the car's LOD 0 atlas widened for
        // them (CarPort.Motorsport3Brakes: FM3 layout and FM3 texture form throughout, no FM4 form), with the window's brake choice
        // (pistons, angles, disc, caliper colour; null = FM2's stock brake row and the FM3 row's angles). The masks are made before:
        // the atlas widening takes them along (user rule 2026-12-05). Then each brake file in its FM3 draw pass, as every model here.
        // Returns the brake files written.
        private int Motorsport2Brakes(ForzaZip car, string prefix)
        {
            CarPort.Motorsport3Brakes(car, prefix, this.TargetRoot, this.motorsport2Db, this.MediaName, this.target, this.carId, this.Brakes, this.Report);
            int files = 0;
            foreach (ForzaZip.Entry entry in new List<ForzaZip.Entry>(car.Entries))
            {
                string name = entry.Name.ToLowerInvariant();
                if (!name.StartsWith(prefix + "_caliper") && !name.StartsWith(prefix + "_rotor"))
                {
                    continue;
                }
                CarbinModel model = new CarbinModel(car.Read(entry), true);
                this.RenameMaterials(model, name);
                MaterialSlots slots = new MaterialSlots(model.ToBytes());
                car.Replace(entry, slots.ToBytes());
                if (slots.Fixes.Count > 0)
                {
                    this.Line("  {0}: draw pass / see-through flag as FM3 has them: {1}", name, string.Join(", ", slots.Fixes.ToArray()));
                }
                files++;
            }
            this.Line("  brakes: {0} files, FM3's own generic brakes on the car's LOD 0 atlas (FM2 cars have no brake models; {1})", files,
                (this.Brakes == null) ? "pistons / angles / disc / caliper colour from the car" : "the window's choice " + this.Brakes);
            return files;
        }

        private static ForzaZip.Entry FindIgnoreCase(ForzaZip zip, string name)
        {
            foreach (ForzaZip.Entry entry in zip.Entries)
            {
                if (string.Equals(entry.Name.Replace('\\', '/'), name, StringComparison.OrdinalIgnoreCase))
                {
                    return entry;
                }
            }
            return null;
        }

        // The FM2 car's stock wheel model (FM2 Media\wheels\<List_Wheels.MediaName>.zip), or null.
        private Fm2CarbinModel Motorsport2WheelModel()
        {
            object media = this.motorsport2Db.Scalar("SELECT w.MediaName FROM Data_Car c JOIN List_Wheels w ON w.ID = c.StockWheelID WHERE c.MediaName = ? COLLATE NOCASE", this.MediaName);
            string zip = (media as string == null) ? null : this.FindSourceMedia("wheels", (string) media);
            if (zip == null)
            {
                return null;
            }
            try
            {
                ForzaZip wheels = new ForzaZip(zip);
                foreach (ForzaZip.Entry entry in wheels.Entries)
                {
                    if (entry.Name.EndsWith(".carbin", StringComparison.OrdinalIgnoreCase))
                    {
                        byte[] data = wheels.Read(entry);
                        return Fm2CarbinModel.CanRead(data) ? new Fm2CarbinModel(data) : null;
                    }
                }
            }
            catch (Exception e)
            {
                this.Line("  WARNING FM2 wheel {0}: not read ({1})", media, e.Message);
            }
            return null;
        }

        // The paint variants the car's FM2 colours name (Combo_Colors BaseTexture / DamageTexture, e.g. nodamagewhite.tga), as
        // Fm2Source.Stage takes them: the port keeps FM2's colours, so their textures too.
        private List<string> Motorsport2ColourTextures()
        {
            List<string> variants = new List<string>();
            foreach (object[] row in this.motorsport2Db.Query("SELECT c.BaseTexture, c.DamageTexture FROM Combo_Colors c JOIN Data_Car d ON d.Id = c.Ordinal WHERE d.MediaName = ? COLLATE NOCASE", this.MediaName).Rows)
            {
                foreach (object value in row)
                {
                    string texture = Path.GetFileNameWithoutExtension(Convert.ToString(value, CultureInfo.InvariantCulture).Trim()).ToLowerInvariant();
                    if (texture.Length > 0 && texture != "nodamage" && texture != "damage" && !variants.Contains(texture))
                    {
                        variants.Add(texture);
                    }
                }
            }
            return variants;
        }

        // FM2's LiveryMasks (Masks.xml is FM3's layout; each mask its Masks.xml calls valid is an A8R8G8B8 Size x Size .xds) as FM3 keeps
        // them: liverymasks/masks.xml + lowercase .tga (Fm2Source.OwnLiveryMasks' rule). User rule 2026-12-10: masks always from the
        // source; only a car without a readable Masks.xml takes the donor's (reported).
        private void Motorsport2LiveryMasks(ForzaZip from, ForzaZip car, ForzaZip donor)
        {
            ForzaZip.Entry xml = FindIgnoreCase(from, "LiveryMasks/Masks.xml");
            Dictionary<string, byte[]> tgas = new Dictionary<string, byte[]>();
            string problem = (xml == null) ? "the FM2 car has no LiveryMasks/Masks.xml" : null;
            if (xml != null)
            {
                try
                {
                    System.Xml.XmlDocument doc = new System.Xml.XmlDocument();
                    doc.LoadXml(Encoding.UTF8.GetString(from.Read(xml)).Trim('﻿', ' ', '\r', '\n', '\t', '\0'));
                    foreach (string view in LiveryMaskGenerator.Views)
                    {
                        System.Xml.XmlElement element = doc.DocumentElement.SelectSingleNode(view) as System.Xml.XmlElement;
                        if (element == null || !string.Equals(element.GetAttribute("valid"), "true", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }
                        ForzaZip.Entry file = FindIgnoreCase(from, "LiveryMasks/" + view + ".xds");
                        XdsTexture texture = (file == null) ? null : new XdsTexture(from.Read(file));
                        if (texture == null || texture.Codec != DxtFormat.A8R8G8B8 || texture.Width != LiveryMaskGenerator.Size || texture.Height != LiveryMaskGenerator.Size)
                        {
                            problem = "its " + view + " mask is missing or not " + LiveryMaskGenerator.Size + " x " + LiveryMaskGenerator.Size + " A8R8G8B8";
                            break;
                        }
                        tgas[view.ToLowerInvariant()] = LiveryMaskGenerator.GameTga(texture.ReadLevelBlocks(0));
                    }
                }
                catch (Exception e)
                {
                    problem = "its masks do not read (" + e.Message + ")";
                }
            }
            if (problem != null)
            {
                foreach (ForzaZip.Entry entry in donor.Entries)
                {
                    if (entry.Name.ToLowerInvariant().StartsWith("liverymasks/"))
                    {
                        car.Add(entry.Name.ToLowerInvariant(), donor.Read(entry));
                    }
                }
                this.Line("  WARNING livery masks: {0}: the FM3 donor's taken", problem);
                return;
            }
            car.Add("liverymasks/masks.xml", from.Read(xml));
            foreach (KeyValuePair<string, byte[]> tga in tgas)
            {
                car.Add("liverymasks/" + tga.Key + ".tga", tga.Value);
            }
            this.Line("  livery masks: the FM2 car's own ({0})", (tgas.Count == 0) ? "Masks.xml only, no view valid in FM2" : string.Join(", ", new List<string>(tgas.Keys).ToArray()));
        }

        // FM2's collision (Physics/MAXData.xml: Misc, BoundingBox, CollSpheres as FM3 has them, measured on the Integra Mugen 02: the 20
        // spheres are FM3's first 20 to the digit). FM3 adds to each sphere Flags="2" and has, besides, 12 small corner spheres (Flags
        // 1) and four bevel values on the box: those are the FM3 donor's, scaled from its box to the FM2 car's. The rest is FM2's.
        private void Motorsport2Collision(ForzaZip from, ForzaZip car, ForzaZip donor)
        {
            ForzaZip.Entry own = FindIgnoreCase(from, "Physics/MAXData.xml");
            ForzaZip.Entry theirs = donor.Find("physics/maxdata.xml");
            if (own == null)
            {
                if (theirs != null)
                {
                    car.Add("physics/maxdata.xml", donor.Read(theirs));
                }
                this.Line("  WARNING collision: the FM2 car has no Physics/MAXData.xml, the FM3 donor's taken");
                return;
            }
            System.Xml.XmlDocument doc = new System.Xml.XmlDocument();
            doc.LoadXml(Encoding.UTF8.GetString(from.Read(own)).Trim('﻿', ' ', '\r', '\n', '\t', '\0'));
            System.Xml.XmlElement box = (System.Xml.XmlElement) doc.SelectSingleNode("/MAXData/Collision/BoundingBox");
            System.Xml.XmlElement spheres = (System.Xml.XmlElement) doc.SelectSingleNode("/MAXData/Collision/CollSpheres");
            int count = 0;
            if (spheres != null)
            {
                foreach (System.Xml.XmlNode node in spheres.ChildNodes)
                {
                    System.Xml.XmlElement sphere = node as System.Xml.XmlElement;
                    if (sphere != null)
                    {
                        if (!sphere.HasAttribute("Flags"))
                        {
                            sphere.SetAttribute("Flags", "2");
                        }
                        count++;
                    }
                }
            }
            int added = 0;
            if (theirs != null && box != null && spheres != null)
            {
                System.Xml.XmlDocument fm3 = new System.Xml.XmlDocument();
                fm3.LoadXml(Encoding.UTF8.GetString(donor.Read(theirs)).Trim('﻿', ' ', '\r', '\n', '\t', '\0'));
                System.Xml.XmlElement fm3Box = (System.Xml.XmlElement) fm3.SelectSingleNode("/MAXData/Collision/BoundingBox");
                System.Xml.XmlElement fm3Spheres = (System.Xml.XmlElement) fm3.SelectSingleNode("/MAXData/Collision/CollSpheres");
                if (fm3Box != null && fm3Spheres != null)
                {
                    double[] mine = BoxOf(box), donors = BoxOf(fm3Box);
                    double sx = (mine[3] - mine[0]) / (donors[3] - donors[0]), sy = (mine[4] - mine[1]) / (donors[4] - donors[1]), sz = (mine[5] - mine[2]) / (donors[5] - donors[2]);
                    foreach (string[] bevel in new string[][] { new string[] { "BevelFrontX", "x" }, new string[] { "BevelFrontZ", "z" }, new string[] { "BevelRearX", "x" }, new string[] { "BevelRearZ", "z" } })
                    {
                        if (fm3Box.HasAttribute(bevel[0]) && !box.HasAttribute(bevel[0]))
                        {
                            double value = double.Parse(fm3Box.GetAttribute(bevel[0]), CultureInfo.InvariantCulture) * ((bevel[1] == "x") ? sx : sz);
                            box.SetAttribute(bevel[0], value.ToString("0.000000", CultureInfo.InvariantCulture));
                        }
                    }
                    foreach (System.Xml.XmlNode node in fm3Spheres.ChildNodes)
                    {
                        System.Xml.XmlElement sphere = node as System.Xml.XmlElement;
                        if (sphere == null || sphere.GetAttribute("Flags") != "1")
                        {
                            continue;
                        }
                        System.Xml.XmlElement copy = doc.CreateElement("Sphere" + (count + added).ToString(CultureInfo.InvariantCulture));
                        copy.SetAttribute("Radius", sphere.GetAttribute("Radius"));
                        double[] scale = { sx, sy, sz };
                        string[] axes = { "X", "Y", "Z" };
                        for (int c = 0; c < 3; c++)
                        {
                            double v = double.Parse(sphere.GetAttribute("Pos" + axes[c]), CultureInfo.InvariantCulture);
                            double centre = (donors[c] + donors[c + 3]) / 2, mineCentre = (mine[c] + mine[c + 3]) / 2;
                            copy.SetAttribute("Pos" + axes[c], (mineCentre + ((v - centre) * scale[c])).ToString("0.000000", CultureInfo.InvariantCulture));
                        }
                        copy.SetAttribute("Flags", "1");
                        spheres.AppendChild(copy);
                        added++;
                    }
                }
            }
            StringBuilder text = new StringBuilder();
            using (System.Xml.XmlWriter writer = System.Xml.XmlWriter.Create(text, new System.Xml.XmlWriterSettings { Indent = true, IndentChars = "  ", OmitXmlDeclaration = true }))
            {
                doc.DocumentElement.WriteTo(writer);
            }
            car.Add("physics/maxdata.xml", Encoding.UTF8.GetBytes(text.ToString().Replace(" />", "/>") + "\r\n"));
            this.Line("  collision: FM2's own MAXData.xml ({0} spheres, Flags 2), + {1} FM3 corner spheres (Flags 1) and the box bevels of the FM3 donor scaled to FM2's box", count, added);
        }

        // A stock wheel FM3 lacks (56 of the 282 stock wheels of FM2's cars): FM2's wheel model in FM3's wheel layout (one section, 44-byte
        // vertices: LODs 1-5 = FM2's fitted to the car's rim and tyre (R18), LOD 0 = that LOD 1 again at its true size: the header's 15-inch flag cleared as FM3's 183 true-size
        // wheels have it), on the FM3 donor's stock wheel file (header: brake pivot). FM2's wheel textures as they are (FM3's xds) and
        // each wheelN.xds again as wheelN_lod0.xds (FM3 keeps both). OPEN: FM2's LOD 1 keeps its own tyre at LOD 0 (FM3 draws its
        // generic tyre on a wheel_black ring FM2 wheels do not have: AddTireSeatRing works on FM4's form only).
        private void Motorsport2WheelZip(string media, string writeAs)
        {
            string path = this.FindSourceMedia("wheels", media);
            string donorWheel = this.donorDb.Scalar("SELECT w.MediaName FROM List_Wheels w JOIN Data_Car c ON c.StockWheelID = w.ID WHERE c.Id = ?", this.donorId) as string;
            string donorPath = (donorWheel == null) ? null : this.FindDonorMedia("wheels", donorWheel);
            if (path == null || donorPath == null)
            {
                this.Line("WARNING wheel zip {0}: FM2's or the FM3 donor's wheel zip not found, skipped", media);
                return;
            }
            ForzaZip from = new ForzaZip(path);
            ForzaZip donorZip = new ForzaZip(donorPath);
            ForzaZip.Entry template = null;
            foreach (ForzaZip.Entry entry in donorZip.Entries)
            {
                if (entry.Name.EndsWith(".carbin", StringComparison.OrdinalIgnoreCase))
                {
                    template = entry;
                }
            }
            ForzaZip wheel = ForzaZip.CreateLike(donorZip);
            foreach (ForzaZip.Entry entry in from.Entries)
            {
                string name = entry.Name.ToLowerInvariant();
                byte[] data = from.Read(entry);
                if (name.EndsWith(".carbin"))
                {
                    if (template == null || !Fm2CarbinModel.CanRead(data))
                    {
                        this.Line("WARNING wheel zip {0}: {1} not an FM2 model this port reads, or no FM3 template", media, name);
                        return;
                    }
                    Fm2CarbinModel fm2 = new Fm2CarbinModel(data);
                    // R18 (in game 2026-12-12, wheels KO at FM2's own sizes): the wheel part gets the rim / tire rules of the FM2 -> FM4 / FH
                    // wheel writers on LODs 1-5 for the car's declared rim and tyre (CarbinModel.FittedMotorsport2WheelPart): rim on the tire
                    // seat, 1.084 x the nominal rim outside the 1.056 - 1.126 band (FM3's stock wheels: 1.085 x), FM2's tire stretched to
                    // the tyre's outer radius. LOD 0 = that LOD 1 again, its own tire included (FM3 draws its generic tire only on a
                    // wheel_black ring FM2 wheels do not have).
                    double nominal = 0, tireOuter = 0;
                    SqliteDatabase.Result spec = this.motorsport2Db.Query("SELECT \"StockTire-FrontWheel-in\", \"StockTire-FrontWidth-mm\", \"StockTire-FrontAspect-pct\" FROM Data_Car WHERE MediaName = ? COLLATE NOCASE", this.MediaName);
                    if (spec.Rows.Count > 0 && spec.Rows[0][0] != null && !(spec.Rows[0][0] is DBNull))
                    {
                        nominal = Convert.ToDouble(spec.Rows[0][0], CultureInfo.InvariantCulture) * 0.0127;
                        tireOuter = (spec.Rows[0][1] is DBNull || spec.Rows[0][2] is DBNull) ? 0 : nominal + (Convert.ToDouble(spec.Rows[0][1], CultureInfo.InvariantCulture) / 1000 * Convert.ToDouble(spec.Rows[0][2], CultureInfo.InvariantCulture) / 100);
                    }
                    List<string> fitNotes = new List<string>();
                    Fm2CarbinModel.Part wheelPart = CarbinModel.Motorsport2WheelPart(fm2);
                    List<CarbinModel.Fm2PartSource> parts = new List<CarbinModel.Fm2PartSource>();
                    foreach (Fm2CarbinModel.Part part in fm2.Parts)
                    {
                        if (part == wheelPart)
                        {
                            parts.Add(CarbinModel.FittedMotorsport2WheelPart(fm2, nominal, tireOuter, fitNotes));
                        }
                        else if (part.VertexCount > 0)
                        {
                            parts.Add(new CarbinModel.Fm2PartSource(fm2, part, part.Name));
                        }
                    }
                    foreach (string n in fitNotes)
                    {
                        this.Line("  wheel {0}: {1}", media, n);
                    }
                    StringBuilder report = new StringBuilder();
                    CarbinModel model = CarbinModel.Motorsport3FromMotorsport2(parts, CarbinModel.Fm2ToWheel, donorZip.Read(template), null, report);
                    Array.Clear(model.Head, 4, 8);   // LOD 0 at its true size (no 15-inch reference flag)
                    data = model.ToBytes();
                    name = (writeAs != media && name == media.ToLowerInvariant() + ".carbin") ? writeAs.ToLowerInvariant() + ".carbin" : name;
                    this.Line("  wheel {0}: {1}", media, report.ToString().Trim());
                }
                else if (!name.EndsWith(".xds"))
                {
                    continue;
                }
                else
                {
                    // R5 (2026-12-15): FM2 wheel textures have no mipmaps, every FM3 native wheel texture has the full chain (survey
                    // of 389 FM3 wheel zips: same size and codec, 256 -> 9 levels, 512 -> 10): made again at its size / codec / flag
                    // (CarPort.WheelTextureMips). Before the _lod0 twin below, which then carries the same bytes.
                    int mipLevels;
                    byte[] mipped = CarPort.WheelTextureMips(data, out mipLevels);
                    if (mipped != null)
                    {
                        data = mipped;
                        this.Line("  wheel {0}: {1} mipmaps made ({2} levels)", media, name, mipLevels);
                    }
                }
                wheel.Add(name, data);
                if (name.StartsWith("wheel") && name.EndsWith(".xds") && !name.Contains("_lod0"))
                {
                    wheel.Add(name.Replace(".xds", "_lod0.xds"), data);
                }
            }
            string target = Path.Combine(Path.Combine(Path.Combine(this.TargetRoot, "Media"), "Wheels"), writeAs + ".zip");
            this.Line("wheel zip {0}: {1} entries, FM2's model and textures (headers of {2})", writeAs, wheel.Entries.Count, donorWheel);
            this.SaveNew(wheel, target, null);
        }

        private static double[] BoxOf(System.Xml.XmlElement box)
        {
            string[] names = { "MinX", "MinY", "MinZ", "MaxX", "MaxY", "MaxZ" };
            double[] result = new double[6];
            for (int i = 0; i < 6; i++)
            {
                result[i] = double.Parse(box.GetAttribute(names[i]), CultureInfo.InvariantCulture);
            }
            return result;
        }

        // ---- sound (fm2sound study 2026-12-12, E:\DEV\fm4dev\DirectPorts\fm2sound) ----

        private Fm2SoundToNewer motorsport2Sound;

        // FM2's own engine sound for an engine FM3 has no tuning of (PortEngineTunings keeps FM3's own ET of the same name, which
        // FM3's car of that name uses): FM2's <engine>_DSPTuning.xml -> <engine>_ET.xml, its banks split per role and kept FSB3 XMA1
        // byte for byte (FM3 ships 160 banks in that very form) into Out(Soundbanks\LOD1), the role HTs added to FM3's
        // HarmonicTuning.zip. The CMT from FM2's ED when FM3 has no CMT of the car (else FM3's own, matching its own ET). Values FM2
        // has no place for = FM3's median; FM2 has no burbles: the HTs carry FM3's most common Burble block (logged). Null = FM2 has
        // nothing for it: the caller falls back (DonorEngineTuning / the FM3 file of `sound`).
        private byte[] Motorsport2Tuning(ForzaZip fm3Zip, string[] kind, string fm2Name, string fm3Name)
        {
            if (this.motorsport2Sound == null)
            {
                this.motorsport2Sound = new Fm2SoundToNewer();
                this.motorsport2Sound.Fm2Root = this.SourceRoot;
                this.motorsport2Sound.Fm2PackRoot = this.PackRoot;
                this.motorsport2Sound.TargetRoot = this.TargetRoot;
                this.motorsport2Sound.Target = ForzaGame.Motorsport3;
                this.motorsport2Sound.Banks = Fm2SoundToNewer.BankFormat.Auto;   // FM3: FSB3
                this.motorsport2Sound.Log = delegate(string line) { this.Line("{0}", line); };
            }
            try
            {
                if (kind[2] == "_CMT.xml")
                {
                    if (fm3Zip.Find(this.MediaName + kind[2]) != null)
                    {
                        this.Line("sound: FM3 has {0}{1} (its own sound for this car): kept, FM2's ED not converted", this.MediaName, kind[2]);
                        return null;
                    }
                    return this.motorsport2Sound.CarModelTuning(this.MediaName, fm3Name);
                }
                Fm2SoundToNewer.Result result = this.motorsport2Sound.Convert(fm2Name, null, fm3Name, fm3Name);
                string htPath = Path.Combine(this.AudioFolder(this.TargetRoot, "Engines"), "HarmonicTuning.zip");
                ForzaZip harmonic = new ForzaZip(this.Read(htPath));
                foreach (KeyValuePair<string, byte[]> ht in result.HarmonicTunings)
                {
                    ForzaZip.Entry have = harmonic.Find(ht.Key);
                    if (have != null)
                    {
                        harmonic.Replace(have, ht.Value);
                    }
                    else
                    {
                        harmonic.Add(ht.Key, ht.Value);
                    }
                }
                Directory.CreateDirectory(Path.GetDirectoryName(this.Out(htPath)));
                harmonic.Save(this.Out(htPath));
                this.changedZips.Add(htPath);
                foreach (KeyValuePair<string, byte[]> bank in result.SoundBanks)
                {
                    string target = this.Out(Path.Combine(Path.Combine(this.TargetRoot, result.BankFolder), bank.Key));
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    File.WriteAllBytes(target, bank.Value);
                }
                this.Line("sound: {0}{1} = FM2's own engine sound ({2} HTs, {3} FSB3 banks in {4}); burbles: FM2 has none, the HTs carry FM3's most common Burble block",
                    fm3Name, kind[2], result.HarmonicTunings.Count, result.SoundBanks.Count, result.BankFolder);
                return result.EngineTunings[fm3Name + kind[2]];
            }
            catch (Exception e)   // no DSPTuning for this engine (an FM2 swap), or a file that does not parse: never stops the port
            {
                this.Line("sound: FM2's sound of {0} not converted ({1})", fm2Name, e.Message);
                return null;
            }
        }
    }
}
