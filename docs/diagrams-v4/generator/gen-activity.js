'use strict';
/**
 * CrabShare Activity Diagrams — 7 Core Workflows (v4.0 — Pure Monochrome · UML 2.5 Swimlane · 100% English)
 * Bám sát chính xác 7 Workflow (WF-01 .. WF-07) của Business Rule v1.5 + mở rộng V027–V033 trên main:
 *  - Figure 4.20: WF-01 — Identity, Unified Party, Org Legal Dossier & QR KYC Handoff
 *  - Figure 4.21: WF-02 — Batch Setup, SKU Offers, Locked Cost Plan & Approval (Modes P / T / A)
 *  - Figure 4.22: WF-03 — Mode P Fundraising, Parallel Payment/Signing & Funding Close
 *  - Figure 4.23: WF-04 — B2B SKU Pre-Order, Concurrency Lock, Tranche Split & Deposit
 *  - Figure 4.24: WF-05 — Sourcing, QC Incoming, Holding Boxes, IoT & Live Evidence / Site Visit
 *  - Figure 4.25: WF-06 — GradeAI Measurement, 2-Layer QC, Auto-Allocation, 2-Weigh Delivery & Claims
 *  - Figure 4.26: WF-07 — Collective Vote, Early Liquidation, Readiness Gates & P/T/A Settlement
 */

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

/**
 * Helper dựng Activity Diagram Swimlane ngang chuẩn UML 2.5:
 *  - Mỗi lane có nhãn dọc bên trái (headerWidth = 148) + làn nội dung chạy từ trái → phải
 *  - Dùng Initial ●, Action rounded box, Decision ◇, Fork/Join ▬, Final Bullseye ◉
 */
function buildActivityPage(cfg) {
  const W = cfg.width ?? 1480;
  const laneCount = cfg.lanes.length;
  const laneH = cfg.laneH ?? Math.floor((680) / laneCount);
  const topY = 84;
  const H = Math.max(820, topY + laneCount * laneH + 104);
  const headerW = 152;
  const laneX = 24;
  const laneW = W - 48;

  const page = new DiagramPage(cfg.id, cfg.tabName, W, H);
  page.addHeader(cfg.figNo, cfg.title, cfg.subtitle);

  // Vẽ các horizontal swimlanes
  const laneCenterY = {};
  cfg.lanes.forEach((ln, idx) => {
    const y = topY + idx * laneH;
    laneCenterY[ln.key] = y + Math.round(laneH / 2);
    const fill = idx % 2 === 1 ? COLOR.PAPER_SOFT : COLOR.WHITE;
    const laneStyle = styleStr(
      {
        horizontal: 0,
        startSize: headerW,
        rounded: 0,
        whiteSpace: 'wrap',
        html: 1,
        fillColor: COLOR.GRAY_TINT,
        swimlaneFillColor: fill,
        strokeColor: COLOR.BLACK,
        strokeWidth: 1.2,
        fontFamily: FONT_MAIN,
        fontSize: 11.5,
        fontStyle: 1,
        fontColor: COLOR.BLACK,
        align: 'center',
        verticalAlign: 'middle',
        collapsible: 0,
      },
      'swimlane'
    );
    page.vertex(escText(ln.label), laneStyle, laneX, y, laneW, laneH, {
      key: `lane_${ln.key}`,
      layer: 'zones',
      trackBox: false,
    });
  });

  // Helper tọa độ trong lane
  const ly = (laneKey, dy = 0) => laneCenterY[laneKey] + dy;

  // Vẽ các node trong workflow
  for (const n of cfg.nodes) {
    const cy = ly(n.lane, n.dy ?? 0);
    if (n.type === 'init') {
      page.addInitialState(n.key, n.x, cy - 8);
    } else if (n.type === 'final') {
      page.addFinalState(n.key, n.x, cy - 12);
    } else if (n.type === 'decision') {
      page.addDecision(n.key, n.x, cy - 18, 36, '');
    } else if (n.type === 'fork') {
      page.addForkBar(n.key, n.x, cy - (n.h ?? 72) / 2, 6, n.h ?? 72);
    } else {
      const w = n.w ?? 184;
      const h = n.h ?? 52;
      const html =
        `<div style="line-height:1.25;">` +
        `<div style="font-size:11px;font-weight:700;color:${n.focal ? COLOR.WHITE : COLOR.BLACK};">${escText(n.label)}</div>` +
        (n.sub ? `<div style="font-size:9.5px;color:${n.focal ? '#E5E7EB' : COLOR.INK_SUB};margin-top:2px;">${escText(n.sub)}</div>` : '') +
        `</div>`;
      page.vertex(
        html,
        styleStr({
          rounded: 1,
          arcSize: 24,
          whiteSpace: 'wrap',
          html: 1,
          fillColor: n.focal ? COLOR.BLACK : n.tint ? COLOR.GRAY_TINT : COLOR.WHITE,
          strokeColor: COLOR.BLACK,
          strokeWidth: n.focal ? 1.8 : 1.25,
          dashed: n.dashed ? 1 : 0,
          dashPattern: n.dashed ? '5 3' : '',
          fontFamily: FONT_MAIN,
          align: 'center',
          verticalAlign: 'middle',
          spacing: 5,
        }),
        n.x,
        cy - Math.round(h / 2),
        w,
        h,
        { key: n.key }
      );
    }
  }

  // Vẽ các luồng điều khiển (control flows)
  for (const e of cfg.edges) {
    const st = STYLES.edge({
      straight: e.straight ?? false,
      dashed: e.dashed ?? false,
      endArrow: 'block',
      endFill: 1,
      endSize: 6,
      fontSize: 9.8,
      exitX: e.exitX,
      exitY: e.exitY,
      entryX: e.entryX,
      entryY: e.entryY,
    });
    page.edge(e.from, e.to, st, {
      label: e.label ?? '',
      rawHtml: false,
      points: e.points,
      offset: e.offset ?? [0, -9],
    });
  }

  page.addBottomChrome(
    cfg.legend ??
      `<b>UML 2.5 Activity Notation:</b> <b>●</b> = Initial Node · <b>Rounded box</b> = Action · <b>◇</b> = Decision / Merge · <b>▬</b> = Fork / Join (Parallel) · <b>◉</b> = Activity Final · <b>Black box</b> = Key compliance/financial checkpoint.`
  );
  return page;
}

