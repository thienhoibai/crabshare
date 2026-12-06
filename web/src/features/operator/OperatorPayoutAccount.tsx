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
        description="Nơi nhận tiền giải ngân và quyết toán của Hộ kinh doanh / Doanh nghiệp (Thông tư 25/2025/TT-NHNN)."
      />
      <OpPanel
        title="Thông tin ngân hàng"
        lead="Tên chủ tài khoản ngân hàng bắt buộc khớp đúng tên pháp lý của Hộ kinh doanh hoặc Doanh nghiệp đã xác minh — không dùng tên cá nhân khác (Thông tư 25/2025/TT-NHNN)."
        action={<a className="op-link" href="/operator/disbursements">Mốc giải ngân</a>}
      >
        <PayoutAccountForm owner="Operator" />
      </OpPanel>
    </>
  )
}
