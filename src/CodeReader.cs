using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace JTWorks.CodeStrip
{
    internal static class CodeReader
    {
        private const RegexOptions IgnoreCase = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        private static readonly Regex Hint = new Regex(
            @"[验驗][证證](?:[码碼]|代[码碼])|校[验驗](?:代)?[码碼]|[认認][证證][码碼]|(?:[动動][态態]|登[录錄入]|安全|确[认認]|核[实實])(?:口令|[码碼])|(?:一次性|[临臨][时時])(?:口令|密[码碼]|代[码碼])|口令|" +
            @"(?<![a-z0-9])(?:(?:verification|security|confirmation|authentication|log[ -]?in|sign[ -]?in|access|e-?mail|recovery|one[ -]time|2fa|mfa)\s+(?:code|pin|password|passcode)|passcode|otp|pin|code)(?![a-z0-9])", IgnoreCase);
        // Subject and preview need not be adjacent. Require actual authentication
        // intent, not merely a provider name or the unqualified English word "code".
        private static readonly Regex AuthIntent = new Regex(
            @"\b(?:(?:two[ -](?:factor|step)|multi[ -]factor)(?:\s+(?:authentication|verification))?|[2m]fa|2sv|" +
            @"(?:account|identity|device|e-?mail|login|sign[ -]?in)\s+(?:verification|confirmation)|account recovery|verify (?:it['’]s|that it['’]s) you|" +
            @"(?:verify|confirm|authenticate)\s+(?:(?:your|this|the|new)\s+){0,2}(?:e-?mail(?: address)?|identity|account|device|log[ -]?in|sign[ -]?in)|" +
            @"(?:finish|complete|approve)\s+(?:your\s+)?(?:sign[ -]?in|log[ -]?in|signing in|logging in))\b|" +
            @"(?:[验驗][证證]|确[认認])(?:您|你)?的?(?:身份|身分|[邮郵]箱|[账帳賬][号號戶户]|登[录錄入]|[设設][备備])|" +
            @"(?:登[录錄入]|身份|身分|[邮郵]箱|安全|[两兩]步|二步|双重|雙重|多因素|二次)(?:[验驗][证證]|[认認][证證]|[验驗]明)", IgnoreCase);
        private static readonly Regex AuthHeading = new Regex(
            @"(?:^|[|｜—])[ \t]*(?:verification|authentication|identity check|your code|(?:sign[ -]?in|login) (?:request|attempt)|身份核[验驗]|安全校[验驗])[ \t]*[!:：]?[ \t]*$",
            IgnoreCase | RegexOptions.Multiline);
        private static readonly Regex NonAuthCode = new Regex(
            @"(?:error|exit|status|zip|postal|area|country|promo|promotional|discount|coupon|voucher|gift|referral|product|source|order|tracking|reference|qr|bar)[ -]+$", IgnoreCase);
        private static readonly Regex NonAuthMessage = new Regex(
            @"订单|訂單|运单|運單|快递单|快遞單|尾号|尾號|金[额額]|[余餘]額|余额|物流|取件|邮编|郵編|电话|電話|版本|[優优]惠|折扣|[参參]考[编編][号號]|\b(?:order|invoice|tracking|receipt|balance|amount|price|phone|postal|zip|error|version|ticket|reference|promo|coupon|discount|voucher|newsletter|code review|pull request|commit hash|source code|qr code)\b", IgnoreCase);
        private static readonly Regex OtherField = new Regex(
            @"(?:\b(?:order|invoice|tracking|reference|ref|ticket|case|account|customer|user|username|phone|serial|promo|discount|coupon|error|status|postal|zip|version)(?:[ \t]+(?:id|code|no\.?|number|ending in))?|" +
            @"(?:[订訂][单單]|[运運][单單]|[参參]考|工[单單]|客[户戶]|[账帳賬][户戶]|物流|[电電][话話]|尾[号號]|折扣|[优優]惠)(?:[编編][号號]|[号號][码碼]?|[码碼])?)" +
            @"[ \t]*(?:(?:is|为|為|是)[ \t]*)?[:#=\-]?[ \t]*(?:\n[ \t]*)?$", IgnoreCase);
        private static readonly Regex Units = new Regex(@"^[ \t]*(?:(?:seconds?|minutes?|hours?|days?)\b|秒|分[钟鐘]|小[时時])", IgnoreCase);
        private static readonly Regex SupportingText = new Regex(
            @"(?:分钟|分鐘|秒)(?:内|內)?有效|请勿(?:向他人)?[泄透]|請勿(?:向他人)?[洩透]|do not share|don.t share|valid for|to (?:verify|sign in|log in)\b", IgnoreCase);
        private static readonly Regex Token = new Regex(
            @"(?<![a-zA-Z0-9_\-])(?:G-[0-9]{6}|[0-9](?: [0-9]){3,7}|[0-9]{2,4}(?:[ \-][0-9]{2,4}){1,2}|[a-zA-Z0-9]{2,8}(?:-[a-zA-Z0-9]{2,8}){1,2}|[a-zA-Z0-9]{4,16})(?![a-zA-Z0-9_\-])");
        private static readonly Regex AfterHint = new Regex(@"^[\s():：=#“‘""'「『【\[-]*(?:(?:(?:for\s+[a-z0-9.-]{1,20}\s+)?is|below|follows|为|為|是)[\s:：=#“‘""'「『【\[(-]*)?$", IgnoreCase);
        private static readonly Regex BeforeHint = new Regex(
            @"^[\s.,，:：”’""'」』】\])）-]*(?:(?:is\s+(?:your|the)(?:\s+[a-z0-9.-]{1,16})?|是(?:您|你)?的?|为(?:您|你)?的?|為(?:您|你)?的?)\s*)?$", IgnoreCase);
        private static readonly Regex TextCode = new Regex(
            @"\A\s*(?:[:=]|为|為|是|is\b)?\s*(?:[“‘""'「『【](?<value>[\p{IsCJKUnifiedIdeographs}a-zA-Z0-9 ]{2,16})[”’""'」』】]|(?<value>[\p{IsCJKUnifiedIdeographs}]{2,8})(?=[\s,，。.!！;；]|$))", IgnoreCase);
        private static readonly Regex OrdinaryWord = new Regex(
            @"^(?:code|your|this|that|will|sent|please|valid|expires?|expired|minutes?|seconds?|here|only|never|enter|login|security|verification|password|passcode|email|account|" +
            @"verify|confirm|sign[ -]?in|log[ -]?in|recovery|one-time|two-(?:factor|step)|multi-factor|authentication|authorization|confirmation|identity|device|phone|address|number|" +
            @"important|attention|notification|notice|newsletter|support|service|mail|team|message|username|reference|ticket|invoice|order|access|approved|denied|failed|success|successful|" +
            @"required|request(?:ed)?|continue|complete|finish|below|above|following|characters?|letters?|digits?|copy|type|click|link|open|check|use|help|review|hello|thanks|thank|welcome|invalid|incorrect|wrong|missing|hidden|resent|blocked|reset)$", IgnoreCase);
        private static readonly Regex Instruction = new Regex(@"^(?:已|请|請|将|將|正在|发送|發送|过期|過期|有效|输入|輸入|无效|無效)");
        private static readonly Regex Date = new Regex(@"^(?:(?:19|20)\d{2}[ -]\d{2}[ -]\d{2}|\d{2}[ -]\d{2}[ -](?:19|20)\d{2})$");
        private static readonly Regex Url = new Regex(
            @"(?:https?://|www\.)[^\s<>""，。；、]+|(?<![a-z0-9._%+-])[a-z0-9._%+-]+@[a-z0-9.-]+\.[a-z]{2,63}\b|" +
            @"(?<![a-z0-9.-])(?:[a-z0-9-]+\.)+[a-z]{2,63}\b(?:[/?#][^\s<>""，。；、]*)?", IgnoreCase);
        private static readonly Regex ValuePrompt = new Regex(
            @"(?:\b(?:enter|type|use|input|paste|copy)(?:[ \t]+(?:the |these |your )?following(?: (?:characters|letters|sequence))?)?|" +
            @"\b(?:characters|letters|sequence|value)[ \t]+(?:you need[ \t]+)?(?:are|is)|[输輸]入|填[写寫入])[\s:：#=「『""']*$", IgnoreCase);
        private static readonly Regex Grouped = new Regex(@"\G[A-Z0-9]{4}(?: [A-Z0-9]{4}){1,3}(?![a-zA-Z0-9_-])");
        private static readonly Regex FormattedLength = new Regex(@"\b[0-9]{1,2}[- ](?:digits?|letters?|characters?)\b", IgnoreCase);
        private static readonly Regex SenderPrefix = new Regex(@"^\s*(?:【[^】\r\n]{1,24}】|\[[^\]\r\n]{1,24}\]|[a-z\p{IsCJKUnifiedIdeographs}][a-z0-9 .\p{IsCJKUnifiedIdeographs}]{0,20}:|use\b|请输入|請輸入)\s*$", IgnoreCase);
        private static readonly Regex Invisible = new Regex(@"[\u200B-\u200F\u2060\uFEFF]");

        internal static string Extract(IEnumerable<string> elements)
        {
            var joined = new StringBuilder();
            foreach (string element in elements)
            {
                if (String.IsNullOrWhiteSpace(element)) continue;
                int remaining = 8192 - joined.Length;
                if (remaining <= 1) break;
                if (joined.Length != 0) joined.Append('\n');
                int take = Math.Min(element.Length, remaining - 1);
                if (take < element.Length && take > 0 && Char.IsHighSurrogate(element[take - 1])) take--;
                joined.Append(element, 0, take);
            }
            string text;
            try { text = joined.ToString().Normalize(NormalizationForm.FormKC); }
            catch (ArgumentException) { return null; } // A truncated surrogate is not usable text.
            text = FormattedLength.Replace(Url.Replace(Invisible.Replace(text, "").Replace("\r\n", "\n").Replace('\r', '\n'), "…"), "…");
            var hints = new List<Match>();
            bool auth = AuthIntent.IsMatch(text) || AuthHeading.IsMatch(text);
            foreach (Match hint in Hint.Matches(text))
            {
                bool generic = hint.Value.Equals("code", StringComparison.OrdinalIgnoreCase);
                if (generic && NonAuthCode.IsMatch(Left(text, hint.Index, 24))) continue;
                if (!generic) auth = true;
                hints.Add(hint);
            }

            var choice = new Choice();
            // Keep a complete short phrase, but don't mistake a sender tag at the
            // beginning of the body for the code described in the title.
            foreach (Match hint in hints)
            {
                int start = hint.Index + hint.Length;
                string tail = text.Substring(start, Math.Min(40, text.Length - start));
                Match phrase = TextCode.Match(tail);
                if (!phrase.Success) continue;
                string value = phrase.Groups["value"].Value.Trim();
                string prefix = tail.Substring(0, phrase.Groups["value"].Index);
                bool quoted = prefix.IndexOfAny("“‘\"'「『【".ToCharArray()) >= 0;
                bool marked = prefix.IndexOfAny(":=为為是".ToCharArray()) >= 0;
                if (value.Length < 2 || !(quoted || marked) || Instruction.IsMatch(value) ||
                    OrdinaryWord.IsMatch(value) || Regex.IsMatch(value, @"^[0-9 ]+$")) continue;
                if (prefix.Trim() == "【" && phrase.Length < tail.Length &&
                    Char.IsLetterOrDigit(tail[phrase.Length])) continue;
                int score = quoted && (marked || !prefix.Contains("【")) ? 140 : 125;
                choice.Offer(value, score);
            }

            bool noise = NonAuthMessage.IsMatch(text);
            bool supporting = text.Length <= 240 && SupportingText.IsMatch(text) && !noise;
            int firstHint = 0;
            foreach (Match token in Token.Matches(text))
            {
                string raw = token.Value;
                if (Date.IsMatch(raw) || IsPartOfNumberOrAddress(text, token)) continue;
                string compact = raw.Replace(" ", "").Replace("-", "");
                bool digits = Regex.IsMatch(compact, @"^[0-9]+$");
                bool letters = Regex.IsMatch(compact, @"^[a-zA-Z]+$");
                if (compact.Length < 4 || compact.Length > (digits ? 10 : 16)) continue;
                if (letters && OrdinaryWord.IsMatch(raw)) continue;
                int end = token.Index + token.Length;
                string left = Left(text, token.Index, 72);
                if (OtherField.IsMatch(left) || (digits && Units.IsMatch(text.Substring(end, Math.Min(20, text.Length - end))))) continue;
                int lineStart = text.LastIndexOf('\n', token.Index) + 1;
                int lineEnd = text.IndexOf('\n', end);
                if (lineEnd < 0) lineEnd = text.Length;
                bool alone = Padding(text, lineStart, token.Index) && Padding(text, end, lineEnd);
                bool heading = lineStart == 0 && lineEnd < text.Length;
                bool upper = letters && IsUpper(raw);
                bool opaque = letters && LooksOpaque(compact);
                bool prompted = ValuePrompt.IsMatch(left);
                bool mixedShape = !digits && !letters && LooksMixed(compact);
                string value = digits ? compact : raw;
                if (raw.StartsWith("G-", StringComparison.Ordinal)) value = raw.Substring(2);
                int score = 0;
                // Matches are ordered: each token only examines labels near it.
                while (firstHint < hints.Count && hints[firstHint].Index + hints[firstHint].Length < token.Index - 30) firstHint++;
                for (int i = firstHint; i < hints.Count && hints[i].Index <= end + 48; i++)
                {
                    Match hint = hints[i];
                    int distance = token.Index - (hint.Index + hint.Length);
                    if (distance >= 0 && distance <= 30)
                    {
                        string gap = text.Substring(hint.Index + hint.Length, distance);
                        bool sameLine = gap.IndexOf('\n') < 0;
                        bool assigned = gap.Trim().Length != 0 && (sameLine || alone);
                        if (AfterHint.IsMatch(gap) && (sameLine || alone) && (!letters || upper || opaque || assigned))
                            score = Math.Max(score, (sameLine ? 130 : 108) - distance / 4);
                    }
                    distance = hint.Index - end;
                    if (distance >= 0 && distance <= 48 && (!letters || upper || opaque))
                    {
                        string gap = text.Substring(end, distance);
                        // A sender heading before a subject is not its value.
                        if (gap.IndexOf('\n') < 0 && BeforeHint.IsMatch(gap))
                            score = Math.Max(score, 120 - distance / 4);
                    }
                }
                // Mail previews also print small blocks separated by spaces.
                // Only join them in a value position; don't consume prose while
                // tokenizing or return just the first block of a longer code.
                if (auth && raw.Length == 4 && (score > 0 || prompted || Padding(text, lineStart, token.Index)))
                {
                    Match grouped = Grouped.Match(text, token.Index);
                    if (grouped.Success && !Date.IsMatch(grouped.Value) && !IsPartOfNumberOrAddress(text, grouped) &&
                        (score > 0 || prompted || (!heading && Padding(text, grouped.Index + grouped.Length, lineEnd))))
                    {
                        bool good = false;
                        foreach (string block in grouped.Value.Split(' '))
                        {
                            if (OrdinaryWord.IsMatch(block)) { good = false; break; }
                            if (Regex.IsMatch(block, "[A-Z]")) good = true;
                        }
                        string flat = grouped.Value.Replace(" ", "");
                        if (good && (LooksMixed(flat) || LooksOpaque(flat)))
                        { choice.Offer(grouped.Value, Math.Max(110, score + 2)); continue; }
                    }
                }
                bool dateLike = digits && LooksLikeDate(compact);
                if (score == 0 && auth && !dateLike)
                {
                    // The label may be in a different toast element. A short
                    // ordinary word or a sender in the first row isn't evidence.
                    bool credible = digits || mixedShape || opaque || (upper && (prompted || (alone && !heading)));
                    if (credible && (compact.Length <= 8 || !digits || alone || prompted))
                    {
                        if (prompted) score = 99;
                        else if (alone) score = heading ? 84 : 93;
                        else if (opaque || mixedShape || (digits && compact.Length >= 5)) score = 78;
                    }
                }
                if (score == 0 && !noise && !dateLike)
                {
                    bool standaloneShape = letters ? upper && opaque : compact.Length <= (digits ? 8 : 10) &&
                        (!auth || digits || mixedShape);
                    if (standaloneShape && alone) score = heading ? 53 : 60;
                    else if (standaloneShape && lineEnd - lineStart <= 50 && Padding(text, end, lineEnd) &&
                        SenderPrefix.IsMatch(text.Substring(lineStart, token.Index - lineStart))) score = 55;
                    else if (!letters && compact.Length <= 8 && supporting) score = 40;
                }
                if (score <= 0) continue;
                choice.Offer(value, score);
            }
            return choice.Value;
        }

        private sealed class Choice
        {
            private int highest;
            internal string Value { get; private set; }
            internal void Offer(string value, int score)
            {
                if (score > highest) { highest = score; Value = value; }
                else if (score == highest && Value != value) Value = null;
            }
        }

        private static string Left(string text, int end, int limit)
        { int length = Math.Min(end, limit); return text.Substring(end - length, length); }

        private static bool Padding(string text, int start, int end)
        {
            for (int i = start; i < end; i++)
                if (!Char.IsWhiteSpace(text[i]) && "【】[]「」『』()“”‘’\"':：。.!！".IndexOf(text[i]) < 0) return false;
            return true;
        }

        private static bool LooksMixed(string word)
        {
            int digits = 0, changes = 0;
            for (int i = 0; i < word.Length; i++)
            {
                if (Char.IsDigit(word[i])) digits++;
                if (i > 0 && Char.IsDigit(word[i]) != Char.IsDigit(word[i - 1])) changes++;
            }
            return changes >= 2 || digits >= 2;
        }

        // Unlabelled alphabetic strings need a stronger shape than numbers.
        // Explicit labels can still carry real dictionary words such as BLUE.
        private static bool LooksOpaque(string word)
        {
            if (word.Length < 8) return false;
            int mask = 0, distinct = 0, run = 0, longest = 0, rare = 0, vowels = 0;
            foreach (char c in word.ToUpperInvariant())
            {
                if (c < 'A' || c > 'Z') return false;
                int bit = 1 << (c - 'A');
                if ((mask & bit) == 0) { mask |= bit; distinct++; }
                if ("AEIOU".IndexOf(c) >= 0) { vowels++; run = 0; }
                else { longest = Math.Max(longest, ++run); }
                if ("JKQVXZ".IndexOf(c) >= 0) rare++;
            }
            return distinct >= 6 && distinct * 3 >= word.Length * 2 &&
                (longest >= 3 && rare >= 1 || vowels <= 1 && longest >= 4 || rare >= 3);
        }

        private static bool IsUpper(string value) { return value == value.ToUpperInvariant(); }

        private static bool LooksLikeDate(string digits)
        {
            int year;
            if (digits.Length == 4 && Int32.TryParse(digits, out year)) return year >= 1900 && year <= 2099;
            DateTime date;
            return digits.Length == 8 && DateTime.TryParseExact(digits, "yyyyMMdd",
                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out date)
                && date.Year >= 1900 && date.Year <= 2099;
        }

        private static bool IsPartOfNumberOrAddress(string text, Match token)
        {
            int left = token.Index - 1, right = token.Index + token.Length;
            if (right < text.Length && (text[right] == '…' || String.CompareOrdinal(text, right, "...", 0, 3) == 0)) return true;
            if (left >= 0 && (text[left] == '…' || (left >= 2 && String.CompareOrdinal(text, left - 2, "...", 0, 3) == 0))) return true;
            if (left >= 0 && "/@+$¥￥".IndexOf(text[left]) >= 0) return true;
            if (right < text.Length && "/@%".IndexOf(text[right]) >= 0) return true;
            return (left >= 1 && ".,:/".IndexOf(text[left]) >= 0 && Char.IsDigit(text[left - 1])) ||
                (right + 1 < text.Length && ".:/".IndexOf(text[right]) >= 0 && Char.IsDigit(text[right + 1])) ||
                (right + 3 < text.Length && text[right] == ',' && Char.IsDigit(text[right + 1]) &&
                 Char.IsDigit(text[right + 2]) && Char.IsDigit(text[right + 3]));
        }
    }
}
