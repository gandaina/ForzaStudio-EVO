namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;
    using System.Xml;

    // Livery masks for a car whose source has none (user 2026-12-04: "generiamo noi le livery mask, vale sia per traffic
    // car che per le auto che non lo hanno"): FH1 traffic cars (Corolla, Leaf, XC70, Explorer, Focus ZX4, Express) and FH2
    // Presents Fast & Furious' Cuda, RoadRunner, Ghibli and Charger 15 have a Masks.xml calling all six views invalid and no
    // mask file. The masks are computed from the finished main model (LiveryMaskGenerator: the paint's UV islands, one per
    // view) and written as the game's own files: LiveryMasks\front|back|top|left|right.tga and a new Masks.xml (Wing
    // invalid). A car with at least one valid view that has its file keeps its own masks untouched.
    public partial class CarPort
    {
        private void LiveryMasks(ForzaZip car, string prefix)
        {
            LiveryMasks(car, prefix, null, this.LiveryMasksOn, delegate(string format, object[] args) { this.Line(format, args); });
        }

        internal delegate void LogLine(string format, params object[] args);

        // Shared with the direct FH -> FM3 port (CarPortToFm3): mainModel = the model to make them from when the car zip's
        // prefix.carbin is not in a form the generator reads (the FH model before its FM3 conversion); null = that file.
        internal static void LiveryMasks(ForzaZip car, string prefix, CarbinModel mainModel, bool on, LogLine log)
        {
            ForzaZip.Entry xmlEntry = car.Find("LiveryMasks/Masks.xml");
            string folder = "LiveryMasks/";
            int usable = 0;
            if (xmlEntry != null)
            {
                folder = xmlEntry.Name.Substring(0, xmlEntry.Name.LastIndexOf('/') + 1);
                XmlDocument doc = new XmlDocument();
                try
                {
                    doc.LoadXml(Encoding.UTF8.GetString(car.Read(xmlEntry)).Trim('﻿', ' ', '\r', '\n', '\t', '\0'));
                    foreach (string view in LiveryMaskGenerator.Views)
                    {
                        XmlElement element = doc.DocumentElement.SelectSingleNode(view) as XmlElement;
                        bool valid = element != null && string.Equals(element.GetAttribute("valid"), "true", StringComparison.OrdinalIgnoreCase);
                        if (valid && car.Find(folder + view.ToLowerInvariant() + ".tga") != null)
                        {
                            usable++;
                        }
                    }
                }
                catch (XmlException ex)
                {
                    log("livery masks: the source's Masks.xml does not read ({0}), made from the model", ex.Message);
                }
            }
            if (usable > 0)
            {
                return;
            }
            if (!on)
            {
                log("livery masks: the source has none and making them is off for this port: the car keeps none");
                return;
            }
            ForzaZip.Entry model = car.Find(prefix + ".carbin");
            if (model == null)
            {
                log("WARNING livery masks: the source has none and the car zip has no {0}.carbin to make them from", prefix);
                return;
            }
            LiveryMaskGenerator.Result masks;
            try
            {
                // On the car's own UVs, before BrakeAtlas: when it widens the atlas it widens these masks too (WidenLiveryMasks).
                masks = LiveryMaskGenerator.Generate(mainModel ?? new CarbinModel(car.Read(model)));
            }
            catch (Exception ex)
            {
                log("WARNING livery masks: the source has none and making them failed ({0}); the livery editor stays off for this car", ex.Message);
                return;
            }
            if (!masks.AnyValid)
            {
                log("livery masks: the source has none and the model has no paint (body, body_2, body_3) to make them from");
                return;
            }
            List<string> made = new List<string>();
            for (int v = 0; v < LiveryMaskGenerator.Views.Length; v++)
            {
                string name = folder + LiveryMaskGenerator.Views[v].ToLowerInvariant() + ".tga";
                ForzaZip.Entry own = car.Find(name);
                if (!masks.Valid(v))
                {
                    if (own != null)
                    {
                        car.Remove(own);
                    }
                    continue;
                }
                byte[] tga = masks.Tga(v);
                if (own != null)
                {
                    car.Replace(own, tga);
                }
                else
                {
                    car.Add(name, tga);
                }
                made.Add(LiveryMaskGenerator.Views[v]);
            }
            if (xmlEntry != null)
            {
                car.Replace(xmlEntry, masks.Xml());
            }
            else
            {
                car.Add(folder + "Masks.xml", masks.Xml());
            }
            log("livery masks: the source has none; made from the car's paint: {0} (Wing invalid)", string.Join(", ", made.ToArray()));
            foreach (string line in masks.Log)
            {
                log("  {0}", line);
            }
        }
    }
}
