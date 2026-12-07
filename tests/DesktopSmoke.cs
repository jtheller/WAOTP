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
using Windows.UI.ViewManagement;

namespace JTWorks.CodeStrip
{
    // Explicit integration check: local, silent, short-lived toasts from a unique
    // test sender. Never print notification contents or change the user's clipboard.
    internal static class DesktopSmoke
    {
        private sealed class SlowField : IFillTarget
        {
            internal readonly TaskCompletionSource<bool> Reply = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            internal bool Ready = true, Started, Cancelled;
            public bool IsReady { get { return Ready; } }
            public Task<bool> Insert(string value, bool pressEnter) { Started = true; return Reply.Task; }
            public void Dispose() { Cancelled = true; }
        }
        [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point screenPoint);
        [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr h, int id, uint modifiers, uint key);
        [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr wparam, IntPtr lparam);

        private static void PostToast(string sender, string tag, string payload)
        {
            var xml = new XmlDocument();
            xml.LoadXml(payload);
            ToastNotificationManager.CreateToastNotifier(sender).Show(new ToastNotification(xml) {
                Tag = tag, Group = "codestrip", SuppressPopup = true, ExpirationTime = DateTimeOffset.Now.AddSeconds(30)
            });
        }

        // Exercise actual hit testing and WinForms mouse messages without moving the user's mouse.
        private static void Click(CopyStrip strip, AccessibleObject area)
        {
            Rectangle box = area.Bounds;
            Point point = new Point(box.Left + box.Width / 2, box.Top + box.Height / 2);
            var target = Control.FromHandle(WindowFromPoint(point));
            if (target == null || (target != strip && !strip.Contains(target)))
                throw new InvalidOperationException("The test strip is not under the test point.");
            Point local = target.PointToClient(point);
            var coord = new IntPtr((local.Y << 16) | (local.X & 0xffff));
            IntPtr hwnd = target.Handle;
            SendMessage(hwnd, 0x0201, new IntPtr(1), coord); // WM_LBUTTONDOWN
            SendMessage(hwnd, 0x0202, IntPtr.Zero, coord);    // WM_LBUTTONUP
        }

        private static BannerSurface Content(CopyStrip strip)
        {
            return strip.Controls.OfType<BannerSurface>().Single();
        }

        private static void CheckPaint(CopyStrip strip, Color background, Color foreground)
        {
            var surface = Content(strip);
            using (var bitmap = new Bitmap(surface.Width, surface.Height))
            {
                surface.DrawToBitmap(bitmap, surface.ClientRectangle);
                if (bitmap.GetPixel(4, bitmap.Height - 4).ToArgb() != background.ToArgb() ||
                    strip.BackColor.ToArgb() != background.ToArgb() || surface.ForeColor.ToArgb() != foreground.ToArgb())
                    throw new InvalidOperationException("The visible banner has a stale background or ink colour.");
            }
        }

        // The HWND is the stationary viewport. MotionProbe observes the actual
        // displayed pixels; moving or resizing the HWND itself is a regression.
        private static async Task Arrive(CopyStrip strip)
        {
            var work = Screen.FromControl(strip).WorkingArea;
            Rectangle start = strip.Bounds;
            bool changed = false;
            EventHandler moved = delegate { changed = true; };
            strip.LocationChanged += moved; strip.SizeChanged += moved;
            var clock = Stopwatch.StartNew();
            try
            {
                while (!strip.IsAtRest && clock.ElapsedMilliseconds < 2000) await Task.Delay(15);
                if (!strip.IsAtRest || changed || !work.Contains(start) || start.Right != work.Right)
                    throw new InvalidOperationException("The resting banner must be flush with the right edge of a stationary monitor viewport.");
            }
            finally { strip.LocationChanged -= moved; strip.SizeChanged -= moved; }
        }

