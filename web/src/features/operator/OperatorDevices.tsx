import { useMemo, useState } from 'react'
import { useSearchParams } from 'react-router'
import { ArrowLeft, Camera, Cpu } from '../../shared/ui/icons'
import type {
  BatchResponse, DeviceResponse, PagedResultOfBatchResponse, SessionMeasurementsResponse, SessionResponse,
} from '../../shared/api/api.gen'
import type { BoxLayoutResponse } from './boxes/boxTypes'
import {
  Field, OpBtn, OpEmpty, OpHeading, OpMore, OpNote, OpPanel, QueryView, Select, StatusBadge,
  formatDateTime, label, useGet, useSend,
} from '../../shared/ui/console'
import PairRailCameraDialog, { summarizeRacksForPairing } from './devices/PairRailCameraDialog'
import { StationWorkPicker, type StationWork } from './devices/StationWorkPicker'
import DeviceList from './DeviceList'
import { SessionView } from './sales/SessionPanel'
import { GradeAiOpenSessionForm } from './devices/GradeAiOpenSessionForm'
import { BatchWeighingHistory, type WeighingHistoryPage } from './devices/BatchWeighingHistory'
import { StationRuntime, type RuntimeResponse } from './devices/StationRuntime'
import { StationStart } from './devices/StationStart'
import { StationRoeReview } from './devices/StationRoeReview'
import { StationWifi } from './devices/StationWifi'
import { StationNetwork } from './devices/StationNetwork'
import { StationGrading } from './devices/StationGrading'
import { StationCompletion } from './devices/StationCompletion'
import { StationRemeasure } from './devices/StationRemeasure'
import './devices/devices.css'
import { LotName, lotLabel } from '../../shared/lots/lots'
import { shortCode } from '../../shared/lib/shortCode'

/** Người nuôi chỉ tự cân lô thử trạm; lô bán do nhân viên kiểm phẩm cân ở cổng của họ. */
const isTestBatch = (b: BatchResponse) => b.status === 'GradingTest'

function StationDiagnostics() {
  return (
    <>
      <OpMore label="Kiểm tra ảnh soi gạch">
        <StationRoeReview />
      </OpMore>
      <OpMore label="Mở công cụ kiểm thử tại trạm">
        <div className="device-test-links">
          <a className="rd-btn rd-btn--ghost" href="http://192.168.137.2:8088/" target="_blank" rel="noopener noreferrer">
            Trạm thử GradeAI
          </a>
          <a className="rd-btn rd-btn--ghost" href="http://192.168.137.2:8088/diagnostics" target="_blank" rel="noopener noreferrer">
            Thử từng linh kiện
          </a>
          <a className="rd-btn rd-btn--ghost" href="http://192.168.137.2:8088/camera" target="_blank" rel="noopener noreferrer">
            Camera tại trạm
          </a>
        </div>
        <p className="rd-muted">
          Máy tính cần nối mạng LAN của Pi. Các lượt cân cục bộ chưa gửi lên hệ thống được xem trong Lịch sử của trang Pi.
        </p>
      </OpMore>
    </>
  )
}

