using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Windows.ApplicationModel;
using Windows.Foundation;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;
using Timer = System.Windows.Forms.Timer;

namespace JTWorks.CodeStrip
{
    // CreationTime is not a revision: clients can fill in a notification in
    // place. Retain only IDs, timestamps and content digests between snapshots.
    internal sealed class ToastCursor
    {
        private readonly long since;
        private sealed class Revision { internal long Stamp; internal string Digest, Emitted; }
        private Dictionary<uint, Revision> previous = new Dictionary<uint, Revision>();
        internal ToastCursor(DateTimeOffset start) { since = start.UtcTicks; }

        internal IEnumerable<T> Advance<T>(IEnumerable<T> items, Func<T, uint> idOf, Func<T, DateTimeOffset> timeOf, Func<T, string> digestOf)
        {
            var current = new Dictionary<uint, Revision>();
            var added = new List<T>();
            foreach (T item in items)
            {
                uint id = idOf(item);
                if (current.ContainsKey(id)) continue;
                long stamp = timeOf(item).UtcTicks;
                string digest = digestOf(item);
                Revision last;
                bool known = previous.TryGetValue(id, out last);
                bool changed = known && last.Digest != digest;
                if (changed || stamp >= since && (!known || last.Stamp != stamp)) added.Add(item);
                current[id] = new Revision { Stamp = stamp, Digest = digest, Emitted=known && last.Stamp==stamp ? last.Emitted : null };
            }
            previous = current;
            return added;
        }
        internal bool Accept(uint id,string valueDigest)
        {
            Revision revision;
            if(!previous.TryGetValue(id,out revision) || revision.Emitted==valueDigest)return false;
            revision.Emitted=valueDigest;
            return true;
        }
    }

