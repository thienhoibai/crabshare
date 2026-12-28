/* /investor/portfolio/:code — Một Lô tôi đã góp (GET /api/investor/portfolio/{batchCode}).
   Đầu trang: ba số tiền của tôi (GET /api/batches/{code}/money-summary, BR-232) và tiến độ (GET /api/batches/{code}/progress, BR-143).
   Phần còn lại nằm trong các mục chọn bằng ?tab=: Toàn cảnh, Khoản góp, Bao tiêu, Nhật trình, Thiết bị, Biểu quyết, Quyết toán. */
import { useParams, useSearchParams } from 'react-router'
import { ArrowLeft, ShoppingBag } from '../../shared/ui/icons'
import type { BatchProgressResponse, DecisionResponse, MoneySummaryResponse, PortfolioDetail, SurvivalStatusResponse } from '../../shared/api/api.gen'
import { SurvivalSummary } from '../../shared/batch/survival'
import BatchTimeline from '../timeline/BatchTimeline'
import {
  OpBack, OpBadge, OpEmpty, OpError, OpFacts, OpHeading, OpNote, OpPanel, OpSkeleton, OpStat, OpTabs, PageTransition, StatusBadge, errorMessage, formatDateTime, formatVnd, label, useGet,
} from '../../shared/ui/console'
import { HarvestNoticeNote } from '../../shared/harvest/HarvestNotice'
import { DecisionList } from './DecisionList'
import { MoneyStat, batchApi, enc, isFrozen, offtakeAction, portfolioHref, ratioText, type PortfolioTab } from './investorShared'
import { ContributionsTab } from './portfolio/ContributionsTab'
import { DevicesTab } from './portfolio/DevicesTab'
import { OverviewTab } from './portfolio/OverviewTab'
import { OfftakeTab } from './portfolio/OfftakeTab'
import { SettlementTab } from './portfolio/SettlementTab'
import { LotName } from '../../shared/lots/lots'

const TABS: { key: PortfolioTab; label: string }[] = [
  { key: 'overview', label: 'Toàn cảnh' },
  { key: 'contributions', label: 'Khoản góp' },
  { key: 'offtake', label: 'Bao tiêu' },
  { key: 'timeline', label: 'Nhật trình' },
  { key: 'devices', label: 'Thiết bị' },
  { key: 'decisions', label: 'Biểu quyết' },
  { key: 'settlement', label: 'Quyết toán' },
]

const LEGACY_PORTFOLIO_TABS: Record<string, PortfolioTab> = {
  'khoan-gop': 'contributions',
  'nhat-trinh': 'timeline',
  'thiet-bi': 'devices',
  'bieu-quyet': 'decisions',
  'quyet-toan': 'settlement',
}

/** Ba số tiền của tôi và bốn số tiến độ, luôn ở đầu trang. */
function Summary({ detail }: { detail: PortfolioDetail }) {
  const { position } = detail
  const code = position.batch.code
  const frozen = isFrozen(position)
  const money = useGet<MoneySummaryResponse>(frozen ? batchApi(code, 'money-summary') : null, undefined, { retry: false })
  const progress = useGet<BatchProgressResponse>(batchApi(code, 'progress'), undefined, { retry: false })
  const share = `${ratioText(position.capitalRatio)} vốn của Lô`
  const paid = position.settlement

  return (
    <div className="op-grid inv-position">
      <div className="op-span-7">
        {position.capitalBasis === 'Refunded' ? (
          <OpStat label="Đã hoàn cho tôi" value={new Intl.NumberFormat('vi-VN').format(position.refundedAmount ?? 0)} unit="đ"
            sub={`Lô đã huỷ, hoàn đủ vốn góp${position.refundedAt ? ` lúc ${formatDateTime(position.refundedAt)}` : ''}`} />
        ) : paid ? (
          // Lô đã quyết toán: điều nhà đầu tư cần là góp bao nhiêu, nhận về bao nhiêu, không phải số đã giải ngân theo mốc.
          <OpStat className="inv-money" label="Tôi nhận về từ Lô này" value={new Intl.NumberFormat('vi-VN').format(paid.netPayout)} unit="đ"
            sub={`Đã góp ${formatVnd(position.confirmedAmount)}, ${share}`}>
            <ul className="inv-money__ledger">
              <li><span>Vốn hoàn</span><b>{formatVnd(paid.capitalReturn)}</b></li>
              <li><span>Phần chia</span><b>{formatVnd(paid.profitShare)}</b></li>
              {paid.taxWithheld > 0 && <li><span>Khấu trừ thuế</span><b>{formatVnd(-paid.taxWithheld)}</b></li>}
            </ul>
          </OpStat>
        ) : frozen && money.isPending ? <OpSkeleton variant="panel" rows={3} />
          : money.data?.mine ? <MoneyStat title="Tôi đã góp vào Lô này" figures={money.data.mine} sub={share} />
            : (
              <OpStat label="Tôi đã góp vào Lô này" value={new Intl.NumberFormat('vi-VN').format(position.confirmedAmount)} unit="đ"
                sub={frozen ? `${share}, chưa lấy được số giải ngân` : `${share}, Lô chưa chốt vốn nên chưa giải ngân`} />
            )}
      </div>
      {progress.data && (
        <OpPanel className="op-span-5" title="Tiến độ">
          <OpFacts items={[
            { label: 'Cua đang nuôi', value: `${progress.data.crabsAlive} con`, tone: 'ok' },
            { label: 'Số ngày nuôi', value: progress.data.daysRaised ?? '—' },
            { label: 'Đã chết', value: progress.data.deadCrabs ?? '—', tone: 'danger' },
            ...(progress.data.lostCrabs ? [{ label: 'Thất thoát', value: progress.data.lostCrabs, tone: 'danger' as const }] : []),
            { label: 'Đã giao hoặc bán', value: progress.data.deliveredOrSoldCrabs ?? '—' },
          ]} />
        </OpPanel>
      )}
    </div>
  )
}

