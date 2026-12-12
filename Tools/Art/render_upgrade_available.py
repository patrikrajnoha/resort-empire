"""Render the Upgrade Available UI sprites in the flat New Area Available style.

Run with: python tools/Art/render_upgrade_available.py
Text stays in Unity TextMeshPro; these PNGs contain only shapes and glyphs.
"""

from pathlib import Path
from PIL import Image, ImageColor, ImageDraw, ImageFont


OUT = Path(__file__).resolve().parents[2] / "Assets/_ResortEmpire/Art/UI/UpgradeAvailableRefresh"
PREVIEW = Path(__file__).resolve().parents[2] / "docs/verification/UpgradeAvailableRefresh/preview.png"
S = 4
BROWN = "#633015"
ORANGE = "#ff914f"
MINT = "#d8f0e7"
TEAL = "#176a61"
WHITE = "#ffffff"


def xy(box):
    return tuple(round(v * S) for v in box)


def canvas(size):
    return Image.new("RGBA", (size[0] * S, size[1] * S), (0, 0, 0, 0))


def rounded(draw, box, radius, fill, outline=None, width=0):
    draw.rounded_rectangle(xy(box), radius * S, fill=fill,
                           outline=outline, width=width * S)


def line(draw, points, fill=TEAL, width=6, joint="curve"):
    draw.line([(round(x * S), round(y * S)) for x, y in points],
              fill=fill, width=width * S, joint=joint)


def ellipse(draw, box, fill=None, outline=None, width=0):
    draw.ellipse(xy(box), fill=fill, outline=outline, width=width * S)


def paper(im, box, radius, top, bottom, border, border_width=2):
    """A thin outline and very soft vertical paper tint, with no cast shadow."""
    d = ImageDraw.Draw(im)
    rounded(d, box, radius, border)
    x0, y0, x1, y1 = box
    inner = (x0 + border_width, y0 + border_width,
             x1 - border_width, y1 - border_width)
    mask = Image.new("L", im.size, 0)
    rounded(ImageDraw.Draw(mask), inner, max(1, radius - border_width), 255)
    gradient = Image.new("RGBA", im.size)
    gd = ImageDraw.Draw(gradient)
    first = ImageColor.getrgb(top)
    last = ImageColor.getrgb(bottom)
    iy0, iy1 = round(inner[1] * S), round(inner[3] * S)
    for y in range(iy0, iy1 + 1):
        t = (y - iy0) / max(1, iy1 - iy0)
        color = tuple(round(a + (b - a) * t) for a, b in zip(first, last)) + (255,)
        gd.line((round(inner[0] * S), y, round(inner[2] * S), y), fill=color)
    gradient.putalpha(mask)
    im.alpha_composite(gradient)


def save(name, img, size):
    OUT.mkdir(parents=True, exist_ok=True)
    img.resize(size, Image.Resampling.LANCZOS).save(OUT / f"{name}.png")


def panel():
    size = (900, 630)
    im = canvas(size)
    paper(im, (1, 1, 899, 629), 34, "#fffefb", "#fbf7f0", BROWN, 3)
    save("Panel", im, size)


def card():
    size = (780, 158)
    im = canvas(size)
    paper(im, (1, 1, 779, 157), 22, WHITE, "#fdfaf6", BROWN, 2)
    save("BuildingCard", im, size)


def strip():
    size = (780, 88)
    im = canvas(size)
    paper(im, (1, 1, 779, 87), 18, "#e8f7f1", MINT, "#acd7c7", 2)
    save("CapacityStrip", im, size)


def cost_strip():
    size = (490, 68)
    im = canvas(size)
    paper(im, (1, 1, 489, 67), 16, "#fffbf6", "#faf1e6", "#e4d2bf", 2)
    save("CostStrip", im, size)


def button(name, size, primary):
    im = canvas(size)
    w, h = size
    if primary:
        paper(im, (1, 1, w - 1, h - 1), 20, "#ffa36e", ORANGE, BROWN, 3)
    else:
        paper(im, (1, 1, w - 1, h - 1), 20, WHITE, "#f8f3eb", BROWN, 3)
    save(name, im, size)


def icon_base():
    size = (128, 128)
    im = canvas(size)
    paper(im, (1, 1, 127, 127), 20, "#e8f8f2", MINT, "#b0d7ca", 2)
    d = ImageDraw.Draw(im)
    return im, d


