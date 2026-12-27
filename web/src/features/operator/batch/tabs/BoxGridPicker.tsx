/* Sơ đồ lưới chọn hộp 1 chạm: chọn từng Dàn qua combobox (tầng cao trên, tầng 1 dưới) + ô tìm nhanh theo số hộp.
   Mục lục dàn lấy từ GET /api/boxes/racks, chỉ tải hộp của dàn đang chọn; tìm số hộp qua GET /api/boxes?search=. */
import { useEffect, useMemo, useState, type CSSProperties, type KeyboardEvent } from 'react'
import { Search, X } from '../../../../shared/ui/icons'
import type { BoxStateResponse } from '../../../../shared/api/api.gen'
import { Input, OpError, Select, http, useGet } from '../../../../shared/ui/console'
import { useRack, useRackIndex } from '../../boxes/boxQueries'
import { boxPlace, type FarmBox, type FarmBoxPage } from '../../opA'
import './boxGridPicker.css'

/** Hộp đang chọn, kèm vị trí để biết dàn nào có camera. */
export interface PickedBox {
  slotCode: string
  rowCode?: string | null
  rackNo: number | null
  tierNo: number | null
  columnNo: number | null
}

interface PickerSlot extends PickedBox {
  inBatch: boolean
  /** Lý do không chọn được; không có là chọn được. */
  busyLabel?: string
}

interface ShownRack {
  key: string
  title: string
  name: string | null
  ariaLabel: string
  slots: PickerSlot[]
}

const LOOSE_KEY = '__unplaced__'
const rackKey = (rowCode: string | null | undefined, rackNo: number) => `${rowCode ?? ''}::${rackNo}`
const isPlaced = (s: PickedBox) => s.rackNo != null && s.tierNo != null && s.columnNo != null
const searchParams = (search: string) => ({ search, page: 1, pageSize: 50 })

