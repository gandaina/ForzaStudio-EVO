namespace ForzaStudio
{
    using Microsoft.Xna.Framework;
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Drawing.Imaging;
    using System.IO;
    using System.IO.Compression;
    using System.Runtime.InteropServices;
    using System.Threading.Tasks;
    using System.Windows.Forms;

    // Where the Game view puts the car: one panorama is at once what stands round the car, the light on it and what its paint
    // mirrors, so the three always agree. Grey, Black and White are photo studios computed here; Garage and Mountain road are
    // photographs with their real light (Poly Haven, CC0), in the folder Sceneries beside the program (written by
    // packscene, E:\DEV\fm4dev\GameView). Light is linear: a white matt sheet on the ground receives 1. Front = -Z, right = +X.
    internal sealed class GameScenery
    {
        private static readonly string[] Own = { "Grey", "Black", "White", "Garage", "Mountain road" };

        // The car's own game's places too, when its folder is known.
        public static string[] Names(string gameRoot)
        {
            List<string> names = new List<string>(Own);
            names.AddRange(GameHome.Names(gameRoot));
            return names.ToArray();
        }

        private const int StudioWidth = 2048, StudioHeight = 1024;

        public float Exposure = 0.9f;
        public float CaptureHeight = 1.5f;      // the camera's, over the ground
        public float Radius = 12f;              // how far the walls stand

        // How far from the car the eye may go: inside the walls, and where a photograph still looks like a place.
        public float Reach
        {
            get { return (this.Home != null) ? this.Radius * 0.92f : (this.Roof.W == 1f) ? Math.Min(this.Walls.X, this.Walls.Y) * 0.94f : this.HasPhoto ? 11f : 13f; }
        }

        // The model the photograph lies on (GameView.hlsl, Meet), read off the photograph seen from above (E:\DEV\fm4dev\GameView topview).
        public Vector4 Walls, Roof;

        public float Turn;                      // of the panorama round the car, in turns
        public float FloorRough = 0.2f, FloorMirror;
        public Vector3 SunDirection = Vector3.Up;       // towards it
        public Vector3 SunLight;                // irradiance / pi; zero = no sun
        public float SunShare;                  // of the light on the ground, as photographed
        public readonly Vector3[] Harmonics = new Vector3[9];

        public Bitmap Ground, GroundBumps;      // the ground's own picture and relief; null = as photographed
        public float GroundSide = 2f, GroundShare = 1f, GroundRelief = 1f, GroundReach = 14f;      // metres a picture covers, how much of it, ..., how far from the car

        public GameHome Home;                   // one of the game's own places
        public bool Studio;                     // ... lit by a studio computed here, not by itself
        public float Sun;                       // ... the share of its light a sun gives that its pictures do not show
        public float HomeScale = 1f, HomeMost = 60000f;     // its light into ours; the most a texel may mirror (the sun is a light of its own)
        private string name, root;

        // The light round the car, RGB by rows from the top; u = 0 at the front, growing to the right.
        public float[] Light;
        public int LightWidth, LightHeight;
        public float[] Backdrop;                // a studio: the same without its lamps, which the camera does not see

        private List<byte[]> photo;             // JPEG tiles, rows then columns; null = Light is also the picture
        public int PhotoWidth, PhotoHeight, TileSize;

        private static readonly Dictionary<string, GameScenery> made = new Dictionary<string, GameScenery>();

        public bool HasPhoto
        {
            get { return this.photo != null; }
        }

        // What Get would give, when it is already made; null otherwise.
        public static GameScenery Ready(string name, string gameRoot)
        {
            lock (made)
            {
                GameScenery scenery;
                return made.TryGetValue(KeyOf(Known(name), gameRoot), out scenery) ? scenery : null;
            }
        }

        // FH1 and FH2 have places of the same name.
        private static string KeyOf(string name, string gameRoot)
        {
            return GameHome.IsName(name) ? name + "|" + (gameRoot ?? "").ToLowerInvariant() : name;
        }

        // A home screen whose pictures went to the card of a renderer: another renderer, or the same one coming back to it, needs them read again.
        public bool IsSpent
        {
            get { return this.Home != null && this.Home.Spent; }
        }

        public void Forget()
        {
            lock (made)
            {
                GameScenery known;
                string key = KeyOf(this.name, this.root);
                if (made.TryGetValue(key, out known) && known == this)
                {
                    made.Remove(key);
                }
            }
        }

        private static string Known(string name)
        {
            return (Array.IndexOf(Own, name) < 0 && !GameHome.IsName(name)) ? Own[0] : name;
        }

        // Made once, when first chosen: a moment each, not on the window's thread. Throws when a photograph is missing.
        public static GameScenery Get(string name, string gameRoot)
        {
            name = Known(name);
            GameScenery scenery = Ready(name, gameRoot);
            if (scenery == null)
            {
                scenery = new GameScenery();
                scenery.name = name;
                scenery.root = gameRoot;
                switch (name)
                {
                    case "Garage":
                        scenery.Exposure = 0.6f;
                        scenery.CaptureHeight = 1.45f;
                        scenery.Radius = 40f;
                        scenery.Turn = 252f / 360f;                         // the car looks out of the door
                        scenery.Walls = new Vector4(8.55f, 8.3f, 18.4f, 18.1f);
                        scenery.Roof = new Vector4(7.55f, 2.15f, 0f, 1f);
                        scenery.FloorRough = 0.35f;
                        scenery.FloorMirror = 0.25f;
                        scenery.Read("Garage.scenery");
                        scenery.LayGround("Concrete.jpg", "ConcreteRelief.jpg", 2.6f, 1f, 9f);
                        scenery.GroundShare = 0.7f;
                        break;
                    case "Mountain road":
                        scenery.Exposure = 1.1f;
                        scenery.CaptureHeight = 1.5f;
                        scenery.Radius = 70f;
                        scenery.Turn = 321f / 360f;                         // along the road
                        scenery.Walls = new Vector4(4.2f, 4.4f, 0.07f, 0.14f);
                        scenery.Roof = new Vector4(0f, 0f, 0f, 2f);
                        scenery.Read("MountainRoad.scenery");
                        scenery.LayGround("Asphalt.jpg", "AsphaltRelief.jpg", 2.2f, 1.6f, 16f);
                        scenery.GroundShare = 0.3f;
                        break;
                    default:
                        if (GameHome.IsName(name))
                        {
                            scenery.MakeHome();
                        }
                        else
                        {
                            scenery.MakeStudio(name);
                        }
                        break;
                }
                if (scenery.Light != null)
                {
                    scenery.Project();
                }
                lock (made)
                {
                    made[KeyOf(name, gameRoot)] = scenery;
                }
            }
            return scenery;
        }

        // The same scenery for another renderer: a home screen's pictures live on the card only and are read again.
        public GameScenery Fresh()
        {
            if (!this.IsSpent)
            {
                return this;
            }
            this.Forget();
            return Get(this.name, this.root);
        }

        private void MakeHome()
        {
            this.Home = GameHome.Load(this.root, this.name);
            this.CaptureHeight = 1.1f;
            this.Radius = Math.Max(4f, Math.Min(Math.Min(this.Home.Max.X, -this.Home.Min.X), Math.Min(this.Home.Max.Z, -this.Home.Min.Z)));
            this.FloorRough = 0.35f;
            switch (this.name)
            {
                case "The Hangar":
                    this.Exposure = 1f;
                    this.FloorMirror = 0.4f;
                    break;
                case "The Warehouse":
                    this.Exposure = 1.1f;
                    this.FloorMirror = 0.3f;
                    break;
                case "TopGear Studio":
                    this.Exposure = 0.9f;
                    this.FloorRough = 0.2f;
                    this.FloorMirror = 0.5f;
                    break;
                case "The Spotlight":
                    // No photograph: a lit floor in the dark. The light is the black studio's.
                    this.MakeStudio("Black");
                    this.Studio = true;
                    this.Radius = 10f;
                    this.Exposure = 1.5f;
                    this.FloorMirror = 0.4f;
                    this.FloorRough = 0.25f;
                    break;
                case "Autoshow":
                    this.Radius = 12.5f;       // in front of the banners, at 11.8; the hall goes on to 23
                    this.Exposure = 0.9f;
                    this.FloorRough = 0.25f;
                    this.FloorMirror = 0.3f;
                    break;
                case "Paint shop":
                    this.Radius = 6.4f;        // the walls; its model has a shell outside, at 22
                    this.Exposure = 0.5f;
                    this.FloorMirror = 0.2f;
                    break;
                case "Workshop":
                    this.Radius = 7.6f;
                    this.Exposure = 0.8f;
                    this.FloorMirror = 0.2f;
                    break;
                case "Menu track":
                    this.Radius = 13f;
                    this.Exposure = 0.8f;
                    this.FloorRough = 0.6f;
                    this.Sun = 0.6f;
                    break;
                case "Livery room":
                case "White room":
                case "Upgrades room":
                    this.Exposure = 0.8f;
                    this.FloorRough = 0.25f;
                    this.FloorMirror = 0.3f;
                    break;
            }
        }

        private static float Luminance(Vector3 light)
        {
            return Vector3.Dot(light, new Vector3(0.2126f, 0.7152f, 0.0722f));
        }

        // A home screen's light as the renderer found it round the car: how strong it is, and whether a sun stands in it, which
        // becomes a light of its own with a sharp shadow.
        public void Measure(float[] light, int width, int height)
        {
            this.Light = light;
            this.LightWidth = width;
            this.LightHeight = height;
            float ground = 0f, sky = 0f, solid = 0f, peak = 0f;
            Vector3 top = Vector3.Up;
            this.Coarse(delegate(Vector3 d, Vector3 l, float size)
            {
                float one = Luminance(l);
                if (d.Y > 0f)
                {
                    ground += one * d.Y * size / MathHelper.Pi;
                    sky += Math.Min(one, 4f) * size;
                    solid += size;
                    if (one > peak)
                    {
                        peak = one;
                        top = d;
                    }
                }
            });
            float usual = sky / solid * 6f, share = 0f;
            Vector3 strong = Vector3.Zero, way = Vector3.Zero;
            this.Coarse(delegate(Vector3 d, Vector3 l, float size)
            {
                float one = Luminance(l);
                if (one > usual && Vector3.Dot(d, top) > 0.95f)
                {
                    Vector3 over = l * (1f - (usual / one)) * size / MathHelper.Pi;
                    strong += over;
                    way += d * Luminance(over);
                }
            });
            this.HomeScale = 1f / Math.Max(ground, 0.02f);
            if (way != Vector3.Zero)
            {
                way.Normalize();
                share = Luminance(strong) * Math.Max(way.Y, 0f) / ground;
            }
            if (this.Sun > 0f)
            {
                this.HomeScale *= 1f - this.Sun;
                this.SunDirection = this.Home.ToSun;
                this.SunLight = new Vector3(1.03f, 1f, 0.92f) * this.Sun / Math.Max(this.SunDirection.Y, 0.2f);
                this.SunShare = this.Sun;
                share = 0f;
            }
            if (share > 0.08f)
            {
                this.SunDirection = way;
                this.SunLight = strong * this.HomeScale;
                this.SunShare = share;
                this.HomeMost = usual * this.HomeScale * 1.5f;
            }
            for (int i = 0; i < width * height; i++)
            {
                Vector3 l = new Vector3(light[i * 3], light[(i * 3) + 1], light[(i * 3) + 2]);
                float one = Luminance(l), keep = (share > 0.08f && one > usual) ? usual / one : 1f;
                light[i * 3] = l.X * keep * this.HomeScale;
                light[(i * 3) + 1] = l.Y * keep * this.HomeScale;
                light[(i * 3) + 2] = l.Z * keep * this.HomeScale;
            }
            this.Project();
        }

        // ---- photographs ----

        private static string FileOf(string file)
        {
            string path = Path.Combine(Application.StartupPath, "Sceneries", file);
            string instead = AppSettings.Get("GameView.Sceneries", "");
            if (instead.Length > 0)
            {
                path = Path.Combine(instead, file);
            }
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("Sceneries\\" + file + " is missing");
            }
            return path;
        }

        private void LayGround(string file, string relief, float side, float bumps, float reach)
        {
            try
            {
                this.GroundBumps = new Bitmap(FileOf(relief));
                this.Ground = new Bitmap(FileOf(file));
            }
            catch (Exception)
            {
                return;     // plain, or as photographed
            }
            this.GroundSide = side;
            this.GroundRelief = bumps;
            this.GroundReach = reach;
        }

        private void Read(string file)
        {
            using (BinaryReader reader = new BinaryReader(File.OpenRead(FileOf(file))))
            {
                if (reader.ReadInt32() != 0x43535346 || reader.ReadInt32() != 1)
                {
                    throw new InvalidDataException(file + " is not a scenery");
                }
                this.PhotoWidth = reader.ReadInt32();
                this.PhotoHeight = reader.ReadInt32();
                this.TileSize = reader.ReadInt32();
                Vector3 sun = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                this.SunLight = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                this.SunShare = Math.Max(0f, sun.Y) * Vector3.Dot(this.SunLight, new Vector3(0.2126f, 0.7152f, 0.0722f));
                float angle = this.Turn * MathHelper.TwoPi;
                // The shader adds Turn to the panorama's u: what it shows stands that much further to the left.
                this.SunDirection = (sun == Vector3.Zero) ? Vector3.Up : Vector3.TransformNormal(sun, Matrix.CreateRotationY(angle));
                this.LightWidth = reader.ReadInt32();
                this.LightHeight = reader.ReadInt32();
                byte[] packed = reader.ReadBytes(reader.ReadInt32()), texels = new byte[this.LightWidth * this.LightHeight * 4];
                using (DeflateStream unpacked = new DeflateStream(new MemoryStream(packed), CompressionMode.Decompress))
                {
                    for (int at = 0, got; at < texels.Length && (got = unpacked.Read(texels, at, texels.Length - at)) > 0; at += got)
                    {
                    }
                }
                this.Light = new float[this.LightWidth * this.LightHeight * 3];
                for (int i = 0; i < this.LightWidth * this.LightHeight; i++)
                {
                    float scale = (texels[(i * 4) + 3] == 0) ? 0f : (float) Math.Pow(2, texels[(i * 4) + 3] - 136);
                    for (int c = 0; c < 3; c++)
                    {
                        this.Light[(i * 3) + c] = texels[(i * 4) + c] * scale;
                    }
                }
                this.photo = new List<byte[]>();
                for (int i = 0; i < (this.PhotoWidth / this.TileSize) * (this.PhotoHeight / this.TileSize); i++)
                {
                    this.photo.Add(reader.ReadBytes(reader.ReadInt32()));
                }
            }
        }

        // One tile of the photograph as 32-bit BGRA.
        public int[] Tile(int index)
        {
            using (MemoryStream stream = new MemoryStream(this.photo[index]))
            using (Bitmap bitmap = new Bitmap(stream))
            {
                int[] pixels = new int[this.TileSize * this.TileSize];
                BitmapData data = bitmap.LockBits(new System.Drawing.Rectangle(0, 0, this.TileSize, this.TileSize), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
                Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
                bitmap.UnlockBits(data);
                return pixels;
            }
        }

        // ---- studios ----

        private static float Clamp(float value)
        {
            return (value < 0f) ? 0f : (value > 1f) ? 1f : value;
        }

        private static float Step(float from, float to, float value)
        {
            float t = Clamp((value - from) / (to - from));
            return t * t * (3 - (2 * t));
        }

        // 1 inside a rectangle of half sides a, b with a soft border, a little brighter in the middle.
        private static float Box(float x, float y, float a, float b, float edge)
        {
            float inside = (1 - Step(a - edge, a + edge, Math.Abs(x))) * (1 - Step(b - edge, b + edge, Math.Abs(y)));
            return inside * (1.1f - (0.35f * Clamp(((x * x) / (a * a) + (y * y) / (b * b)) * 0.5f)));
        }

        // What one look costs: the room (walls and floor, lit as the scenery asks) and the lamps, apart.
        private struct Room
        {
            public float Floor, FloorFar, Wall, WallHigh, Ceiling;
            public float Roof, Strips, Fill;            // the lamps, one against the other
            public float Seen;                          // how bright the eye finds them, against their light
            public Vector3 Tone;
        }

        private static float RoomLight(Room room, Vector3 d, float height)
        {
            if (d.Y < 0)
            {
                float out0 = height * (float) Math.Sqrt(Math.Max(0f, 1 - (d.Y * d.Y))) / Math.Max(-d.Y, 1e-4f);
                return MathHelper.Lerp(room.FloorFar, room.Floor, (float) Math.Exp(-out0 * out0 / 26f));
            }
            float wall = MathHelper.Lerp(room.FloorFar, room.Wall, Step(0f, 0.10f, d.Y));
            wall = MathHelper.Lerp(wall, room.WallHigh, Step(0.06f, 0.5f, d.Y));
            return MathHelper.Lerp(wall, room.Ceiling, Step(0.45f, 0.75f, d.Y));
        }

        private static float Lamps(Room room, Vector3 d)
        {
            float light = 0;
            if (d.Y > 0.02f)
            {
                // A long soft box over the car, a narrow one on each side of it.
                const float Roof = 3.4f;
                float x = d.X / d.Y * Roof, z = d.Z / d.Y * Roof;
                light += room.Roof * Box(x, z, 1.0f, 3.3f, 0.12f);
                light += room.Roof * 0.55f * (Box(x - 2.7f, z, 0.28f, 3.6f, 0.08f) + Box(x + 2.7f, z, 0.28f, 3.6f, 0.08f));
            }
            if (Math.Abs(d.X) > 0.05f)
            {
                float far = 5.5f / Math.Abs(d.X);       // low strips along the car's sides
                light += room.Strips * Box(d.Z * far, (d.Y * far) - 1.05f, 3.8f, 0.6f, 0.2f);
            }
            if (Math.Abs(d.Z) > 0.05f)
            {
                float far = 7f / Math.Abs(d.Z);
                light += room.Fill * Box(d.X * far, (d.Y * far) - 1.9f, 1.9f, 0.9f, 0.25f);
            }
            return light;
        }

        private void MakeStudio(string name)
        {
            Room room = new Room();
            room.Tone = Vector3.One;
            room.Roof = 1f;
            room.Seen = (name == "White") ? 0f : 0.12f;
            this.Radius = 9f;
            this.CaptureHeight = 1.2f;
            this.Exposure = 0.95f;
            if (name == "Black")
            {
                room.Floor = 0.022f;
                room.FloorFar = 0.004f;
                room.Wall = 0.004f;
                room.WallHigh = 0.004f;
                room.Ceiling = 0.003f;
                room.Strips = 0.5f;
                room.Fill = 0.22f;
                this.FloorRough = 0.10f;
                this.FloorMirror = 0.75f;
            }
            else if (name == "White")
            {
                room.Floor = 0.80f;
                room.FloorFar = 0.74f;
                room.Wall = 0.74f;
                room.WallHigh = 0.62f;
                room.Ceiling = 0.16f;
                room.Strips = 0.25f;
                room.Fill = 0.15f;
                this.FloorRough = 0.16f;
                this.FloorMirror = 0.45f;
            }
            else
            {
                room.Floor = 0.27f;
                room.FloorFar = 0.19f;
                room.Wall = 0.21f;
                room.WallHigh = 0.10f;
                room.Ceiling = 0.03f;
                room.Strips = 0.75f;
                room.Fill = 0.45f;
                room.Tone = new Vector3(1f, 1f, 0.985f);
                this.FloorRough = 0.16f;
                this.FloorMirror = 0.5f;
            }
            if (this.Home == null)
            {
                this.LayGround("Concrete.jpg", "ConcreteRelief.jpg", 4.4f, 0.6f, 40f);
                this.GroundShare = 0.6f;
            }
            this.LightWidth = StudioWidth;
            this.LightHeight = StudioHeight;
            float[] walls = new float[StudioWidth * StudioHeight], lamps = new float[walls.Length];
            double[] wallSum = new double[StudioHeight], lampSum = new double[StudioHeight];
            Parallel.For(0, StudioHeight, delegate(int y)
            {
                for (int x = 0; x < StudioWidth; x++)
                {
                    float size;
                    Vector3 d = Direction(x, y, StudioWidth, StudioHeight, out size);
                    walls[(y * StudioWidth) + x] = RoomLight(room, d, this.CaptureHeight);
                    lamps[(y * StudioWidth) + x] = Lamps(room, d);
                    if (d.Y > 0)
                    {
                        wallSum[y] += walls[(y * StudioWidth) + x] * d.Y * size;
                        lampSum[y] += lamps[(y * StudioWidth) + x] * d.Y * size;
                    }
                }
            });
            double fromWalls = 0, fromLamps = 0;
            for (int y = 0; y < StudioHeight; y++)
            {
                fromWalls += wallSum[y] / Math.PI;
                fromLamps += lampSum[y] / Math.PI;
            }
            // The lamps give what the walls leave missing to 1.
            float strength = (float) (Math.Max(0.2, 1 - fromWalls) / fromLamps);
            this.Light = new float[walls.Length * 3];
            this.Backdrop = new float[walls.Length * 3];
            Parallel.For(0, walls.Length, delegate(int i)
            {
                Vector3 wall = room.Tone * walls[i], all = wall + (new Vector3(1f, 0.985f, 0.96f) * (lamps[i] * strength));
                if (name == "White")
                {
                    wall = Vector3.Max(wall, room.Tone * 0.6f);     // the ceiling is dark in the paint only
                }
                wall += new Vector3(1f, 0.985f, 0.96f) * Math.Min(1.5f, lamps[i] * strength * room.Seen);      // the soft boxes hang there to be seen
                this.Backdrop[i * 3] = wall.X;
                this.Backdrop[(i * 3) + 1] = wall.Y;
                this.Backdrop[(i * 3) + 2] = wall.Z;
                this.Light[i * 3] = all.X;
                this.Light[(i * 3) + 1] = all.Y;
                this.Light[(i * 3) + 2] = all.Z;
            });
        }

        // ---- the light in numbers ----

        // The direction of a texel of the panorama before Turn; size = its solid angle.
        private static Vector3 Direction(int x, int y, int width, int height, out float size)
        {
            double polar = Math.PI * (y + 0.5) / height, round = MathHelper.TwoPi * (x + 0.5) / width;
            size = (float) (MathHelper.TwoPi / width * Math.PI / height * Math.Sin(polar));
            return new Vector3((float) (Math.Sin(polar) * Math.Sin(round)), (float) Math.Cos(polar), (float) (-Math.Sin(polar) * Math.Cos(round)));
        }

        // Averages of 8 x 8 texels, turned as the car sees them.
        private void Coarse(Action<Vector3, Vector3, float> give)
        {
            int step = this.LightWidth / 256;
            Matrix turn = Matrix.CreateRotationY(this.Turn * MathHelper.TwoPi);
            for (int y = 0; y < this.LightHeight / step; y++)
            {
                for (int x = 0; x < 256; x++)
                {
                    Vector3 sum = Vector3.Zero;
                    for (int j = 0; j < step; j++)
                    {
                        for (int i = 0; i < step; i++)
                        {
                            int at = ((((y * step) + j) * this.LightWidth) + (x * step) + i) * 3;
                            sum += new Vector3(this.Light[at], this.Light[at + 1], this.Light[at + 2]);
                        }
                    }
                    float size;
                    Vector3 d = Direction(x, y, 256, this.LightHeight / step, out size);
                    give(Vector3.TransformNormal(d, turn), sum / (step * step), size);
                }
            }
        }

        // The light a matt surface receives, in nine numbers (Ramamoorthi and Hanrahan), divided by pi.
        private void Project()
        {
            double[] scale = { 0.282095, 0.488603, 0.488603, 0.488603, 1.092548, 1.092548, 0.315392, 1.092548, 0.546274 };
            double[] band = { 1, 2.0 / 3, 2.0 / 3, 2.0 / 3, 0.25, 0.25, 0.25, 0.25, 0.25 };
            this.Coarse(delegate(Vector3 d, Vector3 light, float size)
            {
                double[] basis = { 1, d.Y, d.Z, d.X, d.X * d.Y, d.Y * d.Z, (3 * d.Z * d.Z) - 1, d.X * d.Z, (d.X * d.X) - (d.Y * d.Y) };
                for (int k = 0; k < 9; k++)
                {
                    this.Harmonics[k] += light * (float) (basis[k] * size * scale[k] * scale[k] * band[k]);
                }
            });
        }

        // Directions the light of the ground comes from, each with the same share of it. The sun is not among them.
        public Vector3[] GroundDirections(int count)
        {
            List<Vector3> directions = new List<Vector3>();
            List<float> sums = new List<float>();
            float sum = 0;
            this.Coarse(delegate(Vector3 d, Vector3 light, float size)
            {
                if (d.Y > 0.06f)
                {
                    sum += Vector3.Dot(light, new Vector3(0.2126f, 0.7152f, 0.0722f)) * d.Y * size;
                    directions.Add(d);
                    sums.Add(sum);
                }
            });
            Vector3[] result = new Vector3[count];
            Random random = new Random(4);
            for (int i = 0; i < count; i++)
            {
                int at = sums.BinarySearch((float) (i + random.NextDouble()) / count * sum);
                result[i] = directions[Math.Min(directions.Count - 1, (at < 0) ? ~at : at)];
            }
            // Any first few of them are a fair choice too.
            for (int i = count - 1; i > 0; i--)
            {
                int j = random.Next(i + 1);
                Vector3 other = result[i];
                result[i] = result[j];
                result[j] = other;
            }
            return result;
        }
    }
}
