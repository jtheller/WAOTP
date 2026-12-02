using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;

namespace JTWorks.CodeStrip
{
    // No field values or document contents are read; only a click or F11 can insert.
    internal sealed class FocusedInput : IFillTarget
    {
        private readonly IntPtr foreground, focus;
        private readonly uint thread, foregroundPid, focusPid;
        private const int WarmupMs = 750, SendMs = 650, LifetimeMs = 1800;
        private Task<bool> probe;
        private readonly long started = Stopwatch.GetTimestamp();
        private volatile bool cancelled;
        private static int probing;
        private bool native;
        private AutomationElement originalEdit;

        private FocusedInput(IntPtr foreground, IntPtr focus, uint thread, uint foregroundPid, uint focusPid)
        {
            this.foreground = foreground; this.focus = focus; this.thread = thread;
            this.foregroundPid = foregroundPid; this.focusPid = focusPid;
        }

        // A banner snapshots only the identity of the focused element. Eligibility
        // and the exact focus are checked after the user's clipboard write.
        internal static IFillTarget Bookmark()
        {
            IntPtr window = GetForegroundWindow();
            uint owner, child;
            uint thread = GetWindowThreadProcessId(window, out owner);
            var info = ThreadInfo.Create();
            if (window == IntPtr.Zero || thread == 0 || owner == GetCurrentProcessId() || ModifiersDown() ||
                !GetGUIThreadInfo(thread, ref info) || !EditingWindow(window, info) ||
                GetWindowThreadProcessId(info.focus, out child) == 0) return null;
            var target = new FocusedInput(window, info.focus, thread, owner, child);
            var name = new StringBuilder(128);
            if (GetClassName(info.focus, name, name.Capacity) == 0) return null;
            target.native = IsNativeEdit(name.ToString());
            if (!target.native) target.probe = OnWorker(delegate {
                for (int delay = 20; target.StillCurrent(); delay *= 2)
                {
                    var element = AutomationElement.FocusedElement;
                    if (element == null) return false;
                    var infoNow = element.Current;
                    if (infoNow.ProcessId != owner && infoNow.ProcessId != child) return false;
                    var type = infoNow.ControlType;
                    if (type == ControlType.Edit || type == ControlType.Spinner)
                    { target.originalEdit = element; return target.StillCurrent(); }
                    // A cold web provider can initially report its host pane.
                    // Only retry the focused element, and only before the click.
                    if (delay > 160 || (type != ControlType.Pane && type != ControlType.Document) ||
                        Stopwatch.GetTimestamp() - target.started >= Stopwatch.Frequency * WarmupMs / 1000) return false;
                    Thread.Sleep(delay);
                }
                return false;
            });
            return target;
        }

        public bool IsReady
        {
            // Never await a provider on the copy path. A provider that identifies
            // its field only AFTER the clipboard write cannot name the original field.
            get { return StillCurrent() && (native || (probe.Status == TaskStatus.RanToCompletion && probe.Result)); }
        }

        private static bool EditingWindow(IntPtr window, ThreadInfo info)
        {
            // A menu or a move/resize loop has keyboard ownership, even if a
            // previously focused edit HWND is still reported.
            return (info.flags & 0x1e) == 0 && info.focus != IntPtr.Zero && info.active == window &&
                (info.focus == window || IsChild(window, info.focus)) && IsWindowVisible(info.focus) && IsWindowEnabled(info.focus);
        }

        private bool StillCurrent()
        {
            if (cancelled || GetForegroundWindow() != foreground ||
                Stopwatch.GetTimestamp() - started > Stopwatch.Frequency * LifetimeMs / 1000 || ModifiersDown()) return false;
            var info = ThreadInfo.Create(); uint pid;
            return GetGUIThreadInfo(thread, ref info) && info.focus == focus && EditingWindow(foreground, info) &&
                GetWindowThreadProcessId(focus, out pid) != 0 && pid == focusPid;
        }

        private static bool ModifiersDown()
        {
            return GetAsyncKeyState(0x10) < 0 || GetAsyncKeyState(0x11) < 0 || GetAsyncKeyState(0x12) < 0 ||
                GetAsyncKeyState(0x5b) < 0 || GetAsyncKeyState(0x5c) < 0;
        }

