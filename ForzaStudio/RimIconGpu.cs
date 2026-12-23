namespace ForzaStudio
{
    using Microsoft.Xna.Framework;
    using System;
    using System.Collections.Generic;

    // The shop icons on the card: one renderer for a run of rims.
    internal sealed class RimIconGpu : IDisposable
    {
        private const int Over = GameRenderer.CutoutOver;      // with 4 samples a pixel: 16 samples, as RimIcon
        private const float Light = 1.6f;
        private readonly RimShop shop;
        private GameRenderer renderer;
        private readonly Camera camera = new Camera(null);

        public RimIconGpu(RimShop shop)
        {
            this.shop = shop;
            this.renderer = new GameRenderer(IntPtr.Zero, shop.Icon.Width * Over, shop.Icon.Height * Over);
            Gpu.Work(delegate { this.renderer.SetScenery(GameScenery.Get(null, null)); });
        }

        // The rim cut out, as RimIcon.Render: BGRA rows, straight alpha.
        public byte[] Pixels(RimFiles files, RimView rim)
        {
            byte[] pixels = null;
            Gpu.Work(delegate { pixels = this.Draw(files, rim); });
            return pixels;
        }

        private byte[] Draw(RimFiles files, RimView rim)
        {
            this.renderer.Clear();
            this.renderer.ForgetTextures();
            List<ForzaMesh> meshes = new List<ForzaMesh>();
            double radius = 0;
            files.Meshes(rim, rim.LodOf(0), rim.Inches, false, delegate(ForzaMesh mesh, GameMaterial material, Vector4[] baked)
            {
                meshes.Add(mesh);
                foreach (ForzaVertex v in mesh.Vertices) { radius = Math.Max(radius, Math.Sqrt((v.position.Y * v.position.Y) + (v.position.Z * v.position.Z))); }
                this.renderer.Add(mesh, material, baked);
            });
            // The game's icons are seen in perspective, the dark inside of the rim through the spokes.
            double away = 0.8, face = 0;
            foreach (ForzaMesh mesh in meshes) { foreach (ForzaVertex v in mesh.Vertices) { face = Math.Min(face, v.position.X); } }
            double half = radius * this.shop.Icon.Height / this.shop.RimPixels;       // metres from the middle to the top edge of the picture
            double side = this.shop.Angle * Math.PI / 180, up = side * 0.35, middle = (side > 0) ? face * 0.4 : 0;
            Vector3 eye = new Vector3((float) (((side > 0) ? middle : face) - (Math.Cos(side) * away)), (float) (Math.Sin(up) * away), (float) (Math.Sin(side) * away));
            this.camera.LookFrom(eye, new Vector3((float) middle, 0f, 0f));
            this.camera.FieldOfViewDegrees = (float) (2 * Math.Atan(half / away) * 180 / Math.PI);
            this.renderer.BothSides = side > 0;
            this.renderer.Brighter = Light;
            byte[] pixels = this.renderer.Cutout(this.camera, this.shop.Icon.Width, this.shop.Icon.Height);
            foreach (ForzaMesh mesh in meshes) { mesh.Dispose(); }
            return pixels;
        }

        public void Dispose()
        {
            if (this.renderer != null) { this.renderer.Dispose(); this.renderer = null; }
        }
    }
}
