using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace JTWorks.CodeStrip
{
    // A quotation marks the extent of a literal, not its role. Resolve its
    // relation to the surrounding words before either reader can nominate it
    // (or a convincing-looking fragment inside a shop or button name).
    internal sealed class LiteralContext
    {
        private const RegexOptions I = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        private static readonly Regex Quotes = new Regex(@"„(?<v>[^„“\n]+)“|“(?<v>[^“”\n]+)”|「(?<v>[^「」\n]+)」|『(?<v>[^『』\n]+)』|«(?<v>[^«»\n]+)»|""(?<v>[^""\n]+)""");
        // Here the unit is printed as part of the calendar expression. A PIN
        // that merely resembles a year has no such unit and is not masked.
        private static readonly Regex Calendar = new Regex(
            @"(?<![0-9])(?:(?:[0-9]{4}[ \t]*[年년][ \t]*)?(?:1[0-2]|0?[1-9])[ \t]*[月월](?:[ \t]*(?:3[01]|[12][0-9]|0?[1-9])[ \t]*[日일])?|(?:19|20)[0-9]{2}[ \t]*[年년])");
        // Input verbs must govern the quotation itself. A verb elsewhere in
        // a notice (or a button whose caption the reader should click) does
        // not assign a word as a password. The span model still checks intent.
        private static readonly Regex EnterBefore = new Regex(
            @"(?:(?<![\p{L}\p{M}])(?:enter|type(?: in)?|paste|input|saisissez|tapez|entrez|introduce|introduzca|escrib[ae]|digite|insira|inserisci|digita|wpisz|введите|введіть|اكتب|أدخل|הקלד|ketik|nhập)|[输輸]入|[键鍵]入|填[写寫入]|กรอก)[ \t]*(?:[:：][ \t]*)?\z",I);
        private static readonly Regex EnterAfter = new Regex(
            @"\A[ \t]*(?:(?:を|と)[ \t]*(?:ご?入力|記入|打ち込)|(?:을|를)[ \t]*(?:입력|기입)|(?:را[ \t]+)?وارد کنید)",I);
        private static readonly Regex NextLiteral = new Regex(
            @"(?<![\p{L}\p{M}])(?:type|enter|paste|input) (?:the following (?:phrase|word|value|code)|the (?:phrase|word|value|code) (?:below|shown below))\s*:\s*\z",I);
        // The two halves of German "eingeben" surround its object.
        private static readonly Regex Give = new Regex(@"\b(?:gib|geben Sie)[ \t]+\z",I);
        private static readonly Regex SeparableInput = new Regex(
            @"\A(?:[ \t]+(?!nicht\b|nie\b)[\p{L}\p{M}]+){0,5}[ \t]+ein(?=[.!?,;\s]|\z)",I);
        private static readonly Regex NegatedBefore = new Regex(
            @"(?:\b(?:not|never|don['’]t|mustn['’]t)|(?:不要|请勿|請勿|切勿))\s*\z",I);
        private static readonly Regex NegatedAfter = new Regex(@"\A(?:しない|してはいけ|하지[ \t]*마)");
        private static readonly Regex NamedBefore = new Regex(
            @"(?:\b(?:named|called|labelled|labeled|select|choose|click|tap|sélectionnez)|点击|點選|选择|選擇)[ \t]*\z",I);
        private static readonly Regex NamedAfter = new Regex(
            @"\A[ \t]*(?:(?:を|と)(?:選択|クリック|タップ|いう(?:名称|件名))|へ|からの|について|です(?:[。.!！]|\z)|(?:을|를)[ \t]*(?:선택|클릭)|按钮|按鈕)",I);
        // 「name」 immediately modifying a Japanese compound noun still
        // names its subject when two headings lose their line separator.
        private static readonly Regex NounContinuation = new Regex(
            @"\A(?:の[\p{IsCJKUnifiedIdeographs}ァ-ヺー]|[ァ-ヺー]{2}|[\p{IsCJKUnifiedIdeographs}]{2,}(?:[ァ-ヺー]|[のへがをにで]))");
        // Some templates print a delivery status in the value field itself.
        private static readonly Regex NoValue = new Regex(
            @"\A(?:not (?:yet )?(?:available|issued|provided)|(?:will be|has been|was) (?:sent|delivered) " +
            @"(?:separately|by (?:email|sms)|to your (?:phone|email))|未発行|未送信|別途送信します|尚未[发發]送)\z",I);
        private static readonly Regex Copula = new Regex(
            @"\G[ \t]*(?:(?:is (?:your|the)|est (?:votre|le)|es (?:tu|su|el)|é (?:o seu|seu)|ist (?:Ihr|dein))\s+|(?:[是为為](?:您|你)?(?:本次)?的?|[がは](?:(?:今回|あなた|ログイン用)の)?))",I);
        private static readonly Regex LabelEnd = new Regex(@"\G(?:です|となります)?[ \t]*(?=[\n.,;!?:。！？、；，]|\z)");

        internal sealed class Value { internal int Start, End; internal string Text; internal bool Assigned, NamedAsCredential; }
        internal readonly List<Value> Values = new List<Value>();
        private readonly int length;
        private Value[] owner;
        private bool[] excluded;

        internal LiteralContext(string text, HashSet<int> slots, Regex labels, Func<ContextModel.Document> document)
        {
            length=text.Length;
            foreach(Match m in Calendar.Matches(text)) Exclude(m.Index,m.Index+m.Length);
            var positions=new List<int>(slots);positions.Sort();
            foreach(Match m in Quotes.Matches(text)) {
                Group g=m.Groups["v"]; int a=g.Index,b=a+g.Length;
                while(a<b && Char.IsWhiteSpace(text[a]))a++;
                while(b>a && Char.IsWhiteSpace(text[b-1]))b--;
                // A whole forwarded sentence may itself be in quotation marks.
                // If it contains a separate assignment, leave its contents to
                // the normal field reader instead of treating it as one word.
                int inner=positions.BinarySearch(a+1);
                if(inner<0)inner=~inner;
                if(inner<positions.Count && positions[inner]<b)continue;
                if(b-a<2)continue;
                int end=m.Index+m.Length;
                var copula=Copula.Match(text,end);
                bool postposed=false;
                if(copula.Success) {
                    int at=copula.Index+copula.Length;
                    var label=labels.Match(text,at,Math.Min(96,text.Length-at));
                    postposed=label.Success && label.Index==at && LabelEnd.IsMatch(text,at+label.Length);
                }
                int from=Math.Max(0,m.Index-160);
                string left=text.Substring(from,m.Index-from),right=text.Substring(end,Math.Min(70,text.Length-end));
                bool named=NamedBefore.IsMatch(left) || NamedAfter.IsMatch(right);
                bool assigned=slots.Contains(a) || postposed;
                // Punctuated or long quotations may be entire messages. Read
                // their contents normally unless the text calls them a name.
                if(b-a>24 || !Literal(text,a,b)) {
                    if(named || assigned)Exclude(a,b);
                    continue;
                }
                Match before=EnterBefore.Match(left),after=EnterAfter.Match(right),next=NextLiteral.Match(left);
                bool negated=(before.Success && NegatedBefore.IsMatch(left.Substring(0,before.Index))) ||
                    (after.Success && NegatedAfter.IsMatch(right.Substring(after.Length))) ||
                    (next.Success && NegatedBefore.IsMatch(left.Substring(0,next.Index)));
                bool indicated=next.Success && !negated;
                bool declared=postposed || indicated && CodeReader.HasAuthIntent(left) ||
                    Give.IsMatch(left) && SeparableInput.IsMatch(right) && document().DeliversLiteral(a,b);
                assigned |= declared;
                string raw=text.Substring(a,b-a);
                // A quoted scalar already has independent format evidence.
                // Ordinary words require either a direct grammatical relation
                // or strong evidence of delivery from their own clause.
                bool compound=(text[m.Index]=='「' || text[m.Index]=='『') && NounContinuation.IsMatch(right);
                bool governed=assigned || (!named && !negated && (before.Success || after.Success ||
                    indicated || !compound && (StrongForm(raw) || document().DeliversLiteral(a,b))));
                if(!governed || NoValue.IsMatch(raw)) { Exclude(a,b); continue; }
                var value=new Value {Start=a,End=b,Text=raw,Assigned=assigned,NamedAsCredential=assigned};
                Values.Add(value);
                if(owner==null)owner=new Value[length];
                for(int i=a;i<b;i++)owner[i]=value;
            }
        }
        private static bool StrongForm(string raw)
        {
            foreach(Match token in CodeReader.Tokens(raw)) {
                if(token.Index!=0 || token.Length!=raw.Length)continue;
                string flat=raw.Replace(" ","").Replace("-","");
                if(CodeReader.LooksMixed(flat) || CodeReader.LooksOpaque(flat))return true;
            }
            // Preserve non-Latin alphanumeric credentials such as Ж7Б2К9.
            int runs=0,longest=0,run=0;
            foreach(char c in raw) {
                if(Char.IsDigit(c)) { if(++run==1)runs++;longest=Math.Max(longest,run); }
                else { if(!Char.IsLetter(c))return false;run=0; }
            }
            return runs>=2 && longest<4;
        }
        private static bool Literal(string text,int a,int b)
        {
            for(int i=a;i<b;i++) {
                var cat=CharUnicodeInfo.GetUnicodeCategory(text,i);
                if(!Char.IsLetterOrDigit(text,i) && cat!=UnicodeCategory.NonSpacingMark &&
                    cat!=UnicodeCategory.SpacingCombiningMark && text[i]!=' ' && text[i]!='-')return false;
                if(Char.IsSurrogatePair(text,i))i++;
            }
            return true;
        }
        private void Exclude(int a,int b)
        {
            if(excluded==null)excluded=new bool[length];
            for(int i=a;i<b;i++)excluded[i]=true;
        }
        internal bool IsMention(int a,int b)
        {
            for(int i=a;i<b;i++) {
                var v=owner==null?null:owner[i];
                if(v!=null && (v.Start!=a || v.End!=b))return true;
                if(excluded!=null && excluded[i] && (v==null || !v.Assigned))return true;
            }
            return false;
        }
        internal bool NamesCredential(int a,int b)
        { var v=owner==null?null:owner[a];return v!=null && v.NamedAsCredential && v.Start==a && v.End==b; }
    }
}
