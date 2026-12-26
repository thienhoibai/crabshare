/* /investor/offtake/:code — Nhà đầu tư đặt mua trước (bao tiêu) theo quy cách ở Lô mình đã góp vốn, làm như một bước thanh toán ngắn (BR-087…092, BR-234):
   chọn quy cách và số lượng, chọn nơi nhận, xem tiền cọc, một nút. Chia nhiều đợt giao là tuỳ chọn, mặc định ẩn.
   GET /api/batches/{code}, GET /api/batches/{code}/availability, GET /api/me/sites, POST /api/preorders.
   Gửi xong, đơn được giữ trong thời gian giữ đơn để khách chuyển cọc qua VietQR; tiền về thì sang trang chi tiết đơn. */
import { useMemo, useState } from 'react'
import { useLocation, useNavigate, useParams } from 'react-router'
import { ArrowLeft, CheckCircle2, ChevronDown, MapPin, Minus, Plus, ShoppingBag } from '../../shared/ui/icons'
import type {
  AvailabilityResponse, DeliveryAreaResponse, ExploreBatchResponse, PartySiteResponse, PreorderLineRequest, PreorderRequest, PreorderResponse,
  SpecAvailability,
} from '../../shared/api/api.gen'
import {
  ErrorNote, FormErrors, Field, Input, Money, NumberInput, OpAside, OpBack, OpBtn, OpDl, OpEmpty, OpError, OpHeading, OpLoading, OpModal, OpNote, OpPanel, PageTransition, Select,
  formatDateTime, formatVnd, label, toast, useGet, useSend,
} from '../../shared/ui/console'
import { deliveryPolicy, LONG_DISTANCE_FROM_KM } from '../../shared/lib/delivery'
import { preorderRemaining, preorderUnavailable } from '../public/batchView'
import { usePortfolio } from './investorShared'
import { fmtKm, orderHref } from '../customer/customerData'
import { PayBox } from '../customer/PayBox'
import { SiteForm } from '../customer/SiteForm'
import { TrancheEditor, earliestDeliveryDate, splitProblem, startSplit, toTrancheRequests, type SplitLine, type TrancheDraft } from '../customer/TrancheEditor'
import { shortCode } from '../../shared/lib/shortCode'
import { lotLabel } from '../../shared/lots/lots'

/** Tính một dòng theo số con quy đổi và đơn giá kg (BR-087, BR-092). */
function calc(spec: SpecAvailability, crabs: number) {
  const grams = crabs * spec.conversionWeightG
  return { spec, mode: 'ByCount' as const, qty: crabs, crabs, value: Math.round((grams * spec.pricePerKg) / 1000) }
}

