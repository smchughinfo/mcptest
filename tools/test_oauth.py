#!/usr/bin/env python3
"""End-to-end test of bank (OAuth/OIDC server) -> platform (token validation). Plays the role of a browser + client:
authorization code + PKCE with curl.exe (Docker's ports aren't reachable from WSL), then calls the platform's /mcp
with the token the BANK issued. Exit 1 on any FAIL."""
import base64, hashlib, html, json, os, re, secrets, subprocess, sys, urllib.parse, uuid, sqlite3

BANK, PLATFORM = "http://localhost:5080", "http://localhost:5090"
ISSUER = os.environ.get("BANK_ISSUER", "http://192.168.0.100:5080/")
CLIENT, REDIRECT = "test-cli", "http://127.0.0.1/callback"
SCOPE = "openid email recommendations:read offline_access"
ALICE = ("alice@bank.test", "alice-demo-pass1", "11111111-1111-1111-1111-111111111111")
WIN_TMP = subprocess.check_output(["cmd.exe", "/c", "echo %TEMP%"], cwd="/mnt/c").decode().strip()
fails = 0

def check(name, ok, detail=""):
    global fails
    print(("PASS " if ok else "FAIL ") + name + ("" if ok else f"  ({str(detail)[:200]})"))
    fails += 0 if ok else 1

def curl(url, form=None, jar=None, headers=(), method=None):
    cmd = ["curl.exe", "-s", "-i", "-m", "20"]
    if jar: cmd += ["-c", jar, "-b", jar]
    if method: cmd += ["-X", method]
    for h in headers: cmd += ["-H", h]
    for k, v in (form or {}).items(): cmd += ["--data-urlencode", f"{k}={v}"]
    out = subprocess.run(cmd + [url], capture_output=True).stdout.decode(errors="replace")
    head, _, body = out.partition("\r\n\r\n")
    lines = head.split("\r\n")
    status = int(lines[0].split()[1])
    hdrs = {l.split(":", 1)[0].lower(): l.split(":", 1)[1].strip() for l in lines[1:] if ":" in l}
    return status, hdrs, body

def new_jar():
    return WIN_TMP + "\\mcptest-jar-" + uuid.uuid4().hex[:8] + ".txt"

def drop(jar):
    p = subprocess.check_output(["wslpath", "-u", jar]).decode().strip()
    if os.path.exists(p): os.remove(p)

def pkce():
    v = secrets.token_urlsafe(48)
    return v, base64.urlsafe_b64encode(hashlib.sha256(v.encode()).digest()).decode().rstrip("=")

def authorize_url(challenge, state, **over):
    q = {"client_id": CLIENT, "redirect_uri": REDIRECT, "response_type": "code", "scope": SCOPE, "state": state,
         "code_challenge": challenge, "code_challenge_method": "S256"}
    q.update(over)
    return BANK + "/connect/authorize?" + urllib.parse.urlencode({k: v for k, v in q.items() if v is not None})

def absolute(loc): return urllib.parse.urljoin(BANK + "/", loc)

def login(jar, email, password, return_url):
    s, h, body = curl(BANK + "/login?returnUrl=" + urllib.parse.quote(return_url, safe=""), jar=jar)
    m = re.search(r'name="(__RequestVerificationToken)" value="([^"]+)"', body)
    return curl(BANK + "/login", jar=jar, form={m.group(1): html.unescape(m.group(2)), "email": email, "password": password, "returnUrl": return_url})

def get_code(email, password, challenge, state, jar=None, **over):
    """Browser leg: authorize -> (login) -> authorize -> redirect to the client with ?code=. Returns (code, state, jar, last_response)."""
    jar = jar or new_jar()
    url = authorize_url(challenge, state, **over)
    s, h, _ = curl(url, jar=jar)
    if s == 302 and "/login" in h.get("location", ""):
        ret = urllib.parse.parse_qs(urllib.parse.urlparse(absolute(h["location"])).query)["ReturnUrl"][0]
        s, h, _ = login(jar, email, password, ret)
        s, h, _ = curl(absolute(h["location"]), jar=jar)
    loc = h.get("location", "")
    q = urllib.parse.parse_qs(urllib.parse.urlparse(loc).query)
    return (q.get("code", [None])[0], q.get("state", [None])[0], jar, (s, h, loc, q))

def token(form):
    s, h, body = curl(BANK + "/connect/token", form=form)
    try: return s, json.loads(body)
    except Exception: return s, {"raw": body[:200]}

