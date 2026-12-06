#!/usr/bin/env python3
"""Live tests for partner-config intake in the running platform: normal path, and fail-closed when the partner-config
service is DOWN (briefly stops its container), including immediate recovery (no cache). Exit 1 on any FAIL."""
import sys
from lib import check, docker, finish, logs, mint as _mint, tool, up

PLATFORM, CONFIG = "http://localhost:5090", "http://localhost:5100"

def mint(**kv): return _mint("mcptest-platform-1", **kv)
def call(token, args=None):
    code, payload, is_error = tool(PLATFORM, token, "get_recommendations", args)
    return code, is_error, payload

tok = mint()
c, err, p = call(tok)
check("normal: partner rules load and recommendations come back", c == 200 and not err and p and len(p["recommendations"]) == 14, (c, err, p))

docker("stop", "mcptest-partnerconfig-1")
try:
    c, err, p = call(tok)
    check("config service DOWN: the tool fails closed (isError, no recommendations)", c == 200 and err is True and p and p["recommendations"] == [], (c, err, p))
    check("...with the stable code PARTNER_RULES_UNAVAILABLE", p and p["error"]["code"] == "PARTNER_RULES_UNAVAILABLE", p)
    check("...and a plain message that leaks no internals (no host, port or exception text)",
          p and not any(w in p["error"]["message"].lower() for w in ("partnerconfig", "8080", "connect", "exception", "refused")), p)
finally:
    docker("start", "mcptest-partnerconfig-1")
    up(CONFIG)

c, err, p = call(tok)
check("config service back: recovers on the very next request (nothing cached)", c == 200 and not err and p and len(p["recommendations"]) == 14, (c, err, p))

text = logs("mcptest-platform-1")
check("platform log has the refusal (code + partner) for on-call", "code=PARTNER_RULES_UNAVAILABLE" in text and "partner=partner-test" in text)
check("platform log has the loaded-rules line with the config version", "partner rules loaded partner=partner-test version=1" in text)
check("no tokens in the platform log", "eyJ" not in text and tok[-20:] not in text)

# ======================= member data =======================
ALICE = "11111111-1111-1111-1111-111111111111"
MEMBERDATA = "http://localhost:5110"
c, err, p = call(mint(sub=ALICE))
check("WRONG PARTNER: a test-issuer token for Alice (a member of the BANK's partner) is refused", c == 200 and err is True and p and p["error"]["code"] == "MEMBER_PARTNER_MISMATCH" and p["recommendations"] == [], (c, err, p))
check("...and the public message names neither partner", p and "partner-" not in p["error"]["message"], p)
c, err, p = call(mint(sub="aaaaaaaa-0000-0000-0000-000000000001"))
check("an unknown member is treated as new: still gets recommendations, marked not personalized", c == 200 and not err and p and p["personalized"] is False and len(p["recommendations"]) == 14, (c, err, p))
dana = mint()   # Dana: a known member of the test partner
c, err, p = call(dana); check("a known member is personalized", c == 200 and not err and p["personalized"] is True, (c, err, p))
docker("stop", "mcptest-memberdata-1")
try:
    c, err, p = call(dana)
    check("member service DOWN: the member still gets recommendations (fail soft), just not personalized", c == 200 and not err and p and p["personalized"] is False and len(p["recommendations"]) == 14, (c, err, p))
finally:
    docker("start", "mcptest-memberdata-1")
    up(MEMBERDATA)
c, err, p = call(dana); check("member service back: personalized again on the very next request", c == 200 and not err and p["personalized"] is True, (c, err, p))
text = logs("mcptest-platform-1")
check("log: the wrong-partner refusal is recorded with both partners, for on-call", "member REFUSED partner=partner-test" in text and "partner-demo-bank" in text)
check("log: member-service-down is recorded as a reason, not an error", "member data not used partner=partner-test reason=" in text)
check("log: no travel history in the platform log (no destinations from member bookings)", not any(w in line for line in text.splitlines() if not (" xray " in line and " asked include=" in line) for w in ("Norway", "Switzerland", "Bahamas", "Greece")))   # "asked" lines are the caller's own filter words, not history
finish()
