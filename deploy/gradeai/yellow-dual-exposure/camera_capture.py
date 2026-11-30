"""Guarded rpicam capture for the IMX219 already installed on the station.

Only a successful, checked capture is promoted to white.jpg / red.jpg.
No GPIO ownership here: Station controls the light and the door interlock.
"""
from __future__ import annotations

import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import time
import uuid


def camera_command(binary, output, metadata, channel, config):
    if channel not in ("white", "red"):
        raise ValueError("Kênh camera không hợp lệ.")
    requested = {"mode": "manual" if config["camera_manual"] else "auto"}
    command = [binary, "--nopreview", "--timeout", "1200", "--encoding", "jpg",
               "--output", str(output), "--metadata", str(metadata), "--metadata-format", "json"]
    if config["camera_manual"]:
        requested.update(exposure_us=config[channel + "_exposure_us"],
                         gain=config["camera_gain"],
                         colour_gains=[config["camera_wb_red"], config["camera_wb_blue"]])
        command += ["--shutter", str(requested["exposure_us"]), "--gain", str(requested["gain"]),
                    "--awbgains", ",".join(str(v) for v in requested["colour_gains"])]
    elif config.get("awbgains_override"):
        wb_red, wb_blue = config["awbgains_override"]
        requested.update(mode="auto_locked_awb", colour_gains=[wb_red, wb_blue])
        command += ["--awbgains", f"{wb_red},{wb_blue}"]
    return command, requested


def capture_photo(path, guard, channel, config):
    guard()
    binary = shutil.which("rpicam-still") or shutil.which("libcamera-still")
    if not binary:
        raise RuntimeError("Chưa có rpicam-still trên Pi.")
    path = Path(path)
    if path.exists():
        raise FileExistsError(f"Không ghi đè ảnh đã có: {path.name}.")
    path.parent.mkdir(parents=True, exist_ok=True)
    stem = ".capture-" + uuid.uuid4().hex
    temporary = path.with_name(stem + ".jpg")
    metadata = path.with_name(stem + ".json")
    command, requested = camera_command(binary, temporary, metadata, channel, config)
    proc = None
    try:
        with tempfile.TemporaryFile(mode="w+t") as log:
            proc = subprocess.Popen(command, stdout=log, stderr=subprocess.STDOUT)
            deadline = time.monotonic() + 20
            while proc.poll() is None:
                guard()
                if time.monotonic() > deadline:
                    raise TimeoutError("Camera chưa chụp xong sau 20 giây.")
                time.sleep(.02)
            guard()
            if proc.returncode:
                log.seek(0)
                raise RuntimeError("Camera chụp lỗi: " + log.read()[-2000:])
            if not temporary.is_file() or temporary.stat().st_size < 100:
                raise RuntimeError("Camera không tạo ảnh JPEG hợp lệ.")
            with temporary.open("rb") as image:
                beginning = image.read(2)
                image.seek(-2, 2)
                ending = image.read(2)
            if beginning != b"\xff\xd8" or ending != b"\xff\xd9":
                raise RuntimeError("Ảnh camera chưa ghi hoàn chỉnh.")
            try:
                actual = json.loads(metadata.read_text(encoding="utf-8"))
            except (OSError, ValueError) as exc:
                raise RuntimeError("Thiếu thông số thực tế của ảnh camera.") from exc
            if isinstance(actual, list) and actual:
                actual = actual[-1]
            if not isinstance(actual, dict) or not actual:
                raise RuntimeError("Thông số thực tế của ảnh camera không hợp lệ.")
            guard()
            os.replace(temporary, path)
            return {"requested": requested, "actual": actual, "backend": Path(binary).name}
    finally:
        if proc is not None and proc.poll() is None:
            proc.terminate()
            try:
                proc.wait(timeout=2)
            except subprocess.TimeoutExpired:
                proc.kill()
                proc.wait()
        temporary.unlink(missing_ok=True)
        metadata.unlink(missing_ok=True)
