namespace ForzaStudio
{
    using Microsoft.Xna.Framework;
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;

    // A car put together the way FM4 does it (Game view): which parts are shown, where the wheels go and how big they are.
    // Everything here was read in default.xex on 2026-12-15 (E:\DEV\fm4dev\GameView, README.md there), nothing is guessed
    // unless a comment says so:
    //   - rows: Data_Car, Data_CarBody (through List_UpgradeCarBody), the List_Upgrade* rows, List_PartsStrings;
    //   - wheel centres 824D1D00, tyre aspect 823A7DE8, scales 828ECFD0, model extents 828FB2E8, tyre letter 828ED7D0.
    // Read only: no database and no archive is ever written from here.
    internal partial class GameCar : IDisposable
    {
        // One upgrade the car can have in a slot.
        public sealed class Option
        {
            public long Id;
            public int Level;
            public bool Stock;
            public string Parts = "";        // List_PartsStrings.PartsString
            public double Front;             // the slot's number: inches, millimetres, ride height...
            public double Rear;
            public double FrontCamber;
            public double RearCamber;
            public string Name = "";         // Rims: List_Wheels.MediaName
            public string Text = "";

            public override string ToString()
            {
                return this.Text;
            }
        }

        public enum Slot
        {
            BodyKit,
            FrontBumper,
            RearBumper,
            SideSkirts,
            Hood,
            RearWing,
            RollCage,
            Weight,
            Rims,
            FrontRimSize,
            RearRimSize,
            FrontTireWidth,
            RearTireWidth,
            TireCompound,
            Suspension
        }

        public static readonly Slot[] Slots = (Slot[]) Enum.GetValues(typeof(Slot));

        // Where a wheel sits and the size it must have (the game's slot order: FL, FR, RR, RL).
        public sealed class Wheel
        {
            public string Name;              // LF, RF, RR, LR: the suffix of the caliper / rotor files
            public bool Right;
            public bool Front;
            public Vector3 Centre;           // model axes: front = -Z, right = +X
            public float Camber;             // radians around Z
            public double Width;             // metres
            public double RimDiameter;       // metres, without the lip
            public double TireDiameter;      // metres
            public double Aspect;            // the tyre's, recomputed when the rim or the width is not stock
        }

        // Combo_Colors.Sequence and Metallic of each colour: which shader settings the game adds (GameCarFiles.SetColour).
        public readonly List<KeyValuePair<int, bool>> ColorStyles = new List<KeyValuePair<int, bool>>();

        public System.Drawing.Color? FrontCaliper { get; internal set; }     // Data_Car.CaliperRGBFront / Rear
        public System.Drawing.Color? RearCaliper { get; internal set; }
        public string Media { get; internal set; }
        public float MaxSteer { get; internal set; }                 // radians: how far the front wheels turn (Data_Car.SteerMaxAngle)
        public long CarId { get; internal set; }
        public string DatabaseText { get; internal set; }            // which databases the rows come from
        public readonly Dictionary<Slot, List<Option>> Options = new Dictionary<Slot, List<Option>>();
        public readonly Dictionary<Slot, Option> Chosen = new Dictionary<Slot, Option>();

        // The car's factory colours in the game's order (Combo_Colors.Sequence).
        public readonly List<KeyValuePair<string, System.Drawing.Color>> Colors = new List<KeyValuePair<string, System.Drawing.Color>>();

        internal SqliteDatabase db;
        internal Dictionary<string, double> car;
        internal Dictionary<string, double> body;
        internal double[] trackOffsets = new double[4];
        internal readonly HashSet<string> kitNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        internal GameCar()
        {
        }

        public virtual void Dispose()
        {
            if (this.db != null)
            {
                this.db.Dispose();
                this.db = null;
            }
        }

        // FM4 is this class; each other game has a subclass of its own with what its database and its default.xex do differently.
        private static GameCar Create(ForzaGame kind)
        {
            switch (kind)
            {
                case ForzaGame.Motorsport2:
                    return new GameCarFm2();
                case ForzaGame.Motorsport3:
                    return new GameCarFm3();
                case ForzaGame.Horizon1:
                    return new GameCarFh1();
                case ForzaGame.Horizon2:
                    return new GameCarFh2();
                default:
                    return new GameCar();
            }
        }

