#!/usr/bin/env python3
"""Generates the four inline-SVG diagrams for the /mcptest Diagrams tab and writes them into static/mcptest.html
(between the '<div id="diagrams" hidden>' block and '<div id="files" hidden>'). Edit coordinates/text here, run
`python3 tools/diagrams.py`, then publish. Styles for the SVG classes live in the page's CSS (all scoped to .dg)."""
import html, os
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
d1 = Svg("p1", 900, 790, "Sequence of the OAuth authorization code flow with PKCE between browser, client app, bank and platform API")
lanes = [("Browser", "the user", 110), ("Client app", "test CLI now, portal later", 330), ("Bank", "OpenIddict server", 570), ("Platform API", "MCP + token check", 790)]
for name, sub, x in lanes:
    d1.rect(x - 78, 8, 156, 46, "b")
    d1.text(x, 28, name, "h", "middle"); d1.text(x, 45, sub, "dm s", "middle")
    d1.line([(x, 54), (x, 748)], "life")
X = {n: x for n, _, x in lanes}
def arrow(y, a, b, label, detail, c, dashed=False):
    x1, x2 = X[a], X[b]; s = 5 if x2 > x1 else -5
    cls, m = COL[c]
    d1.line([(x1 + s, y), (x2 - s, y)], cls + (" ds" if dashed else ""), c)
    mid = (x1 + x2) // 2
    d1.text(mid, y - 7, label, "", "middle")
    if detail: d1.text(mid, y + 15, detail, "dm s", "middle")
