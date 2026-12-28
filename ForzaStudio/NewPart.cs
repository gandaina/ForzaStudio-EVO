using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace ForzaStudio
{
    // New Part (step 3 of the rim and part packs, user 2026-12-16: "generiamo un paraurti nuovo ... creazione dei nodi sui vari carbin,
    // nb. cofano va in .carbin e in cockpit non in lod0 ... qualcosa che faccia intuire che vanno importati i modelli").
    // The five games know 26 variants of each body part by the letter at the end of its name; List_PartsStrings has them all
    // (1 = BumperFa ... 26 = BumperFz). The shop offers the rows of the part's upgrade table for the car, the game draws the part the
    // row names and hides the others. So a new part = a copy of one the car has, under a free letter, in every model file that has
    // it (bumpers, skirts, wing: main and _lod0; hood: main and _cockpit, as the game's own), and one row.
    internal sealed class NewPart
    {
        internal sealed class Kind
        {
            public string Title;
            public string[] Parts;          // names without the letter; the skirts are two
            public string Table, TableFm2;
            public int FirstString;         // List_PartsStrings of letter a
        }

        public static readonly Kind[] Kinds =
        {
            Make("Front bumper", "FrontBumper", 1, "bumperF"),
            Make("Rear bumper", "RearBumper", 28, "bumperR"),
            Make("Side skirts", "SideSkirt", 82, "skirtL", "skirtR"),
            Make("Hood", "Hood", 108, "hood"),
            Make("Rear wing", "RearWing", 55, "wing"),
        };

        private static Kind Make(string title, string table, int first, params string[] parts)
        {
            Kind kind = new Kind();
            kind.Title = title;
            kind.Parts = parts;
            kind.Table = (table == "RearWing") ? "List_UpgradeRearWing" : "List_UpgradeCarBody" + table;
            kind.TableFm2 = "List_Upgrade" + table;
            kind.FirstString = first;
            return kind;
        }

        #region Letters

        internal static List<string> Names(byte[] carbin)
        {
            List<string> names = new List<string>();
            if (CarModelFolder.IsMotorsport2(carbin))
            {
                new Fm2CarbinModel(carbin).Parts.ForEach(delegate(Fm2CarbinModel.Part part) { names.Add(part.Name); });
            }
            else
            {
                new CarbinModel(carbin, true).Sections.ForEach(delegate(CarbinModel.Section section) { names.Add(section.Name); });
            }
            return names;
        }

        // The endings of the kind's parts in the files: letters and "race"; a skirt counts with both sides.
        public static List<string> Endings(Kind kind, IEnumerable<byte[]> files)
        {
            List<string> endings = new List<string>();
            foreach (byte[] file in files)
            {
                List<string> names = Names(file);
                foreach (string name in names)
                {
                    if (!name.StartsWith(kind.Parts[0], StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    string ending = name.Substring(kind.Parts[0].Length).ToLowerInvariant();
                    bool known = (ending.Length == 1 && ending[0] >= 'a' && ending[0] <= 'z') || ending.EndsWith("race", StringComparison.Ordinal);
                    if (known && !endings.Contains(ending) && Array.TrueForAll(kind.Parts, delegate(string part) { return names.Exists(delegate(string n) { return n.Equals(part + ending, StringComparison.OrdinalIgnoreCase); }); }))
                    {
                        endings.Add(ending);
                    }
                }
            }
            endings.Sort(delegate(string a, string b) { return (a.Length != b.Length) ? a.Length - b.Length : string.CompareOrdinal(a, b); });
            return endings;
        }

        #endregion

        #region The database

        private static string TableOf(Kind kind, SqliteDatabase db)
        {
            return DbIds.HasTable(db, kind.Table) ? kind.Table : kind.TableFm2;
        }

        // The value the table's rows have for the car: its body in FM3, FM4 and FH, the car itself for the wing and in FM2.
        private static KeyValuePair<string, long> Owner(SqliteDatabase db, string table, long car)
        {
            string body = DbIds.Schema(db)[table].Find(delegate(string c) { return c.Equals("CarBodyID", StringComparison.OrdinalIgnoreCase); });
            if (body == null)
            {
                return new KeyValuePair<string, long>("Ordinal", car);
            }
            object id = db.Scalar("SELECT CarBodyID FROM List_UpgradeCarBody WHERE Ordinal = ? ORDER BY IsStock DESC LIMIT 1", car);
            return new KeyValuePair<string, long>(body, (id == null || id == DBNull.Value) ? car * 1000 : Convert.ToInt64(id, CultureInfo.InvariantCulture));
        }

        public static long CarId(SqliteDatabase db, string media)
        {
            object id = db.Scalar("SELECT Id FROM Data_Car WHERE MediaName = ? COLLATE NOCASE", media);
            if (id == null || id == DBNull.Value)
            {
                throw new InvalidDataException("The database has no car " + media + ".");
            }
            return Convert.ToInt64(id, CultureInfo.InvariantCulture);
        }

        // The first letter neither a model nor a row of the car uses; '\0' when all 26 are taken.
        public static char FreeLetter(Kind kind, SqliteDatabase db, long car, List<string> endings)
        {
            HashSet<string> taken = new HashSet<string>(endings);
            string table = TableOf(kind, db);
            KeyValuePair<string, long> owner = Owner(db, table, car);
            foreach (object[] row in db.Query("SELECT PartsStringId FROM " + table + " WHERE " + owner.Key + " = ?", owner.Value).Rows)
            {
                int id;
                if (int.TryParse(Convert.ToString(row[0], CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out id) && id >= kind.FirstString && id < kind.FirstString + 26)
                {
                    taken.Add(((char) ('a' + id - kind.FirstString)).ToString());
                }
            }
            for (char letter = 'b'; letter <= 'z'; letter++)
            {
                if (!taken.Contains(letter.ToString()))
                {
                    return letter;
                }
            }
            return '\0';
        }

        // The row that puts the part in the shop, as a street part (level 1): the numbers of the car's own street part, or of one of
        // another car. Returns the table and the values by column.
        public static Dictionary<string, object> Row(Kind kind, SqliteDatabase db, long car, char letter, long maker, long price, out string table)
        {
            table = TableOf(kind, db);
            KeyValuePair<string, long> owner = Owner(db, table, car);
            string ids = "SELECT * FROM " + table + " WHERE Level = 1 AND IsStock = 0";
            SqliteDatabase.Result like = db.Query(ids + " AND " + owner.Key + " = ? ORDER BY Sequence LIMIT 1", owner.Value);
            if (like.Rows.Count == 0)
            {
                like = db.Query(ids + " ORDER BY Id LIMIT 1");
            }
            if (like.Rows.Count == 0)
            {
                throw new InvalidDataException(table + " has no street part to take the numbers from.");
            }
            // PartsStringId is text in most tables: as the game's own rows write it
            string word = (string) db.Scalar("SELECT PartsString FROM List_PartsStrings WHERE Id = ?", (long) (kind.FirstString + letter - 'a'));
            if (word == null || !word.Split(',')[0].Equals(kind.Parts[0] + letter, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("List_PartsStrings does not have " + kind.Parts[0] + letter + " where the games have it.");
            }
            Dictionary<string, object> values = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < like.Columns.Length; i++)
            {
                values[like.Columns[i]] = like.Rows[0][i];
            }
            object[] last = db.Query("SELECT max(Id), max(Sequence) FROM " + table + " WHERE " + owner.Key + " = ?", owner.Value).Rows[0];
            long id = (last[0] == null || last[0] is DBNull) ? owner.Value : Convert.ToInt64(last[0], CultureInfo.InvariantCulture) + 1;
            while (Convert.ToInt64(db.Scalar("SELECT count(*) FROM " + table + " WHERE Id = ?", id), CultureInfo.InvariantCulture) > 0)
            {
                id++;
            }
            bool text = values["PartsStringId"] is string;
            long parts = kind.FirstString + letter - 'a';
            values["Id"] = id;
            values[owner.Key] = owner.Value;
            values["Sequence"] = (last[1] == null || last[1] is DBNull) ? 1L : Convert.ToInt64(last[1], CultureInfo.InvariantCulture) + 1;
            values["ManufacturerId"] = maker;
            values["PartsStringId"] = text ? (object) parts.ToString(CultureInfo.InvariantCulture) : parts;
            values["Price"] = price;
            return values;
        }

        public static byte[] Insert(byte[] database, SqliteDatabase schema, string table, Dictionary<string, object> values)
        {
            using (SqliteDatabase db = SqliteDatabase.FromBytes(database))
            {
                List<string> columns = DlcPackage.CreateLike(schema, db, table);      // a pack's merge may not have the table
                DlcPackage.Insert(db, table, columns, new List<object[]> { DlcPackage.RowOf(columns, values) });
                return db.ToBytes();
            }
        }

        #endregion

        #region The models

        // The part copied under the new letter in one model file; null when the file does not have it. sign: IMPORT ME in front of it.
        public static byte[] Add(byte[] carbin, Kind kind, string from, char letter, bool sign)
        {
            List<string> names = Names(carbin);
            bool any = false, fm2 = CarModelFolder.IsMotorsport2(carbin);
            foreach (string part in kind.Parts)
            {
                string source = names.Find(delegate(string n) { return n.Equals(part + from, StringComparison.OrdinalIgnoreCase); });
                if (source == null)
                {
                    continue;
                }
                any = true;
                string made = part + letter;
                if (fm2)
                {
                    Fm2CarbinModel model = new Fm2CarbinModel(carbin);
                    model.DuplicatePart(source, made);
                    carbin = model.ToBytes();
                }
                else
                {
                    CarbinModel model = new CarbinModel(carbin, true);
                    model.DuplicateSection(source, made);
                    carbin = model.ToBytes();
                }
                carbin = sign ? WithSign(carbin, part, made) : carbin;
            }
            return any ? carbin : null;
        }

        // The parts the sign has a place on (Write).
        internal static bool HasSignPlace(string part)
        {
            return Array.IndexOf(new string[] { "bumperF", "bumperR", "skirtL", "skirtR", "hood", "wing", "body", "trunk" }, part) >= 0;
        }

        // IMPORT ME on a part of an FM4 / FH model.
        internal static void Sign(CarbinModel model, string part, string made)
        {
            ObjMesh.Material letters = Letters(model, made);
            CarbinModel.Section section = model.Find(made);
            Dictionary<uint, ObjMesh> lods = new Dictionary<uint, ObjMesh>();
            foreach (CarbinModel.SubSection sub in section.SubSections)
            {
                if (!lods.ContainsKey(sub.Lod))
                {
                    ObjMesh lod = ObjMesh.FromLod(section, sub.Lod);
                    if (letters.Triangles.Count == 0)
                    {
                        Write(letters, lod, part);
                    }
                    lod.Materials.Add(letters);
                    lods[sub.Lod] = lod;
                }
            }
            model.RebuildLods(made, lods, null, false);
        }

        // The sign's material, one the car has; without triangles yet.
        private static ObjMesh.Material Letters(CarbinModel names, string made)
        {
            HashSet<string> materials = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            names.Sections.ForEach(delegate(CarbinModel.Section s) { s.SubSections.ForEach(delegate(CarbinModel.SubSection sub) { materials.Add(sub.Name); }); });
            string material = names.Find(made).SubSections[0].Name;
            foreach (string wanted in new string[] { "chrome", "plastic2", "plastic", "black" })
            {
                if (materials.Contains(wanted))
                {
                    material = wanted;
                    break;
                }
            }
            ObjMesh.Material letters = new ObjMesh.Material();
            letters.Name = material;
            letters.Exact = true;
            return letters;
        }

        private static byte[] WithSign(byte[] carbin, string part, string made)
        {
            if (!PartObjImport.Handles(carbin))
            {
                CarbinModel model = new CarbinModel(carbin, true);
                Sign(model, part, made);
                return model.ToBytes();
            }
            ObjMesh.Material letters = Letters(PartObjImport.Names(carbin), made);
            string material = letters.Name;
            ObjMesh mesh = new ObjMesh();
            mesh.Materials.Add(letters);
            string folder = null;
            try
            {
                ObjMesh shape;
                if (CarModelFolder.IsMotorsport2(carbin))
                {
                    folder = PartObjImport.TempFolder();
                    shape = PartObjImport.Motorsport2Lod(carbin, folder, made, 1);
                }
                else
                {
                    CarbinModel model = new CarbinModel(carbin, true);
                    shape = ObjMesh.FromLod(model.Find(made), (model.Find(made).Lod.Count > 0) ? 1u : 0u);
                }
                if (shape == null || shape.TriangleCount == 0)
                {
                    return carbin;
                }
                Write(letters, shape, part);
            }
            finally
            {
                PartObjImport.DropFolder(folder);
            }
            PartObjImport.Request request = new PartObjImport.Request();
            request.Section = request.Basis = request.Target = made;
            request.Merge = true;
            request.Mesh = mesh;
            request.Map = new Dictionary<string, string>();
            request.Map[material] = material;
            return PartObjImport.Run(carbin, request, new List<string>()) ?? carbin;
        }

        // 5 x 7 letters, a row per string, top first.
        private static readonly Dictionary<char, string[]> Font = new Dictionary<char, string[]>
        {
            { 'I', new string[] { "#####", "..#..", "..#..", "..#..", "..#..", "..#..", "#####" } },
            { 'M', new string[] { "#...#", "##.##", "#.#.#", "#.#.#", "#...#", "#...#", "#...#" } },
            { 'P', new string[] { "####.", "#...#", "#...#", "####.", "#....", "#....", "#...." } },
            { 'O', new string[] { ".###.", "#...#", "#...#", "#...#", "#...#", "#...#", ".###." } },
            { 'R', new string[] { "####.", "#...#", "#...#", "####.", "#.#..", "#..#.", "#...#" } },
            { 'T', new string[] { "#####", "..#..", "..#..", "..#..", "..#..", "..#..", "..#.." } },
            { 'E', new string[] { "#####", "#....", "#....", "####.", "#....", "#....", "#####" } },
        };

        // The sign two centimetres off the part's outer side (the car looks to -Z, its left is -X): readable from in front, from behind,
        // from each side; on the hood lying on it, read from in front of the car.
        private static void Write(ObjMesh.Material into, ObjMesh shape, string part)
        {
            const string Text = "IMPORT ME";
            const float Off = 0.02f;
            Vector3 min = new Vector3(float.MaxValue), max = new Vector3(float.MinValue);
            foreach (ObjMesh.Material material in shape.Materials)
            {
                foreach (ObjMesh.Corner[] triangle in material.Triangles)
                {
                    foreach (ObjMesh.Corner corner in triangle)
                    {
                        min = Vector3.Min(min, corner.Position);
                        max = Vector3.Max(max, corner.Position);
                    }
                }
            }
            Vector3 middle = (min + max) / 2, size = max - min, right, up = Vector3.Up, out_, at;
            float wide, high;
            switch (part)
            {
                case "bumperF":
                    out_ = -Vector3.UnitZ; right = -Vector3.UnitX; at = new Vector3(middle.X, middle.Y, min.Z - Off); wide = size.X; high = size.Y;
                    break;
                case "skirtL":
                case "body":
                    out_ = -Vector3.UnitX; right = Vector3.UnitZ; at = new Vector3(min.X - Off, middle.Y, middle.Z); wide = size.Z; high = size.Y;
                    break;
                case "skirtR":
                    out_ = Vector3.UnitX; right = -Vector3.UnitZ; at = new Vector3(max.X + Off, middle.Y, middle.Z); wide = size.Z; high = size.Y;
                    break;
                case "hood":
                    out_ = Vector3.UnitY; right = -Vector3.UnitX; up = Vector3.UnitZ; at = new Vector3(middle.X, max.Y + Off, middle.Z); wide = size.X; high = size.Z;
                    break;
                default:
                    out_ = Vector3.UnitZ; right = Vector3.UnitX; at = new Vector3(middle.X, middle.Y, max.Z + Off); wide = size.X; high = size.Y;
                    break;
            }
            int columns = (Text.Length * 6) - 1;
            float dot = Math.Min(wide * 0.8f / columns, Math.Max(high * 0.7f, 0.07f) / 7);
            Vector3 corner0 = at - (right * (columns * dot / 2)) + (up * (3.5f * dot));
            for (int letter = 0; letter < Text.Length; letter++)
            {
                string[] rows;
                if (!Font.TryGetValue(Text[letter], out rows))
                {
                    continue;
                }
                for (int y = 0; y < 7; y++)
                {
                    for (int x = 0; x < 5; x++)
                    {
                        int end = x;
                        while (end < 5 && rows[y][end] == '#')
                        {
                            end++;
                        }
                        if (end == x)
                        {
                            continue;
                        }
                        Vector3 a = corner0 + (right * (((letter * 6) + x) * dot)) - (up * (y * dot)), across = right * ((end - x) * dot), down = -up * dot;
                        Quad(into, a, a + across, a + across + down, a + down, out_);
                        x = end;
                    }
                }
            }
        }

        private static void Quad(ObjMesh.Material into, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal)
        {
            Vector3[] p = { a, b, c, d };
            Vector2[] uv = { new Vector2(0.50f, 0.51f), new Vector2(0.51f, 0.51f), new Vector2(0.51f, 0.50f), new Vector2(0.50f, 0.50f) };
            ObjMesh.Corner[] corner = new ObjMesh.Corner[4];
            for (int i = 0; i < 4; i++)
            {
                corner[i] = new ObjMesh.Corner();
                corner[i].Position = p[i];
                corner[i].Uv = uv[i];
                corner[i].Normal = normal;
                corner[i].HasUv = corner[i].HasNormal = true;
            }
            bool front = Vector3.Dot(Vector3.Cross(b - a, c - a), normal) > 0;
            into.Triangles.Add(front ? new ObjMesh.Corner[] { corner[0], corner[1], corner[2] } : new ObjMesh.Corner[] { corner[0], corner[2], corner[1] });
            into.Triangles.Add(front ? new ObjMesh.Corner[] { corner[0], corner[2], corner[3] } : new ObjMesh.Corner[] { corner[0], corner[3], corner[2] });
        }

        #endregion
    }
}
