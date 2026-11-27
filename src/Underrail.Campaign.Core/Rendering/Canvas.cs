using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using XRectangle = Microsoft.Xna.Framework.Rectangle;

namespace Underrail.Campaign.Core.Rendering
{
    /// <summary>A premultiplied BGRA pixel buffer (WPF Pbgra32 / GDI Format32bppPArgb layout) with sprite blending.</summary>
    public sealed class Canvas
    {
        public Canvas(int width, int height, uint background = 0xFF000000)
        {
            Width = width;
            Height = height;
            Background = background;
            Pixels = new uint[width * height];
            Clear(new XRectangle(0, 0, width, height));
        }

        public int Width { get; }
        public int Height { get; }
        public uint Background { get; }
        public uint[] Pixels { get; }

        public XRectangle Bounds => new XRectangle(0, 0, Width, Height);

        public void Clear(XRectangle clip)
        {
            clip = XRectangle.Intersect(clip, Bounds);
            for (int y = clip.Top; y < clip.Bottom; y++)
                for (int x = clip.Left; x < clip.Right; x++)
                    Pixels[y * Width + x] = Background;
        }

        /// <summary>
        /// Draws <paramref name="source"/> of a texture into <paramref name="dest"/> (scaled to fit), multiplied by a tint
        /// (0..255 per channel, 255 = unchanged) and source-over blended, inside <paramref name="clip"/>.
        /// </summary>
        public void Draw(Texture texture, XRectangle source, XRectangle dest, int r, int g, int b, int a, XRectangle clip)
        {
            var area = XRectangle.Intersect(XRectangle.Intersect(dest, clip), Bounds);
            if (area.Width <= 0 || area.Height <= 0)
                return;
            bool plain = r == 255 && g == 255 && b == 255 && a == 255;
            bool unscaled = dest.Width == source.Width && dest.Height == source.Height;
            var px = texture.Pixels;
            for (int y = area.Top; y < area.Bottom; y++)
            {
                int sy = source.Y + (unscaled ? y - dest.Y : (int)((long)(y - dest.Y) * source.Height / dest.Height));
                if (sy < 0 || sy >= texture.Height) continue;
                int srow = sy * texture.Width, drow = y * Width;
                for (int x = area.Left; x < area.Right; x++)
                {
                    int sx = source.X + (unscaled ? x - dest.X : (int)((long)(x - dest.X) * source.Width / dest.Width));
                    if (sx < 0 || sx >= texture.Width) continue;
                    uint c = px[srow + sx];
                    uint ca = c >> 24;
                    if (ca == 0) continue;
                    // Texture pixels are XNA Color (R in the low byte); the canvas is BGRA (B in the low byte).
                    uint cr = c & 255, cg = (c >> 8) & 255, cb = (c >> 16) & 255;
                    if (!plain)
                    {
                        cr = (uint)(cr * r * a / 65025); cg = (uint)(cg * g * a / 65025); cb = (uint)(cb * b * a / 65025);
                        ca = (uint)(ca * a / 255);
                        if (ca == 0) continue;
                    }
                    ref uint d = ref Pixels[drow + x];
                    if (ca == 255)
                    {
                        d = 0xFF000000 | (cr << 16) | (cg << 8) | cb;
                        continue;
                    }
                    uint inv = 255 - ca;
                    uint da = d >> 24, dr = (d >> 16) & 255, dg = (d >> 8) & 255, db = d & 255;
                    d = ((ca + da * inv / 255) << 24) | ((cr + dr * inv / 255) << 16) | ((cg + dg * inv / 255) << 8) | (cb + db * inv / 255);
                }
            }
        }

        /// <summary>True if the texture pixel drawn at canvas point (x, y) for this placement is not transparent.</summary>
        public static bool Opaque(Texture texture, XRectangle source, XRectangle dest, int x, int y)
        {
            if (!dest.Contains(x, y)) return false;
            int sx = source.X + (int)((long)(x - dest.X) * source.Width / Math.Max(1, dest.Width));
            int sy = source.Y + (int)((long)(y - dest.Y) * source.Height / Math.Max(1, dest.Height));
            if (sx < 0 || sy < 0 || sx >= texture.Width || sy >= texture.Height) return false;
            return (texture.Pixels[sy * texture.Width + sx] >> 24) > 16;
        }

        /// <summary>Blends one premultiplied ARGB pixel; used for overlays.</summary>
        public void Blend(int x, int y, uint argb)
        {
            if (x < 0 || y < 0 || x >= Width || y >= Height) return;
            uint ca = argb >> 24, inv = 255 - ca;
            int i = y * Width + x;
            uint d = Pixels[i], result = 0;
            for (int shift = 0; shift < 32; shift += 8)
                result |= Math.Min(255u, ((argb >> shift) & 255) + ((d >> shift) & 255) * inv / 255) << shift;
            Pixels[i] = result;
        }

        /// <summary>Outlines or fills the isometric footprint of w × h tiles starting at tile (x, y).</summary>
        public void Diamond(Func<float, float, float, (float X, float Y)> project, float x, float y, float w, float h, int halfW, uint argb, bool fill)
        {
            // Tile (x, y)'s diamond has its top corner at project(x, y) + (halfW, 0).
            (float X, float Y) P(float tx, float ty) { var p = project(tx, ty, 0); return (p.X + halfW, p.Y); }
            var top = P(x, y); var right = P(x + w, y); var bottom = P(x + w, y + h); var left = P(x, y + h);
            if (fill)
            {
                for (int py = (int)top.Y; py <= (int)bottom.Y; py++)
                {
                    float lx = EdgeX(top, left, bottom, py), rx = EdgeX(top, right, bottom, py);
                    for (int px = (int)Math.Min(lx, rx); px <= (int)Math.Max(lx, rx); px++)
                        Blend(px, py, argb);
                }
            }
            else
            {
                Line(top, right, argb); Line(right, bottom, argb); Line(bottom, left, argb); Line(left, top, argb);
            }
        }

        private static float EdgeX((float X, float Y) a, (float X, float Y) mid, (float X, float Y) b, float y)
        {
            var (p, q) = y <= mid.Y ? (a, mid) : (mid, b);
            return Math.Abs(q.Y - p.Y) < 0.001f ? p.X : p.X + (q.X - p.X) * (y - p.Y) / (q.Y - p.Y);
        }

        public void Line((float X, float Y) a, (float X, float Y) b, uint argb)
        {
            int steps = (int)Math.Max(Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y)) + 1;
            for (int i = 0; i <= steps; i++)
                Blend((int)Math.Round(a.X + (b.X - a.X) * i / steps), (int)Math.Round(a.Y + (b.Y - a.Y) * i / steps), argb);
        }

        public void SavePng(string path)
        {
            using (var bmp = new Bitmap(Width, Height, PixelFormat.Format32bppPArgb))
            {
                var data = bmp.LockBits(new System.Drawing.Rectangle(0, 0, Width, Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
                for (int y = 0; y < Height; y++)
                    Marshal.Copy((int[])(object)Pixels, y * Width, data.Scan0 + y * data.Stride, Width);
                bmp.UnlockBits(data);
                bmp.Save(path, ImageFormat.Png);
            }
        }
    }
}
