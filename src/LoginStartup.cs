using System;
using System.IO;
using System.Security;
using Microsoft.Win32;

namespace JTWorks.CodeStrip
{
    internal enum StartupState { Off, On, DisabledByWindows, OtherEntry, Unavailable }

    internal sealed class LoginStartup
    {
        internal const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        internal const string ApprovalKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
        internal const string InstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\WAOTP";
        private const string PortableKey = @"Software\JTWorks\CodeStrip";
        private const string Marker = "StartupInitialized";
        private const string Name = "WAOTP";
        private readonly RegistryKey user;
        private readonly string command, settingsKey;

        private LoginStartup(RegistryKey user, string exe, string settingsKey)
        {
            this.user = user; this.settingsKey = settingsKey;
            command = "\"" + exe + "\"";
        }

        // Setup can register only its installed executable. A loose copy must be in
        // a stable local folder; running from a ZIP preview must not register Temp.
        internal static LoginStartup Open(RegistryKey user, string exe, bool allowPortable)
        {
            try
            {
                if (!String.Equals(Path.GetFileName(exe), "WAOTP.exe", StringComparison.OrdinalIgnoreCase) ||
                    !Path.IsPathRooted(exe) || exe.StartsWith(@"\\", StringComparison.Ordinal) || exe.Length + 2 > 260) return null;
                using (var install = user.OpenSubKey(InstallKey))
                {
                    object dir = install == null ? null : install.GetValue("InstallLocation");
                    if (dir != null)
                        return String.Equals(dir as string, Path.GetDirectoryName(exe), StringComparison.OrdinalIgnoreCase)
                            ? new LoginStartup(user, exe, InstallKey) : null;
                }
                if (!allowPortable || exe.StartsWith(Path.GetTempPath().TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase) ||
                    new DriveInfo(Path.GetPathRoot(exe)).DriveType != DriveType.Fixed) return null;
                return new LoginStartup(user, exe, PortableKey);
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { } catch (SecurityException) { }
            return null;
        }

        private object Entry(RegistryKey key)
        {
            return key == null ? null : key.GetValue(Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        }
        private bool Mine(object value) { return String.Equals(value as string, command, StringComparison.OrdinalIgnoreCase); }

        internal StartupState Read()
        {
            try
            {
                using (var run = user.OpenSubKey(RunKey))
                {
                    object value = Entry(run);
                    if (value == null) return StartupState.Off;
                    if (!Mine(value)) return StartupState.OtherEntry;
                }
                // Explorer owns the approval record. Never rewrite a Task Manager decision.
                using (var approval = user.OpenSubKey(ApprovalKey))
                {
                    object value = Entry(approval);
                    if (value == null) return StartupState.On;
                    var bytes = value as byte[];
                    if (bytes == null || bytes.Length < 4) return StartupState.Unavailable;
                    uint state = BitConverter.ToUInt32(bytes, 0);
                    return state == 0 || state == 2 || state == 6 ? StartupState.On : StartupState.DisabledByWindows;
                }
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { } catch (SecurityException) { }
            return StartupState.Unavailable;
        }

        // Initialize once, including for pre-feature installations upgraded via OTA.
        // An absent Run value after that is an opt-out, even if removed outside WAOTP.
        internal bool Initialize()
        {
            try
            {
                using (var settings = user.OpenSubKey(settingsKey))
                    if (settings != null && settings.GetValue(Marker) != null) return true;
                using (var run = user.CreateSubKey(RunKey))
                    if (Entry(run) == null) run.SetValue(Name, command, RegistryValueKind.String);
                using (var settings = user.CreateSubKey(settingsKey)) settings.SetValue(Marker, 1, RegistryValueKind.DWord);
                return true;
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { } catch (SecurityException) { }
            return false;
        }

        internal bool SetEnabled(bool enabled)
        {
            try
            {
                using (var run = user.CreateSubKey(RunKey))
                {
                    object value = Entry(run);
                    if (value != null && !Mine(value)) return false;
                    // Persist the choice before removing the entry, including if setup's
                    // original attempt to write its marker had failed.
                    using (var settings = user.CreateSubKey(settingsKey)) settings.SetValue(Marker, 1, RegistryValueKind.DWord);
                    if (enabled && value == null) run.SetValue(Name, command, RegistryValueKind.String);
                    if (!enabled && value != null) run.DeleteValue(Name, false);
                    return true;
                }
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { } catch (SecurityException) { }
            return false;
        }
    }
}
