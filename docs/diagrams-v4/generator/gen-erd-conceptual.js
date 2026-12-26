'use strict';
/**
 * CrabShare Conceptual ERD (v4.0 — Pure Monochrome · Crow's Foot · 100% English)
 * Chuẩn Conceptual ERD học thuật (Report 3 — SRS §3.2):
 *  - Business entity names (PascalCase), NO surrogate PK/FK or SQL data types
 *  - Underlined business identifier + key business attributes + Crow's Foot cardinality
 *  - Figure 3.8: Core Conceptual ERD (28 core entities across 6 visual domain zones, direct Entity-to-Entity Crow's Foot + M:N)
 *  - Figures 3.8.1 .. 3.8.8: 8 Detailed Domain Conceptual ERDs (Areas A–H) with Cross-Area Reference Anchors («ref · Area X»)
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

/** Helper vẽ 1 thực thể gọn trên Core Conceptual ERD (Figure 3.8) */
function addCoreEntityNode(page, key, name, subLines, x, y, w = 176, h = 64, opts = {}) {
  const isCore = opts.core === true;
  const isPlanned = opts.planned === true;
  const html =
    `<div style="line-height:1.25;">` +
    `<div style="font-size:11.5px;font-weight:700;color:${isCore ? COLOR.WHITE : COLOR.BLACK};">${escText(name)}</div>` +
    (subLines
      ? `<div style="font-size:9px;color:${isCore ? '#E5E7EB' : COLOR.INK_SUB};margin-top:3px;">${subLines.split('\n').map(escText).join('<br/>')}</div>`
      : '') +
    `</div>`;
  return page.vertex(
    html,
    styleStr({
      rounded: 0,
      whiteSpace: 'wrap',
      html: 1,
      fillColor: isCore ? COLOR.BLACK : isPlanned ? COLOR.PAPER_SOFT : COLOR.WHITE,
      strokeColor: isPlanned ? COLOR.INK_MUTED : COLOR.BLACK,
      strokeWidth: isCore ? 1.8 : 1.25,
      dashed: isPlanned ? 1 : 0,
      dashPattern: isPlanned ? '4 3' : '',
      fontFamily: FONT_MAIN,
      align: 'center',
      verticalAlign: 'middle',
      spacing: 4,
    }),
    x,
    y,
    w,
    h,
    { key }
  );
}

/** Helper tạo 1 trang Conceptual ERD chi tiết cho từng Area A–H */
function buildConceptualAreaPage(cfg) {
  const W = cfg.width ?? 1480;
  const H = cfg.height ?? 920;
  const page = new DiagramPage(cfg.id, cfg.tabName, W, H);

  page.addHeader(cfg.figNo, cfg.title, cfg.subtitle);

  for (const e of cfg.entities) {
    const rows = e.attrs.map((a, idx) => ({
      name: a.replace(/^\*/, ''),
      pk: a.startsWith('*'), // business identifier (underlined in Conceptual ERD)
      bold: idx === 0 && a.startsWith('*'),
    }));
    page.addErTable(e.key, e.name, rows, e.x, e.y, e.w ?? 268, {
      core: e.core,
      legacy: e.planned || e.ref,
      subtitle: e.ref ? `«ref · ${e.ref}»` : e.sub,
      rowH: 19,
    });
  }

  for (const r of cfg.rels) {
    page.addCrowEdge(r.from, r.to, r.fromCard, r.toCard, r.label, {
      status: r.status ?? (r.refEdge ? 'sandbox' : undefined),
      exitX: r.exitX,
      exitY: r.exitY,
      entryX: r.entryX,
      entryY: r.entryY,
      points: r.points,
      relX: r.relX,
      offset: r.offset ?? [0, -10],
    });
  }

  page.addBottomChrome(
    cfg.legend ??
      `<b>Conceptual ERD Notation (Crow's Foot):</b> Business entities &amp; key attributes only (no surrogate PK/FK or SQL types). ` +
        `<u>Underlined</u> = Business identifier &nbsp;|&nbsp; <b>Black header</b> = Area anchor entity &nbsp;|&nbsp; ` +
        `<b>Dashed «ref · Area X»</b> = Cross-area anchor entity &nbsp;|&nbsp; <b>Dashed «planned»</b> = Roadmap (Register v1.7).`
  );
  return page;
}

