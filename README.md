<div align="center">

<img src="docs/assets/crabshare-banner.svg" alt="CrabShare — Từ vốn góp đến nguồn gốc từng con cua" width="100%">

# CrabShare

**Nền tảng đầu tư chia sẻ doanh thu và thương mại B2B cho nuôi cua RAS — từ vốn góp đến nguồn gốc từng con cua.**

<sub>Revenue-sharing investment and B2B commerce platform for RAS crab farming.</sub>

<p>
  <a href="https://github.com/thienhoibai/crabshare/actions/workflows/ci.yml"><img src="https://github.com/thienhoibai/crabshare/actions/workflows/ci.yml/badge.svg?branch=develop" alt="CI"></a>
  <a href="https://github.com/thienhoibai/crabshare/actions/workflows/deploy-web.yml"><img src="https://github.com/thienhoibai/crabshare/actions/workflows/deploy-web.yml/badge.svg?branch=main" alt="Deploy web"></a>
  <a href="https://crabshare.vercel.app"><img src="https://img.shields.io/badge/demo-live-F58D54?style=flat-square" alt="Demo trực tiếp"></a>
</p>

<p>
  <img src="https://img.shields.io/badge/.NET-10-512BD4?style=flat-square&logo=dotnet&logoColor=white" alt=".NET 10">
  <img src="https://img.shields.io/badge/React-19-149ECA?style=flat-square&logo=react&logoColor=white" alt="React 19">
  <img src="https://img.shields.io/badge/TypeScript-5.8-3178C6?style=flat-square&logo=typescript&logoColor=white" alt="TypeScript 5.8">
  <img src="https://img.shields.io/badge/Flutter-3.47-02569B?style=flat-square&logo=flutter&logoColor=white" alt="Flutter 3.47">
  <img src="https://img.shields.io/badge/SQL_Server-2022-CC2927?style=flat-square" alt="SQL Server 2022">
</p>

