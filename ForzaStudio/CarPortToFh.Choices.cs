namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;

    // The port window's choices for a car going into FH1 / FH2 (Dan 2027-01-01: the FH windows work as the FM4 one): arcade, make,
    // price, colours and engine sound. All of them are database rows of the car itself; the sound also writes the car's own _CMT.xml.
    // Tires, digital gauge and generic brakes: CarPortToFh.Extras.cs.
    public sealed partial class CarPortToFh
    {
        public sealed class Choices
        {
            public bool Arcade;             // Data_Car.IsArcade
            public long? MakeId;            // an FH make; null = the source's
            public long? Price;             // Data_Car.BaseCost; null = the car's own
            public string SoundFrom;        // an FH car of the game folder; null = the source's sound
            public string ColoursFrom;      // an FH car; null = the source's colours
            public string NightColour;      // the gauges' light: "#RRGGBB" or an FH car whose colour it is; null = the source's
            public string Tires = "normal"; // "normal", "offroad", "small", "offroadbig" (CarPort.Tires)
            public bool DigitalGauge;       // the program's gauge for a car without a dash
            public CarPort.BrakeChoice Brakes;  // the generic brakes of a car without its own; null = by the car's data
            public Dictionary<string, object> Fixes;    // the Upgrades tab: CarPort.SwapRemoveKey + engine id, SwapAddKey + engine id (value: price)
            public Choices Copy()
            {
                return (Choices) this.MemberwiseClone();
            }

            public string RenameTo;         // the car's name in FH when FH has a car of its own name (FM sources); null = its own
        }

        public const string SwapAddKey = "fhswapadd:";      // + an FH engine's id

        public Choices Chosen;              // null: the source's everything
        public long FirstCarId;             // the first id to try (a pack's, typed in the window); 0: the first free one

        #region Source files: the staged package first, then the game folder

        private SqliteDatabase OpenSource()
        {
            if (this.PackRoot != null && DlcSource.IsFm2Raw(this.PackRoot))
            {
                return SqliteDatabase.FromBytes(File.ReadAllBytes(Db(this.PackRoot)));      // FM2: the stage holds the game's database with the package's rows
            }
            SqliteDatabase source = SqliteDatabase.FromBytes(File.ReadAllBytes(Db(this.SourceRoot)));
            if (this.PackRoot != null && File.Exists(Db(this.PackRoot)))      // the second disc's packages hold files only
            {
                DlcSource.MergeRows(source, Db(this.PackRoot));
            }
            return source;
        }

        private string FindSource(string folder, string name)
        {
            return ((this.PackRoot == null) ? null : Find(Media(this.PackRoot, folder), name)) ?? Find(Media(this.SourceRoot, folder), name);
        }

        // Thumbnails/Thumbnail_<id>.xds of the source, or null.
        private byte[] SourcePicture(string name)
        {
            foreach (string root in new string[] { this.PackRoot, this.SourceRoot })
            {
                GamePaths.GameFile file = (root == null) ? null : GamePaths.Locate(root, "game:\\Media\\UI\\Textures\\" + name.Replace('/', '\\'));
                if (file != null)
                {
                    return GamePaths.Read(file);
                }
            }
            return null;
        }

        #endregion

        private string SoundFrom
        {
            get { return (this.Chosen == null || string.IsNullOrEmpty(this.Chosen.SoundFrom)) ? null : this.Chosen.SoundFrom; }
        }

        // The chosen make, checked; null: the source's.
        private long? ChosenMake()
        {
            if (this.Chosen == null || !this.Chosen.MakeId.HasValue)
            {
                return null;
            }
            if (this.target.Scalar("SELECT 1 FROM List_CarMake WHERE ID = ?", this.Chosen.MakeId.Value) == null)
            {
                throw new InvalidOperationException("Make " + this.Chosen.MakeId.Value + " is not in " + GameName(this.targetGame) + ".");
            }
            return this.Chosen.MakeId;
        }

        // The stock engine's id in the source, when its row must be the car's own (another sound = another Data_Engine.MediaName).
        private bool NeedsOwnEngine(long engine)
        {
            return this.SoundFrom != null && this.SoundFits() == null
                && L(this.source.Scalar("SELECT EngineID FROM List_UpgradeEngine WHERE Ordinal = ? AND Level = 0", this.sourceId)) == engine;
        }

        private static readonly string EngineOfCar = "SELECT e.{0} FROM Data_Engine e JOIN List_UpgradeEngine u ON u.EngineID = e.EngineID JOIN Data_Car c ON c.Id = u.Ordinal WHERE c.MediaName = ? COLLATE NOCASE AND u.Level = 0";

        // null: the chosen car's sound can be used; else why not. The tuning names the cylinders it plays: only an engine with as many.
        private string SoundFits()
        {
            string engine = this.target.Scalar(string.Format(EngineOfCar, "MediaName"), this.SoundFrom) as string;
            string folder = Path.Combine(Media(this.TargetRoot, "audio", "cars"), "Engines");
            string tunings = Find(folder, "EngineTuning.zip");
            if (engine == null || tunings == null || !new ForzaZip(this.Read(tunings)).Entries.Any(e => Eq(Path.GetFileName(e.Name), engine + "_ET.xml")))
            {
                return this.SoundFrom + " has no engine tuning in the " + GameName(this.targetGame) + " folder";
            }
            if (this.Motorsport2Source)
            {
                return null;    // checked on the written row (ApplyChoices): FM2 numbers its cylinder types its own way
            }
            object theirs = this.target.Scalar(string.Format(EngineOfCar, "CylinderID"), this.SoundFrom), own = this.source.Scalar(string.Format(EngineOfCar, "CylinderID"), this.MediaName);
            return L(theirs) == L(own) ? null : this.SoundFrom + "'s engine has another number of cylinders";
        }

        #region Engine swaps (Upgrades tab)

        private static List<KeyValuePair<long, long>> SwapKeys(Dictionary<string, object> fixes, string key)
        {
            List<KeyValuePair<long, long>> engines = new List<KeyValuePair<long, long>>();
            foreach (KeyValuePair<string, object> fix in fixes ?? new Dictionary<string, object>())
            {
                long engine;
                if (fix.Key.StartsWith(key, StringComparison.Ordinal) && long.TryParse(fix.Key.Substring(key.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out engine))
                {
                    engines.Add(new KeyValuePair<long, long>(engine, (fix.Value is long) ? (long) fix.Value : 6800));
                }
            }
            return engines.OrderBy(e => e.Key).ToList();
        }

        // The source's swaps the user left out, in this port's copy of the source database: nothing of theirs is looked at afterwards.
        private void RemoveSwaps()
        {
            foreach (KeyValuePair<long, long> swap in SwapKeys((this.Chosen == null) ? null : this.Chosen.Fixes, CarPort.SwapRemoveKey))
            {
                int removed = this.source.Execute("DELETE FROM List_UpgradeEngine WHERE Ordinal = ? AND EngineID = ? AND Level > 0", this.sourceId, swap.Key);
                this.Line("engine swap {0}: left out (Upgrades tab){1}", swap.Key, (removed == 0) ? ", not a swap of this car" : "");
            }
        }

        // FH engines added as swaps: one List_UpgradeEngine row each at the next level, as CarPortToFm3.AddFm3Swaps writes them.
        private void AddSwaps()
        {
            SqliteDatabase.Result stock = this.db.Query("SELECT * FROM List_UpgradeEngine WHERE Ordinal = ? AND Level = 0", this.carId);
            foreach (KeyValuePair<long, long> swap in SwapKeys(this.Chosen.Fixes, SwapAddKey))
            {
                object name = this.target.Scalar("SELECT MediaName FROM Data_Engine WHERE EngineID = ?", swap.Key);
                if (stock.Rows.Count == 0 || name == null)
                {
                    this.Line("WARNING engine swap {0}: {1}", swap.Key, (name == null) ? "not an engine of " + GameName(this.targetGame) + ", not added" : "the car has no stock engine row, not added");
                    continue;
                }
                if (L(this.db.Scalar("SELECT count(*) FROM List_UpgradeEngine WHERE Ordinal = ? AND EngineID = ?", this.carId, swap.Key)) > 0)
                {
                    this.Line("engine swap {0} ({1}): the car has it already", swap.Key, name);
                    continue;
                }
                long level = L(this.db.Scalar("SELECT max(Level) FROM List_UpgradeEngine WHERE Ordinal = ?", this.carId)) + 1, id = (this.carId * 1000) + level;
                while (L(this.db.Scalar("SELECT count(*) FROM List_UpgradeEngine WHERE Id = ?", id)) > 0)
                {
                    id++;
                }
                object[] row = (object[]) stock.Rows[0].Clone();
                int engineColumn = Array.FindIndex(stock.Columns, c => Eq(c, "EngineID"));
                object[] car = this.db.Query("SELECT CurbWeight, EnginePlacementID, MakeID FROM Data_Car WHERE Id = ?", this.carId).Rows[0];
                double massDiff = Math.Round(D(this.db.Scalar("SELECT [EngineMass-kg] FROM Data_Engine WHERE EngineID = ?", swap.Key)) - D(this.db.Scalar("SELECT [EngineMass-kg] FROM Data_Engine WHERE EngineID = ?", row[engineColumn])), 3);
                double side = (L(car[1]) == 1) ? 0.3 : -0.3, curb = D(car[0]);
                for (int i = 0; i < stock.Columns.Length; i++)
                {
                    switch (stock.Columns[i].ToLowerInvariant())
                    {
                        case "id": row[i] = id; break;
                        case "level": row[i] = level; break;
                        case "engineid": row[i] = swap.Key; break;
                        case "isstock": row[i] = 0L; break;
                        case "price": row[i] = swap.Value; break;
                        case "massdiff": row[i] = massDiff; break;
                        case "weightdistdiff": row[i] = (curb > 0) ? Math.Round(massDiff * side / (curb * 100), 6) : 0.0; break;
                        case "manufacturerid": row[i] = L(car[2]); break;
                    }
                }
                this.db.Execute("INSERT INTO List_UpgradeEngine (" + string.Join(", ", stock.Columns.Select(c => Q(c)).ToArray()) + ") VALUES (" + string.Join(", ", stock.Columns.Select(c => "?").ToArray()) + ")", row);
                this.Line("engine swap {0} ({1}): added (Upgrades tab), level {2}, mass {3:+0.#;-0.#;0} kg, {4} Cr", swap.Key, name, level, massDiff, swap.Value);
            }
        }

        #endregion

        // After the car's rows are in this.db, before the database check.
        private void ApplyChoices()
        {
            if (this.Chosen == null)
            {
                return;
            }
            this.db.Execute("UPDATE Data_Car SET IsArcade = ? WHERE Id = ?", this.Chosen.Arcade ? 1L : 0L, this.carId);
            if (this.Chosen.Price.HasValue)
            {
                object before = this.db.Scalar("SELECT BaseCost FROM Data_Car WHERE Id = ?", this.carId);
                this.db.Execute("UPDATE Data_Car SET BaseCost = ? WHERE Id = ?", this.Chosen.Price.Value, this.carId);
                this.Line("price {0} Cr (the window's choice; the car's was {1})", this.Chosen.Price.Value, before);
            }
            this.ApplyColours();
            this.ApplyEngineSound();
            this.AddSwaps();
        }

        private void ApplyColours()
        {
            if (string.IsNullOrEmpty(this.Chosen.ColoursFrom))
            {
                return;
            }
            object from = this.target.Scalar("SELECT Id FROM Data_Car WHERE MediaName = ? COLLATE NOCASE", this.Chosen.ColoursFrom);
            SqliteDatabase.Result rows = (from == null) ? null : this.target.Query("SELECT Sequence, Metallic, RGB, ColorClassId FROM Combo_Colors WHERE Ordinal = ? ORDER BY Sequence", from);
            if (rows == null || rows.Rows.Count == 0)
            {
                this.Line("WARNING colours: {0} has none in {1}; the source's kept", this.Chosen.ColoursFrom, GameName(this.targetGame));
                return;
            }
            long before = L(this.db.Scalar("SELECT count(*) FROM Combo_Colors WHERE Ordinal = ?", this.carId));
            this.db.Execute("DELETE FROM Combo_Colors WHERE Ordinal = ?", this.carId);
            if (this.targetSchema.ContainsKey("Combo_Colors_Exceptions"))
            {
                // the stripes belonged to its own colours; a row the game has under this id (FH2 keeps some of cars it lacks) is emptied: a
                // package's merge cannot delete one
                this.db.Execute("DELETE FROM Combo_Colors_Exceptions WHERE Ordinal = ?", this.carId);
                foreach (object[] row in this.target.Query("SELECT ID, Ordinal, Sequence FROM Combo_Colors_Exceptions WHERE Ordinal = ?", this.carId).Rows)
                {
                    this.db.Execute("INSERT INTO Combo_Colors_Exceptions (ID, Ordinal, Sequence, HasColor2, Color2, HasStripe, ColorStripe) VALUES (?, ?, ?, 0, 0, 0, 0)", row[0], row[1], row[2]);
                }
            }
            foreach (object[] row in rows.Rows)
            {
                this.db.Execute("INSERT INTO Combo_Colors (ID, Ordinal, Sequence, Metallic, RGB, BaseTexture, DamageTexture, ColorClassId) VALUES (?, ?, ?, ?, ?, 'nodamage.tga', 'damage.tga', ?)",
                    (this.carId * 1000) + L(row[0]), this.carId, row[0], row[1], row[2], row[3]);
            }
            this.Line("colours: {0} of {1} (the window's choice) instead of the source's {2}", rows.Rows.Count, this.Chosen.ColoursFrom, before);
        }

        // The car's stock engine row takes the chosen engine's MediaName: FH finds the tuning (<MediaName>_ET.xml) by it. Only on a row no
        // other car uses.
        private void ApplyEngineSound()
        {
            if (this.SoundFrom == null)
            {
                return;
            }
            string problem = this.SoundFits();
            string media = this.target.Scalar(string.Format(EngineOfCar, "MediaName"), this.SoundFrom) as string;
            object engine = this.db.Scalar("SELECT EngineID FROM List_UpgradeEngine WHERE Ordinal = ? AND Level = 0", this.carId);
            if (problem == null && L(this.db.Scalar("SELECT CylinderID FROM Data_Engine WHERE EngineID = ?", engine)) != L(this.target.Scalar(string.Format(EngineOfCar, "CylinderID"), this.SoundFrom)))
            {
                problem = this.SoundFrom + "'s engine has another number of cylinders";
            }
            if (problem == null && L(this.db.Scalar("SELECT count(*) FROM List_UpgradeEngine WHERE EngineID = ? AND Ordinal <> ?", engine, this.carId)) > 0)
            {
                problem = "the car's engine is one other " + GameName(this.targetGame) + " cars use";
            }
            if (problem != null)
            {
                this.Chosen.SoundFrom = null;
                this.Line("WARNING engine sound: {0}; the source's sound is kept", problem);
                return;
            }
            this.db.Execute("UPDATE Data_Engine SET MediaName = ? WHERE EngineID = ?", media, engine);
            this.Line("engine sound: {0}'s ({1}_ET.xml), the window's choice", this.SoundFrom, media);
        }

        // The chosen car's model tuning under this car's name, over the source's.
        private void ApplyModelSound()
        {
            string zip = (this.SoundFrom == null) ? null : Find(Media(this.TargetRoot, "audio", "cars"), "CarModelTuning.zip");
            if (zip == null)
            {
                return;
            }
            ForzaZip tunings = new ForzaZip(this.Read(zip));
            ForzaZip.Entry from = tunings.Entries.FirstOrDefault(e => Eq(Path.GetFileName(e.Name), this.SoundFrom + "_CMT.xml"));
            if (from == null)
            {
                this.Line("sound: {0} has no _CMT.xml: the car keeps its own", this.SoundFrom);
                return;
            }
            byte[] data = tunings.Read(from);
            ForzaZip.Entry own = tunings.Entries.FirstOrDefault(e => Eq(Path.GetFileName(e.Name), this.carName + "_CMT.xml"));
            if (own == null)
            {
                tunings.Add(this.carName + "_CMT.xml", data);
            }
            else
            {
                tunings.Replace(own, data);
            }
            string output = this.Out(zip);
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            string temp = output + ".new";      // the zip being read may be this very file
            tunings.Save(temp);
            File.Delete(output);
            File.Move(temp, output);
            if (!this.changedZips.Contains(zip))
            {
                this.changedZips.Add(zip);
            }
            this.Line("sound: CarModelTuning.zip {0}_CMT.xml: {1}'s", this.carName, this.SoundFrom);
        }
    }
}
