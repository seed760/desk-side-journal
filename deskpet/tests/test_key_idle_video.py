"""Run with python -m unittest discover -s deskpet/tests -p test_key_idle_video.py."""
from pathlib import Path
import sys
import unittest

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "tools"))
from key_idle_video import key_frame


class MagentaMatteTests(unittest.TestCase):
    screen = np.array([252, 4, 239], dtype=np.uint8)

    def test_screen_and_interior_hole_clear_without_removing_ink(self):
        image = np.full((24, 36, 3), self.screen, dtype=np.uint8)
        image[4:20, 8:28] = [16, 14, 23]
        image[8:16, 12:24] = self.screen
        keyed = key_frame(image)
        self.assertTrue(np.all(keyed[:, :3, 3] == 0))
        self.assertTrue(np.all(keyed[8:16, 12:24, 3] == 0))
        np.testing.assert_array_equal(keyed[6, 12], [16, 14, 23, 255])
        np.testing.assert_array_equal(keyed[0, 0], [0, 0, 0, 0])

    def test_known_half_coverage_restores_hair_cloth_and_dark_ink(self):
        for paint in ([232, 236, 247], [98, 148, 196], [3, 0, 3]):
            with self.subTest(paint=paint):
                image = np.full((16, 32, 3), self.screen, dtype=np.uint8)
                image[3:13, 12:20] = paint
                image[3:13, 11] = np.rint(.5 * self.screen + .5 * np.array(paint))
                keyed = key_frame(image)
                pixel = keyed[8, 11]
                self.assertAlmostEqual(int(pixel[3]), 128, delta=3)
                np.testing.assert_allclose(pixel[:3], paint, atol=4)
                np.testing.assert_array_equal(keyed[8, 15], [*paint, 255])

    def test_keeps_contours_darker_than_nearby_white_fill(self):
        image = np.full((10, 20, 3), self.screen, dtype=np.uint8)
        image[2:8, 7:13] = [240, 240, 240]
        # The nearest solid sample is the white fill, but the artist used a
        # much darker stroke here, with about 80% foreground coverage.
        image[2:8, 6] = np.rint(.2 * self.screen + .8 * 32)
        keyed = key_frame(image)
        self.assertAlmostEqual(int(keyed[5, 6, 3]), 204, delta=3)
        np.testing.assert_allclose(keyed[5, 6, :3], [32, 32, 32], atol=3)

    def test_rejects_unsupported_backdrops(self):
        with self.assertRaisesRegex(ValueError, "magenta"):
            key_frame(np.zeros((12, 12, 3), np.uint8))
        with self.assertRaisesRegex(ValueError, "foreground"):
            key_frame(np.full((12, 12, 3), self.screen, np.uint8))


if __name__ == "__main__":
    unittest.main()
