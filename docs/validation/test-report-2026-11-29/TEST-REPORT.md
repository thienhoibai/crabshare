# Báo cáo kiểm thử CrabShare ngày 29 tháng 11 năm 2026

Bộ API đạt **737/741** và có **4 lỗi** cùng nhóm chuẩn bị dữ liệu demo. Settlement Engine đạt **37/37**. Bộ Playwright có **522 đạt, 7 lỗi, 0 qua sau retry và 2 bỏ qua**.

**Môi trường.** xUnit/.NET 10 với SQL Server LocalDB trong lượt gốc. Playwright chạy Chromium trên Vite local, các ca UI chủ yếu dùng fixture mô phỏng phản hồi HTTP. Phạm vi xác minh là API/DB local và hành vi trình duyệt. Chưa chạy một lượt xuyên suốt dùng chung Web, API, DB và thiết bị hoặc ứng dụng Flutter thật.

**Phiên bản.** Reflog của `D:/crabshare` ghi nhận đổi từ `feat/operator-boxes-status-light` lúc 14:02 sang `feat/payment-email-notifications`, rồi có thêm các lần đổi nhánh và fast-forward tới `2c197ad` lúc 14:06 (UTC+7). Thay đổi checkout xảy ra trong cửa sổ lượt gốc, nên bảng API và Web dưới đây phản ánh artifact gốc và không dùng để xác nhận một commit duy nhất. Ảnh demo được chạy riêng từ snapshot `2c197ad`.

## System test Web Playwright

| Phân hệ | Đạt | Lỗi | Qua sau retry | Bỏ qua | Tổng |
| --- | --- | --- | --- | --- | --- |
| Auth và KYC | 44 | 1 | 0 | 0 | 45 |
| Hộ nuôi và sản xuất | 163 | 3 | 0 | 0 | 166 |
| Đầu tư và quyết toán | 87 | 1 | 0 | 0 | 88 |
| Khách hàng và đơn hàng | 43 | 1 | 0 | 0 | 44 |
| Quản trị và giám sát | 83 | 0 | 0 | 0 | 83 |
| Dùng chung và hạ tầng | 102 | 1 | 0 | 2 | 105 |

[JSON kết quả](evidence/web/playwright-results.json) · [Báo cáo HTML](evidence/web/playwright-report/index.html) · [Log Playwright](evidence/web/playwright.log)

### Các ca Web lỗi

| Spec | Tên ca | Lỗi lượt gốc |
| --- | --- | --- |
| `investor-portfolio-detail.spec.ts:246` | mục Quyết toán của Lô đang nuôi: điều kiện nào còn thiếu, bảng chưa công bố | Error: expect(locator).toBeVisible() failed · Locator: locator('section').filter({ has: getByRole('heading', { name: /^Điều kiện quyết toán(\s*Giải thích: .+)?$/ }) }).getByText('Còn 2 điều kiện') · Expected: visible |
| `kyc.spec.ts:157` | phiên hết hạn rồi người khác đăng nhập trên cùng tab thì thấy trạng thái xác minh của chính họ | Error: browserContext.close: ENOENT: no such file or directory, open 'D:\crabshare\web\test-results\.playwright-artifacts-1\traces\66a8813a1d068b36b9cd-6412c432909076fa47c1-recording48.trace' |
| `no-return-promises.spec.ts:66` | /nha-dau-tu/danh-muc/P-2610-04?tab=quyet-toan không có ROI, lợi suất, lợi nhuận kỳ vọng hay số quy tắc | Error: expect(locator).toBeVisible() failed · Locator: getByText('Còn 2 điều kiện').visible() · Expected: visible |
| `operator-care-log.spec.ts:65` | không có số đo cảm biến thì phải nhập đủ bốn số; ghi chú được cắt khoảng trắng | Test timeout of 30000ms exceeded. |
| `production-logs.spec.ts:41` | ghi đủ bốn số một lần trong lúc chờ máy chủ, xong thì dòng của Lô và các bản đã ghi tự cập nhật | Test timeout of 30000ms exceeded. |
| `production-logs.spec.ts:90` | Lô đã có nhật ký hôm nay: máy chủ báo trùng, hộp thoại giữ nguyên mọi số đã nhập | Test timeout of 30000ms exceeded. |
| `public-batches.spec.ts:172` | không mời đặt trước khi lô đã hết cua | Error: expect(locator).toContainText(expected) failed · Locator: getByRole('complementary') · Expected substring: "Lô đã hết số lượng có thể đặt trước" |

