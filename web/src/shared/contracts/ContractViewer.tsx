import { useEffect, useState } from 'react'
import { Download, FileSignature, Undo2, Upload } from '../ui/icons'
import type { ContractResponse } from '../api/api.gen'
import { formatDateTime, formatVnd } from '../lib/format'
import { Field, OpConfirm, OpFlow, OpKv, OpLoading, StatusBadge, type FlowStep } from '../ui/console/parts'
import { OpBadge, OpBtn, OpMore, OpNote } from '../ui/console/ui'
import { scanPending, useContractPdf } from './contractsApi'
import './contracts.css'

const MAX_SCAN_BYTES = 10 * 1024 * 1024

/** Đường ký tay rồi tải bản quét (Điều 24.3 mẫu CT-2026-03); trang gọi truyền vào khi người xem là một bên ký. */
export type ScanActions = {
  onSubmit: (file: File) => void
  onWithdraw: () => void
  pending: boolean
  error: string | null
}

/**
 * Xem hợp đồng góp vốn: ghi chú pháp lý của bản demo, các bước ký theo thứ tự (người nuôi trước, nhà đầu tư sau),
 * file PDF hiện hành. Không có khung bao: đặt trong OpPanel hoặc OpModal của trang gọi.
 * Có `scan` thì người xem chọn Ký số hoặc Ký tay (in, ký, quét rồi tải lên, Admin đối chiếu). Bấm ký số thì mở hộp xác nhận rồi mới gọi onSign.
 */
