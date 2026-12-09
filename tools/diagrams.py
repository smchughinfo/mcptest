#!/usr/bin/env python3
"""Generates the inline-SVG diagrams for the /mcptest Diagrams tab and writes them into static/mcptest.html
(between the '<div id="diagrams" hidden>' block and '<div id="files" hidden>'). Edit coordinates/text here, run
`python3 tools/diagrams.py` (then tools/check_diagrams.py), then publish. Styles for the SVG classes live in the page's CSS (all scoped to .dg)."""
import html, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from system_design_fig import Figure as SystemDesign
from code_flow_fig import Figure as CodeFlow
from login_flow_fig import Figure as LoginFlow
BLUE, GREEN, ORANGE, RED = "#6aa9ff", "#4caf70", "#e0a04a", "#e07a7a"
def esc(s): return html.escape(s, quote=False)

class Svg:
    def __init__(self, pid, w, h, label):
        self.pid, self.w, self.h, self.label, self.parts = pid, w, h, label, []
    def add(self, s): self.parts.append(s)
    def text(self, x, y, s, cls="", anchor="start"):
        a = f' text-anchor="{anchor}"' if anchor != "start" else ""
        c = f' class="{cls}"' if cls else ""
        self.add(f'<text x="{x}" y="{y}"{c}{a}>{esc(s)}</text>')
    def rect(self, x, y, w, h, cls="b", rx=7):
        self.add(f'<rect x="{x}" y="{y}" width="{w}" height="{h}" rx="{rx}" class="{cls}"/>')
    def line(self, pts, cls="l", m=None):
        mk = f' marker-end="url(#{self.pid}{m})"' if m else ""
        self.add(f'<polyline points="{" ".join(f"{x},{y}" for x, y in pts)}" class="{cls}"{mk}/>')
    def badge(self, x, y, n, color=BLUE):
        self.add(f'<circle cx="{x}" cy="{y}" r="10" class="bd" stroke="{color}"/>')
        self.text(x, y + 4, str(n), "h", "middle")
    def render(self):
        mk = "".join(f'<marker id="{self.pid}{k}" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="9" markerHeight="9" orient="auto" markerUnits="userSpaceOnUse"><path d="M0,0 L10,5 L0,10 z" fill="{c}"/></marker>'
                     for k, c in (("a", "currentColor"), ("b", BLUE), ("g", GREEN), ("o", ORANGE), ("r", RED)))
        return (f'<svg class="dg" viewBox="0 0 {self.w} {self.h}" role="img" aria-label="{esc(self.label)}"><defs>{mk}</defs>'
                + "".join(self.parts) + "</svg>")

COL = {"o": ("lo", ORANGE), "g": ("lg", GREEN), "b": ("lb", BLUE), "r": ("lr", RED), "a": ("l", None)}

# ============ 1. OAuth code + PKCE sequence ============
d1 = Svg("p1", 900, 100, "Sequence of the OAuth authorization code flow with PKCE between browser, client app, bank and platform API, in four explained steps")
lanes = [("Browser", "the user", 110), ("Client app", "the portal (or a test client)", 330), ("Bank", "OpenIddict server", 570), ("Platform API", "MCP + token check", 790)]
X = {n: x for n, _, x in lanes}
cur = [66]          # running y position
body = Svg("p1", 900, 100, "")    # shapes are collected here (same marker ids as d1), then placed after the lifelines
def banner(n, title, lines, cls):
    h = 33 + 16 * len(lines); y = cur[0]
    body.rect(14, y, 872, h, "pnl", 8); body.rect(14, y, 872, h, cls, 8)
    if n: body.badge(36, y + 17, n, {"ba": BLUE, "bg": GREEN}.get(cls, "currentColor"))
    body.text(54 if n else 30, y + 21, title, "h")
    for i, t in enumerate(lines): body.text(30, y + 39 + 16 * i, t, "dm s")
    cur[0] += h + 14
def arrow(tag, a, b, label, details, c, dashed=False):
    y = cur[0] + 18
    x1, x2 = X[a], X[b]; s = 5 if x2 > x1 else -5
    cls, m = COL[c]
    body.line([(x1 + s, y), (x2 - s, y)], cls + (" ds" if dashed else ""), c)
    mid = (x1 + x2) // 2
    body.text(46, y + 4, tag, "dm s h", "middle")
    body.text(mid, y - 7, label, "", "middle")
    for i, t in enumerate(details): body.text(mid, y + 15 + 14 * i, t, "dm s", "middle")
    cur[0] = y + 15 + 14 * max(len(details) - 1, 0) + 14
