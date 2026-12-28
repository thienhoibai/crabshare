# Bảng endpoint (tự sinh từ OpenAPI, không sửa tay)

Kiểu dữ liệu ở `api.gen.ts`. `[form]` là multipart/form-data.

## Accounts

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/me/kyc` |  |  | KycStatusResponse | Trạng thái xác minh và lần eKYC gần nhất của nhà đầu tư đang đăng nhập |
| POST | `/api/kyc/ekyc` |  | { IdCardFront?: IFormFile IdCardBack?: IFormFile Selfie?: IFormFile Consent?: boolean } [form] | KycStatusResponse | UC02 — Xác minh danh tính bằng CCCD và ảnh khuôn mặt |

## AdminAccounts

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/admin/kyc-checks` | Result, CheckType, From, To, Q, Page, PageSize |  | PagedResultOfAdminKycResponse | Liệt kê hồ sơ xác minh danh tính |
| GET | `/api/admin/users/{id}` |  |  | AdminUserDetailResponse | Xem chi tiết tài khoản |
| GET | `/api/admin/users` | Role, Status, Q, Page, PageSize |  | PagedResultOfAdminUserResponse | Liệt kê tài khoản người dùng |
| POST | `/api/admin/investors/find-by-id-number` |  | AdminIdNumberRequest | AdminUserResponse | Tìm tài khoản nhà đầu tư đang giữ một số CCCD |
| POST | `/api/admin/investors/{id}/release-id-number` |  | AdminAccountDecisionRequest | AdminUserResponse | Gỡ số CCCD khỏi một tài khoản nhà đầu tư |
| POST | `/api/admin/kyc-checks/{id}/approve-exception` |  | ApproveKycExceptionRequest | AdminKycResponse | Phê duyệt ngoại lệ cho hồ sơ xác minh |
| POST | `/api/admin/users/{id}/lock` |  | AdminAccountDecisionRequest | AdminUserResponse | Khóa tài khoản |
| POST | `/api/admin/users/{id}/unlock` |  | AdminAccountDecisionRequest | AdminUserResponse | Mở khóa tài khoản |

## AdminAlerts

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/admin/alerts` | Status, Severity, Type, From, To, Q, Page, PageSize |  | PagedResultOfAlertResponse | Liệt kê cảnh báo để quản trị viên theo dõi |
| POST | `/api/admin/alerts/{id}/resolve` |  | ResolveAlertRequest | AlertResponse | Đánh dấu cảnh báo đã xử lý |

## AdminBatches

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/admin/batches/{code}` |  |  | AdminBatchResponse | Xem hồ sơ lô để quản trị |
| GET | `/api/admin/batches` | Status, BatchMode, CrabType, Phase, From, To, Q, Page, PageSize |  | PagedResultOfAdminBatchResponse | Liệt kê các lô dành cho quản trị viên |
| POST | `/api/admin/batches/{code}/approve` |  | ApproveBatchRequest | AdminBatchResponse | Phê duyệt lô |
| POST | `/api/admin/batches/{code}/reject` |  | RejectBatchRequest | AdminBatchResponse | Từ chối lô |
| POST | `/api/admin/batches/{code}/request-revision` |  | RejectBatchRequest | AdminBatchResponse | Yêu cầu chỉnh sửa hồ sơ lô |
| POST | `/api/admin/batches/{code}/verify-supplier-terms` |  | VerifySupplierTermsRequest | null | AdminBatchResponse | WF-04 V2 — Admin xác minh gia hạn hiệu lực báo giá với nhà cung cấp |
| POST | `/api/admin/batches` |  | AdminBatchRequest | BatchResponse | Admin tạo lô T hoặc lô A (BR-018…020) |

## AdminCapitalPolicies

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/admin/capital-policies` | crabType |  |  | Xem chính sách giải ngân hiện hành và lịch sử theo loại cua (V091) |
| POST | `/api/admin/capital-policies` |  | PublishCapitalPolicyRequest | CapitalPolicyResponse | Ban hành phiên bản chính sách giải ngân mới theo loại cua (append-only, BR-218) |

## AdminDashboard

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/admin/dashboard` | From, To, BatchCode |  | AdminDashboardResponse | Xem số liệu tổng hợp dành cho quản trị viên |
| GET | `/api/admin/reports/{name}.csv` | From, To, BatchCode |  |  | Tải báo cáo theo tên dưới dạng CSV |

## AdminOperators

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/admin/operators/{id}/farm-photo` |  |  |  |  |
| GET | `/api/admin/operators/{id}/farm-photos/{photoId}` |  |  |  |  |
| GET | `/api/admin/operators/{id}/tax-check` |  |  | TaxCheckResponse | Đối chiếu mã số thuế của hộ nuôi với dữ liệu Thuế |
| GET | `/api/admin/operators/{id}` |  |  | AdminOperatorResponse | Chi tiết hồ sơ hộ nuôi để xét duyệt |
| GET | `/api/admin/operators` | Status, Q, Page, PageSize |  | PagedResultOfAdminOperatorResponse | Liệt kê hồ sơ hộ nuôi |
| POST | `/api/admin/operators/{id}/approve` |  | ApproveOperatorRequest | AdminOperatorResponse | Phê duyệt hồ sơ hộ nuôi |
| POST | `/api/admin/operators/{id}/reinstate` |  | OperatorDecisionRequest | AdminOperatorResponse | Khôi phục hộ nuôi đang tạm dừng |
| POST | `/api/admin/operators/{id}/reject` |  | OperatorDecisionRequest | AdminOperatorResponse | Từ chối hồ sơ hộ nuôi |
| POST | `/api/admin/operators/{id}/suspend` |  | OperatorDecisionRequest | AdminOperatorResponse | Đình chỉ hộ nuôi |

## AdminParties

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/admin/parties/{partyId}/documents/{documentId}/file` |  |  |  | Tải tài liệu đối tác để thẩm định |
| GET | `/api/admin/parties/{partyId}/dossier` |  |  | PartyDossierResponse | Căn cứ để xác minh: tài khoản đứng tên, kết quả eKYC và giấy tờ pháp lý đã gửi (BR-009) |
| GET | `/api/admin/parties/{partyId}` |  |  | PartyResponse | Xem chi tiết hồ sơ đối tác |
| GET | `/api/admin/parties` | Search, RoleType, VerificationStatus, Page, PageSize |  | PagedResultOfPartySummaryResponse | Liệt kê hồ sơ đối tác |
| POST | `/api/admin/parties/{partyId}/reject` |  | PartyDecisionRequest | PartyResponse | Từ chối hồ sơ đối tác |
| POST | `/api/admin/parties/{partyId}/roles` |  | RoleChangeRequest | PartyResponse | Thêm vai trò hoặc đổi trạng thái vai trò của đối tác (tạm dừng, thu hồi) |
| POST | `/api/admin/parties/{partyId}/verify` |  |  | PartyResponse | Xác minh hồ sơ đối tác |
| POST | `/api/admin/parties` |  | ExternalPartyRequest | PartyResponse | Admin ghi nhận nhà cung cấp hoặc bên cam kết thu mua (đã xác minh) |

## AdminPayments

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/admin/payment-instructions` | Type, Status, BatchCode, SettlementId, From, To, Q, Page, PageSize |  | PaymentInstructionPage | UC40 — Lệnh chi (giải ngân, chi trả, hoàn tiền) theo trang, lọc theo type, status, batchCode, tìm bằng q; mới nhất trước |
| GET | `/api/admin/payments/unmatched/{id}/contributions` |  |  | MatchContributionOption[] | UC40 — Các khoản góp ghép được với giao dịch: cùng Lô, còn giữ chỗ, đang chờ đúng số tiền này; sắp hết hạn trước |
| GET | `/api/admin/payments/unmatched/{id}/orders` |  |  | MatchOrderOption[] |  |
| GET | `/api/admin/payments/unmatched` | MatchStatus, From, To, Q, Page, PageSize |  | PagedResultOfUnmatchedTransactionResponse | UC40 — Giao dịch tiền vào chưa khớp khoản thu hoặc đến trễ, chờ đối soát tay; q tìm theo nội dung, số tiền, tên Lô, tên trại, mã giao dịch |
| POST | `/api/admin/payment-instructions/{id}/send` |  |  | PaymentInstructionResponse | UC40 — Gửi lệnh chi qua cổng thanh toán (sandbox xác nhận ngay → Succeeded; bị từ chối → Failed, gửi lại được) |
| POST | `/api/admin/payments/unmatched/{id}/match-contribution` |  | MatchContributionRequest | MatchedContributionResponse | UC40 — Ghép giao dịch chuyển sai nội dung vào khoản góp đang chờ tiền, kèm căn cứ; xử lý tiếp như khi khớp mã |
| POST | `/api/admin/payments/unmatched/{id}/match` |  | MatchOrderRequest | MatchedOrderResponse |  |
| POST | `/api/admin/payments/unmatched/{id}/refund` |  | RefundTransactionRequest | RefundedTransactionResponse | UC40 — Lập lệnh hoàn giao dịch chưa khớp về tài khoản đã chuyển, kèm lý do; gửi lệnh ở danh sách lệnh chi |

## AdminQc

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| DELETE | `/api/admin/qc-inspectors/{userId}` |  |  |  | Thu hồi quyền kiểm phẩm của người dùng |
| GET | `/api/admin/qc-inspectors` |  |  | QcInspectorResponse[] | Pool Nhân viên kiểm phẩm kèm thống kê uy tín (BR-017) |
| POST | `/api/admin/qc-inspectors` |  | GrantQcRequest |  | Cấp quyền kiểm phẩm cho người dùng |

## AdminSettlements

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/admin/settlements/{id}/sources` |  |  | SettlementSourcesResponse | Nguồn doanh thu, định mức đã khóa và chứng từ của lô đối chiếu với bảng quyết toán |
| GET | `/api/admin/settlements/{id}` |  |  | SettlementResponse | Bảng quyết toán đầy đủ cho admin: doanh thu, chi phí khoá, Pool, thù lao, từng dòng nhà đầu tư, góp ý |
| GET | `/api/admin/settlements` | Group, Q, Page, PageSize |  | AdminSettlementPage | Lô đang thu hoạch / chờ quyết toán / đã đóng theo trang, kèm bảng quyết toán nếu đã tính; tìm bằng q, lọc bằng group |
| POST | `/api/admin/batches/{code}/settlements` |  | CalculateSettlementRequest | SettlementResponse | UC38 — Tính bảng quyết toán nháp (201); tính lại trước khi duyệt thì tăng revision_no (200); đã duyệt → 409 settlement.locked |
| POST | `/api/admin/settlements/{id}/approve` |  |  | SettlementResponse | UC39 — Duyệt (hết hạn góp ý, không còn góp ý mở) → khoá số liệu, lập lệnh chi: thuế khai thay, người nuôi, từng nhà đầu tư |
| POST | `/api/admin/settlements/{id}/reconcile-seed-recovery` |  | ReconcileSeedRecoveryRequest | SettlementResponse | 4B — Đối soát tiền hoàn thật hoặc cấn trừ hợp lệ cho khoản tiết kiệm mua cua trước khi duyệt quyết toán |
| POST | `/api/admin/settlements/{id}/send-payouts` |  |  | SettlementResponse | UC39 — Gửi mọi lệnh chi quyết toán còn chờ; nhà đầu tư nhận đủ → bảng PaidOut, lô Closed |

## Alerts

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/batches/{code}/alerts` | Status |  | AlertResponse[] | Xem cảnh báo của một lô |
| GET | `/api/operators/me/alerts/paged` | Type, Severity, Group, From, To, Q, Page, PageSize |  | AlertPage | Cảnh báo của hộ nuôi theo trang, tìm bằng q; dùng cho web (ứng dụng mobile đọc danh sách không phân trang) |
| GET | `/api/operators/me/alerts` | Status |  | AlertResponse[] | Xem cảnh báo của hộ nuôi đang đăng nhập |
| POST | `/api/alerts/{id}/acknowledge` |  | AcknowledgeAlertRequest | AlertResponse | Xác nhận đã tiếp nhận cảnh báo |

## AuditLog

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/admin/audit-log/export` | EntityType, ThroughAuditId, From, To, Q |  |  | Xuất nhật ký kiểm toán |
| GET | `/api/admin/audit-log` | VerifyChain, EntityType, ThroughAuditId, From, To, Q, Page, PageSize |  | AuditLogPage | Tra cứu nhật ký kiểm toán |

