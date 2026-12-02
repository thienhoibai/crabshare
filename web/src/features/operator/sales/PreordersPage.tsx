/* /operator/preorders — Đơn đặt trước và yêu cầu báo phí giao xa của hộ nuôi.
   Lập chuyến giao ở mục giao hàng của từng Lô. */
import { useState } from 'react'
import { ChevronLeft, ChevronRight } from 'lucide-react'
import type { DeliveryQuoteDecisionRequest, DeliveryQuoteResponse, PagedResultOfPreorderResponse } from '../../../shared/api/api.gen'
import {
  Field, NumberInput, OpBtn, OpDl, OpFacts, OpHeading, OpModal, OpNote, OpPanel, OpTable, QueryView, Select, TextArea,
  errorMessage, formatDate, formatVnd, label, useGet, useSend,
} from '../../../shared/ui/console'
import { PreorderTable } from './PreorderTable'
import { isOpened, useMyBatches } from './common'

const PAGE_SIZE = 50
const STATUSES = ['PendingDeposit', 'Deposited', 'Confirmed', 'Delivering', 'Delivered', 'Completed', 'CancelRequested', 'Cancelled', 'Forfeited', 'Refunded']
const HOLDING = ['Deposited', 'Confirmed', 'Delivering']

function QuoteDecisionModal({ quote, accept, onClose, onDone }: {
  quote: DeliveryQuoteResponse
  accept: boolean
  onClose: () => void
  onDone: () => void
}) {
  const [terms, setTerms] = useState(accept ? 'Giao xe lạnh đóng thùng xốp, nhận trong ngày' : '')
  const [fees, setFees] = useState<Record<number, number | null>>({})
  const valid = terms.trim().length >= 3 && (!accept || (
    quote.tranches.every((t, idx) => fees[t.seq ?? idx + 1] != null) && Object.values(fees).some(fee => fee != null && fee > 0)
  ))
  const decide = useSend<DeliveryQuoteResponse, DeliveryQuoteDecisionRequest>(
    'post',
    `/api/operators/me/preorder-delivery-quotes/${quote.quoteId}/decision`,
    {
      success: accept ? 'Đã gửi điều kiện và phụ phí giao xa cho khách.' : 'Đã từ chối yêu cầu giao xa.',
      quietError: true,
      onSuccess: () => { onDone(); onClose() },
    },
  )

  const submit = () => {
    if (!valid) return
    decide.mutate({
      accept,
      terms: terms.trim(),
      fees: accept ? quote.tranches.map((t, idx) => ({ seq: t.seq ?? idx + 1, deliveryFee: fees[t.seq ?? idx + 1] ?? 0 })) : null,
    })
  }

  return (
    <OpModal title={accept ? `Báo điều kiện & phụ phí · Lô ${quote.batchCode}` : `Từ chối giao xa · Lô ${quote.batchCode}`} onClose={onClose} wide>
      <div className="op-stack" style={{ gap: 12 }}>
        <p><b>Địa chỉ giao:</b> {quote.deliveryAddress} ({quote.distanceKm} km)</p>
        <OpDl items={quote.tranches.map((tranche) => ({
          label: `Đợt ${tranche.seq} · ${formatDate(tranche.dueDate)}`,
          value: tranche.lines.map((line) => `${line.specCode}: ${line.qtyCrabs != null ? `${line.qtyCrabs} con` : `${line.qtyKg} kg`}`).join(', '),
        }))} />
        <Field label={accept ? 'Điều kiện giao xa' : 'Lý do từ chối'} required>
          <TextArea value={terms} maxLength={500} onChange={(e) => setTerms(e.target.value)} />
        </Field>
        {accept && quote.tranches.map((t, idx) => {
          const seq = t.seq ?? idx + 1
          return (
            <Field key={seq} label={`Phụ phí đợt ${seq} (giao ${formatDate(t.dueDate)})`}>
              <NumberInput unit="đ" max={100_000_000} value={fees[seq] ?? null} onChange={(v) => setFees((prev) => ({ ...prev, [seq]: v }))} />
            </Field>
          )
        })}
        {accept && <small className="rd-muted">Nhập phí cho từng đợt. Tổng phụ phí giao xa phải lớn hơn 0 đ.</small>}
        {decide.isError && <OpNote tone="danger">{errorMessage(decide.error)}</OpNote>}
        <div className="op-modal__foot">
          <OpBtn type="button" variant="ghost" onClick={onClose}>Đóng</OpBtn>
          <OpBtn type="button" variant={accept ? 'primary' : 'danger'} disabled={!valid || decide.isPending} onClick={submit}>
            {decide.isPending ? 'Đang gửi…' : accept ? 'Gửi điều kiện & phụ phí' : 'Xác nhận từ chối'}
          </OpBtn>
        </div>
      </div>
    </OpModal>
  )
}

