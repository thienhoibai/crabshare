/* Số CCCD bị tranh chấp: tìm tài khoản đang giữ số (POST /api/admin/investors/find-by-id-number), xem đúng người rồi mới gỡ
   (AdminReleaseIdNumber). Số CCCD chỉ nằm trong thân yêu cầu và bị xoá khỏi ô khi đã tìm xong hoặc đóng hộp. */
import { useState } from 'react'
import { Search } from '../../shared/ui/icons'
import type { AdminIdNumberRequest, AdminUserResponse } from '../../shared/api/api.gen'
import { OpBtn, OpConfirm, OpKv, OpModal, StatusBadge, useSend } from '../../shared/ui/console'
import { IdNumberField, isIdNumber } from './adminPartA'
import AdminReleaseIdNumber from './AdminReleaseIdNumber'

export default function AdminIdNumberLookup() {
  const [step, setStep] = useState<'search' | 'found' | 'release' | null>(null)
  const [idNumber, setIdNumber] = useState('')
  const [user, setUser] = useState<AdminUserResponse | null>(null)

  const find = useSend<AdminUserResponse, AdminIdNumberRequest>('post', '/api/admin/investors/find-by-id-number', {
    quietError: true,
    onSuccess: (res) => { setUser(res); setIdNumber(''); setStep('found') },
  })
  const close = () => { setStep(null); setIdNumber(''); setUser(null); find.reset() }

  return (
    <>
      <OpBtn sm variant="outline" onClick={() => setStep('search')}><Search size={15} /> Tìm theo số CCCD</OpBtn>

      {step === 'search' && (
        <OpConfirm
          title="Tìm theo số CCCD"
          sub="Tìm tài khoản nhà đầu tư đang giữ số này"
          confirmLabel="Tìm"
          pending={find.isPending}
          error={find.error}
          disabled={!isIdNumber(idNumber)}
          onConfirm={() => find.mutate({ idNumber: idNumber.trim() })}
          onClose={close}
        >
          <IdNumberField value={idNumber} onChange={setIdNumber} hint="12 chữ số" />
        </OpConfirm>
      )}

      {step === 'found' && user && (
        <OpModal title="Tài khoản đang giữ số CCCD" onClose={close}>
          <OpKv items={[
            { label: 'Họ tên', value: user.fullName },
            { label: 'Email', value: user.email },
            { label: 'Trạng thái tài khoản', value: <StatusBadge kind="user" value={user.status} /> },
            { label: 'Xác minh nhà đầu tư', value: user.verificationStatus ? <StatusBadge kind="verification" value={user.verificationStatus} /> : null },
          ]} />
          <a className="op-link" href={`/admin/users/${user.userId}`}>Mở tài khoản của người dùng</a>
          <div className="op-modal__foot">
            <OpBtn type="button" variant="ghost" onClick={close}>Đóng</OpBtn>
            <OpBtn type="button" variant="danger" onClick={() => setStep('release')}>Gỡ CCCD</OpBtn>
          </div>
        </OpModal>
      )}

      {step === 'release' && user && <AdminReleaseIdNumber user={user} onClose={close} />}
    </>
  )
}
