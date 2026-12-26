'use strict';
/**
 * CrabShare State Machine Diagrams (v4.0 — Pure Monochrome · UML 2.5 · 100% English)
 * 12 trang (Report 4 — SDD §3.1):
 *  - Khắc phục 100% lỗi Final State bộ cũ: mọi Final State dùng chuẩn UML 2.5 bullseye (◉)
 *  - Khớp 100% CHECK constraints & Service transitions trên main@fc6e356 (V001–V033)
 *  - Figures 4.8 .. 4.19
 */

const path = require('path');
const {
  COLOR,
  STYLES,
  DiagramPage,
  DrawioFile,
} = require('./lib');

function addTrans(page, src, dst, label, opts = {}) {
  const st = STYLES.edge({
    straight: opts.straight ?? false,
    dashed: opts.dashed ?? false,
    endArrow: 'open',
    endFill: 0,
    endSize: 8,
    strokeWidth: opts.bold ? 1.7 : 1.2,
    fontSize: 10,
    exitX: opts.exitX,
    exitY: opts.exitY,
    entryX: opts.entryX,
    entryY: opts.entryY,
  });
  page.edge(src, dst, st, {
    label,
    rawHtml: false,
    points: opts.points,
    offset: opts.offset ?? [0, -9],
    relX: opts.relX,
    relY: opts.relY,
  });
}

