namespace ForzaStudio
{
    using Microsoft.Xna.Framework;
    using Microsoft.Xna.Framework.Graphics;
    using SharpDX.Mathematics.Interop;
    using System;
    using System.Collections.Generic;
    using System.Drawing.Imaging;
    using System.IO;
    using System.Reflection;
    using System.Runtime.InteropServices;
    using Bitmap = System.Drawing.Bitmap;
    using Color = Microsoft.Xna.Framework.Graphics.Color;
    using D3D = SharpDX.Direct3D11;
    using DXGI = SharpDX.DXGI;

    // How a mesh of the editor's viewports is drawn; the names are those of XNA's BasicEffect, which this took the place of.
    public struct MeshStyle
    {
        public Vector3 Diffuse, Emissive, Specular;
        public float SpecularPower, Alpha, Reflection;
        public Bitmap Texture;
        public bool Over;           // laid over the same mesh, or over another part in the same place
    }

    // The surface of one editor viewport (RenderScene, ShaderViewport), Direct3D 11 (user 2026-12-16: "fai il porting del viewer editor
    // da xna in d3d"). Device, shaders, states and the sky picture are the program's (Gpu): another viewport costs its own
    // pictures only. XNA is used for its vectors and matrices. The shaders are in EditorView.hlsl.
    internal sealed class EditorCanvas : IDisposable
    {
        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        private struct ViewData
        {
            public Matrix ViewProjection, Look;
            public Vector3 Eye; public float DotSize;
            public Vector3 Lamp; public float Pull;
            public Vector2 Screen, Unused;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        private struct MeshData
        {
            public Matrix World;
            public Vector4 Diffuse, Emissive, Specular, Extra;
        }

        private const int Samples = 4;

        private readonly Gpu gpu;
        private readonly D3D.Device device;
        private readonly D3D.DeviceContext context;
        private DXGI.SwapChain chain;
        private int width, height;
        private D3D.Texture2D colour, depth;
        private D3D.RenderTargetView colourView;
        private D3D.DepthStencilView depthView;
        private D3D.Buffer viewBuffer, meshBuffer, lines;
        private int linesRoom;
        private ViewData view;
        private readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();      // since the last picture
        private readonly Dictionary<Bitmap, D3D.ShaderResourceView> textures = new Dictionary<Bitmap, D3D.ShaderResourceView>();

        private readonly D3D.VertexShader meshVs, lineVs, dotVs;
        private readonly D3D.PixelShader meshPs, plainPs;
        private readonly D3D.InputLayout meshLayout, lineLayout, dotLayout;
        private readonly D3D.RasterizerState solid, wire, both;
        private readonly D3D.DepthStencilState depthWrite, depthRead, depthNone;
        private readonly D3D.BlendState opaque, over;
        private readonly D3D.SamplerState fine, held;
        private readonly D3D.ShaderResourceView sky;

        public EditorCanvas(IntPtr window, int wide, int high)
        {
            this.gpu = Gpu.Current;
            this.device = this.gpu.Device;
            this.context = this.gpu.Context;
            this.meshVs = this.gpu.VertexOf("MeshVS");
            this.lineVs = this.gpu.VertexOf("LineVS");
            this.dotVs = this.gpu.VertexOf("DotVS");
            this.meshPs = this.gpu.Pixel("MeshPS");
            this.plainPs = this.gpu.Pixel("PlainPS");
            this.meshLayout = this.gpu.Layout("editor mesh", "MeshVS", new D3D.InputElement[]
            {
                new D3D.InputElement("POSITION", 0, DXGI.Format.R32G32B32_Float, 0, 0),
                new D3D.InputElement("NORMAL", 0, DXGI.Format.R32G32B32_Float, 12, 0),
                new D3D.InputElement("TEXCOORD", 0, DXGI.Format.R32G32_Float, 24, 0)
            });
            this.lineLayout = this.gpu.Layout("editor lines", "LineVS", new D3D.InputElement[]
            {
                new D3D.InputElement("POSITION", 0, DXGI.Format.R32G32B32_Float, 0, 0),
                new D3D.InputElement("COLOR", 0, DXGI.Format.B8G8R8A8_UNorm, 12, 0)
            });
            this.dotLayout = this.gpu.Layout("editor dots", "DotVS", new D3D.InputElement[]
            {
                new D3D.InputElement("POSITION", 0, DXGI.Format.R32G32B32_Float, 0, 0, D3D.InputClassification.PerInstanceData, 1),
                new D3D.InputElement("COLOR", 0, DXGI.Format.B8G8R8A8_UNorm, 12, 0, D3D.InputClassification.PerInstanceData, 1)
            });
            this.solid = this.Raster("editor solid", D3D.FillMode.Solid, D3D.CullMode.Back);
            this.wire = this.Raster("editor wire", D3D.FillMode.Wireframe, D3D.CullMode.Back);
            this.both = this.Raster("editor both", D3D.FillMode.Solid, D3D.CullMode.None);
            this.depthWrite = this.Depth("editor write", true, true);
            this.depthRead = this.Depth("editor read", true, false);
            this.depthNone = this.Depth("editor none", false, false);
            this.opaque = this.Blend("editor opaque", false);
            this.over = this.Blend("editor over", true);
            this.fine = this.Sampler("editor fine", D3D.Filter.Anisotropic, D3D.TextureAddressMode.Wrap);
            this.held = this.Sampler("editor held", D3D.Filter.MinMagMipLinear, D3D.TextureAddressMode.Clamp);
            this.sky = this.gpu.Shared("editor sky", delegate
            {
                using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("EnvMap.png"))
                using (Bitmap picture = new Bitmap(stream))
                {
                    return this.Upload(picture);
                }
            });
            try
            {
                this.width = Math.Max(8, wide);
                this.height = Math.Max(8, high);
                this.viewBuffer = this.Constants(Marshal.SizeOf(typeof(ViewData)));
                this.meshBuffer = this.Constants(Marshal.SizeOf(typeof(MeshData)));
                this.chain = this.gpu.Chain(window, this.width, this.height);
                this.CreateTargets();
            }
            catch
            {
                this.Dispose();
                throw;
            }
        }

