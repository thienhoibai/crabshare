# Delivery — phân bổ, giao hàng theo đợt, nghiệm thu, khiếu nại, bán có hoá đơn (BR v1.5, G6)

## Phân bổ (BR-160, BR-234)
Cua vừa duyệt hạng được phân cho đợt giao đến hạn sớm nhất có dòng đơn đúng quy cách, ưu tiên đơn cọc trước; mỗi con tối đa một phân bổ còn hiệu lực.
Khi lập chuyến giao, dòng còn thiếu được bù từ tồn: đúng quy cách trước, rồi cua cùng size hạng cao hơn với giá của dòng đơn. Cua chết, bị loại hay đổi hạng
thì nhả phân bổ và bù con khác. `GET /api/batches/{code}/allocations`, `GET /api/batches/{code}/delivery-tranches`.

## Giao hàng (BR-162 – BR-168)
| Bước | API | Ai |
|---|---|---|
| Lập chuyến cho đợt, phát QR đơn | `POST /api/delivery-tranches/{id}/shipments` `{scheduledAt, transportCondition, allowSubstitution}` | người nuôi |
| Thiếu cua cả đợt: huỷ đợt | `POST /api/delivery-tranches/{id}/cancel` `{reason}` | người nuôi |
| Xuất, cân lần một | `POST /api/shipments/{no}/dispatch` `{lines:[{lineId, dispatchedCrabs, dispatchedKg}]}` | người nuôi |
| Nhận, cân lần hai, biên bản | `POST /api/shipments/{no}/receipt` `{lines:[{lineId, receivedCrabs, receivedKg, acceptedCrabs, acceptedKg}], rejectedCrabCodes, discrepancyReason}` | người nuôi |
| Xác nhận nghiệm thu | `POST /api/shipments/{no}/acceptance/confirm` → tiền hàng, trừ cọc, phần còn lại qua VietQR; trại còn giữ cua | khách |
| Trả đủ tại điểm hẹn | tiền vào đủ → chuyến `Accepted`, cua `Delivered`, hoá đơn đợt, bắt đầu hạn đổi trả | hệ thống |
| Quá hạn chưa trả | `POST /api/shipments/{no}/handover/wait` (thêm một hạn, mã cũ dùng tiếp) hoặc `/handover/take-back` (khách mất cọc, cua về tồn) | người nuôi |
| Từ chối nhận (mất cọc) | `POST /api/shipments/{no}/acceptance/refuse` `{reason}` | khách |
| Đối soát cua bị trả hoặc thiếu sau khi chốt chuyến | `POST /api/shipments/{no}/excluded-crabs/resolve` `{crabs:[{crabCode, outcome: Returned\|Lost, note}]}` | người nuôi |

Tiền hàng = Σ kg nghiệm thu × giá mỗi kg; cọc tính trên cả đơn và trừ dần; đợt cuối xong mà cọc còn dư thì tự hoàn (BR-167). Nhà hàng không xác nhận
biên bản trại ghi trong `AcceptanceConfirmHours` (mặc định 12 giờ) và không gửi biên bản riêng thì hệ thống tự xác nhận theo biên bản đó.
Khách đã nhập số cân mà trại không trả lời trong cùng hạn đó thì tính là trại đồng ý; yêu cầu trả cả chuyến vì lỗi trại thì chuyển Admin quyết
(`GET /api/admin/shipment-returns`, `POST /api/admin/shipments/{no}/return-decision` `{accept, decision}`): chấp nhận thì hoàn cọc, không thì khách nhập số cân hoặc bỏ hàng và mất cọc.
Lô P có lưu nuôi: cua đã phân bổ còn nằm trong hộp; lúc `dispatch` (và khi bán trực tiếp ghi `Sold`) lượt ở hộp của đúng các con rời trại mới đóng. `GET /api/batches/{code}/allocations` trả `inBox` để phiếu lấy hàng phân biệt hộp đang giữ cua với hộp cũ.

