/* /admin/devices — Thiết bị IoT của các hộ nuôi (GET /api/admin/devices?q=&operatorId=&type=&status=&page=): đăng ký, đổi khoá, cấp mã ghép nối, gỡ khỏi dàn, gỡ thiết bị. */
import { useState } from 'react'
import { KeyRound, LockOpen, Plus, RefreshCw, Trash2 } from '../../../shared/ui/icons'
import type {
  DevicePage, DeviceRegisteredResponse, DeviceResponse, PagedResultOfAdminOperatorResponse, PairingCodeIssuedResponse,
  UnpairRailCameraRequest,
} from '../../../shared/api/api.gen'
import {
  Field, NumberInput, OpBadge, OpBtn, OpConfirm, OpFacts, OpHeading, OpKv, OpModal, OpNote, OpPanel, OpTable, Pager, QueryView, SearchBox, Select, StatusBadge,
  formatDateTime, label, options, useGet, useSend, useUrlFilters,
} from '../../../shared/ui/console'
import { useQueryClient } from '@tanstack/react-query'
import DeviceKeyDialog from './DeviceKeyDialog'
import DeviceRegisterDialog from './DeviceRegisterDialog'
import { Cell, extraLabel } from './shared'

type IssuedSecret = {
  deviceCode: string
  deviceKey?: string | null
  pairingCode?: string | null
  pairingCodeExpiresAt?: string | null
  rotated?: boolean
  title?: string
}

function RotateKeyDialog({ device, onClose, onIssued }: { device: DeviceResponse; onClose: () => void; onIssued: (key: IssuedSecret) => void }) {
  const rotate = useSend<{ deviceKey: string }, void>('post', `/api/admin/devices/${encodeURIComponent(device.deviceCode)}/rotate-key`, {
    quietError: true,
    onSuccess: (res) => onIssued({ deviceCode: device.deviceCode, deviceKey: res.deviceKey, rotated: true }),
  })
  return (
    <OpConfirm title={`Đổi khoá ${device.deviceCode}`} confirmLabel="Đổi khoá" pending={rotate.isPending} error={rotate.error} onClose={onClose} onConfirm={() => rotate.mutate()}>
      <OpNote tone="danger">Khoá cũ hết hiệu lực ngay. Thiết bị ngừng gửi được cho tới khi nạp khoá mới.</OpNote>
    </OpConfirm>
  )
}

function ReissuePairingDialog({ device, onClose, onIssued }: { device: DeviceResponse; onClose: () => void; onIssued: (res: IssuedSecret) => void }) {
  const reissue = useSend<PairingCodeIssuedResponse, void>('post', `/api/admin/devices/${encodeURIComponent(device.deviceCode)}/reissue-pairing-code`, {
    quietError: true,
    onSuccess: (res) => onIssued({
      deviceCode: res.device.deviceCode,
      pairingCode: res.pairingCode,
      pairingCodeExpiresAt: res.expiresAt,
      title: `Mã ghép nối mới của ${res.device.deviceCode}`,
    }),
  })
  return (
    <OpConfirm title={`Cấp lại mã ghép nối · ${device.deviceCode}`} confirmLabel="Cấp mã mới" pending={reissue.isPending} error={reissue.error} onClose={onClose} onConfirm={() => reissue.mutate()}>
      <OpNote tone="warn">Mã ghép nối cũ hết hiệu lực ngay. Dùng khi hộ nuôi mất mã hoặc mã quá hạn.</OpNote>
    </OpConfirm>
  )
}

