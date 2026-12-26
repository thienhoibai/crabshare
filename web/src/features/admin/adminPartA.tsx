/* Phần dùng chung của nhóm trang quản trị A: đối tác, hộ nuôi, người dùng, kiểm phẩm, Lô, gọi vốn, tham số, nhật ký kiểm toán.
   Nhãn ở đây là các mã chưa có trong shared/ui/console/status.ts. */
import { useEffect, useState } from 'react'
import type { AdminBatchResponse } from '../../shared/api/api.gen'
import { Field, Input, OpBadge, OpNote, TextArea, useUrlFilters, type Tone } from '../../shared/ui/console'

/** Ô lý do trong hộp xác nhận. API giới hạn 300 ký tự. */
export function ReasonField({ name = 'reason', value, onChange, label = 'Lý do', hint, required = true, autoFocus = true }: {
  name?: string
  value: string
  onChange: (value: string) => void
  label?: string
  hint?: string
  required?: boolean
  /** false khi trong hộp còn ô đứng trước cần gõ trước. */
  autoFocus?: boolean
}) {
  return (
    <Field name={name} label={label} required={required} hint={hint ?? `${value.length} / 300 ký tự`}>
      <TextArea value={value} maxLength={300} onChange={(e) => onChange(e.target.value)} autoFocus={autoFocus} />
    </Field>
  )
}

/** Cùng dạng máy chủ nhận: đúng 12 chữ số, bỏ khoảng trắng hai đầu. */
export const isIdNumber = (value: string) => /^[0-9]{12}$/.test(value.trim())

/** Bỏ khoảng trắng, dấu chấm và gạch nối: số CCCD viết cách quãng vẫn là số CCCD. */
const compact = (value: string) => value.replace(/[\s.\-\u2010-\u2015]/g, '')
/** Chuỗi có chứa số CCCD. */
const hasIdNumber = (value: string) => /[0-9]{12}/.test(compact(value))
/** Số di động đã gõ đủ. */
const isMobileNumber = (value: string) => /^0[35789][0-9]{8}$/.test(compact(value))
/** Phần đầu của một số CCCD đang gõ dở. Số điện thoại gõ dở cũng có dạng này; chỉ khi gõ đủ mới phân biệt được. */
const startsIdNumber = (value: string) => /^0[0-9]{3,}$/.test(compact(value)) && !isMobileNumber(value)

/**
 * Từ khoá `q` của danh sách người dùng và hàng eKYC. Từ khoá nằm trên thanh địa chỉ (lịch sử trình duyệt, nhật ký máy chủ) nên số CCCD
 * không bao giờ được vào đây: gõ hoặc dán số thì không tìm, chỉ hiện `note`; mở đường dẫn có sẵn số thì bỏ nó khỏi địa chỉ.
 * `partial`: ô tự tìm trong lúc gõ nên từ chối cả số đang gõ dở (trừ số di động đã đủ), và bỏ khỏi địa chỉ mấy chữ số đầu đã lỡ gửi.
 * `typed` là chữ để lại trong ô: từ khoá bị từ chối vẫn nằm đó, nếu xoá thì phần gõ tiếp không còn giống số CCCD và sẽ được gửi đi.
 * Số di động gửi đi ở dạng liền, vì máy chủ không ghép số viết có dấu chấm. `forget`: bỏ từ khoá vừa bị từ chối, dùng khi xoá mọi bộ lọc.
 */
