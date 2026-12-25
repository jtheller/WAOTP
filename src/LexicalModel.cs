using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;

namespace JTWorks.CodeStrip
{
    // Compact local cross-lingual lexical scorer (WAC5: 48-bit bucketed hash,
    // uint8 unigram costs, symmetric per-column int8 projections across 9 heads
    // including the Stage A whole-document OTP delivery gate). Keeps ~7.1 MB in
    // RAM for all 485k multilingual subwords with integer dot products.
    internal sealed class LexicalModel
    {
        private const uint MagicWac5 = 0x35434157; // "WAC5"
        private const int HeadCount = 9;
        private const int BucketCount = 65536;
        private const ulong FnvOffset = 14695981039346656037UL;
        private const ulong FnvPrime = 1099511628211UL;

        // Columns: 0=spanLeft, 1=spanRight, 2=spanClause, 3=spanOuter,
        //          4=delivery, 5=refLeft,   6=refRight,   7=refClause,
        //          8=docGate.
        private readonly int[] bucketStart = new int[BucketCount + 1];
        private readonly uint[] hashSuffix;
        private readonly byte[] cost;
        private readonly sbyte[] weights; // interleaved 9 bytes per subword
        private readonly int spaceCost, costMin;
        private readonly float costStep;
        private readonly float bias, deliveryBias, referenceBias, gateBias;
        private readonly float[] colScales = new float[HeadCount];

        internal static readonly Lazy<LexicalModel> Local = new Lazy<LexicalModel>(() => new LexicalModel());

        internal LexicalModel()
        {
            using (var input = typeof(LexicalModel).Assembly.GetManifestResourceStream("WAOTP.Language.Context"))
            {
                if (input == null) throw new InvalidDataException("Missing embedded lexical model.");
                using (var zip = new GZipStream(input, CompressionMode.Decompress))
                using (var stream = new BufferedStream(zip, 65536))
                using (var r = new BinaryReader(stream))
                {
                    if (r.ReadUInt32() != MagicWac5) throw new InvalidDataException("Unknown lexical model format.");
                    int n = r.ReadInt32();
                    if (n < 1 || n > 600000) throw new InvalidDataException("Invalid vocabulary size.");
                    spaceCost = r.ReadUInt16();
                    costMin = r.ReadUInt16();
                    costStep = r.ReadSingle();
                    bias = r.ReadSingle();
                    deliveryBias = r.ReadSingle();
                    referenceBias = r.ReadSingle();
                    gateBias = r.ReadSingle();
                    for (int k = 0; k < HeadCount; k++) colScales[k] = r.ReadSingle();

                    byte[] counts = ReadExact(r, BucketCount);
                    int sum = 0;
                    for (int b = 0; b < BucketCount; b++)
                    {
                        bucketStart[b] = sum;
                        sum += counts[b];
                    }
                    bucketStart[BucketCount] = sum;
                    if (sum != n) throw new InvalidDataException("Bucket counts do not match vocabulary size.");

                    hashSuffix = new uint[n];
                    byte[] p0 = ReadExact(r, n), p1 = ReadExact(r, n), p2 = ReadExact(r, n), p3 = ReadExact(r, n);
                    for (int b = 0; b < BucketCount; b++)
                    {
                        int lo = bucketStart[b], hi = bucketStart[b + 1];
                        uint acc = 0;
                        for (int i = lo; i < hi; i++)
                        {
                            uint delta = ((uint)p0[i] << 24) | ((uint)p1[i] << 16) | ((uint)p2[i] << 8) | p3[i];
                            acc = i == lo ? delta : acc + delta;
                            hashSuffix[i] = acc;
                        }
                    }

                    cost = ReadExact(r, n);
                    weights = new sbyte[n * HeadCount];
                    byte[] plane = new byte[n];
                    for (int k = 0; k < HeadCount; k++)
                    {
                        ReadInto(r, plane);
                        for (int i = 0; i < n; i++) weights[i * HeadCount + k] = unchecked((sbyte)plane[i]);
                    }
                }
            }
        }

        private static byte[] ReadExact(BinaryReader r, int count)
        {
            byte[] buf = new byte[count];
            ReadInto(r, buf);
            return buf;
        }

        private static void ReadInto(BinaryReader r, byte[] target)
        {
            int offset = 0;
            while (offset < target.Length)
            {
                int read = r.Read(target, offset, target.Length - offset);
                if (read == 0) throw new EndOfStreamException("Truncated lexical model.");
                offset += read;
            }
        }

