import sys
import unittest
from io import BytesIO
from pathlib import Path

from PIL import Image, ImageDraw

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "yellow-dual-exposure"))
from roe_sign import detect_roe_sign


class YellowRoeTest(unittest.TestCase):
    def photograph(self, side=None, glare=False):
        image = Image.new("RGB", (240, 180), "#dddddd")
        draw = ImageDraw.Draw(image)
        draw.ellipse((49, 45, 191, 141), fill=(81, 75, 43))
        draw.rectangle((20, 150, 215, 159), fill=(205, 110, 30))
        if glare:
            draw.ellipse((83, 83, 98, 100), fill=(255, 251, 164))
        if side is not None:
            x = 90 if side == "left" else 144
            draw.ellipse((x, 84, x+18, 103), fill=(174, 90, 34))
        buf = BytesIO()
        image.save(buf, "JPEG")
        return buf

    def test_one_side_is_enough(self):
        for side in ("left", "right"):
            with self.subTest(side=side):
                self.assertIs(detect_roe_sign(self.photograph(side)), True)

    def test_exclude_glare_and_colour_outside_shell(self):
        self.assertIs(detect_roe_sign(self.photograph(glare=True)), False)

    def test_unreadable_is_not_negative(self):
        buf = BytesIO()
        Image.new("RGB", (240, 180)).save(buf, "JPEG")
        self.assertIsNone(detect_roe_sign(buf))
