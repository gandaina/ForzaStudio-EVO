namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Text;
    using System.Text.RegularExpressions;

    // DIRECT PORTS FM3 -> FH and FM2 -> FH (2026-12-12, prototype E:\DEV\fm4dev\DirectPorts\toFH1\srcfm3fm2, README there):
    // the steps of CarPortToFh that differ from an FM4 source. No FM4 form, no FM4 file and no FM4 data in between (user rule
    // 2026-12-10); the source's own values are kept; what the source game has no counterpart for comes from the FH donor (as the
    // FH-only tables / columns of every source) and is reported.
    //
    // FM3 source:
    //  - rows: the source's rows like an FM4 source (FM3's tables are FM4's layout less some columns), then Motorsport3Rows, the
    //    FM3 rules CarPort applies on its way into FM4 (measured there on the 315 cars FM3 and FM4 share), here into FH:
    //      Data_Car Front / RearStockRideHeight = the car body's ModelFront / RearStockRideHeight (FM3 has no column);
    //      List_UpgradeCarBodyChassisStiffness Front / Rear Lat / Long FrictionScale = FM3's one Front / RearFrictionScale;
    //      List_TorqueCurve: FM3's full-throttle curve (same values), ZeroThrottleTorqueScale = the TorqueScale of FM3's
    //      zero-throttle curve, the points FM3 lacks (FM3 up to 150, FH columns to v185) 0 (ConvertMotorsport3TorqueCurves);
    //    after the insert, Motorsport3Camera: CarPartPositions part 9 (the steering wheel point FM3 lacks: FM3 keeps the eye as
    //    part 4) rebuilt from the converted cockpit model's steering_wheel, CameraOverrides cockpit offset = FM3 part 4 + FM3
    //    offset - that point (the eye stays where FM3 has it), hood camera from it when FM3 has none (CarPort.SteeringWheelPosition);
    //  - models: CarbinModelToHorizon.ConvertMotorsport3ToHorizon on every .carbin (caliperXX / rotorXX.carbin -> _caliperXX_lod0 /
    //    _rotorXX_lod0, FH's names), light records and the physicsdefinition hull from the FM3 main model, headlight* parts _lod0 ->
    //    _cockpit (FH keeps them there); textures with CarPort.ConvertMotorsport3Texture (FM3 sRGB -> the 360 gamma curve FM4 and FH
    //    read); carattribs.xml (FM3 version 15 = FH1's own file of the same car but for tweaks), shadersettings.xml, liverymasks,
    //    physics\maxdata.xml as FM3 has them;
    //  - sound: FM3's engine tuning lacks FH's DSP blocks and EngineSettings attributes (num_cylinders, blowoff*, opencockpit):
    //    the values FM3 has stay, the missing ones come from an FH tuning (one of an FH car naming the same harmonic tunings,
    //    else the donor's engine), num_cylinders = the engine's own List_Cylinders.Number (CarPort.CompleteEngineTuning's rule).
    // FM2 source:
    //  - rows: Data_Car = FM2's same-name columns, the donor's for the rest; every car table from the donor under the new id; then
    //    the app's FM2 mapping on the written database (Fm2CarData / Fm2CarUpgrades / Fm2CarPowertrain.Apply: the car's own tyre
    //    sizes, weight, body measures, colours, upgrade tables, engine + drivetrain + torque curves under the car's id);
    //  - models: CarbinModel.HorizonFromMotorsport2 (main model, the FM2 stock wheel as its "wheel" part) and
    //    HorizonWheelFromMotorsport2 (the wheel zip): FH layout written from the FM2 parts; FM2 has no LOD 0 / cockpit / brakes:
    //    _lod0 / _cockpit rebuilt from the main model's LOD 1 as in every port (user 2026-12-12, CarPort.Motorsport2HorizonCloseUps:
    //    headers the FH donor's, rig / hands / part 9 + cameras as the FM2 stage into FM4), no brakes; FM2's own textures, masks, shadersettings
    //    and maxdata (Fm2Source.OwnLiveryMasks / OwnCarFiles), carattribs = FM4's standard file (FM2 has none per car that reads);
    //  - sound: FM2 keeps DSPTuning + FSB3 banks, no FM2 -> FH converter: the car plays an FH engine sound, the donor's engine
    //    tuning (Data_Engine.MediaName of the car's engine set to the donor engine's when FH has no tuning of the FM2 name) and the
    //    donor's car model tuning under the car's name. Reported as such.
    public sealed partial class CarPortToFh
    {
        private bool Motorsport3Source
        {
            get { return this.sourceGame == ForzaGame.Motorsport3; }
        }

        private bool Motorsport2Source
        {
            get { return this.sourceGame == ForzaGame.Motorsport2; }
        }

        #region FM3 rows

        private static int ColumnOf(Row row, string column)
        {
            return Array.FindIndex(row.Columns, c => Eq(c, column));
        }

        // Before Insert: the FM3 rules on the planned rows (see the class comment).
        private void Motorsport3Rows()
        {
            List<string> done = new List<string>();
            // ride heights: the car body's
            foreach (string column in new string[] { "FrontStockRideHeight", "RearStockRideHeight" })
            {
                int ci = ColumnOf(this.carRow, column);
                if (ci < 0 || this.Has(this.sourceSchema, "Data_Car", column))
                {
                    continue;
                }
                object v = this.source.Scalar("SELECT round(" + Q("Model" + column) + ", 4) FROM Data_CarBody WHERE Id = ?", this.sourceId * 1000);
                if (v != null)
                {
                    this.carRow.Values[ci] = v;
                    this.carRow.Fixed[ci] = true;
                    done.Add("Data_Car." + column + " = the car body's " + S(v));
                }
            }
            // chassis friction: FM3's one scale per axle
            int friction = 0;
            foreach (Row row in this.rows.Where(r => r.FromSource && Eq(r.Table, "List_UpgradeCarBodyChassisStiffness")))
            {
                int ii = ColumnOf(row, "Id");
                if (ii < 0)
                {
                    continue;
                }
                long sourceRow = (this.sourceId * 1000) + (L(row.Values[ii]) % 1000);
                foreach (string column in new string[] { "FrontLatFrictionScale", "FrontLongFrictionScale", "RearLatFrictionScale", "RearLongFrictionScale" })
                {
                    int ci = ColumnOf(row, column);
                    string old = column.StartsWith("Front", StringComparison.Ordinal) ? "FrontFrictionScale" : "RearFrictionScale";
                    if (ci < 0 || this.Has(this.sourceSchema, row.Table, column) || !this.Has(this.sourceSchema, row.Table, old))
                    {
                        continue;
                    }
                    object v = this.source.Scalar("SELECT " + Q(old) + " FROM " + Q(row.Table) + " WHERE Id = ?", sourceRow);
                    if (v != null)
                    {
                        row.Values[ci] = v;
                        friction++;
                    }
                }
            }
            if (friction > 0)
            {
                done.Add("List_UpgradeCarBodyChassisStiffness Lat / Long FrictionScale = FM3's Front / RearFrictionScale (" + friction + " values)");
            }
            // torque curves: FM3's full-throttle curve, its zero-throttle curve's scale, 0 past FM3's points
            int curves = 0;
            List<string> fm3Columns = this.sourceSchema.ContainsKey("List_TorqueCurve") ? this.sourceSchema["List_TorqueCurve"] : new List<string>();
            foreach (object engine in this.source.Query("SELECT DISTINCT EngineID FROM List_UpgradeEngine WHERE Ordinal = ?", this.sourceId).Rows.Select(r => r[0]))
            {
                if (!this.Has(this.sourceSchema, "List_UpgradeEngineCamshaft", "TorqueCurveZeroThrottleID"))
                {
                    break;
                }
                foreach (object[] cam in this.source.Query("SELECT TorqueCurveFullThrottleID, TorqueCurveZeroThrottleID FROM List_UpgradeEngineCamshaft WHERE EngineID = ?", engine).Rows)
                {
                    if (cam[0] == null || cam[0] is DBNull)
                    {
                        continue;
                    }
                    long full = L(cam[0]);
                    long nk;
                    if (!this.remap.TryGetValue("List_TorqueCurve.TorqueCurveID=" + full.ToString(CultureInfo.InvariantCulture), out nk))
                    {
                        nk = full;
                    }
                    Row curve = this.rows.FirstOrDefault(r => r.FromSource && Eq(r.Table, "List_TorqueCurve") && ColumnOf(r, "TorqueCurveID") >= 0 && L(r.Values[ColumnOf(r, "TorqueCurveID")]) == nk);
                    if (curve == null)
                    {
                        continue;   // FH's own engine (same EngineID + MediaName): its curves are FH's
                    }
                    object zero = (cam[1] == null || cam[1] is DBNull) ? null : this.source.Scalar("SELECT TorqueScale FROM List_TorqueCurve WHERE TorqueCurveID = ?", cam[1]);
                    for (int c = 0; c < curve.Columns.Length; c++)
                    {
                        if (fm3Columns.Contains(curve.Columns[c], StringComparer.OrdinalIgnoreCase))
                        {
                            continue;
                        }
                        curve.Values[c] = Eq(curve.Columns[c], "ZeroThrottleTorqueScale") ? (zero ?? (object) 0.0) : (object) 0.0;
                    }
                    curves++;
                }
            }
            if (curves > 0)
            {
                done.Add("List_TorqueCurve: " + curves + " FM3 full-throttle curve(s), ZeroThrottleTorqueScale = FM3's zero-throttle curve's TorqueScale, points past FM3's 0");
            }
            foreach (string line in done)
            {
                this.Line("  FM3 rule: {0}", line);
            }
        }

        // After Insert: CarPartPositions part 9 + CameraOverrides from the FM3 cockpit model (see the class comment).
        private void Motorsport3Camera()
        {
            string path = this.FindSource("cars", this.MediaName + ".zip");
            ForzaZip zip = (path == null) ? null : new ForzaZip(path);
            ForzaZip.Entry entry = (zip == null) ? null : zip.Entries.FirstOrDefault(e => Eq(e.Name, this.MediaName + "_cockpit.carbin"));
            Microsoft.Xna.Framework.Vector3 point;
            if (entry == null || !CarCamera.SteeringWheelFromModel(CarbinModelToHorizon.ConvertMotorsport3ToHorizon(new CarbinModel(zip.Read(entry), true), null, null), out point))
            {
                this.Line("  WARNING cockpit camera: no steering_wheel part in the FM3 cockpit model; CarPartPositions part 9 not written (the cockpit view sits at 0,0,0: set it in the model view, Cockpit Camera)");
                return;
            }
            CarCamera camera = CarCamera.Load(this.db, this.carName);
            if (camera == null)
            {
                return;
            }
            Microsoft.Xna.Framework.Vector3 oldOffset = camera.CockpitOffset;
            camera.SetSteeringWheelFromModel(point);
            SqliteDatabase.Result part4 = this.db.Query("SELECT PartPosX, PartPosY, PartPosZ FROM CarPartPositions WHERE Ordinal = ? AND PartId = 4", this.carId);
            if (part4.Rows.Count > 0)
            {
                // the eye is the same point in both games: FH offset = FM3 part 4 + FM3 offset - the steering wheel point
                camera.CockpitOffset = new Microsoft.Xna.Framework.Vector3(
                    (float) Math.Round(D(part4.Rows[0][0]) + oldOffset.X - point.X, 4), (float) Math.Round(D(part4.Rows[0][1]) + oldOffset.Y - point.Y, 4), (float) Math.Round(D(part4.Rows[0][2]) + oldOffset.Z - point.Z, 4));
            }
            this.Line("  cockpit camera: CarPartPositions part 9 = the FM3 cockpit model's steering wheel point {0}; cockpit offset {1} (FM3 eye = part 4 + offset {2})", point, camera.CockpitOffset, oldOffset);
            foreach (string line in camera.Save(this.db))
            {
                this.Line("    {0}", line);
            }
            string hood = camera.SetHoodFromSteeringWheel(this.db);
            if (hood != null)
            {
                this.Line("    {0}", hood);
            }
        }

        #endregion

        #region FM2 rows

        // Data_Car: FM2's same-name columns + the donor's; the car tables: the donor's rows under the new id; then the app's FM2
        // mapping on the database written (Fm2CarData / Fm2CarUpgrades / Fm2CarPowertrain, as CarPort.Fm2Data for FM4).
        private void PortDatabaseMotorsport2()
        {
            this.Line("database ({0} rows: FM2's Data_Car columns + the donor {1}'s rows under the new id, then the FM2 mapping):", GameName(this.targetGame), this.donorMedia);
            this.PortCarRow();
            foreach (string[] t in this.CarTables(this.targetSchema, this.targetGame))
            {
                SqliteDatabase.Result dr = this.target.Query("SELECT * FROM " + Q(t[0]) + " WHERE " + t[1], this.donorId);
                if (dr.Rows.Count > 0 && this.Coverage(t[0], t[1]) >= 0.95)
                {
                    this.AddRows(t[0], dr, false, this.donorId, t[2]);
                }
            }
            this.References();
            this.PortMake();
            this.PortWheel();
            this.PortBucket();
            this.Insert();
            List<string> log = new List<string>();
            Action<string, Func<IEnumerable<string>>> apply = delegate(string what, Func<IEnumerable<string>> run)
            {
                try
                {
                    log.AddRange(run());
                }
                catch (Exception exception)
                {
                    throw new InvalidOperationException(what + " failed on the " + GameName(this.targetGame) + " database: " + exception.Message, exception);
                }
            };
            string name = Eq(this.carName, this.MediaName) ? null : this.carName;
            apply("Fm2CarData", () => Fm2CarData.Apply(this.db, this.source, this.MediaName, null, name));
            apply("Fm2CarUpgrades", () => Fm2CarUpgrades.Apply(this.db, this.source, this.MediaName, name));
            long engineId = this.FreeOwnId("Data_Engine", "EngineID", "List_UpgradeEngine", "List_TorqueCurve");
            long drivetrainId = this.FreeOwnId("Data_Drivetrain", "DrivetrainID", "List_UpgradeDrivetrain", null);
            apply("Fm2CarPowertrain", () => Fm2CarPowertrain.Apply(this.db, this.source, this.MediaName, name, engineId, drivetrainId));
            this.Line("  FM2 mapping (Fm2CarData / Fm2CarUpgrades / Fm2CarPowertrain): {0} change(s)", log.Count);
            foreach (string line in log)
            {
                this.Line("    {0}", line);
            }
            foreach (string column in new string[] { "MakeID", "MakeName" })
            {
                int at = Array.FindIndex(this.carRow.Columns, c => Eq(c, column));     // Fm2CarData writes FM2's own make id
                if (at >= 0)
                {
                    this.db.Execute("UPDATE Data_Car SET " + Q(column) + " = ? WHERE Id = ?", this.carRow.Values[at], this.carId);
                }
            }
            this.DropReplacedDonorRows();
        }

        // The donor's one-car rows this port copied for the car (OwnedByOneCar under a new key, Data_Drivetrain with its parts) that
        // the FM2 mapping then replaced: no row of the car points at them any more (R7, 2026-12-15: FH1 drivetrain 1095 + 13 parts and
        // List_AeroPhysics 1688404-1688406 stayed in the database with no user; Uninstall, which follows the car's rows, never finds
        // them). Removed again; a row the car still uses stays.
        private void DropReplacedDonorRows()
        {
            List<GameDbSchema.Relation> rels = GameDbSchema.For(this.targetGame).Where(r => !r.IsComposite && this.Has(this.targetSchema, r.Table, r.Column) && this.Has(this.targetSchema, r.Target, r.TargetColumn)).ToList();
            List<string> dropped = new List<string>();
            foreach (KeyValuePair<string, long> e in this.remap.ToList())
            {
                int eq = e.Key.IndexOf('='), dot = e.Key.IndexOf('.');
                string table = e.Key.Substring(0, dot), column = e.Key.Substring(dot + 1, eq - dot - 1);
                if (!OwnedByOneCar.Contains(table, StringComparer.OrdinalIgnoreCase)
                    || rels.Any(r => Eq(r.Target, table) && Eq(r.TargetColumn, column) && this.IsCarTable(r.Table) && this.db.Scalar("SELECT 1 FROM " + Q(r.Table) + " WHERE " + Q(r.Column) + " = ? LIMIT 1", e.Value) != null))
                {
                    continue;
                }
                int n = this.db.Execute("DELETE FROM " + Q(table) + " WHERE " + Q(column) + " = ?", e.Value);
                if (Eq(table, "Data_Drivetrain"))
                {
                    // its parts (CarPortToFh.Parts: the List_Upgrade* tables with DrivetrainID but List_UpgradeDrivetrain itself)
                    foreach (string t in this.targetSchema.Keys.Where(k => k.StartsWith("List_UpgradeDrivetrain", StringComparison.Ordinal) && k != "List_UpgradeDrivetrain" && this.Has(this.targetSchema, k, column)).ToList())
                    {
                        n += this.db.Execute("DELETE FROM " + Q(t) + " WHERE " + Q(column) + " = ?", e.Value);
                    }
                }
                if (n > 0)
                {
                    dropped.Add(table + " " + e.Value.ToString(CultureInfo.InvariantCulture) + " (" + n + " row(s))");
                }
            }
            if (dropped.Count > 0)
            {
                this.Line("  the donor's one-car rows the FM2 mapping replaced, no longer used by the car: removed {0}", string.Join(", ", dropped.ToArray()));
            }
        }

        // The id of the FM2 car's own engine / drivetrain (Fm2CarPowertrain writes them, with their parts under id * 1000 + n): the car's
        // id as in the FM4 port, when nothing in FH uses it yet (R7 / review 2026-12-15: before it was never checked and Fm2CarPowertrain
        // DELETEs before it INSERTs, so car 1692 replaced the rows of an engine 1692 already there); else the next free id by the rule of
        // the other new keys of this port (NextKey: above FH's and the installed DLC's ids). Free = no row of any table with that id in
        // the column (Data_* and every part / curve pointing at it), no part row (prefix*) or curve (curves) Id in id * 1000 ... + 999,
        // and above FH's own and the installed DLC's ids (an official DLC engine of that id is not in this database).
        private long FreeOwnId(string table, string column, string prefix, string curves)
        {
            Func<long, bool> free = delegate(long id)
            {
                if (id <= Math.Max(GameIdLimits.Max(this.targetGame, table, column), this.dlc.Max(table, column)))
                {
                    return false;
                }
                foreach (KeyValuePair<string, List<string>> t in this.targetSchema)
                {
                    if (t.Value.Contains(column, StringComparer.OrdinalIgnoreCase) && this.db.Scalar("SELECT 1 FROM " + Q(t.Key) + " WHERE " + Q(column) + " = ? LIMIT 1", id) != null)
                    {
                        return false;
                    }
                    bool part = t.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && !Eq(t.Key, prefix) && t.Value.Contains("Id", StringComparer.OrdinalIgnoreCase);
                    string range = part ? "Id" : (curves != null && Eq(t.Key, curves)) ? "TorqueCurveID" : null;
                    if (range != null && this.db.Scalar("SELECT 1 FROM " + Q(t.Key) + " WHERE " + Q(range) + " BETWEEN ? AND ? LIMIT 1", id * 1000, id * 1000 + 999) != null)
                    {
                        return false;
                    }
                }
                return true;
            };
            if (free(this.carId))
            {
                return this.carId;
            }
            long next = this.NextKey(table, column);
            while (!free(next))
            {
                next++;
            }
            this.Line("  {0}.{1}: the car's id {2} is taken in {3} -> {4} (the FM2 car's own {5})", table, column, this.carId, GameName(this.targetGame), next, Eq(table, "Data_Engine") ? "engine" : "drivetrain");
            return next;
        }

        #endregion

        #region Car zips

        // FM3: every model converted directly, the other files as FM3 has them (textures to the 360 gamma curve).
        private void BuildCarZipMotorsport3()
        {
            string path = this.FindSource("cars", this.MediaName + ".zip");
            if (path == null)
            {
                throw new InvalidOperationException("FM3 has no zip for " + this.MediaName + " (a disc 2 / DLC car: open its package first).");
            }
            ForzaZip from = new ForzaZip(path);
            string donorPath = Find(Media(this.TargetRoot, "cars"), this.donorMedia + ".zip");
            ForzaZip car = ForzaZip.CreateLike(new ForzaZip(donorPath));
            string prefix = this.MediaName.ToLowerInvariant();
            ForzaZip.Entry mainEntry = from.Entries.FirstOrDefault(e => Eq(e.Name, prefix + ".carbin"));
            if (mainEntry == null)
            {
                throw new InvalidOperationException("The FM3 zip has no " + prefix + ".carbin.");
            }
            CarbinModel fm3Main = new CarbinModel(from.Read(mainEntry), true);
            int year = (int) L(this.source.Scalar("SELECT Year FROM Data_Car WHERE Id = ?", this.sourceId));
            byte[] lights = HorizonLightRecords.LightBlockFrom(fm3Main, year);
            List<double[]> points = FhPhysicsDefinitionWriter.ModelPoints(fm3Main);
            this.Line("car zip: light records {0} (built from the FM3 lamp parts, year {1})", (lights.Length - 4) / 0x20, year);

            // the models, in FH form (names: FM3 caliperlf.carbin -> FH _caliperlf_lod0.carbin)
            Dictionary<string, CarbinModel> models = new Dictionary<string, CarbinModel>(StringComparer.OrdinalIgnoreCase);
            StringBuilder modelReport = new StringBuilder();
            int brakes = 0;
            foreach (ForzaZip.Entry e in from.Entries.Where(x => x.Name.EndsWith(".carbin", StringComparison.OrdinalIgnoreCase) && !x.Name.StartsWith("stripped_", StringComparison.OrdinalIgnoreCase)))
            {
                string name = Regex.Replace(e.Name, Regex.Escape(this.MediaName), this.carName.Replace("$", "$$"), RegexOptions.IgnoreCase);
                string lower = name.ToLowerInvariant();
                if ((lower.Contains("_caliper") || lower.Contains("_rotor")) && !lower.EndsWith("_lod0.carbin"))
                {
                    name = name.Substring(0, name.Length - ".carbin".Length) + "_lod0.carbin";
                    brakes++;
                }
                CarbinModel model = (e == mainEntry) ? fm3Main : new CarbinModel(from.Read(e), true);
                if (!model.IsMotorsport3)
                {
                    throw new InvalidOperationException(e.Name + " is not in FM3's layout.");
                }
                models[name] = CarbinModelToHorizon.ConvertMotorsport3ToHorizon(model, (e == mainEntry) ? lights : null, modelReport);
            }
            string carLow = this.carName.ToLowerInvariant();
            CarbinModel lod0 = Model(models, carLow + "_lod0.carbin"), cockpit = Model(models, carLow + "_cockpit.carbin");
            if (lod0 != null && cockpit != null)
            {
                try
                {
                    List<string> moved = CarbinModelToHorizon.MoveHeadlightsToCockpit(lod0, cockpit);
                    this.Line("car zip: headlight parts _lod0 -> _cockpit (FH keeps them there): {0}", moved.Count == 0 ? "none" : string.Join(", ", moved.ToArray()));
                }
                catch (Exception exception)
                {
                    this.Line("car zip: WARNING headlight parts stay in _lod0 ({0})", exception.Message);
                }
            }
            int carbins = 0, others = 0, dropped = 0, textures = 0;
            bool hasPhysics = false, ownDash = false;
            foreach (KeyValuePair<string, CarbinModel> m in models)
            {
                byte[] fh = m.Value.ToBytes();
                car.Add(m.Key, fh);
                car.Add("stripped_" + m.Key.ToLowerInvariant(), CarbinModelToHorizon.StrippedBytes(fh));
                carbins++;
            }
            foreach (ForzaZip.Entry e in from.Entries)
            {
                string lower = e.Name.ToLowerInvariant();
                string name = Regex.Replace(e.Name, Regex.Escape(this.MediaName), this.carName.Replace("$", "$$"), RegexOptions.IgnoreCase);
                if (lower.EndsWith(".carbin"))
                {
                    continue;
                }
                if (lower == "versiondata.xml" || lower.StartsWith("stripped_") || lower == "physicsdefinition.bin")
                {
                    dropped++;
                    continue;
                }
                byte[] data = from.Read(e);
                if (lower.EndsWith(".xds"))
                {
                    data = CarPort.ConvertMotorsport3Texture(data, Path.GetFileName(lower));
                    textures++;
                }
                else if (lower.StartsWith("digitalgauge/"))
                {
                    if (!this.KeepDigitalDash)
                    {
                        dropped++;
                        continue;
                    }
                    if (lower.EndsWith(".fbf"))
                    {
                        int layers, samples;
                        ForzaZip.Entry graph = from.Find(e.Name.Substring(0, e.Name.Length - 4) + ".bgf");
                        data = DashToHorizon(data, (graph != null) ? from.Read(graph) : null, this.MediaName, this.carName, out layers, out samples);
                        this.Line("car zip: dash {0}: {1} text layers converted, {2} with FH's sample text + width (only FM4's Anark layout is converted, others stay as they are)", name, layers, samples);
                        ownDash = true;
                    }
                }
                else if (lower == "physics/maxdata.xml")
                {
                    hasPhysics = this.AddPhysicsDefinition(car, data, points);
                }
                car.Add(name, data);
                others++;
            }
            if (this.KeepDigitalDash && !ownDash)
            {
                // FM3 keeps the dash outside the car zip (Media\DigitalGauges): R3, CarPortToFh.Dash.cs.
                this.AddMotorsport3Dash(car);
            }
            if (!hasPhysics)
            {
                this.Line("car zip: WARNING no physicsdefinition.bin (no usable physics/maxdata.xml): FH loads every car with one");
            }
            this.CompleteCar(car, false);
            string target = Path.Combine(Media(this.TargetRoot, "cars"), this.carName + ".zip");
            this.SaveNew(car, target, donorPath);
            foreach (string line in modelReport.ToString().Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Where(l => l.Contains("absurd") || l.Contains("grown")))
            {
                this.Line("car zip: model note: {0}", line);
            }
            this.Line("car zip: {0} FM3 carbins written directly in FH form ({1} brakes renamed _lod0 as FH names them) + {0} stripped_; {2} textures FM3 sRGB -> 360 gamma; {3} other entries as FM3 has them (carattribs, shadersettings, liverymasks, maxdata ...); {4} left out; {5} entries, headers like {6}",
                carbins, brakes, textures, others - textures, dropped, car.Entries.Count, this.donorMedia);
        }

        // FM2: the main model (+ the stock wheel as its "wheel" part) in FH form, FM2's textures, masks and files.
        private void BuildCarZipMotorsport2()
        {
            string path = this.FindSource("cars", this.MediaName + ".zip");
            if (path == null)
            {
                throw new InvalidOperationException("FM2 has no zip for " + this.MediaName + ".");
            }
            ForzaZip from = new ForzaZip(path);
            string donorPath = Find(Media(this.TargetRoot, "cars"), this.donorMedia + ".zip");
            ForzaZip donor = new ForzaZip(donorPath);
            ForzaZip car = ForzaZip.CreateLike(donor);
            string prefix = this.MediaName.ToLowerInvariant();
            ForzaZip.Entry carbin = from.Entries.FirstOrDefault(e => Eq(e.Name, prefix + ".carbin"));
            if (carbin == null)
            {
                throw new InvalidOperationException("The FM2 zip has no " + prefix + ".carbin.");
            }
            Fm2CarbinModel fm2 = new Fm2CarbinModel(from.Read(carbin));
            int year = (int) L(this.source.Scalar("SELECT Year FROM Data_Car WHERE Id = ?", this.sourceId));
            byte[] lights = HorizonLightRecords.LightBlockFrom(fm2, year);
            List<double[]> points = FhPhysicsDefinitionWriter.ModelPoints(fm2);
            List<string> log = new List<string>();
            Fm2CarbinModel stockWheel = Fm2Source.StockWheelModel(this.SourceRoot, this.PackRoot, Db(this.PackRoot ?? this.SourceRoot), this.MediaName, log);
            CarbinModel main = CarbinModel.HorizonFromMotorsport2(fm2, stockWheel, lights, log);
            byte[] fh = main.ToBytes();
            string mainName = this.carName + ".carbin";
            car.Add(mainName, fh);
            car.Add("stripped_" + mainName.ToLowerInvariant(), CarbinModelToHorizon.StrippedBytes(fh));
            this.Line("car zip: light records {0} (built from the FM2 lamp parts, year {1})", (lights.Length - 4) / 0x20, year);

            // textures: the four car textures and the paint variants the FM2 colours name
            List<string> textures = new List<string> { "nodamage", "damage", "lights", "damagelights" };
            if (this.source.Scalar("SELECT name FROM sqlite_master WHERE type = 'table' AND name = 'Combo_Colors'") != null)
            {
                foreach (object[] row in this.source.Query("SELECT BaseTexture, DamageTexture FROM Combo_Colors WHERE Ordinal = ?", this.sourceId).Rows)
                {
                    foreach (object value in row)
                    {
                        string t = Path.GetFileNameWithoutExtension(S(value).Replace("NULL", "").Trim()).ToLowerInvariant();
                        if (t.Length > 0 && !textures.Contains(t))
                        {
                            textures.Add(t);
                        }
                    }
                }
            }
            int written = 0;
            foreach (string t in textures)
            {
                ForzaZip.Entry e = from.Find(t + ".xds");
                if (e == null)
                {
                    log.Add("no " + t + ".xds in the FM2 car");
                    continue;
                }
                car.Add(t + ".xds", CarPort.ConvertMotorsport3Texture(from.Read(e), t + ".xds"));
                written++;
            }
            // FM2's own masks, shadersettings, maxdata (Fm2Source rules), carattribs = FM4's standard file
            string folder = Path.Combine(Path.GetTempPath(), "fhport_fm2_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            bool hasPhysics = false;
            try
            {
                bool ownMasks = Fm2Source.OwnLiveryMasks(from, folder, log);
                Fm2Source.OwnCarFiles(from, folder, log);
                foreach (string file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
                {
                    string name = file.Substring(folder.Length + 1).Replace('\\', '/');
                    byte[] data = File.ReadAllBytes(file);
                    if (Eq(name, "physics/maxdata.xml"))
                    {
                        hasPhysics = this.AddPhysicsDefinition(car, data, points);
                    }
                    car.Add(name, data);
                }
                if (!ownMasks)
                {
                    foreach (ForzaZip.Entry e in donor.Entries.Where(x => x.Name.StartsWith("liverymasks/", StringComparison.OrdinalIgnoreCase)))
                    {
                        car.Add(e.Name, donor.Read(e));
                    }
                    this.Line("car zip: WARNING the FM2 car has no livery masks that read: the donor {0}'s", this.donorMedia);
                }
            }
            finally
            {
                Directory.Delete(folder, true);
            }
            if (!hasPhysics)
            {
                this.Line("car zip: WARNING no physicsdefinition.bin (no usable physics/maxdata.xml): FH loads every car with one");
            }
            foreach (string line in log)
            {
                this.Line("car zip: {0}", line);
            }

            // FM2 has no LOD 0 / cockpit: rebuilt from the main model's LOD 1 as in every port (CarPort.Motorsport2HorizonCloseUps;
            // headers = the FH donor's close-up files), each with its stripped_ file.
            this.Line("car zip: _lod0 / _cockpit rebuilt from LOD 1 (FM2 has none):");
            List<string> closeUps = CarPort.Motorsport2HorizonCloseUps(car, this.carName, donor, this.donorMedia, this.db, this.carId, this.carName, this.Report, new List<string>());
            foreach (string name in closeUps)
            {
                byte[] model = car.Read(car.Find(name));
                string stripped = "stripped_" + name.ToLowerInvariant();
                ForzaZip.Entry old = car.Find(stripped);
                if (old != null)
                {
                    car.Replace(old, CarbinModelToHorizon.StrippedBytes(model));
                }
                else
                {
                    car.Add(stripped, CarbinModelToHorizon.StrippedBytes(model));
                }
            }
            if (closeUps.Count < 2)
            {
                this.Line("car zip: WARNING {0} of 2 close-up files rebuilt (see the lines above): the car may vanish up close / have no cockpit", closeUps.Count);
            }
            this.CompleteCar(car, false);
            string target = Path.Combine(Media(this.TargetRoot, "cars"), this.carName + ".zip");
            this.SaveNew(car, target, donorPath);
            this.Line("car zip: FM2 main model written directly in FH form, _lod0 / _cockpit rebuilt from its LOD 1 ({3}), each + stripped_, {0} textures FM2 sRGB -> 360 gamma; {1} entries, headers like {2}", written, car.Entries.Count, this.donorMedia, closeUps.Count == 0 ? "none" : string.Join(", ", closeUps.ToArray()));
        }

        #endregion

        #region Wheel zip

        // A source wheel zip's carbin in FH form (FM3: direct converter; FM2: the FM2 wheel writer sized for the car's tyre).
        private byte[] WheelCarbinToHorizon(byte[] data)
        {
            if (this.Motorsport3Source)
            {
                return CarbinModelToHorizon.ConvertMotorsport3ToHorizon(new CarbinModel(data, true), null, null).ToBytes();
            }
            if (this.Motorsport2Source)
            {
                double nominal = 0, tire = 0;
                SqliteDatabase.Result spec = this.source.Query("SELECT \"StockTire-FrontWheel-in\", \"StockTire-FrontWidth-mm\", \"StockTire-FrontAspect-pct\" FROM Data_Car WHERE Id = ?", this.sourceId);
                if (spec.Rows.Count > 0 && spec.Rows[0][0] != null && !(spec.Rows[0][0] is DBNull))
                {
                    nominal = D(spec.Rows[0][0]) * 0.0127;
                    tire = (spec.Rows[0][1] is DBNull || spec.Rows[0][2] is DBNull) ? 0 : nominal + (D(spec.Rows[0][1]) / 1000 * D(spec.Rows[0][2]) / 100);
                }
                List<string> notes = new List<string>();
                byte[] fh = CarbinModel.HorizonWheelFromMotorsport2(new Fm2CarbinModel(data), nominal, tire, notes).ToBytes();
                foreach (string n in notes)
                {
                    this.Line("wheel zip: {0}", n);
                }
                return fh;
            }
            return CarbinModelToHorizon.ConvertMotorsport4ToHorizon(new CarbinModel(data, true), null, null).ToBytes();
        }

        #endregion

        #region Thumbnail

        // FH's list picture is 768x288 A8R8G8B8 (884788 bytes): another size (FM2 256x128 DXT5, FM3's) is scaled to the height and
        // centred on that canvas (Fm2Source.ThumbnailToMotorsport4, the picture of the FM2 -> FM4 port; FM4's canvas = FH's).
        private byte[] ThumbnailForHorizon(byte[] data, out string note)
        {
            note = null;
            XdsTexture texture = new XdsTexture(data);
            if (texture.Width == 768 && texture.Height == 288)
            {
                return data;
            }
            byte[] scaled = Fm2Source.ThumbnailToMotorsport4(data);
            note = string.Format(CultureInfo.InvariantCulture, "{0}x{1} rescaled to 768x288 ({2} bytes)", texture.Width, texture.Height, scaled.Length);
            return scaled;
        }

        #endregion

        #region Sound

        // FM3's engine tuning completed with FH's blocks / attributes it lacks (see the class comment); FM3's values stay.
        private byte[] CompleteMotorsport3Tuning(string entry, byte[] data)
        {
            if (!this.Motorsport3Source || !entry.EndsWith("_ET.xml", StringComparison.OrdinalIgnoreCase))
            {
                return data;
            }
            string text = Encoding.UTF8.GetString(data);
            if (text.IndexOf("<DSPScalar", StringComparison.Ordinal) >= 0)
            {
                return data;
            }
            string media = entry.Substring(0, entry.Length - 7);
            string layoutName;
            string layout = this.HorizonTuningLayout(text, out layoutName);
            if (layout == null)
            {
                this.Line("sound: WARNING {0}: FM3 tuning lacks FH's DSP blocks and no complete FH tuning was found; left as is (may be silent when upgraded)", entry);
                return data;
            }
            object cylinders = this.source.Scalar("SELECT c.Number FROM Data_Engine e JOIN List_Cylinders c ON c.CylinderID = e.CylinderID WHERE e.MediaName = ? COLLATE NOCASE", media);
            string number = (cylinders == null) ? null : Convert.ToString(cylinders, CultureInfo.InvariantCulture);
            text = AddMissingAttributes(text, layout, "EngineSettings", number);
            text = AddMissingAttributes(text, layout, "VolumeAdjustments", null);
            int open = layout.IndexOf("<Engine>", StringComparison.Ordinal);
            int close = layout.LastIndexOf("</Engine>", StringComparison.Ordinal);
            int end = text.LastIndexOf("</Engine>", StringComparison.Ordinal);
            if (open < 0 || close < open || end < 0)
            {
                this.Line("sound: WARNING {0}: no <Engine> element, left as is", entry);
                return data;
            }
            string body = layout.Substring(open + 8, close - open - 8);
            MatchCollection blocks = Regex.Matches(body, "\n  <(\\w+)\\b");
            HashSet<string> present = new HashSet<string>(Regex.Matches(text, "\n  <(\\w+)\\b").Cast<Match>().Select(m => m.Groups[1].Value));
            StringBuilder added = new StringBuilder();
            List<string> names = new List<string>();
            for (int i = 0; i < blocks.Count; i++)
            {
                string name = blocks[i].Groups[1].Value;
                if (present.Contains(name))
                {
                    continue;
                }
                int stop = (i + 1 < blocks.Count) ? blocks[i + 1].Index : body.Length;
                added.Append(body.Substring(blocks[i].Index, stop - blocks[i].Index).TrimEnd('\r', '\n'));
                names.Add(name);
            }
            string newline = text.Contains("\r\n") ? "\r\n" : "\n";
            string result = text.Substring(0, end).TrimEnd('\r', '\n') + added.ToString().Replace("\r\n", "\n").Replace("\n", newline) + newline + text.Substring(end);
            try
            {
                new System.Xml.XmlDocument().LoadXml(result.TrimStart('\uFEFF'));
            }
            catch (System.Xml.XmlException exception)
            {
                this.Line("sound: WARNING {0}: completed tuning is not valid XML ({1}), left as is", entry, exception.Message);
                return data;
            }
            this.Line("sound: {0}: FM3 tuning completed with {1}'s blocks it lacks from {2} ({3}; num_cylinders {4}; FM3's values kept)", entry, GameName(this.targetGame), layoutName, string.Join(", ", names.ToArray()), number ?? "from the layout");
            return Encoding.UTF8.GetBytes(result);
        }

        // The FH tuning giving the layout: one of an FH car naming the same harmonic tunings as the FM3 file, else the donor's engine.
        private string HorizonTuningLayout(string fm3Text, out string layoutName)
        {
            layoutName = null;
            string et = Find(Media(this.TargetRoot, "audio", "cars", "Engines"), "EngineTuning.zip");
            if (et == null)
            {
                return null;
            }
            ForzaZip ets = new ForzaZip(et);
            Func<string, string> read = delegate(string engine)
            {
                ForzaZip.Entry e = ets.Entries.FirstOrDefault(x => Eq(Path.GetFileName(x.Name), engine + "_ET.xml"));
                string t = (e == null) ? null : Encoding.UTF8.GetString(ets.Read(e));
                return (t != null && t.IndexOf("<DSPScalar", StringComparison.Ordinal) >= 0) ? t : null;
            };
            HashSet<string> hts = new HashSet<string>(Regex.Matches(fm3Text, "\"([^\"]+_HT\\.xml)\"", RegexOptions.IgnoreCase).Cast<Match>().Select(m => m.Groups[1].Value.ToLowerInvariant()));
            if (hts.Count > 0)
            {
                foreach (object[] r in this.target.Query("SELECT DISTINCT e.MediaName FROM List_UpgradeEngine u JOIN Data_Engine e ON e.EngineID = u.EngineID JOIN Data_Car c ON c.Id = u.Ordinal ORDER BY e.MediaName").Rows)
                {
                    string t = read(S(r[0]));
                    if (t != null && hts.SetEquals(Regex.Matches(t, "\"([^\"]+_HT\\.xml)\"", RegexOptions.IgnoreCase).Cast<Match>().Select(m => m.Groups[1].Value.ToLowerInvariant())))
                    {
                        layoutName = S(r[0]) + "_ET.xml (same harmonic tunings)";
                        return t;
                    }
                }
            }
            string donorEngine = this.DonorEngineMedia();
            string d = (donorEngine == null) ? null : read(donorEngine);
            if (d != null)
            {
                layoutName = donorEngine + "_ET.xml (the donor's engine)";
            }
            return d;
        }

        private string DonorEngineMedia()
        {
            object m = this.target.Scalar("SELECT e.MediaName FROM List_UpgradeEngine u JOIN Data_Engine e ON e.EngineID = u.EngineID WHERE u.Ordinal = ? ORDER BY u.Level LIMIT 1", this.donorId);
            return (m == null) ? null : S(m);
        }

        // <element .../> of the source with the layout's attributes it lacks appended; num_cylinders = the given count (CarPort.Sound).
        private static string AddMissingAttributes(string text, string layout, string element, string cylinders)
        {
            Regex pattern = new Regex("<" + element + "\\b([^>]*?)/>");
            Match own = pattern.Match(text);
            Match model = pattern.Match(layout);
            if (!own.Success || !model.Success)
            {
                return text;
            }
            HashSet<string> have = new HashSet<string>(Regex.Matches(own.Groups[1].Value, "(\\w+)=\"").Cast<Match>().Select(a => a.Groups[1].Value));
            StringBuilder extra = new StringBuilder();
            foreach (Match a in Regex.Matches(model.Groups[1].Value, "(\\w+)=\"([^\"]*)\""))
            {
                string name = a.Groups[1].Value;
                if (have.Contains(name))
                {
                    continue;
                }
                extra.Append(" " + name + "=\"" + ((name == "num_cylinders" && cylinders != null) ? cylinders : a.Groups[2].Value) + "\"");
            }
            return text.Substring(0, own.Index) + "<" + element + own.Groups[1].Value.TrimEnd() + extra + "/>" + text.Substring(own.Index + own.Length);
        }

        // FM2 (fm2sound study 2026-12-12, E:\DEV\fm4dev\DirectPorts\fm2sound): an engine FH has a tuning of keeps FH's (an FH car of that
        // name uses it); every other engine gets FM2's own sound converted (Fm2SoundToNewer): <engine>_ET.xml, role HTs, FSB4 XMA2 banks
        // (FM2's XMA frames, no re-encode) loose in Soundbanks\LOD1. Values FM2 has no place for = FH's median; FM2 has no burbles: the HTs
        // carry FH's most common Burble block (logged). Only when FM2 has nothing for the engine (no DSPTuning: a swap) the donor's engine
        // sound (Data_Engine.MediaName of the car's own engine row set to it). The car model tuning: FH's own of the car, else FM2's ED
        // converted, else the donor's under the car's name.
        private void PortSoundMotorsport2()
        {
            string ta = Media(this.TargetRoot, "audio", "cars");
            string etZip = Find(Path.Combine(ta, "Engines"), "EngineTuning.zip");
            string htZip = Find(Path.Combine(ta, "Engines"), "HarmonicTuning.zip");
            ForzaZip ets = (etZip == null) ? null : new ForzaZip(this.Read(etZip));
            ForzaZip hts = (htZip == null) ? null : new ForzaZip(this.Read(htZip));
            bool etChanged = false, htChanged = false;
            string donorEngine = this.DonorEngineMedia();
            Fm2SoundToNewer converter = new Fm2SoundToNewer();
            converter.Fm2Root = this.SourceRoot;
            converter.Fm2PackRoot = this.PackRoot;
            converter.TargetRoot = this.TargetRoot;
            converter.Target = this.targetGame;
            converter.Banks = Fm2SoundToNewer.BankFormat.Auto;   // FH: FSB4 XMA2
            converter.Log = delegate(string line) { this.Line("{0}", line); };
            foreach (object[] r in this.db.Query("SELECT DISTINCT e.EngineID, e.MediaName FROM List_UpgradeEngine u JOIN Data_Engine e ON e.EngineID = u.EngineID WHERE u.Ordinal = ?", this.carId).Rows)
            {
                string media = S(r[1]);
                bool has = ets != null && ets.Entries.Any(x => Eq(Path.GetFileName(x.Name), media + "_ET.xml"));
                if (has)
                {
                    this.Line("sound: engine {0}: {1}'s own tuning of that name (an {1} car of that name uses it)", media, GameName(this.targetGame));
                    continue;
                }
                Fm2SoundToNewer.Result result = null;
                if (ets != null && hts != null && media != null)
                {
                    try
                    {
                        result = converter.Convert(media, null, media, media);
                    }
                    catch (Exception e)   // no DSPTuning for this engine (an FM2 swap), or a file that does not parse
                    {
                        this.Line("sound: FM2's sound of engine {0} not converted ({1})", media, e.Message);
                    }
                }
                if (result != null)
                {
                    foreach (KeyValuePair<string, byte[]> kv in result.EngineTunings)
                    {
                        Put(ets, kv.Key, kv.Value);
                    }
                    foreach (KeyValuePair<string, byte[]> kv in result.HarmonicTunings)
                    {
                        Put(hts, kv.Key, kv.Value);
                    }
                    foreach (KeyValuePair<string, byte[]> kv in result.SoundBanks)
                    {
                        this.Write(Path.Combine(Path.Combine(this.TargetRoot, result.BankFolder), kv.Key), kv.Value);
                    }
                    etChanged = htChanged = true;
                    this.Line("sound: engine {0}: FM2's own engine sound ({1} HTs, {2} FSB4 banks in {3}); burbles: FM2 has none, the HTs carry {4}'s most common Burble block",
                        media, result.HarmonicTunings.Count, result.SoundBanks.Count, result.BankFolder, GameName(this.targetGame));
                    continue;
                }
                long shared = L(this.db.Scalar("SELECT count(DISTINCT u.Ordinal) FROM List_UpgradeEngine u WHERE u.EngineID = ? AND u.Ordinal <> ?", r[0], this.carId));
                if (donorEngine == null || shared > 0)
                {
                    this.Line("sound: WARNING FM2 has nothing to convert and {0} has no tuning {1}_ET.xml: the car may be silent", GameName(this.targetGame), media);
                    continue;
                }
                this.db.Execute("UPDATE Data_Engine SET MediaName = ? WHERE EngineID = ?", donorEngine, r[0]);
                this.Line("sound: engine {0} ({1}): FM2 has nothing to convert, plays the donor's engine sound {2} (Data_Engine.MediaName = {2}; change it with Change Car Sound)", r[0], media, donorEngine);
            }
            if (etChanged)
            {
                this.SaveSoundZip(ets, etZip);
            }
            if (htChanged)
            {
                this.SaveSoundZip(hts, htZip);
            }
            // the car model tuning: FH's own of the car, else FM2's ED converted, else the donor's under the car's name
            string cmtZip = Find(ta, "CarModelTuning.zip");
            if (cmtZip != null)
            {
                ForzaZip cmt = new ForzaZip(this.Read(cmtZip));
                ForzaZip.Entry own = cmt.Entries.FirstOrDefault(x => Eq(Path.GetFileName(x.Name), this.carName + "_CMT.xml"));
                ForzaZip.Entry like = cmt.Entries.FirstOrDefault(x => Eq(Path.GetFileName(x.Name), this.donorMedia + "_CMT.xml"));
                if (own == null)
                {
                    byte[] converted = null;
                    try
                    {
                        converted = converter.CarModelTuning(this.MediaName, this.carName);
                    }
                    catch (Exception e)
                    {
                        this.Line("sound: FM2's ED of {0} not converted ({1})", this.MediaName, e.Message);
                    }
                    ForzaZip.Entry dirOf = like ?? cmt.Entries.FirstOrDefault(x => x.Name.EndsWith("_CMT.xml", StringComparison.OrdinalIgnoreCase));
                    string dir = (dirOf == null) ? "" : Path.GetDirectoryName(dirOf.Name.Replace('/', '\\')).Replace('\\', '/');
                    if (converted != null || like != null)
                    {
                        cmt.Add((dir.Length > 0 ? dir + "/" : "") + this.carName + "_CMT.xml", converted ?? cmt.Read(like));
                        this.SaveSoundZip(cmt, cmtZip);
                        this.Line(converted != null ? "sound: CarModelTuning {0}_CMT.xml = FM2's ED converted" : "sound: CarModelTuning {0}_CMT.xml = the donor {1}'s (FM2 has no ED)", this.carName, this.donorMedia);
                    }
                }
            }
        }

        // Adds or replaces an entry, in the folder of the zip's other entries of that kind (FH zips may keep a sub folder).
        private static void Put(ForzaZip zip, string name, byte[] data)
        {
            ForzaZip.Entry have = zip.Entries.FirstOrDefault(x => Eq(Path.GetFileName(x.Name), name));
            if (have != null)
            {
                zip.Replace(have, data);
                return;
            }
            string suffix = name.Substring(name.LastIndexOf('_'));
            ForzaZip.Entry like = zip.Entries.FirstOrDefault(x => x.Name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
            string dir = (like == null) ? "" : Path.GetDirectoryName(like.Name.Replace('/', '\\')).Replace('\\', '/');
            zip.Add((dir.Length > 0 ? dir + "/" : "") + name, data);
        }

        private void SaveSoundZip(ForzaZip zip, string path)
        {
            string output = this.Out(path);
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            zip.Save(output);
            this.changedZips.Add(path);
        }

        #endregion
    }
}
