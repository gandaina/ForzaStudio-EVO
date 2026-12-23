namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Text.RegularExpressions;

    // The database part of Uninstall on an FH1 / FH2 folder (R7, review list, 2026-12-15). CarPortToFh writes no FM4-style log and
    // its rows do not follow the FM4 rules of the main path: before, Data_CarBody, CarTrackOffsets, Data_Drivetrain, List_AeroPhysics
    // and the drivetrain parts stayed behind, and a re-port then took their ids. The rows now go by what the database says:
    //   1. the car's rows: Data_Car, every car column of the FH schema (DbIds.CarColumns: Ordinal, CarId ... CarTrackOffsets.Id) and
    //      List_UpgradeCarBody* by Id / 1000 (what CarPortToFh.CarTables writes); ContentOffersMapping.ContentId is no car id;
    //   2. the rows they point at (GameDbSchema relations of the FH game, followed through), only with a key ABOVE the game's own ids
    //      (docs/GameIdLimits.json: base + official DLC). Every key CarPortToFh makes is (NextKey / DbIds.Next, car*1000+n of the new
    //      car, a source key copied only above that range); FH's own rows (reused donor rows, game-wide lists, an unused FH engine of
    //      the same name) never go, also when no car is left on them. A table without a known limit keeps its rows;
    //   3. an engine / drivetrain / wheel that goes takes its parts (the rows of non-car tables pointing at it: List_UpgradeEngine*,
    //      List_TorqueCurve.EngineID, List_UpgradeDrivetrain*, WheelNormOffsets, WheelExceptions) and what they point at (curves);
    //   4. a row goes only when every row still pointing at it goes too (another car's List_UpgradeEngine on that engine keeps it).
    // Wheel zip: when its List_Wheels row went, or when the port's log (port_log.txt in the car zip, CarPortToFh.SaveLog) says the
    // port wrote it (FH can have the List_Wheels row without the zip: FH1 10745 AUD_R8LMS_09) and no car is left on that wheel. A port
    // from before 2026-12-15 has no log: its converted wheel zip stays (the game ships zips of wheels no car has: aftermarket rims).
    // Checks: E:\DEV\fm4dev\DirectPorts\appwork\fh (port, uninstall, dbdiff against the FH disc database).
    public partial class CarUninstall
    {
        private static readonly string[] HorizonOwners = { "Data_Engine", "Data_Drivetrain", "List_Wheels" };

        // All rows of Table with Column = Value; a part goes with its Owner.
        private sealed class RowGroup
        {
            public string Table;
            public string Column;
            public long Value;
            public RowGroup Owner;

            public string Key
            {
                get { return this.Table + "." + this.Column + "=" + this.Value.ToString(CultureInfo.InvariantCulture); }
            }

            public string Where
            {
                get { return SqliteDatabase.Quote(this.Column) + " = " + this.Value.ToString(CultureInfo.InvariantCulture); }
            }
        }

        private void SweepHorizon(SqliteDatabase db, ForzaGame game, long carId, string wheelMedia, string horizonLog, bool apply, List<string> plan,
            ref int carRows, ref int shared, ref string log)
        {
            Dictionary<string, List<string>> schema = DbIds.Schema(db);
            Func<string, string, bool> has = delegate(string table, string column)
            {
                List<string> columns;
                return schema.TryGetValue(table, out columns) && Has(columns, column);
            };
            List<GameDbSchema.Relation> relations = GameDbSchema.For(game).Where(r => !r.IsComposite && has(r.Table, r.Column) && has(r.Target, r.TargetColumn)).ToList();

            // 1. the car's tables
            List<string[]> carTables = new List<string[]>();
            carTables.Add(new string[] { "Data_Car", "Id = " + carId.ToString(CultureInfo.InvariantCulture) });
            foreach (string[] tc in DbIds.CarColumns(schema, game))
            {
                if (tc[0] != "ContentOffersMapping")
                {
                    carTables.Add(new string[] { tc[0], SqliteDatabase.Quote(tc[1]) + " = " + carId.ToString(CultureInfo.InvariantCulture) });
                }
            }
            foreach (KeyValuePair<string, List<string>> t in schema)
            {
                if (t.Key.StartsWith("List_UpgradeCarBody", StringComparison.Ordinal) && t.Value.Count > 0 && t.Value[0] == "Id" && !Has(t.Value, "Ordinal"))
                {
                    carTables.Add(new string[] { t.Key, "Id / 1000 = " + carId.ToString(CultureInfo.InvariantCulture) });
                }
            }
            HashSet<string> carTableNames = new HashSet<string>(carTables.Select(t => t[0]), StringComparer.OrdinalIgnoreCase);

            // 2-3. what the car's rows point at, above the game's own ids, and the parts of an engine / drivetrain / wheel among them
            Dictionary<string, RowGroup> groups = new Dictionary<string, RowGroup>(StringComparer.OrdinalIgnoreCase);
            List<KeyValuePair<string, SqliteDatabase.Result>> queue = new List<KeyValuePair<string, SqliteDatabase.Result>>();
            foreach (string[] t in carTables)
            {
                queue.Add(new KeyValuePair<string, SqliteDatabase.Result>(t[0], db.Query("SELECT * FROM " + SqliteDatabase.Quote(t[0]) + " WHERE " + t[1])));
            }
            HashSet<string> own = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int depth = 0; depth < 8 && queue.Count > 0; depth++)
            {
                List<KeyValuePair<string, SqliteDatabase.Result>> next = new List<KeyValuePair<string, SqliteDatabase.Result>>();
                foreach (KeyValuePair<string, SqliteDatabase.Result> rows in queue)
                {
                    foreach (GameDbSchema.Relation rel in relations.Where(r => string.Equals(r.Table, rows.Key, StringComparison.OrdinalIgnoreCase)))
                    {
                        int ci = Array.FindIndex(rows.Value.Columns, c => string.Equals(c, rel.Column, StringComparison.OrdinalIgnoreCase));
                        if (ci < 0 || carTableNames.Contains(rel.Target))
                        {
                            continue;
                        }
                        foreach (object[] row in rows.Value.Rows)
                        {
                            long v;
                            if (row[ci] == null || row[ci] is DBNull || !long.TryParse(Convert.ToString(row[ci], CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) || GameDbSchema.IsNone(v))
                            {
                                continue;
                            }
                            RowGroup g = new RowGroup { Table = rel.Target, Column = rel.TargetColumn, Value = v };
                            if (groups.ContainsKey(g.Key))
                            {
                                continue;
                            }
                            long limit = GameIdLimits.Max(game, rel.Target, rel.TargetColumn);
                            if (limit < 0 || v <= limit)
                            {
                                own.Add(g.Key);   // the game's own row (or a table whose ids are not known): never removed
                                continue;
                            }
                            groups[g.Key] = g;
                            next.Add(new KeyValuePair<string, SqliteDatabase.Result>(g.Table, db.Query("SELECT * FROM " + SqliteDatabase.Quote(g.Table) + " WHERE " + g.Where)));
                            if (!Array.Exists(HorizonOwners, o => string.Equals(o, g.Table, StringComparison.OrdinalIgnoreCase)))
                            {
                                continue;
                            }
                            foreach (GameDbSchema.Relation part in relations.Where(r => string.Equals(r.Target, g.Table, StringComparison.OrdinalIgnoreCase) && string.Equals(r.TargetColumn, g.Column, StringComparison.OrdinalIgnoreCase)
                                && !carTableNames.Contains(r.Table) && !string.Equals(r.Table, g.Table, StringComparison.OrdinalIgnoreCase)))
                            {
                                RowGroup p = new RowGroup { Table = part.Table, Column = part.Column, Value = v, Owner = g };
                                if (!groups.ContainsKey(p.Key))
                                {
                                    groups[p.Key] = p;
                                    next.Add(new KeyValuePair<string, SqliteDatabase.Result>(p.Table, db.Query("SELECT * FROM " + SqliteDatabase.Quote(p.Table) + " WHERE " + p.Where)));
                                }
                            }
                        }
                    }
                }
                queue = next;
            }

            foreach (string[] t in carTables)
            {
                carRows += this.Delete(db, t[0], t[1], apply, plan);
            }

            // 4. a row stays while a row that does not go points at it; a part stays with its owner
            List<RowGroup> going = groups.Values.ToList();
            bool changed = true;
            while (changed)
            {
                changed = false;
                foreach (RowGroup g in going.Where(x => x.Owner == null).ToList())
                {
                    string user = HorizonUser(db, relations, g, going);
                    if (user == null)
                    {
                        continue;
                    }
                    going.RemoveAll(x => x == g || x.Owner == g);
                    plan.Add(string.Format(CultureInfo.InvariantCulture, "  kept {0} {1} = {2}: {3}", g.Table, g.Column, g.Value, user));
                    changed = true;
                }
            }
            bool wheelGone = false;
            foreach (RowGroup g in going)
            {
                shared += this.Delete(db, g.Table, g.Where, apply, plan);
                wheelGone |= g.Owner == null && string.Equals(g.Table, "List_Wheels", StringComparison.OrdinalIgnoreCase);
            }
            plan.Add(string.Format(CultureInfo.InvariantCulture, "  {0} rows the car points at are {1}'s own (ids not above the game's): kept", own.Count, CarPortToFh.GameName(game)));

            // the wheel zip (read by the files step through the "wheel zip:" line)
            string zipName = null;
            if (wheelGone && wheelMedia != null)
            {
                zipName = wheelMedia;
            }
            else if (horizonLog != null)
            {
                Match written = Regex.Match(horizonLog, @"^wheel zip: ([^\s,\\/]+)\.zip, \d+ carbin", RegexOptions.Multiline);
                if (written.Success)
                {
                    object user = db.Scalar("SELECT c.MediaName FROM Data_Car c JOIN List_Wheels w ON w.ID = c.StockWheelID WHERE w.MediaName = ? COLLATE NOCASE LIMIT 1", written.Groups[1].Value);
                    if (user == null)
                    {
                        zipName = written.Groups[1].Value;
                    }
                    else
                    {
                        plan.Add("  kept Media\\wheels\\" + written.Groups[1].Value + ".zip (the port wrote it): stock wheel of " + user);
                    }
                }
            }
            if (zipName != null)
            {
                log += "\nwheel zip: Media\\wheels\\" + zipName + ".zip\n";
            }
        }

        // A row outside the going groups that points at g, or null.
        private static string HorizonUser(SqliteDatabase db, List<GameDbSchema.Relation> relations, RowGroup g, List<RowGroup> going)
        {
            foreach (GameDbSchema.Relation rel in relations.Where(r => string.Equals(r.Target, g.Table, StringComparison.OrdinalIgnoreCase) && string.Equals(r.TargetColumn, g.Column, StringComparison.OrdinalIgnoreCase)))
            {
                SqliteDatabase.Result rows = db.Query("SELECT * FROM " + SqliteDatabase.Quote(rel.Table) + " WHERE " + SqliteDatabase.Quote(rel.Column) + " = ?", g.Value);
                List<RowGroup> same = going.Where(x => string.Equals(x.Table, rel.Table, StringComparison.OrdinalIgnoreCase)).ToList();
                foreach (object[] row in rows.Rows)
                {
                    bool goes = same.Exists(delegate(RowGroup x)
                    {
                        int ci = Array.FindIndex(rows.Columns, c => string.Equals(c, x.Column, StringComparison.OrdinalIgnoreCase));
                        long v;
                        return ci >= 0 && row[ci] != null && long.TryParse(Convert.ToString(row[ci], CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) && v == x.Value;
                    });
                    if (!goes)
                    {
                        return "used by " + rel.Table;
                    }
                }
            }
            return null;
        }
    }
}
