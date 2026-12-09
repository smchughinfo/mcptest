#!/usr/bin/env python3
"""Video slide: a classic query interface versus an empowered agent, row by row, built from chunky Duplo-style bricks.
Two frames: "classic" (the right side is a colourful teaser of question-mark bricks) and "all" (every brick says its piece).
Writes 1920x1080 PNGs for the video editor:  python3 tools/comparison_fig.py [output folder]
Not on the Diagrams tab: it is an argument, not documentation of the code."""
import html, os, sys

SANS = "Trebuchet MS, Arial Rounded MT Bold, Segoe UI, DejaVu Sans, Arial, sans-serif"
NAVY, SKY_TOP, SKY_BOTTOM, GREEN = "#1b2a49", "#a8d8ff", "#e9f6ff", "#3cb44b"
RED, ORANGE, BLUE, LEAF, YELLOW, PURPLE, TEAL = "#e8483f", "#f26b2c", "#1e88e5", "#2fa84f", "#fbc02d", "#8e44ad", "#00acc1"
def esc(s): return html.escape(s, quote=False)

# (classic lines, agent lines, tags) per row
ROWS = [
    (["The agent must know the exact keyword", "for every kind of event"], ["The agent searches by keywords", "and picks its own"], None),
    (["The agent is little more than autocomplete"], ["The agent combines the chat, our events", "and climate numbers to tailor offers"], None),
    (["\"Warm\" is a coded rule: one number", "for every trip"], ["The tool returns numbers; the agent", "decides what \"warm\" means for this trip"], None),
    (["No match: an empty result and a dead end"], ["No match: the agent widens the search", "or offers a trade-off"], None),
    (["A constrained interface is obsolete the day", "a better agent arrives"], ["Better agents make the system better"], (("ANTIPATTERN", "#b71c1c"), ("PATTERN", "#1b5e20"))),
]
LEFT_COLORS = [RED, ORANGE, RED, ORANGE, RED]
RIGHT_COLORS = [BLUE, LEAF, YELLOW, PURPLE, TEAL]
LEFT_X, RIGHT_X, W, H, TOP, PITCH = 60, 990, 870, 124, 225, 156
STUD_RX, STUD_H = 34, 16

def shade(hex_color, f):
    """Lighter (f>1) or darker (f<1) version of a colour."""
    r, g, b = (int(hex_color[i:i + 2], 16) for i in (1, 3, 5))
    return "#%02x%02x%02x" % tuple(max(0, min(255, int(c * f if f < 1 else c + (255 - c) * (f - 1)))) for c in (r, g, b))

