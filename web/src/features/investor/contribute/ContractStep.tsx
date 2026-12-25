/* Bước hợp đồng của luồng góp vốn (UC14; bước 5, Lô ký trước trả sau là bước 4): lập hợp đồng từ mẫu đang hiệu lực cho khoản góp của tôi ở Lô này, xem rồi ký số ngay trên hệ thống.
   POST /api/contributions/{id}/contract (đã có thì trả lại đúng hợp đồng đó), GET /api/contracts/{id}, POST /api/contracts/{id}/sign.
   Lô ký trước trả sau: nhà đầu tư ký, chuyển khoản, rồi người nuôi ký.
   Lô cũ, bên nào ký trước cũng được: nhà đầu tư ký trước thì hệ thống báo người nuôi ký; người nuôi đã ký thì chữ ký của nhà đầu tư là chữ ký cuối.
   Không chờ Admin duyệt. Trang hỏi lại 5 giây một lần khi đang chờ người nuôi ký.
   Thường chỉ có một khoản góp; có nhiều khoản thì chọn ở góc phải. Mỗi lúc chỉ có một nút chính: lập hợp đồng, ký số, hoặc xem Lô. */
import { useEffect, useRef, useState } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { FilePlus2 } from '../../../shared/ui/icons'
import type { ContractSummary, ContributionResponse, PortfolioDetail } from '../../../shared/api/api.gen'
import { ContractViewer } from '../../../shared/contracts/ContractViewer'
import { contractDraftRequested, scanPending, useContract, useCreateContract } from '../../../shared/contracts/contractsApi'
import { useSignActions } from '../../../shared/contracts/useSignActions'
import { OpBtn, OpDl, OpEmpty, OpLoading, OpNote, OpPanel, Select, StatusBadge, errorMessage, formatDateTime, formatVnd, label, useGet } from '../../../shared/ui/console'
import { enc, portfolioHref } from '../investorShared'
import { CancelHold } from './CancelHold'
import { OperatorWait } from './OperatorWait'