        // The car's rows in 'game' (gamedb.slt) with the merges applied in order, or null when the car is in none of them.
        public static GameCar Load(ForzaGame kind, byte[] game, List<byte[]> merges, string media, string databaseText)
        {
            GameCar result = Create(kind);
            result.db = SqliteDatabase.FromBytes((merges.Count == 0) ? game : ModCarDb.Apply(game, merges));
            try
            {
                object id = result.db.Scalar("SELECT Id FROM Data_Car WHERE MediaName = ? COLLATE NOCASE", media);
                if (id == null || id is DBNull)
                {
                    result.Dispose();
                    return null;
                }
                result.Media = media;
                result.CarId = Convert.ToInt64(id, CultureInfo.InvariantCulture);
                result.DatabaseText = databaseText;
                result.ReadCar();
                ArchiveEditorForm.FactoryColors(result.db, media, result.Colors);
                result.ReadColorStyles();
                return result;
            }
            catch
            {
                result.Dispose();
                throw;
            }
        }

        // Cheap test before a full Load: the merge has the car's own row (ownRow), or rows of its upgrades (a body kit pack adds
        // List_UpgradeCarBody... to a car the game has). carId 0 = not known.
        public static bool MergeHasCar(byte[] merge, string media, long carId, out bool ownRow)
        {
            ownRow = false;
            try
            {
                using (SqliteDatabase patch = SqliteDatabase.FromBytes(merge))
                {
                    Dictionary<string, List<string>> tables = DbIds.Schema(patch);
                    foreach (KeyValuePair<string, List<string>> table in tables)
                    {
                        if (string.Equals(table.Key, "Data_Car", StringComparison.OrdinalIgnoreCase))
                        {
                            ownRow = patch.Scalar("SELECT Id FROM Data_Car WHERE MediaName = ? COLLATE NOCASE", media) != null;
                        }
                    }
                    if (ownRow || carId == 0)
                    {
                        return ownRow;
                    }
                    foreach (KeyValuePair<string, List<string>> table in tables)
                    {
                        if (table.Value.Exists(delegate(string column) { return string.Equals(column, "Ordinal", StringComparison.OrdinalIgnoreCase); })
                            && patch.Scalar("SELECT Ordinal FROM " + SqliteDatabase.Quote(table.Key) + " WHERE Ordinal = ? LIMIT 1", carId) != null)
                        {
                            return true;
                        }
                    }
                }
            }
            catch (Exception)
            {
                // Not a database we can read: nothing for this car.
            }
            return false;
        }

        internal virtual void ReadColorStyles()
        {
            if (this.Colors.Count == 0)
            {
                return;
            }
            foreach (object[] row in this.db.Query("SELECT Sequence, Metallic FROM Combo_Colors WHERE Ordinal = (SELECT Id FROM Data_Car WHERE MediaName = ? COLLATE NOCASE) AND RGB IS NOT NULL ORDER BY Sequence", this.Media).Rows)
            {
                this.ColorStyles.Add(new KeyValuePair<int, bool>((int) Number(row[0]), Number(row[1]) != 0));
            }
        }

