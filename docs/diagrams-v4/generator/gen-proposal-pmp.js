'use strict';
/**
 * CrabShare Proposal & Project Management Diagrams (v4.1 — Pure Monochrome · 100% English)
 * Output folder: D:\crabshare-work\CrabShare_Diagrams_v4_Drive\00_Proposal_PMP_Report1_2\
 *  1) CrabShare_Proposal_Overview.drawio (2 pages — Report 1 Proposal & Report 7 Final Defense):
 *     - Figure 1.0   : B2B Business Ecosystem & 3-Mode Money / Crab Flow (Modes P / T / A)
 *     - Figure 1.0.2 : IoT Hardware & GradeAI Vision Pipeline (Huang et al. 2026 + T/SCFA 0014-2024)
 *  2) CrabShare_Project_Management_PMP.drawio (3 pages — Report 2 PMP · Phieu_FA26SE229_v1.7):
 *     - Figure 2.0.1 : Project Organization & Team Structure (FA26SE229)
 *     - Figure 2.0.2 : Work Breakdown Structure (WBS · Level 0-2)
 *     - Figure 2.0.3 : Project Milestone Roadmap & Delivery Schedule (09/2026 - 12/2026 · M1-M4)
 */

const fs = require('fs');
const path = require('path');
const {
  COLOR,
  FONT_MAIN,
  STYLES,
  styleStr,
  escText,
  DiagramPage,
  DrawioFile,
} = require('./lib');

function card(page, key, title, bodyLines, x, y, w, h, opts = {}) {
  const isFocal = opts.focal === true;
  const isDashed = opts.dashed === true;
  const isTint = opts.tint === true;
  const bodyHtml = bodyLines.length
    ? `<div style="font-size:${opts.bodySize ?? 9.5}px;color:${isFocal ? '#E5E7EB' : COLOR.INK_SUB};margin-top:4px;line-height:1.3;">${bodyLines.map(escText).join('<br/>')}</div>`
    : '';
  const badgeHtml = opts.badge
    ? `<div style="font-size:8.8px;font-weight:700;letter-spacing:0.4px;color:${isFocal ? '#D4D4D4' : COLOR.INK_MUTED};margin-bottom:2px;">${escText(opts.badge)}</div>`
    : '';
  const html =
    `<div style="line-height:1.25;">${badgeHtml}` +
    `<div style="font-size:${opts.titleSize ?? 11.5}px;font-weight:700;color:${isFocal ? COLOR.WHITE : COLOR.BLACK};">${escText(title)}</div>` +
    `${bodyHtml}</div>`;

  return page.vertex(
    html,
    styleStr({
      rounded: opts.rounded ?? 1,
      arcSize: 6,
      whiteSpace: 'wrap',
      html: 1,
      fillColor: isFocal ? COLOR.BLACK : isTint ? COLOR.GRAY_TINT : COLOR.WHITE,
      strokeColor: isDashed ? COLOR.INK_MUTED : COLOR.BLACK,
      strokeWidth: isFocal ? 1.8 : 1.25,
      dashed: isDashed ? 1 : 0,
      dashPattern: isDashed ? '5 3' : '',
      fontFamily: FONT_MAIN,
      align: opts.align ?? 'center',
      verticalAlign: opts.vAlign ?? 'middle',
      spacing: 6,
      spacingLeft: opts.align === 'left' ? 10 : 6,
    }),
    x,
    y,
    w,
    h,
    { key }
  );
}

