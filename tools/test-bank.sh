#!/usr/bin/env bash
# Smoke tests for the bank app (run against the local compose copy). CURL=curl.exe if the Linux curl cannot reach the containers.
# Usage: tools/test-bank.sh [base-url]     Exit code 1 if any check fails.
B=${1:-http://localhost:5080}; D=$(mktemp -d); cd "$D"; FAIL=0
C(){ ${CURL:-curl} -s -m 10 "$@"; }
tok(){ C -c $1 -b $1 $B$2 | grep -o 'name="[^"]*" value="[^"]*"' | head -1 | sed 's/name="\(.*\)" value="\(.*\)"/\1 \2/'; }
check(){ if [ "$2" = "$3" ]; then echo "PASS $1"; else echo "FAIL $1 (got '$2', want '$3')"; FAIL=1; fi; }
EMAIL="t$RANDOM@bank.test"

check health "$(C $B/health)" '{"status":"ok"}'
read N V < <(tok a.txt /login)
check login-alice "$(C -c a.txt -b a.txt -o /dev/null -w '%{redirect_url}' --data-urlencode "$N=$V" -d 'email=alice@bank.test&password=alice-demo-pass1' $B/login)" "$B/account"
A=$(C -b a.txt $B/account)
check account-shows-alice "$(echo "$A" | grep -c alice@bank.test)" 1
check alice-fixed-id "$(echo "$A" | grep -c 11111111-1111-1111-1111-111111111111)" 1
read N V < <(tok d.txt /login)
check login-bob "$(C -c d.txt -b d.txt -o /dev/null -w '%{redirect_url}' --data-urlencode "$N=$V" -d 'email=bob@bank.test&password=bob-demo-pass1' $B/login)" "$B/account"
check bob-fixed-id "$(C -b d.txt $B/account | grep -c 22222222-2222-2222-2222-222222222222)" 1
read N V < <(tok b.txt /login)
check bad-password "$(C -c b.txt -b b.txt -o /dev/null -w '%{redirect_url}' --data-urlencode "$N=$V" -d 'email=alice@bank.test&password=wrong' $B/login | sed 's/%20/ /g')" "$B/login?error=Wrong email or password."
read N V < <(tok c.txt /register)
check register "$(C -c c.txt -b c.txt -o /dev/null -w '%{redirect_url}' --data-urlencode "$N=$V" -d "email=$EMAIL&password=longenough1" $B/register)" "$B/account"
check new-user-account "$(C -b c.txt $B/account | grep -c "$EMAIL")" 1
check csrf-blocked "$(C -o /dev/null -w '%{http_code}' -d 'email=x@y.z&password=longenough1' $B/register)" 400
check logged-out-redirect "$(C -o /dev/null -w '%{redirect_url}' $B/account)" "$B/login"
read N V < <(tok a.txt /account)
C -c a.txt -b a.txt -o /dev/null --data-urlencode "$N=$V" -X POST $B/logout
check logout-ends-session "$(C -b a.txt -o /dev/null -w '%{redirect_url}' $B/account)" "$B/login"
exit $FAIL
