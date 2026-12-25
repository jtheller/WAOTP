using System;
using System.Threading.Tasks;
using System.Windows.Forms;
using Windows.UI.Notifications.Management;

namespace JTWorks.CodeStrip
{
    internal interface INotificationSession : IDisposable
    {
        Task StartAsync();
    }

    // One owner for the lifetime of the tray. A new session after a failure
    // gets a fresh toast cursor; while access is denied we only check permission.
    internal sealed class ListenerLifetime : IDisposable
    {
        private readonly Timer retry;
        private readonly Func<UserNotificationListenerAccessStatus> access;
        private readonly Func<Task<UserNotificationListenerAccessStatus>> request;
        private readonly Func<Action<Exception>, INotificationSession> open;
        private readonly Action<Exception> report; // null means the session is listening
        private INotificationSession active;
        private bool asked, disposed;
        internal bool Starting { get; private set; }

        internal ListenerLifetime(Control ui, Action<string, bool> onCode, Action<Exception> report)
            : this(new Timer { Interval = 15000 }, () => UserNotificationListener.Current.GetAccessStatus(),
                NotificationMonitor.RequestAccessAsync, fault => new NotificationMonitor(ui, onCode, fault), report) { }

        internal ListenerLifetime(Control ui, Action<string, bool, string, string> onCode, Func<string, bool> isMuted, Action<Exception> report)
            : this(ui, onCode, isMuted, null, report) { }

        internal ListenerLifetime(Control ui, Action<string, bool, string, string> onCode, Func<string, bool> isMuted, CheckLog checkLog, Action<Exception> report)
            : this(new Timer { Interval = 15000 }, () => UserNotificationListener.Current.GetAccessStatus(),
                NotificationMonitor.RequestAccessAsync, fault => new NotificationMonitor(ui, onCode, isMuted, checkLog, fault), report) { }

        internal ListenerLifetime(Timer retry, Func<UserNotificationListenerAccessStatus> access,
            Func<Task<UserNotificationListenerAccessStatus>> request, Func<Action<Exception>, INotificationSession> open,
            Action<Exception> report)
        {
            this.retry = retry; this.access = access; this.request = request; this.open = open; this.report = report;
            retry.Tick += async delegate { await StartAsync(); };
        }

        // Called on the tray's STA thread. Overlapping ticks must never create
        // a second subscription or open another consent dialog.
        internal async Task StartAsync()
        {
            if (disposed || Starting || active != null) return;
            retry.Stop();
            Starting = true;
            INotificationSession session = null;
            try
            {
                var state = access();
                if (state == UserNotificationListenerAccessStatus.Unspecified && !asked)
                {
                    asked = true;
                    state = await request();
                }
                if (disposed) return;
                if (state != UserNotificationListenerAccessStatus.Allowed) { Failed(new UnauthorizedAccessException()); return; }
                session = open(ex => { if (session != null && active == session && !disposed) Failed(ex); });
                active = session;
                await session.StartAsync();
                if (active == session && !disposed) report(null);
            }
            catch (Exception ex) { if (active == session && !disposed) Failed(ex); }
            finally { Starting = false; }
        }

        private void Failed(Exception error)
        {
            CloseSession();
            report(error);
            if (!disposed) retry.Start();
        }

        private void CloseSession()
        {
            var session = active;
            active = null;
            if (session != null) session.Dispose();
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            retry.Dispose();
            CloseSession();
        }
    }
}