function UnpairDialog({ device, onClose, onIssued }: { device: DeviceResponse; onClose: () => void; onIssued: (res: IssuedSecret) => void }) {
  const needsDims = !device.hardwareTiers || !device.hardwareColumns
  const [tiers, setTiers] = useState<number | null>(device.hardwareTiers ?? null)
  const [cols, setCols] = useState<number | null>(device.hardwareColumns ?? null)
  const unpair = useSend<PairingCodeIssuedResponse, UnpairRailCameraRequest>('post', `/api/admin/devices/${encodeURIComponent(device.deviceCode)}/unpair`, {
    quietError: true,
    onSuccess: (res) => onIssued({
      deviceCode: res.device.deviceCode,
      pairingCode: res.pairingCode,
      pairingCodeExpiresAt: res.expiresAt,
      title: `Đã gỡ ${res.device.deviceCode} khỏi dàn`,
    }),
  })

  const dimsOk = !needsDims || (tiers !== null && cols !== null && tiers >= 1 && tiers <= 20 && cols >= 1 && cols <= 50)

  return (
    <OpConfirm
      title={`Gỡ camera khỏi dàn · ${device.deviceCode}`}
      confirmLabel="Gỡ khỏi dàn và cấp mã mới"
      variant="danger"
      pending={unpair.isPending}
      disabled={!dimsOk}
      error={unpair.error}
      onClose={onClose}
      onConfirm={() => unpair.mutate({
        hardwareTiers: needsDims ? tiers : undefined,
        hardwareColumns: needsDims ? cols : undefined,
      })}
    >
      <OpNote tone="danger">
        Camera sẽ bị ngắt khỏi dàn <b>{device.scope}</b> và chuyển về trạng thái <b>Chờ gắn dàn</b> kèm mã ghép nối mới. Lịch quét tự động sẽ tắt.
      </OpNote>
      {needsDims && (
        <div className="op-form__row">
          <Field name="hardwareTiers" label="Số tầng thực tế của camera" required>
            <NumberInput value={tiers} onChange={setTiers} unit="tầng" />
          </Field>
          <Field name="hardwareColumns" label="Số cột mỗi tầng" required>
            <NumberInput value={cols} onChange={setCols} unit="cột" />
          </Field>
        </div>
      )}
    </OpConfirm>
  )
}

function RemoveDialog({ device, onClose }: { device: DeviceResponse; onClose: () => void }) {
  const queryClient = useQueryClient()
  const remove = useSend<DeviceResponse, void>('post', `/api/admin/devices/${encodeURIComponent(device.deviceCode)}/remove`, {
    quietError: true,
    success: `Đã gỡ thiết bị ${device.deviceCode}.`,
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['/api/admin/devices'] })
      onClose()
    },
  })
  return (
    <OpConfirm title={`Gỡ thiết bị ${device.deviceCode}`} confirmLabel="Gỡ thiết bị" variant="danger" pending={remove.isPending} error={remove.error} onClose={onClose} onConfirm={() => remove.mutate()}>
      <OpNote tone="danger">Thiết bị bị từ chối từ lúc gỡ. Mã này không đăng ký lại được.</OpNote>
    </OpConfirm>
  )
}

function StationSharing({ device }: { device: DeviceResponse }) {
  const [page, setPage] = useState(1)
  const [selected, setSelected] = useState('')
  const url = `/api/admin/devices/${encodeURIComponent(device.deviceCode)}/operators`
  const grants = useGet<number[]>(url)
  const farms = useGet<PagedResultOfAdminOperatorResponse>('/api/admin/operators', { page, pageSize: 50 })
  const enabled = grants.data?.includes(Number(selected)) ?? false
  const update = useSend<void, { enabled: boolean }>('put', `${url}/${selected}`, {
    onSuccess: () => { void grants.refetch() },
  })
  return <section>
    <h3>Hộ được dùng chung trạm</h3>
    <QueryView query={farms}>{result => <>
      <label>Hộ nuôi <Select value={selected} onChange={e => setSelected(e.target.value)}>
        <option value="">Chọn hộ nuôi</option>
        {result.items?.filter(f => f.operatorId !== device.operatorId && (f.status === 'Approved' || grants.data?.includes(f.operatorId)))
          .map(f => <option key={f.operatorId} value={f.operatorId}>{f.legalName}{grants.data?.includes(f.operatorId) ? ' · Đã cấp quyền' : ''}</option>)}
      </Select></label>
      {(page > 1 || page * result.pageSize < result.total) && <div>
        <OpBtn sm disabled={page <= 1} onClick={() => { setSelected(''); setPage(page - 1) }}>Trang trước</OpBtn>
        <OpBtn sm disabled={page * result.pageSize >= result.total} onClick={() => { setSelected(''); setPage(page + 1) }}>Trang sau</OpBtn>
      </div>}
      <QueryView query={grants}>{() => <OpBtn disabled={!selected || update.isPending || grants.isFetching}
        onClick={() => update.mutate({ enabled: !enabled })}>{enabled ? 'Thu hồi quyền dùng trạm' : 'Cấp quyền dùng trạm'}</OpBtn>}</QueryView>
    </>}</QueryView>
  </section>
}

