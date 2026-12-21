import { useMemo } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { ArrowLeft, ArrowRight } from '../../shared/ui/icons'
import type { BatchResponse, CostPlanRequest } from '../../shared/api/api.gen'
import { http } from '../../shared/api/http'
import {
  OpBtn,
  OpNote,
  OpPanel,
  errorMessage,
  formatVnd,
  toast,
  useGet,
} from '../../shared/ui/console'
import { BatchCapitalPlanSummary } from '../../shared/batch/BatchCapitalPlanSummary'
import type {
  CapitalPlanSummaryResponse,
  CapitalPolicyResponse,
  SeedPayoutMode,
} from '../../shared/batch/capitalPlanTypes'

interface BatchCapitalExtended extends BatchResponse {
  minPlannedQuantity?: number | null
  seedPayoutMode?: SeedPayoutMode | null
  capitalPlanSummary?: CapitalPlanSummaryResponse | null
}

/** Giá và định mức thức ăn, điện nước đọc từ tham số nền tảng (/api/batches/cost-norms), bước này không dùng. */
type PlanPolicy = Omit<
  CapitalPolicyResponse,
  | 'feedPctDefaultPerDay' | 'feedPctHardCapPerDay' | 'feedUnitPriceRefVnd' | 'feedUnitPriceHardMaxVnd'
  | 'utilitiesRateDefaultVnd' | 'utilitiesRateHardMaxVnd'
>

const DEFAULT_POLICY: PlanPolicy = {
  policyId: 0,
  crabType: 'FatteningMudCrab',
  minViableRatioMinPct: 70,
  minViableRatioDefaultPct: 80,
  minViableRatioMaxPct: 95,
  opsM1SharePct: 50,
  allowDirectSupplierPayout: true,
  allowCreditReimbursePayout: true,
  maxSourcingLots: 4,
  effectiveFrom: '2026-01-01T00:00:00+07:00',
}

