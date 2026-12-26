'use strict';
/**
 * CrabShare Sequence Diagrams (v4.1 — Pure Monochrome · UML 2.5 · 100% English)
 * 33 luồng chi tiết bao phủ toàn diện 7 Workflows (Report 4 — SDD §3.6, Figures 4.27 .. 4.59):
 *  - Mỗi hình chỉ 4–5 lifelines (chữ to rõ chuẩn A4, tuyệt đối không nhồi 11 lifelines)
 *  - Activation bars ở layer zones (không che nhãn), Combined Fragments (alt/opt/loop) có đệm guard sạch
 *  - Khớp 100% Controllers, Services, Endpoints, Triggers & Jobs thực tế trên main@fc6e356 (V001–V033)
 */

const path = require('path');
const {
  DiagramPage,
  SequenceBuilder,
  DrawioFile,
} = require('./lib');

function makeSeq(cfg) {
  const W = cfg.width ?? 1440;
  const H = cfg.height ?? 860;
  const page = new DiagramPage(cfg.id, cfg.tabName, W, H);
  page.addHeader(cfg.figNo, cfg.title, cfg.subtitle);

  const sb = new SequenceBuilder(page, cfg.lifelines, {
    boxW: cfg.boxW ?? 176,
    stepY: cfg.stepY ?? 38,
    marginX: cfg.marginX ?? 48,
  });

  cfg.build(sb, page);
  page.height = Math.max(H, Math.ceil((sb.curY + 116) / 4) * 4);
  sb.finishLifelines();

  page.addBottomChrome(
    cfg.legend ??
      `<b>UML 2.5 Sequence Legend:</b> <b>Solid filled arrow</b> = Synchronous call &nbsp;|&nbsp; <b>Dashed open arrow</b> = Return / reply &nbsp;|&nbsp; ` +
        `<b>Gray vertical bar</b> = Activation &nbsp;|&nbsp; <b>Dashed lifeline box («sandbox»)</b> = Sandbox external port on <code>main</code>.`
  );
  return page;
}

