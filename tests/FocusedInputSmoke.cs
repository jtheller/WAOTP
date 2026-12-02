using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Forms.Integration;
using Forms = System.Windows.Forms;
using Wpf = System.Windows.Controls;

namespace JTWorks.CodeStrip
{
    // A separate, disposable foreground application owns all of the test fields.
    // No clipboard contents, third-party field values or window titles are read.
    internal static class FocusedInputSmoke
    {
        private const int SelectField = 0x8041, FocusSibling = 0x8042, ReadResult = 0x8043, Ready = 0x8044, FieldReady = 0x8045, ReadF11 = 0x8046;
        private const int ReadEnters = 0x8047, ReadShape = 0x8048;
        private const string Initial = "abXYcd", Sample = "0Q-314", Digits = "031402";
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(uint pid);
        [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
        [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr h, int id, uint modifiers, uint vk);
        [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr h, int id);

        private static int FieldResult(string value, string expected) { return value == Initial ? 0 : value == expected ? 1 : 2; }
        private static bool NativeField(int which) { return which == 1 || which == 3 || which == 8 || which == 9 || which == 10 || which == 11; }
        private static bool WholeField(int which) { return which >= 7; }

        private static int Fixture(string title)
        {
            var window = new Window { Title = title, Width = 295, Height = 160, ShowInTaskbar = false, Topmost = true,
                WindowStyle = WindowStyle.ToolWindow, WindowStartupLocation = WindowStartupLocation.Manual,
                Left = SystemParameters.WorkArea.Left + 25, Top = SystemParameters.WorkArea.Top + 40 };
            var panel = new Wpf.StackPanel();
            var native = new Forms.TextBox();
            var edit = new Wpf.TextBox();
            var sibling = new Wpf.TextBox();
            var button = new Wpf.Button { Content = "Test control" };
            var host = new WindowsFormsHost { Child = native, Height = 26 };
            panel.Children.Add(host); panel.Children.Add(edit); panel.Children.Add(sibling); panel.Children.Add(button);
            window.Content = panel;
            bool ready = false, selected = false;
            int f11 = 0, enters = 0, fieldKind = 0;
            string expected = "ab" + Sample + "cd";
            ComponentDispatcher.ThreadFilterMessage += delegate(ref MSG msg, ref bool handled) {
                if (msg.message == 0x100 && msg.wParam == new IntPtr(13))
                {
                    enters += (native.Focused && native.Text == expected) || (edit.IsKeyboardFocused && edit.Text == expected) ? 1 : 100;
                    handled = true;
                }
            };
            window.PreviewKeyDown += (sender, e) => {
                if (e.Key == System.Windows.Input.Key.F11) { f11++; e.Handled = true; }
            };
            edit.TextChanged += delegate { if (selected && fieldKind == 7 && edit.Text == expected) sibling.Focus(); };
            native.TextChanged += delegate { if (selected && fieldKind == 8 && native.Text == expected) sibling.Focus(); };
            window.SourceInitialized += delegate {
                HwndSource.FromHwnd(new WindowInteropHelper(window).Handle).AddHook(
                    delegate(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) {
                        int which = w.ToInt32();
                        if (msg == SelectField)
                        {
                            selected = false;
                            // SendMessage can overtake the mouse input used to activate the fixture.
                            // Select the requested field after WPF has dispatched that input.
                            window.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, (Action)delegate {
                                string code = which == 6 || which == 13 ? Digits : Sample;
                                expected = WholeField(which) ? code : "ab" + code + "cd";
                                fieldKind = which; enters = 0; native.MaxLength = which == 9 ? 2 : 32767;
                                native.CharacterCasing = which == 10 ? Forms.CharacterCasing.Lower : Forms.CharacterCasing.Normal;
                                native.Text = edit.Text = sibling.Text = Initial;
                                native.ReadOnly = which == 3; edit.IsReadOnly = which == 4;
                                int start = WholeField(which) ? 0 : 2, length = WholeField(which) ? Initial.Length : 2;
                                if (NativeField(which)) { host.Focus(); native.Focus(); native.Select(start, length); }
                                else if (which == 5) button.Focus();
                                else { edit.Focus(); edit.Select(start, length); }
                                selected = true;
                            });
                        }
                        else if (msg == Ready) { handled = true; return ready ? new IntPtr(1) : IntPtr.Zero; }
                        else if (msg == ReadF11) { handled = true; return new IntPtr(f11); }
                        else if (msg == ReadEnters) { handled = true; return new IntPtr(enters); }
                        else if (msg == ReadShape)
                        {
                            handled = true;
                            string text = NativeField(which) ? native.Text : edit.Text;
                            int at = text.IndexOf(which == 6 || which == 13 ? Digits : Sample, StringComparison.Ordinal);
                            return new IntPtr(Math.Min(65535, text.Length) + ((at + 1) << 16));
                        }
                        else if (msg == FieldReady)
                        {
                            handled = true;
                            int start = WholeField(which) ? 0 : 2, length = WholeField(which) ? Initial.Length : 2;
                            bool focused = NativeField(which) ? native.Focused && native.SelectionStart == start && native.SelectionLength == length :
                                which == 5 ? button.IsKeyboardFocused : edit.IsKeyboardFocused && edit.SelectionStart == start && edit.SelectionLength == length;
                            return selected && focused ? new IntPtr(1) : IntPtr.Zero;
                        }
                        else if (msg == FocusSibling) { sibling.Focus(); sibling.Select(2, 2); }
                        else if (msg == ReadResult)
                        {
                            handled = true;
                            return new IntPtr(FieldResult(native.Text, expected) + 4 * FieldResult(edit.Text, expected) + 16 * FieldResult(sibling.Text, expected));
                        }
                        else return IntPtr.Zero;
                        handled = true; return new IntPtr(1);
                    });
            };
            window.ContentRendered += delegate { window.Activate(); edit.Focus(); ready = true; };
            new Application().Run(window);
            return 0;
        }

