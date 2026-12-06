import { useMemo, useState, type CSSProperties } from 'react'
import { Search, X } from '../../../../shared/ui/icons'
import type { BoxStateResponse } from '../../../../shared/api/api.gen'
import { Input, Select } from '../../../../shared/ui/console'
import type { BoxLayoutItem } from '../../boxes/boxTypes'
import { boxPlace } from '../../opA'
import './boxGridPicker.css'

export interface PickerSlot {
  slotCode: string
  rackNo: number | null
  rackName?: string | null
  rowCode?: string | null
  tierNo: number | null
  columnNo: number | null
  selectable: boolean
  inBatch?: boolean
  busyLabel?: string
}

/** Gộp danh sách hộp của Lô và sơ đồ toàn trại; ưu tiên trạng thái từng hộp trong Lô nếu trùng mã. */
export function mergePickerSlots(
  batchBoxes: BoxStateResponse[],
  layoutItems: BoxLayoutItem[] | undefined,
  excludeSlotCode?: string | null,
): PickerSlot[] {
  const layoutByCode = new Map<string, BoxLayoutItem>()
  for (const item of layoutItems ?? []) {
    if (item.slotCode && !item.slotCode.startsWith('~')) {
      layoutByCode.set(item.slotCode, item)
    }
  }

  const byCode = new Map<string, PickerSlot>()
  for (const b of batchBoxes) {
    const meta = layoutByCode.get(b.slotCode)
    const isExcluded = b.slotCode === excludeSlotCode
    const isMaint = b.slotStatus === 'Maintenance'
    const hasCrab = !!b.crabCode
    byCode.set(b.slotCode, {
      slotCode: b.slotCode,
      rackNo: b.rackNo ?? meta?.rackNo ?? null,
      rackName: meta?.rackName ?? null,
      rowCode: (b as { rowCode?: string | null }).rowCode ?? meta?.rowCode ?? null,
      tierNo: b.tierNo ?? meta?.tierNo ?? null,
      columnNo: b.columnNo ?? meta?.columnNo ?? null,
      selectable: !isExcluded && !isMaint && !hasCrab,
      inBatch: true,
      busyLabel: isExcluded ? 'Đang ở' : isMaint ? 'Bảo trì' : hasCrab ? 'Có cua' : undefined,
    })
  }

  for (const [code, item] of layoutByCode) {
    if (byCode.has(code)) continue
    const isExcluded = code === excludeSlotCode
    const selectable = item.status === 'Available' && !isExcluded
    byCode.set(code, {
      slotCode: code,
      rackNo: item.rackNo,
      rackName: item.rackName ?? null,
      rowCode: item.rowCode,
      tierNo: item.tierNo,
      columnNo: item.columnNo,
      selectable,
      inBatch: false,
      busyLabel: isExcluded ? 'Đang ở' : item.status === 'Maintenance' ? 'Bảo trì' : item.status === 'Occupied' ? 'Có cua' : undefined,
    })
  }

  return [...byCode.values()]
}

type RackGroup = {
  key: string
  rowCode: string | null
  rackNo: number
  rackName: string | null
  slots: PickerSlot[]
  availableCount: number
}

const UNPLACED_KEY = '__unplaced__'

function groupKeyOf(s: PickerSlot): string {
  return s.rackNo != null && s.tierNo != null && s.columnNo != null
    ? `${s.rowCode ?? ''}::${s.rackNo}`
    : UNPLACED_KEY
}

function groupSlots(items: PickerSlot[]): { racks: RackGroup[]; unplaced: PickerSlot[] } {
  const rackMap = new Map<string, RackGroup>()
  const freeList: PickerSlot[] = []

  for (const s of items) {
    if (s.rackNo != null && s.tierNo != null && s.columnNo != null) {
      const key = groupKeyOf(s)
      let group = rackMap.get(key)
      if (!group) {
        group = {
          key,
          rowCode: s.rowCode ?? null,
          rackNo: s.rackNo,
          rackName: s.rackName ?? null,
          slots: [],
          availableCount: 0,
        }
        rackMap.set(key, group)
      }
      if (!group.rackName && s.rackName) group.rackName = s.rackName
      group.slots.push(s)
      if (s.selectable) group.availableCount += 1
    } else {
      freeList.push(s)
    }
  }

  const racks = [...rackMap.values()].sort(
    (a, b) =>
      (b.availableCount > 0 ? 1 : 0) - (a.availableCount > 0 ? 1 : 0) ||
      (a.rowCode ?? '').localeCompare(b.rowCode ?? '', 'vi') ||
      a.rackNo - b.rackNo,
  )
  freeList.sort(
    (a, b) =>
      (b.selectable ? 1 : 0) - (a.selectable ? 1 : 0) ||
      a.slotCode.localeCompare(b.slotCode, 'vi', { numeric: true }),
  )
  return { racks, unplaced: freeList }
}

