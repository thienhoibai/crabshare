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
  operatorOnboardingPending?: boolean
}

export const PROFILE_SETUP_PATH = '/profile-setup'
export const OPERATOR_REGISTRATION_PATH = '/register-operator'

const STORAGE_KEY = 'crabshare-auth'
const LOGOUT_AT_KEY = 'crabshare-logout-at'
const SYNC_CHANNEL = 'crabshare-auth-sync'

interface AuthState {
  token: string | null
  expiresAt: string | null
  user: Me | null
  updatedAt: number | null
  setSession: (token: string, expiresAt: string, user: Me) => void
  logout: () => void
  hasRole: (...roles: Role[]) => boolean
}

type SyncMessage =
  | { type: 'request-session' }
  | { type: 'sync-session'; token: string; expiresAt: string | null; user: Me; updatedAt: number }
  | { type: 'logout'; at: number }

function isExpired(expiresAt: string | null | undefined): boolean {
  if (!expiresAt) return false
  const ms = Date.parse(expiresAt)
  return Number.isFinite(ms) && ms <= Date.now()
}

function readLogoutAt(): number {
  if (typeof window === 'undefined') return 0
  try {
    const n = Number(window.localStorage.getItem(LOGOUT_AT_KEY) ?? 0)
    return Number.isFinite(n) && n > 0 ? n : 0
  } catch {
    return 0
  }
}

function writeLogoutAt(at: number): void {
  if (typeof window === 'undefined') return
  try {
    window.localStorage.setItem(LOGOUT_AT_KEY, String(at))
  } catch { /* ignore */ }
}

function initBrowserStorage(): boolean {
  if (typeof window === 'undefined') return true
  try {
    window.localStorage.removeItem(STORAGE_KEY)
  } catch { /* ignore */ }
  try {
    const raw = window.sessionStorage.getItem(STORAGE_KEY)
    if (!raw) return false
    const parsed = JSON.parse(raw) as { state?: { token?: string | null; expiresAt?: string | null; user?: Me | null; updatedAt?: number | null } }
    const state = parsed?.state
    const loggedOutAfter = typeof state?.updatedAt === 'number' && state.updatedAt > 0 && readLogoutAt() > state.updatedAt
    if (!state?.token || !state.user || isExpired(state.expiresAt) || loggedOutAfter) {
      if (state?.token && (isExpired(state.expiresAt) || loggedOutAfter)) window.sessionStorage.removeItem(STORAGE_KEY)
      return false
    }
    return true
  } catch {
    return false
  }
}

function openChannel(): BroadcastChannel | null {
  if (typeof window === 'undefined' || typeof BroadcastChannel === 'undefined') return null
  try {
    return new BroadcastChannel(SYNC_CHANNEL)
  } catch {
    // WebView hạn chế (Zalo/Messenger/Safari Private nghiêm ngặt) có thể ném SecurityError khi mở BroadcastChannel.
    return null
  }
}

function safePost(channel: BroadcastChannel | null, message: SyncMessage): void {
  if (!channel) return
  try {
    channel.postMessage(message)
  } catch { /* ignore */ }
}

const PEER_SYNC_TIMEOUT_MS = 120
const hasLocalTabSession = initBrowserStorage()
const channel = openChannel()
const initialPeerSyncReady = !channel || hasLocalTabSession
const usePeerSyncStore = create<{ ready: boolean }>(() => ({ ready: initialPeerSyncReady }))
let peerSyncTimer: number | null = null

function markPeerSyncReady(): void {
  if (peerSyncTimer !== null && typeof window !== 'undefined') {
    window.clearTimeout(peerSyncTimer)
    peerSyncTimer = null
  }
  if (!usePeerSyncStore.getState().ready) usePeerSyncStore.setState({ ready: true })
}

/** Tách cờ chờ đồng bộ đa tab khỏi persist để hết giờ chờ không bao giờ ghi đè sessionStorage. */
export const usePeerSyncReady = () => usePeerSyncStore((s) => s.ready)

const useExpiredStore = create<{ expired: boolean }>(() => ({ expired: false }))

