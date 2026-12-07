"""Render frozen public mail templates as inert text. No accounts or inboxes."""
import argparse
import ast
import concurrent.futures
import hashlib
from html.parser import HTMLParser
import json
from pathlib import Path
import re
import time
from urllib.request import Request, urlopen

HERE = Path(__file__).resolve().parent
SOURCES = json.loads((HERE / "sources.json").read_text("utf8"))
SECOND = json.loads((HERE / "second-sources.json").read_text("utf8"))
FINAL = json.loads((HERE / "final-sources.json").read_text("utf8"))


def inputs(name, spec):
    if name == "django-allauth":
        base = "allauth/templates/account/email/"
        yield from (base + f + "_" + kind + ".txt" for f in spec["flows"] for kind in ("subject", "message"))
        yield from (base + f + ".txt" for f in ("base_message", "base_notification"))
        yield from ("allauth/locale/" + lang + "/LC_MESSAGES/django.po" for lang in spec["locales"] if lang != "en")
    elif name == "bitwarden":
        yield "src/Core/MailTemplates/Handlebars/Layouts/Basic.text.hbs"
        yield from ("src/Core/MailTemplates/Handlebars/Auth/" + f + ".text.hbs" for f in spec["flows"])
    elif name == "authelia":
        yield from ("internal/templates/embed/notification/" + f + ".txt" for f in spec["flows"])
    elif name == "authentik":
        yield "authentik/stages/email/templates/email/base.html"
        for f in spec["flows"]:
            stage, flow = f.split("/")
            yield f"authentik/stages/{stage}/templates/email/{flow}.html"
    elif name == "pocketbase":
        yield spec["templates"]
    elif name in ("rauthy", "grafana"):
        if name == "rauthy": yield "src/data/src/rauthy_config.rs"
        for flow in spec["flows"]:
            yield spec["templates"].replace("<flow>", flow)
            if "translations" in spec: yield spec["translations"].replace("<flow>", flow)
    else:
        raise ValueError(name)


def fetch(cache, sources=SOURCES):
    def one(item):
        name, spec, file = item
        target = cache / name / spec["rev"] / file
        if not target.exists():
            url = "https://raw.githubusercontent.com/{}/{}/{}".format(spec["repo"], spec["rev"], file)
            for i in range(3):
                try:
                    with urlopen(Request(url, headers={"User-Agent": "WAOTP-template-checks"}), timeout=25) as reply:
                        value = reply.read()
                    target.parent.mkdir(parents=True, exist_ok=True)
                    target.write_bytes(value)
                    break
                except OSError:
                    if i == 2: raise
                    time.sleep(i + 1)
        return (name, file), target.read_text("utf-8-sig")
    jobs = [(name, spec, f) for name, spec in sources.items() for f in inputs(name, spec)]
    with concurrent.futures.ThreadPoolExecutor(max_workers=8) as pool:
        return dict(pool.map(one, jobs))


# Only read singular, non-fuzzy translations. No provider code, template
# filters or template loader is executed. An unsupported tag fails the check.
def catalog(po):
    result = {}
    for entry in re.split(r"\n\s*\n", po):
        if re.search(r"^#,.*\bfuzzy\b|^msgctxt |^msgid_plural ", entry, re.M):
            continue
        fields = {}
        active = None
        for line in entry.splitlines():
            m = re.fullmatch(r'(msgid|msgstr) (".*")', line)
            if m:
                active = m[1]; fields[active] = ast.literal_eval(m[2])
            elif line.startswith('"') and active:
                fields[active] += ast.literal_eval(line)
            else:
                active = None
        if fields.get("msgid") and fields.get("msgstr"):
            result[fields["msgid"]] = fields["msgstr"]
    return result