## Auth

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/auth/me` |  |  | MeResponse | Thông tin người đang đăng nhập |
| GET | `/api/auth/profile` |  |  | AccountProfileResponse | Hồ sơ tài khoản, quyền hạn và thống kê nghiệp vụ của người đang đăng nhập |
| GET | `/api/auth/reset-password/verify` | token |  | VerifyResetTokenResponse | Kiểm tra liên kết đặt lại mật khẩu trước khi nhập mật khẩu mới |
| POST | `/api/auth/change-password` |  | ChangePasswordRequest | AuthResponse | Đổi hoặc thiết lập mật khẩu đăng nhập, thu hồi các phiên cũ và cấp JWT mới |
| POST | `/api/auth/forgot-password` |  | ForgotPasswordRequest | ForgotPasswordResponse | Gửi liên kết đặt lại mật khẩu qua email |
| POST | `/api/auth/login` |  | LoginRequest | AuthResponse | Đăng nhập, nhận JWT |
| POST | `/api/auth/refresh` |  |  | AuthResponse | Cấp lại JWT mới theo quyền hiện tại trong CSDL |
| POST | `/api/auth/register` |  | RegisterRequest | AuthResponse | UC01 — Đăng ký tài khoản khách hàng hoặc nhà đầu tư |
| POST | `/api/auth/reset-password` |  | ResetPasswordRequest |  | Đặt lại mật khẩu mới bằng mã khôi phục một lần |
| PUT | `/api/auth/profile` |  | UpdateAccountProfileRequest | AuthResponse | Cập nhật họ tên và số điện thoại tài khoản, cấp lại JWT mới |

## BatchProgress

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/batches/{code}/progress` |  |  | BatchProgressResponse | Tiến độ Lô: công khai số cua đang nuôi và số ngày nuôi; người tham gia thấy thêm số chết, thả bù (BR-143) |

## Batches

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/batches/capital-policies` | crabType |  |  | Chính sách giải ngân và định mức theo từng loại cua (BR-218, V091) |
| GET | `/api/batches/cost-norms` |  |  | CostNormConfigResponse | Định mức chi phí sản xuất (thức ăn, điện nước RAS) và ngưỡng cảnh báo hiện hành (BR-217) |
| GET | `/api/batches/names` |  |  | LotNameResponse[] | Tên các Lô người gọi được biết, để màn hình gọi Lô bằng tên thay cho mã |
| GET | `/api/batches/{code}/supplier-agreement-proof/{docId}/file` |  |  |  | Tải tệp chứng từ thoả thuận nhà cung cấp (chỉ hộ nuôi và Admin) |
| GET | `/api/batches/{code}` |  |  |  | Xem thông tin lô theo mã |
| GET | `/api/batches` | Scope, CrabType, BatchMode, Latitude, Longitude, Q, Page, PageSize |  | PagedResultOfExploreBatchResponse | WF-03/04 — Lô đang gọi vốn hoặc nhận đặt trước (BR-056, BR-084) |
| GET | `/api/operators/me/batches/{code}` |  |  | BatchResponse | Xem chi tiết một lô của hộ nuôi |
| GET | `/api/operators/me/batches` | Status, BatchMode, CrabType, Phase, From, To, Q, Page, PageSize |  | PagedResultOfBatchResponse | Liệt kê các lô của hộ nuôi |
| GET | `/api/public/farms` |  |  | PublicFarmProfile[] |  |
| GET | `/api/specs` | crabType |  | SpecResponse[] | Bảng quy cách hàng (SKU) dùng cho chào giá và đặt trước (BR-043) |
| POST | `/api/batches/{code}/actual-costs` |  | CostActualRequest |  | Ghi chi phí thực tế kèm chứng từ (BR-037) |
| POST | `/api/batches/{code}/cancel` |  | CancelBatchRequest | BatchResponse | Huỷ Lô trước khi mở, khi chưa có khoản góp được xác nhận (BR-054) |
| POST | `/api/batches/{code}/open-early` |  |  | BatchCloseOutcome | WF-03 — Mở Lô sớm khi vốn đã xác nhận đạt đủ 100% vốn mục tiêu |
| POST | `/api/batches/{code}/reconfirm-supplier-terms` |  | { File?: IFormFile PriceValidUntil?: string Note?: string } | BatchResponse | WF-04 V2 — Gia hạn hiệu lực báo giá với cùng nhà cung cấp sau mở lô |
| POST | `/api/batches/{code}/submit` |  | SubmitBatchRequest | null | BatchResponse | Gửi lô để thẩm định |
| POST | `/api/batches/{code}/supplier-agreement-proof` |  | { File?: IFormFile PriceValidUntil?: string Note?: string } | BatchResponse | WF-04 V2 — Tải chứng từ thoả thuận giá/cỡ/giao bù với nhà cung cấp |
| POST | `/api/batches` |  | BatchRequest | BatchResponse | WF-02 — Người nuôi tạo lô P nháp (BR-018) |
| POST | `/api/operators/me/grading-test-batch` |  |  | BatchResponse |  |
| PUT | `/api/batches/{code}/cost-plan` |  | CostPlanRequest | BatchResponse | Kế hoạch chi phí và mốc giải ngân (BR-030…036, BR-145) |
| PUT | `/api/batches/{code}` |  | BatchRequest | BatchResponse | Cập nhật thông tin lô |

## Boxes

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/boxes/codes` |  |  | string[] | Các số hộp đã dùng trong trại, để báo trùng lúc đánh số |
| GET | `/api/boxes/find` | Code, BatchCode, Phase |  | BoxFindResponse | Tìm một hộp theo số và cho biết hộp nằm ở kệ nào |
| GET | `/api/boxes/layout` | batchCode |  | BoxLayoutResponse | Lấy toàn bộ sơ đồ kệ và trạng thái hộp của hộ nuôi |
| GET | `/api/boxes/racks/paged` | Page, PageSize, BatchCode, Phase, UsableFor, RowCode, RackNo, Loose |  | PagedResultOfBoxRackResponse | Sơ đồ hộp chia trang theo kệ, mỗi kệ trả đủ hộp |
| GET | `/api/boxes/racks` | BatchCode, UsableFor |  | BoxRackIndexResponse | Mục lục kệ của trại: số hộp, trạng thái từng kệ, chưa kèm từng hộp |
| GET | `/api/boxes/{slotId}/next-free` |  |  | BoxFindResponse | Hộp trống kế tiếp sau một hộp, dùng khi thả cua liên tục |
| GET | `/api/boxes` | Status, Search, BatchCode, Page, PageSize |  |  | Liệt kê hộp nuôi |
| PATCH | `/api/boxes/bulk` |  | BulkUpdateBoxesRequest | BulkUpdateBoxesResponse | Đánh số và đổi trạng thái hàng loạt trong một transaction |
| PATCH | `/api/boxes/racks/rename` |  | RenameRackRequest | BulkUpdateBoxesResponse | Đổi tên hiển thị của một kệ |
| PATCH | `/api/boxes/{slotCode}` |  | UpdateBoxRequest |  | Cập nhật hộp nuôi theo mã |
| PATCH | `/api/boxes/{slotId}/position` |  | AssignBoxPositionRequest | BulkUpdateBoxesResponse | Gán vị trí kệ (dãy/kệ/tầng/cột) cho một hộp nuôi |
| POST | `/api/boxes/racks/resize` |  | ResizeRackRequest | WizardBoxesResponse | Sửa kích thước một kệ trống chưa có cua |
| POST | `/api/boxes/range` |  | BoxRangeRequest |  | Đăng ký một dãy hộp nuôi |
| POST | `/api/boxes/remove` |  | RemoveBoxesRequest | RemoveBoxesResponse | Xoá các ô kệ trống chưa có lịch sử |
| POST | `/api/boxes/wizard` |  | WizardBoxesRequest | WizardBoxesResponse | Dựng sơ đồ kệ hàng loạt bằng wizard |
| POST | `/api/boxes` |  | CreateBoxRequest |  | Đăng ký một hộp nuôi |

## CaptureRequests

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/operators/me/capture-requests` | Status, Page, PageSize |  | PagedResultOfCaptureRequestResponse | Liệt kê yêu cầu chụp ảnh minh chứng |

## Claims

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/admin/claims` | IssueType, Status, Group, From, To, Q, Page, PageSize |  | ClaimPage | Khiếu nại dành cho quản trị viên: phân trang, tìm bằng q, lọc theo nhóm việc hoặc trạng thái |
| GET | `/api/claims/{claimNo}/photo` |  |  |  | Xem ảnh đính kèm khiếu nại |
| GET | `/api/claims/{claimNo}` |  |  | ClaimResponse | Xem chi tiết khiếu nại |
| GET | `/api/operators/me/claims/paged` | IssueType, Status, Group, From, To, Q, Page, PageSize |  | ClaimPage | Khiếu nại của hộ nuôi theo trang, tìm bằng q; dùng cho web (ứng dụng mobile đọc danh sách không phân trang) |
| GET | `/api/operators/me/claims` | status |  | ClaimResponse[] | Liệt kê khiếu nại của hộ nuôi |
| POST | `/api/admin/claims/{claimNo}/decide` |  | AdminClaimDecisionRequest | ClaimResponse | Admin quyết định cuối (BR-174) |
| POST | `/api/claims/{claimNo}/customer-reply` |  | CustomerReplyRequest | ClaimResponse | Khách đồng ý thì chốt; không đồng ý thì chuyển Admin |
| POST | `/api/claims/{claimNo}/respond` |  | RespondClaimRequest | ClaimResponse | Người nuôi chấp nhận hoặc từ chối trong hạn phản hồi |
| POST | `/api/preorders/{orderNo}/claims` |  | { ShipmentNo?: string SpecCode?: string ClaimType?: string IssueType?: string AffectedCrabs?: number AffectedKg?: number Description?: string Photo?: IFormFile } [form] | ClaimResponse | Khách gửi khiếu nại hoặc trả hàng trong hạn đổi trả, kèm ảnh chụp trong app (BR-172) |
| POST | `/api/preorders/{orderNo}/rating` |  | RateOrderRequest | OrderRatingResponse | Khách đánh giá đơn đã giao, mỗi đơn một lần (BR-176) |

