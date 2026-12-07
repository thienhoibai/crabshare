# Register Mascot & Role Cards UX Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Remove overflowing role hint text inside `/dang-ky` `RadioCards` and surface approachable Vietnamese role explanations via the crab mascot speech bubble on desktop hover/focus/select, with a compact mobile fallback.

**Architecture:** Extend `RadioCards` with an optional `onOptionHover` callback, track `hoveredRole` in `RegisterPage`, forward `mascotSpeech` through `AuthLayout` to `AuthMascot`, and scope responsive register-only speech bubble geometry and card micro-interactions in `auth.css`.

**Tech Stack:** React 19, TypeScript, CSS (custom properties + responsive grid), Playwright.

**Spec:** `docs/superpowers/specs/2026-12-07-register-mascot-role-ux-design.md`

## Global Constraints

- Preserve exact approved Vietnamese copy for `Customer`, `Investor`, and `Operator` (no acronyms `eKYC`/`GPKD`/`HKD/DN`, full business rules retained).
- Do not repeat exact role card labels (`Khách hàng mua sỉ`, `Nhà đầu tư cá nhân`, `Chủ trại nuôi`) inside `.auth-mascot__bubble` so Playwright strict-mode `getByText(..., { exact: true })` locators stay unique.
- Do not alter `.auth-aside[data-mode="login"]` walking crab markup or animations.
- Respect `prefers-reduced-motion: reduce` for all new transitions and keyframes.
- Do not commit or push unless explicitly requested.

## Review Focus

- Tight desktop viewport (`960px–1239px`) where `.auth-aside` is narrow (`262px–498px`): bubble must stack above crab and never overlap `.auth-content`.
- Touch/mobile viewport (`390x844`, `320x700`): no hover exists, bubble must hide and `.auth-role-hint` must show selected role text with zero horizontal scroll.
- Pointer leaving role cards quickly: bubble must fall back cleanly to the currently selected role's speech.
- Screen reader / Playwright visibility: exactly one copy of the role explanation is visible at any viewport width, and `.auth-mascot` root is not `aria-hidden="true"`.
- Login page (`/dang-nhap`): walking crab greeting remains `'Chào bạn! Đăng nhập nhé'`.

---

### Task 1: Add optional hover/focus callback to `RadioCards`

**Files:**
- Modify: `web/src/shared/ui/console/parts.tsx:114-140`

**Interfaces:**
- Produces: `RadioCards<T>` optional prop `onOptionHover?: (value: T | null) => void`

- [ ] **Step 1:** Update `RadioCards` props and add mouse-only `onPointerEnter`/`onPointerLeave` on `<label>` and `<div className="op-radio">`, plus `onFocus`/`onBlur` on `<input type="radio">`.

### Task 2: Wire dynamic speech in `AuthMascot`, `AuthLayout`, and `RegisterPage`

**Files:**
- Modify: `web/src/features/auth/AuthMascot.tsx`
- Modify: `web/src/features/auth/AuthLayout.tsx`
- Modify: `web/src/features/auth/RegisterPage.tsx`

**Interfaces:**
- Consumes: `RadioCards.onOptionHover`
- Produces: `AuthMascot({ mode, speech })`, `AuthLayout({ mode, heading, mascotSpeech, children })`

- [ ] **Step 1:** Update `AuthMascot` to accept `speech?: string`, move `aria-hidden="true"` to decorative elements (`halo`, `shadow`, `figure`), add `aria-live="polite"` to register bubble, and animate `<span key={text} className="auth-mascot__text">`.
- [ ] **Step 2:** Update `AuthLayout` to accept `mascotSpeech?: string` and pass it to `<AuthMascot mode="register" speech={mascotSpeech} />`.
- [ ] **Step 3:** Update `RegisterPage` with `ROLE_OPTIONS` (exact approved copy), drop `hint` from `RadioCards`, track `hoveredRole`, pass `mascotSpeech` to `AuthLayout`, and render `selectedOption.speech` in `.auth-role-hint`.

### Task 3: Responsive register speech bubble and card polish in `auth.css`

**Files:**
- Modify: `web/src/features/auth/auth.css`

- [ ] **Step 1:** Update `.auth-roles` (`1fr` `< 480px`, `repeat(3, minmax(0, 1fr))` `>= 480px`, compact padding, `text-wrap: balance`, subtle hover lift and press scale).
- [ ] **Step 2:** Scope `.auth-aside[data-mode="register"]` speech bubble layout (`display: none` `< 960px`, stacked above crab `960–1239px`, 2-col beside crab `>= 1240px`), hide `.auth-role-hint` at `>= 960px`, add `@keyframes auth-mascot-text-in`, and update `prefers-reduced-motion`.

### Task 4: Update and expand Playwright tests and verify

**Files:**
- Modify: `web/tests/auth.spec.ts`

- [ ] **Step 1:** Update existing Investor and Operator role-hint assertions to match the approved copy.
- [ ] **Step 2:** Add test covering desktop `1440x900` hover/select/leave/geometry, `960x800` non-overlap geometry, `390x844` mobile fallback, and `/dang-nhap` regression.
- [ ] **Step 3:** Run `npm run lint`, `npm run build`, and `npx playwright test tests/auth.spec.ts` in `web/`.
- [ ] **Step 4:** Capture and visually inspect screenshots at `1440x900`, `960x800`, and `390x844` in the scratch directory.
