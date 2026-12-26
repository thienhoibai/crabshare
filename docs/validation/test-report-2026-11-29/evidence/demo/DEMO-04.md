# DEMO-04 Bao tiêu, bên liên quan và cửa sổ bán

Commit replay web 2c197ad. UI dùng dữ liệu fixture tại biên HTTP.

## Lượt UI Chromium qua Playwright

- `batch-review.spec.ts:122` · Lô P chờ duyệt: tóm tắt, điều khoản, chào giá, chi phí và mốc giải ngân dự tính · `passed` · 2908 ms
  [Ảnh ghi cuối ca](DEMO-04-01.png)

## Kết quả API trích từ TRX

- `Br15.PreorderTests.Farmer_related_party_and_out_of_radius_customers_are_rejected` · `Passed`
- `Br15.DeliveryTests.Final_order_waits_for_the_sale_window_respects_the_floor_and_a_declined_one_opens_surplus_sale` · `Passed`
- `Br15.PreorderTests.No_oversell_against_funded_crabs_offer_quantity_and_minimum` · `Passed`

Ảnh ghi trang xét duyệt lô với các tab Điều khoản và Chào giá. API BR15 kiểm bên liên quan với mã preorder.related_party và cửa sổ bán. Chưa có bằng chứng đúng mã offtake.related_party, cọc OfftakeDeposit hoặc 48 giờ theo CS-83.

[TRX gốc](../api/api-tests.trx) · [Log chạy demo](clean/run.log) · [Kết quả từng ca](clean/cases.ndjson)
