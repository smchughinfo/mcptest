#!/usr/bin/env python3
"""Data-contract tests across services: the platform's canonical vocabulary and partner translations must cover
everything the catalog and every partner's config actually use. Reads a WAL-aware copy of platform.db and the
partner-config API. Exit 1 on any FAIL."""
import json
from lib import check, curl, database, finish

db = database("mcptest-platform-1", "/data/platform.db")
terms = dict(db.execute("select Term, Kind from Terms"))
comps = [r[0] for r in db.execute("select distinct ComponentType from OfferComponents")]
tags = [r[0] for r in db.execute("select distinct Tag from OfferTags")]
maps = {}
for pid, pt, ct in db.execute("select PartnerId, PartnerTerm, CanonicalTerm from PartnerTermMaps"): maps.setdefault(pid, {})[pt] = ct
dups = db.execute("select count(*) from (select PartnerId, PartnerTerm from PartnerTermMaps group by 1, 2 having count(*) > 1)").fetchone()[0]
fk = db.execute("pragma foreign_key_check").fetchall()
db.close()
def partner(pid):
    return json.loads(curl("-m", "10", f"http://localhost:5100/partners/{pid}"))

check("vocabulary: 5 component words + 4 tag words + 3 tier words + 11 event kinds", sorted(terms.values()) == sorted(["component"] * 5 + ["tag"] * 4 + ["tier"] * 3 + ["event"] * 11), terms)
check("every component type used by an offer is a vocabulary word of kind 'component'", all(terms.get(c) == "component" for c in comps), {c: terms.get(c) for c in comps})
check("every tag used by an offer is a vocabulary word of kind 'tag'", all(terms.get(t) == "tag" for t in tags), {t: terms.get(t) for t in tags})
check("every translation points at a real vocabulary word; no duplicate partner words; foreign keys hold",
      all(ct in terms for m in maps.values() for ct in m.values()) and dups == 0 and not fk, (dups, fk))

# the precondition for failing closed later: nothing a partner bans is untranslatable
for pid in ("partner-demo-bank", "partner-test", "partner-club"):
    words = partner(pid)["excludedCategories"]
    missing = [w for w in words if w not in maps.get(pid, {})]
    check(f"{pid}: every banned word ({words}) has a translation", not missing, missing)
check("partner-club's own words translate: 'cruises' -> cruise (component), 'all inclusive' -> all-inclusive (tag)",
      maps["partner-club"]["cruises"] == "cruise" and terms["cruise"] == "component" and maps["partner-club"]["all inclusive"] == "all-inclusive" and terms["all-inclusive"] == "tag", maps.get("partner-club"))
check("translations are per partner: the bank's word list has no 'cruises' or 'all inclusive'", "cruises" not in maps["partner-demo-bank"] and "all inclusive" not in maps["partner-demo-bank"], maps["partner-demo-bank"])
finish()
