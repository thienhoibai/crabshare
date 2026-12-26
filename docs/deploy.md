# Deploy — web trên Vercel, API + CSDL trên Azure

| Phần | Ở đâu | Tự cập nhật khi |
|---|---|---|
| Web | Vercel project `crabshare` (tài khoản của Thiện), thư mục gốc `web/` → https://crabshare.vercel.app | Workflow `deploy-web.yml`: push `main` → production; push `develop` → preview cố định https://crabshare-develop-nguyn1hien.vercel.app; PR có thay đổi `web/` → link preview trong comment |
| API | Azure App Service `crabshare-api` (Linux B1, .NET 10) → https://crabshare-api.azurewebsites.net | Push lên `develop` có thay đổi `backend/` hoặc `database/` (workflow `deploy-backend.yml`) |
| CSDL | Azure SQL `crabshare-sql` / `crabshare` (Basic) | Migration chạy trong cùng workflow, trước khi deploy API |

Tất cả nằm trong nhóm tài nguyên `crabshare-rg`, vùng **East Asia** (gói Azure for Students chỉ cho Hong Kong, Hàn, Nhật, Malaysia West, Indonesia Central). Chi phí ~18 USD/tháng trừ vào credit — xong bảo vệ thì xoá cả nhóm `crabshare-rg`.

## Tự động deploy API (`.github/workflows/deploy-backend.yml`)
1. Build + test (không gồm test CSDL).
2. Đăng nhập Azure bằng **OIDC**: danh tính `crabshare-github-deploy` chỉ tin nhánh `develop`; repo chỉ lưu 3 biến định danh `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID` (Settings → Secrets and variables → Variables), không có mật khẩu. Repo này phát token OIDC dạng định danh bất biến, nên subject khai trên Azure phải là `repo:thienhoibai@190101556/crabshare@1415157593:ref:refs/heads/develop` (dạng `repo:thienhoibai/crabshare:...` sẽ bị từ chối).
3. Chạy DbMigrator lên Azure SQL (chỉ chạy file `V*.sql` mới).
4. Deploy lên App Service, rồi chờ `/api/health/ready` báo `database: connected`.

Chạy lại tay: tab **Actions** → *Deploy backend* → **Run workflow** (nhánh `develop`).

## Tự động deploy web (`.github/workflows/deploy-web.yml`)
Vercel gói Hobby chỉ deploy commit do chủ tài khoản Vercel tạo; commit hay merge của thành viên khác bị **"Deployment was blocked"** và không thêm được thành viên. Vì vậy web không dùng Git integration của Vercel nữa (`web/vercel.json`: `git.deploymentEnabled=false`) mà deploy bằng Vercel CLI trong GitHub Actions với token của chủ project, nên **ai commit hay merge cũng deploy được**.
1. `vercel pull` lấy cấu hình project (Root Directory `web`) và biến môi trường đúng môi trường (`VITE_API_URL` vẫn khai báo trên Vercel như cũ).
2. `vercel build` rồi `vercel deploy --prebuilt` (`--prod` khi push `main`).
3. Push `develop`: gắn alias `crabshare-develop-nguyn1hien.vercel.app` (khớp mẫu CORS `crabshare-*-nguyn1hien.vercel.app`). PR: ghi link preview vào comment.

Thiết lập một lần, chỉ chủ project Vercel làm được (Settings → Secrets and variables → Actions → *Secrets*): `VERCEL_TOKEN` (tạo ở vercel.com/account/tokens, không dán vào đâu khác), `VERCEL_ORG_ID` ("Your ID" trong Account Settings với tài khoản cá nhân), `VERCEL_PROJECT_ID` (Project Settings → General). Thiếu secret thì workflow dừng ngay ở bước *Check secrets* với thông báo rõ. Chạy lại tay: tab **Actions** → *Deploy web* → **Run workflow**.