def inherit(leaf, templates):
    overrides = {}
    for _ in range(5):
        tree = []; stack = [(None, tree)]; local = {}
        for part in re.split(r"({%\s*(?:block\s+\w+|endblock(?:\s+\w+)?)\s*%})", leaf):
            tag = re.fullmatch(r"{%\s*block\s+(\w+)\s*%}", part)
            if tag:
                name = tag[1]; children = []; local[name] = children
                stack[-1][1].append((name, children)); stack.append((name, children))
            elif re.fullmatch(r"{%\s*endblock(?:\s+\w+)?\s*%}", part):
                stack.pop()
            else:
                stack[-1][1].append(part)
        if len(stack) != 1: raise ValueError("Unclosed block")
        parent = re.search(r"""{%\s*extends\s+["']([^"']+)["']\s*%}""", leaf)
        if parent:
            overrides = {**local, **overrides}
            leaf = templates[parent[1].rsplit("/", 1)[-1]]
        else:
            def walk(items):
                return "".join(x if isinstance(x, str) else walk(overrides.get(x[0], x[1])) for x in items)
            return walk(tree)
    raise ValueError("Cyclic template")


VAR = re.compile(r"{{\s*(\w+)\s*}}")
def django(leaf, templates, params, trans):
    text = inherit(leaf, templates)
    def translated(m):
        key = VAR.sub(lambda v: "%(" + v[1] + ")s", m[1])
        localized = trans.get(key, key)
        return re.sub(r"%\((\w+)\)s", lambda v: params[v[1]], localized)
    text = re.sub(r"{%\s*blocktrans(?:late)?\b[^%]*%}(.*?){%\s*endblocktrans(?:late)?\s*%}", translated, text, flags=re.S)
    text = re.sub(r"{%\s*trans\s+(.+?)\s*%}", lambda m: trans.get(ast.literal_eval(m[1]), ast.literal_eval(m[1])), text)
    text = re.sub(r"{%\s*if username\s*%}(.*?){%\s*endif\s*%}", lambda m: m[1] if params["username"] else "", text, flags=re.S)
    text = re.sub(r"{%\s*(?:load [\w ]+|autoescape off|endautoescape)\s*%}", "", text)
    return VAR.sub(lambda m: params[m[1]], text)


class Visible(HTMLParser):
    def __init__(self):
        super().__init__(convert_charrefs=True); self.out = []; self.hidden = 0
    def handle_starttag(self, tag, attrs):
        if tag in ("head", "style", "script"): self.hidden += 1
        if tag in ("br", "h1", "td", "p", "div"): self.out.append("\n")
    def handle_endtag(self, tag):
        if tag in ("head", "style", "script"): self.hidden -= 1
        if tag in ("h1", "td", "p", "div", "tr"): self.out.append("\n")
    def handle_data(self, data):
        if not self.hidden: self.out.append(re.sub(r"\s+", " ", data))


MARK = "~DELIVERY-SLOT~"  # Located only by the provider's actual field.
VALUE = "071846"
LINK = "https://access.example.test/continue/483792?ticket=716235"
PARAMS = dict(code=MARK, token=MARK, Token=MARK, OneTimeCode=MARK,
    site_name="Example Service", site_domain="access.example.test", username="Robin", DisplayName="Robin",
    email="robin@example.test", AffectedEmail="robin@example.test", AccountEmail="robin@example.test",
    password_reset_url=LINK, signup_url=LINK, url=LINK, Url=LINK, WebVaultUrl=LINK,
    LinkURL=LINK, RevocationLinkURL=LINK, Domain="access.example.test",
    user_agent="Example Browser", DeviceType="Web browser", expires="10 minutes", Expiry="10",
    ip="192.0.2.42", RemoteIP="192.0.2.42", IpAddress="192.0.2.42", DeviceIp="192.0.2.42",
    timestamp="2025-09-14 18:47 UTC", TheDate="2025-09-14", TheTime="18:47", TimeZone="UTC",
    EmailTotpAction="logging in", TwoFactorType="Authenticator app", Title="Device registered",
    BodyPrefix="a new", BodyEvent="device", BodySuffix="was registered.")


