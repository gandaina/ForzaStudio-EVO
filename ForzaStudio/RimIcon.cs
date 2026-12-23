using System;
using System.Collections.Generic;
using System.Drawing;
using Microsoft.Xna.Framework;

namespace ForzaStudio
{
    // A rim cut out for its shop icon (RimPack, RimShop), drawn in software when there is no graphics device (RimIconGpu): front
    // view, transparent around.
    internal static class RimIcon
    {
        private const int Samples = 4;

        // texture: the rim's file of that name, or null.
        // BGRA rows, straight alpha, the size of the game's icons.
        public static byte[] Render(RimShop shop, GameWheelModel model, Func<string, byte[]> texture)
        {
            int width = shop.Icon.Width, height = shop.Icon.Height;
            double diameter = shop.RimPixels, centerY = height / 2.0;
            int lod = model.HasLod(0) ? 0 : 1;
            List<GameWheelModel.Mesh> meshes = model.Meshes.FindAll(delegate(GameWheelModel.Mesh m)
            {
                return m.Lod == lod && !GameWheelModel.IsTire(m.Material) && !GameWheelModel.IsBlur(m.Material);
            });
            byte[] file = ((lod == 0) ? texture("wheel_lod0.xds") : null) ?? texture("wheel.xds");
            byte[] pixels = null;
            int textureWidth = 0, textureHeight = 0;
            if (file != null)
            {
                XdsTexture xds = new XdsTexture(file);
                pixels = xds.DecodeLevel(0);
                textureWidth = xds.Width;
                textureHeight = xds.Height;
            }

            double radius = 0;
            foreach (GameWheelModel.Mesh mesh in meshes)
            {
                foreach (Vector3 p in mesh.Base)
                {
                    radius = Math.Max(radius, Math.Sqrt((p.Y * p.Y) + (p.Z * p.Z)));
                }
            }
            int w = width * Samples, h = height * Samples;
            float[] depth = new float[w * h];
            float[] color = new float[w * h * 3];
            for (int i = 0; i < depth.Length; i++)
            {
                depth[i] = float.MaxValue;
            }
            double scale = (radius > 0) ? diameter * Samples / (2 * radius) : 1;
            Vector3 light = Vector3.Normalize(new Vector3(-0.75f, 0.6f, -0.3f));     // the outer face looks towards -X
            Vector3 half = Vector3.Normalize(light + new Vector3(-1, 0, 0));
            foreach (GameWheelModel.Mesh mesh in meshes)
            {
                // The colour picture belongs to these materials only (GameCarFiles.Materials); wheel_black is the dark inside.
                string material = (mesh.Material ?? "").ToLowerInvariant();
                bool textured = pixels != null && (material == "rim" || material == "inner_rim" || material == "outer_rim" || material == "wheel_emblem");
                float plain = (material == "wheel_black") ? 0.04f : material.StartsWith("chrome", StringComparison.Ordinal) ? 0.75f : 0.5f;
                for (int i = 0; i + 2 < mesh.Indices.Length; i += 3)
                {
                    int a = mesh.Indices[i], b = mesh.Indices[i + 1], c = mesh.Indices[i + 2];
                    if (a < 0 || b < 0 || c < 0 || a >= mesh.Base.Length || b >= mesh.Base.Length || c >= mesh.Base.Length)
                    {
                        continue;
                    }
                    double ax = (w / 2.0) + (mesh.Base[a].Z * scale), ay = (centerY * Samples) - (mesh.Base[a].Y * scale);
                    double bx = (w / 2.0) + (mesh.Base[b].Z * scale), by = (centerY * Samples) - (mesh.Base[b].Y * scale);
                    double cx = (w / 2.0) + (mesh.Base[c].Z * scale), cy = (centerY * Samples) - (mesh.Base[c].Y * scale);
                    double area = ((bx - ax) * (cy - ay)) - ((cx - ax) * (by - ay));
                    if (Math.Abs(area) < 1e-9)
                    {
                        continue;
                    }
                    int x0 = Math.Max(0, (int) Math.Floor(Math.Min(ax, Math.Min(bx, cx)))), x1 = Math.Min(w - 1, (int) Math.Ceiling(Math.Max(ax, Math.Max(bx, cx))));
                    int y0 = Math.Max(0, (int) Math.Floor(Math.Min(ay, Math.Min(by, cy)))), y1 = Math.Min(h - 1, (int) Math.Ceiling(Math.Max(ay, Math.Max(by, cy))));
                    ForzaVertex va = mesh.Vertices[a], vb = mesh.Vertices[b], vc = mesh.Vertices[c];
                    for (int y = y0; y <= y1; y++)
                    {
                        for (int x = x0; x <= x1; x++)
                        {
                            double px = x + 0.5, py = y + 0.5;
                            float u = (float) ((((bx - px) * (cy - py)) - ((cx - px) * (by - py))) / area);
                            float v = (float) ((((cx - px) * (ay - py)) - ((ax - px) * (cy - py))) / area);
                            float t = 1 - u - v;
                            if (u < -1e-5f || v < -1e-5f || t < -1e-5f)
                            {
                                continue;
                            }
                            float z = (u * mesh.Base[a].X) + (v * mesh.Base[b].X) + (t * mesh.Base[c].X);
                            int at = (y * w) + x;
                            if (z >= depth[at])
                            {
                                continue;
                            }
                            depth[at] = z;
                            Vector3 normal = (va.normal * u) + (vb.normal * v) + (vc.normal * t);
                            if (normal.LengthSquared() > 1e-9f)
                            {
                                normal.Normalize();
                            }
                            if (normal.X > 0)
                            {
                                normal = -normal;
                            }
                            float lit = 0.22f + (0.68f * Math.Max(0, Vector3.Dot(normal, light)));
                            float shine = (float) Math.Pow(Math.Max(0, Vector3.Dot(normal, half)), 24) * 0.22f;
                            float red = plain, green = plain, blue = plain;
                            if (textured)
                            {
                                Vector2 uv = (va.texture0 * u) + (vb.texture0 * v) + (vc.texture0 * t);
                                int o = ((Wrap((int) Math.Floor((1 - uv.Y) * textureHeight), textureHeight) * textureWidth) + Wrap((int) Math.Floor(uv.X * textureWidth), textureWidth)) * 4;
                                blue = pixels[o] / 255f;
                                green = pixels[o + 1] / 255f;
                                red = pixels[o + 2] / 255f;
                            }
                            color[at * 3] = Math.Min(1, (blue * lit) + shine);
                            color[(at * 3) + 1] = Math.Min(1, (green * lit) + shine);
                            color[(at * 3) + 2] = Math.Min(1, (red * lit) + shine);
                        }
                    }
                }
            }

            byte[] image = new byte[width * height * 4];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    float red = 0, green = 0, blue = 0;
                    int hit = 0;
                    for (int s = 0; s < Samples * Samples; s++)
                    {
                        int at = (((y * Samples) + (s / Samples)) * w) + (x * Samples) + (s % Samples);
                        if (depth[at] < float.MaxValue)
                        {
                            hit++;
                            blue += color[at * 3];
                            green += color[(at * 3) + 1];
                            red += color[(at * 3) + 2];
                        }
                    }
                    if (hit > 0)
                    {
                        int o = ((y * width) + x) * 4;
                        image[o] = (byte) (255 * blue / hit);
                        image[o + 1] = (byte) (255 * green / hit);
                        image[o + 2] = (byte) (255 * red / hit);
                        image[o + 3] = (byte) (255 * hit / (Samples * Samples));
                    }
                }
            }
            return image;
        }

        public static Bitmap Preview(byte[] icon)
        {
            return new XdsTexture(icon).GetLevelBitmap(0);
        }

        private static int Wrap(int value, int size)
        {
            int rest = value % size;
            return (rest < 0) ? rest + size : rest;
        }
    }
}
