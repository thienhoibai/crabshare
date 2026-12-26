import { useState } from 'react'
import { Link } from 'react-router'
import type { UseQueryResult } from '@tanstack/react-query'
import type {
  MatchedOrderResponse, MatchOrderOption, MatchOrderRequest, PagedResultOfUnmatchedTransactionResponse, UnmatchedTransactionResponse,
} from '../../../shared/api/api.gen'
import {
  DateRange, Field, Money, OpBadge, OpBtn, OpConfirm, OpDl, OpNote, OpPanel, OpTable,
  Pager, QueryView, SearchBox, Select, StatusBadge, formatDateTime, formatVnd, label, useGet, useSend, useUrlFilters,
} from '../../../shared/ui/console'
import { Cell } from '../quality/shared'
import { LotName } from '../../../shared/lots/lots'
import { shortCode } from '../../../shared/lib/shortCode'

function MatchDialog({ transaction, onClose, onMatched }: {
  transaction: UnmatchedTransactionResponse
  onClose: () => void
  onMatched: (result: MatchedOrderResponse) => void
}) {
  const [orderNo, setOrderNo] = useState('')
  const base = `/api/admin/payments/unmatched/${transaction.transactionId}`
  const options = useGet<MatchOrderOption[]>(`${base}/orders`)
  const orders = options.data ?? []
  const selected = orders.length === 1 ? orders[0] : orders.find(o => o.orderNo === orderNo)
  const match = useSend<MatchedOrderResponse, MatchOrderRequest>('post', `${base}/match`, {
    quietError: true, onSuccess: onMatched,
  })
  return (
    <OpConfirm title="Đối soát tiền vào" sub={<><LotName code={transaction.batchCode} /> · {transaction.providerTxnId}</>}
      confirmLabel="Xác nhận ghép" pending={match.isPending} error={match.error}
      disabled={!selected || options.isError} onClose={() => { if (!match.isPending) onClose() }}
      onConfirm={() => { if (selected) match.mutate({ orderNo: selected.orderNo }) }}>
      <QueryView query={options}>
        {list => list.length === 0
          ? <OpNote>Không có đơn đã thu tiền trong lô còn thiếu đúng {formatVnd(transaction.amount)} để ghép.</OpNote>
          : <>
              <Field name="orderNo" label="Đơn cần ghép">
                <Select value={selected?.orderNo ?? ''} disabled={match.isPending}
                  onChange={e => { match.reset(); setOrderNo(e.target.value) }}>
                  {list.length > 1 && <option value="">Chọn mã đơn</option>}
                  {list.map(o => <option key={o.orderNo} value={o.orderNo}>Đơn {shortCode(o.orderNo)}</option>)}
                </Select>
              </Field>
              {selected && <OpDl items={[
                { label: 'Giá trị đơn', value: formatVnd(selected.totalAmount) },
                { label: 'Đã đối soát', value: formatVnd(selected.matchedAmount) },
                { label: 'Ghép từ giao dịch này', value: formatVnd(transaction.amount) },
                { label: 'Còn thiếu sau khi ghép', value: formatVnd(selected.totalAmount - selected.matchedAmount - transaction.amount) },
              ]} />}
            </>}
      </QueryView>
    </OpConfirm>
  )
}

export default function UnmatchedTab({ query }: { query: UseQueryResult<PagedResultOfUnmatchedTransactionResponse> }) {
  const [transaction, setTransaction] = useState<UnmatchedTransactionResponse | null>(null)
  const [matched, setMatched] = useState<MatchedOrderResponse | null>(null)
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
            subtitle="Chưa khớp: sai mã, sai tài khoản hoặc sai số tiền. Sẽ hoàn: tiền về sau hạn hoặc cọc, vốn góp chuyển sai số tiền, đã có sẵn lệnh hoàn."
            action={page.items.some((t) => t.matchStatus === 'LatePayment') ? <a className="op-link" href="/admin/finance?type=Refund">Xem lệnh hoàn tiền</a> : undefined}
          >
            {matched && <div role="status"><OpNote tone="ok">
              Đã ghép giao dịch vào đơn {shortCode(matched.orderNo)}.{' '}
              {matched.settlementId != null && <Link className="op-link" to={`/admin/settlements/${matched.settlementId}`}>Mở bảng quyết toán</Link>}
            </OpNote></div>}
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
                  ? <OpBtn sm variant="outline" onClick={() => { setMatched(null); setTransaction(t) }}>Đối soát</OpBtn>
                  : null },
              ]}
            />
            <Pager page={page.page} pageSize={page.pageSize} total={page.total} onChange={(n) => filters.set({ page: n })} />
            {transaction && <MatchDialog key={transaction.transactionId} transaction={transaction}
              onClose={() => setTransaction(null)} onMatched={result => { setTransaction(null); setMatched(result) }} />}
          </OpPanel>
        )}
      </QueryView>
    </>
  )
}
