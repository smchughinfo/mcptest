#!/usr/bin/env python3
"""Code-flow picture: how the caller's identity travels from the token to the partner, drawn as real code snippets in editor colours
(VS Code Dark+, the same colours the Files tab uses) joined by arrows. For a .NET developer who wants a quick map:
    1 AuthOptions -> 2 registration -> 3 token validation   (setup, once)
    4 the tool -> 5 CallerAccessor -> 6 MemberContextLoader  (every request)
Every code line below is checked against the real source (verify(), run by tools/check_diagrams.py), so the picture cannot drift.
diagrams.py puts it on the Diagrams tab; running this file writes a 1920x1080 PNG for the video:  python3 tools/code_flow_fig.py [folder]"""
import html, os, re, sys

BG, PANEL, TAB, EDGE = "#16110d", "#1e1e1e", "#2d2d2d", "#3c3c3c"
GOLD, CREAM, GREY, BLUE = "#f0b445", "#f3e9d6", "#a79e8f", "#569cd6"
SANS = "Segoe UI, Roboto, DejaVu Sans, Arial, sans-serif"
MONO = "Cascadia Code, Consolas, DejaVu Sans Mono, monospace"
CODE_SIZE, LINE_H, MAX_CHARS = 17.5, 25, 50
PLATFORM = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "platform")

# editor colours (VS Code Dark+)
KEYWORD, CONTROL, TYPE, STRING, COMMENT, VARIABLE, METHOD, PLAIN = "#569cd6", "#c586c0", "#4ec9b0", "#ce9178", "#6a9955", "#9cdcfe", "#dcdcaa", "#d4d4d4"
KEYWORDS = {"public", "class", "var", "new", "string", "bool", "int", "async", "is", "null", "static", "true", "false"}
CONTROLS = {"if", "return", "throw", "await"}
TYPES = {"CallerAccessor", "CallerIdentity", "AuthOptions", "TrustedIssuer", "MemberContext", "PartnerRulesException", "PartnerRulesErrors",
         "RecommendationTools", "InvalidOperationException", "CancellationToken", "Task"}

# a line starting with ">>" is highlighted; a line that is just "…" stands for code left out
BOXES = [
    dict(n=1, x=40, y=100, w=560, h=323, phase="setup", file="Auth/AuthOptions.cs", sources=["Auth/AuthOptions.cs"],
         caption="each bank we trust, and the partner it stands for",
         code=["public class TrustedIssuer", "{", "    public string Issuer { get; set; } = \"\";", ">>    public string PartnerId { get; set; } = \"\";",
               "    …", "    // The partner comes from THIS config,", "    // never from a claim in the token.", "}"],
         note="This list is filled from the \"Auth\" config section."),
    dict(n=2, x=40, y=459, w=560, h=298, phase="setup", file="Startup/ServiceRegistration.cs", sources=["Startup/ServiceRegistration.cs"],
         caption="load that list, and register CallerAccessor",
         code=["builder.Services.Configure<AuthOptions>(", "    builder.Configuration.GetSection(\"Auth\"));", "…",
               "builder.Services.AddHttpContextAccessor();", ">>builder.Services.AddScoped<CallerAccessor>();"],
         note="One CallerAccessor per request."),
    dict(n=3, x=680, y=100, w=560, h=323, phase="setup", file="ServiceRegistration.cs · Program.cs", sources=["Startup/ServiceRegistration.cs", "Program.cs"],
         caption="check every token, and protect /mcp",
         code=["o.MapInboundClaims = false;", "// keep claim names as written in the token", "…", ">>ValidIssuers = auth.Issuers", ">>    .Select(i => i.Issuer).ToList(),", "…",
               "app.MapMcp(\"/mcp\").RequireAuthorization(", "    ServiceRegistration.ReadPolicy);"],
         note="A token from an unlisted issuer is refused."),
    dict(n=4, x=680, y=459, w=560, h=348, phase="request", file="Tools/RecommendationTools.cs", sources=["Tools/RecommendationTools.cs"],
         caption="the tool starts by asking: who is calling?",
         code=["public class RecommendationTools(", "    CallerAccessor caller, ...)", "…", ">>var who = caller.Current();", "var rules = await partnerRules", "    .LoadAsync(who.PartnerId, ct);",
               "var member = await members", "    .LoadAsync(who, ct);"],
         note="No tool argument can name a member or a bank."),
    dict(n=5, x=1320, y=100, w=560, h=473, phase="request", file="Auth/CallerAccessor.cs", sources=["Auth/CallerAccessor.cs"],
         caption="read iss, then look it up in our list",
         code=["public CallerIdentity Current()", "{", "    var user = http.HttpContext?.User", "        ?? throw ...;", ">>    var iss = user.FindFirst(\"iss\")?.Value;",
               "    var sub = user.FindFirst(\"sub\")?.Value;", ">>    var trusted = options.Value.Issuers", ">>        .FirstOrDefault(i => i.Issuer == iss);",
               "    if (iss is null || sub is null ||", "        trusted is null) throw ...;", "    return new CallerIdentity(iss, sub,", ">>        trusted.PartnerId);", "}"],
         note="iss = the bank. Our list maps it to a partner."),
    dict(n=6, x=1320, y=609, w=560, h=373, phase="request", file="MemberContextLoader.cs", sources=["Intake/Member/MemberContextLoader.cs"],
         caption="used next: member lookup and partner check",
         code=["public async Task<MemberContext?> LoadAsync(", "    CallerIdentity caller, CancellationToken ct)", "    raw = await source", "        .GetAsync(caller.Subject, ...);", "…",
               "    // THE WRONG-PARTNER CHECK", ">>    if (raw.PartnerId != caller.PartnerId)", "        throw new PartnerRulesException(", "        PartnerRulesErrors.MemberPartnerMismatch,"],
         note="The member must belong to that same partner."),
]

