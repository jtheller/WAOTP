using System;
using System.Diagnostics;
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
        private const int SelectField = 0x8041, FocusSibling = 0x8042, ReadResult = 0x8043, Ready = 0x8044, FieldReady = 0x8045;
        private const string Initial = "abXYcd", Sample = "0Q-314", Digits = "031402";
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(uint pid);
        [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();

        private static int FieldResult(string value, string expected) { return value == Initial ? 0 : value == expected ? 1 : 2; }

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
            string expected = "ab" + Sample + "cd";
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
                                expected = "ab" + (which == 6 ? Digits : Sample) + "cd";
                                native.Text = edit.Text = sibling.Text = Initial;
                                native.ReadOnly = which == 3; edit.IsReadOnly = which == 4;
                                if (which == 1 || which == 3) { host.Focus(); native.Focus(); native.Select(2, 2); }
                                else if (which == 5) button.Focus();
                                else { edit.Focus(); edit.Select(2, 2); }
                                selected = true;
                            });
                        }
                        else if (msg == Ready) { handled = true; return ready ? new IntPtr(1) : IntPtr.Zero; }
                        else if (msg == FieldReady)
                        {
                            handled = true;
                            bool focused = which == 1 || which == 3 ? native.Focused && native.SelectionStart == 2 && native.SelectionLength == 2 :
                                which == 5 ? button.IsKeyboardFocused : edit.IsKeyboardFocused && edit.SelectionStart == 2 && edit.SelectionLength == 2;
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

        private static void RunCase(IntPtr window, uint pid, int which, int expected, string name, bool switchField = false, bool failCopy = false, bool copyOnly = false, bool physical = false, bool move = false)
        {
            uint owner;
            if (GetWindowThreadProcessId(window, out owner) == 0 || owner != pid || GetForegroundWindow() != window)
                throw new InvalidOperationException("The dedicated fixture must have foreground focus: " + name);
            Message(window, SelectField, which);
            if (!Until(() => Message(window, FieldReady, which) == 1, 1200))
                throw new InvalidOperationException("The fixture did not focus the requested field: " + name);
            int writes = 0, bookmarks = 0; uint clipboard = GetClipboardSequenceNumber();
            IFillTarget candidate = null;
            string sample = which == 6 ? Digits : Sample;
            using (var pointer = new BannerPointer())
            using (var strip = new CopyStrip(sample, Forms.Screen.PrimaryScreen, 0, BannerPalette.SystemHighlight, data => {
                if (data.GetText() != sample || !data.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing"))
                    throw new InvalidOperationException("Incorrect copy payload.");
                writes++;
                if (move) pointer.Nudge();
                if (switchField) Message(window, FocusSibling);
                if (failCopy) throw new ExternalException("Simulated clipboard contention");
            }, () => {
                ++bookmarks;
                return candidate = GetForegroundWindow() == window ? FocusedInput.Bookmark() : null;
            }, copyOnly))
            {
                strip.Present(false);
                if ((expected != 0 || switchField) && !Until(() => candidate != null && candidate.IsReady, 950))
                    throw new Exception("The fixture field was not identified: " + name);
                var copy = strip.Controls[0].AccessibilityObject.GetChild(1);
                if (physical) pointer.Click(strip, window);
                else { copy.DoDefaultAction(); if (!failCopy) copy.DoDefaultAction(); }
                if (!Until(() => writes > 0, 2000)) throw new Exception("Copy did not complete: " + name);
                if (copy.Name != Strings.Get(failCopy ? Caption.ClipboardBusy : Caption.Copied) || (copyOnly ? bookmarks != 0 : bookmarks == 0))
                    throw new Exception("Unexpected copy feedback or focus bookmark: " + name);
                if (expected == 0) Until(() => Message(window, ReadResult) != 0, 350);
                else Until(() => Message(window, ReadResult) == expected, 1200);
                int result = Message(window, ReadResult);
                if (result != expected || writes != 1 || GetClipboardSequenceNumber() != clipboard)
                    throw new Exception(name + ": result " + result + ", expected " + expected + ", writes " + writes);
            }
            Console.WriteLine("Passed: " + name);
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
