#!/usr/bin/env python3
"""Snapshot each service's live SQLite DB (inside its Docker container, local copy) into static/*.json for the
BankDB / PlatformDB tabs. DEFAULT-DENY: the output is published to a public site, so only columns on a
source's SHOW allowlist get values; anything else shows its name and type but never its data.
A source whose container isn't running is skipped and its previous snapshot is kept."""
import datetime, json, os, sys
from lib import database

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
STATIC = os.path.abspath(os.path.join(ROOT, "..", "static"))
SKIP_TABLES = {"sqlite_sequence"}
SKIP_PREFIXES = ("LocalEventsFts",)   # the full-text index and its internal tables: machinery, not data worth showing

SOURCES = {
    "bank": dict(container="mcptest-bank-1", db="/data/bank.db", out="mcptest-db.json",
        show={
            "AspNetUsers": ["Id", "UserName", "Email", "EmailConfirmed", "LockoutEnabled", "LockoutEnd", "AccessFailedCount", "TwoFactorEnabled"],
            "AspNetRoles": ["Id", "Name"],
            "AspNetUserRoles": ["UserId", "RoleId"],
            # OpenIddict: client + scope definitions and token LIFECYCLE metadata only. Never payloads, reference ids,
            # subjects, secrets or redirect details.
            "OpenIddictApplications": ["Id", "ClientId", "DisplayName", "ApplicationType", "ClientType", "ConsentType"],
            "OpenIddictScopes": ["Id", "Name", "DisplayName", "Resources"],
            "OpenIddictAuthorizations": ["Id", "Type", "Status", "Scopes", "CreationDate"],
            "OpenIddictTokens": ["Id", "Type", "Status", "CreationDate", "ExpirationDate", "RedemptionDate"],
        },
        mask={"AspNetUsers": ["PasswordHash"], "OpenIddictApplications": ["ClientSecret"]}),      # shown only as "present" / null, never the value
    "platform": dict(container="mcptest-platform-1", db="/data/platform.db", out="mcptest-platformdb.json",
        show={"MemberProfiles": ["Id", "Issuer", "Subject", "CreatedAt"],
              "Offers": ["Id", "Name", "Destination", "Category", "PricePerPerson", "Nights"],      # the catalog is demo data, safe to publish
              "OfferComponents": ["Id", "OfferId", "ComponentType"], "OfferTags": ["Id", "OfferId", "Tag"],
              "Terms": ["Term", "Kind", "Description"], "Locations": ["Name", "Parent", "Kind", "Latitude", "Longitude"],
              "LocationClimate": ["Id", "Location", "Month", "AvgHighC", "AvgLowC", "RainMm", "RainyDays"],   # numbers from the committed climate file
              "EventRuns": ["Id", "Location", "WeekStart", "WeekEnd", "Focus", "RetrievedAt", "Imported"],
              "LocalEvents": ["Id", "Location", "Kind", "Title", "StartDate", "EndDate", "Venue", "SourceUrl", "Confidence", "RetrievedAt"],   # public web listings; the long Detail text stays hidden
              "OfferLocations": ["Id", "OfferId", "Location"], "PartnerTermMaps": ["Id", "PartnerId", "PartnerTerm", "CanonicalTerm"]}, mask={}),   
    "memberdata": dict(container="mcptest-memberdata-1", db="/data/memberdata.db", out="mcptest-memberdatadb.json",
        show={"Members": ["MemberId", "PartnerId", "Tier"], "Bookings": ["Id", "MemberId", "Destination", "StartDate", "EndDate", "BookingType"]}, mask={}),   # fake demo people, safe to publish
    "partnerconfig": dict(container="mcptest-partnerconfig-1", db="/data/partnerconfig.db", out="mcptest-partnerconfigdb.json",
        show={"PartnerConfigs": ["PartnerId", "MaxRecommendations", "Version", "UpdatedAt"], "PartnerExclusions": ["Id", "PartnerId", "Category"]}, mask={}),   # demo rules, safe to publish
}

def snapshot(name, cfg):
    db = database(cfg["container"], cfg["db"])   # a private temp copy (write-ahead files included); we only ever SELECT from it
    try:
        tables = []
        for (t,) in db.execute("select name from sqlite_master where type='table' order by name"):
            if t in SKIP_TABLES or t.startswith(SKIP_PREFIXES): continue
            info = db.execute(f'pragma table_info("{t}")').fetchall()   # cid, name, type, notnull, dflt, pk
            show, mask = cfg["show"].get(t, []), cfg["mask"].get(t, [])
            cols = [{"name": c[1], "type": c[2] or "", "pk": bool(c[5]),
                     "mode": "shown" if c[1] in show else "masked" if c[1] in mask else "hidden"} for c in info]
            pick = [c["name"] for c in cols if c["mode"] != "hidden"]
            rows = []
            if pick:
                q = ", ".join(f'"{c}"' for c in pick)
                for r in db.execute(f'select {q} from "{t}" order by 1'):
                    rows.append([("\u2022\u2022\u2022\u2022 (hidden)" if v is not None else None) if c in mask else v for c, v in zip(pick, r)])
            tables.append({"name": t, "rowCount": db.execute(f'select count(*) from "{t}"').fetchone()[0], "columns": cols, "rows": rows})
    finally:
        db.close()
    out = os.path.join(STATIC, cfg["out"])
    with open(out, "w", encoding="utf-8") as f:
        json.dump({"generated": datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%d %H:%M UTC"), "tables": tables}, f, ensure_ascii=False, separators=(",", ":"))
    return len(tables), out

for name, cfg in SOURCES.items():
    try:
        n, out = snapshot(name, cfg); print(f"{name}: {n} tables -> {out}")
    except Exception as e:
        print(f"{name}: skipped ({type(e).__name__}); keeping any previous snapshot", file=sys.stderr)
