namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;

    // The database rows of a car ported into FH (w6\README.md section 1, measured on FH1 176 / FH2 216 cars):
    //  - every FH car table (DbIds.CarColumns + List_UpgradeCarBody* by Id / 1000; career / profile / challenge tables left out): the
    //    source's rows, FH-only columns from the donor's row of that table (else FH's commonest value); a table the source lacks gets
    //    the donor's rows when at least 95 % of FH's drivable cars have rows (FH2 Data_Car_Buckets, ToggleActive: 216 / 216);
    //  - List_UpgradeDrivetrain: the stock row only (FH has no drivetrain swap: 1 row, Level 0, on 176 / 176 and 216 / 216 cars);
    //  - keys car*1000+n follow the new id; a key column the source table lacks takes FH's own rule measured on its rows;
    //  - the rows they point at (GameDbSchema relations of the source game, 5 deep): absent in FH = copied (a new key when the old one
    //    is inside FH's official range, base + DLC, or car-derived), same = FH's row, differs = FH's game-wide list or a new key;
    //    Data_Engine / Data_Drivetrain bring their List_Upgrade* parts (keys parent*1000+n follow), List_TorqueCurve follows its engine.
    //    Same EngineID + MediaName in FH = FH's own engine (CarPortToFm3 rule).
    //  - Data_Car: the source row; FH-only columns (IsSelectable, Specials, IsRentable, OffRoad*, IsCameraCollidable,
    //    UseBoxCameraCollision) = FH's commonest value on its drivable disc cars; forced: Id = ModelId, MediaName, ContentId 0,
    //    IsPurchased 1, IsInstalled 1, IsUnicorn 0 (user rule), IsArcade (choice), Thumbnail, GaugeID / MakeIcon (FH constants -1 /
    //    'BOING'); PI, class, ratings, Sim peaks, weight: FhPerf.Store.
    public sealed partial class CarPortToFh
    {
        private static readonly string[] NotCarData =
        {
            "EventParticipants", "Events", "DestinationEvents", "Rewards_", "NewProfile_", "ContentOffersMapping", "Demo_CarList", "E3Drivers",
            "FreeRoamDrivers", "FirstTimeCareerDrivers", "IECars", "KinectSplitscreenCars", "BarnfindCars", "EventRecommendedCars",
            "EventShowroomChallenges", "HasCarExperience", "CarChallenges", "CarChallengeTitles", "ArcadeCarList", "OptionalRallyUpgrades",
            "CarPIOverrides", "CarUpgradeExceptions", "CarListFilters"
        };
        private static readonly string[] HorizonOnlyColumns =
        {
            "IsSelectable", "Specials", "IsRentable", "OffRoadEnginePowerScale", "OffRoadFrontWheelGripScale", "OffRoadRearWheelGripScale",
            "OffRoadTCSFullEffectMultiplier", "IsCameraCollidable", "UseBoxCameraCollision"
        };
        private static readonly string[] OwnedByOneCar = { "Data_CarBody", "Data_Drivetrain", "List_AeroPhysics" };   // one-car rows, w6 1c

        private sealed class Row
        {
            public string Table;
            public string[] Columns;
            public object[] Values;
            public bool[] Fixed;        // key / forced: never repointed
            public bool FromSource;
        }

        private readonly List<Row> rows = new List<Row>();
        private readonly Dictionary<string, long> remap = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);   // "Table.Column=old" -> new
        private readonly HashSet<string> visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, object> commonest = new Dictionary<string, object>();
        private Row carRow;
        private string wheelName;
        private bool wheelFromTarget;

        private static bool NotCar(string table)
        {
            return NotCarData.Any(delegate(string c) { return c.EndsWith("_") ? table.StartsWith(c, StringComparison.OrdinalIgnoreCase) : Eq(c, table); });
        }

        private List<string> BodyTables(Dictionary<string, List<string>> schema)
        {
            return schema.Keys.Where(delegate(string k) { return k.StartsWith("List_UpgradeCarBody", StringComparison.OrdinalIgnoreCase) && !schema[k].Contains("Ordinal", StringComparer.OrdinalIgnoreCase); }).OrderBy(k => k).ToList();
        }

        // table, WHERE with one ? for the car id, key column ("Id" for the body tables)
        private List<string[]> CarTables(Dictionary<string, List<string>> schema, ForzaGame game)
        {
            List<string[]> list = new List<string[]>();
            foreach (string[] tc in DbIds.CarColumns(schema, game))
            {
                if (!NotCar(tc[0]))
                {
                    list.Add(new string[] { tc[0], Q(tc[1]) + " = ?", tc[1] });
                }
            }
            foreach (string t in this.BodyTables(schema))
            {
                list.Add(new string[] { t, "Id / 1000 = ?", "Id" });
            }
            return list;
        }

        private bool IsCarTable(string table)
        {
            return Eq(table, "Data_Car") || this.CarTables(this.targetSchema, this.targetGame).Any(x => Eq(x[0], table));
        }

        private bool Has(Dictionary<string, List<string>> schema, string table, string column)
        {
            List<string> c;
            return schema.TryGetValue(table, out c) && c.Contains(column, StringComparer.OrdinalIgnoreCase);
        }

        private object Commonest(string table, string column, string where)
        {
            string key = table + "." + column + "|" + where;
            object value;
            if (!this.commonest.TryGetValue(key, out value))
            {
                value = this.target.Scalar("SELECT " + Q(column) + " FROM " + Q(table) + (where ?? "") + " GROUP BY " + Q(column) + " ORDER BY count(*) DESC LIMIT 1");
                this.commonest[key] = value;
            }
            return value;
        }

        // Share of FH's drivable cars with rows in a car table.
        private double Coverage(string table, string where)
        {
            long all = L(this.target.Scalar("SELECT count(*) FROM Data_Car WHERE IsSelectable = 1"));
            long with = L(this.target.Scalar("SELECT count(*) FROM Data_Car c WHERE IsSelectable = 1 AND EXISTS (SELECT 1 FROM " + Q(table) + " WHERE " + where.Replace("?", "c.Id") + ")"));
            return with / (double) Math.Max(1, all);
        }

        private long CarKey(long value, long from)
        {
            return (value >= 1000 && value / 1000 == from) ? this.carId * 1000 + value % 1000 : (value == from ? this.carId : value);
        }

        private void PortDatabase()
        {
            this.Line("database ({0} rows of the {2} car; FH-only columns / tables from {1}):", GameName(this.targetGame), this.donorMedia, GameName(this.sourceGame));
            this.PortCarRow();
            List<string[]> sourceTables = this.CarTables(this.sourceSchema, this.sourceGame);
            foreach (string[] t in this.CarTables(this.targetSchema, this.targetGame))
            {
                string[] st = sourceTables.FirstOrDefault(x => Eq(x[0], t[0]));
                SqliteDatabase.Result sr = (st == null) ? null : this.source.Query("SELECT * FROM " + Q(t[0]) + " WHERE " + st[1], this.sourceId);
                if (sr != null && Eq(t[0], "List_UpgradeDrivetrain") && sr.Rows.Count > 1)
                {
                    int before = sr.Rows.Count;
                    sr = this.source.Query("SELECT * FROM " + Q(t[0]) + " WHERE " + st[1] + " AND Level = 0", this.sourceId);
                    this.Line("  List_UpgradeDrivetrain: {0} drivetrain swap(s) left out ({1} has none)", before - sr.Rows.Count, GameName(this.targetGame));
                }
                if (sr != null && sr.Rows.Count > 0)
                {
                    this.AddRows(t[0], sr, true, this.sourceId, t[2]);
                    continue;
                }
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
            if (this.Motorsport3Source)
            {
                this.Motorsport3Rows();     // CarPortToFh.Sources.cs
            }
            this.Insert();
            if (this.Motorsport3Source)
            {
                this.Motorsport3Camera();
            }
        }

        private void PortCarRow()
        {
            SqliteDatabase.Result s = this.source.Query("SELECT * FROM Data_Car WHERE Id = ?", this.sourceId);
            SqliteDatabase.Result d = this.target.Query("SELECT * FROM Data_Car WHERE Id = ?", this.donorId);
            List<string> cols = this.targetSchema["Data_Car"];
            Row row = new Row { Table = "Data_Car", Columns = cols.ToArray(), Values = new object[cols.Count], Fixed = new bool[cols.Count], FromSource = true };
            List<string> fromDonor = new List<string>();
            for (int i = 0; i < cols.Count; i++)
            {
                int si = Array.FindIndex(s.Columns, x => Eq(x, cols[i]));
                if (Array.Exists(HorizonOnlyColumns, x => Eq(x, cols[i])))
                {
                    row.Values[i] = this.Commonest("Data_Car", cols[i], " WHERE IsSelectable = 1 AND ContentId = 0");
                }
                else if (si >= 0)
                {
                    row.Values[i] = s.Rows[0][si];
                }
                else
                {
                    row.Values[i] = d.Rows[0][i];
                    fromDonor.Add(cols[i]);
                }
            }
            if (this.Motorsport3Source)
            {
                // FM3 numbers body types and model families differently from FH (FamilyIds, the rule of the FH -> FM3 port the other
                // way round; review 2026-12-15: copied raw before, FM3 8 Super Car = FH 8 Superlight). Fixed: References leaves them.
                foreach (string column in FamilyIds.Columns)
                {
                    int i = cols.FindIndex(x => Eq(x, column));
                    if (i < 0 || Array.FindIndex(s.Columns, x => Eq(x, column)) < 0 || row.Values[i] == null || row.Values[i] is DBNull || d.Rows[0][i] == null || d.Rows[0][i] is DBNull)
                    {
                        continue;
                    }
                    long from = L(row.Values[i]);
                    string why;
                    row.Values[i] = FamilyIds.Map(this.source, this.SourceRoot, this.target, this.TargetRoot, column, from, this.MediaName, this.carId, L(d.Rows[0][i]), out why);
                    row.Fixed[i] = true;
                    this.Line("  Data_Car.{0}: FM3 {1} -> {2} {3} ({4})", column, from, GameName(this.targetGame), row.Values[i], why);
                }
            }
            Action<string, object> force = delegate(string c, object v)
            {
                int i = cols.FindIndex(x => Eq(x, c));
                if (i >= 0)
                {
                    row.Values[i] = v;
                    row.Fixed[i] = true;
                }
            };
            force("Id", this.carId);
            force("ModelId", this.carId);
            force("MediaName", this.carName);
            force("ContentId", 0L);
            force("IsPurchased", 1L);
            force("IsInstalled", 1L);
            force("IsUnicorn", 0L);
            force("IsArcade", this.Arcade ? 1L : 0L);
            force("Thumbnail", "game:\\Media\\UI\\Textures\\Thumbnails\\Thumbnail_" + this.carId.ToString(CultureInfo.InvariantCulture) + ".xds");
            force("GaugeID", this.Commonest("Data_Car", "GaugeID", null));
            force("MakeIcon", this.Commonest("Data_Car", "MakeIcon", null));
            this.rows.Add(row);
            this.carRow = row;
            string[] dropped = s.Columns.Where(c => !cols.Contains(c, StringComparer.OrdinalIgnoreCase)).ToArray();
            this.Line("  Data_Car: {4} row; {0}-only columns = {0}'s commonest on drivable disc cars ({1}){2}{3}", GameName(this.targetGame), string.Join(", ", HorizonOnlyColumns),
                fromDonor.Count > 0 ? "; from the donor: " + string.Join(", ", fromDonor.ToArray()) : "", dropped.Length > 0 ? "; " + GameName(this.sourceGame) + " columns left out: " + string.Join(", ", dropped) : "", GameName(this.sourceGame));
        }

        private void AddRows(string table, SqliteDatabase.Result r, bool fromSource, long fromCar, string keyColumn)
        {
            List<string> dc = this.targetSchema[table];
            string pk = DbIds.KeyColumn(this.target, table, dc, this.targetGame);
            SqliteDatabase.Result donorRow = fromSource ? this.target.Query("SELECT * FROM " + Q(table) + " WHERE " + (keyColumn == "Id" ? "Id / 1000 = ?" : Q(keyColumn) + " = ?") + " LIMIT 1", this.donorId) : null;
            List<string> filled = new List<string>();
            string keyRule = null;
            int index = 0;
            foreach (object[] x in r.Rows)
            {
                Row row = new Row { Table = table, Columns = dc.ToArray(), Values = new object[dc.Count], Fixed = new bool[dc.Count], FromSource = fromSource };
                for (int i = 0; i < dc.Count; i++)
                {
                    int si = Array.FindIndex(r.Columns, c => Eq(c, dc[i]));
                    if (si >= 0)
                    {
                        row.Values[i] = x[si];
                    }
                    else if (donorRow != null && donorRow.Rows.Count > 0)
                    {
                        row.Values[i] = donorRow.Rows[0][i];
                        if (!filled.Contains(dc[i])) filled.Add(dc[i]);
                    }
                    else
                    {
                        row.Values[i] = this.Commonest(table, dc[i], null);
                        if (!filled.Contains(dc[i])) filled.Add(dc[i]);
                    }
                    long v;
                    if ((Eq(dc[i], keyColumn) || (pk != null && Eq(dc[i], pk) && si >= 0)) && long.TryParse(S(row.Values[i]), out v))
                    {
                        row.Values[i] = this.CarKey(v, fromCar);
                        row.Fixed[i] = true;
                        // a serial key (Combo_Engines.EngineComboID, not car*1000+n) FH already uses: the next free one
                        if (!Eq(dc[i], keyColumn) && L(row.Values[i]) == v && this.db.Scalar("SELECT 1 FROM " + Q(table) + " WHERE " + Q(dc[i]) + " = ?", v) != null)
                        {
                            row.Values[i] = this.NextKey(table, dc[i]);
                            this.remap[table + "." + dc[i] + "=" + v.ToString(CultureInfo.InvariantCulture)] = L(row.Values[i]);
                            keyRule = dc[i] + " " + v + " taken in " + GameName(this.targetGame) + " -> " + row.Values[i];
                        }
                    }
                }
                // a key column the source table lacks: FH's own rule on its rows (car*1000 + a column / car*1000 + n / serial)
                int pki = (pk == null) ? -1 : dc.FindIndex(c => Eq(c, pk));
                if (pki >= 0 && Array.FindIndex(r.Columns, c => Eq(c, pk)) < 0 && !Eq(pk, keyColumn))
                {
                    keyRule = this.NewKey(table, pk, keyColumn, dc, row, index);
                    row.Fixed[pki] = true;
                    filled.Remove(pk);
                }
                this.rows.Add(row);
                index++;
            }
            this.Line("  {0}: {1} {2} row(s){3}{4}", table, r.Rows.Count, fromSource ? GameName(this.sourceGame) : "donor", filled.Count > 0 ? "; " + GameName(this.targetGame) + "-only columns from the donor: " + string.Join(", ", filled.ToArray()) : "", keyRule != null ? "; key " + keyRule : "");
        }

        private string NewKey(string table, string pk, string carColumn, List<string> dc, Row row, int index)
        {
            int pki = dc.FindIndex(c => Eq(c, pk));
            long total = L(this.target.Scalar("SELECT count(*) FROM " + Q(table)));
            if (carColumn != "Id")
            {
                foreach (string cc in dc)
                {
                    if (Eq(cc, pk) || Eq(cc, carColumn))
                    {
                        continue;
                    }
                    if (L(this.target.Scalar("SELECT count(*) FROM " + Q(table) + " WHERE " + Q(pk) + " % 1000 = " + Q(cc) + " AND " + Q(pk) + " / 1000 = " + Q(carColumn))) == total)
                    {
                        row.Values[pki] = this.carId * 1000 + L(row.Values[dc.FindIndex(c => Eq(c, cc))]);
                        return pk + " = car*1000 + " + cc;
                    }
                }
                if (L(this.target.Scalar("SELECT count(*) FROM " + Q(table) + " WHERE " + Q(pk) + " / 1000 = " + Q(carColumn))) == total)
                {
                    row.Values[pki] = this.carId * 1000 + L(this.target.Scalar("SELECT min(" + Q(pk) + " % 1000) FROM " + Q(table))) + index;
                    return pk + " = car*1000 + n";
                }
            }
            row.Values[pki] = DbIds.Next(this.db, table, pk, this.targetGame) + this.rows.Count(q => q.Table == table && q.Fixed[pki]);
            return pk + " serial (DbIds.Next)";
        }

        private void References()
        {
            List<Row> queue = new List<Row>(this.rows);
            int reused = 0;
            for (int depth = 0; depth < 5 && queue.Count > 0; depth++)
            {
                List<Row> next = new List<Row>();
                foreach (Row row in queue)
                {
                    ForzaGame game = row.FromSource ? this.sourceGame : this.targetGame;
                    SqliteDatabase from = row.FromSource ? this.source : this.target;
                    Dictionary<string, List<string>> fromSchema = row.FromSource ? this.sourceSchema : this.targetSchema;
                    foreach (GameDbSchema.Relation rel in GameDbSchema.For(game).Where(x => Eq(x.Table, row.Table) && !x.IsComposite))
                    {
                        int ci = Array.FindIndex(row.Columns, c => Eq(c, rel.Column));
                        long v;
                        if (ci < 0 || row.Fixed[ci] || !long.TryParse(S(row.Values[ci]), out v) || GameDbSchema.IsNone(v))
                        {
                            continue;
                        }
                        if (this.IsCarTable(rel.Target) || Eq(rel.Target, "List_Wheels") || Eq(rel.Target, "List_CarMake")
                            || !this.Has(fromSchema, rel.Target, rel.TargetColumn) || !this.Has(this.targetSchema, rel.Target, rel.TargetColumn))
                        {
                            continue;
                        }
                        if (!this.visited.Add((row.FromSource ? "S:" : "D:") + rel.Target + "." + rel.TargetColumn + "=" + v))
                        {
                            continue;
                        }
                        SqliteDatabase.Result sr = from.Query("SELECT * FROM " + Q(rel.Target) + " WHERE " + Q(rel.TargetColumn) + " = ?", v);
                        if (sr.Rows.Count == 0)
                        {
                            continue;
                        }
                        SqliteDatabase.Result dr = this.target.Query("SELECT * FROM " + Q(rel.Target) + " WHERE " + Q(rel.TargetColumn) + " = ?", v);
                        bool owned = OwnedByOneCar.Contains(rel.Target, StringComparer.OrdinalIgnoreCase);
                        long nk = v;
                        string what;
                        if (!row.FromSource)
                        {
                            if (!owned)
                            {
                                reused++;
                                continue;
                            }
                            nk = (v / 1000 == this.donorId) ? this.carId * 1000 + v % 1000 : this.NextKey(rel.Target, rel.TargetColumn);
                            what = "the donor's one-car row under " + nk;
                        }
                        else
                        {
                            string cmp = Compare(sr, dr);
                            long gameMax = Math.Max(GameIdLimits.Max(this.targetGame, rel.Target, rel.TargetColumn), this.dlc.Max(rel.Target, rel.TargetColumn));
                            long parentNew = -1;
                            if (v >= 1000)
                            {
                                foreach (string owner in new string[] { "Data_Engine.EngineID=", "Data_Drivetrain.DrivetrainID=" })
                                {
                                    long pn;
                                    if (this.remap.TryGetValue(owner + (v / 1000).ToString(CultureInfo.InvariantCulture), out pn))
                                    {
                                        parentNew = pn;
                                    }
                                }
                            }
                            // (not on the FH1 <-> FH2 copy: there the car keeps its own engine values; a differing row = a new key below)
                            bool ownEngine = Eq(rel.Target, "Data_Engine") && this.NeedsOwnEngine(v);
                            if (!ownEngine && Eq(rel.Target, "Data_Engine") && dr.Rows.Count > 0 && Eq(S(Val(sr, "MediaName")), S(Val(dr, "MediaName"))) && !this.copyRoute)
                            {
                                this.Line("  Data_Engine {0} ({1}): {2}'s own engine{3}", v, S(Val(dr, "MediaName")), GameName(this.targetGame), cmp == "same" ? "" : " (differs: " + cmp + ")");
                                continue;
                            }
                            if (v >= 1000 && v / 1000 == this.sourceId)
                            {
                                nk = this.carId * 1000 + v % 1000;
                                what = "car key -> " + nk;
                            }
                            else if (parentNew > 0)
                            {
                                nk = parentNew * 1000 + v % 1000;
                                what = "follows its engine / drivetrain -> " + nk;
                            }
                            else if (ownEngine)
                            {
                                nk = this.NextKey(rel.Target, rel.TargetColumn);
                                what = "a row of the car's own, for the chosen engine sound -> " + nk;
                            }
                            else if (cmp == "same")
                            {
                                reused++;
                                continue;
                            }
                            else if (cmp == "absent" && v > gameMax)
                            {
                                what = "copied (above " + GameName(this.targetGame) + "'s range " + gameMax + ")";
                            }
                            else if (cmp == "absent")
                            {
                                nk = this.NextKey(rel.Target, rel.TargetColumn);
                                what = "inside " + GameName(this.targetGame) + "'s range (base + DLC max " + gameMax + ") -> " + nk;
                            }
                            else if (!rel.Target.StartsWith("Data_", StringComparison.OrdinalIgnoreCase) && !owned)
                            {
                                reused++;   // a game-wide list (tire compounds, classes ...): FH's values
                                continue;
                            }
                            else
                            {
                                nk = this.NextKey(rel.Target, rel.TargetColumn);
                                what = "differs in " + GameName(this.targetGame) + " (" + cmp + ") -> " + nk;
                            }
                        }
                        if (nk != v)
                        {
                            this.remap[rel.Target + "." + rel.TargetColumn + "=" + v.ToString(CultureInfo.InvariantCulture)] = nk;
                        }
                        this.Line("  {0}.{1} {2}: {3} row(s), {4}", rel.Target, rel.TargetColumn, v, sr.Rows.Count, what);
                        next.AddRange(this.Adopt(rel.Target, sr, row.FromSource, rel.TargetColumn, v, nk));
                        if (Eq(rel.Target, "Data_Engine") || Eq(rel.Target, "Data_Drivetrain"))
                        {
                            next.AddRange(this.Parts(rel.TargetColumn, v, nk, from, fromSchema, row.FromSource));
                        }
                    }
                }
                queue = next;
            }
            this.Line("  {0} referenced rows are {1}'s own (same content, game-wide lists, the donor's shared rows)", reused, GameName(this.targetGame));
        }

        private long NextKey(string table, string column)
        {
            string prefix = table + "." + column + "=";
            long taken = this.remap.Count(k => k.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
            return Math.Max(DbIds.Next(this.db, table, column, this.targetGame), this.dlc.Max(table, column) + 1) + taken;
        }

        private static object Val(SqliteDatabase.Result r, string column)
        {
            int i = Array.FindIndex(r.Columns, x => Eq(x, column));
            return (i < 0 || r.Rows.Count == 0) ? null : r.Rows[0][i];
        }

        private List<Row> Adopt(string table, SqliteDatabase.Result r, bool fromSource, string keyColumn, long oldKey, long newKey)
        {
            List<string> dc = this.targetSchema[table];
            List<Row> added = new List<Row>();
            foreach (object[] x in r.Rows)
            {
                Row row = new Row { Table = table, Columns = dc.ToArray(), Values = new object[dc.Count], Fixed = new bool[dc.Count], FromSource = fromSource };
                for (int i = 0; i < dc.Count; i++)
                {
                    int si = Array.FindIndex(r.Columns, c => Eq(c, dc[i]));
                    row.Values[i] = (si >= 0) ? x[si] : this.Commonest(table, dc[i], null);
                    long v;
                    if (Eq(dc[i], keyColumn))
                    {
                        row.Values[i] = newKey;
                        row.Fixed[i] = true;
                    }
                    else if (Eq(dc[i], "Id") && newKey != oldKey && long.TryParse(S(row.Values[i]), out v) && v / 1000 == oldKey)
                    {
                        row.Values[i] = newKey * 1000 + v % 1000;
                        row.Fixed[i] = true;
                    }
                }
                this.rows.Add(row);
                added.Add(row);
            }
            return added;
        }

        // The List_Upgrade* rows keyed by an engine / drivetrain (CarPortToFm3.CopyPowertrain).
        private List<Row> Parts(string key, long oldKey, long newKey, SqliteDatabase from, Dictionary<string, List<string>> fromSchema, bool fromSource)
        {
            List<Row> all = new List<Row>();
            List<string> names = new List<string>();
            foreach (string t in this.targetSchema.Keys.Where(n => n.StartsWith("List_Upgrade", StringComparison.Ordinal) && n != "List_UpgradeEngine" && n != "List_UpgradeDrivetrain" && this.Has(this.targetSchema, n, key) && this.Has(fromSchema, n, key)).ToList())
            {
                SqliteDatabase.Result r = from.Query("SELECT * FROM " + Q(t) + " WHERE " + Q(key) + " = ?", oldKey);
                if (r.Rows.Count == 0)
                {
                    continue;
                }
                all.AddRange(this.Adopt(t, r, fromSource, key, oldKey, newKey));
                names.Add(t.Substring("List_Upgrade".Length) + " " + r.Rows.Count);
            }
            this.Line("    parts of {0} {1}: {2}", key, newKey, string.Join(", ", names.ToArray()));
            return all;
        }

        private static string Compare(SqliteDatabase.Result s, SqliteDatabase.Result d)
        {
            if (d.Rows.Count == 0)
            {
                return "absent";
            }
            if (d.Rows.Count != s.Rows.Count)
            {
                return s.Rows.Count + " rows against " + d.Rows.Count;
            }
            HashSet<string> diffs = new HashSet<string>();
            for (int i = 0; i < s.Rows.Count; i++)
            {
                for (int c = 0; c < s.Columns.Length; c++)
                {
                    int dc = Array.FindIndex(d.Columns, x => Eq(x, s.Columns[c]));
                    if (dc < 0)
                    {
                        continue;
                    }
                    string a = S(s.Rows[i][c]), b = S(d.Rows[i][dc]);
                    double x1, y1;
                    if (a != b && !(double.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out x1) && double.TryParse(b, NumberStyles.Float, CultureInfo.InvariantCulture, out y1) && Math.Abs(x1 - y1) <= 1e-6 * Math.Max(1, Math.Abs(x1))))
                    {
                        diffs.Add(s.Columns[c]);
                    }
                }
            }
            return diffs.Count == 0 ? "same" : "columns " + string.Join(",", diffs.Take(6).ToArray());
        }

        // Make ids keep their meaning in all games: FH's make of the same id (and code); Data_Car.MakeName = FH's make string.
        private void PortMake()
        {
            int mi = Array.FindIndex(this.carRow.Columns, c => Eq(c, "MakeID"));
            long make = L(this.carRow.Values[mi]);
            object code = this.source.Scalar("SELECT ManufacturerCode FROM List_CarMake WHERE ID = ?", make);
            object own = this.target.Scalar("SELECT ManufacturerCode FROM List_CarMake WHERE ID = ?", make);
            long? chosen = this.ChosenMake();
            if (chosen.HasValue)
            {
                make = chosen.Value;
                code = this.target.Scalar("SELECT ManufacturerCode FROM List_CarMake WHERE ID = ?", make);
                this.carRow.Values[mi] = make;
                this.carRow.Fixed[mi] = true;
            }
            else if (own == null || !Eq(S(own), S(code)))
            {
                if (!this.makes.TryGetValue(make, out make))
                {
                    throw new InvalidOperationException("The car's make (" + S(code) + ") is not in " + GameName(this.targetGame) + ". Choose one of its makes in the window.");
                }
                this.carRow.Values[mi] = make;
                this.carRow.Fixed[mi] = true;
            }
            int ni = Array.FindIndex(this.carRow.Columns, c => Eq(c, "MakeName"));
            object name = this.target.Scalar("SELECT DisplayName FROM List_CarMake WHERE ID = ?", make);
            if (ni >= 0 && name != null)
            {
                this.carRow.Values[ni] = name;
                this.carRow.Fixed[ni] = true;
            }
            this.Line("  make {0} ({1}): {2}'s", make, S(code), GameName(this.targetGame));
        }

        // FH's wheel of the same MediaName first (all W6 samples: FH ships wheel zips of cars it lacks), else the source wheel (row + zip).
        private void PortWheel()
        {
            int wi = Array.FindIndex(this.carRow.Columns, c => Eq(c, "StockWheelID"));
            long wheel = L(this.carRow.Values[wi]);
            SqliteDatabase.Result sw = this.source.Query("SELECT * FROM List_Wheels WHERE ID = ?", wheel);
            if (sw.Rows.Count == 0)
            {
                throw new InvalidOperationException("StockWheelID " + wheel + ": no List_Wheels row in " + GameName(this.sourceGame) + ".");
            }
            this.wheelName = S(Val(sw, "MediaName"));
            object byName = this.target.Scalar("SELECT ID FROM List_Wheels WHERE MediaName = ? COLLATE NOCASE", this.wheelName);
            this.carRow.Fixed[wi] = true;
            // FH keeps List_Wheels rows of wheels it has no zip for (FH1 and FH2: the C63, Starion, R8 LMS rows, no media\wheels zip):
            // the row is FH's, the zip is the FM4 wheel converted
            bool zip = Find(Media(this.TargetRoot, "wheels"), this.wheelName + ".zip") != null;
            if (byName != null)
            {
                this.carRow.Values[wi] = L(byName);
                this.wheelFromTarget = zip && !this.ForceWheelConversion;
                this.Line("  wheel {0}: {1}'s List_Wheels row {2}; {3}", this.wheelName, GameName(this.targetGame), byName,
                    !zip ? "no zip in " + GameName(this.targetGame) + ": the " + GameName(this.sourceGame) + " wheel converted" : this.ForceWheelConversion ? "zip converted anyway (check run)" : GameName(this.targetGame) + "'s zip");
                if (!zip && this.dlc.Entries.Any(e => e.StartsWith("media/wheels/" + this.wheelName.ToLowerInvariant() + "/")))
                {
                    this.Line("  WARNING wheel {0}: an installed {1} DLC has it: the disc zip meets the pack's", this.wheelName, GameName(this.targetGame));
                }
                return;
            }
            long gameMax = Math.Max(GameIdLimits.Max(this.targetGame, "List_Wheels", "ID"), this.dlc.Max("List_Wheels", "ID"));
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
            this.carRow.Values[wi] = id;
            this.Line("  wheel {0}: not in {1}, List_Wheels row {2} + the converted zip", this.wheelName, GameName(this.targetGame), id);
        }

        // FH2: Data_Car_Buckets.CarBucket (garage / autoshow group, CarBuckets.str) = the choice, else the donor's (its row came above).
        private void PortBucket()
        {
            Row row = this.rows.FirstOrDefault(r => r.Table == "Data_Car_Buckets");
            if (row == null)
            {
                if (this.targetSchema.ContainsKey("Data_Car_Buckets"))
                {
                    this.Line("  WARNING no Data_Car_Buckets row (every FH2 car has one)");
                }
                return;
            }
            int bi = Array.FindIndex(row.Columns, c => Eq(c, "CarBucket"));
            if (this.Bucket.HasValue)
            {
                row.Values[bi] = this.Bucket.Value;
            }
            row.Fixed[bi] = true;
            this.Line("  Data_Car_Buckets.CarBucket {0}{1}; ToggleActive {2}", row.Values[bi], this.Bucket.HasValue ? " (chosen)" : " (the donor's)", this.rows.Any(r => r.Table == "ToggleActive") ? "row written" : "-");
        }

        // The planned rows into the FH database: references to renumbered owners follow first.
        private void Insert()
        {
            foreach (Row row in this.rows)
            {
                ForzaGame game = row.FromSource ? this.sourceGame : this.targetGame;
                long owner = row.FromSource ? this.sourceId : this.donorId;
                for (int i = 0; i < row.Columns.Length; i++)
                {
                    long v;
                    if (row.Fixed[i] || !long.TryParse(S(row.Values[i]), out v))
                    {
                        continue;
                    }
                    foreach (GameDbSchema.Relation rel in GameDbSchema.For(game).Where(x => Eq(x.Table, row.Table) && Eq(x.Column, row.Columns[i]) && !x.IsComposite))
                    {
                        long nk;
                        if (this.remap.TryGetValue(rel.Target + "." + rel.TargetColumn + "=" + v.ToString(CultureInfo.InvariantCulture), out nk))
                        {
                            row.Values[i] = nk;
                            break;
                        }
                        if (this.IsCarTable(rel.Target) && v >= 1000 && v / 1000 == owner)
                        {
                            row.Values[i] = this.carId * 1000 + v % 1000;
                            break;
                        }
                    }
                }
            }
            int written = 0;
            foreach (Row row in this.rows)
            {
                this.db.Execute("INSERT INTO " + Q(row.Table) + " (" + string.Join(",", row.Columns.Select(c => Q(c)).ToArray()) + ") VALUES (" + string.Join(",", row.Columns.Select(c => "?").ToArray()) + ")", row.Values);
                written++;
            }
            this.Line("  {0} rows written in {1} tables", written, this.rows.Select(r => r.Table).Distinct().Count());
        }

        // PI, class, ratings, Sim peaks, weight: FH's own calculation (FhPerf, media\physics.zip PI.xml) as a whole set.
        private void Performance()
        {
            string problem;
            FhPerf.Result r = FhPerf.Store(this.db, this.carId, Media(this.TargetRoot), this.targetGame, out problem);
            if (r == null)
            {
                this.Line("performance: WARNING not computed ({0}); PI, class and ratings stay {1}'s, which is the wrong scale for FH", problem, GameName(this.sourceGame));
                return;
            }
            double fm4Pi = this.Has(this.sourceSchema, "Data_Car", "PerformanceIndex") ? D(this.source.Scalar("SELECT PerformanceIndex FROM Data_Car WHERE Id = ?", this.sourceId)) : 0;
            this.Line(CultureInfo.InvariantCulture, "performance ({0}'s calculation): PI {1:0.000} = {2} ({9} {3:0.000}), speed {4:0.0} acceleration {5:0.0} launch {6:0.0} braking {7:0.0} handling {8:0.0}",
                GameName(this.targetGame), r.Pi, FhPerf.Shown(this.db, r.Pi), fm4Pi, r.SpeedRating, r.AccelerationRating, r.LaunchRating, r.BrakingRating, r.HandlingRating, GameName(this.sourceGame));
            this.DropUnusedListRows();
        }

        // A game-wide list row References copied for the car that no row points at once FhPerf has set the car's own values (R7,
        // 2026-12-15: FM4 class 7 'R3' copied into FH2 as CarClasses 7, FH2's classes stop at 6, then ClassID = FH2's class 5 of the PI):
        // removed again, and out of this.rows so PortStrings writes no strings for it. Uninstall follows the car's rows and would
        // never find it. Only adopted rows of lists (not Data_*, car tables, upgrade parts, curves, wheels: those have their own rules).
        private void DropUnusedListRows()
        {
            List<GameDbSchema.Relation> rels = GameDbSchema.For(this.targetGame).Where(x => !x.IsComposite && this.Has(this.targetSchema, x.Table, x.Column) && this.Has(this.targetSchema, x.Target, x.TargetColumn)).ToList();
            foreach (Row row in this.rows.ToList())
            {
                if (this.IsCarTable(row.Table) || row.Table.StartsWith("Data_", StringComparison.OrdinalIgnoreCase) || row.Table.StartsWith("List_Upgrade", StringComparison.OrdinalIgnoreCase)
                    || Eq(row.Table, "List_TorqueCurve") || Eq(row.Table, "List_Wheels") || OwnedByOneCar.Contains(row.Table, StringComparer.OrdinalIgnoreCase))
                {
                    continue;
                }
                string key = null;
                object value = null;
                bool used = false;
                foreach (GameDbSchema.Relation rel in rels.Where(x => Eq(x.Target, row.Table)))
                {
                    int ci = Array.FindIndex(row.Columns, c => Eq(c, rel.TargetColumn));
                    if (ci < 0 || row.Values[ci] == null)
                    {
                        continue;
                    }
                    key = row.Columns[ci];
                    value = row.Values[ci];
                    used |= this.db.Scalar("SELECT 1 FROM " + Q(rel.Table) + " WHERE " + Q(rel.Column) + " = ? LIMIT 1", value) != null;
                }
                if (used || key == null)
                {
                    continue;
                }
                this.db.Execute("DELETE FROM " + Q(row.Table) + " WHERE " + Q(key) + " = ?", value);
                this.rows.Remove(row);
                this.Line("  {0}.{1} {2}: copied for the car, no row points at it after the performance step: removed", row.Table, key, value);
            }
        }

        private void CheckDatabase()
        {
            List<string> errors = DbIds.CheckCar(this.db, this.carId, this.sourceId, this.carName, this.targetGame);
            foreach (string e in errors)
            {
                this.Line("database check: ERROR {0}", e);
            }
            if (errors.Count > 0)
            {
                throw new InvalidOperationException("The database check failed (" + errors.Count + " problem(s)): nothing more is written.");
            }
            this.Line("database check: OK");
        }

        private void Line(IFormatProvider provider, string format, params object[] args)
        {
            this.Report.AppendLine(string.Format(provider, format, args));
        }
    }
}
