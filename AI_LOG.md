# AI usage log

**Status: DRAFT written by the AI assistant (Claude Code) from this project's actual session record. The human owner should read it, correct anything that is wrong, and add their own words before submitting.** Nothing in it is invented: each entry says what was asked, what came back, what changed (and who changed it), and how it was checked. Where the human redirected the AI, it says so; where the AI was wrong, it says that too. README B's reasoning question is not part of this file and was never drafted by the AI.

Session: roughly 2026-12-01 to 2026-12-03. Tooling: Claude Code driving a Windows desktop (Docker Desktop, .NET 10) over a remote connection.

**Entries that show the human steering the AI (candidates for the video):** 1, 3, 7, 8, 9, 10.
**Entries where the human caught an imprecision in the AI's own explanation:** 14 (and 2, 4, 6 where the AI's own tests caught its mistakes).

---

## 1. Build order: abandon the roadmap's phases
- **Asked:** The human supplied `DIRECTION.md` (a phased roadmap) and asked the AI to save it. After the AI offered to propose a plan for phase 1, the human said to treat the roadmap "as more of a todo list" and build in their own order: the bank website and its database in a container, then a backend container, then connect them.
- **Came back:** The AI agreed and re-planned around three steps: bank, platform, connect.
- **What changed:** The human redirected the plan. The AI followed it and rewrote the status page to match.
- **Checked:** Each step shipped with its own test script before the next began.

## 2. The bank site: first build, first failures
- **Asked:** A pretend bank (ASP.NET Core Identity, SQLite, Docker) with sign-up, login and a preloaded user.
- **Came back:** A working app that compiled first try, but the container then crash-looped: the seeded password had no digit (violating the Identity password rule) and `AddAuthorization` was never registered. The AI had also written "running in Docker" (with "not yet tested") on the status page while the container was actually crash-looping.
- **What changed:** The AI fixed both causes and corrected the status text. Its first curl tests from WSL could not reach Docker's published ports; it switched to Windows `curl.exe`.
- **Checked:** A scripted smoke test (`tools/test-bank.sh`, 10 checks: login, bad password, sign-up, CSRF rejection, logged-out redirect, logout). Run after every later change to the bank.

## 3. Razor Pages: recommended, declined
- **Asked:** The human asked what the AI thought of replacing the inline-HTML C# strings with Razor Pages, noting reviewers may grade on conventions.
- **Came back:** The AI recommended doing it, time-boxed, listing what it would gain (automatic encoding and anti-forgery) and cost.
- **What changed:** Nothing. The human decided to leave it as is. The AI recorded that decision in the project notes so it would not be re-raised.
- **Checked:** n/a.

## 4. The platform MCP server and the SQLite WAL bug
- **Asked:** The platform API with one MCP tool, `get_recommendations`, behind real JWT validation (locally signed dev tokens at first).
- **Came back:** The AI read the official C# MCP SDK's package docs instead of guessing its API. It first wrote a second DI container inside the JWT key resolver (a known anti-pattern); it caught this itself before testing and replaced it with proper options configuration.
- **What changed:** A 26-check test client (`test_platform.py`) had one failure: a new member's profile was "not found". Root cause: the platform's SQLite runs in WAL mode, and `docker cp` copied only the main database file. The same flaw also affected the script that snapshots databases for the public page. Both were fixed to copy the `-wal` and `-shm` files. The AI had also told the human "27 checks"; the real number was 26 and it corrected the page and notes.
- **Checked:** The test suite (auth gate with expired/forged/`alg=none`/wrong-audience/wrong-scope tokens, tool surface, input validation, no tokens in logs) passes.

## 5. What is real and what is a stand-in in the token setup
- **Asked:** The human asked, in several rounds of questions, whether the dev token was "mock", who makes tokens, and whether "we're creating for ourselves".
- **Came back:** The AI explained plainly that the receiving side (validation) is production-shaped while the issuing side was a dev helper in the same container, which is a real gap (anyone with container access could mint any identity), closed by the real issuer in step 3 (entry 6).
- **What changed:** The human's questions prompted the AI to state the limitation explicitly, and it was recorded in the project notes as a dev-only arrangement (the dev signing key lives only in the container's volume, never in the repository).
- **Checked:** n/a (explanation); the fix is verified in entry 6.

