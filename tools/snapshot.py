#!/usr/bin/env python3
"""Snapshot mcptest/ text files into static/mcptest-files.json for the /mcptest file browser."""
import json, os, sys, datetime

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
OUT = os.path.abspath(os.path.join(ROOT, "..", "static", "mcptest-files.json"))
SKIP_DIRS = {"bin", "obj", ".git", "node_modules", "__pycache__"}
HIDE_TOP = {"tools", "docs", "CLAUDE.md", ".gitignore", "AI_LOG.md", "POLISH_PLAN.md"}   # plumbing and design history: kept out of the public file browser
SKIP_EXT = {".db", ".dll", ".exe", ".png", ".jpg", ".mp4", ".pdf", ".zip"}
MAX = 100_000

files = {}
for d, dirs, names in os.walk(ROOT):
    dirs[:] = sorted(x for x in dirs if x not in SKIP_DIRS)
    for n in sorted(names):
        p = os.path.join(d, n)
        rel = os.path.relpath(p, ROOT).replace(os.sep, "/")
        if rel.split("/")[0] in HIDE_TOP:
            continue
        if os.path.splitext(n)[1].lower() in SKIP_EXT or n.endswith((".db-wal", ".db-shm")):
            continue
        if os.path.getsize(p) > MAX:
            files[rel] = "(file too large to show)"
            continue
        try:
            files[rel] = open(p, encoding="utf-8").read()
        except UnicodeDecodeError:
            continue

with open(OUT, "w", encoding="utf-8") as f:
    json.dump({"generated": datetime.datetime.utcnow().strftime("%Y-%m-%d %H:%M UTC"), "files": files}, f, ensure_ascii=False, separators=(",", ":"))
print(f"{len(files)} files -> {OUT} ({os.path.getsize(OUT)} bytes)")
