/* Hai việc giao hàng cần Quản trị viên: trại xin huỷ đợt khi còn đủ cua (GET /api/admin/tranche-cancellations, POST /api/admin/delivery-tranches/{id}/cancel-decision),
   và cua khách không nhận mà trại quá hạn xác nhận đã về (GET /api/admin/crab-returns). Không có việc nào thì ẩn. */
import { useState } from 'react'
import type { OrderDeliveriesResponse, OverdueCrabReturnResponse, ReturnDecisionRequest, ShipmentResponse, TrancheCancellationResponse } from '../../../shared/api/api.gen'
import { Field, OpBtn, OpConfirm, OpError, OpKv, OpLoading, OpModal, OpNote, OpPanel, OpTable, RadioCards, TextArea, formatDateTime, formatVnd, useBlobUrl, useGet, useSend } from '../../../shared/ui/console'
import { LotName } from '../../../shared/lots/lots'
import { shortCode } from '../../../shared/lib/shortCode'
import { ExcludedCrabsForm } from '../../operator/sales/ShipmentForms'
import { Cell } from './shared'

export default function DeliveryCases() {
  const cancels = useGet<TrancheCancellationResponse[]>('/api/admin/tranche-cancellations')
  const returns = useGet<OverdueCrabReturnResponse[]>('/api/admin/crab-returns')
  const [cancel, setCancel] = useState<TrancheCancellationResponse | null>(null)
  const [back, setBack] = useState<OverdueCrabReturnResponse | null>(null)

  return (
    <>
      {cancels.error && <OpError error={cancels.error} onRetry={() => void cancels.refetch()} />}
      {!!cancels.data?.length && (
        <OpPanel accent title="Trại xin huỷ đợt giao">
          <OpTable rows={cancels.data} rowKey={(r) => r.trancheId} columns={[
            { key: 'order', header: 'Đơn', cell: (r) => <Cell main={<b>{shortCode(r.orderNo)} · đợt {r.seq}</b>} sub={<LotName code={r.batchCode} />} /> },
            { key: 'reason', header: 'Lý do của trại', cell: (r) => r.reason },
            { key: 'who', header: 'Khách và trại', cell: (r) => <Cell main={`${r.customerName} · ${r.customerPhone}`} sub={r.farmName} /> },
            { key: 'at', header: 'Hẹn giao', cell: (r) => <Cell main={formatDateTime(r.promisedAt)} sub={`có ${r.readyCrabs ?? 0}/${r.crabs} con`} /> },
            { key: 'refund', header: 'Hoàn cọc nếu duyệt', num: true, cell: (r) => formatVnd(r.depositRefund) },
            { key: 'go', header: '', cell: (r) => <OpBtn sm onClick={() => setCancel(r)}>Quyết định</OpBtn> },
          ]} />
        </OpPanel>
      )}
      {returns.error && <OpError error={returns.error} onRetry={() => void returns.refetch()} />}
      {!!returns.data?.length && (
        <OpPanel accent title="Trại quá hạn xác nhận cua về">
          <OpTable rows={returns.data} rowKey={(r) => r.shipmentNo} columns={[
            { key: 'order', header: 'Đơn', cell: (r) => <Cell main={<b>{shortCode(r.orderNo)}</b>} sub={<>Chuyến {shortCode(r.shipmentNo)} · <LotName code={r.batchCode} /></>} /> },
            { key: 'farm', header: 'Trại', cell: (r) => r.farmName },
            { key: 'crabs', header: 'Chưa xác nhận', num: true, cell: (r) => `${r.crabs} con` },
            { key: 'due', header: 'Hạn', cell: (r) => formatDateTime(r.dueAt) },
            { key: 'go', header: '', cell: (r) => <OpBtn sm onClick={() => setBack(r)}>Kiểm tra</OpBtn> },
          ]} />
        </OpPanel>
      )}
      {cancel && <CancelDecision key={cancel.trancheId} item={cancel} onClose={() => setCancel(null)} />}
      {back && <CrabReturnDialog item={back} onClose={() => setBack(null)} />}
    </>
  )
}