### Lượt kiểm tra tập trung trên snapshot 2c197ad

| Spec | Tên ca | Kết quả |
| --- | --- | --- |
| `production-logs.spec.ts:41` | ghi đủ bốn số một lần trong lúc chờ máy chủ, xong thì dòng của Lô và các bản đã ghi tự cập nhật | passed |
| `public-batches.spec.ts:176` | không mời đặt trước khi lô đã hết cua khi đủ vốn | passed |

[Log replay tập trung](evidence/demo/clean/run.log) · [Kết quả từng ca](evidence/demo/clean/cases.ndjson)

## API test và Settlement Engine

| Phân hệ | Đạt | Lỗi | Khác | Tổng |
| --- | --- | --- | --- | --- |
| Auth và KYC | 146 | 0 | 0 | 146 |
| Hộ nuôi và sản xuất | 327 | 0 | 0 | 327 |
| Đầu tư và quyết toán | 77 | 0 | 0 | 77 |
| Khách hàng và đơn hàng | 16 | 0 | 0 | 16 |
| Quản trị và giám sát | 101 | 0 | 0 | 101 |
| Dùng chung và hạ tầng | 70 | 4 | 0 | 74 |

Settlement Engine có **37 đạt, 0 lỗi**.

[API TRX](evidence/api/api-tests.trx) · [Log API](evidence/api/api-tests-run.log) · [Settlement Engine TRX](evidence/api/settlement-engine.trx) · [Log Settlement Engine](evidence/api/settlement-engine.log)

### Bốn ca API lỗi

| Ca `DemoTopUpDatabaseTests` | Lỗi ghi trong TRX |
| --- | --- |
| `All_demo_batches_arrive_next_to_the_existing_accounts` | Timeout truy vấn LocalDB tại `DemoTopUpFixture.InitializeAsync:96` |
| `Running_the_top_up_again_adds_nothing` | Timeout truy vấn LocalDB tại `DemoTopUpFixture.InitializeAsync:96` |
| `Existing_sample_accounts_keep_their_password_and_gain_what_the_demo_needs` | Timeout truy vấn LocalDB tại `DemoTopUpFixture.InitializeAsync:96` |
| `Old_three_digit_box_codes_become_four_digits_and_the_range_is_complete` | Timeout truy vấn LocalDB tại `DemoTopUpFixture.InitializeAsync:96` |

Bốn ca dùng chung fixture. Timeout xảy ra khi fixture gọi `db.Batches.AnyAsync()` để đợi dữ liệu seed, trước các assertion nghiệp vụ. Lượt chạy riêng trong sandbox dừng sớm hơn ở bước mở LocalDB, với lỗi không tạo được instance tự động. Lượt này xác nhận hạn chế môi trường chạy lại, còn nguyên nhân timeout của lượt gốc chưa được cô lập.

[TRX chạy lại](evidence/api/demo-topup-rerun.trx) · [Log chạy lại](evidence/api/demo-topup-rerun.log)

## Use case test và CS-83

Đã đối chiếu đủ 30 ca CS-83. Có **19 đạt theo bằng chứng hiện có, 10 mới kiểm chứng một phần và 1 chưa kiểm chứng**. Một hàng có thể kết hợp chứng cứ API với kiểm tra giao diện độc lập. Sơ đồ hiện hành có 46 use case trong dải UC01–UC48, với UC13 và UC15 vắng mặt.

[Sơ đồ use case](../../trinh-bay-use-case.md) · [Kế hoạch CS-83](../CS-83-test-plan.md) · [Mẫu CS-91](../CS-91-test-report.md)

### Ma trận UC01–UC48

