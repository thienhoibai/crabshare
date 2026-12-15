'use strict';
/**
 * CrabShare SDD Visual Summary Tables (v4.1 — Pure Monochrome · 100% English)
 * Output: D:\crabshare-work\CrabShare_Diagrams_v4_Drive\02_SDD_Report4\CrabShare_SDD_Summary_Tables.drawio
 *  - Table 4.5 : ERD Traceability Matrix (Conceptual Fig 3.8 -> Logical Fig 4.6 -> Physical Fig 4.7 · 109 SQL Tables · 23 Triggers)
 *  - Table 4.6 : Entity Lifecycle States & Key Transitions Summary (All 22 Stateful Entities across Fig 4.8-4.19)
 */

const path = require('path');
const {
  COLOR,
  FONT_MAIN,
  FONT_MONO,
  styleStr,
  escText,
  DiagramPage,
  DrawioFile,
} = require('./lib');

function renderMatrixTable(page, cols, rows, startX, startY, opts = {}) {
  const headerH = opts.headerH ?? 36;
  let curX = startX;

  // Header cells
  cols.forEach((c, ci) => {
    page.vertex(
      `<b>${escText(c.title)}</b>`,
      styleStr({
        rounded: 0,
        whiteSpace: 'wrap',
        html: 1,
        fillColor: COLOR.BLACK,
        strokeColor: COLOR.BLACK,
        strokeWidth: 1,
        fontFamily: FONT_MAIN,
        fontSize: opts.headerFontSize ?? 10,
        fontColor: COLOR.WHITE,
        align: c.align ?? 'left',
        verticalAlign: 'middle',
        spacingLeft: 8,
        spacingRight: 6,
      }),
      curX,
      startY,
      c.w,
      headerH,
      { key: `th_${ci}`, trackBox: false }
    );
    curX += c.w;
  });

  // Data rows
  let curY = startY + headerH;
  rows.forEach((r, ri) => {
    const rh = r.h ?? opts.rowH ?? 48;
    const isTotal = r.total === true;
    const isSub = r.sub === true;
    const bg = isTotal ? COLOR.GRAY_HEADER : isSub ? COLOR.GRAY_TINT : ri % 2 === 1 ? COLOR.PAPER_SOFT : COLOR.WHITE;
    let cx = startX;

    cols.forEach((c, ci) => {
      const val = r.cells[ci] ?? '';
      const isMono = c.mono && !isTotal;
      const html = isTotal
        ? `<b>${escText(val)}</b>`
        : ci === 0
          ? `<b>${escText(val)}</b>`
          : escText(val).replace(/\n/g, '<br/>');
      page.vertex(
        html,
        styleStr({
          rounded: 0,
          whiteSpace: 'wrap',
          html: 1,
          fillColor: bg,
          strokeColor: isTotal ? COLOR.BLACK : COLOR.RULE,
          strokeWidth: isTotal ? 1.2 : 0.8,
          fontFamily: isMono ? FONT_MONO : FONT_MAIN,
          fontSize: isMono ? (opts.monoSize ?? 8.5) : (opts.bodySize ?? 9.2),
          fontColor: COLOR.BLACK,
          align: c.align ?? 'left',
          verticalAlign: 'middle',
          spacingLeft: 8,
          spacingRight: 6,
          spacingTop: 3,
          spacingBottom: 3,
        }),
        cx,
        curY,
        c.w,
        rh,
        { key: `td_${ri}_${ci}`, trackBox: false }
      );
      cx += c.w;
    });
    curY += rh;
  });

  // Outer crisp black border over entire table
  const totalW = cols.reduce((s, c) => s + c.w, 0);
  page.vertex(
    '',
    styleStr({ rounded: 0, fillColor: 'none', strokeColor: COLOR.BLACK, strokeWidth: 1.5 }),
    startX,
    startY,
    totalW,
    curY - startY,
    { key: 'tbl_outer', layer: 'chrome', trackBox: false }
  );
  return curY;
}