function buildProposalOverview() {
  const file = new DrawioFile();

  // =========================================================================
  // FIGURE 1.0 — B2B BUSINESS ECOSYSTEM & 3-MODE MONEY / CRAB FLOW
  // =========================================================================
  {
    const p = new DiagramPage('fig-1-0-business-ecosystem', 'Figure 1.0 - Business Ecosystem & 3-Mode Flow', 1560, 960);
    p.addHeader(
      'Figure 1.0',
      'CrabShare B2B Business Ecosystem & Three-Mode Value Flow (Modes P / T / A)',
      'End-to-end integration of non-custodial batch funding, RAS holding with IoT/GradeAI, B2B split delivery & deterministic settlement (Register v1.7 · BR v1.5)'
    );

    // 4 Horizontal Swimzones
    p.vertex('1. UNIFIED MULTI-ROLE STAKEHOLDERS (Unified Party Model · 6 RBAC Roles)', STYLES.zone(), 24, 80, 1512, 136, { key: 'z1', layer: 'zones', rawHtml: false, trackBox: false });
    p.vertex('2. THREE COMMERCIAL BATCH MODES (Fixed Per Batch · Selected Before Approval)', STYLES.zone(), 24, 232, 1512, 124, { key: 'z2', layer: 'zones', rawHtml: false, trackBox: false });
    p.vertex('3. PHYSICAL CRAB SUPPLY, RAS HOLDING, GRADEAI & B2B DELIVERY CHAIN', STYLES.zone(), 24, 372, 1512, 224, { key: 'z3', layer: 'zones', rawHtml: false, trackBox: false });
    p.vertex('4. NON-CUSTODIAL ESCROW LEDGER, MILESTONE DISBURSEMENT & DETERMINISTIC SETTLEMENT', STYLES.zone(), 24, 612, 1512, 256, { key: 'z4', layer: 'zones', rawHtml: false, trackBox: false });

    // Row 1: 5 Stakeholder cards
    card(p, 'st_op', 'Operator (RAS Farm)', ['Creates Batch, CostPlan & Offers', 'Runs Sourcing, Holding & GradeAI', 'Dispatches 2-Weigh Shipments'], 44, 114, 272, 86);
    card(p, 'st_inv', 'Investor (Financial)', ['eKYC / QR Handoff / Org Dossier', 'Funds % of Mode P Batch via VietQR', 'Votes & Reviews Settlement (7d)'], 344, 114, 272, 86);
    card(p, 'st_cus', 'B2B Customer (Wholesale)', ['Seafood Restaurants · Dealers · Depots', 'Pre-Orders SKUs & Splits Tranches', '2-Weigh Acceptance · 72h Claims'], 644, 114, 272, 86);
    card(p, 'st_qc', 'QC Inspector (Random Pool)', ['Conflict-Checked Platform Pool', '100% Intake QC & 2-Layer Grading', 'Mid-Cycle Site Visit (GPS ≤ 2km)'], 944, 114, 272, 86);
    card(p, 'st_adm', 'Admin & Evidence Reviewer', ['6-Tab Batch Approval & Cost Lock', 'Isolated Flagged Evidence Review', 'Disbursement, Settlement & Audit'], 1244, 114, 272, 86);

    // Row 2: 3 Batch Modes
    card(p, 'm_p', 'Mode P — Partnership Batch (Full Capstone Scope)', ['Operator executes; Investors co-fund locked Standard Cost via % share', 'Revenue Pool = Actual Revenue − Platform Fee − Deductible Cost · Tiered Operator Remuneration'], 44, 264, 560, 76, { focal: true });
    card(p, 'm_t', 'Mode T — CrabShare Trading Batch', ['Platform acts as legal buyer/seller · No external fundraising', 'Data model, contracts & internal P&L settlement supported'], 632, 264, 424, 76, { tint: true });
    card(p, 'm_a', 'Mode A — Agency Commission Batch', ['Supplier sells directly to B2B Buyer · Platform takes commission', 'Data model, contracts & supplier payout settlement supported'], 1084, 264, 432, 76, { tint: true });

    // Row 3: 6 Physical Chain stages
    const stages = [
      { key: 'p1', badge: 'STAGE 1 · SOURCING', title: 'PO & SupplyLot', lines: ['Order from Farmers / Coops', 'Origin region & harvest date', 'Capped to funded qty (P)'] },
      { key: 'p2', badge: 'STAGE 2 · INTAKE QC', title: 'GoodsReceipt & CU', lines: ['100% QC intake check', 'Internal CrabUnit (CU...)', 'Append-only InventoryEvent'] },
      { key: 'p3', badge: 'STAGE 3 · HOLDING', title: 'RAS Boxes & IoT', lines: ['Numbered PhysicalSlots', 'ESP32 water + RailCam', 'Live SHA-256 evidence'] },
      { key: 'p4', badge: 'STAGE 4 · GRADING', title: 'GradeAI & 2-Layer QC', lines: ['Pi box: Weight + White/Red', 'T/SCFA 0014-2024 rules', '1st / 2nd QC (downgrade only)'] },
      { key: 'p5', badge: 'STAGE 5 · DELIVERY', title: 'Split Tranches', lines: ['Auto-allocate to due tranche', 'Weigh-1 dispatch · Weigh-2', 'Legal Invoice & QR Trace'] },
      { key: 'p6', badge: 'STAGE 6 · CLEARANCE', title: 'Direct & Final Sale', lines: ['LowGrade / Surplus resale', 'Offtake FinalOrder ≥ Floor', '72h Claims finalized'] },
    ];
    stages.forEach((s, i) => {
      const x = 44 + i * 248;
      card(p, s.key, s.title, s.lines, x, 412, 216, 112, { badge: s.badge, focal: s.key === 'p4' });
      if (i > 0) {
        p.edge(stages[i - 1].key, s.key, STYLES.edge({ bold: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 }));
      }
    });
    // Cross-cutting bar under stages
    card(p, 'p_guard', 'Cross-Cutting Trust & Anti-Fraud Controls: Random Conflict-Checked QC Pool · Live Camera Evidence (SHA-256 + pHash + GPS) · Immutable Append-Only Audit Hash Chain (23 SQL Triggers)', [], 44, 540, 1472, 40, { tint: true, titleSize: 10 });

    // Row 4: Money Flow (generous 64px horizontal gaps so labels never touch card edges)
    card(p, 'f_in', 'Cash Inflows (VietQR)', ['Investor Contributions (Mode P)', 'B2B Pre-Order Deposits', 'Delivery Balance & Direct Sales', 'Forfeited Deposits · Final Order'], 44, 652, 244, 116);
    card(p, 'f_esc', 'BatchAccount (PSP Escrow)', ['Dedicated virtual account per Batch', 'CrabShare NEVER holds user funds', 'Idempotent HMAC Webhook', 'PaymentApplication cap trigger'], 352, 652, 252, 116, { focal: true });
    card(p, 'f_disb', 'Milestone Disbursements', ['Locked Standard Cost paid in tranches', 'Tranche 1: Receipt · Tranche 2: MidCycle', 'Gates: Evidence + QC SiteVisit (GPS)', 'Unspent balance refunded on Early Exit'], 668, 652, 256, 116);
    card(p, 'f_pool', 'Pure SettlementEngine', ['6 Readiness Gates (all claims closed)', 'Pool = ActualRev − Fee − DeductibleCost', 'Loss Cap: Investor loss ≤ Capital', 'Tiered Operator Remuneration (Survival %)'], 988, 652, 252, 116, { tint: true });
    card(p, 'f_out', 'Exact VND Payouts', ['7-Day Investor Feedback Window', 'Largest-Remainder exact VND rounding', 'Zero-Diff Escrow Reconciliation', 'Payouts to Bank · Batch Closed'], 1304, 652, 212, 116);

    p.edge('f_in', 'f_esc', STYLES.edge({ bold: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 }), { label: 'escrow', offset: [0, -12] });
    p.edge('f_esc', 'f_disb', STYLES.edge({ bold: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 }), { label: 'tranches', offset: [0, -12] });
    p.edge('f_disb', 'f_pool', STYLES.edge({ dashed: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 }), { label: 'balance', offset: [0, -12] });
    p.edge('f_pool', 'f_out', STYLES.edge({ bold: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 }), { label: 'payout', offset: [0, -12] });

    // Key Invariant Strip inside Row 4
    card(p, 'f_inv', 'Financial Invariants Verified by Property-Based & Mutation Testing (Stryker.NET 81.73%): Σ Investor Payouts + Operator Remuneration + Platform Fee + Unspent Cost = Exact BatchAccount Balance (Diff = 0 VND)', [], 44, 796, 1472, 52, { dashed: true, titleSize: 10 });

    p.addBottomChrome(
      `<b>Ecosystem Overview Legend:</b> <b>Black card</b> = Focal core mechanism (Mode P · GradeAI · Non-Custodial Escrow) &nbsp;|&nbsp; ` +
        `<b>Solid arrow</b> = Primary operational / cash flow &nbsp;|&nbsp; <b>Dashed box</b> = Formal verification invariant / secondary flow.`
    );
    file.addPage(p);
  }

  // =========================================================================
  // FIGURE 1.0.2 — IOT HARDWARE & GRADEAI VISION PIPELINE
  // =========================================================================
  {
    const p = new DiagramPage('fig-1-0-2-iot-gradeai-pipeline', 'Figure 1.0.2 - IoT & GradeAI Vision Pipeline', 1560, 940);
    p.addHeader(
      'Figure 1.0.2',
      'IoT Hardware Architecture & GradeAI Vision / Grading Pipeline',
      'Real-build GradeAI Measurement Station (Huang et al. 2026) & ESP32 Water Sensor Cluster + Rail Camera Prototype · T/SCFA 0014-2024 Rules + 2-Layer Human QC'
    );

    p.vertex('1. FARM EDGE IOT HARDWARE (LAN / Wi-Fi)', STYLES.zone(), 24, 84, 432, 764, { key: 'zEdge', layer: 'zones', rawHtml: false, trackBox: false });
    p.vertex('2. UNIFIED INGEST & CARAPACE AI VISION SERVER', STYLES.zone(), 484, 84, 540, 764, { key: 'zSrv', layer: 'zones', rawHtml: false, trackBox: false });
    p.vertex('3. HUMAN-IN-THE-LOOP 2-LAYER QC & ALLOCATION', STYLES.zone(), 1052, 84, 484, 764, { key: 'zQc', layer: 'zones', rawHtml: false, trackBox: false });

    // Column 1: Hardware
    card(p, 'hw_box', 'GradeAI Measurement Station (Real Build)', [
      'Light-tight box 50 × 45 × 45 cm (matte black interior)',
      'Door hinge + safety door switch + external trigger button',
      'Top Pi Cam Module 3 (21–25 cm, JPG ≥ 1280×960)',
      '5mm clear mica tray with 4 corner ArUco markers (px→cm)',
      '2kg Load Cell + HX711 (0.1g res, ±0.5g, 10-sample ≤0.2g)',
      'Top White LED strip + 2× Bottom Red LED (620–660nm, 45°)',
      'Raspberry Pi controller (LAN :8088 · 5V/12V · offline queue)',
    ], 44, 128, 392, 232, { focal: true, align: 'left', bodySize: 9.2 });

    card(p, 'hw_water', 'ESP32 Water Sensor Cluster (Real Build)', [
      'ESP32 Wi-Fi module mounted at RAS biofilter sump',
      'DS18B20 Temperature · Glass pH · EC Salinity probes',
      '5-minute telemetry interval · 30-day calibration gate',
      'Flags uncalibrated readings if pH (4/7/10) or EC overdue',
    ], 44, 392, 392, 160, { align: 'left', bodySize: 9.2 });

    card(p, 'hw_rail', 'Rail-Mounted Box Camera (Prototype / Simulator)', [
      'Rack rail along RAS tier · 4-wheel stepper + lead-screw lift',
      'Dual probe head: 850nm IR LED + IR Camera (ESP32-CAM/NoIR)',
      'Encoder position → Box ID map · Simulator uses identical API',
      'Device images feed presence AI (NOT legal evidence proofs)',
    ], 44, 584, 392, 164, { dashed: true, align: 'left', bodySize: 9.2 });

    card(p, 'hw_ctrl', 'Web Station Control (V029–V031)', ['StartMeasurement (12s TTL) · ConfigureWifi (WPA2 AES)', 'Live MJPEG preview & StationRuntime JSON heartbeat'], 44, 768, 392, 64, { tint: true, bodySize: 9.2 });

    // Column 2: Server & AI
    card(p, 'srv_api', 'Unified Device Ingest API', ['POST /api/devices/* · X-Device-Key auth', 'Idempotent message_id (zero duplicates)', 'Validates 30-day calibration & door-closed guard'], 508, 128, 492, 104, { tint: true });

    card(p, 'ai_white', 'Carapace AI — White-LED Morphometrics', [
      'ArUco homography undistortion & pixel→cm scale calibration',
      'Landmark detection (Huang et al. 2026): frontal notch, lateral spines 1/5/9, rear',
      'Computes Carapace Length (CL), Width (CW), Area (cm²) + quality/confidence',
    ], 508, 268, 492, 124, { align: 'left', bodySize: 9.2 });

    card(p, 'ai_red', 'Carapace AI — Red-LED Translucency Analysis', [
      'Bottom 620–660nm backlight reveals carapace fullness & shell edge',
      'Measures serrated-edge translucent band width (mm, target error ≤ 0.5mm)',
      'Secondary research: full-carapace translucency vs C-index (n ≥ 50 crabs)',
    ], 508, 420, 492, 116, { align: 'left', bodySize: 9.2 });

    card(p, 'ai_rule', 'T/SCFA 0014-2024 Versioned Rule Engine', [
      'Condition Factor: C = Weight (g) ÷ CL (cm)³ · Size band by weight (M/L/XL/OUT)',
      'Meat crab: SPECIAL ≥ 0.66 · G1 ≥ 0.62 | Juvenile female: SPECIAL ≥ 0.50 · G1 ≥ 0.47',
      'Low confidence / image fault → Caliper fallback · Whole cycle < 15 seconds',
    ], 508, 564, 492, 120, { focal: true, align: 'left', bodySize: 9.2 });

    card(p, 'ai_box', 'RAS Box Presence Detector & Telemetry Monitor', [
      'YOLO small model on farm images → Crab Present / Absent weak signal (P≥0.85, R≥0.80)',
      'Water plausibility checks + DeviceOfflineJob → Alert & Random CaptureRequest',
    ], 508, 712, 492, 116, { dashed: true, align: 'left', bodySize: 9.2 });

    // Column 3: Human QC & Downstream (w=388 leaves clean 68px right corridor for Approve bypass)
    card(p, 'qc_1', '1st QC Inspector (Random Pool)', [
      'Conflict-checked random assignment per session',
      'Inspects proposed grade + sensory & food-safety checks',
      'Strict rule: AI NEVER auto-approves; QC can downgrade only',
      'Unsafe / dead / weak crabs → Rejected / Destroyed (unsellable)',
    ], 1072, 128, 388, 148, { align: 'left', bodySize: 9.2 });

    card(p, 'qc_2', 'Hold Escalation → 2nd Independent QC', [
      'Triggered when borderline C-index, low AI confidence or discrepancy',
      'Requires independent 2nd QC inspector confirmation',
      'Every revision appends new immutable GradeDecision version',
    ], 1072, 316, 388, 128, { tint: true, align: 'left', bodySize: 9.2 });

    card(p, 'qc_app', 'Approved GradeDecision & CrabUnit Ready', [
      'CrabUnit transitions Holding / Graded → AvailableForSale',
      'Records final 5 attributes: Size, C-index, Grade, Live, FoodSafe',
      'Feeds QC reputation statistics from accepted post-delivery claims',
    ], 1072, 488, 388, 132, { focal: true, align: 'left', bodySize: 9.2 });

    card(p, 'qc_alloc', 'Auto-Allocation to B2B DeliveryTranche', [
      'IGradingHooks triggers AllocationService upon Approved verdict',
      'Assigns crab to earliest due DeliveryTranche matching SKU / min grade',
      'Excess or low-grade crabs routed to Direct InvoicedSale / FinalOrder',
    ], 1072, 668, 388, 160, { align: 'left', bodySize: 9.2 });

    // Edges
    p.edge('hw_box', 'srv_api', STYLES.edge({ bold: true, exitX: 1, exitY: 0.28, entryX: 0, entryY: 0.5, points: [[466, 193], [466, 180]] }));
    p.edge('hw_water', 'srv_api', STYLES.edge({ exitX: 1, exitY: 0.35, entryX: 0, entryY: 0.78, points: [[460, 448], [460, 209]] }));
    p.edge('hw_rail', 'ai_box', STYLES.edge({ dashed: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5, points: [[470, 666], [470, 770]] }));
    p.edge('hw_ctrl', 'hw_box', STYLES.edge({ dashed: true, exitX: 0, exitY: 0.5, entryX: 0, entryY: 0.85, points: [[32, 800], [32, 325]] }));

    p.edge('srv_api', 'ai_white', STYLES.edge({ bold: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 }));
    p.edge('ai_white', 'ai_red', STYLES.edge({ bold: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 }));
    p.edge('ai_red', 'ai_rule', STYLES.edge({ bold: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 }));
    p.edge('srv_api', 'ai_box', STYLES.edge({ dashed: true, exitX: 1, exitY: 0.75, entryX: 1, entryY: 0.25, points: [[1012, 206], [1012, 741]] }));

    p.edge('ai_rule', 'qc_1', STYLES.edge({ bold: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5, points: [[1036, 624], [1036, 202]] }), { label: 'proposes', offset: [0, -10] });
    p.edge('qc_1', 'qc_2', STYLES.edge({ exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 }), { label: 'Hold', offset: [24, 0] });
    p.edge('qc_1', 'qc_app', STYLES.edge({ bold: true, exitX: 1, exitY: 0.6, entryX: 1, entryY: 0.35, points: [[1496, 217], [1496, 534]] }), { label: 'Approve', offset: [0, 0] });
    p.edge('qc_2', 'qc_app', STYLES.edge({ bold: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 }), { label: '2nd Approve', offset: [42, 0] });
    p.edge('qc_app', 'qc_alloc', STYLES.edge({ bold: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 }), { label: 'IGradingHooks', offset: [46, 0] });

    p.addBottomChrome(
      `<b>Hardware & AI Pipeline Legend:</b> <b>Solid border</b> = Live real build / production API &nbsp;|&nbsp; ` +
        `<b>Dashed border</b> = Prototype or simulator using identical device API &nbsp;|&nbsp; <b>Black card</b> = Core GradeAI / Rule Engine / QC Approval gate.`
    );
    file.addPage(p);
  }

  return file;
}

