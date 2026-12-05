#!/usr/bin/env bash
# Cài đặt bản cập nhật tự bắt đèn soi màu Vàng 2 nhịp (Dual-Exposure) cho GradeAI App trên Raspberry Pi.
# Sử dụng:
#   bash deploy-yellow-dual-exposure.sh [--dir /home/gradeai/gradeai-demo] [--service gradeai-demo] [--enable-verify]
set -euo pipefail

APP_DIR="/home/gradeai/gradeai-demo"
SERVICE_NAME="gradeai-demo"
API_URL="http://127.0.0.1:8088"
ENABLE_VERIFY=false

while [[ $# -gt 0 ]]; do
  case "$1" in
    --dir)
      APP_DIR="$2"
      shift 2
      ;;
    --service)
      SERVICE_NAME="$2"
      shift 2
      ;;
    --api-url)
      API_URL="$2"
      shift 2
      ;;
    --enable-verify)
      ENABLE_VERIFY=true
      shift
      ;;
    -h|--help)
      echo "Cách dùng: bash $0 [--dir PATH] [--service NAME] [--api-url URL] [--enable-verify]"
      exit 0
      ;;
    *)
      echo "Tham số không hỗ trợ: $1" >&2
      exit 2
      ;;
  esac
done

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
FILES=("camera_capture.py" "soi_colour.py" "roe_sign.py" "station.py")

for f in "${FILES[@]}"; do
  if [[ ! -f "${SCRIPT_DIR}/${f}" ]]; then
    echo "Thiếu file nguồn: ${SCRIPT_DIR}/${f}" >&2
    exit 1
  fi
done

if [[ ! -d "${APP_DIR}" ]]; then
  echo "Không tìm thấy thư mục ứng dụng Pi: ${APP_DIR}" >&2
  exit 1
fi

echo "[1/6] Kiểm tra Python & Pillow trên Pi..."
python3 -c "import PIL; print('Pillow OK:', PIL.__version__)"

echo "[2/6] Kiểm tra trạm GradeAI đang rảnh..."
python3 - "${API_URL}" <<'PY'
import json
import sys
import urllib.request

url = sys.argv[1].rstrip("/") + "/api/state"
try:
    with urllib.request.urlopen(url, timeout=5) as resp:
        state = json.loads(resp.read().decode("utf-8"))
except Exception as exc:
    print(f"Cảnh báo: Không gọi được {url} ({exc}). Nếu service đang tắt hãy tiếp tục thận trọng.")
    sys.exit(0)

if state.get("busy") or state.get("operation_id"):
    print("LỖI: Trạm đang bận thao tác; chỉ cập nhật khi trạm rảnh.", file=sys.stderr)
    sys.exit(1)
print("Trạm rảnh (busy=false), sẵn sàng sao lưu và cập nhật.")
PY

BACKUP_DIR="${APP_DIR}/before-yellow-dual-exposure-$(date +%Y%m%d-%H%M%S)"
echo "[3/6] Sao lưu bản đang chạy vào ${BACKUP_DIR}..."
mkdir -p "${BACKUP_DIR}"
for f in "${FILES[@]}"; do
  if [[ -f "${APP_DIR}/${f}" ]]; then
    cp -a "${APP_DIR}/${f}" "${BACKUP_DIR}/${f}"
  fi
done
if [[ -f "${APP_DIR}/data/config.json" ]]; then
  cp -a "${APP_DIR}/data/config.json" "${BACKUP_DIR}/config.json"
fi

rollback() {
  echo "!!! Phát hiện lỗi — đang tự động khôi phục từ ${BACKUP_DIR}..." >&2
  for f in "${FILES[@]}"; do
    if [[ -f "${BACKUP_DIR}/${f}" ]]; then
      cp -a "${BACKUP_DIR}/${f}" "${APP_DIR}/${f}"
    else
      rm -f "${APP_DIR}/${f}"
    fi
  done
  if [[ -f "${BACKUP_DIR}/config.json" ]]; then
    cp -a "${BACKUP_DIR}/config.json" "${APP_DIR}/data/config.json"
  fi
  cp -a "${BACKUP_DIR}/crabshare_contract.py" "${APP_DIR}/crabshare_contract.py"
  sudo systemctl restart "${SERVICE_NAME}" || true
  echo "Đã khôi phục bản trước khi cập nhật." >&2
}

cp -a "${APP_DIR}/crabshare_contract.py" "${BACKUP_DIR}/crabshare_contract.py"
trap 'rollback' ERR

echo "[4/6] Chép các file mới và kiểm tra biên dịch Python..."
for f in "${FILES[@]}"; do
  cp "${SCRIPT_DIR}/${f}" "${APP_DIR}/${f}"
done
if ! grep -Fq "meta['roeSign'] = roe_sign" "${APP_DIR}/crabshare_contract.py"; then
  patch --forward --batch --fuzz=0 "${APP_DIR}/crabshare_contract.py" < "${SCRIPT_DIR}/export-roe-sign.patch"
fi
python3 -m py_compile "${APP_DIR}/crabshare_contract.py" "${APP_DIR}/roe_sign.py" "${APP_DIR}/camera_capture.py" "${APP_DIR}/soi_colour.py" "${APP_DIR}/station.py"

if [[ "${ENABLE_VERIFY}" == "true" ]]; then
  echo "[5/6] Bật soi_verify_yellow=true trong ${APP_DIR}/data/config.json (giữ nguyên toàn bộ cấu hình khác)..."
  python3 - "${APP_DIR}/data/config.json" <<'PY'
import json
import os
import sys
from pathlib import Path

path = Path(sys.argv[1])
path.parent.mkdir(parents=True, exist_ok=True)
data = json.loads(path.read_text(encoding="utf-8")) if path.exists() else {}
data["soi_verify_yellow"] = True
tmp = path.with_name(path.name + ".tmp")
tmp.write_text(json.dumps(data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
os.replace(tmp, path)
print("Đã cập nhật soi_verify_yellow=true.")
PY
else
  echo "[5/6] Giữ nguyên cờ soi_verify_yellow trong data/config.json (dùng --enable-verify để bật tự động)."
fi

echo "[6/6] Khởi động lại dịch vụ ${SERVICE_NAME} và xác nhận trạng thái..."
sudo systemctl restart "${SERVICE_NAME}"

python3 - "${API_URL}" <<'PY'
import json
import sys
import time
import urllib.request

url = sys.argv[1].rstrip("/") + "/api/state"
deadline = time.monotonic() + 20.0
last_error = None
while time.monotonic() < deadline:
    try:
        with urllib.request.urlopen(url, timeout=3) as resp:
            if resp.status == 200:
                state = json.loads(resp.read().decode("utf-8"))
                if state.get("hardware_online") is True:
                    print("Health OK: hardware_online=true, phase=", state.get("phase"))
                    sys.exit(0)
                last_error = f"hardware_online={state.get('hardware_online')}"
    except Exception as exc:
        last_error = str(exc)
    time.sleep(0.5)

print(f"LỖI: Service không đạt trạng thái sẵn sàng sau 20 giây ({last_error}).", file=sys.stderr)
sys.exit(1)
PY

trap - ERR
echo "Hoàn tất cập nhật tự bắt đèn soi màu Vàng 2 nhịp. Bản sao lưu: ${BACKUP_DIR}"
