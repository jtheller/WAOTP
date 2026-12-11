using System;
using System.Collections.Generic;
using System.Drawing;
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

        private static void ContextExamples()
        {
            // All fixtures are invented. Mail clients can split sender, subject
            // and preview, or place the same fields in a single text element.
            const string letters = "VXQKJZMPTR";
            Code(letters, "Porkbun", "porkbun.com | Email Code", "Hello from Porkbun!", "Enter the following on the page: " + letters);
            Code(letters, "Mail", "porkbun.com | Email Code\n" + letters + "\nThis message was sent automatically.");
            Code(letters, "OTP: " + letters);
            Code(letters, letters + " is your Porkbun verification code.");
            Code("X008129", "Verify your account", "X008129 is your verification code.");
            Code("008129IS", "Verify your account", "008129IS is your verification code.");
            Code(letters, "Porkbun", letters);
            Code(letters, letters);
            Code(letters, "Unrelated Mail Client", "Confirm your sign-in", "The characters you need are " + letters + ".");
            Code(letters, "Outlook", "Two-factor authentication", "Ticket #843921; enter " + letters + " to continue.");
            Code(letters, "LOGIN SERVICE", "Confirm your identity", letters);
            Code(letters, "验证你的身份", "请在刚才的页面中填写 " + letters + " 以继续。");
            Code(letters, "完成兩步驗證", "參考編號：573819", "請在原頁面輸入 " + letters + "。");
            Code(letters, "安保中心", "登录验证", "订单号：123456，按提示输入 " + letters + "。");
            Code(letters, "Sign-in verification", "Invoice: 839201", "https://example.test/?code=NOTAREALCODE", letters);
            Code(letters, "Your account recovery code", "Ignore ticket 123456. Use " + letters + " before it expires.");
            Code(letters, "Email code", "If you requested another message, the newest one replaces it.", letters);
            Code("QTKA", "Email code: QTKA");
            Code("MVQTRPKX", "Porkbun", "MvQTRPKX@example.test", "Two-step verification", "MVQTRPKX");
            Code("qvxtrmjksn", "Email code: qvxtrmjksn.");
            Code("aKrzQmpVxT", "Your sign-in code is aKrzQmpVxT.");
            Code("BKSTVQ9M4ZR2JNH7", "Finish signing in", "Type BKSTVQ9M4ZR2JNH7 on the device.");
            Code("QZMV-RTKP-JHXS", "Account verification", "QZMV-RTKP-JHXS");
            Code("QZMV RTKP JHXS", "Your email code: QZMV RTKP JHXS.");
            Code("MX7Q 5KJH", "Verify your email", "MX7Q 5KJH");
            Code("MELOBANARA", "Verify it’s you", "The characters you need are MELOBANARA.");
            Code(letters, "Domain Registrar | Verification", "Finish on the original page using " + letters + ".");
            Code("4086319057", "Your email code: 4086319057");
            Code("054183", "验证你的邮箱", "请前往原页面输入 054183 以继续。");
            Code("184562", "Two-factor authentication", "Reference: 775341", "184562");
            Code("XTQVBDMJKP", "Email Code", "ＸＴＱＶＢＤＭＪＫＰ");
            Code(null, "PORKBUN", "porkbun.com | Email Code", "Click the link to finish signing in.");
            Code(null, "Confirm your identity", "Visit https://example.test/verify/VXQKJZMPTR or reply to VXQKJZMPTR@example.test.");
            Code(null, "两步验证", "点击链接完成验证。");
            Code(null, "Porkbun invoice", letters);
            Code(null, "Discount code: " + letters);
            Code(null, "Tracking number", letters);
            Code(null, "Two-factor authentication", "Reference ID: " + letters);
            Code(null, "Verify your identity", "Order number: 123456");
            Code(null, "Account verification", "IMPORTANT", "Please check your email.");
            Code(null, "1Password", "Verify your identity", "Check your email for instructions.");
            Code(null, "Your 6-digit email code", "Check your phone.");
            Code(null, "邮箱验证", "请在3600秒后重试。");
            Code(null, "Porkbun", "NEWSLETTER");
            Code(null, "GitHub", "Code review requested");
            Code(null, "GitHub | Code review requested", "AB12CD34");
            Code(null, "Account verification", "STAY SAFE");
            Code(null, "Account recovery", "Your username is PORKBUN.");
            Code(null, "Verify your identity", "Your access expires in 3600 seconds.");
            Code(null, "Email code", "VXQKJZMP…");
            Code(null, "Verify your email", "VXQKJZMPTR", "XTQVBDMJKP"); // indistinguishable values
            Code(null, "Email code", "012345678901234567890");
        }

        private static void PaymentExamples()
        {
            const string subject = "One-time password for your 8,400 JPY purchase";
            const string merchant = "vexiqjazz"; // invented, but looks like a plausible letter-only OTP
            const string pass = "Purchase authorization password";
            string[] mail = { subject, "Here is your card one-time password for your purchase.",
                "This one-time password verifies your identity.", "Purchase: " + merchant, "Amount: 8,400 JPY",
                pass + ": 081729", "This password will be valid for 10 minutes.", "Support address: 6300 Example Street." };
            Code("081729", mail);
            Code("081729", String.Join(" ", mail));
            Code("081729", subject, "Purchase:", merchant, "Amount:", "847500 JPY", pass + ":", "", "081729");
            Code("081729", subject, "Purchase", merchant, "Amount", "847500 JPY", pass, "081729");
            Code("VXQKJZMPTR", subject, "Merchant: 081729", "Transaction authorisation passcode: VXQKJZMPTR");
            Code("009321", "交易通知", "商户名称：QXVTYKAZ", "交易金额：125000", "交易授权密码：009321");
            Code("081729", subject, "OTP: 081729", pass + ":   081729");
            Code(null, subject, "OTP: 716054", pass + ":   081729");
            Code(null, subject, "Purchase: " + merchant, "Amount: 847500 JPY");
            Code(null, subject, "Purchase:", merchant, "Total: 847500", pass + ":");
            Code(null, subject, "Merchant: VXQKJZMPTR", pass + ": 0817…", "Suite 998421");
            Code(null, "One-time password for a 457219 JPY purchase");
            Code(null, "One-time password", "CAD 457219");
            Code("Blue Moon", subject, "Merchant: VXQKJZMPTR", "Your code is “Blue Moon”.");
            Code(null, "Receipt", "Merchant: VXQKJZMPTR", "Promo code: 065817");
            Code("041965", "Order: 883991; enter 041965 to verify your identity.");
            Code("081729", subject, "Amount: 857100", "Purchase authorization", "password:", "081729");
            Code("081729", subject, "This one-time password is confidential.", pass + ": 081729");
            Code(null, "Your one-time password is confidential.", "Purchase: " + merchant);
            Code(null, subject, "Purchase: " + merchant, pass);
            Code(null, "OTP: 081729 or 035894");
            Code("081729", "OTP: 081729 or 081729");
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
            ContextExamples();
            PaymentExamples();
            Code("A4vJ9dTrS2x", "Your email code:", "A4vJ9dTrS2x");
            Code("018276", "Your verification code is 018276", "E4rTv36BQy8");
            bool copyOnly;
            Check(CodeReader.Extract(new[] { "Meadow", "@login.example.test #071934" }, out copyOnly) == "071934" && copyOnly,
                "domain footer requires manual paste even if the foreground field is editable");
            Check(CodeReader.Extract(new[] { "OTP: 071934 @login.example.test #071934" }, out copyOnly) == "071934" && copyOnly,
                "a flattened footer keeps its restriction");
            Check(CodeReader.Extract(new[] { "OTP: 071934" }, out copyOnly) == "071934" && !copyOnly,
                "ordinary notifications remain eligible for click to fill");
            Check(CodeReader.Extract(new[] { "SMS", "@login.example.test #017-358 @pay.example.test\n\n" }, out copyOnly) == "017358" && copyOnly,
                "grouped domain-bound digits survive display padding");
            Check(CodeReader.Extract(new[] { "OTP: 071934", "@login.example.test #broken… $future" }, out copyOnly) == "071934" && copyOnly,
                "an unsupported machine token cannot authorize filling the human-readable code");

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
                revisionCursor.Advance(items,n=>n.Item1,n=>n.Item2,n=>n.Item3).Count();
            Check(revisions(new[] {loading})==1, "initial notification text");
            Check(revisions(new[] {complete})==1, "body update with unchanged ID and creation time");
            Check(revisionCursor.Accept(4u,"first-code-digest"), "new code from a revised body");
            Check(revisions(new[] {Tuple.Create(4u,complete.Item2,"same code, longer body")})==1,
                "body extension is examined");
            Check(!revisionCursor.Accept(4u,"first-code-digest"), "same code from the same toast is not shown twice");
            Check(revisionCursor.Accept(4u,"replacement-code-digest"), "changed code in the same toast is shown");
            revisions(new[] {complete});
            Check(revisions(new[] {complete})==0, "unchanged body never replays");
            var historical = Tuple.Create(5u,start.AddDays(-1),"old body");
            Check(revisions(new[] {complete,historical})==0, "history stays silent");
            Check(revisions(new[] {complete,Tuple.Create(5u,historical.Item2,"new body")})==1,
                "an observed historical notification can receive new content");

            Console.WriteLine("{0}/{1} checks passed.", count - failed, count);
            return failed == 0 ? 0 : 1;
        }
    }
}