## CollectiveDecisions

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/admin/surplus-cases` | batchCode |  | SurplusAdminCaseResponse[] | Hồ sơ Admin xử lý khi biểu quyết bán phần dư không thông qua; batchCode để chỉ lấy một Lô |
| GET | `/api/batches/{code}/decisions` |  |  | DecisionResponse[] | Xem các quyết định tập thể của lô |
| GET | `/api/batches/{code}/money-summary` |  |  | MoneySummaryResponse | Ba số: đã góp, đã giải ngân theo mốc, còn giữ trong tài khoản của Lô (BR-232) |
| GET | `/api/batches/{code}/settlement-readiness` |  |  | SettlementReadinessResponse | Sáu điều kiện chờ quyết toán và điều kiện nào còn thiếu (BR-183) |
| GET | `/api/batches/{code}/survival-status` |  |  | SurvivalStatusResponse | Tỷ lệ sống của lô, mốc biểu quyết và việc đang tạm dừng (WF3) |
| POST | `/api/admin/surplus-cases/{code}/resolve` |  | ResolveSurplusCaseRequest | SurplusAdminCaseResponse | Admin ghi nhận hướng xử lý hồ sơ phần dư (không ghi đè kết quả biểu quyết) |
| POST | `/api/batches/{code}/decisions` |  | ProposeDecisionRequest | DecisionResponse | Mở biểu quyết tập thể: thanh lý sớm hoặc bán phần dư (BR-182, BR-210, BR-211) |
| POST | `/api/decisions/{decisionNo}/votes` |  | CastVoteRequest | DecisionResponse | Nhà đầu tư biểu quyết, trọng số bằng vốn đã chốt |

## Contracts

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| DELETE | `/api/contracts/{id}/scan` |  |  | ContractResponse | Bỏ bản ký tay đang chờ đối chiếu, quay lại ký số: bên đã tải tự rút, hoặc Admin trả lại |
| GET | `/api/admin/batches/{code}/contracts` | Q, Page, PageSize |  | PagedResultOfContractSummary | Kho hợp đồng của một lô (admin xem / tải) theo trang; q tìm theo số hợp đồng, tên nhà đầu tư |
| GET | `/api/batches/{code}/contract-preview/content` |  |  | ContractPreviewContentResponse | Nội dung bản xem trước hợp đồng góp vốn của Lô P (mẫu và giá trị đã điền) để hiển thị giao diện xem trước trên web; không lưu gì |
| GET | `/api/batches/{code}/contract-preview` |  |  |  | Bản nháp hợp đồng góp vốn của Lô P (chưa có nhà đầu tư): người nuôi xem trước khi gửi duyệt, Admin xem khi duyệt, nhà đầu tư xem khi Lô đang gọi vốn; không lưu gì |
| GET | `/api/contracts/{id}/file` |  |  |  | Tải file PDF hiện hành của hợp đồng (bản cuối khi đã đủ chữ ký); mã băm được kiểm tra lại trước khi trả |
| GET | `/api/contracts/{id}` |  |  | ContractResponse | Thông tin hợp đồng + chữ ký; nhà đầu tư của khoản góp, hộ nuôi của lô hoặc admin |
| GET | `/api/me/contracts/paged` | Group, Q, Page, PageSize |  | ContractPage | Hợp đồng của tôi theo trang, chờ tôi ký trước, tìm bằng q; dùng cho web (ứng dụng mobile đọc danh sách không phân trang) |
| GET | `/api/me/contracts` |  |  | ContractSummary[] | Hợp đồng của các khoản góp của tôi (tab Hợp đồng trong cổng nhà đầu tư) |
| GET | `/api/operator/contracts/paged` | Group, Q, Page, PageSize |  | ContractPage | Hợp đồng các lô của hộ nuôi tôi theo trang, chờ tôi ký trước, tìm bằng q; dùng cho web |
| GET | `/api/operator/contracts` |  |  | ContractSummary[] | Hợp đồng các lô của hộ nuôi tôi: chờ ký trước |
| POST | `/api/contracts/{id}/offline-upload` |  | Record<string, unknown> [form] | ContractResponse | UC15 — Tải bản hợp đồng đã ký ngoài hệ thống (PDF ≤ 10 MB, confirmedBothSigned = true) → FullySigned, OfflineUpload |
| POST | `/api/contracts/{id}/scan/approve` |  | ApproveScanRequest | ContractResponse | Admin duyệt bản ký tay sau khi đối chiếu đủ chữ ký hai Bên (confirmedBothSigned = true) → FullySigned |
| POST | `/api/contracts/{id}/scan` |  | { file?: IFormFile } [form] | ContractResponse | Ký tay: nhà đầu tư hoặc chủ hộ nuôi tải bản quét PDF (≤ 10 MB); chờ Admin đối chiếu đủ chữ ký hai Bên rồi mới đủ chữ ký |
| POST | `/api/contracts/{id}/sign` |  |  | ContractResponse | UC14 — Ký phần của tôi: chủ hộ nuôi hoặc nhà đầu tư; đủ hai chữ ký → FullySigned. Lô ký trước trả sau: chủ hộ nuôi ký khi tiền đã về |
| POST | `/api/contributions/{id}/contract` |  |  | ContractResponse | UC14 — Lập hợp đồng từ mẫu đang hiệu lực cho khoản góp của tôi (201); đã có thì trả lại đúng hợp đồng đó (200) |

## CustomerResales

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/customer/resales/mine` |  |  | ResaleReceipt[] |  |
| GET | `/api/customer/resales` |  |  | ResalePack[] |  |
| POST | `/api/customer/resales/{code}` |  | ResalePurchase |  |  |

## Delivery

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/admin/crab-returns` |  |  | OverdueCrabReturnResponse[] | Chuyến có cua khách không nhận mà trại quá hạn xác nhận đã về |
| GET | `/api/admin/shipment-returns` |  |  | EscalatedReturnResponse[] | Yêu cầu trả cả chuyến mà trại quá hạn trả lời, chờ quản trị viên quyết |
| GET | `/api/admin/tranche-cancellations` |  |  | TrancheCancellationResponse[] | Trại xin huỷ đợt giao khi còn đủ cua, chờ quản trị viên duyệt |
| GET | `/api/batches/{code}/allocations` |  |  | AllocationResponse[] | Phân bổ hàng của Lô (BR-160) |
| GET | `/api/batches/{code}/delivery-tranches` |  |  | TrancheStatusResponse[] | Các đợt giao của Lô kèm số con đã phân bổ theo từng dòng |
| GET | `/api/preorders/{orderNo}/deliveries` |  |  | OrderDeliveriesResponse | Chuyến giao, nghiệm thu, hoá đơn và phần còn lại của một đơn |
| GET | `/api/shipments/{shipmentNo}/photos/{which}` |  |  |  | Xem ảnh của chuyến: arrival (tại điểm hẹn) hoặc return (cua chết, mất) |
| GET | `/api/shipments/{shipmentNo}/weight-report/excel` |  |  |  | Tải phiếu đối chiếu cân của chuyến dưới dạng Excel |
| GET | `/api/shipments/{shipmentNo}/weight-report` |  |  | ShipmentWeightReport | Phiếu đối chiếu cân của từng cá thể và từng quy cách trong chuyến |
| GET | `/api/shipments/{shipmentNo}` |  |  | ShipmentResponse | Xem chuyến giao hàng theo mã |
| POST | `/api/admin/delivery-tranches/{id}/cancel-decision` |  | ReturnDecisionRequest | OrderDeliveriesResponse | Quản trị viên duyệt huỷ đợt (hoàn cọc ngay) hoặc yêu cầu trại giao |
| POST | `/api/admin/shipments/{shipmentNo}/return-decision` |  | ReturnDecisionRequest | ShipmentResponse | Quản trị viên quyết yêu cầu trả cả chuyến: lỗi của trại thì hoàn cọc, không thì khách nhận hàng |
| POST | `/api/delivery-tranches/{id}/cancel` |  | CancelTrancheRequest | OrderDeliveriesResponse | Huỷ đợt chưa xuất vì thiếu cua, hoàn cọc của đợt ngay; còn đủ cua thì chuyển Quản trị viên duyệt (BR-160) |
| POST | `/api/delivery-tranches/{id}/late-cancel` |  |  | OrderDeliveriesResponse | Khách huỷ đợt vì trại trễ hẹn và nhận lại đủ cọc của đợt |
| POST | `/api/delivery-tranches/{id}/schedule/confirm` |  |  |  | Người nuôi chốt lại giờ giao đơn bao tiêu sau phân hạng, giữ đúng giờ đã hẹn |
| POST | `/api/delivery-tranches/{id}/schedule/reply` |  | ScheduleReplyRequest |  |  |
| POST | `/api/delivery-tranches/{id}/schedule` |  | ScheduleChangeRequest |  |  |
| POST | `/api/delivery-tranches/{id}/shipments` |  | CreateShipmentRequest | ShipmentResponse | Lập chuyến giao cho đợt; bù cua còn thiếu, cho phép thay cua cùng size hạng cao hơn; phát QR đơn |
| POST | `/api/shipments/{shipmentNo}/acceptance/confirm` |  |  | ShipmentResponse | Khách xác nhận nghiệm thu: tiền hàng, trừ cọc, phần còn lại qua VietQR; trả đủ mới giao cua và xuất hoá đơn (BR-166 – BR-171) |
| POST | `/api/shipments/{shipmentNo}/acceptance/refuse` |  | RefuseDeliveryRequest | ShipmentResponse | Khách từ chối nhận: mất cọc, cua trên chuyến quay về để bán lại (BR-169) |
| POST | `/api/shipments/{shipmentNo}/arrival-photo` |  | { Photo?: IFormFile } [form] | ShipmentResponse | Người nuôi báo đã tới điểm hẹn kèm ảnh; có ảnh thì khách không huỷ đợt vì trễ được nữa |
| POST | `/api/shipments/{shipmentNo}/arrive` |  |  | ShipmentResponse | Người nuôi báo xe đã tới điểm hẹn; sau bước này mới cân lần hai |
| POST | `/api/shipments/{shipmentNo}/buyer-receipt/reply` |  | ShipmentReplyRequest | ShipmentResponse |  |
| POST | `/api/shipments/{shipmentNo}/buyer-receipt` |  | BuyerReceiptRequest | ShipmentResponse |  |
| POST | `/api/shipments/{shipmentNo}/debt-payment` |  |  | ShipmentResponse | Người mua lấy mã chuyển khoản mới để trả khoản còn nợ của chuyến đã nhận, khi đơn đã mất cọc và Lô chưa công bố quyết toán |
| POST | `/api/shipments/{shipmentNo}/dispatch` |  | DispatchRequest | ShipmentResponse | Xuất hàng, cân lần một theo từng dòng (BR-164) |
| POST | `/api/shipments/{shipmentNo}/excluded-crabs/resolve` |  | ResolveExcludedCrabsRequest | ShipmentResponse | Người nuôi đối soát cua bị trả hoặc thiếu sau khi chốt chuyến: về lại trại (Returned) hoặc chết/mất khi vận chuyển (Lost) |
| POST | `/api/shipments/{shipmentNo}/handover/take-back` |  |  | ShipmentResponse | Quá hạn trả tiền tại điểm hẹn: người nuôi mang cua về, khách mất cọc |
| POST | `/api/shipments/{shipmentNo}/handover/wait` |  |  | ShipmentResponse | Khách chưa trả tiền tại điểm hẹn: người nuôi chờ thêm một lượt |
| POST | `/api/shipments/{shipmentNo}/receipt` |  | ReceiptRequest | ShipmentResponse | Ghi cân lần hai khi nhận và lập biên bản nghiệm thu chờ khách xác nhận (BR-165) |
| POST | `/api/shipments/{shipmentNo}/return-photo` |  | { Photo?: IFormFile } [form] | ShipmentResponse | Ảnh cua chết hoặc mất khi trại đối soát cua khách không nhận |
| POST | `/api/shipments/{shipmentNo}/reweigh` |  | ReweighRequest |  |  |
| POST | `/api/shipments/{shipmentNo}/shortage/reply` |  | ShipmentReplyRequest | ShipmentResponse |  |

## DevPayments

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| POST | `/api/dev/payments/simulate` |  | SimulatePaymentRequest | WebhookResult | Công cụ demo — giả lập ngân hàng báo có cho một mã đối chiếu (để trống amount thì chuyển đúng số tiền yêu cầu) |

## DevSettlements

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| POST | `/api/dev/settlements/{id}/end-feedback-window` |  |  | SettlementResponse | Công cụ demo — kết thúc hạn góp ý ngay (dời mốc công bố về quá khứ, giữ cửa sổ ≥ 7 ngày) để duyệt được |

## DeviceManagement

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/admin/devices` | OperatorId, Type, Status, Q, Page, PageSize |  | DevicePage | Thiết bị đã đăng ký theo trang, lọc theo trại, loại, trạng thái; q tìm theo mã thiết bị, tên trại |
| GET | `/api/batches/{code}/device-images/paged` | slotCode, Page, PageSize |  | PagedResultOfDeviceImageResponse | Phân trang ảnh thiết bị theo lô |
| GET | `/api/batches/{code}/device-images` | slotCode |  | DeviceImageResponse[] | Liệt kê ảnh thiết bị theo lô |
| GET | `/api/batches/{code}/water-readings` | from, to |  | WaterReadingResponse[] | Chỉ số nước của đợt lưu nuôi, chỉ để vẽ biểu đồ (BR-115) |
| GET | `/api/device-images/{id}/file` |  |  |  | Tải tệp ảnh do thiết bị gửi |
| GET | `/api/operators/me/devices` |  |  | DeviceResponse[] | Liệt kê thiết bị của hộ nuôi |
| GET | `/api/operators/me/slots/{slotCode}/device-images` | since |  | DeviceImageResponse[] | Liệt kê ảnh gần nhất của hộp do thiết bị của hộ nuôi chụp |
| POST | `/api/admin/devices/{code}/reissue-pairing-code` |  |  | PairingCodeIssuedResponse | Cấp lại mã ghép nối mới cho camera chạy dàn đang chờ gắn |
| POST | `/api/admin/devices/{code}/remove` |  |  | DeviceResponse | Gỡ thiết bị |
| POST | `/api/admin/devices/{code}/rotate-key` |  |  |  | Đổi khóa xác thực của thiết bị |
| POST | `/api/admin/devices/{code}/unpair` |  | UnpairRailCameraRequest | null | PairingCodeIssuedResponse | Admin gỡ camera chạy dàn khỏi dàn hiện tại và cấp mã ghép nối mới |
| POST | `/api/admin/devices` |  | RegisterDeviceRequest | DeviceRegisteredResponse | Admin đăng ký thiết bị với mã, loại, phạm vi; khoá thiết bị chỉ trả về một lần (BR-116, BR-230) |
| POST | `/api/devices/{code}/calibrations` |  | ManualCalibrationRequest | DeviceResponse | Ghi hiệu chuẩn tay (quả cân chuẩn, dung dịch chuẩn) vào nhật ký kiểm toán (BR-225) |
| POST | `/api/devices/{code}/commands` |  | DeviceCommandRequest | DeviceCommandResponse | Lệnh cho camera chạy dàn: quét dàn, quét một hộp khi có cảnh báo, về chỗ đỗ |
| POST | `/api/operators/me/devices/pair` |  | PairRailCameraRequest | DeviceResponse | Hộ nuôi nhập mã ghép nối để gắn camera chạy dàn vào một dàn đúng số tầng × số cột |
| PUT | `/api/devices/{code}/schedule` |  | UpdateDeviceScheduleRequest | DeviceResponse | Cập nhật lịch quét cả dàn tự động hằng ngày cho camera chạy dàn |

