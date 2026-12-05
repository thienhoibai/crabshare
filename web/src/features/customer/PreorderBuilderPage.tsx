/* /khach/dat-truoc/:code — Đặt trước theo quy cách ở một Lô, làm như một bước thanh toán ngắn (BR-087…092, BR-234):
   chọn quy cách và số lượng, chọn nơi nhận, xem tiền cọc, một nút. Chia nhiều đợt giao là tuỳ chọn, mặc định ẩn.
   GET /api/batches/{code}, GET /api/batches/{code}/availability, GET /api/me/sites, POST /api/preorders.
   Gửi xong, đơn được giữ trong thời gian giữ đơn để khách chuyển cọc qua VietQR; tiền về thì sang trang chi tiết đơn. */
import { useEffect, useMemo, useState } from 'react'
import { useAuthStore } from '../../shared/auth/authStore'
import { useLocation, useNavigate, useParams } from 'react-router'
import { ArrowLeft, CheckCircle2, ChevronDown, MapPin, Plus, ShoppingBag } from 'lucide-react'
import type {
  AvailabilityResponse, DeliveryAreaResponse, DeliveryQuoteResponse, ExploreBatchResponse, PartySiteResponse, PreorderLineRequest, PreorderRequest, PreorderResponse,
  SpecAvailability, TrancheRequest,
} from '../../shared/api/api.gen'
import {
  DecimalInput, Field, options, Money, NumberInput, OpAside, OpBack, OpBtn, OpDl, OpEmpty, OpError, OpHeading, OpLoading, OpModal, OpNote, OpPanel, Select,
  errorMessage, formatDateTime, formatVnd, label, toast, useGet, useSend,
} from '../../shared/ui/console'
import { deliveryPolicy, MAX_DELIVERY_KM, QUOTE_FROM_KM } from '../../shared/lib/delivery'
import { preorderUnavailable } from '../public/batchView'
import { fmtKg, fmtKm, orderHref } from './customerData'
import { PayBox } from './PayBox'
import { SiteForm } from './SiteForm'
import { TrancheEditor, earliestDeliveryDate, splitProblem, startSplit, toTrancheRequests, type SplitLine, type TrancheDraft } from './TrancheEditor'

type Mode = 'ByCount' | 'ByKg'
type Draft = { mode: Mode; crabs: number | null; kg: number | null }
const EMPTY: Draft = { mode: 'ByCount', crabs: null, kg: null }

/** Tính một dòng đúng như máy chủ (BR-087, BR-092): kg quy ra số con thì làm tròn lên; số con quy ra kg theo khối lượng quy đổi. */
function calc(spec: SpecAvailability, d: Draft) {
  const grams = d.mode === 'ByKg' ? Math.round((d.kg ?? 0) * 1000) : (d.crabs ?? 0) * spec.conversionWeightG
  const crabs = d.mode === 'ByKg' ? Math.ceil(grams / spec.conversionWeightG) : d.crabs ?? 0
  return { spec, mode: d.mode, qty: d.mode === 'ByKg' ? grams / 1000 : crabs, crabs, kg: grams / 1000, value: Math.round((grams * spec.pricePerKg) / 1000) }
}

