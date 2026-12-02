using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace JTWorks.CodeStrip
{
    internal static class ContextChecks
    {
        public static int Main(string[] files)
        {
            Console.OutputEncoding=new UTF8Encoding(false);
            int hits=0,quiet=0,misses=0,wrong=0,alerts=0,unexpected=0;
            var locales=new HashSet<string>();
            var known=new HashSet<string>(StringComparer.Ordinal);
            foreach(string key in File.ReadAllLines(files[0],Encoding.UTF8))
                if(key.Length>0 && key[0]!='#')known.Add(key);
            foreach(string file in new ArraySegment<string>(files,1,files.Length-1)) {
                int n=0;
                foreach(string line in File.ReadAllLines(file,Encoding.UTF8)) {
                    if(line.Length==0 || line[0]=='#')continue;
                    string[] parts=line.Split('\t');
                    if(parts.Length!=3)throw new InvalidDataException("Bad context evaluation row.");
                    n++;
                    string want=parts[1]=="-"?null:parts[1];
                    // The application gets only notification text, never the expected value or locale.
                    string got=CodeReader.Extract(parts[2].Replace(@"\n","\n").Split('\n'));
                    if(parts[0]!="unicode")locales.Add(parts[0]);
                    if(want==got){if(got==null)quiet++;else hits++;continue;}
                    bool allowed=false;
                    if(want==null)alerts++;else if(got!=null)wrong++;else {
                        misses++; allowed=known.Contains(Path.GetFileName(file)+"\t"+parts[0]+"\t"+parts[2]);
                    }
                    if(!allowed){unexpected++;Console.Error.WriteLine("{0} record {1} ({2}): expected {3}; got {4}",Path.GetFileName(file),n,parts[0],want??"<none>",got??"<none>");}
                }
                if(n==0)throw new InvalidDataException("Empty context evaluation.");
            }
            Console.WriteLine("Context: {0} locales, {1} exact, {2} silent negatives, {3} missed, {4} wrong, {5} false alerts; {6} unexpected.",locales.Count,hits,quiet,misses,wrong,alerts,unexpected);
            return unexpected==0?0:1;
        }
    }
}
