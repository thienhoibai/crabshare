/* Cua còn lại được chia cho nhà đầu tư (Lô P dừng bán).
   Trại: báo giờ giao, ghi đã giao kèm ảnh, hoặc ghi không ai nhận kèm ảnh. Nhà đầu tư: chọn cách nhận, đổi giờ một lần, trả thêm khi nhận vượt phần,
   bấm Đã nhận hoặc báo Chưa nhận. Admin: xem ảnh và xác nhận phần bị báo chưa nhận.
   GET /api/batches/{code}/distributions (trại, Admin), GET /api/me/distributions (nhà đầu tư);
   POST /api/distributions/{orderNo}/propose | reschedule | method | top-up | hand-over | missed | received | not-received;
   POST /api/admin/distributions/{orderNo}/confirm-received; GET /api/distributions/{orderNo}/photos/{handover | missed-1 | missed-2}. */
import { useEffect, useRef, useState } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import type { DistributionMethodRequest, DistributionResponse, PartySiteResponse } from '../api/api.gen'
import { SimulatePaymentButton } from '../payments/SimulatePaymentButton'
import { VietQrBox } from '../payments/VietQrBox'
import { usePaymentRequest } from '../payments/paymentsApi'
import {
  Field, Input, OpBadge, OpBtn, OpConfirm, OpMore, OpNote, OpPanel, OpPhoto, OpTable, Select, StatusBadge, formatDateTime, formatVnd, useBlobUrl, useGet, useSend,
} from '../ui/console'

const pad = (n: number) => String(n).padStart(2, '0')
const toLocal = (d: Date) => `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`
const toIso = (value: string) => {
  const d = new Date(value)
  return Number.isNaN(d.getTime()) ? null : d.toISOString()
}
const kg = (n: number) => `${n.toLocaleString('vi-VN', { maximumFractionDigits: 2 })} kg`

type Action = { order: DistributionResponse; kind: 'propose' | 'reschedule' }
const api = (o: DistributionResponse, action: string) => `/api/distributions/${encodeURIComponent(o.orderNo)}/${action}`
const share = (o: DistributionResponse) => `${o.investorName}, ${o.crabs} con, ${kg(o.kg)}`

function TimeDialog({ action, onClose }: { action: Action; onClose: () => void }) {
  const { order, kind } = action
  const plan = order.plan
  const propose = kind === 'propose'
  const [value, setValue] = useState(() => toLocal(new Date(plan.handoverAt ?? Date.now() + 3_600_000)))
  const send = useSend<DistributionResponse, { handoverAt: string | null }>('post', api(order, kind), {
    success: propose ? 'Đã báo giờ giao cho nhà đầu tư.' : 'Đã đổi giờ nhận cua.',
    quietError: true,
    onSuccess: onClose,
  })
  const iso = toIso(value)
  const overdue = new Date(plan.proposeBy) < new Date()
  const late = propose && !overdue && iso !== null && new Date(iso) > new Date(plan.proposeBy)
  const title = propose ? 'Báo giờ giao cua' : 'Đổi giờ nhận cua'
  return (
    <OpConfirm title={title} sub={share(order)} confirmLabel={title} pending={send.isPending} error={send.error}
      disabled={iso === null || late} onConfirm={() => send.mutate({ handoverAt: iso })} onClose={onClose}>
      <Field
        name="handoverAt"
        label={propose ? 'Giờ giao' : 'Giờ nhận mới'}
        required
        error={late ? `Giờ giao phải trước ${formatDateTime(plan.proposeBy)}.` : undefined}
        hint={!propose ? 'Bạn chỉ đổi được một lần. Không đổi thì cua giao theo giờ trại đã báo.'
          : overdue ? 'Bạn đã quá hạn báo giờ. Hãy chọn giờ giao sớm nhất có thể.'
            : `Hẹn trong hạn ${formatDateTime(plan.proposeBy)}. Nhà đầu tư được đổi giờ một lần trong 24 giờ sau khi bạn báo.`}
      >
        <Input type="datetime-local" value={value} min={toLocal(new Date())} onChange={(e) => setValue(e.target.value)} />
      </Field>
    </OpConfirm>
  )
}

