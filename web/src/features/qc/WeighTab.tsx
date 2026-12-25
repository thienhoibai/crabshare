/* Tab "Cân cua" trong trang phân hạng một Lô: nhân viên kiểm phẩm được phân điểm danh tại trại, rồi cân từng con
   bằng trạm của trại hoặc cân tay. Trạm đi qua /api/qc/batches/{lô}/devices vì trạm thuộc hộ nuôi;
   máy chủ chỉ cho người được phân của đúng Lô và đã điểm danh. Hai cách cân tách hẳn: cân bằng trạm xong thì duyệt ở tab
   "Chờ duyệt"; cân tay thì duyệt ngay trên thẻ của con vừa cân (ManualGradingFlow), không kèm trạm hay lịch sử. */
import { useEffect, useState, type ReactNode } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { MapPin, Scale } from '../../shared/ui/icons'
import type { BatchGradingSummary, DeviceResponse, GradingCheckInResult, HarvestVisitView, QcTaskResponse, SessionResponse } from '../../shared/api/api.gen'
import {
  Field, OpBtn, OpEmpty, OpLoading, OpNote, OpPanel, OpTabs, QueryView, Select, errorMessage, useGet, useSend,
} from '../../shared/ui/console'
import { BatchWeighingHistory, type WeighingHistoryPage } from '../operator/devices/BatchWeighingHistory'
import { GradeAiOpenSessionForm } from '../operator/devices/GradeAiOpenSessionForm'
import { StationCompletion } from '../operator/devices/StationCompletion'
import { StationRemeasure } from '../operator/devices/StationRemeasure'
import { StationRuntime, type RuntimeResponse } from '../operator/devices/StationRuntime'
import { StationStart } from '../operator/devices/StationStart'
import type { StationWork } from '../operator/devices/StationWorkPicker'
import { SessionView } from '../operator/sales/SessionPanel'
import '../operator/devices/devices.css'
import { ManualGradingFlow, type ManualContext } from './ManualGradingFlow'
import { waitingStock } from './manualGrading'
import { QcLocationCard } from './parts'
import { LotName } from '../../shared/lots/lots'

type WeighBatch = { batchCode: string; hasHolding: boolean; status: string }

/** Nút điểm danh của lô không lưu nuôi (không có lịch thu hoạch); chưa điểm danh thì máy chủ từ chối mọi thao tác cân. */
function CheckIn({ batchCode, task }: { batchCode: string; task: QcTaskResponse }) {
  const queryClient = useQueryClient()
  const checkIn = useSend<GradingCheckInResult, void>('post', `/api/qc/batches/${encodeURIComponent(batchCode)}/grading/check-in`, {
    success: 'Đã điểm danh tại trại.',
    quietError: true,
    onSuccess: () => { void queryClient.invalidateQueries({ queryKey: ['/api/qc/tasks'] }) },
  })
  return (
    <OpPanel title="Điểm danh tại trại" subtitle="Tới nơi rồi mới bấm. Sau khi điểm danh bạn mới cân được cua của lô này." accent>
      <QcLocationCard location={task.location} kind="GradingSession" heading={false} />
      {checkIn.isError && <OpNote tone="danger">{errorMessage(checkIn.error)}</OpNote>}
      <OpBtn full disabled={checkIn.isPending} onClick={() => checkIn.mutate()}>
        <MapPin size={17} /> {checkIn.isPending ? 'Đang ghi…' : 'Tôi đã có mặt tại trại'}
      </OpBtn>
    </OpPanel>
  )
}

