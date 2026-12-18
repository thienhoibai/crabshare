/* UC03 — Tài khoản nhận tiền của nhà đầu tư hoặc của hộ nuôi: GET / PUT /api/me/payout-account?ownerType=.
   Tên chủ tài khoản được đối chiếu với tên trên hồ sơ. Không có khung bao: đặt trong OpPanel của trang gọi. */
import { useState, type FormEvent } from 'react'
import { Landmark } from '../../shared/ui/icons'
import type { PayoutProfileResponse } from '../../shared/api/api.gen'
import { useAuthStore } from '../../shared/auth/authStore'
import { Field, Input, OpBadge, OpBtn, OpNote, QueryView, errorMessage, type Tone } from '../../shared/ui/console'
import { VN_BANKS, isSupportedVnBankCode, normalizeVnBankCode } from '../../shared/lib/vnBanks'
import { usePayoutProfile, useSavePayout, type PayoutOwner } from './paymentProfilesApi'

const MATCH: Record<string, [string, Tone]> = {
  Pending: ['Chờ đối chiếu tên', 'warn'],
  Matched: ['Tên khớp hồ sơ', 'ok'],
  Mismatched: ['Tên chưa khớp hồ sơ', 'danger'],
}
const ACCOUNT: Record<string, [string, Tone]> = {
  Active: ['Đang nhận tiền', 'ok'],
  Locked: ['Đang khoá', 'danger'],
  Closed: ['Đã đóng', 'mute'],
}

