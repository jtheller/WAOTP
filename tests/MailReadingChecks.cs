using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

// Runs the same inputs against any published WAOTP executable without starting
// its tray, opening an inbox, or touching the clipboard. No fixture IDs,
// expected values, locale or field boundaries are passed to the extractor.
internal static class MailReadingChecks
{
    private static Func<IEnumerable<string>, string> extract;
    private static bool verbose;
    private static int hit, quiet, missed, wrong, falseAlerts;
    private static readonly SortedSet<string> misses = new SortedSet<string>(StringComparer.Ordinal);
    private static readonly Dictionary<string, string> seen = new Dictionary<string, string>();
    private static void Case(string id, string text, string want)
    {
        string prior;
        if (seen.TryGetValue(text, out prior)) {
            if (prior != want) throw new InvalidDataException("Conflicting expectations: " + id);
            return;
        }
        seen.Add(text, want);
        string got = extract(text.Split('\n'));
        if (got == want) { if (want == null) quiet++; else hit++; return; }
        if (want == null) falseAlerts++; else if (got == null) { missed++; misses.Add(id); } else wrong++;
        if (verbose) Console.Error.WriteLine("{0}: expected {1}, got {2}", id, want ?? "<none>", got ?? "<none>");
    }
    private static void Layouts(string id, string body, string want)
    {
        Case(id + "/lines", body, want);
        Case(id + "/flat", body.Replace('\n', ' '), want);
    }
    private static void Roles()
    {
        // The noun varies independently of what the message asks the reader
        // to do. The same digits also serve as references in the negative pair.
        var subjects = new[] { "A request concerning your account", "An update about your order",
            "A message about your ticket", "A check on your phone" };
        var instructions = new[] { "Type the value shown above to finish signing in.",
            "Enter it on the sign-in screen to confirm that it was you." };
        foreach (string sender in new[] { "Mail", "Example Air" })
        foreach (string value in new[] { "008371", "692548", "a9V2q7" })
        foreach (string subject in subjects)
        foreach (string instruction in instructions) {
            string decoy = value == "692548" ? "008371" : "692548";
            string baseText = sender + "\n" + subject + "\n";
            string body = baseText + value + "\n" + instruction;
            string id = subject + "/" + instruction + "/" + value;
            Layouts(id, body, value);
            Layouts(id + "/footer", body + "\nReference ID: " + decoy, value);
            Layouts(id + "/first-reference", sender + "\nReference ID: " + decoy + "\n" +
                subject + "\n" + value + "\n" + instruction, value);
            Layouts(id + "/no-delivery", baseText + "Reference ID: " + decoy + "\n" + instruction, null);
            Layouts(id + "/reference", baseText + "Account number: " + value +
                "\nKeep this number for your records.", null);
        }
        // A display heading or nearby authentication language does not turn a
        // shipping number, permanent ID, link, price or clipped value into a code.
        foreach (string value in new[] { "008371", "692548" }) {
            Layouts("reference in prose", "Please confirm your account " + value + " by following the link below.", null);
            Layouts("label qualifies the reference", "Complete the security check\nCustomer ID: " + value +
                "\nUse the link to continue.", null);
            Layouts("value belongs to price", "Login verification\nPayment amount: " + value + " CAD. Check your phone.", null);
            Layouts("quoted reference", "A request concerning your account\nReference ID: “" + value +
                "”\nEnter it on the sign-in screen.", null);
            Layouts("receipt before delivery", "Order ID: 348562\n" + value +
                "\nEnter it on the sign-in screen to confirm that it was you.", value);
            Layouts("different channel", "A request concerning your account\n" + value +
                "\nFollow the link below. The code will be sent separately.", null);
            Layouts("reference without label", "An update about your ticket\n" + value +
                "\nKeep this number for your records.", null);
            Layouts("clipped", "Signing in to your account\n" + value.Substring(0, 4) + "…\nEnter it to sign in.", null);
            Layouts("two choices", "Verify your identity\n" + value + "\n370529\nEnter the value to sign in.", null);
        }
        // The label dictionary is not the authority on other writing systems.
        foreach (string value in new[] { "008371", "692548" }) {
            Layouts("fr", "Pour accéder à votre compte\n" + value + "\nSaisissez cette valeur sur l’écran de connexion.", value);
            Layouts("es", "Para entrar en tu cuenta\n" + value + "\nEscríbelo en la pantalla de inicio de sesión.", value);
            Layouts("zh", "继续登录你的账户\n" + value + "\n请在登录页面输入上面的数字。", value);
            Layouts("de", "Anmeldung in deinem Konto\n" + value + "\nGib diesen Wert ein, um dich anzumelden.", value);
        }
    }
    private static void Holdout(string path)
    {
        foreach (string line in File.ReadLines(path, new UTF8Encoding(false, true))) {
            if (line.Length == 0 || line[0] == '#') continue;
            var cols = line.Split('\t'); // family/flow, answer, rendered text (escaped line breaks)
            if (cols.Length != 3) throw new InvalidDataException("Invalid mail fixture");
            Layouts(cols[0], cols[2].Replace(@"\n", "\n"), cols[1] == "-" ? null : cols[1]);
        }
    }
    public static int Main(string[] args)
    {
        var asm = Assembly.Load(File.ReadAllBytes(args[0]));
        var reader = asm.GetType("JTWorks.CodeStrip.CodeReader", true).GetMethod("Extract",
            BindingFlags.Static | BindingFlags.NonPublic, null, new[] { typeof(IEnumerable<string>) }, null);
        extract = (Func<IEnumerable<string>,string>)Delegate.CreateDelegate(typeof(Func<IEnumerable<string>,string>), reader);
        verbose = args.Contains("--verbose");
        string path = args.Skip(1).FirstOrDefault(s => !s.StartsWith("--", StringComparison.Ordinal));
        if (path == null) Roles(); else Holdout(path);
        if (seen.Count == 0) throw new InvalidDataException("Empty evaluation");
        Console.WriteLine("{0} {1}: {2} inputs, {3} exact, {4} correctly quiet, {5} misses, {6} wrong codes, {7} false alerts.",
            asm.GetName().Version, path == null ? "mail roles" : "held-out mail", seen.Count, hit, quiet, missed, wrong, falseAlerts);
        string allowed = args.FirstOrDefault(s => s.StartsWith("--known-misses=",StringComparison.Ordinal));
        if (allowed != null) {
            var known = new HashSet<string>(File.ReadAllLines(allowed.Substring("--known-misses=".Length))
                .Where(s => s.Length != 0 && !s.StartsWith("#")),StringComparer.Ordinal);
            return wrong==0 && falseAlerts==0 && misses.IsSubsetOf(known) ? 0 : 1;
        }
        return missed + wrong + falseAlerts == 0 ? 0 : 1;
    }
}