function scopeText(d: DeviceResponse) {
  if (d.deviceType === 'RailCamera' && d.status === 'PendingPairing') {
    const t = d.hardwareTiers ?? '?'
    const c = d.hardwareColumns ?? '?'
    const total = d.hardwareTiers && d.hardwareColumns ? d.hardwareTiers * d.hardwareColumns : '?'
    return `Chờ gắn · ${t}×${c} (${total} hộp)`
  }
  const base = `${extraLabel('scopeType', d.scopeType)} ${d.scope}`
  if (d.deviceType === 'RailCamera' && d.hardwareTiers && d.hardwareColumns) {
    return `${base} · ${d.hardwareTiers}×${d.hardwareColumns}`
  }
  return base
}

/** Chi tiết kỹ thuật của một thiết bị và các thao tác quản trị (đổi khoá, cấp mã ghép nối, gỡ khỏi dàn, gỡ thiết bị). */
function ManageDialog({
  device, farm, onClose, onRotate, onReissuePairing, onUnpair, onRemove,
}: {
  device: DeviceResponse
  farm: string
  onClose: () => void
  onRotate: () => void
  onReissuePairing: () => void
  onUnpair: () => void
  onRemove: () => void
}) {
  const isRail = device.deviceType === 'RailCamera'
  const canUnpair = isRail && (device.status === 'Active' || device.status === 'Offline')
  const canReissue = isRail && device.status === 'PendingPairing'

  return (
    <OpModal title={device.deviceCode} sub={`${label('deviceType', device.deviceType)} · ${farm}`} onClose={onClose}>
      <OpKv items={[
        { label: 'Phạm vi', value: scopeText(device) },
        ...(device.hardwareTiers && device.hardwareColumns ? [{
          label: 'Kích thước dàn phần cứng',
          value: `${device.hardwareTiers} tầng × ${device.hardwareColumns} cột (${device.hardwareTiers * device.hardwareColumns} hộp)`,
        }] : []),
        ...(device.status === 'PendingPairing' && device.pairingCodeExpiresAt ? [{
          label: 'Hạn mã ghép nối',
          value: formatDateTime(device.pairingCodeExpiresAt),
        }] : []),
        ...(device.pairedAt ? [{
          label: 'Ngày gắn dàn',
          value: formatDateTime(device.pairedAt),
        }] : []),
        { label: 'Nguồn dữ liệu', value: extraLabel('deviceSource', device.source) },
        ...(isRail ? [{
          label: 'Lịch quét tự động',
          value: device.autoScanEnabled && device.autoScanTimes?.length ? `Bật · ${device.autoScanTimes.join(', ')}` : 'Tắt',
        }] : []),
        { label: 'Phần mềm', value: device.firmwareVersion },
        { label: 'Bản tin chờ gửi', value: device.queueLength },
        { label: 'Chu kỳ hiệu chuẩn', value: `${device.calibrationPeriodDays} ngày` },
        { label: 'Khoá bắt đầu bằng', value: <span className="op-mono">{device.keyPrefix}</span> },
      ]} />
      {device.status !== 'Removed' && device.deviceType === 'Station' && <StationSharing device={device} />}
      {device.status !== 'Removed' && (
        <div className="op-modal__foot">
          {canReissue && (
            <OpBtn variant="ghost" onClick={onReissuePairing}><RefreshCw size={16} /> Cấp lại mã ghép nối</OpBtn>
          )}
          {canUnpair && (
            <OpBtn variant="ghost" onClick={onUnpair}><LockOpen size={16} /> Gỡ khỏi dàn</OpBtn>
          )}
          <OpBtn variant="ghost" onClick={onRotate}><KeyRound size={16} /> Đổi khoá</OpBtn>
          <OpBtn variant="danger" onClick={onRemove}><Trash2 size={16} /> Gỡ thiết bị</OpBtn>
        </div>
      )}
    </OpModal>
  )
}

