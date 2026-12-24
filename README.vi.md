<a id="readme-top"></a>

<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/assets/banner-dark.svg">
  <img src="docs/assets/banner-light.svg" alt="CrabShare: Fund it. Farm it. Trace it. Settle it." width="100%">
</picture>

[English](README.md) · **Tiếng Việt**

<h3>Góp vốn nuôi cua, thấy từng hộp, chia doanh thu thật.</h3>

<p>
  <a href="https://crabshare.vercel.app"><img src="https://img.shields.io/badge/demo-live-F58D54?style=flat-square" alt="Demo"></a>
  <a href="https://github.com/thienhoibai/crabshare/actions/workflows/ci.yml"><img src="https://github.com/thienhoibai/crabshare/actions/workflows/ci.yml/badge.svg?branch=develop" alt="CI"></a>
  <a href="https://github.com/thienhoibai/crabshare/actions/workflows/deploy-web.yml"><img src="https://github.com/thienhoibai/crabshare/actions/workflows/deploy-web.yml/badge.svg?branch=main" alt="Deploy web"></a>
</p>

[**Dùng thử**](https://crabshare.vercel.app) · [**Mô hình 3D**](https://crabshare-twin.vercel.app/) · [**Tài liệu**](docs/README.md)

</div>

<a href="https://crabshare.vercel.app"><img src="docs/assets/screenshots/landing.jpg" alt="Trang chủ CrabShare" width="100%"></a>

CrabShare kết nối người nuôi cua, nhà đầu tư và khách mua sỉ quanh từng lô cua. Mỗi con cua ở một hộp có đánh số, mọi chi phí và hình ảnh đều được ghi lại, và lợi nhuận chỉ chia từ số tiền khách đã trả thật.

## Chức năng chính

<table>
  <tr>
    <td width="33%" valign="top"><strong>Góp vốn theo lô</strong><br>Chi phí chốt trước, nhà đầu tư trả tiền và ký trên web.</td>
    <td width="33%" valign="top"><strong>Nuôi theo từng hộp</strong><br>Một con một hộp, có nhật ký hằng ngày và ảnh bằng chứng.</td>
    <td width="33%" valign="top"><strong>Phân hạng bằng AI</strong><br>Trạm cân và đo, nhân viên kiểm phẩm quyết định.</td>
  </tr>
  <tr>
    <td width="33%" valign="top"><strong>Truy xuất từng con</strong><br>Trang công khai cho biết con cua đến từ đâu.</td>
    <td width="33%" valign="top"><strong>Bán cho doanh nghiệp</strong><br>Khách đặt trước, trả cọc và nhận hàng theo đợt.</td>
    <td width="33%" valign="top"><strong>Quyết toán đến từng đồng</strong><br>Chỉ chia tiền đã thu, lỗ không vượt quá vốn góp.</td>
  </tr>
</table>

## Ai sử dụng

<table>
  <tr>
    <td width="50%" valign="top"><img src="docs/assets/screenshots/investor-portfolio.png" alt="Danh mục của nhà đầu tư"><br><strong>Nhà đầu tư</strong><br>Chọn lô, góp vốn và theo dõi đến lúc nhận tiền.</td>
    <td width="50%" valign="top"><img src="docs/assets/screenshots/operator-dashboard.png" alt="Bảng điều khiển của người nuôi"><br><strong>Người nuôi</strong><br>Quản lý hộp cua, nhật ký hằng ngày và cảnh báo.</td>
  </tr>
  <tr>
    <td width="50%" valign="top"><img src="docs/assets/screenshots/qc-grading.png" alt="Màn hình duyệt phân hạng"><br><strong>Kiểm phẩm (QC)</strong><br>Kiểm cua khi nhập và xác nhận hạng từng con.</td>
    <td width="50%" valign="top"><img src="docs/assets/screenshots/customer-orders.png" alt="Đơn của khách hàng"><br><strong>Khách mua sỉ</strong><br>Đặt cua, trả cọc và kiểm nhận từng đợt giao.</td>
  </tr>
  <tr>
    <td width="50%" valign="top"><img src="docs/assets/screenshots/admin-console.png" alt="Bảng điều khiển quản trị"><br><strong>Quản trị</strong><br>Duyệt lô, đối tác và các khoản chi trả.</td>
    <td width="50%" valign="top"><div align="center"><img src="docs/assets/screenshots/mobile-landing.png" alt="CrabShare trên điện thoại" width="29%"></div><strong>Trên điện thoại</strong><br>Web chạy tốt trên mọi điện thoại, có thêm ứng dụng Android.</td>
  </tr>
</table>

<details>
<summary><strong>Tài khoản dùng thử</strong></summary>
<br>

Mật khẩu chung: `CrabShare@2026`. Đây là dữ liệu demo dùng chung, vui lòng không đổi mật khẩu.

| Vai trò | Email |
|---|---|
| Nhà đầu tư | `investor1@crabshare.local` |
| Người nuôi | `operator@crabshare.local` |
| Kiểm phẩm (QC) | `qc1@crabshare.local` |
| Khách mua sỉ | `customer@crabshare.local` |
| Quản trị | `admin@crabshare.local` |

</details>

## Thiết bị tại trại

<table>
  <tr>
    <td width="50%" valign="top"><img src="docs/assets/devices/weighing-station.jpg" alt="Mô hình 3D trạm cân cua GradeAI"><br><strong>Trạm cân cua GradeAI</strong><br>Cân và chụp từng con, rồi đề xuất size và hạng.</td>
    <td width="50%" valign="top"><img src="docs/assets/devices/rail-camera.jpg" alt="Mô hình 3D giàn camera đang quét các hộp cua"><br><strong>Giàn camera kiểm tra cua</strong><br>Camera chạy dọc giàn, chụp từng hộp theo lịch hoặc theo lệnh từ web.</td>
  </tr>
</table>

Hai hình trên là mô hình 3D. Xoay và chạy thử tại [web mô hình 3D](https://crabshare-twin.vercel.app/).

## Công nghệ

<p align="center">
  <img src="https://img.shields.io/badge/.NET-10-512BD4?style=flat-square&logo=dotnet&logoColor=white" alt=".NET 10">
  <img src="https://img.shields.io/badge/React-19-149ECA?style=flat-square&logo=react&logoColor=white" alt="React 19">
  <img src="https://img.shields.io/badge/TypeScript-5.8-3178C6?style=flat-square&logo=typescript&logoColor=white" alt="TypeScript 5.8">
  <img src="https://img.shields.io/badge/Vite-6-646CFF?style=flat-square&logo=vite&logoColor=white" alt="Vite 6">
  <img src="https://img.shields.io/badge/Tailwind-4-06B6D4?style=flat-square&logo=tailwindcss&logoColor=white" alt="Tailwind 4">
  <img src="https://img.shields.io/badge/Flutter-3.47-02569B?style=flat-square&logo=flutter&logoColor=white" alt="Flutter 3.47">
  <img src="https://img.shields.io/badge/Azure_SQL-database-CC2927?style=flat-square" alt="Azure SQL">
  <img src="https://img.shields.io/badge/Vercel-web-000000?style=flat-square&logo=vercel&logoColor=white" alt="Vercel">
  <img src="https://img.shields.io/badge/Raspberry_Pi-3B%2B-C51A4A?style=flat-square&logo=raspberrypi&logoColor=white" alt="Raspberry Pi">
</p>

### Kiến trúc hệ thống

<img src="docs/assets/architecture/crabshare-architecture.png" alt="Kiến trúc hệ thống CrabShare: web và mobile, API ASP.NET Core và Azure SQL trên Microsoft Azure, dịch vụ ngoài, trạm cân và giàn camera" width="100%">

<sub>Bản demo dùng VNPay sandbox. eKYC, ký số và tra cứu thuế đang mô phỏng.</sub>

### CI/CD và triển khai

<img src="docs/assets/architecture/crabshare-cicd.png" alt="CI/CD và triển khai CrabShare: các workflow GitHub Actions cho CI, web, API và bản phát hành mobile" width="100%">

## Đội ngũ

<table align="center">
  <tr>
    <td align="center" width="25%">
      <a href="https://github.com/thienhoibai"><img src="https://github.com/thienhoibai.png?size=160" width="80" height="80" alt="Nguyễn Đạo Thiện"><br><strong>Nguyễn Đạo Thiện</strong></a><br>
      <sub>Funding · Payments · Settlement</sub>
    </td>
    <td align="center" width="25%">
      <a href="https://github.com/zienk"><img src="https://github.com/zienk.png?size=160" width="80" height="80" alt="Nguyễn Ngọc Viên"><br><strong>Nguyễn Ngọc Viên</strong></a><br>
      <sub>Farm ops · Production · Traceability</sub>
    </td>
    <td align="center" width="25%">
      <a href="https://github.com/hieunhann"><img src="https://github.com/hieunhann.png?size=160" width="80" height="80" alt="Tạ Hiểu Nhân"><br><strong>Tạ Hiểu Nhân</strong></a><br>
      <sub>Commerce · Orders · QA</sub>
    </td>
    <td align="center" width="25%">
      <a href="https://github.com/rakkiu"><img src="https://github.com/rakkiu.png?size=160" width="80" height="80" alt="Võ Tuấn Khôi"><br><strong>Võ Tuấn Khôi</strong></a><br>
      <sub>Identity · Evidence · Mobile · DevOps</sub>
    </td>
  </tr>
</table>

<div align="center">

**Chạy và xem code:** [Backend](backend/README.md) · [Web](web/README.md) · [Mobile](mobile/README.md) · [Database](database/README.md) · [Mô hình AI](ml/README.md) · [Tất cả tài liệu](docs/README.md)

<sub>© 2026 CrabShare. Bảo lưu mọi quyền, chưa phát hành theo giấy phép mã nguồn mở. Built in Việt Nam 🦀</sub><br>
<a href="#readme-top">Lên đầu trang</a>

</div>
