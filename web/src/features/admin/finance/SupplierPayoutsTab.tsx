/* Mục "Trả nhà cung cấp" của trang Duyệt giải ngân: tiền cua đi thẳng từ tài khoản của Lô tới nhà cung cấp trong 24 giờ sau khi QC nhận xong.
   GET /api/admin/supplier-payouts?q=&status=&page=, POST /api/admin/supplier-payouts/{poNo}/pay. */
import { useState } from 'react'
import { HandCoins } from '../../../shared/ui/icons'
import type { SupplierPayoutPage, SupplierPayoutResponse } from '../../../shared/api/api.gen'
import { bankShortName } from '../../accounts/BankAccountFields'
import { SUPPLIER_PAYOUT_STATUS } from '../../../shared/batch/supplierPayout'
import {
  Money, OpBadge, OpBtn, OpConfirm, OpDl, OpPanel, OpTable, OpTabs, Pager, QueryView, SearchBox, formatDateTime, formatVnd, useGet, useSend, useUrlFilters,
} from '../../../shared/ui/console'
import { Cell, formatNumber } from '../quality/shared'
import { BANK_POLL_MS } from './financeModel'

function PayDialog({ payout, onClose }: { payout: SupplierPayoutResponse; onClose: () => void }) {
  const pay = useSend<SupplierPayoutResponse, void>('post', `/api/admin/supplier-payouts/${encodeURIComponent(payout.poNo ?? '')}/pay`, {
    success: (p) => (p.status === 'Paid' ? 'Đã chuyển tiền cua cho nhà cung cấp.' : 'Đã gửi lệnh, đang chờ ngân hàng xác nhận.'),
    quietError: true,
    onSuccess: onClose,
  })
  return (
    <OpConfirm
      wide
      title="Trả tiền cua cho nhà cung cấp"
      sub={`${payout.batchTitle} · ${payout.operatorName}`}
      confirmLabel={`Chuyển ${formatVnd(payout.amountVnd)}`}
      pending={pay.isPending}
      error={pay.error}
      onConfirm={() => pay.mutate()}
      onClose={onClose}
    >
      <OpDl items={[
        { label: 'Người nhận', value: payout.supplierName ?? '' },
        { label: 'Tài khoản', value: `${bankShortName(payout.bankCode ?? '')} · ${payout.accountNo ?? ''} · ${payout.accountHolderName ?? ''}` },
        { label: 'Cua QC đã nhận', value: `${formatNumber(payout.acceptedCount)} con · ${formatNumber(payout.acceptedWeightKg)} kg` },
        { label: 'Tiền cua thực nhận', value: formatVnd(payout.netPayableVnd) },
        { label: 'Ngân sách tiền cua', value: formatVnd(payout.seedBudgetVnd) },
        ...(payout.operatorOverageVnd > 0 ? [{ label: 'Hộ nuôi tự trả phần vượt', value: formatVnd(payout.operatorOverageVnd) }] : []),
        ...(payout.underBudgetVnd > 0 ? [{ label: 'Giữ lại trong tài khoản Lô', value: formatVnd(payout.underBudgetVnd) }] : []),
        { label: 'Chuyển cho nhà cung cấp', value: formatVnd(payout.amountVnd), total: true },
      ]} />
    </OpConfirm>
  )
}

export default function SupplierPayoutsTab() {
  const filters = useUrlFilters()
  const q = filters.get('q')
  const paid = filters.get('view') === 'paid'
  const [target, setTarget] = useState<SupplierPayoutResponse | null>(null)
  const list = useGet<SupplierPayoutPage>('/api/admin/supplier-payouts', { q, status: paid ? 'Paid' : undefined, page: filters.page, pageSize: 20 }, {
    refetchInterval: (query) => (query.state.data?.items.some((p) => p.status === 'Sending') ? BANK_POLL_MS : false),
  })
  return (
    <>
      <div className="op-toolbar">
        <SearchBox label="Tìm khoản trả nhà cung cấp" placeholder="Tên Lô, hộ nuôi, nhà cung cấp" value={q} onSearch={(term) => filters.set({ q: term })} />
        <OpTabs
          label="Trạng thái trả"
          value={paid ? 'paid' : 'waiting'}
          onChange={(key) => filters.set({ view: key === 'paid' ? 'paid' : null })}
          items={[{ key: 'waiting', label: 'Chưa trả' }, { key: 'paid', label: 'Đã trả' }]}
        />
      </div>
      <QueryView query={list}>
        {(page) => (
          <OpPanel>
            <OpTable
              rows={page.items}
              rowKey={(p) => p.poNo ?? p.batchCode}
              empty={q ? 'Không có khoản nào khớp' : paid ? 'Chưa trả nhà cung cấp nào' : 'Không có tiền cua nào chờ trả'}
              columns={[
                { key: 'batch', header: 'Lô', cell: (p) => <Cell main={<b>{p.batchTitle}</b>} sub={p.operatorName} /> },
                {
                  key: 'supplier', header: 'Nhà cung cấp',
                  cell: (p) => (
                    <Cell
                      main={p.supplierPartyId ? <a className="op-link" href={`/admin/parties/${p.supplierPartyId}`}>{p.supplierName}</a> : p.supplierName}
                      sub={p.accountNo ? `${bankShortName(p.bankCode ?? '')} · ${p.accountNo}` : 'Chưa có tài khoản đã xác minh'}
                    />
                  ),
                },
                {
                  key: 'amount', header: 'Số tiền', num: true,
                  cell: (p) => <Cell main={<Money value={p.amountVnd} />} sub={`${formatNumber(p.acceptedCount)} con · ${formatNumber(p.acceptedWeightKg)} kg`} />,
                },
                {
                  key: 'due', header: paid ? 'Trả lúc' : 'Hạn trả',
                  cell: (p) => (
                    <span className="op-inline">
                      {formatDateTime(paid ? p.paidAt : p.dueAt)}
                      {p.isLate && <OpBadge tone="danger">Quá hạn</OpBadge>}
                    </span>
                  ),
                },
                {
                  key: 'status', header: 'Trạng thái',
                  cell: (p) => {
                    const [text, tone] = SUPPLIER_PAYOUT_STATUS[p.status] ?? [p.status, 'mute']
                    if (p.status === 'Ready') return <OpBtn sm onClick={() => setTarget(p)}><HandCoins size={15} /> Duyệt và chuyển</OpBtn>
                    return (
                      <div className="op-stack">
                        <Cell main={<OpBadge tone={tone}>{text}</OpBadge>} sub={p.blockedReason ?? undefined} />
                        {p.status === 'Failed' && <OpBtn sm onClick={() => setTarget(p)}><HandCoins size={15} /> Chuyển lại</OpBtn>}
                      </div>
                    )
                  },
                },
              ]}
            />
            <Pager page={page.page} pageSize={page.pageSize} total={page.total} onChange={(n) => filters.set({ page: n })} />
          </OpPanel>
        )}
      </QueryView>
      {target && <PayDialog payout={target} onClose={() => setTarget(null)} />}
    </>
  )
}