/** Sơ đồ lưới chọn hộp 1 chạm: chọn từng Dàn qua combobox (tầng cao trên, tầng 1 dưới) + ô tìm nhanh theo số hộp. */
export default function BoxGridPicker({
  value,
  onChange,
  slots,
  loading,
}: {
  value: string
  onChange: (slotCode: string) => void
  slots: PickerSlot[]
  loading?: boolean
}) {
  const [query, setQuery] = useState('')
  const [pickedGroup, setPickedGroup] = useState<string | null>(null)
  const [showAllUnplaced, setShowAllUnplaced] = useState(false)

  const q = query.trim().toLowerCase()
  const filtered = useMemo(
    () => (q ? slots.filter((s) => s.slotCode.toLowerCase().includes(q)) : slots),
    [slots, q],
  )

  const allGroups = useMemo(() => groupSlots(slots), [slots])
  const searchGroups = useMemo(() => (q ? groupSlots(filtered) : allGroups), [q, filtered, allGroups])

  const selectedSlot = useMemo(() => slots.find((s) => s.slotCode === value) ?? null, [slots, value])

  const defaultGroup = selectedSlot
    ? groupKeyOf(selectedSlot)
    : allGroups.racks[0]?.key ?? (allGroups.unplaced.length > 0 ? UNPLACED_KEY : '')

  const activeGroup = pickedGroup && (
    allGroups.racks.some((r) => r.key === pickedGroup) ||
    (pickedGroup === UNPLACED_KEY && allGroups.unplaced.length > 0)
  )
    ? pickedGroup
    : defaultGroup

  const shownRacks = q
    ? searchGroups.racks
    : allGroups.racks.filter((r) => r.key === activeGroup)
  const shownUnplaced = q
    ? searchGroups.unplaced
    : activeGroup === UNPLACED_KEY
      ? allGroups.unplaced
      : []

  const totalGroups = allGroups.racks.length + (allGroups.unplaced.length > 0 ? 1 : 0)

  const selectSlot = (slot: PickerSlot) => {
    setPickedGroup(groupKeyOf(slot))
    onChange(slot.slotCode)
  }

  const handleQuickEnter = (e: React.KeyboardEvent<HTMLInputElement>) => {
    if (e.key !== 'Enter') return
    e.preventDefault()
    if (!q) return
    const selectable = filtered.filter((s) => s.selectable)
    const exact = selectable.find((s) => s.slotCode.toLowerCase() === q)
    const pick = exact ?? (selectable.length === 1 ? selectable[0] : null)
    if (pick) selectSlot(pick)
  }

  const renderCell = (slot: PickerSlot, colPos?: number) => {
    const isSelected = value === slot.slotCode
    const place = boxPlace(slot)
    const labelParts = [`Hộp ${slot.slotCode}`, place, !slot.selectable ? slot.busyLabel : null].filter(Boolean)
    return (
      <button
        key={slot.slotCode}
        type="button"
        className={`bgp-cell${isSelected ? ' is-selected' : ''}${slot.inBatch ? ' is-batch' : ''}`}
        style={colPos ? { gridColumn: colPos } : undefined}
        aria-pressed={isSelected}
        aria-label={labelParts.join(' · ')}
        title={labelParts.join(' · ')}
        disabled={!slot.selectable}
        onClick={() => selectSlot(slot)}
      >
        <span className="bgp-code">{slot.slotCode}</span>
        <span className="bgp-sub">
          {isSelected ? 'Đang chọn' : !slot.selectable ? (slot.busyLabel ?? 'Bận') : slot.inBatch ? 'Trống · Lô' : 'Trống'}
        </span>
      </button>
    )
  }

  return (
    <div className="bgp-wrap">
      <div className="bgp-bar">
        {totalGroups > 0 && (
          <div className="bgp-rack-select">
            <Select
              sm
              value={activeGroup}
              onChange={(e) => {
                setPickedGroup(e.target.value)
                setShowAllUnplaced(false)
                if (q) setQuery('')
              }}
              aria-label="Chọn dàn"
            >
              {allGroups.racks.map((r) => (
                <option key={r.key} value={r.key}>
                  {r.rowCode ? `Dãy ${r.rowCode} · ` : ''}Dàn {r.rackNo}{r.rackName ? ` · ${r.rackName}` : ''} ({r.availableCount} trống)
                </option>
              ))}
              {allGroups.unplaced.length > 0 && (
                <option value={UNPLACED_KEY}>
                  Hộp chưa xếp vị trí ({allGroups.unplaced.filter((s) => s.selectable).length} trống)
                </option>
              )}
            </Select>
          </div>
        )}
        <div className="bgp-search">
          <Search size={15} className="bgp-search-ico" aria-hidden="true" />
          <Input
            sm
            value={query}
            onChange={(e) => setQuery(e.target.value)}
            onKeyDown={handleQuickEnter}
            placeholder="Gõ nhanh số hộp (vd: 4, 0105)..."
            aria-label="Tìm nhanh theo số hộp"
          />
          {query && (
            <button type="button" className="bgp-clear" aria-label="Xoá tìm kiếm" onClick={() => setQuery('')}>
              <X size={14} aria-hidden="true" />
            </button>
          )}
        </div>
        <div className={`bgp-picked${selectedSlot ? ' is-set' : ''}`}>
          {selectedSlot
            ? `Đã chọn: Hộp ${selectedSlot.slotCode}${boxPlace(selectedSlot) ? ` · ${boxPlace(selectedSlot)}` : ''}`
            : 'Chưa chọn hộp'}
        </div>
      </div>

      {loading && slots.length === 0 ? (
        <div className="bgp-empty">Đang tải sơ đồ hộp…</div>
      ) : shownRacks.length === 0 && shownUnplaced.length === 0 ? (
        <div className="bgp-empty">
          {q ? `Không tìm thấy hộp khớp "${query.trim()}".` : 'Không có hộp nào khả dụng.'}
        </div>
      ) : (
        <div className="bgp-scroll">
          {shownRacks.map((rack) => {
            const tiers = [...new Set(rack.slots.map((s) => s.tierNo!))].sort((a, b) => b - a)
            const maxCols = q
              ? Math.max(...tiers.map((t) => rack.slots.filter((s) => s.tierNo === t).length), 1)
              : Math.max(...rack.slots.map((s) => s.columnNo!), 1)
            return (
              <section key={rack.key} className="bgp-rack" aria-label={`Dàn ${rack.rackNo}`}>
                <header className="bgp-rack-head">
                  <span className="bgp-rack-title">
                    {rack.rowCode ? `Dãy ${rack.rowCode} · ` : ''}Dàn {rack.rackNo}
                    {rack.rackName ? <span className="bgp-rack-name"> · {rack.rackName}</span> : null}
                  </span>
                  <span className="bgp-rack-count">{rack.availableCount} trống</span>
                </header>
                <div className="bgp-tiers">
                  {tiers.map((tierNo) => {
                    const rowSlots = rack.slots
                      .filter((s) => s.tierNo === tierNo)
                      .sort((a, b) => (a.columnNo ?? 0) - (b.columnNo ?? 0))
                    return (
                      <div key={tierNo} className="bgp-tier-row">
                        <span className="bgp-tier-tag">T{tierNo}</span>
                        <div className="bgp-tier-cells" style={{ '--bgp-cols': maxCols } as CSSProperties}>
                          {rowSlots.map((slot) => renderCell(slot, q ? undefined : slot.columnNo ?? undefined))}
                        </div>
                      </div>
                    )
                  })}
                </div>
              </section>
            )
          })}

          {shownUnplaced.length > 0 && (() => {
            const visibleUnplaced = !q && !showAllUnplaced && shownUnplaced.length > 60 ? shownUnplaced.slice(0, 60) : shownUnplaced
            return (
              <section className="bgp-rack" aria-label="Hộp chưa xếp vị trí">
                <header className="bgp-rack-head">
                  <span className="bgp-rack-title">Hộp chưa xếp vị trí</span>
                  <span className="bgp-rack-count">{shownUnplaced.filter((s) => s.selectable).length} trống</span>
                </header>
                <div className="bgp-unplaced">{visibleUnplaced.map((slot) => renderCell(slot))}</div>
                {!q && shownUnplaced.length > 60 && !showAllUnplaced && (
                  <button
                    type="button"
                    className="bgp-nav-pill"
                    onClick={() => setShowAllUnplaced(true)}
                  >
                    Xem thêm {shownUnplaced.length - 60} hộp chưa xếp vị trí
                  </button>
                )}
              </section>
            )
          })()}
        </div>
      )}
    </div>
  )
}
