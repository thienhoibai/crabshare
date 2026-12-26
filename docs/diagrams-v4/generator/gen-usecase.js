'use strict';
/**
 * CrabShare Use Case Diagrams (v4.0 — Pure Monochrome · UML 2.5 · 100% English)
 * 7 trang — đã kiểm định trực quan Render-and-Look Gate (0 đường xuyên oval, 0 đè nhãn):
 *  - Figure 2.1: Use Case Overview (LV0)
 *  - Figure 2.2: SD1 — Identity, Party & Onboarding (UC01–UC06)
 *  - Figure 2.3: SD2 — Batch Setup, Cost Plan & Approval (Modes P/T/A) (UC07–UC11)
 *  - Figure 2.4: SD3 — Fundraising & Sequential Contracts (UC12–UC16)
 *  - Figure 2.5: SD4 — Sourcing, QC Incoming, Holding, IoT & Evidence (UC17–UC24)
 *  - Figure 2.6: SD5 — GradeAI Grading, B2B Pre-Order, Delivery & Sales (UC25–UC31)
 *  - Figure 2.7: SD6 — Disbursement, Collective Votes, Settlement & Oversight (UC32–UC38)
 */

const path = require('path');
const {
  STYLES,
  DiagramPage,
  DrawioFile,
} = require('./lib');

function buildUcPage(cfg) {
  const W = cfg.width ?? 1460;
  const H = cfg.height ?? 860;
  const page = new DiagramPage(cfg.id, cfg.tabName, W, H);

  page.addHeader(cfg.figNo, cfg.title, cfg.subtitle);

  const bx = cfg.boundaryX ?? 256;
  const by = 84;
  const bw = cfg.boundaryW ?? 888;
  const bh = H - 172;
  page.addSystemBoundary('sys_bound', cfg.boundaryTitle, bx, by, bw, bh);

  (cfg.leftActors ?? []).forEach((a) => {
    page.addActor(a.key, a.name, a.sub, a.x ?? 84, a.y, { secondary: false });
  });

  (cfg.rightActors ?? []).forEach((a) => {
    if (a.human) {
      page.addActor(a.key, a.name, a.sub, a.x ?? (bx + bw + 96), a.y, { secondary: false });
    } else {
      page.addActor(a.key, a.name, a.sub, a.x ?? (bx + bw + 44), a.y, {
        secondary: true,
        status: a.status ?? 'system',
        w: a.w ?? 188,
        h: a.h ?? 64,
      });
    }
  });

  for (const uc of cfg.useCases) {
    page.addUseCase(uc.key, uc.code, uc.name, uc.x, uc.y, uc.w ?? 268, uc.h ?? 60, uc.status ?? 'implemented');
  }

  for (const rel of cfg.rels) {
    if (rel.type === 'assoc') {
      const hasPts = rel.points && rel.points.length > 0;
      const st = STYLES.edge({
        straight: !hasPts,
        endArrow: 'none',
        endFill: 0,
        strokeWidth: 1.2,
        status: rel.status,
        exitX: rel.exitX,
        exitY: rel.exitY,
        entryX: rel.entryX,
        entryY: rel.entryY,
      });
      page.edge(rel.from, rel.to, st, { points: rel.points });
    } else if (rel.type === 'include' || rel.type === 'extend') {
      const st = STYLES.edge({
        straight: rel.straight ?? true,
        dashed: true,
        endArrow: 'open',
        endFill: 0,
        endSize: 8,
        strokeWidth: 1.15,
        status: rel.status,
        exitX: rel.exitX,
        exitY: rel.exitY,
        entryX: rel.entryX,
        entryY: rel.entryY,
        fontSize: 10,
      });
      page.edge(rel.from, rel.to, st, {
        label: rel.type === 'include' ? '«include»' : '«extend»',
        rawHtml: false,
        points: rel.points,
        offset: rel.offset ?? [0, -9],
      });
    }
  }

  page.addBottomChrome(
    cfg.legend ??
      `<b>UML 2.5 Legend:</b> <b>Stick figure</b> = Human Actor &nbsp;|&nbsp; <b>Box «actor · system/sandbox»</b> = External System Actor &nbsp;|&nbsp; ` +
        `<b>Solid line</b> = Association &nbsp;|&nbsp; <b>Dashed open arrow</b> = «include» / «extend» &nbsp;|&nbsp; ` +
        `<b>Dashed oval («planned»)</b> = Specified in Register v1.7 / BR v1.5, not yet coded on <code>main</code>.`
  );

  return page;
}

