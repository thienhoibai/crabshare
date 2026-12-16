import { Suspense, lazy, useMemo, useState } from 'react'
import { Box, ChevronDown, ChevronUp, Grid3x3, ZoomIn, ZoomOut } from '../../../shared/ui/icons'
import { OpBtn, OpLoading, OpNote } from '../../../shared/ui/console'
import type { HorizontalDir, NumberOrder, VerticalDir } from './boxTypes'
import { type PlannedWizardCell, toPreviewLayoutItems } from './numberingEngine'

const Rack3DView = lazy(() => import('./twin3d/Rack3DView'))

interface Props {
  rackLabel: string
  columns: number
  tiers: number
  planned: readonly PlannedWizardCell[]
  autoNumberEnabled: boolean
  horizontal: HorizontalDir
  vertical: VerticalDir
  order: NumberOrder
  duplicateSet: ReadonlySet<string>
  isIncomplete: boolean
  overLimit: boolean
  maxCells: number
}

function directionSummary(horizontal: HorizontalDir, vertical: VerticalDir, order: NumberOrder): string {
  const hArrow = horizontal === 'LeftToRight' ? '→' : '←'
  const vArrow = vertical === 'TopToBottom' ? '↓' : '↑'
  if (order === 'ColFirst') {
    return `${vArrow} Điền hết cột dọc rồi sang cột kế (${hArrow})`
  }
  return `${hArrow} Điền hết hàng ngang rồi đổi tầng (${vArrow})`
}

function shortCellLabel(code: string | null, compact: boolean): string {
  if (!code) return ''
  if (!compact || code.length <= 6) return code
  return `…${code.slice(-4)}`
}

