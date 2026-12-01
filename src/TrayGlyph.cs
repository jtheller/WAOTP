using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace JTWorks.CodeStrip
{
    internal static class TrayGlyph
    {
        internal static bool UseBlackInk()
        {
            if (SystemInformation.HighContrast)
            {
                Color surface = SystemColors.Window;
                return 299 * surface.R + 587 * surface.G + 114 * surface.B >= 128000;
            }
            // The taskbar follows Windows mode, independently of the app mode.
            // Older Windows 10 builds have a dark taskbar and no such value.
            const string personalize = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
            try { return Equals(Registry.GetValue(personalize, "SystemUsesLightTheme", 0), 1); }
            catch (UnauthorizedAccessException) { return false; }
            catch (System.Security.SecurityException) { return false; }
            catch (IOException) { return false; }
        }

        internal static Icon Create(Size size, bool black)
        {
            string name = black ? "WAOTP.Tray.Black" : "WAOTP.Tray.White";
            using (var stream = typeof(TrayGlyph).Assembly.GetManifestResourceStream(name))
            using (var reader = new BinaryReader(stream))
            {
                // Use a native frame at standard DPIs, and sample the next
                // larger one for a custom scale.
                stream.Position = 4;
                int count = reader.ReadUInt16();
                for (int i = 0; i < count; i++)
                {
                    int side = reader.ReadByte();
                    stream.Position += 7;
                    int length = reader.ReadInt32(), offset = reader.ReadInt32();
                    if (side < Math.Max(size.Width, size.Height) && i + 1 < count) continue;
                    stream.Position = offset;
                    byte[] png = reader.ReadBytes(length);
                    if (side != size.Width || side != size.Height) png = ResizeFrame(png, size);
                    // Pass straight-alpha PNG to the shell; GetHicon would darken
                    // the antialiased edges of the white mark on a dark taskbar.
                    IntPtr handle = CreateIconFromResourceEx(png, png.Length, true, 0x30000, size.Width, size.Height, 0);
                    if (handle == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
                    try { using (Icon borrowed = Icon.FromHandle(handle)) return (Icon)borrowed.Clone(); }
                    finally { DestroyIcon(handle); } // FromHandle borrows; the clone owns its copy.
                }
                throw new InvalidDataException("No tray icon frames in " + name);
            }
        }

        // Asking CreateIconFromResourceEx to resize a white glyph can darken
        // its edges. Resize before handing Windows a frame at the exact size.
        private static byte[] ResizeFrame(byte[] png, Size size)
        {
            using (var input = new MemoryStream(png))
            using (var source = new Bitmap(input))
            using (var target = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb))
            using (var output = new MemoryStream())
            {
                using (var g = Graphics.FromImage(target))
                {
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    g.DrawImage(source, new Rectangle(Point.Empty, size), 0, 0, source.Width, source.Height, GraphicsUnit.Pixel);
                }
                target.Save(output, ImageFormat.Png);
                return output.ToArray();
            }
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr CreateIconFromResourceEx(byte[] bytes, int count, bool icon, int version,
            int width, int height, int flags);
        [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
    }
}
