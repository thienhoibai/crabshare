import { useState, type FormEvent } from 'react'
import { useMutation } from '@tanstack/react-query'
import type { PartySummaryResponse, ProcurementOrderResponse } from '../../../../shared/api/api.gen'
import { ErrorNote, FormErrors, Field, Input, OpBadge, OpBtn, OpNote, Select, TextArea, formatDateTime, formatVnd, http, useGet } from '../../../../shared/ui/console'

interface PendingCaseInfo {
  Kind: string
  Reason: string
  SupplierId?: number
  PricePerKg?: number
  ValidUntil?: string
  Extend?: boolean
}

const WAITING_LABELS: Record<string, string> = {
  OperatorSchedule: 'Chờ trại chọn lịch',
  OperatorOverdue: 'Quá hạn chọn lịch',
  QcSchedule: 'Chờ QC xác nhận lịch',
  SupplierDelivery: 'Chờ vựa giao cua',
  QcInspection: 'QC đang kiểm đầu vào',
  ReplacementDelivery: 'Đang giao bù',
  AdminReview: 'Chờ Admin xem xét đề nghị',
  AdminSupport: 'Chờ Admin hỗ trợ lịch',
  AdminVerifyArrival: 'Chờ Admin xác minh hàng tới',
  AdminOverdue: 'Quá hạn giao — chờ Admin',
  AdminReconciliation: 'Đang đối soát chấm dứt',
  Completed: 'Đã hoàn tất mua nguồn',
}