## Devices

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/devices/{code}/commands` |  |  | DeviceCommandResponse[] | Lấy danh sách lệnh dành cho thiết bị |
| GET | `/api/devices/{code}/open-session` |  |  | OpenSessionResponse | Tra cứu phiên đo đang mở của thiết bị |
| POST | `/api/devices/calibration` |  | CalibrationMessage | IngestAccepted | Gửi kết quả hiệu chuẩn thiết bị |
| POST | `/api/devices/commands/{id}/ack` | deviceCode |  |  | Xác nhận lệnh thiết bị |
| POST | `/api/devices/heartbeat` |  | HeartbeatMessage | HeartbeatResponse | Ghi nhận tín hiệu kết nối từ thiết bị |
| POST | `/api/devices/ingest/box-images` |  | { meta?: string image?: IFormFile } [form] | IngestAccepted | Gửi ảnh hộp nuôi từ thiết bị |
| POST | `/api/devices/ingest/measurements` |  | { meta?: string white?: IFormFile red?: IFormFile } [form] | IngestAccepted | Gửi kết quả đo từ trạm |
| POST | `/api/devices/ingest/water-readings` |  | WaterReadingMessage | IngestAccepted | Gửi số đo chất lượng nước |

## DirectSales

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/batches/{code}/direct-sales` |  |  | DirectSaleResponse[] | Xem các đơn bán trực tiếp của lô |
| GET | `/api/batches/{code}/sellable-crabs` |  |  | SellableCrab[] | Cua đã duyệt hạng còn trong tồn, chưa phân bổ |
| GET | `/api/batches/{code}/selling-permissions` |  |  | SellingPermissionSummary | Quyền mở bán hiện tại của Lô (bao tiêu / sỉ) |
| GET | `/api/direct-sales/{orderNo}` |  |  | DirectSaleResponse | Xem chi tiết đơn bán trực tiếp |
| POST | `/api/admin/direct-sales/{orderNo}/cancel` |  | CancelDirectSaleRequest | DirectSaleResponse | Admin đóng đơn bán trực tiếp cũ còn chưa thu tiền |
| POST | `/api/admin/direct-sales/{orderNo}/reconcile` |  | AdminReconcileDirectSaleRequest | DirectSaleResponse | Admin đối soát hoá đơn bán ngoài bị lệch tiền hoặc chờ kiểm chứng |

## Disbursements

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/admin/tranches` | Status, Q, Page, PageSize |  | TranchePage | Đợt giải ngân cho admin theo trang, tìm bằng q; mặc định các đợt đang chờ (Requested, NeedsExplanation) |
| GET | `/api/operator/tranches` | batchCode |  | TrancheResponse[] | Các đợt giải ngân của lô thuộc hộ nuôi tôi, kèm lý do chưa xin được; batchCode để chỉ lấy một lô |
| POST | `/api/admin/tranches/{id}/block` |  | TrancheDecisionRequest | TrancheResponse | Dừng chi đợt này |
| POST | `/api/admin/tranches/{id}/need-explanation` |  | TrancheDecisionRequest | TrancheResponse | Yêu cầu người nuôi giải trình trong 72 giờ (TL-03 §6.4) |
| POST | `/api/admin/tranches/{id}/release` |  |  | TrancheResponse | Duyệt giải ngân → lệnh chi Disbursement (Created) tới tài khoản nhận tiền của hộ nuôi |
| POST | `/api/batches/{code}/tranches/{no}/request` |  | TrancheRequestPayload | null | TrancheResponse | UC18 — Chủ hộ nuôi xin giải ngân đợt no; điều kiện mốc chưa đạt → 422 tranche.not_eligible |

## Distributions

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/batches/{batchCode}/distributions` |  |  | DistributionResponse[] | Cua còn lại đã chia cho nhà đầu tư của Lô (trại, Admin) |
| GET | `/api/distributions/{orderNo}/photos/{which}` |  |  |  | Ảnh tại điểm giao: handover, missed-1, missed-2 |
| GET | `/api/me/distributions` |  |  | DistributionResponse[] | Phần cua được chia của nhà đầu tư đang đăng nhập |
| POST | `/api/admin/distributions/{orderNo}/confirm-received` |  |  | DistributionResponse | Admin xác nhận nhà đầu tư đã nhận phần cua đang bị báo chưa nhận |
| POST | `/api/admin/distributions/{orderNo}/uphold-not-received` |  |  | DistributionResponse | Admin kết luận nhà đầu tư chưa nhận được: trại đền bằng tiền |
| POST | `/api/distributions/{orderNo}/compensation` |  |  | DistributionResponse | Trại lấy mã chuyển khoản đền mới khi mã cũ hết hạn |
| POST | `/api/distributions/{orderNo}/hand-over` |  | { Photo?: IFormFile } | DistributionResponse | Trại ghi đã giao phần cua được chia, kèm ảnh tại điểm giao |
| POST | `/api/distributions/{orderNo}/method` |  | DistributionMethodRequest | DistributionResponse | Nhà đầu tư chọn cách nhận cua được chia: tới trại, giao tận nơi hoặc người khác lấy thay |
| POST | `/api/distributions/{orderNo}/missed` |  | { Photo?: IFormFile } | DistributionResponse | Trại tới điểm giao mà không ai nhận, kèm ảnh tại chỗ |
| POST | `/api/distributions/{orderNo}/not-received` |  | DistributionNotReceivedRequest | DistributionResponse | Nhà đầu tư báo chưa nhận được phần cua (trong hạn) |
| POST | `/api/distributions/{orderNo}/propose` |  | DistributionTimeRequest | DistributionResponse | Trại báo giờ giao phần cua được chia |
| POST | `/api/distributions/{orderNo}/received` |  |  | DistributionResponse | Nhà đầu tư xác nhận đã nhận phần cua được chia |
| POST | `/api/distributions/{orderNo}/reschedule` |  | DistributionTimeRequest | DistributionResponse | Nhà đầu tư đổi giờ nhận cua được chia (một lần) |
| POST | `/api/distributions/{orderNo}/top-up` |  |  | DistributionResponse | Nhà đầu tư lấy mã mới cho khoản trả thêm đã hết hạn |

## Evidence

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| POST | `/api/evidence` |  | { BatchCode?: string SlotCode?: string TagCode?: string SlotEventType?: string GoodsReceiptNo?: string CrabCode?: string ParentEvidenceId?: number CapturedAt?: string Latitude?: number Longitude?: number CaptureRequestId?: number Image?: IFormFile } [form] | EvidenceResponse | Tải lên ảnh minh chứng |

## EvidenceExplanations

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/operators/me/evidence/{id}/image` |  |  |  | Xem ảnh minh chứng cần giải trình |
| GET | `/api/operators/me/evidence/{id}` |  |  | OperatorEvidenceItem | Xem chi tiết hồ sơ giải trình |
| GET | `/api/operators/me/evidence` | Status, From, To, Q, Page, PageSize |  | PagedResultOfOperatorEvidenceItem | Liệt kê hồ sơ giải trình minh chứng |
| POST | `/api/evidence/{id}/explanation` |  | EvidenceExplanationRequest | OperatorEvidenceItem | Gửi giải trình của hộ nuôi |

## EvidenceReview

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/review/evidence/{id}/image` |  |  |  | Xem ảnh phục vụ thẩm định |
| GET | `/api/review/evidence/{id}` |  |  | ReviewEvidenceDetail | Xem hồ sơ thẩm định minh chứng |
| GET | `/api/review/evidence` | Status, From, To, Q, Page, PageSize |  | PagedResultOfReviewEvidenceSummary | Liệt kê minh chứng cần thẩm định |
| POST | `/api/review/evidence/{id}/verdict` |  | EvidenceVerdictRequest | ReviewEvidenceDetail | Ghi nhận kết quả thẩm định minh chứng |

## FarmVisit

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/batches/{code}/mid-cycle-visit` |  |  | FarmVisitResponse | Lịch QC thăm trại đã được xác nhận, dành cho hộ nuôi của Lô (BR-233) |

## Funding

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| DELETE | `/api/contributions/{id}` |  |  |  | Huỷ khoản đang giữ chỗ (chưa thanh toán) |
| GET | `/api/funding/batches/{code}` |  |  | FundingBatchResponse | Số liệu gọi vốn của một lô + điều kiện của tôi + khoản tôi đang giữ chỗ |
| GET | `/api/funding/batches` |  |  | FundingBatchSummary[] | Các lô đang mở gọi vốn |
| GET | `/api/me/contributions` |  |  | ContributionResponse[] | Các khoản góp của tôi |
| GET | `/api/risk-disclosures/active` |  |  | RiskDisclosureResponse | UC11 — Bản công bố rủi ro đang hiệu lực (kèm thời điểm tôi đã xác nhận, nếu có) |
| POST | `/api/batches/{code}/contributions` |  | ReserveContributionRequest | ContributionResponse | UC10 — Giữ chỗ góp vốn: cần đã eKYC + đã xác nhận rủi ro; không vượt max_capital |
| POST | `/api/contributions/{id}/payment-requests` |  |  | PaymentRequestResponse | UC12 — Mã VietQR cho khoản đang giữ chỗ; gọi lại khi mã còn hạn thì trả đúng mã đó (200), không sinh mã mới |
| POST | `/api/contributions/{id}/withdraw` |  |  |  | Rút lại khoản đã chuyển tiền mà người nuôi chưa ký sau 24 giờ; lập lệnh hoàn đủ 100% |
| POST | `/api/risk-acknowledgements` |  | AcknowledgeRiskRequest | RiskAcknowledgementResponse | UC11 — Xác nhận đã đọc hết bản công bố rủi ro (scrolledToEnd phải là true) |

## FundingAdmin

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/admin/funding/batches` | Stage, Q, Page, PageSize |  | AdminFundingPage | Vốn vào theo lô, phân trang: đã giữ chỗ / đã xác nhận / mục tiêu, trạng thái chốt vốn, số lệnh hoàn; tìm bằng q, lọc bằng stage |
| POST | `/api/admin/funding/close-due` |  |  | FundingCloseResult | Chạy ngay việc của job chốt vốn (job tự chạy mỗi phút): hết hạn giữ chỗ, chốt hoặc huỷ các lô tới hạn, tự gửi lệnh hoàn của lô không mở |

