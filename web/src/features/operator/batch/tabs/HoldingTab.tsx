/* Tab Lưu nuôi của một Lô (WF-05, BR-104…111, 120–128): sơ đồ hộp là chính, bấm một hộp để xem con cua hoặc xếp cua vào hộp trống.
   GET /api/batches/{code}/holding, /boxes, /crab-units. Xếp hộp và thả bù ở AssignBoxDialog; sự kiện và chuyển hộp ở CrabDetailModal.
   Danh sách từng con và thông tin đợt lưu nuôi nằm trong khối gấp. */
import { lazy, Suspense, useMemo, useState } from 'react'
import { Box, List, PackagePlus } from '../../../../shared/ui/icons'
import type { BoxStateResponse, CrabUnitResponse, HoldingResponse } from '../../../../shared/api/api.gen'
import {
  Input, OpBadge, OpBtn, OpEmpty, OpFacts, OpKv, OpMore, OpPanel, OpTable, QueryView, Select, StatusBadge, formatDate, formatDateTime, label, options, useGet,
} from '../../../../shared/ui/console'
import { boxPlace, holdingStatusLabel, plannedMaxRestock } from '../../opA'
import Pager from '../../Pager'
import type { BoxLayoutItem, BoxLayoutResponse, BoxPhase } from '../../boxes/boxTypes'
import '../../boxes/boxes.css'
import type { BatchTabProps } from '../types'
import AssignBoxDialog from './AssignBoxDialog'
import CrabDetailModal from './CrabDetailModal'

const CAN_BOX = ['Sourcing', 'InProduction']
const PAGE_SIZE = 25
const Rack3DView = lazy(() => import('../../boxes/twin3d/Rack3DView'))
const HOLDING_PHASES: BoxPhase[] = ['Growing', 'Dead', 'Maintenance', 'Empty']
type HoldingBox = BoxStateResponse & { rowCode?: string | null }

const boxClass = (b: BoxStateResponse, needsRestock: boolean) =>
  needsRestock ? 'is-alert'
    : !b.crabCode ? 'is-empty'
      : b.crabCondition === 'Weak' || b.crabCondition === 'Molting' ? 'is-warn'
        : 'is-occupied'

