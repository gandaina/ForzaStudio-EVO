namespace ForzaStudio
{
    using SharpDX.Mathematics.Interop;
    using System;
    using System.Runtime.InteropServices;
    using D3D = SharpDX.Direct3D11;
    using DXGI = SharpDX.DXGI;

    // What is drawn, without scenery, ground and glow, on a transparent background: the shop icon of a rim.
    internal sealed partial class GameRenderer
    {
        public const int CutoutOver = 2;        // the renderer's own size, in times the picture's each way (Cutout.hlsl)

        public bool BothSides;                  // the back of the faces too: the outside of a rim's barrel is not modelled

        // wide x high pixels, BGRA rows from the top, straight alpha.
        public byte[] Cutout(Camera camera, int wide, int high)
        {
            if (this.gpu.Dead)
            {
                throw new InvalidOperationException("the graphics device was made again");
            }
            this.frames = 0;
            this.SetStates();
            this.Bring();
            camera.Update(this.width, this.height);
            this.SetFrame(camera);
            this.SendFrame();
            this.Unbind();
            this.context.Rasterizer.SetViewport(0, 0, this.width, this.height);
            this.context.OutputMerger.SetTargets(this.depth.Depth, this.colour.Draw);
            this.context.ClearDepthStencilView(this.depth.Depth, D3D.DepthStencilClearFlags.Depth, 1f, 0);
            this.context.ClearRenderTargetView(this.colour.Draw, new RawColor4(0f, 0f, 0f, 0f));
            this.DrawCar(camera);
            this.context.OutputMerger.ResetTargets();
            this.Unbind();
            using (Target target = this.ColourTarget(wide, high, DXGI.Format.B8G8R8A8_UNorm, 1, 1))
            {
                this.Full(this.gpu.Pixel("CutoutPS"));
                this.context.Rasterizer.SetViewport(0, 0, wide, high);
                this.context.OutputMerger.SetTargets(target.Draw);
                this.context.PixelShader.SetShaderResource(9, this.colour.Read);
                this.context.Draw(3, 0);
                this.context.OutputMerger.ResetTargets();
                this.Unbind();
                D3D.Texture2DDescription d = Describe(wide, high, DXGI.Format.B8G8R8A8_UNorm, 1, 1, D3D.BindFlags.None);
                d.Usage = D3D.ResourceUsage.Staging;
                d.CpuAccessFlags = D3D.CpuAccessFlags.Read;
                using (D3D.Texture2D copy = new D3D.Texture2D(this.device, d))
                {
                    this.context.CopyResource(target.Texture, copy);
                    SharpDX.DataBox box = this.context.MapSubresource(copy, 0, D3D.MapMode.Read, D3D.MapFlags.None);
                    byte[] pixels = new byte[wide * high * 4];
                    for (int y = 0; y < high; y++)
                    {
                        Marshal.Copy(new IntPtr(box.DataPointer.ToInt64() + ((long) y * box.RowPitch)), pixels, y * wide * 4, wide * 4);
                    }
                    this.context.UnmapSubresource(copy, 0);
                    return pixels;
                }
            }
        }
    }
}