## Grading

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/batches/{code}/grade-decisions` | status |  | GradeDecisionResponse[] | Quyết định phân hạng hiện hành của Lô, lọc theo trạng thái |
| GET | `/api/batches/{code}/grading` |  |  | BatchGradingSummary | Tổng hợp phân hạng của Lô |
| GET | `/api/crab-units/{crabCode}/grade-decisions` |  |  | GradeDecisionResponse[] | Lịch sử quyết định phân hạng của một con cua (BR-157) |
| GET | `/api/grade-decisions/{decisionNo}/photo` |  |  |  | Xem ảnh của quyết định phân hạng |
| GET | `/api/grade-decisions/{decisionNo}` |  |  | GradeDecisionResponse | Xem quyết định phân hạng theo mã |
| GET | `/api/measurement-sessions/{sessionNo}/images/{kind}` |  |  |  | Ảnh lượt đo: white (đèn trắng) hoặc red (soi đỏ) |
| GET | `/api/measurement-sessions/{sessionNo}/measurements` |  |  | SessionMeasurementsResponse | Số đo, kết quả AI và quyết định hiện hành của lượt đo |
| POST | `/api/admin/batches/{code}/grading-qc` |  |  | BatchGradingSummary | Phân công ngẫu nhiên Nhân viên kiểm phẩm cân phân hạng Lô khi chưa có người (BR-017); đã có thì giữ nguyên |
| POST | `/api/grade-decisions/{decisionNo}/approve` |  | ApproveDecisionRequest | GradeDecisionResponse | Nhân viên kiểm phẩm duyệt hạng cuối sau kiểm cảm quan (BR-155) |
| POST | `/api/grade-decisions/{decisionNo}/confirm-hold` |  |  | GradeDecisionResponse | Xác nhận kết quả kiểm tra lại đối với cua tạm giữ |
| POST | `/api/grade-decisions/{decisionNo}/hold` |  | HoldDecisionRequest | GradeDecisionResponse | Giữ lại để kiểm thêm; cần Nhân viên kiểm phẩm thứ hai xác nhận (BR-017) |
| POST | `/api/grade-decisions/{decisionNo}/reject` |  | { LiveStatus?: string FoodSafety?: string Reason?: string Photo?: IFormFile } [form] | GradeDecisionResponse | Loại bỏ cua chết, yếu nặng hoặc không an toàn, kèm ảnh chụp trong app (BR-156) |
| POST | `/api/grade-decisions/{decisionNo}/revise` |  | { FinalSize?: string WeightG?: number CarapaceLengthCm?: number FinalGrade?: string RoeAssessment?: string Reason?: string Photo?: IFormFile } [form] | GradeDecisionResponse | Đổi size hoặc hạng cuối: tạo phiên bản quyết định mới kèm ảnh và lý do (BR-157) |
| POST | `/api/measurement-sessions/{sessionNo}/process` |  |  | SessionMeasurementsResponse | Chạy lại xử lý lượt đo đã nhận bản tin của trạm mà chưa có số đo |
| POST | `/api/measurement-sessions/{sessionNo}/values` |  | MeasurementValuesRequest | SessionMeasurementsResponse | Nhập số đo tay: cân tay và thước kẹp (lượt đo Manual) hoặc thước kẹp khi ảnh lỗi, AI không chắc (BR-226) |

## GradingStandards

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/admin/grade-rule-sets` |  |  | GradingStandardResponse[] | Liệt kê các bộ quy tắc phân hạng |
| GET | `/api/grading/standards` | includeRetired |  | GradingStandardResponse[] | Chuẩn phân hạng và bộ quy tắc đang áp dụng (chuẩn nội bộ tham chiếu, không phải chứng nhận); includeRetired=true thêm bộ đã ngừng áp dụng |
| POST | `/api/admin/grade-rule-sets/{id}/activate` |  |  | GradeRuleSetResponse | Áp dụng bản nháp; bộ cũ chuyển Retired, Lô đã duyệt vẫn dùng bộ cũ (BR-038) |
| POST | `/api/admin/grade-rule-sets` |  | CreateRuleSetRequest | GradeRuleSetResponse | Tạo bản nháp bộ quy tắc mới (chép bộ đang áp dụng nếu không gửi quy tắc) |
| PUT | `/api/admin/grade-rule-sets/{id}/rules` |  | ReplaceRulesRequest | GradeRuleSetResponse | Cập nhật quy tắc trong bộ phân hạng |

## HarvestQc

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/admin/harvest-incidents` | Filter, BatchCode, Kind, Q, Page, PageSize |  | PagedResultOfAdminHarvestIncident | Sự cố buổi thu hoạch theo trang: filter là việc cần làm (mặc định đang mở), batchCode để chỉ lấy một Lô, tìm bằng q |
| GET | `/api/batches/{batchCode}/harvest-visit` |  |  | HarvestVisitView | Lịch QC thu hoạch của Lô, quyền thao tác của người xem và sự cố đang mở |
| GET | `/api/harvest-incidents/{id}/photo` | which |  |  | Ảnh hộp trống (which=report) hoặc ảnh giải trình (which=explanation) |
| POST | `/api/admin/batches/{batchCode}/grading-qc/replace` |  | HarvestReplaceQcRequest | HarvestVisitView | Đổi người kiểm của buổi thu hoạch, bắt buộc có lý do và phân công đang thấy |
| POST | `/api/admin/batches/{batchCode}/grading/pause` |  | HarvestPauseRequest | HarvestVisitView | Admin tạm khoá buổi kiểm sau khi xác minh có gián đoạn |
| POST | `/api/admin/batches/{batchCode}/harvest-visit/reschedule` |  | HarvestRescheduleRequest | HarvestVisitView | Dời lịch buổi thu hoạch và mời lại người kiểm |
| POST | `/api/admin/harvest-incidents/{id}/resolve` |  | HarvestResolveRequest | HarvestIncidentView | Admin xử lý một sự cố buổi thu hoạch |
| POST | `/api/batches/{batchCode}/harvest-incidents` |  | HarvestReportRequest | HarvestIncidentView | Báo sự cố buổi thu hoạch: người kiểm chưa đến, gián đoạn, xin đổi lịch, trại chưa sẵn sàng |
| POST | `/api/harvest-incidents/{id}/explanation` |  | { Choice?: string Note?: string Photo?: IFormFile } [form] | HarvestIncidentView | Người nuôi giải trình sự cố hộp trống |
| POST | `/api/qc/batches/{batchCode}/grading/pause` |  | HarvestPauseRequest | HarvestVisitView | Người kiểm tạm dừng buổi kiểm hoặc xin bàn giao |
| POST | `/api/qc/batches/{batchCode}/grading/resume` |  |  | HarvestVisitView | Người kiểm đang được phân tiếp tục buổi kiểm đang tạm dừng |
| POST | `/api/qc/batches/{batchCode}/harvest-incidents/missing-crab` |  | { CrabCode?: string SlotCode?: string Note?: string Photo?: IFormFile } [form] | HarvestIncidentView | Người kiểm báo không tìm thấy cua trong hộp, kèm ảnh |
| POST | `/api/qc/harvest-assignments/{id}/respond` |  | HarvestRespondRequest | HarvestVisitView | Nhân viên kiểm phẩm nhận, từ chối hoặc trả lại lịch kiểm thu hoạch |

## HarvestSchedule

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/admin/holding-extensions` | Status, From, To, Q, Page, PageSize |  | PagedResultOfHoldingExtensionResponse | Admin xem các đề nghị gia hạn lưu nuôi theo trang; q tìm theo mã Lô, tên Lô, tên trại |
| GET | `/api/batches/{code}/harvest-notice` |  |  | HarvestNoticeResponse | Thay đổi lịch thu hoạch đáng báo cho khách đặt trước và nhà đầu tư (sớm, gia hạn, quá hạn) |
| GET | `/api/batches/{code}/harvest-window` |  |  | HarvestWindowResponse | Cửa sổ thu hoạch của Lô lưu nuôi: ngày đến hạn, sớm nhất, tối đa và đề nghị gia hạn |
| POST | `/api/admin/holding-extensions/{id}/decision` |  | HoldingExtensionDecisionRequest | HoldingExtensionResponse | Admin duyệt hoặc từ chối đề nghị gia hạn lưu nuôi |
| POST | `/api/batches/{code}/holding/extension` |  | HoldingExtensionRequest | HoldingExtensionResponse | Người nuôi xin gia hạn lưu nuôi (mỗi Lô được duyệt một lần, không vượt số ngày nuôi tối đa) |

## Health

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/health/live` |  |  |  | Kiểm tra API đang hoạt động |
| GET | `/api/health/ready` |  |  |  | Kiểm tra trạng thái sẵn sàng của dịch vụ |
| GET | `/api/health/version` |  |  |  | Xem phiên bản API |

## Holding

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/batches/{code}/boxes` |  |  | BoxStateResponse[] | Liệt kê hộp nuôi phục vụ tiếp nhận cua |
| GET | `/api/batches/{code}/crab-units` | status |  | CrabUnitResponse[] | Liệt kê cua trong lô |
| GET | `/api/batches/{code}/holding` |  |  | HoldingResponse | Xem tình trạng lưu giữ cua của lô |
| GET | `/api/crab-units/{crabCode}` |  |  | CrabUnitResponse | Chi tiết một con cua: lô nguồn, các hộp đã ở, sự kiện tồn (BR-102, BR-142) |
| POST | `/api/batches/{code}/box-assignments` |  | BoxRequest | CrabUnitResponse | Xếp con cua vào hộp trống kèm ảnh hộp; thả bù thay con đã chết (BR-106…108, BR-120) |
| POST | `/api/crab-units/{crabCode}/events` |  | CrabEventRequest | CrabUnitResponse | Ghi sự kiện của một con: chết (kèm ảnh), lột xác, ăn khác thường, kiểm tra |
| POST | `/api/crab-units/{crabCode}/move` |  | MoveRequest | CrabUnitResponse | Chuyển cua sang vị trí lưu giữ khác |
| POST | `/api/crab-units/{crabCode}/stocking-photo` |  | ConfirmStockingPhotoRequest | CrabUnitResponse | Xác nhận ảnh thả hộp cho con cua đã xếp hộp chưa có ảnh (ví dụ ảnh camera chưa nhận diện được AI) |

## Inbox

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/me/inbox/pulse` |  |  | InboxPulse | Thông báo mới nhất và số chưa đọc; màn hình gọi mỗi 10 giây |
| GET | `/api/me/inbox` | before, take |  | InboxPage | Danh sách thông báo của tôi, mới nhất trước; before = id nhỏ nhất đang có để tải tiếp |
| POST | `/api/me/inbox/read` |  | InboxReadRequest |  | Đánh dấu đã đọc một thông báo hoặc mọi thông báo tới một mốc |

## IncomingGradeAi

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/goods-receipts/{receiptNo}/gradeai/{sessionNo}/images/{kind}` |  |  |  |  |
| GET | `/api/goods-receipts/{receiptNo}/gradeai` |  |  | IncomingAssessmentsResponse |  |

## IntakeExceptions

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/admin/intake-exceptions` | Status, From, To, Q, Page, PageSize |  | PagedResultOfIntakeExceptionResponse | Hàng chờ Admin duyệt hồ sơ ngoại lệ thiếu ảnh thả, theo trang; tìm bằng q, status=All để xem mọi trạng thái |
| GET | `/api/batches/{code}/intake-exceptions` |  |  | IntakeExceptionResponse[] | Danh sách hồ sơ ngoại lệ thiếu ảnh thả của một Lô |
| POST | `/api/admin/intake-exceptions/{id}/review` |  | ReviewIntakeExceptionRequest | IntakeExceptionResponse | Admin độc lập duyệt hoặc từ chối hồ sơ ngoại lệ thiếu ảnh thả |
| POST | `/api/crab-units/{crabCode}/intake-exceptions` |  | CreateIntakeExceptionRequest | IntakeExceptionResponse | Chủ trại nộp hồ sơ ngoại lệ thiếu ảnh thả cho đúng một mã cua đã nghiệm thu và chết trước khi có ảnh thả |

## KycHandoffs

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/me/kyc/handoffs/{id}` |  |  | KycHandoffStatusResponse |  |
| POST | `/api/me/kyc/handoffs/claim` |  | KycHandoffClaimRequest | KycHandoffStatusResponse |  |
| POST | `/api/me/kyc/handoffs/{id}/cancel` |  |  | KycHandoffStatusResponse |  |
| POST | `/api/me/kyc/handoffs` |  |  | KycHandoffCreatedResponse |  |

