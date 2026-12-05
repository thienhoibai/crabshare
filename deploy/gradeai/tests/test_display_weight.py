import sys
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from display_weight import DisplayWeight


class DisplayWeightTests(unittest.TestCase):
    def setUp(self):
        self.display = DisplayWeight()
        self.state = {"hardware_online": True, "live_enabled": True, "inputs": {"door": 0}}

    def expect(self, status, grams=None, **event):
        self.state.update(event)
        self.display.observe(self.state)
        self.assertEqual(self.display.result(self.state), (status, grams))

    def test_idle_and_armed_never_publish_live_samples(self):
        for value in (12.9, 535.2, 0):
            self.expect("waiting", phase="ready", reading={"weight_g": value, "stable": True})
        self.expect("waiting", armed=True)
        self.expect("offline", hardware_online=False)

    def test_active_run_does_not_borrow_a_previous_result(self):
        self.expect("weighing", phase="weighing", busy=True, operation_id="new",
                    cycle_progress={"operation_id": "old", "final_grams": 320})
        self.expect("weighing", cycle_progress={"operation_id": "new", "step": "weighing"})
        self.expect("final", 310.25, phase="distance",
                    cycle_progress={"operation_id": "new", "run_id": "r", "final_grams": 310.25})
        self.expect("waiting", phase="cancelled")

    def test_opening_door_releases_saved_result_even_after_reclosing(self):
        self.expect("final", 310.25, busy=False, phase="done", cycle_progress={"run_id": "r"},
                    last_result={"run_id": "r", "complete": True, "grams": 310.25})
        self.expect("waiting", inputs={"door": 1})
        self.expect("waiting", inputs={"door": 0})
