import sys
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from intake_weight import IntakeWeight


class FinalWeightTests(unittest.TestCase):
    def test_wait_freeze_unload_and_rearm_for_equal_weight(self):
        scale = IntakeWeight()
        state = {"hardware_online": True, "live_enabled": True, "inputs": {"door": 1}}
        def weigh(g, stable):
            return scale.update(state, {"source": "live", "instant_g": g, "weight_g": g, "stable": stable})
        self.assertIsNone(weigh(300, False))
        self.assertIsNone(weigh(312.54, True))
        state["work"] = {"mode": "Intake", "id": "one", "reference": "A"}
        self.assertIsNone(weigh(312.54, True))
        for _ in range(3):
            weigh(0, True)
        first = weigh(312.54, True)
        self.assertEqual(first["grams"], 312.5)
        self.assertEqual(weigh(312.9, False), first)
        self.assertEqual(weigh(313.0, True), first)
        for _ in range(3):
            weigh(0, False)
        self.assertIsNone(scale.final)
        second = weigh(312.54, True)
        self.assertNotEqual(first["id"], second["id"])
        state["physical_flow"] = {"session_no": "output"}
        self.assertIsNone(weigh(312.54, True))