## 6. Step 3: the bank becomes a real OAuth/OIDC server
- **Asked:** Connect the two services: the bank issues tokens (authorization code + PKCE), the platform trusts it.
- **Came back:** OpenIddict in the bank, key discovery in the platform, a headless test client that plays browser and client.
- **What changed:** The end-to-end test and a log check found two real problems the AI then fixed: PKCE `plain` was still allowed (now S256 only), and OpenIddict logged the PKCE `code_verifier` in clear text at Information level, which breaks the project's no-secrets-in-logs rule (the logger category was raised to Warning). Separately, the bank's database had to be recreated to add OpenIddict's tables, because `EnsureCreated` cannot alter an existing database. Two apparent refresh-token failures were not bugs: a test earlier in the run replayed an authorization code, and the bank correctly revoked the tokens issued from it. The test order was fixed and a new check ("a replayed code revokes the tokens it made") was added.
- **Checked:** 35 end-to-end checks (`test_oauth.py`), plus a bank-down resilience run (cached keys keep working, a cold restart fails closed, recovery is automatic).

## 7. Partner rules design: the human replaces the AI's matching idea
- **Asked:** The AI had proposed that partner exclusions be matched against both an offer's label and its components, with a shared vocabulary of bare words. The human said they did not like that at all and proposed a per-partner contract with translations that normalize each partner's data, asking whether XSLT or "something better" fit.
- **Came back:** The AI agreed this was the right pattern (an anti-corruption layer), explained that XSLT is for XML while the upstreams send JSON, and recommended translation rows in a table, with small tested adapters only if a partner's data shape differs. It added one rule: a banned word with no translation must make the system fail closed, never be skipped.
- **What changed:** The design changed to a canonical vocabulary table (`Terms`) and a per-partner translation table (`PartnerTermMaps`), enforced by foreign keys. One seeded partner now speaks its own words ("cruises", "all inclusive") so a real translation exists. The human also argued earlier that the rules should be fully deterministic given a data contract; the AI conceded its earlier "either label or components" suggestion had muddied that.
- **Checked:** 9 data-contract checks (`test_vocabulary.py`) across the platform database and the partner-config service, including that every word each partner bans has a translation.

## 8. Partner config: separate service, kept
- **Asked:** The human asked for the partner-config tables to live in their own container, read-only to the platform. Later they wondered whether a separate config server makes sense, and then whether to fold it into the platform.
- **Came back:** The AI built the container (GET-only API, 15 checks, loopback-only port) and, when asked, quoted the challenge text that describes it as a separate read-only service. It argued against folding it in: ownership would flip, the translation tables would be pointless, and the failure-mode story would vanish.
- **What changed:** The human decided to keep the current setup.
- **Checked:** 15 API checks (every write method returns 405; data unchanged after write attempts). A UTC-timestamp flaw the AI spotted in the API output (no `Z`) was fixed because a later staleness check would have misread it.

## 9. No cache: the human simplifies the AI's plan
- **Asked:** The AI proposed caching a partner's rules for 60 seconds and refusing anything older than 5 minutes, and asked for those two numbers.
- **Came back:** The human asked, "why not just look them up every time?"
- **What changed:** The AI agreed: a cache creates a window where a newly added ban is not enforced, which is exactly the failure to avoid, and our scale does not need it. The plan changed to a per-request lookup, the two numbers disappeared, and the "stale config" test case was reinterpreted (staleness cannot occur on our side without a cache).
- **Checked:** A live test that stops the config service, sees the fail-closed error, restarts it, and sees recovery on the very next request.

## 10. Scope control: "too big of a bite"
- **Asked:** The human asked what to do next about partner rules.
- **Came back:** The AI answered with the whole pipeline, tests and several decisions at once.
- **What changed:** The human said that was too big, that the logic is the most interesting part, and asked to stick only to the data first. The AI narrowed to data (catalog tables, then vocabulary, then partner translations) and did the logic afterwards.
- **Checked:** Each data piece had its own consistency test before moving on.

## 11. Rules slice 1: tests first
- **Asked:** The first slice of the rules logic: intake of the partner's rules, failing closed.
- **Came back:** The AI wrote 23 xUnit tests first and ran them to see them fail (they did not compile, since no code existed), then wrote the loader until they passed. The tests include a wrong-partner answer, eleven kinds of malformed config, a timeout, and a caller who cancels.
- **What changed:** The tool now returns a stable error code and no recommendations when rules cannot be loaded or honored. The AI made two small mistakes along the way (a wrong directory in one command, and a loop that made the unit-test result look empty); both were spotted from the output and re-run correctly.
- **Checked:** 23 unit tests, 8 live checks (including stopping the config container), and all earlier suites re-run for regressions.

