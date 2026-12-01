using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;

namespace JTWorks.CodeStrip
{
    // The two SVG masters are the source for every Windows icon. WPF is used
    // only by this build tool; the tray loads a native PNG icon frame.
    internal static class MakeAssets
    {
        private sealed class Mark
        {
            internal double Grid;
            internal Geometry Shape;
        }

        private static Mark ReadMark(string file)
        {
            XElement root = XElement.Load(file);
            var shapes = new List<Geometry>(2);
            foreach (var path in root.Elements(root.Name.Namespace + "path"))
            {
                // The ticket and stub are closed paths; the rotated stub has a punched-out 7.
                var shape = Geometry.Parse(((string)path.Attribute("fill-rule") == "evenodd" ? "F0 " : "F1 ") + (string)path.Attribute("d"));
                string rotate = (string)path.Attribute("transform");
                if (rotate != null)
                {
                    if (!rotate.StartsWith("rotate(", StringComparison.Ordinal) || !rotate.EndsWith(")", StringComparison.Ordinal))
                        throw new InvalidDataException("Unexpected path transform in " + file);
                    double[] p = rotate.Substring(7, rotate.Length - 8).Split(' ').Select(n => Double.Parse(n, CultureInfo.InvariantCulture)).ToArray();
                    shape = shape.Clone();
                    shape.Transform = new RotateTransform(p[0], p[1], p[2]);
                }
                shapes.Add(shape);
            }
            if (shapes.Count != 2) throw new InvalidDataException("Expected a ticket and a stub in " + file);
            // Union the two pieces at the hinge, keeping the transparent numeral.
            var mark = Geometry.Combine(shapes[0], shapes[1], GeometryCombineMode.Union, null, .005, ToleranceType.Absolute);
            mark.Freeze();
            return new Mark { Grid = (double)root.Attribute("width"), Shape = mark };
        }

        private static byte[] Png(Mark mark, int size, Brush ink, bool shell)
        {
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                double scale = size / mark.Grid;
                dc.PushTransform(new ScaleTransform(4 * scale, 4 * scale));
                // Explorer and Setup use one fixed icon on any background. Outline
                // that icon only; never add an outline or a backplate to the tray.
                var edge = shell ? new Pen(Brushes.Gainsboro, Math.Max(.85, size / 60.0) / scale) { LineJoin = PenLineJoin.Round } : null;
                dc.DrawGeometry(ink, edge, mark.Shape);
                dc.Pop();
            }
            // Sample the slanted edge and the narrow 7 before reducing to one
            // actual icon frame. This matters most at 16 and 20 pixels.
            var bitmap = new RenderTargetBitmap(size * 4, size * 4, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(new TransformedBitmap(bitmap, new ScaleTransform(.25, .25))));
            using (var stream = new MemoryStream())
            {
                encoder.Save(stream);
                return stream.ToArray();
            }
        }

        private static void WriteIcon(string file, int[] sizes, Func<int, byte[]> render)
        {
            byte[][] frames = sizes.Select(render).ToArray();
            using (var writer = new BinaryWriter(File.Create(file)))
            {
                writer.Write((ushort)0); writer.Write((ushort)1); writer.Write((ushort)sizes.Length);
                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    byte side = (byte)(sizes[i] % 256);
                    writer.Write(side); writer.Write(side); writer.Write((ushort)0);
                    writer.Write((ushort)1); writer.Write((ushort)32);
                    writer.Write(frames[i].Length); writer.Write(offset);
                    offset += frames[i].Length;
                }
                foreach (var frame in frames) writer.Write(frame);
            }
        }

        [STAThread]
        public static void Main(string[] args)
        {
            var app = ReadMark(Path.Combine(args[0], "waotp.svg"));
            var tray = ReadMark(Path.Combine(args[0], "tray.svg"));
            var shellInk = new SolidColorBrush(Color.FromRgb(24, 24, 24));
            Func<int, byte[]> shell = size => Png(size < 32 ? tray : app, size, shellInk, true);
            File.WriteAllBytes(Path.Combine(args[1], "Small.png"), shell(44));
            File.WriteAllBytes(Path.Combine(args[1], "Store.png"), shell(50));
            File.WriteAllBytes(Path.Combine(args[1], "Tile.png"), shell(150));
            WriteIcon(Path.Combine(args[1], "WAOTP.ico"), new[] { 16, 20, 24, 32, 40, 48, 64, 128, 256 }, shell);
            int[] taskbar = Enumerable.Range(4, 17).Select(n => n * 4).ToArray(); // 100–500% in 25% steps
            WriteIcon(Path.Combine(args[2], "tray-black.ico"), taskbar, n => Png(tray, n, Brushes.Black, false));
            WriteIcon(Path.Combine(args[2], "tray-white.ico"), taskbar, n => Png(tray, n, Brushes.White, false));
        }
    }
}
