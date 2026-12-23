/* Bảng các lần kiểm tra danh tính, dùng ở tab "Kiểm tra eKYC" và ở trang chi tiết người dùng.
   Duyệt ngoại lệ (UC06): POST /api/admin/kyc-checks/{id}/approve-exception, số CCCD trên giấy tờ gốc và lý do bắt buộc.
   Chỉ lần eKYC giấy tờ và khuôn mặt không đạt, mới nhất, đã có đồng ý của nhà đầu tư mới duyệt ngoại lệ được (canApproveException).
   Bấm một dòng để xem mã tham chiếu, thời điểm đồng ý và người duyệt. */
import { useState } from 'react'
import axios from 'axios'
import { ShieldCheck } from '../../shared/ui/icons'
import type { AdminKycResponse, ApproveKycExceptionRequest } from '../../shared/api/api.gen'
import type { ApiProblem } from '../../shared/api/http'
import { OpBtn, OpConfirm, OpKv, OpModal, OpNote, OpTable, StatusBadge, formatDateTime, useSend, type Column } from '../../shared/ui/console'
import { IdNumberField, ReasonField, isIdNumber, kycTypeLabel } from './adminPartA'

/** Câu báo lỗi của máy chủ cho hai mã này viết cho nhà đầu tư; ở hộp duyệt người đọc là Quản trị. */
const ADMIN_REFUSALS: Record<string, string> = {
  'kyc.id_already_used': 'Số CCCD này đang thuộc một tài khoản khác. Dùng Tìm theo số CCCD để đối chiếu.',
  'kyc.id_number_changed': 'Tài khoản này đang giữ một số CCCD khác. Gỡ CCCD cũ trước khi duyệt.',
}

export default function AdminKycTable({ rows, showUser = true, empty }: { rows: AdminKycResponse[]; showUser?: boolean; empty: string }) {
  const [target, setTarget] = useState<AdminKycResponse | null>(null)
  const [viewing, setViewing] = useState<AdminKycResponse | null>(null)
  const [reason, setReason] = useState('')
  const [idNumber, setIdNumber] = useState('')
  const approve = useSend<AdminKycResponse, ApproveKycExceptionRequest>(
    'post',
    () => `/api/admin/kyc-checks/${target?.id}/approve-exception`,
    { success: 'Đã duyệt ngoại lệ. Nhà đầu tư được xác minh.', quietError: true, onSuccess: () => close() },
  )
  const close = () => { setTarget(null); setIdNumber(''); approve.reset() }
  const code = axios.isAxiosError<ApiProblem>(approve.error) ? approve.error.response?.data?.code : undefined
  const refusal = code ? ADMIN_REFUSALS[code] : undefined

  const columns: Column<AdminKycResponse>[] = [
    ...(showUser ? [{
      key: 'user', header: 'Người dùng',
      cell: (c: AdminKycResponse) => <><b>{c.fullName}</b><br /><small className="rd-muted">{c.email}</small></>,
    }] : []),
    { key: 'type', header: 'Loại kiểm tra', cell: (c) => kycTypeLabel(c.checkType) },
    { key: 'result', header: 'Kết quả', cell: (c) => <><StatusBadge kind="kyc" value={c.result} />{c.failureReason ? <><br /><small className="op-danger">{c.failureReason}</small></> : null}</> },
    { key: 'at', header: 'Kiểm tra lúc', cell: (c) => formatDateTime(c.checkedAt) },
    {
      key: 'act', header: '',
      cell: (c) => c.canApproveException && (
        <OpBtn sm variant="ink" onClick={(e) => { e.stopPropagation(); approve.reset(); setReason(''); setIdNumber(''); setTarget(c) }}><ShieldCheck size={15} /> Duyệt ngoại lệ</OpBtn>
      ),
    },
  ]

  return (
    <>
      <OpTable rows={rows} rowKey={(c) => c.id} empty={empty} columns={columns} onRowClick={setViewing} />

      {viewing && (
        <OpModal title="Lần kiểm tra danh tính" sub={`${viewing.fullName} · ${kycTypeLabel(viewing.checkType)}`} onClose={() => setViewing(null)}>
          <OpKv items={[
            { label: 'Kết quả', value: <StatusBadge kind="kyc" value={viewing.result} /> },
            { label: 'Lý do không đạt', value: viewing.failureReason },
            { label: 'Kiểm tra lúc', value: formatDateTime(viewing.checkedAt) },
            { label: 'Đồng ý xử lý dữ liệu', value: formatDateTime(viewing.consentAt) },
            { label: 'Mã tham chiếu', value: viewing.providerReference ? <span className="op-mono">{viewing.providerReference}</span> : null },
            { label: 'Người duyệt', value: viewing.reviewedBy ? <a className="op-link" href={`/admin/users/${viewing.reviewedBy}`}>Tài khoản #{viewing.reviewedBy}</a> : null },
          ]} />
          {showUser && <a className="op-link" href={`/admin/users/${viewing.userId}`}>Mở tài khoản của người dùng</a>}
        </OpModal>
      )}

      {target && (
        <OpConfirm
          title="Duyệt ngoại lệ xác minh danh tính"
          sub={`${target.fullName} · sẽ được coi là đã xác minh`}
          confirmLabel="Duyệt ngoại lệ"
          pending={approve.isPending}
          error={refusal ? undefined : approve.error}
          disabled={!isIdNumber(idNumber) || !reason.trim()}
          onConfirm={() => approve.mutate({ idNumber: idNumber.trim(), reason: reason.trim() })}
          onClose={close}
        >
          <IdNumberField value={idNumber} onChange={setIdNumber} hint="12 chữ số, đọc trên giấy tờ gốc" />
          <ReasonField value={reason} onChange={setReason} label="Căn cứ duyệt ngoại lệ" autoFocus={false} />
          {refusal && <OpNote tone="danger">{refusal}</OpNote>}
        </OpConfirm>
      )}
    </>
  )
}