        internal virtual void ReadCar()
        {
            this.car = this.Numbers("SELECT * FROM Data_Car WHERE Id = ?", this.CarId);
            double steer = Get(this.car, "SteerMaxAngle");
            this.FrontCaliper = this.car.ContainsKey("CaliperRGBFront") ? GameColor.ToColor((long) Get(this.car, "CaliperRGBFront")) : (System.Drawing.Color?) null;
            this.RearCaliper = this.car.ContainsKey("CaliperRGBRear") ? GameColor.ToColor((long) Get(this.car, "CaliperRGBRear")) : (System.Drawing.Color?) null;
            this.MaxSteer = MathHelper.ToRadians((steer > 1 && steer < 80) ? (float) steer : 36f);
            foreach (object[] row in this.db.Query("SELECT PartsString FROM List_PartsStrings").Rows)
            {
                foreach (string name in Names(row[0] as string))
                {
                    if (!name.StartsWith("-"))
                    {
                        this.kitNames.Add(name);
                    }
                }
            }
            if (this.HasTable("CarTrackOffsets"))
            {
                Dictionary<string, double> offsets = this.Numbers("SELECT * FROM CarTrackOffsets WHERE Id = ?", this.CarId);
                this.trackOffsets = new double[] { Get(offsets, "FrontOffset"), Get(offsets, "RearOffset"), Get(offsets, "UpgradeFrontOffset"), Get(offsets, "UpgradeRearOffset") };
            }

            List<Option> kits = new List<Option>();
            foreach (object[] row in this.db.Query("SELECT CarBodyID, Level, IsStock FROM List_UpgradeCarBody WHERE Ordinal = ? ORDER BY IsStock DESC, Level", this.CarId).Rows)
            {
                kits.Add(Make(row, "body " + Text(row[0])));
            }
            this.Options[Slot.BodyKit] = kits;
            this.Set(Slot.RearWing, this.Parts("List_UpgradeRearWing", "Ordinal", this.CarId));

            // Every rim of the game, the car's own first; the id of the stock one decides the Upgrade*Offset columns.
            List<Option> rims = new List<Option>();
            long stockRim = (long) Get(this.car, "StockWheelID");
            foreach (object[] row in this.db.Query("SELECT ID, 0, CASE WHEN ID = ? THEN 1 ELSE 0 END, MediaName FROM List_Wheels ORDER BY 3 DESC, MediaName COLLATE NOCASE", stockRim).Rows)
            {
                Option rim = Make(row, row[3] as string);
                rim.Name = (row[3] as string) ?? "";
                if (!rim.Stock)
                {
                    rim.Text = rim.Name;
                }
                rims.Add(rim);
            }
            this.Set(Slot.Rims, rims);
            this.Set(Slot.FrontRimSize, this.Values("List_UpgradeRimSizeFront", "FrontWheelDiameter", "Ordinal", this.CarId, "\""));
            this.Set(Slot.RearRimSize, this.Values("List_UpgradeRimSizeRear", "RearWheelDiameter", "Ordinal", this.CarId, "\""));

            List<Option> compounds = new List<Option>();
            foreach (object[] row in this.db.Query("SELECT u.Id, u.Level, u.IsStock, c.DisplayName FROM List_UpgradeTireCompound u LEFT JOIN List_TireCompound c ON c.TireCompoundID = u.TireCompoundID WHERE u.Ordinal = ? ORDER BY u.IsStock DESC, u.Level", this.CarId).Rows)
            {
                Option compound = Make(row, (row[3] as string) ?? "");
                compound.Text += "  (Tire" + char.ToUpperInvariant(TireLetter(compound.Level)) + ")";
                compounds.Add(compound);
            }
            this.Set(Slot.TireCompound, compounds);

            List<Option> suspensions = new List<Option>();
            foreach (object[] row in this.db.Query("SELECT u.Id, u.Level, u.IsStock, f.DefRideHeight, r.DefRideHeight, f.StaticCamber, r.StaticCamber FROM List_UpgradeSpringDamper u"
                + " LEFT JOIN List_SpringDamperPhysics f ON f.SpringDamperPhysicsID = u.FrontSpringDamperPhysicsID"
                + " LEFT JOIN List_SpringDamperPhysics r ON r.SpringDamperPhysicsID = u.RearSpringDamperPhysicsID WHERE u.Ordinal = ? ORDER BY u.IsStock DESC, u.Level", this.CarId).Rows)
            {
                if (row[3] == null || row[3] is DBNull || row[4] == null || row[4] is DBNull)
                {
                    continue;
                }
                Option suspension = Make(row, string.Format(CultureInfo.InvariantCulture, "ride height {0:0} / {1:0} mm", Number(row[3]) * 1000, Number(row[4]) * 1000));
                suspension.Front = Number(row[3]);
                suspension.Rear = Number(row[4]);
                suspension.FrontCamber = Number(row[5]);
                suspension.RearCamber = Number(row[6]);
                suspensions.Add(suspension);
            }
            this.Set(Slot.Suspension, suspensions);
            this.Choose(Slot.BodyKit, kits.Count > 0 ? kits[0] : null);
        }