| Use case | Hành vi | CS-83 | Mức đối chiếu | Test thực chạy hoặc phần còn thiếu |
| --- | --- | --- | --- | --- |
| UC01 | Đăng ký tài khoản | TC-01 | Đạt | auth.spec.ts |
| UC02 | Xác minh danh tính | TC-02 | Đạt | KycDatabaseTests · kyc.spec.ts |
| UC03 | Khai tài khoản nhận tiền | TC-02 | Đạt | PaymentProfileDatabaseTests · payment-profiles.spec.ts |
| UC04 | Nộp hồ sơ hộ nuôi | TC-03 | Đạt | OperatorsControllerTests · operator-onboarding.spec.ts |
| UC05 | Quản trị duyệt hồ sơ hộ nuôi | TC-03 | Đạt | OperatorReviewTests |
| UC06 | Duyệt ngoại lệ eKYC | — | Chưa có ca trực tiếp | AdminAccountDatabaseTests · admin-accounts.spec.ts |
| UC07 | Tạo lô và định mức chi phí | TC-05 | Đạt | Br15.BatchLifecycleTests · batches.spec.ts |
| UC08 | Quản trị duyệt lô | TC-06 | Một phần | Br15.BatchLifecycleTests · batch-review.spec.ts |
| UC09 | Xem các lô đang gọi vốn | TC-06, TC-07 | Một phần | Br15.BatchLifecycleTests.Explore_lists_open_batches_and_filters_by_delivery_radius · investor-funding.spec.ts |
| UC10 | Cam kết vốn | TC-07, TC-10, TE-01, TE-03 | Đạt | FundingDatabaseTests · FundingCloseDatabaseTests · investor-contribute.spec.ts |
| UC11 | Xác nhận rủi ro | TC-07 | Đạt | FundingDatabaseTests · investor-contribute.spec.ts |
| UC12 | Thanh toán | TC-07, TC-08, TC-15, TE-02 | Một phần | PaymentWebhookDatabaseTests · Br15.PreorderTests · Br15.DeliveryTests |
| UC13 | Vắng trong sơ đồ | — | — | — |
| UC14 | Ký hợp đồng | TC-09 | Đạt | ContractDatabaseTests · investor-contribute.spec.ts |
| UC15 | Vắng trong sơ đồ | — | — | — |
| UC16 | Theo dõi danh mục | TC-19 | Đạt | PortfolioDatabaseTests · investor-portfolio.spec.ts |
| UC17 | Ghi nhật ký, sự kiện hộp | TC-11 | Một phần | ProductionLogTests · operator-care-log.spec.ts |
| UC18 | Xin giải ngân theo mốc | — | Chưa có ca trực tiếp | DisbursementDatabaseTests · admin-tranches.spec.ts |
| UC19 | Xác nhận cảnh báo | TC-12 | Đạt | AlertDatabaseTests · alerts.spec.ts |
| UC20 | Theo dõi cảnh báo leo thang | TC-12 | Đạt | AlertDatabaseTests.Job_escalates_only_overdue_open_alerts_and_is_idempotent · alerts.spec.ts |
| UC21 | Xem dòng thời gian | TC-11, TC-12 | Một phần | ProductionLogTests · timeline.spec.ts |
| UC22 | Khai thu hoạch | TC-13 | Một phần | Br15.GradingTests · gradeai-grading.spec.ts |
| UC23 | Nhận sản lượng ưu tiên | TC-08, TC-15, TE-04 | Một phần | Br15.PreorderTests · Br15.DeliveryTests. Đối chiếu một phần theo BR15. |
| UC24 | Đăng bán | TC-14 | Một phần | Br15.DeliveryTests.Final_order_waits_for_the_sale_window_respects_the_floor_and_a_declined_one_opens_surplus_sale |
| UC25 | Xem danh mục hàng | TC-14 | Một phần | public-batches.spec.ts · customer-preorder.spec.ts. Dữ liệu UI là danh mục lô nhận đặt trước. |
| UC26 | Đặt hàng | TC-14, TE-05, TE-06 | Một phần | Br15.PreorderTests · customer-order.spec.ts. Chưa chạy đủ ca đơn bán lẻ CS-83. |
| UC27 | Đặt trước | TC-14 (liên quan), TE-05/06 (liên quan) | Chưa có ca trực tiếp | Br15.PreorderTests · customer-preorder.spec.ts |
| UC28 | Theo dõi đơn | TC-16 | Một phần | Br15.DeliveryTests · customer-order.spec.ts |
| UC29 | Giao bằng cách quét tem | TC-16 | Một phần | Br15.DeliveryTests · operator-shipments.spec.ts. Chưa chạy UI quét tem Mobile. |
| UC30 | Xác nhận đã nhận | TC-16 | Một phần | Br15.DeliveryTests · customer-order.spec.ts |
| UC31 | Khiếu nại | TE-07 | Chưa kiểm chứng | Br15.DeliveryTests. Chưa xác minh nhánh khiếu nại sau hạn. |
| UC32 | Giải quyết khiếu nại | TE-07 (liên quan) | Chưa có ca trực tiếp | Br15.DeliveryTests.Deposit_above_goods_is_refunded_and_accepted_claim_refunds_by_kg_and_counts_against_the_inspector |
| UC33 | Quét tem truy xuất | TC-13, TC-16 | Một phần | Br15.DeliveryTests · order-trace.spec.ts. Chưa thử camera Mobile. |
| UC34 | Đánh giá | — | Chưa có ca trực tiếp | Br15.DeliveryTests (kiểm xung đột khi đánh giá lại) |
| UC35 | Xem bảng kê | TC-18 | Đạt | SettlementReviewDatabaseTests · investor-papers.spec.ts |
| UC36 | Gửi phản hồi bảng kê | TC-18 (liên quan) | Chưa có ca trực tiếp | SettlementReviewDatabaseTests · investor-papers.spec.ts |
| UC37 | Công bố phương án quyết toán | TC-17, TC-18 | Đạt | SettlementReviewDatabaseTests · admin-settlements.spec.ts |
| UC38 | Tính quyết toán | TC-17, TE-08 | Đạt | SettlementDatabaseTests · Settlement Engine TRX |
| UC39 | Duyệt và ra lệnh chi | TC-18 | Đạt | SettlementPayoutDatabaseTests |
| UC40 | Theo dõi đối soát | TC-18 (liên quan) | Chưa có ca trực tiếp | SettlementPayoutDatabaseTests · investor-settlement-ux.spec.ts. Không kiểm nhà cung cấp thanh toán ngoài sandbox. |
| UC41 | Cấu hình phí | — | Chưa có ca trực tiếp | Br15.BatchLifecycleTests.Revision_creates_new_cost_version_and_approval_locks_terms_and_fee_rate (khóa mức phí khi duyệt) |
| UC42 | Xem bảng điều khiển | TC-20 | Đạt | DashboardDatabaseTests · dashboard.spec.ts |
| UC43 | Xuất sổ kiểm toán | TC-20, TE-10 | Đạt | AuditLogQueryDatabaseTests · audit-log.spec.ts |
| UC44 | Khai bố trí trại | TC-04 | Đạt | BoxesTests · boxes.spec.ts |
| UC45 | Chụp bằng chứng | TC-12 | Đạt | CaptureRequestDatabaseTests · EvidenceDatabaseTests. Chưa chụp với thiết bị thật. |
| UC46 | In và kích hoạt tem | TC-13 | Một phần | TagTestsPersistence · Br15.DeliveryTests. Chưa in tem trên máy in thật. |
| UC47 | Thẩm định bằng chứng gắn cờ | TC-12 | Đạt | EvidenceReviewDatabaseTests · evidence-review.spec.ts |
| UC48 | Giải trình bằng chứng | TC-12 (liên quan) | Chưa có ca trực tiếp | EvidenceExplanationDatabaseTests · evidence-explanation.spec.ts |

