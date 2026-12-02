using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace JTWorks.CodeStrip
{
    // One registration for the stack. Changing the target without re-registering
    // keeps Windows' no-repeat latch intact when another strip is still visible.
    internal sealed class BannerShortcut : NativeWindow
    {
        private const int Id = 1, WmHotkey = 0x0312, NoRepeat = 0x4000;
        private CopyStrip target;
        private Timer focusTimer, releaseTimer;
        private bool handlingPress;

        [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
        [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr window, int id);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);

        internal void Follow(CopyStrip next)
        {
            if (next == target) return;
            Stop(ref releaseTimer);
            Stop(ref focusTimer);
            if (target != null) target.ShowShortcut(false);
            target = next;
            if (next == null)
            {
                // Unregistering in the middle of a held F11 sends its repeats
                // to the browser as fullscreen commands. Finish just this press.
                if (handlingPress && GetAsyncKeyState((int)Keys.F11) < 0)
                {
                    releaseTimer = new Timer { Interval = 15 };
                    releaseTimer.Tick += delegate { if (GetAsyncKeyState((int)Keys.F11) >= 0) Release(); };
                    releaseTimer.Start();
                }
                else Release();
                return;
            }
            if (Handle == IntPtr.Zero)
            {
                CreateHandle(new CreateParams { Parent = new IntPtr(-3) }); // HWND_MESSAGE; never takes focus
                if (!RegisterHotKey(Handle, Id, NoRepeat, (uint)Keys.F11))
                {
                    DestroyHandle(); // Another app owns F11; keep the ordinary clickable hint.
                    return;
                }
            }
            next.ShowShortcut(true);
            if (next.CanAutofill)
            {
                // A keyboard user may never hover over the strip. Keep the focused
                // field ready while this hint is on screen; never delay the copy.
                next.WarmShortcutFocus();
                focusTimer = new Timer { Interval = 1050 };
                focusTimer.Tick += delegate { if (target != null) target.WarmShortcutFocus(); };
                focusTimer.Start();
            }
        }

        private static void Stop(ref Timer timer)
        {
            if (timer != null) { timer.Dispose(); timer = null; }
        }

        private void Release()
        {
            Stop(ref releaseTimer);
            if (Handle != IntPtr.Zero) { UnregisterHotKey(Handle, Id); DestroyHandle(); }
        }

        internal void Clear() { Follow(null); Release(); }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WmHotkey && m.WParam == new IntPtr(Id))
            {
                handlingPress = true;
                try { if (target != null && target.CanCopy) target.CopyCode(); }
                finally { handlingPress = false; }
                return;
            }
            base.WndProc(ref m);
        }
    }
}
