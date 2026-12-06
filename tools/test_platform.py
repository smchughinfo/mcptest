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

# ---- fixture events: three tools need data the real weekly job would write. Today-relative dates, written into the container's events folder, then a restart (events load at start) ----
import datetime, tempfile, time
def load_fixture_events():
    today = datetime.date.today(); d = lambda n: (today + datetime.timedelta(days=n)).isoformat()
    def item(title, kind, start, end, detail, venue="Fixture Hall"):
        return {"title": title, "kind": kind, "startDate": d(start), "endDate": d(end), "schedule": "19:30", "venue": venue, "detail": detail, "sourceUrl": "https://example.org/" + title.replace(" ", "-"), "confidence": "high"}
    files = {"lisbon-w1.json": {"place": "Lisbon", "weekStart": d(0), "weekEnd": d(7), "focus": None, "model": "fixture", "retrievedAt": datetime.datetime.utcnow().isoformat() + "Z", "coverageNotes": "fixture", "events": [
                item("Hannah Montana Tribute", "concert", 2, 2, "Songs from Bangerz and Hannah Montana, and Miley Cyrus hits."),
                item("Lisbon Tech Expo", "convention", 3, 5, "A trade show for software companies."),
                item("Christmas Market", "market", -5, 20, "Daily market with food stalls.")]},
             "zermatt-w1.json": {"place": "Zermatt", "weekStart": d(0), "weekEnd": d(7), "focus": None, "model": "fixture", "retrievedAt": datetime.datetime.utcnow().isoformat() + "Z", "coverageNotes": "fixture", "events": [
                item("Matterhorn Ski Opening", "sports", 1, 3, "Opening weekend with races.")]}}
    tmp = tempfile.mkdtemp(dir="/mnt/c/Users/Public"); subprocess.run(["docker.exe", "exec", CONTAINER, "sh", "-c", "mkdir -p /data/events && rm -f /data/events/*.json"], capture_output=True)
    for name, doc in files.items():
        path = os.path.join(tmp, name); open(path, "w").write(json.dumps(doc))
        subprocess.run(["docker.exe", "cp", subprocess.check_output(["wslpath", "-w", path]).decode().strip(), f"{CONTAINER}:/data/events/{name}"], capture_output=True)
        os.remove(path)
    os.rmdir(tmp)
    subprocess.run(["docker.exe", "restart", CONTAINER], capture_output=True)
    for _ in range(40):
        if subprocess.run(["curl.exe", "-s", "-m", "3", BASE + "/health"], capture_output=True).stdout.decode() == '{"status":"ok"}': return
        time.sleep(1)
load_fixture_events()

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
check("exactly three tools: get_recommendations, search_local_events, get_climate", sorted(t["name"] for t in tools) == ["get_climate", "get_recommendations", "search_local_events"], str([t["name"] for t in tools]))
all_props = {k.lower() for t in tools for k in t["inputSchema"].get("properties", {})}
check("no tool has memberId/bankId/partner arguments", not ({"memberid", "bankid", "partnerid", "partner", "member", "bank"} & all_props), str(all_props))
recs = next(t for t in tools if t["name"] == "get_recommendations")
props = {k.lower() for k in recs["inputSchema"].get("properties", {})}
check("every tool is read-only", all(t.get("annotations", {}).get("readOnlyHint") is True for t in tools), [t.get("annotations") for t in tools])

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
desc = recs["description"] + " " + " ".join(p.get("description", "") for p in recs["inputSchema"]["properties"].values())
check("the tool description shows the model the vocabulary (terms and regions)", "cruise (a sea or river voyage)" in desc and "Alaska, Asia, Caribbean, Europe, Mexico, USA" in desc, desc[:200])
check("the arguments are exactly include, avoid, locations, maxPricePerPerson", props == {"include", "avoid", "locations", "maxpriceperperson"}, props)

# ---- the two local-knowledge tools (events from the fixture files above; climate from the committed numbers) ----
def tool(name, args, token=good):
    code, data = rpc("tools/call", {"name": name, "arguments": args}, token)
    if code != 200 or not data or "result" not in data: return code, None, data
    res = data["result"]; return code, json.loads(res["content"][0]["text"]), res
