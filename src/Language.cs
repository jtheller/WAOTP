using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace JTWorks.CodeStrip
{
    internal enum Language { System, Chinese, English }
    internal enum Caption
    {
        Idle, Starting, Listening, Paused, Denied, Unavailable, Enable, Pause, Preview,
        Settings, Exit, SettingsHelp, Unsupported, PermissionHelp, ReadError,
        Copy, Copied, ClipboardBusy, Dismiss, DismissHelp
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
                case Caption.Idle: return chinese ? "右键开启监听" : "Right-click to enable";
                case Caption.Starting: return chinese ? "正在开启…" : "Starting…";
                case Caption.Listening: return chinese ? "正在监听" : "Listening";
                case Caption.Paused: return chinese ? "已暂停" : "Paused";
                case Caption.Denied: return chinese ? "未获通知权限" : "Notification access denied";
                case Caption.Unavailable: return chinese ? "监听不可用" : "Listener unavailable";
                case Caption.Enable: return chinese ? "开启监听" : "Enable listener";
                case Caption.Pause: return chinese ? "暂停监听" : "Pause listener";
                case Caption.Preview: return chinese ? "试用小条" : "Try a sample strip";
                case Caption.Settings: return chinese ? "系统通知访问设置" : "Notification access settings";
                case Caption.Exit: return chinese ? "退出" : "Exit";
                case Caption.SettingsHelp: return chinese ? "请打开 Windows 设置 → 隐私 → 通知" : "Open Windows Settings → Privacy → Notifications.";
                case Caption.Unsupported: return chinese ? "监听需要 Windows 10 1607 或更高版本" : "Windows 10 version 1607 or later is required.";
                case Caption.PermissionHelp: return chinese ? "请在系统设置中允许通知访问，然后重试" : "Allow notification access in Settings, then try again.";
                case Caption.ReadError: return chinese ? "读取失败（0x{0:X8}），请重新开启监听" : "Read failed (0x{0:X8}). Enable the listener to retry.";
                case Caption.Copy: return chinese ? "点击复制" : "Click to copy";
                case Caption.Copied: return chinese ? "已复制" : "Copied";
                case Caption.ClipboardBusy: return chinese ? "剪贴板正忙，点击重试" : "Clipboard busy. Click to retry.";
                case Caption.Dismiss: return chinese ? "关闭" : "Dismiss";
                case Caption.DismissHelp: return chinese ? "关闭小条，不复制" : "Close this strip without copying.";
                default: throw new ArgumentOutOfRangeException("key");
            }
        }
    }

    internal static class Preferences
    {
        // Preserve the user's opt-in and language across the rename from CodeStrip.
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

        internal static bool Listening
        {
            get { return Equals(Read("Enabled", 0), 1); }
            set { Write("Enabled", value ? 1 : 0, RegistryValueKind.DWord); }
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
    }
}
