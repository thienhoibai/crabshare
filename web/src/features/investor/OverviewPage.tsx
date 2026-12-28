/* /investor — Tổng quan của nhà đầu tư: đầu trang chỉ có ba số tiền thật trên các Lô đã chốt vốn (BR-232) và việc cần làm; dưới là các Lô đã góp.
   GET /api/investor/portfolio, /api/batches/{code}/money-summary, /api/batches/{code}/decisions, /api/me/contracts, /api/me/settlements,
   /api/me/contributions, /api/me/kyc. Không có số dự kiến hay ước tính nào (BR-219). */
import { Sprout } from '../../shared/ui/icons'
import type {
  ContractSummary, ContributionResponse, DecisionResponse, KycStatusResponse, MoneySummaryResponse, SettlementSummary,
} from '../../shared/api/api.gen'
import { useAuthStore } from '../../shared/auth/authStore'
import { awaitsMySignature, scanPending } from '../../shared/contracts/contractsApi'
import {
  OpBadge, OpBtn, OpEmpty, OpHeading, OpLoading, OpNote, OpPanel, OpRow, OpSkeleton, OpTodo, QueryView, StatusBadge, crabImg, formatDateTime, formatVnd, label, useGet,
  type Todo,
} from '../../shared/ui/console'
import { MoneyStat, OfftakeBadge, batchApi, contributeHref, isFrozen, portfolioHref, ratioText, sumFigures, useGetMany, usePortfolio } from './investorShared'
import { lotLabel, useLotNames } from '../../shared/lots/lots'