today = datetime.date.today()
c, r, raw = tool("search_local_events", {})
check("events: no arguments -> everything running, with coverage and the not-exhaustive note", c == 200 and r["matched"] == 4 and r["coverage"]["searchedPlaces"] == ["Lisbon", "Zermatt"] and "not exhaustive" in r["coverage"]["note"] and r["coverage"]["refreshedAt"], str(r)[:300])
c, r, raw = tool("search_local_events", {"keywords": ["miley cyrus", "bangerz"], "places": ["Europe"]})
check("events: keywords are any-of and a region expands to its towns", [e["title"] for e in r["events"]] == ["Hannah Montana Tribute"], str(r)[:300])
c, r, raw = tool("search_local_events", {"kinds": ["convention"], "places": ["Lisbon"]})
check("events: kinds narrow", [e["title"] for e in r["events"]] == ["Lisbon Tech Expo"], str(r)[:300])
c, r, raw = tool("search_local_events", {"kinds": ["expo"]})
check("events: an unknown kind teaches the valid ones", raw["isError"] and "convention (trade shows, expos" in json.loads(raw["content"][0]["text"])["error"]["message"], str(raw)[:300])
c, r, raw = tool("search_local_events", {"places": ["Lisbonn"]})
check("events: an unknown place teaches (did you mean, towns with data)", raw["isError"] and "Did you mean: Lisbon" in json.loads(raw["content"][0]["text"])["error"]["message"], str(raw)[:300])
c, r, raw = tool("search_local_events", {"from": "next tuesday"})
check("events: a bad date teaches the format", raw["isError"] and "YYYY-MM-DD" in json.loads(raw["content"][0]["text"])["error"]["message"], str(raw)[:300])
c, r, raw = tool("search_local_events", {"keywords": ["\" OR 1=1 --", "title:*"]})
check("events: search syntax typed as a keyword is only words", c == 200 and not raw.get("isError"), str(raw)[:300])
ev = next(t for t in tools if t["name"] == "search_local_events")
evdesc = ev["description"] + " " + " ".join(p.get("description", "") for p in ev["inputSchema"]["properties"].values())
check("events: the description shows the kinds and the towns with data, and says it is not exhaustive", "convention (trade shows, expos" in evdesc and "Lisbon, Zermatt" in evdesc and "NOT exhaustive" in evdesc and "{" not in evdesc, evdesc[:300])
c, r, raw = tool("get_climate", {})
check("climate: a missing month teaches", raw["isError"] and json.loads(raw["content"][0]["text"])["error"]["code"] == "MONTH_REQUIRED", str(raw)[:300])
c, r, raw = tool("get_climate", {"month": 12, "places": ["Zermatt", "Miami"]})
rows = {p["place"]: p for p in r["places"]} if r else {}
check("climate: numbers for named places (Zermatt's December high is below 5, Miami's above 20)", rows.get("Zermatt", {}).get("avgHighC", 99) < 5 and rows.get("Miami", {}).get("avgHighC", 0) > 20 and "Open-Meteo" in r["source"], str(r)[:300])
c, r, raw = tool("get_climate", {"month": 12, "avgHighMaxC": 5})
check("climate: numeric limits find places (December highs of at most 5)", r and {p["place"] for p in r["places"]} >= {"Zermatt"} and "Miami" not in {p["place"] for p in r["places"]}, str(r)[:300])
cl = next(t for t in tools if t["name"] == "get_climate")
check("climate: the description says the month is required and no weather labels appear in arguments", "REQUIRED" in cl["description"] and not any(w in " ".join(cl["inputSchema"]["properties"]).lower() for w in ("cold", "warm", "hot")), cl["description"][:200])
c, r, raw = tool("search_local_events", {}, mint(scope="something:else"))
check("the new tools need the same scope (wrong scope -> 403)", c == 403, c)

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
check("logs: the new tools log words and counts, not the model's keywords or the event text", "events " in logs and "keywords=2" in logs and "Bangerz" not in logs and "miley" not in logs.lower() and "Hannah Montana Tribute" not in logs and "climate " in logs and "month=12" in logs)
check("logs show partner + member ref, not the raw subject", "partner=partner-dev" in logs and "11111111-1111" not in logs.split("get_recommendations")[-1])
sys.exit(1 if fails else 0)
