/* /operator/payout-account — Tài khoản nhận tiền của hộ nuôi (GET/PUT /api/me/payout-account?ownerType=Operator).
   Form dùng chung với cổng nhà đầu tư (features/accounts/PayoutAccountForm). */
import PayoutAccountForm from '../accounts/PayoutAccountForm'
import { OpHeading, OpPanel } from '../../shared/ui/console'

export default function OperatorPayoutAccount() {
  return (
    <>
      <OpHeading
        eyebrow="Tiền"
        title="Tài khoản nhận tiền"
        description="Tài khoản nhận tiền giải ngân và quyết toán."
      />
      <OpPanel
        title="Thông tin ngân hàng"
        lead="Tên chủ tài khoản phải khớp tên pháp lý của hộ kinh doanh hoặc doanh nghiệp đã xác minh, không dùng tên cá nhân khác (Thông tư 25/2025/TT-NHNN)."
        action={<a className="op-link" href="/operator/disbursements">Mốc giải ngân</a>}
      >
        <PayoutAccountForm owner="Operator" />
      </OpPanel>
    </>
  )
}
