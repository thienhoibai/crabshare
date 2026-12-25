/* Gửi một phán quyết (duyệt, giữ lại, loại bỏ) của một quyết định: mỗi lần đúng một POST, không tự gửi lại.
   Mất phản hồi (rớt mạng, quá giờ, lỗi máy chủ 5xx) thì chưa biết đã ghi hay chưa, nên đọc lại GET /api/grade-decisions/{no} (loại con
   đã duyệt thì GET /api/crab-units/{mã}/grade-decisions, vì máy chủ ghi thành phiên bản mới có mã mới) trước khi cho thao tác tiếp: đã ghi đúng thì coi như thành công một lần, còn chờ thì cho kiểm lại rồi bấm, khác nữa thì hiện trạng thái thật. */
import { useRef, useState } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import axios from 'axios'
import type { ApproveDecisionRequest, GradeDecisionResponse } from '../../shared/api/api.gen'
import type { ApiProblem } from '../../shared/api/http'
import { OpBtn, OpNote, http, label, toFormData, toast } from '../../shared/ui/console'
import { RefreshCw } from '../../shared/ui/icons'
import { useMyId } from './qc'
import { shortCode } from '../../shared/lib/shortCode'

export type DecisionAction = 'approve' | 'hold' | 'reject'

/** Không có phản hồi nghiệp vụ nên không biết máy chủ đã ghi hay chưa. 4xx là từ chối rõ ràng, không thuộc nhóm này. */
export const isUncertain = (error: unknown) => axios.isAxiosError(error) && (!error.response || error.response.status >= 500)

/** Máy chủ từ chối vì trạng thái đã khác bản người gửi đang xem. */
export const isConflict = (error: unknown) => axios.isAxiosError(error) && error.response?.status === 409

/** Buổi kiểm đã giao cho người khác hoặc đã kết thúc: trang đang mở là bản cũ, gửi lại cũng bị từ chối. */
export const isRevoked = (error: unknown) => axios.isAxiosError<ApiProblem>(error) && error.response?.data?.code === 'qc.not_assigned'

/** Phản hồi có đúng là kết quả của thao tác này không. */
const EXPECTED: Record<DecisionAction, (d: GradeDecisionResponse) => boolean> = {
  approve: (d) => d.status === 'Approved',
  hold: (d) => d.status === 'Hold' && d.holdReasons.includes('QcHold'),
  reject: (d) => d.status === 'Rejected',
}

/** Khi đọc lại sau mất phản hồi: thao tác vừa gửi đã được ghi, và do chính tôi. */
function recorded(action: DecisionAction, d: GradeDecisionResponse, body: unknown, me: number | null) {
  if (!EXPECTED[action](d)) return false
  if (action === 'hold') return d.heldBy === me
  return d.decidedBy === me && (action !== 'approve' || d.finalGrade === (body as ApproveDecisionRequest).finalGrade)
}

/** Quyết định vẫn y như lúc QC mở để gửi: chưa có gì được ghi. */
const untouched = (real: GradeDecisionResponse, d: GradeDecisionResponse) =>
  real.decisionNo === d.decisionNo && real.isCurrent && real.status === d.status && real.holdReasons.includes('QcHold') === d.holdReasons.includes('QcHold')

type Phase = 'idle' | 'sending' | 'checking' | 'unknown' | 'closed' | 'revoked'

export interface DecisionSend<TBody> {
  run: (body: TBody) => void
  recheck: () => void
  /** Đang gửi hoặc đang đọc lại. */
  busy: boolean
  /** Không được gửi: đang bận, chưa rõ kết quả, hoặc quyết định đã khác. */
  locked: boolean
  phase: Phase
  /** Máy chủ từ chối (4xx). */
  error: unknown
  note: string | null
}