function buildPmpDiagrams() {
  const file = new DrawioFile();

  // =========================================================================
  // FIGURE 2.0.1 — PROJECT ORGANIZATION & TEAM STRUCTURE (FA26SE229)
  // =========================================================================
  {
    const p = new DiagramPage('fig-2-0-1-org-chart', 'Figure 2.0.1 - Project Organization Chart', 1480, 860);
    p.addHeader(
      'Figure 2.0.1',
      'Project Organization & Team Structure — SEP490 FA26SE229',
      'Capstone governance, supervisor oversight, and 4 parallel work packages (TP1–TP4) per Register v1.7 (09/11/2026)'
    );

    card(p, 'sup', 'Lam Huu Khanh Phuong', ['Capstone Supervisor · Lecturer (FPT University HCMC)', 'phuonglhk@fpt.edu.vn · Business Plan, SOP & GradeAI Advisory'], 488, 100, 504, 84, { tint: true });
    card(p, 'lead', 'Nguyen Dao Thien (SE180297)', ['Team Leader & Project Coordinator · TP1 Finance & Settlement Lead', 'Architecture alignment, SRS/SDD governance, financial invariant integrity'], 488, 232, 504, 84, { focal: true });

    const members = [
      {
        key: 'm1',
        badge: 'WORK PACKAGE TP1 · FINANCE & SETTLEMENT',
        name: 'Nguyen Dao Thien',
        sub: 'SE180297 · Team Leader',
        items: [
          'Capital reservation, VietQR & ledger reconciliation',
          'Dual-gate Funding Close & odd-capital refunds',
          'Multi-party sequential e-contracts (CT-2026-02)',
          'Milestone disbursement & investor escrow view',
          'P/T/A SettlementEngine, loss cap & audit hash chain',
        ],
      },
      {
        key: 'm2',
        badge: 'WORK PACKAGE TP2 · FARM, IOT & RESEARCH',
        name: 'Nguyen Ngoc Vien',
        sub: 'SE182672 · Core Member',
        items: [
          'Operators, farm sites, racks/boxes & Batch P/T/A',
          'Locked Standard Cost Plan & tranche schedule',
          'Sourcing PO, SupplyLot, GoodsReceipt & Intake QC',
          'Holding, CareLogs, ESP32 Water Sensor & Box AI',
          'Research suites: PBT, Metamorphic & Stryker.NET',
        ],
      },
      {
        key: 'm3',
        badge: 'WORK PACKAGE TP3 · GRADEAI & B2B SALES',
        name: 'Ta Hieu Nhan',
        sub: 'SE180368 · Core Member',
        items: [
          'GradeAI Hardware Box (Pi, HX711, White/Red LED)',
          'Carapace AI landmarks & edge-band vision pipeline',
          'T/SCFA 0014-2024 rules, 2-layer QC & QC pool',
          'B2B SKU Pre-Orders, split tranches & 2-weigh ship',
          'Claims, Direct/Final Sales, Load & Concurrency QA',
        ],
      },
      {
        key: 'm4',
        badge: 'WORK PACKAGE TP4 · IDENTITY, MOBILE & OPS',
        name: 'Vo Tuan Khoi',
        sub: 'SE184567 · Core Member',
        items: [
          'Unified Party, multi-roles, Org Legal Docs (V027)',
          'eKYC, QR KYC Handoff (V033) & Payout Accounts',
          'Live Evidence, CaptureReq, Reviewer & Site Visits',
          'Alerts, Investor Portfolio, Map & Role Dashboards',
          'Flutter Mobile App (4 shells), Security & CI/CD',
        ],
      },
    ];

    members.forEach((m, idx) => {
      const x = 36 + idx * 356;
      card(p, m.key, `${m.name}`, [m.sub, '────────────────────────────', ...m.items], x, 408, 332, 236, {
        badge: m.badge,
        align: 'left',
        vAlign: 'top',
        bodySize: 9.4,
      });
    });

    // Shared QA & Defense row
    card(p, 'qa_bar', 'Shared Cross-Team Responsibilities: Weekly Supervisor Reviews · Git Feature-Branch PR Reviews · End-to-End Batch P Demo & Report 1–7 Documentation', [], 36, 692, 1408, 56, { tint: true, titleSize: 10.5 });

    // Clean org tree connectors
    p.edge('sup', 'lead', STYLES.edge({ bold: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 }), { label: 'advises & reviews', offset: [56, 0] });
    members.forEach((m, idx) => {
      const cx = 36 + idx * 356 + 166;
      p.edge('lead', m.key, STYLES.edge({ exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0, points: [[740, 360], [cx, 360]] }));
      p.edge(m.key, 'qa_bar', STYLES.edge({ dashed: true, exitX: 0.5, exitY: 1, entryX: (cx - 36) / 1408, entryY: 0 }));
    });

    p.addBottomChrome(
      `<b>Organization Chart Legend:</b> <b>Black card</b> = Team Leader & Coordinator &nbsp;|&nbsp; <b>Solid connectors</b> = Reporting / ownership hierarchy &nbsp;|&nbsp; ` +
        `<b>Dashed connectors</b> = Shared cross-team QA & delivery commitments.`
    );
    file.addPage(p);
  }

  // =========================================================================
  // FIGURE 2.0.2 — WORK BREAKDOWN STRUCTURE (WBS)
  // =========================================================================
  {
    const p = new DiagramPage('fig-2-0-2-wbs', 'Figure 2.0.2 - Work Breakdown Structure (WBS)', 1560, 880);
    p.addHeader(
      'Figure 2.0.2',
      'Work Breakdown Structure (WBS) — CrabShare Capstone Project',
      'Hierarchical decomposition (Level 0 → Level 2) covering Documentation, 4 Parallel Feature Packages (TP1–TP4), IoT/AI & Verification (Register v1.7)'
    );

    card(p, 'w0', '1.0 CrabShare Platform & IoT/AI Capstone (SEP490 FA26SE229)', ['Web (React) · Mobile (Flutter) · API (.NET 10 / SQL Server) · GradeAI Pi & ESP32 · Research'], 440, 96, 680, 68, { focal: true });

    const branches = [
      {
        key: 'w1',
        code: '1.1',
        title: 'Governance & Reports',
        kids: ['1.1.1 Register v1.0–v1.7 & BR v1.5', '1.1.2 Report 1–2 (Proposal & PMP)', '1.1.3 Report 3–4 (SRS, SDD & UML)', '1.1.4 Report 5–7 (Test, Guide, Final)'],
      },
      {
        key: 'w2',
        code: '1.2',
        title: 'TP1 · Finance & Settle',
        kids: ['1.2.1 VietQR & Escrow Ledger', '1.2.2 Sequential e-Contracts', '1.2.3 Dual-Gate Funding Close', '1.2.4 Milestone Disbursements', '1.2.5 P/T/A Settlement & Audit'],
      },
      {
        key: 'w3',
        code: '1.3',
        title: 'TP2 · Farm & Research',
        kids: ['1.3.1 Batch Setup & Cost Lock', '1.3.2 Sourcing PO & Intake QC', '1.3.3 RAS Holding & CareLogs', '1.3.4 ESP32 Water & Box AI', '1.3.5 PBT / MT / Stryker Research'],
      },
      {
        key: 'w4',
        code: '1.4',
        title: 'TP3 · GradeAI & Sales',
        kids: ['1.4.1 GradeAI Pi Box & Firmware', '1.4.2 Carapace AI (White/Red)', '1.4.3 T/SCFA Rules & 2-Layer QC', '1.4.4 B2B Pre-Orders & Tranches', '1.4.5 2-Weigh Delivery & Claims'],
      },
      {
        key: 'w5',
        code: '1.5',
        title: 'TP4 · Identity & Mobile',
        kids: ['1.5.1 Unified Party & Legal Docs', '1.5.2 eKYC, QR Handoff & Payout', '1.5.3 Live Evidence & Reviewer', '1.5.4 Alerts, Portfolio & Map', '1.5.5 Flutter App & Azure/Vercel'],
      },
      {
        key: 'w6',
        code: '1.6',
        title: 'Testing & Defense',
        kids: ['1.6.1 Unit & DB Integration (1,118)', '1.6.2 50-Concurrent & Load Tests', '1.6.3 Security & Role Matrix QA', '1.6.4 End-to-End Batch P Demo'],
      },
    ];

    const colW = 232;
    const gapX = 20;
    const startX = 32;

    branches.forEach((b, i) => {
      const x = startX + i * (colW + gapX);
      const cx = x + colW / 2;
      card(p, b.key, `${b.code} ${b.title}`, [], x, 212, colW, 56, { tint: true, titleSize: 11 });
      p.edge('w0', b.key, STYLES.edge({ bold: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0, points: [[780, 188], [cx, 188]] }));

      // Vertical spine on left edge of column for Level-2 children
      const spineX = x + 12;
      let lastY = 268;
      b.kids.forEach((kText, ki) => {
        const ky = 304 + ki * 96;
        const kKey = `${b.key}_${ki}`;
        card(p, kKey, kText, [], x + 24, ky, colW - 24, 72, { align: 'left', titleSize: 10 });
        p.freeEdge(spineX, lastY, spineX, ky + 36, STYLES.edge({ straight: true, endArrow: 'none', strokeWidth: 1.1 }));
        p.freeEdge(spineX, ky + 36, x + 24, ky + 36, STYLES.edge({ straight: true, endArrow: 'none', strokeWidth: 1.1 }));
        lastY = ky + 36;
      });
    });

    p.addBottomChrome(
      `<b>WBS Notation:</b> <b>Level 0 (Black)</b> = Project Deliverable &nbsp;|&nbsp; <b>Level 1 (Gray)</b> = Major Workstreams & Work Packages (TP1–TP4) &nbsp;|&nbsp; ` +
        `<b>Level 2 (White)</b> = Measurable work deliverables tracked via Jira (<code>CS-*</code>).`
    );
    file.addPage(p);
  }

  // =========================================================================
  // FIGURE 2.0.3 — PROJECT MILESTONE ROADMAP (09/2026 - 12/2026 · M1-M4)
  // =========================================================================
  {
    const p = new DiagramPage('fig-2-0-3-roadmap', 'Figure 2.0.3 - Project Milestone Roadmap', 1560, 860);
    p.addHeader(
      'Figure 2.0.3',
      'Project Milestone Roadmap & Delivery Schedule (08/2026 – 12/2026)',
      'Parallel execution of TP1–TP4 across Milestones M1–M4, Supervisor Reviews 1–2, Stryker Research & Final Defense (Register v1.7)'
    );

    // Timeline Grid Coordinates: x = 320 .. 1520 (width = 1200 -> 20 weeks = 60px/week, Aug W3 .. Dec W4)
    const gx = 320;
    const gw = 1200;
    const months = [
      { label: 'AUG 2026 (Prep)', cols: 2 },
      { label: 'SEP 2026 (M1)', cols: 4 },
      { label: 'OCT 2026 (Review 1 & 2)', cols: 5 },
      { label: 'NOV 2026 (M2 & M3)', cols: 4 },
      { label: 'DEC 2026 (M4 Defense)', cols: 5 },
    ];
    const unitW = gw / 20; // 60px per week

    // Header row background
    p.vertex('<b>Workstream / Track</b>', STYLES.box({ rounded: 0, fill: COLOR.BLACK, fontColor: COLOR.WHITE, fontSize: 11 }), 28, 96, 292, 48, { key: 'th_0' });
    let curX = gx;
    months.forEach((m, idx) => {
      const mw = m.cols * unitW;
      p.vertex(`<b>${escText(m.label)}</b>`, STYLES.box({ rounded: 0, fill: idx % 2 === 0 ? COLOR.GRAY_HEADER : COLOR.GRAY_TINT, fontSize: 10.5 }), curX, 96, mw, 48, { key: `th_m_${idx}` });
      // Vertical guide line
      p.freeEdge(curX, 144, curX, 740, STYLES.edge({ straight: true, dashed: true, endArrow: 'none', strokeColor: COLOR.RULE, strokeWidth: 1 }), { layer: 'zones' });
      curX += mw;
    });
    p.freeEdge(gx + gw, 144, gx + gw, 740, STYLES.edge({ straight: true, endArrow: 'none', strokeColor: COLOR.INK_MUTED, strokeWidth: 1 }), { layer: 'zones' });

    const tracks = [
      {
        label: 'Governance, Register & Reports\n(All Members · Reports 1–7)',
        bars: [
          { s: 0, e: 2, text: 'Register v1.0', style: 'tint' },
          { s: 2, e: 10.5, text: 'SRS / SDD R2 & v1.2–v1.3', style: 'white' },
          { s: 11, e: 14.5, text: 'BR v1.5 · v1.7 · Diagrams v4', style: 'focal' },
          { s: 15, e: 19.5, text: 'Final Reports & Slides', style: 'tint' },
        ],
      },
      {
        label: 'TP1 — Funding, Contracts & Settle\n(Nguyen Dao Thien)',
        bars: [
          { s: 2, e: 6, text: 'VietQR & Escrow (V001–V009)', style: 'white' },
          { s: 6, e: 11, text: 'Contracts · Close · Engine', style: 'white' },
          { s: 11, e: 15.5, text: 'P/T/A Settlement & V019–V025', style: 'focal' },
          { s: 15.5, e: 18.5, text: 'Reconciliation & Audit QA', style: 'tint' },
        ],
      },
      {
        label: 'TP2 — Farm, Holding, IoT & Research\n(Nguyen Ngoc Vien)',
        bars: [
          { s: 2, e: 7, text: 'Batches · CostPlan · Boxes', style: 'white' },
          { s: 7, e: 11, text: 'Stryker CS-67 (81.73%)', style: 'tint' },
          { s: 11, e: 16, text: 'Sourcing · V021 · ESP32 Water', style: 'focal' },
          { s: 16, e: 19, text: 'PBT/MBT Research Eval', style: 'white' },
        ],
      },
      {
        label: 'TP3 — GradeAI, Grading & B2B Sales\n(Ta Hieu Nhan)',
        bars: [
          { s: 3, e: 8, text: 'Orders & Stock Reservation', style: 'white' },
          { s: 8, e: 13.5, text: 'B2B Pre-Orders · V020 · V024', style: 'white' },
          { s: 11.5, e: 16.5, text: 'GradeAI Pi Box · Carapace AI · V028–31', style: 'focal' },
          { s: 16.5, e: 19, text: 'Load & 50-Conc QA', style: 'tint' },
        ],
      },
      {
        label: 'TP4 — Identity, Evidence & Mobile\n(Vo Tuan Khoi)',
        bars: [
          { s: 2, e: 7, text: 'Auth · eKYC · Live Evidence', style: 'white' },
          { s: 7, e: 11.5, text: 'Flutter App & Azure/Vercel', style: 'white' },
          { s: 11.5, e: 16, text: 'Party · LegalDocs V027 · QR KYC V033', style: 'focal' },
          { s: 16, e: 19, text: 'Mobile QC & Security', style: 'tint' },
        ],
      },
      {
        label: 'Integration, Testing & Milestones\n(M1 → M4 · Reviews & Defense)',
        bars: [
          { s: 5.5, e: 6.5, text: 'M1', style: 'focal' },
          { s: 7.5, e: 8.5, text: 'Rev 1', style: 'tint' },
          { s: 10.5, e: 11.5, text: 'Rev 2', style: 'tint' },
          { s: 14, e: 15, text: 'M2', style: 'focal' },
          { s: 16.5, e: 17.5, text: 'M3', style: 'focal' },
          { s: 18.5, e: 20, text: 'M4 Defense', style: 'focal' },
        ],
      },
    ];

    const rowH = 96;
    tracks.forEach((tr, ri) => {
      const y = 148 + ri * rowH;
      // Row separator band
      if (ri % 2 === 1) {
        p.vertex('', styleStr({ rounded: 0, fillColor: COLOR.PAPER_SOFT, strokeColor: 'none' }), 28, y, 1492, rowH - 4, { key: `rowbg_${ri}`, layer: 'zones', trackBox: false });
      }
      p.freeEdge(28, y + rowH - 4, 1520, y + rowH - 4, STYLES.edge({ straight: true, endArrow: 'none', strokeColor: COLOR.RULE, strokeWidth: 0.8 }), { layer: 'zones' });

      // Left track label
      const lines = tr.label.split('\n');
      p.vertex(
        `<div style="line-height:1.3;"><b>${escText(lines[0])}</b><br/><span style="font-size:9.5px;color:${COLOR.INK_SUB};">${escText(lines[1] || '')}</span></div>`,
        STYLES.box({ rounded: 0, fill: COLOR.WHITE, stroke: COLOR.RULE, align: 'left', fontSize: 10.5 }),
        28,
        y + 8,
        284,
        rowH - 20,
        { key: `tl_${ri}` }
      );

      // Gantt bars (handle stacked overlapping bars cleanly on TP3)
      tr.bars.forEach((b, bi) => {
        const bx = gx + Math.round(b.s * unitW) + 2;
        const bw = Math.max(44, Math.round((b.e - b.s) * unitW) - 4);
        const isLower = ri === 3 && bi === 2;
        const isUpper = ri === 3 && bi === 1;
        const by = isUpper ? y + 10 : isLower ? y + 48 : y + 24;
        const bh = isUpper || isLower ? 32 : 44;
        const isFocal = b.style === 'focal';
        const isTint = b.style === 'tint';
        p.vertex(
          `<b>${escText(b.text)}</b>`,
          styleStr({
            rounded: 1,
            arcSize: 14,
            whiteSpace: 'wrap',
            html: 1,
            fillColor: isFocal ? COLOR.BLACK : isTint ? COLOR.GRAY_HEADER : COLOR.WHITE,
            strokeColor: COLOR.BLACK,
            strokeWidth: isFocal ? 1.5 : 1.1,
            fontFamily: FONT_MAIN,
            fontSize: 9.5,
            fontColor: isFocal ? COLOR.WHITE : COLOR.BLACK,
            align: 'center',
            verticalAlign: 'middle',
          }),
          bx,
          by,
          bw,
          bh,
          { key: `bar_${ri}_${bi}` }
        );
      });
    });

    p.addBottomChrome(
      `<b>Milestone Legend:</b> <b>M1</b> (Auth → Funding Batch QR) · <b>M2</b> (Money, Contracts, Sourcing, GradeAI/WaterSensor, Grading, Pre-Orders) · ` +
        `<b>M3</b> (Full Integration & Cloud Deploy) · <b>M4</b> (End-to-End Batch P Live Defense). <b>Black bar</b> = Core v1.7 / Milestone gate.`
    );
    file.addPage(p);
  }

  return file;
}

if (require.main === module) {
  const outDir = path.resolve('D:/crabshare-work/CrabShare_Diagrams_v4_Drive/00_Proposal_PMP_Report1_2');
  fs.mkdirSync(outDir, { recursive: true });

  const f1 = buildProposalOverview();
  const f2 = buildPmpDiagrams();

  const p1 = path.join(outDir, 'CrabShare_Proposal_Overview.drawio');
  const p2 = path.join(outDir, 'CrabShare_Project_Management_PMP.drawio');

  const e1 = f1.writeTo(p1);
  const e2 = f2.writeTo(p2);
  console.log(`Generated Proposal (${f1.pages.length} pages): ${p1}`);
  console.log(`Generated PMP (${f2.pages.length} pages): ${p2}`);
  const all = [...e1, ...e2];
  if (all.length) {
    console.error('VALIDATION ERRORS:\n' + all.join('\n'));
    process.exit(1);
  } else {
    console.log('Geometry & bounds validation: PASSED (0 errors)');
  }
}

module.exports = { buildProposalOverview, buildPmpDiagrams };
