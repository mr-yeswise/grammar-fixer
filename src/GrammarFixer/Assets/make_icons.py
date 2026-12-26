"""Draws the app and tray icons (needs Pillow): python make_icons.py

Same three sparkles as MarkGeometry in UI/Styles.xaml. The small sizes use two sparkles,
because three turn into dots at 16 pixels.
"""
from pathlib import Path
from PIL import Image, ImageDraw

HERE = Path(__file__).parent
SIZES = [16, 20, 24, 32, 40, 48, 64, 128, 256]
GREEN, BLUE, GRAY = "#2EA44F", "#58A6FF", "#8B949E"
TILE, EDGE = "#0D1117", "#30363D"
S = 8  # drawn larger, then scaled down for smooth edges

# center x, center y, radius, in a box of 1 x 1
THREE = [(.42, .60, .37), (.79, .25, .19), (.19, .20, .13)]
TWO = [(.41, .60, .40), (.80, .22, .20)]


def sparkle(draw, cx, cy, r, color, pinch=.15):
    tips = [(cx, cy - r), (cx + r, cy), (cx, cy + r), (cx - r, cy)]
    inner = [(cx + r * pinch * a, cy + r * pinch * b) for a, b in ((1, -1), (1, 1), (-1, 1), (-1, -1))]
    points = []
    for i in range(4):
        (x0, y0), (x1, y1), (x2, y2) = tips[i], inner[i], tips[(i + 1) % 4]
        for step in range(24):
            t = step / 24
            points.append(((1 - t) ** 2 * x0 + 2 * t * (1 - t) * x1 + t * t * x2,
                           (1 - t) ** 2 * y0 + 2 * t * (1 - t) * y1 + t * t * y2))
    draw.polygon(points, fill=color)


def draw_icon(size, color, tile):
    n = size * S
    im = Image.new("RGBA", (n, n), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)
    pad = 0
    if tile:
        d.rounded_rectangle((0, 0, n - 1, n - 1), radius=n * .2, fill=TILE, outline=EDGE, width=max(1, n // 64) if size >= 32 else 0)
        pad = .15 if size >= 32 else .09
    # A wider waist keeps the points visible when only a few pixels are left.
    pinch = .15 if size >= 32 else .24
    for cx, cy, r in THREE if size >= 32 else TWO:
        k = 1 - 2 * pad
        sparkle(d, (pad + cx * k) * n, (pad + cy * k) * n, r * k * n, color, pinch)
    return im.resize((size, size), Image.LANCZOS)


def save(name, color, tile):
    images = [draw_icon(s, color, tile) for s in SIZES]
    images[-1].save(HERE / name, sizes=[(s, s) for s in SIZES], append_images=images[:-1])


if __name__ == "__main__":
    save("app.ico", GREEN, tile=True)
    save("tray_enabled.ico", GREEN, tile=False)
    save("tray_processing.ico", BLUE, tile=False)
    save("tray_disabled.ico", GRAY, tile=False)
