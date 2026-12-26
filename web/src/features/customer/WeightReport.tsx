import { useState } from 'react'
import { Download, Scale } from '../../shared/ui/icons'
import { useGet, useSend } from '../../shared/api/hooks'
import { useSpecName } from '../../shared/api/useSizeName'
import { errorMessage, http } from '../../shared/api/http'
import type { ShipmentLineResponse } from '../../shared/api/api.gen'
import { ErrorNote, FormErrors, DecimalInput, Field, Input, formatDateTime, label, OpBtn, OpError, OpLoading, OpNote, OpTable, Select } from '../../shared/ui/console'
import { shortCode } from '../../shared/lib/shortCode'

type WeighedCrab = { crabCode: string; lineId: number; size: string | null; grade: string | null; weightG: number | null; measuredAt: string | null; source: string }
type ReweighResult = { crabCode: string; measuredAt: string; source: string; netG: number }
type WeightReportData = { reweighs: ReweighResult[]; lines: ShipmentLineResponse[]; crabs: WeighedCrab[]; dispatchedAt: string; receiptAt: string | null }
const quantity = new Intl.NumberFormat('vi-VN', { maximumFractionDigits: 3 })

/** Hao hụt (%) tính trên số con thực nhận, như máy chủ: con giao thiếu đã ghi riêng nên không tính là hao hụt. */
function lossPct(l: ShipmentLineResponse) {
  if (!l.dispatchedKg || !l.dispatchedCrabs || !l.receivedCrabs || l.receivedKg == null) return null
  const expected = l.dispatchedKg * l.receivedCrabs / l.dispatchedCrabs
  return Math.round((expected - l.receivedKg) / expected * 1000) / 10
}

