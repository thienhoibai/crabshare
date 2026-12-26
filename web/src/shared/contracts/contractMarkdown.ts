/* Chuyển mẫu Markdown hợp đồng (cú pháp khớp ContractPdfRenderer.cs) + map giá trị đã điền thành các trang A4
   để hiển thị trực tiếp trên web, giữ nguyên nhận diện từng trường Operator đã nhập so với ô chờ nhà đầu tư. */
import type { ContractPreviewContentResponse } from './contractsApi'

export type InlineRun =
  | { kind: 'text'; text: string; bold: boolean }
  | { kind: 'filled'; key: string; text: string; bold: boolean; label: string }
  | { kind: 'pending'; key: string; text: string; bold: boolean }

export type TableColumn = { weight: number; align: 'left' | 'right' }

export type ContractBlock =
  | { kind: 'heading'; level: 1 | 2 | 3; id?: string; runs: InlineRun[] }
  | { kind: 'centered'; bold: boolean; runs: InlineRun[] }
  | { kind: 'right'; runs: InlineRun[] }
  | { kind: 'paragraph'; depth: number; runs: InlineRun[] }
  | { kind: 'list'; marker: string; depth: number; runs: InlineRun[] }
  | { kind: 'note'; runs: InlineRun[] }
  | { kind: 'formula'; depth: number; runs: InlineRun[] }
  | { kind: 'table'; columns: TableColumn[]; header: InlineRun[][][]; rows: { cells: InlineRun[][]; isAnnexData: boolean }[] }
  | { kind: 'signatures'; id: string; operatorName: string; investorName: string }

export interface ContractTocItem {
  id: string
  title: string
  pageNumber: number
  kind: 'section' | 'article' | 'annex' | 'signatures'
}

export interface ContractSheet {
  pageNumber: number
  blocks: ContractBlock[]
}

export interface ParsedContract {
  sheets: ContractSheet[]
  toc: ContractTocItem[]
  filledFieldCount: number
}

const FIELD_LABELS: Record<string, string> = {
  'operator.legal_name': 'Tên pháp lý hộ nuôi',
  'operator.tax_code': 'Mã số thuế',
  'operator.farm_address': 'Địa chỉ trại nuôi',
  'operator.representative': 'Người đại diện',
  'operator.phone': 'Điện thoại trại nuôi',
  'operator.payout_account': 'Tài khoản nhận giải ngân',
  'batch.batch_code': 'Mã Lô',
  'batch.title': 'Tên Lô',
  'batch.crab_type': 'Loại cua',
  'batch.planned_quantity': 'Sản lượng kế hoạch',
  'batch.holding_mode': 'Hình thức nuôi',
  'batch.cycle_days': 'Số ngày nuôi dự kiến',
  'batch.sourcing_lead_days': 'Thời gian chuẩn bị giống sau chốt vốn',
  'batch.expected_receipt_date': 'Ngày nhận cua dự kiến',
  'batch.sale_period': 'Thời điểm bán',
  'batch.sale_days': 'Số ngày bán sau thu hoạch',
  'batch.min_viable_capital': 'Vốn tối thiểu khả thi',
  'batch.target_capital': 'Vốn mục tiêu',
  'batch.min_contribution': 'Mức góp tối thiểu',
  'batch.standard_cost_per_crab': 'Chi phí chuẩn mỗi con',
  'batch.settlement_basis': 'Cơ sở quyết toán',
  'batch.delivery_radius_km': 'Bán kính giao hàng',
  'batch.committed_buyer': 'Bên cam kết thu mua',
  'batch.floor_price_per_kg': 'Giá sàn',
  'batch.platform_fee_rate_pct': 'Tỷ lệ phí nền tảng',
  'standard_cost.version_no': 'Phiên bản kế hoạch chi phí',
  'standard_cost.total': 'Tổng Chi phí chuẩn',
  'param.min_preorder_pct': 'Tỷ lệ đặt trước tối thiểu',
  'param.hold_minutes': 'Thời gian giữ chỗ',
  'param.deposit_pct': 'Tỷ lệ cọc đặt trước',
  'param.return_window_hours': 'Hạn đổi trả',
  'settlement.feedback_days': 'Hạn phản hồi quyết toán',
}