## Quy tắc
- **Không bao giờ chạy DbMigrator `--reset` vào Azure.** `--reset` xoá CSDL rồi DbUp tạo lại theo gói mặc định của Azure (General Purpose, vài trăm USD/tháng).
- Migration mới phải chạy được trên CSDL đang có dữ liệu (đã có V006 làm mẫu: thêm cột cho phép NULL → điền dữ liệu → mới đặt NOT NULL).
- API đăng nhập CSDL bằng managed identity (user `[crabshare-api]`, chỉ đọc/ghi dữ liệu); không có mật khẩu SQL nào.
- Seed dữ liệu demo chỉ chạy ở Development nên trên Azure **không tự seed**. Muốn có dữ liệu demo trên Azure thì làm theo mục "Bổ sung dữ liệu demo lên Azure" bên dưới.

## Cấu hình App Service
`ASPNETCORE_ENVIRONMENT=Production`, `ConnectionStrings__Default` (Authentication=Active Directory Managed Identity), `Jwt__SigningKey` (ngẫu nhiên, chỉ nằm trên Azure), `Storage__RootPath=/home/data/storage` (deploy lại không xoá file đã tải lên), `Cors__Origins__0..n`, `Cors__OriginPatterns__0`.
Khi xem cấu hình bằng `az webapp config appsettings list`, chỉ lấy **tên** (`--query "[].name"`), đừng in giá trị.

Web gọi API qua biến `VITE_API_URL` trên Vercel (loại Config, gắn lúc build — đổi xong phải Redeploy). CORS của API nhận:
- `Cors:Origins` — địa chỉ cố định: `https://crabshare.vercel.app`, link demo giao diện cũ.
- `Cors:OriginPatterns` — mẫu có dấu `*` (chỉ khớp chữ, số, gạch ngang): `https://crabshare-*-nguyn1hien.vercel.app` cho mọi bản Preview.

App mobile trỏ vào server: `--dart-define=API_URL=https://crabshare-api.azurewebsites.net --dart-define=WEB_URL=https://crabshare.vercel.app`.

## CS-80: deployment and recovery

The workflow runs only from `develop`. Another team member must review the PR and CI must pass before merging (`docs/git-workflow.md`). Azure OIDC deliberately does not trust feature branches.

1. The infrastructure owner confirms the current Azure SQL backup and a private backup of the complete `/home/data/keys` directory. Keep keys outside GitHub build artifacts. CS-88 creates the directory on first use; preserve it for the lifetime of encrypted records.
2. Build, test and publish before maintenance. The workflow checks configuration without printing secrets, enforces HTTPS-only/Production, disables seed and sets persistent storage/keys. Existing JWT and managed identity credentials remain in Azure. No new paid infrastructure is needed.
3. Stop the old API, apply new migrations, deploy the matching binary and start the app. CS-88 upgrades legacy payout records before serving. Coordinate this short maintenance window with the team.
4. Readiness must pass, followed by `python deploy/smoke.py --expected-revision <SHA>`: HTTPS, database, anonymous 401, web/JS asset and the deployed API commit. The report contains no tokens, photos or account numbers.
5. Run CS-92 acceptance afterwards. Vercel must build with `VITE_API_URL=https://crabshare-api.azurewebsites.net`. Changing that value requires a redeploy. Previews and production are deployed by the `Deploy web` workflow with the project owner's token, so a commit by any member deploys; the Git-integration check that blocked other authors' commits is gone. Code CI alone does not prove a Preview deployment succeeded; look at the `Deploy web` run or the preview comment on the PR.

Failure after maintenance begins does not automatically reopen an old binary. Inspect the last successful Actions step, preserve SQL and keys, deploy a compatible fixed binary and then start the app. Never reset/recreate Azure SQL or roll back to a plaintext-reading binary after V012. Only the infrastructure owner performs coordinated SQL/key backup recovery; prefer a forward fix. DbMigrator now rejects `--reset` outside LocalDB and never creates a missing remote database with an unintended service tier.