export default function DevicesPage() {
  const queryClient = useQueryClient()
  const filters = useUrlFilters()
  const q = filters.get('q')
  const operatorId = filters.get('operatorId')
  const type = filters.get('type')
  const status = filters.get('status')
  const [registering, setRegistering] = useState(false)
  const [managing, setManaging] = useState<DeviceResponse | null>(null)
  const [rotating, setRotating] = useState<DeviceResponse | null>(null)
  const [reissuing, setReissuing] = useState<DeviceResponse | null>(null)
  const [unpairing, setUnpairing] = useState<DeviceResponse | null>(null)
  const [removing, setRemoving] = useState<DeviceResponse | null>(null)
  const [issued, setIssued] = useState<IssuedSecret | null>(null)

  const devices = useGet<DevicePage>('/api/admin/devices', { q, operatorId, type, status, page: filters.page, pageSize: 20 })
  const operators = useGet<PagedResultOfAdminOperatorResponse>('/api/admin/operators', { PageSize: 100 })
  const farms = operators.data?.items ?? []
  const farmName = (d: DeviceResponse) => (d.operatorId == null ? 'Chưa gắn hộ nuôi' : d.operatorName ?? `Hộ nuôi số ${d.operatorId}`)

  const refreshDevices = () => { void queryClient.invalidateQueries({ queryKey: ['/api/admin/devices'] }) }

  const onRegistered = (res: DeviceRegisteredResponse) => {
    setRegistering(false)
    refreshDevices()
    setIssued({
      deviceCode: res.device.deviceCode,
      deviceKey: res.deviceKey,
      pairingCode: res.pairingCode,
      pairingCodeExpiresAt: res.pairingCodeExpiresAt,
      rotated: false,
    })
  }

  return (
    <>
      <OpHeading
        eyebrow="Chất lượng"
        title="Thiết bị"
        action={<OpBtn onClick={() => setRegistering(true)}><Plus size={17} /> Đăng ký thiết bị</OpBtn>}
      />
      <div className="op-toolbar">
        <SearchBox label="Tìm thiết bị" placeholder="Mã thiết bị hoặc hộ nuôi" value={q} onSearch={(term) => filters.set({ q: term })} />
        <Select aria-label="Lọc theo hộ nuôi" value={operatorId} onChange={(e) => filters.set({ operatorId: e.target.value })}>
          <option value="">Mọi hộ nuôi</option>
          {farms.map((o) => <option key={o.operatorId} value={o.operatorId}>{o.legalName}</option>)}
        </Select>
        <Select aria-label="Lọc theo loại thiết bị" value={type} onChange={(e) => filters.set({ type: e.target.value })}>
          <option value="">Mọi loại</option>
          {options('deviceType').map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
        </Select>
        <Select aria-label="Lọc theo trạng thái" value={status} onChange={(e) => filters.set({ status: e.target.value })}>
          <option value="">Mọi trạng thái</option>
          {options('device').map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
        </Select>
      </div>
      <QueryView query={devices}>
        {({ items, page, pageSize, total, summary }) => (
          <>
            <OpFacts items={[
              { label: 'Đang dùng', value: summary.inUse },
              { label: 'Đang hoạt động', value: summary.active, tone: 'ok' },
              ...(summary.pendingPairing ? [{ label: 'Chờ gắn dàn', value: summary.pendingPairing, tone: 'warn' as const }] : []),
              { label: 'Mất kết nối', value: summary.offline, tone: summary.offline ? 'danger' : undefined },
              { label: 'Đến hạn hiệu chuẩn', value: summary.calibrationDue, tone: summary.calibrationDue ? 'warn' : undefined },
            ]} />
            <OpPanel>
              <OpTable
                rows={items}
                rowKey={(d) => d.deviceCode}
                empty={q || operatorId || type || status ? 'Không có thiết bị nào khớp bộ lọc' : 'Chưa có thiết bị nào'}
                columns={[
                  { key: 'code', header: 'Thiết bị', cell: (d) => <Cell main={<b className="op-mono">{d.deviceCode}</b>} sub={`${label('deviceType', d.deviceType)} · ${farmName(d)}`} /> },
                  { key: 'scope', header: 'Phạm vi', cell: (d) => scopeText(d) },
                  {
                    key: 'status', header: 'Trạng thái',
                    cell: (d) => (
                      <span className="op-inline">
                        <StatusBadge kind="device" value={d.status} />
                        {d.calibrationDue && d.status !== 'Removed' && d.status !== 'PendingPairing' && <OpBadge tone="warn">Đến hạn hiệu chuẩn</OpBadge>}
                      </span>
                    ),
                  },
                  { key: 'seen', header: 'Tín hiệu gần nhất', cell: (d) => (d.lastSeenAt ? formatDateTime(d.lastSeenAt) : 'Chưa có') },
                  { key: 'calibration', header: 'Hiệu chuẩn gần nhất', cell: (d) => (d.lastCalibratedAt ? formatDateTime(d.lastCalibratedAt) : 'Chưa có') },
                  { key: 'actions', header: '', cell: (d) => <OpBtn variant="ghost" sm onClick={() => setManaging(d)}>Quản lý</OpBtn> },
                ]}
              />
              <Pager page={page} pageSize={pageSize} total={total} onChange={(n) => filters.set({ page: n })} />
            </OpPanel>
          </>
        )}
      </QueryView>

      {registering && <DeviceRegisterDialog operators={farms.filter((o) => o.status === 'Approved')} onClose={() => setRegistering(false)} onRegistered={onRegistered} />}
      {managing && (
        <ManageDialog
          device={managing}
          farm={farmName(managing)}
          onClose={() => setManaging(null)}
          onRotate={() => { setRotating(managing); setManaging(null) }}
          onReissuePairing={() => { setReissuing(managing); setManaging(null) }}
          onUnpair={() => { setUnpairing(managing); setManaging(null) }}
          onRemove={() => { setRemoving(managing); setManaging(null) }}
        />
      )}
      {rotating && <RotateKeyDialog device={rotating} onClose={() => setRotating(null)} onIssued={(key) => { setRotating(null); refreshDevices(); setIssued(key) }} />}
      {reissuing && <ReissuePairingDialog device={reissuing} onClose={() => setReissuing(null)} onIssued={(secret) => { setReissuing(null); refreshDevices(); setIssued(secret) }} />}
      {unpairing && <UnpairDialog device={unpairing} onClose={() => setUnpairing(null)} onIssued={(secret) => { setUnpairing(null); refreshDevices(); setIssued(secret) }} />}
      {removing && <RemoveDialog device={removing} onClose={() => setRemoving(null)} />}
      {issued && <DeviceKeyDialog {...issued} onClose={() => setIssued(null)} />}
    </>
  )
}
