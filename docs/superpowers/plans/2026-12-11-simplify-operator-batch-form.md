# Simplify Operator Mode P RAS Batch Form Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Simplify `/operator/batches/new` and `/operator/batches/:code/edit` into a clean 2-step wizard (`1. Thiết lập Lô` → `2. Hợp đồng & Gửi duyệt`) with no CrabType selector, 4 input weight brackets instead of exact `g/con`, auto-calculated Feed and Utilities (with inline `Sửa` override), a stripped 2-column wholesale price table, collapsed default terms, no `MinViableBasis` UI (`null` allowed in backend), and zero helper text lines beneath inputs.

**Architecture:** Frontend collapses the 2 data-entry steps of `BatchTermsForm` into a single streamlined Step 1 while keeping Step 2 (`SubmitStep` + `BatchContractPreview`) intact. Pure calculation helpers in `rasBatchModel.ts` own the 4 weight brackets, nearest-bracket recovery for legacy drafts, auto-feed (`5% BW/day × 35.000 đ/kg`), auto-utilities (`1.000 đ/hộp/ngày`), and 2-step URL normalization. Backend `BatchService.ApplyTermsAsync` drops the non-empty check on `MinViableBasis` for Mode P while preserving all existing cost-item, offer, milestone, and remuneration-tier validations and DB schema.

**Tech Stack:** React 19, TypeScript 5.8, Vite, Node native test runner (`node --test`), Playwright, ASP.NET Core (.NET 10/11), xUnit.

**Spec:** `docs/superpowers/specs/2026-12-11-simplify-operator-batch-form-design.md`

## Global Constraints

