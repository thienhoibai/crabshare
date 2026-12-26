import { useEffect, useMemo, useRef, useState } from 'react'
import { Grid3x3, Plus, RotateCcw } from '../../../../shared/ui/icons'
import { OpBtn } from '../../../../shared/ui/console'
import { PHASE_LEGEND, PHASE_STYLES } from '../boxPalette'
import type { BoxLayoutItem, BoxPhase } from '../boxTypes'
import { computeGhostSlots3d, computeLayout3d, type GhostSlot3d, type Layout3dOptions } from './layout3d'
import { FarmScene } from './scene3d'

const EMPTY_GHOSTS = new Float32Array(0)
const DIMMED_PHASE_COLOR = '#d4dce5'

export interface PlaceBoxTarget {
  rowCode: string
  rackNo: number
  rackName: string
  tierNo: number
  columnNo: number
}

export interface Rack3DViewProps {
  /** Các hộp cần vẽ, đủ một hoặc vài kệ. Chia trang nằm ở Rack3DPaged và useRackPages. */
  items: readonly BoxLayoutItem[]
  /** Mọi hộp của các kệ đang vẽ (kể cả hộp bị bộ lọc ẩn), để không gợi ý đặt hộp vào ô đã có hộp. */
  rackSlots?: readonly BoxLayoutItem[]
  /** Nhãn kệ và cụm hộp lẻ theo cả trại, vì trang chỉ thấy vài kệ. */
  frame?: Layout3dOptions
  /** Đưa máy quay tới một kệ; đổi token để lặp lại. */
  focusRack?: { rowCode: string; rackNo: number; token: number } | null
  /** Hiện câu này thay cho mô hình khi không có gì để vẽ. */
  emptyNote?: string
  filterPhase?: string
  selectedSlotId: number | null
  focusToken: number
  onSelectBox: (box: BoxLayoutItem | null) => void
  isPlacingSingleBox?: boolean
  nextPlacementCode?: string
  canPlaceSingleBox?: boolean
  onPlaceBox?: (target: PlaceBoxTarget) => Promise<void> | void
  onSwitchTo2D?: () => void
  readOnly?: boolean
  showLegend?: boolean
  legendPhases?: readonly BoxPhase[]
  pickHint?: string
  fallbackView?: string
  height?: number | string
}