### Kết quả TC-01–TC-20 và TE-01–TE-10

| Mã CS-83 | Mục tiêu | Kết quả | Tên test và giới hạn |
| --- | --- | --- | --- |
| TC-01 | Đăng ký và đăng nhập nhà đầu tư, khách | Đạt | AuthControllerTests · auth.spec.ts |
| TC-02 | eKYC và tài khoản nhận tiền | Đạt | KycDatabaseTests · PaymentProfileDatabaseTests · kyc.spec.ts |
| TC-03 | Nộp và duyệt hồ sơ hộ nuôi | Đạt | OperatorsControllerTests · OperatorReviewTests · operator-onboarding.spec.ts |
| TC-04 | Khai báo hộp theo sức chứa | Đạt | BoxesTests.Concurrent_creates_cannot_exceed_capacity · boxes.spec.ts |
| TC-05 | Tạo nháp, lập chi phí, gửi duyệt | Đạt | Br15.BatchLifecycleTests · batches.spec.ts |
| TC-06 | Duyệt và mở gọi vốn bằng tài khoản chuyên dùng | Một phần | Br15.BatchLifecycleTests.Revision_creates_new_cost_version_and_approval_locks_terms_and_fee_rate · batch-review.spec.ts. Đã kiểm tra duyệt và khóa điều khoản. Chưa đối chiếu riêng tài khoản chuyên dùng trong cùng ca. |
| TC-07 | Xác nhận rủi ro, giữ chỗ, QR và xác nhận vốn | Đạt | FundingDatabaseTests · PaymentWebhookDatabaseTests.Tien_ve_dung_so_thi_khoan_thu_Paid_va_khoan_gop_Confirmed · investor-contribute.spec.ts |
| TC-08 | Cam kết bao tiêu, cọc và chặn bên liên quan | Một phần | Br15.PreorderTests.Farmer_related_party_and_out_of_radius_customers_are_rejected. Bản đang chạy kiểm `preorder.related_party`; mã `offtake.related_party` và mục đích `OfftakeDeposit` chưa được chứng minh trong ca này. |
| TC-09 | Người nuôi ký trước, nhà đầu tư ký sau | Đạt | ContractDatabaseTests · investor-contribute.spec.ts |
| TC-10 | Chốt vốn đạt tối thiểu và đối soát vốn góp | Đạt | Br15.BatchLifecycleTests.Funding_close_opens_batch_with_funded_crabs_odd_capital_refund_and_milestone_tranches · PortfolioDatabaseTests |
| TC-11 | Nhật ký nuôi và sự kiện hộp | Một phần | ProductionLogTests và operator-care-log.spec.ts có bằng chứng đạt. Luồng cập nhật sau khi ghi nhật ký trong production-logs.spec.ts có lỗi ở lượt Web gốc. |
| TC-12 | Hàng đợi bằng chứng và cảnh báo | Đạt | CaptureRequestDatabaseTests · EvidenceDatabaseTests · AlertDatabaseTests · evidence-review.spec.ts |
| TC-13 | Thu hoạch, cân và tem truy xuất | Một phần | Br15.GradingTests · Br15.DeliveryTests · gradeai-grading.spec.ts · order-trace.spec.ts. Đã kiểm cân/phân hạng và truy xuất, chưa xác minh với trạm thật. |
| TC-14 | Đăng bán, giữ chỗ, tránh vượt tồn | Một phần | Br15.DeliveryTests · Br15.PreorderTests.No_oversell_against_funded_crabs_offer_quantity_and_minimum · customer-preorder.spec.ts. Bằng chứng là bán dư và đặt trước BR15. |
| TC-15 | Cửa sổ bao tiêu 48 giờ, cọc và hoàn tiền | Một phần | Br15.DeliveryTests.Final_order_waits_for_the_sale_window_respects_the_floor_and_a_declined_one_opens_surplus_sale · Br15.PreorderTests.Batch_not_opening_refunds_every_deposit. Chưa xác minh 48 giờ và công thức đơn Offtake của CS-83. |
| TC-16 | Đóng gói, giao và hoàn tất đơn | Một phần | Br15.DeliveryTests.Approved_crabs_fill_the_order_then_two_weighings_acceptance_deposit_balance_invoice_trace_and_revenue · customer-order.spec.ts. Chưa chạy quét tem trên Flutter. |
| TC-17 | Quyết toán khớp từng đồng, 100 nhà đầu tư | Đạt | SettlementDatabaseTests.Positive_pool_pays_remuneration_and_lines_match_to_the_dong · SettlementDatabaseTests.Hundred_investors_settle_within_ten_seconds · Settlement Engine TRX |
| TC-18 | Duyệt, trả tiền, đóng lô và công bố sao kê | Đạt | SettlementPayoutDatabaseTests.Approved_settlement_pays_tax_operator_and_investors_then_closes_the_batch · SettlementReviewDatabaseTests · investor-settlement-ux.spec.ts |
| TC-19 | Danh mục và thông báo theo chủ tài khoản | Đạt | PortfolioDatabaseTests · NotificationDatabaseTests · investor-portfolio.spec.ts · notifications.spec.ts |
| TC-20 | Dashboard và chuỗi kiểm toán | Đạt | DashboardDatabaseTests · AuditChainVerifierTests · dashboard.spec.ts · audit-log.spec.ts |
| TE-01 | Hết hạn giữ chỗ góp vốn | Đạt | FundingCloseDatabaseTests.Expired_reservation_and_its_pending_qr_become_expired · PaymentWebhookDatabaseTests.Tien_den_sau_han_thi_LatePayment_va_lap_lenh_hoan |
| TE-02 | Webhook gửi lặp và đồng thời chỉ ghi một lần | Đạt | PaymentWebhookDatabaseTests.Gui_lai_cung_webhook_hai_lan_chi_ghi_mot_giao_dich · PaymentWebhookDatabaseTests.Hai_webhook_cung_ma_chay_song_song_van_chi_mot_giao_dich |
| TE-03 | Thiếu vốn tối thiểu, hủy và hoàn vốn | Đạt | FundingCloseDatabaseTests.Deadline_below_min_viable_cancels_batch_and_refunds_every_confirmed_contribution |
| TE-04 | Bao tiêu vượt trần kg trả 422 | Một phần | Br15.PreorderTests.No_oversell_against_funded_crabs_offer_quantity_and_minimum kiểm trần đặt trước, chưa xác minh endpoint bao tiêu CS-83. |
| TE-05 | 50 checkout lẻ đồng thời, không bán vượt tồn | Một phần | Br15.PreorderTests.Concurrent_preorders_never_exceed_funded_crabs chạy 20 yêu cầu đặt trước đồng thời, chấp nhận 8 đơn × 12 con trên lô 100 con. Chưa xác minh đúng 50 checkout bán lẻ. |
| TE-06 | Hết hạn đơn lẻ, hủy và trả tồn | Một phần | Br15.PreorderTests.Expired_hold_cancels_order_and_releases_quantity. Đã xác minh đặt trước. |
| TE-07 | Khiếu nại sau hạn đổi trả bị từ chối | Chưa kiểm chứng | Br15.DeliveryTests có kiểm luồng khiếu nại, nhưng lượt này chưa xác minh đúng điều kiện hết hạn đổi trả. |
| TE-08 | Tính lại sau duyệt trả 409 | Đạt | SettlementPayoutDatabaseTests.Approved_settlement_pays_tax_operator_and_investors_then_closes_the_batch · SettlementDatabaseTests.cs, assertion 409 |
| TE-09 | Nhà đầu tư gọi API hộ nuôi trả 403 | Đạt | SecurityRoleTests.Wrong_role_is_rejected_before_database_access · auth.spec.ts |
| TE-10 | Sửa dòng kiểm toán làm đứt chuỗi băm | Đạt | AuditChainVerifierTests.Sua_noi_dung_mot_dong_thi_bao_gay_dung_dong_do · AuditLogQueryDatabaseTests.Manual_tampering_is_reported_at_exact_id_even_outside_filter_and_in_csv · audit-log.spec.ts |