        private static int Message(IntPtr window, uint msg, int value = 0)
        { return SendMessage(window, msg, new IntPtr(value), IntPtr.Zero).ToInt32(); }

        private static bool Until(Func<bool> check, int ms)
        {
            var watch = Stopwatch.StartNew();
            do { Forms.Application.DoEvents(); if (check()) return true; Thread.Sleep(10); } while (watch.ElapsedMilliseconds < ms);
            return check();
        }

        private static void RunCase(IntPtr window, uint pid, int which, int expected, string name, bool switchField = false, bool failCopy = false, bool copyOnly = false, bool physical = false, bool move = false, bool enterEnabled = true)
        {
            uint owner;
            if (GetWindowThreadProcessId(window, out owner) == 0 || owner != pid || GetForegroundWindow() != window)
                throw new InvalidOperationException("The dedicated fixture must have foreground focus: " + name);
            Message(window, SelectField, which);
            if (!Until(() => Message(window, FieldReady, which) == 1, 1200))
                throw new InvalidOperationException("The fixture did not focus the requested field: " + name);
            int writes = 0, bookmarks = 0; uint clipboard = GetClipboardSequenceNumber();
            IFillTarget candidate = null;
            string sample = which == 6 || which == 13 ? Digits : Sample;
            using (var pointer = new BannerPointer())
            using (var strip = new CopyStrip(sample, Forms.Screen.PrimaryScreen, 0, BannerPalette.SystemHighlight, data => {
                if (data != sample)
                    throw new InvalidOperationException("Incorrect copy payload.");
                writes++;
                if (move) pointer.Nudge();
                if (switchField) Message(window, FocusSibling);
                if (failCopy) throw new ExternalException("Simulated clipboard contention");
            }, () => {
                ++bookmarks;
                return candidate = GetForegroundWindow() == window ? FocusedInput.Bookmark() : null;
            }, copyOnly, () => enterEnabled))
            {
                strip.Present(false);
                if ((expected != 0 || switchField) && !Until(() => candidate != null && candidate.IsReady, 950))
                    throw new Exception("The fixture field was not identified: " + name + " (foreground=" + (GetForegroundWindow() == window) +
                        ", selected=" + Message(window, FieldReady, which) + ", bookmark=" + (candidate != null) + ", modifiers=" + Forms.Control.ModifierKeys + ").");
                var copy = strip.Controls[0].AccessibilityObject.GetChild(1);
                if (Message(window, FieldReady, which) != 1) throw new Exception("The fixture selection changed before the action: " + name);
                if (physical) pointer.Click(strip, window);
                else { copy.DoDefaultAction(); if (!failCopy) copy.DoDefaultAction(); }
                if (!Until(() => writes > 0, 2000)) throw new Exception("Copy did not complete: " + name);
                if (copy.Name != Strings.Get(failCopy ? Caption.ClipboardBusy : Caption.Copied) || (copyOnly ? bookmarks != 0 : bookmarks == 0))
                    throw new Exception("Unexpected copy feedback or focus bookmark: " + name);
                int expectedEnters = enterEnabled && which >= 11 && !copyOnly && !failCopy ? 1 : 0;
                if (expected != 0) Until(() => Message(window, ReadResult) == expected, 1200);
                Until(() => Message(window, ReadEnters) != 0, expectedEnters == 0 ? 750 : 1000);
                int result = Message(window, ReadResult);
                int enters = Message(window, ReadEnters);
                if (result != expected || enters != expectedEnters || writes != 1 || GetClipboardSequenceNumber() != clipboard)
                {
                    int shape = Message(window, ReadShape, which);
                    throw new Exception(name + ": result " + result + ", expected " + expected + ", writes " + writes + ", Enter " + enters + " (expected " + expectedEnters +
                        "), field length " + (shape & 0xffff) + ", sample offset " + ((shape >> 16) - 1));
                }
            }
            Console.WriteLine("Passed: " + name);
        }