    internal sealed class NotificationMonitor : INotificationSession
    {
        private sealed class Snapshot
        {
            internal uint Id;
            internal DateTimeOffset Time;
            internal string[] Text;
            internal string Binding;
            internal string Digest;
            internal UserNotification Item;
            internal Snapshot(uint id, DateTimeOffset time, string[] text, string binding, bool visualNull, UserNotification item)
            {
                Id = id; Time = time; Text = text; Binding = binding; Item = item;
                Digest = (visualNull ? "visual-null:" : "") + HashLines(text);
            }
        }
        internal static int FallbackIntervalMs(double readMs)
        {
            if (readMs < 100.0) return 1000;
            int scaled = (int)Math.Ceiling(readMs * 5.0 / 500.0) * 500;
            return Math.Min(4000, Math.Max(1000, scaled));
        }
        private static void ReadAppInfo(UserNotification item, out string appId, out string appName)
        {
            appId = null;
            appName = null;
            if (item == null) return;
            AppInfo appInfo;
            try { appInfo = item.AppInfo; }
            catch (Exception ex)
            {
                if (IsMetadataError(ex)) return;
                throw;
            }
            if (appInfo == null) return;
            try { appId = appInfo.AppUserModelId; }
            catch (Exception ex)
            {
                if (!IsMetadataError(ex)) throw;
            }
            try
            {
                var display = appInfo.DisplayInfo;
                if (display != null) appName = display.DisplayName;
            }
            catch (Exception ex)
            {
                if (!IsMetadataError(ex)) throw;
            }
        }
        private static bool IsMetadataError(Exception ex)
        {
            return ex is ArgumentException || ex is COMException || ex is UnauthorizedAccessException ||
                ex is InvalidOperationException || ex is NotSupportedException || ex is NotImplementedException ||
                ex.HResult == unchecked((int)0x80070490) || ex.HResult == unchecked((int)0x80004005);
        }
        internal static string HashLines(string[] lines)
        {
            if (lines == null || lines.Length == 0) return Hash("");
            var sb = new StringBuilder();
            foreach (string line in lines)
            {
                string s = line ?? "";
                sb.Append(s.Length).Append(':').Append(s).Append('\n');
            }
            return Hash(sb.ToString());
        }
        private static string Hash(string text)
        {
            using(var hash=SHA256.Create())return Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(text)));
        }
        private static readonly string AppVersion = typeof(NotificationMonitor).Assembly.GetName().Version.ToString();
        private readonly Control ui;
        private readonly Action<string, bool, string, string> onCode;
        private readonly Func<string, bool> isMuted;
        private readonly CheckLog checkLog;
        private readonly Action<Exception> onFault;
        private readonly HashSet<string> loggedReadErrors = new HashSet<string>();
        private readonly Timer poll = new Timer();
        private UserNotificationListener listener;
        private ToastCursor cursor;
        private DateTimeOffset sessionStart;
        private bool subscribed, reading, again;
        private volatile bool stopped;
        private int posted;

        internal NotificationMonitor(Control ui, Action<string, bool> onCode, Action<Exception> onFault)
            : this(ui, (code, copyOnly, appId, appName) => onCode(code, copyOnly), null, null, onFault) { }

        internal NotificationMonitor(Control ui, Action<string, bool, string, string> onCode, Func<string, bool> isMuted, Action<Exception> onFault)
            : this(ui, onCode, isMuted, null, onFault) { }

        internal NotificationMonitor(Control ui, Action<string, bool, string, string> onCode, Func<string, bool> isMuted, CheckLog checkLog, Action<Exception> onFault)
        {
            this.ui = ui;
            this.onCode = onCode;
            this.isMuted = isMuted;
            this.checkLog = checkLog;
            this.onFault = onFault;
            poll.Tick += delegate { Refresh(); };
        }

        internal static Task<UserNotificationListenerAccessStatus> RequestAccessAsync()
        {
            return AsTask(UserNotificationListener.Current.RequestAccessAsync());
        }

        public async Task StartAsync()
        {
            listener = UserNotificationListener.Current;
            sessionStart = DateTimeOffset.UtcNow;
            cursor = new ToastCursor(sessionStart);
            await ReadAsync();
            if (stopped) return;

            // Some desktop installations allow snapshots but do not implement the event.
            // Both paths use the same permission check and the same snapshot cursor.
            try
            {
                listener.NotificationChanged += Changed;
                subscribed = true;
            }
            catch (Exception ex)
            {
                // .NET Framework projects ERROR_NOT_FOUND as System.Exception on Win10.
                if (ex.HResult != unchecked((int)0x80070490) && !(ex is COMException) &&
                    !(ex is UnauthorizedAccessException) && !(ex is InvalidOperationException) &&
                    !(ex is NotSupportedException) && !(ex is NotImplementedException)) throw;
                CheckAccess();
            }
            poll.Interval = subscribed ? 4000 : 1000;
            poll.Start();
            Refresh(); // Closes the gap between the first snapshot and the subscription.
        }

        private void Changed(UserNotificationListener sender, UserNotificationChangedEventArgs args)
        {
            if (stopped || Interlocked.Exchange(ref posted, 1) != 0) return;
            try
            {
                ui.BeginInvoke((Action)delegate {
                    Interlocked.Exchange(ref posted, 0);
                    Refresh();
                });
            }
            catch (InvalidOperationException) { Interlocked.Exchange(ref posted, 0); } // Form closed.
        }

        private async void Refresh()
        {
            if (stopped) return;
            if (reading) { again = true; return; }
            reading = true;
            try
            {
                do { again = false; await ReadAsync(); } while (again && !stopped);
            }
            catch (Exception ex) { if (!stopped) onFault(ex); }
            finally { reading = false; }
        }

        private void CheckAccess()
        {
            if (listener.GetAccessStatus() != UserNotificationListenerAccessStatus.Allowed)
                throw new UnauthorizedAccessException();
        }

        private async Task ReadAsync()
        {
            CheckAccess();
            var scanSw = System.Diagnostics.Stopwatch.StartNew();
            var items = await AsTask(listener.GetNotificationsAsync(NotificationKinds.Toast));
            if (stopped) return;
            CheckAccess(); // Revocation can return an empty snapshot without an exception.
            var snapshots=new List<Snapshot>();
            foreach (var item in items)
            {
                try
                {
                    var notification = item.Notification;
                    var visual = notification == null ? null : notification.Visual;
                    if (visual == null)
                    {
                        snapshots.Add(new Snapshot(item.Id, item.CreationTime, new string[0], "visual-null", true, item));
                        continue;
                    }
                    var binding = visual.GetBinding(KnownNotificationBindings.ToastGeneric);
                    string bindingName;
                    string[] lines;
                    if (binding != null)
                    {
                        bindingName = "ToastGeneric";
                        lines = binding.GetTextElements().Select(t => t.Text).ToArray();
                    }
                    else
                    {
                        var templates = visual.Bindings.Select(b => String.IsNullOrEmpty(b.Template) ? "unknown" : b.Template).ToArray();
                        bindingName = templates.Length == 0 ? "no-bindings" : "fallback:" + String.Join(",", templates);
                        lines = visual.Bindings.SelectMany(b => b.GetTextElements()).Select(t => t.Text).ToArray();
                    }
                    snapshots.Add(new Snapshot(item.Id, item.CreationTime, lines, bindingName, false, item));
                }
                catch (Exception ex)
                {
                    // A dismissed or malformed toast should not stop other senders.
                    if (ex is ArgumentException || ex is COMException || ex.HResult == unchecked((int)0x80070490))
                    {
                        RecordReadError(item, ex);
                        continue;
                    }
                    throw;
                }
            }
            scanSw.Stop();
            if (!subscribed && poll.Enabled)
            {
                int nextInterval = FallbackIntervalMs(scanSw.Elapsed.TotalMilliseconds);
                if (poll.Interval != nextInterval) poll.Interval = nextInterval;
            }
            // Capture WinRT on its owner thread, including updated bodies. Fetch
            // expensive AppInfo metadata, run inference, and write the rolling
            // check log only for new/changed toasts.
            foreach (var snapshot in cursor.Advance(snapshots,n=>n.Id,n=>n.Time,n=>n.Digest).OrderBy(n=>n.Time))
            {
                if (stopped) return;
                string appId, appName;
                ReadAppInfo(snapshot.Item, out appId, out appName);
                if (isMuted != null && isMuted(appId))
                {
                    RecordCheck(snapshot, appId, appName, true, "muted", null, false, null);
                    continue;
                }
                if (snapshot.Text.Length == 0)
                {
                    RecordCheck(snapshot, appId, appName, false, "empty", null, false, null);
                    continue;
                }
                string[] rawText = snapshot.Text;
                bool copyOnly = false;
                ExtractTrace trace = null;
                string code;
                if (checkLog != null)
                {
                    code = await Task.Run(() => {
                        bool co;
                        ExtractTrace t;
                        string found = CodeReader.Extract(rawText, out co, out t);
                        copyOnly = co;
                        trace = t;
                        return found;
                    });
                }
                else
                {
                    code = await Task.Run(() => CodeReader.Extract(rawText, out copyOnly));
                }
                if (stopped) return;
                bool accepted = false;
                if (code != null)
                {
                    accepted = cursor.Accept(snapshot.Id, Hash(code));
                    if (accepted) { CheckAccess(); onCode(code, copyOnly, appId, appName); }
                }
                RecordCheck(snapshot, appId, appName, false, code == null ? "no-code" : accepted ? "shown" : "duplicate", code, copyOnly, trace);
            }
        }

        private void RecordCheck(Snapshot snapshot, string appId, string appName, bool muted, string outcome, string code, bool copyOnly, ExtractTrace trace)
        {
            if (checkLog == null) return;
            checkLog.Record(new CheckEntry
            {
                CheckedAt = DateTimeOffset.UtcNow,
                Version = AppVersion,
                NotificationId = snapshot.Id,
                CreationTime = snapshot.Time,
                Binding = snapshot.Binding,
                AppId = appId,
                AppName = appName,
                Muted = muted,
                Outcome = outcome,
                Code = code,
                CopyOnly = copyOnly,
                Elements = snapshot.Text,
                Trace = trace
            });
        }

        private void RecordReadError(UserNotification item, Exception ex)
        {
            if (checkLog == null || item == null) return;
            try
            {
                uint id = item.Id;
                DateTimeOffset time = item.CreationTime;
                if (time.UtcTicks < sessionStart.UtcTicks) return;
                string key = id.ToString() + ":" + ex.HResult.ToString("X8");
                if (loggedReadErrors.Count > 256) loggedReadErrors.Clear();
                if (!loggedReadErrors.Add(key)) return;
                string appId, appName;
                ReadAppInfo(item, out appId, out appName);
                checkLog.Record(new CheckEntry
                {
                    CheckedAt = DateTimeOffset.UtcNow,
                    Version = AppVersion,
                    NotificationId = id,
                    CreationTime = time,
                    Binding = "error",
                    AppId = appId,
                    AppName = appName,
                    Muted = false,
                    Outcome = "error",
                    Error = ex.GetType().Name + ":0x" + ex.HResult.ToString("X8")
                });
            }
            catch (Exception) { }
        }

        // The inbox compiler sees the OS's split WinMetadata files. The Framework's
        // GetAwaiter extension instead references the SDK-only merged Windows.winmd.
        private static Task<T> AsTask<T>(IAsyncOperation<T> operation)
        {
            var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            operation.Completed = (op, status) => {
                try
                {
                    if (status == AsyncStatus.Canceled) completion.TrySetCanceled();
                    else completion.TrySetResult(op.GetResults());
                }
                catch (Exception ex) { completion.TrySetException(ex); }
            };
            return completion.Task;
        }

        public void Dispose()
        {
            if (stopped) return;
            stopped = true;
            poll.Dispose();
            if (subscribed)
            {
                try { listener.NotificationChanged -= Changed; }
                catch (COMException) { }
                catch (UnauthorizedAccessException) { }
            }
            cursor = null;
        }
    }
}