`Security__DataProtectionKeyPath=/home/data/keys` is private and separate from `/home/data/storage`. The same key ring holds the key that hashes investors' citizen ID numbers: back it up, because after losing it every investor has to verify again, and an Admin has to release each stored number before that person can do so. CS-88 accepts forwarded headers only from configured proxies/networks, framework loopback defaults, and documented App Service private ingress ranges when running on that platform (RFC 1918 ranges plus the link-local `169.254.0.0/16` sandbox network that App Service for Linux uses to reach the container). Do not enable `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` or expose Kestrel directly. Reconfigure `Security__KnownProxies__0` / `Security__KnownNetworks__0` when changing ingress. If the smoke check `anonymous-private-route-401` ever fails with HTTP 400 again, `az webapp log tail` shows a `Rejected non-HTTPS request ... from <ip>` warning with the untrusted hop address to add.

Demo data maintenance is an explicit owner action on the existing database. Do not delete/recreate the database or run Development seeding against Azure as a routine deploy step.

### Bổ sung dữ liệu demo lên Azure (người quản hạ tầng làm, không xoá gì)

Dùng khi CSDL trên Azure đã có tài khoản nhưng chưa có Lô nào, và cần bộ dữ liệu demo trong `database/README.md` để kiểm thử.

1. Đặt cấu hình `Seed__DemoTopUp=true` cho App Service rồi khởi động lại API.
2. Seeder chạy nền ngay trong API trên Azure, vì số tài khoản nhận tiền phải được mã hoá bằng khoá ở `/home/data/keys`. Không chạy seeder từ máy cá nhân vào CSDL Azure.
3. Đợi tới khi `GET /api/batches` trả về Lô, hoặc log có dòng "Đã seed dữ liệu demo". Sau đó gỡ cấu hình `Seed__DemoTopUp`.

Seeder dùng lại các tài khoản mẫu `...@crabshare.local` và hộ nuôi mẫu đang có (giữ nguyên mật khẩu và hồ sơ), tạo thêm phần còn thiếu, đổi mã hộp kiểu cũ 3 chữ số sang 4 chữ số và thêm hộp cho đủ 0001–1740. Tài khoản của người dùng khác không bị đụng tới. Toàn bộ nằm trong một giao dịch: lỗi ở đâu thì CSDL giữ nguyên như trước. Khi đã có Lô, seeder tự bỏ qua nên chạy lại không sinh trùng. Các tài khoản do seeder tạo mới dùng mật khẩu demo của nhóm.

### Thêm tài khoản mẫu cho từng vai trò

Dùng khi nhiều người cần tập demo cùng lúc trên một CSDL đã có dữ liệu demo nền (`DemoAccountsSeeder`):

1. Đặt `Seed__DemoAccounts=true` cho App Service rồi khởi động lại API. Seeder chạy nền ngay trong API, cùng lý do như trên.
2. Đợi log có dòng "Đã thêm 9 tài khoản mẫu" (hoặc "đã có đủ") rồi gỡ cấu hình `Seed__DemoAccounts`.

| Vai trò | Tài khoản |
|---|---|
| Quản trị viên | `admin2@crabshare.local`, `admin3@crabshare.local` |
| Kiểm định viên | `reviewer2@crabshare.local` |
| Nhân viên trại mẫu (trại của `operator@crabshare.local`) | `staff2@crabshare.local`, `staff3@crabshare.local` |
| Nhà đầu tư | `investor7@crabshare.local`, `investor8@crabshare.local` |
| Khách hàng | `customer2@crabshare.local`, `customer3@crabshare.local` |

Nhà đầu tư mới góp vốn được ngay: đã qua eKYC (có lượt kiểm đạt), đã xác nhận bản công bố rủi ro đang hiệu lực, có tài khoản nhận tiền đã khớp tên. Nhà đầu tư và khách hàng có sẵn địa chỉ nhận hàng có toạ độ. Không thêm nhân viên kiểm phẩm vì hệ thống bốc ngẫu nhiên người kiểm trong mọi tài khoản kiểm phẩm. Email đã có thì bỏ qua; seeder không sửa, không xoá dữ liệu đang có, trừ một việc: nhà đầu tư mẫu đã `Verified` mà chưa có mã băm số CCCD thì được gắn số giả. CSDL demo có từ trước phải chạy lại bước này thì các nhà đầu tư mẫu mới góp được vào Lô mới. Mọi tài khoản dùng mật khẩu demo của nhóm.