export default function BoxGridPicker({ batchCode, boxes, value, onChange, excludeSlotCode, takenSlots = [] }: {
  batchCode: string
  /** Hộp của Lô, tải lại liên tục nên ưu tiên hơn trạng thái trên sơ đồ trại. */
  boxes: BoxStateResponse[]
  value: PickedBox | null
  onChange: (box: PickedBox) => void
  /** Hộp con cua đang ở. */
  excludeSlotCode?: string | null
  /** Hộp vừa xếp cua trong hộp thoại, chưa kịp cập nhật trên sơ đồ. */
  takenSlots?: readonly string[]
}) {
  const index = useRackIndex({ usableFor: batchCode }, { retry: false })
  const [query, setQuery] = useState('')
  const [pickedKey, setPickedKey] = useState<string | null>(null)

  const q = query.trim().toLowerCase()
  const [term, setTerm] = useState('')
  useEffect(() => {
    const timer = window.setTimeout(() => setTerm(q), 250)
    return () => window.clearTimeout(timer)
  }, [q])
  const search = useGet<FarmBoxPage>(q && term && '/api/boxes', searchParams(term))

  // Dàn còn hộp trống đứng trước.
  const racks = useMemo(() => {
    const all = (index.data?.racks ?? []).map((r) => ({ ...r, key: r.isLoose ? `${LOOSE_KEY}${r.rackNo}` : rackKey(r.rowCode, r.rackNo) }))
    return [...all.filter((r) => !r.isLoose && r.usable > 0), ...all.filter((r) => !r.isLoose && r.usable === 0), ...all.filter((r) => r.isLoose)]
  }, [index.data])
  const manyLoose = racks.filter((r) => r.isLoose).length > 1
  const active = racks.find((r) => r.key === pickedKey)
    ?? (value && racks.find((r) => (isPlaced(value) ? r.key === rackKey(value.rowCode, value.rackNo!) : r.isLoose)))
    ?? racks[0] ?? null
  const rack = useRack(active)

  const ownByCode = useMemo(() => new Map(boxes.map((b) => [b.slotCode, b])), [boxes])
  const toSlot = (item: PickedBox & Pick<FarmBox, 'status' | 'batchCode'>): PickerSlot => {
    const own = ownByCode.get(item.slotCode)
    const busyLabel = item.slotCode === excludeSlotCode ? 'Đang ở'
      : (own?.slotStatus ?? item.status) === 'Maintenance' ? 'Bảo trì'
        : (own ? own.crabCode : item.status === 'Occupied') || takenSlots.includes(item.slotCode) ? 'Có cua'
          : !own && item.batchCode && item.batchCode !== batchCode ? 'Lô khác' : undefined
    const { slotCode, rowCode, rackNo, tierNo, columnNo } = item
    return { slotCode, rowCode, rackNo, tierNo, columnNo, inBatch: !!own || item.batchCode === batchCode, busyLabel }
  }
  const matches = (rows: FarmBox[]) => rows.filter((b) => b.slotCode.toLowerCase().includes(q)).map(toSlot)

  const titleOf = (rowCode: string | null | undefined, rackNo: number) => `${rowCode ? `Dãy ${rowCode} · ` : ''}Dàn ${rackNo}`
  const looseTitle = (rackNo: number) => `Hộp chưa xếp vị trí${manyLoose ? ` ${rackNo}` : ''}`

  let shown: ShownRack[] = []
  if (q) {
    const found = new Map<string, ShownRack>()
    for (const slot of matches(search.data?.items ?? [])) {
      const placed = isPlaced(slot)
      const key = placed ? rackKey(slot.rowCode, slot.rackNo!) : LOOSE_KEY
      const group = found.get(key) ?? {
        key,
        title: placed ? titleOf(slot.rowCode, slot.rackNo!) : 'Hộp chưa xếp vị trí',
        name: racks.find((r) => r.key === key)?.rackName ?? null,
        ariaLabel: placed ? `Dàn ${slot.rackNo}` : 'Hộp chưa xếp vị trí',
        slots: [],
      }
      group.slots.push(slot)
      found.set(key, group)
    }
    shown = [...found.values()]
  } else if (active && rack.cells) {
    shown = [{
      key: active.key,
      title: active.isLoose ? looseTitle(active.rackNo) : titleOf(active.rowCode, active.rackNo),
      name: active.rackName,
      ariaLabel: active.isLoose ? 'Hộp chưa xếp vị trí' : `Dàn ${active.rackNo}`,
      slots: rack.cells.flatMap((c) => (c.slotCode ? [toSlot({ ...c, slotCode: c.slotCode })] : [])),
    }]
  }

  const selectSlot = (slot: PickerSlot) => {
    setPickedKey(isPlaced(slot) ? rackKey(slot.rowCode, slot.rackNo!) : active?.isLoose ? active.key : null)
    onChange(slot)
  }

  // Gõ xong bấm Enter ngay: tìm luôn, không chờ kết quả đang hẹn.
  const [enterError, setEnterError] = useState<unknown>(null)
  const handleQuickEnter = async (e: KeyboardEvent<HTMLInputElement>) => {
    if (e.key !== 'Enter') return
    e.preventDefault()
    if (!q) return
    setEnterError(null)
    try {
      const { data } = await http.get<FarmBoxPage>('/api/boxes', { params: searchParams(q) })
      const free = matches(data.items).filter((s) => !s.busyLabel)
      const pick = free.find((s) => s.slotCode.toLowerCase() === q) ?? (free.length === 1 ? free[0] : null)
      if (pick) selectSlot(pick)
    } catch (err) {
      setEnterError(err)
    }
  }

  const renderCell = (slot: PickerSlot, colPos?: number) => {
    const isSelected = value?.slotCode === slot.slotCode
    const text = [`Hộp ${slot.slotCode}`, boxPlace(slot), slot.busyLabel].filter(Boolean).join(' · ')
    return (
      <button
        key={slot.slotCode}
        type="button"
        className={`bgp-cell${isSelected ? ' is-selected' : ''}${slot.inBatch ? ' is-batch' : ''}`}
        style={colPos ? { gridColumn: colPos } : undefined}
        aria-pressed={isSelected}
        aria-label={text}
        title={text}
        disabled={!!slot.busyLabel}
        onClick={() => selectSlot(slot)}
      >
        <span className="bgp-code">{slot.slotCode}</span>
        <span className="bgp-sub">{isSelected ? 'Đang chọn' : slot.busyLabel ?? (slot.inBatch ? 'Trống · Lô' : 'Trống')}</span>
      </button>
    )
  }

  const failed = index.error ?? (q ? search.error ?? enterError : rack.error)
  const loading = q ? term !== q || search.isPending || search.isPlaceholderData : index.isLoading || (!!active && !rack.cells)

  return (
    <div className="bgp-wrap">
      <div className="bgp-bar">
        {active && (
          <div className="bgp-rack-select">
            <Select
              sm
              value={active.key}
              onChange={(e) => {
                setPickedKey(e.target.value)
                setQuery('')
              }}
              aria-label="Chọn dàn"
            >
              {racks.map((r) => (
                <option key={r.key} value={r.key}>
                  {r.isLoose ? looseTitle(r.rackNo) : titleOf(r.rowCode, r.rackNo)}{r.rackName ? ` · ${r.rackName}` : ''} ({r.usable} trống)
                </option>
              ))}
            </Select>
          </div>
        )}
        <div className="bgp-search">
          <Search size={15} className="bgp-search-ico" aria-hidden="true" />
          <Input
            sm
            value={query}
            maxLength={30}
            onChange={(e) => { setQuery(e.target.value); setEnterError(null) }}
            onKeyDown={(e) => void handleQuickEnter(e)}
            placeholder="Gõ nhanh số hộp (vd: 4, 0105)..."
            aria-label="Tìm nhanh theo số hộp"
          />
          {query && (
            <button type="button" className="bgp-clear" aria-label="Xoá tìm kiếm" onClick={() => setQuery('')}>
              <X size={14} aria-hidden="true" />
            </button>
          )}
        </div>
        <div className={`bgp-picked${value ? ' is-set' : ''}`}>
          {value ? `Đã chọn: ${[`Hộp ${value.slotCode}`, boxPlace(value)].filter(Boolean).join(' · ')}` : 'Chưa chọn hộp'}
        </div>
      </div>

      {failed ? (
        <OpError error={failed} onRetry={() => { setEnterError(null); void index.refetch(); if (q) void search.refetch(); else if (active) void rack.refetch() }} />
      ) : loading && shown.length === 0 ? (
        <div className="bgp-empty">{q ? 'Đang tìm hộp…' : 'Đang tải sơ đồ hộp…'}</div>
      ) : shown.every((r) => r.slots.length === 0) ? (
        <div className="bgp-empty">
          {q ? `Không tìm thấy hộp khớp "${query.trim()}".` : 'Không có hộp nào khả dụng.'}
        </div>
      ) : (
        <div className="bgp-scroll">
          {shown.map((r) => {
            const tiers = [...new Set(r.slots.flatMap((s) => (isPlaced(s) ? [s.tierNo!] : [])))].sort((a, b) => b - a)
            const maxCols = q
              ? Math.max(...tiers.map((t) => r.slots.filter((s) => s.tierNo === t).length), 1)
              : Math.max(...r.slots.map((s) => s.columnNo ?? 1))
            return (
              <section key={r.key} className="bgp-rack" aria-label={r.ariaLabel}>
                <header className="bgp-rack-head">
                  <span className="bgp-rack-title">
                    {r.title}
                    {r.name ? <span className="bgp-rack-name"> · {r.name}</span> : null}
                  </span>
                  <span className="bgp-rack-count">{r.slots.filter((s) => !s.busyLabel).length} trống</span>
                </header>
                {tiers.length === 0 ? <div className="bgp-unplaced">{r.slots.map((slot) => renderCell(slot))}</div> : (
                  <div className="bgp-tiers">
                    {tiers.map((tierNo) => (
                      <div key={tierNo} className="bgp-tier-row">
                        <span className="bgp-tier-tag">T{tierNo}</span>
                        <div className="bgp-tier-cells" style={{ '--bgp-cols': maxCols } as CSSProperties}>
                          {r.slots
                            .filter((s) => s.tierNo === tierNo)
                            .sort((a, b) => a.columnNo! - b.columnNo!)
                            .map((slot) => renderCell(slot, q ? undefined : slot.columnNo!))}
                        </div>
                      </div>
                    ))}
                  </div>
                )}
              </section>
            )
          })}
        </div>
      )}
    </div>
  )
}
