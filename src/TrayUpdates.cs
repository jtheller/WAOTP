using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace JTWorks.CodeStrip
{
    internal enum UpdateState { Idle, Checking, Current, Available, Downloading, Waiting, Starting, Invalid, Failed, Manual }

    internal sealed class TrayUpdates : IDisposable
    {
        private const int Period = 15 * 60 * 1000;
        private readonly OtaFeed feed;
        private readonly OtaInstall target;
        private readonly Version version;
        private readonly Func<bool> idle;
        private readonly Action<bool> saveAutomatic;
        private readonly Action<string> notify;
        private readonly Timer timer = new Timer();
        private readonly Stopwatch quiet = new Stopwatch();
        internal readonly ToolStripMenuItem Menu = new ToolStripMenuItem();
        private readonly ToolStripMenuItem status = new ToolStripMenuItem { Enabled = false };
        private readonly ToolStripMenuItem check = new ToolStripMenuItem(), install = new ToolStripMenuItem();
        private readonly ToolStripMenuItem automatic = new ToolStripMenuItem(), notes = new ToolStripMenuItem();
        private OtaRelease candidate;
        private string package;
        private CancellationTokenSource job;
        private Process worker;
        private int generation;
        private bool disabled, disposed;
        internal bool HandedOff { get; private set; }
        internal UpdateState State { get; private set; }

        internal TrayUpdates(Func<bool> idle, Action<string> notify)
            : this(new OtaFeed(), new OtaInstall(Application.ExecutablePath), typeof(TrayUpdates).Assembly.GetName().Version,
                idle, notify, Preferences.AutoUpdates, enabled => Preferences.AutoUpdates = enabled) { }
        internal TrayUpdates(OtaFeed feed, OtaInstall target, Version version, Func<bool> idle, Action<string> notify, bool automaticUpdates, Action<bool> saveAutomatic)
        {
            this.feed = feed; this.target = target; this.version = version; this.idle = idle; this.notify = notify;
            this.saveAutomatic = saveAutomatic;
            disabled = !automaticUpdates;
            Menu.DropDownItems.AddRange(new ToolStripItem[] { status, check, install, automatic, new ToolStripSeparator(), notes });
            check.Click += delegate { CheckNow(); };
            install.Click += delegate { InstallAvailable(); };
            automatic.Click += delegate { SetAutomatic(disabled); };
            notes.Click += delegate {
                try { Process.Start(new ProcessStartInfo(OtaFeed.Repo + "latest") { UseShellExecute = true }); }
                catch (System.ComponentModel.Win32Exception) { notify(Strings.Get(Caption.UpdateFailed)); }
            };
            timer.Tick += delegate { Tick(); };
            State = target.Supported ? UpdateState.Idle : UpdateState.Manual;
            RefreshText();
            if (!disabled && target.Supported) Schedule(FirstDelay());
        }
        private static int FirstDelay() { return 60000 + new Random().Next(30001); }
        private void Schedule(int ms) { timer.Stop(); if (!disposed) { timer.Interval = ms; timer.Start(); } }
        private void Periodic() { timer.Stop(); if (!disabled && target.Supported) Schedule(Period); }
        private void Set(UpdateState next) { State = next; RefreshText(); }
        internal void SetAutomatic(bool enabled)
        {
            disabled = !enabled;
            saveAutomatic(enabled);
            generation++;
            if (job != null) job.Cancel();
            timer.Stop(); quiet.Reset(); package = null; candidate = null;
            Set(target.Supported ? UpdateState.Idle : UpdateState.Manual);
            // An already launched installer can no longer obtain admission.
            if (worker != null) Schedule(500);
            else if (enabled && target.Supported) Schedule(FirstDelay());
        }

        internal void RefreshText()
        {
            Menu.Text = Strings.Get(Caption.Updates) + " · v" + version.ToString(3);
            Caption label;
            switch (State)
            {
                case UpdateState.Checking: label = Caption.UpdateChecking; break;
                case UpdateState.Current: label = Caption.UpdateCurrent; break;
                case UpdateState.Available: label = Caption.UpdateAvailable; break;
                case UpdateState.Downloading: label = Caption.UpdateDownloading; break;
                case UpdateState.Waiting: label = Caption.UpdateWaiting; break;
                case UpdateState.Starting: label = Caption.UpdateStarting; break;
                case UpdateState.Invalid: label = Caption.UpdateInvalid; break;
                case UpdateState.Failed: label = Caption.UpdateFailed; break;
                case UpdateState.Manual: label = Caption.UpdateManual; break;
                default: label = Caption.UpdateIdle; break;
            }
            status.Text = String.Format(Strings.Get(label), candidate == null ? "" : candidate.Version.ToString());
            check.Text = Strings.Get(Caption.UpdateCheck);
            check.Enabled = job == null && worker == null && State != UpdateState.Waiting && State != UpdateState.Starting;
            install.Text = Strings.Get(Caption.UpdateInstall);
            install.Visible = State == UpdateState.Available && target.Supported;
            automatic.Text = Strings.Get(Caption.UpdateAuto);
            automatic.Checked = !disabled && target.Supported;
            automatic.Enabled = target.Supported && !HandedOff;
            notes.Text = Strings.Get(Caption.UpdateNotes);
        }
        internal void CheckNow() { Run(true, false); }
        internal void InstallAvailable() { if (State == UpdateState.Available) Run(true, true); }

        private async void Run(bool manual, bool apply)
        {
            if (disposed || job != null || worker != null || (!manual && disabled) || State == UpdateState.Waiting) return;
            timer.Stop(); int epoch = generation;
            var op = new CancellationTokenSource(); job = op;
            var token = op.Token;
            try
            {
                if (!apply || candidate == null)
                {
                    package = null; candidate = null; Set(UpdateState.Checking); op.CancelAfter(30000);
                    var found = await Task.Run(async delegate {
                        var next = await feed.Check(token).ConfigureAwait(false);
                        feed.Prune(next.IsNewerThan(version) ? next.Version : null);
                        return next;
                    }, token);
                    if (disposed || epoch != generation) return;
                    if (!found.IsNewerThan(version)) { Set(UpdateState.Current); if (manual) notify(status.Text); return; }
                    candidate = found;
                }
                if (!target.Supported) { Set(UpdateState.Manual); if (manual) notify(status.Text); return; }
                if (disabled && !apply) { Set(UpdateState.Available); if (manual) notify(status.Text); return; }
                Set(UpdateState.Downloading); op.CancelAfter(90000);
                var release = candidate;
                string file = await Task.Run(() => feed.Stage(release, token), token);
                if (disposed || epoch != generation) return;
                package = file; quiet.Reset(); Set(UpdateState.Waiting);
                if (manual) notify(status.Text);
            }
            catch (Exception ex)
            {
                if (!disposed && epoch == generation)
                {
                    Set(ex is InvalidDataException || ex is System.Security.Cryptography.CryptographicException ? UpdateState.Invalid : UpdateState.Failed);
                    if (manual) notify(status.Text);
                }
            }
            finally
            {
                job = null; op.Dispose();
                if (!disposed)
                {
                    RefreshText();
                    if (State == UpdateState.Waiting) Schedule(1000);
                    else if (epoch == generation) Periodic();
                }
            }
        }
        private void Tick()
        {
            timer.Stop();
            if (worker != null)
            {
                if (!worker.HasExited) { Schedule(500); return; }
                int result = worker.ExitCode; worker.Dispose(); worker = null;
                if (result == OtaInstall.BusyExitCode && package != null)
                { quiet.Reset(); Set(UpdateState.Waiting); Schedule(1000); }
                else { Set(package == null ? UpdateState.Idle : UpdateState.Failed); Periodic(); }
                return;
            }
            if (State != UpdateState.Waiting) { Run(false, false); return; }
            if (!idle()) quiet.Reset(); else if (!quiet.IsRunning) quiet.Start();
            if (quiet.ElapsedMilliseconds < 3000) { Schedule(1000); return; }
            StartWhenIdle();
        }
        private async void StartWhenIdle()
        {
            int epoch = generation;
            var release = candidate; string path = package;
            Set(UpdateState.Starting);
            try
            {
                using (await Task.Run(() => release.OpenVerified(path)))
                {
                    if (disposed || epoch != generation) return;
                    if (!idle()) { quiet.Reset(); Set(UpdateState.Waiting); Schedule(1000); return; }
                    worker = target.Start(release, path, version);
                }
                RefreshText(); Schedule(500);
            }
            catch (Exception ex)
            {
                if (!disposed && epoch == generation)
                { Set(ex is InvalidDataException ? UpdateState.Invalid : UpdateState.Failed); Periodic(); }
            }
        }
        // Called on the very same UI thread that admits new strips, after Setup has
        // staged the replacement. A notification arriving during launch vetoes exit.
        internal int AcceptInstaller(int pid)
        {
            if (disposed || State != UpdateState.Starting || worker == null || worker.Id != pid || worker.HasExited) return 0;
            if (!idle()) return 2;
            HandedOff = true;
            return 1;
        }
        public void Dispose()
        {
            disposed = true; generation++;
            timer.Dispose();
            if (job != null) job.Cancel();
            if (worker != null) worker.Dispose(); // never terminate an accepted handoff
            feed.Dispose();
        }
    }
}
