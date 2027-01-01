namespace ForzaStudio
{
    using Microsoft.Xna.Framework;
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Drawing.Drawing2D;
    using System.Drawing.Imaging;
    using System.IO;
    using System.Linq;
    using System.Runtime.InteropServices;
    using System.Windows.Forms;

    // The car list picture of a car whose game has none (Horizon's traffic cars), drawn by the Game view (Dan 2027-01-01): 768x288, the
    // 3/4 view at the left (608x288) and the side one (288x160) turned upright at the right, with the cameras of the game's own
    // Media\ThumbnailCamSettings.xml, cut out on a transparent background as the official ones.
    internal sealed partial class GameViewForm
    {
        public const int PhotoWidth = 768, PhotoHeight = 288;
        private bool photo;         // made for a picture, never shown: no scenery is read

        // The picture as an .xds (A8R8G8B8, one level, the size and form of FM4's and FH's own), or null and why.
        public static byte[] Photo(string gameRoot, string carZip, string media, out string problem)
        {
            byte[] made = null;
            string why = null;
            MethodInvoker work = delegate
            {
                try
                {
                    made = Draw(gameRoot, carZip, media);
                }
                catch (Exception e)
                {
                    why = e.Message;
                }
            };
            // the graphics card is shared with the open views: on their thread (a port runs on another one)
            Form window = Application.OpenForms.Cast<Form>().FirstOrDefault(f => f.IsHandleCreated && !f.IsDisposed);
            if (window != null && window.InvokeRequired)
            {
                window.Invoke(work);
            }
            else
            {
                work();
            }
            problem = why;
            return made;
        }

        private static byte[] Draw(string gameRoot, string carZip, string media)
        {
            ForzaZip zip = new ForzaZip(carZip);
            ForzaZip.Entry entry = zip.Entries.FirstOrDefault(e => string.Equals(Path.GetFileName(e.Name), media + ".carbin", StringComparison.OrdinalIgnoreCase));
            string path = ThumbnailCamera.PathFor(gameRoot);
            if (entry == null || path == null || !File.Exists(path))
            {
                throw new InvalidOperationException((entry == null) ? "the car has no main model" : "the game has no ThumbnailCamSettings.xml");
            }
            long car;
            using (SqliteDatabase db = SqliteDatabase.FromBytes(File.ReadAllBytes(CarMake.DatabasePath(gameRoot))))
            {
                object id = db.Scalar("SELECT Id FROM Data_Car WHERE MediaName = ? COLLATE NOCASE", media);
                if (id == null)
                {
                    throw new InvalidOperationException("the car is not in the game's database");
                }
                car = Convert.ToInt64(id, System.Globalization.CultureInfo.InvariantCulture);
            }
            List<ThumbnailCamera> cameras = ThumbnailCamera.Load(path);
            bool own;
            ThumbnailCamera main = ThumbnailCamera.Find(cameras, car, ThumbnailCamera.MainWidth, ThumbnailCamera.MainHeight, out own);
            ThumbnailCamera side = ThumbnailCamera.Find(cameras, car, ThumbnailCamera.SideWidth, ThumbnailCamera.SideHeight, out own);
            if (main == null || side == null)
            {
                throw new InvalidOperationException("ThumbnailCamSettings.xml has no default camera");
            }
            using (GameViewForm form = new GameViewForm(zip, entry, "", media, gameRoot))
            using (Bitmap canvas = new Bitmap(PhotoWidth, PhotoHeight, PixelFormat.Format32bppArgb))
            {
                form.photo = true;
                form.view = 0;      // LOD 1 by itself for a car without a close-up model
                form.LoadCar();     // never shown: no window handle, nothing drawn by the panel
                if (form.meshes.Count == 0 || form.car == null)
                {
                    throw new InvalidOperationException((form.car == null) ? "the car is not in the game's database" : "the model is empty");
                }
                using (Bitmap front = form.viewport.Shot(main))
                using (Bitmap upright = form.viewport.Shot(side))
                using (Graphics graphics = Graphics.FromImage(canvas))
                {
                    upright.RotateFlip(RotateFlipType.Rotate270FlipNone);      // the ground to the right
                    graphics.Clear(System.Drawing.Color.Transparent);
                    graphics.CompositingMode = CompositingMode.SourceCopy;
                    graphics.DrawImage(front, new System.Drawing.Rectangle(0, 0, front.Width, front.Height));
                    graphics.DrawImage(upright, new System.Drawing.Rectangle(ThumbnailCamera.MainWidth, 0, upright.Width, upright.Height));
                }
                return ToXds(canvas);
            }
        }

        private static byte[] ToXds(Bitmap canvas)
        {
            byte[] pixels = new byte[canvas.Width * canvas.Height * 4];
            BitmapData data = canvas.LockBits(new System.Drawing.Rectangle(0, 0, canvas.Width, canvas.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
            canvas.UnlockBits(data);
            if (!Enumerable.Range(0, pixels.Length / 4).Any(i => pixels[(i * 4) + 3] > 128))
            {
                throw new InvalidOperationException("the picture came out empty");
            }
            XdsTexture result = XdsTexture.Create(canvas.Width, canvas.Height, DxtFormat.A8R8G8B8, false, 1);
            result.WriteLevelBlocks(0, pixels);
            return result.ToBytes();
        }

        internal sealed partial class ViewPanel
        {
            // The car from a thumbnail camera of the game, cut out, its shadow under it.
            public Bitmap Shot(ThumbnailCamera from)
            {
                int wide = from.Width, high = from.Height;
                Camera eye = new Camera(null);
                Vector3 position = CarCamera.ToModel(from.Position);
                eye.LookFrom(position, position + Vector3.Normalize(CarCamera.ToModel(from.Facing)));
                eye.FieldOfViewDegrees = from.Fov;
                this.Fit(eye, Vector3.Normalize(CarCamera.ToModel(from.Facing)), position, wide, high);
                byte[] pixels = null;
                Gpu.Work(delegate
                {
                    using (GameRenderer drawer = new GameRenderer(IntPtr.Zero, wide * GameRenderer.CutoutOver, high * GameRenderer.CutoutOver))
                    {
                        drawer.SetScenery(GameScenery.Get(null, null));
                        drawer.SetGround(this.ground, this.under);
                        foreach (Item item in this.items)
                        {
                            if (!string.Equals(item.Mesh.MaterialName, "numberplate", StringComparison.OrdinalIgnoreCase))    // the ports leave Horizon's plates out
                            {
                                drawer.Add(item.Mesh, item.Material, item.Baked);
                            }
                        }
                        drawer.Paint = this.bodyColor ?? new Vector3(0.26f);
                        pixels = drawer.Cutout(eye, wide, high);
                    }
                });
                Bitmap picture = new Bitmap(wide, high, PixelFormat.Format32bppArgb);
                this.Shadow(picture, eye);
                using (Bitmap cut = new Bitmap(wide, high, PixelFormat.Format32bppArgb))
                using (Graphics graphics = Graphics.FromImage(picture))
                {
                    BitmapData data = cut.LockBits(new System.Drawing.Rectangle(0, 0, wide, high), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                    Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
                    cut.UnlockBits(data);
                    graphics.DrawImage(cut, new System.Drawing.Rectangle(0, 0, wide, high));
                }
                return picture;
            }

            // The game's cameras are made for cars: a lorry or a bus is seen from farther, in the middle of the picture.
            private void Fit(Camera eye, Vector3 facing, Vector3 position, int wide, int high)
            {
                Vector3 min, max;
                this.Bounds3(out min, out max);
                Vector3 middle = (min + max) * 0.5f;
                float away = (middle - position).Length();
                for (int i = 0; i < 80 && !this.Inside(eye, wide, high); i++)
                {
                    eye.LookFrom(middle - (facing * away), middle);
                    away *= 1.04f;
                }
            }

            private bool Inside(Camera eye, int wide, int high)
            {
                eye.Update(wide, high);
                Microsoft.Xna.Framework.Matrix view = eye.View * eye.Projection;
                foreach (Item item in this.items)
                {
                    for (int i = 0; i < item.Mesh.Vertices.Length; i += 5)
                    {
                        Vector4 p = Vector4.Transform(item.Mesh.Vertices[i].position, view);
                        if (p.W <= 0f || Math.Abs(p.X) > p.W * 0.985f || Math.Abs(p.Y) > p.W * 0.985f)
                        {
                            return false;
                        }
                    }
                }
                return true;
            }

            // Soft ovals on the ground, as large as the car at the outside.
            private void Shadow(Bitmap picture, Camera eye)
            {
                Vector3 min, max;
                this.Bounds3(out min, out max);
                eye.Update(picture.Width, picture.Height);
                Microsoft.Xna.Framework.Matrix view = eye.View * eye.Projection;
                using (Graphics graphics = Graphics.FromImage(picture))
                using (Brush dark = new SolidBrush(System.Drawing.Color.FromArgb(26, 0, 0, 0)))
                {
                    graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    for (int step = 0; step < 12; step++)
                    {
                        float size = 1.02f - (step * 0.025f);
                        PointF[] edge = new PointF[48];
                        for (int i = 0; i < edge.Length; i++)
                        {
                            // between an oval and the car's rectangle
                            double angle = i * Math.PI * 2 / edge.Length, c = Math.Cos(angle), s = Math.Sin(angle);
                            float x = (float) (Math.Sign(c) * Math.Pow(Math.Abs(c), 0.5)) * size, z = (float) (Math.Sign(s) * Math.Pow(Math.Abs(s), 0.5)) * size;
                            Vector4 p = Vector4.Transform(new Vector3(((min.X + max.X) + (x * (max.X - min.X))) * 0.5f, this.ground, ((min.Z + max.Z) + (z * (max.Z - min.Z))) * 0.5f), view);
                            if (p.W <= 0f)
                            {
                                return;
                            }
                            edge[i] = new PointF((1f + (p.X / p.W)) * 0.5f * picture.Width, (1f - (p.Y / p.W)) * 0.5f * picture.Height);
                        }
                        graphics.FillPolygon(dark, edge);
                    }
                }
            }
        }
    }
}