export default function BatchDisbursementPlanStep({
  batch,
  onBack,
  onSaved,
}: {
  batch: BatchResponse
  onBack: () => void
  onSaved: (saved: BatchResponse) => void
}) {
  const ext = batch as BatchCapitalExtended
  const queryClient = useQueryClient()
  const policyQuery = useGet<CapitalPolicyResponse>(
    '/api/batches/capital-policies',
    { crabType: batch.crabType },
    { retry: false },
  )
  const policy: PlanPolicy = policyQuery.data ?? DEFAULT_POLICY

  // Giữ tương thích backend nhưng không hiển thị lựa chọn cơ chế chi hay chia nhiều đợt thu mua trên giao diện.
  const payoutMode: SeedPayoutMode =
    (ext.seedPayoutMode as SeedPayoutMode) ?? 'CreditReimburseOperator'

  const planItems = batch.costPlan?.items ?? []
  const seedItem = planItems.find((i) => i.category === 'Seed')
  const feedAmount = planItems.filter((i) => i.category === 'Feed').reduce((s, i) => s + i.amount, 0)
  const utilitiesAmount = planItems.filter((i) => i.category === 'Utilities').reduce((s, i) => s + i.amount, 0)
  const seedAmount = seedItem?.amount ?? 0
  const directTotal = seedAmount + feedAmount + utilitiesAmount
  const plannedQty = Math.max(1, batch.plannedQuantity)

  const liveSummary = useMemo<CapitalPlanSummaryResponse>(() => {
    const minCrabs = ext.minPlannedQuantity
      ? Math.min(plannedQty, Math.max(1, ext.minPlannedQuantity))
      : Math.ceil((plannedQty * policy.minViableRatioDefaultPct) / 100)
    const costPerCrab = Math.ceil(directTotal / plannedQty)
    const targetCapital = costPerCrab * plannedQty
    const minViableCapital = costPerCrab * minCrabs
    const ratio = minCrabs / plannedQty
    const scale = (v: number) => Math.round(v * ratio)
    const minSeed = scale(seedAmount)
    const minFeed = scale(feedAmount)
    const minUtil = scale(utilitiesAmount)
    const opsM1Pct = policy.opsM1SharePct
    const opsM2Pct = 100 - opsM1Pct
    const opsTarget = feedAmount + utilitiesAmount
    const opsM1Target = Math.floor((opsTarget * opsM1Pct) / 100)
    const opsM2Target = Math.max(0, opsTarget - opsM1Target)
    const opsMin = minFeed + minUtil
    const opsM1Min = Math.floor((opsMin * opsM1Pct) / 100)
    const opsM2Min = Math.max(0, opsMin - opsM1Min)

    return {
      policyId: policy.policyId,
      minPlannedQuantity: minCrabs,
      plannedQuantity: plannedQty,
      seedPayoutMode: payoutMode,
      opsM1SharePct: opsM1Pct,
      contingencyAmountVnd: 0,
      targetScenario: {
        crabs: plannedQty,
        totalCapital: targetCapital,
        seedAmount,
        feedAmount,
        utilitiesAmount,
        contingencyAmount: 0,
        costPerCrab,
      },
      minViableScenario: {
        crabs: minCrabs,
        totalCapital: minViableCapital,
        seedAmount: minSeed,
        feedAmount: minFeed,
        utilitiesAmount: minUtil,
        contingencyAmount: 0,
        costPerCrab,
      },
      disbursementRules: [
        {
          code: 'SEED',
          title: 'Tiền mua cua đầu vào',
          costBehavior: 'Variable',
          targetAmount: seedAmount,
          minViableAmount: minSeed,
          beneficiaryLabel: 'Tài khoản Lô chi theo số kg thực nhận',
          drawdownMode: 'PerQcDelivery',
          drawdownModeLabel: 'Mở sau khi QC cân kiểm & thả cua vào hộp',
          evidenceRequirements: [
            'Phiếu cân kiểm cua của QC',
            'Ảnh thả cua vào hộp chụp trong app',
          ],
          protectionNote: '0 đ chi trước khi có cua thật; phần chênh dư giữ lại trong tài khoản Lô.',
          unusedFundsRule: 'Hoàn lại khi quyết toán.',
        },
        {
          code: 'OPS_M1',
          title: `Vận hành đầu vụ (${opsM1Pct}% thức ăn + điện nước)`,
          costBehavior: 'Mixed',
          targetAmount: opsM1Target,
          minViableAmount: opsM1Min,
          beneficiaryLabel: 'Hộ nuôi (tài khoản chính chủ)',
          drawdownMode: 'MilestoneSplit',
          drawdownModeLabel: 'Ngay sau khi hoàn tất thả cua vào hộp',
          evidenceRequirements: [
            'Đã nghiệm thu thả cua vào hộp RAS',
            'Đủ ảnh thả hộp hợp lệ',
          ],
          protectionNote: `Cấp ${opsM1Pct}% ngân sách vận hành để hộ nuôi mua mồi và đóng điện.`,
          unusedFundsRule: 'Theo chi phí chuẩn đã khoá.',
        },
        {
          code: 'OPS_M2',
          title: `Vận hành giữa vụ (${opsM2Pct}% còn lại)`,
          costBehavior: 'Mixed',
          targetAmount: opsM2Target,
          minViableAmount: opsM2Min,
          beneficiaryLabel: 'Hộ nuôi (tài khoản chính chủ)',
          drawdownMode: 'MilestoneSplit',
          drawdownModeLabel: 'Từ 50% số ngày nuôi sau khi QC thăm trại',
          evidenceRequirements: [
            'Đạt tối thiểu 50% số ngày nuôi',
            'Đủ nhật ký chăm sóc & ảnh hộp 7 ngày gần nhất',
            'Biên bản thăm trại của QC',
          ],
          protectionNote: 'Chỉ mở khi đàn cua còn sống thực tế và QC xác nhận tại trại.',
          unusedFundsRule: 'Theo chi phí chuẩn đã khoá.',
        },
      ],
      sourcingPlans: [],
      warnings: [],
      offtakeDepositRule:
        'Tiền cọc đặt trước B2B được giữ riêng theo từng đơn, không cộng vào vốn huy động và không dùng để chi phí nuôi.',
      operatorSkinInGameNote:
        'Người nuôi góp trại RAS và công chăm sóc cả vụ, chỉ nhận thù lao từ tiền lời thực tế theo tỷ lệ sống.',
      feedPlan: ext.capitalPlanSummary?.feedPlan ?? null,
    }
  }, [directTotal, ext.capitalPlanSummary?.feedPlan, ext.minPlannedQuantity, feedAmount, payoutMode, plannedQty, policy, seedAmount, utilitiesAmount])

  const save = useMutation({
    mutationFn: async () => {
      const baseItems = planItems
        .filter((i) => i.category !== 'Contingency')
        .map((i) => ({
          category: i.category,
          description: i.description,
          quantity: i.quantity,
          unit: i.unit,
          unitPrice: i.unitPrice,
          basis: i.basis,
          costBearer: i.costBearer ?? 'Batch',
        }))
      const body = {
        items: baseItems,
        milestones: null,
        seedPayoutMode: payoutMode,
        sourcingPlans: null,
      } as CostPlanRequest & Record<string, unknown>
      return (
        await http.put<BatchResponse>(
          `/api/batches/${encodeURIComponent(batch.batchCode)}/cost-plan`,
          body,
        )
      ).data
    },
    onSuccess: (updated) => {
      queryClient.setQueryData(
        [`/api/operators/me/batches/${encodeURIComponent(batch.batchCode)}`, undefined],
        updated,
      )
      void queryClient.invalidateQueries()
      toast('Đã lưu kế hoạch sử dụng vốn và giải ngân.')
      onSaved(updated)
    },
  })

  const minPct =
    Math.round((liveSummary.minViableScenario.totalCapital * 1000) / Math.max(1, liveSummary.targetScenario.totalCapital)) / 10

  return (
    <div className="bf-layout">
      <div className="bf-main">
        <OpPanel title="Lịch giải ngân theo tiến độ">
          <BatchCapitalPlanSummary summary={liveSummary} audience="operator" />
        </OpPanel>
      </div>

      <aside className="bf-rail">
        <div className="bf-capital-rail" aria-label="Tóm tắt vốn">
          <div>
            <span>Vốn tối thiểu ({minPct.toLocaleString('vi-VN')}%)</span>
            <strong>{formatVnd(liveSummary.minViableScenario.totalCapital)}</strong>
          </div>
          <div>
            <span>Vốn tối đa (100%)</span>
            <strong>{formatVnd(liveSummary.targetScenario.totalCapital)}</strong>
          </div>
        </div>
        {save.isError && <OpNote tone="danger">{errorMessage(save.error)}</OpNote>}
        <div className="bf-sticky" role="region" aria-label="Thanh hành động Bước 2">
          <OpBtn type="button" variant="ghost" onClick={onBack}>
            <ArrowLeft size={16} /> Quay lại
          </OpBtn>
          <OpBtn
            type="button"
            disabled={save.isPending}
            onClick={() => save.mutate()}
          >
            {save.isPending ? 'Đang lưu…' : 'Lưu & Xem trước'} <ArrowRight size={16} />
          </OpBtn>
        </div>
      </aside>
    </div>
  )
}
