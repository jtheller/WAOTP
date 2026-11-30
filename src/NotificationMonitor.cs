using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Windows.Foundation;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;
using Timer = System.Windows.Forms.Timer;

namespace JTWorks.CodeStrip
{
    // Keep only OS notification IDs and timestamps between snapshots.
    internal sealed class ToastCursor
    {
        private readonly long since;
        private Dictionary<uint, long> previous = new Dictionary<uint, long>();
        internal ToastCursor(DateTimeOffset start) { since = start.UtcTicks; }

        internal IEnumerable<T> Advance<T>(IEnumerable<T> items, Func<T, uint> idOf, Func<T, DateTimeOffset> timeOf)
        {
            var current = new Dictionary<uint, long>();
            var added = new List<T>();
            foreach (T item in items)
            {
                uint id = idOf(item);
                long stamp = timeOf(item).UtcTicks, last;
                if (stamp >= since && !current.ContainsKey(id) && (!previous.TryGetValue(id, out last) || last != stamp))
                    added.Add(item);
                current[id] = stamp;
            }
            previous = current;
            return added;
        }
    }

    internal sealed class NotificationMonitor : IDisposable
    {
        private readonly Control ui;
        private readonly Action<string> onCode;
        private readonly Action<Exception> onFault;
        private readonly Timer poll = new Timer();
        private UserNotificationListener listener;
        private ToastCursor cursor;
        private bool subscribed, reading, again;
        private volatile bool stopped;
        private int posted;

        internal NotificationMonitor(Control ui, Action<string> onCode, Action<Exception> onFault)
        {
            this.ui = ui;
            this.onCode = onCode;
            this.onFault = onFault;
            poll.Tick += delegate { Refresh(); };
        }

        // Request permission on the tray's STA thread, which owns the message loop.
        internal async Task StartAsync()
        {
            listener = UserNotificationListener.Current;
            var access = await AsTask(listener.RequestAccessAsync());
            if (stopped) return;
            if (access != UserNotificationListenerAccessStatus.Allowed) throw new UnauthorizedAccessException();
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
            var items = await AsTask(listener.GetNotificationsAsync(NotificationKinds.Toast));
            if (stopped) return;
            CheckAccess(); // Revocation can return an empty snapshot without an exception.
            foreach (var item in cursor.Advance(items, n => n.Id, n => n.CreationTime).OrderBy(n => n.CreationTime))
            {
                string code;
                try
                {
                    var notification = item.Notification;
                    var visual = notification == null ? null : notification.Visual;
                    if (visual == null) continue;
                    var binding = visual.GetBinding(KnownNotificationBindings.ToastGeneric);
                    var lines = binding != null ? binding.GetTextElements().Select(t => t.Text)
                        : visual.Bindings.SelectMany(b => b.GetTextElements()).Select(t => t.Text);
                    code = CodeReader.Extract(lines);
                }
                catch (Exception ex)
                {
                    // A dismissed or malformed toast should not stop other senders.
                    if (ex is ArgumentException || ex is COMException || ex.HResult == unchecked((int)0x80070490)) continue;
                    throw;
                }
                if (code != null) onCode(code);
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