        private static bool IsNativeEdit(string cls)
        {
            if (cls.StartsWith("WindowsForms10.", StringComparison.OrdinalIgnoreCase))
            {
                cls = cls.Substring("WindowsForms10.".Length);
                int dot = cls.IndexOf('.'); if (dot >= 0) cls = cls.Substring(0, dot);
            }
            return String.Equals(cls, "Edit", StringComparison.OrdinalIgnoreCase) ||
                cls.Equals("RichEdit", StringComparison.OrdinalIgnoreCase) || cls.Equals("RichEdit20A", StringComparison.OrdinalIgnoreCase) ||
                cls.Equals("RichEdit20W", StringComparison.OrdinalIgnoreCase) || cls.Equals("RichEdit50W", StringComparison.OrdinalIgnoreCase);
        }

        private bool NativeWritable() { return (GetWindowLong(focus, -16) & 0x0800) == 0; }

        public async Task<bool> Insert(string value, bool pressEnter)
        {
            if (String.IsNullOrEmpty(value) || value.Length > 32 || !IsReady) return false;
            long deadline = Stopwatch.GetTimestamp() + Stopwatch.Frequency * SendMs / 1000;
            // Notification text never supplies control keys. Enter is a separate action.
            foreach (char c in value)
                if (!Char.IsLetterOrDigit(c) && c != '-' && c != ' ') return false;
            if (native)
            {
                // EM_REPLACESEL edits only the caret/selection in this exact HWND.
                bool checkValue = false;
                bool inserted = await Task.Run(delegate {
                    if (!StillCurrent() || !NativeWritable() || !StillCurrent()) return false;
                    int start = 0, end = 0, length = 0;
                    bool canConfirm = pressEnter && NativeSelection(out start, out end, out length) && start == 0 && end == length;
                    IntPtr result;
                    if (!StillCurrent() || SendMessageTimeout(focus, 0x00c2, new IntPtr(1), value, 0x0023, 100, out result) == IntPtr.Zero) return false;
                    int afterStart, afterEnd, afterLength;
                    checkValue = canConfirm && StillCurrent() && NativeSelection(out afterStart, out afterEnd, out afterLength) &&
                        afterStart == value.Length && afterEnd == afterStart && afterLength == value.Length;
                    return true;
                });
                if (checkValue) await WithinDeadline(OnWorker(delegate {
                    if (!StillCurrent()) return false;
                    var edit = AutomationElement.FromHandle(focus);
                    if (edit != null && !edit.Current.IsPassword && FilledEdit.MatchesWholeField(edit, value) && NativeWritable()) PressEnter(deadline);
                    return true;
                }));
                return inserted;
            }

            var send = OnWorker(delegate {
                if (!StillCurrent() || originalEdit == null) return false;
                var keys = TextInput(value, GetKeyboardLayout(thread));
                if (!Writable(originalEdit)) return false;
                if (originalEdit.Current.ControlType == ControlType.Spinner)
                    foreach (char c in value) if (c < '0' || c > '9') return false;
                var receipt = pressEnter ? FilledEdit.Observe(originalEdit, value) : null;
                var now = AutomationElement.FocusedElement;
                if (now == null || !Automation.Compare(originalEdit, now) || !StillCurrent() || Stopwatch.GetTimestamp() >= deadline) return false;
                if (SendInput((uint)keys.Length, keys, Marshal.SizeOf(typeof(Input))) != keys.Length) return false;
                if (receipt != null) receipt.Confirm(StillCurrent, Writable, () => PressEnter(deadline));
                return true;
            });
            return await WithinDeadline(send);
        }

        private async Task<bool> WithinDeadline(Task<bool> send)
        {
            if (await Task.WhenAny(send, Task.Delay(SendMs)) == send) return await send;
            cancelled = true; return false;
        }

        private bool NativeSelection(out int start, out int end, out int length)
        {
            // Both messages return numbers; never read the text of the native edit.
            IntPtr sel, len; start = end = length = 0;
            if (SendMessageTimeout(focus, 0x00b0, IntPtr.Zero, IntPtr.Zero, 0x0023, 75, out sel) == IntPtr.Zero ||
                unchecked((uint)sel.ToInt64()) == UInt32.MaxValue ||
                SendMessageTimeout(focus, 0x000e, IntPtr.Zero, IntPtr.Zero, 0x0023, 75, out len) == IntPtr.Zero) return false;
            uint packed = unchecked((uint)sel.ToInt64());
            start = (int)(packed & 0xffff); end = (int)(packed >> 16); length = len.ToInt32();
            return start <= end && end <= length;
        }