function buildAllUseCases() {
  const file = new DrawioFile();

  // === FIGURE 2.1 — USE CASE OVERVIEW (LV0) ===
  file.addPage(
    buildUcPage({
      id: 'fig-2-1-uc-lv0',
      tabName: 'Figure 2.1 - Use Case Overview LV0',
      figNo: 'Figure 2.1',
      title: 'Use Case Overview (LV0 — System Summary)',
      subtitle: 'High-level summary use cases mapped to sub-diagrams SD1–SD6 · UML 2.5 · Pure Monochrome',
      width: 1460,
      height: 860,
      boundaryX: 280,
      boundaryW: 840,
      boundaryTitle: 'CrabShare Platform (LV0 — Summary Use Cases)',
      leftActors: [
        { key: 'customer', name: 'Customer', sub: 'B2B Buyer', x: 88, y: 108 },
        { key: 'investor', name: 'Investor', sub: 'Indiv. / Org', x: 88, y: 244 },
        { key: 'operator', name: 'Operator', sub: 'Owner / Staff', x: 88, y: 380 },
        { key: 'qc', name: 'QC Inspector', sub: 'Quality Pool', x: 88, y: 516 },
        { key: 'admin', name: 'Platform Admin', sub: 'incl. Reviewer', x: 88, y: 652 },
      ],
      rightActors: [
        { key: 'ekyc', name: 'eKYC Provider', sub: 'OCR & Face Match', status: 'sandbox', x: 1188, y: 124 },
        { key: 'sign', name: 'Digital Signature', sub: 'Viettel Signing', status: 'sandbox', x: 1188, y: 264 },
        { key: 'psp', name: 'Payment Provider', sub: 'VietQR & Webhook', status: 'sandbox', x: 1188, y: 404 },
        { key: 'cloud', name: 'Cloudinary Storage', sub: 'Auth Media & PDF', status: 'system', x: 1188, y: 544 },
        { key: 'iot', name: 'GradeAI & IoT', sub: 'Pi, AI, ESP32', status: 'system', x: 1188, y: 684 },
      ],
      useCases: [
        { key: 'sd1', code: 'SD1 (UC01–UC06)', name: 'Manage Identity, Party & Onboarding', x: 540, y: 128, w: 320, h: 68 },
        { key: 'sd2', code: 'SD2 (UC07–UC11)', name: 'Setup & Approve Batch (Modes P / T / A)', x: 540, y: 236, w: 320, h: 68 },
        { key: 'sd3', code: 'SD3 (UC12–UC16)', name: 'Fund Batch & Sign Investment Contract', x: 540, y: 344, w: 320, h: 68 },
        { key: 'sd4', code: 'SD4 (UC17–UC24)', name: 'Source, Hold, Monitor IoT & Verify Proofs', x: 540, y: 452, w: 320, h: 68 },
        { key: 'sd5', code: 'SD5 (UC25–UC31)', name: 'Grade via GradeAI, Pre-Order B2B & Deliver', x: 540, y: 560, w: 320, h: 68 },
        { key: 'sd6', code: 'SD6 (UC32–UC38)', name: 'Vote, Disburse, Settle & Oversee Platform', x: 540, y: 668, w: 320, h: 68 },
      ],
      rels: [
        { type: 'assoc', from: 'customer', to: 'sd1', exitX: 1, exitY: 0.4, entryX: 0, entryY: 0.35 },
        { type: 'assoc', from: 'customer', to: 'sd5', exitX: 1, exitY: 0.72, entryX: 0, entryY: 0.35 },
        { type: 'assoc', from: 'investor', to: 'sd1', exitX: 1, exitY: 0.2, entryX: 0, entryY: 0.6 },
        { type: 'assoc', from: 'investor', to: 'sd3', exitX: 1, exitY: 0.45, entryX: 0, entryY: 0.4 },
        { type: 'assoc', from: 'investor', to: 'sd4', exitX: 1, exitY: 0.65, entryX: 0, entryY: 0.25 },
        { type: 'assoc', from: 'investor', to: 'sd6', exitX: 1, exitY: 0.85, entryX: 0, entryY: 0.25 },
        { type: 'assoc', from: 'operator', to: 'sd2', exitX: 1, exitY: 0.2, entryX: 0, entryY: 0.5 },
        { type: 'assoc', from: 'operator', to: 'sd3', exitX: 1, exitY: 0.35, entryX: 0, entryY: 0.7 },
        { type: 'assoc', from: 'operator', to: 'sd4', exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { type: 'assoc', from: 'operator', to: 'sd5', exitX: 1, exitY: 0.68, entryX: 0, entryY: 0.55 },
        { type: 'assoc', from: 'operator', to: 'sd6', exitX: 1, exitY: 0.85, entryX: 0, entryY: 0.48 },
        { type: 'assoc', from: 'qc', to: 'sd4', exitX: 1, exitY: 0.35, entryX: 0, entryY: 0.72 },
        { type: 'assoc', from: 'qc', to: 'sd5', exitX: 1, exitY: 0.65, entryX: 0, entryY: 0.75 },
        { type: 'assoc', from: 'admin', to: 'sd1', exitX: 1, exitY: 0.15, entryX: 0, entryY: 0.85 },
        { type: 'assoc', from: 'admin', to: 'sd2', exitX: 1, exitY: 0.3, entryX: 0, entryY: 0.78 },
        { type: 'assoc', from: 'admin', to: 'sd4', exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.9 },
        { type: 'assoc', from: 'admin', to: 'sd6', exitX: 1, exitY: 0.75, entryX: 0, entryY: 0.75 },
        { type: 'assoc', from: 'sd1', to: 'ekyc', status: 'sandbox', exitX: 1, exitY: 0.35, entryX: 0, entryY: 0.5 },
        { type: 'assoc', from: 'sd1', to: 'cloud', exitX: 1, exitY: 0.72, entryX: 0, entryY: 0.25 },
        { type: 'assoc', from: 'sd3', to: 'sign', status: 'sandbox', exitX: 1, exitY: 0.35, entryX: 0, entryY: 0.5 },
        { type: 'assoc', from: 'sd3', to: 'psp', status: 'sandbox', exitX: 1, exitY: 0.7, entryX: 0, entryY: 0.3 },
        { type: 'assoc', from: 'sd4', to: 'cloud', exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.55 },
        { type: 'assoc', from: 'sd4', to: 'iot', exitX: 1, exitY: 0.78, entryX: 0, entryY: 0.3 },
        { type: 'assoc', from: 'sd5', to: 'psp', status: 'sandbox', exitX: 1, exitY: 0.28, entryX: 0, entryY: 0.55 },
        { type: 'assoc', from: 'sd5', to: 'cloud', exitX: 1, exitY: 0.55, entryX: 0, entryY: 0.8 },
        { type: 'assoc', from: 'sd5', to: 'iot', exitX: 1, exitY: 0.82, entryX: 0, entryY: 0.68 },
        { type: 'assoc', from: 'sd6', to: 'psp', status: 'sandbox', exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.8 },
      ],
      legend:
        `<b>Note (UML 2.5 Compliance):</b> Actors associate with high-level summary use cases (not packages). ` +
        `An <i>Investor</i> automatically inherits <i>Customer</i> capabilities to place B2B pre-orders (except on own/related Operator batches). ` +
        `<i>Evidence Reviewer</i> is a conflict-checked permission granted separately from Platform Admin.`,
    })
  );

  // === FIGURE 2.2 — SD1: IDENTITY, PARTY & ONBOARDING ===
  file.addPage(
    buildUcPage({
      id: 'fig-2-2-uc-sd1',
      tabName: 'Figure 2.2 - Use Case SD1 Identity',
      figNo: 'Figure 2.2',
      title: 'Use Case Diagram SD1 — Identity, Party & Onboarding',
      subtitle: 'Account registration / Google OIDC (V034), 3 Party types (V035), legal dossier (V027), QR KYC handoff (V033), QC pool · UML 2.5',
      width: 1460,
      height: 860,
      boundaryX: 256,
      boundaryW: 888,
      boundaryTitle: 'CrabShare Platform [SD1 — Identity, Party & Onboarding]',
      leftActors: [
        { key: 'customer', name: 'Customer', sub: 'B2B Buyer', x: 84, y: 148 },
        { key: 'investor', name: 'Investor', sub: 'Indiv. / Org', x: 84, y: 344 },
        { key: 'operator', name: 'Operator', sub: 'Owner / Staff', x: 84, y: 544 },
      ],
      rightActors: [
        { key: 'ekyc', name: 'eKYC Provider', sub: 'ID OCR & Face Match', status: 'sandbox', x: 1204, y: 184 },
        { key: 'cloud', name: 'Cloudinary Storage', sub: 'Authenticated Legal PDF', status: 'system', x: 1204, y: 364 },
        { key: 'admin', name: 'Platform Admin', sub: 'Approvals & QC Pool', human: true, x: 1280, y: 560 },
      ],
      useCases: [
        { key: 'uc01', code: 'UC01', name: 'Register / Google Sign-In & B2B Profile', x: 344, y: 120, w: 288, h: 62 },
        { key: 'uc02', code: 'UC02', name: 'Complete Individual eKYC Verification', x: 344, y: 220, w: 272, h: 62 },
        { key: 'uc02a', code: 'UC02a', name: 'Complete eKYC via Mobile QR Handoff', x: 760, y: 268, w: 276, h: 60 },
        { key: 'uc03', code: 'UC03', name: 'Upload & Verify Org Legal Dossier', x: 344, y: 364, w: 272, h: 62 },
        { key: 'uc04', code: 'UC04', name: 'Maintain Payout Account & Delivery Sites', x: 344, y: 468, w: 272, h: 62 },
        { key: 'uc05', code: 'UC05', name: 'Submit & Review Operator Application', x: 344, y: 576, w: 272, h: 62 },
        { key: 'uc05a', code: 'UC05a', name: 'Approve KYC Verification Exception', x: 760, y: 520, w: 276, h: 60 },
        { key: 'uc06', code: 'UC06', name: 'Manage Partners, Related Parties & QC Pool', x: 344, y: 684, w: 292, h: 62 },
      ],
      rels: [
        { type: 'assoc', from: 'customer', to: 'uc01', exitX: 1, exitY: 0.35, entryX: 0, entryY: 0.45 },
        { type: 'assoc', from: 'customer', to: 'uc03', exitX: 1, exitY: 0.65, entryX: 0, entryY: 0.3 },
        { type: 'assoc', from: 'customer', to: 'uc04', exitX: 1, exitY: 0.85, entryX: 0, entryY: 0.25 },
        { type: 'assoc', from: 'investor', to: 'uc01', exitX: 1, exitY: 0.15, entryX: 0, entryY: 0.72 },
        { type: 'assoc', from: 'investor', to: 'uc02', exitX: 1, exitY: 0.38, entryX: 0, entryY: 0.42 },
        { type: 'assoc', from: 'investor', to: 'uc03', exitX: 1, exitY: 0.58, entryX: 0, entryY: 0.55 },
        { type: 'assoc', from: 'investor', to: 'uc04', exitX: 1, exitY: 0.8, entryX: 0, entryY: 0.55 },
        { type: 'assoc', from: 'operator', to: 'uc02', exitX: 1, exitY: 0.15, entryX: 0, entryY: 0.78 },
        { type: 'assoc', from: 'operator', to: 'uc04', exitX: 1, exitY: 0.38, entryX: 0, entryY: 0.8 },
        { type: 'assoc', from: 'operator', to: 'uc05', exitX: 1, exitY: 0.6, entryX: 0, entryY: 0.5 },
        { type: 'assoc', from: 'operator', to: 'uc06', exitX: 1, exitY: 0.85, entryX: 0, entryY: 0.5 },
        // Extends (clean non-overlapping angles)
        { type: 'extend', from: 'uc02a', to: 'uc02', exitX: 0, exitY: 0.5, entryX: 1, entryY: 0.65 },
        { type: 'extend', from: 'uc05a', to: 'uc05', exitX: 0, exitY: 0.5, entryX: 1, entryY: 0.35 },
        // Secondary actors right — 0 oval transit
        { type: 'assoc', from: 'uc02', to: 'ekyc', status: 'sandbox', exitX: 1, exitY: 0.32, entryX: 0, entryY: 0.4 },
        { type: 'assoc', from: 'uc02a', to: 'ekyc', status: 'sandbox', exitX: 1, exitY: 0.45, entryX: 0, entryY: 0.75 },
        { type: 'assoc', from: 'uc03', to: 'cloud', exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        // Admin right — 0 oval transit
        { type: 'assoc', from: 'uc03', to: 'admin', exitX: 0.92, exitY: 0.85, entryX: 0, entryY: 0.15 },
        { type: 'assoc', from: 'uc05a', to: 'admin', exitX: 1, exitY: 0.55, entryX: 0, entryY: 0.4 },
        { type: 'assoc', from: 'uc05', to: 'admin', exitX: 1, exitY: 0.55, entryX: 0, entryY: 0.65 },
        { type: 'assoc', from: 'uc06', to: 'admin', exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.88 },
      ],
    })
  );

  // === FIGURE 2.3 — SD2: BATCH SETUP, COST PLAN & APPROVAL (MODES P / T / A) ===
  file.addPage(
    buildUcPage({
      id: 'fig-2-3-uc-sd2',
      tabName: 'Figure 2.3 - Use Case SD2 Batch Setup',
      figNo: 'Figure 2.3',
      title: 'Use Case Diagram SD2 — Batch Setup, Cost Plan & Approval',
      subtitle: 'Batch modes P / T / A, locked Standard Cost, SKU offers, grading rule sets & platform parameters · UML 2.5',
      width: 1460,
      height: 840,
      boundaryX: 256,
      boundaryW: 888,
      boundaryTitle: 'CrabShare Platform [SD2 — Batch Setup & Approval (Modes P / T / A)]',
      leftActors: [
        { key: 'operator', name: 'Operator', sub: 'Farm Owner (Mode P)', x: 84, y: 288 },
      ],
      rightActors: [
        { key: 'admin', name: 'Platform Admin', sub: 'Approver & Modes T/A', human: true, x: 1272, y: 444 },
        { key: 'psp', name: 'Payment Provider', sub: 'Batch Account Opening', status: 'sandbox', x: 1200, y: 644 },
      ],
      useCases: [
        { key: 'uc07', code: 'UC07', name: 'Register Farm Boxes & Optional Layout', x: 344, y: 128, w: 280, h: 62 },
        { key: 'uc08', code: 'UC08', name: 'Create Batch, SKU Offers & Cost Plan', x: 344, y: 268, w: 280, h: 66 },
        { key: 'uc08a', code: 'UC08a', name: 'Define Milestones & Remuneration Tiers', x: 760, y: 148, w: 288, h: 62 },
        { key: 'uc08b', code: 'UC08b', name: 'View Seasonal Reference Price Range', x: 760, y: 248, w: 288, h: 62, status: 'planned' },
        { key: 'uc10', code: 'UC10', name: 'Request Revision, Reject or Cancel Batch', x: 344, y: 432, w: 296, h: 62 },
        { key: 'uc11', code: 'UC11', name: 'Configure Platform Params & Grade Rule Sets', x: 760, y: 444, w: 296, h: 62 },
        { key: 'uc09', code: 'UC09', name: 'Review & Approve Batch (Lock Cost & Rules)', x: 344, y: 624, w: 296, h: 66 },
      ],
      rels: [
        { type: 'assoc', from: 'operator', to: 'uc07', exitX: 1, exitY: 0.22, entryX: 0, entryY: 0.5 },
        { type: 'assoc', from: 'operator', to: 'uc08', exitX: 1, exitY: 0.48, entryX: 0, entryY: 0.5 },
        { type: 'assoc', from: 'operator', to: 'uc10', exitX: 1, exitY: 0.82, entryX: 0, entryY: 0.5 },
        { type: 'include', from: 'uc08', to: 'uc08a', exitX: 1, exitY: 0.25, entryX: 0, entryY: 0.5 },
        { type: 'extend', from: 'uc08b', to: 'uc08', status: 'planned', exitX: 0, exitY: 0.5, entryX: 1, entryY: 0.5 },
        // Admin right — clean paths without crossing any oval
        { type: 'assoc', from: 'uc08', to: 'admin', exitX: 0.92, exitY: 0.88, entryX: 0, entryY: 0.15 },
        { type: 'assoc', from: 'uc10', to: 'admin', exitX: 0.95, exitY: 0.25, entryX: 0, entryY: 0.35, points: [[720, 412], [1160, 412]] },
        { type: 'assoc', from: 'uc11', to: 'admin', exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.55 },
        { type: 'assoc', from: 'uc09', to: 'admin', exitX: 1, exitY: 0.32, entryX: 0, entryY: 0.85 },
        // PSP right at bottom aligned horizontally with UC09
        { type: 'assoc', from: 'uc09', to: 'psp', status: 'sandbox', exitX: 1, exitY: 0.68, entryX: 0, entryY: 0.5 },
      ],
    })
  );

  // === FIGURE 2.4 — SD3: FUNDRAISING & SEQUENTIAL CONTRACTS (MODE P) ===
  file.addPage(
    buildUcPage({
      id: 'fig-2-4-uc-sd3',
      tabName: 'Figure 2.4 - Use Case SD3 Funding',
      figNo: 'Figure 2.4',
      title: 'Use Case Diagram SD3 — Fundraising & Sequential Contracts',
      subtitle: 'Batch discovery, capital reservation, VietQR payment, parallel sequential signing (CT-2026-02) · UML 2.5',
      width: 1460,
      height: 820,
      boundaryX: 256,
      boundaryW: 888,
      boundaryTitle: 'CrabShare Platform [SD3 — Fundraising & Investment Contracts (Mode P)]',
      leftActors: [
        { key: 'investor', name: 'Investor', sub: 'Indiv. / Org', x: 84, y: 248 },
        { key: 'operator', name: 'Operator', sub: 'Farm Owner (Signer 1)', x: 84, y: 500 },
      ],
      rightActors: [
        { key: 'psp', name: 'Payment Provider', sub: 'VietQR & Webhook', status: 'sandbox', x: 1200, y: 224 },
        { key: 'sign', name: 'Digital Signature', sub: 'Viettel Signing', status: 'sandbox', x: 1200, y: 420 },
        { key: 'admin', name: 'Platform Admin', sub: 'Offline Upload / Close', human: true, x: 1272, y: 576 },
      ],
      useCases: [
        { key: 'uc12', code: 'UC12', name: 'Explore Open Batches & Published Terms', x: 344, y: 136, w: 276, h: 64 },
        { key: 'uc13', code: 'UC13', name: 'Commit Capital & Reserve Allocation', x: 344, y: 268, w: 276, h: 64 },
        { key: 'uc13a', code: 'UC13a', name: 'Acknowledge Investment Risk Disclosure', x: 760, y: 148, w: 288, h: 64 },
        { key: 'uc14', code: 'UC14', name: 'Pay Contribution via VietQR', x: 760, y: 268, w: 288, h: 64 },
        { key: 'uc15', code: 'UC15', name: 'Generate & Sign Contract (Operator → Investor)', x: 344, y: 448, w: 296, h: 68 },
        { key: 'uc15a', code: 'UC15a', name: 'Upload Offline-Signed Contract PDF', x: 760, y: 560, w: 288, h: 64 },
        { key: 'uc16', code: 'UC16', name: 'Monitor Portfolio & Capital Ledger', x: 344, y: 592, w: 276, h: 64 },
      ],
      rels: [
        { type: 'assoc', from: 'investor', to: 'uc12', exitX: 1, exitY: 0.2, entryX: 0, entryY: 0.5 },
        { type: 'assoc', from: 'investor', to: 'uc13', exitX: 1, exitY: 0.45, entryX: 0, entryY: 0.5 },
        { type: 'assoc', from: 'investor', to: 'uc15', exitX: 1, exitY: 0.7, entryX: 0, entryY: 0.35 },
        { type: 'assoc', from: 'investor', to: 'uc16', exitX: 1, exitY: 0.9, entryX: 0, entryY: 0.5 },
        { type: 'assoc', from: 'operator', to: 'uc15', exitX: 1, exitY: 0.45, entryX: 0, entryY: 0.68 },
        { type: 'include', from: 'uc13', to: 'uc13a', exitX: 1, exitY: 0.25, entryX: 0, entryY: 0.5 },
        { type: 'include', from: 'uc13', to: 'uc14', exitX: 1, exitY: 0.55, entryX: 0, entryY: 0.5 },
        { type: 'extend', from: 'uc15a', to: 'uc15', exitX: 0, exitY: 0.45, entryX: 1, entryY: 0.72 },
        { type: 'assoc', from: 'uc14', to: 'psp', status: 'sandbox', exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { type: 'assoc', from: 'uc15', to: 'sign', status: 'sandbox', exitX: 1, exitY: 0.45, entryX: 0, entryY: 0.5 },
        { type: 'assoc', from: 'uc15a', to: 'admin', exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
      ],
    })
  );

  // === FIGURE 2.5 — SD4: SOURCING, QC INCOMING, HOLDING, IOT & EVIDENCE ===
  file.addPage(
    buildUcPage({
      id: 'fig-2-5-uc-sd4',
      tabName: 'Figure 2.5 - Use Case SD4 Production',
      figNo: 'Figure 2.5',
      title: 'Use Case Diagram SD4 — Sourcing, QC Incoming, Holding, IoT & Evidence',
      subtitle: 'ProcurementOrder → GoodsReceipt → CrabUnit → Holding → Live Evidence, QC Site Visit & IoT Telemetry · UML 2.5',
      width: 1480,
      height: 880,
      boundaryX: 256,
      boundaryW: 904,
      boundaryTitle: 'CrabShare Platform [SD4 — Sourcing, Holding, IoT & Evidence Verification]',
      leftActors: [
        { key: 'operator', name: 'Operator', sub: 'Owner / Staff', x: 84, y: 204 },
        { key: 'qc', name: 'QC Inspector', sub: 'Random Pool', x: 84, y: 428 },
        { key: 'investor', name: 'Investor', sub: 'Observer', x: 84, y: 652 },
      ],
      rightActors: [
        { key: 'iot', name: 'IoT Sensors & Cams', sub: 'ESP32 / Rack Cam', status: 'system', x: 1220, y: 152 },
        { key: 'cloud', name: 'Cloudinary Storage', sub: 'Auth Proof Photos', status: 'system', x: 1220, y: 396 },
        { key: 'admin', name: 'Platform Admin', sub: 'incl. Evid. Reviewer', human: true, x: 1296, y: 616 },
      ],
      useCases: [
        { key: 'uc17', code: 'UC17', name: 'Create Procurement Order & Receive Supply Lot', x: 332, y: 120, w: 288, h: 60 },
        { key: 'uc18', code: 'UC18', name: 'Perform Incoming QC & Register Crab Units', x: 332, y: 208, w: 288, h: 60 },
        { key: 'uc19', code: 'UC19', name: 'Box Crabs, Record Events & Daily Care Logs', x: 332, y: 300, w: 288, h: 60 },
        { key: 'uc19a', code: 'UC19a', name: 'Restock Replacement Crab (Mortality)', x: 780, y: 296, w: 284, h: 56 },
        { key: 'uc20', code: 'UC20', name: 'Ingest IoT Water Readings & Box Images', x: 780, y: 140, w: 284, h: 60 },
        { key: 'uc20a', code: 'UC20a', name: 'Detect Crab Presence via ONNX YOLO', x: 780, y: 224, w: 284, h: 52, status: 'planned' },
        { key: 'uc21', code: 'UC21', name: 'Capture Live Evidence & Explain Flagged Proof', x: 332, y: 404, w: 288, h: 60 },
        { key: 'uc23', code: 'UC23', name: 'Submit Mid-Cycle QC Site Visit Report (GPS)', x: 332, y: 500, w: 288, h: 60 },
        { key: 'uc22', code: 'UC22', name: 'Review Flagged Evidence Set (Pass/Fail)', x: 780, y: 584, w: 284, h: 60 },
        { key: 'uc24', code: 'UC24', name: 'View Production Timeline & Manage Alerts', x: 332, y: 660, w: 288, h: 60 },
      ],
      rels: [
        { type: 'assoc', from: 'operator', to: 'uc17', exitX: 1, exitY: 0.2, entryX: 0, entryY: 0.5 },
        { type: 'assoc', from: 'operator', to: 'uc19', exitX: 1, exitY: 0.45, entryX: 0, entryY: 0.5 },
        { type: 'assoc', from: 'operator', to: 'uc21', exitX: 1, exitY: 0.72, entryX: 0, entryY: 0.5 },
        { type: 'assoc', from: 'operator', to: 'uc24', exitX: 1, exitY: 0.92, entryX: 0, entryY: 0.3 },
        { type: 'assoc', from: 'qc', to: 'uc18', exitX: 1, exitY: 0.25, entryX: 0, entryY: 0.5 },
        { type: 'assoc', from: 'qc', to: 'uc23', exitX: 1, exitY: 0.72, entryX: 0, entryY: 0.5 },
        { type: 'assoc', from: 'investor', to: 'uc24', exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.7 },
        { type: 'extend', from: 'uc19a', to: 'uc19', exitX: 0, exitY: 0.5, entryX: 1, entryY: 0.45 },
        { type: 'extend', from: 'uc20a', to: 'uc20', status: 'planned', exitX: 0.5, exitY: 0, entryX: 0.5, entryY: 1, offset: [56, 0] },
        { type: 'assoc', from: 'uc20', to: 'iot', exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        // Clean routes to Cloudinary (no crossing UC19a or UC22)
        { type: 'assoc', from: 'uc19', to: 'cloud', exitX: 0.92, exitY: 0.9, entryX: 0, entryY: 0.25, points: [[720, 380], [1160, 380]] },
        { type: 'assoc', from: 'uc21', to: 'cloud', exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { type: 'assoc', from: 'uc23', to: 'cloud', exitX: 1, exitY: 0.35, entryX: 0, entryY: 0.8 },
        // Clean routes to Admin
        { type: 'assoc', from: 'uc23', to: 'admin', exitX: 1, exitY: 0.72, entryX: 0, entryY: 0.2 },
        { type: 'assoc', from: 'uc22', to: 'admin', exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { type: 'assoc', from: 'uc24', to: 'admin', exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.85 },
      ],
    })
  );

  // === FIGURE 2.6 — SD5: GRADEAI GRADING, B2B PRE-ORDER, DELIVERY & SALES ===
  file.addPage(
    buildUcPage({
      id: 'fig-2-6-uc-sd5',
      tabName: 'Figure 2.6 - Use Case SD5 Grading & Sales',
      figNo: 'Figure 2.6',
      title: 'Use Case Diagram SD5 — GradeAI Grading, B2B Pre-Order & Delivery',
      subtitle: 'Raspberry Pi GradeAI station, T/SCFA 0014-2024 QC approval, SKU pre-orders, 2-weigh delivery, claims & trace QR · UML 2.5',
      width: 1480,
      height: 900,
      boundaryX: 256,
      boundaryW: 904,
      boundaryTitle: 'CrabShare Platform [SD5 — GradeAI Grading, B2B Pre-Order, Delivery & Direct Sales]',
      leftActors: [
        { key: 'operator', name: 'Operator', sub: 'Station & Dispatch', x: 84, y: 152 },
        { key: 'qc', name: 'QC Inspector', sub: '1st & 2nd Review', x: 84, y: 312 },
        { key: 'customer', name: 'Customer', sub: 'B2B Buyer / Investor', x: 84, y: 584 },
      ],
      rightActors: [
        { key: 'iot', name: 'GradeAI Station', sub: 'Pi Scale & Carapace AI', status: 'system', x: 1220, y: 132 },
        { key: 'cloud', name: 'Cloudinary Storage', sub: 'Grade & Claim Photos', status: 'system', x: 1220, y: 276 },
        { key: 'psp', name: 'Payment Provider', sub: 'Deposit & Balance QR', status: 'sandbox', x: 1220, y: 468 },
        { key: 'admin', name: 'Platform Admin', sub: 'Disputes & Modes T/A', human: true, x: 1296, y: 656 },
      ],
      useCases: [
        { key: 'uc25', code: 'UC25', name: 'Operate GradeAI Station & Measure Crabs', x: 332, y: 140, w: 288, h: 58 },
        { key: 'uc25a', code: 'UC25a', name: 'Configure Station Wi-Fi / Caliper Fallback', x: 780, y: 140, w: 288, h: 58 },
        { key: 'uc26', code: 'UC26', name: 'Approve, Hold, Reject or Revise Grade', x: 332, y: 248, w: 288, h: 58 },
        { key: 'uc26a', code: 'UC26a', name: 'Confirm Held Crab (Second QC Review)', x: 780, y: 216, w: 288, h: 56 },
        { key: 'uc27', code: 'UC27', name: 'Place B2B SKU Pre-Order & Split Tranches', x: 332, y: 392, w: 288, h: 58 },
        { key: 'uc28', code: 'UC28', name: 'Dispatch & Accept Shipment (2-Weigh)', x: 332, y: 484, w: 288, h: 58 },
        { key: 'uc29', code: 'UC29', name: 'Create Invoiced Sale & Final Offtake Order', x: 780, y: 540, w: 288, h: 58 },
        { key: 'uc30', code: 'UC30', name: 'Submit, Respond & Decide Claim / Return', x: 332, y: 620, w: 288, h: 58 },
        { key: 'uc31', code: 'UC31', name: 'Rate Order & Scan Delivery QR Trace', x: 332, y: 716, w: 288, h: 58 },
      ],
      rels: [
        // Operator (clean left-side routes + routed corridor to UC29)
        { type: 'assoc', from: 'operator', to: 'uc25', exitX: 1, exitY: 0.25, entryX: 0, entryY: 0.5 },
        { type: 'assoc', from: 'operator', to: 'uc28', exitX: 1, exitY: 0.58, entryX: 0, entryY: 0.35 },
        { type: 'assoc', from: 'operator', to: 'uc29', exitX: 1, exitY: 0.72, entryX: 0, entryY: 0.5, points: [[212, 196], [212, 352], [708, 352], [708, 568]] },
        { type: 'assoc', from: 'operator', to: 'uc30', exitX: 1, exitY: 0.9, entryX: 0, entryY: 0.3 },
        // QC
        { type: 'assoc', from: 'qc', to: 'uc26', exitX: 1, exitY: 0.45, entryX: 0, entryY: 0.5 },
        // Customer
        { type: 'assoc', from: 'customer', to: 'uc27', exitX: 1, exitY: 0.2, entryX: 0, entryY: 0.5 },
        { type: 'assoc', from: 'customer', to: 'uc28', exitX: 1, exitY: 0.4, entryX: 0, entryY: 0.68 },
        { type: 'assoc', from: 'customer', to: 'uc30', exitX: 1, exitY: 0.65, entryX: 0, entryY: 0.65 },
        { type: 'assoc', from: 'customer', to: 'uc31', exitX: 1, exitY: 0.88, entryX: 0, entryY: 0.5 },
        // Extends
        { type: 'extend', from: 'uc25a', to: 'uc25', exitX: 0, exitY: 0.5, entryX: 1, entryY: 0.5 },
        { type: 'extend', from: 'uc26a', to: 'uc26', exitX: 0, exitY: 0.5, entryX: 1, entryY: 0.35 },
        // Right side — zero oval transits
        { type: 'assoc', from: 'uc25', to: 'iot', exitX: 0.82, exitY: 0.08, entryX: 0, entryY: 0.22, points: [[568, 124], [1160, 124]] },
        { type: 'assoc', from: 'uc25a', to: 'iot', exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.62 },
        { type: 'assoc', from: 'uc26', to: 'cloud', exitX: 1, exitY: 0.72, entryX: 0, entryY: 0.45 },
        { type: 'assoc', from: 'uc30', to: 'cloud', exitX: 1, exitY: 0.28, entryX: 0, entryY: 0.82, points: [[740, 628], [740, 328], [1180, 328]] },
        { type: 'assoc', from: 'uc27', to: 'psp', status: 'sandbox', exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.25 },
        { type: 'assoc', from: 'uc28', to: 'psp', status: 'sandbox', exitX: 1, exitY: 0.45, entryX: 0, entryY: 0.55 },
        { type: 'assoc', from: 'uc29', to: 'psp', status: 'sandbox', exitX: 1, exitY: 0.3, entryX: 0, entryY: 0.82 },
        { type: 'assoc', from: 'uc29', to: 'admin', exitX: 1, exitY: 0.72, entryX: 0, entryY: 0.3 },
        { type: 'assoc', from: 'uc30', to: 'admin', exitX: 1, exitY: 0.65, entryX: 0, entryY: 0.75 },
      ],
    })
  );

  // === FIGURE 2.7 — SD6: DISBURSEMENT, COLLECTIVE VOTES, SETTLEMENT & OVERSIGHT ===
  file.addPage(
    buildUcPage({
      id: 'fig-2-7-uc-sd6',
      tabName: 'Figure 2.7 - Use Case SD6 Settlement',
      figNo: 'Figure 2.7',
      title: 'Use Case Diagram SD6 — Disbursement, Votes, Settlement & Oversight',
      subtitle: 'Milestone releases, capital-weighted collective votes, P/T/A settlement engine, reconciliation & audit · UML 2.5',
      width: 1460,
      height: 840,
      boundaryX: 256,
      boundaryW: 888,
      boundaryTitle: 'CrabShare Platform [SD6 — Disbursement, Collective Decisions, Settlement & Oversight]',
      leftActors: [
        { key: 'investor', name: 'Investor', sub: 'Weighted Voter', x: 84, y: 244 },
        { key: 'operator', name: 'Operator', sub: 'Farm Owner', x: 84, y: 528 },
      ],
      rightActors: [
        { key: 'psp', name: 'Payment Provider', sub: 'Disbursement & Payouts', status: 'sandbox', x: 1200, y: 164 },
        { key: 'admin', name: 'Platform Admin', sub: 'Settlement & Audit', human: true, x: 1272, y: 468 },
      ],
      useCases: [
        { key: 'uc32', code: 'UC32', name: 'Request & Release Milestone Disbursement', x: 344, y: 124, w: 292, h: 62 },
        { key: 'uc36', code: 'UC36', name: 'Approve Settlement & Send Payouts', x: 760, y: 204, w: 288, h: 62 },
        { key: 'uc33', code: 'UC33', name: 'Propose & Vote on Collective Decision', x: 344, y: 256, w: 292, h: 62 },
        { key: 'uc34', code: 'UC34', name: 'Calculate & Propose Settlement (P / T / A)', x: 760, y: 344, w: 288, h: 62 },
        { key: 'uc35', code: 'UC35', name: 'Review Settlement & Submit Feedback', x: 344, y: 444, w: 292, h: 62 },
        { key: 'uc37', code: 'UC37', name: 'Reconcile Payments & Unmatched Transfers', x: 760, y: 500, w: 288, h: 62 },
        { key: 'uc38', code: 'UC38', name: 'View Dashboards, Reports & Audit Log', x: 344, y: 624, w: 292, h: 62 },
      ],
      rels: [
        { type: 'assoc', from: 'investor', to: 'uc33', exitX: 1, exitY: 0.45, entryX: 0, entryY: 0.5 },
        { type: 'assoc', from: 'investor', to: 'uc35', exitX: 1, exitY: 0.8, entryX: 0, entryY: 0.35 },
        { type: 'assoc', from: 'operator', to: 'uc32', exitX: 1, exitY: 0.15, entryX: 0, entryY: 0.5 },
        { type: 'assoc', from: 'operator', to: 'uc35', exitX: 1, exitY: 0.45, entryX: 0, entryY: 0.68 },
        { type: 'assoc', from: 'operator', to: 'uc38', exitX: 1, exitY: 0.82, entryX: 0, entryY: 0.5 },
        // Include vertically between UC36 -> UC34 (crystal clear!)
        { type: 'include', from: 'uc36', to: 'uc34', exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0, offset: [44, 0] },
        // PSP right top
        { type: 'assoc', from: 'uc32', to: 'psp', status: 'sandbox', exitX: 1, exitY: 0.4, entryX: 0, entryY: 0.3 },
        { type: 'assoc', from: 'uc36', to: 'psp', status: 'sandbox', exitX: 1, exitY: 0.35, entryX: 0, entryY: 0.65 },
        { type: 'assoc', from: 'uc37', to: 'psp', status: 'sandbox', exitX: 0.92, exitY: 0.12, entryX: 0, entryY: 0.9, points: [[1112, 464], [1112, 224]] },
        // Admin right bottom — zero oval crossing!
        { type: 'assoc', from: 'uc32', to: 'admin', exitX: 0.9, exitY: 0.9, entryX: 0, entryY: 0.12, points: [[688, 192], [688, 304], [1160, 304]] },
        { type: 'assoc', from: 'uc33', to: 'admin', exitX: 1, exitY: 0.72, entryX: 0, entryY: 0.28, points: [[704, 300], [704, 424], [1160, 424]] },
        { type: 'assoc', from: 'uc36', to: 'admin', exitX: 1, exitY: 0.7, entryX: 0, entryY: 0.36 },
        { type: 'assoc', from: 'uc34', to: 'admin', exitX: 1, exitY: 0.55, entryX: 0, entryY: 0.48 },
        { type: 'assoc', from: 'uc35', to: 'admin', exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.62, points: [[720, 475], [720, 456], [1160, 456]] },
        { type: 'assoc', from: 'uc37', to: 'admin', exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.75 },
        { type: 'assoc', from: 'uc38', to: 'admin', exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.9 },
      ],
    })
  );

  return file;
}

if (require.main === module) {
  const driveOut = path.resolve('D:/crabshare-work/CrabShare_Diagrams_v4_Drive/01_SRS_Report3/CrabShare_Use_Case_Diagrams.drawio');
  const file = buildAllUseCases();
  const errs = file.writeTo(driveOut);
  console.log(`Generated (${file.pages.length} pages): ${driveOut}`);
  if (errs.length) {
    console.error('VALIDATION ERRORS:\n' + errs.join('\n'));
    process.exit(1);
  } else {
    console.log('Geometry & bounds validation: PASSED (0 errors)');
  }
}

module.exports = { buildAllUseCases };
