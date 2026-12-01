using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace JTWorks.CodeStrip
{
    // Runs the production extractor on rendered notification text; no UI or network.
    internal static class CorpusChecks
    {
        private sealed class Counts { internal int templates, hit, missed, wrong, quiet, falseAlarm; }
        private static readonly Dictionary<string, Counts> totals = new Dictionary<string, Counts>();
        private static readonly Dictionary<string, string> seen = new Dictionary<string, string>();
        private static readonly HashSet<string> ids = new HashSet<string>();
        private static readonly HashSet<string> allowedMisses = new HashSet<string>();
        private static int known;
        private static bool verbose;
        private static readonly Dictionary<string, string[]> shapes = new Dictionary<string, string[]> {
            {"digits", new[] {"048316", "9072", "00813547"}}, {"six", new[] {"048316"}},
            {"letters", new[] {"VXQTJZMWPK", "JQVKMT"}}, {"mixed", new[] {"a7Qm2V", "8KYP3JZ2"}},
            {"grouped", new[] {"018-529=018529", "048 316=048316", "0 8 1 4 2 6=081426"}},
            {"blocks", new[] {"Y4QZ B2XT", "Y4QZ-B2XT"}}, {"phrase", new[] {"Blue Moon"}}, {"han", new[] {"春风"}},
            {"wide", new[] {"０８３１７４=083174"}}, {"arab", new[] {"٠٤٨٣١٦=048316"}},
            {"pers", new[] {"۰۴۸۳۱۶=048316"}}, {"deva", new[] {"०४८३१६=048316"}}, {"none", new[] {""}}
        };
        private static void Test(Counts c, string id, string layout, string[] input, string want)
        {
            // Count identical notification text once, including untranslated upstream fallbacks.
            string key = String.Join("\n", input), prior;
            if (seen.TryGetValue(key, out prior)) {
                if (prior != want) throw new InvalidDataException("Conflicting expectations: " + id);
                return;
            }
            seen.Add(key, want);
            string got = CodeReader.Extract(input);
            if (got == want) { if (want == null) c.quiet++; else c.hit++; return; }
            if (want == null) c.falseAlarm++; else if (got == null) c.missed++; else c.wrong++;
            if (want != null && got == null && allowedMisses.Contains(id + "\t" + layout)) { known++; if (!verbose) return; }
            if (verbose || c.missed + c.wrong + c.falseAlarm <= 5)
                Console.Error.WriteLine("{0} [{1}] expected {2}; got {3}", id, layout, want ?? "<none>", got ?? "<none>");
        }
        private static void Read(string path)
        {
            foreach (string row in File.ReadLines(path, new UTF8Encoding(false, true))) {
                if (row.Length == 0 || row[0] == '#') continue;
                string[] p = row.Split('\t');
                if (p.Length != 5 || !ids.Add(p[0] + "/" + p[1]) || (p[2] != "sms" && p[2] != "email" && p[2] != "toast"))
                    throw new InvalidDataException("Invalid corpus record: " + row.Split('\t')[0]);
                Counts c; if (!totals.TryGetValue(p[0], out c)) totals[p[0]] = c = new Counts();
                int before = seen.Count;
                string template = System.Text.RegularExpressions.Regex.Replace(p[4], @"\\([\\n])", m => m.Groups[1].Value == "n" ? "\n" : @"\");
                bool multilineOnly = p[3].StartsWith("lines:", StringComparison.Ordinal);
                foreach (var shape in (multilineOnly ? p[3].Substring(6) : p[3]).Split(',')) {
                    if ((shape != "none") != template.Contains("{otp}")) throw new InvalidDataException("Bad code slot: " + p[1]);
                    foreach (string sample in shapes[shape]) {
                        var s = sample.Split('='); string want = shape == "none" ? null : s[s.Length - 1];
                        int rounds = template.Contains("{ref}") || template.Contains("{merchant}") || template.Contains("{amount}") ? 2 : 1;
                        for (int n = 0; n < rounds; n++) {
                            string body = template.Replace("{otp}", s[0]).Replace("{ref}", n == 0 ? "835192" : "067481")
                                .Replace("{merchant}", n == 0 ? "VQKTXJAZ" : "mivqzjazz").Replace("{amount}", n == 0 ? "4,580" : "723100")
                                .Replace("{url}", "https://account.example.test/finish/529071?ticket=YRQZMXTV")
                                .Replace("{apphash}", "E4rTv36BQy8");
                            Test(c, p[0] + "/" + p[1], "lines", body.Split('\n'), want);
                            if (!multilineOnly && body.Contains("\n"))
                                Test(c, p[0] + "/" + p[1], "flat", new[] {body.Replace('\n', ' ')}, want);
                        }
                    }
                }
                if (seen.Count > before) c.templates++;
            }
        }
        public static int Main(string[] args)
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            verbose = args.Contains("--verbose");
            const string opt = "--known-misses=";
            foreach (string arg in args.Where(a => a.StartsWith(opt, StringComparison.Ordinal)))
                foreach (string line in File.ReadLines(arg.Substring(opt.Length)))
                    if (line.Length > 0 && line[0] != '#') allowedMisses.Add(line);
            foreach (string path in args.Where(p => p != "--verbose" && !p.StartsWith(opt, StringComparison.Ordinal))) Read(path);
            if (seen.Count == 0) throw new InvalidDataException("Empty corpus.");
            Console.WriteLine("Family | distinct template records | exact | missed | wrong code | correctly quiet | false alerts");
            foreach (var p in totals.OrderBy(p => p.Key, StringComparer.Ordinal)) {
                var c = p.Value; Console.WriteLine("{0} | {1} | {2} | {3} | {4} | {5} | {6}",
                    p.Key, c.templates, c.hit, c.missed, c.wrong, c.quiet, c.falseAlarm);
            }
            int errors = totals.Values.Sum(c => c.missed + c.wrong + c.falseAlarm);
            Console.WriteLine("Corpus: {0}/{1} distinct notifications matched the expected result.", seen.Count-errors, seen.Count);
            if (allowedMisses.Count != 0) Console.WriteLine("{0} documented abstentions; {1} unexpected results.", known, errors-known);
            return errors == known ? 0 : 1;
        }
    }
}
