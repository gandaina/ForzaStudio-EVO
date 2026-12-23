namespace ForzaStudio
{
    using Microsoft.Xna.Framework;
    using SharpDX.Mathematics.Interop;
    using System;
    using System.Collections.Generic;
    using System.Drawing.Imaging;
    using System.Runtime.InteropServices;
    using Bitmap = System.Drawing.Bitmap;
    using D3D = SharpDX.Direct3D11;
    using DXGI = SharpDX.DXGI;

    // The Game view's renderer, Direct3D 11 (user 2026-12-16: "se usi XNA passa a D3D"); the shaders are in GameView.hlsl. The light
    // is the scenery's own panorama: in nine numbers for matt surfaces, in a cube filtered by roughness for what shines, the
    // picture itself for lacquer and glass. The sun has a shadow map; the rest of the light a map of what the car hides from the
    // ground. Colours stay in 16-bit floats until the tone is made. A picture that stands still is drawn again and again, each
    // time moved by part of a pixel, and averaged: soft shadows and edges come out clean. XNA is used here for its vectors only.
    // This file: what is drawn and the frame. GameRenderer.Device.cs: device, states, targets, scenery textures.
    internal sealed partial class GameRenderer : IDisposable
    {
        private const int SunSize = 4096, FloorSize = 1024, CubeSize = 512, CubeLevels = 7, MirroredSize = 256, MostDirections = 128;
        private const int StillFrames = 48;
        private const float FloorHalf = 7f;

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        private unsafe struct FrameData
        {
            public Matrix ViewProjection, InverseViewProjection, LampMatrix;
            public Vector3 Eye; public float Exposure;
            public Vector3 SunDirection; public float PanoramaWidth;
            public Vector3 SunLight; public float PanoramaEncoded;
            public Vector3 Capture; public float Radius;
            public float Ground, Turn, FloorRough, FloorMirror;
            public Vector2 FloorMiddle; public float FloorHalf, Noise;
            public Vector2 Size; public float HasBackdrop, Blur;
            public fixed float Harmonics[36];
            public fixed float Directions[MostDirections * 4];
            public Vector4 Laid;
            public Vector4 Walls, Roof;
            public fixed float LampAt[16];
            public fixed float LampWay[16];
            public fixed float LampLight[16];
        }

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        private struct ItemData
        {
            public Matrix World;
            public Vector3 Paint; public float HasPaint;
            public Vector3 Tint; public float Glow;
            public Vector4 Surface, Uv, Has, Glass, TwoTone, MetalTone, ToneShape, Extra, Second, Base, Emit;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        private struct Vertex
        {
            public Vector3 Position;
            public Vector3 Normal;
            public Vector2 Uv0;
            public Vector2 Uv1;
            public Vector4 Baked;
            public const int Size = 56;
        }

        internal sealed class Item
        {
            public ForzaMesh Mesh;
            public GameMaterial Material;
            public D3D.Buffer Vertices, Indices;
            public int Count;
            public Vector3 Middle;
            public Vector3 Min, Max;
        }

        private readonly List<Item> items = new List<Item>();
        private readonly Dictionary<KeyValuePair<GamePicture, bool>, D3D.ShaderResourceView> textures = new Dictionary<KeyValuePair<GamePicture, bool>, D3D.ShaderResourceView>();
        private D3D.Buffer casters;                 // every solid triangle of the car where it stands, for the shadows
        private int castersCount, castersRoom;
        private bool castersStale = true, sunStale = true;
        private int floorDirections;                // how many the floor's map was made with; 0 = to be made

        private FrameData frame;
        private Vector3 centre;                     // of the car
        private float radius = 3f;
        private int frames;                         // averaged in the still picture

        public Vector3 Paint = new Vector3(0.26f);  // linear: the car's colour
        public float Brighter = 1f;                 // the interior alone, without the daylight its windows let in
        private float ground;
        private Vector2 middle;

        // ---- what is drawn ----

        public void Clear()
        {
            foreach (Item item in this.items)
            {
                item.Vertices.Dispose();
                item.Indices.Dispose();
            }
            this.items.Clear();
            this.Moved();
        }

        // ---- the lamps ----

        private bool headLamps, brakeLamps;

        public void SetLamps(bool head, bool brake)
        {
            if (head != this.headLamps || brake != this.brakeLamps)
            {
                this.headLamps = head;
                this.brakeLamps = brake;
                this.frames = 0;
            }
        }

        // 0 = off.
        private float LampOn(GameMaterial m)
        {
            switch (m.Lamp)
            {
                case GameLamp.Brake:
                    return this.brakeLamps ? 1f : (m.LampBoth && this.headLamps) ? 0.25f : 0f;
                case GameLamp.Tail:
                    return this.headLamps ? 0.35f : 0f;
                case GameLamp.Head:
                    return this.headLamps ? 1f : 0f;
                default:
                    return 0f;
            }
        }

        // The lamps that are on throw light on the ground: one for each side of the car, where their meshes are.
        private unsafe void SetLampLights()
        {
            Vector3[] low = new Vector3[4], high = new Vector3[4], colour = new Vector3[4];
            float[] strong = new float[4];
            foreach (Item item in this.items)
            {
                float on = this.LampOn(item.Material);
                if (on <= 0f)
                {
                    continue;
                }
                bool head = item.Material.Lamp == GameLamp.Head;
                Vector3 hue = item.Material.LampColour;
                if (head ? hue.Z < hue.X * 0.3f : hue.Y > hue.X * 0.5f)
                {
                    continue;       // side markers, number plate lamps: too weak to reach the ground
                }
                Matrix world = item.Mesh.PreviewTransform;
                Vector3 min = Vector3.Transform(item.Min, world), max = Vector3.Transform(item.Max, world);
                for (int side = 0; side < 2; side++)
                {
                    // One mesh may hold both lamps of the car.
                    bool wide = max.X - min.X > 0.8f && min.X < this.middle.X - 0.2f && max.X > this.middle.X + 0.2f;
                    if (!wide && ((min.X + max.X) * 0.5f > this.middle.X) != (side == 1))
                    {
                        continue;
                    }
                    Vector3 from = min, to = max;
                    if (wide)
                    {
                        float edge = Math.Min(0.35f, (max.X - min.X) * 0.25f);
                        from.X = (side == 1) ? max.X - edge : min.X;
                        to.X = (side == 1) ? max.X : min.X + edge;
                    }
                    int i = (head ? 2 : 0) + side;
                    low[i] = (strong[i] > 0f) ? Vector3.Min(low[i], from) : from;
                    high[i] = (strong[i] > 0f) ? Vector3.Max(high[i], to) : to;
                    if (on > strong[i])
                    {
                        strong[i] = on;
                        colour[i] = item.Material.LampColour;
                    }
                }
            }
            fixed (float* at = this.frame.LampAt, way = this.frame.LampWay, light = this.frame.LampLight)
            {
                for (int i = 0; i < 4; i++)
                {
                    bool head = i >= 2;
                    Vector3 place = (low[i] + high[i]) * 0.5f;
                    place.Z = head ? low[i].Z - 0.05f : high[i].Z + 0.05f;
                    Vector3 to = head ? Vector3.Normalize(new Vector3(0f, -0.07f, -1f)) : Vector3.Normalize(new Vector3(0f, -0.25f, 1f));
                    float most = Math.Max(0.001f, Math.Max(colour[i].X, Math.Max(colour[i].Y, colour[i].Z)));
                    at[i * 4] = place.X;
                    at[(i * 4) + 1] = place.Y;
                    at[(i * 4) + 2] = place.Z;
                    at[(i * 4) + 3] = head ? 0.83f : 0f;
                    way[i * 4] = to.X;
                    way[(i * 4) + 1] = to.Y;
                    way[(i * 4) + 2] = to.Z;
                    way[(i * 4) + 3] = strong[i] * (head ? 70f : 0.35f);
                    light[i * 4] = colour[i].X / most;
                    light[(i * 4) + 1] = colour[i].Y / most;
                    light[(i * 4) + 2] = colour[i].Z / most;
                    light[(i * 4) + 3] = 0f;
                }
            }
        }

        // The bitmaps are about to be disposed (files read again).
        public void ForgetTextures()
        {
            foreach (D3D.ShaderResourceView texture in this.textures.Values)
            {
                texture.Dispose();
            }
            this.textures.Clear();
        }

        // baked: the vertices' SH0 (level, direction); null = open to the light on the side they face.
        public void Add(ForzaMesh mesh, GameMaterial material, Vector4[] baked)
        {
            if (mesh.Vertices.Length == 0 || mesh.Indices.Length < 3)
            {
                return;
            }
            this.items.Add(this.Make(mesh, material, baked));
            this.Moved();
        }

        // The editor keeps the items itself and says which are on show.
        public void Show(List<Item> wanted)
        {
            this.items.Clear();
            this.items.AddRange(wanted);
            this.Moved();
        }

        public static void Release(Item item)
        {
            Free(item.Vertices);
            Free(item.Indices);
        }

        public Item Make(ForzaMesh mesh, GameMaterial material, Vector4[] baked)
        {
            Vertex[] vertices = new Vertex[mesh.Vertices.Length];
            Vector3 min = new Vector3(float.MaxValue), max = new Vector3(float.MinValue);
            for (int i = 0; i < vertices.Length; i++)
            {
                ForzaVertex from = mesh.Vertices[i];
                vertices[i].Position = from.position;
                vertices[i].Normal = from.normal;
                // Parsed UVs are bottom-up (ForzaMesh.Draw).
                vertices[i].Uv0 = new Vector2(from.texture0.X, 1f - from.texture0.Y);
                vertices[i].Uv1 = new Vector2(from.texture1.X, 1f - from.texture1.Y);
                vertices[i].Baked = (baked != null) ? baked[i] : new Vector4(0.7f, from.normal.X * 0.6f, from.normal.Y * 0.6f, from.normal.Z * 0.6f);
                min = Vector3.Min(min, from.position);
                max = Vector3.Max(max, from.position);
            }
            if (mesh.PreviewVertices != null)
            {
                foreach (int i in mesh.PreviewVertices)     // points being dragged in the MESH tab
                {
                    vertices[i].Position = Vector3.Transform(vertices[i].Position, mesh.PreviewVertexMatrix);
                }
            }
            Item item = new Item();
            item.Min = min;
            item.Max = max;
            item.Mesh = mesh;
            item.Material = material;
            item.Middle = (min + max) * 0.5f;
            item.Count = mesh.Indices.Length / 3 * 3;
            item.Vertices = D3D.Buffer.Create(this.device, D3D.BindFlags.VertexBuffer, vertices);
            item.Indices = D3D.Buffer.Create(this.device, D3D.BindFlags.IndexBuffer, mesh.Indices);
            return item;
        }

        // A part was moved (Mesh.PreviewTransform): its shadow moves too.
        public void Moved()
        {
            this.castersStale = true;
            this.frames = 0;
        }

        // The ground is at this height, the car's middle over this point of it.
        public void SetGround(float height, Vector2 under)
        {
            this.ground = height;
            this.middle = under;
            this.Moved();
        }

        private void MakeCasters()
        {
            this.castersStale = false;
            this.sunStale = true;
            this.floorDirections = 0;
            int count = 0;
            foreach (Item item in this.items)
            {
                count += item.Material.Blended ? 0 : item.Count;
            }
            this.castersCount = count;
            if (count == 0)
            {
                return;
            }
            Vector3[] points = new Vector3[count];
            Vector3 min = new Vector3(float.MaxValue), max = new Vector3(float.MinValue);
            int at = 0;
            foreach (Item item in this.items)
            {
                if (item.Material.Blended)
                {
                    continue;
                }
                ForzaVertex[] vertices = item.Mesh.Vertices;
                Vector3[] placed = new Vector3[vertices.Length];
                Matrix world = item.Mesh.PreviewTransform;
                for (int i = 0; i < placed.Length; i++)
                {
                    placed[i] = Vector3.Transform(vertices[i].position, world);
                    min = Vector3.Min(min, placed[i]);
                    max = Vector3.Max(max, placed[i]);
                }
                for (int i = 0; i < item.Count; i++)
                {
                    points[at++] = placed[item.Mesh.Indices[i]];
                }
            }
            this.centre = (min + max) * 0.5f;
            this.radius = Math.Max(0.2f, Math.Min(8f, (max - min).Length() * 0.5f));
            if (this.casters == null || this.castersRoom < count)
            {
                Free(this.casters);
                this.casters = D3D.Buffer.Create(this.device, D3D.BindFlags.VertexBuffer, points);
                this.castersRoom = count;
            }
            else
            {
                this.context.UpdateSubresource(points, this.casters, 0, 0, 0, new D3D.ResourceRegion(0, 0, 0, count * 12, 1, 1));
            }
        }

        private D3D.ShaderResourceView TextureOf(GamePicture image, bool colours, D3D.ShaderResourceView none)
        {
            if (image == null)
            {
                return none;
            }
            KeyValuePair<GamePicture, bool> key = new KeyValuePair<GamePicture, bool>(image, colours);
            D3D.ShaderResourceView view;
            if (!this.textures.TryGetValue(key, out view))
            {
                view = (image.File != null) ? this.Decode(image, colours) : this.Upload(image.Image, colours);
                this.textures[key] = view;
            }
            return view;
        }

        private D3D.ShaderResourceView Upload(Bitmap image, bool colours)
        {
            DXGI.Format format = colours ? DXGI.Format.B8G8R8A8_UNorm_SRgb : DXGI.Format.B8G8R8A8_UNorm;
            using (D3D.Texture2D texture = new D3D.Texture2D(this.device, Describe(image.Width, image.Height, format, 0, 1, D3D.BindFlags.RenderTarget | D3D.BindFlags.ShaderResource)))
            {
                BitmapData data = image.LockBits(new System.Drawing.Rectangle(0, 0, image.Width, image.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                this.context.UpdateSubresource(texture, 0, null, data.Scan0, data.Stride, 0);
                image.UnlockBits(data);
                D3D.ShaderResourceView view = new D3D.ShaderResourceView(this.device, texture);
                this.context.GenerateMips(view);
                return view;
            }
        }

        // ---- a frame ----

        private void Unbind()
        {
            this.context.PixelShader.SetShaderResources(0, new D3D.ShaderResourceView[15]);
        }

        // Ready to draw a picture over the whole target.
        private void Full(D3D.PixelShader shader)
        {
            this.context.InputAssembler.InputLayout = null;
            this.context.InputAssembler.PrimitiveTopology = SharpDX.Direct3D.PrimitiveTopology.TriangleList;
            this.context.VertexShader.Set(this.fullVs);
            this.context.PixelShader.Set(shader);
            this.context.Rasterizer.State = this.cullNone;
            this.context.OutputMerger.SetDepthStencilState(this.depthOff);
            this.context.OutputMerger.SetBlendState(this.opaque);
        }

        private void SendFrame()
        {
            this.context.UpdateSubresource(ref this.frame, this.frameBuffer);
        }

        private static float Halton(int index, int by)
        {
            float result = 0f, share = 1f;
            for (; index > 0; index /= by)
            {
                share /= by;
                result += share * (index % by);
            }
            return result;
        }

        // The still picture can still get better: draw again with moved = false.
        public bool Unfinished
        {
            get { return this.scenery != null && this.frames < StillFrames; }
        }

        // moved: the camera or the car's look is not what it was; otherwise this frame is averaged with those before.
        public void Draw(Camera camera, bool moved)
        {
            if (this.gpu.Dead)
            {
                throw new InvalidOperationException("the graphics device was made again");
            }
            if (this.scenery == null)
            {
                return;
            }
            if (moved)
            {
                this.frames = 0;
            }
            if (this.castersStale)
            {
                this.MakeCasters();
            }
            // A few directions while something moves, all of them for the still picture.
            int wanted = (this.frames < 2) ? 32 : MostDirections;
            bool better = this.floorDirections < wanted;
            if (better && wanted == MostDirections)
            {
                this.frames = 0;
            }
            this.Bring();
            this.SetStates();
            this.SetFrame(camera);
            this.SetLamp();
            this.SetLampLights();
            this.SendFrame();
            this.DrawSunMap();
            if (better)
            {
                this.DrawFloorMap(wanted);
            }
            this.frame.Blur = 1f / (this.frames + 1);
            this.SendFrame();
            if (this.scenery.FloorMirror > 0 && camera.EyePosition.Y > this.ground)
            {
                this.DrawMirror(camera);
            }
            else
            {
                this.context.ClearRenderTargetView(this.mirror.Draw, new RawColor4(0, 0, 0, 0));
            }
            this.context.Rasterizer.SetViewport(0, 0, this.width, this.height);
            this.context.OutputMerger.SetTargets(this.depth.Depth, this.colour.Draw);
            this.context.ClearDepthStencilView(this.depth.Depth, D3D.DepthStencilClearFlags.Depth, 1f, 0);
            this.BindLight();
            this.context.PixelShader.SetShaderResource(7, this.mirror.Read);
            this.context.PixelShader.SetShaderResource(8, this.mirrorHeight.Read);
            if (this.home.Count > 0)
            {
                this.context.ClearRenderTargetView(this.colour.Draw, this.Haze(this.scenery.HomeScale));
                this.DrawHome(false, this.scenery.HomeScale, 60000f);
                this.BindLight();
            }
            else
            {
                this.Full(this.sceneryPs);
                this.context.PixelShader.SetShaderResources(12, this.laid ?? this.white, this.laidRelief ?? this.flat);
                this.context.Draw(3, 0);
            }
            this.DrawCar(camera);
            this.context.OutputMerger.ResetTargets();
            this.Unbind();
            this.Finish();
        }

        private unsafe void SetFrame(Camera camera)
        {
            Matrix projection = camera.Projection;
            if (this.scenery.Home != null && this.scenery.Home.Haze != Vector3.Zero && projection.M34 == -1f)
            {
                // Mountains at 2 km: from 5 cm on, 1 cm leaves too little depth for them.
                float far = projection.M43 / (1f + projection.M33);
                projection.M33 = far / (0.05f - far);
                projection.M43 = 0.05f * projection.M33;
            }
            if (this.frames > 0)
            {
                // Part of a pixel aside, another part every frame.
                projection *= Matrix.CreateTranslation((Halton(this.frames, 2) - 0.5f) * 2 / this.width, (Halton(this.frames, 3) - 0.5f) * 2 / this.height, 0f);
            }
            this.frame.ViewProjection = camera.View * projection;
            this.frame.InverseViewProjection = Matrix.Invert(this.frame.ViewProjection);
            this.frame.Eye = camera.EyePosition;
            this.frame.Exposure = this.scenery.Exposure * this.Brighter;
            this.frame.SunDirection = this.scenery.SunDirection;
            this.frame.SunLight = this.scenery.SunLight;
            this.frame.PanoramaWidth = this.scenery.HasPhoto ? this.scenery.PhotoWidth : (this.scenery.Home != null && !this.scenery.Studio) ? HomeRound : this.scenery.LightWidth;
            this.frame.PanoramaEncoded = this.scenery.HasPhoto ? 1f : 0f;
            this.frame.HasBackdrop = (this.backdrop != null) ? 1f : 0f;
            this.frame.Capture = new Vector3(this.middle.X, this.ground + this.scenery.CaptureHeight, this.middle.Y);
            this.frame.Radius = Math.Max(this.scenery.Radius, Vector3.Distance(camera.EyePosition, this.frame.Capture) * 1.1f);
            this.frame.Ground = this.ground;
            this.frame.Turn = this.scenery.Turn;
            this.frame.FloorRough = this.scenery.FloorRough;
            this.frame.FloorMirror = this.scenery.FloorMirror;
            this.frame.FloorMiddle = this.middle;
            this.frame.FloorHalf = FloorHalf;
            this.frame.Noise = (this.frames * 0.61803399f) % 1f;
            this.frame.Laid = (this.laid != null) ? new Vector4(1f / this.scenery.GroundSide, this.scenery.GroundShare, this.scenery.GroundRelief, this.scenery.GroundReach) : Vector4.Zero;
            this.frame.Walls = this.scenery.Walls;
            this.frame.Roof = this.scenery.Roof;
            this.frame.Size = new Vector2(this.width, this.height);
            fixed (float* to = this.frame.Harmonics)
            {
                for (int i = 0; i < 9; i++)
                {
                    to[i * 4] = this.scenery.Harmonics[i].X;
                    to[(i * 4) + 1] = this.scenery.Harmonics[i].Y;
                    to[(i * 4) + 2] = this.scenery.Harmonics[i].Z;
                }
                to[3] = this.scenery.SunShare;
            }
        }

        private void SetLamp()
        {
            Vector3 to = this.scenery.SunDirection;
            Matrix view = Matrix.CreateLookAt(this.centre + (to * (this.radius + 1f)), this.centre, (Math.Abs(to.Y) > 0.95f) ? Vector3.UnitZ : Vector3.Up);
            // Deep enough for the ground where a low sun lays the car's shadow.
            this.frame.LampMatrix = view * Matrix.CreateOrthographic(this.radius * 2f, this.radius * 2f, 0.1f, (this.radius * 2f) + 20f);
        }

        private void BindCasters(D3D.VertexShader shader)
        {
            this.context.InputAssembler.InputLayout = this.pointLayout;
            this.context.InputAssembler.PrimitiveTopology = SharpDX.Direct3D.PrimitiveTopology.TriangleList;
            this.context.InputAssembler.SetVertexBuffers(0, new D3D.VertexBufferBinding(this.casters, 12, 0));
            this.context.VertexShader.Set(shader);
        }

        private void DrawSunMap()
        {
            if (!this.sunStale || this.scenery.SunLight == Vector3.Zero)
            {
                return;
            }
            this.sunStale = false;
            this.Unbind();
            this.context.ClearDepthStencilView(this.sunMap.Depth, D3D.DepthStencilClearFlags.Depth, 1f, 0);
            if (this.castersCount == 0)
            {
                return;
            }
            this.BindCasters(this.sunVs);
            this.context.PixelShader.Set(null);
            this.context.Rasterizer.State = this.sunRaster;
            this.context.Rasterizer.SetViewport(0, 0, SunSize, SunSize);
            this.context.OutputMerger.SetTargets(this.sunMap.Depth);
            this.context.OutputMerger.SetDepthStencilState(this.depthOn);
            this.context.Draw(this.castersCount, 0);
            this.context.OutputMerger.ResetTargets();
        }

        // What the car hides from the ground, direction by direction (CastVS): 0 = nothing, 1 = all the light.
        private unsafe void DrawFloorMap(int count)
        {
            this.floorDirections = count;
            this.Unbind();
            this.context.ClearRenderTargetView(this.floorMap.Draw, new RawColor4(0f, 0f, 0f, 0f));
            if (this.castersCount == 0)
            {
                return;
            }
            fixed (float* to = this.frame.Directions)
            {
                for (int i = 0; i < count; i++)
                {
                    to[i * 4] = this.directions[i].X;
                    to[(i * 4) + 1] = this.directions[i].Y;
                    to[(i * 4) + 2] = this.directions[i].Z;
                    to[(i * 4) + 3] = 1f - ((i + 1f) / (count + 1f));
                }
            }
            this.frame.Blur = 1f / count;
            this.SendFrame();
            using (Target order = this.DepthTarget(FloorSize, FloorSize, 1))
            {
                this.context.ClearDepthStencilView(order.Depth, D3D.DepthStencilClearFlags.Depth, 1f, 0);
                this.BindCasters(this.castVs);
                this.context.PixelShader.Set(this.castPs);
                this.context.Rasterizer.State = this.cullNone;
                this.context.Rasterizer.SetViewport(0, 0, FloorSize, FloorSize);
                this.context.OutputMerger.SetTargets(order.Depth, this.floorMap.Draw);
                this.context.OutputMerger.SetDepthStencilState(this.depthOn);
                this.context.OutputMerger.SetBlendState(this.add);
                this.context.DrawInstanced(this.castersCount, count, 0, 0);
                this.context.OutputMerger.ResetTargets();
            }
        }

        private void BindLight()
        {
            this.context.PixelShader.SetShaderResource(2, this.mirrored.Read);
            this.context.PixelShader.SetShaderResource(3, this.panorama);
            this.context.PixelShader.SetShaderResource(4, this.backdrop);
            this.context.PixelShader.SetShaderResource(5, this.sunMap.Read);
            this.context.PixelShader.SetShaderResource(6, this.floorMap.Read);
        }

        // The car seen from under the floor, where the eye's own mirror image stands.
        private void DrawMirror(Camera camera)
        {
            FrameData kept = this.frame;
            Vector3 eye = camera.EyePosition;
            this.frame.Eye = new Vector3(eye.X, (2 * this.ground) - eye.Y, eye.Z);
            this.frame.ViewProjection = Matrix.CreateReflection(new Plane(Vector3.Up, -this.ground)) * this.frame.ViewProjection;
            this.SendFrame();
            this.Unbind();
            this.context.ClearRenderTargetView(this.mirror.Draw, new RawColor4(0, 0, 0, 0));
            this.context.ClearRenderTargetView(this.mirrorHeight.Draw, new RawColor4(0, 0, 0, 0));
            this.context.ClearDepthStencilView(this.mirrorDepth.Depth, D3D.DepthStencilClearFlags.Depth, 1f, 0);
            this.context.Rasterizer.SetViewport(0, 0, this.width, this.height);
            this.context.OutputMerger.SetTargets(this.mirrorDepth.Depth, this.mirror.Draw, this.mirrorHeight.Draw);
            this.context.OutputMerger.SetBlendState(this.opaque);
            this.context.OutputMerger.SetDepthStencilState(this.depthOn);
            this.context.PixelShader.Set(this.mirrorPs);
            this.BeginItems();
            foreach (Item item in this.items)
            {
                if (!item.Material.Blended || item.Material.Cutout)
                {
                    this.DrawItem(item, this.cullMirrored);
                }
            }
            this.context.OutputMerger.ResetTargets();
            this.frame = kept;
            this.SendFrame();
        }

        private void BeginItems()
        {
            this.BindLight();
            this.context.InputAssembler.InputLayout = this.carLayout;
            this.context.InputAssembler.PrimitiveTopology = SharpDX.Direct3D.PrimitiveTopology.TriangleList;
            this.context.VertexShader.Set(this.carVs);
        }

        private void DrawCar(Camera camera)
        {
            this.context.PixelShader.SetShaderResources(7, (D3D.ShaderResourceView) null, null);
            this.BeginItems();
            this.context.PixelShader.Set(this.carPs);
            this.context.OutputMerger.SetBlendState(this.opaque);
            this.context.OutputMerger.SetDepthStencilState(this.depthOn);
            List<Item> glass = new List<Item>();
            foreach (Item item in this.items)
            {
                if (!item.Material.Blended)
                {
                    this.DrawItem(item, this.BothSides ? this.cullNone : this.cullBack);
                }
                else if (!item.Material.Cutout)
                {
                    glass.Add(item);
                }
            }
            this.context.PixelShader.Set(this.cutPs);
            this.context.OutputMerger.SetBlendState(this.cover);
            foreach (Item item in this.items)
            {
                if (item.Material.Blended && item.Material.Cutout)
                {
                    this.DrawItem(item, this.BothSides ? this.cullNone : this.cullBack);
                }
            }
            this.context.PixelShader.Set(this.glassPs);
            this.context.OutputMerger.SetBlendState(this.through);
            this.context.OutputMerger.SetDepthStencilState(this.depthRead);
            Vector3 eye = camera.EyePosition;
            glass.Sort(delegate(Item a, Item b)
            {
                float near = Vector3.DistanceSquared(Vector3.Transform(a.Middle, a.Mesh.PreviewTransform), eye);
                return Vector3.DistanceSquared(Vector3.Transform(b.Middle, b.Mesh.PreviewTransform), eye).CompareTo(near);
            });
            foreach (Item item in glass)
            {
                this.DrawItem(item, this.BothSides ? this.cullNone : this.cullBack);
            }
        }

        private const float LampGlare = 11f;         // a lamp that is on, beside a white sheet in the scenery's light

        private void DrawItem(Item item, D3D.RasterizerState cull)
        {
            GameMaterial m = item.Material;
            ItemData data = new ItemData();
            data.World = item.Mesh.PreviewTransform;
            data.Paint = m.OwnPaint ?? this.Paint;
            data.HasPaint = m.Painted ? 1f : 0f;
            data.Tint = m.Tint;
            data.Glow = m.Glow;
            data.Surface = new Vector4(m.Rough, m.Metal, m.Coat, m.CoatBase);
            data.Uv = new Vector4(m.UvScale, m.ColourSecondUv ? 1 : 0, m.NormalSecondUv ? 1 : 0, m.Bump);
            data.Has = new Vector4((m.Colour != null && !m.PlainColour) ? 1 : 0, (m.Normal != null && !m.Mottle) ? 1 : 0, m.Painted ? MathHelper.Clamp((m.Flakes.X + m.Flakes.Z) * 0.35f, 0f, 0.65f) : 0f, (m.AlphaIsOpacity && m.Colour != null) ? 1 : 0);
            data.Glass = new Vector4(m.Opacity, m.MaxOpacity, m.Filter ? 1 : 0, m.AlphaFromNormal ? 1 : 0);
            data.TwoTone = m.TwoTone;
            data.MetalTone = m.MetalTone;
            data.ToneShape = m.ToneShape;
            data.Extra = new Vector4(m.Weave ? 1 : (m.Mottle && m.Normal != null) ? 2 : (m.Filter && m.Dark != m.Light) ? 3 : m.Tinted ? 4 : 0, m.Light, m.Dark, m.NormalScale);
            data.Second = new Vector4(m.Second, m.NormalBias);
            data.Base = new Vector4(m.Shine, m.Mirrored, 0f, 0f);
            float on = this.LampOn(m);
            data.Emit = new Vector4(m.LampColour * (on * ((m.Lamp == GameLamp.Head) ? 2.5f : 1f) * LampGlare * Math.Min(1f, 2f / Math.Max(0.01f, Math.Max(m.LampColour.X, Math.Max(m.LampColour.Y, m.LampColour.Z))))), 0f);
            this.context.UpdateSubresource(ref data, this.itemBuffer);
            this.context.PixelShader.SetShaderResource(0, this.TextureOf(m.Colour, true, this.white));
            this.context.PixelShader.SetShaderResource(1, this.TextureOf(m.Normal, false, this.flat));
            this.context.Rasterizer.State = cull;
            this.context.InputAssembler.SetVertexBuffers(0, new D3D.VertexBufferBinding(item.Vertices, Vertex.Size, 0));
            this.context.InputAssembler.SetIndexBuffer(item.Indices, DXGI.Format.R32_UInt, 0);
            this.context.DrawIndexed(item.Count, 0, 0);
        }

        // The tone, the still picture's average, the glow, the window.
        private void Finish()
        {
            this.Full(this.resolvePs);
            this.context.OutputMerger.SetBlendState(this.average);
            this.context.OutputMerger.SetTargets(this.still.Draw);
            this.context.PixelShader.SetShaderResource(9, this.colour.Read);
            this.context.Draw(3, 0);
            if (this.frames < 2)
            {
                this.Full(this.glowPs);
                this.context.OutputMerger.SetTargets(this.glow.Draw);
                this.context.Rasterizer.SetViewport(0, 0, Math.Max(1, this.width / 4), Math.Max(1, this.height / 4));
                this.context.Draw(3, 0);
                this.context.OutputMerger.ResetTargets();
                this.context.GenerateMips(this.glow.Read);
                this.context.Rasterizer.SetViewport(0, 0, this.width, this.height);
            }
            if (this.screen != null)
            {
                this.Show(this.screen);
            }
            this.frames++;
        }

        // The last picture, into a target of this size.
        public void ShowOn(D3D.RenderTargetView target)
        {
            this.SetStates();
            this.SendFrame();
            this.context.Rasterizer.SetViewport(0, 0, this.width, this.height);
            this.Show(target);
        }

        private void Show(D3D.RenderTargetView target)
        {
            this.Unbind();
            this.Full(this.showPs);
            this.context.OutputMerger.SetTargets(target);
            this.context.PixelShader.SetShaderResource(10, this.still.Read);
            this.context.PixelShader.SetShaderResource(7, this.glow.Read);
            this.context.Draw(3, 0);
            this.context.OutputMerger.ResetTargets();
            this.Unbind();
        }

        // Shows the frame. False: the device is gone (driver restarted, card removed), make another renderer.
        public bool Present()
        {
            SharpDX.Result result = this.chain.TryPresent(0, DXGI.PresentFlags.None);
            return result.Code != DXGI.ResultCode.DeviceRemoved.Result.Code && result.Code != DXGI.ResultCode.DeviceReset.Result.Code && result.Code != DXGI.ResultCode.DeviceHung.Result.Code;
        }

        // The finished still picture.
        public Bitmap Picture(Camera camera)
        {
            this.Draw(camera, true);
            while (this.Unfinished)
            {
                this.Draw(camera, false);
            }
            using (Target target = this.ColourTarget(this.width, this.height, DXGI.Format.B8G8R8A8_UNorm, 1, 1))
            {
                this.context.Rasterizer.SetViewport(0, 0, this.width, this.height);
                this.Show(target.Draw);
                D3D.Texture2DDescription d = Describe(this.width, this.height, DXGI.Format.B8G8R8A8_UNorm, 1, 1, D3D.BindFlags.None);
                d.Usage = D3D.ResourceUsage.Staging;
                d.CpuAccessFlags = D3D.CpuAccessFlags.Read;
                using (D3D.Texture2D copy = new D3D.Texture2D(this.device, d))
                {
                    this.context.CopyResource(target.Texture, copy);
                    SharpDX.DataBox box = this.context.MapSubresource(copy, 0, D3D.MapMode.Read, D3D.MapFlags.None);
                    Bitmap bitmap = new Bitmap(this.width, this.height, PixelFormat.Format32bppRgb);
                    BitmapData data = bitmap.LockBits(new System.Drawing.Rectangle(0, 0, this.width, this.height), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
                    int[] line = new int[this.width];
                    for (int y = 0; y < this.height; y++)
                    {
                        Marshal.Copy(new IntPtr(box.DataPointer.ToInt64() + ((long) y * box.RowPitch)), line, 0, this.width);
                        Marshal.Copy(line, 0, new IntPtr(data.Scan0.ToInt64() + ((long) y * data.Stride)), this.width);
                    }
                    bitmap.UnlockBits(data);
                    this.context.UnmapSubresource(copy, 0);
                    return bitmap;
                }
            }
        }
    }
}