function buildAllActivities() {
  const file = new DrawioFile();

  // =========================================================================
  // FIGURE 4.20 — WF-01: IDENTITY, UNIFIED PARTY & QR KYC HANDOFF
  // =========================================================================
  file.addPage(
    buildActivityPage({
      id: 'fig-4-20-act-wf01',
      tabName: 'Figure 4.20 - Activity WF-01 Onboarding',
      figNo: 'Figure 4.20',
      title: 'Activity Diagram WF-01 — Party Onboarding, Legal Dossier & QR KYC',
      subtitle: 'BR v1.5 (BR-001..017) + V027 (PartyDoc) + V032 (Profile) + V033 (QR KYC) + V034 (Google OIDC) + V035 (3 PartyTypes) · UML 2.5',
      lanes: [
        { key: 'user', label: 'User (Web)' },
        { key: 'mob', label: 'Mobile App\n(Flutter)' },
        { key: 'sys', label: 'CrabShare API\n& Providers' },
        { key: 'admin', label: 'Platform Admin' },
      ],
      nodes: [
        { key: 'i', type: 'init', lane: 'user', x: 196 },
        { key: 'reg', lane: 'user', x: 244, w: 172, label: 'Register / Sign In', sub: 'Email / Google + Terms' },
        { key: 'setup', lane: 'user', x: 460, w: 184, label: '3-Step Profile Setup', sub: 'Indiv | Household | Company' },
        { key: 'd_type', type: 'decision', lane: 'user', x: 688 },
        { key: 'qr_req', lane: 'user', x: 772, dy: -36, w: 176, h: 48, label: 'Request QR KYC', sub: 'or direct upload' },
        { key: 'up_doc', lane: 'user', x: 772, dy: 36, w: 176, h: 48, label: 'Upload Org PDF/Img', sub: 'BizReg / License / Auth' },

        { key: 'scan', lane: 'mob', x: 772, w: 176, label: 'Scan QR & Claim', sub: '5m TTL · same user' },
        { key: 'cam', lane: 'mob', x: 996, w: 176, label: 'Capture 3 Live Shots', sub: 'ID Front/Back + Selfie' },

        { key: 'ekyc', lane: 'sys', x: 996, w: 184, label: 'Run eKYC & Match', sub: 'No ID image stored', focal: true },
        { key: 'cloud', lane: 'sys', x: 772, w: 184, label: 'Store Legal Docs', sub: 'Cloudinary Authenticated' },
        { key: 'unlock', lane: 'sys', x: 1228, w: 164, label: 'Unlock Portal', sub: 'Party = Verified', focal: true },
        { key: 'fin', type: 'final', lane: 'sys', x: 1416 },

        { key: 'rev', lane: 'admin', x: 996, w: 184, label: 'Verify Legal Dossier', sub: 'Or Operator / QC Pool' },
      ],
      edges: [
        { from: 'i', to: 'reg', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'reg', to: 'setup', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'setup', to: 'd_type', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'd_type', to: 'qr_req', label: '[Individual]', exitX: 0.5, exitY: 0, entryX: 0, entryY: 0.5 },
        { from: 'd_type', to: 'up_doc', label: '[Organization]', exitX: 0.5, exitY: 1, entryX: 0, entryY: 0.5 },
        { from: 'qr_req', to: 'scan', label: 'deep link', exitX: 1, exitY: 0.5, entryX: 0.82, entryY: 0, points: [[972, 133], [972, 276], [916, 276]], offset: [28, 0] },
        { from: 'scan', to: 'cam', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'cam', to: 'ekyc', straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 },
        { from: 'up_doc', to: 'cloud', exitX: 0.25, exitY: 1, entryX: 0.25, entryY: 0, points: [[740, 260], [740, 444]] },
        { from: 'cloud', to: 'rev', exitX: 0.5, exitY: 1, entryX: 0, entryY: 0.5 },
        { from: 'ekyc', to: 'unlock', label: '[Passed]', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'rev', to: 'unlock', label: '[Approved]', exitX: 1, exitY: 0.5, entryX: 0.5, entryY: 1 },
        { from: 'unlock', to: 'fin', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
      ],
    })
  );

  // =========================================================================
  // FIGURE 4.21 — WF-02: BATCH SETUP, COST PLAN & APPROVAL (MODES P / T / A)
  // =========================================================================
  file.addPage(
    buildActivityPage({
      id: 'fig-4-21-act-wf02',
      tabName: 'Figure 4.21 - Activity WF-02 Batch Setup',
      figNo: 'Figure 4.21',
      title: 'Activity Diagram WF-02 — Batch Setup, SKU Offers & Approval (P / T / A)',
      subtitle: 'BR v1.5 (BR-018..055) · CostPlan with MortalityReserve, SKU Offer price checks, irreversible Cost & RuleSet Lock · UML 2.5',
      lanes: [
        { key: 'op', label: 'Operator\n(Mode P)' },
        { key: 'admin', label: 'Platform Admin\n(Approve / T & A)' },
        { key: 'sys', label: 'CrabShare API\n& PSP' },
      ],
      nodes: [
        { key: 'i', type: 'init', lane: 'op', x: 196 },
        { key: 'bnew', lane: 'op', x: 248, w: 196, label: 'Create Batch (Mode P)', sub: 'Terms · Offtake · FloorPrice' },
        { key: 'cost', lane: 'op', x: 488, w: 204, label: 'Author CostPlan & Offers', sub: 'MortalityReserve · 100% Tranches' },
        { key: 'sub', lane: 'op', x: 740, w: 164, label: 'Submit for Review', sub: 'Draft → PendingApproval' },

        { key: 'ta', lane: 'admin', x: 248, w: 204, label: 'Create Batch (Mode T / A)', sub: 'CrabShare / Verified Supplier' },
        { key: 'rev', lane: 'admin', x: 740, w: 176, label: 'Review Dossier & Terms', sub: '6-tab AdminBatchReview' },
        { key: 'd_app', type: 'decision', lane: 'admin', x: 964 },
        { key: 'rej', lane: 'admin', x: 1052, dy: 52, w: 168, label: 'Reject / NeedsRevision', sub: 'Return to Operator' },

        { key: 'lock', lane: 'sys', x: 948, w: 224, label: 'Lock CostPlan & RuleSet', sub: 'SQL Triggers + Open BatchAccount', focal: true },
        { key: 'd_mode', type: 'decision', lane: 'sys', x: 1216 },
        { key: 'open_p', lane: 'sys', x: 1252, dy: -44, w: 148, label: 'Open Funding', sub: 'Mode P · Lock Fee%' },
        { key: 'open_ta', lane: 'sys', x: 1252, dy: 44, w: 148, label: 'Open Sourcing', sub: 'Mode T/A · Pre-order' },
        { key: 'fin', type: 'final', lane: 'sys', x: 1424, dy: 0 },
      ],
      edges: [
        { from: 'i', to: 'bnew', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'bnew', to: 'cost', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'cost', to: 'sub', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'sub', to: 'rev', straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 },
        { from: 'ta', to: 'rev', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'rev', to: 'd_app', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'd_app', to: 'rej', label: '[Revise / Reject]', exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'rej', to: 'cost', label: '[NeedsRevision]', exitX: 0.5, exitY: 0, entryX: 0.5, entryY: 0, points: [[1136, 112], [590, 112]] },
        { from: 'd_app', to: 'lock', label: '[Approve]', exitX: 0.5, exitY: 1, entryX: 0.3, entryY: 0 },
        { from: 'lock', to: 'd_mode', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'd_mode', to: 'open_p', label: '[P]', exitX: 0.5, exitY: 0, entryX: 0, entryY: 0.5 },
        { from: 'd_mode', to: 'open_ta', label: '[T/A]', exitX: 0.5, exitY: 1, entryX: 0, entryY: 0.5 },
        { from: 'open_p', to: 'fin', exitX: 1, exitY: 0.5, entryX: 0.5, entryY: 0 },
        { from: 'open_ta', to: 'fin', exitX: 1, exitY: 0.5, entryX: 0.5, entryY: 1 },
      ],
    })
  );

  // =========================================================================
  // FIGURE 4.22 — WF-03: MODE P FUNDRAISING, PARALLEL PAY/SIGN & FUNDING CLOSE
  // =========================================================================
  file.addPage(
    buildActivityPage({
      id: 'fig-4-22-act-wf03',
      tabName: 'Figure 4.22 - Activity WF-03 Funding',
      figNo: 'Figure 4.22',
      title: 'Activity Diagram WF-03 — Mode P Fundraising, Parallel Sign & Close',
      subtitle: 'BR v1.5 (BR-056..083) · Fork/Join parallel VietQR payment & Viettel signing (CT-2026-02) · Dual open gate · UML 2.5',
      lanes: [
        { key: 'inv', label: 'Investor' },
        { key: 'op', label: 'Operator\n(Signer 1)' },
        { key: 'sys', label: 'CrabShare API\n& Jobs' },
        { key: 'ext', label: 'PSP & Viettel\n(Sandbox)' },
      ],
      nodes: [
        { key: 'i', type: 'init', lane: 'inv', x: 192 },
        { key: 'risk', lane: 'inv', x: 236, w: 172, label: 'Acknowledge Risk', sub: 'Active RiskDisclosure' },
        { key: 'res', lane: 'inv', x: 444, w: 172, label: 'Reserve Allocation', sub: 'UPDLOCK · 15m TTL' },
        { key: 'fork', type: 'fork', lane: 'inv', x: 648, h: 64 },
        { key: 'pay', lane: 'inv', x: 688, dy: -28, w: 164, label: 'Pay via VietQR', sub: 'To BatchAccount' },
        { key: 'sig2', lane: 'inv', x: 912, dy: 24, w: 168, label: 'Sign Contract (2nd)', sub: 'Order 2 → FullySigned' },

        { key: 'sig1', lane: 'op', x: 688, w: 184, label: 'Sign Contract (1st)', sub: 'Order 1 → OperatorSigned' },

        { key: 'wh', lane: 'sys', x: 688, w: 184, label: 'Reconcile Webhook', sub: 'Contribution Confirmed', focal: true },
        { key: 'close', lane: 'sys', x: 924, w: 184, label: 'FundingCloseJob', sub: 'Check MinCap & PreOrder%' },
        { key: 'd_ok', type: 'decision', lane: 'sys', x: 1148 },
        { key: 'open', lane: 'sys', x: 1216, dy: -32, w: 184, label: 'Open Batch → Sourcing', sub: 'CapitalShare · Odd refund', focal: true },
        { key: 'canc', lane: 'sys', x: 1216, dy: 34, w: 184, label: 'Cancel & Refund 100%', sub: 'Void unsigned contracts' },
        { key: 'fin', type: 'final', lane: 'sys', x: 1424 },

        { key: 'psp_s', lane: 'ext', x: 688, w: 184, label: 'HMAC Webhook / Sign', sub: 'VietQR + PDF SHA-256', dashed: true },
      ],
      edges: [
        { from: 'i', to: 'risk', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'risk', to: 'res', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'res', to: 'fork', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'fork', to: 'pay', exitX: 1, exitY: 0.25, entryX: 0, entryY: 0.5 },
        { from: 'fork', to: 'sig1', exitX: 1, exitY: 0.78, entryX: 0, entryY: 0.5 },
        { from: 'pay', to: 'psp_s', exitX: 1, exitY: 0.5, entryX: 0.85, entryY: 0, points: [[888, 140], [888, 592]] },
        { from: 'psp_s', to: 'wh', straight: true, exitX: 0.5, exitY: 0, entryX: 0.5, entryY: 1 },
        { from: 'sig1', to: 'sig2', exitX: 1, exitY: 0.5, entryX: 0.5, entryY: 1 },
        { from: 'wh', to: 'close', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'sig2', to: 'close', exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 },
        { from: 'close', to: 'd_ok', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'd_ok', to: 'open', label: '[Met]', exitX: 0.5, exitY: 0, entryX: 0, entryY: 0.5 },
        { from: 'd_ok', to: 'canc', label: '[Failed]', exitX: 0.5, exitY: 1, entryX: 0, entryY: 0.5 },
        { from: 'open', to: 'fin', exitX: 1, exitY: 0.5, entryX: 0.5, entryY: 0 },
        { from: 'canc', to: 'fin', exitX: 1, exitY: 0.5, entryX: 0.5, entryY: 1 },
      ],
    })
  );

  // =========================================================================
  // FIGURE 4.23 — WF-04: B2B SKU PRE-ORDER, TRANCHE SPLIT & DEPOSIT
  // =========================================================================
  file.addPage(
    buildActivityPage({
      id: 'fig-4-23-act-wf04',
      tabName: 'Figure 4.23 - Activity WF-04 Pre-Order',
      figNo: 'Figure 4.23',
      title: 'Activity Diagram WF-04 — B2B SKU Pre-Order, Tranches & Deposit',
      subtitle: 'BR v1.5 (BR-084..097, BR-234) · Serializable UPDLOCK anti-oversell (50 concurrent) · Haversine radius check · UML 2.5',
      lanes: [
        { key: 'cust', label: 'Customer\n(B2B Buyer)' },
        { key: 'sys', label: 'CrabShare API\n(Sales)' },
        { key: 'psp', label: 'Payment Provider\n(VietQR)' },
      ],
      nodes: [
        { key: 'i', type: 'init', lane: 'cust', x: 196 },
        { key: 'brw', lane: 'cust', x: 248, w: 184, label: 'Select Batch & SKUs', sub: 'ByCount / ByKg · MinOrder' },
        { key: 'trn', lane: 'cust', x: 472, w: 196, label: 'Split Delivery Tranches', sub: 'Σ Tranches == OrderLine' },
        { key: 'pay', lane: 'cust', x: 960, w: 184, label: 'Pay Deposit (VietQR)', sub: 'Within 15m HoldExpiresAt' },

        { key: 'chk', lane: 'sys', x: 472, w: 204, label: 'Validate & Lock Batch', sub: 'Radius ≤km · !RelatedParty\nSerializable UPDLOCK', focal: true },
        { key: 'd_q', type: 'decision', lane: 'sys', x: 720 },
        { key: 'hold', lane: 'sys', x: 788, w: 180, label: 'Create PendingDeposit', sub: 'Reserve SKU quota + QR' },
        { key: 'd_p', type: 'decision', lane: 'sys', x: 1184 },
        { key: 'conf', lane: 'sys', x: 1244, dy: -44, w: 164, label: 'Deposited / Confirmed', sub: 'Counts toward open %', focal: true },
        { key: 'exp', lane: 'sys', x: 1244, dy: 44, w: 164, label: 'ExpiryJob → Cancelled', sub: 'Release SKU quota' },
        { key: 'fin', type: 'final', lane: 'sys', x: 1424 },

        { key: 'wh', lane: 'psp', x: 960, w: 184, label: 'Send Signed Webhook', sub: 'PreorderDepositHandler', dashed: true },
      ],
      edges: [
        { from: 'i', to: 'brw', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'brw', to: 'trn', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'trn', to: 'chk', straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 },
        { from: 'chk', to: 'd_q', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'd_q', to: 'hold', label: '[Quota OK]', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'hold', to: 'pay', exitX: 0.5, exitY: 0, entryX: 0, entryY: 0.5 },
        { from: 'pay', to: 'wh', straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0, points: [[1052, 460]] },
        { from: 'wh', to: 'd_p', exitX: 1, exitY: 0.5, entryX: 0.5, entryY: 1 },
        { from: 'd_p', to: 'conf', label: '[Paid ≤15m]', exitX: 0.5, exitY: 0, entryX: 0, entryY: 0.5 },
        { from: 'd_p', to: 'exp', label: '[Timeout]', exitX: 0.5, exitY: 1, entryX: 0, entryY: 0.5 },
        { from: 'conf', to: 'fin', exitX: 1, exitY: 0.5, entryX: 0.5, entryY: 0 },
        { from: 'exp', to: 'fin', exitX: 1, exitY: 0.5, entryX: 0.5, entryY: 1 },
      ],
    })
  );

  // =========================================================================
  // FIGURE 4.24 — WF-05: SOURCING, QC INCOMING, HOLDING, IOT & EVIDENCE / SITE VISIT
  // =========================================================================
  file.addPage(
    buildActivityPage({
      id: 'fig-4-24-act-wf05',
      tabName: 'Figure 4.24 - Activity WF-05 Production',
      figNo: 'Figure 4.24',
      title: 'Activity Diagram WF-05 — Sourcing, QC Intake, Holding, IoT & Site Visit',
      subtitle: 'BR v1.5 (BR-098..149, BR-233) · ProcurementOrder → QC Incoming → BoxAssignment → Daily Care & IoT → QC SiteVisit Gate · UML 2.5',
      lanes: [
        { key: 'op', label: 'Operator\n(Web / Mobile)' },
        { key: 'qc', label: 'QC Inspector\n(Random Pool)' },
        { key: 'sys', label: 'API, IoT &\nEvidenceReviewer' },
        { key: 'adm', label: 'Platform Admin' },
      ],
      nodes: [
        { key: 'i', type: 'init', lane: 'op', x: 192 },
        { key: 'po', lane: 'op', x: 236, w: 168, label: 'Create PO & Receipt', sub: 'SupplyLot origin' },
        { key: 'box', lane: 'op', x: 644, w: 176, label: 'Box Crabs + Live Photo', sub: 'Sourcing → InProduction' },
        { key: 'care', lane: 'op', x: 868, w: 184, label: 'Daily CareLog & Events', sub: 'Mortality / Restock / Proof' },
        { key: 'reqm', lane: 'op', x: 1100, w: 164, label: 'Request Tranche', sub: 'Receipt / MidCycle' },

        { key: 'qci', lane: 'qc', x: 432, w: 184, label: 'Incoming Inspection', sub: 'Accept → CrabUnit (CU...)', focal: true },
        { key: 'visit', lane: 'qc', x: 868, w: 196, label: 'Mid-Cycle Site Visit', sub: 'Live photo + GPS ≤2,000m', focal: true },

        { key: 'iot', lane: 'sys', x: 644, w: 184, label: 'Ingest IoT & Hash Check', sub: 'ESP32 Water · SHA-256 / pHash' },
        { key: 'rev', lane: 'sys', x: 868, w: 196, label: 'Flag & Review Evidence', sub: 'Alerts + EvidenceReviewer' },

        { key: 'rel', lane: 'adm', x: 1100, w: 204, label: 'Verify Gate & Release', sub: 'SiteVisit + CareLogs OK', focal: true },
        { key: 'fin', type: 'final', lane: 'adm', x: 1368 },
      ],
      edges: [
        { from: 'i', to: 'po', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'po', to: 'qci', label: 'assign QC', exitX: 0.5, exitY: 1, entryX: 0, entryY: 0.5 },
        { from: 'qci', to: 'box', label: 'Completed', exitX: 1, exitY: 0.5, entryX: 0.5, entryY: 1 },
        { from: 'box', to: 'care', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'box', to: 'iot', dashed: true, straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 },
        { from: 'iot', to: 'rev', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'care', to: 'visit', label: 'mid-cycle', straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 },
        { from: 'care', to: 'reqm', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'visit', to: 'rel', label: 'report filed', exitX: 1, exitY: 0.5, entryX: 0.25, entryY: 0 },
        { from: 'rev', to: 'rel', label: 'no open flags', exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'reqm', to: 'rel', straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 },
        { from: 'rel', to: 'fin', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
      ],
    })
  );

  // =========================================================================
  // FIGURE 4.25 — WF-06: GRADEAI, 2-LAYER QC, ALLOCATION, 2-WEIGH DELIVERY & CLAIMS
  // =========================================================================
  file.addPage(
    buildActivityPage({
      id: 'fig-4-25-act-wf06',
      tabName: 'Figure 4.25 - Activity WF-06 Delivery',
      figNo: 'Figure 4.25',
      title: 'Activity Diagram WF-06 — GradeAI Grading, 2-Weigh Delivery & Claims',
      subtitle: 'BR v1.5 (BR-150..182, BR-223..231) · Pi GradeAI → 2-Layer QC → Auto-Allocation → 2-Weigh Acceptance → Claims / DirectSales · UML 2.5',
      lanes: [
        { key: 'op', label: 'Operator &\nGradeAI Pi' },
        { key: 'qc', label: 'QC Inspector\n(1st & 2nd)' },
        { key: 'sys', label: 'CrabShare API\n& DeliveryJob' },
        { key: 'cust', label: 'Customer\n(B2B Buyer)' },
      ],
      nodes: [
        { key: 'i', type: 'init', lane: 'op', x: 192 },
        { key: 'meas', lane: 'op', x: 236, w: 188, label: 'Run GradeAI Session', sub: 'Scale + White/Red Cam' },
        { key: 'disp', lane: 'op', x: 756, w: 184, label: 'Dispatch Shipment', sub: 'Weigh-1 + QR TraceCode' },
        { key: 'dsale', lane: 'op', x: 1004, w: 184, label: 'Direct / Final Order', sub: 'LowGrade / Surplus ≥Floor' },

        { key: 'qcd', lane: 'qc', x: 468, w: 196, label: 'Approve / Hold / Reject', sub: 'Hold → 2nd QC (≠ 1st)', focal: true },

        { key: 'ai', lane: 'sys', x: 236, w: 188, label: 'CarapaceAI + GradeEngine', sub: 'C=m/CL³ · T/SCFA rules' },
        { key: 'alloc', lane: 'sys', x: 524, w: 184, label: 'Auto-Allocate CrabUnit', sub: 'Earliest DueDate · Selling', focal: true },
        { key: 'inv', lane: 'sys', x: 1004, w: 184, label: 'Issue Invoice & Balance QR', sub: 'GoodsValue − Deposit' },
        { key: 'comp', lane: 'sys', x: 1244, w: 164, label: 'Complete & RevenueLine', sub: '72h window closed', focal: true },
        { key: 'fin', type: 'final', lane: 'sys', x: 1424 },

        { key: 'acc', lane: 'cust', x: 756, w: 196, label: 'Weigh-2 & Confirm Accept', sub: 'Or Refuse → Forfeited' },
        { key: 'clm', lane: 'cust', x: 1004, w: 184, label: 'Pay Balance / 72h Claim', sub: 'Scan QR · Rate Order' },
      ],
      edges: [
        { from: 'i', to: 'meas', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'meas', to: 'ai', straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 },
        { from: 'ai', to: 'qcd', label: 'proposed', exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'qcd', to: 'alloc', label: '[Approved]', straight: true, exitX: 0.5, exitY: 1, entryX: 0.4, entryY: 0 },
        { from: 'alloc', to: 'disp', label: 'tranche ready', exitX: 1, exitY: 0.5, entryX: 0.5, entryY: 1 },
        { from: 'disp', to: 'acc', straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 },
        { from: 'acc', to: 'inv', label: '[Confirmed]', exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'inv', to: 'clm', straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 },
        { from: 'dsale', to: 'comp', label: 'paid', exitX: 1, exitY: 0.5, entryX: 0.5, entryY: 0 },
        { from: 'clm', to: 'comp', label: 'paid & 72h ok', exitX: 1, exitY: 0.5, entryX: 0.5, entryY: 1 },
        { from: 'comp', to: 'fin', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
      ],
    })
  );

  // =========================================================================
  // FIGURE 4.26 — WF-07: COLLECTIVE VOTE, READINESS & P/T/A SETTLEMENT PAYOUT
  // =========================================================================
  file.addPage(
    buildActivityPage({
      id: 'fig-4-26-act-wf07',
      tabName: 'Figure 4.26 - Activity WF-07 Settlement',
      figNo: 'Figure 4.26',
      title: 'Activity Diagram WF-07 — Collective Votes & P/T/A Settlement Payout',
      subtitle: 'BR v1.5 (BR-183..211) · Capital-weighted vote → 6 Readiness Gates → SettlementEngine → 7d Feedback → Ledger Reconciliation · UML 2.5',
      lanes: [
        { key: 'inv', label: 'Investors &\nOperator' },
        { key: 'sys', label: 'ReadinessJob &\nSettlementEngine' },
        { key: 'adm', label: 'Platform Admin' },
        { key: 'psp', label: 'Payment Provider\n(Payouts)' },
      ],
      nodes: [
        { key: 'i', type: 'init', lane: 'inv', x: 192 },
        { key: 'vote', lane: 'inv', x: 240, w: 196, label: 'Cast Weighted Vote', sub: 'Optional: EarlyLiq / Surplus', dashed: true },
        { key: 'fb', lane: 'inv', x: 840, w: 196, label: 'Review Statement (7d)', sub: 'Submit Feedback (Mode P)' },

        { key: 'ready', lane: 'sys', x: 484, w: 196, label: 'Verify 6 Readiness Gates', sub: '→ AwaitingSettlement', focal: true },
        { key: 'calc', lane: 'sys', x: 720, w: 196, label: 'Compute Settlement', sub: 'P: Pool, Tier, LossCap, LR\nT: Margin · A: Commission', focal: true },
        { key: 'close', lane: 'sys', x: 1244, w: 156, label: 'Mark PaidOut → Closed', sub: 'Batch & Account Closed', focal: true },
        { key: 'fin', type: 'final', lane: 'sys', x: 1424 },

        { key: 'prop', lane: 'adm', x: 720, w: 196, label: 'Propose & Answer Feedback', sub: 'Draft → Proposed ⇄ Disputed' },
        { key: 'app', lane: 'adm', x: 1004, w: 204, label: 'Approve & Reconcile', sub: 'LedgerBalance == Required\nLocks Settlement Tables', focal: true },

        { key: 'pay', lane: 'psp', x: 1004, w: 204, label: 'Execute PaymentInstructions', sub: 'PlatformFee · Op · Investors · Supp', dashed: true },
      ],
      edges: [
        { from: 'i', to: 'vote', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'vote', to: 'ready', exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'ready', to: 'calc', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'calc', to: 'prop', straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 },
        { from: 'prop', to: 'fb', label: '[Mode P]', exitX: 0.85, exitY: 0, entryX: 0.5, entryY: 1 },
        { from: 'fb', to: 'app', label: '7d ended', exitX: 1, exitY: 0.5, entryX: 0.5, entryY: 0 },
        { from: 'prop', to: 'app', label: '[Mode T/A]', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'app', to: 'pay', straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 },
        { from: 'pay', to: 'close', label: 'all Succeeded', exitX: 1, exitY: 0.5, entryX: 0.5, entryY: 1 },
        { from: 'close', to: 'fin', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
      ],
    })
  );

  return file;
}

if (require.main === module) {
  const driveOut = path.resolve('D:/crabshare-work/CrabShare_Diagrams_v4_Drive/02_SDD_Report4/CrabShare_Activity_Diagrams.drawio');
  const file = buildAllActivities();
  const errs = file.writeTo(driveOut);
  console.log(`Generated (${file.pages.length} pages): ${driveOut}`);
  if (errs.length) {
    console.error('VALIDATION ERRORS:\n' + errs.join('\n'));
    process.exit(1);
  } else {
    console.log('Geometry & bounds validation: PASSED (0 errors)');
  }
}

module.exports = { buildAllActivities };
