namespace ForzaStudio
{
    using Microsoft.Xna.Framework;
    using Microsoft.Xna.Framework.Graphics.PackedVector;
    using System;
    using System.Collections.Generic;
    using System.Runtime.InteropServices;
    using System.Threading.Tasks;
    using D3D = SharpDX.Direct3D11;
    using DXGI = SharpDX.DXGI;

    // The Direct3D 11 side of the Game view's renderer: device, compiled shaders, states, targets, the scenery's textures.
    internal sealed partial class GameRenderer
    {
        // A texture one draws into and reads from.
        private sealed class Target : IDisposable
        {
            public D3D.Texture2D Texture;
            public D3D.RenderTargetView Draw;
            public D3D.DepthStencilView Depth;
            public D3D.ShaderResourceView Read;

            public void Dispose()
            {
                Free(this.Read);
                Free(this.Draw);
                Free(this.Depth);
                Free(this.Texture);
            }
        }

        private readonly List<IDisposable> kept = new List<IDisposable>();      // lives as long as the device
        private Gpu gpu;                        // shared with the other viewports
        private D3D.Device device;
        private D3D.DeviceContext context;
        private DXGI.SwapChain chain;
        private int width, height, samples;
        private D3D.RenderTargetView screen;
        private Target colour, depth, still, glow, mirror, mirrorHeight, mirrorDepth;

        private D3D.VertexShader carVs, sunVs, castVs, fullVs, homeVs;
        private D3D.PixelShader carPs, cutPs, glassPs, mirrorPs, castPs, sceneryPs, sidePs, filterPs, resolvePs, glowPs, showPs, roundPs, homePs, homeCutPs;
        private D3D.InputLayout carLayout, pointLayout, homeLayout;
        private D3D.Buffer frameBuffer, itemBuffer, filterBuffer;
        private D3D.RasterizerState cullBack, cullMirrored, cullNone, sunRaster;
        private D3D.DepthStencilState depthOn, depthRead, depthOff, depthLaid;
        private D3D.BlendState opaque, add, average, through, cover, over;
        private D3D.SamplerState[] samplers;
        private D3D.ShaderResourceView white, flat;
        private Target sunMap, floorMap;

        private GameScenery scenery;
        private D3D.ShaderResourceView panorama, backdrop, laid, laidRelief;
        private Target mirrored;
        private Vector3[] directions;

        // window zero: no picture of its own on the screen, Show puts it where the caller wants it (the editor's viewport).
        public GameRenderer(IntPtr window, int wide, int high)
        {
            try
            {
                this.gpu = Gpu.Current;
                this.device = this.gpu.Device;
                this.context = this.gpu.Context;
                this.width = Math.Max(8, wide);
                this.height = Math.Max(8, high);
                this.samples = 4;       // Direct3D 11 promises four for these formats
                this.chain = (window != IntPtr.Zero) ? this.gpu.Chain(window, this.width, this.height) : null;
                this.CreateStates();
                this.CreateTargets();
            }
            catch
            {
                this.Dispose();
                throw;
            }
        }

        public string CardName
        {
            get { return this.gpu.CardName; }
        }

        private T Keep<T>(T thing) where T : IDisposable
        {
            this.kept.Add(thing);
            return thing;
        }

        private static void Free(IDisposable thing)
        {
            if (thing != null)
            {
                thing.Dispose();
            }
        }

        private D3D.SamplerState Sampler(D3D.Filter filter, D3D.TextureAddressMode u, D3D.TextureAddressMode v, D3D.Comparison compare)
        {
            D3D.SamplerStateDescription d = D3D.SamplerStateDescription.Default();
            d.Filter = filter;
            d.AddressU = u;
            d.AddressV = v;
            d.AddressW = D3D.TextureAddressMode.Clamp;
            d.ComparisonFunction = compare;
            d.MaximumAnisotropy = 16;
            d.MaximumLod = float.MaxValue;
            return new D3D.SamplerState(this.device, d);
        }

        private D3D.RasterizerState Raster(D3D.CullMode cull, bool counter, float slope)
        {
            D3D.RasterizerStateDescription d = D3D.RasterizerStateDescription.Default();
            d.CullMode = cull;
            d.IsFrontCounterClockwise = counter;
            d.IsMultisampleEnabled = true;
            d.SlopeScaledDepthBias = slope;
            d.IsDepthClipEnabled = true;
            return new D3D.RasterizerState(this.device, d);
        }

