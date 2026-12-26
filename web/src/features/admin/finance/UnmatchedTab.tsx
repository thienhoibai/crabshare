import { useState, type ReactNode } from 'react'
import { Link } from 'react-router'
import type { UseQueryResult } from '@tanstack/react-query'
import type {
  MatchContributionOption, MatchContributionRequest, MatchedContributionResponse, MatchedOrderResponse, MatchOrderOption, MatchOrderRequest,
  PagedResultOfUnmatchedTransactionResponse, RefundedTransactionResponse, RefundTransactionRequest, UnmatchedTransactionResponse,
} from '../../../shared/api/api.gen'
import {
  DateRange, Field, Money, OpBadge, OpBtn, OpConfirm, OpDl, OpNote, OpPanel, OpTable,
  Pager, QueryView, SearchBox, Select, StatusBadge, TextArea, formatDateTime, formatVnd, label, useGet, useSend, useUrlFilters,
} from '../../../shared/ui/console'
import { Cell } from '../quality/shared'
import { LotName } from '../../../shared/lots/lots'
import { shortCode } from '../../../shared/lib/shortCode'

const NOTE_MIN = 5
const NOTE_MAX = 300

interface DialogProps {
  transaction: UnmatchedTransactionResponse
  onClose: () => void
  /** Đóng hộp và hiện câu báo kết quả phía trên bảng. */
  onDone: (message: ReactNode) => void
}

const contributionKey = (c: MatchContributionOption) => `contribution-${c.contributionId}`

function MatchDialog({ transaction, onClose, onDone }: DialogProps) {
  const base = `/api/admin/payments/unmatched/${transaction.transactionId}`
  // Luôn hỏi lại máy chủ: người khác có thể vừa giữ chỗ cùng số tiền, hoặc chỗ giữ vừa hết hạn.
  const contributions = useGet<MatchContributionOption[]>(`${base}/contributions`, undefined, { staleTime: 0 })
  const orders = useGet<MatchOrderOption[]>(`${base}/orders`, undefined, { staleTime: 0 })
  const [picked, setPicked] = useState<string | null>(null)
  const [note, setNote] = useState('')

  // Chỉ chọn sẵn một lần, khi danh sách mới về có đúng một khoản. Sau đó khoản đang chọn không tự đổi sang người khác.
  if (picked === null && contributions.isSuccess && orders.isSuccess && !contributions.isFetching && !orders.isFetching) {
    const keys = [...contributions.data.map(contributionKey), ...orders.data.map((o) => o.orderNo)]
    setPicked(keys.length === 1 ? keys[0] : '')
  }
  const contribution = contributions.data?.find((c) => contributionKey(c) === picked)
  const order = orders.data?.find((o) => o.orderNo === picked)

  const matchContribution = useSend<MatchedContributionResponse, MatchContributionRequest>('post', `${base}/match-contribution`, {
    quietError: true,
    onSuccess: (res) => onDone(<>
      Đã ghép {formatVnd(res.amount)} vào khoản góp của {res.investorName}.{' '}
      {res.confirmed ? 'Khoản góp đã được xác nhận.' : 'Khoản góp đang chờ đủ chữ ký.'}
    </>),
  })
  const matchOrder = useSend<MatchedOrderResponse, MatchOrderRequest>('post', `${base}/match`, {
    quietError: true,
    onSuccess: (res) => onDone(<>
      Đã ghép giao dịch vào đơn {shortCode(res.orderNo)}.{' '}
      {res.settlementId != null && <Link className="op-link" to={`/admin/settlements/${res.settlementId}`}>Mở bảng quyết toán</Link>}
    </>),
  })
  const pending = matchContribution.isPending || matchOrder.isPending
  const ready = contribution ? note.trim().length >= NOTE_MIN : !!order

  return (
    <OpConfirm wide title="Ghép tiền" sub={<><LotName code={transaction.batchCode} /> · {transaction.providerTxnId}</>}
      confirmLabel="Xác nhận ghép" pending={pending} error={matchContribution.error ?? matchOrder.error}
      disabled={!ready || contributions.isError || orders.isError} onClose={onClose}
      onConfirm={() => {
        if (contribution) matchContribution.mutate({ contributionId: contribution.contributionId, note: note.trim() })
        else if (order) matchOrder.mutate({ orderNo: order.orderNo })
      }}>
      <QueryView query={contributions}>
        {(people) => (
          <QueryView query={orders}>
            {(sales) => people.length + sales.length === 0
              ? <OpNote>Lô này không có khoản góp hay đơn nào đang chờ đúng {formatVnd(transaction.amount)}. Đóng hộp này rồi bấm “Hoàn tiền” để trả lại người chuyển.</OpNote>
              : <>
                  <Field name={order ? 'orderNo' : 'contributionId'} label="Khoản cần ghép">
                    <Select value={contribution || order ? picked! : ''} disabled={pending} style={{ textOverflow: 'ellipsis' }}
                      onChange={(e) => { matchContribution.reset(); matchOrder.reset(); setPicked(e.target.value) }}>
                      <option value="" disabled>Chọn khoản cần ghép</option>
                      {people.map((c) => (
                        <option key={contributionKey(c)} value={contributionKey(c)}>
                          {`${c.investorName} · ${formatVnd(c.amount)} · giữ chỗ tới ${formatDateTime(c.expiresAt)}`}
                        </option>
                      ))}
                      {sales.map((o) => <option key={o.orderNo} value={o.orderNo}>Đơn {shortCode(o.orderNo)}</option>)}
                    </Select>
                  </Field>
                  {contribution && <>
                    <OpDl items={[
                      { label: 'Người góp', value: contribution.investorName },
                      { label: 'Số tiền', value: formatVnd(contribution.amount) },
                      { label: 'Giữ chỗ từ', value: formatDateTime(contribution.reservedAt) },
                      { label: 'Giữ chỗ tới', value: formatDateTime(contribution.expiresAt) },
                    ]} />
                    <Field name="note" label="Căn cứ ghép" required
                      hint={`Ít nhất ${NOTE_MIN} ký tự. Ví dụ: người góp gửi biên lai chuyển khoản. Đúng số tiền chưa chắc là đúng người.`}>
                      <TextArea rows={2} maxLength={NOTE_MAX} value={note} disabled={pending} onChange={(e) => setNote(e.target.value)} />
                    </Field>
                  </>}
                  {order && <OpDl items={[
                    { label: 'Giá trị đơn', value: formatVnd(order.totalAmount) },
                    { label: 'Đã đối soát', value: formatVnd(order.matchedAmount) },
                    { label: 'Ghép từ giao dịch này', value: formatVnd(transaction.amount) },
                    { label: 'Còn thiếu sau khi ghép', value: formatVnd(order.totalAmount - order.matchedAmount - transaction.amount) },
                  ]} />}
                </>}
          </QueryView>
        )}
      </QueryView>
    </OpConfirm>
  )
}