/** Trại chụp ảnh tại điểm giao: đã giao, hoặc tới nơi mà không ai nhận. */
function PhotoDialog({ order, missed, onClose }: { order: DistributionResponse; missed: boolean; onClose: () => void }) {
  const [photo, setPhoto] = useState<File | null>(null)
  const second = missed && (order.plan.misses?.length ?? 0) > 0
  const send = useSend<DistributionResponse, { photo?: File }>('post', api(order, missed ? 'missed' : 'hand-over'), {
    form: true, quietError: true, onSuccess: onClose,
    success: !missed ? 'Đã ghi giao cua. Chờ nhà đầu tư xác nhận.' : second ? 'Đã ghi lần thứ hai không ai nhận.' : 'Đã ghi không ai nhận. Hãy báo giờ giao mới.',
  })
  const title = missed ? 'Không ai nhận cua' : 'Ghi đã giao cua'
  // Cả phần cua đã chết thì không còn gì để giao: đóng đơn mà không cần ảnh.
  const none = !missed && order.crabs === 0
  return (
    <OpConfirm title={title} sub={share(order)} confirmLabel={title} variant={second ? 'danger' : 'primary'} pending={send.isPending} error={send.error}
      disabled={!photo && !none} onConfirm={() => send.mutate(photo ? { photo } : {})} onClose={onClose}>
      <p>
        {none ? 'Cua của phần này đã chết hết trước khi giao nên không tính vào phần của nhà đầu tư. Xác nhận để đóng đơn.'
          : !missed ? 'Chụp cua và người nhận tại điểm giao. Nhà đầu tư sẽ bấm Đã nhận; quá 24 giờ không bấm thì tính là đã nhận.'
            : second ? 'Đây là lần thứ hai không ai nhận. Nhà đầu tư mất phần cua này và số cua được ghi huỷ, bạn không được bán lại.'
              : 'Chụp ảnh tại điểm giao. Bạn sẽ hẹn lại giờ giao một lần nữa.'}
      </p>
      {!none && <OpPhoto value={photo} onChange={setPhoto} label="Chụp ảnh tại điểm giao" />}
    </OpConfirm>
  )
}

function NotReceivedDialog({ order, onClose }: { order: DistributionResponse; onClose: () => void }) {
  const [note, setNote] = useState('')
  const send = useSend<DistributionResponse, { note: string }>('post', api(order, 'not-received'), { success: 'Đã báo cho Quản trị viên.', quietError: true, onSuccess: onClose })
  return (
    <OpConfirm title="Báo chưa nhận cua" sub={share(order)} confirmLabel="Gửi báo cáo" pending={send.isPending} error={send.error} disabled={note.trim().length < 5}
      onConfirm={() => send.mutate({ note: note.trim() })} onClose={onClose}>
      <Field name="note" label="Chuyện gì đã xảy ra?" required hint="Quản trị viên sẽ xem ảnh lúc giao và liên hệ hai bên.">
        <Input value={note} maxLength={500} onChange={(e) => setNote(e.target.value)} />
      </Field>
    </OpConfirm>
  )
}

const METHOD: Record<string, string> = { Pickup: 'Tới trại lấy', Delivery: 'Giao tận nơi', Authorized: 'Nhờ người khác lấy' }