- Zero database schema changes or migrations.
- Integer VND money arithmetic everywhere (`long` in C#, integer `number` in TS, `formatVnd()` for display); never show expected profit or ROI (BR-219).
- All UI copy in Vietnamese; zero static `hint` lines or empty-state explanatory sentences below form inputs on `/operator/batches/new` and `/edit`.
- Backend still snapshots `RefMinPricePerKg` / `RefMaxPricePerKg` onto `Offer` (BR-041) and validates `Seed` (`unit = "kg"`, `avgWeightG` 80–1200g, `perCrab` 10.000–1.000.000 đ/con).
- Existing `Draft` / `NeedsRevision` batches (including non-`FatteningMudCrab` types, `con`-unit `Seed`, and custom `Feed` / `Utilities`) must remain editable without data loss.
- Do not stage or commit unrelated dirty files in the working tree.

## Review Focus

1. Mode P `POST /api/batches` and `PUT /api/batches/{code}` with `minViableBasis: null` or `""` must succeed and persist `null`, while `minViableCapital: null` must still fail with `batch.min_viable_required` (Task 1).
2. Editing a legacy draft with arbitrary saved `Seed` weight (`unit: 'con'` or `'kg'`, e.g., `160g`, `250g`, `330g`, `420g`) must map to the nearest weight bracket cleanly without losing price-per-kg or corrupting totals (Task 2 & Task 3).
3. Auto-calculated `Feed` on very small batches (e.g., `1 con × 15 ngày × 175g`) must clamp `quantityKg >= 1` so `BatchService.ValidateModePCostItems` never rejects `batch.cost_item_zero` (Task 2).
4. Changing `plannedQuantity`, `holdingDays`, or input weight bracket must immediately recalculate auto `Feed` and `Utilities`, while leaving manually overridden (`Sửa`) values untouched (Task 3).
5. Submitting with an invalid value inside the collapsed `Điều khoản mặc định` panel must automatically expand the panel and focus the invalid input so errors are never hidden (Task 4).

---

### Task 1: Backend — Allow `MinViableBasis` to be optional/null on Mode P

**Files:**
- Modify: `backend/src/CrabShare.Api/Features/Batches/BatchService.cs:303-307,329`
- Test: `backend/tests/CrabShare.Api.Tests/Br15/BatchLifecycleTests.cs`

**Interfaces:**
- Consumes: `BatchRequest.MinViableCapital`, `BatchRequest.MinViableBasis` (`BatchDtos.cs:62-63`)
- Produces: Mode P `POST /api/batches` and `PUT /api/batches/{code}` accept `minViableBasis: null` / whitespace and persist `null`; `minViableCapital: null` still throws `BusinessRuleException("batch.min_viable_required", ...)`.

- [ ] **Step 1: Write failing test in `backend/tests/CrabShare.Api.Tests/Br15/BatchLifecycleTests.cs`**

Add a `[Fact]` test `Mode_p_allows_null_min_viable_basis_while_requiring_min_viable_capital`:
- Posts a Mode P batch with `minViableCapital = 4_000_000L` and `minViableBasis = null` (and also tests whitespace `"   "` on `PUT`), asserting HTTP 201/200 and `minViableBasis` is `JsonValueKind.Null`.
- Posts a Mode P batch with `minViableCapital = null`, asserting `422` with error code `"batch.min_viable_required"`.

- [ ] **Step 2: Run the targeted test to verify RED**

Run: `dotnet test backend/CrabShare.sln --filter "FullyQualifiedName~Mode_p_allows_null_min_viable_basis"`
Expected: FAIL (HTTP 422 `batch.min_viable_required` on the `minViableBasis = null` POST).

- [ ] **Step 3: Update `BatchService.ApplyTermsAsync` in `backend/src/CrabShare.Api/Features/Batches/BatchService.cs`**

At lines 303-307: check only `if (req.MinViableCapital is null)` for `batch.min_viable_required`.  
At line 329: normalize empty/whitespace `MinViableBasis` to `null`: `batch.MinViableBasis = string.IsNullOrWhiteSpace(req.MinViableBasis) ? null : req.MinViableBasis.Trim();`.

- [ ] **Step 4: Run targeted test and BatchLifecycleTests to verify GREEN**

Run: `dotnet test backend/CrabShare.sln --filter "FullyQualifiedName~BatchLifecycleTests"`
Expected: PASS (0 failures).

---

### Task 2: Frontend domain model — weight brackets, auto Feed/Utilities, 2-step navigation

**Files:**
- Modify: `web/src/features/operator/rasBatchModel.ts`
- Test: `web/src/features/operator/rasBatchModel.test.ts`

**Interfaces:**
- Produces in `web/src/features/operator/rasBatchModel.ts`:
  - `export type WizardStep = 'thiet-lap' | 'gui-duyet'`
  - `export type InputWeightBracketId = '150-200' | '200-250' | '250-350' | '350-450'`
  - `export interface InputWeightBracket { id: InputWeightBracketId; label: string; minG: number; maxG: number; midpointG: number }`
  - `export const INPUT_WEIGHT_BRACKETS: readonly InputWeightBracket[]` (`175, 225, 300, 400`)
  - `export const DEFAULT_INPUT_WEIGHT_BRACKET_ID: InputWeightBracketId = '200-250'`
  - `export const DEFAULT_FEED_UNIT_PRICE_VND = 35_000`
  - `export const DEFAULT_UTILITIES_RATE_PER_BOX_DAY = 1_000`
  - `export function inputWeightBracketById(id: string | null | undefined): InputWeightBracket`
  - `export function nearestInputWeightBracket(weightG: number | null | undefined): InputWeightBracket`
  - `export function computeAutoFeed(plannedQuantity: number | null, midpointG: number, holdingDays: number | null): { quantityKg: number; unitPrice: number; amount: number }`
  - `export function computeAutoUtilities(plannedQuantity: number | null, holdingDays: number | null): { ratePerBoxDay: number; amount: number }`
  - `export function computeMinViableFromPct(plannedQuantity: number, costPerCrab: number, minCapitalPct: number): { minViableCrabs: number; minViableCapital: number }`
  - `export function normalizeLegacyBatchStep(buoc: string | null): WizardStep`

- [ ] **Step 1: Write failing tests in `web/src/features/operator/rasBatchModel.test.ts`**

Add tests pinning:
- `INPUT_WEIGHT_BRACKETS` exposes 4 brackets with midpoints `175, 225, 300, 400`.
- `nearestInputWeightBracket` maps `160 → 150-200`, `250 → 200-250`, `330 → 250-350`, `420 → 350-450`, `null/0 → 200-250`.
- `computeAutoFeed(40, 225, 25)` returns `{ quantityKg: 11.3, unitPrice: 35_000, amount: 395_500 }`, and `computeAutoFeed(1, 175, 15)` clamps `quantityKg` to `1` (`amount: 35_000`); invalid/zero qty returns `{ quantityKg: 0, unitPrice: 35_000, amount: 0 }`.
- `computeAutoUtilities(40, 25)` returns `{ ratePerBoxDay: 1_000, amount: 1_000_000 }`; zero qty returns `amount: 0`.
- `normalizeLegacyBatchStep` maps `'lo'`, `'chi-phi'`, `'ke-hoach'`, `'gia'`, `'gia-ban'`, `null`, `'unknown'` → `'thiet-lap'`, and `'gui-duyet'` → `'gui-duyet'`.

- [ ] **Step 2: Run unit test to verify RED**

Run: `node --test web/src/features/operator/rasBatchModel.test.ts`
Expected: FAIL (missing exports / assertion mismatch on `normalizeLegacyBatchStep`).

- [ ] **Step 3: Implement updates in `web/src/features/operator/rasBatchModel.ts`**

Implement the exact signatures above, keeping `caMauSizeMeta`, `standardSizeWeightG`, `rasCycleBounds`, `computeDefaultMilestones`, `computeRemunerationTiersPreview`, `crabTypeShortLabel`, `crabArchetypeMeta` intact for legacy edits and Step 2 size metadata.

- [ ] **Step 4: Run unit test to verify GREEN**

Run: `node --test web/src/features/operator/rasBatchModel.test.ts`
Expected: PASS (all tests green).

---

### Task 3: Simplify `CostPlanEditor.tsx` and `BatchOffersEditor.tsx`

**Files:**
- Modify: `web/src/features/operator/CostPlanEditor.tsx`
- Modify: `web/src/features/operator/BatchOffersEditor.tsx`
- Test: `web/src/features/operator/rasBatchModel.test.ts` (pure cost-plan helper tests or colocated test)

**Interfaces:**
- Consumes: `INPUT_WEIGHT_BRACKETS`, `inputWeightBracketById`, `nearestInputWeightBracket`, `computeAutoFeed`, `computeAutoUtilities`, `computeDefaultMilestones`, `caMauSizeMeta` from `rasBatchModel.ts`.
- Produces in `CostPlanEditor.tsx`:
  - `export interface RasCostPlanDraft { seedBracketId: InputWeightBracketId; seedPricePerKg: number | null; feedManual: boolean; feedQuantityKg: number | null; feedUnitPrice: number | null; utilitiesManual: boolean; utilitiesAmount: number | null }`
  - `export function initialCostPlanDraft(batch: BatchResponse | null): RasCostPlanDraft`
  - `export function computeCostPlanMetrics(draft: RasCostPlanDraft, plannedQuantity: number | null, holdingDays: number | null): CostPlanMetrics`
  - `export function costPlanDraftToRequest(draft: RasCostPlanDraft, plannedQuantity: number, holdingDays: number | null): CostPlanRequest`
  - Default export `CostPlanEditor({ plannedQuantity, holdingDays, value, onChange, metrics, showMissing })`
- Produces in `BatchOffersEditor.tsx`:
  - Default export `BatchOffersEditor({ crabType, value, onChange, costPerCrab })`
  - Exports `offersToRequest`, `validateOffers`, `deduplicateSpecsBySize`, `OfferDraft`, `OfferDrafts`, `MIN_OFFER_PRICE`, `MAX_OFFER_PRICE`.

- [ ] **Step 1: Add failing unit tests for `initialCostPlanDraft`, `computeCostPlanMetrics`, and `costPlanDraftToRequest`**

In `web/src/features/operator/costPlanDraft.test.ts` (pure logic extracted or tested cleanly via a TS-only helper module `costPlanLogic.ts` imported by `CostPlanEditor.tsx`, keeping `node --test` runnable without JSX/Vite):
- Auto mode: `40 con`, `25 ngày`, bracket `200-250` (`225g`), `320_000 đ/kg` → `seedAmount = 2_880_000`, `feedAmount = 395_500`, `utilitiesAmount = 1_000_000`, `batchTotal = 4_275_500`, `costPerCrab = 106_888`, `missing = []`.
- Changing `plannedQuantity` from `40` to `50` recalculates auto `feedAmount` and `utilitiesAmount`, while a manual override (`feedManual: true`) keeps the manual values unchanged.
- `initialCostPlanDraft` on legacy draft (`unit: 'con'`, `600 con × 220_000 đ`, custom `Feed` `1200 kg × 30_000 đ`, custom `Utilities` `15_000_000 đ`) maps to nearest bracket (`200-250` or `250-350` per basis), preserves exact `seedPricePerKg`, and sets `feedManual: true` / `utilitiesManual: true` when saved values differ from auto.
- `perCrabSeed` out of `10.000–1.000.000 đ/con` produces validation error.

- [ ] **Step 2: Run test to verify RED**

Run: `node --test web/src/features/operator/costPlanLogic.test.ts`
Expected: FAIL (module not found).

- [ ] **Step 3: Implement `costPlanLogic.ts`, `CostPlanEditor.tsx`, and `BatchOffersEditor.tsx`**

- Extract pure cost-plan draft/metrics/request functions into `web/src/features/operator/costPlanLogic.ts` and re-export from `CostPlanEditor.tsx`.
- In `CostPlanEditor.tsx`:
  - Panel title `Chi phí sản xuất` (no verbose `subtitle`).
  - Row 1 (`Cua đầu vào`): 4 weight-bracket buttons (`150 – 200g`, `200 – 250g`, `250 – 350g`, `350 – 450g`) + 1 `MoneyInput` (`Giá mua cua đầu vào (đ/kg)`). Zero `g/con` input, zero row subtitle, zero `hint`, zero empty-state prompt line. When `plannedQuantity > 0 && seedPricePerKg > 0`, show compact computed summary (`9 kg · ~72.000 đ/con`).
  - Row 2 (`Thức ăn cả vụ`): auto mode shows 1 compact line `Tự tính (X kg × 35.000 đ/kg)` + button `Sửa` + formatted VND total; manual mode opens `Số lượng (kg)` and `Đơn giá (đ/kg)` inputs (no `hint`) + button `Dùng tự tính`.
  - Row 3 (`Điện, nước RAS`): auto mode shows 1 compact line `Tự tính (1.000 đ/hộp/ngày)` + button `Sửa` + formatted VND total; manual mode opens `Chi phí điện, nước cả vụ` input (no `hint`) + button `Dùng tự tính`.
  - Result band: `Chi phí chuẩn mỗi con`, `Tổng vốn gọi (100%)`, and 2-stage disbursement bar with concise labels (no verbose `small` sub-explanations).
- In `BatchOffersEditor.tsx`:
  - Remove `Điền nhanh giá chợ tham khảo` button and toolbar.
  - Remove `Phù hợp cỡ đầu vào` / `Nhỏ hơn cua đầu vào` badges, `Khung cân ... · Giá chợ tham khảo: ...` subtext, right-hand `~250g/con` / `~350g/con` / `~500g/con` column, and `.bf-shared-pool-note` paragraph.
  - Render each commercial size row as 2 clean columns: `[Checkbox + Size name]` and `[MoneyInput: Nhập giá đ/kg]`. Keep red error `OpNote` and below-cost warning `OpNote` (shown only when an entered price has `estPerCrab < costPerCrab`).

- [ ] **Step 4: Run unit tests to verify GREEN**

Run: `node --test web/src/features/operator/rasBatchModel.test.ts web/src/features/operator/costPlanLogic.test.ts`
Expected: PASS (all tests green).

---

### Task 4: Merge wizard into 2 steps, collapse default terms, remove hints & polish CSS

**Files:**
- Modify: `web/src/features/operator/OperatorBatchForm.tsx`
- Modify: `web/src/features/operator/BatchTermsForm.tsx`
- Modify: `web/src/features/operator/operatorBatchForm.css`

**Interfaces:**
- Consumes: `WizardStep`, `normalizeLegacyBatchStep`, `computeMinViableFromPct`, `computeRemunerationTiersPreview`, `rasCycleBounds` from `rasBatchModel.ts`; `CostPlanEditor`, `initialCostPlanDraft`, `computeCostPlanMetrics`, `costPlanDraftToRequest` from `CostPlanEditor.tsx`; `BatchOffersEditor`, `offersToRequest`, `validateOffers` from `BatchOffersEditor.tsx`.
- Produces: 2-step `OperatorBatchForm` (`1. Thiết lập Lô` → `2. Hợp đồng & Gửi duyệt`) saving both `POST/PUT /api/batches` (with `minViableBasis: null`, `crabType: 'FatteningMudCrab'` on new batch) and `PUT /api/batches/{code}/cost-plan` on Step 1 submit.

- [ ] **Step 1: Update `OperatorBatchForm.tsx`**

- `STEPS = [{ key: 'thiet-lap', shortLabel: 'Thiết lập Lô' }, { key: 'gui-duyet', shortLabel: 'Hợp đồng & Gửi duyệt' }]`.
- For new batch (`!code`), render Step 1 (`BatchTermsForm`) directly; on save navigate to `/operator/batches/${code}/edit?buoc=gui-duyet`.
- For edit batch (`code`), render `BatchTermsForm` on `thiet-lap` and `SubmitStep` on `gui-duyet` (`onBack={() => go('thiet-lap')}`).
- Remove `crabType` text clutter from heading eyebrow/summary subtitle where redundant (keep clean `${b.batchCode} · Nuôi hộp RAS` / `Lô P · Nuôi hộp RAS`).
- Keep all 5 pre-submit checks in `SubmitStep` (including `Tài khoản nhận tiền (Bên A)` hard gate) and update check text for 2-step numbering.

- [ ] **Step 2: Update `BatchTermsForm.tsx`**

- Remove `part` / `onPart` prop (single Step 1 form).
- Remove `Nhóm cua` UI block completely (`crabType` defaults to `'FatteningMudCrab'` on new batch and preserves `batch.crabType` silently when editing). Default title: `Lô cua nuôi — đợt tháng ${currentMonthVn()}` (clean, crab-type agnostic).
- Panel 1 (`Kế hoạch nuôi`): site badge (with free box count + link), optional site select if `dispatchSites.length >= 2`, GPS warning note if missing coordinates, `Tên Lô *`, and 2-column row `Số con đưa vào nuôi *` + `Số ngày nuôi *`. Zero `hint` props, zero `"Các trường có * là bắt buộc."` lead text.
- Panel 2 (`Chi phí sản xuất`): `<CostPlanEditor ... />`.
- Panel 3 (`Bảng giá bán sỉ theo cỡ cua`): `<BatchOffersEditor ... />` (no verbose `subtitle` or `lead`).
- Panel 4 (`Điều khoản mặc định`): collapsed by default showing 1 clean summary line (`Vốn tối thiểu {minCapitalPct}% · Giao {deliveryRadiusKm} km · Sống {survivalThresholdPct}% · Công nuôi {baseRemunerationPct}% · Chuẩn bị {sourcingLeadDays} ngày · Bán {saleDays} ngày`) + button `Chỉnh sửa` (`Thu gọn` when expanded). When expanded: chips + inputs for `Tỷ lệ vốn tối thiểu mở Lô (%)`, `Bán kính giao sỉ tối đa (km)`, `Tỷ lệ cua sống cam kết (%)`, `Phần chia công nuôi từ tiền lời (%)`, `Thời gian chuẩn bị bắt cua sau chốt vốn`, `Số ngày bán sau thu hoạch`, and the 3-tier remuneration grid. Zero `hint` props, zero `Ghi chú căn cứ` / `Căn cứ vốn tối thiểu`.
- Validation on submit: if any error/missing field lives inside `Điều khoản mặc định`, auto-expand `termsOpen = true` before `focusFirstInvalid()`!
- Send `minViableBasis: null` in `BatchRequest`.
- Bump localStorage draft key to `crabshare:batch-ras-v3-draft:*`.
- Right-hand `OpAside` summary updates live with `Số con`, `Thời gian nuôi`, `Chi phí chuẩn mỗi con`, `Vốn tối thiểu mở Lô`, `Tổng vốn gọi (100%)`, `Cỡ cua chào bán`, `Giá sàn bảo vệ (85%)`, `Cam kết sống / Công nuôi`.

- [ ] **Step 3: Update `operatorBatchForm.css`**

- Remove unused `.bf-archetype*` / `.bf-offers__toolbar` / `.bf-size-row__meta` / `.bf-size-row__check` / `.bf-shared-pool-note` styles (or clean up cleanly).
- Update `.bf-plan-metrics-row` to 2 columns on desktop (`repeat(2, minmax(0, 1fr))`).
- Update `.bf-size-row` to clean 2 columns (`minmax(0, 1fr) 210px`).
- Add clean styles for `.bf-auto-cost-row` (auto-calculated Feed/Utilities inline summary + `Sửa` button) and `.bf-terms-collapsed` (1-line default terms summary + `Chỉnh sửa` button).

- [ ] **Step 4: Run TypeScript typecheck and Vite build**

Run: `npm --prefix web run build`
Expected: Exit code 0, zero TypeScript/Vite errors.

---

### Task 5: Update Playwright E2E tests, update business docs, run full verification & final review

**Files:**
- Modify: `web/tests/batches.spec.ts`
- Modify: `docs/business-context.md`
- Modify: `docs/business-open-questions.md`

**Interfaces:**
- Verifies all UI behaviors end-to-end against mocked API (`batches.spec.ts`) and records the 2026-12-11 project owner revision in canonical business docs per `AGENTS.md`.

- [ ] **Step 1: Update `web/tests/batches.spec.ts` for the simplified 2-step form**

Verify:
1. Create Mode P batch in 2 steps (`1. Thiết lập Lô` → `2. Hợp đồng & Gửi duyệt`):
   - Assert removed controls do NOT exist: `Nhóm cua` radiogroup, `Cỡ cua đầu vào bình quân`, `Căn cứ vốn tối thiểu` / `Ghi chú căn cứ`, `Điền nhanh giá chợ tham khảo`, `Phù hợp cỡ đầu vào`, `Giá chợ tham khảo`, `~250g/con`, `~350g/con`, `~500g/con`.
   - Select weight bracket `200 – 250g` (and verify switching brackets updates totals), fill `Số con`, `Số ngày nuôi`, `Giá mua cua đầu vào (đ/kg)`.
   - Verify `Thức ăn cả vụ` and `Điện, nước RAS` auto-calculate cleanly, AND test clicking `Sửa` to override + `Dùng tự tính` to reset.
   - Verify wholesale table has 3 clean 2-column rows (`M`, `L`, `XL`), entering below-cost price shows below-cost warning, raising price clears warning.
   - Verify `Điều khoản mặc định` is collapsed by default with summary line; click `Chỉnh sửa`, validate invalid values (and confirm auto-expand on hidden error), set custom `baseRemunerationPct = 16`, verify 3-tier grid.
   - Click `Tiếp tục` → assert `POST /api/batches` has `crabType: 'FatteningMudCrab'` and `minViableBasis: null`, `PUT /cost-plan` has expected `Seed` (`kg`), `Feed` (`kg`), `Utilities` (`vụ`), and URL lands on `?buoc=gui-duyet`.
2. Edit legacy draft (`?buoc=chi-phi` and `?buoc=gia-ban` redirect to `1. Thiết lập Lô`), preserving `batch.crabType` silently and saved custom `Feed`/`Utilities` values, saving directly to `2. Hợp đồng & Gửi duyệt`.
3. Keep existing Step 2 (`?buoc=gui-duyet`) payout gate, submit, contract preview, non-editable batch, and unapproved operator tests passing.

- [ ] **Step 2: Run Playwright tests**

Run: `npx --prefix web playwright test tests/batches.spec.ts`
Expected: All tests in `batches.spec.ts` PASS.

- [ ] **Step 3: Update `docs/business-context.md` and `docs/business-open-questions.md`**

Record the 2026-12-11 project owner revision (chat, `/operator/batches/new` UX simplification): 2-step Mode P wizard, hidden CrabType defaulting to `FatteningMudCrab` on new Mode P drafts, 4 input weight brackets (`150–200g`, `200–250g`, `250–350g`, `350–450g`), auto-calculated Feed & Utilities with inline override, stripped 2-column wholesale table without market reference hints/weight estimates, collapsed default terms, and optional (`null`) `MinViableBasis`.

- [ ] **Step 4: Run ALL project verification suites**

- `node --test web/src/features/operator/rasBatchModel.test.ts web/src/features/operator/costPlanLogic.test.ts`
- `npm --prefix web run build`
- `npx --prefix web playwright test tests/batches.spec.ts`
- `dotnet test backend/CrabShare.sln`

Expected: All green (or report any unrelated pre-existing failure by exact name).

- [ ] **Step 5: Dispatch final fresh code-review subagent and address any Critical/Important findings**