Trả đủ rồi mới giao cua: chốt số cân xong khách có `HandoverPaymentMinutes` phút (mặc định 30) để trả, chuyến vẫn `Dispatched`. Quá hạn thì trại chọn chờ thêm hay mang cua về; bỏ quên quá `AcceptanceConfirmHours` giờ thì hệ thống tự đóng như mang cua về. Hệ thống chốt số cân thay một bên im lặng thì hạn trả là `BalancePaymentHours` giờ.

Đơn giao trước V109 (đã nhận cua, chưa trả đủ) giữ luật cũ. Quá hạn trả phần còn lại thì đơn mất cọc (BR-168, BR-169): cua chưa giao quay về tồn để bán lại; đợt đã nghiệm thu vẫn là hàng đã giao, giữ hoá đơn,
cọc chưa dùng bù trừ vào khoản nợ, phần nợ còn lại nằm trên biên bản (`balanceDue` chưa trả) và không vào doanh thu tới khi thu được.
Người mua trả nợ ở trang đơn: `POST /api/shipments/{no}/debt-payment` cấp mã chuyển khoản mới (mã còn hạn thì dùng lại), nhận tới khi Lô công bố
quyết toán; sau đó mã bị huỷ và tiền tới muộn được hoàn. Trả xong đơn vẫn `Forfeited`, tiền hàng được cộng vào doanh thu `PreOrderDelivered` khi đọc
(`SettlementService.CollectedDebtsAsync`), nên bảng nháp tính trước đó phải tính lại mới công bố được. Khoản nợ không chặn quyết toán; trại và Admin
thấy số còn nợ ở `unpaidDebts` của `GET /api/batches/{code}/settlement-readiness`.
Người nợ cũng góp vốn vào Lô (bao tiêu) mà không trả thì lúc tính quyết toán khoản nợ trừ vào tiền chia của họ, tối đa bằng tiền chia; phần
tiền hàng đã trừ là doanh thu Lô (`SettlementService.OffsetDebts`, cột `debt_offset` và `settlement_offset`, V107). Phần không trừ hết vẫn là nợ.
Khoản nợ trừ vào phụ phí giao xa trước: phần phí chưa thu ghi ở `uncollected_delivery_fee` của biên bản (V083), không vào doanh thu Lô và
không trả cho người nuôi lúc quyết toán. Khiếu nại chấp nhận sau khi mất cọc chỉ bù vào phần tiền hàng còn nợ; phần hoàn bằng tiền đánh dấu
`RefundsResaleGoods` nên trừ vào doanh thu `PreOrderDelivered` đã ghi.
Cua bị từ chối hoặc thiếu lúc nhận giữ trạng thái Shipped tới khi người nuôi đối soát (`unresolvedCrabCodes` của chuyến): Returned về tồn đã phân hạng,
Lost ghi chết. Còn con chưa đối soát thì Lô chưa quyết toán được. Hết hạn đổi trả không có khiếu nại mở thì đơn hoàn tất và ghi dòng doanh thu (BR-175).
`GET /api/preorders/{orderNo}/deliveries` cho khách, người nuôi, Admin.

## Khiếu nại và đánh giá (BR-172 – BR-176)
`POST /api/preorders/{orderNo}/claims` (multipart: ShipmentNo, SpecCode, ClaimType Return|Complaint, IssueType, AffectedCrabs|AffectedKg, Description, Photo),
`POST /api/claims/{no}/respond` (người nuôi, trong 48 giờ), `POST /api/claims/{no}/customer-reply`, `POST /api/admin/claims/{no}/decide`,
`POST /api/preorders/{orderNo}/rating`. Hoàn tiền = kg bị ảnh hưởng × giá mỗi kg; khách chưa trả phần còn lại của chuyến thì số này trừ vào khoản phải trả (cấp lại mã chuyển khoản), chỉ phần vượt mới hoàn tiền.