## MeasurementSessions

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/batches/{code}/measurement-sessions` | Page, PageSize, search, status, stationCode |  | PagedResultOfSessionResponse |  |
| GET | `/api/measurement-sessions/{sessionNo}` |  |  | SessionResponse | Xem phiên đo theo mã |
| POST | `/api/batches/{code}/gradeai-labels` |  | GradeAiLabelsRequest | GradeAiLabelsResponse | Gắn số cua theo lô cho trạm GradeAI |
| POST | `/api/batches/{code}/start-harvest` |  | StartHarvestRequest | null |  | Bắt đầu thu hoạch: Lô chuyển Harvesting, từng con được đưa qua trạm đo (BR-150) |
| POST | `/api/measurement-sessions/{sessionNo}/cancel` |  |  | SessionResponse | Hủy phiên đo |
| POST | `/api/measurement-sessions/{sessionNo}/remeasure` |  | RemeasureSessionRequest | SessionResponse | Mở lượt cân lại cùng mã cua, giữ nguyên kết quả và ảnh của lượt cũ |
| POST | `/api/measurement-sessions` |  | OpenSessionRequest | SessionResponse | Mở lượt đo với mã cua trước khi đặt cua vào trạm (BR-224) |

## MyParty

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| DELETE | `/api/me/party/documents/{documentId}` |  |  |  | Gỡ tài liệu khỏi hồ sơ |
| DELETE | `/api/me/related-parties/{id}` |  |  |  | Gỡ bên liên quan |
| DELETE | `/api/me/sites/{siteId}` |  |  |  | Xóa địa điểm hoạt động |
| GET | `/api/me/party/documents/{documentId}/file` |  |  |  | Tải tài liệu trong hồ sơ đối tác |
| GET | `/api/me/party/documents` |  |  | PartyDocumentResponse[] | Giấy tờ pháp lý tôi đã gửi để Admin xác minh (đối tác tổ chức) |
| GET | `/api/me/party` |  |  | PartyResponse | Hồ sơ đối tác của tôi, các vai trò và địa điểm |
| GET | `/api/me/related-parties` |  |  | RelatedPartyResponse[] | Bên liên quan của người nuôi (BR-008) |
| GET | `/api/me/sites` | siteType |  | PartySiteResponse[] | Địa điểm của tôi: trại, trạm kiểm phẩm, kho, địa chỉ giao |
| POST | `/api/me/party/documents` |  | { DocType?: string Note?: string File?: IFormFile } [form] | PartyDocumentResponse | Gửi tệp giấy tờ pháp lý; đối tác chưa xác minh chuyển sang chờ Admin xem (BR-009) |
| POST | `/api/me/related-parties` |  | RelatedPartyRequest | RelatedPartyResponse | Khai báo bên liên quan |
| POST | `/api/me/sites` |  | SiteRequest | PartySiteResponse | Thêm địa điểm hoạt động |
| PUT | `/api/me/party` |  | UpdatePartyRequest | PartyResponse | Sửa hồ sơ đối tác; đổi tên pháp lý thì phải xác minh lại |
| PUT | `/api/me/sites/{siteId}` |  | SiteRequest | PartySiteResponse | Cập nhật địa điểm hoạt động |

## Notifications

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/me/notifications` | After, Until, Page, PageSize |  | NotificationPage | Xem danh sách thông báo của tôi |

## OfftakeShortage

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/batches/{batchCode}/shortages` |  |  | ShortageResponseDto[] | Danh sách yêu cầu phản hồi thiếu size của một Lô |
| GET | `/api/preorders/{orderNo}/shortages` |  |  | ShortageResponseDto[] | Danh sách yêu cầu phản hồi thiếu size 24 giờ của đơn bao tiêu (Việc 3A) |
| POST | `/api/preorders/{orderNo}/shortages/{shortageId}/respond` |  | ShortageRespondRequest | ShortageResponseDto | Nhà đầu tư chọn nhận phần có hoặc huỷ dòng bị thiếu (Việc 3A) |

## OperatorDashboard

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/operators/me/dashboard` | From, To, BatchCode |  | OperatorDashboardResponse | Xem số liệu hoạt động của hộ nuôi |

## Operators

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| DELETE | `/api/operators/me/farm-photos/{photoId}` |  |  |  |  |
| GET | `/api/operators/me/farm-photo` |  |  |  |  |
| GET | `/api/operators/me/farm-photos/{photoId}` |  |  |  |  |
| GET | `/api/operators/me/members` |  |  | OperatorMemberResponse[] | Liệt kê thành viên hộ nuôi |
| GET | `/api/operators/me` |  |  | OperatorResponse | Xem hồ sơ hộ nuôi của tôi |
| POST | `/api/operators/me/appeal` |  | OperatorDecisionRequest | OperatorResponse | Gửi kháng nghị khi hộ nuôi bị tạm dừng |
| POST | `/api/operators/me/farm-photo` |  | { file?: IFormFile } [form] |  |  |
| POST | `/api/operators/me/farm-photos` |  | { file?: IFormFile } [form] | OperatorFarmPhotoResponse |  |
| POST | `/api/operators/me/submit` |  |  | OperatorResponse | UC04 — Gửi hồ sơ hộ nuôi xét duyệt |
| POST | `/api/operators` |  | OperatorProfileRequest | OperatorResponse | UC04 — Tạo hồ sơ hộ nuôi nháp |
| PUT | `/api/operators/me` |  | OperatorProfileRequest | OperatorResponse | Cập nhật hồ sơ hộ nuôi |

## OrderTrace

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/trace/orders/{traceCode}` |  |  | OrderTraceResponse | Quét QR đơn: Lô, trại, vùng xuất xứ, ngày thu của lô nguồn, quy cách đã duyệt; không có thông tin cá nhân |

## Parameters

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/admin/parameters` | history |  | ParameterValueResponse[] | Tham số nền tảng đang hiệu lực (BR-217); history=true để xem cả giá trị cũ |
| GET | `/api/parameters` |  |  | Record<string, number> | Tham số nền tảng web và mobile cần hiển thị |
| POST | `/api/admin/parameters` |  | ParameterChangeRequest | ParameterValueResponse | Đặt giá trị mới cho một tham số, có ngày hiệu lực (BR-218) |

## Parties

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/parties/directory` | roleType, search |  | PartySummaryResponse[] | Tra cứu nhà cung cấp hoặc bên cam kết thu mua đã xác minh |
| POST | `/api/parties/external` |  | ExternalPartyRequest | PartyResponse | Người nuôi đề nghị thêm nhà cung cấp hoặc bên cam kết thu mua, chờ Admin xác minh (BR-016) |

## PaymentProfiles

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| DELETE | `/api/me/addresses/{id}` |  |  |  | Xóa địa chỉ giao hàng |
| GET | `/api/me/addresses/{id}` |  |  | AddressResponse | Xem một địa chỉ giao hàng |
| GET | `/api/me/addresses` |  |  | AddressResponse[] | Liệt kê địa chỉ giao hàng của tôi |
| GET | `/api/me/payout-account` | ownerType |  | PayoutProfileResponse | Xem tài khoản nhận tiền của tôi |
| POST | `/api/me/addresses` |  | AddressRequest | AddressResponse | Thêm địa chỉ giao hàng |
| PUT | `/api/me/addresses/{id}` |  | AddressRequest | AddressResponse | Cập nhật địa chỉ giao hàng |
| PUT | `/api/me/payout-account` | ownerType | PayoutAccountRequest | PayoutProfileResponse | Lưu tài khoản nhận tiền |

## PaymentWebhook

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| POST | `/api/webhooks/payment-provider` |  |  | WebhookResult | TH-06 — Trung gian thanh toán báo có một giao dịch vào tài khoản lô; idempotent theo providerTxnId, chữ ký HMAC-SHA256 ở header X-Signature |
| POST | `/api/webhooks/payout-result` |  |  | PayoutWebhookResult | Trung gian thanh toán báo kết quả một lệnh chi đã gửi (Succeeded hoặc Failed); idempotent theo providerTxnId, chữ ký HMAC-SHA256 ở header X-Signature |

## Payments

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/payment-requests/{id}` |  |  | PaymentRequestResponse | UC12 — Một yêu cầu chuyển khoản của tôi: trạng thái, và mã QR khi còn chờ thanh toán (màn hình hỏi lại vài giây một lần để biết tiền đã về) |

## Portfolio

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/investor/portfolio/{batchCode}` |  |  | PortfolioDetail | Xem chi tiết khoản đầu tư trong danh mục |
| GET | `/api/investor/portfolio` | Status, Q, Page, PageSize |  | PortfolioPage | Xem danh mục đầu tư của tôi |

## PortfolioOverview

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/investor/portfolio/{batchCode}/overview` |  |  | PortfolioOverview | Toàn cảnh một Lô tôi đã góp: gọi vốn, mua cua, nuôi, phân hạng, bán, thu và chi |

## PreorderQueries

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/batches/{code}/availability` |  |  | AvailabilityResponse | Số con còn đặt trước được của Lô, chung và theo quy cách (BR-055, BR-089) |
| GET | `/api/batches/{code}/delivery-area` | siteId |  | DeliveryAreaResponse | Kiểm tra địa chỉ giao có nằm trong bán kính giao của Lô và có cần cam kết giao xa không |
| GET | `/api/operators/me/preorders` | BatchCode, Status, From, To, Q, Page, PageSize |  | OperatorOrderPage | Đơn đặt trước của hộ nuôi theo trang, lọc theo Lô, trạng thái, tìm bằng q; kèm số đơn đang giữ hàng |

## Preorders

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/preorders/{orderNo}/tranches/{id}/replacements` |  |  | ReplacementBatch[] |  |
| GET | `/api/preorders/{orderNo}` |  |  | PreorderResponse | Xem chi tiết đơn đặt trước |
| GET | `/api/preorders` | Kind, State, BatchCode, From, To, Q, Page, PageSize |  | CustomerOrderPage | Đơn của tôi theo trang; kind = Offtake (bao tiêu) hoặc Direct (mua trực tiếp), state = Open hoặc Closed, tìm bằng q |
| POST | `/api/preorders/{orderNo}/cancel` |  | CancelPreorderRequest | PreorderResponse | Huỷ đơn: chưa cọc không mất gì; đã cọc mà Lô chưa mở thì hoàn đủ cọc; Lô đã mở thì mất cọc (BR-096, BR-097) |
| POST | `/api/preorders` |  | PreorderRequest | PreorderResponse | Đặt trước theo quy cách, theo số con hoặc kg; giữ đơn chờ cọc (BR-087…092, BR-234) |
| PUT | `/api/preorders/{orderNo}/tranches` |  | SplitTranchesRequest | PreorderResponse | Chia đơn thành các đợt giao trước khi Lô chuyển Selling (BR-234) |

## ProductionLogs

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/batches/{code}/production-logs/preview` | logDate |  | ProductionLogPreviewResponse | Xem trước dữ liệu ghi nhật ký chăm sóc của lô theo ngày |
| GET | `/api/batches/{code}/production-logs` | From, To, Page, PageSize |  | PagedResultOfProductionLogResponse | Tra cứu nhật ký sản xuất theo lô |
| GET | `/api/batches/{code}/production-thresholds` |  |  | ProductionThresholdState | Xem ngưỡng theo dõi sản xuất của lô |
| GET | `/api/operators/me/production-batches` | Page, PageSize |  | PagedResultOfProductionBatchResponse | Liệt kê lô sản xuất của hộ nuôi |
| GET | `/api/operators/me/production-logs` | From, To, Page, PageSize |  | PagedResultOfProductionLogResponse | Xem nhật ký sản xuất của hộ nuôi |
| POST | `/api/batches/{code}/production-logs` |  | ProductionLogRequest | ProductionLogResponse | Ghi nhật ký sản xuất của lô |
| PUT | `/api/batches/{code}/production-thresholds` |  | ProductionThresholdRequest | ProductionThresholdResponse | Cập nhật ngưỡng theo dõi sản xuất |

## QcGradingVisit

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/qc/batches/{batchCode}/devices` |  |  | DeviceResponse[] | Trạm cân của trại mà Nhân viên kiểm phẩm được dùng cho Lô đang phân hạng |
| POST | `/api/qc/batches/{batchCode}/grading/check-in` |  | HarvestCheckInRequest | null | GradingCheckInResult | Nhân viên kiểm phẩm điểm danh có mặt tại trại trước khi cân phân hạng |