def variants(source):
    for name, spec in SOURCES.items():
        files = {Path(k).name: v for (family, k), v in source.items() if family == name and not k.endswith(".po")}
        if name == "django-allauth":
            for loc in spec["locales"]:
                data = {} if loc == "en" else catalog(source[name, f"allauth/locale/{loc}/LC_MESSAGES/django.po"])
                for flow in spec["flows"]:
                    body = "\n".join(django(files[f"{flow}_{part}.txt"], files, PARAMS, data) for part in ("subject", "message"))
                    yield f"{name}/{loc}/{flow}", body, flow in ("login_code", "password_reset_code")
        elif name == "bitwarden":
            for flow in spec["flows"]:
                raw = files[flow + ".text.hbs"]
                child = re.fullmatch(r"\s*{{#>BasicTextLayout}}(.*?){{/BasicTextLayout}}\s*", raw, flags=re.S)[1]
                raw = files["Basic.text.hbs"].replace("{{>@partial-block}}", child)
                body = re.sub(r"{{{(\w+)}}}|{{(\w+)}}", lambda m: PARAMS[m[1] or m[2]], raw)
                yield f"{name}/en/{flow}", body, flow in ("OTPEmail", "TwoFactorEmail", "SendAccessEmailOtpEmail")
        elif name == "authelia":
            for flow in spec["flows"]:
                raw = files[flow + ".txt"]
                raw = re.sub(r"{{- \$keys := .*?{{ end }}", "Date: 2025-09-14\nDevice: Web browser", raw, flags=re.S)
                body = re.sub(r"{{\s*\.(\w+)\s*}}", lambda m: PARAMS[m[1]], raw)
                yield f"{name}/en/{flow}", body, flow == "IdentityVerificationOTC"
        else:
            for flow in spec["flows"]:
                leaf = files[flow.split("/")[1] + ".html"]
                parser = Visible(); parser.feed(django(leaf, files, PARAMS, {})); parser.close()
                yield f"{name}/en/{flow}", "".join(parser.out), flow.endswith("/email_otp")


def second_variants(source):
    # Parse only literal Rust data from the pinned upstream configuration. In
    # particular, do not compile the service or run its email delivery path.
    name = "rauthy"; spec = SECOND[name]
    config = source[name, "src/data/src/rauthy_config.rs"]
    literal = r'"(?:[^"\\]|\\.)*"'
    def values(block):
        block = re.sub(r"\\\n\s*", "", block)
        found = re.findall(r"(?m)^\s*(\w+):\s*(?:Some\(\s*)?(" + literal + r"|None)", block)
        return {k: ("" if v=="None" else json.loads(v)) for k,v in found}
    for flow in spec["flows"]:
        lang = source[name, spec["translations"].replace("<flow>", flow)]
        template = source[name, spec["templates"].replace("<flow>", flow)]
        locales = {k.lower().replace("_", "") for k in re.findall(r"Language::(\w+) =>", lang)}
        if flow in ("reset", "otp"):
            key = "email_otp" if flow=="otp" else "password_reset"
            block = re.search(r"(?ms)^ {16}"+key+r": VarsTemplatesLanguages \{(.*?)^ {16}\},", config)[1]
            data = {loc: values(b) for loc,b in re.findall(r"(?ms)^\s+(\w+): VarsTemplate \{(.*?)^ {20}\},", block)}
        else:
            data = {loc.replace("_",""): values(b) for loc,b in re.findall(r"(?ms)fn build_(\w+)\(\) -> Self \{\s*Self \{(.*?)^\s*\}", lang)}
        if not locales or set(data)!=locales: raise ValueError(f"Missing {flow} translations: {set(data)^locales}")
        for loc, words in data.items():
            values_ = dict(email_sub_prefix="Example Service", code=MARK, email_changed_to="robin@example.test",
                changed_by_admin="", user_agent="Example Browser", ip="192.0.2.42", location="Example City",
                link=LINK, link_request_new=LINK, link_revoke=LINK, link_account=LINK,
                exp="2025-09-14 18:47 UTC", header=words["subject"])
            values_.update(words)
            txt = re.sub(r"\s*{%-", "{%", template)
            txt = re.sub(r"-(%}|}})\s*", r"\1", txt)
            txt = re.sub(r"{%\s*if !(\w+)\.is_empty\(\)\s*%}(.*?){%\s*endif\s*%}", lambda m: m[2] if values_[m[1]] else "", txt, flags=re.S)
            txt = VAR.sub(lambda m: values_[m[1]], txt)
            yield f"{name}/{loc}/{flow}", "Example Service - "+words["subject"]+"\n"+txt, flow=="otp"
    name = "grafana"; spec = SECOND[name]
    for flow in spec["flows"]:
        txt = source[name, spec["templates"].replace("<flow>", flow)]
        params = dict(Name="Robin", AppUrl="https://access.example.test/", EmailCodeValidHours="2",
                      VerificationEmailLifetimeHours="2", Code="731584")
        txt = re.sub(r'\[\[HiddenSubject \.Subject "([^"]*)"\]\]', r"\1", txt)
        txt = re.sub(r"\[\[\.(\w+)\]\]", lambda m: params[m[1]], txt)
        if "[[" in txt: raise ValueError(flow)
        # Both templates deliver a link; the token in its query is not entered by the reader.
        yield f"{name}/en/{flow}", txt, False


