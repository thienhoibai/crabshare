import { useEffect, useRef, useState, type KeyboardEvent } from 'react'
import { ChevronRight } from 'lucide-react'
import { CartesianGrid, Line, LineChart, ReferenceArea, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts'
import type { AlertResponse, PagedResultOfProductionLogResponse, ProductionLogResponse } from '../../../shared/api/api.gen'
import { formatDate, formatDateTime, OpPanel, QueryView, useGet } from '../../../shared/ui/console'
import { BOX_STYLES, type BoxStyle } from './boxPalette'
import type { BoxLayoutItem } from './boxTypes'
import type { BoxVisualState } from './boxVisualState'

export function boxName(box: BoxLayoutItem) {
  return box.slotCode ? 'Hộp ' + box.slotCode : 'Chưa gán số hộp'
}

export function boxPlace(box: BoxLayoutItem) {
  return box.rackNo == null ? 'Chưa xếp vào kệ' : [
    box.rackName || 'Kệ ' + (box.rowCode ?? '') + box.rackNo,
    'Tầng ' + box.tierNo, 'Cột ' + box.columnNo,
  ].join(' · ')
}

export function moveFocus(event: KeyboardEvent<HTMLElement>) {
  const direction = { ArrowDown: 1, ArrowRight: 1, ArrowUp: -1, ArrowLeft: -1 }[event.key]
  if (!direction) return
  const buttons = [...event.currentTarget.querySelectorAll<HTMLButtonElement>('button[data-navigate]')]
  const current = buttons.indexOf(event.target as HTMLButtonElement)
  if (current < 0) return
  event.preventDefault()
  buttons[(current + direction + buttons.length) % buttons.length]?.focus()
}

export function OperationsGrid({ items, selected, select, styles, dimmed }: {
  items: BoxLayoutItem[]; selected: number | null; select: (id: number) => void
  styles: Map<number, BoxStyle>; dimmed: Set<number>
}) {
  const selectedCell = useRef<HTMLButtonElement>(null)
  useEffect(() => {
    selectedCell.current?.scrollIntoView({ block: 'nearest', inline: 'nearest' })
  }, [selected])
  const racks = new Map<string, BoxLayoutItem[]>()
  for (const box of items) {
    const key = box.rackNo == null ? '' : JSON.stringify([box.rowCode, box.rackNo])
    const rack = racks.get(key)
    if (rack) rack.push(box)
    else racks.set(key, [box])
  }
  for (const rack of racks.values()) rack.sort((a, b) => (b.tierNo ?? 0) - (a.tierNo ?? 0) || (a.columnNo ?? 0) - (b.columnNo ?? 0))
  return <div className="box-grid" onKeyDown={moveFocus}>
    {[...racks].map(([key, boxes]) => {
      const columns = Math.max(1, ...boxes.map((box) => box.columnNo ?? 1))
      const tiers = Math.max(1, ...boxes.map((box) => box.tierNo ?? 1))
      return <section className="box-grid-rack" key={key}>
        <h3>{key ? boxes[0].rackName || 'Kệ ' + (boxes[0].rowCode ?? '') + boxes[0].rackNo : 'Hộp chưa xếp kệ'}</h3>
        <div className="box-grid-scroll">
          <div className="box-grid-cells" style={{ gridTemplateColumns: (key ? '34px ' : '') + 'repeat(' + (key ? columns : Math.min(boxes.length, 6)) + ', minmax(48px, 1fr))' }}>
            {key && Array.from({ length: tiers }, (_, row) =>
              <small className="box-grid-tier" key={row} style={{ gridRow: row + 1, gridColumn: 1 }}>T{tiers - row}</small>)}
            {boxes.map((box) => {
              const style = styles.get(box.slotId) ?? BOX_STYLES.empty
              return <button type="button" data-navigate key={box.slotId} ref={selected === box.slotId ? selectedCell : undefined}
                className={'box-grid-cell' + (!box.slotCode ? ' is-unnumbered' : '') + (box.status === 'Maintenance' ? ' is-maintenance' : '') + (dimmed.has(box.slotId) ? ' is-dim' : '')}
                aria-label={boxName(box) + ' · ' + boxPlace(box) + ' · ' + style.label}
                aria-pressed={selected === box.slotId}
                title={boxName(box) + ' · ' + style.label}
                style={{ backgroundColor: style.bg, color: style.ink, borderColor: style.color,
                  gridRow: key && box.tierNo ? tiers + 1 - box.tierNo : undefined, gridColumn: key && box.columnNo ? box.columnNo + 1 : undefined }}
                onClick={() => select(box.slotId)}>
                <span aria-hidden="true">{style.symbol}</span><b>{box.slotCode ?? '—'}</b>
              </button>
            })}
          </div>
        </div>
      </section>
    })}
  </div>
}

type QueueItem = { box: BoxLayoutItem; visual: BoxVisualState }

export function BoxQueue({ rows, selected, select }: {
  rows: QueueItem[]; selected: number | null; select: (id: number) => void
}) {
  const [expanded, setExpanded] = useState(false)
  return <section className="box-queue" aria-label="Cần xử lý" onKeyDown={moveFocus}>
    <h2>Cần xử lý <small>{rows.length}</small></h2>
    {rows.length === 0 ? <p>Không có việc nào cần xử lý trong phạm vi đang xem.</p> :
      <ul>{rows.slice(0, expanded ? undefined : 8).map(({ box, visual }) => {
        const reason = visual.reasons[0]
        const style = BOX_STYLES[visual.status]
        return <li key={box.slotId} aria-current={selected === box.slotId ? 'true' : undefined}>
          <button type="button" data-navigate onClick={() => select(box.slotId)}>
            <span className="box-reason-icon" style={{ background: style.bg, color: style.ink }} aria-hidden="true">{style.symbol}</span>
            <span><b>{boxName(box)}</b><small>{boxPlace(box)}</small><span>{reason.label}</span>
              {reason.at && <small>{formatDateTime(reason.at)}</small>}</span>
            <ChevronRight size={16} aria-hidden="true" />
          </button>
        </li>
      })}</ul>}
    {rows.length > 8 && <button type="button" className="op-link" onClick={() => setExpanded(!expanded)}>{expanded ? 'Thu gọn' : 'Xem tất cả'}</button>}
  </section>
}

export const WATER_FIELDS = [
  { key: 'waterTempC', min: 'waterTempMinC', max: 'waterTempMaxC', label: 'Nhiệt độ (°C)' },
  { key: 'salinityPpt', min: 'salinityMinPpt', max: 'salinityMaxPpt', label: 'Độ mặn (‰)' },
  { key: 'ph', min: 'phMin', max: 'phMax', label: 'pH' },
] as const
const CHART_FIELDS = [...WATER_FIELDS, { key: 'feedKg', min: null, max: null, label: 'Thức ăn (kg)' }] as const

export function BoxBatchTabs({ batch, alerts }: { batch: string; alerts: AlertResponse[] }) {
  const [tab, setTab] = useState('alerts')
  const scopedAlerts = alerts.filter((alert) => !batch || alert.batchCode === batch)
  const logs = useGet<PagedResultOfProductionLogResponse>(
    '/api/batches/' + encodeURIComponent(batch) + '/production-logs',
    { pageSize: 30 }, { enabled: !!batch && tab !== 'alerts' },
  )
  return <OpPanel>
    <div className="box-controls" role="group" aria-label="Thông tin theo lô">
      {[['alerts', 'Cảnh báo'], ['water', 'Nước theo lô'], ['logs', 'Nhật ký']].map(([key, title]) =>
        <button key={key} type="button" aria-pressed={tab === key} onClick={() => setTab(key)}>{title}</button>)}
    </div>
    {tab === 'alerts' ? <>
      {scopedAlerts.length ? <ul>{scopedAlerts.map((alert) =>
        <li key={alert.id}>{alert.message} · {formatDateTime(alert.raisedAt)}</li>)}</ul> : <p>Không có cảnh báo đang mở.</p>}
      <a className="op-link" href="/operator/alerts">Mở danh sách cảnh báo</a>
    </> : !batch ? <p>Chọn lô hoặc chọn một hộp đang nuôi để xem dữ liệu.</p> :
      <QueryView query={logs}>{(result) => {
        const rows = [...(result.items ?? [])].sort((a, b) => a.logDate.localeCompare(b.logDate))
        if (!rows.length) return <p>Lô này chưa có nhật ký.</p>
        return tab === 'logs' ? <ul>{[...rows].reverse().map((log) =>
          <li key={log.id}>{formatDate(log.logDate)} · {log.note || 'Đã ghi nhật ký'}{log.feedKg != null && ' · ' + log.feedKg + ' kg thức ăn'}</li>)}</ul> :
          <div className="box-charts">{CHART_FIELDS.map((field) => <WaterChart key={field.key} field={field} rows={rows} />)}</div>
      }}</QueryView>}
  </OpPanel>
}

function WaterChart({ field, rows }: { field: (typeof CHART_FIELDS)[number]; rows: ProductionLogResponse[] }) {
  const readings = rows.map((row) => ({
    date: row.logDate,
    value: row[field.key],
    min: field.min ? row.thresholdsApplied?.[field.min] : undefined,
    max: field.max ? row.thresholdsApplied?.[field.max] : undefined,
  }))
  if (!readings.some((row) => row.value != null)) return <section><h3>{field.label}</h3><p>Chưa có số đo.</p></section>
  const limits = [...new Set(readings.flatMap((row) => [row.min, row.max]).filter((value) => value !== undefined))]
  const domain = [...limits, ...readings.flatMap((row) => row.value == null ? [] : [row.value])]
  return <section aria-label={field.label}><h3>{field.label}</h3>
    <ResponsiveContainer width="100%" height={200}>
      <LineChart data={readings} margin={{ top: 8, right: 16, bottom: 8, left: 0 }}>
        <CartesianGrid vertical={false} stroke="var(--line)" />
        <XAxis dataKey="date" tickFormatter={formatDate} minTickGap={28} tick={{ fontSize: 12 }} />
        <YAxis width={44} tick={{ fontSize: 12 }} domain={[Math.min(...domain), Math.max(...domain)]} />
        <Tooltip labelFormatter={(value) => formatDate(String(value))} />
        {readings.map((row, index) => row.min === undefined || row.max === undefined ? null :
          <ReferenceArea key={row.date} x1={row.date} x2={readings[index + 1]?.date ?? row.date}
            y1={row.min} y2={row.max} fill={BOX_STYLES.growing.color} fillOpacity={0.13} />)}
        <Line type="linear" dataKey="value" name={field.label} stroke={BOX_STYLES.harvested.color} strokeWidth={2} isAnimationActive={false} />
      </LineChart>
    </ResponsiveContainer>
  </section>
}
