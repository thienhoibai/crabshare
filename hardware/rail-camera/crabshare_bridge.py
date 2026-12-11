#!/usr/bin/env python3
"""Cau noi giua xem_web.py tren Raspberry Pi va CrabShare Backend API (BR-230)."""
import json
import os
import threading
import time
import urllib.error
import urllib.request
import uuid
from datetime import datetime, timedelta, timezone
from pathlib import Path

CONFIG_PATH = Path.home() / "crabshare_config.json"
LOG_PATH = Path.home() / "crabshare_bridge.log"
TZ_VN = timezone(timedelta(hours=7))

DEFAULT_CONFIG = {
    "api_url": "https://crabshare.cloud",
    "device_code": "RC-KH-R01",
    "device_key": "",
    "rack_code": "R01",
    "first_box": 1,
    "box_count": 3,
    "columns": 3,
    "tiers": 2,
    "scan_tiers": 2,
    "chieu": 1,
    "ong": 3.0,
    "them": 9.0,
    "heartbeat_sec": 30,
    "poll_sec": 2,
}

_CONFIG_WRITE_LOCK = threading.Lock()


def log(msg):
    line = f"[{datetime.now(TZ_VN).strftime('%Y-%m-%d %H:%M:%S')}] {msg}"
    print(line, flush=True)
    try:
        with open(LOG_PATH, "a", encoding="utf-8") as f:
            f.write(line + "\n")
    except Exception:
        pass


def load_config():
    cfg = dict(DEFAULT_CONFIG)
    try:
        if CONFIG_PATH.is_file():
            cfg.update(json.loads(CONFIG_PATH.read_text(encoding="utf-8")))
    except Exception as e:
        log(f"Loi doc {CONFIG_PATH}: {e}")
    cfg["api_url"] = cfg["api_url"].rstrip("/")
    return cfg


def _request(method, url, headers=None, body=None, timeout=20):
    req = urllib.request.Request(url, data=body, method=method, headers=headers or {})
    try:
        with urllib.request.urlopen(req, timeout=timeout) as resp:
            return resp.status, resp.read().decode("utf-8", "replace")
    except urllib.error.HTTPError as e:
        return e.code, e.read().decode("utf-8", "replace")


