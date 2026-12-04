"""Show live GradeAI and Wi-Fi state on the wired ST7789."""

import argparse
from concurrent.futures import ThreadPoolExecutor
from contextlib import contextmanager
from ctypes import CDLL, c_char_p, c_size_t, c_void_p
from ipaddress import IPv4Interface
import json
from pathlib import Path
from struct import iter_unpack, pack
import subprocess
import time
from urllib.request import urlopen

from PIL import Image, ImageChops, ImageDraw

from gradeai_tft import STATION_STATE_URL, font, metric, progress_tile, render, values
from test_st7789 import Display


SIZE = 240
TILE_SIZE = 48
WINDOW_COMMAND_BYTES = 11  # CASET (5), RASET (5), RAMWR (1)
STATION_INTERVAL = 0.25
STATION_RETRY_GRACE = 1.25
NETWORK_INTERVAL = 2
WIFI_GRACE = 25
RECONNECT_GRACE = 8
PINS = (20, 10, 7, 25, 26)  # SDA, SCL, CS, DC, RST (BCM numbering)
NETWORK_COLORS = {
    "boot": "#fde047",
    "connecting": "#fde047",
    "connected": "#86efac",
    "reconnecting": "#fde047",
    "error": "#fca5a5",
    "lan": "#93c5fd",
}
WIFI_REASONS = {
    "5": "Không nhận được IP",
    "6": "Địa chỉ IP hết hạn",
    "7": "Thiếu mật khẩu Wifi",
    "8": "Wifi bị ngắt",
    "9": "Lỗi cấu hình Wifi",
    "10": "Lỗi xác thực Wifi",
    "11": "Xác thực quá thời gian",
    "15": "Lỗi xin địa chỉ IP",
    "16": "Lỗi cấp địa chỉ IP",
    "17": "Không nhận được IP",
    "53": "Không tìm thấy mạng Wifi",
    "64": "Trùng địa chỉ IP",
    "78": "Mạng đang tắt",
}


def network_device(interface):
    try:
        result = subprocess.run(
            ["nmcli", "-t", "-f", "GENERAL.STATE,GENERAL.REASON,IP4.ADDRESS", "device", "show", interface],
            capture_output=True, text=True, check=True, timeout=2,
        )
        fields = dict(line.split(":", 1) for line in result.stdout.splitlines() if ":" in line)
        state = fields.get("GENERAL.STATE", "").partition(" ")[0]
        reason = fields.get("GENERAL.REASON", "").partition(" ")[0]
        addresses = (IPv4Interface(value).ip for key, value in fields.items()
                     if key.startswith("IP4.ADDRESS[") and value)
        if state == "100" and any(not ip.is_link_local and not ip.is_unspecified for ip in addresses):
            return True, ""
        if reason in WIFI_REASONS:
            return False, WIFI_REASONS[reason]
        return False, {
            "10": "Wifi chưa được quản lý",
            "20": "Wifi chưa sẵn sàng",
            "60": "Cần xác thực Wifi",
            "70": "Đang chờ địa chỉ IP",
            "100": "Wifi chưa có IPv4",
        }.get(state, "")
    except (OSError, ValueError, subprocess.SubprocessError):
        return False, "Không đọc được trạng thái mạng"


def network_status(connected, now, started, last_connected):
    if connected:
        return "connected"
    if last_connected is None:
        return "connecting" if now - started < WIFI_GRACE else "error"
    return "reconnecting" if now - last_connected < RECONNECT_GRACE else "error"


def prefers_lan(interface):
    try:
        result = subprocess.run(["ip", "-j", "-4", "route", "show", "default"],
                                capture_output=True, text=True, check=True, timeout=2)
        routes = json.loads(result.stdout)
        route = min(routes, key=lambda item: item.get("metric", 0), default={})
        return route.get("dev") == interface
    except (OSError, ValueError, subprocess.SubprocessError):
        return False


def probe_network(wifi_interface, lan_interface):
    connected, reason = network_device(wifi_interface)
    lan, _ = network_device(lan_interface)
    return connected, lan and (not connected or prefers_lan(lan_interface)), reason


def read_state():
    try:
        with urlopen(STATION_STATE_URL, timeout=0.75) as response:
            state = json.load(response)
        return state if isinstance(state, dict) else {}
    except (OSError, ValueError):
        return {}


def fitted_font(draw, text, width, max_size):
    for size in range(max_size, 9, -1):
        face = font(size, True)
        if draw.textlength(text, font=face) <= width:
            return face
    return font(9, True)


def frame_for(status, state, reason=""):
    color = NETWORK_COLORS[status]
    frame = Image.new("RGB", (SIZE, SIZE), "#101822")
    top, top_color = ("Đang khởi động", "#93c5fd") if status == "boot" else (
        values(state)[:2] if state else ("Đang chờ trạm cân", "#b4c2d1")
    )
    if state and status != "boot":
        body = render(state).crop((0, 43, SIZE, SIZE))
        y = 64 if status == "error" else 43
        if y != 43:
            body = body.resize((SIZE, SIZE - y), Image.Resampling.LANCZOS)
        frame.paste(body, (0, y))
    draw = ImageDraw.Draw(frame)
    draw.rounded_rectangle((11, 11, 229, 42), radius=8, fill="#233344")
    draw.ellipse((19, 23, 25, 29), fill=top_color)
    draw.text((30, 26), top, font=fitted_font(draw, top, 137, 16), fill=top_color, anchor="lm")
    draw.rounded_rectangle((175, 15, 225, 38), radius=7, fill="#101822", outline=color)
    draw.text((200, 26), "LAN" if status == "lan" else "Wifi", font=font(14, True), fill=color, anchor="mm")
    if status == "error":
        detail = reason or "Chưa kết nối mạng Wifi"
        draw.text((120, 53), detail, font=fitted_font(draw, detail, 210, 12), fill=color, anchor="mm")
    if not state or status == "boot":
        draw.text((120, 113), "GradeAI", font=font(29, True), fill="white", anchor="mm")
    return frame