def esc(s): return html.escape(s, quote=False)

def clean(line): return line[2:] if line.startswith(">>") else line

def verify(boxes=None, base=PLATFORM):
    """Returns a list of problems: every code line must be real code (whitespace aside), so the picture cannot drift from the source."""
    problems = []
    squash = lambda s: re.sub(r"\s+", "", s)
    for b in (BOXES if boxes is None else boxes):
        text = ""
        for src in b["sources"]:
            with open(os.path.join(base, src), encoding="utf-8") as f: text += squash(f.read())
        for line in b["code"]:
            line = clean(line)
            if line.strip() == "…": continue
            if len(line) > MAX_CHARS: problems.append(f"box {b['n']}: line too long for the picture ({len(line)}): {line.strip()}")
            for piece in re.sub(r"^\s*//+", "", line).split("..."):
                if squash(piece) and squash(piece) not in text: problems.append(f"box {b['n']}: not found in {b['sources']}: {line.strip()}")
    return problems

def tokens(line):
    """Splits one code line into (text, colour) pieces, like an editor would."""
    out, i = [], 0
    pat = re.compile(r'//.*|"(?:[^"\\]|\\.)*"|\.\.\.|[A-Za-z_]\w*|\s+|.')
    prev = ""
    for m in pat.finditer(line):
        t = m.group(0)
        if t.startswith("//"): c = COMMENT
        elif t.startswith('"'): c = STRING
        elif t == "...": c = GREY
        elif re.match(r"[A-Za-z_]", t):
            rest = line[m.end():]
            if t in KEYWORDS: c = KEYWORD
            elif t in CONTROLS: c = CONTROL
            elif prev == ".": c = METHOD if rest.startswith(("(", "<")) else VARIABLE
            elif t in TYPES: c = TYPE
            elif rest.startswith(("(", "<")): c = METHOD
            else: c = VARIABLE
        else: c = PLAIN
        if not t.isspace(): prev = t
        out.append((t, c))
    return out

def code_line(x, y, raw, hl):
    if raw.strip() == "…": return f'<text x="{x}" y="{y}" font-size="{CODE_SIZE}" fill="{GREY}" style="white-space:pre">{" " * (len(raw) - len(raw.lstrip()))}…</text>'
    spans = "".join(f'<tspan fill="{c}">{esc(t)}</tspan>' for t, c in tokens(raw))
    return f'<text x="{x}" y="{y}" font-size="{CODE_SIZE}" style="white-space:pre">{spans}</text>'

