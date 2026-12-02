# Tùy chỉnh nút đăng nhập Google trên web

Ngày khảo sát: 2026-12-02.

| Cách làm | Tùy chỉnh được gì | Ví dụ và tài liệu |
| --- | --- | --- |
| Google Identity Services (GIS) render nút | Chọn giao diện, hình dáng, cỡ, nhãn và ngôn ngữ qua `renderButton`. Truyền chiều rộng bằng pixel, tối đa 400 px. Có thể đo cột form và render lại khi cột đổi kích thước. | [Google JavaScript API](https://developers.google.com/identity/gsi/web/reference/js-reference#width), [thảo luận của dự án React OAuth](https://github.com/MomenSherif/react-oauth/issues/350), [triển khai GIS của Pinterest](https://developers.google.com/identity/casestudies/pinterest-casestudy.pdf?skip_cache=true#page=1) |
| Website render nút HTML và gọi thư viện xác thực | Kiểm soát chiều rộng, bố cục và trạng thái nút. Ví dụ Auth.js cho phép trang đăng nhập tự render nút gọi `signIn`. Firebase Authentication có `signInWithPopup` và `signInWithRedirect`. | [Auth.js, trang đăng nhập tùy chỉnh](https://github.com/nextauthjs/next-auth/blob/main/docs/pages/guides/pages/signin.mdx), [Firebase, đăng nhập Google](https://firebase.google.com/docs/auth/web/google-signin) |
| Website render nút HTML và backend thực hiện Google OpenID Connect | Nút có thể rộng hết form. Backend nhận mã xác thực tại callback và đổi mã lấy ID token trước khi tạo phiên ứng dụng. | [Google OpenID Connect, luồng máy chủ](https://developers.google.com/identity/openid-connect/openid-connect#server-flow) |

GIS không cung cấp API để nút HTML tự kích hoạt luồng đăng nhập của nút SDK. Khi dùng nút HTML với một luồng xác thực hỗ trợ, Google có sẵn trình tạo HTML và tài sản thương hiệu. Giữ đúng logo, nhãn, màu, padding và tỷ lệ theo hướng dẫn. [Hành vi của nút GIS](https://developers.google.com/identity/gsi/web/guides/offerings#sign_in_with_google_button), [hướng dẫn thương hiệu](https://developers.google.com/identity/branding-guidelines).

CrabShare hiện dùng GIS, đo độ rộng bằng `ResizeObserver` và gửi ID token tới `POST /api/auth/google`. Giữ SDK và giới hạn cột form ở 400 px phù hợp khi mục tiêu là căn hàng các điều khiển. Nếu muốn nút Google rộng 500–600 px, một hướng phù hợp là nút HTML theo thương hiệu Google đi kèm luồng OpenID Connect trên backend. [Nút Google hiện tại](../web/src/features/auth/GoogleSignInButton.tsx), [giao diện form](../web/src/features/auth/auth.css), [API đăng nhập hiện tại](../web/src/features/auth/authApi.ts).
