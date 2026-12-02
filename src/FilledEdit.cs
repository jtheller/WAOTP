using System;
using System.Diagnostics;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Automation.Text;

namespace JTWorks.CodeStrip
{
    // SendInput reports queued keys, not accepted text. Only submit after the
    // provider confirms the code in the original field or its captured OTP cells.
    internal sealed class FilledEdit
    {
        private readonly AutomationElement first;
        private readonly string code;
        private readonly bool single;
        private readonly AutomationElement[] cells;

        private FilledEdit(AutomationElement first, string code)
        {
            this.first = first;
            this.code = code;
            single = !MatchesWholeField(first, code);
            var group = AdjacentEdits(first, code.Length);
            if (group != null && !AllCellsMatch(group, code)) cells = group;
        }

        internal static FilledEdit Observe(AutomationElement first, string code)
        {
            // An unavailable provider may still accept typing. It cannot authorize Enter.
            try { return first.Current.IsPassword ? null : new FilledEdit(first, code); }
            catch (Exception) { return null; }
        }

        private static AutomationElement[] AdjacentEdits(AutomationElement first, int count)
        {
            if (count < 2 || first.Current.ControlType != ControlType.Edit) return null;
            var group = new AutomationElement[count]; group[0] = first;
            for (int i = 1; i < count; i++)
            {
                var next = TreeWalker.ControlViewWalker.GetNextSibling(group[i - 1]);
                if (next == null) return null;
                var p = next.Current;
                if (p.ProcessId != first.Current.ProcessId || p.ControlType != ControlType.Edit || p.IsPassword ||
                    !p.IsEnabled || p.IsOffscreen) return null;
                group[i] = next;
            }
            return group;
        }

        // Make the comparison in UI Automation. Do not fetch a field's Value,
        // a page's text, or the contents of the selection into WAOTP.
        private static bool Exactly(AutomationElement edit, string expected)
        {
            return edit.FindFirst(TreeScope.Element, new PropertyCondition(ValuePattern.ValueProperty, expected)) != null;
        }

        internal static bool MatchesWholeField(AutomationElement edit, string expected)
        {
            if (Exactly(edit, expected)) return true;
            object pattern;
            if (!edit.TryGetCurrentPattern(TextPattern.Pattern, out pattern)) return false;
            var whole = ((TextPattern)pattern).DocumentRange;
            var range = whole.Clone();
            range.MoveEndpointByRange(TextPatternRangeEndpoint.End, whole, TextPatternRangeEndpoint.Start);
            if (range.MoveEndpointByUnit(TextPatternRangeEndpoint.End, TextUnit.Character, expected.Length) != expected.Length ||
                range.CompareEndpoints(TextPatternRangeEndpoint.End, whole, TextPatternRangeEndpoint.End) != 0) return false;
            var match = range.FindText(expected, false, false);
            return match != null && range.Compare(match);
        }

        private static bool AllCellsMatch(AutomationElement[] group, string value)
        {
            for (int i = 0; i < group.Length; i++)
                if (!Exactly(group[i], value[i].ToString())) return false;
            return true;
        }

        internal void Confirm(Func<bool> stillCurrent, Func<AutomationElement, bool> writable, Action enter)
        {
            var wait = Stopwatch.StartNew();
            while (wait.ElapsedMilliseconds < 300 && stillCurrent())
            {
                var focused = AutomationElement.FocusedElement;
                if (focused == null) return;
                bool same = Automation.Compare(first, focused);
                bool last = cells != null && Automation.Compare(cells[cells.Length - 1], focused);
                if (!same && !last && (cells == null || !Array.Exists(cells, e => Automation.Compare(e, focused)))) return;
                if ((same && single && MatchesWholeField(first, code)) || (last && AllCellsMatch(cells, code)))
                {
                    if (!writable(focused)) return;
                    var now = AutomationElement.FocusedElement;
                    if (now != null && Automation.Compare(now, focused) && wait.ElapsedMilliseconds < 300 && stillCurrent()) enter();
                    return; // Never retry Enter.
                }
                Thread.Sleep(15); // Allow the receiving app to process the queued text.
            }
        }
    }
}
