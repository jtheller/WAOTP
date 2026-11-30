using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace JTWorks.CodeStrip
{
    // Sample two rows of our synthetic banner over a test backdrop. Only edge
    // and glyph positions and frame times are retained; no images or codes.
    internal static class MotionProbe
    {
        [DllImport("dwmapi.dll")] private static extern int DwmFlush();
        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr dc);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfo info, uint usage, out IntPtr bits, IntPtr file, uint offset);
        [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint rop);
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point pt);
        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr w, IntPtr l);
        [StructLayout(LayoutKind.Sequential)] private struct BitmapInfo
        {
            internal int size, width, height; internal ushort planes, depth;
            internal int compression, imageSize, xppm, yppm, used, important, palette;
        }

        private sealed class Backdrop : Form
        {
            protected override bool ShowWithoutActivation { get { return true; } }
            protected override CreateParams CreateParams
            {
                get { var cp = base.CreateParams; cp.ExStyle |= 0x08000080; return cp; }
            }
        }

        private sealed class Sample
        {
            internal long Time; internal int Edge, Ink;
        }
        private static double Ms(long ticks) { return ticks * 1000.0 / Stopwatch.Frequency; }

        private static List<Sample> Capture(Rectangle area, int color, int ink, ManualResetEventSlim ready, CancellationToken stop)
        {
            var frames = new List<Sample>();
            int firstRow = area.Top + area.Height * 24 / 76;
            int height = area.Bottom - 5 - firstRow + 1;
            var info = new BitmapInfo { size = 40, width = area.Width, height = -height, planes = 1, depth = 32 };
            IntPtr screen = GetDC(IntPtr.Zero), dc = CreateCompatibleDC(screen), bits;
            IntPtr bitmap = CreateDIBSection(dc, ref info, 0, out bits, IntPtr.Zero, 0), prev = SelectObject(dc, bitmap);
            var pixels = new int[area.Width * 2];
            try
            {
                if (DwmFlush() < 0) throw new InvalidOperationException("The desktop compositor is unavailable.");
                ready.Set();
                while (!stop.IsCancellationRequested)
                {
                    long before = Stopwatch.GetTimestamp();
                    if (!BitBlt(dc, 0, 0, area.Width, height, screen, area.Left, firstRow, 0x40cc0020))
                        throw new InvalidOperationException("Could not sample the test row.");
                    long now = Stopwatch.GetTimestamp();
                    // Read both scanlines from the SAME presented frame.
                    Marshal.Copy(IntPtr.Add(bits, (height - 1) * area.Width * 4), pixels, 0, area.Width);
                    Marshal.Copy(bits, pixels, area.Width, area.Width);
                    int w = area.Width, x = Array.FindIndex(pixels, 0, w, rgb => (rgb & 0xffffff) == color);
                    int edge = x < 0 ? w : x, count = Math.Min(w - edge, w / 2);
                    int letter = Array.FindIndex(pixels, w + edge, count, rgb => (rgb & 0xffffff) == ink);
                    frames.Add(new Sample { Time = now, Edge = edge, Ink = letter < 0 ? -1 : letter - w - edge });
                    // Screen readback can itself wait for a refresh. A DwmFlush on
                    // every sample would miss every other frame on some drivers.
                    while (Ms(Stopwatch.GetTimestamp() - before) < 2.0) Thread.Yield();
                }
            }
            finally { SelectObject(dc, prev); DeleteObject(bitmap); DeleteDC(dc); ReleaseDC(IntPtr.Zero, screen); }
            return frames;
        }

        private static async Task Measure(bool stall, BannerPalette palette)
        {
            var screen = Screen.FromPoint(Cursor.Position);
            using (var strip = new CopyStrip("000214", screen, 3, palette, data => { throw new InvalidOperationException("Unexpected copy"); }))
            using (var backdrop = new Backdrop())
            using (var stop = new CancellationTokenSource())
            using (var ready = new ManualResetEventSlim())
            {
                var rest = strip.Bounds;
                var area = Rectangle.FromLTRB(rest.Left - 8, rest.Top, screen.WorkingArea.Right, rest.Bottom);
                backdrop.FormBorderStyle = FormBorderStyle.None; backdrop.StartPosition = FormStartPosition.Manual;
                backdrop.TopMost = true; backdrop.ShowInTaskbar = false; backdrop.Bounds = area;
                backdrop.BackColor = (strip.BackColor.ToArgb() == Color.Magenta.ToArgb() ? Color.Lime : Color.Magenta);
                backdrop.Show(); backdrop.Update();
                await Task.Delay(70);
                int color = strip.BackColor.ToArgb() & 0xffffff;
                int ink = strip.ForeColor.ToArgb() & 0xffffff;
                var capture = Task.Run(() => Capture(area, color, ink, ready, stop.Token));
                long start = 0, blockedFrom = 0, blockedUntil = 0, leave = 0;
                try
                {
                    if (!ready.Wait(1500)) throw new TimeoutException("Frame sampler did not start.");
                    start = Stopwatch.GetTimestamp(); strip.Present();
                    if (stall) { blockedFrom = Stopwatch.GetTimestamp(); Thread.Sleep(160); blockedUntil = Stopwatch.GetTimestamp(); }
                    await Task.Delay(650);
                    leave = Stopwatch.GetTimestamp(); strip.Dismiss();
                    await Task.Delay(550);
                }
                finally { stop.Cancel(); }
                var all = await capture;
                var enter = all.Where(f => f.Time >= start && f.Time < leave).ToArray();
                var exit = all.Where(f => f.Time >= leave).ToArray();
                int left = rest.Left - area.Left;
                if (!enter.Any(f => f.Edge == left) || exit.Length == 0 || exit.Last().Edge != area.Width)
                    throw new InvalidOperationException("Banner did not reach the resting edge and leave the test area.");
                int glyph = enter.Last(f => f.Edge == left).Ink;
                if (glyph < 0 || enter.Where(f => f.Edge > left + 2 && f.Ink >= 0 && Math.Abs(f.Ink-glyph) <= 3)
                    .Select(f => f.Edge).Distinct().Count() < 2)
                    throw new InvalidOperationException(String.Format("Code glyph did not travel with the banner (rest={0}; moving={1}).",
                        glyph, String.Join(",", enter.Where(f => f.Edge > left + 2 && f.Edge < area.Width - 25).Select(f => f.Ink).Distinct())));
                Func<Sample[], int> positions = list => list.Select(f => f.Edge).Where(x => x > left && x < area.Width).Distinct().Count();
                var gaps = all.Zip(all.Skip(1), (a, b) => Ms(b.Time - a.Time)).OrderBy(x => x).ToArray();
                Console.WriteLine("Displayed intermediate positions: entry {0}, exit {1}; median sampler interval {2:F1} ms.",
                    positions(enter), positions(exit), gaps[gaps.Length / 2]);
                var changed = enter.Where((f, i) => i > 0 && f.Edge != enter[i-1].Edge && f.Edge > left + 2 && f.Edge < area.Width - 2).ToArray();
                var steps = changed.Zip(changed.Skip(1), (a, b) => Ms(b.Time - a.Time)).OrderBy(t => t).ToArray();
                if (steps.Length > 0) Console.WriteLine("Median interval between distinct on-screen entry positions: {0:F1} ms.", steps[steps.Length / 2]);
                if (stall)
                {
                    int during = positions(enter.Where(f => f.Time >= blockedFrom && f.Time < blockedUntil).ToArray());
                    Console.WriteLine("Distinct intermediate positions while the UI thread was blocked for 160 ms: {0}.", during);
                    if (during < 3) throw new InvalidOperationException("Motion depended on the UI thread.");
                }
            }
        }

        private static Control At(Point point) { return Control.FromHandle(WindowFromPoint(point)); }
        private static void ClickAt(CopyStrip strip, Point point)
        {
            Control target = At(point);
            if (target == null || (target != strip && !strip.Contains(target)))
                throw new InvalidOperationException("The visible banner was not hit.");
            Point p = target.PointToClient(point);
            IntPtr pos = new IntPtr((p.Y << 16) | (p.X & 0xffff)), hwnd = target.Handle;
            SendMessage(hwnd, 0x0201, new IntPtr(1), pos);
            SendMessage(hwnd, 0x0202, IntPtr.Zero, pos);
        }

        private static async Task CheckInput(BannerPalette palette)
        {
            var screen = Screen.FromPoint(Cursor.Position);
            int copies = 0;
            using (var bg = new Backdrop())
            using (var strip = new CopyStrip("000214", screen, 3, palette, data => copies++))
            {
                bg.FormBorderStyle = FormBorderStyle.None; bg.StartPosition = FormStartPosition.Manual;
                bg.ShowInTaskbar = false; bg.TopMost = true; bg.Bounds = strip.Bounds; bg.Show();
                strip.Present();
                await Task.Delay(55);
                Point invisible = new Point(strip.Left + 1, strip.Top + strip.Height / 2);
                if (At(invisible) != bg) throw new InvalidOperationException("An empty part of the animation intercepted the pointer.");
                ClickAt(strip, new Point(strip.Right - 8, strip.Bottom - 8));
                if (copies != 1) throw new InvalidOperationException("A click on the moving banner did not copy exactly once.");
            }
            using (var strip = new CopyStrip("000214", screen, 3, palette, data => copies++))
            {
                strip.Present(); await Task.Delay(175);
                ClickAt(strip, new Point(strip.Right - 9, strip.Top + strip.Height / 5));
                if (!strip.IsLeaving || copies != 1) throw new InvalidOperationException("Dismiss during entry did not reverse the slide.");
                await Task.Delay(500);
                if (!strip.IsDisposed) throw new InvalidOperationException("Reversed entry did not finish.");
            }
            using (var strip = new CopyStrip("000214", screen, 3, palette, data => copies++))
            {
                strip.Present(false);
                if (!strip.IsAtRest) throw new InvalidOperationException("Static presentation still animated.");
                ClickAt(strip, new Point(strip.Right - 8, strip.Bottom - 8));
                strip.Dismiss();
                if (!strip.IsDisposed || copies != 2) throw new InvalidOperationException("Static fallback lost input or delayed dismissal.");
            }
            Console.WriteLine("Moving hit targets, mid-entry reversal and immediate reduced-motion presentation verified.");
        }

        [STAThread] public static int Main()
        {
            Application.EnableVisualStyles();
            if (!CopyStrip.MotionEnabled) { Console.WriteLine("Windows animations are off; frame probe skipped."); return 0; }
            int code = 1;
            using (var accent = new WindowsAccent(null))
            using (var ctx = new ApplicationContext())
            using (var ui = new Control())
            {
                ui.CreateControl();
                ui.BeginInvoke((Action)(async delegate {
                    try { var p = accent.Read(); await Measure(false, p); await Measure(true, p); await CheckInput(p); code = 0; }
                    catch (Exception ex) { Console.Error.WriteLine(ex.Message); }
                    finally { ctx.ExitThread(); }
                }));
                Application.Run(ctx);
            }
            return code;
        }
    }
}
