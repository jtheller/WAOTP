using System;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;

namespace JTWorks.CodeStrip
{
    // A window station owns its clipboard. Never switch the user's desktop and
    // never open the interactive clipboard, even on a test failure.
    internal static class ClipboardChecks
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr CreateWindowStation(string name, uint flags, uint access, IntPtr sa);
        [DllImport("user32.dll")] private static extern IntPtr GetProcessWindowStation();
        [DllImport("user32.dll")] private static extern bool SetProcessWindowStation(IntPtr station);
        [DllImport("user32.dll")] private static extern bool CloseWindowStation(IntPtr station);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, uint flags, uint access, IntPtr sa);
        [DllImport("user32.dll")] private static extern IntPtr GetThreadDesktop(uint thread);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] private static extern bool LogonUser(string name, string domain, string password, int type, int provider, out IntPtr token);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
        [DllImport("user32.dll")] private static extern bool SetThreadDesktop(IntPtr desk);
        [DllImport("user32.dll")] private static extern bool CloseDesktop(IntPtr desk);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateWindowEx(uint ex, string cls, string title, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr data);
        [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr h);
        [DllImport("user32.dll")] private static extern bool OpenClipboard(IntPtr h);
        [DllImport("user32.dll")] private static extern bool CloseClipboard();
        [DllImport("user32.dll")] private static extern int CountClipboardFormats();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormat(string name);
        [DllImport("user32.dll")] private static extern IntPtr GetClipboardData(uint format);
        [DllImport("user32.dll")] private static extern bool IsClipboardFormatAvailable(uint format);
        [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr blob);
        [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr blob);
        [DllImport("kernel32.dll")] private static extern UIntPtr GlobalSize(IntPtr blob);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr h, StringBuilder s, int count);

        private static void Check(bool ok, string label) { if (!ok) throw new Exception(label); }
        private static IntPtr NewStation()
        {
            var h = CreateWindowStation(null, 1, 0x37f, IntPtr.Zero);
            if (h != IntPtr.Zero || Marshal.GetLastWin32Error() != 183) return h;
            // Standard accounts cannot name a station. If this logon's default
            // name is in use, obtain a fresh logon ID with the same local rights.
            // No account is created, no password is validated and no network is used.
            IntPtr token;
            if (!LogonUser("WAOTP-fixture", ".", Guid.NewGuid().ToString("N"), 9, 3, out token)) return IntPtr.Zero;
            try { using (WindowsIdentity.Impersonate(token)) return CreateWindowStation(null, 1, 0x37f, IntPtr.Zero); }
            finally { CloseHandle(token); }
        }
        private static IntPtr Window(string cls)
        {
            var w = CreateWindowEx(0, cls, null, 0, 0, 0, 50, 25, new IntPtr(-3), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            Check(w != IntPtr.Zero, "Fixture window unavailable"); return w;
        }
        private static IntPtr Flag(string name, int expected)
        {
            IntPtr data = GetClipboardData(RegisterClipboardFormat(name));
            Check(data != IntPtr.Zero && GlobalSize(data).ToUInt64() >= 4, "Missing DWORD: " + name);
            IntPtr p = GlobalLock(data); Check(p != IntPtr.Zero, "Invalid native clipboard allocation");
            try { Check(Marshal.ReadInt32(p) == expected, "Wrong DWORD for " + name); } finally { GlobalUnlock(data); }
            return data;
        }

        private static void Run(IntPtr reader)
        {
            Check(CountClipboardFormats() == 0, "Expected an empty isolated clipboard");
            foreach (string code in new[] { "000821", "A9c-036", "山川", "006154" })
            {
                var owner = Window("STATIC");
                try { CodeClipboard.Write(owner, code); }
                finally { DestroyWindow(owner); }
                Check(OpenClipboard(reader), "The writer left the clipboard locked");
                try
                {
                    var h = Flag("CanIncludeInClipboardHistory", 1);
                    var c = Flag("CanUploadToCloudClipboard", 0);
                    var text = GetClipboardData(13);
                    Check(text != IntPtr.Zero && h != c && c != text && h != text, "Formats shared or lost their allocations");
                    Check(!IsClipboardFormatAvailable(RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing")), "Monitor cannot see this copy");
                }
                finally { CloseClipboard(); }
                SendMessage(reader, 0xb1, IntPtr.Zero, new IntPtr(-1)); // EM_SETSEL: replace prior test text
                SendMessage(reader, 0x302, IntPtr.Zero, IntPtr.Zero); // WM_PASTE, after the owner exited
                var s = new StringBuilder(80); GetWindowText(reader, s, s.Capacity);
                Check(s.ToString() == code, "Native paste returned stale or malformed text");
            }
            // Windows must retain the previous item when a new copy cannot open the clipboard.
            using (var held = new ManualResetEvent(false))
            using (var done = new ManualResetEvent(false))
            {
                bool locked = false;
                var desktop = GetThreadDesktop(GetCurrentThreadId());
                var other = new Thread(delegate() {
                    IntPtr holder = IntPtr.Zero;
                    try {
                        if (SetThreadDesktop(desktop)) { holder = Window("STATIC"); locked = OpenClipboard(holder); }
                    } finally { held.Set(); }
                    try { if (locked) { done.WaitOne(); CloseClipboard(); } }
                    finally { if (holder != IntPtr.Zero) DestroyWindow(holder); }
                });
                other.Start(); held.WaitOne();
                try
                {
                    Check(locked, "Could not simulate another clipboard reader");
                    bool failed = false;
                    try { CodeClipboard.Write(reader, "unexpected"); } catch (ExternalException) { failed = true; }
                    Check(failed, "The busy clipboard incorrectly reported a copy");
                }
                finally { done.Set(); other.Join(); }
            }
            SendMessage(reader, 0xb1, IntPtr.Zero, new IntPtr(-1)); SendMessage(reader, 0x302, IntPtr.Zero, IntPtr.Zero);
            var last = new StringBuilder(80); GetWindowText(reader, last, last.Capacity);
            Check(last.ToString() == "006154", "A failed copy displaced the previous live item");
        }

        public static int Main()
        {
            IntPtr original = GetProcessWindowStation(), threadDesktop = GetThreadDesktop(GetCurrentThreadId());
            IntPtr station = IntPtr.Zero, desk = IntPtr.Zero, reader = IntPtr.Zero;
            try
            {
                // An unnamed, create-only station needs no elevation and cannot
                // attach to any existing clipboard, even in a noninteractive login.
                station = NewStation();
                Check(station != IntPtr.Zero && SetProcessWindowStation(station), "Could not isolate the clipboard");
                desk = CreateDesktop("fixture", IntPtr.Zero, IntPtr.Zero, 0, 0x1ff, IntPtr.Zero);
                Check(desk != IntPtr.Zero && SetThreadDesktop(desk), "Could not enter the private desktop");
                reader = Window("EDIT"); Run(reader);
                Console.WriteLine("Private Windows clipboard: both native policy DWORDs, paste after owner exit, repeated copies and busy ownership passed.");
                return 0;
            }
            catch (Exception e) { Console.Error.WriteLine(e.Message); return 1; }
            finally
            {
                if (reader != IntPtr.Zero) DestroyWindow(reader);
                SetProcessWindowStation(original); SetThreadDesktop(threadDesktop);
                if (desk != IntPtr.Zero) CloseDesktop(desk);
                if (station != IntPtr.Zero) CloseWindowStation(station);
            }
        }
    }
}