### Thêm trại mẫu và hiện bản đồ trại trên trang chủ

Trang chủ chỉ vẽ bản đồ trại khi máy chủ khai báo trại nào được công khai (`PublicFarmProfiles`). Chưa khai báo thì mục trại nuôi tự ẩn.

Thêm 9 trại mẫu, 5 trại ở Cà Mau và 4 trại ở miền Bắc (`DemoFarmsSeeder`), dùng khi CSDL đã có dữ liệu demo nền:

1. Đặt `Seed__DemoFarms=true` cho App Service rồi khởi động lại API. Seeder chạy nền ngay trong API, cùng lý do như trên.
2. Đợi log có dòng "Trại mẫu: thêm 9" rồi gỡ cấu hình `Seed__DemoFarms`.

| Trại (tên công khai) | Mã số thuế | Toạ độ | Lô đang nuôi | Số con | Tài khoản chủ trại |
|---|---|---|---|---|---|
| Trại cua hộp Đất Mũi | 2001240101 | 8.609, 104.756 | CS-2611-P2 | 120 | `trai-datmui@crabshare.local` |
| Trại cua hộp Đầm Dơi | 2001240102 | 8.9905, 105.1955 | CS-2611-P3 | 80 | `trai-damdoi@crabshare.local` |
| Trại cua hộp Cái Đôi Vàm | 8301240103 | 8.8572, 104.8139 | CS-2611-P4 | 60 | `trai-caidoivam@crabshare.local` |
| Trại cua hộp Gành Hào | 8301240104 | 9.03, 105.415 | CS-2611-P5 | 100 | `trai-ganhhao@crabshare.local` |
| Trại cua hộp Cái Nước | 2001240105 | 8.9407, 105.0147 | CS-2611-P6 | 60 | `trai-cainuoc@crabshare.local` |
| Trại cua hộp Quảng Yên (Quảng Ninh) | 5701240107 | 20.885, 106.825 | CS-2611-P7 | 100 | `trai-quangyen@crabshare.local` |
| Trại cua hộp Tiên Yên (Quảng Ninh) | 8301240108 | 21.23, 107.395 | CS-2611-P8 | 60 | `trai-tienyen@crabshare.local` |
| Trại cua hộp Tiên Lãng (Hải Phòng) | 0201240109 | 20.655, 106.665 | CS-2611-P9 | 80 | `trai-tienlang@crabshare.local` |
| Trại cua hộp Kim Sơn (Ninh Bình) | 2701240110 | 19.978, 106.085 | CS-2611-P10 | 60 | `trai-kimson@crabshare.local` |

Mỗi trại có hộ nuôi đã duyệt, đối tác đã xác minh, địa điểm trại có toạ độ, dàn hộp đánh số (40 hộp mỗi dàn), tài khoản nhận tiền và một lô P đang nuôi đã góp đủ vốn. Trại đã có (so theo mã số thuế) thì bỏ qua nên chạy lại không sinh trùng. Mỗi trại một giao dịch; seeder không sửa, không xoá dữ liệu đang có. Tài khoản chủ trại dùng mật khẩu demo của nhóm.

Khai báo công khai, mỗi trại một nhóm cấu hình đánh số từ 0. Trại được nhận theo `OperatorId`, hoặc theo `TaxCode` khi không ghi `OperatorId` (tiện cho trại mẫu vì mã hộ nuôi khác nhau giữa các môi trường):