        private int Find(ulong hash64)
        {
            int b = (int)(hash64 >> 48);
            uint suf = (uint)(hash64 >> 16);
            int lo = bucketStart[b], hi = bucketStart[b + 1];
            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;
                uint v = hashSuffix[mid];
                if (v == suf) return mid;
                if (v < suf) lo = mid + 1; else hi = mid;
            }
            return -1;
        }

        private int TokenCost(int id)
        { return costMin + (int)(cost[id] * costStep + 0.5f); }

        private static ulong Add(ulong h, int b)
        { return unchecked((h ^ (byte)b) * FnvPrime); }

        private static ulong HashRune(ulong h, int c)
        {
            if (c < 128) return Add(h, c);
            if (c < 2048) return Add(Add(h, 192 | (c >> 6)), 128 | (c & 63));
            if (c < 65536) return Add(Add(Add(h, 224 | (c >> 12)), 128 | ((c >> 6) & 63)), 128 | (c & 63));
            return Add(Add(Add(Add(h, 240 | (c >> 18)), 128 | ((c >> 12) & 63)), 128 | ((c >> 6) & 63)), 128 | (c & 63));
        }

        private struct Piece { internal int Row, Start, End; }

        private void SegmentWord(List<Piece> list, string word, int start, int end)
        {
            string lower = word.ToLowerInvariant();
            var cp = new int[lower.Length + 1];
            int n = 1;
            cp[0] = 0x2581;
            for (int i = 0; i < lower.Length; i++)
            {
                cp[n++] = Char.ConvertToUtf32(lower, i);
                if (cp[n - 1] > 0xffff) i++;
            }
            var best = new int[n + 1];
            var from = new int[n + 1];
            var row = new int[n + 1];
            for (int i = 1; i <= n; i++) { best[i] = Int32.MaxValue; row[i] = -1; }
            for (int i = 0; i < n; i++)
            {
                ulong h = FnvOffset;
                for (int j = i; j < n && j < i + 64; j++)
                {
                    h = HashRune(h, cp[j]);
                    int id = Find(h);
                    if (id < 0 && j != i) continue;
                    int score = best[i] + (id >= 0 ? TokenCost(id) : (i == 0 ? spaceCost : 20000));
                    if (score < best[j + 1]) { best[j + 1] = score; from[j + 1] = i; row[j + 1] = id; }
                }
            }
            int first = list.Count;
            for (int j = n; j > 0; j = from[j])
                if (row[j] >= 0) list.Add(new Piece { Row = row[j], Start = start, End = end });
            list.Reverse(first, list.Count - first);
        }

        internal Document Read(string text) { return new Document(this, text); }

        internal sealed class Document
        {
            private readonly LexicalModel model;
            private readonly List<Piece> pieces = new List<Piece>();
            private readonly List<int> boundaries = new List<int>();
            private readonly int length;

            internal Document(LexicalModel model, string text)
            {
                this.model = model;
                length = text.Length;
                int start = -1;
                for (int i = 0; i <= length;)
                {
                    int step = i < length && Char.IsSurrogatePair(text, i) ? 2 : 1;
                    var cat = i == length ? UnicodeCategory.SpaceSeparator : CharUnicodeInfo.GetUnicodeCategory(text, i);
                    if (cat <= UnicodeCategory.EnclosingMark)
                    {
                        if (start < 0) start = i;
                    }
                    else if (start >= 0)
                    {
                        for (int j = start; j < i;)
                        {
                            int take = Math.Min(i - j, 256);
                            if (Char.IsHighSurrogate(text[j + take - 1])) take--;
                            model.SegmentWord(pieces, text.Substring(j, take), j, j + take);
                            j += take;
                        }
                        start = -1;
                    }
                    if (i < length && Lexicon.ClauseBoundaries.IndexOf(text[i]) >= 0) boundaries.Add(i);
                    i += step;
                }
            }

            private int BoundaryAfter(int at)
            {
                int i = boundaries.BinarySearch(at);
                return i < 0 ? ~i : i;
            }

            private int FirstPieceStartingAtOrAfter(int pos)
            {
                int lo = 0, hi = pieces.Count;
                while (lo < hi) { int m = (lo + hi) >> 1; if (pieces[m].Start < pos) lo = m + 1; else hi = m; }
                return lo;
            }

