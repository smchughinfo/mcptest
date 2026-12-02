#!/usr/bin/env python3
"""Snapshot the bank's live SQLite DB (inside the Docker container) into static/mcptest-db.json
for the BankDB tab. DEFAULT-DENY: this file is published to a public site, so only columns on
the allowlist below are exported. Anything else shows its name and type but never its data."""
import datetime, json, os, sqlite3, subprocess, sys

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
OUT = os.path.abspath(os.path.join(ROOT, "..", "static", "mcptest-db.json"))
CONTAINER, DB_IN_CONTAINER = "mcptest-bank-1", "/data/bank.db"

SHOW = {   # table -> columns whose values may be published
    "AspNetUsers": ["Id", "UserName", "Email", "EmailConfirmed", "LockoutEnabled", "LockoutEnd", "AccessFailedCount", "TwoFactorEnabled"],
    "AspNetRoles": ["Id", "Name"],
    "AspNetUserRoles": ["UserId", "RoleId"],
}
MASK = {"AspNetUsers": ["PasswordHash"]}   # shown only as "present" / null, never the value
SKIP_TABLES = {"sqlite_sequence"}

def main():
    win_tmp = subprocess.check_output(["cmd.exe", "/c", "echo %TEMP%"], cwd="/mnt/c").decode().strip()
    win_file = win_tmp + "\\bank-snapshot.db"
    wsl_file = subprocess.check_output(["wslpath", "-u", win_file]).decode().strip()
    subprocess.check_call(["docker.exe", "cp", f"{CONTAINER}:{DB_IN_CONTAINER}", win_file], stdout=subprocess.DEVNULL)
    try:
        db = sqlite3.connect(f"file:{wsl_file}?mode=ro", uri=True)
        tables = []
        for (name,) in db.execute("select name from sqlite_master where type='table' order by name"):
            if name in SKIP_TABLES: continue
            info = db.execute(f'pragma table_info("{name}")').fetchall()   # cid, name, type, notnull, dflt, pk
            show, mask = SHOW.get(name, []), MASK.get(name, [])
            cols = [{"name": c[1], "type": c[2] or "", "pk": bool(c[5]),
                     "mode": "shown" if c[1] in show else "masked" if c[1] in mask else "hidden"} for c in info]
            pick = [c["name"] for c in cols if c["mode"] != "hidden"]
            rows = []
            if pick:
                q = ", ".join(f'"{c}"' for c in pick)
                for r in db.execute(f'select {q} from "{name}" order by 1'):
                    rows.append([("•••• (hidden)" if v is not None else None) if c in mask else v for c, v in zip(pick, r)])
            tables.append({"name": name, "rowCount": db.execute(f'select count(*) from "{name}"').fetchone()[0],
                           "columns": cols, "rows": rows})
        db.close()
    finally:
        try: os.remove(wsl_file)
        except OSError: pass
    with open(OUT, "w", encoding="utf-8") as f:
        json.dump({"generated": datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%d %H:%M UTC"), "tables": tables}, f, ensure_ascii=False, separators=(",", ":"))
    print(f"{len(tables)} tables -> {OUT}")

if __name__ == "__main__":
    try: main()
    except Exception as e:
        print(f"db snapshot skipped: {e}", file=sys.stderr); sys.exit(1)
