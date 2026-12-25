using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace JTWorks.CodeStrip
{
    internal enum CandidateRole { Unmarked, RequiresInstruction, Reference }
    internal enum CandidateKind { Digits, Mixed, GroupedBlocks, Alpha, Phrase }

    internal sealed class Candidate
    {
        internal int Start, End;
        internal string Value, Raw;
        internal CandidateKind Kind;
        internal CandidateRole Role;
        internal bool IsAssignedField;
        internal bool IsAccountCredential;
        internal bool IsNamedCredentialQuote;
        internal bool IsPhrase;
        internal bool IsDateLike;
        internal bool IsOnOwnLine;
        internal bool IsHeading;
        internal bool IsUpper;
        internal bool IsOpaque;
        internal bool IsTitleWord;
        internal bool IsPrompted;
        internal bool IsDisplaySlot;
        internal bool NearHint;
        internal bool HasAlternative;
        internal string AlternativeValue;
        internal int StructuralScore;
        internal double SemanticScore;
    }

    internal sealed class MessageAnalysis
    {
        private struct DetailRange { internal int LabelStart, AtomEnd, ClauseStop; }
        private sealed class QuoteValue { internal int Start, End; internal string Text; internal bool Assigned; }

        private readonly List<DetailRange> details = new List<DetailRange>();
        private readonly List<QuoteValue> quotedValues = new List<QuoteValue>();
        private QuoteValue[] quoteOwner;
        private bool[] quoteExcluded;
        private LexicalModel.Document document;

        internal readonly string Text;
        internal readonly bool CopyOnly;
        internal readonly bool NeedsDomainRepeat;
        internal readonly string DomainCode;
        internal readonly bool HasRedaction;
        internal readonly bool HasDetails;
        internal readonly bool LocalIntent;
        internal bool HasAuthIntent;
        internal readonly bool HasVisibleNoise;
        internal readonly bool HasCodeNoun;
        internal readonly bool HasSupportingText;
        internal readonly HashSet<int> CredentialSlots = new HashSet<int>();
        internal readonly HashSet<int> GenericCredentialSlots = new HashSet<int>();
        internal readonly HashSet<int> AccountSlots = new HashSet<int>();
        internal readonly List<Match> Hints = new List<Match>();
        internal readonly List<Candidate> Candidates = new List<Candidate>();

        internal static MessageAnalysis Analyze(IEnumerable<string> elements)
        {
            string joined = JoinElements(elements);
            bool copyOnly, needsRepeat;
            string domainCode = ReadDomainTail(ref joined, out copyOnly, out needsRepeat);
            string normalized;
            try { normalized = Normalize(joined); }
            catch (ArgumentException) { return null; } // Truncated surrogate pair.
            return new MessageAnalysis(normalized, copyOnly, needsRepeat, domainCode);
        }

        private MessageAnalysis(string text, bool copyOnly, bool needsRepeat, string domainCode)
        {
            Text = text;
            CopyOnly = copyOnly;
            NeedsDomainRepeat = needsRepeat;
            DomainCode = domainCode;
            HasRedaction = text.IndexOf("••", StringComparison.Ordinal) >= 0;
            if (text.Length == 0) return;

            ScanFields();
            HasDetails = details.Count > 0;
            ScanQuotes();
            LocalIntent = HasUnmaskedMatch(Lexicon.HasLocalAuth, Lexicon.AuthIntentCore, out HasAuthIntent);
            CollectHints();
            HasVisibleNoise = HasUnmaskedMatch(Lexicon.NonAuthMessage);
            HasCodeNoun = HasUnmaskedMatch(Lexicon.CodeNoun);
            HasSupportingText = text.Length <= 240 && !HasDetails && !HasVisibleNoise && HasUnmaskedMatch(Lexicon.SupportingText);
            CollectParenthesizedSlots();
            ScanCandidates();
        }

        internal LexicalModel.Document Document()
        {
            return document ?? (document = LexicalModel.Local.Value.Read(BuildLanguageText()));
        }

        // ---- Element joining, protocol extraction, normalization ----

        private static string JoinElements(IEnumerable<string> elements)
        {
            var joined = new StringBuilder();
            foreach (string element in elements)
            {
                if (String.IsNullOrWhiteSpace(element)) continue;
                int remaining = 8192 - joined.Length;
                if (remaining <= 1) { joined.Append('…'); break; }
                if (joined.Length != 0) joined.Append('\n');
                int take = Math.Min(element.Length, remaining - 1);
                if (take < element.Length && take > 0 && Char.IsHighSurrogate(element[take - 1])) take--;
                joined.Append(element, 0, take);
                if (take != element.Length) { joined.Append('…'); break; }
            }
            return joined.ToString().Replace("\r\n", "\n").Replace('\r', '\n')
                .Replace(@"\r\n\r\n", "\n\n").Replace(@"\n\n", "\n\n");
        }

        private static string ReadDomainTail(ref string text, out bool copyOnly, out bool needsRepeat)
        {
            var m = Lexicon.DomainTail.Match(text.TrimEnd(' ', '\t', '\n'));
            copyOnly = m.Success;
            needsRepeat = m.Success && m.Groups["flat"].Success;
            if (!m.Success) return null;
            text = text.Substring(0, m.Index);
            string v = m.Groups["v"].Value;
            if (Regex.IsMatch(v, @"^G-[0-9]{6}$")) return v.Substring(2);
            string compact = v.Replace("-", "");
            if (!Lexicon.DomainValue.IsMatch(v) || compact.Length > 16) return null;
            if (Lexicon.IsAllDigits(compact)) return compact.Length <= 10 ? compact : null;
            return v;
        }

        private static string Normalize(string text)
        {
            text = FoldDecimalDigits(text.Normalize(NormalizationForm.FormKC));
            text = Lexicon.Invisible.Replace(text, "");
            text = MaskNoise(text);
            text = Lexicon.Url.Replace(text, "…");
            text = Lexicon.FormattedLength.Replace(text, "…");
            return SeparateJoinedDelivery(text);
        }

        private static string FoldDecimalDigits(string text)
        {
            StringBuilder copy = null;
            int chunk = 0;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] < 128 || CharUnicodeInfo.GetUnicodeCategory(text, i) != UnicodeCategory.DecimalDigitNumber) continue;
                int d = CharUnicodeInfo.GetDecimalDigitValue(text, i);
                if (d < 0 || d > 9) continue;
                if (copy == null) copy = new StringBuilder(text.Length);
                copy.Append(text, chunk, i - chunk).Append((char)('0' + d));
                if (Char.IsSurrogatePair(text, i)) i++;
                chunk = i + 1;
            }
            return copy == null ? text : copy.Append(text, chunk, text.Length - chunk).ToString();
        }

        private static string MaskNoise(string text)
        {
            var h = Lexicon.HashTail.Match(text);
            if (h.Success && (text.IndexOf("<#>", StringComparison.Ordinal) >= 0 ||
                (h.Value.IndexOf('\n') >= 0 && Lexicon.SeparateChannel.IsMatch(text.Substring(0, h.Index)))))
                text = text.Substring(0, h.Index);
            return Lexicon.StaleCode.Replace(Lexicon.Phone.Replace(text, "…"), "…");
        }

        private static string SeparateJoinedDelivery(string text)
        {
            StringBuilder copy = null;
            int consumed = 0;
            foreach (Match run in Lexicon.DigitRun.Matches(text))
            {
                int start = run.Index, end = start + run.Length;
                bool before = start > 0 && Char.IsLetter(text[start - 1]);
                bool after = end < text.Length && Char.IsLetter(text[end]);
                bool gluedAfterLabel = !before && after && Lexicon.GluedTitleWord.IsMatch(text.Substring(end)) &&
                    Lexicon.CredentialPrefix.IsMatch(Left(text, start, 64));
                if ((!before && !after) || (!gluedAfterLabel && (!NamedByFollowingLabel(text, end) ||
                    (before && !EndsAuthAction(text, start, start))))) continue;
                if (copy == null) copy = new StringBuilder(text.Length + 2);
                copy.Append(text, consumed, start - consumed);
                if (before) copy.Append(' ');
                copy.Append(text, start, run.Length);
                if (after) copy.Append(' ');
                consumed = end;
            }
            return copy == null ? text : copy.Append(text, consumed, text.Length - consumed).ToString();
        }

        // ---- Detail field masking via offsets (no '|' buffer mutation) ----

        private bool OverlapsDetailClause(int start, int end)
        {
            int lo = 0, hi = details.Count;
            while (lo < hi) { int mid = (lo + hi) >> 1; if (details[mid].ClauseStop <= start) lo = mid + 1; else hi = mid; }
            return lo < details.Count && details[lo].LabelStart < end;
        }

        private bool IsInsideDetailSpan(int start, int end)
        {
            int lo = 0, hi = details.Count;
            while (lo < hi) { int mid = (lo + hi) >> 1; if (details[mid].ClauseStop <= start) lo = mid + 1; else hi = mid; }
            return lo < details.Count && details[lo].LabelStart < end && start < details[lo].AtomEnd;
        }

        private string BuildLanguageText()
        {
            if (details.Count == 0) return Text;
            var chars = Text.ToCharArray();
            foreach (var d in details)
                for (int i = d.LabelStart; i < d.AtomEnd; i++)
                    if (Char.IsLetterOrDigit(chars[i]) || Char.GetUnicodeCategory(chars[i]) == UnicodeCategory.NonSpacingMark)
                        chars[i] = ' ';
            return new string(chars);
        }

        private string BuildProseMask()
        {
            if (details.Count == 0) return Text;
            var chars = Text.ToCharArray();
            foreach (var d in details)
                for (int i = d.LabelStart; i < d.ClauseStop; i++)
                    if (chars[i] != '\n') chars[i] = ' ';
            return new string(chars);
        }

        private bool HasUnmaskedMatch(Regex rx)
        {
            foreach (Match m in rx.Matches(Text))
                if (!OverlapsDetailClause(m.Index, m.Index + m.Length)) return true;
            return false;
        }

        private bool HasUnmaskedMatch(Func<string, bool> localAuth, Regex coreAuth, out bool anyAuth)
        {
            string unmasked = details.Count == 0 ? Text : BuildProseMask();
            bool local = localAuth(unmasked);
            anyAuth = local || coreAuth.IsMatch(unmasked) || Lexicon.AuthHeading.IsMatch(unmasked);
            return local;
        }

        private bool requiresValue;
        internal bool RequiresValue { get { return requiresValue; } }

        private void ScanFields()
        {
            var labels = Lexicon.Field.Matches(Text);
            for (int i = 0; i < labels.Count; i++)
            {
                var m = labels[i];
                int end = i + 1 == labels.Count ? Text.Length : labels[i + 1].Index;
                int pos = m.Index + m.Length;
                while (pos < end && Char.IsWhiteSpace(Text[pos])) pos++;
                bool account = m.Groups["account"].Success;
                var detail = m.Groups["detail"];
                if (detail.Success && "=#".IndexOf(Text[m.Index + m.Length - 1]) < 0 &&
                    (EndsAuthAction(Text, detail.Index, detail.Index + detail.Length) ||
                     (String.Equals(detail.Value, "account", StringComparison.OrdinalIgnoreCase) &&
                      Lexicon.AccountActionLead.IsMatch(Left(Text, detail.Index, 72))))) continue;
                if (detail.Success || (account && !IsAccountCredential(m, pos, end)))
                {
                    var boundary = Lexicon.FieldBreak.Match(Text, pos, end - pos);
                    int stop = boundary.Success ? boundary.Index : end;
                    var atom = Lexicon.FieldAtom.Match(Text, pos, stop - pos);
                    details.Add(new DetailRange
                    {
                        LabelStart = m.Index,
                        AtomEnd = atom.Success ? atom.Index + atom.Length : pos,
                        ClauseStop = stop
                    });
                    continue;
                }
                bool genericCode = String.Equals(m.Groups["credential"].Value, "code", StringComparison.OrdinalIgnoreCase);
                if (genericCode && Lexicon.NonAuthCodeQualifier.IsMatch(Left(Text, m.Index, 24))) continue;
                while (pos < end && (Char.IsWhiteSpace(Text[pos]) || "([（【「『«„“‘\"'#".IndexOf(Text[pos]) >= 0)) pos++;
                bool proseStatusWord = false;
                if (!account && !m.Groups["separator"].Success && pos < end)
                {
                    var word = Regex.Match(Text.Substring(pos, Math.Min(24, end - pos)), @"\A[A-Za-z]+(?![A-Za-z0-9_-])", RegexOptions.CultureInvariant);
                    if (word.Success && Lexicon.OrdinaryWord.IsMatch(word.Value))
                        proseStatusWord = true;
                }
                if (pos < end && !proseStatusWord)
                {
                    CredentialSlots.Add(pos);
                    if (genericCode) GenericCredentialSlots.Add(pos);
                    if (account) AccountSlots.Add(pos);
                }
                if (account || (!genericCode && m.Groups["separator"].Success && (pos >= end ||
                    !Lexicon.ForwardReference.IsMatch(Text.Substring(pos, Math.Min(28, end - pos))))))
                    requiresValue = true;
            }
        }

        private bool IsAccountCredential(Match label, int pos, int end)
        {
            string before = Left(Text, label.Index, 96);
            if (Lexicon.ReferenceAccount.IsMatch(before)) return false;
            if (label.Groups["delivery"].Success && Lexicon.AddressedToYou.IsMatch(before)) return true;
            foreach (Match prompt in Lexicon.AuthIntentCore.Matches(before))
                if (IsPadding(Text, label.Index - before.Length + prompt.Index + prompt.Length, label.Index)) return true;
            return Lexicon.AccountInstructions.IsMatch(Text.Substring(pos, Math.Min(end - pos, 160)));
        }

        // ---- Quote and calendar context ----

        private void ExcludeQuoteRange(int a, int b)
        {
            if (quoteExcluded == null) quoteExcluded = new bool[Text.Length];
            for (int i = a; i < b; i++) quoteExcluded[i] = true;
        }

        private void ScanQuotes()
        {
            foreach (Match m in Lexicon.Calendar.Matches(Text))
                ExcludeQuoteRange(m.Index, m.Index + m.Length);
            var positions = new List<int>(CredentialSlots);
            positions.Sort();
            foreach (Match m in Lexicon.Quotes.Matches(Text))
            {
                Group g = m.Groups["v"];
                int a = g.Index, b = a + g.Length;
                while (a < b && Char.IsWhiteSpace(Text[a])) a++;
                while (b > a && Char.IsWhiteSpace(Text[b - 1])) b--;
                int inner = positions.BinarySearch(a + 1);
                if (inner < 0) inner = ~inner;
                if (inner < positions.Count && positions[inner] < b) continue;
                if (b - a < 2) continue;

                int end = m.Index + m.Length;
                var copula = Lexicon.Copula.Match(Text, end);
                bool postposed = false;
                if (copula.Success)
                {
                    int at = copula.Index + copula.Length;
                    var label = Lexicon.CredentialHint.Match(Text, at, Math.Min(96, Text.Length - at));
                    postposed = label.Success && label.Index == at && Lexicon.LabelEnd.IsMatch(Text, at + label.Length);
                }
                int from = Math.Max(0, m.Index - 160);
                string left = Text.Substring(from, m.Index - from);
                string right = Text.Substring(end, Math.Min(70, Text.Length - end));
                bool named = Lexicon.NamedBefore.IsMatch(left) || Lexicon.NamedAfter.IsMatch(right);
                bool assigned = CredentialSlots.Contains(a) || postposed;
                if (b - a > 24 || !IsLiteralQuote(Text, a, b))
                {
                    if (named || assigned) ExcludeQuoteRange(a, b);
                    continue;
                }
                Match before = Lexicon.EnterBefore.Match(left);
                Match after = Lexicon.EnterAfter.Match(right);
                Match next = Lexicon.NextLiteral.Match(left);
                bool negated = (before.Success && Lexicon.NegatedBefore.IsMatch(left.Substring(0, before.Index))) ||
                    (after.Success && Lexicon.NegatedAfter.IsMatch(right.Substring(after.Length))) ||
                    (next.Success && Lexicon.NegatedBefore.IsMatch(left.Substring(0, next.Index)));
                bool indicated = next.Success && !negated;
                bool declared = postposed || (indicated && Lexicon.HasAuthIntent(left)) ||
                    (Lexicon.Give.IsMatch(left) && Lexicon.SeparableInput.IsMatch(right) && DeliversLiteral(a, b));
                assigned |= declared;
                string raw = Text.Substring(a, b - a);
                bool compound = (Text[m.Index] == '「' || Text[m.Index] == '『') && Lexicon.NounContinuation.IsMatch(right);
                bool governed = assigned || (!named && !negated && (before.Success || after.Success ||
                    indicated || (!compound && (HasStrongQuoteForm(raw) || DeliversLiteral(a, b)))));
                if (!governed || Lexicon.NoValuePhrase.IsMatch(raw)) { ExcludeQuoteRange(a, b); continue; }
                var qv = new QuoteValue { Start = a, End = b, Text = raw, Assigned = assigned };
                quotedValues.Add(qv);
                if (quoteOwner == null) quoteOwner = new QuoteValue[Text.Length];
                for (int i = a; i < b; i++) quoteOwner[i] = qv;
            }
        }

        private bool DeliversLiteral(int start, int end)
        {
            int leftCount, totalCount;
            double delivery;
            var doc = Document();
            if (!doc.ClauseDelivery(start, end, out leftCount, out totalCount, out delivery)) return false;
            if (leftCount == 0) return delivery >= Math.Log(16);
            if (leftCount == totalCount)
            {
                double span = doc.SpanScore(start, end);
                return delivery >= Math.Log(16) || (delivery >= 0 && span >= 3.5) || (delivery >= -Math.Log(5) && span >= 5.5);
            }
            return delivery >= -Math.Log(2.5) || (delivery >= -Math.Log(6) && doc.SpanScore(start, end) >= 5.5);
        }

        private static bool HasStrongQuoteForm(string raw)
        {
            foreach (Match token in Lexicon.Token.Matches(raw))
            {
                if (token.Index != 0 || token.Length != raw.Length) continue;
                string flat = raw.Replace(" ", "").Replace("-", "");
                if (Lexicon.IsAllDigits(flat) || Lexicon.LooksMixed(flat) || Lexicon.LooksOpaque(flat)) return true;
            }
            int runs = 0, longest = 0, run = 0;
            foreach (char c in raw)
            {
                if (Char.IsDigit(c)) { if (++run == 1) runs++; longest = Math.Max(longest, run); }
                else { if (!Char.IsLetter(c)) return false; run = 0; }
            }
            return runs >= 2 && longest < 4;
        }

        private static bool IsLiteralQuote(string text, int a, int b)
        {
            for (int i = a; i < b; i++)
            {
                var cat = CharUnicodeInfo.GetUnicodeCategory(text, i);
                if (!Char.IsLetterOrDigit(text, i) && cat != UnicodeCategory.NonSpacingMark &&
                    cat != UnicodeCategory.SpacingCombiningMark && text[i] != ' ' && text[i] != '-') return false;
                if (Char.IsSurrogatePair(text, i)) i++;
            }
            return true;
        }

        internal bool IsQuoteMention(int a, int b)
        {
            for (int i = a; i < b; i++)
            {
                var v = quoteOwner == null ? null : quoteOwner[i];
                if (v != null && (v.Start != a || v.End != b)) return true;
                if (quoteExcluded != null && quoteExcluded[i] && (v == null || !v.Assigned)) return true;
            }
            return false;
        }

        internal bool IsAssignedCredentialQuote(int a, int b)
        {
            var v = quoteOwner == null || a < 0 || a >= quoteOwner.Length ? null : quoteOwner[a];
            return v != null && v.Assigned && v.Start == a && v.End == b;
        }

        // ---- Hints, roles, and single-pass candidate scanning ----

        private void CollectHints()
        {
            foreach (Match hint in Lexicon.CredentialHint.Matches(Text))
            {
                if (OverlapsDetailClause(hint.Index, hint.Index + hint.Length)) continue;
                bool generic = hint.Value.Equals("code", StringComparison.OrdinalIgnoreCase);
                if (generic && Lexicon.NonAuthCodeQualifier.IsMatch(Left(Text, hint.Index, 24))) continue;
                if (!generic) HasAuthIntent = true;
                Hints.Add(hint);
            }
        }

        private void CollectParenthesizedSlots()
        {
            if (!HasAuthIntent && HasVisibleNoise) return;
            foreach (Match paren in Lexicon.CodeInParens.Matches(Text))
                if (!OverlapsDetailClause(paren.Index, paren.Index + paren.Length))
                    CredentialSlots.Add(paren.Groups["v"].Index);
        }

        internal CandidateRole RoleAt(int start, int end)
        {
            if (IsQuoteMention(start, end)) return CandidateRole.Reference;
            if (AccountSlots.Contains(start)) return CandidateRole.Unmarked;
            if (IsInsideDetailSpan(start, end)) return CandidateRole.Reference;
            var role = SurroundingRole(start, end);
            if (OverlapsDetailClause(start, end))
                return role == CandidateRole.Unmarked ? CandidateRole.RequiresInstruction : role;
            return role;
        }

        private CandidateRole SurroundingRole(int start, int end)
        {
            string left = Left(Text, start, 96);
            if (Lexicon.Ending.IsMatch(left) || Lexicon.NamedReference.IsMatch(Text, end)) return CandidateRole.Reference;
            var field = Lexicon.OtherField.Match(left);
            if (!field.Success) return CandidateRole.Unmarked;
            if (field.Groups["qualified"].Success || field.Groups["assigned"].Success) return CandidateRole.Reference;

            var noun = field.Groups["noun"];
            bool action = EndsAuthAction(left, noun.Index, noun.Index + noun.Length) ||
                (String.Equals(noun.Value, "account", StringComparison.OrdinalIgnoreCase) &&
                 Lexicon.AccountActionLead.IsMatch(left.Substring(0, noun.Index)));
            int next = end;
            while (next < Text.Length && (Text[next] == ' ' || Text[next] == '\t')) next++;
            if (action && (next == Text.Length || "\n.!?;。！？；".IndexOf(Text[next]) >= 0)) return CandidateRole.Unmarked;

            int line = left.LastIndexOf('\n', noun.Index) + 1;
            if (!action && (field.Groups["colon"].Success || String.IsNullOrWhiteSpace(left.Substring(line, noun.Index - line))))
                return CandidateRole.Reference;
            return NamedByFollowingLabel(Text, end) ? CandidateRole.Unmarked : CandidateRole.RequiresInstruction;
        }

        internal bool InputGoverns(int start, int end)
        {
            if (Lexicon.ValuePrompt.IsMatch(Left(Text, start, 96)) || NamedByFollowingLabel(Text, end) || IsPromptSlot(Text, start))
                return true;
            int from = Math.Max(0, start - 120);
            foreach (Match hint in Lexicon.CredentialHint.Matches(Text.Substring(from, start - from)))
            {
                int after = from + hint.Index + hint.Length;
                if (!Lexicon.NonAuthCodeQualifier.IsMatch(Left(Text, from + hint.Index, 24)) &&
                    Lexicon.QualifiedInput.IsMatch(Text.Substring(after, start - after)))
                    return true;
            }
            return false;
        }

        internal static bool IsPromptSlot(string text, int start)
        {
            int last = start - 1;
            while (last >= 0 && Char.IsWhiteSpace(text[last])) last--;
            if (last < 0 || text[last] != ':') return false;
            int first = last - 1;
            while (first >= 0 && last - first <= 96 && ".!?;|。！？\n".IndexOf(text[first]) < 0) first--;
            string clause = text.Substring(first + 1, last - first - 1);
            return (Lexicon.CodeNoun.IsMatch(clause) || Lexicon.CompoundCode.IsMatch(clause)) &&
                !Lexicon.NonCredentialClause.IsMatch(clause);
        }

        internal static bool IsDisplaySlot(string text, int start, int end)
        {
            int a = start - 1, b = end;
            while (a >= 0 && (text[a] == ' ' || text[a] == '\t')) a--;
            while (b < text.Length && (text[b] == ' ' || text[b] == '\t')) b++;
            return (a < 0 || Lexicon.DisplayEdges.IndexOf(text[a]) >= 0) &&
                (b == text.Length || Lexicon.DisplayEdges.IndexOf(text[b]) >= 0);
        }

        internal bool IsQuantity(int start, int end)
        {
            if (start >= Text.Length || !Char.IsDigit(Text[start])) return false;
            string right = Text.Substring(end, Math.Min(24, Text.Length - end));
            return Lexicon.Units.IsMatch(right) || Lexicon.MoneyAfter.IsMatch(right) ||
                Lexicon.MoneyBefore.IsMatch(Left(Text, start, 12));
        }

        private Candidate AddCandidate(int start, int end, string value, string raw, CandidateKind kind, bool isPhrase)
        {
            var existing = Candidates.Find(c => c.Start == start && c.End == end && c.Value == value);
            if (existing != null) return existing;
            if (Candidates.Count >= 96) return null;
            var cand = new Candidate
            {
                Start = start,
                End = end,
                Value = value,
                Raw = raw,
                Kind = kind,
                IsPhrase = isPhrase,
                IsAssignedField = CredentialSlots.Contains(start),
                IsAccountCredential = AccountSlots.Contains(start),
                IsNamedCredentialQuote = IsAssignedCredentialQuote(start, end),
                Role = RoleAt(start, end)
            };
            Candidates.Add(cand);
            return cand;
        }

        private void ScanCandidates()
        {
            var phrasePositions = new HashSet<int>();
            // 1. Short quoted/marked phrases directly after a credential hint.
            foreach (Match hint in Hints)
            {
                int start = hint.Index + hint.Length;
                string tail = Text.Substring(start, Math.Min(40, Text.Length - start));
                Match phrase = Lexicon.TextCode.Match(tail);
                if (!phrase.Success) continue;
                string value = phrase.Groups["value"].Value.Trim();
                string prefix = tail.Substring(0, phrase.Groups["value"].Index);
                bool quoted = prefix.IndexOfAny("“‘\"'「『【".ToCharArray()) >= 0;
                bool marked = prefix.IndexOfAny(":=为為是".ToCharArray()) >= 0;
                if (value.Length < 2 || !(quoted || marked) || Lexicon.InstructionPrefix.IsMatch(value) ||
                    Lexicon.OrdinaryWord.IsMatch(value) || Regex.IsMatch(value, @"^[0-9 ]+$")) continue;
                if (prefix.Trim() == "【" && phrase.Length < tail.Length && Char.IsLetterOrDigit(tail[phrase.Length])) continue;
                int pos = start + phrase.Groups["value"].Index;
                int end = pos + value.Length;
                if (OverlapsDetailClause(pos, end) || RoleAt(pos, end) == CandidateRole.Reference) continue;
                var c = AddCandidate(pos, end, value, value, CandidateKind.Phrase, true);
                if (c != null)
                {
                    int s = quoted && (marked || !prefix.Contains("【")) ? 140 : 125;
                    c.StructuralScore = Math.Max(c.StructuralScore, s);
                    if (c.IsAssignedField) phrasePositions.Add(pos);
                }
            }

            // 2. Non-ASCII mixed alphanumeric tokens (e.g., Ж7Б2К9).
            foreach (Match m in Lexicon.UnicodeToken.Matches(Text))
            {
                bool nonAscii = false;
                int digitRuns = 0, run = 0, maxDigits = 0;
                for (int i = 0; i < m.Length; i++)
                {
                    char ch = m.Value[i];
                    if (ch > 127) nonAscii = true;
                    bool digit = Char.IsDigit(ch);
                    run = digit ? run + 1 : 0;
                    maxDigits = Math.Max(run, maxDigits);
                    if (digit && run == 1) digitRuns++;
                }
                if (nonAscii && digitRuns >= 2 && maxDigits < 4 && !IsPartOfNumberOrAddress(Text, m))
                    AddCandidate(m.Index, m.Index + m.Length, m.Value, m.Value, CandidateKind.Mixed, false);
            }

            // 3. Standard ASCII / grouped / digit tokens with structural features.
            int firstHint = 0;
            foreach (Match token in Lexicon.Token.Matches(Text))
            {
                string raw = token.Value;
                if (Lexicon.IsoDate.IsMatch(raw) || IsPartOfNumberOrAddress(Text, token)) continue;
                string compact = raw.Replace(" ", "").Replace("-", "");
                bool digits = Lexicon.IsAllDigits(compact);
                bool letters = Lexicon.IsAllAsciiLetters(compact);
                if (compact.Length < 4 || compact.Length > (digits ? 10 : 16)) continue;
                if (letters && Lexicon.OrdinaryWord.IsMatch(raw)) continue;
                int end = token.Index + token.Length;
                bool masked = OverlapsDetailClause(token.Index, end);
                bool inSlot = CredentialSlots.Contains(token.Index);
                if (!inSlot && Lexicon.CurrencyToken.IsMatch(raw)) continue;

                // Evaluate structural shape & neighborhood (skip masked detail tokens for structural score).
                string value = digits ? compact : raw;
                if (raw.StartsWith("G-", StringComparison.Ordinal)) value = raw.Substring(2);
                bool mixed = !digits && !letters && Lexicon.LooksMixed(compact);
                bool upper = letters && Lexicon.IsAllUpper(raw);
                bool opaque = letters && Lexicon.LooksOpaque(compact);
                bool titleWord = letters && Char.IsUpper(raw[0]) && raw.Substring(1) == raw.Substring(1).ToLowerInvariant();
                bool dateLike = digits && Lexicon.LooksLikeDate(compact);
                bool skipSemantic = digits && (Lexicon.Telephone.IsMatch(raw) || InRange(Text, token.Index - 1, "#＃") || InRange(Text, end, "‰％"));

                CandidateKind kind = digits ? CandidateKind.Digits : mixed ? CandidateKind.Mixed : CandidateKind.Alpha;
                bool allowStructural = !masked && !IsQuantity(token.Index, end) &&
                    !(letters && !upper && !opaque && (Regex.IsMatch(Text.Substring(end, Math.Min(24, Text.Length - end)), @"^[ \t]+[a-zA-Z]") ||
                      (token.Index > 0 && Text[token.Index - 1] > 127 && Text[token.Index - 1] < 0x300 && Char.IsLetter(Text[token.Index - 1])))) &&
                    !(AccountSlots.Contains(token.Index) && letters && !opaque && !(upper && compact.Length <= 6)) &&
                    RoleAt(token.Index, end) == CandidateRole.Unmarked;

                // Group 4-char space-separated blocks (e.g., Y4QZ B2XT) in value positions.
                if (allowStructural && HasAuthIntent && raw.Length == 4)
                {
                    int ls = Text.LastIndexOf('\n', token.Index) + 1;
                    int le = Text.IndexOf('\n', end);
                    if (le < 0) le = Text.Length;
                    bool heading = ls == 0 && le < Text.Length;
                    string left = Left(Text, token.Index, 72);
                    bool prompted = Lexicon.ValuePrompt.IsMatch(left);
                    int probeScore = ScoreNearbyHints(token.Index, end, letters, upper, opaque, inSlot && !phrasePositions.Contains(token.Index), ref firstHint);
                    if (probeScore > 0 || prompted || IsPadding(Text, ls, token.Index))
                    {
                        Match grouped = Lexicon.GroupedBlocks.Match(Text, token.Index);
                        if (grouped.Success && !Lexicon.IsoDate.IsMatch(grouped.Value) && !IsPartOfNumberOrAddress(Text, grouped) &&
                            (probeScore > 0 || prompted || (!heading && IsPadding(Text, grouped.Index + grouped.Length, le))))
                        {
                            bool valid = false;
                            foreach (string block in grouped.Value.Split(' '))
                            {
                                if (Lexicon.OrdinaryWord.IsMatch(block)) { valid = false; break; }
                                if (Regex.IsMatch(block, "[A-Z]")) valid = true;
                            }
                            string flat = grouped.Value.Replace(" ", "");
                            if (valid && (Lexicon.LooksMixed(flat) || Lexicon.LooksOpaque(flat)))
                            {
                                var gc = AddCandidate(grouped.Index, grouped.Index + grouped.Length, grouped.Value, grouped.Value, CandidateKind.GroupedBlocks, false);
                                if (gc != null)
                                {
                                    gc.IsAssignedField = inSlot && !phrasePositions.Contains(token.Index);
                                    gc.StructuralScore = Math.Max(gc.StructuralScore, Math.Max(110, probeScore + 2));
                                    gc.IsUpper = true;
                                    gc.IsOpaque = Lexicon.LooksOpaque(flat);
                                }
                                continue;
                            }
                        }
                    }
                }

                bool eligibleSemantic = !skipSemantic && (digits || mixed || (opaque && (upper || Regex.IsMatch(raw, @"[a-z][A-Z].*[a-z][A-Z]"))));
                if (!allowStructural && !eligibleSemantic) continue;

                int structScore = 0;
                int lineStart = 0, lineEnd = Text.Length;
                bool isOnOwnLine = false, isHeading = false, isPrompted = false, isDisplaySlot = false, assignedField = false, nearHint = false, hasAlt = false;
                string altValue = null;

                if (allowStructural)
                {
                    lineStart = Text.LastIndexOf('\n', token.Index) + 1;
                    lineEnd = Text.IndexOf('\n', end);
                    if (lineEnd < 0) lineEnd = Text.Length;
                    isOnOwnLine = IsPadding(Text, lineStart, token.Index) && IsPadding(Text, end, lineEnd);
                    isHeading = lineStart == 0 && lineEnd < Text.Length;
                    isPrompted = Lexicon.ValuePrompt.IsMatch(Left(Text, token.Index, 72));
                    isDisplaySlot = IsDisplaySlot(Text, token.Index, end);
                    assignedField = inSlot && !phrasePositions.Contains(token.Index);

                    structScore = ScoreNearbyHints(token.Index, end, letters, upper, opaque, assignedField, ref firstHint, out nearHint);

                    if (!dateLike && (digits || mixed) && IsPromptSlot(Text, token.Index))
                        structScore = Math.Max(structScore, 109);
                    if (!dateLike && (digits || mixed) && (HasAuthIntent || (HasCodeNoun && !HasVisibleNoise)) && isDisplaySlot)
                        structScore = Math.Max(structScore, 100);
                    if (structScore == 0 && HasAuthIntent && !dateLike)
                    {
                        bool credible = digits || mixed || (opaque && !titleWord) || (upper && (isPrompted || (isOnOwnLine && !isHeading)));
                        if (credible && (compact.Length <= 8 || !digits || isOnOwnLine || isPrompted))
                        {
                            if (isPrompted) structScore = 99;
                            else if (isOnOwnLine) structScore = isHeading ? 84 : 93;
                            else if ((!HasDetails || LocalIntent || (nearHint && !HasVisibleNoise)) &&
                                !(digits && InRange(Text, token.Index - 1, "#＃")) &&
                                ((opaque && upper) || mixed || (digits && (compact.Length >= 5 || LocalIntent))))
                                structScore = 78;
                        }
                    }
                    if (structScore == 0 && !HasDetails && !HasVisibleNoise && !dateLike &&
                        !letters && compact.Length <= 8 && HasSupportingText)
                    {
                        structScore = 40;
                    }
                    if (assignedField)
                    {
                        var alt = Lexicon.Alternative.Match(Text, end);
                        if (alt.Success)
                        {
                            string next = alt.Groups["next"].Value;
                            if (!Lexicon.OrdinaryWord.IsMatch(next) &&
                                ((Lexicon.IsAllDigits(next) && next.Length >= 4 && next.Length <= 10) ||
                                 Lexicon.LooksMixed(next) || Lexicon.LooksOpaque(next) || Lexicon.IsAllUpper(next)))
                            {
                                hasAlt = true;
                                altValue = next;
                            }
                        }
                    }
                }

                // Never feed ordinary unlabelled prose words into semantic scoring or adjacent-alternative checks.
                if (structScore <= 0 && !eligibleSemantic) continue;

                var cand = AddCandidate(token.Index, end, value, raw, kind, false);
                if (cand == null) continue;
                cand.IsDateLike = dateLike;
                cand.IsUpper = upper;
                cand.IsOpaque = opaque;
                cand.IsTitleWord = titleWord;
                if (allowStructural)
                {
                    cand.IsOnOwnLine = isOnOwnLine;
                    cand.IsHeading = isHeading;
                    cand.IsPrompted = isPrompted;
                    cand.IsDisplaySlot = isDisplaySlot;
                    cand.IsAssignedField = assignedField;
                    cand.NearHint = nearHint;
                    cand.StructuralScore = Math.Max(cand.StructuralScore, structScore);
                    if (hasAlt) { cand.HasAlternative = true; cand.AlternativeValue = altValue; }
                }
            }

            // 4. Quoted literals (e.g., “Blue Moon”, 「青い雲」, «شمس زرقاء»).
            foreach (var qv in quotedValues)
                AddCandidate(qv.Start, qv.End, qv.Text, qv.Text, CandidateKind.Phrase, true);

            // 5. Non-ASCII word directly inside a required explicit field slot (e.g., ЛУНА, شمس).
            if (requiresValue)
            {
                foreach (int pos in CredentialSlots)
                {
                    var word = Lexicon.FieldWord.Match(Text, pos);
                    if (word.Success && Regex.IsMatch(word.Value, @"[^\u0000-\u007f]") && !Lexicon.InstructionPrefix.IsMatch(word.Value))
                        AddCandidate(pos, pos + word.Length, word.Value, word.Value, CandidateKind.Phrase, true);
                }
            }
        }

        private int ScoreNearbyHints(int start, int end, bool letters, bool upper, bool opaque, bool assignedField, ref int firstHint)
        {
            bool unused;
            return ScoreNearbyHints(start, end, letters, upper, opaque, assignedField, ref firstHint, out unused);
        }

        private int ScoreNearbyHints(int start, int end, bool letters, bool upper, bool opaque, bool assignedField, ref int firstHint, out bool nearHint)
        {
            nearHint = false;
            int score = assignedField ? 130 : 0;
            while (firstHint < Hints.Count && Hints[firstHint].Index + Hints[firstHint].Length < start - 30) firstHint++;
            for (int i = firstHint; i < Hints.Count && Hints[i].Index <= end + 48; i++)
            {
                Match hint = Hints[i];
                if ((hint.Index < end && hint.Index + hint.Length > start - 30) || (hint.Index >= end && hint.Index <= end + 40))
                    nearHint = true;
                int dist = start - (hint.Index + hint.Length);
                if (dist >= 0 && dist <= 30 && !OverlapsDetailClause(hint.Index + hint.Length, start))
                {
                    string gap = Text.Substring(hint.Index + hint.Length, dist);
                    bool sameLine = gap.IndexOf('\n') < 0;
                    int lineStart = Text.LastIndexOf('\n', start) + 1;
                    int lineEnd = Text.IndexOf('\n', end);
                    if (lineEnd < 0) lineEnd = Text.Length;
                    bool alone = IsPadding(Text, lineStart, start) && IsPadding(Text, end, lineEnd);
                    bool assigned = gap.Trim().Length != 0 && (sameLine || alone);
                    bool suffix = (gap == "'" || gap == "’") && (end == Text.Length || "'’".IndexOf(Text[end]) < 0);
                    if (!suffix && Lexicon.AfterHint.IsMatch(gap) && (sameLine || alone) && (!letters || upper || opaque || assigned))
                        score = Math.Max(score, (sameLine ? 130 : 108) - dist / 4);
                }
                dist = hint.Index - end;
                if (dist >= 0 && dist <= 48 && (!letters || upper || opaque) && !OverlapsDetailClause(end, hint.Index))
                {
                    string gap = Text.Substring(end, dist);
                    var bridge = Lexicon.BeforeHint.Match(gap);
                    if (bridge.Success && (gap.IndexOf('\n') < 0 || bridge.Groups["delivery"].Success))
                        score = Math.Max(score, 120 - dist / 4);
                }
            }
            return score;
        }

        // ---- Static offset helpers ----

        internal static bool EndsAuthAction(string text, int nounStart, int end)
        {
            int start = Math.Max(0, nounStart - 80);
            for (var m = Lexicon.AuthIntentCore.Match(text, start, end - start); m.Success; m = m.NextMatch())
                if (m.Index < nounStart && m.Index + m.Length == end) return true;
            return false;
        }

        internal static bool NamedByFollowingLabel(string text, int end)
        {
            var hint = Lexicon.CredentialHint.Match(text, end, Math.Min(96, text.Length - end));
            return hint.Success && !Lexicon.NonAuthCodeQualifier.IsMatch(Left(text, hint.Index, 24)) &&
                Lexicon.BeforeHint.Match(text.Substring(end, hint.Index - end)).Groups["delivery"].Success;
        }

        internal static bool IsPartOfNumberOrAddress(string text, Match token)
        {
            int left = token.Index - 1, right = token.Index + token.Length;
            if (right < text.Length && (text[right] == '…' || String.CompareOrdinal(text, right, "...", 0, 3) == 0)) return true;
            if (left >= 0 && (text[left] == '…' || (left >= 2 && String.CompareOrdinal(text, left - 2, "...", 0, 3) == 0))) return true;
            if (left >= 0 && "/@+$¥￥".IndexOf(text[left]) >= 0) return true;
            if (right < text.Length && "/@%".IndexOf(text[right]) >= 0) return true;
            if (right < text.Length && Char.IsDigit(text[token.Index]) && Char.IsDigit(text[right - 1]) &&
                Lexicon.StreetAddress.IsMatch(text, right)) return true;
            return (left >= 1 && ".,:/".IndexOf(text[left]) >= 0 && Char.IsDigit(text[left - 1])) ||
                (right + 1 < text.Length && ".:/".IndexOf(text[right]) >= 0 && Char.IsDigit(text[right + 1])) ||
                (right + 3 < text.Length && text[right] == ',' && Char.IsDigit(text[right + 1]) &&
                 Char.IsDigit(text[right + 2]) && Char.IsDigit(text[right + 3]));
        }

        internal static string Left(string text, int end, int limit)
        {
            int length = Math.Min(end, limit);
            return text.Substring(end - length, length);
        }

        private static bool InRange(string t, int i, string set)
        { return i >= 0 && i < t.Length && set.IndexOf(t[i]) >= 0; }

        internal static bool IsPadding(string text, int start, int end)
        {
            for (int i = start; i < end; i++)
                if (!Char.IsWhiteSpace(text[i]) && Lexicon.LinePadding.IndexOf(text[i]) < 0) return false;
            return true;
        }
    }
}
