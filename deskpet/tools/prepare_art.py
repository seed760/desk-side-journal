"""Rebuild the Q-style still, portrait, tray icon and silent idle patches.

Requires Python 3, Pillow, NumPy and opencv-python. The shipped app only needs
the files in deskpet/art. Coordinates in this authoring recipe are specific to
this illustration/shot; match them again when authoring a different character.
"""
import argparse
from pathlib import Path

import cv2
import numpy as np
from PIL import Image


PROJECT = Path(__file__).resolve().parents[1]
SHOT_SIZE = (832, 768)
OUTPUT_HEIGHT = 512
# 8s of original footage: settle, blink, reopen. Cut the prolonged closed-eye
# interval where the camera bobs down and clips the shoes, and the neutral tail.
SOURCE_FRAMES = (*range(0, 32, 2), *range(132, 174, 2))
FPS = 12


def crop_still(original):
    alpha = original.getchannel("A").point(lambda a: a if a > 4 else 0)
    bounds = alpha.getbbox()
    if bounds is None:
        raise ValueError("The Q-style still must have a nonempty alpha channel")
    original.putalpha(alpha)
    left, top, right, bottom = bounds
    bounds = (left - 12, top - 12, right + 12, bottom + 12)
    pic = original.crop(bounds)
    pic = pic.resize((round(pic.width * OUTPUT_HEIGHT / pic.height), OUTPUT_HEIGHT),
                     Image.Resampling.LANCZOS)
    return pic, bounds


class FaceRegistration:
    """Follow stable features in the fringe and face surround, outside the eyes."""
    def __init__(self, original):
        rgb = np.asarray(original.convert("RGB"))
        reference = cv2.resize(rgb, SHOT_SIZE, interpolation=cv2.INTER_AREA)
        self.gray = cv2.cvtColor(reference, cv2.COLOR_RGB2GRAY)
        y, x = np.indices(self.gray.shape, dtype=np.float32)
        surround = ((x - 445) / 153) ** 2 + ((y - 225) / 123) ** 2 < 1
        anchors = surround & ((y < 212) | (x < 347) | (x > 551) | (y > 294))
        self.points = cv2.goodFeaturesToTrack(self.gray, 200, .006, 5,
                                             mask=anchors.astype(np.uint8) * 255)
        if self.points is None or len(self.points) < 12:
            raise ValueError("The reference face has too few tracking features")

    def register(self, frame, index):
        gray = cv2.cvtColor(frame, cv2.COLOR_BGR2GRAY)
        options = dict(winSize=(25, 25), maxLevel=4)
        tracked, valid, _ = cv2.calcOpticalFlowPyrLK(self.gray, gray, self.points, None, **options)
        reverse, back_valid, _ = cv2.calcOpticalFlowPyrLK(gray, self.gray, tracked, None, **options)
        error = np.linalg.norm((self.points - reverse).reshape(-1, 2), axis=1)
        good = (valid.ravel() == 1) & (back_valid.ravel() == 1) & (error < 1.1)
        if good.sum() < 12:
            raise ValueError(f"Face alignment lost at source frame {index}")
        matrix, inliers = cv2.estimateAffinePartial2D(self.points[good], tracked[good], method=cv2.LMEDS)
        if matrix is None or inliers.sum() < 10:
            raise ValueError(f"Face alignment is inconsistent at source frame {index}")
        return matrix