        private static async Task Depart(CopyStrip strip, Action trigger, int earliestMs, int deadlineMs)
        {
            var closed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            bool changed = false;
            strip.LocationChanged += delegate { changed = true; };
            strip.SizeChanged += delegate { changed = true; };
            strip.FormClosed += delegate { closed.TrySetResult(true); };
            var clock = Stopwatch.StartNew();
            if (trigger != null) trigger();
            if (await Task.WhenAny(closed.Task, Task.Delay(deadlineMs)) != closed.Task)
                throw new TimeoutException("Strip did not dismiss in time.");
            if (!strip.IsDisposed || clock.ElapsedMilliseconds < earliestMs || changed)
                throw new InvalidOperationException("Dismissal moved the viewport or ended too early.");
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
            string code = "0" + new String(Guid.NewGuid().ToByteArray().Take(5).Select(b => (char)('0' + b % 10)).ToArray());
            string paymentCode = "1" + code.Substring(1);
            string semanticCode = "2" + code.Substring(1);
            string smsCode = "3" + code.Substring(1);
            string roleCode = "4" + code.Substring(1);
            string key = @"Software\Classes\AppUserModelId\" + id;
            int result = 1;
            using (var accent = new WindowsAccent(null))
            using (var dispatcher = new Control())
            using (var context = new ApplicationContext())
            {
                dispatcher.CreateControl();
                dispatcher.BeginInvoke((Action)(async delegate {
                    var seen = new TaskCompletionSource<CopyStrip>(TaskCreationOptions.RunContinuationsAsynchronously);
                    var payment = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    var semantic = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    var sms = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    var roles = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    int writes = 0;
                    bool payloadOk = false;
                    BannerPalette? simulated = null;
                    SlowField slow = null;
                    var strips = new StripStack(() => simulated ?? accent.Read(), data => {
                        writes++;
                        payloadOk = data == code;
                    }, () => slow = new SlowField());
                    using (var monitor = new ListenerLifetime(dispatcher, (value, copyOnly) => {
                        if (value == paymentCode) { payment.TrySetResult(true); return; }
                        if (value == semanticCode) { semantic.TrySetResult(true); return; }
                        if (value == smsCode) { sms.TrySetResult(true); return; }
                        if (value == roleCode) { roles.TrySetResult(true); return; }
                        if (value != code || seen.Task.IsCompleted) return;
                        if (Application.OpenForms.Count != 0) throw new InvalidOperationException("Unexpected main window.");
                        strips.Show(value, copyOnly);
                        seen.TrySetResult(Application.OpenForms.OfType<CopyStrip>().Single());
                    }, ex => { if (ex != null) { seen.TrySetException(ex); payment.TrySetException(ex); semantic.TrySetException(ex); sms.TrySetException(ex); } }))
                    {
                        try
                        {
                            using (var sender = Registry.CurrentUser.CreateSubKey(key))
                                sender.SetValue("DisplayName", "WAOTP local test");
                            await monitor.StartAsync();
                            PostToast(id, "context", "<toast><visual><binding template='ToastGeneric'><text>WAOTP local test</text>" +
                                "<text>Riferimento della spedizione: 810492. Per accedere al tuo profilo, inserisci " + semanticCode +
                                ".</text></binding></visual><audio silent='true'/></toast>");
                            if (await Task.WhenAny(semantic.Task, Task.Delay(12000)) != semantic.Task)
                                throw new TimeoutException("The Italian sign-in instruction did not produce the right number.");
                            await semantic.Task;
                            PostToast(id, "payment", "<toast><visual><binding template='ToastGeneric'><text>WAOTP test | One-time password for a purchase</text>" +
                                "<text>Purchase: vexiqjazz. Amount: 8,400 JPY.</text><text>Purchase authorization password: " + paymentCode +
                                "</text></binding></visual><audio silent='true'/></toast>");
                            if (await Task.WhenAny(payment.Task, Task.Delay(12000)) != payment.Task)
                                throw new TimeoutException("The purchase notification did not produce its authorization code.");
                            await payment.Task;
                            PostToast(id, "account", "<toast><visual><binding template='ToastGeneric'><text>+12025550147</text>" +
                                "<text>Your Apple Account code is: " + smsCode + ". Do not share it with anyone.</text>" +
                                "<text placement='attribution'>Phone Link format test</text></binding></visual>" +
                                "<actions><input id='reply' type='text' placeHolderContent='Reply'/>" +
                                "<action content='Reply' arguments='reply' hint-inputId='reply'/></actions><audio silent='true'/></toast>");
                            if (await Task.WhenAny(sms.Task, Task.Delay(12000)) != sms.Task)
                                throw new TimeoutException("The account SMS did not produce its code.");
                            await sms.Task;
                            PostToast(id, "mail-roles", "<toast><visual><binding template='ToastGeneric'><text>WAOTP local test</text>" +
                                "<text>Reference ID: 731584</text><text>An update about your order " + roleCode +
                                " Enter it on the sign-in screen to confirm that it was you.</text>" +
                                "</binding></visual><audio silent='true'/></toast>");
                            if (await Task.WhenAny(roles.Task, Task.Delay(12000)) != roles.Task)
                                throw new TimeoutException("The flattened preview with a separate reference did not deliver its credential.");
                            await roles.Task;
                            PostToast(id, "verify-mail", "<toast><visual><binding template='ToastGeneric'><text>WAOTP test mail</text>" +
                                "<text>Verify your account</text><text>" + code + "\nis your verification code. This code expires in 5 minutes.</text>" +
                                "</binding></visual><audio silent='true'/></toast>");
                            if (await Task.WhenAny(seen.Task, Task.Delay(12000)) != seen.Task)
                                throw new TimeoutException("The account verification email did not produce its code strip.");
                            var strip = await seen.Task;
                            await Arrive(strip);
                            var originalHandle = strip.Handle;
                            var originalBounds = strip.Bounds;
                            Color system = SystemColors.Highlight;
                            if (!SystemInformation.HighContrast)
                            {
                                var c = new UISettings().GetColorValue(UIColorType.Accent);
                                system = Color.FromArgb(c.R, c.G, c.B);
                            }
                            CheckPaint(strip, system, accent.Read().Foreground);
                            // Exercise live changes on this toast without modifying desktop preferences.
                            simulated = BannerPalette.FromAccent(Color.LemonChiffon);
                            strips.RefreshColors(); CheckPaint(strip, Color.LemonChiffon, Color.Black);
                            simulated = BannerPalette.FromAccent(Color.MidnightBlue);
                            strips.RefreshColors(); CheckPaint(strip, Color.MidnightBlue, Color.White);
                            simulated = BannerPalette.SystemHighlight;
                            strips.RefreshColors(); CheckPaint(strip, SystemColors.Highlight, SystemColors.HighlightText);
                            simulated = null;
                            strips.RefreshColors(); CheckPaint(strip, system, accent.Read().Foreground);
                            if (strip.Handle != originalHandle || strip.Bounds != originalBounds || !strip.IsAtRest)
                                throw new InvalidOperationException("Recolouring recreated, moved or replayed the banner.");
                            var work = Screen.FromControl(strip).WorkingArea;
                            var surface = Content(strip);
                            var parts = surface.AccessibilityObject;
                            var first = parts.GetChild(0);
                            var hint = parts.GetChild(1);
                            if (!strip.TopMost || strip.ShowInTaskbar) throw new InvalidOperationException("Incorrect strip window style.");
                            if (work.Right - strip.Right >= strip.Width / 4 || strip.Top - work.Top >= strip.Height)
                                throw new InvalidOperationException("Unexpected strip position: " + strip.Bounds + ", work area " + work);
                            if (first.Bounds.Bottom > hint.Bounds.Top || surface.HintFont.Size >= surface.CodeFont.Size)
                                throw new InvalidOperationException("The code and copy hint overlap or have incorrect font sizes.");
                            if (first.Name != code || hint.Name != (hint.KeyboardShortcut == "F11" ? "点击或按 F11 复制或自动填入" : "点击复制或自动填入") || parts.GetChild(2).Name != "关闭")
                                throw new InvalidOperationException("Unexpected code, hint or dismiss text on the synthetic strip.");
                            if (GetForegroundWindow() == strip.Handle || writes != 0)
                                throw new InvalidOperationException("The untouched strip took focus or copied.");
                            await Depart(strip, delegate {
                                Click(strip, parts.GetChild(2));
                                if (!strip.IsDisposed) Click(strip, hint); // A second click during departure must not copy.
                            }, 0, 2000);
                            if (writes != 0) throw new InvalidOperationException("Dismiss wrote to the clipboard.");

                            strips.Show(code);
                            strip = Application.OpenForms.OfType<CopyStrip>().Single();
                            await Arrive(strip);
                            parts = Content(strip).AccessibilityObject;
                            hint = parts.GetChild(1);
                            Strings.Use(Language.English);
                            strips.RefreshLanguage();
                            if (hint.Name != (hint.KeyboardShortcut == "F11" ? "Click or F11 to copy or autofill" : "Click to copy or autofill") || parts.GetChild(2).Name != "Dismiss")
                                throw new InvalidOperationException("Language switch did not reach the visible strip.");
                            await Depart(strip, delegate {
                                uint clipboard = GetClipboardSequenceNumber();
                                Click(strip, hint);
                                if (writes != 1 || !payloadOk || hint.Name != "Copied" || slow.Started ||
                                    GetForegroundWindow() == strip.Handle || GetClipboardSequenceNumber() != clipboard)
                                    throw new InvalidOperationException("Unexpected copy result or focus.");
                            }, 800, 2500);
                            if (!slow.Started || !slow.Cancelled) throw new InvalidOperationException("The banner waited for the stalled field.");
                            slow.Reply.SetException(new InvalidOperationException("Simulated late provider failure"));
                            await Task.Yield();

                            // An instant click still copies when the field hasn't
                            // been identified. Becoming ready afterwards can't send.
                            var late = new SlowField { Ready = false }; int quickCopies = 0;
                            using (var quick = new CopyStrip(code, Screen.PrimaryScreen, 0, BannerPalette.SystemHighlight,
                                data => quickCopies++, () => late))
                            {
                                quick.Present(false);
                                var quickHint = Content(quick).AccessibilityObject.GetChild(1);
                                quickHint.DoDefaultAction();
                                if (quickCopies != 1 || quickHint.Name != "Copied" || !late.Cancelled)
                                    throw new InvalidOperationException("An unready field blocked the copy.");
                                late.Ready = true;
                                await Task.Yield();
                                if (late.Started) throw new InvalidOperationException("A late field received input.");
                            }
                            strips.Show(code);
                            strip = Application.OpenForms.OfType<CopyStrip>().Single();
                            await Arrive(strip);
                            bool hadShortcut = Content(strip).AccessibilityObject.GetChild(1).KeyboardShortcut == "F11";
                            await Depart(strip, null, 14500, 18000); // The production 15-second timeout.
                            if (writes != 1) throw new InvalidOperationException("Timeout wrote to the clipboard.");
                            if (hadShortcut && !(RegisterHotKey(dispatcher.Handle, 1, 0x4000, (uint)Keys.F11) && UnregisterHotKey(dispatcher.Handle, 1)))
                                throw new InvalidOperationException("Timeout retained F11.");
                            result = 0;
                            Console.WriteLine("Real Windows notifications: verification email produced the correct strip; Italian sign-in, account SMS and purchase password also passed. Accent, copy, dismissal, focus and timeout checks passed.");
                        }
                        catch (Exception ex) { Console.Error.WriteLine(ex.GetType().Name + ": " + ex.Message); }
                        finally
                        {
                            strips.Clear();
                            try { ToastNotificationManager.History.RemoveGroup("codestrip", id); }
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
