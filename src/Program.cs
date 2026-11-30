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
[assembly: System.Reflection.AssemblyVersion("1.3.0.0")]

namespace JTWorks.CodeStrip
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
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
        private readonly StripStack strips = new StripStack();
        private readonly ContextMenuStrip menu = new ContextMenuStrip { ShowImageMargin = false };
        private readonly ToolStripMenuItem notice = new ToolStripMenuItem { Enabled = false, Visible = false };
        private readonly ToolStripMenuItem toggle = new ToolStripMenuItem();
        private readonly ToolStripMenuItem preview = new ToolStripMenuItem();
        private readonly ToolStripMenuItem settings = new ToolStripMenuItem();
        private readonly ToolStripMenuItem language = new ToolStripMenuItem("语言 / Language");
        private readonly ToolStripMenuItem quit = new ToolStripMenuItem();
        private readonly NotifyIcon tray;
        private readonly SetupWindow setupWindow;
        private Caption status = Caption.Idle;
        private Caption? message;
        private int lastError;
        private Icon icon;
        private bool blackInk;
        // Invisible WinForms dispatcher for WinRT callbacks; no Form or taskbar window.
        private readonly Control dispatcher = new Control();
        private NotificationMonitor monitor;
        private bool disposed;

        internal TrayContext()
        {
            dispatcher.CreateControl();
            menu.Items.AddRange(new ToolStripItem[] { notice, toggle, preview, settings, language, new ToolStripSeparator(), quit });
            toggle.Click += delegate {
                if (monitor == null) StartListening();
                else StopListening(Caption.Paused, null);
            };
            preview.Click += delegate { strips.Show("008214"); };
            settings.Click += delegate {
                try { Process.Start(new ProcessStartInfo("ms-settings:privacy-notifications") { UseShellExecute = true }); }
                catch (System.ComponentModel.Win32Exception) { message = Caption.SettingsHelp; RefreshText(); }
            };
            quit.Click += delegate { ExitThread(); };
            AddLanguage(Language.System, "跟随系统 / System default");
            AddLanguage(Language.Chinese, "简体中文");
            AddLanguage(Language.English, "English");

            tray = new NotifyIcon { ContextMenuStrip = menu };
            setupWindow = new SetupWindow(ExitThread);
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

        private void RefreshText()
        {
            tray.Text = "WAOTP · " + Strings.Get(status);
            toggle.Text = Strings.Get(status == Caption.Listening ? Caption.Pause : status == Caption.Starting ? Caption.Starting : Caption.Enable);
            preview.Text = Strings.Get(Caption.Preview);
            settings.Text = Strings.Get(Caption.Settings);
            quit.Text = Strings.Get(Caption.Exit);
            notice.Text = message.HasValue ? String.Format(Strings.Get(message.Value), lastError) : "";
            notice.Visible = message.HasValue;
            foreach (ToolStripMenuItem item in language.DropDownItems) item.Checked = (Language)item.Tag == Strings.Choice;
            strips.RefreshLanguage();
        }

        private void AppearanceChanged(object sender, EventArgs e)
        {
            // SystemEvents can arrive off the UI thread, or while the tray is exiting.
            try { dispatcher.BeginInvoke((Action)RefreshIcon); }
            catch (InvalidOperationException) { }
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
            var session = new NotificationMonitor(dispatcher, strips.Show, ShowFault);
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
                setupWindow.DestroyHandle();
                SystemEvents.UserPreferenceChanged -= AppearanceChanged;
                SystemEvents.DisplaySettingsChanged -= AppearanceChanged;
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

    // A hidden, path-specific window lets Setup close only the installed copy
    // before an upgrade or uninstall, without terminating a portable instance.
    internal sealed class SetupWindow : NativeWindow
    {
        private readonly Action exit;
        internal SetupWindow(Action exit)
        {
            this.exit = exit;
            CreateHandle(new CreateParams { Caption = "WAOTP | " + Application.ExecutablePath,
                Style = unchecked((int)0x80000000), ExStyle = 0x80 }); // WS_POPUP, WS_EX_TOOLWINDOW
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0010) { exit(); return; } // WM_CLOSE
            base.WndProc(ref m);
        }
    }
}