def changed_regions(image, previous):
    if previous is None:
        yield (0, 0, image.width, image.height)
        return

    difference = ImageChops.difference(image, previous)
    bounds = difference.getbbox()
    if bounds is None:
        return

    min_x, min_y, max_x, max_y = bounds
    regions = []
    for top in range(min_y // TILE_SIZE * TILE_SIZE, max_y, TILE_SIZE):
        for left in range(min_x // TILE_SIZE * TILE_SIZE, max_x, TILE_SIZE):
            tile = (left, top, min(left + TILE_SIZE, max_x), min(top + TILE_SIZE, max_y))
            changed = difference.crop(tile).getbbox()
            if changed:
                x1, y1, x2, y2 = changed
                regions.append((left + x1, top + y1, left + x2, top + y2))

    split_bytes = sum(2 * (right - left) * (bottom - top) + WINDOW_COMMAND_BYTES
                      for left, top, right, bottom in regions)
    single_bytes = 2 * (max_x - min_x) * (max_y - min_y) + WINDOW_COMMAND_BYTES
    yield from regions if split_bytes < single_bytes else (bounds,)


def send_frame(panel, image, previous=None):
    for area in changed_regions(image, previous):
        left, top, right, bottom = area
        pixels = bytearray()
        for red, green, blue in iter_unpack("BBB", image.crop(area).tobytes()):
            pixels.extend(pack(">H", ((red & 248) << 8) | ((green & 252) << 3) | (blue >> 3)))
        panel.command(0x2A, pack(">HH", left, right - 1))
        panel.command(0x2B, pack(">HH", top, bottom - 1))
        panel.command(0x2C, pixels)


def visible_state(state):
    if not state:
        return None
    title, colour, tag, weight, weight_label = values(state)
    return title, colour, tag, metric(weight, "g", 1), weight_label, progress_tile(state)


@contextmanager
def fast_sender():
    driver_path = Path(__file__).with_name("st7789-fast.so")
    address = None
    try:
        model = Path("/proc/device-tree/model").read_bytes()
        if model.startswith(b"Raspberry Pi 3 Model B Plus") and driver_path.is_file():
            driver = CDLL(str(driver_path))
            driver.gradeai_tft_gpio_open.argtypes = []
            driver.gradeai_tft_gpio_open.restype = c_void_p
            driver.gradeai_tft_gpio_send.argtypes = [c_void_p, c_char_p, c_size_t]
            driver.gradeai_tft_gpio_send.restype = None
            driver.gradeai_tft_gpio_close.argtypes = [c_void_p]
            driver.gradeai_tft_gpio_close.restype = None
            address = driver.gradeai_tft_gpio_open()
    except (OSError, AttributeError) as error:
        print(f"TFT: native GPIO unavailable ({error})", flush=True)

    if not address:
        yield None
        return
    try:
        def send(data):
            driver.gradeai_tft_gpio_send(address, bytes(data), len(data))

        yield send
    finally:
        driver.gradeai_tft_gpio_close(address)


def run_display(panel, wifi_interface, lan_interface, rotation):
    with ThreadPoolExecutor(max_workers=1) as worker:
        started = time.monotonic()
        connection_check = worker.submit(probe_network, wifi_interface, lan_interface)
        previous = frame_for("boot", {}).rotate(rotation)
        draw_started = time.monotonic()
        send_frame(panel, previous)
        print(f"TFT: full frame {(time.monotonic() - draw_started) * 1000:.0f} ms", flush=True)
        print("TFT: boot", flush=True)

        connected, lan = False, False
        last_connected = None
        last_reason = ""
        previous_status = "boot"
        previous_view = None
        next_probe = started
        state = {}
        last_state_at = started
        while True:
            now = time.monotonic()
            if connection_check is not None and connection_check.done():
                connected, lan, reason = connection_check.result()
                connection_check = None
                next_probe = now + NETWORK_INTERVAL
                if connected:
                    last_connected = now
                    last_reason = ""
                elif reason:
                    last_reason = reason
            if connection_check is None and now >= next_probe:
                connection_check = worker.submit(probe_network, wifi_interface, lan_interface)

            status = "lan" if lan else network_status(connected, now, started, last_connected)
            snapshot = read_state()
            if snapshot:
                state = snapshot
                last_state_at = now
            elif time.monotonic() - last_state_at >= STATION_RETRY_GRACE:
                state = {}
            reason = last_reason if status == "error" else ""
            view = (status, reason, visible_state(state))
            if view != previous_view:
                image = frame_for(status, state, reason).rotate(rotation)
                send_frame(panel, image, previous)
                previous = image
                previous_view = view
            if status != previous_status:
                print(f"TFT: {status}", flush=True)
                previous_status = status
            time.sleep(max(0, now + STATION_INTERVAL - time.monotonic()))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--interface", default="wlan0")
    parser.add_argument("--lan-interface", default="eth0")
    parser.add_argument("--rotate", type=int, choices=(0, 90, 180, 270), default=0)
    args = parser.parse_args()

    import lgpio

    handle = lgpio.gpiochip_open(0)
    try:
        with fast_sender() as send_bytes:
            panel = Display(lgpio, handle, PINS, send_bytes=send_bytes)
            panel.initialize()
            print(f"TFT: {'native' if send_bytes else 'Python'} GPIO transfer", flush=True)
            run_display(panel, args.interface, args.lan_interface, args.rotate)
    finally:
        lgpio.gpiochip_close(handle)


if __name__ == "__main__":
    main()