/** Cân bằng trạm: giữ trạm cho lô này, mở lượt từng con rồi bấm bắt đầu. */
function StationWeigh({ batch, station, devicesPath, measured, activeOpen, onChanged, onInspect, onRuntime, runtime }: {
  batch: WeighBatch
  station: DeviceResponse
  devicesPath: string
  measured: Set<string>
  activeOpen?: SessionResponse
  onChanged: () => void
  onInspect: (sessionNo: string) => void
  runtime?: RuntimeResponse
  onRuntime: (report: RuntimeResponse | undefined) => void
}) {
  const workUrl = `${devicesPath}/${encodeURIComponent(station.deviceCode)}/work`
  const work = useGet<StationWork>(workUrl, undefined, { refetchInterval: 2000 })
  const change = useSend<StationWork, { expectedId: string | null; mode: 'Grading' | null; reference: string | null }>('put', workUrl, {
    quietError: true,
    onSuccess: () => { void work.refetch(); onChanged() },
  })
  const error = change.isError && <OpNote tone="danger">{errorMessage(change.error)}</OpNote>

  return (
    <QueryView query={work}>
      {(current) => {
        if (current.busy) return <OpNote tone="warn">Trạm {station.deviceCode} đang phục vụ hộ khác. Chờ họ xong, hoặc chuyển sang cân tay.</OpNote>
        if (current.id && (current.mode !== 'Grading' || current.reference !== batch.batchCode)) return (
          <OpNote tone="warn">
            Trạm {station.deviceCode} đang {current.mode === 'Intake' ? 'cân nhập cua' : <>cân <LotName code={current.reference ?? ''} /></>}. Nhờ người nuôi bấm “Kết thúc lượt” trong mục Thiết bị, hoặc chuyển sang cân tay.
          </OpNote>
        )
        if (!current.id) return (
          <>
            {error}
            <OpBtn full disabled={change.isPending} onClick={() => change.mutate({ expectedId: null, mode: 'Grading', reference: batch.batchCode })}>
              <Scale size={17} /> Dùng trạm {station.deviceCode} để cân lô này
            </OpBtn>
          </>
        )
        const ready = station.source === 'Simulated'
          || !!(runtime?.fresh && runtime.state?.hardwareOnline && runtime.state.workId === current.id)
        return (
          <>
            <StationRuntime key={station.deviceCode} code={station.deviceCode} devicesPath={devicesPath} mode="Grading"
              onStateChange={onRuntime} showConnection={false} controls={
                <>
                  <div className="ga-start-top"><h2>Bắt đầu lượt đo · <LotName code={batch.batchCode} /></h2></div>
                  {ready
                    ? <GradeAiOpenSessionForm key={station.deviceCode} batch={batch} stationCode={station.deviceCode} measured={measured}
                        activeOpen={activeOpen} busy={!!(runtime?.fresh && runtime.state?.busy)} onOpened={onChanged} onInspect={onInspect} />
                    : <OpNote>Chờ trạm xác nhận lô trước khi mở lượt đo.</OpNote>}
                  {activeOpen?.gradeAiTag && station.source !== 'Simulated' && (
                    <StationStart key={activeOpen.sessionNo} code={station.deviceCode} devicesPath={devicesPath}
                      sessionNo={activeOpen.sessionNo} tag={activeOpen.gradeAiTag} runtime={runtime} />
                  )}
                </>
              } />
            {error}
            <div className="op-formfoot">
              <OpBtn sm variant="ghost" disabled={change.isPending || !!activeOpen || !!runtime?.state?.busy}
                onClick={() => change.mutate({ expectedId: current.id, mode: null, reference: null })}>Cân xong, trả trạm</OpBtn>
            </div>
          </>
        )
      }}
    </QueryView>
  )
}

export function WeighTab({ batch, task, visit, checking, manual, measured, onWeighed, onOpen }: {
  batch: WeighBatch
  task: QcTaskResponse
  /** Buổi thu hoạch của lô lưu nuôi; điểm danh và tạm dừng nằm ở thẻ Buổi thu hoạch. */
  visit?: HarvestVisitView
  /** Chưa biết lô có lịch thu hoạch hay không. */
  checking?: boolean
  /** Trạng thái và dữ liệu của luồng cân tay; trang giữ để đổi tab không mất con đang làm dở. */
  manual: ManualContext
  /** Mã các con đã có đề xuất phân hạng hiện hành. */
  measured: Set<string>
  onWeighed: () => void
  /** Đã vào tab này thì giữ nguyên, không nhảy sang Chờ duyệt khi con vừa cân có đề xuất. */
  onOpen: () => void
}) {
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(() => onOpen(), [])
  if (checking) return <OpPanel accent><OpLoading /></OpPanel>
  if (visit) {
    if (visit.canMeasure) return <Weighing batch={batch} manual={manual} measured={measured} onWeighed={onWeighed} />
    return (
      <OpNote tone="info">
        {!visit.arrivedToday ? 'Điểm danh ở thẻ Buổi thu hoạch phía trên rồi mới cân được.'
          : visit.paused ? 'Buổi kiểm đang tạm dừng.' : 'Chờ người nuôi bắt đầu thu hoạch.'}
      </OpNote>
    )
  }
  if (!task.arrivedAt) return <CheckIn batchCode={batch.batchCode} task={task} />
  return <Weighing batch={batch} manual={manual} measured={measured} onWeighed={onWeighed} />
}

