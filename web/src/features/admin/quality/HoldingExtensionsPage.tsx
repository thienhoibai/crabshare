/* /admin/holding-extensions — Đề nghị gia hạn lưu nuôi của người nuôi (GET /api/admin/holding-extensions?q=&status=&from=&to=&page=),
   Admin duyệt hoặc từ chối (POST …/{id}/decision). Duyệt thì ngày đến hạn của Lô dời theo; nhà đầu tư và khách đặt trước được báo. */
import { useState } from 'react'
import {
  DateRange, Field, OpBadge, OpBtn, OpConfirm, OpHeading, OpPanel, OpTable, OpTabs, Pager, QueryView, SearchBox, TextArea, formatDate, formatDateTime,
  useGet, useSend, useUrlFilters,
} from '../../../shared/ui/console'
import type { PagedResultOfHoldingExtensionResponse } from '../../../shared/api/api.gen'
import { extensionLabel, extensionTone, type HoldingExtension } from '../../operator/batch/tabs/HarvestSchedule'

type Tab = 'Pending' | 'Approved' | 'Rejected'
/** OpenAPI ghi trạng thái là chuỗi thường; kiểu của người nuôi liệt kê đủ ba trạng thái. */
type ExtensionPage = Omit<PagedResultOfHoldingExtensionResponse, 'items'> & { items: HoldingExtension[] }
const TABS = [
  { key: 'Pending', label: 'Chờ duyệt' },
  { key: 'Approved', label: 'Đã duyệt' },
  { key: 'Rejected', label: 'Đã từ chối' },
] as const

function DecisionDialog({ item, approve, onClose }: { item: HoldingExtension; approve: boolean; onClose: () => void }) {
  const [note, setNote] = useState('')
  const decide = useSend<HoldingExtension, { approve: boolean; note: string | null }>('post', `/api/admin/holding-extensions/${item.id}/decision`, {
    quietError: true,
    success: approve ? 'Đã duyệt gia hạn.' : 'Đã từ chối gia hạn.',
    onSuccess: onClose,
  })
  return (
    <OpConfirm
      title={approve ? 'Duyệt gia hạn' : 'Từ chối gia hạn'}
      sub={`${item.batchCode} · ${item.batchTitle}`}
      confirmLabel={approve ? 'Duyệt gia hạn' : 'Từ chối'}
      variant={approve ? 'primary' : 'danger'}
      pending={decide.isPending}
      error={decide.error}
      disabled={!approve && !note.trim()}
      onClose={onClose}
      onConfirm={() => decide.mutate({ approve, note: note.trim() || null })}
    >
      <p>
        Thêm {item.days} ngày: từ {formatDate(item.previousEndDate)} đến {formatDate(item.newEndDate)}. Lý do: {item.reason}.
      </p>
      {approve && <p className="rd-muted">Nhà đầu tư và khách đặt trước sẽ được báo ngày đến hạn mới.</p>}
      <Field label={approve ? 'Ghi chú cho người nuôi' : 'Lý do từ chối'} required={!approve}>
        <TextArea rows={3} maxLength={300} value={note} onChange={(e) => setNote(e.target.value)} />
      </Field>
    </OpConfirm>
  )
}

export default function HoldingExtensionsPage() {
  const filters = useUrlFilters()
  const tab: Tab = TABS.find((t) => t.key === filters.get('tab'))?.key ?? 'Pending'
  const q = filters.get('q')
  const from = filters.get('from')
  const to = filters.get('to')
  const filtered = !!(q || from || to)
  const [deciding, setDeciding] = useState<{ item: HoldingExtension; approve: boolean } | null>(null)
  const list = useGet<ExtensionPage>('/api/admin/holding-extensions', { q, status: tab, from, to, page: filters.page, pageSize: 20 })

  return (
    <>
      <OpHeading eyebrow="Vận hành" title="Gia hạn lưu nuôi" description="Người nuôi xin thêm ngày nuôi khi cua chưa đạt cỡ. Mỗi Lô được duyệt một lần." />
      <OpTabs items={TABS} value={tab} onChange={(key) => filters.set({ tab: key === 'Pending' ? null : key })} label="Lọc đề nghị gia hạn" />
      <div className="op-toolbar">
        <SearchBox label="Tìm đề nghị gia hạn" placeholder="Tên Lô, tên trại" value={q} onSearch={(term) => filters.set({ q: term })} />
        <DateRange label="Ngày gửi" from={from} to={to} onChange={filters.set} />
        {filtered && <OpBtn variant="ghost" sm onClick={() => filters.set({ q: null, from: null, to: null })}>Bỏ lọc</OpBtn>}
      </div>
      <OpPanel>
        <QueryView query={list}>
          {(page) => <>
            <OpTable
              rows={page.items}
              rowKey={(r) => String(r.id)}
              empty={filtered ? 'Không có đề nghị nào khớp' : tab === 'Pending' ? 'Không có đề nghị nào chờ duyệt' : 'Chưa có đề nghị nào'}
              columns={[
                { key: 'batch', header: 'Lô', cell: (r) => <><a className="op-link" href={`/admin/batches/${encodeURIComponent(r.batchCode)}`}>{r.batchCode}</a><br /><small>{r.batchTitle}</small></> },
                { key: 'days', header: 'Gia hạn', cell: (r) => <>{r.days} ngày<br /><small>{formatDate(r.previousEndDate)} → {formatDate(r.newEndDate)}</small></> },
                { key: 'reason', header: 'Lý do', cell: (r) => r.reason },
                { key: 'at', header: 'Gửi lúc', cell: (r) => formatDateTime(r.requestedAt) },
                { key: 'status', header: 'Trạng thái', cell: (r) => <><OpBadge tone={extensionTone[r.status]}>{extensionLabel[r.status]}</OpBadge>{r.decisionNote && <><br /><small>{r.decisionNote}</small></>}</> },
                { key: 'act', header: '', cell: (r) => r.status === 'Pending' ? (
                  <span className="op-inline">
                    <OpBtn sm onClick={() => setDeciding({ item: r, approve: true })}>Duyệt</OpBtn>
                    <OpBtn sm variant="ghost" onClick={() => setDeciding({ item: r, approve: false })}>Từ chối</OpBtn>
                  </span>
                ) : null },
              ]}
            />
            <Pager page={page.page} pageSize={page.pageSize} total={page.total} onChange={(n) => filters.set({ page: n })} />
          </>}
        </QueryView>
      </OpPanel>
      {deciding && <DecisionDialog item={deciding.item} approve={deciding.approve} onClose={() => setDeciding(null)} />}
    </>
  )
}