export default function WizardLivePreview({
  rackLabel,
  columns,
  tiers,
  planned,
  autoNumberEnabled,
  horizontal,
  vertical,
  order,
  duplicateSet,
  isIncomplete,
  overLimit,
  maxCells,
}: Props) {
  const [viewMode, setViewMode] = useState<'2d' | '3d'>('2d')
  const [mobileOpen, setMobileOpen] = useState(true)
  const [zoom, setZoom] = useState(1)
  const [inspected, setInspected] = useState<PlannedWizardCell | null>(null)

  const cellMap = useMemo(() => {
    const map = new Map<string, PlannedWizardCell>()
    for (const c of planned) map.set(`${c.tierNo}:${c.columnNo}`, c)
    return map
  }, [planned])

  const firstCell = planned.length > 0 ? planned[0] : null
  const lastCell = planned.length > 0 ? planned[planned.length - 1] : null
  const preview3DItems = useMemo(
    () => (viewMode === '3d' && !isIncomplete && !overLimit ? toPreviewLayoutItems(planned) : []),
    [viewMode, isIncomplete, overLimit, planned],
  )

  const tierList = useMemo(() => Array.from({ length: tiers }, (_, i) => tiers - i), [tiers])
  const colList = useMemo(() => Array.from({ length: columns }, (_, i) => i + 1), [columns])
  const compact = columns > 12 || tiers > 10
  const baseCellPx = columns > 20 ? 30 : columns > 10 ? 38 : 44
  const cellPx = Math.max(24, Math.round(baseCellPx * zoom))

  return (
    <section className="op-wiz-preview-pane" aria-label="Xem trước sơ đồ kệ">
      <div className="op-wiz-preview-head">
        <div>
          <strong>{rackLabel || 'Kệ mới'}</strong>
          <small>
            {isIncomplete
              ? 'Nhập chiều ngang và số tầng để xem trước'
              : `${columns} ngang × ${tiers} tầng = ${(columns * tiers).toLocaleString('vi-VN')} hộp`}
          </small>
        </div>

        <div className="op-wiz-preview-tools">
          <div className="op-view-switch" role="tablist" aria-label="Chế độ xem trước">
            <button
              type="button"
              role="tab"
              aria-selected={viewMode === '2d'}
              className={viewMode === '2d' ? 'is-on' : ''}
              onClick={() => setViewMode('2d')}
            >
              <Grid3x3 size={14} /> 2D
            </button>
            <button
              type="button"
              role="tab"
              aria-selected={viewMode === '3d'}
              className={viewMode === '3d' ? 'is-on' : ''}
              onClick={() => setViewMode('3d')}
            >
              <Box size={14} /> 3D
            </button>
          </div>

          <button
            type="button"
            className="op-wiz-collapse-btn"
            aria-expanded={mobileOpen}
            onClick={() => setMobileOpen((v) => !v)}
          >
            {mobileOpen ? <ChevronUp size={15} /> : <ChevronDown size={15} />}
            <span>{mobileOpen ? 'Thu gọn' : 'Xem trước'}</span>
          </button>
        </div>
      </div>

      <div className={`op-wiz-preview-body ${mobileOpen ? '' : 'is-collapsed'}`}>
        {overLimit ? (
          <OpNote tone="danger">
            Vượt quá giới hạn <b>{maxCells.toLocaleString('vi-VN')}</b> ô mỗi lần tạo ({(columns * tiers).toLocaleString('vi-VN')} ô). Hãy giảm số hộp ngang hoặc số tầng để xem trước và tạo kệ.
          </OpNote>
        ) : viewMode === '3d' ? (
          isIncomplete ? (
            <div className="op-wiz-empty-sample">
              <div className="op-wiz-sample-grid" aria-hidden="true">
                {Array.from({ length: 15 }, (_, i) => <span key={i} />)}
              </div>
              <p>Nhập số hộp ngang và số tầng (≥ 1) để xem mô hình 3D trực tiếp.</p>
            </div>
          ) : (
            <Suspense fallback={<div className="op-3d-wrap"><div className="op-3d-fallback"><OpLoading label="Đang tải mô hình 3D…" /></div></div>}>
              <Rack3DView
                items={preview3DItems}
                selectedSlotId={null}
                highlightedSlotId={null}
                focusToken={0}
                onSelectSlot={() => {}}
                readOnly
                disablePaging
                showLegend={false}
                height={320}
              />
            </Suspense>
          )
        ) : (
          <>
            <div className="op-wiz-dir-bar">
              <span className="op-wiz-dir-pill">
                {autoNumberEnabled
                  ? directionSummary(horizontal, vertical, order)
                  : 'Lưới khung trống (chưa gán số hộp)'}
              </span>
              {!isIncomplete && (columns > 10 || tiers > 8) && (
                <span className="op-wiz-zoom">
                  <OpBtn type="button" sm variant="ghost" aria-label="Thu nhỏ" onClick={() => setZoom((z) => Math.max(0.6, +(z - 0.15).toFixed(2)))}>
                    <ZoomOut size={14} />
                  </OpBtn>
                  <small>{Math.round(zoom * 100)}%</small>
                  <OpBtn type="button" sm variant="ghost" aria-label="Phóng to" onClick={() => setZoom((z) => Math.min(1.6, +(z + 0.15).toFixed(2)))}>
                    <ZoomIn size={14} />
                  </OpBtn>
                </span>
              )}
            </div>

            {isIncomplete ? (
              <div className="op-wiz-empty-sample">
                <div className="op-wiz-sample-grid" aria-hidden="true">
                  {Array.from({ length: 15 }, (_, i) => <span key={i} />)}
                </div>
                <p>Nhập <b>Số hộp theo chiều ngang</b> và <b>Số tầng</b> để xem ngay sơ đồ kệ.</p>
              </div>
            ) : (
              <div className="op-wiz-scroll">
                <div className="op-wiz-grid-wrap">
                  {tierList.map((tierNo) => (
                    <div key={tierNo} className="op-wiz-tier-row">
                      <span className="op-wiz-tier-tag">T{tierNo}</span>
                      <div
                        className="op-wiz-tier-cells"
                        style={{ gridTemplateColumns: `repeat(${columns}, minmax(${cellPx}px, 1fr))` }}
                      >
                        {colList.map((colNo) => {
                          const cell = cellMap.get(`${tierNo}:${colNo}`)
                          const code = cell?.slotCode ?? null
                          const isFirst = autoNumberEnabled && firstCell?.tierNo === tierNo && firstCell?.columnNo === colNo
                          const isLast = autoNumberEnabled && lastCell?.tierNo === tierNo && lastCell?.columnNo === colNo
                          const isDup = code ? duplicateSet.has(code.toLowerCase()) : false
                          const title = code
                            ? `Hộp ${code} · Tầng ${tierNo} · Cột ${colNo}${isDup ? ' (Bị trùng)' : ''}`
                            : `Ô trống · Tầng ${tierNo} · Cột ${colNo}`
                          return (
                            <button
                              key={colNo}
                              type="button"
                              title={title}
                              onClick={() => cell && setInspected(cell)}
                              className={[
                                'op-wizard-cell',
                                !code ? 'is-unnumbered' : '',
                                isFirst ? 'is-first' : '',
                                isLast ? 'is-last' : '',
                                isDup ? 'is-dup' : '',
                              ].filter(Boolean).join(' ')}
                              style={{ minHeight: Math.max(26, Math.round(cellPx * 0.72)) }}
                            >
                              {isFirst && <em className="op-wiz-pin">Đầu</em>}
                              {isLast && !isFirst && <em className="op-wiz-pin is-end">Cuối</em>}
                              <span>{code ? shortCellLabel(code, compact) : ''}</span>
                            </button>
                          )
                        })}
                      </div>
                    </div>
                  ))}
                </div>
              </div>
            )}

            {!isIncomplete && (
              <div className="op-wiz-foot-meta">
                {autoNumberEnabled && firstCell?.slotCode && lastCell?.slotCode ? (
                  <span>
                    <b className="op-wiz-dot is-first" /> Ô đầu: <b>{firstCell.slotCode}</b>
                    {' · '}
                    <b className="op-wiz-dot is-last" /> Ô cuối: <b>{lastCell.slotCode}</b>
                  </span>
                ) : (
                  <span>Chưa gán số hộp, bạn có thể kéo chọn đánh số sau trên sơ đồ 2D.</span>
                )}
                {inspected && (
                  <span className="op-wiz-inspected">
                    Đang xem: <b>{inspected.slotCode ?? 'Ô trống'}</b> (T{inspected.tierNo}·C{inspected.columnNo})
                  </span>
                )}
              </div>
            )}
          </>
        )}
      </div>
    </section>
  )
}
