#!/usr/bin/env python3
"""Tests for the member-data service (the read-only stand-in for the upstream member service).
Uses curl.exe (Docker's ports aren't reachable from WSL). Exit 1 on any FAIL."""
import json, re, subprocess, sys

BASE = sys.argv[1] if len(sys.argv) > 1 else "http://localhost:5110"
ALICE, BOB = "11111111-1111-1111-1111-111111111111", "22222222-2222-2222-2222-222222222222"
DANA, CARL = "dddddddd-dddd-dddd-dddd-dddddddddddd", "cccccccc-cccc-cccc-cccc-cccccccccccc"
TYPES = {"cruise", "city-break", "ski", "resort", "package"}
fails = 0

def req(method, path):
    out = subprocess.run(["curl.exe", "-s", "-m", "10", "-X", method, "-w", "\n%{http_code}", BASE + path], capture_output=True).stdout.decode()
    body, _, code = out.rpartition("\n")
    try: data = json.loads(body)
    except Exception: data = None
    return int(code), data

def check(name, ok, detail=""):
    global fails
    print(("PASS " if ok else "FAIL ") + name + ("" if ok else f"  ({str(detail)[:200]})"))
    fails += 0 if ok else 1

c, d = req("GET", "/health"); check("health", c == 200 and d == {"status": "ok"}, (c, d))

c, alice = req("GET", f"/members/{ALICE}")
check("Alice: belongs to the bank's partner, tier Gold", c == 200 and alice["partnerId"] == "partner-demo-bank" and alice["tier"] == "Gold" and alice["memberId"] == ALICE, alice)
starts = [b["startDate"] for b in alice["bookings"]]
check("Alice has 7 bookings stored but the API returns only the most recent 5", len(alice["bookings"]) == 5, len(alice["bookings"]))
check("...newest first", starts == sorted(starts, reverse=True) and alice["bookings"][0]["destination"] == "Alaska", starts)
check("...and the two oldest (Greece 2024, USA 2024) are not in it", {b["destination"] for b in alice["bookings"]}.isdisjoint({"Greece", "USA"}) and alice["bookings"][-1]["destination"] == "Bahamas", alice["bookings"][-1])
check("every booking has ISO dates, start not after end, and a known booking type",
      all(re.fullmatch(r"\d{4}-\d{2}-\d{2}", b["startDate"]) and re.fullmatch(r"\d{4}-\d{2}-\d{2}", b["endDate"]) and b["startDate"] <= b["endDate"] and b["bookingType"] in TYPES for b in alice["bookings"]), alice["bookings"])

c, bob = req("GET", f"/members/{BOB}")
check("Bob: bank partner, tier Silver, 3 bookings", c == 200 and bob["partnerId"] == "partner-demo-bank" and bob["tier"] == "Silver" and len(bob["bookings"]) == 3, bob)
check("Alice and Bob really are different people with different histories", {b["destination"] for b in alice["bookings"]} != {b["destination"] for b in bob["bookings"]})

c, dana = req("GET", f"/members/{DANA}")
check("Dana: dev partner, Platinum, exactly 5 bookings", c == 200 and dana["partnerId"] == "partner-dev" and dana["tier"] == "Platinum" and len(dana["bookings"]) == 5, dana)
c, carl = req("GET", f"/members/{CARL}")
check("Carl: club partner, tier in the club's OWN word ('Elite'), no bookings yet (an empty list, not an error)", c == 200 and carl["partnerId"] == "partner-club" and carl["tier"] == "Elite" and carl["bookings"] == [], carl)

c, d = req("GET", "/members/nobody"); check("unknown member -> 404", c == 404, (c, d))
for bad in ("a" * 65, "bad%20id", "x_y", "..%2Fetc"):
    c, d = req("GET", "/members/" + bad); check(f"rejects malformed id {bad[:12]!r}", c in (400, 404), (c, d))
for m in ("POST", "PUT", "PATCH", "DELETE"):
    c, d = req(m, f"/members/{ALICE}"); check(f"read-only: {m} -> 405", c == 405, (c, d))
c, again = req("GET", f"/members/{ALICE}"); check("data unchanged after the write attempts", again == alice, again)
sys.exit(1 if fails else 0)