export default function Rack3DView({
  items,
  rackSlots,
  frame,
  focusRack = null,
  emptyNote,
  filterPhase = '',
  selectedSlotId,
  focusToken,
  onSelectBox,
  isPlacingSingleBox = false,
  nextPlacementCode = '',
  canPlaceSingleBox = true,
  onPlaceBox,
  onSwitchTo2D,
  readOnly = false,
  showLegend = true,
  legendPhases = PHASE_LEGEND,
  pickHint = 'Bấm vào hộp để xem, gán kệ hoặc xoá',
  fallbackView = 'chế độ 2D',
  height,
}: Rack3DViewProps) {
  const hostRef = useRef<HTMLDivElement>(null)
  const sceneRef = useRef<FarmScene | null>(null)
  const [failed, setFailed] = useState(false)
  const [hover, setHover] = useState<{ item: BoxLayoutItem; x: number; y: number } | null>(null)
  const [hoverGhost, setHoverGhost] = useState<{ ghost: GhostSlot3d; x: number; y: number } | null>(null)
  const [tapped, setTapped] = useState<BoxLayoutItem | null>(null)

  // Chỉ dựng lại khung 3D (và fitCamera) khi cấu trúc kệ/vị trí ô thực sự thay đổi,
  // tránh reset góc nhìn của người nuôi mỗi lần tab Lưu nuôi poll dữ liệu 3 giây.
  const layoutSig = useMemo(() => {
    const parts = new Array<string>(items.length + 1)
    parts[0] = `${frame?.totalLooseRacks ?? ''}:${frame?.multiRow ? 1 : 0}`
    for (let i = 0; i < items.length; i++) {
      const b = items[i]
      const looseCode = !b.rowCode || !b.rackNo || !b.tierNo || !b.columnNo ? `${b.slotCode ?? ''}@${frame?.looseRackOf?.get(b.slotId) ?? ''}` : ''
      parts[i + 1] = `${b.slotId}|${b.rowCode ?? ''}|${b.rackNo ?? ''}|${b.rackName ?? ''}|${b.tierNo ?? ''}|${b.columnNo ?? ''}|${looseCode}`
    }
    return parts.join(';')
  }, [items, frame])

  const layout = useMemo(
    () => computeLayout3d(items, frame),
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [layoutSig],
  )

  const colorSig = useMemo(
    () => `${filterPhase}|${items.map((b) => b.phase).join(',')}`,
    [items, filterPhase],
  )
  const colors = useMemo(
    () => items.map((b) => (filterPhase && b.phase !== filterPhase ? DIMMED_PHASE_COLOR : PHASE_STYLES[b.phase].color)),
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [colorSig],
  )
  const ghostData = useMemo(() => {
    if (readOnly || !isPlacingSingleBox || !onPlaceBox || items.length === 0) {
      return { slots: [] as GhostSlot3d[], positions: EMPTY_GHOSTS }
    }
    return computeGhostSlots3d(layout, rackSlots ?? items)
  }, [readOnly, isPlacingSingleBox, onPlaceBox, layout, rackSlots, items])

  // Danh sách nút đặt nhanh bằng 1 cú nhấp (hoặc bàn phím) cho các kệ trên trang hiện tại.
  const quickPlaceTargets = useMemo(() => {
    if (ghostData.slots.length === 0) return []
    const gaps = ghostData.slots.filter((g) => g.kind === 'gap').slice(0, 6)
    const perRackExpands: GhostSlot3d[] = []
    const seenColRack = new Set<string>()
    const seenTierRack = new Set<string>()
    for (const g of ghostData.slots) {
      const rackKey = `${g.rowCode}:${g.rackNo}`
      if (g.kind === 'col-expand' && g.tierNo === 1 && !seenColRack.has(rackKey)) {
        seenColRack.add(rackKey)
        perRackExpands.push(g)
      } else if (g.kind === 'tier-expand' && !seenTierRack.has(rackKey)) {
        seenTierRack.add(rackKey)
        perRackExpands.push(g)
      }
    }
    return [...gaps, ...perRackExpands].slice(0, 10)
  }, [ghostData.slots])

  const selectedIndex = useMemo(() => {
    if (!selectedSlotId) return null
    const idx = items.findIndex((b) => b.slotId === selectedSlotId)
    return idx >= 0 ? idx : null
  }, [items, selectedSlotId])

  const cbRef = useRef({
    items,
    ghostSlots: ghostData.slots,
    canPlaceSingleBox,
    onSelectBox,
    onPlaceBox,
    readOnly,
  })
  cbRef.current = {
    items,
    ghostSlots: ghostData.slots,
    canPlaceSingleBox,
    onSelectBox,
    onPlaceBox,
    readOnly,
  }

  useEffect(() => {
    if (!hostRef.current) return
    try {
      sceneRef.current = new FarmScene(hostRef.current, {
        onPick: (idx) => {
          const picked = idx !== null ? cbRef.current.items[idx] : null
          if (cbRef.current.readOnly) {
            setTapped(picked)
            return
          }
          cbRef.current.onSelectBox(picked ?? null)
        },
        onHover: (idx, x, y) => {
          const item = idx !== null ? cbRef.current.items[idx] : null
          setHover(item ? { item, x, y } : null)
        },
        onPickGhost: (idx) => {
          if (cbRef.current.readOnly || !cbRef.current.canPlaceSingleBox) return
          const ghost = cbRef.current.ghostSlots[idx]
          if (ghost && cbRef.current.onPlaceBox) {
            void cbRef.current.onPlaceBox({
              rowCode: ghost.rowCode,
              rackNo: ghost.rackNo,
              rackName: ghost.rackName,
              tierNo: ghost.tierNo,
              columnNo: ghost.columnNo,
            })
          }
        },
        onHoverGhost: (idx, x, y) => {
          const ghost = idx !== null ? cbRef.current.ghostSlots[idx] : null
          setHoverGhost(ghost ? { ghost, x, y } : null)
        },
      })
    } catch {
      setFailed(true)
    }
    return () => {
      sceneRef.current?.dispose()
      sceneRef.current = null
    }
  }, [])

  const lastFocusedTokenRef = useRef(0)

  useEffect(() => { sceneRef.current?.setLayout(layout) }, [layout])
  useEffect(() => { sceneRef.current?.setColors(colors) }, [colors, layout])
  useEffect(() => { sceneRef.current?.setGhosts(ghostData.positions) }, [ghostData.positions, layout])
  useEffect(() => { sceneRef.current?.setSelected(selectedIndex, false) }, [selectedIndex, layout])
  useEffect(() => {
    if (focusToken > lastFocusedTokenRef.current && selectedIndex !== null) {
      lastFocusedTokenRef.current = focusToken
      sceneRef.current?.setSelected(selectedIndex, true)
    }
  }, [focusToken, selectedIndex, layout])

  const lastRackFocusRef = useRef(0)
  useEffect(() => {
    if (!focusRack || focusRack.token === lastRackFocusRef.current) return
    if (!layout.racks.some((r) => r.rowCode === focusRack.rowCode && r.rackNo === focusRack.rackNo)) return
    lastRackFocusRef.current = focusRack.token
    sceneRef.current?.focusRack(focusRack.rowCode, focusRack.rackNo)
  }, [focusRack, layout])

  const codeLabel = nextPlacementCode.trim() || 'mới'

  return (
    <div className="op-stack">
      {!readOnly && isPlacingSingleBox && onPlaceBox && quickPlaceTargets.length > 0 && (
        <div className="op-3d-place-strip" role="group" aria-label="Đặt nhanh hộp lên kệ 3D">
          <span className="op-3d-place-strip__label">Đặt nhanh #{codeLabel}:</span>
          <div className="op-3d-place-strip__pills">
            {quickPlaceTargets.map((g) => (
              <button
                key={`${g.rowCode}-${g.rackNo}-${g.tierNo}-${g.columnNo}`}
                type="button"
                disabled={!canPlaceSingleBox}
                className={`op-3d-place-pill${g.kind === 'gap' ? ' is-gap' : ''}`}
                aria-label={`Đặt hộp ${codeLabel} vào ${g.rackName} tầng ${g.tierNo} cột ${g.columnNo}`}
                onClick={() =>
                  void onPlaceBox({
                    rowCode: g.rowCode,
                    rackNo: g.rackNo,
                    rackName: g.rackName,
                    tierNo: g.tierNo,
                    columnNo: g.columnNo,
                  })
                }
              >
                <Plus size={13} aria-hidden="true" />
                {g.kind === 'tier-expand'
                  ? `${g.rackName} · Tầng mới (T${g.tierNo}, C1)`
                  : `${g.rackName} · T${g.tierNo}·C${g.columnNo}`}
              </button>
            ))}
            {onSwitchTo2D && (
              <button
                type="button"
                className="op-3d-place-pill is-switch"
                onClick={onSwitchTo2D}
              >
                <Grid3x3 size={13} aria-hidden="true" /> Xem đầy đủ trên lưới 2D
              </button>
            )}
          </div>
        </div>
      )}

      <div className="op-3d-wrap" style={height ? { height } : undefined}>
        <div ref={hostRef} className="op-3d-host" hidden={failed || !!emptyNote} />
        {!failed && !emptyNote && <div className="op-3d-hud">
          {readOnly && tapped && (
            <span className="op-3d-picked">
              {tapped.slotCode ? `Hộp ${tapped.slotCode}` : 'Ô trống'} · T{tapped.tierNo}·C{tapped.columnNo}
            </span>
          )}
          <OpBtn type="button" sm variant="ghost" onClick={() => sceneRef.current?.fitCamera()} title="Đặt lại góc nhìn ban đầu">
            <RotateCcw size={14} /> Đặt lại góc nhìn
          </OpBtn>
        </div>}
        {!failed && !emptyNote && (
          <div className="op-3d-hint" aria-hidden="true">
            Kéo để xoay, cuộn để phóng to hoặc thu nhỏ.{' '}
            {readOnly
              ? ''
              : isPlacingSingleBox
                ? `Nhấp trực tiếp vào khung hộp viền xanh (+) trên kệ 3D để đặt hộp #${codeLabel}.`
                : pickHint}
          </div>
        )}
        {emptyNote && <div className="op-3d-fallback">{emptyNote}</div>}
        {failed && !emptyNote && (
          <div className="op-3d-fallback">
            Trình duyệt không mở được WebGL nên chưa dựng được mô hình 3D. Vui lòng chuyển sang {fallbackView} để thao tác.
          </div>
        )}
      </div>

      {hover && (
        <div className="op-3d-tip" style={{ left: hover.x + 12, top: hover.y - 28 }}>
          {hover.item.slotCode ? `Hộp ${hover.item.slotCode}` : 'Ô chưa gán số'}
          {!readOnly ? ` · ${PHASE_STYLES[hover.item.phase].label}` : ''}
          {hover.item.rowCode ? ` · T${hover.item.tierNo} · C${hover.item.columnNo}` : ''}
        </div>
      )}

      {hoverGhost && (
        <div className="op-3d-tip is-ghost" style={{ left: hoverGhost.x + 12, top: hoverGhost.y - 28 }}>
          + Đặt hộp #{codeLabel} · {hoverGhost.ghost.rackName} · T{hoverGhost.ghost.tierNo} · C{hoverGhost.ghost.columnNo}
        </div>
      )}

      {showLegend && (
        <div className="op-legend-row" aria-label="Chú giải trạng thái hộp">
          {legendPhases.map((phase) => {
            const st = PHASE_STYLES[phase]
            const PhaseIcon = st.icon
            return (
              <span key={phase} className="op-legend-item">
                <span
                  className="op-legend-swatch"
                  style={{ backgroundColor: st.bg, borderColor: st.border, color: st.ink }}
                  aria-hidden="true"
                >
                  <PhaseIcon size={10} />
                </span>
                <span>{st.label}</span>
              </span>
            )
          })}
        </div>
      )}
    </div>
  )
}
