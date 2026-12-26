/* Ngân hàng, số tài khoản, tên chủ tài khoản kèm thẻ xem trước. Dùng chung cho hồ sơ đăng ký trại và trang Tài khoản nhận tiền. */
import type { CSSProperties } from 'react'
import { Field, Input, OpBadge, type Tone } from '../../shared/ui/console'
import { OptionPicker } from '../../shared/ui/OptionPicker'
import { plainLegalName } from '../../shared/lib/legalNames'
import { VN_BANKS, isSupportedVnBankCode } from '../../shared/lib/vnBanks'
import { BANK_BRANDS } from './bankBrands'
import './bankAccount.css'

export type BankAccountValue = { bankCode: string; accountNo: string; accountHolderName: string }
export type BankAccountErrors = Partial<Record<keyof BankAccountValue, string>>

const BANK_OPTIONS = VN_BANKS.map((bank) => ({
  value: bank.code,
  label: bank.shortName === bank.code ? bank.code : `${bank.shortName} (${bank.code})`,
  detail: bank.fullName,
}))

export const bankShortName = (code: string) => VN_BANKS.find((bank) => bank.code === code)?.shortName ?? code

/** Lỗi định dạng; tên có khớp hồ sơ hay không do nơi gọi kiểm vì mỗi nơi so với một tên khác. */
export function bankAccountErrors(value: BankAccountValue): BankAccountErrors {
  const errors: BankAccountErrors = {}
  if (!value.bankCode.trim()) errors.bankCode = 'Vui lòng chọn ngân hàng.'
  else if (!isSupportedVnBankCode(value.bankCode)) errors.bankCode = 'Ngân hàng này không thuộc danh sách hỗ trợ. Vui lòng chọn lại.'
  if (!value.accountNo) errors.accountNo = 'Vui lòng nhập số tài khoản.'
  else if (!/^[0-9]{4,30}$/.test(value.accountNo)) errors.accountNo = 'Số tài khoản cần từ 4 đến 30 chữ số.'
  if (!value.accountHolderName.trim()) errors.accountHolderName = 'Vui lòng nhập tên chủ tài khoản.'
  return errors
}

export function BankAccountFields({ ids, value, errors, badge, holderHint, disabled, onChange, onBlur }: {
  ids: Record<keyof BankAccountValue, string>
  value: BankAccountValue
  errors: BankAccountErrors
  /** Trạng thái hiện trên thẻ xem trước. */
  badge?: [text: string, tone: Tone]
  holderHint: string
  disabled?: boolean
  onChange: (patch: Partial<BankAccountValue>) => void
  onBlur?: (field: keyof BankAccountValue) => void
}) {
  const bank = VN_BANKS.find((item) => item.code === value.bankCode)
  const holder = plainLegalName(value.accountHolderName)
  const brand = bank && BANK_BRANDS[bank.code]
  const brandStyle = { '--bank-color': brand?.color, '--bank-digits': value.accountNo.length || 1 } as CSSProperties
  return (
    <div className="bank-fields">
      <div className="bank-fields__inputs">
        <OptionPicker
          id={ids.bankCode}
          name="bankCode"
          label="Ngân hàng"
          noun="ngân hàng"
          placeholder="Gõ tên hoặc mã, ví dụ Vietcombank"
          options={BANK_OPTIONS}
          selected={value.bankCode}
          error={errors.bankCode}
          disabled={disabled}
          onChange={(bankCode) => onChange({ bankCode })}
          onBlur={() => onBlur?.('bankCode')}
        />
        <Field name="accountNo" label="Số tài khoản" required htmlFor={ids.accountNo} error={errors.accountNo} descriptionId={`${ids.accountNo}-desc`}>
          <Input
            id={ids.accountNo}
            value={value.accountNo}
            onChange={(e) => onChange({ accountNo: e.target.value.replace(/\D/g, '').slice(0, 30) })}
            onBlur={() => onBlur?.('accountNo')}
            inputMode="numeric"
            autoComplete="off"
            aria-invalid={errors.accountNo ? true : undefined}
            aria-describedby={errors.accountNo ? `${ids.accountNo}-desc` : undefined}
            disabled={disabled}
          />
        </Field>
        <Field name="accountHolderName" label="Tên chủ tài khoản" required htmlFor={ids.accountHolderName} error={errors.accountHolderName} hint={holderHint} descriptionId={`${ids.accountHolderName}-desc`}>
          <Input
            id={ids.accountHolderName}
            value={value.accountHolderName}
            onChange={(e) => onChange({ accountHolderName: e.target.value })}
            onBlur={() => onBlur?.('accountHolderName')}
            maxLength={150}
            autoComplete="off"
            aria-invalid={errors.accountHolderName ? true : undefined}
            aria-describedby={`${ids.accountHolderName}-desc`}
            disabled={disabled}
          />
        </Field>
      </div>

      {/* Nhãn cùng kiểu với nhãn ô nhập nên mép trên của thẻ luôn thẳng với ô Ngân hàng. */}
      <div className="op-field bank-preview">
        <span className="op-label">Xem trước</span>
        <dl className="bank-card" style={brandStyle}>
          <div className="bank-card__row bank-card__bank">
            <dt className="sr-only">Ngân hàng</dt>
            {bank
              ? <dd><img src={brand?.logo} alt={bank.shortName} /><small>{bank.fullName}</small></dd>
              : <dd className="bank-card__empty">Chưa chọn ngân hàng</dd>}
          </div>
          <div className="bank-card__row bank-card__account">
            <dt>Số tài khoản</dt>
            {/* Viết liền, không tách nhóm 4 số để khỏi nhầm với số thẻ. */}
            {value.accountNo ? <dd className="bank-card__no">{value.accountNo}</dd> : <dd className="bank-card__empty">Chưa nhập</dd>}
          </div>
          <div className="bank-card__row bank-card__holder">
            <dt>Tên chủ tài khoản</dt>
            <dd className={holder ? undefined : 'bank-card__empty'}>{holder || 'Chưa nhập'}</dd>
            {badge && <dd className="bank-card__badge"><OpBadge tone={badge[1]}>{badge[0]}</OpBadge></dd>}
          </div>
        </dl>
      </div>
    </div>
  )
}