export function useAccountSearch({ get, set }: ReturnType<typeof useUrlFilters>, where: string, partial = false) {
  const refuses = (value: string) => hasIdNumber(value) || (partial && startsIdNumber(value))
  const raw = get('q')
  const leaked = refuses(raw)
  const q = leaked ? '' : raw
  const [last, setLast] = useState(leaked ? { term: '', q } : null)
  // Địa chỉ đã sang từ khoá khác thì lần từ chối trước không còn liên quan.
  const refused = last?.q === q ? last : null
  useEffect(() => {
    if (leaked) set({ q: null })
    // chỉ chạy khi địa chỉ vừa có số CCCD
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [leaked])
  return {
    q,
    typed: refused?.term ?? q,
    search: (term: string) => {
      if (!refuses(term)) {
        setLast(null)
        set({ q: partial && isMobileNumber(term) ? compact(term) : term })
        return
      }
      const begun = partial && /^[0-9]+$/.test(compact(q)) && compact(term).startsWith(compact(q))
      setLast({ term, q: begun ? '' : q })
      if (begun) set({ q: null })
    },
    forget: () => setLast(null),
    note: refused ? <OpNote tone="info">Ô này không tìm theo số CCCD. {where}</OpNote> : null,
  }
}

/** Ô số CCCD trong hộp của Quản trị. Số chỉ gửi trong thân yêu cầu; nơi dùng xoá ô khi đóng hộp. */
export function IdNumberField({ value, onChange, hint }: { value: string; onChange: (value: string) => void; hint: string }) {
  return (
    <Field name="idNumber" label="Số CCCD" required hint={hint}>
      <Input value={value} inputMode="numeric" autoComplete="off" onChange={(e) => onChange(e.target.value)} autoFocus />
    </Field>
  )
}

/* ---------- nhãn riêng của nhóm trang này ---------- */

/** Vai trò đăng nhập của tài khoản (app_user_role), khác với vai trò đối tác. */
const USER_ROLES: Record<string, [string, Tone]> = {
  PlatformAdmin: ['Quản trị', 'danger'],
  EvidenceReviewer: ['Thẩm định bằng chứng', 'info'],
  OperatorMember: ['Người nuôi', 'ok'],
  QcInspector: ['Nhân viên kiểm phẩm', 'warn'],
  Investor: ['Nhà đầu tư', 'gold'],
  Customer: ['Khách hàng', 'info'],
}
export const userRoleLabel = (code: string) => USER_ROLES[code]?.[0] ?? code
export const UserRoleBadge = ({ code }: { code: string }) => <OpBadge tone={USER_ROLES[code]?.[1] ?? 'mute'}>{userRoleLabel(code)}</OpBadge>
/** Các vai trò mà GET /api/admin/users nhận ở bộ lọc role. */
export const USER_ROLE_FILTERS = ['Investor', 'Customer', 'OperatorMember', 'PlatformAdmin', 'EvidenceReviewer'].map((value) => ({ value, label: userRoleLabel(value) }))

const KYC_TYPES: Record<string, string> = {
  OtpDeclaration: 'Khai báo và OTP',
  EkycIdFace: 'Giấy tờ và khuôn mặt',
  BankNameMatch: 'Khớp tên tài khoản ngân hàng',
}
export const kycTypeLabel = (code: string) => KYC_TYPES[code] ?? code
export const KYC_TYPE_OPTIONS = Object.entries(KYC_TYPES).map(([value, label]) => ({ value, label }))

/** Giai đoạn gọi vốn của một Lô (AdminFundingBatch.stage). */
const FUNDING_STAGES: Record<string, [string, Tone]> = {
  Scheduled: ['Chưa tới giờ mở', 'mute'],
  Open: ['Đang nhận góp', 'gold'],
  AwaitingClose: ['Quá hạn, chờ chốt', 'warn'],
  CapitalClosed: ['Đã chốt vốn', 'ok'],
  Cancelled: ['Đã huỷ, hoàn tiền', 'danger'],
}
export const FUNDING_STAGE_OPTIONS = Object.entries(FUNDING_STAGES).map(([value, [label]]) => ({ value, label }))
export const FundingStageBadge = ({ stage }: { stage: string }) => <OpBadge tone={FUNDING_STAGES[stage]?.[1] ?? 'mute'}>{FUNDING_STAGES[stage]?.[0] ?? stage}</OpBadge>

const MILESTONE_KINDS: Record<string, string> = { Receipt: 'Nhận cua xong', MidCycle: 'Giữa vụ', Settlement: 'Quyết toán', Custom: 'Mốc riêng' }
export const milestoneKindLabel = (code: string | null | undefined) => (code ? MILESTONE_KINDS[code] ?? code : '—')

const COST_BEARERS: Record<string, string> = { Batch: 'Lô chịu', Executor: 'Đơn vị thực hiện tự chịu', Supplier: 'Nhà cung cấp chịu' }
export const costBearerLabel = (code: string | null | undefined) => COST_BEARERS[code ?? 'Batch'] ?? code ?? ''
export const COST_BEARER_OPTIONS = Object.entries(COST_BEARERS).map(([value, label]) => ({ value, label }))

export const settlementBasisLabel = (code: string) => (code === 'ActualCost' ? 'Chi phí thực tế có chứng từ' : 'Chi phí chuẩn đã khoá')

/** Trạng thái của một phiên bản kế hoạch chi phí (standard_cost_version.status). */
const COST_PLAN_STATUSES: Record<string, [string, Tone]> = {
  Draft: ['Bản nháp', 'mute'],
  Submitted: ['Đã gửi duyệt', 'warn'],
  Approved: ['Đã duyệt', 'ok'],
  Locked: ['Đã khoá', 'ok'],
  Superseded: ['Bản cũ', 'mute'],
}
export const CostPlanStatusBadge = ({ status }: { status: string }) => <OpBadge tone={COST_PLAN_STATUSES[status]?.[1] ?? 'mute'}>{COST_PLAN_STATUSES[status]?.[0] ?? status}</OpBadge>

/* ---------- kiểu dữ liệu lệch với api.gen.ts ---------- */

/** Mốc giải ngân trong AdminBatchResponse. api.gen.ts gắn nhầm kiểu đợt giao (hai record cùng tên TrancheResponse ở backend). */
export interface AdminBatchTranche {
  no: number
  kind: string | null
  name: string | null
  pct: number | null
  plannedAmount: number
  status: string
  unlockCondition: string
  releasedAt: string | null
}
export type AdminBatch = Omit<AdminBatchResponse, 'tranches'> & { tranches: AdminBatchTranche[] }
export interface AdminBatchPage { items: AdminBatch[]; page: number; pageSize: number; total: number }

/* ---------- ngày giờ ---------- */

/** Giá trị của ô datetime-local (giờ máy người dùng) thành ISO để gửi API; rỗng thì null. */
export const localToIso = (value: string): string | null => {
  if (!value) return null
  const d = new Date(value)
  return Number.isNaN(d.getTime()) ? null : d.toISOString()
}

/** Một thời điểm thành giá trị cho ô datetime-local (giờ máy người dùng, tới phút). */
export const toLocalInput = (date: Date): string => {
  const pad = (n: number) => String(n).padStart(2, '0')
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}T${pad(date.getHours())}:${pad(date.getMinutes())}`
}

/** Ngày hôm nay theo giờ Việt Nam, dạng yyyy-MM-dd, cộng thêm số ngày. */
export const vnDate = (addDays = 0): string => new Date(Date.now() + 7 * 3_600_000 + addDays * 86_400_000).toISOString().slice(0, 10)

/** Số thập phân của backend (2.0000) hiện gọn theo kiểu Việt Nam. */
export const formatNumber = (value: number) => new Intl.NumberFormat('vi-VN', { maximumFractionDigits: 4 }).format(value)
