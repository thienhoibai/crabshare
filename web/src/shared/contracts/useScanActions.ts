/* Nối đường tải lên hợp đồng đã ký (POST/DELETE /api/contracts/{id}/scan) vào ContractViewer cho người xem là một bên ký. */
import { errorMessage, toast } from '../ui/console'
import type { ScanActions } from './ContractViewer'
import { useSubmitScan, useWithdrawScan } from './contractsApi'

export function useScanActions(contractId: number | null | undefined): ScanActions {
  const submit = useSubmitScan()
  const withdraw = useWithdrawScan()
  const failed = submit.error ?? withdraw.error
  return {
    onSubmit: (file) => {
      if (contractId == null) return
      withdraw.reset()
      submit.mutate({ contractId, file }, { onSuccess: () => toast('Đã gửi hợp đồng đã ký. Admin sẽ đối chiếu chữ ký.') })
    },
    onWithdraw: () => {
      if (contractId == null) return
      submit.reset()
      withdraw.mutate(contractId, { onSuccess: () => toast('Đã rút file đã ký. Bạn có thể ký số trực tuyến.') })
    },
    pending: submit.isPending || withdraw.isPending,
    error: failed ? errorMessage(failed) : null,
  }
}