def box(b):
    x, y, w, h = b["x"], b["y"], b["w"], b["h"]
    chip, chip_c = b.get("chip") or (("SETUP", BLUE) if b["phase"] == "setup" else ("EVERY REQUEST", GOLD))
    s = [f'<rect x="{x}" y="{y}" width="{w}" height="{h}" rx="12" fill="{PANEL}" stroke="{EDGE}" stroke-width="2"/>',
         f'<path d="M{x},{y + 12} a12,12 0 0 1 12,-12 H{x + w - 12} a12,12 0 0 1 12,12 V{y + 36} H{x} Z" fill="{TAB}"/>',
         f'<rect x="{x}" y="{y + 34}" width="{w}" height="3" fill="{chip_c}"/>',
         f'<circle cx="{x + 24}" cy="{y + 19}" r="13" fill="{BG}" stroke="{GOLD}" stroke-width="2.5"/>',
         f'<text x="{x + 24}" y="{y + 25}" font-size="17" font-weight="700" fill="{CREAM}" text-anchor="middle" font-family="{SANS}">{b["n"]}</text>',
         f'<text x="{x + 48}" y="{y + 25}" font-size="19" fill="{CREAM}" font-family="{MONO}">{esc(b["file"])}</text>',
         f'<text x="{x + w - 16}" y="{y + 25}" font-size="14" font-weight="700" fill="{chip_c}" text-anchor="end" font-family="{SANS}" letter-spacing="1.5">{chip}</text>',
         f'<text x="{x + 20}" y="{y + 68}" font-size="21" fill="{CREAM}" font-family="{SANS}">{esc(b["caption"])}</text>']
    top = y + 96
    for i, raw in enumerate(b["code"]):
        yy = top + i * LINE_H
        if raw.startswith(">>"):
            s.append(f'<rect x="{x + 8}" y="{yy - 18}" width="{w - 16}" height="{LINE_H}" fill="{GOLD}" fill-opacity="0.17"/><rect x="{x + 8}" y="{yy - 18}" width="4" height="{LINE_H}" fill="{GOLD}"/>')
        s.append(code_line(x + 22, yy, clean(raw), raw.startswith(">>")))
    s.append(f'<text x="{x + 20}" y="{y + h - 20}" font-size="19" fill="{GOLD}" font-family="{SANS}">➜ {esc(b["note"])}</text>')
    return "".join(s)

def arrow(pts):
    p = " ".join(f"{a},{b}" for a, b in pts)
    return f'<polyline points="{p}" fill="none" stroke="{GOLD}" stroke-width="4" stroke-linejoin="round" marker-end="url(#cf)"/>'

def svg():
    a = [arrow([(320, 424), (320, 456)]),                                   # 1 -> 2
         arrow([(602, 608), (640, 608), (640, 261), (676, 261)]),          # 2 -> 3
         arrow([(960, 424), (960, 456)]),                                   # 3 -> 4
         arrow([(1242, 633), (1280, 633), (1280, 336), (1316, 336)]),      # 4 -> 5
         arrow([(1600, 575), (1600, 606)])]                                 # 5 -> 6
    card = (f'<rect x="40" y="850" width="1200" height="150" rx="12" fill="{GOLD}" fill-opacity="0.10" stroke="{GOLD}" stroke-width="3"/>'
            f'<text x="68" y="896" font-size="30" font-weight="700" fill="{GOLD}" font-family="{SANS}">Is iss our partner?</text>'
            f'<text x="68" y="936" font-size="25" fill="{CREAM}" font-family="{SANS}">Not directly. iss is the address of whoever signed the token: the bank.</text>'
            f'<text x="68" y="970" font-size="25" fill="{CREAM}" font-family="{SANS}">We look it up in our own list (1). The PartnerId stored beside it is the partner.</text>')
    return (f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1920 1080" style="display:block;width:100%;min-width:1300px;height:auto" role="img" '
            f'aria-label="Code flow: the trusted-issuer list is configured and registered at startup; at request time the tool asks CallerAccessor who is calling, which reads iss from the validated token and looks it up in that list to get the partner; MemberContextLoader then checks the member belongs to the same partner">'
            f'<defs><marker id="cf" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="11" markerHeight="11" orient="auto" markerUnits="userSpaceOnUse"><path d="M0,0 L10,5 L0,10 z" fill="{GOLD}"/></marker></defs>'
            f'<rect width="1920" height="1080" fill="{BG}"/>'
            f'<text x="40" y="62" font-size="38" font-weight="700" fill="{CREAM}" font-family="{SANS}">From the token to the partner: following the caller\'s identity through the code</text>'
            + "".join(box(b) for b in BOXES) + "".join(a) + card +
            f'<text x="40" y="1048" font-size="19" fill="{GREY}" font-family="{SANS}">Code is abridged: … marks lines left out. Every line shown is checked against the real source.</text></svg>')

class Figure:
    """What diagrams.py expects: something with render()."""
    def render(self): return svg()

def export(folder):
    from playwright.sync_api import sync_playwright
    os.makedirs(folder, exist_ok=True)
    path = os.path.join(folder, "token_to_partner.png")
    with sync_playwright() as p:
        b = p.chromium.launch(); page = b.new_page(viewport={"width": 1920, "height": 1080})
        page.set_content(f'<body style="margin:0;background:{BG}">{svg()}</body>'); page.screenshot(path=path); b.close()
    print("wrote", path)

if __name__ == "__main__":
    bad = verify()
    if bad: print("\n".join(bad)); sys.exit(1)
    export(sys.argv[1] if len(sys.argv) > 1 else "/mnt/c/Users/seanm/Desktop/mcptest-video")
