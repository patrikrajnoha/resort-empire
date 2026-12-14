"""Render the hand-built Resort Empire wordmark used by the main menu.

Run from any directory with Python and Pillow installed. The Rubik font is
already part of the project, so the lettering and colours are easy to revise.
"""

from math import pi, sin
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont


ROOT = Path(__file__).resolve().parents[2]
FONT = ROOT / "Assets/_ResortEmpire/Art/Shared/Fonts/rubik/rubik-bold.ttf"
OUTPUT = ROOT / "Assets/_ResortEmpire/Art/UI/MainMenu/resort-empire-wordmark.png"

NAVY = (8, 57, 72, 255)
EXTRUSION = (6, 73, 83, 255)
CREAM = (255, 248, 224, 255)
SUN_GOLD = (255, 199, 99, 255)
WAVE_GOLD = (255, 225, 151, 255)
ISLAND_GREEN = (134, 220, 159, 255)
SEA_GLASS = (96, 213, 203, 255)


def main() -> None:
    font = ImageFont.truetype(str(FONT), 260)
    image = Image.new("RGBA", (1360, 650), (0, 0, 0, 0))
    draw = ImageDraw.Draw(image)

    def word(text: str, top: int, colour: tuple[int, int, int, int]) -> None:
        for depth in range(24, 5, -3):
            draw.text(
                (680, top + depth), text, font=font, anchor="mt",
                fill=EXTRUSION, stroke_width=16, stroke_fill=NAVY,
            )
        draw.text(
            (680, top), text, font=font, anchor="mt",
            fill=colour, stroke_width=16, stroke_fill=NAVY,
        )

    word("RESORT", 60, CREAM)
    word("EMPIRE", 302, SUN_GOLD)

    # The counter of the O holds the starting island the player builds on.
    # The mark stays inside the letter's existing navy stroke.
    draw.rounded_rectangle((738, 111, 784, 201), radius=19, fill=NAVY)
    draw.ellipse((750, 120, 772, 142), fill=SUN_GOLD)
    draw.polygon(
        [(737, 166), (747, 152), (754, 154), (765, 141),
         (770, 142), (785, 166)],
        fill=ISLAND_GREEN,
    )
    draw.rounded_rectangle((736, 163, 786, 171), radius=4, fill=WAVE_GOLD)
    draw.arc((744, 173, 779, 188), 15, 165, fill=SEA_GLASS, width=5)

    wave = []
    for x in range(318, 1043, 3):
        progress = (x - 318) / 724
        wave.append((x, 581 + 13 * sin(progress * 4 * pi)))
    draw.line(wave, fill=WAVE_GOLD, width=15, joint="curve")
    draw.ellipse((286, 567, 316, 597), fill=WAVE_GOLD)
    draw.ellipse((1044, 567, 1074, 597), fill=WAVE_GOLD)

    bounds = image.getbbox()
    assert bounds is not None
    padding_x, padding_y = 44, 30
    image = image.crop((
        max(0, bounds[0] - padding_x), max(0, bounds[1] - padding_y),
        min(image.width, bounds[2] + padding_x),
        min(image.height, bounds[3] + padding_y),
    ))
    image.save(OUTPUT)
    print(OUTPUT)


if __name__ == "__main__":
    main()