function buildSddSummaryTables() {
  const file = new DrawioFile();

  // =========================================================================
  // TABLE 4.5 — ERD TRACEABILITY MATRIX (CONCEPTUAL -> LOGICAL -> PHYSICAL)
  // =========================================================================
  {
    const p = new DiagramPage('table-4-5-erd-traceability', 'Table 4.5 - ERD Traceability Matrix', 1560, 972);
    p.addHeader(
      'Table 4.5',
      'ERD Traceability Matrix — Conceptual (Fig 3.8) → Logical 3NF (Fig 4.6) → Physical TPH (Fig 4.7)',
      'Exact mapping of 88 Logical 3NF entities to 39 Physical SQL Server tables (21 standalone + 18 TPH *_record), 16 SQL triggers & 4 views (develop@ceb45b2 · V001–V053)'
    );

    const cols = [
      { title: 'Area', w: 72, align: 'center' },
      { title: 'Domain Scope & Figures', w: 224 },
      { title: 'Conceptual Entities (SRS Fig 3.8.x)', w: 284 },
      { title: 'Logical 3NF Entities (SDD Fig 4.6.x)', w: 292 },
      { title: 'Physical SQL Server Tables (SDD Fig 4.7.x · 39 Tables)', w: 484, mono: true },
      { title: 'Physical Count / Migs', w: 152, align: 'center' },
    ];

    const rows = [
      {
        h: 72,
        cells: [
          'Area A',
          'Identity, Unified Party, Sites & QR KYC\n(3.8.1 · 4.6.1 · 4.7.1)',
          'UserAccount (+Google OIDC), Party (3 types), PartnerRole, PartySite, PartyDocument, RelatedParty, KycCheck, KycHandoff, PayoutAccount',
          'AppUser, AppUserRole, Party, PartnerRole, PartySite, PartyDocument, RelatedParty, Operator, OperatorMember, Investor, Customer, KycCheck, KycHandoff, PayoutAccount, CustomerAddress, PlatformParameter (16)',
          'Standalone(7): app_user (+google_subject V034), party (3 types V035), investor, customer, operator, operator_member, platform_parameter\nTPH(2): party_record [Role, Site, RelatedParty, Document] · user_record [Role, Address, KycCheck, KycHandoff, PayoutAccount]',
          '9 tables\n(7 core + 2 TPH)\nV001–V045',
        ],
      },
      {
        h: 66,
        cells: [
          'Area B',
          'Commercial Batch, Cost Plan & SKU Offers\n(3.8.2 · 4.6.2 · 4.7.2)',
          'CommercialBatch, BatchParticipant, StandardCostVersion/Item, CostActual, RemunerationTier, Offer, ProductSpecification',
          'Batch, BatchParticipant, RemunerationTier, StandardCostVersion, StandardCostItem, StandardCostTranchePlan, CostActual, Offer, ProductSpecification (9)',
          'Standalone(1): batch\nTPH(3): batch_record [Account, Participant, RemunerationTier, ThresholdVersion, HoldingOp, CollectiveDecision, Vote] · cost_record [Version, Item, TranchePlan, Actual] · offer_record [Specification, Offer]',
          '4 tables\n(1 core + 3 TPH)\nV043, V046, V052',
        ],
      },
      {
        h: 66,
        cells: [
          'Area C',
          'Fundraising, Contracts & Payment Ledger\n(3.8.3 · 4.6.3 · 4.7.3)',
          'CapitalContribution, CapitalShare, RiskAcknowledgement, BatchAccount, InvestmentContract, ContractSignature, DisbursementTranche, PaymentRequest/Txn/App',
          'RiskDisclosure, RiskAcknowledgement, BatchAccount, Contribution, CapitalShare, ContractTemplate, InvestmentContract, ContractSignature, PaymentRequest, ProviderTransaction, PaymentApplication, DisbursementTranche (12)',
          'Standalone(2): contribution, capital_share\nTPH(2): contract_record [Contract, Template, Signature, RiskDisclosure, RiskAcknowledgement, Offtake] · payment_record [Request, Instruction, Transaction, Application, Disbursement]',
          '4 tables\n(2 core + 2 TPH)\nV047, V048',
        ],
      },
      {
        h: 62,
        cells: [
          'Area D',
          'Sourcing, Incoming QC & Crab Units\n(3.8.4 · 4.6.4 · 4.7.4)',
          'ProcurementOrder, SupplyLot, GoodsReceipt, QcAssignment, QcInspection, CrabUnit, InventoryEvent',
          'ProcurementOrder, SupplyLot, GoodsReceipt, QcAssignment, QcInspection, CrabUnit, InventoryEvent (7)',
          'Standalone(1): crab_unit\nTPH(3): supply_record [ProcurementOrder, SupplyLot, GoodsReceipt] · qc_record [Assignment, Inspection, SiteVisitReport] · inventory_record [Event, BoxAssignment, Allocation]',
          '4 tables\n(1 core + 3 TPH)\nV040–V042',
        ],
      },
      {
        h: 58,
        cells: [
          'Area E',
          'Grading Standards, GradeAI & QC Decisions\n(3.8.5 · 4.6.5 · 4.7.5)',
          'GradingStandard, GradeRuleSet, GradeRule, MeasurementSession (+Remeasure), AiInference, MeasurementValue, GradeDecision',
          'GradingStandard, GradeRuleSet, GradeRule, MeasurementSession, AiInference, MeasurementValue, GradeDecision (7)',
          'Standalone(1): grade_decision\nTPH(2): grading_rule [Standard, RuleSet, Rule] · measurement_record [Session, AiInference, Value]',
          '3 tables\n(1 core + 2 TPH)\nV037, V038',
        ],
      },
      {
        h: 78,
        cells: [
          'Area F',
          'RAS Slots, IoT Devices, Evidence, Care & Compat\n(3.8.6 · 4.6.6 · 4.7.6)',
          'HoldingOperation, PhysicalSlot, BoxAssignment, ProductionLog, Device, DeviceCommand, WaterReading, EvidenceAsset, EvidenceReview, SiteVisitReport, Alert',
          'HoldingOperation, PhysicalSlot, SlotAllocation, BoxAssignment, ProductionLog, ProductionThresholdVersion, Evidence, CaptureRequest, EvidenceDetection, EvidenceReview, SiteVisitReport, Alert, Device, DeviceMessage/Image/Cal/Cmd, WaterReading (18)',
          'Standalone(7): physical_slot, slot_allocation, device + 4 compat (slot_event, slot_event_detail, crab_item, crab_tag)\nTPH(3): device_record [Command, Message, Image, WaterReading, Calibration] · evidence_record [Evidence, Detection, Review, CaptureRequest] · care_record [Log, Alert]',
          '10 tables\n(7 core + 3 TPH)\nV036, V049, V053',
        ],
      },
      {
        h: 64,
        cells: [
          'Area G',
          'B2B Pre-Orders, Delivery & Claims\n(3.8.7 · 4.6.7 · 4.7.7)',
          'SalesOrder, SalesOrderLine, DeliveryTranche, InventoryAllocation, Shipment, DeliveryAcceptance, Invoice, Claim, OrderRating',
          'SalesOrder, SalesOrderLine, DeliveryTranche, DeliveryTrancheLine, InventoryAllocation, Shipment, ShipmentLine, DeliveryAcceptance, Invoice, Claim, OrderRating (11)',
          'Standalone(1): sales_order\nTPH(2): sales_record [Line, Claim, Rating, Revenue] · delivery_record [Tranche, TrancheLine, Shipment, ShipmentLine, Acceptance, Invoice]',
          '3 tables\n(1 core + 2 TPH)\nV039, V050',
        ],
      },
      {
        h: 60,
        cells: [
          'Area H',
          'Settlement & Hash-Chained Audit\n(3.8.8 · 4.6.8 · 4.7.8)',
          'RevenueLine, CollectiveDecision, Vote, BatchSettlement, SettlementLine, SettlementFeedback, PlatformParameter, AuditLogEntry',
          'RevenueLine, Settlement, SettlementLine, SettlementFeedback, PaymentInstruction, CollectiveDecision, Vote, AuditLog (8)',
          'Standalone(1): audit_log (legacy_id preserved on all 18 TPH tables for continuity)\nTPH(1): settlement_record [Settlement, Line, Feedback]\n(Cross-area: batch_record [Vote], sales_record [Revenue], payment_record [Instruction])',
          '2 tables\n(1 core + 1 TPH)\nV001, V051',
        ],
      },
      {
        h: 58,
        sub: true,
        cells: [
          'V035',
          'Legacy Cleanup\n(Dropped in V035)',
          'Not in Conceptual ERD (superseded by BR v1.5 workflows)',
          'Not in Logical ERD (dropped cleanly in V035 before TPH consolidation)',
          '16 unused V001–V017 tables DROPPED (product_listing, product_grade, price_history/check, order_line, stock_reservation, product_rating, harvest*, crab_item_event, tag_scan, slot_event_policy_version, complaint, fee_tier, batch_offtake_price) + 5 views dropped',
          '−16 Tables\n−5 Views\n(109 → 93 → 39)',
        ],
      },
      {
        h: 54,
        sub: true,
        cells: [
          'Integrity',
          'SQL Triggers & Views\n(DB Enforcement Layer)',
          'Immutability rules expressed as append-only & locked annotations',
          'Enforced at SQL Server persistence boundary on standalone & TPH tables',
          '16 SQL Triggers rewritten for TPH (audit_log, capital_share, platform_parameter, slot_event_detail, cost_record ×3, settlement_record ×2, grading_rule, measurement_record, qc_record, inventory_record, batch_record, payment_record cap, sales_record)\n4 Views: v_batch_funding_progress, v_investor_portfolio, v_overdue_alerts, v_settlement_reconciliation',
          '16 Triggers\n4 SQL Views',
        ],
      },
      {
        h: 44,
        total: true,
        cells: [
          'TOTAL',
          '8 Areas · EF Core TPH',
          '28 Core Entities (Fig 3.8) · 70+ Detail & Ref Entities',
          '30 Core 3NF (Fig 4.6) · 88 Active 3NF Entities (Fig 4.6.1–4.6.8)',
          '21 Standalone Tables + 18 TPH *_record Tables (72 record_types) = 39 Total SQL Server Tables (+ DbUp dbo.SchemaVersions)',
          '39 Tables\nV001–V053',
        ],
      },
    ];

    renderMatrixTable(p, cols, rows, 26, 84, { monoSize: 8.1, bodySize: 8.9 });

    p.addBottomChrome(
      `<b>TPH Traceability Note:</b> Logical ERD (<code>Fig 4.6.1–4.6.8</code>) preserves full <b>88-entity 3NF normalization</b> for domain clarity, while Physical ERD (<code>Fig 4.7.1–4.7.8</code>) documents the exact <b>39-table EF Core TPH SQL Server schema</b> (<code>V001–V053</code>) without changing any API or Business Rule.`
    );
    file.addPage(p);
  }

  // =========================================================================
  // TABLE 4.6 — ENTITY LIFECYCLE STATES & KEY TRANSITIONS SUMMARY (22 ENTITIES)
  // =========================================================================
  {
    const p = new DiagramPage('table-4-6-entity-states', 'Table 4.6 - Entity Lifecycle States Summary', 1560, 1140);
    p.addHeader(
      'Table 4.6',
      'Entity Lifecycle States & Key Transitions Summary (All 22 Stateful Entities)',
      'Exact SQL CHECK constraints, initial/terminal states, and business guards documented across State Machines Fig 4.8–4.19 (develop@ceb45b2 · V001–V053 · TPH)'
    );

    const cols = [
      { title: 'Fig', w: 68, align: 'center' },
      { title: 'Entity / SQL Table', w: 196, mono: true },
      { title: 'Status Column', w: 132, mono: true },
      { title: 'Lifecycle States (Exact CHECK Values)', w: 500 },
      { title: 'Initial → Terminal', w: 204 },
      { title: 'Key Transition Guard / Trigger', w: 408 },
    ];

    const rows = [
      { h: 46, cells: ['4.8', 'dbo.batch', 'status', 'Draft, PendingApproval, Rejected, Approved, Funding, FundingFailed, Sourcing, Stocked, InProduction, Harvesting, ReadyToSettle, Settlement, Closed, Cancelled', 'Draft → Closed /\nCancelled / Rejected', 'Mode P enters Funding; T/A skip to Sourcing; Dual gate (Capital ≥ Min & PreOrder ≥ %); 6 settlement readiness gates'] },
      { h: 40, cells: ['4.9', 'dbo.contribution', 'status', 'Reserved, Confirmed, Expired, Cancelled, Refunded', 'Reserved → Confirmed /\nExpired / Refunded', '15m hold TTL (UPDLOCK); HMAC webhook confirms; odd-capital or FundingFailed triggers Refunded'] },
      { h: 36, cells: ['4.9', 'dbo.batch_account', 'status', 'Open, Closed', 'Open → Closed', 'Opened at Admin batch approval; closed only when reconciled escrow balance = 0 VND'] },
      { h: 40, cells: ['4.10', 'dbo.investment_contract', 'status', 'Draft, OperatorSigned, FullySigned, Void', 'Draft → FullySigned /\nVoid', 'Sequential signing (Order 1: Operator → Order 2: Investor) via Viettel; Voided on batch cancel/fail'] },
      { h: 36, cells: ['4.10', 'dbo.payment_request', 'status', 'Pending, Paid, Expired, Cancelled', 'Pending → Paid /\nExpired / Cancelled', 'VietQR reference ≤ 13 chars; matched idempotently via provider_transaction & payment_application'] },
      { h: 40, cells: ['4.11', 'dbo.disbursement_tranche', 'status', 'Planned, Requested, NeedsExplanation, Approved, Released, Blocked, Stopped', 'Planned → Released /\nStopped', 'MidCycle requires SiteVisitReport (GPS ≤ 2,000m) + 0 open Flagged evidence; EarlyLiquidation → Stopped'] },
      { h: 36, cells: ['4.11', 'dbo.payment_instruction', 'status', 'Pending, Processing, Sent, Failed, Cancelled', 'Pending → Sent /\nCancelled', 'Created upon Disbursement release, Refund, or Settlement approval; retries Failed via PayoutSendService'] },
      { h: 36, cells: ['4.12', 'dbo.procurement_order', 'status', 'Draft, Ordered, PartiallyReceived, Received, Cancelled', 'Draft → Received /\nCancelled', 'Mode P total ordered qty capped at funded crab quantity'] },
      { h: 36, cells: ['4.12', 'dbo.goods_receipt', 'status', 'Inspecting, Completed, Rejected', 'Inspecting → Completed /\nRejected', 'Completed only after 100% QC intake inspection; accepted crabs register CrabUnits'] },
      { h: 36, cells: ['4.12', 'dbo.qc_assignment', 'status', 'Assigned, InProgress, Completed, Cancelled', 'Assigned → Completed /\nCancelled', 'Conflict-checked random draw from QC Inspector pool (excludes batch Operator/Investors/RelatedParty)'] },
      { h: 44, cells: ['4.13', 'dbo.crab_unit', 'inventory_status', 'Received, InHolding, ReadyForGrading, Graded, AvailableForSale, Allocated, InTransit, Delivered, Dead, Destroyed', 'Received → Delivered /\nDead / Destroyed', 'Every state change appends immutable inventory_event; Unsafe / Rejected crabs → Destroyed (never sellable)'] },
      { h: 38, cells: ['4.14', 'dbo.measurement_session', 'status', 'Open, Receiving, Measured, Failed, Cancelled', 'Open → Measured /\nFailed / Cancelled', 'Requires door closed, 30-day calibrated load cell, 10-sample weight range ≤ 0.2g; cycle < 15s'] },
      { h: 40, cells: ['4.14', 'dbo.grade_decision', 'status', 'Draft, Hold, Approved, Rejected', 'Draft → Approved /\nRejected', 'AI proposes only; 1st QC can downgrade only; Hold requires independent 2nd QC; Approved fires IGradingHooks'] },
      { h: 38, cells: ['4.15', 'dbo.evidence', 'review_status', 'Accepted, Watch, Flagged, Rejected', 'Accepted/Flagged →\nAccepted / Rejected', 'Risk score flags suspicious live photos; isolated EvidenceReviewer (no batch stake) issues verdict'] },
      { h: 36, cells: ['4.15', 'dbo.alert', 'status', 'Open, Acknowledged, Escalated, Resolved', 'Open → Resolved', 'Auto-escalated by AlertJob when Operator acknowledgement SLA expires (incl. DeviceOffline / MassMortality)'] },
      { h: 36, cells: ['4.15', 'dbo.device_command', 'status', 'Pending, Dispatched, Succeeded, Failed, Expired', 'Pending → Succeeded /\nFailed / Expired', 'StartMeasurement (12s TTL) & ConfigureWifi (WPA2 encrypted) polled by Raspberry Pi runtime (V031)'] },
      { h: 40, cells: ['4.16', 'dbo.sales_order', 'status', 'PendingDeposit, DepositPaid, ReadyToDeliver, PartiallyDelivered, Completed, Cancelled, Forfeited', 'PendingDeposit →\nCompleted / Forfeited', 'Serializable UPDLOCK anti-oversell; unpaid expiry cancels; buyer no-show forfeits deposit to RevenueLine'] },
      { h: 36, cells: ['4.16', 'dbo.delivery_tranche', 'status', 'Planned, Allocating, ReadyToShip, InTransit, Delivered, Completed, Cancelled', 'Planned → Completed /\nCancelled', 'Auto-allocated earliest due date after QC Approved; split totals equal parent SalesOrderLine qty'] },
      { h: 38, cells: ['4.17', 'dbo.shipment', 'status', 'Scheduled, Dispatched, Arrived, Accepted, Refused, Cancelled', 'Scheduled → Accepted /\nRefused', 'Two-weigh flow: Weigh-1 at dispatch + QR trace code → Weigh-2 at buyer site; Refused forfeits/resells'] },
      { h: 36, cells: ['4.17', 'dbo.delivery_acceptance', 'status', 'Pending, Confirmed, Refused', 'Pending → Confirmed /\nRefused', 'Confirmed computes AcceptedKg × LockedPrice − DepositApplied, issues Legal Invoice & Balance VietQR'] },
      { h: 38, cells: ['4.18', 'dbo.claim', 'status', 'Open, OperatorResponded, Escalated, Accepted, Rejected, Closed', 'Open → Accepted /\nRejected / Closed', '72h post-delivery window + in-app photo; 48h Operator SLA auto-escalates to Admin via DeliveryJob'] },
      { h: 44, cells: ['4.19', 'dbo.settlement /\ncollective_decision /\nkyc_handoff', 'status', 'Settlement: Draft, Proposed, Disputed, Approved, PaidOut, Closed\nVote: Open, Passed, Rejected, Expired | KycHandoff: Pending, Claimed, Expired, Cancelled', 'Draft→Closed · Open→\nPassed/Rej · Pending→\nClaimed/Expired', 'Settlement immutable after Approved (SQL trigger) & 7d feedback; Vote capital-weighted; KycHandoff 5m TTL (V033)'] },
    ];

    renderMatrixTable(p, cols, rows, 26, 84, { monoSize: 8.3, bodySize: 8.8 });

    p.addBottomChrome(
      `<b>State Machine Oracle Note:</b> Used directly as test oracles in Report 5 (State-Transition & Model-Based Testing) and enforced by conditional SQL CHECK constraints (<code>record_type = ...</code> on TPH tables) + 16 SQL triggers on <code>develop@ceb45b2</code>.`
    );
    file.addPage(p);
  }

  return file;
}

if (require.main === module) {
  const out = path.resolve('D:/crabshare-work/CrabShare_Diagrams_v4_Drive/02_SDD_Report4/CrabShare_SDD_Summary_Tables.drawio');
  const file = buildSddSummaryTables();
  const errs = file.writeTo(out);
  console.log(`Generated SDD Summary Tables (${file.pages.length} pages): ${out}`);
  if (errs.length) {
    console.error('VALIDATION ERRORS:\n' + errs.join('\n'));
    process.exit(1);
  } else {
    console.log('Geometry & bounds validation: PASSED (0 errors)');
  }
}

module.exports = { buildSddSummaryTables };
