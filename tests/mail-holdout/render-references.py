"""Render controlled notification previews. Source files are read as data, never executed."""
from pathlib import Path
from concurrent.futures import ThreadPoolExecutor
from urllib.request import urlopen, Request
import argparse, hashlib, html, json, re, unicodedata
ROOT=Path(__file__).resolve().parent
p=argparse.ArgumentParser(description=__doc__)
p.add_argument("--cache",type=Path,required=True)
p.add_argument("--output",type=Path,required=True)
args=p.parse_args()
CACHE=args.cache
CACHE.mkdir(parents=True,exist_ok=True)
NC="https://raw.githubusercontent.com/datenschutz-individuell/twofactor_email/c22b9506eebb52e794b7465eed615d1a7c43b780/"
WP="https://raw.githubusercontent.com/WordPress/two-factor/d742cfdc6565b93de93c4656bb5739a922181b0c/"
GT="https://raw.githubusercontent.com/go-gitea/gitea/024115b2285154204501138b14da0fc730564902/"
nc_langs=["en","ja","zh_CN","de","fr","es","ar","tr"]
gt_langs=["en-US","ja-JP","zh-CN","de-DE","fr-FR","es-ES"]
urls={"nc-app.php":NC+"lib/Service/AppSettings.php","wp.php":WP+"providers/class-two-factor-email.php"}
for loc in nc_langs[1:]: urls[f"nc-{loc}.json"]=NC+f"l10n/{loc}.json"
for loc in gt_langs: urls[f"gt-{loc}.json"]=GT+f"options/locale/locale_{loc}.json"
for key in ["activate","activate_email","reset_passwd","register_notify"]:
    urls[f"gt-{key}.tmpl"]=GT+f"templates/mail/user/auth/{key}.tmpl"
def fetch(item):
    name,url=item
    path=CACHE/name
    if not path.exists():
        data=urlopen(Request(url,headers={"User-Agent":"WAOTP local QA"}),timeout=18).read()
        path.write_bytes(data)
    return name,path.read_text(encoding="utf-8")
with ThreadPoolExecutor(max_workers=8) as pool: data=dict(pool.map(fetch,urls.items()))
manifest={k:{"url":url,"sha256":hashlib.sha256((CACHE/k).read_bytes()).hexdigest()} for k,url in urls.items()}
expected=json.loads((ROOT/"reference-sources.json").read_text("utf8"))
if manifest!=expected: raise ValueError("Reference provider source bytes changed")
rows=[]; seen={}; bases=0; dedup=0; boundary_skips=0
def add(group,id,sub,body,expected,public=True):
    global bases,dedup,boundary_skips
    bases+=1
    assert not expected or expected in ''.join(str(unicodedata.decimal(c)) if c.isdecimal() else c for c in (sub+"\n"+body)), id
    variants=[("full",body)]
    if public and len(body)>80: variants.append(("clip80",body[:80]+"…"))
    for mode,b in variants:
        want=expected
        if public and expected is not None and expected not in sub:
            if mode=="clip80" and b[:-1].endswith(expected) and expected not in b[:-1][:-len(expected)]:
                boundary_skips+=1;continue
            if expected not in b: want=None
        for layout,txt in [("lines",sub+"\n"+b),("flat"," ".join((sub+"\n"+b).split()))]:
            if txt in seen:
                assert seen[txt]==want, id
                dedup+=1;continue
            seen[txt]=want
            rows.append(dict(id=id+"/"+mode+"/"+layout,group=group,source=id,expected=want,text=txt))
def clean(t):
    return html.unescape(re.sub(r"<[^>]+>","",t)).strip()
# Nextcloud's default localized subject/body. Branding logo and deployment-specific footer omitted.
nk=["Login attempt for %s","Your two-factor authentication code for {cloud} is:","The code is valid for {validity} minutes.","If you did not try to log in, somebody else knows your username and your password — change your password and inform your administrator."]
assert all(k in data["nc-app.php"] for k in nk)
for loc in nc_langs:
    trans={} if loc=="en" else json.loads(data[f"nc-{loc}.json"])["translations"]
    def tr(k): return (trans.get(k) or k).replace("%s","Mina @ Maple Cloud").replace("{cloud}","Maple Cloud").replace("{validity}","10")
    add("public-otp","nextcloud/"+loc,tr(nk[0]),"\n\n".join([tr(nk[1]),"084267",tr(nk[2])+" "+tr(nk[3])]),"084267")
# WordPress's subject repeats the token shown in the body. Values are fictional.
wp=data["wp.php"].replace("\\'","'")
sk="[%1$s] Login confirmation code: %2$s"; note="Please complete the login by entering the verification code below:"
expires="This code will expire in %d minutes."
signed="A user from IP address %1$s has successfully authenticated as %2$s. If this wasn't you, please change your password."
assert all(k in wp for k in [sk,note,expires,signed])
add("public-otp","wordpress/en",sk.replace("%1$s","Maple Journal").replace("%2$s","085291"),"\n\n".join([note,"085291",expires.replace("%d","15"),signed.replace("%1$s","192.0.2.18").replace("%2$s","mina")]),"085291")
# Gitea: actual subject keys and visible body paragraphs. A recovery parameter inside a URL is not an issued text code.
ef=json.loads(data["gt-en-US.json"])
for loc in gt_langs:
    d=json.loads(data[f"gt-{loc}.json"])
    def tr(k,*args):
        v=d.get(k,ef[k])
        auto=iter(args)
        def sub(m):
            return args[int(m.group(1))-1] if m.group(1) else next(auto)
        return clean(re.sub(r"%(?:\[(\d+)\])?[sd]",sub,v))
    life=tr("tool.hours","3")
    srv="Maple Forge"; name="Mina"; uname="mina742"
    url="https://forge.example.test/user/"
    flows=[
        ("activate","activate_account",[],[tr("mail.activate_account.text_1",name,srv),tr("mail.activate_account.text_2",life),url+"activate?code=cb2784a7df043c8b463dd194a0671028",tr("mail.link_not_working_do_paste")]),
        ("activate_email","activate_email",[],[tr("mail.hi_user_x",name),tr("mail.activate_email.text",life),url+"activate_email?code=cb2784a7df043c8b463dd194a0671028&email=mina%40example.test",tr("mail.link_not_working_do_paste")]),
        ("reset_passwd","reset_password",[],[tr("mail.hi_user_x",name),tr("mail.reset_password.text",life),url+"recover_account?code=cb2784a7df043c8b463dd194a0671028",tr("mail.link_not_working_do_paste")]),
        ("register_notify","register_notify",[srv],[tr("mail.hi_user_x",name),tr("mail.register_notify.text_1",srv),tr("mail.register_notify.text_2",uname),url+"login",tr("mail.register_notify.text_3",url+"forgot_password")])
    ]
    for source,k,subject_args,paragraphs in flows:
        assert f"mail.{k}." in data[f"gt-{source}.tmpl"]
        add("public-link",f"gitea/{source}/{loc}",tr("mail."+k,*subject_args),"\n".join(paragraphs),None)

with args.output.open("w",encoding="utf8",newline="\n") as f:
    for row in rows:
        f.write("\t".join([row["id"],row["expected"] or "-",row["text"].replace("\n",r"\n")])+"\n")
print(len(manifest),"pinned source files;",len(rows),"rendered reference/OTP previews; SHA-256",hashlib.sha256(args.output.read_bytes()).hexdigest())