```
PublicFarmProfiles__Profiles__0__TaxCode=2001234567
PublicFarmProfiles__Profiles__0__PublicName=Trại cua hộp Năm Căn
PublicFarmProfiles__Profiles__0__Commune=Năm Căn
PublicFarmProfiles__Profiles__0__Province=Cà Mau
PublicFarmProfiles__Profiles__0__Latitude=8.7601
PublicFarmProfiles__Profiles__0__Longitude=105.0503
PublicFarmProfiles__Profiles__0__PublishProduction=true
PublicFarmProfiles__Profiles__0__PublishRatings=true
PublicFarmProfiles__Profiles__0__OwnerName=Trần Văn Nuôi
PublicFarmProfiles__Profiles__0__OwnerPhotoUrl=/landing/chu-trai/nam-can.jpg
```

Danh sách đầy đủ cho trại mẫu có sẵn và 9 trại trên lấy từ `DemoFarmsSeeder.PublicProfileSettings()`. Khi các trại nằm ở những vùng cách xa nhau (ví dụ Cà Mau và Quảng Ninh), bản đồ có nút chọn vùng và mở sẵn ở vùng nhiều trại nhất; người xem kéo bản đồ hoặc bấm nút phóng to, thu nhỏ để xem nơi khác. Trại thật chỉ khai báo khi chủ trại đồng ý công khai tên và vị trí; `OwnerName`, `OwnerPhotoUrl` chỉ điền khi chủ trại đồng ý.

Mười trại mẫu công bố tên chủ trại mẫu kèm ảnh minh hoạ trong `web/public/landing/chu-trai/` (tên tệp là tên xã viết không dấu, xem `DemoFarmsSeeder.OwnerPhotoUrl`). Đây là ảnh chân dung miễn phí bản quyền lấy từ Pexels, không phải ảnh thật của chủ trại; khi ảnh nằm trong thư mục này, trang chủ tự ghi "Ảnh chủ trại là ảnh minh hoạ". Phải đưa ảnh lên web trước rồi mới đặt `OwnerPhotoUrl` trên máy chủ. Nguồn từng ảnh ghi ở `web/README.md`.

### Thu tiền qua VNPay sandbox

Tiền vào tài khoản của Lô đi qua Cổng thanh toán VNPAY khi App Service có hai cấu hình sau (người quản hạ tầng tự đặt trong Azure Portal, mục Environment variables; không ghi vào repo, không dán vào chat):

