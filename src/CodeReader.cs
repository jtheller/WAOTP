using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace JTWorks.CodeStrip
{
    internal static class CodeReader
    {
        private const RegexOptions IgnoreCase = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        private const string PaymentLabel =
            @"(?<![a-z0-9])(?:(?:purchase|payment|transaction|card)[\s-]+)?authori[sz]ation[\s-]+(?:password|passcode)(?![a-z0-9])|(?:交易|支付|消[费費])(?:授[权權]|[验驗][证證])(?:密[码碼]|代[码碼]|[码碼])";
        private const string HintPattern =
            @"[验驗][证證](?:[码碼]|代[码碼])|校[验驗](?:代)?[码碼]|[认認][证證][码碼]|授[权權][码碼]|[注註][册冊][码碼]|[动動][态態]密[码碼]|(?:[动動][态態]|登[录錄入]|安全|确[认認]|核[实實])(?:口令|[码碼])|(?:一次性|[临臨][时時])(?:口令|密[码碼]|代[码碼])|口令|" +
            PaymentLabel + "|" + MessageContext.LocalLabel + @"|(?<![a-z0-9])(?:(?:verification|security|confirmation|authentication|log[ -]?in|sign[ -]?in|access|e-?mail|recovery|one[ -]time|3[ -]?d[ -]?secure|2fa|mfa)[\s-]+(?:code|pin|password|passcode)|passcode|otp|pin|code)(?![a-z0-9])";
        private static readonly Regex Hint = new Regex(HintPattern, IgnoreCase);
        // A receipt's descriptive fields are not code candidates, regardless of
        // whether the mail client keeps the table, stacks its cells, or flattens it.
        private const string DetailLabel =
            @"\b(?:merchant(?:[ \t]+(?:name|id|description))?|retailer|vendor|purchase(?:[ \t]+(?:at|amount|description))?|amount|(?:grand[ \t]+)?total|price|currency|" +
            @"(?:transaction|order|invoice|reference|tracking|ticket|customer|account|card)(?:[ \t]+(?:id|number|no\.?|reference|ending(?:[ \t]+in)?|amount|date|time))?|" +
            @"billing[ \t]+address|postal[ \t]+code|zip[ \t]+code|promo[ \t]+code|discount[ \t]+code|approval[ \t]+code|(?:authori[sz]ation|confirmation)[ \t]+number|booking[ \t]+reference|CVV|CVC)\b|" +
            MessageContext.DetailLabel + @"|(?:[软軟]件|[产產]品)授[权權][码碼]|" +
            @"(?:商[户戶家](?:名[称稱]|名|[编編][号號])?|收款方|交易(?:金[额額]|商[户戶]|[对對]方|[编編][号號]|[时時][间間])|金[额額]|[幣币][种種]|[订訂][单單](?:[编編][号號]|[号號])?|卡[号號]|尾[号號])";
        private static readonly Regex Field = new Regex(
            @"(?:\b(?<account>account[ \t]+code)\b[ \t]*(?:(?<delivery>is\b)[ \t]*[:=]?|(?<separator>[:=])|(?=\n|$))|" +
            @"^[ \t]*(?<credential>" + PaymentLabel + @")[ \t]*(?<separator>(?=\n|$))|(?<detail>" + DetailLabel + @")[ \t]*[:=#]|^[ \t]*(?<detail>" + DetailLabel + @")[ \t]*(?=\n|$)|" +
            @"(?<credential>" + MessageContext.LocalLabel + @")[ \t]*(?:\b(?:est|es|é|ist|lautet|är|to|adalah)\b|は|는)[ \t]*[:=]?|" +
            @"(?<credential>" + HintPattern + @")[ \t]*(?:(?<separator>[:=])|(?:\bis\b|是|[为為])[ \t]*[:=]?))",
            IgnoreCase | RegexOptions.Multiline);
        private static readonly Regex AddressedToYou = new Regex(@"\byour[ \t]+(?:[\p{L}\p{N}'’&-]+[ \t]+){0,4}\z", IgnoreCase);
        private static readonly Regex ReferenceAccount = new Regex(
            @"\b(?:billing|ledger|expense|invoice|vendor|merchant|customer|permanent|static|old|previous|expired|revoked)[ \t]+\z", IgnoreCase);
        private static readonly Regex AccountInstructions = new Regex(
            @"\b(?:(?:do not|don['’]t|never)\s+share\b|to\s+(?:sign[ -]?in|log[ -]?in|verify your identity)\b|(?:expires? in|valid for)\s+\d+\s+(?:minutes?|seconds?)\b)", IgnoreCase);
        private static readonly Regex FieldBreak = new Regex(@"[\n;；|｜。!?！？]|\.(?=\s|$)|[,，](?![0-9])|(?<![a-z])(?:enter|type|paste)\b|[请請][输輸]入", IgnoreCase);
        private const string Currency = @"(?:USD|CAD|JPY|EUR|GBP|AUD|NZD|CNY|RMB|HKD|SGD|TWD|KRW|INR|CHF)";
        private static readonly Regex MoneyBefore = new Regex(@"(?:\p{Sc}|\b" + Currency + @")[ \t]*$", IgnoreCase);
        private static readonly Regex MoneyAfter = new Regex(@"^[ \t]*(?:\p{Sc}|" + Currency + @"\b|日元|美元|港元|人民[币幣])", IgnoreCase);
        private static readonly Regex CurrencyToken = new Regex(@"^(?:" + Currency + @"[0-9]+|[0-9]+" + Currency + @")$", IgnoreCase);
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
        internal static bool HasAuthIntent(string text)
        { return AuthIntent.IsMatch(text) || MessageContext.Authentication(text); }
        private static readonly Regex NonAuthCode = new Regex(
            @"(?:error|exit|status|zip|postal|area|country|promo|promotional|discount|coupon|voucher|gift|referral|product|source|order|tracking|reference|qr|bar)[ -]+$", IgnoreCase);
        private static readonly Regex NonAuthMessage = new Regex(
            @"订单|訂單|运单|運單|快递单|快遞單|尾号|尾號|金[额額]|[余餘]額|余额|物流|取件|邮编|郵編|电话|電話|版本|[優优]惠|折扣|[参參]考[编編][号號]|\b(?:order|invoice|tracking|receipt|balance|amount|price|phone|postal|zip|error|version|ticket|reference|promo|coupon|discount|voucher|newsletter|code review|pull request|commit hash|source code|qr code)\b", IgnoreCase);
        private static readonly Regex OtherField = new Regex(
            @"(?<noun>\b(?:order|invoice|tracking|reference|ref|ticket|case|account|customer|user|username|phone|serial|promo|discount|coupon|error|status|postal|zip|version)|" +
            @"[订訂][单單]|[运運][单單]|[参參]考|工[单單]|客[户戶]|[账帳賬][户戶]|物流|[电電][话話]|尾[号號]|折扣|[优優]惠)" +
            @"(?<qualified>[ \t]+(?:id|code|no\.?|number|ending in)|[编編][号號]|[号號][码碼]?|[码碼])?" +
            @"[ \t]*(?:(?<assigned>is|为|為|是)[ \t]*)?(?:(?<colon>:)|(?<assigned>[#=\-]))?\s*\z", IgnoreCase);
        private static readonly Regex Ending = new Regex(@"\b(?:card|account)\s+ending\s+in\s*\z", IgnoreCase);
        private static readonly Regex NamedReference = new Regex(
            @"\G\s*(?:is\s+(?:your|the)\s+|[是为為](?:您|你)?的?)(?:" + DetailLabel + @")(?=[ \t]*(?:[\n.,;!?。；，！？]|\z))", IgnoreCase);
        // A field label and the object of an instruction can end in the same
        // noun. Only an authentication phrase that includes this exact noun
        // can explain it; a subject elsewhere cannot excuse "Account ID: 1234".
        private static bool EndsAuthAction(string text, int nounStart, int end)
        {
            int start = Math.Max(0, nounStart - 80);
            for (var m = AuthIntent.Match(text, start, end - start); m.Success; m = m.NextMatch())
                if (m.Index < nounStart && m.Index + m.Length == end) return true;
            return false;
        }
        private static bool NamedByFollowingLabel(string text, int end)
        {
            var hint = Hint.Match(text, end, Math.Min(96, text.Length - end));
            return hint.Success && !NonAuthCode.IsMatch(Left(text, hint.Index, 24)) &&
                BeforeHint.Match(text.Substring(end, hint.Index - end)).Groups["delivery"].Success;
        }
        internal enum Role { Unmarked, RequiresInstruction, Reference }
        private static readonly Regex QualifiedInput = new Regex(
            @"\A[ \t]+to[ \t]+(?:enter|type|paste|use)\b(?:[ \t]+[a-z][a-z'-]*){0,8}[ \t]+is[ \t]*[:=]?[ \t]*\z", IgnoreCase);
        internal static bool InputGoverns(string text,int start,int end)
        {
            if(ValuePrompt.IsMatch(Left(text,start,96)) || NamedByFollowingLabel(text,end) || MessageContext.PromptSlot(text,start))return true;
            int from=Math.Max(0,start-120);
            foreach(Match hint in Hint.Matches(text.Substring(from,start-from))) {
                int after=from+hint.Index+hint.Length;
                if(!NonAuthCode.IsMatch(Left(text,from+hint.Index,24)) && QualifiedInput.IsMatch(text.Substring(after,start-after)))return true;
            }
            return false;
        }

        // An explicit assignment owns its value. A noun at the end of prose
        // supplies contrary evidence, but does not own the next span.
        private static Role SurroundingRole(string text, int start, int end)
        {
            string left = Left(text, start, 96);
            if (Ending.IsMatch(left) || NamedReference.IsMatch(text, end)) return Role.Reference;
            var field = OtherField.Match(left);
            if (!field.Success) return Role.Unmarked;
            if (field.Groups["qualified"].Success || field.Groups["assigned"].Success) return Role.Reference;

            var noun = field.Groups["noun"];
            bool action = EndsAuthAction(left, noun.Index, noun.Index + noun.Length);
            int next = end;
            while (next < text.Length && (text[next] == ' ' || text[next] == '\t')) next++;
            if (action && (next == text.Length || "\n.!?;。！？；".IndexOf(text[next]) >= 0)) return Role.Unmarked;

            // "About your account / 000123 / is your verification code" names
            // the value on its right. A bare field or assignment remains a reference.
            int line = left.LastIndexOf('\n', noun.Index) + 1;
            if (!action && (field.Groups["colon"].Success || String.IsNullOrWhiteSpace(left.Substring(line, noun.Index - line)))) return Role.Reference;
            return NamedByFollowingLabel(text, end) ? Role.Unmarked : Role.RequiresInstruction;
        }
        private static readonly Regex Units = new Regex(@"^[ \t]*(?:(?:seconds?|minutes?|hours?|days?)\b|秒|分[钟鐘]|小[时時])", IgnoreCase);
        private static readonly Regex SupportingText = new Regex(
            @"(?:分钟|分鐘|秒)(?:内|內)?有效|请勿(?:向他人)?[泄透]|請勿(?:向他人)?[洩透]|do not share|don.t share|valid for|to (?:verify|sign in|log in)\b", IgnoreCase);
        private static readonly Regex Token = new Regex(
            @"(?<![a-zA-Z0-9_\-])(?:G-[0-9]{6}|[0-9](?: [0-9]){3,7}|[0-9]{2,4}(?:[ \-][0-9]{2,4}){1,2}|[a-zA-Z0-9]{2,8}(?:-[a-zA-Z0-9]{2,8}){1,2}|[a-zA-Z0-9]{4,16})(?![a-zA-Z0-9_\-])");
        internal static MatchCollection Tokens(string text) { return Token.Matches(text); }
        private static readonly Regex AfterHint = new Regex(@"^[\s():：=#“‘""'「『【\[-]*(?:(?:(?:for\s+[a-z0-9.-]{1,20}\s+)?is|below|follows|为|為|是)[\s:：=#“‘""'「『【\[(-]*)?$", IgnoreCase);
        private static readonly Regex BeforeHint = new Regex(
            @"^[\s.,，:：”’""'」』】\])）-]*(?:(?<delivery>is\s+(?:your|the)(?:\s+[a-z0-9.-]{1,16})?|[是为為](?:您|你)?(?:本次(?:交易|登录|登錄)?)?的?)\s*)?\z", IgnoreCase);
        private static readonly Regex DigitRun = new Regex(@"(?<![0-9_-])[0-9]{4,10}(?![0-9_-])");
        // Some HTML previews join adjacent text runs without even a space.
        // Only separate digits if the following clause explicitly names them,
        // and any attached prefix is itself a complete authentication prompt.
        private static string SeparateJoinedDelivery(string text)
        {
            StringBuilder copy = null;
            int consumed = 0;
            foreach (Match run in DigitRun.Matches(text))
            {
                int start = run.Index, end = start + run.Length;
                bool before = start > 0 && Char.IsLetter(text[start - 1]);
                bool after = end < text.Length && Char.IsLetter(text[end]);
                if ((!before && !after) || !NamedByFollowingLabel(text, end) ||
                    (before && !EndsAuthAction(text, start, start))) continue;
                if (copy == null) copy = new StringBuilder(text.Length + 2);
                copy.Append(text, consumed, start - consumed);
                if (before) copy.Append(' ');
                copy.Append(text, start, run.Length);
                if (after) copy.Append(' ');
                consumed = end;
            }
            return copy == null ? text : copy.Append(text, consumed, text.Length - consumed).ToString();
        }
        private static readonly Regex TextCode = new Regex(
            @"\A\s*(?:[:=]|为|為|是|is\b)?\s*(?:[“‘""'「『【](?<value>[\p{IsCJKUnifiedIdeographs}a-zA-Z0-9 ]{2,16})[”’""'」』】]|(?<value>[\p{IsCJKUnifiedIdeographs}]{2,8})(?=[\s,，。.!！;；]|$))", IgnoreCase);
        private static readonly Regex OrdinaryWord = new Regex(
            @"^(?:code|your|this|that|will|sent|please|valid|expires?|expired|minutes?|seconds?|here|only|never|enter|login|security|verification|password|passcode|email|account|" +
            @"verify|confirm|sign[ -]?in|log[ -]?in|recovery|one-time|two-(?:factor|step)|multi-factor|authentication|authorization|confirmation|identity|device|phone|address|number|" +
            @"important|attention|notification|notice|newsletter|support|service|mail|team|message|username|reference|ticket|invoice|order|access|approved|denied|failed|success|successful|" +
            @"confidential|private|personal|sensitive|temporary|secret|purchase|payment|merchant|amount|transaction|currency|" +
            @"required|request(?:ed)?|continue|complete|finish|below|above|following|characters?|letters?|digits?|copy|type|click|link|open|check|use|help|review|hello|thanks|thank|welcome|invalid|incorrect|wrong|missing|hidden|resent|blocked|reset)$", IgnoreCase);
        private static readonly Regex Instruction = new Regex(@"^(?:已|请|請|将|將|正在|发送|發送|过期|過期|有效|输入|輸入|无效|無效)");
        internal static bool IsInstruction(string value) { return Instruction.IsMatch(value); }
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
        private static readonly Regex ForwardReference = new Regex(@"^(?:below\b|as follows\b|(?:please )?(?:enter|type|use)\b|如下|[请請][输輸]入)", IgnoreCase);
        private static readonly Regex Alternative = new Regex(@"\G[ \t]*(?:\bor\b|或[者]?)[ \t]*(?<next>[a-z0-9]{4,16})(?![a-z0-9_-])", IgnoreCase);

        private static bool IsAccountCredential(string text, Match label, int pos, int end)
        {
            string before = Left(text, label.Index, 96);
            if (ReferenceAccount.IsMatch(before)) return false;
            if (label.Groups["delivery"].Success && AddressedToYou.IsMatch(before)) return true;
            foreach (Match prompt in AuthIntent.Matches(before))
                if (Padding(before, prompt.Index + prompt.Length, before.Length)) return true;
            return AccountInstructions.IsMatch(text.Substring(pos, Math.Min(end - pos, 160)));
        }

        internal sealed class Fields
        {
            private readonly string source;
            private readonly List<int[]> excluded = new List<int[]>();
            // A displayed ID may be quoted or formatted with digit groups.
            private static readonly Regex FieldAtom = new Regex(@"\G(?:[“‘""'「『«][^”’""'」』»\n]{1,64}[”’""'」』»]|[0-9]{2,4}(?:[ -][0-9]{2,4}){1,2}(?![0-9])|[^\s;|,，。；]+)");
            internal Fields(string text) { source=text; }
            internal readonly HashSet<int> Values = new HashSet<int>();
            internal readonly HashSet<int> AccountCredentials = new HashSet<int>();
            internal LiteralContext Literals;
            private ContextModel.Document document;
            internal ContextModel.Document Document()
            { return document ?? (document=new ContextModel.Document(ContextModel.Local.Value,LanguageText())); }
            internal bool HasDetails, RequiresValue;

            internal string LanguageText()
            {
                if(excluded.Count==0)return source;
                var chars=source.ToCharArray();
                foreach(var field in excluded)
                    for(int i=field[0];i<field[1];i++)
                        if(Char.IsLetterOrDigit(chars[i]) || Char.GetUnicodeCategory(chars[i])==System.Globalization.UnicodeCategory.NonSpacingMark)
                            chars[i]=' ';
                return new string(chars);
            }

            // Preserve offsets so the same validated token can be considered both
            // as a field value and by the ordinary title/body heuristics.
            internal Role At(int start, int end)
            {
                if (Literals.IsMention(start,end)) return Role.Reference;
                if (AccountCredentials.Contains(start)) return Role.Unmarked;
                // Ordered and disjoint, including the field's printed label.
                int lo=0, hi=excluded.Count;
                while (lo<hi) { int mid=(lo+hi)/2; if (excluded[mid][2]<=start) lo=mid+1; else hi=mid; }
                if (lo<excluded.Count && excluded[lo][0]<end) {
                    if (start<excluded[lo][1]) return Role.Reference;
                    var role=SurroundingRole(source,start,end);
                    return role==Role.Unmarked ? Role.RequiresInstruction : role;
                }
                return SurroundingRole(source,start,end);
            }

            internal string Scan()
            {
                string text=source;
                var labels = Field.Matches(text);
                char[] masked = null;
                for (int i = 0; i < labels.Count; i++)
                {
                    var m = labels[i];
                    int end = i + 1 == labels.Count ? text.Length : labels[i + 1].Index;
                    int pos = m.Index + m.Length;
                    while (pos < end && Char.IsWhiteSpace(text[pos])) pos++;
                    // "Account code" can name a ledger field or deliver a secret. Bind
                    // the evidence to this field; a later OTP's warning is not its own.
                    bool account = m.Groups["account"].Success;
                    var detail = m.Groups["detail"];
                    if (detail.Success && "=#".IndexOf(text[m.Index + m.Length - 1]) < 0 &&
                        EndsAuthAction(text, detail.Index, detail.Index + detail.Length)) continue;
                    if (detail.Success || (account && !IsAccountCredential(text, m, pos, end)))
                    {
                        HasDetails = true;
                        if (masked == null) masked = text.ToCharArray();
                        var boundary = FieldBreak.Match(text, pos, end - pos);
                        int stop = boundary.Success ? boundary.Index : end;
                        var atom = FieldAtom.Match(text, pos, stop - pos);
                        excluded.Add(new[] {m.Index, atom.Success ? atom.Index+atom.Length : pos, stop});
                        for (int j = m.Index; j < stop; j++) if (masked[j] != '\n') masked[j] = '|';
                        continue;
                    }
                    if (String.Equals(m.Groups["credential"].Value, "code", StringComparison.OrdinalIgnoreCase) &&
                        NonAuthCode.IsMatch(Left(text, m.Index, 24))) continue;
                    while (pos < end && (Char.IsWhiteSpace(text[pos]) || "([（【「『«„“‘\"'#".IndexOf(text[pos]) >= 0)) pos++;
                    if (pos < end)
                    {
                        Values.Add(pos);
                        if (account) AccountCredentials.Add(pos);
                    }
                    // An empty or clipped explicit field is not an invitation to
                    // pick another number from a receipt. "Code: enter …" is prose.
                    if (account || m.Groups["separator"].Success && (pos >= end ||
                        !ForwardReference.IsMatch(text.Substring(pos, Math.Min(28, end - pos))))) RequiresValue = true;
                }
                Literals=new LiteralContext(source,Values,Hint,Document);
                return masked == null ? text : new string(masked);
            }
        }

        internal static string Extract(IEnumerable<string> elements)
        { bool copyOnly; return Extract(elements, out copyOnly); }

        internal static string Extract(IEnumerable<string> elements, out bool copyOnly)
        {
            copyOnly = false;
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
            string text = joined.ToString().Replace("\r\n", "\n").Replace('\r', '\n')
                .Replace(@"\r\n\r\n", "\n\n").Replace(@"\n\n", "\n\n");
            bool bound; string context; HashSet<int> requiredSlots; Fields fields;
            string fallback=ReadFields(text,out copyOnly,out bound,out context,out requiredSlots,out fields);
            // Machine-bound SMS, explicit password assignments (including contradictions),
            // and visibly redacted messages have stronger evidence than an inference.
            if(copyOnly || bound || String.IsNullOrEmpty(context) || context.Contains("••"))return fallback;
            return SemanticReader.Choose(context,fallback,requiredSlots,fields);
        }

        private static string ReadFields(string text,out bool copyOnly,out bool bound,out string context,out HashSet<int> requiredSlots,out Fields fields)
        {
            bound=false; context=null; requiredSlots=null; fields=null;
            bool needsRepeat, repeated = false;
            string domainCode = MessageContext.ReadDomainTail(ref text, out copyOnly, out needsRepeat);
            try { text = MessageContext.DecimalDigits(text.Normalize(NormalizationForm.FormKC)); }
            catch (ArgumentException) { return null; } // A truncated surrogate is not usable text.
            text = FormattedLength.Replace(Url.Replace(MessageContext.MaskNoise(Invisible.Replace(text, "")), "…"), "…");
            text = SeparateJoinedDelivery(text);
            context=text;
            fields=new Fields(context);
            // Only the format fallback uses the masked view. Source offsets are
            // preserved so the language model can read the original clauses.
            text = fields.Scan();
            var hints = new List<Match>();
            bool localIntent = MessageContext.Authentication(text);
            bool auth = localIntent || AuthIntent.IsMatch(text) || AuthHeading.IsMatch(text);
            foreach (Match hint in Hint.Matches(text))
            {
                bool generic = hint.Value.Equals("code", StringComparison.OrdinalIgnoreCase);
                if (generic && NonAuthCode.IsMatch(Left(text, hint.Index, 24))) continue;
                if (!generic) auth = true;
                hints.Add(hint);
            }

            var direct = new Choice();
            foreach (Match paren in MessageContext.Parenthesized(text))
                if (auth || !NonAuthMessage.IsMatch(text)) fields.Values.Add(paren.Groups["v"].Index);
            var phrases = new HashSet<int>();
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
                int position = start + phrase.Groups["value"].Index;
                if (fields.At(position,position+value.Length)==Role.Reference) continue;
                choice.Offer(value, score);
                if (fields.Values.Contains(position)) { direct.Offer(value, 1); phrases.Add(position); }
            }

            bool visibleNoise = NonAuthMessage.IsMatch(text);
            bool noise = fields.HasDetails || visibleNoise;
            bool noun = MessageContext.HasCodeNoun(text);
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
                if (!fields.Values.Contains(token.Index) && CurrencyToken.IsMatch(raw)) continue;
                // Don't take the first word of an unquoted prose phrase or an
                // ASCII fragment of a word with accented letters.
                if (letters && !IsUpper(raw) && !LooksOpaque(compact) &&
                    (Regex.IsMatch(text.Substring(end, Math.Min(24, text.Length - end)), @"^[ \t]+[a-zA-Z]") ||
                     (token.Index > 0 && text[token.Index-1] > 127 && text[token.Index-1] < 0x300 && Char.IsLetter(text[token.Index-1])))) continue;
                string left = Left(text, token.Index, 72);
                bool accountValue = fields.AccountCredentials.Contains(token.Index);
                if (accountValue && letters && !LooksOpaque(compact) && !(IsUpper(raw) && compact.Length <= 6)) continue;
                if (fields.At(token.Index,end)!=Role.Unmarked) continue;
                if (digits)
                {
                    string right = text.Substring(end, Math.Min(20, text.Length - end));
                    if (Units.IsMatch(right) || MoneyBefore.IsMatch(left) || MoneyAfter.IsMatch(right)) continue;
                }
                int lineStart = text.LastIndexOf('\n', token.Index) + 1;
                int lineEnd = text.IndexOf('\n', end);
                if (lineEnd < 0) lineEnd = text.Length;
                bool alone = Padding(text, lineStart, token.Index) && Padding(text, end, lineEnd);
                bool heading = lineStart == 0 && lineEnd < text.Length;
                bool upper = letters && IsUpper(raw);
                bool opaque = letters && LooksOpaque(compact);
                bool titleWord = letters && Char.IsUpper(raw[0]) && raw.Substring(1) == raw.Substring(1).ToLowerInvariant();
                bool prompted = ValuePrompt.IsMatch(left);
                bool mixedShape = !digits && !letters && LooksMixed(compact);
                string value = digits ? compact : raw;
                if (raw.StartsWith("G-", StringComparison.Ordinal)) value = raw.Substring(2);
                if (value == domainCode) repeated = true;
                bool assignedField = fields.Values.Contains(token.Index) && !phrases.Contains(token.Index);
                bool nearHint = false;
                int score = assignedField ? 130 : 0;
                // Matches are ordered: each token only examines labels near it.
                while (firstHint < hints.Count && hints[firstHint].Index + hints[firstHint].Length < token.Index - 30) firstHint++;
                for (int i = firstHint; i < hints.Count && hints[i].Index <= end + 48; i++)
                {
                    Match hint = hints[i];
                    if (hint.Index < end && hint.Index + hint.Length > token.Index - 30 || hint.Index >= end && hint.Index <= end + 40) nearHint = true;
                    int distance = token.Index - (hint.Index + hint.Length);
                    if (distance >= 0 && distance <= 30)
                    {
                        string gap = text.Substring(hint.Index + hint.Length, distance);
                        bool sameLine = gap.IndexOf('\n') < 0;
                        bool assigned = gap.Trim().Length != 0 && (sameLine || alone);
                        bool suffix = (gap == "'" || gap == "’") && (end == text.Length || "'’".IndexOf(text[end]) < 0);
                        if (!suffix && AfterHint.IsMatch(gap) && (sameLine || alone) && (!letters || upper || opaque || assigned))
                            score = Math.Max(score, (sameLine ? 130 : 108) - distance / 4);
                    }
                    distance = hint.Index - end;
                    if (distance >= 0 && distance <= 48 && (!letters || upper || opaque))
                    {
                        string gap = text.Substring(end, distance);
                        // A sender heading before a subject is not its value.
                        var bridge = BeforeHint.Match(gap);
                        if (bridge.Success && (gap.IndexOf('\n') < 0 || bridge.Groups["delivery"].Success))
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
                        {
                            if (assignedField) direct.Offer(grouped.Value, 1);
                            choice.Offer(grouped.Value, Math.Max(110, score + 2)); continue;
                        }
                    }
                }
                bool dateLike = digits && LooksLikeDate(compact);
                if (!dateLike && (digits || mixedShape) && MessageContext.PromptSlot(text, token.Index))
                    score = Math.Max(score, 109);
                if (!dateLike && (digits || mixedShape) && (auth || noun && !visibleNoise) && MessageContext.DisplaySlot(text, token.Index, end))
                    score = Math.Max(score, 100);
                if (score == 0 && auth && !dateLike)
                {
                    // The label may be in a different toast element. A short
                    // ordinary word or a sender in the first row isn't evidence.
                    bool credible = digits || mixedShape || (opaque && !titleWord) || (upper && (prompted || (alone && !heading)));
                    if (credible && (compact.Length <= 8 || !digits || alone || prompted))
                    {
                        if (prompted) score = 99;
                        else if (alone) score = heading ? 84 : 93;
                        else if ((!fields.HasDetails || localIntent || nearHint && !visibleNoise) && ((opaque && upper) || mixedShape || (digits && (compact.Length >= 5 || localIntent)))) score = 78;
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
                if (assignedField)
                {
                    direct.Offer(value, 1);
                    // A value explicitly offered as an alternative belongs to
                    // the same slot; do not silently pick the first of two codes.
                    var alternative = Alternative.Match(text, end);
                    if (alternative.Success)
                    {
                        string next = alternative.Groups["next"].Value;
                        if (!OrdinaryWord.IsMatch(next) && (Regex.IsMatch(next, @"^[0-9]{4,10}$") ||
                            LooksMixed(next) || LooksOpaque(next) || IsUpper(next))) direct.Offer(next, 1);
                    }
                }
                choice.Offer(value, score);
            }
            // Conflicting assigned values stay ambiguous even if a weaker hint
            // happens to be closer to one of them.
            if (domainCode != null && (!needsRepeat || repeated)) return (direct.HasOffer && direct.Value != domainCode) ||
                (choice.Labelled && choice.Value != domainCode) ? null : domainCode;
            bound=direct.HasOffer;
            if(fields.RequiresValue)requiredSlots=fields.Values;
            return bound || fields.RequiresValue ? direct.Value : choice.Value;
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

        private static string Left(string text, int end, int limit)
        { int length = Math.Min(end, limit); return text.Substring(end - length, length); }

        private static bool Padding(string text, int start, int end)
        {
            for (int i = start; i < end; i++)
                if (!Char.IsWhiteSpace(text[i]) && "【】[]「」『』()“”‘’\"':：。.!！".IndexOf(text[i]) < 0) return false;
            return true;
        }

        internal static bool LooksMixed(string word)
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
        internal static bool LooksOpaque(string word)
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

        internal static bool IsDisplayDate(string digits) { return LooksLikeDate(digits); }

        private static readonly Regex PromptBridge = new Regex(@"\A[ \t]*(?:[\p{L}\p{M}]{1,6}[ \t]*)?:\s*\z");
        internal static int CredentialPromptStart(string text,int at)
        {
            if(!MessageContext.PromptSlot(text,at))return -1;
            int from=Math.Max(0,at-48), start=-1;
            foreach(Match hint in Hint.Matches(text.Substring(from,at-from))) {
                if(hint.Value.Equals("code",StringComparison.OrdinalIgnoreCase) ||
                   NonAuthCode.IsMatch(Left(text,from+hint.Index,24)))continue;
                int end=from+hint.Index+hint.Length;
                if(PromptBridge.IsMatch(text.Substring(end,at-end)))start=from+hint.Index;
            }
            return start;
        }

        internal static bool IsQuantity(string text,int start,int end)
        {
            if (!Char.IsDigit(text[start])) return false;
            string right=text.Substring(end,Math.Min(24,text.Length-end));
            return Units.IsMatch(right) || MoneyAfter.IsMatch(right) || MoneyBefore.IsMatch(Left(text,start,12));
        }

        private static readonly Regex StreetAddress = new Regex(
            @"\G[ \t]+(?:[\p{L}0-9][\p{L}\p{M}0-9.'’-]{0,24}[ \t]+){1,4}(?:street|st|avenue|ave|road|rd|boulevard|blvd|lane|ln|drive|dr|place|pl|court|ct)\b\.?(?=[ \t]*(?:[,;\n]|\z|[nsew]{1,2}\b))", IgnoreCase);
        internal static bool IsPartOfNumberOrAddress(string text, Match token)
        {
            int left = token.Index - 1, right = token.Index + token.Length;
            if (right < text.Length && (text[right] == '…' || String.CompareOrdinal(text, right, "...", 0, 3) == 0)) return true;
            if (left >= 0 && (text[left] == '…' || (left >= 2 && String.CompareOrdinal(text, left - 2, "...", 0, 3) == 0))) return true;
            if (left >= 0 && "/@+$¥￥".IndexOf(text[left]) >= 0) return true;
            if (right < text.Length && "/@%".IndexOf(text[right]) >= 0) return true;
            if (right < text.Length && Char.IsDigit(text[token.Index]) && Char.IsDigit(text[right-1]) &&
                StreetAddress.IsMatch(text, right)) return true;
            return (left >= 1 && ".,:/".IndexOf(text[left]) >= 0 && Char.IsDigit(text[left - 1])) ||
                (right + 1 < text.Length && ".:/".IndexOf(text[right]) >= 0 && Char.IsDigit(text[right + 1])) ||
                (right + 3 < text.Length && text[right] == ',' && Char.IsDigit(text[right + 1]) &&
                 Char.IsDigit(text[right + 2]) && Char.IsDigit(text[right + 3]));
        }
    }
}