        // Puts an option in its slot. A body kit brings its own bumpers, skirts, hood, tyre widths and tracks.
        public virtual void Choose(Slot slot, Option option)
        {
            this.Chosen[slot] = option;
            if (slot != Slot.BodyKit)
            {
                return;
            }
            long id = (option != null) ? option.Id : this.CarId * 1000;
            this.body = this.Numbers("SELECT * FROM Data_CarBody WHERE Id = ?", id);
            this.Set(Slot.FrontBumper, this.Parts("List_UpgradeCarBodyFrontBumper", "CarBodyID", id));
            this.Set(Slot.RearBumper, this.Parts("List_UpgradeCarBodyRearBumper", "CarBodyID", id));
            this.Set(Slot.SideSkirts, this.Parts("List_UpgradeCarBodySideSkirt", "CarBodyID", id));
            this.Set(Slot.Hood, this.Parts("List_UpgradeCarBodyHood", "CarBodyID", id));
            this.Set(Slot.RollCage, this.Parts("List_UpgradeCarBodyChassisStiffness", "CarBodyId", id));
            this.Set(Slot.Weight, this.Parts("List_UpgradeCarBodyWeight", "CarBodyId", id));
            this.Set(Slot.FrontTireWidth, this.Values("List_UpgradeCarBodyTireWidthFront", "FrontTireWidth", "CarBodyId", id, " mm"));
            this.Set(Slot.RearTireWidth, this.Values("List_UpgradeCarBodyTireWidthRear", "RearTireWidth", "CarBodyId", id, " mm"));
        }

        // The model's parts the game shows: a name of List_PartsStrings only when a fitted upgrade lists it, every other part
        // always ("body"), unless a fitted upgrade hides it with "-name".
        public virtual bool Shows(string section)
        {
            bool shown = !this.kitNames.Contains(section);
            foreach (Option option in this.Chosen.Values)
            {
                if (option == null)
                {
                    continue;
                }
                foreach (string name in Names(option.Parts))
                {
                    if (string.Equals(name, section, StringComparison.OrdinalIgnoreCase))
                    {
                        shown = true;
                    }
                    else if (name.Length > 1 && name[0] == '-' && string.Equals(name.Substring(1), section, StringComparison.OrdinalIgnoreCase))
                    {
                        return false;
                    }
                }
            }
            return shown;
        }

        // Parts of which the file has two states and the game shows the other one (sections: every name of the file).
        // headlightLup / headlightLdown and the glass over them: pop-up lamps both raised and lowered in one file. The lowered ones are
        // drawn: assumed, not read in the xex.
        public virtual bool IsOtherState(string section, HashSet<string> sections)
        {
            return section.EndsWith("up", StringComparison.OrdinalIgnoreCase) && sections.Contains(section.Substring(0, section.Length - 2) + "down");
        }

        // The exhausts one model file shows: they follow the rear bumper (82906630). With bumperR<x> fitted: exhaustL<x>, else
        // exhaustLa, else exhaustL; the same for R; when the file has neither side, exhaust<x>, else exhausta, else exhaust. Any
        // other rear bumper (race) hides them all. Null when the file has no bumperR* on show: every exhaust stays.
        public virtual HashSet<string> Exhausts(ICollection<string> sections)
        {
            string bumper = null;
            foreach (string section in sections)
            {
                if (section.StartsWith("bumperR", StringComparison.OrdinalIgnoreCase) && this.Shows(section))
                {
                    bumper = section.Substring(7);
                    break;
                }
            }
            if (bumper == null)
            {
                return null;
            }
            HashSet<string> shown = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (bumper.Length == 1)
            {
                bool left = FirstOf(sections, shown, "exhaustL", bumper);
                bool right = FirstOf(sections, shown, "exhaustR", bumper);
                if (!left && !right)
                {
                    FirstOf(sections, shown, "exhaust", bumper);
                }
            }
            return shown;
        }

