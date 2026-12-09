#!/usr/bin/env python3
"""Video slide: a classic query interface versus an empowered agent, row by row. Two frames: "classic" (only the left column lit) and "all".
Writes 1920x1080 PNGs for the video editor:  python3 tools/comparison_fig.py [output folder]
Not on the Diagrams tab: it is an argument, not documentation of the code."""
import html, os, sys

GOLD, CREAM, GREY, BG, RED, GREEN = "#f0b445", "#f3e9d6", "#a79e8f", "#16110d", "#e07a7a", "#4caf70"
SANS = "Segoe UI, Roboto, DejaVu Sans, Arial, sans-serif"
def esc(s): return html.escape(s, quote=False)

ROWS = [
    (["The agent must know the exact keyword", "for every kind of event"], ["The agent searches by keywords", "and picks its own"], None),
    (["The agent is little more than autocomplete"], ["The agent combines the conversation, our events", "database and climate numbers to tailor offers"], None),
    (["\"Warm\" is a coded rule: one number", "for every trip"], ["The tool returns numbers; the agent decides", "what \"warm\" means for this trip"], None),
    (["No match: an empty result and a dead end"], ["No match: the agent widens the search", "or offers a trade-off"], None),
    (["A constrained interface is obsolete the day", "a better agent arrives"], ["Better agents make the system better"], (("ANTIPATTERN", RED), ("PATTERN", GREEN))),
]
LEFT_X, RIGHT_X, W, TOP, H, GAP = 60, 990, 870, 190, 144, 20

def cell(x, y, lines, color, dashed, chip):
    dash = ' stroke-dasharray="12 9"' if dashed else ""
    s = [f'<rect x="{x}" y="{y}" width="{W}" height="{H}" rx="16" fill="{color}" fill-opacity="{0.04 if dashed else 0.11}" stroke="{color}" stroke-width="3"{dash}/>']
    top = y + (H - 40 * len(lines)) / 2 + 30
    for i, t in enumerate(lines):
        s.append(f'<text x="{x + 32}" y="{top + i * 40}" font-size="31" fill="{CREAM}" fill-opacity="{0.8 if dashed else 1}">{esc(t)}</text>')
    if chip: s.append(f'<text x="{x + W - 24}" y="{y + H - 20}" font-size="19" font-weight="700" fill="{chip[1]}" text-anchor="end" letter-spacing="2">{chip[0]}</text>')
    return "".join(s)

def svg(frame):
    left, right = [], []
    for i, (l, r, chips) in enumerate(ROWS):
        y = TOP + i * (H + GAP)
        left.append(cell(LEFT_X, y, l, GREY, True, chips[0] if chips else None))
        right.append(cell(RIGHT_X, y, r, GOLD, False, chips[1] if chips else None))
        right.append(f'<polyline points="{LEFT_X + W + 8},{y + H / 2} {RIGHT_X - 10},{y + H / 2}" fill="none" stroke="{GOLD}" stroke-width="4" marker-end="url(#cmp)"/>')
    ghost = ' opacity="0.14"' if frame == "classic" else ""
    foot_y = TOP + len(ROWS) * (H + GAP) + 14
    return (f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1920 1080" style="display:block;width:100%;height:auto;font-family:{SANS}" role="img" '
            f'aria-label="A classic query interface compared with an empowered agent, row by row">'
            f'<defs><marker id="cmp" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="11" markerHeight="11" orient="auto" markerUnits="userSpaceOnUse"><path d="M0,0 L10,5 L0,10 z" fill="{GOLD}"/></marker></defs>'
            f'<rect width="1920" height="1080" fill="{BG}"/>'
            f'<text x="{LEFT_X}" y="105" font-size="30" font-weight="700" fill="{GREY}" letter-spacing="3">CLASSIC QUERY</text>'
            f'<g{ghost}><text x="{RIGHT_X}" y="105" font-size="30" font-weight="700" fill="{GOLD}" letter-spacing="3">EMPOWERED AGENT</text></g>'
            f'<text x="{LEFT_X}" y="150" font-size="24" fill="{GREY}">limited and deterministic</text>'
            f'<g{ghost}><text x="{RIGHT_X}" y="150" font-size="24" fill="{GOLD}">open-ended, reasoning in real time</text></g>'
            + "".join(left) + f'<g{ghost}>' + "".join(right) + "</g>" + "</svg>")

def export(folder):
    from playwright.sync_api import sync_playwright
    os.makedirs(folder, exist_ok=True)
    with sync_playwright() as p:
        b = p.chromium.launch(); page = b.new_page(viewport={"width": 1920, "height": 1080})
        for frame, fname in (("classic", "comparison_1_classic.png"), ("all", "comparison_2_both.png")):
            page.set_content(f'<body style="margin:0;background:{BG}">{svg(frame)}</body>')
            page.screenshot(path=os.path.join(folder, fname)); print("wrote", os.path.join(folder, fname))
        b.close()

if __name__ == "__main__":
    export(sys.argv[1] if len(sys.argv) > 1 else "/mnt/c/Users/seanm/Desktop/mcptest-video")
