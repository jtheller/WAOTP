using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

[assembly: AssemblyVersion("0.1.0.0")] // Never packaged or published.
namespace JTWorks.CodeStrip
{
    internal static class OtaClientSmoke
    {
        // Offline integration still uses the REAL pinned signing key and the real
        // signed installer. Only its transport is replaced by the local release.
        private sealed class LocalAssets : HttpMessageHandler
        {
            private readonly string dir;
            internal LocalAssets(string dir) { this.dir = dir; }
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken t)
            {
                if (!r.RequestUri.AbsoluteUri.StartsWith(OtaFeed.Repo, StringComparison.Ordinal)) throw new InvalidOperationException();
                var path = Path.Combine(dir, Path.GetFileName(r.RequestUri.AbsolutePath));
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(File.ReadAllBytes(path)) });
            }
        }
        [STAThread] public static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            bool online = args[0] == "online";
            string cache = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "cache");
            var feed = online ? new OtaFeed(cache) : new OtaFeed(new LocalAssets(args[1]), cache, OtaRelease.PublicKey());
            var target = new OtaInstall(Application.ExecutablePath);
            if (!target.Supported) { Console.Error.WriteLine("Expected a writable, non-elevated test copy."); return 1; }
            var strips = new StripStack(() => BannerPalette.SystemHighlight, _ => { throw new Exception("The test must not copy."); });
            bool waiting = false, initialChecked = false, veto = false, accepted = false;
            var held = new Stopwatch(); var timeout = Stopwatch.StartNew();
            using (var context = new ApplicationContext())
            using (var ui = new Control())
            using (var updates = new TrayUpdates(feed, target, typeof(OtaClientSmoke).Assembly.GetName().Version,
                () => !strips.HasActive, _ => { }, online, _ => { }))
            using (var tick = new Timer { Interval = 75 })
            {
                ui.CreateControl();
                var window = new SetupWindow(context.ExitThread, pid => {
                    if (!waiting || updates.AcceptInstaller(pid + 1) != 0) return 0;
                    if (!veto)
                    {
                        strips.Show("000214"); // arrivals between worker launch and admission must win
                        int busy = updates.AcceptInstaller(pid);
                        veto = busy == 2; strips.Clear(); return busy;
                    }
                    int decision = updates.AcceptInstaller(pid); accepted = decision == 1;
                    if (accepted) Console.WriteLine("A late arrival vetoed the first installer; the idle retry was admitted.");
                    return decision;
                });
                tick.Tick += delegate {
                    try
                    {
                        if (timeout.Elapsed.TotalSeconds > (online ? 130 : 35)) throw new TimeoutException("Timed out in state " + updates.State);
                        if (updates.State == UpdateState.Failed || updates.State == UpdateState.Invalid || updates.State == UpdateState.Manual)
                            throw new Exception("Unexpected updater state: " + updates.State);
                        if (!online && !initialChecked && updates.State == UpdateState.Available)
                        {
                            if (Directory.Exists(cache) && Directory.GetFiles(cache).Length != 0) throw new Exception("Manual-only check downloaded a package.");
                            initialChecked = true; updates.InstallAvailable();
                        }
                        if (!waiting && updates.State == UpdateState.Waiting)
                        {
                            waiting = true; strips.Show("000214"); held.Start();
                        }
                        if (held.IsRunning)
                        {
                            if (updates.State != UpdateState.Waiting || !strips.HasActive) throw new Exception("Update interrupted a visible code.");
                            if (held.ElapsedMilliseconds >= 4500) { held.Stop(); strips.Clear(); }
                        }
                    }
                    catch (Exception e) { Console.Error.WriteLine(e.Message); context.ExitThread(); }
                };
                try
                {
                    if (!online) ui.BeginInvoke((Action)updates.CheckNow); // online uses the real 60–90 s startup timer
                    tick.Start(); Application.Run(context);
                }
                finally { tick.Stop(); strips.Clear(); window.DestroyHandle(); }
            }
            return waiting && (online || initialChecked) && veto && accepted ? 0 : 1;
        }
    }
}