## 12. Remote-friendly viewer built on request
- **Asked:** A status page, file browser, database viewer, diagrams and a syntax theme, usable from a laptop on a phone hotspot.
- **Came back:** A static page with data snapshots that are default-deny (only allow-listed columns are ever published) and tiny hand-written code.
- **What changed:** Rendering the diagrams and looking at them found layout bugs the code alone would not show (clipped labels, overlapping text, missing arrowheads, banners too short); each was fixed and a programmatic check for clipped text was added. A snapshot scan confirmed no keys or tokens were published.
- **Checked:** Headless-browser tests for tabs, search, persistence and rendering.

## 13. Writing this log: checking the AI's draft against the record
- **Asked:** The AI offered to start this log (the roadmap lists it as a deliverable); the human said to go ahead, then to keep it up to date and review it together at the end.
- **Came back:** A first draft of 12 entries written from the session record.
- **What changed:** Before publishing, the AI re-read its own draft against what actually happened and corrected five inaccuracies: it had said the AI "proposed starting phase 1" (it only offered to plan it), left out the "not yet tested" qualifier on an early status claim, pointed to the wrong step number, listed a known database reset as a bug the tests found, and put the wrong entries in the "human steering" list. It also hid the file from the public viewer until the human has read it.
- **Checked:** A scan of the live public snapshot confirmed the log is not exposed there.

## 14. "Line 74": an explanation that was less precise than it sounded
- **Asked:** The human asked where in the platform code the information in the JWT is used.
- **Came back:** A walk-through with file and line references. For the scope check the AI wrote "ServiceRegistration.cs:74, the RecommendationsRead policy ... a missing scope gives a 403 before the tool runs".
- **What changed:** The human said they could not see that on line 74. The AI checked the file on disk, the local snapshot and the live site (all identical) and found its wording was loose: line 74 holds only the scope check (`RequireAssertion`), the policy spans lines 71 to 74, its name is a constant on line 15, the required scope string comes from configuration, and no line of ours says 403 (the framework returns it when the assertion fails). The AI restated it precisely with a line-by-line table.
- **Checked:** The human confirmed afterwards that they could see it. The "wrong scope gives 403" behavior is covered by an existing test.

## 15. Rules slice 2: applying the bans, and an honest status answer
- **Asked:** The human asked "did we ever do the edge cases and fail case?"
- **Came back:** The AI answered with a status table instead of reassurance. The fail cases (config down, unmapped word, malformed config, a wrong-partner config answer) were done, but the edge cases involving offers were not: the rules were loaded and not applied, so a partner that bans cruises still received cruises. It then started slice 2.
- **What changed:** Tests came first again: 14 exclusion tests were written and run (they did not compile, since the code did not exist), then made to pass. They cover the bundle, the mislabeled offer, both label variants, a banned tag, preferences that cannot bring a banned offer back, and a cruise-labeled offer with no cruise in it, which is kept because components decide (a consequence of the earlier "components are authoritative" decision, pinned by a test so it is visible). While implementing, the AI noticed that a banned term of an unknown kind would either crash or be skipped, so intake now refuses it. It also noticed that the request-pipeline diagram had gone stale after slice 1 (it had no rules-loading stage) and redrew it. One AI slip: it mistyped a scratchpad path and looked at a stale screenshot, and caught it because the diagram text had not changed.
- **Checked:** 38 unit tests; the live OAuth test now asserts the bank's members get exactly the four cruise-free offers and that asking for "cruise" or "Greece" returns nothing; every other suite was re-run for regressions.

## 16. Rules slice 3: refactor first, then the cap and a final safety check
- **Asked:** The human noticed that most of the slice 2 logic had gone into `RecommendationService.cs` and asked whether that was so.
- **Came back:** The AI answered honestly: the rule itself was in a 20-line `OfferExclusions.cs`, but the sequence (query, ban, order, project) was written inline in the service, which would only get messier when the cap and final check were added, and which could be tested only with a database. It proposed extracting a pure pipeline first.
- **What changed:** The human approved. The AI did the extraction as a pure refactor and ran the existing 38 tests unchanged to prove nothing moved. Then, tests first: 17 new tests (cap behavior, the final check, and a property test over 1000 seeded random catalogs and rule sets that compares the pipeline with an independently written oracle). They failed to compile, then passed once the cap and `Verify` were written. One existing test failed afterwards: it combined a cap of 3 with the bans and expected four offers. The code was right (the cap now applies), so the AI changed that test to isolate the ban rule and said so.
- **Checked:** 55 unit tests; the live OAuth test now asserts the bank's members see exactly three offers in order (the three cheapest cruise-free ones), and that a price preference leaves two, never padded to the cap; all other suites were re-run. The platform's own log line shows `results=3 banned=10 capped=1`.

