#!/usr/bin/env bash
# Refreshes the local events: runs the weekly search job from the machine you are on, uploads the result to the private Blob container the cloud
# platform reads, and (if the platform is awake) restarts it so it reloads. This is the on-demand version of what would be a weekly
# scheduled job in production; nothing runs by itself in the demo, so nothing bills while the project is idle.
#
#   tools/refresh_events.sh --dry-run                                  # the plan and the estimated cost, nothing searched, nothing uploaded
#   tools/refresh_events.sh                                            # every town, 2 weeks ahead, one broad search each (about $3.40)
#   tools/refresh_events.sh --places Lisbon,Zermatt --weeks 1          # just these
#   tools/refresh_events.sh --focus "conventions, trade shows and expos"   # a NEW search pass (several --focus allowed; add --broad to also repeat the broad pass)
#   tools/refresh_events.sh --no-upload --places Lisbon --weeks 1      # run and keep the files locally only (testing)
#   tools/refresh_events.sh --max-usd 4                                # the job stops STARTING runs past this (default 4.00); mind the cost before raising it
# Every other option is passed to `dotnet Platform.dll refresh-events` (see platform/Events/Harvest/HarvestCli.cs).
#
# The OpenAI key is read from the vibes-docket Azure secret at run time, passed to the job through the environment, and never written
# anywhere or printed. The storage key is fetched the same way for the upload only. Files are kept in ~/mcptest-events (EVENTS_OUT to change it;
# outside the repo: they are raw web text). Nothing is ever deleted from storage; a run overwrites files of the same name.
# Needs: the .NET 10 SDK, the Azure CLI signed in. Where only the Windows SDK is installed (WSL), that is detected, or set DOTNET.
set -euo pipefail
HERE="$(cd "$(dirname "$0")/.." && pwd)"
OUT="${EVENTS_OUT:-$HOME/mcptest-events}"
DOTNET="${DOTNET:-$(command -v dotnet >/dev/null && echo dotnet || echo dotnet.exe)}"
# the job runs as a Windows program when DOTNET is dotnet.exe, so it needs Windows-style paths
if [[ "$DOTNET" == *.exe ]]; then PROJECT="$(wslpath -w "$HERE/platform")"; OUT_ARG="$(wslpath -w "$OUT")"; export WSLENV="OPENAI_API_KEY/u"
else PROJECT="$HERE/platform"; OUT_ARG="$OUT"; fi
GROUP=seanmchugh-hub; ACCOUNT=vibesapistorage; CONTAINER=travel-events; APP=vibes-travel-platform

UPLOAD=1; ARGS=()
for a in "$@"; do if [ "$a" = "--no-upload" ]; then UPLOAD=0; else ARGS+=("$a"); fi; done
DRY=0; for a in "${ARGS[@]:-}"; do [ "$a" = "--dry-run" ] && DRY=1; done

mkdir -p "$OUT"
if [ "$DRY" = 1 ]; then
  "$DOTNET" run --project "$PROJECT" -c Release --no-launch-profile -- refresh-events --out "$OUT_ARG" "${ARGS[@]}"
  exit 0
fi

SECRET_NAME="$(az containerapp show -n vibes-docket -g "$GROUP" --query "properties.template.containers[0].env[?name=='OPENAI_API_KEY'].secretRef|[0]" -o tsv)"
OPENAI_API_KEY="$(az containerapp secret show -n vibes-docket -g "$GROUP" --secret-name "$SECRET_NAME" --query value -o tsv)"
[[ "$OPENAI_API_KEY" == sk-* ]] || { echo "could not read the OpenAI key from the vibes-docket secret"; exit 1; }
export OPENAI_API_KEY

status=0
"$DOTNET" run --project "$PROJECT" -c Release --no-launch-profile -- refresh-events --out "$OUT_ARG" "${ARGS[@]}" || status=$?
unset OPENAI_API_KEY

if [ "$UPLOAD" = 1 ]; then
  CONN="$(az storage account show-connection-string -n "$ACCOUNT" -g "$GROUP" --query connectionString -o tsv)"
  az storage container create -n "$CONTAINER" --connection-string "$CONN" --public-access off -o none
  az storage blob upload-batch -d "$CONTAINER" -s "$OUT" --pattern '*.json' --overwrite --connection-string "$CONN" -o none
  echo "uploaded $(ls "$OUT"/*.json | wc -l) files to $ACCOUNT/$CONTAINER"
  REV="$(az containerapp revision list -n "$APP" -g "$GROUP" --query "[?properties.active && properties.replicas>\`0\`].name | [0]" -o tsv 2>/dev/null || true)"
  if [ -n "$REV" ]; then az containerapp revision restart -n "$APP" -g "$GROUP" --revision "$REV" -o none && echo "restarted $APP so it reloads the events"
  else echo "the platform is asleep; it loads the new events the next time it wakes"; fi
fi
exit $status
