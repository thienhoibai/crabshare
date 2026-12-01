# Ngân hàng giả lập (CrabShare.MockBank)

Một dịch vụ bên thứ ba chạy riêng, nằm ngoài CrabShare, đóng vai tổ chức trung gian thanh toán trong Business Rule (BR-053, BR-067, BR-144, BR-207, BR-208, BR-213). Không dùng chung tiến trình hay cơ sở dữ liệu với API: hai bên chỉ nói chuyện qua HTTP có chữ ký HMAC. Không có tiền thật.

| Việc ngoài đời ngân hàng làm | Ngân hàng giả làm |
|---|---|
| Mở tài khoản riêng của Lô | CrabShare gọi khi Admin duyệt Lô; ngân hàng mở và trả số tài khoản |
| Báo có khi tiền vào Lô (góp vốn, cọc, tiền hàng) | Có mã QR thì ngân hàng tự "chuyển khoản" sau vài giây rồi báo có về CrabShare |
| Thực hiện lệnh chi (giải ngân theo mốc, chi quyết toán, hoàn tiền, phí) | Nhận lệnh, tự chi sau vài giây rồi báo kết quả về CrabShare |

## Chạy trên máy

Cần ba cửa sổ lệnh, đứng ở thư mục gốc của repo.

```powershell
dotnet run --project backend/tools/CrabShare.MockBank
```

```powershell
$env:Payments__Provider = 'MockBank'; $env:Payments__MockBank__BaseUrl = 'http://localhost:5290'; dotnet run --project backend/src/CrabShare.Api --launch-profile http
```

```powershell
cd web; npm run dev
```

- Trang ngân hàng: http://localhost:5290
- API CrabShare: http://localhost:5233 · Web: http://localhost:5173
- Không đặt `Payments__Provider` thì CrabShare dùng cổng giả lập cũ nằm trong API, mọi thứ chạy như trước.
- Khoá ký dùng chung: `Bank:WebhookSecret` ở đây phải bằng `Payments:WebhookSecret` của API. Bản dev của hai bên đã đặt sẵn cùng một giá trị.

## Thử nhanh một vòng

1. Admin duyệt một Lô: Lô hiện ở mục "Tài khoản của Lô" trên trang ngân hàng, số dư 0 đ.
2. Nhà đầu tư góp vốn tới bước mã QR: mã hiện ở "Đang chờ chuyển tiền vào". Sau 5 giây ngân hàng tự chuyển, web CrabShare đổi sang đã nhận tiền, số dư tài khoản Lô tăng.
3. Admin duyệt một mốc giải ngân rồi bấm "Gửi lệnh chi": lệnh hiện ở "Lệnh chi từ CrabShare", trạng thái trên CrabShare là "Đã gửi". Sau 3 giây ngân hàng tự chi, CrabShare đổi sang "Thành công", trang nhà đầu tư đổi số đã giải ngân.
4. Nhánh lỗi: tick "Từ chối lệnh chi kế tiếp" rồi gửi một lệnh. Lệnh về "Thất bại", Admin bấm "Gửi lại", lần này thành công.
5. Chống ghi trùng: ở "Báo về CrabShare" bấm "Phát lại". CrabShare trả lời `Duplicate`, không ghi thêm giao dịch.

Muốn bấm tay từng bước thì bỏ tick hai ô tự động; dùng "Chuyển ngay", "Thực hiện", "Từ chối" trên từng dòng. Mục "Chuyển khoản tay" nhận cả nội dung mã QR dán vào.

## Hai chiều liên lạc

CrabShare gọi ngân hàng (bắt buộc header `X-Signature` = HMAC-SHA256 của thân request, hex chữ thường):

| Method | Path | Việc |
|---|---|---|
| POST | `/api/v1/accounts` | Mở tài khoản Lô `{ batchCode }`; gọi lại cùng mã Lô trả đúng tài khoản cũ |
| POST | `/api/v1/accounts/sync` | CrabShare báo các Lô đã có từ trước kèm số dư theo đối soát |
| POST | `/api/v1/payment-intents` | Đăng ký một mã thu tiền; chống trùng theo `referenceCode` |
| POST | `/api/v1/payment-intents/pay` | Chuyển khoản ngay cho một mã (nút giả lập trên web CrabShare đi qua đây) |
| POST | `/api/v1/payouts` | Gửi lệnh chi; chống trùng theo `reference`; lệnh đã bị từ chối thì gửi lại được |

Ngân hàng gọi CrabShare (cũng ký `X-Signature`, gửi lỗi thì tự gửi lại giãn dần tới 12 lần):

| Method | Path | Việc |
|---|---|---|
| POST | `/api/webhooks/payment-provider` | Báo có một giao dịch tiền vào tài khoản Lô |
| POST | `/api/webhooks/payout-result` | Báo kết quả một lệnh chi: `Succeeded` hoặc `Failed` |

Tiền luôn là số nguyên VND. Mỗi giao dịch có một mã duy nhất nên báo lặp lại không bị ghi hai lần.

## Cấu hình (mục `Bank` trong appsettings.json, hoặc biến môi trường `Bank__...`)

| Khoá | Mặc định | Ý nghĩa |
|---|---|---|
| `CrabShareBaseUrl` | dev: `http://localhost:5233` | Địa chỉ API CrabShare để báo về |
| `WebhookSecret` | dev: bằng khoá dev của API | Khoá ký dùng chung hai chiều |
| `AutoPay`, `AutoPayDelaySeconds` | bật, 5 | Tự chuyển tiền vào Lô |
| `AutoPayout`, `AutoPayoutDelaySeconds` | bật, 3 | Tự thực hiện lệnh chi; đặt 0 thì chi ngay trong lúc nhận lệnh |
| `DataFile` | `App_Data/bank.json` | File lưu sổ; khởi động lại không mất. Xoá file là xoá sổ |
| `OperatorKey` | trống | Đặt thì trang ngân hàng hỏi mã vận hành (dùng khi đưa lên mạng) |

## Lưu ý

- Bật tự chuyển thì mọi mã QR đang chờ đều được "trả" sau vài giây. Muốn diễn nhánh hết hạn giữ chỗ thì tắt ô "Tự chuyển tiền vào Lô" trước.
- Lô có từ trước khi nối ngân hàng (dữ liệu mẫu) được CrabShare báo sang kèm số dư, hiện nhãn "có từ trước".
- Chưa có bước triển khai lên Azure. Chạy trên máy là đủ để thử và ghi hình.

## Test

```powershell
dotnet test backend/tests/CrabShare.MockBank.Tests
```

```powershell
dotnet test backend/tests/CrabShare.Api.Tests --filter "FullyQualifiedName~MockBank|FullyQualifiedName~PayoutWebhook|FullyQualifiedName~PaymentProviderSelection"
```

Bộ thứ hai có kịch bản đầu cuối (`MockBankEndToEndTests`): CrabShare thật trên LocalDB nối với ngân hàng giả thật, đi từ duyệt Lô, góp vốn, tới giải ngân hai mốc, có một lần bị từ chối rồi gửi lại.
