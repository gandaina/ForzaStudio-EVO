using System;
using System.Collections.Generic;
using System.IO;

namespace ForzaStudio
{
    // The program's generic digital gauge (user idea 2026-11-29, checked by hand in game on the FM2 Veilside 03): FM2 cars and FH
    // traffic cars have no real interior, so on request (CarPort.DigitalGauge, a check box of the port window) they get the
    // Bertone Mantide's dash screen. Service\DigitalGauge\DigitalGauge.zip holds the Mantide's files as FM4 has them: its
    // <car>_cockpit.carbin and its digitalgauge\ folder (dash_<car>.fbf/.bgf/.bsg and the pictures the .fbf shows).
    //  - mesh: the `digital_gauge` mesh of the Mantide cockpit's `interior` (the screen; the small strip on its steering wheel is
    //    left out) goes into this car's cockpit `interior`, moved by (this car's steering_wheel origin - the Mantide's). On the
    //    Mantide the screen sits at the wheel's x / y, 0.288 m in front of it. The user moves it to taste in the editor.
    //  - dash: copied as the editor's Copy Dash does (ArchiveEditorForm.CopyDashFromCar): the files take this car's name, the
    //    .fbf picture paths point at this car's folder, the pictures keep their names.
    // Data_Car.GaugeID is -1 on every FM4 car already: nothing to change in the database.
    public partial class CarPort
    {
        private const string GaugeMaterial = "digital_gauge";

