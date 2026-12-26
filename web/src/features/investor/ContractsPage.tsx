/* /investor/contracts — Hợp đồng của các khoản góp của tôi (GET /api/me/contracts/paged): trạng thái, xem và tải PDF (GET /api/contracts/{id}/file),
   ký số khi mình chưa ký (POST /api/contracts/{id}/sign), bên nào ký trước cũng được. Hợp đồng đang mở chọn bằng ?id=; chưa chọn thì mở hợp đồng đang chờ tôi ký. */
import { Download } from '../../shared/ui/icons'
import type { ContractPage, ContractSummary } from '../../shared/api/api.gen'
import { ContractViewer } from '../../shared/contracts/ContractViewer'
import { awaitsSignature, scanPending, useContract } from '../../shared/contracts/contractsApi'
import { useSignActions } from '../../shared/contracts/useSignActions'
import {
  Money, OpBadge, OpBtn, OpEmpty, OpError, OpHeading, OpPanel, OpSkeleton, OpTable, Pager, QueryView, SearchBox, Select, StatusBadge, openFile, useGet,
  useUrlFilters,
} from '../../shared/ui/console'
import { LotName } from '../../shared/lots/lots'

/** Nhóm hợp đồng theo chữ ký còn thiếu; máy chủ tính "chờ tôi" theo Bên đang đăng nhập. */
const GROUPS = { AwaitingMe: 'Chờ tôi ký', AwaitingOther: 'Chờ người nuôi ký', Done: 'Đủ chữ ký' }
const waitsForMe = (c: ContractSummary) => awaitsSignature(c, 'Investor')

export default function ContractsPage() {
  const filters = useUrlFilters()
  const q = filters.get('q')
  const group = filters.get('group') in GROUPS ? filters.get('group') : ''
  const list = useGet<ContractPage>('/api/me/contracts/paged', { q, group, page: filters.page, pageSize: 20 })
  const picked = Number(filters.get('id')) || null
  // Máy chủ xếp hợp đồng chờ tôi ký lên đầu nên trang 1 luôn có nó.
  const selected = picked ?? list.data?.items.find(waitsForMe)?.contractId ?? null
  const contract = useContract(selected, 'Operator')
  const signer = useSignActions(selected)
  const c = contract.data
  const pin = (id: number) => filters.set({ id, page: filters.page })
  const open = (id: number) => { signer.reset(); pin(id) }

  return (
    <>
      <OpHeading title="Hợp đồng" description="Xem hợp đồng rồi bấm xác nhận ký, không cần USB token." />

      <QueryView query={list}>
        {({ items, page, pageSize, total }) => total === 0 && !q && !group ? (
          <OpEmpty title="Bạn chưa có hợp đồng nào"><a className="rd-btn rd-btn--primary" href="/investor/batches">Xem Lô đang gọi vốn</a></OpEmpty>
        ) : (
          <>
            <div className="op-toolbar">
              <SearchBox label="Tìm hợp đồng" placeholder="Tên Lô, tên trại hoặc số hợp đồng" value={q} onSearch={(term) => filters.set({ q: term })} />
              <Select aria-label="Chữ ký" value={group} onChange={(e) => filters.set({ group: e.target.value })}>
                <option value="">Mọi trạng thái ký</option>
                {Object.entries(GROUPS).map(([value, text]) => <option key={value} value={value}>{text}</option>)}
              </Select>
            </div>
            <OpPanel>
              <OpTable
                rows={items}
                rowKey={(r) => r.contractId}
                empty="Không có hợp đồng nào khớp"
                columns={[
                  { key: 'no', header: 'Hợp đồng', cell: (r) => <><b className="op-mono">{r.contractNo}</b><br /><small className="rd-muted"><LotName code={r.batchCode} /></small></> },
                  { key: 'amount', header: 'Vốn góp', num: true, cell: (r) => <Money value={r.amount} /> },
                  {
                    key: 'status', header: 'Trạng thái', cell: (r) => (scanPending(r)
                      ? <OpBadge tone="info">Chờ duyệt</OpBadge>
                      : waitsForMe(r) ? <OpBadge tone="gold">Tới lượt bạn ký</OpBadge>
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
              <Pager page={page} pageSize={pageSize} total={total} onChange={(to) => filters.set({ page: to })} />
            </OpPanel>
          </>
        )}
      </QueryView>

      {selected !== null && (
        contract.isPending ? <OpSkeleton variant="panel" rows={4} />
          : contract.isError ? <OpError error={contract.error} onRetry={() => void contract.refetch()} />
            : c && (
              <OpPanel title={`Hợp đồng ${c.contractNo}`} accent={c.canSign}>
                {/* Ghim hợp đồng đang ký lên ?id=: ký xong nó không còn là "hợp đồng chờ tôi ký" nhưng vẫn phải hiện kết quả. */}
                <ContractViewer contract={c} signer={{ ...signer, onSign: () => { pin(c.contractId); signer.onSign() } }} />
              </OpPanel>
            )
      )}
    </>
  )
}