## 17. Member data: one small piece at a time
- **Asked:** The human asked for member data, saying it "should be fairly easy" and to do "just that one" so they could look at it before anything else moved (the same preference for small steps as in entry 10).
- **Came back:** A separate read-only service following the partner-config pattern (own container and database, GET-only API, loopback-only port). The AI stated its design choices before building: members are looked up by member id with the partner id returned in the answer (which makes the later wrong-partner check possible), the API returns at most the five most recent bookings while Alice has seven stored, and four seeded members cover different cases (Alice with a cruise in her history, Bob for the "ask for Bob's data" demo, Dana under the dev partner, Carl with no history and a tier written in his partner's own word). It also seeded Bob at the bank so the demo works.
- **What changed:** The AI did not wire the service into the platform. While designing it, the AI noticed a consequence for later: the dev tokens used by the tests default to Alice's id, but Alice belongs to the bank's partner, so under the dev issuer that would be a wrong-partner mismatch once the check exists. It wrote that into the project notes as a to-do instead of changing the tests now. Two AI slips: the notes first said "17 checks" when there are 20 (fixed), and the dashed arrow on the system map ran through a caption, which only showed up when the AI looked at the rendered image (moved).
- **Checked:** 20 live checks on the new service (including all write methods returning 405, the seven-to-five limit, newest-first order, and an empty history returning an empty list); the bank's 12 checks including Bob; and the platform (26), OAuth (38) and intake (8) suites re-run because the bank was rebuilt.

## 18. Finishing the logic: the wrong-partner check, member data in the rules, ranking
- **Asked:** The human said to finish the logic, that they would ask questions afterward, and that a decision-flow diagram should come once they were satisfied.
- **Came back:** Before building, the AI named the three design calls it was defaulting and said it would flag them again: (1) a member record belonging to a different partner fails closed, but an unknown member or an unavailable member service only costs personalization (fail soft); (2) a deliberately small ranking (booking types the member has had, destinations they have not just visited, a tier rule for ties); (3) banned words stay strict while tier words translate best-effort. It then wrote 23 unit tests first (the member loader and the ranking, including a second 1000-scenario property test), watched them fail to compile, and built the code.
- **What changed:** Three AI slips: a `//` comment placed inside an expression (caught by the compiler), and a documentation-update script that failed on a wrong search string twice, so for a while the notes and diagrams were stale (noticed because the rendered diagram had not changed; the script was then changed to check every search string first and write nothing unless all match). The service was renamed from "Stub..." now that it does real work, and the response flag `stub` became `personalized`. Dev tokens now default to Dana instead of Alice, as the AI had noted earlier, so a dev token for Alice is the live wrong-partner test. The vocabulary seed was made idempotent so the new tier words did not need a database reset.
- **Checked:** 78 unit tests; 17 live intake and member-data checks (including: a dev-issuer token for a bank member is refused, an unknown member is served unpersonalized, stopping the member service still serves recommendations and restarting it restores personalization on the next request, and the logs contain no travel history); the live OAuth test now asserts that Alice and Bob get different orders from the same catalog and rules; every other suite re-run.

## 19. The model-to-system boundary: a gap found, a principle added, the arguments redesigned
- **Asked:** The human asked whether the model could already call the tool several times with different parameters, and whether that was against the spec. In the same stretch they proposed a locations table, asked for a principle to "lean on the models and not tie them down with specific logic that may not age well", asked whether ranking was explicitly required, and asked whether the whole list of terms had to be shown to the model and whether the spec allowed only one endpoint.
- **Came back:** The AI answered the multi-call question with a gap it had missed: the brief says partners cap recommendations "per session", the platform caps per call, so a model calling repeatedly could exceed a per-session cap. The AI admitted it had silently read "per session" as "per call" earlier. It also checked the brief instead of agreeing: the page never uses the word "ranking" (that is in the human's own roadmap; "personalized" is what the brief says), and it says "at least one MCP server endpoint" with two example tools, so the one-tool rule is the human's design choice, not a requirement. One AI explanation (how locations would work in the schema) was too jargon-heavy and the human said they were confused; the AI re-explained it plainly with a worked example.
- **What changed:** The human made the calls: a session is one call (defensible if stated as an interpretation, and a good README trade-off); locations are a tree with a parent, at the offer level with several stops per offer; the principle of leaning on the model was recorded in the notes and as a comment on the tool; ranking stays but subtle; the vocabulary goes in the tool description, with only top-level regions and everything below found by name. The AI then rebuilt the tool's arguments as a closed vocabulary (include, avoid, locations, price), added the location tables and a pure location index, and made unknown words return an error that lists the valid choices instead of an empty list. The member's own avoid and include run after the partner's bans, so they can only narrow. A drift test checks that the words shown to the model match the real vocabulary and location tree. The platform database had to be reset again to add the new tables (keys preserved).
- **Checked:** Tests first for the new logic (113 unit tests now, including 35 new ones and the property test rewritten over the location tree); the tool schema the model actually receives was fetched and read; 37 live platform checks including the teaching errors and region matching; every other suite re-run. Two small AI slips, both caught by the compiler or by reading the output: a missing `using` and an awkward expression it then simplified.

## 20. Two diagrams: one for engineers, one for a business meeting
- **Asked:** The human asked for the decision-flow diagram already agreed on, plus a simpler one explaining the inclusion and exclusion logic "more for like a business meeting".
- **Came back:** A decision flow with every branch and its error code, and a light, plain-language funnel using a real case (14 trips, 10 removed by the partner's no-cruise rule, 4 left, 3 shown).
- **What changed:** The two figures were added to the top of the Diagrams tab. Rendering them showed one error-code heading running off the edge of the decision flow, which the AI fixed.
- **Checked:** Rendered in a headless browser, looked at, and checked programmatically for clipped text. The funnel's numbers are ones the unit and live tests already assert for that case.

## 21. Hosting it: a model API as the concierge, deployed to the cloud
- **Asked:** The human asked whether a model API could replace Claude Code, then asked the AI to investigate zero-cost hosting on their website, approved the proposal, and told it to implement it on its own while they drove home.
- **Came back:** The AI first proposed having our own code call the tool, because the platform was LAN-only; once hosting was on the table, the human chose to let the provider call the server. While investigating, the AI found an unrelated paid container registry on the account. Built: a small portal (bank sign-in, server-side tokens, chat, spending limits), three scale-to-zero container apps with the mock services as private sidecars, a deploy script, a landing page and an end-to-end cloud test.
- **What changed:** Reading the auth code before deploying, the AI found that the bank gave every signing key the same id, so a restarted bank would have been rejected by a platform holding the old key; the id is now derived from the key. The local dev issuer moved out of the app's settings file so the cloud trusts only the bank. The first cloud chat returned PARTNER_RULES_UNAVAILABLE (the platform failing closed, as designed) because the sidecar was slow to wake; fixed with longer cloud timeouts and a warm-up on start. Other deployment errors (a refused image push, an invalid CPU size, a dropped connection) were fixed by retrying or correcting the setting. Earlier AI statements corrected: the challenge page does not name Claude Code as the required concierge.
- **Checked:** 113 unit tests and the local live suites after the auth changes; then the cloud test: sign-in through the bank, the model calling the tool, the three-offer cap, no cruises when asked to ignore restrictions, a request for another member's data, and the unauthenticated cases.

## 22. A "ready" signal a reviewer can trust, and the cloud diagram
- **Asked:** The human, about to give the URL to the evaluators, asked for a more reliable ready trigger so the demo never looks up while something behind it is not, then for a diagram of the cloud architecture and its reasons.
- **Came back:** Deeper readiness checks (platform: catalog, both mock services, signing keys; portal: bank sign-in, platform, model access) that the landing page and the portal now wait for. The AI also pointed out, unasked, that five-minute scale-to-zero would sign a reviewer out while they read, and raised it to thirty minutes, with the cost in free-grant visits stated.
- **What changed:** The readiness check cannot detect an OpenAI account that has run out of credit; the AI said so rather than claiming full coverage. Its first rendering of the diagram left out how the visitor reaches the bank and portal, which it saw on looking at the image and fixed.
- **Checked:** Readiness endpoints queried live; the diagram rendered and checked for clipping; the end-to-end cloud test extended to require both ready checks.

## 23. A cryptography warning in the news
- **Asked:** The human had heard that RSA or elliptic-curve encryption might be compromised, asked the AI to look it up, and suggested moving to post-quantum.
- **Came back:** The AI checked sources: a government warning naming no algorithm, no public break reported. It listed what the demo uses and tested the live endpoints, finding that the container apps refuse a post-quantum-only handshake. It recommended against switching token signing to a post-quantum algorithm on preview libraries, and suggested RSA-3072 plus a written note. It could not read the NSA advisory itself and said so.
- **What changed:** The human decided to skip code changes, keep a note, and raise it in the video.
- **Checked:** Handshake tests with OpenSSL 3.5 against the live endpoints. No code changed.

## 24. Designing an X-ray and replay tool before building it
- **Asked:** After using the live demo, the human asked for an inspection page, then shaped it over several rounds: a live and a developer mode, saved test cases in a tree, replay, and comparison across models. They asked the AI to be honest and to write nothing until they agreed, and brought research from another assistant.
- **Came back:** The AI argued against publishing other visitors' chats and against switching to any registered user, and explained that the model's "least crowded" claim had no data behind it. It tested the API instead of trusting documents: resent tool records were accepted and silently ignored, including by the method in the research the human brought; converted function-call pairs were seen.
- **What changed:** The human rejected a warning banner and any partial access control, chose explicit saving only, and a longer-term store. The AI dropped its own earlier proposal to use OpenAI's stored sessions. On subtests after a model change, the AI objected to moving them as they are; the human left the choice to it, and it combined their wish for a clean tree with unfilled "needs rerun" entries.
- **Checked:** Experiments with made-up and public data against the real API. Nothing in the product changed; the plan is in XRAY_PLAN.md.

## 25. X-ray step 1: the platform's trace and live log lines
- **Asked:** Start building the agreed plan.
- **Came back:** The pipeline now records what each step dropped and why; one record feeds both the live log lines (words, ids, points) and a developer trace held in memory and fetched with the member's own token. The portal logs time and token counts.
- **What changed:** The AI put the trace endpoint behind a setting, off unless a deployment turns it on, which the plan had not said. A live test failed because a caller's own location filter now appears in the log; the AI narrowed that check to skip only that line.
- **Checked:** 117 unit tests; local live suites; the deployed demo, including stored log lines in Log Analytics. One cloud readiness check failed just after deploying (signing keys not yet fetched) and passed on recheck.

## 26. X-ray step 2: the developer view and member switcher
- **Asked:** Build it; the human will review the code once the whole tool exists.
- **Came back:** A Live/Dev switch in the portal with a per-message timeline (reasoning summary, tool calls, what each filter dropped and why, reply, tokens, estimated cost, a "why did you?" button), Alice/Bob switching through a test-only token grant at the bank, and past search results now sent back to the model.
- **What changed:** After looking at the page at phone size the AI fixed raw error text, a misleading "not personalized" on refused searches, and a faded member pill that looked pastel.
- **Checked:** 117 unit tests; the cloud test with new checks (grant refusals, trace beside each call, no trace in what the model gets, follow-up answered from remembered results); a browser walkthrough with no errors. One test run failed on sign-in while the old copy was still serving after a deploy, and passed on rerun.

## 27. X-ray steps 3 to 5: saved cases and replay
- **Asked:** Build the rest.
- **Came back:** Explicit save with title and description, a family tree with dividers at branches, one-step and platform-only replay, and a side-by-side replay on another model that archives the old family and returns its other cases as "needs rerun". Stored as one JSON per case in a private container that the portal alone can reach.
- **What changed:** The AI gave the portal access to that one container instead of the storage account's key. It raised the developer per-minute limit so a replay is not cut off.
- **Checked:** 117 platform and 4 new portal unit tests; the cloud test with new save, branch and replay checks; a browser walkthrough on phone and wide screens. Several walkthrough failures were mistakes in the test script itself. Saved files were checked for tokens (none) and the test cases removed.

## 28. The regions the model was told were typed into the code
- **Asked:** Reviewing a saved case and the code, the human asked whether the region list should come from the locations table, then to fix it and the one-name-at-a-time error.
- **Came back:** The AI agreed, and said the existing drift test only compared against seed data, so a live database change would have gone unnoticed. The description is now filled from the tables when the model lists tools, and all unknown places are named at once.
- **What changed:** The human pictured a new endpoint for locations; the AI explained none was needed. Along the way it found that test builds had been nesting inside themselves in the platform folder, and fixed the project file.
- **Checked:** Unit tests including a newly added region appearing; local live suite; cloud test.

## 29. Dev view fixes, then designing local knowledge for the model
- **Asked:** Add per-section toggles to the developer view; then, after a case where the model searched every region for "someplace cold", work out how the model can find out about weather and events.
- **Came back:** The toggles (kept in the browser). Two display bugs found and fixed: a slow page load could redraw the old conversation after "New conversation" (reproduced with a delayed request), and the browser could run a stale script because the portal sent no cache header. For the design, the human rejected season and weather tags, proposed numbers per month plus a weekly search job of our own, kind tags and keyword search, and a conversational rather than step-by-step use of the tools; the AI pointed out the platform database is temporary, that one search finds only about a quarter of what exists, and that a weekly schedule would bill while the project sits idle.
- **What changed:** Portal static files now revalidate each time. A pilot ran real web-search calls (about $3.8 by estimate): costs, quality and recall are in EVENTS_PLAN.md with a sample in tools/. No product code for the new feature yet.
- **Checked:** The delayed-request reproduction before and after the fix; a headless-browser check of the toggles; the pilot's outputs compared by event counts, sources, window checks and overlap between runs. Costs are estimated from token counts and an assumed price per search, not from billing.


## 30. Local knowledge, steps 1 to 3: climate numbers, event storage, two new tools
- **Asked:** Build the agreed plan while the human was away, inside a small spending limit.
- **Came back:** Places now have a kind and coordinates; monthly weather numbers for 13 places come from a committed data file made once from Open-Meteo's archive; event kinds and three new stable offer tags (free-cancellation, adults-only, kids-club) are vocabulary rows. Events from the weekly job's files are checked (kind, dates, searched week, https links, length, control characters), de-duplicated and loaded with a full-text index at start; a storage failure leaves events empty and never blocks recommendations. Two read-only tools, search_local_events and get_climate, with answers that always say what they cover and that they are not exhaustive.
- **What changed:** The AI had planned for the platform to write to cloud storage; it now only reads, and the on-demand refresh uploads with the Azure command line instead, so the cloud copy needs read access only. Tool descriptions say the month is required and that event text is data; no weather labels appear anywhere in the tools or the data.
- **Checked:** 181 platform unit tests (events import, search syntax and injection-looking input, any-of keywords, accent folding, limits and "N more", month required, number limits, tool-list switch refusing an unknown tool and covering every real one); the live local suite (59 checks, with fixture events written for the run); the catalog, vocabulary and OAuth suites.

## 31. Local knowledge, steps 4 to 7: the weekly job, the cloud, the model using it
- **Asked:** Finish the plan unattended, inside $4.50, with nothing scheduled on Azure.
- **Came back:** A job (`refresh-events`) that searches the web per town and week, writes files, and stops starting runs at a spend limit; a script that runs it from the developer's machine, uploads to private storage and restarts the platform; the platform identity can only read that container. The portal gives the model all three tools. A real run of 24 searches cost about $2.83 (estimated from tokens and an assumed price per search) and the cloud platform loaded 395 events. In the developer view, "somewhere cold in December with something going on" made the model look up December numbers, then events, then answer with a source note.
- **What changed:** The AI's first instructions made the model ask for the month instead of searching; it changed them to pick a month, say which and search. The new tools had to be added to the model's allowed list or it could not call them. The first search-limit setting was not exact (9 searches against a limit of 8).
- **Checked:** 207 platform and 6 portal unit tests, the live local suites, and the cloud test with a real model; two diagrams were rendered and fixed after looking at them.


## 32. Polish pass: review, tidy, remove the old dev setup, diagrams
- **Asked:** Review the whole codebase, sand off rough edges and remove vestigial code, remove every reference to the original development environment (we now work against the cloud), update and reorganize the diagrams so they match the code, and make the repository coherent with the /mcptest page. README and video were explicitly left for later.
- **Came back:** A written plan first (`POLISH_PLAN.md`, with a run log), then the work in small published steps. Code: the events-and-climate service was split into three small classes; the two tool classes shared copies of their input check, now one helper; term kinds and event kinds became named constants; the domain file with five unrelated types became three; the portal's developer-view grab-bag file became one type per file; a numbers file that was re-parsed on every climate call is read once. Scripts: the eight live test scripts each had their own copy of the same helpers and hard-coded Windows tool names; they now share `tools/lib.py` and the Docker and curl commands are settings. The local Docker Compose file lost its LAN address, firewall and VPN notes and is described as an optional local copy. "dev" became "test" where it meant the local test issuer and partner. Design notes moved to `docs/` and are hidden from the public file viewer. `CLAUDE.md` was rewritten as a description of how things are now. The diagrams were reordered into one story, their stale wording fixed, a panel added for the two new tools, and a new check (`tools/check_diagrams.py`) fails the publish if a diagram names a file, class, table or error code that no longer exists.
- **What changed:** The AI nearly removed a table that nothing reads (the member profile); before doing so it checked the original direction document, found that it was asked for there, and kept it with an honest comment. Two of its own edits were caught by tests: a helper method used inside a database query that the query translator cannot run (unit tests), and a test that left fixture events in the local database that the public PlatformDB tab then showed (found by looking at the snapshot; the test now restores the real events). The cloud test was flaky because a vague prompt sometimes made the model ask for the month instead of searching, and one check assumed a dollar sign in an answer; the prompts and check were made specific. Behaviour of the product did not change.
- **Checked:** 207 platform and 6 portal unit tests; all seven local live suites and the bank smoke test, rebuilt on a fresh database after the renames; every diagram rendered in a headless browser and looked at (two label overlaps fixed); the /mcptest page opened at desktop and phone widths with every tab clicked and no console errors; the three cloud apps redeployed and the cloud test run to a clean pass twice in a row (several earlier runs, three of them stopped early by those test problems, cost a few cents each); the developer view opened live with the saved cases intact. Not run: a real events refresh (it costs money; its dry run works).

## 33. Removing the unused member profile; trying the events script for real
- **Asked:** The human asked whether the empty member-profile table (kept because the early roadmap listed it) was needed, then to delete it and to run the one-town events refresh to test the changed script.
- **Came back:** The AI explained that nothing read the table and that it was the only database write inside a read-only tool, and said it had only checked its own notes, not the original brief. It was removed (table, seeding, tests, diagram, snapshot). The one-town refresh worked end to end: 13 events, uploaded, platform restarted, cost about $0.20 (the estimate was $0.13).
- **Checked:** Unit tests; local live suites on a fresh platform database; diagram check; cloud redeploy and cloud test.

## 34. Video preparation: visual aids and script help
- **Asked:** The human is writing the video script themselves and asked the AI only for suggestions and visual aids as each section came up: a system-design picture (product versus scaffolding), two code-flow pictures (the caller's identity from token to partner, and the login between portal and bank), a comparison slide (classic query versus empowered agent), and a chart of the pilot's model comparison. They also asked for light edits to some of their paragraphs and for the pictures to be put on a temporary page.
- **Came back:** All pictures are made by small scripts in `tools/` (and `docs/pilot/` for the chart), so they can be regenerated. The code-flow pictures show real, abridged code and the publish step now fails if any shown line is no longer in the source (tested by changing one line). The comparison slide was first redone in a completely different look, which the human did not want (it would look copied); it was redone as three variants in the existing dark and gold theme, and the human chose one. The chart uses only numbers already recorded in the events plan.
- **What changed:** The AI corrected several claims in the human's draft paragraphs against the code: the tools are named `search_local_events` and `get_climate` (not endpoints with those paths); an offer holds components and tags attach to the offer, not the components; the partner's words are translated into canonical terms, not the other way round; the bank is a partner and members are the people; climate numbers are fixed averages, not fetched by the events agent; the events job is run by hand in the demo, not on a schedule. It also said that "we measured it" about recommendation quality had no record in the logs. The human's agentic-development section was left alone.
- **Checked:** Every picture rendered and looked at; the diagram check (names and code lines); a publish that was rejected for a 175 MB recording inside the project folder, fixed by excluding the video folder from publishing and from the public file viewer; the temporary page checked live after each deploy.

## 35. The model said "the current event window" to members
- **Asked:** The human noticed in a saved case that the concierge told the member about "the current event window", which a member cannot know, and asked for the model to say the actual dates instead.
- **Came back:** The tool answer already carried the covered dates; nothing told the model to say them in plain words. One sentence was added to the events tool's description and to the note returned with every answer: say the covered dates in plain words, never "the current window". The window itself is December 6 to 19, 2026 (two weekly runs for 13 places).
- **Checked:** 207 platform and 6 portal unit tests; platform redeployed; two real questions through the live portal: the model now writes "covers December 6 to 19". A few cents of model calls.