[Demo trực tiếp](https://crabshare.vercel.app) ·
[CrabShare Twin](https://crabshare-twin.vercel.app/) ·
[Tài liệu](docs/README.md) ·
[Báo lỗi](https://github.com/thienhoibai/crabshare/issues)

</div>

---

## Giới thiệu

CrabShare tổ chức mọi giao dịch quanh **Lô thương mại (CommercialBatch)**, kết nối nhà cung cấp, người nuôi, nhà đầu tư và khách B2B (nhà hàng, vựa, đại lý, bếp trung tâm) trong cùng một vòng đời: duyệt chi phí, gọi vốn, ký hợp đồng, nuôi, thu hoạch, bán hàng và quyết toán.

Trong mô hình RAS (*Recirculating Aquaculture System*), nước được xử lý và tuần hoàn, mỗi con cua nuôi trong một hộp riêng. Mỗi con có mã định danh nội bộ để theo dõi, đo, phân hạng và truy xuất nguồn gốc.

| Vấn đề | Cách CrabShare giải quyết |
|---|---|
| Tranh chấp chi phí sau thu hoạch | Duyệt và khóa **Chi phí chuẩn** (gồm dự phòng hao hụt) trước khi mở gọi vốn |
| Thiếu thông tin về quá trình nuôi | Nhật ký theo lô, sự kiện từng hộp, ảnh bằng chứng, cảnh báo và hàng đợi thẩm định |
| Doanh thu do hộ nuôi tự khai | Tổng hợp doanh thu thực thu từ đơn hàng hoàn tất trong hệ thống |
| Đầu tư, bao tiêu, mua hàng rời rạc | Liên kết góp vốn, hợp đồng, tồn kho, đơn hàng, mã cua và bảng quyết toán |

<img src="docs/validation/assets/cs61-portfolio-web.png" alt="Danh mục nhà đầu tư: tổng vốn tham gia, khoản góp theo lô và trạng thái sản xuất" width="100%">

<sub>Danh mục nhà đầu tư. Số liệu trong ảnh là dữ liệu kiểm thử.</sub>

## Tính năng

- **Xác minh đối tác:** eKYC cho cá nhân, xác minh hồ sơ tổ chức, kiểm tra tài khoản ngân hàng đúng tên pháp lý.
- **Gọi vốn và hợp đồng:** góp theo số tiền hoặc %, giữ chỗ 30 phút, thanh toán VietQR, ký tuần tự song song với thanh toán.
- **Vận hành trại:** trại/dàn/hộp, nhật ký chăm sóc, sự kiện từng hộp, ảnh bằng chứng có băm, cảnh báo và leo thang.
- **Đo và phân hạng GradeAI:** cân, chụp ảnh trắng/đỏ, đề xuất size và hạng, QC duyệt. Xem [`docs/iot.md`](docs/iot.md).
- **Đặt trước B2B:** đặt theo quy cách và hạng tối thiểu, đặt cọc, chia nhiều đợt giao, kiểm nhận và khiếu nại.
- **Quyết toán minh bạch:** tiền lưu bằng số nguyên VND, phân bổ theo phần dư lớn nhất, đối soát và phát lệnh chi.
- **Truy xuất nguồn gốc:** trang công khai theo tem, không lộ dữ liệu cá nhân của khách hay nhà đầu tư.
- **Ứng dụng di động:** camera, GPS và quét QR cho thao tác tại trại.

### Chế độ Lô

| Chế độ | Mô hình |
|---|---|
| **P** — Hợp tác lô | Operator thực hiện, nhà đầu tư góp vốn và chia kết quả |
| **T** — CrabShare mua bán | CrabShare sở hữu hàng, chịu rủi ro tồn kho |
| **A** — Kết nối đại lý | Nhà cung cấp bán trực tiếp, CrabShare nhận hoa hồng |

### Vai trò

| Vai trò | Trách nhiệm |
|---|---|
| Nhà đầu tư | Xác minh, góp vốn, ký, theo dõi Lô, phản hồi quyết toán |
| Operator | Quản lý trại, hộp, lô P, chi phí; chăm sóc, đo và giao hàng |
| Khách B2B | Đặt hàng, đặt cọc, kiểm nhận, khiếu nại |
| QC Inspector | Kiểm từng con, duyệt hạng, thăm trại |
| Admin | Duyệt đối tác và Lô, giải ngân, quyết toán, đối soát, xử lý tranh chấp |
| Người thẩm định | Kết luận bằng chứng bị gắn cờ |

<details>
<summary><strong>Công thức quyết toán lô P</strong></summary>

```text
Phí nền tảng = tỷ lệ phí đã chốt × doanh thu thực thu
Revenue Pool = doanh thu thực thu − phí nền tảng − chi phí trừ
Thù lao người nuôi = tỷ lệ theo bậc tỷ lệ sống × Pool, khi Pool > 0
Khoản nhận nhà đầu tư = vốn góp + tỷ lệ vốn × (Pool − thù lao), khi Pool ≥ 0
```

Chi phí trừ dùng Chi phí chuẩn hoặc chi phí thực tế hợp lệ có chứng từ, theo cơ sở chọn trong hợp đồng. Pool âm chia lỗ theo vốn, tối đa bằng vốn góp của từng nhà đầu tư. Chi tiết: BR-188–BR-199 trong [`business-rules-v1.5.md`](docs/reference/business-rules-v1.5.md).

</details>

<details>
<summary><strong>Ảnh giao diện</strong></summary>

<table>
  <tr>
    <td><img src="docs/validation/assets/cs57-operator-detail.png" alt="Chi tiết hồ sơ Operator" width="100%"></td>
    <td><img src="docs/validation/assets/cs40-admin-alerts.png" alt="Cảnh báo cho Admin" width="100%"></td>
  </tr>
  <tr>
    <td><img src="docs/validation/assets/vi09-slot-events-desktop.png" alt="Sự kiện từng hộp nuôi" width="100%"></td>
    <td><img src="docs/validation/assets/cs38-vietqr-phone.jpg" alt="Thanh toán VietQR trên điện thoại" width="100%"></td>
  </tr>
</table>

</details>

## Kiến trúc

CrabShare là **monorepo** với một API dùng chung cho web và mobile. Backend theo hướng **modular monolith**, chia tính năng thành các lát cắt dọc trong `Features/`; CSDL được quản lý bằng script SQL và DbUp.

```mermaid
flowchart LR
    WEB["Web<br/>React · TypeScript · Vite"]
    APP["Mobile<br/>Flutter · Riverpod"]

    subgraph BACKEND["ASP.NET Core .NET 10"]
        API["REST API<br/>JWT · Controllers · Features"]
        ENGINE["Settlement Engine<br/>Phân bổ tiền và làm tròn"]
        JOBS["Background jobs<br/>Hết hạn · cảnh báo · chụp ngẫu nhiên"]
        API --> ENGINE
        API --- JOBS
    end

    DB[("SQL Server<br/>EF Core · DbUp")]
    FILES["Lưu ảnh và hợp đồng<br/>Local / Cloudinary"]
    EXT["Cổng tích hợp<br/>Thanh toán · ký số · eKYC"]
    AI["GradeAI và IoT<br/>Đo mai · cân · giám sát"]

    WEB -->|REST / JSON| API
    APP -->|REST / JSON| API
    API --> DB
    API --> FILES
    API --> EXT
    AI -.->|Ingest API| API
```

| Thành phần | Công nghệ chính | Tài liệu |
|---|---|---|
| **Backend** | .NET 10, ASP.NET Core, EF Core 10, JWT Bearer, OpenAPI + Scalar | [`backend/`](backend/README.md) |
| **Web** | React 19, TypeScript 5.8, Vite 6, Tailwind CSS 4, TanStack Query, Zustand, React Router | [`web/`](web/README.md) |
| **Mobile** | Flutter 3.47, Dart, Riverpod, go_router, Dio, secure storage | [`mobile/`](mobile/README.md) |
| **Database** | SQL Server; SQL-first, DbUp, EF scaffold | [`database/`](database/README.md) |
| **ML** | YOLO fine-tuning → ONNX, tích hợp qua `ICrabDetector` | [`ml/`](ml/README.md) |
| **Kiểm thử** | xUnit, FsCheck, Stryker.NET, Playwright, Flutter Test | [Kiểm thử](#kiểm-thử) |
| **CI/CD** | GitHub Actions, Vercel, Azure App Service + Azure SQL | [`docs/deploy.md`](docs/deploy.md) |

> [!NOTE]
> Ở môi trường phát triển, thanh toán, ký số và eKYC chạy qua adapter sandbox (`FakePaymentGateway`, `FakeSigningService`, `FakeEkycProvider`). Cấu hình VNPAY sandbox xem [`docs/deploy.md`](docs/deploy.md).

<details>
<summary><strong>Cấu trúc repository</strong></summary>

```text
crabshare/
├── backend/
│   ├── src/CrabShare.Api/                 # REST API, Features, Infrastructure
│   ├── src/CrabShare.SettlementEngine/    # Logic quyết toán thuần
│   ├── tests/                             # API, database và engine tests
│   └── tools/CrabShare.DbMigrator/        # Chạy SQL migrations
├── web/                                   # Giao diện React
├── mobile/                                # Ứng dụng Flutter
├── database/                              # Migrations và tài liệu tham chiếu
├── ml/                                    # Mô hình nhận diện cua
├── docs/                                  # Kiến trúc, quy ước, nghiệp vụ, kiểm chứng
├── deploy/                                # Container, Caddy, smoke checks
├── tools/acceptance/                      # Công cụ kiểm tra hệ thống
├── .github/workflows/                     # CI, deploy và phát hành mobile
└── docker-compose.yml                     # SQL Server cho local
```

</details>

## Bắt đầu nhanh

### Yêu cầu

| Công cụ | Phiên bản |
|---|---|
| Git | Mới nhất |
| .NET SDK | **10.x** |
| Node.js | **22.x** (dùng npm và `package-lock.json`) |
| SQL Server | **LocalDB** trên Windows, hoặc SQL Server có CSDL riêng (Docker local dùng SQL Server 2022) |
| Flutter | **3.47.7** (khớp CI) |

Các lệnh dưới dùng **PowerShell**.

```powershell
git clone https://github.com/thienhoibai/crabshare.git
Set-Location crabshare
dotnet tool restore --tool-manifest backend/dotnet-tools.json
```

### 1. CSDL và API

```powershell
dotnet run --project backend/tools/CrabShare.DbMigrator
dotnet run --project backend/src/CrabShare.Api --launch-profile http
```

Migrator tạo CSDL LocalDB `CrabShareDev` và áp dụng các script `database/migrations/V*.sql` chưa chạy. Ở Development, khi bật seed và bảng người dùng còn trống, API tạo dữ liệu demo.

| Địa chỉ | Mục đích |
|---|---|
| [localhost:5233/scalar](http://localhost:5233/scalar) | Xem và thử API (chỉ Development) |
| [localhost:5233/openapi/v1.json](http://localhost:5233/openapi/v1.json) | OpenAPI (chỉ Development) |
| [localhost:5233/api/health/live](http://localhost:5233/api/health/live) | Kiểm tra tiến trình API |
| [localhost:5233/api/health/ready](http://localhost:5233/api/health/ready) | Kiểm tra API và kết nối CSDL |

<details>
<summary><strong>Dùng SQL Server qua Docker thay LocalDB</strong></summary>

```powershell
$env:MSSQL_SA_PASSWORD = '<mat-khau-local-du-manh>'
docker compose up -d sqlserver
```

Chờ SQL Server sẵn sàng, kết nối `localhost,1433` bằng tài khoản `sa`, rồi tạo CSDL nếu chưa có:

```sql
IF DB_ID(N'CrabShareDev') IS NULL
    CREATE DATABASE [CrabShareDev];
```

Cấu hình chuỗi kết nối trong terminal chạy migrator/API:

```powershell
$env:CRABSHARE_DB = "Server=localhost,1433;Database=CrabShareDev;User Id=sa;Password=$env:MSSQL_SA_PASSWORD;TrustServerCertificate=True"
$env:ConnectionStrings__Default = $env:CRABSHARE_DB
dotnet run --project backend/tools/CrabShare.DbMigrator
dotnet run --project backend/src/CrabShare.Api --launch-profile http
```

Migrator chỉ tự tạo database với **LocalDB**; SQL Server Docker/remote cần có database trước. Cấu hình trên chỉ dùng cho local.

</details>

### 2. Web

```powershell
Set-Location web
npm ci
if (!(Test-Path .env.local)) { Copy-Item .env.example .env.local }
npm run dev
```

Mở [localhost:5173](http://localhost:5173). `VITE_API_URL` mặc định là `http://localhost:5233`; chỉ sửa khi API chạy ở địa chỉ khác.

### 3. Mobile

```powershell
Set-Location mobile
flutter pub get
flutter run -d chrome --web-port 8080
```

Trên **Android Emulator** (`10.0.2.2` là địa chỉ máy host):

```powershell
$deviceId = 'emulator-5554' # Thay bằng ID trong flutter devices
flutter run -d $deviceId --dart-define=API_URL=http://10.0.2.2:5233 --dart-define=WEB_URL=http://10.0.2.2:5173
```

Camera, vị trí, quét tem và bản APK: xem [`docs/demo-app.md`](docs/demo-app.md).

### Cấu hình

| Thành phần | Biến / khóa | Ý nghĩa |
|---|---|---|
| Migrator | `CRABSHARE_DB` | Chuỗi kết nối SQL thay mặc định LocalDB |
| API | `ConnectionStrings__Default` | Chuỗi kết nối SQL cho API |
| API | `Jwt__SigningKey` | Khóa ký JWT, tối thiểu 32 ký tự |
| API | `Payments__WebhookSecret` | Xác thực webhook thanh toán |
| API | `Cors__Origins__0` | Origin client được phép gọi API |
| API | `Storage__Provider`, `Storage__RootPath` | Chọn `Local`/`Cloudinary` và thư mục lưu tệp |
| API | `Security__DataProtectionKeyPath` | Thư mục khóa bảo vệ dữ liệu, cần lưu bền vững khi triển khai |
| API | `Seed__Enabled`, `Trace__PublicBaseUrl` | Bật seed Development và địa chỉ web truy xuất |
| Web | `VITE_API_URL` | Địa chỉ API, đọc lúc build |
| Mobile | `API_URL`, `WEB_URL` | Dart defines cho API và liên kết sang web |

Giá trị bí mật đặt ngoài Git; `.env.example` là mẫu. Cloudinary: [`docs/cloudinary.md`](docs/cloudinary.md).

## Kiểm thử

| Phạm vi | Thư mục chạy | Lệnh |
|---|---|---|
| Build backend | Gốc repo | `dotnet build backend/CrabShare.sln -c Release` |
| Backend (như CI) | Gốc repo | `dotnet test backend/CrabShare.sln -c Release --no-build --filter "Category!=Database"` |
| Database integration | Gốc repo | `dotnet test backend/CrabShare.sln --filter "Category=Database"` |
| Web: TypeScript + build | `web/` | `npm run build` |
| Web: giao diện (Playwright) | `web/` | `npm run test:kyc` |
| Mobile | `mobile/` | `flutter analyze` rồi `flutter test` |
| Smoke deploy | Gốc repo | `python -m unittest discover -s deploy -p test_smoke.py` |

Build trước khi chạy lệnh backend có `--no-build`. Database tests dùng **Windows LocalDB** nên không chạy trên CI. Script `test:kyc` chạy toàn bộ bộ Playwright dù tên vẫn là `kyc`. Workflow: [`ci.yml`](.github/workflows/ci.yml).

## Triển khai

| Thành phần | Nền tảng | Kích hoạt |
|---|---|---|
| Web | Vercel | Push `main` → production; push `develop` → preview; PR đổi `web/` → link preview |
| API + CSDL | Azure App Service + Azure SQL | Push `develop` có đổi `backend/` hoặc `database/` |
| Mobile | APK | [`release-mobile.yml`](.github/workflows/release-mobile.yml) |

Chi tiết: [`docs/deploy.md`](docs/deploy.md).

## Tài liệu

| Tài liệu | Nội dung |
|---|---|
| [Kiến trúc](docs/architecture.md) · [Công nghệ](docs/tech-stack.md) | Các khối hệ thống và lý do chọn công nghệ |
| [Bối cảnh nghiệp vụ](docs/business-context.md) · [Quy tắc nghiệp vụ](docs/reference/business-rules-v1.5.md) | Miền nghiệp vụ và BR-001–BR-234 |
| [Bản đồ tính năng](docs/feature-map.md) | Module và use case nằm ở đâu |
| [IoT và GradeAI](docs/iot.md) | Trạm cân, camera chạy dàn, dữ liệu thiết bị |
| [Backend](backend/README.md) · [Web](web/README.md) · [Mobile](mobile/README.md) · [Database](database/README.md) · [ML](ml/README.md) | Hướng dẫn từng phần |

## Đóng góp

1. Đọc [quy ước code](docs/conventions.md), [quy trình Git](docs/git-workflow.md) và [bản đồ tính năng](docs/feature-map.md).
2. Tạo nhánh từ `develop`: `feature/CS-<số>-<mô-tả>`, `fix/*` hoặc `docs/*`.
3. Commit theo [Conventional Commits](https://www.conventionalcommits.org): `<type>(<scope>): <mô tả ngắn bằng tiếng Anh>`. Chạy kiểm thử phù hợp trước khi mở PR.
4. Mở PR vào `develop` theo [mẫu PR](.github/pull_request_template.md); cần một review và CI xanh. `main` nhận các bản phát hành ổn định từ `develop`.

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

© 2026 CrabShare. Bảo lưu mọi quyền. Repository chưa phát hành theo giấy phép mã nguồn mở.

<div align="center">
<sub>Made in Việt Nam 🦀</sub><br>
<a href="#crabshare">↑ Lên đầu trang</a>
</div>
