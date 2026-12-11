import { useEffect, useMemo, useRef, useState } from 'react'
import { Grid3x3, Plus, RotateCcw } from '../../../../shared/ui/icons'
import { OpBtn } from '../../../../shared/ui/console'
import { PHASE_LEGEND, PHASE_STYLES } from '../boxPalette'
import type { BoxLayoutItem, BoxPhase } from '../boxTypes'
import { computeGhostSlots3d, computeLayout3d, type GhostSlot3d } from './layout3d'
import { FarmScene } from './scene3d'

const EMPTY_GHOSTS = new Float32Array(0)

export interface PlaceBoxTarget {
  rowCode: string
  rackNo: number
  rackName: string
  tierNo: number
  columnNo: number
}

interface Props {
  items: readonly BoxLayoutItem[]
  allFarmSlots?: readonly BoxLayoutItem[]
  selectedSlotId: number | null
  highlightedSlotId: number | null
  focusToken: number
  onSelectSlot: (slotId: number | null) => void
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
  allFarmSlots,
  selectedSlotId,
  highlightedSlotId,
  focusToken,
  onSelectSlot,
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
}: Props) {
  const hostRef = useRef<HTMLDivElement>(null)
  const sceneRef = useRef<FarmScene | null>(null)
  const [failed, setFailed] = useState(false)
  const [hover, setHover] = useState<{ item: BoxLayoutItem; x: number; y: number } | null>(null)
  const [hoverGhost, setHoverGhost] = useState<{ ghost: GhostSlot3d; x: number; y: number } | null>(null)
  const [tapped, setTapped] = useState<BoxLayoutItem | null>(null)

  const layout = useMemo(() => computeLayout3d(items), [items])
  const colors = useMemo(() => items.map((b) => PHASE_STYLES[b.phase].color), [items])
  const ghostData = useMemo(() => {
    if (readOnly || !isPlacingSingleBox || !onPlaceBox) {
      return { slots: [] as GhostSlot3d[], positions: EMPTY_GHOSTS }
    }
    return computeGhostSlots3d(layout, allFarmSlots ?? items)
  }, [readOnly, isPlacingSingleBox, onPlaceBox, layout, allFarmSlots, items])

  // Danh sách nút đặt nhanh bằng 1 cú nhấp (hoặc bàn phím) khi đang ở chế độ 3D.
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
    const targetId = highlightedSlotId ?? selectedSlotId
    if (!targetId) return null
    const idx = items.findIndex((b) => b.slotId === targetId)
    return idx >= 0 ? idx : null
  }, [items, selectedSlotId, highlightedSlotId])

  const cbRef = useRef({
    items,
    ghostSlots: ghostData.slots,
    canPlaceSingleBox,
    onSelectSlot,
    onPlaceBox,
    readOnly,
  })
  cbRef.current = {
    items,
    ghostSlots: ghostData.slots,
    canPlaceSingleBox,
    onSelectSlot,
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
          cbRef.current.onSelectSlot(picked ? picked.slotId : null)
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

  useEffect(() => { sceneRef.current?.setLayout(layout) }, [layout])
  useEffect(() => { sceneRef.current?.setColors(colors) }, [colors, layout])
  useEffect(() => { sceneRef.current?.setGhosts(ghostData.positions) }, [ghostData.positions, layout])
  useEffect(() => { sceneRef.current?.setSelected(selectedIndex, false) }, [selectedIndex, layout])
  useEffect(() => {
    if (focusToken > 0 && selectedIndex !== null) {
      sceneRef.current?.setSelected(selectedIndex, true)
    }
  }, [focusToken, selectedIndex])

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
        <div ref={hostRef} className="op-3d-host" hidden={failed} />
        {!failed && <div className="op-3d-hud">
          {readOnly && tapped && (
            <span className="op-3d-picked">
              {tapped.slotCode ? `Hộp ${tapped.slotCode}` : 'Ô trống'} · T{tapped.tierNo}·C{tapped.columnNo}
            </span>
          )}
          <OpBtn type="button" sm variant="ghost" onClick={() => sceneRef.current?.fitCamera()} title="Đặt lại góc nhìn ban đầu">
            <RotateCcw size={14} /> Đặt lại góc nhìn
          </OpBtn>
        </div>}
        {!failed && (
          <div className="op-3d-hint" aria-hidden="true">
            Kéo để xoay, cuộn để phóng to hoặc thu nhỏ.{' '}
            {readOnly
              ? ''
              : isPlacingSingleBox
                ? `Nhấp trực tiếp vào khung hộp viền xanh (+) trên kệ 3D để đặt hộp #${codeLabel}.`
                : pickHint}
          </div>
        )}
        {failed && (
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
