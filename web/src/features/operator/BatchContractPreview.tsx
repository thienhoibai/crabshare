/* Khung xem trước hợp đồng điện tử Lô P (Bước 4 Gửi duyệt):
   - Tờ A4 trắng xếp dọc trên khay nền xám dịu, badge nổi 1 / N cập nhật khi cuộn (cảm hứng TPBank).
   - Thanh công cụ desktop gọn: Mục lục nhảy nhanh, bật/tắt tô sáng dữ liệu vừa nhập, zoom, phóng to toàn màn hình, tải PDF gốc.
   - Modal toàn màn hình chia 2 cột trên desktop: mục lục cố định bên trái + chuỗi tờ A4 rộng 794px bên phải. */
import { useEffect, useMemo, useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { ChevronDown, Download, FileText, List, Maximize2, Sparkles, ZoomIn, ZoomOut } from '../../shared/ui/icons'
import type { BatchResponse } from '../../shared/api/api.gen'
import { http, openFile, OpBtn, OpError, OpLoading, OpModal } from '../../shared/ui/console'
import type { ContractPreviewContentResponse } from '../../shared/contracts/contractsApi'
import {
  parseContractPreview,
  type ContractBlock,
  type ContractSheet,
  type ContractTocItem,
  type InlineRun,
  type ParsedContract,
} from '../../shared/contracts/contractMarkdown'
import './batchContractPreview.css'
import { LotName } from '../../shared/lots/lots'

const ZOOM_LEVELS = [85, 100, 115] as const
type ZoomLevel = (typeof ZOOM_LEVELS)[number]

export interface BatchContractPreviewProps {
  batch: BatchResponse
  /** Gọi khi người tạo lô đã kéo tới cuối một trang, ở khung nhỏ hoặc cửa sổ lớn. */
  onPageRead: (page: number, total: number, templateVersion: string) => void
}

function renderRuns(runs: InlineRun[]) {
  return runs.map((run, idx) => {
    const content = run.bold ? <strong>{run.text}</strong> : run.text
    if (run.kind === 'filled') {
      return (
        <span key={idx} className="cp-val cp-val--filled" title={`Dữ liệu từ Lô P: ${run.label}`} data-field={run.key}>
          {content}
        </span>
      )
    }
    if (run.kind === 'pending') {
      return (
        <span key={idx} className="cp-val cp-val--pending" title="Sẽ tự động điền khi nhà đầu tư giữ chỗ hoặc Lô được duyệt" data-field={run.key}>
          {content}
        </span>
      )
    }
    return <span key={idx}>{content}</span>
  })
}

function renderBlock(block: ContractBlock, index: number, idPrefix: string) {
  switch (block.kind) {
    case 'heading': {
      const id = block.id ? `${idPrefix}-${block.id}` : undefined
      if (block.level === 1) return <h1 key={index} id={id} className="cp-doc-h1">{renderRuns(block.runs)}</h1>
      if (block.level === 2) return <h2 key={index} id={id} className="cp-doc-h2">{renderRuns(block.runs)}</h2>
      return <h3 key={index} id={id} className="cp-doc-h3">{renderRuns(block.runs)}</h3>
    }
    case 'centered':
      return <p key={index} className={`cp-doc-center ${block.bold ? 'is-bold' : ''}`}>{renderRuns(block.runs)}</p>
    case 'right':
      return <p key={index} className="cp-doc-right">{renderRuns(block.runs)}</p>
    case 'paragraph':
      return (
        <p key={index} className="cp-doc-p" style={block.depth > 0 ? { paddingLeft: `${block.depth * 18}px` } : undefined}>
          {renderRuns(block.runs)}
        </p>
      )
    case 'list':
      return (
        <div key={index} className="cp-doc-list" style={block.depth > 0 ? { paddingLeft: `${block.depth * 18}px` } : undefined}>
          <span className="cp-doc-list__mark">{block.marker}</span>
          <span className="cp-doc-list__body">{renderRuns(block.runs)}</span>
        </div>
      )
    case 'note':
      return <p key={index} className="cp-doc-note">{renderRuns(block.runs)}</p>
    case 'formula':
      return (
        <div key={index} className="cp-doc-formula" style={block.depth > 0 ? { marginLeft: `${block.depth * 18}px` } : undefined}>
          {renderRuns(block.runs)}
        </div>
      )
    case 'table': {
      const totalWeight = block.columns.reduce((sum, c) => sum + c.weight, 0) || 1
      return (
        <div key={index} className="cp-doc-table-wrap">
          <table className="cp-doc-table">
            <colgroup>
              {block.columns.map((col, ci) => (
                <col key={ci} style={{ width: `${(col.weight / totalWeight) * 100}%` }} />
              ))}
            </colgroup>
            {block.header.length > 0 && (
              <thead>
                {block.header.map((row, ri) => (
                  <tr key={ri}>
                    {row.map((cell, ci) => (
                      <th key={ci} className={block.columns[ci]?.align === 'right' ? 'is-num' : undefined}>
                        {renderRuns(cell)}
                      </th>
                    ))}
                  </tr>
                ))}
              </thead>
            )}
            <tbody>
              {block.rows.map((row, ri) => (
                <tr key={ri} className={row.isAnnexData ? 'is-annex-data' : undefined}>
                  {row.cells.map((cell, ci) => (
                    <td key={ci} className={block.columns[ci]?.align === 'right' ? 'is-num' : undefined}>
                      {renderRuns(cell)}
                    </td>
                  ))}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )
    }
    case 'signatures':
      return (
        <div key={index} id={`${idPrefix}-${block.id}`} className="cp-sigs">
          <div className="cp-sigs__grid">
            <div className="cp-sigs__col">
              <div className="cp-sigs__who">ĐẠI DIỆN BÊN A</div>
              <div className="cp-sigs__box">Chữ ký số của Bên A</div>
              <div className="cp-sigs__name">{block.operatorName}</div>
              <div className="cp-sigs__role">Bên nuôi</div>
            </div>
            <div className="cp-sigs__col">
              <div className="cp-sigs__who">BÊN B</div>
              <div className="cp-sigs__box">Chữ ký số của Bên B</div>
              <div className="cp-sigs__name">{block.investorName}</div>
              <div className="cp-sigs__role">Nhà đầu tư</div>
            </div>
          </div>
          <p className="cp-sigs__foot">
            Thời điểm ký của mỗi Bên ghi trong chữ ký số. CrabShare điều phối việc ký, không ký thay và không là một bên của Hợp đồng.
          </p>
        </div>
      )
  }
}

function useActivePage(trayRef: React.RefObject<HTMLDivElement | null>, sheetCount: number) {
  const [activePage, setActivePage] = useState(1)

  useEffect(() => {
    setActivePage(1)
    const root = trayRef.current
    if (!root || sheetCount <= 1 || typeof IntersectionObserver === 'undefined') return
    const sheets = Array.from(root.querySelectorAll<HTMLElement>('[data-sheet-page]'))
    if (sheets.length === 0) return

    const ratios = new Map<number, number>()
    const observer = new IntersectionObserver(
      (entries) => {
        for (const entry of entries) {
          const page = Number(entry.target.getAttribute('data-sheet-page'))
          if (page > 0) ratios.set(page, entry.intersectionRatio)
        }
        let bestPage = 1
        let bestRatio = -1
        for (const [page, ratio] of ratios.entries()) {
          if (ratio > bestRatio) {
            bestRatio = ratio
            bestPage = page
          }
        }
        if (bestRatio > 0) setActivePage(bestPage)
      },
      { root, threshold: [0.1, 0.25, 0.5, 0.75] },
    )
    for (const el of sheets) observer.observe(el)
    return () => observer.disconnect()
  }, [trayRef, sheetCount])

  return activePage
}

function SheetsStack({
  data,
  sheets,
  highlight,
  zoom,
  idPrefix,
  onPageRead,
}: {
  data: ContractPreviewContentResponse
  sheets: ContractSheet[]
  highlight: boolean
  zoom: ZoomLevel
  idPrefix: string
  onPageRead: BatchContractPreviewProps['onPageRead']
}) {
  const stackRef = useRef<HTMLDivElement | null>(null)
  const onPageReadRef = useRef(onPageRead)
  useEffect(() => {
    onPageReadRef.current = onPageRead
  })

  // Một trang tính là đã đọc khi chân trang của nó thật sự hiện trên màn hình.
  useEffect(() => {
    const feet = stackRef.current?.querySelectorAll<HTMLElement>('.cp-sheet__foot') ?? []
    const observer = new IntersectionObserver((entries) => {
      for (const entry of entries) {
        const page = Number(entry.target.closest('[data-sheet-page]')?.getAttribute('data-sheet-page'))
        if (entry.isIntersecting && page > 0) onPageReadRef.current(page, sheets.length, data.templateVersion)
      }
    })
    for (const foot of feet) observer.observe(foot)
    return () => observer.disconnect()
  }, [sheets, data.templateVersion])

  return (
    <div
      ref={stackRef}
      className={`cp-stack ${highlight ? 'cp-paper--highlight' : ''}`}
      style={{ '--cp-scale': String(zoom / 100) } as React.CSSProperties}
    >
      {sheets.map((sheet) => (
        <article
          key={sheet.pageNumber}
          className="cp-sheet"
          data-sheet-page={sheet.pageNumber}
          aria-label={`Trang ${sheet.pageNumber} trên ${sheets.length}`}
        >
          <div className="cp-sheet__body">
            {sheet.pageNumber === 1 && (
              <div className="cp-demo-banner">
                <strong>BẢN DEMO CỦA ĐỒ ÁN — MẪU HỢP ĐỒNG CHƯA ĐƯỢC RÀ SOÁT PHÁP LÝ</strong>
                <span>{data.legalNotice}</span>
              </div>
            )}
            {sheet.blocks.map((block, idx) => renderBlock(block, idx, idPrefix))}
          </div>
          <footer className="cp-sheet__foot">
            <span>{data.contractNo} · <LotName code={data.batchCode} /> · Mẫu {data.templateVersion}</span>
            <span>Trang {sheet.pageNumber}/{sheets.length}</span>
          </footer>
        </article>
      ))}
    </div>
  )
}

function BatchContractModal({
  data,
  parsed,
  highlight,
  zoom,
  onToggleHighlight,
  onZoomChange,
  onDownloadPdf,
  onPageRead,
  onClose,
}: {
  data: ContractPreviewContentResponse
  parsed: ParsedContract
  highlight: boolean
  zoom: ZoomLevel
  onToggleHighlight: () => void
  onZoomChange: (next: ZoomLevel) => void
  onDownloadPdf: () => void
  onPageRead: BatchContractPreviewProps['onPageRead']
  onClose: () => void
}) {
  const trayRef = useRef<HTMLDivElement | null>(null)
  const activePage = useActivePage(trayRef, parsed.sheets.length)
  const zoomIdx = ZOOM_LEVELS.indexOf(zoom)

  const scrollToSection = (item: ContractTocItem) => {
    const target = trayRef.current?.querySelector<HTMLElement>(`#modal-${item.id}`)
    target?.scrollIntoView({ behavior: 'smooth', block: 'start' })
  }

  return (
    <OpModal
      title="Hợp đồng điện tử"
      sub={<><LotName code={data.batchCode} /> · Mẫu {data.templateVersion} · Bản xem trước</>}
      onClose={onClose}
      wide
    >
      <div className="cp-modal-shell">
        <div className="cp-modal__controls">
          <span className="cp-modal__page">Trang {activePage} / {parsed.sheets.length}</span>
          <button
            type="button"
            className={`cp-tool ${highlight ? 'is-on' : ''}`}
            aria-pressed={highlight}
            onClick={onToggleHighlight}
          >
            <Sparkles size={14} /> Nổi dữ liệu
          </button>
          <div className="cp-zoom" role="group" aria-label="Phóng to thu nhỏ">
            <button
              type="button"
              className="cp-zoom__btn"
              aria-label="Thu nhỏ"
              disabled={zoomIdx <= 0}
              onClick={() => onZoomChange(ZOOM_LEVELS[Math.max(0, zoomIdx - 1)])}
            >
              <ZoomOut size={14} />
            </button>
            <span className="cp-zoom__val">{zoom}%</span>
            <button
              type="button"
              className="cp-zoom__btn"
              aria-label="Phóng to"
              disabled={zoomIdx >= ZOOM_LEVELS.length - 1}
              onClick={() => onZoomChange(ZOOM_LEVELS[Math.min(ZOOM_LEVELS.length - 1, zoomIdx + 1)])}
            >
              <ZoomIn size={14} />
            </button>
          </div>
          <button type="button" className="cp-tool" onClick={onDownloadPdf}>
            <Download size={14} /> Tải PDF
          </button>
        </div>

        <div className="cp-modal__body">
          <aside className="cp-modal__toc" aria-label="Mục lục hợp đồng">
            <div className="cp-modal__toc-head">Mục lục hợp đồng</div>
            <nav className="cp-modal__toc-list">
              {parsed.toc.map((item) => (
                <button
                  key={item.id}
                  type="button"
                  className={`cp-toc-item is-${item.kind} ${item.pageNumber === activePage ? 'is-active' : ''}`}
                  onClick={() => scrollToSection(item)}
                >
                  <span className="cp-toc-item__title">{item.title}</span>
                  <span className="cp-toc-item__page">Tr. {item.pageNumber}</span>
                </button>
              ))}
            </nav>
          </aside>

          <div ref={trayRef} className="cp-tray cp-tray--modal">
            <div className="cp-page-pill" aria-live="polite">{activePage} / {parsed.sheets.length}</div>
            <SheetsStack data={data} sheets={parsed.sheets} highlight={highlight} zoom={zoom} idPrefix="modal" onPageRead={onPageRead} />
          </div>
        </div>
      </div>
    </OpModal>
  )
}

export default function BatchContractPreview({ batch, onPageRead }: BatchContractPreviewProps) {
  const plan = batch.costPlan
  const [highlight, setHighlight] = useState(true)
  const [zoom, setZoom] = useState<ZoomLevel>(100)
  const [tocOpen, setTocOpen] = useState(false)
  const [fullscreen, setFullscreen] = useState(false)
  const trayRef = useRef<HTMLDivElement | null>(null)
  const tocRef = useRef<HTMLDivElement | null>(null)

  const offersSig = batch.offers.map((o) => `${o.specCode}:${o.pricePerKg}:${o.offeredQuantity}`).join(',')
  const preview = useQuery<ContractPreviewContentResponse>({
    queryKey: [
      'batch-contract-preview',
      batch.batchCode,
      batch.title,
      batch.plannedQuantity,
      batch.holdingDays,
      batch.survivalThresholdPct,
      batch.deliveryRadiusKm,
      batch.minViableCapital,
      batch.targetCapital,
      batch.baseRemunerationPct,
      batch.floorPricePerKg,
      batch.offtakeBuyer?.partyId ?? null,
      offersSig,
      plan?.versionNo ?? null,
      plan?.total ?? null,
      plan?.seedWeightTolerancePct ?? null,
      plan?.items.length ?? 0,
      plan?.milestones.length ?? 0,
    ],
    queryFn: async () =>
      (await http.get<ContractPreviewContentResponse>(`/api/batches/${encodeURIComponent(batch.batchCode)}/contract-preview/content`)).data,
    enabled: !!plan,
    retry: false,
  })

  const parsed = useMemo(() => (preview.data ? parseContractPreview(preview.data) : null), [preview.data])
  const activePage = useActivePage(trayRef, parsed?.sheets.length ?? 0)

  // Đóng menu Mục lục khi bấm ra ngoài.
  useEffect(() => {
    if (!tocOpen) return
    const onPointerDown = (e: MouseEvent) => {
      if (tocRef.current && !tocRef.current.contains(e.target as Node)) setTocOpen(false)
    }
    document.addEventListener('mousedown', onPointerDown)
    return () => document.removeEventListener('mousedown', onPointerDown)
  }, [tocOpen])

  const downloadPdf = () =>
    void openFile(`/api/batches/${encodeURIComponent(batch.batchCode)}/contract-preview`, `Ban nhap hop dong - ${batch.title}.pdf`)

  if (!plan) {
    return (
      <section className="cp-shell cp-shell--empty" aria-label="Bản xem trước hợp đồng điện tử">
        <div className="cp-empty">
          <span className="cp-empty__icon"><FileText size={26} /></span>
          <h2 className="cp-empty__title">Chưa có bản xem trước hợp đồng</h2>
          <p className="cp-empty__sub">
            Lưu kế hoạch chi phí ở Bước 1 để hệ thống tự điền số liệu vào bản hợp đồng hợp tác dành cho nhà đầu tư.
          </p>
        </div>
      </section>
    )
  }

  if (preview.isPending) {
    return (
      <section className="cp-shell" aria-label="Bản xem trước hợp đồng điện tử">
        <div className="cp-bar">
          <div className="cp-bar__title">
            <FileText size={16} />
            <strong>Hợp đồng điện tử</strong>
          </div>
        </div>
        <div className="cp-tray cp-tray--loading">
          <OpLoading label="Đang tạo bản xem trước hợp đồng…" />
        </div>
      </section>
    )
  }

  if (preview.isError || !preview.data || !parsed) {
    return (
      <section className="cp-shell" aria-label="Bản xem trước hợp đồng điện tử">
        <div className="cp-bar">
          <div className="cp-bar__title">
            <FileText size={16} />
            <strong>Hợp đồng điện tử</strong>
          </div>
          <OpBtn sm variant="ghost" onClick={downloadPdf}><Download size={15} /> Tải PDF</OpBtn>
        </div>
        <div className="cp-error-wrap">
          <OpError error={preview.error} onRetry={() => void preview.refetch()} />
        </div>
      </section>
    )
  }

  const data = preview.data
  const zoomIdx = ZOOM_LEVELS.indexOf(zoom)

  const jumpTo = (item: ContractTocItem) => {
    setTocOpen(false)
    const target = trayRef.current?.querySelector<HTMLElement>(`#inline-${item.id}`)
    target?.scrollIntoView({ behavior: 'smooth', block: 'start' })
  }

  return (
    <section className="cp-shell" aria-label="Bản xem trước hợp đồng điện tử">
      <header className="cp-bar">
        <div className="cp-bar__title">
          <FileText size={16} />
          <strong>Hợp đồng điện tử</strong>
          <span className="cp-pill">Mẫu {data.templateVersion}</span>
        </div>

        <div className="cp-bar__actions">
          <div className="cp-toc-pop" ref={tocRef}>
            <button
              type="button"
              className={`cp-tool ${tocOpen ? 'is-on' : ''}`}
              aria-expanded={tocOpen}
              onClick={() => setTocOpen((v) => !v)}
            >
              <List size={14} /> Mục lục <ChevronDown size={13} />
            </button>
            {tocOpen && (
              <div className="cp-toc-menu" role="menu" aria-label="Nhảy nhanh tới mục trong hợp đồng">
                {parsed.toc.map((item) => (
                  <button
                    key={item.id}
                    type="button"
                    role="menuitem"
                    className={`cp-toc-item is-${item.kind} ${item.pageNumber === activePage ? 'is-active' : ''}`}
                    onClick={() => jumpTo(item)}
                  >
                    <span className="cp-toc-item__title">{item.title}</span>
                    <span className="cp-toc-item__page">Tr. {item.pageNumber}</span>
                  </button>
                ))}
              </div>
            )}
          </div>

          <button
            type="button"
            className={`cp-tool ${highlight ? 'is-on' : ''}`}
            aria-pressed={highlight}
            onClick={() => setHighlight((v) => !v)}
          >
            <Sparkles size={14} /> Nổi dữ liệu
          </button>

          <div className="cp-zoom" role="group" aria-label="Phóng to thu nhỏ">
            <button
              type="button"
              className="cp-zoom__btn"
              aria-label="Thu nhỏ"
              disabled={zoomIdx <= 0}
              onClick={() => setZoom(ZOOM_LEVELS[Math.max(0, zoomIdx - 1)])}
            >
              <ZoomOut size={14} />
            </button>
            <span className="cp-zoom__val">{zoom}%</span>
            <button
              type="button"
              className="cp-zoom__btn"
              aria-label="Phóng to"
              disabled={zoomIdx >= ZOOM_LEVELS.length - 1}
              onClick={() => setZoom(ZOOM_LEVELS[Math.min(ZOOM_LEVELS.length - 1, zoomIdx + 1)])}
            >
              <ZoomIn size={14} />
            </button>
          </div>

          <button
            type="button"
            className="cp-tool cp-tool--primary"
            aria-label="Xem trước hợp đồng kích thước lớn"
            onClick={() => setFullscreen(true)}
          >
            <Maximize2 size={14} /> Xem kích thước lớn
          </button>

          <button type="button" className="cp-tool" onClick={downloadPdf}>
            <Download size={14} /> Tải PDF
          </button>
        </div>
      </header>

      <div className="cp-legend">
        <div className="cp-legend__items">
          <span className="cp-legend__item">
            <i className="cp-swatch cp-swatch--filled" /> Dữ liệu từ Lô P ({parsed.filledFieldCount} mục)
          </span>
          <span className="cp-legend__item">
            <i className="cp-swatch cp-swatch--pending" /> Điền khi nhà đầu tư giữ chỗ
          </span>
        </div>
      </div>

      <div ref={trayRef} className="cp-tray">
        <div className="cp-page-pill" aria-live="polite">{activePage} / {parsed.sheets.length}</div>
        <SheetsStack data={data} sheets={parsed.sheets} highlight={highlight} zoom={zoom} idPrefix="inline" onPageRead={onPageRead} />
      </div>

      {fullscreen && (
        <BatchContractModal
          data={data}
          parsed={parsed}
          highlight={highlight}
          zoom={zoom}
          onToggleHighlight={() => setHighlight((v) => !v)}
          onZoomChange={setZoom}
          onDownloadPdf={downloadPdf}
          onPageRead={onPageRead}
          onClose={() => setFullscreen(false)}
        />
      )}
    </section>
  )
}
