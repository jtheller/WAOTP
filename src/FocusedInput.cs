using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;

namespace JTWorks.CodeStrip
{
    // A single user click, never a background search for an input field.
    internal sealed class FocusedInput : IFillTarget
    {
        private readonly IntPtr foreground, focus;
        private readonly uint thread, foregroundPid, focusPid;
        private const int ProbeMs = 850, SendMs = 650, LifetimeMs = 1800;
        private readonly int ticket;
        private readonly long started = Stopwatch.GetTimestamp();
        private volatile bool cancelled;
        private static int generation, probing;
        private bool native, numeric;
        private AutomationElement originalEdit;

        private FocusedInput(IntPtr foreground, IntPtr focus, uint thread, uint foregroundPid, uint focusPid, int ticket)
        {
            this.foreground = foreground; this.focus = focus; this.thread = thread;
            this.foregroundPid = foregroundPid; this.focusPid = focusPid; this.ticket = ticket;
        }

        internal static async Task<IFillTarget> Capture()
        {
            int ticket = Interlocked.Increment(ref generation);
            IntPtr window = GetForegroundWindow();
            uint owner, child;
            uint thread = GetWindowThreadProcessId(window, out owner);
            var info = ThreadInfo.Create();
            if (window == IntPtr.Zero || thread == 0 || owner == GetCurrentProcessId() || ModifiersDown() ||
                !GetGUIThreadInfo(thread, ref info) || !EditingWindow(window, info) ||
                GetWindowThreadProcessId(info.focus, out child) == 0) return null;
            var target = new FocusedInput(window, info.focus, thread, owner, child, ticket);
            var name = new StringBuilder(128);
            if (GetClassName(info.focus, name, name.Capacity) == 0) return null;
            target.native = IsNativeEdit(name.ToString());
            if (target.native) return target.NativeWritable() ? target : null;

            // Different DOM fields share an HWND. Identify the element before
            // copying, and veto a focus change while that first query is in flight.
            // Install and remove the process-scoped WinEvent hook on the tray STA.
            using (var watch = new FocusWatch(target))
            {
                if (!watch.Ready) return null;
                var probe = OnWorker(delegate {
                    if (!target.StillCurrent()) return false;
                    var edit = AutomationElement.FocusedElement;
                    if (!target.Writable(edit) || !target.StillCurrent()) return false;
                    target.originalEdit = edit; target.numeric = edit.Current.ControlType == ControlType.Spinner;
                    return true;
                });
                if (await Task.WhenAny(probe, Task.Delay(ProbeMs)) == probe && await probe && !watch.Changed && target.StillCurrent())
                    return target;
            }
            target.Dispose();
            return null;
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
            if (cancelled || ticket != Volatile.Read(ref generation) || GetForegroundWindow() != foreground ||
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

        public async Task<bool> Insert(string value)
        {
            if (String.IsNullOrEmpty(value) || value.Length > 32 || !StillCurrent()) return false;
            // Never generate a command, tab, line break, or submission.
            foreach (char c in value)
                if ((!Char.IsLetterOrDigit(c) && c != '-' && c != ' ') || (numeric && (c < '0' || c > '9'))) return false;
            if (native)
            {
                // EM_REPLACESEL edits only the caret/selection in this exact HWND.
                if (NativeWritable() && StillCurrent())
                {
                    IntPtr result;
                    return SendMessageTimeout(focus, 0x00c2, new IntPtr(1), value, 0x0023, 100, out result) != IntPtr.Zero;
                }
                return false;
            }

            var send = OnWorker(delegate {
                if (!StillCurrent() || originalEdit == null) return false;
                var keys = TextInput(value, GetKeyboardLayout(thread));
                if (!Writable(originalEdit)) return false;
                var now = AutomationElement.FocusedElement;
                if (now == null || !Automation.Compare(originalEdit, now) || !StillCurrent()) return false;
                // One batch, no focus changes, no Enter, no retry on a partial write.
                return SendInput((uint)keys.Length, keys, Marshal.SizeOf(typeof(Input))) == keys.Length;
            });
            if (await Task.WhenAny(send, Task.Delay(SendMs)).ConfigureAwait(false) == send) return await send.ConfigureAwait(false);
            Dispose(); return false;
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

        private sealed class FocusWatch : IDisposable
        {
            private readonly WinEvent callback;
            private readonly IntPtr first, second;
            private readonly uint initialInput;
            private bool announced;
            private IntPtr previousWindow;
            private int previousObject, previousChild;
            internal bool Ready { get; private set; }
            internal bool Changed { get; private set; }
            internal FocusWatch(FocusedInput target)
            {
                var input = LastInput.Create();
                if (!GetLastInputInfo(ref input)) return;
                initialInput = input.time;
                callback = delegate(IntPtr hook, uint evt, IntPtr h, int obj, int child, uint tid, uint time) {
                    if (h != target.foreground && h != target.focus && !IsChild(target.foreground, h)) return;
                    if (announced && h == previousWindow && obj == previousObject && child == previousChild) return;
                    // A cold browser announces its already-focused DOM node when
                    // accessibility starts. Accept that one announcement only if it
                    // preceded any new input; the element is still compared at send.
                    var latest = LastInput.Create();
                    if (announced || !GetLastInputInfo(ref latest) || latest.time != initialInput) Changed = true;
                    announced = true; previousWindow = h; previousObject = obj; previousChild = child;
                };
                first = Watch(target.foregroundPid);
                if (target.focusPid != target.foregroundPid) second = Watch(target.focusPid);
                Ready = first != IntPtr.Zero && (target.focusPid == target.foregroundPid || second != IntPtr.Zero);
            }
            private IntPtr Watch(uint pid) { return SetWinEventHook(0x8005, 0x8005, IntPtr.Zero, callback, pid, 0, 2); } // EVENT_OBJECT_FOCUS, SKIPOWNPROCESS
            public void Dispose()
            {
                if (second != IntPtr.Zero) UnhookWinEvent(second);
                if (first != IntPtr.Zero) UnhookWinEvent(first);
                GC.KeepAlive(callback);
            }
        }
        private delegate void WinEvent(IntPtr hook, uint evt, IntPtr h, int obj, int child, uint tid, uint time);
        [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, WinEvent callback, uint pid, uint tid, uint flags);
        [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
        [StructLayout(LayoutKind.Sequential)] private struct LastInput
        { internal uint size, time; internal static LastInput Create() { return new LastInput { size = 8 }; } }
        [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInput info);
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
        [DllImport("user32.dll")] private static extern uint SendInput(uint count, Input[] input, int size);
    }
}
