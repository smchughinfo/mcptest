#!/usr/bin/env python3
"""The system-design picture for the video: which parts are the product and which are scaffolding (stand-ins for systems that
already exist), and where the data lives. One drawing, two frames:
  frame "product": only the product is lit, the scaffolding is a faint ghost;
  frame "all":     everything lit, product solid gold, scaffolding dashed grey.
Cut from one to the other while talking. diagrams.py puts the "all" frame on the Diagrams tab; running this file writes both frames
as 1920x1080 PNGs for the video editor:  python3 tools/system_design_fig.py [output folder]"""
import html, os, sys

GOLD, CREAM, GREY, BG = "#f0b445", "#f3e9d6", "#a79e8f", "#16110d"
ORANGE, BLUE = "#e0a04a", "#6aa9ff"
FONT = "Segoe UI, Roboto, DejaVu Sans, Arial, sans-serif"
def esc(s): return html.escape(s, quote=False)

class Frame:
    """Collects SVG pieces in two layers (product, scaffolding) so a frame can ghost one of them."""
    def __init__(self): self.product, self.scaffold = [], []

def text(layer, x, y, s, size, fill=CREAM, weight=400, anchor="start", opacity=1):
    op = f' fill-opacity="{opacity}"' if opacity != 1 else ""
    layer.append(f'<text x="{x}" y="{y}" font-size="{size}" font-weight="{weight}" fill="{fill}"{op} text-anchor="{anchor}">{esc(s)}</text>')

def box(layer, x, y, w, h, color, dashed, rx=18):
    dash = ' stroke-dasharray="12 9"' if dashed else ""
    layer.append(f'<rect x="{x}" y="{y}" width="{w}" height="{h}" rx="{rx}" fill="{color}" fill-opacity="{0.04 if dashed else 0.11}" stroke="{color}" stroke-width="3"{dash}/>')

def cylinder(layer, x, y, w, h, color, dashed, caption):
    """A small database drum with its kind written underneath."""
    dash = ' stroke-dasharray="7 6"' if dashed else ""
    ry = h * 0.17
    layer.append(f'<path d="M{x},{y + ry} A{w / 2},{ry} 0 0 1 {x + w},{y + ry} V{y + h - ry} A{w / 2},{ry} 0 0 1 {x},{y + h - ry} Z" fill="{color}" fill-opacity="0.14" stroke="{color}" stroke-width="3"{dash}/>')
    layer.append(f'<path d="M{x},{y + ry} A{w / 2},{ry} 0 0 0 {x + w},{y + ry}" fill="none" stroke="{color}" stroke-width="3"{dash}/>')
    text(layer, x + w / 2, y + h + 26, caption, 21, color, 500, "middle")

def arrow(layer, pts, color, label=None, label_at=None, dashed=False, size=22):
    dash = ' stroke-dasharray="11 8"' if dashed else ""
    p = " ".join(f"{a},{b}" for a, b in pts)
    layer.append(f'<polyline points="{p}" fill="none" stroke="{color}" stroke-width="4"{dash} marker-end="url(#ah{color[1:]})"/>')
    if label:
        for i, t in enumerate(label.split("|")):
            text(layer, label_at[0], label_at[1] + i * (size + 4), t, size, color, 500)

def app(layer, x, y, w, h, name, sub, color, dashed, store, store_caption, outside=None):
    box(layer, x, y, w, h, color, dashed)
    text(layer, x + 28, y + 62, name, 34, CREAM, 700)
    text(layer, x + 28, y + 106, sub, 24, CREAM, 400, opacity=0.75)
    if outside: text(layer, x + 28, y + 146, outside, 22, color, 500)
    if store: cylinder(layer, x + w - 112, y + 40, 74, 90, color, dashed, store_caption)

