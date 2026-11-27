using System;
using System.IO;
using Microsoft.Xna.Framework;

namespace Underrail.Campaign.Core.Rendering
{
    /// <summary>
    /// Reads XNA 4.0 .xnb texture files without a graphics device (from the save editor): the LZX decompression is XNA's own
    /// (its internal DecompressStream), the Texture2D payload is parsed and decoded here.
    /// </summary>
    public static class Xnb
    {
        public static (int W, int H, Color[] Data) ReadTexture(string path)
        {
            var file = File.ReadAllBytes(path);
            if (file.Length < 10 || file[0] != 'X' || file[1] != 'N' || file[2] != 'B')
                throw new InvalidDataException("Not an XNB file.");
            bool compressed = (file[5] & 0x80) != 0;
            int fileSize = BitConverter.ToInt32(file, 6);
            Stream payload;
            if (compressed)
            {
                int decompressedSize = BitConverter.ToInt32(file, 10);
                var input = new MemoryStream(file, 14, file.Length - 14);
                var type = typeof(Vector2).Assembly.GetType("Microsoft.Xna.Framework.Content.DecompressStream", true);
                var ctor = type.GetConstructor(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance,
                    null, new[] { typeof(Stream), typeof(int), typeof(int) }, null);
                var decompress = (Stream)ctor.Invoke(new object[] { input, fileSize - 14, decompressedSize });
                var buffer = new byte[decompressedSize];
                int read = 0;
                while (read < decompressedSize)
                {
                    int n = decompress.Read(buffer, read, decompressedSize - read);
                    if (n <= 0)
                        break;
                    read += n;
                }
                payload = new MemoryStream(buffer, 0, read);
            }
            else
            {
                payload = new MemoryStream(file, 10, file.Length - 10);
            }

            using (var r = new BinaryReader(payload))
            {
                int readers = Read7BitInt(r);
                for (int i = 0; i < readers; i++)
                {
                    r.ReadString();   // type reader name
                    r.ReadInt32();    // version
                }
                Read7BitInt(r);       // shared resources
                if (Read7BitInt(r) == 0)
                    throw new InvalidDataException("Empty XNB.");
                int format = r.ReadInt32();
                int width = r.ReadInt32();
                int height = r.ReadInt32();
                r.ReadInt32();        // mip count
                int size = r.ReadInt32();
                var data = r.ReadBytes(size);
                return (width, height, Decode(format, width, height, data));
            }
        }

        /// <summary>The largest texture side the game's graphics profile (XNA Reach, as its own .xnb files declare) allows.</summary>
        public const int MaxTextureSize = 2048;

        /// <summary>
        /// Writes an uncompressed XNA 4.0 Texture2D .xnb (Reach profile, SurfaceFormat.Color, one mip level), as the content pipeline
        /// would: <paramref name="pixels"/> are premultiplied, packed like XNA's Color (R in the low byte), row by row.
        /// </summary>
        public static void WriteTexture(string path, int width, int height, uint[] pixels)
        {
            if (width < 1 || height < 1 || width > MaxTextureSize || height > MaxTextureSize)
                throw new ArgumentException($"A texture must be 1 to {MaxTextureSize} pixels on each side, not {width}×{height}.");
            if (pixels.Length != width * height)
                throw new ArgumentException("Pixel count doesn't match the size.");
            var body = new MemoryStream();
            using (var w = new BinaryWriter(body, System.Text.Encoding.UTF8, leaveOpen: true))
            {
                Write7BitInt(w, 1);                                                          // type readers
                w.Write("Microsoft.Xna.Framework.Content.Texture2DReader, Microsoft.Xna.Framework.Graphics, Version=4.0.0.0, Culture=neutral, PublicKeyToken=842cf8be1de50553");
                w.Write(0);                                                                  // reader version
                Write7BitInt(w, 0);                                                          // shared resources
                Write7BitInt(w, 1);                                                          // the asset: reader 1
                w.Write(0);                                                                  // SurfaceFormat.Color
                w.Write(width);
                w.Write(height);
                w.Write(1);                                                                  // mip levels
                w.Write(width * height * 4);
                foreach (var p in pixels) w.Write(p);                                        // R, G, B, A bytes
            }
            using (var f = File.Create(path))
            using (var w = new BinaryWriter(f))
            {
                w.Write(new[] { (byte)'X', (byte)'N', (byte)'B', (byte)'w' });
                w.Write((byte)5);                                                            // XNA 4.0
                w.Write((byte)0);                                                            // Reach, uncompressed
                w.Write((int)(10 + body.Length));
                body.WriteTo(f);
            }
        }

