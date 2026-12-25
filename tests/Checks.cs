using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;

namespace JTWorks.CodeStrip
{
    // Core unit tests for tray, startup, listener lifetime, notification cursor,
    // and smoke-level CodeReader contract. Full detection evaluation lives in DetectionEval.cs.
    internal static class Checks
    {
        private static int count, failed;
        private static void Check(bool ok, string label)
        {
            count++;
            if (!ok) { Console.Error.WriteLine("FAIL: " + label); failed++; }
        }

        public static int Main()
        {
            LoginStartupChecks.Run(Check);
            ListenerLifetimeChecks.Run(Check);
            Check(BannerPalette.FromAccent(Color.Red).Foreground.ToArgb() == Color.Black.ToArgb() &&
                BannerPalette.FromAccent(Color.Blue).Foreground.ToArgb() == Color.White.ToArgb(),
                "equal-intensity red and blue need different text colours");
            Check(BannerPalette.FromAccent(Color.FromArgb(117, 117, 117)).Foreground.ToArgb() == Color.White.ToArgb() &&
                BannerPalette.FromAccent(Color.FromArgb(118, 118, 118)).Foreground.ToArgb() == Color.Black.ToArgb(),
                "mid-grey uses the higher-contrast ink on either side of the crossover");
            Check(BannerPalette.FromAccent(Color.FromArgb(48, 63, 114, 197)).Background.ToArgb() ==
                Color.FromArgb(63, 114, 197).ToArgb(), "colourization alpha must not make the banner translucent");

            // Smoke checks on CodeReader facade (full matrix runs via DetectionEval.cs).
            bool copyOnly;
            Check(CodeReader.Extract(new[] { "Your verification code is: 048316." }, out copyOnly) == "048316" && !copyOnly,
                "ordinary verification message extracts and allows autofill");
            Check(CodeReader.Extract(new[] { "@login.example.test #071934" }, out copyOnly) == "071934" && copyOnly,
                "origin-bound SMS extracts and stays copy-only");
            Check(CodeReader.Extract(null, out copyOnly) == null && !copyOnly,
                "null input returns null safely");

            // Length-prefixed line hashing prevents boundary collisions.
            Check(NotificationMonitor.HashLines(new[] { "a\nb", "c" }) !=
                NotificationMonitor.HashLines(new[] { "a", "b\nc" }),
                "notification digest distinguishes line boundaries");

            // Soft hyphen (U+00AD) and CGJ (U+034F) are stripped like other invisible format marks.
            Check(CodeReader.Extract(new[] { "Example Air", "Verification code: 482\u00AD91\u034F0 Please use this code." }, out copyOnly) == "482910" && !copyOnly,
                "invisible soft hyphen and combining grapheme joiner inside code are stripped");

            // Adaptive fallback poll interval keeps resident CPU bounded under heavy Action Center backlogs.
            Check(NotificationMonitor.FallbackIntervalMs(0) == 1000 &&
                NotificationMonitor.FallbackIntervalMs(50) == 1000 &&
                NotificationMonitor.FallbackIntervalMs(331) == 2000 &&
                NotificationMonitor.FallbackIntervalMs(2000) == 4000,
                "fallback poll interval scales smoothly between 1s and 4s");

            // CodeReader trace parity and branch reporting.
            ExtractTrace trace;
            bool traceCopyOnly;
            Check(CodeReader.Extract(null, out traceCopyOnly, out trace) == null &&
                !traceCopyOnly && trace != null && trace.Stage == "input" && trace.Reason == "null-input",
                "trace records null input without changing result");
            Check(CodeReader.Extract(new[] { "   " }, out traceCopyOnly, out trace) == null &&
                trace.Stage == "input" && trace.Reason == "empty",
                "trace records empty input");
            Check(CodeReader.Extract(new[] { "Your verification code is: 048316." }, out traceCopyOnly, out trace) == "048316" &&
                !traceCopyOnly && trace.Stage == "direct" && trace.Reason == "direct-bound" && trace.Fallback == "048316",
                "trace records direct bound credential");
            Check(CodeReader.Extract(new[] { "@login.example.test #071934" }, out traceCopyOnly, out trace) == "071934" &&
                traceCopyOnly && trace.Stage == "domain" && trace.Reason == "domain-bound",
                "trace records domain-bound SMS");
            Check(CodeReader.Extract(new[] { "Build #412 succeeded with SHA-256 checksum 4b5fef17." }, out traceCopyOnly, out trace) == null &&
                trace.Stage == "arbitrate" && trace.GateScore.HasValue && trace.GateThreshold.HasValue,
                "trace records statistical gate decision on quiet desktop text");

            // Rolling local check log: retains last 20 checks across reloads, escapes
            // invisible chars visibly, truncates oversized payloads, skips corrupt lines.
            string tempDir = Path.Combine(Path.GetTempPath(), "WAOTP-checklog-" + Guid.NewGuid().ToString("N"));
            try
            {
                string logPath = Path.Combine(tempDir, "recent-checks.jsonl");
                var log = new CheckLog(logPath);
                for (int i = 1; i <= 25; i++)
                {
                    log.Record(new CheckEntry
                    {
                        CheckedAt = DateTimeOffset.UtcNow,
                        Version = "2.5.2.0",
                        NotificationId = (uint)i,
                        CreationTime = DateTimeOffset.UtcNow,
                        Binding = "ToastGeneric",
                        AppId = "com.example.app",
                        AppName = "Example",
                        Outcome = i == 25 ? "no-code" : "shown",
                        Code = i == 25 ? null : i.ToString("D6"),
                        Elements = i == 25
                            ? new[] { "Line\u00AD1\u034F\u200B\u2028\"quoted\"\\end", "验证码 😊" }
                            : new[] { "Check " + i }
                    });
                }
                string[] written = File.ReadAllLines(logPath, Encoding.UTF8);
                Check(written.Length == CheckLog.MaxEntries &&
                    written[0].Contains("\"id\":6,") &&
                    written[written.Length - 1].Contains("\"id\":25,") &&
                    written[written.Length - 1].Contains("\\u00ad") &&
                    written[written.Length - 1].Contains("\\u034f") &&
                    written[written.Length - 1].Contains("\\u200b") &&
                    written[written.Length - 1].Contains("\\u2028") &&
                    written[written.Length - 1].Contains("\\\"quoted\\\"\\\\end") &&
                    written[written.Length - 1].Contains("验证码 😊"),
                    "check log keeps last 20 entries and escapes invisible characters visibly");

                // Reload after corrupt line appended, then verify eviction keeps 20 valid lines.
                File.AppendAllText(logPath, "not-json\n", Encoding.UTF8);
                var reloaded = new CheckLog(logPath);
                var longText = new string('x', CheckLog.MaxElementChars + 10);
                reloaded.Record(new CheckEntry
                {
                    CheckedAt = DateTimeOffset.UtcNow,
                    Version = "2.5.2.0",
                    NotificationId = 26u,
                    CreationTime = DateTimeOffset.UtcNow,
                    Binding = "ToastGeneric",
                    Outcome = "no-code",
                    Elements = new[] { longText, "lone-\ud800-surrogate" }
                });
                string[] afterReload = File.ReadAllLines(logPath, Encoding.UTF8);
                Check(afterReload.Length == CheckLog.MaxEntries &&
                    afterReload[0].Contains("\"id\":7,") &&
                    afterReload[afterReload.Length - 1].Contains("\"id\":26,") &&
                    afterReload[afterReload.Length - 1].Contains("\"truncated\":true") &&
                    afterReload[afterReload.Length - 1].Contains("\\ud800"),
                    "check log reloads across restarts, ignores corrupt lines, truncates oversized text, and escapes lone surrogates");

                var manyElements = Enumerable.Range(0, CheckLog.MaxElements + 5).Select(n => "e" + n).ToArray();
                string manyLine = CheckLog.FormatEntry(new CheckEntry
                {
                    CheckedAt = DateTimeOffset.UtcNow,
                    Version = "2.5.2.0",
                    NotificationId = 27u,
                    CreationTime = DateTimeOffset.UtcNow,
                    Binding = "ToastGeneric",
                    Outcome = "no-code",
                    Elements = manyElements
                });
                Check(manyLine.Contains("\"truncated\":true") && manyLine.Contains("\"elementCount\":37") &&
                    !manyLine.Contains("\"e36\""),
                    "check log caps element count and reports original elementCount");
            }
            finally
            {
                try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); }
                catch (IOException) { }
            }