## QcRegions

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/admin/qc/regions` |  |  | AdminQcRegionsListResponse | Danh sách QC cùng tỉnh/thành phụ trách kiểm thực địa |
| GET | `/api/qc/regions` |  |  | QcRegionsSelfResponse | Danh sách tỉnh/thành phụ trách kiểm thực địa của QC hiện tại |
| POST | `/api/admin/qc/{qcUserId}/regions/review` |  | ReviewQcRegionsRequest | AdminQcInspectorRegionsResponse | Admin duyệt hoặc từ chối tỉnh/thành phụ trách của QC |
| PUT | `/api/admin/qc/{qcUserId}/regions` |  | SetQcRegionsRequest | AdminQcInspectorRegionsResponse | Admin thiết lập trực tiếp tỉnh/thành phụ trách đã duyệt cho QC |
| PUT | `/api/qc/regions` |  | SetQcRegionsRequest | QcRegionsSelfResponse | QC khai báo tỉnh/thành phụ trách kiểm thực địa để Admin duyệt |

## QcSchedule

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/admin/batches/{code}/mid-cycle-visit/slots` | date |  | AdminVisitSlotOption[] | Khung giờ Admin chọn được trong một ngày và lý do khung bị khoá |
| GET | `/api/admin/batches/{code}/mid-cycle-visit` |  |  | AdminVisitResponse | Lịch thăm trại giữa vụ của Lô, có cả khi chưa có QC nào (BR-233) |
| GET | `/api/admin/qc-schedule/{assignmentId}` |  |  | QcScheduleDetail | Chi tiết một việc QC và lịch sử đổi người, đổi lịch |
| GET | `/api/admin/qc-schedule` | From, To, Batch, QcUserId, Site, Kind, State, Page, PageSize |  | QcScheduleResponse | Lịch QC tổng hợp theo ngày, QC, Lô, trại, loại việc và tình trạng, kèm việc cần xử lý (BR-017) |
| POST | `/api/admin/batches/{code}/mid-cycle-visit/actions` |  | AdminVisitActionRequest | AdminVisitResponse | Thử lại, bố trí, đổi, thu hồi hoặc yêu cầu kiểm lại; hệ thống bốc QC ngẫu nhiên, Admin chỉ chọn đích danh khi việc đã chuyển cho mình (BR-017, BR-233) |

## QcTasks

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/qc/tasks` |  |  | QcTaskResponse[] | Việc được phân ngẫu nhiên cho Nhân viên kiểm phẩm (BR-017) |
| POST | `/api/qc/assignments/{assignmentId}/check-in` |  |  | QcScheduleCheckInResponse | WF-04 V2 — QC xác nhận đã có mặt tại trại để bắt đầu kiểm đầu vào |
| POST | `/api/qc/assignments/{assignmentId}/respond` |  | RespondQcScheduleRequest | QcScheduleRespondResponse | WF-04 V2 — QC nhận lịch hoặc từ chối lịch kiểm đầu vào trước ngày giao |

## Settlements

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/me/settlements/paged` | BatchCode, Q, Page, PageSize |  | PagedResultOfSettlementSummary | Bảng quyết toán của tôi theo trang, tìm bằng q; dùng cho web (ứng dụng mobile đọc danh sách không phân trang) |
| GET | `/api/me/settlements` |  |  | SettlementSummary[] | Bảng quyết toán đã công bố của các lô tôi góp vốn (tab Quyết toán của cổng nhà đầu tư) |
| GET | `/api/operator/settlements/paged` | BatchCode, Q, Page, PageSize |  | PagedResultOfSettlementSummary | Bảng quyết toán các lô của hộ nuôi tôi theo trang, tìm bằng q; dùng cho web |
| GET | `/api/operator/settlements` |  |  | SettlementSummary[] | Bảng quyết toán đã công bố của các lô thuộc hộ nuôi tôi |
| GET | `/api/settlements/{id}` |  |  | SettlementResponse | UC35 — Sao kê quyết toán: nhà đầu tư thấy tổng + dòng của mình; người nuôi, admin thấy đủ |
| POST | `/api/admin/settlement-feedback/{id}/answer` |  | AnswerFeedbackRequest | SettlementResponse | Trả lời góp ý; unresolved = true khi hai bên chưa thống nhất (vẫn chốt được, kèm ghi chú công khai) |
| POST | `/api/admin/settlements/{id}/propose` |  | ProposeSettlementRequest | SettlementResponse | UC37 — Công bố bảng nháp cho nhà đầu tư và người nuôi, mở cửa sổ góp ý (mặc định 7 ngày, tối đa 14) |
| POST | `/api/settlements/{id}/feedback` |  | SettlementFeedbackRequest | SettlementResponse | UC36 — Góp ý bảng quyết toán trong hạn, kèm căn cứ; sau hạn → 422 settlement.feedback_closed |

## SiteVisits

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/batches/{code}/site-visits` |  |  | SiteVisitReportResponse[] | Xem các lần kiểm tra thực địa của lô |
| POST | `/api/admin/batches/{code}/site-visits` |  |  | QcTaskResponse | Phân ngẫu nhiên Nhân viên kiểm phẩm thăm trại giữa vụ (BR-233) |
| POST | `/api/qc/site-visits/{assignmentId}/report` |  | { Latitude?: number Longitude?: number BoxCodes?: string CrabsSeen?: number MissingBoxCodes?: string Findings?: string LateReason?: string Photo?: IFormFile } [form] | SiteVisitReportResponse | Nhân viên kiểm phẩm lập biên bản thăm trại tại trại, kèm ảnh có vị trí và số hộp (BR-233) |
| POST | `/api/qc/site-visits/{assignmentId}/response` |  | SiteVisitDecisionRequest | SiteVisitDecisionResponse | Nhân viên kiểm phẩm nhận, từ chối hoặc báo bận lịch thăm trại giữa vụ (BR-017, BR-233) |

## Sourcing

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/admin/operator-restrictions` | operatorId |  | OperatorRestrictionItem[] |  |
| GET | `/api/admin/procurement-cases/{poNo}/reconciliation-preview` |  |  | ProcurementReconciliationPreview |  |
| GET | `/api/admin/procurement-cases/{poNo}` |  |  | ProcurementCaseDetailDto |  |
| GET | `/api/admin/procurement-cases` | batchCode, status, overdueOnly, ownerId |  | ProcurementCaseSummaryDto[] |  |
| GET | `/api/batches/{code}/goods-receipts` |  |  | GoodsReceiptResponse[] | Liệt kê phiếu nhận hàng của lô |
| GET | `/api/batches/{code}/procurement-orders` |  |  | ProcurementOrderResponse[] | Liệt kê đơn mua nguồn của lô |
| GET | `/api/batches/{code}/remote-intake-quota` |  |  | RemoteIntakeQuotaResponse | Hạn mức và điều kiện mở kiểm đầu vào từ xa của Lô |
| GET | `/api/batches/{code}/sourcing-preview` |  |  | SourcingConfirmPreviewResponse | WF-04 V2 — Xem thẻ tóm tắt điều khoản nguồn đã chốt để xác nhận mua |
| GET | `/api/goods-receipts/remote-pending` |  |  | GoodsReceiptResponse[] | Hàng đợi phiếu kiểm đầu vào từ xa chờ duyệt |
| GET | `/api/goods-receipts/{receiptNo}/evidence/{evidenceId}/image` |  |  |  | Tải ảnh kiểm đầu vào từ xa của một phiếu nhận hàng |
| GET | `/api/goods-receipts/{receiptNo}/final-weight` |  |  |  |  |
| GET | `/api/goods-receipts/{receiptNo}/inspections` |  |  | InspectionResponse[] | Liệt kê từng con cua đã kiểm đầu vào của phiếu nhận hàng |
| GET | `/api/goods-receipts/{receiptNo}/operator-final-weight` |  |  |  |  |
| GET | `/api/goods-receipts/{receiptNo}` |  |  | GoodsReceiptResponse | Xem chi tiết phiếu nhận hàng |
| GET | `/api/operators/me/restrictions` |  |  | OperatorRestrictionItem[] |  |
| GET | `/api/procurement-orders/{poNo}/schedule-slots` | date |  | ScheduleSlotsResponse | WF-04 V2 — Khung giờ kiểm đầu vào còn QC khả dụng theo ngày |
| POST | `/api/admin/goods-receipts/{receiptNo}/admin-close` |  | AdminReceiptActionRequest | GoodsReceiptResponse | Admin đóng hoặc huỷ phiếu nhận hàng bị treo do sự cố (chốt số đã kiểm hoặc huỷ phiếu rỗng) |
| POST | `/api/admin/goods-receipts/{receiptNo}/reassign-qc` |  | AdminReceiptActionRequest | GoodsReceiptResponse | Admin phân công lại ngẫu nhiên QC khác cho phiếu nhận hàng đang mở (BR-017) |
| POST | `/api/admin/operator-restrictions/{id}/review` |  | OperatorRestrictionReviewRequest | OperatorRestrictionItem |  |
| POST | `/api/admin/procurement-cases/{poNo}/decisions` |  | ProcurementDecision | number |  |
| POST | `/api/admin/procurement-cases/{poNo}/reconcile` |  | ProcurementDecision | number |  |
| POST | `/api/admin/procurement-orders/{poNo}/reassign-qc` |  | AdminReassignPoQcRequest | ProcurementOrderResponse | WF-04 V2 — Admin bố trí hoặc phân công lại QC trên lịch đơn mua |
| POST | `/api/admin/procurement-orders/{poNo}/reopen-shortage` |  | AdminReopenShortageRequest | ProcurementOrderResponse | WF-04 V2 — Admin mở lại có kiểm soát đơn mua nguồn đang InfeasibleEscalated |
| POST | `/api/admin/procurement-orders/{poNo}/reschedule-initial-delivery` |  | AdminRescheduleInitialDeliveryRequest | ProcurementOrderResponse | WF-04 V2 — Admin đặt lại ngày giao đầu tiên cho đơn chờ lịch đã qua hạn dự kiến |
| POST | `/api/admin/procurement-orders/{poNo}/shortage-resolution` |  | ResolveShortageIncidentRequest | ProcurementOrderResponse | WF-04 V2 — Admin xử lý sự cố quá hạn giao bù của đơn mua nguồn |
| POST | `/api/batches/{code}/procurement-orders/confirm` |  | ConfirmProcurementOrderRequest | ProcurementOrderResponse | WF-04 V2 — Xác nhận tạo đơn mua duy nhất từ điều khoản đã khoá khi tạo Lô |
| POST | `/api/batches/{code}/procurement-orders` |  | ProcurementOrderRequest | ProcurementOrderResponse | Đơn mua nguồn: lô P chỉ mua sau khi Lô mở, trong số con được cấp vốn (BR-098) |
| POST | `/api/goods-receipts/{receiptNo}/cancel` |  | ReceiptCancelRequest | null | GoodsReceiptResponse | Huỷ phiếu nhận hàng khi chưa kiểm con nào để trả lại hạn mức đơn mua và Lô |
| POST | `/api/goods-receipts/{receiptNo}/capture-weight` |  |  | IncomingWeightResponse | Lấy số cân ổn định của con cua đang kiểm đầu vào |
| POST | `/api/goods-receipts/{receiptNo}/complete` |  | CompleteReceiptRequest | null | GoodsReceiptResponse | Hoàn tất kiểm phẩm đầu vào cho phiếu nhận hàng |
| POST | `/api/goods-receipts/{receiptNo}/inspections` |  | IncomingInspectionRequest | InspectionResponse | Nhân viên kiểm phẩm kiểm từng con; con đạt được gắn mã cua nội bộ (BR-100, BR-101) |
| POST | `/api/goods-receipts/{receiptNo}/operator-capture-weight` |  |  | IncomingWeightResponse | Người nuôi lấy số cân GradeAI ổn định cho phiếu kiểm từ xa |
| POST | `/api/goods-receipts/{receiptNo}/remote-intake` |  | RemoteIntakeCrabRequest | InspectionResponse | Người nuôi ghi nhận từng con cua kiểm đầu vào từ xa (kèm ảnh cân/app và xếp hộp tạm PendingVerification) |
| POST | `/api/goods-receipts/{receiptNo}/remote-review` |  | RemoteReceiptReviewRequest | GoodsReceiptResponse | QC hoặc Kiểm định viên duyệt, yêu cầu chụp lại, yêu cầu kiểm thực địa, rút yêu cầu hoặc từ chối phiếu kiểm từ xa |
| POST | `/api/goods-receipts/{receiptNo}/scale-evidence` |  | { file?: IFormFile } [form] | ScaleEvidenceUploadResponse | WF-04 V2 — QC tải ảnh chụp cân ngoài khi trạm GradeAI gặp sự cố |
| POST | `/api/goods-receipts/{receiptNo}/submit-remote` |  | SubmitRemoteReceiptRequest | null | GoodsReceiptResponse | Người nuôi gửi phiếu kiểm đầu vào từ xa lên QC / Kiểm định viên duyệt theo SLA |
| POST | `/api/goods-receipts/{receiptNo}/withdraw-flag` |  | AdminReceiptActionRequest | GoodsReceiptResponse | QC hoặc Kiểm định viên rút yêu cầu chụp lại / kiểm thực địa kèm lý do khi bấm nhầm |
| POST | `/api/procurement-orders/{poNo}/cases/supplement` |  | ProcurementSupplementRequest | number |  |
| POST | `/api/procurement-orders/{poNo}/cases` |  | ProcurementCaseRequest | number |  |
| POST | `/api/procurement-orders/{poNo}/close` |  | ReceiptCancelRequest | null | ProcurementOrderResponse | Huỷ đơn mua chưa nhận con nào hoặc chốt thiếu đơn đã nhận một phần để trả lại hạn mức đặt mua |
| POST | `/api/procurement-orders/{poNo}/receipts` |  | GoodsReceiptRequest | GoodsReceiptResponse | Nhận một lô nguồn bằng phiếu nhận hàng; V2 dùng QC đã giữ lịch trước khi giao (BR-017, BR-099) |
| POST | `/api/procurement-orders/{poNo}/replacement-proof` |  | Record<string, unknown> [form] | number |  |
| POST | `/api/procurement-orders/{poNo}/schedule-incident` |  | ReportScheduleIncidentRequest | ProcurementOrderResponse | WF-04 V2 — Trại báo sự cố QC không tới, hàng đã đến hoặc vựa không giao |
| POST | `/api/procurement-orders/{poNo}/schedule/cancel-pending` |  |  | ProcurementOrderResponse | WF-04 V2 — Huỷ đề nghị đổi lịch đang chờ QC xác nhận và giữ nguyên lịch đã chốt |
| POST | `/api/procurement-orders/{poNo}/schedule/retry-assign` |  |  | ProcurementOrderResponse | WF-04 V2 — Thử phân công lại QC ngẫu nhiên khi đơn đang chờ QC cho khung giờ đã chọn |
| POST | `/api/procurement-orders/{poNo}/schedule` |  | ScheduleProcurementOrderRequest | ProcurementOrderResponse | WF-04 V2 — Đặt hoặc đề nghị đổi lịch hẹn QC trực tiếp trên đơn mua (trước khi có phiếu nhận) |

