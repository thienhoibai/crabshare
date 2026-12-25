/* /qc/incoming/:receiptNo — Kiểm đầu vào một phiếu nhận hàng (BR-100, BR-101), làm bằng điện thoại ở trại.
   Mỗi con: lấy khối lượng từ trạm hoặc nhập từ cân ngoài rồi bấm Ghi. Độ trưởng thành là thông tin tuỳ chọn;
   năm điều kiện mặc định đạt, bấm vào ô nào thì ô đó thành không đạt. Con bị loại hỏi lại một lần.
   GET /api/goods-receipts/{no}; POST …/inspections (kết luận do máy chủ tính, con đạt được cấp mã cua nội bộ);
   POST …/complete do chính Nhân viên kiểm phẩm được phân bấm. Mã Lô lấy từ ?batch= hoặc tra qua việc đang chờ của tôi. */
import { useState, type FormEvent } from 'react'
import { useParams, useSearchParams } from 'react-router'
import { ArrowLeft, Check, CheckCircle2, X } from '../../shared/ui/icons'
import type {
  CompleteReceiptRequest, CrabUnitResponse, GoodsReceiptResponse, IncomingInspectionRequest, InspectionResponse,
  ProcurementOrderResponse, RemoteReceiptReviewRequest, ScaleEvidenceUploadResponse,
} from '../../shared/api/api.gen'
import {
  ErrorNote, FormErrors, AuthImage, DecimalInput, Field, Input, OpAside, OpBack, OpBadge, OpBtn, OpConfirm, OpFacts, OpHeading, OpKv, OpMeter, OpMore, OpNote, OpPanel, QueryView, RadioCards,
  StatusBadge, TextArea, formatDate, formatDateTime, http, label, options, toast, useGet, useSend,
} from '../../shared/ui/console'
import { Group, QcLocationCard } from './parts'
import { IncomingGradeAiHistory, type IncomingAssessments } from './IncomingGradeAiPanel'
import { num, useBatchHead, useIncomingReceipts, useMyId, useQcTasks } from './qc'
import { crabReceiptOrder } from '../../shared/lib/crabOrder'
import { LotName } from '../../shared/lots/lots'
import { shortCode } from '../../shared/lib/shortCode'

/** Năm điều kiện của DTO, mặc định đạt. ok: chữ khi đạt, bad: chữ khi không đạt. */
const CHECKS = [
  { key: 'speciesOk', ok: 'Đúng loài', bad: 'Sai loài' },
  { key: 'alive', ok: 'Còn sống', bad: 'Đã chết' },
  { key: 'healthy', ok: 'Khoẻ', bad: 'Yếu' },
  { key: 'twoClaws', ok: 'Đủ hai càng', bad: 'Thiếu càng' },
  { key: 'foodSafe', ok: 'An toàn', bad: 'Mất an toàn' },
] as const
type CheckKey = (typeof CHECKS)[number]['key']
const ALL_PASS: Record<CheckKey, boolean> = { speciesOk: true, alive: true, healthy: true, twoClaws: true, foodSafe: true }

const WEIGHT_ID = 'qc-incoming-weight'

type StationWeight = { weightG: number; weightReadingToken: string; crabNumber: number; isDemo: boolean }

function incomingWeightRange(
  batch: { hasHolding?: boolean; expectedAvgWeightG?: number | null } | undefined,
  po?: { minWeightG?: number | null; maxWeightG?: number | null } | undefined,
) {
  if (po?.minWeightG && po?.maxWeightG && po.minWeightG > 0 && po.maxWeightG >= po.minWeightG) {
    return { minWeightG: po.minWeightG, maxWeightG: po.maxWeightG }
  }
  const expectedAvg = batch?.expectedAvgWeightG
  const minWeightG = expectedAvg && expectedAvg > 0
    ? Math.max(80, Math.round(expectedAvg * (batch?.hasHolding ? 0.5 : 0.65)))
    : 80
  const maxWeightG = expectedAvg && expectedAvg > 0 ? Math.max(1500, expectedAvg * 2) : 1500
  return { minWeightG, maxWeightG }
}

export default function IncomingReceiptPage() {
  const { receiptNo = '' } = useParams()
  return <IncomingReceipt key={receiptNo} receiptNo={receiptNo} />
}