function buildAllStateMachines() {
  const file = new DrawioFile();

  // =========================================================================
  // FIGURE 4.8 — STATE MACHINE: COMMERCIAL BATCH (batch.status — 14 active states, P/T/A)
  // =========================================================================
  {
    const p = new DiagramPage('fig-4-8-sm-batch', 'Figure 4.8 - State Machine Batch', 1600, 880);
    p.addHeader(
      'Figure 4.8',
      'State Machine — CommercialBatch (batch.status · Modes P / T / A)',
      'CHECK constraint (V001 + V018 + V025) & BatchService / FundingCloseService / SettlementReadinessService · UML 2.5'
    );

    // Phase zones (Lifecycle Phase Map pattern from diagramdesign.dev!)
    p.vertex('PHASE 1 · SETUP & APPROVAL', STYLES.zone(), 24, 80, 456, 356, { key: 'z_p1', layer: 'zones', rawHtml: false, trackBox: false });
    p.vertex('PHASE 2 · FUNDING (P) & SOURCING', STYLES.zone(), 500, 80, 504, 356, { key: 'z_p2', layer: 'zones', rawHtml: false, trackBox: false });
    p.vertex('PHASE 3 · HOLDING, GRADING & SELLING', STYLES.zone(), 1024, 80, 552, 356, { key: 'z_p3', layer: 'zones', rawHtml: false, trackBox: false });
    p.vertex('RECOVERY / EARLY EXIT & SETTLEMENT CLOSURE', STYLES.zone(), 24, 456, 1552, 320, { key: 'z_p4', layer: 'zones', rawHtml: false, trackBox: false });

    // Phase 1
    p.addInitialState('init', 44, 184);
    p.addState('draft', 'Draft', 'Edit terms, offers, CostPlan', 92, 166, 144, 52);
    p.addState('pending', 'PendingApproval', 'Submitted to Admin', 312, 166, 148, 52);
    p.addState('needs_rev', 'NeedsRevision', 'Admin revision notes', 92, 296, 144, 52);
    p.addState('rejected', 'Rejected', 'Terminal (immutable)', 312, 296, 148, 52, { terminal: true });
    p.addFinalState('fin_rej', 374, 380);

    // Phase 2
    p.addState('funding', 'Funding', 'Mode P only · Cost locked', 532, 164, 156, 56, { focal: true });
    p.addState('sourcing', 'Sourcing', 'PO → GoodsReceipt → QC', 820, 164, 164, 56);
    p.addState('cancelled', 'Cancelled', 'BR v1.5: NotOpened · 100% refund', 520, 300, 188, 52, { terminal: true });
    p.addFinalState('fin_can', 602, 380);

    // Phase 3
    p.addState('inprod', 'InProduction', 'HasHolding=true · 1st crab boxed', 1072, 144, 184, 52);
    p.addState('harvest', 'Harvesting', 'StartHarvest · GradeAI sessions', 1364, 144, 188, 52);
    p.addState('selling', 'Selling', '1st crab Approved · Delivery', 1364, 308, 188, 56, { focal: true });

    // Phase 4: Liquidation & Settlement
    p.addState('liq', 'Liquidating', 'EarlyLiquidation vote passed\nStops unreleased tranches', 180, 548, 232, 60);
    p.addState('await_set', 'AwaitingSettlement', '6 readiness gates met (BR-183)\nSettlementReadinessJob', 564, 548, 236, 60);
    p.addState('settling', 'Settling', 'Settlement calculated / proposed\n7-day feedback & approval', 968, 548, 236, 60);
    p.addState('closed', 'Closed', 'All payouts Succeeded', 1364, 552, 152, 52, { terminal: true });
    p.addFinalState('fin_closed', 1428, 652);

    // Phase 1 transitions (corridor x=236..312 kept clean, zero box crossing)
    addTrans(p, 'init', 'draft', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'draft', 'pending', 'submit', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'pending', 'needs_rev', 'requestRevision', { exitX: 0, exitY: 0.82, entryX: 1, entryY: 0.5, points: [[276, 209], [276, 322]], offset: [0, 12] });
    addTrans(p, 'needs_rev', 'draft', 'edit', { straight: true, exitX: 0.28, exitY: 0, entryX: 0.28, entryY: 1, offset: [-16, 0] });
    addTrans(p, 'needs_rev', 'pending', 'resubmit', { exitX: 0.72, exitY: 0, entryX: 0.22, entryY: 1, points: [[196, 252], [344, 252]], offset: [0, -10] });
    addTrans(p, 'pending', 'rejected', 'reject', { straight: true, exitX: 0.68, exitY: 1, entryX: 0.68, entryY: 0, offset: [18, 0] });
    addTrans(p, 'rejected', 'fin_rej', '', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });

    // Phase 1 -> Phase 2 (approve [T/A] routed below zone headers at y=132)
    addTrans(p, 'pending', 'funding', 'approve [P]', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5, offset: [0, -12] });
    addTrans(p, 'pending', 'sourcing', 'approve [Mode T / A]', { exitX: 0.85, exitY: 0, entryX: 0.5, entryY: 0, points: [[438, 132], [902, 132]], offset: [0, -10] });

    // Phase 2 transitions
    addTrans(p, 'funding', 'sourcing', 'close [cap & pre% ok]', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5, offset: [0, -12] });
    addTrans(p, 'funding', 'cancelled', 'deadline failed / cancel', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.48, entryY: 0, offset: [0, 0] });
    addTrans(p, 'cancelled', 'fin_can', '', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });

    // Phase 2 -> Phase 3
    addTrans(p, 'sourcing', 'inprod', '1st box [hold]', { straight: true, exitX: 1, exitY: 0.35, entryX: 0, entryY: 0.5, offset: [0, -14] });
    addTrans(p, 'inprod', 'harvest', 'startHarvest', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5, offset: [0, -10] });
    addTrans(p, 'harvest', 'selling', '1st crab Approved', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });
    addTrans(p, 'sourcing', 'selling', '1st crab Approved [!HasHolding]', { exitX: 0.5, exitY: 1, entryX: 0, entryY: 0.5, points: [[902, 336]], offset: [0, -10] });

    // Phase 3 -> Phase 4 (Liquidation & Settlement — routed below Phase 4 title band y=456..482)
    addTrans(p, 'inprod', 'liq', 'EarlyLiquidation vote passed (from Sourcing / InProd / Harvest / Selling)', { exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0, points: [[1164, 502], [296, 502]], offset: [0, -10] });
    addTrans(p, 'liq', 'await_set', '6 readiness gates met', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5, offset: [0, -12] });
    addTrans(p, 'selling', 'await_set', '6 readiness gates met', { exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0, points: [[1458, 520], [682, 520]], offset: [0, -10] });
    addTrans(p, 'await_set', 'settling', 'createSettlement (Admin)', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5, offset: [0, -12] });
    addTrans(p, 'settling', 'closed', 'all payouts Succeeded', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5, offset: [0, -12] });
    addTrans(p, 'closed', 'fin_closed', '', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });

    p.addBottomChrome(
      `<b>UML 2.5 Notation:</b> <b>●</b> = Initial State · <b>◉</b> = Final State (bullseye) · <b>Black box</b> = Key milestone states · ` +
        `Legacy DB CHECK values <code>Stocked</code> and <code>Settlement</code> (V001) are retained for old rows only and not written by v1.5 code.`
    );
    file.addPage(p);
  }

  // =========================================================================
  // FIGURE 4.9 — STATE MACHINE: CAPITAL CONTRIBUTION & BATCH ACCOUNT
  // =========================================================================
  {
    const p = new DiagramPage('fig-4-9-sm-contrib', 'Figure 4.9 - State Machine Contribution', 1420, 740);
    p.addHeader(
      'Figure 4.9',
      'State Machines — CapitalContribution & BatchAccount',
      'FundingService, FundingCloseService, PaymentWebhookService · V001 · UML 2.5'
    );

    p.vertex('CAPITAL CONTRIBUTION (contribution.status)', STYLES.zone(), 24, 84, 1372, 316, { key: 'z1', layer: 'zones', rawHtml: false, trackBox: false });
    p.vertex('BATCH ACCOUNT (batch_account.status)', STYLES.zone(), 24, 420, 1372, 224, { key: 'z2', layer: 'zones', rawHtml: false, trackBox: false });

    // Contribution
    p.addInitialState('c_init', 56, 178);
    p.addState('c_res', 'Reserved', 'Hold TTL = min(15m, deadline)', 124, 160, 204, 52);
    p.addState('c_conf', 'Confirmed', 'Webhook matched VietQR', 504, 160, 188, 52, { focal: true });
    p.addState('c_exp', 'Expired', 'Hold expired or investor cancel', 148, 304, 184, 52, { terminal: true });
    p.addState('c_ref', 'Refunded', 'Batch Cancelled / odd capital', 504, 304, 192, 52, { terminal: true });
    p.addFinalState('c_fin1', 404, 318);
    p.addFinalState('c_fin2', 784, 318);
    p.addFinalState('c_fin3', 784, 174);

    addTrans(p, 'c_init', 'c_res', 'reserve', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'c_res', 'c_conf', 'webhook [Matched & amount ok]', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'c_res', 'c_exp', 'expire job / cancel', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.45, entryY: 0 });
    addTrans(p, 'c_conf', 'c_ref', 'batch Cancelled (100% refund)', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });
    addTrans(p, 'c_conf', 'c_fin3', 'locked into CapitalShare', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'c_exp', 'c_fin1', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'c_ref', 'c_fin2', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });

    // BatchAccount
    p.addInitialState('b_init', 56, 514);
    p.addState('b_req', 'Requested', 'Provision requested', 124, 496, 176, 52);
    p.addState('b_open', 'Open', 'Virtual account active (SBX...)', 420, 496, 208, 52, { focal: true });
    p.addState('b_froz', 'Frozen', 'DB CHECK (not written by code)', 744, 496, 204, 52, { legacy: true });
    p.addState('b_cls', 'Closed', 'Batch settled & reconciled', 1068, 496, 180, 52, { terminal: true });
    p.addFinalState('b_fin', 1320, 510);

    addTrans(p, 'b_init', 'b_req', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'b_req', 'b_open', 'approveBatch / open', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'b_open', 'b_froz', 'freeze (manual)', { dashed: true, straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'b_open', 'b_cls', 'closeBatch', { exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 1, points: [[524, 592], [1158, 592]] });
    addTrans(p, 'b_froz', 'b_cls', 'close', { dashed: true, straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'b_cls', 'b_fin', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });

    p.addBottomChrome(
      `<b>Notes:</b> Odd capital not forming 1 whole funded crab is partially refunded on funding close while keeping the contribution <code>Confirmed</code>. ` +
        `Dashed state <code>Frozen</code> exists in SQL CHECK constraint but is not actively transitioned by current API code.`
    );
    file.addPage(p);
  }

  // =========================================================================
  // FIGURE 4.10 — STATE MACHINE: INVESTMENT CONTRACT (CT-2026-02 SEQUENTIAL SIGNING)
  // =========================================================================
  {
    const p = new DiagramPage('fig-4-10-sm-contract', 'Figure 4.10 - State Machine Contract', 1380, 680);
    p.addHeader(
      'Figure 4.10',
      'State Machine — InvestmentContract (investment_contract.status)',
      'ContractService · Template CT-2026-02 (V026) · Enforced Sequential Signing (Operator Order 1 → Investor Order 2) · UML 2.5'
    );

    p.addInitialState('init', 56, 206);
    p.addState('draft', 'Draft', 'PDF rendered · DraftHash saved', 136, 184, 212, 60);
    p.addState('op_sig', 'OperatorSigned', 'Order 1: Farm Owner signed (H1)', 480, 184, 224, 60);
    p.addState('full', 'FullySigned', 'Order 2: Investor signed (H2)\nOR Admin OfflineUpload', 844, 184, 240, 64, { focal: true });
    p.addFinalState('fin_full', 1172, 204);

    p.addState('void', 'Void', 'Contribution Expired or\nBatch Cancelled', 480, 404, 224, 60, { terminal: true });
    p.addFinalState('fin_void', 792, 422);

    addTrans(p, 'init', 'draft', 'generate (CT-2026-02)', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'draft', 'op_sig', 'sign [role = Owner, order = 1]', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'op_sig', 'full', 'sign [role = Investor, order = 2]', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'draft', 'full', 'uploadOffline (Admin)', { exitX: 0.5, exitY: 0, entryX: 0.5, entryY: 0, points: [[242, 124], [964, 124]] });
    addTrans(p, 'draft', 'void', 'ContractVoiding.VoidUnsigned', { exitX: 0.5, exitY: 1, entryX: 0, entryY: 0.5, points: [[242, 434]] });
    addTrans(p, 'op_sig', 'void', 'ContractVoiding.VoidUnsigned', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });
    addTrans(p, 'full', 'fin_full', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'void', 'fin_void', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });

    p.addBottomChrome(
      `<b>Signing Invariant:</b> Signing out of order (Investor before Operator) is rejected with HTTP <code>422 contract.wrong_signing_order</code>. ` +
        `Signing runs in parallel with VietQR payment during the funding window.`
    );
    file.addPage(p);
  }

  // =========================================================================
  // FIGURE 4.11 — STATE MACHINE: DISBURSEMENT TRANCHE (V001 + V019 + V025)
  // =========================================================================
  {
    const p = new DiagramPage('fig-4-11-sm-tranche', 'Figure 4.11 - State Machine Disbursement', 1420, 720);
    p.addHeader(
      'Figure 4.11',
      'State Machine — DisbursementTranche (disbursement_tranche.status)',
      'DisbursementService · Evidence Gates: Receipt (intake+box proofs), MidCycle (care+7d photo+QC SiteVisit ≤2km), Settlement · V025'
    );

    p.addInitialState('init', 56, 206);
    p.addState('planned', 'Planned', 'Created at FundingClose (% share)', 128, 184, 212, 60);
    p.addState('req', 'Requested', 'Operator requested · Gate verified', 476, 184, 224, 60);
    p.addState('rel', 'Released', 'PaymentInstruction (Disbursement)', 848, 184, 232, 60, { focal: true });
    p.addFinalState('fin_rel', 1172, 202);

    p.addState('explain', 'NeedsExplanation', 'Admin queries · 72h SLA', 476, 368, 224, 56);
    p.addState('blocked', 'Blocked', 'Admin blocks payout', 848, 368, 196, 56, { terminal: true });
    p.addState('stopped', 'Stopped', 'EarlyLiquidation passed (V025)', 128, 464, 224, 56, { terminal: true });
    p.addFinalState('fin_blk', 1128, 384);
    p.addFinalState('fin_stp', 428, 480);

    addTrans(p, 'init', 'planned', 'fundingClose (Mode P)', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'planned', 'req', 'request [evidence gate ok]', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'req', 'rel', 'release (Admin)', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'req', 'explain', 'needExplanation (Admin)', { straight: true, exitX: 0.35, exitY: 1, entryX: 0.35, entryY: 0 });
    addTrans(p, 'explain', 'req', 'resubmit / explain', { straight: true, exitX: 0.7, exitY: 0, entryX: 0.7, entryY: 1 });
    addTrans(p, 'explain', 'blocked', 'block (Admin)', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'req', 'blocked', 'block (Admin)', { exitX: 0.9, exitY: 1, entryX: 0.5, entryY: 0, points: [[676, 304], [946, 304]] });
    addTrans(p, 'planned', 'stopped', 'EarlyLiquidation passed', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });
    addTrans(p, 'req', 'stopped', 'EarlyLiquidation', { exitX: 0.15, exitY: 1, entryX: 0.85, entryY: 0, points: [[508, 320], [318, 320]] });
    addTrans(p, 'rel', 'fin_rel', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'blocked', 'fin_blk', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'stopped', 'fin_stp', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });

    p.addBottomChrome(
      `<b>Note:</b> Settlement milestone (final tranche) is never requested individually — it is reconciled automatically on Settlement approval. ` +
        `BR v1.5 calls this entity <code>DisbursementMilestone</code> (<code>Pending/Ready/Approved/Paid/Withheld</code>).`
    );
    file.addPage(p);
  }

  // =========================================================================
  // FIGURE 4.12 — STATE MACHINES: PROCUREMENT ORDER & GOODS RECEIPT (V021)
  // =========================================================================
  {
    const p = new DiagramPage('fig-4-12-sm-sourcing', 'Figure 4.12 - State Machine Sourcing', 1400, 700);
    p.addHeader(
      'Figure 4.12',
      'State Machines — ProcurementOrder & GoodsReceipt (Sourcing)',
      'SourcingService (V021) · Random QC Inspector incoming check · Quantity cap ≤ FundedQuantity + MaxRestock · UML 2.5'
    );

    p.vertex('PROCUREMENT ORDER (procurement_order.status)', STYLES.zone(), 24, 84, 1352, 268, { key: 'z1', layer: 'zones', rawHtml: false, trackBox: false });
    p.vertex('GOODS RECEIPT (goods_receipt.status)', STYLES.zone(), 24, 376, 1352, 224, { key: 'z2', layer: 'zones', rawHtml: false, trackBox: false });

    // PO
    p.addInitialState('po_i', 56, 174);
    p.addState('po_ord', 'Ordered', 'Verified Supplier · qty capped', 128, 156, 204, 52);
    p.addState('po_part', 'PartiallyReceived', 'Accepted < ordered qty', 468, 156, 204, 52);
    p.addState('po_rec', 'Received', 'Accepted ≥ ordered qty', 808, 156, 192, 52, { focal: true });
    p.addFinalState('po_f1', 1092, 170);
    p.addState('po_can', 'Cancelled', 'No completed receipts', 468, 272, 204, 52, { terminal: true });
    p.addFinalState('po_f2', 760, 286);

    addTrans(p, 'po_i', 'po_ord', 'createPO', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'po_ord', 'po_part', 'receipt Completed [partial]', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'po_part', 'po_rec', 'receipt Completed [full]', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'po_ord', 'po_rec', 'receipt Completed [full]', { exitX: 0.5, exitY: 0, entryX: 0.5, entryY: 0, points: [[230, 120], [904, 120]] });
    addTrans(p, 'po_ord', 'po_can', 'cancel', { exitX: 0.5, exitY: 1, entryX: 0, entryY: 0.5, points: [[230, 298]] });
    addTrans(p, 'po_rec', 'po_f1', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'po_can', 'po_f2', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });

    // GoodsReceipt
    p.addInitialState('gr_i', 56, 466);
    p.addState('gr_ins', 'Inspecting', 'Random QcInspector assigned\nPer-crab intake → CrabUnit', 132, 444, 240, 60);
    p.addState('gr_cmp', 'Completed', 'All crabs inspected · Updates PO', 540, 444, 232, 60, { focal: true });
    p.addState('gr_can', 'Cancelled', 'Cancelled before completion', 540, 524, 232, 48, { terminal: true });
    p.addFinalState('gr_f1', 864, 462);
    p.addFinalState('gr_f2', 864, 536);

    addTrans(p, 'gr_i', 'gr_ins', 'createReceipt', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'gr_ins', 'gr_cmp', 'complete (QC Inspector)', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'gr_ins', 'gr_can', 'cancel', { exitX: 0.5, exitY: 1, entryX: 0, entryY: 0.5, points: [[252, 548]] });
    addTrans(p, 'gr_cmp', 'gr_f1', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'gr_can', 'gr_f2', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });

    p.addBottomChrome(
      `<b>Incoming QC Rule:</b> Accepted crabs create <code>dbo.crab_unit</code> (<code>InventoryStatus = Received</code>) + append-only <code>dbo.inventory_event</code>. Rejected crabs never enter inventory.`
    );
    file.addPage(p);
  }

  // =========================================================================
  // FIGURE 4.13 — STATE MACHINE: CRAB UNIT (crab_unit.inventory_status — 10 states)
  // =========================================================================
  {
    const p = new DiagramPage('fig-4-13-sm-crabunit', 'Figure 4.13 - State Machine CrabUnit', 1500, 780);
    p.addHeader(
      'Figure 4.13',
      'State Machine — CrabUnit (crab_unit.inventory_status · 10 States)',
      'SourcingService · HoldingService · GradingService · AllocationService · DeliveryService · DirectSaleService (V021–V028) · UML 2.5'
    );

    // Main happy path row
    p.addInitialState('i', 36, 174);
    p.addState('rec', 'Received', 'Passed incoming QC', 88, 156, 148, 52);
    p.addState('hold', 'Holding', 'BoxAssignment active', 316, 156, 156, 52);
    p.addState('grd', 'Graded', 'QC Approved grade', 564, 156, 156, 52, { focal: true });
    p.addState('alloc', 'Allocated', 'Assigned to tranche', 812, 156, 156, 52);
    p.addState('ship', 'Shipped', 'Weigh-1 dispatched', 1056, 156, 148, 52);
    p.addState('deliv', 'Delivered', 'Weigh-2 accepted', 1280, 156, 148, 52, { terminal: true });
    p.addFinalState('f_del', 1342, 260);

    // Lower branches
    p.addState('dead', 'Dead', 'Mortality proof photo\n(Mass mortality check)', 304, 384, 180, 56, { terminal: true });
    p.addFinalState('f_dead', 382, 492);

    p.addState('dest', 'Destroyed', 'QC Rejected (dead/unsafe)\nForbidden to sell', 548, 384, 188, 56, { terminal: true });
    p.addFinalState('f_dest', 630, 492);

    p.addState('ret', 'Returned', 'Refused on weigh-2\n(Eligible for resale)', 1044, 384, 172, 56);

    p.addState('sold', 'Sold', 'InvoicedSale / FinalOrder\nPaid & completed', 804, 540, 184, 56, { terminal: true });
    p.addFinalState('f_sold', 1068, 556);

    // Transitions
    addTrans(p, 'i', 'rec', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'rec', 'hold', 'box [HasHolding]', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'rec', 'grd', 'approveGrade [!HasHolding]', { exitX: 0.5, exitY: 0, entryX: 0.5, entryY: 0, points: [[162, 108], [642, 108]] });
    addTrans(p, 'hold', 'grd', 'approveGrade', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'grd', 'alloc', 'autoAllocate', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'alloc', 'grd', 'release (forfeit/revise)', { exitX: 0.5, exitY: 0, entryX: 0.75, entryY: 0, points: [[890, 112], [680, 112]] });
    addTrans(p, 'alloc', 'ship', 'dispatch', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'ship', 'deliv', 'confirmAccept', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'deliv', 'f_del', '', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });

    // Terminal / alternate branches
    addTrans(p, 'hold', 'dead', 'reportDied + photo', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });
    addTrans(p, 'dead', 'f_dead', '', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });
    addTrans(p, 'hold', 'dest', 'QC reject', { exitX: 0.75, exitY: 1, entryX: 0.3, entryY: 0, points: [[432, 300], [604, 300]] });
    addTrans(p, 'grd', 'dest', 'QC reject / revise', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });
    addTrans(p, 'dest', 'f_dest', '', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });
    addTrans(p, 'ship', 'ret', 'reject at receipt', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });
    addTrans(p, 'grd', 'sold', 'directSale / finalOrder paid', { exitX: 0.85, exitY: 1, entryX: 0.25, entryY: 0, points: [[696, 304], [850, 304]] });
    addTrans(p, 'ret', 'sold', 'forfeitResale paid', { exitX: 0.35, exitY: 1, entryX: 0.75, entryY: 0, points: [[1104, 492], [942, 492]] });
    addTrans(p, 'sold', 'f_sold', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });

    p.addBottomChrome(
      `<b>Readiness Gate #1 (BR-183):</b> A batch can enter <code>AwaitingSettlement</code> only when every <code>CrabUnit</code> is in a terminal state (<code>Delivered</code>, <code>Sold</code>, <code>Dead</code>, or <code>Destroyed</code>). ` +
        `Every transition writes an append-only <code>dbo.inventory_event</code>.`
    );
    file.addPage(p);
  }

  // =========================================================================
  // FIGURE 4.14 — STATE MACHINES: MEASUREMENT SESSION & GRADE DECISION (V022–V023)
  // =========================================================================
  {
    const p = new DiagramPage('fig-4-14-sm-grading', 'Figure 4.14 - State Machine Grading', 1460, 780);
    p.addHeader(
      'Figure 4.14',
      'State Machines — MeasurementSession & GradeDecision (GradeAI + 2-Layer QC)',
      'MeasurementSessionService & GradingService (V022–V023) · AI never auto-approves · Downgrade-only QC · UML 2.5'
    );

    p.vertex('MEASUREMENT SESSION (measurement_session.status)', STYLES.zone(), 24, 80, 1412, 260, { key: 'z1', layer: 'zones', rawHtml: false, trackBox: false });
    p.vertex('GRADE DECISION (grade_decision.status · Versioned per CrabUnit)', STYLES.zone(), 24, 360, 1412, 320, { key: 'z2', layer: 'zones', rawHtml: false, trackBox: false });

    // MeasurementSession
    p.addInitialState('m_i', 52, 166);
    p.addState('m_open', 'Open', '1 active/station (Station/Manual)', 120, 148, 224, 52);
    p.addState('m_rec', 'Received', 'Pi ingest: doorClosed & Δ≤0.2g', 468, 148, 212, 52);
    p.addState('m_meas', 'Measured', 'AI/Caliper values saved → GradeDecision', 804, 148, 244, 52, { focal: true });
    p.addFinalState('m_f1', 1136, 162);
    p.addState('m_fail', 'Failed', 'Device / calibration error', 468, 260, 212, 48, { terminal: true });
    p.addState('m_can', 'Cancelled', 'Operator cancelled', 120, 260, 224, 48, { terminal: true });
    p.addFinalState('m_f2', 756, 272);
    p.addFinalState('m_f3', 400, 272);

    addTrans(p, 'm_i', 'm_open', 'open', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'm_open', 'm_rec', 'ingest (Pi)', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'm_rec', 'm_meas', 'process / CarapaceAI', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'm_open', 'm_meas', 'manualValues', { exitX: 0.5, exitY: 0, entryX: 0.5, entryY: 0, points: [[232, 114], [926, 114]] });
    addTrans(p, 'm_open', 'm_can', 'cancel', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });
    addTrans(p, 'm_rec', 'm_fail', 'error', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });
    addTrans(p, 'm_meas', 'm_f1', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'm_fail', 'm_f2', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'm_can', 'm_f3', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });

    // GradeDecision
    p.addInitialState('g_i', 52, 466);
    p.addState('g_dft', 'Draft', 'GradeEngine proposed\n(AI / Caliper ready)', 120, 444, 196, 60);
    p.addState('g_hold', 'Hold', 'LowConf / CaliperReq / NearThr /\nQC Hold → 2nd QC (≠ 1st QC)', 460, 444, 240, 60);
    p.addState('g_app', 'Approved', 'Final grade ≤ proposed\nTriggers auto-allocation', 844, 444, 212, 60, { focal: true });
    p.addState('g_sup', 'Superseded', 'Replaced by VersionNo+1\n(blocked if Claim open)', 1172, 444, 196, 60, { terminal: true });
    p.addState('g_rej', 'Rejected', 'Photo + reason required\nCrabUnit → Destroyed', 844, 588, 212, 56, { terminal: true });
    p.addFinalState('g_f1', 1144, 604);
    p.addFinalState('g_f2', 1396, 462);

    addTrans(p, 'g_i', 'g_dft', 'propose [no hold]', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'g_i', 'g_hold', 'propose [hold flag]', { exitX: 0.5, exitY: 0, entryX: 0.35, entryY: 0, points: [[60, 404], [544, 404]] });
    addTrans(p, 'g_dft', 'g_hold', 'hold (1st QC)', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'g_dft', 'g_app', 'approve (QC)', { exitX: 0.5, exitY: 1, entryX: 0.25, entryY: 1, points: [[218, 548], [896, 548]] });
    addTrans(p, 'g_hold', 'g_app', 'confirmHold → approve (2nd QC)', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'g_hold', 'g_rej', 'reject + photo', { exitX: 0.5, exitY: 1, entryX: 0, entryY: 0.5, points: [[580, 616]] });
    addTrans(p, 'g_app', 'g_sup', 'revise (new version)', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'g_rej', 'g_f1', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'g_sup', 'g_f2', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });

    p.addBottomChrome(
      `<b>Integrity Rules:</b> SQL filtered unique index ensures each station has ≤ 1 <code>Open</code> session and each <code>CrabUnit</code> has exactly 1 <code>is_current=1</code> GradeDecision. ` +
        `CHECK constraint enforces <code>second_qc_id &lt;&gt; held_by</code>.`
    );
    file.addPage(p);
  }

  // =========================================================================
  // FIGURE 4.15 — STATE MACHINES: EVIDENCE ASSET, CAPTURE REQUEST & ALERT
  // =========================================================================
  {
    const p = new DiagramPage('fig-4-15-sm-evidence', 'Figure 4.15 - State Machine Evidence Alert', 1420, 820);
    p.addHeader(
      'Figure 4.15',
      'State Machines — EvidenceAsset, CaptureRequest & Alert',
      'EvidenceService · EvidenceReviewService (conflict-isolated EvidenceReviewer) · AlertJob · V001 + V022 · UML 2.5'
    );

    p.vertex('EVIDENCE ASSET (evidence.review_status)', STYLES.zone(), 24, 80, 1372, 240, { key: 'z1', layer: 'zones', rawHtml: false, trackBox: false });
    p.vertex('CAPTURE REQUEST (capture_request.status)', STYLES.zone(), 24, 336, 1372, 180, { key: 'z2', layer: 'zones', rawHtml: false, trackBox: false });
    p.vertex('OPERATIONAL ALERT (alert.status)', STYLES.zone(), 24, 532, 1372, 196, { key: 'z3', layer: 'zones', rawHtml: false, trackBox: false });

    // Evidence
    p.addInitialState('e_i', 56, 162);
    p.addState('e_acc', 'Accepted', 'Low risk OR Verdict=Pass', 144, 144, 188, 52, { focal: true });
    p.addState('e_wat', 'Watch', 'Medium risk score', 448, 144, 176, 52);
    p.addState('e_flg', 'Flagged', 'Dup hash / high risk / NeedMore\nAwaiting explanation & review', 744, 140, 232, 60);
    p.addState('e_rej', 'Rejected', 'Verdict = Fail (Reviewer)', 1108, 144, 176, 52, { terminal: true });
    p.addFinalState('e_f', 1336, 158);

    addTrans(p, 'e_i', 'e_acc', 'upload [low risk]', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'e_i', 'e_flg', 'upload [flagged]', { exitX: 0.5, exitY: 0, entryX: 0.5, entryY: 0, points: [[64, 112], [860, 112]] });
    addTrans(p, 'e_wat', 'e_flg', 'escalate', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'e_flg', 'e_acc', 'verdict = Pass', { exitX: 0.35, exitY: 1, entryX: 0.5, entryY: 1, points: [[825, 268], [238, 268]] });
    addTrans(p, 'e_flg', 'e_rej', 'verdict = Fail', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'e_rej', 'e_f', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });

    // CaptureRequest
    p.addInitialState('cr_i', 56, 412);
    p.addState('cr_open', 'Open', 'Time-limited live shot', 144, 394, 212, 52);
    p.addState('cr_ful', 'Fulfilled', 'Live photo linked', 524, 376, 188, 48, { focal: true });
    p.addState('cr_exp', 'Expired', 'DueAt passed → Alert(EvidenceFlag)', 524, 444, 240, 48, { terminal: true });
    p.addFinalState('cr_f1', 836, 388);
    p.addFinalState('cr_f2', 836, 456);

    addTrans(p, 'cr_i', 'cr_open', 'issue', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'cr_open', 'cr_ful', 'capture in app', { exitX: 1, exitY: 0.35, entryX: 0, entryY: 0.5, points: [[420, 400]] });
    addTrans(p, 'cr_open', 'cr_exp', 'CaptureRequestWorker', { exitX: 1, exitY: 0.7, entryX: 0, entryY: 0.5, points: [[420, 468]] });
    addTrans(p, 'cr_ful', 'cr_f1', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'cr_exp', 'cr_f2', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });

    // Alert
    p.addInitialState('a_i', 56, 616);
    p.addState('a_open', 'Open', '9 alert types (incl. DeviceOffline)', 144, 598, 224, 52);
    p.addState('a_ack', 'Acknowledged', 'Operator acknowledged', 484, 576, 196, 48);
    p.addState('a_esc', 'Escalated', 'AckDeadline passed (AlertJob)', 484, 652, 220, 48);
    p.addState('a_res', 'Resolved', 'Admin resolved', 864, 610, 180, 52, { terminal: true });
    p.addFinalState('a_f', 1124, 624);

    addTrans(p, 'a_i', 'a_open', 'raise', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'a_open', 'a_ack', 'acknowledge', { exitX: 1, exitY: 0.35, entryX: 0, entryY: 0.5, points: [[420, 600]] });
    addTrans(p, 'a_open', 'a_esc', 'overdue SLA', { exitX: 1, exitY: 0.72, entryX: 0, entryY: 0.5, points: [[420, 676]] });
    addTrans(p, 'a_ack', 'a_res', 'resolve', { exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.35, points: [[768, 600], [768, 628]] });
    addTrans(p, 'a_esc', 'a_res', 'resolve', { exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.72, points: [[768, 676], [768, 648]] });
    addTrans(p, 'a_res', 'a_f', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });

    p.addBottomChrome(
      `<b>Conflict Isolation:</b> An <code>EvidenceReviewer</code> is barred from reviewing any batch in which they hold a <code>CapitalShare</code> or confirmed <code>Contribution</code>. Random daily capture requests default to <code>false</code> (BR-135).`
    );
    file.addPage(p);
  }

  // =========================================================================
  // FIGURE 4.16 — STATE MACHINE: SALES ORDER (B2B PRE-ORDER / INVOICED / FINAL)
  // =========================================================================
  {
    const p = new DiagramPage('fig-4-16-sm-order', 'Figure 4.16 - State Machine SalesOrder', 1500, 820);
    p.addHeader(
      'Figure 4.16',
      'State Machine — SalesOrder (B2B PreOrder, InvoicedSale & FinalOrder)',
      'PreorderService · PreorderHoldExpiryJob · DeliveryService · DeliveryJob · DirectSaleService (V020 + V024) · UML 2.5'
    );

    p.vertex('B2B PRE-ORDER (order_type = PreOrder)', STYLES.zone(), 24, 80, 1452, 464, { key: 'z1', layer: 'zones', rawHtml: false, trackBox: false });
    p.vertex('DIRECT INVOICED SALE & FINAL OFFTAKE ORDER (order_type = InvoicedSale | FinalOrder)', STYLES.zone(), 24, 560, 1452, 168, { key: 'z2', layer: 'zones', rawHtml: false, trackBox: false });

    // PreOrder
    p.addInitialState('o_i', 48, 174);
    p.addState('o_pdep', 'PendingDeposit', 'Hold 15m · VietQR deposit', 108, 156, 184, 52);
    p.addState('o_dep', 'Deposited', 'Mode P still Funding', 396, 156, 164, 52);
    p.addState('o_conf', 'Confirmed', 'Mode T/A or Batch opened', 672, 156, 172, 52, { focal: true });
    p.addState('o_delg', 'Delivering', '1st shipment Dispatched', 956, 156, 164, 52);
    p.addState('o_deld', 'Delivered', 'All tranches done · 72h claim', 1228, 156, 188, 52);

    p.addState('o_can', 'Cancelled', 'Hold expired / cancel unpaid', 108, 320, 184, 52, { terminal: true });
    p.addFinalState('o_fcan', 188, 424);

    p.addState('o_creq', 'CancelRequested', 'Deposit held until close', 396, 304, 180, 52);
    p.addState('o_ref', 'Refunded', 'Batch Cancelled → 100% back', 396, 444, 184, 52, { terminal: true });
    p.addFinalState('o_fref', 640, 458);

    p.addState('o_forf', 'Forfeited', 'Deposit kept → RevenueLine\nCrabs released for resale', 696, 368, 212, 56, { terminal: true });
    p.addFinalState('o_fforf', 972, 384);

    p.addState('o_comp', 'Completed', '72h passed & 0 open claims\nRevenueLine recorded', 1228, 368, 188, 56, { terminal: true });
    p.addFinalState('o_fcomp', 1310, 476);

    addTrans(p, 'o_i', 'o_pdep', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'o_pdep', 'o_dep', 'paid [Mode P]', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'o_pdep', 'o_conf', 'deposit paid [T/A or open]', { exitX: 0.5, exitY: 0, entryX: 0.5, entryY: 0, points: [[200, 114], [758, 114]] });
    addTrans(p, 'o_dep', 'o_conf', 'batch Opened', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'o_conf', 'o_delg', '1st dispatch', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'o_delg', 'o_deld', 'all tranches done', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'o_deld', 'o_comp', 'DeliveryJob [72h & 0 claims]', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });
    addTrans(p, 'o_comp', 'o_fcomp', '', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });

    addTrans(p, 'o_pdep', 'o_can', 'expiry / cancel', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });
    addTrans(p, 'o_can', 'o_fcan', '', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });
    addTrans(p, 'o_dep', 'o_creq', 'customer cancel', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.45, entryY: 0 });
    addTrans(p, 'o_creq', 'o_ref', 'batch Cancelled', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });
    addTrans(p, 'o_dep', 'o_ref', 'batch Cancelled', { exitX: 0.15, exitY: 1, entryX: 0, entryY: 0.5, points: [[344, 240], [344, 470]] });
    addTrans(p, 'o_creq', 'o_forf', 'batch Opened', { exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.35, points: [[632, 330], [632, 388]] });
    addTrans(p, 'o_conf', 'o_forf', 'cancel / refuse / balance overdue', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.35, entryY: 0 });
    addTrans(p, 'o_delg', 'o_forf', 'refuse / overdue', { exitX: 0.2, exitY: 1, entryX: 0.78, entryY: 0, points: [[988, 280], [860, 280]] });
    addTrans(p, 'o_ref', 'o_fref', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'o_forf', 'o_fforf', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });

    // DirectSale & FinalOrder
    p.addInitialState('d_i', 48, 636);
    p.addState('d_pp', 'PendingPayment', 'Invoice + VietQR issued', 120, 616, 224, 56);
    p.addState('d_cmp', 'Completed', 'Webhook paid · Crabs → Sold · RevenueLine', 524, 616, 288, 56, { focal: true });
    p.addState('d_can', 'Cancelled', 'Cancelled before payment', 964, 616, 212, 56, { terminal: true });
    p.addFinalState('d_f1', 864, 632);
    p.addFinalState('d_f2', 1244, 632);

    addTrans(p, 'd_i', 'd_pp', 'create', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'd_pp', 'd_cmp', 'DirectSalePaymentHandler', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'd_pp', 'd_can', 'cancel', { exitX: 0.5, exitY: 0, entryX: 0.5, entryY: 0, points: [[232, 588], [1070, 588]] });
    addTrans(p, 'd_cmp', 'd_f1', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'd_can', 'd_f2', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });

    p.addBottomChrome(
      `<b>Notes:</b> Retail states (<code>PendingPayment/Paid/Packed/Shipping</code>) remain in DB CHECK for legacy orders only. ` +
        `Max 1 non-cancelled <code>FinalOrder</code> per batch (SQL unique index <code>ux_sales_order_final_order</code>).`
    );
    file.addPage(p);
  }

  // =========================================================================
  // FIGURE 4.17 — STATE MACHINES: DELIVERY TRANCHE, SHIPMENT & ACCEPTANCE (V020 + V024)
  // =========================================================================
  {
    const p = new DiagramPage('fig-4-17-sm-delivery', 'Figure 4.17 - State Machine Delivery', 1440, 800);
    p.addHeader(
      'Figure 4.17',
      'State Machines — DeliveryTranche, Shipment (2-Weigh) & DeliveryAcceptance',
      'AllocationService · DeliveryService · PreorderBalanceHandler (V020 + V024) · UML 2.5'
    );

    p.vertex('DELIVERY TRANCHE (delivery_tranche.status)', STYLES.zone(), 24, 80, 1392, 240, { key: 'z1', layer: 'zones', rawHtml: false, trackBox: false });
    p.vertex('SHIPMENT (shipment.status · 1 active per tranche)', STYLES.zone(), 24, 340, 1392, 200, { key: 'z2', layer: 'zones', rawHtml: false, trackBox: false });
    p.vertex('DELIVERY ACCEPTANCE (delivery_acceptance.status)', STYLES.zone(), 24, 560, 1392, 148, { key: 'z3', layer: 'zones', rawHtml: false, trackBox: false });

    // Tranche
    p.addInitialState('t_i', 48, 166);
    p.addState('t_pl', 'Planned', 'DueDate set by buyer', 108, 148, 164, 52);
    p.addState('t_al', 'Allocated', 'Crabs assigned (incl. upgrade)', 360, 148, 196, 52);
    p.addState('t_di', 'Dispatched', 'Weigh-1 recorded', 648, 148, 168, 52);
    p.addState('t_ac', 'Accepted', 'Weigh-2 confirmed · Invoice', 908, 148, 184, 52);
    p.addState('t_co', 'Completed', 'Balance=0 or paid', 1180, 148, 152, 52, { focal: true });
    p.addFinalState('t_f1', 1368, 162);
    p.addState('t_ca', 'Cancelled', 'Order forfeited / cancelled', 360, 248, 196, 48, { terminal: true });
    p.addFinalState('t_f2', 648, 260);

    addTrans(p, 't_i', 't_pl', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 't_pl', 't_al', 'autoAllocate', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 't_al', 't_di', 'dispatch', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 't_di', 't_ac', 'confirmAccept', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 't_ac', 't_co', 'balance paid / 0', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 't_co', 't_f1', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 't_pl', 't_ca', 'cancel', { exitX: 0.5, exitY: 1, entryX: 0, entryY: 0.5, points: [[190, 272]] });
    addTrans(p, 't_al', 't_ca', 'forfeit', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });
    addTrans(p, 't_ca', 't_f2', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });

    // Shipment
    p.addInitialState('s_i', 48, 416);
    p.addState('s_sc', 'Scheduled', 'TraceCode QR issued (1st ship)', 108, 396, 208, 52);
    p.addState('s_di', 'Dispatched', 'Weigh-1 saved · Crabs Shipped', 432, 396, 208, 52);
    p.addState('s_ac', 'Accepted', 'Weigh-2 + Customer confirmed', 764, 396, 208, 52, { focal: true });
    p.addState('s_rf', 'Refused', 'Customer refused → Forfeited', 764, 472, 208, 48, { terminal: true });
    p.addState('s_ca', 'Cancelled', 'Cancelled pre-dispatch', 432, 472, 208, 48, { terminal: true });
    p.addFinalState('s_f1', 1056, 410);
    p.addFinalState('s_f2', 1056, 484);

    addTrans(p, 's_i', 's_sc', 'create', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 's_sc', 's_di', 'dispatch (weigh 1)', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 's_di', 's_ac', 'receipt + confirm', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 's_di', 's_rf', 'refuse', { exitX: 0.75, exitY: 1, entryX: 0, entryY: 0.5, points: [[588, 496]] });
    addTrans(p, 's_sc', 's_ca', 'cancel', { exitX: 0.5, exitY: 1, entryX: 0, entryY: 0.5, points: [[212, 496]] });
    addTrans(p, 's_ac', 's_f1', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 's_rf', 's_f2', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });

    // Acceptance
    p.addInitialState('a_i', 48, 626);
    p.addState('a_pe', 'Pending', 'RecordReceipt (weigh 2)', 124, 608, 212, 52);
    p.addState('a_co', 'Confirmed', 'GoodsValue − Deposit → Invoice', 488, 608, 240, 52, { focal: true });
    p.addState('a_rf', 'Refused', 'Triggers order Forfeit', 884, 608, 212, 52, { terminal: true });
    p.addFinalState('a_f1', 776, 622);
    p.addFinalState('a_f2', 1164, 622);

    addTrans(p, 'a_i', 'a_pe', 'weigh 2', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'a_pe', 'a_co', 'confirmAcceptance', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'a_pe', 'a_rf', 'refuseAcceptance', { exitX: 0.5, exitY: 0, entryX: 0.5, entryY: 0, points: [[230, 584], [990, 584]] });
    addTrans(p, 'a_co', 'a_f1', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'a_rf', 'a_f2', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });

    p.addBottomChrome(
      `<b>Two-Weigh Accounting:</b> Customer pays <code>AcceptedKg × LockedSkuPrice − DepositApplied</code>. Dead-on-arrival crabs are excluded from accepted weight and returned/zero-charged.`
    );
    file.addPage(p);
  }

  // =========================================================================
  // FIGURE 4.18 — STATE MACHINE: CLAIM (AFTER-SALES DISPUTE, V024)
  // =========================================================================
  {
    const p = new DiagramPage('fig-4-18-sm-claim', 'Figure 4.18 - State Machine Claim', 1420, 700);
    p.addHeader(
      'Figure 4.18',
      'State Machine — Claim (claim.status · 72h Return Window & 48h Operator SLA)',
      'ClaimService & DeliveryJob.EscalateOverdueAsync (V024 · BR-172..176) · UML 2.5'
    );

    p.addInitialState('init', 56, 270);
    p.addState('open', 'Open', 'Filed ≤72h + live photo\n48h Operator SLA', 128, 248, 196, 60);
    p.addState('op_acc', 'OperatorAccepted', 'Operator proposes refund', 464, 148, 204, 56);
    p.addState('op_rej', 'OperatorRejected', 'Operator disputes claim', 464, 348, 204, 56);
    p.addState('esc', 'Escalated', 'Customer disagrees OR\n48h SLA overdue (DeliveryJob)', 820, 248, 224, 60);
    p.addState('acc', 'Accepted', 'Refund instruction issued\nDeducted from RevenueLine', 1152, 148, 208, 60, { focal: true });
    p.addState('rej', 'Rejected', 'Claim closed · No refund', 1152, 348, 208, 56, { terminal: true });
    p.addFinalState('f1', 1244, 480);

    addTrans(p, 'init', 'open', 'submitClaim', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'open', 'op_acc', 'respond [accept]', { exitX: 0.75, exitY: 0, entryX: 0, entryY: 0.5, points: [[275, 176]] });
    addTrans(p, 'open', 'op_rej', 'respond [reject]', { exitX: 0.75, exitY: 1, entryX: 0, entryY: 0.5, points: [[275, 376]] });
    addTrans(p, 'open', 'esc', '48h SLA overdue (DeliveryJob)', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });

    addTrans(p, 'op_acc', 'acc', 'customerReply [agree]', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'op_acc', 'esc', 'customerReply [disagree]', { exitX: 0.85, exitY: 1, entryX: 0.3, entryY: 0, points: [[636, 224], [888, 224]] });
    addTrans(p, 'op_rej', 'rej', 'customerReply [agree]', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'op_rej', 'esc', 'customerReply [disagree]', { exitX: 0.85, exitY: 0, entryX: 0.3, entryY: 1, points: [[636, 332], [888, 332]] });

    addTrans(p, 'esc', 'acc', 'adminDecide [accept]', { exitX: 0.85, exitY: 0, entryX: 0, entryY: 0.75, points: [[1010, 193]] });
    addTrans(p, 'esc', 'rej', 'adminDecide [reject]', { exitX: 0.85, exitY: 1, entryX: 0, entryY: 0.25, points: [[1010, 362]] });

    addTrans(p, 'acc', 'f1', '', { exitX: 0.85, exitY: 1, entryX: 1, entryY: 0.5, points: [[1384, 208], [1384, 492]] });
    addTrans(p, 'rej', 'f1', '', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });

    p.addBottomChrome(
      `<b>Grading Lock (BR-157):</b> While a <code>Claim</code> is open on a shipment, revising any <code>GradeDecision</code> for crabs in that order is blocked. ` +
        `Max 1 claim per shipment.`
    );
    file.addPage(p);
  }

  // =========================================================================
  // FIGURE 4.19 — STATE MACHINES: SETTLEMENT, COLLECTIVE DECISION & KYC HANDOFF
  // =========================================================================
  {
    const p = new DiagramPage('fig-4-19-sm-settlement', 'Figure 4.19 - State Machine Settlement', 1460, 840);
    p.addHeader(
      'Figure 4.19',
      'State Machines — BatchSettlement, CollectiveDecision & KycHandoff (V025 + V033)',
      'SettlementService · SettlementReviewService · CollectiveDecisionService · KycHandoffService · UML 2.5'
    );

    p.vertex('BATCH SETTLEMENT (settlement.status · Modes P / T / A)', STYLES.zone(), 24, 80, 1412, 232, { key: 'z1', layer: 'zones', rawHtml: false, trackBox: false });
    p.vertex('COLLECTIVE DECISION (collective_decision.status · Mode P)', STYLES.zone(), 24, 332, 1412, 188, { key: 'z2', layer: 'zones', rawHtml: false, trackBox: false });
    p.vertex('QR KYC HANDOFF (kyc_handoff.status · V033 · 5-min TTL)', STYLES.zone(), 24, 540, 1412, 196, { key: 'z3', layer: 'zones', rawHtml: false, trackBox: false });

    // Settlement
    p.addInitialState('s_i', 48, 174);
    p.addState('s_dft', 'Draft', 'Calculated via SettlementEngine', 108, 156, 192, 52);
    p.addState('s_pro', 'Proposed', '7-day feedback window (P)', 388, 156, 184, 52);
    p.addState('s_dis', 'Disputed', 'Open investor feedback', 388, 244, 184, 48);
    p.addState('s_app', 'Approved', 'Immutable · Ledger reconciled\nPaymentInstructions created', 688, 152, 212, 60, { focal: true });
    p.addState('s_paid', 'PaidOut', 'All instructions Succeeded', 1004, 156, 180, 52);
    p.addState('s_cls', 'Closed', 'Batch → Closed', 1244, 156, 116, 52, { terminal: true });
    p.addFinalState('s_f', 1392, 170);

    addTrans(p, 's_i', 's_dft', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 's_dft', 's_pro', 'propose [P]', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 's_dft', 's_app', 'approve [Mode T]', { exitX: 0.5, exitY: 0, entryX: 0.4, entryY: 0, points: [[204, 124], [772, 124]] });
    addTrans(p, 's_pro', 's_dis', 'feedback', { straight: true, exitX: 0.3, exitY: 1, entryX: 0.3, entryY: 0 });
    addTrans(p, 's_dis', 's_pro', 'all answered', { straight: true, exitX: 0.72, exitY: 0, entryX: 0.72, entryY: 1 });
    addTrans(p, 's_pro', 's_app', 'approve [window ended]', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 's_app', 's_paid', 'sendPayouts', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 's_paid', 's_cls', 'finalize', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 's_cls', 's_f', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });

    // CollectiveDecision
    p.addInitialState('v_i', 48, 412);
    p.addState('v_op', 'Open', 'EarlyLiquidation / SurplusSale\nExcl. Operator & RelatedParty', 116, 390, 236, 56);
    p.addState('v_pa', 'Passed', 'Yes > 50% (early) OR Yes > No', 540, 368, 224, 48, { focal: true });
    p.addState('v_rj', 'Rejected', 'No ≥ 50% OR Yes ≤ No at close', 540, 444, 224, 48, { terminal: true });
    p.addState('v_ca', 'Cancelled', 'Cancelled by Admin', 924, 444, 180, 48, { terminal: true });
    p.addFinalState('v_f1', 844, 380);
    p.addFinalState('v_f_rj', 844, 456);
    p.addFinalState('v_f2', 1168, 456);

    addTrans(p, 'v_i', 'v_op', 'open', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'v_op', 'v_pa', 'pass threshold', { exitX: 1, exitY: 0.3, entryX: 0, entryY: 0.5, points: [[440, 392]] });
    addTrans(p, 'v_op', 'v_rj', 'reject / deadline', { exitX: 1, exitY: 0.72, entryX: 0, entryY: 0.5, points: [[440, 468]] });
    addTrans(p, 'v_op', 'v_ca', 'cancel [Admin]', { exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 1, points: [[234, 508], [1014, 508]] });
    addTrans(p, 'v_pa', 'v_f1', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'v_rj', 'v_f_rj', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'v_ca', 'v_f2', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });

    // KycHandoff (V033)
    p.addInitialState('k_i', 48, 628);
    p.addState('k_pe', 'Pending', 'Web generates 32B secret\nSHA-256 stored · 5-min TTL', 116, 604, 236, 60);
    p.addState('k_cl', 'Claimed', 'Atomic mobile claim\n(same UserId required)', 540, 580, 224, 52, { focal: true });
    p.addState('k_ca', 'Cancelled', 'Replaced by new QR or cancelled', 540, 656, 224, 48, { terminal: true });
    p.addState('k_ex', 'Expired', 'TTL > 5 min elapsed', 924, 656, 180, 48, { terminal: true });
    p.addFinalState('k_f1', 844, 594);
    p.addFinalState('k_f_ca', 844, 668);
    p.addFinalState('k_f2', 1168, 668);

    addTrans(p, 'k_i', 'k_pe', 'create', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'k_pe', 'k_cl', 'mobile claim [same user]', { exitX: 1, exitY: 0.3, entryX: 0, entryY: 0.5, points: [[440, 606]] });
    addTrans(p, 'k_pe', 'k_ca', 'cancel / regenerate', { exitX: 1, exitY: 0.75, entryX: 0, entryY: 0.5, points: [[440, 680]] });
    addTrans(p, 'k_pe', 'k_ex', '5m timeout', { exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 1, points: [[234, 720], [1014, 720]] });
    addTrans(p, 'k_cl', 'k_f1', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'k_ca', 'k_f_ca', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addTrans(p, 'k_ex', 'k_f2', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });

    p.addBottomChrome(
      `<b>Financial Conservation (BR-199):</b> Settlement approval enforces <code>Σ InvestorPayouts + Remuneration + PlatformFee + FinalTranche == LedgerBalance</code> and locks <code>settlement</code> + <code>settlement_line</code> via SQL triggers.`
    );
    file.addPage(p);
  }

  return file;
}

if (require.main === module) {
  const driveOut = path.resolve('D:/crabshare-work/CrabShare_Diagrams_v4_Drive/02_SDD_Report4/CrabShare_State_Machines.drawio');
  const file = buildAllStateMachines();
  const errs = file.writeTo(driveOut);
  console.log(`Generated (${file.pages.length} pages): ${driveOut}`);
  if (errs.length) {
    console.error('VALIDATION ERRORS:\n' + errs.join('\n'));
    process.exit(1);
  } else {
    console.log('Geometry & bounds validation: PASSED (0 errors)');
  }
}

module.exports = { buildAllStateMachines };
