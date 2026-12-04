import sys
import unittest
from pathlib import Path
from struct import unpack
from threading import Event
from unittest.mock import Mock, call, patch

from PIL import Image

TFT_DIR = Path(__file__).resolve().parent.parent / "tft"
if str(TFT_DIR) not in sys.path:
    sys.path.insert(0, str(TFT_DIR))

import gradeai_tft_monitor as monitor  # noqa: E402


class TftMonitorTests(unittest.TestCase):
    def test_native_sender_is_limited_to_pi_model_and_preserves_binary_data(self):
        driver = Mock()
        driver.gradeai_tft_gpio_open.return_value = 123
        with patch.object(Path, "read_bytes", return_value=b"Raspberry Pi 3 Model B Plus Rev 1.3"), \
             patch.object(Path, "is_file", return_value=True), \
             patch.object(monitor, "CDLL", return_value=driver):
            with monitor.fast_sender() as send:
                gpio = Mock()
                display = monitor.Display(gpio, 2, monitor.PINS, send_bytes=send)
                display.command(0x2C, bytearray(b"\x00\xf8"))
            gpio.gpio_write.assert_has_calls([
                call(2, 7, 0), call(2, 25, 0), call(2, 25, 1), call(2, 7, 1),
            ])
        self.assertEqual(driver.gradeai_tft_gpio_send.call_args_list, [
            call(123, b"\x2c", 1), call(123, b"\x00\xf8", 2),
        ])
        driver.gradeai_tft_gpio_close.assert_called_once_with(123)

        with patch.object(Path, "read_bytes", return_value=b"Raspberry Pi 5"), \
             patch.object(monitor, "CDLL") as load_driver:
            with monitor.fast_sender() as send:
                self.assertIsNone(send)
            load_driver.assert_not_called()

    def test_distant_changes_send_only_changed_pixels_in_each_rotation(self):
        before = Image.new("RGB", (240, 240))
        after = before.copy()
        after.putpixel((17, 24), (255, 0, 0))
        after.putpixel((157, 209), (0, 255, 0))
        for rotation in (0, 90, 180, 270):
            with self.subTest(rotation=rotation):
                panel = Mock()
                target = after.rotate(rotation)
                reference = before.rotate(rotation)
                monitor.send_frame(panel, target, reference)
                commands = [call.args for call in panel.command.call_args_list]
                self.assertEqual(len(commands), 6)
                for start in (0, 3):
                    (col, col_data), (row, row_data), (data, pixels) = commands[start:start + 3]
                    self.assertEqual((col, row, data), (0x2A, 0x2B, 0x2C))
                    x, right = unpack(">HH", col_data)
                    y, bottom = unpack(">HH", row_data)
                    self.assertEqual((x, y), (right, bottom))
                    color = target.getpixel((x, y))
                    self.assertIn(color, ((255, 0, 0), (0, 255, 0)))
                    self.assertEqual(pixels, b"\xf8\x00" if color[0] else b"\x07\xe0")
                panel.reset_mock()
                monitor.send_frame(panel, target, target)
                panel.command.assert_not_called()

    def test_contiguous_changes_do_not_pay_for_extra_windows(self):
        before = Image.new("RGB", (240, 240))
        after = before.copy()
        after.paste((255, 0, 0), (47, 50, 105, 80))
        self.assertEqual(list(monitor.changed_regions(after, before)), [(47, 50, 105, 80)])

    def test_weight_and_progress_render_while_network_probe_is_pending(self):
        network_started = Event()
        network_release = Event()
        ready = {
            "hardware_online": True,
            "inputs": {"door": 0},
            "physical_flow": {"actual_colour": "blue", "crab_tag": "CS-2611-T1-004"},
        }
        weighing = dict(ready, busy=True, phase="weighing", reading={"weight_g": 218.9})

        def slow_network(*_):
            network_started.set()
            network_release.wait(2)
            return True, False, ""

        def next_state():
            self.assertTrue(network_started.wait(1))
            try:
                return next(snapshots)
            except StopIteration:
                network_release.set()
                raise

        snapshots = iter((ready, {}, weighing))
        frames = []

        def capture_frame(_panel, image, _previous=None):
            self.assertFalse(network_release.is_set())
            frames.append(image.tobytes())

        with patch.object(monitor, "probe_network", side_effect=slow_network), \
             patch.object(monitor, "read_state", side_effect=next_state), \
             patch.object(monitor, "send_frame", side_effect=capture_frame), \
             patch.object(monitor, "STATION_INTERVAL", 0):
            with self.assertRaises(StopIteration):
                monitor.run_display(Mock(), "wlan0", "eth0", 270)

        self.assertEqual(frames, [
            monitor.frame_for("boot", {}).rotate(270).tobytes(),
            monitor.frame_for("connecting", ready).rotate(270).tobytes(),
            monitor.frame_for("connecting", weighing).rotate(270).tobytes(),
        ])


if __name__ == "__main__":
    unittest.main()