        private D3D.DepthStencilState DepthState(bool test, bool write, bool equal)
        {
            D3D.DepthStencilStateDescription d = D3D.DepthStencilStateDescription.Default();
            d.IsDepthEnabled = test;
            d.DepthWriteMask = write ? D3D.DepthWriteMask.All : D3D.DepthWriteMask.Zero;
            d.DepthComparison = equal ? D3D.Comparison.LessEqual : D3D.Comparison.Less;
            return new D3D.DepthStencilState(this.device, d);
        }

        private D3D.BlendState Mix(D3D.BlendOption from, D3D.BlendOption to, bool coverage)
        {
            D3D.BlendStateDescription d = D3D.BlendStateDescription.Default();
            d.AlphaToCoverageEnable = coverage;
            d.RenderTarget[0].IsBlendEnabled = !(from == D3D.BlendOption.One && to == D3D.BlendOption.Zero);
            d.RenderTarget[0].SourceBlend = from;
            d.RenderTarget[0].DestinationBlend = to;
            d.RenderTarget[0].BlendOperation = D3D.BlendOperation.Add;
            d.RenderTarget[0].SourceAlphaBlend = D3D.BlendOption.One;
            d.RenderTarget[0].DestinationAlphaBlend = D3D.BlendOption.Zero;
            d.RenderTarget[0].AlphaBlendOperation = D3D.BlendOperation.Add;
            d.RenderTarget[0].RenderTargetWriteMask = D3D.ColorWriteMaskFlags.All;
            return new D3D.BlendState(this.device, d);
        }

