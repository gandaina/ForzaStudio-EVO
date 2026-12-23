namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Drawing.Drawing2D;
    using System.Drawing.Imaging;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Text;
    using System.Xml;

    // The rest of the brake atlas widening (user 2026-12-05, urgent): the livery is one for the whole car, so when BrakeAtlas
    // widens nodamage_LOD0 (512 -> 640, U x 0.8 on LOD 0 and the cockpit) the main model's LODs 1-5 and the livery masks
    // must follow, or the livery sits in two places between LOD 0 and LODs 1-5 (TOY_CorollaDX_95 in game). The livery
    // masks are made before (CarPort.LiveryMasks, on the car's own UVs) and widened here with everything else.
    public partial class CarPort
    {
        // 7. the main model's textures (nodamage*.xds / damage*.xds, paint variants too) get the same right-hand strip (empty:
        // no generic brake is drawn from them) and every part reading them the same U scale.
        private void WidenMainAtlas(ForzaZip car, string prefix, float factor, ShaderTextures table)
        {
            List<ForzaZip.Entry> textures = car.Entries.Where(e =>
            {
                string n = e.Name.ToLowerInvariant();
                return n.IndexOf('/') < 0 && n.EndsWith(".xds") && !n.EndsWith("_lod0.xds") && (n.StartsWith("nodamage") || n.StartsWith("damage")) && !n.StartsWith("damagelights");
            }).ToList();
            if (textures.Count == 0 || table == null)
            {
                this.Line("  brake atlas: no main-model nodamage / damage texture (or no shader table): LODs 1-5 left as they are");
                return;
            }
            // Every texture must take the factor exactly (width x 1.25), or none is touched.
            foreach (ForzaZip.Entry entry in textures)
            {
                XdsTexture t = new XdsTexture(car.Read(entry));
                int target = (int) Math.Round(t.Width / factor);
                if (Math.Abs(((float) t.Width / target) - factor) > 1e-4f)
                {
                    this.Line("WARNING brake atlas: {0} is {1} wide, it cannot be widened by {2:0.###}: LODs 1-5 and the livery masks left as they are (the livery will not match LOD 0)", entry.Name, t.Width, factor);
                    return;
                }
            }
            string texconv = Path.Combine(Path.GetDirectoryName(typeof(CarPort).Assembly.Location), "texconv.exe");
            string temp = Path.Combine(Path.GetTempPath(), "ForzaStudio_atlas_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            HashSet<string> files = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "nodamage.xds", "damage.xds" };
            string sizes = "";
            try
            {
                foreach (ForzaZip.Entry entry in textures)
                {
                    XdsTexture old = new XdsTexture(car.Read(entry));
                    int width = old.Width, height = old.Height, newWidth = (int) Math.Round(old.Width / factor);
                    string png = Path.Combine(temp, "main.png");
                    using (Bitmap source = old.GetLevelBitmap(0))
                    using (Bitmap atlas = new Bitmap(newWidth, height, PixelFormat.Format32bppArgb))
                    {
                        using (Graphics g = Graphics.FromImage(atlas))
                        {
                            g.CompositingMode = CompositingMode.SourceCopy;
                            g.PixelOffsetMode = PixelOffsetMode.Half;
                            g.Clear(Color.FromArgb(255, 128, 128, 128));
                            g.InterpolationMode = InterpolationMode.NearestNeighbor;
                            g.DrawImage(source, new Rectangle(0, 0, width, height), 0, 0, width, height, GraphicsUnit.Pixel);
                        }
                        atlas.Save(png, ImageFormat.Png);
                    }
                    XdsTexture made = XdsTexture.Create(newWidth, height, old.Codec, old.IsGamma, old.LevelCount);
                    made.ImportImage(png, texconv);
                    car.Replace(entry, this.AtlasBytes(made));
                    sizes = string.Format(CultureInfo.InvariantCulture, "{0}x{1} -> {2}x{1}", width, height, newWidth);
                }
            }
            finally
            {
                try
                {
                    Directory.Delete(temp, true);
                }
                catch (IOException)
                {
                }
            }
            int scaled = 0;
            foreach (ForzaZip.Entry entry in car.Entries.ToList())
            {
                string n = entry.Name.ToLowerInvariant();
                if (n.IndexOf('/') >= 0 || this.genericBrakeFiles.Contains(entry.Name) || !n.StartsWith(prefix) || !n.EndsWith(".carbin"))
                {
                    continue;
                }
                ShaderTextures.Kind kind = n.EndsWith("_lod0.carbin") ? ShaderTextures.Kind.Lod0 : n.EndsWith("_cockpit.carbin") ? ShaderTextures.Kind.Cockpit : ShaderTextures.Kind.Main;
                if (kind == ShaderTextures.Kind.Main && n != prefix + ".carbin")
                {
                    continue;
                }
                CarbinModel model = new CarbinModel(car.Read(entry), this.motorsport3Form);
                Dictionary<CarbinModel.VertexBuffer, HashSet<int>> done = new Dictionary<CarbinModel.VertexBuffer, HashSet<int>>();
                int here = 0;
                foreach (CarbinModel.Section section in model.Sections)
                {
                    if (section.Name.StartsWith("wheel", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;   // never reads the car's atlas in game (user 2026-11-30), as in step 6
                    }
                    foreach (CarbinModel.SubSection sub in section.SubSections)
                    {
                        List<ShaderTextures.Texture> reads = table.AllTextures(sub.Name, kind);
                        bool widened = reads.Any(t => files.Contains(t.File));
                        bool lod0Atlas = reads.Any(t => t.File.Equals("nodamage_LOD0.xds", StringComparison.OrdinalIgnoreCase));
                        // LOD 0 / cockpit parts on nodamage_LOD0 were scaled in step 6; one that reads the main texture is scaled here
                        if (!widened || (kind != ShaderTextures.Kind.Main && lod0Atlas))
                        {
                            continue;
                        }
                        ScaleAtlasU(section, sub, factor, done);
                        here++;
                    }
                }
                if (here > 0)
                {
                    car.Replace(entry, model.ToBytes());
                    scaled += here;
                }
            }
            this.Line("  brake atlas: {0} main-model texture(s) {1} (empty strip), {2} LOD 1-5 parts U x {3:0.###}: every LOD on the same layout", textures.Count, sizes, scaled, factor);
        }

        // 8. the livery masks (the car's own or made by CarPort.LiveryMasks) squeezed the same way: mask x' = x * factor, the
        // rectangles of Masks.xml from the new pixels (their origin the centre, as FM4's own on 1662 / 1662 views).
        private void WidenLiveryMasks(ForzaZip car, float factor)
        {
            ForzaZip.Entry xmlEntry = car.Find("LiveryMasks/Masks.xml");
            if (xmlEntry == null)
            {
                return;
            }
            string folder = xmlEntry.Name.Substring(0, xmlEntry.Name.LastIndexOf('/') + 1);
            XmlDocument doc = new XmlDocument();
            try
            {
                doc.LoadXml(Encoding.UTF8.GetString(car.Read(xmlEntry)).Trim('﻿', ' ', '\r', '\n', '\t', '\0'));
            }
            catch (XmlException ex)
            {
                this.Line("WARNING brake atlas: Masks.xml does not read ({0}): the livery masks left as they are", ex.Message);
                return;
            }
            List<string> done = new List<string>();
            foreach (string view in LiveryMaskGenerator.Views)
            {
                XmlElement element = doc.DocumentElement.SelectSingleNode(view) as XmlElement;
                if (element == null || !string.Equals(element.GetAttribute("valid"), "true", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                ForzaZip.Entry tga = car.Find(folder + view.ToLowerInvariant() + ".tga");
                if (tga == null)
                {
                    this.Line("WARNING brake atlas: livery mask {0} has no .tga: left as it is", view);
                    continue;
                }
                TgaImage image = new TgaImage(car.Read(tga));
                int w = image.Width, h = image.Height;
                byte[] src = image.Pixels;
                byte[] dst = new byte[src.Length];
                int x0 = w, x1 = -1;
                for (int y = 0; y < h; y++)
                {
                    for (int x = 0; x < w; x++)
                    {
                        int sx = (int) ((x + 0.5f) / factor);
                        if (sx >= w)
                        {
                            continue;
                        }
                        int s = ((y * w) + sx) * 4, d = ((y * w) + x) * 4;
                        Buffer.BlockCopy(src, s, dst, d, 4);
                        if ((dst[d] | dst[d + 1] | dst[d + 2]) != 0)
                        {
                            x0 = Math.Min(x0, x);
                            x1 = Math.Max(x1, x);
                        }
                    }
                }
                image.SetPixels(dst);
                car.Replace(tga, image.ToBytes());
                if (x1 >= 0)
                {
                    int half = w / 2;
                    element.SetAttribute("left", (x0 - half).ToString("0.000000", CultureInfo.InvariantCulture));
                    element.SetAttribute("right", (x1 - half).ToString("0.000000", CultureInfo.InvariantCulture));
                    element.SetAttribute("xorigin", (((x0 - half) + (x1 - half)) / 2.0).ToString("0.000000", CultureInfo.InvariantCulture));
                }
                done.Add(view);
            }
            if (done.Count == 0)
            {
                return;
            }
            XmlWriterSettings settings = new XmlWriterSettings { Indent = true, IndentChars = "\t", Encoding = new UTF8Encoding(false), NewLineChars = "\r\n" };
            using (MemoryStream stream = new MemoryStream())
            {
                using (XmlWriter writer = XmlWriter.Create(stream, settings))
                {
                    doc.Save(writer);
                }
                car.Replace(xmlEntry, stream.ToArray());
            }
            this.Line("  brake atlas: livery masks {0} squeezed to U x {1:0.###} with the atlas", string.Join(", ", done.ToArray()), factor);
        }
    }
}
