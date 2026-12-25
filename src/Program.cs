using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("WAOTP")]
[assembly: System.Reflection.AssemblyProduct("WAOTP")]
[assembly: System.Reflection.AssemblyCompany("JT Works")]
[assembly: System.Reflection.AssemblyDescription("Copy verification codes from Windows notifications with a click or F11.")]
[assembly: System.Reflection.AssemblyVersion("2.5.2.0")]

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
        private readonly ToolStripMenuItem preview = new ToolStripMenuItem();
        private readonly ToolStripMenuItem settings = new ToolStripMenuItem();
        private readonly ToolStripMenuItem startupItem = new ToolStripMenuItem();
        private readonly ToolStripMenuItem enterAfterFill = new ToolStripMenuItem { CheckOnClick = true };
        private readonly LoginStartup startup;
        private readonly ToolStripMenuItem language = new ToolStripMenuItem("语言 / Language");
        private readonly ToolStripMenuItem muteLastApp = new ToolStripMenuItem { Visible = false };
        private readonly ToolStripMenuItem mutedAppsMenu = new ToolStripMenuItem();
        private readonly MutedAppStore mutedApps = new MutedAppStore(Preferences.MutedApps);
        private string lastAppId, lastAppName;
        private readonly ToolStripMenuItem quit = new ToolStripMenuItem();
        private readonly NotifyIcon tray;
        private readonly SetupWindow setupWindow;
        private readonly TrayUpdates updates;
        private Caption status = Caption.Starting;
        private Caption? message;
        private int lastError;
        private Icon icon;
        private bool blackInk;
        // Invisible WinForms dispatcher for WinRT callbacks; no Form or taskbar window.
        private readonly Control dispatcher = new Control();
        private readonly ListenerLifetime listener;
        private bool disposed;
        private int appearanceQueued;

        internal TrayContext()
        {
            dispatcher.CreateControl();
            accent = new WindowsAccent(QueueAppearanceRefresh);
            strips = new StripStack(accent.Read, code => CodeClipboard.Write(dispatcher.Handle, code), FocusedInput.Bookmark);
            enterAfterFill.Checked = strips.EnterAfterFill = Preferences.EnterAfterFill;
            tray = new NotifyIcon { ContextMenuStrip = menu };
            var target = new OtaInstall(Application.ExecutablePath);
            startup = LoginStartup.Open(Registry.CurrentUser, target.Exe, target.Mode == "portable" || target.Mode == "bundle");
            if (startup != null) startup.Initialize();
            updates = new TrayUpdates(target, () => !strips.HasActive && !menu.Visible && (listener == null || !listener.Starting),
                text => tray.ShowBalloonTip(3000, "WAOTP", text, ToolTipIcon.Info));
            menu.Items.AddRange(new ToolStripItem[] { notice, preview, muteLastApp, mutedAppsMenu, settings, startupItem, enterAfterFill, language, updates.Menu, new ToolStripSeparator(), quit });
            menu.Opening += delegate { RefreshStartup(); RefreshMutedMenu(); };
            muteLastApp.Click += delegate { MuteLastSender(); };
            startupItem.Click += delegate { ToggleStartup(); };
            enterAfterFill.Click += delegate { Preferences.EnterAfterFill = strips.EnterAfterFill = enterAfterFill.Checked; };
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
                settings.Enabled = false;
                status = Caption.Unavailable;
                message = Caption.Unsupported;
            }
            else
            {
                listener = new ListenerLifetime(dispatcher, ShowCodeFromApp, mutedApps.IsMuted, new CheckLog(CheckLog.DefaultPath), ListenerChanged);
                dispatcher.BeginInvoke((Action)(async delegate { await listener.StartAsync(); }));
            }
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

        private void ShowCode(string code, bool copyOnly = false)
        {
            if (!disposed && !updates.HandedOff) strips.Show(code, copyOnly);
        }

        private void ShowCodeFromApp(string code, bool copyOnly, string appId, string appName)
        {
            if (!String.IsNullOrWhiteSpace(appId))
            {
                lastAppId = appId.Trim();
                lastAppName = String.IsNullOrWhiteSpace(appName) ? lastAppId : appName.Trim();
            }
            ShowCode(code, copyOnly);
        }

        private void MuteLastSender()
        {
            if (String.IsNullOrWhiteSpace(lastAppId)) return;
            if (mutedApps.Mute(lastAppId, lastAppName))
            {
                Preferences.MutedApps = mutedApps.Serialize();
                lastAppId = null;
                lastAppName = null;
            }
            RefreshMutedMenu();
        }

        private void RefreshMutedMenu()
        {
            bool canMute = !String.IsNullOrWhiteSpace(lastAppId) && !mutedApps.IsMuted(lastAppId);
            muteLastApp.Visible = canMute;
            if (canMute) muteLastApp.Text = String.Format(Strings.Get(Caption.MuteLastApp), lastAppName);
            mutedAppsMenu.Text = Strings.Get(Caption.MutedApps);
            mutedAppsMenu.DropDownItems.Clear();
            var entries = mutedApps.Snapshot();
            if (entries.Length == 0)
            {
                mutedAppsMenu.DropDownItems.Add(new ToolStripMenuItem(Strings.Get(Caption.NoMutedApps)) { Enabled = false });
                return;
            }
            foreach (var entry in entries)
            {
                string id = entry.Key;
                var item = new ToolStripMenuItem(String.Format(Strings.Get(Caption.UnmuteApp), entry.Value));
                item.Click += delegate {
                    if (mutedApps.Unmute(id)) Preferences.MutedApps = mutedApps.Serialize();
                    RefreshMutedMenu();
                };
                mutedAppsMenu.DropDownItems.Add(item);
            }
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
            preview.Text = Strings.Get(Caption.Preview);
            enterAfterFill.Text = Strings.Get(Caption.EnterAfterFill);
            settings.Text = Strings.Get(Caption.Settings);
            RefreshMutedMenu();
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

        private void ListenerChanged(Exception error)
        {
            if (disposed) return;
            int hr = error == null ? 0 : error.HResult;
            bool denied = error is UnauthorizedAccessException || hr == unchecked((int)0x80070005);
            Caption next = error == null ? Caption.Listening : denied ? Caption.Denied : Caption.Unavailable;
            if (status == next && lastError == hr) return;
            if (error != null) strips.Clear();
            lastError = hr;
            status = next;
            message = error == null ? (Caption?)null : denied ? Caption.PermissionHelp : Caption.ReadError;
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
                if (listener != null) listener.Dispose();
                strips.Dispose();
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
