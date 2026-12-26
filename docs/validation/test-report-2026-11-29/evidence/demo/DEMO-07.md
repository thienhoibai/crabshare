# DEMO-07 Dashboard và phát hiện đứt chuỗi kiểm toán

Commit replay web 2c197ad. UI dùng dữ liệu fixture tại biên HTTP.

## Lượt UI Chromium qua Playwright

- `audit-log.spec.ts:75` · chuỗi băm gãy thì báo đúng dòng; xuất CSV gửi kèm bộ lọc và mốc đang xem · `passed` · 2356 ms
  [Ảnh ghi cuối ca](DEMO-07-01.png)
- `dashboard.spec.ts:175` · số liệu theo kỳ: đổi kỳ thì hỏi lại máy chủ, xem bảng và tải CSV có đăng nhập · `passed` · 2395 ms
  [Ảnh ghi cuối ca](DEMO-07-02.png)

## Kết quả API trích từ TRX

- `DashboardDatabaseTests.Revoked_database_admin_and_owner_roles_are_denied_even_with_old_claims` · `Passed`
- `DashboardDatabaseTests.Admin_totals_match_database_sources_and_vietnam_boundaries_without_writing_audit` · `Passed`
- `DashboardDatabaseTests.Csv_reports_use_exact_same_totals_and_are_excel_utf8_no_store` · `Passed`
- `DashboardDatabaseTests.Farm_dashboard_is_scoped_and_rejects_foreign_codes_and_forged_membership` · `Passed`
- `AuditLogQueryDatabaseTests.Manual_tampering_is_reported_at_exact_id_even_outside_filter_and_in_csv` · `Passed`
- `AuditChainVerifierTests.Sua_noi_dung_mot_dong_thi_bao_gay_dung_dong_do` · `Passed`

Ảnh ghi dashboard đổi kỳ và cảnh báo chuỗi băm gãy. API xác định đúng dòng bị thay đổi trong cơ sở dữ liệu thử.

[TRX gốc](../api/api-tests.trx) · [Log chạy demo](clean/run.log) · [Kết quả từng ca](clean/cases.ndjson)