function RefundDialog({ transaction, onClose, onDone }: DialogProps) {
  const [note, setNote] = useState('')
  const refund = useSend<RefundedTransactionResponse, RefundTransactionRequest>('post', `/api/admin/payments/unmatched/${transaction.transactionId}/refund`, {
    quietError: true,
    onSuccess: (res) => onDone(<>
      Đã lập lệnh hoàn {formatVnd(res.amount)}, chưa gửi.{' '}
      <Link className="op-link" to="/admin/finance?type=Refund">Gửi ở tab Lệnh chi</Link>
    </>),
  })
  return (
    <OpConfirm title="Hoàn tiền" sub={<LotName code={transaction.batchCode} />}
      confirmLabel="Xác nhận hoàn" pending={refund.isPending} error={refund.error}
      disabled={note.trim().length < NOTE_MIN} onClose={onClose}
      onConfirm={() => refund.mutate({ note: note.trim() })}>
      <OpDl items={[
        { label: 'Nội dung chuyển khoản', value: <span className="ab-wrap">{transaction.content ?? 'Không có nội dung'}</span> },
        { label: 'Mã giao dịch ngân hàng', value: <span className="op-mono ab-wrap">{transaction.providerTxnId}</span> },
        { label: 'Số tiền hoàn', value: formatVnd(transaction.amount), total: true },
      ]} />
      <OpNote>Tiền về đúng tài khoản đã chuyển, theo mã giao dịch ngân hàng ở trên. Xác nhận xong, bạn còn phải gửi lệnh hoàn ở tab “Lệnh chi”.</OpNote>
      <Field name="note" label="Lý do hoàn" required hint={`Ít nhất ${NOTE_MIN} ký tự`}>
        <TextArea rows={2} maxLength={NOTE_MAX} value={note} disabled={refund.isPending} onChange={(e) => setNote(e.target.value)} />
      </Field>
    </OpConfirm>
  )
}