export function WeightReport({ shipmentNo, canReweigh, lossLimitPct }: { shipmentNo: string; canReweigh: boolean; lossLimitPct?: number }) {
  const { specName, sizeText } = useSpecName()
  const [open, setOpen] = useState(false)
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const path = '/api/shipments/' + encodeURIComponent(shipmentNo) + '/weight-report'
  const report = useGet<WeightReportData>(open ? path : null)
  const [crabCode, setCrabCode] = useState('')
  const [source, setSource] = useState('')
  const [netG, setNetG] = useState<number | null>(null)
  const [requestId, setRequestId] = useState(() => crypto.randomUUID())
  const reweigh = useSend<void, { crabCode: string; netG: number; source: string; requestId: string }>('post',
    '/api/shipments/' + encodeURIComponent(shipmentNo) + '/reweigh',
    { success: 'Đã ghi thêm lần cân.', quietError: true, onSuccess: () => { setCrabCode(''); setNetG(null); setRequestId(crypto.randomUUID()) } })
  const data = report.data
  async function download() {
    setPending(true)
    setError('')
    try {
      const result = await http.get<Blob>(path + '/excel', { responseType: 'blob' })
      const href = URL.createObjectURL(result.data)
      const a = document.createElement('a')
      a.href = href
      a.download = 'Phieu-can-' + shipmentNo + '.xlsx'
      a.click()
      window.setTimeout(() => URL.revokeObjectURL(href), 1000)
    } catch (e) { setError(errorMessage(e)) } finally { setPending(false) }
  }
  return <section className="op-form">
    <div><OpBtn variant="ghost" sm aria-expanded={open} onClick={() => setOpen(!open)}><Scale size={16}/>{open ? 'Thu gọn phiếu cân' : 'Xem phiếu đối chiếu cân'}</OpBtn></div>
    {open && (report.isError ? <OpError error={report.error} onRetry={() => void report.refetch()}/> : !data ? <OpLoading label="Đang tải phiếu cân…" /> : <>
      <p className="rd-muted">Xuất {formatDateTime(data.dispatchedAt)} · {data.receiptAt ? 'Nhận ' + formatDateTime(data.receiptAt) : 'Chờ cân nhận'}</p>
      <OpTable rows={data.lines} rowKey={l => l.lineId} columns={[
        { key: 'spec', header: 'Quy cách', cell: l => specName(l.specCode) },
        { key: 'out', header: 'Xuất (kg)', num: true, cell: l => l.dispatchedKg == null ? '—' : quantity.format(l.dispatchedKg) },
        { key: 'in', header: 'Nhận (kg)', num: true, cell: l => l.receivedKg == null ? '—' : quantity.format(l.receivedKg) },
        { key: 'diff', header: 'So với lúc xuất', cell: l => l.transportLossKg == null || !l.dispatchedKg ? '—' : l.transportLossKg === 0 ? 'Khớp' :
          (l.transportLossKg > 0 ? 'Thiếu ' : 'Dư ') + quantity.format(Math.abs(l.transportLossKg)) + ' kg (' + quantity.format(Math.abs(l.transportLossKg) * 100 / l.dispatchedKg) + '%)' },
      ]}/>
      {lossLimitPct != null && data.lines.some(l => (lossPct(l) ?? 0) > lossLimitPct) &&
        <OpNote tone="warn">Hao hụt vận chuyển vượt ngưỡng {quantity.format(lossLimitPct)}%: {data.lines.filter(l => (lossPct(l) ?? 0) > lossLimitPct)
          .map(l => `${specName(l.specCode)} hụt ${quantity.format(lossPct(l)!)}%`).join(', ')}. Quản trị đã được báo để kiểm tra.</OpNote>}
      <details><summary>Cân lúc phân hạng · {data.crabs.length} con · {quantity.format(data.crabs.reduce((n,c) => n + (c.weightG ?? 0), 0) / 1000)} kg đã ghi</summary>
        <OpTable rows={data.crabs} rowKey={c => c.crabCode} columns={[
          { key: 'id', header: 'Mã cua', cell: c => shortCode(c.crabCode) },
          { key: 'grade', header: 'Khoảng cân · Hạng QC', cell: c => [sizeText(data.lines.find(l => l.lineId === c.lineId)?.specCode, c.size), c.grade === 'BELOW' ? 'Loại 2' : c.grade && label('gradeCode', c.grade)].filter(Boolean).join(' · ') || '—' },
          { key: 'at', header: 'Giờ cân', cell: c => formatDateTime(c.measuredAt) },
          { key: 'g', header: 'Khối lượng (g)', num: true, cell: c => c.weightG == null ? '—' : quantity.format(c.weightG) },
        ]}/>
      </details>
      {data.reweighs?.length > 0 && <OpTable rows={data.reweighs.map((v,i) => ({ ...v, i }))} rowKey={v => v.i} columns={[
        { key: 'id', header: 'Cua cân lại', cell: v => shortCode(v.crabCode) },
        { key: 'g', header: 'Cân lại (g)', cell: v => quantity.format(v.netG) },
        { key: 'at', header: 'Ghi lúc', cell: v => formatDateTime(v.measuredAt) },
        { key: 'src', header: 'Nguồn cân', cell: v => v.source },
      ]}/>}
      {canReweigh && <details><summary>Ghi lần cân lại từng con</summary>
        <form className="op-form" onSubmit={e => { e.preventDefault(); if (netG) reweigh.mutate({ crabCode, netG, source, requestId }) }}><FormErrors error={reweigh.error}>
          <Field name="crabCode" label="Con cua cân lại">
            <Select required value={crabCode} onChange={e => { setCrabCode(e.target.value); setRequestId(crypto.randomUUID()) }}>
              <option value="">Chọn con cua</option>
              {data.crabs.map(c => <option key={c.crabCode} value={c.crabCode}>{[shortCode(c.crabCode), c.weightG != null && `${quantity.format(c.weightG)} g`].filter(Boolean).join(' · ')}</option>)}
            </Select>
          </Field>
          <Field name="netG" label="Khối lượng tịnh"><DecimalInput value={netG} unit="g" onChange={v => { setNetG(v); setRequestId(crypto.randomUUID()) }} /></Field>
          <Field name="source" label="Nguồn cân"><Input value={source} maxLength={100} placeholder="Ví dụ: cân tại nơi nhận" onChange={e => { setSource(e.target.value); setRequestId(crypto.randomUUID()) }} /></Field>
          <ErrorNote error={reweigh.error} />
          <div><OpBtn sm type="submit" disabled={!crabCode || !netG || !source.trim() || reweigh.isPending}>Lưu lần cân</OpBtn></div>
        </FormErrors></form>
      </details>}
      {error && <OpNote tone="danger">{error}</OpNote>}
      <div><OpBtn sm variant="ghost" disabled={pending} onClick={() => void download()}><Download size={16}/>{pending ? 'Đang tải…' : 'Tải Excel'}</OpBtn></div>
    </>)}
  </section>
}
