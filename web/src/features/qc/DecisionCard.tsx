/* Thẻ của một quyết định phân hạng đang chờ: mã cua, số đo, đề xuất, ảnh của trạm và nút thao tác.
   Số đo thô, kết quả AI và thông tin lượt đo
   nằm trong phần gấp lại; extra là phần thêm ở cuối phần gấp đó.
   GET /api/measurement-sessions/{no}/measurements, …/images/white|red, GET /api/crab-units/{crabCode}. */
import type { ReactNode } from 'react'
import type { CrabUnitResponse, GradeDecisionResponse, GradeRuleSetResponse, SessionMeasurementsResponse } from '../../shared/api/api.gen'
import {
  AuthImage, OpBadge, OpFacts, OpKv, OpMore, OpNote, OpPanel, StatusBadge, formatDateTime, label, useGet, type Fact,
} from '../../shared/ui/console'
import { ConditionFormulaLink, GradingSource } from '../../shared/ui/GradingSource'
import { RoeSign } from '../../shared/ui/RoeSign'
import { nearHits, num } from './qc'
import { useSizeName } from '../../shared/api/useSizeName'
import { belowReason, fmtC, qualityAxis } from '../../shared/harvest/quality'
import { shortCode } from '../../shared/lib/shortCode'

const UNIT: Record<string, string> = { cm2: 'cm²', 'g/cm3': 'g/cm³' }
const unit = (code: string) => UNIT[code] ?? code
const pct = (confidence: number | null) => (confidence === null ? '' : ` · ${num(confidence * 100, 0)}%`)