def redeem(code, verifier, **over):
    f = {"grant_type": "authorization_code", "code": code, "redirect_uri": REDIRECT, "client_id": CLIENT, "code_verifier": verifier}
    f.update(over)
    return token({k: v for k, v in f.items() if v is not None})

def jwt_parts(t):
    h, p, _ = t.split(".")
    d = lambda x: json.loads(base64.urlsafe_b64decode(x + "=" * (-len(x) % 4)))
    return d(h), d(p)

def mcp(tok, args=None, method="tools/call"):
    params = {"name": "get_recommendations", "arguments": args or {}} if method == "tools/call" else None
    body = {"jsonrpc": "2.0", "id": 1, "method": method, **({"params": params} if params else {})}
    cmd = ["curl.exe", "-s", "-m", "15", "-w", "\n%{http_code}", "-X", "POST", PLATFORM + "/mcp", "-H", "Content-Type: application/json",
           "-H", "Accept: application/json, text/event-stream", "-H", f"Authorization: Bearer {tok}", "--data-binary", "@-"]
    out = subprocess.run(cmd, input=json.dumps(body).encode(), capture_output=True).stdout.decode()
    text, _, code = out.rpartition("\n")
    data = next((json.loads(l[5:]) for l in text.splitlines() if l.startswith("data:")), None)
    return int(code), data

def tool_payload(data):
    try: return json.loads(data["result"]["content"][0]["text"])
    except Exception: return None

# ======================= the happy path =======================
v, ch = pkce(); state = secrets.token_hex(8)
jar = new_jar()
s, h, _ = curl(authorize_url(ch, state), jar=jar)
check("not logged in -> authorize redirects to the bank's login page", s == 302 and "/login" in h.get("location", ""), (s, h.get("location")))
code, got_state, jar, _ = get_code(*ALICE[:2], ch, state, jar=jar)
check("after login: redirected to the client with a code and the same state", code is not None and got_state == state, (code, got_state))
s, tok = redeem(code, v)
check("code + verifier -> tokens (access, id, refresh; Bearer)", s == 200 and all(k in tok for k in ("access_token", "id_token", "refresh_token")) and tok.get("token_type") == "Bearer", (s, tok))
at, idt, rt = tok.get("access_token", "."), tok.get("id_token", "."), tok.get("refresh_token", ".")
check("access token lifetime is short (<= 10 min)", 0 < tok.get("expires_in", 0) <= 600, tok.get("expires_in"))
hdr, claims = jwt_parts(at)
aud = claims.get("aud"); aud = aud if isinstance(aud, list) else [aud]
check("access token: signed RS256 JWT, readable (not encrypted)", at.count(".") == 2 and hdr.get("alg") == "RS256", hdr)
check("access token: iss = the bank's public address", claims.get("iss") == ISSUER, claims.get("iss"))
check("access token: aud = travel-api, sub = Alice's id", "travel-api" in aud and claims.get("sub") == ALICE[2], claims)
scopes = claims.get("scope"); scopes = scopes.split() if isinstance(scopes, str) else (scopes or [])
check("access token: carries scope recommendations:read", "recommendations:read" in scopes, scopes)
check("access token has no email/name (those go in the ID token only)", "email" not in claims and "name" not in claims, claims)
_, idc = jwt_parts(idt)
check("ID token is addressed to the client and carries the email", idc.get("aud") in (CLIENT, [CLIENT]) and idc.get("email") == ALICE[0], idc)

# ======================= the platform trusts the bank =======================
c, d = mcp(at); r = tool_payload(d)
ids = [x["id"] for x in r["recommendations"]] if r else []
check("platform accepts the bank's access token; partner comes from the issuer config", c == 200 and r and r["partner"] == "partner-demo-bank", (c, r))
check("the bank's partner bans cruises and caps at 3, and Alice (Gold; has booked city breaks, ski and resorts) sees those first, cheapest first", ids == ["ct-001", "rs-001", "sk-001"], ids)
check("Alice is a known member of the bank's partner, so her result is personalized", r and r["personalized"] is True, r)
vb, chb = pkce(); cb, _, jb, _ = get_code("bob@bank.test", "bob-demo-pass1", chb, "sb"); _, tb = redeem(cb, vb); drop(jb)
cB, dB = mcp(tb["access_token"]); rB = tool_payload(dB)
check("Bob (Silver, different history) gets a DIFFERENT order from the same catalog and the same partner rules", cB == 200 and rB and [x["id"] for x in rB["recommendations"]] == ["ct-001", "rs-001", "pk-002"], rB)
c4, d4 = mcp(at, {"maxPricePerPerson": 1500}); r4 = tool_payload(d4)
check("the cap applies after the bans and preferences: a price limit leaves only 2 (fewer than the cap, never padded)", c4 == 200 and r4 and [x["id"] for x in r4["recommendations"]] == ["ct-001", "rs-001"], r4)
c2, d2 = mcp(at, {"include": ["cruise"]}); r2 = tool_payload(d2)
c3, d3 = mcp(at, {"locations": ["Greece"]}); r3 = tool_payload(d3)
check("a preference can only narrow: including 'cruise' or asking for Greece cannot bring a banned offer back", c2 == 200 and r2 and r2["recommendations"] == [] and c3 == 200 and r3 and r3["recommendations"] == [], (r2, r3))
check("platform rejects the ID token used as a credential (wrong audience)", mcp(idt)[0] == 401)
check("platform rejects the refresh token used as a credential", mcp(rt)[0] == 401)
check("platform rejects a token CLAIMING the bank as issuer but signed with another key",
      mcp(subprocess.check_output(["docker.exe", "exec", "mcptest-platform-1", "dotnet", "Platform.dll", "mint-token", "iss=" + ISSUER]).decode().strip())[0] == 401)

