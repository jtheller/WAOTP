using System;
using System.Collections.Generic;
using System.Linq;

namespace JTWorks.CodeStrip
{
    internal static class Checks
    {
        private static int count, failed;
        private static void Check(bool ok, string label)
        {
            count++;
            if (!ok) { Console.Error.WriteLine("FAIL: " + label); failed++; }
        }

        private static void Code(string expected, params string[] elements)
        {
            string actual = CodeReader.Extract(elements);
            Check(actual == expected, String.Join(" | ", elements) + " -> " + (actual ?? "<none>") + " (expected " + (expected ?? "<none>") + ")");
        }

        public static int Main()
        {
            Code("004812", "订单 765432，验证码 004812，五分钟内有效。");
            Code("001204", "银行", "验证码：００１２０４。请勿泄露。");
            Code("9012", "驗證碼", "9012");
            Code("008214", "【邮件】", "008214");
            Code("A7b9C2", "A7b9C2");
            Code("aK04p9", "验证码为 aK04p9");
            Code("123456", "G-123456 is your Google verification code.");
            Code("120034", "Your sign-in code is 120 034.");
            Code("002948", "动态口令：002-948，请在 5 分钟内使用");
            Code("AB12-CD34", "Your security code is AB12-CD34");
            Code("482910", "482910 是您的验证码，请勿告知他人");
            Code("482910", "482910 is your one-time password");
            Code("BLUE", "Access code: BLUE.");
            Code("panda", "验证码：panda");
            Code("春风", "本次口令：「春风」");
            Code("青山见", "动态口令：青山见。");
            Code("青山见", "本次验证码为青山见。");
            Code("003246", "验证码", "【应用签名】您的验证码是 003246");
            Code("Blue Moon", "Your code is “Blue Moon”.");
            Code("001245", "001245，5分钟内有效");
            Code("012345", "0145", "您的验证码", "012345");
            Code("008215", "Line2", "008215");
            Code("044221", "【示例】044221");
            Code("9b7Zp2", "Example: 9b7Zp2");
            Code("736191", "Use 736191 to verify your account.");
            Code("099412", "Your verification code for Example is 099412.");
            Code("051202", "Your one-time passcode (OTP) is 051202");
            Code("012349", "验证码是 0 1 2 3 4 9。");
            Code("000042", "验证码：０００\u200b０４２");
            Code("2026", "PIN: 2026");
            Code(null, "订单号", "123456");
            Code(null, "包裹的物流单号是 1234567890");
            Code(null, "您的快递已签收");
            Code(null, "Error code: 004812");
            Code(null, "Error code", "004812");
            Code(null, "Promo code: 582419");
            Code(null, "验证码：已发送到手机");
            Code(null, "订单金额 ¥1234.56，卡尾号 4821");
            Code(null, "2026-11-30");
            Code(null, "20261130");
            Code(null, "2026");
            Code(null, "Call +1 415-555-1212");
            Code(null, "验证码：13800138000");
            Code(null, "验证码：123456.78");
            Code(null, "验证码：123,456.00");
            Code(null, "系统升级", "v1.2026.1000");
            Code(null, "Verification code expires in 5 minutes");
            Code(null, "Login code", "https://example.test/123456");
            Code(null, "1234567890123456");
            Code(null, "晚上一起吃饭？");
            Code(null, "HELLO");
            Code(null, "", null);

            var start = DateTimeOffset.UtcNow;
            var cursor = new ToastCursor(start);
            var old = Tuple.Create(1u, start.AddDays(-1));
            var next = Tuple.Create(2u, start.AddSeconds(1));
            var other = Tuple.Create(3u, start.AddSeconds(1));
            Func<IEnumerable<Tuple<uint, DateTimeOffset>>, uint[]> advance = items =>
                cursor.Advance(items, n => n.Item1, n => n.Item2).Select(n => n.Item1).ToArray();
            Check(advance(new[] { old, next }).SequenceEqual(new[] { 2u }), "skip history, keep arrivals during startup");
            Check(advance(new[] { next, old, other }).SequenceEqual(new[] { 3u }), "new ID even at same timestamp");
            Check(advance(new[] { next, other }).Length == 0, "dismissal and repeated scans do not replay");
            var replacement = Tuple.Create(2u, start.AddSeconds(3));
            Check(advance(new[] { replacement, other }).SequenceEqual(new[] { 2u }), "updated toast ID");
            Check(advance(new[] { other }).Length == 0, "prune dismissed IDs");
            Check(advance(new[] { other, replacement }).SequenceEqual(new[] { 2u }), "reused ID after removal");
            Check(!new ToastCursor(start.AddHours(1)).Advance(new[] { replacement }, n => n.Item1, n => n.Item2).Any(), "no replay on resume");

            Console.WriteLine("{0}/{1} checks passed.", count - failed, count);
            return failed == 0 ? 0 : 1;
        }
    }
}
