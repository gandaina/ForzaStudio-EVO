namespace ForzaStudio
{
    using Microsoft.Xna.Framework;
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using System.Threading.Tasks;
    using System.Xml;

    // The places the games show a car in, read from the player's own game, nothing of them is shipped: FM4's home screens
    // (Media\tracks\HomeSpaceNN), FM3's menu tracks (UI*), FH1's and FH2's autoshow, paint shop and workshop. A car sees its own
    // game's; FM2 has none. FM4's are described here, what the others do differently stands where it is read. Each is a small
    // track: a 360 degree photograph with its real light (4096 x 2048, LogLuv) laid on a plain model of the place, and on it the
    // ground, plants and objects as models of their own. The .pvs says what stands where and with which textures, bin.zip has the
    // models (.rmb.bin), textures (.bix, CAFF) and shaders. Formats: E:\DEV\fm4dev\Tracks (FORMATO_TRACK_FM4.md, TrackViewer).
    // Model space is the car files' own: the game's with z turned over.
    internal sealed class GameHome
    {
        public enum Look
        {
            Photo = 0,          // HS_SKY_DIFF_HDRI_*: the photograph
            Plain = 1,          // HS_DIFF_OPAC_*: a picture with its opacity
            Road = 2,           // HS_RDBLND_*: asphalt in two tones, lightmap, opacity in the vertices
            Plant = 3,          // TREE_*, GRASS_*: cut out, both sides
            Baked = 4,          // *_VLIT_*, *_VCLR_*: the light is the vertices' colour
            Shiny = 5,          // HS_DIFFSPECR_*: what it mirrors by its second picture
            Sky = 6,            // FM3, SKY_*, UI_SKY_*: far away, picture or only the vertices' colour
            Room = 7,           // FH, H_*: colour x (lightmap + shade x ambient light), gloss
            Lamp = 8,           // FH, H_*EMISSIVE*: shines by its second picture
            Floor = 9,          // FH, H_INT_ROAD_DIFF2*: two pictures shared out by a noise
            Glow = 10,          // FM3, UI_VERT_*GLOW: the vertices' colour alone
            Mapped = 11,        // FM3: picture x lightmap
            Blend = 12,         // FM3, TERR_*, SHLDR_*: two grounds shared out by a value map
            Tarmac = 13,        // FM3, *ROAD_BLND*, *RDEDG*: the road by the metre, darker where the tyres went
        }

        public struct Vertex
        {
            public Vector3 Position, Normal;
            public Vector2 Uv, Uv2;
            public Vector4 Colour;
            public Vector2 Uv3;
            public const int Size = 64;
        }

        public sealed class Picture
        {
            public string Name;
            public int Width, Height, Code;     // Code: the Xbox's texture format
            public bool Gamma;
            public List<byte[]> Levels;         // blocks of BC1 - BC5, or BGRA
            public bool Blocks;
        }

        public sealed class Piece
        {
            public Look Look;
            public string Shader;
            public Vertex[] Vertices;
            public int[] Indices;
            public Picture Colour, Tone, Bump, Lightmap, Extra;
            public bool Over, Cut;              // laid over what is there by its opacity; cut out by it
            public Vector4 LightmapPlace = new Vector4(0f, 0f, 1f, 1f);     // offset, scale
            public Vector4 ColourPlace = new Vector4(0f, 0f, 1f, 1f);       // the same of a picture that shares an atlas (FM3)
            public Vector4[] Numbers = new Vector4[4];                      // the pixel shader's c0 - c3
        }

        private sealed class Place
        {
            public ForzaGame Game;
            public string Folder, Name;
            public Vector3 Car;             // where the game stands the car, in the game's space
            public float Turn;              // and how it is turned there, radians

            public Place(ForzaGame game, string folder, string name)
            {
                this.Game = game;
                this.Folder = folder;
                this.Name = name;
            }
        }

        // FM4's have the name the game shows.
        private static readonly Place[] Known =
        {
            new Place(ForzaGame.Motorsport4, "HomeSpace03", "The Hangar"), new Place(ForzaGame.Motorsport4, "HomeSpace20", "The Warehouse"),
            new Place(ForzaGame.Motorsport4, "HomeSpace07", "Mountain Pass"), new Place(ForzaGame.Motorsport4, "HomeSpace02", "TopGear Test Track"),
            new Place(ForzaGame.Motorsport4, "HomeSpace04", "TopGear Studio"), new Place(ForzaGame.Motorsport4, "HomeSpace13", "The Spotlight"),
            new Place(ForzaGame.Motorsport3, "UITrack", "Menu track") { Car = new Vector3(-358.69f, -125.7f, -1290f), Turn = -0.651f },
            new Place(ForzaGame.Motorsport3, "UILivery", "Livery room"), new Place(ForzaGame.Motorsport3, "UIWhite", "White room"),
            new Place(ForzaGame.Motorsport3, "UIupgrades", "Upgrades room"),
            new Place(ForzaGame.Horizon1, "uiautoshow", "Autoshow"), new Place(ForzaGame.Horizon1, "uipaintshop", "Paint shop"),
            new Place(ForzaGame.Horizon1, "uiworkshop", "Workshop"),
            new Place(ForzaGame.Horizon2, "uiautoshow", "Autoshow"), new Place(ForzaGame.Horizon2, "uipaintshop", "Paint shop"),
            new Place(ForzaGame.Horizon2, "uiworkshop", "Workshop"),
        };

        public readonly List<Piece> Pieces = new List<Piece>();
        private byte[] photo;                   // LogLuv as in the file, in rows
        public int PhotoWidth, PhotoHeight;     // 0 = no photograph
        public float PhotoScale = 1f;           // skyScale
        public Vector3 Dark = Vector3.Zero, Bright = Vector3.One;           // the ends of the lightmaps
        public Vector3 ToSun = Vector3.Up;
        public Vector3 Min = new Vector3(float.MaxValue), Max = new Vector3(float.MinValue);

        // The names of the places this game has.
        public static List<string> Names(string gameRoot)
        {
            List<string> names = new List<string>();
            foreach (Place place in PlacesOf(gameRoot))
            {
                if (FolderOf(gameRoot, place) != null)
                {
                    names.Add(place.Name);
                }
            }
            return names;
        }

        public static bool IsName(string name)
        {
            return Array.Exists(Known, delegate(Place place) { return place.Name == name; });
        }

        private static List<Place> PlacesOf(string gameRoot)
        {
            List<Place> places = new List<Place>();
            if (!string.IsNullOrEmpty(gameRoot))
            {
                ForzaGame game = GameInfo.Detect(gameRoot);
                foreach (Place place in Known)
                {
                    if (place.Game == game)
                    {
                        places.Add(place);
                    }
                }
            }
            return places;
        }

        private static string FolderOf(string gameRoot, Place place)
        {
            string folder = Path.Combine(Path.Combine(Path.Combine(gameRoot, "Media"), "tracks"), place.Folder);
            return File.Exists(Path.Combine(folder, "bin.zip")) ? folder : null;
        }

        // ---- big-endian numbers ----

        private static int Int(byte[] d, int o)
        {
            return (d[o] << 24) | (d[o + 1] << 16) | (d[o + 2] << 8) | d[o + 3];
        }

        private static int Short(byte[] d, int o)
        {
            return (d[o] << 8) | d[o + 1];
        }

        private static unsafe float Float(byte[] d, int o)
        {
            int bits = Int(d, o);
            return *(float*) &bits;
        }

        private static float Half(byte[] d, int o)
        {
            int h = Short(d, o), e = (h >> 10) & 31, m = h & 1023;
            float v = (e == 0) ? m * (float) Math.Pow(2, -24) : (1 + (m / 1024f)) * (float) Math.Pow(2, e - 15);
            return ((h & 0x8000) != 0) ? -v : v;
        }

        private sealed class Reader
        {
            public byte[] D;
            public int At;

            public int Next()
            {
                this.At += 4;
                return Int(this.D, this.At - 4);
            }

            public float NextFloat()
            {
                this.At += 4;
                return Float(this.D, this.At - 4);
            }

            public string NextName()
            {
                int length = this.Next();
                this.At += length;
                return Encoding.ASCII.GetString(this.D, this.At - length, length);
            }

            public int[] NextList()
            {
                int[] list = new int[this.Next()];
                for (int i = 0; i < list.Length; i++)
                {
                    list[i] = this.Next();
                }
                return list;
            }
        }

        // ---- the .pvs ----

        private sealed class Registered
        {
            public uint Id;
            public int Physical, Kind;
            public Vector2 Scale, Offset;
        }

        private sealed class Placed
        {
            public int Model;
            public Matrix World;        // model space to model space
            public int LightmapEntry = -1, LightmapSlot = -1;
            public Vector3 Spot;
        }

        private readonly List<Registered> registry = new List<Registered>();
        private readonly List<Placed> placed = new List<Placed>();
        private readonly List<int[]> modelTextures = new List<int[]>();
        private readonly Dictionary<string, Picture> pictures = new Dictionary<string, Picture>();
        private ForzaZip zip;
        private Dictionary<string, ForzaZip.Entry> entries;
        private ForzaGame game;
        private Matrix toCar = Matrix.Identity;
        private float skyHeight;
        private int skyModel = -1;              // FM3's sky is a model apart, after the numbered ones
        public Vector3 Haze;                    // FM3's track: what stands where its sky has a hole
        public Vector3 Shade;                   // the ambient light of the places without a photograph
        private byte[] stream;                  // <track>.stx.bin: small copies and atlases

        public static GameHome Load(string gameRoot, string name)
        {
            Place place = PlacesOf(gameRoot).Find(delegate(Place one) { return one.Name == name; });
            string folder = (place != null) ? FolderOf(gameRoot, place) : null;
            if (folder == null)
            {
                throw new FileNotFoundException(name + " needs the game's Media\\tracks: open the car from the game folder, or set the game's folder in Tools > Settings");
            }
            GameHome home = new GameHome();
            home.game = place.Game;
            home.toCar = Matrix.CreateTranslation(-place.Car.X, -place.Car.Y, place.Car.Z) * Matrix.CreateRotationY(place.Turn);
            home.zip = new ForzaZip(Path.Combine(folder, "bin.zip"));
            string ribbon = Path.Combine(folder, "Ribbon_00");
            home.ReadPvs(File.ReadAllBytes(Directory.GetFiles(ribbon, "*.pvs")[0]));
            home.ReadSettings(Path.Combine(folder, "TrackSettings.xml"));
            Dictionary<string, List<Element>> shaders = new Dictionary<string, List<Element>>(StringComparer.OrdinalIgnoreCase);
            SortedDictionary<int, ForzaZip.Entry> models = new SortedDictionary<int, ForzaZip.Entry>();
            foreach (ForzaZip.Entry entry in home.zip.Entries)
            {
                string file = entry.Name.Substring(entry.Name.Replace('\\', '/').LastIndexOf('/') + 1);
                int number;
                string[] parts = file.Split('.');
                if (file.EndsWith(".fxobj", StringComparison.OrdinalIgnoreCase))
                {
                    shaders[parts[0]] = Elements(home.zip.Read(entry));
                }
                else if (file.EndsWith(".stx.bin", StringComparison.OrdinalIgnoreCase))
                {
                    home.stream = home.zip.Read(entry);
                }
                else if (file.EndsWith(".rmb.bin", StringComparison.OrdinalIgnoreCase) && parts.Length >= 4 && int.TryParse(parts[parts.Length - 3], out number))
                {
                    models[number] = entry;
                }
                else if (file.EndsWith(".sky.rmb.bin", StringComparison.OrdinalIgnoreCase) && home.skyModel >= 0)
                {
                    models[home.skyModel] = entry;
                }
            }
            foreach (KeyValuePair<int, ForzaZip.Entry> model in models)
            {
                home.ReadModel(model.Key, home.zip.Read(model.Value), shaders);
            }
            home.zip = null;
            home.stream = null;
            home.entries = null;
            if (home.Pieces.Count == 0)
            {
                throw new InvalidDataException(name + ": nothing to draw in it");
            }
            return home;
        }

        private void ReadPvs(byte[] d)
        {
            Reader r = new Reader();
            r.D = d;
            r.At = 4;
            int version = (d.Length >= 64 && d[0] == 'F' && d[1] == 'P' && d[2] == 'V' && d[3] == 'S') ? r.Next() : 0;
            bool horizon = version == 50 || version == 51;
            if (version != 27 && version != 24 && !horizon)
            {
                throw new InvalidDataException("the place's .pvs is of a version not known");
            }
            r.At = horizon ? 43 : (version == 24) ? 16 : 20;
            for (int i = horizon ? 0 : r.Next(); i > 0; i--)          // cells: what is seen from where (FH: in files of their own)
            {
                int count = r.Next();
                r.At += count * 2;
                count = r.Next();
                r.At += count * 2;
                count = r.Next();
                r.At += count * 4;
                count = r.Next();
                r.At += count;
            }
            for (int i = r.Next(); i > 0; i--)
            {
                Registered one = new Registered();
                one.Id = (uint) r.Next();
                one.Physical = r.Next();
                one.Scale.X = r.NextFloat();
                one.Scale.Y = r.NextFloat();
                one.Offset.X = r.NextFloat();
                one.Offset.Y = r.NextFloat();
                one.Kind = r.Next();
                this.registry.Add(one);
            }
            for (int i = r.Next(); i > 0; i--)
            {
                r.NextName();
            }
            int size = horizon ? 18 : (version == 24) ? 56 : 68;
            Dictionary<Vector3, int> finest = new Dictionary<Vector3, int>();
            List<int> detail = new List<int>();
            for (int i = r.Next(); i > 0; i--, r.At += size)
            {
                Placed one = PlacedOf(d, r.At, size);
                this.placed.Add(one);
                if (version == 24)
                {
                    // An object in three qualities stands there three times: bits 08, 10, 20, the finest first.
                    int bits = d[r.At + 4] & 0x38, best;
                    one.Spot = new Vector3(Float(d, r.At + 26), Float(d, r.At + 30), Float(d, r.At + 34));
                    detail.Add(bits);
                    if (bits != 0 && (!finest.TryGetValue(one.Spot, out best) || bits < best))
                    {
                        finest[one.Spot] = bits;
                    }
                }
            }
            for (int i = detail.Count - 1; i >= 0; i--)
            {
                if (detail[i] != 0 && detail[i] > finest[this.placed[i].Spot])
                {
                    this.placed.RemoveAt(i);
                }
            }
            for (int i = r.Next(); i > 0; i--, r.At += horizon ? 60 : 80)
            {
                this.modelTextures.Add(r.NextList());
                r.NextList();
            }
            if (version == 24)
            {
                Placed sky = PlacedOf(d, r.At, size);
                sky.Model = this.skyModel = this.modelTextures.Count;
                this.placed.Add(sky);
                r.At += size;
                this.modelTextures.Add(r.NextList());
            }
            foreach (Placed one in this.placed)
            {
                one.World *= this.toCar;
            }
        }

        // 68 bytes: model, position and turn in the game's space, rows; the model's z is turned over first. FM3 has 56, without the
        // 12 from 18 on; FH 18, its models stand where they were made.
        private static Placed PlacedOf(byte[] d, int o, int size)
        {
            Placed one = new Placed();
            one.Model = Short(d, o);
            if (size == 18)
            {
                one.World = Matrix.Identity;        // FH's tracks are not mirrored against its cars
                return one;
            }
            if (Int(d, o + 10) != -1)
            {
                one.LightmapEntry = Short(d, o + 8);
                one.LightmapSlot = Int(d, o + 10);
            }
            o += size - 68;
            float[] t = new float[9];
            for (int i = 0; i < 9; i++)
            {
                t[i] = Half(d, o + 50 + (i * 2));
            }
            one.World = new Matrix(t[0], t[1], -t[2], 0f, t[3], t[4], -t[5], 0f, t[6], t[7], -t[8], 0f, Float(d, o + 38), Float(d, o + 42), -Float(d, o + 46), 1f);
            return one;
        }

        private void ReadSettings(string path)
        {
            if (!File.Exists(path))
            {
                return;
            }
            XmlDocument xml = new XmlDocument();
            xml.Load(path);
            this.PhotoScale = Number(xml, "skyScale", "value", 1f);
            this.Haze = (this.skyModel >= 0 && this.game == ForzaGame.Motorsport3 && Number(xml, "SkyboxHeightOffset", "value", 0f) != 0f) ? new Vector3(0.70f, 0.82f, 0.90f) : Vector3.Zero;      // its sky's own colour at the horizon
            this.skyHeight = Number(xml, "SkyboxHeightOffset", "value", 0f);
            this.Dark = new Vector3(Number(xml, "DarkColor", "r", 0f), Number(xml, "DarkColor", "g", 0f), Number(xml, "DarkColor", "b", 0f));
            this.Bright = new Vector3(Number(xml, "LightColor", "r", 1f), Number(xml, "LightColor", "g", 1f), Number(xml, "LightColor", "b", 1f));
            // The way the light goes, in the game's space.
            Vector3 sun = new Vector3(-Number(xml, "ShadowLightDirection", "x", 0f), -Number(xml, "ShadowLightDirection", "y", -1f), Number(xml, "ShadowLightDirection", "z", 0f));
            this.ToSun = Vector3.TransformNormal(Vector3.Normalize(sun), this.toCar);
            this.Shade = new Vector3(Number(xml, "LightAmbient", "r", 0f), Number(xml, "LightAmbient", "g", 0f), Number(xml, "LightAmbient", "b", 0f)) * Number(xml, "imageBasedLighting", "iblAmbientScale", 1f);
        }

        private static float Number(XmlDocument xml, string element, string attribute, float otherwise)
        {
            XmlNode node = xml.SelectSingleNode("/TrackSettings/" + element + "/@" + attribute);
            float value;
            return (node != null && float.TryParse(node.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) ? value : otherwise;
        }

        // ---- models ----

        private struct Element
        {
            public string Name;
            public int Offset, Type;
        }

        // The vertices' layout out of a shader: "position", "uv"... each ended by a zero, before them 12 bytes each and a zero.
        private static List<Element> Elements(byte[] d)
        {
            byte[] key = Encoding.ASCII.GetBytes("position\0");
            for (int start = 0; start + key.Length <= d.Length; start++)
            {
                int same = 0;
                while (same < key.Length && d[start + same] == key[same])
                {
                    same++;
                }
                if (same < key.Length)
                {
                    continue;
                }
                List<Element> elements = new List<Element>();
                for (int o = start; o < d.Length && d[o] >= 32 && d[o] < 127; )
                {
                    int end = Array.IndexOf(d, (byte) 0, o);
                    Element element = new Element();
                    element.Name = Encoding.ASCII.GetString(d, o, end - o);
                    elements.Add(element);
                    o = end + 1;
                }
                int table = start - 4 - (12 * elements.Count);
                for (int i = 0; i < elements.Count && table >= 0; i++)
                {
                    Element element = elements[i];
                    element.Offset = Int(d, table + (i * 12));
                    element.Type = Int(d, table + (i * 12) + 4);
                    elements[i] = element;
                }
                return elements;
            }
            return new List<Element>();
        }

        private sealed class Material
        {
            public string Shader = "";
            public List<float[]> Numbers = new List<float[]>();
            public int[] Textures = new int[0];
        }

        private sealed class Part
        {
            public int Material, Primitive;
            public int[] Indices;
            public Vertex[] Vertices;
            public Vector4 Place;       // of its packed UVs: offset, scale
        }

        private void ReadModel(int number, byte[] d, Dictionary<string, List<Element>> shaders)
        {
            Reader r = new Reader();
            r.D = d;
            r.At = 4 + 32 + 64 + 16;
            List<Part> parts = new List<Part>();
            List<KeyValuePair<int, List<Part>>> sections = new List<KeyValuePair<int, List<Part>>>();     // where the vertices are, who uses them
            List<int[]> sizes = new List<int[]>();
            for (int s = r.Next(); s > 0; s--)
            {
                r.At += 4 + 48 + 4;
                r.NextName();
                int kind = r.Next(), count = r.Next(), stride = r.Next();
                r.At += (kind == 3) ? 4 : 0;            // FH: a word more here and before the indices
                int data = r.At;
                r.At += (count * stride) + 4;
                List<Part> own = new List<Part>();
                for (int p = r.Next(); p > 0; p--)
                {
                    Part part = new Part();
                    r.At += 8;
                    r.NextName();
                    r.At += 4;
                    part.Primitive = r.Next();
                    part.Material = r.Next();
                    r.At += 4 + 16;
                    float[] uv = new float[8];
                    for (int i = 0; i < 8; i++)
                    {
                        uv[i] = r.NextFloat();
                    }
                    bool plain = float.IsNaN(uv[6]) || Math.Abs(uv[4]) > 1e30f || Math.Abs(uv[6]) > 1e30f;
                    part.Place = plain ? new Vector4(0f, 0f, 1f, 1f) : new Vector4(uv[4], uv[5], uv[6], uv[7]);
                    int head = r.Next();
                    r.At += (head == 4) ? 4 : 0;
                    part.Indices = new int[r.Next()];
                    int size = r.Next();
                    for (int i = 0; i < part.Indices.Length; i++, r.At += size)
                    {
                        part.Indices[i] = (size == 2) ? Short(d, r.At) : Int(d, r.At);
                    }
                    r.At += 4;
                    own.Add(part);
                }
                parts.AddRange(own);
                sections.Add(new KeyValuePair<int, List<Part>>(data, own));
                sizes.Add(new int[] { count, stride });
            }
            r.At += 16;
            List<Material> materials = new List<Material>();
            List<int> shaderOf = new List<int>();
            for (int m = r.Next(); m > 0; m--)
            {
                Material material = new Material();
                r.At += 4;
                shaderOf.Add(r.Next());
                r.At += 4;
                for (int k = 0; k < 3; k++)
                {
                    if (r.Next() == 0)
                    {
                        continue;
                    }
                    int count = r.Next();
                    if (k == 2)
                    {
                        material.Textures = new int[count];
                    }
                    for (int i = 0; i < count; i++)
                    {
                        if (k == 2)
                        {
                            material.Textures[i] = r.Next();
                        }
                        else if (k == 1)
                        {
                            material.Numbers.Add(new float[] { r.NextFloat(), r.NextFloat(), r.NextFloat(), r.NextFloat() });
                        }
                        else
                        {
                            r.At += 16;
                        }
                    }
                }
                materials.Add(material);
            }
            r.At += 4;
            List<string> names = new List<string>();
            for (int i = r.Next(); i > 0; i--)
            {
                names.Add(Path.GetFileNameWithoutExtension(r.NextName().Replace('\\', '/')));
            }
            for (int i = 0; i < materials.Count; i++)
            {
                materials[i].Shader = (shaderOf[i] >= 0 && shaderOf[i] < names.Count) ? names[shaderOf[i]].ToUpperInvariant() : "";
            }
            for (int s = 0; s < sections.Count; s++)
            {
                List<Part> own = sections[s].Value;
                if (own.Count == 0)
                {
                    continue;
                }
                List<Element> layout = null;
                if (own[0].Material >= 0 && own[0].Material < materials.Count)
                {
                    shaders.TryGetValue(materials[own[0].Material].Shader, out layout);
                }
                Dictionary<Vector4, Vertex[]> made = new Dictionary<Vector4, Vertex[]>();
                foreach (Part part in own)
                {
                    if (!made.TryGetValue(part.Place, out part.Vertices))
                    {
                        part.Vertices = made[part.Place] = Vertices(d, sections[s].Key, sizes[s][0], sizes[s][1], layout ?? new List<Element>(), part.Place);
                    }
                }
            }
            foreach (Placed one in this.placed)
            {
                if (one.Model != number)
                {
                    continue;
                }
                foreach (Part part in parts)
                {
                    this.AddPiece(one, part, (part.Material >= 0 && part.Material < materials.Count) ? materials[part.Material] : new Material());
                }
            }
        }

        private const int TypeShorts = 0x2C2059, TypeSigned = 0x2C2159, TypeFloats = 0x2C23A5, TypeHalves = 0x2C235F, TypePacked3 = 0x2A2187, TypePacked4 = 0x1A2187, TypeColour = 0x182886;

        private static Vertex[] Vertices(byte[] d, int start, int count, int stride, List<Element> layout, Vector4 place)
        {
            Vertex[] vertices = new Vertex[count];
            bool second = false, third = false;
            for (int i = 0; i < count; i++)
            {
                int o = start + (i * stride);
                vertices[i].Position = new Vector3(Float(d, o), Float(d, o + 4), Float(d, o + 8));
                vertices[i].Normal = Vector3.Up;
                vertices[i].Colour = Vector4.One;
                foreach (Element element in layout)
                {
                    int at = o + element.Offset;
                    if (element.Offset + 4 > stride)
                    {
                        continue;
                    }
                    if (element.Name == "normal" && (element.Type == TypePacked3 || element.Type == TypePacked4))
                    {
                        int packed = Int(d, at);
                        vertices[i].Normal = new Vector3(((packed << 22) >> 22) / 511f, ((packed << 12) >> 22) / 511f, ((packed << 2) >> 22) / 511f);
                    }
                    else if (element.Name == "color" && element.Type == TypeColour)
                    {
                        vertices[i].Colour = new Vector4(d[at + 1] / 255f, d[at + 2] / 255f, d[at + 3] / 255f, d[at] / 255f);
                    }
                    else if (element.Name == "uv" || element.Name == "uv1" || element.Name == "uv2")
                    {
                        Vector2 uv = Vector2.Zero;
                        switch (element.Type)
                        {
                            case TypeShorts:
                                uv = new Vector2(place.X + (Short(d, at) / 65535f * place.Z), place.Y + (Short(d, at + 2) / 65535f * place.W));
                                break;
                            case TypeSigned:
                                uv = new Vector2(place.X + ((short) Short(d, at) / 32767f * place.Z), place.Y + ((short) Short(d, at + 2) / 32767f * place.W));
                                break;
                            case TypeFloats:
                                uv = (element.Offset + 8 <= stride) ? new Vector2(Float(d, at), Float(d, at + 4)) : uv;
                                break;
                            case TypeHalves:
                                uv = new Vector2(Half(d, at), Half(d, at + 2));
                                break;
                        }
                        if (element.Name == "uv")
                        {
                            vertices[i].Uv = uv;
                        }
                        else if (element.Name == "uv1")
                        {
                            vertices[i].Uv3 = uv;
                            second = true;
                        }
                        else
                        {
                            vertices[i].Uv2 = uv;
                            third = true;
                        }
                    }
                }
                if (second && !third)
                {
                    vertices[i].Uv2 = vertices[i].Uv3;          // FH's lightmap is on the second set when there is no third
                }
            }
            return vertices;
        }

        private static List<int> Triangles(Part part)
        {
            List<int> list = new List<int>();
            int[] indices = part.Indices;
            int count = part.Vertices.Length;
            if (part.Primitive == 4)
            {
                for (int i = 0; i + 2 < indices.Length; i += 3)
                {
                    if (indices[i] < count && indices[i + 1] < count && indices[i + 2] < count)
                    {
                        list.Add(indices[i]);
                        list.Add(indices[i + 1]);
                        list.Add(indices[i + 2]);
                    }
                }
            }
            else if (part.Primitive == 6)
            {
                for (int i = 0, run = 0; i < indices.Length; i++)
                {
                    if (indices[i] >= count)
                    {
                        run = 0;        // FFFF: another strip
                        continue;
                    }
                    if (++run >= 3 && indices[i] != indices[i - 1] && indices[i - 1] != indices[i - 2] && indices[i] != indices[i - 2])
                    {
                        bool odd = (run & 1) == 0;
                        list.Add(indices[odd ? i - 1 : i - 2]);
                        list.Add(indices[odd ? i - 2 : i - 1]);
                        list.Add(indices[i]);
                    }
                }
            }
            return list;
        }

        private void AddPiece(Placed one, Part part, Material material)
        {
            string shader = material.Shader;
            if (part.Vertices == null || shader.Length == 0 || shader.StartsWith("FLARE") || shader.StartsWith("SUN_"))
            {
                return;
            }
            Piece piece = new Piece();
            piece.Shader = shader;
            if (this.game != ForzaGame.Motorsport4 && !shader.StartsWith("HS_SKY"))
            {
                this.Dress(piece, one, material);
                this.Shape(piece, one, part);
                return;
            }
            piece.Look = shader.StartsWith("HS_SKY") ? Look.Photo : shader.StartsWith("HS_RDBLND") ? Look.Road : (shader.StartsWith("TREE") || shader.StartsWith("GRASS")) ? Look.Plant
                : shader.StartsWith("HS_DIFFSPECR") ? Look.Shiny : (shader.Contains("VLIT") || shader.Contains("VCLR")) ? Look.Baked : Look.Plain;
            for (int i = 0; i < 4; i++)
            {
                piece.Numbers[i] = (i < material.Numbers.Count) ? new Vector4(material.Numbers[i][0], material.Numbers[i][1], material.Numbers[i][2], material.Numbers[i][3]) : Vector4.One;
            }
            // Slots in the order of the shader's samplers.
            switch (piece.Look)
            {
                case Look.Photo:
                    this.ReadPhoto(this.Entry(one, material, 0));
                    break;
                case Look.Road:
                    piece.Colour = this.PictureOf(this.Entry(one, material, 0), piece, false);
                    piece.Tone = this.PictureOf(this.Entry(one, material, 1), piece, false);
                    piece.Bump = this.PictureOf(this.Entry(one, material, 3), piece, false);
                    piece.Lightmap = this.PictureOf(this.Entry(one, material, 7), piece, true);
                    break;
                case Look.Shiny:
                    piece.Tone = this.PictureOf(this.Entry(one, material, 0), piece, false);
                    piece.Colour = this.PictureOf(this.Entry(one, material, 2), piece, false);
                    break;
                default:
                    piece.Colour = this.PictureOf(this.Entry(one, material, 0), piece, false);
                    piece.Lightmap = shader.StartsWith("GRASS") ? this.PictureOf(this.Entry(one, material, 7), piece, true) : null;
                    break;
            }
            piece.Cut = piece.Look == Look.Plant;
            piece.Over = piece.Look == Look.Road || piece.Look == Look.Plain;
            this.Shape(piece, one, part);
        }

        private static Vector4 NumberOf(Material material, int index)
        {
            return (index < material.Numbers.Count) ? new Vector4(material.Numbers[index][0], material.Numbers[index][1], material.Numbers[index][2], material.Numbers[index][3]) : Vector4.One;
        }

        // FM3's and FH's shaders, as their pixel programs read (E:\DEV\fm4dev\GameView\scene\sh): which picture is what, and the
        // numbers brought to one order for the shader here.
        private void Dress(Piece piece, Placed one, Material material)
        {
            string shader = piece.Shader;
            Func<int, Picture> slot = delegate(int i) { return this.PictureOf(this.Entry(one, material, i), piece, false); };
            for (int i = 0; i < 4; i++)
            {
                piece.Numbers[i] = NumberOf(material, i);
            }
            piece.Colour = slot(0);
            piece.Lightmap = this.PictureOf(this.Entry(one, material, 7), piece, true);
            if (this.game != ForzaGame.Motorsport3)
            {
                piece.Look = shader.Contains("EMISSIVE") ? Look.Lamp : shader.Contains("ROAD") ? Look.Floor : Look.Room;
                piece.Tone = slot((piece.Look == Look.Lamp) ? 3 : (piece.Look == Look.Floor) ? 1 : 4);
                piece.Bump = (piece.Look == Look.Floor) ? slot(2) : shader.Contains("NORM") ? slot(1) : null;
                piece.Extra = (piece.Look == Look.Lamp) ? null : slot(5);
                return;
            }
            bool opacity = shader.Contains("OPAC");
            if (shader.Contains("SKY"))
            {
                piece.Look = Look.Sky;
                piece.Over = opacity;
            }
            else if (shader.Contains("GLOW"))
            {
                piece.Look = Look.Glow;
                piece.Over = opacity;
            }
            else if (shader.StartsWith("TERR") || shader.StartsWith("SHLDR"))
            {
                bool mix = shader.Contains("MIX"), tinted = shader.Contains("VCLR");
                Vector4 a = NumberOf(material, tinted ? 0 : 1), b = NumberOf(material, mix ? 3 : tinted ? 1 : 2);
                piece.Look = Look.Blend;
                piece.Tone = slot(mix ? 3 : 1);
                piece.Extra = slot(2);
                piece.Numbers[0] = new Vector4(tinted ? 1f : 0f, 0f, 0f, 0f);
                piece.Numbers[1] = new Vector4(a.X, a.Y, b.X, b.Y);
                piece.Numbers[2] = tinted ? Vector4.One : NumberOf(material, 0);
                piece.Numbers[3] = tinted ? NumberOf(material, 2) : Vector4.One;
            }
            else if (shader.Contains("ROAD_BLND") || shader.Contains("RDEDG"))
            {
                piece.Look = Look.Tarmac;
                piece.Tone = slot(1);
            }
            else
            {
                piece.Look = Look.Mapped;
                piece.Over = opacity && (shader.Contains("RDDET") || shader.StartsWith("RDLINE"));
                piece.Cut = opacity && !piece.Over;
                piece.Numbers[0] = shader.StartsWith("RDLINE") ? Vector4.One : piece.Numbers[0];
            }
        }

        // Only the vertices the part uses: a section of a workshop holds forty parts.
        private void Shape(Piece piece, Placed one, Part part)
        {
            piece.Indices = Triangles(part).ToArray();
            int[] place = new int[part.Vertices.Length];
            List<int> used = new List<int>();
            for (int i = 0; i < piece.Indices.Length; i++)
            {
                int index = piece.Indices[i];
                if (place[index] == 0)
                {
                    used.Add(index);
                    place[index] = used.Count;
                }
                piece.Indices[i] = place[index] - 1;
            }
            piece.Vertices = new Vertex[used.Count];
            for (int i = 0; i < piece.Vertices.Length; i++)
            {
                Vertex vertex = part.Vertices[used[i]];
                if (piece.ColourPlace.Z != 1f || piece.ColourPlace.W != 1f)
                {
                    vertex.Uv = new Vector2(piece.ColourPlace.X + (vertex.Uv.X * piece.ColourPlace.Z), piece.ColourPlace.Y + (vertex.Uv.Y * piece.ColourPlace.W));
                }
                vertex.Position = Vector3.Transform(vertex.Position, one.World);
                vertex.Normal = Vector3.Normalize(Vector3.TransformNormal(vertex.Normal, one.World));
                piece.Vertices[i] = vertex;
                if (piece.Look == Look.Sky)
                {
                    piece.Vertices[i].Position.Y += this.skyHeight;
                    continue;
                }
                this.Min = Vector3.Min(this.Min, vertex.Position);
                this.Max = Vector3.Max(this.Max, vertex.Position);
            }
            if (piece.Indices.Length > 0)
            {
                this.Pieces.Add(piece);
            }
        }

        // ---- textures ----

        // The registry's entry of a material's slot; an instance may have a lightmap of its own.
        private int Entry(Placed one, Material material, int slot)
        {
            int local = (slot < material.Textures.Length) ? material.Textures[slot] : -1;
            if (local < 0)
            {
                return -1;
            }
            if (local == one.LightmapSlot)
            {
                return one.LightmapEntry;
            }
            int[] textures = (one.Model < this.modelTextures.Count) ? this.modelTextures[one.Model] : new int[0];
            return (local < textures.Length) ? textures[local] : -1;
        }

        private byte[] FileOf(string name)
        {
            return this.HasFile(name) ? this.zip.Read(this.entries[name]) : null;
        }

        private bool HasFile(string name)
        {
            if (this.entries == null)
            {
                this.entries = new Dictionary<string, ForzaZip.Entry>(StringComparer.OrdinalIgnoreCase);
                foreach (ForzaZip.Entry one in this.zip.Entries)
                {
                    this.entries[one.Name.Substring(one.Name.Replace('\\', '/').LastIndexOf('/') + 1)] = one;
                }
            }
            return this.entries.ContainsKey(name);
        }

        private Picture PictureOf(int entry, Piece piece, bool lightmap)
        {
            if (entry < 0 || entry >= this.registry.Count)
            {
                return null;
            }
            Registered one = this.registry[entry];
            string id = "_0x" + one.Id.ToString("X8", CultureInfo.InvariantCulture);
            Picture picture;
            byte[] own = null;
            bool atlas = (one.Kind & 4) == 0 && ((one.Kind & 8) != 0 || one.Scale != Vector2.One);
            if (this.game == ForzaGame.Motorsport3 && one.Scale != Vector2.One)
            {
                // The atlas holds the small lightmaps, and copies of 32 x 32 of those with a file of their own.
                atlas = !this.HasFile(id + ".bix") && !this.HasFile(id + ".bin");
            }
            string key = atlas ? "stream " + one.Physical : id;
            if (!this.pictures.TryGetValue(key, out picture))
            {
                Tiled tiled = null;
                if (!atlas && (own = this.FileOf(id + ".bix")) != null)
                {
                    tiled = Tiled.OfBix(own, this.FileOf(id + "_B.bix"));
                }
                else if (!atlas && (own = this.FileOf(id + ".bin")) != null)
                {
                    tiled = Tiled.OfCaff(own);
                }
                else if (this.stream != null)
                {
                    tiled = Tiled.OfStream(this.stream, one.Physical);
                }
                picture = (tiled != null) ? tiled.ToPicture(key) : null;
                this.pictures[key] = picture;
            }
            if (atlas)
            {
                Vector4 place = new Vector4(one.Offset.X, one.Offset.Y, one.Scale.X, one.Scale.Y);
                if (lightmap)
                {
                    piece.LightmapPlace = place;
                }
                else if (piece.Colour == null)
                {
                    piece.ColourPlace = place;
                }
            }
            return picture;
        }

        // LogLuv, as HS_SKY_DIFF_HDRI's pixel shader reads it: bytes in the file's order Le, v, u and Le's fraction.
        private void ReadPhoto(int entry)
        {
            if (this.photo != null || entry < 0 || entry >= this.registry.Count)
            {
                return;
            }
            byte[] file = this.FileOf("_0x" + this.registry[entry].Id.ToString("X8", CultureInfo.InvariantCulture) + ".bin");
            Tiled tiled = (file != null) ? Tiled.OfCaff(file) : null;
            if (tiled == null || tiled.BlockBytes != 4 || tiled.BlockSide != 1)
            {
                throw new InvalidDataException("the home screen's photograph is of a kind not known");
            }
            int width = tiled.Width, height = tiled.Height;
            this.PhotoWidth = width;
            this.PhotoHeight = height;
            this.photo = tiled.Linear(0);       // B G R A in memory: u, v, Le, fraction
        }

        public byte[] Photo
        {
            get { return this.photo; }
        }

        // A renderer has begun to take its pictures to the card: what the program need not hold twice goes with them, another Load
        // brings it back.
        public bool Spent { get; set; }

        public void DropPhoto()
        {
            this.photo = null;
        }

        // A texture in the Xbox's order.
        private sealed class Tiled
        {
            public int Width, Height, Levels, Format;
            private byte[] first, rest;         // first: level 0 when it is apart

            public int BlockSide
            {
                get { return ((this.Format & 0x3F) >= 0x12) ? 4 : 1; }
            }

            public int BlockBytes
            {
                get
                {
                    switch (this.Format & 0x3F)
                    {
                        case 0x02: return 1;
                        case 0x04: case 0x0A: return 2;
                        case 0x06: return 4;
                        case 0x12: case 0x3B: return 8;
                        case 0x13: case 0x14: case 0x31: return 16;
                        default: return 0;
                    }
                }
            }

            private static byte[] Cut(byte[] d, int from, int to)
            {
                from = Math.Max(0, Math.Min(from, d.Length));
                byte[] part = new byte[Math.Max(0, Math.Min(to, d.Length) - from)];
                Buffer.BlockCopy(d, from, part, 0, part.Length);
                return part;
            }

            public static Tiled OfBix(byte[] d, byte[] big)
            {
                Tiled t = new Tiled();
                t.Width = Int(d, 4);
                t.Height = Int(d, 8);
                t.Levels = Int(d, 12);
                t.Format = Int(d, 16);
                t.rest = Cut(d, 0x1C, d.Length);
                t.first = (Int(d, 24) != 0) ? big : null;
                return t;
            }

            private void Header(byte[] d, int o)
            {
                this.Format = Int(d, o + 0x18);
                this.Width = Short(d, o + 0x24);
                this.Height = Short(d, o + 0x26);
                this.Levels = d[o + 0x30];
            }

            public static Tiled OfCaff(byte[] d)
            {
                Tiled t = new Tiled();
                t.Header(d, 0x190);
                t.rest = Cut(d, 0x190 + Int(d, 0x60), d.Length);
                return t;
            }

            // An asset of the streaming file: header and pixels in chunks of their own, or all pixels in one.
            public static Tiled OfStream(byte[] d, int asset)
            {
                int assets = Int(d, 0x18), chunks = Int(d, 0x1C), data = 0x190, pixels = data + Int(d, 0x60);
                int names = data + Int(d, 0x44), at = names + 4 + (assets * 4) + Int(d, names) + 4;
                int header = -1, own = -1, ownSize = 0, owned = 0, big = -1, bigSize = 0;
                for (int i = 0; i < chunks; i++, at += 14)
                {
                    int of = Int(d, at), offset = Int(d, at + 4), size = Int(d, at + 8);
                    if (d[at + 12] == 1)
                    {
                        header = (of == asset + 1) ? data + offset : header;
                    }
                    else
                    {
                        if (of == asset + 1)
                        {
                            own = pixels + offset;
                            ownSize = size;
                            owned++;
                        }
                        if (size > bigSize)
                        {
                            big = pixels + offset;
                            bigSize = size;
                        }
                    }
                }
                if (header < 0 || header + 0x34 > d.Length)
                {
                    return null;
                }
                Tiled t = new Tiled();
                t.Header(d, header);
                if (owned == 1 && Int(d, header + 0x2C) == -1)
                {
                    t.rest = Cut(d, own, own + ownSize);
                    return t;
                }
                if (big < 0)
                {
                    return null;
                }
                t.first = Cut(d, big + Int(d, header + 0x28), big + bigSize);
                t.rest = (Int(d, header + 0x2C) == -1) ? new byte[0] : Cut(d, big + Int(d, header + 0x2C), big + bigSize);
                return t;
            }

            private static int Up(int v)
            {
                int r = 0;
                while ((1 << r) < v)
                {
                    r++;
                }
                return r;
            }

            private static int Align(int v, int a)
            {
                return (v + a - 1) / a * a;
            }

            // XGAddress2DTiledOffset, in blocks.
            private static int Offset(int x, int y, int wide, int log)
            {
                int macro = ((x >> 5) + ((y >> 5) * (wide >> 5))) << (log + 7);
                int micro = ((x & 7) + ((y & 6) << 2)) << log;
                int off = macro + ((micro & ~15) << 1) + (micro & 15) + ((y & 8) << (3 + log)) + ((y & 1) << 4);
                return (((off & ~511) << 3) + ((off & 448) << 2) + (off & 63) + ((y & 16) << 7) + (((((y & 8) >> 2) + (x >> 3)) & 3) << 6)) >> log;
            }

            // One level in rows, little-endian.
            public byte[] Linear(int level)
            {
                int side = this.BlockSide, bytes = this.BlockBytes, log = Up(bytes), offset = 0;
                int wide = 1 << Up(this.Width), high = 1 << Up(this.Height);
                int start = 0, pitch = 0, ox = 0, oy = 0;
                bool tail = false;
                byte[] from = this.rest;
                for (int m = 0; m <= level; m++)
                {
                    ox = oy = 0;
                    if (m == 0 && this.first != null)
                    {
                        pitch = Align((this.Width + side - 1) / side, 32);
                        from = this.first;
                        continue;
                    }
                    from = this.rest;
                    offset = Align(offset, 4096);
                    int lw = Up(this.Width), lh = Up(this.Height), small = Math.Min(lw, lh);
                    if (small <= 4 + m)
                    {
                        // The last levels share one block of 32 x 32.
                        if (!tail)
                        {
                            tail = true;
                            start = offset;
                            pitch = Align(Math.Max(1, (wide >> m) / side), 32);
                        }
                        int at = Math.Max(0, small - 4), k = m - at;
                        bool flat = lw > lh;
                        int shift = (k < 3) ? 16 >> k : (1 << ((flat ? lw : lh) - at)) >> (k - 2);
                        bool down = (k < 3) == flat;
                        ox = (down ? 0 : shift) / side;
                        oy = (down ? shift : 0) / side;
                        continue;
                    }
                    start = offset;
                    pitch = Align(Math.Max(1, (wide >> m) / side), 32);
                    offset += pitch * Align(Math.Max(1, (high >> m) / side), 32) * bytes;
                }
                int across = (Math.Max(1, this.Width >> level) + side - 1) / side, down2 = (Math.Max(1, this.Height >> level) + side - 1) / side;
                byte[] to = new byte[across * down2 * bytes];
                int swap = (this.Format >> 6) & 3;
                int turn = (swap == 1) ? 1 : (swap == 2) ? 3 : (swap == 3) ? 2 : 0;         // the byte at i comes from i ^ turn
                Parallel.For(0, down2, delegate(int y)
                {
                    for (int x = 0; x < across; x++)
                    {
                        int s = start + (Offset(x + ox, y + oy, pitch, log) * bytes), o = ((y * across) + x) * bytes;
                        if (s + bytes > from.Length)
                        {
                            continue;
                        }
                        for (int i = 0; i < bytes; i++)
                        {
                            to[o + i] = from[s + (i ^ turn)];
                        }
                    }
                });
                return to;
            }

            public Picture ToPicture(string name)
            {
                int code = this.Format & 0x3F;
                if (this.BlockBytes == 0 || (this.BlockSide == 1 && code != 0x06) || this.Width < 4 || this.Height < 4)
                {
                    return null;
                }
                Picture picture = new Picture();
                picture.Name = name;
                picture.Width = this.Width;
                picture.Height = this.Height;
                picture.Code = code;
                picture.Gamma = ((this.Format >> 9) & 3) == 3;
                picture.Blocks = this.BlockSide == 4;
                picture.Levels = new List<byte[]>();
                bool odd = picture.Blocks && ((this.Width | this.Height) & 3) != 0;
                if (odd)
                {
                    // Direct3D takes whole blocks only (FH's workshop has a picture of 1024 x 102).
                    picture.Width = Align(this.Width, 4);
                    picture.Height = Align(this.Height, 4);
                }
                for (int m = 0; m < (odd ? 1 : Math.Max(1, this.Levels)) && (this.Width >> m) >= 4 && (this.Height >> m) >= 4; m++)
                {
                    picture.Levels.Add(this.Linear(m));
                }
                return picture;
            }
        }
    }
}