export default function OverviewPage() {
  const user = useAuthStore((s) => s.user)
  const portfolio = usePortfolio()
  const items = portfolio.data?.items ?? []
  const frozen = items.filter(isFrozen)
  const money = useGetMany<MoneySummaryResponse>(frozen.map((p) => batchApi(p.batch.code, 'money-summary')))
  const decisions = useGetMany<DecisionResponse[]>(frozen.map((p) => batchApi(p.batch.code, 'decisions')))
  const contracts = useGet<ContractSummary[]>('/api/me/contracts', undefined, { retry: false })
  const settlements = useGet<SettlementSummary[]>('/api/me/settlements', undefined, { retry: false })
  const contributions = useGet<ContributionResponse[]>('/api/me/contributions', undefined, { retry: false })
  const kyc = useGet<KycStatusResponse>('/api/me/kyc', undefined, { retry: false })

  const lots = useLotNames()
  const mine = money.flatMap((q) => (!q.isError && q.data?.mine ? [q.data.mine] : []))
  const moneyMissing = money.filter((q) => q.isError).length
  const waiting = items.filter((p) => !isFrozen(p)).reduce((sum, p) => sum + p.confirmedAmount, 0)

  const held = (contributions.data ?? []).filter((c) => c.status === 'Reserved' && Date.parse(c.expiresAt) > Date.now())
  /** Hợp đồng chưa ký của khoản ở Lô ký trước trả sau: việc đầu tiên là ký, chuyển khoản sau. */
  const unsigned = (contracts.data ?? []).filter((c) => awaitsMySignature(c) && c.status === 'Draft' && c.nextSigner === 'Investor')
  /** Bản ký tay của Lô này đang chờ Admin đối chiếu: chưa mời chuyển khoản. */
  const scanned = (batchCode: string) => (contracts.data ?? []).some((c) => c.batchCode === batchCode && scanPending(c))
  const todoSources = [kyc, contributions, contracts, settlements, ...decisions]
  const todoPending = todoSources.some((q) => q.isPending)
  const todoFailed = todoSources.filter((q) => q.isError)
  const todos: (Todo & { deadline?: number })[] = [
    ...(kyc.data && kyc.data.verificationStatus !== 'Verified'
      ? [{ title: 'Xác minh danh tính', sub: 'Cần có trước khi góp vốn', href: '/investor/profile', tone: 'danger' as const, deadline: 0 }]
      : []),
    ...held
      // Đã trả ở Lô ký trước trả sau thì chỉ còn chờ người nuôi ký; quá hạn mới có việc: rút lại nếu muốn.
      .filter((c) => !c.operatorSignDueAt || c.canWithdraw)
      .map((c) => ({
        title: c.canWithdraw ? `Hợp đồng chưa đủ chữ ký sau 24 giờ, ${lotLabel(c.batchTitle)}`
          : unsigned.some((k) => k.batchCode === c.batchCode) ? `Ký hợp đồng rồi chuyển khoản, ${lotLabel(c.batchTitle)}`
            // Chưa ký mà chưa có hợp đồng (Lô mới lập lúc vào bước hợp đồng) thì chưa biết việc kế tiếp là ký hay chuyển khoản.
            : c.investorSigned && !c.paid && !scanned(c.batchCode) ? `Chuyển khoản cho ${lotLabel(c.batchTitle)}` : `Tiếp tục góp vốn ${lotLabel(c.batchTitle)}`,
        sub: c.canWithdraw ? `${formatVnd(c.amount)}, bạn rút lại được và được hoàn đủ 100%` : `${formatVnd(c.amount)}, giữ chỗ tới ${formatDateTime(c.expiresAt)}`,
        href: contributeHref(c.batchCode), tone: 'warn' as const, deadline: Date.parse(c.expiresAt),
      })),
    ...(contracts.data ?? [])
      // Khoản chưa ký, chưa trả ở Lô ký trước trả sau đã có dòng giữ chỗ ở trên.
      .filter((c) => awaitsMySignature(c) && !(unsigned.includes(c) && held.some((h) => h.batchCode === c.batchCode && !h.paid)))
      .map((c) => ({ title: `Ký hợp đồng ${c.contractNo}`, sub: `${lots.lot(c.batchCode)}, ${formatVnd(c.amount)}`, href: `/investor/contracts?id=${c.contractId}`, tone: 'gold' as const })),
    ...decisions
      .flatMap((q) => q.data ?? [])
      .filter((d) => d.canVote)
      .map((d) => ({ title: `Biểu quyết: ${label('decisionKind', d.kind)}`, sub: `${lots.lot(d.batchCode)}, hạn ${formatDateTime(d.closesAt)}`, href: portfolioHref(d.batchCode, 'decisions'), tone: 'gold' as const, deadline: Date.parse(d.closesAt) })),
    ...(settlements.data ?? [])
      .filter((s) => s.feedbackOpen)
      .map((s) => ({ title: `Xem bảng quyết toán ${lots.lot(s.batchCode)}`, sub: `Góp ý tới ${formatDateTime(s.feedbackDeadline)}`, href: `/investor/settlements/${s.settlementId}`, tone: 'info' as const, deadline: s.feedbackDeadline ? Date.parse(s.feedbackDeadline) : undefined })),
  ]
  todos.sort((a, b) => (a.deadline ?? Number.MAX_SAFE_INTEGER) - (b.deadline ?? Number.MAX_SAFE_INTEGER))

  return (
    <>
      <OpHeading
        title={`Chào ${user?.fullName ?? 'bạn'}`}
        description="Theo dõi vốn góp và những việc cần xử lý."
        action={<a className="rd-btn rd-btn--primary" href="/investor/batches"><Sprout size={17} /> Lô đang gọi vốn</a>}
      />

      <QueryView query={portfolio}>
        {(page) => (
          <>
            <div className="inv-overview">
              <OpPanel className="inv-action-queue" title="Việc cần làm" action={<span className="rd-muted">{todos.length} việc đã ghi nhận</span>}>
                {todos.length > 0 && <OpTodo items={todos} />}
                {todoPending && <OpLoading label="Đang kiểm tra việc cần làm…" />}
                {todoFailed.length > 0 && (
                  <OpNote tone="danger">
                    <p>Chưa kiểm tra được hết việc cần làm.</p>
                    <OpBtn variant="ghost" sm onClick={() => { for (const q of todoFailed) void q.refetch() }}>Thử lại</OpBtn>
                  </OpNote>
                )}
                {!todoPending && todoFailed.length === 0 && todos.length === 0 && <p className="rd-muted">Không có việc nào đang chờ.</p>}
              </OpPanel>
              <div className="inv-capital-summary op-stack">
                {money.some((q) => q.isPending)
                  ? <OpSkeleton variant="panel" rows={3} />
                  : moneyMissing > 0 && mine.length === 0
                    ? <OpEmpty title="Chưa tải được số liệu vốn" />
                    : <MoneyStat title={moneyMissing > 0 ? 'Vốn góp đã tải được' : 'Vốn góp ở Lô đã chốt'} figures={sumFigures(mine)}
                        sub={`${mine.length} Lô đã chốt vốn${moneyMissing > 0 ? `, còn ${moneyMissing} Lô chưa tải` : ''}`} />}
                {waiting > 0 && <p className="inv-waiting">Thêm <b>{formatVnd(waiting)}</b> đã xác nhận, chờ chốt vốn.</p>}
                {moneyMissing > 0 && <OpNote tone="danger">
                  <p>Chưa lấy được số tiền của {moneyMissing} Lô.</p>
                  <OpBtn variant="ghost" sm onClick={() => { for (const q of money) if (q.isError) void q.refetch() }}>Thử lại số liệu vốn</OpBtn>
                </OpNote>}
              </div>
            </div>

            {page.items.length === 0 ? (
              <OpEmpty title="Bạn chưa góp vốn vào Lô nào">Chọn một Lô đang gọi vốn để bắt đầu.</OpEmpty>
            ) : (
              <OpPanel title="Lô tôi đã góp" action={<a className="op-link" href="/investor/portfolio">Xem tất cả</a>}>
                <div>
                  {page.items.map((p) => (
                    <OpRow
                      key={p.batch.code}
                      href={portfolioHref(p.batch.code)}
                      media={crabImg(p.batch.crabType)}
                      title={p.batch.title}
                      sub={p.batch.operatorName}
                      mid={
                        <span className="op-inline">
                          <StatusBadge kind="batch" value={p.batch.status} />
                          <OfftakeBadge of={p} />
                          {p.batch.openAlerts > 0 && <OpBadge tone="danger">{p.batch.openAlerts} cảnh báo</OpBadge>}
                        </span>
                      }
                      end={<><b>{formatVnd(p.refundedAmount ?? p.confirmedAmount)}</b><small>{p.capitalBasis === 'Refunded' ? 'Đã hoàn đủ vốn' : `${ratioText(p.capitalRatio)} vốn của Lô`}</small></>}
                    />
                  ))}
                </div>
              </OpPanel>
            )}
          </>
        )}
      </QueryView>
    </>
  )
}
