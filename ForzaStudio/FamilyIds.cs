using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace ForzaStudio
{
    // Data_Car.FamilyBodyID / FamilyModelID (List_FamilyBody "body type", List_FamilyModel "model family": the event
    // restrictions' Body and Model family filters) from one game's numbering to another's. The ids are NOT the same between
    // games: FM4 / FH1 / FH2 renumbered the body types (FM3 2 Sub Compact, 3 Hatchback, 4 Saloon, 5 Coupe ... FM4 2 City Car,
    // 3 Economy, 4 Hatchback, 5 Wagon ... 10 Sports Car, 11 Supercar), and only 5 of the 315 cars FM3 and FM4 share keep the
    // same body id; model families 1-29 agree except 11 (FM3 Altezza / FM4 IS), 24 (FM3 911 / FM4 Miata, MX-5) and 27 (FM3 A4 /
    // FM4 S4), and FM3 has no 30-38 (FM4's Challenger ... Hybrid). FH2 also writes ids its own tables lack (body 24, 26, 27,
    // 31, 36, 38; model 47, 51: FER_LaFerrari_13 27 / 47). Survey: E:\DEV\fm4dev\DirectPorts\family\README.md.
    //
    // The value, first rule that answers:
    //   1. the target game has the car (same MediaName): its own value;
    //   2. the source row's English name is a target row's name (letters and digits, case ignored: "Super Car" = "Supercar",
    //      "Hatchback", "GT2", "Integra"): that row;
    //   3. the cars both games have with the same source value: the target value most of them have (a tie: the same id if it
    //      is one of them, else the lowest);
    //   4. none: FamilyBodyID the fallback given (the FM3 donor's, the closest car), FamilyModelID the target's most used
    //      value (1 None in every game: a model family is never guessed from another car).
    // A source value the target already uses for the same thing comes out unchanged by rule 2 or 3.
    // Both ways (review 2026-12-15): FM4 / FH -> FM3 (CarPortToFm3.PortCarRow) and FM3 -> FM4 (CarPort.PortCarRow) / FM3 -> FH
    // (CarPortToFh.PortCarRow); source and target are whatever the caller passes, every lookup is in that game's own tables and
    // English string table, the fallback is the target donor's body. FH1 / FH2 / FM4 share one numbering: no call between them.
    internal static class FamilyIds
    {
        public static readonly string[] Columns = { "FamilyBodyID", "FamilyModelID" };

        public static string Table(string column)
        {
            return (column == "FamilyBodyID") ? "List_FamilyBody" : "List_FamilyModel";
        }

        // The target id for the source value; why says which rule answered (a report line's tail).
        public static long Map(SqliteDatabase source, string sourceRoot, SqliteDatabase target, string targetRoot, string column,
            long value, string mediaName, long excludeCarId, long fallback, out string why)
        {
            string table = Table(column);
            object own = target.Scalar("SELECT " + column + " FROM Data_Car WHERE MediaName = ? COLLATE NOCASE AND Id <> ?", mediaName, excludeCarId);
            if (own != null)
            {
                why = "the target game's own value for the car";
                return Convert.ToInt64(own, CultureInfo.InvariantCulture);
            }
            string name = Name(source, sourceRoot, table, value);
            if (name != null)
            {
                foreach (KeyValuePair<long, string> row in Names(target, targetRoot, table))
                {
                    if (row.Value == name)
                    {
                        why = "same name";
                        return row.Key;
                    }
                }
            }
            Dictionary<string, long> targetCars = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            foreach (object[] r in target.Query("SELECT MediaName, " + column + " FROM Data_Car WHERE " + column + " IS NOT NULL").Rows)
            {
                targetCars[(string) r[0]] = Convert.ToInt64(r[1], CultureInfo.InvariantCulture);
            }
            Dictionary<long, int> votes = new Dictionary<long, int>();
            int shared = 0;
            foreach (object[] r in source.Query("SELECT MediaName FROM Data_Car WHERE " + column + " = ?", value).Rows)
            {
                long v;
                if (r[0] is string && targetCars.TryGetValue((string) r[0], out v))
                {
                    int n;
                    votes.TryGetValue(v, out n);
                    votes[v] = n + 1;
                    shared++;
                }
            }
            if (shared > 0)
            {
                long best = 0;
                int most = -1;
                foreach (KeyValuePair<long, int> vote in votes)
                {
                    bool better = vote.Value > most
                        || (vote.Value == most && best != value && (vote.Key == value || vote.Key < best));
                    if (better)
                    {
                        best = vote.Key;
                        most = vote.Value;
                    }
                }
                why = string.Format(CultureInfo.InvariantCulture, "{0} of {1} cars both games have with that value", most, shared);
                return best;
            }
            if (column == "FamilyModelID")
            {
                object mode = target.Scalar("SELECT FamilyModelID FROM Data_Car GROUP BY FamilyModelID ORDER BY count(*) DESC, FamilyModelID LIMIT 1");
                if (mode != null)
                {
                    why = "no car or name to go by: the target's most used model family";
                    return Convert.ToInt64(mode, CultureInfo.InvariantCulture);
                }
            }
            why = "no car or name to go by: the donor's";
            return fallback;
        }

        // A family row's English name, letters and digits only, lower case; null when the row or its string is missing.
        private static string Name(SqliteDatabase db, string root, string table, long id)
        {
            foreach (KeyValuePair<long, string> row in Names(db, root, table))
            {
                if (row.Key == id)
                {
                    return row.Value;
                }
            }
            return null;
        }

        private static readonly Dictionary<string, Dictionary<int, string>> cache = new Dictionary<string, Dictionary<int, string>>(StringComparer.OrdinalIgnoreCase);

        private static List<KeyValuePair<long, string>> Names(SqliteDatabase db, string root, string table)
        {
            List<KeyValuePair<long, string>> names = new List<KeyValuePair<long, string>>();
            Dictionary<int, string> strings = Strings(root, table);
            if (strings == null || !DbIds.HasTable(db, table))
            {
                return names;
            }
            foreach (object[] r in db.Query("SELECT Id, DisplayName FROM " + table).Rows)
            {
                string key = r[1] as string;
                uint id;
                string text;
                if (key != null && key.StartsWith("_&", StringComparison.Ordinal)
                    && uint.TryParse(key.Substring(2), NumberStyles.None, CultureInfo.InvariantCulture, out id)
                    && strings.TryGetValue((int) (id & 0xFFFF), out text))
                {
                    string plain = Plain(text);
                    if (plain.Length > 0)
                    {
                        names.Add(new KeyValuePair<long, string>(Convert.ToInt64(r[0], CultureInfo.InvariantCulture), plain));
                    }
                }
            }
            return names;
        }

        // The table's .str of the game's English string table (Media\StringTables\EN.zip), or null.
        private static Dictionary<int, string> Strings(string root, string table)
        {
            if (root == null)
            {
                return null;
            }
            string path = Path.Combine(Path.Combine(Path.Combine(root, "Media"), "StringTables"), "EN.zip");
            string key = path + "|" + table;
            Dictionary<int, string> strings;
            lock (cache)
            {
                if (cache.TryGetValue(key, out strings))
                {
                    return strings;
                }
                try
                {
                    if (File.Exists(path))
                    {
                        ForzaZip zip = new ForzaZip(path);
                        foreach (ForzaZip.Entry entry in zip.Entries)
                        {
                            if (string.Equals(Path.GetFileNameWithoutExtension(entry.Name), table, StringComparison.OrdinalIgnoreCase)
                                && entry.Name.EndsWith(".str", StringComparison.OrdinalIgnoreCase))
                            {
                                strings = StringTable.Parse(zip.Read(entry));
                                break;
                            }
                        }
                    }
                }
                catch (Exception)
                {
                    strings = null;
                }
                cache[key] = strings;
                return strings;
            }
        }

        private static string Plain(string text)
        {
            StringBuilder plain = new StringBuilder();
            foreach (char c in text)
            {
                if (c < 128 && char.IsLetterOrDigit(c))
                {
                    plain.Append(char.ToLowerInvariant(c));
                }
            }
            return plain.ToString();
        }
    }
}
