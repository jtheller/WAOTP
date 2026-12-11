using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;
using Windows.Data.Xml.Dom;
using Windows.Foundation;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace JTWorks.CodeStrip
{
    // Only local synthetic notifications are inspected. No mail accounts,
    // clipboard writes, autofill or user notification contents are involved.
    internal static class NotificationUpdateSmoke
    {
        private static Task<T> Wait<T>(IAsyncOperation<T> op)
        {
            var done=new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            op.Completed=(o,s)=> {try {done.TrySetResult(o.GetResults());} catch(Exception e){done.TrySetException(e);}};
            return done.Task;
        }
        private static async Task<UserNotification> Find(string sender)
        {
            var all=await Wait(UserNotificationListener.Current.GetNotificationsAsync(NotificationKinds.Toast));
            return all.SingleOrDefault(n=>n.AppInfo.AppUserModelId==sender);
        }
        private static async Task Until(Func<bool> condition)
        {
            for(int i=0;i<100 && !condition();i++)await Task.Delay(100);
            if(!condition())throw new TimeoutException("Updated notification was not delivered.");
        }
        [STAThread] public static int Main()
        {
            Application.EnableVisualStyles();
            if(UserNotificationListener.Current.GetAccessStatus()!=UserNotificationListenerAccessStatus.Allowed)return 2;
            int result=1;
            string id="JTWorks.WAOTP.UpdateTest."+Guid.NewGuid().ToString("N");
            string key=@"Software\Classes\AppUserModelId\"+id;
            using(var ui=new Control())
            using(var app=new ApplicationContext()) {
                ui.CreateControl();
                ui.BeginInvoke((Action)(async delegate {
                    var received=new List<string>();Exception fault=null;
                    using(var monitor=new NotificationMonitor(ui,(code,copy)=>received.Add(code),e=>fault=e)) {
                        try {
                            using(var sender=Registry.CurrentUser.CreateSubKey(key))sender.SetValue("DisplayName","WAOTP notification check");
                            await monitor.StartAsync();
                            var notifier=ToastNotificationManager.CreateToastNotifier(id);
                            var xml=new XmlDocument();
                            xml.LoadXml("<toast><visual><binding template='ToastGeneric'><text>Please verify your email to access Google Cloud</text><text>{body}</text></binding></visual><audio silent='true'/></toast>");
                            var toast=new ToastNotification(xml) {Tag="mail",Group="waotp-check",SuppressPopup=true,ExpirationTime=DateTimeOffset.Now.AddMinutes(2),Data=new NotificationData()};
                            toast.Data.Values["body"]="We received a request to use sample@example.test for Google Cloud. Your one-time verification code is:";
                            toast.Data.SequenceNumber=1;
                            notifier.Show(toast);
                            await Task.Delay(1600);
                            var before=await Find(id);
                            if(before==null)throw new InvalidOperationException("Synthetic notification was not visible to the listener.");
                            if(received.Count!=0)throw new InvalidOperationException("A clipped message invented a code.");
                            var complete=new XmlDocument();
                            complete.LoadXml("<toast><visual><binding template='ToastGeneric'><text>Please verify your email to access Google Cloud</text><text>We received a request to use sample@example.test for Google Cloud. Your one-time verification code is: 4TD8YW. This code expires in a few minutes. If you did not request this code, you can ignore this message. Do not forward or give this code to anyone.</text></binding></visual><audio silent='true'/></toast>");
                            notifier.Show(new ToastNotification(complete) {Tag="mail",Group="waotp-check",SuppressPopup=true,ExpirationTime=DateTimeOffset.Now.AddMinutes(2)});
                            await Until(()=>received.Count>0 || fault!=null);
                            var after=await Find(id);
                            if(after==null)throw new InvalidOperationException("Updated synthetic notification is absent.");
                            await Task.Delay(4800);
                            if(fault!=null)throw fault;
                            if(received.Count!=1 || received[0]!="4TD8YW")throw new InvalidOperationException("Wrong or repeated updated code.");
                            Console.WriteLine("Live notification: clipped preview silent; tag/group replacement delivered exact Google-format code once; repeat polls silent. Same ID: {0}; same creation time: {1}.",before.Id==after.Id,before.CreationTime==after.CreationTime);
                            result=0;
                        }
                        catch(Exception e){Console.Error.WriteLine(e);}
                        finally {
                            ToastNotificationManager.History.Clear(id);
                            Registry.CurrentUser.DeleteSubKeyTree(key,false);
                            app.ExitThread();
                        }
                    }
                }));
                Application.Run(app);
            }
            return result;
        }
    }
}
