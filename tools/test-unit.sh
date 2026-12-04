#!/usr/bin/env bash
# Runs the platform's xUnit tests (intake logic) with the Windows dotnet SDK. Exit code 1 if any fail.
cd "$(dirname "$0")/../platform/tests/Platform.Tests" && dotnet.exe test 2>&1 | grep -E "error |Passed!|Failed!|\[FAIL\]" 
exit ${PIPESTATUS[0]}
