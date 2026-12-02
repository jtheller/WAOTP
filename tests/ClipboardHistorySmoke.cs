using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using HistoryClipboard = Windows.ApplicationModel.DataTransfer.Clipboard;

namespace JTWorks.CodeStrip
{
    // Opt-in on a disposable interactive account. Never clear a user's history
    // to set up a test, or inspect text from a pre-existing clipboard item.
    internal static class ClipboardHistorySmoke
    {
        [DllImport("user32.dll")] private static extern int CountClipboardFormats();
        [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
        [DllImport("user32.dll")] private static extern bool OpenClipboard(IntPtr h);
        [DllImport("user32.dll")] private static extern bool CloseClipboard();
        [DllImport("user32.dll")] private static extern bool EmptyClipboard();

        private static ClipboardHistoryItem[] Items()
        {
            var result = Result(HistoryClipboard.GetHistoryItemsAsync());
            if (result.Status != ClipboardHistoryItemsResultStatus.Success) throw new Exception("History is unavailable.");
            return result.Items.ToArray();
        }
        private static T Result<T>(IAsyncOperation<T> operation)
        {
            var wait = Stopwatch.StartNew();
            while (operation.Status == AsyncStatus.Started)
            {
                if (wait.ElapsedMilliseconds > 3500) { operation.Cancel(); throw new TimeoutException("Clipboard history did not respond."); }
                Application.DoEvents(); Thread.Sleep(10);
            }
            try { return operation.GetResults(); } finally { operation.Close(); }
        }
        private static void Check(bool ok, string error) { if (!ok) throw new Exception(error); }
        private static ClipboardHistoryItem Seed(string text, int count, ref uint sequence)
        {
            var data = new DataPackage(); data.SetText(text);
            Check(HistoryClipboard.SetContentWithOptions(data, new ClipboardContentOptions { IsAllowedInHistory = true, IsRoamable = false }), "Could not seed the fixture.");
            sequence = GetClipboardSequenceNumber();
            for (int i = 0; i < 50; i++)
            {
                var items = Items();
                if (items.Length == count && GetClipboardSequenceNumber() == sequence &&
                    Result(items[0].Content.GetTextAsync()) == text) return items[0];
                Thread.Sleep(50);
            }
            throw new Exception("The synthetic history entry did not arrive.");
        }
        [STAThread] public static int Main()
        {
            var owned = new List<ClipboardHistoryItem>(); uint sequence = 0;
            using (var edit = new TextBox())
            {
                try
                {
                    if (!HistoryClipboard.IsHistoryEnabled() || CountClipboardFormats() != 0 || Items().Length != 0)
                    { Console.Error.WriteLine("Requires an empty live clipboard and empty enabled Win+V history in a disposable account. Nothing was changed."); return 2; }
                    string id = Guid.NewGuid().ToString("N");
                    string older = "WAOTP test A " + id, newest = "WAOTP test B " + id;
                    owned.Add(Seed(older, 1, ref sequence)); owned.Add(Seed(newest, 2, ref sequence));
                    var ids = new[] { owned[1].Id, owned[0].Id };
                    foreach (string otp in new[] { "000821", "VXQKJZMPTR" })
                    {
                        Check(GetClipboardSequenceNumber() == sequence, "Another app copied during the fixture.");
                        CodeClipboard.Write(edit.Handle, otp); sequence = GetClipboardSequenceNumber();
                        edit.Clear(); edit.Paste(); Check(edit.Text == otp, "The live clipboard did not paste the test code.");
                        for (int i = 0; i < 12; i++) { Thread.Sleep(60); Check(Items().Select(x => x.Id).SequenceEqual(ids), "The OTP displaced or reordered a history entry."); }
                    }
                    for (int i = 1; i >= 0; i--)
                    {
                        Check(GetClipboardSequenceNumber() == sequence, "Another app copied during the fixture.");
                        Check(HistoryClipboard.SetHistoryItemAsContent(owned[i]) == SetHistoryItemAsContentStatus.Success, "History selection failed.");
                        sequence = GetClipboardSequenceNumber();
                        edit.Clear(); edit.Paste();
                        Check(edit.Text == (i == 1 ? newest : older), "Selecting a history entry pasted the live OTP or the wrong entry.");
                    }
                    Console.WriteLine("Windows history retained both IDs in order; selecting the newest and older items pasted their original text.");
                    return 0;
                }
                catch (Exception e) { Console.Error.WriteLine(e.Message); return 1; }
                finally
                {
                    if (sequence != 0 && OpenClipboard(edit.Handle))
                    {
                        try { if (GetClipboardSequenceNumber() == sequence) EmptyClipboard(); } finally { CloseClipboard(); }
                    }
                    foreach (var item in owned) HistoryClipboard.DeleteItemFromHistory(item);
                }
            }
        }
    }
}
