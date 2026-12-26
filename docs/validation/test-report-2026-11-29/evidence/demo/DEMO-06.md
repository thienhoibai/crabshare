# DEMO-06 Quyết toán khớp pool và chặn tính lại 409

Commit replay web 2c197ad. UI dùng dữ liệu fixture tại biên HTTP.

## Lượt UI Chromium qua Playwright

- `admin-settlements.spec.ts:77` · tính quyết toán: xác nhận rồi gửi lệnh tính bảng nháp và mở bảng vừa tính · `passed` · 3941 ms
  [Ảnh ghi cuối ca](DEMO-06-01.png)

## Kết quả API trích từ TRX

- `SettlementDatabaseTests.Positive_pool_pays_remuneration_and_lines_match_to_the_dong` · `Passed`
- `SettlementDatabaseTests.Hundred_investors_settle_within_ten_seconds` · `Passed`
- `SettlementPayoutDatabaseTests.Approved_settlement_pays_tax_operator_and_investors_then_closes_the_batch` · `Passed`

API kiểm khớp pool từng đồng, ca 100 nhà đầu tư và HTTP 409 sau duyệt. Ảnh ghi thao tác tính bảng nháp.

[TRX gốc](../api/api-tests.trx) · [Log chạy demo](clean/run.log) · [Kết quả từng ca](clean/cases.ndjson)
