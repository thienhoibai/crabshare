"""Show live GradeAI and Wi-Fi state on the wired ST7789."""

import argparse
from ipaddress import IPv4Interface
import json
from struct import pack
import subprocess
import time
from urllib.request import urlopen

from PIL import Image, ImageChops, ImageDraw

from gradeai_tft import STATION_STATE_URL, font, render, values
from test_st7789 import Display


SIZE = 240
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


def read_state():
    try:
        with urlopen(STATION_STATE_URL, timeout=2) as response:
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


def send_frame(panel, image, previous=None):
    area = (0, 0, SIZE, SIZE) if previous is None else ImageChops.difference(image, previous).getbbox()
    if area is None:
        return
    left, top, right, bottom = area
    pixels = bytearray()
    for red, green, blue in image.crop(area).getdata():
        pixels.extend(pack(">H", ((red & 248) << 8) | ((green & 252) << 3) | (blue >> 3)))
    panel.command(0x2A, pack(">HH", left, right - 1))
    panel.command(0x2B, pack(">HH", top, bottom - 1))
    panel.command(0x2C, pixels)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--interface", default="wlan0")
    parser.add_argument("--lan-interface", default="eth0")
    parser.add_argument("--rotate", type=int, choices=(0, 90, 180, 270), default=0)
    args = parser.parse_args()

    import lgpio

    handle = lgpio.gpiochip_open(0)
    try:
        panel = Display(lgpio, handle, PINS)
        panel.initialize()
        started = time.monotonic()
        previous = frame_for("boot", {}).rotate(args.rotate)
        send_frame(panel, previous)
        print("TFT: boot", flush=True)
        time.sleep(1.5)
        last_connected = None
        last_reason = ""
        previous_status = "boot"
        while True:
            connected, reason = network_device(args.interface)
            lan, _ = network_device(args.lan_interface)
            now = time.monotonic()
            status = network_status(connected, now, started, last_connected)
            if connected:
                last_connected = now
                last_reason = ""
            elif reason:
                last_reason = reason
            if lan and (not connected or prefers_lan(args.lan_interface)):
                status = "lan"
            image = frame_for(status, read_state(), last_reason).rotate(args.rotate)
            send_frame(panel, image, previous)
            previous = image
            if status != previous_status:
                print(f"TFT: {status}", flush=True)
                previous_status = status
            time.sleep(1)
    finally:
        lgpio.gpiochip_close(handle)


if __name__ == "__main__":
    main()
