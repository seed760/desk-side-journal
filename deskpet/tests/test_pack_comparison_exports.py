"""Lossless image preparation shared by the three WPF motion comparisons."""
from fractions import Fraction
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest

from PIL import Image

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "tools"))
from pack_comparison_exports import normalize
from preview_motion_exports import read_movie


class ComparisonPackingTests(unittest.TestCase):
    def test_normalization_keeps_frame_order_alpha_and_full_canvas_at_chosen_rate(self):
        ffmpeg = os.environ.get("FFMPEG") or shutil.which("ffmpeg")
        ffprobe = os.environ.get("FFPROBE") or shutil.which("ffprobe")
        if not (ffmpeg and ffprobe):
            self.skipTest("Provide FFMPEG and FFPROBE to run the codec round trip")
        first = Image.new("RGBA", (32, 24), (0, 0, 0, 0))
        first.paste((176, 73, 154, 113), (6, 4, 18, 18))
        second = Image.new("RGBA", first.size, (0, 0, 0, 0))
        second.paste((230, 160, 105, 207), (13, 5, 25, 19))
        with tempfile.TemporaryDirectory() as tmp:
            intermediate = Path(tmp) / "frames.mov"
            self.assertEqual(normalize(iter((first, second)), intermediate, 16,
                                       Fraction(12), ffmpeg), (2, (32, 24)))
            probe = subprocess.check_output([ffprobe, "-v", "error", "-select_streams",
                "v:0", "-show_entries", "stream=avg_frame_rate", "-of", "json", str(intermediate)])
            self.assertEqual(json.loads(probe)["streams"][0]["avg_frame_rate"], "12/1")
            decoded = list(read_movie(intermediate, ffmpeg, ffprobe))
        self.assertEqual([im.size for im in decoded], [(16, 12)] * 2)
        for actual, src in zip(decoded, (first, second)):
            expected = src.resize((16, 12), Image.Resampling.LANCZOS)
            self.assertEqual(actual.tobytes(), expected.tobytes())


if __name__ == "__main__":
    unittest.main()