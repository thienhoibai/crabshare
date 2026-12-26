import type { ReactNode } from 'react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { shouldRetry } from '../shared/api/errors'
import { useAuthStore } from '../shared/auth/authStore'

/**
 * TanStack Query lo việc gọi API: cache, tải lại, trạng thái đang tải/lỗi.
 * Mỗi feature viết hook useXxx() trong file *Api.ts, trang chỉ gọi hook.
 */
const queryClient = new QueryClient({
  defaultOptions: {
    queries: { staleTime: 30_000, retry: shouldRetry, refetchOnWindowFocus: false },
  },
})

// Đổi người đăng nhập (đăng nhập, đăng xuất, hết hạn 401 hoặc đổi tài khoản): bỏ hết bộ nhớ đệm của phiên trước.
// Làm mới JWT của cùng một userId (ví dụ vừa cấp quyền OperatorMember) giữ nguyên truy vấn và mutation đang chạy.
useAuthStore.subscribe((state, previous) => {
  const prevUserId = previous.token ? (previous.user?.userId ?? null) : null
  const nextUserId = state.token ? (state.user?.userId ?? null) : null
  if (prevUserId !== nextUserId) queryClient.clear()
})

export function AppProviders({ children }: { children: ReactNode }) {
  return <QueryClientProvider client={queryClient}>{children}</QueryClientProvider>
}
