"""
Generate PNG icons for RevitMCP ribbon buttons.
Run with: python gen_icons.py
Requires: pip install Pillow
"""
from PIL import Image, ImageDraw, ImageFont
import os

OUT = os.path.dirname(__file__)

# ── Colour palette ──────────────────────────────────────────────────────────
BG       = (18,  32,  47)   # dark navy
BLUE     = (0,  168, 232)   # MCP cyan-blue
WHITE    = (255, 255, 255)
GOLD     = (255, 185,  30)
GREY     = (140, 160, 180)
TRANS    = (0, 0, 0, 0)

# ── Helper: new transparent canvas ─────────────────────────────────────────
def canvas(size=32):
    img = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    return img, ImageDraw.Draw(img)

def rounded_rect(draw, xy, radius, fill):
    x0,y0,x1,y1 = xy
    draw.rectangle([x0+radius, y0, x1-radius, y1], fill=fill)
    draw.rectangle([x0, y0+radius, x1, y1-radius], fill=fill)
    draw.ellipse([x0, y0, x0+2*radius, y0+2*radius], fill=fill)
    draw.ellipse([x1-2*radius, y0, x1, y0+2*radius], fill=fill)
    draw.ellipse([x0, y1-2*radius, x0+2*radius, y1], fill=fill)
    draw.ellipse([x1-2*radius, y1-2*radius, x1, y1], fill=fill)