def note(lane, lines, w=210, left=None):
    h = 10 + 15 * len(lines); y = cur[0] + 2
    x0 = X[lane] - w // 2 if left is None else left
    body.rect(x0, y, w, h, "b")
    for i, t in enumerate(lines): body.text(x0 + w // 2, y + 17 + 15 * i, t, "s", "middle")
    cur[0] = y + h + 8

banner(1, "Redirect out: send the user to the bank, carrying a hash",
       ["The client sends the browser to the bank's authorize page. It carries only a HASH of a secret the client keeps (V), so",
        "anyone watching the URL learns nothing useful. The user logs in at the bank: the client never sees the password."], "ba")
note("Client app", ["client makes a random secret V (code_verifier)", "and keeps it"], 270)
arrow("1a", "Client app", "Browser", "302: go log in at the bank", ["code_challenge = SHA-256(V)", "plus state and the scopes it wants"], "o")
arrow("1b", "Browser", "Bank", "GET /connect/authorize?…", ["client_id, redirect_uri, scope, state, code_challenge", "the bank sees no login session yet"], "o")
arrow("1c", "Bank", "Browser", "302 → /login", ["the authorize URL rides along as returnUrl"], "o")
arrow("1d", "Browser", "Bank", "POST /login", ["email + password + anti-forgery token", "only the bank ever sees the password"], "o")
banner(2, "Redirect back: the bank returns a one-time code",
       ["After login the bank sends the browser back to the client with a short-lived, single-use CODE (C) in the URL.",
        "The code is only a claim ticket: useless without the secret V, which has not left the client."], "ba")
arrow("2a", "Browser", "Bank", "GET /connect/authorize (again)", ["the browser follows returnUrl; the bank now recognizes the session cookie"], "o")
arrow("2b", "Bank", "Browser", "302 → client /callback?code=C&state=…", ["C is single-use and expires in 1 minute;", "the bank ties the challenge to it"], "o")
arrow("2c", "Browser", "Client app", "GET /callback?code=C&state=…", ["the client checks that state matches what it sent", "(this blocks forged logins)"], "o")
banner(3, "Redeem the code: the client calls the bank directly",
       ["No browser in between. The client sends the code AND the original secret V in a server-to-server POST.",
        "This is the only time V is ever sent, and it never appears in a URL."], "bg")
arrow("3a", "Client app", "Bank", "POST /connect/token", ["grant_type=authorization_code · code=C", "code_verifier=V · redirect_uri · client_id"], "g")
note("Bank", ["hash(V) = the stored challenge?", "C unused, not expired, same client?", "a replayed C revokes the tokens it made"], 262)
banner(4, "Receive the tokens",
       ["If every check passes, the bank returns the tokens in the response body, never in a URL.",
        "The client keeps them server-side. The access token is the one used next."], "bg")
arrow("4a", "Bank", "Client app", "200: three tokens", ["access token: JWT, 10 min, aud = travel-api", "ID token (who logged in) · refresh token (1 day)"], "g")
banner(None, "After the four steps: use the access token",
       ["The client calls the platform with it. The platform does not call the bank: it checks the signature against the bank's",
        "public key, fetched earlier and cached (see the cloud map)."], "b")
arrow("5a", "Client app", "Platform API", "POST /mcp", ["Authorization: Bearer <access token>", "sent as a header, never in a URL"], "b")
note("Platform API", ["checks signature, iss, aud, exp, scope", "partner from our config · member = (iss, sub)"], 300, left=590)
arrow("5b", "Platform API", "Client app", "recommendations", ["JSON result for this member, under this partner's rules"], "b", True)
H1 = cur[0] + 40
for _, _, x in lanes:    # lifelines go first so everything draws over them
    d1.line([(x, 54), (x, H1 - 28)], "life")
for name, sub, x in lanes:
    d1.rect(x - 78, 8, 156, 46, "b"); d1.text(x, 28, name, "h", "middle"); d1.text(x, 45, sub, "dm s", "middle")
d1.parts += body.parts
ly = H1 - 10
for x, c, t in ((20, "lo", "via the browser: visible, so useless alone"), (330, "lg", "direct, server to server"), (580, "lb", "API call carrying the token")):
    d1.line([(x, ly), (x + 30, ly)], c); d1.text(x + 38, ly + 4, t, "dm s")
d1.h = H1 + 8

# ============ 2. Which token is which ============
d2 = Svg("p2", 900, 436, "Each token's creator, reader and whether the platform accepts it")
for x, t in ((20, "Made by"), (190, "Token"), (520, "Read by"), (715, "If sent to the platform")):
    d2.text(x, 22, t, "dm s h")
rows = [("Session cookie", "HttpOnly · ends with the browser", "cookie header", "n", "n/a", "never sent to the platform"),
        ("Anti-forgery token", "hidden field + cookie · per form", "form field", "n", "n/a", "never sent to the platform"),
        ("Refresh token", "opaque · 1 day", "refresh grant", "r", "✗ 401", "not meant for the API"),
        ("ID token (JWT)", "5 min · aud = the client app", "who logged in", "r", "✗ 401", "aud is the client's"),
        ("Access token (JWT)", "10 min · aud = travel-api", "Bearer header", "g", "✓ accepted", "bank-signed, right aud"),
        ("Test token (JWT)", "10 min · test helper only", "Bearer header", "g", "✓ accepted", "local copy only")]
y0, pitch = 40, 64
d2.rect(20, y0, 130, 4 * pitch + 48, "ba"); d2.text(85, y0 + 130, "Bank", "h", "middle"); d2.text(85, y0 + 148, "OpenIddict +", "dm s", "middle"); d2.text(85, y0 + 163, "Identity", "dm s", "middle")
d2.rect(20, y0 + 5 * pitch, 130, 48, "bo"); d2.text(85, y0 + 5 * pitch + 21, "mint-token", "h", "middle"); d2.text(85, y0 + 5 * pitch + 38, "local copy only", "dm s", "middle")
d2.rect(520, y0, 170, 2 * pitch + 48, "b");           d2.text(605, y0 + 82, "Bank", "h", "middle");         d2.text(605, y0 + 100, "pages + token endpoint", "dm s", "middle")
d2.rect(520, y0 + 3 * pitch, 170, 48, "b");           d2.text(605, y0 + 3 * pitch + 21, "Client app", "h", "middle"); d2.text(605, y0 + 3 * pitch + 38, "portal / test CLI", "dm s", "middle")
d2.rect(520, y0 + 4 * pitch, 170, pitch + 48, "ba");   d2.text(605, y0 + 4 * pitch + 55, "Platform API", "h", "middle"); d2.text(605, y0 + 4 * pitch + 73, "/mcp", "dm s", "middle")
for i, (name, sub, via, v, vt, vd) in enumerate(rows):
    y = y0 + i * pitch
    d2.rect(190, y, 220, 48, "b"); d2.text(202, y + 21, name, "h"); d2.text(202, y + 38, sub, "dm s")
    d2.line([(150, y + 24), (186, y + 24)], "l", "a")
    d2.line([(410, y + 24), (516, y + 24)], "lg" if v == "g" else "l", "g" if v == "g" else "a")
    d2.text(463, y + 17, via, "dm s", "middle")
    cls = {"n": "b", "r": "br", "g": "bg"}[v]
    d2.rect(715, y, 165, 48, cls); d2.text(727, y + 21, vt, "h"); d2.text(727, y + 38, vd, "dm s")

# ============ 3. A request through the platform ============
d3 = Svg("p3", 900, 890, "Pipeline a request to the platform's /mcp endpoint passes through, with the points where it is rejected or fails closed")
def stage(y, n, title, detail, file, h=62):
    d3.rect(20, y, 520, h, "b"); d3.badge(44, y + 31, n)
    d3.text(66, y + 27, title, "h"); d3.text(66, y + 46, detail, "dm s")
    d3.text(530, y + 16, file, "dm s", "end")
d3.rect(20, 14, 520, 40, "ba"); d3.text(40, 38, "POST /mcp  ·  Authorization: Bearer <access token>", "h")
stage(84, 1, "Validate the token (JwtBearer)", "signature · issuer · audience · expiry · RS256 only", "ServiceRegistration.cs")
stage(176, 2, "Check the scope (authorization policy)", "scope claim contains recommendations:read", "ServiceRegistration.cs")
stage(268, 3, "The tool receives the call (stateless MCP)", "known words only (RequestResolver: an unknown one teaches)", "RecommendationTools.cs")
stage(360, 4, "Work out who is calling", "(iss, sub) from the token · partner looked up in OUR config", "CallerAccessor.cs")
stage(452, 5, "Load the partner's rules", "fetched every request · checked · every banned word translated", "PartnerRulesLoader.cs")
stage(544, 6, "Look up the member (by the token's sub)", "refuse a member of another partner · else tier + recent bookings", "MemberContextLoader.cs")
stage(636, 7, "Recommend (the rules pipeline)", "bans · member's avoid/include/places · rank · cap · final check", "RecommendationPipeline.cs")
d3.rect(20, 728, 520, 40, "bg"); d3.text(40, 752, "200 · recommendations as JSON", "h"); d3.text(530, 752, "never more than the partner's cap", "dm s", "end")
for (y1, y2, t) in ((54, 84, "request"), (146, 176, "token valid"), (238, 268, "scope ok"), (330, 360, "arguments ok"), (422, 452, "identity"), (514, 544, "rules, in our words"), (606, 636, "member, or none"), (698, 728, "result")):
    d3.line([(300, y1), (300, y2)], "l", "a"); d3.text(312, (y1 + y2) // 2 + 4, t, "dm s")
def exit_(y, h, title, detail, cls, lc, m, sy):
    d3.line([(540, sy), (620, sy)], lc, m); d3.text(580, sy - 7, "fails", "dm s", "middle")
    d3.rect(620, y, 260, h, cls); d3.text(634, y + 22, title, "h"); d3.text(634, y + 40, detail, "dm s")
exit_(90, 50, "401 Unauthorized", "no, bad, or expired token", "br", "lr", "r", 115)
exit_(182, 50, "403 Forbidden", "valid token, wrong scope", "bo", "lo", "o", 207)
exit_(274, 50, "tool error (isError)", "an unknown word: the error teaches", "bo", "lo", "o", 299)
exit_(458, 50, "tool error + a stable code", "rules could not be loaded or honored", "br", "lr", "r", 483)
exit_(550, 50, "tool error + a stable code", "the member belongs to another partner", "br", "lr", "r", 575)
exit_(642, 50, "tool error + a stable code", "our own final check refused the result", "br", "lr", "r", 667)
d3.text(620, 38, "/health skips all of this (no token needed)", "dm s")
d3.text(620, 158, "keys: the bank's public keys, cached", "dm s"); d3.text(620, 172, "from /.well-known/jwks (no bank call per request)", "dm s")
d3.text(620, 384, "partner = our config's entry for iss,", "dm s"); d3.text(620, 398, "never a claim written inside the token.", "dm s")
d3.text(620, 526, "Fail closed: no recommendations, never a guess.", "dm s")
d3.text(620, 620, "Member service down or member unknown: carry", "dm s"); d3.text(620, 634, "on, just not personalized (fail soft).", "dm s")
d3.rect(20, 790, 860, 82, "b ds"); d3.text(34, 814, "The two local-knowledge tools", "h"); d3.text(34, 834, "search_local_events and get_climate go through stages 1 to 3 only: the same token, the same scope, the same checking of words.", "dm s"); d3.text(34, 850, "They skip stages 4 to 7. Places are not offers, so there are no partner rules and no member data; there is nothing to fail closed on.", "dm s"); d3.text(34, 866, "A mistake still teaches. An empty answer means \"not in what we have\", and every events answer says which places and dates it covers.", "dm s")
d3.text(620, 716, "logs hold the partner, a short hash of the member,", "dm s"); d3.text(620, 730, "and the shown, banned and capped counts:", "dm s"); d3.text(620, 744, "never the token, never a travel history.", "dm s")

# ============ 4. System map ============
d4 = Svg("p4", 1060, 650, "Containers, ports, volumes and network paths of the bank, platform and partner-config services, and how the file viewer relates")
d4.rect(10, 132, 140, 92, "b"); d4.text(80, 160, "Browser / client", "h", "middle"); d4.text(80, 180, "a browser, or the", "dm s", "middle"); d4.text(80, 195, "tools/test_*.py scripts", "dm s", "middle")
d4.rect(210, 14, 830, 500, "b"); d4.text(226, 36, "Your machine · docker compose up -d --build", "h")
d4.text(226, 54, "the bank and platform answer on localhost :5080 and :5090; the other two only on 127.0.0.1", "dm s")
d4.rect(240, 70, 790, 434, "b ds"); d4.text(256, 90, "Docker network (mcptest_default)", "dm s")
def box(x, cls, name, l2, l3):
    d4.rect(x, 120, 164, 84, cls); c = x + 82
    d4.text(c, 148, name, "h", "middle"); d4.text(c, 166, l2, "dm s", "middle"); d4.text(c, 183, l3, "dm s", "middle")
def vol(x, name, files):
    d4.rect(x, 270, 164, 70, "b"); c = x + 82
    d4.text(c, 294, name, "h", "middle"); d4.text(c, 312, files, "dm s", "middle"); d4.text(c, 328, "SQLite, WAL mode", "dm s", "middle")
    d4.line([(c, 204), (c, 270)], "life")
box(256, "bg", "bank", "Identity + OpenIddict", "host :5080 → :8080")
box(568, "ba", "platform", "3 MCP tools + JWT checks", "host :5090 → :8080")
box(856, "b", "partner-config", "read-only rules API", "loopback :5100 → :8080")
vol(256, "bank-data", "volume: bank.db, keys/")
vol(568, "platform-data", "volume: platform.db, events/")
vol(856, "partnerconfig-data", "volume: partnerconfig.db")
d4.line([(150, 150), (252, 150)], "lg", "g"); d4.text(201, 130, "login, authorize,", "s", "middle"); d4.text(201, 143, "token: HTTP", "s", "middle")
d4.line([(150, 205), (232, 205), (232, 238), (650, 238), (650, 208)], "lb", "b"); d4.text(440, 232, "POST /mcp  +  Authorization: Bearer <access token>", "", "middle")
d4.line([(564, 162), (424, 162)], "lb ds", "b")
d4.text(494, 142, "GET /.well-known/jwks", "s", "middle"); d4.text(494, 180, "via bank:8080", "dm s", "middle"); d4.text(494, 193, "public keys, cached", "dm s", "middle")
d4.line([(732, 162), (852, 162)], "lb ds", "b")
d4.text(792, 142, "GET /partners/{id}", "s", "middle"); d4.text(792, 180, "read-only; down =", "dm s", "middle"); d4.text(792, 193, "no recommendations", "dm s", "middle")
d4.rect(20, 540, 440, 74, "b ds"); d4.text(34, 562, "Two addresses for the bank", "h")
d4.text(34, 581, "Browsers use http://localhost:5080/. That exact string is", "dm s"); d4.text(34, 596, "the \"iss\" in every token. The platform reaches the same bank", "dm s"); d4.text(34, 611, "as bank:8080, only to fetch keys. They are never mixed up.", "dm s")
d4.rect(640, 558, 400, 56, "b ds"); d4.text(655, 580, "vibes.seanmchugh.dev/mcptest", "h"); d4.text(655, 598, "static snapshot, not part of the runtime", "dm s")
d4.line([(820, 514), (820, 558)], "l ds", "a"); d4.text(808, 540, "publish.sh: file and DB copies", "dm s", "end")
# member-data: a container and its volume in one box, below the platform, reached by a dashed arrow around the platform's volume
d4.rect(568, 390, 164, 96, "b"); d4.text(650, 414, "member-data", "h", "middle"); d4.text(650, 432, "read-only member API", "dm s", "middle"); d4.text(650, 449, "loopback :5110 → :8080", "dm s", "middle"); d4.text(650, 466, "volume: memberdata.db", "dm s", "middle")
d4.line([(568, 190), (557, 190), (557, 430), (566, 430)], "lb ds", "b"); d4.text(539, 300, "GET /members/{id}", "s", "end"); d4.text(539, 314, "read-only; down = not", "dm s", "end"); d4.text(539, 328, "personalized", "dm s", "end")

# ============ 5. Our data model ============
d5 = Svg("p5", 900, 1110, "Entity diagram of the platform database: offers with components and tags, the canonical vocabulary, partner translations and places, plus a worked example")
d5.rect(20, 10, 630, 622, "b ds"); d5.text(34, 30, "platform database (platform.db)", "dm s")
def entity(x, y, w, title, sub, cols, cls="b"):
    h = 28 + 22 * len(cols) + 8
    d5.rect(x, y, w, h, cls); d5.rect(x, y, w, 28, "ba")
    d5.text(x + 10, y + 19, title, "h"); d5.text(x + w - 10, y + 19, sub, "dm s", "end")
    for i, (tag, name, note) in enumerate(cols):
        cy = y + 28 + 22 * i + 15
        if tag: d5.text(x + 10, cy, tag, "dm s h")
        d5.text(x + 38, cy, name, ""); d5.text(x + w - 10, cy, note, "dm s", "end")
entity(40, 48, 250, "Offers", "one row per trip", [("PK", "Id", "cr-001"), ("", "Name", ""), ("", "Destination", "where"), ("", "Category", "the LABEL"), ("", "PricePerPerson", ""), ("", "Nights", "")])
entity(380, 48, 240, "OfferComponents", "ingredients", [("PK", "Id", ""), ("FK", "OfferId", "→ Offers"), ("FK", "ComponentType", "→ Terms")])
entity(380, 190, 240, "OfferTags", "sticky notes", [("PK", "Id", ""), ("FK", "OfferId", "→ Offers"), ("FK", "Tag", "→ Terms")])
entity(380, 330, 240, "Terms", "our vocabulary", [("PK", "Term", "cruise"), ("", "Kind", "component | tag | tier | event"), ("", "Description", "")])
entity(40, 250, 250, "PartnerTermMaps", "their word → ours", [("PK", "Id", ""), ("", "PartnerId", ""), ("", "PartnerTerm", "their word"), ("FK", "CanonicalTerm", "→ Terms")])
entity(40, 406, 250, "OfferLocations", "an offer's stops", [("PK", "Id", ""), ("FK", "OfferId", "→ Offers"), ("FK", "Location", "→ Locations")])
entity(40, 534, 250, "Locations", "the place tree", [("PK", "Name", "Santorini"), ("FK", "Parent", "→ Locations (itself)")])
d5.line([(40, 90), (27, 90), (27, 447), (40, 447)], "l"); d5.text(30, 84, "1", "s h"); d5.text(30, 398, "many", "dm s")      # Offers -> OfferLocations, down the left edge
d5.line([(165, 508), (165, 534)], "l"); d5.text(171, 524, "many → 1", "dm s")                                                 # OfferLocations.Location -> Locations.Name
d5.line([(290, 87), (330, 87), (330, 109), (380, 109)], "l"); d5.line([(290, 196), (345, 196), (345, 251), (380, 251)], "l")
d5.text(296, 82, "1", "s h"); d5.text(296, 191, "1", "s h"); d5.text(351, 104, "many", "dm s"); d5.text(351, 246, "many", "dm s")
d5.line([(620, 131), (633, 131), (633, 369), (620, 369)], "l"); d5.line([(620, 273), (633, 273)], "l")
d5.text(622, 126, "many", "dm s"); d5.text(623, 267, "many", "dm s"); d5.text(624, 364, "1", "s h")
d5.line([(290, 355), (335, 355), (335, 369), (380, 369)], "l"); d5.text(296, 350, "many", "dm s"); d5.text(351, 364, "1", "s h")
d5.text(670, 30, "Worked example: pk-001", "h")
d5.rect(670, 48, 220, 84, "b"); d5.text(682, 68, "Offers", "dm s h")
d5.text(682, 86, "pk-001 · Bahamas Cruise & Stay", "s"); d5.text(682, 103, "Bahamas · label: package", "s"); d5.text(682, 120, "1299 per person · 9 nights", "s")
d5.text(670, 156, "OfferComponents for pk-001", "dm s")
for i, (c, cls) in enumerate((("flight", "b"), ("hotel", "b"), ("cruise", "bo"))):
    d5.rect(670, 164 + 26 * i, 220, 22, cls, 5); d5.text(682, 164 + 26 * i + 15, "pk-001", "dm s"); d5.text(750, 164 + 26 * i + 15, c, "s h" if c == "cruise" else "s")
d5.text(670, 262, "The label says \"package\".", "s"); d5.text(670, 277, "The ingredient list says cruise.", "s h")
d5.text(670, 322, "PartnerTermMaps for partner-club", "dm s")
for i, t in enumerate(("cruises → cruise", "all inclusive → all-inclusive")):
    d5.rect(670, 330 + 26 * i, 220, 22, "ba", 5); d5.text(682, 330 + 26 * i + 15, t, "s")
d5.text(670, 396, "Their words, translated into ours,", "dm s"); d5.text(670, 411, "then matched against an offer's", "dm s"); d5.text(670, 426, "terms. Exact match, no guessing.", "dm s")
d5.text(670, 470, "OfferLocations for cr-001 (a cruise)", "dm s")
for i, t in enumerate(("Juneau", "Ketchikan")): d5.rect(670, 478 + 26 * i, 220, 22, "b", 5); d5.text(682, 478 + 26 * i + 15, "cr-001 · " + t, "s")
d5.text(670, 548, "Both sit inside Alaska, so asking for", "dm s"); d5.text(670, 563, "Alaska finds it. A stop inside Greece", "dm s"); d5.text(670, 578, "counts for Greece, the Mediterranean", "dm s"); d5.text(670, 593, "and Europe.", "dm s")
d5.rect(20, 652, 870, 84, "b ds"); d5.text(34, 674, "Not in this database", "h")
d5.text(34, 693, "Partner rules live in the partner-config service and member", "dm s"); d5.text(34, 708, "data (tier, last 5 bookings) in the member-data service, both", "dm s"); d5.text(34, 723, "in the partners' own words; PartnerTermMaps translates them.", "dm s")
d5.text(20, 772, "Local knowledge (places, not offers; no member data)", "h")
d5.text(20, 790, "Locations also carries Kind (region | country | place), Latitude and Longitude; only places get numbers and events. Terms has a fourth kind, event.", "dm s")
entity(20, 806, 270, "LocationClimate", "numbers, never labels", [("PK", "Id", ""), ("FK", "Location", "→ Locations (a place)"), ("", "Month", "1-12"), ("", "AvgHighC / AvgLowC", "degrees C"), ("", "RainMm", "per month"), ("", "RainyDays", "days with 1 mm+")])
entity(310, 806, 290, "LocalEvents", "from the weekly job", [("PK", "Id", ""), ("FK", "Location", "→ Locations (a place)"), ("", "Kind", "an event term"), ("", "Title, Venue, Detail", "third-party text"), ("", "StartDate, EndDate", ""), ("", "Schedule", ""), ("", "SourceUrl", "https only"), ("", "Confidence, RetrievedAt", "")])
entity(620, 806, 270, "EventRuns", "what was searched", [("PK", "Id", ""), ("FK", "Location", "→ Locations (a place)"), ("", "WeekStart, WeekEnd", "the window"), ("", "Focus", "empty = broad"), ("", "RetrievedAt, Imported", "")])
d5.text(310, 1078, "Plus a full-text index over Title, Venue and Detail (SQLite FTS5).", "dm s"); d5.text(310, 1094, "Events are replaced as a whole on every start; the database is temporary.", "dm s")

# ============ 6. Partner config intake and normalization ============
d6 = Svg("p6", 900, 500, "Flow of a partner's rules from the partner-config service in their own words, through checking and translation via PartnerTermMaps and Terms, to canonical rules or a fail-closed error")
d6.text(20, 22, "1 · Upstream: their words", "h"); d6.text(310, 22, "2 · Platform intake", "h"); d6.text(620, 22, "Our tables", "h")
# --- column A: what the partner-config service holds
d6.rect(20, 40, 260, 260, "b"); d6.rect(20, 40, 260, 28, "ba"); d6.text(30, 59, "partner-config service", "h"); d6.text(270, 59, "GET only", "dm s", "end")
d6.text(32, 88, "PartnerConfigs", "dm s")
for i, (t, hot) in enumerate((("partner-demo-bank · cap 3", False), ("partner-club · cap 5", True), ("partner-test · no cap", False))):
    d6.rect(30, 94 + 24 * i, 240, 22, "ba" if hot else "b", 5); d6.text(40, 94 + 24 * i + 15, t, "s")
d6.text(32, 182, "PartnerExclusions (their words)", "dm s")
for i, (t, hot) in enumerate((("partner-demo-bank · cruise", False), ("partner-club · cruises", True), ("partner-club · all inclusive", True))):
    d6.rect(30, 188 + 24 * i, 240, 22, "ba" if hot else "b", 5); d6.text(40, 188 + 24 * i + 15, t, "s")
d6.text(32, 280, "We can read this service, never change it.", "dm s")
# --- column B: intake steps (planned)
def step(y, h, n, title, lines):
    d6.rect(310, y, 260, h, "b"); d6.badge(332, y + 22, n); d6.text(352, y + 26, title, "h")
    for i, t in enumerate(lines): d6.text(352, y + 44 + 15 * i, t, "dm s")
step(40, 62, 1, "Fetch", ["GET /partners/partner-club, read-only", "looked up on every request (no cache)"])
step(124, 62, 2, "Check", ["right partner? version, cap, words ok?", "anything unexpected = invalid"])
step(208, 84, 3, "Translate every banned word", ["find (partner, their word) in", "PartnerTermMaps; the result must", "be a word in Terms"])
d6.line([(280, 70), (306, 70)], "l", "a"); d6.text(293, 62, "GET", "dm s", "middle")
d6.line([(440, 102), (440, 124)], "l", "a"); d6.text(448, 117, "raw config", "dm s")
d6.line([(440, 186), (440, 208)], "l", "a"); d6.text(448, 201, "valid shape", "dm s")
# outcomes
d6.line([(375, 292), (375, 322)], "lg", "g"); d6.text(383, 311, "every word mapped", "s")
d6.line([(505, 292), (505, 322)], "lr", "r"); d6.text(513, 311, "any failure", "s")
d6.rect(310, 324, 127, 128, "bg"); d6.text(318, 344, "Canonical rules", "h"); d6.text(318, 360, "partner-club", "dm s")
for i, t in enumerate(("cap: 5", "banned terms:", "· cruise (component)", "· all-inclusive (tag)")): d6.text(318, 380 + 16 * i, t, "s")
d6.rect(443, 324, 127, 128, "br"); d6.text(451, 344, "Fail closed", "h")
for i, t in enumerate(("rules are refused:", "no recommendations,", "a stable error code.", "A word is never", "skipped silently.")): d6.text(451, 364 + 16 * i, t, "s")
# --- column C: our tables
d6.rect(620, 170, 260, 102, "b"); d6.rect(620, 170, 260, 28, "ba"); d6.text(630, 189, "PartnerTermMaps", "h"); d6.text(870, 189, "their word → ours", "dm s", "end")
for i, (t, dim) in enumerate((("club · cruises → cruise", False), ("club · all inclusive → all-inclusive", False), ("bank · cruise → cruise", True))): d6.text(632, 170 + 28 + 22 * i + 15, t, "dm s" if dim else "s")
d6.rect(620, 308, 260, 102, "b"); d6.rect(620, 308, 260, 28, "ba"); d6.text(630, 327, "Terms", "h"); d6.text(870, 327, "our vocabulary", "dm s", "end")
for i, (t, dim) in enumerate((("cruise · component", False), ("all-inclusive · tag", False), ("+ 7 more (incl. 3 tiers)", True))): d6.text(632, 308 + 28 + 22 * i + 15, t, "dm s" if dim else "s")
d6.line([(570, 246), (616, 246)], "l", "a"); d6.text(593, 238, "look up", "dm s", "middle")
d6.line([(750, 272), (750, 304)], "l", "a"); d6.text(742, 292, "must exist in (foreign key)", "dm s", "end")
d6.text(20, 480, "Then: the rules drop every offer containing a banned term (components and tags, never the label), cap the list last, and re-check it.", "dm s")

# ============ 7. Decision flow: every branch of one request ============
d7 = Svg("p7", 900, 944, "Decision flow of get_recommendations: each question, what happens when the answer is no, and the error code returned")
def node(y, title, detail, cls="b", h=58):
    d7.rect(60, y, 440, h, cls); d7.text(76, y + 24, title, "h"); d7.text(76, y + 43, detail, "dm s")
def down(y1, y2, label="yes"):
    d7.line([(280, y1), (280, y2)], "lg", "g"); d7.text(290, (y1 + y2) // 2 + 4, label, "dm s")
def stop(y, title, lines, cls="br", lc="lr", m="r", label="no"):
    h = 26 + 15 * len(lines); top = y + 29 - h // 2
    d7.line([(500, y + 29), (586, y + 29)], lc, m); d7.text(543, y + 22, label, "dm s", "middle")
    d7.rect(590, top, 296, h, cls); d7.text(602, top + 18, title, "h")
    for i, t in enumerate(lines): d7.text(602, top + 34 + 15 * i, t, "s")
d7.rect(60, 10, 440, 36, "ba"); d7.text(280, 33, "The concierge calls get_recommendations", "h", "middle")
down(46, 66, "")
node(66,  "Is the sign-in token genuine and current?", "signature, issuer, audience, expiry")
node(150, "Does it carry permission to read recommendations?", "scope recommendations:read")
node(234, "Are all the words in the request ones we know?", "include, avoid, places, price")
node(318, "Can we load and understand this partner's rules?", "fetched fresh; every banned word translated")
node(402, "Is this member's record from the same partner?", "looked up by the token's subject, never by an argument")
node(514, "Remove what is not allowed or not wanted", "partner bans → member's avoid → include → places → price", "ba")
node(598, "Rank, then apply the partner's cap", "tier and past trips affect order only", "ba")
node(682, "Does the finished list pass one last check?", "nothing banned, within the cap, no duplicates")
node(766, "Return the list", "an empty list is a normal answer · says whether it was personalized", "bg")
for y1, y2 in ((124, 150), (208, 234), (292, 318), (376, 402)): down(y1, y2)
d7.line([(280, 460), (280, 514)], "lg", "g"); d7.text(290, 478, "yes", "dm s")
d7.text(290, 494, "no record, or member service down:", "s"); d7.text(290, 508, "carry on, not personalized", "s")
down(572, 598, ""); down(656, 682, ""); down(740, 766)
stop(66,  "401 Unauthorized", ["nothing runs"])
stop(150, "403 Forbidden", ["nothing runs"])
stop(234, "The caller can fix this", ["UNKNOWN_FILTER_VALUE", "UNKNOWN_LOCATION", "the error lists the valid words"], "bo", "lo", "o")
stop(318, "Fail closed: no recommendations", ["PARTNER_RULES_UNAVAILABLE", "PARTNER_RULES_INVALID", "PARTNER_TERM_UNMAPPED"])
stop(402, "Fail closed: no recommendations", ["MEMBER_PARTNER_MISMATCH"])
stop(682, "Fail closed: this would be our bug", ["RECOMMENDATION_SAFETY_CHECK_FAILED"])
d7.rect(60, 856, 826, 74, "b ds")
d7.text(76, 878, "How to read it", "h")
d7.text(76, 898, "Green goes on. Red stops with no recommendations and a stable code. Orange is a mistake the caller can fix and retry.", "dm s")
d7.text(76, 916, "Badly formed input (too many values, odd characters, impossible price) is also refused at the third question.", "dm s")

# ============ 8. Code walkthrough: which classes a request passes through ============
d8 = Svg("p8", 900, 962, "Code walkthrough of one request: where it arrives, which class does what, and the lines where the important decisions are made")
def klass(x, y, w, name, file, does, cls="b", n=None, h=60):
    d8.rect(x, y, w, h, cls)
    tx = x + 12
    if n: d8.badge(x + 20, y + 20, n, ORANGE if cls == "bo" else BLUE); tx = x + 38
    d8.text(tx, y + 24, name, "h"); d8.text(x + w - 10, y + 24, file, "dm s", "end"); d8.text(x + 12, y + 47, does, "dm s")
def code(y, title, lines, from_x, at):
    h = 28 + 16 * len(lines)
    d8.line([(from_x, at), (456, at)], "l ds")
    d8.rect(456, y, 430, h, "b"); d8.text(468, y + 18, title, "h s")
    for i, t in enumerate(lines): d8.text(468, y + 36 + 16 * i, t, "mono")
d8.rect(30, 10, 400, 36, "ba"); d8.text(230, 33, "POST /mcp  ·  tool call + bearer token", "h", "middle")
d8.line([(230, 46), (230, 66)], "l", "a")
klass(30, 66, 400, "The front door", "Program.cs", "token and scope are checked before any of our code (401 / 403)")
code(66, "the gate", ['app.MapMcp("/mcp").RequireAuthorization(ReadPolicy);'], 430, 96)
d8.line([(230, 126), (230, 156)], "l", "a")
klass(30, 156, 400, "RecommendationTools", "Tools/", "the conductor: checks input shape, calls 1 to 5, shapes replies", "ba")
# the conductor calls these in order
d8.line([(52, 216), (52, 620)], "l")
for y in (270, 356, 442, 528, 620): d8.line([(52, y), (76, y)], "l", "a")
klass(80, 240, 350, "CallerAccessor", "Auth/", "who is calling: only ever from the token", "bo", 1)
code(240, "the partner comes from OUR config, not the token's say-so", ["Issuers.FirstOrDefault(i => i.Issuer == iss)"], 430, 270)
klass(80, 326, 350, "RequestResolver", "Intake/Request/", "the model's words -> our vocabulary and places", "bo", 2)
code(326, "an unknown word teaches; it is never guessed", ["if (unknown.Count > 0) throw ...;", "    // all unknown names are listed back"], 430, 356)
klass(80, 412, 350, "PartnerRulesLoader", "Intake/Partner/", "fetch fresh, check, translate the partner's words", "bo", 3)
code(412, "one untranslatable ban refuses everything", ["unmapped = raw.ExcludedCategories", "    .Where(w => !byWord.ContainsKey(w))   // any -> throw"], 430, 442)
klass(80, 498, 350, "MemberContextLoader", "Intake/Member/", "tier and recent trips; service down = unpersonalized", "bo", 4)
code(498, "the wrong-partner check", ["if (raw.PartnerId != caller.PartnerId)", "    throw ...   // MEMBER_PARTNER_MISMATCH"], 430, 528)
klass(80, 590, 350, "RecommendationService", "Services/", "plumbing: loads the catalog, logs counts, no decisions", "b", 5)
d8.line([(102, 650), (102, 716), (126, 716)], "l", "a")
klass(130, 686, 300, "RecommendationPipeline", "Decisions/", "the heart: pure code, no database", "bo", None, 66)
code(620, "the order is the design", ["allowed = all.Where(o => !IsBanned(o, partner bans))", "narrowed = avoid -> include -> places -> price", "ordered  = OfferRanking.Order(narrowed, member)", "shown    = ordered.Take(cap)          // cap last", "Verify(shown, rules);                 // or show nothing"], 430, 700)
d8.line([(152, 752), (152, 848), (176, 848)], "l"); d8.line([(152, 792), (176, 792)], "l", "a"); d8.line([(160, 848), (176, 848)], "l", "a")
klass(180, 766, 250, "OfferExclusions", "Decisions/", "is anything inside it banned?", "bo", None, 58)
klass(180, 830, 250, "OfferRanking", "Decisions/", "order only; never adds an offer", "b", None, 58)
code(758, "judged by contents, never by the label", ['TermKinds.Component => offer.Components.Contains(t.Term),', 'TermKinds.Tag       => offer.Tags.Contains(t.Term),'], 430, 792)
d8.rect(30, 894, 400, 40, "bg"); d8.text(230, 919, "RecommendationTools sends the reply", "h", "middle")
d8.text(456, 906, "Orange = a decision that matters. Any refusal along the way is", "dm s")
d8.text(456, 922, "caught by the tool: stable error code, no recommendations.", "dm s")
d8.text(30, 954, "Lines on the right are abridged from the real code.", "dm s")

# ============ 9. Cloud architecture: what runs where, and why ============
d9 = Svg("p9", 900, 1030, "Cloud architecture: a static landing page wakes three scale-to-zero container apps (bank, platform, portal); the portal calls OpenAI, which calls the platform's MCP endpoint; the reasons for each choice are listed below")
def box9(x, y, w, h, title, lines, cls="b"):
    d9.rect(x, y, w, h, cls); d9.text(x + 12, y + 20, title, "h")
    for i, t in enumerate(lines): d9.text(x + 12, y + 39 + 16 * i, t, "dm s")
box9(20, 16, 190, 74, "Visitor's browser", ["opens", "vibes.seanmchugh.dev/travel"], "ba")
box9(300, 16, 580, 74, "Landing page  ·  Azure Static Web App (free, always on)", ["asks all three apps \"are you ready?\" and unlocks the button only when they all say yes", "checks once: an open tab never keeps anything running"])
d9.line([(212, 52), (296, 52)], "l", "a")
d9.rect(20, 130, 860, 372, "pnl", 10); d9.rect(20, 130, 860, 372, "b", 10)
d9.text(866, 152, "Azure Container Apps  ·  each app: 0 to 1 copies, off after 30 idle minutes", "dm s", "end")
d9.line([(80, 90), (80, 168)], "l", "a"); d9.text(88, 116, "then signs in", "dm s")
d9.line([(190, 90), (190, 122), (360, 122), (360, 168)], "l", "a"); d9.text(275, 116, "and chats", "dm s", "middle")
box9(40, 172, 230, 112, "travel-bank", ["sign-in + token issuer", "C# · Identity · OpenIddict", "SQLite, 0.25 vCPU"])
box9(335, 172, 230, 112, "travel-portal", ["member chat page", "keeps tokens on the server", "spending limits, 0.25 vCPU"])
box9(40, 340, 825, 146, "travel-platform  (the product)", [], "ba")
box9(56, 372, 250, 98, "platform", ["/mcp: three read-only tools", "the only part with an address", "0.3 vCPU"])
box9(380, 372, 220, 98, "partnerconfig", ["sidecar: localhost only", "mock partner rules", "0.1 vCPU"])
box9(628, 372, 220, 98, "memberdata", ["sidecar: localhost only", "mock member history", "0.1 vCPU"])
d9.line([(310, 410), (376, 410)], "l", "a"); d9.line([(310, 450), (340, 450), (340, 478), (738, 478), (738, 472)], "l", "a")
box9(630, 172, 235, 112, "OpenAI  (outside Azure)", ["the concierge model", "given our /mcp address", "and the member's token"], "bo")
d9.line([(335, 212), (274, 212)], "lb", "b"); d9.text(303, 204, "sign in", "dm s", "middle")
d9.line([(567, 212), (626, 212)], "lo", "o"); d9.text(597, 204, "1 ask", "dm s", "middle")
d9.line([(747, 286), (747, 312), (200, 312), (200, 368)], "lo", "o"); d9.text(470, 305, "2  OpenAI calls the tool: public HTTPS + member's 10-minute read-only token", "dm s", "middle")
d9.line([(150, 340), (150, 288)], "lg ds", "g"); d9.text(160, 332, "fetches public keys", "dm s")
box9(20, 520, 420, 56, "GitHub container registry (free, private)", ["images built and pushed by tools/deploy.py"])
box9(460, 520, 420, 56, "Azure secrets", ["OpenAI key, portal client secret: never in the repo"])
box9(20, 584, 420, 72, "Blob storage: saved test cases (private)", ["written only when Save is pressed; the portal signs in", "as itself and can reach this one container only"])
box9(460, 584, 420, 72, "Blob storage: local events (private)", ["files from the events job, run by hand (tools/refresh_events.sh);", "the platform reads them when it wakes, read-only"])
d9.text(20, 692, "Why it is built this way", "h")
why = [
 ("Costs nothing idle", "Apps scale to zero; the static page is free. Hosting stays inside Azure's monthly free grant. Model calls are the one paid part."),
 ("Same pattern as vibes", "Static page in front, containers behind, a loading screen to cover the cold start. Already proven on the other apps."),
 ("Three apps", "Bank, portal and platform would belong to different parties, so each has its own address and tokens cross a real boundary."),
 ("Mocks as sidecars", "Stand-ins for internal services should not be reachable from the internet. Inside one app they share a private network."),
 ("Public /mcp", "OpenAI's servers must reach the tool. It is safe to expose because every call needs a bank-signed token with the right scope."),
 ("Disposable data", "SQLite on temporary disk reseeds on every wake: the public demo cleans itself. New sign-ups are lost; production would not do this."),
 ("30 minutes, not 5", "Sign-ins live in memory. A short nap would sign a visitor out while they read. Longer awake = more of the free grant used."),
 ("Demo, not proposal", "This hosting and OpenAI stand in for the partner's concierge. They are not part of the proposed production design."),
]
y = 706
for title, text in why:
    words, lines = text.split(), [""]
    for w in words:
        if len(lines[-1]) + len(w) > 92: lines.append("")
        lines[-1] = (lines[-1] + " " + w).strip()
    h = 14 + 16 * len(lines)
    d9.rect(20, y, 860, h, "b"); d9.text(32, y + 20, title, "h s")
    for i, t in enumerate(lines): d9.text(220, y + 20 + 16 * i, t, "s")
    y += h + 8
d9.h = y + 4

# ============ 10. Local knowledge: how events and climate numbers reach the model ============
d10 = Svg("p10", 900, 640, "Data flow of local knowledge: the on-demand events job writes files to private storage, the platform imports them at start with the climate numbers, and the model reaches both through two read-only tools")
def tile(x, y, w, h, title, lines, cls="b"):
    d10.rect(x, y, w, h, cls); d10.text(x + 12, y + 22, title, "h")
    for i, t in enumerate(lines): d10.text(x + 12, y + 42 + 16 * i, t, "dm s")
d10.text(20, 20, "Weekly job (on demand here, scheduled in production)", "h")
tile(20, 32, 260, 92, "tools/refresh_events.sh", ["runs from the machine you are on", "key read from Azure at run time", "production: a weekly scheduled job"])
tile(320, 32, 260, 92, "refresh-events (platform app)", ["one search per town x week x pass", "the prompt holds only town + dates", "spend limit, retries, skips failures"])
tile(620, 32, 260, 92, "OpenAI web search", ["mini model, strict JSON answer", "kind chosen from OUR event list", "never complete: ~1 in 4 per pass"], "bo")
d10.line([(284, 78), (316, 78)], "l", "a"); d10.line([(584, 78), (616, 78)], "lo", "o")
tile(320, 168, 260, 70, "Event files", ["one JSON per town, week and pass", "raw web text: untrusted"])
d10.line([(450, 124), (450, 164)], "l", "a")
tile(320, 282, 260, 70, "Blob container travel-events", ["private; upload overwrites, never deletes"])
d10.line([(450, 238), (450, 278)], "l", "a"); d10.text(458, 262, "az upload", "dm s")
d10.text(20, 190, "Climate numbers (made once)", "h")
tile(20, 202, 260, 70, "tools/make_climate.py", ["Open-Meteo archive, 2015-2024", "monthly numbers per town"])
tile(20, 296, 260, 70, "climate-normals.json", ["committed; built into the app", "numbers only, no labels"])
d10.line([(150, 272), (150, 292)], "l", "a")
d10.rect(620, 168, 260, 330, "bg ds"); d10.text(632, 190, "Platform (cloud: reads, never writes)", "h")
tile(632, 204, 236, 70, "Import when it wakes", ["validate, drop passed windows,", "dedupe; fails soft"], "b")
tile(632, 288, 236, 64, "LocalEvents + full-text index", ["rebuilt from the files each start"], "b")
tile(632, 366, 236, 64, "LocationClimate", ["14 towns x 12 months, seeded"], "b")
d10.line([(584, 317), (606, 317), (606, 240), (628, 240)], "lb", "b"); d10.text(320, 372, "the platform reads it with its own identity, read-only", "dm s")
d10.line([(150, 366), (150, 420), (606, 420), (606, 398), (628, 398)], "l", "a"); d10.text(160, 436, "seeded at start", "dm s")
d10.line([(750, 274), (750, 284)], "l", "a")
d10.text(632, 460, "Tools: search_local_events, get_climate,", "s"); d10.text(632, 476, "get_recommendations (offers, partner rules)", "s")
d10.rect(20, 540, 560, 84, "b"); d10.text(32, 562, "The model (OpenAI), in charge of the conversation", "h")
d10.text(32, 582, "Calls the tools in any order, as often as it likes. It chooses the month, the", "dm s"); d10.text(32, 598, "words and the kinds, and decides what a number means. A wrong word is", "dm s"); d10.text(32, 614, "answered with the valid ones. Every events answer says what it covers.", "dm s")
d10.line([(580, 560), (616, 560), (616, 440), (630, 440)], "lo", "o"); d10.text(30, 530, "model to platform: read-only tool calls over MCP, same sign-in token as before", "dm s")
d10.rect(620, 520, 260, 104, "br"); d10.text(632, 542, "Honest limits", "h")
d10.text(632, 562, "Events are not exhaustive and can", "s"); d10.text(632, 578, "be stale. Their text is data, never", "s"); d10.text(632, 594, "instructions. Offers still have no", "s"); d10.text(632, 610, "dates. Climate is a ~25 km grid.", "s")

figs = [
 # 1. what runs where
 (d9, "1. What runs where, and why", "The live demo at /travel. Orange = the model's path: the portal asks OpenAI, and OpenAI calls our tools. A little under 100 separate visits a month fit in Azure's free grant, which all vibes apps share. The portal also has a developer view (saved cases, replay); it gets tokens for Alice and Bob from a test-only grant at the bank (portal secret required) and reads the platform's call traces with that same token. The local events files sit in private storage and are loaded by the platform when it wakes."),
 # 2. who signs in
 (d1, "2. Signing in: OAuth code + PKCE, the four steps", "Steps 1 to 4 are the four steps from the walkthrough; 1a, 1b, … label each arrow. Orange arrows pass through the browser, so the code and the hashed challenge are useless on their own; the secret half (V) travels only on the green server-to-server call."),
 (d2, "3. Which token is which", "Each token has one creator and one reader. The platform accepts only a bank-signed access token (and, in the local copy only, a test token). The ID token is addressed to the client, the refresh token is opaque, and the cookies never leave the bank. The developer view gets an ordinary access token for Alice or Bob without a password, through a custom grant that only the portal may use."),
 # 3. one call through the platform
 (d3, "4. One request through the platform", "Stages 1 to 2 run before any of our tool code does. Stage 5 loads the partner's rules, stage 6 looks up the member, and stage 7 applies everything. A failure in the rules, a member who belongs to another partner, or our own final check stops the request with a stable error and no recommendations; a missing or unreachable member record only costs personalization. The two local-knowledge tools share stages 1 to 3 and stop there."),
 (d7, "5. Decision flow: every branch of get_recommendations", "The whole of get_recommendations as questions. Each 'no' shows what the caller gets back."),
 # 4. where it lives in the code
 (d8, "6. Code walkthrough: where a request goes", "Read down the left for the order of calls (indented = called by the box above). The right side shows only the lines where a decision is made."),
 # 5. the data
 (d5, "7. Our data model (platform database)", "Offers are the trips we can sell. What an offer really contains is its component rows; the Category is only a label. Offers and partner translations may only use words from Terms (foreign keys): that is the catalog contract. Each partner's own words are translated into Terms by PartnerTermMaps. Locations form a tree and an offer lists every stop it makes. A new kind of component, tag, tier, place or partner word is a new row, never a new column."),
 (d6, "8. Partner config intake and normalization", "A partner's rules arrive in the partner's own words. Every banned word is translated through PartnerTermMaps into a word in Terms. If all of them map, the result is a set of canonical rules; if any word has no translation, the rules are invalid and the member gets no recommendations plus a clear error. The canonical rules then drop banned offers, apply the cap last and re-check the result."),
 (d10, "9. Local knowledge: events and climate numbers", "How a place's events and weather numbers reach the model. The events job asks a web-searching model one narrow question per town and week, and keeps the answers as files in private storage; the platform checks and loads them when it wakes, next to climate numbers built in from a one-time data file. Two read-only tools expose both. The job is run by hand in the demo on purpose: scheduled weekly it would bill every week while the project sits idle."),
 # 6. the local copy
 (d4, "10. Running it yourself: the local copy", "Four containers on one Docker network (the portal and the chat are cloud-only). Browsers reach the bank by the address written into every token; the platform reaches it by container name only to fetch public keys. The partner-config and member-data services are published on the loopback only; the platform calls both, read-only, on every request: if partner-config is down the member gets no recommendations, if member-data is down they only lose personalization. The file and database viewer is a separate static snapshot."),
 # 7. the system design, as drawn for the video
 (SystemDesign(), "11. System design: the product and its scaffolding", "The platform is the product: its /mcp endpoint, its database and the local-events files. Everything around it stands in for a system that already exists: the bank, the portal, OpenAI and the two mock services. The same drawing is used in the video, first with only the product lit. Every database here is SQLite on temporary disk, which is a demo choice."),
 # 8. the caller's identity through the code
 (CodeFlow(), "12. From the token to the partner: the caller's identity in code", "Real code, abridged, in the order it runs. Steps 1 to 3 run once at startup: the list of trusted banks is read from config, CallerAccessor is registered, and token checking is switched on. Steps 4 to 6 run on every request: the tool asks CallerAccessor who is calling, CallerAccessor reads iss from the checked token and looks it up in our own list to get the partner, and the member loader uses that partner for its safety check. A wide picture: scroll sideways on a small screen. Every code line is checked against the source when this page is published."),
 # 9. signing in, in code
 (LoginFlow(), "13. Logging in: the concierge portal and the bank, in code", "Real code, abridged, as the portal (top row) and the bank (bottom row) take turns. Boxes 1 and 2 are setup and must agree: the same client, the same redirect address, PKCE on both sides. Then box 3 sends the browser to the bank, box 4 checks the password and issues a one-time code, box 5 swaps the code for tokens, and box 6 keeps those tokens on the server and gives the browser only a cookie. ASP.NET's sign-in handler does the portal's protocol work; OpenIddict does the bank's. A wide picture: scroll sideways on a small screen. Every code line is checked against the source when this page is published."),
]
out = '<div id="diagrams" hidden>\n'
for svg, title, cap in figs:
    out += f'<h2>{esc(title)}</h2>\n<figure class="fig"><div class="dgwrap">{svg.render()}</div><figcaption>{esc(cap)}</figcaption></figure>\n'
out += "</div>\n\n"
page = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", "static", "mcptest.html"))
s = open(page, encoding="utf-8").read()
a, b = s.index('<div id="diagrams" hidden>'), s.index('<div id="files" hidden>')
open(page, "w", encoding="utf-8").write(s[:a] + out + s[b:])
print("diagrams written into", page)
