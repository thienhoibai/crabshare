"""One final weight per load. The scale filter decides when a sample is stable."""
import math
import uuid


def intake_mode(state):
    return ((state.get("work") or {}).get("mode") == "Intake" and state.get("hardware_online") and state.get("live_enabled") and not state.get("busy")
            and (state.get("inputs") or {}).get("door") == 1
            and not (state.get("physical_flow") or {}).get("session_no"))


class IntakeWeight:
    def __init__(self):
        self.final = None
        self.empty_samples = 0
        self.ready = False
        self.loaded = False

    def update(self, state, sample):
        if not intake_mode(state):
            self.loaded = False
            self.ready = False
            self.final = None
            self.empty_samples = 0
        elif sample and sample.get("source") == "live":
            instant = sample.get("instant_g")
            grams = sample.get("weight_g")
            if isinstance(instant, (int, float)) and instant < 1:
                self.empty_samples += 1
                if self.empty_samples >= 3:
                    self.loaded = False
                    self.ready = True
                    self.final = None
            else:
                self.empty_samples = 0
                self.loaded = self.ready
                if (self.ready and self.final is None and sample.get("stable") is True and
                        isinstance(grams, (int, float)) and math.isfinite(grams) and 1 <= grams <= 5000):
                    self.final = {"id": str(uuid.uuid4()), "grams": round(grams, 1)}
        return self.final