const PLACEHOLDER_RE = /\{\{\s*([a-z_]+\.[a-z_]+)\s*\}\}/g
const ANNEX_LINE_RE = /^\{\{\s*(annex\.[a-z_]+)\s*\}\}$/
const LIST_LABEL_RE = /^(\d{1,2}\.|[a-zđ]\))\s+/
const SPEC_CELL_RE = /^:?-+:?$/

type SourceLine = { raw: string; isAnnexData: boolean }
type RawEntry = ContractBlock | { kind: 'page-break' }

function plainTextOf(runs: InlineRun[]): string {
  return runs.map((r) => r.text).join('')
}

function parseInline(
  raw: string,
  values: Record<string, string>,
  pendingSet: Set<string>,
  filledKeys: Set<string>,
  baseBold = false,
): InlineRun[] {
  const runs: InlineRun[] = []
  const parts = raw.normalize('NFC').split('**')
  for (let p = 0; p < parts.length; p++) {
    const bold = baseBold || p % 2 === 1
    const segment = parts[p]
    if (!segment) continue
    let last = 0
    PLACEHOLDER_RE.lastIndex = 0
    let match: RegExpExecArray | null
    while ((match = PLACEHOLDER_RE.exec(segment)) !== null) {
      if (match.index > last) {
        runs.push({ kind: 'text', text: segment.slice(last, match.index), bold })
      }
      const key = match[1]
      const val = (values[key] ?? '').trim()
      const isPending =
        pendingSet.has(key)
        || val === '…………'
        || val.startsWith('(điền khi')
        || val === 'Admin đặt khi duyệt Lô'
        || val.startsWith('Trong vòng ')
        || val.startsWith('Chưa khai tài khoản')

      if (isPending) {
        runs.push({ kind: 'pending', key, text: val || '…………', bold })
      } else if (key.startsWith('contract.')) {
        runs.push({ kind: 'text', text: val || '—', bold })
      } else {
        if (val) filledKeys.add(key)
        runs.push({
          kind: 'filled',
          key,
          text: val || '—',
          bold,
          label: FIELD_LABELS[key] ?? 'Dữ liệu từ Lô P',
        })
      }
      last = match.index + match[0].length
    }
    if (last < segment.length) {
      runs.push({ kind: 'text', text: segment.slice(last), bold })
    }
  }
  return runs
}

function splitCells(row: string): string[] {
  let trimmed = row.trim()
  if (trimmed.startsWith('|')) trimmed = trimmed.slice(1)
  if (trimmed.endsWith('|')) trimmed = trimmed.slice(0, -1)
  return trimmed.split('|').map((c) => c.trim())
}

function isSpecRow(cells: string[]): boolean {
  return cells.length > 0 && cells.every((c) => SPEC_CELL_RE.test(c))
}

function parseTable(
  block: SourceLine[],
  values: Record<string, string>,
  pendingSet: Set<string>,
  filledKeys: Set<string>,
): ContractBlock {
  const parsed = block.map((line) => ({ cells: splitCells(line.raw), isAnnexData: line.isAnnexData }))
  const specIndices = parsed.reduce<number[]>((acc, r, idx) => (isSpecRow(r.cells) ? [...acc, idx] : acc), [])
  const maxCols = Math.max(1, ...parsed.map((r) => r.cells.length))
  const spec = specIndices.length > 0 ? parsed[specIndices[0]].cells : Array.from({ length: maxCols }, () => '---')

  const headerRaw =
    specIndices.length >= 2
      ? parsed.slice(specIndices[0] + 1, specIndices[1])
      : specIndices.length === 1 && specIndices[0] > 0
        ? parsed.slice(0, specIndices[0])
        : []

  const bodyStart =
    specIndices.length >= 2
      ? specIndices[1] + 1
      : specIndices.length === 1
        ? specIndices[0] + 1
        : 0
  const bodyRaw = parsed.slice(bodyStart).filter((r) => !isSpecRow(r.cells))

  const columns: TableColumn[] = spec.map((c) => ({
    weight: Math.max(1, (c.match(/-/g) ?? []).length),
    align: c.endsWith(':') ? 'right' : 'left',
  }))

  const header = headerRaw.map((r) =>
    columns.map((_, colIdx) => parseInline(r.cells[colIdx] ?? '', values, pendingSet, filledKeys, true)),
  )
  const rows = bodyRaw.map((r) => ({
    isAnnexData: r.isAnnexData,
    cells: columns.map((_, colIdx) => parseInline(r.cells[colIdx] ?? '', values, pendingSet, filledKeys, false)),
  }))

  return { kind: 'table', columns, header, rows }
}