            private int FirstPieceAfterEnd(int pos)
            {
                int lo = 0, hi = pieces.Count;
                while (lo < hi) { int m = (lo + hi) >> 1; if (pieces[m].End <= pos) lo = m + 1; else hi = m; }
                return lo;
            }

            internal double GateScore()
            {
                int count = Math.Min(pieces.Count, 64);
                if (count < 2) return Double.NegativeInfinity;
                int sum = 0;
                sbyte[] w = model.weights;
                for (int i = 0; i < count; i++) sum += w[pieces[i].Row * HeadCount + 8];
                return model.gateBias + model.colScales[8] * sum / Math.Sqrt(count + 2);
            }

            internal double SpanScore(int a, int b)
            {
                int j = BoundaryAfter(a), k = BoundaryAfter(b);
                int left = j == 0 ? 0 : boundaries[j - 1] + 1;
                int right = k == boundaries.Count ? length : boundaries[k];
                int lo = FirstPieceAfterEnd(a);
                int last = lo - 1;
                while (lo < pieces.Count && pieces[lo].Start < b) lo++;
                int first = lo;
                int outerLeft = left, outerRight = right;
                if ((last < 0 || pieces[last].Start < left) && (first >= pieces.Count || pieces[first].End > right))
                {
                    if (last >= 0) { int prev = BoundaryAfter(pieces[last].Start); left = prev == 0 ? 0 : boundaries[prev - 1] + 1; }
                    if (first < pieces.Count) { int next = BoundaryAfter(pieces[first].End); right = next >= boundaries.Count ? length : boundaries[next]; }
                }
                int s0 = 0, s1 = 0, s2 = 0, s3 = 0;
                int c0 = 0, c1 = 0, c2 = 0, c3 = 0;
                sbyte[] w = model.weights;
                for (int i = last; i >= 0 && last - i < 20 && pieces[i].Start >= left; i--)
                {
                    int o = pieces[i].Row * HeadCount;
                    if (last - i < 12) { s0 += w[o]; c0++; }
                    s2 += w[o + 2]; c2++;
                }
                for (int i = first; i < pieces.Count && i - first < 20 && pieces[i].End <= right; i++)
                {
                    int o = pieces[i].Row * HeadCount;
                    if (i - first < 12) { s1 += w[o + 1]; c1++; }
                    s2 += w[o + 2]; c2++;
                }
                for (int i = 0; i < pieces.Count && c3 < 48; i++)
                {
                    var p = pieces[i];
                    if (p.End <= outerLeft || p.Start >= outerRight) { s3 += w[p.Row * HeadCount + 3]; c3++; }
                }
                float[] sc = model.colScales;
                return model.bias
                    + sc[0] * s0 / Math.Sqrt(c0 + 2)
                    + sc[1] * s1 / Math.Sqrt(c1 + 2)
                    + sc[2] * s2 / Math.Sqrt(c2 + 2)
                    + sc[3] * s3 / Math.Sqrt(c3 + 2);
            }

            internal double ReferenceScore(int start, int end)
            {
                int a = BoundaryAfter(start), b = BoundaryAfter(end);
                int left = a == 0 ? 0 : boundaries[a - 1] + 1;
                int right = b == boundaries.Count ? length : boundaries[b];
                int sl = 0, sr = 0, scl = 0;
                int lc = 0, rc = 0;
                sbyte[] w = model.weights;
                for (int i = FirstPieceStartingAtOrAfter(start) - 1; i >= 0 && lc < 20 && pieces[i].Start >= left; i--)
                {
                    if (pieces[i].End > start) continue;
                    int o = pieces[i].Row * HeadCount;
                    if (lc < 4) sl += w[o + 5];
                    scl += w[o + 7];
                    lc++;
                }
                for (int i = FirstPieceStartingAtOrAfter(end); i < pieces.Count && rc < 20 && pieces[i].End <= right; i++)
                {
                    int o = pieces[i].Row * HeadCount;
                    if (rc < 4) sr += w[o + 6];
                    scl += w[o + 7];
                    rc++;
                }
                if (lc == 0 || lc + rc < 2) return Double.NegativeInfinity;
                float[] sc = model.colScales;
                return model.referenceBias
                    + sc[5] * sl / Math.Sqrt(Math.Min(lc, 4) + 2)
                    + sc[6] * sr / Math.Sqrt(Math.Min(rc, 4) + 2)
                    + sc[7] * scl / Math.Sqrt(lc + rc + 2);
            }

