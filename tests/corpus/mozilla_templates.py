"""Independent source: Mozilla Accounts plaintext bodies and their Fluent messages."""
import re

APP = ("mozilla/fxa", "70c56e8adaaadc7b82860545d02963dc70289df1")
L10N = ("mozilla/fxa-content-server-l10n", "67050b2a42527641888acfea2b745a1a377e42a4")
LOCALES = "ar ast be bg bn bs ca cak cs cy da de dsb el en en_CA en_GB es es_AR es_CL es_ES es_MX et eu fa fi fr fur fy fy_NL gd gl gn he hi hi_IN hr hsb hu hy_AM ia id is it ja ka kab kk km ko lt mk ml ms my nb_NO ne_NP nl nn_NO pa_IN pl pt pt_BR pt_PT rm ro ru scn sk sl sq sr su sv sv_SE te tg th tl tr tt uk ur uz vi zh_CN zh_TW".split()
FLOWS = ("verifyLoginCode", "verifyShortCode", "passwordChanged", "passwordReset", "newDeviceLogin", "recovery")
PARTIALS = ("userInfo", "automatedEmailChangePassword", "automatedEmailNoAction",
            "automatedEmailResetPassword", "manageAccount", "support")

def requests():
    base = "packages/fxa-auth-server/lib/senders/emails/"
    for flow in FLOWS:
        yield "mozilla", "schema", flow, APP, base + "templates/" + flow + "/index.txt"
    for part in PARTIALS:
        yield "mozilla", "partial", part, APP, base + "partials/" + part + "/index.txt"
    for lang in LOCALES:
        yield "mozilla", lang, "locale", L10N, "locale/" + lang + "/emails.ftl"

def render(data, add, link, token):
    values = dict(serviceName="Meadow", code=token, link=link, passwordChangeLink=link,
                  resetLink=link, supportUrl="https://help.example.test/account",
                  primaryEmail="reader@example.test", date="June 15, 2031", time="14:32 UTC")
    terms = {"brand-mozilla":"Mozilla", "product-mozilla-account":"Mozilla account", "brand-firefox":"Firefox",
             "brand-mozilla-account":"Mozilla account", "product-firefox-accounts":"Firefox accounts",
             "brand-mozilla-accounts":"Mozilla accounts"}
    for lang in LOCALES:
        raw = data["mozilla", lang, "locale"]
        # An empty first line or indented continuation requires a Fluent
        # formatter. For these keys fall back to the upstream English text;
        # never use a partial translation or execute an expression.
        messages = {}
        lines = raw.splitlines()
        for i, line in enumerate(lines):
            m = re.match(r"^([\w-]+) = (.+)$", line)
            if m and (i+1 == len(lines) or not lines[i+1].startswith((" ", "\t"))):
                messages[m[1]] = m[2]

        def build(template):
            out = []
            for line in template.splitlines():
                include = re.fullmatch(r"<%- include\('/partials/(\w+)/index.txt'\) %>", line.strip())
                if include:
                    part = include[1]
                    # The real conditional userInfo partial emits only populated
                    # fields. Use fake address/date/time and omit optional device/location.
                    if part == "userInfo":
                        schema = data["mozilla", "partial", part]
                        if not all("<%- "+k+" %>" in schema for k in ("primaryEmail","date","time")):
                            raise ValueError("Unexpected Mozilla userInfo schema")
                        out.extend(values[k] for k in ("primaryEmail","date","time"))
                    else:
                        out.extend(build(data["mozilla", "partial", part]))
                    continue
                m = re.fullmatch(r'([\w-]+) = "(.*)"', line)
                if m:
                    source = m[2]
                    loc = messages.get(m[1], source)
                    loc = re.sub(r"\{\s*\$([\w-]+)\s*}", lambda v: values.get(v[1],v[0]), loc)
                    loc = re.sub(r"\{\s*-([\w-]+)\s*}", lambda v: terms.get(v[1],v[0]), loc)
                    line = source if re.search(r"\{[^{}]+\}", loc) else loc
                line = re.sub(r"<%- (\w+) %>", lambda v: values[v[1]], line)
                if "<%" in line:
                    raise ValueError("Unexpected Mozilla template expression")
                if line.strip():
                    out.append(line)
            return out

        for flow in FLOWS:
            add("mozilla", lang + "." + flow, "email", build(data["mozilla","schema",flow]),
                flow in ("verifyLoginCode","verifyShortCode"))
