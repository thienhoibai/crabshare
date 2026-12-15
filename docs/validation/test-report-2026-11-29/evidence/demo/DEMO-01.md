# DEMO-01 Đăng ký, eKYC và chặn truy cập 403

Commit replay web 2c197ad. UI dùng dữ liệu fixture tại biên HTTP.

## Lượt UI Chromium qua Playwright

- `auth.spec.ts:47` · đăng ký báo lỗi tại ô nhập, hiện mật khẩu và gửi đúng loại tài khoản · `passed` · 3974 ms
  [Ảnh ghi cuối ca](DEMO-01-01.png)
- `kyc.spec.ts:50` · cần đủ ba ảnh và ô đồng ý; gửi dạng multipart; xác minh xong thì tổng quan hết nhắc · `passed` · 3031 ms
  [Ảnh ghi cuối ca](DEMO-01-02.png)

## Kết quả API trích từ TRX

- `AuthControllerTests.Google_login_chua_cau_hinh_client_id_tra_ve_503` · `Passed`
- `AuthControllerTests.Me_khi_chua_dang_nhap_tra_ve_401` · `Passed`
- `AuthControllerTests.Dang_ky_sai_du_lieu_tra_ve_400_kem_loi_tung_truong` · `Passed`
- `AuthControllerTests.Refresh_khi_chua_dang_nhap_tra_ve_401` · `Passed`
- `KycDatabaseTests.Failed_verification_can_be_retried_and_latest_ekyc_ignores_bank_checks` · `Passed`
- `KycDatabaseTests.Concurrent_submissions_for_one_investor_record_only_one_success` · `Passed`
- `KycDatabaseTests.Passing_provider_result_requires_a_matching_name(cardName: "Someone Else")` · `Passed`
- `KycDatabaseTests.Passing_provider_result_requires_a_matching_name(cardName: null)` · `Passed`
- `SecurityRoleTests.Wrong_role_is_rejected_before_database_access(path: "/api/boxes", role: "Investor")` · `Passed`

Ảnh ghi màn hình đăng ký và eKYC. Các ca phân quyền kiểm tra HTTP 403 trong API.

[TRX gốc](../api/api-tests.trx) · [Log chạy demo](clean/run.log) · [Kết quả từng ca](clean/cases.ndjson)