# ═══════════════════════════════════════════════════════════════════════════
# LOGO — main addin icon (32×32 and 16×16)
# Design: dark rounded square + floor-plan grid lines + MCP node
# ═══════════════════════════════════════════════════════════════════════════
def make_logo(size=32):
    img, d = canvas(size)
    s = size
    pad = s // 8

    # background rounded square
    rounded_rect(d, [0, 0, s-1, s-1], s//6, BG)

    # grid lines (simplified floor plan)
    lw = max(1, s//16)
    # horizontal lines
    for y in [s*3//10, s*6//10]:
        d.line([(pad, y), (s-pad, y)], fill=GREY, width=lw)
    # vertical lines
    for x in [s*3//10, s*6//10]:
        d.line([(x, pad), (x, s-pad)], fill=GREY, width=lw)

    # outer border of plan
    d.rectangle([pad, pad, s-pad-1, s-pad-1], outline=WHITE, width=lw)

    # MCP node — glowing dot top-right
    nr = s//7
    nx, ny = s - pad - nr, pad + nr
    d.ellipse([nx-nr, ny-nr, nx+nr, ny+nr], fill=BLUE)
    # inner bright dot
    ir = max(1, nr//2)
    d.ellipse([nx-ir, ny-ir, nx+ir, ny+ir], fill=WHITE)

    # connection line from node to grid
    d.line([(nx, ny+nr), (nx, s*6//10)], fill=BLUE, width=lw)
    d.line([(nx, s*6//10), (s*6//10, s*6//10)], fill=BLUE, width=lw)

    return img

# ═══════════════════════════════════════════════════════════════════════════
# AUTO DIM WALLS — dimension lines symbol
# ═══════════════════════════════════════════════════════════════════════════
def make_auto_dim(size=32):
    img, d = canvas(size)
    s = size
    pad = s//8
    lw = max(1, s//16)

    rounded_rect(d, [0, 0, s-1, s-1], s//6, BG)

    # two vertical walls
    for x in [s*3//8, s*5//8]:
        d.rectangle([x-lw, pad+2, x+lw, s-pad-8], fill=WHITE)

    # dimension line (horizontal, below walls)
    dy = s - pad - 4
    d.line([(s*3//8, dy), (s*5//8, dy)], fill=GOLD, width=lw+1)
    # ticks
    tk = s//8
    d.line([(s*3//8, dy-tk//2), (s*3//8, dy+tk//2)], fill=GOLD, width=lw+1)
    d.line([(s*5//8, dy-tk//2), (s*5//8, dy+tk//2)], fill=GOLD, width=lw+1)
    # arrows
    d.polygon([(s*3//8, dy), (s*3//8+4, dy-2), (s*3//8+4, dy+2)], fill=GOLD)
    d.polygon([(s*5//8, dy), (s*5//8-4, dy-2), (s*5//8-4, dy+2)], fill=GOLD)

    # MCP node
    nr = s//9
    nx, ny = s-pad-nr, pad+nr
    d.ellipse([nx-nr, ny-nr, nx+nr, ny+nr], fill=BLUE)
    ir = max(1, nr//2)
    d.ellipse([nx-ir, ny-ir, nx+ir, ny+ir], fill=WHITE)

    return img

# ═══════════════════════════════════════════════════════════════════════════
# DIM SELECTED — cursor + selection box + dimension
# ═══════════════════════════════════════════════════════════════════════════
def make_dim_selected(size=32):
    img, d = canvas(size)
    s = size
    pad = s//8
    lw = max(1, s//16)

    rounded_rect(d, [0, 0, s-1, s-1], s//6, BG)

    # dashed selection box
    bx0, by0, bx1, by1 = pad+2, pad+4, s-pad-6, s-pad-8
    dash = 3
    # top
    for x in range(bx0, bx1, dash*2):
        d.line([(x, by0), (min(x+dash, bx1), by0)], fill=BLUE, width=lw)
    # bottom
    for x in range(bx0, bx1, dash*2):
        d.line([(x, by1), (min(x+dash, bx1), by1)], fill=BLUE, width=lw)
    # left
    for y in range(by0, by1, dash*2):
        d.line([(bx0, y), (bx0, min(y+dash, by1))], fill=BLUE, width=lw)
    # right
    for y in range(by0, by1, dash*2):
        d.line([(bx1, y), (bx1, min(y+dash, by1))], fill=BLUE, width=lw)

    # dimension below selection
    dy = by1 + 4
    if dy < s - 2:
        d.line([(bx0, dy), (bx1, dy)], fill=GOLD, width=lw+1)
        tk = 3
        d.line([(bx0, dy-tk), (bx0, dy+tk)], fill=GOLD, width=lw+1)
        d.line([(bx1, dy-tk), (bx1, dy+tk)], fill=GOLD, width=lw+1)

    # cursor arrow (bottom-right)
    cx, cy = s-pad-2, s-pad-2
    d.polygon([(cx, cy-8), (cx, cy), (cx-6, cy-3)], fill=WHITE)

    return img

# ═══════════════════════════════════════════════════════════════════════════
# TAG ALL — tag/label icon
# ═══════════════════════════════════════════════════════════════════════════
def make_tag_all(size=32):
    img, d = canvas(size)
    s = size
    pad = s//8
    lw = max(1, s//16)

    rounded_rect(d, [0, 0, s-1, s-1], s//6, BG)

    # tag shape (rectangle with pointer at bottom)
    tx0, ty0 = pad+2, pad+2
    tx1, ty1 = s-pad-2, s*2//3
    d.rectangle([tx0, ty0, tx1, ty1], outline=BLUE, width=lw+1, fill=(0,168,232,40))
    # pointer triangle
    mid = (tx0+tx1)//2
    d.polygon([(mid-4, ty1), (mid+4, ty1), (mid, ty1+6)], fill=BLUE)

    # lines inside tag (representing text)
    for y in [ty0+5, ty0+10, ty0+15]:
        if y < ty1 - 2:
            d.line([(tx0+4, y), (tx1-4, y)], fill=WHITE, width=lw)

    # small "A" symbol
    nr = s//9
    nx, ny = s-pad-nr, s-pad-nr
    d.ellipse([nx-nr, ny-nr, nx+nr, ny+nr], fill=GOLD)
    d.text((nx-3, ny-4), "A", fill=(18,32,47))

    return img

# ═══════════════════════════════════════════════════════════════════════════
# DIM GRIDS — grid lines with dimension
# ═══════════════════════════════════════════════════════════════════════════
def make_dim_grids(size=32):
    img, d = canvas(size)
    s = size
    pad = s//8
    lw = max(1, s//16)

    rounded_rect(d, [0, 0, s-1, s-1], s//6, BG)

    # 3 vertical grid lines
    grid_xs = [s*2//8, s*4//8, s*6//8]
    for x in grid_xs:
        # grid circle at top
        r = s//10
        d.ellipse([x-r, pad-r, x+r, pad+r], outline=BLUE, width=lw, fill=BG)
        # grid line
        d.line([(x, pad+r), (x, s-pad-6)], fill=BLUE, width=lw)
        # grid circle at bottom
        d.ellipse([x-r, s-pad-6-r, x+r, s-pad-6+r], outline=BLUE, width=lw, fill=BG)

    # dimension line below
    dy = s - pad - 1
    d.line([(grid_xs[0], dy), (grid_xs[-1], dy)], fill=GOLD, width=lw+1)
    for x in grid_xs:
        d.line([(x, dy-3), (x, dy+3)], fill=GOLD, width=lw+1)
    d.polygon([(grid_xs[0], dy), (grid_xs[0]+4, dy-2), (grid_xs[0]+4, dy+2)], fill=GOLD)
    d.polygon([(grid_xs[-1], dy), (grid_xs[-1]-4, dy-2), (grid_xs[-1]-4, dy+2)], fill=GOLD)

    return img

# ═══════════════════════════════════════════════════════════════════════════
# TAG PIPES — circular pipe cross-section + tag label
# ═══════════════════════════════════════════════════════════════════════════
def make_tag_pipes(size=32):
    img, d = canvas(size)
    s = size
    pad = s // 8
    lw = max(1, s // 16)

    rounded_rect(d, [0, 0, s-1, s-1], s//6, BG)

    # Pipe cross-section: outer ring (cyan) + inner ring (dark)
    cx, cy = s * 5 // 14, s // 2
    r_out = s * 5 // 16
    r_in  = s * 3 // 16
    d.ellipse([cx-r_out, cy-r_out, cx+r_out, cy+r_out], fill=BLUE)
    d.ellipse([cx-r_in,  cy-r_in,  cx+r_in,  cy+r_in],  fill=BG)

    # Tag label box (right side)
    tx0 = cx + r_out + 3
    tx1 = s - pad
    ty0 = cy - s // 8
    ty1 = cy + s // 8
    d.rectangle([tx0, ty0, tx1, ty1], outline=WHITE, width=lw, fill=(255,255,255,30))
    # leader line from pipe to tag
    d.line([(cx + r_out, cy), (tx0, cy)], fill=WHITE, width=lw)
    # text line inside tag
    d.line([(tx0+2, cy-2), (tx1-2, cy-2)], fill=GOLD, width=lw)
    d.line([(tx0+2, cy+3), (tx1-4, cy+3)], fill=GREY, width=lw)

    return img

# ═══════════════════════════════════════════════════════════════════════════
# TAG DUCTS — rectangular duct cross-section + tag label
# ═══════════════════════════════════════════════════════════════════════════
def make_tag_ducts(size=32):
    img, d = canvas(size)
    s = size
    pad = s // 8
    lw = max(1, s // 16)

    YELLOW = (255, 200, 0)

    rounded_rect(d, [0, 0, s-1, s-1], s//6, BG)

    # Duct cross-section: outer rectangle (yellow) + inner rectangle (dark)
    cx, cy = s * 5 // 14, s // 2
    rw_out, rh_out = s * 5 // 16, s * 4 // 16
    rw_in,  rh_in  = s * 3 // 16, s * 2 // 16
    d.rectangle([cx-rw_out, cy-rh_out, cx+rw_out, cy+rh_out], fill=YELLOW)
    d.rectangle([cx-rw_in,  cy-rh_in,  cx+rw_in,  cy+rh_in],  fill=BG)

    # Tag label box (right side)
    tx0 = cx + rw_out + 3
    tx1 = s - pad
    ty0 = cy - s // 8
    ty1 = cy + s // 8
    d.rectangle([tx0, ty0, tx1, ty1], outline=WHITE, width=lw, fill=(255,255,255,30))
    # leader line
    d.line([(cx + rw_out, cy), (tx0, cy)], fill=WHITE, width=lw)
    # text lines inside tag
    d.line([(tx0+2, cy-2), (tx1-2, cy-2)], fill=GOLD, width=lw)
    d.line([(tx0+2, cy+3), (tx1-4, cy+3)], fill=GREY, width=lw)

    return img

# ═══════════════════════════════════════════════════════════════════════════
# ROTATE 90° — curved arrow icon
# ═══════════════════════════════════════════════════════════════════════════
def make_rotate90(size=32):
    import math
    img, d = canvas(size)
    s = size
    pad = s // 8
    lw = max(1, s // 16)

    rounded_rect(d, [0, 0, s-1, s-1], s//6, BG)

    # Draw curved arc (3/4 circle clockwise)
    cx, cy = s // 2, s // 2
    r = s * 5 // 14
    # Arc from top (270°) going clockwise to left (180°) — 270° sweep
    bbox = [cx - r, cy - r, cx + r, cy + r]
    d.arc(bbox, start=0, end=270, fill=BLUE, width=lw + 2)

    # Arrowhead at end of arc (pointing down at the 270° position = bottom)
    # End of arc at 270° → point at (cx, cy+r)
    ax, ay = cx, cy + r
    arrow_size = max(3, s // 8)
    # Arrow pointing downward-left (clockwise continuation)
    d.polygon([
        (ax, ay),
        (ax - arrow_size, ay - arrow_size),
        (ax + arrow_size//2, ay - arrow_size),
    ], fill=BLUE)

    # Pipe symbol: horizontal line through center
    py = cy
    d.line([(pad + 2, py), (s - pad - 2, py)], fill=WHITE, width=lw + 1)
    # pipe end caps
    d.line([(pad + 2, py - 3), (pad + 2, py + 3)], fill=WHITE, width=lw)
    d.line([(s - pad - 2, py - 3), (s - pad - 2, py + 3)], fill=WHITE, width=lw)

    # "90" text bottom-right
    nr = s // 7
    nx, ny = s - pad - nr, s - pad - nr
    d.ellipse([nx - nr, ny - nr, nx + nr, ny + nr], fill=GOLD)
    d.text((nx - 5, ny - 4), "90", fill=(18, 32, 47), font=None)

    return img

# ═══════════════════════════════════════════════════════════════════════════
# Generate all icons
# ═══════════════════════════════════════════════════════════════════════════
icons = {
    "logo":         make_logo,
    "auto_dim":     make_auto_dim,
    "dim_selected": make_dim_selected,
    "tag_all":      make_tag_all,
    "dim_grids":    make_dim_grids,
    "tag_pipes":    make_tag_pipes,
    "tag_ducts":    make_tag_ducts,
    "rotate90":     make_rotate90,
}

for name, fn in icons.items():
    for sz in [32, 16]:
        img = fn(sz)
        path = os.path.join(OUT, f"{name}_{sz}.png")
        img.save(path, "PNG")
        print(f"OK: {path}")

print("\nDone! All icons generated.")