export function useDecisionSend<TBody>(d: GradeDecisionResponse, action: DecisionAction, options: {
  form?: boolean
  success: string | ((res: GradeDecisionResponse) => string)
  /** Chỉ gọi khi máy chủ đã xác nhận đúng thao tác trên đúng quyết định. */
  onCommitted: (res: GradeDecisionResponse) => void
  /** Máy chủ từ chối hoặc trạng thái đã khác: nơi gọi tải lại bản mới. */
  onRefused?: () => void
}): DecisionSend<TBody> {
  const queryClient = useQueryClient()
  const me = useMyId()
  // Khoá đồng bộ: hai lần bấm trong cùng một nhịp vẽ cũng chỉ gửi một lần.
  const gate = useRef(false)
  const sent = useRef<TBody | null>(null)
  const [phase, setPhase] = useState<Phase>('idle')
  const [error, setError] = useState<unknown>(null)
  const [note, setNote] = useState<string | null>(null)
  const url = `/api/grade-decisions/${encodeURIComponent(d.decisionNo)}`

  const commit = (res: GradeDecisionResponse) => {
    // Giữ khoá: quyết định này xong rồi, không gửi thêm lần nào nữa.
    gate.current = true
    setPhase('closed')
    void queryClient.invalidateQueries()
    toast(typeof options.success === 'function' ? options.success(res) : options.success)
    options.onCommitted(res)
  }

  const differs = (real: GradeDecisionResponse) => {
    setPhase('closed')
    setNote(`Con ${shortCode(d.crabCode)} hiện là “${label('grade', real.status)}”, khác với thao tác vừa gửi. Xem lại bản mới nhất trước khi làm tiếp.`)
    void queryClient.invalidateQueries()
    options.onRefused?.()
  }

  /** Trạng thái thật sau khi mất phản hồi. Con đã duyệt mà bị loại thì bản cũ giữ nguyên Approved, kết quả nằm ở bản hiện hành mới. */
  const readBack = async () => {
    if (d.status !== 'Approved') return (await http.get<GradeDecisionResponse>(url)).data
    const all = (await http.get<GradeDecisionResponse[]>(`/api/crab-units/${encodeURIComponent(d.crabCode)}/grade-decisions`)).data
    const real = all.find((x) => x.isCurrent)
    if (!real) throw new Error('Không thấy quyết định hiện hành.')
    return real
  }

  const recheck = async () => {
    setPhase('checking')
    setNote(null)
    try {
      const real = await readBack()
      if (real.crabCode === d.crabCode && !untouched(real, d) && recorded(action, real, sent.current, me)) return commit(real)
      if (!untouched(real, d)) return differs(real)
      gate.current = false
      setPhase('idle')
      setNote('Mất kết nối và máy chủ chưa ghi nhận thao tác vừa rồi. Kiểm lại con cua rồi bấm lần nữa.')
    } catch {
      setPhase('unknown')
      setNote('Mất kết nối, chưa rõ máy chủ đã ghi hay chưa. Bấm Kiểm tra lại trước khi làm tiếp.')
    }
  }

  const run = async (body: TBody) => {
    if (gate.current) return
    gate.current = true
    sent.current = body
    setPhase('sending')
    setError(null)
    setNote(null)
    try {
      const payload = options.form ? toFormData(body as Record<string, unknown>) : body
      const res = (await http.post<GradeDecisionResponse>(`${url}/${action}`, payload)).data
      if (res.crabCode === d.crabCode && EXPECTED[action](res)) commit(res)
      else differs(res)
    } catch (failure) {
      if (isUncertain(failure)) return void recheck()
      if (isRevoked(failure)) return setPhase('revoked')
      gate.current = false
      setPhase('idle')
      setError(failure)
      options.onRefused?.()
    }
  }

  return {
    run: (body) => void run(body), recheck: () => void recheck(),
    busy: phase === 'sending' || phase === 'checking', locked: phase !== 'idle', phase, error, note,
  }
}

/** Đóng hộp thoại khi chưa rõ kết quả thì đọc lại trước, để nút duyệt bên dưới không mở khoá trong lúc chưa biết đã ghi gì. */
export const closeOrRecheck = (send: Pick<DecisionSend<never>, 'phase' | 'recheck'>, onClose: () => void) =>
  () => (send.phase === 'unknown' ? send.recheck() : onClose())

/** Tab cũ bị từ chối: chỉ còn việc tải lại trang, không cho gửi tiếp. */
export function RevokedNote() {
  return (
    <div role="alert" className="op-stack" style={{ gap: 10 }}>
      <OpNote tone="warn">Việc kiểm lô này không còn phân cho bạn. Tải lại trang để xem kết quả mới nhất.</OpNote>
      <OpBtn type="button" variant="ghost" onClick={() => window.location.reload()}><RefreshCw size={16} /> Tải lại trang</OpBtn>
    </div>
  )
}

/** Dòng báo khi kết quả chưa rõ; đặt trong thẻ hoặc hộp thoại đang gửi. */
export function SendNote({ send }: { send: Pick<DecisionSend<never>, 'phase' | 'note' | 'recheck'> }) {
  if (send.phase === 'revoked') return <RevokedNote />
  if (send.phase === 'checking') return <OpNote tone="info">Mất phản hồi, đang đọc lại từ máy chủ…</OpNote>
  if (!send.note) return null
  return (
    <div role="alert" className="op-stack" style={{ gap: 10 }}>
      <OpNote tone="warn">{send.note}</OpNote>
      {send.phase === 'unknown' && <OpBtn type="button" variant="ghost" onClick={send.recheck}><RefreshCw size={16} /> Kiểm tra lại</OpBtn>}
    </div>
  )
}
