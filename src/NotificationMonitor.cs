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
            internal string Digest;
            internal UserNotification Item;
            internal Snapshot(uint id, DateTimeOffset time, string[] text, UserNotification item)
            {
                Id = id; Time = time; Text = text; Item = item;
                Digest = HashLines(text);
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
        private readonly Control ui;
        private readonly Action<string, bool, string, string> onCode;
        private readonly Func<string, bool> isMuted;
        private readonly Action<Exception> onFault;
        private readonly Timer poll = new Timer();
        private UserNotificationListener listener;
        private ToastCursor cursor;
        private bool subscribed, reading, again;
        private volatile bool stopped;
        private int posted;

        internal NotificationMonitor(Control ui, Action<string, bool> onCode, Action<Exception> onFault)
            : this(ui, (code, copyOnly, appId, appName) => onCode(code, copyOnly), null, onFault) { }

        internal NotificationMonitor(Control ui, Action<string, bool, string, string> onCode, Func<string, bool> isMuted, Action<Exception> onFault)
        {
            this.ui = ui;
            this.onCode = onCode;
            this.isMuted = isMuted;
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
            cursor = new ToastCursor(DateTimeOffset.UtcNow);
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
                    if (visual == null) continue;
                    var binding = visual.GetBinding(KnownNotificationBindings.ToastGeneric);
                    var lines = binding != null ? binding.GetTextElements().Select(t => t.Text)
                        : visual.Bindings.SelectMany(b => b.GetTextElements()).Select(t => t.Text);
                    snapshots.Add(new Snapshot(item.Id, item.CreationTime, lines.ToArray(), item));
                }
                catch (Exception ex)
                {
                    // A dismissed or malformed toast should not stop other senders.
                    if (ex is ArgumentException || ex is COMException || ex.HResult == unchecked((int)0x80070490)) continue;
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
            // expensive AppInfo metadata and run inference only for new/changed toasts.
            foreach (var snapshot in cursor.Advance(snapshots,n=>n.Id,n=>n.Time,n=>n.Digest).OrderBy(n=>n.Time))
            {
                if (stopped) return;
                string appId, appName;
                ReadAppInfo(snapshot.Item, out appId, out appName);
                if (isMuted != null && isMuted(appId)) continue;
                bool copyOnly=false;
                string code=await Task.Run(() => CodeReader.Extract(snapshot.Text,out copyOnly));
                if (stopped) return;
                if (code != null && cursor.Accept(snapshot.Id,Hash(code))) { CheckAccess(); onCode(code, copyOnly, appId, appName); }
            }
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
