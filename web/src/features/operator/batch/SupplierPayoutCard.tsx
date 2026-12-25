/* Hộ nuôi theo dõi tiền cua CrabShare trả thẳng nhà cung cấp: GET /api/batches/{code}/supplier-payout. */
import type { SupplierPayoutResponse } from '../../../shared/api/api.gen'
import { bankShortName } from '../../accounts/BankAccountFields'
import { SUPPLIER_PAYOUT_STATUS } from '../../../shared/batch/supplierPayout'
import { OpBadge, OpFacts, OpNote, OpPanel, QueryView, formatDateTime, formatVnd, useGet } from '../../../shared/ui/console'
import { num } from '../opA'

const nextStep = (p: SupplierPayoutResponse) => {
  switch (p.status) {
    case 'Paid': return `Đã chuyển ${formatDateTime(p.paidAt)} tới ${bankShortName(p.bankCode ?? '')} ${p.accountNo ?? ''}.`
    case 'WaitingIntake': return 'QC nhận xong cua của cả Lô, CrabShare chuyển tiền cua thẳng cho nhà cung cấp trong 24 giờ.'
    case 'Ready': case 'Failed': return p.isLate
      ? `Khoản này quá hạn từ ${formatDateTime(p.dueAt)}, Admin đã được nhắc.`
      : `CrabShare chuyển trước ${formatDateTime(p.dueAt)}.${p.operatorOverageVnd > 0 ? '' : ' Bạn không phải trả khoản này.'}`
    case 'Sending': return 'Lệnh chuyển tiền đã gửi sang ngân hàng.'
    case 'Blocked': return p.blockedReason ?? 'Admin đang xử lý.'
    case 'Stopped': return 'Lô đang đối soát dừng mua nguồn nên chưa chuyển tiền.'
    default: return 'Nhà cung cấp đã được trả đủ.'
  }
}

export function SupplierPayoutCard({ code }: { code: string }) {
  const payout = useGet<SupplierPayoutResponse>(`/api/batches/${encodeURIComponent(code)}/supplier-payout`, undefined, { retry: false })
  const [text, tone] = SUPPLIER_PAYOUT_STATUS[payout.data?.status ?? ''] ?? ['', 'mute']
  return (
    <OpPanel title="Tiền cua trả nhà cung cấp" subtitle={payout.data?.supplierName ?? undefined} action={text ? <OpBadge tone={tone}>{text}</OpBadge> : undefined}>
      <QueryView query={payout}>
        {(p) => (
          <div className="op-stack">
            {p.status !== 'WaitingIntake' && (
              <OpFacts items={[
                { label: 'Cua đã nhận', value: `${num(p.acceptedCount)} con · ${num(p.acceptedWeightKg)} kg` },
                { label: 'CrabShare trả', value: formatVnd(p.amountVnd), tone: p.status === 'Paid' ? 'ok' : undefined },
                ...(p.operatorOverageVnd > 0 ? [{ label: 'Bạn tự trả phần vượt', value: formatVnd(p.operatorOverageVnd), tone: 'warn' as const }] : []),
              ]} />
            )}
            <p className="rd-muted">{nextStep(p)}</p>
            {p.operatorOverageVnd > 0 && (
              <OpNote tone="warn">Cua cân nặng hơn ngân sách {formatVnd(p.seedBudgetVnd)} nên bạn trả nhà cung cấp phần vượt {formatVnd(p.operatorOverageVnd)}.</OpNote>
            )}
          </div>
        )}
      </QueryView>
    </OpPanel>
  )
}
