using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;

namespace JTWorks.CodeStrip
{
    // Run with a new Edge profile, a local fixture and a fake clipboard writer.
    // Only the window of the launched process with the random fixture title is used.
    internal static class BrowserInputSmoke
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr h, StringBuilder s, int size);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int pid);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h, uint message, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();

        private static string State(IntPtr window, int pid, string prefix)
        {
            uint owner;
            if (window == IntPtr.Zero || GetWindowThreadProcessId(window, out owner) == 0 || owner != pid) return "";
            var title = new StringBuilder(180);
            GetWindowText(window, title, title.Capacity);
            var s = title.ToString();
            return s.StartsWith(prefix, StringComparison.Ordinal) ? s.Substring(prefix.Length).Split(' ')[0] : "";
        }

        private static bool Until(Func<bool> check, int ms)
        {
            var timer = Stopwatch.StartNew();
            do { Application.DoEvents(); if (check()) return true; Thread.Sleep(10); } while (timer.ElapsedMilliseconds < ms);
            return check();
        }

        [STAThread]
        public static int Main(string[] args)
        {
            if (args.Length != 3) return 2;
            string profile = args[2], id = Guid.NewGuid().ToString("N"), prefix = "WAOTP-field-" + id + ":";
            if (!Directory.Exists(profile) || Directory.GetFileSystemEntries(profile).Length != 0)
                throw new IOException("The browser smoke test needs an empty, disposable profile directory.");
            string url = new Uri(Path.GetFullPath(args[1])).AbsoluteUri + "#" + id;
            Application.EnableVisualStyles();
            uint clipboard = GetClipboardSequenceNumber();
            using (var browser = Process.Start(new ProcessStartInfo(args[0], "--no-first-run --no-default-browser-check --disable-sync --window-position=90,90 --window-size=780,540 " +
                "--disable-background-mode --disable-background-networking --disable-extensions --user-data-dir=\"" + profile + "\" --app=\"" + url + "\"") {
                UseShellExecute = false }))
            {
                IntPtr window = IntPtr.Zero;
                try
                {
                    AllowSetForegroundWindow(browser.Id);
                    if (!Until(() => { browser.Refresh(); var h = browser.MainWindowHandle;
                        if (State(h, browser.Id, prefix) != "text:ready") return false;
                        window = h; return true; }, 16000)) throw new Exception("The isolated Edge fixture did not open.");
                    SetForegroundWindow(window);
                    // A background build cannot always activate a newly launched
                    // browser. Give the test process foreground rights through its
                    // own fixture first, then hand them to the verified local page.
                    if (BannerPointer.GetForegroundWindow() != window)
                    using (var launcher = new Form { Text = "WAOTP browser test", Width = 210, Height = 85,
                        StartPosition = FormStartPosition.CenterScreen, ShowInTaskbar = false, TopMost = true })
                    using (var pointer = new BannerPointer())
                    {
                        launcher.Show(); Application.DoEvents();
                        pointer.ActivateFixture(launcher.Handle);
                        if (BannerPointer.GetForegroundWindow() == launcher.Handle) SetForegroundWindow(window);
                    }
                    using (var pointer = new BannerPointer()) pointer.ActivateFixture(window);
                    if (!Until(() => BannerPointer.GetForegroundWindow() == window, 1500)) throw new Exception("Edge fixture did not take focus.");
                    int failures = 0;
                    foreach (var kind in new[] { "text", "number", "slots", "keypad", "iframe", "switch", "number-alpha", "readonly", "readonly-number", "button", "reject", "partial", "advance", "unchanged", "off", "draft" })
                    {
                        if (kind != "text")
                        {
                            if (BannerPointer.GetForegroundWindow() != window || State(window, browser.Id, prefix).Length == 0)
                                throw new Exception("Lost the Edge fixture.");
                            SendKeys.SendWait("{F8}"); // local page advances to the next field
                        }
                        if (!Until(() => State(window, browser.Id, prefix) == kind + ":ready", 2000)) throw new Exception("Could not prepare " + kind);
                        int writes = 0;
                        IFillTarget candidate = null;
                        string sample = kind == "number-alpha" ? "0Q-314" : "031402";
                        using (var pointer = new BannerPointer())
                        using (var stack = new StripStack(() => BannerPalette.SystemHighlight,
                            data => { if (data != sample) throw new Exception("Wrong test copy payload."); ++writes;
                                if (kind == "iframe") pointer.Nudge();
                                if (kind == "switch" && BannerPointer.GetForegroundWindow() == window &&
                                    State(window, browser.Id, prefix) == "switch:ready") {
                                    SendKeys.SendWait("{F7}");
                                    if (!Until(() => State(window, browser.Id, prefix) == "switch:switched", 300)) throw new Exception("DOM focus did not switch.");
                                } }, () => {
                                if (BannerPointer.GetForegroundWindow() != window) return null;
                                return candidate = FocusedInput.Bookmark(); }))
                        {
                            stack.EnterAfterFill = kind != "off";
                            stack.Show(sample);
                            var strip = Application.OpenForms.OfType<CopyStrip>().Single();
                            if (!Until(() => strip.IsAtRest, 1200)) throw new Exception("Browser test banner did not arrive.");
                            if (kind != "button" && !kind.StartsWith("readonly", StringComparison.Ordinal)
                                && !Until(() => candidate != null && candidate.IsReady, 950))
                                throw new Exception("The browser field was not identified: " + kind);
                            if (kind == "slots")
                            {
                                if (strip.Controls[0].AccessibilityObject.GetChild(1).KeyboardShortcut != "F11")
                                    throw new Exception("F11 is unavailable in the Edge fixture.");
                                BannerPointer.F11(window);
                            }
                            else pointer.Click(strip, window);
                            if (!Until(() => writes != 0, 3000)) throw new Exception("No copy for " + kind);
                            var hint = strip.Controls[0].AccessibilityObject.GetChild(1);
                            bool acknowledged = hint.Name == Strings.Get(Caption.Copied);
                            string expected = kind + (kind == "switch" ? ":switched" : kind == "partial" ? ":changed" :
                                kind == "advance" ? ":advanced" : kind == "off" || kind == "draft" ? ":filled" :
                                kind == "text" || kind == "number" || kind == "slots" || kind == "keypad" || kind == "iframe" ? ":pass" : ":ready");
                            if (!Until(() => strip.IsDisposed, 2200))
                                throw new Exception("Copy feedback did not dismiss on its own: " + kind);
                            var state = State(window, browser.Id, prefix);
                            bool ok = writes == 1 && acknowledged && state == expected &&
                                BannerPointer.GetForegroundWindow() == window && GetClipboardSequenceNumber() == clipboard;
                            Console.WriteLine((ok ? "Passed" : "FAILED") + ": Edge " + kind + (kind == "slots" ? " via F11" : "") + " (" + state + ")");
                            if (!ok)
                            {
                                ++failures;
                                if (BannerPointer.GetForegroundWindow() == window)
                                {
                                    var el = AutomationElement.FocusedElement;
                                    if (el != null && el.Current.ProcessId == browser.Id) {
                                        object pat;
                                        Console.WriteLine("  Role: " + el.Current.ControlType.ProgrammaticName +
                                            ", Value read-only: " + (el.TryGetCurrentPattern(ValuePattern.Pattern, out pat) ? ((ValuePattern)pat).Current.IsReadOnly.ToString() : "-") +
                                            ", RangeValue read-only: " + (el.TryGetCurrentPattern(RangeValuePattern.Pattern, out pat) ? ((RangeValuePattern)pat).Current.IsReadOnly.ToString() : "-"));
                                    }
                                }
                            }
                        }
                    }
                    return failures == 0 ? 0 : 1;
                }
                catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
                finally
                {
                    if (State(window, browser.Id, prefix) != "") PostMessage(window, 0x10, IntPtr.Zero, IntPtr.Zero);
                    if (!browser.WaitForExit(3500)) browser.Kill(); // our newly launched profile only
                }
            }
        }
    }
}
