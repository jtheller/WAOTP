"""Render published OTP and non-OTP template bodies. Python 3 stdlib, maintainer use only."""
import argparse
import concurrent.futures
import hashlib
import html
import json
from pathlib import Path
import re
import time
import urllib.request
import mozilla_templates

# Immutable upstream revisions. No mailbox, recipient service or verification API.
APP = ("appwrite/appwrite", "8fa1eb8f459b2a2dfe6d4daa23b0ad168bfbc590")
KEY = ("keycloak/keycloak", "c49922556b0743b2682cff7a685025628696a1f2")
ZIT = ("zitadel/zitadel", "f4e886ff92e703e4b4ea1a55ce64bb82b3e7be4b")
ORY = ("ory/kratos", "b86338da04a040247a07f46100a86dcfb3875909")
APP_LOCALES = "af ar-ma ar as az be bg bh bn bs ca cs da de el en eo es fa fi fo fr ga gu he hi hr hu hy id is it ja jv km kn ko la lb lt lv ml mr ms nb ne nl nn or pa pl pt-br pt-pt ro ru sa sd si sk sl sn sq sv ta te th tl tr uk ur vi zh-cn zh-tw".split()
KEY_LOCALES = "en ar az ca cs da de el es eu fa fi fr hr hu hy id it ja ka kk ko ky lt nl no pl pt pt_BR ro ru sk sl sv th tr uk vi zh_Hans zh_Hant".split()
ZIT_LOCALES = "ar bg cs de en es fr hu id it ja ko mk nl pl pt ro ru sv tr uk zh".split()
ORY_FLOWS = ["login_code/valid", "recovery_code/valid", "registration_code/valid", "verification_code/valid",
             "verification/valid", "recovery/valid", "verification_code/invalid", "recovery_code/invalid"]
FAMILIES = ("appwrite", "keycloak", "zitadel", "ory", "mozilla")
LINK = "https://account.example.test/continue/537194?token=QXMVPTKZ"
TOKEN = "{otp}"
SITE = "Meadow"
# Fill published placeholders with inert test values, never with customer data.
VALUES = dict(otp=TOKEN, secret=TOKEN, code=TOKEN, logincode=TOKEN, recoverycode=TOKEN, verificationcode=TOKEN,
              registrationcode=TOKEN, project=SITE, applicationname=SITE, displayname="Robin", user="Robin",
              domain="account.example.test", requesturldomain="account.example.test", expiry="12 minutes",
              expiresinminutes="12", preferredloginname="reader@example.test", username="reader@example.test",
              tempusername="reader@example.test", agentclient="Browser", agentdevice="Desktop", agentos="Windows",
              device="Desktop", country="Example region", ipaddress="192.0.2.42", date="15 June",
              year="2031", time="14:32", phrase="silver garden", verificationurl=LINK, recoveryurl=LINK,
              verificationlink=LINK, recoverylink=LINK, to="reader@example.test", b="", **{"/b": ""})

def fetch(task):
    family, loc, label, project, path = task
    repo, rev = project
    url = f"https://raw.githubusercontent.com/{repo}/{rev}/{path}"
    for attempt in range(3):
        try:
            req = urllib.request.Request(url, headers={"User-Agent": "WAOTP-public-template-tests"})
            with urllib.request.urlopen(req, timeout=25) as f:
                raw = f.read(4_000_001)
            if len(raw) > 4_000_000:
                raise ValueError("Unexpected template size: " + path)
            return (family, loc, label), raw.decode("utf-8-sig")
        except OSError:
            if attempt == 2:
                raise
            time.sleep(attempt + 1)

def requests(families):
    if "mozilla" in families:
        yield from mozilla_templates.requests()
    if "appwrite" in families:
        for loc in APP_LOCALES:
            yield "appwrite", loc, "locale", APP, f"app/config/locale/translations/{loc}.json"
        for typ in ("email-otp", "email-mfa-challenge"):
            yield "appwrite", "schema", typ, APP, f"app/config/locale/templates/{typ}.tpl"
    if "keycloak" in families:
        for loc in KEY_LOCALES:
            root = "resources" if loc == "en" else "resources-community"
            yield "keycloak", loc, "locale", KEY, f"themes/src/main/{root}/theme/base/email/messages/messages_{loc}.properties"
    if "zitadel" in families:
        for loc in ZIT_LOCALES:
            yield "zitadel", loc, "locale", ZIT, f"internal/notification/static/i18n/{loc}.yaml"
    if "ory" in families:
        for flow in ORY_FLOWS:
            names = ["email.subject", "email.body.plaintext"]
            if flow.endswith("_code/valid"):
                names.append("sms.body")
            for name in names:
                yield "ory", flow, name, ORY, f"courier/template/courier/builtin/templates/{flow}/{name}.gotmpl"

