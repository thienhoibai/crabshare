# Trạng thái kết nối trạm GradeAI

Web hiển thị chờ kết nối, tự kiểm tra mỗi 1,5 giây, hướng dẫn khi chờ trên 30 giây,
và LAN/Wi-Fi, tên Wi-Fi, interface, IP Pi do thiết bị báo về. Dữ liệu cũ được ghi là lần gần nhất.
SSH là công cụ quản trị, không phải đường truyền riêng của dữ liệu cân.

`network_status.py` đọc route đến API CrabShare rồi xác định interface Wi-Fi/Ethernet
từ sysfs. Trên Wi-Fi, dùng `iw` để đọc SSID đang kết nối. Cache 10 giây.
Khi Pi chưa gửi SSID, web hiển thị nhãn Wi-Fi.

## Cập nhật Pi đang chạy GradeAI App 1.2

Chỉ cập nhật khi trạm rảnh. Sao lưu `app.py`, `station.py`, `physical_flow.py` và
`network_status.py` (nếu có) trước khi thay đổi.
Chép `network_status.py` cạnh `app.py` trong thư mục ứng dụng Pi.
Nếu Pi chưa gửi trạng thái LAN/Wi-Fi, áp dụng `connection-status.patch` tại thư mục ứng dụng.
Nếu cần cân lại cùng mã cua, áp dụng thêm `remeasure-session.patch` một lần:

```sh
git apply --check /path/to/connection-status.patch
git apply /path/to/connection-status.patch
git apply --check /path/to/remeasure-session.patch
git apply /path/to/remeasure-session.patch
python3 -m py_compile app.py network_status.py physical_flow.py station.py
sudo systemctl restart gradeai-demo
```

Nếu một patch không khớp phiên bản, kiểm tra trước xem Pi đã có thay đổi đó chưa.
Giữ nguyên file cấu hình URL API, mã/khóa thiết bị, hiệu chuẩn và dữ liệu lượt cân.
Backend đọc `networkSsid` cùng thông tin kết nối trong heartbeat và mở lượt cân lại
qua API `POST /api/measurement-sessions/{sessionNo}/remeasure`. Các thay đổi này
dùng dữ liệu phiên đo và trạng thái thiết bị hiện có.

## Thử đèn và camera tại trạm

- Trên laptop, chạy `node deploy/gradeai/diagnostics/lamp-local.cjs` khi tunnel tới API trạm đã mở ở cổng 18088. Mở `http://127.0.0.1:18089/` để thử riêng đèn hoặc chạy chu kỳ đỏ → vàng trong 20 giây.
- Để chỉnh dây bằng camera trực tiếp, đặt `diagnostics/live_preview.py` trên Pi. Mở tunnel SSH từ cổng 18091 của laptop tới `127.0.0.1:18091` của Pi, rồi chạy `PYTHONPATH=/home/gradeai/gradeai-demo python3 live_preview.py` trên Pi khi trạm rảnh. Mở `http://127.0.0.1:18091/` trên laptop và bấm **Tắt đèn và camera** khi xong.
- Với bản workbench có trang chẩn đoán, `diagnostics/workbench-yellow.patch` cập nhật nội dung chu kỳ và thời hạn dò vàng. Kiểm tra bằng `git apply --check` từ thư mục gốc workbench trước khi áp dụng.

## Cập nhật tự bắt đèn soi màu Vàng 2 nhịp (Dual-Exposure)

Thư mục `yellow-dual-exposure/` chứa bản thử cho đèn soi bốn chế độ (đỏ → vàng → trắng → nhấp nháy 3 màu):

- **`camera_capture.py`**: hỗ trợ `awbgains_override` (`--awbgains 1.6,1.5`) trong khi vẫn giữ Auto Exposure cho nhịp dò màu.
- **`soi_colour.py`**: phân loại màu trên 2 thanh trắng tham chiếu (`top`, `right`) bằng tỷ số tuyến tính bất biến AWB (`R_lin / B_lin`, khử `ColourGains`), hỗ trợ fallback 1 thanh khi càng cua che thanh phụ và từ chối nếu 2 thanh mâu thuẫn.
- **`station.py`**: nâng cấp `capture_verified_yellow` sang chế độ 2 nhịp (`camera_rails_awb_locked_dual_exposure`):
  1. **Nhịp 1 (dò màu)**: Auto Exposure + khóa AWB `[1.6, 1.5]`; tắt ít nhất 8 giây để về đỏ, bật đỏ rồi tắt 0,35 giây và bật lại để chọn vàng. Nếu ảnh dò chưa xác nhận vàng, trạm thử lại từ đầu một lần.
  2. **Nhịp 2 (chụp ảnh soi)**: giữ nguyên đèn Vàng đang sáng, chụp `red.jpg` ở phơi sáng cao (`150000 µs`, `gain 3.0`, `awb [1.6, 1.5]`) phục vụ Nhân viên kiểm phẩm (QC) đánh giá gạch cua.

