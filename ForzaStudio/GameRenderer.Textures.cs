namespace ForzaStudio
{
    using System;
    using System.Runtime.InteropServices;
    using D3D = SharpDX.Direct3D11;
    using DXGI = SharpDX.DXGI;

    // Texture files decoded by the graphics card (Textures.hlsl): the file's bytes go up as they are, a shader puts the blocks in rows,
    // the card's own BC decoder turns them into a picture and makes its mips. On the processor the same took 0.3 to 4 s a car.
    internal sealed partial class GameRenderer
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct FileLayout
        {
            public uint Start, Pitch, BytesLog, Endian, ShiftX, ShiftY, Tiled, RowBytes, Kind;
            public float Opacity, Unused0, Unused1;
        }

        private static DXGI.Format BlocksOf(DxtFormat codec)
        {
            switch (codec)
            {
                case DxtFormat.Dxt1: return DXGI.Format.BC1_UNorm;
                case DxtFormat.Dxt3: return DXGI.Format.BC2_UNorm;
                case DxtFormat.Dxt5: return DXGI.Format.BC3_UNorm;
                case DxtFormat.Dxn: return DXGI.Format.BC5_UNorm;
                case DxtFormat.Dxt5A: return DXGI.Format.BC4_UNorm;
            }
            return DXGI.Format.Unknown;
        }

        private D3D.ShaderResourceView Raw(byte[] data)
        {
            int size = Math.Max(4, (data.Length + 3) & ~3);
            D3D.BufferDescription d = new D3D.BufferDescription(size, D3D.ResourceUsage.Default, D3D.BindFlags.ShaderResource, D3D.CpuAccessFlags.None, D3D.ResourceOptionFlags.BufferAllowRawViews, 0);
            using (D3D.Buffer buffer = new D3D.Buffer(this.device, d))
            {
                GCHandle pin = GCHandle.Alloc(data, GCHandleType.Pinned);
                try
                {
                    this.context.UpdateSubresource(buffer, 0, new D3D.ResourceRegion(0, 0, 0, data.Length & ~3, 1, 1), pin.AddrOfPinnedObject(), 0, 0);
                }
                finally
                {
                    pin.Free();
                }
                D3D.ShaderResourceViewDescription r = new D3D.ShaderResourceViewDescription();
                r.Format = DXGI.Format.R32_Typeless;
                r.Dimension = SharpDX.Direct3D.ShaderResourceViewDimension.ExtendedBuffer;
                r.BufferEx.ElementCount = size / 4;
                r.BufferEx.Flags = D3D.ShaderResourceViewExtendedBufferFlags.Raw;
                return new D3D.ShaderResourceView(this.device, buffer, r);
            }
        }

        // A picture drawn over the whole of a target by one of Textures.hlsl's shaders.
        private void Cover(string shader, D3D.Buffer layout, D3D.ShaderResourceView file, D3D.ShaderResourceView blocks, D3D.RenderTargetView target, int wide, int high)
        {
            this.Full(this.gpu.Pixel(shader));
            this.context.Rasterizer.SetViewport(0, 0, wide, high);
            this.context.OutputMerger.SetTargets(target);
            this.context.PixelShader.SetConstantBuffer(0, layout);
            this.context.PixelShader.SetShaderResources(0, file, blocks);
            this.context.Draw(3, 0);
            this.context.OutputMerger.ResetTargets();
            this.context.PixelShader.SetShaderResources(0, (D3D.ShaderResourceView) null, null);
            this.context.PixelShader.SetConstantBuffer(0, this.frameBuffer);
        }

        // Changes the states of the device: never between two draws of a frame (Bring).
        private D3D.ShaderResourceView Decode(GamePicture picture, bool colours)
        {
            XdsTexture from = picture.File;
            XdsTexture.Level level = from.GetLevel(0);
            DXGI.Format blocks = BlocksOf(from.Codec);
            FileLayout layout = new FileLayout();
            layout.Start = (uint) level.Offset;
            layout.Pitch = (uint) level.PitchBlocks;
            layout.BytesLog = (uint) XdsTexture.Log2Floor(from.BytesPerBlock);
            layout.Endian = (uint) from.Endian;
            layout.ShiftX = (uint) level.OffsetXBlocks;
            layout.ShiftY = (uint) level.OffsetYBlocks;
            layout.Tiled = from.Tiled ? 1u : 0u;
            layout.RowBytes = (uint) XdsTexture.Align(level.PitchBlocks * from.BytesPerBlock, 256);
            layout.Kind = (from.Codec == DxtFormat.Dxn) ? 1u : (from.Codec == DxtFormat.Dxt5A) ? 2u : 0u;
            layout.Opacity = picture.Opacity;
            D3D.Texture2DDescription d = Describe(level.Width, level.Height, DXGI.Format.B8G8R8A8_Typeless, 0, 1, D3D.BindFlags.RenderTarget | D3D.BindFlags.ShaderResource);
            using (D3D.Buffer numbers = D3D.Buffer.Create(this.device, D3D.BindFlags.ConstantBuffer, ref layout))
            using (D3D.ShaderResourceView file = this.Raw(from.Data))
            using (D3D.Texture2D texture = new D3D.Texture2D(this.device, d))
            {
                // Stored values: written as they are, read as sRGB when they are colours.
                D3D.RenderTargetViewDescription t = new D3D.RenderTargetViewDescription();
                t.Format = DXGI.Format.B8G8R8A8_UNorm;
                t.Dimension = D3D.RenderTargetViewDimension.Texture2D;
                using (D3D.RenderTargetView target = new D3D.RenderTargetView(this.device, texture, t))
                {
                    if (blocks == DXGI.Format.Unknown)
                    {
                        this.Cover("PlainTexelPS", numbers, file, null, target, level.Width, level.Height);
                    }
                    else
                    {
                        DXGI.Format words = (from.BytesPerBlock == 8) ? DXGI.Format.R32G32_UInt : DXGI.Format.R32G32B32A32_UInt;
                        using (D3D.Texture2D rows = new D3D.Texture2D(this.device, Describe(level.WidthBlocks, level.HeightBlocks, words, 1, 1, D3D.BindFlags.RenderTarget)))
                        using (D3D.RenderTargetView rowsView = new D3D.RenderTargetView(this.device, rows))
                        using (D3D.Texture2D packed = new D3D.Texture2D(this.device, Describe(level.WidthBlocks * 4, level.HeightBlocks * 4, blocks, 1, 1, D3D.BindFlags.ShaderResource)))
                        using (D3D.ShaderResourceView packedView = new D3D.ShaderResourceView(this.device, packed))
                        {
                            this.Cover("WordsPS", numbers, file, null, rowsView, level.WidthBlocks, level.HeightBlocks);
                            this.context.CopySubresourceRegion(rows, 0, null, packed, 0);
                            this.Cover("TexelPS", numbers, null, packedView, target, level.Width, level.Height);
                        }
                    }
                }
                D3D.ShaderResourceViewDescription r = new D3D.ShaderResourceViewDescription();
                r.Format = colours ? DXGI.Format.B8G8R8A8_UNorm_SRgb : DXGI.Format.B8G8R8A8_UNorm;
                r.Dimension = SharpDX.Direct3D.ShaderResourceViewDimension.Texture2D;
                r.Texture2D.MipLevels = -1;
                D3D.ShaderResourceView view = new D3D.ShaderResourceView(this.device, texture, r);
                this.context.GenerateMips(view);
                return view;
            }
        }

        // The pictures of what is on show, before the frame begins.
        private void Bring()
        {
            int had = this.textures.Count;
            foreach (Item item in this.items)
            {
                this.TextureOf(item.Material.Colour, true, this.white);
                this.TextureOf(item.Material.Normal, false, this.flat);
            }
            if (this.textures.Count > had)
            {
                this.context.Flush();       // the card lets go of the files' bytes now
            }
        }

        // A home screen's photograph, LogLuv in rows, as light in half floats.
        private D3D.ShaderResourceView PhotoOf(byte[] texels, int wide, int high)
        {
            FileLayout layout = new FileLayout();
            layout.BytesLog = 2;
            layout.RowBytes = (uint) wide * 4;
            using (D3D.Buffer numbers = D3D.Buffer.Create(this.device, D3D.BindFlags.ConstantBuffer, ref layout))
            using (D3D.ShaderResourceView file = this.Raw(texels))
            using (D3D.Texture2D texture = new D3D.Texture2D(this.device, Describe(wide, high, DXGI.Format.R16G16B16A16_Float, 0, 1, D3D.BindFlags.RenderTarget | D3D.BindFlags.ShaderResource)))
            {
                D3D.RenderTargetViewDescription t = new D3D.RenderTargetViewDescription();
                t.Format = DXGI.Format.R16G16B16A16_Float;
                t.Dimension = D3D.RenderTargetViewDimension.Texture2D;
                using (D3D.RenderTargetView target = new D3D.RenderTargetView(this.device, texture, t))
                {
                    this.Cover("LogLuvPS", numbers, file, null, target, wide, high);
                }
                D3D.ShaderResourceView view = new D3D.ShaderResourceView(this.device, texture);
                this.context.GenerateMips(view);
                return view;
            }
        }
    }
}
