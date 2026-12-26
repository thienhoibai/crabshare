/* Thanh chuyển trang của sơ đồ chia theo kệ: trang trước/sau, chọn dãy, nhảy tới kệ, số kệ mỗi trang. */
import { ChevronLeft, ChevronRight } from '../../../../shared/ui/icons'
import { Select } from '../../../../shared/ui/console'
import { PHASE_STYLES } from '../boxPalette'
import type { BoxPhase } from '../boxTypes'
import { ALL_ROWS_FILTER, DEFAULT_RACKS_PER_PAGE, type RacksPerPageOption } from './paging3d'
import type { RackPages } from './useRackPages'

const num = (n: number) => new Intl.NumberFormat('vi-VN').format(n)

export const phaseLabel = (phase: string) => PHASE_STYLES[phase as BoxPhase]?.label ?? phase

export default function RackPagerBar({ pages, filterPhase = '', of = 'sơ đồ 3D' }: { pages: RackPages; filterPhase?: string; of?: string }) {
  const { paging, page, index, racksPerPage } = pages
  if (!page) return null

  const shown = paging.allRacks.length > 1
    && (paging.pages.length > 1 || paging.defaultPageCount > 1 || racksPerPage !== DEFAULT_RACKS_PER_PAGE || paging.activeRow !== ALL_ROWS_FILTER)
  if (!shown) {
    return filterPhase ? (
      <div className="op-3d-filter-meta">
        Đang lọc trạng thái <b>{phaseLabel(filterPhase)}</b>: {num(paging.totalMatchingBoxes)} hộp khớp trên {num(paging.allRacks.length)} kệ.
      </div>
    ) : null
  }

  return (
    <nav className="op-3d-pager" aria-label={`Phân trang ${of}`}>
      <div className="op-3d-pager__nav">
        <button type="button" className="rd-iconbtn" disabled={index <= 0} onClick={() => pages.goTo(index - 1)} aria-label="Trang kệ trước">
          <ChevronLeft size={18} />
        </button>
        <div className="op-3d-pager__info">
          <strong className="op-3d-pager__title">Trang {index + 1}/{paging.pages.length} · {page.label}</strong>
          <small className="op-3d-pager__meta">
            {filterPhase
              ? `${num(page.matchingBoxes)} khớp (${num(page.totalBoxes)} hộp trên trang) · tổng ${num(paging.totalMatchingBoxes)} khớp / ${num(paging.allRacks.length)} kệ`
              : `${num(page.totalBoxes)} / ${num(paging.totalBoxes)} hộp · ${num(paging.filteredRacks.length)} kệ`}
          </small>
        </div>
        <button type="button" className="rd-iconbtn" disabled={index >= paging.pages.length - 1} onClick={() => pages.goTo(index + 1)} aria-label="Trang kệ sau">
          <ChevronRight size={18} />
        </button>
      </div>

      <div className="op-3d-pager__controls">
        {paging.rows.length > 1 && (
          <Select sm value={paging.activeRow} onChange={(e) => pages.filterRow(e.target.value)} aria-label={`Chọn dãy trên ${of}`}>
            <option value={ALL_ROWS_FILTER}>Tất cả dãy ({num(paging.allRacks.length)} kệ)</option>
            {paging.rows.map((r) => (
              <option key={r.rowCode} value={r.rowCode}>{r.label} ({num(r.rackCount)} kệ · {num(r.boxCount)} hộp)</option>
            ))}
          </Select>
        )}
        <Select sm value={pages.currentRackKey} onChange={(e) => pages.pickRack(e.target.value)} aria-label={`Nhảy tới kệ trên ${of}`}>
          {paging.filteredRacks.map((r) => (
            <option key={r.key} value={r.key}>{r.label} ({num(r.boxCount)} hộp{filterPhase ? ` · ${num(r.matchingCount)} khớp` : ''})</option>
          ))}
        </Select>
        <Select sm value={String(racksPerPage)} onChange={(e) => pages.resize(Number(e.target.value) as RacksPerPageOption)} aria-label="Số kệ mỗi trang">
          <option value="1">1 kệ / trang</option>
          <option value="2">2 kệ / trang</option>
          <option value="4">4 kệ / trang</option>
        </Select>
      </div>
    </nav>
  )
}
