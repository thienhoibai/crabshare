<a id="readme-top"></a>

<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/assets/banner-dark.svg">
  <img src="docs/assets/banner-light.svg" alt="CrabShare — Fund it. Farm it. Trace it. Settle it." width="100%">
</picture>

[English](README.md) · **Tiếng Việt**

**Hệ điều hành cho nghề nuôi cua minh bạch — vốn, con cua và dòng tiền trong một luồng kiểm chứng được.**

[![CI](https://github.com/thienhoibai/crabshare/actions/workflows/ci.yml/badge.svg?branch=develop)](https://github.com/thienhoibai/crabshare/actions/workflows/ci.yml)
[![Deploy web](https://github.com/thienhoibai/crabshare/actions/workflows/deploy-web.yml/badge.svg?branch=main)](https://github.com/thienhoibai/crabshare/actions/workflows/deploy-web.yml)
[![Demo](https://img.shields.io/badge/demo-live-F58D54?style=flat-square)](https://crabshare.vercel.app)

[**Demo trực tiếp**](https://crabshare.vercel.app) ·
[**Digital twin**](https://crabshare-twin.vercel.app/) ·
[**Tài liệu**](docs/README.md) ·
[**Báo lỗi**](https://github.com/thienhoibai/crabshare/issues)

</div>

<br>

Nghề nuôi cua vận hành dựa trên niềm tin mà không ai kiểm chứng được. CrabShare làm cho từng khoản chi phí, từng con cua và từng đồng đều truy vết được. Mọi thứ xoay quanh một **Lô thương mại (CommercialBatch)** kết nối nhà cung cấp, hộ nuôi, nhà đầu tư và khách B2B (nhà hàng, vựa, bếp trung tâm). Với mô hình RAS (*Recirculating Aquaculture System*, nuôi tuần hoàn nước), mỗi con cua sống trong một hộp riêng và mang định danh riêng từ lúc nhập đến lúc giao.

<img src="docs/assets/screenshots/landing.jpg" alt="Trang chủ CrabShare" width="100%">

## Câu chuyện của một Lô

*Đi theo một Lô, từ ý tưởng đến khoản chi trả cuối cùng.*

### 1 · Lên kế hoạch
*Hộ nuôi · Admin*

Hộ nuôi đề xuất một Lô: nguồn cua, **Chi phí chuẩn** có dự phòng hao hụt, giá sàn, bậc thù lao theo tỷ lệ sống và các mốc giải ngân. Admin thẩm định rồi khóa lại. **Chi phí được chốt trước khi huy động đồng vốn đầu tiên.**

### 2 · Gọi vốn
*Nhà đầu tư*

Nhà đầu tư đã xác minh (eKYC hoặc hồ sơ tổ chức) góp theo số tiền hoặc theo phần trăm. Chỗ được giữ 30 phút trong lúc họ thanh toán VietQR và ký hợp đồng tuần tự. **Vốn chỉ được tính khi đủ cả tiền lẫn chữ ký**; phần thiếu khi hết hạn được hoàn lại.

<details>
<summary>Xem giao diện — danh mục nhà đầu tư</summary>
<br>
<img src="docs/assets/screenshots/investor-portfolio.png" alt="Danh mục nhà đầu tư" width="100%">
</details>

### 3 · Nhập cua
*Nhà cung cấp · QC*

Lô nguồn về kèm xuất xứ và ngày thu hoạch. Nhân viên kiểm phẩm được phân ngẫu nhiên, không có xung đột lợi ích, kiểm từng con; con đạt được gắn tem nội bộ và một hộp riêng. **Một con, một hộp, một định danh.**

### 4 · Lưu nuôi
*Hộ nuôi · Thiết bị*

Nhật ký chăm sóc hằng ngày, sự kiện từng hộp, ảnh bằng chứng có giờ máy chủ và mã băm, ảnh camera chạy dàn, cảm biến nước (nhiệt độ, pH, độ mặn). Bất thường sinh cảnh báo; giải ngân giữa vụ cần biên bản thăm trại của QC. **Nhà đầu tư theo dõi Lô thật, không phải một bản thuyết trình.**

<details>
<summary>Xem giao diện — không gian làm việc của hộ nuôi</summary>
<br>
<img src="docs/assets/screenshots/operator-batch.png" alt="Không gian làm việc của Lô" width="100%">
</details>

### 5 · Phân hạng
*GradeAI · QC*

Tại trạm đo, con cua được cân và chụp dưới đèn trắng và đèn đỏ. Mô hình đo mai và đề xuất size, hạng; QC quyết định cuối. Xem [`docs/iot.md`](docs/iot.md). **Máy đo, người quyết định.**

### 6 · Bán hàng
*Khách B2B*

Khách đặt trước theo quy cách và hạng tối thiểu, đặt cọc và nhận hàng theo từng đợt. Mỗi đợt được cân, kiểm nhận và xuất hóa đơn, hoặc khiếu nại. **Doanh thu là số tiền khách đã trả thật, không phải số tự khai.**

### 7 · Quyết toán
*Admin · Tất cả các bên*

Revenue Pool = doanh thu thực thu − phí nền tảng − chi phí trừ. Hộ nuôi nhận thù lao theo bậc tỷ lệ sống, nhà đầu tư chia phần còn lại theo vốn, lỗ bị chặn ở mức vốn góp của từng người. Nhà đầu tư có 7 ngày xem xét trước khi chi trả; Lô đóng khi mọi lệnh chi thành công ([BR-188–BR-199](docs/reference/business-rules-v1.5.md)). **Mọi phép chia đều tái lập được đến từng đồng.**

*Và bất cứ lúc nào, trang truy xuất công khai cho biết con cua đến từ đâu mà không lộ dữ liệu cá nhân của ai.*

```mermaid
sequenceDiagram
    autonumber
    participant O as Hộ nuôi
    participant A as Admin
    participant I as Nhà đầu tư
    participant Q as QC
    participant F as Thiết bị trại
    participant B as Khách B2B
    participant P as Nền tảng

    Note over O,A: 1 · Kế hoạch
    O->>A: Đề xuất Lô và Chi phí chuẩn
    A-->>O: Duyệt và khóa
    Note over I,P: 2 · Gọi vốn
    I->>P: Góp vốn, trả VietQR, ký
    Note over Q,P: 3 · Nhập cua
    Q->>P: Kiểm đầu vào, gắn tem từng con
    Note over F,P: 4 · Lưu nuôi
    F->>P: Nhật ký, ảnh, dữ liệu cảm biến
    P->>A: Cảnh báo
    Note over Q,P: 5 · Phân hạng
    F->>P: Cân nặng và ảnh
    Q->>P: Xác nhận hạng
    Note over B,P: 6 · Bán hàng
    B->>P: Đặt trước, cọc, kiểm nhận đợt giao
    Note over A,I: 7 · Quyết toán
    P->>I: Bảng quyết toán
    A->>P: Duyệt chi trả
    P-->>I: Chi trả
```

Lô có ba chế độ: **P** (hợp tác với nhà đầu tư, toàn bộ vòng đời ở trên), **T** (CrabShare mua bán bằng vốn của mình) và **A** (đại lý: nhà cung cấp bán trực tiếp, CrabShare nhận hoa hồng).

## Nguyên tắc

<table>
  <tr>
    <td width="33%"><strong>Chốt trước khi gọi vốn</strong><br>Chi phí chuẩn, giá sàn và mốc giải ngân được duyệt và khóa trước khi huy động bất kỳ khoản tiền nào.</td>
    <td width="33%"><strong>Chỉ tính doanh thu thật</strong><br>Quyết toán dựa trên tiền thu từ đơn hàng hoàn tất. Không bao giờ hiển thị lợi suất kỳ vọng.</td>
    <td width="33%"><strong>Truy xuất mặc định</strong><br>Mỗi con cua có tem, hộp và chuỗi bằng chứng từ lúc nhập đến bàn ăn của người mua.</td>
  </tr>
</table>

## Dùng thử

Mở [demo trực tiếp](https://crabshare.vercel.app) và đăng nhập bằng một tài khoản mẫu. Mật khẩu chung: `CrabShare@2026` (chỉ là dữ liệu demo; vui lòng không đổi mật khẩu trên demo dùng chung). Các tài khoản này cũng được tạo sẵn ở local khi bật `Seed__Enabled` trong Development.

| Vai trò | Email |
|---|---|
| Quản trị | `admin@crabshare.local` |
| Kiểm định bằng chứng | `reviewer@crabshare.local` |
| Người nuôi | `operator@crabshare.local`, `staff@crabshare.local` |
| Kiểm phẩm (QC) | `qc1@crabshare.local`, `qc2@crabshare.local` |
| Nhà đầu tư | `investor1@crabshare.local` … `investor4@crabshare.local` |
| Khách hàng B2B | `customer@crabshare.local` |

## Ảnh giao diện

<table>
  <tr>
    <td width="50%"><img src="docs/assets/screenshots/investor-portfolio.png" alt="Danh mục nhà đầu tư"><br><sub><b>Nhà đầu tư</b> · danh mục các Lô đã góp</sub></td>
    <td width="50%"><img src="docs/assets/screenshots/operator-dashboard.png" alt="Bảng điều khiển hộ nuôi"><br><sub><b>Hộ nuôi</b> · tổng quan hằng ngày, cảnh báo và giai đoạn</sub></td>
  </tr>
  <tr>
    <td width="50%"><img src="docs/assets/screenshots/admin-console.png" alt="Bảng điều khiển Admin"><br><sub><b>Admin</b> · việc chờ duyệt, cảnh báo và tổng quan tiền</sub></td>
    <td width="50%"><img src="docs/assets/screenshots/qc-grading.png" alt="QC duyệt phân hạng"><br><sub><b>QC</b> · duyệt hạng với khối lượng, chiều dài mai và chỉ số C</sub></td>
  </tr>
  <tr>
    <td width="50%"><img src="docs/assets/screenshots/customer-orders.png" alt="Đơn của khách hàng"><br><sub><b>Khách B2B</b> · đơn, tiền cọc và đợt giao</sub></td>
    <td width="50%" align="center"><img src="docs/assets/screenshots/mobile-landing.png" alt="Trang chủ trên di động" width="45%"><br><sub><b>Di động</b> · web đáp ứng</sub></td>
  </tr>
</table>

## Bên trong hệ thống

CrabShare là monorepo với một REST API dùng chung cho web và mobile. Backend là **modular monolith** chia theo lát cắt tính năng, CSDL theo hướng SQL-first với migration DbUp, và tiền được tính bởi **Settlement Engine** thuần, không phụ thuộc thư viện ngoài.

```mermaid
flowchart LR
    WEB["Web<br/>React · TypeScript"] --> API
    APP["Mobile<br/>Flutter"] --> API
    DEV["Thiết bị<br/>GradeAI và IoT"] -.->|Ingest API| API

    subgraph BACKEND["ASP.NET Core · .NET 10"]
        API["REST API<br/>JWT · Features"] --> ENGINE["Settlement Engine"]
        API --- JOBS["Background jobs"]
    end

    API --> DB[("SQL Server")]
    API --> FILES["Lưu trữ<br/>Local · Cloudinary"]
    API --> GW["Cổng thanh toán · ký số · eKYC"]
```

![.NET 10](https://img.shields.io/badge/.NET-10-512BD4?style=flat-square&logo=dotnet&logoColor=white)
![React 19](https://img.shields.io/badge/React-19-149ECA?style=flat-square&logo=react&logoColor=white)
![TypeScript 5.8](https://img.shields.io/badge/TypeScript-5.8-3178C6?style=flat-square&logo=typescript&logoColor=white)
![Vite 6](https://img.shields.io/badge/Vite-6-646CFF?style=flat-square&logo=vite&logoColor=white)
![Tailwind 4](https://img.shields.io/badge/Tailwind-4-06B6D4?style=flat-square&logo=tailwindcss&logoColor=white)
![Flutter 3.47](https://img.shields.io/badge/Flutter-3.47-02569B?style=flat-square&logo=flutter&logoColor=white)
![SQL Server 2022](https://img.shields.io/badge/SQL_Server-2022-CC2927?style=flat-square)
![Azure](https://img.shields.io/badge/Azure-App_Service-0078D4?style=flat-square)
![Vercel](https://img.shields.io/badge/Vercel-web-000000?style=flat-square&logo=vercel&logoColor=white)

> [!NOTE]
> Ở môi trường phát triển, thanh toán, ký số và eKYC chạy qua adapter sandbox (`FakePaymentGateway`, `FakeSigningService`, `FakeEkycProvider`). Cấu hình VNPAY sandbox xem [`docs/deploy.md`](docs/deploy.md).

### Kiến trúc hệ thống

<img src="docs/assets/architecture/crabshare-architecture.png" alt="Kiến trúc hệ thống CrabShare: web và mobile, API ASP.NET Core và Azure SQL trên Microsoft Azure, dịch vụ ngoài, trạm cân và giàn camera kiểm tra hộp cua" width="100%">

### CI/CD và triển khai

<img src="docs/assets/architecture/crabshare-cicd.png" alt="CI/CD và triển khai CrabShare: các workflow GitHub Actions cho CI, web, API và bản phát hành mobile" width="100%">

## Bắt đầu nhanh

**Yêu cầu:** .NET 10 SDK, Node.js 22, Flutter 3.47.7 (chỉ cho mobile) và SQL Server (LocalDB trên Windows hoặc Docker). Các lệnh dưới dùng PowerShell.

```powershell
git clone https://github.com/thienhoibai/crabshare.git; cd crabshare
dotnet tool restore --tool-manifest backend/dotnet-tools.json
dotnet run --project backend/tools/CrabShare.DbMigrator                  # tạo CSDL + migrate
dotnet run --project backend/src/CrabShare.Api --launch-profile http     # API → http://localhost:5233/scalar
```

Ở terminal thứ hai:

```powershell
cd web
npm ci
if (!(Test-Path .env.local)) { Copy-Item .env.example .env.local }
npm run dev                                                              # web → http://localhost:5173
```

Ở Development, khi bật seed và bảng người dùng còn trống, API tạo dữ liệu demo cùng các tài khoản trong mục [Dùng thử](#dùng-thử). Kiểm tra sức khỏe: `/api/health/live` và `/api/health/ready`.

<details>
<summary><strong>Mobile</strong></summary>

```powershell
cd mobile
flutter pub get
flutter run -d chrome --web-port 8080
# Android emulator (10.0.2.2 là máy host)
flutter run -d emulator-5554 --dart-define=API_URL=http://10.0.2.2:5233 --dart-define=WEB_URL=http://10.0.2.2:5173
```

Camera, GPS, quét QR và build APK: [`docs/demo-app.md`](docs/demo-app.md).

</details>

<details>
<summary><strong>Dùng SQL Server qua Docker thay LocalDB</strong></summary>

```powershell
$env:MSSQL_SA_PASSWORD = '<mat-khau-local-du-manh>'
docker compose up -d sqlserver
# tạo CSDL một lần: IF DB_ID(N'CrabShareDev') IS NULL CREATE DATABASE [CrabShareDev];
$env:CRABSHARE_DB = "Server=localhost,1433;Database=CrabShareDev;User Id=sa;Password=$env:MSSQL_SA_PASSWORD;TrustServerCertificate=True"
$env:ConnectionStrings__Default = $env:CRABSHARE_DB
dotnet run --project backend/tools/CrabShare.DbMigrator
dotnet run --project backend/src/CrabShare.Api --launch-profile http
```

Migrator chỉ tự tạo CSDL với LocalDB.

</details>

<details>
<summary><strong>Cấu hình</strong></summary>

| Thành phần | Khóa | Ý nghĩa |
|---|---|---|
| Migrator | `CRABSHARE_DB` | Chuỗi kết nối SQL (thay mặc định LocalDB) |
| API | `ConnectionStrings__Default` | Chuỗi kết nối SQL |
| API | `Jwt__SigningKey` | Khóa ký JWT, tối thiểu 32 ký tự |
| API | `Payments__WebhookSecret` | Xác thực webhook thanh toán |
| API | `Cors__Origins__0` | Origin client được phép |
| API | `Storage__Provider`, `Storage__RootPath` | `Local` hoặc `Cloudinary`, và thư mục lưu tệp |
| API | `Security__DataProtectionKeyPath` | Khóa bảo vệ dữ liệu, cần lưu bền vững |
| API | `Seed__Enabled`, `Trace__PublicBaseUrl` | Seed Development và địa chỉ trang truy xuất |
| Web | `VITE_API_URL` | Địa chỉ API, đọc lúc build |
| Mobile | `API_URL`, `WEB_URL` | Dart defines |

Giá trị bí mật đặt ngoài Git; `.env.example` là mẫu. Cloudinary: [`docs/cloudinary.md`](docs/cloudinary.md).

</details>

## Kiểm thử

```powershell
dotnet build backend/CrabShare.sln -c Release
dotnet test backend/CrabShare.sln -c Release --no-build --filter "Category!=Database"   # như CI
dotnet test backend/CrabShare.sln --filter "Category=Database"                          # Windows LocalDB, không chạy trên CI
cd web; npm run build; npm run test:kyc                                                 # build TypeScript + toàn bộ Playwright
cd mobile; flutter analyze; flutter test
```

CI ([`ci.yml`](.github/workflows/ci.yml)) chạy cho mọi pull request. Web triển khai lên Vercel (`main` → production, `develop` → preview), API lên Azure App Service; xem [`docs/deploy.md`](docs/deploy.md).

<details>
<summary><strong>Cấu trúc repository</strong></summary>

```text
crabshare/
├── backend/
│   ├── src/CrabShare.Api/                 # REST API, lát cắt tính năng, hạ tầng
│   ├── src/CrabShare.SettlementEngine/    # logic quyết toán thuần
│   ├── tests/                             # test API, database và engine
│   └── tools/CrabShare.DbMigrator/        # chạy SQL migration
├── web/                                   # ứng dụng React
├── mobile/                                # ứng dụng Flutter
├── database/                              # migration SQL và tài liệu tham chiếu
├── ml/                                    # mô hình nhận diện cua
├── deploy/                                # container, Caddy, smoke check
├── tools/acceptance/                      # công cụ kiểm tra hệ thống
├── docs/                                  # kiến trúc, quy ước, quy tắc nghiệp vụ
└── .github/workflows/                     # CI, deploy và phát hành mobile
```

</details>

## Tài liệu

- [Kiến trúc](docs/architecture.md) · [Công nghệ](docs/tech-stack.md) · [Bản đồ tính năng](docs/feature-map.md)
- [Bối cảnh nghiệp vụ](docs/business-context.md) · [Quy tắc nghiệp vụ BR-001–234](docs/reference/business-rules-v1.5.md)
- [IoT và GradeAI](docs/iot.md) · [Triển khai](docs/deploy.md)
- [Backend](backend/README.md) · [Web](web/README.md) · [Mobile](mobile/README.md) · [Database](database/README.md) · [ML](ml/README.md)

## Đóng góp

1. Đọc [quy ước code](docs/conventions.md) và [quy trình Git](docs/git-workflow.md).
2. Tạo nhánh từ `develop`: `feature/CS-<id>-<mô-tả>`, `fix/*` hoặc `docs/*`. Commit theo [Conventional Commits](https://www.conventionalcommits.org), viết bằng tiếng Anh.
3. Mở PR vào `develop` theo [mẫu PR](.github/pull_request_template.md); cần một review và CI xanh. `main` chứa các bản phát hành ổn định.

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

## Bản quyền

© 2026 CrabShare. Bảo lưu mọi quyền. Repository hiện chưa phát hành theo giấy phép mã nguồn mở.

<div align="center">
<sub>Built in Việt Nam 🦀</sub><br>
<a href="#readme-top">↑ Lên đầu trang</a>
</div>
