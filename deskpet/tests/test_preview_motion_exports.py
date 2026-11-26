"""Regression checks for the Sprite Video Lab comparison preview."""
import json
from pathlib import Path
import sys
import tempfile
import unittest

from PIL import Image

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "tools"))
from preview_motion_exports import read_sequence, read_sheet, render_backgrounds


class PreviewMotionExportsTests(unittest.TestCase):
    def test_sheet_uses_frame_rectangles_preserving_order_padding_and_alpha(self):
        cell_size = (3, 2)
        # Slot 1 is unused. Numbering the bottom cells first exercises both axes.
        positions = [(3, 2), (0, 0), (0, 2)]
        atlas = Image.new("RGBA", (6, 4), (63, 64, 65, 255))
        entries, cells = [], []
        for i, (x, y) in enumerate(positions):
            cell = Image.new("RGBA", cell_size, (0, 0, 0, 0))
            cell.putpixel((1, 0), (80 + i, 120, 240, 96))
            cell.putpixel((1, 1), (20, 35 + i, 45, 255))
            atlas.paste(cell, (x, y))
            cells.append(cell)
            entries.append({
                "index": i, "name": f"frame_{i + 1:03d}.png", "duration_ms": 50,
                "frame": {"x": x, "y": y, "w": 3, "h": 2},
                "sprite": {"x": x, "y": y, "w": 3, "h": 2},
                "source_size": {"w": 3, "h": 2},
            })

        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            atlas.save(root / "fixture.png")
            manifest = root / "sheet.json"
            manifest.write_text(json.dumps({
                "format": "fixed-grid", "image": "fixture.png", "frame_count": 3,
                "width": 6, "height": 4, "columns": 2, "rows": 2,
                "cell_width": 3, "cell_height": 2, "duration_ms": 50,
                "frames": [entries[2], entries[0], entries[1]],
            }), encoding="utf-8")
            frames = list(read_sheet(manifest))

        self.assertEqual(len(frames), 3)
        for frame, cell in zip(frames, cells):
            self.assertEqual((frame.mode, frame.size), ("RGBA", cell_size))
            self.assertEqual(frame.tobytes(), cell.tobytes())

    def test_sequence_uses_manifest_indices_and_file_names(self):
        names = ["z.png", "a.png", "m.png"]
        colors = [(20, 30, 40, 128), (70, 80, 90, 0), (110, 120, 130, 255)]
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            for name, color in zip(names, colors):
                Image.new("RGBA", (1, 1), color).save(root / name)
            Image.new("RGBA", (1, 1), (1, 2, 3, 4)).save(root / "extra.png")
            manifest = root / "frames.json"
            manifest.write_text(json.dumps({
                "format": "frame-sequence", "frame_count": 3,
                "frame_duration_ms": 50, "total_duration_ms": 150,
                "frames": [{"index": i, "source_index": i, "file": names[i],
                            "duration_ms": 50} for i in (2, 0, 1)],
            }), encoding="utf-8")
            frames = list(read_sequence(manifest))

        self.assertEqual([frame.mode for frame in frames], ["RGBA"] * 3)
        self.assertEqual([frame.getpixel((0, 0)) for frame in frames], colors)
        frames[1].putpixel((0, 0), (0, 0, 0, 0))
        self.assertEqual(frames[0].getpixel((0, 0)), colors[0])

    def test_both_backgrounds_apply_straight_alpha_once(self):
        pixels = [(222, 33, 90, 128), (255, 0, 255, 0),
                  (12, 168, 200, 255), (8, 90, 153, 37)]
        frame = Image.new("RGBA", (2, 2))
        frame.putdata(pixels)
        preview = render_backgrounds(frame)
        self.assertEqual((preview.mode, preview.size), ("RGB", (4, 2)))
        for offset, background in [(0, (239, 241, 245)), (2, (58, 65, 81))]:
            for i, (r, g, b, a) in enumerate(pixels):
                expected = tuple((fg * a + bg * (255 - a) + 127) // 255
                                 for fg, bg in zip((r, g, b), background))
                self.assertEqual(preview.getpixel((offset + i % 2, i // 2)), expected)


if __name__ == "__main__":
    unittest.main()
