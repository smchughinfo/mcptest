#!/usr/bin/env bash
# Snapshot + publish mcptest/ and its /mcptest page to origin/main WITHOUT touching the main checkout.
# Uses a temporary worktree off origin/main, copies only our paths, commits, pushes by SHA.
set -euo pipefail
REPO="$(cd "$(dirname "$0")/../.." && pwd)"
MSG="${1:-mcptest update}"
# the Diagrams tab is generated from tools/diagrams.py; regenerate it, and refuse to publish a diagram that names something that no longer exists
python3 "$REPO/mcptest/tools/diagrams.py" >/dev/null
python3 "$REPO/mcptest/tools/check_diagrams.py" | tail -1 || { python3 "$REPO/mcptest/tools/check_diagrams.py"; exit 1; }
python3 "$REPO/mcptest/tools/snapshot.py"
python3 "$REPO/mcptest/tools/dbsnapshot.py" || echo "(keeping previous BankDB snapshot)"
cd "$REPO"
git fetch -q origin
W="$(mktemp -d)/wt"
git worktree add -q --detach "$W" origin/main
trap 'git worktree remove --force "$W" 2>/dev/null || true' EXIT
# start mcptest/ empty (temp worktree only) so files moved or deleted here are removed from origin too
[ -f "$REPO/mcptest/CLAUDE.md" ] || { echo "mcptest/ looks wrong; not publishing"; exit 1; }
rm -rf "${W:?}/mcptest"
mkdir -p "$W/mcptest"
# copy only our own paths (excludes build output and databases); the video folder (raw recordings) is never published
(cd mcptest && tar --exclude=./video --exclude=bin --exclude=obj --exclude='*.db' --exclude='*.db-*' -cf - .) | (cd "$W/mcptest" && tar -xf -)
cp static/mcptest.html static/mcptest-files.json "$W/static/"
cp static/travel.html "$W/static/"
# add our /travel route to the shared route file as it is on origin (never copy this checkout's version over it)
python3 - "$W/static/staticwebapp.config.json" <<'PY'
import sys
p = sys.argv[1]; s = open(p, newline="").read()
if '"/travel"' not in s:
    a = '"routes": [\n'
    assert a in s, "route file changed shape"
    open(p, "w", newline="").write(s.replace(a, a + '    { "route": "/travel", "rewrite": "/travel.html" },\n', 1))
PY
for f in mcptest-db.json mcptest-platformdb.json mcptest-partnerconfigdb.json mcptest-memberdatadb.json; do if [ -f "static/$f" ]; then cp "static/$f" "$W/static/"; fi; done
cd "$W"
git add mcptest static/travel.html static/mcptest.html static/mcptest-files.json static/staticwebapp.config.json
for f in mcptest-db.json mcptest-platformdb.json mcptest-partnerconfigdb.json mcptest-memberdatadb.json; do if [ -f "static/$f" ]; then git add "static/$f"; fi; done
# files we renamed or retired (ours only): remove them from the published site too
for f in mcptest-apidb.json; do git rm -q --ignore-unmatch "static/$f"; done
if git diff --cached --quiet; then echo "nothing to publish"; exit 0; fi
git commit -q -m "$MSG

Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>"
SHA=$(git rev-parse HEAD)
cd "$REPO"
git push origin "$SHA:refs/heads/main" 2>&1 | tail -2