export function ContractViewer({ contract, onSign, signing = false, signError, scan, pdfHeight = 480 }: {
  contract: ContractResponse
  onSign?: () => void
  signing?: boolean
  signError?: string | null
  scan?: ScanActions
  pdfHeight?: number
}) {
  const pdf = useContractPdf(contract.contractId, contract.currentHash)
  const [confirming, setConfirming] = useState(false)
  const waitingScan = scanPending(contract)
  const open = contract.status !== 'FullySigned' && contract.status !== 'Void'
  const [method, setMethod] = useState<'digital' | 'hand'>(waitingScan ? 'hand' : 'digital')
  const [file, setFile] = useState<File | null>(null)
  const tooLarge = !!file && file.size > MAX_SCAN_BYTES

  // Ký xong thì API trả canSign = false: đóng hộp xác nhận.
  useEffect(() => {
    if (!contract.canSign) setConfirming(false)
  }, [contract.canSign])
  // Gửi hoặc rút bản quét xong (file hiện hành đổi): bỏ file đã chọn.
  useEffect(() => setFile(null), [contract.currentHash])

  const parties: { role: string; label: string; name: string }[] = [
    { role: 'Operator', label: 'Người nuôi', name: contract.operatorName },
    { role: 'Investor', label: 'Nhà đầu tư', name: contract.investorName },
  ]
  const steps: FlowStep[] = parties.map((p) => {
    const signed = contract.signatures.find((s) => s.role === p.role)
    const waiting = contract.nextSigner === p.role
    return {
      title: `${p.label}: ${p.name}`,
      sub: signed
        ? `Đã ký ${formatDateTime(signed.signedAt)}`
        : contract.status === 'Void' ? 'Hợp đồng đã huỷ'
          : waitingScan ? 'Ký tay trên bản quét'
            : waiting ? 'Đang chờ ký' : contract.status === 'FullySigned' ? 'Đã ký ngoài hệ thống' : 'Chưa tới lượt',
      state: signed || contract.status === 'FullySigned' ? 'done' : contract.status === 'Void' ? 'bad' : waiting || waitingScan ? 'now' : 'todo',
    }
  })
  if (waitingScan || (contract.status === 'FullySigned' && contract.signingMethod === 'OfflineUpload')) {
    steps.push({
      title: 'Admin đối chiếu chữ ký',
      sub: waitingScan ? 'Đang chờ Admin xem bản quét' : `Đã xác nhận ${contract.fullySignedAt ? formatDateTime(contract.fullySignedAt) : ''}`,
      state: waitingScan ? 'now' : 'done',
    })
  }

  const chooser = !!scan && open && !waitingScan
  const pickFile = (
    <Field label="Bản quét (PDF)" required hint="Tối đa 10 MB" error={tooLarge ? 'Tệp lớn hơn 10 MB.' : undefined}>
      <input key={contract.currentHash} className="op-input" type="file" accept="application/pdf" onChange={(e) => setFile(e.target.files?.[0] ?? null)} />
    </Field>
  )

  return (
    <div className="op-stack">
      <OpNote tone="danger">{contract.legalNotice}</OpNote>

      <OpKv items={[
        { label: 'Số hợp đồng', value: <span className="op-mono">{contract.contractNo}</span> },
        { label: 'Lô', value: contract.batchCode },
        { label: 'Vốn góp', value: formatVnd(contract.amount) },
        { label: 'Trạng thái', value: waitingScan ? <OpBadge tone="info">Chờ Admin đối chiếu</OpBadge> : <StatusBadge kind="contract" value={contract.status} /> },
      ]} />

      <OpFlow steps={steps} />

      {chooser && (
        <div className="op-inline" role="group" aria-label="Cách ký">
          <button type="button" className="rd-btn rd-btn--ghost rd-btn--sm" aria-pressed={method === 'digital'} onClick={() => setMethod('digital')}>Ký số</button>
          <button type="button" className="rd-btn rd-btn--ghost rd-btn--sm" aria-pressed={method === 'hand'} onClick={() => setMethod('hand')}>Ký tay, tải bản quét</button>
        </div>
      )}

      {chooser && method === 'hand' && scan && (
        <div className="ct-hand">
          <ol className="ct-hand__steps">
            <li>Tải file PDF bên dưới và in ra.</li>
            <li>Ký tay vào ô của bạn ở trang cuối. Bản quét cần đủ chữ ký hai Bên.</li>
            <li>Quét thành một file PDF rồi gửi lên đây.</li>
            <li>Admin đối chiếu chữ ký rồi xác nhận.</li>
          </ol>
          {pickFile}
          {scan.error && <OpNote tone="danger">{scan.error}</OpNote>}
          <div className="op-formfoot">
            <OpBtn disabled={!file || tooLarge || scan.pending} onClick={() => { if (file) scan.onSubmit(file) }}>
              <Upload size={16} /> {scan.pending ? 'Đang gửi…' : 'Gửi bản quét'}
            </OpBtn>
          </div>
        </div>
      )}

      {scan && waitingScan && (
        <div className="ct-hand">
          <OpNote tone="info">Đã gửi bản ký tay. Admin đang đối chiếu chữ ký của hai Bên.</OpNote>
          {scan.error && <OpNote tone="danger">{scan.error}</OpNote>}
          <OpMore label="Gửi bản khác hoặc quay lại ký số">
            {pickFile}
            <div className="op-inline">
              <OpBtn sm disabled={!file || tooLarge || scan.pending} onClick={() => { if (file) scan.onSubmit(file) }}><Upload size={15} /> Gửi bản mới</OpBtn>
              <OpBtn sm variant="ghost" disabled={scan.pending} onClick={() => { setMethod('digital'); scan.onWithdraw() }}><Undo2 size={15} /> Rút bản quét, ký số</OpBtn>
            </div>
          </OpMore>
        </div>
      )}

      {pdf.error && <p className="rd-muted">Chưa xem được file PDF của hợp đồng này.</p>}
      {!pdf.error && !pdf.url && <OpLoading label="Đang tải file hợp đồng…" />}
      {pdf.url && (
        <>
          <iframe className="ct-pdf" title={`Hợp đồng ${contract.contractNo}`} src={pdf.url} style={{ height: pdfHeight }} />
          <div className="op-between">
            <a className="rd-btn rd-btn--ghost rd-btn--sm" href={pdf.url} download={`${contract.contractNo}.pdf`}><Download size={15} /> Tải file PDF</a>
            <a className="op-link" href={pdf.url} target="_blank" rel="noopener">Mở ở tab mới</a>
          </div>
        </>
      )}

      <OpMore label="Chi tiết kỹ thuật">
        <OpKv items={[
          { label: 'Mẫu hợp đồng', value: contract.templateVersion },
          { label: 'Cách ký', value: contract.signingMethod === 'OfflineUpload' ? 'Ký tay, bản quét' : 'Ký số' },
        ]} />
      </OpMore>

      {signError && !confirming && <OpNote tone="danger">{signError}</OpNote>}
      {onSign && contract.canSign && (!chooser || method === 'digital') && (
        <div className="op-formfoot">
          <OpBtn onClick={() => setConfirming(true)} disabled={signing}><FileSignature size={17} /> Ký số hợp đồng</OpBtn>
        </div>
      )}
      {chooser && method === 'digital' && !contract.canSign && contract.nextSigner && (
        <p className="rd-muted">Đang chờ {contract.nextSigner === 'Operator' ? 'người nuôi' : 'nhà đầu tư'} ký số.</p>
      )}

      {confirming && onSign && (
        <OpConfirm
          title={`Ký số hợp đồng ${contract.contractNo}`}
          sub={`Lô ${contract.batchCode} · vốn góp ${formatVnd(contract.amount)}`}
          confirmLabel="Ký số"
          pending={signing}
          onConfirm={onSign}
          onClose={() => setConfirming(false)}
        >
          <p className="rd-muted">Sau khi ký không sửa được nội dung hợp đồng.</p>
          {signError && <OpNote tone="danger">{signError}</OpNote>}
        </OpConfirm>
      )}
    </div>
  )
}