        private unsafe void CreateStates()
        {
            this.carVs = this.gpu.VertexOf("CarVS");
            this.sunVs = this.gpu.VertexOf("SunVS");
            this.castVs = this.gpu.VertexOf("CastVS");
            this.fullVs = this.gpu.VertexOf("FullVS");
            this.homeVs = this.gpu.VertexOf("HomeVS");
            this.homePs = this.gpu.Pixel("HomePS");
            this.homeCutPs = this.gpu.Pixel("HomeCutPS");
            this.roundPs = this.gpu.Pixel("RoundPS");
            this.carPs = this.gpu.Pixel("CarPS");
            this.cutPs = this.gpu.Pixel("CutPS");
            this.glassPs = this.gpu.Pixel("GlassPS");
            this.mirrorPs = this.gpu.Pixel("MirrorPS");
            this.castPs = this.gpu.Pixel("CastPS");
            this.sceneryPs = this.gpu.Pixel("SceneryPS");
            this.sidePs = this.gpu.Pixel("SidePS");
            this.filterPs = this.gpu.Pixel("FilterPS");
            this.resolvePs = this.gpu.Pixel("ResolvePS");
            this.glowPs = this.gpu.Pixel("GlowPS");
            this.showPs = this.gpu.Pixel("ShowPS");
            this.carLayout = this.gpu.Layout("car", "CarVS", new D3D.InputElement[]
            {
                new D3D.InputElement("POSITION", 0, DXGI.Format.R32G32B32_Float, 0, 0),
                new D3D.InputElement("NORMAL", 0, DXGI.Format.R32G32B32_Float, 12, 0),
                new D3D.InputElement("TEXCOORD", 0, DXGI.Format.R32G32_Float, 24, 0),
                new D3D.InputElement("TEXCOORD", 1, DXGI.Format.R32G32_Float, 32, 0),
                new D3D.InputElement("TEXCOORD", 2, DXGI.Format.R32G32B32A32_Float, 40, 0)
            });
            this.homeLayout = this.gpu.Layout("home", "HomeVS", new D3D.InputElement[]
            {
                new D3D.InputElement("POSITION", 0, DXGI.Format.R32G32B32_Float, 0, 0),
                new D3D.InputElement("NORMAL", 0, DXGI.Format.R32G32B32_Float, 12, 0),
                new D3D.InputElement("TEXCOORD", 0, DXGI.Format.R32G32_Float, 24, 0),
                new D3D.InputElement("TEXCOORD", 1, DXGI.Format.R32G32_Float, 32, 0),
                new D3D.InputElement("COLOR", 0, DXGI.Format.R32G32B32A32_Float, 40, 0),
                new D3D.InputElement("TEXCOORD", 2, DXGI.Format.R32G32_Float, 56, 0)
            });
            this.pointLayout = this.gpu.Layout("points", "SunVS", new D3D.InputElement[] { new D3D.InputElement("POSITION", 0, DXGI.Format.R32G32B32_Float, 0, 0) });
            this.frameBuffer = this.Constants(sizeof(FrameData));
            this.itemBuffer = this.Constants(Marshal.SizeOf(typeof(ItemData)));
            this.filterBuffer = this.Constants(16);
            this.homeBuffer = this.Constants(Marshal.SizeOf(typeof(HomeData)));
            this.cullBack = this.gpu.Shared("cullBack", delegate { return this.Raster(D3D.CullMode.Back, true, 0f); });
            this.cullMirrored = this.gpu.Shared("cullMirrored", delegate { return this.Raster(D3D.CullMode.Back, false, 0f); });
            this.cullNone = this.gpu.Shared("cullNone", delegate { return this.Raster(D3D.CullMode.None, true, 0f); });
            this.sunRaster = this.gpu.Shared("sunRaster", delegate { return this.Raster(D3D.CullMode.None, true, 1.5f); });
            this.depthOn = this.gpu.Shared("depthOn", delegate { return this.DepthState(true, true, false); });
            this.depthRead = this.gpu.Shared("depthRead", delegate { return this.DepthState(true, false, false); });
            this.depthOff = this.gpu.Shared("depthOff", delegate { return this.DepthState(false, false, false); });
            this.depthLaid = this.gpu.Shared("depthLaid", delegate { return this.DepthState(true, false, true); });
            this.opaque = this.gpu.Shared("opaque", delegate { return this.Mix(D3D.BlendOption.One, D3D.BlendOption.Zero, false); });
            this.cover = this.gpu.Shared("cover", delegate { return this.Mix(D3D.BlendOption.One, D3D.BlendOption.Zero, true); });
            this.add = this.gpu.Shared("add", delegate { return this.Mix(D3D.BlendOption.One, D3D.BlendOption.One, false); });
            this.average = this.gpu.Shared("average", delegate { return this.Mix(D3D.BlendOption.SourceAlpha, D3D.BlendOption.InverseSourceAlpha, false); });
            this.through = this.gpu.Shared("through", delegate { return this.Mix(D3D.BlendOption.One, D3D.BlendOption.SecondarySourceColor, false); });
            this.over = this.gpu.Shared("over", delegate { return this.Mix(D3D.BlendOption.SourceAlpha, D3D.BlendOption.InverseSourceAlpha, false); });
            this.white = this.gpu.Shared("white", delegate { return this.Plain(-1); });
            this.flat = this.gpu.Shared("flat", delegate { return this.Plain(unchecked((int) 0xFF8080FF)); });
            this.sunMap = this.Keep(this.DepthTarget(SunSize, SunSize, 1));
            this.floorMap = this.Keep(this.ColourTarget(FloorSize, FloorSize, DXGI.Format.R16_Float, 1, 1));
            this.samplers = new D3D.SamplerState[]
            {
                this.gpu.Shared("sampler0", delegate { return this.Sampler(D3D.Filter.Anisotropic, D3D.TextureAddressMode.Wrap, D3D.TextureAddressMode.Wrap, D3D.Comparison.Never); }),
                this.gpu.Shared("sampler1", delegate { return this.Sampler(D3D.Filter.MinMagMipLinear, D3D.TextureAddressMode.Clamp, D3D.TextureAddressMode.Clamp, D3D.Comparison.Never); }),
                this.gpu.Shared("sampler2", delegate { return this.Sampler(D3D.Filter.MinMagMipLinear, D3D.TextureAddressMode.Wrap, D3D.TextureAddressMode.Clamp, D3D.Comparison.Never); }),
                this.gpu.Shared("sampler3", delegate { return this.Sampler(D3D.Filter.ComparisonMinMagLinearMipPoint, D3D.TextureAddressMode.Clamp, D3D.TextureAddressMode.Clamp, D3D.Comparison.LessEqual); })
            };
        }

        // Another viewport may have drawn since.
        private void SetStates()
        {
            this.context.PixelShader.SetSamplers(0, this.samplers);
            this.context.VertexShader.SetConstantBuffers(0, this.frameBuffer, this.itemBuffer);
            this.context.PixelShader.SetConstantBuffers(0, this.frameBuffer, this.itemBuffer, this.filterBuffer, this.homeBuffer);
        }