def service_icon(name):
    im, d = icon_base()
    if name == "Food":
        # A serving cloche reads clearly at the small in-game icon size.
        d.arc(xy((28, 29, 100, 103)), 180, 360, fill=TEAL, width=6 * S)
        ellipse(d, (58, 25, 70, 37), fill=TEAL)
        line(d, [(24, 67), (104, 67)], width=6)
        line(d, [(39, 81), (89, 81)], width=5)
    elif name == "Rooms":
        rounded(d, (22, 61, 106, 91), 7, None, TEAL, 6)
        line(d, [(24, 91), (24, 103)], width=6)
        line(d, [(104, 91), (104, 103)], width=6)
        rounded(d, (27, 44, 58, 64), 7, None, TEAL, 5)
        rounded(d, (61, 44, 100, 64), 7, None, TEAL, 5)
        line(d, [(28, 40), (28, 35), (98, 35), (98, 61)], width=5)
    elif name == "Drinks":
        line(d, [(31, 34), (97, 34), (82, 88), (46, 88), (31, 34)], width=6)
        line(d, [(38, 53), (90, 53)], width=5)
        line(d, [(64, 88), (64, 101)], width=6)
        line(d, [(47, 102), (81, 102)], width=6)
        line(d, [(73, 44), (90, 22), (102, 22)], width=5)
    elif name == "Relax":
        ellipse(d, (30, 27, 64, 61), outline=TEAL, width=6)
        for a, b in [((47, 16), (47, 22)), ((19, 44), (25, 44)),
                     ((70, 44), (76, 44)), ((26, 23), (30, 28))]:
            line(d, [a, b], width=5)
        line(d, [(26, 90), (42, 75), (82, 75), (101, 90)], width=6)
        line(d, [(40, 98), (87, 98)], width=6)
    elif name == "OceanView":
        line(d, [(24, 60), (64, 29), (104, 60)], width=6)
        line(d, [(36, 57), (36, 87), (92, 87), (92, 57)], width=6)
        rounded(d, (55, 62, 73, 87), 4, None, TEAL, 5)
        line(d, [(23, 99), (36, 94), (49, 99), (63, 94), (77, 99), (91, 94), (105, 99)], width=5)
    save(name, im, (128, 128))


def upgrade_mark():
    size = (96, 96)
    im = canvas(size)
    # A flat paper badge, matching the menu button rather than a raised medal.
    paper(im, (4, 4, 92, 92), 44, "#ffa56e", "#ff9153", BROWN, 3)
    d = ImageDraw.Draw(im)
    line(d, [(48, 68), (48, 30)], fill=WHITE, width=8)
    line(d, [(30, 47), (48, 29), (66, 47)], fill=WHITE, width=8)
    save("UpgradeMark", im, size)


def coin():
    size = (55, 55)
    im = canvas(size)
    # Two overlapping paper coins read as currency without a central emblem.
    paper(im, (4, 4, 38, 38), 17, "#fff0c4", "#ffe2a1", "#c99850", 2)
    paper(im, (17, 16, 51, 50), 17, "#ffe9b2", "#ffd681", "#b67e37", 2)
    d = ImageDraw.Draw(im)
    ellipse(d, (23, 22, 45, 44), outline="#dcaf67", width=1)
    save("Coin", im, size)


def preview():
    """Static layout preview made from the exact exported UI sprites."""
    base = Image.open(OUT / "Panel.png").convert("RGBA")

    def paste(name, x, y, size=None):
        sprite = Image.open(OUT / f"{name}.png").convert("RGBA")
        if size:
            sprite = sprite.resize(size, Image.Resampling.LANCZOS)
        base.alpha_composite(sprite, (x, y))

    paste("UpgradeMark", 64, 25)
    paste("BuildingCard", 60, 130)
    paste("Food", 80, 153, (112, 112))
    paste("CapacityStrip", 60, 311)
    paste("CostStrip", 205, 427)
    paste("Coin", 446, 436, (50, 50))
    paste("LaterButton", 180, 520)
    paste("UpgradeButton", 380, 520)
    fonts = Path(__file__).resolve().parents[2] / "Assets/_ResortEmpire/Art/Shared/Fonts/rubik"

    def font(name, size):
        return ImageFont.truetype(fonts / f"rubik-{name}.ttf", size)

    d = ImageDraw.Draw(base)
    ink = "#512912"

    def label(text, box, weight, size, color, align="left"):
        x, y, w, h = box
        face = font(weight, size)
        bounds = d.textbbox((0, 0), text, font=face)
        tw, th = bounds[2] - bounds[0], bounds[3] - bounds[1]
        px = x if align == "left" else x + (w - tw) / 2 if align == "center" else x + w - tw
        py = y + (h - th) / 2 - bounds[1]
        d.text((round(px), round(py)), text, fill=color, font=face)

    label("UPGRADE AVAILABLE!", (180, 43, 660, 56), "bold", 34, ink)
    label("Restaurant", (220, 161, 560, 46), "bold", 32, ink)
    label("More seats shorten the queue!", (220, 211, 560, 42), "regular", 24, "#5c666e")
    label("Food Capacity", (90, 330, 440, 50), "regular", 27, ink)
    value_font = font("bold", 33)
    old, new = "6 -> ", "9"
    old_width = d.textlength(old, font=value_font)
    new_width = d.textlength(new, font=value_font)
    start = 810 - old_width - new_width
    label(old, (start, 330, old_width, 50), "bold", 33, ink)
    label(new, (start + old_width, 330, new_width, 50), "bold", 33, "#0baf75")
    label("UPGRADE COST", (229, 440, 205, 43), "semibold", 23, ink)
    label("200", (513, 438, 160, 46), "bold", 31, ink)
    label("LATER", (180, 520, 180, 72), "semibold", 26, ink, "center")
    label("UPGRADE NOW", (380, 520, 350, 72), "bold", 26, WHITE, "center")
    PREVIEW.parent.mkdir(parents=True, exist_ok=True)
    base.save(PREVIEW)


if __name__ == "__main__":
    panel()
    card()
    strip()
    cost_strip()
    button("UpgradeButton", (350, 72), True)
    button("LaterButton", (180, 72), False)
    for service in ("Rooms", "Drinks", "Food", "Relax", "OceanView"):
        service_icon(service)
    upgrade_mark()
    coin()
    preview()