## StationControl

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/operators/me/devices/{code}/measurement-sessions/{sessionNo}/start` |  |  | StationStartStatus |  |
| GET | `/api/qc/batches/{batchCode}/devices/{code}/measurement-sessions/{sessionNo}/start` |  |  | StationStartStatus |  |
| POST | `/api/operators/me/devices/{code}/measurement-sessions/{sessionNo}/start` |  |  | StationStartStatus |  |
| POST | `/api/qc/batches/{batchCode}/devices/{code}/measurement-sessions/{sessionNo}/start` |  |  | StationStartStatus |  |

## StationRuntime

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/operators/me/devices/{code}/station-state` |  |  | StationRuntimeResponse |  |
| GET | `/api/qc/batches/{batchCode}/devices/{code}/station-state` |  |  | StationRuntimeResponse |  |
| POST | `/api/devices/{code}/station-state` |  | StationRuntimeState |  |  |

## StationSharing

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/admin/devices/{code}/operators` |  |  |  |  |
| PUT | `/api/admin/devices/{code}/operators/{operatorId}` |  | StationGrantChange |  |  |

## StationWifi

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/operators/me/devices/{code}/wifi` |  |  | WifiStatus |  |
| POST | `/api/operators/me/devices/{code}/wifi` |  | WifiRequest | WifiStatus |  |

## StationWork

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/operators/me/devices/{code}/work/receipts` | includeBatch |  |  |  |
| GET | `/api/operators/me/devices/{code}/work` |  |  |  |  |
| GET | `/api/qc/batches/{batchCode}/devices/{code}/work` |  |  |  |  |
| PUT | `/api/operators/me/devices/{code}/work` |  | StationWorkChange |  |  |
| PUT | `/api/qc/batches/{batchCode}/devices/{code}/work` |  | StationWorkChange |  |  |

## SupplierAccounts

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/admin/parties/{id}/payout-account` |  |  | SupplierAccountResponse | Tài khoản nhận tiền của nhà cung cấp, đủ số để Admin đối chiếu |
| GET | `/api/batches/{code}/supplier-account` |  |  | SupplierAccountResponse | Tài khoản nhận tiền của nhà cung cấp trong Lô; số tài khoản chỉ hiện bốn số cuối |
| POST | `/api/admin/parties/{id}/payout-account/reject` |  | SupplierAccountReviewRequest | SupplierAccountResponse | Từ chối tài khoản nhà cung cấp kèm lý do |
| POST | `/api/admin/parties/{id}/payout-account/verify` |  | SupplierAccountReviewRequest | SupplierAccountResponse | Xác minh tài khoản nhà cung cấp; tên khác nhà cung cấp thì bắt buộc ghi căn cứ |
| PUT | `/api/batches/{code}/supplier-account` |  | PayoutAccountRequest | SupplierAccountResponse | Chủ hộ nuôi khai hoặc đổi tài khoản nhà cung cấp; Admin xác minh rồi mới dùng để trả tiền cua |

## SupplierPayables

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/admin/supplier-adjustments` | Status, From, To, Q, Page, PageSize |  | AdminPayableAdjustmentPage | Hàng chờ Admin duyệt đề nghị gia hạn hoặc điều chỉnh công nợ nhà cung cấp, theo trang; q tìm theo tên vựa, tên Lô, tên trại, số tiền, mã đề nghị, mã công nợ |
| GET | `/api/admin/supplier-payments` | Status, From, To, Q, Page, PageSize |  | AdminSupplierPaymentPage | Hàng chờ Admin kiểm tra chứng từ báo đã trả nhà cung cấp, theo trang; q tìm theo tên vựa, tên Lô, tên trại, số tiền, mã báo trả, mã giao dịch |
| GET | `/api/batches/{code}/supplier-payables` | Status, OverdueOnly, DueSoonOnly, MissingDocsOnly, SupplierPartyId |  | BatchSupplierPayablesResponse | Tổng hợp và danh sách công nợ nhà cung cấp của một Lô (theo vựa và từng phiếu nhận) |
| GET | `/api/supplier-documents/{id}/file` |  |  |  | Tải tệp chứng từ công nợ theo quyền sở hữu Lô (chỉ chủ trại liên quan và Admin) |
| GET | `/api/supplier-payables/{id}` |  |  | SupplierPayableDetailResponse | Chi tiết một khoản công nợ theo phiếu nhận (QC, giá, chứng từ, lịch sử báo trả và điều chỉnh) |
| POST | `/api/admin/procurement-orders/{poNo}/short-close` |  | AdminShortClosePoRequest |  | Admin chốt kết thúc nhận thiếu có căn cứ và bắt đầu kỳ hạn chung (không sửa số cấp vốn) |
| POST | `/api/admin/supplier-adjustments/{id}/review` |  | ReviewPayableAdjustmentRequest | PayableAdjustmentResponse | Admin độc lập duyệt hoặc từ chối đề nghị gia hạn / điều chỉnh công nợ |
| POST | `/api/admin/supplier-payment-reports/{id}/review` |  | ReviewSupplierPaymentRequest | SupplierPaymentReportResponse | Admin độc lập duyệt hoặc từ chối toàn bộ một báo trả tổng (một lần cho nhiều GR) |
| POST | `/api/admin/supplier-payments/{id}/review` |  | ReviewSupplierPaymentRequest | SupplierPaymentResponse | Admin độc lập xác minh (Verify) hoặc từ chối (Reject) chứng từ trả nhà cung cấp |
| POST | `/api/batches/{code}/supplier-payable-requests` |  | { RequestKind?: string AfterDueDate?: string Reason?: string Proof?: IFormFile } [form] | PayableAdjustmentResponse | Chủ hộ gửi yêu cầu xin gia hạn nhóm hoặc báo cáo vấn đề công nợ V2 |
| POST | `/api/batches/{code}/supplier-payment-reports` |  | { AmountVnd?: number PaidAt?: string PaymentMethod?: string PaymentReference?: string ProofKind?: string IsOperatorAdvance?: boolean IdempotencyKey?: string Note?: string Proof?: IFormFile } [form] | SupplierPaymentReportResponse | Chủ hộ báo đã trả vựa một lần cho toàn nhóm công nợ V2 (một tệp chứng từ, tự động phân bổ theo GR) |
| POST | `/api/supplier-payables/{id}/adjustments` |  | { AdjustmentKind?: string AmountVnd?: number AfterDueDate?: string RelatedPaymentId?: number Reason?: string Proof?: IFormFile } [form] | PayableAdjustmentResponse | Gửi đề nghị gia hạn, giảm trừ, đảo ghi nhận hoặc đánh dấu tranh chấp công nợ |
| POST | `/api/supplier-payables/{id}/documents` |  | { DocKind?: string Note?: string File?: IFormFile } [form] | SupplierDocumentResponse | Tải lên biên nhận bàn giao, xác nhận vựa hoặc báo giá gắn với khoản công nợ |
| POST | `/api/supplier-payables/{id}/payments` |  | { AmountVnd?: number PaidAt?: string PaymentMethod?: string PaymentReference?: string ProofKind?: string IsOperatorAdvance?: boolean IdempotencyKey?: string Note?: string Proof?: IFormFile } [form] | SupplierPaymentResponse | Chủ trại báo đã thanh toán ngoài hệ thống cho nhà cung cấp (kèm chứng từ, Idempotency-Key) |

## SupplierPayouts

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/admin/supplier-payouts` | Status, Q, Page, PageSize |  | SupplierPayoutPage | Các khoản tiền cua phải trả thẳng nhà cung cấp, gần hết hạn trước; status=Paid để xem khoản đã trả |
| GET | `/api/batches/{code}/supplier-payout` |  |  | SupplierPayoutResponse | Hộ nuôi xem tiền cua của Lô đã trả nhà cung cấp chưa |
| POST | `/api/admin/supplier-payouts/{poNo}/pay` |  |  | SupplierPayoutResponse | Duyệt và chuyển tiền cua cho nhà cung cấp; lệnh bị ngân hàng từ chối thì gọi lại để gửi tiếp |

## Timeline

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/batches/{code}/timeline/evidence/{id}/file` |  |  |  | Tải tệp minh chứng trong dòng thời gian của lô |
| GET | `/api/batches/{code}/timeline` | Days, Before |  | TimelinePage | UC21 — Nhật trình sản xuất, phân trang trọn nhóm ngày UTC+7 |

## VnPay

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/payments/methods` |  |  | PaymentMethodsResponse | Các cách trả tiền máy chủ đang bật (VNPay có khi đã cấu hình TmnCode và HashSecret) |
| GET | `/api/payments/vnpay/return` |  |  | VnPayReturnResponse | Trang web gọi sau khi khách được VNPay chuyển về: kiểm chữ ký các tham số vnp_* và báo kết quả để hiển thị |
| GET | `/api/webhooks/vnpay-ipn` |  |  | VnPayIpnResponse | IPN của VNPay (máy chủ gọi máy chủ): ghi nhận kết quả thanh toán; trả RspCode và Message theo chuẩn VNPay |
| POST | `/api/payments/vnpay/url` |  | VnPayUrlRequest | VnPayUrlResponse | Tạo URL thanh toán VNPay cho một yêu cầu thanh toán đang chờ của tôi (theo mã đối chiếu) |

## Wholesale

| Method | Path | Query | Body | Trả về | Ghi chú |
|---|---|---|---|---|---|
| GET | `/api/wholesale` |  |  | WholesaleLot[] |  |
| POST | `/api/wholesale/orders` |  | WholesaleOrderRequest | PreorderResponse |  |