        private D3D.Buffer Constants(int size)
        {
            return this.Keep(new D3D.Buffer(this.device, size, D3D.ResourceUsage.Default, D3D.BindFlags.ConstantBuffer, D3D.CpuAccessFlags.None, D3D.ResourceOptionFlags.None, 0));
        }

        private D3D.ShaderResourceView Plain(int one)
        {
            GCHandle pin = GCHandle.Alloc(new int[] { one }, GCHandleType.Pinned);
            try
            {
                using (D3D.Texture2D texture = new D3D.Texture2D(this.device, Describe(1, 1, DXGI.Format.B8G8R8A8_UNorm, 1, 1, D3D.BindFlags.ShaderResource), new SharpDX.DataRectangle(pin.AddrOfPinnedObject(), 4)))
                {
                    return new D3D.ShaderResourceView(this.device, texture);
                }
            }
            finally
            {
                pin.Free();
            }
        }

        // levels 0 = all of them, made by GenerateMips.
        private static D3D.Texture2DDescription Describe(int wide, int high, DXGI.Format format, int levels, int count, D3D.BindFlags bind)
        {
            D3D.Texture2DDescription d = new D3D.Texture2DDescription();
            d.Width = wide;
            d.Height = high;
            d.Format = format;
            d.MipLevels = levels;
            d.ArraySize = 1;
            d.SampleDescription = new DXGI.SampleDescription(count, 0);
            d.BindFlags = bind;
            d.OptionFlags = (levels == 0) ? D3D.ResourceOptionFlags.GenerateMipMaps : D3D.ResourceOptionFlags.None;
            return d;
        }

        private Target ColourTarget(int wide, int high, DXGI.Format format, int levels, int count)
        {
            Target target = new Target();
            target.Texture = new D3D.Texture2D(this.device, Describe(wide, high, format, levels, count, D3D.BindFlags.RenderTarget | D3D.BindFlags.ShaderResource));
            target.Draw = new D3D.RenderTargetView(this.device, target.Texture);
            target.Read = new D3D.ShaderResourceView(this.device, target.Texture);
            return target;
        }

        private Target DepthTarget(int wide, int high, int count)
        {
            Target target = new Target();
            target.Texture = new D3D.Texture2D(this.device, Describe(wide, high, DXGI.Format.R32_Typeless, 1, count, D3D.BindFlags.DepthStencil | D3D.BindFlags.ShaderResource));
            D3D.DepthStencilViewDescription d = new D3D.DepthStencilViewDescription();
            d.Format = DXGI.Format.D32_Float;
            d.Dimension = (count > 1) ? D3D.DepthStencilViewDimension.Texture2DMultisampled : D3D.DepthStencilViewDimension.Texture2D;
            target.Depth = new D3D.DepthStencilView(this.device, target.Texture, d);
            if (count == 1)
            {
                D3D.ShaderResourceViewDescription r = new D3D.ShaderResourceViewDescription();
                r.Format = DXGI.Format.R32_Float;
                r.Dimension = SharpDX.Direct3D.ShaderResourceViewDimension.Texture2D;
                r.Texture2D.MipLevels = 1;
                target.Read = new D3D.ShaderResourceView(this.device, target.Texture, r);
            }
            return target;
        }

        private void CreateTargets()
        {
            if (this.chain != null)
            {
                using (D3D.Texture2D back = D3D.Resource.FromSwapChain<D3D.Texture2D>(this.chain, 0))
                {
                    this.screen = new D3D.RenderTargetView(this.device, back);
                }
            }
            this.colour = this.ColourTarget(this.width, this.height, DXGI.Format.R16G16B16A16_Float, 1, this.samples);
            this.depth = this.DepthTarget(this.width, this.height, this.samples);
            this.still = this.ColourTarget(this.width, this.height, DXGI.Format.R16G16B16A16_Float, 1, 1);
            this.glow = this.ColourTarget(Math.Max(1, this.width / 4), Math.Max(1, this.height / 4), DXGI.Format.R16G16B16A16_Float, 0, 1);
            this.mirror = this.ColourTarget(this.width, this.height, DXGI.Format.R16G16B16A16_Float, 1, 1);
            this.mirrorHeight = this.ColourTarget(this.width, this.height, DXGI.Format.R16_Float, 1, 1);
            this.mirrorDepth = this.DepthTarget(this.width, this.height, 1);
            this.frames = 0;
        }

