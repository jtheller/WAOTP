using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace JTWorks.CodeStrip
{
    internal static class ContextChecks
    {
        private sealed class Results
        {
            internal int Hits, Quiet, Misses, Wrong, Alerts, Unexpected;
            internal void Check(string text,string want,bool knownMiss,string id)
            {
                string got=CodeReader.Extract(text.Replace(@"\n","\n").Split('\n'));
                if(want==got){if(got==null)Quiet++;else Hits++;return;}
                if(want==null)Alerts++;else if(got!=null)Wrong++;else {
                    Misses++;if(knownMiss)return;
                }
                Unexpected++;Console.Error.WriteLine("{0}: expected {1}; got {2}",id,want??"<none>",got??"<none>");
            }
            internal void Report(string suite,int locales)
            {
                Console.WriteLine("{0}: {1} locales, {2} exact, {3} silent negatives, {4} missed, {5} wrong, {6} false alerts; {7} unexpected.",
                    suite,locales,Hits,Quiet,Misses,Wrong,Alerts,Unexpected);
            }
        }
        public static int Main(string[] files)
        {
            Console.OutputEncoding=new UTF8Encoding(false);
            var plain=new Results();var quoted=new Results();var phrases=new Results();
            var locales=new HashSet<string>();var quotedLocales=new HashSet<string>();
            var known=new HashSet<string>(StringComparer.Ordinal);
            foreach(string key in File.ReadAllLines(files[0],Encoding.UTF8))
                if(key.Length>0 && key[0]!='#')known.Add(key);
            var phraseMisses=new HashSet<string>(File.ReadAllLines(Path.Combine(Path.GetDirectoryName(files[0]),
                "phrase-abstentions.tsv"),Encoding.UTF8),StringComparer.Ordinal);
            foreach(string file in new ArraySegment<string>(files,1,files.Length-1)) {
                int n=0;
                foreach(string line in File.ReadAllLines(file,Encoding.UTF8)) {
                    if(line.Length==0 || line[0]=='#')continue;
                    string[] parts=line.Split('\t');
                    if(parts.Length!=3)throw new InvalidDataException("Bad context evaluation row.");
                    n++;
                    string want=parts[1]=="-"?null:parts[1];
                    // The application gets only notification text, never the expected value or locale.
                    if(parts[0]!="unicode")locales.Add(parts[0]);
                    string key=Path.GetFileName(file)+"\t"+parts[0]+"\t"+parts[2];
                    bool knownMiss=known.Contains(key);
                    string id=Path.GetFileName(file)+" record "+n+" ("+parts[0]+")";
                    plain.Check(parts[2],want,knownMiss,id);
                    // Quote all six-digit spans, including references and competing
                    // values. Changing typography must not require a new language rule.
                    if(parts[0]!="unicode"){
                        const string digits=@"(?<!\p{Nd})\p{Nd}{6}(?!\p{Nd})";
                        string variant=Regex.Replace(parts[2],digits,"“$0”");
                        if(variant!=parts[2]){
                            quotedLocales.Add(parts[0]);quoted.Check(variant,want,knownMiss,id+" quoted");
                            string words=Regex.Replace(variant,digits,m=>Passphrase(m.Value));
                            phrases.Check(words,want==null?null:Passphrase(want),phraseMisses.Contains(key),id+" phrase");
                        }
                    }
                }
                if(n==0)throw new InvalidDataException("Empty context evaluation.");
            }
            plain.Report("Context",locales.Count);quoted.Report("Quoted scalar context",quotedLocales.Count);
            phrases.Report("Quoted word context",quotedLocales.Count);
            return plain.Unexpected+quoted.Unexpected+phrases.Unexpected==0?0:1;
        }
        // One mapping for every message, including negatives. Different
        // references in a message must remain distinct from its credential.
        private static string Passphrase(string value)
        {
            var ascii=new StringBuilder();
            foreach(char c in value)ascii.Append((char)('0'+(int)Char.GetNumericValue(c)));
            string s=ascii.ToString();
            return s=="037561" || s=="084719"?"Luna Verde":"North Wind";
        }
    }
}
