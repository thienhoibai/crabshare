/* Khách mua sỉ mới chỉ đặt mua được sau khi Admin duyệt hồ sơ. Máy chủ trả canBuyWholesale trong GET /api/me/party và tự chặn khi đặt. */
import { Link } from 'react-router'
import type { PartyResponse } from '../../shared/api/api.gen'
import { useAuthStore } from '../../shared/auth/authStore'
import { OpNote, useGet } from '../../shared/ui/console'

/** Trả về đối tác khi tài khoản chưa được mua, còn lại là null. Đang mở trang thì hỏi lại mỗi 30 giây để tự mở khoá khi được duyệt. */
export function useBlockedBuyer() {
  const { data } = useGet<PartyResponse>('/api/me/party', undefined, {
    refetchInterval: (query) => (query.state.data?.canBuyWholesale === false ? 30_000 : false),
  })
  return data?.canBuyWholesale === false ? data : null
}

export function BuyerApprovalNote({ party }: { party: PartyResponse }) {
  const roles = useAuthStore((s) => s.user?.roles) ?? []
  // Nhà đầu tư và chủ trại xác minh ở cổng của họ, không gửi hồ sơ khách mua sỉ.
  const portal = roles.includes('Investor') ? '/investor/profile' : roles.includes('OperatorMember') ? '/operator/register' : null
  if (portal) return <OpNote tone="warn">Tài khoản chưa được xác minh nên chưa đặt mua được. <Link className="op-link" to={portal}>Xem hồ sơ xác minh</Link></OpNote>
  if (party.verificationStatus === 'Pending')
    return <OpNote tone="warn">Hồ sơ mua sỉ đang chờ Admin duyệt. Bạn xem được các lô, khi hồ sơ được duyệt thì đặt mua được.</OpNote>
  return (
    <OpNote tone="danger">
      {party.verificationStatus === 'Rejected'
        ? `Hồ sơ mua sỉ bị từ chối${party.rejectReason ? `: ${party.rejectReason}` : ''}. `
        : 'Hồ sơ mua sỉ chưa gửi duyệt nên chưa đặt mua được. '}
      <Link className="op-link" to="/profile-setup">{party.verificationStatus === 'Rejected' ? 'Sửa và gửi lại hồ sơ' : 'Gửi hồ sơ'}</Link>
    </OpNote>
  )
}