export default function ProcurementCaseForm({ order, reload }: { order: ProcurementOrderResponse; reload: () => void }) {
  const [open, setOpen] = useState(false)
  const pending: PendingCaseInfo | null = order.procurementRequest ? JSON.parse(order.procurementRequest) : null
  const extUsed = Boolean(order.extensionUsed)
  const supUsed = Boolean(order.supplierChangeUsed)
  const [kind, setKind] = useState(() => (extUsed ? (supUsed ? 'ScheduleSupport' : 'ReplaceSupplier') : 'Extend'))
  const [supplementAction, setSupplementAction] = useState<'Supplement' | 'Withdraw'>('Supplement')
  const suppliers = useGet<PartySummaryResponse[]>(open && kind === 'ReplaceSupplier' ? '/api/parties/directory' : null, { roleType: 'Supplier' })

  const submit = useMutation({
    mutationFn: async (data: FormData) => {
      const root = '/api/procurement-orders/' + encodeURIComponent(order.poNo)
      const idemKey = `proc-${Date.now()}-${Math.random().toString(36).slice(2, 8)}`
      const headers = { 'Idempotency-Key': idemKey }
      if (pending) {
        return http.post(root + '/cases/supplement', {
          action: supplementAction,
          reason: String(data.get('reason') ?? ''),
          version: order.caseVersion ?? 0,
          idempotencyKey: idemKey,
        }, { headers })
      }
      const replace = kind === 'ReplaceSupplier'
      let evidenceId: number | undefined
      if (replace) {
        const proof = new FormData()
        proof.set('supplierId', String(data.get('supplier')))
        proof.set('file', data.get('proof') as File)
        evidenceId = (await http.post<number>(root + '/replacement-proof', proof)).data
      }
      return http.post(root + '/cases', {
        kind,
        version: order.caseVersion ?? 0,
        reason: String(data.get('reason') ?? ''),
        idempotencyKey: idemKey,
        ...(replace && {
          supplierId: Number(data.get('supplier')),
          evidenceId,
          pricePerKg: Number(data.get('price')),
          validUntil: data.get('until'),
          acceptOverrun: data.has('overrun'),
          extend: data.has('extend'),
        }),
      }, { headers })
    },
    onSuccess: () => { reload(); setOpen(false) },
    onError: (err) => {
      const status = (err as { response?: { status?: number } })?.response?.status
      if (status === 409) reload()
    },
  })

  function send(e: FormEvent<HTMLFormElement>) {
    e.preventDefault()
    submit.mutate(new FormData(e.currentTarget))
  }

  const waitingText = order.waitingFor ? (WAITING_LABELS[order.waitingFor] ?? order.waitingFor) : null
  return (
    <div style={{ marginTop: 8 }}>
      <div style={{ display: 'flex', flexWrap: 'wrap', gap: 8, alignItems: 'center', marginBottom: 6 }}>
        {order.initialDeliveryDueAt && (
          <small className="rd-muted">Hạn giao lần đầu: <b>{formatDateTime(order.initialDeliveryDueAt)}</b></small>
        )}
        {order.extensionLimitAt && extUsed && <OpBadge tone="info">Đã dùng gia hạn (tối đa D10)</OpBadge>}
        {supUsed && <OpBadge tone="info">Đã thay vựa 1/1</OpBadge>}
        {waitingText && <OpBadge tone="warn">{waitingText}</OpBadge>}
        <OpBtn sm variant="ghost" type="button" onClick={() => setOpen(!open)}>
          {open ? 'Đóng' : pending ? 'Cập nhật / rút đề nghị' : 'Báo sự cố mua nguồn'}
        </OpBtn>
      </div>

      {order.blockedReasons && order.blockedReasons.length > 0 && (
        <OpNote tone="warn">{order.blockedReasons.join(' ')}</OpNote>
      )}

      {pending && !open && (
        <OpNote tone="info">
          Đề nghị đang chờ Admin: <b>{pending.Kind}</b> — {pending.Reason}
        </OpNote>
      )}

      {open && (
        <form onSubmit={send} className="op-stack" style={{ gap: 10, padding: 14, borderRadius: 8, border: '1px solid var(--line)', marginTop: 8 }}><FormErrors error={submit.error}>
          {pending ? (
            <>
              <OpNote tone="info">
                Đang có đề nghị <b>{pending.Kind}</b>: {pending.Reason}
              </OpNote>
              <Field name="action" label="Thao tác">
                <Select value={supplementAction} onChange={(e) => setSupplementAction(e.target.value as 'Supplement' | 'Withdraw')}>
                  <option value="Supplement">Bổ sung giải trình / chứng cứ</option>
                  <option value="Withdraw">Rút đề nghị</option>
                </Select>
              </Field>
              <Field name="reason" label="Nội dung" required>
                <TextArea name="reason" required minLength={3} maxLength={300} rows={2} />
              </Field>
            </>
          ) : (
            <>
              <Field name="kind" label="Loại đề nghị">
                <Select value={kind} onChange={(e) => setKind(e.target.value)}>
                  {!extUsed && <option value="Extend">Gia hạn giao lần đầu (tối đa D10)</option>}
                  {!supUsed && <option value="ReplaceSupplier">Thay nhà cung cấp (tối đa 1 lần)</option>}
                  <option value="ScheduleSupport">Hỗ trợ lịch / báo QC vắng</option>
                  <option value="UnableToSource">Dừng mua và đối soát</option>
                </Select>
              </Field>
              <Field name="reason" label="Lý do" required>
                <TextArea name="reason" required minLength={3} maxLength={300} rows={2} />
              </Field>
              {kind === 'ReplaceSupplier' && (
                <fieldset className="op-stack" style={{ gap: 10, border: '1px solid var(--line)', borderRadius: 8, padding: 12 }}>
                  <legend className="op-label">So sánh vựa cũ ({order.supplierName}) và vựa thay thế</legend>
                  <small className="rd-muted">
                    Giữ nguyên: {order.quantity} con · giá cũ {formatVnd(order.unitPrice)}/kg · công nợ {order.creditDays ?? 7} ngày · giao bù {order.replacementWindowHours ?? 24} giờ.
                  </small>
                  <Field name="supplierId" label="Vựa thay thế" required>
                    <Select name="supplier" required defaultValue="">
                      <option value="">Chọn vựa đã xác minh</option>
                      {suppliers.data?.filter((p) => p.partyId !== order.supplierPartyId).map((p) => (
                        <option key={p.partyId} value={p.partyId}>{p.legalName}</option>
                      ))}
                    </Select>
                  </Field>
                  <div className="op-form__row">
                    <Field name="pricePerKg" label="Giá mới (đ/kg)" required>
                      <Input type="number" name="price" required min={1} max={100000000} />
                    </Field>
                    <Field name="validUntil" label="Giữ giá đến" required>
                      <Input type="date" name="until" required />
                    </Field>
                  </div>
                  <Field name="evidenceId" label="Chứng từ vựa cũ ngừng giao và thoả thuận mới" required>
                    <Input type="file" name="proof" required />
                  </Field>
                  <label className="op-inline" style={{ alignItems: 'flex-start', gap: 8, cursor: 'pointer' }}>
                    <input type="checkbox" name="overrun" required style={{ marginTop: 3 }} />
                    <span>Trại chịu phần vượt ngân sách (nếu có) và giữ quy cách, công nợ, hạn giao bù đã chốt.</span>
                  </label>
                  {!extUsed && (
                    <label className="op-inline" style={{ alignItems: 'flex-start', gap: 8, cursor: 'pointer' }}>
                      <input type="checkbox" name="extend" style={{ marginTop: 3 }} />
                      <span>Đề nghị gia hạn giao lần đầu đến D10 cùng lúc</span>
                    </label>
                  )}
                </fieldset>
              )}
            </>
          )}
          <div className="op-inline">
            <OpBtn sm disabled={submit.isPending}>{submit.isPending ? 'Đang gửi…' : 'Gửi yêu cầu'}</OpBtn>
          </div>
          <ErrorNote error={submit.error} />
        </FormErrors></form>
      )}
    </div>
  )
}
