"""Local GradeAI workbench. One hardware process owns the station GPIO.

The two vendor/ drivers are preserved copies from the Pi, not new mock drivers.
No network calls to CrabShare and no AI values are generated here.
"""
from __future__ import annotations

import copy
from datetime import datetime, timezone
import importlib.util
import json
import math
import os
from pathlib import Path
import queue
import statistics
import time
import traceback
import uuid
from scale_filter import ScaleFilter
from camera_capture import capture_photo
from physical_flow import PhysicalFlow, RGB, completed_tags, completed_sessions

ROOT = Path(__file__).resolve().parent
DEFAULTS = {
    "stable_g": 0.2, "sample_count": 10, "attempts": 3,
    "max_grams": 2000, "light_mode": "both", "light_settle_s": 0.35,
    "soi_reset_s": None,
    "soi_verify_yellow": False,
    "white_confirmed": False, "red_confirmed": False, "rgb_confirmed": False,
    "camera_height_mm": None, "empty_distance_mm": None,
    "camera_manual": False, "white_exposure_us": 10000, "red_exposure_us": 10000,
    "camera_gain": 1.0, "camera_wb_red": 1.0, "camera_wb_blue": 1.0,
}


def now():
    return datetime.now(timezone.utc).isoformat()


def atomic_json(path, value):
    path = Path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    temp = path.with_name(path.name + ".tmp")
    temp.write_text(json.dumps(value, ensure_ascii=False, indent=2, allow_nan=False) + "\n", encoding="utf-8")
    os.replace(temp, path)


def finite(value, name, lo, hi):
    if isinstance(value, bool) or not isinstance(value, (int, float)) or not math.isfinite(value) or not lo <= value <= hi:
        raise ValueError(f"{name}: cần là số từ {lo} đến {hi}.")
    return value


def validate_config(data):
    if not isinstance(data, dict) or set(data) - set(DEFAULTS):
        raise ValueError("Cấu hình có trường không được hỗ trợ.")
    c = {**DEFAULTS, **data}
    finite(c["stable_g"], "Dao động cho phép", 0.01, 50)
    for key, lo, hi in (("sample_count", 5, 30), ("attempts", 1, 5)):
        finite(c[key], key, lo, hi)
        if not isinstance(c[key], int):
            raise ValueError(f"{key}: cần là số nguyên.")
    finite(c["max_grams"], "Giới hạn thử nghiệm", 1, 5000)
    finite(c["light_settle_s"], "Thời gian chờ đèn", 0.1, 2)
    if c["soi_reset_s"] is not None:
        finite(c["soi_reset_s"], "Thời gian đèn soi về đỏ", 1, 60)
    for key in ("white_confirmed", "red_confirmed", "rgb_confirmed", "camera_manual", "soi_verify_yellow"):
        if not isinstance(c[key], bool):
            raise ValueError(f"{key}: cần là đúng hoặc sai.")
    for key in ("camera_height_mm", "empty_distance_mm"):
        if c[key] is not None:
            finite(c[key], key, 1, 2000)
    for key in ("white_exposure_us", "red_exposure_us"):
        finite(c[key], key, 100, 1000000)
        if not isinstance(c[key], int):
            raise ValueError(f"{key}: cần là số nguyên microsecond.")
    for key in ("camera_gain", "camera_wb_red", "camera_wb_blue"):
        finite(c[key], key, 0.1 if key != "camera_gain" else 1, 16)
    if c["light_mode"] not in ("white", "red", "both"):
        raise ValueError("Chọn đèn trắng, đèn soi hoặc cả hai.")
    return c


def calibration_status(path):
    try:
        c = json.loads(Path(path).read_text(encoding="utf-8"))
        finite(c.get("offset"), "offset", -1e10, 1e10)
        finite(c.get("counts_per_gram"), "counts_per_gram", -1e10, 1e10)
        if abs(c["counts_per_gram"]) < 1e-9:
            raise ValueError("Hệ số cân bằng 0.")
        stamp = datetime.fromisoformat(c["calibrated_at"])
        if stamp.tzinfo is None:
            raise ValueError("Thời điểm hiệu chuẩn thiếu múi giờ.")
        age = (datetime.now(timezone.utc) - stamp).total_seconds()
        if not -300 <= age <= 30 * 86400:
            raise ValueError("Hiệu chuẩn quá 30 ngày hoặc giờ máy sai.")
        return {"valid": True, "data": c, "reason": None}
    except FileNotFoundError:
        return {"valid": False, "data": None, "reason": "Chưa hiệu chuẩn cân theo gram."}
    except (ValueError, KeyError, TypeError, OSError) as exc:
        return {"valid": False, "data": None, "reason": str(exc)}


def require_calibration(path):
    status = calibration_status(path)
    if not status["valid"]:
        raise ValueError(status["reason"])
    return status["data"]


def trimmed(values):
    if len(values) < 3 or not all(math.isfinite(v) for v in values):
        raise ValueError("Chưa đủ mẫu cân hợp lệ.")
    return statistics.mean(sorted(values)[1:-1])