export function ContractStep({ batchCode, signFirst, fundingDeadline, pending, reservation, confirmed, onPay, onCancelled, onWithdrawn }: {
  batchCode: string
  signFirst: boolean
  fundingDeadline: string | null
  /** Giữ chỗ vừa mất, đang tải lại để biết đã được xác nhận hay chưa. */
  pending: boolean
  onCancelled: () => void
  onWithdrawn: (amount: number) => void
  reservation: ContributionResponse | null
  confirmed: ContributionResponse[]
  onPay: () => void
}) {
  const contracts = useGet<ContractSummary[]>('/api/me/contracts')
  // Số hợp đồng của từng khoản đã xác nhận nằm ở chi tiết danh mục (404 khi chưa có khoản nào được xác nhận).
  const detail = useGet<PortfolioDetail>(confirmed.length > 0 ? `/api/investor/portfolio/${enc(batchCode)}` : null, undefined, { retry: false })
  const create = useCreateContract()
  const [pickedId, setPickedId] = useState<number | null>(null)
  /** Hợp đồng vừa lập, dùng tới khi danh sách tải lại xong. */
  const [made, setMade] = useState<{ contributionId: number; contractId: number } | null>(null)

  // Vừa ký xong, lúc đang tải lại có thể cùng một khoản vừa là giữ chỗ (cũ) vừa là đã xác nhận (mới): chỉ giữ một dòng.
  const rows = [...(reservation ? [reservation] : []), ...confirmed.filter((c) => c.contributionId !== reservation?.contributionId)]
  const live = (contracts.data ?? []).filter((c) => c.batchCode === batchCode && c.status !== 'Void')
  const contractOf = (c: ContributionResponse): ContractSummary | undefined => {
    if (c.status === 'Reserved') return live.find((k) => k.contributionStatus === 'Reserved')
    const no = detail.data?.contributions.find((x) => x.id === c.contributionId)?.contractNo
    return no ? live.find((k) => k.contractNo === no) : undefined
  }
  // Mặc định mở khoản chưa có hợp đồng đủ chữ ký.
  const current = rows.find((r) => r.contributionId === pickedId) ?? rows.find((r) => contractOf(r)?.status !== 'FullySigned') ?? rows[0]
  // Bản máy chủ vừa trả cho đúng khoản này được ưu tiên hơn bản tìm trong danh sách.
  const contractId = current
    ? (made?.contributionId === current.contributionId ? made.contractId : contractOf(current)?.contractId ?? null)
    : null
  const contract = useContract(contractId, 'Operator')
  const signer = useSignActions(contractId, signFirst)
  // Danh sách không ghi mã khoản góp: giữ chỗ lại ngay sau khi hết giờ thì bản của khoản cũ còn trong đó tới khi job đóng chạy.
  const foreign = !!current && !!contract.data && contract.data.contributionId !== current.contributionId
  const c = foreign ? undefined : contract.data
  const known = c ?? (current && contractOf(current))
  const loading = contracts.isPending || detail.isLoading || (contractId !== null && contract.isPending)

  // Khoản đang giữ chỗ mà chưa có hợp đồng (ví dụ mở thẳng bước này) thì tự lập từ mẫu; bước chuyển khoản đã nhờ lập thì chờ danh sách tải lại.
  // Lỗi thì còn nút lập lại bên dưới.
  const { mutate: createContract } = create
  const autoId = !loading && current?.status === 'Reserved' && (contractId === null || foreign) ? current.contributionId : null
  const asked = useRef<number | null>(null)
  useEffect(() => {
    // Đang thấy bản của khoản khác thì gọi dù bước chuyển khoản đã nhờ lập (máy chủ trả lại đúng bản đã có).
    if (autoId === null || asked.current === autoId || (!foreign && contractDraftRequested.has(autoId))) return
    asked.current = autoId
    contractDraftRequested.add(autoId)
    createContract(autoId, {
      onSuccess: (k) => setMade({ contributionId: autoId, contractId: k.contractId }),
      onError: () => contractDraftRequested.delete(autoId),
    })
  }, [autoId, foreign, createContract])

  // Bên kia ký xong giữa lúc tải khoản góp và lúc tải hợp đồng: hợp đồng đã ghi khoản góp được xác nhận mà trang còn giữ bản cũ thì tải lại.
  const queryClient = useQueryClient()
  const outdated = c?.contributionStatus === 'Confirmed' && current?.status === 'Reserved'
  useEffect(() => {
    if (outdated) void queryClient.invalidateQueries({ predicate: (q) => !(q.queryKey[0] === 'contracts' && q.queryKey[1] === 'one') })
  }, [outdated, queryClient])

  if (!current) return pending ? <OpLoading /> : <OpEmpty title="Chưa có khoản góp nào ở Lô này" />

  return (
    <OpPanel
      title="Hợp đồng"
      lead={signFirst && current.status === 'Reserved' && !current.investorSigned
        ? 'Ký hợp đồng trước, rồi mới chuyển khoản. Không cần USB token.'
        : 'Xem hợp đồng rồi bấm xác nhận ký, không cần USB token.'}
      accent={!!c?.canSign}
      action={rows.length > 1 ? (
        <Select sm value={current.contributionId} aria-label="Chọn khoản góp" onChange={(e) => { signer.reset(); setPickedId(Number(e.target.value)) }}>
          {rows.map((r) => (
            <option key={r.contributionId} value={r.contributionId}>
              {formatVnd(r.amount)} ({r.status === 'Reserved' && r.paid ? 'Đã nhận tiền, chờ ký' : label('contribution', r.status)})
            </option>
          ))}
        </Select>
      ) : undefined}
    >
      {/* Đã trả mà chưa đủ chữ ký (BR-072/073): khoản góp được giữ tới hạn gọi vốn của Lô (expiresAt); tới hạn mà chưa đủ chữ ký thì
          job gọi vốn cho khoản này hết hạn và lập lệnh hoàn đủ số đã trả. Ghi ở đầu để nhà đầu tư yên tâm trước khi ký. */}
      {signFirst && current.operatorSignDueAt && (
        <OperatorWait reservation={current} fundingDeadline={fundingDeadline} scanWaiting={!!known && scanPending(known)} onWithdrawn={onWithdrawn} />
      )}
      {!signFirst && current.status === 'Reserved' && current.paid && (
        <OpNote tone="ok">
          Đã nhận {formatVnd(current.amount)}. Hạn ký hợp đồng: <strong>{formatDateTime(current.expiresAt)}</strong>.
          {' '}Tới hạn mà hợp đồng chưa đủ chữ ký thì khoản góp bị huỷ và bạn được hoàn lại đủ {formatVnd(current.amount)}.
        </OpNote>
      )}

      {loading ? <OpLoading /> : c ? (
        <ContractViewer contract={c} signer={signer} pdfHeight={440} />
      ) : (
        <>
          <OpDl items={[
            { label: 'Khoản góp', value: formatVnd(current.amount) },
            { label: 'Trạng thái', value: <StatusBadge kind="contribution" value={current.status} /> },
          ]} />
          {(create.isError || contract.isError) && <OpNote tone="danger">{errorMessage(create.error ?? contract.error)}</OpNote>}
          <div className="op-formfoot">
            <OpBtn disabled={create.isPending}
              onClick={() => create.mutate(current.contributionId, { onSuccess: (k) => setMade({ contributionId: current.contributionId, contractId: k.contractId }) })}>
              <FilePlus2 size={16} /> {create.isPending ? 'Đang lập…' : 'Lập hợp đồng từ mẫu'}
            </OpBtn>
          </div>
        </>
      )}

      {/* Khoản còn giữ chỗ mà chưa trả thì việc tiếp theo là chuyển khoản; đã trả thì chỉ còn chờ chữ ký (ghi chú ở đầu); đã xác nhận và đủ chữ ký thì xong. */}
      {signFirst && current.status === 'Reserved' && !current.paid && !current.investorSigned && (
        <CancelHold reservation={current} note="Hợp đồng chưa đủ chữ ký của khoản này sẽ bị huỷ và chỗ được trả lại." onCancelled={onCancelled} />
      )}
      {current.status === 'Reserved' ? !signFirst && !current.paid && (
        <div className="op-formfoot">
          <OpBtn variant={c?.status === 'FullySigned' ? 'primary' : 'ghost'} onClick={onPay}>Về bước chuyển khoản</OpBtn>
        </div>
      ) : c?.status === 'FullySigned' && (
        <div className="op-formfoot"><a className="rd-btn rd-btn--primary" href={portfolioHref(batchCode)}>Xem Lô đã góp</a></div>
      )}
    </OpPanel>
  )
}
