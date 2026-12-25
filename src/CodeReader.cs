using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace JTWorks.CodeStrip
{
    // Lightweight trace recorded for a single CodeReader.Extract call when
    // check logging is enabled. Never alters extraction or scoring decisions.
    internal sealed class ExtractTrace
    {
        internal string Stage;
        internal string Reason;
        internal int NormalizedLength;
        internal string DomainCode;
        internal bool HasAuthIntent;
        internal bool HasDetails;
        internal bool HasSupportingText;
        internal bool HasVisibleNoise;
        internal bool RequiresValue;
        internal bool GenericOnly;
        internal int CandidateCount;
        internal string Fallback;
        internal int FallbackScore;
        internal double? GateScore;
        internal double? GateThreshold;
        internal string BestValue;
        internal double? BestScore;
        internal string SecondValue;
        internal double? SecondScore;
    }

    // Thin, unified OTP extractor over the unidirectional pipeline:
    //   Lexicon -> MessageAnalysis -> LexicalModel (WAC5: Stage A docGate +
    //   Stage B span/delivery/reference) -> arbitration below.
    // Exposes the exact Extract(...) signatures used by NotificationMonitor and tests.
    internal static class CodeReader
    {
        // Log-odds threshold frozen from model/build_wac5.py grouped 5-fold OOF
        // (Rec 94.0%, desktop-negative FPR 5.9% before Stage B).
        private const double GateThreshold = -0.4;
        private static readonly double Log2 = Math.Log(2);
        private static readonly double Log3 = Math.Log(3);

        internal static string Extract(IEnumerable<string> elements)
        {
            bool copyOnly;
            return Extract(elements, out copyOnly);
        }

        internal static string Extract(IEnumerable<string> elements, out bool copyOnly)
        {
            ExtractTrace unused;
            return Extract(elements, out copyOnly, out unused, false);
        }

        internal static string Extract(IEnumerable<string> elements, out bool copyOnly, out ExtractTrace trace)
        {
            return Extract(elements, out copyOnly, out trace, true);
        }

        private static string Extract(IEnumerable<string> elements, out bool copyOnly, out ExtractTrace trace, bool recordTrace)
        {
            copyOnly = false;
            trace = recordTrace ? new ExtractTrace() : null;
            if (elements == null)
            {
                if (trace != null) { trace.Stage = "input"; trace.Reason = "null-input"; }
                return null;
            }
            var msg = MessageAnalysis.Analyze(elements);
            if (msg == null)
            {
                if (trace != null) { trace.Stage = "input"; trace.Reason = "invalid-text"; }
                return null;
            }
            copyOnly = msg.CopyOnly;
            if (trace != null)
            {
                trace.NormalizedLength = msg.Text.Length;
                trace.DomainCode = msg.DomainCode;
                trace.HasAuthIntent = msg.HasAuthIntent;
                trace.HasDetails = msg.HasDetails;
                trace.HasSupportingText = msg.HasSupportingText;
                trace.HasVisibleNoise = msg.HasVisibleNoise;
                trace.RequiresValue = msg.RequiresValue;
                trace.CandidateCount = msg.Candidates.Count;
            }
            if (msg.Text.Length == 0 && msg.DomainCode == null)
            {
                if (trace != null) { trace.Stage = "input"; trace.Reason = "empty"; }
                return null;
            }

            // Stage 1: Resolve structural choices (explicit fields & heuristic fallback).
            var direct = new Choice();
            var fallbackChoice = new Choice();
            bool repeatedDomain = false;
            bool specificBound = false;
            int fallbackScore = 0;
            foreach (var c in msg.Candidates)
            {
                if (msg.DomainCode != null && c.Value == msg.DomainCode && c.StructuralScore > 0)
                    repeatedDomain = true;
                if (c.StructuralScore <= 0) continue;
                if (c.IsAssignedField && !c.IsPhrase)
                {
                    direct.Offer(c.Value, 1);
                    if (c.HasAlternative) direct.Offer(c.AlternativeValue, 1);
                    if (!msg.GenericCredentialSlots.Contains(c.Start)) specificBound = true;
                }
                else if (c.IsAssignedField && c.IsPhrase)
                {
                    direct.Offer(c.Value, 1);
                    if (!msg.GenericCredentialSlots.Contains(c.Start)) specificBound = true;
                }
                if (c.StructuralScore > fallbackScore) fallbackScore = c.StructuralScore;
                fallbackChoice.Offer(c.Value, c.StructuralScore);
            }

            // Stage 2: Origin-bound SMS protocol takes precedence unless contradicted.
            if (msg.DomainCode != null && (!msg.NeedsDomainRepeat || repeatedDomain))
            {
                bool conflict = (direct.HasOffer && direct.Value != msg.DomainCode) ||
                    (fallbackChoice.Labelled && fallbackChoice.Value != msg.DomainCode);
                if (trace != null)
                {
                    trace.Stage = "domain";
                    trace.Reason = conflict ? "domain-conflict" : "domain-bound";
                    trace.Fallback = conflict ? null : msg.DomainCode;
                    trace.FallbackScore = fallbackScore;
                }
                return conflict ? null : msg.DomainCode;
            }

            bool bound = direct.HasOffer;
            bool genericOnly = bound && !specificBound && !msg.HasAuthIntent;
            string fallback = bound || msg.RequiresValue ? direct.Value : fallbackChoice.Value;
            if (trace != null)
            {
                trace.GenericOnly = genericOnly;
                trace.Fallback = fallback;
                trace.FallbackScore = fallbackScore;
            }

            // Origin-bound SMS, explicit non-generic credential assignments
            // (including contradictions), and visibly redacted bodies carry
            // stronger evidence than statistical inference.
            if (msg.CopyOnly || (bound && !genericOnly) || msg.HasRedaction)
            {
                if (trace != null)
                {
                    trace.Stage = "direct";
                    trace.Reason = msg.CopyOnly ? "copy-only" : (bound && !genericOnly) ? "direct-bound" : "redacted";
                }
                return fallback;
            }

            // Stage 3: Two-stage cross-lingual scoring (Stage A docGate + Stage B span/role).
            return Arbitrate(msg, fallback, fallbackScore, genericOnly, trace);
        }

        private static string Arbitrate(MessageAnalysis msg, string fallback, int fallbackScore, bool genericOnly, ExtractTrace trace)
        {
            if (trace != null) trace.Stage = "arbitrate";
            var pool = new List<Candidate>(msg.Candidates.Count);
            foreach (var c in msg.Candidates)
            {
                if (msg.RequiresValue && !msg.CredentialSlots.Contains(c.Start)) continue;
                if (c.Role == CandidateRole.Reference) continue;
                if (msg.IsQuantity(c.Start, c.End)) continue;
                pool.Add(c);
            }
            if (pool.Count == 0 || msg.Candidates.Count >= 96)
            {
                if (trace != null) trace.Reason = pool.Count == 0 ? "no-pool" : "too-many-candidates";
                return genericOnly ? null : fallback;
            }

            var doc = msg.Document();
            // Stage A: Whole-document OTP delivery gate suppresses non-OTP desktop,
            // dev, CI, IM, commerce, and status messages before Stage B fires.
            // Only explicit non-generic credential declarations (score >= 110)
            // bypass a closed gate.
            double gateScore = doc.GateScore();
            bool gateOpen = gateScore >= GateThreshold;
            if (trace != null) { trace.GateScore = gateScore; trace.GateThreshold = GateThreshold; }
            if (!gateOpen && (genericOnly || fallback == null || fallbackScore < 110))
            {
                if (trace != null) trace.Reason = "gate-closed";
                return null;
            }

            // Apply the local reference-role reader uniformly to both inferred and fallback spans.
            var active = new List<Candidate>(pool.Count);
            foreach (var c in pool)
            {
                double rightSpan;
                double spanBefore;
                double precDel = doc.PrecedingDelivery(msg.Text, c.Start, out spanBefore);
                double precCombined = !Double.IsNegativeInfinity(precDel) && precDel >= -Log3 && spanBefore + Math.Min(0, precDel) >= 3.5
                    ? spanBefore + Math.Min(0, precDel) : Double.NegativeInfinity;
                bool usePreceding = (c.End == msg.Text.Length || StartsNewClause(msg.Text, c.End)) && !Double.IsNegativeInfinity(precCombined);
                double followDel = doc.DeliveryAfter(msg.Text, c.End, out rightSpan);
                bool governed = msg.InputGoverns(c.Start, c.End) ||
                    (c.Role == CandidateRole.RequiresInstruction && followDel >= Log2) ||
                    usePreceding;

                if (!governed && !msg.CredentialSlots.Contains(c.Start) && doc.ReferenceScore(c.Start, c.End) >= Log2)
                {
                    if (c.Value == fallback) fallback = null;
                    continue;
                }

                c.SemanticScore = doc.SpanScore(c.Start, c.End) + (msg.RequiresValue ? 4.0 : 0.0);
                if (c.IsNamedCredentialQuote) c.SemanticScore = Math.Max(4.0, c.SemanticScore);
                bool useFollowing = followDel >= Log2 && (c.Role == CandidateRole.RequiresInstruction || StartsNewClause(msg.Text, c.End));
                if (c.Role == CandidateRole.RequiresInstruction && !useFollowing && !usePreceding)
                {
                    c.SemanticScore = Double.NegativeInfinity;
                }
                else if (!c.IsDateLike)
                {
                    if (useFollowing) c.SemanticScore = Math.Max(c.SemanticScore, Math.Max(followDel, rightSpan));
                    if (usePreceding) c.SemanticScore = Math.Max(c.SemanticScore, precCombined);
                }
                active.Add(c);
            }

            if (active.Count == 0)
            {
                if (trace != null) { trace.Fallback = fallback; trace.Reason = "no-active"; }
                return fallback;
            }
            if (!msg.RequiresValue && HasAdjacentAlternatives(msg.Text, active))
            {
                if (trace != null) trace.Reason = "adjacent-alternatives";
                return null;
            }

            Candidate best = null;
            double prior = Double.NegativeInfinity;
            foreach (var c in active)
            {
                if (c.Value == fallback) prior = Math.Max(prior, c.SemanticScore);
                if (best == null || c.SemanticScore > best.SemanticScore) best = c;
            }
            if (best == null)
            {
                if (trace != null) { trace.Fallback = fallback; trace.Reason = "no-best"; }
                return fallback;
            }

            Candidate second = null;
            foreach (var c in active)
                if (c.Value != best.Value && c.SemanticScore > Double.NegativeInfinity && (second == null || c.SemanticScore > second.SemanticScore))
                    second = c;

            if (trace != null)
            {
                trace.Fallback = fallback;
                trace.BestValue = best.Value;
                if (!Double.IsNegativeInfinity(best.SemanticScore) && !Double.IsPositiveInfinity(best.SemanticScore))
                    trace.BestScore = best.SemanticScore;
                if (second != null)
                {
                    trace.SecondValue = second.Value;
                    if (!Double.IsNegativeInfinity(second.SemanticScore) && !Double.IsPositiveInfinity(second.SemanticScore))
                        trace.SecondScore = second.SemanticScore;
                }
            }

            if (fallback == null && second != null && IsCredible(best, 1.25) && IsCredible(second, 1.25))
            {
                if (trace != null) trace.Reason = "ambiguous";
                return null;
            }
            if (best.Value == fallback)
            {
                double floor = fallbackScore <= 78 ? (msg.HasSupportingText && gateOpen ? -4.5 : -1.5) : -6.5;
                if (best.SemanticScore > floor)
                {
                    if (trace != null) trace.Reason = "fallback-kept";
                    return fallback;
                }
                // A sole value directly after a localized credential label (e.g., "…:")
                // must not be vetoed by unrelated footer/boilerplate outside that field.
                if (second == null && !best.IsDateLike && IsDirectCredentialPrompt(msg.Text, best.Start))
                {
                    if (trace != null) trace.Reason = "fallback-direct-prompt";
                    return fallback;
                }
                if (trace != null) trace.Reason = "fallback-vetoed";
                return null;
            }
            if (IsCredible(best, 1.65) && (second == null || best.SemanticScore - second.SemanticScore >= 1.8) &&
                (fallback == null || (!Double.IsNegativeInfinity(prior) && prior <= -2.0 && best.SemanticScore >= 3.5)))
            {
                if (trace != null) trace.Reason = "semantic-accepted";
                return best.Value;
            }
            string finalValue = gateOpen || (!genericOnly && fallbackScore >= 110) ? fallback : null;
            if (trace != null) trace.Reason = finalValue != null ? "fallback-after-reject" : "semantic-rejected";
            return finalValue;
        }

        private static bool IsCredible(Candidate c, double numericThreshold)
        {
            if (c.IsDateLike) return c.SemanticScore >= 5.5;
            foreach (char ch in c.Value)
                if (Char.IsDigit(ch)) return c.SemanticScore >= numericThreshold;
            return c.SemanticScore >= 3.5;
        }

        private static bool StartsNewClause(string text, int end)
        {
            int i = end;
            while (i < text.Length && (text[i] == ' ' || text[i] == '\t')) i++;
            if (i == text.Length) return false;
            char c = text[i];
            return "\n.!?;。！？；".IndexOf(c) >= 0 || Char.IsUpper(c) ||
                (Char.IsLetter(c) && Char.ToUpperInvariant(c) == Char.ToLowerInvariant(c));
        }

        private static readonly Regex PromptBridge = new Regex(@"\A[ \t]*(?:[\p{L}\p{M}]{1,6}[ \t]*)?:\s*\z");
        private static bool IsDirectCredentialPrompt(string text, int at)
        {
            if (!MessageAnalysis.IsPromptSlot(text, at)) return false;
            int from = Math.Max(0, at - 48);
            foreach (Match hint in Lexicon.CredentialHint.Matches(text.Substring(from, at - from)))
            {
                if (hint.Value.Equals("code", StringComparison.OrdinalIgnoreCase) ||
                    Lexicon.NonAuthCodeQualifier.IsMatch(MessageAnalysis.Left(text, from + hint.Index, 24))) continue;
                int end = from + hint.Index + hint.Length;
                if (PromptBridge.IsMatch(text.Substring(end, at - end))) return true;
            }
            return false;
        }

        private static bool HasAdjacentAlternatives(string text, List<Candidate> spans)
        {
            if (spans.Count < 2) return false;
            var sorted = new List<Candidate>(spans);
            sorted.Sort((a, b) => a.Start.CompareTo(b.Start));
            Candidate last = null;
            foreach (var s in sorted)
            {
                if (last != null && last.End < s.Start && last.Value != s.Value &&
                    String.IsNullOrWhiteSpace(text.Substring(last.End, s.Start - last.End))) return true;
                last = s;
            }
            return false;
        }

        private sealed class Choice
        {
            private int highest;
            internal bool HasOffer { get { return highest != 0; } }
            internal bool Labelled { get { return highest >= 110; } }
            internal string Value { get; private set; }
            internal void Offer(string value, int score)
            {
                if (score > highest) { highest = score; Value = value; }
                else if (score == highest && Value != value) Value = null;
            }
        }
    }
}
