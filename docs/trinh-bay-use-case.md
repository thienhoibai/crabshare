# Trình bày use case CrabShare

Sáu hình đi theo thứ tự: Figure 2.1 (LV0), rồi SD1 đến SD5.

Nét liền là ai làm việc đó. `«include»` là bước bắt buộc bên trong. `«extend»` là nhánh tùy chọn. Mũi tên tam giác rỗng là kế thừa.

Sơ đồ hiện tại không có **UC13** và **UC15**.

## LV0 — Tổng quan

| Luồng | Ai | Làm gì |
|---|---|---|
| Vào hệ thống | Customer, Financial Investor, Operator, Platform Administrator | Gói **Identity & Onboarding** (UC01–UC06). eKYC Provider chỉ nối gói này. |
| Góp vốn | Financial Investor, Offtake Investor, Operator, Platform Administrator | Gói **Batch & Investment** (UC07–UC16). Digital Signature Service chỉ nối gói này. |
| Nuôi và thu hoạch | Financial Investor, Offtake Investor, Operator, Platform Administrator | Gói **Production & Harvest** (UC17–UC23, UC44–UC48). Farm Management System chỉ nối gói này. |
| Bán hàng | Customer, Operator, Platform Administrator | Gói **Sales & Orders** (UC24–UC34). |
| Quyết toán | Financial Investor, Operator, Platform Administrator | Gói **Settlement & Oversight** (UC35–UC43). |

Offtake Investor là loại của Financial Investor, nên kế thừa các gói của nhà đầu tư tài chính. Payment Service Provider nối bốn gói có tiền: góp vốn, nuôi, bán và quyết toán.

## SD1 — Identity & Onboarding

| Luồng | Ai | Làm gì |
|---|---|---|
| Vào hệ thống | Customer, Financial Investor, Operator | **UC01** Đăng ký tài khoản. Customer dừng ở đây. |
| Được giữ tiền | Financial Investor, Operator | **UC02** Xác minh danh tính, hệ thống gọi eKYC Provider. **UC03** Khai báo tài khoản nhận tiền. |
| Trở thành hộ nuôi | Operator, rồi Platform Administrator | **UC04** Nộp hồ sơ hộ nuôi. **UC05** Quản trị duyệt hồ sơ. |
| Ngoại lệ | Platform Administrator | **UC06** Duyệt ngoại lệ xác minh danh tính. `«extend»` của UC05. |

Offtake Investor kế thừa UC01, UC02, UC03.

## SD2 — Batch & Investment

| Luồng | Ai | Làm gì |
|---|---|---|
| Mở lô | Operator, rồi Platform Administrator | **UC07** Tạo lô và định mức chi phí. **UC08** Quản trị duyệt lô. |
| Ký hợp đồng | Operator, Financial Investor | **UC14** Ký hợp đồng qua Digital Signature Service. |
| Xem và theo dõi | Financial Investor | **UC09** Xem các lô đang gọi vốn. **UC16** Theo dõi danh mục. |
| Góp vốn | Financial Investor | **UC10** Cam kết vốn. Luôn gồm **UC11** xác nhận rủi ro và **UC12** thanh toán qua Payment Service Provider. |

Offtake Investor không có oval riêng trên SD2. Nếu hình vẫn có mũi tên tam giác rỗng lên Financial Investor thì Offtake làm UC09, UC10, UC14 và UC16 theo quyền kế thừa. Phần bao tiêu còn trên hình là **UC23** ở SD3.

## SD3 — Production & Harvest

| Luồng | Ai | Làm gì |
|---|---|---|
| Nuôi hàng ngày | Operator | **UC44** Khai bố trí trại. **UC17** Ghi nhật ký và sự kiện hộp. **UC45** Chụp bằng chứng. **UC48** Giải trình bằng chứng. **UC19** Xác nhận cảnh báo. |
| Đẩy dữ liệu trại | Farm Management System | Chỉ nối **UC17**. |
| Giải ngân | Operator | **UC18** Xin giải ngân theo mốc, qua Payment Service Provider. |
| Thu hoạch | Operator | **UC22** Khai thu hoạch, luôn gồm **UC46** in và kích hoạt tem. |
| Theo dõi | Financial Investor, Offtake Investor | Nhà đầu tư **UC21** xem dòng thời gian. Offtake **UC23** nhận sản lượng ưu tiên, luôn gồm **UC12** thanh toán. |
| Giám sát | Platform Administrator | **UC20** Theo dõi cảnh báo đã leo thang. **UC47** Thẩm định bằng chứng bị gắn cờ. |

UC44, UC45, UC46, UC47, UC48 là các use case thêm ở Register v1.2. Offtake Investor kế thừa UC21.

## SD4 — Sales & Orders

| Luồng | Ai | Làm gì |
|---|---|---|
| Xem và đặt | Customer | **UC25** Xem danh mục. **UC26** Đặt hàng, luôn gồm **UC12** thanh toán. **UC27** Đặt trước, `«extend»` của UC26. |
| Sau khi mua | Customer | **UC28** Theo dõi đơn. **UC30** Xác nhận đã nhận. **UC33** Quét tem truy xuất. **UC34** Đánh giá. **UC31** Khiếu nại, `«extend»` của UC30. |
| Bán và giao | Operator | **UC24** Đăng bán. **UC29** Giao hàng bằng cách quét tem. |
| Xử lý tranh chấp | Operator, Platform Administrator | **UC32** Giải quyết khiếu nại. |

## SD5 — Settlement & Oversight

| Luồng | Ai | Làm gì |
|---|---|---|
| Tính và công bố | Platform Administrator | **UC37** Công bố phương án quyết toán, luôn gồm **UC38** hệ thống tính quyết toán. |
| Xem và phản hồi | Financial Investor, Operator | **UC35** Xem bảng kê. **UC36** Gửi phản hồi, `«extend»` của UC35. |
| Chi tiền | Platform Administrator | **UC39** Duyệt và ra lệnh chi. **UC40** Theo dõi đối soát. Cả hai qua Payment Service Provider. |
| Giám sát | Financial Investor, Operator, Platform Administrator | **UC42** Xem bảng điều khiển. Quản trị thêm **UC41** cấu hình phí và **UC43** xuất nhật ký kiểm toán. |

Offtake Investor kế thừa UC35, UC36, UC42.
