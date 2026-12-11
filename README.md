# Agentic Travel Recommendations API

An MCP server that gives a travel concierge agent recommendations for the signed-in member, with each partner's rules (recommendation cap, category exclusions) enforced by the server, whatever the agent is asked. C# / .NET 10.

The written deliverable (architecture, runbook, AI usage log) is submitted as a separate document. This file is how to see it and run it.

Source with its full commit history: **https://github.com/smchughinfo/mcptest**

## See it live

**https://vibes.seanmchugh.dev/travel** — the apps sleep when idle, so the first load can take a couple of minutes while they wake.

Sign in as `alice@bank.test` / `alice-demo-pass1` or `bob@bank.test` / `bob-demo-pass1` and chat. The **Dev** switch shows everything behind each answer: tool calls, what the platform did with them, tokens and cost, plus saved test cases and replay.

The local-event data is a snapshot from a weekly-style job that is run by hand here. The page says how far it reaches; after that date the events search finds nothing, while offers and climate numbers keep working.

Code, diagrams and database contents in the browser: **https://vibes.seanmchugh.dev/mcptest**

## Run it yourself

Needs Docker (with Compose), Python 3 and curl.

```bash
docker compose up -d --build
python3 tools/test_oauth.py       # end to end: sign in at the bank, get a token, call the MCP tool
python3 tools/test_platform.py    # the tools, partner rules and refusals
```

The local copy is the bank (port 5080), the platform (5090, MCP at `/mcp`) and two mock upstream services (5100, 5110). The chat page is not part of it: it needs OpenAI to reach the platform from the internet, so it runs only in the live demo.

To call the tool by hand, make a test token (local copy only) and send it:

```bash
TOKEN=$(docker compose exec -T platform dotnet Platform.dll mint-token)
curl -s http://localhost:5090/mcp -H "Authorization: Bearer $TOKEN" \
  -H "Content-Type: application/json" -H "Accept: application/json, text/event-stream" \
  -d '{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"get_recommendations","arguments":{"locations":["Canada"]}}}'
```

Unit tests (needs the .NET 10 SDK): `tools/test-unit.sh`

## What is where

| Folder | What it is |
|---|---|
| `platform/` | **The product.** The MCP server and its three read-only tools (`get_recommendations`, `search_local_events`, `get_climate`), token validation, partner and member intake, the rules pipeline, the events job |
| `portal/` | A stand-in concierge website: signs in with the bank, chats through OpenAI, has the developer view |
| `bank/` | A pretend partner's sign-in system (OAuth 2.0 / OpenID Connect) |
| `partnerconfig/`, `memberdata/` | Mock upstream services, read on every request |
| `tools/` | Tests, deployment, the events refresh, and scripts that draw the diagrams |
| `AI_LOG.md` | A running log of the work with the AI assistant |

Some scripts in `tools/` (`deploy.py`, `refresh_events.sh`, `test_cloud.py`) work against the author's Azure account, and `publish.sh`, `snapshot.py`, `dbsnapshot.py` and `diagrams.py` feed the project page above, which lives in another repository.

## Data credit

Climate numbers: [Open-Meteo](https://open-meteo.com/) Historical Weather API (ERA5 reanalysis), 2015–2024 averages, CC BY 4.0. Free for non-commercial use.
