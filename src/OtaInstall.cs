using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Xml;
using System.Windows.Forms;
using Microsoft.Win32;

namespace JTWorks.CodeStrip
{
    internal sealed class OtaInstall
    {
        internal const int BusyExitCode = 42;
        internal const string MessageName = "JTWorks.WAOTP.PrepareUpdate.1";
        internal readonly string Exe, Mode;
        internal bool Supported { get { return Mode != null; } }
        internal OtaInstall(string app)
        {
            Exe = Path.GetFullPath(app);
            try { Mode = Detect(); }
            catch (IOException) { } catch (UnauthorizedAccessException) { } catch (System.Security.SecurityException) { } catch (XmlException) { }
            catch (EntryPointNotFoundException) { } // older desktop, manual updates only
        }

        [DllImport("kernel32.dll")] private static extern int GetCurrentPackageFullName(ref uint length, StringBuilder name);
        private static bool Reparse(string path) { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
        private string Detect()
        {
            uint len = 0;
            if (GetCurrentPackageFullName(ref len, null) != 15700) return null; // APPMODEL_ERROR_NO_PACKAGE
            using (var identity = WindowsIdentity.GetCurrent())
                if (new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) return null;
            string dir = Path.GetDirectoryName(Exe);
            if (!Path.GetFileName(Exe).Equals("WAOTP.exe", StringComparison.OrdinalIgnoreCase) ||
                Exe.StartsWith(@"\\", StringComparison.Ordinal) || Exe.IndexOfAny(new[] { '"', '\r', '\n' }) >= 0 ||
                Path.GetPathRoot(Exe) == dir || Reparse(Exe) || Reparse(dir)) return null;
            using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\WAOTP"))
                if (key != null && String.Equals(key.GetValue("InstallLocation") as string, dir, StringComparison.OrdinalIgnoreCase)) return "installed";

            string manifest = Path.Combine(dir, "AppxManifest.xml");
            if (!File.Exists(manifest)) return "portable"; // standalone EXE, update only that file
            if (Reparse(manifest)) return null;
            var doc = new XmlDocument { XmlResolver = null };
            using (var xml = XmlReader.Create(manifest, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 65536 }))
                doc.Load(xml);
            var ns = new XmlNamespaceManager(doc.NameTable);
            ns.AddNamespace("a", "http://schemas.microsoft.com/appx/manifest/foundation/windows10");
            if (doc.SelectSingleNode("/a:Package/a:Identity[@Name='JTWorks.CodeStrip' and @Publisher='CN=JT Works']", ns) == null ||
                doc.SelectSingleNode("/a:Package/a:Applications/a:Application[@Executable='WAOTP.exe' and @Id='CodeStrip']", ns) == null) return null;
            string assets = Path.Combine(dir, "Assets");
            if (!Directory.Exists(assets) || Reparse(assets)) return null;
            foreach (string leaf in new[] { "Small.png", "Store.png", "Tile.png" })
            {
                string path = Path.Combine(assets, leaf);
                if (File.Exists(path) && Reparse(path)) return null;
            }
            return "bundle";
        }

        internal Process Start(OtaRelease release, string setup, Version running)
        {
            if (!Supported || Detect() != Mode || !release.IsNewerThan(running) || !release.IsNewerThan(AssemblyName.GetAssemblyName(Exe).Version))
                throw new InvalidDataException("Update does not apply to this installation.");
            var info = FileVersionInfo.GetVersionInfo(setup);
            if (info.ProductName != "WAOTP" || info.ProductVersion != release.Version.ToString() || Path.GetFileName(setup) != release.FileName)
                throw new InvalidDataException("Unexpected signed installer identity.");
            // /D= is an NSIS parameter: last, unquoted, even for paths with spaces.
            return Process.Start(new ProcessStartInfo(setup, "/S /OTA=" + Mode + " /D=" + Path.GetDirectoryName(Exe)) {
                WorkingDirectory = Environment.SystemDirectory, UseShellExecute = false, CreateNoWindow = true
            });
        }
    }

    // Only the copy in the installer's target directory participates. Manual
    // Setup uses WM_CLOSE; an OTA must identify its worker and pass the idle gate.
    internal sealed class SetupWindow : NativeWindow
    {
        private readonly Action exit;
        private readonly Func<int, int> admit;
        private readonly int prepare;
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int RegisterWindowMessage(string name);
        internal SetupWindow(Action exit, Func<int, int> admit)
        {
            this.exit = exit; this.admit = admit; prepare = RegisterWindowMessage(OtaInstall.MessageName);
            CreateHandle(new CreateParams { Caption = "WAOTP | " + Application.ExecutablePath,
                Style = unchecked((int)0x80000000), ExStyle = 0x80 });
        }
        protected override void WndProc(ref Message m)
        {
            if (prepare != 0 && m.Msg == prepare)
            {
                int decision = admit(unchecked((int)m.WParam.ToInt64()));
                m.Result = new IntPtr(decision);
                if (decision == 1) exit();
                return;
            }
            if (m.Msg == 0x0010) { exit(); return; }
            base.WndProc(ref m);
        }
    }
}