            // Per-app mute store (keyed by AppUserModelId, case-insensitive).
            var store = new MutedAppStore(new[] { "com.example.chat\tChat App", "bad-empty\t", "" });
            Check(store.Count == 2 && store.IsMuted("COM.EXAMPLE.CHAT") && !store.IsMuted("other.app") && !store.IsMuted(null),
                "muted app store loads serialized entries and matches case-insensitively");
            Check(!store.Mute("  ", "Blank") && store.Mute("org.ci.app", "CI Bot") && store.IsMuted("org.ci.app"),
                "muted app store rejects empty IDs and adds new senders");
            var roundTrip = new MutedAppStore(store.Serialize());
            Check(roundTrip.Count == 3 && roundTrip.Snapshot().Any(e => e.Key == "org.ci.app" && e.Value == "CI Bot"),
                "muted app store round-trips serialized AppUserModelId and label");
            Check(roundTrip.Unmute("COM.EXAMPLE.CHAT") && !roundTrip.IsMuted("com.example.chat") && roundTrip.Count == 2,
                "muted app store unmutes cleanly");

            var start = DateTimeOffset.UtcNow;
            var cursor = new ToastCursor(start);
            var old = Tuple.Create(1u, start.AddDays(-1));
            var next = Tuple.Create(2u, start.AddSeconds(1));
            var other = Tuple.Create(3u, start.AddSeconds(1));
            Func<IEnumerable<Tuple<uint, DateTimeOffset>>, uint[]> advance = items =>
                cursor.Advance(items, n => n.Item1, n => n.Item2, n => "unchanged").Select(n => n.Item1).ToArray();
            Check(advance(new[] { old, next }).SequenceEqual(new[] { 2u }), "skip history, keep arrivals during startup");
            Check(advance(new[] { next, old, other }).SequenceEqual(new[] { 3u }), "new ID even at same timestamp");
            Check(advance(new[] { next, other }).Length == 0, "dismissal and repeated scans do not replay");
            var replacement = Tuple.Create(2u, start.AddSeconds(3));
            Check(advance(new[] { replacement, other }).SequenceEqual(new[] { 2u }), "updated toast ID");
            Check(advance(new[] { other }).Length == 0, "prune dismissed IDs");
            Check(advance(new[] { other, replacement }).SequenceEqual(new[] { 2u }), "reused ID after removal");
            Check(!new ToastCursor(start.AddHours(1)).Advance(new[] { replacement }, n => n.Item1, n => n.Item2, n => "unchanged").Any(), "no replay on resume");

