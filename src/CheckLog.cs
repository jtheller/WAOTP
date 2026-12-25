using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace JTWorks.CodeStrip
{
    internal sealed class CheckEntry
    {
        internal DateTimeOffset CheckedAt;
        internal string Version;
        internal uint NotificationId;
        internal DateTimeOffset CreationTime;
        internal string Binding;
        internal string AppId;
        internal string AppName;
        internal bool Muted;
        internal string Outcome;
        internal string Code;
        internal bool CopyOnly;
        internal string[] Elements;
        internal ExtractTrace Trace;
        internal string Error;
    }

    // Rolling local JSONL log keeping only the most recent notification checks
    // (20 by default) so missed or misclassified toasts can be inspected on
    // the device where WAOTP ran. Stays strictly on-device and never uploads.
    internal sealed class CheckLog
    {
        internal const int MaxEntries = 20;
        internal const int MaxElements = 32;
        internal const int MaxElementChars = 4096;
        private const int MaxExistingFileBytes = 1024 * 1024;
        private const int MaxExistingLineBytes = 64 * 1024;

        internal static string DefaultPath
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "JTWorks", "WAOTP", "recent-checks.jsonl");
            }
        }

        private readonly object sync = new object();
        private readonly string path;
        private readonly int maxEntries;
        private readonly List<string> lines = new List<string>();
        private bool loaded;

        internal CheckLog(string path) : this(path, MaxEntries) { }

        internal CheckLog(string path, int maxEntries)
        {
            this.path = path;
            this.maxEntries = maxEntries < 1 ? 1 : maxEntries;
        }

        internal void Record(CheckEntry entry)
        {
            if (entry == null || String.IsNullOrWhiteSpace(path)) return;
            string line = FormatEntry(entry);
            lock (sync)
            {
                if (!loaded) LoadLocked();
                lines.Add(line);
                while (lines.Count > maxEntries) lines.RemoveAt(0);
                PersistLocked();
            }
        }

        private void LoadLocked()
        {
            loaded = true;
            try
            {
                if (!File.Exists(path) || HasReparsePoint(path)) return;
                string dir = Path.GetDirectoryName(path);
                if (!String.IsNullOrEmpty(dir) && HasReparsePointInChain(dir)) return;
                var info = new FileInfo(path);
                if (info.Length <= 0 || info.Length > MaxExistingFileBytes) return;
                string[] existing = File.ReadAllLines(path, Encoding.UTF8);
                foreach (string raw in existing)
                {
                    if (String.IsNullOrEmpty(raw)) continue;
                    string trimmed = raw.Trim();
                    if (trimmed.Length < 2 || trimmed[0] != '{' || trimmed[trimmed.Length - 1] != '}') continue;
                    if (Encoding.UTF8.GetByteCount(trimmed) > MaxExistingLineBytes) continue;
                    lines.Add(trimmed);
                }
                if (lines.Count > maxEntries)
                    lines.RemoveRange(0, lines.Count - maxEntries);
            }
            catch (IOException) { lines.Clear(); }
            catch (UnauthorizedAccessException) { lines.Clear(); }
            catch (System.Security.SecurityException) { lines.Clear(); }
            catch (ArgumentException) { lines.Clear(); }
        }

        private void PersistLocked()
        {
            string temp = null;
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (String.IsNullOrEmpty(dir)) return;
                if (HasReparsePointInChain(dir)) return;
                Directory.CreateDirectory(dir);
                if (HasReparsePoint(dir)) return;
                if (File.Exists(path) && HasReparsePoint(path)) return;

                var sb = new StringBuilder();
                foreach (string line in lines) sb.Append(line).Append('\n');
                byte[] bytes = new UTF8Encoding(false).GetBytes(sb.ToString());

                temp = Path.Combine(dir, ".recent-checks-" + Guid.NewGuid().ToString("N") + ".tmp");
                using (var fs = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    fs.Write(bytes, 0, bytes.Length);
                    fs.Flush();
                }

                if (File.Exists(path))
                {
                    if (HasReparsePoint(path)) return;
                    File.Replace(temp, path, null);
                }
                else
                {
                    File.Move(temp, path);
                }
                temp = null;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (System.Security.SecurityException) { }
            catch (ArgumentException) { }
            catch (NotSupportedException) { }
            finally
            {
                if (temp != null)
                {
                    try { if (File.Exists(temp)) File.Delete(temp); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }

        private static bool HasReparsePoint(string target)
        {
            return (File.GetAttributes(target) & FileAttributes.ReparsePoint) != 0;
        }

        // Refuse junctions/symlinks on WAOTP's own data directory chain.
        private static bool HasReparsePointInChain(string dir)
        {
            string current = dir;
            for (int depth = 0; depth < 2 && !String.IsNullOrEmpty(current); depth++)
            {
                if (Directory.Exists(current) && HasReparsePoint(current)) return true;
                string parent = Path.GetDirectoryName(current);
                if (parent == current) break;
                current = parent;
            }
            return false;
        }

        internal static string FormatEntry(CheckEntry entry)
        {
            bool truncated = false;
            var rawElements = entry.Elements ?? new string[0];
            int elementCount = rawElements.Length;
            int takeElements = Math.Min(elementCount, MaxElements);
            if (takeElements < elementCount) truncated = true;

            var sb = new StringBuilder(512);
            sb.Append('{');
            AppendField(sb, "checkedAt", entry.CheckedAt.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture), false);
            AppendField(sb, "version", entry.Version, true);
            sb.Append(",\"id\":").Append(entry.NotificationId.ToString(CultureInfo.InvariantCulture));
            AppendField(sb, "creationTime", entry.CreationTime.ToString("o", CultureInfo.InvariantCulture), true);
            AppendField(sb, "binding", entry.Binding, true);
            AppendField(sb, "appId", entry.AppId, true);
            AppendField(sb, "appName", entry.AppName, true);
            AppendBool(sb, "muted", entry.Muted);
            AppendField(sb, "outcome", entry.Outcome, true);
            AppendField(sb, "code", entry.Code, true);
            AppendBool(sb, "copyOnly", entry.CopyOnly);
            if (entry.Error != null) AppendField(sb, "error", entry.Error, true);

            // Detect per-element truncation before emitting the flag.
            var clipped = new string[takeElements];
            for (int i = 0; i < takeElements; i++)
            {
                string el = rawElements[i];
                if (el != null && el.Length > MaxElementChars)
                {
                    int cut = MaxElementChars;
                    if (Char.IsHighSurrogate(el[cut - 1])) cut--;
                    clipped[i] = el.Substring(0, cut);
                    truncated = true;
                }
                else
                {
                    clipped[i] = el;
                }
            }

            AppendBool(sb, "truncated", truncated);
            if (truncated) sb.Append(",\"elementCount\":").Append(elementCount.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"elements\":[");
            for (int i = 0; i < clipped.Length; i++)
            {
                if (i > 0) sb.Append(',');
                AppendJsonString(sb, clipped[i]);
            }
            sb.Append(']');

            sb.Append(",\"diag\":");
            if (entry.Trace == null)
            {
                sb.Append("null");
            }
            else
            {
                var t = entry.Trace;
                sb.Append('{');
                AppendField(sb, "stage", t.Stage, false);
                AppendField(sb, "reason", t.Reason, true);
                sb.Append(",\"normalizedLength\":").Append(t.NormalizedLength.ToString(CultureInfo.InvariantCulture));
                AppendField(sb, "domainCode", t.DomainCode, true);
                AppendBool(sb, "hasAuthIntent", t.HasAuthIntent);
                AppendBool(sb, "hasDetails", t.HasDetails);
                AppendBool(sb, "hasSupportingText", t.HasSupportingText);
                AppendBool(sb, "hasVisibleNoise", t.HasVisibleNoise);
                AppendBool(sb, "requiresValue", t.RequiresValue);
                AppendBool(sb, "genericOnly", t.GenericOnly);
                sb.Append(",\"candidateCount\":").Append(t.CandidateCount.ToString(CultureInfo.InvariantCulture));
                AppendField(sb, "fallback", t.Fallback, true);
                sb.Append(",\"fallbackScore\":").Append(t.FallbackScore.ToString(CultureInfo.InvariantCulture));
                AppendDouble(sb, "gateScore", t.GateScore);
                AppendDouble(sb, "gateThreshold", t.GateThreshold);
                AppendField(sb, "bestValue", t.BestValue, true);
                AppendDouble(sb, "bestScore", t.BestScore);
                AppendField(sb, "secondValue", t.SecondValue, true);
                AppendDouble(sb, "secondScore", t.SecondScore);
                sb.Append('}');
            }
            sb.Append('}');
            return sb.ToString();
        }

        private static void AppendField(StringBuilder sb, string name, string value, bool comma)
        {
            if (comma) sb.Append(',');
            AppendJsonString(sb, name);
            sb.Append(':');
            AppendJsonString(sb, value);
        }

        private static void AppendBool(StringBuilder sb, string name, bool value)
        {
            sb.Append(',');
            AppendJsonString(sb, name);
            sb.Append(':').Append(value ? "true" : "false");
        }

        private static void AppendDouble(StringBuilder sb, string name, double? value)
        {
            sb.Append(',');
            AppendJsonString(sb, name);
            sb.Append(':');
            if (!value.HasValue || Double.IsNaN(value.Value) || Double.IsInfinity(value.Value))
                sb.Append("null");
            else
                sb.Append(Math.Round(value.Value, 4).ToString("0.####", CultureInfo.InvariantCulture));
        }

        private static void AppendJsonString(StringBuilder sb, string value)
        {
            if (value == null) { sb.Append("null"); return; }
            sb.Append('"');
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); continue;
                    case '\\': sb.Append("\\\\"); continue;
                    case '\b': sb.Append("\\b"); continue;
                    case '\f': sb.Append("\\f"); continue;
                    case '\n': sb.Append("\\n"); continue;
                    case '\r': sb.Append("\\r"); continue;
                    case '\t': sb.Append("\\t"); continue;
                }
                if (Char.IsHighSurrogate(c))
                {
                    if (i + 1 < value.Length && Char.IsLowSurrogate(value[i + 1]))
                    {
                        sb.Append(c).Append(value[i + 1]);
                        i++;
                    }
                    else
                    {
                        AppendUnicodeEscape(sb, c);
                    }
                    continue;
                }
                if (Char.IsLowSurrogate(c) || c < 0x20 || ShouldEscapeVisibleCodeUnit(c))
                {
                    AppendUnicodeEscape(sb, c);
                    continue;
                }
                sb.Append(c);
            }
            sb.Append('"');
        }

        // Escape invisible format/joiner/separator characters as \uXXXX so they
        // stay visible in raw logs while round-tripping verbatim through JSON.
        private static bool ShouldEscapeVisibleCodeUnit(char c)
        {
            return c == '\u00A0' || c == '\u00AD' || c == '\u034F' ||
                c == '\u2007' || c == '\u2028' || c == '\u2029' || c == '\u202F' || c == '\uFEFF' ||
                (c >= '\u200B' && c <= '\u200F') ||
                (c >= '\u202A' && c <= '\u202E') ||
                (c >= '\u2060' && c <= '\u206F') ||
                (c >= '\uFE00' && c <= '\uFE0F') ||
                CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.Format;
        }

        private static void AppendUnicodeEscape(StringBuilder sb, char c)
        {
            sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
        }
    }
}
