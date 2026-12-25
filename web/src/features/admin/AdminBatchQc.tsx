/* Tab "Kiểm phẩm" của trang chi tiết Lô.
   Phân hạng: GET /api/batches/{code}/grading; POST /api/admin/batches/{code}/grading-qc phân ngẫu nhiên người duyệt (BR-017).
   Thăm trại giữa vụ (BR-233): POST /api/admin/batches/{code}/site-visits phân ngẫu nhiên; GET /api/batches/{code}/site-visits liệt kê biên bản.
   Nút phân công chỉ hiện khi làm được: lô đang cân phân hạng mà chưa có người; Lô P đang lưu nuôi hoặc đang thu hoạch. */
import { useState } from 'react'
import { MapPin, Shuffle, X } from '../../shared/ui/icons'
import type {
  AdminReassignPoQcRequest, AdminReceiptActionRequest, BatchGradingSummary, BatchResponse, GoodsReceiptResponse,
  ProcurementOrderResponse, QcInspectorResponse, QcTaskResponse, SiteVisitReportResponse,
} from '../../shared/api/api.gen'
import {
  Field, OpBadge, OpBtn, OpConfirm, OpFacts, OpKv, OpMore, OpNote, OpPanel, OpTable, QueryView, StatusBadge, TextArea,
  formatDate, formatDateTime, label, useGet, useSend,
} from '../../shared/ui/console'
import { useSizeName } from '../../shared/api/useSizeName'
import { HarvestVisitAdmin } from './HarvestVisitAdmin'
import { stockToWeigh } from '../qc/manualGrading'
import { LotName } from '../../shared/lots/lots'
import { shortCode } from '../../shared/lib/shortCode'