def fill(text):
    # Treat sources as text, never execute upstream PHP/Go/FreeMarker/HTML.
    text = re.sub(r"{{\s*(?:if\s+\.RequestURLDomain|end\s*-?)\s*}}", "", text)
    def sub(m):
        key = m[1].strip().lstrip(".").lower()
        if key not in VALUES:
            raise ValueError(f"Unknown template variable: {m[0]}")
        return VALUES[key]
    return re.sub(r"{{\s*([^{}]+?)\s*}}", sub, text)

def corpus(data):
    rows = []
    def add(fam, ident, channel, parts, positive):
        body = "\n".join(str(x).strip() for x in parts if x and str(x).strip())
        # Compare what a mail notification can display, not HTML syntax.
        body = html.unescape(body)
        body = re.sub(r"<(?:br\s*/?|/p)>", "\n", body, flags=re.I)
        body = re.sub(r"</?(?:p|strong|b|em)>", "", body, flags=re.I)
        if positive != (TOKEN in body):
            raise ValueError("Unexpected/missing OTP slot: " + ident)
        body = re.sub(r"[ \t]+", " ", body.replace("\r", "")).strip().replace("\\", "\\\\").replace("\n", r"\n")
        rows.append("\t".join(("public-" + fam, ident, channel, "six" if positive else "none", body)))
    for (fam, loc, name), raw in sorted(data.items()):
        if fam == "appwrite" and name == "locale":
            d = json.loads(raw)
            for flow in ("otpSession", "otpRecovery", "otpVerification", "mfaChallenge", "magicSession", "sessionAlert"):
                def get(k):
                    return fill(d.get(f"emails.{flow}.{k}", ""))
                pos = flow in ("otpSession", "otpRecovery", "otpVerification", "mfaChallenge")
                if not get("subject"):
                    continue  # the locale does not publish this flow
                if pos and get("description"):
                    schema = "email-mfa-challenge" if flow == "mfaChallenge" else "email-otp"
                    slots = re.findall(r"{{(\w+)}}", data[fam, "schema", schema])
                    if slots.count("otp") != 1:
                        raise ValueError("Appwrite rendering schema changed")
                    add(fam, f"{loc}.{flow}.body", "email", [get("subject")] +
                        [TOKEN if k == "otp" else get(k) for k in slots], True)
                if pos and TOKEN in get("preview"):
                    add(fam, f"{loc}.{flow}.preview", "email", [get("subject"), get("preview")], True)
                if not pos and flow == "magicSession" and get("optionUrl"):
                    add(fam, f"{loc}.{flow}", "email", [get("subject"), get("hello"), get("optionButton"),
                        get("buttonText"), get("optionUrl"), LINK, get("clientInfo"), get("thanks"), get("signature"), get("securityPhrase")], False)
                if not pos and flow == "sessionAlert" and get("body"):
                    add(fam, f"{loc}.{flow}", "email", [get(k) for k in ("subject", "hello", "body", "listDevice",
                        "listIpAddress", "listCountry", "footer", "thanks", "signature")], False)
            sms = fill(d.get("sms.verification.body", ""))
            if TOKEN in sms:
                add(fam, loc + ".verify-sms", "sms", [sms], True)
        elif fam == "keycloak":
            fields = dict(line.split("=", 1) for line in raw.splitlines() if "=" in line and not line.startswith(("#", "!")))
            for key, subject, pos in [("emailVerificationBodyCode", "emailVerificationSubject", True),
                    ("emailVerificationBody", "emailVerificationSubject", False), ("passwordResetBody", "passwordResetSubject", False)]:
                if not fields.get(key) or "{0}" not in fields[key]:
                    continue
                def java(s):
                    def unescape(m):
                        t = m[1]
                        if t.startswith("u") and len(t) == 5:
                            return chr(int(t[1:], 16))
                        return {"n":"\n", "t":"\t", "r":"\r", "f":"\f"}.get(t, t)
                    return re.sub(r"\\(u[0-9a-fA-F]{4}|.)", unescape, s).replace("''", "'")
                msg = java(fields[key]).replace("{0}", TOKEN if pos else LINK).replace("{1}", "12").replace("{2}", SITE).replace("{3}", "12 minutes")
                add(fam, loc + "." + key, "email", [java(fields.get(subject, "")), msg], pos)
        elif fam == "zitadel":
            # These pinned files are two-level maps of strings. Handle plain,
            # quoted and indented block scalars, with no YAML constructors.
            groups = {}; section = None; lines = raw.splitlines(); i = 0
            while i < len(lines):
                line = lines[i]; i += 1
                if re.fullmatch(r"[\w]+:", line):
                    section = groups.setdefault(line[:-1], {})
                    continue
                m = re.match(r"^  (\w+):\s*(.*)$", line)
                if not m or section is None:
                    continue
                key, value = m.groups()
                if value in (">-", "|-", ">", "|"):
                    block = []
                    while i < len(lines) and (not lines[i].strip() or lines[i].startswith("    ")):
                        block.append(lines[i][4:]); i += 1
                    value = "\n".join(block).strip()
                    if m[2].startswith(">"):
                        value = re.sub(r"(?<!\n)\n(?!\n)", " ", value).replace("\n\n", "\n")
                elif len(value) > 1 and value[0] == value[-1] == "'":
                    value = value[1:-1].replace("''", "'")
                elif len(value) > 1 and value[0] == value[-1] == '"':
                    value = json.loads(value)
                section[key] = value
            for flow in ("InitCode", "PasswordReset", "VerifyEmail", "VerifyPhone", "VerifyEmailOTP", "VerifySMSOTP",
                         "PasswordlessRegistration", "PasswordChange", "DomainClaimed"):
                d = groups.get(flow, {})
                if not d.get("Text"):
                    continue
                sms = flow in ("VerifySMSOTP", "VerifyPhone")
                parts = [fill(d.get(k, "")) for k in (("Text",) if sms else ("Subject", "Greeting", "Text", "ButtonText"))]
                # Some locales publish link-only versions of the same flow.
                add(fam, loc + "." + flow, "sms" if sms else "email", parts, any(TOKEN in x for x in parts))
        elif fam == "ory" and name == "email.subject":
            for n, channel in (("email.body.plaintext", "email"), ("sms.body", "sms")):
                if (fam, loc, n) not in data:
                    continue
                body = fill(data[fam, loc, n])
                positive = loc.endswith("_code/valid")
                add(fam, loc + "." + channel, channel, [fill(raw), body] if channel == "email" else [body], positive)
    if ("mozilla", "schema", "verifyLoginCode") in data:
        mozilla_templates.render(data, add, LINK, TOKEN)
    return rows