def make_patches(original, still, bounds, capture):
    # Sample the movie only over the opaque face and inside the hairline.
    # Original semitransparent hair, shoes and Kanshan's black paws are retained.
    w, h = still.size
    left, top, right, bottom = bounds
    y, x = np.indices((h, w), dtype=np.float32)
    x = ((x + .5) * (right - left) / w + left) * SHOT_SIZE[0] / original.width - .5
    y = ((y + .5) * (bottom - top) / h + top) * SHOT_SIZE[1] / original.height - .5
    falloff = np.clip((1 - ((x - 445) / 134) ** 2 - ((y - 248) / 91) ** 2) / .55, 0, 1)
    mask = falloff * falloff * (3 - 2 * falloff)
    mask *= np.asarray(still.getchannel("A")) >= 250
    box = Image.fromarray(np.uint8(mask > 0)).getbbox()
    if box is None:
        raise ValueError("No patch overlaps the reference face")
    x1, y1, x2, y2 = box
    mask = mask[y1:y2, x1:x2, None]
    x, y = x[y1:y2, x1:x2], y[y1:y2, x1:x2]
    poster = np.asarray(still.crop(box))
    patch_rgb = poster[:, :, :3]
    registration = FaceRegistration(original)
    patches = []
    for i, index in enumerate(SOURCE_FRAMES):
        capture.set(cv2.CAP_PROP_POS_FRAMES, index)
        ok, frame = capture.read()
        if not ok or frame.shape[:2] != SHOT_SIZE[::-1]:
            raise ValueError(f"Expected a readable 832 x 768 frame at {index}")
        matrix = registration.register(frame, index)
        u = np.float32(matrix[0, 0] * x + matrix[0, 1] * y + matrix[0, 2])
        v = np.float32(matrix[1, 0] * x + matrix[1, 1] * y + matrix[1, 2])
        sampled = cv2.remap(frame, u, v, cv2.INTER_AREA)[:, :, ::-1]
        # Ramp from and to the exact still during the open-eye portions.
        weight = mask * min(1., i / 4, (len(SOURCE_FRAMES) - i - 1) / 5)
        rgb = np.uint8(np.rint(patch_rgb * (1 - weight) + sampled * weight))
        rgba = np.dstack((rgb, poster[:, :, 3]))
        patches.append(Image.fromarray(rgba))
    return box, patches


def check_assets(still, box, patches):
    crop = np.asarray(still.crop(box))
    if any(p.size != patches[0].size or not np.array_equal(np.asarray(p)[:, :, 3], crop[:, :, 3])
           for p in patches):
        raise ValueError("Changing frame dimensions or alpha silhouette")
    for edge in [patches[0], patches[-1]]:
        if not np.array_equal(np.asarray(edge), crop):
            raise ValueError("The animation seam must match the still exactly")
    if not any(np.mean(np.abs(np.asarray(p).astype(np.int16) - crop)) > 4 for p in patches):
        raise ValueError("Expected distinct open-eye and closed-eye frames")
    if still.getchannel("A").getpixel((0, 0)) != 0:
        raise ValueError("Expected a transparent desktop canvas")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--still", type=Path, default=PROJECT.parent / "Q版.png")
    parser.add_argument("--video", type=Path, default=PROJECT.parent / "video.mp4")
    parser.add_argument("--out", type=Path, default=PROJECT / "art")
    args = parser.parse_args()
    with Image.open(args.still) as source:
        if source.size != (1312, 1200) or "A" not in source.getbands():
            raise ValueError("The art recipe expects a 1312 x 1200 transparent reference")
        original = source.convert("RGBA")
    capture = cv2.VideoCapture(str(args.video))
    try:
        if not capture.isOpened() or abs(capture.get(cv2.CAP_PROP_FPS) - 24) > .05:
            raise ValueError("The art recipe expects the supplied 24 fps clip")
        still, bounds = crop_still(original)
        box, patches = make_patches(original, still, bounds, capture)
    finally:
        capture.release()
    check_assets(still, box, patches)
    folder = args.out / "idle-frames"
    folder.mkdir(exist_ok=True, parents=True)
    still.save(args.out / "idle.png", optimize=True)
    portrait = original.crop((448, 53, 988, 593)).resize((256, 256), Image.Resampling.LANCZOS)
    portrait.save(args.out / "portrait.png", optimize=True)
    portrait.save(args.out / "pet.ico", sizes=[(n, n) for n in (16, 24, 32, 48, 64, 128, 256)])
    for i, patch in enumerate(patches):
        patch.save(folder / f"f{i:03}.png", optimize=True)
    x1, y1, x2, y2 = box
    (folder / "clip.txt").write_text(f"{still.width} {still.height} {x1} {y1} {x2-x1} {y2-y1}\n",
                                     encoding="ascii")
    print(f"{still.size} still, {len(patches)} transparent {patches[0].size} patches, {FPS} fps")


if __name__ == "__main__":
    main()