export default function AdminBatchQc({ batch }: { batch: BatchResponse }) {
  const code = encodeURIComponent(batch.batchCode)
  const sizeName = useSizeName(batch.crabType)
  const grading = useGet<BatchGradingSummary>(`/api/batches/${code}/grading`)
  const receipts = useGet<GoodsReceiptResponse[]>(`/api/batches/${code}/goods-receipts`, undefined, { retry: false })
  const orders = useGet<ProcurementOrderResponse[]>(`/api/batches/${code}/procurement-orders`, undefined, { retry: false })
  const visits = useGet<SiteVisitReportResponse[]>(`/api/batches/${code}/site-visits`)
  const pool = useGet<QcInspectorResponse[]>('/api/admin/qc-inspectors')
  const qcName = (userId: number | null | undefined) =>
    userId == null ? null : pool.data?.find((q) => q.userId === userId)?.fullName ?? `Tài khoản #${userId}`

  const [dialog, setDialog] = useState<'grading' | 'visit' | null>(null)
  const [receiptAction, setReceiptAction] = useState<{ mode: 'reassign' | 'close'; receipt: GoodsReceiptResponse } | null>(null)
  const [poScheduleTarget, setPoScheduleTarget] = useState<ProcurementOrderResponse | null>(null)
  const [actionReason, setActionReason] = useState('')
  const close = () => setDialog(null)
  const closeReceiptAction = () => {
    setReceiptAction(null)
    setActionReason('')
  }
  const reassignPoQc = useSend<ProcurementOrderResponse, AdminReassignPoQcRequest>(
    'post',
    poScheduleTarget ? `/api/admin/procurement-orders/${encodeURIComponent(poScheduleTarget.poNo)}/reassign-qc` : '',
    {
      success: (updated) => `Đã bố trí lại QC ${qcName(updated.scheduledQcUserId) ?? 'mới'} cho ${shortCode(updated.poNo)}.`,
      quietError: true,
      onSuccess: () => {
        setPoScheduleTarget(null)
        setActionReason('')
        void orders.refetch()
      },
    },
  )
  const assignGrading = useSend<BatchGradingSummary, void>('post', `/api/admin/batches/${code}/grading-qc`, {
    success: (s) => `Đã phân công ${qcName(s.assignedQcUserId) ?? 'Nhân viên kiểm phẩm'}.`, quietError: true, onSuccess: close,
  })
  const assignVisit = useSend<QcTaskResponse, void>('post', `/api/admin/batches/${code}/site-visits`, {
    success: 'Đã phân công thăm trại.', quietError: true, onSuccess: close,
  })
  const receiptMutationPath = receiptAction
    ? `/api/admin/goods-receipts/${encodeURIComponent(receiptAction.receipt.receiptNo)}/${receiptAction.mode === 'reassign' ? 'reassign-qc' : 'admin-close'}`
    : ''
  const runReceiptAction = useSend<GoodsReceiptResponse, AdminReceiptActionRequest>('post', receiptMutationPath, {
    success: (updated) => {
      if (receiptAction?.mode === 'reassign')
        return `Đã phân công lại ${shortCode(updated.receiptNo)} cho ${qcName(updated.qcUserId) ?? 'QC mới'}.`
      return updated.status === 'Cancelled'
        ? `Đã huỷ phiếu ${shortCode(updated.receiptNo)}.`
        : `Đã chốt hoàn tất phiếu ${shortCode(updated.receiptNo)} theo số cua đã kiểm.`
    },
    quietError: true,
    onSuccess: () => {
      closeReceiptAction()
      void receipts.refetch()
    },
  })

  const visitAllowed = batch.batchMode === 'P' && (batch.status === 'InProduction' || batch.status === 'Harvesting')
  const waiting = (grading.data?.draft ?? 0) + (grading.data?.hold ?? 0)
  const toWeigh = stockToWeigh(batch.status, batch.hasHolding) ? grading.data?.notMeasured ?? 0 : 0
  const needsWeigher = waiting + toWeigh > 0 && (grading.data?.qcStage === 'Unassigned' || grading.data?.qcStage === 'Done')

  return (
    <>
      {batch.hasHolding && <HarvestVisitAdmin batchCode={batch.batchCode} onAssign={() => { assignGrading.reset(); setDialog('grading') }} />}
      <OpPanel
        title="Phân hạng"
        action={needsWeigher
          ? <OpBtn sm variant="ghost" onClick={() => { assignGrading.reset(); setDialog('grading') }}><Shuffle size={15} /> Phân công người cân</OpBtn>
          : undefined}
      >
        <QueryView query={grading}>
          {(g) => (
            <>
              <OpFacts items={[
                { label: 'Chờ duyệt hạng', value: g.draft, tone: g.draft ? 'warn' : undefined },
                { label: 'Giữ lại kiểm thêm', value: g.hold, tone: g.hold ? 'warn' : undefined },
                { label: 'Đã duyệt hạng', value: g.approved, tone: 'ok' },
                { label: 'Người cân và duyệt', value: g.qcStage === 'Unassigned' ? 'Chưa phân' : qcName(g.assignedQcUserId), tone: needsWeigher ? 'danger' : undefined },
              ]} />
              <OpMore label="Chi tiết">
                <OpKv items={[
                  { label: 'Cua đã nhận', value: g.received },
                  { label: 'Chưa đo', value: g.notMeasured },
                  { label: 'Có mặt tại trại', value: g.qcArrivedAt ? formatDateTime(g.qcArrivedAt) : null },
                  { label: 'Loại bỏ', value: g.rejected },
                  { label: 'Loại 2 và ngoài cỡ', value: g.substandard },
                  { label: 'Bộ quy tắc phân hạng', value: g.ruleSetVersion !== null ? `Phiên bản ${g.ruleSetVersion}` : null },
                ]} />
                {g.bySpec.length > 0 && (
                  <OpTable
                    rows={g.bySpec}
                    rowKey={(s) => s.specCode}
                    columns={[
                      { key: 'size', header: 'Khoảng cân', cell: (s) => sizeName(s.size) },
                      { key: 'grade', header: 'Hạng', cell: (s) => label('gradeCode', s.grade) },
                      { key: 'count', header: 'Số con', num: true, cell: (s) => s.count },
                    ]}
                  />
                )}
              </OpMore>
            </>
          )}
        </QueryView>
      </OpPanel>

      {(visitAllowed || (visits.data?.length ?? 0) > 0) && (
        <OpPanel
          title="Thăm trại giữa vụ"
          subtitle="Biên bản thăm trại là bằng chứng của mốc giải ngân giữa vụ."
          action={visitAllowed
            ? <OpBtn sm variant="ghost" onClick={() => { assignVisit.reset(); setDialog('visit') }}><MapPin size={15} /> Phân công thăm trại</OpBtn>
            : undefined}
        >
          <QueryView query={visits}>
            {(rows) => (
              <OpTable
                rows={rows}
                rowKey={(v) => v.reportNo}
                empty="Chưa có biên bản thăm trại"
                columns={[
                  { key: 'no', header: 'Biên bản', cell: (v) => <><b>{formatDateTime(v.visitedAt)}</b><br /><small className="op-mono rd-muted">{shortCode(v.reportNo)}</small></> },
                  { key: 'qc', header: 'Người thăm', cell: (v) => qcName(v.qcUserId) },
                  {
                    key: 'seen', header: 'Đã xem',
                    cell: (v) => <>{v.boxCodes.length} hộp, {v.crabsSeen} cua<br /><small className="rd-muted">{v.distanceToFarmM !== null ? `Cách trại ${v.distanceToFarmM} m · ` : ''}{v.boxCodes.join(', ')}</small></>,
                  },
                  { key: 'findings', header: 'Ghi nhận', cell: (v) => v.findings },
                ]}
              />
            )}
          </QueryView>
        </OpPanel>
      )}

      {dialog === 'grading' && (
        <OpConfirm
          title="Phân công người cân phân hạng"
          sub={<><LotName code={batch.batchCode} /> · {toWeigh} con chờ cân, {waiting} con chờ duyệt</>}
          confirmLabel="Phân công ngẫu nhiên"
          pending={assignGrading.isPending}
          error={assignGrading.error}
          onConfirm={() => assignGrading.mutate()}
          onClose={close}
        />
      )}

      {dialog === 'visit' && (
        <OpConfirm
          title="Phân công thăm trại giữa vụ"
          sub={<><LotName code={batch.batchCode} /> · chọn ngẫu nhiên một Nhân viên kiểm phẩm và 20% số hộp đang nuôi, tối thiểu 5 hộp</>}
          confirmLabel="Phân công ngẫu nhiên"
          pending={assignVisit.isPending}
          error={assignVisit.error}
          onConfirm={() => assignVisit.mutate()}
          onClose={close}
        />
      )}

      {(orders.data ?? []).some((o) => (o.sourcingTermsVersion ?? 1) === 2) && (
        <OpPanel
          title="Lịch kiểm đầu vào (Đơn mua V2)"
          subtitle="Theo dõi trạng thái nhận lịch của QC trước ngày giao hàng; bố trí hoặc đổi QC khi thiếu người hoặc có sự cố."
        >
          <OpTable
            rows={(orders.data ?? []).filter((o) => (o.sourcingTermsVersion ?? 1) === 2)}
            rowKey={(o) => o.poNo}
            columns={[
              {
                key: 'po',
                header: 'Đơn mua',
                cell: (o) => (
                  <>
                    Đơn mua <b className="op-mono">{shortCode(o.poNo)}</b>
                    <br />
                    <small className="rd-muted">{o.supplierName} · Đặt {o.quantity} · Đạt {o.receivedCount}</small>
                  </>
                ),
              },
              {
                key: 'sched',
                header: 'Lịch hẹn',
                cell: (o) => (
                  <>
                    <b>{o.scheduledDate ? formatDate(o.scheduledDate) : 'Chưa đặt lịch'}</b>
                    {o.scheduledSlotLabel ? ` · ${o.scheduledSlotLabel}` : ''}
                    {o.scheduleArrivedAt && (
                      <>
                        <br />
                        <small className="op-ok">QC đã có mặt lúc {formatDateTime(o.scheduleArrivedAt)}</small>
                      </>
                    )}
                    {o.scheduleStatus === 'PendingQcResponse' && o.scheduleResponseDueAt && (
                      <>
                        <br />
                        <small className="rd-muted">
                          Hạn phản hồi trước {formatDateTime(o.scheduleResponseDueAt)}
                          {o.scheduleAttemptNo ? ` · Lượt ${o.scheduleAttemptNo}/${o.scheduleMaxAutoAttempts ?? 3}` : ''}
                        </small>
                      </>
                    )}
                    {o.scheduleStatus === 'WaitingForQc' && (o.scheduleWaitingDetail || o.scheduleWaitingReason) && (
                      <>
                        <br />
                        <small className="op-danger">{o.scheduleWaitingDetail ?? label('scheduleWaitingReason', o.scheduleWaitingReason)}</small>
                      </>
                    )}
                    {o.pendingScheduleStatus === 'PendingQcResponse' && o.pendingScheduleDate && (
                      <>
                        <br />
                        <small className="rd-muted">Đề nghị đổi: {formatDate(o.pendingScheduleDate)} {o.pendingScheduleSlotLabel ?? ''}</small>
                      </>
                    )}
                    {o.scheduleIncidentNote && (
                      <>
                        <br />
                        <small className="op-danger">Sự cố: {o.scheduleIncidentNote}</small>
                      </>
                    )}
                  </>
                ),
              },
              { key: 'qc', header: 'QC giữ lịch', cell: (o) => qcName(o.scheduledQcUserId) ?? 'Chưa bố trí' },
              {
                key: 'sStatus',
                header: 'Trạng thái lịch',
                cell: (o) => o.scheduleStatus ? <StatusBadge kind="scheduleStatus" value={o.scheduleStatus} /> : <span className="rd-muted">Chưa có lịch</span>,
              },
              {
                key: 'act',
                header: '',
                cell: (o) => (o.status === 'Ordered' || o.status === 'PartiallyReceived') && o.scheduleStatus !== 'Completed' ? (
                  <div className="op-inline" style={{ justifyContent: 'flex-end' }}>
                    <OpBtn
                      sm
                      variant="ghost"
                      onClick={() => { reassignPoQc.reset(); setActionReason(''); setPoScheduleTarget(o) }}
                    >
                      <Shuffle size={14} /> {o.scheduledQcUserId ? 'Đổi QC lịch' : 'Bố trí QC'}
                    </OpBtn>
                  </div>
                ) : null,
              },
            ]}
          />
        </OpPanel>
      )}

      {(receipts.data?.length ?? 0) > 0 && (
        <OpPanel
          title="Phiếu nhận hàng (Kiểm đầu vào)"
          subtitle="Theo dõi tiến độ kiểm đầu vào; phân công lại QC hoặc đóng phiếu sự cố nếu bị treo."
        >
          <OpTable
            rows={receipts.data ?? []}
            rowKey={(r) => r.receiptNo}
            columns={[
              {
                key: 'receipt',
                header: 'Phiếu',
                cell: (r) => (
                  <>
                    Phiếu nhận <b className="op-mono">{shortCode(r.receiptNo)}</b>{' '}
                    {r.inspectionMode === 'Remote' && <OpBadge tone="info">Kiểm từ xa</OpBadge>}
                    <br />
                    <small className="rd-muted">{r.originRegion} · {formatDateTime(r.receivedAt)}</small>
                  </>
                ),
              },
              {
                key: 'progress',
                header: 'Đã kiểm',
                num: true,
                cell: (r) => (
                  <>
                    <b>{r.acceptedCount + r.rejectedCount} / {r.declaredCount}</b>
                    <br />
                    <small className="rd-muted">Đạt {r.acceptedCount} · Loại {r.rejectedCount}</small>
                  </>
                ),
              },
              { key: 'qc', header: 'QC phụ trách', cell: (r) => qcName(r.qcUserId) ?? 'Chưa phân' },
              { key: 'status', header: 'Trạng thái', cell: (r) => <StatusBadge kind="receipt" value={r.status} /> },
              {
                key: 'actions',
                header: '',
                cell: (r) => {
                  const isOpen = r.status === 'Inspecting' || r.status === 'PendingVerification' || r.status === 'Flagged'
                  if (!isOpen) return null
                  const checked = r.acceptedCount + r.rejectedCount
                  const canForceClose = r.inspectionMode !== 'Remote' || checked === 0
                  return (
                    <div className="op-inline" style={{ justifyContent: 'flex-end', gap: 6 }}>
                      <OpBtn
                        sm
                        variant="ghost"
                        onClick={() => { runReceiptAction.reset(); setActionReason(''); setReceiptAction({ mode: 'reassign', receipt: r }) }}
                      >
                        <Shuffle size={14} /> Đổi QC
                      </OpBtn>
                      {canForceClose && (
                        <OpBtn
                          sm
                          variant="danger"
                          onClick={() => { runReceiptAction.reset(); setActionReason(''); setReceiptAction({ mode: 'close', receipt: r }) }}
                        >
                          <X size={14} /> {checked === 0 ? 'Huỷ phiếu' : 'Đóng sự cố'}
                        </OpBtn>
                      )}
                    </div>
                  )
                },
              },
            ]}
          />
        </OpPanel>
      )}

      {receiptAction && (
        <OpConfirm
          title={receiptAction.mode === 'reassign'
            ? 'Phân công lại QC cho phiếu nhận'
            : (receiptAction.receipt.acceptedCount + receiptAction.receipt.rejectedCount === 0 ? 'Huỷ phiếu nhận hàng' : 'Đóng phiếu nhận sự cố')}
          sub={`${shortCode(receiptAction.receipt.receiptNo)} · ${receiptAction.receipt.acceptedCount + receiptAction.receipt.rejectedCount}/${receiptAction.receipt.declaredCount} con`}
          confirmLabel={receiptAction.mode === 'reassign' ? 'Phân công lại ngẫu nhiên' : 'Xác nhận đóng / huỷ'}
          variant={receiptAction.mode === 'close' ? 'danger' : 'primary'}
          pending={runReceiptAction.isPending}
          error={runReceiptAction.error}
          disabled={!actionReason.trim()}
          onConfirm={() => runReceiptAction.mutate({ reason: actionReason.trim() })}
          onClose={() => { runReceiptAction.reset(); closeReceiptAction() }}
        >
          <OpNote tone="info">
            {receiptAction.mode === 'reassign'
              ? 'Hệ thống sẽ bốc ngẫu nhiên một QC khác (loại trừ QC hiện tại) để kiểm tiếp phần cua còn lại.'
              : receiptAction.receipt.acceptedCount + receiptAction.receipt.rejectedCount === 0
                ? 'Phiếu chưa kiểm con nào sẽ được huỷ và trả toàn bộ hạn mức về đơn mua nguồn và Lô.'
                : 'Phiếu sẽ chốt hoàn tất theo số con đã kiểm thực tế; phần chưa kiểm sẽ được trả về hạn mức để lập phiếu mới.'}
          </OpNote>
          <Field label="Lý do xử lý" required>
            <TextArea
              rows={2}
              maxLength={300}
              value={actionReason}
              onChange={(e) => setActionReason(e.target.value)}
              placeholder={receiptAction.mode === 'reassign' ? 'Ví dụ: QC cũ gặp sự cố mất máy / nghỉ đột xuất' : 'Ví dụ: QC ngừng kiểm giữa chừng, chốt phần đã kiểm'}
            />
          </Field>
        </OpConfirm>
      )}

      {poScheduleTarget && (
        <OpConfirm
          title="Bố trí / phân công lại QC cho lịch đơn mua"
          sub={`${shortCode(poScheduleTarget.poNo)} · ${poScheduleTarget.scheduledDate ? formatDate(poScheduleTarget.scheduledDate) : 'Chưa đặt ngày'} ${poScheduleTarget.scheduledSlotLabel ?? ''}`}
          confirmLabel="Phân công QC phù hợp"
          pending={reassignPoQc.isPending}
          error={reassignPoQc.error}
          disabled={actionReason.trim().length < 3}
          onConfirm={() => reassignPoQc.mutate({ reason: actionReason.trim() })}
          onClose={() => { setPoScheduleTarget(null); setActionReason(''); reassignPoQc.reset() }}
        >
          <OpNote tone="info">
            Hệ thống sẽ bốc ngẫu nhiên một QC đủ điều kiện (khớp địa bàn nếu đang bật lọc), không xung đột lợi ích và đang trống lịch ở khung giờ này (loại trừ QC hiện tại và QC đã từ chối/quá hạn). QC được bố trí sẽ có hạn xác nhận khẩn trước giờ hẹn.
          </OpNote>
          <Field label="Lý do bố trí / thay đổi" required hint="Ít nhất 3 ký tự">
            <TextArea
              rows={2}
              maxLength={300}
              value={actionReason}
              onChange={(e) => setActionReason(e.target.value)}
              placeholder="Ví dụ: QC cũ bận đột xuất / hết QC trống lịch trước đó"
            />
          </Field>
        </OpConfirm>
      )}
    </>
  )
}