function DecisionsTab({ code, frozen }: { code: string; frozen: boolean }) {
  const decisions = useGet<DecisionResponse[]>(frozen ? batchApi(code, 'decisions') : null, undefined, { retry: false })
  const survival = useGet<SurvivalStatusResponse>(frozen ? batchApi(code, 'survival-status') : null, undefined, { retry: false })
  if (!frozen) return <OpEmpty title="Lô chưa chốt vốn nên chưa có biểu quyết" />
  if (decisions.isPending) return <OpSkeleton variant="panel" rows={3} />
  if (decisions.isError) return <OpError error={decisions.error} onRetry={() => void decisions.refetch()} />
  return (
    <div className="op-stack">
      {survival.data && <SurvivalSummary status={survival.data} audience="investor" />}
      {survival.isError && <OpError error={survival.error} onRetry={() => void survival.refetch()} />}
      {decisions.data.length === 0
        ? <OpEmpty title="Lô này chưa có cuộc biểu quyết nào" />
        : <DecisionList decisions={[...decisions.data].reverse()} />}
    </div>
  )
}

export default function PortfolioDetailPage() {
  const { code = '' } = useParams()
  const [params, setParams] = useSearchParams()
  const detail = useGet<PortfolioDetail>(`/api/investor/portfolio/${enc(code)}`, undefined, { retry: false })
  const rawTab = params.get('tab')
  const mappedTab = rawTab ? (LEGACY_PORTFOLIO_TABS[rawTab] ?? rawTab) : null
  const tab = TABS.find((t) => t.key === mappedTab)?.key ?? 'overview'

  if (detail.isPending) return <OpSkeleton variant="hero" />
  if (detail.isError) {
    return (
      <>
        <OpHeading crumb={<OpBack href="/investor/portfolio"><ArrowLeft size={16} /> Lô tôi đã góp</OpBack>} title={<LotName code={code} />} />
        <OpEmpty title="Không mở được Lô này">{errorMessage(detail.error)}</OpEmpty>
      </>
    )
  }

  const d = detail.data
  const b = d.position.batch
  return (
    <>
      <OpHeading
        crumb={<OpBack href="/investor/portfolio"><ArrowLeft size={16} /> Lô tôi đã góp</OpBack>}
        description={`${label('crabType', b.crabType)}, ${b.operatorName}`}
        title={b.title}
        action={
          <>
            {b.openAlerts > 0 && <a className="inv-alert-link" href={portfolioHref(b.code, 'timeline')} title="Xem nhật trình để theo dõi cảnh báo"><OpBadge tone="danger">{b.openAlerts} cảnh báo</OpBadge></a>}
            <StatusBadge kind="batch" value={b.status} />
            {tab !== 'offtake' && offtakeAction(d.position) && <a className="rd-btn rd-btn--primary" href={portfolioHref(b.code, 'offtake')}><ShoppingBag size={17} /> {offtakeAction(d.position)}</a>}
          </>
        }
      />
      <HarvestNoticeNote batchCode={b.code} audience="investor" />
      {d.procurement && (
        <OpPanel title="Trạng thái mua nguồn" subtitle={d.procurement.effectiveDeliveryDueAt ? `Hạn giao hiện hành: ${formatDateTime(d.procurement.effectiveDeliveryDueAt)}` : undefined}>
          <OpNote tone={d.procurement.waitingFor?.startsWith('Admin') || d.procurement.waitingFor === 'OperatorOverdue' ? 'warn' : 'info'}>
            {d.procurement.publicMessage}
          </OpNote>
          {(d.procurement.capitalCollected > 0 || d.procurement.depositCollected > 0) && (
            <OpFacts items={[
              { label: 'Vốn đã hoàn / tổng', value: `${formatVnd(d.procurement.capitalRefunded)} / ${formatVnd(d.procurement.capitalCollected)}` },
              { label: 'Trạng thái hoàn vốn', value: d.procurement.capitalRefundStatus },
              ...(d.procurement.depositCollected > 0 ? [
                { label: 'Cọc đã hoàn / tổng', value: `${formatVnd(d.procurement.depositRefunded)} / ${formatVnd(d.procurement.depositCollected)}` },
                { label: 'Trạng thái hoàn cọc', value: d.procurement.depositRefundStatus },
              ] : []),
            ]} />
          )}
        </OpPanel>
      )}
      <OpTabs<PortfolioTab> items={TABS} value={tab} onChange={(key) => setParams(key === 'overview' ? {} : { tab: key }, { replace: true })} label="Các mục của Lô" />
      {tab !== 'offtake' && <Summary detail={d} />}

      <PageTransition key={tab}>
        {tab === 'overview' && <OverviewTab code={b.code} cancelled={b.status === 'Cancelled'} />}
        {tab === 'contributions' && <ContributionsTab detail={d} />}
        {tab === 'offtake' && <OfftakeTab code={b.code} invested={d.position.confirmedAmount > 0} mine={d.position.offtake?.myCrabs ?? 0} open={b.status === 'Funding'} />}
        {tab === 'timeline' && <BatchTimeline code={b.code} />}
        {tab === 'devices' && <DevicesTab code={b.code} />}
        {tab === 'decisions' && <DecisionsTab code={b.code} frozen={isFrozen(d.position)} />}
        {tab === 'settlement' && <SettlementTab detail={d} />}
      </PageTransition>
    </>
  )
}