export default function OfftakeOrderPage() {
  const { code = '' } = useParams()
  const navigate = useNavigate()
  const path = `/api/batches/${encodeURIComponent(code)}`
  const batch = useGet<ExploreBatchResponse>(path)
  const availability = useGet<AvailabilityResponse>(`${path}/availability`)
  const portfolio = usePortfolio()
  const notInvested = portfolio.isSuccess && !portfolio.data.items.some((i) => i.batch.code === code && i.confirmedAmount > 0)
  const sites = useGet<PartySiteResponse[]>('/api/me/sites', { siteType: 'DeliveryAddress' })

  const replacement = useLocation().state?.replacement as { siteId: number; tranche: PreorderResponse['tranches'][number] } | undefined
  const initialLines = replacement?.tranche.lines ?? []
  const [draft, setDraft] = useState<Record<string, number | null>>(() => Object.fromEntries(initialLines.map(l => [l.specCode, l.qtyCrabs ?? l.convertedCrabs])))
  const [contacts, setContacts] = useState<Record<number, { name?: string; phone?: string; backup?: string }>>({})
  const [siteId, setSiteId] = useState<number | null>(replacement?.siteId ?? null)
  const [editingSite, setEditingSite] = useState<PartySiteResponse | 'new' | null>(null)
  const [split, setSplit] = useState<TrancheDraft[] | null>(() => replacement ? [{
    dueDate: replacement.tranche.dueDate, receiveTime: replacement.tranche.promisedAt ? new Date(Date.parse(replacement.tranche.promisedAt) + 7 * 3600000).toISOString().slice(11, 16) : undefined,
    qty: Object.fromEntries(initialLines.map(l => [l.specCode, l.qtyCrabs ?? l.convertedCrabs])),
  }] : null)
  const [editingSplit, setEditingSplit] = useState<TrancheDraft[] | null>(null)
  const [acknowledgedDestination, setAcknowledgedDestination] = useState<string | null>(null)
  const [confirmingRisk, setConfirmingRisk] = useState(false)
  const [created, setCreated] = useState<PreorderResponse | null>(null)

  const addresses = sites.data ?? []
  const chosen = siteId === null ? addresses.find((s) => s.isDefault) ?? addresses[0] : addresses.find((s) => s.siteId === siteId)
  const contact = chosen ? contacts[chosen.siteId] : undefined
  const name = contact?.name ?? chosen?.contactName ?? chosen?.name ?? ''
  const phone = contact?.phone ?? chosen?.contactPhone ?? ''
  const backup = contact?.backup ?? ''
  const validPhone = (value: string) => /^(?:0|\+84)[1-9][0-9]{8,9}$/.test(value.replace(/[ ().-]/g, ''))
  function editContact(key: 'name' | 'phone' | 'backup', value: string) {
    if (chosen) setContacts(old => ({ ...old, [chosen.siteId]: { ...old[chosen.siteId], [key]: value } }))
  }
  const missingCoordinates = !!chosen && (!chosen.deliveryPinConfirmed || chosen.latitude == null || chosen.longitude == null)
  const area = useGet<DeliveryAreaResponse>(`${path}/delivery-area`, chosen ? { siteId: chosen.siteId } : undefined)

  const create = useSend<PreorderResponse, PreorderRequest>('post', '/api/preorders', {
    quietError: true,
    onSuccess: (order) => { if (order.deposit) setCreated(order); else navigate(orderHref(order.orderNo)) },
  })

  const specs = availability.data?.specs
  const lines = useMemo(() => (specs ?? []).map((s) => calc(s, draft[s.specCode] ?? 0)).filter((l) => l.crabs > 0), [specs, draft])

  if (batch.isPending || availability.isPending) return <OpLoading />
  if (batch.isError) return <OpError error={batch.error} onRetry={() => void batch.refetch()} />
  if (availability.isError) return <OpError error={availability.error} onRetry={() => void availability.refetch()} />

  const b = batch.data
  const a = availability.data
  const lotHref = `/investor/portfolio/${encodeURIComponent(code)}?tab=offtake`
  const back = <OpBack href={lotHref}><ArrowLeft size={16} /> Về {lotLabel(b.title)}</OpBack>
  const mine = portfolio.data?.items.find((i) => i.batch.code === code)?.confirmedAmount

  if (created?.deposit) {
    const d = created.deposit
    return (
      <PageTransition key="deposit">
        <OpHeading crumb={back} eyebrow={`Đơn ${shortCode(created.orderNo)}`} title="Chuyển cọc để giữ đơn" description={`Giữ đơn tới ${formatDateTime(created.holdExpiresAt)}.`} />
        <div className="op-split">
          <div>
            <OpPanel>
              <PayBox
                start={{ ...d, accountNo: d.batchAccountNo, batchCode: created.batchCode }}
                onPaid={() => { toast('Đã nhận tiền cọc.'); navigate(orderHref(created.orderNo)) }}
              />
            </OpPanel>
          </div>
          <OpAside className="customer-deposit-summary">
            <OpDl items={[
              { label: 'Giao tới', value: created.deliveryAddress },
              { label: 'Số lượng', value: `${created.convertedCrabs} con` },
              { label: 'Tổng tạm tính', value: formatVnd(created.estimatedValue) },
              { label: `Tiền cọc ${created.depositRatePct}%`, value: formatVnd(created.depositAmount), total: true },
            ]} />
            <a className="rd-btn rd-btn--ghost rd-btn--block" href={orderHref(created.orderNo)}>Xem đơn</a>
          </OpAside>
        </div>
      </PageTransition>
    )
  }

  const splitLines: SplitLine[] = lines.map((l) => ({ specCode: l.spec.specCode, specName: l.spec.specName, pricePerKg: l.spec.pricePerKg, conversionWeightG: l.spec.conversionWeightG, mode: l.mode, qty: l.qty }))
  const minDate = earliestDeliveryDate(a.earliestDeliveryDate ?? b.expectedReceiptDate)
  const editingSplitError = editingSplit ? splitProblem(splitLines, editingSplit, minDate) : null
  const splitErr = split ? splitProblem(splitLines, split, minDate) : null
  const totalCrabs = lines.reduce((sum, l) => sum + l.crabs, 0)
  const totalValue = lines.reduce((sum, l) => sum + l.value, 0)
  const deposit = Math.round((totalValue * a.depositRatePct) / 100)
  const reqLines: PreorderLineRequest[] = lines.map((l) => ({ specCode: l.spec.specCode, mode: 'ByCount', qtyCrabs: l.crabs }))
  const reqTranches = split ? toTrancheRequests(splitLines, split) : null
  const distanceKm = area.data?.distanceKm
  const radiusKm = area.data?.deliveryRadiusKm
  const overLimit = !!area.data?.exceedsDeliveryLimit
  const isLongDistance = !!area.data?.longDistance
  let distanceText = distanceKm == null ? '' : fmtKm(distanceKm)
  if (!isLongDistance && distanceKm === LONG_DISTANCE_FROM_KM) distanceText = `khoảng ${fmtKm(LONG_DISTANCE_FROM_KM)}`
  const needsPin = missingCoordinates || (area.isSuccess && distanceKm == null)
  const destinationKey = chosen
    ? JSON.stringify([code, chosen.siteId, chosen.fullAddress, chosen.latitude, chosen.longitude, area.data?.dispatchLatitude, area.data?.dispatchLongitude])
    : null
  const riskAccepted = destinationKey != null && acknowledgedDestination === destinationKey

  const remaining = preorderRemaining(a)
  const over = lines.find((l) => l.crabs > l.spec.remaining)
  const baseProblem = lines.length === 0 ? 'Nhập số lượng cho ít nhất một quy cách.'
    : splitErr ? splitErr
      : over ? `${over.spec.specName} chỉ còn ${over.spec.remaining} con.`
        : totalCrabs > a.remainingCrabs ? `Lô chỉ còn đặt được ${a.remainingCrabs} con.`
          : totalCrabs < a.minOrderCrabs ? `Đơn tối thiểu ${a.minOrderCrabs} con, hiện có ${totalCrabs} con.`
            : !chosen ? 'Chọn hoặc thêm nơi nhận hàng.'
              : overLimit ? `Hãy chọn địa chỉ nhận trong bán kính giao ${radiusKm != null ? fmtKm(radiusKm) : ''} của Lô.`
                : needsPin ? 'Xác nhận ghim điểm nhận trước khi đặt.'
                  : area.isPending ? 'Đang kiểm tra phạm vi giao hàng.'
                    : area.isError ? 'Chưa kiểm tra được phạm vi giao hàng. Vui lòng thử lại.' : null
  const problem = baseProblem
    ?? (!name.trim() || !validPhone(phone) || (backup.trim() && !validPhone(backup)) ? 'Kiểm tra tên và số liên hệ khi giao.' : null)

  // Giao xa hơn 50 km: hỏi cam kết trong modal trước khi giữ đơn (quyết định 05/12/2026).
  const submit = (acceptRisk = riskAccepted) => {
    if (problem || !chosen) return
    if (isLongDistance && !acceptRisk) { setConfirmingRisk(true); return }
    create.mutate({
      batchCode: a.batchCode,
      recipientName: name.trim(),
      recipientPhone: phone.trim(),
      backupRecipientPhone: backup.trim() || undefined,
      deliverySiteId: chosen.siteId,
      lines: reqLines,
      tranches: reqTranches,
      ...(isLongDistance ? { acceptFreshnessRisk: acceptRisk } : {}),
    }, { onError: () => { void area.refetch() } })
  }

  // Đổi số lượng thì bản chia đợt cũ không còn khớp: quay về giao một đợt.
  const setLine = (specCode: string, crabs: number | null) => {
    setDraft((prev) => ({ ...prev, [specCode]: crabs }))
    setSplit(null)
  }

  const unavailable = notInvested ? 'Góp vốn vào Lô này trước, rồi bạn mới bao tiêu được cua của Lô.' : preorderUnavailable(a)
  if (unavailable) {
    return (
      <>
        <OpHeading crumb={back} eyebrow={label('crabType', b.crabType)} title="Đặt bao tiêu" description={b.title} />
        <OpPanel>
          <OpEmpty title={unavailable}>
            <a className="rd-btn rd-btn--primary" href="/investor/portfolio">Xem Lô tôi đã góp</a>
          </OpEmpty>
        </OpPanel>
      </>
    )
  }

  return (
    <>
      <OpHeading crumb={back} eyebrow={label('crabType', b.crabType)} title="Đặt bao tiêu" description={`${b.title}${mine ? ` · Bạn đã góp ${formatVnd(mine)} vào Lô này. Bao tiêu là tuỳ chọn.` : ''}`} />

      <FormErrors error={create.error}>
      <div className="op-split customer-checkout">
        <div>
          <OpPanel title="Quy cách và số lượng" lead={`Đơn tối thiểu ${a.minOrderCrabs} con. Tiền hàng tính theo kg thực tế khi nhận cua.`}>
            <div className="customer-lot-quota" aria-live="polite">
              <span>Lô còn tối đa <b>{remaining} con</b></span>
              <span>Đã chọn <b>{totalCrabs}/{remaining} con</b>{remaining > totalCrabs ? ` (còn chọn thêm ${remaining - totalCrabs} con)` : ' (đã đủ giới hạn Lô)'}</span>
            </div>
            <div className="customer-order-lines">
              {a.specs.map((spec) => {
                const currentCrabs = draft[spec.specCode] ?? 0
                const otherSelected = totalCrabs - currentCrabs
                const maxForSpec = Math.max(0, Math.min(spec.remaining, remaining - otherSelected))
                const canAdd = Math.max(0, maxForSpec - currentCrabs)
                const soldOut = spec.remaining === 0
                const estimate = lines.find((line) => line.spec.specCode === spec.specCode)
                const stockText = soldOut
                  ? 'Đã hết'
                  : totalCrabs === 0
                    ? `Tối đa ${spec.remaining} con`
                    : canAdd > 0
                      ? (currentCrabs > 0 ? `Tối đa ${maxForSpec} con` : `Còn chọn thêm ${canAdd} con`)
                      : currentCrabs >= spec.remaining ? 'Đã chọn tối đa' : 'Đã đạt giới hạn Lô'
                return (
                  <div className="customer-order-line" key={spec.specCode} role="group" aria-label={spec.specName}>
                    <div className="customer-order-line__details">
                      <h3>{spec.specName}</h3>
                      <p>{formatVnd(spec.pricePerKg)} / kg · Khoảng {spec.conversionWeightG} g/con · {stockText}</p>
                    </div>
                    <div className="customer-order-line__fields">
                      <label>
                        <span>Số lượng</span>
                        <div className="customer-qty-stepper">
                          <button
                            type="button"
                            className="customer-qty-stepper__btn"
                            aria-label={`Giảm số con ${spec.specName}`}
                            disabled={soldOut || currentCrabs <= 0}
                            onClick={() => setLine(spec.specCode, currentCrabs > 1 ? currentCrabs - 1 : null)}
                          ><Minus size={16} aria-hidden="true" /></button>
                          <NumberInput
                            key="con"
                            aria-label={`Số con ${spec.specName}`}
                            value={draft[spec.specCode] ?? null}
                            max={maxForSpec}
                            disabled={soldOut || (maxForSpec === 0 && currentCrabs === 0)}
                            onChange={(crabs) => setLine(spec.specCode, crabs && crabs > 0 ? Math.min(crabs, maxForSpec) : null)}
                          />
                          <button
                            type="button"
                            className="customer-qty-stepper__btn"
                            aria-label={`Tăng số con ${spec.specName}`}
                            disabled={soldOut || currentCrabs >= maxForSpec}
                            onClick={() => setLine(spec.specCode, Math.min(maxForSpec, currentCrabs + 1))}
                          ><Plus size={16} aria-hidden="true" /></button>
                          <span className="customer-qty-stepper__unit">con</span>
                        </div>
                      </label>
                    </div>
                    <div className="customer-order-line__estimate">
                      <div>
                        <span>Tạm tính</span>
                        {estimate && <small>{estimate.crabs} con</small>}
                      </div>
                      {estimate ? <strong><Money value={estimate.value} /></strong> : <span>Chưa chọn</span>}
                    </div>
                  </div>
                )
              })}
            </div>
          </OpPanel>

        </div>

        <OpAside className="customer-order-summary">
          <b className="rd-h3">Đơn của bạn</b>
          <div className="customer-checkout-address">
            <div className="customer-address-heading">
              <label className="op-label" htmlFor="checkout-delivery-site">Địa chỉ nhận hàng</label>
              <button type="button" onClick={() => setEditingSite('new')}><Plus size={14} aria-hidden="true" /> Thêm địa chỉ</button>
            </div>
            {sites.isPending ? <OpLoading /> : sites.isError ? <OpError error={sites.error} onRetry={() => void sites.refetch()} /> :
              addresses.length > 0 ? (
                <>
                  <Select sm id="checkout-delivery-site" aria-describedby={chosen ? 'checkout-site-address' : undefined}
                    value={chosen?.siteId ?? ''} onChange={e => {
                      setSiteId(Number(e.target.value))
                      setAcknowledgedDestination(null)
                    }}>
                    {!chosen && <option value="">Chọn địa chỉ nhận hàng</option>}
                    {addresses.map(s => <option key={s.siteId} value={s.siteId}>
                      {s.name}{s.isDefault ? ' (mặc định)' : ''}{addresses.some(other => other.siteId !== s.siteId && other.name === s.name) ? ` — ${s.fullAddress}` : ''}
                    </option>)}
                  </Select>
                  {chosen && <p className="rd-muted" id="checkout-site-address">{chosen.fullAddress}</p>}
                </>
              ) : <p>Chưa có địa chỉ nhận hàng.</p>}
            {chosen && <details key={chosen.siteId} className="customer-dispatch">
              <summary>Số liên hệ khi giao · {name} · {phone || 'Chưa có số chính'}</summary>

              <Field name="recipientName" label="Tên người nhận"><Input value={name} maxLength={100} onChange={e => editContact('name', e.target.value)} /></Field>
              <Field name="recipientPhone" label="Số liên hệ khi giao"><Input type="tel" value={phone} onChange={e => editContact('phone', e.target.value)} /></Field>
              <Field name="backupRecipientPhone" label="Số dự phòng (tùy chọn)"><Input type="tel" value={backup} onChange={e => editContact('backup', e.target.value)} /></Field>
            </details>}
            <details className="customer-dispatch">
              <summary><MapPin size={16} aria-hidden="true" /><span>Giao từ <b>{area.data?.dispatchSiteName || b.publicFarm?.name || b.executorName}</b></span><ChevronDown size={16} aria-hidden="true" /></summary>
              <div>
                <p>{b.title}{area.data?.dispatchAddress && <> · {area.data.dispatchAddress}</>}</p>
                {area.data?.dispatchLatitude != null && area.data.dispatchLongitude != null && (
                  <a href={`https://www.google.com/maps/search/?api=1&query=${area.data.dispatchLatitude}%2C${area.data.dispatchLongitude}`}
                    target="_blank" rel="noreferrer">Xem điểm xuất hàng trên bản đồ</a>
                )}
                <p>{deliveryPolicy} Khoảng cách tính theo bán kính từ trại tới nơi nhận.</p>
              </div>
            </details>
            {chosen && <div className="customer-delivery-area" aria-live="polite" aria-atomic="true">
              {needsPin
                ? <><p>Cần ghim địa chỉ nhận trên bản đồ để đo khoảng cách.</p>
                  <OpBtn variant="ghost" sm onClick={() => setEditingSite(chosen)}>Bổ sung vị trí cho {chosen.name}</OpBtn></>
                : area.isError ? <OpError error={area.error} onRetry={() => void area.refetch()} />
                : area.isPending ? <small>Đang tính khoảng cách đến điểm nhận…</small>
                : distanceKm != null && <>
                  <p className="customer-delivery-distance">
                    <span>Cách trại <b>{distanceText}</b></span>
                    {!isLongDistance && !overLimit &&
                      <span className="customer-delivery-ok"><CheckCircle2 size={14} aria-hidden="true" /> Giao tiêu chuẩn</span>}
                  </p>
                  {overLimit ? <OpNote tone="danger">
                    <strong>Ngoài bán kính giao {radiusKm != null ? fmtKm(radiusKm) : ''} của Lô</strong>
                    <p>Chọn điểm nhận trong bán kính để đặt hàng.</p>
                  </OpNote> : isLongDistance && <OpNote tone="danger">
                    <strong>Giao xa hơn {LONG_DISTANCE_FROM_KM} km</strong>
                    <p>{riskAccepted ? 'Đã xác nhận cam kết giao xa.' : 'Cua có thể yếu đi khi vận chuyển xa. Bạn sẽ xác nhận cam kết trước khi đặt.'}</p>
                  </OpNote>}
                </>}
            </div>}
          </div>
          {totalCrabs > 0 && remaining > totalCrabs && remaining - totalCrabs < a.minOrderCrabs &&
            <details className="customer-dispatch">
              <summary>Lô còn {remaining - totalCrabs} con sau đơn này. Xem quy cách</summary>
              {a.specs.map(spec => {
                const selected = lines.find(line => line.spec.specCode === spec.specCode)?.crabs ?? 0
                const left = Math.min(remaining - totalCrabs, spec.remaining - selected)
                return left > 0 && <p key={spec.specCode}>{spec.specName} · tối đa {left} con</p>
              })}
            </details>}
          <section className="customer-delivery-schedule" aria-labelledby="checkout-schedule-title">
            <h2 id="checkout-schedule-title">Lịch và điều kiện giao</h2>
            <p className="rd-muted">{split ? (split.length === 1 ? `Hẹn nhận ${split[0].receiveTime ?? '10:00'} · ${split[0].dueDate}` : `${split.length} đợt cùng giao tới địa chỉ đã chọn.`) : 'Giao một đợt lúc 10:00 (giờ Việt Nam) tới địa chỉ đã chọn.'}</p>
            {lines.length > 0 && (
              <div className="op-inline">
                {!split && <OpBtn variant="ghost" sm onClick={() => setEditingSplit([{ dueDate: minDate, receiveTime: '10:00',
                  qty: Object.fromEntries(splitLines.map(l => [l.specCode,l.qty])) }])}>Chọn ngày, giờ nhận</OpBtn>}
                <OpBtn variant="ghost" sm onClick={() => setEditingSplit(split ?? startSplit(splitLines, minDate))}>
                  {split ? 'Sửa lịch giao' : 'Chia nhiều đợt giao'}
                </OpBtn>
                {split && <OpBtn variant="ghost" sm onClick={() => setSplit(null)}>Giao một đợt</OpBtn>}
              </div>
            )}
          </section>
          <OpDl items={[
            { label: 'Số lượng', value: `${totalCrabs} con` },
            { label: 'Tổng tạm tính', value: formatVnd(totalValue) },
            { label: `Tiền cọc ${a.depositRatePct}%`, value: formatVnd(deposit), total: true },
          ]} />
          {create.isError ? <ErrorNote error={create.error} />
            : problem && lines.length > 0 ? <p className="op-danger" style={{ fontSize: 14 }}>{problem}</p> : null}
          <OpBtn full onClick={() => submit()} disabled={!!problem || create.isPending}><ShoppingBag size={17} /> {create.isPending ? 'Đang gửi…' : 'Đặt bao tiêu'}</OpBtn>
          {!overLimit && <small className="rd-muted">Đơn được giữ {a.holdMinutes} phút để chuyển cọc. Cọc không tính vào vốn góp. {b.status === 'Funding' ? 'Huỷ trước khi Lô mở thì được hoàn đủ cọc, sau đó mất cọc.' : 'Lô đã mở nên huỷ đơn là mất cọc.'}</small>}
        </OpAside>
      </div>
      </FormErrors>

      {confirmingRisk && area.data && (
        <OpModal title="Cam kết khi giao xa" onClose={() => setConfirmingRisk(false)}>
          <p>Điểm nhận cách điểm xuất hàng <b>{distanceText}</b>, xa hơn {LONG_DISTANCE_FROM_KM} km.</p>
          <OpNote tone="danger">{area.data.commitment}</OpNote>
          <p className="rd-muted">Giá đã gồm giao tận nơi, không có phụ phí giao. Tiền hàng tính theo kg cân khi bạn nhận.</p>
          <div className="op-modal__foot">
            <OpBtn variant="ghost" onClick={() => setConfirmingRisk(false)}>Quay lại</OpBtn>
            <OpBtn disabled={create.isPending} onClick={() => {
              setAcknowledgedDestination(destinationKey)
              setConfirmingRisk(false)
              submit(true)
            }}>Tôi đồng ý và đặt bao tiêu</OpBtn>
          </div>
        </OpModal>
      )}
      {editingSplit && (
        <OpModal title="Chia đợt giao" onClose={() => setEditingSplit(null)} wide>
          <TrancheEditor lines={splitLines} value={editingSplit} onChange={setEditingSplit} minDate={minDate} />
          {editingSplitError && <p className="op-danger" role="status">{editingSplitError}</p>}
          <div className="op-modal__foot">
            <OpBtn variant="ghost" onClick={() => setEditingSplit(null)}>Huỷ</OpBtn>
            <OpBtn disabled={!!editingSplitError} onClick={() => { setSplit(editingSplit); setEditingSplit(null) }}>Lưu lịch giao</OpBtn>
          </div>
        </OpModal>
      )}
      {editingSite && (
        <OpModal title={editingSite === 'new' ? 'Thêm địa điểm nhận hàng' : `Sửa ${editingSite.name}`} onClose={() => setEditingSite(null)} wide>
          <SiteForm site={editingSite === 'new' ? undefined : editingSite} onCancel={() => setEditingSite(null)}
            onDone={(site) => { setSiteId(site.siteId); setAcknowledgedDestination(null); setEditingSite(null) }} />
        </OpModal>
      )}
    </>
  )
}
