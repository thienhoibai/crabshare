import sys
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "tft"))
from gradeai_tft import progress_tile, values


class IntakeDisplayTests(unittest.TestCase):
    def setUp(self):
        self.state = {
            "hardware_online": True, "live_enabled": True, "inputs": {"door": 1},
            "reading": {"source": "live", "weight_g": 312.5, "stable": True},
            "last_result": {"crab_tag": "OLD", "complete": True, "grams": 400},
        }

    def test_open_door_shows_live_weight_instead_of_last_graded_crab(self):
        self.assertIsNone(values(self.state)[3])
        self.state["final_intake_weight"] = {"grams": 312.5}
        self.state["reading"]["weight_g"] = 313.0
        status, _, tag, weight, _ = values(self.state)
        self.assertEqual((status, tag, weight), ("Cân khi mở cửa", "—", 312.5))
        self.assertEqual(progress_tile(self.state)[1], "Số cân cuối cùng")

    def test_old_measurement_is_not_a_live_reading(self):
        self.state["reading"] = {"source": "cycle", "weight_g": 400}
        self.assertIsNone(values(self.state)[3])
        self.assertEqual(progress_tile(self.state)[1], "Đang cân…")

    def test_output_grading_still_prompts_to_close_door(self):
        self.state["physical_flow"] = {"session_no": "output", "crab_tag": "NEW"}
        self.assertEqual(values(self.state)[0], "Chờ đóng cửa")
