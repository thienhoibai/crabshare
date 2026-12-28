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

## 3. Code báo lại (điền 28/12/2026)

Làm trên nhánh `refactor/remove-reviewer-rating-staff`, tách từ `develop` 4852fde3. Đã commit và đẩy (47a92565), CHƯA merge, CHƯA chạy trên database thật.

### Đã sửa
| Phần | Tệp / API / mã lỗi / database | Ghi chú |
|---|---|---|
| Evidence reviewer | Bỏ vai trò `EvidenceReviewer` và policy `Reviewer`. `/api/review/evidence…` chỉ còn Quản trị viên | Mã lỗi `evidence.reviewer_required`, `evidence.reviewer_conflict` giữ tên. Admin có góp vốn vào Lô vẫn không được thẩm định Lô đó |
| Hồ sơ người dùng | `/api/auth` hồ sơ: bỏ `reviewerSummary`; `adminSummary` thêm 5 số liệu thẩm định | Trang hồ sơ Admin hiện khối "Hoạt động thẩm định bằng chứng" |
| Kiểm cua từ xa | `POST /api/goods-receipts/{receiptNo}/remote-review`, `/withdraw-flag`: chỉ nhân viên kiểm phẩm được giao | Admin xem được hàng đợi, không duyệt được |
| Rating | Bỏ `POST /api/preorders/{orderNo}/rating`, `rating.not_delivered`, `rating.exists`, cấu hình `PublishRatings`, sao trên trang chủ và thẻ trại (web, app) | Tab đơn hàng đổi tên thành "Khiếu nại" |
| Farm staff | Mọi thao tác của trại chỉ còn chủ trại. Bỏ mã lỗi `box.owner_required`, `production.owner_required`, `operator.owner_required`, `contract.owner_only` | Người không thuộc trại nhận `auth.operator_only`, `contract.not_party` hoặc lỗi thành viên. Phiên đăng nhập cũ của nhân viên mất quyền ngay |
| Tài khoản mẫu | Bỏ reviewer@, reviewer2@, staff@, staff2@, staff3@ | Chỉ không tạo mới; tài khoản đã có trên máy chủ không bị xoá |
| Database | `V127__remove_reviewer_rating_staff.sql` | Xoá dòng đánh giá, quyền reviewer, thành viên Staff; siết 3 ràng buộc; bỏ cột `sales_record.stars`, `comment`. Giữ tài khoản, nhật ký và phán quyết cũ |

### Phần liên quan phát hiện thêm
| Phát hiện | Cách xử lý | Report và mục cần sửa |
|---|---|---|
| Phiếu kiểm từ xa quá hạn chỉ được cảnh báo, không tự chuyển | Không sửa. Admin đã có chức năng phân công lại nhân viên kiểm phẩm cho phiếu đang chờ | Report 3 và 7: ghi lối xử lý là Admin phân công lại |
| Một tài khoản vừa là Admin vừa là nhà đầu tư thì code không chặn góp vốn | Không sửa, chỉ báo | Không ghi trong report là "Admin không được góp vốn" |
| Tên gọi "Người thẩm định" còn trên màn hình người nuôi (web, app) | Đã đổi thành "Quản trị viên" | Kiểm ảnh màn hình cũ ở Report 6, 7 |
| `backend/scripts/Validate-VI01-06Local.ps1` gọi API thành viên không còn tồn tại | Không sửa, script đã hỏng từ trước | Không |
| Ảnh sơ đồ cũ ở `docs/diagrams-capstone-2026-12-26` còn chữ Farm staff, Evidence reviewer | Không sửa (tài liệu lưu trữ) | Không dùng lại các ảnh này |

### Số liệu mới cho tài liệu
| Mục | Giá trị mới |
|---|---|
| Commit | 47a92565, nhánh `refactor/remove-reviewer-rating-staff` (đã đẩy, chưa merge) |
| Migration mới nhất | V127 (V125, V126 dành cho hai nhánh chưa merge) |
| Số endpoint / số bảng | 497 (trước là 498) / 62 bảng nghiệp vụ, không kể `SchemaVersions` |
| Test backend | 1.951 ca trên bản cuối: 1.950 đạt, 1 lỗi (đăng ký hộ kinh doanh, mã 422); chạy riêng cả nhóm đó hai lần đều 25/25 đạt |
| Test web / mobile / Python | 1.065 ca: 1.062 đạt, 2 bỏ qua, 1 lỗi (gửi ảnh thay thế; lỗi này có sẵn trên `develop` khi chạy trong cùng máy cloud) / 398 đạt / chưa chạy (phần Python không đổi, trừ script nghiệm thu máy chủ) |
| Mutation score | Chưa chạy lại; 76,85% là số trước khi xoá |

### Cần người dùng quyết
- Duyệt mở PR và merge vào `develop`.
- Trước khi chạy V127 trên database thật: chạy `database/reference/V127_count_affected_rows.sql` (chỉ đọc), xem số dòng sẽ mất rồi mới đồng ý.
- Giữ hay bỏ cột `operator_member.member_role` (giờ chỉ còn giá trị Owner). Đề xuất: giữ.
- Có chặn Admin góp vốn hay không.
