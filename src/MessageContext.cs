using System;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace JTWorks.CodeStrip
{
    internal static class MessageContext
    {
        private const RegexOptions I = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase;
        internal const string LocalLabel =
            @"(?<![\p{L}\p{M}])(?:code (?:de vérification|de sécurité|d['’]accès)|c[oó]digo (?:de (?:verificación|verificação|seguridad|acceso|acesso))|(?:bestätigungs|verifizierungs|sicherheits)code|codice di verifica|verificatiecode|verifieringskod|kod weryfikacyjny|doğrulama kodunuz|код (?:подтверждения|підтвердження)|kode verifikasi|mã xác minh)(?![\p{L}\p{M}])|" +
            @"(?:認証|確認)コード|인증\s*(?:번호|코드)|رمز التحقق|קוד האימות";
        internal const string DetailLabel =
            @"(?<![\p{L}\p{M}])(?:code (?:postal|promo|de réduction)|num[eé]ro (?:de commande|de suivi|ordine)|c[oó]digo (?:postal|de descuento|de desconto)|n[uú]mero (?:de pedido|do pedido|ordine)|bestellnummer|sendungsnummer|postleitzahl|gutscheincode|postcode|nummer bestelling|codice postale|numero (?:d['’]ordine|ordine)|номер заказа|номер замовлення|sipariş numarası)(?![\p{L}\p{M}])|" +
            @"注文番号|追跡番号|郵便番号|주문\s*번호|우편\s*번호|[邮郵]政[编編][码碼]";
        // These are descriptions of a credential or an authentication action, never sender names.
        // They supply intent; CodeReader still validates the candidate and excludes unrelated fields.
        private static readonly Regex LocalAuth = new Regex(
            @"(?:reset (?:your |the )?password|verify (?:your |the )?(?:phone|mobile)(?: number)?|following code to (?:reset|verify|confirm)|" +
            @"[註注][册冊][码碼]|[动動][态態]密[码碼]|重[设設置]密[码碼]|[验驗][证證]身[份分]|(?:確認|認証|認證|検証|ワンタイム)[\s・]*(?:コード|パスワード)|メールアドレス.{0,12}(?:検証|確認)|" +
            @"(?:인증|검증|확인|일회용)\s*(?:번호|코드|비밀번호)|이메일.{0,12}(?:확인|인증)|" +
            @"code (?:de |d['’])(?:vérification|sécurité|confirmation|accès|authentification)|vérifi(?:ez|er|cation).{0,20}(?:adresse|e-mail)|" +
            @"c[oó]dig[oa] (?:de |d['’])(?:verifica\p{L}*|segur\p{L}*|confirma\p{L}*|acceso|acesso|autentica\p{L}*)|(?:verifi\p{L}*|confirma\p{L}*) (?:tu |su |seu |o )?(?:correo|e-mail)|" +
            @"(?:bestätigungs|verifizierungs|sicherheits|einmal|anmelde)code|(?:e-?mail.{0,20}bestätig|folgenden code)|" +
            @"(?:codice|codul?) (?:di |de )(?:verifica\p{L}*|sicurezza|autenticazione|acces\p{L}*)|verificatiecode|bevestigingscode|verificatie van uw e-mail|" +
            @"verifieringskod|bekräftelsekod|bekræftelseskode|verifiseringskod|verifikasjonskod|stadfestingskod|vahvistuskoodi|valtuutuskoodi|staðfestingarkóð|váttanarkot|" +
            @"kod (?:weryfikacyjn\p{L}*|potwierdzenia)|(?:ověřovací|overovací|megerősítő|ellenőrző|bezpečnostní)\s+k[oó]d|doğrulama kod|onay kod|" +
            @"код (?:подтверждения|підтвердження|пацверджання|верификации|за потвърждение)|верификационен код|κωδικ\p{L}*\s+(?:επαλήθευσ\p{L}*|ασφαλείας)|" +
            @"(?:kode verifikasi|kod pengesahan|mã (?:xác minh|xác thực|đăng nhập)|รหัส(?:ยืนยัน|ตรวจสอบ|ผ่านแบบใช้ครั้งเดียว))|" +
            @"(?:رمز (?:التحقق|التأكيد|الدخول)|كود التحقق|کد (?:تأیید|تایید|ورود)|קוד (?:ה?אימות|אבטחה))|" +
            @"(?:सत्यापन कोड|पुष्टिकरण कोड|प्रमाणीकरण कोड|যাচাই(?:করণ)? কোড|ਵੈਰੀਫਿਕੇ[ਸਸ਼ਸ਼]+ਨ ਕੋਡ|ويريفڪيشن ڪوڊ|تصدیق کا کوڈ|සත්‍යාපන|සත්‍යායන)|" +
            @"verifikasiekode|verifikacijski kod|codi de verificaci|kontrolkod|cód fíoraithe|codicem verificationis|verifikatiounscode|patvirtinimo kod|verifikācijas kod|" +
            @"preverovalno kodo|kodhi yekusimbisa|կոդը.{0,12}հաստատ|վավերացման կոդ|ផ្ទៀងផ្ទាត់|daxil olmaq|կոդը.{0,12}մուտք|" +
            @"যাচাই|প্ৰমাণীকৰণ|પુષ્ટિકરણ|ચકાસણી કોડ|ದೃಢೀಕರಣ|സ്ഥിരീകരണ|पडताळणी|प्रमाणीकरण|ପ୍ରମାଣୀକରଣ|ਤਸਦੀਕ|ਪੁਸ਼ਟੀਕਰਨ|विश्वासनीयकोड|تصديق|සත්‍යාපන|சரிபார்ப்பு|ధృవీకరణ|تصدیقی کوڈ|kodin.{0,20}verifikimit)", I);
        private static readonly Regex MoreAuth = new Regex(
            @"(?:verif(?:i\p{L}*|y)|conf(?:irm\p{L}*|erma\p{L}*)|potvr\p{L}*|potwier\p{L}*|подтверд\p{L}*|підтверд\p{L}*|провери\p{L}*|ověř\p{L}*|고객 인증|本人確認|認証|[验驗][证證](?:电子|電子)郵?件|[^a-z]επιβεβαί\p{L}*|" +
            @"επαλήθευσ|alábbi kód|ellenőrzés|ov[eě]ření|sljedeći kod|seguente codice|siguiente código|seguinte código|code suivant|volgende code|följande kod|sonraki kod|şu kodu|подтверждения|підтвердження|برای تأیید|الرمز التالي|" +
            @"சரிபார்ப்பு|সত্যাপন|സാധൂകരണ കോഡ്|ధ్రువీకరణ కోడ్|растау|ยืนยัน|인증|인증하|zweryfik|weryfik|หัสยืนยัน)", I);
        // Unlike the qualified phrases above these nouns are also used for
        // discounts and product IDs; by themselves they never establish intent.
        private static readonly Regex CodeNoun = new Regex(
            @"(?<![\p{L}\p{M}])(?:codes?|codis?|codicem?|codi(?:ce|go|gue)|c[oó]dig[oa]|cod(?:ul|ice|o|i)?|k[oó]d\p{L}{0,5}|ko[oó]d\p{L}{0,5}|kood\p{L}*|kodą|код\p{L}{0,5}|κωδικ\p{L}{0,6}|الرمز|رمز|کد|קוד)(?![\p{L}\p{M}])|" +
            @"\b(?:codiç|còdici|tangalt|ayvu|рамзи)\b|[代驗验][码碼]|コード|코드|รหัส|رمز|կոդ|კოდ|कोड|ਕੋਡ|কোড|ಕೋಡ್|കോഡ്|කේත|కోడ్|mã|કોડ", I);
        internal static bool HasCodeNoun(string text) { return CodeNoun.IsMatch(text); }
        private static readonly Regex CompoundCode = new Regex(@"\b[\p{L}\p{M}]{3,28}(?:code|kode[nr]?|kod(?:en)?|koodi(?:si)?|koade|arkóð(?:i(?:nn)?|a))\b", I);
        private static readonly Regex NonCredential = new Regex(
            @"\b(?:product|inventory|catalog|sku|item|color|colour|area|country|tax|branch|tracking|reference|error|postal|post|zip|coupon|promo|discount|approval)\b|postal|postcode|gutscheincode|code.?barres|descuento|réduction|numéro de commande|штрихкод|注文番号|주문번호", I);
        internal static bool PromptSlot(string text, int start)
        {
            int last = start-1;
            while (last >= 0 && Char.IsWhiteSpace(text[last])) last--;
            if (last < 0 || text[last] != ':') return false;
            int first = last-1;
            // A colon only binds the immediately preceding clause, not a code
            // word in an unrelated heading, URL, or preceding receipt field.
            while (first >= 0 && last-first <= 96 && ".!?;|。！？\n".IndexOf(text[first]) < 0) first--;
            string clause = text.Substring(first+1, last-first-1);
            return (HasCodeNoun(clause) || CompoundCode.IsMatch(clause)) && !NonCredential.IsMatch(clause);
        }
        private static readonly Regex AccountAction = new Regex(
            @"(?:გადაამოწმ|გადამოწმ|සත්යාපන කේත|වලංගු කිරීමේ කේත|verifikasi (?:alamat )?email|(?:setel|pengaturan) ulang kata sandi|потвърди(?:те)? имейл|нулирайте паролата|повторно задаване на парола)", I);
        internal static bool Authentication(string text)
        { return LocalAuth.IsMatch(text) || AccountAction.IsMatch(text) || (HasCodeNoun(text) && MoreAuth.IsMatch(text)); }

        internal static bool DisplaySlot(string text, int start, int end)
        {
            int a=start-1, b=end;
            while (a >= 0 && (text[a]==' ' || text[a]=='\t')) a--;
            while (b < text.Length && (text[b]==' ' || text[b]=='\t')) b++;
            const string edges = "\n.!?。！？:：()（）।։،؛";
            return (a<0 || edges.IndexOf(text[a])>=0) && (b==text.Length || edges.IndexOf(text[b])>=0);
        }

        // A generic word for "code" is useful as a field name, not as evidence
        // throughout an email. Require the structure "(Code <value>)".
        private static readonly Regex CodeInParens = new Regex(
            @"[(（][ \t]*(?:code|c[oó]dig[oa]|codice|cod(?:ul)?|k[oó]d|код|кодот|الرمز|کد|代[码碼]|コード|코드)[ \t]*:?[ \t]+(?<v>[A-Za-z0-9]{4,16})[ \t]*[)）]", I);
        internal static MatchCollection Parenthesized(string text) { return CodeInParens.Matches(text); }

        private const string HostLabel = @"[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?";
        private const string Host = @"(?:" + HostLabel + @"\.){1,10}" + HostLabel;
        private static readonly Regex DomainTail = new Regex(@"(?:^|(?<line>\n)|(?<flat>[ \t]))@" + Host +
            @" #(?<v>[^ \t\r\n]{1,64})(?: @" + Host + @")?(?: \$[a-z0-9-]{1,32})?[ \t]*\z", I);
        private static readonly Regex DomainValue = new Regex(@"^(?:[A-Za-z0-9]{4,16}|[A-Za-z0-9]{2,8}(?:-[A-Za-z0-9]{2,8}){1,2})$");
        internal static string ReadDomainTail(ref string text, out bool copyOnly, out bool needsRepeat)
        {
            var m = DomainTail.Match(text.TrimEnd(' ', '\t', '\n'));
            copyOnly = m.Success;
            needsRepeat = m.Success && m.Groups["flat"].Success;
            if (!m.Success) return null;
            text = text.Substring(0, m.Index);
            string v = m.Groups["v"].Value;
            // A flattened preview loses the line boundary. Don't extract an
            // otherwise unlabelled #number there. Still honor copy-only.
            if (Regex.IsMatch(v, @"^G-[0-9]{6}$")) return v.Substring(2);
            string compact = v.Replace("-", "");
            if (!DomainValue.IsMatch(v) || compact.Length > 16) return null;
            if (Regex.IsMatch(compact, @"^[0-9]+$")) return compact.Length <= 10 ? compact : null;
            return v;
        }

        private static readonly Regex HashTail = new Regex(@"(?:^|\s)(?<hash>[A-Za-z0-9+/]{11})[ \t]*\z");
        private static readonly Regex Separate = new Regex(@"(?:arriv\w* separately|sent separately|check (?:your |the )?(?:phone|email)|(?:use|open|follow) (?:the |this )?link)", I);
        private static readonly Regex Phone = new Regex(@"(?:\+[0-9]{1,3}[ \t.-]+(?:\([0-9]{2,4}\)|[0-9]{2,4})|(?:\b(?:call|tel|phone|fax)\s*:?\s*)\(?[0-9]{3}\)?)(?:[ \t.-]+[0-9]{2,4}){2,3}\b", I);
        private static readonly Regex Stale = new Regex(
            @"\b(?:old|previous|expired|revoked|used)\s+(?:(?:verification|security|login|one-time)\s+)?(?:otp|passcode|pin|code)\s*[:=]?\s*[a-z0-9-]{4,16}\b|" +
            @"\b(?:otp|passcode|pin|code)\s*[:=]?\s*[a-z0-9-]{4,16}\s+(?:(?:has|is|was)\s+(?:already\s+)?)?(?:expired|revoked|invalidated)\b", I);
        // A masked code or the mere promise of a second delivery must not make
        // a support number or a footer look like a usable credential.
        internal static string MaskNoise(string text)
        {
            var h = HashTail.Match(text);
            if (h.Success && (text.IndexOf("<#>", StringComparison.Ordinal) >= 0 ||
                (h.Value.IndexOf('\n') >= 0 && Separate.IsMatch(text.Substring(0, h.Index)))))
                text = text.Substring(0, h.Index);
            return Stale.Replace(Phone.Replace(text, "…"), "…");
        }

        internal static string DecimalDigits(string text)
        {
            StringBuilder copy = null;
            int chunk=0;
            for (int i = 0; i < text.Length; i++) {
                if (text[i] < 128 || CharUnicodeInfo.GetUnicodeCategory(text,i) != UnicodeCategory.DecimalDigitNumber) continue;
                int d = CharUnicodeInfo.GetDecimalDigitValue(text,i);
                if (d < 0 || d > 9) continue;
                if (copy == null) copy = new StringBuilder(text.Length);
                copy.Append(text,chunk,i-chunk).Append((char)('0'+d));
                if (Char.IsSurrogatePair(text,i)) i++;
                chunk=i+1;
            }
            return copy == null ? text : copy.Append(text,chunk,text.Length-chunk).ToString();
        }
    }
}
