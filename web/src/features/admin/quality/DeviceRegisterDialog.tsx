/* Đăng ký thiết bị (POST /api/admin/devices): mã, loại, hộ nuôi và phạm vi theo loại (hoặc cấp mã ghép nối mở cho Camera chạy dàn). */
import { useState } from 'react'
import type {
  AdminOperatorResponse, DeviceRegisteredResponse, PagedResultOfAdminBatchResponse, PagedResultOfPartySummaryResponse, PartyResponse,
  RegisterDeviceRequest,
} from '../../../shared/api/api.gen'
import { Field, Input, NumberInput, OpConfirm, OpMore, OpNote, RadioCards, Select, useGet, useSend } from '../../../shared/ui/console'

type DeviceType = 'Station' | 'RailCamera' | 'WaterSensor' | 'Camera'
type RailAssignMode = 'open' | 'direct'

const TYPES: { value: DeviceType; label: string; hint: string }[] = [
  { value: 'Station', label: 'Trạm đo', hint: 'Gắn với trạm kiểm phẩm' },
  { value: 'RailCamera', label: 'Camera chạy dàn', hint: 'Cấp mã mở hoặc gắn một dàn' },
  { value: 'WaterSensor', label: 'Cảm biến nước (giả lập)', hint: 'Gắn với một Lô · mô phỏng qua API' },
  { value: 'Camera', label: 'Camera hộp', hint: 'Gắn với một hộp' },
]

const RAIL_MODES: { value: RailAssignMode; label: string; hint: string }[] = [
  { value: 'open', label: 'Cấp mã ghép nối mở', hint: 'Giao máy cho hộ nuôi tự gắn vào dàn khớp số tầng × cột' },
  { value: 'direct', label: 'Gắn trực tiếp vào dàn', hint: 'Chỉ định sẵn hộ nuôi và mã dàn ngay lúc đăng ký' },
]

const CODE = /^[A-Za-z0-9_-]{3,40}$/
const RACK = /^R[0-9]{2}$/

