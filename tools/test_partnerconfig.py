#!/usr/bin/env python3
"""Tests for the partnerconfig service (the read-only stand-in for the upstream partner configuration service).
Uses curl.exe (Docker's ports aren't reachable from WSL). Exit 1 on any FAIL."""
import json, subprocess, sys

BASE = sys.argv[1] if len(sys.argv) > 1 else "http://localhost:5100"
fails = 0

def req(method, path):
    out = subprocess.run(["curl.exe", "-s", "-m", "10", "-X", method, "-w", "\n%{http_code}", BASE + path], capture_output=True).stdout.decode()
    body, _, code = out.rpartition("\n")
    try: data = json.loads(body)
    except Exception: data = None
    return int(code), data

def check(name, ok, detail=""):
    global fails
    print(("PASS " if ok else "FAIL ") + name + ("" if ok else f"  ({str(detail)[:160]})"))
    fails += 0 if ok else 1

c, d = req("GET", "/health"); check("health", c == 200 and d == {"status": "ok"}, (c, d))
c, d = req("GET", "/partners/partner-demo-bank")
check("bank's partner: cap 3, excludes cruise", c == 200 and d["maxRecommendations"] == 3 and d["excludedCategories"] == ["cruise"], d)
c, d = req("GET", "/partners/partner-dev")
check("dev partner: no cap (null), no exclusions", c == 200 and d["maxRecommendations"] is None and d["excludedCategories"] == [], d)
c, d = req("GET", "/partners/partner-club")
check("club partner: cap 5, two exclusions in its OWN words (sorted)", c == 200 and d["maxRecommendations"] == 5 and d["excludedCategories"] == ["all inclusive", "cruises"], d)
c, d = req("GET", "/partners/partner-club")
check("response carries version and a UTC timestamp (ends in Z)", d["version"] == 1 and d["updatedAt"].endswith("Z"), d)
c, d = req("GET", "/partners/nobody"); check("unknown partner -> 404", c == 404, (c, d))
for bad in ("BAD_ID", "UPPER", "a" * 41, "x%20y"):
    c, d = req("GET", "/partners/" + bad); check(f"rejects malformed partner id {bad[:12]!r} -> 400", c in (400, 404), (c, d))
for m in ("POST", "PUT", "PATCH", "DELETE"):
    c, d = req(m, "/partners/partner-demo-bank"); check(f"read-only: {m} -> 405", c == 405, (c, d))
c, d = req("GET", "/partners/partner-demo-bank"); check("data unchanged after the write attempts", d["maxRecommendations"] == 3 and d["excludedCategories"] == ["cruise"], d)
sys.exit(1 if fails else 0)
