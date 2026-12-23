using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;

namespace ForzaStudio
{
    // What the rim shop of each game wants (RimPack): where the pictures are, their size, look and format, and how the package is
    // laid out. All five games list every List_Wheels row with a price and a maker. Measured 2026-12-16 on every file of the games:
    // E:\DEV\fm4dev\RimPack\study\{fm2,fm3,fh}\REPORT.md.
    //
    //         shop icon                                    maker logos              colours        layer                     merge
    //   FM2   256x128 DXT1, on a grey studio, at an angle  256x128 DXT5             sRGB           DLC<o>_pri_999 DEFLATE    <o>0000
    //   FM3   220x184, on white                            220x184, 132x68          sRGB           <o, hex>_pri_65           <o>005
    //   FM4   220x124, transparent                         220x123, 132x68          console curve  <o>_pri_999               <o>000
    //   FH1   269x152, on a white to grey tile             269x152, 132x68          console curve  <o>_pri_999               <o>000
    //   FH2   123x123, transparent                         123x123, 132x68          console curve  <o>_pri_999               <o>000
    internal sealed class RimShop
    {
        public readonly ForzaGame Game;
        public readonly Size Icon;
        public readonly int RimPixels;              // the rim's height in the icon
        public readonly double Angle;               // degrees the icon looks from the side
        public readonly Size[] Logos;
        public readonly float[] LogoWidths;         // the drawing's share of the logo's width
        public readonly string IconFolder;          // in the pack, lower case
        public readonly string[] LogoFolders;
        private readonly ForzaZip textures;
        private byte[] tile;                        // FH1: the icon's background

        public RimShop(ForzaGame game, ForzaZip textures)
        {
            this.Game = game;
            this.textures = textures;
            this.IconFolder = "media/ui/textures/ui4/upgrades/tires_rims/licensed_rims/";
            this.LogoFolders = new string[] { "media/ui/textures/ui4/logos/car_parts_logos/", "media/ui/textures/ui4/logos/car_parts_logos_sm/" };
            this.LogoWidths = new float[] { 0.70f, 0.86f };
            Size small = new Size(132, 68);
            switch (game)
            {
                case ForzaGame.Motorsport2:
                    this.Icon = new Size(256, 128);
                    this.RimPixels = 112;
                    this.Angle = 32;
                    this.IconFolder = "media/ui/textures/c_map/c_upg_map/c_upg_partrenders/tires_rims/licensed_rims/";
                    this.LogoFolders = new string[] { "media/ui/textures/l_map/car_parts_logos_256x128/" };
                    this.Logos = new Size[] { new Size(256, 128) };
                    this.LogoWidths = new float[] { 0.87f };
                    break;
                case ForzaGame.Motorsport3:
                    this.Icon = new Size(220, 184);
                    this.RimPixels = 128;
                    this.Logos = new Size[] { new Size(220, 184), small };
                    break;
                case ForzaGame.Motorsport4:
                    this.Icon = new Size(220, 124);
                    this.RimPixels = 96;
                    this.Logos = new Size[] { new Size(220, 123), small };
                    break;
                case ForzaGame.Horizon1:
                    this.Icon = new Size(269, 152);
                    this.RimPixels = 97;
                    this.Logos = new Size[] { new Size(269, 152), small };
                    break;
                case ForzaGame.Horizon2:
                    this.Icon = new Size(123, 123);
                    this.RimPixels = 77;
                    this.Logos = new Size[] { new Size(123, 123), small };
                    break;
                default:
                    throw new NotSupportedException("Rim packs are for Forza Motorsport 2 to 4 and Forza Horizon 1 and 2.");
            }
        }

        // The rim alone from the front, its edge on the picture's: the flat rim of the turning wheel (RimPictures).
        public RimShop Front(Size size)
        {
            return new RimShop(this, size);
        }

        private RimShop(RimShop of, Size size)
        {
            this.Game = of.Game;
            this.Icon = size;
            this.RimPixels = size.Height;
        }

        private bool Plain
        {
            get { return this.Game == ForzaGame.Motorsport2 || this.Game == ForzaGame.Motorsport3; }
        }

        #region Names in the database

        // List_Wheels.IconPath and List_PartManufacturer.LogoPath: the file's name, in FM2 its whole path.
        public string IconValue(string media)
        {
            return (this.Game == ForzaGame.Motorsport2) ? @"GAME:\Media\UI\Textures\C_Map\C_UPG_Map\C_UPG_PartRenders\Tires_Rims\Licensed_Rims\" + media + ".tga" : media;
        }

        public string LogoValue(string logo)
        {
            return (this.Game == ForzaGame.Motorsport2) ? @"GAME:\Media\UI\Textures\L_Map\Car_Parts_Logos_256x128\" + logo + ".tga" : logo;
        }

        public string LogoName(string value)
        {
            return (this.Game == ForzaGame.Motorsport2 && !string.IsNullOrEmpty(value)) ? Path.GetFileNameWithoutExtension(value.Substring(value.LastIndexOf('\\') + 1)) : value;
        }

