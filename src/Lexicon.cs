using System;
using System.Text.RegularExpressions;

namespace JTWorks.CodeStrip
{
    // Single source of truth for multilingual structural vocabulary used across
    // normalization, candidate scanning, and role arbitration. Contains no
    // scoring magic numbers and no lexical model calls.
    internal static class Lexicon
    {
        internal const RegexOptions I = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        internal const string ClauseBoundaries = "\n.!?;,。！？；，؟।॥።";
        internal const string SentenceBoundaries = "\n.!?;:。！？；：؟।॥።";
        internal const string DisplayEdges = "\n.!?。！？:：()（）।։،؛";
        internal const string LinePadding = "【】[]「」『』()“”‘’\"':：。.!！";

        // ---- Credential and reference field labels ----

        internal const string PaymentLabel =
            @"(?<![a-z0-9])(?:(?:purchase|payment|transaction|card)[\s-]+)?authori[sz]ation[\s-]+(?:password|passcode)(?![a-z0-9])|" +
            @"(?:交易|支付|消[费費])(?:授[权權]|[验驗][证證])(?:密[码碼]|代[码碼]|[码碼])";

        internal const string LocalCredentialLabel =
            @"(?<![\p{L}\p{M}])(?:code (?:de vérification|de sécurité|d['’]accès)|" +
            @"c[oó]digo (?:de (?:verificación|verificação|seguridad|acceso|acesso))|" +
            @"(?:bestätigungs|verifizierungs|sicherheits)code|codice di verifica|verificatiecode|" +
            @"verifieringskod|kod weryfikacyjny|doğrulama kodunuz|код (?:подтверждения|підтвердження)|" +
            @"kode verifikasi|mã xác minh)(?![\p{L}\p{M}])|" +
            @"(?:認証|確認)コード|인증\s*(?:번호|코드)|رمز التحقق|קוד האימות";

        internal const string CredentialHintPattern =
            @"[验驗][证證](?:[码碼]|代[码碼])|校[验驗](?:代)?[码碼]|[认認][证證][码碼]|授[权權][码碼]|[注註][册冊][码碼]|[动動][态態]密[码碼]|" +
            @"(?:[动動][态態]|登[录錄入]|安全|确[认認]|核[实實])(?:口令|[码碼])|(?:一次性|[临臨][时時])(?:口令|密[码碼]|代[码碼])|口令|" +
            PaymentLabel + "|" + LocalCredentialLabel + "|" +
            @"(?<![a-z0-9])(?:(?:verification|security|confirmation|authentication|log[ -]?in|sign[ -]?in|access|e-?mail|recovery|one[ -]time|3[ -]?d[ -]?secure|2fa|mfa)[\s-]+(?:code|pin|password|passcode)|passcode|otp|pin|code)(?![a-z0-9])";

        internal const string DetailLabelPattern =
            @"\b(?:merchant(?:[ \t]+(?:name|id|description))?|retailer|vendor|purchase(?:[ \t]+(?:at|amount|description))?|amount|(?:grand[ \t]+)?total|price|currency|" +
            @"(?:transaction|order|invoice|reference|tracking|ticket|customer|account|card)(?:[ \t]+(?:id|number|no\.?|reference|ending(?:[ \t]+in)?|amount|date|time))?|" +
            @"billing[ \t]+address|postal[ \t]+code|zip[ \t]+code|promo[ \t]+code|discount[ \t]+code|approval[ \t]+code|" +
            @"(?:authori[sz]ation|confirmation)[ \t]+number|booking[ \t]+reference|CVV|CVC)\b|" +
            @"(?<![\p{L}\p{M}])(?:code (?:postal|promo|de réduction)|num[eé]ro (?:de commande|de suivi|ordine)|" +
            @"c[oó]digo (?:postal|de descuento|de desconto)|n[uú]mero (?:de pedido|do pedido|ordine)|" +
            @"bestellnummer|sendungsnummer|postleitzahl|gutscheincode|postcode|nummer bestelling|" +
            @"codice postale|numero (?:d['’]ordine|ordine)|номер заказа|номер замовлення|sipariş numarası)(?![\p{L}\p{M}])|" +
            @"(?:[软軟]件|[产產]品)授[权權][码碼]|注文番号|追跡番号|郵便番号|주문\s*번호|우편\s*번호|[邮郵]政[编編][码碼]|" +
            @"(?:商[户戶家](?:名[称稱]|名|[编編][号號])?|收款方|交易(?:金[额額]|商[户戶]|[对對]方|[编編][号號]|[时時][间間])|金[额額]|[幣币][种種]|[订訂][单單](?:[编編][号號]|[号號])?|卡[号號]|尾[号號])";

