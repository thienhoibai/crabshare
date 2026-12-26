/* Admin xác minh tài khoản nhận tiền của nhà cung cấp cua: GET /api/admin/parties/{id}/payout-account, POST …/verify, …/reject.
   Dùng ở trang đối tác và ở phần điều khoản nhà cung cấp khi duyệt Lô. */
import { useState } from 'react'
import type { SupplierAccountResponse, SupplierAccountReviewRequest, SupplierAccountView } from '../../shared/api/api.gen'
import { bankShortName } from '../accounts/BankAccountFields'
import { Field, OpBadge, OpBtn, OpConfirm, OpKv, OpNote, OpPanel, QueryView, TextArea, formatDateTime, useGet, useSend } from '../../shared/ui/console'

function AccountDetail({ account }: { account: SupplierAccountView }) {
  return (
    <OpKv items={[
      { label: 'Ngân hàng', value: bankShortName(account.bankCode) },
      { label: 'Số tài khoản', value: <span className="op-mono">{account.accountNo}</span> },
      {
        label: 'Chủ tài khoản',
        value: <>{account.accountHolderName} <OpBadge tone={account.nameMatches ? 'ok' : 'warn'}>{account.nameMatches ? 'Trùng tên nhà cung cấp' : 'Khác tên nhà cung cấp'}</OpBadge></>,
      },
      { label: account.state === 'Pending' ? 'Khai lúc' : 'Xét lúc', value: formatDateTime(account.updatedAt) },
      ...(account.reviewNote ? [{ label: 'Ghi chú của Admin', value: account.reviewNote }] : []),
    ]} />
  )
}

function ReviewDialog({ base, account, verify, onClose }: { base: string; account: SupplierAccountView; verify: boolean; onClose: () => void }) {
  const [note, setNote] = useState('')
  const send = useSend<SupplierAccountResponse, SupplierAccountReviewRequest>('post', `${base}/${verify ? 'verify' : 'reject'}`, {
    success: verify ? 'Đã xác minh tài khoản nhà cung cấp.' : 'Đã từ chối tài khoản nhà cung cấp.',
    quietError: true,
    onSuccess: onClose,
  })
  const required = !verify || !account.nameMatches
  return (
    <OpConfirm
      title={verify ? 'Xác minh tài khoản' : 'Từ chối tài khoản'}
      sub={`${bankShortName(account.bankCode)} · ${account.accountNo} · ${account.accountHolderName}`}
      confirmLabel={verify ? 'Xác minh' : 'Từ chối'}
      variant={verify ? 'primary' : 'danger'}
      pending={send.isPending}
      error={send.error}
      disabled={required && !note.trim()}
      onConfirm={() => send.mutate({ payoutAccountId: account.payoutAccountId, note: note.trim() || null })}
      onClose={onClose}
    >
      {verify && <p className="rd-muted">Tiền cua của các Lô mua từ nhà cung cấp này sẽ chuyển vào đây.</p>}
      <Field name="note"
        label={verify ? 'Căn cứ xác minh' : 'Lý do từ chối'}
        required={required}
        hint={verify && required ? 'Tên khác nhà cung cấp nên cần ghi căn cứ, ví dụ đã gọi điện hỏi vựa.' : undefined}
      >
        <TextArea rows={3} maxLength={300} value={note} onChange={(e) => setNote(e.target.value)} />
      </Field>
    </OpConfirm>
  )
}

export function SupplierAccountReview({ partyId }: { partyId: number | string }) {
  const base = `/api/admin/parties/${encodeURIComponent(partyId)}/payout-account`
  const account = useGet<SupplierAccountResponse>(base, undefined, { retry: false })
  const [dialog, setDialog] = useState<{ account: SupplierAccountView; verify: boolean } | null>(null)
  const pending = account.data?.proposed?.state === 'Pending'
  return (
    <OpPanel
      accent={pending}
      title="Tài khoản nhận tiền cua"
      action={account.data && (
        <OpBadge tone={pending ? 'warn' : account.data.verified ? 'ok' : 'mute'}>
          {pending ? 'Chờ bạn xác minh' : account.data.verified ? 'Đã xác minh' : account.data.proposed ? 'Đã từ chối' : 'Chưa khai'}
        </OpBadge>
      )}
    >
      <QueryView query={account}>
        {(data) => (
          <div className="op-stack">
            {!data.verified && !data.proposed && <p className="rd-muted">Hộ nuôi khai tài khoản của nhà cung cấp trong Lô, trước khi gửi duyệt.</p>}
            {data.verified && <AccountDetail account={data.verified} />}
            {data.proposed && (
              <>
                {data.verified && <OpNote tone="info">Hộ nuôi khai tài khoản mới bên dưới. Tài khoản cũ vẫn dùng cho tới khi bạn xác minh tài khoản mới.</OpNote>}
                <AccountDetail account={data.proposed} />
                {pending && (
                  <span className="op-inline">
                    <OpBtn sm onClick={() => setDialog({ account: data.proposed!, verify: true })}>Xác minh</OpBtn>
                    <OpBtn sm variant="danger" onClick={() => setDialog({ account: data.proposed!, verify: false })}>Từ chối</OpBtn>
                  </span>
                )}
              </>
            )}
          </div>
        )}
      </QueryView>
      {dialog && <ReviewDialog base={base} {...dialog} onClose={() => setDialog(null)} />}
    </OpPanel>
  )
}
