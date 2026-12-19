import { useMemo, useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { ArrowLeft, ArrowRight, Plus, Trash2 } from '../../shared/ui/icons'
import type { BatchResponse, CostPlanRequest } from '../../shared/api/api.gen'
import { http } from '../../shared/api/http'
import { formatVnPhone, normalizeSupplierName, normalizeVnPhone, validateSupplierName, validateVnPhone } from '../../shared/lib/vnPhone'
import {
  Field,
  Input,
  MoneyInput,
  NumberInput,
  OpBtn,
  OpNote,
  OpPanel,
  RadioCards,
  Select,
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
  SourcingPlanItem,
} from '../../shared/batch/capitalPlanTypes'
import {
  defaultInputWeightBracketId,
  inputWeightBracketById,
  inputWeightBracketsForCrabType,
} from './rasBatchModel'

interface BatchCapitalExtended extends BatchResponse {
  minPlannedQuantity?: number | null
  contingencyBudgetVnd?: number
  seedPayoutMode?: SeedPayoutMode | null
  capitalPlanSummary?: CapitalPlanSummaryResponse | null
}

interface SourcingRowDraft {
  id: string
  supplierPartyId: number | null
  supplierName: string
  supplierPhone: string
  inputWeightBracketId: string
  plannedQuantity: number | null
  unitPricePerKg: number | null
  expectedOffsetDays: number | null
  note: string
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
  contingencyMaxPct: 10,
  opsM1SharePct: 50,
  allowDirectSupplierPayout: true,
  allowCreditReimbursePayout: true,
  maxSourcingLots: 4,
  effectiveFrom: '2026-01-01T00:00:00+07:00',
}

function initialRows(b: BatchCapitalExtended): SourcingRowDraft[] {
  const existing = b.capitalPlanSummary?.sourcingPlans ?? []
  if (existing.length > 0) {
    return existing.map((sp) => ({
      id: `wave-${sp.sequenceNo}`,
      supplierPartyId: sp.supplierPartyId,
      supplierName: sp.supplierName,
      supplierPhone: sp.supplierPhone ? formatVnPhone(sp.supplierPhone) : '',
      inputWeightBracketId: sp.inputWeightBracketId,
      plannedQuantity: sp.plannedQuantity,
      unitPricePerKg: sp.unitPricePerKg,
      expectedOffsetDays: sp.expectedOffsetDays,
      note: sp.note ?? '',
    }))
  }
  const seed = b.costPlan?.items.find((i) => i.category === 'Seed')
  const bracketId = b.supplierTerms?.inputWeightBracketId ?? defaultInputWeightBracketId(b.crabType)
  return [
    {
      id: 'wave-1',
      supplierPartyId: b.plannedSupplier?.partyId ?? null,
      supplierName: b.plannedSupplier?.legalName ?? '',
      supplierPhone: b.plannedSupplier?.phone ? formatVnPhone(b.plannedSupplier.phone) : '',
      inputWeightBracketId: bracketId,
      plannedQuantity: b.plannedQuantity,
      unitPricePerKg: seed?.unitPrice ?? null,
      expectedOffsetDays: 0,
      note: '',
    },
  ]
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
  const brackets = inputWeightBracketsForCrabType(batch.crabType)

  const [payoutMode, setPayoutMode] = useState<SeedPayoutMode>(
    (ext.seedPayoutMode as SeedPayoutMode) ?? (policy.allowDirectSupplierPayout ? 'DirectToSupplier' : 'CreditReimburseOperator'),
  )
  const [contingencyAmount, setContingencyAmount] = useState<number>(ext.contingencyBudgetVnd ?? 0)
  const [rows, setRows] = useState<SourcingRowDraft[]>(() => initialRows(ext))
  const [attempted, setAttempted] = useState(false)

  const planItems = batch.costPlan?.items ?? []
  const seedItem = planItems.find((i) => i.category === 'Seed')
  const feedAmount = planItems.filter((i) => i.category === 'Feed').reduce((s, i) => s + i.amount, 0)
  const utilitiesAmount = planItems.filter((i) => i.category === 'Utilities').reduce((s, i) => s + i.amount, 0)
  const seedAmount = seedItem?.amount ?? 0
  const directTotal = seedAmount + feedAmount + utilitiesAmount
  const maxContingency = Math.floor((directTotal * policy.contingencyMaxPct) / 100)

  const totalWaveQty = rows.reduce((s, r) => s + (r.plannedQuantity ?? 0), 0)
  const qtyMismatch = totalWaveQty !== batch.plannedQuantity
  const contingencyError =
    contingencyAmount > maxContingency
      ? `Vượt trần ${policy.contingencyMaxPct}% chi phí trực tiếp (${formatVnd(maxContingency)}).`
      : contingencyAmount > 0 && contingencyAmount < 1_000
        ? 'Nhập 0 đ (không dùng) hoặc từ 1.000 đ trở lên.'
        : undefined

  const rowErrors = rows.map((r) => ({
    name: validateSupplierName(r.supplierName),
    phone: validateVnPhone(r.supplierPhone),
    qty: !r.plannedQuantity || r.plannedQuantity < 1 ? 'Nhập số con ≥ 1.' : undefined,
    price: !r.unitPricePerKg || r.unitPricePerKg < 50_000 ? 'Nhập giá hợp lệ (≥ 50.000 đ/kg).' : undefined,
  }))
  const hasRowError = rowErrors.some((e) => e.name || e.phone || e.qty || e.price)
  const invalid = qtyMismatch || !!contingencyError || hasRowError || rows.length === 0

  const liveSummary = useMemo<CapitalPlanSummaryResponse>(() => {
    const plannedQty = Math.max(1, batch.plannedQuantity)
    const minCrabs = ext.minPlannedQuantity
      ? Math.min(plannedQty, Math.max(1, ext.minPlannedQuantity))
      : Math.ceil((plannedQty * policy.minViableRatioDefaultPct) / 100)
    const rawTotal = directTotal + contingencyAmount
    const costPerCrab = Math.ceil(rawTotal / plannedQty)
    const targetCapital = costPerCrab * plannedQty
    const minViableCapital = costPerCrab * minCrabs
    const ratio = minCrabs / plannedQty
    const scale = (v: number) => Math.round(v * ratio)
    const minSeed = scale(seedAmount)
    const minFeed = scale(feedAmount)
    const minUtil = scale(utilitiesAmount)
    const minCont = Math.max(0, minViableCapital - minSeed - minFeed - minUtil)
    const opsM1Pct = policy.opsM1SharePct
    const opsM2Pct = 100 - opsM1Pct
    const opsTarget = feedAmount + utilitiesAmount
    const opsM1Target = Math.floor((opsTarget * opsM1Pct) / 100)
    const opsM2Target = Math.max(0, opsTarget - opsM1Target)
    const opsMin = minFeed + minUtil
    const opsM1Min = Math.floor((opsMin * opsM1Pct) / 100)
    const opsM2Min = Math.max(0, opsMin - opsM1Min)
    const isDirect = payoutMode === 'DirectToSupplier'

    const sourcingPlans: SourcingPlanItem[] = rows.map((r, idx) => {
      const br = inputWeightBracketById(r.inputWeightBracketId, batch.crabType)
      const q = r.plannedQuantity ?? 0
      const weightKg = Math.round(q * br.midpointG) / 1000
      const px = r.unitPricePerKg ?? 0
      return {
        sequenceNo: idx + 1,
        supplierPartyId: r.supplierPartyId,
        supplierName: r.supplierName || `Đợt ${idx + 1}`,
        supplierPhone: r.supplierPhone,
        inputWeightBracketId: br.id,
        plannedQuantity: q,
        plannedWeightKg: weightKg,
        unitPricePerKg: px,
        plannedAmountVnd: Math.round(weightKg * px),
        expectedOffsetDays: r.expectedOffsetDays ?? 0,
        payoutMode,
        note: r.note || null,
      }
    })

    const warnings = []
    if (!isDirect && rows.length <= 1 && seedAmount >= 20_000_000) {
      warnings.push({
        code: 'single_wave_liquidity',
        level: 'Warning',
        message: `Bạn đang chọn tự ứng / mua chịu 1 đợt duy nhất cho ${formatVnd(seedAmount)} tiền cua trước khi QC nghiệm thu hoàn ứng. Nếu muốn giảm áp lực vốn túi, hãy chọn "Trả thẳng Nhà cung cấp" hoặc chia thành 2–3 đợt gom cua xoay vòng.`,
      })
    }
    if (contingencyAmount > 0) {
      warnings.push({
        code: 'contingency_ring_fenced',
        level: 'Info',
        message: `Quỹ dự phòng ${formatVnd(contingencyAmount)} được khoá riêng trong tài khoản Lô; 100% phần chưa dùng sẽ hoàn trả Nhà đầu tư khi quyết toán.`,
      })
    }
    if (minCrabs < plannedQty) {
      warnings.push({
        code: 'min_scale_fixed_cost',
        level: 'Info',
        message: `Ở quy mô tối thiểu ${minCrabs.toLocaleString('vi-VN')}/${plannedQty.toLocaleString('vi-VN')} con, hệ thống RAS vẫn chạy 24/7. Hộ nuôi cần chủ động đảm bảo điện nước nền khi Lô mở dưới 100% vốn.`,
      })
    }

    return {
      policyId: policy.policyId,
      minPlannedQuantity: minCrabs,
      plannedQuantity: plannedQty,
      seedPayoutMode: payoutMode,
      opsM1SharePct: opsM1Pct,
      contingencyAmountVnd: contingencyAmount,
      targetScenario: {
        crabs: plannedQty,
        totalCapital: targetCapital,
        seedAmount,
        feedAmount,
        utilitiesAmount,
        contingencyAmount,
        costPerCrab,
      },
      minViableScenario: {
        crabs: minCrabs,
        totalCapital: minViableCapital,
        seedAmount: minSeed,
        feedAmount: minFeed,
        utilitiesAmount: minUtil,
        contingencyAmount: minCont,
        costPerCrab,
      },
      disbursementRules: [
        {
          code: 'SEED',
          title: 'Tiền mua cua đầu vào',
          costBehavior: 'Variable',
          targetAmount: seedAmount,
          minViableAmount: minSeed,
          beneficiaryLabel: isDirect
            ? 'Nhà cung cấp cua (trả thẳng từ tài khoản Lô)'
            : 'Hộ nuôi (hoàn ứng theo từng đợt QC)',
          drawdownMode: 'PerQcDelivery',
          drawdownModeLabel: 'Linh hoạt 1–N đợt theo thực tế nhập cua (không đóng cứng số lần chuyển)',
          evidenceRequirements: [
            'Phiếu nhận hàng QC cân kiểm 100% con',
            'Ảnh thả cua vào hộp chụp trong ứng dụng',
            'Phiếu cân / xác nhận đơn giá khớp ngân sách đã duyệt',
          ],
          protectionNote: '0% chi trước khi có cua thật; chỉ giải ngân min(ngân sách duyệt, kg thực nhận × đơn giá).',
          unusedFundsRule: 'Phần chênh dư giữ tại tài khoản Lô và hoàn về khi quyết toán.',
        },
        {
          code: 'OPS_M1',
          title: `Vận hành đầu vụ (${opsM1Pct}% Thức ăn + Điện nước RAS)`,
          costBehavior: 'Mixed',
          targetAmount: opsM1Target,
          minViableAmount: opsM1Min,
          beneficiaryLabel: 'Hộ nuôi (tài khoản chính chủ Bên A)',
          drawdownMode: 'MilestoneSplit',
          drawdownModeLabel: 'Mở ngay sau khi hoàn tất thả cua vào hộp',
          evidenceRequirements: [
            'Hoàn tất nghiệm thu & thả cua đợt đầu vào hộp RAS',
            'Đủ ảnh thả hộp hợp lệ',
          ],
          protectionNote: `Cấp ngay ${opsM1Pct}% ngân sách vận hành sau khi có cua thật trong hộp để hộ nuôi đủ tiền mua mồi & đóng điện.`,
          unusedFundsRule: 'Theo chi phí chuẩn đã khoá.',
        },
        {
          code: 'OPS_M2',
          title: `Vận hành giữa vụ (${opsM2Pct}% Thức ăn + Điện nước RAS còn lại)`,
          costBehavior: 'Mixed',
          targetAmount: opsM2Target,
          minViableAmount: opsM2Min,
          beneficiaryLabel: 'Hộ nuôi (tài khoản chính chủ Bên A)',
          drawdownMode: 'MilestoneSplit',
          drawdownModeLabel: 'Mở từ giữa vụ sau kiểm tra thực địa',
          evidenceRequirements: [
            'Đạt tối thiểu 50% số ngày nuôi',
            'Đủ nhật ký chăm sóc hằng ngày & ảnh hộp 7 ngày gần nhất',
            'Biên bản thăm trại của QC ngẫu nhiên',
          ],
          protectionNote: 'Chỉ mở khi đàn cua còn sống thực tế và QC xác nhận tại trại.',
          unusedFundsRule: 'Theo chi phí chuẩn đã khoá.',
        },
        ...(contingencyAmount > 0
          ? [
              {
                code: 'CONTINGENCY',
                title: 'Quỹ dự phòng sự cố (khoá tại tài khoản Lô)',
                costBehavior: 'Conditional',
                targetAmount: contingencyAmount,
                minViableAmount: minCont,
                beneficiaryLabel: 'Khoá tại tài khoản Lô — chi theo thực tế duyệt',
                drawdownMode: 'AdminContingencyApproval',
                drawdownModeLabel: 'Chỉ phát sinh khi có sự cố & Admin duyệt riêng',
                evidenceRequirements: [
                  'Báo cáo sự cố thực tế (mất điện / máy phát, xử lý nước khẩn, bán chậm bất khả kháng)',
                  'Ảnh hiện trường & chứng từ chi thực tế',
                  'Phê duyệt riêng của Admin',
                ],
                protectionNote: 'Không tự giải ngân ở Mốc 1/2; cấm chi cho Bên liên quan.',
                unusedFundsRule: '100% số dư chưa dùng hoàn trả về Nhà đầu tư khi quyết toán.',
              },
            ]
          : []),
      ],
      sourcingPlans,
      warnings,
      offtakeDepositRule:
        'Tiền cọc đơn bao tiêu / đặt trước B2B được giữ riêng tại tài khoản Lô theo từng đơn, tuyệt đối không cộng vào vốn huy động và không dùng để giải ngân chi phí nuôi.',
      operatorSkinInGameNote:
        'Người nuôi đóng góp hạ tầng trại RAS và công chăm sóc cả vụ (không tính lương công nuôi hay phí thuê trại vào vốn góp NĐT), chỉ nhận thù lao từ tiền lời thực tế theo bậc tỷ lệ sống.',
      feedPlan: ext.capitalPlanSummary?.feedPlan ?? null,
    }
  }, [batch.crabType, batch.plannedQuantity, contingencyAmount, directTotal, ext.capitalPlanSummary, ext.minPlannedQuantity, feedAmount, payoutMode, policy, rows, seedAmount, utilitiesAmount])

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
        contingencyAmountVnd: contingencyAmount,
        seedPayoutMode: payoutMode,
        sourcingPlans: rows.map((r) => ({
          supplierPartyId: r.supplierPartyId,
          supplierName: normalizeSupplierName(r.supplierName),
          supplierPhone: normalizeVnPhone(r.supplierPhone),
          inputWeightBracketId: r.inputWeightBracketId,
          plannedQuantity: r.plannedQuantity ?? 0,
          unitPricePerKg: r.unitPricePerKg ?? 0,
          expectedOffsetDays: r.expectedOffsetDays ?? 0,
          payoutMode,
          note: r.note.trim() || null,
        })),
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

  const updateRow = (id: string, patch: Partial<SourcingRowDraft>) =>
    setRows((old) => old.map((r) => (r.id === id ? { ...r, ...patch } : r)))

  const addWave = () => {
    if (rows.length >= policy.maxSourcingLots) return
    const remain = Math.max(0, batch.plannedQuantity - totalWaveQty)
    const first = rows[0]
    setRows((old) => [
      ...old,
      {
        id: `wave-${Date.now()}`,
        supplierPartyId: null,
        supplierName: '',
        supplierPhone: '',
        inputWeightBracketId: first?.inputWeightBracketId ?? defaultInputWeightBracketId(batch.crabType),
        plannedQuantity: remain > 0 ? remain : null,
        unitPricePerKg: first?.unitPricePerKg ?? null,
        expectedOffsetDays: Math.min(30, old.length * 2),
        note: '',
      },
    ])
  }

  const removeWave = (id: string) => {
    if (rows.length <= 1) return
    setRows((old) => old.filter((r) => r.id !== id))
  }

  const payoutOptions = [
    ...(policy.allowDirectSupplierPayout
      ? [
          {
            value: 'DirectToSupplier' as SeedPayoutMode,
            label: 'Trả thẳng Nhà cung cấp sau QC (Khuyên dùng)',
            hint: 'Hộ nuôi cần 0đ vốn ứng trước mua cua; tài khoản Lô trả thẳng cho NCC đã xác minh ngay sau mỗi đợt QC kiểm nhận & thả hộp.',
          },
        ]
      : []),
    ...(policy.allowCreditReimbursePayout
      ? [
          {
            value: 'CreditReimburseOperator' as SeedPayoutMode,
            label: 'Hoàn ứng / Mua chịu xoay vòng theo đợt QC',
            hint: 'Phù hợp vựa địa phương chưa xác minh tài khoản; nên chia 2–4 đợt gom cua để không phải ứng 100% cùng một lúc.',
          },
        ]
      : []),
  ]

  const pctPresets = [0, 5, Math.min(10, Math.floor(policy.contingencyMaxPct))].filter(
    (v, i, arr) => v <= policy.contingencyMaxPct && arr.indexOf(v) === i,
  )

  return (
    <div className="bf-layout">
      <div className="bf-main">
        <OpPanel
          title="1. Cơ chế chi tiền mua cua đầu vào"
          lead="Cân bằng hai mục tiêu: không giải ngân tiền mặt trước khi có cua thật (chặn rủi ro ôm tiền), đồng thời đảm bảo đủ vốn để mua cua đúng đợt."
        >
          <RadioCards
            name="seed-payout-mode"
            value={payoutMode}
            onChange={setPayoutMode}
            options={payoutOptions}
          />
        </OpPanel>

        <OpPanel
          title="2. Kế hoạch thu mua cua đầu vào"
          lead={`Tổng số con ở các đợt phải bằng đúng sản lượng mục tiêu (${batch.plannedQuantity.toLocaleString('vi-VN')} con).`}
          action={
            rows.length < policy.maxSourcingLots ? (
              <OpBtn type="button" sm variant="ghost" onClick={addWave}>
                <Plus size={15} /> Thêm đợt / nguồn cung
              </OpBtn>
            ) : undefined
          }
        >
          {qtyMismatch && (
            <OpNote tone="warn">
              Tổng số cua đã chia là <b>{totalWaveQty.toLocaleString('vi-VN')}</b> /{' '}
              <b>{batch.plannedQuantity.toLocaleString('vi-VN')}</b> con (
              {totalWaveQty < batch.plannedQuantity
                ? `còn thiếu ${(batch.plannedQuantity - totalWaveQty).toLocaleString('vi-VN')} con`
                : `đang thừa ${(totalWaveQty - batch.plannedQuantity).toLocaleString('vi-VN')} con`}
              ).
            </OpNote>
          )}
          <div className="op-stack">
            {rows.map((row, idx) => {
              const err = rowErrors[idx]
              return (
                <div
                  key={row.id}
                  style={{
                    padding: 14,
                    borderRadius: 12,
                    border: '1px solid var(--line)',
                    background: 'var(--input)',
                    display: 'grid',
                    gap: 12,
                  }}
                >
                  <div className="op-between">
                    <b>Đợt thu mua {idx + 1}</b>
                    {rows.length > 1 && (
                      <OpBtn type="button" sm variant="ghost" onClick={() => removeWave(row.id)}>
                        <Trash2 size={14} /> Xoá đợt
                      </OpBtn>
                    )}
                  </div>
                  <div className="bf-pair">
                    <Field label="Tên vựa / nhà cung cấp" required error={attempted ? err.name : undefined}>
                      <Input
                        value={row.supplierName}
                        maxLength={200}
                        placeholder="VD: Vựa cua Rạch Gốc"
                        onChange={(e) =>
                          updateRow(row.id, { supplierName: e.target.value, supplierPartyId: null })
                        }
                      />
                    </Field>
                    <Field label="Số điện thoại liên hệ" required error={attempted ? err.phone : undefined}>
                      <Input
                        type="tel"
                        inputMode="tel"
                        value={row.supplierPhone}
                        maxLength={15}
                        placeholder="0912 345 678"
                        onBlur={() => updateRow(row.id, { supplierPhone: formatVnPhone(row.supplierPhone) })}
                        onChange={(e) =>
                          updateRow(row.id, { supplierPhone: e.target.value, supplierPartyId: null })
                        }
                      />
                    </Field>
                  </div>
                  <div className="bf-pair">
                    <Field label="Số cua dự kiến" required error={attempted ? err.qty : undefined}>
                      <NumberInput
                        unit="con"
                        min={1}
                        value={row.plannedQuantity}
                        onChange={(v) => updateRow(row.id, { plannedQuantity: v })}
                      />
                    </Field>
                    <Field label="Cỡ cua đầu vào" required>
                      <Select
                        value={row.inputWeightBracketId}
                        onChange={(e) => updateRow(row.id, { inputWeightBracketId: e.target.value })}
                      >
                        {brackets.map((br) => (
                          <option key={br.id} value={br.id}>
                            {br.label}
                          </option>
                        ))}
                      </Select>
                    </Field>
                  </div>
                  <div className="bf-pair">
                    <Field label="Giá dự kiến" required error={attempted ? err.price : undefined}>
                      <NumberInput
                        unit="đ/kg"
                        min={1}
                        value={row.unitPricePerKg}
                        onChange={(v) => updateRow(row.id, { unitPricePerKg: v })}
                      />
                    </Field>
                    <Field label="Dự kiến nhập sau khi mở Lô (ngày)">
                      <NumberInput
                        unit="ngày"
                        min={0}
                        max={30}
                        value={row.expectedOffsetDays}
                        onChange={(v) => updateRow(row.id, { expectedOffsetDays: v ?? 0 })}
                      />
                    </Field>
                  </div>
                </div>
              )
            })}
          </div>
        </OpPanel>

        <OpPanel
          title="3. Quỹ dự phòng sự cố (tuỳ chọn, khoá Escrow)"
          lead={`Tối đa ${policy.contingencyMaxPct}% tổng chi phí trực tiếp (${formatVnd(maxContingency)}). Chỉ mở khi có sự cố & Admin duyệt riêng; 100% số dư không dùng hoàn trả Nhà đầu tư.`}
        >
          <div style={{ display: 'flex', flexWrap: 'wrap', gap: 8 }}>
            {pctPresets.map((pct) => {
              const targetAmt = Math.floor((directTotal * pct) / 100)
              const active = contingencyAmount === targetAmt
              return (
                <OpBtn
                  key={pct}
                  type="button"
                  sm
                  variant={active ? 'primary' : 'ghost'}
                  onClick={() => setContingencyAmount(targetAmt)}
                >
                  {pct === 0 ? 'Không dùng (0%)' : `${pct}% (${formatVnd(targetAmt)})`}
                </OpBtn>
              )
            })}
          </div>
          <div style={{ maxWidth: 360 }}>
            <Field label="Số tiền dự phòng sự cố" error={contingencyError}>
              <MoneyInput
                value={contingencyAmount || null}
                onChange={(v) => setContingencyAmount(v ?? 0)}
                placeholder="0 (để trống nếu không cần)"
              />
            </Field>
          </div>
        </OpPanel>

        <OpPanel title="4. Bản kế hoạch giải ngân tự sinh">
          <BatchCapitalPlanSummary summary={liveSummary} audience="operator" />
        </OpPanel>
      </div>

      <aside className="bf-rail">
        <div className="bf-capital-rail" aria-label="Tóm tắt vốn sau khi thêm dự phòng">
          <div>
            <span>Vốn tối thiểu</span>
            <strong>{formatVnd(liveSummary.minViableScenario.totalCapital)}</strong>
          </div>
          <div>
            <span>Vốn mục tiêu (100%)</span>
            <strong>{formatVnd(liveSummary.targetScenario.totalCapital)}</strong>
          </div>
          <div>
            <span>Số đợt thu mua</span>
            <strong>{rows.length} đợt</strong>
          </div>
          <div>
            <span>Dự phòng khoá</span>
            <strong>{formatVnd(contingencyAmount)}</strong>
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
            onClick={() => {
              if (invalid) {
                setAttempted(true)
                toast('Vui lòng kiểm tra lại số lượng các đợt thu mua hoặc số tiền dự phòng.', 'danger')
                return
              }
              save.mutate()
            }}
          >
            {save.isPending ? 'Đang lưu…' : 'Lưu & Xem trước'} <ArrowRight size={16} />
          </OpBtn>
        </div>
      </aside>
    </div>
  )
}