        private static Forms.AccessibleObject Hint(string code)
        {
            return Forms.Application.OpenForms.OfType<CopyStrip>().Select(s => s.Controls[0].AccessibilityObject)
                .Single(a => a.GetChild(0).Name == code).GetChild(1);
        }

        private static void ShortcutCases(IntPtr window)
        {
            uint clipboard = GetClipboardSequenceNumber();
            var writes = new List<string>(); bool busy = false; int bookmarks = 0;
            var stack = new StripStack(() => BannerPalette.SystemHighlight, data => {
                if (busy) { busy = false; throw new ExternalException("Test clipboard busy"); }
                writes.Add(data);
            }, () => { ++bookmarks; return GetForegroundWindow() == window ? FocusedInput.Bookmark() : null; });
            try
            {
                Message(window, SelectField, 5);
                if (!Until(() => Message(window, FieldReady, 5) == 1, 1200)) throw new Exception("Fixture button not focused.");
                using (var owner = new Forms.Control())
                {
                    if (!RegisterHotKey(owner.Handle, 1, 0x4000, (uint)Forms.Keys.F11)) throw new Exception("Another application owns the fixture's F11.");
                    try
                    {
                        stack.Show(Digits, true);
                        var hint = Hint(Digits);
                        if (hint.KeyboardShortcut == "F11" || hint.Name.Contains("F11")) throw new Exception("Unavailable F11 was advertised.");
                        hint.DoDefaultAction();
                        if (!writes.SequenceEqual(new[] { Digits })) throw new Exception("F11 conflict prevented clicking.");
                    }
                    finally { stack.Clear(); UnregisterHotKey(owner.Handle, 1); }
                }
                int delivered = Message(window, ReadF11);
                BannerPointer.F11(window);
                if (!Until(() => Message(window, ReadF11) == delivered + 1, 500)) throw new Exception("Idle F11 did not reach the foreground.");
                ++delivered;
                writes.Clear();
                stack.Show(Sample);
                stack.Show(Digits, true);
                var older = Hint(Sample); var newer = Hint(Digits);
                if (older.Name.Contains("F11") || newer.Name != Strings.Get(Caption.CopyOnlyKey) || newer.KeyboardShortcut != "F11")
                    throw new Exception("Only the newest actionable strip should advertise F11.");
                BannerPointer.F11(window, delegate {
                    if (!Until(() => writes.Count == 1, 500) || newer.Name != Strings.Get(Caption.Copied) || older.KeyboardShortcut != "F11")
                        throw new Exception("F11 did not copy the newest strip and transfer to the older one.");
                });
                Until(() => writes.Count > 1, 150);
                if (!writes.SequenceEqual(new[] { Digits }) || Message(window, ReadF11) != delivered)
                    throw new Exception("Holding F11 copied twice or leaked the key.");

                // Focus the field after the toast appeared; wait past the original
                // bookmark's lifetime without touching the banner or the mouse.
                Message(window, SelectField, 12);
                if (!Until(() => Message(window, FieldReady, 12) == 1, 1200)) throw new Exception("Fixture edit not focused.");
                Until(() => false, 2300);
                BannerPointer.F11(window, delegate {
                    if (!Until(() => writes.Count == 2, 500)) throw new Exception("F11 did not copy the last strip.");
                });
                if (!Until(() => Message(window, ReadResult) == 4 && Message(window, ReadEnters) == 1, 1400) || !writes.SequenceEqual(new[] { Digits, Sample }) ||
                    GetForegroundWindow() != window || Message(window, ReadF11) != delivered)
                    throw new Exception("F11 failed in the late-focused WPF field: field=" + Message(window, ReadResult) + ", copies=" + writes.Count +
                        ", foreground=" + (GetForegroundWindow() == window) + ", extra F11 events=" + (Message(window, ReadF11) - delivered) + ".");
                using (var probe = new Forms.Control())
                    if (!Until(() => RegisterHotKey(probe.Handle, 1, 0x4000, (uint)Forms.Keys.F11) && UnregisterHotKey(probe.Handle, 1), 300))
                        throw new Exception("F11 was not released after key-up.");
                BannerPointer.F11(window);
                ++delivered;
                if (!Until(() => Message(window, ReadF11) == delivered, 500)) throw new Exception("Processed banners retained F11.");

                stack.Clear();
                int beforeRetry = bookmarks;
                busy = true; stack.Show(Digits, true);
                newer = Hint(Digits);
                BannerPointer.F11(window);
                if (!Until(() => newer.Name == Strings.Get(Caption.ClipboardBusyKey), 500)) throw new Exception("Busy copy lost the retry shortcut.");
                BannerPointer.F11(window);
                if (!Until(() => writes.Count == 3, 500) || newer.Name != Strings.Get(Caption.Copied) || bookmarks != beforeRetry)
                    throw new Exception("F11 retry failed or a domain-bound strip requested an input field.");
                stack.Clear();
                stack.Show(Sample); stack.Show(Digits);
                Hint(Digits).Parent.GetChild(2).DoDefaultAction();
                if (Hint(Sample).KeyboardShortcut != "F11") throw new Exception("Dismissing the latest strip did not restore the earlier shortcut.");
                stack.Clear();
                BannerPointer.F11(window); ++delivered;
                if (!Until(() => Message(window, ReadF11) == delivered, 500) || writes.Count != 3 || GetClipboardSequenceNumber() != clipboard)
                    throw new Exception("Clear retained F11 or changed the clipboard.");
            }
            finally { stack.Clear(); }
            Console.WriteLine("Passed: OS F11 passthrough, conflict/click fallback, newest strip, no repeat, late WPF focus, retry, dismiss and clear.");
        }

