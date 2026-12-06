import { useEffect, useId, useRef, useState, type ReactNode } from 'react'
import { Check, Download, FileSignature, FileUp, Undo2, Upload } from '../ui/icons'
import type { ContractResponse } from '../api/api.gen'
import { formatDateTime, formatVnd } from '../lib/format'
import { Field, OpConfirm, OpFlow, OpKv, OpLoading, StatusBadge, type FlowStep } from '../ui/console/parts'
import { OpBadge, OpBtn, OpMore, OpNote } from '../ui/console/ui'
import { scanPending, useContractPdf } from './contractsApi'
import './contracts.css'

const MAX_SCAN_BYTES = 10 * 1024 * 1024

/** Đường tải lên hợp đồng đã ký ngoài hệ thống (USB token hoặc ký tay rồi quét); trang gọi truyền vào khi người xem là một bên ký. */
export type ScanActions = {
  onSubmit: (file: File) => void
  onWithdraw: () => void
  pending: boolean
  error: string | null
}

type StepState = 'done' | 'now' | 'todo'

/**
 * Xem hợp đồng góp vốn: ghi chú pháp lý của bản demo, ai đã ký (người nuôi trước, nhà đầu tư sau), file PDF hiện hành.
 * Không có khung bao: đặt trong OpPanel hoặc OpModal của trang gọi.
 * Có `scan` (người xem là một bên ký) thì chia ba bước: 1 xem và tải hợp đồng về, 2 ký (ký số bằng USB token hay phần mềm,
 * hoặc ký tay rồi quét) và tải file đã ký lên, 3 chờ Admin duyệt. Đường này không có nút ký số trên hệ thống.
 * Không có `scan` mà có `onSign`: bấm ký số thì mở hộp xác nhận rồi mới gọi onSign.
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
  const offline = contract.signingMethod === 'OfflineUpload'
  const [file, setFile] = useState<File | null>(null)
  const tooLarge = !!file && file.size > MAX_SCAN_BYTES
  /** Ô chọn tệp của trình duyệt được ẩn đi; người dùng bấm nút "Chọn file PDF" để mở hộp chọn tệp. */
  const fileInput = useRef<HTMLInputElement>(null)
  const fileInputId = useId()

  // Ký xong thì API trả canSign = false: đóng hộp xác nhận.
  useEffect(() => {
    if (!contract.canSign) setConfirming(false)
  }, [contract.canSign])
  // Gửi hoặc rút file đã ký xong (file hiện hành đổi): bỏ file đã chọn.
  useEffect(() => setFile(null), [contract.currentHash])

  const parties: { role: string; label: string; name: string }[] = [
    { role: 'Operator', label: 'Người nuôi', name: contract.operatorName },
    { role: 'Investor', label: 'Nhà đầu tư', name: contract.investorName },
  ]
  const signers: FlowStep[] = parties.map((p) => {
    const signed = contract.signatures.find((s) => s.role === p.role)
    const waiting = contract.nextSigner === p.role
    return {
      title: `${p.label}: ${p.name}`,
      sub: signed
        ? `Đã ký ${formatDateTime(signed.signedAt)}`
        : contract.status === 'Void' ? 'Hợp đồng đã huỷ'
          : waitingScan ? 'Ký trên file đã gửi'
            : waiting ? 'Đang chờ ký' : contract.status === 'FullySigned' ? 'Đã ký ngoài hệ thống' : 'Chưa tới lượt',
      state: signed || contract.status === 'FullySigned' ? 'done' : contract.status === 'Void' ? 'bad' : waiting || waitingScan ? 'now' : 'todo',
    }
  })

  const header = (
    <>
      <OpNote tone="danger">{contract.legalNotice}</OpNote>
      <OpKv items={[
        { label: 'Số hợp đồng', value: <span className="op-mono">{contract.contractNo}</span> },
        { label: 'Lô', value: contract.batchCode },
        { label: 'Vốn góp', value: formatVnd(contract.amount) },
        { label: 'Trạng thái', value: waitingScan ? <OpBadge tone="info">Chờ duyệt</OpBadge> : <StatusBadge kind="contract" value={contract.status} /> },
      ]} />
    </>
  )

  const pdfBlock = (
    <>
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
    </>
  )

  const technical = (
    <OpMore label="Chi tiết kỹ thuật">
      <OpKv items={[
        { label: 'Mẫu hợp đồng', value: contract.templateVersion },
        { label: 'Cách ký', value: offline ? 'Tải lên file đã ký' : 'Ký số' },
      ]} />
    </OpMore>
  )

  const signButton = onSign && contract.canSign
    ? <OpBtn onClick={() => setConfirming(true)} disabled={signing}><FileSignature size={17} /> Ký số hợp đồng</OpBtn>
    : null

  const confirmDialog = confirming && onSign && (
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
  )

  // Người xem không phải một bên ký (Admin, người nuôi xem lại): ai đã ký, file PDF, nút ký số nếu tới lượt.
  if (!scan) {
    const steps = offline && contract.status === 'FullySigned'
      ? [...signers, { title: 'Admin đối chiếu chữ ký', sub: `Đã duyệt ${contract.fullySignedAt ? formatDateTime(contract.fullySignedAt) : ''}`, state: 'done' as const }]
      : signers
    return (
      <div className="op-stack">
        {header}
        <OpFlow steps={steps} />
        {pdfBlock}
        {technical}
        {signError && !confirming && <OpNote tone="danger">{signError}</OpNote>}
        {signButton && <div className="op-formfoot">{signButton}</div>}
        {confirmDialog}
      </div>
    )
  }

  // Bên ký: 1 xem hợp đồng, 2 ký, 3 chờ duyệt.
  const stage = contract.status === 'Void' ? 0 : contract.status === 'FullySigned' ? 4 : waitingScan ? 3 : 2
  const state = (n: 1 | 2 | 3): StepState => {
    if (stage === 0) return 'todo'
    if (n === 1) return stage >= 3 ? 'done' : 'now'
    return stage > n ? 'done' : stage === n ? 'now' : 'todo'
  }
  const pickFile = (
    <Field label="Hợp đồng đã ký (PDF)" required htmlFor={fileInputId} hint="Tối đa 10 MB" error={tooLarge ? 'Tệp lớn hơn 10 MB.' : undefined}>
      <div className="ct-file">
        <input ref={fileInput} id={fileInputId} key={contract.currentHash} className="ct-file__input" type="file" accept="application/pdf" tabIndex={-1}
          onChange={(e) => setFile(e.target.files?.[0] ?? null)} />
        <OpBtn type="button" variant="ghost" onClick={() => fileInput.current?.click()}>
          <FileUp size={16} /> {file ? 'Chọn file khác' : 'Chọn file PDF'}
        </OpBtn>
        <span className={`ct-file__name${file ? '' : ' rd-muted'}`}>
          {file ? `${file.name} · ${(file.size / 1024 / 1024).toLocaleString('vi-VN', { maximumFractionDigits: 1 })} MB` : 'Chưa chọn file'}
        </span>
      </div>
    </Field>
  )
  const send = (label: string, sm = false) => (
    <OpBtn sm={sm} disabled={!file || tooLarge || scan.pending} onClick={() => { if (file) scan.onSubmit(file) }}>
      <Upload size={sm ? 15 : 16} /> {scan.pending ? 'Đang gửi…' : label}
    </OpBtn>
  )
  return (
    <div className="op-stack">
      {header}

      <CtStep no={1} title="Xem hợp đồng" state={state(1)}>
        {pdfBlock}
      </CtStep>

      <CtStep no={2} title="Ký và tải file đã ký lên" state={state(2)}>
        <OpFlow steps={signers} />
        {stage === 2 && (
          <>
            <OpNote tone="info">Tải file ở bước 1 về, ký số (USB token, phần mềm ký số) hoặc in ra ký tay rồi quét thành PDF. File cần đủ chữ ký hai Bên.</OpNote>
            {contract.nextSigner === 'Operator' && <p className="rd-muted">Người nuôi ký trước, bạn ký sau.</p>}
            {pickFile}
            {scan.error && <OpNote tone="danger">{scan.error}</OpNote>}
            <div>{send('Gửi hợp đồng đã ký')}</div>
          </>
        )}
        {stage === 3 && (
          <>
            <p>Đã gửi hợp đồng đã ký.</p>
            {scan.error && <OpNote tone="danger">{scan.error}</OpNote>}
            <OpMore label="Gửi file khác hoặc rút lại">
              {pickFile}
              <div className="op-inline">
                {send('Gửi file mới', true)}
                <OpBtn sm variant="ghost" disabled={scan.pending} onClick={scan.onWithdraw}><Undo2 size={15} /> Rút lại</OpBtn>
              </div>
            </OpMore>
          </>
        )}
      </CtStep>

      <CtStep no={3} title="Chờ duyệt" state={state(3)} last>
        {stage === 0 && <p className="rd-muted">Hợp đồng đã huỷ.</p>}
        {stage === 2 && <p className="rd-muted">Gửi xong, Admin đối chiếu chữ ký rồi duyệt.</p>}
        {stage === 3 && <OpNote tone="info">Admin đang đối chiếu chữ ký trên file bạn gửi.</OpNote>}
        {stage === 4 && (
          <OpNote tone="ok">
            {offline ? 'Admin đã duyệt hợp đồng đã ký' : 'Hợp đồng đủ chữ ký hai Bên'}
            {contract.fullySignedAt ? ` · ${formatDateTime(contract.fullySignedAt)}` : ''}.
          </OpNote>
        )}
      </CtStep>

      {technical}
    </div>
  )
}

/** Một bước trong khung hợp đồng của bên ký: số thứ tự (dấu tích khi xong), tên bước, nội dung. */
function CtStep({ no, title, state, last = false, children }: { no: number; title: string; state: StepState; last?: boolean; children: ReactNode }) {
  return (
    <div className={`ct-step is-${state}${last ? ' ct-step--last' : ''}`}>
      <h3 className="ct-step__head">
        <span className="ct-step__dot" aria-hidden="true">{state === 'done' ? <Check size={14} /> : no}</span>
        Bước {no}. {title}
      </h3>
      <div className="ct-step__body">{children}</div>
    </div>
  )
}
