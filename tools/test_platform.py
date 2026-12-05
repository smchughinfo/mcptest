#!/usr/bin/env python3
"""No-AI test client for the platform API. Mints dev tokens inside the container, calls /mcp with curl.exe
(Docker's published ports aren't reachable from WSL), and checks auth + tool behavior. Exit 1 on any FAIL."""
import base64, json, subprocess, sys, uuid, sqlite3, os

BASE = sys.argv[1] if len(sys.argv) > 1 else "http://localhost:5090"
CONTAINER = "mcptest-platform-1"
fails = 0

def mint(**kv):
    args = [f"{k}={v}" for k, v in kv.items()]
    return subprocess.check_output(["docker.exe", "exec", CONTAINER, "dotnet", "Platform.dll", "mint-token", *args]).decode().strip()

def post(body, token=None):
    cmd = ["curl.exe", "-s", "-m", "15", "-w", "\n%{http_code}", "-X", "POST", BASE + "/mcp", "-H", "Content-Type: application/json",
           "-H", "Accept: application/json, text/event-stream", "--data-binary", "@-"]
    if token is not None: cmd += ["-H", f"Authorization: Bearer {token}"]
    out = subprocess.run(cmd, input=json.dumps(body).encode(), capture_output=True).stdout.decode()
    text, _, code = out.rpartition("\n")
    data = None
    for line in text.splitlines():
        if line.startswith("data:"): data = json.loads(line[5:])
    return int(code), data

def rpc(method, params=None, token=None, id=1):
    body = {"jsonrpc": "2.0", "id": id, "method": method}
    if params is not None: body["params"] = params
    return post(body, token)

def call(args, token):
    code, data = rpc("tools/call", {"name": "get_recommendations", "arguments": args}, token)
    if code != 200 or not data or "result" not in data: return code, None, data
    res = data["result"]
    payload = None if res.get("isError") else json.loads(res["content"][0]["text"])
    return code, payload, res

def check(name, ok, detail=""):
    global fails
    print(("PASS " if ok else "FAIL ") + name + ("" if ok else f"  ({detail})"))
    fails += 0 if ok else 1

good = mint()

# ---- health + auth gate ----
health = subprocess.run(["curl.exe", "-s", "-m", "10", BASE + "/health"], capture_output=True).stdout.decode()
check("health", health == '{"status":"ok"}', health)
check("no token -> 401", rpc("tools/list")[0] == 401)
check("garbage token -> 401", rpc("tools/list", token="not.a.jwt")[0] == 401)
check("expired token -> 401", rpc("tools/list", token=mint(minutes=-10))[0] == 401)
check("wrong audience -> 401", rpc("tools/list", token=mint(aud="some-other-api"))[0] == 401)
check("untrusted issuer -> 401", rpc("tools/list", token=mint(iss="https://evil.test"))[0] == 401)
h, p, s = good.split(".")
claims = json.loads(base64.urlsafe_b64decode(p + "=="))
claims["sub"] = "99999999-9999-9999-9999-999999999999"
forged = ".".join([h, base64.urlsafe_b64encode(json.dumps(claims).encode()).decode().rstrip("="), s])
check("tampered payload (bad signature) -> 401", rpc("tools/list", token=forged)[0] == 401)
none_hdr = base64.urlsafe_b64encode(b'{"alg":"none","typ":"JWT"}').decode().rstrip("=")
check("alg=none token -> 401", rpc("tools/list", token=f"{none_hdr}.{p}.")[0] == 401)
check("wrong scope -> 403", rpc("tools/list", token=mint(scope="something:else"))[0] == 403)

# ---- the tool surface ----
code, data = rpc("tools/list", token=good)
tools = data["result"]["tools"] if data else []
check("exactly one tool: get_recommendations", [t["name"] for t in tools] == ["get_recommendations"], str([t["name"] for t in tools]))
props = {k.lower() for t in tools for k in t["inputSchema"].get("properties", {})}
check("no memberId/bankId/partner arguments", not ({"memberid", "bankid", "partnerid", "partner", "member", "bank"} & props), str(props))