            var revisionCursor = new ToastCursor(start);
            var loading = Tuple.Create(4u, start.AddSeconds(1), "subject only");
            var complete = Tuple.Create(4u, loading.Item2, "subject and verification code");
            Func<Tuple<uint, DateTimeOffset, string>[], int> revisions = items =>
                revisionCursor.Advance(items, n => n.Item1, n => n.Item2, n => n.Item3).Count();
            Check(revisions(new[] { loading }) == 1, "initial notification text");
            Check(revisions(new[] { complete }) == 1, "body update with unchanged ID and creation time");
            Check(revisionCursor.Accept(4u, "first-code-digest"), "new code from a revised body");
            Check(revisions(new[] { Tuple.Create(4u, complete.Item2, "same code, longer body") }) == 1,
                "body extension is examined");
            Check(!revisionCursor.Accept(4u, "first-code-digest"), "same code from the same toast is not shown twice");
            Check(revisionCursor.Accept(4u, "replacement-code-digest"), "changed code in the same toast is shown");
            revisions(new[] { complete });
            Check(revisions(new[] { complete }) == 0, "unchanged body never replays");
            var historical = Tuple.Create(5u, start.AddDays(-1), "old body");
            Check(revisions(new[] { complete, historical }) == 0, "history stays silent");
            Check(revisions(new[] { complete, Tuple.Create(5u, historical.Item2, "new body") }) == 1,
                "an observed historical notification can receive new content");

            Console.WriteLine("{0}/{1} checks passed.", count - failed, count);
            return failed == 0 ? 0 : 1;
        }
    }
}
