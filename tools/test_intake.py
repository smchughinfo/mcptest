#!/usr/bin/env python3
"""Live tests for partner-config intake in the running platform: normal path, and fail-closed when the partner-config
service is DOWN (briefly stops its container), including immediate recovery (no cache). Exit 1 on any FAIL."""
import json, subprocess, sys, time

PLATFORM, CONFIG = "http://localhost:5090", "http://localhost:5100"
fails = 0
def check(name, ok, detail=""):
    global fails
    print(("PASS " if ok else "FAIL ") + name + ("" if ok else f"  ({str(detail)[:240]})"))
    fails += 0 if ok else 1

def mint(**kv):
    return subprocess.check_output(["docker.exe", "exec", "mcptest-platform-1", "dotnet", "Platform.dll", "mint-token", *[f"{k}={v}" for k, v in kv.items()]]).decode().strip()

def call(token, args=None):
    body = {"jsonrpc": "2.0", "id": 1, "method": "tools/call", "params": {"name": "get_recommendations", "arguments": args or {}}}
    cmd = ["curl.exe", "-s", "-m", "20", "-w", "\n%{http_code}", "-X", "POST", PLATFORM + "/mcp", "-H", "Content-Type: application/json",
           "-H", "Accept: application/json, text/event-stream", "-H", f"Authorization: Bearer {token}", "--data-binary", "@-"]
    out = subprocess.run(cmd, input=json.dumps(body).encode(), capture_output=True).stdout.decode()
    text, _, code = out.rpartition("\n")
    data = next((json.loads(l[5:]) for l in text.splitlines() if l.startswith("data:")), None)
    res = (data or {}).get("result", {})
    payload = None
    try: payload = json.loads(res["content"][0]["text"])
    except Exception: pass
    return int(code), res.get("isError", False), payload

def up(url, tries=40):
    for _ in range(tries):
        if subprocess.run(["curl.exe", "-s", "-m", "3", url + "/health"], capture_output=True).stdout.decode() == '{"status":"ok"}': return True
        time.sleep(1)
    return False

tok = mint()
c, err, p = call(tok)
check("normal: partner rules load and recommendations come back", c == 200 and not err and p and len(p["recommendations"]) == 14, (c, err, p))

subprocess.run(["docker.exe", "stop", "mcptest-partnerconfig-1"], capture_output=True)
try:
    c, err, p = call(tok)
    check("config service DOWN: the tool fails closed (isError, no recommendations)", c == 200 and err is True and p and p["recommendations"] == [], (c, err, p))
    check("...with the stable code PARTNER_RULES_UNAVAILABLE", p and p["error"]["code"] == "PARTNER_RULES_UNAVAILABLE", p)
    check("...and a plain message that leaks no internals (no host, port or exception text)",
          p and not any(w in p["error"]["message"].lower() for w in ("partnerconfig", "8080", "connect", "exception", "refused")), p)
finally:
    subprocess.run(["docker.exe", "start", "mcptest-partnerconfig-1"], capture_output=True)
    up(CONFIG)

c, err, p = call(tok)
check("config service back: recovers on the very next request (nothing cached)", c == 200 and not err and p and len(p["recommendations"]) == 14, (c, err, p))

logs = subprocess.run(["docker.exe", "logs", "mcptest-platform-1"], capture_output=True)
text = logs.stdout.decode(errors="replace") + logs.stderr.decode(errors="replace")
check("platform log has the refusal (code + partner) for on-call", "code=PARTNER_RULES_UNAVAILABLE" in text and "partner=partner-dev" in text)
check("platform log has the loaded-rules line with the config version", "partner rules loaded partner=partner-dev version=1" in text)
check("no tokens in the platform log", "eyJ" not in text and tok[-20:] not in text)

# ======================= member data =======================
ALICE = "11111111-1111-1111-1111-111111111111"
MEMBERDATA = "http://localhost:5110"
c, err, p = call(mint(sub=ALICE))
check("WRONG PARTNER: a dev-issuer token for Alice (a member of the BANK's partner) is refused", c == 200 and err is True and p and p["error"]["code"] == "MEMBER_PARTNER_MISMATCH" and p["recommendations"] == [], (c, err, p))
check("...and the public message names neither partner", p and "partner-" not in p["error"]["message"], p)
c, err, p = call(mint(sub="aaaaaaaa-0000-0000-0000-000000000001"))
check("an unknown member is treated as new: still gets recommendations, marked not personalized", c == 200 and not err and p and p["personalized"] is False and len(p["recommendations"]) == 14, (c, err, p))
dana = mint()   # Dana: a known member of the dev partner
c, err, p = call(dana); check("a known member is personalized", c == 200 and not err and p["personalized"] is True, (c, err, p))
subprocess.run(["docker.exe", "stop", "mcptest-memberdata-1"], capture_output=True)
try:
    c, err, p = call(dana)
    check("member service DOWN: the member still gets recommendations (fail soft), just not personalized", c == 200 and not err and p and p["personalized"] is False and len(p["recommendations"]) == 14, (c, err, p))
finally:
    subprocess.run(["docker.exe", "start", "mcptest-memberdata-1"], capture_output=True)
    up(MEMBERDATA)
c, err, p = call(dana); check("member service back: personalized again on the very next request", c == 200 and not err and p["personalized"] is True, (c, err, p))
logs = subprocess.run(["docker.exe", "logs", "mcptest-platform-1"], capture_output=True)
text = logs.stdout.decode(errors="replace") + logs.stderr.decode(errors="replace")
check("log: the wrong-partner refusal is recorded with both partners, for on-call", "member REFUSED partner=partner-dev" in text and "partner-demo-bank" in text)
check("log: member-service-down is recorded as a reason, not an error", "member data not used partner=partner-dev reason=" in text)
check("log: no travel history in the platform log (no destinations from member bookings)", not any(w in line for line in text.splitlines() if not (" xray " in line and " asked include=" in line) for w in ("Norway", "Switzerland", "Bahamas", "Greece")))   # "asked" lines are the caller's own filter words, not history
sys.exit(1 if fails else 0)
