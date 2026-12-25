/* Tài khoản nhận tiền của nhà cung cấp cua, phía hộ nuôi: khai hoặc đổi, xem Admin đã xác minh chưa.
   GET / PUT /api/batches/{code}/supplier-account. Hộ nuôi chỉ thấy bốn số cuối. */
import { useState } from 'react'
import type { PayoutAccountRequest, SupplierAccountResponse, SupplierAccountView } from '../../shared/api/api.gen'
import { BankAccountFields, bankAccountErrors, bankShortName, type BankAccountErrors, type BankAccountValue } from '../accounts/BankAccountFields'
import { OpBadge, OpBtn, OpConfirm, OpNote, OpPanel, QueryView, useGet, useSend, type Tone } from '../../shared/ui/console'

const STATE: Record<string, [string, Tone]> = {
  Pending: ['Chờ Admin xác minh', 'warn'],
  Verified: ['Đã xác minh', 'ok'],
  Rejected: ['Bị từ chối', 'danger'],
}

const EMPTY: BankAccountValue = { bankCode: '', accountNo: '', accountHolderName: '' }
const IDS = { bankCode: 'supplier-bank-code', accountNo: 'supplier-account-no', accountHolderName: 'supplier-account-holder' }

const accountPath = (code: string) => `/api/batches/${encodeURIComponent(code)}/supplier-account`

/** Chưa khai (hoặc bị từ chối) thì chưa gửi duyệt được; đang chờ xác minh thì gửi được. */
export const supplierAccountReady = (data: SupplierAccountResponse | undefined) =>
  !!data?.verified || data?.proposed?.state === 'Pending'

export const useSupplierAccount = (code: string | null) =>
  useGet<SupplierAccountResponse>(code && accountPath(code), undefined, { retry: false })

function AccountLine({ account }: { account: SupplierAccountView }) {
  const [text, tone] = STATE[account.state] ?? [account.state, 'mute']
  return (
    <div className="op-between">
      <span>
        <b>{bankShortName(account.bankCode)}</b> · <span className="op-mono">{account.accountNo}</span>
        <br />
        <small className="rd-muted">{account.accountHolderName}</small>
      </span>
      <OpBadge tone={tone}>{text}</OpBadge>
    </div>
  )
}

function DeclareDialog({ code, supplierName, onClose }: { code: string; supplierName: string; onClose: () => void }) {
  const [value, setValue] = useState<BankAccountValue>({ ...EMPTY, accountHolderName: supplierName })
  const save = useSend<SupplierAccountResponse, PayoutAccountRequest>('put', accountPath(code), {
    success: 'Đã gửi tài khoản nhà cung cấp cho Admin xác minh.',
    quietError: true,
    onSuccess: onClose,
  })
  const errors = bankAccountErrors(value)
  // Ô còn trống thì chưa báo lỗi, nút Lưu đang khoá đã nói lên điều đó.
  const shown: BankAccountErrors = {
    bankCode: value.bankCode ? errors.bankCode : undefined,
    accountNo: value.accountNo ? errors.accountNo : undefined,
  }
  return (
    <OpConfirm
      wide
      title="Tài khoản nhà cung cấp"
      sub={supplierName}
      confirmLabel="Lưu tài khoản"
      pending={save.isPending}
      error={save.error}
      disabled={Object.keys(errors).length > 0}
      onConfirm={() => save.mutate({ ...value, accountHolderName: value.accountHolderName.trim() })}
      onClose={onClose}
    >
      <BankAccountFields
        ids={IDS}
        value={value}
        errors={shown}
        holderHint="Ghi đúng tên trên tài khoản. Tên khác nhà cung cấp thì Admin sẽ gọi vựa để hỏi lại."
        onChange={(patch) => setValue((old) => ({ ...old, ...patch }))}
      />
    </OpConfirm>
  )
}

export function SupplierAccountPanel({ code, owner = true }: { code: string; owner?: boolean }) {
  const account = useSupplierAccount(code)
  const [editing, setEditing] = useState(false)
  return (
    <OpPanel title="Tài khoản nhà cung cấp">
      <QueryView query={account}>
        {(data) => (
          <div className="op-stack">
            {data.verified && <AccountLine account={data.verified} />}
            {data.proposed && <AccountLine account={data.proposed} />}
            {data.proposed?.state === 'Rejected' && (
              <OpNote tone="danger">Admin từ chối: {data.proposed.reviewNote}. Khai lại tài khoản đúng của vựa.</OpNote>
            )}
            {!data.verified && !data.proposed && (
              <p className="rd-muted">QC nhận cua xong, CrabShare chuyển tiền cua thẳng vào tài khoản này trong 24 giờ.</p>
            )}
            {data.verified && data.proposed?.state === 'Pending' && (
              <p className="rd-muted">Tài khoản cũ vẫn dùng cho tới khi tài khoản mới được xác minh.</p>
            )}
            {owner && (
              <div>
                <OpBtn sm variant={data.verified || data.proposed ? 'ghost' : 'primary'} onClick={() => setEditing(true)}>
                  {data.verified || data.proposed ? 'Đổi tài khoản' : 'Khai tài khoản'}
                </OpBtn>
              </div>
            )}
            {editing && <DeclareDialog code={code} supplierName={data.supplierName} onClose={() => setEditing(false)} />}
          </div>
        )}
      </QueryView>
    </OpPanel>
  )
}