function estimateHeight(block: ContractBlock): number {
  switch (block.kind) {
    case 'heading':
      return block.level === 1 ? 52 : block.level === 2 ? 40 : 32
    case 'centered':
      return 24
    case 'right':
      return 30
    case 'note':
      return 24 + Math.ceil(plainTextOf(block.runs).length / 95) * 18
    case 'formula':
      return 36 + Math.ceil(plainTextOf(block.runs).length / 76) * 22
    case 'paragraph':
    case 'list':
      return 12 + Math.max(1, Math.ceil(plainTextOf(block.runs).length / 82)) * 22
    case 'table':
      return 28 + block.header.length * 34 + block.rows.length * 32
    case 'signatures':
      return 190
  }
}

export function parseContractPreview(data: ContractPreviewContentResponse): ParsedContract {
  const pendingSet = new Set(data.investorPendingKeys)
  const filledKeys = new Set<string>()

  // Mở rộng các dòng bảng phụ lục {{annex.*}} trước khi tách block để giữ nguyên cấu trúc bảng Markdown.
  const expanded: SourceLine[] = []
  for (const rawLine of data.templateMarkdown.replace(/\r\n/g, '\n').split('\n')) {
    const match = ANNEX_LINE_RE.exec(rawLine.trim())
    if (match) {
      const annexKey = match[1]
      const annexValue = (data.values[annexKey] ?? '').trim()
      if (annexValue) {
        filledKeys.add(annexKey)
        for (const row of annexValue.split('\n')) {
          expanded.push({ raw: row, isAnnexData: true })
        }
      }
    } else {
      expanded.push({ raw: rawLine, isAnnexData: false })
    }
  }

  const entries: RawEntry[] = []
  const tocDraft: Omit<ContractTocItem, 'pageNumber'>[] = []
  let secCounter = 0

  for (let i = 0; i < expanded.length; i++) {
    const raw = expanded[i].raw.trimEnd()
    const text = raw.trimStart()
    const depth = Math.floor((raw.length - text.length) / 2)
    if (!text) continue

    if (text.startsWith('|')) {
      const tableLines: SourceLine[] = []
      while (i < expanded.length && expanded[i].raw.trimStart().startsWith('|')) {
        tableLines.push(expanded[i])
        i++
      }
      i--
      entries.push(parseTable(tableLines, data.values, pendingSet, filledKeys))
      continue
    }

    if (text === '---') {
      entries.push({ kind: 'page-break' })
      continue
    }

    if (text === '[[chu_ky]]') {
      const id = 'ct-signatures'
      tocDraft.push({ id, title: 'Chữ ký các Bên', kind: 'signatures' })
      entries.push({ kind: 'signatures', id, operatorName: data.operatorName, investorName: data.investorPlaceholder })
      continue
    }

    if (text.startsWith('## ')) {
      const runs = parseInline(text.slice(3), data.values, pendingSet, filledKeys, true)
      const title = plainTextOf(runs).trim()
      const id = `ct-sec-${++secCounter}`
      tocDraft.push({
        id,
        title,
        kind: title.toUpperCase().startsWith('PHỤ LỤC') ? 'annex' : 'article',
      })
      entries.push({ kind: 'heading', level: 2, id, runs })
      continue
    }

    if (text.startsWith('### ')) {
      const runs = parseInline(text.slice(4), data.values, pendingSet, filledKeys, true)
      const title = plainTextOf(runs).trim()
      const upper = title.toUpperCase()
      let id: string | undefined
      if (upper.startsWith('BÊN A') || upper.startsWith('BÊN B')) {
        id = `ct-sec-${++secCounter}`
        tocDraft.push({ id, title, kind: 'section' })
      }
      entries.push({ kind: 'heading', level: 3, id, runs })
      continue
    }

    if (text.startsWith('# ')) {
      entries.push({ kind: 'heading', level: 1, runs: parseInline(text.slice(2), data.values, pendingSet, filledKeys, true) })
      continue
    }

    if (text.startsWith('^^ ')) {
      entries.push({ kind: 'centered', bold: true, runs: parseInline(text.slice(3), data.values, pendingSet, filledKeys, true) })
      continue
    }

    if (text.startsWith('^> ')) {
      entries.push({ kind: 'right', runs: parseInline(text.slice(3), data.values, pendingSet, filledKeys) })
      continue
    }

    if (text.startsWith('^ ')) {
      entries.push({ kind: 'centered', bold: false, runs: parseInline(text.slice(2), data.values, pendingSet, filledKeys) })
      continue
    }

    if (text.startsWith('>> ')) {
      entries.push({ kind: 'formula', depth, runs: parseInline(text.slice(3), data.values, pendingSet, filledKeys) })
      continue
    }

    if (text.startsWith('> ')) {
      entries.push({ kind: 'note', runs: parseInline(text.slice(2), data.values, pendingSet, filledKeys) })
      continue
    }

    if (text.startsWith('- ')) {
      entries.push({ kind: 'list', marker: '•', depth, runs: parseInline(text.slice(2), data.values, pendingSet, filledKeys) })
      continue
    }

    const listMatch = LIST_LABEL_RE.exec(text)
    if (listMatch) {
      entries.push({
        kind: 'list',
        marker: listMatch[1],
        depth,
        runs: parseInline(text.slice(listMatch[0].length), data.values, pendingSet, filledKeys),
      })
      continue
    }

    entries.push({ kind: 'paragraph', depth, runs: parseInline(text, data.values, pendingSet, filledKeys) })
  }

  // Phân trang thành các tờ A4 cân đối, giữ tiêu đề đi cùng ít nhất một khối nội dung.
  const PAGE_CAPACITY = 860
  const FIRST_PAGE_DEMO_RESERVE = 90
  const sheets: ContractSheet[] = []
  let current: ContractBlock[] = []
  let used = FIRST_PAGE_DEMO_RESERVE

  const flush = () => {
    if (current.length === 0) return
    sheets.push({ pageNumber: sheets.length + 1, blocks: current })
    current = []
    used = 0
  }

  for (const entry of entries) {
    if (entry.kind === 'page-break') {
      flush()
      continue
    }
    const h = estimateHeight(entry)
    const orphanHeading = entry.kind === 'heading' && entry.level >= 2 && used + h + 95 > PAGE_CAPACITY
    if (current.length > 0 && (used + h > PAGE_CAPACITY || orphanHeading)) {
      flush()
    }
    current.push(entry)
    used += h
  }
  flush()

  if (sheets.length === 0) {
    sheets.push({ pageNumber: 1, blocks: [] })
  }

  const pageById = new Map<string, number>()
  for (const sheet of sheets) {
    for (const block of sheet.blocks) {
      if ((block.kind === 'heading' || block.kind === 'signatures') && block.id) {
        pageById.set(block.id, sheet.pageNumber)
      }
    }
  }

  const toc: ContractTocItem[] = tocDraft.map((item) => ({
    ...item,
    pageNumber: pageById.get(item.id) ?? 1,
  }))

  return { sheets, toc, filledFieldCount: filledKeys.size }
}