function IncomingReceipt({ receiptNo }: { receiptNo: string }) {
  const [search] = useSearchParams()
  const me = useMyId()
  const base = `/api/goods-receipts/${encodeURIComponent(receiptNo)}`
  const receipt = useGet<GoodsReceiptResponse>(base)
  const isRemote = receipt.data?.inspectionMode === 'Remote'
  const gradeAiPath = `${base}/gradeai`
  const assessments = useGet<IncomingAssessments>(receipt.data?.qcUserId === me && !!receipt.data && !isRemote ? gradeAiPath : null, undefined, {
    retry: false,
  })
  const remoteInspections = useGet<InspectionResponse[]>(isRemote ? `${base}/inspections` : null, undefined, {
    refetchInterval: receipt.data?.status === 'PendingVerification' ? 10_000 : false,
  })
  const tasks = useQcTasks()
  const batchParam = search.get('batch') ?? search.get('lo')
  const index = useIncomingReceipts(batchParam ? undefined : tasks.data)
  const matchedTask = index.rows.find((r) => r.receipt?.receiptNo === receiptNo)?.task
  const batchCode = batchParam ?? matchedTask?.batchCode ?? null
  const myTask = matchedTask ?? tasks.data?.find((t) => t.kind === 'IncomingInspection' && t.batchCode === batchCode)
  const batchPath = batchCode ? `/api/batches/${encodeURIComponent(batchCode)}` : null
  const batch = useBatchHead(batchCode)
  const orders = useGet<ProcurementOrderResponse[]>(batchPath && `${batchPath}/procurement-orders`, undefined, { retry: false })
  const crabs = useGet<CrabUnitResponse[]>(batchPath && `${batchPath}/crab-units`, undefined, {
    retry: false,
    staleTime: 0,
    refetchInterval: batch.data?.hasHolding && receipt.data?.status === 'Inspecting' && !isRemote ? 3_000 : false,
  })

  const [pickedMaturity, setMaturity] = useState<string | null>(null)
  const [species, setSpecies] = useState('Scylla paramamosain')
  const [checks, setChecks] = useState(ALL_PASS)
  const [weight, setWeight] = useState<number | null>(null)
  const [tareWeightG, setTareWeightG] = useState<number | null>(null)
  const [replacingId, setReplacingId] = useState<number | null>(null)
  const [discrepancyReason, setDiscrepancyReason] = useState('')
  const [manual, setManual] = useState(false)
  const [scaleEvidenceId, setScaleEvidenceId] = useState<number | null>(null)
  const [scaleReason, setScaleReason] = useState('')
  const [scaleUploading, setScaleUploading] = useState(false)
  const [scaleUploadError, setScaleUploadError] = useState<unknown>(null)
  const [note, setNote] = useState('')
  const [log, setLog] = useState<InspectionResponse[]>([])
  const [completing, setCompleting] = useState(false)
  const [rejecting, setRejecting] = useState(false)
  const [reviewNote, setReviewNote] = useState('')

  const uploadScalePhoto = async (file: File | null) => {
    if (!file) return
    setScaleUploading(true)
    setScaleUploadError(null)
    try {
      const form = new FormData()
      form.append('file', file)
      const uploaded = (await http.post<ScaleEvidenceUploadResponse>(`${base}/scale-evidence`, form)).data
      setScaleEvidenceId(uploaded.evidenceId)
    } catch (err) {
      setScaleEvidenceId(null)
      setScaleUploadError(err)
    } finally {
      setScaleUploading(false)
    }
  }

  const acceptedSoFar = receipt.data?.acceptedCount ?? 0
  const readStation = !isRemote && !manual && receipt.data?.status === 'Inspecting' && receipt.data.qcUserId === me && acceptedSoFar < receipt.data.declaredCount
  const capture = useGet<{ reading: StationWeight | null }>(readStation ? `${base}/final-weight` : null, undefined, { retry: false, refetchInterval: 1500 })
  const reviewRemote = useSend<GoodsReceiptResponse, RemoteReceiptReviewRequest>('post', `${base}/remote-review`, {
    quietError: true,
    success: 'Đã ghi nhận kết quả duyệt kiểm đầu vào từ xa.',
    onSuccess: () => {
      setReviewNote('')
      void receipt.refetch()
      void remoteInspections.refetch()
    },
  })
  const inspect = useSend<InspectionResponse, IncomingInspectionRequest>('post', `${base}/inspections`, {
    quietError: true,
    onSuccess: (res) => {
      // Giữ loài cho con kế tiếp và đặt lại các kiểm tra riêng từng con.
      setLog((old) => [res, ...old])
      setRejecting(false)
      setWeight(null)
      setTareWeightG(null)
      setReplacingId(null)
      setScaleEvidenceId(null)
      setScaleReason('')
      setScaleUploadError(null)
      setMaturity(null)
      setNote('')
      setChecks(ALL_PASS)
      if (res.receiptCompleted) toast('Đã kiểm đạt đủ số con — phiếu tự động hoàn tất.')
      window.setTimeout(() => document.getElementById(WEIGHT_ID)?.focus(), 0)
    },
  })
  const complete = useSend<GoodsReceiptResponse, CompleteReceiptRequest | undefined>('post', `${base}/complete`, {
    quietError: true,
    success: 'Đã hoàn tất phiếu nhận hàng.',
    onSuccess: () => {
      setDiscrepancyReason('')
      setCompleting(false)
    },
  })

  return (
    <QueryView query={receipt}>
      {(r) => {
        const inspected = r.acceptedCount + r.rejectedCount
        const left = Math.max(r.declaredCount - r.acceptedCount, 0)
        const remote = r.inspectionMode === 'Remote'
        const open = r.status === 'Inspecting'
        const openOnSite = !remote && open
        const mine = r.qcUserId === me
        const canReviewRemote = remote && mine && (r.status === 'PendingVerification' || r.status === 'Flagged')
        const po = orders.data?.find((o) => o.poNo === r.poNo)
        const isV2 = (po?.sourcingTermsVersion ?? batch.data?.sourcingTermsVersion ?? 1) === 2
        const hasHolding = batch.data?.hasHolding === true
        const crabByCode = new Map((crabs.data ?? []).map((c) => [c.crabCode, c]))
        const accepted = (crabs.data ?? []).filter((c) => c.lotCode === r.lotCode).sort((a, b) => Date.parse(b.receivedAt) - Date.parse(a.receivedAt))
        const orderByCode = crabReceiptOrder(crabs.data ?? [])
        const waitingToBox = accepted.filter((c) => c.inventoryStatus === 'Received' && !c.currentSlotCode).length
        const rejectedNow = log.filter((i) => i.conclusion !== 'Accepted')
        const last = log[0]
        const lastSeq = last?.crabCode ? orderByCode.get(last.crabCode) : undefined

        const crabType = batch.data?.crabType
        const expectedMaturity = crabType === 'YoungFemaleCrab' ? 'Immature'
          : crabType === 'RoeCrab' || crabType === 'OilRoeCrab' ? 'Mature' : null
        const { minWeightG, maxWeightG } = incomingWeightRange(batch.data, po)
        const reading = capture.isSuccess && capture.data.reading?.crabNumber === inspected + 1 ? capture.data.reading : null
        const grossWeight = manual ? weight : reading?.weightG ?? null
        const activeWeight = grossWeight !== null && manual && tareWeightG && tareWeightG > 0
          ? Math.round((grossWeight - tareWeightG) * 10) / 10
          : grossWeight
        const uninspected = r.uninspectedCount ?? Math.max(0, r.declaredCount - inspected)
        const replacementCount = r.replacementDeliveredCount ?? 0
        const fails = [
          ...CHECKS.filter((c) => !checks[c.key]).map((c) => c.bad.toLowerCase()),
          ...(expectedMaturity && pickedMaturity && pickedMaturity !== expectedMaturity ? ['độ trưởng thành không đúng loại cua của Lô'] : []),
          ...(activeWeight !== null && activeWeight >= 1 && activeWeight < minWeightG ? [`khối lượng dưới ngưỡng đầu vào (${minWeightG} g)`] : []),
          ...(activeWeight !== null && activeWeight <= 5000 && activeWeight > maxWeightG ? [`khối lượng vượt ngưỡng đầu vào (${maxWeightG} g)`] : []),
        ]
        const tareInvalid = manual && tareWeightG !== null && tareWeightG > 0 && (grossWeight === null || tareWeightG >= grossWeight)
        const manualScaleNeedsProof = manual && isV2
        const manualScaleProofReady = !manualScaleNeedsProof || (scaleEvidenceId !== null && scaleReason.trim().length >= 3)
        const ready = !!species.trim() && !tareInvalid && (manual ? activeWeight !== null && activeWeight >= 1 && activeWeight <= 5000 && manualScaleProofReady : !!reading)
        const details = {
          species: species.trim(),
          ...(pickedMaturity ? { maturity: pickedMaturity } : {}),
          ...(tareWeightG !== null && tareWeightG > 0 ? { tareWeightG } : {}),
          ...(replacingId ? { replacesInspectionId: replacingId } : {}),
          ...checks,
          note: note.trim() || null,
        }
        const send = () => {
          if (!ready || inspect.isPending) return
          if (manual && weight !== null) {
            inspect.mutate({
              ...details,
              weightG: weight,
              ...(scaleEvidenceId ? { intakeEvidenceId: scaleEvidenceId } : {}),
              ...(scaleReason.trim() ? { externalScaleReason: scaleReason.trim() } : {}),
            })
          } else if (reading) inspect.mutate({ ...details, weightReadingToken: reading.weightReadingToken })
        }
        // Con đạt ghi ngay để kiểm nhanh; con bị loại hỏi lại một lần vì không sửa được.
        const submit = (event: FormEvent<HTMLFormElement>) => {
          event.preventDefault()
          if (!ready) return
          if (fails.length > 0) {
            // Hộp xác nhận mở ra chưa gửi gì: bỏ lỗi của lần ghi trước để không hiện nhầm trong hộp.
            inspect.reset()
            setRejecting(true)
          } else send()
        }

        const inspectionChecks = (
          <div className="qc-toggles" role="group" aria-label="Điều kiện kiểm">
            {CHECKS.map((c) => (
              <label key={c.key} className="qc-toggle">
                <input type="checkbox" checked={checks[c.key]} onChange={(e) => setChecks((old) => ({ ...old, [c.key]: e.target.checked }))} />
                {checks[c.key] ? <Check size={20} /> : <X size={20} />}
                {checks[c.key] ? c.ok : c.bad}
              </label>
            ))}
          </div>
        )
        const inspectionDetails = (
          <OpMore label="Tuỳ chọn thêm">
            <Group title="Độ trưởng thành">
              <RadioCards<string> value={pickedMaturity} onChange={setMaturity} options={options('maturity')} />
            </Group>
            <Field name="species" label="Loài">
              <Input value={species} maxLength={60} onChange={(e) => setSpecies(e.target.value)} />
            </Field>
            <Field name="note" label="Ghi chú">
              <Input value={note} maxLength={300} onChange={(e) => setNote(e.target.value)} />
            </Field>
          </OpMore>
        )

        return (
          <div className="op-stack qc-intake-page">
            <OpHeading
              crumb={<OpBack href="/qc/incoming"><ArrowLeft size={16} /> Kiểm đầu vào</OpBack>}
              eyebrow={batchCode ? <><LotName code={batchCode} title={batch.data?.title} />{batch.data && ` · ${label('crabType', batch.data.crabType)}`}</> : 'Phiếu nhận hàng'}
              title={`Phiếu nhận hàng ${shortCode(r.receiptNo)}`}
              action={<>
                {openOnSite && mine && !inspect.isError && last && (
                  <span className="qc-intake-last" role="status">
                    <OpBadge tone={last.conclusion === 'Accepted' ? 'ok' : 'danger'}>
                      {last.conclusion === 'Accepted'
                        ? <>Đạt · {num(last.weightG, 1)} g · <b className="op-mono">{shortCode(last.crabCode)}</b>{lastSeq ? ` (con ${lastSeq})` : ''}</>
                        : <>Loại · {num(last.weightG, 1)} g · {last.rejectReason}</>}
                    </OpBadge>
                    {hasHolding && last.conclusion === 'Accepted' && last.crabCode && (() => {
                      const slot = crabByCode.get(last.crabCode)?.currentSlotCode
                      return slot
                        ? <OpBadge tone="ok">Đã vào Hộp {slot}</OpBadge>
                        : <OpBadge tone="info">Chờ xếp hộp</OpBadge>
                    })()}
                  </span>
                )}
                {remote && <OpBadge tone="info">Kiểm từ xa</OpBadge>}
                <StatusBadge kind="receipt" value={r.status} />
              </>}
            />
            <OpMeter
              label={`Đạt ${r.acceptedCount} / ${r.declaredCount} con`}
              value={r.acceptedCount}
              max={r.declaredCount}
              display={<>Đã kiểm {inspected} · <span className={r.rejectedCount > 0 ? 'op-danger' : ''}>Loại {r.rejectedCount}</span>{replacementCount > 0 ? ` · Đổi ${replacementCount}` : ''}{uninspected > 0 ? ` · Chưa kiểm ${uninspected}` : ''}</>}
            />

            <div className="op-split qc-intake-layout">
              <div><FormErrors error={inspect.error}>
                {openOnSite && !mine && <OpNote tone="info">Phiếu này phân cho người kiểm khác.</OpNote>}
                {openOnSite && mine && !rejecting && <ErrorNote error={inspect.error} />}
                {openOnSite && mine && left > 0 && r.rejectedCount > 0 && (
                  <OpNote tone="info">
                    Đã loại <b>{r.rejectedCount} con</b> — có thể kiểm con đổi bù ngay tại chỗ để đạt đủ {r.declaredCount} con, hoặc bấm Hoàn tất phiếu nếu nhà cung cấp hẹn giao bù sau.
                  </OpNote>
                )}
                {replacingId && (
                  <OpNote tone="info">
                    Đang kiểm <b>con đổi bù tại chỗ</b> thay cho lần kiểm bị loại #{replacingId}.{' '}
                    <OpBtn type="button" sm variant="ghost" onClick={() => setReplacingId(null)}>Huỷ chọn đổi bù</OpBtn>
                  </OpNote>
                )}
                {openOnSite && hasHolding && waitingToBox >= 2 && (
                  <OpNote tone="info">
                    Đang có <b>{waitingToBox} con</b> đạt chưa xếp vào hộp — nên xếp theo từng con hoặc đánh số <b>1, 2…</b> theo thứ tự kiểm để không nhầm khi thả hộp.
                  </OpNote>
                )}
                {openOnSite && mine && left > 0 && (
                  <OpPanel title={`Con thứ ${inspected + 1}`} accent className="qc-intake-panel" action={
                    <OpBtn type="button" variant="ghost" sm disabled={inspect.isPending}
                      onClick={() => {
                        setManual(!manual)
                        setWeight(null)
                        setScaleEvidenceId(null)
                        setScaleReason('')
                        setScaleUploadError(null)
                        inspect.reset()
                      }}>
                      {manual ? 'Dùng cân GradeAI' : 'Nhập tay từ cân ngoài'}
                    </OpBtn>
                  }>
                    <form className="op-form" onSubmit={submit} noValidate>
                      {manual ? (
                        <div className="op-stack" style={{ gap: 10 }}>
                          <div className="op-form__row">
                            <Field name="weightG" label="Khối lượng" required hint={`Ngưỡng đạt đầu vào: ${num(minWeightG)} – ${num(maxWeightG)} g`}>
                              <DecimalInput id={WEIGHT_ID} value={weight} onChange={setWeight} unit="g" autoFocus enterKeyHint="done" />
                            </Field>
                            <Field name="tareWeightG" label="Trừ dây / bì (tuỳ chọn)" hint={manual && tareWeightG && tareWeightG > 0 && activeWeight !== null ? `Khối lượng tịnh: ${num(activeWeight, 1)} g` : undefined} error={tareInvalid ? 'Trừ bì phải nhỏ hơn khối lượng cân.' : undefined}>
                              <DecimalInput value={tareWeightG} onChange={setTareWeightG} unit="g" />
                            </Field>
                          </div>
                          {isV2 && (
                            <div className="op-stack" style={{ gap: 8 }}>
                              <Field name="intakeEvidenceId" label="Ảnh chụp số cân ngoài" required hint={scaleEvidenceId ? `Đã tải ảnh bằng chứng #${scaleEvidenceId}` : 'Bắt buộc chụp ảnh rõ số cân khi không dùng cân GradeAI'}>
                                <input
                                  type="file"
                                  accept="image/*"
                                  aria-label="Ảnh chụp số cân ngoài"
                                  disabled={scaleUploading}
                                  onChange={(e) => void uploadScalePhoto(e.target.files?.[0] ?? null)}
                                />
                              </Field>
                              <ErrorNote error={scaleUploadError} />
                              <Field name="externalScaleReason" label="Lý do dùng cân ngoài" required hint="Ít nhất 3 ký tự">
                                <Input
                                  value={scaleReason}
                                  maxLength={300}
                                  placeholder="Ví dụ: Trạm GradeAI mất kết nối hoặc đang hiệu chuẩn"
                                  onChange={(e) => setScaleReason(e.target.value)}
                                />
                              </Field>
                            </div>
                          )}
                        </div>
                      ) : <>
                        <p>Mở cửa trạm, đặt một con cua lên cân và chờ số ổn định.</p>
                        <strong role="status">{reading ? `${num(reading.weightG, 1)} g · Đã chốt${reading.isDemo ? ' · Dữ liệu demo' : ''}` : capture.isError ? 'Chưa có kết quả cân' : 'Đang chờ số cân cuối cùng…'}</strong>
                        <ErrorNote error={capture.error} />
                      </>}
                      {inspectionChecks}
                      <OpBtn type="submit" full className="rd-btn--lg" variant={fails.length > 0 ? 'danger' : 'primary'} disabled={!ready || inspect.isPending}>
                        {inspect.isPending ? 'Đang ghi…' : fails.length > 0 ? 'Ghi: loại' : 'Ghi: đạt'}
                      </OpBtn>
                    </form>
                  </OpPanel>
                )}

                {!remote && <IncomingGradeAiHistory crabType={batch.data?.crabType} base={gradeAiPath} reviewed={assessments.data?.reviewed ?? []} />}

                {remote && (
                  <>
                    {!mine && (r.status === 'Inspecting' || r.status === 'PendingVerification' || r.status === 'Flagged') && (
                      <OpNote tone="info">Phiếu kiểm từ xa này phân cho người kiểm khác.</OpNote>
                    )}
                    {r.status === 'Inspecting' && (
                      <OpNote tone="info">Người nuôi đang tự cân và chụp ảnh cho phiếu kiểm từ xa này. Chờ họ bấm gửi duyệt.</OpNote>
                    )}
                    {r.remoteReviewNote && (
                      <OpNote tone={r.status === 'Cancelled' || r.status === 'Flagged' ? 'danger' : 'info'}>
                        Ghi chú duyệt gần nhất: {r.remoteReviewNote}
                      </OpNote>
                    )}

                    <OpPanel
                      title="Bằng chứng kiểm đầu vào từ xa"
                      subtitle="Đối chiếu ảnh chụp trực tiếp trong app (GPS + giờ máy chủ + AI kiểm cua), số cân và hộp thả tạm trước khi duyệt."
                    >
                      <QueryView query={remoteInspections} empty="Chưa có con cua nào được ghi nhận.">
                        {(rows) => (
                          <div className="op-stack">
                            {rows.map((item, idx) => (
                              <div
                                key={item.inspectionNo}
                                className="op-panel"
                                style={{ padding: 12, display: 'flex', gap: 12, alignItems: 'flex-start', justifyContent: 'space-between', flexWrap: 'wrap' }}
                              >
                                <div className="op-stack" style={{ gap: 6, flex: '1 1 240px' }}>
                                  <div className="op-inline" style={{ flexWrap: 'wrap', gap: 6 }}>
                                    <b>Con {idx + 1}</b>
                                    {item.crabCode && <b className="op-mono">{shortCode(item.crabCode)}</b>}
                                    <StatusBadge kind="inspection" value={item.conclusion} />
                                    <OpBadge tone={item.hasGradeAiWeight ? 'ok' : 'info'}>
                                      {item.hasGradeAiWeight ? 'Cân GradeAI' : 'Cân ngoài'}
                                    </OpBadge>
                                    {item.slotCode && <OpBadge tone="ok">Hộp {item.slotCode}</OpBadge>}
                                    {item.intakeCrabDetected !== null && item.intakeCrabDetected !== undefined && (
                                      <OpBadge tone={item.intakeCrabDetected ? 'ok' : 'warn'}>
                                        {item.intakeCrabDetected ? 'AI: Có cua' : 'AI: Chưa rõ cua'}
                                      </OpBadge>
                                    )}
                                  </div>
                                  <div className="op-inline" style={{ flexWrap: 'wrap', gap: 10 }}>
                                    <span>Khối lượng: <b>{num(item.weightG, 1)} g</b></span>
                                    {item.intakeLatitude != null && item.intakeLongitude != null && (
                                      <span className="rd-muted">GPS: {item.intakeLatitude.toFixed(5)}, {item.intakeLongitude.toFixed(5)}</span>
                                    )}
                                    {item.intakeCapturedAt && (
                                      <span className="rd-muted">Chụp lúc: {formatDateTime(item.intakeCapturedAt)}</span>
                                    )}
                                  </div>
                                  {item.rejectReason && <span className="op-danger">{item.rejectReason}</span>}
                                </div>
                                {item.intakeEvidenceId ? (
                                  <AuthImage
                                    path={`/api/goods-receipts/${encodeURIComponent(r.receiptNo)}/evidence/${item.intakeEvidenceId}/image`}
                                    alt={`Ảnh kiểm con ${idx + 1}`}
                                    square
                                  />
                                ) : null}
                              </div>
                            ))}
                          </div>
                        )}
                      </QueryView>
                    </OpPanel>

                    {canReviewRemote && (
                      <OpPanel title="Quyết định duyệt từ xa" accent>
                        <div className="op-form"><FormErrors error={reviewRemote.error}>
                          {r.status === 'Flagged' && r.remoteFlagReason && (
                            <OpNote tone="warn">
                              Trạng thái cờ hiện tại: <StatusBadge kind="remoteFlagReason" value={r.remoteFlagReason} />
                              {r.remoteFlagReason === 'RetakeRequired'
                                ? ' · Đang chờ hộ nuôi chụp lại ảnh mới và gửi duyệt lại.'
                                : ' · Đang chờ hoàn tất biên bản kiểm tra thực địa.'}
                            </OpNote>
                          )}
                          <Field name="note" label="Ghi chú duyệt / lý do" hint="Bắt buộc nhập khi yêu cầu chụp lại, kiểm thực địa, rút cờ hoặc từ chối">
                            <TextArea
                              rows={2}
                              maxLength={500}
                              value={reviewNote}
                              onChange={(e) => setReviewNote(e.target.value)}
                              placeholder="Nhập nhận xét hoặc lý do yêu cầu chụp lại / kiểm tra thực địa / rút cờ / từ chối…"
                            />
                          </Field>
                          <ErrorNote error={reviewRemote.error} />
                          <div className="op-inline" style={{ flexWrap: 'wrap', gap: 8 }}>
                            <OpBtn
                              type="button"
                              variant="primary"
                              disabled={reviewRemote.isPending || r.status === 'Flagged'}
                              onClick={() => reviewRemote.mutate({ decision: 'Approve', note: reviewNote.trim() || null })}
                            >
                              <Check size={16} /> Duyệt đạt
                            </OpBtn>
                            {r.status === 'Flagged' && (
                              <OpBtn
                                type="button"
                                variant="outline"
                                disabled={reviewRemote.isPending || !reviewNote.trim()}
                                onClick={() => reviewRemote.mutate({ decision: 'WithdrawFlag', note: reviewNote.trim() })}
                              >
                                Rút cờ yêu cầu
                              </OpBtn>
                            )}
                            <OpBtn
                              type="button"
                              variant="outline"
                              disabled={reviewRemote.isPending || !reviewNote.trim()}
                              onClick={() => reviewRemote.mutate({ decision: 'RequestRetake', note: reviewNote.trim() })}
                            >
                              Yêu cầu chụp lại
                            </OpBtn>
                            <OpBtn
                              type="button"
                              variant="outline"
                              disabled={reviewRemote.isPending || !reviewNote.trim()}
                              onClick={() => reviewRemote.mutate({ decision: 'RequireOnSite', note: reviewNote.trim() })}
                            >
                              Yêu cầu kiểm tra thực địa
                            </OpBtn>
                            <OpBtn
                              type="button"
                              variant="danger"
                              disabled={reviewRemote.isPending || !reviewNote.trim()}
                              onClick={() => reviewRemote.mutate({ decision: 'Reject', note: reviewNote.trim() })}
                            >
                              <X size={16} /> Từ chối phiếu
                            </OpBtn>
                          </div>
                        </FormErrors></div>
                      </OpPanel>
                    )}
                  </>
                )}
                {accepted.length > 0 && (
                  <OpMore label="Cua đã đạt" count={accepted.length} defaultOpen={!open}>
                    <ul className="qc-lines">
                      {accepted.map((c) => {
                        const seq = orderByCode.get(c.crabCode)
                        return (
                          <li key={c.crabCode}>
                            <span>{seq ? <b>Con {seq} · </b> : null}<b className="op-mono">{shortCode(c.crabCode)}</b></span>
                            <span className="qc-lines__end">
                              {hasHolding && (c.currentSlotCode
                                ? <OpBadge tone="ok">Hộp {c.currentSlotCode}</OpBadge>
                                : c.inventoryStatus === 'Received' ? <OpBadge tone="info">Chờ xếp hộp</OpBadge> : null)}
                              <b>{num(c.receivedWeightG, 1)} g</b>
                            </span>
                          </li>
                        )
                      })}
                    </ul>
                  </OpMore>
                )}
                {rejectedNow.length > 0 && (
                  <OpMore label="Vừa loại" count={rejectedNow.length}>
                    <ul className="qc-lines">
                      {rejectedNow.map((i) => (
                        <li key={i.inspectionNo}>
                          <span><b>{num(i.weightG, 1)} g</b><small>{i.rejectReason}</small></span>
                          {openOnSite && mine && left > 0 && i.inspectionId && (
                            <OpBtn type="button" sm variant="ghost" onClick={() => setReplacingId(i.inspectionId ?? null)}>
                              Kiểm con đổi ngay
                            </OpBtn>
                          )}
                        </li>
                      ))}
                    </ul>
                  </OpMore>
                )}
              </FormErrors></div>

              <OpAside>
                <h2 className="rd-h3">Lô nguồn</h2>
                <OpKv items={[
                  { label: 'Nhà cung cấp', value: po?.supplierName ?? r.supplierName },
                  { label: 'Vùng xuất xứ', value: r.originNeedsReview ? 'Chưa khai riêng (cần rà soát)' : (r.originRegion || '—') },
                  { label: 'Ngày thu', value: formatDate(r.harvestedOn) },
                  { label: 'Thực giao', value: r.declaredWeightKg != null ? `${r.declaredCount} con · ${num(r.declaredWeightKg, 3)} kg` : `${r.declaredCount} con` },
                  ...(remote ? [
                    { label: 'Gửi duyệt lúc', value: formatDateTime(r.remoteSubmittedAt) },
                    { label: 'Hạn duyệt SLA', value: formatDateTime(r.remoteReviewDueAt) },
                  ] : []),
                ]} />
                <OpMore label="Chi tiết">
                  <OpKv items={[
                    ...(po?.agreedSpec ? [{ label: 'Quy cách thoả thuận', value: po.agreedSpec }] : []),
                    { label: 'Mã lô nguồn', value: <span className="op-mono">{shortCode(r.lotCode)}</span> },
                    { label: 'Đơn mua nguồn', value: <span className="op-mono">{shortCode(r.poNo)}</span> },
                    { label: 'Nhận lúc', value: formatDateTime(r.receivedAt) },
                    { label: 'Kiểm xong lúc', value: formatDateTime(r.completedAt) },
                    { label: 'Khối lượng tịnh đạt', value: `${num(((r.acceptedWeightExactG && r.acceptedWeightExactG > 0 ? r.acceptedWeightExactG : r.acceptedWeightG) ?? 0) / 1000, 3)} kg` },
                  ]} />
                </OpMore>
                <QcLocationCard location={myTask?.location} kind="IncomingInspection" />
                {openOnSite && mine && left > 0 && inspectionDetails}
                {openOnSite && mine && (
                  <OpBtn variant={left === 0 ? 'primary' : 'ghost'} full disabled={inspected === 0} onClick={() => setCompleting(true)}>
                    <CheckCircle2 size={18} /> Hoàn tất phiếu
                  </OpBtn>
                )}
              </OpAside>
            </div>

            {rejecting && (
              <OpConfirm
                title="Loại con cua này"
                sub={`Không đạt: ${fails.join(', ')}. Ghi rồi không sửa được.`}
                confirmLabel="Ghi: loại"
                variant="danger"
                pending={inspect.isPending}
                error={inspect.error}
                onConfirm={send}
                onClose={() => { inspect.reset(); setRejecting(false) }}
              />
            )}

                {completing && (
              <OpConfirm
                title="Hoàn tất phiếu"
                sub={shortCode(r.receiptNo)}
                confirmLabel={batch.data?.sourcingPolicy === 'CreditA1' && r.acceptedCount > 0 && left > 0 ? `Hoàn tất ${r.acceptedCount} con để nhận sau` : 'Hoàn tất'}
                pending={complete.isPending}
                error={complete.error}
                disabled={batch.data?.sourcingPolicy === 'CreditA1' && uninspected > 0 && discrepancyReason.trim().length < 3}
                onConfirm={() => {
                  const needsReason = batch.data?.sourcingPolicy === 'CreditA1' && uninspected > 0
                  complete.mutate(
                    needsReason
                      ? {
                        adjustedDeliveredCount: Math.max(0, inspected - replacementCount),
                        discrepancyReason: discrepancyReason.trim(),
                        confirmedDeliveredCount: inspected,
                        shortDeliveryReason: discrepancyReason.trim(),
                      }
                      : undefined,
                  )
                }}
                onClose={() => { complete.reset(); setCompleting(false) }}
              >
                <OpFacts items={[
                  { label: 'Đạt', value: `${r.acceptedCount} con`, tone: 'ok' },
                  { label: 'Loại', value: `${r.rejectedCount} con`, tone: r.rejectedCount > 0 ? 'danger' : undefined },
                  { label: 'Còn thiếu', value: `${left} con`, tone: left > 0 ? 'warn' : undefined },
                ]} />
                {left > 0 && <OpNote tone="info">Còn thiếu {left} con so với khai báo. Nếu hoàn tất ngay, chủ trại có thể lập phiếu nhận bù cho {left} con còn thiếu trên cùng đơn mua nguồn này.</OpNote>}
                {batch.data?.sourcingPolicy === 'CreditA1' && uninspected > 0 && (
                  <Field name="discrepancyReason" label={`Lý do lệch ${uninspected} con chưa kiểm (trên ${r.declaredCount} con khai báo)`} required>
                    <Input
                      value={discrepancyReason}
                      maxLength={300}
                      placeholder="VD: Vựa thực giao thiếu hoặc chủ trại đếm lại ít hơn khai báo"
                      onChange={(e) => setDiscrepancyReason(e.target.value)}
                    />
                  </Field>
                )}
              </OpConfirm>
            )}
          </div>
        )
      }}
    </QueryView>
  )
}