        public Gpu Gpu
        {
            get { return this.gpu; }
        }

        private D3D.RasterizerState Raster(string name, D3D.FillMode fill, D3D.CullMode cull)
        {
            return this.gpu.Shared(name, delegate
            {
                D3D.RasterizerStateDescription d = D3D.RasterizerStateDescription.Default();
                d.FillMode = fill;
                d.CullMode = cull;
                d.IsFrontCounterClockwise = true;
                d.IsMultisampleEnabled = true;
                d.IsAntialiasedLineEnabled = false;
                return new D3D.RasterizerState(this.device, d);
            });
        }

        private D3D.DepthStencilState Depth(string name, bool test, bool write)
        {
            return this.gpu.Shared(name, delegate
            {
                D3D.DepthStencilStateDescription d = D3D.DepthStencilStateDescription.Default();
                d.IsDepthEnabled = test;
                d.DepthWriteMask = write ? D3D.DepthWriteMask.All : D3D.DepthWriteMask.Zero;
                d.DepthComparison = D3D.Comparison.LessEqual;
                return new D3D.DepthStencilState(this.device, d);
            });
        }

        private D3D.BlendState Blend(string name, bool mixed)
        {
            return this.gpu.Shared(name, delegate
            {
                D3D.BlendStateDescription d = D3D.BlendStateDescription.Default();
                d.RenderTarget[0].IsBlendEnabled = mixed;
                d.RenderTarget[0].SourceBlend = D3D.BlendOption.One;
                d.RenderTarget[0].DestinationBlend = D3D.BlendOption.InverseSourceAlpha;
                d.RenderTarget[0].BlendOperation = D3D.BlendOperation.Add;
                d.RenderTarget[0].SourceAlphaBlend = D3D.BlendOption.One;
                d.RenderTarget[0].DestinationAlphaBlend = D3D.BlendOption.InverseSourceAlpha;
                d.RenderTarget[0].AlphaBlendOperation = D3D.BlendOperation.Add;
                d.RenderTarget[0].RenderTargetWriteMask = D3D.ColorWriteMaskFlags.All;
                return new D3D.BlendState(this.device, d);
            });
        }

        private D3D.SamplerState Sampler(string name, D3D.Filter filter, D3D.TextureAddressMode address)
        {
            return this.gpu.Shared(name, delegate
            {
                D3D.SamplerStateDescription d = D3D.SamplerStateDescription.Default();
                d.Filter = filter;
                d.AddressU = address;
                d.AddressV = address;
                d.AddressW = address;
                d.MaximumAnisotropy = 8;
                d.MaximumLod = float.MaxValue;
                return new D3D.SamplerState(this.device, d);
            });
        }

        private D3D.Buffer Constants(int size)
        {
            return new D3D.Buffer(this.device, size, D3D.ResourceUsage.Default, D3D.BindFlags.ConstantBuffer, D3D.CpuAccessFlags.None, D3D.ResourceOptionFlags.None, 0);
        }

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

