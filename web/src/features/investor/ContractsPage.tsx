/* /investor/contracts — Hợp đồng của các khoản góp của tôi (GET /api/me/contracts): trạng thái, xem và tải PDF (GET /api/contracts/{id}/file),
   ký số khi mình chưa ký (POST /api/contracts/{id}/sign). Lô ký trước trả sau: ký rồi chuyển khoản; Lô cũ bên nào ký trước cũng được. Hợp đồng đang mở chọn bằng ?id=; chưa chọn thì mở hợp đồng đang chờ tôi ký. */
import { useSearchParams } from 'react-router'
import { Download } from '../../shared/ui/icons'
import type { ContractSummary } from '../../shared/api/api.gen'
import { ContractViewer } from '../../shared/contracts/ContractViewer'
import { awaitsSignature, scanPending, useContract } from '../../shared/contracts/contractsApi'
import { useSignActions } from '../../shared/contracts/useSignActions'
import { contributeHref } from './investorShared'
import {
  Money, OpBadge, OpBtn, OpEmpty, OpError, OpHeading, OpPanel, OpSkeleton, OpTable, QueryView, StatusBadge, openFile, useGet,
} from '../../shared/ui/console'

const waitsForMe = (c: ContractSummary) => awaitsSignature(c, 'Investor')

export default function ContractsPage() {
  const [params, setParams] = useSearchParams()
  const list = useGet<ContractSummary[]>('/api/me/contracts')
  const picked = Number(params.get('id')) || null
  const selected = picked ?? list.data?.find(waitsForMe)?.contractId ?? null
  const contract = useContract(selected, 'Operator')
  const signer = useSignActions(selected)
  const c = contract.data
  const open = (id: number) => { signer.reset(); setParams({ id: String(id) }, { replace: true }) }

  return (
    <>
      <OpHeading title="Hợp đồng" description="Xem hợp đồng rồi bấm xác nhận ký, không cần USB token." />

      <QueryView query={list}>
        {(rows) => rows.length === 0 ? (
          <OpEmpty title="Bạn chưa có hợp đồng nào"><a className="rd-btn rd-btn--primary" href="/investor/batches">Xem Lô đang gọi vốn</a></OpEmpty>
        ) : (
          <OpPanel>
            <OpTable
              rows={rows}
              rowKey={(r) => r.contractId}
              columns={[
                { key: 'no', header: 'Hợp đồng', cell: (r) => <><b className="op-mono">{r.contractNo}</b><br /><small className="rd-muted">Lô {r.batchCode}</small></> },
                { key: 'amount', header: 'Vốn góp', num: true, cell: (r) => <Money value={r.amount} /> },
                {
                  key: 'status', header: 'Trạng thái', cell: (r) => (scanPending(r)
                    ? <OpBadge tone="info">Chờ duyệt</OpBadge>
                    : waitsForMe(r) ? <OpBadge tone="gold">Tới lượt bạn ký</OpBadge>
                      : r.awaitingPayment ? <OpBadge tone="warn">Chờ bạn chuyển khoản</OpBadge>
                        : <StatusBadge kind="contract" value={r.status} />),
                },
                {
                  key: 'act', header: '', cell: (r) => (
                    <span className="op-inline">
                      <OpBtn variant={r.contractId === selected ? 'selected' : 'ghost'} sm onClick={() => open(r.contractId)}>{waitsForMe(r) ? 'Xem và ký' : 'Xem'}</OpBtn>
                      <OpBtn variant="ghost" sm aria-label={`Tải PDF hợp đồng ${r.contractNo}`} onClick={() => void openFile(`/api/contracts/${r.contractId}/file`, `${r.contractNo}.pdf`)}>
                        <Download size={15} /> PDF
                      </OpBtn>
                    </span>
                  ),
                },
              ]}
            />
          </OpPanel>
        )}
      </QueryView>

      {selected !== null && (
        contract.isPending ? <OpSkeleton variant="panel" rows={4} />
          : contract.isError ? <OpError error={contract.error} onRetry={() => void contract.refetch()} />
            : c && (
              <OpPanel title={`Hợp đồng ${c.contractNo}`} accent={c.canSign}>
                {/* Ghim hợp đồng đang ký lên ?id=: ký xong nó không còn là "hợp đồng chờ tôi ký" nhưng vẫn phải hiện kết quả. */}
                <ContractViewer contract={c} signer={{ ...signer, onSign: () => { setParams({ id: String(c.contractId) }, { replace: true }); signer.onSign() } }} />
                {c.awaitingPayment && <div className="op-formfoot"><a className="rd-btn rd-btn--primary" href={contributeHref(c.batchCode)}>Chuyển khoản</a></div>}
              </OpPanel>
            )
      )}
    </>
  )
}
