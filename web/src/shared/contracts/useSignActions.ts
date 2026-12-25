/* Nối việc ký số (POST /api/contracts/{id}/sign) vào ContractViewer cho người xem là một bên ký.
   Hợp đồng đã gửi file đã ký theo đường cũ (còn chờ Admin) thì rút file được (DELETE /api/contracts/{id}/scan) để ký số. */
import { useRef } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { errorMessage, toast } from '../ui/console'
import type { SignActions } from './ContractViewer'
import { contractKeys, useSignContract, useWithdrawScan, type Contract } from './contractsApi'

/** `reloadOnRefusal`: máy chủ từ chối ký thì tải lại mọi số liệu (Lô ký trước trả sau: giữ chỗ có thể vừa hết giờ). */
export function useSignActions(contractId: number | null | undefined, reloadOnRefusal = false): SignActions & { reset: () => void } {
  const queryClient = useQueryClient()
  /** Nhà đầu tư ký ở Lô ký trước trả sau (chưa ai ký mà đã tới lượt họ): máy chủ chỉ báo người nuôi khi tiền đã về. */
  const signFirst = useRef(false)
  const sign = useSignContract((c) => toast(c.status === 'FullySigned' ? 'Đã ký hợp đồng. Hợp đồng đủ chữ ký hai Bên.'
    : c.awaitingPayment ? 'Đã ký hợp đồng. Bước tiếp theo là chuyển khoản.'
      // Lô ký trước trả sau chỉ báo người nuôi khi tiền đã về. Chưa có tiền mà cũng không còn chờ chuyển khoản là chỗ giữ vừa hết giờ đúng lúc ký.
      : c.status === 'InvestorSigned' ? (signFirst.current && !c.operatorSignDueAt
        ? 'Đã hết thời gian giữ chỗ trong lúc ký. Giữ chỗ lại nếu bạn vẫn muốn góp.' : 'Đã ký hợp đồng. Đã báo người nuôi ký.')
        : c.status === 'OperatorSigned' ? 'Đã ký hợp đồng. Đã báo nhà đầu tư ký.' : 'Đã ký hợp đồng.'), reloadOnRefusal)
  const withdraw = useWithdrawScan()
  const failed = sign.error ?? withdraw.error
  return {
    onSign: () => {
      if (contractId == null) return
      withdraw.reset()
      const before = queryClient.getQueryData<Contract>(contractKeys.one(contractId))
      signFirst.current = before?.status === 'Draft' && before.nextSigner === 'Investor'
      sign.mutate(contractId)
    },
    onWithdrawScan: () => {
      if (contractId == null) return
      sign.reset()
      withdraw.mutate(contractId, { onSuccess: () => toast('Đã rút file đã gửi. Giờ bạn bấm xác nhận ký được.') })
    },
    pending: sign.isPending || withdraw.isPending,
    error: failed ? errorMessage(failed) : null,
    reset: () => { sign.reset(); withdraw.reset() },
  }
}