        private void CreateTargets()
        {
            this.colour = new D3D.Texture2D(this.device, Describe(this.width, this.height, DXGI.Format.R8G8B8A8_UNorm, 1, Samples, D3D.BindFlags.RenderTarget));
            this.colourView = new D3D.RenderTargetView(this.device, this.colour);
            this.depth = new D3D.Texture2D(this.device, Describe(this.width, this.height, DXGI.Format.D32_Float, 1, Samples, D3D.BindFlags.DepthStencil));
            this.depthView = new D3D.DepthStencilView(this.device, this.depth);
        }

        private static void Free<T>(ref T thing) where T : class, IDisposable
        {
            if (thing != null)
            {
                thing.Dispose();
                thing = null;
            }
        }

        private void FreeTargets()
        {
            this.context.OutputMerger.ResetTargets();
            Free(ref this.colourView);
            Free(ref this.colour);
            Free(ref this.depthView);
            Free(ref this.depth);
        }

        public void Resize(int wide, int high)
        {
            wide = Math.Max(8, wide);
            high = Math.Max(8, high);
            if (wide != this.width || high != this.height)
            {
                this.FreeTargets();
                this.width = wide;
                this.height = high;
                this.chain.ResizeBuffers(0, wide, high, DXGI.Format.Unknown, DXGI.SwapChainFlags.None);
                this.CreateTargets();
            }
        }

        public void Dispose()
        {
            this.ForgetTextures();
            this.FreeTargets();
            Free(ref this.lines);
            Free(ref this.viewBuffer);
            Free(ref this.meshBuffer);
            Free(ref this.chain);
            this.context.ClearState();
            this.context.Flush();
        }

        // ---- textures ----

        // Call when the bitmaps drawn with are disposed or replaced.
        public void ForgetTextures()
        {
            foreach (D3D.ShaderResourceView texture in this.textures.Values)
            {
                texture.Dispose();
            }
            this.textures.Clear();
        }