/** Phiên vừa bị máy chủ từ chối (401): trang đăng nhập nói rõ lý do thay vì hiện ra không lời giải thích. */
export const useSessionExpired = () => useExpiredStore((s) => s.expired)

/** Đăng xuất vì máy chủ không nhận phiên nữa. */
export function expireSession(): void {
  useExpiredStore.setState({ expired: true })
  useAuthStore.getState().logout()
}

/** Phiên chỉ sống trong sessionStorage và đồng bộ giữa các tab đang mở; đóng hết tab hoặc trình duyệt là tự đăng xuất. */
export const useAuthStore = create<AuthState>()(
  persist(
    (set, get) => ({
      token: null,
      expiresAt: null,
      user: null,
      updatedAt: null,
      setSession: (token, expiresAt, user) => {
        markPeerSyncReady()
        if (isExpired(expiresAt)) {
          set({ token: null, expiresAt: null, user: null, updatedAt: null })
          return
        }
        useExpiredStore.setState({ expired: false })
        const updatedAt = Math.max(Date.now(), readLogoutAt() + 1)
        set({ token, expiresAt, user, updatedAt })
      },
      logout: () => {
        markPeerSyncReady()
        try { window.localStorage.removeItem(STORAGE_KEY) } catch { /* ignore */ }
        // Quên mốc tin đã thấy của tab này để lần đăng nhập sau lại hiện tin chưa đọc.
        try {
          Object.keys(window.sessionStorage).filter((k) => k.startsWith('crabshare-inbox-')).forEach((k) => window.sessionStorage.removeItem(k))
        } catch { /* ignore */ }
        writeLogoutAt(Date.now())
        set({ token: null, expiresAt: null, user: null, updatedAt: null })
      },
      hasRole: (...roles) => !!get().user?.roles.some((r) => roles.includes(r)),
    }),
    {
      name: STORAGE_KEY,
      storage: createJSONStorage(() => sessionStorage),
      partialize: (state) => ({ token: state.token, expiresAt: state.expiresAt, user: state.user, updatedAt: state.updatedAt }),
      onRehydrateStorage: () => (state) => {
        if (!state?.token) return
        const staleAfterLogout = typeof state.updatedAt === 'number' && state.updatedAt > 0 && readLogoutAt() > state.updatedAt
        if (isExpired(state.expiresAt) || staleAfterLogout) state.logout()
      },
    },
  ),
)

