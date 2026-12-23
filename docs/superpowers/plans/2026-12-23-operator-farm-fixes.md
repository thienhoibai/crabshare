# Operator Farm Fixes Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Fix farm registration, box limits, cost display, disbursement display, batch review feedback and investor-signature notifications for the farm operator.

**Architecture:** Validation rules live in `Common/VnTaxRules.cs` with a TypeScript twin. The tax lookup sits behind `ITaxRegistry` with simulated and Casso implementations. Everything else extends existing services, DTOs and pages.

**Tech Stack:** .NET 10, EF Core, SQL Server, React 19, TypeScript, TanStack Query, xUnit, Playwright, node:test.

**Spec:** `docs/superpowers/specs/2026-12-23-operator-farm-fixes-design.md`

## Global Constraints

- English identifiers, Vietnamese UI text. Money is integer đồng. Never show expected profit.
- Never edit migrations up to V102; add V108 (V103–V107 are taken on develop).
- Money amounts of milestones do not change.
- Run only affected test files on this laptop; the full Playwright suite runs in CI.

## Review Focus

- A rejected dossier whose legal section is locked but holds an old-format number: it must still be resubmittable.
- The legal name changes after the bank account is saved and before approval: the account must not become active.
- The tax service is down, slow or out of quota: the admin page still works and shows the manual link.
- A rack larger than 6 × 10 that already exists: it stays visible and its empty cells stay usable.
- An old client sends only `reason` when returning a batch: it must still work.

## Tasks

### Task 1: Registration number and phone

**Files:** `Common/VnTaxRules.cs`, `Features/Operators/OperatorService.cs`, `Features/Parties/PartyService.cs`, `web/src/shared/lib/vnBusinessReg.ts`, `web/src/features/operator/OperatorRegistration.tsx`; tests `OperatorsControllerTests.cs`, `web/src/shared/lib/vnBusinessReg.test.ts`.

**Produces:** `VnTaxRules.NormalizeHouseholdRegNo(string?) : string?`, `VnTaxRules.IsHouseholdRegNo(string regNo, string taxCode) : bool`, `householdRegNoError(regNo, taxCode): string | undefined`.

- [ ] Failing tests for the three accepted forms, a mismatched 12-digit number, junk text, a duplicate, and the locked-section case
- [ ] Implement; error codes `operator.business_reg_invalid`, `operator.business_reg_taken`, `party.phone_invalid`
- [ ] Update test data that used `HKD-…` numbers through the API

### Task 2: Tax lookup for Admin

**Files:** create `Features/Operators/TaxRegistry.cs`; modify `AdminOperatorsController.cs`, `Common/FeatureRegistry.cs`, `appsettings.json`, `AdminOperatorDetail.tsx`; test `TaxRegistryTests.cs`.

**Produces:** `GET /api/admin/operators/{id}/tax-check` returning `TaxCheckResponse(Status, Simulated, RegisteredName, Address, TaxDepartment, RegistryStatus, Active, NameMatches)` where `Status` is `Disabled | Found | NotFound | Unavailable`.

- [ ] Failing tests: Casso parsing for business and household, token reuse, 404, 429, `isSample`; simulated suffixes
- [ ] Implement service, endpoint and admin card with copy button and link to the tax site

### Task 3: Bank account inside the dossier

**Files:** `PaymentProfileService.cs`, `PartyDirectory.cs`, `PartyService.cs`, `OperatorRegistration.tsx`, `PayoutAccountForm.tsx`; tests `PaymentProfileDatabaseTests.cs`.

**Produces:** `PayoutAccountRules.RematchFarmAsync(AppDbContext db, long operatorId, string legalName, DateTimeOffset now, CancellationToken ct)`.

- [ ] Failing tests: draft farm saves as `Pending`/`Locked`; approval activates; a changed name does not
- [ ] Implement; the form requires bank details before submitting

### Task 4: Rack limits

**Files:** `BoxDtos.cs`, `RackWizardModal.tsx`; tests `BoxesTests.cs`, `boxes.spec.ts`.

- [ ] Failing test: 7 tiers or 11 columns returns 400 for create and resize; placing a box in an existing large rack still works
- [ ] Implement with shared constants `BoxLimits.MaxTiers = 6`, `BoxLimits.MaxColumns = 10`

### Task 5: Cost per crab card

**Files:** `costPlanLogic.ts`, `BatchTermsForm.tsx`, `operatorBatchForm.css`; test `costPlanLogic.test.ts`.

**Produces:** `costPerCrabParts(metrics): { seed, feed, utilities }` summing to `costPerCrab`.

### Task 6: Two milestones and supplier debt

**Files:** `CapitalDisbursementRuleBuilder.cs`, `BatchDtos.cs`, `BatchCapitalPlanSummary.tsx`, `capitalPlanTypes.ts`, `MoneyTab.tsx`; test `CapitalDisbursementPlanTests.cs`.

**Produces:** rule codes `M1`, `M2`, optional `CONTINGENCY`; `CapitalPlanSummaryResponse.SupplierCreditDays`.

- [ ] Failing test: two rules whose amounts equal seed + operations for both scales

### Task 7: Per-section batch feedback

**Files:** `V108__batch_review_issues.sql`, `BatchDtos.cs`, `BatchReviewService.cs`, `BatchService.cs`, `AdminBatchReview.tsx`, `OperatorBatchForm.tsx`, `BatchTermsForm.tsx`; tests in the batch review test file and `batch-review.spec.ts`.

**Produces:** `BatchReviewIssue(string Section, string Note)` with sections `Plan | Costs | Prices | Share`; `BatchResponse.ReviewIssues`.

### Task 8: Operator notifications

> Superseded on merge with `develop`: the shared inbox (`Features/Notifications/Inbox.cs`) already tells the farm owner when an investor signs. Only a test in `NotificationTests.cs` remains.

**Files:** `NotificationService.cs`, `NotificationsController.cs`, `features/operator/OperatorNotifications.tsx`, `ConsoleLayout.tsx`, `nav.ts`, routes; tests `NotificationTests.cs`, `notifications.spec.ts`.

**Produces:** `GET /api/operators/me/notifications?after=&page=&pageSize=`.

### Task 9: Docs, generated types, checks

- [ ] Regenerate `api.gen.ts`; update `business-context.md`, `business-open-questions.md`, `docs/deploy.md`
- [ ] Run affected backend tests, node tests, lint, build and affected Playwright files
- [ ] Look at each changed page in the browser, desktop and mobile
