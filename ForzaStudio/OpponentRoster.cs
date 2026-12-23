namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;

    // Add To Opponents (user 2026-12-12): a car becomes an AI opponent of career events, in all 5 games, the way the game's
    // own table and its official DLC do it (user: "si deve basare sulla tabella del gioco, come fanno i giochi per i DLC").
    // Measured 2026-12-12 (E:\DEV\fm4dev\Opponents, dlcscan / dlcrule on every installed pack):
    //   FM4  official DLC merges carry EventParticipants rows for their cars (170 rows on game events): the row takes the
    //        Priority of a car already in the event (109 same slot, 48 a free slot, 13 after) = an ALTERNATIVE car for that
    //        grid slot, never a new slot; BucketId one of the event's (169/170); ColorSequence 0; ID a free one.
    //   FH1  the VIP / Pre-Order packs' 50 rows are the game's own rows again: same Priority, BucketId, HorizonEventID and
    //        AIPlayerID (the driver) as a row of the event, LiveryLevel / TuningLevel 0.
    //   FM3  no pack carries EventParticipants (27 packs); same layout without ID / BucketId / ColorSequence.
    //   FM2  no pack carries it (13 packs); its rows have no Priority and their own driver and skill ids; Events has no
    //        TargetClass (the event's class = the class most of its cars have).
    //   FH2  EventParticipants is a placeholder (4754 rows, all car 249): the game picks the AI cars by category,
    //        Data_Car_Buckets (every car of the game has one row, CarBuckets = 40 categories).
    // So a new row is a copy of the event's row of a car of the same class (else of its first car) where only the ID (next
    // free one, DbIds), the car and its colour (0) change: an alternative car for an existing driver / slot.
    public static class OpponentRoster
    {
        public const string Table = "EventParticipants";
        public const string BucketTable = "Data_Car_Buckets";

        public sealed class EventRow
        {
            public long Id;
            public object Name;         // Events.Name (a string key)
            public long Class = -1;     // Events.TargetClass, else the class most of its cars have
            public long Drivers;
            public long Opponents;      // EventParticipants rows of the event
            public bool HasCar;         // the car already races there
        }

        // FH2: the AI cars come from the car's category, not from per event rows.
        public static bool ByBucket(GameDatabase db)
        {
            return db != null && db.HasTable(BucketTable) && db.HasTable(Table) && db.HasColumn(BucketTable, "CarId") && db.HasColumn(BucketTable, "CarBucket")
                && Convert.ToInt64(db.Sql.Scalar("SELECT count(DISTINCT Ordinal) FROM EventParticipants"), CultureInfo.InvariantCulture) <= 1;
        }

        public static bool Supported(GameDatabase db)
        {
            return db != null && db.HasTable("Data_Car") && db.HasTable(Table) && db.HasColumn(Table, "EventID") && db.HasColumn(Table, "Ordinal") && db.HasTable("Events");
        }

        public static long CarClass(GameDatabase db, long car)
        {
            object value = db.HasColumn("Data_Car", "ClassID") ? db.Sql.Scalar("SELECT ClassID FROM Data_Car WHERE Id = ?", car) : null;
            return (value is long) ? (long) value : -1;
        }

        public static List<EventRow> Events(GameDatabase db, long car)
        {
            List<EventRow> rows = new List<EventRow>();
            bool target = db.HasColumn("Events", "TargetClass");
            bool classes = db.HasColumn("Data_Car", "ClassID");
            string cls = target ? "e.TargetClass"
                : classes ? "(SELECT c.ClassID FROM EventParticipants p JOIN Data_Car c ON c.Id = p.Ordinal WHERE p.EventID = e.Id GROUP BY c.ClassID ORDER BY count(*) DESC, c.ClassID LIMIT 1)"
                : "NULL";
            string drivers = db.HasColumn("Events", "NumberOfDrivers") ? "e.NumberOfDrivers" : "0";
            SqliteDatabase.Result result = db.Sql.Query(
                "SELECT e.Id, e.Name, " + cls + ", " + drivers + ", "
                + "(SELECT count(*) FROM EventParticipants p WHERE p.EventID = e.Id), "
                + "(SELECT count(*) FROM EventParticipants p WHERE p.EventID = e.Id AND p.Ordinal = ?) "
                + "FROM Events e ORDER BY e.Id", car);
            foreach (object[] row in result.Rows)
            {
                EventRow item = new EventRow();
                item.Id = Convert.ToInt64(row[0], CultureInfo.InvariantCulture);
                item.Name = row[1];
                item.Class = (row[2] is long) ? (long) row[2] : -1;
                item.Drivers = (row[3] is long) ? (long) row[3] : 0;
                item.Opponents = Convert.ToInt64(row[4], CultureInfo.InvariantCulture);
                item.HasCar = Convert.ToInt64(row[5], CultureInfo.InvariantCulture) > 0;
                rows.Add(item);
            }
            return rows;
        }

        // One row per event, copied from the event's own rows (see the top). Events without rows (the game fills them
        // itself) and events where the car already races are skipped. Returns the rows added.
        public static int Add(GameDatabase db, long car, IList<long> events, StringBuilder report)
        {
            if (!Supported(db) || ByBucket(db))
            {
                throw new InvalidOperationException("This database has no per event opponents list (EventParticipants).");
            }
            long carClass = CarClass(db, car);
            bool classes = db.HasColumn("Data_Car", "ClassID");
            string id = db.HasColumn(Table, "ID") ? "ID" : null;
            string order = db.HasColumn(Table, "Priority") ? "p.Priority DESC, " : "";
            long nextId = (id != null) ? DbIds.Next(db.Sql, Table, id, db.Game) : 0;
            int added = 0;
            foreach (long ev in events)
            {
                if (Convert.ToInt64(db.Sql.Scalar("SELECT count(*) FROM EventParticipants WHERE EventID = ? AND Ordinal = ?", ev, car), CultureInfo.InvariantCulture) > 0)
                {
                    continue;
                }
                // a real car of the event (FM2 has wildcard rows with car 0), of the car's class first
                object template = db.Sql.Scalar(
                    "SELECT p.rowid FROM EventParticipants p LEFT JOIN Data_Car c ON c.Id = p.Ordinal WHERE p.EventID = ? "
                    + "ORDER BY (c.Id IS NOT NULL) DESC, " + (classes ? "(c.ClassID IS NOT NULL AND c.ClassID = ?) DESC, " : "(? IS NULL), ") + order + "p.rowid LIMIT 1", ev, carClass);
                if (!(template is long))
                {
                    if (report != null)
                    {
                        report.AppendFormat(CultureInfo.InvariantCulture, "event {0}: no opponents list (the game fills it itself), skipped\r\n", ev);
                    }
                    continue;
                }
                Dictionary<string, object> values = new Dictionary<string, object>();
                if (id != null)
                {
                    values[id] = nextId++;
                }
                values["Ordinal"] = car;
                foreach (string colour in new string[] { "ColorSequence", "ColorSequenceId", "LiveryLevel", "TuningLevel" })
                {
                    if (db.HasColumn(Table, colour))
                    {
                        values[colour] = 0L;    // the template's colour is its car's; FM4 rows and the FH1 packs' use 0
                    }
                }
                db.CopyRow(Table, (long) template, values, "AI opponent " + car.ToString(CultureInfo.InvariantCulture) + " in event " + ev.ToString(CultureInfo.InvariantCulture));
                added++;
                if (report != null)
                {
                    object of = db.Sql.Scalar("SELECT Ordinal FROM EventParticipants WHERE rowid = ?", template);
                    object slot = db.HasColumn(Table, "Priority") ? db.Sql.Scalar("SELECT Priority FROM EventParticipants WHERE rowid = ?", template) : null;
                    report.AppendFormat(CultureInfo.InvariantCulture, "event {0}: car {1} added beside car {2}{3}\r\n", ev, car, GameDatabase.FormatValue(of),
                        (slot != null) ? " (its slot, priority " + GameDatabase.FormatValue(slot) + ")" : "");
                }
            }
            return added;
        }

        // ---- FH2: the car's category ----

        public static long CarBucket(GameDatabase db, long car)
        {
            object value = db.Sql.Scalar("SELECT CarBucket FROM Data_Car_Buckets WHERE CarId = ? LIMIT 1", car);
            return (value is long) ? (long) value : -1;
        }

        // The category most cars of the same class and body family have (a suggestion), or -1.
        public static long SuggestBucket(GameDatabase db, long car)
        {
            string family = db.HasColumn("Data_Car", "FamilyBodyID") ? "sum(c.FamilyBodyID = (SELECT FamilyBodyID FROM Data_Car WHERE Id = ?1))" : "0";
            string cls = db.HasColumn("Data_Car", "ClassID") ? "sum(c.ClassID = (SELECT ClassID FROM Data_Car WHERE Id = ?1))" : "0";
            object value = db.Sql.Scalar(
                "SELECT b.CarBucket FROM Data_Car_Buckets b JOIN Data_Car c ON c.Id = b.CarId WHERE b.CarId <> ?1 GROUP BY b.CarBucket "
                + "ORDER BY " + family + " DESC, " + cls + " DESC, count(*) DESC LIMIT 1", car);
            return (value is long) ? (long) value : -1;
        }

        // Puts the car in a category (its row there changes, or a new row like the game's, BucketHero 0).
        public static void SetBucket(GameDatabase db, long car, long bucket)
        {
            object row = db.Sql.Scalar("SELECT rowid FROM Data_Car_Buckets WHERE CarId = ? LIMIT 1", car);
            Dictionary<string, object> values = new Dictionary<string, object>();
            values["CarBucket"] = bucket;
            if (row is long)
            {
                db.UpdateColumns(BucketTable, (long) row, values, "car " + car.ToString(CultureInfo.InvariantCulture) + " in category " + bucket.ToString(CultureInfo.InvariantCulture));
                return;
            }
            object template = db.Sql.Scalar("SELECT rowid FROM Data_Car_Buckets ORDER BY rowid LIMIT 1");
            if (!(template is long))
            {
                throw new InvalidOperationException("Data_Car_Buckets has no row to copy.");
            }
            values["CarId"] = car;
            if (db.HasColumn(BucketTable, "BucketHero"))
            {
                values["BucketHero"] = 0L;
            }
            db.CopyRow(BucketTable, (long) template, values, "car " + car.ToString(CultureInfo.InvariantCulture) + " in category " + bucket.ToString(CultureInfo.InvariantCulture));
        }
    }
}
