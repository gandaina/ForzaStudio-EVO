namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Text;
    using System.Text.RegularExpressions;

    // FH1 <-> FH2 COPY route (docs\DIRECT_PORTS.md "GOAL": transfer the original data as is and install; study + planner
    // E:\DEV\fm4dev\DirectPorts\fh1fh2, prototype ..\fh1fh2\copy). Both games run one engine and one file layout, so nothing is
    // converted: the car zip, the wheel zip, the tuning files, the sound banks and the thumbnail go over byte for byte, the
    // database rows as they are. Only what the target needs changes:
    //  - car id: the source's when the target has no Data_Car row, no installed DLC car and no other car's thumbnail with it (car
    //    ids are one list across FM4 / FH1 / FH2, DbIds.cs); the target's leftover rows of that id (stock rows of a car it has as
    //    DLC or cut: 74 FH2 -> FH1, 73 FH1 -> FH2 cars) are replaced by the source's; else the first free id (ChooseCarId);
    //  - Data_Car.ClassID: an index into CarClasses, whose lists differ (FH1 F..U 0-10, FH2 D..X 0-6): CarPort.ClassFor on the kept
    //    PerformanceIndex; ContentId 0, IsPurchased 1, IsInstalled 1 (a disc car), IsUnicorn 0 (user rule), Thumbnail = the id's;
    //  - serial keys the target already uses (Combo_Colors_Exceptions.ID, Combo_Engines.EngineComboID) and referenced rows that
    //    differ in the target: the next free key (AddRows / References, as the FM4 port); keys car*1000+n follow the car id;
    //    game-wide lists (CarClasses, List_TireCompound ...) = the target's values; List_CarMake = the target's make of the same id and
    //    code (a make the target lacks stops the copy: CopyMakes);
    //  - tables / columns only the source has (FH2 -> FH1: CarChallenges, CarChallengeTitles, Data_Car_Buckets, ToggleActive,
    //    List_TireBrand, 2 CameraOverrides columns ...): dropped; tables only FH2 has (FH1 -> FH2: Data_Car_Buckets, ToggleActive,
    //    216 / 216 FH2 cars): FH2's own leftover rows of the same id when it has them, else the donor's (nearest drivable car);
    //    FH2-only columns of shared tables: the donor's value of that table;
    //  - strings: the source's text under its key when the key is free in the target (+ its DLC), else a free key from FFFE down;
    //    languages the source lacks (FH2 -> FH1: CZ DA FI HU KO NB NL SV) get the English text (PortStrings);
    //  - zipmanifest.xml lines for every new / changed zip.
    // Conflicts and their rules (fhplan: 51 FH1 -> FH2 thumbnails, sound tuning names on both sides):
    //  - thumbnail: the target's Textures.zip already holds Thumbnail_<id> with other bytes and no target car uses it: it is the
    //    target game's own picture of this very car id (FH2 ships them for FH1 cars it lacks); it is KEPT (the target's UI style,
    //    no change needed). A missing one gets the source's picture.
    //  - shared sound names (<engine>_ET.xml, *_HT.xml, banks): a same-name file that differs is kept when a target car uses it (the
    //    target's tuning of that engine, other cars would change), replaced by the source's when none does (CarPortToFh.Tunings);
    //  - wheel zip of the same name with other bytes: the same rule (kept when a target car has that stock wheel);
    //  - big-endian .gr2 into FH1 (60 FH2 files, FH1's own are little-endian): copied as they are, one WARNING line per file (user
    //    2026-12-12: left for later).
    public sealed partial class CarPortToFh
    {
        private bool copyRoute, leftoverCar;
        private readonly Dictionary<long, long> wheelMap = new Dictionary<long, long>();
        private readonly List<string[]> wheelZips = new List<string[]>();   // { wheel MediaName, "source" | "target" }

        private void RunCopy()
        {
            if (this.sourceGame == this.targetGame)
            {
                throw new InvalidOperationException("Source and target are the same game (" + GameName(this.sourceGame) + ").");
            }
            if (!string.IsNullOrEmpty(this.RenameTo) && !Eq(this.RenameTo, this.MediaName))
            {
                throw new NotSupportedException("The FH1 <-> FH2 copy keeps the car's name (its zip, tuning and string names follow it).");
            }
            this.copyRoute = true;
            this.source = this.OpenSource();
            this.EnsureMake();       // CarPortToFh.Extras.cs
            this.target = SqliteDatabase.FromBytes(File.ReadAllBytes(this.Read(Db(this.TargetRoot))));
            this.db = SqliteDatabase.FromBytes(this.target.ToBytes());
            this.sourceSchema = DbIds.Schema(this.source);
            this.targetSchema = DbIds.Schema(this.target);
            object id = this.source.Scalar("SELECT Id FROM Data_Car WHERE MediaName = ? COLLATE NOCASE", this.MediaName);
            if (id == null)
            {
                throw new InvalidOperationException(this.MediaName + " is not in the " + GameName(this.sourceGame) + " database.");
            }
            this.sourceId = L(id);
            this.RemoveSwaps();
            this.carName = S(this.source.Scalar("SELECT MediaName FROM Data_Car WHERE Id = ?", this.sourceId));
            this.Line("{0} ({1} id {2}) -> {3}: COPY (the {1} data as it is, only what {3} needs changes)", this.carName, GameName(this.sourceGame), this.sourceId, GameName(this.targetGame));

            this.dlc = new HorizonDlc(this.targetGame, this.XeniaContent, this.ReplacedPackage);
            this.Line("installed {0} DLC: {1} package(s), {2} car(s)", GameName(this.targetGame), this.dlc.Packages, this.dlc.Cars.Count);
            this.ChooseCopyId();
            this.ChooseDonor();
            this.CopyDatabase();
            this.CopyClass();
            this.ApplyChoices();     // CarPortToFh.Choices.cs
            this.CheckDatabase();
            this.PortStrings();
            this.CopyThumbnail();
            this.CopyCarZip();
            this.CopyWheelZips();
            this.PortTires();
            this.PortSound();
            this.ApplyModelSound();
            this.Write(Db(this.TargetRoot), this.db.ToBytes());
            this.Line("database: {0}", this.Out(Db(this.TargetRoot)));
            this.UpdateManifest();
            this.Line("done: {0}", this.OutputRoot);
        }

        #region Car id

        private void ChooseCopyId()
        {
            object installed = this.target.Scalar("SELECT Id FROM Data_Car WHERE MediaName = ? COLLATE NOCASE", this.carName);
            if (installed != null)
            {
                throw new InvalidOperationException(this.carName + " is already in " + GameName(this.targetGame) + " (id " + installed + "): not a new car.");
            }
            foreach (KeyValuePair<long, string> pack in this.dlc.Cars)
            {
                if (Eq(pack.Value, this.carName))
                {
                    throw new InvalidOperationException(this.carName + " is an official " + GameName(this.targetGame) + " DLC car (id " + pack.Key + "), installed: a disc copy would meet the pack.");
                }
            }
            long id = this.sourceId;
            object other = this.target.Scalar("SELECT MediaName FROM Data_Car WHERE Id = ?", id);
            object thumbUser = this.target.Scalar("SELECT MediaName FROM Data_Car WHERE lower(Thumbnail) LIKE ?", "%thumbnail_" + id.ToString(CultureInfo.InvariantCulture) + ".xds");
            string use = this.CarColumnUse(id);
            bool taken = DbIds.Taken(this.target, id);
            if (other == null && thumbUser == null && !this.dlc.Cars.ContainsKey(id))
            {
                this.carId = id;
                if (!taken && use == null)
                {
                    this.Line("car id {0}: free in {1}, kept (car ids are one list across FM4 / FH1 / FH2)", id, GameName(this.targetGame));
                }
                else
                {
                    this.leftoverCar = true;
                    this.Line("car id {0}: kept; {1} has no Data_Car row but leftover rows of this car id ({2}): replaced by the {3} rows (tables only {1} has: its own rows stay)",
                        id, GameName(this.targetGame), use ?? "Data_CarBody", GameName(this.sourceGame));
                }
            }
            else
            {
                this.Line("car id {0} is taken in {1} ({2}): renumbered", id, GameName(this.targetGame), other != null ? "car " + S(other) : thumbUser != null ? "thumbnail of " + S(thumbUser) : "installed DLC car " + this.dlc.Cars[id]);
                this.ChooseCarId();
            }
            long max = L(this.target.Scalar("SELECT max(Id) FROM Data_Car"));
            if (this.targetGame == ForzaGame.Horizon1 && this.carId > Math.Max(max, GameIdLimits.MaxCar(ForzaGame.Horizon1)))
            {
                this.Line("car id: WARNING {0} is above every {1} car id (max {2}, DLC up to {3}): not tried in game yet", this.carId, GameName(this.targetGame), max, GameIdLimits.MaxCar(ForzaGame.Horizon1));
            }
        }

        #endregion

        #region Database

        private void CopyDatabase()
        {
            this.Line("database ({0} rows as they are; {1}-only tables / columns: {1}'s own rows of the id, else {2}):", GameName(this.sourceGame), GameName(this.targetGame), this.donorMedia);
            List<string[]> sourceTables = this.CarTables(this.sourceSchema, this.sourceGame);
            List<string[]> targetTables = this.CarTables(this.targetSchema, this.targetGame);
            HashSet<string> keptLeftovers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (this.leftoverCar)
            {
                int deleted = 0;
                List<string> kept = new List<string>();
                foreach (string[] t in targetTables)
                {
                    long n = L(this.db.Scalar("SELECT count(*) FROM " + Q(t[0]) + " WHERE " + t[1], this.carId));
                    if (n == 0)
                    {
                        continue;
                    }
                    if (sourceTables.Any(x => Eq(x[0], t[0])))
                    {
                        this.db.Execute("DELETE FROM " + Q(t[0]) + " WHERE " + t[1], this.carId);
                        deleted += (int) n;
                    }
                    else
                    {
                        keptLeftovers.Add(t[0]);
                        kept.Add(t[0] + " " + n);
                    }
                }
                this.Line("  leftover rows of id {0}: {1} deleted (the {2} rows replace them){3}", this.carId, deleted, GameName(this.sourceGame), kept.Count > 0 ? "; " + GameName(this.targetGame) + "'s own kept: " + string.Join(", ", kept.ToArray()) : "");
            }
            this.CopyCarRow();
            foreach (string[] st in sourceTables)
            {
                SqliteDatabase.Result sr = this.source.Query("SELECT * FROM " + Q(st[0]) + " WHERE " + st[1], this.sourceId);
                if (sr.Rows.Count == 0)
                {
                    continue;
                }
                if (!targetTables.Any(x => Eq(x[0], st[0])))
                {
                    this.Line("  {0}: {1} row(s) dropped ({2} has no such table)", st[0], sr.Rows.Count, GameName(this.targetGame));
                    continue;
                }
                string[] dropped = sr.Columns.Where(c => !this.targetSchema[st[0]].Contains(c, StringComparer.OrdinalIgnoreCase)).ToArray();
                if (dropped.Length > 0)
                {
                    this.Line("  {0}: columns {1} lacks dropped: {2}", st[0], GameName(this.targetGame), string.Join(", ", dropped));
                }
                this.AddRows(st[0], sr, true, this.sourceId, st[2]);
            }
            foreach (string[] t in targetTables.Where(x => !this.sourceSchema.ContainsKey(x[0])))
            {
                if (keptLeftovers.Contains(t[0]))
                {
                    this.Line("  {0}: {1}'s own row(s) of id {2} kept", t[0], GameName(this.targetGame), this.carId);
                    continue;
                }
                SqliteDatabase.Result dr = this.target.Query("SELECT * FROM " + Q(t[0]) + " WHERE " + t[1], this.donorId);
                if (dr.Rows.Count > 0 && this.Coverage(t[0], t[1]) >= 0.95)
                {
                    this.AddRows(t[0], dr, false, this.donorId, t[2]);
                }
            }
            this.References();
            this.CopyMakes();
            this.CopyWheels();
            this.CopyBucket();
            this.ReplaceLeftoverKeys();
            this.Insert();
        }

        // Data_Car: the source row; columns only the target has = the donor's; forced: Id / ModelId, ContentId 0, IsPurchased 1,
        // IsInstalled 1, IsUnicorn 0, Thumbnail (ClassID after the insert: CopyClass).
        private void CopyCarRow()
        {
            SqliteDatabase.Result s = this.source.Query("SELECT * FROM Data_Car WHERE Id = ?", this.sourceId);
            SqliteDatabase.Result d = this.target.Query("SELECT * FROM Data_Car WHERE Id = ?", this.donorId);
            List<string> cols = this.targetSchema["Data_Car"];
            Row row = new Row { Table = "Data_Car", Columns = cols.ToArray(), Values = new object[cols.Count], Fixed = new bool[cols.Count], FromSource = true };
            List<string> fromDonor = new List<string>();
            for (int i = 0; i < cols.Count; i++)
            {
                int si = Array.FindIndex(s.Columns, x => Eq(x, cols[i]));
                if (si >= 0)
                {
                    row.Values[i] = s.Rows[0][si];
                }
                else
                {
                    row.Values[i] = d.Rows[0][i];
                    fromDonor.Add(cols[i]);
                }
            }
            List<string> changed = new List<string>();
            Action<string, object> force = delegate(string c, object v)
            {
                int i = cols.FindIndex(x => Eq(x, c));
                if (i < 0)
                {
                    return;
                }
                if (S(row.Values[i]) != S(v))
                {
                    changed.Add(c + " " + S(row.Values[i]) + " -> " + S(v));
                }
                row.Values[i] = v;
                row.Fixed[i] = true;
            };
            force("Id", this.carId);
            force("ModelId", this.carId);
            force("MediaName", this.carName);
            force("ContentId", 0L);
            force("IsPurchased", 1L);
            force("IsInstalled", 1L);
            force("IsUnicorn", 0L);
            force("Thumbnail", "game:\\Media\\UI\\Textures\\Thumbnails\\Thumbnail_" + this.carId.ToString(CultureInfo.InvariantCulture) + ".xds");
            this.rows.Add(row);
            this.carRow = row;
            string[] dropped = s.Columns.Where(c => !cols.Contains(c, StringComparer.OrdinalIgnoreCase)).ToArray();
            this.Line("  Data_Car: {0} row{1}{2}{3}", GameName(this.sourceGame), changed.Count > 0 ? "; set: " + string.Join(", ", changed.ToArray()) : "",
                fromDonor.Count > 0 ? "; " + GameName(this.targetGame) + "-only columns from the donor: " + string.Join(", ", fromDonor.ToArray()) : "",
                dropped.Length > 0 ? "; " + GameName(this.sourceGame) + "-only columns dropped: " + string.Join(", ", dropped) : "");
        }

        // Every List_CarMake value of the copied rows (Data_Car.MakeID, the upgrades' ManufacturerID): the target's make of the same id
        // AND code; Data_Car.MakeName = the target's make string. ManufacturerCode alone is not unique (FH1: 22 Lancia and 55 Land
        // Rover are both "LAN"; FH2 has no 55), so a make the target lacks under its id stops the copy: a new make (List_CarMake
        // row, strings, logos) is not written yet (fhplan "not covered").
        private void CopyMakes()
        {
            List<string> missing = new List<string>();
            int chosenIndex = Array.FindIndex(this.carRow.Columns, c => Eq(c, "MakeID"));
            long? chosen = this.ChosenMake();
            if (chosen.HasValue)
            {
                this.carRow.Values[chosenIndex] = chosen.Value;
            }
            foreach (Row row in this.rows.Where(r => r.FromSource).ToList())
            {
                for (int i = 0; i < row.Columns.Length; i++)
                {
                    long v;
                    int col = i;
                    if (chosen.HasValue && row == this.carRow && i == chosenIndex)
                    {
                        row.Fixed[i] = true;    // the window's choice, an FH make already
                        continue;
                    }
                    if (!long.TryParse(S(row.Values[i]), out v) || GameDbSchema.IsNone(v)
                        || !GameDbSchema.For(this.sourceGame).Any(x => Eq(x.Table, row.Table) && Eq(x.Column, row.Columns[col]) && Eq(x.Target, "List_CarMake") && !x.IsComposite))
                    {
                        continue;
                    }
                    object code = this.source.Scalar("SELECT ManufacturerCode FROM List_CarMake WHERE ID = ?", v);
                    object own = this.target.Scalar("SELECT ManufacturerCode FROM List_CarMake WHERE ID = ?", v);
                    long mapped;
                    if (code != null && (own == null || !Eq(S(own), S(code))))
                    {
                        if (this.makes.TryGetValue(v, out mapped))
                        {
                            row.Values[i] = mapped;
                            row.Fixed[i] = true;
                            continue;
                        }
                        string m = v + " (" + S(code) + ", " + row.Table + "." + row.Columns[i] + ")";
                        if (!missing.Contains(m)) missing.Add(m);
                    }
                    row.Fixed[i] = true;
                }
            }
            if (missing.Count > 0)
            {
                throw new InvalidOperationException("Make(s) " + string.Join(", ", missing.ToArray()) + " not in " + GameName(this.targetGame) + " under the same id and code: a new make (List_CarMake row, strings, logos) is not written by the copy yet.");
            }
            int mi = Array.FindIndex(this.carRow.Columns, c => Eq(c, "MakeID"));
            long make = L(this.carRow.Values[mi]);
            int ni = Array.FindIndex(this.carRow.Columns, c => Eq(c, "MakeName"));
            object name = this.target.Scalar("SELECT DisplayName FROM List_CarMake WHERE ID = ?", make);
            if (ni >= 0 && name != null)
            {
                this.carRow.Values[ni] = name;
                this.carRow.Fixed[ni] = true;
            }
            this.Line("  make {0} ({1}): {2}'s", make, S(this.target.Scalar("SELECT ManufacturerCode FROM List_CarMake WHERE ID = ?", make)), GameName(this.targetGame));
        }

        // Every List_Wheels value of the copied rows (stock wheel and any other): the target's row of the same MediaName, else the
        // source row (its id kept when free and above the target's official range, else the next free one) + WheelExceptions /
        // WheelNormOffsets; the zips go in CopyWheelZips.
        private void CopyWheels()
        {
            long gameMax = Math.Max(GameIdLimits.Max(this.targetGame, "List_Wheels", "ID"), this.dlc.Max("List_Wheels", "ID"));
            foreach (Row row in this.rows.Where(r => r.FromSource && !Eq(r.Table, "List_Wheels")).ToList())
            {
                for (int i = 0; i < row.Columns.Length; i++)
                {
                    long v;
                    if (row.Fixed[i] || !long.TryParse(S(row.Values[i]), out v) || GameDbSchema.IsNone(v))
                    {
                        continue;
                    }
                    int col = i;
                    if (!GameDbSchema.For(this.sourceGame).Any(x => Eq(x.Table, row.Table) && Eq(x.Column, row.Columns[col]) && Eq(x.Target, "List_Wheels") && !x.IsComposite))
                    {
                        continue;
                    }
                    long nk;
                    if (!this.wheelMap.TryGetValue(v, out nk))
                    {
                        nk = this.CopyWheel(v, gameMax);
                        this.wheelMap[v] = nk;
                    }
                    if (nk >= 0)
                    {
                        row.Values[i] = nk;
                        row.Fixed[i] = true;
                    }
                }
            }
        }

        private long CopyWheel(long wheel, long gameMax)
        {
            SqliteDatabase.Result sw = this.source.Query("SELECT * FROM List_Wheels WHERE ID = ?", wheel);
            if (sw.Rows.Count == 0)
            {
                this.Line("  wheel {0}: WARNING no List_Wheels row in {1}: value left as it is", wheel, GameName(this.sourceGame));
                return -1;
            }
            string name = S(Val(sw, "MediaName"));
            if (this.wheelName == null)
            {
                this.wheelName = name;
            }
            object byName = this.target.Scalar("SELECT ID FROM List_Wheels WHERE MediaName = ? COLLATE NOCASE", name);
            this.wheelZips.Add(new string[] { name, wheel.ToString(CultureInfo.InvariantCulture) });
            if (byName != null)
            {
                this.Line("  wheel {0} {1}: {2}'s List_Wheels row {3}", wheel, name, GameName(this.targetGame), byName);
                return L(byName);
            }
            long id = (this.target.Scalar("SELECT ID FROM List_Wheels WHERE ID = ?", wheel) == null && wheel > gameMax) ? wheel : this.NextKey("List_Wheels", "ID");
            this.Adopt("List_Wheels", sw, true, "ID", wheel, id);
            foreach (string[] t in new string[][] { new string[] { "WheelExceptions", "WheelID" }, new string[] { "WheelNormOffsets", "Id" } })
            {
                if (this.Has(this.sourceSchema, t[0], t[1]) && this.Has(this.targetSchema, t[0], t[1]))
                {
                    SqliteDatabase.Result r = this.source.Query("SELECT * FROM " + Q(t[0]) + " WHERE " + Q(t[1]) + " = ?", wheel);
                    this.Adopt(t[0], r, true, t[1], wheel, id);
                }
            }
            if (id != wheel)
            {
                this.remap["List_Wheels.ID=" + wheel.ToString(CultureInfo.InvariantCulture)] = id;
            }
            this.Line("  wheel {0} {1}: not in {2}, the {3} row copied as {4}", wheel, name, GameName(this.targetGame), GameName(this.sourceGame), id);
            return id;
        }

        // FH2 Data_Car_Buckets.CarBucket: the choice (Bucket), else the copied / kept / donor row as it is.
        private void CopyBucket()
        {
            if (!this.targetSchema.ContainsKey("Data_Car_Buckets"))
            {
                return;
            }
            Row row = this.rows.FirstOrDefault(r => Eq(r.Table, "Data_Car_Buckets"));
            if (row != null)
            {
                int bi = Array.FindIndex(row.Columns, c => Eq(c, "CarBucket"));
                if (this.Bucket.HasValue && bi >= 0)
                {
                    row.Values[bi] = this.Bucket.Value;
                    row.Fixed[bi] = true;
                }
                this.Line("  Data_Car_Buckets.CarBucket {0} ({1})", bi >= 0 ? S(row.Values[bi]) : "?", this.Bucket.HasValue ? "chosen" : row.FromSource ? GameName(this.sourceGame) + "'s" : "the donor's");
                return;
            }
            object kept = this.db.Scalar("SELECT CarBucket FROM Data_Car_Buckets WHERE CarId = ?", this.carId);
            if (kept != null && this.Bucket.HasValue)
            {
                this.db.Execute("UPDATE Data_Car_Buckets SET CarBucket = ? WHERE CarId = ?", this.Bucket.Value, this.carId);
                kept = this.Bucket.Value;
            }
            if (kept != null)
            {
                this.Line("  Data_Car_Buckets.CarBucket {0} ({1})", S(kept), this.Bucket.HasValue ? "chosen" : GameName(this.targetGame) + "'s own row of the id");
            }
            else
            {
                this.Line("  WARNING no Data_Car_Buckets row (every FH2 car has one)");
            }
        }

        // A planned row whose key the target already holds: a leftover row of the kept id (key car*1000+n or the id) = replaced;
        // anything else stops the copy (a key clash the rules above should have avoided).
        private void ReplaceLeftoverKeys()
        {
            int replaced = 0;
            foreach (Row row in this.rows)
            {
                string pk = DbIds.KeyColumn(this.db, row.Table, this.targetSchema[row.Table], this.targetGame);
                int pi = (pk == null) ? -1 : Array.FindIndex(row.Columns, c => Eq(c, pk));
                long v;
                if (pi < 0 || !long.TryParse(S(row.Values[pi]), out v) || this.db.Scalar("SELECT 1 FROM " + Q(row.Table) + " WHERE " + Q(pk) + " = ?", v) == null)
                {
                    continue;
                }
                if (this.leftoverCar && (v == this.carId || (v >= 1000 && v / 1000 == this.carId)))
                {
                    this.db.Execute("DELETE FROM " + Q(row.Table) + " WHERE " + Q(pk) + " = ?", v);
                    replaced++;
                    continue;
                }
                throw new InvalidOperationException(row.Table + "." + pk + " " + v + " is already in " + GameName(this.targetGame) + ": key clash, nothing written.");
            }
            if (replaced > 0)
            {
                this.Line("  {0} leftover row(s) of id {1} under the same keys replaced", replaced, this.carId);
            }
        }

        // ClassID is an index into CarClasses (FH1 F..U 0-10, FH2 D..X 0-6): the target's class of the kept PI. FhPerf (the target's
        // own calculation) is reported beside it, not stored: the copy keeps the source's PI and ratings.
        private void CopyClass()
        {
            double pi = D(this.db.Scalar("SELECT PerformanceIndex FROM Data_Car WHERE Id = ?", this.carId));
            object before = this.source.Scalar("SELECT ClassID FROM Data_Car WHERE Id = ?", this.sourceId);
            object cls = CarPort.ClassFor(this.db, pi, this.carId);
            if (cls == null)
            {
                this.Line("class: WARNING no {0} class for PI {1}: ClassID stays {2}", GameName(this.targetGame), pi, S(before));
                return;
            }
            this.db.Execute("UPDATE Data_Car SET ClassID = ? WHERE Id = ?", cls, this.carId);
            this.Line(CultureInfo.InvariantCulture, "class: ClassID {0} ({1} in {2}) -> {3} ({4} in {5}) by the kept PerformanceIndex {6:0.000}", S(before), CarPort.ClassName(this.source, before), GameName(this.sourceGame), S(cls), CarPort.ClassName(this.db, cls), GameName(this.targetGame), pi);
            FhPerf.Result r = FhPerf.Compute(this.db, this.carId, Media(this.TargetRoot), this.targetGame);
            if (r == null || double.IsNaN(r.Pi))
            {
                this.Line("class: {0}'s own calculation (FhPerf) not computed", GameName(this.targetGame));
                return;
            }
            object own = CarPort.ClassFor(this.db, r.Pi, this.carId);
            this.Line(CultureInfo.InvariantCulture, "class: {0}'s own calculation (FhPerf, not stored) PI {1:0.000} = {2}{3}", GameName(this.targetGame), r.Pi, CarPort.ClassName(this.db, own),
                S(own) == S(cls) ? " (same class)" : " (WARNING: another class than the kept PI's)");
        }

        #endregion

        #region Files

        // media\ui\Textures.zip Thumbnails/Thumbnail_<id>.xds: added when the target lacks it; kept when the target has its own picture
        // of the id (no target car uses it: ChooseCopyId); written under the new id when renumbered.
        private void CopyThumbnail()
        {
            string thumb = S(this.source.Scalar("SELECT Thumbnail FROM Data_Car WHERE Id = ?", this.sourceId)).Replace('\\', '/');
            int at = thumb.IndexOf("Thumbnails/", StringComparison.OrdinalIgnoreCase);
            byte[] data = (at < 0) ? null : this.SourcePicture(thumb.Substring(at));
            string zip = Find(Media(this.TargetRoot, "ui"), "Textures.zip");
            ForzaZip to = new ForzaZip(this.Read(zip));
            string name = "Thumbnails/Thumbnail_" + this.carId.ToString(CultureInfo.InvariantCulture) + ".xds";
            ForzaZip.Entry old = to.Entries.FirstOrDefault(e => Eq(e.Name, name));
            if (data == null && old != null)
            {
                this.Line("thumbnail: {0} has no {1}; {2}'s own {3} is used", GameName(this.sourceGame), thumb, GameName(this.targetGame), name);
                return;
            }
            data = data ?? this.DrawnPicture(thumb);
            if (old != null && old.Crc == ForzaZip.Crc32(data) && old.UncompressedSize == data.Length)
            {
                this.Line("thumbnail: {0} same in {1}", name, GameName(this.targetGame));
                return;
            }
            if (old != null)
            {
                this.Line("thumbnail: {0} kept: {1}'s own picture of id {2} ({3} bytes; {4}'s {5} bytes not written)", name, GameName(this.targetGame), this.carId, old.UncompressedSize, GameName(this.sourceGame), data.Length);
                return;
            }
            if (this.ForPack)
            {
                this.LooseThumbnail(name, data);
                return;
            }
            to.Add(name, data);
            string output = this.Out(zip);
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            to.Save(output);
            this.changedZips.Add(zip);
            this.Line("thumbnail: {0} ({1} bytes) -> Textures.zip {2}", thumb, data.Length, name);
        }

        // media\cars\<car>.zip byte for byte. Checks only: big-endian .gr2 into FH1 (one WARNING per file), CarAttribs Version.
        private void CopyCarZip()
        {
            string from = this.FindSource("cars", this.carName + ".zip");
            if (from == null)
            {
                throw new InvalidOperationException(GameName(this.sourceGame) + " has no media\\cars\\" + this.carName + ".zip (a DLC car: its package's zip is not on the disc).");
            }
            byte[] data = File.ReadAllBytes(from);
            ForzaZip zip = new ForzaZip(from);
            string version = null;
            int be = 0;
            foreach (ForzaZip.Entry e in zip.Entries)
            {
                string lower = e.Name.ToLowerInvariant();
                if (lower.EndsWith(".gr2"))
                {
                    byte[] d = zip.Read(e);
                    if (d.Length > 0x24 && d[0x20] == 0 && d[0x23] == 7)
                    {
                        be++;
                        if (this.targetGame == ForzaGame.Horizon1)
                        {
                            this.Line("car zip: WARNING {0} is a big-endian Granny file, copied as it is (FH1's own .gr2 are all little-endian; left for later)", e.Name);
                        }
                    }
                }
                else if (lower == "carattribs.xml")
                {
                    Match m = Regex.Match(Encoding.UTF8.GetString(zip.Read(e)), "Version=\"([^\"]*)\"");
                    version = m.Success ? m.Groups[1].Value : "none";
                }
            }
            if (version != null)
            {
                HashSet<string> versions = AttribVersions(Media(this.TargetRoot, "cars"));
                if (!versions.Contains(version))
                {
                    this.Line("car zip: WARNING CarAttribs Version {0}: no {1} car has it ({2})", version, GameName(this.targetGame), string.Join(",", versions.OrderBy(v => v).ToArray()));
                }
            }
            string targetPath = Path.Combine(Media(this.TargetRoot, "cars"), this.carName + ".zip");
            ForzaZip completed = this.CompletedCopy(from);
            if (completed != null)
            {
                string like = Find(Media(this.TargetRoot, "cars"), this.carName + ".zip");
                this.SaveNew(completed, targetPath, Find(Media(this.TargetRoot, "cars"), this.donorMedia + ".zip"));
                this.Line("car zip: {0}.zip, {1} entries ({2}'s, completed){3}", this.carName, completed.Entries.Count, GameName(this.sourceGame), like != null ? ", replaces " + GameName(this.targetGame) + "'s unused one" : "");
                return;
            }
            string existing = Find(Media(this.TargetRoot, "cars"), this.carName + ".zip");
            if (existing != null && File.ReadAllBytes(existing).SequenceEqual(data))
            {
                this.Line("car zip: {0} has the same {1}.zip", GameName(this.targetGame), this.carName);
                return;
            }
            this.Write(targetPath, data);
            if (existing != null)
            {
                this.changedZips.Add(existing);
                this.Line("car zip: {0}.zip byte for byte ({1} entries{2}), replaces {3}'s unused one", this.carName, zip.Entries.Count, be > 0 ? ", " + be + " big-endian .gr2" : "", GameName(this.targetGame));
            }
            else
            {
                string like = Find(Media(this.TargetRoot, "cars"), this.donorMedia + ".zip");
                this.newZips[targetPath] = like;
                this.Line("car zip: {0}.zip byte for byte ({1} entries{2})", this.carName, zip.Entries.Count, be > 0 ? ", " + be + " big-endian .gr2" : "");
            }
        }

        private static HashSet<string> AttribVersions(string cars)
        {
            HashSet<string> r = new HashSet<string>();
            foreach (string f in Directory.GetFiles(cars, "*.zip"))
            {
                try
                {
                    ForzaZip z = new ForzaZip(f);
                    ForzaZip.Entry e = z.Entries.FirstOrDefault(x => Eq(x.Name, "CarAttribs.xml"));
                    if (e == null)
                    {
                        continue;
                    }
                    Match m = Regex.Match(Encoding.UTF8.GetString(z.Read(e)), "Version=\"([^\"]*)\"");
                    if (m.Success)
                    {
                        r.Add(m.Groups[1].Value);
                    }
                }
                catch (Exception)
                {
                }
            }
            return r;
        }

        // media\wheels\<wheel>.zip of every wheel the car uses: byte for byte when the target lacks it; the same bytes = nothing;
        // other bytes = the target's kept when a target car has that stock wheel, else replaced by the source's.
        private void CopyWheelZips()
        {
            foreach (string[] w in this.wheelZips)
            {
                string from = this.FindSource("wheels", w[0] + ".zip");
                string existing = Find(Media(this.TargetRoot, "wheels"), w[0] + ".zip");
                if (from == null)
                {
                    this.Line("wheel zip: WARNING {0} has no {1}.zip{2}", GameName(this.sourceGame), w[0], existing != null ? " (" + GameName(this.targetGame) + "'s is used)" : "");
                    continue;
                }
                byte[] data = File.ReadAllBytes(from);
                string targetPath = Path.Combine(Media(this.TargetRoot, "wheels"), w[0] + ".zip");
                if (existing == null)
                {
                    this.Write(targetPath, data);
                    object donorWheel = this.target.Scalar("SELECT w.MediaName FROM List_Wheels w JOIN Data_Car c ON c.StockWheelID = w.ID WHERE c.Id = ?", this.donorId);
                    this.newZips[targetPath] = (donorWheel == null) ? null : Find(Media(this.TargetRoot, "wheels"), S(donorWheel) + ".zip");
                    this.Line("wheel zip: {0}.zip byte for byte", w[0]);
                    continue;
                }
                if (File.ReadAllBytes(existing).SequenceEqual(data))
                {
                    this.Line("wheel zip: {0} has the same {1}.zip", GameName(this.targetGame), w[0]);
                    continue;
                }
                List<string> users = this.target.Query("SELECT c.MediaName FROM Data_Car c JOIN List_Wheels w ON w.ID = c.StockWheelID WHERE w.MediaName = ? COLLATE NOCASE", w[0]).Rows.Select(r => S(r[0])).ToList();
                if (users.Count > 0)
                {
                    this.Line("wheel zip: WARNING {0}.zip differs in {1}: {1}'s kept (stock wheel of {2})", w[0], GameName(this.targetGame), string.Join(" ", users.ToArray()));
                    continue;
                }
                this.Write(targetPath, data);
                this.changedZips.Add(existing);
                this.Line("wheel zip: {0}.zip byte for byte, replaces {1}'s unused one", w[0], GameName(this.targetGame));
            }
        }

        #endregion
    }
}
