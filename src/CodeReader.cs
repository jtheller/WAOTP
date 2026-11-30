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
            @"验证码|驗證碼|校验码|校驗碼|校驗代碼|校验代码|認證碼|认证码|(?:动态|動態|登录|登入|安全|确认|確認)(?:口令|码|碼)|一次性(?:口令|密[码碼]|代[码碼])|口令|" +
            @"(?<![a-z0-9])(?:(?:verification|security|confirmation|authentication|login|sign[ -]?in|access|one[ -]time)\s+(?:code|pin|password)|passcode|otp|pin|code)(?![a-z0-9])", IgnoreCase);
        private static readonly Regex NonAuthCode = new Regex(
            @"(?:error|exit|status|zip|postal|area|country|promo|coupon|product|source|order|tracking|reference)[ -]+$", IgnoreCase);
        private static readonly Regex NonAuthMessage = new Regex(
            @"订单|訂單|运单|運單|快递单|快遞單|尾号|尾號|金[额額]|[余餘]額|余额|物流|取件|邮编|郵編|电话|電話|版本|\b(?:order|invoice|tracking|receipt|balance|amount|price|phone|postal|zip|error|version|ticket|promo|coupon)\b", IgnoreCase);
        private static readonly Regex SupportingText = new Regex(
            @"(?:分钟|分鐘|秒)(?:内|內)?有效|请勿(?:向他人)?[泄透]|請勿(?:向他人)?[洩透]|do not share|don.t share|valid for|to (?:verify|sign in|log in)\b", IgnoreCase);
        private static readonly Regex Token = new Regex(
            @"(?<![a-zA-Z0-9_\-])(?:G-[0-9]{6}|[0-9](?: [0-9]){3,7}|[0-9]{2,4}(?:[ \-][0-9]{2,4}){1,2}|[a-zA-Z0-9]{2,5}(?:-[a-zA-Z0-9]{2,5}){1,2}|[a-zA-Z0-9]{4,10})(?![a-zA-Z0-9_\-])");
        private static readonly Regex AfterHint = new Regex(@"^[\s():：=#“‘""'「『【\[-]*(?:(?:(?:for\s+[a-z0-9.-]{1,20}\s+)?is|为|為|是)[\s:：=#“‘""'「『【\[(-]*)?$", IgnoreCase);
        private static readonly Regex BeforeHint = new Regex(
            @"^[\s.,，:：”’""'」』】\])）-]*(?:(?:is\s+(?:your|the)(?:\s+[a-z0-9.-]{1,16})?|是(?:您|你)?的?|为(?:您|你)?的?|為(?:您|你)?的?)\s*)?$", IgnoreCase);
        private static readonly Regex TextCode = new Regex(
            @"\A\s*(?:[:=]|为|為|是|is\b)?\s*(?:[“‘""'「『【](?<value>[\p{IsCJKUnifiedIdeographs}a-zA-Z0-9 ]{2,16})[”’""'」』】]|(?<value>[\p{IsCJKUnifiedIdeographs}]{2,8})(?=[\s,，。.!！;；]|$))", IgnoreCase);
        private static readonly Regex OrdinaryWord = new Regex(@"^(?:code|your|this|that|will|sent|please|valid|expires?|expired|minutes?|seconds?|here|only|never|enter|login|security|verification|password|passcode|email|account)$", IgnoreCase);
        private static readonly Regex Instruction = new Regex(@"^(?:已|请|請|将|將|正在|发送|發送|过期|過期|有效|输入|輸入|无效|無效)");
        private static readonly Regex Date = new Regex(@"^(?:(?:19|20)\d{2}[ -]\d{2}[ -]\d{2}|\d{2}[ -]\d{2}[ -](?:19|20)\d{2})$");
        private static readonly Regex Url = new Regex(@"(?:https?://|www\.)\S+", IgnoreCase);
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
                joined.Append(element, 0, Math.Min(element.Length, remaining - 1));
            }
            string text;
            try { text = joined.ToString().Normalize(NormalizationForm.FormKC); }
            catch (ArgumentException) { return null; } // A truncated surrogate is not usable text.
            text = Url.Replace(Invisible.Replace(text, ""), "…");
            var hints = new List<Match>();
            foreach (Match hint in Hint.Matches(text))
            {
                if (hint.Value.Equals("code", StringComparison.OrdinalIgnoreCase) &&
                    NonAuthCode.IsMatch(text.Substring(Math.Max(0, hint.Index - 15), Math.Min(15, hint.Index)))) continue;
                hints.Add(hint);
            }

            string best = null;
            int bestScore = 0;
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
                if (score > bestScore) { best = value; bestScore = score; }
            }

            bool noise = NonAuthMessage.IsMatch(text);
            bool supporting = text.Length <= 240 && SupportingText.IsMatch(text) && !noise;
            foreach (Match token in Token.Matches(text))
            {
                string raw = token.Value;
                if (Date.IsMatch(raw) || IsPartOfNumberOrAddress(text, token)) continue;
                string compact = raw.Replace(" ", "").Replace("-", "");
                bool digits = Regex.IsMatch(compact, @"^[0-9]+$");
                bool letters = Regex.IsMatch(compact, @"^[a-zA-Z]+$");
                if (compact.Length < 4 || compact.Length > (digits || letters ? 8 : 10)) continue;
                if (letters && OrdinaryWord.IsMatch(raw)) continue;
                string value = digits ? compact : raw;
                if (raw.StartsWith("G-", StringComparison.Ordinal)) value = raw.Substring(2);
                int score = 0;
                foreach (Match hint in hints)
                {
                    int distance = token.Index - (hint.Index + hint.Length);
                    if (distance >= 0 && distance <= 30)
                    {
                        string gap = text.Substring(hint.Index + hint.Length, distance);
                        if (AfterHint.IsMatch(gap) && (!letters || IsUpper(raw) || gap.Contains(":") || gap.Contains("=")))
                            score = Math.Max(score, 130 - distance / 4);
                    }
                    distance = hint.Index - (token.Index + token.Length);
                    if (distance >= 0 && distance <= 48 && (!letters || IsUpper(raw)) &&
                        BeforeHint.IsMatch(text.Substring(token.Index + token.Length, distance)))
                        score = Math.Max(score, 120 - distance / 4);
                }
                if (score == 0 && !letters && !noise && !(digits && LooksLikeDate(compact)))
                {
                    int lineStart = text.LastIndexOf('\n', token.Index) + 1;
                    int lineEnd = text.IndexOf('\n', token.Index + token.Length);
                    if (lineEnd < 0) lineEnd = text.Length;
                    string line = text.Substring(lineStart, lineEnd - lineStart).Trim().Trim('【', '】', '[', ']', '「', '」', '。', '.', '!', '！').Trim();
                    if (line == raw) score = 60;
                    else if (lineEnd - lineStart <= 50 && SenderPrefix.IsMatch(text.Substring(lineStart, token.Index - lineStart)) &&
                        text.Substring(token.Index + token.Length, lineEnd - token.Index - token.Length).Trim(' ', '\r', '.', '。', '!', '！').Length == 0)
                        score = 55;
                    else if (supporting) score = 40;
                }
                if (score <= 0) continue;
                if (!letters) score += digits ? 5 : 3;
                if (score > bestScore) { bestScore = score; best = value; }
            }
            return best;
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
            if (left >= 0 && "/@+$¥￥".IndexOf(text[left]) >= 0) return true;
            if (right < text.Length && "/@%".IndexOf(text[right]) >= 0) return true;
            return (left >= 1 && ".,:/".IndexOf(text[left]) >= 0 && Char.IsDigit(text[left - 1])) ||
                (right + 1 < text.Length && ".:/".IndexOf(text[right]) >= 0 && Char.IsDigit(text[right + 1])) ||
                (right + 3 < text.Length && text[right] == ',' && Char.IsDigit(text[right + 1]) &&
                 Char.IsDigit(text[right + 2]) && Char.IsDigit(text[right + 3]));
        }
    }
}