def draw(frame_name):
    f = Frame(); P, S = f.product, f.scaffold
    # ---- scaffolding: stands in for systems that already exist ----
    app(S, 70, 70, 470, 190, "travel-bank", "sign-in and tokens", GREY, True, True, "SQLite")
    app(S, 70, 355, 470, 190, "travel-portal", "the member chat page", GREY, True, True, "saved cases")
    app(S, 70, 640, 470, 190, "OpenAI", "the concierge model", GREY, True, False, "", "outside Azure")
    app(S, 1420, 230, 430, 190, "partnerconfig", "mock partner rules", GREY, True, True, "SQLite")
    app(S, 1420, 480, 430, 190, "memberdata", "mock member history", GREY, True, True, "SQLite")
    text(S, 1420, 200, "same container app as the platform,", 21, GREY, 500)
    text(S, 1420, 698 + 28, "reached on localhost only", 21, GREY, 500)
    arrow(S, [(305, 262), (305, 351)], GREY, "sign in", (322, 318))
    arrow(S, [(305, 547), (305, 636)], GREY, "asks", (322, 603))
    arrow(S, [(544, 735), (640, 735), (640, 400), (766, 400)], GREY, "calls the tools|with the member's|read-only token", (556, 775), size=20)
    arrow(S, [(766, 190), (546, 190)], GREY, "fetches public keys", (552, 172), dashed=True, size=20)
    arrow(S, [(1210, 325), (1416, 325)], GREY, "per call|read-only", (1245, 285), size=21)
    arrow(S, [(1210, 420), (1320, 420), (1320, 575), (1416, 575)], GREY)
    # ---- the product ----
    box(P, 740, 70, 500, 780, GOLD, False, 22)
    text(P, 770, 120, "THE PRODUCT", 24, GOLD, 700)
    text(P, 1210, 120, "travel-platform", 24, CREAM, 500, "end", 0.8)
    box(P, 770, 150, 440, 300, GOLD, False)
    text(P, 798, 205, "/mcp", 44, CREAM, 700)
    text(P, 798, 247, "the only public address", 25, CREAM, 400, opacity=0.75)
    for i, t in enumerate(("get_recommendations", "search_local_events", "get_climate")):
        text(P, 798, 306 + 44 * i, t, 27, GOLD, 600)
    text(P, 798, 430, "three read-only tools", 22, CREAM, 400, opacity=0.75)
    box(P, 770, 490, 440, 160, GOLD, False)
    text(P, 798, 548, "database", 33, CREAM, 700)
    text(P, 798, 588, "offers · vocabulary", 24, CREAM, 400, opacity=0.75)
    text(P, 798, 620, "places · climate", 24, CREAM, 400, opacity=0.75)
    cylinder(P, 1108, 510, 74, 90, GOLD, False, "SQLite")
    box(P, 770, 680, 440, 140, GOLD, False)
    text(P, 798, 738, "local events", 33, CREAM, 700)
    text(P, 798, 778, "files from the events job", 24, CREAM, 400, opacity=0.75)
    text(P, 798, 806, "read-only", 24, CREAM, 400, opacity=0.75)
    cylinder(P, 1108, 696, 74, 84, GOLD, False, "Blob")
    # ---- legend ----
    box(P, 70, 905, 70, 36, GOLD, False, 8); text(P, 160, 934, "the product: what we would hand over", 27, CREAM)
    box(S, 70, 955, 70, 36, GREY, True, 8); text(S, 160, 984, "scaffolding: stands in for systems that already exist", 27, CREAM)
    text(S, 70, 1038, "every database here is SQLite on temporary disk, reseeded on each wake: a demo choice", 23, CREAM, 400, opacity=0.6)
    return f

def svg(frame_name, standalone=False):
    f = draw(frame_name)
    ghost = ' opacity="0.2"' if frame_name == "product" else ""
    marks = "".join(f'<marker id="ah{c[1:]}" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="11" markerHeight="11" orient="auto" markerUnits="userSpaceOnUse"><path d="M0,0 L10,5 L0,10 z" fill="{c}"/></marker>' for c in (GREY,))
    return (f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1920 1080" style="display:block;width:100%;height:auto;font-family:{FONT}" role="img" '
            f'aria-label="System design: the platform (the product) with its database and events files, and the scaffolding around it: bank, portal, OpenAI and two mock services">'
            f'<defs>{marks}</defs><rect width="1920" height="1080" fill="{BG}"/>'
            f'<g{ghost}>{"".join(f.scaffold)}</g>{"".join(f.product)}</svg>')

class Figure:
    """What diagrams.py expects: something with render()."""
    def render(self): return svg("all")

def export(folder):
    from playwright.sync_api import sync_playwright
    os.makedirs(folder, exist_ok=True)
    with sync_playwright() as p:
        b = p.chromium.launch(); page = b.new_page(viewport={"width": 1920, "height": 1080})
        for name, fname in (("product", "system_design_1_product.png"), ("all", "system_design_2_everything.png")):
            page.set_content(f'<body style="margin:0;background:{BG}">{svg(name)}</body>')
            page.screenshot(path=os.path.join(folder, fname)); print("wrote", os.path.join(folder, fname))
        b.close()

if __name__ == "__main__":
    export(sys.argv[1] if len(sys.argv) > 1 else "/mnt/c/Users/seanm/Desktop/mcptest-video")