/** Nhà đầu tư chọn cách nhận. Giao tận nơi cần địa chỉ đã ghim trên bản đồ, trong bán kính giao của Lô. */
function MethodDialog({ order, onClose }: { order: DistributionResponse; onClose: () => void }) {
  const sites = useGet<PartySiteResponse[]>('/api/me/sites', { siteType: 'DeliveryAddress' })
  const usable = (sites.data ?? []).filter((s) => s.deliveryPinConfirmed && s.status === 'Active')
  const [method, setMethod] = useState(order.plan.method ?? 'Pickup')
  const [siteId, setSiteId] = useState(order.siteId ? String(order.siteId) : '')
  const authorized = order.plan.method === 'Authorized'
  const [name, setName] = useState(authorized ? order.recipientName ?? '' : '')
  const [phone, setPhone] = useState(authorized ? order.recipientPhone ?? '' : '')
  const send = useSend<DistributionResponse, DistributionMethodRequest>('post', api(order, 'method'), { success: 'Đã lưu cách nhận cua.', quietError: true, onSuccess: onClose })
  const ready = method === 'Pickup' || (method === 'Delivery' ? siteId !== '' : name.trim() !== '' && phone.trim().length >= 8)
  return (
    <OpConfirm title="Chọn cách nhận cua" sub={share(order)} confirmLabel="Lưu cách nhận" pending={send.isPending} error={send.error} disabled={!ready} onClose={onClose}
      onConfirm={() => send.mutate({
        method, siteId: method === 'Delivery' ? Number(siteId) : null,
        recipientName: method === 'Authorized' ? name.trim() : null, recipientPhone: method === 'Authorized' ? phone.trim() : null,
      })}>
      <Field name="method" label="Cách nhận" required>
        <Select value={method} onChange={(e) => setMethod(e.target.value)}>
          {Object.entries(METHOD).map(([value, text]) => <option key={value} value={value}>{text}</option>)}
        </Select>
      </Field>
      {method === 'Delivery' && (usable.length > 0 ? (
        <Field name="siteId" label="Địa chỉ nhận" required hint="Địa chỉ phải nằm trong bán kính giao của Lô.">
          <Select value={siteId} onChange={(e) => setSiteId(e.target.value)}>
            <option value="">Chọn địa chỉ</option>
            {usable.map((s) => <option key={s.siteId} value={s.siteId}>{s.name}: {s.fullAddress}</option>)}
          </Select>
        </Field>
      ) : !sites.isPending && <OpNote tone="info">Bạn chưa có địa chỉ đã ghim trên bản đồ. <a href="/investor/sites">Thêm địa chỉ nhận</a></OpNote>)}
      {method === 'Authorized' && (
        <>
          <Field name="recipientName" label="Tên người lấy thay" required><Input value={name} maxLength={150} onChange={(e) => setName(e.target.value)} /></Field>
          <Field name="recipientPhone" label="Số điện thoại người lấy thay" required><Input type="tel" value={phone} maxLength={20} onChange={(e) => setPhone(e.target.value)} /></Field>
        </>
      )}
    </OpConfirm>
  )
}

/** Khoản trả thêm trước khi nhận: mã VietQR còn hạn, hoặc nút lấy mã mới khi đã hết hạn. */
function TopUpBox({ order }: { order: DistributionResponse }) {
  const topUp = order.topUp!
  const queryClient = useQueryClient()
  const live = usePaymentRequest(topUp.status === 'Pending' ? topUp.paymentRequestId : null)
  const renew = useSend<DistributionResponse>('post', api(order, 'top-up'), { success: 'Đã lấy mã chuyển khoản mới.' })
  const status = live.data?.status ?? topUp.status
  const told = useRef(false)
  useEffect(() => {
    if (status !== 'Paid' || topUp.status === 'Paid' || told.current) return
    told.current = true
    void queryClient.invalidateQueries()
  }, [status, topUp.status, queryClient])
  if (status === 'Paid') return <OpNote tone="ok">Bạn đã trả thêm {formatVnd(topUp.amount)}. Trại giao cua theo giờ hẹn.</OpNote>
  return (
    <>
      <OpNote tone="warn">
        Trả thêm <b>{formatVnd(topUp.amount)}</b> trước khi nhận cua. Cua không cắt được nên bạn nhận nhiều hơn phần theo vốn, và tiền chia ước tính của bạn không đủ để trừ.
        {order.plan.topUpBy && ` Hạn trả ${formatDateTime(order.plan.topUpBy)}; quá hạn thì con cua vượt phần chuyển cho nhà đầu tư khác.`}
      </OpNote>
      {status === 'Pending' ? live.data && (
        <>
          <VietQrBox payment={live.data} status="Pending" manualLabel="Chuyển khoản thủ công" onExpire={() => void queryClient.invalidateQueries()} />
          <SimulatePaymentButton payment={{ paymentRequestId: topUp.paymentRequestId, referenceCode: topUp.referenceCode }} />
        </>
      ) : (
        <div className="op-formfoot"><span className="rd-muted">Mã chuyển khoản đã hết hạn.</span><OpBtn disabled={renew.isPending} onClick={() => renew.mutate()}>Lấy mã mới</OpBtn></div>
      )}
    </>
  )
}

function DistributionPhoto({ order, which, label }: { order: DistributionResponse; which: string; label: string }) {
  const { url, error } = useBlobUrl(api(order, `photos/${which}`))
  if (error) return <span className="rd-muted">Không tải được {label.toLowerCase()}.</span>
  return url ? <a href={url} target="_blank" rel="noreferrer"><img src={url} alt={label} style={{ maxWidth: 220, borderRadius: 8, display: 'block' }} /></a> : null
}