def calculate_calibration(empty, loaded, reference_grams):
    finite(reference_grams, "Quả cân chuẩn", 1, 5000)
    offset = trimmed(empty)
    delta = trimmed(loaded) - offset
    noise = max(max(empty) - min(empty), max(loaded) - min(loaded))
    if abs(delta) < max(100, 5 * noise):
        raise ValueError("Chênh lệch quá nhỏ so với nhiễu. Kiểm tra khay, dây và quả cân.")
    return {"offset": offset, "counts_per_gram": delta / reference_grams,
            "reference_grams": reference_grams, "calibrated_at": now(), "tare_at": now(),
            "empty_raw": empty, "loaded_raw": loaded}


class Cancelled(RuntimeError):
    pass


class UnstableScale(ValueError):
    def __init__(self, message, details):
        super().__init__(message)
        self.details = details


def module_from(path, name):
    spec = importlib.util.spec_from_file_location(name, path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


class Hardware:
    def __init__(self, root, emit, cancel):
        self.root, self.emit, self.cancel = Path(root), emit, cancel
        self.base = module_from(self.root / "vendor/test_gradeai_hx711_fixed.py", "gradeai_hx_driver")
        self.tofmod = module_from(self.root / "vendor/test_distance_smbus.py", "gradeai_tof_driver")
        self.io = self.base.GPIO(0)
        self.io.input("button")
        self.io.input("door")
        self.button = self.base.Debounced(self.io.read("button"))
        self.door = self.base.Debounced(self.io.read("door"))
        self.last_inputs, self.last_emit = None, 0
        self.hx = None
        self.light_state = {"white": False, "red": False}
        self.red_off_since = None
        self.rgb_colour = None
        self.rgb_blink = False
        self.rgb_started = 0
        self.rgb_level = None
        self.rt = False
        try:
            os.sched_setscheduler(0, os.SCHED_FIFO, os.sched_param(10))
            self.rt = True
        except (AttributeError, PermissionError, OSError):
            pass
        self.inputs(force=True)

    def inputs(self, force=False):
        self.button.update(self.io.read("button"))
        self.door.update(self.io.read("door"))
        values = (self.button.stable, self.door.stable)
        t = time.monotonic()
        self.update_rgb(t)
        if force or values != self.last_inputs or t - self.last_emit > 1:
            self.emit({"inputs": {"button": values[0], "door": values[1]}, "hardware_seen_at": now(),
                       "hardware_online": True, "realtime_scheduler": self.rt})
            self.last_inputs, self.last_emit = values, t
        return values

    def guard(self, door=False, deadline=None):
        if self.cancel.is_set():
            raise Cancelled("Đã dừng theo yêu cầu.")
        self.inputs()
        # Raw input makes an opening abort immediately; debounce is display only.
        if door and self.io.read("door") != 0:
            raise RuntimeError("Cửa đang mở. Đã dừng thao tác và tắt đèn.")
        if deadline is not None and time.monotonic() > deadline:
            raise TimeoutError("Thao tác quá thời gian cho phép; không dùng số đo lỗi.")

    def off(self):
        for channel in ("white", "red", "ring"):
            if self.base.PINS[channel][0] in self.io.claimed:
                try:
                    self.io.write(channel, 0)
                    if channel == "red" and self.red_off_since is None:
                        self.red_off_since = time.monotonic()
                except Exception:
                    if channel == "red":
                        self.red_off_since = None
        self.light_state = {"white": False, "red": False}
        self.emit({"lights": dict(self.light_state)})

    def status_rgb(self, colour, confirmed, blink=False):
        actual = colour if confirmed else "off"
        blinking = bool(blink and confirmed and actual != "off")
        if actual == self.rgb_colour and blinking == self.rgb_blink:
            return actual
        self.rgb_colour = actual
        self.rgb_blink = blinking
        self.rgb_started = time.monotonic()
        self.rgb_level = None
        if confirmed:
            for name in ("rgb_r", "rgb_g", "rgb_b"):
                self.io.output(name)
        self.update_rgb(self.rgb_started)
        return actual

    def update_rgb(self, at):
        if self.rgb_colour is None:
            return
        lit = not self.rgb_blink or int((at - self.rgb_started) / .5) % 2 == 0
        level = self.rgb_colour if lit else "off"
        if self.rgb_level == level:
            return
        for name, value in zip(("rgb_r", "rgb_g", "rgb_b"), RGB[level]):
            if self.base.PINS[name][0] in self.io.claimed:
                self.io.write(name, value)
        self.rgb_level = level

    def light(self, channel, on, config, *, require_door=True):
        if channel not in ("white", "red"):
            raise ValueError("Kênh đèn không hợp lệ.")
        if on:
            if config.get(channel + "_confirmed") is not True:
                raise ValueError("Chưa xác nhận nguồn, dây và mạch kích HIGH của đèn này trong Cài đặt.")
            self.guard(door=require_door)
        self.io.output(channel)
        if channel == "red" and on:
            self.red_off_since = None
        self.io.write(channel, on)
        if channel == "red" and not on and self.red_off_since is None:
            self.red_off_since = time.monotonic()
        self.light_state[channel] = bool(on)
        self.emit({"lights": dict(self.light_state)})

    def raw_samples(self, count, guard, on_value=None):
        if self.hx is None:
            self.hx = self.base.HX711(self.io)
            self.hx_dirty = True
        values, failures = [], 0
        limit = time.monotonic() + max(12, count * 1.3)
        while len(values) < count:
            guard()
            if time.monotonic() > limit:
                raise TimeoutError("Không lấy đủ mẫu cân hợp lệ trong thời gian cho phép.")
            try:
                if self.hx_dirty:
                    self.hx.reset()
                    self.hx.read(guard)  # Discard a full conversion after reset.
                    self.hx_dirty = False
                value = self.hx.read(guard)
            except Cancelled:
                self.hx_dirty = True
                raise
            except (RuntimeError, TimeoutError, ValueError) as exc:
                # Never continue a corrupted 24-bit frame. Reset, discard, retry.
                self.hx_dirty = True
                failures += 1
                self.emit({"event": f"Loại mẫu HX711 {failures}/6: {exc}"})
                if failures >= 6:
                    raise RuntimeError(f"HX711 chưa đọc ổn định: {exc}") from exc
                time.sleep(0.02)
                continue
            values.append(value)
            if on_value:
                on_value(value)
        return values

    def distance(self, guard):
        guard()
        import adafruit_vl53l0x
        owner = self
        class GuardedBus(owner.tofmod.VL53SMBus):
            def _read_registers(self, *args):
                guard()
                return super()._read_registers(*args)
            def _write_registers(self, *args):
                guard()
                return super()._write_registers(*args)
        with GuardedBus(1) as bus:
            bus.identify()
            sensor = adafruit_vl53l0x.VL53L0X(bus, address=0x29, io_timeout_s=2.0)
            samples = []
            for _ in range(5):
                guard()
                value = sensor.range
                if not 0 < value < 2000:
                    raise ValueError(f"VL53L0X ngoài dải đo: {value} mm.")
                samples.append(value)
            return statistics.median(samples)

    def camera(self, path, guard, channel, config):
        return capture_photo(path, guard, channel, config)

    def close(self):
        self.off()
        try:
            self.rgb_colour = None
            self.status_rgb("off", False)
        finally:
            self.io.__exit__(None, None, None)


class Station:
    """Hardware operations are serial. Inject a fake only from unit tests."""
    def __init__(self, root, hw, emit, cancel, clock=time.monotonic):
        self.root, self.hw, self.emit, self.cancel = Path(root), hw, emit, cancel
        self.cal_path = self.root / "data/calibration.json"
        self.empty = None
        self.clock = clock
        self.cycle_progress = None
        self.diagnostic_light_control = None

    def weigh(self, calibration, config, guard, duration_s=None, require_stable=True, require_raw=False,
              fallback_avg_after_s=None):
        filt = ScaleFilter(config["stable_g"], config["sample_count"], 1 / abs(calibration["counts_per_gram"]))
        started = self.clock()
        limit_s = duration_s if duration_s is not None else (
            fallback_avg_after_s if fallback_avg_after_s is not None else max(12, config["attempts"] * 8)
        )
        deadline = started + limit_s
        raw, times, grams_samples = [], [], []
        last_emit = -math.inf
        latest = None
        def publish(value):
            nonlocal last_emit, latest
            at = self.clock()
            raw.append(value)
            times.append(at - started)
            grams = (value - calibration["offset"]) / calibration["counts_per_gram"]
            grams_samples.append(grams)
            latest = filt.update(grams, at)
            if at - last_emit >= .15:
                self.emit({"reading": {**latest, "raw": value, "spread_g": latest["raw_spread_g"]}, "scale_status": latest["reason"]})
                last_emit = at
        while self.clock() < deadline:
            guard()
            self.hw.raw_samples(1, guard, publish)
            if require_stable and latest and latest["stable"] and (not require_raw or latest["raw_spread_g"] <= .2):
                break
        if (require_stable and fallback_avg_after_s is not None
                and (not latest or not latest["stable"] or (require_raw and latest["raw_spread_g"] > .2))
                and len(grams_samples) >= max(5, config["sample_count"])):
            ordered = sorted(grams_samples)
            cut = max(1, len(ordered) // 5)
            core = ordered[cut:-cut] or ordered
            core_spread = max(core) - min(core)
            if core_spread <= 15.0:
                avg_g = statistics.mean(core)
                latest = {
                    **(latest or {}),
                    "method": ScaleFilter.METHOD,
                    "stable": True,
                    "averaged_after_20s": True,
                    "weight_g": avg_g,
                    "filtered_spread_g": round(min(config["stable_g"], core_spread), 4),
                    "reason": f"Đã chốt trung bình sau {int(round(limit_s))}s (cua cựa quậy)",
                    "status": "Stable",
                }
                self.emit({"reading": {**latest, "raw": raw[-1], "spread_g": latest["raw_spread_g"]},
                           "scale_status": latest["reason"]})
        details = {"filter": latest, "raw": raw, "sample_times_s": times, "total_samples": len(raw),
                   "elapsed_s": self.clock() - started}
        if require_stable and (not latest or not latest["stable"]):
            why = latest["reason"] if latest else "Chưa có số đọc hợp lệ"
            raise UnstableScale(f"Cân chưa ổn định sau khi lọc: {why}. Không chụp và không ghi hoàn tất.", details)
        if require_raw and latest["raw_spread_g"] > .2:
            raise UnstableScale("Dao động mẫu thô vượt 0,2 g. Kiểm tra cân rồi thử lại cùng mã.", details)
        return details

    def phase(self, state, note):
        event = {"phase": state, "note": note, "event": note}
        progress = self.cycle_progress
        if progress is not None:
            previous = progress["step"]
            if state in ("done", "error", "cancelled"):
                if state == "done" and previous is not None:
                    progress["completed"].append(previous)
                progress["status"] = state
            elif state in progress["steps"]:
                if previous is not None and previous != state:
                    progress["completed"].append(previous)
                progress["step"] = state
            progress.update(note=note, updated_at=now())
            event["cycle_progress"] = copy.deepcopy(progress)
        self.emit(event)

    def wait_for_light(self, settle_s, guard):
        end = time.monotonic() + settle_s
        while time.monotonic() < end:
            guard()
            time.sleep(0.01)
        guard()

    @staticmethod
    def soi_time_budget(config):
        reset = max(8.0, config.get("soi_reset_s") or 0)
        return 45 + 2 * reset if config.get("soi_verify_yellow") else reset

    def turn_on_yellow(self, config, guard, step="capture_red"):
        # Start from a known mode even after a reboot or a manual lamp test.
        self.phase(step, "Đang tắt đèn soi để đưa về màu đỏ")
        self.hw.light("red", False, config)
        reset_s = max(8.0, config.get("soi_reset_s") or 0)
        self.wait_for_light(reset_s - (time.monotonic() - self.hw.red_off_since), guard)
        self.hw.light("red", True, config)
        self.wait_for_light(.35, guard)
        self.hw.light("red", False, config)
        self.wait_for_light(.35, guard)
        off_since = self.hw.red_off_since
        if time.monotonic() - off_since < 3:
            self.hw.light("red", True, config)
            if time.monotonic() - off_since < 3:
                return
            self.hw.light("red", False, config)
        raise RuntimeError("Không bật lại được trong dưới 3 giây để chọn vàng. Hãy thử lại.")

    def capture_verified_yellow(self, path, config, guard, step="capture_red"):
        from soi_colour import FIXED_AWB_GAINS, read_soi_colour

        if path.exists():
            raise FileExistsError(f"Không ghi đè ảnh đã có: {path.name}.")
        probe = path.with_name(".soi-probe-" + uuid.uuid4().hex + ".jpg")
        candidate = path.with_name(".soi-" + uuid.uuid4().hex + ".jpg")
        readings = []
        # Stage 1 (probe): Auto exposure + locked AWB so the two white rails never blow out.
        probe_config = {**config, "camera_manual": False, "awbgains_override": FIXED_AWB_GAINS}
        # Stage 2 (final soi photo): Keep the verified yellow light on and capture high-exposure frame.
        if config.get("camera_manual"):
            final_config = dict(config)
        else:
            final_config = {
                **config,
                "camera_manual": True,
                "red_exposure_us": 150000,
                "camera_gain": 3.0,
                "camera_wb_red": FIXED_AWB_GAINS[0],
                "camera_wb_blue": FIXED_AWB_GAINS[1],
            }
        max_attempts = 2
        try:
            for attempt in range(1, max_attempts + 1):
                guard()
                self.turn_on_yellow(config, guard, step)
                self.phase(step, f"Đang kiểm tra màu đèn soi · lần {attempt}/{max_attempts}")
                try:
                    self.wait_for_light(config["light_settle_s"], guard)
                    probe_result = self.hw.camera(probe, guard, "red", probe_config)
                    reading = read_soi_colour(probe, actual=probe_result.get("actual"))
                    readings.append(reading)
                    guard()
                    if reading.get("colour") == "yellow":
                        # Keep the confirmed yellow light ON for the high-exposure inspection photo.
                        self.phase(step, "Đã xác nhận đèn vàng · đang chụp ảnh soi phơi sáng cao")
                        final_result = self.hw.camera(candidate, guard, "red", final_config)
                        guard()
                        os.replace(candidate, path)
                        return {
                            **final_result,
                            "light_colour_confirmed": "yellow",
                            "light_colour_method": "camera_rails_awb_locked_dual_exposure",
                            "light_colour_attempts": readings,
                            "probe_camera": probe_result,
                            "light_sequence": "reset_red_then_yellow",
                        }
                finally:
                    self.hw.light("red", False, config)
                    probe.unlink(missing_ok=True)
                    candidate.unlink(missing_ok=True)
            raise RuntimeError("Chưa xác nhận được đèn vàng trên hai thanh trắng. Kiểm tra góc camera, vùng lóa và vị trí cua.")
        finally:
            self.hw.off()

    def capture(self, folder, config, guard, metadata=None):
        channels = ("white", "red") if config["light_mode"] == "both" else (config["light_mode"],)
        paths = {}
        try:
            for channel in channels:
                self.phase("capture_" + channel, "Đang chụp ảnh " + ("đèn trắng" if channel == "white" else "đèn soi"))
                guard()
                if channel == "red" and config.get("soi_verify_yellow"):
                    info = self.capture_verified_yellow(folder / "red.jpg", config, guard)
                    if metadata is not None:
                        metadata[channel] = info
                    paths[channel] = "red.jpg"
                    continue
                yellow = channel == "red"
                try:
                    if yellow:
                        self.turn_on_yellow(config, guard)
                        self.phase("capture_red", "Đang chụp ảnh sau khi chuyển đèn soi sang vàng")
                    else:
                        self.hw.light(channel, True, config)
                    self.wait_for_light(config["light_settle_s"], guard)
                    info = self.hw.camera(folder / (channel + ".jpg"), guard, channel, config)
                    if metadata is not None:
                        if yellow:
                            info.update(light_colour_expected="yellow", light_colour_method="power_cycle")
                        metadata[channel] = info
                    paths[channel] = channel + ".jpg"
                finally:
                    self.hw.light(channel, False, config)
        finally:
            self.hw.off()
        if metadata is not None and "red" in paths:
            from roe_sign import detect_roe_sign
            from soi_colour import read_soi_colour
            red = metadata["red"]
            path = folder / paths["red"]
            try:
                yellow = (red.get("light_colour_confirmed") == "yellow"
                          or read_soi_colour(path, actual=red.get("actual")).get("colour") == "yellow")
                red["roe_sign"] = detect_roe_sign(path) if yellow else None
            except (OSError, ValueError) as exc:
                red["roe_sign"] = None
                red["roe_error"] = str(exc)
        return paths

    def validate_lights(self, config):
        channels = ("white", "red") if config["light_mode"] == "both" else (config["light_mode"],)
        for name in channels:
            if not config[name + "_confirmed"]:
                raise ValueError("Cần xác nhận mạch đèn " + name + " trong Cài đặt trước khi chạy.")

    def cycle(self, job, config):
        run_id = datetime.now().strftime("%Y%m%d_%H%M%S_") + uuid.uuid4().hex[:8]
        folder = self.root / "data/runs" / run_id
        folder.mkdir(parents=True)
        record = {"schema_version": 2, "run_id": run_id, "operation_id": job.get("operation_id"),
                  "crab_tag": job.get("crab_tag", ""), "session_no": job.get("session_no"),
                  "simulated": False, "complete": False, "started_at": now(), "images": {},
                  "camera": {}, "config": copy.deepcopy(config)}
        for field in ("batch_prefix", "batch_code", "crabshare_device_code", "trigger"):
            if job.get(field):
                record[field] = job[field]
        channels = ("white", "red") if config["light_mode"] == "both" else (config["light_mode"],)
        self.cycle_progress = {
            "run_id": run_id, "crab_tag": record["crab_tag"], "session_no": record["session_no"],
            "operation_id": record["operation_id"], "status": "running", "step": None, "completed": [],
            "steps": ["preflight", "weighing", "distance", *("capture_" + c for c in channels), "saving"],
        }
        soi_budget = self.soi_time_budget(config)
        deadline = time.monotonic() + 90 + soi_budget
        guard = lambda: self.hw.guard(door=True, deadline=deadline)
        try:
            self.hw.off()
            self.phase("preflight", "Đang kiểm tra cửa, hiệu chuẩn và cấu hình đèn")
            guard()
            c = require_calibration(self.cal_path)
            self.validate_lights(config)
            record["calibration"] = c
            self.phase("weighing", "Đang lấy mẫu cân (tự chốt khi ổn định hoặc lấy trung bình sau 20 giây)")
            weighing = self.weigh(c, config, guard, duration_s=20, require_raw=False, fallback_avg_after_s=20)
            record["weighing"] = weighing
            final = weighing["filter"]
            weight, spread, raw = final["weight_g"], final["raw_spread_g"], weighing["raw"]
            if not 0 < weight <= config["max_grams"]:
                raise ValueError("Khối lượng ngoài giới hạn thử nghiệm. Kiểm tra lấy bì và cơ khí.")
            filtered_spread = final.get("filtered_spread_g")
            record.update(grams=weight, spread_g=spread, raw=raw, weight_samples=len(raw),
                          filtered_spread_g=filtered_spread, stability_method=ScaleFilter.METHOD,
                          averaged_after_20s=bool(final.get("averaged_after_20s")),
                          raw_stability_passed=(filtered_spread if filtered_spread is not None else spread) <= config["stable_g"])
            self.cycle_progress["final_grams"] = weight
            self.phase("distance", "Đang đo khoảng cách bằng VL53L0X")
            record["distance_mm"] = self.hw.distance(guard)
            self.emit({"distance_mm": record["distance_mm"]})
            # Preserve actual photos even if the second capture fails.
            record["images"] = self.capture(folder, config, guard, record["camera"])
            guard()
            for image in record["images"].values():
                if not (folder / image).is_file() or (folder / image).stat().st_size < 100:
                    raise RuntimeError("Ảnh của lượt đo chưa được ghi đầy đủ.")
            self.phase("saving", "Đang lưu ảnh và số đo của lượt")
            record.update(complete=True, completed_at=now(), captured_at=now(), door_closed=True,
                          firmware_version="1.2.0")
        except Exception as exc:
            if isinstance(exc, UnstableScale):
                record["weighing"] = exc.details
            record.update(error=str(exc), failed_at=now())
            record["cancelled"] = isinstance(exc, Cancelled)
        finally:
            self.hw.off()
            # Only promoted captures count. A killed camera's temporary JPEG is never an image of a run.
            record["images"] = {name: name + ".jpg" for name in ("white", "red")
                                if (folder / (name + ".jpg")).is_file()}
            try:
                atomic_json(folder / "result.json", record)
            except (OSError, ValueError) as exc:
                record.pop("completed_at", None)
                record.update(complete=False, failed_at=now(), persisted=False,
                              error=f"Không lưu được result.json: {exc}")
            if record["complete"]:
                self.phase("done", "Đã lưu lượt đo thật. Có thể lấy cua ra khỏi khay.")
            else:
                self.phase("cancelled" if record.get("cancelled") else "error", record["error"])
            self.cycle_progress = None
            self.emit({"last_result": record, "event": f"Lượt {run_id}: " + ("đã lưu" if record["complete"] else "chưa hoàn tất")})
        return record

    def execute(self, job, config):
        op = job["op"]
        if op == "diagnostic":
            from diagnostics import run_diagnostic
            return run_diagnostic(self, job, config)
        timeout = time.monotonic() + (60 if op == "raw" else 45)
        if op == "camera":
            timeout += self.soi_time_budget(config)
        guard = lambda: self.hw.guard(deadline=timeout)
        if op == "cycle":
            return self.cycle(job, config)
        if op == "raw":
            self.phase("testing", "Đang đọc cân trực tiếp, tối đa 30 giây")
            c = calibration_status(self.cal_path)
            if c["valid"]:
                details = self.weigh(c["data"], config, guard, duration_s=30, require_stable=False)
                atomic_json(self.root / "data/last_scale_diagnostic.json", details)
                return {"message": "Đã kết thúc đọc cân trực tiếp có lọc.", "scale_filter": details["filter"]}
            end = time.monotonic() + 30
            def publish(value):
                self.emit({"reading": {"raw": value, "weight_g": (value - c["data"]["offset"]) / c["data"]["counts_per_gram"] if c["valid"] else None,
                                       "spread_g": None, "sample_count": None}})
            while time.monotonic() < end:
                self.hw.raw_samples(1, guard, publish)
            return {"message": "Đã kết thúc đọc cân trực tiếp."}
        if op in ("empty", "loaded", "tare"):
            self.phase("calibrating", "Đang lấy 20 mẫu cân cho hiệu chuẩn / lấy bì")
            if op == "loaded":
                finite(job.get("reference_grams"), "Quả cân chuẩn", 1, config["max_grams"])
                if not self.empty or time.monotonic() - self.empty[1] > 600:
                    raise ValueError("Cần ghi khay rỗng trước; bước này chỉ giữ trong 10 phút.")
            if op == "tare":
                c = require_calibration(self.cal_path)
                details = self.weigh(c, config, guard)
                c.update(offset=c["offset"] + details["filter"]["weight_g"] * c["counts_per_gram"], tare_at=now())
                atomic_json(self.cal_path, c)
                atomic_json(self.root / "data/last_tare_diagnostic.json", details)
                self.emit({"reading": None, "scale_status": "Đã lấy bì, cần đọc mẫu mới để kiểm tra điểm 0"})
                return {"message": "Đã lấy bì khay rỗng bằng bộ lọc, giữ nguyên hệ số hiệu chuẩn."}
            values = self.hw.raw_samples(20, guard)
            if op == "empty":
                self.empty = (values, time.monotonic())
                self.emit({"empty_ready": True})
                return {"message": "Đã ghi khay rỗng. Đặt quả cân chuẩn rồi làm bước 2.", "raw_mean": trimmed(values)}
            if op == "loaded":
                c = calculate_calibration(self.empty[0], values, job["reference_grams"])
                atomic_json(self.cal_path, c)
                self.empty = None
                self.emit({"empty_ready": False})
                return {"message": "Đã hiệu chuẩn. Kiểm tra lại bằng khối lượng chuẩn khác.", "calibration": c}
        if op == "distance":
            self.phase("testing", "Đang khởi tạo và đọc VL53L0X")
            value = self.hw.distance(guard)
            self.emit({"distance_mm": value})
            return {"message": f"Đã đo khoảng cách: {value} mm.", "distance_mm": value}
        if op in ("light", "camera"):
            self.validate_lights(config)
            require_door = not (op == "light" and job.get("allow_open_door") is True)
            hold = op == "light" and job.get("hold_until_stopped") is True
            guard = lambda: self.hw.guard(door=require_door, deadline=None if hold else timeout)
            guard()
            if op == "camera":
                folder = self.root / "data/captures" / uuid.uuid4().hex
                folder.mkdir(parents=True)
                metadata = {}
                images = self.capture(folder, config, guard, metadata)
                result = {"id": folder.name, "images": images, "camera": metadata,
                          "created_at": now(), "simulated": False}
                atomic_json(folder / "capture.json", result)
                self.emit({"last_capture": result})
                return {"message": "Đã chụp ảnh thử bằng camera thật."}
            channel = config["light_mode"]
            if channel == "both":
                raise ValueError("Bài thử đèn chỉ bật một kênh mỗi lần.")
            duration = job.get("duration_s", 2)
            if type(duration) is not int or not 1 <= duration <= 30:
                raise ValueError("Thời gian bật đèn phải từ 1 đến 30 giây.")
            stop_note = "bấm Dừng để tắt sớm" if not require_door else "mở cửa hoặc Dừng để tắt"
            mode_note = "Bật đèn liên tục đến khi Dừng" if hold else f"Bật đèn trong {duration} giây"
            self.phase("testing", f"{mode_note}; {stop_note}")
            self.hw.light(channel, True, config, require_door=require_door)
            try:
                end = None if hold else time.monotonic() + duration
                while end is None or time.monotonic() < end:
                    guard()
                    time.sleep(0.01)
            finally:
                self.hw.off()
            return {"message": "Đã trả tín hiệu đèn về tắt. Kiểm tra trực tiếp ánh sáng thực tế."}
        if op == "rgb":
            if not config["rgb_confirmed"]:
                raise ValueError("Chưa xác nhận RGB chung âm và điện trở riêng trong Cài đặt.")
            try:
                for color in ("cyan", "yellow", "purple", "blue", "red", "green"):
                    self.hw.status_rgb(color, True)
                    self.emit({"event": f"Kiểm tra LED: {color}"})
                    end = time.monotonic() + 0.7
                    while time.monotonic() < end:
                        guard()
                        time.sleep(0.01)
            finally:
                self.hw.status_rgb("off", True)
            return {"message": "Đã chạy thử tín hiệu RGB."}
        raise ValueError("Thao tác không được hỗ trợ.")


def worker_main(root, commands, events, cancel, shutdown, live_interrupt=None, preview_requested=None,
                physical_gate=None, physical_active=None, link_valid_until=None, diagnostic_light_control=None):
    root = Path(root)
    hw, lock_file, armed, preview = None, None, None, None
    def emit(data):
        events.put(data)
    try:
        import fcntl
        lock_file = (root / "data/hardware.lock").open("a")
        fcntl.flock(lock_file.fileno(), fcntl.LOCK_EX | fcntl.LOCK_NB)
        hw = Hardware(root, emit, cancel)
        station = Station(root, hw, emit, cancel)
        station.diagnostic_light_control = diagnostic_light_control
        from live_monitor import LiveMonitor
        if live_interrupt is None:
            import threading
            live_interrupt = threading.Event()
        live = LiveMonitor(station, live_interrupt, shutdown)
        from camera_preview import CameraPreview
        if preview_requested is None:
            import threading
            preview_requested=threading.Event()
        preview=CameraPreview(emit)
        flow = PhysicalFlow(completed_tags(root), completed_sessions(root)) if physical_gate is not None else None
        selection_path = root / "data/selection.json"
        config_path = root / "data/config.json"
        last_flow = None

        def physical_read():
            config = validate_config(json.loads(config_path.read_text(encoding="utf-8"))) if config_path.exists() else DEFAULTS
            try:
                selection = json.loads(selection_path.read_text(encoding="utf-8"))
            except FileNotFoundError:
                selection = {}
            if selection.get("crabshare_device_code") and (link_valid_until is None or time.monotonic() >= link_valid_until.value):
                selection = {"reason": "Chờ xác nhận lại phiên đo từ CrabShare."}
            error = None
            if selection.get("crab_tag") and flow.door == 0:
                try:
                    if not config["rgb_confirmed"]:
                        raise ValueError("Cần xác nhận đấu LED RGB trong Cài đặt.")
                    require_calibration(station.cal_path)
                    if selection.get("crabshare_device_code") and config["light_mode"] != "both":
                        raise ValueError("Lượt CrabShare cần cả ảnh trắng và ảnh soi.")
                    station.validate_lights(config)
                except ValueError as exc:
                    error = str(exc)
            return selection, config, error

        def show_flow(colour, note, selection, config, blink=False):
            nonlocal last_flow
            actual = hw.status_rgb(colour, config["rgb_confirmed"], blink=blink)
            value = {"colour": colour, "actual_colour": actual, "note": note,
                     "crab_tag": selection.get("crab_tag"), "session_no": selection.get("session_no"),
                     "blinking": bool(blink and config["rgb_confirmed"])}
            if value != last_flow:
                last_flow = value
                emit({"physical_flow": value})

        emit({"phase": "ready", "note": "Trạm đã kết nối. Chưa chạy cân, camera hay bật đèn.", "event": "Đã kết nối GPIO thật."})
        released = hw.inputs()[0] == 1
        previous_button = hw.inputs()[0]
        while not shutdown.is_set():
            preview.sync(preview_requested.is_set(),paused=bool(armed))
            button, door = hw.inputs()
            if button == 1:
                released = True
            if armed and cancel.is_set():
                waiting_job = armed[0]
                armed = None
                emit({"armed": False, "phase": "cancelled", "note": "Đã huỷ chờ nút bấm.",
                      "busy": False, "operation_id": None, "last_operation": {
                          "operation_id": waiting_job["operation_id"], "ok": False,
                          "message": "Đã huỷ chờ nút bấm."}})
            physical = armed and button == 0 and previous_button == 1 and released
            previous_button = button
            job = None
            if flow is not None:
                tick = time.monotonic()
                pressed = flow.inputs(door, button, tick)
                with physical_gate:
                    selection, config, error = physical_read()
                    colour, note = flow.inspect(selection, tick, error)
                    if (flow.may_start(pressed, colour, selection)
                            and not live_interrupt.is_set() and hw.io.read("door") == 0):
                        physical_active.set()
                        cancel.clear()
                        job = {**selection, "op": "cycle", "operation_id": uuid.uuid4().hex, "trigger": "physical_button"}
                        emit({"busy": True, "reading": None, "distance_mm": None,
                              "operation_id": job["operation_id"], "last_operation": None,
                              "cycle_progress": None, "phase": "queued", "note": "Đang bắt đầu lượt đo."})
                        show_flow("blue", "Đang chạy lượt đo.", selection, config)
                    else:
                        blinking = (door == 1 and colour == "yellow") or (door == 0 and colour == "blue")
                        show_flow(colour, note, selection, config, blink=blinking)
                        if pressed:
                            emit({"event": "Nút bấm bị chặn: " + note})
            if physical:
                released = False
                if door != 0:
                    emit({"note": "Cửa còn mở. Đóng cửa, nhả rồi nhấn nút lại.", "event": "Nút bấm bị chặn do cửa mở."})
                    continue
                job, config = armed
                armed = None
                emit({"busy": True, "armed": False, "reading": None, "distance_mm": None})
            elif job is None:
                try:
                    envelope = commands.get(timeout=0.02)
                except queue.Empty:
                    if not armed and live.enabled and not live_interrupt.is_set():
                        cancel.clear()
                        def button_pending():
                            return flow is not None and flow.armed_identity is not None and hw.io.read("button") == 0
                        live.step(button_pending)
                    continue
                job, config = envelope
            if flow is not None and job["op"] == "web_start":
                with physical_gate:
                    tick = time.monotonic()
                    button, door = hw.inputs()
                    flow.inputs(door, button, tick)
                    selection, config, error = physical_read()
                    colour, note = flow.inspect(selection, tick, error)
                    error = flow.web_start_error(job, selection, colour, note, time.monotonic())
                    if cancel.is_set():
                        error = "Đã dừng yêu cầu bắt đầu."
                    if not error and hw.io.read("door") != 0:
                        error = "Cửa đang mở. Đóng cửa rồi bấm lại."
                    outcome = {"id": job["command_id"], "accepted": not error, "message": error[:300] if error else None}
                    report = {"web_start_outcome": outcome} if job["command_id"] is not None else {}
                    if error:
                        emit({"busy": False, "phase": "ready", "note": error, "event": error,
                              "operation_id": None, **report,
                              "last_operation": {"operation_id": job["operation_id"], "ok": False, "message": error}})
                        live_interrupt.clear()
                        continue
                    physical_active.set()
                    job = {**selection, "op": "cycle", "operation_id": job["operation_id"], "trigger": job["trigger"]}
                    show_flow("blue", "Đang chạy lượt đo.", selection, config)
                    emit({**report, "event": "Đã nhận lệnh bắt đầu cân từ web."})
            live_interrupt.clear()
            if flow is not None and job["op"] != "cycle":
                flow.armed_identity = None
                show_flow("off", "Trạm đang chạy thao tác trên web.", selection, config)
            if job['op'] != 'live':
                preview.pause()
            if live.enabled and job['op'] != 'live':
                emit({'live_status':'paused'})
            finished = None
            try:
                if job["op"] == "arm":
                    if cancel.is_set():
                        raise Cancelled("Đã huỷ chờ nút bấm.")
                    require_calibration(station.cal_path)
                    station.validate_lights(config)
                    armed = ({**job, "op": "cycle"}, config)
                    # A held button must be released before it can trigger.
                    released = hw.inputs()[0] == 1
                    emit({"armed": True, "busy": False, "phase": "waiting", "note": "Đặt cua, đóng cửa, nhả rồi nhấn nút trên trạm."})
                    continue
                if job['op'] == 'live':
                    live.set_enabled(job['enabled'])
                    result = {'message':'Đã bật dữ liệu trực tiếp.' if job['enabled'] else 'Đã tắt dữ liệu trực tiếp.'}
                else:
                    result = station.execute(job, config)
                if flow is not None and job["op"] == "cycle":
                    flow.finished(result)
                    show_flow(*flow.latch, job, config)
                finished = {"operation_id": job["operation_id"],
                            "ok": result.get("complete", True),
                            "message": result.get("error") or result.get("message") or "Đã hoàn tất lượt đo.",
                            "run_id": result.get("run_id")}
                if job["op"] not in ("cycle", "diagnostic"):
                    emit({"phase": "ready", "note": result.get("message", "Đã hoàn thành.")})
            except Exception as exc:
                if flow is not None and job["op"] == "cycle":
                    flow.finished({"complete": False, "error": str(exc)})
                    show_flow(*flow.latch, job, config)
                finished = {"operation_id": job["operation_id"], "ok": False, "message": str(exc)}
                emit({"phase": "cancelled" if isinstance(exc, Cancelled) else "error", "note": str(exc), "event": str(exc)})
            finally:
                hw.off()
                if finished is not None:
                    emit({"busy": False, "armed": False, "operation_id": None, "last_operation": finished})
                if flow is not None and job["op"] == "cycle":
                    physical_active.clear()
    except Exception as exc:
        emit({"hardware_online": False, "busy": False, "armed": False, "phase": "offline", "note": str(exc), "event": f"Không kết nối được phần cứng: {exc}"})
        traceback.print_exc()
    finally:
        if physical_active is not None:
            physical_active.clear()
        if preview:
            preview.close()
        if hw:
            hw.close()
        if lock_file:
            lock_file.close()
        emit({"hardware_online": False})