        // The file's name in a value that is a name or a path.
        public static string FileName(string value)
        {
            return (value.IndexOf('\\') < 0) ? value : Path.GetFileNameWithoutExtension(value.Substring(value.LastIndexOf('\\') + 1));
        }

        public string LogoFile(int size, string logo)
        {
            return this.LogoFolders[size] + logo.ToLowerInvariant() + ".xds";
        }

        // A texture of Media\UI\Textures.zip by its path in the pack ("media/ui/textures/...") or in the database ("GAME:\...tga").
        public ForzaZip.Entry Find(string path)
        {
            if (this.textures == null || string.IsNullOrEmpty(path))
            {
                return null;
            }
            string name = path.Replace('\\', '/');
            int at = name.IndexOf("ui/textures/", StringComparison.OrdinalIgnoreCase);
            return this.textures.Find(((at >= 0) ? name.Substring(at + 12) : name).Replace(".tga", ".xds").Replace(".TGA", ".xds"));
        }

        public byte[] Read(ForzaZip.Entry entry)
        {
            return this.textures.Read(entry);
        }

        #endregion

        #region Pictures

        // The icon from the rim cut out (BGRA rows, straight alpha, Icon's size): the game's background, the game's format.
        public byte[] MakeIcon(byte[] rim)
        {
            int w = this.Icon.Width, h = this.Icon.Height;
            byte[] back = this.Background(w, h), pixels = new byte[rim.Length];
            if (back == null)
            {
                pixels = rim;
            }
            else
            {
                for (int i = 0; i < rim.Length; i += 4)
                {
                    int a = rim[i + 3];
                    for (int c = 0; c < 3; c++)
                    {
                        pixels[i + c] = (byte) (((rim[i + c] * a) + (back[i + c] * (255 - a))) / 255);
                    }
                    pixels[i + 3] = Math.Max(back[i + 3], rim[i + 3]);
                }
            }
            return this.Encode(pixels, w, h, DxtFormat.Dxt1);
        }

