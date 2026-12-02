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
        [StructLayout(LayoutKind.Sequential)] private struct Key
        { internal ushort vk, scan; internal uint flags, time; internal UIntPtr extra; }
        [StructLayout(LayoutKind.Explicit)] private struct KeyUnion
        { [FieldOffset(0)] internal Key key; [FieldOffset(0)] internal Mouse forSize; }
        [StructLayout(LayoutKind.Sequential)] private struct KeyInput
        { internal uint type; internal KeyUnion data; }
        [DllImport("user32.dll")] private static extern uint SendInput(uint count, KeyInput[] inputs, int size);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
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
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr h, int what, out int v, int size);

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

        internal static void F11(IntPtr fixture, Action held = null)
        {
            if (fixture == IntPtr.Zero || GetForegroundWindow() != fixture || Control.ModifierKeys != Keys.None || GetAsyncKeyState((int)Keys.F11) < 0)
                throw new InvalidOperationException("The dedicated fixture must own keyboard focus before pressing F11.");
            var key = new KeyInput { type = 1, data = new KeyUnion { key = new Key { vk = (ushort)Keys.F11 } } };
            int size = Marshal.SizeOf(typeof(KeyInput));
            if (SendInput(1, new[] { key }, size) != 1) throw new Exception("F11 down failed.");
            try
            {
                if (held != null)
                {
                    held();
                    if (GetForegroundWindow() != fixture || SendInput(1, new[] { key }, size) != 1)
                        throw new Exception("Could not repeat the held key in the fixture.");
                }
            }
            finally
            {
                key.data.key.flags = 2;
                if (SendInput(1, new[] { key }, size) != 1) throw new Exception("F11 up failed.");
            }
        }

        // Windows may deny SetForegroundWindow to a test launched in the background.
        // Click only inside the client area of the already identified fixture.
        internal void ActivateFixture(IntPtr fixture)
        {
            if (IsIconic(fixture)) ShowWindow(fixture, 9);
            if (GetForegroundWindow() == fixture) return;
            if (!SetWindowPos(fixture, new IntPtr(-1), 0, 0, 0, 0, 0x13))
                throw new InvalidOperationException("Could not expose the fixture.");
            try {
                // Edge can finish sizing its new app window after publishing the
                // page title, or an overlay can cover its centre. Only click an
                // exposed point actually owned by this fixture on this desktop.
                for (int i = 0; i < 40; ++i)
                {
                    if (GetForegroundWindow() == fixture) return;
                    Rect r;
                    if (GetClientRect(fixture, out r))
                        foreach (int y in new[] { 5, 7, 3 })
                        foreach (int x in new[] { 5, 2, 8 })
                        {
                            var p = new Point(r.right * x / 10, r.bottom * y / 10);
                            if (!ClientToScreen(fixture, ref p) || !SystemInformation.VirtualScreen.Contains(p) ||
                                GetAncestor(WindowFromPoint(p), 2) != fixture) continue;
                            Move(p);
                            if (Cursor.Position != p || GetAncestor(WindowFromPoint(p), 2) != fixture) continue;
                            LeftClick();
                            for (int j = 0; j < 30 && GetForegroundWindow() != fixture; j++) System.Threading.Thread.Sleep(10);
                            return;
                        }
                    System.Threading.Thread.Sleep(50);
                }
                Rect area; GetClientRect(fixture, out area);
                var centre = new Point(area.right / 2, area.bottom / 2); ClientToScreen(fixture, ref centre);
                int cloaked; DwmGetWindowAttribute(fixture, 14, out cloaked, 4);
                uint app, cover; GetWindowThreadProcessId(fixture, out app); GetWindowThreadProcessId(WindowFromPoint(centre), out cover);
                throw new InvalidOperationException("The fixture has no exposed client area (size " + area.right + "x" + area.bottom +
                    ", centre " + centre + ", desktop " + SystemInformation.VirtualScreen + ", covered by its own process=" + (app == cover) + ", cloaked=" + cloaked + ").");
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