        public static string DigitalGaugePath
        {
            get { return Path.Combine(Path.Combine(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Service"), "DigitalGauge"), "DigitalGauge.zip"); }
        }

        // The same gauge on a car in FH's form (CarPortToFh.CompleteCar): the screen converted to an FH model, the dash to FH's layout.
        internal static void HorizonDigitalGauge(ForzaZip car, string prefix, string carName, System.Text.StringBuilder report)
        {
            CarPort port = new CarPort();
            port.Report = report;
            port.MediaName = carName;
            port.traffic = true;
            port.DigitalGauge = true;
            port.gaugeForHorizon = true;
            port.AddProgramDigitalGauge(car, prefix);
        }

        // The same gauge on a finished FM3 car zip (CarPortToFm3): the screen converted to an FM3 model, the dash handed back in FM4's
        // form (digitalgauge/dash_<car>.*), which CarPortToFm3.PortDash puts where FM3 keeps it.
        internal static ForzaZip Motorsport3DigitalGauge(ForzaZip car, string prefix, string carName, System.Text.StringBuilder report)
        {
            CarPort port = new CarPort();
            port.Report = report;
            port.MediaName = carName;
            port.traffic = true;
            port.DigitalGauge = true;
            port.gaugeDash = ForzaZip.CreateLike(car);
            port.AddProgramDigitalGauge(car, prefix);
            return port.gaugeDash;
        }

        private ForzaZip gaugeDash;     // FM3: where the dash goes (not null: the car is in FM3's form)
        private bool gaugeForHorizon;

        private void AddProgramDigitalGauge(ForzaZip car, string prefix)
        {
            if (!this.DigitalGauge)
            {
                return;
            }
            if (!this.fm2Stage && !this.traffic)
            {
                this.Line("digital gauge: asked for, but only FM2 and traffic cars get it (this car keeps its own close-up models)");
                return;
            }
            string sourcePath = DigitalGaugePath;
            if (!File.Exists(sourcePath))
            {
                this.Line("WARNING digital gauge: {0} is missing, the car gets none", sourcePath);
                return;
            }
            ForzaZip from = new ForzaZip(sourcePath);
            ForzaZip.Entry gaugeCockpit = null;
            foreach (ForzaZip.Entry entry in from.Entries)
            {
                if (!entry.IsDirectory && entry.Name.IndexOf('/') < 0 && entry.Name.EndsWith("_cockpit.carbin", StringComparison.OrdinalIgnoreCase))
                {
                    gaugeCockpit = entry;
                    break;
                }
            }
            if (gaugeCockpit == null)
            {
                this.Line("WARNING digital gauge: {0} has no <car>_cockpit.carbin, the car gets none", sourcePath);
                return;
            }
            string gaugeCar = gaugeCockpit.Name.Substring(0, gaugeCockpit.Name.Length - "_cockpit.carbin".Length).ToLowerInvariant();
            ForzaZip.Entry cockpitEntry = car.Find(prefix + "_cockpit.carbin");
            if (cockpitEntry == null)
            {
                this.Line("WARNING digital gauge: the car has no {0}_cockpit.carbin, it gets none", prefix);
                return;
            }

            // mesh
            CarbinModel gauge = new CarbinModel(from.Read(gaugeCockpit));
            if (this.gaugeForHorizon)
            {
                gauge = new CarbinModel(CarbinModelToHorizon.ConvertMotorsport4ToHorizon(gauge, null, null).ToBytes());
            }
            if (this.gaugeDash != null)
            {
                gauge.ConvertMotorsport4ToMotorsport3();
            }
            CarbinModel cockpit = new CarbinModel(car.Read(cockpitEntry), this.gaugeDash != null);
            CarbinModel.Section interior = cockpit.Find("interior"), wheel = cockpit.Find("steering_wheel");
            CarbinModel.Section gaugeInterior = gauge.Find("interior"), gaugeWheel = gauge.Find("steering_wheel");
            if (interior == null || wheel == null)
            {
                this.Line("WARNING digital gauge: the car's cockpit has no {0} part, it gets none", (interior == null) ? "interior" : "steering_wheel");
                return;
            }
            if (gaugeInterior == null || gaugeWheel == null || !gaugeInterior.SubSections.Exists(delegate(CarbinModel.SubSection s) { return s.Name == GaugeMaterial; }))
            {
                this.Line("WARNING digital gauge: {0} has no interior {1} mesh or steering_wheel, the car gets none", gaugeCockpit.Name, GaugeMaterial);
                return;
            }
            if (interior.SubSections.Exists(delegate(CarbinModel.SubSection s) { return s.Name == GaugeMaterial; }))
            {
                this.Line("digital gauge: the car's cockpit interior already has a {0} mesh, nothing added", GaugeMaterial);
                return;
            }
            string temporary = "__digital_gauge";
            cockpit.ImportSection(gauge, "interior", temporary, false);
            List<string> others = new List<string>();
            foreach (CarbinModel.SubSection sub in cockpit.Find(temporary).SubSections)
            {
                if (sub.Name != GaugeMaterial && !others.Contains(sub.Name))
                {
                    others.Add(sub.Name);
                }
            }
            foreach (string name in others)
            {
                cockpit.RemoveSubSections(temporary, name);
            }
            CarbinModel.Section screen = cockpit.Find(temporary);
            for (int c = 0; c < 3; c++)
            {
                screen.Bounds[c] += wheel.Bounds[c] - gaugeWheel.Bounds[c];
            }
            cockpit.MergeSection(temporary, "interior");
            byte[] withScreen = cockpit.ToBytes();
            car.Replace(cockpitEntry, (this.gaugeDash != null) ? new MaterialSlots(withScreen).ToBytes() : withScreen);

            // dash
            string sourcePrefix = "digitalgauge/dash_" + gaugeCar, targetPrefix = "digitalgauge/dash_" + this.CarName.ToLowerInvariant();
            ForzaZip.Entry fbfEntry = from.Find(sourcePrefix + ".fbf"), bgfEntry = from.Find(sourcePrefix + ".bgf"), bsgEntry = from.Find(sourcePrefix + ".bsg");
            if (fbfEntry == null || bgfEntry == null || bsgEntry == null)
            {
                this.Line("WARNING digital gauge: {0} lacks {1}.fbf/.bgf/.bsg: the screen is in the cockpit but shows no dash", sourcePath, sourcePrefix);
                return;
            }
            ForzaZip into = this.gaugeDash ?? car;
            bool replaced = into.Find(targetPrefix + ".fbf") != null;
            AnarkFbf fbf = AnarkFbf.Read(from.Read(fbfEntry));
            List<string> images = new List<string>();
            foreach (AnarkFbf.Record record in fbf.Records)
            {
                if (record.Type != AnarkFbf.RecordType.Image || record.Path == null)
                {
                    continue;
                }
                string path = record.Path.Replace('/', '\\');
                int at = path.ToUpperInvariant().IndexOf(@"\DIGITALGAUGE\", StringComparison.Ordinal);
                if (!path.StartsWith(@"GAME:\MEDIA\CARS\", StringComparison.OrdinalIgnoreCase) || at < 0)
                {
                    continue;
                }
                string image = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
                if (!images.Contains(image))
                {
                    images.Add(image);
                }
                record.Path = @"GAME:\MEDIA\CARS\" + this.CarName.ToUpperInvariant() + path.Substring(at);
            }
            byte[] layout = fbf.Write();
            if (this.gaugeForHorizon)
            {
                int layers, samples;
                layout = CarPortToFh.DashToHorizon(layout, from.Read(bgfEntry), null, null, out layers, out samples);
            }
            PutEntry(into, targetPrefix + ".fbf", layout);
            PutEntry(into, targetPrefix + ".bgf", from.Read(bgfEntry));
            PutEntry(into, targetPrefix + ".bsg", from.Read(bsgEntry));
            List<string> missing = new List<string>();
            foreach (string image in images)
            {
                ForzaZip.Entry picture = from.Find("digitalgauge/" + image + ".xds");
                if (picture == null)
                {
                    missing.Add(image);
                    continue;
                }
                PutEntry(into, "digitalgauge/" + image + ".xds", from.Read(picture));
            }
            this.Line("digital gauge: the program's ({0}) screen in the cockpit interior at x {1:0.000} y {2:0.000} (steering wheel), its dash {3} as {4}.fbf/.bgf/.bsg + {5} pictures{6}; move the screen in the editor if needed",
                gaugeCar, wheel.Bounds[0], wheel.Bounds[1], replaced ? "replaces the car's" : "added", targetPrefix, images.Count - missing.Count,
                (missing.Count > 0) ? " (missing: " + string.Join(", ", missing.ToArray()) + ")" : "");
        }

        private static void PutEntry(ForzaZip zip, string name, byte[] data)
        {
            ForzaZip.Entry entry = zip.Find(name);
            if (entry != null)
            {
                zip.Replace(entry, data);
            }
            else
            {
                zip.Add(name, data);
            }
        }
    }
}
