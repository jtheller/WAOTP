using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace JTWorks.CodeStrip
{
    internal static class CodeClipboard
    {
        // These formats apply only to this copy. Windows manages local history.
        internal const string History = "CanIncludeInClipboardHistory", Cloud = "CanUploadToCloudClipboard";
        private const uint UnicodeText = 13, MoveableZeroed = 0x42;

        internal static void Write(IntPtr owner, string code)
        {
            if (owner == IntPtr.Zero || String.IsNullOrEmpty(code)) throw new ArgumentException();
            uint history = RegisterClipboardFormat(History), cloud = RegisterClipboardFormat(Cloud);
            if (history == 0 || cloud == 0) throw Failure();
            IntPtr allowHistory = IntPtr.Zero, noCloud = IntPtr.Zero, text = IntPtr.Zero;
            try
            {
                // Allocate before emptying the clipboard. Each format needs its own
                // moveable HGLOBAL; a successful SetClipboardData transfers ownership.
                allowHistory = Allocate(sizeof(int)); WriteDword(allowHistory, 1);
                noCloud = Allocate(sizeof(int)); WriteDword(noCloud, 0);
                text = Allocate(checked((code.Length + 1) * 2));
                IntPtr p = GlobalLock(text);
                if (p == IntPtr.Zero) throw Failure();
                try { for (int i = 0; i < code.Length; ++i) Marshal.WriteInt16(p, 2 * i, unchecked((short)code[i])); }
                finally { GlobalUnlock(text); }

                for (int attempt = 0; !OpenClipboard(owner); ++attempt)
                {
                    if (attempt == 4) throw Failure();
                    Thread.Sleep(25);
                }
                try
                {
                    if (!EmptyClipboard()) throw Failure();
                    // Publish both policies before the text. Readers cannot see
                    // a transient plain-text copy, even if a format fails.
                    Publish(history, ref allowHistory);
                    Publish(cloud, ref noCloud);
                    Publish(UnicodeText, ref text);
                }
                finally { if (!CloseClipboard()) throw Failure(); }
            }
            finally
            {
                if (allowHistory != IntPtr.Zero) GlobalFree(allowHistory);
                if (noCloud != IntPtr.Zero) GlobalFree(noCloud);
                if (text != IntPtr.Zero) GlobalFree(text);
            }
        }

        private static IntPtr Allocate(int bytes)
        {
            var block = GlobalAlloc(MoveableZeroed, (UIntPtr)(uint)bytes);
            if (block == IntPtr.Zero) throw Failure();
            return block;
        }
        private static void WriteDword(IntPtr block, int value)
        {
            IntPtr p = GlobalLock(block);
            if (p == IntPtr.Zero) throw Failure();
            try { Marshal.WriteInt32(p, value); } finally { GlobalUnlock(block); }
        }
        private static void Publish(uint format, ref IntPtr block)
        {
            if (SetClipboardData(format, block) == IntPtr.Zero) throw Failure();
            block = IntPtr.Zero;
        }
        private static ExternalException Failure() { return new ExternalException("Clipboard write failed.", Marshal.GetHRForLastWin32Error()); }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern uint RegisterClipboardFormat(string name);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool OpenClipboard(IntPtr owner);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool EmptyClipboard();
        [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetClipboardData(uint format, IntPtr block);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool CloseClipboard();
        [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr GlobalLock(IntPtr block);
        [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr block);
        [DllImport("kernel32.dll")] private static extern IntPtr GlobalFree(IntPtr block);
    }
}
