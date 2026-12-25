using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace JTWorks.CodeStrip
{
    // Unified offline detection evaluator and benchmark runner.
    // Supports:
    //   - 6-col unified suites: id<TAB>category<TAB>lang<TAB>mode<TAB>expected<TAB>text
    //       mode: both | lines | flat | copyonly | copyonly-false | quote-pair | shapes:<spec>
    //   - 5-col public corpus output from tests/corpus/fetch_public.py (--corpus <file>)
    //   - 3-col provider output from tests/mail-holdout/render*.py (--providers <file>)
    //   - Built-in invariance matrix (--roles-matrix)
    //   - Single known-limits registry (--limits <file>)
    //   - Reflection execution against a built WAOTP.exe (--assembly <exe>)
    //   - Cold-load, latency, and memory benchmarking (--bench)
    internal static class DetectionEval
    {
        private delegate string ExtractDelegate(IEnumerable<string> elements, out bool copyOnly);

        private sealed class Stats
        {
            internal int Hit, Quiet, Missed, Wrong, FalseAlert, KnownLimit, ResolvedLimit;
            internal int Errors { get { return Missed + Wrong + FalseAlert; } }
            internal void Add(Stats other)
            {
                Hit += other.Hit; Quiet += other.Quiet; Missed += other.Missed;
                Wrong += other.Wrong; FalseAlert += other.FalseAlert;
                KnownLimit += other.KnownLimit; ResolvedLimit += other.ResolvedLimit;
            }
        }

        private static readonly Dictionary<string, string[]> Shapes = new Dictionary<string, string[]>
        {
            { "digits", new[] { "048316", "9072", "00813547" } },
            { "six", new[] { "048316" } },
            { "letters", new[] { "VXQTJZMWPK", "JQVKMT" } },
            { "mixed", new[] { "a7Qm2V", "8KYP3JZ2" } },
            { "grouped", new[] { "018-529=018529", "048 316=048316", "0 8 1 4 2 6=081426" } },
            { "blocks", new[] { "Y4QZ B2XT", "Y4QZ-B2XT" } },
            { "phrase", new[] { "Blue Moon" } },
            { "han", new[] { "春风" } },
            { "wide", new[] { "０８３１７４=083174" } },
            { "arab", new[] { "٠٤٨٣١٦=048316" } },
            { "pers", new[] { "۰۴۸۳۱۶=048316" } },
            { "deva", new[] { "०४८३१६=048316" } },
            { "none", new[] { "" } }
        };

        private static ExtractDelegate extractFn = CodeReader.Extract;
        private static readonly Dictionary<string, Stats> byCategory = new Dictionary<string, Stats>(StringComparer.Ordinal);
        private static readonly HashSet<string> knownLimits = new HashSet<string>(StringComparer.Ordinal);
        private static readonly List<string> samplesForBench = new List<string>();
        private static bool verbose, showLimits;
        private static int unexpected;

        private static Stats Category(string name)
        {
            Stats s;
            if (!byCategory.TryGetValue(name, out s)) byCategory[name] = s = new Stats();
            return s;
        }

        private static string Unescape(string s)
        {
            return Regex.Replace(s, @"\\([\\n])", m => m.Groups[1].Value == "n" ? "\n" : @"\");
        }

        private static void EvalOne(string category, string id, string variant, string[] input, string want, bool? wantCopyOnly, Dictionary<string, string> dedup)
        {
            string key = String.Join("\n", input);
            if (dedup != null)
            {
                string prior;
                if (dedup.TryGetValue(key, out prior))
                {
                    if (prior != want) throw new InvalidDataException("Conflicting expectations for " + id + " [" + variant + "]");
                    return;
                }
                dedup[key] = want;
            }
            if (samplesForBench.Count < 400 && key.Length > 0) samplesForBench.Add(key);

            bool copyOnly;
            string got = extractFn(input, out copyOnly);
            var stats = Category(category);
            string limitKey = id + "\t" + variant;
            bool isKnown = knownLimits.Contains(limitKey);

            bool copyOk = !wantCopyOnly.HasValue || copyOnly == wantCopyOnly.Value;
            if (got == want && copyOk)
            {
                if (want == null) stats.Quiet++; else stats.Hit++;
                if (isKnown)
                {
                    stats.ResolvedLimit++;
                    Console.WriteLine("RESOLVED known limit: {0} [{1}] -> {2}", id, variant, got ?? "<none>");
                }
                return;
            }

            if (want == null) stats.FalseAlert++;
            else if (got == null) stats.Missed++;
            else stats.Wrong++;

            if (want != null && got == null && isKnown)
            {
                stats.KnownLimit++;
                if (showLimits || verbose)
                    Console.Error.WriteLine("KNOWN LIMIT: {0} [{1}] expected {2}; got <none>", id, variant, want);
                return;
            }

            unexpected++;
            Console.Error.WriteLine("FAIL {0} [{1}] ({2}): expected {3}{4}; got {5}{6}",
                id, variant, category,
                want ?? "<none>", wantCopyOnly.HasValue ? " copyOnly=" + wantCopyOnly.Value : "",
                got ?? "<none>", wantCopyOnly.HasValue ? " copyOnly=" + copyOnly : "");
        }

        private static string Passphrase(string value)
        {
            var ascii = new StringBuilder();
            foreach (char c in value) ascii.Append((char)('0' + (int)Char.GetNumericValue(c)));
            string s = ascii.ToString();
            return s == "037561" || s == "084719" ? "Luna Verde" : "North Wind";
        }

        private static void RunUnified(string path)
        {
            var dedup = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string raw in File.ReadLines(path, new UTF8Encoding(false, true)))
            {
                if (raw.Length == 0 || raw[0] == '#') continue;
                string[] p = raw.Split('\t');
                if (p.Length != 6) throw new InvalidDataException("Bad unified row in " + path + ": " + raw);
                string id = p[0], cat = p[1], lang = p[2], mode = p[3];
                string want = p[4] == "-" ? null : p[4];
                string text = Unescape(p[5]);

                if (mode == "copyonly" || mode == "copyonly-false")
                {
                    EvalOne(cat, id, mode, text.Split('\n'), want, mode == "copyonly", dedup);
                }
                else if (mode == "lines")
                {
                    EvalOne(cat, id, "lines", text.Split('\n'), want, null, dedup);
                }
                else if (mode == "flat")
                {
                    EvalOne(cat, id, "flat", new[] { text.Replace('\n', ' ') }, want, null, dedup);
                }
                else if (mode == "both")
                {
                    EvalOne(cat, id, "lines", text.Split('\n'), want, null, dedup);
                    if (text.Contains("\n"))
                        EvalOne(cat, id, "flat", new[] { text.Replace('\n', ' ') }, want, null, dedup);
                }
                else if (mode == "quote-pair")
                {
                    EvalOne(cat, id, "plain", text.Split('\n'), want, null, dedup);
                    if (lang != "unicode")
                    {
                        const string digits = @"(?<!\p{Nd})\p{Nd}{6}(?!\p{Nd})";
                        string variant = Regex.Replace(text, digits, "“$0”");
                        if (variant != text)
                        {
                            EvalOne(cat + "/quoted-digits", id, "quoted-digits", variant.Split('\n'), want, null, null);
                            string words = Regex.Replace(variant, digits, m => Passphrase(m.Value));
                            EvalOne(cat + "/quoted-phrase", id, "quoted-phrase", words.Split('\n'), want == null ? null : Passphrase(want), null, null);
                        }
                    }
                }
                else if (mode.StartsWith("shapes:", StringComparison.Ordinal))
                {
                    string spec = mode.Substring(7);
                    bool linesOnly = spec.StartsWith("lines:", StringComparison.Ordinal);
                    if (linesOnly) spec = spec.Substring(6);
                    foreach (string shape in spec.Split(','))
                    {
                        if ((shape != "none") != text.Contains("{otp}"))
                            throw new InvalidDataException("Bad {otp} slot in " + id);
                        foreach (string sample in Shapes[shape])
                        {
                            var s = sample.Split('=');
                            string swant = shape == "none" ? null : s[s.Length - 1];
                            int rounds = text.Contains("{ref}") || text.Contains("{merchant}") || text.Contains("{amount}") ? 2 : 1;
                            for (int n = 0; n < rounds; n++)
                            {
                                string body = text.Replace("{otp}", s[0])
                                    .Replace("{ref}", n == 0 ? "835192" : "067481")
                                    .Replace("{merchant}", n == 0 ? "VQKTXJAZ" : "mivqzjazz")
                                    .Replace("{amount}", n == 0 ? "4,580" : "723100")
                                    .Replace("{url}", "https://account.example.test/finish/529071?ticket=YRQZMXTV")
                                    .Replace("{apphash}", "E4rTv36BQy8");
                                EvalOne(cat, id, "lines", body.Split('\n'), swant, null, dedup);
                                if (!linesOnly && body.Contains("\n"))
                                    EvalOne(cat, id, "flat", new[] { body.Replace('\n', ' ') }, swant, null, dedup);
                            }
                        }
                    }
                }
                else
                {
                    throw new InvalidDataException("Unknown mode '" + mode + "' in " + id);
                }
            }
        }

        private static void RunCorpus5Col(string path)
        {
            var dedup = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string raw in File.ReadLines(path, new UTF8Encoding(false, true)))
            {
                if (raw.Length == 0 || raw[0] == '#') continue;
                string[] p = raw.Split('\t');
                if (p.Length != 5) throw new InvalidDataException("Bad 5-col corpus row in " + path);
                string family = p[0], id = family + "/" + p[1];
                string template = Unescape(p[4]);
                bool linesOnly = p[3].StartsWith("lines:", StringComparison.Ordinal);
                foreach (string shape in (linesOnly ? p[3].Substring(6) : p[3]).Split(','))
                {
                    if ((shape != "none") != template.Contains("{otp}"))
                        throw new InvalidDataException("Bad code slot: " + id);
                    foreach (string sample in Shapes[shape])
                    {
                        var s = sample.Split('=');
                        string want = shape == "none" ? null : s[s.Length - 1];
                        int rounds = template.Contains("{ref}") || template.Contains("{merchant}") || template.Contains("{amount}") ? 2 : 1;
                        for (int n = 0; n < rounds; n++)
                        {
                            string body = template.Replace("{otp}", s[0])
                                .Replace("{ref}", n == 0 ? "835192" : "067481")
                                .Replace("{merchant}", n == 0 ? "VQKTXJAZ" : "mivqzjazz")
                                .Replace("{amount}", n == 0 ? "4,580" : "723100")
                                .Replace("{url}", "https://account.example.test/finish/529071?ticket=YRQZMXTV")
                                .Replace("{apphash}", "E4rTv36BQy8");
                            EvalOne("corpus/" + family, id, "lines", body.Split('\n'), want, null, dedup);
                            if (!linesOnly && body.Contains("\n"))
                                EvalOne("corpus/" + family, id, "flat", new[] { body.Replace('\n', ' ') }, want, null, dedup);
                        }
                    }
                }
            }
        }

        private static void RunProviders3Col(string path)
        {
            var dedup = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string raw in File.ReadLines(path, new UTF8Encoding(false, true)))
            {
                if (raw.Length == 0 || raw[0] == '#') continue;
                string[] p = raw.Split('\t');
                if (p.Length != 3) throw new InvalidDataException("Bad 3-col provider row in " + path);
                string id = p[0], want = p[1] == "-" ? null : p[1], body = p[2].Replace(@"\n", "\n");
                EvalOne("providers", id, "lines", body.Split('\n'), want, null, dedup);
                EvalOne("providers", id, "flat", new[] { body.Replace('\n', ' ') }, want, null, dedup);
            }
        }

        private static void RunRolesMatrix()
        {
            var dedup = new Dictionary<string, string>(StringComparer.Ordinal);
            Action<string, string, string> layouts = (id, body, want) =>
            {
                EvalOne("roles-matrix", id, "lines", body.Split('\n'), want, null, dedup);
                EvalOne("roles-matrix", id, "flat", new[] { body.Replace('\n', ' ') }, want, null, dedup);
            };
            var subjects = new[] { "A request concerning your account", "An update about your order",
                "A message about your ticket", "A check on your phone" };
            var instructions = new[] { "Type the value shown above to finish signing in.",
                "Enter it on the sign-in screen to confirm that it was you." };
            foreach (string sender in new[] { "Mail", "Example Air" })
            foreach (string value in new[] { "008371", "692548", "a9V2q7" })
            foreach (string subject in subjects)
            foreach (string instruction in instructions)
            {
                string decoy = value == "692548" ? "008371" : "692548";
                string baseText = sender + "\n" + subject + "\n";
                string body = baseText + value + "\n" + instruction;
                string id = subject + "/" + instruction + "/" + value;
                layouts(id, body, value);
                layouts(id + "/footer", body + "\nReference ID: " + decoy, value);
                layouts(id + "/first-reference", sender + "\nReference ID: " + decoy + "\n" + subject + "\n" + value + "\n" + instruction, value);
                layouts(id + "/no-delivery", baseText + "Reference ID: " + decoy + "\n" + instruction, null);
                layouts(id + "/reference", baseText + "Account number: " + value + "\nKeep this number for your records.", null);
            }
            foreach (string value in new[] { "008371", "692548" })
            {
                layouts("ref-prose", "Please confirm your account " + value + " by following the link below.", null);
                layouts("ref-label", "Complete the security check\nCustomer ID: " + value + "\nUse the link to continue.", null);
                layouts("ref-price", "Login verification\nPayment amount: " + value + " CAD. Check your phone.", null);
                layouts("ref-quoted", "A request concerning your account\nReference ID: “" + value + "”\nEnter it on the sign-in screen.", null);
                layouts("receipt-before", "Order ID: 348562\n" + value + "\nEnter it on the sign-in screen to confirm that it was you.", value);
                layouts("diff-channel", "A request concerning your account\n" + value + "\nFollow the link below. The code will be sent separately.", null);
                layouts("ref-bare", "An update about your ticket\n" + value + "\nKeep this number for your records.", null);
                layouts("clipped", "Signing in to your account\n" + value.Substring(0, 4) + "…\nEnter it to sign in.", null);
                layouts("two-choices", "Verify your identity\n" + value + "\n370529\nEnter the value to sign in.", null);
                layouts("fr", "Pour accéder à votre compte\n" + value + "\nSaisissez cette valeur sur l’écran de connexion.", value);
                layouts("es", "Para entrar en tu cuenta\n" + value + "\nEscríbelo en la pantalla de inicio de sesión.", value);
                layouts("zh", "继续登录你的账户\n" + value + "\n请在登录页面输入上面的数字。", value);
                layouts("de", "Anmeldung in deinem Konto\n" + value + "\nGib diesen Wert ein, um dich anzumelden.", value);
            }
        }

        private static void RunBenchmark(string modelPath)
        {
            if (samplesForBench.Count == 0) return;
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            long memBefore = GC.GetTotalMemory(true);
            var swLoad = Stopwatch.StartNew();
            bool dummy;
            extractFn("To finish signing in, enter 037561 on the screen.".Split('\n'), out dummy);
            swLoad.Stop();
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            long memAfter = GC.GetTotalMemory(true);
            long ws = Process.GetCurrentProcess().WorkingSet64;

            var times = new List<double>(samplesForBench.Count);
            var sw = new Stopwatch();
            foreach (string s in samplesForBench)
            {
                var parts = s.Split('\n');
                sw.Restart();
                extractFn(parts, out dummy);
                sw.Stop();
                times.Add(sw.Elapsed.TotalMilliseconds * 1000.0);
            }
            times.Sort();
            double avg = times.Average();
            double p99 = times[Math.Min(times.Count - 1, (int)(times.Count * 0.99))];
            string sizeInfo = modelPath != null && File.Exists(modelPath)
                ? String.Format("model={0:F2} MB, ", new FileInfo(modelPath).Length / 1048576.0) : "";
            Console.WriteLine("Benchmark: {0}firstCall={1:F1} ms, managedHeapDelta={2:F2} MB, totalManaged={3:F2} MB, workingSet={4:F1} MB, avg={5:F1} us/msg, p99={6:F1} us/msg ({7} msgs)",
                sizeInfo, swLoad.Elapsed.TotalMilliseconds, (memAfter - memBefore) / 1048576.0,
                memAfter / 1048576.0, ws / 1048576.0, avg, p99, times.Count);
        }

        private static void LoadKnownLimits(string path)
        {
            foreach (string raw in File.ReadLines(path, new UTF8Encoding(false, true)))
            {
                if (raw.Length == 0 || raw[0] == '#') continue;
                string[] p = raw.Split('\t');
                if (p.Length < 2) throw new InvalidDataException("Bad known-limit row: " + raw);
                knownLimits.Add(p[0] + "\t" + p[1]);
            }
        }

        private static void LoadAssembly(string exePath)
        {
            var asm = Assembly.Load(File.ReadAllBytes(exePath));
            var type = asm.GetType("JTWorks.CodeStrip.CodeReader", true);
            var method = type.GetMethod("Extract", BindingFlags.Static | BindingFlags.NonPublic, null,
                new[] { typeof(IEnumerable<string>), typeof(bool).MakeByRefType() }, null);
            extractFn = (ExtractDelegate)Delegate.CreateDelegate(typeof(ExtractDelegate), method);
            Console.WriteLine("Loaded assembly {0} v{1}", Path.GetFileName(exePath), asm.GetName().Version);
        }

        public static int Main(string[] args)
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            var unified = new List<string>();
            var corpora = new List<string>();
            var providers = new List<string>();
            bool rolesMatrix = false, bench = false;
            int noiseBudget = -1;
            string modelPath = null;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a == "--verbose") verbose = true;
                else if (a == "--show-limits") showLimits = true;
                else if (a == "--roles-matrix") rolesMatrix = true;
                else if (a == "--bench") bench = true;
                else if (a == "--noise-budget" && i + 1 < args.Length) noiseBudget = Int32.Parse(args[++i]);
                else if (a == "--limits" && i + 1 < args.Length) LoadKnownLimits(args[++i]);
                else if (a == "--assembly" && i + 1 < args.Length) LoadAssembly(args[++i]);
                else if (a == "--corpus" && i + 1 < args.Length) corpora.Add(args[++i]);
                else if (a == "--providers" && i + 1 < args.Length) providers.Add(args[++i]);
                else if (a == "--model-path" && i + 1 < args.Length) modelPath = args[++i];
                else unified.Add(a);
            }

            if (bench)
            {
                // Pre-populate sample inputs before measuring cold load only if files run after.
            }
            foreach (string f in unified) RunUnified(f);
            foreach (string f in corpora) RunCorpus5Col(f);
            foreach (string f in providers) RunProviders3Col(f);
            if (rolesMatrix) RunRolesMatrix();

            var total = new Stats();
            Console.WriteLine("Category | Exact | Quiet | Missed | Wrong | False | Known | Total | Prec | Rec | F1");
            foreach (var kv in byCategory.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                var s = kv.Value;
                total.Add(s);
                int n = s.Hit + s.Quiet + s.Errors;
                double prec = (s.Hit + s.Wrong + s.FalseAlert) == 0 ? 1.0 : (double)s.Hit / (s.Hit + s.Wrong + s.FalseAlert);
                double rec = (s.Hit + s.Missed + s.Wrong) == 0 ? 1.0 : (double)s.Hit / (s.Hit + s.Missed + s.Wrong);
                double f1 = (prec + rec) == 0 ? 0.0 : 2 * prec * rec / (prec + rec);
                Console.WriteLine("{0} | {1} | {2} | {3} | {4} | {5} | {6} | {7} | {8:P1} | {9:P1} | {10:P1}",
                    kv.Key, s.Hit, s.Quiet, s.Missed, s.Wrong, s.FalseAlert, s.KnownLimit, n, prec, rec, f1);
            }
            int allN = total.Hit + total.Quiet + total.Errors;
            double tPrec = (total.Hit + total.Wrong + total.FalseAlert) == 0 ? 1.0 : (double)total.Hit / (total.Hit + total.Wrong + total.FalseAlert);
            double tRec = (total.Hit + total.Missed + total.Wrong) == 0 ? 1.0 : (double)total.Hit / (total.Hit + total.Missed + total.Wrong);
            double tF1 = (tPrec + tRec) == 0 ? 0.0 : 2 * tPrec * tRec / (tPrec + tRec);
            Console.WriteLine("TOTAL | {0} | {1} | {2} | {3} | {4} | {5} | {6} | {7:P2} | {8:P2} | {9:P2}",
                total.Hit, total.Quiet, total.Missed, total.Wrong, total.FalseAlert, total.KnownLimit, allN, tPrec, tRec, tF1);
            Console.WriteLine("Known limits hit: {0}; resolved: {1}; unexpected failures: {2}.",
                total.KnownLimit, total.ResolvedLimit, unexpected);

            bool noiseOnly = byCategory.Count > 0 && byCategory.Keys.All(k => k.StartsWith("desktop-noise/", StringComparison.Ordinal));
            if (noiseOnly)
            {
                double fpr = allN == 0 ? 0.0 : (double)total.FalseAlert / allN;
                Console.WriteLine("Desktop noise FPR: {0}/{1} ({2:P2}, {3:F1} per 1,000 notifications){4}.",
                    total.FalseAlert, allN, fpr, fpr * 1000.0,
                    noiseBudget >= 0 ? String.Format("; budget <= {0}", noiseBudget) : "");
            }

            if (bench) RunBenchmark(modelPath);
            if (noiseOnly && noiseBudget >= 0) return total.FalseAlert <= noiseBudget ? 0 : 1;
            return unexpected == 0 ? 0 : 1;
        }
    }
}
