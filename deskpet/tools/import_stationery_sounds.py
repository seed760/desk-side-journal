"""Import two CC0 Kenney ZIPs into the notebook. Requires NumPy and pygame."""

import argparse
import io
import os
from pathlib import Path
import wave
import zipfile

os.environ["SDL_AUDIODRIVER"] = "dummy"
os.environ["PYGAME_HIDE_SUPPORT_PROMPT"] = "1"

import numpy as np
from pygame import mixer


RATE = 22050
OUTPUT = Path(__file__).resolve().parents[1] / "art" / "notebook" / "sounds"
# Sound bank, clip name, normalized peak. Keep blank clicks quieter than actions.
SOUNDS = {
    "paper-page": ("rpg", "bookFlip2", .41),
    "paper-button": ("interface", "click_001", .34),
    "paper-blank": ("interface", "tick_004", .23),
    "pencil-page": ("rpg", "bookFlip3", .40),
    "pencil-button": ("interface", "pluck_001", .31),
    "pencil-blank": ("interface", "scratch_002", .24),
    "wood-page": ("rpg", "bookFlip1", .42),
    "wood-button": ("rpg", "bookPlace1", .36),
    "wood-blank": ("interface", "drop_001", .23),
}


def convert(ogg, peak):
    sound = mixer.Sound(file=io.BytesIO(ogg))
    samples = np.frombuffer(sound.get_raw(), dtype="<i2").astype(float)
    magnitude = np.abs(samples)
    audible = np.flatnonzero(magnitude > magnitude.max() * .003)
    if audible.size == 0:
        raise ValueError("Source clip contains no audible samples")
    start = max(0, audible[0] - RATE // 250)
    end = min(samples.size, audible[-1] + RATE // 60)
    trimmed = samples[start:end].copy()
    trimmed *= peak * 32767 / magnitude.max()
    for reverse, milliseconds in [(False, 1), (True, 5)]:
        ramp = trimmed[::-1] if reverse else trimmed
        count = min(ramp.size // 2, RATE * milliseconds // 1000)
        ramp[:count] *= np.linspace(0, 1, count)
    return trimmed.round().astype("<i2").tobytes()


def write_wav(path, pcm):
    with wave.open(str(path), "wb") as wav:
        wav.setparams((1, 2, RATE, 0, "NONE", "not compressed"))
        wav.writeframes(pcm)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("rpg", type=Path, help="Original Kenney RPG Audio ZIP")
    parser.add_argument("interface", type=Path, help="Original Kenney Interface Sounds ZIP")
    parser.add_argument("--preview", type=Path, help="Also write a comparison in paper, pencil, wood order")
    args = parser.parse_args()
    OUTPUT.mkdir(parents=True, exist_ok=True)
    mixer.init(frequency=RATE, size=-16, channels=1, allowedchanges=0)
    try:
        with zipfile.ZipFile(args.rpg) as rpg, zipfile.ZipFile(args.interface) as interface:
            libraries = {"rpg": rpg, "interface": interface}
            sequence = bytearray()
            for cue, (bank, clip, peak) in SOUNDS.items():
                pcm = convert(libraries[bank].read("Audio/" + clip + ".ogg"), peak)
                write_wav(OUTPUT / (cue + ".wav"), pcm)
                sequence.extend(pcm)
                sequence.extend(bytes(2 * int(RATE * (.85 if cue.endswith("blank") else .32))))
            if args.preview:
                write_wav(args.preview, sequence)
    finally:
        mixer.quit()


if __name__ == "__main__":
    main()