## Đơn có hoá đơn, đơn hàng cuối (BR-177 – BR-182)
`POST /api/batches/{code}/invoiced-sales` `{saleReason: LowGrade|ForfeitResale|Surplus, buyerName, crabCodes, kg, pricePerKg, sourceOrderNo}`,
`POST /api/batches/{code}/final-order` `{kg, pricePerKg}` (hết số ngày bán, không dưới giá sàn), `POST /api/direct-sales/{orderNo}/cancel`,
`GET /api/batches/{code}/sellable-crabs`, `/direct-sales`. Bán phần dư của lô P cần biểu quyết thông qua (Features/Settlement).

## QR đơn (BR-162, BR-163)
`GET /api/trace/orders/{traceCode}` công khai: Lô, trại, vùng xuất xứ và ngày thu của lô nguồn, quy cách đã duyệt; không có thông tin cá nhân, không có mã từng con.

## Việc định kỳ
`Delivery:Jobs:Enabled`: tự xác nhận biên bản quá hạn, mất cọc khi quá hạn phần còn lại, chuyển khiếu nại quá hạn cho Admin, hoàn tất đơn hết hạn đổi trả.

- Đơn mua sỉ chia được tối đa `WholesaleMaxDeliveries` đợt (mặc định 2) ngay lúc đặt: mỗi đợt đủ `MinOrderCrabs`, khác giờ nhận, đợt cuối vẫn trong `WholesaleMaxReceiveHours`. 
- Đơn sỉ và đơn bao tiêu nhiều đợt: mỗi đợt trừ phần cọc theo tỷ trọng giá trị ước tính (`depositShare` của chuyến), đợt cuối trừ hết phần còn lại; khách từ chối đợt sau thì mất phần cọc còn lại.

## Trễ hẹn, trại huỷ đợt, cua về trại (28/12/2026)

- **Trễ hẹn** (`DeliveryLateness.cs`): quá giờ hẹn `DeliveryLateGraceMinutes` (60 phút) mà trại chưa tới thì khách huỷ đợt và nhận lại đủ cọc. Không tính trễ khi đang chờ chính khách trả lời, hoặc trại đã báo tới kèm ảnh. Đề nghị giờ muộn hơn mà khách im lặng tới giờ đó thì hết hiệu lực; đề nghị giao sớm mà khách im lặng thì giữ giờ cũ.
- **Đơn bao tiêu** hẹn giờ từ lúc góp vốn nên chỉ tính trễ theo giờ trại chốt lại sau phân hạng (`schedule_confirmed_at`). Bỏ quên quá 24 giờ sau khi mở bán thì vẫn tính trễ.
- **Đơn sỉ** được dời quá hạn nhận một lần, thêm tối đa `LateRescheduleExtraHours` (24 giờ) so với giờ đang hẹn.
- **Lần đầu chốt lại giờ đơn bao tiêu** sau phân hạng (`schedule_reply_due_at`) không phải lỗi của trại: nhà đầu tư đồng ý hoặc chọn giờ khác một lần (trong 48 giờ sau giờ trại đề nghị), hạn 24 giờ, im lặng thì theo giờ của trại. Từ chối không được hoàn cọc. Đã chốt rồi mà trại dời muộn hơn, hoặc trại quên chốt quá hạn, thì từ chối được hoàn đủ cọc.
- **Trại huỷ đợt** (`TrancheCancellation.cs`): thiếu từ 25% số cua của đợt thì huỷ ngay; thiếu ít hơn, còn đủ cua hoặc Lô chưa phân hạng xong thì Quản trị viên duyệt. Cọc của đợt hoàn ngay và ghi ở `schedule_refund`, nên chốt đơn không hoàn lần hai và khách đổi ý ở đợt khác không mất phần này.
- **Cua khách không nhận** giữ trạng thái `Shipped` tới khi trại xác nhận từng con (`ExcludedCrabs.cs`); còn sống mới bán lại. Báo chết hoặc mất phải có ảnh. Quá `CrabReturnConfirmHours` (12 giờ) thì báo Quản trị viên. Khách tự bỏ hàng thì con chết ghi `Lost`, không tính vào tỷ lệ chết của trại.