# ======================= refresh (its own clean flow) =======================
vR, chR = pkce(); cR, _, _, _ = get_code(*ALICE[:2], chR, "sR", jar=jar)
_, tR = redeem(cR, vR)
s, t2 = token({"grant_type": "refresh_token", "refresh_token": tR.get("refresh_token", "x"), "client_id": CLIENT})
check("refresh token -> a new access token", s == 200 and "access_token" in t2, (s, t2))
c, d = mcp(t2.get("access_token", "x")); check("the refreshed token works at the platform", c == 200 and tool_payload(d), c)

# ======================= PKCE and code safety =======================
s, e = redeem(code, v)
check("a code can be used only once", s == 400 and e.get("error") == "invalid_grant", (s, e))
s, e = token({"grant_type": "refresh_token", "refresh_token": rt, "client_id": CLIENT})
check("replaying a used code revokes the tokens issued from it (refresh token now dead)", s == 400 and e.get("error") == "invalid_grant", (s, e))
v2, ch2 = pkce(); c2, _, _, _ = get_code(*ALICE[:2], ch2, "s2", jar=jar)
s, e = redeem(c2, "x" * 50)
check("wrong code_verifier is rejected", s == 400 and e.get("error") == "invalid_grant", (s, e))
v3, ch3 = pkce(); c3, _, _, _ = get_code(*ALICE[:2], ch3, "s3", jar=jar)
s, e = redeem(c3, None)
check("missing code_verifier is rejected", s == 400, (s, e))
_, _, _, last = get_code(*ALICE[:2], None, "s4", jar=jar, code_challenge=None, code_challenge_method=None)
check("authorize without a PKCE challenge is refused (no code issued)", last[3].get("code") is None and (last[0] == 400 or "error" in last[3]), last[:1] + (last[2],))
_, _, _, last = get_code(*ALICE[:2], ch, "s5", jar=jar, code_challenge_method="plain")
check("PKCE method 'plain' is refused", last[3].get("code") is None, last[2])
s, h, _ = curl(authorize_url(ch, "s6", redirect_uri="http://evil.test/callback"), jar=jar)
check("unregistered redirect_uri is refused and NOT redirected to", "evil.test" not in h.get("location", "") and s in (400, 302), (s, h.get("location")))
_, _, _, last = get_code(*ALICE[:2], ch, "s7", jar=jar, scope="openid admin:everything")
check("unknown scope is refused", last[3].get("code") is None, last[2])

# ======================= logout, login safety =======================
s, h, _ = curl(BANK + "/connect/logout", jar=jar)
s, h, _ = curl(authorize_url(*[pkce()[1], "s8"]), jar=jar)
check("after logout the bank session is gone (authorize asks for login again)", s == 302 and "/login" in h.get("location", ""), (s, h.get("location")))
jar2 = new_jar()
s, h, _ = login(jar2, ALICE[0], ALICE[1], "//evil.test/x")
check("login ignores an off-site returnUrl (open-redirect blocked)", h.get("location", "").endswith("/account") or h.get("location") == "/account", h.get("location"))
s, h, _ = login(jar2, ALICE[0], "wrong-password-1", "/connect/authorize?x=1")
check("wrong password goes back to login, keeping the local returnUrl", "error=" in h.get("location", "") and "returnUrl" in h.get("location", ""), h.get("location"))

