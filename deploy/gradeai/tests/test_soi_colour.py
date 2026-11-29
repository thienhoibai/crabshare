import sys
import tempfile
import threading
import types
import unittest
from pathlib import Path

from PIL import Image

YELLOW_DIR = Path(__file__).resolve().parent.parent / "yellow-dual-exposure"
if str(YELLOW_DIR) not in sys.path:
    sys.path.insert(0, str(YELLOW_DIR))

import camera_capture  # noqa: E402
import soi_colour  # noqa: E402


def _load_station_module():
    """Nạp station.py độc lập trên máy dev (chỉ cần stub 2 module cục bộ của Pi nếu chưa có)."""
    injected = {}
    if "scale_filter" not in sys.modules:
        sf = types.ModuleType("scale_filter")
        class _DummyScaleFilter:
            METHOD = "median_trimmed"
        sf.ScaleFilter = _DummyScaleFilter
        sys.modules["scale_filter"] = sf
        injected["scale_filter"] = sf
    if "physical_flow" not in sys.modules:
        pf = types.ModuleType("physical_flow")
        pf.PhysicalFlow = object
        pf.RGB = {"off": (0, 0, 0)}
        pf.completed_tags = lambda root: set()
        pf.completed_sessions = lambda root: set()
        sys.modules["physical_flow"] = pf
        injected["physical_flow"] = pf
    import station  # noqa: E402
    return station


def _make_frame(path: Path, top_rgb, right_rgb, size=(820, 616)):
    img = Image.new("RGB", size, (18, 18, 18))
    w, h = size
    for name, rgb in (("top", top_rgb), ("right", right_rgb)):
        if rgb is None:
            continue
        x0, y0, x1, y1 = (round(f * s) for f, s in zip(soi_colour.RAILS[name], (w, h, w, h)))
        for x in range(x0, x1):
            for y in range(y0, y1):
                img.putpixel((x, y), rgb)
    img.save(path, format="JPEG", quality=95)


class CameraCommandTests(unittest.TestCase):
    def _base_config(self):
        return {
            "camera_manual": False,
            "white_exposure_us": 10000,
            "red_exposure_us": 10000,
            "camera_gain": 1.0,
            "camera_wb_red": 1.0,
            "camera_wb_blue": 1.0,
        }

    def test_auto_mode_without_awb_override(self):
        cmd, req = camera_capture.camera_command("rpicam-still", "o.jpg", "m.json", "red", self._base_config())
        self.assertEqual(req["mode"], "auto")
        self.assertNotIn("--awbgains", cmd)
        self.assertNotIn("--shutter", cmd)

    def test_auto_mode_with_locked_awb_override(self):
        cfg = {**self._base_config(), "awbgains_override": (1.6, 1.5)}
        cmd, req = camera_capture.camera_command("rpicam-still", "o.jpg", "m.json", "red", cfg)
        self.assertEqual(req["mode"], "auto_locked_awb")
        self.assertEqual(req["colour_gains"], [1.6, 1.5])
        self.assertIn("--awbgains", cmd)
        self.assertIn("1.6,1.5", cmd)
        self.assertNotIn("--shutter", cmd)

    def test_manual_mode_sets_shutter_gain_and_awb(self):
        cfg = {
            **self._base_config(),
            "camera_manual": True,
            "red_exposure_us": 150000,
            "camera_gain": 3.0,
            "camera_wb_red": 1.6,
            "camera_wb_blue": 1.5,
        }
        cmd, req = camera_capture.camera_command("rpicam-still", "o.jpg", "m.json", "red", cfg)
        self.assertEqual(req["mode"], "manual")
        self.assertIn("--shutter", cmd)
        self.assertIn("150000", cmd)
        self.assertIn("--gain", cmd)
        self.assertIn("3.0", cmd)
        self.assertIn("1.6,1.5", cmd)


class SoiColourTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.root = Path(self.tmp.name)

    def tearDown(self):
        self.tmp.cleanup()

    def test_classifies_three_colours_with_locked_awb(self):
        actual = {"ColourGains": [1.6, 1.5]}
        cases = [
            ("purple", (24, 34, 150), (20, 30, 145)),
            ("white", (125, 130, 165), (120, 128, 160)),
            ("yellow", (195, 118, 22), (188, 112, 24)),
        ]
        for expected, top_rgb, right_rgb in cases:
            p = self.root / f"{expected}.jpg"
            _make_frame(p, top_rgb, right_rgb)
            res = soi_colour.read_soi_colour(p, actual=actual)
            self.assertEqual(res["colour"], expected, msg=f"Sai màu với {expected}: {res}")

    def test_accepts_warm_orange_yellow_real_sample(self):
        p = self.root / "warm_yellow.jpg"
        _make_frame(p, (195, 83, 5), (182, 80, 6))
        res = soi_colour.read_soi_colour(p, actual={"ColourGains": [1.6, 1.5]})
        self.assertEqual(res["colour"], "yellow")

    def test_single_rail_fallback_when_claw_blocks_right_rail(self):
        p = self.root / "claw_blocks_right.jpg"
        _make_frame(p, (195, 115, 20), (8, 8, 8))
        res = soi_colour.read_soi_colour(p, actual={"ColourGains": [1.6, 1.5]})
        self.assertEqual(res["colour"], "yellow")
        self.assertEqual(res.get("single_rail_fallback"), "top")

    def test_rejects_explicit_rail_conflict(self):
        p = self.root / "conflict.jpg"
        _make_frame(p, (195, 115, 20), (24, 34, 150))
        res = soi_colour.read_soi_colour(p, actual={"ColourGains": [1.6, 1.5]})
        self.assertIsNone(res["colour"])
        self.assertEqual(res["reason"], "rail_conflict")

    def test_rejects_unexpected_aspect_ratio(self):
        p = self.root / "wide.jpg"
        _make_frame(p, (195, 115, 20), (195, 115, 20), size=(1280, 720))
        res = soi_colour.read_soi_colour(p, actual={"ColourGains": [1.6, 1.5]})
        self.assertIsNone(res["colour"])
        self.assertEqual(res["reason"], "unexpected_frame")


