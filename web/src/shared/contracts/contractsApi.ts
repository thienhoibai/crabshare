/* Hợp đồng góp vốn (Features/Contracts, UC14–UC15): lập từ mẫu đang hiệu lực, hai Bên ký số trên cùng một file PDF.
   Lô cũ bên nào ký trước cũng được; Lô ký trước trả sau nhà đầu tư ký và chuyển tiền trước, người nuôi ký sau cùng.
   Kiểu dữ liệu lấy từ api.gen.ts; các mã trạng thái được thu hẹp để tra nhãn. Sau mỗi lần ghi mọi truy vấn đang hiển thị được tải lại. */
import { useEffect, useRef, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import type { ContractResponse, ContractSignatureResponse, ContractSummary as ContractSummaryDto } from '../api/api.gen'
import { fetchBlob } from '../api/hooks'
import { http } from '../api/http'

export type ContractStatus = 'Draft' | 'OperatorSigned' | 'InvestorSigned' | 'FullySigned' | 'Void'
export type SignerRole = 'Operator' | 'Investor'

export type ContractSignature = Omit<ContractSignatureResponse, 'role'> & { role: SignerRole }

export type Contract = Omit<ContractResponse, 'status' | 'signatures' | 'nextSigner'> & {
  status: ContractStatus
  signatures: ContractSignature[]
  nextSigner: SignerRole | null
}

export type ContractSummary = Omit<ContractSummaryDto, 'status' | 'nextSigner'> & { status: ContractStatus; nextSigner: SignerRole | null }

/** Nội dung bản xem trước hợp đồng Lô P (GET /api/batches/{code}/contract-preview/content). */
export interface ContractPreviewContentResponse {
  batchCode: string
  contractNo: string
  templateVersion: string
  generatedAt: string
  operatorName: string
  investorPlaceholder: string
  legalNotice: string
  templateMarkdown: string
  values: Record<string, string>
  investorPendingKeys: string[]
}

export const contractStatuses: Record<ContractStatus, string> = {
  Draft: 'Chờ hai Bên ký',
  OperatorSigned: 'Chờ nhà đầu tư ký',
  InvestorSigned: 'Chờ người nuôi ký',
  FullySigned: 'Đã đủ hai chữ ký',
  Void: 'Đã huỷ',
}

/** Hợp đồng ký số còn mở mà bên này ký được ngay. Danh sách không có chữ ký nên suy từ trạng thái.
 *  Lô cũ bên nào ký trước cũng được; Lô ký trước trả sau người nuôi chỉ ký sau khi nhà đầu tư đã ký và chuyển tiền. */
export const awaitsSignature = (
  c: { status: string; signingMethod: string; nextSigner?: string | null; awaitingPayment?: boolean }, role: SignerRole,
) =>
  c.signingMethod === 'DigitalSignature'
  && !(role === 'Operator' && (c.awaitingPayment || c.nextSigner === 'Investor'))
  && (c.status === 'Draft' || c.status === (role === 'Operator' ? 'InvestorSigned' : 'OperatorSigned'))

export const contractKeys = {
  root: ['contracts'] as const,
  one: (id: number) => ['contracts', 'one', id] as const,
  operator: ['contracts', 'operator'] as const,
}

/**
 * `pollWhileWaitingFor`: hỏi lại 5 giây một lần khi đang chờ bên này ký (ví dụ nhà đầu tư đã ký, chờ người nuôi).
 * Hỏi lại thấy trạng thái đổi (bên kia vừa ký) thì tải lại các truy vấn khác đang hiển thị: khoản góp có thể vừa được xác nhận.
 */
export function useContract(id: number | null, pollWhileWaitingFor?: SignerRole) {
  const queryClient = useQueryClient()
  const query = useQuery({
    queryKey: contractKeys.one(id ?? 0),
    queryFn: async () => (await http.get<Contract>(`/api/contracts/${id}`)).data,
    enabled: id !== null,
    retry: false,
    // Cũng hỏi lại khi file đã ký đang chờ Admin duyệt: duyệt xong là bên ký thấy ngay.
    refetchInterval: (q) => {
      const c = q.state.data
      if (!pollWhileWaitingFor || !c) return false
      return c.nextSigner === pollWhileWaitingFor || scanPending(c) ? 5000 : false
    },
  })
  const seen = useRef<string | null>(null)
  const now = query.data ? `${query.data.contractId}:${query.data.status}` : null
  useEffect(() => {
    const before = seen.current
    seen.current = now
    if (!before || !now || before === now || before.split(':')[0] !== now.split(':')[0]) return
    void queryClient.invalidateQueries({ predicate: (q) => !(q.queryKey[0] === 'contracts' && q.queryKey[1] === 'one') })
  }, [now, queryClient])
  return query
}

/** Một thao tác ghi trên hợp đồng: cập nhật ngay hợp đồng đó rồi tải lại mọi danh sách đang hiển thị. */
function useContractAction<TArgs>(call: (args: TArgs) => Promise<Contract>, on: { done?: (c: Contract) => void; failed?: boolean } = {}) {
  const queryClient = useQueryClient()
  return useMutation({
    retry: false,
    mutationFn: call,
    // `failed`: máy chủ từ chối (ví dụ vừa hết giờ giữ chỗ) thì cũng tải lại để trang đúng với dữ liệu mới.
    onError: () => { if (on.failed) void queryClient.invalidateQueries() },
    onSuccess: async (contract) => {
      // Gọi ở đây chứ không ở nơi bấm: tải lại xong thì trang có thể đã chuyển bước, nơi bấm không còn.
      on.done?.(contract)
      queryClient.setQueryData(contractKeys.one(contract.contractId), contract)
      await queryClient.invalidateQueries()
    },
  })
}

/** Lập (hoặc lấy lại) hợp đồng của một khoản góp đang giữ chỗ hoặc đã xác nhận. */
/** Khoản góp đã nhờ máy chủ lập hợp đồng trong phiên này, để bước chuyển khoản và bước hợp đồng không cùng gọi một lúc. */
export const contractDraftRequested = new Set<number>()

export const useCreateContract = () =>
  useContractAction(async (contributionId: number) => (await http.post<Contract>(`/api/contributions/${contributionId}/contract`)).data)

/** Ký phần của tôi. Đã ký rồi thì API trả 409 contract.already_signed. */
export const useSignContract = (done?: (c: Contract) => void, reloadOnRefusal = false) =>
  useContractAction(async (contractId: number) => (await http.post<Contract>(`/api/contracts/${contractId}/sign`)).data, { done, failed: reloadOnRefusal })

export function useOperatorContracts() {
  return useQuery({ queryKey: contractKeys.operator, queryFn: async () => (await http.get<ContractSummary[]>('/api/operator/contracts')).data })
}

/** Hợp đồng của các khoản góp của tôi (cổng nhà đầu tư). */
export function useMyContracts() {
  return useQuery({ queryKey: [...contractKeys.root, 'mine'], queryFn: async () => (await http.get<ContractSummary[]>('/api/me/contracts')).data })
}

/** Kho hợp đồng của một Lô cho Admin. */
export function useBatchContracts(batchCode: string) {
  return useQuery({
    queryKey: [...contractKeys.root, 'batch', batchCode],
    queryFn: async () => (await http.get<ContractSummary[]>(`/api/admin/batches/${encodeURIComponent(batchCode)}/contracts`)).data,
    enabled: batchCode.length > 0,
  })
}

/** UC15: Admin tải bản đã ký ngoài hệ thống (PDF) sau khi xác nhận đã đối chiếu đủ chữ ký hai bên. */
export const useUploadOfflineContract = () =>
  useContractAction(async ({ contractId, file }: { contractId: number; file: File }) => {
    const form = new FormData()
    form.append('file', file)
    form.append('confirmedBothSigned', 'true')
    return (await http.post<Contract>(`/api/contracts/${contractId}/offline-upload`, form)).data
  })

/** Bỏ file đã ký gửi theo đường cũ (còn chờ Admin đối chiếu), quay lại ký số (bên đã gửi tự rút, hoặc Admin trả lại). */
export const useWithdrawScan = () =>
  useContractAction(async (contractId: number) => (await http.delete<Contract>(`/api/contracts/${contractId}/scan`)).data)

/** Admin đã đối chiếu bản ký tay đủ chữ ký hai Bên: hợp đồng đủ chữ ký. */
export const useApproveScan = () =>
  useContractAction(async (contractId: number) =>
    (await http.post<Contract>(`/api/contracts/${contractId}/scan/approve`, { confirmedBothSigned: true })).data)

/** File hợp đồng đã ký (ký số hoặc ký tay rồi quét) đã tải lên và đang chờ Admin duyệt. */
export const scanPending = (c: { signingMethod: string; status: string }) =>
  c.signingMethod === 'OfflineUpload' && (c.status === 'Draft' || c.status === 'OperatorSigned' || c.status === 'InvestorSigned')

/**
 * File PDF hiện hành dưới dạng blob URL (cần gửi kèm JWT nên không mở thẳng đường dẫn API).
 * Tải lại khi mã băm đổi (sau mỗi chữ ký); thu hồi URL cũ để không rò bộ nhớ.
 */
export function useContractPdf(contractId: number | null, hash: string | undefined) {
  const [url, setUrl] = useState<string | null>(null)
  const [error, setError] = useState(false)
  useEffect(() => {
    if (contractId === null || !hash) return
    const controller = new AbortController()
    let created: string | null = null
    setUrl(null)
    setError(false)
    fetchBlob(`/api/contracts/${contractId}/file`, controller.signal)
      .then((blob) => {
        if (controller.signal.aborted) return
        created = URL.createObjectURL(new Blob([blob], { type: 'application/pdf' }))
        setUrl(created)
      })
      .catch(() => {
        if (!controller.signal.aborted) setError(true)
      })
    return () => {
      controller.abort()
      if (created) URL.revokeObjectURL(created)
    }
  }, [contractId, hash])
  return { url, error }
}
