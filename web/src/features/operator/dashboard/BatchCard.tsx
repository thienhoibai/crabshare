import { AlertTriangle, NotebookPen } from '../../../shared/ui/icons'
import type { BatchResponse, DeviceResponse, HoldingResponse, PagedResultOfProductionLogResponse } from '../../../shared/api/api.gen'
import { crabImg, formatDate, label, StatusBadge, useGet } from '../../../shared/ui/console'
import { dayMonth, num } from '../opA'
import { dayMs, dayStart, farmDay } from './dates'

function DayProgress({ elapsed, total }: { elapsed: number; total: number }) {
  const ratio = Math.min(1, Math.max(0, elapsed / total))
  return (
    <div
      className="farm-days"
      role="progressbar"
      aria-label={`Tiến độ ngày nuôi ${elapsed}/${total}`}
      aria-valuemin={0}
      aria-valuemax={total}
      aria-valuenow={Math.min(elapsed, total)}
    >
      <span>Ngày nuôi <b>{elapsed}/{total}</b></span>
      <span className="farm-days__track"><i className="farm-days__fill" style={{ width: `${ratio * 100}%` }} /></span>
    </div>
  )
}

export default function BatchCard({
  batch,
  today,
  devices,
  needsAttention,
  hasOfflineAlert,
  onRecordLog,
}: {
  batch: BatchResponse
  today: string
  devices?: DeviceResponse[]
  needsAttention: boolean
  hasOfflineAlert: boolean
  onRecordLog?: () => void
}) {
  const href = `/operator/batches/${encodeURIComponent(batch.batchCode)}`
  const hasStarted = batch.hasHolding && !['Draft', 'PendingApproval', 'NeedsRevision', 'Rejected', 'Funding', 'Funded', 'Sourcing'].includes(batch.status)
  const holding = useGet<HoldingResponse>(hasStarted ? `/api/batches/${encodeURIComponent(batch.batchCode)}/holding` : null, undefined, { retry: false })
  const logs = useGet<PagedResultOfProductionLogResponse>(
    batch.hasHolding && ['InProduction', 'Harvesting', 'Selling', 'Liquidating'].includes(batch.status) ? `/api/batches/${encodeURIComponent(batch.batchCode)}/production-logs` : null,
    { pageSize: 7 }, { retry: false },
  )
  const period = holding.data
  const scopedDevices = devices?.filter((device) => device.scopeType === 'Holding' && device.scope === period?.holdingCode && device.status !== 'Removed') ?? []
  const offlineDevices = scopedDevices.filter((device) => device.status === 'Offline')
  const isOffline = hasOfflineAlert || offlineDevices.length > 0
  const offlineCodes = offlineDevices.map((device) => device.deviceCode).join(', ')
  const deviceStatus = isOffline
    ? (offlineCodes ? `${offlineCodes} mất kết nối` : 'Thiết bị mất kết nối')
    : scopedDevices.length
      ? `${scopedDevices.filter((device) => device.status === 'Active').length}/${scopedDevices.length} thiết bị hoạt động`
      : null

  const recorded = new Set(logs.data?.items.map((log) => log.logDate))
  const latestManual = logs.data?.items.find((log) => log.source === 'Manual' && [log.salinityPpt, log.ph, log.waterTempC].some((value) => value !== null))
  const water = latestManual ? [
    latestManual.salinityPpt == null ? null : num(latestManual.salinityPpt, '‰'),
    latestManual.ph == null ? null : `pH ${num(latestManual.ph)}`,
    latestManual.waterTempC == null ? null : num(latestManual.waterTempC, ' °C'),
  ].filter(Boolean).join(' · ') : ''

  const start = period ? dayStart(farmDay(period.stockedAt)) : 0
  // Ngày đến hạn có thể dời khi được gia hạn, nên ưu tiên ngày dự kiến của đợt lưu nuôi hơn số ngày khai lúc tạo Lô.
  const total = period ? Math.round((dayStart(period.expectedEndDate) - start) / dayMs) : batch.holdingDays ?? 0
  const end = period?.actualEndAt ? farmDay(period.actualEndAt) : today
  const elapsed = period ? Math.max(1, Math.floor((dayStart(end) - start) / dayMs) + 1) : 0
  const remaining = total > 0 ? Math.max(0, total - elapsed) : null
  const overdue = batch.status === 'InProduction' && total > 0 && !period?.actualEndAt ? Math.max(0, elapsed - 1 - total) : 0

  const nearHarvest = batch.status === 'InProduction' && remaining !== null && remaining <= 3
  const metaText = [
    batch.batchCode,
    `Lô ${batch.batchMode}`,
    label('crabType', batch.crabType),
    num(batch.fundedQuantity ?? batch.plannedQuantity, ' con'),
  ].join(' · ')

  return (
    <article className={`farm-batch${needsAttention ? ' farm-batch--attention' : ''}`}>
      <div className="farm-batch__head">
        <div className="farm-batch__pills">
          <StatusBadge kind="batch" value={batch.status} />
        </div>
        <div className="farm-batch__ident">
          <h3><a href={href}>{batch.title}</a></h3>
          <p className="farm-batch__meta">{metaText}</p>
        </div>
      </div>

      {period ? (
        <div className="farm-batch__prog">
          {total > 0 ? (
            <DayProgress elapsed={elapsed} total={total} />
          ) : (
            <img className="farm-batch__thumb" src={crabImg(batch.crabType)} alt="" loading="lazy" />
          )}
          <div className="farm-batch__facts">
            <div>
              <span>{overdue > 0 ? 'Quá hạn' : 'Còn lại'}</span>
              <b className={overdue > 0 ? 'op-danger' : undefined}>
                {overdue > 0 ? `${overdue} ngày` : remaining === null ? '—' : remaining === 0 ? 'Đến hạn thu hoạch' : `${remaining} ngày`}
              </b>
            </div>
            <div>
              <span>Thu hoạch dự kiến</span>
              <b>{formatDate(period.expectedEndDate)}</b>
            </div>
            <div>
              <span>Hao hụt</span>
              <b>{num(period.dead, ' con')}</b>
            </div>
            <div>
              <span>{latestManual && water ? `Đo ghi tay ${dayMonth(latestManual.logDate)}` : 'Số đo ghi tay'}</span>
              <b>{water || 'Chưa có'}</b>
            </div>
          </div>
        </div>
      ) : (
        <div className="farm-batch__prog farm-batch__prog--compact">
          <img className="farm-batch__thumb" src={crabImg(batch.crabType)} alt="" loading="lazy" />
          <div className="farm-batch__status-note">
            {hasStarted && holding.isPending && <p className="farm-note">Đang tải tiến độ vụ nuôi…</p>}
            {hasStarted && holding.isError && <p className="farm-note">Chưa có dữ liệu tiến độ vụ nuôi.</p>}
            {!hasStarted && <p className="farm-note">Lô chưa bắt đầu lưu nuôi. Mở Lô để xem các bước chuẩn bị.</p>}
          </div>
        </div>
      )}

      {logs.isSuccess && period && (
        <ul className="farm-log-days" aria-label="Nhật ký 7 ngày gần nhất">
          {Array.from({ length: 7 }, (_, index) => {
            const day = farmDay(dayStart(today) - (6 - index) * dayMs)
            const status = recorded.has(day) ? 'Đã ghi' : dayStart(day) < start ? 'Trước vụ' : day === today ? 'Chờ ghi' : 'Thiếu'
            return (
              <li
                key={day}
                className={`farm-log-day${status === 'Thiếu' ? ' farm-log-day--missing' : ''}`}
                aria-current={day === today ? 'date' : undefined}
                title={`${formatDate(day)} — ${status}`}
              >
                <span>{day === today ? 'Hôm nay' : day.slice(8)}</span>
                <small>{status}</small>
              </li>
            )
          })}
        </ul>
      )}

      <div className={`farm-batch__foot${nearHarvest ? ' farm-batch__foot--stacked' : ''}`}>
        <div className="farm-batch__foot-status">
          {nearHarvest ? (
            <span className="farm-batch__dev farm-batch__dev--danger">
              Sắp thu hoạch · chuẩn bị đo GradeAI
            </span>
          ) : isOffline ? (
            <a className="farm-batch__dev farm-batch__dev--danger" href="/operator/alerts">
              <AlertTriangle size={15} aria-hidden="true" />
              {deviceStatus}
            </a>
          ) : deviceStatus ? (
            <span className="farm-batch__dev">{deviceStatus}</span>
          ) : null}
        </div>
        <div className="farm-actions">
          <a
            className="rd-btn rd-btn--sm rd-btn--ghost"
            href={nearHarvest ? `${href}/harvest` : batch.hasHolding ? '/operator/boxes' : href}
          >
            {nearHarvest ? 'Mở lượt đo' : batch.hasHolding ? 'Xem hộp' : 'Chi tiết lô'}
          </a>
          {batch.status === 'InProduction' && onRecordLog ? (
            <button className="rd-btn rd-btn--sm rd-btn--primary" type="button" onClick={onRecordLog}>
              <NotebookPen size={15} aria-hidden="true" /> Ghi nhật ký
            </button>
          ) : (
            <a className="rd-btn rd-btn--sm rd-btn--ghost" href={href}>Mở lô</a>
          )}
        </div>
      </div>
    </article>
  )
}
