#!/usr/bin/env python3
"""Video slide: a classic query interface versus an empowered agent, row by row, in the same dark and gold look as the other graphs.
Three design variants of the same content (pick one):
  v1 "pairs":  each row has its own rich accent colour, shared by the classic cell and its agent cell
  v2 "bands":  coloured header bands, numbered badges, and a warm glow around the agent cards
  v3 "spine":  a centre spine of numbered nodes with a topic under each, classic cards left, agent cards right
Writes 1920x1080 PNGs for the video editor:  python3 tools/comparison_fig.py [output folder]
Not on the Diagrams tab: it is an argument, not documentation of the code."""
import html, os, sys, textwrap

BG, GOLD, CREAM, GREY, RED, GREEN = "#16110d", "#f0b445", "#f3e9d6", "#a79e8f", "#d9534f", "#3fae5a"
CORAL, TEAL, VIOLET, SKY = "#ef6a4c", "#25b6a2", "#8e6bdb", "#3d9be9"
ACCENTS = [GOLD, CORAL, TEAL, VIOLET, SKY]
SANS = "Segoe UI, Roboto, DejaVu Sans, Arial, sans-serif"
def esc(s): return html.escape(s, quote=False)

# (topic, classic text, agent text, tags)
ROWS = [
    ("Keywords", "The agent must know the exact keyword for every kind of event", "The agent searches by keywords and picks its own", None),
    ("Intent", "The agent is little more than autocomplete", "The agent combines the conversation, our events database and climate numbers to tailor offers", None),
    ("\"Warm\"", "\"Warm\" is a coded rule: one number for every trip", "The tool returns numbers; the agent decides what \"warm\" means for this trip", None),
    ("No match", "No match: an empty result and a dead end", "No match: the agent widens the search or offers a trade-off", None),
    ("Next year", "A constrained interface is obsolete the day a better agent arrives", "Better agents make the system better", (("ANTIPATTERN", RED), ("PATTERN", GREEN))),
]
TOP, PITCH, H = 215, 156, 130

def t(x, y, s, size, fill=CREAM, weight=400, anchor="start", opacity=1, spacing=0):
    op = f' fill-opacity="{opacity}"' if opacity != 1 else ""
    ls = f' letter-spacing="{spacing}"' if spacing else ""
    return f'<text x="{x}" y="{y}" font-size="{size}" font-weight="{weight}" fill="{fill}"{op} text-anchor="{anchor}"{ls}>{esc(s)}</text>'