def note(lane, y, lines, w=200, left=None):
    h = 10 + 15 * len(lines)
    x0 = X[lane] - w // 2 if left is None else left
    d1.rect(x0, y, w, h, "b")
    for i, t in enumerate(lines): d1.text(x0 + w // 2, y + 17 + 15 * i, t, "s", "middle")
note("Client app", 64, ["makes a random secret V (code_verifier)"], 244)
arrow(124, "Client app", "Browser", "302: go log in at the bank", "code_challenge = hash(V) · state", "o"); d1.badge(24, 124, 1)
arrow(182, "Browser", "Bank", "GET /connect/authorize?…", "no bank session yet", "o")
arrow(240, "Bank", "Browser", "302 → /login", "authorize URL kept as returnUrl", "o")
arrow(298, "Browser", "Bank", "POST /login", "the password goes only to the bank", "o")
arrow(356, "Bank", "Browser", "302 → client /callback", "?code=C & state", "o"); d1.badge(24, 356, 2)
arrow(414, "Browser", "Client app", "GET /callback?code=C&state", "client checks state matches", "o")
arrow(484, "Client app", "Bank", "POST /connect/token", "code=C + code_verifier=V", "g"); d1.badge(24, 484, 3, GREEN)
note("Bank", 508, ["hash(V) = the stored challenge?", "C unused, not expired?"], 214)
arrow(590, "Bank", "Client app", "200: three tokens", "access (JWT) · id · refresh", "g"); d1.badge(24, 590, 4, GREEN)
arrow(654, "Client app", "Platform API", "POST /mcp", "Authorization: Bearer <access token>", "b")
note("Platform API", 676, ["checks signature (bank's public key),", "iss, aud, exp, scope"], 236, left=652)
arrow(742, "Platform API", "Client app", "recommendations", "", "b", True)
ly = 776
for x, c, t in ((20, "lo", "via the browser: visible, so useless alone"), (330, "lg", "direct, server to server"), (580, "lb", "API call carrying the token")):
    d1.line([(x, ly), (x + 30, ly)], c); d1.text(x + 38, ly + 4, t, "dm s")
d1.h = 792

# ============ 2. Which token is which ============
d2 = Svg("p2", 900, 436, "Each token's creator, reader and whether the platform accepts it")
for x, t in ((20, "Made by"), (190, "Token"), (520, "Read by"), (715, "If sent to the platform")):
    d2.text(x, 22, t, "dm s h")
rows = [("Session cookie", "HttpOnly · ends with the browser", "cookie header", "n", "n/a", "never sent to the platform"),
        ("Anti-forgery token", "hidden field + cookie · per form", "form field", "n", "n/a", "never sent to the platform"),
        ("Refresh token", "opaque · 1 day", "refresh grant", "r", "✗ 401", "not meant for the API"),
        ("ID token (JWT)", "5 min · aud = the client app", "who logged in", "r", "✗ 401", "aud is the client's"),
        ("Access token (JWT)", "10 min · aud = travel-api", "Bearer header", "g", "✓ accepted", "bank-signed, right aud"),
        ("Dev token (JWT)", "10 min · test helper only", "Bearer header", "g", "✓ accepted", "dev issuer only")]
y0, pitch = 40, 64
d2.rect(20, y0, 130, 4 * pitch + 48, "ba"); d2.text(85, y0 + 130, "Bank", "h", "middle"); d2.text(85, y0 + 148, "OpenIddict +", "dm s", "middle"); d2.text(85, y0 + 163, "Identity", "dm s", "middle")
d2.rect(20, y0 + 5 * pitch, 130, 48, "bo"); d2.text(85, y0 + 5 * pitch + 21, "mint-token", "h", "middle"); d2.text(85, y0 + 5 * pitch + 38, "in the platform", "dm s", "middle")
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
d3 = Svg("p3", 900, 640, "Pipeline a request to the platform's /mcp endpoint passes through, with the points where it is rejected")
def stage(y, n, title, detail, file, h=62):
    d3.rect(20, y, 520, h, "b"); d3.badge(44, y + 31, n)
    d3.text(66, y + 27, title, "h"); d3.text(66, y + 46, detail, "dm s")
    d3.text(530, y + 16, file, "dm s", "end")
d3.rect(20, 14, 520, 40, "ba"); d3.text(40, 38, "POST /mcp  ·  Authorization: Bearer <access token>", "h")
stage(84, 1, "Validate the token (JwtBearer)", "signature · issuer · audience · expiry · RS256 only", "ServiceRegistration.cs")
stage(176, 2, "Check the scope (authorization policy)", "scope claim contains recommendations:read", "ServiceRegistration.cs")
stage(268, 3, "The tool receives the call (stateless MCP)", "validate arguments: ≤ 10 categories, price 1–100000", "RecommendationTools.cs")
stage(360, 4, "Work out who is calling", "(iss, sub) from the token · partner looked up in OUR config", "CallerAccessor.cs")
stage(452, 5, "Recommend", "empty profile if new · narrow by preferences · log partner + hashed member", "RecommendationService.cs")
d3.rect(20, 544, 520, 40, "bg"); d3.text(40, 568, "200 · recommendations as JSON", "h"); d3.text(530, 568, "partner rules go here in the next step", "dm s", "end")
for (y1, y2, t) in ((54, 84, "request"), (146, 176, "token valid"), (238, 268, "scope ok"), (330, 360, "arguments ok"), (422, 452, "identity"), (514, 544, "result")):
    d3.line([(300, y1), (300, y2)], "l", "a"); d3.text(312, (y1 + y2) // 2 + 4, t, "dm s")
def exit_(y, h, title, detail, cls, lc, m, sy):
    d3.line([(540, sy), (620, sy)], lc, m); d3.text(580, sy - 7, "fails", "dm s", "middle")
    d3.rect(620, y, 260, h, cls); d3.text(634, y + 22, title, "h"); d3.text(634, y + 40, detail, "dm s")
exit_(90, 50, "401 Unauthorized", "no, bad, or expired token", "br", "lr", "r", 115)
exit_(182, 50, "403 Forbidden", "valid token, wrong scope", "bo", "lo", "o", 207)
exit_(274, 50, "tool error (isError)", "the call ran; input was rejected", "bo", "lo", "o", 299)
d3.text(620, 38, "/health skips all of this (no token needed)", "dm s")
d3.text(620, 158, "keys: the bank's public keys, cached", "dm s"); d3.text(620, 172, "from /.well-known/jwks (no bank call per request)", "dm s")
d3.text(620, 384, "partner = our config's entry for iss,", "dm s"); d3.text(620, 398, "never a claim written inside the token.", "dm s")
d3.text(620, 476, "logs hold the partner and a short hash of", "dm s"); d3.text(620, 490, "the member: never the token or raw subject.", "dm s")
d3.text(620, 292 + 52, "No memberId / bankId argument exists to be spoofed.", "dm s") if False else None

# ============ 4. System map ============
d4 = Svg("p4", 900, 486, "Containers, ports, volumes and network paths of the bank and platform, and how the file viewer relates")
d4.rect(20, 132, 170, 92, "b"); d4.text(105, 160, "Browser / client", "h", "middle"); d4.text(105, 180, "your laptop over the VPN,", "dm s", "middle"); d4.text(105, 195, "or the test scripts", "dm s", "middle")
d4.rect(240, 14, 650, 352, "b"); d4.text(256, 36, "Windows desktop · 192.168.0.100", "h")
d4.text(256, 54, "firewall: only the home LAN and VPN subnets may connect", "dm s")
d4.rect(280, 70, 590, 286, "b ds"); d4.text(296, 90, "Docker network (mcptest_default)", "dm s")
d4.rect(310, 120, 190, 84, "bg"); d4.text(405, 148, "bank", "h", "middle"); d4.text(405, 166, "ASP.NET Identity + OpenIddict", "dm s", "middle"); d4.text(405, 183, "host :5080 → container :8080", "dm s", "middle")
d4.rect(680, 120, 190, 84, "ba"); d4.text(775, 148, "platform", "h", "middle"); d4.text(775, 166, "MCP tool + JWT validation", "dm s", "middle"); d4.text(775, 183, "host :5090 → container :8080", "dm s", "middle")
d4.rect(310, 270, 190, 70, "b"); d4.text(405, 294, "volume bank-data", "h", "middle"); d4.text(405, 312, "bank.db · keys/ (signing key)", "dm s", "middle"); d4.text(405, 328, "SQLite, WAL mode", "dm s", "middle")
d4.rect(680, 270, 190, 70, "b"); d4.text(775, 294, "volume platform-data", "h", "middle"); d4.text(775, 312, "platform.db · dev-keys/", "dm s", "middle"); d4.text(775, 328, "SQLite, WAL mode", "dm s", "middle")
d4.line([(405, 204), (405, 270)], "life"); d4.line([(775, 204), (775, 270)], "life")
d4.line([(190, 150), (306, 150)], "lg", "g"); d4.text(248, 130, "login, authorize,", "s", "middle"); d4.text(248, 143, "token: HTTP", "s", "middle")
d4.line([(190, 205), (250, 205), (250, 236), (775, 236), (775, 208)], "lb", "b"); d4.text(560, 230, "POST /mcp  +  Authorization: Bearer <access token>", "", "middle")
d4.line([(676, 162), (504, 162)], "lb ds", "b")
d4.text(590, 142, "GET /.well-known/jwks", "s", "middle"); d4.text(590, 180, "via bank:8080", "dm s", "middle"); d4.text(590, 193, "public keys, cached", "dm s", "middle")
d4.rect(20, 392, 440, 74, "b ds"); d4.text(34, 414, "Two names for the bank", "h")
d4.text(34, 433, "Browsers use http://192.168.0.100:5080/. That exact string is", "dm s"); d4.text(34, 448, "the \"iss\" in every token. The platform reaches the same bank", "dm s"); d4.text(34, 463, "as bank:8080, only to fetch keys. The two never get mixed up.", "dm s")
d4.rect(560, 410, 330, 56, "b ds"); d4.text(575, 432, "vibes.seanmchugh.dev/mcptest", "h"); d4.text(575, 450, "static snapshot, not part of the runtime", "dm s")
d4.line([(775, 366), (775, 410)], "l ds", "a"); d4.text(763, 392, "publish.sh: file and DB copies", "dm s", "end")

figs = [
 (d1, "OAuth code + PKCE: the four steps", "The four steps from the walkthrough (badges 1–4). Orange arrows pass through the browser, so the code and the hashed challenge are useless on their own; the secret half (V) travels only on the green server-to-server call."),
 (d2, "Which token is which", "Each token has one creator and one reader. The platform accepts only a bank-signed access token (and the dev token, in tests). The ID token is addressed to the client, the refresh token is opaque, and the cookies never leave the bank."),
 (d3, "One request through the platform", "Steps 1 to 2 run before any of our tool code does. The platform never calls the bank per request: it verifies signatures against cached public keys."),
 (d4, "System map", "Two containers on one Docker network. Browsers reach the bank by its LAN address; the platform reaches it by container name only to fetch public keys. The file and database viewer is a separate static snapshot."),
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