        internal static readonly Regex CredentialHint = new Regex(CredentialHintPattern, I);
        internal static readonly Regex Field = new Regex(
            @"(?:\b(?<account>account[ \t]+code)\b[ \t]*(?:(?<delivery>is\b)[ \t]*[:=]?|(?<separator>[:=])|(?=\n|$))|" +
            @"^[ \t]*(?<credential>" + PaymentLabel + @")[ \t]*(?<separator>(?=\n|$))|" +
            @"(?<detail>" + DetailLabelPattern + @")[ \t]*[:=#]|^[ \t]*(?<detail>" + DetailLabelPattern + @")[ \t]*(?=\n|$)|" +
            @"(?<credential>" + LocalCredentialLabel + @")[ \t]*(?:\b(?:est|es|é|ist|lautet|är|to|adalah)\b|は|는)[ \t]*[:=]?|" +
            @"(?<credential>" + CredentialHintPattern + @")[ \t]*(?:(?<separator>[:=])|(?:\bis\b|是|[为為])[ \t]*[:=]?))",
            I | RegexOptions.Multiline);
        internal static readonly Regex FieldAtom = new Regex(
            @"\G(?:[“‘""'「『«][^”’""'」』»\n]{1,64}[”’""'」』»]|[0-9]{2,4}(?:[ -][0-9]{2,4}){1,2}(?![0-9])|[^\s;|,，。；]+)");
        internal static readonly Regex FieldBreak = new Regex(
            @"[\n;；|｜。!?！？]|\.(?=\s|$)|[,，](?![0-9])|(?<![a-z])(?:enter|type|paste)\b|[请請][输輸]入", I);
        internal static readonly Regex NamedReference = new Regex(
            @"\G\s*(?:is\s+(?:your|the)\s+|[是为為](?:您|你)?的?)(?:" + DetailLabelPattern + @")(?=[ \t]*(?:[\n.,;!?。；，！？]|\z))", I);
        internal static readonly Regex OtherField = new Regex(
            @"(?<noun>\b(?:order|invoice|tracking|reference|ref|ticket|case|account|customer|user|username|phone|serial|promo|discount|coupon|error|status|postal|zip|version)|" +
            @"[订訂][单單]|[运運][单單]|[参參]考|工[单單]|客[户戶]|[账帳賬][户戶]|物流|[电電][话話]|尾[号號]|折扣|[优優]惠)" +
            @"(?<qualified>[ \t]+(?:id|code|no\.?|number|ending in)|[编編][号號]|[号號][码碼]?|[码碼])?" +
            @"[ \t]*(?:(?<assigned>is|为|為|是)[ \t]*)?(?:(?<colon>:)|(?<assigned>[#=\-]))?\s*\z", I);
        internal static readonly Regex Ending = new Regex(@"\b(?:card|account)\s+ending\s+in\s*\z", I);
        internal static readonly Regex NonAuthCodeQualifier = new Regex(
            @"(?:error|exit|status|zip|postal|area|country|promo|promotional|discount|coupon|voucher|gift|referral|product|source|order|tracking|reference|qr|bar)[ -]+$", I);
        internal static readonly Regex NonCredentialClause = new Regex(
            @"\b(?:product|inventory|catalog|sku|item|color|colour|area|country|tax|branch|tracking|reference|error|postal|post|zip|coupon|promo|discount|approval)\b|" +
            @"postal|postcode|gutscheincode|code.?barres|descuento|réduction|numéro de commande|штрихкод|注文番号|주문번호", I);
        internal static readonly Regex NonAuthMessage = new Regex(
            @"订单|訂單|运单|運單|快递单|快遞單|尾号|尾號|金[额額]|[余餘]額|余额|物流|取件|邮编|郵編|电话|電話|版本|[優优]惠|折扣|[参參]考[编編][号號]|" +
            @"\b(?:order|invoice|tracking|receipt|balance|amount|price|phone|postal|zip|error|version|ticket|reference|promo|coupon|discount|voucher|newsletter|code review|pull request|commit hash|source code|qr code)\b", I);

