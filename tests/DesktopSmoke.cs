using System;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace JTWorks.CodeStrip
{
    // Explicit integration check: one local, silent, short-lived toast from a unique
    // test sender. Never print notification contents or change the user's clipboard.
    internal static class DesktopSmoke
    {
        [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point screenPoint);
        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr wparam, IntPtr lparam);

        // Exercise actual hit testing and WinForms mouse messages without moving the user's mouse.
        private static void Click(CopyStrip strip, Control area)
        {
            Point point = area.PointToScreen(new Point(area.Width / 2, area.Height / 2));
            var target = Control.FromHandle(WindowFromPoint(point));
            if (target == null || (target != strip && !strip.Contains(target)))
                throw new InvalidOperationException("The test strip is not under the test point.");
            Point local = target.PointToClient(point);
            var coord = new IntPtr((local.Y << 16) | (local.X & 0xffff));
            IntPtr hwnd = target.Handle;
            SendMessage(hwnd, 0x0201, new IntPtr(1), coord); // WM_LBUTTONDOWN
            SendMessage(hwnd, 0x0202, IntPtr.Zero, coord);    // WM_LBUTTONUP
        }

        // Observe the actual window bounds, including the part clipped at the monitor edge.
        private static async Task Arrive(CopyStrip strip)
        {
            var work = Screen.FromControl(strip).WorkingArea;
            bool animated = !strip.IsAtRest, valid = work.Contains(strip.Bounds);
            Rectangle start = strip.Bounds, bad = valid ? Rectangle.Empty : strip.Bounds;
            int last = strip.Left, moves = 0;
            EventHandler moved = delegate {
                if (strip.Left > last || !work.Contains(strip.Bounds)) { valid = false; bad = strip.Bounds; }
                if (strip.Left < last) moves++;
                last = strip.Left;
            };
            strip.LocationChanged += moved;
            var clock = Stopwatch.StartNew();
            try
            {
                while (!strip.IsAtRest && clock.ElapsedMilliseconds < 2000) await Task.Delay(15);
                if (!strip.IsAtRest || !valid || (animated && moves < 2))
                    throw new InvalidOperationException(String.Format("Entrance: start={0}, end={1}, invalid={2}, work={3}, moves={4}, settled={5}.",
                        start, strip.Bounds, bad, work, moves, strip.IsAtRest));
            }
            finally { strip.LocationChanged -= moved; }
        }

        private static async Task Depart(CopyStrip strip, Action trigger, int earliestMs, int deadlineMs)
        {
            var closed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var work = Screen.FromControl(strip).WorkingArea;
            bool animated = CopyStrip.MotionEnabled, valid = true;
            int last = strip.Left, moves = 0;
            strip.LocationChanged += delegate {
                valid &= strip.Left >= last && work.Contains(strip.Bounds);
                if (strip.Left > last) moves++;
                last = strip.Left;
            };
            strip.FormClosed += delegate { closed.TrySetResult(true); };
            var clock = Stopwatch.StartNew();
            if (trigger != null) trigger();
            if (await Task.WhenAny(closed.Task, Task.Delay(deadlineMs)) != closed.Task)
                throw new TimeoutException("Strip did not dismiss in time.");
            if (!strip.IsDisposed || clock.ElapsedMilliseconds < earliestMs || !valid || (animated && moves < 2))
                throw new InvalidOperationException("Strip did not slide out to the right on dismissal.");
        }

        [STAThread]
        public static int Main()
        {
            Application.EnableVisualStyles();
            Strings.Use(Language.Chinese);
            if (UserNotificationListener.Current.GetAccessStatus() != UserNotificationListenerAccessStatus.Allowed)
            {
                Console.Error.WriteLine("Notification access is not already allowed in this desktop session.");
                return 2;
            }
            string id = "JTWorks.CodeStrip.Test." + Guid.NewGuid().ToString("N");
            string code = "Q0" + Guid.NewGuid().ToString("N").Substring(0, 5).ToUpperInvariant();
            string key = @"Software\Classes\AppUserModelId\" + id;
            int result = 1;
            using (var dispatcher = new Control())
            using (var context = new ApplicationContext())
            {
                dispatcher.CreateControl();
                dispatcher.BeginInvoke((Action)(async delegate {
                    var seen = new TaskCompletionSource<CopyStrip>(TaskCreationOptions.RunContinuationsAsynchronously);
                    int writes = 0;
                    bool payloadOk = false;
                    var strips = new StripStack(data => {
                        writes++;
                        payloadOk = data.GetText() == code && data.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing");
                    });
                    using (var monitor = new NotificationMonitor(dispatcher, value => {
                        if (value != code || seen.Task.IsCompleted) return;
                        if (Application.OpenForms.Count != 0) throw new InvalidOperationException("Unexpected main window.");
                        strips.Show(value);
                        seen.TrySetResult(Application.OpenForms.OfType<CopyStrip>().Single());
                    }, ex => seen.TrySetException(ex)))
                    {
                        try
                        {
                            using (var sender = Registry.CurrentUser.CreateSubKey(key))
                                sender.SetValue("DisplayName", "WAOTP local test");
                            await monitor.StartAsync();
                            var xml = new XmlDocument();
                            xml.LoadXml("<toast><visual><binding template='ToastGeneric'><text>WAOTP test</text>" +
                                "<text>订单 765432，验证码：" + code + "。</text></binding></visual><audio silent='true'/></toast>");
                            var toast = new ToastNotification(xml) { Tag = "test", Group = "codestrip", SuppressPopup = true,
                                ExpirationTime = DateTimeOffset.Now.AddSeconds(30) };
                            ToastNotificationManager.CreateToastNotifier(id).Show(toast);
                            if (await Task.WhenAny(seen.Task, Task.Delay(12000)) != seen.Task)
                                throw new TimeoutException("The synthetic toast did not reach the listener.");
                            var strip = await seen.Task;
                            await Arrive(strip);
                            var work = Screen.FromControl(strip).WorkingArea;
                            var first = strip.Controls.OfType<Label>().Single(label => label.Text == code);
                            var hint = strip.Controls.OfType<Label>().Single(label => label.Text == "点击复制");
                            if (!strip.TopMost || strip.ShowInTaskbar || work.Right - strip.Right >= strip.Width / 4 ||
                                strip.Top - work.Top >= strip.Height || first.Bottom > hint.Top || hint.Font.Size >= first.Font.Size ||
                                GetForegroundWindow() == strip.Handle || writes != 0) throw new InvalidOperationException("Unexpected strip layout or focus.");
                            await Depart(strip, delegate {
                                Click(strip, strip.Controls.Cast<Control>().Single(c => c.AccessibleName == "关闭"));
                                if (!strip.IsDisposed) Click(strip, hint); // A second click during departure must not copy.
                            }, 0, 2000);
                            if (writes != 0) throw new InvalidOperationException("Dismiss wrote to the clipboard.");

                            strips.Show(code);
                            strip = Application.OpenForms.OfType<CopyStrip>().Single();
                            await Arrive(strip);
                            hint = strip.Controls.OfType<Label>().Single(label => label.Text == "点击复制");
                            Strings.Use(Language.English);
                            strips.RefreshLanguage();
                            if (hint.Text != "Click to copy" || strip.Controls.OfType<Button>().Single().AccessibleName != "Dismiss")
                                throw new InvalidOperationException("Language switch did not reach the visible strip.");
                            await Depart(strip, delegate {
                                uint clipboard = GetClipboardSequenceNumber();
                                Click(strip, hint);
                                if (writes != 1 || !payloadOk || hint.Text != "Copied" ||
                                    GetForegroundWindow() == strip.Handle || GetClipboardSequenceNumber() != clipboard)
                                    throw new InvalidOperationException("Unexpected copy result or focus.");
                            }, 800, 2500);

                            strips.Show(code);
                            strip = Application.OpenForms.OfType<CopyStrip>().Single();
                            await Arrive(strip);
                            await Depart(strip, null, 14500, 18000); // The production 15-second timeout.
                            if (writes != 1) throw new InvalidOperationException("Timeout wrote to the clipboard.");
                            result = 0;
                            Console.WriteLine("Real toast: bilingual strip, entrance, manual dismissal, copy feedback and 15-second timeout verified. No focus theft or clipboard changes.");
                        }
                        catch (Exception ex) { Console.Error.WriteLine(ex.GetType().Name + ": " + ex.Message); }
                        finally
                        {
                            strips.Clear();
                            try { ToastNotificationManager.History.Remove("test", "codestrip", id); }
                            catch (Exception ex) { Console.Error.WriteLine("Test toast cleanup: 0x" + ex.HResult.ToString("X8")); }
                            Registry.CurrentUser.DeleteSubKey(key, false);
                            Registry.CurrentUser.DeleteSubKey(@"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings\" + id, false);
                            context.ExitThread();
                        }
                    }
                }));
                Application.Run(context);
            }
            return result;
        }
    }
}
