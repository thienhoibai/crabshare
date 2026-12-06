import { lazy, Suspense, useState } from 'react'
import { useQueries } from '@tanstack/react-query'
import { Boxes, Camera, ChevronRight, Handshake, Landmark, NotebookPen, Plus, RefreshCw } from '../../shared/ui/icons'
import type {
  AlertResponse, ContractSummary, DeviceResponse, GoodsReceiptResponse, OperatorDashboardResponse, OperatorResponse, PagedResultOfBatchResponse, PagedResultOfOperatorEvidenceItem, PartyResponse,
} from '../../shared/api/api.gen'
import {
  AuthImage, OpAside, OpBtn, OpEmpty, OpFlow, OpHeading, OpKv, OpLoading, OpNote, OpPanel, QueryView, StatusBadge,
  errorMessage, formatDate, formatDateTime, formatVnd, http, useGet,
} from '../../shared/ui/console'
import { awaitsSignature } from '../../shared/contracts/contractsApi'
import { isEnded, num, type OperatorTrancheBrief } from './opA'
import SuspendedOperatorBanner from './SuspendedOperatorBanner'
import CareLogDialog from './CareLogDialog'
import { AcknowledgeDialog } from './OperatorAlerts'
import TaskList, { type DashboardTask } from './dashboard/TaskList'
import BatchCard from './dashboard/BatchCard'
import { farmDay, farmDayLabel } from './dashboard/dates'
import './dashboard/dashboard.css'

const LocationMap = lazy(() => import('../../shared/party/LeafletLocationMap'))

const LIFECYCLE_STAGES = [
  { key: 'funding', label: 'Gọi vốn', statuses: ['Draft', 'PendingApproval', 'NeedsRevision', 'Funding', 'Funded'] },
  { key: 'sourcing', label: 'Mua nguồn', statuses: ['Sourcing', 'Stocked'] },
  { key: 'production', label: 'Đang nuôi', statuses: ['InProduction'] },
  { key: 'harvesting', label: 'Thu hoạch', statuses: ['Harvesting'] },
  { key: 'delivery', label: 'Giao hàng', statuses: ['Selling', 'Liquidating', 'ClosingNoStock'] },
  { key: 'settlement', label: 'Quyết toán', statuses: ['AwaitingSettlement', 'Settling'] },
] as const