        // ---- Account-code disambiguation ----

        internal static readonly Regex AddressedToYou = new Regex(@"\byour[ \t]+(?:[\p{L}\p{N}'’&-]+[ \t]+){0,4}\z", I);
        internal static readonly Regex ReferenceAccount = new Regex(
            @"\b(?:billing|ledger|expense|invoice|vendor|merchant|customer|permanent|static|old|previous|expired|revoked)[ \t]+\z", I);
        internal static readonly Regex AccountInstructions = new Regex(
            @"\b(?:(?:do not|don['’]t|never)\s+share\b|to\s+(?:sign[ -]?in|log[ -]?in|verify your identity)\b|(?:expires? in|valid for)\s+\d+\s+(?:minutes?|seconds?)\b)", I);

        // ---- Multilingual authentication intent ----

        internal static readonly Regex AuthIntentCore = new Regex(
            @"\b(?:(?:two[ -](?:factor|step)|multi[ -]factor)(?:\s+(?:authentication|verification))?|[2m]fa|2sv|" +
            @"(?:account|identity|device|e-?mail|login|sign[ -]?in)\s+(?:verification|confirmation)|account recovery|verify (?:it['’]s|that it['’]s) you|" +
            @"(?:verify|confirm|authenticate)\s+(?:(?:your|this|the|new)\s+){0,2}(?:e-?mail(?: address)?|identity|account|device|log[ -]?in|sign[ -]?in)|" +
            @"(?:finish|complete|approve)\s+(?:your\s+)?(?:sign[ -]?in|log[ -]?in|signing in|logging in))\b|" +
            @"(?:[验驗][证證]|确[认認])(?:您|你)?的?(?:身份|身分|[邮郵]箱|[账帳賬][号號戶户]|登[录錄入]|[设設][备備])|" +
            @"(?:登[录錄入]|身份|身分|[邮郵]箱|安全|[两兩]步|二步|双重|雙重|多因素|二次)(?:[验驗][证證]|[认認][证證]|[验驗]明)", I);
        internal static readonly Regex AuthHeading = new Regex(
            @"(?:^|[|｜—])[ \t]*(?:verification|authentication|identity check|your code|(?:sign[ -]?in|login) (?:request|attempt)|身份核[验驗]|安全校[验驗])[ \t]*[!:：]?[ \t]*$",
            I | RegexOptions.Multiline);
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
        private static readonly Regex AccountAction = new Regex(
            @"(?:გადაამოწმ|გადამოწმ|සත්යාපන කේත|වලංගු කිරීමේ කේත|verifikasi (?:alamat )?email|(?:setel|pengaturan) ulang kata sandi|потвърди(?:те)? имейл|нулирайте паролата|повторно задаване на парола)", I);
        internal static readonly Regex CodeNoun = new Regex(
            @"(?<![\p{L}\p{M}])(?:codes?|codis?|codicem?|codi(?:ce|go|gue)|c[oó]dig[oa]|cod(?:ul|ice|o|i)?|k[oó]d\p{L}{0,5}|ko[oó]d\p{L}{0,5}|kood\p{L}*|kodą|код\p{L}{0,5}|κωδικ\p{L}{0,6}|الرمز|رمز|کد|קוד)(?![\p{L}\p{M}])|" +
            @"\b(?:codiç|còdici|tangalt|ayvu|рамзи)\b|[代驗验][码碼]|コード|코드|รหัส|رمز|կոդ|კოდ|कोड|ਕੋਡ|কোড|ಕೋಡ್|കോഡ്|කේත|కోడ్|mã|કોડ", I);
        internal static readonly Regex CompoundCode = new Regex(@"\b[\p{L}\p{M}]{3,28}(?:code|kode[nr]?|kod(?:en)?|koodi(?:si)?|koade|arkóð(?:i(?:nn)?|a))\b", I);

        internal static bool HasLocalAuth(string text)
        { return LocalAuth.IsMatch(text) || AccountAction.IsMatch(text) || (CodeNoun.IsMatch(text) && MoreAuth.IsMatch(text)); }

        internal static bool HasAuthIntent(string text)
        { return AuthIntentCore.IsMatch(text) || HasLocalAuth(text); }