export default function PreordersPage() {
  const [batchCode, setBatchCode] = useState('')
  const [status, setStatus] = useState('')
  const [page, setPage] = useState(1)
  const [quoteAction, setQuoteAction] = useState<{ quote: DeliveryQuoteResponse; accept: boolean } | null>(null)
  const batches = useMyBatches()
  const orders = useGet<PagedResultOfPreorderResponse>('/api/operators/me/preorders', { batchCode, page, pageSize: PAGE_SIZE })
  const quotes = useGet<DeliveryQuoteResponse[]>('/api/operators/me/preorder-delivery-quotes')
  const pick = (code: string) => { setBatchCode(code); setPage(1) }

  const pendingQuotes = (quotes.data ?? []).filter((q) => !batchCode || q.batchCode === batchCode)

  return (
    <>
      <OpHeading eyebrow="Bán và giao" title="Đơn đặt trước" description="Chọn đơn để xem địa chỉ nhận, khoảng cách và lịch giao." />

      {pendingQuotes.length > 0 && (
        <OpPanel title="Yêu cầu giao xa" subtitle="Khách ở xa cần bạn báo điều kiện vận chuyển & phụ phí theo từng đợt (hiệu lực tối đa 48 giờ).">
          <OpTable
            rows={pendingQuotes}
            rowKey={(q) => q.quoteId}
            columns={[
              { key: 'batch', header: 'Lô', cell: (q) => <b>{q.batchCode}</b> },
              { key: 'addr', header: 'Địa chỉ giao', cell: (q) => <>{q.deliveryAddress}<span className="os-sub">{q.distanceKm} km</span></> },
              { key: 'tranches', header: 'Đợt giao', cell: (q) => `${q.tranches.length} đợt` },
              {
                key: 'status', header: 'Trạng thái',
                cell: (q) => q.status === 'Requested' ? 'Chờ báo phí' : `Đã báo ${formatVnd(q.totalDeliveryFee ?? 0)}`,
              },
              {
                key: 'act', header: '',
                cell: (q) => q.status === 'Requested' ? (
                  <div className="op-inline">
                    <OpBtn sm onClick={() => setQuoteAction({ quote: q, accept: true })}>Báo phí</OpBtn>
                    <OpBtn sm variant="ghost" onClick={() => setQuoteAction({ quote: q, accept: false })}>Từ chối</OpBtn>
                  </div>
                ) : null,
              },
            ]}
          />
        </OpPanel>
      )}

      <QueryView query={orders}>
        {(data) => {
          const rows = status ? data.items.filter((o) => o.status === status) : data.items
          const pages = Math.max(1, Math.ceil(data.total / data.pageSize))
          const active = data.items.filter((o) => HOLDING.includes(o.status))
          return (
            <>
              <OpFacts items={[
                { label: 'Số đơn', value: data.total },
                { label: 'Đang giữ hàng', value: `${active.length} đơn`, tone: 'info' },
                { label: 'Số con đang giữ', value: `${active.reduce((n, o) => n + o.convertedCrabs, 0)} con` },
                { label: 'Giá trị ước tính', value: formatVnd(active.reduce((n, o) => n + o.estimatedValue, 0)) },
              ]} />
              <div className="op-toolbar">
                <Select value={batchCode} onChange={(e) => pick(e.target.value)} aria-label="Lọc theo Lô">
                  <option value="">Tất cả Lô</option>
                  {(batches.data?.items ?? []).filter((b) => isOpened(b.status)).map((b) => <option key={b.batchCode} value={b.batchCode}>{b.batchCode} · {b.title}</option>)}
                </Select>
                <Select value={status} onChange={(e) => setStatus(e.target.value)} aria-label="Lọc theo trạng thái đơn">
                  <option value="">Mọi trạng thái</option>
                  {STATUSES.map((s) => <option key={s} value={s}>{label('order', s)}</option>)}
                </Select>
              </div>
              <OpPanel>
                <PreorderTable rows={rows} showBatch empty={status || batchCode ? 'Không có đơn nào khớp bộ lọc' : 'Chưa có khách đặt trước'} />
                {pages > 1 && (
                  <div className="op-pager">
                    <span>{data.total} đơn</span>
                    <div>
                      <button type="button" className="rd-iconbtn" onClick={() => setPage(page - 1)} disabled={page <= 1} aria-label="Trang trước"><ChevronLeft size={18} /></button>
                      Trang {data.page} / {pages}
                      <button type="button" className="rd-iconbtn" onClick={() => setPage(page + 1)} disabled={page >= pages} aria-label="Trang sau"><ChevronRight size={18} /></button>
                    </div>
                  </div>
                )}
              </OpPanel>
            </>
          )
        }}
      </QueryView>

      {quoteAction && (
        <QuoteDecisionModal
          quote={quoteAction.quote}
          accept={quoteAction.accept}
          onClose={() => setQuoteAction(null)}
          onDone={() => { void quotes.refetch() }}
        />
      )}
    </>
  )
}
