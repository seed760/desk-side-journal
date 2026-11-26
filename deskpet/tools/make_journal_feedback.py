"""Rebuild the original notebook cursors and interaction sounds. Requires Pillow."""

from pathlib import Path
import math
import random
import struct
import wave

from PIL import Image, ImageDraw


DEST = Path(__file__).resolve().parents[1] / "art" / "notebook"
INK = "#315373"
SIZE = 256


def cursor_art(pencil):
    image = Image.new("RGBA", (SIZE, SIZE))
    draw = ImageDraw.Draw(image)

    def points(coords):
        return [(round(x * SIZE / 32), round(y * SIZE / 32)) for x, y in coords]

    def polygon(coords, fill, outline=None, stroke=1):
        vertices = points(coords)
        draw.polygon(vertices, fill=fill)
        if outline:
            draw.line(vertices + vertices[:1], fill=outline, width=round(stroke * SIZE / 32), joint="curve")

    def line(coords, color, width):
        draw.line(points(coords), fill=color, width=round(width * SIZE / 32), joint="curve")

    if pencil:
        # The actual hotspot is the graphite tip, so a click still sets the exact caret.
        polygon([(3, 28), (5.8, 18.7), (21, 3.4), (23.8, 2.5), (28, 6.4),
                 (27.4, 9.3), (12, 25.1)], "#FEF7E8", "#FFFFFF", 2.8)
        polygon([(3, 28), (5.8, 18.7), (20, 4.2), (26.5, 10), (12, 25.1)], "#80B8DB", INK, 1.4)
        polygon([(3, 28), (5.8, 18.7), (8.4, 19.3), (9, 21.8), (11.3, 22.2), (12, 25.1)], "#F6D6AB", INK, .8)
        polygon([(3, 28), (4.4, 23.7), (7.4, 26.5)], INK)
        line([(8.5, 18.9), (20.2, 7.1)], "#F0FAFF", 1.4)
        line([(11, 22), (23.5, 9.5)], "#4C85AA", 1.1)
        polygon([(18.9, 5.5), (21, 3.4), (23.8, 2.5), (28, 6.4), (27.4, 9.3), (25.5, 11)], "#F0A9B6", INK, 1.15)
        polygon([(18.5, 5.9), (20.2, 4.3), (26.8, 9.9), (25.3, 11.5)], "#F5D295", INK, .85)
    else:
        # Folded note with its tail divided into a pale face and blue underside.
        contour = [(3, 2.5), (25.6, 13.7), (17.7, 16.6), (22.5, 23.7),
                   (18.7, 26.3), (14.2, 18.6), (9, 24.4)]
        polygon(contour, "#F1FAFF", "white", 3)
        polygon(contour, "#E7F6FF", INK, 1.65)
        polygon([(5.3, 5.7), (15.6, 16), (21.4, 23.3), (18.8, 25), (13.9, 17.2), (9.7, 22.3)],
                "#91BDDE")
        line([(5.8, 5.9), (15.8, 15.8), (23, 13.8)], "#6294B9", .8)
        polygon([(23.8, 20.9), (25, 23.8), (28, 25.1), (25.1, 26.5), (24, 29.4),
                 (22.8, 26.4), (19.8, 25.2), (22.7, 23.9)], "#F6D293", "#6D6B77", 1)
    return image


def write_cursor(name, pencil, hotspot):
    art = cursor_art(pencil)
    variants = []
    for size in (32, 48, 64):
        frame = art.resize((size, size), Image.Resampling.LANCZOS)
        pixels = frame.transpose(Image.Transpose.FLIP_TOP_BOTTOM).tobytes("raw", "BGRA")
        mask_stride = ((size + 31) // 32) * 4
        mask = bytearray(mask_stride * size)
        for y in range(size):
            for x in range(size):
                if frame.getpixel((x, size - 1 - y))[3] == 0:
                    mask[y * mask_stride + x // 8] |= 0x80 >> (x % 8)
        header = struct.pack("<IiiHHIIiiII", 40, size, 2 * size, 1, 32, 0, len(pixels), 0, 0, 0, 0)
        variants.append((size, header + pixels + mask))
    directory = bytearray(struct.pack("<HHH", 0, 2, len(variants)))
    offset = len(directory) + 16 * len(variants)
    for size, frame in variants:
        directory.extend(struct.pack("<BBBBHHII", size, size, 0, 0,
                                     round(hotspot[0] * size / 32), round(hotspot[1] * size / 32),
                                     len(frame), offset))
        offset += len(frame)
    (DEST / (name + ".cur")).write_bytes(directory + b"".join(frame for _, frame in variants))


def write_sound(name, page):
    rate = 22050
    duration = .32 if page else .115
    noise = random.Random(427 if page else 743)
    last = 0
    samples = bytearray()
    for i in range(round(duration * rate)):
        t = i / rate
        current = noise.uniform(-1, 1)
        if page:
            # Broad rustle, then a shorter, higher crease as the sheet settles.
            envelope = math.exp(-((t - .105) / .065) ** 2) + .62 * math.exp(-((t - .234) / .034) ** 2)
            texture = .75 + .25 * math.sin(2 * math.pi * (68 * t + 260 * t * t))
            value = .115 * envelope * (current - .64 * last) * texture
        else:
            # A soft pencil tapping the desk, with a short wood resonance.
            body = .64 * math.sin(2 * math.pi * 850 * t) + .25 * math.sin(2 * math.pi * 1390 * t)
            value = .145 * math.exp(-t * 55) * body + .07 * math.exp(-t * 240) * current
        fade = min(1, t / .002, (duration - t) / .008)
        samples.extend(struct.pack("<h", round(32767 * value * fade)))
        last = current
    with wave.open(str(DEST / (name + ".wav")), "wb") as file:
        file.setparams((1, 2, rate, 0, "NONE", "not compressed"))
        file.writeframes(samples)


if __name__ == "__main__":
    DEST.mkdir(parents=True, exist_ok=True)
    write_cursor("paper-arrow", False, (3, 3))
    write_cursor("pencil", True, (3, 28))
    write_sound("pencil-tap", False)
    write_sound("turn-page", True)