        private static void Write7BitInt(BinaryWriter w, int value)
        {
            while (value >= 0x80) { w.Write((byte)(value | 0x80)); value >>= 7; }
            w.Write((byte)value);
        }

        private static int Read7BitInt(BinaryReader r)
        {
            int result = 0, shift = 0;
            byte b;
            do
            {
                b = r.ReadByte();
                result |= (b & 0x7F) << shift;
                shift += 7;
            } while ((b & 0x80) != 0);
            return result;
        }

        /// <summary>SurfaceFormat: 0 = Color (RGBA), 4 = Dxt1, 5 = Dxt3, 6 = Dxt5.</summary>
        private static Color[] Decode(int format, int width, int height, byte[] data)
        {
            var pixels = new Color[width * height];
            switch (format)
            {
                case 0:
                    for (int i = 0; i < pixels.Length; i++)
                        pixels[i] = new Color(data[i * 4], data[i * 4 + 1], data[i * 4 + 2], data[i * 4 + 3]);
                    return pixels;
                case 4:
                case 5:
                case 6:
                    int blockSize = format == 4 ? 8 : 16, offset = 0;
                    for (int by = 0; by < (height + 3) / 4; by++)
                    {
                        for (int bx = 0; bx < (width + 3) / 4; bx++, offset += blockSize)
                            DecodeBlock(format, data, offset, pixels, bx * 4, by * 4, width, height);
                    }
                    return pixels;
                default:
                    throw new NotSupportedException($"Texture format {format} is not supported.");
            }
        }

        private static void DecodeBlock(int format, byte[] d, int o, Color[] px, int x0, int y0, int w, int h)
        {
            int colorOffset = format == 4 ? o : o + 8;
            ushort c0 = BitConverter.ToUInt16(d, colorOffset), c1 = BitConverter.ToUInt16(d, colorOffset + 2);
            uint indices = BitConverter.ToUInt32(d, colorOffset + 4);
            var palette = new int[4][];
            palette[0] = Rgb565(c0);
            palette[1] = Rgb565(c1);
            bool fourColors = format != 4 || c0 > c1;
            if (fourColors)
            {
                palette[2] = Mix(palette[0], palette[1], 2, 1, 3);
                palette[3] = Mix(palette[0], palette[1], 1, 2, 3);
            }
            else
            {
                palette[2] = Mix(palette[0], palette[1], 1, 1, 2);
                palette[3] = new[] { 0, 0, 0 };
            }

            var alpha = new byte[16];
            if (format == 5)
            {
                for (int i = 0; i < 16; i++)
                    alpha[i] = (byte)(((d[o + i / 2] >> ((i % 2) * 4)) & 0xF) * 17);
            }
            else if (format == 6)
            {
                byte a0 = d[o], a1 = d[o + 1];
                ulong bits = 0;
                for (int i = 0; i < 6; i++)
                    bits |= (ulong)d[o + 2 + i] << (8 * i);
                for (int i = 0; i < 16; i++)
                {
                    int code = (int)((bits >> (3 * i)) & 7);
                    alpha[i] = code == 0 ? a0 : code == 1 ? a1
                        : a0 > a1 ? (byte)(((8 - code) * a0 + (code - 1) * a1) / 7)
                        : code == 6 ? (byte)0 : code == 7 ? (byte)255 : (byte)(((6 - code) * a0 + (code - 1) * a1) / 5);
                }
            }

            for (int i = 0; i < 16; i++)
            {
                int x = x0 + i % 4, y = y0 + i / 4;
                if (x >= w || y >= h)
                    continue;
                int code = (int)((indices >> (2 * i)) & 3);
                var c = palette[code];
                byte a = format == 4 ? (byte)(!fourColors && code == 3 ? 0 : 255) : alpha[i];
                // XNA content is premultiplied; DXT stores the premultiplied color, so it is kept as is.
                px[y * w + x] = new Color((byte)c[0], (byte)c[1], (byte)c[2], a);
            }
        }

        private static int[] Rgb565(ushort v) => new[] { (v >> 11 & 31) * 255 / 31, (v >> 5 & 63) * 255 / 63, (v & 31) * 255 / 31 };

        private static int[] Mix(int[] a, int[] b, int wa, int wb, int div) =>
            new[] { (a[0] * wa + b[0] * wb) / div, (a[1] * wa + b[1] * wb) / div, (a[2] * wa + b[2] * wb) / div };
    }
}
