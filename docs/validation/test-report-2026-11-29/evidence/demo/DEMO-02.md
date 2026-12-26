# DEMO-02 Tạo lô và duyệt mở gọi vốn

Commit replay web 2c197ad. UI dùng dữ liệu fixture tại biên HTTP.

## Lượt UI Chromium qua Playwright

- `batch-review.spec.ts:175` · duyệt Lô P: gửi giờ mở và hạn gọi vốn, xong thì Lô sang gọi vốn và chi phí bị khoá · `passed` · 2816 ms
  [Ảnh ghi cuối ca](DEMO-02-01.png)
- `batches.spec.ts:142` · gửi Lô nháp cho Admin duyệt sau khi đủ bốn điều kiện · `passed` · 3255 ms
  [Ảnh ghi cuối ca](DEMO-02-02.png)

## Kết quả API trích từ TRX

- `Br15.BatchLifecycleTests.Revision_creates_new_cost_version_and_approval_locks_terms_and_fee_rate` · `Passed`

Xác minh gửi duyệt, chuyển Đang gọi vốn và khóa chi phí. Tài khoản chuyên dùng chưa được đối chiếu trong cùng ca.

[TRX gốc](../api/api-tests.trx) · [Log chạy demo](clean/run.log) · [Kết quả từng ca](clean/cases.ndjson)