| Cấu hình | Giá trị |
|---|---|
| `Payments__VnPay__TmnCode` | Mã website VNPAY cấp khi đăng ký sandbox (https://pay.vnpaytest.vn/dev-registration) |
| `Payments__VnPay__HashSecret` | Secret Key đi kèm mã đó |

Sau đó khai IPN URL trong trang quản trị merchant sandbox của VNPAY: `https://crabshare-api.azurewebsites.net/api/webhooks/vnpay-ipn`. Gỡ hai cấu hình thì web trở về mã QR thử nghiệm. Chi tiết: `backend/src/CrabShare.Api/Features/Payments/README.md`.

### Tra cứu mã số thuế khi duyệt hồ sơ hộ nuôi

Trang duyệt hồ sơ của Admin đối chiếu tên hộ nuôi với dữ liệu Thuế. Chọn nguồn bằng cấu hình của App Service:

| Cấu hình | Giá trị |
|---|---|
| `TaxRegistry__Mode` | `None` (mặc định): chỉ có nút mở trang tra cứu của Thuế. `Simulated`: dữ liệu mô phỏng cho demo, không gọi ra ngoài. `Casso`: dữ liệu thật |
| `TaxRegistry__AppId` | App ID của tài khoản Casso, chỉ cần khi dùng `Casso` |
| `TaxRegistry__AppSecret` | App Secret đi kèm, đặt trong Azure Portal, không ghi vào repo |

Bản demo trên Azure phải đặt `TaxRegistry__Mode=Simulated`, vì chỉ máy dev bật sẵn chế độ này. Mã số thuế thử tính theo ba số cuối: `997` tên khác hồ sơ, `998` ngừng hoạt động, `999` không tìm thấy; mã khác trả đúng tên trên hồ sơ. Chế độ `Casso` chỉ gửi mã số thuế ra ngoài.

### Công cụ demo trên môi trường kiểm thử (giả lập chuyển khoản, kết thúc hạn góp ý)

Mã QR của hệ thống là mã thử nghiệm, không có ngân hàng thật báo có. Vì vậy ngoài Development, người kiểm thử không xác nhận được khoản cọc hay khoản góp vốn nếu không có công cụ demo. Hai công tắc phải bật cùng nhau:

| Nơi | Cấu hình | Tác dụng |
|---|---|---|
| API (App Service) | `Demo__Tools=true` | Mở `POST /api/dev/payments/simulate` và `POST /api/dev/settlements/{id}/end-feedback-window`. Tắt thì hai địa chỉ này trả 404 |
| Web (lúc build) | `VITE_DEMO_TOOLS=true` | Hiện nút "Giả lập đã chuyển khoản" ở bước thanh toán của khách hàng, nhà đầu tư và công cụ kết thúc hạn góp ý ở trang quyết toán. `web/vercel.json` bật sẵn cho các bản deploy demo trên Vercel |

Chỉ bật trên môi trường demo hoặc kiểm thử không có tiền thật: khi bật, người đã đăng nhập tự đánh dấu "đã thanh toán" được cho mã chuyển khoản của mình. Muốn tắt thì gỡ `Demo__Tools` trên App Service, đổi `buildCommand` trong `web/vercel.json` về `npm run build`, gỡ `VITE_DEMO_TOOLS` khỏi biến môi trường Vercel nếu có và deploy lại. Nút đăng nhập nhanh bằng tài khoản mẫu vẫn chỉ có khi chạy dev.

`web/vercel.json` đặt `buildCommand` là `VITE_DEMO_TOOLS=true npm run build`, nên cả deploy tay và workflow `deploy-web.yml` đều có công cụ demo, không phụ thuộc việc đã khai báo biến này trên dashboard Vercel hay chưa. Build ngoài Vercel vẫn cần tự đặt `VITE_DEMO_TOOLS=true` nếu muốn bật.

## Optional container on an existing server

Azure remains the actual demo environment. `backend/Dockerfile` supplies a non-root API image and an explicit `migrator` target. Replicas do not each apply schema migrations. Build from the repository root:

```bash
docker build -f backend/Dockerfile --target api -t crabshare-api:<SHA> --build-arg SOURCE_REVISION=<SHA> .
docker build -f backend/Dockerfile --target migrator -t crabshare-migrator:<SHA> .
```

`deploy/compose.yml` and `deploy/Caddyfile` target an existing server and existing SQL database. Supply private environment variables `CRABSHARE_DB`, `CRABSHARE_JWT_KEY` (random, at least 32 characters), `CRABSHARE_WEBHOOK_SECRET`, `CRABSHARE_API_HOST` and `CRABSHARE_WEB_HOST`. Never commit them. Production SQL must use TLS `Encrypt=True;TrustServerCertificate=False`, with a separate DDL migration identity and a read/write API identity.

Set `CRABSHARE_SOURCE_REVISION` to the full reviewed commit SHA before a Compose build so the version smoke check can identify that binary.

Point DNS at the server and allow 80/443 for Caddy's managed TLS. Only Caddy publishes ports; the API trusts Caddy at 10.77.0.2 on the dedicated 10.77.0.0/24 network. Change both subnet and proxy setting if they conflict with the host network. Back up `private-keys`, `uploads` and `tls-data`; never use `docker compose down -v` on demo data.

```bash
docker compose -f deploy/compose.yml build
docker compose -f deploy/compose.yml stop api
# Supply the migration identity's CRABSHARE_DB for this command.
docker compose -f deploy/compose.yml --profile tools run --rm migrate
# Restore the API identity's CRABSHARE_DB before starting the API.
docker compose -f deploy/compose.yml up -d api caddy
python deploy/smoke.py --api https://<api-host> --web https://<web-host> --expected-revision <SHA>
```

This optional template does not provision a VPS/SQL service and has not been deployed to a new server.
