import { useEffect, useMemo, useRef, useState } from 'react'
import { RotateCcw } from '../../../../shared/ui/icons'
import { OpBtn } from '../../../../shared/ui/console'
import { PHASE_LEGEND, PHASE_STYLES } from '../boxPalette'
import type { BoxLayoutItem, BoxPhase } from '../boxTypes'
import { computeLayout3d } from './layout3d'
import { FarmScene } from './scene3d'

interface Props {
  items: readonly BoxLayoutItem[]
  selectedSlotId: number | null
  highlightedSlotId: number | null
  focusToken: number
  onSelectSlot: (slotId: number | null) => void
  readOnly?: boolean
  showLegend?: boolean
  legendPhases?: readonly BoxPhase[]
  pickHint?: string
  fallbackView?: string
  height?: number | string
}

export default function Rack3DView({
  items,
  selectedSlotId,
  highlightedSlotId,
  focusToken,
  onSelectSlot,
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
  const [tapped, setTapped] = useState<BoxLayoutItem | null>(null)

  const layout = useMemo(() => computeLayout3d(items), [items])
  const colors = useMemo(() => items.map((b) => PHASE_STYLES[b.phase].color), [items])
  const selectedIndex = useMemo(() => {
    const targetId = highlightedSlotId ?? selectedSlotId
    if (!targetId) return null
    const idx = items.findIndex((b) => b.slotId === targetId)
    return idx >= 0 ? idx : null
  }, [items, selectedSlotId, highlightedSlotId])

  const cbRef = useRef({ items, onSelectSlot, readOnly })
  cbRef.current = { items, onSelectSlot, readOnly }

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
  useEffect(() => { sceneRef.current?.setSelected(selectedIndex, false) }, [selectedIndex, layout])
  useEffect(() => {
    if (focusToken > 0 && selectedIndex !== null) {
      sceneRef.current?.setSelected(selectedIndex, true)
    }
  }, [focusToken, selectedIndex])

  return (
    <div className="op-stack">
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
            Kéo để xoay, cuộn để phóng to hoặc thu nhỏ. {readOnly ? '' : pickHint}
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
