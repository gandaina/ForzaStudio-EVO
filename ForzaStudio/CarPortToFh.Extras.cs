namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Drawing.Imaging;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Text.RegularExpressions;

    // What the ports into FM4 / FM3 add to a car and the FH ones lacked (Dan 2027-01-01: "what we do for FM4 is done for FM3, FH1 and FH2"):
    //  - a make the FH game has no row for: made from the source game's (CarMake: row, name in every language, logos, titles, decal);
    //  - generic brakes, the FH game's own, for a car without (FM2) or with placeholders (FH traffic), on the car's LOD 0 atlas;
    //  - the program's digital gauge for a car without a dash, when asked;
    //  - tires: the source car's own tire models, or the program's off-road / small ones;
    //  - an FH traffic car going into the other FH: close-up models rebuilt, plates and driver out, as in the other routes.
    public sealed partial class CarPortToFh
    {
        #region Make

        private readonly Dictionary<long, long> makes = new Dictionary<long, long>();     // the source's make id -> the target's

        private static string LogoBase(SqliteDatabase db, long make)
        {
            SqliteDatabase.Result row = db.Query("SELECT * FROM List_CarMake WHERE ID = ?", make);
            string own = (row.Rows.Count > 0 && row.Columns.Contains("IconPathBase")) ? S(Val(row, "IconPathBase")) : "";
            return (own.Length > 0 || row.Rows.Count == 0) ? own : Regex.Match(S(Val(row, "IconPath")), @"L_MAN_(.+?)_Logo", RegexOptions.IgnoreCase).Groups[1].Value;
        }

        // The target's make for a source make: the same id and code, else the same logo name, else the same code when its logo name is not
        // another make's (FH1: 22 Lancia and 55 Land Rover are both "LAN"); null: the target lacks it.
        private long? TargetMake(SqliteDatabase target, long make)
        {
            string code = S(this.source.Scalar("SELECT ManufacturerCode FROM List_CarMake WHERE ID = ?", make)), logo = LogoBase(this.source, make);
            List<long> ids = target.Query("SELECT ID FROM List_CarMake").Rows.Select(r => L(r[0])).ToList();
            Func<long, bool> sameCode = id => Eq(S(target.Scalar("SELECT ManufacturerCode FROM List_CarMake WHERE ID = ?", id)), code);
            if (ids.Contains(make) && sameCode(make))
            {
                return make;
            }
            foreach (long id in ids.Where(i => logo.Length > 0 && Eq(LogoBase(target, i), logo)).Concat(ids.Where(i => sameCode(i) && this.source.Scalar("SELECT 1 FROM List_CarMake WHERE ID = ? AND ManufacturerCode = ?", i, code) == null)))
            {
                return id;
            }
            return null;
        }

        // Before the target database is read: the car's make is in it, or is made in the output.
        private void EnsureMake()
        {
            long make = L(this.source.Scalar("SELECT MakeID FROM Data_Car WHERE MediaName = ? COLLATE NOCASE", this.MediaName));
            if (this.source.Scalar("SELECT 1 FROM List_CarMake WHERE ID = ?", make) == null)
            {
                return;
            }
            using (SqliteDatabase target = SqliteDatabase.FromBytes(File.ReadAllBytes(this.Read(Db(this.TargetRoot)))))
            {
                long? have = this.TargetMake(target, make);
                if (have.HasValue)
                {
                    this.makes[make] = have.Value;
                    return;
                }
                if (this.Chosen != null && this.Chosen.MakeId.HasValue)
                {
                    return;     // the car goes under another make
                }
                this.makes[make] = this.NewMake(target, make);
            }
        }

        private long NewMake(SqliteDatabase target, long make)
        {
            SqliteDatabase.Result row = this.source.Query("SELECT * FROM List_CarMake WHERE ID = ?", make);
            CarMakeSpec spec = new CarMakeSpec { FromGame = true, CountryId = L(Val(row, "CountryID")), Base = Regex.Replace(LogoBase(this.source, make), "[^A-Za-z0-9]", "") };
            spec.Id = target.Scalar("SELECT 1 FROM List_CarMake WHERE ID = ?", make) == null ? make : 0;
            this.MakeTexts(S(Val(row, "DisplayName")), spec.Names);
            this.MakeTexts(S(Val(row, "Profile")), spec.Profiles);
            spec.Name = spec.Names.ContainsKey("EN") ? spec.Names["EN"] : spec.Base;
            spec.Profile = spec.Profiles.ContainsKey("EN") ? spec.Profiles["EN"] : "";
            string code = S(Val(row, "ManufacturerCode")).ToUpperInvariant();
            List<string> codes = new List<string> { code, (spec.Base + "XXX").Substring(0, 3).ToUpperInvariant() };
            for (char c = '2'; c <= '9'; c++)
            {
                codes.Add((code + "XX").Substring(0, 2) + c);
            }
            spec.Code = codes.First(c => target.Scalar("SELECT 1 FROM List_CarMake WHERE upper(ManufacturerCode) = ?", c) == null);

            string temp = Path.Combine(Path.GetTempPath(), "fhport_make_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try
            {
                spec.Logo = Path.Combine(temp, "logo.png");
                string icon = S(Val(row, "IconPath"));
                XdsTexture best = null;
                foreach (string path in new string[] { icon }.Concat(CarMake.LogoFolders.Select(f => Regex.Replace(icon, @"Manufacturer_Logos[^\\/]*", f))).Distinct())
                {
                    GamePaths.GameFile file = ((this.PackRoot == null) ? null : GamePaths.Locate(this.PackRoot, path)) ?? GamePaths.Locate(this.SourceRoot, path);
                    XdsTexture texture = (file == null) ? null : new XdsTexture(GamePaths.Read(file));
                    if (texture != null && (best == null || texture.Width > best.Width))
                    {
                        best = texture;
                    }
                }
                if (best == null)
                {
                    throw new InvalidOperationException("The make " + spec.Name + " is not in " + GameName(this.targetGame) + " and its logo was not found in " + GameName(this.sourceGame) + ": choose a make in the window.");
                }
                using (Bitmap picture = best.GetLevelBitmap(0))
                {
                    picture.Save(spec.Logo, ImageFormat.Png);
                }
                this.Line("make {0} ({1}, {2}) is not in {3}: made from {4}'s", make, spec.Code, spec.Name, GameName(this.targetGame), GameName(this.sourceGame));
                string texconv = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "texconv.exe");
                return CarMake.Create(spec, this.TargetRoot, this.OutputRoot, texconv, this.Report);
            }
            finally
            {
                Directory.Delete(temp, true);
            }
        }

        // language -> text of a "_&n" value of the source's List_CarMake.str.
        private void MakeTexts(string value, Dictionary<string, string> texts)
        {
            uint n;
            if (!value.StartsWith("_&", StringComparison.Ordinal) || !uint.TryParse(value.Substring(2), NumberStyles.None, CultureInfo.InvariantCulture, out n))
            {
                return;
            }
            foreach (string root in new string[] { this.SourceRoot, this.PackRoot }.Where(r => r != null))
            {
                foreach (KeyValuePair<string, StrFile> language in this.StrFiles(new Dictionary<string, Dictionary<string, StrFile>>(), Media(root, "stringtables"), "List_CarMake", false))
                {
                    StrFile.Entry text = language.Value.Entries.FirstOrDefault(e => e.Key == (int) (n & 0xFFFF));
                    if (text != null)
                    {
                        texts[language.Key] = text.Text;
                    }
                }
            }
        }

        #endregion

        #region Car zip

        private static bool IsBrake(string name)
        {
            return name.EndsWith(".carbin", StringComparison.OrdinalIgnoreCase) && !name.StartsWith("stripped_", StringComparison.OrdinalIgnoreCase)
                && (name.IndexOf("_rotor", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("_caliper", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        // Brakes, gauge and night textures a finished FH car zip lacks. Returns whether anything changed.
        private bool CompleteCar(ForzaZip car, bool traffic)
        {
            bool changed = false;
            string prefix = this.carName.ToLowerInvariant();
            bool noBrakes = !car.Entries.Any(e => IsBrake(e.Name));
            if (noBrakes || traffic)
            {
                CarPort.HorizonBrakes(car, prefix, this.TargetRoot, this.source, this.MediaName, this.db, this.carId, (this.Chosen == null) ? null : this.Chosen.Brakes, noBrakes, this.Report);
                changed = true;
            }
            if (this.Chosen != null && this.Chosen.DigitalGauge)
            {
                if (car.Entries.Any(e => e.Name.EndsWith(".fbf", StringComparison.OrdinalIgnoreCase)))
                {
                    this.Line("digital gauge: the car has its own dash, kept");
                }
                else
                {
                    CarPort.HorizonDigitalGauge(car, prefix, this.carName, this.Report);
                    changed = true;
                }
            }
            if (changed)
            {
                Restrip(car);
            }
            return this.AddEmissive(car) || changed;
        }

        // FH's stripped_<model>.carbin of every model, again from the model as it is now.
        private static void Restrip(ForzaZip car)
        {
            foreach (ForzaZip.Entry entry in car.Entries.Where(e => e.Name.EndsWith(".carbin", StringComparison.OrdinalIgnoreCase) && !e.Name.StartsWith("stripped_", StringComparison.OrdinalIgnoreCase)).ToList())
            {
                string name = "stripped_" + entry.Name.ToLowerInvariant();
                byte[] data = CarbinModelToHorizon.StrippedBytes(car.Read(entry));
                ForzaZip.Entry old = car.Entries.FirstOrDefault(e => Eq(e.Name, name));
                if (old != null)
                {
                    car.Replace(old, data);
                }
                else
                {
                    car.Add(name, data);
                }
            }
        }

        // An FH car's zip for the other FH: as it is, or a new one when something is missing (traffic cars, a gauge asked for, no night
        // texture). null: nothing to change.
        private ForzaZip CompletedCopy(string path)
        {
            ForzaZip from = new ForzaZip(path);
            bool traffic = CarPort.HasPlaceholderCloseUp(path, this.carName);
            ForzaZip car = ForzaZip.CreateLike(from);
            foreach (ForzaZip.Entry entry in from.Entries.Where(e => !e.IsDirectory))
            {
                car.Add(entry.Name, from.Read(entry));
            }
            string prefix = this.carName.ToLowerInvariant();
            if (traffic)
            {
                ForzaZip donor = new ForzaZip(Find(Media(this.TargetRoot, "cars"), this.donorMedia + ".zip"));
                this.Line("car zip: a traffic car, its close-up files are placeholders:");
                bool cockpit = CarPort.HorizonTrafficModels(car, prefix, donor, this.donorMedia.ToLowerInvariant(), this.Report, new List<string>());
                CarPort.LiveryMasks(car, prefix, null, true, delegate(string format, object[] args) { this.Line(format, args); });
                if (cockpit)
                {
                    CarPort.HorizonCockpitCameras(car, this.db, this.carId, this.carName, this.Report);
                }
            }
            return (this.CompleteCar(car, traffic) || traffic) ? car : null;
        }

        #endregion

        #region Tires

        // media\wheels\TireA/B/C<car>.zip: the game looks them up by the car's name.
        private void PortTires()
        {
            string set = (this.Chosen == null || string.IsNullOrEmpty(this.Chosen.Tires)) ? "normal" : this.Chosen.Tires.ToLowerInvariant();
            Dictionary<string, string> sets = new Dictionary<string, string> { { "offroad", "Offroad" }, { "small", "Small" }, { "offroadbig", "OffroadBig" } };
            string wheels = Media(this.TargetRoot, "wheels");
            foreach (string kind in new string[] { "A", "B", "C" })
            {
                string name = "Tire" + kind + this.carName, path = null;
                if (sets.ContainsKey(set))
                {
                    path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Service\\" + sets[set] + "Tires\\Tire" + kind + sets[set] + ".zip");
                    if (!File.Exists(path))
                    {
                        this.Line("tires: WARNING {0} is missing, the generic tire stays", path);
                        continue;
                    }
                }
                else
                {
                    string stock = S(this.source.Scalar("SELECT w.MediaName FROM List_Wheels w JOIN Data_Car c ON c.StockWheelID = w.ID WHERE c.Id = ?", this.sourceId));
                    path = this.FindSource("wheels", "Tire" + kind + this.MediaName + ".zip") ?? (stock.Length == 0 ? null : this.FindSource("wheels", "Tire" + kind + stock + ".zip"));
                    if (path == null)
                    {
                        continue;
                    }
                }
                string own = Find(wheels, name + ".zip");
                if (own != null)
                {
                    this.Line("tires: {0}'s own {1}.zip kept", GameName(this.targetGame), name);
                    continue;
                }
                string generic = Find(wheels, "Tire" + kind + ".zip");
                ForzaZip from = new ForzaZip(path), tire = ForzaZip.CreateLike(new ForzaZip(generic));
                foreach (ForzaZip.Entry entry in from.Entries.Where(e => !e.IsDirectory))
                {
                    string lower = entry.Name.ToLowerInvariant();
                    byte[] data = from.Read(entry);
                    if (lower == "versiondata.xml" || lower == "buildnumber.txt" || lower.EndsWith("_build_report.html"))
                    {
                        continue;
                    }
                    if (!lower.EndsWith(".carbin"))
                    {
                        tire.Add(entry.Name, data);
                        continue;
                    }
                    CarbinModel model = new CarbinModel(data, true);
                    if (!model.IsHorizon)
                    {
                        double inches = D(this.db.Scalar("SELECT FrontWheelDiameterIN FROM Data_Car WHERE Id = ?", this.carId));
                        double side = D(this.db.Scalar("SELECT FrontTireWidthMM * FrontTireAspect FROM Data_Car WHERE Id = ?", this.carId)) / 100000;
                        if (set == "small" && inches > 0 && inches < 15 && side > 0)
                        {
                            double inner = WheelScale.Reference * inches / 15;
                            model.MakeTireFixed(inner, inner + side);
                            this.Line("tires: {0} at a fixed size for a {1}\" rim (the game does not draw a rim under 15\")", name, inches);
                        }
                        data = CarbinModelToHorizon.ConvertMotorsport4ToHorizon(model, null, null).ToBytes();
                    }
                    tire.Add(name + ".carbin", data);
                }
                this.SaveNew(tire, Path.Combine(wheels, name + ".zip"), generic);
                this.Line("tires: {0}.zip ({1})", name, sets.ContainsKey(set) ? "the program's " + set + " tire" : "the " + GameName(this.sourceGame) + " car's own");
            }
        }

        #endregion
    }
}
