using System;
using System.IO;
using Microsoft.Win32;

namespace JTWorks.CodeStrip
{
    internal static class LoginStartupChecks
    {
        internal static void Run(Action<bool, string> check)
        {
            // Exercise real registry semantics below a disposable root, never the user's Run key.
            string branch = @"Software\WAOTP-Startup-Test-" + Guid.NewGuid().ToString("N");
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WAOTP test path");
            string exe = Path.Combine(dir, "WAOTP.exe"), command = "\"" + exe + "\"";
            try
            {
                using (var user = Registry.CurrentUser.CreateSubKey(branch))
                using (var run = user.CreateSubKey(LoginStartup.RunKey))
                {
                    check(LoginStartup.Open(user, exe, false) == null, "installer helper requires matching installation");
                    check(LoginStartup.Open(user, Path.Combine(Path.GetTempPath(), "WAOTP.exe"), true) == null &&
                        LoginStartup.Open(user, @"\\server\share\WAOTP.exe", true) == null,
                        "temporary and network copies do not register for login");
                    var portable = LoginStartup.Open(user, exe, true);
                    check(portable != null && portable.Initialize() && portable.Read() == StartupState.On, "stable portable first run");
                    check(portable.SetEnabled(false) && LoginStartup.Open(user, exe, true).Initialize() &&
                        portable.Read() == StartupState.Off, "portable opt-out survives restart");

                    using (var install = user.CreateSubKey(LoginStartup.InstallKey))
                    {
                        install.SetValue("InstallLocation", dir);
                        run.SetValue("Other app", "unrelated.exe");
                        var app = LoginStartup.Open(user, exe, false);
                        check(app != null && app.Initialize() && (string)run.GetValue("WAOTP") == command &&
                            run.GetValueKind("WAOTP") == RegistryValueKind.String, "new/legacy installation registers the quoted path");
                        check(LoginStartup.Open(user, Path.Combine(dir, "another", "WAOTP.exe"), true) == null,
                            "another copy cannot take the installed app's registration");
                        check(app.SetEnabled(false) && run.GetValue("WAOTP") == null &&
                            LoginStartup.Open(user, exe, false).Initialize() && app.Read() == StartupState.Off,
                            "tray opt-out survives setup or OTA");
                        check(app.SetEnabled(true) && app.Read() == StartupState.On, "tray can re-enable startup");
                        run.DeleteValue("WAOTP");
                        check(app.Initialize() && app.Read() == StartupState.Off, "external removal is not repaired by an update");
                        app.SetEnabled(true);
                        using (var approval = user.CreateSubKey(LoginStartup.ApprovalKey))
                        {
                            var disabled = new byte[] { 3, 0, 0, 0, 3, 1, 4, 1, 5, 9, 2, 6 };
                            approval.SetValue("WAOTP", disabled);
                            check(app.Read() == StartupState.DisabledByWindows && app.Initialize() &&
                                BitConverter.ToString((byte[])approval.GetValue("WAOTP")) == BitConverter.ToString(disabled),
                                "Windows startup veto remains visible and untouched by an upgrade");
                            approval.SetValue("WAOTP", BitConverter.GetBytes(2));
                            check(app.Read() == StartupState.On, "external re-enable is visible without restart");
                        }
                        install.DeleteValue("StartupInitialized");
                        run.SetValue("WAOTP", "other.exe");
                        check(app.Initialize() && app.Read() == StartupState.OtherEntry && !app.SetEnabled(false) &&
                            !app.SetEnabled(true) && (string)run.GetValue("WAOTP") == "other.exe" &&
                            (string)run.GetValue("Other app") == "unrelated.exe", "do not replace or remove other startup commands");
                    }
                }
            }
            finally { Registry.CurrentUser.DeleteSubKeyTree(branch, false); }
        }
    }
}
