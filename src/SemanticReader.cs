using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace JTWorks.CodeStrip
{
    internal static class SemanticReader
    {
        // Propose verbatim spans, not translated words. Formatting is evidence about
        // span boundaries only; the model never sees the proposed value or sender ID.
        private static readonly Regex Telephone = new Regex(@"^[0-9]{3}[- ][0-9]{3}[- ][0-9]{4}$");
        private static readonly Regex UnicodeToken = new Regex(@"(?<![\p{L}\p{M}\p{Nd}_-])[\p{L}\p{M}\p{Nd}]{4,16}(?![\p{L}\p{M}\p{Nd}_-])");
        private static readonly Regex FieldWord = new Regex(@"\G[\p{L}\p{M}]{2,16}(?=[ \t]*(?:[\n.。!！?？;；]|$))");
        private sealed class Span { internal int Start, End; internal string Value; internal double Score; internal CodeReader.Role Role; }
        private static void Add(List<Span> spans,int a,int b,string value)
        {
            if(spans.Count<96 && !spans.Exists(s=>s.Start==a && s.End==b && s.Value==value))
                spans.Add(new Span{Start=a,End=b,Value=value});
        }
        private static bool InRange(string t, int i, string set) { return i>=0 && i<t.Length && set.IndexOf(t[i])>=0; }
        private static bool NewInstruction(string text,int end)
        {
            int i=end;
            while(i<text.Length && (text[i]==' ' || text[i]=='\t'))i++;
            if(i==text.Length)return false;
            char c=text[i];
            // In a flattened preview, a new sentence often retains its capital
            // but not its line break. Scripts without case need no such signal.
            return "\n.!?;。！？；".IndexOf(c)>=0 || Char.IsUpper(c) ||
                Char.IsLetter(c) && Char.ToUpperInvariant(c)==Char.ToLowerInvariant(c);
        }
        private static List<Span> Propose(string text,string fallback,LiteralContext literals)
        {
            var spans=new List<Span>();
            foreach(Match m in UnicodeToken.Matches(text)) {
                bool nonAscii=false; int digitRuns=0,run=0,maxDigits=0;
                for(int i=0;i<m.Length;i++) {
                    char ch=m.Value[i]; if(ch>127)nonAscii=true;
                    bool digit=Char.IsDigit(ch); run=digit?run+1:0;maxDigits=Math.Max(run,maxDigits);
                    if(digit && run==1)digitRuns++;
                }
                // Adjacent particles in unspaced writing are prose, whereas
                // alternating letters and short digit runs can be one identifier.
                if(nonAscii && digitRuns>=2 && maxDigits<4 &&
                    !CodeReader.IsPartOfNumberOrAddress(text,m)) Add(spans,m.Index,m.Index+m.Length,m.Value);
            }
            foreach(Match m in CodeReader.Tokens(text)) {
                if(CodeReader.IsPartOfNumberOrAddress(text,m)) continue;
                string raw=m.Value, flat=raw.Replace(" ","").Replace("-","");
                int digits=0,letters=0;
                foreach(char c in flat) if(c>='0' && c<='9') digits++; else if(Char.IsLetter(c)) letters++;
                int end=m.Index+m.Length;
                if(digits>0 && letters==0) {
                    if(flat.Length<4 || flat.Length>10)continue;
                    if(Telephone.IsMatch(raw) || InRange(text,m.Index-1,"#＃") || InRange(text,end,"‰％"))continue;
                    Add(spans,m.Index,end,flat);
                } else if((digits>0 && letters>0 && CodeReader.LooksMixed(flat)) || (CodeReader.LooksOpaque(flat) &&
                    (raw==raw.ToUpperInvariant() || Regex.IsMatch(raw,@"[a-z][A-Z].*[a-z][A-Z]"))) || raw==fallback) {
                    Add(spans,m.Index,end,raw.StartsWith("G-",StringComparison.Ordinal) && digits==6 && letters==1 ? flat.Substring(1):raw);
                }
            }
            foreach(var v in literals.Values)
                if(!spans.Exists(s=>s.Start==v.Start && s.End==v.End))Add(spans,v.Start,v.End,v.Text);
            return spans;
        }
        // High confidence can select a value that the old field parser missed or
        // wrongly rejected. An inconclusive semantic reading leaves precisely
        // formatted passwords, bare codes and other structural evidence available.
        internal static string Choose(string text,string fallback,HashSet<int> requiredSlots,CodeReader.Fields fields)
        {
            var spans=Propose(text,fallback,fields.Literals);
            if(requiredSlots!=null)
            {
                foreach(int pos in requiredSlots) {
                    var word=FieldWord.Match(text,pos);
                    if(word.Success && Regex.IsMatch(word.Value,@"[^\u0000-\u007f]") && !CodeReader.IsInstruction(word.Value))
                        Add(spans,pos,pos+word.Length,word.Value);
                }
                spans.RemoveAll(s=>!requiredSlots.Contains(s.Start));
            }
            if(spans.Count>=96)return fallback;
            foreach(var s in spans)s.Role=fields.At(s.Start,s.End);
            spans.RemoveAll(s=>s.Role==CodeReader.Role.Reference || CodeReader.IsQuantity(text,s.Start,s.End));
            var doc=fields.Document();
            // A weak format proposal must obey the same role check as a newly
            // inferred span; otherwise a veto would leak through the fallback.
            foreach(var s in spans) {
                double following;
                bool governed=CodeReader.InputGoverns(text,s.Start,s.End) ||
                    (s.Role==CodeReader.Role.RequiresInstruction &&
                    doc.DeliveryAfter(text,s.End,out following)>=Math.Log(2)) ||
                    !Double.IsNegativeInfinity(doc.PrecedingInstruction(text,s.Start));
                if(!governed && !fields.Values.Contains(s.Start) && doc.Reference(s.Start,s.End)>=Math.Log(2)) {
                    if(s.Value==fallback)fallback=null;
                    s.Role=CodeReader.Role.Reference;
                }
            }
            spans.RemoveAll(s=>s.Role==CodeReader.Role.Reference);
            if(spans.Count==0)return fallback;
            if(requiredSlots==null && AdjacentAlternatives(text,spans))return null;
            Span best=null;
            double prior=Double.NegativeInfinity;
            foreach(var span in spans) {
                // A literal field points to this exact offset, including when its
                // printed alphabet is outside the legacy token grammar.
                span.Score=doc.Score(span.Start,span.End)+(requiredSlots!=null?4.0:0);
                if(fields.Literals.NamesCredential(span.Start,span.End))span.Score=Math.Max(4,span.Score);
                double right;
                double instruction=doc.DeliveryAfter(text,span.End,out right);
                // Require at least 2:1 odds from the independent reading before
                // a subject noun can be set aside. Normal span confidence and
                // the comparison with competing values still apply afterwards.
                bool use=instruction>=Math.Log(2) && (span.Role==CodeReader.Role.RequiresInstruction || NewInstruction(text,span.End));
                double preceding=span.End==text.Length || NewInstruction(text,span.End)
                    ? doc.PrecedingInstruction(text,span.Start) : Double.NegativeInfinity;
                if(span.Role==CodeReader.Role.RequiresInstruction && !use && Double.IsNegativeInfinity(preceding))
                    {span.Score=Double.NegativeInfinity;continue;}
                if(use && !CodeReader.IsDisplayDate(span.Value))
                    span.Score=Math.Max(span.Score,Math.Max(instruction,right));
                if(!CodeReader.IsDisplayDate(span.Value))span.Score=Math.Max(span.Score,preceding);
                if(span.Value==fallback)prior=Math.Max(prior,span.Score);
                if(best==null || span.Score>best.Score)best=span;
            }
            // Compare distinct values, not repeated mentions of the same password.
            if(best==null)return fallback;
            Span second=null;
            foreach(var span in spans)
                if(span.Value!=best.Value && span.Score>Double.NegativeInfinity && (second==null || span.Score>second.Score))second=span;
            if(fallback==null && second!=null && Credible(best,1.25) && Credible(second,1.25))return null;
            if(best.Value==fallback) {
                if(best.Score>-6.5)return fallback;
                // Before vetoing a sole, structurally labelled value because
                // of boilerplate, read the field on its own. This can preserve
                // an existing selection; it can never propose a new value.
                int start=second==null && !CodeReader.IsDisplayDate(best.Value) ?
                    CodeReader.CredentialPromptStart(text,best.Start) : -1;
                if(start>=0) {
                    var local=new ContextModel.Document(ContextModel.Local.Value,text.Substring(start,best.End-start));
                    if(local.Score(best.Start-start,best.End-start)>=-2.0)return fallback;
                }
                return null;
            }
            // Ordinary quoted names and words are much more common than spelled-out
            // passwords. Require stronger semantic evidence to promote those spans.
            if(Credible(best,1.65) && (second==null || best.Score-second.Score>=1.8) &&
                (fallback==null || (!Double.IsNegativeInfinity(prior) && prior<=-2.0 && best.Score>=3.5)))return best.Value;
            return fallback;
        }
        private static bool Credible(Span span,double numericThreshold)
        {
            if(CodeReader.IsDisplayDate(span.Value))return span.Score>=5.5;
            foreach(char ch in span.Value) if(Char.IsDigit(ch))return span.Score>=numericThreshold;
            return span.Score>=3.5;
        }
        // Two adjacent values have equal claim to one instruction, whether
        // the mail client retained their line break or replaced it by a space.
        private static bool AdjacentAlternatives(string text,List<Span> spans)
        {
            if(spans.Count<2)return false;
            spans.Sort((a,b)=>a.Start.CompareTo(b.Start));
            Span last=null;
            foreach(var s in spans) {
                if(last!=null && last.End<s.Start && last.Value!=s.Value &&
                    String.IsNullOrWhiteSpace(text.Substring(last.End,s.Start-last.End)))return true;
                last=s;
            }
            return false;
        }
    }
}