function sameDraft(
  q: DeliveryQuoteResponse,
  site: PartySiteResponse,
  reqLines: PreorderLineRequest[],
  reqTranches: TrancheRequest[] | null,
) {
  if (q.deliverySiteId !== site.siteId || q.deliveryAddress !== site.fullAddress || q.latitude !== site.latitude || q.longitude !== site.longitude) return false
  const ql = [...q.lines].sort((a, b) => a.specCode.localeCompare(b.specCode))
  const rl = [...reqLines].sort((a, b) => a.specCode.localeCompare(b.specCode))
  if (ql.length !== rl.length) return false
  for (let i = 0; i < ql.length; i++) {
    if (ql[i].specCode !== rl[i].specCode || ql[i].mode !== rl[i].mode || (ql[i].qtyCrabs ?? null) !== (rl[i].qtyCrabs ?? null) || (ql[i].qtyKg ?? null) !== (rl[i].qtyKg ?? null) || (ql[i].minGrade ?? null) !== (rl[i].minGrade ?? null)) {
      return false
    }
  }
  if (!reqTranches) return q.tranches.length === 1
  const qt = [...q.tranches].sort((a, b) => (a.seq ?? 0) - (b.seq ?? 0))
  const rt = [...reqTranches].sort((a, b) => (a.seq ?? 0) - (b.seq ?? 0))
  if (qt.length !== rt.length) return false
  for (let i = 0; i < qt.length; i++) {
    if (qt[i].seq !== rt[i].seq || qt[i].dueDate !== rt[i].dueDate || (qt[i].receiveTime ?? '10:00').slice(0,5) !== (rt[i].receiveTime ?? '10:00').slice(0,5)) return false
    const qtl = [...qt[i].lines].sort((a, b) => a.specCode.localeCompare(b.specCode))
    const rtl = [...rt[i].lines].sort((a, b) => a.specCode.localeCompare(b.specCode))
    if (qtl.length !== rtl.length) return false
    for (let j = 0; j < qtl.length; j++) {
      if (qtl[j].specCode !== rtl[j].specCode || (qtl[j].qtyCrabs ?? null) !== (rtl[j].qtyCrabs ?? null) || (qtl[j].qtyKg ?? null) !== (rtl[j].qtyKg ?? null)) {
        return false
      }
    }
  }
  return true
}