def studs(x, y, w, color):
    out = []
    n = int((w - 40) // 140)
    start = x + (w - (n - 1) * 140) / 2
    for k in range(n):
        cx = start + k * 140
        out.append(f'<rect x="{cx - STUD_RX}" y="{y - STUD_H}" width="{STUD_RX * 2}" height="{STUD_H + 4}" fill="{shade(color, 0.78)}"/>'
                   f'<ellipse cx="{cx}" cy="{y - STUD_H}" rx="{STUD_RX}" ry="11" fill="{shade(color, 1.25)}"/>'
                   f'<ellipse cx="{cx}" cy="{y - STUD_H}" rx="{STUD_RX - 10}" ry="5" fill="{shade(color, 1.45)}" fill-opacity="0.7"/>')
    return "".join(out)

def brick(x, y, color, lines, dark_text=False, tag=None, mystery=False):
    ink = NAVY if dark_text else "#ffffff"
    s = [studs(x, y, W, color),
         f'<rect x="{x}" y="{y + 10}" width="{W}" height="{H}" rx="22" fill="{shade(color, 0.7)}"/>',                      # the brick's thickness
         f'<rect x="{x}" y="{y}" width="{W}" height="{H}" rx="22" fill="url(#g{color[1:]})"/>',
         f'<rect x="{x + 14}" y="{y + 8}" width="{W - 28}" height="10" rx="5" fill="#ffffff" fill-opacity="0.28"/>']       # a glossy highlight
    if mystery:
        s.append(f'<text x="{x + W / 2}" y="{y + H / 2 + 34}" font-size="104" font-weight="900" fill="{ink}" fill-opacity="0.95" text-anchor="middle">?</text>')
    else:
        top = y + (H - 42 * len(lines)) / 2 + 34
        for i, t in enumerate(lines):
            s.append(f'<text x="{x + 36}" y="{top + i * 42}" font-size="33" font-weight="700" fill="{ink}">{esc(t)}</text>')
    if tag: s.append(f'<rect x="{x + W - 196}" y="{y + H - 42}" width="172" height="30" rx="15" fill="#ffffff"/>'
                     f'<text x="{x + W - 110}" y="{y + H - 21}" font-size="17" font-weight="800" fill="{tag[1]}" text-anchor="middle" letter-spacing="1.5">{tag[0]}</text>')
    return "".join(s)

def arrow(y):
    cy = y + H / 2 + 5
    return (f'<path d="M{LEFT_X + W + 12},{cy - 11} H{RIGHT_X - 34} V{cy - 26} L{RIGHT_X - 8},{cy} L{RIGHT_X - 34},{cy + 26} V{cy + 11} H{LEFT_X + W + 12} Z" '
            f'fill="{YELLOW}" stroke="{NAVY}" stroke-width="3" stroke-linejoin="round"/>')

def svg(frame):
    colors = sorted({*LEFT_COLORS, *RIGHT_COLORS})
    grads = "".join(f'<linearGradient id="g{c[1:]}" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="{shade(c, 1.22)}"/><stop offset="1" stop-color="{c}"/></linearGradient>' for c in colors)
    o = [f'<rect width="1920" height="1080" fill="url(#sky)"/>',
         f'<text x="{LEFT_X}" y="105" font-size="56" font-weight="900" fill="{RED}" letter-spacing="2">CLASSIC QUERY</text>',
         f'<text x="{LEFT_X}" y="150" font-size="28" font-weight="700" fill="{NAVY}" fill-opacity="0.7">limited and deterministic</text>',
         f'<text x="{RIGHT_X}" y="105" font-size="56" font-weight="900" fill="{BLUE}" letter-spacing="2">EMPOWERED AGENT</text>',
         f'<text x="{RIGHT_X}" y="150" font-size="28" font-weight="700" fill="{NAVY}" fill-opacity="0.7">open-ended, reasoning in real time</text>']
    for i, (l, r, tags) in enumerate(ROWS):
        y = TOP + i * PITCH
        o.append(brick(LEFT_X, y, LEFT_COLORS[i], l, tag=tags[0] if tags else None))
        o.append(arrow(y))
        o.append(brick(RIGHT_X, y, RIGHT_COLORS[i], r, dark_text=RIGHT_COLORS[i] == YELLOW, tag=None if frame == "classic" or not tags else tags[1], mystery=frame == "classic"))
    o.append(f'<rect x="0" y="1008" width="1920" height="72" fill="{GREEN}"/><rect x="0" y="1008" width="1920" height="10" fill="{shade(GREEN, 1.3)}"/>')   # the baseplate
    for k in range(14):
        cx = 70 + k * 140
        o.append(f'<ellipse cx="{cx}" cy="1050" rx="40" ry="12" fill="{shade(GREEN, 0.75)}"/><ellipse cx="{cx}" cy="1044" rx="40" ry="12" fill="{shade(GREEN, 1.2)}"/>')
    return (f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1920 1080" style="display:block;width:100%;height:auto;font-family:{SANS}" role="img" '
            f'aria-label="A classic query interface compared with an empowered agent, row by row, drawn as toy bricks">'
            f'<defs><linearGradient id="sky" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="{SKY_TOP}"/><stop offset="1" stop-color="{SKY_BOTTOM}"/></linearGradient>{grads}</defs>'
            + "".join(o) + "</svg>")

def export(folder):
    from playwright.sync_api import sync_playwright
    os.makedirs(folder, exist_ok=True)
    with sync_playwright() as p:
        b = p.chromium.launch(); page = b.new_page(viewport={"width": 1920, "height": 1080})
        for frame, fname in (("classic", "comparison_1_classic.png"), ("all", "comparison_2_both.png")):
            page.set_content(f'<body style="margin:0;background:{SKY_BOTTOM}">{svg(frame)}</body>')
            page.screenshot(path=os.path.join(folder, fname)); print("wrote", os.path.join(folder, fname))
        b.close()

if __name__ == "__main__":
    export(sys.argv[1] if len(sys.argv) > 1 else "/mnt/c/Users/seanm/Desktop/mcptest-video")