function Photos({ o }: { o: DistributionResponse }) {
  const list = [
    ...(o.plan.misses ?? []).map((m, i) => ({ which: `missed-${i + 1}`, label: `Ảnh lần ${i + 1} không ai nhận, ${formatDateTime(m.at)}` })),
    ...(o.plan.handoverPhotoUri ? [{ which: 'handover', label: `Ảnh lúc giao, ${formatDateTime(o.plan.handedAt)}` }] : []),
  ]
  if (list.length === 0) return null
  return (
    <OpMore label="Ảnh tại điểm giao" count={list.length}>
      {list.map((p) => <figure key={p.which} style={{ margin: '0 0 12px' }}><DistributionPhoto order={o} {...p} /><figcaption className="rd-muted">{p.label}</figcaption></figure>)}
    </OpMore>
  )
}

/** Khoản trại đền phần cua không giao được: trại thấy mã VietQR, hết hạn thì lấy mã mới. */
function CompensationBox({ order }: { order: DistributionResponse }) {
  const owed = order.compensation
  const queryClient = useQueryClient()
  const live = usePaymentRequest(owed?.status === 'Pending' ? owed.paymentRequestId : null)
  const renew = useSend<DistributionResponse>('post', api(order, 'compensation'), { success: 'Đã lấy mã chuyển khoản mới.' })
  const status = live.data?.status ?? owed?.status
  const told = useRef(false)
  useEffect(() => {
    if (status !== 'Paid' || owed?.status === 'Paid' || told.current) return
    told.current = true
    void queryClient.invalidateQueries()
  }, [status, owed?.status, queryClient])
  return (
    <>
      <OpNote tone="danger">
        Đơn <b>{order.orderNo}</b>: {order.investorName} không nhận được cua. Trại chuyển đền <b>{formatVnd(order.plan.compensation ?? 0)}</b> vào tài khoản Lô; chưa đền thì Lô chưa quyết toán được.
      </OpNote>
      {status === 'Pending' ? owed && live.data && (
        <>
          <VietQrBox payment={live.data} status="Pending" manualLabel="Chuyển khoản thủ công" onExpire={() => void queryClient.invalidateQueries()} />
          <SimulatePaymentButton payment={{ paymentRequestId: owed.paymentRequestId, referenceCode: owed.referenceCode }} />
        </>
      ) : (
        <div className="op-formfoot"><span className="rd-muted">Mã chuyển khoản đã hết hạn.</span><OpBtn disabled={renew.isPending} onClick={() => renew.mutate()}>Lấy mã mới</OpBtn></div>
      )}
    </>
  )
}

const owesCompensation = (o: DistributionResponse) => o.status === 'Delivered' && !!o.plan.upheldAt

function stateOf(o: DistributionResponse) {
  const { plan } = o
  if (o.status === 'Completed') {
    return o.crabs === 0 ? <OpBadge>Cua chết hết trước khi giao</OpBadge> : <OpBadge tone="ok">{plan.autoReceived ? 'Tính là đã nhận' : 'Đã nhận'} {plan.receivedAt ? formatDateTime(plan.receivedAt) : ''}</OpBadge>
  }
  if (o.status === 'Forfeited') return <OpBadge tone="danger">Mất phần cua vì hai lần không ai nhận</OpBadge>
  if (o.status === 'Delivered') {
    if (plan.upheldAt) return <OpBadge tone="warn">Chưa nhận được, chờ trại đền {formatVnd(plan.compensation ?? 0)}</OpBadge>
    return plan.notReceivedAt ? <OpBadge tone="danger">Báo chưa nhận, chờ Quản trị viên</OpBadge>
      : <OpBadge tone="info">Trại đã giao, chờ xác nhận{plan.receiveBy ? ` trước ${formatDateTime(plan.receiveBy)}` : ''}</OpBadge>
  }
  if (o.status !== 'Confirmed') return <StatusBadge kind="order" value={o.status} />
  if (!plan.handoverAt) {
    const again = plan.misses?.length ? 'Chờ trại hẹn lại' : 'Chờ trại hẹn giờ'
    return new Date(plan.proposeBy) < new Date()
      ? <OpBadge tone="danger">Trại quá hạn hẹn giờ ({formatDateTime(plan.proposeBy)})</OpBadge>
      : <OpBadge tone="warn">{again}, hạn {formatDateTime(plan.proposeBy)}</OpBadge>
  }
  return <OpBadge tone="info">Hẹn giao {formatDateTime(plan.handoverAt)}{plan.rescheduledAt ? ' (đã đổi giờ)' : ''}</OpBadge>
}

