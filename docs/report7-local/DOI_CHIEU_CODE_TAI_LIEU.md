# Đối chiếu code và tài liệu: bỏ Evidence reviewer, rating, Farm staff

Tệp chung giữa cuộc trò chuyện sửa tài liệu và cuộc trò chuyện sửa code. Bên code chỉ điền mục 3.

## 1. Tài liệu đã đổi (28/12/2026, bản Word ở máy, Google Doc chưa sửa)

| Phần | Report | Đã đổi |
|---|---|---|
| Evidence reviewer | 3, 4, 6, 7 | Platform administrator xét ảnh (BR-139, BR-140, UC47); bỏ tài khoản demo reviewer |
| Rating | 1, 3, 4, 5, 7 | UC34 và BR-176 ghi Removed; bỏ khỏi bảng quyền, bảng dữ liệu; thêm một dòng vào bảng so với phiếu (phiếu có ghi khách được đánh giá) |
| Farm staff | 1, 3, 4, 6, 7 | Farm owner làm mọi việc của trại (BR-007); bỏ cột quyền và tài khoản demo staff |
| Hình | 3 | Figure 5, 6, 9, 10, 11, 15 |
| Hình | 4 | Figure 4, 13, 14, 15 |
| Số đếm | 5, 7 | 69/70 use case, 257 luật đã làm, 7 luật đã bỏ, 310/310 mục cam kết |

## 2. Tài liệu đang đi trước code
Những chỗ này chỉ đúng khi code đã xoá xong:
- Toàn bộ mục 1.
- Report 5 và Chương VI của Report 7: số test (2.021 backend, 1.070 web, 399 mobile, 33 Python) vẫn là kết quả của commit 4852fde3, lúc ba phần này còn trong code. Phải chạy lại và thay số.
- Report 2, 4, 5, 6: migration mới nhất đang ghi V124; Report 4: khoảng 490 endpoint.
- Report 4, Figure 3: hình còn ghi V001–V121.

## 3. Code báo lại (bên code điền)

### Đã sửa
| Phần | Tệp / API / mã lỗi / database | Ghi chú |
|---|---|---|

### Phần liên quan phát hiện thêm
| Phát hiện | Cách xử lý | Report và mục cần sửa |
|---|---|---|

### Số liệu mới cho tài liệu
| Mục | Giá trị mới |
|---|---|
| Commit | |
| Migration mới nhất | |
| Số endpoint / số bảng | |
| Test backend không database / có database | |
| Test web / mobile / Python | |
| Mutation score | |

### Cần người dùng quyết
-