        private byte[] Background(int w, int h)
        {
            if (this.Game == ForzaGame.Motorsport4 || this.Game == ForzaGame.Horizon2)
            {
                return null;
            }
            if (this.Game == ForzaGame.Horizon1)
            {
                this.tile = this.tile ?? this.HorizonTile(w, h);
                return this.tile;
            }
            byte[] back = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    double light = 1;
                    if (this.Game == ForzaGame.Motorsport2)
                    {
                        // a grey studio: a bright wall, the floor from below the middle, the rim's shadow on it
                        double dx = (x - (w * 0.5)) / (w * 0.5), dy = (y - (h * 0.5)) / (h * 0.5);
                        light = 0.96 - (0.22 * dx * dx) - (0.07 * Math.Abs(dy));
                        light -= 0.30 * Smooth((dy - 0.1) / 0.5);
                        double sx = (x - (w * 0.55)) / (w * 0.30), sy = (y - (h * 0.90)) / (h * 0.16);
                        light -= 0.28 * Smooth(1.25 - Math.Sqrt((sx * sx) + (sy * sy)));
                    }
                    int at = ((y * w) + x) * 4;
                    back[at] = back[at + 1] = back[at + 2] = (byte) Math.Max(0, Math.Min(255, light * 255));
                    back[at + 3] = 255;
                }
            }
            return back;
        }

        private static double Smooth(double t)
        {
            t = Math.Max(0, Math.Min(1, t));
            return t * t * (3 - (2 * t));
        }

        // FH1's tile, from one of the game's own icons: the rim in its middle painted over with the colour of its row at the side.
        private byte[] HorizonTile(int w, int h)
        {
            ForzaZip.Entry entry = this.Find(this.IconFolder + "BBS_RK.xds");
            if (entry == null)
            {
                return null;
            }
            XdsTexture icon = new XdsTexture(this.Read(entry));
            if (icon.Width != w || icon.Height != h)
            {
                return null;
            }
            byte[] pixels = icon.DecodeLevel(0);
            for (int y = 0; y < h; y++)
            {
                for (int x = 40; x < w - 40; x++)
                {
                    Buffer.BlockCopy(pixels, ((y * w) + 20) * 4, pixels, ((y * w) + x) * 4, 4);
                }
            }
            return pixels;
        }

        public byte[] MakeLogo(Bitmap bitmap)
        {
            return this.Encode(Pixels(bitmap), bitmap.Width, bitmap.Height, DxtFormat.Dxt5);
        }

        // A DXT5 texture of a rim from BGRA rows: the game's colours, every mip (FM2: one level, as its own).
        public byte[] MakeTexture(byte[] pixels, int w, int h)
        {
            pixels = (byte[]) pixels.Clone();
            for (int i = 0; !this.Plain && i < pixels.Length; i++)
            {
                pixels[i] = ((i & 3) == 3) ? pixels[i] : CarPort.SrgbToGamma360[pixels[i]];
            }
            int levels = 1;
            for (int side = Math.Max(w, h); side > 1 && this.Game != ForzaGame.Motorsport2; side /= 2)
            {
                levels++;
            }
            byte[] file = Compress(XdsTexture.Create(w, h, DxtFormat.Dxt5, !this.Plain, levels), pixels, w, h);
            return this.Plain ? Fm3Textures.PlainHeader(file) : file;
        }

        private static byte[] Compress(XdsTexture made, byte[] pixels, int w, int h)
        {
            string png = Path.Combine(Path.GetTempPath(), "ForzaStudio_rim_" + Guid.NewGuid().ToString("N") + ".png");
            try
            {
                using (Bitmap bitmap = new Bitmap(w, h, PixelFormat.Format32bppArgb))
                {
                    BitmapData data = bitmap.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                    Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
                    bitmap.UnlockBits(data);
                    bitmap.Save(png, ImageFormat.Png);
                }
                made.ImportImage(png, Path.Combine(Path.GetDirectoryName(typeof(RimShop).Assembly.Location), "texconv.exe"));
                return made.ToBytes();
            }
            finally
            {
                File.Delete(png);
            }
        }

        public static byte[] Pixels(Bitmap bitmap)
        {
            byte[] pixels = new byte[bitmap.Width * bitmap.Height * 4];
            BitmapData data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);     // 32 bits: rows without padding
            bitmap.UnlockBits(data);
            return pixels;
        }

        // fm2: FM2's pictures are compressed, the other games' are not.
        private byte[] Encode(byte[] pixels, int w, int h, DxtFormat fm2)
        {
            if (this.Game == ForzaGame.Motorsport2)
            {
                return Fm3Textures.PlainHeader(Compress(XdsTexture.Create(w, h, fm2, false, 1), pixels, w, h));
            }
            XdsTexture xds = XdsTexture.Create(w, h, DxtFormat.A8R8G8B8, !this.Plain, 1);
            xds.WriteLevelBlocks(0, pixels);
            byte[] file = xds.ToBytes();
            if (this.Plain)
            {
                file[0x23] = 0x86;      // 8_8_8_8, as every FM3 file; Create writes the AS_16 one
            }
            return file;
        }

        #endregion

        #region The package

        public string LayerName(int offer)
        {
            switch (this.Game)
            {
                case ForzaGame.Motorsport2: return "DLC" + Text(offer) + "_pri_" + Text(ModPack.Priority) + ".zip";
                case ForzaGame.Motorsport3: return offer.ToString("X4", CultureInfo.InvariantCulture) + "_pri_65.zip";      // the only one DlcSource knows an FM3 pack by
                default: return Text(offer) + "_pri_" + Text(ModPack.Priority) + ".zip";
            }
        }

        public string MergeName(int offer)
        {
            return "media/db/patch/" + Text(offer) + ((this.Game == ForzaGame.Motorsport2) ? "0000" : (this.Game == ForzaGame.Motorsport3) ? "005" : "000") + "_merge.slt";
        }

        // How many LicenseMasks files the package has; a package without them has a .puboffer.
        public int LicenseMasks
        {
            get { return (this.Game == ForzaGame.Motorsport2) ? 2 : (this.Game == ForzaGame.Motorsport3) ? 1 : 0; }
        }

        public bool Deflate
        {
            get { return this.Game == ForzaGame.Motorsport2; }      // FM2 hangs on LZX
        }

        // FM2's maker names are plain text; the others sort them with COLLATE LOCALIZED, where a plain text is empty.
        public bool MakerStrings
        {
            get { return this.Game != ForzaGame.Motorsport2; }
        }

        public int FreeOffer(string content, string root)
        {
            switch (this.Game)
            {
                case ForzaGame.Motorsport2: return ModPack.FreeOfferFm2(content);
                case ForzaGame.Motorsport3: return ModPack.FreeOfferFm3(content, root);
                case ForzaGame.Motorsport4: return ModPack.FreeOffer(content, root);
            }
            // FH: above the official ones (2800) and the installed
            int offer = 9001;
            if (Directory.Exists(content))
            {
                foreach (string file in Directory.GetFiles(content))
                {
                    if (StfsReader.IsPackage(file))
                    {
                        foreach (string name in StfsReader.Open(file).Files())
                        {
                            int installed;
                            if (name.EndsWith(".puboffer", StringComparison.OrdinalIgnoreCase) && int.TryParse(Path.GetFileNameWithoutExtension(name), NumberStyles.None, CultureInfo.InvariantCulture, out installed))
                            {
                                offer = Math.Max(offer, installed + 1);
                            }
                        }
                    }
                }
            }
            return offer;
        }

        // The string layer's priority: above every installed one; from 50000 in FM4 and FH, FM3's own go up to 219.
        public int FirstStringPriority
        {
            get { return (this.Game == ForzaGame.Motorsport3) ? 998 : 50000; }
        }

        // FM3 loads the textures of every rim of a maker when it is opened, and never sells more than 4 of one.
        public int ManyRims
        {
            get { return (this.Game == ForzaGame.Motorsport3) ? 10 : int.MaxValue; }
        }

        private static string Text(int value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        #endregion
    }
}
