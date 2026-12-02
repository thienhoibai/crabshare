import { create } from 'zustand'
import { createJSONStorage, persist } from 'zustand/middleware'

/** Vai trò — trùng tên với backend (Common/Auth/Roles.cs). */
export type Role = 'Investor' | 'Customer' | 'OperatorMember' | 'PlatformAdmin' | 'EvidenceReviewer' | 'QcInspector'

export interface Me {
  userId: number
  email: string
  fullName: string
  phone: string | null
  status: string
  roles: Role[]
  operatorId: number | null
  customerProfileRequired?: boolean
}

export const PROFILE_SETUP_PATH = '/hoan-thien-ho-so'

interface AuthState {
  token: string | null
  expiresAt: string | null
  user: Me | null
  remember: boolean
  setSession: (token: string, expiresAt: string, user: Me, remember?: boolean) => void
  logout: () => void
  hasRole: (...roles: Role[]) => boolean
}

const local = createJSONStorage<AuthState>(() => localStorage)
const tab = createJSONStorage<AuthState>(() => sessionStorage)

/** Phiên có thể lưu trên trình duyệt hoặc chỉ trong tab hiện tại. */
export const useAuthStore = create<AuthState>()(
  persist(
    (set, get) => ({
      token: null,
      expiresAt: null,
      user: null,
      remember: true,
      setSession: (token, expiresAt, user, remember = get().remember) => set({ token, expiresAt, user, remember }),
      logout: () => set({ token: null, expiresAt: null, user: null }),
      hasRole: (...roles) => !!get().user?.roles.some((r) => roles.includes(r)),
    }),
    {
      name: 'crabshare-auth',
      storage: {
        getItem: (name) => tab?.getItem(name) ?? local?.getItem(name) ?? null,
        setItem: (name, value) => {
          if (!value.state.token && !value.state.remember) {
            local?.removeItem(name)
            tab?.removeItem(name)
            return
          }
          const [target, previous] = value.state.remember ? [local, tab] : [tab, local]
          target?.setItem(name, value)
          previous?.removeItem(name)
        },
        removeItem: (name) => { local?.removeItem(name); tab?.removeItem(name) },
      },
    },
  ),
)

/** Trang mặc định sau khi đăng nhập, theo vai trò quan trọng nhất của người dùng. */
export function homePathFor(user: Me): string {
  if (user.roles.includes('PlatformAdmin')) return '/admin'
  if (user.roles.includes('EvidenceReviewer')) return '/admin/evidence'
  if (user.roles.includes('QcInspector')) return '/qc'
  if (user.roles.includes('OperatorMember')) return '/operator'
  if (user.roles.includes('Investor')) return '/nha-dau-tu'
  if (user.roles.includes('Customer')) return '/khach'
  return '/lo'
}
