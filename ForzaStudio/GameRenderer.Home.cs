namespace ForzaStudio
{
    using Microsoft.Xna.Framework;
    using SharpDX.Mathematics.Interop;
    using System;
    using System.Collections.Generic;
    using System.Runtime.InteropServices;
    using D3D = SharpDX.Direct3D11;
    using DXGI = SharpDX.DXGI;

    // The games' own places (GameHome) in the Game view: the place is drawn as the models it is made of, the ground apart from what
    // is round it. The car's light and what its paint mirrors are the place itself, photographed from where the car stands.
    internal sealed partial class GameRenderer
    {
        private const int HomeCube = 1024, HomeRound = 2048;

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        private struct HomeData
        {
            public Vector4 Place;           // what is added to the vertices; scale of the light
            public Vector4 Look;            // GameHome.Look, has a lightmap, bare (no car), the most a texel may give
            public Vector4 Lightmap;        // offset, scale
            public Vector4 C0, C1, C2, C3;
            public Vector4 Dark, Bright;    // w of Dark: the photograph's own scale
            public Vector4 Shade;           // the ambient light
        }

        private sealed class HomePiece
        {
            public GameHome.Piece From;
            public D3D.Buffer Vertices, Indices;
            public int Count;
            public float Distance;
        }

        private readonly List<HomePiece> home = new List<HomePiece>();
        private readonly Dictionary<GameHome.Picture, D3D.ShaderResourceView> homePictures = new Dictionary<GameHome.Picture, D3D.ShaderResourceView>();
        private D3D.ShaderResourceView homePhoto;
        private D3D.Buffer homeBuffer;

        private void FreeHome()
        {
            foreach (HomePiece piece in this.home)
            {
                piece.Vertices.Dispose();
                piece.Indices.Dispose();
            }
            this.home.Clear();
            foreach (D3D.ShaderResourceView picture in this.homePictures.Values)
            {
                Free(picture);
            }
            this.homePictures.Clear();
            Free(this.homePhoto);
            this.homePhoto = null;
        }

        private static DXGI.Format FormatOf(GameHome.Picture picture)
        {
            switch (picture.Code)
            {
                case 0x12: return picture.Gamma ? DXGI.Format.BC1_UNorm_SRgb : DXGI.Format.BC1_UNorm;
                case 0x13: return picture.Gamma ? DXGI.Format.BC2_UNorm_SRgb : DXGI.Format.BC2_UNorm;
                case 0x14: return picture.Gamma ? DXGI.Format.BC3_UNorm_SRgb : DXGI.Format.BC3_UNorm;
                case 0x31: return DXGI.Format.BC5_UNorm;
                case 0x3B: return DXGI.Format.BC4_UNorm;
                default: return picture.Gamma ? DXGI.Format.B8G8R8A8_UNorm_SRgb : DXGI.Format.B8G8R8A8_UNorm;
            }
        }

        private D3D.ShaderResourceView HomePicture(GameHome.Picture picture)
        {
            D3D.ShaderResourceView view;
            if (picture == null)
            {
                return this.white;
            }
            if (!this.homePictures.TryGetValue(picture, out view))
            {
                using (D3D.Texture2D texture = new D3D.Texture2D(this.device, Describe(picture.Width, picture.Height, FormatOf(picture), picture.Levels.Count, 1, D3D.BindFlags.ShaderResource)))
                {
                    int block = (picture.Code == 0x12 || picture.Code == 0x3B) ? 8 : 16;
                    for (int m = 0; m < picture.Levels.Count; m++)
                    {
                        int wide = Math.Max(1, picture.Width >> m);
                        this.context.UpdateSubresource(picture.Levels[m], texture, m, picture.Blocks ? (wide + 3) / 4 * block : wide * 4);
                    }
                    view = new D3D.ShaderResourceView(this.device, texture);
                }
                picture.Levels = null;          // on the card now
                this.homePictures[picture] = view;
            }
            return view;
        }

        private void LoadHome(GameHome from)
        {
            from.Spent = true;
            foreach (GameHome.Piece piece in from.Pieces)
            {
                HomePiece one = new HomePiece();
                one.From = piece;
                one.Vertices = D3D.Buffer.Create(this.device, D3D.BindFlags.VertexBuffer, piece.Vertices);
                one.Indices = D3D.Buffer.Create(this.device, D3D.BindFlags.IndexBuffer, piece.Indices);
                one.Count = piece.Indices.Length;
                Vector3 middle = Vector3.Zero;
                foreach (GameHome.Vertex vertex in piece.Vertices)
                {
                    middle += vertex.Position / piece.Vertices.Length;
                }
                one.Distance = middle.Length();
                this.home.Add(one);
                foreach (GameHome.Picture picture in new GameHome.Picture[] { piece.Colour, piece.Tone, piece.Bump, piece.Lightmap, piece.Extra })
                {
                    this.HomePicture(picture);
                }
            }
            // The photograph, then the asphalt over it, then what is laid on that from far to near, the cut-out plants last.
            this.home.Sort(delegate(HomePiece a, HomePiece b)
            {
                int order = OrderOf(a.From).CompareTo(OrderOf(b.From));
                return (order != 0) ? order : b.Distance.CompareTo(a.Distance);
            });
            if (from.PhotoWidth > 0)
            {
                this.homePhoto = this.PhotoOf(from.Photo, from.PhotoWidth, from.PhotoHeight);
            }
            from.DropPhoto();
        }

        private static int OrderOf(GameHome.Piece piece)
        {
            bool far = piece.Look == GameHome.Look.Photo || piece.Look == GameHome.Look.Sky;
            return far ? (piece.Over ? 1 : 0) : piece.Cut ? 5 : !piece.Over ? 2 : (piece.Look == GameHome.Look.Road) ? 3 : 4;
        }

        private RawColor4 Haze(float scale)
        {
            Vector3 haze = this.scenery.Home.Haze * scale;
            return new RawColor4(haze.X, haze.Y, haze.Z, 1f);
        }

        // bare: without the car's shade, for the light's picture.
        private void DrawHome(bool bare, float scale, float most)
        {
            this.context.InputAssembler.InputLayout = this.homeLayout;
            this.context.InputAssembler.PrimitiveTopology = SharpDX.Direct3D.PrimitiveTopology.TriangleList;
            this.context.VertexShader.Set(this.homeVs);
            this.context.VertexShader.SetConstantBuffer(3, this.homeBuffer);
            this.context.PixelShader.SetConstantBuffer(3, this.homeBuffer);
            this.context.Rasterizer.State = this.cullNone;
            GameHome from = this.scenery.Home;
            foreach (HomePiece piece in this.home)
            {
                GameHome.Piece p = piece.From;
                bool plant = p.Cut, over = p.Over;
                HomeData data = new HomeData();
                data.Place = new Vector4(this.middle.X, this.ground, this.middle.Y, scale);
                data.Look = new Vector4((float) p.Look, (p.Lightmap != null) ? 1f : 0f, bare ? 1f : 0f, most);
                data.Lightmap = p.LightmapPlace;
                data.C0 = p.Numbers[0];
                data.C1 = p.Numbers[1];
                data.C2 = p.Numbers[2];
                data.C3 = p.Numbers[3];
                data.Dark = new Vector4(from.Dark, from.PhotoScale);
                data.Bright = new Vector4(from.Bright, 1f);
                data.Shade = new Vector4(from.Shade, 0f);
                this.context.UpdateSubresource(ref data, this.homeBuffer);
                this.context.PixelShader.Set(plant ? this.homeCutPs : this.homePs);
                this.context.OutputMerger.SetBlendState(plant ? (bare ? this.opaque : this.cover) : over ? this.over : this.opaque);
                this.context.OutputMerger.SetDepthStencilState((over && p.Look != GameHome.Look.Sky) ? this.depthLaid : this.depthOn);
                this.context.PixelShader.SetShaderResource(0, (p.Look == GameHome.Look.Photo) ? this.homePhoto : this.HomePicture(p.Colour));
                this.context.PixelShader.SetShaderResource(1, (p.Bump != null) ? this.HomePicture(p.Bump) : this.flat);
                this.context.PixelShader.SetShaderResource(12, this.HomePicture(p.Tone));
                this.context.PixelShader.SetShaderResource(13, this.HomePicture(p.Lightmap));
                this.context.PixelShader.SetShaderResource(14, this.HomePicture(p.Extra));
                this.context.InputAssembler.SetVertexBuffers(0, new D3D.VertexBufferBinding(piece.Vertices, GameHome.Vertex.Size, 0));
                this.context.InputAssembler.SetIndexBuffer(piece.Indices, DXGI.Format.R32_UInt, 0);
                this.context.DrawIndexed(piece.Count, 0, 0);
            }
        }

        // The axes of a side of a cube: u, v and what it looks along (Side in the shaders).
        private static readonly Vector3[] SideAxes =
        {
            -Vector3.UnitZ, Vector3.UnitY, Vector3.UnitX,   Vector3.UnitZ, Vector3.UnitY, -Vector3.UnitX,   Vector3.UnitX, -Vector3.UnitZ, Vector3.UnitY,
            Vector3.UnitX, Vector3.UnitZ, -Vector3.UnitY,   Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ,    -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitZ,
        };

        private Target HomeSides(int size, float scale, float most)
        {
            Target cube = this.Cube(size, 0);
            FrameData kept = this.frame;
            const float Near = 0.05f, Far = 2000f;
            using (Target deep = this.DepthTarget(size, size, 1))
            {
                for (int side = 0; side < 6; side++)
                {
                    Vector3 u = SideAxes[side * 3], v = SideAxes[(side * 3) + 1], w = SideAxes[(side * 3) + 2];
                    float k = Far / (Far - Near);
                    Matrix turn = new Matrix(u.X, v.X, w.X * k, w.X, u.Y, v.Y, w.Y * k, w.Y, u.Z, v.Z, w.Z * k, w.Z, 0f, 0f, -Near * k, 0f);
                    this.frame.ViewProjection = Matrix.CreateTranslation(-this.frame.Capture) * turn;
                    this.frame.Eye = this.frame.Capture;
                    this.SendFrame();
                    using (D3D.RenderTargetView view = this.SideOf(cube, side, 0))
                    {
                        this.context.ClearRenderTargetView(view, this.Haze(scale));
                        this.context.ClearDepthStencilView(deep.Depth, D3D.DepthStencilClearFlags.Depth, 1f, 0);
                        this.context.Rasterizer.SetViewport(0, 0, size, size);
                        this.context.OutputMerger.SetTargets(deep.Depth, view);
                        this.DrawHome(true, scale, most);
                        this.context.OutputMerger.ResetTargets();
                    }
                }
            }
            this.Unbind();
            this.context.GenerateMips(cube.Read);
            this.frame = kept;
            this.SendFrame();
            return cube;
        }

        // The cube laid out as a panorama.
        private Target RoundOf(Target cube, int wide, int levels)
        {
            Target round = this.ColourTarget(wide, wide / 2, DXGI.Format.R16G16B16A16_Float, levels, 1);
            this.Full(this.roundPs);
            this.context.Rasterizer.SetViewport(0, 0, wide, wide / 2);
            this.context.OutputMerger.SetTargets(round.Draw);
            this.context.PixelShader.SetShaderResource(11, cube.Read);
            this.context.Draw(3, 0);
            this.context.OutputMerger.ResetTargets();
            this.Unbind();
            if (levels != 1)
            {
                this.context.GenerateMips(round.Read);
            }
            return round;
        }

        private float[] ReadBack(Target target, int wide, int high)
        {
            D3D.Texture2DDescription d = Describe(wide, high, DXGI.Format.R16G16B16A16_Float, 1, 1, D3D.BindFlags.None);
            d.Usage = D3D.ResourceUsage.Staging;
            d.CpuAccessFlags = D3D.CpuAccessFlags.Read;
            float[] light = new float[wide * high * 3];
            using (D3D.Texture2D copy = new D3D.Texture2D(this.device, d))
            {
                this.context.CopyResource(target.Texture, copy);
                SharpDX.DataBox box = this.context.MapSubresource(copy, 0, D3D.MapMode.Read, D3D.MapFlags.None);
                short[] row = new short[wide * 4];
                Microsoft.Xna.Framework.Graphics.PackedVector.HalfSingle half = new Microsoft.Xna.Framework.Graphics.PackedVector.HalfSingle();
                for (int y = 0; y < high; y++)
                {
                    Marshal.Copy(new IntPtr(box.DataPointer.ToInt64() + ((long) y * box.RowPitch)), row, 0, row.Length);
                    for (int x = 0; x < wide; x++)
                    {
                        for (int c = 0; c < 3; c++)
                        {
                            half.PackedValue = (ushort) row[(x * 4) + c];
                            light[(((y * wide) + x) * 3) + c] = half.ToSingle();
                        }
                    }
                }
                this.context.UnmapSubresource(copy, 0);
            }
            return light;
        }

        // The place on the card and its light.
        private void SetHome(GameScenery wanted)
        {
            this.LoadHome(wanted.Home);
            if (wanted.Studio)
            {
                return;
            }
            this.frame.Turn = 0f;
            this.frame.Capture = new Vector3(this.middle.X, this.ground + wanted.CaptureHeight, this.middle.Y);
            this.frame.Ground = this.ground;
            this.SetStates();
            if (wanted.Light == null)
            {
                using (Target cube = this.HomeSides(256, 1f, 60000f))
                using (Target round = this.RoundOf(cube, 256, 1))
                {
                    wanted.Measure(this.ReadBack(round, 256, 128), 256, 128);
                }
            }
            using (Target cube = this.HomeSides(HomeCube, wanted.HomeScale, wanted.HomeMost))
            {
                using (Target round = this.RoundOf(cube, HomeRound, 0))
                {
                    this.panorama = round.Read;
                    round.Read = null;          // lives on as the panorama
                }
                this.Filter(cube);
            }
        }
    }
}