export default function OperatorDashboard() {
  const [selectedAlert, setSelectedAlert] = useState<AlertResponse | null>(null)
  const [recording, setRecording] = useState<{ batchCode: string; title: string } | null>(null)
  const [selectedStage, setSelectedStage] = useState<(typeof LIFECYCLE_STAGES)[number]['key'] | null>(null)
  const now = Date.now()
  const today = farmDay(now)
  const todayText = farmDayLabel(now)

  const operator = useGet<OperatorResponse>('/api/operators/me', undefined, {
    retry: false,
    refetchInterval: (query) => (query.state.data?.status === 'Submitted' ? 8_000 : false),
  })
  const canOperate = operator.data?.status === 'Approved' || operator.data?.status === 'Suspended'
  const party = useGet<PartyResponse>('/api/me/party', undefined, { retry: false, enabled: operator.data?.status === 'Submitted' })
  const dash = useGet<OperatorDashboardResponse>('/api/operators/me/dashboard', undefined, { retry: false, enabled: canOperate })
  const batches = useGet<PagedResultOfBatchResponse>('/api/operators/me/batches', { pageSize: 100 }, { enabled: canOperate })
  const alerts = useGet<AlertResponse[]>('/api/operators/me/alerts', undefined, { retry: false, enabled: canOperate })
  const flagged = useGet<PagedResultOfOperatorEvidenceItem>('/api/operators/me/evidence', { status: 'Flagged', pageSize: 50 }, { retry: false, enabled: canOperate })
  const devices = useGet<DeviceResponse[]>('/api/operators/me/devices', undefined, { retry: false, enabled: canOperate })
  const tranches = useGet<OperatorTrancheBrief[]>('/api/operator/tranches', undefined, { retry: false, enabled: canOperate })
  const contracts = useGet<ContractSummary[]>('/api/operator/contracts', undefined, { retry: false, enabled: canOperate })

  const active = (batches.data?.items ?? []).filter((b) => !isEnded(b.status))
  // Phiếu nhận hàng đang chờ Nhân viên kiểm phẩm: hỏi từng Lô đang mua nguồn hoặc đang lưu nuôi.
  const receiving = active.filter((b) => b.status === 'Sourcing' || b.status === 'InProduction').slice(0, 8)
  const receipts = useQueries({
    queries: receiving.map((b) => {
      const url = `/api/batches/${encodeURIComponent(b.batchCode)}/goods-receipts`
      return { queryKey: [url, undefined], queryFn: async () => (await http.get<GoodsReceiptResponse[]>(url)).data, retry: false }
    }),
  })

  const d = dash.data
  const openAlerts = (alerts.data ?? []).filter((a) => a.status === 'Open' || a.status === 'Escalated')
  const evidence = (flagged.data?.items ?? []).filter((e) => e.canExplain && !e.explanation)
  const reachable = (tranches.data ?? []).filter((t) => t.canRequest)
  const logsDue = d?.logsDueToday ?? 0
  const dueBatches = d?.batches.filter((batch) => batch.status === 'InProduction' && !batch.loggedToday) ?? []

  const orderedAlerts = [...openAlerts].sort((a, b) => Number(b.severity === 'Critical') - Number(a.severity === 'Critical'))
  const attention = new Map<string, { alerts: AlertResponse[]; evidence: number }>()
  const missingLogs = new Map<string, string>()
  for (const code of new Set([...orderedAlerts.map((alert) => alert.batchCode), ...evidence.map((item) => item.batchCode)])) {
    const forBatch = orderedAlerts.filter((alert) => alert.batchCode === code)
    const daily = forBatch.filter((alert) => alert.type === 'MissingCareLog' && alert.severity !== 'Critical')
    const urgent = forBatch.filter((alert) => !daily.includes(alert))
    const count = evidence.filter((item) => item.batchCode === code).length
    if (urgent.length || count) attention.set(code, { alerts: urgent, evidence: count })
    if (daily.length) missingLogs.set(code, [...new Set(daily.map((alert) => alert.message))].join(' — '))
  }

  const urgentTasks: DashboardTask[] = Array.from(attention, ([code, item]) => {
    const alert = item.alerts[0]
    const details = [...new Set(item.alerts.map((entry) => entry.message))]
    if (item.evidence) details.push(`${item.evidence} ảnh cần giải trình`)
    const singleReply = item.alerts.length === 1 && alert && !alert.acknowledgedAt
    const isCritical = item.alerts.some((entry) => entry.severity === 'Critical')
    return {
      key: code,
      title: active.find((batch) => batch.batchCode === code)?.title ?? code,
      detail: details.join(' — '),
      kind: alert ? 'urgent' : 'evidence',
      badge: isCritical ? 'Khẩn' : alert ? 'Cảnh báo' : 'Giải trình',
      ...(singleReply ? { action: 'Phản hồi', onClick: () => setSelectedAlert(alert) } :
        { action: alert ? 'Xem cảnh báo' : 'Giải trình', href: alert ? '/operator/alerts' : '/operator/evidence' }),
      relatedHref: alert && item.evidence ? '/operator/evidence' : undefined,
      critical: isCritical,
    }
  })

  const dailyTasks: DashboardTask[] = dueBatches.map((batch) => ({
    key: `log-${batch.batchCode}`,
    title: batch.title,
    detail: ['Chưa ghi nhật ký hôm nay', missingLogs.get(batch.batchCode)].filter(Boolean).join(' — '),
    kind: 'log',
    action: 'Ghi ngay',
    onClick: () => setRecording(batch),
  }))
  for (const [code, description] of missingLogs) {
    if (!dueBatches.some((batch) => batch.batchCode === code)) dailyTasks.push({
      key: `log-${code}`,
      title: active.find((batch) => batch.batchCode === code)?.title ?? code,
      detail: description,
      kind: 'log',
      href: '/operator/alerts',
      action: 'Xem nhật ký thiếu',
    })
  }
  if (!dueBatches.length && logsDue) dailyTasks.push({
    key: 'log',
    title: `${logsDue} lô chưa ghi nhật ký hôm nay`,
    detail: 'Ghi lượng thức ăn và chỉ số nước',
    kind: 'log',
    href: '/operator/log',
    action: 'Ghi ngay',
  })
  if (d?.pendingCaptureRequests) dailyTasks.push({
    key: 'capture',
    title: `${d.pendingCaptureRequests} hộp cần chụp ảnh`,
    detail: 'Chụp tại hộp trước hạn',
    kind: 'evidence',
    badge: 'Chụp ảnh',
    href: '/operator/evidence',
    action: 'Xem yêu cầu',
  })
  receiving.forEach((b, i) => {
    const waiting = (receipts[i]?.data ?? []).filter((r) => r.status === 'Inspecting').length
    if (waiting) dailyTasks.push({
      key: `receipt-${b.batchCode}`,
      title: `${b.batchCode}: ${waiting} phiếu nhận chờ kiểm đầu vào`,
      detail: 'Xem kết quả kiểm phẩm đầu vào',
      kind: 'info',
      badge: 'Nhận hàng',
      href: `/operator/batches/${encodeURIComponent(b.batchCode)}/nguon-cua`,
      action: 'Xem phiếu',
    })
  })
  if (reachable.length) dailyTasks.push({
    key: 'tranche',
    title: `${reachable.length} mốc có thể xin giải ngân`,
    detail: reachable.map((t) => `${t.batchCode} mốc ${t.trancheNo}`).join(', '),
    kind: 'info',
    badge: 'Giải ngân',
    href: '/operator/disbursements',
    action: 'Xin giải ngân',
  })

  // Hợp đồng góp vốn: bên nào ký trước cũng được. Nhà đầu tư đã ký thì báo tên và chỉ còn chữ ký của chủ hộ nuôi;
  // chưa ai ký thì gom một dòng; nhà đầu tư vừa ký cho đủ chữ ký (7 ngày gần đây) thì báo tin.
  const contractRows = contracts.data ?? []
  const waitingMine = contractRows.filter((c) => awaitsSignature(c, 'Operator'))
  const investorFirst = waitingMine.filter((c) => c.status === 'InvestorSigned')
  const fresh = waitingMine.filter((c) => c.status === 'Draft')
  const contractTasks: DashboardTask[] = investorFirst.map((c) => ({
    key: `contract-${c.contractId}`,
    title: `Nhà đầu tư ${c.investorName} đã ký hợp đồng`,
    detail: `Góp ${formatVnd(c.amount)} cho Lô ${c.batchCode}. Chỉ còn chữ ký của bạn.`,
    kind: 'info',
    badge: 'Chờ bạn ký',
    href: `/operator/contract?hd=${c.contractId}`,
    action: 'Ký ngay',
  }))
  if (fresh.length) contractTasks.push({
    key: 'contract-new',
    title: `${fresh.length} hợp đồng mới chờ ký`,
    detail: fresh.slice(0, 3).map((c) => `${c.investorName} ${formatVnd(c.amount)}`).join(', ') + (fresh.length > 3 ? '…' : ''),
    kind: 'info',
    badge: 'Hợp đồng',
    href: '/operator/contract',
    action: 'Xem và ký',
  })
  const weekAgo = now - 7 * 24 * 3600 * 1000
  const contractNews: DashboardTask[] = contractRows
    .filter((c) => c.status === 'FullySigned' && c.fullySignedAt && Date.parse(c.fullySignedAt) > weekAgo)
    .sort((a, b) => Date.parse(b.fullySignedAt!) - Date.parse(a.fullySignedAt!))
    .slice(0, 3)
    .map((c) => ({
      key: `contract-done-${c.contractId}`,
      title: `Nhà đầu tư ${c.investorName} đã ký hợp đồng góp vốn`,
      detail: `Góp ${formatVnd(c.amount)} cho Lô ${c.batchCode}. Đủ chữ ký lúc ${formatDateTime(c.fullySignedAt)}.`,
      kind: 'info',
      badge: 'Đã ký',
      href: `/operator/contract?hd=${c.contractId}`,
      action: 'Xem',
    }))

  if (operator.isPending) return <OpLoading />

  if (!canOperate) {
    const op = operator.data
    const status = op?.status
    if (status === 'Submitted' && op) {
      const photoCount = op.farmPhotos?.length ?? (op.hasFarmPhoto ? 1 : 0)
      const hasCoords = op.farmLatitude != null && op.farmLongitude != null
      return (
        <>
          <OpHeading
            eyebrow={party.data?.partyCode ? `Mã đối tác: ${party.data.partyCode}` : 'Cổng người nuôi'}
            title={op.legalName}
            action={<StatusBadge kind="operator" value={op.status} />}
          />

          <div className="op-split">
            <div>
              <OpPanel title="Tiến trình kích hoạt hộ nuôi" accent>
                <OpNote tone="info">
                  Hồ sơ đã gửi và đang chờ Admin xét duyệt. Sau khi được duyệt bạn có thể đánh số hộp và tạo Lô.
                </OpNote>
                <OpFlow
                  steps={[
                    {
                      title: 'Đã nộp hồ sơ pháp lý & minh chứng cơ sở nuôi',
                      sub: op.submittedAt ? `Gửi lúc ${formatDateTime(op.submittedAt)} · Đã khoá thông tin để đối chiếu` : 'Đã khoá thông tin để đối chiếu',
                      state: 'done',
                    },
                    {
                      title: 'Quản trị viên thẩm định hồ sơ',
                      sub: 'Đối chiếu giấy chứng nhận ĐKKD / CCCD, vị trí ghim bản đồ và ảnh dàn hộp có số. Trang tự động cập nhật khi có kết quả.',
                      state: 'now',
                    },
                    {
                      title: 'Mở khoá vận hành: Đánh số hộp, Tài khoản nhận tiền & Tạo Lô P',
                      sub: 'Tự động mở ngay khi Quản trị viên phê duyệt',
                      state: 'todo',
                    },
                  ]}
                />
                <div className="op-inline">
                  <OpBtn sm variant="ghost" onClick={() => void operator.refetch()} disabled={operator.isFetching}>
                    <RefreshCw size={15} aria-hidden="true" /> {operator.isFetching ? 'Đang kiểm tra…' : 'Kiểm tra trạng thái'}
                  </OpBtn>
                  <a className="rd-btn rd-btn--ghost rd-btn--sm" href="/operator/register">Xem hồ sơ đã nộp</a>
                </div>
              </OpPanel>

              <OpPanel title="Tóm tắt hồ sơ đã gửi">
                <OpKv
                  items={[
                    { label: 'Tên cơ sở', value: op.legalName },
                    { label: 'Mã số thuế / Số định danh', value: <span className="op-mono">{op.taxCode}</span> },
                    ...(op.businessRegNo ? [{ label: 'Số đăng ký kinh doanh', value: <span className="op-mono">{op.businessRegNo}</span> }] : []),
                    { label: 'Địa chỉ cơ sở nuôi chính', value: op.farmAddress },
                  ]}
                />
                <div className="op-field">
                  <span className="op-label">Vị trí cơ sở nuôi trên bản đồ</span>
                  {hasCoords ? (
                    <div className="op-farm-map">
                      <Suspense fallback={<div className="op-state">Đang tải bản đồ…</div>}>
                        <LocationMap
                          readOnly
                          disabled
                          height={260}
                          label="Bản đồ vị trí cơ sở nuôi"
                          center={{ latitude: op.farmLatitude!, longitude: op.farmLongitude! }}
                          initialZoom={16}
                          focusPoint={null}
                          wardView={false}
                          position={{ latitude: op.farmLatitude!, longitude: op.farmLongitude! }}
                          onSelect={() => {}}
                        />
                      </Suspense>
                    </div>
                  ) : (
                    <OpNote tone="info">Chưa ghim vị trí cơ sở nuôi trên bản đồ.</OpNote>
                  )}
                </div>
                {photoCount > 0 && (
                  <div className="op-field">
                    <span className="op-label">Ảnh dàn nuôi &amp; hộp có số ({photoCount})</span>
                    <div className="op-gallery op-farm-gallery">
                      {!(op.farmPhotos?.length) && op.hasFarmPhoto && (
                        <figure className="op-gallery__item">
                          <AuthImage path="/api/operators/me/farm-photo" alt="Ảnh cơ sở nuôi đã gửi" />
                        </figure>
                      )}
                      {(op.farmPhotos ?? []).map((photo, index) => (
                        <figure key={photo.photoId} className="op-gallery__item">
                          <AuthImage path={`/api/operators/me/farm-photos/${photo.photoId}`} alt={`Ảnh cơ sở nuôi ${index + 1}`} />
                          <figcaption><small className="rd-muted">Ảnh #{index + 1} · {formatDate(photo.createdAt)}</small></figcaption>
                        </figure>
                      ))}
                    </div>
                  </div>
                )}
                <p className="op-reg__subnote">
                  Lưu ý: Nếu có thêm cơ sở nuôi khác, bạn có thể thêm sau khi được duyệt và gửi ảnh xác minh cho từng cơ sở.
                </p>
              </OpPanel>
            </div>

            <OpAside>
              <h2 className="rd-h3">Chuẩn bị trong lúc chờ duyệt</h2>
              <small className="rd-muted">Bạn có thể khai báo trước đối tác để tiết kiệm thời gian ngay khi mở Lô.</small>

              <div className="op-todo">
                <a href="/operator/partners">
                  <Handshake size={18} aria-hidden="true" />
                  <span>
                    <b>Nhà cung cấp & Bên cam kết thu mua</b>
                    <small>Làm ngay được · Gửi trước để Admin xác minh song song</small>
                  </span>
                  <ChevronRight size={18} aria-hidden="true" />
                </a>
                <a href="/operator/register">
                  <NotebookPen size={18} aria-hidden="true" />
                  <span>
                    <b>Xem lại hồ sơ & minh chứng đã gửi</b>
                    <small>Kiểm tra giấy tờ ĐKKD và ảnh cơ sở nuôi</small>
                  </span>
                  <ChevronRight size={18} aria-hidden="true" />
                </a>
              </div>

              <div className="op-stack" style={{ paddingTop: 8, borderTop: '1px solid var(--line-soft)' }}>
                <small className="rd-muted"><b>Mở khoá ngay sau khi duyệt:</b></small>
                <div className="op-inline" style={{ alignItems: 'flex-start' }}>
                  <Landmark size={15} aria-hidden="true" style={{ marginTop: 2, flex: 'none' }} />
                  <small className="rd-muted">Khai tài khoản nhận tiền (chủ tài khoản khớp <b>{op.legalName}</b>).</small>
                </div>
                <div className="op-inline" style={{ alignItems: 'flex-start' }}>
                  <Boxes size={15} aria-hidden="true" style={{ marginTop: 2, flex: 'none' }} />
                  <small className="rd-muted">Đánh số sơ đồ kệ & hộp nuôi 2D/3D, sau đó tạo Lô P đầu tiên.</small>
                </div>
              </div>
            </OpAside>
          </div>
        </>
      )
    }

    return (
      <>
        <OpHeading eyebrow="Hôm nay" title={op?.legalName ?? 'Hồ sơ hộ nuôi'} />
        <OpPanel title="Trạng thái hồ sơ hộ nuôi">
          {status === 'Rejected' ? (
            <OpNote tone="danger">
              <b>Hồ sơ hộ nuôi bị từ chối:</b> {op?.rejectionReason ?? 'Vui lòng cập nhật lại thông tin pháp lý và gửi lại.'}
            </OpNote>
          ) : (
            <OpNote tone="info">Bạn chưa hoàn tất gửi duyệt hồ sơ hộ nuôi. Hãy kiểm tra hồ sơ và bấm gửi xét duyệt.</OpNote>
          )}
          <div className="op-formfoot">
            <a className="rd-btn rd-btn--primary" href="/operator/register">
              {status === 'Rejected' ? 'Chỉnh sửa và gửi lại hồ sơ' : 'Hoàn thiện hồ sơ hộ nuôi'}
            </a>
          </div>
        </OpPanel>
      </>
    )
  }

  const allTasks = [...urgentTasks, ...contractTasks, ...dailyTasks]
  const sources = [dash, batches, alerts, flagged, tranches, ...receipts]
  const criticalCount = urgentTasks.filter((task) => task.critical).length
  const criticalCodes = new Set(urgentTasks.filter((task) => task.critical).map((task) => task.key))
  const priorityScore = (code: string) => Number(attention.has(code)) + Number(criticalCodes.has(code))
  const running = [...active].sort((a, b) => priorityScore(b.batchCode) - priorityScore(a.batchCode))

  const inProductionCount = active.filter((b) => b.status === 'InProduction').length
  const activeDevices = (devices.data ?? []).filter((device) => device.status !== 'Removed')
  const offlineDevices = activeDevices.filter((device) => device.status === 'Offline')

  const stageCounts = LIFECYCLE_STAGES.map((stage) => ({
    ...stage,
    count: active.filter((batch) => (stage.statuses as readonly string[]).includes(batch.status)).length,
  }))
  const currentStage = LIFECYCLE_STAGES.find((stage) => stage.key === selectedStage) ?? null
  const visibleBatches = currentStage
    ? running.filter((batch) => (currentStage.statuses as readonly string[]).includes(batch.status))
    : running.slice(0, 8)

  return (
    <div className="farm-dashboard">
      <header className="farm-header">
        <div className="farm-header__title">
          <h1>{d ? `Chào ${d.farmName}` : 'Tổng quan hộ nuôi'}</h1>
          <p className="farm-date">{todayText}</p>
        </div>
        <div className="farm-actions">
          {operator.data?.status !== 'Suspended' && (
            <a className="rd-btn rd-btn--ghost" href="/operator/batches/new">
              <Plus size={16} aria-hidden="true" /> Tạo lô P
            </a>
          )}
          <a className="rd-btn rd-btn--ghost" href="/operator/evidence">
            <Camera size={16} aria-hidden="true" /> Chụp bằng chứng
          </a>
          <a className="rd-btn rd-btn--primary" href="/operator/log">
            <NotebookPen size={16} aria-hidden="true" /> Ghi nhật ký
          </a>
        </div>
      </header>

      {operator.data?.status === 'Suspended' && <SuspendedOperatorBanner operator={operator.data} />}
      {dash.isError && <OpNote tone="danger">{errorMessage(dash.error)} <a className="op-link" href="/operator/register">Xem hồ sơ</a></OpNote>}

      <section className="farm-hero" aria-label="Tóm tắt vận hành">
        <div className="farm-hero__item">
          <small>Việc cần xử lý</small>
          <b>{num(allTasks.length)}</b>
          <span className={criticalCount > 0 ? 'farm-hero__alert' : 'farm-hero__muted'}>
            {criticalCount > 0 ? `${criticalCount} cảnh báo khẩn` : allTasks.length > 0 ? `${urgentTasks.length} cảnh báo, ${dailyTasks.length} việc hằng ngày${waitingMine.length ? `, ${waitingMine.length} hợp đồng chờ ký` : ''}` : 'Không có việc tồn đọng'}
          </span>
        </div>
        <div className="farm-hero__item">
          <small>Lô đang nuôi</small>
          <b>{num(inProductionCount)}</b>
          <span className="farm-hero__muted">
            {d ? `${num(d.aliveCount, ' con')} đang sống, ${num(active.length)} lô đang mở` : `${num(active.length)} lô đang mở`}
          </span>
        </div>
        <div className="farm-hero__item">
          <small>Thiết bị mất kết nối</small>
          <b>{num(offlineDevices.length)}</b>
          <span className={offlineDevices.length > 0 ? 'farm-hero__alert' : 'farm-hero__muted'}>
            {offlineDevices.length > 0
              ? `${offlineDevices.slice(0, 2).map((dev) => dev.deviceCode).join(', ')}${offlineDevices.length > 2 ? ` +${offlineDevices.length - 2}` : ''}`
              : activeDevices.length > 0
                ? `${activeDevices.filter((dev) => dev.status === 'Active').length}/${activeDevices.length} thiết bị hoạt động`
                : 'Chưa gắn thiết bị'}
          </span>
        </div>
      </section>

      <div className="farm-workspace">
        <div className="farm-workspace__main">
          <OpPanel
            title="Phân bổ lô theo giai đoạn"
            action={<a className="op-link" href="/operator/batches">Tất cả lô <ChevronRight size={16} aria-hidden="true" /></a>}
          >
            <ol className="farm-pipeline" aria-label="Phân bổ lô theo giai đoạn">
              {stageCounts.map((stage) => {
                const isActive = stage.count > 0
                const isSelected = selectedStage === stage.key
                return (
                  <li
                    key={stage.key}
                    className={`farm-stage${isActive ? ' farm-stage--active' : ''}${isSelected ? ' farm-stage--selected' : ''}`}
                  >
                    <button
                      type="button"
                      className="farm-stage__link"
                      aria-pressed={isSelected}
                      onClick={() => setSelectedStage((prev) => (prev === stage.key ? null : stage.key))}
                    >
                      <span className="farm-stage__bar" aria-hidden="true" />
                      <span className="farm-stage__name">{stage.label}</span>
                      <b className="farm-stage__count">{isActive ? num(stage.count) : '—'}</b>
                    </button>
                  </li>
                )
              })}
            </ol>
          </OpPanel>

          <QueryView query={batches}>
            {() => active.length === 0 ? (
              <OpEmpty title="Chưa có lô nào đang chạy">
                {operator.data?.status !== 'Suspended' && <a className="op-link" href="/operator/batches/new">Tạo lô P đầu tiên</a>}
              </OpEmpty>
            ) : (
              <section className="farm-batches-section" aria-label="Lô đang chạy">
                <div className="farm-section-head">
                  <div className="farm-section-head__title">
                    <h2 className="rd-h3">
                      {currentStage ? `Lô đang chạy · ${currentStage.label}` : 'Lô đang chạy'}
                    </h2>
                    {currentStage && (
                      <button
                        type="button"
                        className="farm-filter-clear"
                        onClick={() => setSelectedStage(null)}
                      >
                        Bỏ lọc
                      </button>
                    )}
                  </div>
                  <a className="op-link" href="/operator/batches">Xem tất cả ({active.length}) <ChevronRight size={16} aria-hidden="true" /></a>
                </div>
                {visibleBatches.length === 0 && currentStage ? (
                  <OpEmpty title={`Không có lô ở giai đoạn ${currentStage.label}`}>
                    <button
                      type="button"
                      className="farm-filter-clear"
                      onClick={() => setSelectedStage(null)}
                    >
                      Hiện tất cả lô đang chạy
                    </button>
                  </OpEmpty>
                ) : (
                  <div className="farm-batch-grid">
                    {visibleBatches.map((batch) => (
                      <BatchCard
                        key={batch.batchCode}
                        batch={batch}
                        today={today}
                        devices={devices.data}
                        needsAttention={attention.has(batch.batchCode)}
                        hasOfflineAlert={openAlerts.some((alert) => alert.batchCode === batch.batchCode && alert.type === 'DeviceOffline')}
                        onRecordLog={() => setRecording({ batchCode: batch.batchCode, title: batch.title })}
                      />
                    ))}
                  </div>
                )}
              </section>
            )}
          </QueryView>
        </div>

        <aside className="farm-workspace__rail" aria-label="Việc ưu tiên hôm nay">
          {(urgentTasks.length > 0 || alerts.isError || flagged.isError) && (
            <TaskList
              title="Cần xử lý"
              tasks={urgentTasks}
              loading={alerts.isPending || flagged.isPending}
              incomplete={alerts.isError || flagged.isError}
              priority
              action={<a className="op-link" href="/operator/alerts">Cảnh báo <ChevronRight size={16} aria-hidden="true" /></a>}
            />
          )}
          {(contractTasks.length > 0 || contractNews.length > 0) && (
            <TaskList
              title="Hợp đồng góp vốn"
              tasks={[...contractTasks, ...contractNews]}
              loading={false}
              incomplete={false}
              priority={contractTasks.length > 0}
              action={<a className="op-link" href="/operator/contract">Tất cả <ChevronRight size={16} aria-hidden="true" /></a>}
            />
          )}
          <TaskList
            title="Việc hằng ngày"
            tasks={dailyTasks}
            loading={sources.some((query) => query.isPending)}
            incomplete={sources.some((query) => query.isError)}
          />
        </aside>
      </div>

      {recording && <CareLogDialog batchCode={recording.batchCode} batchTitle={recording.title} onClose={() => setRecording(null)} />}
      {selectedAlert && <AcknowledgeDialog alert={selectedAlert} onClose={() => setSelectedAlert(null)} />}
    </div>
  )
}