function CancelDecision({ item, onClose }: { item: TrancheCancellationResponse; onClose: () => void }) {
  const [choice, setChoice] = useState<'accept' | 'reject' | null>(null)
  const [decision, setDecision] = useState('')
  const accept = choice === 'accept'
  const send = useSend<OrderDeliveriesResponse, ReturnDecisionRequest>('post', `/api/admin/delivery-tranches/${item.trancheId}/cancel-decision`, {
    quietError: true, success: accept ? 'Đã huỷ đợt và lập lệnh hoàn cọc.' : 'Đã yêu cầu trại giao như đã hẹn.', onSuccess: onClose,
  })
  return (
    <OpConfirm title="Trại xin huỷ đợt giao" sub={`Đơn ${shortCode(item.orderNo)} · đợt ${item.seq}`} wide
      confirmLabel={accept ? 'Duyệt huỷ, hoàn cọc' : 'Chốt quyết định'} disabled={choice === null || decision.trim().length < 3}
      pending={send.isPending} error={send.error} onClose={onClose} onConfirm={() => send.mutate({ accept, decision: decision.trim() })}>
      <OpKv items={[
        { label: 'Khách', value: `${item.customerName} · ${item.customerPhone}` },
        { label: 'Trại', value: item.farmName },
        { label: 'Lý do của trại', value: item.reason },
        { label: 'Cua trại đang có', value: `${item.readyCrabs ?? 0}/${item.crabs} con` },
        { label: 'Hoàn cọc nếu duyệt', value: formatVnd(item.depositRefund) },
      ]} />
      <OpNote tone="info">{(item.readyCrabs ?? 0) >= item.crabs ? 'Trại vẫn còn đủ cua' : (item.readyCrabs ?? 0) > 0 ? 'Trại chỉ thiếu ít cua, vẫn giao được phần đang có nếu khách đồng ý' : 'Lô chưa phân hạng xong nên chưa biết thiếu hay đủ cua'}. Bạn xem lý do có chính đáng không, và gọi cho khách trước khi quyết định.</OpNote>
      <RadioCards value={choice} onChange={setChoice} options={[
        { value: 'accept', label: 'Duyệt huỷ', hint: 'Khi trại thật sự không giao được. Khách được hoàn cọc của đợt này.' },
        { value: 'reject', label: 'Không duyệt', hint: 'Khi khách đổi ý rồi nhờ trại huỷ giúp, hoặc trại chỉ thiếu ít cua và vẫn giao được. Đợt giao giữ nguyên.' },
      ]} />
      <Field name="decision" label="Căn cứ quyết định" required hint="Trại đọc được nội dung này nếu bạn không duyệt.">
        <TextArea rows={3} maxLength={300} value={decision} onChange={(e) => setDecision(e.target.value)} />
      </Field>
    </OpConfirm>
  )
}

function CrabReturnDialog({ item, onClose }: { item: OverdueCrabReturnResponse; onClose: () => void }) {
  const shipment = useGet<ShipmentResponse>(`/api/shipments/${encodeURIComponent(item.shipmentNo)}`)
  const s = shipment.data
  return (
    <OpModal title="Cua chưa xác nhận về trại" sub={`Đơn ${shortCode(item.orderNo)} · ${item.farmName}`} onClose={onClose} wide>
      {shipment.isError ? <OpError error={shipment.error} onRetry={() => void shipment.refetch()} /> : !s ? <OpLoading /> : <>
        {s.hasReturnPhoto && <ReturnPhoto no={s.shipmentNo} />}
        {(s.unresolvedCrabCodes?.length ?? 0) > 0 ? <ExcludedCrabsForm key={s.unresolvedCrabCodes!.join()} s={s} specOf={() => undefined} admin /> : <p>Đã xác nhận đủ từng con.</p>}
      </>}
    </OpModal>
  )
}

function ReturnPhoto({ no }: { no: string }) {
  const { url } = useBlobUrl(`/api/shipments/${encodeURIComponent(no)}/photos/return`)
  return url ? <img src={url} alt="Ảnh trại chụp khi đối soát cua" style={{ maxWidth: '100%', maxHeight: 280 }} /> : null
}