export default function DeviceRegisterDialog({ operators, onClose, onRegistered }: {
  operators: AdminOperatorResponse[]
  onClose: () => void
  onRegistered: (result: DeviceRegisteredResponse) => void
}) {
  const [deviceCode, setDeviceCode] = useState('')
  const [deviceType, setDeviceType] = useState<DeviceType>('Station')
  const [railMode, setRailMode] = useState<RailAssignMode>('open')
  const [operatorId, setOperatorId] = useState('')
  const [slotCode, setSlotCode] = useState('')
  const [rackCode, setRackCode] = useState('')
  const [hardwareTiers, setHardwareTiers] = useState<number | null>(2)
  const [hardwareColumns, setHardwareColumns] = useState<number | null>(3)
  const [batchCode, setBatchCode] = useState('')
  const [partyId, setPartyId] = useState('')
  const [siteId, setSiteId] = useState('')
  const [source, setSource] = useState<'Real' | 'Simulated'>('Real')
  const [calibrationDays, setCalibrationDays] = useState<number | null>(null)
  const [cameraHeight, setCameraHeight] = useState<number | null>(null)

  const batches = useGet<PagedResultOfAdminBatchResponse>(deviceType === 'WaterSensor' ? '/api/admin/batches' : null, { PageSize: 100 })
  const parties = useGet<PagedResultOfPartySummaryResponse>(deviceType === 'Station' ? '/api/admin/parties' : null, { PageSize: 100 })
  const party = useGet<PartyResponse>(deviceType === 'Station' && partyId ? `/api/admin/parties/${partyId}` : null)
  const register = useSend<DeviceRegisteredResponse, RegisterDeviceRequest>('post', '/api/admin/devices', { quietError: true, onSuccess: onRegistered })

  const farmBatches = (batches.data?.items ?? []).filter((b) => String(b.batch.operatorId) === operatorId && b.batch.hasHolding)
  const sites = (party.data?.sites ?? []).filter((s) => (s.siteType === 'QcStation' || s.siteType === 'Farm') && s.status === 'Active')
  const rack = rackCode.trim().toUpperCase()
  const isOpenRail = deviceType === 'RailCamera' && railMode === 'open'

  const handleTypeChange = (next: DeviceType) => {
    setDeviceType(next)
    setSource(next === 'WaterSensor' ? 'Simulated' : 'Real')
  }

  const codeOk = CODE.test(deviceCode)
  const tiersOk = hardwareTiers !== null && Number.isInteger(hardwareTiers) && hardwareTiers >= 1 && hardwareTiers <= 20
  const colsOk = hardwareColumns !== null && Number.isInteger(hardwareColumns) && hardwareColumns >= 1 && hardwareColumns <= 50
  const operatorOk = isOpenRail ? true : !!operatorId
  const scopeOk = deviceType === 'Camera' ? slotCode.trim().length > 0
    : deviceType === 'RailCamera' ? (isOpenRail ? (tiersOk && colsOk) : RACK.test(rack))
      : deviceType === 'WaterSensor' ? !!batchCode
        : !!siteId
  const daysOk = calibrationDays === null || (calibrationDays >= 1 && calibrationDays <= 365)
  const heightOk = cameraHeight === null || (cameraHeight >= 50 && cameraHeight <= 2000)

  const submit = () => register.mutate({
    deviceCode,
    deviceType,
    operatorId: isOpenRail ? null : Number(operatorId),
    slotCode: deviceType === 'Camera' ? slotCode.trim() : null,
    rackCode: deviceType === 'RailCamera' && !isOpenRail ? rack : null,
    hardwareTiers: deviceType === 'RailCamera' && (isOpenRail || (tiersOk && colsOk)) ? hardwareTiers : null,
    hardwareColumns: deviceType === 'RailCamera' && (isOpenRail || (tiersOk && colsOk)) ? hardwareColumns : null,
    batchCode: deviceType === 'WaterSensor' ? batchCode : null,
    siteId: deviceType === 'Station' ? Number(siteId) : null,
    source,
    calibrationPeriodDays: calibrationDays,
    cameraHeightMm: deviceType === 'WaterSensor' ? null : cameraHeight,
  })

  return (
    <OpConfirm
      wide
      title="Đăng ký thiết bị"
      confirmLabel={isOpenRail ? 'Đăng ký và cấp mã ghép nối' : 'Đăng ký và nhận khoá'}
      pending={register.isPending}
      error={register.error}
      disabled={!codeOk || !operatorOk || !scopeOk || !daysOk || !heightOk}
      onClose={onClose}
      onConfirm={submit}
    >
      <Field name="deviceType" label="Loại thiết bị" required>
        <RadioCards value={deviceType} onChange={handleTypeChange} options={TYPES} />
      </Field>

      {deviceType === 'RailCamera' && (
        <Field label="Cách gắn camera chạy dàn" required>
          <RadioCards value={railMode} onChange={setRailMode} options={RAIL_MODES} />
        </Field>
      )}

      <div className="op-form__row">
        <Field name="deviceCode" label="Mã thiết bị" required hint="Chữ không dấu, số, gạch. Ví dụ RC-KH-R01." error={deviceCode && !codeOk ? 'Từ 3 đến 40 ký tự, không dấu, không khoảng trắng.' : undefined}>
          <Input className="op-mono" value={deviceCode} maxLength={40} onChange={(e) => setDeviceCode(e.target.value.trim())} />
        </Field>
        {!isOpenRail && (
          <Field name="operatorId" label="Hộ nuôi" required>
            <Select value={operatorId} onChange={(e) => { setOperatorId(e.target.value); setBatchCode('') }}>
              <option value="">Chọn hộ nuôi</option>
              {operators.map((o) => <option key={o.operatorId} value={o.operatorId}>{o.legalName}</option>)}
            </Select>
          </Field>
        )}
      </div>

      {deviceType === 'Camera' && (
        <Field name="slotCode" label="Mã hộp" required>
          <Input value={slotCode} maxLength={30} onChange={(e) => setSlotCode(e.target.value)} />
        </Field>
      )}

      {deviceType === 'RailCamera' && (
        <>
          {!isOpenRail && (
            <Field name="rackCode" label="Mã dàn" required hint="Dạng R01 là kệ số 1." error={rackCode && !RACK.test(rack) ? 'Mã dàn gồm chữ R và hai chữ số.' : undefined}>
              <Input className="op-mono" value={rackCode} maxLength={3} onChange={(e) => setRackCode(e.target.value)} />
            </Field>
          )}
          <div className="op-form__row">
            <Field name="hardwareTiers" label="Số tầng thực tế của dàn" required={isOpenRail} error={!tiersOk && hardwareTiers !== null ? 'Từ 1 đến 20 tầng.' : undefined}>
              <NumberInput value={hardwareTiers} onChange={setHardwareTiers} unit="tầng" />
            </Field>
            <Field name="hardwareColumns" label="Số cột mỗi tầng" required={isOpenRail} error={!colsOk && hardwareColumns !== null ? 'Từ 1 đến 50 cột.' : undefined}>
              <NumberInput value={hardwareColumns} onChange={setHardwareColumns} unit="cột" />
            </Field>
          </div>
          {tiersOk && colsOk && (
            <OpNote tone="info">
              Tổng quy cách bắt buộc: <b>{hardwareTiers} tầng × {hardwareColumns} cột = {(hardwareTiers ?? 0) * (hardwareColumns ?? 0)} hộp</b>.{' '}
              {isOpenRail
                ? 'Khi người nuôi nhập mã ghép nối, hệ thống sẽ kiểm tra dàn của hộ nuôi khớp tuyệt đối đúng kích thước và đủ hộp mới cho gắn.'
                : 'Nếu hộ nuôi đã dựng dàn, hệ thống sẽ kiểm tra dàn khớp đúng số tầng × số cột này.'}
            </OpNote>
          )}
        </>
      )}

      {deviceType === 'WaterSensor' && (
        <>
          <OpNote>Chưa có cảm biến nước thật nên nguồn dữ liệu mặc định là Giả lập.</OpNote>
          <Field name="batchCode" label="Lô đang lưu nuôi" required hint={!operatorId ? 'Chọn hộ nuôi trước.' : farmBatches.length === 0 ? 'Hộ nuôi này chưa có Lô lưu nuôi.' : undefined}>
            <Select value={batchCode} disabled={!operatorId || farmBatches.length === 0} onChange={(e) => setBatchCode(e.target.value)}>
              <option value="">Chọn Lô</option>
              {farmBatches.map((b) => <option key={b.batch.batchCode} value={b.batch.batchCode}>{b.batch.title}</option>)}
            </Select>
          </Field>
        </>
      )}

      {deviceType === 'Station' && (
        <div className="op-form__row">
          <Field label="Đối tác của chủ hộ nuôi" required>
            <Select value={partyId} onChange={(e) => { setPartyId(e.target.value); setSiteId('') }}>
              <option value="">Chọn đối tác</option>
              {(parties.data?.items ?? []).map((p) => <option key={p.partyId} value={p.partyId}>{p.legalName}</option>)}
            </Select>
          </Field>
          <Field name="siteId" label="Địa điểm đặt trạm" required hint={partyId && !party.isPending && sites.length === 0 ? 'Đối tác này chưa có trạm hay trại.' : undefined}>
            <Select value={siteId} disabled={!partyId || sites.length === 0} onChange={(e) => setSiteId(e.target.value)}>
              <option value="">Chọn địa điểm</option>
              {sites.map((s) => <option key={s.siteId} value={s.siteId}>{s.name}</option>)}
            </Select>
          </Field>
        </div>
      )}

      <OpMore label="Tuỳ chọn thêm">
        <div className="op-form__row">
          <Field name="source" label="Nguồn dữ liệu">
            <Select value={source} onChange={(e) => setSource(e.target.value as 'Real' | 'Simulated')}>
              <option value="Real">Thiết bị thật</option>
              <option value="Simulated">Giả lập</option>
            </Select>
          </Field>
          <Field name="calibrationPeriodDays" label="Chu kỳ hiệu chuẩn" error={daysOk ? undefined : 'Từ 1 đến 365 ngày.'}>
            <NumberInput value={calibrationDays} onChange={setCalibrationDays} unit="ngày" />
          </Field>
          {deviceType !== 'WaterSensor' && (
            <Field name="cameraHeightMm" label="Độ cao camera" error={heightOk ? undefined : 'Từ 50 đến 2.000 mm.'}>
              <NumberInput value={cameraHeight} onChange={setCameraHeight} unit="mm" />
            </Field>
          )}
        </div>
      </OpMore>
    </OpConfirm>
  )
}