        internal static bool FirstOf(ICollection<string> sections, HashSet<string> shown, string name, string bumper)
        {
            foreach (string wanted in new string[] { name + bumper, name + "a", name })
            {
                foreach (string section in sections)
                {
                    if (string.Equals(section, wanted, StringComparison.OrdinalIgnoreCase))
                    {
                        shown.Add(section);
                        return true;
                    }
                }
            }
            return false;
        }

        // True for the names an upgrade can switch (bumperFa, winga...).
        public virtual bool IsKitPart(string section)
        {
            return this.kitNames.Contains(section);
        }

        public string RimMedia
        {
            get
            {
                Option rim = this.Pick(Slot.Rims);
                return (rim != null) ? rim.Name : this.Media;
            }
        }

        // TireA / TireB / TireC by the compound's upgrade level (828ED7D0).
        public char TireModel
        {
            get
            {
                Option compound = this.Pick(Slot.TireCompound);
                return TireLetter((compound != null) ? compound.Level : 0);
            }
        }

        public static char TireLetter(int level)
        {
            return (level < 2) ? 'a' : (level == 2) ? 'b' : 'c';
        }

        public virtual Wheel[] Wheels()
        {
            double lengthMm = 0.001, inch = 0.0254;
            bool ownRim = this.Pick(Slot.Rims) == null || this.Pick(Slot.Rims).Stock;
            Wheel[] wheels = new Wheel[4];
            for (int side = 0; side < 2; side++)
            {
                bool front = side == 0;
                string word = front ? "Front" : "Rear";
                double stockWidth = Get(this.car, word + "TireWidthMM"), stockAspect = Get(this.car, word + "TireAspect"), stockRim = Get(this.car, word + "WheelDiameterIN");
                Option widthOption = this.Pick(front ? Slot.FrontTireWidth : Slot.RearTireWidth), rimOption = this.Pick(front ? Slot.FrontRimSize : Slot.RearRimSize);
                double width = (widthOption != null && widthOption.Front > 0) ? widthOption.Front : stockWidth;
                double rim = (rimOption != null && rimOption.Front > 0) ? rimOption.Front : stockRim;
                // The outer diameter stays the stock one: the side wall takes the difference (823A7DE8).
                double diameter = (stockWidth * lengthMm * stockAspect * 0.01 * 2) + (stockRim * inch);
                double aspect = (width > 0) ? ((diameter - (rim * inch)) * 0.5) / (width * lengthMm) * 100 : 0;

                Option suspension = this.Pick(Slot.Suspension);
                double ride = (suspension != null) ? (front ? suspension.Front : suspension.Rear) : Get(this.body, "Model" + word + "StockRideHeight");
                double camber = (suspension != null) ? (front ? suspension.FrontCamber : suspension.RearCamber) * Math.PI / 180 : 0;
                double norm = 0;
                if (!ownRim)
                {
                    norm = ((this.NormOffset((long) Get(this.car, "StockWheelID")) * stockWidth) - (this.NormOffset(this.Pick(Slot.Rims).Id) * width)) * lengthMm * 0.5;
                }
                double outwards = this.trackOffsets[front ? 0 : 1] + (ownRim ? 0 : this.trackOffsets[front ? 2 : 3]) - norm;
                double x = (Get(this.body, "Model" + word + "TrackOuter") * 0.5) - (width * lengthMm * 0.5) + outwards;
                double y = (diameter * 0.5) - ride + Get(this.body, "BottomCenterWheelbasePosy");
                double z = Get(this.body, "BottomCenterWheelbasePosZ") + (Get(this.body, "ModelWheelbase") * (front ? -0.5 : 0.5));
                for (int right = 0; right < 2; right++)
                {
                    Wheel wheel = new Wheel();
                    wheel.Right = right == 1;
                    wheel.Front = front;
                    wheel.Name = (wheel.Right ? "R" : "L") + (front ? "F" : "R");
                    wheel.Centre = new Vector3((float) (Get(this.body, "BottomCenterWheelbasePosx") + (wheel.Right ? x : -x)), (float) y, (float) z);
                    wheel.Camber = (float) (wheel.Right ? -camber : camber);
                    wheel.Width = width * lengthMm;
                    wheel.RimDiameter = rim * inch;
                    wheel.TireDiameter = diameter;
                    wheel.Aspect = aspect;
                    wheels[front ? right : 3 - right] = wheel;
                }
            }
            return wheels;
        }

