namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;

    // THE RULE (user 2026-12-26, "regola ferrea"): the display is always and only with weight reduction 2 and 3, on every car.
    // The Haltech display as an upgrade (user 2026-12-26: "deve funzionare come la Supra"): it comes with weight reduction 2 and 3,
    // as in the Supra RZ kits. The game shows a part named in List_PartsStrings only when a fitted row of the car calls it, so those
    // weight rows get a text with the display's name (after what they had: -seatR...). The table is one for every car and package:
    // the new Ids are free in the game and in all the installed packages.
    internal static class HaltechRows
    {
        public static readonly int[] Levels = { 2, 3 };
        private const string Texts = "List_PartsStrings", Weight = "List_UpgradeCarBodyWeight";
        private const long FirstText = 300;         // the game has 1-136, kit packages have used up to 257
        internal const int LongestText = 82;         // of the game's own and of the kits seen in game

        // The Ids of List_PartsStrings in the installed packages, those of the file left out (this car's own mod pack).
        public static HashSet<long> Taken(string content, string but)
        {
            HashSet<long> taken = new HashSet<long>();
            foreach (string file in (content != null && Directory.Exists(content)) ? Directory.GetFiles(content) : new string[0])
            {
                if ((but != null && Path.GetFullPath(file).Equals(Path.GetFullPath(but), StringComparison.OrdinalIgnoreCase)) || !StfsReader.IsPackage(file))
                {
                    continue;
                }
                foreach (byte[] merge in ModCarDb.PackageMerges(file))
                {
                    using (SqliteDatabase db = SqliteDatabase.FromBytes(merge))
                    {
                        if (DbIds.HasTable(db, Texts))
                        {
                            db.Query("SELECT Id FROM " + Texts).Rows.ForEach(delegate(object[] row) { taken.Add(Convert.ToInt64(row[0], CultureInfo.InvariantCulture)); });
                        }
                    }
                }
            }
            return taken;
        }

        private static List<object[]> Rows(SqliteDatabase db, string media)
        {
            return db.Query("SELECT w.Id, w.Level, p.Id, p.PartsString FROM " + Weight + " w LEFT JOIN " + Texts + " p ON p.Id = w.PartsStringID"
                + " WHERE w.CarBodyID IN (SELECT CarBodyID FROM List_UpgradeCarBody WHERE Ordinal = ?) ORDER BY w.Id", NewPart.CarId(db, media)).Rows;
        }

        // The car has a weight reduction of those levels to hang the display on.
        public static bool Possible(SqliteDatabase db, string media)
        {
            return Rows(db, media).Exists(delegate(object[] row) { return Array.IndexOf(Levels, Convert.ToInt32(row[1], CultureInfo.InvariantCulture)) >= 0; });
        }

        // full: the car's whole database (game, packages, this mod pack). into: where the rows go, the same database or a package's
        // merge; null = full. Null: nothing to change.
        public static byte[] Write(byte[] full, byte[] into, string media, HashSet<long> taken, List<string> report)
        {
            return Write(full, into, media, taken, report, delegate(int level, List<string> names)
            {
                names.RemoveAll(IsDisplay);
                if (Array.IndexOf(Levels, level) >= 0)
                {
                    names.Add(HaltechScreen.Part);
                }
            }, IsDisplay);
        }

        private static bool IsDisplay(string name)
        {
            return name.Trim().Equals(HaltechScreen.Part, StringComparison.OrdinalIgnoreCase);
        }

        // The part names each weight row of the car calls now, with its level.
        public static List<KeyValuePair<int, string>> Called(SqliteDatabase db, string media)
        {
            return Rows(db, media).ConvertAll(delegate(object[] row) { return new KeyValuePair<int, string>(Convert.ToInt32(row[1], CultureInfo.InvariantCulture), (row[3] as string) ?? ""); });
        }

        // change: the names a weight row of that level calls, changed in place. ours: the names a text that no row calls any more must
        // not keep (seats and steering wheel: CabinRows).
        public static byte[] Write(byte[] full, byte[] into, string media, HashSet<long> taken, List<string> report, Action<int, List<string>> change, Predicate<string> ours)
        {
            using (SqliteDatabase db = SqliteDatabase.FromBytes(full))
            using (SqliteDatabase target = SqliteDatabase.FromBytes(into ?? full))
            {
                Dictionary<string, long> texts = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                HashSet<long> used = new HashSet<long>(taken);
                foreach (object[] row in db.Query("SELECT Id, PartsString FROM " + Texts + " ORDER BY Id DESC").Rows)
                {
                    long id = Convert.ToInt64(row[0], CultureInfo.InvariantCulture);
                    used.Add(id);
                    if (!taken.Contains(id))
                    {
                        texts[Convert.ToString(row[1], CultureInfo.InvariantCulture)] = id;
                    }
                }
                Dictionary<long, long> weights = new Dictionary<long, long>();
                Dictionary<long, string> made = new Dictionary<long, string>();
                foreach (object[] row in Rows(db, media))
                {
                    int level = Convert.ToInt32(row[1], CultureInfo.InvariantCulture);
                    string had = (row[3] as string) ?? "";
                    List<string> names = new List<string>(had.Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries));
                    change(level, names);
                    string text = string.Join(",", names.ToArray());
                    long id = 0;
                    if (text.Length > LongestText)
                    {
                        throw new InvalidDataException("The weight reduction of level " + level + " already calls too many parts (" + had + ").");
                    }
                    if (text.Length > 0 && !texts.TryGetValue(text, out id))
                    {
                        for (id = FirstText; used.Contains(id); id++)
                        {
                        }
                        used.Add(id);
                        texts[text] = id;
                        made[id] = text;
                    }
                    if (!text.Equals(had, StringComparison.OrdinalIgnoreCase) || (text.Length > 0 && row[2] != null && !(row[2] is DBNull) && taken.Contains(Convert.ToInt64(row[2], CultureInfo.InvariantCulture))))
                    {
                        weights[Convert.ToInt64(row[0], CultureInfo.InvariantCulture)] = id;
                        report.Add("level " + level + ": " + ((text.Length > 0) ? text + " (" + Texts + " " + id + ")" : "no part"));
                    }
                }
                if (weights.Count == 0)
                {
                    return null;
                }
                foreach (KeyValuePair<long, string> text in made)
                {
                    Dictionary<string, object> values = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                    values["Id"] = text.Key;
                    values["PartsString"] = text.Value;
                    Put(db, target, Texts, text.Key, values);
                }
                foreach (KeyValuePair<long, long> weight in weights)
                {
                    SqliteDatabase.Result row = db.Query("SELECT * FROM " + Weight + " WHERE Id = ?", weight.Key);
                    Dictionary<string, object> values = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                    for (int c = 0; c < row.Columns.Length; c++)
                    {
                        values[row.Columns[c]] = row.Rows[0][c];
                    }
                    values["PartsStringID"] = (values["PartsStringID"] is string) ? (object) weight.Value.ToString(CultureInfo.InvariantCulture) : weight.Value;
                    Put(db, target, Weight, weight.Key, values);
                }
                // a text of ours no row calls any more must not stay: its name would hide the part
                List<object[]> old = target.Query("SELECT Id, PartsString FROM " + Texts).Rows.FindAll(delegate(object[] row)
                {
                    long id = Convert.ToInt64(row[0], CultureInfo.InvariantCulture);
                    return !taken.Contains(id) && id >= FirstText && !weights.ContainsValue(id)
                        && Array.Exists(Convert.ToString(row[1], CultureInfo.InvariantCulture).Split(','), ours)
                        && !Array.Exists(new string[] { Weight, "List_UpgradeCarBodyChassisStiffness" }, delegate(string table)
                        {
                            return DbIds.HasTable(target, table) && Convert.ToInt64(target.Scalar("SELECT count(*) FROM " + table + " WHERE PartsStringID = ?", id), CultureInfo.InvariantCulture) > 0;
                        });
                });
                old.ForEach(delegate(object[] row) { target.Execute("DELETE FROM " + Texts + " WHERE Id = " + Convert.ToString(row[0], CultureInfo.InvariantCulture)); });
                return target.ToBytes();
            }
        }

        private static void Put(SqliteDatabase schema, SqliteDatabase target, string table, long id, Dictionary<string, object> values)
        {
            List<string> columns = DlcPackage.CreateLike(schema, target, table);      // a merge may not have the table
            target.Execute("DELETE FROM " + table + " WHERE Id = " + id.ToString(CultureInfo.InvariantCulture));
            DlcPackage.Insert(target, table, columns, new List<object[]> { DlcPackage.RowOf(columns, values) });
        }
    }
}
