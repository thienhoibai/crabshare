import { useState } from 'react'
import { Scale } from '../../../shared/ui/icons'
import type { BatchResponse, DeviceResponse } from '../../../shared/api/api.gen'
import { label, OpBtn, OpPanel, QueryView, useGet, useSend } from '../../../shared/ui/console'
import type { RuntimeResponse } from './StationRuntime'
import { LotName } from '../../../shared/lots/lots'
import { shortCode } from '../../../shared/lib/shortCode'

type Mode = 'Intake' | 'Grading'
export type StationWork = { id: string | null; mode: Mode | null; reference: string | null; busy?: boolean }
const names = { Intake: 'Cân nhập cua', Grading: 'Phân hạng cua' }

export function StationWorkPicker({ station, url, current, batches, onChanged }: {
  station: DeviceResponse; url: string; current: StationWork; batches: BatchResponse[]; onChanged: () => void
}) {
  const [mode, setMode] = useState<Mode | null>(null)
  const receipts = useGet<{ receiptNo: string; batchCode: string }[]>(!current.id && mode === 'Intake' && station.source === 'Real' ? url + '/receipts' : null, { includeBatch: true })
  const runtime = useGet<RuntimeResponse>(current.id ? url.replace(/work$/, 'station-state') : null, undefined, { refetchInterval: 1500 })
  const change = useSend<StationWork, { expectedId: string | null; mode: Mode | null; reference: string | null }>('put', url, { onSuccess: onChanged })
  const modeButtons = <div className="ga-work-modes" role="group" aria-label="Chọn chế độ cân">
      {(['Intake', 'Grading'] as const).map(value =>
        <button type="button" key={value} aria-pressed={(current.mode ?? mode) === value}
          className={(current.mode ?? mode) === value ? 'ga-btn-grad' : 'rd-btn rd-btn--ghost'}
          disabled={!!current.mode || change.isPending || (value === 'Intake' && station.source !== 'Real')}
          onClick={() => setMode(value)}>{names[value]}</button>)}
    </div>
  if (current.busy) return <OpPanel title="Trạm đang bận">
    <p role="status">{station.deviceCode} đang phục vụ hộ khác. Bạn có thể chọn lô khi lượt đó kết thúc.</p>
  </OpPanel>
  if (current.mode) {
    const state = runtime.data?.state
    const confirmed = station.source === 'Simulated' || runtime.data?.fresh && state?.hardwareOnline && state.workId === current.id
    return <OpPanel title={names[current.mode] + ' · ' + current.reference}>
      {modeButtons}
      <p aria-live="polite">{!confirmed ? 'Chờ trạm xác nhận lượt' : current.mode === 'Intake'
        ? state?.finalIntakeWeightG != null ? 'Đã chốt · ' + state.finalIntakeWeightG.toLocaleString('vi-VN') + ' g'
          : state?.doorClosed ? 'Mở cửa trạm để cân nhập cua'
          : state?.intakeReadyForNext ? 'Sẵn sàng cân con tiếp theo'
          : state?.intakeLoadPresent ? 'Đang cân… Giữ cua trên khay đến khi chốt số.'
          : 'Chờ cân · Để khay trống'
        : 'Trạm đã nhận lô phân hạng'}</p>
      <OpBtn variant="ghost" disabled={change.isPending || !!state?.busy || !!(confirmed && state?.intakeLoadPresent)}
        onClick={() => change.mutate({ expectedId: current.id, mode: null, reference: null })}>Kết thúc lượt</OpBtn>
    </OpPanel>
  }
  const start = (mode: Mode, reference: string) => change.mutate({ expectedId: null, mode, reference })
  return <article className="ga-card ga-batch-picker">
    <div className="ga-progress-head">
      <h2>Chọn chế độ cân</h2>
      <span className="ga-tag">{station.deviceCode}</span>
    </div>
    {modeButtons}
    {mode === 'Grading' && <><h3>Chọn lô thử nghiệm</h3>
    <p>Cân phân hạng lô bán do nhân viên kiểm phẩm làm tại trại. Ở đây bạn chỉ chạy lô thử để kiểm tra trạm.</p>
    <div className="ga-batch-grid">{batches.map(b =>
      <div key={b.batchCode} className="ga-batch-item">
        <div><div className="ga-batch-meta"><span className="ga-tag ga-tag--good">{label('batch', b.status)}</span>
          <small>{label('crabType', b.crabType)}</small></div>
          <h3>{b.title}</h3></div>
        <div className="ga-batch-meta"><small>Quy mô: <b>{b.plannedQuantity}</b> con</small>
          <button type="button" className="ga-btn-grad" disabled={change.isPending} onClick={() => start('Grading', b.batchCode)}>
            <Scale size={14} /> Chọn lô &amp; vào trạm cân →
          </button></div>
      </div>)}</div>
    {!batches.length && <p>Chưa có lô thử nghiệm. Tạo trong mục Công cụ tại trạm bên dưới.</p>}</>}
    {mode === 'Intake' && <><h3>Chọn phiếu nhập cua</h3>
      <QueryView query={receipts}>{items => items.length ? <div className="ga-batch-grid">{items.map(r =>
        <div key={r.receiptNo} className="ga-batch-item"><h3><LotName code={r.batchCode} /></h3><p>Phiếu nhập {shortCode(r.receiptNo)}</p>
          <OpBtn disabled={change.isPending} onClick={() => start('Intake', r.receiptNo)}>Cân nhập theo phiếu</OpBtn></div>)}</div>
        : <p>Chưa có phiếu nhập đang kiểm tại trạm này.</p>}</QueryView></>}
  </article>
}
