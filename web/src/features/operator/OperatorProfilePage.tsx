/* /operator/profile — Tài khoản đăng nhập của người nuôi: thông tin cá nhân (PUT /api/auth/profile) và mật khẩu
   (POST /api/auth/change-password). Hồ sơ hộ nuôi và tài khoản nhận tiền là hai trang riêng, mở từ menu avatar;
   không chép lại số liệu của hai trang đó ở đây. */
import { useState } from 'react'
import { KeyRound } from '../../shared/ui/icons'
import type { AccountProfileResponse } from '../../shared/api/api.gen'
import { OpBtn, OpHeading, OpPanel, QueryView, useGet } from '../../shared/ui/console'
import { AccountInfoPanel, ChangePasswordModal } from '../accounts/ProfileShared'

export default function OperatorProfilePage() {
  const authProfile = useGet<AccountProfileResponse>('/api/auth/profile')
  const [changingPassword, setChangingPassword] = useState(false)

  return (
    <>
      <OpHeading title="Hồ sơ cá nhân & bảo mật" />

      <QueryView query={authProfile}>
        {(profile) => (
          <div className="op-stack pf-account">
            <AccountInfoPanel profile={profile} />
            <OpPanel
              title="Mật khẩu"
              lead={profile.hasPassword
                ? 'Đổi mật khẩu xong, các thiết bị khác sẽ bị đăng xuất.'
                : 'Tài khoản này chưa có mật khẩu. Hãy thiết lập mật khẩu để đăng nhập bằng email.'}
              action={(
                <OpBtn sm variant="ghost" onClick={() => setChangingPassword(true)}>
                  <KeyRound size={15} aria-hidden="true" /> {profile.hasPassword ? 'Đổi mật khẩu' : 'Thiết lập mật khẩu'}
                </OpBtn>
              )}
            >
              {null}
            </OpPanel>
          </div>
        )}
      </QueryView>

      {changingPassword && <ChangePasswordModal onClose={() => setChangingPassword(false)} />}
    </>
  )
}