const awaitingTopUp = (o: DistributionResponse) => o.status === 'Confirmed' && !!o.topUp && o.topUp.status !== 'Paid'

/** Cách nhận, người nhận và nơi nhận. */
function Receiving({ o }: { o: DistributionResponse }) {
  return (
    <>
      <b>{METHOD[o.plan.method ?? 'Pickup']}</b>
      <span className="os-sub">{[o.recipientName, o.recipientPhone].filter(Boolean).join(', ')}</span>
      {o.plan.method === 'Delivery' && <span className="os-sub">{o.address}{o.distanceKm ? ` (${o.distanceKm.toLocaleString('vi-VN')} km)` : ''}</span>}
    </>
  )
}

function Crabs({ o }: { o: DistributionResponse }) {
  return (
    <OpMore label="Cua trong phần này" count={o.items.length}>
      <ul className="op-votelist">
        {o.items.map((c) => (
          <li key={c.crabCode}>
            <span className="op-mono">{c.crabCode}</span>, {c.weightG} g{c.size ? `, ${c.size}` : ''}: {formatVnd(c.value)}
          </li>
        ))}
      </ul>
    </OpMore>
  )
}

/** Trại: danh sách phần chia của cả Lô, hẹn giờ và ghi đã giao. Không có phần chia thì không hiện gì. */
export function BatchDistributions({ code }: { code: string }) {
  const list = useGet<DistributionResponse[]>(`/api/batches/${encodeURIComponent(code)}/distributions`)
  const [action, setAction] = useState<Action | null>(null)
  const [photo, setPhoto] = useState<{ order: DistributionResponse; missed: boolean } | null>(null)
  const rows = list.data ?? []
  if (rows.length === 0) return null
  const overdue = rows.some((o) => o.status === 'Confirmed' && !o.plan.handoverAt && new Date(o.plan.proposeBy) < new Date())
  return (
    <OpPanel title="Cua chia cho nhà đầu tư" subtitle="Lô dừng bán, cua còn lại chia theo tỷ lệ vốn, tính theo giá đã giảm. Phần lệch được bù bằng tiền khi quyết toán.">
      {overdue && <OpNote tone="danger">Có phần chia đã quá hạn hẹn giờ giao. Hãy báo giờ cho nhà đầu tư ngay.</OpNote>}
      <OpTable
        rows={rows}
        rowKey={(o) => o.orderNo}
        columns={[
          { key: 'who', header: 'Nhà đầu tư', cell: (o) => <><b>{o.investorName}</b><span className="os-sub op-mono">{o.orderNo}</span></> },
          { key: 'qty', header: 'Cua', num: true, cell: (o) => <>{o.crabs} con<span className="os-sub">{kg(o.kg)}</span></> },
          { key: 'value', header: 'Giá trị / phần theo vốn', num: true, cell: (o) => <>{formatVnd(o.value)}<span className="os-sub">{formatVnd(o.targetValue)}</span></> },
          { key: 'how', header: 'Cách nhận', cell: (o) => <Receiving o={o} /> },
          { key: 'state', header: 'Giao', cell: (o) => <>{stateOf(o)}{awaitingTopUp(o) && <span className="os-sub">Chờ nhà đầu tư trả thêm {formatVnd(o.topUp!.amount)} rồi mới giao</span>}<Photos o={o} /></> },
          {
            key: 'act', header: '', cell: (o) => (
              <div className="os-cellbtns">
                {o.canPropose && <OpBtn sm onClick={() => setAction({ order: o, kind: 'propose' })}>Báo giờ giao</OpBtn>}
                {o.canHandOver && <OpBtn sm variant="ghost" onClick={() => setPhoto({ order: o, missed: false })}>Đã giao</OpBtn>}
                {o.canReportMissed && <OpBtn sm variant="ghost" onClick={() => setPhoto({ order: o, missed: true })}>Không ai nhận</OpBtn>}
              </div>
            ),
          },
        ]}
      />
      {rows.filter(owesCompensation).map((o) => <CompensationBox key={o.orderNo} order={o} />)}
      {action && <TimeDialog action={action} onClose={() => setAction(null)} />}
      {photo && <PhotoDialog {...photo} onClose={() => setPhoto(null)} />}
    </OpPanel>
  )
}

