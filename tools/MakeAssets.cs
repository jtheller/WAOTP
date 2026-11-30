using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;

namespace JTWorks.CodeStrip
{
    // Desktop executable and optional package artwork use the same mark as the tray.
    internal static class MakeAssets
    {
        private static byte[] Png(int size)
        {
            using (var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb))
            using (var g = Graphics.FromImage(bitmap))
            using (var stream = new MemoryStream())
            {
                g.Clear(Color.FromArgb(0x1B, 0x58, 0xA5));
                int pad = size / 8;
                TrayGlyph.Draw(g, new Rectangle(pad, pad, size - 2 * pad, size - 2 * pad), Color.White);
                bitmap.Save(stream, ImageFormat.Png);
                return stream.ToArray();
            }
        }

        public static void Main(string[] args)
        {
            File.WriteAllBytes(Path.Combine(args[0], "Small.png"), Png(44));
            File.WriteAllBytes(Path.Combine(args[0], "Store.png"), Png(50));
            File.WriteAllBytes(Path.Combine(args[0], "Tile.png"), Png(150));
            int[] sizes = { 16, 24, 32, 48, 64, 128, 256 };
            byte[][] frames = sizes.Select(Png).ToArray();
            using (var writer = new BinaryWriter(File.Create(args[1])))
            {
                writer.Write((short)0); writer.Write((short)1); writer.Write((short)sizes.Length);
                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    byte side = (byte)(sizes[i] % 256);
                    writer.Write(side); writer.Write(side); writer.Write((short)0);
                    writer.Write((short)1); writer.Write((short)32);
                    writer.Write(frames[i].Length); writer.Write(offset);
                    offset += frames[i].Length;
                }
                foreach (var frame in frames) writer.Write(frame);
            }
        }
    }
}