function buildAllConceptualErd() {
  const file = new DrawioFile();

  // =========================================================================
  // FIGURE 3.8 — CORE CONCEPTUAL ERD (28 CORE BUSINESS ENTITIES · ENTITY-TO-ENTITY)
  // =========================================================================
  {
    const p = new DiagramPage('fig-3-8-cerd-overview', 'Figure 3.8 - Conceptual ERD Overview', 1800, 1060);
    p.addHeader(
      'Figure 3.8',
      'Core Conceptual ERD — Enterprise Business Data Model (28 Core Entities)',
      'Direct entity-to-entity Crow\'s Foot relationships (incl. Conceptual M:N resolved in Logical ERD Fig 4.6) · BR v1.5 + V027–V033 · Detailed Areas in Fig 3.8.1–3.8.8'
    );

    // 6 dashed domain boundary backdrops (zones layer)
    p.vertex('AREA A · IDENTITY & UNIFIED PARTY (Fig 3.8.1)', STYLES.zone(), 36, 80, 372, 396, { key: 'zA', layer: 'zones', rawHtml: false, trackBox: false });
    p.vertex('AREA B · COMMERCIAL BATCH, COSTING & OFFERS (Fig 3.8.2)', STYLES.zone(), 432, 80, 624, 396, { key: 'zB', layer: 'zones', rawHtml: false, trackBox: false });
    p.vertex('AREA C · FUNDRAISING, CONTRACTS & LEDGER (Fig 3.8.3)', STYLES.zone(), 1080, 80, 696, 396, { key: 'zC', layer: 'zones', rawHtml: false, trackBox: false });
    p.vertex('AREAS D & F · SOURCING, HOLDING, IOT & EVIDENCE (Fig 3.8.4 & 3.8.6)', STYLES.zone(), 36, 548, 732, 412, { key: 'zDF', layer: 'zones', rawHtml: false, trackBox: false });
    p.vertex('AREAS E & G · GRADEAI GRADING & B2B ORDERS (Fig 3.8.5 & 3.8.7)', STYLES.zone(), 792, 548, 632, 412, { key: 'zEG', layer: 'zones', rawHtml: false, trackBox: false });
    p.vertex('AREA H · VOTES & SETTLEMENT (Fig 3.8.8)', STYLES.zone(), 1448, 548, 328, 412, { key: 'zH', layer: 'zones', rawHtml: false, trackBox: false });

    // --- AREA A (4 entities) ---
    addCoreEntityNode(p, 'user', 'UserAccount', 'email · 6 RBAC roles\nprofile setup status', 48, 124, 144, 64);
    addCoreEntityNode(p, 'kyc', 'KycCheck & Handoff', 'eKYC verdict · QR 5m TTL\nno ID photo stored', 48, 260, 144, 64);
    addCoreEntityNode(p, 'party', 'Party', 'party code (DT...)\nIndiv / Org · 5 PartnerRoles', 220, 192, 160, 76, { core: true });
    addCoreEntityNode(p, 'pdoc', 'PartyDocument & Site', 'legal PDF (Cloudinary)\nGPS farm/delivery sites', 220, 380, 160, 64);

    // --- AREA B (5 entities) ---
    addCoreEntityNode(p, 'batch', 'CommercialBatch', 'batch code · Modes P / T / A\n14 states · floor price', 468, 192, 196, 76, { core: true });
    addCoreEntityNode(p, 'cost', 'StandardCostPlan', 'locked version · items\nMortalityReserve · tranches', 452, 380, 172, 64);
    addCoreEntityNode(p, 'cact', 'CostActual', 'append-only voucher\ncategory · fault exclusion', 672, 380, 160, 64);
    addCoreEntityNode(p, 'offer', 'Offer (Batch SKU)', 'unit price/kg · offered qty\nconversion weight (g)', 768, 124, 172, 64);
    addCoreEntityNode(p, 'spec', 'ProductSpecification', 'SKU · species · M/L/XL\nSPECIAL / G1 grade', 868, 264, 172, 64);

    // --- AREA C (5 entities) ---
    addCoreEntityNode(p, 'contrib', 'CapitalContribution', 'pledged VND · 15m hold\nshare % · Confirmed', 1108, 124, 180, 64);
    addCoreEntityNode(p, 'contract', 'InvestmentContract', 'CT-2026-02 · SHA-256 PDF\nsequential Op → Inv sign', 1372, 124, 184, 64);
    addCoreEntityNode(p, 'bacc', 'BatchAccount', 'virtual escrow account\nOpen / Closed ledger', 1108, 268, 180, 64);
    addCoreEntityNode(p, 'tranche', 'DisbursementTranche', 'Receipt / MidCycle / Settle\nSiteVisit & flag gates', 1372, 268, 184, 64);
    addCoreEntityNode(p, 'ptxn', 'PaymentTransaction', 'VietQR · HMAC webhook\nPaymentApplication cap', 1580, 380, 176, 64);

    // --- AREAS D & F (6 entities) ---
    addCoreEntityNode(p, 'po', 'ProcurementOrder', 'PO no · Supplier party\nordered qty · unit price', 52, 596, 164, 64);
    addCoreEntityNode(p, 'slot', 'SupplyLot & Receipt', 'origin lot · GoodsReceipt\n100% QC intake', 276, 596, 176, 64);
    addCoreEntityNode(p, 'crab', 'CrabUnit', 'CU code · GradeAI tag\n10 inventory states', 520, 592, 188, 72, { core: true });
    addCoreEntityNode(p, 'hold', 'HoldingOperation', 'RAS PhysicalSlot boxes\ndaily CareLogs · mortality', 52, 824, 176, 64);
    addCoreEntityNode(p, 'dev', 'Device (Pi / ESP32)', 'WaterSensor · RailCam\nGradeAI Pi · Commands', 284, 824, 180, 64);
    addCoreEntityNode(p, 'evid', 'Evidence & SiteVisit', 'SHA-256 / pHash proof\nGPS ≤2km · Alerts', 524, 824, 184, 64);

    // --- AREAS E & G (5 entities) ---
    addCoreEntityNode(p, 'mses', 'MeasurementSession', 'Pi GradeAI · scale ≤0.2g\nWhite/Red Carapace AI', 816, 596, 188, 64);
    addCoreEntityNode(p, 'gdec', 'GradeDecision', 'T/SCFA 0014-2024 rules\n1st & 2nd QC approval', 816, 824, 188, 64);
    addCoreEntityNode(p, 'ord', 'SalesOrder', 'PreOrder / Invoiced / Final\ndeposit % · QR trace', 1148, 596, 188, 64);
    addCoreEntityNode(p, 'dtr', 'DeliveryTranche', 'split due date · SKU qty\nauto crab allocation', 1148, 712, 188, 60);
    addCoreEntityNode(p, 'ship', 'Shipment & Claim', '2-weigh accept · Invoice\n72h claim · rating', 1148, 828, 188, 64);

    // --- AREA H (3 entities) ---
    addCoreEntityNode(p, 'vote', 'CollectiveDecision', 'EarlyLiquidation / Surplus\ncapital-weighted Vote', 1472, 596, 204, 64);
    addCoreEntityNode(p, 'rev', 'RevenueLine', 'append-only net VND\nPreOrder / Direct / Forfeit', 1472, 712, 204, 60);
    addCoreEntityNode(p, 'settle', 'BatchSettlement', 'Modes P / T / A · 7d review\nPayouts · SHA-256 Audit', 1472, 824, 204, 72, { core: true });

    // === DIRECT ENTITY-TO-ENTITY CROW'S FOOT RELATIONSHIPS ===
    // Area A internal
    p.addCrowEdge('user', 'party', 'ERzeroToMany', 'ERmandOne', 'acts for', { exitX: 1, exitY: 0.5, entryX: 0.35, entryY: 0, points: [[274, 156]], offset: [0, -10] });
    p.addCrowEdge('user', 'kyc', 'ERmandOne', 'ERzeroToMany', 'verifies', { exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0, offset: [-26, 0] });
    p.addCrowEdge('party', 'pdoc', 'ERmandOne', 'ERzeroToMany', 'submits / owns', { exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0, offset: [44, 0] });

    // Area A <-> Area B (True Conceptual M:N!)
    p.addCrowEdge('party', 'batch', 'ERoneToMany', 'ERzeroToMany', 'joins (M:N)', { exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5, offset: [0, -14] });

    // Area B internal
    p.addCrowEdge('batch', 'cost', 'ERmandOne', 'ERoneToMany', 'budgeted by', { exitX: 0.35, exitY: 1, entryX: 0.5, entryY: 0, offset: [-38, 0] });
    p.addCrowEdge('batch', 'cact', 'ERmandOne', 'ERzeroToMany', 'incurs', { exitX: 0.68, exitY: 1, entryX: 0.5, entryY: 0, points: [[601, 316], [752, 316]], offset: [0, -10] });
    p.addCrowEdge('batch', 'offer', 'ERmandOne', 'ERoneToMany', 'publishes', { exitX: 0.78, exitY: 0, entryX: 0, entryY: 0.5, points: [[621, 156]], offset: [0, -10] });
    p.addCrowEdge('spec', 'offer', 'ERmandOne', 'ERzeroToMany', 'defines SKU', { exitX: 0.5, exitY: 0, entryX: 0.85, entryY: 1, points: [[954, 224], [914, 224]], offset: [32, 0] });

    // Area B <-> Area C & Area C internal
    p.addCrowEdge('batch', 'contrib', 'ERmandOne', 'ERzeroToMany', 'funded by [P]', { exitX: 1, exitY: 0.25, entryX: 0, entryY: 0.5, points: [[696, 211], [696, 108], [1072, 108], [1072, 156]], offset: [0, -10] });
    p.addCrowEdge('batch', 'bacc', 'ERmandOne', 'ERmandOne', 'owns escrow', { exitX: 1, exitY: 0.62, entryX: 0, entryY: 0.5, points: [[724, 239], [724, 336], [1068, 336], [1068, 300]], offset: [0, 12] });
    p.addCrowEdge('contrib', 'contract', 'ERmandOne', 'ERzeroToOne', 'signed via', { exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5, offset: [0, -12] });
    p.addCrowEdge('bacc', 'tranche', 'ERmandOne', 'ERzeroToMany', 'disburses', { exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5, offset: [0, -12] });
    p.addCrowEdge('bacc', 'ptxn', 'ERmandOne', 'ERzeroToMany', 'reconciles', { exitX: 0.5, exitY: 1, entryX: 0, entryY: 0.5, points: [[1198, 412]], offset: [0, -10] });
    p.addCrowEdge('tranche', 'ptxn', 'ERzeroToOne', 'ERzeroToMany', 'pays out', { exitX: 1, exitY: 0.5, entryX: 0.5, entryY: 0, points: [[1668, 300]], offset: [0, -10] });

    // Cross-row spine corridors (y = 492, 514, 530 — zero zone-title crossings!)
    p.addCrowEdge('batch', 'po', 'ERmandOne', 'ERzeroToMany', 'sources via', { exitX: 0.12, exitY: 1, entryX: 0, entryY: 0.45, points: [[492, 348], [416, 348], [416, 498], [18, 498], [18, 625]], relX: 0.08, offset: [0, -10] });
    p.addCrowEdge('batch', 'ord', 'ERmandOne', 'ERzeroToMany', 'pre-ordered via', { exitX: 1, exitY: 0.88, entryX: 0.55, entryY: 0, points: [[696, 259], [696, 356], [852, 356], [852, 514], [1251, 514]], offset: [0, -10] });
    p.addCrowEdge('batch', 'vote', 'ERmandOne', 'ERzeroToMany', 'governed by [P]', { exitX: 0.92, exitY: 1, entryX: 0.86, entryY: 0, points: [[648, 492], [1648, 492]], relX: 0.12, offset: [0, -10] });
    p.addCrowEdge('bacc', 'settle', 'ERmandOne', 'ERzeroToMany', 'settles & pays', { exitX: 0.85, exitY: 1, entryX: 1, entryY: 0.72, points: [[1260, 530], [1758, 530], [1758, 876]], relX: -0.35, offset: [0, -10] });

    // Areas D & F internal
    p.addCrowEdge('po', 'slot', 'ERmandOne', 'ERoneToMany', 'received as', { exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5, offset: [0, -12] });
    p.addCrowEdge('slot', 'crab', 'ERmandOne', 'ERzeroToMany', 'registers', { exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5, offset: [0, -12] });
    p.addCrowEdge('hold', 'crab', 'ERzeroToOne', 'ERzeroToMany', 'houses in box', { exitX: 0.5, exitY: 0, entryX: 0.25, entryY: 1, points: [[134, 736], [568, 736]], offset: [0, -10] });
    p.addCrowEdge('dev', 'hold', 'ERzeroToMany', 'ERzeroToOne', 'monitors', { exitX: 0, exitY: 0.5, entryX: 1, entryY: 0.5, offset: [0, -12] });
    p.addCrowEdge('crab', 'evid', 'ERmandOne', 'ERzeroToMany', 'proved by', { exitX: 0.65, exitY: 1, entryX: 0.5, entryY: 0, points: [[644, 736], [616, 736]], offset: [32, 0] });

    // Area D -> Area E -> Area G
    p.addCrowEdge('crab', 'mses', 'ERmandOne', 'ERzeroToMany', 'measured in', { exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5, offset: [0, -12] });
    p.addCrowEdge('mses', 'gdec', 'ERmandOne', 'ERzeroToMany', 'proposes', { exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0, offset: [-32, 0] });
    p.addCrowEdge('gdec', 'dtr', 'ERzeroToMany', 'ERzeroToOne', 'allocated to', { exitX: 1, exitY: 0.35, entryX: 0, entryY: 0.5, points: [[1072, 846], [1072, 742]], offset: [-26, 0] });

    // Area G internal
    p.addCrowEdge('ord', 'dtr', 'ERmandOne', 'ERoneToMany', 'split into', { exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0, offset: [32, 0] });
    p.addCrowEdge('dtr', 'ship', 'ERmandOne', 'ERzeroToOne', 'delivered by', { exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0, offset: [36, 0] });

    // Area G -> Area H & Area H internal
    p.addCrowEdge('ship', 'rev', 'ERmandOne', 'ERzeroToMany', 'records net', { exitX: 1, exitY: 0.35, entryX: 0, entryY: 0.5, points: [[1412, 850], [1412, 742]], offset: [0, -10] });
    p.addCrowEdge('rev', 'settle', 'ERoneToMany', 'ERmandOne', 'aggregates', { exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0, offset: [34, 0] });
    p.addCrowEdge('vote', 'settle', 'ERzeroToMany', 'ERzeroToOne', 'triggers exit', { exitX: 1, exitY: 0.5, entryX: 1, entryY: 0.28, points: [[1712, 628], [1712, 844]], offset: [0, 0] });

    p.addBottomChrome(
      `<b>Core Conceptual ERD (Crow's Foot · 28 Entities):</b> Shows direct business relationships without surrogate PK/FK or SQL types. ` +
        `<b>Black box</b> = Enterprise spine entities (<code>Party</code>, <code>CommercialBatch</code>, <code>CrabUnit</code>, <code>BatchSettlement</code>). ` +
        `M:N relationships are normalized into associative tables in Logical ERD (<code>Fig 4.6</code>) and expanded to all 88 active entities in <code>Fig 3.8.1–3.8.8</code>.`
    );
    file.addPage(p);
  }

  // =========================================================================
  // FIGURE 3.8.1 — AREA A: IDENTITY, UNIFIED PARTY & QR KYC
  // =========================================================================
  file.addPage(
    buildConceptualAreaPage({
      id: 'fig-3-8-1-cerd-a',
      tabName: 'Figure 3.8.1 - Conceptual ERD Area A',
      figNo: 'Figure 3.8.1',
      title: 'Conceptual ERD — Area A: Identity, Unified Party & QR KYC',
      subtitle: 'Unified Party model (V018), legal docs (V027), B2B profile (V032), QR KYC (V033), Google OIDC (V034), 3 PartyTypes (V035)',
      entities: [
        { key: 'user', name: 'UserAccount', x: 100, y: 112, w: 272, attrs: ['*email', 'google subject (OIDC · V034)', 'display name & phone', 'roles (6 RBAC codes)', 'customer profile completed at'] },
        { key: 'kyc', name: 'KycCheck', x: 100, y: 344, w: 272, attrs: ['*check reference', 'check type (eKYC / Exception)', 'extracted legal name', 'verification verdict'] },
        { key: 'handoff', name: 'KycHandoff', x: 100, y: 544, w: 272, attrs: ['*token hash (5-min TTL)', 'status (Pending/Claimed/Expired)', 'claimed at'] },
        { key: 'party', name: 'Party', core: true, x: 564, y: 112, w: 288, attrs: ['*party code (DT...)', 'party type (Individual/Household/Company)', 'legal name & tax code', 'representative name', 'verification status', 'is platform flag'] },
        { key: 'payout', name: 'PayoutAccount', x: 564, y: 356, w: 288, attrs: ['*masked account no', 'bank code & holder name', 'name match status', 'account status'] },
        { key: 'rel', name: 'RelatedParty', x: 564, y: 552, w: 288, attrs: ['*declaration record', 'related legal name', 'relationship kind', 'ID digest & last 4 digits'] },
        { key: 'role', name: 'PartnerRole', x: 1044, y: 104, w: 280, attrs: ['*role assignment', 'role type (Farmer/Inv/Cust/Supp/Offtake)', 'effective from / to', 'status'] },
        { key: 'site', name: 'PartySite', x: 1044, y: 296, w: 280, attrs: ['*site label', 'site type (Farm/QcStation/Warehouse/Deliv)', 'address & GPS (lat, lng)', 'status'] },
        { key: 'doc', name: 'PartyDocument', x: 1044, y: 488, w: 280, attrs: ['*document record', 'doc type (BizReg/License/Auth)', 'file URI (Cloudinary)', 'uploaded at'] },
        { key: 'batch_ref', name: 'CommercialBatch', ref: 'Area B', x: 1044, y: 688, w: 280, attrs: ['*batch code', 'batch mode (P / T / A)', 'Operator / Investor / Buyer / Supplier'] },
      ],
      rels: [
        { from: 'user', to: 'party', fromCard: 'ERzeroToMany', toCard: 'ERmandOne', label: 'acts for', exitX: 1, exitY: 0.45, entryX: 0, entryY: 0.45 },
        { from: 'party', to: 'role', fromCard: 'ERmandOne', toCard: 'ERoneToMany', label: 'holds roles', exitX: 1, exitY: 0.3, entryX: 0, entryY: 0.5 },
        { from: 'party', to: 'site', fromCard: 'ERmandOne', toCard: 'ERzeroToMany', label: 'owns sites', exitX: 1, exitY: 0.62, entryX: 0, entryY: 0.35, points: [[948, 224], [948, 344]] },
        { from: 'party', to: 'doc', fromCard: 'ERmandOne', toCard: 'ERzeroToMany', label: 'submits legal docs', exitX: 1, exitY: 0.85, entryX: 0, entryY: 0.35, points: [[920, 264], [920, 536]] },
        { from: 'party', to: 'payout', fromCard: 'ERmandOne', toCard: 'ERzeroToMany', label: 'receives payout via', exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 },
        { from: 'party', to: 'rel', fromCard: 'ERmandOne', toCard: 'ERzeroToMany', label: 'declares conflicts', exitX: 0.18, exitY: 1, entryX: 0.18, entryY: 0, points: [[516, 320], [516, 592]] },
        { from: 'user', to: 'kyc', fromCard: 'ERmandOne', toCard: 'ERzeroToMany', label: 'verifies identity', exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 },
        { from: 'user', to: 'handoff', fromCard: 'ERmandOne', toCard: 'ERzeroToMany', label: 'opens QR', exitX: 0.15, exitY: 1, entryX: 0.15, entryY: 0, points: [[48, 304], [48, 600]], offset: [0, 0] },
        { from: 'party', to: 'batch_ref', fromCard: 'ERoneToMany', toCard: 'ERzeroToMany', label: 'participates in (M:N)', refEdge: true, exitX: 0.85, exitY: 1, entryX: 0, entryY: 0.5, points: [[904, 304], [904, 748]], relX: 0.78, offset: [0, -10] },
      ],
    })
  );

  // =========================================================================
  // FIGURE 3.8.2 — AREA B: COMMERCIAL BATCH, COST PLAN & SKU OFFERS
  // =========================================================================
  file.addPage(
    buildConceptualAreaPage({
      id: 'fig-3-8-2-cerd-b',
      tabName: 'Figure 3.8.2 - Conceptual ERD Area B',
      figNo: 'Figure 3.8.2',
      title: 'Conceptual ERD — Area B: Commercial Batch, Cost Plan & SKU Offers',
      subtitle: 'Batch Modes P / T / A, locked Standard Cost, Actual Cost, Remuneration Tiers, Offers + Cross-area links',
      height: 940,
      entities: [
        { key: 'party_ref', name: 'Party', ref: 'Area A', x: 88, y: 104, w: 276, attrs: ['*party code (DT...)', 'Operator / Investor / Buyer / Supplier'] },
        { key: 'part', name: 'BatchParticipant', x: 88, y: 268, w: 276, attrs: ['*participation', 'role (Executor/Investor/Cust/Supp/Offtake)', 'approval status'] },
        { key: 'rem', name: 'RemunerationTier', x: 88, y: 452, w: 276, attrs: ['*tier band', 'survival rate min% – max%', 'remuneration share %'] },
        { key: 'costv', name: 'StandardCostVersion', x: 88, y: 644, w: 276, attrs: ['*version no', 'seed quantity (locked)', 'total batch cost', 'status (Draft..Locked)'] },
        { key: 'batch', name: 'CommercialBatch', core: true, x: 548, y: 104, w: 312, attrs: ['*batch code', 'batch mode (P / T / A)', 'crab species & has holding', 'planned / funded quantity', 'standard cost per crab', 'settlement basis & floor price', 'batch status (14 active states)'] },
        { key: 'psug', name: 'PriceSuggestion', planned: true, x: 548, y: 372, w: 312, attrs: ['*seasonal range «planned»', 'species & festival window', 'min–max reference price'] },
        { key: 'costi', name: 'StandardCostItem', x: 548, y: 644, w: 312, attrs: ['*cost line', 'category (incl. MortalityReserve)', 'amount & cost bearer', 'milestone tranche plan (%)'] },
        { key: 'offer', name: 'Offer', x: 1044, y: 104, w: 296, attrs: ['*batch SKU offer', 'unit price per kg', 'offered quantity & min order', 'conversion weight (g)'] },
        { key: 'spec', name: 'ProductSpecification', x: 1044, y: 308, w: 296, attrs: ['*spec code (SKU)', 'species · size (M/L/XL/OUT)', 'grade (SPECIAL / G1)', 'status (Active / Retired)'] },
        { key: 'actual', name: 'CostActual', x: 1044, y: 500, w: 296, attrs: ['*voucher ref (append-only)', 'category & amount', 'supporting document URI', 'fault exclusion flag'] },
        { key: 'grs_ref', name: 'GradeRuleSet', ref: 'Area E', x: 1044, y: 700, w: 296, attrs: ['*T/SCFA 0014-2024 version', 'locked at batch approval'] },
      ],
      rels: [
        { from: 'party_ref', to: 'part', fromCard: 'ERmandOne', toCard: 'ERzeroToMany', label: 'joins as', refEdge: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 },
        { from: 'batch', to: 'part', fromCard: 'ERmandOne', toCard: 'ERoneToMany', label: 'involves parties', exitX: 0, exitY: 0.35, entryX: 1, entryY: 0.45, points: [[460, 176], [460, 324]] },
        { from: 'batch', to: 'rem', fromCard: 'ERmandOne', toCard: 'ERzeroToMany', label: 'tiered reward (P)', exitX: 0, exitY: 0.65, entryX: 1, entryY: 0.45, points: [[432, 236], [432, 504]] },
        { from: 'batch', to: 'costv', fromCard: 'ERmandOne', toCard: 'ERoneToMany', label: 'budgeted by', exitX: 0, exitY: 0.88, entryX: 1, entryY: 0.3, points: [[404, 284], [404, 688]] },
        { from: 'costv', to: 'costi', fromCard: 'ERmandOne', toCard: 'ERoneToMany', label: 'breaks down into', exitX: 1, exitY: 0.55, entryX: 0, entryY: 0.55 },
        { from: 'batch', to: 'actual', fromCard: 'ERmandOne', toCard: 'ERzeroToMany', label: 'records actuals', exitX: 0.82, exitY: 1, entryX: 0, entryY: 0.4, points: [[804, 336], [960, 336], [960, 560]] },
        { from: 'batch', to: 'offer', fromCard: 'ERmandOne', toCard: 'ERoneToMany', label: 'publishes offers', exitX: 1, exitY: 0.35, entryX: 0, entryY: 0.45 },
        { from: 'spec', to: 'offer', fromCard: 'ERmandOne', toCard: 'ERzeroToMany', label: 'defines SKU of', exitX: 0.5, exitY: 0, entryX: 0.5, entryY: 1 },
        { from: 'batch', to: 'psug', fromCard: 'ERmandOne', toCard: 'ERzeroToMany', label: 'references', status: 'planned', exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 },
        { from: 'grs_ref', to: 'batch', fromCard: 'ERmandOne', toCard: 'ERzeroToMany', label: 'locked for grading', refEdge: true, exitX: 0, exitY: 0.5, entryX: 0.92, entryY: 1, points: [[928, 748], [928, 320], [836, 320]] },
      ],
    })
  );

  // =========================================================================
  // FIGURE 3.8.3 — AREA C: FUNDRAISING, CONTRACTS & PAYMENTS
  // =========================================================================
  file.addPage(
    buildConceptualAreaPage({
      id: 'fig-3-8-3-cerd-c',
      tabName: 'Figure 3.8.3 - Conceptual ERD Area C',
      figNo: 'Figure 3.8.3',
      title: 'Conceptual ERD — Area C: Fundraising, Contracts & Payment Ledger',
      subtitle: 'Capital contributions, sequential Viettel contracts (CT-2026-02), VietQR requests, PaymentApplication & Tranches + Cross-area links',
      height: 920,
      entities: [
        { key: 'contrib', name: 'CapitalContribution', core: true, x: 88, y: 108, w: 280, attrs: ['*contribution ref', 'pledged amount & share %', 'hold expires at / confirmed at', 'status (Reserved..Refunded)'] },
        { key: 'share', name: 'CapitalShare', x: 88, y: 312, w: 280, attrs: ['*snapshot record (immutable)', 'confirmed capital retained', 'ownership ratio %'] },
        { key: 'risk', name: 'RiskAcknowledgement', x: 88, y: 492, w: 280, attrs: ['*disclosure version + party', 'acknowledged at'] },
        { key: 'party_ref', name: 'Party (Investor / Op)', ref: 'Area A', x: 88, y: 668, w: 280, attrs: ['*party code (DT...)', 'eKYC / LegalDossier verified'] },
        { key: 'bacc', name: 'BatchAccount', core: true, x: 560, y: 108, w: 280, attrs: ['*virtual account no', 'intermediary provider', 'account status (Open/Closed)'] },
        { key: 'contract', name: 'InvestmentContract', x: 560, y: 292, w: 280, attrs: ['*contract no (CT-2026-02)', 'signing method (Digital/Offline)', 'draft / final SHA-256 hash', 'status (Draft..FullySigned/Void)'] },
        { key: 'sig', name: 'ContractSignature', x: 560, y: 496, w: 280, attrs: ['*signing order (1: Op, 2: Inv)', 'signer role & signed at', 'signed document hash'] },
        { key: 'tranche', name: 'DisbursementTranche', x: 560, y: 684, w: 280, attrs: ['*milestone (Receipt/MidCycle/Settle)', 'share % & planned amount', 'status (Planned..Released/Stopped)'] },
        { key: 'preq', name: 'PaymentRequest', x: 1044, y: 108, w: 296, attrs: ['*reference code (≤13 chars)', 'purpose (Contrib/Deposit/Bal/Order)', 'amount & VietQR payload', 'status (Pending/Paid/Expired)'] },
        { key: 'ptxn', name: 'ProviderTransaction', x: 1044, y: 308, w: 296, attrs: ['*provider txn id (idempotent)', 'direction (In/Out) & amount', 'match status (Matched/Unmatched)'] },
        { key: 'papp', name: 'PaymentApplication', x: 1044, y: 492, w: 296, attrs: ['*allocation line', 'target type & applied amount', 'status (Applied / Reversed)'] },
        { key: 'batch_ref', name: 'CommercialBatch', ref: 'Area B', x: 1044, y: 684, w: 296, attrs: ['*batch code (Mode P/T/A)', '1 escrow account per batch'] },
      ],
      rels: [
        { from: 'bacc', to: 'contrib', fromCard: 'ERmandOne', toCard: 'ERzeroToMany', label: 'receives', exitX: 0, exitY: 0.5, entryX: 1, entryY: 0.5 },
        { from: 'contrib', to: 'share', fromCard: 'ERmandOne', toCard: 'ERzeroToOne', label: 'locks into', exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 },
        { from: 'risk', to: 'contrib', fromCard: 'ERmandOne', toCard: 'ERzeroToMany', label: 'prerequisite', exitX: 0, exitY: 0.5, entryX: 0, entryY: 0.5, points: [[44, 540], [44, 180]] },
        { from: 'party_ref', to: 'risk', fromCard: 'ERmandOne', toCard: 'ERzeroToMany', label: 'acknowledges', refEdge: true, exitX: 0.5, exitY: 0, entryX: 0.5, entryY: 1 },
        { from: 'party_ref', to: 'sig', fromCard: 'ERmandOne', toCard: 'ERzeroToMany', label: 'signs contract', refEdge: true, exitX: 1, exitY: 0.35, entryX: 0, entryY: 0.72, points: [[464, 712], [464, 588]] },
        { from: 'contrib', to: 'contract', fromCard: 'ERmandOne', toCard: 'ERzeroToOne', label: 'formalized by', exitX: 1, exitY: 0.82, entryX: 0, entryY: 0.35, points: [[464, 212], [464, 344]] },
        { from: 'contract', to: 'sig', fromCard: 'ERmandOne', toCard: 'ERoneToMany', label: 'signed sequentially', exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 },
        { from: 'bacc', to: 'preq', fromCard: 'ERmandOne', toCard: 'ERzeroToMany', label: 'issues VietQR', exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'preq', to: 'ptxn', fromCard: 'ERzeroToOne', toCard: 'ERzeroToMany', label: 'matched with', exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 },
        { from: 'ptxn', to: 'papp', fromCard: 'ERmandOne', toCard: 'ERzeroToMany', label: 'applied across', exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 },
        { from: 'bacc', to: 'tranche', fromCard: 'ERmandOne', toCard: 'ERzeroToMany', label: 'disburses via', exitX: 0.88, exitY: 1, entryX: 1, entryY: 0.35, points: [[920, 240], [920, 728]] },
        { from: 'batch_ref', to: 'tranche', fromCard: 'ERmandOne', toCard: 'ERzeroToMany', label: 'unlocks milestones', refEdge: true, exitX: 0, exitY: 0.65, entryX: 1, entryY: 0.72 },
      ],
    })
  );

  // =========================================================================
  // FIGURE 3.8.4 — AREA D: SOURCING, QC INTAKE & CRAB UNITS
  // =========================================================================
  file.addPage(
    buildConceptualAreaPage({
      id: 'fig-3-8-4-cerd-d',
      tabName: 'Figure 3.8.4 - Conceptual ERD Area D',
      figNo: 'Figure 3.8.4',
      title: 'Conceptual ERD — Area D: Sourcing, Incoming QC & Crab Units',
      subtitle: 'Separation of CommercialBatch vs SupplyLot, 100% QC intake inspection, internal CrabUnit & InventoryEvent + Cross-area links',
      height: 920,
      entities: [
        { key: 'po', name: 'ProcurementOrder', core: true, x: 100, y: 120, w: 288, attrs: ['*PO number', 'supplier party', 'ordered qty & unit price', 'status (Ordered..Received)'] },
        { key: 'slot', name: 'SupplyLot', x: 564, y: 120, w: 292, attrs: ['*supply lot code', 'origin region & harvest date', 'declared species & quantity', 'trace status (Declared/Verified)'] },
        { key: 'gr', name: 'GoodsReceipt', core: true, x: 1036, y: 120, w: 296, attrs: ['*receipt number', 'received / accepted / rejected count', 'received at', 'status (Inspecting/Completed)'] },
        { key: 'qca', name: 'QcAssignment', x: 100, y: 400, w: 288, attrs: ['*assignment record', 'assignment kind (Incoming/Grading/2nd/Visit)', 'randomly selected QC inspector', 'status'] },
        { key: 'qci', name: 'QcInspection', x: 564, y: 400, w: 292, attrs: ['*inspection log (append-only)', 'species, live, healthy, 2-claws, food-safe', 'conclusion (Accepted/Rejected/Hold)'] },
        { key: 'crab', name: 'CrabUnit', core: true, x: 1036, y: 384, w: 296, attrs: ['*internal crab code (CU...)', 'gradeai tag (PREFIX-001)', 'sex, maturity & intake weight (g)', 'condition & inventory status (10 states)'] },
        { key: 'batch_ref', name: 'CommercialBatch', ref: 'Area B', x: 100, y: 664, w: 288, attrs: ['*batch code (Modes P / T / A)', 'funded quantity cap'] },
        { key: 'ievt', name: 'InventoryEvent', x: 564, y: 644, w: 292, attrs: ['*event record (append-only)', 'event type (16 lifecycle events)', 'source (App/Station/Device/QC/Sys)', 'occurred at'] },
        { key: 'party_ref', name: 'Party (Supplier & QC)', ref: 'Area A', x: 1036, y: 664, w: 296, attrs: ['*party code (DT...)', 'Supplier origin · Random QC Pool'] },
      ],
      rels: [
        { from: 'po', to: 'slot', fromCard: 'ERmandOne', toCard: 'ERoneToMany', label: 'sourced as', exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'slot', to: 'gr', fromCard: 'ERmandOne', toCard: 'ERoneToMany', label: 'received via', exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'qca', to: 'qci', fromCard: 'ERmandOne', toCard: 'ERzeroToMany', label: 'executes', exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'gr', to: 'qci', fromCard: 'ERmandOne', toCard: 'ERoneToMany', label: 'inspected by', exitX: 0.25, exitY: 1, entryX: 0.75, entryY: 0, points: [[1110, 324], [784, 324]] },
        { from: 'gr', to: 'crab', fromCard: 'ERmandOne', toCard: 'ERzeroToMany', label: 'registers accepted', exitX: 0.65, exitY: 1, entryX: 0.65, entryY: 0 },
        { from: 'crab', to: 'ievt', fromCard: 'ERmandOne', toCard: 'ERoneToMany', label: 'tracks history', exitX: 0, exitY: 0.78, entryX: 1, entryY: 0.4, points: [[944, 520], [944, 704]] },
        { from: 'batch_ref', to: 'po', fromCard: 'ERmandOne', toCard: 'ERzeroToMany', label: 'procures for', refEdge: true, exitX: 0, exitY: 0.5, entryX: 0, entryY: 0.5, points: [[52, 716], [52, 192]] },
        { from: 'party_ref', to: 'qca', fromCard: 'ERmandOne', toCard: 'ERzeroToMany', label: 'assigned QC', refEdge: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 1, points: [[1184, 816], [456, 816], [456, 560], [244, 560]] },
      ],
    })
  );

  // =========================================================================
  // FIGURE 3.8.5 — AREA E: GRADING STANDARD, GRADEAI & QC DECISIONS
  // =========================================================================
  file.addPage(
    buildConceptualAreaPage({
      id: 'fig-3-8-5-cerd-e',
      tabName: 'Figure 3.8.5 - Conceptual ERD Area E',
      figNo: 'Figure 3.8.5',
      title: 'Conceptual ERD — Area E: Grading Standard, GradeAI & QC Decisions',
      subtitle: 'T/SCFA 0014-2024 rules, Raspberry Pi GradeAI sessions, White/Red AI inference & 2-layer QC GradeDecision + Cross-area links',
      height: 920,
      entities: [
        { key: 'gstd', name: 'GradingStandard', x: 92, y: 112, w: 280, attrs: ['*standard code (T/SCFA 0014-2024)', 'effective version & title', 'internal grading scope'] },
        { key: 'grs', name: 'GradeRuleSet', x: 556, y: 112, w: 296, attrs: ['*rule set version', 'crab species', 'status (Draft / Active / Retired)'] },
        { key: 'grl', name: 'GradeRule', x: 1044, y: 112, w: 304, attrs: ['*rule definition (locked when Active)', 'kind (Size/PhysicalFactor/Sensory/Excl)', 'metric (WeightG/CIndex/EdgeBandMm)', 'result label (M/L/XL/SPECIAL/G1/OUT)'] },
        { key: 'mses', name: 'MeasurementSession', core: true, x: 92, y: 396, w: 280, attrs: ['*session no', 'procedure (Station / Manual)', 'door closed & 10-sample range ≤0.2g', 'status (Open/Received/Measured/Failed)'] },
        { key: 'ai', name: 'AiInference', x: 556, y: 348, w: 296, attrs: ['*inference run', 'image kind (White / Red)', 'CL, CW, area, edge band (mm)', 'confidence, quality & simulated flag'] },
        { key: 'mval', name: 'MeasurementValue', x: 556, y: 552, w: 296, attrs: ['*measured metric (append-only)', 'method (Scale/AI/Caliper/Computed)', 'numeric value & verification status'] },
        { key: 'gdec', name: 'GradeDecision', core: true, x: 1044, y: 380, w: 304, attrs: ['*decision no + version no', 'proposed vs final grade (downgrade only)', '5 attributes: size, C, grade, live, safety', 'hold reasons & 2nd QC confirmation', 'status (Draft/Hold/Approved/Rejected)'] },
        { key: 'crab_ref', name: 'CrabUnit', ref: 'Area D', x: 92, y: 676, w: 280, attrs: ['*internal crab code (CU...)', 'transitions Holding → Graded / Destroyed'] },
        { key: 'dev_ref', name: 'Device (GradeAI Pi)', ref: 'Area F', x: 1044, y: 684, w: 304, attrs: ['*station code (LAN :8088)', 'HX711 scale + White/Red LED camera'] },
      ],
      rels: [
        { from: 'gstd', to: 'grs', fromCard: 'ERmandOne', toCard: 'ERoneToMany', label: 'versioned as', exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'grs', to: 'grl', fromCard: 'ERmandOne', toCard: 'ERoneToMany', label: 'contains rules', exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'mses', to: 'ai', fromCard: 'ERmandOne', toCard: 'ERzeroToMany', label: 'runs Carapace AI', exitX: 1, exitY: 0.35, entryX: 0, entryY: 0.5 },
        { from: 'mses', to: 'mval', fromCard: 'ERmandOne', toCard: 'ERoneToMany', label: 'captures values', exitX: 1, exitY: 0.72, entryX: 0, entryY: 0.5, points: [[464, 500], [464, 620]] },
        { from: 'mses', to: 'gdec', fromCard: 'ERmandOne', toCard: 'ERzeroToMany', label: 'proposes grade', exitX: 0.85, exitY: 1, entryX: 0.35, entryY: 1, points: [[330, 820], [1150, 820]] },
        { from: 'grs', to: 'gdec', fromCard: 'ERmandOne', toCard: 'ERzeroToMany', label: 'evaluates under', exitX: 0.5, exitY: 1, entryX: 0.25, entryY: 0, points: [[704, 288], [1120, 288]] },
        { from: 'crab_ref', to: 'mses', fromCard: 'ERmandOne', toCard: 'ERzeroToMany', label: 'measured in', refEdge: true, exitX: 0.5, exitY: 0, entryX: 0.5, entryY: 1 },
        { from: 'dev_ref', to: 'mses', fromCard: 'ERzeroToOne', toCard: 'ERzeroToMany', label: 'executes capture', refEdge: true, exitX: 0, exitY: 0.5, entryX: 0.68, entryY: 1, points: [[464, 736], [464, 648], [282, 648]], relX: -0.35 },
      ],
    })
  );

  // =========================================================================
  // FIGURE 3.8.6 — AREA F: HOLDING, IOT DEVICES, EVIDENCE & ALERTS
  // =========================================================================
  file.addPage(
    buildConceptualAreaPage({
      id: 'fig-3-8-6-cerd-f',
      tabName: 'Figure 3.8.6 - Conceptual ERD Area F',
      figNo: 'Figure 3.8.6',
      title: 'Conceptual ERD — Area F: Holding, IoT Devices, Evidence & Alerts',
      subtitle: 'RAS boxes, care logs, Raspberry Pi / ESP32 devices & commands, live evidence proofs, QC site visits & alerts + Cross-area link',
      height: 920,
      entities: [
        { key: 'hold', name: 'HoldingOperation', core: true, x: 76, y: 112, w: 272, attrs: ['*holding cycle', 'started / ended at', 'status (Active/Harvesting/Closed)'] },
        { key: 'box', name: 'PhysicalSlot (Box)', x: 428, y: 112, w: 272, attrs: ['*slot code', 'optional row/rack/tier/col', 'status (Available/Occupied/Maint)'] },
        { key: 'bassign', name: 'BoxAssignment', x: 780, y: 112, w: 272, attrs: ['*occupancy period', 'reason (Stock/Restock/Move)', 'leave reason (Moved/Died/Harvested)'] },
        { key: 'clog', name: 'ProductionLog (CareLog)', x: 1132, y: 112, w: 272, attrs: ['*batch + log date', 'temp, salinity, pH, feed (kg)', 'health & incident notes', 'source & plausibility flag'] },
        { key: 'dev', name: 'Device (IoT / Station)', core: true, x: 76, y: 368, w: 272, attrs: ['*device code', 'type (Camera/RailCam/WaterSensor/Station)', 'API key hash & runtime JSON', 'status (Active/Offline/Removed)'] },
        { key: 'ddata', name: 'WaterReading & DeviceImage', x: 428, y: 368, w: 272, attrs: ['*telemetry message id', 'temp / pH / EC & quality', 'box image URI & calibration'] },
        { key: 'evid', name: 'EvidenceAsset', core: true, x: 780, y: 368, w: 272, attrs: ['*evidence SHA-256 & pHash', 'kind (Stock/Death/SiteVisit/Claim)', 'server time, GPS & risk score', 'review status (Accepted..Rejected)'] },
        { key: 'erev', name: 'EvidenceReview & CaptureReq', x: 1132, y: 368, w: 272, attrs: ['*review verdict / capture req', 'verdict (Pass/Fail/NeedMore)', 'explanation & conflict check'] },
        { key: 'dcmd', name: 'DeviceCommand', x: 76, y: 604, w: 272, attrs: ['*command record', 'type (StartMeasure/ConfigWifi/Scan)', 'encrypted payload & status'] },
        { key: 'batch_ref', name: 'CommercialBatch & Crab', ref: 'Areas B & D', x: 428, y: 604, w: 272, attrs: ['*batch code · CU code', 'HasHolding · CrabUnit housed'] },
        { key: 'visit', name: 'SiteVisitReport', x: 780, y: 604, w: 272, attrs: ['*visit report (MidCycle gate)', 'QC inspector & GPS (≤2,000m)', 'checked boxes & photo URI'] },
        { key: 'alert', name: 'Alert', x: 1132, y: 604, w: 272, attrs: ['*alert record', 'type (9 types incl. DeviceOffline)', 'severity & ack deadline', 'status (Open..Resolved)'] },
      ],
      rels: [
        { from: 'hold', to: 'bassign', fromCard: 'ERmandOne', toCard: 'ERzeroToMany', label: 'tracks boxes', exitX: 0.5, exitY: 1, entryX: 0.2, entryY: 1, points: [[212, 304], [834, 304]] },
        { from: 'box', to: 'bassign', fromCard: 'ERmandOne', toCard: 'ERzeroToMany', label: 'occupied by', exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'hold', to: 'clog', fromCard: 'ERmandOne', toCard: 'ERzeroToMany', label: 'logged daily', exitX: 0.5, exitY: 0, entryX: 0.5, entryY: 0, points: [[212, 92], [1268, 92]] },
        { from: 'dev', to: 'ddata', fromCard: 'ERmandOne', toCard: 'ERzeroToMany', label: 'telemetry', exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5, offset: [0, -14] },
        { from: 'dev', to: 'dcmd', fromCard: 'ERmandOne', toCard: 'ERzeroToMany', label: 'executes commands', exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 },
        { from: 'bassign', to: 'evid', fromCard: 'ERmandOne', toCard: 'ERoneToMany', label: 'requires live proof', exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 },
        { from: 'evid', to: 'erev', fromCard: 'ERmandOne', toCard: 'ERzeroToMany', label: 'reviewed by', exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5, offset: [0, -14] },
        { from: 'evid', to: 'visit', fromCard: 'ERzeroToMany', toCard: 'ERzeroToOne', label: 'attached to visit', exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 },
        { from: 'erev', to: 'alert', fromCard: 'ERzeroToOne', toCard: 'ERzeroToMany', label: 'raises / escalates', exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 },
        { from: 'batch_ref', to: 'hold', fromCard: 'ERmandOne', toCard: 'ERzeroToOne', label: 'runs holding', refEdge: true, exitX: 0.15, exitY: 0, entryX: 0, entryY: 0.5, points: [[468, 560], [36, 560], [36, 184]], relX: 0.25, offset: [0, -10] },
        { from: 'batch_ref', to: 'visit', fromCard: 'ERmandOne', toCard: 'ERzeroToMany', label: 'audited by', refEdge: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
      ],
    })
  );

  // =========================================================================
  // FIGURE 3.8.7 — AREA G: B2B PRE-ORDERS, TRANCHES, 2-WEIGH DELIVERY & CLAIMS
  // =========================================================================
  file.addPage(
    buildConceptualAreaPage({
      id: 'fig-3-8-7-cerd-g',
      tabName: 'Figure 3.8.7 - Conceptual ERD Area G',
      figNo: 'Figure 3.8.7',
      title: 'Conceptual ERD — Area G: B2B Pre-Orders, Delivery & After-Sales',
      subtitle: 'SKU Pre-Orders, DeliveryTranches, InventoryAllocation, Two-Weigh Shipments, Legal Invoices, Claims & Ratings + Cross-area links',
      height: 920,
      entities: [
        { key: 'ord', name: 'SalesOrder', core: true, x: 76, y: 112, w: 280, attrs: ['*order no & QR trace code', 'type (PreOrder / InvoicedSale / FinalOrder)', 'estimated value & deposit rate %', 'sale reason & buyer party', 'status (PendingDeposit..Completed/Forfeited)'] },
        { key: 'oline', name: 'SalesOrderLine', x: 464, y: 112, w: 272, attrs: ['*order SKU line', 'order mode (ByCount / ByKg)', 'ordered qty & min grade', 'locked unit price per kg'] },
        { key: 'tranch', name: 'DeliveryTranche', core: true, x: 844, y: 112, w: 268, attrs: ['*tranche no & due date', 'split quantities per line', 'status (Planned..Completed)'] },
        { key: 'alloc', name: 'InventoryAllocation', x: 1188, y: 112, w: 224, attrs: ['*crab allocation', 'crab unit assigned', 'is upgrade substitution', 'status (Active..Delivered)'] },
        { key: 'inv', name: 'Invoice', x: 76, y: 388, w: 280, attrs: ['*invoice no', 'legal seller party (per P/T/A)', 'gross / net amount', 'status (Active / Cancelled)'] },
        { key: 'acc', name: 'DeliveryAcceptance', x: 464, y: 388, w: 272, attrs: ['*acceptance record', 'accepted kg × SKU price', 'deposit applied & balance due', 'status (Pending/Confirmed/Refused)'] },
        { key: 'ship', name: 'Shipment', core: true, x: 844, y: 388, w: 268, attrs: ['*shipment no', 'dispatched / received at', 'weigh-1 & weigh-2 lines', 'status (Scheduled..Accepted)'] },
        { key: 'crab_ref', name: 'CrabUnit', ref: 'Area D', x: 1188, y: 388, w: 224, attrs: ['*CU code (Approved)', 'allocated → Delivered'] },
        { key: 'rate', name: 'OrderRating', x: 76, y: 632, w: 280, attrs: ['*1 rating per order', 'stars (1–5) & comment', 'rated at'] },
        { key: 'claim', name: 'Claim', x: 464, y: 632, w: 272, attrs: ['*claim no (72h window)', 'type (Return/Complaint) & issue', 'evidence photo & refund amount', 'status (Open..Escalated/Accepted)'] },
        { key: 'party_ref', name: 'Party (B2B Buyer)', ref: 'Area A', x: 844, y: 632, w: 268, attrs: ['*party code (DT...)', 'Haversine radius check'] },
        { key: 'offer_ref', name: 'CommercialBatch & Offer', ref: 'Area B', x: 1188, y: 632, w: 224, attrs: ['*batch code · SKU offer', 'quota locked via UPDLOCK'] },
      ],
      rels: [
        { from: 'ord', to: 'oline', fromCard: 'ERmandOne', toCard: 'ERoneToMany', label: 'specifies SKUs', exitX: 1, exitY: 0.45, entryX: 0, entryY: 0.45 },
        { from: 'ord', to: 'tranch', fromCard: 'ERmandOne', toCard: 'ERoneToMany', label: 'split into', exitX: 0.5, exitY: 1, entryX: 0.35, entryY: 1, points: [[216, 324], [938, 324]] },
        { from: 'tranch', to: 'alloc', fromCard: 'ERmandOne', toCard: 'ERzeroToMany', label: 'allocated crabs', exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'crab_ref', to: 'alloc', fromCard: 'ERmandOne', toCard: 'ERzeroToMany', label: 'assigned unit', refEdge: true, exitX: 0.5, exitY: 0, entryX: 0.5, entryY: 1 },
        { from: 'tranch', to: 'ship', fromCard: 'ERmandOne', toCard: 'ERzeroToOne', label: 'delivered by', exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 },
        { from: 'ship', to: 'acc', fromCard: 'ERmandOne', toCard: 'ERzeroToOne', label: 'confirmed via', exitX: 0, exitY: 0.5, entryX: 1, entryY: 0.5 },
        { from: 'acc', to: 'inv', fromCard: 'ERmandOne', toCard: 'ERzeroToOne', label: 'issues legal', exitX: 0, exitY: 0.5, entryX: 1, entryY: 0.5 },
        { from: 'ship', to: 'claim', fromCard: 'ERmandOne', toCard: 'ERzeroToOne', label: 'disputed via', exitX: 0.35, exitY: 1, entryX: 1, entryY: 0.35, points: [[938, 576], [796, 576], [796, 680]] },
        { from: 'ord', to: 'rate', fromCard: 'ERmandOne', toCard: 'ERzeroToOne', label: 'rated once', exitX: 0, exitY: 0.8, entryX: 0, entryY: 0.5, points: [[44, 240], [44, 696]] },
        { from: 'party_ref', to: 'ord', fromCard: 'ERmandOne', toCard: 'ERzeroToMany', label: 'places order', refEdge: true, exitX: 0.5, exitY: 1, entryX: 0.15, entryY: 1, points: [[978, 780], [28, 780], [28, 304], [118, 304]] },
        { from: 'offer_ref', to: 'oline', fromCard: 'ERmandOne', toCard: 'ERzeroToMany', label: 'prices SKU', refEdge: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0, points: [[1300, 804], [1444, 804], [1444, 92], [600, 92]], relX: 0.62, offset: [0, -10] },
      ],
    })
  );

  // =========================================================================
  // FIGURE 3.8.8 — AREA H: COLLECTIVE DECISIONS, SETTLEMENT & AUDIT
  // =========================================================================
  file.addPage(
    buildConceptualAreaPage({
      id: 'fig-3-8-8-cerd-h',
      tabName: 'Figure 3.8.8 - Conceptual ERD Area H',
      figNo: 'Figure 3.8.8',
      title: 'Conceptual ERD — Area H: Collective Decisions, Settlement & Audit',
      subtitle: 'Capital-weighted investor votes, append-only RevenueLines, P/T/A BatchSettlement, Parameters & Hash-Chained Audit + Cross-area links',
      height: 920,
      entities: [
        { key: 'rev', name: 'RevenueLine', x: 88, y: 112, w: 300, attrs: ['*revenue entry (append-only)', 'source (PreOrder / Invoiced / Forfeit / Final)', 'gross & net amount after refunds'] },
        { key: 'settle', name: 'BatchSettlement', core: true, x: 544, y: 104, w: 348, attrs: ['*settlement revision no', 'mode (P / T / A) & basis (Standard / Actual)', 'actual revenue · platform fee · deductible cost', 'revenue pool · survival % · remuneration · loss', 'commission & supplier payout (Mode A)', 'status (Draft..Proposed/Disputed..Approved..Closed)'] },
        { key: 'sline', name: 'SettlementLine', x: 1044, y: 112, w: 304, attrs: ['*per-investor payout line', 'capital return + profit/loss share', 'largest-remainder exact VND payout'] },
        { key: 'sfb', name: 'SettlementFeedback', x: 1044, y: 320, w: 304, attrs: ['*feedback item (7-day window)', 'investor question & admin answer', 'status (Open/Answered/Unresolved)'] },
        { key: 'dec', name: 'CollectiveDecision', core: true, x: 88, y: 392, w: 300, attrs: ['*decision no', 'kind (EarlyLiquidation / SurplusSale)', 'eligible capital (excl. Operator/Related)', 'status (Open / Passed / Rejected)'] },
        { key: 'vote', name: 'Vote', x: 544, y: 428, w: 348, attrs: ['*1 vote per eligible investor', 'choice (Yes / No) & capital weight', 'cast at'] },
        { key: 'param', name: 'PlatformParameter', x: 88, y: 632, w: 300, attrs: ['*param key + effective from (append-only)', '18 configurable BR v1.5 thresholds', 'numeric / text value'] },
        { key: 'audit', name: 'AuditLogEntry', x: 544, y: 632, w: 348, attrs: ['*sequence id (append-only)', 'actor, entity, action, old/new JSON', 'prev_hash → row_hash (SHA-256 chain)'] },
        { key: 'batch_ref', name: 'CommercialBatch & Account', ref: 'Areas B & C', x: 1044, y: 528, w: 304, attrs: ['*batch code · escrow account', '6 readiness gates · ledger balance'] },
        { key: 'ord_ref', name: 'SalesOrder & Claim', ref: 'Area G', x: 1044, y: 684, w: 304, attrs: ['*completed orders & refunds', 'sources RevenueLines'] },
      ],
      rels: [
        { from: 'rev', to: 'settle', fromCard: 'ERoneToMany', toCard: 'ERmandOne', label: 'aggregates into', exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.35 },
        { from: 'settle', to: 'sline', fromCard: 'ERmandOne', toCard: 'ERzeroToMany', label: 'allocates pro-rata', exitX: 1, exitY: 0.32, entryX: 0, entryY: 0.5 },
        { from: 'settle', to: 'sfb', fromCard: 'ERmandOne', toCard: 'ERzeroToMany', label: 'reviewed via', exitX: 1, exitY: 0.78, entryX: 0, entryY: 0.4, points: [[980, 296], [980, 384]] },
        { from: 'dec', to: 'vote', fromCard: 'ERmandOne', toCard: 'ERzeroToMany', label: 'collects weighted', exitX: 1, exitY: 0.55, entryX: 0, entryY: 0.5 },
        { from: 'dec', to: 'settle', fromCard: 'ERzeroToMany', toCard: 'ERzeroToOne', label: 'may trigger exit', dashed: true, exitX: 0.5, exitY: 0, entryX: 0.25, entryY: 1, points: [[238, 352], [631, 352]] },
        { from: 'batch_ref', to: 'settle', fromCard: 'ERmandOne', toCard: 'ERzeroToMany', label: 'reconciles & settles', refEdge: true, exitX: 0, exitY: 0.35, entryX: 0.85, entryY: 1, points: [[932, 576], [932, 360], [840, 360]], relX: -0.45, offset: [0, -10] },
        { from: 'ord_ref', to: 'rev', fromCard: 'ERmandOne', toCard: 'ERzeroToMany', label: 'generates revenue', refEdge: true, exitX: 0.5, exitY: 1, entryX: 0, entryY: 0.5, points: [[1196, 824], [44, 824], [44, 174]], relX: -0.25, offset: [0, -10] },
      ],
    })
  );

  return file;
}

if (require.main === module) {
  const driveOut = path.resolve('D:/crabshare-work/CrabShare_Diagrams_v4_Drive/01_SRS_Report3/CrabShare_Conceptual_ERD.drawio');
  const file = buildAllConceptualErd();
  const errs = file.writeTo(driveOut);
  console.log(`Generated (${file.pages.length} pages): ${driveOut}`);
  if (errs.length) {
    console.error('VALIDATION ERRORS:\n' + errs.join('\n'));
    process.exit(1);
  } else {
    console.log('Geometry & bounds validation: PASSED (0 errors)');
  }
}

module.exports = { buildAllConceptualErd };