/** Chọn cách cân. Đang dở một con cân tay thì luôn ở lại luồng tay, kể cả khi danh sách trạm chưa tải được. */
function Weighing({ batch, manual, measured, onWeighed }: {
  batch: WeighBatch
  manual: ManualContext
  measured: Set<string>
  onWeighed: () => void
}) {
  const devicesPath = `/api/qc/batches/${encodeURIComponent(batch.batchCode)}/devices`
  const devices = useGet<DeviceResponse[]>(devicesPath, undefined, { refetchInterval: 30_000 })
  const [way, setWay] = useState<'station' | 'manual' | null>(null)
  // Đã mở lượt tay thì giữ cách cân này, kể cả khi trại vừa được gắn trạm trong lúc QC đang nhập số.
  if (manual.lock && way !== 'manual') setWay('manual')
  const stations = devices.data ?? []
  const mode = way ?? (stations.length > 0 ? 'station' : 'manual')
  const switcher = stations.length > 0 ? (
    <OpTabs
      items={[{ key: 'station', label: 'Cân bằng trạm' }, { key: 'manual', label: 'Cân tay' }]}
      value={mode} onChange={setWay} label="Cách cân"
    />
  ) : devices.data ? <OpNote>Trại chưa có trạm cân, dùng cân và thước kẹp.</OpNote> : null

  if (mode === 'manual' && way === null && !devices.data) return <QueryView query={devices}>{() => null}</QueryView>
  if (mode === 'manual' || (devices.data && stations.length === 0)) return (
    <ManualGradingFlow {...manual} batchCode={batch.batchCode} stock={waitingStock(batch.status, batch.hasHolding)} switcher={switcher} />
  )
  return (
    <StationWeighing batch={batch} stations={stations} devicesPath={devicesPath} summary={manual.summary} measured={measured}
      underCheck={manual.underCheck} switcher={switcher} onWeighed={onWeighed} />
  )
}

/** Cân bằng trạm: điều khiển trạm, kết quả vừa gửi, lịch sử lượt cân và cân lại. */
function StationWeighing({ batch, stations, devicesPath, summary, measured, underCheck, switcher, onWeighed }: {
  batch: WeighBatch
  stations: DeviceResponse[]
  devicesPath: string
  summary: BatchGradingSummary
  measured: Set<string>
  underCheck?: ReadonlySet<string>
  switcher: ReactNode
  onWeighed: () => void
}) {
  const sessionsPath = `/api/batches/${encodeURIComponent(batch.batchCode)}/measurement-sessions`
  const [stationCode, setStationCode] = useState('')
  const [sessionNo, setSessionNo] = useState('')
  const [remeasure, setRemeasure] = useState<SessionResponse | null>(null)
  const [runtime, setRuntime] = useState<RuntimeResponse | undefined>(undefined)

  const station = stations.find((d) => d.deviceCode === stationCode) ?? stations[0]
  const recent = useGet<WeighingHistoryPage>(sessionsPath, { page: 1, pageSize: 100 }, { refetchInterval: 4000 })
  const open = useGet<WeighingHistoryPage>(sessionsPath,
    { page: 1, pageSize: 1, status: 'Open', stationCode: station.deviceCode }, { refetchInterval: 3000 })
  const activeOpen = open.data?.items[0]
  // Trạm vừa gửi số cân thì con đó đã đo, dù đề xuất hạng còn đang tính. Con đang chờ kết luận hộp trống hoặc cua chết không được mở lượt.
  const done = new Set([...measured, ...(recent.data?.items ?? []).filter((s) => s.weightG != null).map((s) => s.crabCode), ...underCheck ?? []])
  const refresh = () => { void recent.refetch(); void open.refetch(); onWeighed() }
  const busy = !!activeOpen || !!runtime?.state?.busy

  return (
    <>
      {summary.notMeasured === 0 && !activeOpen ? (
        <OpEmpty title="Đã cân hết cua của lô" icon={<Scale size={26} />}>Sang tab Chờ duyệt để duyệt hạng các con còn lại.</OpEmpty>
      ) : (
        <OpPanel title="Cân cua" lead={`Còn ${summary.notMeasured} con chưa cân`}>
          {switcher}
          {stations.length > 1 && (
            <Field label="Trạm cân">
              <Select value={station.deviceCode} disabled={busy} onChange={(e) => { setStationCode(e.target.value); setRuntime(undefined) }}>
                {stations.map((d) => <option key={d.deviceCode}>{d.deviceCode}</option>)}
              </Select>
            </Field>
          )}
          <StationWeigh key={station.deviceCode} batch={batch} station={station} devicesPath={devicesPath} measured={done} activeOpen={activeOpen}
            onChanged={refresh} onInspect={setSessionNo} runtime={runtime} onRuntime={setRuntime} />
        </OpPanel>
      )}

      {sessionNo && (
        <SessionView key={sessionNo} sessionNo={sessionNo} roe={summary.crabType.includes('Roe')} crabType={summary.crabType}
          onClose={() => { setSessionNo(''); refresh() }} />
      )}
      <StationCompletion key={station.deviceCode} crabType={summary.crabType} sessions={recent.data?.items}
        stationCode={station.deviceCode} onDetails={setSessionNo} />
      <BatchWeighingHistory code={batch.batchCode} onSelect={setSessionNo} onRemeasure={setRemeasure} remeasureDisabled={busy} />
      {remeasure && (
        <StationRemeasure session={remeasure} stationCode={station.deviceCode} disabled={busy}
          onClose={() => setRemeasure(null)} onOpened={(no) => { setSessionNo(no); refresh() }} />
      )}
    </>
  )
}
