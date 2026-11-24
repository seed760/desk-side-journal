"""Convert constant-rate, magenta-backed footage to a silent, straight-alpha VP9 WebM.

Requires FFmpeg (with libvpx), ffprobe, NumPy and OpenCV.
"""
import argparse
import json
from pathlib import Path
import subprocess
import tempfile

import cv2
import numpy as np


def key_frame(rgb):
    """Unmix edge pixels against the measured screen and nearby foreground colors."""
    color = rgb.astype(np.float32)
    screen = np.median(color[:, [0, -1]], axis=(0, 1))
    screen_strength = min(screen[0], screen[2]) - screen[1]
    if screen_strength < 150:
        raise ValueError("Expected a solid magenta screen at both side borders")
    strength = np.minimum(color[..., 0], color[..., 2]) - color[..., 1]
    # Ignore small variations from H.264 quantization on both sides of the matte.
    clear = strength > screen_strength - 27
    solid = strength < 16
    if not np.any(solid):
        raise ValueError("No foreground pixels found")
    distance, labels = cv2.distanceTransformWithLabels(
        (~solid).astype(np.uint8), cv2.DIST_L2, 5, labelType=cv2.DIST_LABEL_PIXEL
    )
    # For 4:2:0 encoding, hidden pixels should borrow a nearby foreground color.
    nearest = rgb[solid][labels - 1].astype(np.float32)
    rgba = np.empty((*rgb.shape[:2], 4), np.uint8)
    rgba[..., :3] = nearest
    rgba[clear & (distance > 6), :3] = 0
    rgba[..., 3] = np.where(solid, 255, 0)
    edge = ~(solid | clear)
    foreground = nearest[edge]
    # Allow the foreground luminance to change at an ink outline. An opaque
    # dark line next to white hair should not be misread as a transparent wisp.
    magnitude = np.maximum(1., np.sum(foreground * foreground, axis=1))
    brightness = np.sum(foreground * screen, axis=1) / magnitude
    screen_axis = screen - foreground * brightness[:, None]
    contrast = np.sum(screen * screen_axis, axis=1)
    # A nearly black or purple ink sample need not have a meaningful hue.
    # In that case, use it as a fixed dark endpoint.
    ink_axis = screen - foreground
    ink_fraction = np.sum((color[edge] - foreground) * ink_axis, axis=1) / np.sum(ink_axis * ink_axis, axis=1)
    background = np.divide(np.sum(color[edge] * screen_axis, axis=1), contrast,
                           out=ink_fraction, where=contrast > .04 * np.dot(screen, screen))
    alpha = 1 - background
    alpha = np.clip(alpha, 0., 1.)
    # Unmix the source color where it is sufficiently opaque. The nearest solid
    # color stabilizes wisps whose unmix would otherwise amplify codec noise.
    p = alpha[:, None]
    unmix = (color[edge] - (1 - p) * screen) / np.maximum(p, .04)
    weight = np.clip((p - .10) / .45, 0., 1.)
    clean = foreground + weight * (np.clip(unmix, 0., 255.) - foreground)
    excess = np.minimum(clean[:, 0], clean[:, 2]) - clean[:, 1]
    spill = np.maximum(0., excess - 12.)
    clean[:, 0] -= spill
    clean[:, 2] -= spill
    rgba[edge, :3] = np.rint(np.clip(clean, 0., 255.))
    rgba[edge, 3] = np.rint(alpha * 255)
    return rgba


def convert(source, output, ffmpeg, ffprobe):
    if source.resolve() == output.resolve() or output.suffix.lower() != ".webm":
        raise ValueError("Choose a separate .webm output file")
    metadata = subprocess.check_output([
        ffprobe, "-v", "error", "-select_streams", "v:0", "-show_entries",
        "stream=width,height,avg_frame_rate,r_frame_rate,nb_frames", "-of", "json", source,
    ])
    video = json.loads(metadata)["streams"][0]
    width, height = video["width"], video["height"]
    rate = video["avg_frame_rate"]
    if rate == "0/0" or rate != video["r_frame_rate"]:
        raise ValueError("This authoring tool expects constant-frame-rate footage")
    decoder = [ffmpeg, "-nostdin", "-v", "error", "-i", source, "-map", "0:v:0",
               "-fps_mode", "passthrough", "-f", "rawvideo", "-pix_fmt", "rgb24", "pipe:1"]
    encoder = [ffmpeg, "-nostdin", "-v", "error", "-f", "rawvideo",
               "-pix_fmt", "rgba", "-s", f"{width}x{height}", "-r", rate, "-i", "pipe:0",
               "-an", "-c:v", "libvpx-vp9", "-pix_fmt", "yuva420p", "-crf", "31",
               "-b:v", "0", "-row-mt", "1", "-cpu-used", "2", "-threads", "4"]
    output.parent.mkdir(parents=True, exist_ok=True)
    # A sibling file inherits the export directory's access rules on Windows.
    with tempfile.NamedTemporaryFile(dir=output.parent, suffix=".webm", delete=False) as temp:
        candidate = Path(temp.name)
    try:
        with (subprocess.Popen(decoder, stdout=subprocess.PIPE) as reader,
              subprocess.Popen([*encoder, "-y", candidate], stdin=subprocess.PIPE) as writer):
            count = 0
            try:
                while raw := reader.stdout.read(width * height * 3):
                    frame = np.frombuffer(raw, np.uint8).reshape(height, width, 3)
                    writer.stdin.write(key_frame(frame).tobytes())
                    count += 1
                writer.stdin.close()
                if reader.wait() or writer.wait() or not count:
                    raise RuntimeError("Video decoding or encoding failed")
                if video.get("nb_frames", "N/A") != "N/A" and count != int(video["nb_frames"]):
                    raise ValueError(f"Decoded {count} frames, expected {video['nb_frames']}")
            finally:
                reader.stdout.close()
                if reader.poll() is None:
                    reader.kill()
                if writer.poll() is None:
                    writer.kill()
        candidate.replace(output)
    finally:
        candidate.unlink(missing_ok=True)
    print(f"{count} frames, {width} x {height}, {rate} fps -> {output}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--ffmpeg", default="ffmpeg")
    parser.add_argument("--ffprobe", default="ffprobe")
    args = parser.parse_args()
    convert(args.source, args.output, args.ffmpeg, args.ffprobe)