export function DecisionCard({ decision: d, ruleSet, children, extra }: {
  decision: GradeDecisionResponse
  /** Bộ quy tắc mà quyết định đã dùng; có thì chỉ ra số đo nào sát ngưỡng nào. */
  ruleSet: GradeRuleSetResponse | undefined
  children?: ReactNode
  extra?: ReactNode
}) {
  const sessionPath = `/api/measurement-sessions/${encodeURIComponent(d.sessionNo)}`
  const measured = useGet<SessionMeasurementsResponse>(`${sessionPath}/measurements`)
  const crab = useGet<CrabUnitResponse>(`/api/crab-units/${encodeURIComponent(d.crabCode)}`, undefined, { retry: false })
  const near = nearHits(d, ruleSet)
  const sizeName = useSizeName(ruleSet?.crabType)
  const s = measured.data?.session
  const width = measured.data?.values.filter(v => v.metric === 'CarapaceWidthCm').at(-1)?.value
  const showCondition = d.cIndex != null || d.holdReasons.includes('CaliperRequired') || ruleSet?.rules.some(rule => rule.metric === 'CIndex')

  /** Một ô số: nhãn kèm ngưỡng đang sát, ô vàng khi sát ngưỡng, ô đỏ khi chưa có số. */
  const fact = (metric: string, name: string, value: number | null, digits: number, suffix: string): Fact => {
    const hit = near.find((h) => h.metric === metric)
    return {
      label: hit ? `${name} · sát ngưỡng ${num(hit.bound, 4)}` : name,
      value: value === null ? 'Chưa có' : `${num(value, digits)} ${suffix}`,
      tone: value === null ? 'danger' : hit ? 'warn' : undefined,
    }
  }

  return (
    <OpPanel accent>
      <div className="qc-head">
        <div>
          <b className="qc-code">Con <span>{shortCode(d.crabCode)}</span></b>
          {s?.gradeAiTag && s.gradeAiTag !== d.crabCode && <small className="rd-muted">GradeAI · {shortCode(s.gradeAiTag)}</small>}
          {crab.data?.currentSlotCode && <small className="rd-muted">Hộp {crab.data.currentSlotCode}</small>}
        </div>
        <span className="op-inline">
          {d.holdReasons.length === 0
            ? <StatusBadge kind="grade" value={d.status} />
            : d.holdReasons.map((code) => <StatusBadge key={code} kind="holdReason" value={code} />)}
        </span>
      </div>

      {d.holdReasons.includes('WeightSuspect') && <OpNote tone="danger">
        Khối lượng {d.weightG?.toLocaleString('vi-VN') ?? '—'} g bất thường: dưới 30 g, trên 1.000 g (hiếm với cua thương phẩm) hoặc không khớp chiều dài mai
        {d.carapaceLengthCm != null ? ` ${d.carapaceLengthCm.toLocaleString('vi-VN')} cm` : ''}. Người nuôi đã gửi dù có cảnh báo; cân lại con cua trước khi duyệt.
      </OpNote>}

      <div className="qc-proposal">
        <span className="rd-eyebrow">Đề xuất phân hạng</span>
        <span className="op-inline">
          {d.proposedSize ? <OpBadge tone={d.proposedSize === 'OUT' ? 'warn' : 'mute'}>{sizeName(d.proposedSize)}</OpBadge> : <OpBadge tone="warn">Chưa có size</OpBadge>}
          <GradingSource topic="size" />
        </span>
        <span className="op-inline">
          {d.proposedGrade ? <>{qualityAxis(d)}: <StatusBadge kind="gradeCode" value={d.proposedGrade} /></> : <OpBadge tone="warn">Chưa có hạng</OpBadge>}
          <GradingSource topic="grade" passMark={d.cPassMark} />
        </span>
        {d.proposedGrade === 'BELOW' && belowReason(d) && <span className="rd-muted">Chưa đạt vì {belowReason(d)}, không phải vì khoảng cân.</span>}
        {s?.stationCode && <OpBadge>Trạm {s.stationCode}</OpBadge>}
        {s?.procedure === 'Manual' && <OpBadge>Đo tay</OpBadge>}
        {measured.data?.inferences.some(inf => inf.isSimulated) && <OpBadge tone="info">AI giả lập</OpBadge>}
      </div>

      <OpFacts items={[
        fact('WeightG', 'Khối lượng', d.weightG, 1, 'g'),
        fact('CarapaceLengthCm', 'Dài mai', d.carapaceLengthCm, 2, 'cm'),
        ...(width == null ? [] : [fact('CarapaceWidthCm', 'Rộng mai', width, 2, 'cm')]),
        ...(s?.tofMm == null ? [] : [fact('TofMm', 'Khoảng cách cảm biến', s.tofMm, 0, 'mm')]),
        ...(d.edgeBandMm == null ? [] : [fact('EdgeBandMm', 'Dải mép soi đỏ', d.edgeBandMm, 2, 'mm')]),
        ...(showCondition ? [
          { ...fact('CIndex', 'Chỉ số C', d.cIndex, 4, 'g/cm³'), labelExtra: <GradingSource topic="condition" alignEnd /> },
        ] : []),
      ]} />
      {showCondition && <p className="qc-formula"><ConditionFormulaLink /></p>}

      {s && (s.hasWhiteImage || s.hasRedImage) && (
        <div className="qc-shots">
          {s.hasWhiteImage && <figure>
            <AuthImage path={`${sessionPath}/images/white`} alt={`Ảnh đèn trắng của ${shortCode(d.crabCode)}`} />
            <figcaption>Đèn trắng · Đo kích thước mai</figcaption>
          </figure>}
          {s.hasRedImage && <figure>
            <AuthImage path={`${sessionPath}/images/red`} alt={`Ảnh soi gạch của ${shortCode(d.crabCode)}`} />
            <figcaption>Ảnh soi gạch · QC đánh giá<GradingSource topic="roe" alignEnd /> <RoeSign value={s.roeSign} /></figcaption>
          </figure>}
        </div>
      )}

      {d.holdReasons.includes('QcHold') && d.reason && <OpNote>Lý do giữ lại: {d.reason}</OpNote>}

      {children}

      <OpMore label="Số đo, AI và lượt đo">
        {measured.data && measured.data.values.length > 0 && (
          <ul className="qc-lines">
            {measured.data.values.map((v, i) => (
              <li key={`${v.metric}-${i}`}>
                <span>
                  <b>{label('metric', v.metric)}</b>
                  <small>
                    {label('measureMethod', v.method)}{pct(v.confidence)}
                    {v.method === 'Scale' && v.verificationStatus !== 'Verified' ? ' · cân chưa hiệu chuẩn' : ''}
                  </small>
                </span>
                <span className="qc-lines__end"><b>{num(v.value)} {unit(v.unit)}</b></span>
              </li>
            ))}
          </ul>
        )}
        {measured.data && measured.data.inferences.length > 0 && (
          <ul className="qc-lines">
            {measured.data.inferences.map((inf) => (
              <li key={inf.imageKind}>
                <span>
                  <b>AI · {inf.imageKind === 'White' ? 'đèn trắng' : 'soi đỏ'}</b>
                  <small>{inf.modelName} {inf.modelVersion}{pct(inf.confidence)}{inf.errorReason ? ` · ${inf.errorReason}` : ''}</small>
                </span>
                <span className="qc-lines__end">
                  {inf.isSimulated && <OpBadge tone="info">Giả lập</OpBadge>}
                  <StatusBadge kind="imageQuality" value={inf.imageQuality} />
                  <StatusBadge kind="ai" value={inf.status} />
                </span>
              </li>
            ))}
          </ul>
        )}
        <OpKv items={[
          { label: 'Theo chỉ số C', value: d.proposedCLevel ? label('gradeCode', d.proposedCLevel) + (d.cIndex != null && d.cPassMark != null ? ` (C ${fmtC(d.cIndex)}, cần từ ${fmtC(d.cPassMark)})` : '') : null },
          { label: 'Phán quyết gạch (QC)', value: d.roeAssessment ? label('roeAssessment', d.roeAssessment) : null },
          { label: 'Theo soi đỏ', value: d.proposedSensory ? label('gradeCode', d.proposedSensory) : null },
          { label: 'Cách đo', value: s ? (s.procedure === 'Manual' ? 'Đo tay' : `Trạm ${s.stationCode ?? ''}`) : null },
          { label: 'Đo lúc', value: formatDateTime(s?.capturedAt ?? s?.receivedAt) },
          { label: 'Lúc nhận', value: crab.data?.receivedWeightG != null ? `${num(crab.data.receivedWeightG, 1)} g · ${label('sex', crab.data.sex)}` : null },
          { label: 'Lô nguồn', value: crab.data?.originRegion },
          { label: 'Lượt đo', value: <span className="op-mono">{shortCode(d.sessionNo)}</span> },
          { label: 'Bộ quy tắc', value: `Phiên bản ${d.ruleSetVersion} · đề xuất ${d.versionNo}` },
        ].filter((i) => i.value !== null && i.value !== undefined && i.value !== '')} />
        {extra}
      </OpMore>
    </OpPanel>
  )
}
