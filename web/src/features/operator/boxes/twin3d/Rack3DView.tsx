import { useEffect, useMemo, useRef, useState } from 'react'
import { RotateCcw } from 'lucide-react'
import { OpBtn, Select } from '../../../../shared/ui/console'
import type { BoxVisualState } from '../boxVisualState'
import { BOX_STYLES, PHASE_LEGEND, PHASE_STYLES, type BoxStyle } from '../boxPalette'
import type { BoxLayoutItem } from '../boxTypes'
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
  styles?: ReadonlyMap<number, BoxStyle>
  visuals?: ReadonlyMap<number, BoxVisualState>
  dimmed?: ReadonlySet<number>
  onFallback?: () => void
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
  height, styles, visuals, dimmed, onFallback,
}: Props) {
  const hostRef = useRef<HTMLDivElement>(null)
  const sceneRef = useRef<FarmScene | null>(null)
  const [failed, setFailed] = useState(false)
  const [rack, setRack] = useState('')
  const [hover, setHover] = useState<{ item: BoxLayoutItem; x: number; y: number } | null>(null)
  const [tapped, setTapped] = useState<BoxLayoutItem | null>(null)

  const layout = useMemo(() => computeLayout3d(items), [items])
  const colors = useMemo(() => items.map((b) => dimmed?.has(b.slotId)
    ? BOX_STYLES.empty.bg
    : (styles?.get(b.slotId) ?? PHASE_STYLES[b.phase]).color), [items, styles, dimmed])
  const markers = useMemo(() => items.flatMap((box, index) => {
    const status = visuals?.get(box.slotId)?.status
    if (dimmed?.has(box.slotId) || (status !== 'critical' && status !== 'warning')) return []
    return [{ index, style: BOX_STYLES[status], critical: status === 'critical' }]
  }), [items, visuals, dimmed])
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
        allowRackZoom: !readOnly,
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

  useEffect(() => { sceneRef.current?.setLayout(layout); setRack('') }, [layout])
  useEffect(() => { sceneRef.current?.setColors(colors) }, [colors, layout])
  useEffect(() => { sceneRef.current?.setMarkers(markers) }, [markers, layout])
  useEffect(() => { sceneRef.current?.setSelected(selectedIndex, false) }, [selectedIndex, layout])
  useEffect(() => {
    if ((focusToken > 0 || !readOnly) && selectedIndex !== null) {
      sceneRef.current?.setSelected(selectedIndex, true)
    }
  }, [focusToken, selectedIndex, layout, readOnly])

  return (
    <div className="op-stack">
      <div className="op-3d-wrap" style={height ? { height } : undefined}>
        <div ref={hostRef} className="op-3d-host" />
        <div className="op-3d-hud">
          {readOnly && tapped && (
            <span className="op-3d-picked">
              {tapped.slotCode ? `Hộp ${tapped.slotCode}` : 'Ô trống'} · T{tapped.tierNo}·C{tapped.columnNo}
            </span>
          )}
          {!readOnly && layout.racks.length > 0 && <Select aria-label="Chọn kệ trên mô hình" value={rack} onChange={(event) => {
            const value = event.target.value
            setRack(value)
            if (value === '') sceneRef.current?.fitCamera()
            else sceneRef.current?.focusRack(Number(value))
          }}>
            <option value="">Toàn trại</option>
            {layout.racks.map((frame, index) => <option key={index} value={index}>{frame.label}</option>)}
          </Select>}
          <OpBtn type="button" sm variant="ghost" onClick={() => { setRack(''); sceneRef.current?.fitCamera() }} title="Đặt lại góc nhìn ban đầu">
            <RotateCcw size={14} /> Đặt lại góc nhìn
          </OpBtn>
        </div>
        {!failed && (
          <details className="op-3d-hint">
            <summary aria-label="Hướng dẫn mô hình 3D">?</summary>
            <span>Kéo để xoay · Cuộn để phóng to hoặc thu nhỏ</span>
          </details>
        )}
        {failed && (
          <div className="op-3d-fallback">
            Trình duyệt không mở được WebGL.
            {onFallback && <OpBtn onClick={onFallback}>Chuyển sang 2D</OpBtn>}
          </div>
        )}
      </div>

      {hover && (
        <div className="op-3d-tip" style={{ left: hover.x + 12, top: hover.y - 28 }}>
          {hover.item.slotCode ? `Hộp ${hover.item.slotCode}` : 'Ô chưa gán số'}
          {!readOnly ? ` · ${(styles?.get(hover.item.slotId) ?? PHASE_STYLES[hover.item.phase]).label}` : ''}
          {hover.item.rowCode ? ` · T${hover.item.tierNo} · C${hover.item.columnNo}` : ''}
        </div>
      )}

      {showLegend && (
        <div className="op-legend-row" aria-label="Chú giải trạng thái hộp">
          {PHASE_LEGEND.map((phase) => {
            const st = PHASE_STYLES[phase]
            return (
              <span key={phase} className="op-legend-item">
                <span
                  className="op-legend-swatch"
                  style={{ backgroundColor: st.bg, borderColor: st.border, color: st.ink }}
                  aria-hidden="true"
                >
                  {st.symbol}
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
