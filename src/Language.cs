using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace JTWorks.CodeStrip
{
    internal enum Language { System, Chinese, English }
    internal enum Caption
    {
        Starting, Listening, Denied, Unavailable, Preview,
        Settings, Exit, SettingsHelp, Unsupported, PermissionHelp, ReadError, EnterAfterFill,
        Startup, StartupWindows, StartupOther, StartupUnavailable, StartupFailed, StartupWindowsHelp,
        Copy, CopyOnly, Copied, ClipboardBusy, CopyKey, CopyOnlyKey, ClipboardBusyKey, Dismiss, DismissHelp, Updates, UpdateCheck, UpdateInstall,
        UpdateAuto, UpdateNotes, UpdateIdle, UpdateChecking, UpdateCurrent, UpdateAvailable,
        UpdateDownloading, UpdateWaiting, UpdateStarting, UpdateInvalid, UpdateFailed, UpdateManual,
        MuteLastApp, MutedApps, UnmuteApp, NoMutedApps
    }

    internal static class Strings
    {
        internal static Language Choice { get; private set; }
        private static bool chinese;

        [DllImport("kernel32.dll")] private static extern ushort GetUserDefaultUILanguage();

        internal static void Use(Language choice)
        {
            Choice = choice;
            // All Chinese Windows display languages use our Simplified Chinese translation.
            chinese = choice == Language.Chinese || (choice == Language.System && (GetUserDefaultUILanguage() & 0x3ff) == 4);
        }

        internal static string Get(Caption key)
        {
            switch (key)
            {
                case Caption.Starting: return chinese ? "正在开启…" : "Starting…";
                case Caption.Listening: return chinese ? "正在监听" : "Listening";
                case Caption.Denied: return chinese ? "需要通知访问权限" : "Notification access needed";
                case Caption.Unavailable: return chinese ? "监听不可用" : "Listener unavailable";
                case Caption.Preview: return chinese ? "试用小条" : "Try a sample strip";
                case Caption.EnterAfterFill: return chinese ? "自动填入后按 Enter" : "Press Enter after autofill";
                case Caption.Settings: return chinese ? "系统通知访问设置" : "Notification access settings";
                case Caption.Startup: return chinese ? "开机自启" : "Start with Windows";
                case Caption.StartupWindows: return chinese ? "开机自启（在 Windows 中启用…）" : "Start with Windows (enable in Windows…)";
                case Caption.StartupOther: return chinese ? "开机自启（同名启动项已被占用）" : "Start with Windows (entry already in use)";
                case Caption.StartupUnavailable: return chinese ? "开机自启（不可用）" : "Start with Windows (unavailable)";
                case Caption.StartupFailed: return chinese ? "未能更改开机自启设置。" : "Could not change the startup setting.";
                case Caption.StartupWindowsHelp: return chinese ? "请在任务管理器的「启动」或「启动应用」中启用 WAOTP。" : "Enable WAOTP on the Startup or Startup apps tab in Task Manager.";
                case Caption.Exit: return chinese ? "退出" : "Exit";
                case Caption.SettingsHelp: return chinese ? "请打开 Windows 设置 → 隐私 → 通知" : "Open Windows Settings → Privacy → Notifications.";
                case Caption.Unsupported: return chinese ? "监听需要 Windows 10 1607 或更高版本" : "Windows 10 version 1607 or later is required.";
                case Caption.PermissionHelp: return chinese ? "请在系统设置中允许通知访问，监听会自动开始" : "Allow notification access in Settings. Listening will start automatically.";
                case Caption.ReadError: return chinese ? "读取失败（0x{0:X8}），将自动重试" : "Read failed (0x{0:X8}). WAOTP will retry automatically.";
                case Caption.Copy: return chinese ? "点击复制或自动填入" : "Click to copy or autofill";
                case Caption.CopyOnly: return chinese ? "点击复制" : "Click to copy";
                case Caption.CopyKey: return chinese ? "点击或按 F11 复制或自动填入" : "Click or F11 to copy or autofill";
                case Caption.CopyOnlyKey: return chinese ? "点击或按 F11 复制" : "Click or F11 to copy";
                case Caption.ClipboardBusyKey: return chinese ? "剪贴板正忙，点击或按 F11 重试" : "Clipboard busy. Click or press F11 to retry.";
                case Caption.Copied: return chinese ? "已复制" : "Copied";
                case Caption.ClipboardBusy: return chinese ? "剪贴板正忙，点击重试" : "Clipboard busy. Click to retry.";
                case Caption.Dismiss: return chinese ? "关闭" : "Dismiss";
                case Caption.DismissHelp: return chinese ? "关闭小条，不复制" : "Close this strip without copying.";
                case Caption.Updates: return chinese ? "更新" : "Updates";
                case Caption.UpdateCheck: return chinese ? "立即检查更新" : "Check for updates";
                case Caption.UpdateInstall: return chinese ? "下载并在空闲时安装" : "Download and install when idle";
                case Caption.UpdateAuto: return chinese ? "空闲时自动更新" : "Update automatically when idle";
                case Caption.UpdateNotes: return chinese ? "查看发布说明" : "View release notes";
                case Caption.UpdateIdle: return chinese ? "尚未检查" : "Not checked yet";
                case Caption.UpdateChecking: return chinese ? "正在检查更新…" : "Checking for updates…";
                case Caption.UpdateCurrent: return chinese ? "已是最新版本" : "You’re up to date";
                case Caption.UpdateAvailable: return chinese ? "发现新版本 v{0}" : "Version {0} is available";
                case Caption.UpdateDownloading: return chinese ? "正在下载并验证 v{0}…" : "Downloading and verifying v{0}…";
                case Caption.UpdateWaiting: return chinese ? "v{0} 已就绪，空闲后自动重启" : "v{0} is ready; WAOTP will restart when idle";
                case Caption.UpdateStarting: return chinese ? "正在准备更新到 v{0}…" : "Preparing to install v{0}…";
                case Caption.UpdateInvalid: return chinese ? "更新校验失败，未安装" : "Update verification failed; nothing was installed";
                case Caption.UpdateFailed: return chinese ? "未能完成更新，可重试或查看发布说明" : "Update could not complete. Retry or view release notes.";
                case Caption.UpdateManual: return chinese ? "此启动方式需从发布页手动更新" : "Use the release page to update this copy";
                case Caption.MuteLastApp: return chinese ? "忽略来自「{0}」的通知" : "Mute notifications from {0}";
                case Caption.MutedApps: return chinese ? "已忽略的应用" : "Muted apps";
                case Caption.UnmuteApp: return chinese ? "取消忽略「{0}」" : "Unmute {0}";
                case Caption.NoMutedApps: return chinese ? "暂无" : "None";
                default: throw new ArgumentOutOfRangeException("key");
            }
        }
    }

    internal static class Preferences
    {
        // Keep language and update preferences across the rename from CodeStrip.
        private const string Key = @"HKEY_CURRENT_USER\Software\JTWorks\CodeStrip";

        private static object Read(string name, object fallback)
        {
            try { return Registry.GetValue(Key, name, fallback) ?? fallback; }
            catch (System.Security.SecurityException) { return fallback; }
            catch (UnauthorizedAccessException) { return fallback; }
            catch (IOException) { return fallback; }
        }

        private static void Write(string name, object value, RegistryValueKind kind)
        {
            try { Registry.SetValue(Key, name, value, kind); }
            catch (System.Security.SecurityException) { }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
        }

        internal static bool EnterAfterFill
        {
            get { return !Equals(Read("EnterAfterFill", 1), 0); }
            set { Write("EnterAfterFill", value ? 1 : 0, RegistryValueKind.DWord); }
        }

        internal static bool AutoUpdates
        {
            get { return !Equals(Read("AutoUpdates", 1), 0); }
            set { Write("AutoUpdates", value ? 1 : 0, RegistryValueKind.DWord); }
        }

        internal static Language DisplayLanguage
        {
            get
            {
                string tag = Read("Language", "") as string;
                return tag == "zh-CN" ? Language.Chinese : tag == "en" ? Language.English : Language.System;
            }
            set { Write("Language", value == Language.Chinese ? "zh-CN" : value == Language.English ? "en" : "system", RegistryValueKind.String); }
        }

        internal static string[] MutedApps
        {
            get { return Read("MutedApps", new string[0]) as string[] ?? new string[0]; }
            set { Write("MutedApps", value ?? new string[0], RegistryValueKind.MultiString); }
        }
    }

    // Local per-app mute list keyed strictly by AppUserModelId (plus optional
    // display label for the tray menu). Never stores notification text or codes.
    internal sealed class MutedAppStore
    {
        private readonly Dictionary<string, string> entries = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        internal MutedAppStore(IEnumerable<string> serialized = null)
        {
            if (serialized == null) return;
            foreach (string raw in serialized)
            {
                if (String.IsNullOrWhiteSpace(raw)) continue;
                int tab = raw.IndexOf('\t');
                string id = (tab < 0 ? raw : raw.Substring(0, tab)).Trim();
                string label = tab < 0 ? "" : raw.Substring(tab + 1).Trim();
                if (id.Length == 0) continue;
                entries[id] = label.Length > 0 ? label : id;
            }
        }

        internal int Count { get { return entries.Count; } }

        internal bool IsMuted(string appId)
        {
            return !String.IsNullOrWhiteSpace(appId) && entries.ContainsKey(appId.Trim());
        }

        internal bool Mute(string appId, string displayName)
        {
            if (String.IsNullOrWhiteSpace(appId)) return false;
            string id = appId.Trim();
            string label = String.IsNullOrWhiteSpace(displayName) ? id : displayName.Trim();
            string existing;
            if (entries.TryGetValue(id, out existing) && existing == label) return false;
            entries[id] = label;
            return true;
        }

        internal bool Unmute(string appId)
        {
            return !String.IsNullOrWhiteSpace(appId) && entries.Remove(appId.Trim());
        }

        internal KeyValuePair<string, string>[] Snapshot()
        {
            var list = new List<KeyValuePair<string, string>>(entries);
            list.Sort((a, b) => String.Compare(a.Value, b.Value, StringComparison.CurrentCultureIgnoreCase));
            return list.ToArray();
        }

        internal string[] Serialize()
        {
            var snap = Snapshot();
            var lines = new string[snap.Length];
            for (int i = 0; i < snap.Length; i++)
                lines[i] = snap[i].Key.Replace("\t", " ") + "\t" + snap[i].Value.Replace("\t", " ");
            return lines;
        }
    }
}