# ======================= a brand-new bank customer =======================
email = f"oauth{secrets.randbelow(10**6)}@bank.test"
jar3 = new_jar()
s, h, body = curl(BANK + "/register", jar=jar3)
m = re.search(r'name="(__RequestVerificationToken)" value="([^"]+)"', body)
curl(BANK + "/register", jar=jar3, form={m.group(1): html.unescape(m.group(2)), "email": email, "password": "longenough1"})
v4, ch4 = pkce(); c4, _, _, _ = get_code(email, "longenough1", ch4, "s9", jar=jar3)
s, t4 = redeem(c4, v4)
_, cl4 = jwt_parts(t4["access_token"]); new_sub = cl4["sub"]
c, d = mcp(t4["access_token"])
check("a new bank customer's token works at the platform", c == 200 and tool_payload(d) and tool_payload(d)["partner"] == "partner-demo-bank", c)
for suffix in ("", "-wal", "-shm"):
    subprocess.run(["docker.exe", "cp", f"mcptest-platform-1:/data/platform.db{suffix}", WIN_TMP + "\\oauth-test.db" + suffix], capture_output=True)
wsl = subprocess.check_output(["wslpath", "-u", WIN_TMP + "\\oauth-test.db"]).decode().strip()
db = sqlite3.connect(wsl)
n = db.execute("select count(*) from MemberProfiles where Issuer=? and Subject=?", (ISSUER, new_sub)).fetchone()[0]
a = db.execute("select count(*) from MemberProfiles where Issuer=? and Subject=?", (ISSUER, ALICE[2])).fetchone()[0]
db.close()
for suffix in ("", "-wal", "-shm"):
    if os.path.exists(wsl + suffix): os.remove(wsl + suffix)
check("platform made an empty profile for the new customer, keyed by (bank issuer, sub); Alice is preloaded", n == 1 and a == 1, (n, a))

# ======================= consistency and logs =======================
s, _, body = curl(BANK + "/.well-known/openid-configuration")
disc = json.loads(body)
check("discovery: issuer matches the tokens' iss; PKCE is S256 only", disc["issuer"] == ISSUER == claims["iss"] and disc["code_challenge_methods_supported"] == ["S256"], disc.get("issuer"))
logs = "".join(subprocess.run(["docker.exe", "logs", n_], capture_output=True).stdout.decode(errors="replace") + subprocess.run(["docker.exe", "logs", n_], capture_output=True).stderr.decode(errors="replace") for n_ in ("mcptest-bank-1", "mcptest-platform-1"))
for label, secret in [("a JWT (eyJ...)", "eyJ"), ("the PKCE verifier", v), ("an authorization code", code), ("a refresh token", rt[:24]), ("an access token's signature", at.split(".")[2][:24])]:
    where = [n_ for n_ in ("bank", "platform") if secret in "".join(subprocess.run(["docker.exe", "logs", "mcptest-" + n_ + "-1"], capture_output=True).stdout.decode(errors="replace") + subprocess.run(["docker.exe", "logs", "mcptest-" + n_ + "-1"], capture_output=True).stderr.decode(errors="replace"))]
    check(f"logs never contain {label}", not where, f"found in: {where}")
for j in (jar, jar2, jar3): drop(j)

# ======================= optional: what happens when the bank is down? (stops the bank container briefly) =======================
if "--resilience" in sys.argv:
    import time
    def up(url, tries=40):
        for _ in range(tries):
            if subprocess.run(["curl.exe", "-s", "-m", "3", url + "/health"], capture_output=True).stdout.decode() == '{"status":"ok"}': return True
            time.sleep(1)
        return False
    vz, chz = pkce(); cz, _, jz, _ = get_code(*ALICE[:2], chz, "sz"); _, tz = redeem(cz, vz); good = tz["access_token"]; drop(jz)
    check("[resilience] baseline: bank token accepted", mcp(good)[0] == 200)
    subprocess.run(["docker.exe", "stop", "mcptest-bank-1"], capture_output=True)
    try:
        check("[resilience] bank DOWN: platform keeps validating with its cached keys", mcp(good)[0] == 200)
        subprocess.run(["docker.exe", "restart", "mcptest-platform-1"], capture_output=True); up(PLATFORM)
        check("[resilience] bank DOWN + platform restarted (no cached keys): fails CLOSED (401), never open", mcp(good)[0] == 401)
        check("[resilience] platform /health stays up while the bank is down", up(PLATFORM, 3))
    finally:
        subprocess.run(["docker.exe", "start", "mcptest-bank-1"], capture_output=True)
        up(BANK)
    ok = False
    for _ in range(20):
        if mcp(good)[0] == 200: ok = True; break
        time.sleep(1)
    check("[resilience] bank back: platform recovers by itself (no restart needed)", ok)
sys.exit(1 if fails else 0)
