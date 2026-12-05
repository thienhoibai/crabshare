"""Publish an operator-visible weight only for an explicitly started measurement."""


class DisplayWeight:
    def __init__(self):
        self.released_run = None

    def observe(self, state):
        # Opening the door releases the last result. Closing it cannot replay that run.
        if (state.get("inputs") or {}).get("door") == 1:
            self.released_run = (state.get("last_result") or {}).get("run_id")

    def result(self, state):
        if not state.get("hardware_online"):
            return "offline", None
        phase = state.get("phase")
        if state.get("armed") or phase in ("error", "cancelled"):
            return "waiting", None

        progress = state.get("cycle_progress") or {}
        if state.get("busy"):
            operation = state.get("operation_id")
            if operation and operation == progress.get("operation_id"):
                if progress.get("status") in ("error", "cancelled"):
                    return "waiting", None
                grams = progress.get("final_grams")
                return ("final", grams) if grams is not None else ("weighing", None)
            return ("weighing", None) if phase in ("preflight", "weighing") else ("waiting", None)

        result = state.get("last_result") or {}
        flow = state.get("physical_flow") or {}
        run_id = result.get("run_id")
        if (phase == "done" and result.get("complete") and result.get("grams") is not None
                and run_id and run_id == progress.get("run_id") and run_id != self.released_run
                and (state.get("inputs") or {}).get("door") == 0
                and (not flow.get("crab_tag") or flow["crab_tag"] == result.get("crab_tag"))
                and (not flow.get("session_no") or flow["session_no"] == result.get("session_no"))):
            return "final", result["grams"]
        return "waiting", None