        // ---- Bridges, prompts, and supporting cues ----

        internal static readonly Regex AfterHint = new Regex(
            @"^[\s():：=#“‘""'「『【\[-]*(?:(?:(?:for\s+[a-z0-9.-]{1,20}\s+)?is|below|follows|为|為|是)[\s:：=#“‘""'「『【\[(-]*)?$", I);
        internal static readonly Regex BeforeHint = new Regex(
            @"^[\s.,，:：”’""'」』】\])）-]*(?:(?<delivery>is\s+(?:your|the)(?:\s+[a-z0-9.-]{1,16})?|[是为為](?:您|你)?(?:本次(?:交易|登录|登錄)?)?的?)\s*)?\z", I);
        internal static readonly Regex ValuePrompt = new Regex(
            @"(?:\b(?:enter|type|use|input|paste|copy)(?:[ \t]+(?:the |these |your )?following(?: (?:characters|letters|sequence))?)?|" +
            @"\b(?:characters|letters|sequence|value)[ \t]+(?:you need[ \t]+)?(?:are|is)|[输輸]入|填[写寫入])[\s:：#=「『""']*$", I);
        internal static readonly Regex QualifiedInput = new Regex(
            @"\A[ \t]+to[ \t]+(?:enter|type|paste|use)\b(?:[ \t]+[a-z][a-z'-]*){0,8}[ \t]+is[ \t]*[:=]?[ \t]*\z", I);
        internal static readonly Regex ForwardReference = new Regex(@"^(?:below\b|as follows\b|(?:please )?(?:enter|type|use)\b|如下|[请請][输輸]入)", I);
        internal static readonly Regex Alternative = new Regex(@"\G[ \t]*(?:\bor\b|或[者]?)[ \t]*(?<next>[a-z0-9]{4,16})(?![a-z0-9_-])", I);
        internal static readonly Regex SenderPrefix = new Regex(
            @"^\s*(?:【[^】\r\n]{1,24}】|\[[^\]\r\n]{1,24}\]|[a-z\p{IsCJKUnifiedIdeographs}][a-z0-9 .\p{IsCJKUnifiedIdeographs}]{0,20}:|use\b|请输入|請輸入)\s*$", I);
        internal static readonly Regex AccountActionLead = new Regex(
            @"\b(?:sign[ -]?in|log[ -]?in|access)\s+to\s+(?:your|the)(?:\s+[\p{L}\p{N}®™'’&-]+){0,3}\s+\z", I);
        internal static readonly Regex CredentialPrefix = new Regex(
            @"(?:" + CredentialHintPattern + @")[ \t]*[:=][ \t]*\z", I);
        internal static readonly Regex GluedTitleWord = new Regex(@"\A[A-Z][a-z]{2,}");
        internal static readonly Regex SupportingText = new Regex(
            @"(?:分钟|分鐘|秒)(?:内|內)?有效|请勿(?:向他人)?[泄透]|請勿(?:向他人)?[洩透]|do not share|don.t share|valid for|expires? in|to (?:verify|sign in|log in)\b", I);
        internal static readonly Regex CodeInParens = new Regex(
            @"[(（][ \t]*(?:code|c[oó]dig[oa]|codice|cod(?:ul)?|k[oó]d|код|кодот|الرمز|کد|代[码碼]|コード|코드)[ \t]*:?[ \t]+(?<v>[A-Za-z0-9]{4,16})[ \t]*[)）]", I);
        internal static readonly Regex TextCode = new Regex(
            @"\A\s*(?:[:=]|为|為|是|is\b)?\s*(?:[“‘""'「『【](?<value>[\p{IsCJKUnifiedIdeographs}a-zA-Z0-9 ]{2,16})[”’""'」』】]|(?<value>[\p{IsCJKUnifiedIdeographs}]{2,8})(?=[\s,，。.!！;；]|$))", I);
        internal static readonly Regex InstructionPrefix = new Regex(@"^(?:已|请|請|将|將|正在|发送|發送|过期|過期|有效|输入|輸入|无效|無效)");
        internal static readonly Regex OrdinaryWord = new Regex(
            @"^(?:code|your|this|that|will|sent|please|valid|expires?|expired|minutes?|seconds?|here|only|never|enter|login|security|verification|password|passcode|email|account|" +
            @"verify|confirm|sign[ -]?in|log[ -]?in|recovery|one-time|two-(?:factor|step)|multi-factor|authentication|authorization|confirmation|identity|device|phone|address|number|" +
            @"important|attention|notification|notice|newsletter|support|service|mail|team|message|username|reference|ticket|invoice|order|access|approved|denied|failed|success|successful|" +
            @"confidential|private|personal|sensitive|temporary|secret|purchase|payment|merchant|amount|transaction|currency|" +
            @"required|request(?:ed)?|continue|complete|finish|below|above|following|characters?|letters?|digits?|copy|type|click|link|open|check|use|help|review|hello|thanks|thank|welcome|invalid|incorrect|wrong|missing|hidden|resent|blocked|reset|" +
            @"ready|available|unavailable|pending|attached|enclosed|generated|issued|displayed|shown|listed|included|provided|updated|changed|disabled|enabled|locked|unlocked|active|inactive|coming|waiting|inside)$", I);