        internal virtual double NormOffset(long rim)
        {
            if (!this.HasTable("WheelNormOffsets"))
            {
                return 0;
            }
            return Number(this.db.Scalar("SELECT NormOffset FROM WheelNormOffsets WHERE Id = ?", rim));
        }

        internal virtual Option Pick(Slot slot)
        {
            Option option;
            return this.Chosen.TryGetValue(slot, out option) ? option : null;
        }

        internal virtual void Set(Slot slot, List<Option> options)
        {
            this.Options[slot] = options;
            this.Chosen[slot] = (options.Count > 0) ? options[0] : null;   // the stock one: every query puts it first
        }

        internal virtual List<Option> Parts(string table, string key, long id)
        {
            List<Option> list = new List<Option>();
            foreach (object[] row in this.db.Query("SELECT t.Id, t.Level, t.IsStock, p.PartsString FROM " + SqliteDatabase.Quote(table) + " t LEFT JOIN List_PartsStrings p ON p.Id = t.PartsStringID WHERE t."
                + SqliteDatabase.Quote(key) + " = ? ORDER BY t.IsStock DESC, t.Level, t.Id", id).Rows)
            {
                string parts = (row[3] as string) ?? "";
                Option option = Make(row, parts);
                option.Parts = parts;
                list.Add(option);
            }
            return list;
        }

        internal virtual List<Option> Values(string table, string column, string key, long id, string unit)
        {
            List<Option> list = new List<Option>();
            foreach (object[] row in this.db.Query("SELECT Id, Level, IsStock, " + SqliteDatabase.Quote(column) + " FROM " + SqliteDatabase.Quote(table) + " WHERE "
                + SqliteDatabase.Quote(key) + " = ? ORDER BY IsStock DESC, Level, Id", id).Rows)
            {
                Option option = Make(row, Number(row[3]).ToString("0.#", CultureInfo.InvariantCulture) + unit);
                option.Front = Number(row[3]);
                list.Add(option);
            }
            return list;
        }

        // Columns 0-2 of every upgrade query: id, level, stock.
        internal static Option Make(object[] row, string detail)
        {
            Option option = new Option();
            option.Id = (long) Number(row[0]);
            option.Level = (int) Number(row[1]);
            option.Stock = Number(row[2]) != 0;
            option.Text = (option.Stock ? "Stock" : "Level " + option.Level.ToString(CultureInfo.InvariantCulture)) + (string.IsNullOrEmpty(detail) ? "" : ": " + detail);
            return option;
        }

        internal static IEnumerable<string> Names(string parts)
        {
            foreach (string name in (parts ?? "").Split(','))
            {
                if (name.Trim().Length > 0)
                {
                    yield return name.Trim();
                }
            }
        }

        internal virtual bool HasTable(string name)
        {
            return this.db.Scalar("SELECT name FROM sqlite_master WHERE type = 'table' AND name = ?", name) != null;
        }

        internal virtual Dictionary<string, double> Numbers(string sql, params object[] args)
        {
            Dictionary<string, double> values = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            SqliteDatabase.Result result = this.db.Query(sql, args);
            if (result.Rows.Count > 0)
            {
                for (int i = 0; i < result.Columns.Length; i++)
                {
                    values[result.Columns[i]] = Number(result.Rows[0][i]);
                }
            }
            return values;
        }

        internal static double Get(Dictionary<string, double> values, string name)
        {
            double value;
            return (values != null && values.TryGetValue(name, out value)) ? value : 0;
        }

        internal static double Number(object value)
        {
            if (value == null || value is DBNull)
            {
                return 0;
            }
            if (value is string)
            {
                double parsed;
                return double.TryParse((string) value, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed) ? parsed : 0;
            }
            return Convert.ToDouble(value, CultureInfo.InvariantCulture);
        }

        internal static string Text(object value)
        {
            return Convert.ToString(value, CultureInfo.InvariantCulture);
        }
    }
}