# ---- behavior ----
c, r, _ = call({}, good)
check("no args -> the whole catalog (14), partner from issuer, personalized (Dana is a known member)", c == 200 and r and len(r["recommendations"]) == 14 and r["partner"] == "partner-dev" and r["personalized"] is True, str(r))
def err(raw):
    try: return json.loads(raw["content"][0]["text"])["error"]
    except Exception: return None
ids = lambda r: {x["id"] for x in r["recommendations"]} if r else set()
c, r, _ = call({"locations": ["alaska"]}, good)
check("a place narrows (case-insensitive): Alaska -> its two cruises", ids(r) == {"cr-001", "cr-002"}, str(r))
c, r, _ = call({"locations": ["Europe"]}, good)
check("a region means everything inside it, multi-stop cruises included", ids(r) == {"cr-005", "cr-006", "cr-007", "cr-008", "rs-003", "sk-001", "ct-001"}, sorted(ids(r)))
c, r, _ = call({"locations": ["Santorini"]}, good)
check("an offer matches a town through any one of its stops (three offers stop at Santorini)", ids(r) == {"cr-005", "cr-008", "rs-003"}, sorted(ids(r)))
c, r, _ = call({"maxPricePerPerson": 900}, good)
check("max price narrows", r and r["recommendations"] and all(x["pricePerPerson"] <= 900 for x in r["recommendations"]), str(r))
c, r, _ = call({"locations": ["Caribbean"], "maxPricePerPerson": 800}, good)
check("two preferences intersect", ids(r) == {"cr-004"}, str(r))
c, r, _ = call({"avoid": ["cruise"]}, good)
check("avoid: out if the offer contains it (the member's own ban)", ids(r) == {"rs-001", "sk-001", "ct-001", "pk-002"}, sorted(ids(r)))
c, r, _ = call({"avoid": ["flight"]}, good)
check("avoid flight removes every offer that includes a flight (5 of 14)", len(ids(r)) == 9 and ids(r).isdisjoint({"pk-001", "rs-001", "sk-001", "ct-001", "pk-002"}), sorted(ids(r)))
c, r, _ = call({"include": ["hotel", "activity"]}, good)
check("include: must contain ALL of them", ids(r) == {"sk-001"}, sorted(ids(r)))
c, r, _ = call({"include": ["all-inclusive"]}, good)
check("a tag works like a component", ids(r) == {"rs-001"}, sorted(ids(r)))

# ---- a mistake TEACHES (the model can retry), it does not vanish into an empty list ----
c, r, raw = call({"locations": ["Nowhere"]}, good); e = err(raw)
check("unknown location -> an error with a stable code listing the regions that would work", raw.get("isError") is True and e and e["code"] == "UNKNOWN_LOCATION" and "Alaska, Asia, Caribbean, Europe, Mexico, USA" in e["message"], e)
c, r, raw = call({"locations": ["Santorini island"]}, good); e = err(raw)
check("a near miss gets a 'did you mean'", e and "Did you mean: Santorini?" in e["message"], e)
c, r, raw = call({"include": ["beach"]}, good); e = err(raw)
check("unknown filter value -> an error that lists every valid value with its meaning", e and e["code"] == "UNKNOWN_FILTER_VALUE" and "cruise (a sea or river voyage)" in e["message"] and "hotel (accommodation)" in e["message"], e)
check("...and the teaching error carries no recommendations", json.loads(raw["content"][0]["text"])["recommendations"] == [])
desc = tools[0]["description"] + " " + " ".join(p.get("description", "") for p in tools[0]["inputSchema"]["properties"].values())
check("the tool description shows the model the vocabulary (terms and regions)", "cruise (a sea or river voyage)" in desc and "Alaska, Asia, Caribbean, Europe, Mexico, USA" in desc, desc[:200])
check("the arguments are exactly include, avoid, locations, maxPricePerPerson", props == {"include", "avoid", "locations", "maxpriceperperson"}, props)

