/* Gỡ số CCCD khỏi một tài khoản nhà đầu tư (POST /api/admin/investors/{id}/release-id-number), lý do bắt buộc.
   Hộp xác nhận dùng chung cho kết quả tìm theo số CCCD và trang tài khoản. */
import { useState } from 'react'
import type { AdminAccountDecisionRequest, AdminUserResponse } from '../../shared/api/api.gen'
import { OpConfirm, useSend } from '../../shared/ui/console'
import { ReasonField } from './adminPartA'

export default function AdminReleaseIdNumber({ user, onClose }: { user: AdminUserResponse; onClose: () => void }) {
  const [reason, setReason] = useState('')
  const release = useSend<AdminUserResponse, AdminAccountDecisionRequest>(
    'post',
    () => `/api/admin/investors/${user.userId}/release-id-number`,
    { success: 'Đã gỡ CCCD. Nhà đầu tư cần xác minh lại.', quietError: true, onSuccess: onClose },
  )

  return (
    <OpConfirm
      title="Gỡ CCCD"
      sub={`${user.fullName} · ${user.email} · sẽ phải xác minh lại, khoản đã góp giữ nguyên`}
      confirmLabel="Gỡ CCCD"
      variant="danger"
      pending={release.isPending}
      error={release.error}
      disabled={!reason.trim()}
      onConfirm={() => release.mutate({ reason: reason.trim() })}
      onClose={onClose}
    >
      <p className="rd-muted">Từ lúc gỡ tới khi người này xác minh lại, tiền hoàn và tiền chi trả về tài khoản ngân hàng đã lưu của họ chưa gửi được.</p>
      <ReasonField value={reason} onChange={setReason} />
    </OpConfirm>
  )
}
