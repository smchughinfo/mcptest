#!/usr/bin/env bash
# Runs the xUnit tests (platform rules and intake; portal saved cases) with the Windows dotnet SDK. Exit code 1 if any fail.
cd "$(dirname "$0")/.." && status=0
for project in platform/tests/Platform.Tests portal/tests/Portal.Tests; do
  (cd "$project" && dotnet.exe test 2>&1 | grep -E "error |Passed!|Failed!|\[FAIL\]"; exit ${PIPESTATUS[0]}) || status=1
done
exit $status