function DeviceWorkspace({ devices }: { devices: DeviceResponse[] }) {
  const otherDevices = devices.filter((d) => d.deviceType !== 'Station')
  const [params, setParams] = useSearchParams()
  const historyCode = (params.get('batch') ?? '').trim().toUpperCase()
  const [stationChoice, setStationChoice] = useState('')
  const [sessionNo, setSessionNo] = useState('')
  const [remeasure, setRemeasure] = useState<SessionResponse | null>(null)
  const [cameraOn, setCameraOn] = useState(false)
  const [cameraError, setCameraError] = useState(false)
  const [cameraTick, setCameraTick] = useState(0)
  const [runtimeReport, setRuntimeReport] = useState<RuntimeResponse | undefined>(undefined)

  const batches = useGet<PagedResultOfBatchResponse>('/api/operators/me/batches', { page: 1, pageSize: 100 })
  const allBatches = batches.data?.items ?? []
  const createTest = useSend<BatchResponse, Record<string, never>>('post', '/api/operators/me/grading-test-batch',
    { onSuccess: () => { void batches.refetch() } })
  const testBatch = createTest.data ?? allBatches.find(b => b.status === 'GradingTest')
  const weighableBatches = allBatches.filter(isTestBatch)

  const stations = devices.filter((d) => d.deviceType === 'Station' && d.status !== 'Removed')
  const station = stations.find((d) => d.deviceCode === stationChoice) ?? stations[0]

  const workUrl = station ? `/api/operators/me/devices/${encodeURIComponent(station.deviceCode)}/work` : null
  const work = useGet<StationWork>(workUrl, undefined, { refetchInterval: 2000 })
  const grading = work.data?.mode === 'Grading'
  const activeBatchCode = (grading ? work.data?.reference : historyCode) ?? ''
  const localTools = station && !station.borrowed && (!station.usesSharedSessions || (!!work.data?.id && !work.data.busy))
  const picker = station && workUrl && <><QueryView query={work}>{(current) =>
    <StationWorkPicker key={station.deviceCode + (current.id ?? '')} station={station} url={workUrl}
      current={current} batches={weighableBatches} onChanged={() => { setSessionNo(''); setParams({}); void work.refetch() }} />
  }</QueryView></>
  const ownStation = station && !station.borrowed ? station : undefined
  const testBatchTool = <OpMore label="Lô thử nghiệm GradeAI">
    {testBatch ? <p>{testBatch.title}</p> :
      <OpBtn disabled={createTest.isPending} onClick={() => createTest.mutate({})}>Tạo lô thử nghiệm</OpBtn>}
    <p>Chọn Phân hạng cua, rồi chọn lô thử để kiểm tra trạm. Cua trong lô thử không đem bán.</p>
  </OpMore>
  const toolsPanel = (idle: boolean) => (
    <OpPanel title="Công cụ tại trạm" lead="Dùng tại trạm khi cần kiểm tra phần cứng hoặc xem dữ liệu đang lưu trên Pi." className="ga-tools">
      {testBatchTool}
      {idle && station && <OpMore label="Lịch sử cân theo lô"><Field label="Chọn lô để xem">
        <Select value="" onChange={e => setParams({ batch: e.target.value })}><option value="">Chọn lô</option>
          {allBatches.map(b => <option key={b.batchCode} value={b.batchCode}>{b.title}</option>)}
        </Select></Field></OpMore>}
      {idle && ownStation && <OpMore label={`Đổi Wi-Fi của thiết bị · Trạm ${ownStation.deviceCode}`}>
        <StationWifi code={ownStation.deviceCode} embedded />
      </OpMore>}
      {localTools && <StationDiagnostics />}
    </OpPanel>
  )
  const ownDevices = [...(ownStation ? [ownStation] : []), ...otherDevices]
  const devicesPanel = ownDevices.length > 0 && (
    <OpPanel title="Thiết bị của trại" lead={ownStation
      ? `Ngày hiệu chuẩn trạm ghi trên hệ thống: ${formatDateTime(ownStation.lastCalibratedAt) || 'chưa có'}.` : undefined}>
      <DeviceList devices={ownDevices} />
    </OpPanel>
  )

  const batch = useGet<BatchResponse>(
    activeBatchCode ? `/api/operators/me/batches/${encodeURIComponent(activeBatchCode)}` : null,
  )
  const recent = useGet<WeighingHistoryPage>(
    activeBatchCode ? `/api/batches/${encodeURIComponent(activeBatchCode)}/measurement-sessions` : null,
    { page: 1, pageSize: 100 },
    { refetchInterval: 4000 },
  )
  const openSessions = useGet<WeighingHistoryPage>(
    station && activeBatchCode ? `/api/batches/${encodeURIComponent(activeBatchCode)}/measurement-sessions` : null,
    { page: 1, pageSize: 1, status: 'Open', stationCode: station?.deviceCode },
    { refetchInterval: 3000 },
  )

  const activeOpen = openSessions.data?.items[0]
  const stationReady = station?.source === 'Simulated' || (runtimeReport?.fresh && runtimeReport.state?.hardwareOnline && runtimeReport.state.workId === work.data?.id)
  const readyBatch = grading && stationReady && !!(batch.data && isTestBatch(batch.data))
  const measured = new Set((recent.data?.items ?? []).filter((s) => s.weightG != null).map((s) => s.crabCode))

  const recentItems = recent.data?.items ?? []
  const pickedSession = recentItems.find((s) => s.sessionNo === sessionNo)
  const latestCaptured = recentItems.find((s) => s.hasWhiteImage || s.hasRedImage)
  const selectedSession: SessionResponse | undefined =
    pickedSession ??
    latestCaptured ??
    recentItems.find((s) => s.weightG != null) ??
    activeOpen

  const selectedMeasurements = useGet<SessionMeasurementsResponse>(
    selectedSession && (selectedSession.hasWhiteImage || selectedSession.hasRedImage || selectedSession.weightG != null)
      ? `/api/measurement-sessions/${encodeURIComponent(selectedSession.sessionNo)}/measurements`
      : null,
    undefined,
    { refetchInterval: 4000 },
  )

  if (!activeBatchCode || work.data?.mode === 'Intake') {
    return <>
      {stations.length > 1 && <Field label="Trạm cân"><Select value={station?.deviceCode ?? ''} onChange={e => setStationChoice(e.target.value)}>
        {stations.map(d => <option key={d.deviceCode}>{d.deviceCode}</option>)}
      </Select></Field>}
      {station && <StationRuntime key={station.deviceCode} code={station.deviceCode} connectionOnly />}
      {picker}
      {!station && <OpNote>Chưa đăng ký trạm cân.</OpNote>}
      {toolsPanel(true)}
      {devicesPanel}
    </>
  }

  const latestWeighed = recentItems.find(s => s.weightG != null)

  const stationControls = station && <>
    <div className="ga-start-top">
      <h2>{batch.data && !isTestBatch(batch.data) ? 'Theo dõi lượt đo' : 'Bắt đầu lượt đo'} · <LotName code={activeBatchCode} /></h2>
      {latestWeighed?.weightG != null && (
        <span className="ga-tag ga-tag--good">
          Gần nhất: {shortCode(latestWeighed.gradeAiTag) ?? shortCode(latestWeighed.crabCode)} ·{' '}
          {latestWeighed.weightG.toLocaleString('vi-VN', { maximumFractionDigits: 1 })} g
        </span>
      )}
    </div>

    <QueryView query={batch}>
      {(value) =>
        !readyBatch ? (
          <OpNote>
            {grading && !isTestBatch(value) ? 'Nhân viên kiểm phẩm đang cân lô này. Bạn xem được tiến trình và kết quả từng con.'
              : grading && !stationReady ? 'Chờ trạm xác nhận lô trước khi mở lượt phân hạng.' : `Xem lịch sử cân của ${lotLabel(value.title)}.`}
          </OpNote>
        ) : (
          <GradeAiOpenSessionForm
            key={`${station.deviceCode}-${value.batchCode}`}
            batch={value}
            stationCode={station.deviceCode}
            measured={measured}
            activeOpen={activeOpen}
            busy={!!(runtimeReport?.fresh && runtimeReport.state?.busy)}
            onOpened={() => {
              void openSessions.refetch()
              void recent.refetch()
            }}
            onInspect={setSessionNo}
          />
        )
      }
    </QueryView>

    {readyBatch && activeOpen?.gradeAiTag && station.source !== 'Simulated' && (
      <StationStart
        key={activeOpen.sessionNo}
        code={station.deviceCode}
        sessionNo={activeOpen.sessionNo}
        tag={activeOpen.gradeAiTag}
        runtime={runtimeReport}
      />
    )}
  </>

  return (
    <>
      {picker}
      {/* Thanh gộp Đang làm việc với lô + Chọn trạm cân gọn trên 1 hàng ngang */}
      <div className="ga-active-batch-bar">
        <div className="ga-active-batch-info">
          <span>{grading ? 'Phân hạng cua · Lô' : 'Lịch sử cân · Lô'}</span>
          <b><LotName code={activeBatchCode} bare /></b>
          {batch.data && (
            <>
              <span>· {label('crabType', batch.data.crabType)}</span>
              <StatusBadge kind="batch" value={batch.data.status} />
            </>
          )}
          {station && (
            <span className="ga-bar-station">
              <span className="ga-bar-sep">|</span>
              <span>Trạm cân:</span>
              {stations.length > 1 ? (
                <Select
                  value={station.deviceCode}
                  onChange={(event) => { setStationChoice(event.target.value); setSessionNo(''); setParams({}) }}
                  aria-label="Chọn trạm cân"
                >
                  {stations.map((d) => (
                    <option key={d.deviceCode} value={d.deviceCode}>
                      {d.deviceCode} · {d.source === 'Simulated' ? 'Giả lập' : 'Thiết bị thật'}
                    </option>
                  ))}
                </Select>
              ) : (
                <b>
                  {station.deviceCode} · {station.source === 'Simulated' ? 'Giả lập' : 'Thiết bị thật'}
                </b>
              )}
            </span>
          )}
        </div>
        <div className="ga-bar-controls">
          {station && !station.borrowed && <StationNetwork key={station.deviceCode} code={station.deviceCode} />}
          {!grading && <OpBtn sm variant="ghost" onClick={() => setParams({})}><ArrowLeft size={15} /> Trở lại</OpBtn>}
        </div>
      </div>

      {station ? (
        <StationRuntime key={station.deviceCode} code={station.deviceCode} mode={work.data?.mode} onStateChange={setRuntimeReport}
          showConnection={false} controls={stationControls} />
      ) : (
        <OpPanel title="Trạm cân GradeAI">
          <OpEmpty title="Chưa đăng ký trạm cân" icon={<Cpu size={26} />}>
            Admin đăng ký Pi loại Trạm đo cho đơn vị để bắt đầu.
          </OpEmpty>
        </OpPanel>
      )}

      {localTools && <details className="ga-card ga-live-camera" onToggle={event => {
        if (!event.currentTarget.open) setCameraOn(false)
      }}>
        <summary>Camera trực tiếp</summary>
        <div className="ga-media-card">
          <div className="ga-card-head">
            <button
              type="button"
              className="ga-btn-grad"
              onClick={() => {
                setCameraError(false)
                setCameraTick((t) => t + 1)
                setCameraOn((v) => !v)
              }}
            >
              {cameraOn ? 'Tắt camera' : 'Bật camera'}
            </button>
          </div>
          <div className="ga-media-box ga-media-box--dark">
            {cameraOn && !cameraError ? (
              <img
                key={cameraTick}
                src={`http://192.168.137.2:8088/api/camera/stream?autostart=1&t=${cameraTick}`}
                alt="Hình camera trực tiếp góc xa từ trạm GradeAI"
                onError={() => setCameraError(true)}
              />
            ) : (
              <div className="ga-media-placeholder ga-media-placeholder--dark">
                <Camera size={34} aria-hidden="true" />
                {cameraError
                  ? 'Không tải được luồng camera từ 192.168.137.2:8088. Kiểm tra LAN hoặc bấm bật lại.'
                  : 'Bật camera để xem trực tiếp góc xa toàn khay từ trạm.'}
              </div>
            )}
          </div>
          <div className="ga-media-foot">
            <span className={cameraOn && !cameraError ? 'is-live' : ''}>
              {cameraOn && !cameraError ? <><i className="ga-dot" aria-hidden="true" /> Trực tiếp qua LAN</> : 'Đang tắt'}
            </span>
            <span>Góc xa 4:3 (1640×1232 → 640×480)</span>
          </div>
        </div>
      </details>}

      <StationCompletion crabType={batch.data?.crabType}
        key={`${activeBatchCode}:${station?.deviceCode ?? ''}`}
        sessions={recent.data?.items}
        stationCode={station?.deviceCode}
        onDetails={setSessionNo}
      />
      <StationGrading crabType={batch.data?.crabType}
        session={selectedSession}
        activeOpen={activeOpen}
        data={selectedMeasurements.data}
        error={selectedMeasurements.isError}
        onRetry={() => { void selectedMeasurements.refetch() }}
        onDetails={() => {
          if (selectedSession) setSessionNo(selectedSession.sessionNo)
        }}
      />

      {sessionNo && batch.data && (
        <SessionView
          key={sessionNo}
          sessionNo={sessionNo}
          readOnly={!isTestBatch(batch.data)}
          roe={batch.data.crabType.includes('Roe')}
          onClose={() => setSessionNo('')}
        />
      )}

      <div id="batch-weighing-history">
        <BatchWeighingHistory key={activeBatchCode} code={activeBatchCode} onSelect={setSessionNo}
          onRemeasure={station && readyBatch ? setRemeasure : undefined}
          remeasureDisabled={!!activeOpen || !!runtimeReport?.state?.busy} />
      </div>
      {remeasure && remeasure.batchCode === activeBatchCode && station && <StationRemeasure key={remeasure.sessionNo}
        session={remeasure} stationCode={station.deviceCode} disabled={!readyBatch || !!activeOpen || !!runtimeReport?.state?.busy}
        onClose={() => setRemeasure(null)} onOpened={setSessionNo} />}

      {toolsPanel(false)}
      {devicesPanel}
    </>
  )
}

export default function OperatorDevices() {
  const [showPairCamera, setShowPairCamera] = useState(false)
  const devices = useGet<DeviceResponse[]>('/api/operators/me/devices', undefined, { refetchInterval: 10_000 })
  const boxLayout = useGet<BoxLayoutResponse>('/api/boxes/layout', undefined, { retry: false })
  const racks = useMemo(
    () => summarizeRacksForPairing(boxLayout.data?.items ?? [], devices.data ?? []),
    [boxLayout.data?.items, devices.data],
  )

  return (
    <>
      <OpHeading
        eyebrow="Trạm đo GradeAI"
        title="Trạm cân & chụp ảnh GradeAI"
        description="Chọn công việc tại trạm trước khi đặt cua lên cân."
        action={racks.length > 0 ? (
          <OpBtn type="button" variant="ghost" sm onClick={() => setShowPairCamera(true)}>
            <Camera size={15} /> Gắn camera chạy dàn
          </OpBtn>
        ) : undefined}
      />
      <QueryView query={devices}>{(rows) => <DeviceWorkspace devices={rows} />}</QueryView>
      {showPairCamera && (
        <PairRailCameraDialog
          racks={racks}
          onClose={() => setShowPairCamera(false)}
        />
      )}
    </>
  )
}