        private D3D.ShaderResourceView Upload(Bitmap image)
        {
            using (D3D.Texture2D texture = new D3D.Texture2D(this.device, Describe(image.Width, image.Height, DXGI.Format.B8G8R8X8_UNorm, 0, 1, D3D.BindFlags.RenderTarget | D3D.BindFlags.ShaderResource)))
            {
                BitmapData data = image.LockBits(new System.Drawing.Rectangle(0, 0, image.Width, image.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                this.context.UpdateSubresource(texture, 0, null, data.Scan0, data.Stride, 0);
                image.UnlockBits(data);
                D3D.ShaderResourceView made = new D3D.ShaderResourceView(this.device, texture);
                this.context.GenerateMips(made);
                return made;
            }
        }

        private D3D.ShaderResourceView TextureOf(Bitmap image)
        {
            D3D.ShaderResourceView texture;
            if (!this.textures.TryGetValue(image, out texture))
            {
                System.Diagnostics.Stopwatch perf = PerfLog.Enabled ? PerfLog.Start() : null;
                texture = this.Upload(image);
                this.textures[image] = texture;
                PerfLog.Write("texture.upload", "", perf, image.Width + "x" + image.Height);
            }
            return texture;
        }

        // ---- a frame ----

        // lamp: the way the light that goes with the camera shines.
        public void Begin(Color back, Matrix look, Matrix projection, Vector3 eye, Vector3 lamp)
        {
            // Used after its end, the card's driver reads freed memory: that cannot be caught and ends the program.
            if (this.chain == null || this.context.NativePointer == IntPtr.Zero || this.gpu.Dead || this.device.DeviceRemovedReason.Failure)
            {
                throw new InvalidOperationException("the graphics device was lost");
            }
            this.view.ViewProjection = look * projection;
            this.view.Look = look;
            this.view.Eye = eye;
            this.view.Lamp = lamp;
            this.view.Pull = 0f;
            this.view.Screen = new Vector2(this.width, this.height);
            this.SendView();
            this.context.ClearRenderTargetView(this.colourView, new RawColor4(back.R / 255f, back.G / 255f, back.B / 255f, 1f));
            this.context.ClearDepthStencilView(this.depthView, D3D.DepthStencilClearFlags.Depth, 1f, 0);
            this.Bind();
        }

        // Where another renderer puts its finished picture, under what is drawn here; Bind after it.
        public D3D.RenderTargetView Target
        {
            get { return this.colourView; }
        }

        public void Bind()
        {
            this.context.OutputMerger.SetTargets(this.depthView, this.colourView);
            this.context.Rasterizer.SetViewport(0, 0, this.width, this.height);
            this.context.VertexShader.SetConstantBuffers(0, this.viewBuffer, this.meshBuffer);
            this.context.PixelShader.SetConstantBuffers(0, this.viewBuffer, this.meshBuffer);
            this.context.PixelShader.SetSamplers(0, this.fine, this.held);
            this.context.PixelShader.SetShaderResource(1, this.sky);
        }

        private void SendView()
        {
            this.context.UpdateSubresource(ref this.view, this.viewBuffer);
        }

        private void SetPull(float pull)
        {
            if (this.view.Pull != pull)
            {
                this.view.Pull = pull;
                this.SendView();
            }
        }

        // A see-through mesh does not hide what is drawn after it.
        public void Mesh(ForzaMesh mesh, Matrix world, MeshStyle style, bool wireframe, bool bothSides)
        {
            if (!mesh.HasFaces)
            {
                return;
            }
            if (wireframe)
            {
                style.Alpha = 0.35f;     // the card draws a multisampled line wider than a pixel: a dense mesh would turn black
            }
            bool mixed = style.Alpha < 1f;
            MeshData data = new MeshData();
            data.World = world;
            data.Diffuse = new Vector4(style.Diffuse, style.Alpha);
            data.Emissive = new Vector4(style.Emissive, (style.Texture != null) ? 1f : 0f);
            data.Specular = new Vector4(style.Specular, style.SpecularPower);
            data.Extra = new Vector4(style.Reflection, 0f, 0f, 0f);
            this.SetPull(style.Over ? 0.00002f : wireframe ? 0.000002f : 0f);
            this.context.UpdateSubresource(ref data, this.meshBuffer);
            this.context.InputAssembler.InputLayout = this.meshLayout;
            this.context.InputAssembler.PrimitiveTopology = SharpDX.Direct3D.PrimitiveTopology.TriangleList;
            this.context.VertexShader.Set(this.meshVs);
            this.context.PixelShader.Set(this.meshPs);
            this.context.PixelShader.SetShaderResource(0, (style.Texture != null) ? this.TextureOf(style.Texture) : null);
            this.context.Rasterizer.State = wireframe ? this.wire : bothSides ? this.both : this.solid;
            this.context.OutputMerger.SetDepthStencilState(mixed ? this.depthRead : this.depthWrite);
            this.context.OutputMerger.SetBlendState(mixed ? this.over : this.opaque);
            mesh.Draw(this.gpu);
        }

        // It only hides what is drawn after it: its picture is there already.
        public void Depth(ForzaMesh mesh, Matrix world)
        {
            if (!mesh.HasFaces)
            {
                return;
            }
            MeshData data = new MeshData();
            data.World = world;
            this.SetPull(0f);
            this.context.UpdateSubresource(ref data, this.meshBuffer);
            this.context.InputAssembler.InputLayout = this.meshLayout;
            this.context.InputAssembler.PrimitiveTopology = SharpDX.Direct3D.PrimitiveTopology.TriangleList;
            this.context.VertexShader.Set(this.meshVs);
            this.context.PixelShader.Set(null);
            this.context.Rasterizer.State = this.solid;
            this.context.OutputMerger.SetDepthStencilState(this.depthWrite);
            mesh.Draw(this.gpu);
        }

        private void Send(VertexPositionColor[] points)
        {
            if (this.lines == null || this.linesRoom < points.Length)
            {
                Free(ref this.lines);
                this.linesRoom = Math.Max(1024, points.Length * 3 / 2);
                this.lines = new D3D.Buffer(this.device, this.linesRoom * VertexPositionColor.SizeInBytes, D3D.ResourceUsage.Dynamic, D3D.BindFlags.VertexBuffer, D3D.CpuAccessFlags.Write, D3D.ResourceOptionFlags.None, 0);
            }
            SharpDX.DataStream stream;
            this.context.MapSubresource(this.lines, D3D.MapMode.WriteDiscard, D3D.MapFlags.None, out stream);
            stream.WriteRange(points);
            this.context.UnmapSubresource(this.lines, 0);
            stream.Dispose();
            this.context.InputAssembler.SetVertexBuffers(0, new D3D.VertexBufferBinding(this.lines, VertexPositionColor.SizeInBytes, 0));
            this.context.Rasterizer.State = this.both;
            this.context.PixelShader.Set(this.plainPs);
            this.context.OutputMerger.SetBlendState(this.over);
        }

        // Pairs of points. onTop: the model does not hide them.
        public void Lines(VertexPositionColor[] points, bool onTop)
        {
            if (points.Length < 2)
            {
                return;
            }
            this.SetPull(0f);
            this.Send(points);
            this.context.InputAssembler.InputLayout = this.lineLayout;
            this.context.InputAssembler.PrimitiveTopology = SharpDX.Direct3D.PrimitiveTopology.LineList;
            this.context.VertexShader.Set(this.lineVs);
            this.context.OutputMerger.SetDepthStencilState(onTop ? this.depthNone : this.depthWrite);
            this.context.Draw(points.Length / 2 * 2, 0);
        }

        // See-through triangles over the model, a little nearer so that they do not fight with the faces they cover, both sides.
        public void Faces(VertexPositionColor[] points)
        {
            if (points.Length < 3)
            {
                return;
            }
            this.SetPull(0.00002f);
            this.Send(points);
            this.context.InputAssembler.InputLayout = this.lineLayout;
            this.context.InputAssembler.PrimitiveTopology = SharpDX.Direct3D.PrimitiveTopology.TriangleList;
            this.context.VertexShader.Set(this.lineVs);
            this.context.OutputMerger.SetDepthStencilState(this.depthRead);
            this.context.Draw(points.Length / 3 * 3, 0);
        }

        // Square dots of a fixed size in pixels, whatever the zoom.
        public void Dots(VertexPositionColor[] points, float pixels, bool onTop)
        {
            if (points.Length == 0)
            {
                return;
            }
            this.view.DotSize = pixels;
            this.view.Pull = 0.00004f;
            this.SendView();
            this.Send(points);
            this.context.InputAssembler.InputLayout = this.dotLayout;
            this.context.InputAssembler.PrimitiveTopology = SharpDX.Direct3D.PrimitiveTopology.TriangleStrip;
            this.context.VertexShader.Set(this.dotVs);
            this.context.OutputMerger.SetDepthStencilState(onTop ? this.depthNone : this.depthRead);
            this.context.DrawInstanced(4, points.Length, 0, 0);
        }

        public void End()
        {
            this.context.OutputMerger.ResetTargets();
            using (D3D.Texture2D back = D3D.Resource.FromSwapChain<D3D.Texture2D>(this.chain, 0))
            {
                this.context.ResolveSubresource(this.colour, 0, back, 0, DXGI.Format.R8G8B8A8_UNorm);
            }
            SharpDX.Result result = this.chain.Present((this.clock.ElapsedMilliseconds < 8) ? 1 : 0, DXGI.PresentFlags.None);      // no more pictures than the monitor shows
            this.clock.Restart();
            if (result.Failure || this.device.DeviceRemovedReason.Failure)
            {
                throw new InvalidOperationException("the graphics device was lost");
            }
        }

        // What was drawn last.
        public Bitmap Picture()
        {
            D3D.Texture2DDescription d = Describe(this.width, this.height, DXGI.Format.R8G8B8A8_UNorm, 1, 1, D3D.BindFlags.None);
            using (D3D.Texture2D flat = new D3D.Texture2D(this.device, d))
            {
                this.context.ResolveSubresource(this.colour, 0, flat, 0, DXGI.Format.R8G8B8A8_UNorm);
                d.Usage = D3D.ResourceUsage.Staging;
                d.CpuAccessFlags = D3D.CpuAccessFlags.Read;
                using (D3D.Texture2D copy = new D3D.Texture2D(this.device, d))
                {
                    this.context.CopyResource(flat, copy);
                    SharpDX.DataBox box = this.context.MapSubresource(copy, 0, D3D.MapMode.Read, D3D.MapFlags.None);
                    Bitmap bitmap = new Bitmap(this.width, this.height, PixelFormat.Format32bppRgb);
                    BitmapData data = bitmap.LockBits(new System.Drawing.Rectangle(0, 0, this.width, this.height), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
                    int[] line = new int[this.width];
                    for (int y = 0; y < this.height; y++)
                    {
                        Marshal.Copy(new IntPtr(box.DataPointer.ToInt64() + ((long) y * box.RowPitch)), line, 0, this.width);
                        for (int x = 0; x < this.width; x++)
                        {
                            int p = line[x];        // R and B change places
                            line[x] = (p & 0xFF00) | ((p & 0xFF) << 16) | ((p >> 16) & 0xFF);
                        }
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
