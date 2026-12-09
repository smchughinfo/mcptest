#!/usr/bin/env python3
"""Generates platform/Startup/climate-normals.json: monthly climate numbers for every PLACE in the location tree.

Run it by hand, rarely (a ten-year average hardly changes; once a year at most). The result is committed, so the platform and its
tests need no network. This script owns the coordinates; the platform reads them from the JSON.

Source: Open-Meteo Historical Weather API (ERA5 reanalysis), 2015-2024, free for NON-COMMERCIAL use, CC BY 4.0, attribution required.
A production service would use a licensed source instead (for example NOAA climate normals or the Copernicus ERA5 data directly).
Numbers only: no words like "cold" or "warm" anywhere. The model decides what 4 degrees means.
"""
import json, sys, time, urllib.request, urllib.parse, collections, pathlib

YEARS = (2015, 2024)
# name -> (latitude, longitude). Every place in LocationSeeder.Tree with Kind "place" must be here (a unit test checks).
PLACES = {
    "Santorini": (36.39, 25.46), "Mykonos": (37.45, 25.33), "Lisbon": (38.72, -9.14), "Zermatt": (46.02, 7.75),
    "Juneau": (58.30, -134.42), "Ketchikan": (55.34, -131.64), "Glacier Bay": (58.45, -135.88),
    "Nassau": (25.05, -77.35), "Jamaica": (18.47, -77.92),            # Jamaica is an island stop: Montego Bay
    "Riviera Maya": (20.63, -87.07), "Cozumel": (20.42, -86.92), "Miami": (25.76, -80.19), "Maui": (20.89, -156.47),
    "Niagara Falls": (43.09, -79.08),                                   # Niagara Falls, Ontario
    "Banff": (51.18, -115.57), "Vancouver": (49.28, -123.12), "Quebec City": (46.81, -71.21),
}

def fetch(lat, lon):
    q = urllib.parse.urlencode({"latitude": lat, "longitude": lon, "start_date": f"{YEARS[0]}-01-01", "end_date": f"{YEARS[1]}-12-31",
                                "daily": "temperature_2m_max,temperature_2m_min,precipitation_sum", "timezone": "auto"})
    for attempt in range(6):
        try:
            with urllib.request.urlopen("https://archive-api.open-meteo.com/v1/archive?" + q, timeout=120) as r:
                return json.load(r)["daily"]
        except Exception as e:
            print("  retry", attempt, e, file=sys.stderr); time.sleep(10 * (attempt + 1))
    raise SystemExit("giving up")

out = []
for name, (lat, lon) in PLACES.items():
    d = fetch(lat, lon)
    hi, lo, rain = collections.defaultdict(list), collections.defaultdict(list), collections.defaultdict(float)
    wet = collections.defaultdict(int); years = YEARS[1] - YEARS[0] + 1
    for day, h, l, p in zip(d["time"], d["temperature_2m_max"], d["temperature_2m_min"], d["precipitation_sum"]):
        m = int(day[5:7])
        if h is not None: hi[m].append(h)
        if l is not None: lo[m].append(l)
        if p is not None:
            rain[m] += p
            if p >= 1.0: wet[m] += 1
    for m in range(1, 13):
        out.append({"place": name, "month": m, "avgHighC": round(sum(hi[m]) / len(hi[m]), 1), "avgLowC": round(sum(lo[m]) / len(lo[m]), 1),
                    "rainMm": round(rain[m] / years), "rainyDays": round(wet[m] / years)})
    out_p = [r for r in out if r["place"] == name]
    print(f"{name:13} Jan {out_p[0]['avgHighC']}/{out_p[0]['avgLowC']}  Jul {out_p[6]['avgHighC']}/{out_p[6]['avgLowC']}  rain {sum(r['rainMm'] for r in out_p)} mm/yr")
    time.sleep(2)

doc = {"source": "Open-Meteo Historical Weather API (ERA5 reanalysis), averages of daily values 2015-2024. Free for non-commercial use, CC BY 4.0.",
       "notes": "avgHighC/avgLowC: mean of the daily highs/lows in that month. rainMm: mean monthly total. rainyDays: mean number of days with at least 1 mm. The data is a reanalysis on a grid of about 25 km, so mountain and island places are approximate (Alaska rainfall in particular reads high).",
       "places": {n: {"latitude": a, "longitude": b} for n, (a, b) in PLACES.items()}, "months": out}
path = pathlib.Path(__file__).resolve().parent.parent / "platform" / "Startup" / "climate-normals.json"
path.write_text(json.dumps(doc, indent=1) + "\n")
print("wrote", path)