export default function UnmatchedTab({ query }: { query: UseQueryResult<PagedResultOfUnmatchedTransactionResponse> }) {
  const [open, setOpen] = useState<{ Dialog: typeof MatchDialog; transaction: UnmatchedTransactionResponse } | null>(null)
  const [done, setDone] = useState<ReactNode>(null)
  const start = (Dialog: typeof MatchDialog, transaction: UnmatchedTransactionResponse) => { setDone(null); setOpen({ Dialog, transaction }) }
  const filters = useUrlFilters()
  const q = filters.get('q')
  const matchStatus = filters.get('matchStatus')
  const from = filters.get('from')
  const to = filters.get('to')
  const filtered = !!(q || matchStatus || from || to)
  return (
    <>
      <div className="op-toolbar">
        <SearchBox label="Tìm giao dịch" placeholder="Nội dung chuyển khoản, số tiền, tên Lô hoặc mã giao dịch" value={q} onSearch={(term) => filters.set({ q: term })} />
        <Select aria-label="Phân loại" value={matchStatus} onChange={(e) => filters.set({ matchStatus: e.target.value })}>
          <option value="">Mọi phân loại</option>
          {['Unmatched', 'LatePayment'].map((s) => <option key={s} value={s}>{label('match', s)}</option>)}
        </Select>
        <DateRange label="Ngày tiền vào" from={from} to={to} onChange={filters.set} />
        {filtered && <OpBtn variant="ghost" sm onClick={() => filters.set({ q: null, matchStatus: null, from: null, to: null })}>Bỏ lọc</OpBtn>}
      </div>
      <QueryView query={query}>
        {(page) => (
          <OpPanel
            title="Giao dịch chờ đối soát"
            subtitle="Chưa khớp: sai mã, sai tài khoản hoặc sai số tiền. Sẽ hoàn: tiền về sau hạn, cọc hoặc vốn góp chuyển sai số tiền, và tiền Admin chọn hoàn; đã có sẵn lệnh hoàn."
            action={page.items.some((t) => t.matchStatus === 'LatePayment') ? <a className="op-link" href="/admin/finance?type=Refund">Xem lệnh hoàn tiền</a> : undefined}
          >
            {done && <div role="status"><OpNote tone="ok">{done}</OpNote></div>}
            <OpTable
              rows={page.items}
              rowKey={(t) => t.transactionId}
              empty={filtered ? 'Không có giao dịch nào khớp bộ lọc' : 'Mọi giao dịch tiền vào đều đã khớp'}
              columns={[
                { key: 'txn', header: 'Giao dịch', cell: (t) => <Cell main={<span className="ab-wrap">{t.content ?? 'Không có nội dung'}</span>} sub={<span className="op-mono ab-wrap">{t.providerTxnId}</span>} /> },
                { key: 'batch', header: 'Lô', cell: (t) => <LotName code={t.batchCode} bare /> },
                { key: 'amount', header: 'Số tiền vào', num: true, cell: (t) => <Money value={t.amount} /> },
                { key: 'status', header: 'Phân loại', cell: (t) => <StatusBadge kind="match" value={t.matchStatus} /> },
                { key: 'time', header: 'Thời điểm', cell: (t) => formatDateTime(t.occurredAt) },
                {
                  key: 'request', header: 'Khoản thu gần khớp',
                  cell: (t) => {
                    if (!t.paymentRequestReference) return <span className="op-muted">Không có mã</span>
                    const diff = t.paymentRequestAmount === null ? 0 : t.amount - t.paymentRequestAmount
                    return (
                      <Cell
                        main={
                          <span className="op-inline">
                            <span className="op-mono">{t.paymentRequestReference}</span>
                            {diff !== 0 && <OpBadge tone="danger">{diff > 0 ? 'Thừa' : 'Thiếu'} {formatVnd(Math.abs(diff))}</OpBadge>}
                          </span>
                        }
                        sub={[
                          t.paymentRequestAmount !== null ? `Cần thu ${formatVnd(t.paymentRequestAmount)}` : null,
                          t.paymentRequestStatus ? label('payment', t.paymentRequestStatus) : null,
                        ].filter(Boolean).join(' · ')}
                      />
                    )
                  },
                },
                { key: 'action', header: 'Thao tác', cell: t => t.matchStatus === 'Unmatched'
                  ? <span className="op-inline">
                      <OpBtn sm variant="outline" onClick={() => start(MatchDialog, t)}>Ghép tiền</OpBtn>
                      <OpBtn sm variant="outline" onClick={() => start(RefundDialog, t)}>Hoàn tiền</OpBtn>
                    </span>
                  : null },
              ]}
            />
            <Pager page={page.page} pageSize={page.pageSize} total={page.total} onChange={(n) => filters.set({ page: n })} />
            {open && <open.Dialog key={open.transaction.transactionId} transaction={open.transaction}
              onClose={() => setOpen(null)} onDone={(message) => { setOpen(null); setDone(message) }} />}
          </OpPanel>
        )}
      </QueryView>
    </>
  )
}
