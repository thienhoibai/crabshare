# DEMO-03 Góp vốn và webhook gửi lặp

Commit replay web 2c197ad. UI dùng dữ liệu fixture tại biên HTTP.

## Lượt UI Chromium qua Playwright

- `investor-contribute.spec.ts:137` · góp vốn trọn luồng: xác nhận rủi ro, giữ chỗ, chuyển khoản VietQR, lập hợp đồng và ký sau người nuôi · `passed` · 9661 ms
  [Ảnh ghi cuối ca](DEMO-03-01.png)

## Kết quả API trích từ TRX

- `PaymentWebhookDatabaseTests.Tien_ve_dung_so_thi_khoan_thu_Paid_va_khoan_gop_Confirmed` · `Passed`
- `FundingCloseDatabaseTests.Expired_reservation_and_its_pending_qr_become_expired` · `Passed`
- `PaymentWebhookDatabaseTests.Tien_den_sau_han_thi_LatePayment_va_lap_lenh_hoan` · `Passed`
- `PaymentWebhookDatabaseTests.Gui_lai_cung_webhook_hai_lan_chi_ghi_mot_giao_dich` · `Passed`
- `PaymentWebhookDatabaseTests.Hai_webhook_cung_ma_chay_song_song_van_chi_mot_giao_dich` · `Passed`

UI chạy xác nhận rủi ro, VietQR giả lập và hợp đồng. API kiểm tiền đến muộn, gửi lặp và hai webhook đồng thời.

[TRX gốc](../api/api-tests.trx) · [Log chạy demo](clean/run.log) · [Kết quả từng ca](clean/cases.ndjson)
