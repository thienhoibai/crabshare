import { useEffect, useState, type ReactNode } from 'react'
import { Check, Download, FileSignature, Undo2 } from '../ui/icons'
import type { CapitalConfirmationResponse, ContractResponse } from '../api/api.gen'
import { formatDateTime, formatVnd } from '../lib/format'
import { Checkbox, OpConfirm, OpFlow, OpKv, OpLoading, StatusBadge, type FlowStep } from '../ui/console/parts'
import { OpBadge, OpBtn, OpMore, OpNote } from '../ui/console/ui'
import { scanPending, useContractPdf } from './contractsApi'
import './contracts.css'
import { LotName } from '../lots/lots'

/**
 * Việc của người xem khi là một bên ký: ký số ngay trên hệ thống (POST /api/contracts/{id}/sign).
 * `onWithdrawScan` chỉ dùng cho hợp đồng đã gửi file đã ký theo đường cũ (còn chờ Admin): rút file để ký số.
 */
export type SignActions = {
  onSign: () => void
  onWithdrawScan: () => void
  pending: boolean
  error: string | null
}

type StepState = 'done' | 'now' | 'todo'

/**
 * Xem hợp đồng góp vốn: ghi chú pháp lý của bản demo, ai đã ký, file PDF hiện hành. Người ký qua khung này là nhà đầu tư.
 * Không có khung bao: đặt trong OpPanel hoặc OpModal của trang gọi.
 * Có `signer` (người xem là một bên ký) thì chia hai bước: 1 xem hợp đồng, 2 đánh dấu đồng ý rồi bấm "Xác nhận ký" (như app ngân hàng;
 * hệ thống ký số từ xa bằng chứng thư cấp cho tài khoản). Ký trước thì chờ bên kia (hệ thống đã báo họ); ký sau là đủ chữ ký,
 * không chờ Admin duyệt.
 * Không có `signer`: chỉ xem (ai đã ký, file PDF).
 */