        [STAThread]
        public static int Main(string[] args)
        {
            if (args.Length == 2 && args[0] == "--fixture") return Fixture("WAOTP field test " + args[1]);
            string id = Guid.NewGuid().ToString("N"), title = "WAOTP field test " + id;
            Forms.Application.EnableVisualStyles();
            using (var child = Process.Start(new ProcessStartInfo(Forms.Application.ExecutablePath, "--fixture " + id) {
                UseShellExecute = false, CreateNoWindow = true }))
            {
                IntPtr window = IntPtr.Zero;
                try
                {
                    uint pid = (uint)child.Id; AllowSetForegroundWindow(pid);
                    if (!Until(() => { uint owner; var h = FindWindow(null, title);
                        if (h == IntPtr.Zero || GetWindowThreadProcessId(h, out owner) == 0 || owner != pid) return false;
                        window = h; return Message(h, Ready) == 1; }, 5000))
                        throw new Exception("Could not start the dedicated test window.");
                    using (var pointer = new BannerPointer()) pointer.ActivateFixture(window);
                    if (!Until(() => GetForegroundWindow() == window, 1200))
                        throw new Exception("Could not foreground the dedicated test window.");
                    RunCase(window, pid, 1, 1, "Win32 selection (OS mouse click)", physical: true);
                    RunCase(window, pid, 2, 4, "WPF selection");
                    RunCase(window, pid, 2, 4, "WPF selection while moving the mouse", physical: true, move: true);
                    RunCase(window, pid, 6, 4, "WPF numeric selection with leading zero");
                    RunCase(window, pid, 3, 0, "Read-only Win32 field");
                    RunCase(window, pid, 4, 0, "Read-only WPF field");
                    RunCase(window, pid, 5, 0, "Focused button");
                    RunCase(window, pid, 2, 0, "Another field in the same window", true);
                    RunCase(window, pid, 1, 0, "Clipboard busy", false, true);
                    RunCase(window, pid, 1, 0, "Domain-bound strip only copies", false, false, true);
                    RunCase(window, pid, 7, 4, "WPF moves focus after fill: no Enter");
                    RunCase(window, pid, 8, 1, "Win32 moves focus after fill: no Enter");
                    RunCase(window, pid, 9, 2, "Win32 truncates the code: no Enter");
                    RunCase(window, pid, 10, 2, "Win32 changes code case: no Enter");
                    RunCase(window, pid, 11, 1, "Win32 complete field and exactly one Enter");
                    RunCase(window, pid, 12, 4, "WPF complete field and exactly one Enter");
                    RunCase(window, pid, 13, 4, "WPF leading zero and exactly one Enter");
                    RunCase(window, pid, 12, 4, "Fill with Enter switched off", enterEnabled: false);
                    ShortcutCases(window);
                    return 0;
                }
                catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
                finally
                {
                    if (window != IntPtr.Zero) PostMessage(window, 0x10, IntPtr.Zero, IntPtr.Zero);
                    if (!child.WaitForExit(1500)) child.Kill();
                }
            }
        }
    }
}
