'use strict';
/**
 * CrabShare Screen Flow Diagrams (v4.0 — Pure Monochrome · 100% English)
 * Khớp 100% routes thật trên nhánh main@fc6e356 (web/src/app/router.tsx & mobile/lib/app/router.dart):
 *  - Figure 3.1: Web — Public, Auth, Profile Setup & QR KYC Handoff
 *  - Figure 3.2: Web — Customer B2B Portal (/khach/*)
 *  - Figure 3.3: Web — Investor Portal (/nha-dau-tu/*)
 *  - Figure 3.4: Web — Operator Workspace & GradeAI Station (/operator/*)
 *  - Figure 3.5: Web — QC Inspector Portal (/qc/*)
 *  - Figure 3.6: Web — Platform Admin & Evidence Reviewer Console (/admin/*)
 *  - Figure 3.7: Mobile Flutter App — Shared & 4 Role Shells (/c/*, /i/*, /o/*, /q/*)
 */

const path = require('path');
const {
  COLOR,
  FONT_MAIN,
  FONT_MONO,
  STYLES,
  styleStr,
  escText,
  DiagramPage,
  DrawioFile,
} = require('./lib');

/** Vẽ 1 màn hình (Screen Node) với thanh tiêu đề rõ nét + route monospace bên dưới */
function addScreen(page, key, title, route, detail, x, y, w = 208, h = 76, kind = 'normal') {
  const isEntry = kind === 'entry';
  const isModal = kind === 'modal';
  const isGuard = kind === 'guard';
  const isExternal = kind === 'external';

  const html =
    `<div style="line-height:1.25;padding:2px 4px;">` +
    (isEntry ? `<div style="font-size:9px;font-weight:700;letter-spacing:0.06em;color:#E5E7EB;">ENTRY</div>` : '') +
    (isGuard ? `<div style="font-size:9px;font-weight:700;letter-spacing:0.04em;color:${COLOR.INK_SUB};">ROLE GUARD</div>` : '') +
    (isExternal ? `<div style="font-size:9px;font-weight:700;letter-spacing:0.04em;color:${COLOR.INK_SUB};">CROSS-DEVICE / EXTERNAL</div>` : '') +
    `<div style="font-size:11.5px;font-weight:700;color:${isEntry ? COLOR.WHITE : COLOR.BLACK};">${escText(title)}</div>` +
    (route ? `<div style="font-family:${FONT_MONO};font-size:9.5px;color:${isEntry ? '#D4D4D4' : COLOR.INK_SUB};margin-top:2px;">${escText(route)}</div>` : '') +
    (detail ? `<div style="font-size:9.5px;color:${isEntry ? '#E5E7EB' : COLOR.INK_MUTED};margin-top:2px;">${escText(detail)}</div>` : '') +
    `</div>`;

  page.vertex(
    html,
    STYLES.box({
      rounded: 1,
      arcSize: 10,
      fill: isEntry ? COLOR.BLACK : isGuard || isExternal ? COLOR.GRAY_TINT : COLOR.WHITE,
      strokeColor: COLOR.BLACK,
      strokeWidth: isEntry || isGuard ? 1.6 : 1.25,
      dashed: isModal || isExternal ? 1 : 0,
    }),
    x,
    y,
    w,
    h,
    { key }
  );
}

function addNav(page, src, dst, label = '', opts = {}) {
  const st = STYLES.edge({
    straight: opts.straight ?? false,
    dashed: opts.dashed ?? false,
    endArrow: 'block',
    endFill: 1,
    endSize: 6,
    fontSize: 9.8,
    exitX: opts.exitX,
    exitY: opts.exitY,
    entryX: opts.entryX,
    entryY: opts.entryY,
  });
  page.edge(src, dst, st, {
    label,
    rawHtml: false,
    points: opts.points,
    offset: opts.offset ?? [0, -8],
  });
}

