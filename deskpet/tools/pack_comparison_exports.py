"""Pack the three Sprite Video Lab representations as transparent WPF comparison clips."""
import argparse
from contextlib import closing
from fractions import Fraction
from itertools import chain
from pathlib import Path
import shutil
import subprocess
import tempfile

from PIL import Image

from preview_motion_exports import read_movie, read_sequence, read_sheet


def normalize(frames, destination, width, rate, ffmpeg):
    """Keep every frame on its full canvas and assign the requested playback rate."""
    first = next(frames, None)
    if first is None:
        raise ValueError("Empty source")
    size = (width, max(1, round(first.height * width / first.width)))
    command = [ffmpeg, "-v", "error", "-nostdin", "-f", "rawvideo", "-pix_fmt", "rgba",
               "-s", f"{size[0]}x{size[1]}", "-framerate", str(rate), "-i", "pipe:0",
               "-an", "-c:v", "qtrle", "-pix_fmt", "argb", str(destination)]
    count = 0
    with subprocess.Popen(command, stdin=subprocess.PIPE) as encoder:
        try:
            for frame in chain([first], frames):
                if frame.size != first.size:
                    raise ValueError("Source canvas changed within a clip")
                # Pillow resamples RGBA using premultiplied color and returns straight
                # RGBA, so transparent neighbors do not introduce dark edge colors.
                encoded = frame.resize(size, Image.Resampling.LANCZOS)
                encoder.stdin.write(encoded.tobytes())
                count += 1
        finally:
            encoder.stdin.close()
        if encoder.wait():
            raise RuntimeError("Could not write lossless intermediate MOV")
    return count, first.size


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--sheet", required=True, type=Path, help="sprite-sheet/sheet.json")
    parser.add_argument("--sequence", required=True, type=Path, help="frames/frames.json")
    parser.add_argument("--movie", required=True, type=Path, help="Transparent MOV")
    parser.add_argument("--out", required=True, type=Path, help="Directory for the three ZIP files")
    parser.add_argument("--width", type=int, default=416)
    parser.add_argument("--fps", type=Fraction, default=Fraction(12))
    parser.add_argument("--ffmpeg", default="ffmpeg")
    parser.add_argument("--ffprobe", default="ffprobe")
    args = parser.parse_args()
    if args.fps <= 0 or not 16 <= args.width <= 2048:
        parser.error("Specify a positive frame rate and a width between 16 and 2048")

    packer = Path(__file__).with_name("pack_idle_video.ps1")
    args.out.mkdir(parents=True, exist_ok=True)
    sources = [("sheet", read_sheet(args.sheet)), ("png", read_sequence(args.sequence)),
               ("mov", read_movie(args.movie, args.ffmpeg, args.ffprobe))]
    with tempfile.TemporaryDirectory(dir=args.out) as tmp:
        scratch = Path(tmp)
        expected = None
        for name, frames in sources:
            intermediate = scratch / f"{name}.mov"
            with closing(frames):
                result = normalize(frames, intermediate, args.width, args.fps, args.ffmpeg)
            if expected is not None and result != expected:
                raise ValueError("Compared exports must share their frame count and canvas")
            expected = result
            subprocess.run(["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass",
                            "-File", str(packer), "-Source", str(intermediate),
                            "-Output", str(scratch / f"compare-{name}.zip"),
                            "-Poster", str(scratch / f"{name}.png"), "-Width", str(args.width),
                            "-Ffmpeg", args.ffmpeg, "-Ffprobe", args.ffprobe], check=True)
        for name, _ in sources:
            zip_name = f"compare-{name}.zip"
            # Create the published file in the output directory, so it inherits the
            # project's access permissions rather than the private scratch directory's.
            with tempfile.NamedTemporaryFile(dir=args.out, delete=False) as output:
                staged = Path(output.name)
            try:
                shutil.copyfile(scratch / zip_name, staged)
                staged.replace(args.out / zip_name)
            finally:
                staged.unlink(missing_ok=True)


if __name__ == "__main__":
    main()