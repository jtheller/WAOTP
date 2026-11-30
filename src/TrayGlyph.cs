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

        // One outline on a 16-unit grid: a message bubble with a verification tick.
        // Render at the shell's small-icon size so the stroke scales with display DPI.
        internal static void Draw(Graphics g, Rectangle target, Color ink)
        {
            var state = g.Save();
            try
            {
                using (var path = new GraphicsPath())
                using (var pen = new Pen(ink, 1.75f))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    g.TranslateTransform(target.X, target.Y);
                    g.ScaleTransform(target.Width / 16f, target.Height / 16f);
                    pen.LineJoin = LineJoin.Round;
                    pen.StartCap = pen.EndCap = LineCap.Round;
                    path.AddArc(1.75f, 1.75f, 5f, 5f, 180f, 90f);
                    path.AddArc(9.25f, 1.75f, 5f, 5f, 270f, 90f);
                    path.AddArc(9.25f, 6.75f, 5f, 5f, 0f, 90f);
                    path.AddLine(7.6f, 11.75f, 4.25f, 14.25f);
                    path.AddLine(4.25f, 14.25f, 4.25f, 11.75f);
                    path.AddArc(1.75f, 6.75f, 5f, 5f, 90f, 90f);
                    path.CloseFigure();
                    g.DrawPath(pen, path);
                    g.DrawLines(pen, new[] { new PointF(5.2f, 6.7f), new PointF(7.1f, 8.6f), new PointF(10.8f, 4.9f) });
                }
            }
            finally { g.Restore(state); }
        }

        internal static Icon Create(Size size, bool black)
        {
            using (var bitmap = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(bitmap))
                {
                    g.Clear(Color.Transparent);
                    Draw(g, new Rectangle(Point.Empty, size), black ? Color.Black : Color.White);
                }
                // Load a PNG icon frame: GetHicon premultiplies its edge pixels,
                // which the shell would blend a second time on the white variant.
                IntPtr handle;
                using (var png = new MemoryStream())
                {
                    bitmap.Save(png, ImageFormat.Png);
                    handle = CreateIconFromResourceEx(png.GetBuffer(), (int)png.Length, true, 0x30000,
                        size.Width, size.Height, 0);
                }
                if (handle == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
                try { using (Icon borrowed = Icon.FromHandle(handle)) return (Icon)borrowed.Clone(); }
                finally { DestroyIcon(handle); } // FromHandle borrows; the clone owns its copy.
            }
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr CreateIconFromResourceEx(byte[] bytes, int count, bool icon, int version,
            int width, int height, int flags);
        [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
    }
}