function Editor({ profile, owner }: { profile: PayoutProfileResponse; owner: PayoutOwner }) {
  const account = profile.account
  const save = useSavePayout(owner)
  const [bankCode, setBankCode] = useState(() => normalizeVnBankCode(account?.bankCode))
  const [accountNo, setAccountNo] = useState(account?.accountNo ?? '')
  const [holder, setHolder] = useState(account?.accountHolderName ?? profile.expectedHolderName)
  // Tài khoản khớp tên mà bị khoá là do Admin khoá: không tự mở lại bằng cách lưu.
  const adminLocked = account?.status === 'Locked' && account.nameMatchStatus === 'Matched'
  const verified = profile.recipientVerified !== false
  const disabled = adminLocked || !verified

  const bankValid = isSupportedVnBankCode(bankCode)
  const hasLegacyUnknownBank = Boolean(bankCode.trim()) && !bankValid
  const accountDigits = accountNo.trim()
  const accountValid = /^[0-9]{4,30}$/.test(accountDigits)
  const accountError = accountDigits.length > 0 && !accountValid
    ? 'Số tài khoản cần từ 4 đến 30 chữ số.'
    : undefined
  const bankError = hasLegacyUnknownBank
    ? 'Mã ngân hàng không thuộc danh sách hỗ trợ NAPAS / VietQR (VD: VCB, BIDV, MB, TCB, ACB).'
    : undefined
  const holderValid = holder.trim().length > 0
  const valid = bankValid && accountValid && holderValid

  const holderHint = owner === 'Operator'
    ? `Phải khớp tên pháp lý của Hộ kinh doanh / Doanh nghiệp (${profile.expectedHolderName}) theo Thông tư 25/2025/TT-NHNN — không dùng tên cá nhân khác.`
    : `Phải khớp họ tên trên CCCD đã xác minh eKYC (${profile.expectedHolderName}) theo quy định đối chiếu tên của nền tảng.`

  const ids = {
    bankCode: `payout-${owner.toLowerCase()}-bank-code`,
    accountNo: `payout-${owner.toLowerCase()}-account-no`,
    holder: `payout-${owner.toLowerCase()}-holder`,
  }

  const submit = (event: FormEvent) => {
    event.preventDefault()
    if (!valid || disabled || save.isPending) return
    save.mutate({ bankCode: bankCode.trim().toUpperCase(), accountNo: accountNo.trim(), accountHolderName: holder.trim() })
  }

  return (
    <div className="op-stack">
      {account && (
        <div className="op-inline">
          <OpBadge tone={ACCOUNT[account.status]?.[1] ?? 'mute'}>{ACCOUNT[account.status]?.[0] ?? account.status}</OpBadge>
          <OpBadge tone={MATCH[account.nameMatchStatus]?.[1] ?? 'mute'}>{MATCH[account.nameMatchStatus]?.[0] ?? account.nameMatchStatus}</OpBadge>
        </div>
      )}
      {/* Chỉ một ghi chú, khi tài khoản đang không nhận được tiền. */}
      {!verified
        ? (
          <OpNote>
            Hồ sơ chủ sở hữu cần được xác minh trước khi đăng ký tài khoản nhận tiền.{' '}
            {owner === 'Investor' && <a className="op-link" href="/investor/profile?tab=verification">Mở mục xác minh eKYC</a>}
          </OpNote>
        )
        : adminLocked
          ? <div role="alert"><OpNote tone="danger">Tài khoản đang bị Admin khoá. Liên hệ Admin để mở lại.</OpNote></div>
          : account?.nameMatchStatus === 'Mismatched' && (
            <div role="alert">
              <OpNote tone="danger">
                Tên chủ tài khoản chưa khớp nên tài khoản đang khoá.{' '}
                {owner === 'Operator'
                  ? 'Cập nhật đúng tên pháp lý của Hộ kinh doanh / Doanh nghiệp (Thông tư 25/2025/TT-NHNN) rồi lưu lại.'
                  : 'Cập nhật đúng họ tên theo CCCD đã xác minh eKYC theo quy định nền tảng rồi lưu lại.'}
              </OpNote>
            </div>
          )}

      <form className="op-form" onSubmit={submit}>
        <div className="op-form__row">
          <Field
            label="Mã ngân hàng"
            required
            htmlFor={ids.bankCode}
            error={bankError}
            hint="Chọn hoặc nhập mã ngân hàng NAPAS / VietQR (VD: VCB, BIDV, MB, TCB)"
            descriptionId={`${ids.bankCode}-desc`}
          >
            <Input
              id={ids.bankCode}
              list={`${ids.bankCode}-list`}
              value={bankCode}
              onChange={(e) => setBankCode(normalizeVnBankCode(e.target.value))}
              maxLength={20}
              autoComplete="off"
              placeholder="VD: VCB, BIDV, MB..."
              aria-invalid={bankError ? true : undefined}
              aria-describedby={`${ids.bankCode}-desc`}
              disabled={disabled}
            />
            <datalist id={`${ids.bankCode}-list`}>
              {VN_BANKS.map((bank) => (
                <option key={bank.code} value={bank.code}>
                  {bank.shortName} ({bank.fullName})
                </option>
              ))}
            </datalist>
          </Field>
          <Field
            label="Số tài khoản"
            required
            htmlFor={ids.accountNo}
            error={accountError}
            hint="Từ 4 đến 30 chữ số"
            descriptionId={`${ids.accountNo}-desc`}
          >
            <Input
              id={ids.accountNo}
              value={accountNo}
              onChange={(e) => setAccountNo(e.target.value.replace(/\D/g, ''))}
              maxLength={30}
              inputMode="numeric"
              autoComplete="off"
              aria-invalid={accountError ? true : undefined}
              aria-describedby={`${ids.accountNo}-desc`}
              disabled={disabled}
            />
          </Field>
        </div>
        <Field
          label="Tên chủ tài khoản"
          required
          htmlFor={ids.holder}
          hint={holderHint}
          descriptionId={`${ids.holder}-desc`}
        >
          <Input
            id={ids.holder}
            value={holder}
            onChange={(e) => setHolder(e.target.value)}
            maxLength={150}
            autoComplete="off"
            aria-invalid={account?.nameMatchStatus === 'Mismatched' || undefined}
            aria-describedby={`${ids.holder}-desc`}
            disabled={disabled}
          />
        </Field>
        {save.isError && (
          <div role="alert">
            <OpNote tone="danger">{errorMessage(save.error)}</OpNote>
          </div>
        )}
        <div className="op-formfoot">
          <OpBtn type="submit" disabled={!valid || disabled || save.isPending}>
            {save.isPending
              ? <><span className="op-spin op-spin--btn" aria-hidden="true" />Đang đối chiếu…</>
              : <><Landmark size={17} aria-hidden="true" /> Lưu tài khoản</>}
          </OpBtn>
        </div>
      </form>
    </div>
  )
}

export default function PayoutAccountForm({ owner }: { owner: PayoutOwner }) {
  const userId = useAuthStore((s) => s.user?.userId)
  const profile = usePayoutProfile(owner)
  return (
    <QueryView query={profile}>
      {(data) => <Editor key={`${userId}-${owner}-${data.expectedHolderName}-${data.recipientVerified}-${data.account?.updatedAt ?? 'new'}`} profile={data} owner={owner} />}
    </QueryView>
  )
}