        private void FreeTargets()
        {
            if (this.context != null)
            {
                this.context.OutputMerger.ResetTargets();
                this.Unbind();
            }
            Free(this.screen);
            Free(this.colour);
            Free(this.depth);
            Free(this.still);
            Free(this.glow);
            Free(this.mirror);
            Free(this.mirrorHeight);
            Free(this.mirrorDepth);
            this.screen = null;
            this.colour = this.depth = this.still = this.glow = this.mirror = this.mirrorHeight = this.mirrorDepth = null;
        }

        public void Resize(int wide, int high)
        {
            wide = Math.Max(8, wide);
            high = Math.Max(8, high);
            if (wide == this.width && high == this.height)
            {
                return;
            }
            this.FreeTargets();
            this.width = wide;
            this.height = high;
            if (this.chain != null)
            {
                this.chain.ResizeBuffers(1, wide, high, DXGI.Format.Unknown, DXGI.SwapChainFlags.None);
            }
            this.CreateTargets();
        }

        public void Dispose()
        {
            this.FreeTargets();
            this.Clear();
            this.ForgetTextures();
            this.FreeScenery();
            Free(this.casters);
            this.casters = null;
            for (int i = this.kept.Count - 1; i >= 0; i--)
            {
                this.kept[i].Dispose();
            }
            this.kept.Clear();
            Free(this.chain);
            this.chain = null;
            if (this.context != null)
            {
                this.context.ClearState();
                this.context.Flush();
            }
            this.context = null;
            this.device = null;         // both the program's
        }

        // ---- scenery ----

        private void FreeScenery()
        {
            this.FreeHome();
            Free(this.panorama);
            Free(this.backdrop);
            Free(this.laid);
            Free(this.laidRelief);
            this.laid = this.laidRelief = null;
            Free(this.mirrored);
            this.panorama = this.backdrop = null;
            this.mirrored = null;
            this.scenery = null;
        }

        private D3D.ShaderResourceView Floats(float[] light, int wide, int high)
        {
            ushort[] texels = new ushort[wide * high * 4];
            Parallel.For(0, high, delegate(int y)
            {
                for (int i = y * wide; i < (y + 1) * wide; i++)
                {
                    texels[i * 4] = new HalfSingle(light[i * 3]).PackedValue;
                    texels[(i * 4) + 1] = new HalfSingle(light[(i * 3) + 1]).PackedValue;
                    texels[(i * 4) + 2] = new HalfSingle(light[(i * 3) + 2]).PackedValue;
                    texels[(i * 4) + 3] = new HalfSingle(1f).PackedValue;
                }
            });
            using (D3D.Texture2D texture = new D3D.Texture2D(this.device, Describe(wide, high, DXGI.Format.R16G16B16A16_Float, 0, 1, D3D.BindFlags.RenderTarget | D3D.BindFlags.ShaderResource)))
            {
                this.context.UpdateSubresource(texels, texture, 0, wide * 8);
                D3D.ShaderResourceView view = new D3D.ShaderResourceView(this.device, texture);
                this.context.GenerateMips(view);
                return view;
            }
        }

        private D3D.ShaderResourceView Photograph(GameScenery wanted)
        {
            int size = wanted.TileSize, across = wanted.PhotoWidth / size, count = across * (wanted.PhotoHeight / size);
            using (D3D.Texture2D texture = new D3D.Texture2D(this.device, Describe(wanted.PhotoWidth, wanted.PhotoHeight, DXGI.Format.B8G8R8A8_UNorm, 0, 1, D3D.BindFlags.RenderTarget | D3D.BindFlags.ShaderResource)))
            {
                // Four at a time: a 32-bit program has no room to waste.
                for (int first = 0; first < count; first += 4)
                {
                    int[][] tiles = new int[Math.Min(4, count - first)][];
                    int start = first;
                    Parallel.For(0, tiles.Length, delegate(int i) { tiles[i] = wanted.Tile(start + i); });
                    for (int i = 0; i < tiles.Length; i++)
                    {
                        int x = (first + i) % across * size, y = (first + i) / across * size;
                        this.context.UpdateSubresource(tiles[i], texture, 0, size * 4, 0, new D3D.ResourceRegion(x, y, 0, x + size, y + size, 1));
                    }
                }
                D3D.ShaderResourceView view = new D3D.ShaderResourceView(this.device, texture);
                this.context.GenerateMips(view);
                return view;
            }
        }

