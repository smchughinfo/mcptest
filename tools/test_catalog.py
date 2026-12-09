#!/usr/bin/env python3
"""Data tests for the catalog in the platform DB: documents what the seeded offers are, especially the awkward ones.
Reads a copy of platform.db (WAL-aware) from the running container. Exit 1 on any FAIL."""
from lib import check, database, finish

db = database("mcptest-platform-1", "/data/platform.db")
offers = {r[0]: dict(name=r[1], dest=r[2], cat=r[3]) for r in db.execute("select Id, Name, Destination, Category from Offers")}
comps, tags = {}, {}
for oid, c in db.execute("select OfferId, ComponentType from OfferComponents"): comps.setdefault(oid, set()).add(c)
for oid, t in db.execute("select OfferId, Tag from OfferTags"): tags.setdefault(oid, set()).add(t)
fk = db.execute("pragma foreign_key_check").fetchall()
stops = {}
for oid, loc in db.execute("select OfferId, Location from OfferLocations"): stops.setdefault(oid, set()).add(loc)
places = dict(db.execute("select Name, Parent from Locations"))
db.close()
check("18 offers seeded", len(offers) == 18, len(offers))
check("every offer has at least one component", all(comps.get(o) for o in offers), [o for o in offers if not comps.get(o)])
check("no orphaned components or tags (foreign keys hold)", not fk and set(comps) <= set(offers) and set(tags) <= set(offers), fk)
plain = {o for o, v in offers.items() if v["cat"] == "cruise"}
check("the six original offers are plain, correctly labeled cruises", plain == {f"cr-00{i}" for i in range(1, 7)} and all("cruise" in comps[o] for o in plain), plain)
check("AWKWARD bundle: pk-001 is labeled 'package' but contains flight + hotel + cruise", offers["pk-001"]["cat"] == "package" and comps["pk-001"] == {"flight", "hotel", "cruise"}, comps["pk-001"])
check("AWKWARD variants: 'river-cruise' and 'cruises' labels both contain a cruise", offers["cr-007"]["cat"] == "river-cruise" and offers["cr-008"]["cat"] == "cruises" and "cruise" in comps["cr-007"] | comps["cr-008"], (offers["cr-007"], offers["cr-008"]))
check("AWKWARD mislabel: rs-003 is labeled 'resort' but includes a cruise", offers["rs-003"]["cat"] == "resort" and "cruise" in comps["rs-003"], comps["rs-003"])
controls = ["rs-001", "sk-001", "ct-001", "pk-002", "ct-002", "ct-003", "ct-004", "tr-001"]
check("controls (resort, ski, city break, fly-drive, four Canadian trips) contain no cruise", all("cruise" not in comps[o] for o in controls), {o: comps[o] for o in controls})
hidden = {o for o in offers if "cruise" in comps[o] and offers[o]["cat"] != "cruise"}
check("exactly four offers contain a cruise without the plain label 'cruise'", hidden == {"cr-007", "cr-008", "pk-001", "rs-003"}, hidden)
check("rs-001 carries the all-inclusive tag (and a kids-club tag)", tags.get("rs-001") == {"all-inclusive", "kids-club"}, tags)
check("location tree: 39 places, 7 top-level regions, every parent exists", len(places) == 39 and sum(1 for p in places.values() if p is None) == 7 and all(p is None or p in places for p in places.values()), (len(places)))
check("every offer stops somewhere, at real places", all(stops.get(o) and stops[o] <= set(places) for o in offers), [o for o in offers if not stops.get(o)])
check("a cruise has several stops (cr-001 Juneau + Ketchikan); a resort has one", stops["cr-001"] == {"Juneau", "Ketchikan"} and stops["rs-001"] == {"Riviera Maya"}, (stops["cr-001"], stops["rs-001"]))
check("Greece sits inside the Mediterranean inside Europe; Santorini inside Greece", places["Santorini"] == "Greece" and places["Greece"] == "Mediterranean" and places["Mediterranean"] == "Europe", (places["Santorini"], places["Greece"]))
finish()