        // ---- Quotation grammar ----

        internal static readonly Regex Quotes = new Regex(
            @"„(?<v>[^„“\n]+)“|“(?<v>[^“”\n]+)”|「(?<v>[^「」\n]+)」|『(?<v>[^『』\n]+)』|«(?<v>[^«»\n]+)»|""(?<v>[^""\n]+)""");
        internal static readonly Regex EnterBefore = new Regex(
            @"(?:(?<![\p{L}\p{M}])(?:enter|type(?: in)?|paste|input|saisissez|tapez|entrez|introduce|introduzca|escrib[ae]|digite|insira|inserisci|digita|wpisz|введите|введіть|اكتب|أدخل|הקלד|ketik|nhập)|[输輸]入|[键鍵]入|填[写寫入]|กรอก)[ \t]*(?:[:：][ \t]*)?\z", I);
        internal static readonly Regex EnterAfter = new Regex(
            @"\A[ \t]*(?:(?:を|と)[ \t]*(?:ご?入力|記入|打ち込)|(?:을|를)[ \t]*(?:입력|기입)|(?:را[ \t]+)?وارد کنید)", I);
        internal static readonly Regex NextLiteral = new Regex(
            @"(?<![\p{L}\p{M}])(?:type|enter|paste|input) (?:the following (?:phrase|word|value|code)|the (?:phrase|word|value|code) (?:below|shown below))\s*:\s*\z", I);
        internal static readonly Regex Give = new Regex(@"\b(?:gib|geben Sie)[ \t]+\z", I);
        internal static readonly Regex SeparableInput = new Regex(
            @"\A(?:[ \t]+(?!nicht\b|nie\b)[\p{L}\p{M}]+){0,5}[ \t]+ein(?=[.!?,;\s]|\z)", I);
        internal static readonly Regex NegatedBefore = new Regex(
            @"(?:\b(?:not|never|don['’]t|mustn['’]t)|(?:不要|请勿|請勿|切勿))\s*\z", I);
        internal static readonly Regex NegatedAfter = new Regex(@"\A(?:しない|してはいけ|하지[ \t]*마)");
        internal static readonly Regex NamedBefore = new Regex(
            @"(?:\b(?:named|called|labelled|labeled|select|choose|click|tap|sélectionnez)|点击|點選|选择|選擇)[ \t]*\z", I);
        internal static readonly Regex NamedAfter = new Regex(
            @"\A[ \t]*(?:(?:を|と)(?:選択|クリック|タップ|いう(?:名称|件名))|へ|からの|について|です(?:[。.!！]|\z)|(?:을|를)[ \t]*(?:선택|클릭)|按钮|按鈕)", I);
        internal static readonly Regex NounContinuation = new Regex(
            @"\A(?:の[\p{IsCJKUnifiedIdeographs}ァ-ヺー]|[ァ-ヺー]{2}|[\p{IsCJKUnifiedIdeographs}]{2,}(?:[ァ-ヺー]|[のへがをにで]))");
        internal static readonly Regex NoValuePhrase = new Regex(
            @"\A(?:not (?:yet )?(?:available|issued|provided)|(?:will be|has been|was) (?:sent|delivered) " +
            @"(?:separately|by (?:email|sms)|to your (?:phone|email))|未発行|未送信|別途送信します|尚未[发發]送)\z", I);
        internal static readonly Regex Copula = new Regex(
            @"\G[ \t]*(?:(?:is (?:your|the)|est (?:votre|le)|es (?:tu|su|el)|é (?:o seu|seu)|ist (?:Ihr|dein))\s+|(?:[是为為](?:您|你)?(?:本次)?的?|[がは](?:(?:今回|あなた|ログイン用)の)?))", I);
        internal static readonly Regex LabelEnd = new Regex(@"\G(?:です|となります)?[ \t]*(?=[\n.,;!?:。！？、；，]|\z)");