        private void PressEnter(long deadline)
        {
            var key = new Key { vk = 0x0d, scan = (ushort)MapVirtualKeyEx(0x0d, 0, GetKeyboardLayout(thread)) };
            var input = new Input[2]; input[0].type = input[1].type = 1;
            input[0].data.key = key; key.flags = 2; input[1].data.key = key;
            if (StillCurrent() && GetAsyncKeyState(0x0d) >= 0 && Stopwatch.GetTimestamp() < deadline)
                SendInput(2, input, Marshal.SizeOf(typeof(Input)));
        }

        // UIA providers are out of process and can stall or disappear. Never
        // block the tray STA, queue a late fill, or let a provider crash WAOTP.
        private static Task<bool> OnWorker(Func<bool> work)
        {
            if (Interlocked.CompareExchange(ref probing, 1, 0) != 0) return Task.FromResult(false);
            return Task.Run(delegate {
                try { return work(); }
                catch (Exception) { return false; }
                finally { Volatile.Write(ref probing, 0); }
            });
        }

        private bool Writable(AutomationElement element)
        {
            if (element == null) return false;
            var p = element.Current;
            var type = p.ControlType;
            if ((p.ProcessId != foregroundPid && p.ProcessId != focusPid) || (type != ControlType.Edit && type != ControlType.Spinner) ||
                !p.HasKeyboardFocus || !p.IsEnabled || p.IsOffscreen) return false;
            object pattern;
            if (element.TryGetCurrentPattern(ValuePattern.Pattern, out pattern)) return !((ValuePattern)pattern).Current.IsReadOnly;
            // A range-only spinner need not accept text at all.
            return type == ControlType.Edit && element.TryGetCurrentPattern(TextPattern.Pattern, out pattern) &&
                Equals(((TextPattern)pattern).DocumentRange.GetAttributeValue(TextPattern.IsReadOnlyAttribute), false);
        }

        public void Dispose() { cancelled = true; }

        private static Input[] TextInput(string text, IntPtr layout)
        {
            var keys = new Input[text.Length * 2];
            bool digits = layout != IntPtr.Zero;
            if (digits) foreach (char c in text) if (c < '0' || c > '9' || VkKeyScanEx(c, layout) != c) { digits = false; break; }
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                var key = new Key { scan = c, flags = 4 }; // literal Unicode; never synthesize shortcut modifiers
                // Some segmented OTP forms accept only keyboard digit events.
                // Map only unmodified, matching digit keys on the target layout.
                if (digits)
                {
                    uint scan = MapVirtualKeyEx(c, 0, layout);
                    if (scan != 0) key = new Key { vk = c, scan = (ushort)scan };
                }
                keys[2 * i].type = keys[2 * i + 1].type = 1;
                keys[2 * i].data.key = key; key.flags |= 2; keys[2 * i + 1].data.key = key;
            }
            return keys;
        }

        [StructLayout(LayoutKind.Sequential)] private struct ThreadInfo
        {
            internal int size, flags;
            internal IntPtr active, focus, capture, menu, move, caret;
            internal int left, top, right, bottom;
            internal static ThreadInfo Create() { return new ThreadInfo { size = Marshal.SizeOf(typeof(ThreadInfo)) }; }
        }
        [StructLayout(LayoutKind.Sequential)] private struct Key { internal ushort vk, scan; internal uint flags, time; internal UIntPtr extra; }
        [StructLayout(LayoutKind.Sequential)] private struct Mouse { internal int x, y; internal uint data, flags, time; internal UIntPtr extra; }
        [StructLayout(LayoutKind.Explicit)] private struct InputData { [FieldOffset(0)] internal Key key; [FieldOffset(0)] internal Mouse mouse; }
        [StructLayout(LayoutKind.Sequential)] private struct Input { internal uint type; internal InputData data; }
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("kernel32.dll")] private static extern uint GetCurrentProcessId();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref ThreadInfo info);
        [DllImport("user32.dll")] private static extern bool IsChild(IntPtr parent, IntPtr child);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] private static extern bool IsWindowEnabled(IntPtr h);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] private static extern IntPtr GetKeyboardLayout(uint thread);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern short VkKeyScanEx(char c, IntPtr layout);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint MapVirtualKeyEx(uint code, uint type, IntPtr layout);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, StringBuilder name, int capacity);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(IntPtr h, int index);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, string text, uint flags, uint ms, out IntPtr result);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint ms, out IntPtr result);
        [DllImport("user32.dll")] private static extern uint SendInput(uint count, Input[] input, int size);
    }
}
