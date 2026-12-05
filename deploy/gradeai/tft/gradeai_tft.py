"""Màn trạng thái GradeAI 240×240. Đọc API local và chỉ điều khiển TFT."""

import argparse
from functools import lru_cache
import json
from math import isfinite
from pathlib import Path
import time
from urllib.request import urlopen

from PIL import Image, ImageDraw, ImageFont


STATION_STATE_URL = "http://127.0.0.1:8088/api/state"
STEPS = {
    "queued": "Đang bắt đầu",
    "testing": "Đang kiểm tra",
    "preflight": "Kiểm tra trạm",
    "weighing": "Đang cân",
    "distance": "Đo khoảng cách",
    "capture_white": "Chụp ảnh đèn trắng",
    "capture_red": "Chụp ảnh đèn soi",
    "saving": "Đang lưu",
    "done": "Đã lưu lượt đo",
    "error": "Lượt đo gặp lỗi",
    "cancelled": "Đã dừng lượt đo",
}
COLOURS = {
    "cyan": "#67e8f9", "yellow": "#fde047", "blue": "#93c5fd",
    "purple": "#d8b4fe", "red": "#fca5a5", "green": "#86efac",
}


@lru_cache(maxsize=20)
def font(size, bold=False):
    linux = "/usr/share/fonts/truetype/dejavu/DejaVuSans"
    windows = "C:/Windows/Fonts/segoe"
    candidates = (linux + ("-Bold.ttf" if bold else ".ttf"),
                  windows + ("uib.ttf" if bold else "ui.ttf"))
    return ImageFont.truetype(next(f for f in candidates if Path(f).is_file()), size)


def metric(value, suffix, fraction_digits):
    if isinstance(value, bool) or not isinstance(value, (int, float)) or not isfinite(value):
        return "—"
    if suffix == "g" and -1.25 < value <= 0:
        return "0 g"
    return f"{value:.{fraction_digits}f}".replace(".", ",") + f" {suffix}"


def open_door_weighing(state):
    return ((state.get("work") or {}).get("mode") == "Intake" and state.get("hardware_online") and state.get("live_enabled") and not state.get("busy")
            and (state.get("inputs") or {}).get("door") == 1
            and not (state.get("physical_flow") or {}).get("session_no"))


def saved_result(state):
    if not state.get("hardware_online") or state.get("busy"):
        return None
    progress = state.get("cycle_progress") or {}
    if progress.get("status") in ("error", "cancelled"):
        return None
    result = state.get("last_result") or {}
    tag = (state.get("physical_flow") or {}).get("crab_tag")
    if not result.get("complete") or not result.get("crab_tag") or tag != result["crab_tag"]:
        return None
    run_id = progress.get("run_id")
    if run_id and result.get("run_id") and run_id != result["run_id"]:
        return None
    return result


def visible_cycle_progress(state):
    progress = state.get("cycle_progress") or {}
    phase = state.get("phase")
    status = progress.get("status")
    if state.get("busy"):
        job = state.get("operation_id")
        cycle_job = progress.get("operation_id")
        if phase == "testing" or job and cycle_job and job != cycle_job:
            return {}
        return progress
    if status not in ("error", "cancelled"):
        return progress

    flow = state.get("physical_flow") or {}
    colour = flow.get("actual_colour") or flow.get("colour")
    if colour in ("blue", "cyan", "green", "purple", "yellow"):
        return {}
    if status == "cancelled":
        return progress if phase == "cancelled" else {}

    error = progress.get("note") or (state.get("last_result") or {}).get("error")
    if colour == "red" and error and (flow.get("note") or "").startswith(error):
        return progress
    note = state.get("note")
    if phase == "error" and (not error or not note or note.startswith(error)):
        return progress
    return {}


def values(state):
    if not state.get("hardware_online"):
        return "Mất kết nối trạm", "#fca5a5", "—", None, "KHỐI LƯỢNG"

    work = state.get("work") or {}
    if not work.get("id"):
        return "Chờ chọn chế độ", COLOURS["cyan"], "—", None, "KHỐI LƯỢNG"
    if work.get("mode") == "Intake":
        weight = (state.get("final_intake_weight") or {}).get("grams") if open_door_weighing(state) else None
        return "Cân nhập cua", COLOURS["cyan"], work["reference"], weight, "KHỐI LƯỢNG"

    flow = state.get("physical_flow") or {}
    progress = visible_cycle_progress(state)
    busy = state.get("busy")
    tag = (progress.get("crab_tag") if busy else None) or flow.get("crab_tag")
    result = saved_result(state)
    if result:
        return ("Đã lưu lượt đo", COLOURS["green"], result["crab_tag"],
                result.get("grams"), "KHỐI LƯỢNG ĐÃ LƯU")

    phase = (progress.get("step") or state.get("phase")) if busy else progress.get("status")
    actual_colour = flow.get("actual_colour") or flow.get("colour")
    colour = COLOURS.get(actual_colour, COLOURS["cyan"])
    if phase in STEPS:
        status = STEPS[phase]
    elif (state.get("inputs") or {}).get("door") == 1:
        status = "Chờ đóng cửa"
    elif actual_colour == "red":
        status = "Trạm cần kiểm tra"
    else:
        status = "Sẵn sàng" if tag else "Chờ mã cua"
    weight = progress.get("final_grams") if busy else None
    return status, colour, tag or "—", weight, "KHỐI LƯỢNG"