export function ContractViewer({ contract, signer, pdfHeight = 480 }: {
  contract: ContractResponse
  signer?: SignActions
  pdfHeight?: number
}) {
  const pdf = useContractPdf(contract.contractId, contract.currentHash)
  const [confirming, setConfirming] = useState(false)
  /** Ô "Tôi đã đọc và đồng ý" phải được đánh dấu thì nút Xác nhận ký mới bấm được; đổi hợp đồng thì bỏ đánh dấu. */
  const [agreed, setAgreed] = useState(false)
  const waitingScan = scanPending(contract)
  const offline = contract.signingMethod === 'OfflineUpload'

  // Ký xong thì API trả canSign = false: đóng hộp xác nhận.
  useEffect(() => {
    if (!contract.canSign) setConfirming(false)
  }, [contract.canSign])
  useEffect(() => setAgreed(false), [contract.contractId])

  const parties: { role: string; label: string; name: string }[] = [
    { role: 'Operator', label: 'Người nuôi', name: contract.operatorName },
    { role: 'Investor', label: 'Nhà đầu tư', name: contract.investorName },
  ]
  // Bên chưa ký của hợp đồng ký số còn mở đang chờ ký; có nextSigner thì chỉ bên đó.
  const open = !offline && (contract.status === 'Draft' || contract.status === 'OperatorSigned' || contract.status === 'InvestorSigned')
  const signers: FlowStep[] = parties.map((p) => {
    const signed = contract.signatures.find((s) => s.role === p.role)
    const waiting = !signed && open && (contract.nextSigner === null || contract.nextSigner === p.role)
    return {
      title: `${p.label}: ${p.name}`,
      sub: signed
        ? `Đã ký ${formatDateTime(signed.signedAt)}`
        : contract.status === 'Void' ? 'Hợp đồng đã huỷ'
          : waitingScan ? 'Ký trên file đã gửi'
            : contract.status === 'FullySigned' ? 'Đã ký ngoài hệ thống' : 'Chưa ký',
      state: signed || contract.status === 'FullySigned' ? 'done' : contract.status === 'Void' ? 'bad' : waiting || waitingScan ? 'now' : 'todo',
    }
  })
  /** Người xem (nhà đầu tư) đã ký, hợp đồng còn mở. Không suy từ canSign: hết giờ giữ chỗ thì canSign cũng tắt dù chưa ký. */
  const waitingOther = open && contract.signatures.some((s) => s.role === 'Investor')
  /** Chưa ký mà không ký được nữa: khoản góp đã hết hạn giữ chỗ hoặc đã hoàn tiền. */
  const lapsed = open && !contract.canSign && !waitingOther
  /** Lô ký trước trả sau, chưa ai ký. */
  const signsFirst = contract.status === 'Draft' && contract.nextSigner === 'Investor'
  /** Bên kia đã ký trước: chữ ký của người xem là chữ ký cuối. */
  const completes = contract.signatures.length > 0

  const header = (
    <>
      <OpNote tone="danger">{contract.legalNotice}</OpNote>
      <OpKv items={[
        { label: 'Số hợp đồng', value: <span className="op-mono">{contract.contractNo}</span> },
        { label: 'Lô', value: <span><LotName code={contract.batchCode} /></span> },
        { label: 'Vốn góp', value: formatVnd(contract.amount) },
        {
          label: 'Trạng thái',
          value: waitingScan ? <OpBadge tone="info">Chờ duyệt</OpBadge>
            // Việc kế tiếp là của chính nhà đầu tư: người nuôi chỉ ký được khi tiền đã về.
            : signer && contract.awaitingPayment ? <OpBadge tone="warn">Chờ bạn chuyển khoản</OpBadge>
              : <StatusBadge kind="contract" value={contract.status} />,
        },
      ]} />
      {contract.capitalConfirmation && <CapitalAnnex c={contract.capitalConfirmation} />}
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

  // Người xem không phải một bên ký: ai đã ký, file PDF.
  if (!signer) {
    const steps = offline && contract.status === 'FullySigned'
      ? [...signers, { title: 'Admin đối chiếu chữ ký', sub: `Đã duyệt ${contract.fullySignedAt ? formatDateTime(contract.fullySignedAt) : ''}`, state: 'done' as const }]
      : signers
    return (
      <div className="op-stack">
        {header}
        <OpFlow steps={steps} />
        {pdfBlock}
        {technical}
      </div>
    )
  }

  // Bên ký: 1 xem hợp đồng, 2 ký số. Đã ký (đủ chữ ký, hoặc ký trước và chờ bên kia) thì cả hai bước xong; hợp đồng huỷ thì không còn việc gì.
  const done = contract.status === 'FullySigned'
  const voided = contract.status === 'Void'
  const state: StepState = voided ? 'todo' : done || waitingOther ? 'done' : 'now'
  return (
    <div className="op-stack">
      {header}

      <CtStep no={1} title="Xem hợp đồng" state={state}>
        {pdfBlock}
      </CtStep>

      <CtStep no={2} title="Xác nhận ký" state={state} last>
        <OpFlow steps={signers} />
        {voided && <p className="rd-muted">Hợp đồng đã huỷ.</p>}
        {/* Đường cũ: đã gửi file đã ký và còn chờ Admin. Rút file đó thì hợp đồng quay về ký trên hệ thống. */}
        {waitingScan && (
          <>
            <OpNote tone="info">Tệp đã ký bạn gửi trước đó đang chờ Admin duyệt. Muốn ký xong ngay, hãy rút tệp đó rồi bấm xác nhận ký.</OpNote>
            <div>
              <OpBtn variant="ghost" disabled={signer.pending} onClick={signer.onWithdrawScan}><Undo2 size={16} /> Rút file, ký trên hệ thống</OpBtn>
            </div>
          </>
        )}
        {waitingOther && (
          <OpNote tone="info">{contract.awaitingPayment
            ? 'Bạn đã ký hợp đồng này. Bước tiếp theo là chuyển khoản.'
            : 'Bạn đã ký. Chờ người nuôi ký là hợp đồng đủ chữ ký, hệ thống đã báo cho người nuôi.'}</OpNote>
        )}
        {lapsed && !waitingScan && <OpNote tone="danger">Khoản góp đã hết hạn giữ chỗ hoặc đã hoàn tiền nên không ký tiếp được.</OpNote>}
        {signer.error && !confirming && <OpNote tone="danger">{signer.error}</OpNote>}
        {/* Như app ngân hàng: đánh dấu đồng ý rồi bấm xác nhận; hệ thống ký bằng chứng thư số cấp cho tài khoản (ký số từ xa), không cần USB token. */}
        {contract.canSign && (
          <>
            <Checkbox checked={agreed} onChange={setAgreed}>Tôi đã đọc và đồng ý toàn bộ nội dung hợp đồng.</Checkbox>
            <div>
              <OpBtn onClick={() => setConfirming(true)} disabled={!agreed || signer.pending}><FileSignature size={17} /> Xác nhận ký</OpBtn>
            </div>
            <OpMore label="Ký như thế nào?">
              <p className="rd-muted">
                Không cần USB token. Bấm xác nhận thì hệ thống ký bằng chứng thư số cấp cho tài khoản của bạn (ký số từ xa, như ký qua VNeID
                hay VNPT SmartCA). File PDF có ô chữ ký ghi tên bạn và thời gian ký. Bản demo dùng CA kiểm thử nên chữ ký chưa có giá trị pháp lý.
              </p>
            </OpMore>
          </>
        )}
        {done && (
          <OpNote tone="ok">
            Hợp đồng đủ chữ ký hai Bên{contract.fullySignedAt ? ` · ${formatDateTime(contract.fullySignedAt)}` : ''}.
          </OpNote>
        )}
      </CtStep>

      {technical}

      {confirming && (
        <OpConfirm
          title={`Ký hợp đồng ${contract.contractNo}`}
          sub={<><LotName code={contract.batchCode} /> · vốn góp {formatVnd(contract.amount)}</>}
          confirmLabel="Ký hợp đồng"
          pending={signer.pending}
          onConfirm={signer.onSign}
          onClose={() => setConfirming(false)}
        >
          <p className="rd-muted">{completes
            ? 'Ký xong là hợp đồng đủ chữ ký hai Bên và không sửa được nội dung.'
            : signsFirst ? 'Ký xong thì bạn chuyển khoản, người nuôi ký sau khi tiền về. Đã ký thì không sửa được nội dung.'
              : 'Ký xong thì hệ thống báo bên kia ký tiếp. Đã ký thì không sửa được nội dung.'}</p>
          {signer.error && <OpNote tone="danger">{signer.error}</OpNote>}
        </OpConfirm>
      )}
    </div>
  )
}

/** Phụ lục 3 của hợp đồng: file đã ký để trống bảng này vì lúc ký Lô chưa đóng gọi vốn, nên số liệu hiện ở đây. */
function CapitalAnnex({ c }: { c: CapitalConfirmationResponse }) {
  return (
    <section className="ct-annex" aria-label="Phụ lục 3. Xác nhận chốt vốn">
      <h3 className="ct-annex__title">Phụ lục 3. Xác nhận chốt vốn</h3>
      <OpKv items={[
        { label: 'Đóng gọi vốn lúc', value: formatDateTime(c.closedAt) },
        { label: 'Vốn đã xác nhận của Lô', value: formatVnd(c.confirmedCapital) },
        { label: 'Vốn góp của Bên B', value: formatVnd(c.amount) },
        { label: 'Tỷ lệ vốn của Bên B', value: `${new Intl.NumberFormat('vi-VN', { maximumFractionDigits: 4 }).format(c.sharePct)}%` },
        ...(c.fundedQuantity === null ? [] : [{ label: 'Số con được cấp vốn', value: `${new Intl.NumberFormat('vi-VN').format(c.fundedQuantity)} con` }]),
        { label: 'Phần vốn lẻ hoàn cho Bên B', value: formatVnd(c.oddRefund) },
        { label: 'Kết quả', value: 'Lô mở' },
      ]} />
      <p className="rd-muted">Tính theo Điều 4 và Điều 5 của hợp đồng, không thay đổi điều khoản đã ký.</p>
    </section>
  )
}

/** Một bước trong khung hợp đồng của bên ký: số thứ tự (dấu tích khi xong), tên bước, nội dung. */
function CtStep({ no, title, state, last = false, children }: { no: number; title: string; state: StepState; last?: boolean; children: ReactNode }) {
  return (
    <div className={`ct-step is-${state}${last ? ' ct-step--last' : ''}`}>
      <h3 className="ct-step__head">
        <span className="ct-step__dot" aria-hidden="true">{state === 'done' ? <Check size={14} weight="bold" /> : no}</span>
        Bước {no}. {title}
      </h3>
      <div className="ct-step__body">{children}</div>
    </div>
  )
}