            internal bool ClauseDelivery(int start, int end, out int leftCount, out int totalCount, out double delivery)
            {
                int a = BoundaryAfter(start), b = BoundaryAfter(end);
                int left = a == 0 ? 0 : boundaries[a - 1] + 1;
                int right = b == boundaries.Count ? length : boundaries[b];
                int sum = 0, count = 0;
                sbyte[] w = model.weights;
                for (int i = FirstPieceStartingAtOrAfter(start) - 1; i >= 0 && count < 12 && pieces[i].Start >= left; i--)
                {
                    if (pieces[i].End > start) continue;
                    sum += w[pieces[i].Row * HeadCount + 4];
                    count++;
                }
                leftCount = count;
                for (int i = FirstPieceStartingAtOrAfter(end); i < pieces.Count && count - leftCount < 12 && pieces[i].End <= right; i++)
                {
                    sum += w[pieces[i].Row * HeadCount + 4];
                    count++;
                }
                totalCount = count;
                if (count < 2) { delivery = Double.NegativeInfinity; return false; }
                delivery = model.deliveryBias + model.colScales[4] * sum / Math.Sqrt(count + 2);
                return true;
            }

            internal double DeliveryAfter(string text, int end, out double spanEvidence)
            {
                spanEvidence = Double.NegativeInfinity;
                int first = FirstPieceStartingAtOrAfter(end);
                if (first == pieces.Count || pieces[first].Start - end > 32) return Double.NegativeInfinity;
                for (int i = end; i < pieces[first].Start; i++)
                    if (Char.IsLetterOrDigit(text, i) || text[i] == '…') return Double.NegativeInfinity;
                int k = BoundaryAfter(pieces[first].Start);
                int stop = k == boundaries.Count ? length : boundaries[k];
                int del = 0, right = 0, clause = 0, count = 0;
                sbyte[] w = model.weights;
                for (int i = first; i < pieces.Count && count < 24 && pieces[i].End <= stop; i++)
                {
                    int o = pieces[i].Row * HeadCount;
                    del += w[o + 4];
                    if (count < 12) right += w[o + 1];
                    if (count < 20) clause += w[o + 2];
                    count++;
                }
                float[] sc = model.colScales;
                spanEvidence = model.bias
                    + sc[1] * right / Math.Sqrt(Math.Min(count, 12) + 2)
                    + sc[2] * clause / Math.Sqrt(Math.Min(count, 20) + 2);
                return count < 2 ? Double.NegativeInfinity : model.deliveryBias + sc[4] * del / Math.Sqrt(count + 2);
            }

            internal double PrecedingDelivery(string text, int start, out double spanBefore)
            {
                spanBefore = Double.NegativeInfinity;
                int last = FirstPieceStartingAtOrAfter(start) - 1;
                if (last < 0 || start - pieces[last].End > 32) return Double.NegativeInfinity;
                bool boundary = false;
                for (int j = pieces[last].End; j < start; j++)
                {
                    char c = text[j];
                    if (Char.IsLetterOrDigit(text, j) || c == '…') return Double.NegativeInfinity;
                    if (Lexicon.SentenceBoundaries.IndexOf(c) >= 0) boundary = true;
                }
                if (!boundary) return Double.NegativeInfinity;
                int k = BoundaryAfter(pieces[last].Start);
                int begin = k == 0 ? 0 : boundaries[k - 1] + 1;
                int del = 0, left = 0, clause = 0, count = 0;
                sbyte[] w = model.weights;
                for (int i = last; i >= 0 && count < 24 && pieces[i].Start >= begin; i--)
                {
                    int o = pieces[i].Row * HeadCount;
                    del += w[o + 4];
                    if (count < 12) left += w[o];
                    if (count < 20) clause += w[o + 2];
                    count++;
                }
                if (count < 2) return Double.NegativeInfinity;
                float[] sc = model.colScales;
                spanBefore = model.bias
                    + sc[0] * left / Math.Sqrt(Math.Min(12, count) + 2)
                    + sc[2] * clause / Math.Sqrt(Math.Min(20, count) + 2);
                return model.deliveryBias + sc[4] * del / Math.Sqrt(count + 2);
            }
        }
    }
}
