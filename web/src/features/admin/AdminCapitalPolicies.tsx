import { useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { http } from '../../shared/api/http'
import {
  ErrorNote,
  FormErrors,
  Checkbox,
  DecimalInput,
  Field,
  NumberInput,
  OpBtn,
  OpFacts,
  OpHeading,
  OpMore,
  OpPanel,
  OpTable,
  OpTabs,
  QueryView,
  formatDateTime,
  label,
  toast,
  useGet,
} from '../../shared/ui/console'
import type { CapitalPolicyResponse } from '../../shared/batch/capitalPlanTypes'

interface PoliciesPayload {
  effective: CapitalPolicyResponse[]
  history: CapitalPolicyResponse[]
}

const CRAB_TABS = [
  { key: 'FatteningMudCrab', label: 'Cua thịt' },
  { key: 'RoeCrab', label: 'Cua gạch' },
  { key: 'YoungFemaleCrab', label: 'Cua cốm' },
] as const

type CrabKey = (typeof CRAB_TABS)[number]['key']

export default function AdminCapitalPolicies() {
  const [crabType, setCrabType] = useState<CrabKey>('FatteningMudCrab')
  const queryClient = useQueryClient()
  const query = useGet<PoliciesPayload>('/api/admin/capital-policies', { crabType })

  return (
    <>
      <OpHeading
        eyebrow="Hệ thống"
        title="Chính sách vốn & giải ngân theo loại cua"
        description="Quy mô tối thiểu, tỷ lệ vận hành đầu vụ và cách chi mua cua. Chỉ áp dụng cho Lô mở gọi vốn sau ngày hiệu lực."
      />
      <OpTabs
        value={crabType}
        onChange={setCrabType}
        label="Chọn loại cua"
        items={CRAB_TABS}
      />
      <QueryView query={query}>
        {(data) => {
          const active = data.effective.find((p) => p.crabType === crabType)
          return (
            <PolicyEditor
              key={`${crabType}-${active?.policyId ?? 0}`}
              crabType={crabType}
              active={active ?? null}
              history={data.history}
              onPublished={() => void queryClient.invalidateQueries({ queryKey: ['/api/admin/capital-policies'] })}
            />
          )
        }}
      </QueryView>
    </>
  )
}

function PolicyEditor({
  crabType,
  active,
  history,
  onPublished,
}: {
  crabType: CrabKey
  active: CapitalPolicyResponse | null
  history: CapitalPolicyResponse[]
  onPublished: () => void
}) {
  const [minRatio, setMinRatio] = useState<number | null>(active?.minViableRatioMinPct ?? 70)
  const [defaultRatio, setDefaultRatio] = useState<number | null>(active?.minViableRatioDefaultPct ?? 80)
  const [maxRatio, setMaxRatio] = useState<number | null>(active?.minViableRatioMaxPct ?? 95)
  const [opsM1, setOpsM1] = useState<number | null>(active?.opsM1SharePct ?? 50)
  const [maxLots, setMaxLots] = useState<number | null>(active?.maxSourcingLots ?? 4)
  const [allowDirect, setAllowDirect] = useState<boolean>(active?.allowDirectSupplierPayout ?? true)
  const [allowCredit, setAllowCredit] = useState<boolean>(active?.allowCreditReimbursePayout ?? true)
  const [feedDefault, setFeedDefault] = useState<number | null>(active?.feedPctDefaultPerDay ?? 5)
  const [feedCap, setFeedCap] = useState<number | null>(active?.feedPctHardCapPerDay ?? 10)
  const [feedRefPrice, setFeedRefPrice] = useState<number | null>(active?.feedUnitPriceRefVnd ?? 35_000)
  const [feedMaxPrice, setFeedMaxPrice] = useState<number | null>(active?.feedUnitPriceHardMaxVnd ?? 120_000)
  const [utilDefault, setUtilDefault] = useState<number | null>(active?.utilitiesRateDefaultVnd ?? 1_000)
  const [utilMax, setUtilMax] = useState<number | null>(active?.utilitiesRateHardMaxVnd ?? 5_000)

  const publish = useMutation({
    mutationFn: async () =>
      (
        await http.post<CapitalPolicyResponse>('/api/admin/capital-policies', {
          crabType,
          minViableRatioMinPct: minRatio ?? 70,
          minViableRatioDefaultPct: defaultRatio ?? 80,
          minViableRatioMaxPct: maxRatio ?? 95,
          opsM1SharePct: opsM1 ?? 50,
          allowDirectSupplierPayout: allowDirect,
          allowCreditReimbursePayout: allowCredit,
          maxSourcingLots: maxLots ?? 4,
          feedPctDefaultPerDay: feedDefault ?? 5,
          feedPctHardCapPerDay: feedCap ?? 10,
          feedUnitPriceRefVnd: feedRefPrice ?? 35_000,
          feedUnitPriceHardMaxVnd: feedMaxPrice ?? 120_000,
          utilitiesRateDefaultVnd: utilDefault ?? 1_000,
          utilitiesRateHardMaxVnd: utilMax ?? 5_000,
        })
      ).data,
    onSuccess: () => {
      toast('Đã ban hành phiên bản chính sách mới.')
      onPublished()
    },
  })

  return (
    <div className="op-stack">
      {active && (
        <OpFacts
          items={[
            { label: 'Biên quy mô tối thiểu', value: `${active.minViableRatioMinPct}% – ${active.minViableRatioMaxPct}%` },
            { label: 'Giải ngân vận hành Mốc 1', value: `${active.opsM1SharePct}%` },
            { label: 'Số đợt thu mua tối đa', value: `${active.maxSourcingLots} đợt` },
          ]}
        />
      )}

      <OpPanel title={`Ban hành chính sách mới · ${label('crabType', crabType)}`}><FormErrors error={publish.error}>
        <div className="op-form__row">
          <Field name="minViableRatioMinPct" label="Tỷ lệ mở lô tối thiểu (Min %)">
            <DecimalInput unit="%" value={minRatio} onChange={setMinRatio} />
          </Field>
          <Field name="minViableRatioDefaultPct" label="Mặc định (%)">
            <DecimalInput unit="%" value={defaultRatio} onChange={setDefaultRatio} />
          </Field>
          <Field name="minViableRatioMaxPct" label="Tối đa (Max %)">
            <DecimalInput unit="%" value={maxRatio} onChange={setMaxRatio} />
          </Field>
        </div>

        <div className="op-form__row">
          <Field name="opsM1SharePct" label="Tỷ lệ vận hành giải ngân Mốc 1 (%)">
            <DecimalInput unit="%" value={opsM1} onChange={setOpsM1} />
          </Field>
          <Field name="maxSourcingLots" label="Số đợt / nguồn thu mua tối đa">
            <NumberInput unit="đợt" min={1} max={10} value={maxLots} onChange={setMaxLots} />
          </Field>
        </div>

        <div className="op-stack" style={{ gap: 8 }}>
          <Checkbox checked={allowDirect} onChange={setAllowDirect}>
            Trả tiền cua thẳng cho nhà cung cấp sau khi QC nhận xong cua
          </Checkbox>
          <Checkbox checked={allowCredit} onChange={setAllowCredit}>
            Cho phép cách cũ: mua chịu, tiền về hộ nuôi rồi hộ nuôi trả nhà cung cấp
          </Checkbox>
        </div>

        <OpMore label="Định mức thức ăn & điện nước RAS tham chiếu">
          <div className="op-form__row">
            <Field name="feedPctDefaultPerDay" label="Thức ăn mặc định (%/BW/ngày)">
              <DecimalInput unit="%" value={feedDefault} onChange={setFeedDefault} />
            </Field>
            <Field name="feedPctHardCapPerDay" label="Trần sinh học (%/BW/ngày)">
              <DecimalInput unit="%" value={feedCap} onChange={setFeedCap} />
            </Field>
          </div>
          <div className="op-form__row">
            <Field name="feedUnitPriceRefVnd" label="Giá thức ăn tham chiếu (đ/kg)">
              <NumberInput unit="đ/kg" value={feedRefPrice} onChange={setFeedRefPrice} />
            </Field>
            <Field name="feedUnitPriceHardMaxVnd" label="Trần giá thức ăn (đ/kg)">
              <NumberInput unit="đ/kg" value={feedMaxPrice} onChange={setFeedMaxPrice} />
            </Field>
          </div>
          <div className="op-form__row">
            <Field name="utilitiesRateDefaultVnd" label="Điện nước mặc định (đ/hộp/ngày)">
              <NumberInput unit="đ" value={utilDefault} onChange={setUtilDefault} />
            </Field>
            <Field name="utilitiesRateHardMaxVnd" label="Trần điện nước (đ/hộp/ngày)">
              <NumberInput unit="đ" value={utilMax} onChange={setUtilMax} />
            </Field>
          </div>
        </OpMore>

        <ErrorNote error={publish.error} />
        <div>
          <OpBtn
            type="button"
            disabled={publish.isPending || (!allowDirect && !allowCredit)}
            onClick={() => publish.mutate()}
          >
            {publish.isPending ? 'Đang lưu…' : 'Ban hành phiên bản mới'}
          </OpBtn>
        </div>
      </FormErrors></OpPanel>

      <OpMore label="Lịch sử phiên bản chính sách" count={history.length}>
        <OpTable
          rows={history}
          rowKey={(r) => r.policyId}
          columns={[
            { key: 'eff', header: 'Hiệu lực từ', cell: (r) => formatDateTime(r.effectiveFrom) },
            { key: 'min', header: 'Mở lô Min–Max', cell: (r) => `${r.minViableRatioMinPct}–${r.minViableRatioMaxPct}%` },
            { key: 'ops', header: 'M1 vận hành', num: true, cell: (r) => `${r.opsM1SharePct}%` },
            { key: 'lots', header: 'Số đợt mua', num: true, cell: (r) => `${r.maxSourcingLots}` },
          ]}
        />
      </OpMore>
    </div>
  )
}