if (typeof window !== 'undefined') {
  let fromPeer = false

  const clearFromPeer = () => {
    markPeerSyncReady()
    const cur = useAuthStore.getState()
    if (cur.token !== null || cur.user !== null) {
      fromPeer = true
      useAuthStore.setState({ token: null, expiresAt: null, user: null, updatedAt: null })
      fromPeer = false
    }
  }

  const reconcileSession = () => {
    const cur = useAuthStore.getState()
    if (cur.token) {
      const staleAfterLogout = typeof cur.updatedAt === 'number' && cur.updatedAt > 0 && readLogoutAt() > cur.updatedAt
      if (isExpired(cur.expiresAt) || staleAfterLogout) clearFromPeer()
      return
    }
    safePost(channel, { type: 'request-session' })
  }

  if (channel) {
    channel.onmessage = (event: MessageEvent<SyncMessage>) => {
      const msg = event.data
      if (!msg || typeof msg !== 'object') return

      if (msg.type === 'request-session') {
        const { token, expiresAt, user, updatedAt } = useAuthStore.getState()
        if (token && user && !isExpired(expiresAt)) {
          safePost(channel, { type: 'sync-session', token, expiresAt, user, updatedAt: updatedAt ?? Date.now() })
        }
        return
      }

      if (msg.type === 'sync-session') {
        if (!msg.token || !msg.user || isExpired(msg.expiresAt)) return
        if (readLogoutAt() > msg.updatedAt) return
        const cur = useAuthStore.getState()
        if (cur.token && typeof cur.updatedAt === 'number' && cur.updatedAt > msg.updatedAt) return
        if (cur.token === msg.token && cur.expiresAt === msg.expiresAt && cur.user?.userId === msg.user.userId
            && cur.user?.customerProfileRequired === msg.user.customerProfileRequired
            && cur.user?.operatorOnboardingPending === msg.user.operatorOnboardingPending
            && cur.user?.roles.join(',') === msg.user.roles.join(',')) {
          markPeerSyncReady()
          return
        }
        markPeerSyncReady()
        fromPeer = true
        useAuthStore.setState({ token: msg.token, expiresAt: msg.expiresAt, user: msg.user, updatedAt: msg.updatedAt })
        fromPeer = false
        return
      }

      if (msg.type === 'logout') clearFromPeer()
    }
  }

  useAuthStore.subscribe((state, previous) => {
    if (fromPeer) return
    if (state.token === previous.token && state.expiresAt === previous.expiresAt && state.user === previous.user) return
    if (state.token && state.user && !isExpired(state.expiresAt)) {
      safePost(channel, { type: 'sync-session', token: state.token, expiresAt: state.expiresAt, user: state.user, updatedAt: state.updatedAt ?? Date.now() })
    } else if (previous.token !== null || previous.user !== null) {
      safePost(channel, { type: 'logout', at: Date.now() })
    }
  })

  // Dự phòng khi BroadcastChannel bị chặn hoặc tab nền bị Safari/Chrome Memory Saver đóng băng lúc tab khác đăng xuất.
  window.addEventListener('storage', (event) => {
    if (event.key === LOGOUT_AT_KEY && event.newValue) reconcileSession()
  })
  document.addEventListener('visibilitychange', () => {
    if (document.visibilityState === 'visible') reconcileSession()
  })
  window.addEventListener('pageshow', (event) => {
    if (event.persisted) reconcileSession()
  })

  if (!initialPeerSyncReady) {
    safePost(channel, { type: 'request-session' })
    peerSyncTimer = window.setTimeout(markPeerSyncReady, PEER_SYNC_TIMEOUT_MS)
    window.addEventListener('pagehide', () => {
      if (peerSyncTimer !== null) {
        window.clearTimeout(peerSyncTimer)
        peerSyncTimer = null
      }
    }, { once: true })
  }
}

/** Trang mặc định sau khi đăng nhập, theo vai trò quan trọng nhất của người dùng. */
export function homePathFor(user: Me): string {
  if (user.roles.includes('PlatformAdmin')) return '/admin'
  if (user.roles.includes('EvidenceReviewer')) return '/admin/evidence'
  if (user.roles.includes('QcInspector')) return '/qc'
  if (user.roles.includes('OperatorMember')) return '/operator'
  if (user.operatorOnboardingPending) return OPERATOR_REGISTRATION_PATH
  if (user.roles.includes('Investor')) return '/investor'
  if (user.roles.includes('Customer')) return '/customer'
  return '/batches'
}

/** Kiểm tra đường dẫn ?next= có tương thích với vai trò tài khoản vừa đăng nhập / vừa tạo hay không. */
export function resolveNextPathFor(user: Me, next?: string | null): string {
  if (user.customerProfileRequired) return PROFILE_SETUP_PATH
  if (user.operatorOnboardingPending) return OPERATOR_REGISTRATION_PATH
  if (next && next.startsWith('/') && !next.startsWith('//')) {
    const isInvestor = user.roles.includes('Investor')
    const isOperator = user.roles.includes('OperatorMember')
    if (isInvestor && (next.startsWith('/register-operator') || next.startsWith('/dang-ky-ho-nuoi') || next.startsWith('/operator'))) return homePathFor(user)
    if (!isInvestor && (next.startsWith('/investor') || next.startsWith('/nha-dau-tu'))) return homePathFor(user)
    if (!isOperator && next.startsWith('/operator')) return homePathFor(user)
    return next
  }
  return homePathFor(user)
}

/** Trang hồ sơ và bảo mật mặc định theo vai trò cao nhất của người dùng. */
export function profilePathFor(user: Me): string {
  if (user.roles.includes('PlatformAdmin') || user.roles.includes('EvidenceReviewer')) return '/admin/profile'
  if (user.roles.includes('QcInspector')) return '/qc/profile'
  if (user.roles.includes('OperatorMember')) return '/operator/profile'
  if (user.roles.includes('Investor')) return '/investor/profile'
  return '/customer/profile'
}
