namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Text;
    using System.Text.RegularExpressions;

    // Brings a car from Forza Motorsport 4 into Forza Motorsport 3 (docs/PORT_FM4_TO_FM3.md). Everything is written under
    // OutputRoot (a copy of the FM3 folder's Media layout: the car and wheel zips, gamedb.slt, the string tables, zipmanifest.xml),
    // never into the FM3 folder itself; copying that tree over a FM3 DEV folder is the install.
    //  - model     CarbinModel.ConvertMotorsport4ToMotorsport3; brakes lose the _lod0 suffix; textures through Fm3Textures;
    //  - database  the car's rows (shared columns from FM4, the others from a FM3 donor car's row of the table), Data_Car on
    //              the donor's row (GaugeID, FM3-only columns), PI mapped to the FM3 scale; engines, drivetrains and wheels FM3
    //              already has (same Id and MediaName) are FM3's own, an FM4-only engine or drivetrain becomes the donor's;
    //  - strings   DisplayName and ModelShort in FM3's Data_Car.str tables (new key above the table's largest).
    public partial class CarPortToFm3
    {
        public string SourceRoot;       // FM4 game folder
        public string PackRoot;         // optional: a staged FM4 DLC pack (DlcSource.Stage + Materialize) whose rows, files and strings come first, the FM4 folder filling in the rest
        public string TargetRoot;       // FM3 game folder (read: database, strings, donor files)
        public string OutputRoot;       // where the result goes (required)
        public string MediaName;        // the FM4 car
        public string DonorMediaName;   // a FM3 car whose rows and zip headers are the templates (default: the same car in FM3, else the first FM3 car with a zip)
        public string SoundDonorMediaName;   // an FM3 car whose engine and model tuning files the car takes (default: the same car in FM3, else the donor)
        public string RenameTo;         // the car's name in FM3 (default: MediaName, with _FM4 added when FM3 has a car of that name)
        public bool AllowFm4OnlyDash;   // port a dash that uses properties no FM3 dash has (default: such a dash is left out, GaugeID -1)
        // The window's choices, as the FM4 window's (user 2026-11-22: FM3's car tables are FM4's):
        public bool Arcade = true;      // Data_Car.IsArcade (before: the template's value)
        public long? MakeId;            // an FM3 make (List_CarMake.ID, also one just created in OutputRoot) instead of the car's own
        public long? Price;             // Data_Car.BaseCost (credits) chosen in the window; null = the car's own
        public bool DigitalGauge;       // the program's gauge (Service\\DigitalGauge) for a car without a dash of its own
        public string ColoursFrom;      // an FM3 car whose colour list (Combo_Colors) the car takes, chosen in the window; null = its own
        public long? ChosenCarId;       // the DLC window's First car id (the next free one from it); null = the first free id
        // The Upgrades tab's choices (docs/PORT_PARITY.md D3) in Fixes, the FM4 window's keys: swapdel:<engine> (a source swap left
        // out) and drive (RWD / AWD / FWD) are applied here only for an FM4 car (UpgradeChoicesHere); an FH / FM2 car gets them in
        // its FM4-form step (CarPort). fm3swapadd:<engine> (an FM3 engine added as a swap, value: price) is always applied here.
        public bool UpgradeChoicesHere;
        public const string Fm3SwapAddKey = "fm3swapadd:";
        // (No brake choice here: the generic brakes and their angles are written by the FM4-form step with the model, CarPort.Brakes;
        // an FM4 car keeps its own brakes and angles.)
        public readonly StringBuilder Report = new StringBuilder();

        private SqliteDatabase source;
        private ForzaGame sourceGame;   // Motorsport4, or Horizon1 / Horizon2 read directly
        private SqliteDatabase target;
        private long carId;
        private long donorId;
        private bool inFm3;   // FM3 already has a car of this MediaName (read before the port writes its rows)
        public CarPort.BrakeChoice Brakes;   // FH traffic car: the generic brakes chosen in the window (null = by the car's own data)
        private bool cockpitFromLod1;   // FH traffic car: its _cockpit was rebuilt from LOD 1 (CarPort.HorizonTrafficModels)
        private string carName;
        private string donorZip;
        private readonly List<string> newZips = new List<string>();
        private readonly List<string> changedZips = new List<string>();
        private readonly List<long> wheelIds = new List<long>();
        private readonly Dictionary<string, HashSet<long>> takenElsewhere = new Dictionary<string, HashSet<long>>(StringComparer.OrdinalIgnoreCase);   // owner table -> ids of the other databases (OtherDatabases)

        // An id of owner (Data_Engine / Data_Drivetrain / List_Wheels) used in another database the car will meet: the other FM3 folder
        // (DEV / clean) or an FM3 package in Xenia.
        private bool TakenElsewhere(string owner, long id)
        {
            HashSet<long> ids;
            return this.takenElsewhere.TryGetValue(owner, out ids) && ids.Contains(id);
        }

        // The next id of owner free in the target and in every other database.
        private long FreeId(string owner, string key)
        {
            long fresh = DbIds.Next(this.target, owner, key, ForzaGame.Motorsport3);
            while (this.TakenElsewhere(owner, fresh) || Convert.ToInt64(this.target.Scalar("SELECT count(*) FROM " + SqliteDatabase.Quote(owner) + " WHERE " + SqliteDatabase.Quote(key) + " = ?", fresh), CultureInfo.InvariantCulture) > 0)
            {
                fresh++;
            }
            return fresh;
        }

        public void Run()
        {
            if (string.IsNullOrEmpty(this.OutputRoot))
            {
                throw new InvalidOperationException("OutputRoot is required: the FM3 folder is not written.");
            }
            this.sourceGame = GameInfo.Detect(this.SourceRoot);
            // FH1 / FH2 read directly (direct ports, user rule 2026-12-10: no port through FM4; docs/DIRECT_PORTS.md phase 3; the FM3
            // window sends FH cars here since step 7, 2026-12-11).
            bool horizon = this.sourceGame == ForzaGame.Horizon1 || this.sourceGame == ForzaGame.Horizon2;
            // FM2 game folder read directly too (direct ports, fm2tofm3 prototype 2026-12-12): CarPortToFm3.Motorsport2.cs.
            bool motorsport2 = this.IsMotorsport2Source;
            if ((this.sourceGame != ForzaGame.Motorsport4 && !horizon && !motorsport2) || GameInfo.Detect(this.TargetRoot) != ForzaGame.Motorsport3)
            {
                throw new InvalidOperationException("The source must be a Forza Motorsport 4, Forza Horizon or Forza Motorsport 2 folder and the target a Forza Motorsport 3 folder.");
            }
            System.Diagnostics.Stopwatch lap = System.Diagnostics.Stopwatch.StartNew();
            List<KeyValuePair<string, double>> times = new List<KeyValuePair<string, double>>();
            if (!motorsport2)
            {
                this.source = SqliteDatabase.FromBytes(File.ReadAllBytes(this.Db(this.SourceRoot)));
                if (this.PackRoot != null && File.Exists(this.Db(this.PackRoot)))     // the second disc's packages hold files only
                {
                    DlcSource.MergeRows(this.source, this.Db(this.PackRoot));
                }
            }
            this.target = SqliteDatabase.FromBytes(File.ReadAllBytes(this.Read(this.Db(this.TargetRoot))));
            Lap(lap, times, "open databases");
            try
            {
                if (motorsport2)
                {
                    // An FM2 car's rows in FM3's form: FM3's database with the FM3 donor's row renamed to the car, then the FM2 values
                    // put on it after the renumbering (Motorsport2Data). No FM4 database anywhere.
                    this.ChooseDonor();
                    this.carName = this.RenameTo ?? this.MediaName;
                    if (this.RenameTo == null && (this.target.Scalar("SELECT Id FROM Data_Car WHERE MediaName = ? COLLATE NOCASE", this.MediaName) != null || DlcCatalog.PackOf(ForzaGame.Motorsport3, this.MediaName) != null))
                    {
                        this.carName = CarPortViaFm4.Renamed(this.MediaName, "_FM2");   // _FM2 as the FM4 window and the old chain
                    }
                    this.source = this.Motorsport2SourceDatabase();
                }
                long sourceId = Convert.ToInt64(this.Need(this.source.Scalar("SELECT Id FROM Data_Car WHERE MediaName = ? COLLATE NOCASE", motorsport2 ? this.carName : this.MediaName), "the source database has no car " + this.MediaName));
                this.ChooseDonor();
                this.carName = this.RenameTo ?? this.MediaName;
                this.inFm3 = this.target.Scalar("SELECT Id FROM Data_Car WHERE MediaName = ? COLLATE NOCASE", this.MediaName) != null;
                if (this.RenameTo == null && (this.target.Scalar("SELECT Id FROM Data_Car WHERE MediaName = ? COLLATE NOCASE", this.MediaName) != null || DlcCatalog.PackOf(ForzaGame.Motorsport3, this.MediaName) != null))   // also a car of FM3's second disc or DLC
                {
                    this.carName = horizon ? CarPortViaFm4.Renamed(this.MediaName, "_FH") : motorsport2 ? CarPortViaFm4.Renamed(this.MediaName, "_FM2") : this.MediaName + "_FM4";   // _FH / _FM2 as the FM4 window and the old chain
                }
                DbIds.PackContent = null;
                this.carId = DbIds.Next(this.target, "Data_Car", "Id", ForzaGame.Motorsport3);
                if (this.ChosenCarId.HasValue && this.ChosenCarId.Value > 0 && !DbIds.Taken(this.target, this.ChosenCarId.Value))
                {
                    this.carId = this.ChosenCarId.Value;   // the pack's First car id (the checks below still move it off a taken id)
                }
                while (DbIds.Taken(this.target, this.carId) || (this.carId != sourceId && Convert.ToInt64(this.source.Scalar("SELECT count(*) FROM Data_Car WHERE Id = ?", this.carId)) > 0))
                {
                    this.carId++;   // the id is also written into a copy of FM4's database: it must not be another FM4 car's (id 1314 is the McLaren F1)
                }
                // The car id must also be free where the car will meet other cars: the game folder Xenia plays (FM3_Extracted_DEV,
                // with cars installed there) and the FM3 packages in Xenia. A pack built against the clean FM3 took 1712, the id of
                // a Veyron installed in the DEV folder: the merge failed and neither pack car showed (user 2026-11-21).
                List<SqliteDatabase> others = this.OtherDatabases();
                // The target too, at every step: with a First car id two cars of a pack both moved up to 1321, the second one over the
                // first (seen 2027-01-02).
                while (DbIds.Taken(this.target, this.carId) || others.Exists(delegate(SqliteDatabase db) { return DbIds.Taken(db, this.carId); })
                    || (this.carId != sourceId && Convert.ToInt64(this.source.Scalar("SELECT count(*) FROM Data_Car WHERE Id = ?", this.carId)) > 0))
                {
                    this.carId++;
                }
                // The engine, drivetrain and wheel ids of those databases too: a copied one must not take them (MoveOutOfGameRange,
                // PortWheel). Two packs built one after the other gave their FM2 cars the same engines 1641.. and wheels 12345..
                // (user 2026-11-22).
                HashSet<long> carsElsewhere = new HashSet<long>();
                foreach (SqliteDatabase db in others)
                {
                    if (DbIds.HasTable(db, "Data_Car"))
                    {
                        foreach (object[] row in db.Query("SELECT Id FROM Data_Car").Rows)
                        {
                            carsElsewhere.Add(Convert.ToInt64(row[0], CultureInfo.InvariantCulture));
                        }
                    }
                    foreach (string[] owner in new string[][] { new string[] { "Data_Engine", "EngineID" }, new string[] { "Data_Drivetrain", "DrivetrainID" }, new string[] { "List_Wheels", "ID" } })
                    {
                        if (!DbIds.HasTable(db, owner[0]))
                        {
                            continue;
                        }
                        HashSet<long> ids;
                        if (!this.takenElsewhere.TryGetValue(owner[0], out ids))
                        {
                            ids = new HashSet<long>();
                            this.takenElsewhere[owner[0]] = ids;
                        }
                        foreach (object[] row in db.Query("SELECT " + owner[1] + " FROM " + owner[0]).Rows)
                        {
                            if (row[0] != null && !(row[0] is DBNull))
                            {
                                ids.Add(Convert.ToInt64(row[0], CultureInfo.InvariantCulture));
                            }
                        }
                    }
                    db.Dispose();
                }
                while (true)
                {
                    try
                    {
                        DbIds.RenumberCar(SqliteDatabase.FromBytes(this.source.ToBytes()), sourceId, this.carId);
                        break;
                    }
                    catch (Exception e)
                    {
                        // UNIQUE: a row of a car the source game does not have (FH1 and FH2 keep CameraOverrides 1216.., the first ids
                        // free in an FM3 without packages)
                        if (e.Message.IndexOf("is already used", StringComparison.Ordinal) < 0 && e.Message.IndexOf("UNIQUE constraint failed", StringComparison.Ordinal) < 0)
                        {
                            throw;
                        }
                        do
                        {
                            this.carId++;   // rows of other FM4 cars already sit on this id range in the tables keyed by car
                        }
                        while (carsElsewhere.Contains(this.carId) || DbIds.Taken(this.target, this.carId) || Convert.ToInt64(this.source.Scalar("SELECT count(*) FROM Data_Car WHERE Id = ?", this.carId)) > 0);
                    }
                }
                this.donorId = Convert.ToInt64(this.donorDb.Scalar("SELECT Id FROM Data_Car WHERE MediaName = ? COLLATE NOCASE", this.DonorMediaName));
                this.source.Execute("UPDATE Data_Car SET MediaName = ? WHERE Id = ?", this.carName, sourceId);
                this.Line("car {0} ported as {1}: FM3 id {2} (" + this.SourceGameName + " id {3}), donor {4} (id {5})", this.MediaName, this.carName, this.carId, sourceId, this.DonorMediaName, this.donorId);
                foreach (string line in DbIds.RenumberCar(this.source, sourceId, this.carId))
                {
                    this.Line("  {0}", line);
                }
                if (motorsport2)
                {
                    this.Motorsport2Data();   // the FM2 car's own values on its FM3-form rows (after the renumbering: the ids are the car's)
                }
                Lap(lap, times, "setup (donor, ids against the installed packs, renumbering)");
                this.PortDatabase();
                Lap(lap, times, "database");
                this.PortStrings();
                Lap(lap, times, "strings");
                this.PortThumbnail();
                Lap(lap, times, "thumbnail");
                this.BuildCarZip();
                Lap(lap, times, "car zip");
                this.PortSound();
                Lap(lap, times, "sound");
                this.BuildWheelZips();
                Lap(lap, times, "wheel zips");
                this.CheckDatabase();
                Lap(lap, times, "database check");
                this.Write(this.Db(this.TargetRoot), this.target.ToBytes());
                Lap(lap, times, "write database");
                this.UpdateManifest();
                Lap(lap, times, "manifest");
                this.Line("done: {0}", this.OutputRoot);
                this.Times(times);
            }
            finally
            {
                this.source.Dispose();
                this.target.Dispose();
            }
        }

        #region Database

        private void PortDatabase()
        {
            Dictionary<string, List<string>> from = DbIds.Schema(this.source);
            Dictionary<string, List<string>> to = DbIds.Schema(this.target);
            string[] carColumns = { "Ordinal", "CarId", "CarID", "CarOrdinal" };
            int tables = 0;
            int rows = 0;
            foreach (KeyValuePair<string, List<string>> table in to)
            {
                List<string> sourceColumns;
                if (!from.TryGetValue(table.Key, out sourceColumns) || table.Key == "Data_Car" || Array.IndexOf(NotCopied, table.Key) >= 0)
                {
                    continue;
                }
                string column = null;
                foreach (string name in carColumns)
                {
                    if (Has(table.Value, name) && Has(sourceColumns, name))
                    {
                        column = name;
                        break;
                    }
                }
                bool body = column == null && (table.Key.StartsWith("List_UpgradeCarBody", StringComparison.Ordinal) || table.Key == "Data_CarBody") && table.Value.Count > 0 && table.Value[0] == "Id";
                if (column == null && !body)
                {
                    continue;
                }
                string where = body ? "Id / 1000 = " + this.carId : SqliteDatabase.Quote(column) + " = " + this.carId;
                string donorWhere = body ? "Id / 1000 = " + this.donorId : SqliteDatabase.Quote(column) + " = " + this.donorId;
                int copied = this.CopyRows(table.Key, sourceColumns, table.Value, where, donorWhere, true);
                if (copied > 0)
                {
                    tables++;
                    rows += copied;
                }
            }
            this.Line("database: {0} rows in {1} car tables + Data_Car", rows, tables);
            if (this.UpgradeChoicesHere)
            {
                this.RemoveSwaps();
            }
            this.EnginesAndDrivetrains(from, to);
            this.AddFm3Swaps();
            this.Dangling(from, to);
            this.PortCarRow(from["Data_Car"], to["Data_Car"]);
            this.ApplyColours();
            if (this.UpgradeChoicesHere)
            {
                this.DriveConversion();     // after the car's row: the conversion reads its engine placement
            }
            this.PortWheel(from, to);
            if (this.IsMotorsport2Source)
            {
                // FM2: the camera rows are the FM3 donor's (FM3's own meaning), the FM4 -> FM3 handling rules do not apply; FM3's game
                // constants instead (Motorsport2Constants), then the class and the suspension by FM3 class from FM2's scale.
                this.Motorsport2Constants();
                this.Motorsport2Positions();
                this.Motorsport2ArcadeLevel();
                this.ComputePerformance();
                this.TuneSuspensionFromMotorsport2();
                return;
            }
            this.CockpitCamera();
            this.TuneForMotorsport3();
            this.ComputePerformance();
            if (this.IsHorizonSource)
            {
                this.TuneSuspensionByMotorsport3Class();
            }
            this.GenericUpgrades();     // R32: an FH traffic car's stock-only parts get the generic levels (CarUpgrades)
        }

        // The colour list of an FM3 car chosen in the window, as the FM4 port (CarPort.PortColours): tint, metallic and colour class are that
        // car's, the textures the ported car's nodamage.tga / damage.tga (2090 of FM3's 2278 rows). FM3's tables have no ID column. The
        // source's stripes, by colour sequence, go with its colours.
        private void ApplyColours()
        {
            if (string.IsNullOrEmpty(this.ColoursFrom))
            {
                return;
            }
            object from = this.target.Scalar("SELECT Id FROM Data_Car WHERE MediaName = ? COLLATE NOCASE", this.ColoursFrom);
            SqliteDatabase.Result rows = (from == null) ? null : this.target.Query("SELECT Sequence, Metallic, RGB, ColorClassId FROM Combo_Colors WHERE Ordinal = ? ORDER BY Sequence", from);
            if (rows == null || rows.Rows.Count == 0)
            {
                this.Line("WARNING colours: {0} has none in FM3; the source's kept", this.ColoursFrom);
                return;
            }
            object before = this.target.Scalar("SELECT count(*) FROM Combo_Colors WHERE Ordinal = ?", this.carId);
            this.target.Execute("DELETE FROM Combo_Colors WHERE Ordinal = ?", this.carId);
            if (DbIds.HasTable(this.target, "Combo_Colors_Exceptions"))
            {
                this.target.Execute("DELETE FROM Combo_Colors_Exceptions WHERE Ordinal = ?", this.carId);
            }
            foreach (object[] row in rows.Rows)
            {
                this.target.Execute("INSERT INTO Combo_Colors (Ordinal, Sequence, Metallic, RGB, BaseTexture, DamageTexture, ColorClassId) VALUES (?, ?, ?, ?, 'nodamage.tga', 'damage.tga', ?)", this.carId, row[0], row[1], row[2], row[3]);
            }
            this.Line("colours: {0} of {1} (the window's choice) instead of the source's {2}", rows.Rows.Count, this.ColoursFrom, before);
        }

        // Springs, dampers and anti-roll bars of an FH car (FH's are on FM4's scale: equal on 100 % of the cars FH1 / FH2 and FM4 share)
        // by FM3's OWN class (user 2026-12-11): the class Fm3Perf just stored (its PI reads no spring, damper or bar, so the order is
        // safe; it matches FM3's database class on 313 of 315 cars), with the ratios refitted per FM3 class on the 315 cars FM3 and
        // FM4 share (E:\DEV\fm4dev\DirectPorts\fm3class: same definition as the FM4-class tables, upper median FM4 / FM3 of the stock
        // rows; that definition gives the FM4-class constants exactly). No FM4 class, no FM4 PI at port time.
        // FM3 class:                                                     F      E      D      C      B      A      S      R3     R2     R1
        private static readonly double[] Fm3SpringRatio = { 0.748, 0.748, 0.805, 0.805, 0.857, 0.903, 0.903, 0.941, 0.842, 1.0 };
        private static readonly double[] Fm3BumpRatio = { 1.153, 1.153, 1.196, 1.196, 1.235, 1.267, 1.267, 1.293, 1.193, 1.333 };
        private static readonly double[] Fm3ReboundRatio = { 0.865, 0.865, 0.897, 0.897, 0.926, 0.95, 0.95, 0.97, 0.895, 1.0 };
        private static readonly double[] Fm3SwayFrontRatio = { 1.044, 1.044, 1.124, 1.124, 1.197, 1.197 };   // FM3 has bar rows F..A only
        private static readonly double[] Fm3SwayRearRatio = { 0.851, 0.851, 0.916, 0.916, 0.976, 0.976 };

        private void TuneSuspensionByMotorsport3Class()
        {
            object cls = this.target.Scalar("SELECT ClassID FROM Data_Car WHERE Id = ?", this.carId);
            if (cls == null || cls is DBNull)
            {
                this.Line("  WARNING FM3 handling: no class for the car, springs, dampers and bars left on FH's scale");
                return;
            }
            int c = (int) Math.Max(0, Math.Min(9, Convert.ToInt64(cls, CultureInfo.InvariantCulture)));
            this.TuneSuspension(c, Fm3SpringRatio, Fm3BumpRatio, Fm3ReboundRatio, Fm3SwayFrontRatio, Fm3SwayRearRatio, "FM3 class");
        }

        // Spring rates, dampers and anti-roll bars of the car's rows divided by the class ratios (FM4 scale -> FM3 scale).
        private void TuneSuspension(int c, double[] springs, double[] bumps, double[] rebounds, double[] swayFront, double[] swayRear, string kind)
        {
            long low = this.carId * 1000;
            long high = low + 999;
            double spring = 1 / springs[c];
            double bump = 1 / bumps[c];
            double rebound = 1 / rebounds[c];
            this.target.Execute(CarPort.ScaleSql("List_SpringDamperPhysics", "SpringRate", "SpringDamperPhysicsID"), spring, spring, spring, low, high);
            this.target.Execute(CarPort.ScaleSql("List_SpringDamperPhysics", "DampenBumpRate", "SpringDamperPhysicsID"), bump, bump, bump, low, high);
            this.target.Execute(CarPort.ScaleSql("List_SpringDamperPhysics", "DampenReboundRate", "SpringDamperPhysicsID"), rebound, rebound, rebound, low, high);
            this.Line("  FM3 handling: spring rates / {0}, dampers bump / {1}, rebound / {2} ({3} {4})", springs[c], bumps[c], rebounds[c], kind, c);
            if (c < swayFront.Length)
            {
                double front = 1 / swayFront[c];
                double rear = 1 / swayRear[c];
                this.target.Execute(CarPort.ScaleSql("List_AntiSwayPhysics", "SwaybarStiffness", "AntiSwayPhysicsID"), front, front, front, low, low + 99);
                this.target.Execute(CarPort.ScaleSql("List_AntiSwayPhysics", "SwaybarStiffness", "AntiSwayPhysicsID"), rear, rear, rear, low + 100, low + 199);
                this.Line("  FM3 handling: anti-roll bars front / {0}, rear / {1}", swayFront[c], swayRear[c]);
            }
            else
            {
                this.Line("  FM3 handling: anti-roll bars left as they are ({0} {1}: ratios known for classes 0-{2})", kind, c, swayFront.Length - 1);
            }
        }


        // FM4 handling values on FM3's scale: the inverse of CarPort.TuneMotorsport3Handling, whose rules were measured on the 315 cars both
        // games share. CMHeight - stock ride height, spring rates, dampers and anti-roll bars / the FM4 class ratio, steering angle / 1.2,
        // angular velocities 105 -> 70 / 140, ABS release and braking friction back, chassis friction scales, no camber change.
        private void TuneForMotorsport3()
        {
            long low = this.carId * 1000;
            long high = low + 999;
            object ride = this.target.Scalar("SELECT avg(p.DefRideHeight) FROM List_UpgradeSpringDamper u JOIN List_SpringDamperPhysics p ON p.SpringDamperPhysicsID IN (u.FrontSpringDamperPhysicsID, u.RearSpringDamperPhysicsID) WHERE u.Ordinal = ? AND u.IsStock = 1", this.carId);
            object cls = this.source.Scalar("SELECT ClassID FROM Data_Car WHERE Id = ?", this.carId);
            if (ride != null && !(ride is DBNull))
            {
                double height = Convert.ToDouble(ride, CultureInfo.InvariantCulture);
                this.target.Execute("UPDATE List_UpgradeCarBodyWeight SET CMHeight = round(CMHeight - ?, 4) WHERE CarBodyID BETWEEN ? AND ?", height, low, high);
                this.Line("  FM3 handling: CMHeight - stock ride height {0:0.000} m", height);
            }
            if (cls != null && !(cls is DBNull) && !this.IsHorizonSource)
            {
                // FM4 source: its ClassID is FM4's class, the key of the ratios measured FM3 -> FM4.
                int c = (int) Math.Max(0, Math.Min(9, Convert.ToInt64(cls, CultureInfo.InvariantCulture)));
                this.TuneSuspension(c, CarPort.SpringClassRatio, CarPort.DamperBumpRatio, CarPort.DamperReboundRatio, CarPort.SwayFrontRatio, CarPort.SwayRearRatio, "FM4 class");
            }
            this.target.Execute("UPDATE Data_Car SET SteerMaxAngle = round(SteerMaxAngle / 1.2, 4), SteerMaxAngVelTurning = CASE WHEN SteerMaxAngVelTurning = 105 THEN 70 ELSE SteerMaxAngVelTurning END, "
                + "SteerMaxAngVelStraighten = CASE WHEN SteerMaxAngVelStraighten = 105 THEN 140 ELSE SteerMaxAngVelStraighten END, SteerAngVelCountersteer = CASE WHEN SteerAngVelCountersteer = 105 THEN 140 ELSE SteerAngVelCountersteer END WHERE Id = ?", this.carId);
            this.target.Execute("UPDATE List_UpgradeBrakes SET ReleasePointABSRearFullSteer = CASE WHEN ReleasePointABSRearFullSteer = 0.75 THEN 1 ELSE ReleasePointABSRearFullSteer END, "
                + "GameFrictionScaleBraking = CASE round(GameFrictionScaleBraking, 4) WHEN 1.0025 THEN 1.01 WHEN 1.005 THEN 1.03 WHEN 1.01 THEN 1.05 ELSE GameFrictionScaleBraking END WHERE Ordinal = ? AND IsStock = 1", this.carId);
            // FM3 has one friction scale per axle where FM4 has lateral and longitudinal (equal): FM4's deficit from 1 is 0.7 x FM3's on the front,
            // and the rear is half the front's deficit where FM3's rear is 1.
            foreach (object[] row in this.source.Query("SELECT Id, FrontLatFrictionScale, RearLatFrictionScale FROM List_UpgradeCarBodyChassisStiffness WHERE CarbodyId BETWEEN ? AND ?", low, high).Rows)
            {
                double front4 = Convert.ToDouble(row[1], CultureInfo.InvariantCulture);
                double rear4 = Convert.ToDouble(row[2], CultureInfo.InvariantCulture);
                double front3 = 1 - ((1 - front4) / 0.7);
                double rear3 = (Math.Abs(rear4 - (1 - ((1 - front4) / 2))) < 0.0026) ? 1 : 1 - ((1 - rear4) / 0.7);
                this.target.Execute("UPDATE List_UpgradeCarBodyChassisStiffness SET FrontFrictionScale = ?, RearFrictionScale = ? WHERE Id = ?", Math.Round(front3, 3), Math.Round(rear3, 3), row[0]);
            }
            this.target.Execute("UPDATE List_SpringDamperPhysics SET CamberChangeRatioCompression = 0, CamberChangeRatioExpansion = 0 WHERE SpringDamperPhysicsID BETWEEN ? AND ? AND SuspensionPhysicsTypeID = 0 AND CamberChangeRatioCompression = 0.25 AND CamberChangeRatioExpansion = 0.25", low, high);
            this.Line("  FM3 handling: steering angle / 1.2, angular velocities 70 / 140, ABS release 1, braking friction scale, chassis friction scales and camber change back to FM3's");
        }

        // The eye is the same point in both games, measured from a different one: FM4's CarPartPositions part 9 (steering wheel) plus
        // CameraOverrides.CamCockpitOffset, FM3's part 4 plus the offset (over the 315 cars both games share the two eyes differ by
        // 0.3 cm mean, 0.7 cm in X, 3 cm in Y, 8 cm in Z). An all-zero FM4 offset means the game's default (0, 0.21, -0.51).
        private void CockpitCamera()
        {
            SqliteDatabase.Result wheel = this.source.Query("SELECT PartPosX, PartPosY, PartPosZ FROM CarPartPositions WHERE Ordinal = ? AND PartId = 9", this.carId);
            SqliteDatabase.Result reference = this.target.Query("SELECT PartPosX, PartPosY, PartPosZ FROM CarPartPositions WHERE Ordinal = ? AND PartId = 4", this.carId);
            SqliteDatabase.Result offset = this.source.Query("SELECT CamCockpitOffsetX, CamCockpitOffsetY, CamCockpitOffsetZ FROM CameraOverrides WHERE CarId = ?", this.carId);
            if (wheel.Rows.Count == 0 || reference.Rows.Count == 0 || offset.Rows.Count == 0)
            {
                this.Line("  cockpit camera: no part 9, part 4 or CameraOverrides row, left as copied");
                return;
            }
            double[] eye = new double[3];
            double[] fromFm4 = new double[3];
            for (int i = 0; i < 3; i++)
            {
                fromFm4[i] = Convert.ToDouble(offset.Rows[0][i], CultureInfo.InvariantCulture);
            }
            if (fromFm4[0] == 0 && fromFm4[1] == 0 && fromFm4[2] == 0)
            {
                fromFm4 = new double[] { 0, 0.21, -0.51 };
            }
            for (int i = 0; i < 3; i++)
            {
                eye[i] = Math.Round(Convert.ToDouble(wheel.Rows[0][i], CultureInfo.InvariantCulture) + fromFm4[i] - Convert.ToDouble(reference.Rows[0][i], CultureInfo.InvariantCulture), 4);
            }
            this.target.Execute("UPDATE CameraOverrides SET CamCockpitOffsetX = ?, CamCockpitOffsetY = ?, CamCockpitOffsetZ = ? WHERE CarId = ?", eye[0], eye[1], eye[2], this.carId);
            this.Line("  cockpit camera: FM4 part 9 + offset ({0}, {1}, {2}) -> FM3 part 4 + offset ({3}, {4}, {5})", fromFm4[0], fromFm4[1], fromFm4[2], eye[0], eye[1], eye[2]);
        }

        // FM3's own database rules on what this port changed (DbIntegrity with FM3's relation map and id limits): a row that
        // points at nothing, or a key inside FM3's own range (the base game's and its packages'), is what made the Horizon
        // 458s crash when bought (2026-11-21). Reported, never fatal: the result is written either way.
        private void CheckDatabase()
        {
            try
            {
                using (SqliteDatabase before = SqliteDatabase.FromBytes(File.ReadAllBytes(this.Read(this.Db(this.TargetRoot)))))
                {
                    DbIntegrity.Result result = DbIntegrity.Compare(before, this.target, ForzaGame.Motorsport3, null, false);
                    List<string> lines = new List<string>(result.Errors);
                    lines.AddRange(result.Warnings);
                    if (lines.Count == 0)
                    {
                        this.Line("database check (FM3's rules): the car's rows point at rows that exist and no key is inside FM3's own range");
                        return;
                    }
                    this.Line("WARNING database check (FM3's rules): {0} thing(s) not regular, the car may crash in game:", lines.Count);
                    for (int i = 0; i < lines.Count && i < 12; i++)
                    {
                        this.Line("  {0}", lines[i]);
                    }
                    if (lines.Count > 12)
                    {
                        this.Line("  ... and {0} more of the same kind", lines.Count - 12);
                    }
                }
            }
            catch (Exception e)
            {
                this.Line("database check (FM3's rules): not run, {0}", e.Message);
            }
        }

        // Rows of FM4's career (the events a car races in) mean nothing in FM3; CarExceptions is FM4's own.
        private static readonly string[] NotCopied = { "EventParticipants", "CarExceptions" };

        // What the copied rows point at that FM3 lacks: an aero set (FM4's rear wing) is added from FM4, a tire compound FM3 has not
        // (FM4's drag tires) is dropped with its upgrade row.
        private void Dangling(Dictionary<string, List<string>> from, Dictionary<string, List<string>> to)
        {
            // Every table of the car that names an aero set (FM4's rear wing, and the front bumper: the Horizon 458s have an
            // adjustable front bumper; its two aero sets were left behind and the cars crashed when bought, 2026-11-21). A
            // set FM3 lacks is added from FM4 under a key of the car (car * 1000 + n) when it is not one already.
            foreach (KeyValuePair<string, List<string>> table in to)
            {
                if (table.Key == "List_AeroPhysics" || !Has(table.Value, "AeroPhysicsID") || !from.ContainsKey("List_AeroPhysics"))
                {
                    continue;
                }
                string name = SqliteDatabase.Quote(table.Key);
                foreach (object[] row in this.target.Query("SELECT DISTINCT AeroPhysicsID FROM " + name + " WHERE AeroPhysicsID IS NOT NULL AND AeroPhysicsID NOT IN (SELECT AeroPhysicsID FROM List_AeroPhysics)").Rows)
                {
                    long id = Convert.ToInt64(row[0], CultureInfo.InvariantCulture);
                    if (Convert.ToInt64(this.source.Scalar("SELECT count(*) FROM List_AeroPhysics WHERE AeroPhysicsID = ?", id), CultureInfo.InvariantCulture) == 0)
                    {
                        continue;   // not this car's: FM4 has no such set either
                    }
                    int copied = this.CopyRows("List_AeroPhysics", from["List_AeroPhysics"], to["List_AeroPhysics"], "AeroPhysicsID = " + id, "1 = 1", false);
                    long written = id;
                    long own = (this.carId * 1000) + (id % 1000);
                    if (id / 1000 != this.carId && Convert.ToInt64(this.target.Scalar("SELECT count(*) FROM List_AeroPhysics WHERE AeroPhysicsID = ?", own), CultureInfo.InvariantCulture) == 0)
                    {
                        this.target.Execute("UPDATE List_AeroPhysics SET AeroPhysicsID = ? WHERE AeroPhysicsID = ?", own, id);
                        this.target.Execute("UPDATE " + name + " SET AeroPhysicsID = ? WHERE AeroPhysicsID = ?", own, id);
                        written = own;
                    }
                    this.Line("  aero physics {0} ({1}): not in FM3, {2} row added from FM4{3}", id, table.Key, copied, (written != id) ? " as " + written : "");
                }
            }
            int dropped = this.target.Execute("DELETE FROM List_UpgradeTireCompound WHERE Ordinal = ? AND TireCompoundID NOT IN (SELECT TireCompoundID FROM List_TireCompound)", this.carId);
            if (dropped > 0)
            {
                this.Line("  tire compound: {0} upgrade row(s) with a compound FM3 lacks (FM4's drag tires) left out", dropped);
            }
        }

        private int copiedTables;
        private readonly List<string> copiedTableNames = new List<string>();

        // An engine or drivetrain just copied from FM4 (CopyPowertrain) whose id is inside FM3's own range (the largest id
        // of the base game and every official package, docs/GameIdLimits.json) gets a free id above it. Such an id is not
        // in the FM3 folder's database but can be a package's: FM3's 458 Italia of the Hot Holidays pack has engine 579 and
        // drivetrain 527, the ids the Horizon 458s carry too, and the copies written under those ids crashed the game when
        // the car was bought (user 2026-11-21). The rows move with their own keys (Id = id * 1000 + n) and the car's
        // List_UpgradeEngine / List_UpgradeDrivetrain rows follow; nothing else in FM3 points at them. Returns the id used.
        private long MoveOutOfGameRange(Dictionary<string, List<string>> to, string owner, string key, string carTable, long id)
        {
            long largest = GameIdLimits.Max(ForzaGame.Motorsport3, owner, key);
            bool elsewhere = this.TakenElsewhere(owner, id);   // above FM3's range but an installed pack's (or the DEV folder's) already
            if ((largest < 0 || id > largest) && !elsewhere)
            {
                return id;
            }
            long fresh = this.FreeId(owner, key);
            int rows = 0;
            foreach (string table in this.copiedTableNames)
            {
                string k = SqliteDatabase.Quote(key);
                if (Has(to[table], "Id") && table != owner)
                {
                    this.target.Execute("UPDATE " + SqliteDatabase.Quote(table) + " SET Id = ? * 1000 + (Id % 1000) WHERE " + k + " = ? AND Id / 1000 = ?", fresh, id, id);
                }
                rows += Convert.ToInt32(this.target.Scalar("SELECT count(*) FROM " + SqliteDatabase.Quote(table) + " WHERE " + k + " = ?", id), CultureInfo.InvariantCulture);
                this.target.Execute("UPDATE " + SqliteDatabase.Quote(table) + " SET " + k + " = ? WHERE " + k + " = ?", fresh, id);
            }
            this.target.Execute("UPDATE " + SqliteDatabase.Quote(carTable) + " SET " + SqliteDatabase.Quote(key) + " = ? WHERE Ordinal = ? AND " + SqliteDatabase.Quote(key) + " = ?", fresh, this.carId, id);
            this.Line(elsewhere ? "  {0} {1} is used by an installed pack or the other FM3 folder: written as {3} ({4} rows)"
                : "  {0} {1} is inside FM3's own range (up to {2}, base game and packages): written as {3} so it cannot meet a package's ({4} rows)", key, id, largest, fresh, rows);
            return fresh;
        }

        // An engine or drivetrain FM4 has and FM3 lacks: its row of owner (Data_Engine / Data_Drivetrain) and the rows of the List_Upgrade tables
        // keyed by it, FM3-only columns from the donor's engine or drivetrain, then what those rows point at that FM3 lacks (engine configs,
        // powertrains) added from FM4. The car's own List_UpgradeEngine / List_UpgradeDrivetrain rows were copied with the car tables.
        private void CopyPowertrain(Dictionary<string, List<string>> from, Dictionary<string, List<string>> to, string owner, string key, long id, long donor)
        {
            this.copiedTables = 0;
            string where = SqliteDatabase.Quote(key) + " = " + id;
            string donorWhere = SqliteDatabase.Quote(key) + " = " + donor;
            List<string> tables = new List<string>();
            tables.Add(owner);
            foreach (string name in to.Keys)
            {
                if (name.StartsWith("List_Upgrade", StringComparison.Ordinal) && name != "List_UpgradeEngine" && name != "List_UpgradeDrivetrain" && Has(to[name], key) && from.ContainsKey(name) && Has(from[name], key))
                {
                    tables.Add(name);
                }
            }
            this.copiedTableNames.Clear();
            foreach (string table in tables)
            {
                if (this.CopyRows(table, from[table], to[table], where, donorWhere, false) > 0)
                {
                    this.copiedTables++;
                    this.copiedTableNames.Add(table);
                }
            }
            foreach (GameDbSchema.Relation relation in GameDbSchema.From(owner))
            {
                if (relation.IsComposite || !to.ContainsKey(relation.Target) || !from.ContainsKey(relation.Target) || !Has(to[owner], relation.Column) || !Has(to[relation.Target], relation.TargetColumn))
                {
                    continue;
                }
                object value = this.target.Scalar("SELECT " + SqliteDatabase.Quote(relation.Column) + " FROM " + SqliteDatabase.Quote(owner) + " WHERE " + SqliteDatabase.Quote(key) + " = " + id);
                if (value == null || value is DBNull || Convert.ToInt64(this.target.Scalar("SELECT count(*) FROM " + SqliteDatabase.Quote(relation.Target) + " WHERE " + SqliteDatabase.Quote(relation.TargetColumn) + " = ?", value)) > 0)
                {
                    continue;
                }
                int added = this.CopyRows(relation.Target, from[relation.Target], to[relation.Target], SqliteDatabase.Quote(relation.TargetColumn) + " = " + Convert.ToString(value, CultureInfo.InvariantCulture), "1 = 1", false);
                this.Line("  {0}.{1} {2}: not in FM3, {3} row added from FM4", relation.Target, relation.TargetColumn, value, added);
            }
        }

        // FM4's torque curve is FM3's full-throttle curve (see CarPort.ConvertMotorsport3TorqueCurves), so the inverse copies its values (FM3 stops
        // at 150 points) under a new id, with the engine id FM3 stores in the curve. FM3's zero-throttle (engine braking) curve has a shape FM4
        // dropped, keeping only its scale (ZeroThrottleTorqueScale): the shape is that of an FM3 curve with the same number of points (the
        // donor's when it has one), scaled by it. Approximate, there is no FM4 data to rebuild it from.
        private void ConvertTorqueCurves(Dictionary<string, List<string>> to, long engine, long donorEngine)
        {
            List<string> columns = to["List_TorqueCurve"];
            int converted = 0;
            foreach (object[] cam in this.target.Query("SELECT Id, TorqueCurveFullThrottleID FROM List_UpgradeEngineCamshaft WHERE EngineID = ?", engine).Rows)
            {
                SqliteDatabase.Result full = this.source.Query("SELECT * FROM List_TorqueCurve WHERE TorqueCurveID = ?", cam[1]);
                if (full.Rows.Count == 0)
                {
                    continue;
                }
                int count = Convert.ToInt32(full.Rows[0][Array.IndexOf(full.Columns, "NumTorqueValues")], CultureInfo.InvariantCulture);
                object zeroScale = full.Rows[0][Array.IndexOf(full.Columns, "ZeroThrottleTorqueScale")];
                long fullId = DbIds.Next(this.target, "List_TorqueCurve", "TorqueCurveID", ForzaGame.Motorsport3);
                this.Insert("List_TorqueCurve", columns, this.CurveValues(columns, full, fullId, engine, null));
                SqliteDatabase.Result shape = this.target.Query("SELECT * FROM List_TorqueCurve WHERE TorqueCurveID IN (SELECT TorqueCurveZeroThrottleID FROM List_UpgradeEngineCamshaft WHERE EngineID = ?) AND NumTorqueValues = ? LIMIT 1", donorEngine, count);
                if (shape.Rows.Count == 0)
                {
                    shape = this.target.Query("SELECT * FROM List_TorqueCurve WHERE TorqueCurveID IN (SELECT TorqueCurveZeroThrottleID FROM List_UpgradeEngineCamshaft) AND NumTorqueValues = ? LIMIT 1", count);
                }
                if (shape.Rows.Count == 0)
                {
                    shape = this.target.Query("SELECT * FROM List_TorqueCurve WHERE TorqueCurveID IN (SELECT TorqueCurveZeroThrottleID FROM List_UpgradeEngineCamshaft WHERE EngineID = ?) LIMIT 1", donorEngine);
                }
                long zeroId = DbIds.Next(this.target, "List_TorqueCurve", "TorqueCurveID", ForzaGame.Motorsport3);
                this.Insert("List_TorqueCurve", columns, this.CurveValues(columns, shape, zeroId, engine, zeroScale));
                this.target.Execute("UPDATE List_UpgradeEngineCamshaft SET TorqueCurveFullThrottleID = ?, TorqueCurveZeroThrottleID = ? WHERE Id = ?", fullId, zeroId, cam[0]);
                converted++;
            }
            if (converted > 0)
            {
                this.Line("  List_TorqueCurve: {0} FM4 curves written for engine {1} (zero-throttle curve: shape of an FM3 curve, FM4's scale)", converted * 2, engine);
            }
        }

        // One List_TorqueCurve row for the columns of FM3's table from a row of either game's table, with the given id, engine and (when not null) scale.
        private object[] CurveValues(List<string> columns, SqliteDatabase.Result row, long id, long engine, object scale)
        {
            object[] values = new object[columns.Count];
            for (int c = 0; c < columns.Count; c++)
            {
                int at = Array.FindIndex(row.Columns, delegate(string s) { return string.Equals(s, columns[c], StringComparison.OrdinalIgnoreCase); });
                string name = columns[c];
                if (string.Equals(name, "TorqueCurveID", StringComparison.OrdinalIgnoreCase))
                {
                    values[c] = id;
                }
                else if (string.Equals(name, "EngineID", StringComparison.OrdinalIgnoreCase))
                {
                    values[c] = engine;
                }
                else if (string.Equals(name, "TorqueScale", StringComparison.OrdinalIgnoreCase) && scale != null)
                {
                    values[c] = scale;
                }
                else
                {
                    values[c] = (at >= 0) ? row.Rows[0][at] : (object) 0.0;
                }
            }
            return values;
        }

        // An engine or drivetrain FM3 has under the same id and MediaName is FM3's own; one it lacks is copied from FM4, one it has under another name is the donor's.
        private void EnginesAndDrivetrains(Dictionary<string, List<string>> from, Dictionary<string, List<string>> to)
        {
            foreach (object[] row in this.target.Query("SELECT DISTINCT EngineID FROM List_UpgradeEngine WHERE Ordinal = ?", this.carId).Rows)
            {
                long engine = Convert.ToInt64(row[0], CultureInfo.InvariantCulture);
                object media = this.source.Scalar("SELECT MediaName FROM Data_Engine WHERE EngineID = ?", engine);
                object present = this.target.Scalar("SELECT MediaName FROM Data_Engine WHERE EngineID = ?", engine);
                if (this.IsMotorsport2Source && this.Motorsport2SwapEngine(engine, present))
                {
                    continue;
                }
                if (present != null && media != null && string.Equals((string) present, (string) media, StringComparison.OrdinalIgnoreCase))
                {
                    this.Line("  engine {0} ({1}): FM3's own", engine, present);
                    continue;
                }
                object replacement = this.donorDb.Scalar("SELECT EngineID FROM List_UpgradeEngine WHERE Ordinal = ? AND EngineID <> ? ORDER BY EngineID LIMIT 1", this.donorId, engine);
                if (replacement == null)
                {
                    throw new InvalidOperationException("Engine " + engine + " is not in FM3 and the donor has none.");
                }
                if (present == null && media != null)
                {
                    this.CopyPowertrain(from, to, "Data_Engine", "EngineID", engine, Convert.ToInt64(replacement, CultureInfo.InvariantCulture));
                    long engineAs = this.MoveOutOfGameRange(to, "Data_Engine", "EngineID", "List_UpgradeEngine", engine);
                    if (this.IsMotorsport2Source)
                    {
                        this.CopyMotorsport2TorqueCurves(to, engineAs);   // FM2's curves have FM3's layout: copied as they are
                        this.Line("  engine {0} ({1}): not in FM3's folder, FM2's own (rows of {2} engine tables){3}", engine, media, this.copiedTables, (engineAs != engine) ? " as engine " + engineAs : "");
                        continue;
                    }
                    this.ConvertTorqueCurves(to, engineAs, Convert.ToInt64(replacement, CultureInfo.InvariantCulture));
                    this.Line("  engine {0} ({1}): not in FM3's folder, copied from FM4 (rows of {2} engine tables, torque curves converted){3}", engine, media, this.copiedTables,
                        (engineAs != engine) ? " as engine " + engineAs : "");
                    continue;
                }
                this.target.Execute("UPDATE List_UpgradeEngine SET EngineID = ? WHERE Ordinal = ? AND EngineID = ?", replacement, this.carId, engine);
                this.Line("  engine {0} ({1}): not in FM3, the donor's engine {2} used", engine, media, replacement);
            }
            foreach (object[] row in this.target.Query("SELECT DISTINCT DrivetrainID FROM List_UpgradeDrivetrain WHERE Ordinal = ?", this.carId).Rows)
            {
                long drivetrain = Convert.ToInt64(row[0], CultureInfo.InvariantCulture);
                if (this.target.Scalar("SELECT count(*) FROM Data_Drivetrain WHERE DrivetrainID = ?", drivetrain) is long && Convert.ToInt64(this.target.Scalar("SELECT count(*) FROM Data_Drivetrain WHERE DrivetrainID = ?", drivetrain)) > 0)
                {
                    this.Line("  drivetrain {0}: FM3's own", drivetrain);
                    continue;
                }
                object replacement = this.donorDb.Scalar("SELECT DrivetrainID FROM List_UpgradeDrivetrain WHERE Ordinal = ? AND DrivetrainID <> ? ORDER BY DrivetrainID LIMIT 1", this.donorId, drivetrain);
                if (replacement == null)
                {
                    throw new InvalidOperationException("Drivetrain " + drivetrain + " is not in FM3 and the donor has none.");
                }
                if (Convert.ToInt64(this.source.Scalar("SELECT count(*) FROM Data_Drivetrain WHERE DrivetrainID = ?", drivetrain), CultureInfo.InvariantCulture) > 0)
                {
                    this.CopyPowertrain(from, to, "Data_Drivetrain", "DrivetrainID", drivetrain, Convert.ToInt64(replacement, CultureInfo.InvariantCulture));
                    long drivetrainAs = this.MoveOutOfGameRange(to, "Data_Drivetrain", "DrivetrainID", "List_UpgradeDrivetrain", drivetrain);
                    this.Line("  drivetrain {0}: not in FM3's folder, copied from " + this.SourceGameName + " (rows of {1} drivetrain tables){2}", drivetrain, this.copiedTables, (drivetrainAs != drivetrain) ? " as drivetrain " + drivetrainAs : "");
                    continue;
                }
                this.target.Execute("UPDATE List_UpgradeDrivetrain SET DrivetrainID = ? WHERE Ordinal = ? AND DrivetrainID = ?", replacement, this.carId, drivetrain);
                this.Line("  drivetrain {0}: not in FM3, the donor's drivetrain {1} used", drivetrain, replacement);
            }
        }

        private void PortWheel(Dictionary<string, List<string>> from, Dictionary<string, List<string>> to)
        {
            object wheel = this.source.Scalar("SELECT StockWheelID FROM Data_Car WHERE Id = ?", this.carId);
            if (wheel == null)
            {
                return;
            }
            long id = Convert.ToInt64(wheel, CultureInfo.InvariantCulture);
            object media = this.source.Scalar("SELECT MediaName FROM List_Wheels WHERE ID = ?", id);
            object present = this.target.Scalar("SELECT MediaName FROM List_Wheels WHERE ID = ?", id);
            if (present != null && media != null && string.Equals((string) present, (string) media, StringComparison.OrdinalIgnoreCase))
            {
                this.Line("  wheel {0} ({1}): FM3's own, its zip is copied from FM4 only when FM3 lacks it", id, present);
                this.wheelIds.Add(id);
                return;
            }
            if (present != null)
            {
                // The id is another wheel's here (an earlier car of the pack): CopyRows would write the row under a free id but the
                // car would keep pointing at the other wheel (pack FM2_TEST 2026-11-22: five cars on the RX-7's wheel). The free id
                // is chosen first and the car's rows follow it.
                long fresh = this.FreeId("List_Wheels", "ID");
                this.source.Execute("UPDATE List_Wheels SET ID = ? WHERE ID = ?", fresh, id);
                if (DbIds.HasTable(this.source, "WheelExceptions"))
                {
                    this.source.Execute("UPDATE WheelExceptions SET WheelID = ? WHERE WheelID = ?", fresh, id);
                }
                this.source.Execute("UPDATE Data_Car SET StockWheelID = ? WHERE Id = ?", fresh, this.carId);
                this.target.Execute("UPDATE Data_Car SET StockWheelID = ? WHERE Id = ?", fresh, this.carId);
                this.Line("  wheel {0} ({1}): the id is {2}'s in this folder, written as wheel {3}", id, media, present, fresh);
                id = fresh;
            }
            this.CopyRows("List_Wheels", from["List_Wheels"], to["List_Wheels"], "ID = " + id, "ID = (SELECT StockWheelID FROM Data_Car WHERE Id = " + this.donorId + ")", false);
            if (from.ContainsKey("WheelExceptions") && to.ContainsKey("WheelExceptions"))
            {
                this.CopyRows("WheelExceptions", from["WheelExceptions"], to["WheelExceptions"], "WheelID = " + id, "WheelID = (SELECT StockWheelID FROM Data_Car WHERE Id = " + this.donorId + ")", false);
            }
            this.wheelIds.Add(id);
            this.Line("  wheel {0} ({1}): not in FM3's folder, its rows added and its zip converted", id, media);
            // As for engines (MoveOutOfGameRange): a wheel id inside FM3's own range can be a package's (the 458 Italia's
            // wheel 10722 is in the Hot Holidays pack, with a zip of the same name). It gets a free id and the ported car's
            // name, the name the game gives a car's stock wheel, so neither its rows nor its zip can meet a package's.
            long largest = GameIdLimits.Max(ForzaGame.Motorsport3, "List_Wheels", "ID");
            bool elsewhere = this.TakenElsewhere("List_Wheels", id);   // an installed pack's wheel id (or the other FM3 folder's)
            if (((largest >= 0 && id <= largest) || elsewhere) && media is string)
            {
                long fresh = this.FreeId("List_Wheels", "ID");
                string name = this.carName;
                if (Convert.ToInt64(this.target.Scalar("SELECT count(*) FROM List_Wheels WHERE MediaName = ? COLLATE NOCASE AND ID <> ?", name, id), CultureInfo.InvariantCulture) > 0
                    || GamePaths.FindMedia(this.TargetRoot, "wheels", name) != null)
                {
                    name = (string) media;      // FM3 has a wheel of the car's name already: only the id moves
                }
                this.target.Execute("UPDATE List_Wheels SET ID = ?, MediaName = ? WHERE ID = ?", fresh, name, id);
                if (to.ContainsKey("WheelExceptions"))
                {
                    this.target.Execute("UPDATE WheelExceptions SET WheelID = ? WHERE WheelID = ?", fresh, id);
                }
                this.target.Execute("UPDATE Data_Car SET StockWheelID = ? WHERE Id = ? AND StockWheelID = ?", fresh, this.carId, id);
                if (!string.Equals(name, (string) media, StringComparison.OrdinalIgnoreCase))
                {
                    this.wheelNames[(string) media] = name;
                }
                this.Line("  wheel id {0} is inside FM3's own range (up to {1}, base game and packages): written as wheel {2} named {3}", id, largest, fresh, name);
            }
        }

        private readonly Dictionary<string, string> wheelNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);   // source wheel MediaName -> the name it is written under

        // Data_Car: the donor's FM3 row, the shared columns from the FM4 row but the FM3 ones (GaugeID, FM3-only columns).
        private void PortCarRow(List<string> fromColumns, List<string> toColumns)
        {
            SqliteDatabase.Result donor = this.donorDb.Query("SELECT * FROM Data_Car WHERE Id = ?", this.donorId);
            SqliteDatabase.Result row = this.source.Query("SELECT * FROM Data_Car WHERE Id = ?", this.carId);
            if (row.Rows.Count == 0 || donor.Rows.Count == 0)
            {
                throw new InvalidOperationException("Data_Car row missing.");
            }
            object[] values = (object[]) donor.Rows[0].Clone();
            string[] keep = { "GaugeID", "IsArcade", "MakeIcon", "HasLivery" };
            for (int i = 0; i < toColumns.Count; i++)
            {
                int index = fromColumns.FindIndex(delegate(string c) { return string.Equals(c, toColumns[i], StringComparison.OrdinalIgnoreCase); });
                if (index >= 0 && Array.FindIndex(keep, delegate(string k) { return string.Equals(k, toColumns[i], StringComparison.OrdinalIgnoreCase); }) < 0)
                {
                    values[i] = row.Rows[0][index];
                }
            }
            int makeIndex = toColumns.FindIndex(delegate(string c) { return c == "MakeID"; });
            int arcadeIndex = toColumns.FindIndex(delegate(string c) { return c == "IsArcade"; });
            if (arcadeIndex >= 0)
            {
                values[arcadeIndex] = this.Arcade ? 1L : 0L;
                this.Line("Data_Car IsArcade {0} (the window's choice)", this.Arcade ? 1 : 0);
            }
            if (makeIndex >= 0 && this.MakeId.HasValue)
            {
                if (Convert.ToInt64(this.target.Scalar("SELECT count(*) FROM List_CarMake WHERE ID = ?", this.MakeId.Value)) == 0)
                {
                    throw new InvalidOperationException("FM3 has no make " + this.MakeId.Value + " (a new make is written into the folder before the car).");
                }
                values[makeIndex] = this.MakeId.Value;
                this.Line("make: FM3's make {0} (the window's choice)", this.MakeId.Value);
            }
            int unicornIndex = toColumns.FindIndex(delegate(string c) { return string.Equals(c, "IsUnicorn", StringComparison.OrdinalIgnoreCase); });
            if (unicornIndex >= 0)
            {
                values[unicornIndex] = 0L;   // USER RULE 2026-11-30: a port never writes IsUnicorn = 1 (a unicorn is not sold in the dealer)
            }
            // Body type and model family: FM4 / FH number them differently from FM3 (FamilyIds); FM2's are mapped by Fm2CarData.
            if (!this.IsMotorsport2Source)
            {
                foreach (string column in FamilyIds.Columns)
                {
                    int index = toColumns.FindIndex(delegate(string c) { return string.Equals(c, column, StringComparison.OrdinalIgnoreCase); });
                    if (index < 0 || values[index] == null || values[index] is DBNull || donor.Rows[0][index] == null)
                    {
                        continue;
                    }
                    long from = Convert.ToInt64(values[index], CultureInfo.InvariantCulture);
                    string why;
                    long to = FamilyIds.Map(this.source, this.SourceRoot, this.target, this.TargetRoot, column, from, this.MediaName, this.carId,
                        Convert.ToInt64(donor.Rows[0][index], CultureInfo.InvariantCulture), out why);
                    values[index] = to;
                    this.Line("  Data_Car.{0}: {1} {2} -> FM3 {3} ({4})", column, this.SourceGameName, from, to, why);
                }
            }
            int priceIndex = toColumns.FindIndex(delegate(string c) { return string.Equals(c, "BaseCost", StringComparison.OrdinalIgnoreCase); });
            if (priceIndex >= 0 && this.Price.HasValue)
            {
                this.Line("Data_Car price {0} Cr (the window's choice; the car's was {1})", this.Price.Value, values[priceIndex]);
                values[priceIndex] = this.Price.Value;
            }
            if (makeIndex >= 0 && Convert.ToInt64(this.target.Scalar("SELECT count(*) FROM List_CarMake WHERE ID = ?", values[makeIndex])) == 0)
            {
                this.PortMake(Convert.ToInt64(values[makeIndex], CultureInfo.InvariantCulture));
            }
            // MakeIcon is the make's own IconPath in FM3 (the donor's would show its make's logo on every car).
            int iconIndex = toColumns.FindIndex(delegate(string c) { return c == "MakeIcon"; });
            if (iconIndex >= 0 && makeIndex >= 0)
            {
                object icon = this.target.Scalar("SELECT IconPath FROM List_CarMake WHERE ID = ?", values[makeIndex]);
                if (icon is string && ((string) icon).Length > 0)
                {
                    values[iconIndex] = icon;
                }
            }
            // PI, class, garage bars and Sim peaks are still FM4's here: ComputePerformance writes FM3's own at the end of the
            // database step.
            this.target.Execute("DELETE FROM Data_Car WHERE Id = ?", this.carId);
            this.Insert("Data_Car", toColumns, values);
            this.Line("  Data_Car: " + this.SourceGameName + " row on the FM3 row of {0} (GaugeID: the dash step sets it)", this.DonorMediaName);
        }

        // PI, class, the five garage bars, Sim peaks, curb weight and weight distribution of the ported car: FM3's own
        // calculation (Fm3Perf: the simulated lap of Media\Physics\PI.xml, docs/FM3/PI_AND_RATINGS.md) on the rows the port
        // wrote, stored as a whole set as FM3's own cars have it. Nothing is mapped from FM4's PI scale any more (user
        // 2026-11-17: the line fitted on the cars both games have is gone).
        private void ComputePerformance()
        {
            double fm4 = Convert.ToDouble(this.source.Scalar("SELECT PerformanceIndex FROM Data_Car WHERE Id = ?", this.carId), CultureInfo.InvariantCulture);
            if (this.IsMotorsport2Source)
            {
                fm4 = Convert.ToDouble(this.motorsport2Db.Scalar("SELECT PerformanceIndex FROM Data_Car WHERE MediaName = ? COLLATE NOCASE", this.MediaName) ?? fm4, CultureInfo.InvariantCulture);   // FM2's own PI (the row's is the FM3 donor's)
            }
            string problem;
            Fm3Perf.Result c = Fm3Perf.Store(this.target, this.carId, Path.Combine(this.TargetRoot, "Media"), out problem);
            if (c == null)
            {
                this.Line("WARNING performance: NOT computed ({0}). PI, class, ratings and Sim peaks are still {2}'s values (PI {1:0.000}): set them by hand", problem, fm4, this.SourceGameName);
                return;
            }
            this.Line("performance (FM3's own calculation): PI {0:0.000} (" + this.SourceGameName + ") -> {1:0.0000} = {2} (lap {3:0.0} s), speed {4:0.00}, acceleration {5:0.00}, launch {6:0.00}, braking {7:0.00}, handling {8:0.00}, {9:0} kg, {10:0.0}% front",
                fm4, c.Pi, Fm3Perf.Shown(this.target, c.Pi), c.LapTime, c.SpeedRating, c.AccelerationRating, c.LaunchRating, c.BrakingRating, c.HandlingRating, c.Mass, c.FrontWeight * 100);
        }

        private int CopyRows(string table, List<string> sourceColumns, List<string> targetColumns, string where, string donorWhere, bool deleteFirst)
        {
            SqliteDatabase.Result rows = this.source.Query("SELECT * FROM " + SqliteDatabase.Quote(table) + " WHERE " + where);
            if (rows.Rows.Count == 0)
            {
                return 0;
            }
            SqliteDatabase.Result template = this.donorDb.Query("SELECT * FROM " + SqliteDatabase.Quote(table) + " WHERE " + donorWhere + " LIMIT 1");
            if (template.Rows.Count == 0)
            {
                template = this.target.Query("SELECT * FROM " + SqliteDatabase.Quote(table) + " LIMIT 1");
            }
            if (deleteFirst)
            {
                this.target.Execute("DELETE FROM " + SqliteDatabase.Quote(table) + " WHERE " + where);
            }
            foreach (object[] row in rows.Rows)
            {
                object[] values = new object[targetColumns.Count];
                for (int i = 0; i < targetColumns.Count; i++)
                {
                    int index = sourceColumns.FindIndex(delegate(string c) { return string.Equals(c, targetColumns[i], StringComparison.OrdinalIgnoreCase); });
                    values[i] = (index >= 0) ? row[index] : ((template.Rows.Count > 0) ? template.Rows[0][i] : null);
                }
                // A key of another row of FM3 (Combo_Engines.EngineComboID): the next free one.
                string key = this.SingleKey(table);
                int keyIndex = (key == null) ? -1 : targetColumns.FindIndex(delegate(string c) { return string.Equals(c, key, StringComparison.OrdinalIgnoreCase); });
                if (keyIndex >= 0 && values[keyIndex] is long && Convert.ToInt64(this.target.Scalar("SELECT count(*) FROM " + SqliteDatabase.Quote(table) + " WHERE " + SqliteDatabase.Quote(key) + " = ?", values[keyIndex])) > 0)
                {
                    long fresh = DbIds.Next(this.target, table, key, ForzaGame.Motorsport3);
                    this.Line("  {0}.{1} {2} is another row's in FM3: {3}", table, key, values[keyIndex], fresh);
                    values[keyIndex] = fresh;
                }
                this.Insert(table, targetColumns, values);
            }
            return rows.Rows.Count;
        }

        // The single-column primary key of a target table (PRAGMA table_info pk), else null.
        private string SingleKey(string table)
        {
            string key = null;
            foreach (object[] column in this.target.Query("PRAGMA table_info(" + SqliteDatabase.Quote(table) + ")").Rows)
            {
                if (Convert.ToInt64(column[5], CultureInfo.InvariantCulture) > 0)
                {
                    if (key != null)
                    {
                        return null;
                    }
                    key = (string) column[1];
                }
            }
            return key;
        }

        private void Insert(string table, List<string> columns, object[] values)
        {
            List<string> quoted = columns.ConvertAll<string>(delegate(string c) { return SqliteDatabase.Quote(c); });
            string marks = string.Join(",", columns.ConvertAll<string>(delegate(string c) { return "?"; }).ToArray());
            this.target.Execute("INSERT INTO " + SqliteDatabase.Quote(table) + " (" + string.Join(",", quoted.ToArray()) + ") VALUES (" + marks + ")", values);
        }

        private static bool Has(List<string> columns, string name)
        {
            return columns.Exists(delegate(string c) { return string.Equals(c, name, StringComparison.OrdinalIgnoreCase); });
        }

        #endregion

        #region Strings

        // Data_Car.DisplayName and ModelShort: a new key in FM3's Data_Car.str of every language, the text from FM4's table of the
        // same language (English when FM4 lacks it), the table id the donor's row uses.
        private void PortStrings()
        {
            string[] columns = { "DisplayName", "ModelShort" };
            object[] names = new object[columns.Length];
            long sourceId = this.carId;
            string targetTables = Path.Combine(Path.Combine(this.TargetRoot, "Media"), "StringTables");
            string sourceTables = Path.Combine(Path.Combine(this.SourceRoot, "Media"), "StringTables");
            Dictionary<string, StrFile> targetFiles = new Dictionary<string, StrFile>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, StrFile> sourceFiles = new Dictionary<string, StrFile>(StringComparer.OrdinalIgnoreCase);
            foreach (string zip in Directory.GetFiles(targetTables, "*.zip"))
            {
                string language = Path.GetFileNameWithoutExtension(zip);
                ForzaZip archive = new ForzaZip(this.Read(zip));
                ForzaZip.Entry entry = archive.Find("Data_Car.str");
                string sourceZip = Path.Combine(sourceTables, language + ".zip");
                if (entry == null)
                {
                    continue;
                }
                string packZip = (this.PackRoot == null) ? null : Path.Combine(Path.Combine(Path.Combine(this.PackRoot, "Media"), "StringTables"), language + ".zip");
                if (packZip != null && File.Exists(packZip) && new ForzaZip(packZip).Find("Data_Car.str") != null)
                {
                    sourceZip = packZip;   // the pack's own table holds its cars' names
                }
                else if (!File.Exists(sourceZip))
                {
                    sourceZip = Path.Combine(sourceTables, "EN.zip");
                }
                ForzaZip sourceArchive = new ForzaZip(sourceZip);
                ForzaZip.Entry sourceEntry = sourceArchive.Find("Data_Car.str");
                if (sourceEntry == null)
                {
                    continue;
                }
                targetFiles[language] = new StrFile(archive.Read(entry));
                sourceFiles[language] = new StrFile(sourceArchive.Read(sourceEntry));
            }
            int next = 0;
            foreach (StrFile file in targetFiles.Values)
            {
                foreach (StrFile.Entry entry in file.Entries)
                {
                    if (entry.Key < 0xFFFF && entry.Key > next)
                    {
                        next = entry.Key;
                    }
                }
            }
            // The keys the packages installed in Xenia hold in their Data_Car.str: a key of the folder's table must be none of
            // them, or the names pack (and the game, which lays the packages' strings over the folder's) gives the car the
            // package car's name (2026-11-27: MC12 Corsa / CCX-R took the keys of the R8 GT Spyder / S65 of pack "458 R8").
            // As CarDuplicate does for FM2 / FM4.
            HashSet<int> installedKeys = DlcPackage.InstalledStringKeys(ForzaGame.Motorsport3, this.XeniaContent, "Data_Car.str");
            for (int c = 0; c < columns.Length; c++)
            {
                // The FM4 row (the source copy was renumbered to carId).
                object value = this.source.Scalar("SELECT " + columns[c] + " FROM Data_Car WHERE Id = ?", this.carId);
                uint stringId;
                if (!(value is string) || !((string) value).StartsWith("_&") || !uint.TryParse(((string) value).Substring(2), NumberStyles.None, CultureInfo.InvariantCulture, out stringId))
                {
                    continue;
                }
                int key = (int) (stringId & 0xFFFF);
                do
                {
                    next++;
                }
                while (installedKeys.Contains(next));
                foreach (KeyValuePair<string, StrFile> language in targetFiles)
                {
                    StrFile.Entry text = null;
                    foreach (StrFile.Entry entry in sourceFiles[language.Key].Entries)
                    {
                        if (entry.Key == key)
                        {
                            text = entry;
                            break;
                        }
                    }
                    if (text == null)
                    {
                        // The source table of this language lacks the key (FM2 / FH names staged in some languages only): the
                        // English text, as the comment above says. A language left out made the pack's CHS Data_Car.str
                        // unchanged, so the pack had no CHS table at all (validator ERROR, 2026-11-22).
                        text = FindKey(sourceFiles, "EN", key);
                    }
                    if (text != null)
                    {
                        language.Value.Set(next, text.Text, text.Name);
                    }
                }
                object donorValue = this.donorDb.Scalar("SELECT " + columns[c] + " FROM Data_Car WHERE Id = ?", this.donorId);
                uint high = 0;
                if (donorValue is string && ((string) donorValue).StartsWith("_&"))
                {
                    high = uint.Parse(((string) donorValue).Substring(2), CultureInfo.InvariantCulture) & 0xFFFF0000u;
                }
                names[c] = "_&" + (high | (uint) next).ToString(CultureInfo.InvariantCulture);
                this.target.Execute("UPDATE Data_Car SET " + columns[c] + " = ? WHERE Id = ?", names[c], this.carId);
                this.Line("  Data_Car.{0}: FM3 string key {1:X4} ({2})", columns[c], next, names[c]);
            }
            foreach (KeyValuePair<string, StrFile> language in targetFiles)
            {
                string zip = Path.Combine(targetTables, language.Key + ".zip");
                ForzaZip archive = new ForzaZip(this.Read(zip));
                archive.Replace(archive.Find("Data_Car.str"), language.Value.ToBytes());
                Directory.CreateDirectory(Path.GetDirectoryName(this.Out(zip)));
                archive.Save(this.Out(zip));
                this.changedZips.Add(zip);
            }
            this.Line("strings: {0} keys in Data_Car.str of {1} languages", columns.Length, targetFiles.Count);
        }

        private static StrFile.Entry FindKey(Dictionary<string, StrFile> files, string language, int key)
        {
            StrFile file;
            if (!files.TryGetValue(language, out file))
            {
                return null;
            }
            foreach (StrFile.Entry entry in file.Entries)
            {
                if (entry.Key == key)
                {
                    return entry;
                }
            }
            return null;
        }

        #endregion

        #region Zips

        private void ChooseDonor()
        {
            if (this.DonorMediaName == null)
            {
                this.DonorMediaName = this.MediaName;
            }
            // A template car of an FM3 package (second disc or DLC, user 2026-11-21: "i donor li voglio anche dai dlc come per
            // fm4"): DonorRoot is the package laid out as a game folder (DlcSource.Stage + Materialize, by the caller). Its
            // rows are read from a copy of FM3's database with the package's rows put in; nothing of it is written to the
            // result, and the package itself is only read.
            this.donorDb = this.target;
            if (this.DonorRoot != null && this.target.Scalar("SELECT Id FROM Data_Car WHERE MediaName = ? COLLATE NOCASE", this.DonorMediaName) == null)
            {
                string packDb = this.Db(this.DonorRoot);
                if (File.Exists(packDb))
                {
                    this.donorDb = SqliteDatabase.FromBytes(this.target.ToBytes());
                    DlcSource.MergeRows(this.donorDb, packDb);
                }
            }
            this.donorZip = this.FindDonorMedia("cars", this.DonorMediaName);
            if (this.donorZip == null || this.donorDb.Scalar("SELECT Id FROM Data_Car WHERE MediaName = ? COLLATE NOCASE", this.DonorMediaName) == null)
            {
                throw new InvalidOperationException("The FM3 template car " + this.DonorMediaName + " has no zip or no database row, in the FM3 folder or in its package: choose another one.");
            }
        }

        // A zip of the template car (or its wheel): the FM3 folder's, else its package's.
        private string FindDonorMedia(string folder, string name)
        {
            if (name == null)
            {
                return null;
            }
            return GamePaths.FindMedia(this.TargetRoot, folder, name) ?? ((this.DonorRoot == null) ? null : GamePaths.FindMedia(this.DonorRoot, folder, name));
        }

        // A car of the FM3 folder itself (zip in Media\cars, picture in UI\Textures.zip, stock wheel zip): the model for what
        // must exist in the folder when the template car is a package car (its zipmanifest line, the thumbnail's place).
        // Id, MediaName, Thumbnail, stock wheel MediaName; empty strings when the folder has none.
        private string[] folderCar;

        private string[] FolderCar()
        {
            if (this.folderCar != null)
            {
                return this.folderCar;
            }
            this.folderCar = new string[] { "", "", "", "" };
            foreach (object[] row in this.target.Query("SELECT c.Id, c.MediaName, c.Thumbnail, w.MediaName FROM Data_Car c LEFT JOIN List_Wheels w ON w.ID = c.StockWheelID ORDER BY c.Id").Rows)
            {
                string media = row[1] as string;
                string picture = row[2] as string;
                string wheel = row[3] as string;
                if (media == null || picture == null || wheel == null || GamePaths.FindMedia(this.TargetRoot, "cars", media) == null || GamePaths.FindMedia(this.TargetRoot, "wheels", wheel) == null)
                {
                    continue;
                }
                GamePaths.GameFile file = GamePaths.Locate(this.TargetRoot, picture);
                if (file != null && file.InZip)
                {
                    this.folderCar = new string[] { Convert.ToString(row[0], CultureInfo.InvariantCulture), media, picture, wheel };
                    break;
                }
            }
            return this.folderCar;
        }

        // Databases whose car ids the new car must not take (OtherDatabases): the FM3 game folders besides the target (its test
        // copy <folder>_DEV and the folder it is the copy of) and the merge databases of the FM3 packages in Xenia.
        public string XeniaContent;     // Xenia's FM3 content folder, or null

        private List<SqliteDatabase> OtherDatabases()
        {
            List<SqliteDatabase> found = new List<SqliteDatabase>();
            List<string> paths = new List<string>();
            string root = this.TargetRoot.TrimEnd('\\', '/');
            foreach (string folder in new string[] { root + "_DEV", root.EndsWith("_DEV", StringComparison.OrdinalIgnoreCase) ? root.Substring(0, root.Length - 4) : null })
            {
                if (folder != null && File.Exists(this.Db(folder)))
                {
                    paths.Add(this.Db(folder));
                }
            }
            paths.AddRange(DbIds.PackDatabases(this.XeniaContent));
            foreach (string path in paths)
            {
                try
                {
                    found.Add(SqliteDatabase.FromBytes(File.ReadAllBytes(path)));
                }
                catch (Exception)
                {
                }
            }
            if (paths.Count > 0)
            {
                this.Line("car id: free also in {0} other database(s) (the game folder's test copy or original, FM3 packages in Xenia)", found.Count);
            }
            return found;
        }

        public string DonorRoot;        // the template car is a car of an FM3 package: that package laid out as a game folder (else null)
        private SqliteDatabase donorDb; // where the template car's rows are read: FM3's database, or a copy with the package's rows

        private void BuildCarZip()
        {
            if (this.IsMotorsport2Source)
            {
                this.BuildMotorsport2CarZip();   // CarPortToFm3.Motorsport2.cs
                return;
            }
            string path = this.FindSourceMedia("cars", this.MediaName);
            if (path == null)
            {
                throw new InvalidOperationException("The source folder has no zip for " + this.MediaName + ".");
            }
            ForzaZip from = new ForzaZip(path);
            ForzaZip donor = new ForzaZip(this.donorZip);
            ForzaZip car = ForzaZip.CreateLike(donor);
            string oldPrefix = this.MediaName.ToLowerInvariant();
            string newPrefix = this.carName.ToLowerInvariant();
            int models = 0;
            int textures = 0;
            int animations = 0;
            bool horizon = this.IsHorizonSource;
            CarbinModel horizonMain = null;
            bool traffic = horizon && CarPort.HasPlaceholderCloseUp(path, this.MediaName);
            Dictionary<string, byte[]> prepared = horizon ? this.PrepareHorizonModels(from, donor, oldPrefix, traffic, out horizonMain) : null;
            if (horizon)
            {
                // The FH zip in memory with the prepared models, so the steps that work across files (traffic close-ups) run on FH
                // models as the chain ran them on its FM4 stage.
                ForzaZip stage = ForzaZip.CreateLike(from);
                foreach (ForzaZip.Entry entry in from.Entries)
                {
                    byte[] data;
                    if (!prepared.TryGetValue(entry.Name.ToLowerInvariant(), out data))
                    {
                        data = from.Read(entry);
                    }
                    stage.Add(entry.Name, data);
                }
                if (traffic)
                {
                    this.cockpitFromLod1 = CarPort.HorizonTrafficModels(stage, oldPrefix, donor, this.DonorMediaName.ToLowerInvariant(), this.Report, new List<string>());
                    // Livery masks first, on the car's own UVs; the brake atlas then widens them with every LOD (user rule 2026-12-05).
                    CarPort.LiveryMasks(stage, oldPrefix, null, true, delegate(string format, object[] args) { this.Line(format, args); });
                    // Step 6b: placeholder brakes -> FM3's own generic brakes on the car's LOD 0 atlas (FM3 rotor0.xds, FH material table).
                    CarPort.HorizonTrafficBrakes(stage, oldPrefix, this.TargetRoot, this.SourceRoot, this.source, this.target, this.carId, this.carName, this.Brakes, this.Report);
                    ForzaZip.Entry mainEntry = stage.Find(oldPrefix + ".carbin");
                    horizonMain = (mainEntry == null) ? null : new CarbinModel(stage.Read(mainEntry));
                }
                from = stage;
                prepared = null;
            }
            foreach (ForzaZip.Entry entry in from.Entries)
            {
                string name = entry.Name.ToLowerInvariant();
                if (name == "versiondata.xml" || name == "buildnumber.txt" || name.EndsWith("_build_report.html") || name == "port_log.txt")
                {
                    continue;
                }
                if (name.EndsWith(".gr2") || name == "caranimationevents.xml")
                {
                    animations++;   // FM3 has no moving parts: no FM3 car has .gr2 / animation events (0 of 311; user 2026-11-29)
                    continue;
                }
                if (name.StartsWith("digitalgauge/") || name.StartsWith("digitalgauge\\"))
                {
                    continue;   // FM3 keeps the dash outside the car zip (PortDash)
                }
                if (name.StartsWith("stripped_") || name == "physicsdefinition.bin" || name == "manufacturercolors.xml")
                {
                    continue;   // FH only: stripped_* models are index-less copies, the other two FM3 does not read
                }
                byte[] data;
                if (prepared == null || !prepared.TryGetValue(name, out data))
                {
                    data = from.Read(entry);
                }
                if (name == "shadersettings.xml" && donor.Find("shadersettings.xml") != null)
                {
                    // FM4's file names FM4-only materials (lights_glass) and parameters; FM3's own car file names FM3's.
                    data = donor.Read(donor.Find("shadersettings.xml"));
                    this.Line("shadersettings.xml: the donor's (FM4's names materials FM3 lacks)");
                }
                if (name.EndsWith(".carbin"))
                {
                    CarbinModel model = new CarbinModel(data);
                    ToMotorsport3(model);
                    this.RenameMaterials(model, name);
                    data = model.ToBytes();
                    // Every mesh into the draw pass of its FM3 material and every part's see-through flag as its meshes say
                    // (MaterialSlots, FM3's rule on all its stock files): a review fix gave glass to a mesh left in the
                    // opaque pass, which FM3 does not draw (FH traffic Yukon tail light glass lights_gls_* 2026-11-22, as
                    // the FH2 595 in FM4 on 2026-11-08).
                    MaterialSlots slots = new MaterialSlots(data);
                    data = slots.ToBytes();
                    if (slots.Fixes.Count > 0)
                    {
                        this.Line("  {0}: draw pass / see-through flag as FM3 has them: {1}", name, string.Join(", ", slots.Fixes.ToArray()));
                    }
                    if (name.Contains("_caliper") || name.Contains("_rotor"))
                    {
                        name = name.Replace("_lod0.carbin", ".carbin");
                    }
                    models++;
                }
                else if (name.EndsWith(".xds"))
                {
                    data = Fm3Textures.FromMotorsport4(data, name);
                    textures++;
                }
                else if (name == "carattribs.xml")
                {
                    if (horizon)
                    {
                        data = this.HorizonCarAttributes(data, donor);
                    }
                    else
                    {
                        data = this.Motorsport4CarAttributes(data);
                    }
                    data = WithoutAnimations(data);
                }
                if (name.StartsWith(oldPrefix))
                {
                    name = newPrefix + name.Substring(oldPrefix.Length);
                }
                car.Add(name, data);
            }
            string target = Path.Combine(Path.Combine(Path.Combine(this.TargetRoot, "Media"), "Cars"), this.carName + ".zip");
            this.Line("car zip: {0} models, {1} textures converted, {2} entries (headers of {3})", models, textures, car.Entries.Count, this.DonorMediaName);
            if (animations > 0)
            {
                this.Line("car zip: {0} animation file(s) (.gr2, caranimationevents.xml) and CarAttribs <Animations> left out: FM3 has no moving parts, the parts stay still", animations);
            }
            if (horizon)
            {
                this.HorizonCarSteps(car, donor, from, newPrefix, horizonMain, traffic);
            }
            this.ReviewMaterials();
            ForzaZip dash = this.ProgramGauge(car, from.Entries.Exists(delegate(ForzaZip.Entry e) { return e.Name.EndsWith(".fbf", StringComparison.OrdinalIgnoreCase); }));
            this.SaveNew(car, target, null);
            this.PortDash(dash ?? from, dash == null && horizon);
        }

        // The window's Digital gauge: its screen into the finished car, its dash (FM4's form) for PortDash. Null: not asked for, or a dash of its own.
        private ForzaZip ProgramGauge(ForzaZip car, bool hasDash)
        {
            if (this.DigitalGauge && hasDash)
            {
                this.Line("digital gauge: the car has its own dash, kept");
            }
            return (this.DigitalGauge && !hasDash) ? CarPort.Motorsport3DigitalGauge(car, this.carName.ToLowerInvariant(), this.MediaName, this.Report) : null;
        }

        private bool IsHorizonSource
        {
            get { return this.sourceGame == ForzaGame.Horizon1 || this.sourceGame == ForzaGame.Horizon2; }
        }

        private string SourceGameName
        {
            get { return (this.sourceGame == ForzaGame.Horizon1) ? "FH1" : (this.sourceGame == ForzaGame.Horizon2) ? "FH2" : (this.sourceGame == ForzaGame.Motorsport2) ? "FM2" : "FM4"; }
        }

        // An FH engine without its own engine tuning: the FM3 DONOR's stock engine tuning under the engine's name (FM3's own file, never
        // another game's; the rule CarPort.Sound applies with the FM4 donor). Null when the donor's has none either.
        private byte[] DonorEngineTuning(ForzaZip fm3Zip, string[] kind, string media)
        {
            object donorEngine = this.target.Scalar("SELECT e.MediaName FROM List_UpgradeEngine u JOIN Data_Engine e ON e.EngineID = u.EngineID WHERE u.Ordinal = ? AND u.IsStock = 1", this.donorId);
            ForzaZip.Entry entry = (donorEngine as string == null) ? null : fm3Zip.Find((string) donorEngine + kind[2]);
            if (entry == null)
            {
                return null;
            }
            this.Line("sound: {0}{1} = the FM3 donor's engine {2}{1} ({3} has none for this engine)", media, kind[2], donorEngine, this.SourceGameName);
            return fm3Zip.Read(entry);
        }

        // FH source (direct port, docs/DIRECT_PORTS.md phase 3 step 1): the model steps the chain through FM4 made on its FM4-form
        // stage, here on the FH models before their FM3 conversion (the editing code reads FH, not FM3): the FH "no geometry at
        // this LOD" dummies out (CarPort.ConvertModel), FM4's long-mesh split as today (user 2026-12-11), and the cockpit parts
        // the FM3 donor keeps in its _lod0 file moved there, headlights always (CarPort.MoveSectionsToLod0 with the FM3 donor's
        // list, user 2026-12-11; not for traffic cars, their close-up files are rebuilt; Port.ini [Lod0] MoveSections = off
        // keeps the FH layout). Brakes are left to their own converter. Returns the changed entries (lower-case names) and
        // the main model in FH form (livery masks, collision).
        private Dictionary<string, byte[]> PrepareHorizonModels(ForzaZip from, ForzaZip donor, string prefix, bool traffic, out CarbinModel main)
        {
            Dictionary<string, byte[]> changed = new Dictionary<string, byte[]>();
            Dictionary<string, CarbinModel> models = new Dictionary<string, CarbinModel>();
            List<string> touched = new List<string>();
            main = null;
            foreach (ForzaZip.Entry entry in from.Entries)
            {
                string name = entry.Name.ToLowerInvariant();
                if (!name.EndsWith(".carbin") || name.StartsWith("stripped_") || name.Contains("_caliper") || name.Contains("_rotor"))
                {
                    continue;
                }
                CarbinModel model = new CarbinModel(from.Read(entry));
                models[name] = model;
                if (name == prefix + ".carbin")
                {
                    main = model;
                }
                int dummies = CarPort.RemoveHorizonLodDummies(model);
                List<string[]> renamed;
                List<string> split = model.SplitLongSubSections(out renamed, true);
                if (dummies > 0)
                {
                    this.Line("  {0}: {1} FH LOD dummies left out (<part>_LODn: the part simply lacks that LOD)", name, dummies);
                }
                foreach (string line in split)
                {
                    this.Line("  {0}: long mesh split (FM4's rule, as the chain did): {1}", name, line);
                }
                if (dummies > 0 || split.Count > 0)
                {
                    touched.Add(name);
                }
            }
            CarbinModel lod0, cockpit;
            ForzaZip.Entry donorEntry = donor.Find(this.DonorMediaName.ToLowerInvariant() + "_lod0.carbin");
            if (!traffic && PortSettings.Get("Lod0", "MoveSections", "on").ToLowerInvariant() != "off"
                && models.TryGetValue(prefix + "_lod0.carbin", out lod0) && models.TryGetValue(prefix + "_cockpit.carbin", out cockpit) && donorEntry != null)
            {
                List<string> moved = CarPort.Lod0Moves(lod0, cockpit, new CarbinModel(donor.Read(donorEntry), true));
                foreach (string name in moved)
                {
                    lod0.ImportSection(cockpit, name, name, false);
                    cockpit.RemoveSection(name);
                }
                if (moved.Count > 0)
                {
                    touched.Add(prefix + "_lod0.carbin");
                    touched.Add(prefix + "_cockpit.carbin");
                    this.Line("lod0 parts: {0} moved from the cockpit file to the _lod0 file (the FM3 donor {1} keeps them there, headlights always; they deform in the LOD 0)", string.Join(", ", moved.ToArray()), this.DonorMediaName);
                }
            }
            foreach (string name in touched)
            {
                changed[name] = models[name].ToBytes();
            }
            return changed;
        }

        // FH source (direct port step 2): the FH car's CarAttribs on the FM3 DONOR's file as the base, as the chain did on the FM4
        // donor's (CarPort.ConvertCarAttributes: gauges with repeated ticks cut, driver / hands / steering wheel, Gauges and
        // PartDropValues the car's; ConvertDamage: the car's damage, softer parts to the standard + ScalarBonus; no Animations,
        // FM3 has no moving parts), backfire direction the car's own (CarPort.BackfireDirection). A donor without the file:
        // the FH file as it is.
        private byte[] HorizonCarAttributes(byte[] data, ForzaZip donor)
        {
            ForzaZip.Entry template = donor.Find("carattribs.xml");
            if (template == null)
            {
                this.Line("carattribs.xml: the FM3 donor {0} has none: the FH file as it is", this.DonorMediaName);
                return data;
            }
            string source = Encoding.UTF8.GetString(data);
            List<string> kept = new List<string>();
            string skeleton = Encoding.UTF8.GetString(donor.Read(template));
            string from = this.DonorMediaName;
            if (!IsFullMotorsport3Attributes(skeleton))
            {
                string other;
                string text = this.FullMotorsport3Attributes(out other);
                if (text != null)
                {
                    this.Line("carattribs.xml: the FM3 donor {0}'s file is a short / old one (no root Version 15 with <Gauges>, or zeroed damage): {1}'s is the base instead, so the car's driver, hands and gauges have their elements", this.DonorMediaName, other);
                    skeleton = text;
                    from = other;
                }
            }
            byte[] converted = CarPort.ConvertCarAttributes(source, skeleton, false, this.Report, kept, true);
            this.Line("carattribs.xml: the FM3 car {0}'s file with the car's values; the donor's: {1}", from, (kept.Count == 0) ? "nothing" : string.Join("; ", kept.ToArray()));
            return Encoding.UTF8.GetBytes(this.Motorsport3AttributeShape(Encoding.UTF8.GetString(converted), source));
        }

        // A base the car's values fit into: FM3's full layout (root Version 15 with the <Gauges> block, 226 of 311 cars), not a short
        // v3 / v4 file (no driver hands, no debris), a v10-v14 one (empty damage, gauges at the top level) or a zeroed block
        // (<UseDamageValues/>, 37 cars) (fm3attribs survey 2026-12-11).
        private static bool IsFullMotorsport3Attributes(string text)
        {
            return Regex.IsMatch(text, "<CarAttributes\\s+Version=\"15\"") && text.Contains("<Gauges>") && text.Contains("<DriverHandsOffset") && !text.Contains("<UseDamageValues");
        }

        // The first FM3 car (by name) whose carattribs.xml is a full one; null when none reads.
        private string FullMotorsport3Attributes(out string car)
        {
            car = null;
            string cars = Path.Combine(Path.Combine(this.TargetRoot, "Media"), "Cars");
            string[] zips = Directory.Exists(cars) ? Directory.GetFiles(cars, "*.zip") : new string[0];
            Array.Sort(zips, StringComparer.OrdinalIgnoreCase);
            foreach (string zip in zips)
            {
                try
                {
                    ForzaZip other = new ForzaZip(zip);
                    ForzaZip.Entry entry = other.Find("carattribs.xml");
                    if (entry == null)
                    {
                        continue;
                    }
                    string text = Encoding.UTF8.GetString(other.Read(entry));
                    if (IsFullMotorsport3Attributes(text))
                    {
                        car = Path.GetFileNameWithoutExtension(zip);
                        return text;
                    }
                }
                catch (Exception)
                {
                    // not a readable car zip: the next one
                }
            }
            return null;
        }

        // An FM4 car's own carattribs in FM3's shape (direct ports 2026-12-11; was copied as FM4 has it, 11 extra gauges): FM3's elements are a
        // strict subset of FM4's (fm3attribs survey, 300 FM3 / 316 FM4 files), so the car's file stays, only what FM3 never has goes
        // (Motorsport3AttributeShape; Animations by WithoutAnimations after this) and the root Version 16 / 17 becomes 15, FM3's highest
        // (226 of its files). Driver is Version 6 in both games. Every value is the car's own.
        private byte[] Motorsport4CarAttributes(byte[] data)
        {
            string text = Encoding.UTF8.GetString(data);
            string shaped = this.Motorsport3AttributeShape(text, text);
            Match root = Regex.Match(shaped, "<CarAttributes\\s+Version=\"(\\d+)\"");
            int version;
            if (root.Success && int.TryParse(root.Groups[1].Value, out version) && version > 15)
            {
                shaped = shaped.Substring(0, root.Groups[1].Index) + "15" + shaped.Substring(root.Groups[1].Index + root.Groups[1].Length);
                this.Line("  carattribs: root Version {0} -> 15 (FM3's highest)", version);
            }
            if (shaped == text)
            {
                return data;
            }
            this.Line("carattribs.xml: the car's own in FM3's shape");
            return Encoding.UTF8.GetBytes(shaped);
        }

        // FM3's own carattribs (survey of its 300 files, E:\DEV\fm4dev\DirectPorts\fm3attribs): gauges Speed, Tach, Fuel, Boost only
        // (FH's other 11 kinds out), no Version on DamageScrape, General = OpenCockpit only (no backfire attributes: FM3 has no
        // flames), the car's own OpenCockpit when its file has one. FM3's standard damage is FM4's (131 cars, 5/35/98), so
        // ConvertDamage's constants hold as they are.
        private static readonly string[] Motorsport3Gauges = { "Speed", "Tach", "Fuel", "Boost" };

        private string Motorsport3AttributeShape(string text, string source)
        {
            List<string> dropped = new List<string>();
            Match gauges = Regex.Match(text, "<Gauges>.*?</Gauges>", RegexOptions.Singleline);
            if (gauges.Success)
            {
                MatchEvaluator keep = delegate(Match gauge)
                {
                    if (Array.IndexOf(Motorsport3Gauges, gauge.Groups[1].Value) >= 0)
                    {
                        return gauge.Value;
                    }
                    dropped.Add(gauge.Groups[1].Value);
                    return "";
                };
                string block = Regex.Replace(gauges.Value, "[ \\t]*<(\\w+) NumTicks=\"\\d+\">.*?</\\1>\\r?\\n?", keep, RegexOptions.Singleline);
                block = Regex.Replace(block, "[ \\t]*<(\\w+) NumTicks=\"\\d+\"\\s*/>\\r?\\n?", keep);
                text = text.Substring(0, gauges.Index) + block + text.Substring(gauges.Index + gauges.Length);
            }
            if (dropped.Count > 0)
            {
                this.Line("  carattribs: gauges FM3 does not have left out: {0}", string.Join(", ", dropped.ToArray()));
            }
            text = Regex.Replace(text, "(<DamageScrape\\b[^>]*?)\\s+Version=\"[^\"]*\"", "$1");
            Match general = Regex.Match(text, "<General\\b[^>]*/>");
            if (general.Success)
            {
                Match open = Regex.Match(source, "<General\\b[^>]*\\bOpenCockpit=\"([^\"]*)\"");
                Match donorOpen = Regex.Match(general.Value, "\\bOpenCockpit=\"([^\"]*)\"");
                string value = open.Success ? open.Groups[1].Value : (donorOpen.Success ? donorOpen.Groups[1].Value : "0");
                string shaped = "<General OpenCockpit=\"" + value + "\"/>";
                if (shaped != general.Value)
                {
                    this.Line("  carattribs: General as FM3 has it: {0} (was {1})", shaped, general.Value);
                }
                text = text.Substring(0, general.Index) + shaped + text.Substring(general.Index + general.Length);
            }
            return text;
        }

        // FH traffic car (direct port step 6c): its camera data was never usable in FH and is generated, as the chain did
        // (CarPort.SteeringWheelPosition + TrafficCameras, user 2026-10-18) and then took to FM3 (CockpitCamera): CameraOverrides all 0
        // but the hood (steering wheel point + CarCamera.HoodHeightFromWheel / HoodZFromWheel) and the cockpit eye (FM3 part 4 +
        // offset = the wheel point + the game's default eye (0, 0.21, -0.51)); CarPartPositions 0-3 (lights) from the main model's body
        // box by the 313-car FM4 rule, part 4 = wheel point + (0, -0.057, 0.015). The wheel point is the REBUILT cockpit's
        // steering_wheel (the FH zip in memory, models before the FM3 conversion).
        private void HorizonTrafficCameras(ForzaZip stage, CarbinModel main)
        {
            ForzaZip.Entry cockpitEntry = stage.Find(this.MediaName.ToLowerInvariant() + "_cockpit.carbin");
            Microsoft.Xna.Framework.Vector3 point;
            if (cockpitEntry == null || !CarCamera.SteeringWheelFromModel(new CarbinModel(stage.Read(cockpitEntry)), out point))
            {
                this.Line("  WARNING traffic car cameras: no steering_wheel in the rebuilt cockpit, camera data left as copied");
                return;
            }
            List<string> columns = new List<string>();
            List<string> names = new List<string>();
            List<string> zeros = new List<string>();
            foreach (object[] column in this.target.Query("PRAGMA table_info(CameraOverrides)").Rows)
            {
                string name = (string) column[1];
                if (name != "CarId")
                {
                    columns.Add(SqliteDatabase.Quote(name) + " = 0");
                    names.Add(SqliteDatabase.Quote(name));
                    zeros.Add("0");
                }
            }
            // R28 (GMC_YukonXL_01 into FM3, 2026-12-13): 9 FH1 and 3 FH2 traffic cars have no CameraOverrides row (FH1 Camry,
            // Explorer, F350, Focus ZX4, Corolla DX, Express, Durango, Yukon XL, XC70; FH2 Transit, box truck, bus), so the
            // UPDATEs below changed nothing: hood camera at the car's origin (KO), cockpit eye without its offset (low).
            // FM3 has a row for every car (0 of 311 without): the row is added, as CarCamera does into FM4.
            if (this.target.Query("SELECT 1 FROM CameraOverrides WHERE CarId = ?", this.carId).Rows.Count == 0)
            {
                this.target.Execute("INSERT INTO CameraOverrides (CarId, " + string.Join(", ", names.ToArray()) + ") VALUES (?, " + string.Join(", ", zeros.ToArray()) + ")", this.carId);
                this.Line("  traffic car: CameraOverrides {0} added (the source has no row)", this.carId);
            }
            this.target.Execute("UPDATE CameraOverrides SET " + string.Join(", ", columns.ToArray()) + " WHERE CarId = ?", this.carId);
            double hoodHeight = Math.Round((double) (point.Y + CarCamera.HoodHeightFromWheel), 6);
            double hoodZ = Math.Round((double) (point.Z + CarCamera.HoodZFromWheel), 6);
            Microsoft.Xna.Framework.Vector3 part4 = new Microsoft.Xna.Framework.Vector3(point.X, point.Y - 0.057f, point.Z + 0.015f);
            double[] eye = { Math.Round((double) (point.X - part4.X), 4), Math.Round(0.21 + point.Y - part4.Y, 4), Math.Round(-0.51 + point.Z - part4.Z, 4) };
            this.target.Execute("UPDATE CameraOverrides SET CamHoodHeightOffset = ?, CamHoodZOffset = ?, CamCockpitOffsetX = ?, CamCockpitOffsetY = ?, CamCockpitOffsetZ = ? WHERE CarId = ?",
                hoodHeight, hoodZ, eye[0], eye[1], eye[2], this.carId);
            this.Line("  traffic car: camera data generated, the source's is not used (CameraOverrides 0 but hood {0}, {1} and cockpit eye {2}, {3}, {4})", hoodHeight, hoodZ, eye[0], eye[1], eye[2]);
            CarbinModel.Section body = (main == null) ? null : main.Find("body");
            if (body == null)
            {
                this.Line("    CarPartPositions 0-3 kept: the main model has no body section");
            }
            else
            {
                float[] b = body.Bounds;
                float maxX = Math.Max(Math.Abs(b[0] + b[3]), Math.Abs(b[0] + b[6]));
                float minY = b[1] + b[4];
                float front = -(b[2] + b[5]), rear = -(b[2] + b[8]);   // model Z backward
                float x = 0.675f * maxX;
                this.SetPart(0, -x, minY + 0.489f, front - 0.216f, "front light L");
                this.SetPart(1, x, minY + 0.489f, front - 0.216f, "front light R");
                this.SetPart(2, -x, minY + 0.635f, rear + 0.143f, "rear light L");
                this.SetPart(3, x, minY + 0.635f, rear + 0.143f, "rear light R");
            }
            this.SetPart(4, part4.X, part4.Y, part4.Z, "next to the steering wheel");
            this.SetPart(9, point.X, point.Y, point.Z, "steering wheel, from the rebuilt cockpit");
        }

        private void SetPart(long part, float x, float y, float z, string what)
        {
            double px = Math.Round((double) x, 6), py = Math.Round((double) y, 6), pz = Math.Round((double) z, 6);
            if (this.target.Execute("UPDATE CarPartPositions SET PartPosX = ?, PartPosY = ?, PartPosZ = ? WHERE Ordinal = ? AND PartId = ?", px, py, pz, this.carId, part) == 0)
            {
                this.target.Execute("INSERT INTO CarPartPositions (ID, Ordinal, PartId, PartPosX, PartPosY, PartPosZ) VALUES (?, ?, ?, ?, ?, ?)", (this.carId * 1000) + part, this.carId, part, px, py, pz);
            }
            this.Line(string.Format(CultureInfo.InvariantCulture, "    CarPartPositions {0} part {1} ({2}) = {3}, {4}, {5}", this.carId, part, what, px, py, pz));
        }

        // FH source, after the car zip is filled: livery masks made from the FH main model when the source has none (as the
        // chain, CarPort.LiveryMasks) and a placeholder collision rebuilt (user rule: invalid collisions fixed automatically;
        // CarPort.ReplacePlaceholderCollision, the FM3 donor's maxdata.xml as the fallback spheres, sizes from the FM3 rows).
        private void HorizonCarSteps(ForzaZip car, ForzaZip donor, ForzaZip from, string prefix, CarbinModel main, bool traffic)
        {
            if (main == null)
            {
                return;
            }
            if (traffic && this.cockpitFromLod1)
            {
                this.HorizonTrafficCameras(from, main);
            }
            CarPort.LiveryMasks(car, prefix, main, true, delegate(string format, object[] args) { this.Line(format, args); });
            byte[] mainData = main.ToBytes();
            CarPort.ReplacePlaceholderCollision(car, donor, prefix, from, mainData, traffic, delegate
            {
                double y = Convert.ToDouble(this.target.Scalar("SELECT PartPosY FROM CarPartPositions WHERE Ordinal = ? AND PartId = 5", this.carId) ?? 0.0, CultureInfo.InvariantCulture);
                object[] tyre = this.target.Query("SELECT FrontTireWidthMM, FrontTireAspect, FrontWheelDiameterIN FROM Data_Car WHERE Id = ?", this.carId).Rows[0];
                return new object[] { y, tyre };
            }, delegate(string text) { this.Line("{0}", text); }, null);
        }

        // A source model in FM3's layout straight from its own game's layout (direct ports, docs/DIRECT_PORTS.md): FM4 ->
        // ConvertMotorsport4ToMotorsport3, FH1 / FH2 -> ConvertHorizonToMotorsport3 (no FM4 form in between).
        private static string ToMotorsport3(CarbinModel model)
        {
            return model.IsHorizon ? model.ConvertHorizonToMotorsport3() : model.ConvertMotorsport4ToMotorsport3();
        }

        // CarAttribs.xml without its <Animations> element (FM3 reads no Granny animations); the rest byte for byte, BOM kept.
        private static byte[] WithoutAnimations(byte[] data)
        {
            bool bom = data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF;
            string text = Encoding.UTF8.GetString(data, bom ? 3 : 0, data.Length - (bom ? 3 : 0));
            string cut = System.Text.RegularExpressions.Regex.Replace(text, @"[ \t]*<Animations\s*/>\r?\n?|[ \t]*<Animations>.*?</Animations>\r?\n?", "",
                System.Text.RegularExpressions.RegexOptions.Singleline | System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (cut.Length == text.Length)
            {
                return data;
            }
            byte[] body = Encoding.UTF8.GetBytes(cut);
            if (!bom)
            {
                return body;
            }
            byte[] withBom = new byte[body.Length + 3];
            withBom[0] = 0xEF;
            withBom[1] = 0xBB;
            withBom[2] = 0xBF;
            Buffer.BlockCopy(body, 0, withBom, 3, body.Length);
            return withBom;
        }

        // The FM4 car's digital dash as FM3 keeps it: Data_Car.GaugeID -> List_DigitalGauges.MediaName "Dash_<car>" -> Media\DigitalGauges\Dash_<car>.zip
        // (dash_<car>.fbf/.bgf/.bsg, Fm3Dash) and the images in Media\UI\Textures.zip under UI4\Dashboards\<car>\ (converted by Fm3Textures; an image
        // whose file FM3's shared MFD_* folders already hold keeps FM3's). A car without a dash gets GaugeID -1, not the donor's dash. A dash that
        // uses properties no FM3 dash has is left out unless AllowFm4OnlyDash.
        private void PortDash(ForzaZip from, bool horizonLayout)
        {
            string stem = "digitalgauge/dash_" + this.MediaName.ToLowerInvariant();
            ForzaZip.Entry fbfEntry = from.Find(stem + ".fbf") ?? from.Find(stem.Replace('/', (char) 92) + ".fbf");
            ForzaZip.Entry bgfEntry = from.Find(stem + ".bgf") ?? from.Find(stem.Replace('/', (char) 92) + ".bgf");
            ForzaZip.Entry bsgEntry = from.Find(stem + ".bsg") ?? from.Find(stem.Replace('/', (char) 92) + ".bsg");
            if (fbfEntry == null || bgfEntry == null || bsgEntry == null)
            {
                this.target.Execute("UPDATE Data_Car SET GaugeID = -1 WHERE Id = ?", this.carId);
                this.Line("dash: the FM4 car has none, GaugeID -1 (not the donor's)");
                return;
            }
            byte[] bgfData = from.Read(bgfEntry);
            byte[] fbfData = from.Read(fbfEntry);
            if (horizonLayout)
            {
                // FH dash (direct port step 3): the FH .fbf text records in the 0x3EF layout FM4 and FM3 share (FH writes 0x3F0,
                // CarPort.ConvertAnarkLayout), and FH font names (horizon_dg*) to the FM4 family names DashFonts.ToFm3 below maps
                // to FM3's: the same two steps the chain made, so the dash comes out as before.
                int layers;
                fbfData = CarPort.ConvertAnarkLayout(fbfData, out layers);
                int renamedFonts;
                List<string> noRule = new List<string>();
                bgfData = DashFonts.Fix(bgfData, out renamedFonts, noRule);
                this.Line("dash: FH layout -> {0} text layers in the FM3 / FM4 layout, {1} FH font names to their family", layers, renamedFonts);
            }
            AnarkBgf bgf = AnarkBgf.Read(bgfData);
            List<string> fm4Only = Fm3Dash.Fm4OnlyProperties(bgf);
            if (fm4Only.Count > 0)
            {
                this.Line("dash: uses properties no FM3 dash has ({0}){1}", string.Join(", ", fm4Only.ToArray()), this.AllowFm4OnlyDash ? ", ported anyway" : ", left out (GaugeID -1)");
                if (!this.AllowFm4OnlyDash)
                {
                    this.target.Execute("UPDATE Data_Car SET GaugeID = -1 WHERE Id = ?", this.carId);
                    return;
                }
            }
            string texturesPath = Path.Combine(Path.Combine(Path.Combine(this.TargetRoot, "Media"), "UI"), "Textures.zip");
            ForzaZip textures = new ForzaZip(this.Read(texturesPath));
            Dictionary<string, string> shared = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (ForzaZip.Entry entry in textures.Entries)
            {
                string entryName = entry.Name.Replace((char) 92, '/');
                if (entryName.StartsWith("UI4/Dashboards/MFD_", StringComparison.OrdinalIgnoreCase) && !shared.ContainsKey(Path.GetFileNameWithoutExtension(entryName)))
                {
                    shared[Path.GetFileNameWithoutExtension(entryName)] = entryName;
                }
            }
            Dictionary<string, byte[]> images = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            List<string> sharedUsed = new List<string>();
            List<string> missing = new List<string>();
            const string ui = @"GAME:\MEDIA\UI\TEXTURES\";
            string folder = this.carName.ToUpperInvariant();
            List<string> unknownFonts = new List<string>();
            byte[] fbf = Fm3Dash.ToMotorsport3(fbfData, bgf, delegate(string path)
            {
                string name = Path.GetFileNameWithoutExtension(path.Replace((char) 92, '/'));
                string sharedEntry;
                if (shared.TryGetValue(name, out sharedEntry))
                {
                    if (!sharedUsed.Contains(name))
                    {
                        sharedUsed.Add(name);
                    }
                    return ui + sharedEntry.Substring(0, sharedEntry.Length - 4).Replace('/', (char) 92).ToUpperInvariant() + ".TGA";
                }
                if (!images.ContainsKey(name))
                {
                    ForzaZip.Entry image = from.Find("digitalgauge/" + name + ".xds") ?? from.Find("digitalgauge\\" + name + ".xds");
                    if (image == null)
                    {
                        if (!missing.Contains(name))
                        {
                            missing.Add(name);
                        }
                        return null;
                    }
                    images[name] = Fm3Textures.FromMotorsport4(from.Read(image), image.Name);
                }
                return ui + @"UI4\DASHBOARDS\" + folder + (char) 92 + name.ToUpperInvariant() + ".TGA";
            }, unknownFonts);
            int fontsChanged;
            List<string> unknownBgf = new List<string>();
            bgfData = DashFonts.Fix(bgfData, out fontsChanged, unknownBgf, true);
            foreach (string font in unknownBgf)
            {
                if (!unknownFonts.Contains(font))
                {
                    unknownFonts.Add(font);
                }
            }
            string mediaName = "Dash_" + this.carName;
            object existing = this.target.Scalar("SELECT GaugeID FROM List_DigitalGauges WHERE MediaName = ? COLLATE NOCASE", mediaName);
            long gauge = (existing == null) ? DbIds.Next(this.target, "List_DigitalGauges", "GaugeID", ForzaGame.Motorsport3) : Convert.ToInt64(existing, CultureInfo.InvariantCulture);
            if (existing == null)
            {
                this.target.Execute("INSERT INTO List_DigitalGauges (GaugeID, MediaName) VALUES (?, ?)", gauge, mediaName);
            }
            this.target.Execute("UPDATE Data_Car SET GaugeID = ? WHERE Id = ?", gauge, this.carId);
            // The new gauge zip takes its headers from an FM3 dash zip.
            string likeName = this.target.Scalar("SELECT g.MediaName FROM List_DigitalGauges g WHERE g.GaugeID <> ? ORDER BY g.GaugeID LIMIT 1", gauge) as string;
            string like = (likeName == null) ? null : Path.Combine(Path.Combine(Path.Combine(this.TargetRoot, "Media"), "DigitalGauges"), likeName + ".zip");
            if (like == null || !File.Exists(like))
            {
                this.Line("dash: WARNING no FM3 dash zip to copy headers from, the car goes without a dash");
                this.target.Execute("UPDATE Data_Car SET GaugeID = -1 WHERE Id = ?", this.carId);
                return;
            }
            ForzaZip gauges = ForzaZip.CreateLike(new ForzaZip(like));
            string entryStem = "dash_" + this.carName.ToLowerInvariant();
            gauges.Add(entryStem + ".fbf", fbf);
            gauges.Add(entryStem + ".bgf", bgfData);
            gauges.Add(entryStem + ".bsg", from.Read(bsgEntry));
            this.SaveNew(gauges, Path.Combine(Path.Combine(Path.Combine(this.TargetRoot, "Media"), "DigitalGauges"), mediaName + ".zip"), like);
            if (images.Count > 0)
            {
                foreach (KeyValuePair<string, byte[]> image in images)
                {
                    string entryName = "UI4/Dashboards/" + this.carName + "/" + image.Key;
                    if (textures.Find(entryName + ".xds") != null)
                    {
                        textures.Replace(textures.Find(entryName + ".xds"), image.Value);
                    }
                    else
                    {
                        textures.Add(entryName + ".xds", image.Value);
                    }
                }
                Directory.CreateDirectory(Path.GetDirectoryName(this.Out(texturesPath)));
                textures.Save(this.Out(texturesPath));
                if (!this.changedZips.Contains(texturesPath))
                {
                    this.changedZips.Add(texturesPath);
                }
            }
            this.Line("dash: gauge {0} {1}: {2} images added to UI\\Textures.zip, {3} shared MFD images of FM3 used, {4} font names changed", gauge, mediaName, images.Count, sharedUsed.Count, fontsChanged);
            if (missing.Count > 0)
            {
                this.Line("dash: WARNING images not in the FM4 zip, left as they were: {0}", string.Join(", ", missing.ToArray()));
            }
            if (unknownFonts.Count > 0)
            {
                this.Line("dash: WARNING font {0} has no FM3 equivalent rule", string.Join(", ", unknownFonts.ToArray()));
            }
        }

        // Materials FM4 added that FM3 draws with another name (lights_glass is FM3's detail_glass_clear on the Supra's headlights).
        private static readonly string[][] MaterialNames = { new string[] { "lights_glass", "detail_glass_clear" } };

        // The review of the car's materials for FM3 (2026-11-21; the target is FM3, so FM3's cars are the measure): a
        // material no FM3 car uses in that kind of file and LOD (ShaderProfiles.IsUsed, the survey of FM3's 311 cars) is an
        // issue, with FM3's own materials as choices. A fix (Fixes "material:<name>" -> an FM3 material) is the user's
        // choice, done here on every model file, brakes included; where the chosen name is not FM3's in a file but its
        // _lod0 twin is (tail_light / tail_light_lod0), the twin is written. Nothing is renamed on its own.
        public Dictionary<string, object> Fixes;
        public readonly List<CarPort.Issue> Issues = new List<CarPort.Issue>();
        private readonly List<string> unknownOrder = new List<string>();
        private readonly Dictionary<string, List<string>> unknownParts = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<string[]>> unknownPlaces = new Dictionary<string, List<string[]>>(StringComparer.Ordinal);   // list, part
        private readonly Dictionary<string, List<string>> unknownNow = new Dictionary<string, List<string>>(StringComparer.Ordinal);          // the names a fix gave it
        private int materialsRenamed;
        private readonly List<string> emptyParts = new List<string>();   // <part>_LODn dummies left out of the review

        private static string LodTwin(string material)
        {
            return material.EndsWith("_lod0", StringComparison.Ordinal) ? material.Substring(0, material.Length - 5) : material + "_lod0";
        }

        private void RenameMaterials(CarbinModel model, string fileName)
        {
            foreach (CarbinModel.Section section in model.Sections)
            {
                foreach (CarbinModel.SubSection sub in section.SubSections)
                {
                    foreach (string[] pair in MaterialNames)
                    {
                        if (sub.Name == pair[0])
                        {
                            sub.Name = pair[1];
                        }
                    }
                    string original = sub.Name;
                    string list = Fm4MaterialUse.ListName(false, fileName, sub.Lod);
                    if (CarPort.IsEmptyPart(section, sub))
                    {
                        // <part>_LODn: an empty-part dummy (a 0.2 m cube or a few-index LOD 2-5 subsection, FH traffic and
                        // FM4's own cars alike), never seen; out of the review as in the FM4 port (user 2026-10-18,
                        // again 2026-11-22: bumperFa_LOD3..5 / bumperRa_LOD1..4 listed in the FM3 Review)
                        if (!this.emptyParts.Contains(original))
                        {
                            this.emptyParts.Add(original);
                        }
                        continue;
                    }
                    object chosen;
                    if (this.Fixes != null && this.Fixes.TryGetValue("material:" + original, out chosen) && chosen is string && ((string) chosen).Length > 0)
                    {
                        string to = (string) chosen;
                        if (!ShaderProfiles.IsUsed(ShaderProfile.Fm3, list, to) && ShaderProfiles.IsUsed(ShaderProfile.Fm3, list, LodTwin(to)))
                        {
                            to = LodTwin(to);
                        }
                        if (to != original)
                        {
                            sub.Name = to;
                            this.materialsRenamed++;
                        }
                    }
                    if (ShaderProfiles.IsUsed(ShaderProfile.Fm3, list, sub.Name))
                    {
                        continue;
                    }
                    if (!this.unknownParts.ContainsKey(original))
                    {
                        this.unknownOrder.Add(original);
                        this.unknownParts[original] = new List<string>();
                        this.unknownPlaces[original] = new List<string[]>();
                        this.unknownNow[original] = new List<string>();
                    }
                    if (!this.unknownParts[original].Contains(section.Name))
                    {
                        this.unknownParts[original].Add(section.Name);
                    }
                    string part = section.Name;
                    if (!this.unknownPlaces[original].Exists(delegate(string[] p) { return p[0] == list && p[1] == part; }))
                    {
                        this.unknownPlaces[original].Add(new string[] { list, part });
                    }
                    if (sub.Name != original && !this.unknownNow[original].Contains(sub.Name))
                    {
                        this.unknownNow[original].Add(sub.Name);
                    }
                }
            }
        }

        // The issues of the materials RenameMaterials found not FM3's, with their choices: first what FM3's cars give those
        // parts (recommended: the materials found on the most of them, then on the most cars), then FM3's other materials
        // of those lists. Names are shown once (tail_light stands for tail_light_lod0 too, see RenameMaterials).
        private void ReviewMaterials()
        {
            if (this.materialsRenamed > 0)
            {
                this.Line("materials: {0} mesh(es) renamed to the FM3 material chosen in the review", this.materialsRenamed);
            }
            if (this.emptyParts.Count > 0)
            {
                this.Line("materials: empty parts, not reviewed: {0}", string.Join(", ", this.emptyParts.ToArray()));
            }
            List<string> left = new List<string>();
            foreach (string material in this.unknownOrder)
            {
                string where = string.Join(" ", this.unknownParts[material].ToArray());
                CarPort.Issue issue = new CarPort.Issue();
                issue.Key = "material:" + material;
                issue.Kind = "material";
                issue.Where = where;
                issue.Value = material;
                Dictionary<string, Dictionary<string, int>> byPart = new Dictionary<string, Dictionary<string, int>>(StringComparer.Ordinal);   // material -> part -> cars
                List<string> others = new List<string>();
                foreach (string[] place in this.unknownPlaces[material])
                {
                    foreach (KeyValuePair<string, int> pair in ShaderProfiles.PartMaterials(ShaderProfile.Fm3, place[0], place[1]))
                    {
                        string name = pair.Key.EndsWith("_lod0", StringComparison.Ordinal) ? LodTwin(pair.Key) : pair.Key;
                        Dictionary<string, int> cars;
                        if (!byPart.TryGetValue(name, out cars))
                        {
                            cars = new Dictionary<string, int>(StringComparer.Ordinal);
                            byPart[name] = cars;
                        }
                        int before;
                        cars.TryGetValue(place[1], out before);
                        cars[place[1]] = Math.Max(before, pair.Value);
                    }
                    foreach (KeyValuePair<string, int> pair in ShaderProfiles.PartMaterials(ShaderProfile.Fm3, place[0], null))
                    {
                        string name = pair.Key.EndsWith("_lod0", StringComparison.Ordinal) ? LodTwin(pair.Key) : pair.Key;
                        if (!others.Contains(name))
                        {
                            others.Add(name);
                        }
                    }
                }
                int partCount = this.unknownParts[material].Count;
                List<string> ranked = new List<string>(byPart.Keys);
                ranked.Sort(delegate(string a, string b)
                {
                    int c = byPart[b].Count.CompareTo(byPart[a].Count);
                    if (c == 0)
                    {
                        c = byPart[b].Values.Max().CompareTo(byPart[a].Values.Max());
                    }
                    return (c != 0) ? c : string.CompareOrdinal(a, b);
                });
                foreach (string name in ranked)
                {
                    CarPort.Choice choice = new CarPort.Choice();
                    choice.Value = name;
                    choice.Label = (partCount > 1)
                        ? string.Format(CultureInfo.InvariantCulture, "{0}   (FM3: on {1} of these {2} parts, up to {3} cars)", name, byPart[name].Count, partCount, byPart[name].Values.Max())
                        : string.Format(CultureInfo.InvariantCulture, "{0}   (FM3: {1} cars on {2})", name, byPart[name].Values.Max(), where);
                    choice.Recommended = issue.Choices.Count < 10;
                    issue.Choices.Add(choice);
                }
                others.Sort(StringComparer.OrdinalIgnoreCase);
                foreach (string name in others)
                {
                    if (!byPart.ContainsKey(name))
                    {
                        CarPort.Choice choice = new CarPort.Choice();
                        choice.Value = name;
                        choice.Label = name;
                        issue.Choices.Add(choice);
                    }
                }
                List<string> now = this.unknownNow[material];
                issue.Problem = (now.Count > 0)
                    ? string.Format("material {0}, now {1}: no FM3 car uses that there (renders black)", material, string.Join(" / ", now.ToArray()))
                    : string.Format("material {0}: no FM3 car uses it there (renders black)", material);
                if (ranked.Count > 0)
                {
                    issue.Problem += "; FM3 cars use " + ranked[0] + " most there";
                }
                issue.Suggested = null;     // the user picks
                this.Issues.Add(issue);
                left.Add((now.Count > 0) ? material + " (now " + string.Join(" / ", now.ToArray()) + ")" : material);
            }
            if (left.Count > 0)
            {
                this.Line("WARNING materials: {0} material(s) no FM3 car uses may render black; choose a fix in the Review tab (or Rename Material in the editor): {1}", left.Count, string.Join(", ", left.ToArray()));
            }
            else
            {
                this.Line("materials: every material of the car's models is one FM3's cars use in that kind of file and LOD");
            }
        }

        private void BuildWheelZips()
        {
            foreach (long id in this.wheelIds)
            {
                string media = this.source.Scalar("SELECT MediaName FROM List_Wheels WHERE ID = ?", id) as string;
                string writeAs;
                if (!this.wheelNames.TryGetValue(media ?? "", out writeAs))
                {
                    writeAs = media;    // PortWheel renames a wheel whose id is inside FM3's own range
                }
                string targetZip = GamePaths.FindMedia(this.TargetRoot, "wheels", writeAs);
                if (targetZip != null)
                {
                    this.Line("wheel zip {0}: FM3 has it, kept", media);
                    continue;
                }
                if (this.IsMotorsport2Source)
                {
                    this.Motorsport2WheelZip(media, writeAs);   // CarPortToFm3.Motorsport2.cs: the FM2 wheel model straight into FM3's layout
                    continue;
                }
                string path = this.FindSourceMedia("wheels", media);
                string donorWheel = this.donorDb.Scalar("SELECT w.MediaName FROM List_Wheels w JOIN Data_Car c ON c.StockWheelID = w.ID WHERE c.Id = ?", this.donorId) as string;
                string donorPath = (donorWheel == null) ? null : this.FindDonorMedia("wheels", donorWheel);
                if (path == null || donorPath == null)
                {
                    this.Line("wheel zip {0}: not found, skipped", media);
                    continue;
                }
                ForzaZip from = new ForzaZip(path);
                if (this.IsHorizonSource)
                {
                    // FH wheel (direct port step 6): LOD 0 rebuilt from LOD 1 where FH has a placeholder (traffic wheels), on the FH
                    // models in memory as the chain did on its FM4 stage (CarPort.RebuildWheelLod0).
                    ForzaZip stage = ForzaZip.CreateLike(from);
                    foreach (ForzaZip.Entry entry in from.Entries)
                    {
                        stage.Add(entry.Name, from.Read(entry));
                    }
                    CarPort.HorizonWheelLod0(stage, media, this.Report);
                    from = stage;
                }
                ForzaZip wheel = ForzaZip.CreateLike(new ForzaZip(donorPath));
                foreach (ForzaZip.Entry entry in from.Entries)
                {
                    string name = entry.Name.ToLowerInvariant();
                    if (name == "versiondata.xml" || name == "buildnumber.txt" || name.EndsWith("_build_report.html"))
                    {
                        continue;
                    }
                    byte[] data = from.Read(entry);
                    if (name.EndsWith(".carbin"))
                    {
                        CarbinModel model = new CarbinModel(data);
                        if (model.Type == 3)
                        {
                            // FM3 draws the stock wheel at 1.085 x the car's nominal rim radius (no morph): the conversion sizes LOD 0
                            // when the model is outside the band of FM3's own wheels (FM2 rims are modelled smaller).
                            object inches = this.target.Scalar("SELECT FrontWheelDiameterIN FROM Data_Car WHERE Id = ?", this.carId);
                            if (inches != null && !(inches is DBNull))
                            {
                                model.Motorsport3WheelRadius = 1.085 * Convert.ToDouble(inches, CultureInfo.InvariantCulture) * 0.0127;
                            }
                            // FM3 fits its tire on the LOD 0 wheel_black ring; a wheel without it (FM2-born) shows no tire.
                            string seat = model.AddTireSeatRing();
                            if (seat != null)
                            {
                                this.Line("  wheel {0}: {1}", media, seat);
                            }
                        }
                        string converted = ToMotorsport3(model);
                        foreach (string line in (converted ?? "").Replace("\r\n", "\n").Split('\n'))
                        {
                            if (line.Contains("sized for FM3") || line.Contains("morph kept"))
                            {
                                this.Line("  wheel {0}: {1}", media, line.Trim());
                            }
                        }
                        data = model.ToBytes();
                    }
                    else if (name.EndsWith(".xds"))
                    {
                        data = Fm3Textures.FromMotorsport4(data, name);
                    }
                    wheel.Add((writeAs != media && name == media.ToLowerInvariant() + ".carbin") ? writeAs.ToLowerInvariant() + ".carbin" : name, data);
                    // FM3 keeps a copy of each wheelN.xds as wheelN_lod0.xds (FM4 shares the file).
                    // A wheel that came from Forza Horizon carries its own wheelN_lod0.xds (as FM3's do): that file is used.
                    if (name.StartsWith("wheel") && name.EndsWith(".xds") && !name.Contains("_lod0") && name != "wheel.xds"
                        && from.Find(name.Replace(".xds", "_lod0.xds")) == null)
                    {
                        wheel.Add(name.Replace(".xds", "_lod0.xds"), data);
                    }
                }
                string target = Path.Combine(Path.Combine(Path.Combine(this.TargetRoot, "Media"), "Wheels"), writeAs + ".zip");
                this.Line("wheel zip {0}: {1} entries (headers of {2})", writeAs, wheel.Entries.Count, donorWheel);
                this.SaveNew(wheel, target, null);
            }
        }

        // likePath: the existing FM3 zip whose zipmanifest.xml line the new zip's line copies (null: the donor car's zip, or a wheel's).
        private void SaveNew(ForzaZip archive, string targetPath, string likePath)
        {
            string output = this.Out(targetPath);
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            archive.Save(output);
            this.newZips.Add(targetPath);
            if (likePath != null)
            {
                this.newZipLike[targetPath] = likePath;
            }
        }

        private readonly Dictionary<string, string> newZipLike = new Dictionary<string, string>();

        private void UpdateManifest()
        {
            string manifest = this.Out(ZipManifest.PathFor(this.TargetRoot));
            if (!File.Exists(manifest))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(manifest));
                File.Copy(ZipManifest.PathFor(this.TargetRoot), manifest);
            }
            foreach (string path in this.changedZips)
            {
                if (!ZipManifest.Update(manifest, ZipManifest.GamePath(this.TargetRoot, path), this.Out(path)))
                {
                    this.Line("zipmanifest.xml: no line for {0}", Path.GetFileName(path));
                }
            }
            foreach (string path in this.newZips)
            {
                bool wheel = path.IndexOf(Path.DirectorySeparatorChar + "Wheels" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) >= 0;
                string explicitLike;
                string like = this.newZipLike.TryGetValue(path, out explicitLike) ? explicitLike : wheel ? this.FindDonorMedia("wheels", this.donorDb.Scalar("SELECT w.MediaName FROM List_Wheels w JOIN Data_Car c ON c.StockWheelID = w.ID WHERE c.Id = ?", this.donorId) as string) : this.donorZip;
                if (like == null || !like.StartsWith(this.TargetRoot, StringComparison.OrdinalIgnoreCase))
                {
                    // the template is a package car: its zip is not in FM3's manifest, the line of a car of the FM3 folder is the model
                    like = wheel ? GamePaths.FindMedia(this.TargetRoot, "wheels", this.FolderCar()[3]) : GamePaths.FindMedia(this.TargetRoot, "cars", this.FolderCar()[1]);
                }
                if (like == null || !ZipManifest.Add(manifest, ZipManifest.GamePath(this.TargetRoot, path), this.Out(path), ZipManifest.GamePath(this.TargetRoot, like)))
                {
                    this.Line("zipmanifest.xml: no line like {0} to copy for {1}", like, Path.GetFileName(path));
                }
            }
            this.Line("zipmanifest.xml: {0} lines added", this.newZips.Count);
        }

        #endregion

        #region Make

        // A make FM3 lacks (MG): its List_CarMake row on the FM4 id (free in FM3, the country must exist), DisplayName and Profile in
        // List_CarMake.str of every FM3 language (the FM4 keys when free in all of them, else the next free from FFFE down; a language the
        // source lacks gets English), and its logos converted into UI\Textures.zip: FM4's Manufacturer_Logos_I one under Manufacturer_Logos
        // and Manufacturer_Logos_I, the _SM one under the path the row's IconPathLight names. No titles or livery decals: FM3 has none.
        private void PortMake(long make)
        {
            SqliteDatabase.Result row = this.source.Query("SELECT DisplayName, ManufacturerCode, CountryID, IconPath, IconPathLight, Profile FROM List_CarMake WHERE ID = ?", make);
            if (row.Rows.Count == 0)
            {
                throw new InvalidOperationException("Make " + make + " is in neither FM3 nor the FM4 database.");
            }
            object[] source = row.Rows[0];
            if (Convert.ToInt64(this.target.Scalar("SELECT count(*) FROM List_Country WHERE CountryID = ?", source[2])) == 0)
            {
                throw new InvalidOperationException("The make's country " + source[2] + " is not in FM3 (adding countries to FM3 is not done yet).");
            }
            string targetTables = Path.Combine(Path.Combine(this.TargetRoot, "Media"), "StringTables");
            Dictionary<string, StrFile> files = new Dictionary<string, StrFile>(StringComparer.OrdinalIgnoreCase);
            foreach (string zip in Directory.GetFiles(targetTables, "*.zip"))
            {
                ForzaZip archive = new ForzaZip(this.Read(zip));
                ForzaZip.Entry entry = archive.Find("List_CarMake.str");
                if (entry != null)
                {
                    files[Path.GetFileNameWithoutExtension(zip)] = new StrFile(archive.Read(entry));
                }
            }
            uint high = 0;
            object other = this.target.Scalar("SELECT DisplayName FROM List_CarMake WHERE DisplayName LIKE '\\_&%' ESCAPE '\\' LIMIT 1");
            if (other is string)
            {
                high = uint.Parse(((string) other).Substring(2), CultureInfo.InvariantCulture) & 0xFFFF0000u;
            }
            // The keys the packages installed in Xenia hold in their List_CarMake.str: the game lays them over the folder's table, so a
            // key free in the folder only would show the package make's text (as D13 for Data_Car.str, 2026-11-27).
            HashSet<int> installedKeys = DlcPackage.InstalledStringKeys(ForzaGame.Motorsport3, this.XeniaContent, "List_CarMake.str");
            string[] ids = new string[2];
            for (int c = 0; c < 2; c++)
            {
                string value = Convert.ToString(source[c == 0 ? 0 : 5], CultureInfo.InvariantCulture);
                uint stringId;
                int key = (value.StartsWith("_&", StringComparison.Ordinal) && uint.TryParse(value.Substring(2), NumberStyles.None, CultureInfo.InvariantCulture, out stringId)) ? (int) (stringId & 0xFFFF) : -1;
                bool used = key < 0 || installedKeys.Contains(key);
                foreach (StrFile file in files.Values)
                {
                    used = used || file.Contains(key);
                }
                if (used)
                {
                    key = 0xFFFE;
                    while (key > 0 && (this.KeyUsed(files, key) || installedKeys.Contains(key) || (c == 1 && ids[0] == "_&" + (high | (uint) key).ToString(CultureInfo.InvariantCulture))))
                    {
                        key--;
                    }
                }
                foreach (KeyValuePair<string, StrFile> language in files)
                {
                    StrFile.Entry text = this.SourceString(language.Key, "List_CarMake.str", value);
                    if (text != null)
                    {
                        language.Value.Set(key, text.Text, text.Name);
                    }
                    else
                    {
                        language.Value.Set(key, Convert.ToString(source[1], CultureInfo.InvariantCulture), (c == 0 ? "IDS_DisplayName_" : "IDS_Profile_") + key.ToString(CultureInfo.InvariantCulture));
                    }
                }
                ids[c] = "_&" + (high | (uint) key).ToString(CultureInfo.InvariantCulture);
            }
            foreach (KeyValuePair<string, StrFile> language in files)
            {
                string zip = Path.Combine(targetTables, language.Key + ".zip");
                ForzaZip archive = new ForzaZip(this.Read(zip));
                archive.Replace(archive.Find("List_CarMake.str"), language.Value.ToBytes());
                Directory.CreateDirectory(Path.GetDirectoryName(this.Out(zip)));
                archive.Save(this.Out(zip));
                this.changedZips.Add(zip);
            }
            string normal = Convert.ToString(source[3], CultureInfo.InvariantCulture).Replace("Manufacturer_Logos_I" + (char) 92, "Manufacturer_Logos" + (char) 92);
            string small = Convert.ToString(source[4], CultureInfo.InvariantCulture);
            this.target.Execute("INSERT INTO List_CarMake (ID, DisplayName, ManufacturerCode, CountryID, IconPath, IconPathLight, Profile) VALUES (?, ?, ?, ?, ?, ?, ?)", make, ids[0], source[1], source[2], normal, small, ids[1]);

            // The logos: FM4's _I picture for both big folders, the _SM one for the small.
            GamePaths.GameFile big = this.LocateSource(Convert.ToString(source[3], CultureInfo.InvariantCulture));
            GamePaths.GameFile little = this.LocateSource(small);
            GamePaths.GameFile like = GamePaths.Locate(this.TargetRoot, Convert.ToString(this.target.Scalar("SELECT IconPath FROM List_CarMake WHERE ID <> ? LIMIT 1", make), CultureInfo.InvariantCulture));
            if (big == null || little == null || like == null || !like.InZip)
            {
                this.Line("make {0}: row added, logos not found (the make shows without its logo)", source[1]);
                return;
            }
            ForzaZip textures = new ForzaZip(this.Read(like.ZipPath));
            string prefix = like.EntryName.Substring(0, like.EntryName.IndexOf("Manufacturer_Logos", StringComparison.OrdinalIgnoreCase));
            string name = Path.GetFileName(big.InZip ? big.EntryName : big.FilePath);
            string smallName = Path.GetFileName(little.InZip ? little.EntryName : little.FilePath);
            byte[] bigData = Fm3Textures.FromMotorsport4(GamePaths.Read(big), name);
            byte[] smallData = Fm3Textures.FromMotorsport4(GamePaths.Read(little), name);
            foreach (string[] file in new string[][] { new string[] { prefix + "Manufacturer_Logos/" + name, "big" }, new string[] { prefix + "Manufacturer_Logos_I/" + name, "big" }, new string[] { prefix + "Manufacturer_Logos_SM/" + smallName, "small" } })
            {
                byte[] data = (file[1] == "big") ? bigData : smallData;
                if (textures.Find(file[0]) != null)
                {
                    textures.Replace(textures.Find(file[0]), data);
                }
                else
                {
                    textures.Add(file[0], data);
                }
            }
            Directory.CreateDirectory(Path.GetDirectoryName(this.Out(like.ZipPath)));
            textures.Save(this.Out(like.ZipPath));
            this.changedZips.Add(like.ZipPath);
            this.Line("make {0} ({1}, id {2}): row added (country {3}), name and profile keys {4} / {5} in {6} languages, 3 logos in {7}", source[1], this.target.Scalar("SELECT ManufacturerCode FROM List_CarMake WHERE ID = ?", make), make, source[2], ids[0], ids[1], files.Count, Path.GetFileName(like.ZipPath));
        }

        private bool KeyUsed(Dictionary<string, StrFile> files, int key)
        {
            foreach (StrFile file in files.Values)
            {
                if (file.Contains(key))
                {
                    return true;
                }
            }
            return false;
        }

        private GamePaths.GameFile LocateSource(string gamePath)
        {
            return ((this.PackRoot == null) ? null : GamePaths.Locate(this.PackRoot, gamePath)) ?? GamePaths.Locate(this.SourceRoot, gamePath);
        }

        // The entry of a source string value ("_&n") in the table of the language, the pack's table first, then FM4's; English when the language is missing.
        private StrFile.Entry SourceString(string language, string table, string value)
        {
            uint stringId;
            if (!value.StartsWith("_&", StringComparison.Ordinal) || !uint.TryParse(value.Substring(2), NumberStyles.None, CultureInfo.InvariantCulture, out stringId))
            {
                return null;
            }
            int key = (int) (stringId & 0xFFFF);
            foreach (string lang in new string[] { language, "EN" })
            {
                foreach (string root in new string[] { this.PackRoot, this.SourceRoot })
                {
                    string zip = (root == null) ? null : Path.Combine(Path.Combine(Path.Combine(root, "Media"), "StringTables"), lang + ".zip");
                    if (zip == null || !File.Exists(zip))
                    {
                        continue;
                    }
                    ForzaZip archive = new ForzaZip(zip);
                    ForzaZip.Entry entry = archive.Find(table);
                    if (entry == null)
                    {
                        continue;
                    }
                    foreach (StrFile.Entry text in new StrFile(archive.Read(entry)).Entries)
                    {
                        if (text.Key == key)
                        {
                            return text;
                        }
                    }
                }
            }
            return null;
        }

        #endregion

        #region Thumbnail

        // The car's picture in the car list: FM4's thumbnail (768x288) fitted into the size of the donor's FM3 one (512x256, the
        // rest transparent), named by the new car id, in the donor's folder of UI\Textures.zip; Data_Car.Thumbnail points at it.
        private void PortThumbnail()
        {
            string thumbnail = this.source.Scalar("SELECT Thumbnail FROM Data_Car WHERE Id = ?", this.carId) as string;
            string donorThumbnail = this.donorDb.Scalar("SELECT Thumbnail FROM Data_Car WHERE Id = ?", this.donorId) as string;
            GamePaths.GameFile from = (this.PackRoot == null ? null : GamePaths.Locate(this.PackRoot, thumbnail)) ?? GamePaths.Locate(this.SourceRoot, thumbnail);
            // a template car of a package has its picture in the package: the size and place are then those of a car of the FM3 folder
            GamePaths.GameFile like = GamePaths.Locate(this.TargetRoot, donorThumbnail) ?? GamePaths.Locate(this.TargetRoot, this.FolderCar()[2]);
            byte[] own = (from == null) ? null : GamePaths.Read(from);
            if (from == null && like != null && like.InZip)
            {
                string zip = this.FindSourceMedia("cars", this.MediaName), problem = "its zip was not found";
                own = (zip == null) ? null : GameViewForm.Photo(this.SourceRoot, zip, this.MediaName, out problem);
                this.Line((own != null) ? "thumbnail: the source has none, drawn from the car's model" : "thumbnail: the source has none and it could not be drawn ({0}), a generic picture is put", problem);
                own = own ?? Fm2Source.GenericThumbnail();
            }
            if (own == null || like == null || !like.InZip)
            {
                this.Line("thumbnail: not found, skipped (the row keeps the donor's picture)");
                this.target.Execute("UPDATE Data_Car SET Thumbnail = ? WHERE Id = ?", donorThumbnail, this.carId);
                return;
            }
            XdsTexture picture = new XdsTexture(own);
            XdsTexture model = new XdsTexture(GamePaths.Read(like));
            XdsTexture result = XdsTexture.Create(model.Width, model.Height, DxtFormat.A8R8G8B8, false, model.LevelCount);
            byte[] pixels = picture.DecodeLevel(0);
            int pw = picture.GetLevel(0).Width;
            int ph = picture.GetLevel(0).Height;
            double scale = Math.Min((double) model.Width / pw, (double) model.Height / ph);
            int nw = (int) Math.Round(pw * scale);
            int nh = (int) Math.Round(ph * scale);
            int ox = (model.Width - nw) / 2;
            int oy = (model.Height - nh) / 2;
            byte[] level = new byte[model.Width * model.Height * 4];
            for (int y = 0; y < nh; y++)
            {
                for (int x = 0; x < nw; x++)
                {
                    double fx = ((x + 0.5) / scale) - 0.5;
                    double fy = ((y + 0.5) / scale) - 0.5;
                    int x0 = Math.Max(0, Math.Min(pw - 1, (int) Math.Floor(fx)));
                    int y0 = Math.Max(0, Math.Min(ph - 1, (int) Math.Floor(fy)));
                    int x1 = Math.Min(pw - 1, x0 + 1);
                    int y1 = Math.Min(ph - 1, y0 + 1);
                    double tx = Math.Max(0, Math.Min(1, fx - x0));
                    double ty = Math.Max(0, Math.Min(1, fy - y0));
                    for (int c = 0; c < 4; c++)
                    {
                        double top = (pixels[((y0 * pw) + x0) * 4 + c] * (1 - tx)) + (pixels[((y0 * pw) + x1) * 4 + c] * tx);
                        double bottom = (pixels[((y1 * pw) + x0) * 4 + c] * (1 - tx)) + (pixels[((y1 * pw) + x1) * 4 + c] * tx);
                        level[((((oy + y) * model.Width) + ox + x) * 4) + c] = (byte) Math.Round((top * (1 - ty)) + (bottom * ty));
                    }
                }
            }
            int w = model.Width;
            int h = model.Height;
            for (int l = 0; l < model.LevelCount; l++)
            {
                result.WriteLevelBlocks(l, level);
                int nextW = Math.Max(1, w / 2);
                int nextH = Math.Max(1, h / 2);
                byte[] next = new byte[nextW * nextH * 4];
                for (int y = 0; y < nextH; y++)
                {
                    for (int x = 0; x < nextW; x++)
                    {
                        for (int c = 0; c < 4; c++)
                        {
                            int sum = 0;
                            for (int k = 0; k < 4; k++)
                            {
                                sum += level[((((Math.Min(h - 1, (y * 2) + (k >> 1))) * w) + Math.Min(w - 1, (x * 2) + (k & 1))) * 4) + c];
                            }
                            next[(((y * nextW) + x) * 4) + c] = (byte) ((sum + 2) / 4);
                        }
                    }
                }
                level = next;
                w = nextW;
                h = nextH;
            }
            string fileName = "Thumbnail_" + this.carId.ToString(CultureInfo.InvariantCulture) + ".xds";
            string folder = (donorThumbnail.IndexOf((char) 92) >= 0) ? donorThumbnail.Substring(0, donorThumbnail.LastIndexOf((char) 92) + 1) : "game:" + (char) 92 + "Media" + (char) 92 + "UI" + (char) 92 + "Textures" + (char) 92 + "Thumbnails" + (char) 92;
            this.target.Execute("UPDATE Data_Car SET Thumbnail = ? WHERE Id = ?", folder + fileName, this.carId);
            ForzaZip textures = new ForzaZip(this.Read(like.ZipPath));
            string entry = like.EntryName.Substring(0, like.EntryName.LastIndexOf('/') + 1) + fileName;
            if (textures.Find(entry) != null)
            {
                textures.Replace(textures.Find(entry), result.ToBytes());
            }
            else
            {
                textures.Add(entry, result.ToBytes());
            }
            Directory.CreateDirectory(Path.GetDirectoryName(this.Out(like.ZipPath)));
            textures.Save(this.Out(like.ZipPath));
            this.changedZips.Add(like.ZipPath);
            this.Line("thumbnail: {0}x{1} -> {2}x{3} ({4} levels), {5} in {6}", pw, ph, model.Width, model.Height, model.LevelCount, entry, Path.GetFileName(like.ZipPath));
        }

        #endregion

        #region Sound

        // FM3 gives a car its sound by name: <name>_ET.xml in Audio\cars\Engines\EngineTuning.zip (engine settings and the harmonic
        // tuning files, banks and volumes it uses) and <name>_CMT.xml in Audio\cars\CarModelTuning.zip. FM4's engine tuning embeds its
        // harmonic tunings and points at FM4's banks, so it is not converted yet: the car takes the files of an FM3 car under its own name.
        // Default: the same car in FM3 when there is one (its own sound), else the donor's.
        private void PortSound()
        {
            string sound = this.SoundDonorMediaName;
            bool convert = false;
            if (sound == null)
            {
                bool inFm3 = this.inFm3;
                // A car FM3 lacks gets its source game's own tuning files converted, not another car's. An FH car always does (direct port
                // step 4, fm3sound survey 2026-12-11): its own CMT (source values) and an ET for every engine FM3 lacks (swap engines),
                // even when FM3 has a car of the same name.
                convert = !inFm3 || this.IsHorizonSource || this.IsMotorsport2Source;   // FM2: every engine checked (FM3 own ET, else FM2's own converted, else the FM3 donor's)
                sound = inFm3 ? this.MediaName : this.DonorMediaName;
            }
            string[][] kinds =
            {
                new string[] { "Engines", "EngineTuning.zip", "_ET.xml" },
                new string[] { null, "CarModelTuning.zip", "_CMT.xml" }
            };
            foreach (string[] kind in kinds)
            {
                string path = Path.Combine(Path.Combine(Path.Combine(Path.Combine(this.TargetRoot, "Media"), "Audio"), "cars"), kind[0] == null ? kind[1] : Path.Combine(kind[0], kind[1]));
                if (!File.Exists(path))
                {
                    this.Line("sound: {0} not found, skipped", kind[1]);
                    continue;
                }
                ForzaZip zip = new ForzaZip(this.Read(path));
                if (convert && kind[2] == "_ET.xml")
                {
                    this.PortEngineTunings(zip, kind, path);
                    continue;
                }
                byte[] data = convert ? this.ConvertedTuning(zip, kind, this.MediaName, this.carName) : null;
                if (data == null)
                {
                    ForzaZip.Entry file = zip.Find(sound + kind[2]);
                    if (file == null)
                    {
                        this.Line("sound: {0} has no {1}{2}, the car stays silent", kind[1], sound, kind[2]);
                        continue;
                    }
                    data = zip.Read(file);
                    this.Line("sound: {0}{1} = FM3's {2}{1}", this.carName, kind[2], sound);
                }
                string name = this.carName + kind[2];
                if (zip.Find(name) != null)
                {
                    zip.Replace(zip.Find(name), data);
                }
                else
                {
                    zip.Add(name, data);
                }
                Directory.CreateDirectory(Path.GetDirectoryName(this.Out(path)));
                zip.Save(this.Out(path));
                this.changedZips.Add(path);
            }
        }

        // The game looks the engine tuning up by the ENGINE's MediaName (Data_Engine), not the car's: the C1 uses CIT_DS3_11_ET.xml, the DS3's. Every engine of the
        // car that FM3 has no tuning for gets FM4's file of that engine name, converted (found by the DLC validator on the first FM3 pack, 2026-11-02).
        private void PortEngineTunings(ForzaZip zip, string[] kind, string path)
        {
            bool changed = false;
            foreach (object[] row in this.target.Query("SELECT DISTINCT e.MediaName FROM List_UpgradeEngine u JOIN Data_Engine e ON e.EngineID = u.EngineID WHERE u.Ordinal = ?", this.carId).Rows)
            {
                string media = row[0] as string;
                if (media == null)
                {
                    continue;
                }
                if (zip.Find(media + kind[2]) != null)
                {
                    this.Line("sound: {0}{1} is FM3's own", media, kind[2]);
                    continue;
                }
                byte[] data = this.ConvertedTuning(zip, kind, media, media);
                if (data == null && (this.IsHorizonSource || this.IsMotorsport2Source))
                {
                    data = this.DonorEngineTuning(zip, kind, media);
                }
                if (data == null)
                {
                    this.Line("sound: WARNING no engine tuning for {0}: the engine stays silent", media);
                    continue;
                }
                zip.Add(media + kind[2], data);
                changed = true;
            }
            // Also under the car's own name (what this port wrote before): harmless, and right if some path looks it up by car. Not for an FH
            // car: the game looks engines up by engine name, and FH's car-named file only dragged unused harmonics and banks in (Miura).
            if (!this.IsHorizonSource && !this.IsMotorsport2Source && zip.Find(this.carName + kind[2]) == null)
            {
                byte[] own = this.ConvertedTuning(zip, kind, this.MediaName, this.carName);
                if (own != null)
                {
                    zip.Add(this.carName + kind[2], own);
                    changed = true;
                }
            }
            if (changed)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(this.Out(path)));
                zip.Save(this.Out(path));
                this.changedZips.Add(path);
            }
        }

        // FM4's <car>_ET.xml / <car>_CMT.xml cut to the elements and attributes FM3's own files have (FM4 added HarmonicTunings, cylinder and
        // blow-off settings, the electric motor volume), or null when FM4 has none. For the engine tuning the harmonic tuning files and sound
        // banks it points at are made sure to exist in FM3.
        private byte[] ConvertedTuning(ForzaZip fm3Zip, string[] kind, string fm4Name, string fm3Name)
        {
            if (this.IsMotorsport2Source)
            {
                return this.Motorsport2Tuning(fm3Zip, kind, fm4Name, fm3Name);   // FM2 has no ET / CMT: its DSPTuning / ED converted (Fm2SoundToNewer)
            }
            ForzaZip fm4;
            ForzaZip.Entry entry = FindEntry(this.SourceAudioZips(kind[0] ?? string.Empty, kind[1]), fm4Name + kind[2], out fm4);
            if (entry == null)
            {
                this.Line("sound: {2} has no {0}{1}", fm4Name, kind[2], this.SourceGameName);
                return null;
            }
            System.Xml.XmlDocument doc = new System.Xml.XmlDocument();
            doc.LoadXml(Encoding.UTF8.GetString(fm4.Read(entry)).TrimStart('﻿'));
            HashSet<string> shape = XmlShape(fm3Zip, kind[2]);
            int cut = Prune(doc.DocumentElement, string.Empty, shape);
            this.Line("sound: {0}{1} converted from {4}'s {2}{1} ({3} elements/attributes FM3 does not have left out)", fm3Name, kind[2], fm4Name, cut, this.SourceGameName);
            if (kind[2] == "_ET.xml")
            {
                this.HarmonicTunings(doc);
            }
            return XmlBytes(doc);
        }

        private static byte[] XmlBytes(System.Xml.XmlDocument doc)
        {
            MemoryStream stream = new MemoryStream();
            System.Xml.XmlWriterSettings settings = new System.Xml.XmlWriterSettings();
            settings.OmitXmlDeclaration = true;
            settings.Indent = true;
            settings.IndentChars = "  ";
            settings.Encoding = new UTF8Encoding(false);
            using (System.Xml.XmlWriter writer = System.Xml.XmlWriter.Create(stream, settings))
            {
                doc.Save(writer);
            }
            return stream.ToArray();
        }

        // "/Engine/EngineSettings" and "/Engine/EngineSettings@audio_rpm_idle" for every element and attribute of the files ending with suffix.
        private static HashSet<string> XmlShape(ForzaZip zip, string suffix)
        {
            HashSet<string> shape = new HashSet<string>();
            foreach (ForzaZip.Entry entry in zip.Entries)
            {
                if (!entry.Name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                System.Xml.XmlDocument doc = new System.Xml.XmlDocument();
                try
                {
                    doc.LoadXml(Encoding.UTF8.GetString(zip.Read(entry)).TrimStart('﻿'));
                }
                catch (System.Xml.XmlException)
                {
                    continue;
                }
                Shape(doc.DocumentElement, string.Empty, shape);
            }
            return shape;
        }

        private static void Shape(System.Xml.XmlElement element, string parent, HashSet<string> shape)
        {
            string path = parent + "/" + element.Name;
            shape.Add(path);
            foreach (System.Xml.XmlAttribute attribute in element.Attributes)
            {
                shape.Add(path + "@" + attribute.Name);
            }
            foreach (System.Xml.XmlNode child in element.ChildNodes)
            {
                if (child is System.Xml.XmlElement)
                {
                    Shape((System.Xml.XmlElement) child, path, shape);
                }
            }
        }

        // Removes what shape lacks; the number of elements and attributes removed.
        private static int Prune(System.Xml.XmlElement element, string parent, HashSet<string> shape)
        {
            string path = parent + "/" + element.Name;
            int cut = 0;
            foreach (System.Xml.XmlAttribute attribute in new List<System.Xml.XmlAttribute>(element.Attributes.Cast<System.Xml.XmlAttribute>()))
            {
                if (!shape.Contains(path + "@" + attribute.Name))
                {
                    element.Attributes.Remove(attribute);
                    cut++;
                }
            }
            foreach (System.Xml.XmlElement child in new List<System.Xml.XmlElement>(element.ChildNodes.OfType<System.Xml.XmlElement>()))
            {
                if (!shape.Contains(path + "/" + child.Name))
                {
                    element.RemoveChild(child);
                    cut++;
                }
                else
                {
                    cut += Prune(child, path, shape);
                }
            }
            return cut;
        }

        // The pack's file first, then the FM4 folder's.
        private string FindSourceMedia(string folder, string name)
        {
            string found = (this.PackRoot == null) ? null : GamePaths.FindMedia(this.PackRoot, folder, name);
            return found ?? GamePaths.FindMedia(this.SourceRoot, folder, name);
        }

        // The zips of Media\Audio\cars\<sub folder>\<zip name> that exist in the pack and in the FM4 folder, the pack's first.
        private List<ForzaZip> SourceAudioZips(string folder, string zip)
        {
            List<ForzaZip> found = new List<ForzaZip>();
            foreach (string root in new string[] { this.PackRoot, this.SourceRoot })
            {
                if (root != null && File.Exists(Path.Combine(this.AudioFolder(root, folder), zip)))
                {
                    found.Add(new ForzaZip(Path.Combine(this.AudioFolder(root, folder), zip)));
                }
            }
            return found;
        }

        private static ForzaZip.Entry FindEntry(List<ForzaZip> zips, string name, out ForzaZip zip)
        {
            foreach (ForzaZip candidate in zips)
            {
                ForzaZip.Entry entry = candidate.Find(name);
                if (entry != null)
                {
                    zip = candidate;
                    return entry;
                }
            }
            zip = null;
            return null;
        }

        private string AudioFolder(string root, string folder)
        {
            return Path.Combine(Path.Combine(Path.Combine(Path.Combine(root, "Media"), "Audio"), "cars"), folder);
        }

        // The harmonic tuning files an engine tuning names (…_HT.xml): FM3's own are kept (other FM3 cars use them), the ones FM3 lacks are
        // added from FM4's HarmonicTuning.zip cut to FM3's shape; every one needs its sound bank (the Soundbank element's name) in FM3's
        // Soundbanks folders, copied from FM4's when missing (both games use FSB4 with XMA audio).
        private void HarmonicTunings(System.Xml.XmlDocument doc)
        {
            string fm3Path = Path.Combine(this.AudioFolder(this.TargetRoot, "Engines"), "HarmonicTuning.zip");
            if (!File.Exists(fm3Path))
            {
                this.Line("sound: FM3 has no HarmonicTuning.zip, harmonic tunings not checked");
                return;
            }
            ForzaZip fm3 = new ForzaZip(this.Read(fm3Path));
            List<ForzaZip> fm4 = this.SourceAudioZips("Engines", "HarmonicTuning.zip");
            HashSet<string> shape = null;
            SortedDictionary<string, bool> names = new SortedDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (System.Xml.XmlAttribute attribute in doc.SelectNodes("//@*"))
            {
                if (attribute.Value.EndsWith("_HT.xml", StringComparison.OrdinalIgnoreCase))
                {
                    names[attribute.Value] = true;
                }
            }
            bool added = false;
            foreach (string name in names.Keys)
            {
                byte[] data = null;
                ForzaZip.Entry have = fm3.Find(name);
                if (have != null)
                {
                    data = fm3.Read(have);
                }
                else
                {
                    ForzaZip fromZip;
                    ForzaZip.Entry from = FindEntry(fm4, name, out fromZip);
                    if (from == null)
                    {
                        this.Line("sound: WARNING {0} is in neither game's HarmonicTuning.zip", name);
                        continue;
                    }
                    if (shape == null)
                    {
                        shape = XmlShape(fm3, "_HT.xml");
                    }
                    System.Xml.XmlDocument ht = new System.Xml.XmlDocument();
                    ht.LoadXml(Encoding.UTF8.GetString(fromZip.Read(from)).TrimStart('﻿'));
                    Prune(ht.DocumentElement, string.Empty, shape);
                    data = XmlBytes(ht);
                    fm3.Add(name, data);
                    added = true;
                    this.Line("sound: harmonic tuning {0} not in FM3, added from {1}", name, this.SourceGameName);
                }
                System.Xml.XmlDocument parsed = new System.Xml.XmlDocument();
                parsed.LoadXml(Encoding.UTF8.GetString(data).TrimStart('﻿'));
                string bank = parsed.DocumentElement.GetAttribute("name");
                if (bank.Length > 0)
                {
                    this.EnsureBank(bank);
                }
            }
            if (added)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(this.Out(fm3Path)));
                fm3.Save(this.Out(fm3Path));
                this.changedZips.Add(fm3Path);
            }
        }

        // The sound bank file in FM3's Engines\Soundbanks tree (under OutputRoot or the FM3 folder), else copied from FM4's tree into the same sub folder.
        private void EnsureBank(string bank)
        {
            if (string.Equals(bank, "NA.fsb", StringComparison.OrdinalIgnoreCase))
            {
                return;   // the "no sound on this channel" placeholder of NA_*_HT.xml: no game has the file (CarPort.Sound does the same)
            }
            string fm3Root = Path.Combine(this.AudioFolder(this.TargetRoot, "Engines"), "Soundbanks");
            string fm4Root = null;
            string from = null;
            string outRoot = this.Out(fm3Root);
            if (FindFile(fm3Root, bank) != null || FindFile(outRoot, bank) != null)
            {
                return;
            }
            foreach (string root in new string[] { this.PackRoot, this.SourceRoot })
            {
                string tree = (root == null) ? null : Path.Combine(this.AudioFolder(root, "Engines"), "Soundbanks");
                from = (tree == null) ? null : FindFile(tree, bank);
                if (from != null)
                {
                    fm4Root = tree;
                    break;
                }
            }
            if (from == null)
            {
                this.Line("sound: WARNING sound bank {0} is in neither game", bank);
                return;
            }
            string folder = Path.GetDirectoryName(from).Substring(Path.GetFullPath(fm4Root).TrimEnd((char) 92).Length).Trim((char) 92);
            string destination = fm3Root;
            foreach (string part in folder.Split(new char[] { (char) 92 }, StringSplitOptions.RemoveEmptyEntries))
            {
                string existing = Directory.Exists(destination) ? Array.Find(Directory.GetDirectories(destination), delegate(string d) { return string.Equals(Path.GetFileName(d), part, StringComparison.OrdinalIgnoreCase); }) : null;
                destination = (existing != null) ? existing : Path.Combine(destination, part);
            }
            string target = Path.Combine(this.Out(destination), bank);
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            File.Copy(from, target, true);
            this.Line("sound: bank {0} not in FM3, copied from {3} ({1} bytes) to {2}", bank, new FileInfo(from).Length, folder, this.SourceGameName);
        }

        private static string FindFile(string root, string name)
        {
            if (!Directory.Exists(root))
            {
                return null;
            }
            string[] found = Directory.GetFiles(root, name, SearchOption.AllDirectories);
            return (found.Length > 0) ? found[0] : null;
        }

        #endregion

        #region Files

        private string Db(string root)
        {
            return Path.Combine(Path.Combine(Path.Combine(root, "Media"), "db"), "gamedb.slt");
        }

        // A target file as an earlier step of this port left it under OutputRoot, else the FM3 folder's.
        private string Read(string path)
        {
            string output = this.Out(path);
            return File.Exists(output) ? output : path;
        }

        private string Out(string path)
        {
            string full = Path.GetFullPath(path);
            string root = Path.GetFullPath(this.TargetRoot).TrimEnd((char) 92) + (char) 92;
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(path + " is not under the FM3 folder.");
            }
            return Path.Combine(this.OutputRoot, full.Substring(root.Length));
        }

        private void Write(string path, byte[] data)
        {
            string output = this.Out(path);
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            File.WriteAllBytes(output, data);
        }

        private object Need(object value, string error)
        {
            if (value == null)
            {
                throw new InvalidOperationException(error);
            }
            return value;
        }

        private void Line(string format, params object[] args)
        {
            this.Report.AppendLine(string.Format(CultureInfo.InvariantCulture, format, args));
        }

        // Port timings, as CarPort writes them: one per step, restarting the stopwatch.
        internal static void Lap(System.Diagnostics.Stopwatch lap, List<KeyValuePair<string, double>> times, string step)
        {
            times.Add(new KeyValuePair<string, double>(step, lap.Elapsed.TotalSeconds));
            lap.Reset();
            lap.Start();
        }

        // The slowest steps first, those under a quarter of a second left out (as CarPort's report).
        private void Times(List<KeyValuePair<string, double>> times)
        {
            List<KeyValuePair<string, double>> slow = times.FindAll(delegate(KeyValuePair<string, double> t) { return t.Value >= 0.25; });
            slow.Sort(delegate(KeyValuePair<string, double> a, KeyValuePair<string, double> b) { return b.Value.CompareTo(a.Value); });
            foreach (KeyValuePair<string, double> item in slow)
            {
                this.Line("time: {0} {1:0.0} s", item.Key, item.Value);
            }
        }

        #endregion
    }
}