        public void SetScenery(GameScenery wanted)
        {
            if (wanted == this.scenery)
            {
                return;
            }
            this.Unbind();
            this.FreeScenery();
            this.SetStates();
            this.scenery = wanted;
            if (wanted.Home != null)
            {
                this.SetHome(wanted);
            }
            if (this.panorama == null)
            {
                this.SetPanorama(wanted);
            }
            if (wanted.Ground != null)
            {
                this.laid = this.Upload(wanted.Ground, true);
                this.laidRelief = this.Upload(wanted.GroundBumps, false);
            }
            this.directions = wanted.GroundDirections(MostDirections);
            this.Moved();
        }

        private void SetPanorama(GameScenery wanted)
        {
            this.frame.Turn = 0f;
            D3D.ShaderResourceView light = this.Floats(wanted.Light, wanted.LightWidth, wanted.LightHeight);
            this.frame.Turn = wanted.Turn;
            if (wanted.HasPhoto)
            {
                this.panorama = this.Photograph(wanted);
                this.MakeMirrored(light, wanted.LightWidth);
                light.Dispose();
            }
            else
            {
                this.panorama = light;
                this.backdrop = this.Floats(wanted.Backdrop, wanted.LightWidth, wanted.LightHeight);
                this.MakeMirrored(light, wanted.LightWidth);
            }
        }

        // The cube of the light as the car sees it, and its copies for rougher and rougher surfaces.
        private void MakeMirrored(D3D.ShaderResourceView light, int wide)
        {
            this.SendFrame();
            using (Target sharp = this.Cube(CubeSize, 0))
            {
                this.Full(this.sidePs);
                this.context.PixelShader.SetShaderResource(10, light);
                for (int side = 0; side < 6; side++)
                {
                    this.DrawSide(sharp, side, 0, CubeSize, 0f);
                }
                this.Unbind();
                this.context.GenerateMips(sharp.Read);
                this.Filter(sharp);
            }
        }

        private void Filter(Target sharp)
        {
            this.mirrored = this.Cube(MirroredSize, CubeLevels);
                this.Full(this.filterPs);
                this.context.PixelShader.SetShaderResource(11, sharp.Read);
                for (int level = 0; level < CubeLevels; level++)
                {
                    for (int side = 0; side < 6; side++)
                    {
                        this.DrawSide(this.mirrored, side, level, MirroredSize >> level, level / (float) (CubeLevels - 1));
                    }
                }
            this.Unbind();
        }

        private Target Cube(int size, int levels)
        {
            Target target = new Target();
            D3D.Texture2DDescription d = Describe(size, size, DXGI.Format.R16G16B16A16_Float, levels, 1, D3D.BindFlags.RenderTarget | D3D.BindFlags.ShaderResource);
            d.ArraySize = 6;
            d.OptionFlags |= D3D.ResourceOptionFlags.TextureCube;
            target.Texture = new D3D.Texture2D(this.device, d);
            target.Read = new D3D.ShaderResourceView(this.device, target.Texture);
            return target;
        }

        private D3D.RenderTargetView SideOf(Target cube, int side, int level)
        {
            D3D.RenderTargetViewDescription d = new D3D.RenderTargetViewDescription();
            d.Format = DXGI.Format.R16G16B16A16_Float;
            d.Dimension = D3D.RenderTargetViewDimension.Texture2DArray;
            d.Texture2DArray.MipSlice = level;
            d.Texture2DArray.FirstArraySlice = side;
            d.Texture2DArray.ArraySize = 1;
            return new D3D.RenderTargetView(this.device, cube.Texture, d);
        }

        private void DrawSide(Target cube, int side, int level, int size, float rough)
        {
            using (D3D.RenderTargetView view = this.SideOf(cube, side, level))
            {
                Vector4 filter = new Vector4(side, rough, size, 0f);
                this.context.UpdateSubresource(ref filter, this.filterBuffer);
                this.context.OutputMerger.SetTargets(view);
                this.context.Rasterizer.SetViewport(0, 0, size, size);
                this.context.Draw(3, 0);
                this.context.OutputMerger.ResetTargets();
            }
        }
    }
}
