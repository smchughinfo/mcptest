#!/usr/bin/env bash
# Snapshot + publish mcptest/ and its /mcptest page to origin/main WITHOUT touching the main checkout.
# Uses a temporary worktree off origin/main, copies only our paths, commits, pushes by SHA.
set -euo pipefail
REPO="$(cd "$(dirname "$0")/../.." && pwd)"
MSG="${1:-mcptest update}"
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
# copy only our own paths (excludes build output and databases)
(cd mcptest && tar --exclude=bin --exclude=obj --exclude='*.db' --exclude='*.db-*' -cf - .) | (cd "$W/mcptest" && tar -xf -)
cp static/mcptest.html static/mcptest-files.json "$W/static/"
for f in mcptest-db.json mcptest-platformdb.json mcptest-partnerconfigdb.json mcptest-memberdatadb.json; do if [ -f "static/$f" ]; then cp "static/$f" "$W/static/"; fi; done
cd "$W"
git add mcptest static/mcptest.html static/mcptest-files.json static/staticwebapp.config.json
for f in mcptest-db.json mcptest-platformdb.json mcptest-partnerconfigdb.json mcptest-memberdatadb.json; do if [ -f "static/$f" ]; then git add "static/$f"; fi; done
# files we renamed or retired (ours only): remove them from the published site too
for f in mcptest-apidb.json; do git rm -q --ignore-unmatch "static/$f"; done
if git diff --cached --quiet; then echo "nothing to publish"; exit 0; fi
git commit -q -m "$MSG

Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>
Claude-Session: https://claude.ai/code/session_01Ewns46MpRRgC9VTHgEZUjR"
SHA=$(git rev-parse HEAD)
cd "$REPO"
git push origin "$SHA:refs/heads/main" 2>&1 | tail -2