def final_variants(source):
    spec = FINAL["pocketbase"]; raw = source["pocketbase",spec["templates"]]
    data = dict(AppName="Example Service",AppURL="https://access.example.test",Token="731584",
                OTP=MARK,OTPId="628593",AlertInfo="192.0.2.42 – Example Browser")
    def concat(expr):
        out=[]; pos=0
        for m in re.finditer(r'"(?:[^"\\]|\\.)*"|`[^`]*`|EmailPlaceholder(\w+)',expr):
            if expr[pos:m.start()].strip() not in ("","+"): raise ValueError(expr)
            out.append(data[m[1]] if m[1] else m[0][1:-1] if m[0].startswith("`") else json.loads(m[0]))
            pos=m.end()
        if expr[pos:].strip(): raise ValueError(expr)
        return "".join(out)
    matches=list(re.finditer(r'(?ms)^var default(\w+)Template = EmailTemplate\{\s*Subject: (.*?),\s*Body: (.*?),\s*^}',raw))
    if len(matches)!=raw.count("= EmailTemplate{"): raise ValueError("Template missing")
    for m in matches:
        parser=Visible(); parser.feed(concat(m[3])); parser.close()
        yield "pocketbase/en/"+m[1],concat(m[2])+"\n"+"".join(parser.out),m[1]=="OTP"


def main():
    ap = argparse.ArgumentParser(description=__doc__); ap.add_argument("--cache", type=Path, required=True)
    ap.add_argument("--output", type=Path, required=True)
    group=ap.add_mutually_exclusive_group(); group.add_argument("--second",action="store_true"); group.add_argument("--final",action="store_true")
    args = ap.parse_args()
    specs, render = (FINAL,final_variants) if args.final else (SECOND,second_variants) if args.second else (SOURCES,variants)
    source = fetch(args.cache,specs); rows = []; origins = 0
    for label, body, positive in render(source):
        if body.count(MARK) != int(positive) or any(s in body for s in ("{{", "{%", "}}", "%(", VALUE)):
            raise ValueError("Unrendered or unexpected slot in " + label)
        origins += 1
        for suffix, expected in ([("delivered", VALUE), ("removed", "-")] if positive else [("no-code", "-")]):
            raw = body.replace(MARK, "" if expected == "-" else VALUE)
            clean = [re.sub(r"\s+", " ", s).strip() for s in raw.splitlines()]
            text = r"\n".join(s for s in clean if s)
            if not text or (VALUE in text) != (expected != "-"): raise ValueError(label)
            rows.append("\t".join((f"{label}/{suffix}", expected, text)))
    payload = ("\n".join(rows)+"\n").encode("utf8"); args.output.write_bytes(payload)
    print(f"{len(source)} source files; {origins} provider/flow/locale records; {len(rows)} rendered rows; SHA-256 {hashlib.sha256(payload).hexdigest()}")


if __name__ == "__main__":
    main()