def progress_tile(state):
    work = state.get("work") or {}
    if not work.get("id"):
        return "Trạm rảnh", "Chọn trên CrabShare", COLOURS["cyan"]
    if work.get("mode") == "Intake" and not open_door_weighing(state):
        return "Cân nhập cua", "Kiểm tra cân và cửa", COLOURS["cyan"]
    if open_door_weighing(state):
        confirmed = (state.get("final_intake_weight") or {}).get("grams") is not None
        return "Cân đầu vào", "Số cân cuối cùng" if confirmed else "Đang cân…", COLOURS["cyan"]
    if saved_result(state):
        return "Phân hạng", "Xem trên CrabShare", COLOURS["green"]
    progress = visible_cycle_progress(state)
    step = progress.get("step") or (state.get("phase") if state.get("busy") else None)
    steps = progress.get("steps") or []
    label = f"Tiến trình · {steps.index(step) + 1}/{len(steps)}" if step in steps else "Tiến trình"
    status = progress.get("status")
    if not state.get("hardware_online"):
        return label, "Mất kết nối trạm", COLOURS["red"]
    if status == "error":
        return label, STEPS.get(step, STEPS["error"]), COLOURS["red"]
    if status == "cancelled":
        return label, STEPS["cancelled"], COLOURS["yellow"]
    if state.get("busy"):
        return label, STEPS.get(step, "Đang xử lý"), COLOURS["cyan"]
    return label, "Chờ lượt cân", "#b4c2d1"


def render(state):
    status, colour, tag, weight, weight_label = values(state)
    footer_title, footer_text, footer_colour = progress_tile(state)
    frame = Image.new("RGB", (240, 240), "#101822")
    draw = ImageDraw.Draw(frame)
    draw.rounded_rectangle((11, 11, 229, 42), radius=8, fill="#233344")
    draw.ellipse((20, 23, 26, 29), fill=colour)
    work = state.get("work") or {}
    mode = work.get("mode")
    heading = {"Intake": "Cân nhập cua", "Grading": "Phân hạng cua"}.get(mode, "Chờ chọn chế độ")
    draw.text((34, 16), heading, font=font(16, True), fill=colour)
    if mode == "Grading":
        tag_label = "Lô " + work.get("reference", "") + " · Mã cua"
        footer_title = status
    elif mode == "Intake":
        tag_label = "PHIẾU NHẬP CUA"
    else:
        tag_label = "TRẠM"
    draw.text((13, 55), tag_label, font=font(12, True), fill="#b4c2d1")
    for size in (21, 18, 15, 12):
        tag_font = font(size, True)
        if draw.textlength(tag, font=tag_font) <= 214:
            break
    draw.text((13, 70), tag, font=tag_font, fill="white")
    draw.line((13, 104, 227, 104), fill="#33465a")
    draw.text((13, 116), weight_label, font=font(12, True), fill="#b4c2d1")
    draw.text((13, 130), metric(weight, "g", 1), font=font(37, True), fill="white")
    draw.rounded_rectangle((11, 183, 229, 229), radius=8, fill="#233344")
    draw.text((20, 188), footer_title, font=font(12), fill="#b4c2d1")
    draw.text((20, 205), footer_text, font=font(16, True), fill=footer_colour)
    return frame


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--rotate", type=int, choices=range(4), default=0)
    parser.add_argument("--preview", metavar="PNG", help="Xuất ảnh mẫu, không cần Raspberry Pi")
    args = parser.parse_args()
    if args.preview:
        render({"hardware_online": True, "last_result": {
            "complete": True, "crab_tag": "CS-2611-T1-002", "grams": 320.5,
        }}).save(args.preview)
        return

    from luma.core.interface.serial import spi
    from luma.lcd.device import st7789

    # BL cấp cố định 3,3 V. Driver chỉ giữ DC và RST, dùng CE0 qua SPI0.
    serial = spi(port=0, device=0, gpio_DC=25, gpio_RST=24, bus_speed_hz=8_000_000)
    display = st7789(serial, width=240, height=240, rotate=args.rotate, backlight=lambda _on: None)
    previous = None
    while True:
        try:
            with urlopen(STATION_STATE_URL, timeout=2) as response:
                state = json.load(response)
        except (OSError, ValueError):
            state = {}
        snapshot = values(state), progress_tile(state)
        if snapshot != previous:
            display.display(render(state))
            previous = snapshot
        time.sleep(0.5)


if __name__ == "__main__":
    try:
        main()
    except KeyboardInterrupt:
        pass