        // ---- Protocols, noise, units, and token shapes ----

        private const string HostLabel = @"[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?";
        private const string Host = @"(?:" + HostLabel + @"\.){1,10}" + HostLabel;
        internal static readonly Regex DomainTail = new Regex(
            @"(?:^|(?<line>\n)|(?<flat>[ \t]))@" + Host +
            @" #(?<v>[^ \t\r\n]{1,64})(?: @" + Host + @")?(?: \$[a-z0-9-]{1,32})?[ \t]*\z", I);
        internal static readonly Regex DomainValue = new Regex(
            @"^(?:[A-Za-z0-9]{4,16}|[A-Za-z0-9]{2,8}(?:-[A-Za-z0-9]{2,8}){1,2})$");
        internal static readonly Regex HashTail = new Regex(@"(?:^|\s)(?<hash>[A-Za-z0-9+/]{11})[ \t]*\z");
        internal static readonly Regex SeparateChannel = new Regex(
            @"(?:arriv\w* separately|sent separately|check (?:your |the )?(?:phone|email)|(?:use|open|follow) (?:the |this )?link)", I);
        internal static readonly Regex Phone = new Regex(
            @"(?:\+[0-9]{1,3}[ \t.-]+(?:\([0-9]{2,4}\)|[0-9]{2,4})|(?:\b(?:call|tel|phone|fax)\s*:?\s*)\(?[0-9]{3}\)?)(?:[ \t.-]+[0-9]{2,4}){2,3}\b", I);
        internal static readonly Regex Telephone = new Regex(@"^[0-9]{3}[- ][0-9]{3}[- ][0-9]{4}$");
        internal static readonly Regex StaleCode = new Regex(
            @"\b(?:old|previous|expired|revoked|used)\s+(?:(?:verification|security|login|one-time)\s+)?(?:otp|passcode|pin|code)\s*[:=]?\s*[a-z0-9-]{4,16}\b|" +
            @"\b(?:otp|passcode|pin|code)\s*[:=]?\s*[a-z0-9-]{4,16}\s+(?:(?:has|is|was)\s+(?:already\s+)?)?(?:expired|revoked|invalidated)\b", I);
        internal static readonly Regex Url = new Regex(
            @"(?:https?://|www\.)[^\s<>""，。；、]+|(?<![a-z0-9._%+-])[a-z0-9._%+-]+@[a-z0-9.-]+\.[a-z]{2,63}\b|" +
            @"(?<![a-z0-9.-])(?:[a-z0-9-]+\.)+[a-z]{2,63}\b(?:[/?#][^\s<>""，。；、]*)?", I);
        internal static readonly Regex FormattedLength = new Regex(@"\b[0-9]{1,2}[- ](?:digits?|letters?|characters?)\b", I);
        internal static readonly Regex Invisible = new Regex(@"[\u00AD\u034F\u200B-\u200F\u2060\uFEFF]");
        internal static readonly Regex Calendar = new Regex(
            @"(?<![0-9])(?:(?:[0-9]{4}[ \t]*[年년][ \t]*)?(?:1[0-2]|0?[1-9])[ \t]*[月월](?:[ \t]*(?:3[01]|[12][0-9]|0?[1-9])[ \t]*[日일])?|(?:19|20)[0-9]{2}[ \t]*[年년])");
        internal static readonly Regex IsoDate = new Regex(@"^(?:(?:19|20)\d{2}[ -]\d{2}[ -]\d{2}|\d{2}[ -]\d{2}[ -](?:19|20)\d{2})$");
        internal static readonly Regex StreetAddress = new Regex(
            @"\G[ \t]+(?:[\p{L}0-9][\p{L}\p{M}0-9.'’-]{0,24}[ \t]+){1,4}(?:street|st|avenue|ave|road|rd|boulevard|blvd|lane|ln|drive|dr|place|pl|court|ct)\b\.?(?=[ \t]*(?:[,;\n]|\z|[nsew]{1,2}\b))", I);
        private const string Currency = @"(?:USD|CAD|JPY|EUR|GBP|AUD|NZD|CNY|RMB|HKD|SGD|TWD|KRW|INR|CHF)";
        internal static readonly Regex MoneyBefore = new Regex(@"(?:\p{Sc}|\b" + Currency + @")[ \t]*$", I);
        internal static readonly Regex MoneyAfter = new Regex(@"^[ \t]*(?:\p{Sc}|" + Currency + @"\b|日元|美元|港元|人民[币幣])", I);
        internal static readonly Regex CurrencyToken = new Regex(@"^(?:" + Currency + @"[0-9]+|[0-9]+" + Currency + @")$", I);
        internal static readonly Regex Units = new Regex(
            @"^[ \t]*(?:(?:seconds?|minutes?|hours?|days?|bytes?|ki?b|mi?b|gi?b|ti?b|ms|hz|px|fps)\b|秒|分[钟鐘]|小[时時]|字[节節]|比特|毫秒|千字[节節]|兆字[节節])", I);