export default function HoldingTab({ code, batch: b }: BatchTabProps) {
  const api = `/api/batches/${encodeURIComponent(code)}`
  const canBox = CAN_BOX.includes(b.status)
  const targetCount = b.fundedQuantity ?? b.plannedQuantity
  const holding = useGet<HoldingResponse>(`${api}/holding`, undefined, { retry: false })
  const boxes = useGet<HoldingBox[]>(`${api}/boxes`)
  const layout = useGet<BoxLayoutResponse>('/api/boxes/layout', undefined, { retry: false })
  const crabs = useGet<CrabUnitResponse[]>(`${api}/crab-units`, undefined, {
    staleTime: 0,
    refetchInterval: (q) => {
      if (!canBox) return false
      if (b.status === 'Sourcing') return 3_000
      const list = q.state.data ?? []
      const stocked = list.filter((c) => c.inventoryStatus === 'Holding').length
      const hasDead = list.some((c) => c.inventoryStatus === 'Dead')
      return stocked < targetCount || hasDead ? 3_000 : false
    },
  })
  const [boxView, setBoxView] = useState<'3d' | 'list'>('3d')
  const [status, setStatus] = useState('')
  const [search, setSearch] = useState('')
  const [page, setPage] = useState(1)
  const [viewing, setViewing] = useState<string | null>(null)
  const [assigning, setAssigning] = useState<{ slot?: string; replaces?: string } | null>(null)

  const all = useMemo(() => crabs.data ?? [], [crabs.data])
  const { replacedCodes, restockSlots } = useMemo(() => {
    const replacedCodes = new Set(all.map((c) => c.replacesCrabCode))
    // Hộp có con đã chết mà chưa thả bù: hộp cuối cùng của con đó.
    const restockSlots = new Map(all
      .filter((c) => c.inventoryStatus === 'Dead' && c.boxes.length > 0 && !replacedCodes.has(c.crabCode))
      .map((c) => [c.boxes[c.boxes.length - 1].slotCode, c.crabCode]))
    return { replacedCodes, restockSlots }
  }, [all])
  const displayBoxes = useMemo(() => {
    const layoutByCode = new Map<string, BoxLayoutItem>()
    for (const item of layout.data?.items ?? []) {
      if (item.slotCode && !item.slotCode.startsWith('~')) {
        layoutByCode.set(item.slotCode, item)
      }
    }

    const byCode = new Map<string, HoldingBox>()
    for (const box of boxes.data ?? []) {
      const meta = layoutByCode.get(box.slotCode)
      byCode.set(box.slotCode, {
        ...box,
        rowCode: box.rowCode ?? meta?.rowCode ?? null,
        rackNo: box.rackNo ?? meta?.rackNo ?? null,
        tierNo: box.tierNo ?? meta?.tierNo ?? null,
        columnNo: box.columnNo ?? meta?.columnNo ?? null,
      })
    }

    const usedRacks = new Set<string>()
    for (const box of byCode.values()) {
      if (box.rackNo != null) {
        usedRacks.add(`${box.rowCode ?? ''}::${box.rackNo}`)
      }
    }

    for (const [slotCode, item] of layoutByCode) {
      if (byCode.has(slotCode) || item.rackNo == null) continue
      if (!usedRacks.has(`${item.rowCode ?? ''}::${item.rackNo}`)) continue
      if (item.batchCode && item.batchCode !== code) continue
      byCode.set(slotCode, {
        slotCode,
        slotStatus: item.status,
        rowCode: item.rowCode,
        rackNo: item.rackNo,
        tierNo: item.tierNo,
        columnNo: item.columnNo,
        crabCode: null,
        crabCondition: null,
        assignedAt: null,
      })
    }

    return [...byCode.values()].sort(
      (a, c) =>
        (a.rowCode ?? '').localeCompare(c.rowCode ?? '', 'vi') ||
        (a.rackNo ?? 9999) - (c.rackNo ?? 9999) ||
        (a.tierNo ?? 9999) - (c.tierNo ?? 9999) ||
        (a.columnNo ?? 9999) - (c.columnNo ?? 9999) ||
        a.slotCode.localeCompare(c.slotCode, 'vi', { numeric: true }),
    )
  }, [boxes.data, layout.data?.items, code])
  const rackItems = useMemo(() => displayBoxes.map((box, index): BoxLayoutItem => {
    const deadCrabCode = box.crabCode ? null : restockSlots.get(box.slotCode) ?? null
    const status = box.slotStatus === 'Maintenance' ? 'Maintenance' : box.crabCode ? 'Occupied' : 'Available'
    return {
      slotId: index + 1,
      slotCode: box.slotCode,
      status,
      phase: status === 'Maintenance' ? 'Maintenance' : box.crabCode ? 'Growing' : deadCrabCode ? 'Dead' : 'Empty',
      rowCode: box.rowCode ?? null,
      rackNo: box.rackNo,
      tierNo: box.tierNo,
      columnNo: box.columnNo,
      batchCode: code,
      crabCode: box.crabCode,
      crabCondition: box.crabCondition,
      crabWeightG: null,
      assignedAt: box.assignedAt,
      deadCrabCode,
      latestEvidence: null,
    }
  }), [displayBoxes, code, restockSlots])
  const waiting = all.filter((c) => c.inventoryStatus === 'Received').length
  const term = search.trim().toUpperCase()
  const shown = all.filter((c) => (!status || c.inventoryStatus === status) && (!term || c.crabCode.includes(term) || (c.currentSlotCode ?? '').includes(term)))
  const h = holding.data
  const maxRestock = h?.maxRestock ?? plannedMaxRestock(b)
  const restocked = h?.restocked ?? all.filter((c) => !!c.replacesCrabCode).length
  const openBox = (box: BoxStateResponse) => {
    const crabCode = box.crabCode ?? restockSlots.get(box.slotCode)
    if (crabCode) setViewing(crabCode)
    else if (canBox && box.slotStatus !== 'Maintenance') setAssigning({ slot: box.slotCode })
  }

  return (
    <>
      <OpFacts items={[
        { label: 'Đang ở hộp', value: `${h?.boxed ?? all.filter((c) => c.inventoryStatus === 'Holding').length} con`, tone: 'ok' },
        { label: 'Chờ xếp hộp', value: `${waiting} con`, tone: waiting ? 'info' : undefined },
        { label: 'Đã chết', value: `${h?.dead ?? all.filter((c) => c.inventoryStatus === 'Dead').length} con`, tone: h?.dead ? 'danger' : undefined },
        { label: 'Đã thả bù', value: maxRestock !== null ? `${restocked} / ${maxRestock}` : '—', tone: maxRestock !== null && maxRestock > 0 && restocked >= maxRestock ? 'warn' : undefined },
      ]} />

      <OpPanel
        title="Hộp của Lô"
        subtitle="Chọn hộp để xem cua, ghi sự kiện, chuyển hộp hoặc xếp cua. Hộp đỏ có cua chết chưa thả bù."
        action={canBox && waiting > 0 && <OpBtn sm onClick={() => setAssigning({})}><PackagePlus size={15} /> Xếp cua vào hộp</OpBtn>}
      >
        <QueryView query={boxes}>
          {(rows) => rows.length === 0 ? (
            <OpEmpty title="Lô chưa dùng hộp nào">
              {canBox && waiting > 0 ? <OpBtn variant="ghost" sm onClick={() => setAssigning({})}>Xếp con cua đầu tiên</OpBtn> : 'Cua vào tồn sau khi kiểm đầu vào đạt.'}
            </OpEmpty>
          ) : (
            <div className="op-stack">
              <div className="op-toolbar" role="group" aria-label="Chế độ xem hộp">
                <OpBtn type="button" sm variant={boxView === '3d' ? 'ink' : 'outline'} aria-pressed={boxView === '3d'} onClick={() => setBoxView('3d')}>
                  <Box size={16} aria-hidden="true" /> Sơ đồ 3D
                </OpBtn>
                <OpBtn type="button" sm variant={boxView === 'list' ? 'ink' : 'outline'} aria-pressed={boxView === 'list'} onClick={() => setBoxView('list')}>
                  <List size={16} aria-hidden="true" /> Danh sách hộp
                </OpBtn>
              </div>
              {boxView === '3d' ? (
                <Suspense fallback={<p role="status">Đang tải sơ đồ 3D…</p>}>
                  <Rack3DView
                    items={rackItems}
                    selectedSlotId={null}
                    highlightedSlotId={null}
                    focusToken={0}
                    onSelectSlot={(id) => { if (id !== null && displayBoxes[id - 1]) openBox(displayBoxes[id - 1]) }}
                    pickHint="Chọn hộp để thao tác"
                    fallbackView="Danh sách hộp"
                    legendPhases={HOLDING_PHASES}
                  />
                </Suspense>
              ) : (
                <div className="op-boxes">
                  {displayBoxes.map((box) => {
                    const deadCrab = restockSlots.get(box.slotCode)
                    const needsRestock = !box.crabCode && !!deadCrab
                    return (
                      <button
                        key={box.slotCode}
                        type="button"
                        className={boxClass(box, needsRestock)}
                        title={[boxPlace(box), box.crabCode ?? (needsRestock ? `Cua ${deadCrab} đã chết` : 'Trống')].filter(Boolean).join(' · ')}
                        disabled={!box.crabCode && !needsRestock && (!canBox || box.slotStatus === 'Maintenance')}
                        onClick={() => openBox(box)}
                      >
                        {box.slotCode}
                        <small>{box.crabCode ? label('crabCondition', box.crabCondition) : needsRestock ? 'Chờ thả bù' : box.slotStatus === 'Maintenance' ? 'Bảo trì' : 'Trống'}</small>
                      </button>
                    )
                  })}
                </div>
              )}
            </div>
          )}
        </QueryView>

        {all.length > 0 && (
          <OpMore label="Từng con cua" count={all.length}>
            <div className="op-toolbar">
              <Select value={status} onChange={(e) => { setStatus(e.target.value); setPage(1) }} aria-label="Lọc theo trạng thái">
                <option value="">Mọi trạng thái</option>
                {options('crabInventory').map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
              </Select>
              <Input className="op-toolbar__grow" type="search" value={search} onChange={(e) => { setSearch(e.target.value); setPage(1) }} placeholder="Mã cua hoặc số hộp" aria-label="Tìm con cua" />
            </div>
            <OpTable
              rows={shown.slice((page - 1) * PAGE_SIZE, page * PAGE_SIZE)}
              rowKey={(c) => c.crabCode}
              onRowClick={(c) => setViewing(c.crabCode)}
              empty="Không có con cua nào khớp bộ lọc"
              columns={[
                { key: 'code', header: 'Mã cua', cell: (c) => <><b className="op-mono">{c.crabCode}</b>{c.replacesCrabCode && <><br /><small className="rd-muted">Thả bù</small></>}</> },
                { key: 'box', header: 'Hộp', cell: (c) => c.currentSlotCode ?? '—' },
                { key: 'weight', header: 'Lúc nhận', num: true, cell: (c) => `${c.receivedWeightG} g` },
                { key: 'condition', header: 'Tình trạng', cell: (c) => <StatusBadge kind="crabCondition" value={c.condition} /> },
                { key: 'status', header: 'Trạng thái', cell: (c) => <StatusBadge kind="crabInventory" value={c.inventoryStatus} /> },
              ]}
            />
            <Pager page={page} pageSize={PAGE_SIZE} total={shown.length} unit="con" onChange={setPage} />
          </OpMore>
        )}

        {h && (
          <OpMore label="Đợt lưu nuôi">
            <div className="op-inline"><OpBadge tone={h.status === 'Active' ? 'ok' : 'info'}>{holdingStatusLabel(h.status)}</OpBadge></div>
            <OpKv items={[
              { label: 'Ngày thả đầu tiên', value: formatDate(h.stockedAt) },
              { label: 'Dự kiến kết thúc', value: formatDate(h.expectedEndDate) },
              { label: 'Kết thúc thực tế', value: formatDateTime(h.actualEndAt) },
              { label: 'Hạn thả bù', value: `${b.restockCutoffDays} ngày đầu` },
              { label: 'Đã nhận vào tồn', value: `${h.received} con` },
              { label: 'Cách nuôi', value: h.method },
              { label: 'Mã đợt', value: <span className="op-mono">{h.holdingCode}</span> },
            ]} />
          </OpMore>
        )}
      </OpPanel>

      {viewing && (
        <CrabDetailModal
          crabCode={viewing}
          boxes={boxes.data ?? []}
          replaced={replacedCodes.has(viewing)}
          canRestock={canBox}
          onRestock={(dead) => { setViewing(null); setAssigning({ replaces: dead }) }}
          onClose={() => setViewing(null)}
        />
      )}
      {assigning && (
        <AssignBoxDialog code={code} boxes={boxes.data ?? []} crabs={all} presetSlot={assigning.slot} presetReplaces={assigning.replaces} onClose={() => setAssigning(null)} />
      )}
    </>
  )
}