function buildAllScreenFlows() {
  const file = new DrawioFile();

  // =========================================================================
  // FIGURE 3.1 — WEB: PUBLIC, AUTH, ONBOARDING & QR KYC HANDOFF
  // =========================================================================
  {
    const p = new DiagramPage('fig-3-1-sf-public', 'Figure 3.1 - Screen Flow Web Public Auth', 1440, 820);
    p.addHeader(
      'Figure 3.1',
      'Screen Flow — Web Public, Auth (Email/Google), Terms, Onboarding & QR KYC',
      'Source: web/src/app/router.tsx, public/TermsPage.tsx & auth/GoogleSignInButton.tsx · develop@ceb45b2 · Pure Monochrome'
    );

    p.vertex('PUBLIC LANDING & CATALOGUE', STYLES.zone(), 24, 80, 624, 304, { key: 'z_pub', layer: 'zones', rawHtml: false, trackBox: false });
    p.vertex('AUTH, 3-STEP ONBOARDING & CROSS-DEVICE QR KYC', STYLES.zone(), 24, 404, 1392, 324, { key: 'z_auth', layer: 'zones', rawHtml: false, trackBox: false });
    p.vertex('ROLE PORTALS (POST-LOGIN ROUTING)', STYLES.zone(), 672, 80, 744, 304, { key: 'z_portals', layer: 'zones', rawHtml: false, trackBox: false });

    // Public screens
    addScreen(p, 'landing', 'Landing Page (v2)', '/', 'Batches · Farms · Wholesale Board', 44, 112, 212, 72, 'entry');
    addScreen(p, 'terms', 'Terms of Use', '/dieu-khoan', 'Public terms · Read-to-Accept', 44, 204, 212, 68);
    addScreen(p, 'std', 'Grading Standard', '/chuan-phan-hang', 'T/SCFA 0014-2024 tables', 44, 296, 212, 68);
    addScreen(p, 'explore', 'Public Batch Explore', '/lo', 'Filter by mode, species, status', 384, 116, 232, 72);
    addScreen(p, 'batch_pub', 'Batch Public Detail', '/lo/:code', 'SKU offers · Cost · Offtake buyer', 384, 212, 232, 72);
    addScreen(p, 'trace', 'Order QR Trace Lookup', '/truy-xuat/:traceCode', 'Batch · SupplyLot · SKU (no crab ID)', 384, 300, 232, 68);

    // Role portal entry stubs
    addScreen(p, 'p_cust', 'Customer Portal', '/khach', 'See Fig 3.2 (profile required)', 704, 120, 208, 68, 'guard');
    addScreen(p, 'p_inv', 'Investor Portal', '/nha-dau-tu', 'See Fig 3.3', 944, 120, 208, 68, 'guard');
    addScreen(p, 'p_op', 'Operator Workspace', '/operator', 'See Fig 3.4', 1184, 120, 208, 68, 'guard');
    addScreen(p, 'p_qc', 'QC Inspector Portal', '/qc', 'See Fig 3.5', 824, 240, 216, 68, 'guard');
    addScreen(p, 'p_adm', 'Admin / Reviewer Console', '/admin', 'See Fig 3.6', 1072, 240, 236, 68, 'guard');

    // Auth & Onboarding
    addScreen(p, 'login', 'Login Page', '/dang-nhap', 'Email/JWT · Google OIDC · ?next=', 44, 456, 208, 76, 'entry');
    addScreen(p, 'register', 'Register Page', '/dang-ky', 'Role · Google OIDC · TermsDialog', 44, 592, 208, 76);
    addScreen(p, 'setup', 'Profile Setup Wizard (3 Steps)', '/hoan-thien-ho-so', '1: Name · 2: Party/eKYC/Docs · 3: Contact', 344, 520, 268, 84);
    addScreen(p, 'op_reg', 'Operator Registration', '/dang-ky-ho-nuoi', 'Farm profile, sites & related parties', 344, 636, 268, 72);
    addScreen(p, 'kyc_qr', 'QR KYC Handoff Widget', 'crabshare://app/i/kyc?ref=...', '5-min TTL · account-bound token', 712, 460, 260, 76, 'modal');
    addScreen(p, 'mob_kyc', 'Mobile Flutter Camera eKYC', '/i/kyc?ref={token}', 'Live front/back ID + selfie capture', 1084, 460, 292, 76, 'external');
    addScreen(p, 'org_docs', 'Org Legal Document Upload', 'PartyDocuments (Cloudinary)', 'BusinessReg / License / Auth PDF', 712, 588, 260, 76, 'modal');
    addScreen(p, 'verify_done', 'Profile Completed / Verified', 'CustomerProfileCompletedAt', 'Unlocks /khach & /nha-dau-tu', 1084, 588, 292, 76, 'guard');

    // Edges
    addNav(p, 'landing', 'explore', 'browse batches', { exitX: 1, exitY: 0.35, entryX: 0, entryY: 0.5 });
    addNav(p, 'explore', 'batch_pub', 'select batch', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });
    addNav(p, 'landing', 'terms', 'terms', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });
    addNav(p, 'terms', 'std', 'standards', { dashed: true, straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });
    addNav(p, 'landing', 'trace', 'scan / trace QR', { exitX: 1, exitY: 0.78, entryX: 0, entryY: 0.5, points: [[316, 168], [316, 334]] });
    addNav(p, 'landing', 'login', 'sign in', { exitX: 0.9, exitY: 1, entryX: 0.75, entryY: 0, points: [[235, 196], [284, 196], [284, 436], [200, 436]] });
    addNav(p, 'login', 'register', 'new account', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });
    addNav(p, 'register', 'setup', 'auto-login', { exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.72 });
    addNav(p, 'login', 'setup', 'incomplete profile', { exitX: 1, exitY: 0.65, entryX: 0, entryY: 0.3 });
    addNav(p, 'login', 'p_cust', 'role dispatch', { exitX: 1, exitY: 0.2, entryX: 0, entryY: 0.5, points: [[660, 472], [660, 154]] });
    addNav(p, 'setup', 'kyc_qr', 'Individual eKYC', { exitX: 1, exitY: 0.3, entryX: 0, entryY: 0.5 });
    addNav(p, 'setup', 'org_docs', 'Org party type', { exitX: 1, exitY: 0.75, entryX: 0, entryY: 0.5 });
    addNav(p, 'kyc_qr', 'mob_kyc', 'scan QR', { straight: true, dashed: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addNav(p, 'mob_kyc', 'verify_done', 'poll status', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });
    addNav(p, 'org_docs', 'verify_done', 'submit dossier', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addNav(p, 'verify_done', 'p_inv', 'enter portal', { exitX: 0.85, exitY: 0, entryX: 0.5, entryY: 1, points: [[1332, 344], [1048, 344]] });
    addNav(p, 'setup', 'op_reg', 'apply as farm', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });

    p.addBottomChrome(
      `<b>Legend:</b> <b>Black header/box</b> = Entry screen &nbsp;|&nbsp; <b>Gray fill</b> = Role-guarded target or cross-device screen &nbsp;|&nbsp; ` +
        `<b>Dashed box</b> = Embedded widget/modal &nbsp;|&nbsp; Legacy routes (<code>/cua-hang</code>, <code>/san-pham</code>) redirect to <code>/lo</code>.`
    );
    file.addPage(p);
  }

  // =========================================================================
  // FIGURE 3.2 — WEB: CUSTOMER B2B PORTAL (/khach/*)
  // =========================================================================
  {
    const p = new DiagramPage('fig-3-2-sf-customer', 'Figure 3.2 - Screen Flow Web Customer', 1420, 760);
    p.addHeader(
      'Figure 3.2',
      'Screen Flow — Web Customer B2B Portal (/khach/*)',
      'Role Guard: Customer + CustomerProfileCompletedAt · B2B SKU Pre-Order, Tranches, 2-Weigh Acceptance & Claims'
    );

    p.vertex('B2B PRE-ORDER DISCOVERY & CHECKOUT', STYLES.zone(), 24, 84, 1372, 260, { key: 'z_pre', layer: 'zones', rawHtml: false, trackBox: false });
    p.vertex('ORDER FULFILMENT, DELIVERIES, CLAIMS & PROFILE', STYLES.zone(), 24, 364, 1372, 296, { key: 'z_ord', layer: 'zones', rawHtml: false, trackBox: false });

    addScreen(p, 'home', 'My Orders & Tasks', '/khach', 'Order list + pending customer tasks', 48, 144, 224, 80, 'entry');
    addScreen(p, 'batches', 'Explore Open Batches', '/khach/lo', 'Filter batches open for pre-order', 360, 144, 224, 80);
    addScreen(p, 'bdetail', 'Batch Detail (Customer)', '/khach/lo/:code', 'SKU pricing table & available quota', 672, 144, 232, 80);
    addScreen(p, 'builder', 'Pre-Order Builder & VietQR', '/khach/dat-truoc/:code', 'ByKg/ByCrabs · TrancheEditor · Deposit QR', 1004, 140, 364, 88);

    addScreen(p, 'odetail', 'Order Detail (4 Tabs)', '/khach/don/:orderNo', '1: Specs & Tranches · 2: Shipments · 3: Invoices · 4: Claims', 48, 424, 344, 88);
    addScreen(p, 'deliv', 'All Deliveries', '/khach/giao-hang', 'Pending 2-weigh accept & balance QR', 468, 424, 240, 84);
    addScreen(p, 'sites', 'Delivery Addresses', '/khach/dia-diem', 'CRUD DeliveryAddress sites + GPS', 776, 424, 224, 84);
    addScreen(p, 'prof', 'Customer Party Profile', '/khach/ho-so', 'Party dossier, legal docs, switch role', 1068, 424, 296, 84);
    addScreen(p, 'notif', 'Customer Notifications', '/khach/thong-bao', 'Topbar bell feed', 468, 552, 240, 76);
    addScreen(p, 'trace', 'Public Order QR Trace', '/truy-xuat/:traceCode', 'Origin batch, supply lot & SKU proof', 48, 552, 344, 76, 'external');
    addScreen(p, 'claim_rate', 'Claim / Return & Rating', 'OrderClaims tab', '72h photo claim + 1-time order rating', 776, 552, 268, 76, 'modal');

    addNav(p, 'home', 'batches', 'browse', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addNav(p, 'batches', 'bdetail', 'select', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addNav(p, 'bdetail', 'builder', 'place pre-order', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addNav(p, 'builder', 'odetail', 'order created', { exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0, points: [[1186, 352], [220, 352]] });
    addNav(p, 'home', 'odetail', 'open order', { straight: true, exitX: 0.35, exitY: 1, entryX: 0.23, entryY: 0 });
    addNav(p, 'odetail', 'deliv', 'shipments tab', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addNav(p, 'odetail', 'trace', 'scan / open QR', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });
    addNav(p, 'deliv', 'claim_rate', '72h window', { exitX: 0.85, exitY: 1, entryX: 0, entryY: 0.5, points: [[672, 590]] });
    addNav(p, 'home', 'sites', 'nav menu', { dashed: true, exitX: 0.65, exitY: 1, entryX: 0.5, entryY: 0, points: [[194, 304], [888, 304]] });
    addNav(p, 'home', 'prof', 'nav menu', { dashed: true, exitX: 0.8, exitY: 1, entryX: 0.5, entryY: 0, points: [[228, 284], [1216, 284]] });
    addNav(p, 'deliv', 'notif', 'alerts', { dashed: true, straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });

    p.addBottomChrome(
      `<b>ConsoleLayout (area="customer"):</b> Top navigation links to <code>/khach</code>, <code>/khach/lo</code>, <code>/khach/giao-hang</code>, <code>/khach/dia-diem</code>, <code>/khach/ho-so</code>, and bell <code>/khach/thong-bao</code>. Retail cart removed in BR v1.5.`
    );
    file.addPage(p);
  }

  // =========================================================================
  // FIGURE 3.3 — WEB: INVESTOR PORTAL (/nha-dau-tu/*)
  // =========================================================================
  {
    const p = new DiagramPage('fig-3-3-sf-investor', 'Figure 3.3 - Screen Flow Web Investor', 1440, 820);
    p.addHeader(
      'Figure 3.3',
      'Screen Flow — Web Investor Portal (/nha-dau-tu/*)',
      'Role Guard: Investor · Parallel Payment & Signing Wizard, 5-Tab Portfolio, Collective Votes, Settlements & QR KYC'
    );

    p.vertex('FUNDRAISING & CONTRIBUTION WIZARD', STYLES.zone(), 24, 84, 1392, 256, { key: 'z_fund', layer: 'zones', rawHtml: false, trackBox: false });
    p.vertex('PORTFOLIO MONITORING, VOTES, CONTRACTS & SETTLEMENTS', STYLES.zone(), 24, 360, 1392, 364, { key: 'z_port', layer: 'zones', rawHtml: false, trackBox: false });

    addScreen(p, 'home', 'Investor Overview', '/nha-dau-tu', 'Summary · KYC card · Todo list', 48, 136, 224, 84, 'entry');
    addScreen(p, 'flist', 'Open Funding Batches', '/nha-dau-tu/lo', 'Filter Mode P open batches', 356, 136, 224, 84);
    addScreen(p, 'fdet', 'Funding Batch Detail', '/nha-dau-tu/lo/:code', 'Terms · Cost plan · Offtake buyer', 664, 136, 232, 84);
    addScreen(p, 'contrib', 'Contribute Wizard (5 States)', '/nha-dau-tu/gop-von/:code', 'kyc → risk → amount → pay ∥ contract', 984, 132, 404, 92);

    addScreen(p, 'plist', 'My Portfolio', '/nha-dau-tu/danh-muc', 'Contributed · Disbursed · Held', 48, 412, 232, 84);
    addScreen(p, 'pdet', 'Portfolio Batch Detail (5 Tabs)', '/nha-dau-tu/danh-muc/:code', 'khoan-gop · nhat-trinh · thiet-bi · bieu-quyet · quyet-toan', 360, 408, 392, 92);
    addScreen(p, 'votes', 'Collective Decisions', '/nha-dau-tu/bieu-quyet', 'EarlyLiquidation / SurplusSale votes', 836, 412, 256, 84);
    addScreen(p, 'contracts', 'Investment Contracts', '/nha-dau-tu/hop-dong', 'ContractViewer + sequential sign', 1148, 412, 240, 84);

    addScreen(p, 'setlist', 'Settlements List', '/nha-dau-tu/quyet-toan', 'Proposed / Disputed / PaidOut', 48, 588, 232, 84);
    addScreen(p, 'setdet', 'Settlement Statement', '/nha-dau-tu/quyet-toan/:id', 'Revenue Pool · Feedback (7d window)', 360, 588, 312, 84);
    addScreen(p, 'profile', 'Investor Profile (3 Tabs)', '/nha-dau-tu/ho-so', 'xac-minh (QR KYC) · tai-khoan · ho-so', 756, 588, 336, 84);
    addScreen(p, 'notif', 'Investor Notifications', '/nha-dau-tu/thong-bao', '6-source aggregated activity feed', 1148, 588, 240, 84);

    addNav(p, 'home', 'flist', 'explore', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addNav(p, 'flist', 'fdet', 'select', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addNav(p, 'fdet', 'contrib', 'commit capital', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addNav(p, 'contrib', 'contracts', 'sign contract', { straight: true, exitX: 0.7, exitY: 1, entryX: 0.5, entryY: 0 });
    addNav(p, 'home', 'plist', 'portfolio', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });
    addNav(p, 'plist', 'pdet', 'open batch', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addNav(p, 'pdet', 'votes', 'vote tab', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addNav(p, 'pdet', 'setdet', 'settlement tab', { straight: true, exitX: 0.4, exitY: 1, entryX: 0.5, entryY: 0 });
    addNav(p, 'setlist', 'setdet', 'inspect', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addNav(p, 'plist', 'setlist', 'nav', { dashed: true, straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });
    addNav(p, 'contrib', 'profile', 'KYC / org docs', { dashed: true, exitX: 0.3, exitY: 1, entryX: 0.5, entryY: 0, points: [[1105, 348], [924, 348], [924, 540]] });
    addNav(p, 'contracts', 'notif', 'alerts', { dashed: true, straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });

    p.addBottomChrome(
      `<b>Parallel Contribute Flow:</b> Step <code>pay</code> (VietQR) and Step <code>contract</code> (Viettel sequential sign) run concurrently (<code>?buoc=hop-dong</code>). ` +
        `Individual investors verify via eKYC / Mobile QR Handoff; Organization investors require Admin <code>LegalDossierVerified</code>.`
    );
    file.addPage(p);
  }

  // =========================================================================
  // FIGURE 3.4 — WEB: OPERATOR WORKSPACE & GRADEAI STATION (/operator/*)
  // =========================================================================
  {
    const p = new DiagramPage('fig-3-4-sf-operator', 'Figure 3.4 - Screen Flow Web Operator', 1480, 860);
    p.addHeader(
      'Figure 3.4',
      'Screen Flow — Web Operator Workspace & GradeAI Station (/operator/*)',
      'Role Guard: OperatorMember (Owner / Staff) · 10-Tab Batch Workspace, Raspberry Pi GradeAI Station & Fulfilment'
    );

    p.vertex('FARM PROFILE & BATCH LIFECYCLE', STYLES.zone(), 24, 84, 1432, 256, { key: 'z_farm', layer: 'zones', rawHtml: false, trackBox: false });
    p.vertex('DAILY OPERATIONS, GRADEAI STATION & EVIDENCE', STYLES.zone(), 24, 360, 1432, 196, { key: 'z_ops', layer: 'zones', rawHtml: false, trackBox: false });
    p.vertex('SALES, 2-WEIGH DELIVERY, DISBURSEMENTS & SETTLEMENT', STYLES.zone(), 24, 576, 1432, 188, { key: 'z_fin', layer: 'zones', rawHtml: false, trackBox: false });

    // Row 1: Farm & Batch
    addScreen(p, 'dash', 'Operator Dashboard', '/operator', 'KPIs · Active batches · Alerts', 44, 132, 208, 80, 'entry');
    addScreen(p, 'farm', 'Farm, Partners & Staff', '/operator/register | partners | members', 'Sites · RelatedParties · Supplier · OfftakeBuyer', 300, 132, 280, 80);
    addScreen(p, 'blist', 'My Batches', '/operator/batches', 'Draft · Funding · Sourcing · Selling', 628, 132, 204, 80);
    addScreen(p, 'bform', 'Create / Edit Batch', '/operator/batches/new | :code/edit', 'Terms · SKU Offers · CostPlan', 880, 132, 232, 80);
    addScreen(p, 'bws', 'Batch Workspace (10 Tabs)', '/operator/batches/:code/:tab', 'tong-quan · chi-phi · nguon-cua · luu-nuoi · nhat-ky · thiet-bi · thu-hoach · giao-hang · ban-hang · tien', 1152, 120, 284, 108);

    // Row 2: Daily Ops, GradeAI Station & Evidence
    addScreen(p, 'boxes', 'Box Map & Numbering', '/operator/boxes', 'Occupancy · Maintenance · Labels', 44, 412, 220, 80);
    addScreen(p, 'log', 'Daily Care Log', '/operator/log', 'Water & feed trends · Thresholds', 312, 412, 224, 80);
    addScreen(p, 'devices', 'GradeAI Station Workspace', '/operator/devices?batch=...', 'LAN Cam · Start · Remeasure · Grading · Network · Wi-Fi', 584, 404, 336, 96);
    addScreen(p, 'alerts', 'Operational Alerts', '/operator/alerts', 'Acknowledge · Escalation deadlines', 968, 412, 208, 80);
    addScreen(p, 'evid', 'Flagged Evidence & Explain', '/operator/evidence[/:id]', 'Submit explanation for flagged proof', 1220, 412, 216, 80);

    // Row 3: Sales, Delivery & Finance
    addScreen(p, 'pre', 'Pre-Orders Overview', '/operator/preorders', 'SKU quotas · Tranche schedules', 44, 628, 220, 80);
    addScreen(p, 'deliv', 'Deliveries & Shipment', '/operator/deliveries[/:no]', 'Dispatch weigh 1 · Receipt weigh 2 · QR', 312, 628, 248, 80);
    addScreen(p, 'claims', 'Claims & Returns', '/operator/claims', 'Respond within 48h SLA', 608, 628, 200, 80);
    addScreen(p, 'disb', 'Milestone Disbursements', '/operator/disbursements', 'Request Receipt / MidCycle release', 856, 628, 224, 80);
    addScreen(p, 'cont_set', 'Contracts, Payout & Settle', '/operator/contract | payout-account | settlement', 'Sign order 1 · Bank · Statements', 1128, 628, 308, 80);

    addNav(p, 'dash', 'farm', 'setup', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addNav(p, 'farm', 'blist', 'batches', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addNav(p, 'blist', 'bform', 'new / edit', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addNav(p, 'bform', 'bws', 'open', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addNav(p, 'bws', 'devices', 'start GradeAI', { exitX: 0.35, exitY: 1, entryX: 0.75, entryY: 0, points: [[1252, 344], [836, 344]] });
    addNav(p, 'dash', 'boxes', 'boxes', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });
    addNav(p, 'boxes', 'log', 'daily care', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addNav(p, 'log', 'devices', 'sensors / Pi', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addNav(p, 'devices', 'alerts', 'offline / high', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addNav(p, 'alerts', 'evid', 'explain flag', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addNav(p, 'pre', 'deliv', 'create shipment', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addNav(p, 'deliv', 'claims', 'post-delivery', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addNav(p, 'claims', 'disb', 'finance', { dashed: true, straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addNav(p, 'disb', 'cont_set', 'close batch', { dashed: true, straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addNav(p, 'boxes', 'pre', 'fulfilment', { dashed: true, straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });

    p.addBottomChrome(
      `<b>Operator Role Split:</b> <i>Owner</i> has full access (batch terms, contract sign order 1, disbursement requests, partner management); ` +
        `<i>Staff</i> operates boxes, daily care logs, live evidence capture, GradeAI weighing &amp; explanations.`
    );
    file.addPage(p);
  }

  // =========================================================================
  // FIGURE 3.5 — WEB: QC INSPECTOR PORTAL (/qc/*) — NEW IN BR v1.5
  // =========================================================================
  {
    const p = new DiagramPage('fig-3-5-sf-qc', 'Figure 3.5 - Screen Flow Web QC Inspector', 1360, 700);
    p.addHeader(
      'Figure 3.5',
      'Screen Flow — Web QC Inspector Portal (/qc/*)',
      'Role Guard: QcInspector (Independent Platform Pool · New in BR v1.5 / V018–V025) · Pure Monochrome'
    );

    p.vertex('QC WORKFLOWS (RANDOMLY ASSIGNED BY SYSTEM — CONFLICT-CHECKED)', STYLES.zone(), 24, 84, 1312, 516, { key: 'z_qc', layer: 'zones', rawHtml: false, trackBox: false });

    addScreen(p, 'tasks', 'QC Assigned Tasks Hub', '/qc', 'Unified queue: Incoming · Grading · Site Visits', 56, 296, 260, 92, 'entry');

    addScreen(p, 'inc_list', 'Incoming Inspection List', '/qc/kiem-dau-vao', 'Assigned GoodsReceipts (Inspecting)', 428, 128, 288, 76);
    addScreen(p, 'inc_det', 'Incoming Receipt Inspection', '/qc/kiem-dau-vao/:receiptNo', 'Per-crab species/health/weight → CrabUnit', 844, 128, 444, 76);

    addScreen(p, 'grd_list', 'Grading Queue List', '/qc/phan-hang', '1st Review & 2nd Review (Hold) batches', 428, 248, 288, 76);
    addScreen(p, 'grd_det', 'Batch Grading Decisions', '/qc/phan-hang/:batchCode', 'White/Red photos · C-index · Approve/Hold/Reject/Revise', 844, 248, 444, 76);

    addScreen(p, 'vis_list', 'Site Visit Schedule', '/qc/tham-trai', 'Mid-cycle farm visit assignments', 428, 368, 288, 76);
    addScreen(p, 'vis_det', 'Site Visit Report', '/qc/tham-trai/:assignmentId', 'Live GPS photo (≤2,000m) · Unlocks MidCycle tranche', 844, 368, 444, 76);

    addScreen(p, 'std', 'Grading Standards Reference', '/qc/chuan', 'Active T/SCFA 0014-2024 rule sets', 428, 488, 288, 76);

    addNav(p, 'tasks', 'inc_list', 'incoming', { exitX: 1, exitY: 0.2, entryX: 0, entryY: 0.5 });
    addNav(p, 'inc_list', 'inc_det', 'open receipt', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addNav(p, 'tasks', 'grd_list', 'grading', { exitX: 1, exitY: 0.42, entryX: 0, entryY: 0.5 });
    addNav(p, 'grd_list', 'grd_det', 'open batch', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addNav(p, 'tasks', 'vis_list', 'site visits', { exitX: 1, exitY: 0.65, entryX: 0, entryY: 0.5 });
    addNav(p, 'vis_list', 'vis_det', 'file report', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addNav(p, 'tasks', 'std', 'reference', { exitX: 1, exitY: 0.88, entryX: 0, entryY: 0.5 });

    p.addBottomChrome(
      `<b>Conflict-of-Interest Rule (BR-017):</b> QC Inspectors cannot hold <code>OperatorMember</code> role, are randomly assigned per session, and are automatically excluded from batches where they are Investor/Supplier/RelatedParty. Held crabs escalate to a distinct 2nd QC Inspector.`
    );
    file.addPage(p);
  }

  // =========================================================================
  // FIGURE 3.6 — WEB: PLATFORM ADMIN & EVIDENCE REVIEWER CONSOLE (/admin/*)
  // =========================================================================
  {
    const p = new DiagramPage('fig-3-6-sf-admin', 'Figure 3.6 - Screen Flow Web Admin', 1480, 860);
    p.addHeader(
      'Figure 3.6',
      'Screen Flow — Web Platform Admin & Evidence Reviewer Console (/admin/*)',
      'Role Guards: PlatformAdmin (full admin routes) · EvidenceReviewer (isolated /admin/evidence* queue)'
    );

    p.vertex('GOVERNANCE, PARTIES, USERS & BATCH APPROVAL', STYLES.zone(), 24, 84, 1432, 224, { key: 'z_gov', layer: 'zones', rawHtml: false, trackBox: false });
    p.vertex('QUALITY, GRADEAI DEVICES, EVIDENCE & DISPUTES', STYLES.zone(), 24, 328, 1432, 204, { key: 'z_qual', layer: 'zones', rawHtml: false, trackBox: false });
    p.vertex('FINANCE, SETTLEMENTS, PARAMETERS & AUDIT', STYLES.zone(), 24, 552, 1432, 212, { key: 'z_fin', layer: 'zones', rawHtml: false, trackBox: false });

    // Row 1
    addScreen(p, 'dash', 'Admin Dashboard', '/admin', 'Platform KPIs · CSV reports', 44, 140, 200, 80, 'entry');
    addScreen(p, 'parties', 'Parties & Legal Dossiers', '/admin/parties[/:partyId]', 'Verify Org PDFs · PartnerRoles', 284, 140, 224, 80);
    addScreen(p, 'ops', 'Operators Review', '/admin/operators', 'Approve / Reject / Suspend farm', 548, 140, 200, 80);
    addScreen(p, 'users', 'Users, eKYC & QC Pool', '/admin/users[/:id] | /admin/qc', 'Lock · Exceptions · Grant QcInspector', 788, 140, 248, 80);
    addScreen(p, 'batches', 'Batch Review & Create T/A', '/admin/batches[/:code | new]', '6 tabs: ops · qc · terms · offers · cost · contracts', 1076, 132, 356, 96);

    // Row 2
    addScreen(p, 'rules', 'Grading Rule Sets', '/admin/grading[/:id]', 'T/SCFA 0014-2024 Draft → Active', 44, 384, 224, 80);
    addScreen(p, 'devs', 'IoT & GradeAI Devices', '/admin/devices', 'Register Pi/ESP32 · Rotate X-Device-Key', 316, 384, 248, 80);
    addScreen(p, 'evid', 'Evidence Review Queue', '/admin/evidence[/:id]', 'EvidenceReviewer ONLY · Pass/Fail/NeedMore', 612, 380, 288, 88, 'guard');
    addScreen(p, 'alerts', 'System Alerts', '/admin/alerts', 'Monitor & Resolve escalated alerts', 948, 384, 212, 80);
    addScreen(p, 'claims', 'Escalated Claims', '/admin/claims[/:claimNo]', 'Final binding Admin claim decision', 1204, 384, 228, 80);

    // Row 3
    addScreen(p, 'fund', 'Funding Monitor', '/admin/funding', 'Capital progress · Close-due trigger', 44, 616, 220, 80);
    addScreen(p, 'tranches', 'Milestone Tranches', '/admin/tranches', 'Release / Explain / Block tranches', 308, 616, 224, 80);
    addScreen(p, 'finance', 'Finance & Reconciliation', '/admin/finance', 'Tabs: PaymentInstructions · Unmatched', 576, 616, 252, 80);
    addScreen(p, 'settle', 'Batch Settlements', '/admin/settlements[/:id]', 'Calculate · Propose · Approve · Payout', 872, 616, 260, 80);
    addScreen(p, 'params', 'Params & Audit Log', '/admin/parameters | /admin/audit-log', '18 effective-dated params · Hash-chain CSV', 1176, 616, 256, 80);

    // Navigation spine
    addNav(p, 'dash', 'parties', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addNav(p, 'parties', 'ops', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addNav(p, 'ops', 'users', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addNav(p, 'users', 'batches', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addNav(p, 'dash', 'rules', 'quality', { dashed: true, straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });
    addNav(p, 'rules', 'devs', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addNav(p, 'devs', 'alerts', '', { exitX: 0.85, exitY: 1, entryX: 0.15, entryY: 1, points: [[526, 496], [980, 496]] });
    addNav(p, 'alerts', 'claims', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addNav(p, 'rules', 'fund', 'finance', { dashed: true, straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });
    addNav(p, 'fund', 'tranches', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addNav(p, 'tranches', 'finance', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addNav(p, 'finance', 'settle', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addNav(p, 'settle', 'params', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });

    p.addBottomChrome(
      `<b>Separation of Duties:</b> <code>/admin/evidence[/:id]</code> is strictly isolated to <code>EvidenceReviewer</code> (blocked from batches where reviewer invested); ` +
        `all other <code>/admin/*</code> routes require <code>PlatformAdmin</code>.`
    );
    file.addPage(p);
  }

  // =========================================================================
  // FIGURE 3.7 — MOBILE FLUTTER APP SCREEN FLOW (SHARED + 4 ROLE SHELLS)
  // =========================================================================
  {
    const p = new DiagramPage('fig-3-7-sf-mobile', 'Figure 3.7 - Screen Flow Mobile App', 1480, 880);
    p.addHeader(
      'Figure 3.7',
      'Screen Flow — Mobile Flutter Application (4 Role Shells)',
      'Source: mobile/lib/app/router.dart (GoRouter StatefulShellRoute) · Operator, QC, Investor (QR KYC) & Customer'
    );

    p.vertex('SHARED ENTRY & PUBLIC TRACE', STYLES.zone(), 24, 80, 1432, 128, { key: 'z_shared', layer: 'zones', rawHtml: false, trackBox: false });
    p.vertex('CUSTOMER SHELL (/c/*)', STYLES.zone(), 24, 224, 344, 560, { key: 'z_c', layer: 'zones', rawHtml: false, trackBox: false });
    p.vertex('INVESTOR SHELL (/i/*)', STYLES.zone(), 384, 224, 348, 560, { key: 'z_i', layer: 'zones', rawHtml: false, trackBox: false });
    p.vertex('OPERATOR SHELL (/o/*)', STYLES.zone(), 748, 224, 348, 560, { key: 'z_o', layer: 'zones', rawHtml: false, trackBox: false });
    p.vertex('QC INSPECTOR SHELL (/q/*)', STYLES.zone(), 1112, 224, 344, 560, { key: 'z_q', layer: 'zones', rawHtml: false, trackBox: false });

    // Shared top bar
    addScreen(p, 'onb', 'Onboarding', '/onboarding', 'Initial splash', 48, 116, 176, 68, 'entry');
    addScreen(p, 'mlogin', 'Login (+ Deep Link)', '/login?next=kyc&ref=...', 'Role home priority: O→Q→I→C', 284, 116, 248, 68, 'entry');
    addScreen(p, 'mscan', 'QR Order Scanner', '/scan (Center FAB)', 'Camera scan (no auth required)', 608, 116, 224, 68);
    addScreen(p, 'mtrace', 'Trace Result', '/trace/:code', 'Batch · SupplyLot · SKU', 892, 116, 208, 68);
    addScreen(p, 'mshared', 'Shared Sub-Screens', '/batches/:code | /account/payout', '/unsupported (Admin/Reviewer)', 1160, 116, 272, 68, 'guard');

    // Customer /c/*
    addScreen(p, 'c_nav', 'Bottom Nav (4 Tabs + Scan)', '/c/orders | batches | deliveries | account', 'Badge on pending deliveries', 44, 268, 304, 76, 'guard');
    addScreen(p, 'c_ord', 'Order Detail & Acceptance', '/c/orders/:orderNo', '2-weigh confirm · VietQR · Rating', 44, 384, 304, 76);
    addScreen(p, 'c_clm', 'Submit Claim Form', '/c/orders/:orderNo/claim', 'Live camera photo proof', 44, 500, 304, 76);
    addScreen(p, 'c_cdet', 'Claim Detail', '/c/claims/:claimNo', 'Track response & resolution', 44, 616, 304, 76);

    // Investor /i/*
    addScreen(p, 'i_nav', 'Bottom Nav (4 Tabs + Scan)', '/i/home | batches | notifications | account', 'Badge on unread notifications', 404, 268, 308, 76, 'guard');
    addScreen(p, 'i_kyc', 'Live Camera eKYC (QR Handoff)', '/i/kyc?ref={token}', 'Deep link from Web · 3 live shots', 404, 384, 308, 76, 'modal');
    addScreen(p, 'i_port', 'Portfolio Detail (5 Tabs)', '/i/portfolio/:code?tab=...', 'Contributions · Timeline · IoT · Vote · Settle', 404, 500, 308, 76);
    addScreen(p, 'i_sub', 'Contracts, Votes & Settlements', '/i/contracts | /i/votes | /i/settlements[/:id]', 'Statement review & voting', 404, 616, 308, 76);

    // Operator /o/*
    addScreen(p, 'o_nav', 'Bottom Nav (4 Tabs + Capture)', '/o/today | batches | deliveries | account', 'Center FAB → /o/capture', 768, 268, 308, 76, 'guard');
    addScreen(p, 'o_batch', 'Batch Box Map & Crab Sheet', '/o/batches/:code', 'AssignBoxSheet · CrabSheet · Restock', 768, 384, 308, 76);
    addScreen(p, 'o_meas', 'GradeAI Measure & Capture', '/o/measure/:batch | /o/capture', 'Pi session / manual caliper · Live proof', 768, 500, 308, 76);
    addScreen(p, 'o_ship', 'Shipments, Logs, Alerts & Evid', '/o/shipments/:no | logs | alerts | evidence', '2-weigh forms · Explanations', 768, 616, 308, 76);

    // QC /q/*
    addScreen(p, 'q_nav', 'Bottom Nav (4 Tabs + Visits)', '/q/tasks | incoming | grading | account', 'Badges per queue · FAB → /q/visits', 1132, 268, 304, 76, 'guard');
    addScreen(p, 'q_inc', 'Incoming Receipt Check', '/q/incoming/:receiptNo', 'Per-crab intake form → CrabUnit', 1132, 384, 304, 76);
    addScreen(p, 'q_grd', 'Batch Grading Decisions', '/q/grading/:batchCode', 'Approve / Hold / Reject / Revise', 1132, 500, 304, 76);
    addScreen(p, 'q_vis', 'Site Visit Report (GPS)', '/q/visits/:assignmentId', 'BoxPicker + GPS live photo (≤2km)', 1132, 616, 304, 76);

    // Edges
    addNav(p, 'onb', 'mlogin', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addNav(p, 'mscan', 'mtrace', 'QR decoded', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addNav(p, 'mlogin', 'c_nav', 'Customer', { exitX: 0.2, exitY: 1, entryX: 0.5, entryY: 0, points: [[334, 212], [196, 212]] });
    addNav(p, 'mlogin', 'i_nav', 'Investor', { exitX: 0.45, exitY: 1, entryX: 0.5, entryY: 0, points: [[396, 212], [558, 212]] });
    addNav(p, 'mlogin', 'o_nav', 'Operator', { exitX: 0.7, exitY: 1, entryX: 0.5, entryY: 0, points: [[458, 212], [922, 212]] });
    addNav(p, 'mlogin', 'q_nav', 'QC', { exitX: 0.9, exitY: 1, entryX: 0.5, entryY: 0, points: [[508, 212], [1284, 212]] });

    addNav(p, 'c_nav', 'c_ord', '', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });
    addNav(p, 'c_ord', 'c_clm', '', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });
    addNav(p, 'c_clm', 'c_cdet', '', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });

    addNav(p, 'i_nav', 'i_kyc', 'QR / profile', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });
    addNav(p, 'i_kyc', 'i_port', '', { dashed: true, straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });
    addNav(p, 'i_port', 'i_sub', '', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });

    addNav(p, 'o_nav', 'o_batch', '', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });
    addNav(p, 'o_batch', 'o_meas', '', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });
    addNav(p, 'o_meas', 'o_ship', '', { dashed: true, straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });

    addNav(p, 'q_nav', 'q_inc', '', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });
    addNav(p, 'q_inc', 'q_grd', '', { dashed: true, straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });
    addNav(p, 'q_grd', 'q_vis', '', { dashed: true, straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });

    p.addBottomChrome(
      `<b>Mobile Role Support:</b> Multi-role accounts switch shells inside the <code>Account</code> tab. <code>PlatformAdmin</code> and <code>EvidenceReviewer</code> are web-only (routed to <code>/unsupported</code>). Deep link <code>crabshare://app/i/kyc?ref=...</code> enforces account-bound eKYC.`
    );
    file.addPage(p);
  }

  return file;
}

if (require.main === module) {
  const driveOut = path.resolve('D:/crabshare-work/CrabShare_Diagrams_v4_Drive/01_SRS_Report3/CrabShare_Screen_Flow.drawio');
  const file = buildAllScreenFlows();
  const errs = file.writeTo(driveOut);
  console.log(`Generated (${file.pages.length} pages): ${driveOut}`);
  if (errs.length) {
    console.error('VALIDATION ERRORS:\n' + errs.join('\n'));
    process.exit(1);
  } else {
    console.log('Geometry & bounds validation: PASSED (0 errors)');
  }
}

module.exports = { buildAllScreenFlows };
