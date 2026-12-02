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
        private static void CheckSequence(uint sequence)
        {
            Check(GetClipboardSequenceNumber() == sequence, "Another app copied during the fixture.");
        }
        private static void Seed(string text)
        {
            var data = new DataPackage(); data.SetText(text);
            Check(HistoryClipboard.SetContentWithOptions(data, new ClipboardContentOptions { IsAllowedInHistory = true, IsRoamable = false }), "Could not seed the fixture.");
        }
        private static void ExpectNewEntry(string text, List<ClipboardHistoryItem> owned, uint sequence)
        {
            var previous = owned.Select(x => x.Id).Reverse().ToArray();
            var wait = Stopwatch.StartNew();
            while (wait.ElapsedMilliseconds < 5000)
            {
                var items = Items();
                CheckSequence(sequence);
                if (items.Length == previous.Length + 1 &&
                    !previous.Contains(items[0].Id) && Result(items[0].Content.GetTextAsync()) == text)
                {
                    owned.Add(items[0]);
                    Check(items.Skip(1).Select(x => x.Id).SequenceEqual(previous), "A previous history item was replaced or reordered.");
                    return;
                }
                Application.DoEvents(); Thread.Sleep(50);
            }
            throw new Exception("Windows did not add a separate history entry for the copy.");
        }
        [STAThread] public static int Main()
        {
            var owned = new List<ClipboardHistoryItem>(); uint sequence = 0;
            using (var edit = new TextBox())
            {
                try
                {
                    if (!HistoryClipboard.IsHistoryEnabled())
                    { Console.Error.WriteLine("Win+V history is disabled for the test session. Nothing was changed."); return 2; }
                    if (CountClipboardFormats() != 0 || Items().Length != 0)
                    { Console.Error.WriteLine("Requires an empty live clipboard and empty history in a disposable account. Nothing was changed."); return 2; }
                    string id = Guid.NewGuid().ToString("N");
                    var texts = new[] { "WAOTP test A " + id, "WAOTP test B " + id, "000821", "VXQKJZMPTR" };
                    sequence = GetClipboardSequenceNumber();
                    for (int i = 0; i < texts.Length; ++i)
                    {
                        CheckSequence(sequence);
                        if (i < 2) Seed(texts[i]); else CodeClipboard.Write(edit.Handle, texts[i]);
                        sequence = GetClipboardSequenceNumber();
                        ExpectNewEntry(texts[i], owned, sequence);
                        edit.Clear(); edit.Paste(); Check(edit.Text == texts[i], "The live clipboard pasted the wrong text.");
                    }
                    // Exercise the user's selection: pick the previous normal text
                    // while a code is current, then reselect the codes by their IDs.
                    foreach (int i in new[] { 1, 2, 0, 3 })
                    {
                        CheckSequence(sequence);
                        Check(HistoryClipboard.SetHistoryItemAsContent(owned[i]) == SetHistoryItemAsContentStatus.Success, "History selection failed.");
                        sequence = GetClipboardSequenceNumber();
                        edit.Clear(); edit.Paste();
                        Check(edit.Text == texts[i], "Selecting a history entry pasted the wrong text.");
                    }
                    Console.WriteLine("Win+V added both codes as new items; all four history IDs retained their own pasteable text.");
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
