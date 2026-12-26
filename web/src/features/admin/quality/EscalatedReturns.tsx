/* Khách trả cả chuyến vì lỗi của trại mà trại quá hạn trả lời: Admin quyết hoàn cọc hay không
   (GET /api/admin/shipment-returns, POST /api/admin/shipments/{shipmentNo}/return-decision). Không có yêu cầu nào thì ẩn. */
import { useState } from 'react'
import type { EscalatedReturnResponse, ReturnDecisionRequest, ShipmentResponse } from '../../../shared/api/api.gen'
import { Field, OpBtn, OpConfirm, OpError, OpKv, OpNote, OpPanel, OpTable, RadioCards, TextArea, formatDateTime, formatVnd, useGet, useSend } from '../../../shared/ui/console'
import { Cell, formatKg } from './shared'
import { LotName } from '../../../shared/lots/lots'
import { shortCode } from '../../../shared/lib/shortCode'

export default function EscalatedReturns() {
  const returns = useGet<EscalatedReturnResponse[]>('/api/admin/shipment-returns')
  const [open, setOpen] = useState<EscalatedReturnResponse | null>(null)

  if (returns.error) return <OpError error={returns.error} onRetry={() => void returns.refetch()} />
  if (!returns.data?.length) return null
  return (
    <OpPanel accent title="Khách trả cả chuyến, trại không trả lời">
      <OpTable
        rows={returns.data}
        rowKey={(r) => r.shipmentNo}
        columns={[
          { key: 'order', header: 'Đơn', cell: (r) => <Cell main={<b>{shortCode(r.orderNo)}</b>} sub={<>Chuyến {shortCode(r.shipmentNo)} · <LotName code={r.batchCode} /></>} /> },
          { key: 'reason', header: 'Lý do của khách', cell: (r) => r.reason ?? '—' },
          { key: 'who', header: 'Khách và trại', cell: (r) => <Cell main={`${r.customerName} · ${r.customerPhone}`} sub={r.farmName} /> },
          { key: 'goods', header: 'Hàng trong chuyến', num: true, cell: (r) => `${r.crabs} con · ${formatKg(r.kg)}` },
          { key: 'deposit', header: 'Cọc của đơn', num: true, cell: (r) => formatVnd(r.depositAmount) },
          { key: 'at', header: 'Gửi lúc', cell: (r) => formatDateTime(r.submittedAt) },
          { key: 'go', header: '', cell: (r) => <OpBtn sm onClick={() => setOpen(r)}>Quyết định</OpBtn> },
        ]}
      />
      {open && <DecisionDialog key={open.shipmentNo} item={open} onClose={() => setOpen(null)} />}
    </OpPanel>
  )
}

function DecisionDialog({ item, onClose }: { item: EscalatedReturnResponse; onClose: () => void }) {
  const [choice, setChoice] = useState<'accept' | 'reject' | null>(null)
  const [decision, setDecision] = useState('')
  const accept = choice === 'accept'
  const send = useSend<ShipmentResponse, ReturnDecisionRequest>('post', `/api/admin/shipments/${encodeURIComponent(item.shipmentNo)}/return-decision`, {
    quietError: true,
    success: accept ? 'Đã cho trả hàng và lập lệnh hoàn cọc.' : 'Đã chốt: khách phải nhận hàng.',
    onSuccess: onClose,
  })
  return (
    <OpConfirm
      title="Quyết định yêu cầu trả hàng" sub={`Đơn ${shortCode(item.orderNo)}`} wide
      confirmLabel={accept ? 'Cho trả hàng, hoàn cọc' : 'Chốt quyết định'} variant={choice === 'reject' ? 'danger' : 'primary'}
      disabled={choice === null || decision.trim().length < 3} pending={send.isPending} error={send.error}
      onClose={onClose} onConfirm={() => send.mutate({ accept, decision: decision.trim() })}
    >
      <OpKv items={[
        { label: 'Khách', value: `${item.customerName} · ${item.customerPhone}` },
        { label: 'Trại', value: item.farmName },
        { label: 'Lý do của khách', value: item.reason },
      ]} />
      <RadioCards
        value={choice}
        onChange={setChoice}
        options={[
          { value: 'accept', label: 'Lỗi của trại', hint: 'Huỷ chuyến, hoàn cọc cho khách' },
          { value: 'reject', label: 'Trại không có lỗi', hint: 'Khách nhận hàng, bỏ thì mất cọc' },
        ]}
      />
      <Field name="decision" label="Căn cứ quyết định" required hint="Khách và trại đều đọc được.">
        <TextArea rows={3} maxLength={300} value={decision} onChange={(e) => setDecision(e.target.value)} />
      </Field>
      <OpNote tone="info">Quyết định cuối, không sửa lại được.</OpNote>
    </OpConfirm>
  )
}