# ---- untrusted input ----
for name, args in [("11 include values", {"include": ["hotel"] * 11}), ("a value with markup", {"avoid": ["<script>"]}),
                   ("an overlong location", {"locations": ["x" * 41]}), ("negative price", {"maxPricePerPerson": -5}), ("price too large", {"maxPricePerPerson": 10**7})]:
    c, r, raw = call(args, good)
    check(f"rejects {name}", r is None and raw is not None and raw.get("isError") is True, str(raw)[:120])
c, r, raw = call({"memberId": "someone-else", "bankId": "other-bank"}, good)
check("extra memberId/bankId arguments can't change identity", (r is None) or r["partner"] == "partner-dev", str(r))

# ---- identity comes from the token only ----
new_sub = str(uuid.uuid4())
c, r, _ = call({}, mint(sub=new_sub))
check("new valid member can call", c == 200 and r is not None, str(r))
win_tmp = subprocess.check_output(["cmd.exe", "/c", "echo %TEMP%"], cwd="/mnt/c").decode().strip()
for suffix in ("", "-wal", "-shm"):    # WAL mode: recent writes live in the -wal file
    subprocess.run(["docker.exe", "cp", f"{CONTAINER}:/data/platform.db{suffix}", win_tmp + "\\platform-test.db" + suffix], capture_output=True)
wsl = subprocess.check_output(["wslpath", "-u", win_tmp + "\\platform-test.db"]).decode().strip()
db = sqlite3.connect(wsl)
n = db.execute("select count(*) from MemberProfiles where Subject=?", (new_sub,)).fetchone()[0]
alice = db.execute("select count(*) from MemberProfiles where Issuer='https://dev-issuer.test' and Subject='11111111-1111-1111-1111-111111111111'").fetchone()[0]   # also preloaded under the bank issuer (see test_oauth.py)
db.close()
for suffix in ("", "-wal", "-shm"):
    if os.path.exists(wsl + suffix): os.remove(wsl + suffix)
check("new member got an empty profile; Alice is preloaded (dev issuer)", n == 1 and alice == 1, f"new={n} alice={alice}")

# ---- the developer trace: yours only, handed out once, and never part of the tool's reply ----
def take(token=None):
    cmd = ["curl.exe", "-s", "-m", "15", "-w", "\n%{http_code}", "-X", "POST", BASE + "/trace/take"]
    if token is not None: cmd += ["-H", f"Authorization: Bearer {token}"]
    text, _, code = subprocess.run(cmd, capture_output=True).stdout.decode().rpartition("\n")
    return int(code), (json.loads(text) if code == "200" else None)

check("trace: no token -> 401", take()[0] == 401)
check("trace: wrong scope -> 403", take(mint(scope="something:else"))[0] == 403)
mine, other = mint(sub=str(uuid.uuid4())), mint(sub=str(uuid.uuid4()))
_, reply, _ = call({"maxPricePerPerson": 1500}, mine)
check("trace: another member sees nothing of it", take(other) == (200, []))
code, traces = take(mine)
steps = [s["name"] for s in traces[0]["pipeline"]["steps"]] if traces else []
check("trace: my call is there with its steps", code == 200 and len(traces) == 1 and "partner-bans" in steps and "max-price" in steps and traces[0]["pipeline"]["shown"] == [r["id"] for r in reply["recommendations"]], (code, traces))
check("trace: handed out only once", take(mine) == (200, []))
check("trace: not in the tool's reply", set(reply) == {"partner", "personalized", "recommendations"}, list(reply))

# ---- logs ----
logs = subprocess.run(["docker.exe", "logs", CONTAINER], capture_output=True).stdout.decode() + subprocess.run(["docker.exe", "logs", CONTAINER], capture_output=True).stderr.decode()
check("no tokens in logs", "eyJ" not in logs and good[-20:] not in logs)
check("logs show partner + member ref, not the raw subject", "partner=partner-dev" in logs and "11111111-1111" not in logs.split("get_recommendations")[-1])
sys.exit(1 if fails else 0)