def wrapped(x, y, w, h, s, size, fill=CREAM, weight=400, opacity=1):
    """Text broken into balanced lines that fit the width (shrinking a little if it would need more than two lines), centred vertically in a box of height h."""
    factor = 0.62 if weight >= 600 else 0.56
    while True:
        lines = textwrap.wrap(s, width=max(10, int(w / (size * factor))))
        if len(lines) > 1:                                          # even out the line lengths so a single word is never left alone (never adding a line)
            even = textwrap.wrap(s, width=min(max(10, int(w / (size * factor))), -(-len(s) // len(lines)) + 6))
            if len(even) <= len(lines): lines = even
        if len(lines) <= 2 or size <= 24: break
        size -= 1
    top = y + (h - 1.3 * size * len(lines)) / 2 + size * 0.95
    return "".join(t(x, top + i * 1.3 * size, ln, size, fill, weight, opacity=opacity) for i, ln in enumerate(lines))

def pill(x, y, label, color):   # right-aligned at x
    w = 22 + 13.5 * len(label)
    return f'<rect x="{x - w}" y="{y}" width="{w}" height="30" rx="15" fill="{color}"/>' + t(x - w / 2, y + 21, label, 16, "#ffffff", 800, "middle", spacing=1.5)

def wrap_svg(body, defs=""):
    return (f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1920 1080" style="display:block;width:100%;height:auto;font-family:{SANS}" role="img" '
            f'aria-label="A classic query interface compared with an empowered agent, row by row">'
            f'<defs>{defs}<marker id="ar" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="11" markerHeight="11" orient="auto" markerUnits="userSpaceOnUse"><path d="M0,0 L10,5 L0,10 z" fill="{GOLD}"/></marker></defs>'
            f'<rect width="1920" height="1080" fill="{BG}"/>{body}</svg>')

# ---------- v1: colour-coded pairs ----------
def v1():
    L, R, W = 60, 990, 870
    o = [t(L, 105, "CLASSIC QUERY", 34, RED, 700, spacing=3), t(L, 148, "limited and deterministic", 24, GREY),
         t(R, 105, "EMPOWERED AGENT", 34, GOLD, 700, spacing=3), t(R, 148, "open-ended, reasoning in real time", 24, GOLD)]
    for i, (topic, left, right, tags) in enumerate(ROWS):
        y, c = TOP + i * PITCH, ACCENTS[i]
        o.append(f'<rect x="{L}" y="{y}" width="{W}" height="{H}" rx="16" fill="{c}" fill-opacity="0.05" stroke="{c}" stroke-opacity="0.6" stroke-width="3" stroke-dasharray="12 9"/>'
                 f'<rect x="{L}" y="{y + 14}" width="8" height="{H - 28}" rx="4" fill="{c}" fill-opacity="0.7"/>')
        o.append(wrapped(L + 36, y, W - 70, H, left, 30, CREAM, 400, 0.85))
        o.append(f'<polyline points="{L + W + 10},{y + H / 2} {R - 12},{y + H / 2}" fill="none" stroke="{c}" stroke-width="5" marker-end="url(#ar)"/>')
        o.append(f'<rect x="{R}" y="{y}" width="{W}" height="{H}" rx="16" fill="{c}" fill-opacity="0.16" stroke="{c}" stroke-width="3.5"/>'
                 f'<rect x="{R}" y="{y + 14}" width="10" height="{H - 28}" rx="5" fill="{c}"/>')
        o.append(wrapped(R + 38, y, W - 72, H, right, 30, CREAM, 600))
        if tags: o.append(pill(L + W - 22, y + H - 42, *tags[0])); o.append(pill(R + W - 22, y + H - 42, *tags[1]))
    return wrap_svg("".join(o))

# ---------- v2: header bands, badges, glow ----------
def v2():
    L, R, W = 60, 990, 870
    defs = ('<linearGradient id="bandR" x1="0" x2="1"><stop offset="0" stop-color="#a8322d"/><stop offset="1" stop-color="#d9534f"/></linearGradient>'
            '<linearGradient id="bandG" x1="0" x2="1"><stop offset="0" stop-color="#e09a22"/><stop offset="1" stop-color="#f6c85a"/></linearGradient>'
            '<linearGradient id="cardG" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#4a3411"/><stop offset="1" stop-color="#2a1d0a"/></linearGradient>'
            '<linearGradient id="cardR" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#2d211c"/><stop offset="1" stop-color="#1f1815"/></linearGradient>'
            '<filter id="glow" x="-10%" y="-30%" width="120%" height="160%"><feGaussianBlur stdDeviation="10"/></filter>')
    o = [f'<rect x="{L}" y="48" width="{W}" height="86" rx="16" fill="url(#bandR)"/>', t(L + 34, 100, "CLASSIC QUERY", 38, "#ffffff", 800, spacing=3), t(L + W - 30, 100, "limited, deterministic", 24, "#ffffff", 400, "end", 0.9),
         f'<rect x="{R}" y="48" width="{W}" height="86" rx="16" fill="url(#bandG)"/>', t(R + 34, 100, "EMPOWERED AGENT", 38, "#2a1d0a", 800, spacing=3), t(R + W - 30, 100, "open-ended, real time", 24, "#2a1d0a", 600, "end")]
    for i, (topic, left, right, tags) in enumerate(ROWS):
        y = TOP - 10 + i * PITCH
        o.append(f'<rect x="{R}" y="{y}" width="{W}" height="{H}" rx="16" fill="{GOLD}" fill-opacity="0.38" filter="url(#glow)"/>')
        o.append(f'<rect x="{L}" y="{y}" width="{W}" height="{H}" rx="16" fill="url(#cardR)" stroke="{RED}" stroke-opacity="0.7" stroke-width="2.5"/>'
                 f'<circle cx="{L + 52}" cy="{y + H / 2}" r="26" fill="#b23f3a"/>' + t(L + 52, y + H / 2 + 10, str(i + 1), 28, "#ffffff", 800, "middle"))
        o.append(wrapped(L + 100, y, W - 130, H, left, 29, CREAM, 400, 0.9))
        o.append(f'<polyline points="{L + W + 10},{y + H / 2} {R - 12},{y + H / 2}" fill="none" stroke="{GOLD}" stroke-width="5" marker-end="url(#ar)"/>')
        o.append(f'<rect x="{R}" y="{y}" width="{W}" height="{H}" rx="16" fill="url(#cardG)" stroke="{GOLD}" stroke-width="3"/>'
                 f'<circle cx="{R + 52}" cy="{y + H / 2}" r="26" fill="{GOLD}"/>' + t(R + 52, y + H / 2 + 10, str(i + 1), 28, "#2a1d0a", 800, "middle"))
        o.append(wrapped(R + 100, y, W - 130, H, right, 29, CREAM, 600))
        if tags: o.append(pill(L + W - 22, y + H - 42, *tags[0])); o.append(pill(R + W - 22, y + H - 42, *tags[1]))
    return wrap_svg("".join(o), defs)

# ---------- v3: centre spine ----------
def v3():
    LX, RX, CW, CX = 60, 1120, 740, 960
    defs = '<linearGradient id="spine" x1="0" y1="0" x2="0" y2="1">' + "".join(f'<stop offset="{k / 4}" stop-color="{c}"/>' for k, c in enumerate(ACCENTS)) + "</linearGradient>"
    o = [t(LX, 100, "CLASSIC QUERY", 40, RED, 800, spacing=3), t(LX, 142, "limited and deterministic", 24, GREY),
         t(RX + CW, 100, "EMPOWERED AGENT", 40, GOLD, 800, "end", spacing=3), t(RX + CW, 142, "open-ended, reasoning in real time", 24, GOLD, 400, "end"),
         t(CX, 112, "vs", 34, GREY, 700, "middle")]
    o.append(f'<rect x="{CX - 4}" y="{TOP + H / 2}" width="8" height="{4 * PITCH}" rx="4" fill="url(#spine)"/>')
    for i, (topic, left, right, tags) in enumerate(ROWS):
        y, c = TOP + i * PITCH, ACCENTS[i]
        o.append(f'<rect x="{LX}" y="{y}" width="{CW}" height="{H}" rx="16" fill="#ffffff" fill-opacity="0.05" stroke="{RED}" stroke-opacity="0.65" stroke-width="2.5" stroke-dasharray="12 9"/>')
        o.append(wrapped(LX + 30, y, CW - 60, H, left, 29, CREAM, 400, 0.88))
        o.append(f'<line x1="{LX + CW}" y1="{y + H / 2}" x2="{CX - 34}" y2="{y + H / 2}" stroke="{c}" stroke-width="4"/><line x1="{CX + 34}" y1="{y + H / 2}" x2="{RX}" y2="{y + H / 2}" stroke="{c}" stroke-width="4"/>')
        o.append(f'<circle cx="{CX}" cy="{y + H / 2}" r="32" fill="{BG}" stroke="{c}" stroke-width="5"/>' + t(CX, y + H / 2 + 11, str(i + 1), 30, c, 800, "middle"))
        o.append(f'<rect x="{CX - 80}" y="{y + H / 2 + 40}" width="160" height="30" rx="8" fill="{BG}"/>' + t(CX, y + H / 2 + 62, topic, 22, c, 700, "middle"))
        o.append(f'<rect x="{RX}" y="{y}" width="{CW}" height="{H}" rx="16" fill="{c}" fill-opacity="0.15" stroke="{c}" stroke-width="3.5"/>')
        o.append(wrapped(RX + 30, y, CW - 60, H, right, 29, CREAM, 600))
        if tags: o.append(pill(LX + CW - 20, y + H - 40, *tags[0])); o.append(pill(RX + CW - 20, y + H - 40, *tags[1]))
    return wrap_svg("".join(o), defs)

VARIANTS = [("comparison_v1_pairs.png", v1), ("comparison_v2_bands.png", v2), ("comparison_v3_spine.png", v3)]

def export(folder):
    from playwright.sync_api import sync_playwright
    os.makedirs(folder, exist_ok=True)
    with sync_playwright() as p:
        b = p.chromium.launch(); page = b.new_page(viewport={"width": 1920, "height": 1080})
        for fname, make in VARIANTS:
            page.set_content(f'<body style="margin:0;background:{BG}">{make()}</body>')
            page.screenshot(path=os.path.join(folder, fname)); print("wrote", os.path.join(folder, fname))
        b.close()

if __name__ == "__main__":
    export(sys.argv[1] if len(sys.argv) > 1 else "/mnt/c/Users/seanm/Desktop/mcptest-video")
