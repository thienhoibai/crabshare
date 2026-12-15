# DEMO-05 Đặt hàng và chống vượt số còn bán

Commit replay web 2c197ad. UI dùng dữ liệu fixture tại biên HTTP.

## Lượt UI Chromium qua Playwright

- `customer-preorder.spec.ts:76` · đặt theo số con và theo kg, chọn nơi nhận, gửi đơn, quét QR đặt cọc rồi sang trang đơn · `passed` · 3941 ms
  [Ảnh ghi cuối ca](DEMO-05-01.png)

## Kết quả API trích từ TRX

- `Br15.PreorderTests.Concurrent_preorders_never_exceed_funded_crabs` · `Passed`
- `Br15.PreorderTests.No_oversell_against_funded_crabs_offer_quantity_and_minimum` · `Passed`
- `Br15.PreorderTests.Expired_hold_cancels_order_and_releases_quantity` · `Passed`

Ảnh ghi đặt trước và cọc. API kiểm 20 đặt trước đồng thời, 8 đơn được chấp nhận với 96/100 con, cùng luồng trả tồn khi hết hạn. Chưa chạy tải đúng 50 checkout lẻ.

[TRX gốc](../api/api-tests.trx) · [Log chạy demo](clean/run.log) · [Kết quả từng ca](clean/cases.ndjson)