/** Admin: theo dõi các phần chia của Lô, xem ảnh và xác nhận phần nhà đầu tư báo chưa nhận. */
export function AdminDistributions({ code }: { code: string }) {
  const list = useGet<DistributionResponse[]>(`/api/batches/${encodeURIComponent(code)}/distributions`, undefined, { retry: false })
  const [confirming, setConfirming] = useState<DistributionResponse | null>(null)
  const confirm = useSend<DistributionResponse>('post', `/api/admin/distributions/${encodeURIComponent(confirming?.orderNo ?? '')}/confirm-received`, {
    success: 'Đã xác nhận nhà đầu tư nhận cua.', quietError: true, onSuccess: () => setConfirming(null),
  })
  const [upholding, setUpholding] = useState<DistributionResponse | null>(null)
  const uphold = useSend<DistributionResponse>('post', `/api/admin/distributions/${encodeURIComponent(upholding?.orderNo ?? '')}/uphold-not-received`, {
    success: 'Đã ghi kết luận. Trại nhận yêu cầu đền tiền.', quietError: true, onSuccess: () => setUpholding(null),
  })
  const rows = list.data ?? []
  if (rows.length === 0) return null
  const disputed = (o: DistributionResponse) => o.status === 'Delivered' && !!o.plan.notReceivedAt && !o.plan.upheldAt
  return (
    <OpPanel accent={rows.some(disputed)} title="Cua chia cho nhà đầu tư">
      <OpTable
        rows={rows}
        rowKey={(o) => o.orderNo}
        columns={[
          { key: 'who', header: 'Nhà đầu tư', cell: (o) => <><b>{o.investorName}</b><span className="os-sub op-mono">{o.orderNo}</span></> },
          { key: 'qty', header: 'Cua', num: true, cell: (o) => <>{o.crabs} con<span className="os-sub">{formatVnd(o.value)}</span></> },
          { key: 'how', header: 'Cách nhận', cell: (o) => <Receiving o={o} /> },
          {
            key: 'state', header: 'Giao', cell: (o) => (
              <>
                {stateOf(o)}
                {awaitingTopUp(o) && <span className="os-sub">Chờ nhà đầu tư trả thêm {formatVnd(o.topUp!.amount)}</span>}
                {disputed(o) && <span className="os-sub">Nhà đầu tư ghi: {o.plan.notReceivedNote}</span>}
                <Photos o={o} />
              </>
            ),
          },
          {
            key: 'act', header: '', cell: (o) => disputed(o) && (
              <div className="os-cellbtns">
                <OpBtn sm onClick={() => { confirm.reset(); setConfirming(o) }}>Xác nhận đã nhận</OpBtn>
                <OpBtn sm variant="ghost" onClick={() => { uphold.reset(); setUpholding(o) }}>Trại phải đền</OpBtn>
              </div>
            ),
          },
        ]}
      />
      {upholding && (
        <OpConfirm title="Kết luận nhà đầu tư chưa nhận" sub={share(upholding)} confirmLabel="Yêu cầu trại đền" pending={uphold.isPending} error={uphold.error}
          onConfirm={() => uphold.mutate()} onClose={() => setUpholding(null)}>
          <p>Trại phải chuyển khoản đúng giá trị phần cua vào tài khoản Lô; quyết toán cộng khoản đó cho nhà đầu tư. Không đổi lại được.</p>
        </OpConfirm>
      )}
      {confirming && (
        <OpConfirm title="Xác nhận đã nhận cua" sub={share(confirming)} confirmLabel="Xác nhận đã nhận" pending={confirm.isPending} error={confirm.error}
          onConfirm={() => confirm.mutate()} onClose={() => setConfirming(null)}>
          <p>Chỉ xác nhận sau khi xem ảnh lúc giao và hỏi hai bên. Phần cua sẽ tính là nhà đầu tư đã nhận khi quyết toán.</p>
        </OpConfirm>
      )}
    </OpPanel>
  )
}