if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--stress-output", type=Path, help="also write paired code removal and distractor cases")
    parser.add_argument("--families", nargs="+", choices=FAMILIES, default=FAMILIES)
    args = parser.parse_args()
    if args.stress_output and args.output.resolve() == args.stress_output.resolve():
        parser.error("use separate output files for public and derived cases")
    with concurrent.futures.ThreadPoolExecutor(max_workers=8) as pool:
        sources = dict(pool.map(fetch, requests(args.families)))
    rows = corpus(sources)
    content = ("\n".join(sorted(rows)) + "\n").encode("utf-8")
    complete = set(args.families) == set(FAMILIES)
    digest = hashlib.sha256(content).hexdigest()
    if complete and digest != "c2d8d194efafdad4ec4887570a65a99a3d97d93424145ed6cff297c8810c9e0f":
        raise ValueError("Pinned public corpus changed; review sources and rendering before replacing the snapshot.")
    args.output.write_bytes(content)
    print(f"{len(sources)} pinned source files; {len(rows)} records; SHA-256 {digest}")
    if args.stress_output:
        stress = []
        details = r"Order number: 693174; Amount: 4,580 JPY; Merchant: QVZTKJMX.\n"
        for row in sorted(rows):
            family, ident, channel, shape, body = row.split("\t")
            # A naked number plus an unrelated receipt is intentionally not a
            # positive: removing all context changes the correct interpretation.
            if body.strip() == TOKEN:
                continue
            def variant(suffix, mode, value):
                stress.append("\t".join(("stress-" + family[7:], ident+"."+suffix, channel, mode, value)))
            variant("with-details", shape, details + body)
            if shape != "none":
                masked = body.replace(TOKEN, "••••••")
                variant("code-hidden", "none", masked)
                variant("details-code-hidden", "none", details + masked)
        altered = ("\n".join(stress)+"\n").encode("utf-8")
        if complete and hashlib.sha256(altered).hexdigest() != "a26eff645366c91435fce0044abd63c8c78c4891a7698442e086af4e356fc36a":
            raise ValueError("Derived corpus changed; review the generated cases before updating the snapshot.")
        args.stress_output.write_bytes(altered)
        print(f"{len(stress)} derived stress records (not additional upstream templates)")
