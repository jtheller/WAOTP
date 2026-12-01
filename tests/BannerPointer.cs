using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace JTWorks.CodeStrip
{
    // Exercise the OS mouse activation path. Only click our own visible strip,
    // with the intended fixture still in front; never click another app.
    internal sealed class BannerPointer : IDisposable
    {
        private readonly Point before = Cursor.Position;
        private Point last;
        private bool moved;
        [StructLayout(LayoutKind.Sequential)] private struct MouseInput
        { internal uint type; internal Mouse data; }
        [StructLayout(LayoutKind.Sequential)] private struct Mouse
        { internal int x, y; internal uint data, flags, time; internal UIntPtr extra; }
        [DllImport("user32.dll")] private static extern uint SendInput(uint count, MouseInput[] inputs, int size);
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point p);
        [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr h, out Rect r);
        [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr h, ref Point p);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int action);
        [StructLayout(LayoutKind.Sequential)] private struct Rect { internal int left, top, right, bottom; }
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hgt, uint flags);
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr h, uint flag);

        private void Move(Point p)
        {
            var desk = SystemInformation.VirtualScreen;
            if (!desk.Contains(p)) throw new InvalidOperationException("Fixture point is outside the virtual screen: " + p);
            var input = new MouseInput { data = new Mouse { flags = 0xc001, // MOVE | ABSOLUTE | VIRTUALDESK
                x = (int)((p.X - desk.Left + .5) * 65536 / desk.Width),
                y = (int)((p.Y - desk.Top + .5) * 65536 / desk.Height) } };
            if (SendInput(1, new[] { input }, Marshal.SizeOf(typeof(MouseInput))) != 1)
                throw new InvalidOperationException("Could not position the pointer over the fixture.");
            for (int i = 0; i < 40 && Cursor.Position != p; i++) System.Threading.Thread.Sleep(5);
            if (Cursor.Position != p) throw new InvalidOperationException("Pointer did not reach the fixture point " + p + ".");
            last = p; moved = true;
        }

        internal void Click(CopyStrip strip, IntPtr fixture)
        {
            var area = strip.Controls[0].AccessibilityObject.GetChild(1).Bounds;
            var p = new Point(area.Left + area.Width / 2, area.Top + area.Height / 2);
            if (WindowFromPoint(p) != strip.Controls[0].Handle || GetForegroundWindow() != fixture ||
                Control.MouseButtons != MouseButtons.None || Control.ModifierKeys != Keys.None)
                throw new InvalidOperationException("The fixture does not own the test point or keyboard focus.");
            Move(p);
            if (WindowFromPoint(p) != strip.Controls[0].Handle || GetForegroundWindow() != fixture)
                throw new InvalidOperationException("Lost the fixture before mouse down.");
            LeftClick();
        }

        private static void LeftClick()
        {
            var clicks = new[] { new MouseInput { data = new Mouse { flags = 2 } }, new MouseInput { data = new Mouse { flags = 4 } } };
            if (SendInput(2, clicks, Marshal.SizeOf(typeof(MouseInput))) != 2)
                throw new InvalidOperationException("Could not click the fixture.");
        }

        // Windows may deny SetForegroundWindow to a test launched in the background.
        // Click only inside the client area of the already identified fixture.
        internal void ActivateFixture(IntPtr fixture)
        {
            if (IsIconic(fixture)) ShowWindow(fixture, 9);
            if (GetForegroundWindow() == fixture) return;
            Rect r;
            if (!GetClientRect(fixture, out r) || !SetWindowPos(fixture, new IntPtr(-1), 0, 0, 0, 0, 0x13))
                throw new InvalidOperationException("Could not expose the fixture.");
            try {
                Point p = new Point((r.left + r.right) / 2, (r.top + r.bottom) / 2);
                if (!ClientToScreen(fixture, ref p)) throw new InvalidOperationException("Fixture client area unavailable.");
                Move(p);
                for (int i = 0; i < 40 && GetAncestor(WindowFromPoint(p), 2) != fixture; i++) System.Threading.Thread.Sleep(10);
                if (Cursor.Position != p || GetAncestor(WindowFromPoint(p), 2) != fixture)
                    throw new InvalidOperationException("The fixture client area is not under the pointer.");
                LeftClick();
                for (int i = 0; i < 30 && GetForegroundWindow() != fixture; i++) System.Threading.Thread.Sleep(10);
            } finally { SetWindowPos(fixture, new IntPtr(-2), 0, 0, 0, 0, 0x13); }
        }

        internal void Nudge()
        {
            // Use a different input tick even on a machine with a coarse timer.
            System.Threading.Thread.Sleep(35);
            if (moved && Cursor.Position == last) Move(new Point(last.X + 2, last.Y));
            else throw new InvalidOperationException("Pointer moved outside the fixture.");
        }

        public void Dispose() { if (moved && Cursor.Position == last) Cursor.Position = before; }
    }
}