/** Một phần cua của nhà đầu tư đang đăng nhập. */
function MyShare({ o }: { o: DistributionResponse }) {
  const [dialog, setDialog] = useState<'time' | 'method' | 'not-received' | null>(null)
  const received = useSend<DistributionResponse>('post', api(o, 'received'), { success: 'Đã xác nhận nhận cua.' })
  const { plan } = o
  const close = () => setDialog(null)
  return (
    <OpPanel title={`Phần cua bạn được chia, Lô ${o.batchCode}`} action={stateOf(o)}>
      <p>
        Bạn nhận {o.crabs} con ({kg(o.kg)}), trị giá {formatVnd(o.value)} theo giá đã giảm. Phần đúng theo vốn của bạn là {formatVnd(o.targetValue)}.
        {o.value !== o.targetValue && ` Không cắt cua nên lệch ${formatVnd(Math.abs(o.value - o.targetValue))}; ${o.value > o.targetValue
          ? o.topUp ? 'bạn trả thêm phần tiền chia không đủ trừ' : 'khoản này được trừ vào tiền chia khi quyết toán' : 'khoản này được cộng vào tiền chia khi quyết toán'}.`}
      </p>
      <p><Receiving o={o} />{plan.method !== 'Delivery' && o.address && <span className="os-sub">Lấy tại trại: {o.address}</span>}</p>
      {o.status === 'Confirmed' && o.topUp && <TopUpBox order={o} />}
      {owesCompensation(o) && <OpNote tone="info">Đã xác nhận bạn chưa nhận được cua. Trại đền {formatVnd(plan.compensation ?? 0)}; khoản này được cộng vào tiền chia khi quyết toán.</OpNote>}
      {o.status === 'Completed' && !!plan.compensation && <OpNote tone="ok">Trại đã đền {formatVnd(plan.compensation)} cho phần cua bạn không nhận được. Khoản này được cộng vào tiền chia khi quyết toán.</OpNote>}
      {o.status === 'Confirmed' && plan.misses?.length === 1 && (
        <OpNote tone="danger">Trại đã tới lúc {formatDateTime(plan.misses[0].scheduledAt)} nhưng không có ai nhận. Lần hẹn tới vẫn không ai nhận thì bạn mất phần cua này và không được bồi hoàn.</OpNote>
      )}
      {o.status === 'Forfeited' && <OpNote tone="danger">Hai lần hẹn đều không có ai nhận nên bạn mất phần cua này. Giá trị vẫn tính là bạn đã nhận khi quyết toán.</OpNote>}
      {o.canReschedule && plan.rescheduleBy && (
        <p className="rd-muted">Bạn đổi giờ nhận được một lần trước {formatDateTime(plan.rescheduleBy)}. Không đổi thì cua giao theo giờ trại đã báo.</p>
      )}
      {o.canConfirmReceived && plan.receiveBy && <OpNote tone="info">Trại đã giao cua. Bấm Đã nhận, hoặc báo chưa nhận trước {formatDateTime(plan.receiveBy)}. Quá hạn thì tính là bạn đã nhận.</OpNote>}
      <Crabs o={o} />
      <Photos o={o} />
      {(o.canReschedule || o.canChooseMethod || o.canConfirmReceived || o.canReportNotReceived) && (
        <div className="op-formfoot">
          {o.canChooseMethod && <OpBtn variant="ghost" onClick={() => setDialog('method')}>Đổi cách nhận</OpBtn>}
          {o.canReschedule && <OpBtn variant="ghost" onClick={() => setDialog('time')}>Đổi giờ nhận</OpBtn>}
          {o.canReportNotReceived && <OpBtn variant="ghost" onClick={() => setDialog('not-received')}>Chưa nhận</OpBtn>}
          {o.canConfirmReceived && <OpBtn disabled={received.isPending} onClick={() => received.mutate()}>Đã nhận</OpBtn>}
        </div>
      )}
      {dialog === 'time' && <TimeDialog action={{ order: o, kind: 'reschedule' }} onClose={close} />}
      {dialog === 'method' && <MethodDialog order={o} onClose={close} />}
      {dialog === 'not-received' && <NotReceivedDialog order={o} onClose={close} />}
    </OpPanel>
  )
}

/** Nhà đầu tư: phần cua mình được chia (một Lô hoặc tất cả). */
export function MyDistributions({ batchCode }: { batchCode?: string }) {
  const list = useGet<DistributionResponse[]>('/api/me/distributions')
  return <>{(list.data ?? []).filter((o) => !batchCode || o.batchCode === batchCode).map((o) => <MyShare key={o.orderNo} o={o} />)}</>
}
