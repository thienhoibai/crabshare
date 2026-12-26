/* /operator/deliveries — Mọi đợt giao và chuyến giao của hộ nuôi tôi, ở mọi Lô: đợt còn việc ở trên, đợt đã xong ở dưới, có ô tìm.
   Gộp từ GET /api/batches/{code}/delivery-tranches của từng Lô đã mở (BR-160, BR-164, BR-165). */
import { useState } from 'react'
import type { TrancheStatusResponse } from '../../../shared/api/api.gen'
import { Input, OpEmpty, OpError, OpHeading, OpLoading, OpNote, OpPanel, OpTabs, QueryView } from '../../../shared/ui/console'
import { TrancheTable, needsShipment, type TrancheRow } from './TrancheTable'
import { enc, isOpened, useGetMany, useIsOwner, useMyBatches } from './common'

type Tab = 'create' | 'scheduled' | 'dispatched' | 'accepted' | 'all'

const FILTERS: Record<Tab, (t: TrancheRow) => boolean> = {
  create: needsShipment,
  scheduled: (t) => t.shipmentStatus === 'Scheduled',
  dispatched: (t) => t.shipmentStatus === 'Dispatched',
  accepted: (t) => t.shipmentStatus === 'Accepted',
  all: () => true,
}

/** Đợt không còn việc giao: đã nghiệm thu, bị từ chối, đã xong hoặc đã huỷ. */
const finished = (t: TrancheRow) =>
  t.shipmentStatus === 'Accepted' || t.shipmentStatus === 'Refused' || t.status === 'Completed' || t.status === 'Cancelled'

/** Còn việc thì hẹn gần nhất ở trên; đã xong thì đợt mới nhất ở trên. */
function byWork(a: TrancheRow, b: TrancheRow) {
  const done = finished(a)
  if (done !== finished(b)) return done ? 1 : -1
  return (done ? b.dueDate.localeCompare(a.dueDate) : a.dueDate.localeCompare(b.dueDate)) || a.seq - b.seq
}

const plain = (text: string) => text.toLocaleLowerCase('vi').normalize('NFD').replace(/\p{Diacritic}/gu, '').replaceAll('đ', 'd')
/** Tìm theo mã đơn, mã chuyến, mã Lô, tên hoặc số điện thoại người nhận (bỏ dấu, bỏ khoảng trắng). */
const matches = (t: TrancheRow, query: string) => {
  const wanted = plain(query).replace(/\s+/g, '')
  return [t.orderNo, t.shipmentNo, t.batchCode, t.recipientName, t.recipientPhone].some((v) => plain(v ?? '').replace(/\s+/g, '').includes(wanted))
}

const EMPTY: Record<Tab, string> = {
  create: 'Không có đợt nào chờ lập chuyến',
  scheduled: 'Không có chuyến nào chờ xuất',
  dispatched: 'Không có chuyến nào đang giao',
  accepted: 'Chưa có chuyến nào được nghiệm thu',
  all: 'Chưa có đợt giao nào',
}

export default function DeliveriesPage() {
  const batches = useMyBatches()
  const { known, owner } = useIsOwner()
  return (
    <>
      <OpHeading eyebrow="Bán và giao" title="Giao hàng" />
      {known && !owner && <OpNote tone="info">Chỉ chủ hộ nuôi lập chuyến và xuất hàng.</OpNote>}
      <QueryView query={batches}>
        {(page) => <Board batches={page.items.filter((b) => isOpened(b.status))} />}
      </QueryView>
    </>
  )
}

function Board({ batches }: { batches: { batchCode: string; status: string }[] }) {
  const [tab, setTab] = useState<Tab>('all')
  const [query, setQuery] = useState('')
  const results = useGetMany<TrancheStatusResponse[]>(batches.map((b) => `/api/batches/${enc(b.batchCode)}/delivery-tranches`))

  if (results.some((r) => r.isPending)) return <OpLoading />
  const failed = results.find((r) => r.isError)
  if (failed) return <OpError error={failed.error} onRetry={() => results.forEach((r) => void r.refetch())} />

  const rows: TrancheRow[] = results
    .flatMap((r, i) => (r.data ?? []).map((t) => ({ ...t, batchCode: batches[i].batchCode, noStock: batches[i].status === 'ClosingNoStock' })))
    .sort(byWork)
  if (rows.length === 0) return <OpEmpty title="Chưa có đợt giao nào">Đợt giao có khi Lô đã mở và đơn đặt trước được xác nhận.</OpEmpty>

  const found = rows.filter((t) => matches(t, query))
  const count = (key: Tab) => found.filter(FILTERS[key]).length

  return (
    <>
      {/* Gõ tìm thì tìm ở mọi mục, để đơn đã giao xong không bị ẩn. */}
      <Input type="search" value={query} onChange={(e) => { setQuery(e.target.value); setTab('all') }}
        placeholder="Mã đơn, mã chuyến, mã Lô, tên hoặc số điện thoại" aria-label="Tìm đợt giao" />
      <OpTabs<Tab>
        items={[
          { key: 'all', label: 'Tất cả', count: count('all') },
          { key: 'create', label: rows.some((t) => t.noStock && needsShipment(t)) ? 'Đợt cần xử lý' : 'Cần lập chuyến', count: count('create') },
          { key: 'scheduled', label: 'Chờ xuất', count: count('scheduled') },
          { key: 'dispatched', label: 'Đang giao', count: count('dispatched') },
          { key: 'accepted', label: 'Đã nghiệm thu', count: count('accepted') },
        ]}
        value={tab}
        onChange={setTab}
        label="Lọc đợt giao"
      />
      <OpPanel>
        <TrancheTable rows={found.filter(FILTERS[tab])} showBatch empty={query.trim() ? 'Không tìm thấy đợt giao phù hợp' : EMPTY[tab]} />
      </OpPanel>
    </>
  )
}