function buildAllSequences() {
  const file = new DrawioFile();

  // =========================================================================
  // WF-01: IDENTITY, UNIFIED PARTY, KYC, PAYOUT & FARM SETUP (Fig 4.27 - 4.31)
  // =========================================================================

  // === FIG 4.27: AUTH REGISTRATION, JWT LOGIN & RATE LIMITING ===
  file.addPage(
    makeSeq({
      id: 'fig-4-27-seq-auth-jwt',
      tabName: 'Figure 4.27 - Sequence Auth Register Login',
      figNo: 'Figure 4.27',
      title: 'Sequence Diagram — Account Registration, JWT Login, Google OIDC & Throttling',
      subtitle: 'WF-01 · AuthController · AuthService · GoogleTokenVerifier (V034) · LoginAttemptLimiter · TokenService (V001, V018, V034)',
      lifelines: [
        { key: 'u', stereo: 'actor', name: 'Guest / User' },
        { key: 'ctrl', stereo: 'controller', name: 'AuthController' },
        { key: 'svc', stereo: 'service', name: 'AuthService', highlight: true },
        { key: 'sec', stereo: 'component', name: 'Limiter / Token / Google' },
        { key: 'db', stereo: 'persistence', name: 'SQL Server' },
      ],
      build: (sb) => {
        const y0 = sb.msg('u', 'ctrl', '1. POST /api/auth/register { email, password, role } (+ TermsDialog)');
        sb.msg('ctrl', 'svc', '2. RegisterAsync(req)');
        sb.msg('svc', 'db', '3. Verify unique Email · hash password · INSERT app_user + party (DT...)');
        sb.msg('svc', 'sec', '4. IssueJwt(userId, roles, securityStamp)');
        sb.msg('svc', 'u', '5. 201 Created { token, customerProfileRequired }', { kind: 'return' });

        sb.msg('u', 'ctrl', '6. POST /api/auth/login { email, password }');
        sb.msg('ctrl', 'svc', '7. LoginAsync(req)');
        sb.msg('svc', 'sec', '8. CheckThrottle(ip, email)');

        const fTop = sb.curY - 6;
        sb.curY += 38;
        sb.msg('sec', 'u', '9a. 429 Too Many Requests (locked window)', { kind: 'return' });
        const divY = sb.curY + 4;
        sb.curY += 42;
        sb.msg('svc', 'db', '9b. Load app_user + roles · verify hash · reset failure count');
        sb.msg('svc', 'sec', '10b. IssueJwt(userId, roles, securityStamp)');
        sb.msg('svc', 'u', '11b. 200 OK { token, user, roles }', { kind: 'return', bold: true });
        const fBot = sb.curY + 4;
        sb.fragment('alt', 'Throttle Threshold Exceeded', 0, 4, fTop, fBot, [{ y: divY, guard: 'Within Limit & Credentials Valid' }]);

        sb.curY = fBot + 22;
        const gTop = sb.curY - 6;
        sb.curY += 38;
        sb.msg('u', 'ctrl', '12. POST /api/auth/google { idToken, role? } (Web Google OIDC)');
        sb.msg('svc', 'sec', '13. GoogleTokenVerifier.VerifyAsync(idToken) → verified sub + email');
        sb.msg('svc', 'db', '14. Lookup/Link app_user.google_subject (UQ) or create user + party');
        sb.msg('svc', 'u', '15. 200 OK { token, user, customerProfileRequired }', { kind: 'return', bold: true });
        const gBot = sb.curY + 4;
        sb.fragment('opt', 'Google OIDC Sign-In / Sign-Up (V034 · PR #139)', 0, 4, gTop, gBot);
        sb.activation('svc', y0 + 38, gBot - 8);
      },
    })
  );

  // === FIG 4.28: 3-STEP PROFILE SETUP & ORG LEGAL DOSSIER (V027, V032) ===
  file.addPage(
    makeSeq({
      id: 'fig-4-28-seq-orgdocs',
      tabName: 'Figure 4.28 - Sequence Profile OrgDocs',
      figNo: 'Figure 4.28',
      title: 'Sequence Diagram — 3-Step Profile Setup & Organization Legal Dossier',
      subtitle: 'WF-01 · MyPartyController · AdminPartiesController · PartyDocumentService · CloudinaryFileStorage (V027, V032)',
      lifelines: [
        { key: 'u', stereo: 'actor', name: 'Customer / Investor' },
        { key: 'web', stereo: 'boundary', name: 'Web ProfileSetup' },
        { key: 'api', stereo: 'service', name: 'Party / DocService', highlight: true },
        { key: 'cld', stereo: 'external', name: 'Cloudinary API' },
        { key: 'db', stereo: 'persistence', name: 'SQL Server' },
      ],
      build: (sb) => {
        const y0 = sb.msg('u', 'web', '1. Redirect to /hoan-thien-ho-so (3-step wizard)');
        sb.msg('u', 'web', '2. Step 1: Select PartyType (Individual | Household | Company)');
        sb.msg('web', 'api', '3. PUT /api/me/party (legalName, taxCode, representative)');
        sb.msg('api', 'db', '4. UPDATE party · if Org → VerificationStatus = Pending');

        const fTop = sb.curY - 6;
        sb.curY += 38;
        sb.msg('u', 'web', '5. Step 2: Upload BizReg / License / Auth PDF or Image (≤ 5MB)');
        sb.msg('web', 'api', '6. POST /api/me/party/documents (multipart)');
        sb.msg('api', 'cld', '7. Upload authenticated asset (crabshare/party-docs/..., overwrite=false)');
        sb.msg('cld', 'api', '8. Return cloudinary:.../authenticated URI', { kind: 'return' });
        sb.msg('api', 'db', '9. INSERT party_document (DocType, FileUri, UploadedAt)');
        const fBot = sb.curY + 4;
        sb.fragment('opt', 'PartyType != Individual (BR-009 Legal Dossier Required)', 0, 4, fTop, fBot);

        sb.curY = fBot + 24;
        sb.msg('web', 'api', '10. Step 3: PUT /api/me/party (contact + delivery site GPS)');
        sb.msg('api', 'db', '11. SET app_user.customer_profile_completed_at = NOW · INSERT party_site');
        sb.msg('api', 'web', '12. 200 OK (Portal unlocked; Org awaits Admin LegalDossierVerified)', { kind: 'return', bold: true });
        sb.activation('api', y0 + 76, sb.curY - 24);
      },
    })
  );

  // === FIG 4.29: INDIVIDUAL EKYC & CROSS-DEVICE QR KYC HANDOFF (V033) ===
  file.addPage(
    makeSeq({
      id: 'fig-4-29-seq-qrkyc',
      tabName: 'Figure 4.29 - Sequence QR KYC Handoff',
      figNo: 'Figure 4.29',
      title: 'Sequence Diagram — Individual eKYC & Cross-Device Account-Bound QR Handoff',
      subtitle: 'WF-01 · KycHandoffsController · KycHandoffService · AccountsController · FakeEkycProvider (V033, 5m TTL)',
      lifelines: [
        { key: 'web', stereo: 'boundary', name: 'Web Browser' },
        { key: 'api', stereo: 'service', name: 'KycHandoff / AccountSvc', highlight: true },
        { key: 'db', stereo: 'persistence', name: 'SQL Server' },
        { key: 'mob', stereo: 'boundary', name: 'Mobile Flutter App' },
        { key: 'ekyc', stereo: 'external', name: 'eKYC Provider', status: 'sandbox' },
      ],
      build: (sb) => {
        const y0 = sb.msg('web', 'api', '1. POST /api/me/kyc/handoffs');
        sb.msg('api', 'db', '2. Cancel prior Pending · INSERT kyc_handoff (SHA-256 tokenHash, TTL 5m)');
        sb.msg('api', 'web', '3. 201 { handoffId, token } → render QR crabshare://app/i/kyc?ref=...', { kind: 'return' });
        sb.msg('web', 'mob', '4. User scans QR with Flutter app (deep link)', { kind: 'async', dashed: true });
        sb.msg('mob', 'api', '5. POST /api/me/kyc/handoffs/claim { token } (Bearer JWT)');

        const fTop = sb.curY - 6;
        sb.curY += 38;
        sb.msg('api', 'mob', '6a. 403 kyc.handoff_account_mismatch (different UserId)', { kind: 'return' });
        const divY = sb.curY + 4;
        sb.curY += 42;
        sb.msg('api', 'db', '6b. Atomic UPDATE kyc_handoff SET status = Claimed');
        sb.msg('api', 'mob', '7. 200 Claimed → open live Camera (ID front/back + selfie)', { kind: 'return' });
        sb.msg('mob', 'api', '8. POST /api/kyc/ekyc (multipart 3 images, ≤5MB each)');
        sb.msg('api', 'ekyc', '9. Verify stream (OCR + FaceMatch; ID photos NEVER stored)');
        sb.msg('ekyc', 'api', '10. { Passed: true, extractedLegalName }', { kind: 'return' });
        sb.msg('api', 'db', '11. INSERT kyc_check · UPDATE investor/party = Verified');
        sb.msg('api', 'mob', '12. 200 Verified', { kind: 'return', bold: true });
        const fBot = sb.curY + 4;
        sb.fragment('alt', 'JWT UserId != handoff.UserId', 1, 4, fTop, fBot, [{ y: divY, guard: 'Same UserId & within 5-min TTL' }]);

        sb.curY = fBot + 22;
        sb.msg('web', 'api', '13. GET /api/me/kyc/handoffs/{id} (poll) → Claimed & Verified', { kind: 'return', bold: true });
        sb.activation('api', y0, sb.curY - 24);
      },
    })
  );

  // === FIG 4.30: PAYOUT ACCOUNT MAINTENANCE & BANK NAME MATCHING ===
  file.addPage(
    makeSeq({
      id: 'fig-4-30-seq-payout-acct',
      tabName: 'Figure 4.30 - Sequence Payout Account',
      figNo: 'Figure 4.30',
      title: 'Sequence Diagram — Maintain Payout Account, Bank Name Match & Encryption',
      subtitle: 'WF-01 · PaymentProfilesController · PaymentProfileService · BankNameMatcher · PayoutAccountProtection (TL-06)',
      lifelines: [
        { key: 'u', stereo: 'actor', name: 'Investor / Operator' },
        { key: 'svc', stereo: 'service', name: 'PaymentProfileService', highlight: true },
        { key: 'bnk', stereo: 'external', name: 'BankNameMatcher', status: 'sandbox' },
        { key: 'sec', stereo: 'component', name: 'PayoutProtection' },
        { key: 'db', stereo: 'persistence', name: 'SQL Server + Audit' },
      ],
      build: (sb) => {
        const y0 = sb.msg('u', 'svc', '1. PUT /api/me/payout-account { bankCode, accountNo, holderName }');
        sb.msg('svc', 'db', '2. Verify Party eKYC / LegalDossier Verified & load legalName');
        sb.msg('svc', 'bnk', '3. MatchHolderNameAsync(bankCode, accountNo, expectedLegalName)');

        const fTop = sb.curY - 6;
        sb.curY += 38;
        sb.msg('bnk', 'svc', '4a. { Matched: false, reason } → 422 payout.name_mismatch', { kind: 'return' });
        const divY = sb.curY + 4;
        sb.curY += 42;
        sb.msg('bnk', 'svc', '4b. { Matched: true, verifiedHolderName }', { kind: 'return' });
        sb.msg('svc', 'sec', '5b. Encrypt(accountNo) via DataProtection + compute maskedAccountNo');
        sb.msg('svc', 'db', '6b. Deactivate prior active payout_account · INSERT new active row');
        sb.msg('svc', 'db', '7b. Append AuditLog entry (maskedAccountNo only; plaintext never logged)');
        sb.msg('svc', 'u', '8b. 200 OK { maskedAccountNo, bankCode, nameMatchStatus: Matched }', { kind: 'return', bold: true });
        const fBot = sb.curY + 4;
        sb.fragment('alt', 'Holder Name Mismatch', 0, 4, fTop, fBot, [{ y: divY, guard: 'Verified Legal Name Match' }]);
        sb.activation('svc', y0, sb.curY - 12);
      },
    })
  );

  // === FIG 4.31: OPERATOR APPLICATION, ADMIN REVIEW & BOX REGISTRATION ===
  file.addPage(
    makeSeq({
      id: 'fig-4-31-seq-operator-box',
      tabName: 'Figure 4.31 - Sequence Operator & Boxes',
      figNo: 'Figure 4.31',
      title: 'Sequence Diagram — Operator Application, Admin Verification & Box Registration',
      subtitle: 'WF-01 · OperatorsController · AdminOperatorsController · OperatorReviewService · BoxesController · BoxService',
      lifelines: [
        { key: 'op', stereo: 'actor', name: 'Operator Applicant' },
        { key: 'adm', stereo: 'actor', name: 'Platform Admin' },
        { key: 'svc', stereo: 'service', name: 'Operator / ReviewSvc', highlight: true },
        { key: 'box', stereo: 'service', name: 'BoxService' },
        { key: 'db', stereo: 'persistence', name: 'SQL Server + Audit' },
      ],
      build: (sb) => {
        const y0 = sb.msg('op', 'svc', '1. POST /api/operators/apply { farmName, capacity, farmSiteGps, bio }');
        sb.msg('svc', 'db', '2. Verify eKYC/LegalDossier + PayoutAccount · INSERT operator (Pending)');
        sb.msg('svc', 'op', '3. 201 Application Pending Review', { kind: 'return' });

        sb.msg('adm', 'svc', '4. POST /api/admin/operators/{id}/review { Approve | Reject, approvedCap }');
        const fTop = sb.curY - 6;
        sb.curY += 38;
        sb.msg('svc', 'db', '5a. UPDATE operator = Approved · grant OperatorMember role + Farmer PartnerRole');
        sb.msg('svc', 'db', '6a. Append AuditLog("operator", id, "approve")');
        const divY = sb.curY + 4;
        sb.curY += 42;
        sb.msg('svc', 'db', '5b. UPDATE operator = Rejected · store rejectionReason');
        const fBot = sb.curY + 4;
        sb.fragment('alt', 'Admin Approves Operator', 1, 4, fTop, fBot, [{ y: divY, guard: 'Admin Rejects Application' }]);

        sb.curY = fBot + 24;
        sb.msg('op', 'box', '7. POST /api/boxes/register-range { prefix, fromNo, toNo, rack, tier }');
        sb.msg('box', 'db', '8. Validate count ≤ operator.ApprovedCapacity · INSERT physical_slot rows');
        sb.msg('box', 'op', '9. 201 Registered PhysicalSlots (Available)', { kind: 'return', bold: true });
        sb.activation('svc', y0, fBot);
      },
    })
  );

  // =========================================================================
  // WF-02: BATCH SETUP, COST PLAN, APPROVAL & DISCOVERY (Fig 4.32 - 4.34)
  // =========================================================================

  // === FIG 4.32: CREATE BATCH, STANDARD COST PLAN & SKU OFFERS ===
  file.addPage(
    makeSeq({
      id: 'fig-4-32-seq-batch-create',
      tabName: 'Figure 4.32 - Sequence Batch Create CostPlan',
      figNo: 'Figure 4.32',
      title: 'Sequence Diagram — Create Batch, Author Standard Cost Plan & SKU Offers',
      subtitle: 'WF-02 · BatchesController · BatchService · TrancheScheduleResolver (Modes P / T / A · BR-040..048)',
      lifelines: [
        { key: 'op', stereo: 'actor', name: 'Operator / Admin' },
        { key: 'svc', stereo: 'service', name: 'BatchService', highlight: true },
        { key: 'tr', stereo: 'component', name: 'TrancheResolver' },
        { key: 'db', stereo: 'persistence', name: 'SQL Server' },
      ],
      build: (sb) => {
        const y0 = sb.msg('op', 'svc', '1. POST /api/batches (Mode P) or /api/admin/batches (Mode T/A)');
        sb.msg('svc', 'db', '2. Verify Approved Operator & FarmSite · INSERT batch (Draft) + batch_participant');
        sb.msg('op', 'svc', '3. PUT /api/batches/{code}/cost-plan { seedQty, items(incl. MortalityReserve), tranches }');
        sb.msg('svc', 'tr', '4. ResolveAndValidateSchedule(tranches) → verify ΣSharePct == 100%');
        sb.msg('svc', 'db', '5. INSERT standard_cost_version (Draft) + items + tranche_plan · compute CostPerCrab');
        sb.msg('op', 'svc', '6. PUT /api/batches/{code}/offers { specId, pricePerKg, offeredQty, convWeightG }');
        sb.msg('svc', 'svc', '7. Validate SKU Price Ordering (SPECIAL ≥ G1; XL ≥ L ≥ M · BR-043) & FloorPrice');
        sb.msg('svc', 'db', '8. UPSERT offer rows + remuneration_tier bands (Mode P)');
        sb.msg('op', 'svc', '9. POST /api/batches/{code}/submit');
        sb.msg('svc', 'db', '10. Verify completeness (CostPlan + Offers + OfftakeBuyer + Radius) · status = PendingApproval');
        sb.msg('svc', 'op', '11. 200 Submitted for Admin 6-Tab Review', { kind: 'return', bold: true });
        sb.activation('svc', y0, sb.curY - 24);
      },
    })
  );

  // === FIG 4.33: ADMIN 6-TAB BATCH REVIEW, LOCK & ESCROW PROVISION ===
  file.addPage(
    makeSeq({
      id: 'fig-4-33-seq-batch-approve',
      tabName: 'Figure 4.33 - Sequence Batch Approval Lock',
      figNo: 'Figure 4.33',
      title: 'Sequence Diagram — Admin 6-Tab Batch Review, Irreversible Lock & Escrow',
      subtitle: 'WF-02 · AdminBatchesController · BatchReviewService · IBatchAccountProvisioner · SQL Lock Triggers',
      lifelines: [
        { key: 'adm', stereo: 'actor', name: 'Platform Admin' },
        { key: 'svc', stereo: 'service', name: 'BatchReviewService', highlight: true },
        { key: 'psp', stereo: 'external', name: 'Payment Gateway', status: 'sandbox' },
        { key: 'db', stereo: 'persistence', name: 'SQL Server + Triggers' },
        { key: 'aud', stereo: 'cross-cutting', name: 'IAuditLog' },
      ],
      build: (sb) => {
        const y0 = sb.msg('adm', 'svc', '1. GET /api/admin/batches/{code}/review (6 review tabs)');
        sb.msg('adm', 'svc', '2. POST /api/admin/batches/{code}/approve (or /request-revision | /reject)');
        sb.msg('svc', 'psp', '3. ProvisionBatchAccountAsync(batchCode)');
        sb.msg('psp', 'svc', '4. Virtual Escrow Account No (SBX{code})', { kind: 'return' });
        sb.msg('svc', 'db', '5. UPDATE standard_cost_version = Locked (SQL triggers block future mutations)');
        sb.msg('svc', 'db', '6. Lock active GradeRuleSetId · INSERT batch_account (Open)');

        const fTop = sb.curY - 6;
        sb.curY += 38;
        sb.msg('svc', 'db', '7a. batch.status = Funding · freeze PlatformFeeRatePct & MinContribution');
        const divY = sb.curY + 4;
        sb.curY += 42;
        sb.msg('svc', 'db', '7b. batch.status = Sourcing · FundedQuantity = SeedQuantity');
        const fBot = sb.curY + 4;
        sb.fragment('alt', 'BatchMode == P', 1, 3, fTop, fBot, [{ y: divY, guard: 'BatchMode == T or A' }]);

        sb.curY = fBot + 22;
        sb.msg('svc', 'aud', '8. WriteAsync("batch", id, "approve", old, new) [SHA-256 chain]');
        sb.msg('svc', 'adm', '9. 200 Approved & Locked', { kind: 'return', bold: true });
        sb.activation('svc', y0, sb.curY - 24);
      },
    })
  );

  // === FIG 4.34: PUBLIC BATCH EXPLORE, FARM PROFILE & INVESTOR PORTFOLIO ===
  file.addPage(
    makeSeq({
      id: 'fig-4-34-seq-explore-portfolio',
      tabName: 'Figure 4.34 - Sequence Explore & Portfolio',
      figNo: 'Figure 4.34',
      title: 'Sequence Diagram — Public Batch Exploration, Farm Map & Investor Portfolio',
      subtitle: 'WF-02 · BatchesController · BatchExploreService · PublicFarmProfileService · PortfolioController · NotificationsController',
      lifelines: [
        { key: 'u', stereo: 'actor', name: 'Investor / Customer' },
        { key: 'exp', stereo: 'service', name: 'BatchExplore / FarmSvc', highlight: true },
        { key: 'port', stereo: 'service', name: 'Portfolio / NotifySvc', highlight: true },
        { key: 'db', stereo: 'persistence', name: 'SQL Server' },
      ],
      build: (sb) => {
        const y0 = sb.msg('u', 'exp', '1. GET /api/batches/explore?lat=&lng=&mode= (Public / Map discovery)');
        sb.msg('exp', 'db', '2. Query Funding/Open batches, locked StandardCost, SKU Offers & Haversine radius');
        sb.msg('exp', 'u', '3. 200 Batch Cards (BR-049: NEVER display expected return / yield %)', { kind: 'return' });
        sb.msg('u', 'exp', '4. GET /api/farms/{operatorId}/profile');
        sb.msg('exp', 'db', '5. Load PublicFarmProfile, completed batches, survival history & rating stats');
        sb.msg('exp', 'u', '6. 200 Farm Profile', { kind: 'return' });

        sb.msg('u', 'port', '7. GET /api/portfolio (Investor Bearer JWT)');
        sb.msg('port', 'db', '8. Aggregate CapitalShares, Contributed vs Disbursed vs Held Escrow, Active Alerts');
        sb.msg('port', 'u', '9. 200 Portfolio Summary + Per-Batch Drilldown', { kind: 'return' });
        sb.msg('u', 'port', '10. GET /api/notifications → PATCH /api/notifications/{id}/read');
        sb.msg('port', 'db', '11. Return role-scoped notifications & mark read');
        sb.msg('port', 'u', '12. 200 OK', { kind: 'return', bold: true });
        sb.activation('exp', y0, y0 + 190);
        sb.activation('port', y0 + 228, sb.curY - 24);
      },
    })
  );

  // =========================================================================
  // WF-03: FUNDRAISING, SEQUENTIAL CONTRACTS & FUNDING CLOSE (Fig 4.35 - 4.37)
  // =========================================================================

  // === FIG 4.35: COMMIT CAPITAL, VIETQR & HMAC WEBHOOK RECONCILIATION ===
  file.addPage(
    makeSeq({
      id: 'fig-4-35-seq-funding-pay',
      tabName: 'Figure 4.35 - Sequence Funding Payment',
      figNo: 'Figure 4.35',
      title: 'Sequence Diagram — Capital Reservation, VietQR & HMAC Webhook Reconciliation',
      subtitle: 'WF-03 · FundingService (UPDLOCK) · PaymentRequestService · PaymentWebhookService · PaymentApplication (V019)',
      lifelines: [
        { key: 'inv', stereo: 'actor', name: 'Investor (Web)' },
        { key: 'fund', stereo: 'service', name: 'FundingService', highlight: true },
        { key: 'pay', stereo: 'service', name: 'Payment / WebhookSvc', highlight: true },
        { key: 'db', stereo: 'persistence', name: 'SQL Server' },
        { key: 'psp', stereo: 'external', name: 'Payment Provider', status: 'sandbox' },
      ],
      build: (sb) => {
        const y0 = sb.msg('inv', 'fund', '1. POST /api/risk-acknowledgements + /batches/{code}/contributions');
        sb.msg('fund', 'db', '2. SELECT batch WITH (UPDLOCK, HOLDLOCK) · Check eKYC/LegalDossier');
        sb.msg('fund', 'db', '3. INSERT contribution (Reserved, HoldExpiresAt = min(+15m, deadline))');
        sb.msg('fund', 'pay', '4. CreatePaymentRequest(Contribution, amount, BatchAccount)');
        sb.msg('pay', 'psp', '5. CreateVietQrAsync(accountNo, refCode ≤13 chars)');
        sb.msg('psp', 'pay', '6. VietQR payload', { kind: 'return' });
        sb.msg('pay', 'db', '7. INSERT payment_request (Pending)');
        sb.msg('fund', 'inv', '8. 201 Created { contribution, vietQr } (parallel Contract step enabled)', { kind: 'return' });

        sb.msg('inv', 'psp', '9. Transfer bank funds with reference memo', { kind: 'async', dashed: true });
        sb.msg('psp', 'pay', '10. POST /api/webhooks/payment-provider (raw body + X-Signature)');
        sb.msg('pay', 'pay', '11. Verify HMAC-SHA256 + idempotency check (provider_txn_id)');
        sb.msg('pay', 'db', '12. INSERT provider_transaction + payment_application (cap trigger)');
        sb.msg('pay', 'db', '13. UPDATE payment_request = Paid · contribution = Confirmed');
        sb.msg('pay', 'psp', '14. 200 Matched', { kind: 'return', bold: true });
        sb.activation('fund', y0, y0 + 270);
        sb.activation('pay', y0 + 114, sb.curY - 24);
      },
    })
  );

  // === FIG 4.36: SEQUENTIAL ELECTRONIC CONTRACT SIGNING (CT-2026-02) ===
  file.addPage(
    makeSeq({
      id: 'fig-4-36-seq-contract',
      tabName: 'Figure 4.36 - Sequence Contract Signing',
      figNo: 'Figure 4.36',
      title: 'Sequence Diagram — Sequential Electronic Contract Signing (CT-2026-02)',
      subtitle: 'WF-03 · ContractService · ContractPdfRenderer · FakeSigningService (Order 1: Operator → Order 2: Investor)',
      lifelines: [
        { key: 'op', stereo: 'actor', name: 'Operator (Owner)' },
        { key: 'inv', stereo: 'actor', name: 'Investor' },
        { key: 'svc', stereo: 'service', name: 'ContractService', highlight: true },
        { key: 'sign', stereo: 'external', name: 'Viettel Sign Svc', status: 'sandbox' },
        { key: 'db', stereo: 'persistence', name: 'SQL + FileStorage' },
      ],
      build: (sb) => {
        const y0 = sb.msg('inv', 'svc', '1. POST /api/contributions/{id}/contract');
        sb.msg('svc', 'db', '2. Load CT-2026-02 template · verify SHA-256 · render PDF');
        sb.msg('svc', 'db', '3. Save Draft PDF · INSERT investment_contract (Draft, DraftHash)');
        sb.msg('svc', 'inv', '4. 201 Draft Contract Ready', { kind: 'return' });

        const fTop = sb.curY - 6;
        sb.curY += 38;
        sb.msg('inv', 'svc', '5a. POST /api/contracts/{id}/sign (before Operator signs)');
        sb.msg('svc', 'inv', '5b. 422 contract.wrong_signing_order (blocked)', { kind: 'return' });
        const fBot = sb.curY + 4;
        sb.fragment('opt', 'Out-of-order guard (TL-19)', 1, 2, fTop, fBot);

        sb.curY = fBot + 24;
        sb.msg('op', 'svc', '6. POST /api/contracts/{id}/sign (Order 1: Owner)');
        sb.msg('svc', 'sign', '7. SignAsync(DraftPDF, Operator) → SignedPDF_1 (Hash H1)');
        sb.msg('svc', 'db', '8. INSERT contract_signature(1) · status = OperatorSigned');
        sb.msg('inv', 'svc', '9. POST /api/contracts/{id}/sign (Order 2: Investor)');
        sb.msg('svc', 'sign', '10. SignAsync(SignedPDF_1, Investor) → FinalPDF (Hash H2)');
        sb.msg('svc', 'db', '11. INSERT contract_signature(2) · status = FullySigned (FinalHash)', { bold: true });
        sb.msg('svc', 'inv', '12. 200 FullySigned + downloadable PDF archive', { kind: 'return', bold: true });
        sb.activation('svc', y0, sb.curY - 24);
      },
    })
  );

  // === FIG 4.37: FUNDING CLOSE JOB (DUAL GATE + ODD-CAPITAL REFUND) ===
  file.addPage(
    makeSeq({
      id: 'fig-4-37-seq-funding-close',
      tabName: 'Figure 4.37 - Sequence Funding Close',
      figNo: 'Figure 4.37',
      title: 'Sequence Diagram — FundingCloseJob (Dual Open Gate & Odd-Capital Refund)',
      subtitle: 'WF-03 · FundingCloseJob (1-min) · FundingCloseService · LargestRemainderAllocator · PreorderLedger · ContractVoiding',
      lifelines: [
        { key: 'job', stereo: 'background job', name: 'FundingCloseJob' },
        { key: 'svc', stereo: 'service', name: 'FundingCloseService', highlight: true },
        { key: 'pre', stereo: 'service', name: 'PreorderLedger' },
        { key: 'db', stereo: 'persistence', name: 'SQL Server' },
        { key: 'pay', stereo: 'service', name: 'Refund / TrancheSvc' },
      ],
      build: (sb) => {
        const y0 = sb.msg('job', 'svc', '1. RunAsync() [every 1 min]');
        sb.msg('svc', 'db', '2. Expire overdue Reserved contributions & Pending VietQR');
        sb.msg('svc', 'db', '3. Find Mode P batches where FundingDeadline ≤ NOW');
        sb.msg('svc', 'svc', '4. Check Dual Gate: ConfirmedCap ≥ MinViable AND PreOrderCrabs/Funded ≥ Min%');

        const fTop = sb.curY - 6;
        sb.curY += 38;
        sb.msg('svc', 'svc', '5a. FundedQty = min(SeedQty, floor(Confirmed / CostPerCrab)) · calc oddCapital');
        sb.msg('svc', 'db', '6a. Snapshot immutable CapitalShare · UPDATE batch = Sourcing');
        sb.msg('svc', 'pay', '7a. Create DisbursementTranches (%) + Refund oddCapital (LargestRemainder)');
        sb.msg('svc', 'pre', '8a. OnBatchOpenedAsync() → Deposited → Confirmed; CancelReq → Forfeited');
        const divY = sb.curY + 4;
        sb.curY += 42;
        sb.msg('svc', 'db', '5b. UPDATE batch = Cancelled · VoidUnsigned contracts');
        sb.msg('svc', 'pay', '6b. Create 100% Refund PaymentInstructions for all Confirmed contributions');
        sb.msg('svc', 'pre', '7b. OnBatchCancelledAsync() → Refund 100% all preorder deposits');
        const fBot = sb.curY + 4;
        sb.fragment('alt', 'Both Funding & Pre-Order Thresholds Met (BR-077, BR-080)', 1, 4, fTop, fBot, [{ y: divY, guard: 'Threshold Failed — Cancel Batch' }]);

        sb.curY = fBot + 22;
        sb.msg('svc', 'job', '9. Audit logged · Cycle complete', { kind: 'return', bold: true });
        sb.activation('svc', y0, sb.curY - 24);
      },
    })
  );

  // =========================================================================
  // WF-04: B2B SKU PRE-ORDERS, CONCURRENCY LOCK & EXPIRY (Fig 4.38 - 4.39)
  // =========================================================================

  // === FIG 4.38: B2B SKU PRE-ORDER & SERIALIZABLE UPDLOCK ===
  file.addPage(
    makeSeq({
      id: 'fig-4-38-seq-preorder',
      tabName: 'Figure 4.38 - Sequence B2B PreOrder',
      figNo: 'Figure 4.38',
      title: 'Sequence Diagram — B2B SKU Pre-Order, Concurrency Lock & Deposit',
      subtitle: 'WF-04 · PreordersController · PreorderService (Serializable UPDLOCK · 50 concurrent safe) · PreorderDepositHandler (V020)',
      lifelines: [
        { key: 'cust', stereo: 'actor', name: 'Customer (B2B)' },
        { key: 'svc', stereo: 'service', name: 'PreorderService', highlight: true },
        { key: 'db', stereo: 'persistence', name: 'SQL Server' },
        { key: 'pay', stereo: 'service', name: 'PaymentRequestSvc' },
        { key: 'wh', stereo: 'service', name: 'PreorderDepositHandler' },
      ],
      build: (sb) => {
        const y0 = sb.msg('cust', 'svc', '1. POST /api/preorders { batchCode, lines(ByCount|ByKg), tranches, siteId }');
        sb.msg('svc', 'db', '2. BEGIN Serializable TX · SELECT batch WITH (UPDLOCK, HOLDLOCK)');
        sb.msg('svc', 'svc', '3. Check !IsExecutorOrRelated (BR-094), Haversine ≤ DeliveryRadiusKm');
        sb.msg('svc', 'db', '4. Verify Σ(Reserved+Confirmed+Req) ≤ OfferedQty & Sellable; ΣTranches == Line');
        sb.msg('svc', 'db', '5. INSERT sales_order (PendingDeposit), sales_order_line, delivery_tranche(s)');
        sb.msg('svc', 'pay', '6. CreateVietQr(OrderDeposit, depositRate% × estimatedValue, TTL 15m)');
        sb.msg('svc', 'cust', '7. 201 Created { orderNo, depositVietQr, holdExpiresAt }', { kind: 'return' });

        sb.msg('cust', 'wh', '8. Deposit paid via VietQR webhook → PreorderDepositHandler');
        sb.msg('wh', 'db', '9. UPDATE sales_order = DepositPaid (P Funding) OR ReadyToDeliver (open)', { bold: true });
        sb.msg('wh', 'cust', '10. Deposit Confirmed & SKU Quota Locked', { kind: 'return', bold: true });
        sb.activation('svc', y0, y0 + 236);
      },
    })
  );

  // === FIG 4.39: PRE-ORDER HOLD EXPIRY, CANCELLATION & FORFEITURE ===
  file.addPage(
    makeSeq({
      id: 'fig-4-39-seq-preorder-cancel',
      tabName: 'Figure 4.39 - Sequence PreOrder Cancel',
      figNo: 'Figure 4.39',
      title: 'Sequence Diagram — Pre-Order Hold Expiry, Buyer Cancellation & Forfeiture',
      subtitle: 'WF-04 · PreorderHoldExpiryJob · PreorderService · PreorderLedger · SalesLedger · RefundService (V020, V024)',
      lifelines: [
        { key: 'cust', stereo: 'actor', name: 'Customer (B2B)' },
        { key: 'job', stereo: 'background job', name: 'PreorderExpiryJob' },
        { key: 'svc', stereo: 'service', name: 'Preorder / LedgerSvc', highlight: true },
        { key: 'db', stereo: 'persistence', name: 'SQL Server' },
        { key: 'ref', stereo: 'service', name: 'RefundService' },
      ],
      build: (sb) => {
        const y0 = sb.msg('job', 'svc', '1. RunAsync() [every 1 min] — scan PendingDeposit where HoldExpiresAt < NOW');
        sb.msg('svc', 'db', '2. UPDATE order = Cancelled · payment = Expired (quota freed)');

        sb.msg('cust', 'svc', '3. POST /api/preorders/{orderNo}/cancel');
        sb.msg('svc', 'db', '4. Load sales_order, batch.status & depositPaidAmount');

        const fTop = sb.curY - 6;
        sb.curY += 38;
        sb.msg('svc', 'db', '5a. UPDATE sales_order = Cancelled (no payment collected)');
        const d1 = sb.curY + 4;
        sb.curY += 42;
        sb.msg('svc', 'db', '5b. UPDATE sales_order = Cancelled (Mode P still Funding → eligible refund)');
        sb.msg('svc', 'ref', '6b. Create 100% Deposit Refund PaymentInstruction');
        const d2 = sb.curY + 4;
        sb.curY += 42;
        sb.msg('svc', 'db', '5c. UPDATE sales_order = Forfeited · release InventoryAllocations');
        sb.msg('svc', 'db', '6c. INSERT revenue_line (SourceType = ForfeitedDeposit, NetAmount = deposit)', { bold: true });
        const fBot = sb.curY + 4;
        sb.fragment('alt', 'Status == PendingDeposit', 0, 4, fTop, fBot, [
          { y: d1, guard: 'DepositPaid & Batch still Funding (before close)' },
          { y: d2, guard: 'Batch Already Opened (Deposit Forfeited per BR-102)' },
        ]);

        sb.curY = fBot + 22;
        sb.msg('svc', 'cust', '7. 200 Cancellation / Forfeiture Processed', { kind: 'return', bold: true });
        sb.activation('svc', y0, sb.curY - 24);
      },
    })
  );

  // =========================================================================
  // WF-05: SOURCING, HOLDING, TIMELINE, EVIDENCE & IOT (Fig 4.40 - 4.45)
  // =========================================================================

  // === FIG 4.40: SOURCING, GOODS RECEIPT & RANDOM QC INCOMING ===
  file.addPage(
    makeSeq({
      id: 'fig-4-40-seq-sourcing',
      tabName: 'Figure 4.40 - Sequence Sourcing QC Intake',
      figNo: 'Figure 4.40',
      title: 'Sequence Diagram — Procurement Order, Goods Receipt & Random QC Intake',
      subtitle: 'WF-05 · SourcingController · SourcingService · QcAssignmentService (conflict-checked pool) · CrabUnit (V021)',
      lifelines: [
        { key: 'op', stereo: 'actor', name: 'Operator' },
        { key: 'svc', stereo: 'service', name: 'SourcingService', highlight: true },
        { key: 'qca', stereo: 'service', name: 'QcAssignmentSvc' },
        { key: 'qc', stereo: 'actor', name: 'QC Inspector' },
        { key: 'db', stereo: 'persistence', name: 'SQL Server' },
      ],
      build: (sb) => {
        const y0 = sb.msg('op', 'svc', '1. POST /api/batches/{code}/procurement-orders (Verified Supplier)');
        sb.msg('svc', 'db', '2. Verify totalQty ≤ FundedQty + MaxRestock · INSERT procurement_order');
        sb.msg('op', 'svc', '3. POST /api/procurement-orders/{poNo}/receipts (SupplyLot origin)');
        sb.msg('svc', 'qca', '4. AssignRandomQc(batchId, IncomingInspection)');
        sb.msg('qca', 'db', '5. Filter pool (excl. OperatorMember, Investor, Supplier, RelatedParty)');
        sb.msg('svc', 'db', '6. INSERT supply_lot, goods_receipt (Inspecting), qc_assignment');

        const fTop = sb.curY - 6;
        sb.curY += 38;
        sb.msg('qc', 'svc', '7. POST /api/goods-receipts/{no}/inspections (species, live, 2-claws, weight)');
        sb.msg('svc', 'db', '8. INSERT qc_inspection (append-only) · if Accepted → INSERT crab_unit (CU...) + inventory_event');
        const fBot = sb.curY + 4;
        sb.fragment('loop', 'For each crab in SupplyLot', 1, 4, fTop, fBot);

        sb.curY = fBot + 24;
        sb.msg('qc', 'svc', '9. POST /api/goods-receipts/{no}/complete');
        sb.msg('svc', 'db', '10. UPDATE goods_receipt = Completed · PO = PartiallyReceived | Received · QC Completed');
        sb.msg('svc', 'qc', '11. 200 Receipt Completed', { kind: 'return', bold: true });
        sb.activation('svc', y0, sb.curY - 24);
      },
    })
  );

  // === FIG 4.41: HOLDING BOXES, CARE LOG, MORTALITY & RESTOCK ===
  file.addPage(
    makeSeq({
      id: 'fig-4-41-seq-holding',
      tabName: 'Figure 4.41 - Sequence Holding Mortality',
      figNo: 'Figure 4.41',
      title: 'Sequence Diagram — Box Assignment, Care Log, Mortality Alert & Restock',
      subtitle: 'WF-05 · HoldingService · ProductionLogsController · AlertService (BR-121, BR-122 mass mortality & restock cutoff)',
      lifelines: [
        { key: 'op', stereo: 'actor', name: 'Operator (Mobile)' },
        { key: 'ev', stereo: 'service', name: 'Evidence / CloudSvc' },
        { key: 'hold', stereo: 'service', name: 'HoldingService', highlight: true },
        { key: 'db', stereo: 'persistence', name: 'SQL Server' },
        { key: 'alt', stereo: 'service', name: 'AlertService' },
      ],
      build: (sb) => {
        const y0 = sb.msg('op', 'ev', '1. POST /api/evidence (live camera photo at box + GPS + SHA-256)');
        sb.msg('ev', 'op', '2. 201 { evidenceId }', { kind: 'return' });
        sb.msg('op', 'hold', '3. POST /api/batches/{code}/box-assignments { crabCode, slotCode, evidenceId }');
        sb.msg('hold', 'db', '4. INSERT box_assign · crab = InHolding (1st → InProduction)');
        sb.msg('op', 'hold', '5. POST /api/batches/{code}/production-logs (temp, salinity, pH, feed, health)');
        sb.msg('hold', 'db', '6. Plausibility check vs threshold_version · INSERT production_log');

        const fTop = sb.curY - 6;
        sb.curY += 38;
        sb.msg('op', 'hold', '7. POST /api/crab-units/{code}/events { type: Died, evidenceId }');
        sb.msg('hold', 'db', '8. Close box_assignment · crab_unit = Dead · INSERT inventory_event');
        sb.msg('hold', 'alt', '9. CheckMassMortalityAsync() → if ≥ MassMortalityPct → Critical Alert');
        sb.msg('op', 'hold', '10. Restock: box-assignments { replacesCrabCode, slotCode, evidenceId } (≤ RestockCutoffDays)');
        const fBot = sb.curY + 4;
        sb.fragment('opt', 'Mortality & Eligible Replacement Restock (BR-121, BR-122)', 0, 4, fTop, fBot);

        sb.curY = fBot + 22;
        sb.msg('hold', 'op', '11. 200 Holding & Inventory Updated', { kind: 'return', bold: true });
        sb.activation('hold', y0 + 76, sb.curY - 24);
      },
    })
  );

  // === FIG 4.42: PRODUCTION TIMELINE & ROLE-SCOPED VISIBILITY ===
  file.addPage(
    makeSeq({
      id: 'fig-4-42-seq-timeline',
      tabName: 'Figure 4.42 - Sequence Production Timeline',
      figNo: 'Figure 4.42',
      title: 'Sequence Diagram — Production Timeline & Role-Scoped Crab/Box Visibility',
      subtitle: 'WF-05 · TimelineController · TimelineService · BatchProgressService · CloudinaryFileStorage',
      lifelines: [
        { key: 'u', stereo: 'actor', name: 'Investor / Customer / Op' },
        { key: 'ctrl', stereo: 'controller', name: 'TimelineController' },
        { key: 'svc', stereo: 'service', name: 'Timeline / ProgressSvc', highlight: true },
        { key: 'db', stereo: 'persistence', name: 'SQL Server' },
        { key: 'cld', stereo: 'external', name: 'Cloudinary API' },
      ],
      build: (sb) => {
        const y0 = sb.msg('u', 'ctrl', '1. GET /api/batches/{code}/timeline + /progress (Bearer JWT)');
        sb.msg('ctrl', 'svc', '2. GetTimelineAsync(batchCode, currentUser)');
        sb.msg('svc', 'db', '3. Resolve caller batch role (Investor | Customer | Operator | Admin | Public)');

        const fTop = sb.curY - 6;
        sb.curY += 38;
        sb.msg('svc', 'db', '4a. Full: CrabUnits, Slots, CareLogs, Water, Evidence, Visits');
        const d1 = sb.curY + 4;
        sb.curY += 42;
        sb.msg('svc', 'db', '4b. Customer: only allocated CrabUnits until Delivered');
        const d2 = sb.curY + 4;
        sb.curY += 42;
        sb.msg('svc', 'db', '4c. Public: batch survival %, milestones & agg. water');
        const fBot = sb.curY + 4;
        sb.fragment('alt', 'Batch Investor / Operator / Admin', 2, 3, fTop, fBot, [
          { y: d1, guard: 'B2B Customer with Active Order' },
          { y: d2, guard: 'Unrelated Authenticated / Public Viewer' },
        ]);

        sb.curY = fBot + 22;
        sb.msg('svc', 'cld', '5. Sign short-lived private_download_url (120s TTL) for authorized evidence thumbnails');
        sb.msg('cld', 'svc', '6. Signed URLs', { kind: 'return' });
        sb.msg('svc', 'u', '7. 200 Chronological Timeline + Survival & Box Telemetry', { kind: 'return', bold: true });
        sb.activation('svc', y0 + 38, sb.curY - 24);
      },
    })
  );

  // === FIG 4.43: LIVE EVIDENCE CAPTURE, HASHING & RANDOM CAPTURE REQUEST ===
  file.addPage(
    makeSeq({
      id: 'fig-4-43-seq-evidence-capture',
      tabName: 'Figure 4.43 - Sequence Evidence Capture',
      figNo: 'Figure 4.43',
      title: 'Sequence Diagram — Live Evidence Capture, Risk Scoring & Capture Requests',
      subtitle: 'WF-05 · EvidenceController · EvidenceService · EvidenceImageProcessor · CaptureRequestService · CloudinaryFileStorage',
      lifelines: [
        { key: 'op', stereo: 'actor', name: 'Operator (Mobile)' },
        { key: 'svc', stereo: 'service', name: 'EvidenceService', highlight: true },
        { key: 'img', stereo: 'component', name: 'ImageProc / Detector' },
        { key: 'cld', stereo: 'external', name: 'Cloudinary API' },
        { key: 'db', stereo: 'persistence', name: 'SQL Server' },
      ],
      build: (sb) => {
        const y0 = sb.msg('op', 'svc', '1. POST /api/evidence (live camera only; GPS + slotCode)');
        sb.msg('svc', 'img', '2. Compute SHA-256 digest & perceptual hash (pHash) + strip/validate EXIF');
        sb.msg('svc', 'db', '3. Check duplicate SHA-256 / near-duplicate pHash across prior evidence');
        sb.msg('svc', 'img', '4. Run ICrabDetector (Noop / YOLO weak signal) & compute RiskScore (0..100)');
        sb.msg('svc', 'cld', '5. Upload authenticated photo (crabshare/evidence/...)');
        sb.msg('cld', 'svc', '6. Authenticated URI', { kind: 'return' });
        sb.msg('svc', 'db', '7. INSERT evidence (Accepted | Watch | Flagged) + evidence_detection');

        const fTop = sb.curY - 6;
        sb.curY += 38;
        sb.msg('svc', 'db', '8. Link to open CaptureRequest (from Alert) → UPDATE capture_request = Fulfilled');
        const fBot = sb.curY + 4;
        sb.fragment('opt', 'Submitted Against Open Alert CaptureRequest', 1, 4, fTop, fBot);

        sb.curY = fBot + 22;
        sb.msg('svc', 'op', '9. 201 Created { evidenceId, reviewStatus, riskScore }', { kind: 'return', bold: true });
        sb.activation('svc', y0, sb.curY - 24);
      },
    })
  );

  // === FIG 4.44: ISOLATED EVIDENCE REVIEW & OPERATOR EXPLANATION ===
  file.addPage(
    makeSeq({
      id: 'fig-4-44-seq-evidence-review',
      tabName: 'Figure 4.44 - Sequence Evidence Review',
      figNo: 'Figure 4.44',
      title: 'Sequence Diagram — Isolated Evidence Review & Operator Explanation',
      subtitle: 'WF-05 · EvidenceExplanationsController · EvidenceReviewController · EvidenceReviewService (Conflict-Free Role)',
      lifelines: [
        { key: 'op', stereo: 'actor', name: 'Operator' },
        { key: 'rev', stereo: 'actor', name: 'EvidenceReviewer' },
        { key: 'svc', stereo: 'service', name: 'EvidenceReviewSvc', highlight: true },
        { key: 'cld', stereo: 'external', name: 'Cloudinary API' },
        { key: 'db', stereo: 'persistence', name: 'SQL Server + Audit' },
      ],
      build: (sb) => {
        const y0 = sb.msg('op', 'svc', '1. POST /api/evidence/{id}/explanation { text, supportingPhoto }');
        sb.msg('svc', 'db', '2. Verify Flagged/Watch status · store explanation · notify Reviewer queue');
        sb.msg('rev', 'svc', '3. GET /api/review/evidence (Bearer JWT · Role=EvidenceReviewer)');
        sb.msg('svc', 'db', '4. Filter out any batch where reviewer has Contribution or RelatedParty stake');
        sb.msg('svc', 'cld', '5. Request signed private_download_url (120s TTL)');
        sb.msg('svc', 'rev', '6. 200 Flagged Queue + Signed Evidence Image', { kind: 'return' });

        sb.msg('rev', 'svc', '7. POST /api/review/evidence/{id}/verdict { Pass | Fail | NeedMore, note }');
        const fTop = sb.curY - 6;
        sb.curY += 38;
        sb.msg('svc', 'rev', '8a. 403 evidence.reviewer_conflict_of_interest (invested in batch)', { kind: 'return' });
        const divY = sb.curY + 4;
        sb.curY += 42;
        sb.msg('svc', 'db', '8b. INSERT evidence_review · UPDATE evidence = Accepted | Rejected | Flagged');
        sb.msg('svc', 'db', '9b. If Fail → raise Alert & block MidCycle disbursement gate · Append AuditLog');
        sb.msg('svc', 'rev', '10b. 200 Verdict Recorded', { kind: 'return', bold: true });
        const fBot = sb.curY + 4;
        sb.fragment('alt', 'Reviewer Has Financial Stake in Batch', 1, 4, fTop, fBot, [{ y: divY, guard: 'Conflict-Free Reviewer' }]);
        sb.activation('svc', y0, sb.curY - 12);
      },
    })
  );

  // === FIG 4.45: IOT TELEMETRY INGEST, OFFLINE JOB & ALERT ESCALATION ===
  file.addPage(
    makeSeq({
      id: 'fig-4-45-seq-iot-alerts',
      tabName: 'Figure 4.45 - Sequence IoT & Alert Escalation',
      figNo: 'Figure 4.45',
      title: 'Sequence Diagram — IoT Telemetry Ingestion, DeviceOffline & Alert Escalation',
      subtitle: 'WF-05 · DevicesController · DeviceIngestService · DeviceOfflineJob · AlertJob · AlertsController (V022)',
      lifelines: [
        { key: 'iot', stereo: 'external', name: 'ESP32 / Rack Cam' },
        { key: 'api', stereo: 'service', name: 'DeviceIngestService', highlight: true },
        { key: 'db', stereo: 'persistence', name: 'SQL Server' },
        { key: 'job', stereo: 'background job', name: 'Offline / AlertJob' },
        { key: 'op', stereo: 'actor', name: 'Operator / Admin' },
      ],
      build: (sb) => {
        const y0 = sb.msg('iot', 'api', '1. POST /api/devices/ingest/water-readings (X-Device-Key + messageId)');
        sb.msg('api', 'db', '2. Constant-time SHA-256 verify key_hash + idempotent messageId check');
        sb.msg('api', 'db', '3. INSERT message + water_reading (uncalibrated >30d) · last_seen');
        sb.msg('api', 'api', '4. Compare temp/pH/EC against active production_threshold_version');
        sb.msg('api', 'iot', '5. 200 Accepted', { kind: 'return' });

        sb.msg('job', 'db', '6. DeviceOfflineJob (1m): detect devices silent > DeviceOfflineMinutes');
        sb.msg('job', 'db', '7. UPDATE device = Offline · INSERT alert (DeviceOffline; ≥3 → Critical)');
        sb.msg('job', 'db', '8. AlertJob (15m): DataSilence (>18h VN) · escalate Open past AckDeadline');
        sb.msg('op', 'api', '9. POST /api/alerts/{id}/acknowledge (Op) or /api/admin/alerts/{id}/resolve');
        sb.msg('api', 'db', '10. UPDATE alert = Acknowledged | Resolved · Append AuditLog');
        sb.msg('api', 'op', '11. 200 Alert Updated', { kind: 'return', bold: true });
        sb.activation('api', y0, y0 + 160);
      },
    })
  );

  // =========================================================================
  // WF-06: GRADEAI, GRADING, DELIVERY, CLAIMS & TRACEABILITY (Fig 4.46 - 4.52)
  // =========================================================================

  // === FIG 4.46: ADMIN GRADING STANDARD & VERSIONED GRADERULESET ===
  file.addPage(
    makeSeq({
      id: 'fig-4-46-seq-grading-std',
      tabName: 'Figure 4.46 - Sequence Grading Standards',
      figNo: 'Figure 4.46',
      title: 'Sequence Diagram — Admin Grading Standard & Versioned GradeRuleSet Activation',
      subtitle: 'WF-06 · GradingController · GradingStandardService · T/SCFA 0014-2024 (V023 · Locked Rule Trigger)',
      lifelines: [
        { key: 'adm', stereo: 'actor', name: 'Platform Admin' },
        { key: 'ctrl', stereo: 'controller', name: 'GradingController' },
        { key: 'svc', stereo: 'service', name: 'GradingStandardSvc', highlight: true },
        { key: 'db', stereo: 'persistence', name: 'SQL Server + Triggers' },
        { key: 'aud', stereo: 'cross-cutting', name: 'IAuditLog' },
      ],
      build: (sb) => {
        const y0 = sb.msg('adm', 'ctrl', '1. POST /api/admin/grading-standards/{code}/rule-sets (Draft version)');
        sb.msg('ctrl', 'svc', '2. CreateRuleSetDraftAsync(species, versionNo)');
        sb.msg('svc', 'db', '3. INSERT grade_rule_set (Draft)');
        sb.msg('adm', 'ctrl', '4. POST /api/admin/grade-rule-sets/{id}/rules (CIndex, EdgeBand)');
        sb.msg('ctrl', 'svc', '5. AddRulesAsync(ruleSetId, rules)');
        sb.msg('svc', 'db', '6. Verify Draft · INSERT grade_rule (Size, Factor, Sensory, Excl)');
        sb.msg('adm', 'ctrl', '7. POST /api/admin/grade-rule-sets/{id}/activate');
        sb.msg('ctrl', 'svc', '8. ActivateRuleSetAsync(ruleSetId)');
        sb.msg('svc', 'db', '9. Retire prior Active version for species · UPDATE grade_rule_set = Active');
        sb.msg('svc', 'db', '10. SQL trigger locks grade_rule rows permanently against UPDATE/DELETE', { bold: true });
        sb.msg('svc', 'aud', '11. WriteAsync("grade_rule_set", id, "activate")');
        sb.msg('svc', 'adm', '12. 200 Active RuleSet Ready (locked into new approved Batches)', { kind: 'return', bold: true });
        sb.activation('svc', y0 + 38, sb.curY - 24);
      },
    })
  );

  // === FIG 4.47: GRADEAI STATION WEB CONTROL, PI MEASUREMENT & CARAPACE AI ===
  file.addPage(
    makeSeq({
      id: 'fig-4-47-seq-gradeai',
      tabName: 'Figure 4.47 - Sequence GradeAI Station',
      figNo: 'Figure 4.47',
      title: 'Sequence Diagram — GradeAI Station Web Control, Pi Measurement & Carapace AI',
      subtitle: 'WF-06 · StationControl / StationWifi / StationRuntime · MeasurementSessionService · HttpCarapaceAi (V028–V031)',
      lifelines: [
        { key: 'op', stereo: 'actor', name: 'Operator (Web)' },
        { key: 'api', stereo: 'service', name: 'Station / GradingAPI', highlight: true },
        { key: 'pi', stereo: 'external', name: 'GradeAI Pi Station' },
        { key: 'ai', stereo: 'external', name: 'Carapace AI (HTTP)' },
        { key: 'db', stereo: 'persistence', name: 'SQL + Cloudinary' },
      ],
      build: (sb) => {
        const y0 = sb.msg('op', 'api', '1. POST /api/measurement-sessions + /devices/{code}/.../start (or /wifi)');
        sb.msg('api', 'db', '2. INSERT measurement_session (Open) + device_command (StartMeasure 12s / ConfigWifi enc)');
        sb.msg('pi', 'api', '3. POST /api/devices/{code}/station-state (X-Device-Key, LAN IP, door, scale)');
        sb.msg('api', 'pi', '4. 200 + pending command (StartMeasure / Wi-Fi, then wipe)', { kind: 'return' });
        sb.msg('pi', 'pi', '5. Verify doorClosed · 10-sample scale (Δ ≤ 0.2g) · shoot White & Red LEDs');
        sb.msg('pi', 'api', '6. POST /api/devices/ingest/measurements (weight + White.jpg + Red.jpg)');
        sb.msg('api', 'db', '7. Validate 30d calibration & range ≤0.2g · upload photos to Cloudinary · Received');
        sb.msg('api', 'ai', '8. POST multipart (White + Red) → HttpCarapaceAi (20s timeout)');

        const fTop = sb.curY - 6;
        sb.curY += 38;
        sb.msg('ai', 'api', '9a. { CL, CW, Area, EdgeBandMm, conf ≥ threshold } → GradeEngine (Draft)', { kind: 'return' });
        const divY = sb.curY + 4;
        sb.curY += 42;
        sb.msg('ai', 'api', '9b. LowConfidence / Poor image / Error → Hold (CaliperRequired fallback)', { kind: 'return' });
        const fBot = sb.curY + 4;
        sb.fragment('alt', 'Carapace AI Succeeded & Confident (BR-226)', 1, 3, fTop, fBot, [{ y: divY, guard: 'LowConfidence / Unusable / Network Fallback' }]);

        sb.curY = fBot + 22;
        sb.msg('api', 'db', '10. INSERT measurement_record (AiInference, Value), grade_decision · Measured');
        sb.msg('api', 'op', '11. Station UI displays result (< 15s) & notifies assigned QC Inspector', { kind: 'return', bold: true });

        const rTop = sb.curY - 6;
        sb.curY += 38;
        sb.msg('op', 'api', '12. POST /api/measurement-sessions/{no}/remeasure (same crabCode)');
        sb.msg('api', 'db', '13. Open new MeasurementSession preserving prior photos & values');
        const rBot = sb.curY + 4;
        sb.fragment('opt', 'Operator Requests Remeasure (PR #132)', 0, 4, rTop, rBot);
        sb.activation('api', y0, rBot - 8);
      },
    })
  );

  // === FIG 4.48: TWO-LAYER QC GRADING DECISION & AUTO-ALLOCATION HOOK ===
  file.addPage(
    makeSeq({
      id: 'fig-4-48-seq-qc-grade',
      tabName: 'Figure 4.48 - Sequence QC Grading',
      figNo: 'Figure 4.48',
      title: 'Sequence Diagram — Two-Layer QC Grading Decision & Auto-Allocation Hook',
      subtitle: 'WF-06 · GradingController · GradingService.Decisions · AllocationService (IGradingHooks · V023)',
      lifelines: [
        { key: 'qc1', stereo: 'actor', name: '1st QC Inspector' },
        { key: 'svc', stereo: 'service', name: 'GradingService', highlight: true },
        { key: 'qc2', stereo: 'actor', name: '2nd QC (≠ 1st QC)' },
        { key: 'alloc', stereo: 'service', name: 'AllocationService' },
        { key: 'db', stereo: 'persistence', name: 'SQL Server' },
      ],
      build: (sb) => {
        const y0 = sb.msg('qc1', 'svc', '1. GET /api/batches/{code}/grade-decisions (photos + C-index)');

        const fTop = sb.curY - 6;
        sb.curY += 38;
        sb.msg('qc1', 'svc', '2a. POST /grade-decisions/{no}/approve (grade ≤ proposed)');
        sb.msg('svc', 'db', '3a. UPDATE grade_decision = Approved · crab_unit = Graded · 1st crab → Harvesting');
        sb.msg('svc', 'alloc', '4a. OnApprovedAsync(crabUnit) → auto-assign to earliest DueDate pre-order tranche', { bold: true });
        const d1 = sb.curY + 4;
        sb.curY += 42;
        sb.msg('qc1', 'svc', '2b. POST /api/grade-decisions/{no}/hold');
        sb.msg('svc', 'db', '3b. UPDATE status = Hold · Assign random 2nd QC (CHECK second_qc_id <> held_by)');
        sb.msg('qc2', 'svc', '4b. POST /confirm-hold → approve or reject (with photo)');
        const d2 = sb.curY + 4;
        sb.curY += 42;
        sb.msg('qc1', 'svc', '2c. POST /reject (+ photo) → crab_unit = Destroyed (forbidden to sell)');
        sb.msg('qc1', 'svc', '2d. POST /revise (+ photo, 0 Claim) → v+1 · OnRevisedAsync');
        const fBot = sb.curY + 4;
        sb.fragment('alt', 'Approve Direct (No Hold)', 0, 4, fTop, fBot, [
          { y: d1, guard: 'Hold → Mandatory 2nd QC Review' },
          { y: d2, guard: 'Reject (Destroyed) or Revise (Versioned)' },
        ]);

        sb.curY = fBot + 22;
        sb.msg('svc', 'qc1', '5. 200 GradeDecision Persisted & Audited', { kind: 'return', bold: true });
        sb.activation('svc', y0, sb.curY - 24);
      },
    })
  );

  // === FIG 4.49: TWO-WEIGH SHIPMENT, ACCEPTANCE, INVOICE & BALANCE ===
  file.addPage(
    makeSeq({
      id: 'fig-4-49-seq-delivery',
      tabName: 'Figure 4.49 - Sequence 2-Weigh Delivery',
      figNo: 'Figure 4.49',
      title: 'Sequence Diagram — Two-Weigh Shipment, Customer Acceptance, Invoice & Balance',
      subtitle: 'WF-06 · DeliveryController · DeliveryService · PreorderBalanceHandler · DeliveryJob (V024)',
      lifelines: [
        { key: 'op', stereo: 'actor', name: 'Operator' },
        { key: 'svc', stereo: 'service', name: 'DeliveryService', highlight: true },
        { key: 'cust', stereo: 'actor', name: 'Customer (B2B)' },
        { key: 'pay', stereo: 'service', name: 'Payment / Webhook' },
        { key: 'db', stereo: 'persistence', name: 'SQL Server' },
      ],
      build: (sb) => {
        const y0 = sb.msg('op', 'svc', '1. POST /api/delivery-tranches/{id}/shipments (1st ship issues QR trace_code)');
        sb.msg('op', 'svc', '2. POST /api/shipments/{no}/dispatch (Weigh-1 kg; count == allocated)');
        sb.msg('svc', 'db', '3. shipment = Dispatched · crabs = InTransit · sales_order = PartiallyDelivered');
        sb.msg('op', 'svc', '4. POST /api/shipments/{no}/receipt (Weigh-2 accepted kg; DOA excluded)');
        sb.msg('cust', 'svc', '5. POST /api/shipments/{no}/acceptance/confirm (or /refuse → Forfeit)');
        sb.msg('svc', 'svc', '6. GoodsValue = Σ(AcceptedKg × Price) · DepositApplied · BalanceDue');
        sb.msg('svc', 'db', '7. INSERT invoice (legal seller per P/T/A) · acceptance = Confirmed · crabs = Delivered');

        const fTop = sb.curY - 6;
        sb.curY += 38;
        sb.msg('svc', 'pay', '8. CreateVietQr(PreOrderBalance, BalanceDue, BalancePaymentHours)');
        sb.msg('cust', 'pay', '9. Pay balance via VietQR → PreorderBalanceHandler → tranche = Completed', { bold: true });
        const fBot = sb.curY + 4;
        sb.fragment('opt', 'BalanceDue > 0 (if 0, tranche completes immediately)', 1, 4, fTop, fBot);

        sb.curY = fBot + 22;
        sb.msg('svc', 'db', '10. All tranches done → sales_order = Delivered (opens 72h return window)');
        sb.msg('svc', 'db', '11. After 72h & 0 open claims (DeliveryJob) → Completed + INSERT revenue_line', { bold: true });
        sb.activation('svc', y0, sb.curY - 24);
      },
    })
  );

  // === FIG 4.50: POST-DELIVERY CLAIM, 48H SLA & ADMIN ESCALATION ===
  file.addPage(
    makeSeq({
      id: 'fig-4-50-seq-claim',
      tabName: 'Figure 4.50 - Sequence Claim Dispute',
      figNo: 'Figure 4.50',
      title: 'Sequence Diagram — Post-Delivery 72h Claim, 48h Operator SLA & Admin Decision',
      subtitle: 'WF-06 · ClaimsController · ClaimService · DeliveryJob.EscalateOverdueAsync · RefundService (V024 · BR-172..176)',
      lifelines: [
        { key: 'cust', stereo: 'actor', name: 'Customer (B2B)' },
        { key: 'svc', stereo: 'service', name: 'ClaimService', highlight: true },
        { key: 'op', stereo: 'actor', name: 'Operator' },
        { key: 'adm', stereo: 'actor', name: 'Platform Admin' },
        { key: 'db', stereo: 'persistence', name: 'SQL + RefundSvc' },
      ],
      build: (sb) => {
        const y0 = sb.msg('cust', 'svc', '1. POST /api/preorders/{orderNo}/claims (≤72h, issueType, live photo)');
        sb.msg('svc', 'db', '2. Verify ≤1 claim/shipment · upload photo · INSERT claim (Open, 48h SLA)');

        const fTop = sb.curY - 6;
        sb.curY += 38;
        sb.msg('op', 'svc', '3a. POST /api/claims/{no}/respond (OperatorAccepted | OperatorRejected)');
        sb.msg('cust', 'svc', '4a. POST /claims/{no}/customer-reply (Resolved | Escalated)');
        const divY = sb.curY + 4;
        sb.curY += 42;
        sb.msg('db', 'svc', '3b. DeliveryJob detects 48h SLA overdue → UPDATE claim = Escalated');
        const fBot = sb.curY + 4;
        sb.fragment('alt', 'Operator Responds Within 48h SLA', 0, 4, fTop, fBot, [{ y: divY, guard: 'Operator Overdue (> 48h)' }]);

        sb.curY = fBot + 22;
        const f2Top = sb.curY - 6;
        sb.curY += 38;
        sb.msg('adm', 'svc', '5. POST /api/admin/claims/{no}/decide (Accepted + refundAmt | Rejected)');
        const f2Bot = sb.curY + 4;
        sb.fragment('opt', 'Claim Escalated to Platform Admin', 1, 3, f2Top, f2Bot);

        sb.curY = f2Bot + 22;
        sb.msg('svc', 'db', '6. If Accepted → create Refund PaymentInstruction (deducted from RevenueLine)', { bold: true });
        sb.msg('svc', 'cust', '7. 200 Claim Resolved', { kind: 'return', bold: true });
        sb.activation('svc', y0, sb.curY - 24);
      },
    })
  );

  // === FIG 4.51: DIRECT INVOICED SALE & FINAL OFFTAKE ORDER ===
  file.addPage(
    makeSeq({
      id: 'fig-4-51-seq-directsale',
      tabName: 'Figure 4.51 - Sequence Direct & Final Sale',
      figNo: 'Figure 4.51',
      title: 'Sequence Diagram — Direct Invoiced Sale & Final Offtake Order',
      subtitle: 'WF-06 · DirectSalesController · DirectSaleService · DirectSalePaymentHandler (LowGrade / Surplus / FinalOrder)',
      lifelines: [
        { key: 'op', stereo: 'actor', name: 'Operator / Admin' },
        { key: 'svc', stereo: 'service', name: 'DirectSaleService', highlight: true },
        { key: 'db', stereo: 'persistence', name: 'SQL Server' },
        { key: 'pay', stereo: 'service', name: 'Payment / Webhook' },
        { key: 'buy', stereo: 'actor', name: 'Buyer / OfftakeBuyer' },
      ],
      build: (sb) => {
        const y0 = sb.msg('op', 'svc', '1. GET /api/batches/{code}/sellable-crabs (LowGrade / Returned / Unallocated)');

        const fTop = sb.curY - 6;
        sb.curY += 38;
        sb.msg('op', 'svc', '2a. POST /api/batches/{code}/invoiced-sales (LowGrade|ForfeitResale|Surplus)');
        sb.msg('svc', 'db', '3a. If Surplus on Mode P (not Liquidating) → verify SurplusSale Vote Passed');
        const divY = sb.curY + 4;
        sb.curY += 42;
        sb.msg('op', 'svc', '2b. POST /batches/{code}/final-order (Offtake, ≥ FloorPrice)');
        sb.msg('svc', 'db', '3b. Verify SaleDays ended & ≤1 active FinalOrder (ux_sales_order_final_order)');
        const fBot = sb.curY + 4;
        sb.fragment('alt', 'Direct Invoiced Sale', 0, 2, fTop, fBot, [{ y: divY, guard: 'Final Offtake Order (Remaining Graded Stock)' }]);

        sb.curY = fBot + 22;
        sb.msg('svc', 'db', '4. INSERT sales_order (PendingPayment) + legal invoice');
        sb.msg('svc', 'pay', '5. CreateVietQr(OrderPayment) → send invoice & QR to Buyer');
        sb.msg('buy', 'pay', '6. Pay VietQR → DirectSalePaymentHandler webhook');
        sb.msg('pay', 'db', '7. UPDATE sales_order = Completed · crabs = Delivered · INSERT revenue_line', { bold: true });
        sb.activation('svc', y0, fBot + 96);
      },
    })
  );

  // === FIG 4.52: PUBLIC QR TRACEABILITY SCAN & ORDER RATING ===
  file.addPage(
    makeSeq({
      id: 'fig-4-52-seq-trace-rating',
      tabName: 'Figure 4.52 - Sequence QR Trace & Rating',
      figNo: 'Figure 4.52',
      title: 'Sequence Diagram — Public QR Traceability Scan & Completed Order Rating',
      subtitle: 'WF-06 · DeliveryControllers · OrderTraceService (Anonymous /trace/:code · BR-168) · OrderRating (1 per order)',
      lifelines: [
        { key: 'pub', stereo: 'actor', name: 'Public / Buyer' },
        { key: 'ctrl', stereo: 'controller', name: 'DeliveryControllers' },
        { key: 'svc', stereo: 'service', name: 'OrderTrace / DeliverySvc', highlight: true },
        { key: 'db', stereo: 'persistence', name: 'SQL Server' },
      ],
      build: (sb) => {
        const y0 = sb.msg('pub', 'ctrl', '1. GET /api/trace/{traceCode} (Public QR scan — NO login required)');
        sb.msg('ctrl', 'svc', '2. GetOrderTraceAsync(traceCode)');
        sb.msg('svc', 'db', '3. Resolve SalesOrder → Batch → FarmSite → SupplyLots (origin, harvest date) & Approved Grades');
        sb.msg('svc', 'svc', '4. Mask internal CrabUnit CU codes & private buyer/investor PII (BR-168)');
        sb.msg('svc', 'pub', '5. 200 Traceability Certificate (Batch, Origin Lots, Approved SKUs & Grading Standard)', { kind: 'return', bold: true });

        sb.msg('pub', 'ctrl', '6. POST /api/preorders/{orderNo}/rating { stars: 1..5, comment } (Buyer JWT)');
        sb.msg('ctrl', 'svc', '7. RateOrderAsync(orderNo, userId, req)');
        sb.msg('svc', 'db', '8. Verify caller == Buyer, order.Status == Completed & no prior OrderRating');
        sb.msg('svc', 'db', '9. INSERT order_rating (UNIQUE order_id) · refresh farm reputation metrics');
        sb.msg('svc', 'pub', '10. 201 Rating Recorded', { kind: 'return', bold: true });
        sb.activation('svc', y0 + 38, sb.curY - 24);
      },
    })
  );

  // =========================================================================
  // WF-07: DISBURSEMENTS, COLLECTIVE VOTES, SETTLEMENT & AUDIT (Fig 4.53 - 4.59)
  // =========================================================================

  // === FIG 4.53: MID-CYCLE QC SITE VISIT & MILESTONE DISBURSEMENT ===
  file.addPage(
    makeSeq({
      id: 'fig-4-53-seq-disbursement',
      tabName: 'Figure 4.53 - Sequence SiteVisit & Disburse',
      figNo: 'Figure 4.53',
      title: 'Sequence Diagram — Mid-Cycle QC Site Visit & Milestone Disbursement',
      subtitle: 'WF-07 · SiteVisitService (GPS ≤2,000m) · DisbursementsController · DisbursementService · PayoutSendService (V019, V025)',
      lifelines: [
        { key: 'qc', stereo: 'actor', name: 'QC Inspector' },
        { key: 'op', stereo: 'actor', name: 'Operator (Owner)' },
        { key: 'svc', stereo: 'service', name: 'Disburse / SiteVisitSvc', highlight: true },
        { key: 'adm', stereo: 'actor', name: 'Platform Admin' },
        { key: 'db', stereo: 'persistence', name: 'SQL + PaymentGateway' },
      ],
      build: (sb) => {
        const y0 = sb.msg('adm', 'svc', '1. POST /api/admin/batches/{code}/site-visits → assign random QC');
        sb.msg('qc', 'svc', '2. POST /api/qc/site-visits/{id}/report (live photo + GPS coordinates)');
        sb.msg('svc', 'db', '3. Verify Haversine(reportGPS, farmSiteGPS) ≤ 2,000 m · INSERT site_visit_report');
        sb.msg('op', 'svc', '4. POST /api/batches/{code}/tranches/{no}/request (Receipt or MidCycle)');
        sb.msg('svc', 'db', '5. Verify Gates: Receipt (intake+box photos) | MidCycle (logs+7d photo+SiteVisit+0 Flags)');
        sb.msg('svc', 'db', '6. UPDATE disbursement_tranche = Requested');

        const fTop = sb.curY - 6;
        sb.curY += 38;
        sb.msg('adm', 'svc', '7a. POST /api/admin/tranches/{id}/release (check total ≤ ConfirmedCapital)');
        sb.msg('svc', 'db', '8a. UPDATE tranche = Released · INSERT & Send PaymentInstruction (Disbursement)', { bold: true });
        const divY = sb.curY + 4;
        sb.curY += 42;
        sb.msg('adm', 'svc', '7b. POST /need-explanation (72h SLA) or /block → NeedsExplanation | Blocked');
        const fBot = sb.curY + 4;
        sb.fragment('alt', 'Admin Approves Release', 2, 4, fTop, fBot, [{ y: divY, guard: 'Query or Block Release' }]);

        sb.curY = fBot + 22;
        sb.msg('svc', 'op', '9. 200 Tranche Updated (Investor view: Contributed / Disbursed / Held)', { kind: 'return', bold: true });
        sb.activation('svc', y0, sb.curY - 24);
      },
    })
  );

  // === FIG 4.54: CAPITAL-WEIGHTED COLLECTIVE DECISION & INVESTOR VOTING ===
  file.addPage(
    makeSeq({
      id: 'fig-4-54-seq-collective-vote',
      tabName: 'Figure 4.54 - Sequence Collective Vote',
      figNo: 'Figure 4.54',
      title: 'Sequence Diagram — Capital-Weighted Collective Decision & Investor Voting',
      subtitle: 'WF-07 · SettlementsController · CollectiveDecisionService (EarlyLiquidation / SurplusSale · Excl. Operator & RelatedParty)',
      lifelines: [
        { key: 'init', stereo: 'actor', name: 'Admin / Operator' },
        { key: 'inv', stereo: 'actor', name: 'Eligible Investors' },
        { key: 'svc', stereo: 'service', name: 'CollectiveDecisionSvc', highlight: true },
        { key: 'db', stereo: 'persistence', name: 'SQL Server' },
        { key: 'aud', stereo: 'cross-cutting', name: 'IAuditLog' },
      ],
      build: (sb) => {
        const y0 = sb.msg('init', 'svc', '1. POST /api/batches/{code}/decisions { kind: EarlyLiquidation|SurplusSale, deadline }');
        sb.msg('svc', 'db', '2. Compute EligibleCapital = Σ CapitalShare excl. Operator & RelatedParty');
        sb.msg('svc', 'db', '3. INSERT collective_decision (Open) · notify eligible investors');
        sb.msg('svc', 'init', '4. 201 Decision Open', { kind: 'return' });

        const fTop = sb.curY - 6;
        sb.curY += 38;
        sb.msg('inv', 'svc', '5. POST /api/decisions/{no}/votes { choice: Yes | No }');
        sb.msg('svc', 'db', '6. Check eligible & 1 vote (UNIQUE) · INSERT vote (weight=Share)');
        const fBot = sb.curY + 4;
        sb.fragment('loop', 'While Decision Status == Open & Before Deadline', 1, 3, fTop, fBot);

        sb.curY = fBot + 24;
        sb.msg('svc', 'svc', '7. Tally weighted YesCapital / EligibleCapital (upon majority reached or job expiry)');

        const f2Top = sb.curY - 6;
        sb.curY += 38;
        sb.msg('svc', 'db', '8a. Passed · EarlyLiq → stop Planned tranches & open exit', { bold: true });
        const divY = sb.curY + 4;
        sb.curY += 42;
        sb.msg('svc', 'db', '8b. status = Rejected (normal batch lifecycle continues)');
        const f2Bot = sb.curY + 4;
        sb.fragment('alt', 'Weighted Yes > 50% EligibleCapital', 2, 3, f2Top, f2Bot, [{ y: divY, guard: 'Quorum / Majority Not Met' }]);

        sb.curY = f2Bot + 22;
        sb.msg('svc', 'aud', '9. WriteAsync("collective_decision", id, "close")');
        sb.activation('svc', y0, sb.curY - 24);
      },
    })
  );

  // === FIG 4.55: SETTLEMENT READINESS GATES & PURE ENGINE CALCULATION ===
  file.addPage(
    makeSeq({
      id: 'fig-4-55-seq-settle-calc',
      tabName: 'Figure 4.55 - Sequence Settlement Calc',
      figNo: 'Figure 4.55',
      title: 'Sequence Diagram — Settlement 6 Readiness Gates & Pure Engine Calculation',
      subtitle: 'WF-07 · AdminSettlementsController · SettlementReadinessService · SettlementService · CrabShare.SettlementEngine (V025)',
      lifelines: [
        { key: 'adm', stereo: 'actor', name: 'Platform Admin' },
        { key: 'rdy', stereo: 'service', name: 'ReadinessService' },
        { key: 'svc', stereo: 'service', name: 'SettlementService', highlight: true },
        { key: 'eng', stereo: 'component', name: 'SettlementEngine' },
        { key: 'db', stereo: 'persistence', name: 'SQL Server' },
      ],
      build: (sb) => {
        const y0 = sb.msg('adm', 'rdy', '1. GET /api/admin/batches/{code}/settlement-readiness');
        sb.msg('rdy', 'db', '2. Verify 6 Gates: All orders Completed, 0 open Claims, 0 open Votes, Unmatched Txns=0, Crabs reconciled, Tranches settled');
        sb.msg('rdy', 'adm', '3. 200 { ready: true, gateChecklist[6] }', { kind: 'return' });

        sb.msg('adm', 'svc', '4. POST /api/admin/batches/{code}/settlements (calculate Draft)');
        sb.msg('svc', 'db', '5. Load immutable RevenueLines, StandardCost/CostActual, CapitalShares, Survival%, Tiers');
        sb.msg('svc', 'eng', '6. Calculate(mode P|T|A, basis) [Zero DB/IO · Fixed Decimal]');
        sb.msg('eng', 'eng', '7. Fee = rate% × ActualRev · Pool = ActualRev − Fee − DeductibleCost');
        sb.msg('eng', 'eng', '8. If Pool > 0: TieredRemuneration(Survival%) · If Pool < 0: LossCap ≤ Capital');
        sb.msg('eng', 'eng', '9. LargestRemainderAllocator.Allocate() → Exact Integer VND (0 residual)');
        sb.msg('eng', 'svc', '10. Deterministic SettlementResult', { kind: 'return', bold: true });
        sb.msg('svc', 'db', '11. INSERT settlement (Draft, revisionNo) + settlement_line(s) · batch = Settlement');
        sb.msg('svc', 'adm', '12. 201 Draft Settlement Calculated', { kind: 'return', bold: true });
        sb.activation('svc', y0 + 114, sb.curY - 24);
      },
    })
  );

  // === FIG 4.56: SETTLEMENT PROPOSAL, INVESTOR STATEMENT & 7-DAY FEEDBACK ===
  file.addPage(
    makeSeq({
      id: 'fig-4-56-seq-settle-feedback',
      tabName: 'Figure 4.56 - Sequence Settlement Feedback',
      figNo: 'Figure 4.56',
      title: 'Sequence Diagram — Publish Proposal, Investor Statement & 7-Day Feedback',
      subtitle: 'WF-07 · SettlementsController · AdminSettlementsController · SettlementReviewService (TL-14 · BR-195)',
      lifelines: [
        { key: 'adm', stereo: 'actor', name: 'Platform Admin' },
        { key: 'inv', stereo: 'actor', name: 'Investor / Operator' },
        { key: 'svc', stereo: 'service', name: 'SettlementReviewSvc', highlight: true },
        { key: 'db', stereo: 'persistence', name: 'SQL Server + Audit' },
      ],
      build: (sb) => {
        const y0 = sb.msg('adm', 'svc', '1. POST /api/admin/settlements/{id}/propose');
        sb.msg('svc', 'db', '2. UPDATE settlement = Proposed (+7d deadline) · notify all');
        sb.msg('inv', 'svc', '3. GET /api/batches/{code}/settlement (VND statement)');
        sb.msg('svc', 'inv', '4. 200 Settlement Statement (Revenue, Cost, Pool, Payout)', { kind: 'return' });

        const fTop = sb.curY - 6;
        sb.curY += 38;
        sb.msg('inv', 'svc', '5. POST /api/settlements/{id}/feedback { question } (≤7d)');
        sb.msg('svc', 'db', '6. INSERT settlement_feedback (Open) · settlement = Disputed');
        sb.msg('adm', 'svc', '7. POST /api/admin/settlement-feedback/{fbId}/answer');
        sb.msg('svc', 'db', '8. UPDATE feedback = Answered · if 0 Open → Proposed / rev+1');
        const fBot = sb.curY + 4;
        sb.fragment('opt', 'Investor Submits Inquiry During 7-Day Review Window', 0, 3, fTop, fBot);

        sb.curY = fBot + 22;
        sb.msg('svc', 'adm', '9. Feedback Window Ready for Final Approval', { kind: 'return', bold: true });
        sb.activation('svc', y0, sb.curY - 24);
      },
    })
  );

  // === FIG 4.57: SETTLEMENT APPROVAL, LEDGER RECONCILIATION & PAYOUT CLOSE ===
  file.addPage(
    makeSeq({
      id: 'fig-4-57-seq-settle-payout',
      tabName: 'Figure 4.57 - Sequence Settlement Payout',
      figNo: 'Figure 4.57',
      title: 'Sequence Diagram — Approve Settlement, Reconcile Escrow, Payout & Close Batch',
      subtitle: 'WF-07 · AdminSettlementsController · SettlementPayoutService · PayoutSendService · SQL Lock Triggers (TL-14)',
      lifelines: [
        { key: 'adm', stereo: 'actor', name: 'Platform Admin' },
        { key: 'svc', stereo: 'service', name: 'SettlementPayoutSvc', highlight: true },
        { key: 'send', stereo: 'service', name: 'PayoutSendService' },
        { key: 'psp', stereo: 'external', name: 'Payment Gateway', status: 'sandbox' },
        { key: 'db', stereo: 'persistence', name: 'SQL Server + Triggers' },
      ],
      build: (sb) => {
        const y0 = sb.msg('adm', 'svc', '1. POST /api/admin/settlements/{id}/approve');
        sb.msg('svc', 'db', '2. Verify 7d window closed, 0 Open feedback & LedgerBalance == Σ(RequiredPayouts) [Diff = 0]');
        sb.msg('svc', 'db', '3. UPDATE settlement = Approved (SQL trigger permanently locks settlement & lines)');
        sb.msg('svc', 'db', '4. INSERT idempotent PaymentInstructions (PlatformFee, OpFinalTranche, OpRemun, InvestorPayouts / Mode A Supplier)');
        sb.msg('svc', 'adm', '5. 200 Approved & Instructions Queued', { kind: 'return' });

        sb.msg('adm', 'send', '6. POST /api/admin/settlements/{id}/send-payouts');
        const fTop = sb.curY - 6;
        sb.curY += 38;
        sb.msg('send', 'psp', '7. SendPayoutAsync(instruction, idempotencyKey)');
        sb.msg('psp', 'send', '8. 200 Transfer Sent (providerRef)', { kind: 'return' });
        sb.msg('send', 'db', '9. UPDATE payment_instruction = Sent · INSERT outbound provider_transaction');
        const fBot = sb.curY + 4;
        sb.fragment('loop', 'For each Pending PaymentInstruction', 2, 4, fTop, fBot);

        sb.curY = fBot + 24;
        sb.msg('send', 'db', '10. All Sent & Escrow = 0 → settlement = PaidOut → Closed · batch_account = Closed · batch = Closed', { bold: true });
        sb.msg('send', 'adm', '11. 200 Batch Settled & Closed', { kind: 'return', bold: true });
        sb.activation('svc', y0, y0 + 160);
        sb.activation('send', y0 + 190, sb.curY - 24);
      },
    })
  );

  // === FIG 4.58: PLATFORM PARAMETERS CONFIG & ROLE DASHBOARDS / CSV EXPORT ===
  file.addPage(
    makeSeq({
      id: 'fig-4-58-seq-params-dashboard',
      tabName: 'Figure 4.58 - Sequence Params & Dashboards',
      figNo: 'Figure 4.58',
      title: 'Sequence Diagram — Platform Parameters Versioning & Role Dashboards / CSV',
      subtitle: 'WF-07 · PartiesController (ParameterAdminService) · DashboardControllers · DashboardService · CsvExport',
      lifelines: [
        { key: 'adm', stereo: 'actor', name: 'Admin / Op / Investor' },
        { key: 'par', stereo: 'service', name: 'ParameterAdminSvc', highlight: true },
        { key: 'dash', stereo: 'service', name: 'DashboardService', highlight: true },
        { key: 'db', stereo: 'persistence', name: 'SQL Server + Triggers' },
      ],
      build: (sb) => {
        const y0 = sb.msg('adm', 'par', '1. POST /api/admin/parameters { paramKey, numericValue, effectiveFrom }');
        sb.msg('par', 'db', '2. Validate key ∈ 18 BR v1.5 keys & range bounds');
        sb.msg('par', 'db', '3. INSERT platform_parameter (append-only SQL trigger blocks UPDATE/DELETE)');
        sb.msg('par', 'db', '4. Append AuditLog("platform_parameter", key, "version_added")');
        sb.msg('par', 'adm', '5. 201 New Parameter Version Effective (applies only to future batches)', { kind: 'return' });

        sb.msg('adm', 'dash', '6. GET /api/dashboard/{role} (Admin | Operator | Investor) + ?export=csv');
        sb.msg('dash', 'db', '7. Query KPIs: Active Batches, Escrow Held, Mortality %, QC Reputation, Open Alerts');
        const fTop = sb.curY - 6;
        sb.curY += 38;
        sb.msg('dash', 'dash', '8. CsvExport.FormatUtf8Bom(rows) — RFC 4180 formula-injection safe');
        sb.msg('dash', 'adm', '9. 200 text/csv attachment', { kind: 'return' });
        const fBot = sb.curY + 4;
        sb.fragment('opt', 'CSV Report Export Requested', 0, 2, fTop, fBot);

        sb.curY = fBot + 22;
        sb.msg('dash', 'adm', '10. 200 JSON Dashboard KPIs', { kind: 'return', bold: true });
        sb.activation('par', y0, y0 + 160);
        sb.activation('dash', y0 + 196, sb.curY - 24);
      },
    })
  );

  // === FIG 4.59: HASH-CHAINED AUDIT LOG VERIFICATION & EXPORT ===
  file.addPage(
    makeSeq({
      id: 'fig-4-59-seq-audit-chain',
      tabName: 'Figure 4.59 - Sequence Audit Hash Chain',
      figNo: 'Figure 4.59',
      title: 'Sequence Diagram — Hash-Chained Audit Log Integrity Check & Export',
      subtitle: 'WF-07 · AuditLogController · AuditLogQueries · AuditChainVerifier · AuditChainCheckJob (6h) · SQL Append-Only Trigger',
      lifelines: [
        { key: 'adm', stereo: 'actor', name: 'Platform Admin' },
        { key: 'job', stereo: 'background job', name: 'AuditChainCheckJob' },
        { key: 'ver', stereo: 'service', name: 'AuditChainVerifier', highlight: true },
        { key: 'db', stereo: 'persistence', name: 'SQL Server (audit_log)' },
        { key: 'alt', stereo: 'service', name: 'AlertService' },
      ],
      build: (sb) => {
        const y0 = sb.msg('job', 'ver', '1. RunAsync() [every 6 hours] — full sequential chain verification');
        sb.msg('ver', 'db', '2. Stream audit_log ORDER BY sequence_id ASC');
        sb.msg('ver', 'ver', '3. Recompute SHA-256(prev_hash | seq | actor | entity | action | json) == row_hash');

        const fTop = sb.curY - 6;
        sb.curY += 38;
        sb.msg('ver', 'alt', '4a. Raise Critical Security Alert (AuditChainBroken at sequence_id)', { bold: true });
        const divY = sb.curY + 4;
        sb.curY += 42;
        sb.msg('ver', 'job', '4b. Chain Verified (0 tampered rows)', { kind: 'return' });
        const fBot = sb.curY + 4;
        sb.fragment('alt', 'Hash Mismatch Detected', 1, 4, fTop, fBot, [{ y: divY, guard: 'All Hashes Match' }]);

        sb.curY = fBot + 24;
        sb.msg('adm', 'ver', '5. GET /api/admin/audit-logs/export?batchCode=&from=&to=');
        sb.msg('ver', 'db', '6. Query filtered append-only rows + latest chain head hash');
        sb.msg('ver', 'adm', '7. 200 Compliance Export (CSV/JSON + Chain Verification Proof)', { kind: 'return', bold: true });
        sb.activation('ver', y0, sb.curY - 24);
      },
    })
  );

  return file;
}

if (require.main === module) {
  const driveOut = path.resolve('D:/crabshare-work/CrabShare_Diagrams_v4_Drive/02_SDD_Report4/CrabShare_Sequence_Diagrams.drawio');
  const file = buildAllSequences();
  const errs = file.writeTo(driveOut);
  console.log(`Generated (${file.pages.length} pages): ${driveOut}`);
  if (errs.length) {
    console.error('VALIDATION ERRORS:\n' + errs.join('\n'));
    process.exit(1);
  } else {
    console.log('Geometry & bounds validation: PASSED (0 errors)');
  }
}

module.exports = { buildAllSequences };
