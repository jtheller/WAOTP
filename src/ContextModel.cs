using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace JTWorks.CodeStrip
{
    // A local extractive classifier: only the words around a proposed span vote.
    // Four learned projections correspond to left, right, same clause, and context
    // outside that clause. No sender, locale, code value, network or UI dependency.
    internal sealed class ContextModel
    {
        private readonly ulong[] keys;
        private readonly int[] rows;
        private readonly ushort[] cost;
        private readonly short[] weights;
        private readonly short[] delivery;
        private readonly short[] references;
        private readonly float referenceBias;
        private readonly float[] referenceScales = new float[3];
        private readonly float deliveryBias, deliveryScale;
        private readonly float[] scales = new float[4];
        private readonly int mask, spaceCost;
        private readonly float bias;
        internal static readonly Lazy<ContextModel> Local = new Lazy<ContextModel>(() => new ContextModel());

        private ContextModel()
        {
            using (var input = typeof(ContextModel).Assembly.GetManifestResourceStream("WAOTP.Language.Context"))
            using (var zip = new GZipStream(input, CompressionMode.Decompress))
            using (var stream = new BufferedStream(zip, 65536))
            using (var r = new BinaryReader(stream))
            {
                if (r.ReadUInt32() != 0x33434157) throw new InvalidDataException("Unknown context model.");
                int n = r.ReadInt32(), slots = 1;
                if (n < 1 || n > 600000) throw new InvalidDataException("Invalid vocabulary.");
                while (slots < n*2) slots *= 2;
                mask=slots-1; keys=new ulong[slots]; rows=new int[slots];
                cost=new ushort[n+1]; weights=new short[(n+1)*4];
                bias=r.ReadSingle();
                for (int k=0;k<4;k++) scales[k]=r.ReadSingle();
                deliveryBias=r.ReadSingle(); deliveryScale=r.ReadSingle(); delivery=new short[n+1];
                referenceBias=r.ReadSingle();
                for(int k=0;k<3;k++)referenceScales[k]=r.ReadSingle();
                references=new short[(n+1)*3];
                spaceCost=r.ReadUInt16();
                for(int i=1;i<=n;i++)
                {
                    ulong key=r.ReadUInt64();
                    int p=Slot(key); keys[p]=key; rows[p]=i; cost[i]=r.ReadUInt16();
                    for(int k=0;k<4;k++) weights[i*4+k]=r.ReadInt16();
                    delivery[i]=r.ReadInt16();
                    for(int k=0;k<3;k++)references[i*3+k]=r.ReadInt16();
                }
            }
        }

        private int Slot(ulong key)
        {
            int p=(int)(key^(key>>32)) & mask;
            while(rows[p]!=0 && keys[p]!=key) p=(p+1)&mask;
            return p;
        }
        private const ulong Offset=14695981039346656037UL, Prime=1099511628211UL;
        private static ulong Add(ulong h,int b) { return unchecked((h^(byte)b)*Prime); }
        private static ulong Rune(ulong h,int c)
        {
            if(c<128) return Add(h,c);
            if(c<2048) return Add(Add(h,192|(c>>6)),128|(c&63));
            if(c<65536) return Add(Add(Add(h,224|(c>>12)),128|((c>>6)&63)),128|(c&63));
            return Add(Add(Add(Add(h,240|(c>>18)),128|((c>>12)&63)),128|((c>>6)&63)),128|(c&63));
        }
        private struct Piece { internal int Row, Start, End; }
        // Minimum-cost Unigram segmentation of a normalized lexical run. All
        // Unicode scalars including unknown ones advance; no language is selected.
        private void Word(List<Piece> list,string word,int start,int end)
        {
            string lower=word.ToLowerInvariant();
            var cp=new int[lower.Length+1]; int n=1; cp[0]=0x2581;
            for(int i=0;i<lower.Length;i++)
            {
                cp[n++]=Char.ConvertToUtf32(lower,i);
                if(cp[n-1]>0xffff)i++;
            }
            var best=new int[n+1]; var from=new int[n+1]; var row=new int[n+1];
            for(int i=1;i<=n;i++)best[i]=Int32.MaxValue;
            for(int i=0;i<n;i++)
            {
                ulong h=Offset;
                for(int j=i;j<n && j<i+64;j++)
                {
                    h=Rune(h,cp[j]);
                    int id=rows[Slot(h)];
                    if(id==0 && j!=i)continue;
                    int score=best[i]+(id!=0 ? cost[id] : (i==0 ? spaceCost : 20000));
                    if(score<best[j+1]) {best[j+1]=score;from[j+1]=i;row[j+1]=id;}
                }
            }
            int first=list.Count;
            for(int j=n;j>0;j=from[j])
                if(row[j]!=0)list.Add(new Piece{Row=row[j],Start=start,End=end});
            list.Reverse(first,list.Count-first);
        }
        internal sealed class Document
        {
            private readonly ContextModel model;
            private readonly List<Piece> pieces=new List<Piece>();
            private readonly List<int> boundaries=new List<int>();
            private readonly int length;
            internal Document(ContextModel model,string text)
            {
                this.model=model;length=text.Length;
                int start=-1;
                for(int i=0;i<=length;)
                {
                    int step=i<length && Char.IsSurrogatePair(text,i)?2:1;
                    var cat=i==length ? UnicodeCategory.SpaceSeparator : CharUnicodeInfo.GetUnicodeCategory(text,i);
                    bool word=cat<=UnicodeCategory.EnclosingMark;
                    if(word) {if(start<0)start=i;}
                    else if(start>=0)
                    {
                        // Bound pathological uninterrupted runs without splitting surrogate pairs.
                        for(int j=start;j<i;) {
                            int take=Math.Min(i-j,256);
                            if(Char.IsHighSurrogate(text[j+take-1]))take--;
                            model.Word(pieces,text.Substring(j,take),j,j+take); j+=take;
                        }
                        start=-1;
                    }
                    if(i<length && "\n.!?;,。！？；，؟।॥።".IndexOf(text[i])>=0)boundaries.Add(i);
                    i+=step;
                }
            }
            private int Before(int at) { int i=boundaries.BinarySearch(at);return i<0?~i:i; }
            private int FirstAfter(int end)
            {
                int lo=0,hi=pieces.Count;
                while(lo<hi){int m=(lo+hi)/2;if(pieces[m].Start<end)lo=m+1;else hi=m;}
                return lo;
            }
            // Read the role of this span in its own clause. A subject saying
            // "login" cannot turn a nearby username or incident ID into an OTP.
            // This reader only vetoes confident references; it cannot nominate.
            internal double Reference(int start,int end)
            {
                int a=Before(start),b=Before(end);
                int left=a==0?0:boundaries[a-1]+1,right=b==boundaries.Count?length:boundaries[b];
                int l=0,r=0,clause=0,lc=0,rc=0;
                for(int i=FirstAfter(start)-1;i>=0 && lc<20 && pieces[i].Start>=left;i--) {
                    if(pieces[i].End>start)continue;
                    int row=pieces[i].Row;
                    if(lc<4)l+=model.references[row*3];
                    clause+=model.references[row*3+2];lc++;
                }
                for(int i=FirstAfter(end);i<pieces.Count && rc<20 && pieces[i].End<=right;i++) {
                    int row=pieces[i].Row;
                    if(rc<4)r+=model.references[row*3+1];
                    clause+=model.references[row*3+2];rc++;
                }
                // With no left-hand description this can be a displayed value
                // followed by a fresh boilerplate sentence after flattening.
                // Do not turn that sentence into a label for the preceding value.
                if(lc==0 || lc+rc<2)return Double.NegativeInfinity;
                return model.referenceBias+model.referenceScales[0]*l/Math.Sqrt(Math.Min(lc,4)+2)+
                    model.referenceScales[1]*r/Math.Sqrt(Math.Min(rc,4)+2)+
                    model.referenceScales[2]*clause/Math.Sqrt(lc+rc+2);
            }
            // Does the clause containing the quotation ask for a value as
            // input? Use the independent delivery head, omit the proposed
            // literal, and never borrow authentication words from a heading.
            internal bool DeliversLiteral(int start,int end)
            {
                int a=Before(start),b=Before(end),count=0,sum=0;
                int left=a==0?0:boundaries[a-1]+1,right=b==boundaries.Count?length:boundaries[b];
                for(int i=FirstAfter(start)-1;i>=0 && count<12 && pieces[i].Start>=left;i--) {
                    if(pieces[i].End>start)continue;
                    sum+=model.delivery[pieces[i].Row];count++;
                }
                int firstCount=count;
                for(int i=FirstAfter(end);i<pieces.Count && count-firstCount<12 && pieces[i].End<=right;i++) {
                    sum+=model.delivery[pieces[i].Row];count++;
                }
                if(count<2)return false;
                double delivery=model.deliveryBias+model.deliveryScale*sum/Math.Sqrt(count+2);
                // A heading can name a service and describe authentication
                // entirely on one side. Require strong action evidence there.
                // Inside a sentence both flanks describe the role: the span
                // reader may corroborate an uncertain delivery reading.
                if(firstCount==0)return delivery>=Math.Log(16);
                if(firstCount==count)return delivery>=Math.Log(16) ||
                    (delivery>=0 && Score(start,end)>=3.5) ||
                    (delivery>=-Math.Log(5) && Score(start,end)>=5.5);
                return delivery>=-Math.Log(2.5) || delivery>=-Math.Log(6) && Score(start,end)>=5.5;
            }
            // Independent evidence: does the *next clause* tell the reader
            // to use this value? Never borrow a different number's instruction.
            internal double DeliveryAfter(string text,int end,out double spanEvidence)
            {
                spanEvidence=Double.NegativeInfinity;
                int first=FirstAfter(end);
                if(first==pieces.Count || pieces[first].Start-end>32)return Double.NegativeInfinity;
                for(int i=end;i<pieces[first].Start;i++)
                    if(Char.IsLetterOrDigit(text,i) || text[i]=='…')return Double.NegativeInfinity;
                int k=Before(pieces[first].Start);
                int stop=k==boundaries.Count?length:boundaries[k],sum=0,count=0,right=0,clause=0;
                for(int i=first;i<pieces.Count && count<24 && pieces[i].End<=stop;i++) {
                    int row=pieces[i].Row;
                    sum+=model.delivery[row];
                    if(count<12)right+=model.weights[row*4+1];
                    if(count<20)clause+=model.weights[row*4+2];
                    count++;
                }
                spanEvidence=model.bias+model.scales[1]*right/Math.Sqrt(Math.Min(count,12)+2)+
                    model.scales[2]*clause/Math.Sqrt(Math.Min(count,20)+2);
                return count<2?Double.NegativeInfinity:model.deliveryBias+model.deliveryScale*sum/Math.Sqrt(count+2);
            }
            // In a flattened mail, punctuation can be the only remaining
            // boundary between an instruction, its value and a footer.
            internal double PrecedingInstruction(string text,int start)
            {
                int last=FirstAfter(start)-1;
                if(last<0 || start-pieces[last].End>32)return Double.NegativeInfinity;
                bool boundary=false;
                for(int j=pieces[last].End;j<start;j++){
                    char c=text[j];
                    if(Char.IsLetterOrDigit(text,j) || c=='…')return Double.NegativeInfinity;
                    if("\n.!?;:。！？；：؟।॥።".IndexOf(c)>=0)boundary=true;
                }
                if(!boundary)return Double.NegativeInfinity;
                int k=Before(pieces[last].Start),begin=k==0?0:boundaries[k-1]+1;
                int count=0,action=0,left=0,clause=0;
                for(int i=last;i>=0 && count<24 && pieces[i].Start>=begin;i--){
                    int row=pieces[i].Row;
                    action+=model.delivery[row];
                    if(count<12)left+=model.weights[row*4];
                    if(count<20)clause+=model.weights[row*4+2];
                    count++;
                }
                if(count<2)return Double.NegativeInfinity;
                double use=model.deliveryBias+model.deliveryScale*action/Math.Sqrt(count+2);
                double before=model.bias+model.scales[0]*left/Math.Sqrt(Math.Min(12,count)+2)+
                    model.scales[2]*clause/Math.Sqrt(Math.Min(20,count)+2);
                // A link or reference instruction cannot authorize an otherwise
                // unlabelled value. An uncertain action must have strong span evidence.
                double combined=before+Math.Min(0,use);
                return use>=-Math.Log(3) && combined>=3.5 ? combined : Double.NegativeInfinity;
            }
            internal double Score(int a,int b)
            {
                int j=Before(a), k=Before(b);
                int left=j==0?0:boundaries[j-1]+1, right=k==boundaries.Count?length:boundaries[k];
                int lo=0,hi=pieces.Count;
                while(lo<hi){int m=(lo+hi)/2;if(pieces[m].End<=a)lo=m+1;else hi=m;}
                int last=lo-1;
                while(lo<pieces.Count && pieces[lo].Start<b)lo++;
                int first=lo;
                int outerLeft=left, outerRight=right;
                if((last<0 || pieces[last].Start<left) && (first>=pieces.Count || pieces[first].End>right))
                {
                    if(last>=0) {int prev=Before(pieces[last].Start);left=prev==0?0:boundaries[prev-1]+1;}
                    if(first<pieces.Count) {int next=Before(pieces[first].End);right=next>=boundaries.Count?length:boundaries[next];}
                }
                int[] sums=new int[4], counts=new int[4];
                for(int i=last;i>=0 && last-i<20 && pieces[i].Start>=left;i--) {
                    if(last-i<12)Vote(0,pieces[i],sums,counts);
                    Vote(2,pieces[i],sums,counts);
                }
                for(int i=first;i<pieces.Count && i-first<20 && pieces[i].End<=right;i++){
                    if(i-first<12)Vote(1,pieces[i],sums,counts);
                    Vote(2,pieces[i],sums,counts);
                }
                for(int i=0;i<pieces.Count && counts[3]<48;i++) {
                    var p=pieces[i];
                    if(p.End<=outerLeft || p.Start>=outerRight)Vote(3,p,sums,counts);
                }
                double total=model.bias;
                for(int i=0;i<4;i++)total+=model.scales[i]*sums[i]/Math.Sqrt(counts[i]+2);
                return total;
            }
            private void Vote(int k,Piece p,int[] sums,int[] counts)
            { sums[k]+=model.weights[p.Row*4+k]; counts[k]++; }
        }
    }
}