export default function PreorderBuilderPage() {
  const { code = '' } = useParams()
  const navigate = useNavigate()
  const path = `/api/batches/${encodeURIComponent(code)}`
  const batch = useGet<ExploreBatchResponse>(path)
  const availability = useGet<AvailabilityResponse>(`${path}/availability`)
  const sites = useGet<PartySiteResponse[]>('/api/me/sites', { siteType: 'DeliveryAddress' })

  const replacement = useLocation().state?.replacement as { siteId: number; tranche: PreorderResponse['tranches'][number] } | undefined
  const userId = useAuthStore(s => s.user?.userId)
  const draftKey = `checkout:tariff:${userId}:${code}`
  const saved = useMemo(() => {
    try { return JSON.parse(sessionStorage.getItem(draftKey) ?? 'null') as { draft: Record<string,Draft>; split: TrancheDraft[] | null; siteId: number } | null }
    catch { return null }
  }, [draftKey])
  const initialLines = replacement?.tranche.lines ?? []
  const [draft, setDraft] = useState<Record<string, Draft>>(() => !replacement && saved ? saved.draft : Object.fromEntries(initialLines.map(l => [l.specCode,
    { mode: l.qtyKg != null ? 'ByKg' : 'ByCount', kg: l.qtyKg, crabs: l.qtyCrabs }])))
  const [customerType, setCustomerType] = useState('')
  const [contacts, setContacts] = useState<Record<number, { name?: string; phone?: string; backup?: string }>>({})
  const [siteId, setSiteId] = useState<number | null>(replacement?.siteId ?? saved?.siteId ?? null)
  const [editingSite, setEditingSite] = useState<PartySiteResponse | 'new' | null>(null)
  const [split, setSplit] = useState<TrancheDraft[] | null>(() => replacement ? [{
    dueDate: replacement.tranche.dueDate, receiveTime: replacement.tranche.promisedAt ? new Date(Date.parse(replacement.tranche.promisedAt) + 7 * 3600000).toISOString().slice(11,16) : undefined,
    qty: Object.fromEntries(initialLines.map(l => [l.specCode, l.qtyKg ?? l.qtyCrabs])) }] : saved?.split ?? null)
  const [editingSplit, setEditingSplit] = useState<TrancheDraft[] | null>(null)
  const [acknowledgedDestination, setAcknowledgedDestination] = useState<string | null>(null)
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
  useEffect(() => {
    if (area.data?.tariffUnavailable && chosen)
      sessionStorage.setItem(draftKey, JSON.stringify({ draft, split, siteId: chosen.siteId }))
  }, [area.data?.tariffUnavailable, chosen, draftKey, draft, split])
  const quotes = useGet<DeliveryQuoteResponse[]>('/api/preorders/delivery-quotes', { batchCode: code }, {
    enabled: area.data?.requiresDeliveryQuote === true,
    refetchInterval: query => query.state.data?.some(q => q.status === 'Requested' || q.status === 'Offered') ? 10_000 : false,
  })

  const create = useSend<PreorderResponse, PreorderRequest>('post', '/api/preorders', {
    quietError: true,
    onSuccess: (order) => { sessionStorage.removeItem(draftKey); if (order.deposit) setCreated(order); else navigate(orderHref(order.orderNo)) },
  })
  const requestQuote = useSend<DeliveryQuoteResponse, PreorderRequest>('post', '/api/preorders/delivery-quotes', {
    success: 'Đã gửi yêu cầu điều kiện và phụ phí giao xa cho người nuôi.',
    quietError: true,
    onSuccess: () => { void quotes.refetch() },
  })

  const specs = availability.data?.specs
  const lines = useMemo(() => (specs ?? []).map((s) => calc(s, draft[s.specCode] ?? EMPTY)).filter((l) => l.crabs > 0), [specs, draft])

  if (batch.isPending || availability.isPending) return <OpLoading />
  if (batch.isError) return <OpError error={batch.error} onRetry={() => void batch.refetch()} />
  if (availability.isError) return <OpError error={availability.error} onRetry={() => void availability.refetch()} />

  const b = batch.data
  const a = availability.data
  const back = <OpBack href={`/khach/lo/${encodeURIComponent(code)}`}><ArrowLeft size={16} /> Lô {code}</OpBack>

  if (created?.deposit) {
    const d = created.deposit
    return (
      <>
        <OpHeading crumb={back} eyebrow={`Đơn ${created.orderNo}`} title="Chuyển cọc để giữ đơn" description={`Giữ đơn tới ${formatDateTime(created.holdExpiresAt)}.`} />
        <div className="op-split">
          <div>
            <OpPanel>
              <PayBox
                start={{ ...d, accountNo: d.batchAccountNo, batchCode: created.batchCode }}
                onPaid={() => { toast('Đã nhận tiền cọc.'); navigate(orderHref(created.orderNo)) }}
              />
            </OpPanel>
          </div>
          <OpAside>
            <OpDl items={[
              { label: 'Giao tới', value: created.deliveryAddress },
              { label: 'Số lượng', value: `${created.convertedCrabs} con` },
              { label: 'Giá trị ước tính', value: formatVnd(created.estimatedValue) },
              { label: `Tiền cọc ${created.depositRatePct}%`, value: formatVnd(created.depositAmount), total: true },
            ]} />
            <a className="rd-btn rd-btn--ghost rd-btn--block" href={orderHref(created.orderNo)}>Xem đơn</a>
          </OpAside>
        </div>
      </>
    )
  }

  const splitLines: SplitLine[] = lines.map((l) => ({ specCode: l.spec.specCode, specName: l.spec.specName, mode: l.mode, qty: l.qty }))
  const minDate = earliestDeliveryDate(a.earliestDeliveryDate ?? b.expectedReceiptDate)
  const editingSplitError = editingSplit ? splitProblem(splitLines, editingSplit, minDate) : null
  const splitErr = split ? splitProblem(splitLines, split, minDate) : null
  const effectiveLines = lines.map((line) => {
    if (!split || line.mode !== 'ByKg') return line
    const crabs = split.reduce((sum, tranche) => {
      const qtyKg = tranche.qty[line.spec.specCode] ?? 0
      return qtyKg > 0 ? sum + Math.ceil(Math.round(qtyKg * 1000) / line.spec.conversionWeightG) : sum
    }, 0)
    return crabs > 0 ? { ...line, crabs } : line
  })
  const totalCrabs = effectiveLines.reduce((sum, l) => sum + l.crabs, 0)
  const totalKg = lines.reduce((sum, l) => sum + l.kg, 0)
  const totalValue = lines.reduce((sum, l) => sum + l.value, 0)
  const deposit = Math.round((totalValue * a.depositRatePct) / 100)
  const reqLines: PreorderLineRequest[] = lines.map((l) => (l.mode === 'ByKg'
    ? { specCode: l.spec.specCode, mode: l.mode, qtyKg: l.kg }
    : { specCode: l.spec.specCode, mode: l.mode, qtyCrabs: l.crabs }))
  const reqTranches = split ? toTrancheRequests(splitLines, split) : null
  const distanceKm = area.data?.distanceKm
  const overLimit = area.data?.exceedsDeliveryLimit || (distanceKm != null && distanceKm > MAX_DELIVERY_KM)
  const requiresQuote = !!area.data?.requiresDeliveryQuote
  const feePerTranche = area.data?.feePerTranche
  const trancheCount = split?.length ?? 1
  const automaticFee = feePerTranche == null || area.data?.tariffUnavailable ? null : feePerTranche * trancheCount
  const isLongDistance = area.data?.outsideRadius ?? (distanceKm != null && distanceKm >= QUOTE_FROM_KM)
  let distanceText = distanceKm == null ? '' : fmtKm(distanceKm)
  if (overLimit && distanceKm === MAX_DELIVERY_KM) distanceText = `hơn ${fmtKm(MAX_DELIVERY_KM)}`
  if (!isLongDistance && distanceKm === QUOTE_FROM_KM) distanceText = `dưới ${fmtKm(QUOTE_FROM_KM)}`
  const needsPin = missingCoordinates || (area.isSuccess && distanceKm == null)
  const matchingQuote = requiresQuote && chosen
    ? (quotes.data ?? []).find((q) => !q.needsNewOffer && q.tranches.every(t => t.dueDate && t.dueDate >= minDate) && sameDraft(q, chosen, reqLines, reqTranches))
    : undefined
  const offeredQuote = matchingQuote?.status === 'Offered' ? matchingQuote : undefined
  const destinationKey = chosen ? JSON.stringify([code, chosen.siteId, chosen.fullAddress, chosen.latitude, chosen.longitude, area.data?.dispatchLatitude, area.data?.dispatchLongitude, offeredQuote?.quoteId, offeredQuote?.totalDeliveryFee, automaticFee]) : null
  const riskAccepted = destinationKey != null && acknowledgedDestination === destinationKey

  const over = effectiveLines.find((l) => l.crabs > l.spec.remaining)
  const baseProblem = lines.length === 0 ? 'Nhập số lượng cho ít nhất một quy cách.'
    : splitErr ? splitErr
      : over ? `${over.spec.specName} chỉ còn ${over.spec.remaining} con.`
        : totalCrabs > a.remainingCrabs ? `Lô chỉ còn đặt được ${a.remainingCrabs} con.`
          : totalCrabs < a.minOrderCrabs ? `Đơn tối thiểu ${a.minOrderCrabs} con, hiện có ${totalCrabs} con.`
            : !chosen ? 'Chọn hoặc thêm nơi nhận hàng.'
              : overLimit ? `Hãy chọn địa chỉ nhận trong phạm vi ${MAX_DELIVERY_KM} km.`
              : needsPin ? 'Xác nhận ghim điểm nhận trước khi đặt trước.'
                : area.isPending ? 'Đang kiểm tra phạm vi giao hàng.'
                  : area.isError ? 'Chưa kiểm tra được phạm vi giao hàng. Vui lòng thử lại.' : null
  const problem = baseProblem
    ?? (!name.trim() || !validPhone(phone) || (backup.trim() && !validPhone(backup)) ? 'Kiểm tra tên và số liên hệ khi giao.' : null)
    ?? (area.data?.tariffUnavailable ? 'Tuyến giao xa chưa có mức phí hợp lệ. Giỏ hàng và lịch giao đang được giữ.' : null)
    ?? (requiresQuote && !offeredQuote ? 'Tuyến này chưa có biểu phí. Hãy yêu cầu trại báo phí.'
      : isLongDistance && !riskAccepted ? 'Vui lòng xác nhận rủi ro khi giao xa.' : null)

  const submit = () => {
    if (problem || !chosen) return
    create.mutate({
      batchCode: a.batchCode,
      recipientName: name.trim(), recipientPhone: phone.trim(), backupRecipientPhone: backup.trim() || undefined,
      customerType: customerType || undefined,
      deliverySiteId: chosen.siteId,
      lines: reqLines,
      tranches: reqTranches,
      ...(automaticFee != null ? { expectedDeliveryFeeTotal: automaticFee } : {}),
      ...(offeredQuote ? { deliveryQuoteId: offeredQuote.quoteId, expectedDeliveryFeeTotal: offeredQuote.totalDeliveryFee ?? 0 } : {}),
      ...(isLongDistance ? {
        acceptDeliveryTerms: true,
        acceptFreshnessRisk: riskAccepted,
      } : {}),
    }, { onError: () => { void area.refetch(); void quotes.refetch() } })
  }

  const askQuote = () => {
    if (baseProblem || !chosen) return
    requestQuote.mutate({
      batchCode: a.batchCode,
      customerType: customerType || undefined,
      deliverySiteId: chosen.siteId,
      lines: reqLines,
      tranches: reqTranches,
    })
  }

  // Đổi số lượng thì bản chia đợt cũ không còn khớp: quay về giao một đợt.
  const setLine = (specCode: string, change: Partial<Draft>) => {
    setDraft((prev) => ({ ...prev, [specCode]: { ...(prev[specCode] ?? EMPTY), ...change } }))
    setSplit(null)
  }

  const unavailable = preorderUnavailable(a)
  if (unavailable) {
    return (
      <>
        <OpHeading crumb={back} eyebrow={`${b.batchCode} · ${label('crabType', b.crabType)}`} title="Đặt trước" description={b.title} />
        <OpPanel>
          <OpEmpty title={unavailable}>
            <a className="rd-btn rd-btn--primary" href="/khach/lo">Xem Lô nhận đặt trước</a>
          </OpEmpty>
        </OpPanel>
      </>
    )
  }

  return (
    <>
      <OpHeading crumb={back} eyebrow={`${b.batchCode} · ${label('crabType', b.crabType)}`} title="Đặt trước" description={b.title} />

      <div className="op-split customer-checkout">
        <div>
          <OpPanel title="Quy cách và số lượng" lead={`Đơn tối thiểu ${a.minOrderCrabs} con quy đổi. Tiền hàng tính theo kg khi nhận cua.`}>
            <div className="customer-order-lines">
              {a.specs.map((spec) => {
                const entry = draft[spec.specCode] ?? EMPTY
                const soldOut = spec.remaining === 0
                const estimate = lines.find((line) => line.spec.specCode === spec.specCode)
                return (
                  <div className="customer-order-line" key={spec.specCode} role="group" aria-label={spec.specName}>
                    <div className="customer-order-line__details">
                      <h3>{spec.specName}</h3>
                      <p>{formatVnd(spec.pricePerKg)} / kg · {soldOut ? 'Đã hết' : `Còn ${spec.remaining} con`}</p>
                    </div>
                    <div className="customer-order-line__fields">
                      <label>
                        <span>Số lượng</span>
                        {entry.mode === 'ByKg'
                          ? <DecimalInput key="kg" aria-label={`Số kg ${spec.specName}`} value={entry.kg} disabled={soldOut} onChange={(kg) => setLine(spec.specCode, { kg })} />
                          : <NumberInput key="con" aria-label={`Số con ${spec.specName}`} value={entry.crabs} max={spec.remaining} disabled={soldOut} onChange={(crabs) => setLine(spec.specCode, { crabs })} />}
                      </label>
                      <label>
                        <span>Đơn vị</span>
                        <Select aria-label={`Đơn vị đặt ${spec.specName}`} value={entry.mode} disabled={soldOut}
                          onChange={(e) => setLine(spec.specCode, { mode: e.target.value as Mode, crabs: null, kg: null })}>
                          <option value="ByCount">con</option>
                          <option value="ByKg">kg</option>
                        </Select>
                      </label>
                    </div>
                    <div className="customer-order-line__estimate">
                      <div>
                        <span>Ước tính</span>
                        {estimate && <small>{estimate.crabs} con · {fmtKg(estimate.kg)}</small>}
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

              <Field label="Tên người nhận"><input className="op-input" value={name} maxLength={100} onChange={e => editContact('name', e.target.value)} /></Field>
              <Field label="Số liên hệ khi giao"><input className="op-input" type="tel" value={phone} onChange={e => editContact('phone', e.target.value)} /></Field>
              <Field label="Số dự phòng (tùy chọn)"><input className="op-input" type="tel" value={backup} onChange={e => editContact('backup', e.target.value)} /></Field>
            </details>}
            <details className="customer-dispatch">
              <summary><MapPin size={16} aria-hidden="true" /><span>Giao từ <b>{area.data?.dispatchSiteName || b.publicFarm?.name || b.executorName}</b></span><ChevronDown size={16} aria-hidden="true" /></summary>
              <div>
                <p>Lô {b.batchCode}{area.data?.dispatchAddress && <> · {area.data.dispatchAddress}</>}</p>
                {area.data?.dispatchLatitude != null && area.data.dispatchLongitude != null && (
                  <a href={`https://www.google.com/maps/search/?api=1&query=${area.data.dispatchLatitude}%2C${area.data.dispatchLongitude}`}
                    target="_blank" rel="noreferrer">Xem điểm xuất hàng trên bản đồ</a>
                )}
                <p>{deliveryPolicy} Khoảng cách tính theo đường chim bay.</p>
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
                    <strong>Vượt giới hạn giao {MAX_DELIVERY_KM} km</strong>
                    <p>Chọn điểm nhận trong giới hạn để đặt hàng.</p>
                  </OpNote> : isLongDistance && <OpNote tone="danger">
                    <strong>Giao xa có phụ phí</strong>
                    <p>Cua có thể yếu đi khi vận chuyển xa.</p>
                    <button type="button" role="switch" aria-label="Tôi hiểu rủi ro khi giao xa"
                      aria-checked={riskAccepted} className="customer-risk-switch"
                      onClick={() => setAcknowledgedDestination(riskAccepted ? null : destinationKey)}>
                      <span className="customer-risk-switch__track" aria-hidden="true" />
                      {riskAccepted ? 'Đã xác nhận rủi ro' : 'Tôi hiểu rủi ro khi giao xa'}
                    </button>
                  </OpNote>}
                </>}
            </div>}
          </div>
          <section className="customer-delivery-schedule" aria-labelledby="checkout-schedule-title">
            <h2 id="checkout-schedule-title">Lịch và điều kiện giao</h2>
            <p className="rd-muted">{split ? (split.length === 1 ? `Hẹn nhận ${split[0].receiveTime ?? '10:00'} · ${split[0].dueDate}` : `${split.length} đợt cùng giao tới địa chỉ đã chọn.`) : 'Giao một đợt lúc 10:00 (giờ Việt Nam) tới địa chỉ đã chọn.'}</p>
            {lines.length > 0 && (
              <div className="op-inline">
                {!split && <OpBtn variant="ghost" sm onClick={() => setEditingSplit([{ dueDate: minDate, receiveTime: '10:00',
                  qty: Object.fromEntries(splitLines.map(l => [l.specCode,l.qty])) }])}>Chọn giờ nhận</OpBtn>}
                <OpBtn variant="ghost" sm onClick={() => setEditingSplit(split ?? startSplit(splitLines, minDate))}>
                  {split ? 'Sửa lịch giao' : 'Chia nhiều đợt giao'}
                </OpBtn>
                {split && <OpBtn variant="ghost" sm onClick={() => setSplit(null)}>Giao một đợt</OpBtn>}
              </div>
            )}
            {!!area.data?.feeBands?.length && (
              <details className="customer-shipping-tariff">
                <summary>Bảng phụ phí giao hàng</summary>
                <table>
                  <thead><tr><th>Khoảng cách từ trại</th><th>Phí mỗi đợt</th></tr></thead>
                  <tbody>{area.data.feeBands.map(band => (
                    <tr key={band.fromKm}>
                      <td>{band.fromKm === 0 ? `Dưới ${band.toKm} km` : `${band.fromKm} đến ${band.toKm === MAX_DELIVERY_KM ? '' : 'dưới '}${band.toKm} km`}</td>
                      <td>{band.fromKm >= QUOTE_FROM_KM && (band.feePerTranche <= 0 || band.feePerTranche > 100_000_000) ? 'Chờ cập nhật phí' : formatVnd(band.feePerTranche)}</td>
                    </tr>
                  ))}</tbody>
                </table>
                <small>Trên {MAX_DELIVERY_KM} km, trại không nhận giao.</small>
              </details>
            )}
            {requiresQuote && area.data && (
              <div className="op-stack" style={{ gap: 10 }}>
                {!matchingQuote || matchingQuote.status === 'Declined' || matchingQuote.status === 'Expired' ? (
                  <div className="op-stack" style={{ gap: 8 }}>
                    {matchingQuote?.status === 'Declined' && (
                      <OpNote tone="danger">Người nuôi đã từ chối yêu cầu trước đó: {matchingQuote.terms}</OpNote>
                    )}
                    {matchingQuote?.status === 'Expired' && (
                      <OpNote>Báo phí trước đó đã hết hạn. Bạn có thể gửi yêu cầu mới.</OpNote>
                    )}
                    {requestQuote.isError && <OpNote tone="danger">{errorMessage(requestQuote.error)}</OpNote>}
                    {chosen && quotes.data?.some(q => q.deliverySiteId === chosen.siteId && (q.deliveryAddress !== chosen.fullAddress ||
                      q.latitude !== chosen.latitude || q.longitude !== chosen.longitude)) && (
                      <p>Điểm nhận hiện tại khác báo phí trước. Hãy gửi yêu cầu cho địa chỉ đã xác nhận.</p>
                    )}
                    <div>
                      <OpBtn variant="ghost" sm onClick={askQuote} disabled={!!baseProblem || requestQuote.isPending}>
                        {requestQuote.isPending ? 'Đang gửi yêu cầu…' : 'Yêu cầu báo phí'}
                      </OpBtn>
                    </div>
                  </div>
                ) : matchingQuote.status === 'Requested' ? (
                  <OpNote tone="info">Đã gửi yêu cầu giao xa. Đang chờ người nuôi phản hồi điều kiện và phụ phí.</OpNote>
                ) : offeredQuote && (
                  <div className="op-subform op-stack" style={{ gap: 10 }}>
                    <b>Điều kiện và phụ phí giao xa từ trại</b>
                    <p>{offeredQuote.terms}</p>
                    {offeredQuote.previousTotalFee != null && <p>Trại đổi điểm xuất. Phí trước đây {formatVnd(offeredQuote.previousTotalFee)}, phí hiện tại {formatVnd(offeredQuote.totalDeliveryFee ?? 0)}.</p>}
                    <OpDl items={[
                      ...(offeredQuote.fees ?? []).map((f) => ({ label: `Phụ phí đợt ${f.seq}`, value: formatVnd(f.deliveryFee ?? 0) })),
                      { label: 'Tổng phụ phí giao xa (trả khi nhận)', value: formatVnd(offeredQuote.totalDeliveryFee ?? 0), total: true },
                    ]} />
                    {offeredQuote.expiresAt && <small className="rd-muted">Báo phí có hiệu lực tới {formatDateTime(offeredQuote.expiresAt)}.</small>}
                  </div>
                )}
              </div>
            )}
          </section>
          <OpDl items={[
            { label: 'Số lượng', value: `${totalCrabs} con · ${fmtKg(totalKg)}` },
            { label: 'Giá trị ước tính', value: formatVnd(totalValue) },
            ...(chosen && area.isSuccess && distanceKm != null && !needsPin && !isLongDistance && !overLimit
              ? [{ label: 'Phụ phí giao xa', value: formatVnd(0) }] : []),
            ...(isLongDistance && automaticFee != null
              ? [{ label: `Phụ phí giao xa · ${trancheCount} đợt × ${formatVnd(feePerTranche!)} (trả khi nhận)`, value: formatVnd(automaticFee) }] : []),
            ...(offeredQuote ? [{ label: 'Phụ phí giao xa (trả khi nhận)', value: formatVnd(offeredQuote.totalDeliveryFee ?? 0) }] : []),
            { label: `Tiền cọc ${a.depositRatePct}%`, value: formatVnd(deposit), total: true },
          ]} />
          {create.isError ? <OpNote tone="danger">{errorMessage(create.error)}</OpNote>
            : problem && lines.length > 0 ? <p className="op-danger" style={{ fontSize: 14 }}>{problem}</p> : null}
          <Field className="customer-buyer-type" label="Bạn mua cho" htmlFor="checkout-buyer-type">
            <Select sm id="checkout-buyer-type" value={customerType} onChange={(event) => setCustomerType(event.target.value)}>
              <option value="">Không bắt buộc</option>
              {options('customerType').map((option) => <option key={option.value} value={option.value}>{option.label}</option>)}
            </Select>
          </Field>
          <OpBtn full onClick={submit} disabled={!!problem || create.isPending}><ShoppingBag size={17} /> {create.isPending ? 'Đang gửi…' : (offeredQuote || (isLongDistance && automaticFee != null)) ? 'Đồng ý điều kiện, phụ phí và đặt trước' : 'Đặt trước'}</OpBtn>
          {!overLimit && <small className="rd-muted">Đơn được giữ {a.holdMinutes} phút để bạn chuyển cọc.</small>}
        </OpAside>
      </div>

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
