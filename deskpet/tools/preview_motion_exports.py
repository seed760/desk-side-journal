"""Render three Sprite Video Lab exports at the selected source frame rate."""
import argparse
from contextlib import closing
from fractions import Fraction
import json
from pathlib import Path
import subprocess
import tempfile

from PIL import Image


LIGHT = (239, 241, 245)
DARK = (58, 65, 81)


def manifest_frames(path):
    data = json.loads(path.read_text(encoding="utf-8-sig"))
    frames = sorted(data["frames"], key=lambda item: item["index"])
    if not frames or [item["index"] for item in frames] != list(range(data["frame_count"])):
        raise ValueError(f"Missing or duplicated frame index in {path}")
    return data, frames


def read_sheet(manifest_path):
    data, frames = manifest_frames(manifest_path)
    if data["format"] != "fixed-grid":
        raise ValueError("The preview expects an untrimmed fixed-grid export")
    with Image.open(manifest_path.parent / data["image"]) as sheet:
        for item in frames:
            rect = item["frame"]
            x, y, w, h = (rect[key] for key in ("x", "y", "w", "h"))
            # The exporter may centre a smaller sprite inside this full cell.
            # Retain its surrounding transparent pixels and original position.
            if min(x, y) < 0 or min(w, h) <= 0 or x + w > sheet.width or y + h > sheet.height:
                raise ValueError("Sprite rectangle falls outside the sheet")
            yield sheet.crop((x, y, x + w, y + h)).convert("RGBA")


def read_sequence(manifest_path):
    _, frames = manifest_frames(manifest_path)
    for item in frames:
        with Image.open(manifest_path.parent / item["file"]) as frame:
            yield frame.convert("RGBA")


def read_movie(path, ffmpeg, ffprobe):
    probe = subprocess.check_output([
        ffprobe, "-v", "error", "-select_streams", "v:0", "-show_entries",
        "stream=width,height", "-of", "json", str(path),
    ])
    stream = json.loads(probe)["streams"][0]
    size = (stream["width"], stream["height"])
    frame_bytes = size[0] * size[1] * 4
    command = [ffmpeg, "-v", "error", "-nostdin", "-i", str(path), "-map",
               "0:v:0", "-an", "-fps_mode", "passthrough", "-pix_fmt", "rgba",
               "-f", "rawvideo", "pipe:1"]
    with subprocess.Popen(command, stdout=subprocess.PIPE) as decoder:
        try:
            while True:
                pixels = decoder.stdout.read(frame_bytes)
                if not pixels:
                    break
                if len(pixels) != frame_bytes:
                    raise ValueError("Partial MOV frame")
                yield Image.frombytes("RGBA", size, pixels)
            if decoder.wait():
                raise RuntimeError("FFmpeg could not decode the complete MOV")
        finally:
            decoder.stdout.close()
            if decoder.poll() is None:
                decoder.kill()


def render_backgrounds(frame):
    """Show the whole canvas twice at 1:1, blending straight RGBA once."""
    preview = Image.new("RGB", (frame.width * 2, frame.height), LIGHT)
    preview.paste(DARK, (frame.width, 0, preview.width, preview.height))
    alpha = frame.getchannel("A")
    rgb = frame.convert("RGB")
    preview.paste(rgb, (0, 0), alpha)
    preview.paste(rgb, (frame.width, 0), alpha)
    return preview


def encode(frames, path, rate, ffmpeg):
    first = next(frames, None)
    if first is None:
        raise ValueError("Empty export")
    command = [ffmpeg, "-v", "error", "-nostdin", "-f", "rawvideo", "-pixel_format",
               "rgb24", "-video_size", f"{first.width * 2}x{first.height}",
               "-framerate", str(rate), "-i", "pipe:0", "-an", "-c:v", "libx264",
               "-preset", "fast", "-crf", "12", "-pix_fmt", "yuv420p",
               "-movflags", "+faststart", "-y", str(path)]
    count = 0
    with subprocess.Popen(command, stdin=subprocess.PIPE) as encoder:
        try:
            frame = first
            while frame is not None:
                if frame.size != first.size:
                    raise ValueError("Frame canvas changed within the clip")
                encoder.stdin.write(render_backgrounds(frame).tobytes())
                count += 1
                frame = next(frames, None)
        finally:
            encoder.stdin.close()
        if encoder.wait():
            raise RuntimeError(f"FFmpeg failed to write {path.name}")
    return count, first.size


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--sheet", required=True, type=Path, help="sheet.json")
    parser.add_argument("--sequence", required=True, type=Path, help="frames.json")
    parser.add_argument("--movie", required=True, type=Path)
    parser.add_argument("--fps", required=True, type=Fraction,
                        help="Original source fps divided by the sampling stride")
    parser.add_argument("--out", required=True, type=Path)
    parser.add_argument("--ffmpeg", default="ffmpeg")
    parser.add_argument("--ffprobe", default="ffprobe")
    args = parser.parse_args()
    if args.fps <= 0:
        parser.error("--fps must be positive")
    sources = [
        ("01-精灵图集.mp4", read_sheet(args.sheet)),
        ("02-PNG帧序列.mp4", read_sequence(args.sequence)),
        ("03-透明MOV.mp4", read_movie(args.movie, args.ffmpeg, args.ffprobe)),
    ]
    args.out.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=args.out) as temp:
        expected = None
        for name, frames in sources:
            with closing(frames):
                result = encode(frames, Path(temp) / name, args.fps, args.ffmpeg)
            if expected is not None and expected != result:
                raise ValueError("Exports differ in frame count or canvas size")
            expected = result
        for name, _ in sources:
            (Path(temp) / name).replace(args.out / name)
    print(f"{expected[0]} frames per clip at {args.fps} fps, "
          f"{float(expected[0] / args.fps):.3f} s; saved to {args.out}")


if __name__ == "__main__":
    main()
