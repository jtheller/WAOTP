using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using Access = Windows.UI.Notifications.Management.UserNotificationListenerAccessStatus;

namespace JTWorks.CodeStrip
{
    internal static class ListenerLifetimeChecks
    {
        // Drive the actual retry handler without changing Windows permissions or
        // waiting for wall time. A stopped/disposed timer cannot deliver a tick.
        private sealed class Clock : Timer
        {
            internal void TickNow() { if (Enabled) OnTick(EventArgs.Empty); }
        }
        private sealed class Session : INotificationSession
        {
            internal readonly Action<Exception> Fault;
            internal bool Closed;
            internal Session(Action<Exception> fault) { Fault = fault; }
            public Task StartAsync() { return Task.FromResult(true); }
            public void Dispose() { Closed = true; }
        }

        internal static void Run(Action<bool, string> check)
        {
            var clock = new Clock { Interval = 60000 };
            var permission = Access.Denied;
            int prompts = 0;
            var sessions = new List<Session>();
            var reports = new List<Exception>();
            using (var listener = new ListenerLifetime(clock, () => permission,
                () => { prompts++; return Task.FromResult(Access.Unspecified); },
                fault => { var s = new Session(fault); sessions.Add(s); return s; }, reports.Add))
            {
                listener.StartAsync().GetAwaiter().GetResult();
                clock.TickNow();
                check(sessions.Count == 0 && prompts == 0 && clock.Enabled && reports[0] is UnauthorizedAccessException,
                    "denied access never prompts or opens a notification session");
                permission = Access.Allowed;
                clock.TickNow();
                listener.StartAsync().GetAwaiter().GetResult();
                check(sessions.Count == 1 && !clock.Enabled && reports[reports.Count - 1] == null && prompts == 0,
                    "grant in Settings starts exactly one session without user action");
                permission = Access.Denied;
                sessions[0].Fault(new UnauthorizedAccessException());
                clock.TickNow();
                check(sessions[0].Closed && sessions.Count == 1 && clock.Enabled, "revocation closes the active session");
                permission = Access.Allowed;
                clock.TickNow();
                sessions[0].Fault(new IOException());
                check(sessions.Count == 2 && !sessions[1].Closed && !clock.Enabled, "a stale notification fault cannot stop the new session");
                sessions[1].Fault(new IOException());
                clock.TickNow();
                check(sessions.Count == 3 && sessions[1].Closed && !clock.Enabled, "a temporary read failure reconnects automatically");
            }
            clock.TickNow();
            check(sessions[2].Closed && sessions.Count == 3 && !clock.Enabled, "exit releases the subscription and disarms retries");

            // A dismissed consent prompt is not reopened by polling. After a
            // transient failure at sign-in, the first actual prompt is still available.
            clock = new Clock { Interval = 60000 };
            bool serviceReady = false;
            permission = Access.Unspecified;
            prompts = 0; sessions.Clear();
            using (var listener = new ListenerLifetime(clock, () => { if (!serviceReady) throw new IOException(); return permission; },
                () => { prompts++; return Task.FromResult(Access.Unspecified); },
                fault => { var s = new Session(fault); sessions.Add(s); return s; }, reports.Add))
            {
                listener.StartAsync().GetAwaiter().GetResult();
                serviceReady = true; clock.TickNow(); clock.TickNow();
                check(prompts == 1 && sessions.Count == 0 && clock.Enabled, "a dismissed first-run prompt is not repeated");
                permission = Access.Allowed; clock.TickNow();
                check(sessions.Count == 1 && prompts == 1, "grant after dismissal takes effect without restarting");
            }

            var dialog = new TaskCompletionSource<Access>();
            clock = new Clock(); prompts = 0; sessions.Clear(); reports.Clear();
            using (var listener = new ListenerLifetime(clock, () => Access.Unspecified, () => { prompts++; return dialog.Task; },
                fault => { var s = new Session(fault); sessions.Add(s); return s; }, reports.Add))
            {
                var start = listener.StartAsync();
                listener.StartAsync().GetAwaiter().GetResult();
                check(listener.Starting && !start.IsCompleted && prompts == 1, "a pending prompt blocks OTA and concurrent starts");
                listener.Dispose();
                dialog.SetResult(Access.Allowed);
                Application.DoEvents(); // deliver any captured WinForms continuation
                check(start.IsCompleted && !listener.Starting && sessions.Count == 0 && reports.Count == 0 && !clock.Enabled,
                    "a late grant after exit cannot reopen the listener");
            }
        }
    }
}
