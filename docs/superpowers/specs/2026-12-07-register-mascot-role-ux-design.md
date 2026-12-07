# Thiết kế: Gọn thẻ Loại tài khoản & Linh vật cua nói lời giải thích ở `/dang-ky`

Ngày: 2026-12-07  
Phạm vi: Trang đăng ký tài khoản (`/dang-ky` — `RegisterPage.tsx`, `AuthLayout.tsx`, `AuthMascot.tsx`, `auth.css`), thành phần dùng chung `RadioCards` (`parts.tsx`) và bộ kiểm thử `web/tests/auth.spec.ts`.

## 1. Mục tiêu và bối cảnh

Trên trang `/dang-ky`, phần chọn **Loại tài khoản** có 3 thẻ `RadioCards` xếp 3 cột trong khung form rộng tối đa `544px` (mỗi thẻ chỉ rộng khoảng `150px`). Trước đó, đoạn `hint` dài được đặt trực tiếp bên trong từng thẻ đồng thời lặp lại nguyên văn ở `.auth-role-hint` ngay bên dưới, khiến mỗi thẻ kéo dài 6–7 dòng, làm form bị chật và đẩy tiêu đề **Đăng ký** trôi khỏi khung nhìn desktop.

Mục tiêu:
- Bỏ hoàn toàn chữ mô tả dài bên trong 3 thẻ vai trò để thẻ gọn 1–2 dòng và cả biểu mẫu nằm gọn trên màn hình desktop.
- Đưa lời giải thích vai trò sang bong bóng thoại của linh vật cua bên trái khi người dùng rê chuột (hover), di chuyển bàn phím (focus) hoặc chọn từng vai trò trên desktop (`>= 960px`).
- Viết lại lời giải thích theo ngôn ngữ đời thường, dễ hiểu với đa số người dùng (bỏ các từ viết tắt `eKYC`, `GPKD`, `HKD/DN`), đồng thời giữ đủ 100% quy tắc nghiệp vụ (`BR-003`, `BR-005`, `BR-009`, `BR-010`, `BR-014` và quyết định ngày 2026-12-06 của chủ dự án).
- Giữ nguyên trải nghiệm linh vật cua đi bộ trên trang đăng nhập (`/dang-nhap`).

## 2. Các hướng tiếp cận đã cân nhắc

1. **Hướng 1 (Đã chọn) — Callback hover/focus trên `RadioCards` truyền lên `AuthMascot` ở desktop, kèm 1 dòng chú thích gọn ở mobile (`< 960px`):**
   - Thêm prop tùy chọn `onOptionHover?: (value: T | null) => void` vào `RadioCards` (kích hoạt bằng `pointerType === 'mouse'` và `focus`/`blur`).
   - `RegisterPage` giữ trạng thái `hoveredRole`, tính `activeRole = hoveredRole ?? role` và truyền lời thoại qua `AuthLayout` xuống `AuthMascot`. Khi rời chuột, cua giữ lời giải thích của vai trò đang được chọn.
   - Trên desktop (`>= 960px`), ẩn `.auth-role-hint` dưới thẻ (không lặp chữ); dưới `960px` (thiết bị cảm ứng không có hover), ẩn bong bóng thoại của cua ở chế độ đăng ký và hiện 1 dòng `.auth-role-hint` gọn ngay dưới 3 thẻ.
   - *Lý do chọn:* Mạch lạc, hỗ trợ đầy đủ chuột + bàn phím + màn hình cảm ứng + trình đọc màn hình, không trùng lặp văn bản ở bất kỳ độ rộng nào.
2. **Hướng 2 (Loại) — Dùng CSS `:has()` thuần để đổi chữ:** Không kiểm soát tốt thứ tự đọc cho trợ năng bàn phím và làm CSS phụ thuộc chặt vào cấu trúc DOM.
3. **Hướng 3 (Loại) — Khi rời chuột thì bong bóng quay về câu chào chung:** Người dùng mất thông tin quy tắc của vai trò đang chọn ngay trước lúc bấm `Tạo tài khoản`.

## 3. Nội dung lời thoại đã duyệt

- **Khách hàng mua sỉ (`Customer`):**
  > Dành cho quán ăn, nhà hàng, vựa hải sản hoặc công ty — đăng ký xong đặt mua ngay, không cần chụp CCCD hay giấy phép kinh doanh.
- **Nhà đầu tư cá nhân (`Investor`):**
  > Dành cho cá nhân góp vốn theo lô, xác minh nhanh bằng CCCD. Tài khoản này dùng riêng, không dùng chung với tài khoản Chủ trại.
- **Chủ trại nuôi (`Operator`):**
  > Dành cho hộ kinh doanh hoặc doanh nghiệp nuôi cua — tạo xong điền thông tin trại ngay. Tài khoản này dùng riêng, không dùng để góp vốn.

Cả 3 câu có độ dài tương đương (~26–27 từ tiếng Việt) để bong bóng thoại giữ kích thước ổn định khi rê chuột qua lại giữa các thẻ.

## 4. Bố cục đáp ứng và chuyển động

- **Thẻ loại tài khoản (`.auth-roles`):**
  - `< 480px`: xếp 1 cột (`1fr`), cao tối thiểu `46px`, tránh hàng lẻ 2+1 và tránh tràn ngang ở `320px`/`390px`.
  - `>= 480px`: 3 cột đều (`repeat(3, minmax(0, 1fr))`), bỏ `hint` trong thẻ, dùng `text-wrap: balance` cho tiêu đề, hiệu ứng hover nhẹ `translateY(-2px)` (`150ms`) và nhấn `scale(0.985)` (tắt khi `prefers-reduced-motion: reduce`).
- **Bong bóng thoại con cua (chỉ áp dụng cho `.auth-aside[data-mode="register"]`):**
  - `< 960px`: ẩn bong bóng thoại, dùng `.auth-role-hint` dưới 3 thẻ.
  - `960px–1239px`: cột trái hẹp (`262px–498px`), đặt bong bóng xếp phía trên con cua (`order: -1`, `max-width: 100%`, `min-height: 82px`, đuôi trỏ xuống) và neo `.auth-mascot__halo` ở đáy để không bao giờ đè sang form bên phải.
  - `>= 1240px`: xếp lưới 2 cột trong `.auth-mascot__stage` (cua bên trái, bong bóng bên phải tối đa `315px`, đuôi trỏ sang trái hướng về con cua) để giữ bố cục hài hòa và không gây giật dọc.
  - Đổi chữ trong bong bóng dùng animation `opacity` + `translateY(4px)` trong `170ms` trên phần tử `<span key={text}>` bên trong, giữ nguyên khung bong bóng ổn định.
- **Trợ năng:** Bỏ `aria-hidden="true"` khỏi container gốc `.auth-mascot`, chỉ đặt `aria-hidden="true"` lên các lớp trang trí (`halo`, `shadow`, `figure`) và đặt `aria-live="polite"` lên bong bóng thoại ở chế độ đăng ký.

## 5. Kiểm thử và xác minh

- `npm run lint` và `npm run build` trong `web/` không lỗi.
- `npx playwright test tests/auth.spec.ts` xanh toàn bộ, gồm kịch bản mới kiểm tra hover/focus/rời chuột, không chồng lấn ở `1440x900` và `960x800`, fallback mobile `390x844`, và kiểm tra hồi quy `/dang-nhap`.
- Chụp và đối chiếu ảnh trình duyệt thực tế ở `1440x900`, `960x800`, `390x844`.