def sync_layout_from_server(cfg, hb_data):
    """Dong bo rack_code, tiers, columns, scan_tiers, box_count, box_map tu HeartbeatResponse."""
    if not isinstance(hb_data, dict):
        return False
    layout = hb_data.get("layout")
    if not isinstance(layout, dict):
        return False
    raw_map = layout.get("boxMap")
    if not isinstance(raw_map, list) or len(raw_map) == 0:
        return False

    tiers = int(layout.get("tiers") or len(raw_map))
    cols = int(layout.get("columns") or (len(raw_map[0]) if isinstance(raw_map[0], list) else 0))
    if tiers <= 0 or cols <= 0:
        return False

    rack_code = str(layout.get("rackCode") or cfg.get("rack_code") or "").strip().upper()
    normalized_map = []
    for row in raw_map:
        if isinstance(row, list):
            normalized_map.append(["" if cell is None else str(cell).strip() for cell in row])

    updates = {
        "rack_code": rack_code,
        "tiers": tiers,
        "columns": cols,
        "scan_tiers": tiers,
        "box_count": cols,
        "box_map": normalized_map,
    }

    changed = any(cfg.get(k) != v for k, v in updates.items())
    if not changed:
        return False

    cfg.update(updates)
    with _CONFIG_WRITE_LOCK:
        try:
            disk_cfg = {}
            if CONFIG_PATH.is_file():
                disk_cfg = json.loads(CONFIG_PATH.read_text(encoding="utf-8"))
            disk_cfg.update(updates)
            tmp_path = CONFIG_PATH.with_suffix(".json.tmp")
            tmp_path.write_text(json.dumps(disk_cfg, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
            os.replace(tmp_path, CONFIG_PATH)
            log(f"Dong bo layout tu server: rack={rack_code} {tiers}x{cols} box_map={normalized_map}")
            return True
        except Exception as e:
            log(f"Loi luu {CONFIG_PATH} sau dong bo layout: {e}")
            return False


def send_heartbeat(cfg):
    url = f"{cfg['api_url']}/api/devices/heartbeat"
    payload = json.dumps({
        "deviceCode": cfg["device_code"],
        "firmwareVersion": "pi-railcam-1.0",
        "status": "ok",
        "queueLength": 0,
    }).encode("utf-8")
    headers = {
        "Content-Type": "application/json",
        "X-Device-Key": cfg["device_key"],
    }
    code, body = _request("POST", url, headers=headers, body=payload, timeout=10)
    log(f"Heartbeat -> {code} {body[:200]}")
    device_status = None
    if code == 200:
        try:
            data = json.loads(body)
            device_status = data.get("status")
            sync_layout_from_server(cfg, data)
        except Exception as e:
            log(f"Loi parse heartbeat JSON: {e}")
    return code, device_status


def poll_commands(cfg):
    url = f"{cfg['api_url']}/api/devices/{cfg['device_code']}/commands"
    headers = {"X-Device-Key": cfg["device_key"]}
    code, body = _request("GET", url, headers=headers, timeout=10)
    if code == 200:
        try:
            return json.loads(body)
        except Exception as e:
            log(f"Loi parse commands JSON: {e}")
    else:
        log(f"Poll commands -> {code} {body[:160]}")
    return []


def ack_command(cfg, command_id):
    url = f"{cfg['api_url']}/api/devices/commands/{command_id}/ack?deviceCode={cfg['device_code']}"
    headers = {"X-Device-Key": cfg["device_key"]}
    code, body = _request("POST", url, headers=headers, body=b"", timeout=10)
    log(f"Ack command #{command_id} -> {code} {body[:120]}")
    return code


def send_calibration(cfg, kind="position"):
    msg_id = str(uuid.uuid4())
    url = f"{cfg['api_url']}/api/devices/calibration"
    payload = json.dumps({
        "messageId": msg_id,
        "deviceCode": cfg["device_code"],
        "kind": kind,
        "performedAt": datetime.now(TZ_VN).isoformat(timespec="seconds"),
        "details": {"note": "pi-railcam"},
    }).encode("utf-8")
    headers = {
        "Content-Type": "application/json",
        "X-Device-Key": cfg["device_key"],
        "Idempotency-Key": msg_id,
    }
    code, body = _request("POST", url, headers=headers, body=payload, timeout=15)
    log(f"Calibration ({kind}) -> {code} {body[:160]}")
    return code


def resolve_box_code(cfg, tier_index, col_offset):
    """Map (0-based tier_index, 0-based col_offset) sang ma hop qua box_map hoac cong thuc first_box cu."""
    box_map = cfg.get("box_map")
    if isinstance(box_map, list) and len(box_map) > 0:
        if 0 <= tier_index < len(box_map):
            row = box_map[tier_index]
            if isinstance(row, list) and 0 <= col_offset < len(row) and row[col_offset] is not None:
                val = str(row[col_offset]).strip()
                return val or None
        return None
    first_box = int(cfg.get("first_box", 1))
    cols = int(cfg.get("columns", 3))
    return f"{first_box + tier_index * cols + col_offset:04d}"


def resolve_box_position(cfg, box_code):
    """Map ma hop sang (tier, col) 1-based qua box_map hoac cong thuc first_box cu. Tra ve (None, None) neu khong khop."""
    code_str = str(box_code).strip() if box_code is not None else ""
    if not code_str:
        return None, None
    box_map = cfg.get("box_map")
    if isinstance(box_map, list) and len(box_map) > 0:
        for t_idx, row in enumerate(box_map):
            if not isinstance(row, list):
                continue
            for c_idx, cell in enumerate(row):
                if cell is not None and str(cell).strip() == code_str:
                    return t_idx + 1, c_idx + 1
        return None, None
    first_box = int(cfg.get("first_box", 1))
    cols = int(cfg.get("columns", 3))
    tiers = int(cfg.get("tiers", 2))
    try:
        idx = int(code_str) - first_box
        if idx < 0:
            return None, None
        return (idx // cols) % tiers + 1, idx % cols + 1
    except Exception:
        return None, None


def upload_box_image(cfg, jpeg_bytes, box_code, run_id):
    msg_id = str(uuid.uuid4())
    now_iso = datetime.now(TZ_VN).isoformat(timespec="seconds")
    tier, col = resolve_box_position(cfg, box_code)
    if tier is None or col is None:
        tier, col = 1, 1

    meta = {
        "messageId": msg_id,
        "deviceCode": cfg["device_code"],
        "deviceType": "RailCamera",
        "rackCode": cfg["rack_code"],
        "boxCode": str(box_code),
        "tier": tier,
        "column": col,
        "runId": run_id,
        "capturedAt": now_iso,
        "illumination": "IR850",
    }
    boundary = f"----CrabShareBoundary{uuid.uuid4().hex}"
    parts = [
        (
            f"--{boundary}\r\n"
            f'Content-Disposition: form-data; name="meta"\r\n'
            f"Content-Type: application/json; charset=utf-8\r\n\r\n"
            f"{json.dumps(meta)}\r\n"
        ).encode("utf-8"),
        (
            f"--{boundary}\r\n"
            f'Content-Disposition: form-data; name="image"; filename="hop_{box_code}.jpg"\r\n'
            f"Content-Type: image/jpeg\r\n\r\n"
        ).encode("utf-8")
        + jpeg_bytes
        + b"\r\n",
        f"--{boundary}--\r\n".encode("utf-8"),
    ]
    body = b"".join(parts)
    headers = {
        "Content-Type": f"multipart/form-data; boundary={boundary}",
        "Content-Length": str(len(body)),
        "X-Device-Key": cfg["device_key"],
        "Idempotency-Key": msg_id,
    }
    url = f"{cfg['api_url']}/api/devices/ingest/box-images"
    code, resp_body = _request("POST", url, headers=headers, body=body, timeout=30)
    log(f"Upload box {box_code} (T{tier}C{col}, {len(jpeg_bytes)}B) -> {code} {resp_body[:160]}")
    return code, resp_body


def start_bridge(is_stopped, is_idle, run_command):
    def loop():
        last_hb = 0.0
        device_status = None
        log("Khoi dong cau noi CrabShare...")
        while not is_stopped():
            cfg = load_config()
            now = time.time()
            if now - last_hb >= float(cfg.get("heartbeat_sec", 30)):
                try:
                    _, next_status = send_heartbeat(cfg)
                    if next_status is not None:
                        device_status = next_status
                    last_hb = now
                except Exception as e:
                    log(f"Heartbeat loi: {e}")
                    last_hb = now - float(cfg.get("heartbeat_sec", 30)) + 5

            try:
                if device_status != "PendingPairing" and is_idle():
                    cmds = poll_commands(cfg)
                    for cmd in cmds:
                        if is_stopped() or not is_idle():
                            break
                        cid = cmd.get("commandId")
                        ctype = cmd.get("commandType")
                        bcode = cmd.get("boxCode")
                        log(f"Nhan lenh #{cid}: {ctype} (box={bcode})")
                        try:
                            run_command(cmd, cfg)
                        except Exception as e:
                            log(f"Thuc thi lenh #{cid} loi: {e}")
                        finally:
                            try:
                                ack_command(cfg, cid)
                            except Exception as e:
                                log(f"Ack lenh #{cid} loi: {e}")
            except Exception as e:
                log(f"Vong poll loi: {e}")

            step = float(cfg.get("poll_sec", 2))
            end = time.time() + step
            while time.time() < end and not is_stopped():
                time.sleep(0.2)
        log("Da dung cau noi CrabShare.")

    t = threading.Thread(target=loop, daemon=True)
    t.start()
    return t