        internal static readonly Regex Token = new Regex(
            @"(?<![a-zA-Z0-9_\-])(?:G-[0-9]{6}|[0-9](?: [0-9]){3,7}|[0-9]{2,4}(?:[ \-][0-9]{2,4}){1,2}|[a-zA-Z0-9]{2,8}(?:-[a-zA-Z0-9]{2,8}){1,2}|[a-zA-Z0-9]{4,16})(?![a-zA-Z0-9_\-])");
        internal static readonly Regex UnicodeToken = new Regex(@"(?<![\p{L}\p{M}\p{Nd}_-])[\p{L}\p{M}\p{Nd}]{4,16}(?![\p{L}\p{M}\p{Nd}_-])");
        internal static readonly Regex GroupedBlocks = new Regex(@"\G[A-Z0-9]{4}(?: [A-Z0-9]{4}){1,3}(?![a-zA-Z0-9_-])");
        internal static readonly Regex DigitRun = new Regex(@"(?<![0-9_-])[0-9]{4,10}(?![0-9_-])");
        internal static readonly Regex FieldWord = new Regex(@"\G[\p{L}\p{M}]{2,16}(?=[ \t]*(?:[\n.。!！?？;；]|$))");

        internal static bool IsAllUpper(string value)
        { return value == value.ToUpperInvariant(); }

        internal static bool IsAllDigits(string value)
        {
            if (value.Length == 0) return false;
            foreach (char c in value) if (c < '0' || c > '9') return false;
            return true;
        }

        internal static bool IsAllAsciiLetters(string value)
        {
            if (value.Length == 0) return false;
            foreach (char c in value) if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z'))) return false;
            return true;
        }

        internal static bool LooksMixed(string word)
        {
            int changes = 0;
            for (int i = 1; i < word.Length; i++)
                if (Char.IsDigit(word[i]) != Char.IsDigit(word[i - 1])) changes++;
            return changes >= 2;
        }

        internal static bool LooksOpaque(string word)
        {
            if (word.Length < 8) return false;
            int mask = 0, distinct = 0, run = 0, longest = 0, rare = 0, vowels = 0;
            foreach (char c in word.ToUpperInvariant())
            {
                if (c < 'A' || c > 'Z') return false;
                int bit = 1 << (c - 'A');
                if ((mask & bit) == 0) { mask |= bit; distinct++; }
                if ("AEIOU".IndexOf(c) >= 0) { vowels++; run = 0; }
                else longest = Math.Max(longest, ++run);
                if ("JKQVXZ".IndexOf(c) >= 0) rare++;
            }
            return distinct >= 6 && distinct * 3 >= word.Length * 2 &&
                ((longest >= 3 && rare >= 1) || (vowels <= 1 && longest >= 4) || rare >= 3);
        }

        internal static bool LooksLikeDate(string digits)
        {
            int year;
            if (digits.Length == 4 && Int32.TryParse(digits, out year)) return year >= 1900 && year <= 2099;
            DateTime date;
            return digits.Length == 8 && DateTime.TryParseExact(digits, "yyyyMMdd",
                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out date)
                && date.Year >= 1900 && date.Year <= 2099;
        }
    }
}