class DualExposureCaptureTests(unittest.TestCase):
    def setUp(self):
        self.station_mod = _load_station_module()
        self.tmp = tempfile.TemporaryDirectory()
        self.root = Path(self.tmp.name)

    def tearDown(self):
        self.tmp.cleanup()

    def _make_fake_hw(self, initial_cycle_index):
        # Vòng cố định của đèn JSP 3 màu: white -> yellow -> purple
        cycle = ["white", "yellow", "purple"]
        palette = {
            "white": ((125, 130, 165), (120, 128, 160)),
            "yellow": ((195, 118, 22), (188, 112, 24)),
            "purple": ((24, 34, 150), (20, 30, 145)),
        }

        class FakeHw:
            def __init__(self):
                self.idx = initial_cycle_index - 1
                self.red_on = False
                self.light_log = []
                self.camera_calls = []
                self.off_called = 0

            def light(self, channel, on, config, *, require_door=True):
                if channel == "red":
                    if on and not self.red_on:
                        self.idx = (self.idx + 1) % len(cycle)
                    self.red_on = bool(on)
                self.light_log.append((channel, bool(on), cycle[self.idx] if self.red_on else None))

            def camera(self, path, guard, channel, config):
                assert self.red_on, "Đèn soi phải đang bật khi chụp ảnh!"
                colour = cycle[self.idx]
                top_rgb, right_rgb = palette[colour]
                _make_frame(Path(path), top_rgb, right_rgb)
                self.camera_calls.append({"channel": channel, "colour": colour, "config": dict(config)})
                return {
                    "requested": {
                        "mode": "manual" if config.get("camera_manual") else "auto_locked_awb",
                        "exposure_us": config.get("red_exposure_us") if config.get("camera_manual") else None,
                        "gain": config.get("camera_gain") if config.get("camera_manual") else None,
                    },
                    "actual": {
                        "ColourGains": [1.6, 1.5],
                        "ExposureTime": config.get("red_exposure_us", 20000) if config.get("camera_manual") else 20000,
                    },
                    "backend": "rpicam-still",
                }

            def off(self):
                self.red_on = False
                self.off_called += 1

        return FakeHw()

    def _station(self, hw):
        events = []
        st = self.station_mod.Station(self.root, hw, events.append, threading.Event())
        st.wait_for_light = lambda settle_s, guard: guard()
        return st

    def test_purple_skips_white_then_captures_dual_exposure_yellow(self):
        hw = self._make_fake_hw(initial_cycle_index=2)  # lần bật đầu lên purple
        st = self._station(hw)
        cfg = {**self.station_mod.DEFAULTS, "red_confirmed": True, "soi_verify_yellow": True}
        out = self.root / "red.jpg"

        info = st.capture_verified_yellow(out, cfg, lambda: None)

        self.assertTrue(out.is_file())
        self.assertEqual(info["light_colour_confirmed"], "yellow")
        self.assertEqual(info["light_colour_method"], "camera_rails_awb_locked_dual_exposure")
        self.assertTrue(info["skipped_white"])
        # Gồm 3 lần chụp: probe purple, probe yellow, và ảnh final yellow (không tốn chụp white!)
        self.assertEqual([c["colour"] for c in hw.camera_calls], ["purple", "yellow", "yellow"])
        self.assertFalse(hw.camera_calls[0]["config"]["camera_manual"])
        self.assertEqual(hw.camera_calls[0]["config"]["awbgains_override"], (1.6, 1.5))
        # Nhịp 2 phải giữ đèn vàng sáng và chụp 150000 µs / gain 3.0 / awb [1.6, 1.5]
        final_cfg = hw.camera_calls[2]["config"]
        self.assertTrue(final_cfg["camera_manual"])
        self.assertEqual(final_cfg["red_exposure_us"], 150000)
        self.assertEqual(final_cfg["camera_gain"], 3.0)
        self.assertEqual((final_cfg["camera_wb_red"], final_cfg["camera_wb_blue"]), (1.6, 1.5))
        self.assertFalse(hw.red_on)

    def test_white_steps_directly_to_yellow_without_skip(self):
        hw = self._make_fake_hw(initial_cycle_index=0)  # lần bật đầu lên white
        st = self._station(hw)
        cfg = {**self.station_mod.DEFAULTS, "red_confirmed": True, "soi_verify_yellow": True}
        out = self.root / "red.jpg"

        info = st.capture_verified_yellow(out, cfg, lambda: None)

        self.assertTrue(out.is_file())
        self.assertFalse(info["skipped_white"])
        self.assertEqual([c["colour"] for c in hw.camera_calls], ["white", "yellow", "yellow"])
        self.assertEqual(hw.camera_calls[2]["config"]["red_exposure_us"], 150000)
        self.assertFalse(hw.red_on)

    def test_fails_safely_and_turns_off_light_if_yellow_never_confirmed(self):
        class DarkHw:
            def __init__(self):
                self.red_on = False
                self.off_called = 0

            def light(self, channel, on, config, *, require_door=True):
                self.red_on = bool(on)

            def camera(self, path, guard, channel, config):
                _make_frame(Path(path), (5, 5, 5), (5, 5, 5))
                return {"requested": {"mode": "auto_locked_awb"}, "actual": {"ColourGains": [1.6, 1.5]}}

            def off(self):
                self.red_on = False
                self.off_called += 1

        hw = DarkHw()
        st = self._station(hw)
        cfg = {**self.station_mod.DEFAULTS, "red_confirmed": True, "soi_verify_yellow": True}
        out = self.root / "red.jpg"

        with self.assertRaises(RuntimeError):
            st.capture_verified_yellow(out, cfg, lambda: None)

        self.assertFalse(out.exists())
        self.assertFalse(hw.red_on)
        self.assertGreaterEqual(hw.off_called, 1)


if __name__ == "__main__":
    unittest.main()