## Bảy demo test case

Ảnh là ảnh chụp từ các ca Playwright riêng. Log từng demo liệt kê kết quả replay và assertion API đã thực thi trong lượt gốc.

| Mã | Kịch bản | CS-83 | Kết quả | Bằng chứng | Phạm vi đã chứng minh |
| --- | --- | --- | --- | --- | --- |
| DEMO-01 | Đăng ký, eKYC và chặn truy cập 403 | TC-01, TC-02, TE-09 | Đạt | [Ảnh 1](evidence/demo/DEMO-01-01.png) · [Ảnh 2](evidence/demo/DEMO-01-02.png) · [Log](evidence/demo/DEMO-01.md) | Ảnh ghi màn hình đăng ký và eKYC. Các ca phân quyền kiểm tra HTTP 403 trong API. |
| DEMO-02 | Tạo lô và duyệt mở gọi vốn | TC-05, TC-06 | Một phần | [Ảnh 1](evidence/demo/DEMO-02-01.png) · [Ảnh 2](evidence/demo/DEMO-02-02.png) · [Log](evidence/demo/DEMO-02.md) | Xác minh gửi duyệt, chuyển Đang gọi vốn và khóa chi phí. Tài khoản chuyên dùng chưa được đối chiếu trong cùng ca. |
| DEMO-03 | Góp vốn và webhook gửi lặp | TC-07, TE-01, TE-02 | Đạt | [Ảnh 1](evidence/demo/DEMO-03-01.png) · [Log](evidence/demo/DEMO-03.md) | UI chạy xác nhận rủi ro, VietQR giả lập và hợp đồng. API kiểm tiền đến muộn, gửi lặp và hai webhook đồng thời. |
| DEMO-04 | Bao tiêu, bên liên quan và cửa sổ bán | TC-08, TC-15, TE-04 | Một phần | [Ảnh 1](evidence/demo/DEMO-04-01.png) · [Log](evidence/demo/DEMO-04.md) | Ảnh ghi trang xét duyệt lô với các tab Điều khoản và Chào giá. API BR15 kiểm bên liên quan với mã preorder.related_party và cửa sổ bán. Chưa có bằng chứng đúng mã offtake.related_party, cọc OfftakeDeposit hoặc 48 giờ theo CS-83. |
| DEMO-05 | Đặt hàng và chống vượt số còn bán | TC-14, TE-05, TE-06 | Một phần | [Ảnh 1](evidence/demo/DEMO-05-01.png) · [Log](evidence/demo/DEMO-05.md) | Ảnh ghi đặt trước và cọc. API kiểm 20 đặt trước đồng thời, 8 đơn được chấp nhận với 96/100 con, cùng luồng trả tồn khi hết hạn. Chưa chạy tải đúng 50 checkout lẻ. |
| DEMO-06 | Quyết toán khớp pool và chặn tính lại 409 | TC-17, TC-18, TE-08 | Đạt | [Ảnh 1](evidence/demo/DEMO-06-01.png) · [Log](evidence/demo/DEMO-06.md) | API kiểm khớp pool từng đồng, ca 100 nhà đầu tư và HTTP 409 sau duyệt. Ảnh ghi thao tác tính bảng nháp. |
| DEMO-07 | Dashboard và phát hiện đứt chuỗi kiểm toán | TC-20, TE-10 | Đạt | [Ảnh 1](evidence/demo/DEMO-07-01.png) · [Ảnh 2](evidence/demo/DEMO-07-02.png) · [Log](evidence/demo/DEMO-07.md) | Ảnh ghi dashboard đổi kỳ và cảnh báo chuỗi băm gãy. API xác định đúng dòng bị thay đổi trong cơ sở dữ liệu thử. |

[Kết quả từng ca replay](evidence/demo/clean/cases.ndjson) · [Log replay](evidence/demo/clean/run.log) · [Log lần khởi động lạnh](evidence/demo/cold-start.log)

## Việc cần kiểm chứng tiếp

- Chạy lại riêng `DemoTopUpDatabaseTests` trên LocalDB có quyền tạo instance, rồi kiểm tra hoạt động seeder và trạng thái chờ truy vấn nếu timeout lặp lại ở dòng 96.
- Xác nhận hoặc cập nhật các tiêu chí cũ của CS-83 cho luồng bao tiêu và bán lẻ BR15. Cần bằng chứng riêng cho 48 giờ, `offtake.related_party`, 50 checkout lẻ đồng thời và khiếu nại sau hạn.
- Muốn dùng chứng cứ làm nghiệm thu một commit, chạy lại toàn bộ Web và API trên cùng một snapshot cố định. Các bước quét tem và đo/chụp trên thiết bị cần lượt riêng.
