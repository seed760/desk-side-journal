"""Prepare display-sized copies from the project's original transparent artwork."""
from pathlib import Path
from PIL import Image, ImageChops

project = Path(__file__).resolve().parents[1]
source = project.parent / "meishu" / "ba31e730-3450-4278-a674-76870f33390b.png"
out = project / "art"
out.mkdir(exist_ok=True)
original = Image.open(source).convert("RGBA")
# This new rendering is registered to the previous pose. Its alpha includes
# a dark backdrop to the right and below the figure. Keep the new colours
# inside the clean silhouette from the previous transparent export.
with Image.open(project.parent / "meishu" / "daiji.png") as silhouette:
    if silhouette.size != original.size:
        raise ValueError("The silhouette and new artwork must share the same canvas")
    alpha = silhouette.getchannel("A")
alpha = ImageChops.darker(alpha, original.getchannel("A"))
original.putalpha(alpha.point(lambda x: 0 if x <= 12 else x))
bounds = alpha.point(lambda x: 255 if x > 32 else 0).getbbox()
if not bounds:
    raise ValueError("The idle artwork has no visible pixels")
left, top, right, bottom = bounds
padding = 8
figure = original.crop((left-padding, top-padding, right+padding, bottom+padding))
figure.thumbnail((820, 820), Image.Resampling.LANCZOS)
figure.save(out / "idle.png", optimize=True)

# The user-supplied portrait has the face above the toy, slightly left of center.
portrait = original.crop((421, 75, 886, 540))
portrait = portrait.resize((256, 256), Image.Resampling.LANCZOS)
portrait.save(out / "portrait.png", optimize=True)
portrait.save(out / "pet.ico", sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)])
