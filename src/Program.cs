using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("WAOTP")]
[assembly: System.Reflection.AssemblyProduct("WAOTP")]
[assembly: System.Reflection.AssemblyCompany("JT Works")]
[assembly: System.Reflection.AssemblyDescription("Click to copy verification codes from Windows notifications.")]
[assembly: System.Reflection.AssemblyVersion("1.6.1.0")]

namespace JTWorks.CodeStrip
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            if (args.Length == 1 && args[0] == "--initialize-installed-startup")
            {
                var installed = LoginStartup.Open(Registry.CurrentUser, Application.ExecutablePath, false);
                Environment.ExitCode = installed != null && installed.Initialize() ? 0 : 1;
                return;
            }
            bool first;
            using (var mutex = new Mutex(true, @"Local\JTWorks.CodeStrip.1", out first))
            {
                if (!first) return;
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Strings.Use(Preferences.DisplayLanguage);
                using (var context = new TrayContext()) Application.Run(context);
            }
        }
    }

    internal sealed class TrayContext : ApplicationContext
    {
        private readonly StripStack strips;
        private readonly WindowsAccent accent;
        private readonly ContextMenuStrip menu = new ContextMenuStrip { ShowImageMargin = false, ShowCheckMargin = true };
        private readonly ToolStripMenuItem notice = new ToolStripMenuItem { Enabled = false, Visible = false };
        private readonly ToolStripMenuItem toggle = new ToolStripMenuItem();
        private readonly ToolStripMenuItem preview = new ToolStripMenuItem();
        private readonly ToolStripMenuItem settings = new ToolStripMenuItem();
        private readonly ToolStripMenuItem startupItem = new ToolStripMenuItem();
        private readonly LoginStartup startup;
        private readonly ToolStripMenuItem language = new ToolStripMenuItem("语言 / Language");
        private readonly ToolStripMenuItem quit = new ToolStripMenuItem();
        private readonly NotifyIcon tray;
        private readonly SetupWindow setupWindow;
        private readonly TrayUpdates updates;
        private Caption status = Caption.Idle;
        private Caption? message;
        private int lastError;
        private Icon icon;
        private bool blackInk;
        // Invisible WinForms dispatcher for WinRT callbacks; no Form or taskbar window.
        private readonly Control dispatcher = new Control();
        private NotificationMonitor monitor;
        private bool disposed;
        private int appearanceQueued;

        internal TrayContext()
        {
            dispatcher.CreateControl();
            accent = new WindowsAccent(QueueAppearanceRefresh);
            strips = new StripStack(accent.Read);
            tray = new NotifyIcon { ContextMenuStrip = menu };
            var target = new OtaInstall(Application.ExecutablePath);
            startup = LoginStartup.Open(Registry.CurrentUser, target.Exe, target.Mode == "portable" || target.Mode == "bundle");
            if (startup != null) startup.Initialize();
            updates = new TrayUpdates(target, () => !strips.HasActive && !menu.Visible && status != Caption.Starting,
                text => tray.ShowBalloonTip(3000, "WAOTP", text, ToolTipIcon.Info));
            menu.Items.AddRange(new ToolStripItem[] { notice, toggle, preview, settings, startupItem, language, updates.Menu, new ToolStripSeparator(), quit });
            menu.Opening += delegate { RefreshStartup(); };
            startupItem.Click += delegate { ToggleStartup(); };
            toggle.Click += delegate {
                if (monitor == null) StartListening();
                else StopListening(Caption.Paused, null);
            };
            preview.Click += delegate { ShowCode("008214"); };
            settings.Click += delegate {
                try { Process.Start(new ProcessStartInfo("ms-settings:privacy-notifications") { UseShellExecute = true }); }
                catch (System.ComponentModel.Win32Exception) { message = Caption.SettingsHelp; RefreshText(); }
            };
            quit.Click += delegate { ExitThread(); };
            AddLanguage(Language.System, "跟随系统 / System default");
            AddLanguage(Language.Chinese, "简体中文");
            AddLanguage(Language.English, "English");

            setupWindow = new SetupWindow(ExitThread, updates.AcceptInstaller);
            SystemEvents.UserPreferenceChanged += AppearanceChanged;
            SystemEvents.DisplaySettingsChanged += AppearanceChanged;
            RefreshIcon();
            tray.Visible = true;

            var version = Environment.OSVersion.Version;
            if (version.Major < 10 || version.Build < 14393)
            {
                toggle.Enabled = settings.Enabled = false;
                message = Caption.Unsupported;
            }
            else if (Preferences.Listening) dispatcher.BeginInvoke((Action)StartListening);
            RefreshText();
        }

        private void AddLanguage(Language choice, string title)
        {
            var item = new ToolStripMenuItem(title) { Tag = choice };
            item.Click += delegate {
                Preferences.DisplayLanguage = choice;
                Strings.Use(choice);
                RefreshText();
            };
            language.DropDownItems.Add(item);
        }

        private void ShowCode(string code)
        {
            if (!disposed && !updates.HandedOff) strips.Show(code);
        }

        private void RefreshStartup()
        {
            StartupState state = startup == null ? StartupState.Unavailable : startup.Read();
            startupItem.Checked = state == StartupState.On;
            startupItem.Enabled = state == StartupState.On || state == StartupState.Off || state == StartupState.DisabledByWindows;
            startupItem.Text = Strings.Get(state == StartupState.DisabledByWindows ? Caption.StartupWindows :
                state == StartupState.OtherEntry ? Caption.StartupOther : state == StartupState.Unavailable ? Caption.StartupUnavailable : Caption.Startup);
        }

        private void ToggleStartup()
        {
            if (startup == null) return;
            var state = startup.Read();
            if (state == StartupState.On || state == StartupState.Off)
            {
                if (!startup.SetEnabled(state == StartupState.Off))
                    tray.ShowBalloonTip(3000, "WAOTP", Strings.Get(Caption.StartupFailed), ToolTipIcon.Warning);
                state = startup.Read();
            }
            if (state == StartupState.DisabledByWindows)
            {
                // Windows owns this switch. Older Windows 10 versions expose it in Task Manager.
                try { Process.Start(new ProcessStartInfo(Environment.OSVersion.Version.Build >= 17134 ?
                    "ms-settings:startupapps" : System.IO.Path.Combine(Environment.SystemDirectory, "Taskmgr.exe")) { UseShellExecute = true }); }
                catch (System.ComponentModel.Win32Exception) { tray.ShowBalloonTip(3000, "WAOTP", Strings.Get(Caption.StartupWindowsHelp), ToolTipIcon.Info); }
            }
            RefreshStartup();
        }

        private void RefreshText()
        {
            tray.Text = "WAOTP · " + Strings.Get(status);
            toggle.Text = Strings.Get(status == Caption.Listening ? Caption.Pause : status == Caption.Starting ? Caption.Starting : Caption.Enable);
            preview.Text = Strings.Get(Caption.Preview);
            settings.Text = Strings.Get(Caption.Settings);
            RefreshStartup();
            quit.Text = Strings.Get(Caption.Exit);
            notice.Text = message.HasValue ? String.Format(Strings.Get(message.Value), lastError) : "";
            notice.Visible = message.HasValue;
            foreach (ToolStripMenuItem item in language.DropDownItems) item.Checked = (Language)item.Tag == Strings.Choice;
            strips.RefreshLanguage();
            updates.RefreshText();
        }

        private void AppearanceChanged(object sender, EventArgs e)
        { QueueAppearanceRefresh(); }

        private void QueueAppearanceRefresh()
        {
            // Windows can notify both WinRT and SystemEvents for one change.
            if (Interlocked.Exchange(ref appearanceQueued, 1) != 0) return;
            try
            {
                dispatcher.BeginInvoke((Action)delegate {
                    Interlocked.Exchange(ref appearanceQueued, 0);
                    if (disposed) return;
                    RefreshIcon();
                    strips.RefreshColors();
                });
            }
            catch (InvalidOperationException) { Interlocked.Exchange(ref appearanceQueued, 0); } // exiting
        }

        private void RefreshIcon()
        {
            if (disposed) return;
            bool black = TrayGlyph.UseBlackInk();
            Size size = SystemInformation.SmallIconSize;
            if (icon != null && black == blackInk && icon.Size == size) return;
            Icon previous = icon;
            icon = TrayGlyph.Create(size, black);
            tray.Icon = icon;
            blackInk = black;
            if (previous != null) previous.Dispose();
        }

        private async void StartListening()
        {
            if (disposed || monitor != null) return;
            toggle.Enabled = false;
            status = Caption.Starting;
            message = null;
            RefreshText();
            var session = new NotificationMonitor(dispatcher, ShowCode, ShowFault);
            monitor = session;
            try
            {
                await session.StartAsync();
                if (monitor != session) return;
                Preferences.Listening = true;
                status = Caption.Listening;
                toggle.Enabled = true;
                RefreshText();
            }
            catch (Exception ex) { if (monitor == session) ShowFault(ex); }
        }

        private void ShowFault(Exception ex)
        {
            bool denied = ex is UnauthorizedAccessException || ex.HResult == unchecked((int)0x80070005);
            lastError = ex.HResult;
            StopListening(denied ? Caption.Denied : Caption.Unavailable, denied ? Caption.PermissionHelp : Caption.ReadError);
        }

        private void StopListening(Caption next, Caption? reason)
        {
            if (monitor != null) { monitor.Dispose(); monitor = null; }
            strips.Clear();
            Preferences.Listening = false;
            status = next;
            message = reason;
            toggle.Enabled = true;
            RefreshText();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !disposed)
            {
                disposed = true;
                updates.Dispose();
                setupWindow.DestroyHandle();
                SystemEvents.UserPreferenceChanged -= AppearanceChanged;
                SystemEvents.DisplaySettingsChanged -= AppearanceChanged;
                accent.Dispose();
                if (monitor != null) { monitor.Dispose(); monitor = null; }
                strips.Clear();
                tray.Visible = false;
                tray.Dispose();
                if (icon != null) icon.Dispose();
                menu.Dispose();
                dispatcher.Dispose();
            }
            base.Dispose(disposing);
        }
    }

}
