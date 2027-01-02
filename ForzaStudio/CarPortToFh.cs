namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Text;

    // DIRECT PORTS into Forza Horizon 1 / Forza Horizon 2 (2026-12-12; study E:\DEV\fm4dev\DirectPorts\toFH1\w6, planner fhnewcar,
    // port prototype ..\port). An FM4 car the FH game does not have is written into OutputRoot (a copy of the FH folder's media layout:
    // Media\cars\<car>.zip, Media\wheels\<wheel>.zip when FH lacks the wheel, Media\db\gamedb.slt, Media\stringtables\<lang>.zip,
    // Media\ui\Textures.zip, Media\audio\cars\... tuning zips and banks, Media\zipmanifest.xml). The FH folder itself is only read.
    // No other game's form or data in between: the models go FM4 form -> FH form (CarbinModelToHorizon), the rows FM4 -> FH (the
    // FH database is FM4's layout plus FH tables / columns, measured in w6\measure_FH*.txt).
    //
    // Steps (w6\README.md section 9): 1 car id, 2 donor, 3 database rows (+ the rows they point at), 4 make + wheel (+ FH2 bucket),
    // 5 performance (FhPerf.Store, the game's own calculation), 6 DbIds.CheckCar, 7 strings, 8 thumbnail, 9 car zip, 10 wheel zip,
    // 11 sound, 12 gamedb.slt + zipmanifest.xml.
    //
    // Sources: FM4 (port), FM3 and FM2 (direct ports, CarPortToFh.Sources.cs, 2026-12-12: FM3 models through
    // CarbinModelToHorizon.ConvertMotorsport3ToHorizon, FM2 models through CarbinModel.HorizonFromMotorsport2 /
    // HorizonWheelFromMotorsport2, never through FM4 form; FM3 rows with the FM3 rules of CarPort, FM2 rows = donor rows + the
    // FM2 mapping Fm2CarData / Fm2CarUpgrades / Fm2CarPowertrain) and FH1 / FH2 into the other FH game (COPY route,
    // CarPortToFh.Copy.cs: data as it is).
    public sealed partial class CarPortToFh
    {
        public string SourceRoot;       // FM4 / FM3 / FM2 (or FH for the copy route) game folder (read)
        public string PackRoot;         // optional: a staged DLC package of the source game (DlcSource.Stage + Materialize): its rows, files and strings first, the game folder for the rest
        public string TargetRoot;       // FH1 / FH2 game folder (read: database, strings, donor files)
        public string OutputRoot;       // where the result goes (required; never the FH folder)
        public string MediaName;        // the source car
        public string RenameTo;         // the car's name in FH (default MediaName); a check port of a car FH has uses another name
        public string DonorMediaName;   // an FH car whose rows fill the FH-only tables / columns (default: nearest drivable disc car)
        public bool Arcade;             // Data_Car.IsArcade (FH: 25 FH1 / 22 FH2 cars have 1)
        public long? Bucket;            // FH2 Data_Car_Buckets.CarBucket; null = the donor's
        public bool KeepDigitalDash = true;        // the FM4 dash in FH's Anark layout (false: digitalgauge\ left out)
        public bool ForceWheelConversion;          // write the wheel zip even when FH has a wheel of that name (check runs)
        public string XeniaContent;     // Xenia content root (...\content\0000000000000000) for the installed DLC, or null
        // DLC pack (FhPack): OutputRoot is a stage that already holds the database and strings to build on, and the earlier cars of the pack.
        public bool ForPack;            // the thumbnail as a loose file, not in a copy of Textures.zip
        public long WantedCarId;        // the id the car had in the package being replaced (0: none); taken when it is free
        public ICollection<long> ReservedIds;   // the ids of that package's other cars: a car new to it leaves them free; null: none
        public string ReplacedPackage;  // the installed package the new one replaces: not counted as installed
        public readonly StringBuilder Report = new StringBuilder();

        private ForzaGame sourceGame, targetGame;
        private SqliteDatabase source, target, db;      // db = the FH database being written (a copy of target)
        private Dictionary<string, List<string>> sourceSchema, targetSchema;
        private long sourceId, carId, donorId;
        private string carName, donorMedia;
        private HorizonDlc dlc;
        private readonly List<string> changedZips = new List<string>();
        private readonly Dictionary<string, string> newZips = new Dictionary<string, string>();   // target path -> like path

        public long CarId
        {
            get { return this.carId; }
        }

        public string CarName
        {
            get { return this.carName; }
        }

        public void Run()
        {
            if (string.IsNullOrEmpty(this.OutputRoot))
            {
                throw new InvalidOperationException("OutputRoot is required: the FH folder is not written.");
            }
            if (Path.GetFullPath(this.OutputRoot).TrimEnd('\\').Equals(Path.GetFullPath(this.TargetRoot).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("OutputRoot must not be the FH folder.");
            }
            this.sourceGame = GameInfo.Detect(this.SourceRoot);
            this.targetGame = GameInfo.Detect(this.TargetRoot);
            if (this.targetGame != ForzaGame.Horizon1 && this.targetGame != ForzaGame.Horizon2)
            {
                throw new InvalidOperationException("The target folder is not Forza Horizon 1 or 2 (" + this.targetGame + ").");
            }
            if (this.sourceGame == ForzaGame.Horizon1 || this.sourceGame == ForzaGame.Horizon2)
            {
                // FH1 <-> FH2: the COPY route (CarPortToFh.Copy.cs), the source's data as it is
                this.RunCopy();
                return;
            }
            if (this.sourceGame != ForzaGame.Motorsport4 && this.sourceGame != ForzaGame.Motorsport3 && this.sourceGame != ForzaGame.Motorsport2)
            {
                throw new NotSupportedException(GameName(this.sourceGame) + " -> " + GameName(this.targetGame) + ": not written yet. " + MissingFor(this.sourceGame));
            }
            this.source = this.OpenSource();
            this.EnsureMake();       // CarPortToFh.Extras.cs
            this.target = SqliteDatabase.FromBytes(File.ReadAllBytes(this.Read(Db(this.TargetRoot))));
            this.db = SqliteDatabase.FromBytes(this.target.ToBytes());
            this.sourceSchema = DbIds.Schema(this.source);
            this.targetSchema = DbIds.Schema(this.target);
            if (string.IsNullOrEmpty(this.RenameTo) && this.Chosen != null)
            {
                this.RenameTo = this.Chosen.RenameTo;
            }
            this.carName = string.IsNullOrEmpty(this.RenameTo) ? this.MediaName : this.RenameTo;
            object id = this.source.Scalar("SELECT Id FROM Data_Car WHERE MediaName = ? COLLATE NOCASE", this.MediaName);
            if (id == null)
            {
                throw new InvalidOperationException(this.MediaName + " is not in the " + GameName(this.sourceGame) + " database.");
            }
            this.sourceId = Convert.ToInt64(id, CultureInfo.InvariantCulture);
            this.RemoveSwaps();
            this.Line("{0} ({1} id {2}) -> {3} as {4}", this.MediaName, GameName(this.sourceGame), this.sourceId, GameName(this.targetGame), this.carName);

            this.dlc = new HorizonDlc(this.targetGame, this.XeniaContent, this.ReplacedPackage);
            this.Line("installed {0} DLC: {1} package(s), {2} car(s)", GameName(this.targetGame), this.dlc.Packages, this.dlc.Cars.Count);
            this.ChooseCarId();
            this.ChooseDonor();
            if (this.Motorsport2Source)
            {
                this.PortDatabaseMotorsport2();   // CarPortToFh.Sources.cs
            }
            else
            {
                this.PortDatabase();
            }
            this.Performance();
            this.ApplyChoices();     // CarPortToFh.Choices.cs
            this.CheckDatabase();
            this.PortStrings();
            this.PortThumbnail();
            this.BuildCarZip();
            this.BuildWheelZip();
            this.PortTires();
            this.PortSound();
            this.ApplyModelSound();
            this.SaveLog();     // before UpdateManifest: the manifest line carries the zip's final size
            this.Write(Db(this.TargetRoot), this.db.ToBytes());
            this.Line("database: {0}", this.Out(Db(this.TargetRoot)));
            this.UpdateManifest();
            this.Line("done: {0}", this.OutputRoot);
        }

        // What an FM3 / FM2 -> FH port does not do yet (open points, 2026-12-12; the sources themselves are written).
        public static string MissingFor(ForzaGame game)
        {
            if (game == ForzaGame.Motorsport3)
            {
                return "FM3: in-game test pending; FM3 class ratios not refitted for FH (source values kept); the FM3 digital dash (Media\\DigitalGauges) in FH's layout: in-game test pending; " +
                    "13 same-name sound banks differ on a Camaro (FH's kept).";
            }
            if (game == ForzaGame.Motorsport2)
            {
                return "FM2: in-game test pending; _lod0 / _cockpit rebuilt from LOD 1 (FM2 has none); brakes are FH's generic ones.";
            }
            return "Only FM4, FM3, FM2 and FH1 / FH2 sources are written.";
        }

        internal static string GameName(ForzaGame game)
        {
            switch (game)
            {
                case ForzaGame.Motorsport2: return "FM2";
                case ForzaGame.Motorsport3: return "FM3";
                case ForzaGame.Motorsport4: return "FM4";
                case ForzaGame.Horizon1: return "FH1";
                case ForzaGame.Horizon2: return "FH2";
            }
            return game.ToString();
        }

        #region Id and donor

        // A port never reuses an id (DbIds.CarId): the first id above the FM4 limit, the FH game's official limit (GameIdLimits:
        // base + DLC; FH1 1688 counting the car*1000 keys, FH2 51558), the FH database and the installed DLC, free in all of them.
        private void ChooseCarId()
        {
            object installed = this.target.Scalar("SELECT Id FROM Data_Car WHERE MediaName = ? COLLATE NOCASE", this.carName);
            if (installed != null)
            {
                throw new InvalidOperationException(this.carName + " is already in " + GameName(this.targetGame) + " (id " + installed + "): not a new car.");
            }
            foreach (KeyValuePair<long, string> pack in this.dlc.Cars)
            {
                if (string.Equals(pack.Value, this.carName, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException(this.carName + " is an official " + GameName(this.targetGame) + " DLC car (id " + pack.Key + "): a disc copy would meet the pack.");
                }
            }
            long first = Math.Max(DbIds.InstallFirstCar, GameIdLimits.MaxCar(this.targetGame) + 1);
            first = Math.Max(first, L(this.target.Scalar("SELECT max(Id) FROM Data_Car")) + 1);
            foreach (long pack in this.dlc.Cars.Keys)
            {
                first = Math.Max(first, pack + 1);
            }
            if (this.FirstCarId >= DbIds.InstallFirstCar)
            {
                first = this.FirstCarId;    // the pack's first id: the next free one from it
            }
            this.carId = first;
            while (DbIds.Taken(this.target, this.carId) || this.CarColumnUse(this.carId) != null || this.dlc.Cars.ContainsKey(this.carId)
                || (this.ReservedIds != null && this.ReservedIds.Contains(this.carId)))
            {
                this.carId++;
            }
            if (this.WantedCarId >= DbIds.InstallFirstCar && !DbIds.Taken(this.target, this.WantedCarId) && this.CarColumnUse(this.WantedCarId) == null && !this.dlc.Cars.ContainsKey(this.WantedCarId))
            {
                this.carId = this.WantedCarId;
                this.Line("car id {0}: the one it has in the package being replaced", this.carId);
                return;
            }
            this.Line("car id {0} (first free above the {1} limit {2} and the installed DLC; keys {0}000..{0}999)", this.carId, GameName(this.targetGame), GameIdLimits.MaxCar(this.targetGame));
        }

        private string CarColumnUse(long car)
        {
            foreach (string[] tc in DbIds.CarColumns(this.targetSchema, this.targetGame))
            {
                if (L(this.target.Scalar("SELECT count(*) FROM " + Q(tc[0]) + " WHERE " + Q(tc[1]) + " = ?", car)) > 0)
                {
                    return tc[0] + "." + tc[1];
                }
            }
            foreach (string t in this.BodyTables(this.targetSchema))
            {
                if (L(this.target.Scalar("SELECT count(*) FROM " + Q(t) + " WHERE Id / 1000 = ?", car)) > 0)
                {
                    return t;
                }
            }
            return null;
        }

        // The donor: given, else the nearest drivable disc car (IsSelectable 1, ContentId 0) by car type, drive, engine place, body
        // family, year and weight. PI is not compared: FH's scale is higher (BMW M3 E92: FM4 0.426, FH1 0.669, FH2 0.687).
        private void ChooseDonor()
        {
            if (!string.IsNullOrEmpty(this.DonorMediaName))
            {
                object d = this.target.Scalar("SELECT Id FROM Data_Car WHERE MediaName = ? COLLATE NOCASE", this.DonorMediaName);
                if (d == null)
                {
                    throw new InvalidOperationException("The donor " + this.DonorMediaName + " is not an " + GameName(this.targetGame) + " car.");
                }
                this.donorId = L(d);
                this.donorMedia = this.DonorMediaName;
                this.Line("donor {0} ({1}): chosen", this.donorMedia, this.donorId);
                return;
            }
            // a column the source lacks (FM2: DriveTypeID) reads NULL: the same penalty on every candidate
            string[] keys = { "CarTypeID", "DriveTypeID", "EnginePlacementID", "FamilyBodyID", "Year", "CurbWeight", "FamilyModelID" };
            SqliteDatabase.Result s = this.source.Query("SELECT " + string.Join(", ", keys.Select(k => this.Has(this.sourceSchema, "Data_Car", k) ? Q(k) : "NULL AS " + Q(k)).ToArray()) + " FROM Data_Car WHERE Id = ?", this.sourceId);
            double best = double.MaxValue;
            foreach (object[] r in this.target.Query("SELECT Id, MediaName, CarTypeID, DriveTypeID, EnginePlacementID, FamilyBodyID, Year, CurbWeight, FamilyModelID FROM Data_Car WHERE IsSelectable = 1 AND ContentId = 0").Rows)
            {
                if (Find(Media(this.TargetRoot, "cars"), S(r[1]) + ".zip") == null)
                {
                    continue;   // a pack's car (FhPack's database has them too): the donor's zip is read from the game folder
                }
                double score = 0;
                score += D(r[2]) != D(s.Rows[0][0]) ? 100 : 0;
                score += D(r[3]) != D(s.Rows[0][1]) ? 30 : 0;
                score += D(r[4]) != D(s.Rows[0][2]) ? 30 : 0;
                score += D(r[5]) != D(s.Rows[0][3]) ? 20 : 0;
                score += Math.Abs(D(r[6]) - D(s.Rows[0][4])) / 2;
                score += Math.Abs(D(r[7]) - D(s.Rows[0][5])) * 4;
                score -= (D(s.Rows[0][6]) > 1 && D(r[8]) == D(s.Rows[0][6])) ? 50 : 0;
                if (score < best)
                {
                    best = score;
                    this.donorId = L(r[0]);
                    this.donorMedia = S(r[1]);
                }
            }
            this.Line("donor {0} ({1}): nearest drivable disc car (type, drive, engine place, body family, year, weight; score {2:0.0})", this.donorMedia, this.donorId, best);
        }

        #endregion

        #region Helpers

        private static string Db(string root)
        {
            return Path.Combine(Path.Combine(Path.Combine(root, "Media"), "db"), "gamedb.slt");
        }

        private string Out(string path)
        {
            string full = Path.GetFullPath(path);
            string root = Path.GetFullPath(this.TargetRoot).TrimEnd('\\') + "\\";
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(path + " is not under the FH folder.");
            }
            return Path.Combine(this.OutputRoot, full.Substring(root.Length));
        }

        // A target file as an earlier step left it under OutputRoot, else the FH folder's.
        private string Read(string path)
        {
            string output = this.Out(path);
            return File.Exists(output) ? output : path;
        }

        private void Write(string path, byte[] data)
        {
            string output = this.Out(path);
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            File.WriteAllBytes(output, data);
        }

        // A file of a folder, case-insensitive (FH folders mix "media" / "Media", entries "Engines" / "engines").
        private static string Find(string folder, string name)
        {
            if (!Directory.Exists(folder))
            {
                return null;
            }
            string path = Path.Combine(folder, name);
            if (File.Exists(path))
            {
                return path;
            }
            foreach (string f in Directory.GetFiles(folder))
            {
                if (string.Equals(Path.GetFileName(f), name, StringComparison.OrdinalIgnoreCase))
                {
                    return f;
                }
            }
            return null;
        }

        private static string Media(string root, params string[] parts)
        {
            string path = Path.Combine(root, "media");
            foreach (string p in parts)
            {
                path = Path.Combine(path, p);
            }
            return path;
        }

        private static string S(object v)
        {
            return (v == null || v is DBNull) ? "NULL" : Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        private static long L(object v)
        {
            return (v == null || v is DBNull) ? 0 : Convert.ToInt64(v, CultureInfo.InvariantCulture);
        }

        private static double D(object v)
        {
            return (v == null || v is DBNull) ? 0 : Convert.ToDouble(v, CultureInfo.InvariantCulture);
        }

        private static string Q(string name)
        {
            return SqliteDatabase.Quote(name);
        }

        private static bool Eq(string a, string b)
        {
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        private void Line(string format, params object[] args)
        {
            this.Report.AppendLine(string.Format(CultureInfo.InvariantCulture, format, args));
        }

        #endregion
    }
}