Cài đặt khi trạm đang rảnh (script tự kiểm tra `PIL`, trạng thái rảnh, sao lưu trước khi ghi đè, biên dịch kiểm tra và tự rollback nếu lỗi):

```sh
bash /path/to/deploy/gradeai/yellow-dual-exposure/deploy-yellow-dual-exposure.sh --dir /home/gradeai/gradeai-demo --enable-verify
```

## Kiểm tra

```sh
# tại deploy/gradeai
python3 -m unittest discover -s tests -p "test_*.py" -v

# tại web
npm run build
npm run test:kyc -- tests/gradeai-connection.spec.ts tests/gradeai-batch-navigation.spec.ts
```

Đã xác nhận trên Pi thật: Wi-Fi qua `wlan0`; web nhận trạng thái online và IP Pi.
Kiểm thử LAN dùng route giả lập, không yêu cầu đổi dây/mạng của trạm đang chạy.
Nhánh này chỉ chuẩn bị mã để xem xét; chưa triển khai production.

## Màn hình trạng thái TFT ST7789

Màn ST7789 240 × 240 trên GradeAI dùng Raspberry Pi 3B+. Dịch vụ đọc trạng thái cân
từ `http://127.0.0.1:8088/api/state` và trạng thái mạng từ NetworkManager.
Màn hình hiện mã cua, khối lượng và tiến trình. Khi lưu lượt đo thành công,
màn hình hiển thị «Phân hạng» và chỉ dẫn xem kết quả trên CrabShare.

| Chân TFT | Chân vật lý Pi |
| --- | --- |
| SDA | 38 |
| SCL | 19 |
| CS | 26 |
| DC | 22 |
| RST | 37 |
| GND | 6 |
| VCC, BL | Chung đường nguồn 3,3 V qua breadboard, từ chân 1 hoặc 17 |

Trên Pi dùng tài khoản dịch vụ `gradeai`, cần có `python3-lgpio`, `python3-pil`,
`fonts-dejavu-core`, `nmcli`, `ip` và `fuser`. Bộ điều khiển SPI0 phải đã
được bật và không có thiết bị SPI0 khác đang sử dụng. Dịch vụ tạm nhả SPI0
để điều khiển màn hình bằng GPIO và gắn lại bộ điều khiển khi dừng.

Khi trạm rảnh, chạy tại thư mục gốc repo trên Pi để cài riêng dịch vụ TFT:

```sh
cd deploy/gradeai/tft
sudo install -d -m 0755 /usr/local/lib/gradeai-tft
sudo install -m 0644 gradeai_tft.py gradeai_tft_monitor.py test_st7789.py /usr/local/lib/gradeai-tft/
sudo install -m 0755 gradeai-tft-spi.sh /usr/local/lib/gradeai-tft/
sudo install -m 0644 gradeai-tft.service /etc/systemd/system/
sudo systemctl daemon-reload
sudo systemctl enable gradeai-tft.service
sudo systemctl restart gradeai-tft.service
systemctl status gradeai-tft.service
```

Dịch vụ dùng `--rotate 270` để xoay giao diện 90° sang phải so với chiều gốc của màn.
Chương trình monitor hỗ trợ `--rotate 0`, `--rotate 90`, `--rotate 180` và `--rotate 270`.

## Cân cua đầu vào

Với GradeAI App 1.2, chép `intake_weight.py` cạnh `app.py`, áp dụng `final-intake-weight.patch` tại thư mục ứng dụng rồi áp dụng `station-work.patch` và dùng phiên bản TFT đi cùng. Cập nhật API với migration V067, V068 và web trong cùng đợt phát hành. Trạm tự giữ số cuối khi cân ổn định. Nhấc cua để cân về rỗng trước khi đặt con tiếp theo.

Người nuôi chọn trạm, chế độ và phiếu nhập hoặc lô trước khi cân. QC nhận số theo đúng phiếu. Cân xuất giao ghi riêng trên từng đợt giao theo quy cách.
