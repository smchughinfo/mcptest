#!/usr/bin/env bash
# Runs the xUnit tests (platform rules and intake; portal saved cases). Exit code 1 if any fail.
# Uses `dotnet`, or `dotnet.exe` where only the Windows SDK is installed (WSL); set DOTNET to choose.
DOTNET="${DOTNET:-$(command -v dotnet >/dev/null && echo dotnet || echo dotnet.exe)}"
cd "$(dirname "$0")/.." && status=0
for project in platform/tests/Platform.Tests portal/tests/Portal.Tests; do
  (cd "$project" && "$DOTNET" test 2>&1 | grep -E "error |Passed!|Failed!|\[FAIL\]"; exit ${PIPESTATUS[0]}) || status=1
done
exit $status
