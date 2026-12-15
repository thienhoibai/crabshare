'use strict';
/**
 * CrabShare UML Class Diagrams (v4.1 — Pure Monochrome · UML 2.5 · 100% English)
 * 18 trang tách sạch theo từng feature module trên main@fc6e356 (Report 4 — SDD §3.7, Figures 4.60 .. 4.77):
 *  - Header swimlane 44px cố định, chiều cao ngăn tự tính theo số dòng (0 lỗi cắt tên lớp)
 *  - Mỗi trang chỉ 6–8 lớp thoáng đẹp, phủ trọn 23 Backend Feature Modules + SettlementEngine + Common/Infra
 *  - Đúng 5 quan hệ UML 2.5 (Association, Dependency, Realization, Composition, Generalization)
 */

const path = require('path');
const {
  STYLES,
  DiagramPage,
  DrawioFile,
} = require('./lib');

function addClassRel(page, from, to, kind, label = '', opts = {}) {
  const map = {
    assoc: { dashed: false, endArrow: 'open', endFill: 0 },
    dep: { dashed: true, endArrow: 'open', endFill: 0 },
    realize: { dashed: true, endArrow: 'block', endFill: 0 },
    inherit: { dashed: false, endArrow: 'block', endFill: 0 },
    comp: { dashed: false, startArrow: 'diamondThin', startFill: 1, endArrow: 'open', endFill: 0 },
  };
  const base = map[kind] ?? map.dep;
  const st = STYLES.edge({
    ...base,
    straight: opts.straight ?? false,
    endSize: 8,
    startSize: 9,
    fontSize: 9.8,
    exitX: opts.exitX,
    exitY: opts.exitY,
    entryX: opts.entryX,
    entryY: opts.entryY,
  });
  page.edge(from, to, st, {
    label,
    rawHtml: false,
    points: opts.points,
    offset: opts.offset ?? [0, -9],
  });
}

function buildClassPage(cfg) {
  const W = cfg.width ?? 1480;
  const H = cfg.height ?? 860;
  const page = new DiagramPage(cfg.id, cfg.tabName, W, H);
  page.addHeader(cfg.figNo, cfg.title, cfg.subtitle);

  for (const c of cfg.classes) {
    page.addUmlClass(c.key, c.stereo, c.name, c.attrs, c.ops, c.x, c.y, c.w ?? 292, { focal: c.focal });
  }
  for (const r of cfg.rels) {
    addClassRel(page, r.from, r.to, r.kind, r.label, r);
  }

  page.addBottomChrome(
    `<b>UML 2.5 Class Legend:</b> <b>Solid open arrow</b> = Association &nbsp;|&nbsp; <b>Dashed open arrow</b> = Dependency («use») &nbsp;|&nbsp; ` +
      `<b>Dashed hollow triangle</b> = Realization («interface») &nbsp;|&nbsp; <b>Filled diamond</b> = Composition &nbsp;|&nbsp; <b>Black header</b> = Core slice service.`
  );
  return page;
}

function buildAllClassDiagrams() {
  const file = new DrawioFile();

  // === FIG 4.60: AUTH & SECURITY INFRASTRUCTURE ===
  file.addPage(
    buildClassPage({
      id: 'fig-4-60-cls-auth',
      tabName: 'Figure 4.60 - Class Auth & Security',
      figNo: 'Figure 4.60',
      title: 'UML Class Diagram — Auth Module, Google OIDC & JWT Security Infrastructure',
      subtitle: 'Features/Auth (+ GoogleTokenVerifier V034) · Common/Auth (TokenService, LoginAttemptLimiter, CurrentUser) · develop@ceb45b2',
      classes: [
        { key: 'c_auth', stereo: 'controller', name: 'AuthController', x: 36, y: 120, w: 300, attrs: ['- _auth: AuthService'], ops: ['+ Register(req): AuthResponse', '+ Login(req): AuthResponse', '+ GoogleLogin(req): AuthResponse', '+ Me(): MeResponse'] },
        { key: 's_auth', stereo: 'service', name: 'AuthService', focal: true, x: 420, y: 100, w: 324, attrs: ['- _db: AppDbContext', '- _tokens: TokenService', '- _google: GoogleTokenVerifier', '- _limiter: LoginAttemptLimiter'], ops: ['+ RegisterAsync(req)', '+ LoginAsync(req)', '+ LoginWithGoogleAsync(req)', '+ GetMeAsync(userId)'] },
        { key: 'c_tok', stereo: 'component', name: 'TokenService & GoogleVerifier', x: 420, y: 400, w: 324, attrs: ['- _opts: JwtOptions / GoogleAuth'], ops: ['+ IssueAccessToken(user, roles)', '+ VerifyIdTokenAsync(idToken)'] },
        { key: 'c_lim', stereo: 'component', name: 'LoginAttemptLimiter', x: 36, y: 400, w: 300, attrs: ['- _cache: IMemoryCache'], ops: ['+ IsLockedOut(ip, email): bool', '+ RecordFailure(ip, email)', '+ Reset(ip, email)'] },
        { key: 'c_cur', stereo: 'component', name: 'CurrentUser & Roles', x: 840, y: 400, w: 280, attrs: ['+ UserId: long', '+ Roles: string[] (6 RBAC codes)', '// Investor, Customer, OperatorMember,', '// QcInspector, EvidenceReviewer, Admin'], ops: ['+ RequireRole(role)'] },
        { key: 'e_usr', stereo: 'entity', name: 'AppUser', x: 840, y: 100, w: 280, attrs: ['+ UserId: long', '+ Email: string (UNIQUE)', '+ GoogleSubject: string? (UQ · V034)', '+ PasswordHash / PartyId: long?', '+ CustomerProfileCompletedAt'], ops: [] },
        { key: 'e_rol', stereo: 'entity · TPH', name: 'AppUserRole (user_record)', x: 1172, y: 100, w: 268, attrs: ['+ UserRecordId: long (PK)', '+ RecordType = "Role" (V045)', '+ UserId / RoleCode / GrantedAt'], ops: [] },
      ],
      rels: [
        { from: 'c_auth', to: 's_auth', kind: 'assoc', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.45 },
        { from: 's_auth', to: 'c_tok', kind: 'dep', straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 },
        { from: 's_auth', to: 'c_lim', kind: 'dep', exitX: 0.15, exitY: 1, entryX: 0.85, entryY: 0, points: [[468, 356], [292, 356]] },
        { from: 's_auth', to: 'e_usr', kind: 'dep', straight: true, exitX: 1, exitY: 0.45, entryX: 0, entryY: 0.45 },
        { from: 'e_usr', to: 'e_rol', kind: 'comp', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'c_tok', to: 'c_cur', kind: 'dep', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
      ],
    })
  );

  // === FIG 4.61: ACCOUNTS, QR KYC HANDOFF & PAYOUT PROFILES ===
  file.addPage(
    buildClassPage({
      id: 'fig-4-61-cls-accounts',
      tabName: 'Figure 4.61 - Class Accounts & KYC',
      figNo: 'Figure 4.61',
      title: 'UML Class Diagram — Accounts, QR KYC Handoff & Payout Profiles',
      subtitle: 'Features/Accounts (KycHandoffService V033, PaymentProfileService) · Infrastructure/Ekyc · Infrastructure/Security',
      classes: [
        { key: 'c_kh', stereo: 'controller', name: 'KycHandoffsController', x: 36, y: 96, w: 296, attrs: ['- _svc: KycHandoffService'], ops: ['+ Create(): HandoffCreatedDto', '+ Get(id) / Cancel(id)', '+ Claim(token): ClaimResult'] },
        { key: 'c_acc', stereo: 'controller', name: 'Accounts & AdminAccountsCtrl', x: 36, y: 316, w: 296, attrs: ['- _acc: AccountService', '- _adm: AdminAccountService'], ops: ['+ SubmitEkyc(files): KycDto', '+ ApproveKycException(id)', '+ ListUsers() / LockUser()'] },
        { key: 'c_pp', stereo: 'controller', name: 'PaymentProfilesController', x: 36, y: 564, w: 296, attrs: ['- _svc: PaymentProfileService'], ops: ['+ UpsertPayoutAccount(req)', '+ GetMyPayoutAccount()'] },

        { key: 's_kh', stereo: 'service', name: 'KycHandoffService', focal: true, x: 408, y: 96, w: 304, attrs: ['- _db: AppDbContext', '- _clock: TimeProvider'], ops: ['+ CreateAsync(userId) // 5m TTL', '+ ClaimAsync(userId, token)', '- HashSecretSha256(token)'] },
        { key: 's_acc', stereo: 'service', name: 'AccountService', focal: true, x: 408, y: 316, w: 304, attrs: ['- _ekyc: IEkycProvider', '- _audit: AccountAuditWriter'], ops: ['+ RunEkycAsync(userId, imgs)', '+ CompleteCustomerProfile()', '+ ResolveExceptionAsync(id)'] },
        { key: 's_pp', stereo: 'service', name: 'PaymentProfile & RecipientSvc', focal: true, x: 408, y: 564, w: 304, attrs: ['- _bnk: IBankNameMatcher', '- _sec: PayoutAccountProtection'], ops: ['+ UpsertAsync(userId, req)', '+ DecryptForPayoutAsync(id)'] },

        { key: 'i_ek', stereo: 'interface', name: 'IEkycProvider & IBankMatcher', x: 788, y: 332, w: 280, attrs: ['// Impls: FakeEkycProvider,', '// BankNameMatcher (sandbox)'], ops: ['+ VerifyAsync(f, b, selfie)', '+ MatchNameAsync(bank, acct)'] },
        { key: 'e_kc', stereo: 'entity', name: 'KycCheck & KycHandoff', x: 1136, y: 96, w: 304, attrs: ['+ CheckType: eKYC | Exception', '+ ExtractedLegalName / Result', '+ TokenHash / Status (5m TTL)'], ops: [] },
        { key: 'e_pa', stereo: 'entity', name: 'PayoutAccount & CustomerAddr', x: 1136, y: 564, w: 304, attrs: ['+ EncryptedAccountNo (DPAPI)', '+ MaskedAccountNo / BankCode', '+ NameMatchStatus / IsActive'], ops: [] },
      ],
      rels: [
        { from: 'c_kh', to: 's_kh', kind: 'assoc', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'c_acc', to: 's_acc', kind: 'assoc', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'c_pp', to: 's_pp', kind: 'assoc', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 's_kh', to: 'e_kc', kind: 'dep', straight: true, exitX: 1, exitY: 0.45, entryX: 0, entryY: 0.5 },
        { from: 's_acc', to: 'i_ek', kind: 'dep', straight: true, exitX: 1, exitY: 0.55, entryX: 0, entryY: 0.45 },
        { from: 's_pp', to: 'i_ek', kind: 'dep', exitX: 1, exitY: 0.25, entryX: 0.5, entryY: 1, points: [[928, 600]] },
        { from: 'i_ek', to: 'e_kc', kind: 'dep', exitX: 1, exitY: 0.45, entryX: 0.5, entryY: 1, points: [[1288, 392]] },
        { from: 's_pp', to: 'e_pa', kind: 'dep', straight: true, exitX: 1, exitY: 0.65, entryX: 0, entryY: 0.65 },
      ],
    })
  );

  // === FIG 4.62: UNIFIED PARTIES, LEGAL DOCUMENTS & PLATFORM PARAMETERS ===
  file.addPage(
    buildClassPage({
      id: 'fig-4-62-cls-parties',
      tabName: 'Figure 4.62 - Class Parties & Parameters',
      figNo: 'Figure 4.62',
      title: 'UML Class Diagram — Unified Parties, Legal Documents & Platform Parameters',
      subtitle: 'Features/Parties (V018, V027) · PartyDocumentService · PartyDirectory · ParameterAdminService · PlatformParameters',
      classes: [
        { key: 'c_my', stereo: 'controller', name: 'MyPartyController', x: 36, y: 100, w: 300, attrs: ['- _party: PartyService', '- _docs: PartyDocumentService'], ops: ['+ GetMyParty() / UpdateMyParty()', '+ UploadDocument(file, docType)', '+ CrudSites() / CrudRelated()'] },
        { key: 'c_adm', stereo: 'controller', name: 'AdminPartiesController', x: 36, y: 344, w: 300, attrs: ['- _party: PartyService', '- _par: ParameterAdminService'], ops: ['+ ListParties() / VerifyParty()', '+ DownloadDocFile(id, docId)', '+ GetParameters() / AddVersion()'] },

        { key: 's_pty', stereo: 'service', name: 'PartyService & PartyDirectory', focal: true, x: 420, y: 100, w: 320, attrs: ['- _db: AppDbContext', '- _audit: IAuditLog'], ops: ['+ UpsertMyPartyAsync(req)', '+ CreateExternalPartnerAsync()', '+ VerifyOrRejectAsync(partyId)', '+ IsLegalDossierVerified(): bool'] },
        { key: 's_doc', stereo: 'service', name: 'PartyDocumentService', focal: true, x: 420, y: 364, w: 320, attrs: ['- _db: AppDbContext', '- _storage: IFileStorage'], ops: ['+ UploadAsync(partyId, file)', '+ StreamAuthorizedAsync(docId)', '+ DeleteAsync(partyId, docId)'] },
        { key: 's_par', stereo: 'service', name: 'ParameterAdminService', x: 420, y: 580, w: 320, attrs: ['- _db: AppDbContext'], ops: ['+ GetEffectiveAsync(key, at)', '+ AppendVersionAsync(req)'] },

        { key: 'e_pty', stereo: 'entity', name: 'Party', x: 848, y: 92, w: 280, attrs: ['+ PartyId / PartyCode (DT...)', '+ PartyType: Indiv|House|Comp (V035)', '+ VerificationStatus / IsPlatform'], ops: [] },
        { key: 'e_rol', stereo: 'entity', name: 'PartnerRole & RelatedParty', x: 1172, y: 92, w: 272, attrs: ['+ RoleType (5 partner roles)', '+ RelationshipKind / IdDigest'], ops: [] },
        { key: 'e_doc', stereo: 'entity', name: 'PartyDocument & PartySite', x: 848, y: 344, w: 280, attrs: ['+ DocType: BizReg|License|Auth', '+ FileUri (Cloudinary auth)', '+ SiteType / Lat / Lng'], ops: [] },
        { key: 'e_par', stereo: 'entity', name: 'PlatformParameter', x: 848, y: 580, w: 320, attrs: ['+ ParamKey (18 BR v1.5 keys)', '+ EffectiveFrom / NumericValue', '«trigger: append-only»'], ops: [] },
      ],
      rels: [
        { from: 'c_my', to: 's_pty', kind: 'assoc', straight: true, exitX: 1, exitY: 0.45, entryX: 0, entryY: 0.45 },
        { from: 'c_my', to: 's_doc', kind: 'assoc', exitX: 1, exitY: 0.8, entryX: 0, entryY: 0.25, points: [[392, 232], [392, 404]] },
        { from: 'c_adm', to: 's_pty', kind: 'assoc', exitX: 1, exitY: 0.25, entryX: 0, entryY: 0.8, points: [[364, 384], [364, 248]] },
        { from: 'c_adm', to: 's_doc', kind: 'assoc', straight: true, exitX: 1, exitY: 0.55, entryX: 0, entryY: 0.55 },
        { from: 'c_adm', to: 's_par', kind: 'assoc', exitX: 0.75, exitY: 1, entryX: 0, entryY: 0.5, points: [[261, 644]] },
        { from: 's_pty', to: 'e_pty', kind: 'dep', straight: true, exitX: 1, exitY: 0.45, entryX: 0, entryY: 0.45 },
        { from: 's_doc', to: 'e_doc', kind: 'dep', straight: true, exitX: 1, exitY: 0.45, entryX: 0, entryY: 0.45 },
        { from: 's_par', to: 'e_par', kind: 'dep', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'e_pty', to: 'e_rol', kind: 'comp', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'e_pty', to: 'e_doc', kind: 'comp', straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 },
      ],
    })
  );

  // === FIG 4.63: OPERATORS & RAS PHYSICAL BOXES ===
  file.addPage(
    buildClassPage({
      id: 'fig-4-63-cls-operators-boxes',
      tabName: 'Figure 4.63 - Class Operators & Boxes',
      figNo: 'Figure 4.63',
      title: 'UML Class Diagram — Operators, Farm Approval & RAS Physical Boxes',
      subtitle: 'Features/Operators (OperatorService, OperatorReviewService) · Features/Boxes (BoxesController, BoxService)',
      classes: [
        { key: 'c_op', stereo: 'controller', name: 'OperatorsController', x: 36, y: 100, w: 296, attrs: ['- _svc: OperatorService'], ops: ['+ Apply(req): OperatorDto', '+ GetMyOperator()', '+ ManageMembers(memberReq)'] },
        { key: 'c_aop', stereo: 'controller', name: 'AdminOperatorsController', x: 36, y: 332, w: 296, attrs: ['- _rev: OperatorReviewService'], ops: ['+ ListApplications()', '+ Review(id, Approve|Reject)'] },
        { key: 'c_box', stereo: 'controller', name: 'BoxesController', x: 36, y: 556, w: 296, attrs: ['- _svc: BoxService'], ops: ['+ RegisterRange(prefix, n)', '+ ListMyBoxes() / PatchStatus()'] },

        { key: 's_op', stereo: 'service', name: 'OperatorService', focal: true, x: 420, y: 100, w: 320, attrs: ['- _db: AppDbContext'], ops: ['+ ApplyAsync(userId, req)', '+ AddOperatorMemberAsync()', '+ CheckCapacityLimit()'] },
        { key: 's_rev', stereo: 'service', name: 'OperatorReviewService', focal: true, x: 420, y: 332, w: 320, attrs: ['- _db: AppDbContext', '- _audit: IAuditLog'], ops: ['+ ApproveAsync(id, approvedCap)', '+ RejectAsync(id, reason)', '+ GrantOperatorAndFarmerRoles()'] },
        { key: 's_box', stereo: 'service', name: 'BoxService', focal: true, x: 420, y: 556, w: 320, attrs: ['- _db: AppDbContext'], ops: ['+ RegisterBoxRangeAsync(req)', '+ ValidateWithinApprovedCap()', '+ SetMaintenanceStatusAsync()'] },

        { key: 'e_op', stereo: 'entity', name: 'Operator & OperatorMember', x: 848, y: 140, w: 300, attrs: ['+ OperatorId / PartyId', '+ FarmName / ApprovedCapacity', '+ Status: Pending|Approved|Rej', '+ MemberRole: Owner|Staff'], ops: [] },
        { key: 'e_box', stereo: 'entity', name: 'PhysicalSlot (RAS Box)', x: 848, y: 520, w: 300, attrs: ['+ PhysicalSlotId / OperatorId', '+ SlotCode (UNIQUE per Op)', '+ Row / Rack / Tier / Col', '+ Status: Available|Occupied|Maint'], ops: [] },
      ],
      rels: [
        { from: 'c_op', to: 's_op', kind: 'assoc', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'c_aop', to: 's_rev', kind: 'assoc', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'c_box', to: 's_box', kind: 'assoc', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 's_op', to: 'e_op', kind: 'dep', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.35 },
        { from: 's_rev', to: 'e_op', kind: 'dep', exitX: 1, exitY: 0.4, entryX: 0, entryY: 0.75 },
        { from: 's_box', to: 'e_box', kind: 'dep', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'e_op', to: 'e_box', kind: 'comp', straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 },
      ],
    })
  );

  // === FIG 4.64: COMMERCIAL BATCHES, COST PLANS & SKU OFFERS ===
  file.addPage(
    buildClassPage({
      id: 'fig-4-64-cls-batches',
      tabName: 'Figure 4.64 - Class Batches & CostPlan',
      figNo: 'Figure 4.64',
      title: 'UML Class Diagram — Commercial Batches, Locked Cost Plans & SKU Offers',
      subtitle: 'Features/Batches (BatchService, BatchReviewService, BatchExploreService, PublicFarmProfileService, TrancheScheduleResolver)',
      classes: [
        { key: 'c_bat', stereo: 'controller', name: 'Batches & AdminBatchesCtrl', x: 36, y: 100, w: 300, attrs: ['- _svc: BatchService', '- _rev: BatchReviewService', '- _exp: BatchExploreService'], ops: ['+ CreateModeP() / CreateModeTA()', '+ UpdateCostPlan() / Offers()', '+ Submit() / Approve() / Revise()', '+ Explore() / PublicFarmProfile()'] },
        { key: 's_bat', stereo: 'service', name: 'BatchService', focal: true, x: 420, y: 92, w: 316, attrs: ['- _db: AppDbContext', '- _tr: TrancheScheduleResolver'], ops: ['+ CreateAsync(req, mode P|T|A)', '+ UpsertCostPlanAsync(code)', '+ RecordCostActualAsync(code)', '+ ValidateOfferOrdering(BR-043)'] },
        { key: 's_rev', stereo: 'service', name: 'BatchReviewService', focal: true, x: 420, y: 344, w: 316, attrs: ['- _db: AppDbContext', '- _acct: IBatchAccountProvisioner'], ops: ['+ ApproveAsync(code) // Lock Cost', '+ LockGradeRuleSetAndFees()', '+ RequestRevision() / Reject()'] },
        { key: 's_exp', stereo: 'service', name: 'BatchExplore & PublicFarmSvc', x: 420, y: 580, w: 316, attrs: ['- _db: AppDbContext'], ops: ['+ ExploreBatchesAsync(filter)', '+ GetPublicFarmProfileAsync()'] },

        { key: 'e_bat', stereo: 'entity', name: 'Batch & BatchParticipant', x: 836, y: 92, w: 292, attrs: ['+ BatchCode / BatchMode (P|T|A)', '+ ExecutorPartyId / OfftakeBuyerId', '+ GradeRuleSetId / CostPerCrab', '+ FundedQty / Status (14 states)'], ops: [] },
        { key: 'e_cost', stereo: 'entity', name: 'StandardCostVersion & Items', x: 1172, y: 92, w: 276, attrs: ['+ VersionNo / SeedQuantity', '+ MortalityReserve / Tranches=100%', '+ Status: Draft..Locked', '«trigger: locked immutable»'], ops: [] },
        { key: 'e_off', stereo: 'entity', name: 'Offer & ProductSpecification', x: 836, y: 364, w: 292, attrs: ['+ SpecCode (Species/Size/Grade)', '+ PricePerKg / OfferedQty', '+ ConversionWeightG / GradeRank'], ops: [] },
        { key: 'e_act', stereo: 'entity', name: 'CostActual & RemunerationTier', x: 1172, y: 364, w: 276, attrs: ['+ VoucherRef / Amount / FaultExcl', '+ SurvivalRateMin..Max / Share%', '«trigger: cost_actual append-only»'], ops: [] },
      ],
      rels: [
        { from: 'c_bat', to: 's_bat', kind: 'assoc', straight: true, exitX: 1, exitY: 0.35, entryX: 0, entryY: 0.45 },
        { from: 'c_bat', to: 's_rev', kind: 'assoc', exitX: 1, exitY: 0.72, entryX: 0, entryY: 0.4 },
        { from: 'c_bat', to: 's_exp', kind: 'assoc', exitX: 0.5, exitY: 1, entryX: 0, entryY: 0.5, points: [[186, 636]] },
        { from: 's_bat', to: 'e_bat', kind: 'dep', straight: true, exitX: 1, exitY: 0.45, entryX: 0, entryY: 0.45 },
        { from: 's_rev', to: 'e_bat', kind: 'dep', exitX: 1, exitY: 0.3, entryX: 0, entryY: 0.78 },
        { from: 'e_bat', to: 'e_cost', kind: 'comp', straight: true, exitX: 1, exitY: 0.45, entryX: 0, entryY: 0.45 },
        { from: 'e_bat', to: 'e_off', kind: 'comp', straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 },
        { from: 'e_bat', to: 'e_act', kind: 'comp', exitX: 0.85, exitY: 1, entryX: 0.3, entryY: 0, points: [[1084, 320], [1254, 320]] },
      ],
    })
  );

  // === FIG 4.65: FUNDRAISING & DUAL-GATE FUNDING CLOSE ===
  file.addPage(
    buildClassPage({
      id: 'fig-4-65-cls-funding',
      tabName: 'Figure 4.65 - Class Funding Module',
      figNo: 'Figure 4.65',
      title: 'UML Class Diagram — Fundraising, CapitalShare & FundingCloseJob',
      subtitle: 'Features/Funding (FundingController, FundingService, FundingCloseService, FundingCloseJob, ContributionPaymentHandler)',
      classes: [
        { key: 'c_fnd', stereo: 'controller', name: 'Funding & FundingAdminCtrl', x: 36, y: 100, w: 296, attrs: ['- _svc: FundingService', '- _adm: FundingAdminService'], ops: ['+ AcknowledgeRisk(version)', '+ Reserve(code, amount)', '+ Cancel(id) / ListMine()', '+ ForceCloseInDemo(code)'] },
        { key: 'j_cls', stereo: 'background job', name: 'FundingCloseJob (1m)', x: 36, y: 400, w: 296, attrs: ['# Interval = 1 min'], ops: ['+ RunAsync(services, ct)'] },
        { key: 'h_con', stereo: 'handler', name: 'ContributionPaymentHandler', x: 36, y: 580, w: 296, attrs: ['+ Purpose = "Contribution"'], ops: ['+ OnPaidAsync(req, paidAt)', '// Implements IPaymentPurposeHandler'] },

        { key: 's_fnd', stereo: 'service', name: 'FundingService', focal: true, x: 420, y: 100, w: 320, attrs: ['- _db: AppDbContext', '- _pay: PaymentRequestService'], ops: ['+ ReserveAsync(code) // UPDLOCK', '+ VerifyKycAndRiskAck()', '+ ComputeSharePct(amount)'] },
        { key: 's_cls', stereo: 'service', name: 'FundingCloseService', focal: true, x: 420, y: 380, w: 320, attrs: ['- _db: AppDbContext', '- _pre: PreorderLedger', '- _ref: RefundService'], ops: ['+ ExpireOverdueReservations()', '+ CheckDualGateAndCloseAsync()', '+ RefundOddCapital(LargestRem)'] },

        { key: 'e_cnt', stereo: 'entity', name: 'Contribution', x: 840, y: 100, w: 288, attrs: ['+ ContributionId / BatchId', '+ InvestorPartyId / AmountVnd', '+ HoldExpiresAt (15m TTL)', '+ Status: Reserved..Refunded'], ops: [] },
        { key: 'e_shr', stereo: 'entity', name: 'CapitalShare', x: 1172, y: 100, w: 272, attrs: ['+ CapitalShareId / BatchId', '+ ConfirmedAmountVnd', '+ OwnershipRatioPct', '«trigger: immutable locked»'], ops: [] },
        { key: 'e_rsk', stereo: 'entity', name: 'RiskDisclosure & Ack', x: 840, y: 400, w: 288, attrs: ['+ VersionCode / ContentHash', '+ PartyId / AcknowledgedAt'], ops: [] },
        { key: 'e_acc', stereo: 'entity', name: 'BatchAccount', x: 1172, y: 400, w: 272, attrs: ['+ VirtualAccountNo (SBX...)', '+ Provider / Status: Open|Closed'], ops: [] },
      ],
      rels: [
        { from: 'c_fnd', to: 's_fnd', kind: 'assoc', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'j_cls', to: 's_cls', kind: 'assoc', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.4 },
        { from: 'h_con', to: 'e_cnt', kind: 'dep', exitX: 1, exitY: 0.5, entryX: 0.25, entryY: 1, points: [[780, 636], [780, 290], [912, 290]] },
        { from: 's_fnd', to: 'e_cnt', kind: 'dep', straight: true, exitX: 1, exitY: 0.45, entryX: 0, entryY: 0.45 },
        { from: 's_fnd', to: 'e_rsk', kind: 'dep', exitX: 0.85, exitY: 1, entryX: 0, entryY: 0.4, points: [[692, 322], [810, 322], [810, 440]] },
        { from: 's_cls', to: 'e_shr', kind: 'dep', exitX: 0.65, exitY: 0, entryX: 0.5, entryY: 1, points: [[628, 354], [1308, 354]] },
        { from: 'e_cnt', to: 'e_shr', kind: 'assoc', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 's_cls', to: 'e_acc', kind: 'dep', exitX: 1, exitY: 0.78, entryX: 0.5, entryY: 1, points: [[1308, 524]] },
      ],
    })
  );

  // === FIG 4.66: SEQUENTIAL INVESTMENT CONTRACTS & SIGNING ===
  file.addPage(
    buildClassPage({
      id: 'fig-4-66-cls-contracts',
      tabName: 'Figure 4.66 - Class Contracts & Signing',
      figNo: 'Figure 4.66',
      title: 'UML Class Diagram — Sequential Investment Contracts & Digital Signing',
      subtitle: 'Features/Contracts (ContractService, ContractPdfRenderer, ContractFileStore, ContractVoiding) · Infrastructure/Signing',
      classes: [
        { key: 'c_cnt', stereo: 'controller', name: 'ContractsController', x: 36, y: 120, w: 296, attrs: ['- _svc: ContractService'], ops: ['+ Generate(contribId)', '+ Sign(contractId)', '+ UploadOfflineSigned(id, pdf)', '+ DownloadPdf(contractId)'] },
        { key: 's_cnt', stereo: 'service', name: 'ContractService', focal: true, x: 420, y: 100, w: 320, attrs: ['- _db: AppDbContext', '- _pdf: ContractPdfRenderer', '- _store: ContractFileStore', '- _sign: IDigitalSigningService'], ops: ['+ GenerateDraftAsync(contribId)', '+ SignSequentialAsync(id, actor)', '+ UploadOfflineAsync(id, pdf)'] },
        { key: 'c_pdf', stereo: 'component', name: 'ContractPdfRenderer & Templates', x: 420, y: 400, w: 320, attrs: ['// CT-2026-02 Legal Template'], ops: ['+ RenderContractPdf(batch, party)', '+ ComputeSha256Hash(bytes)'] },
        { key: 'c_vod', stereo: 'component', name: 'ContractVoiding & FileStore', x: 36, y: 400, w: 296, attrs: ['- _storage: IFileStorage'], ops: ['+ VoidUnsignedContracts(batchId)', '+ SaveSignedPdf(contractNo, bytes)'] },

        { key: 'i_sig', stereo: 'interface', name: 'IDigitalSigningService', x: 840, y: 100, w: 280, attrs: [], ops: ['+ SignPdfAsync(pdf, signer,', '  order 1|2): SignedPdfResult'] },
        { key: 'c_sig', stereo: 'adapter · sandbox', name: 'FakeSigningService (Viettel)', x: 840, y: 344, w: 280, attrs: [], ops: ['+ SignPdfAsync(pdf, signer, ord)', '// Deterministic SHA-256 stamp'] },
        { key: 'e_con', stereo: 'entity', name: 'InvestmentContract & Template', x: 1172, y: 100, w: 276, attrs: ['+ ContractNo / TemplateCode', '+ DraftHash / FinalHash', '+ SigningMethod: Digital|Offline', '+ Status: Draft..FullySigned|Void'], ops: [] },
        { key: 'e_sig', stereo: 'entity', name: 'ContractSignature', x: 1172, y: 368, w: 276, attrs: ['+ SigningOrder (1:Op, 2:Inv)', '+ SignerPartyId / SignedAt', '+ SignedDocHash (SHA-256)'], ops: [] },
      ],
      rels: [
        { from: 'c_cnt', to: 's_cnt', kind: 'assoc', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.45 },
        { from: 's_cnt', to: 'c_pdf', kind: 'dep', straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 },
        { from: 's_cnt', to: 'c_vod', kind: 'dep', exitX: 0.15, exitY: 1, entryX: 0.85, entryY: 0, points: [[468, 356], [288, 356]] },
        { from: 's_cnt', to: 'i_sig', kind: 'dep', straight: true, exitX: 1, exitY: 0.4, entryX: 0, entryY: 0.5 },
        { from: 'c_sig', to: 'i_sig', kind: 'realize', straight: true, exitX: 0.5, exitY: 0, entryX: 0.5, entryY: 1 },
        { from: 'i_sig', to: 'e_con', kind: 'dep', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.35 },
        { from: 'e_con', to: 'e_sig', kind: 'comp', straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 },
      ],
    })
  );

  // === FIG 4.67: PAYMENTS, HMAC WEBHOOK, REFUNDS & DISBURSEMENTS ===
  file.addPage(
    buildClassPage({
      id: 'fig-4-67-cls-payments',
      tabName: 'Figure 4.67 - Class Payments Disbursement',
      figNo: 'Figure 4.67',
      title: 'UML Class Diagram — Payments, HMAC Webhook, Purpose Handlers & Disbursements',
      subtitle: 'Features/Payments · 4 IPaymentPurposeHandler impls · PaymentApplication cap trigger · DisbursementService · RefundService',
      classes: [
        { key: 'c_wh', stereo: 'controller', name: 'PaymentWebhook & PaymentsCtrl', x: 36, y: 100, w: 296, attrs: ['- _svc: PaymentWebhookService', '- _req: PaymentRequestService'], ops: ['+ ReceiveWebhook(raw, X-Sig)', '+ SimulateDev() [Demo:Tools]', '+ GetPaymentRequest(refCode)'] },
        { key: 'c_dsb', stereo: 'controller', name: 'Disbursements & AdminPayCtrl', x: 36, y: 400, w: 296, attrs: ['- _dsb: DisbursementService', '- _send: PayoutSendService'], ops: ['+ RequestTranche(code, no)', '+ Release() / NeedExplain() / Block()', '+ SendInstruction(id) / Unmatched()'] },

        { key: 's_wh', stereo: 'service', name: 'PaymentWebhookService', focal: true, x: 412, y: 100, w: 320, attrs: ['- _db: AppDbContext', '- _handlers: IEnumerable<IPaymentPurposeHandler>'], ops: ['+ ProcessAsync(rawBody, sig)', '- VerifyHmacSha256(WebhookSig)', '- ApplyTransactionWithCap()'] },
        { key: 'i_hdl', stereo: 'interface', name: 'IPaymentPurposeHandler', x: 816, y: 100, w: 288, attrs: ['+ Purpose: string'], ops: ['+ OnPaidAsync(req, paidAt): Task', '// 4 impls: Contribution, Deposit,', '// PreorderBalance, DirectSale'] },
        { key: 's_dsb', stereo: 'service', name: 'Disbursement & RefundService', focal: true, x: 412, y: 400, w: 320, attrs: ['- _db: AppDbContext', '- _audit: IAuditLog'], ops: ['+ RequestAsync(code, no) // Gates', '+ ReleaseAsync(trancheId)', '+ CreateRefundInstructionAsync()'] },
        { key: 'i_gw', stereo: 'interface', name: 'IPaymentGateway', x: 816, y: 400, w: 288, attrs: [], ops: ['+ CreateVietQrAsync(req)', '+ SendPayoutAsync(instruction)'] },

        { key: 'e_pr', stereo: 'entity', name: 'PaymentRequest & Txn', x: 1168, y: 100, w: 276, attrs: ['+ ReferenceCode (≤13 chars)', '+ Purpose / Amount / Status', '+ ProviderTxnId (UNIQUE)', '+ PaymentApplication (cap trig)'], ops: [] },
        { key: 'e_tr', stereo: 'entity', name: 'DisbursementTranche', x: 1168, y: 364, w: 276, attrs: ['+ MilestoneKind: Receipt|Mid|Settle', '+ SharePct / PlannedAmount', '+ Status: Planned..Released|Stopped'], ops: [] },
        { key: 'e_pi', stereo: 'entity', name: 'PaymentInstruction', x: 1168, y: 576, w: 276, attrs: ['+ InstructionType (7 types V025)', '+ Amount / IdempotencyKey', '+ Status: Pending..Sent|Failed'], ops: [] },
      ],
      rels: [
        { from: 'c_wh', to: 's_wh', kind: 'assoc', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 's_wh', to: 'i_hdl', kind: 'dep', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'i_hdl', to: 'e_pr', kind: 'dep', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'c_dsb', to: 's_dsb', kind: 'assoc', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 's_dsb', to: 'i_gw', kind: 'dep', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 's_dsb', to: 'e_tr', kind: 'dep', exitX: 1, exitY: 0.25, entryX: 0, entryY: 0.5, points: [[768, 436], [768, 344], [1132, 344], [1132, 424]] },
        { from: 'i_gw', to: 'e_pi', kind: 'dep', exitX: 0.5, exitY: 1, entryX: 0, entryY: 0.5, points: [[960, 628]] },
      ],
    })
  );

  // === FIG 4.68: SOURCING, INCOMING QC & SITE VISITS ===
  file.addPage(
    buildClassPage({
      id: 'fig-4-68-cls-sourcing-quality',
      tabName: 'Figure 4.68 - Class Sourcing & Quality',
      figNo: 'Figure 4.68',
      title: 'UML Class Diagram — Sourcing, Incoming QC Pool & Mid-Cycle Site Visits',
      subtitle: 'Features/Sourcing (SourcingController, SourcingService) · Features/Quality (QcAssignmentService, SiteVisitService · V021)',
      classes: [
        { key: 'c_src', stereo: 'controller', name: 'SourcingController', x: 36, y: 100, w: 300, attrs: ['- _src: SourcingService', '- _sv: SiteVisitService'], ops: ['+ CreatePO() / CreateReceipt()', '+ RecordInspection() / Complete()', '+ AssignSiteVisit() / SubmitReport()', '+ GetMyQcTasks()'] },
        { key: 's_src', stereo: 'service', name: 'SourcingService', focal: true, x: 420, y: 100, w: 316, attrs: ['- _db: AppDbContext', '- _qc: QcAssignmentService'], ops: ['+ CreatePoAsync(code, req)', '+ CreateReceiptAsync(poNo, req)', '+ InspectCrabAsync(receiptNo)', '+ CompleteReceiptAsync(receiptNo)'] },
        { key: 's_qc', stereo: 'service', name: 'QcAssignmentService', focal: true, x: 420, y: 380, w: 316, attrs: ['- _db: AppDbContext'], ops: ['+ AssignRandomAsync(batch, kind,', '  excludeUserId?)', '- FilterConflictFreePool()'] },
        { key: 's_sv', stereo: 'service', name: 'SiteVisitService', focal: true, x: 36, y: 400, w: 300, attrs: ['- _db: AppDbContext', '- _qc: QcAssignmentService'], ops: ['+ AssignSiteVisitAsync(code)', '+ SubmitReportAsync(id, GPS)', '- VerifyHaversineUnder2Km()'] },

        { key: 'e_po', stereo: 'entity', name: 'ProcurementOrder & SupplyLot', x: 840, y: 100, w: 288, attrs: ['+ PoNo / SupplierPartyId', '+ OrderedQty ≤ Funded+MaxRestock', '+ OriginRegion / HarvestDate'], ops: [] },
        { key: 'e_gr', stereo: 'entity', name: 'GoodsReceipt & QcInspection', x: 1172, y: 100, w: 276, attrs: ['+ ReceiptNo / AcceptedCount', '+ Status: Inspecting|Completed', '+ Conclusion: Accepted|Rejected', '«trigger: qc_inspection append-only»'], ops: [] },
        { key: 'e_cu', stereo: 'entity', name: 'CrabUnit & InventoryEvent', x: 840, y: 380, w: 288, attrs: ['+ CrabCode (CU...) / GradeAiTag', '+ IntakeWeightG / Sex / InvStatus', '+ EventType (16 lifecycle events)', '«trigger: event append-only»'], ops: [] },
        { key: 'e_sv', stereo: 'entity', name: 'QcAssignment & SiteVisitReport', x: 1172, y: 380, w: 276, attrs: ['+ Kind: Incoming|Grading|2nd|Visit', '+ ReportGpsLat / Lng / DistanceM', '+ CheckedBoxes / PhotoUri'], ops: [] },
      ],
      rels: [
        { from: 'c_src', to: 's_src', kind: 'assoc', straight: true, exitX: 1, exitY: 0.45, entryX: 0, entryY: 0.45 },
        { from: 'c_src', to: 's_sv', kind: 'assoc', straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 },
        { from: 's_src', to: 's_qc', kind: 'dep', straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 },
        { from: 's_sv', to: 's_qc', kind: 'dep', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 's_src', to: 'e_po', kind: 'dep', straight: true, exitX: 1, exitY: 0.45, entryX: 0, entryY: 0.45 },
        { from: 'e_po', to: 'e_gr', kind: 'comp', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'e_gr', to: 'e_cu', kind: 'assoc', exitX: 0.25, exitY: 1, entryX: 0.75, entryY: 0, points: [[1240, 320], [1056, 320]] },
        { from: 's_qc', to: 'e_sv', kind: 'dep', exitX: 1, exitY: 0.78, entryX: 0.5, entryY: 1, points: [[780, 520], [780, 624], [1310, 624]] },
      ],
    })
  );

  // === FIG 4.69: RAS HOLDING, PRODUCTION CARE LOGS & TIMELINE ===
  file.addPage(
    buildClassPage({
      id: 'fig-4-69-cls-holding-prod',
      tabName: 'Figure 4.69 - Class Holding & Production',
      figNo: 'Figure 4.69',
      title: 'UML Class Diagram — RAS Holding, Daily Care Logs & Production Timeline',
      subtitle: 'Features/Holding (HoldingService, BatchProgressService) · Features/Production (ProductionLogService, TimelineService)',
      classes: [
        { key: 'c_log', stereo: 'controller', name: 'ProductionLogsController', x: 36, y: 100, w: 296, attrs: ['- _log: ProductionLogService', '- _hold: HoldingService'], ops: ['+ AssignBox(code, req)', '+ RecordCrabEvent(Died|Move)', '+ PostCareLog(code, logReq)', '+ GetCareLogs(code)'] },
        { key: 'c_tim', stereo: 'controller', name: 'TimelineController', x: 36, y: 400, w: 296, attrs: ['- _tim: TimelineService', '- _prg: BatchProgressService'], ops: ['+ GetTimeline(batchCode)', '+ GetBatchProgress(batchCode)', '+ GetBoxDetail(batch, slot)'] },

        { key: 's_hld', stereo: 'service', name: 'HoldingService', focal: true, x: 420, y: 100, w: 320, attrs: ['- _db: AppDbContext', '- _alerts: AlertService'], ops: ['+ BoxCrabAsync() // 1st→InProd', '+ MoveBoxAsync(crab, toSlot)', '+ RecordMortalityAndRestock()', '- CheckMassMortalityAsync()'] },
        { key: 's_log', stereo: 'service', name: 'ProductionLogService', focal: true, x: 420, y: 360, w: 320, attrs: ['- _db: AppDbContext'], ops: ['+ CreateLogAsync(code, req)', '+ EvaluatePlausibility(thresh)', '+ GetPagedLogsAsync(code)'] },
        { key: 's_tim', stereo: 'service', name: 'Timeline & BatchProgressSvc', focal: true, x: 420, y: 580, w: 320, attrs: ['- _db: AppDbContext'], ops: ['+ BuildRoleScopedTimeline()', '+ ComputeSurvivalAndStagePct()'] },

        { key: 'e_hld', stereo: 'entity', name: 'HoldingOperation & BoxAssign', x: 848, y: 100, w: 300, attrs: ['+ HoldingId / BatchId / Status', '+ PhysicalSlotId / CrabUnitId', '+ Reason: Stock|Restock|Move', '+ LeaveReason: Moved|Died|Harv'], ops: [] },
        { key: 'e_log', stereo: 'entity', name: 'ProductionLog & ThresholdVer', x: 848, y: 380, w: 300, attrs: ['+ LogDate / Temp / Salinity / pH', '+ FeedKg / HealthNotes', '+ PlausibilityFlag: Ok|OutOfRange'], ops: [] },
        { key: 'e_al', stereo: 'entity', name: 'Alert (Mortality / Silence)', x: 1192, y: 100, w: 256, attrs: ['+ AlertType / Severity', '+ AckDeadline / Status'], ops: [] },
      ],
      rels: [
        { from: 'c_log', to: 's_hld', kind: 'assoc', straight: true, exitX: 1, exitY: 0.4, entryX: 0, entryY: 0.45 },
        { from: 'c_log', to: 's_log', kind: 'assoc', exitX: 1, exitY: 0.85, entryX: 0, entryY: 0.3 },
        { from: 'c_tim', to: 's_tim', kind: 'assoc', exitX: 1, exitY: 0.7, entryX: 0, entryY: 0.5, points: [[376, 508], [376, 636]] },
        { from: 's_hld', to: 'e_hld', kind: 'dep', straight: true, exitX: 1, exitY: 0.45, entryX: 0, entryY: 0.45 },
        { from: 's_hld', to: 'e_al', kind: 'dep', exitX: 0.5, exitY: 0, entryX: 0.5, entryY: 0, points: [[580, 80], [1320, 80]] },
        { from: 's_log', to: 'e_log', kind: 'dep', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 's_tim', to: 'e_hld', kind: 'dep', exitX: 1, exitY: 0.35, entryX: 0.5, entryY: 1, points: [[792, 620], [792, 320], [998, 320]] },
        { from: 's_tim', to: 'e_log', kind: 'dep', exitX: 1, exitY: 0.7, entryX: 0.5, entryY: 1, points: [[998, 660]] },
      ],
    })
  );

  // === FIG 4.70: LIVE EVIDENCE, RISK SCORING & ISOLATED REVIEW ===
  file.addPage(
    buildClassPage({
      id: 'fig-4-70-cls-evidence',
      tabName: 'Figure 4.70 - Class Evidence & Review',
      figNo: 'Figure 4.70',
      title: 'UML Class Diagram — Live Evidence, Risk Scoring, Detection & Isolated Review',
      subtitle: 'Features/Evidence (EvidenceService, EvidenceReviewService, EvidenceExplanationService, CaptureRequestJob) · Infrastructure/Detection',
      classes: [
        { key: 'c_ev', stereo: 'controller', name: 'Evidence & ExplanationsCtrl', x: 36, y: 100, w: 296, attrs: ['- _ev: EvidenceService', '- _exp: EvidenceExplanationSvc'], ops: ['+ UploadLivePhoto(multipart)', '+ SubmitExplanation(id)', '+ GetCaptureRequests(batch)'] },
        { key: 'c_rev', stereo: 'controller', name: 'EvidenceReviewController', x: 36, y: 364, w: 296, attrs: ['- _rev: EvidenceReviewService'], ops: ['+ GetFlaggedQueue() [Reviewer]', '+ SubmitVerdict(Pass|Fail|More)'] },
        { key: 'j_cap', stereo: 'background job', name: 'CaptureRequestJob', x: 36, y: 580, w: 296, attrs: ['- _svc: CaptureRequestService'], ops: ['+ ExpireOverdueRequestsAsync()'] },

        { key: 's_ev', stereo: 'service', name: 'EvidenceService', focal: true, x: 412, y: 100, w: 320, attrs: ['- _proc: EvidenceImageProcessor', '- _det: ICrabDetector (Noop)', '- _storage: IFileStorage'], ops: ['+ UploadAsync() // SHA256+pHash', '+ ComputeRiskScoreAsync()', '+ MatchPriorHashes()'] },
        { key: 's_rev', stereo: 'service', name: 'EvidenceReviewService', focal: true, x: 412, y: 364, w: 320, attrs: ['- _db: AppDbContext', '- _audit: IAuditLog'], ops: ['+ AssertNoBatchConflict(user)', '+ RecordVerdictAsync(id, req)'] },
        { key: 'i_det', stereo: 'interface', name: 'ICrabDetector', x: 412, y: 580, w: 320, attrs: ['// Impl: NoopCrabDetector', '// Planned: OnnxCrabDetector'], ops: ['+ DetectAsync(img): DetectionRes'] },

        { key: 'e_ev', stereo: 'entity', name: 'Evidence & EvidenceDetection', x: 840, y: 100, w: 292, attrs: ['+ Sha256Hash / PerceptualHash', '+ EvidenceKind (11 kinds)', '+ RiskScore / ReviewStatus', '+ CrabDetected / Confidence'], ops: [] },
        { key: 'e_rv', stereo: 'entity', name: 'EvidenceReview', x: 1172, y: 364, w: 272, attrs: ['+ ReviewerUserId (conflict-free)', '+ Verdict: Pass|Fail|NeedMore', '+ ReviewedAt / Note'], ops: [] },
        { key: 'e_cr', stereo: 'entity', name: 'CaptureRequest', x: 840, y: 564, w: 292, attrs: ['+ BatchId / PhysicalSlotId', '+ TriggerAlertId / DueAt', '+ Status: Open|Fulfilled|Expired'], ops: [] },
      ],
      rels: [
        { from: 'c_ev', to: 's_ev', kind: 'assoc', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'c_rev', to: 's_rev', kind: 'assoc', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 's_ev', to: 'i_det', kind: 'dep', exitX: 0.9, exitY: 1, entryX: 0.9, entryY: 0, points: [[756, 320], [756, 560]] },
        { from: 's_ev', to: 'e_ev', kind: 'dep', straight: true, exitX: 1, exitY: 0.45, entryX: 0, entryY: 0.45 },
        { from: 's_rev', to: 'e_rv', kind: 'dep', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'e_ev', to: 'e_rv', kind: 'comp', exitX: 1, exitY: 0.5, entryX: 0.5, entryY: 0, points: [[1308, 180]] },
        { from: 'j_cap', to: 'e_cr', kind: 'dep', exitX: 1, exitY: 0.85, entryX: 0.5, entryY: 1, points: [[384, 650], [384, 720], [986, 720]] },
      ],
    })
  );

  // === FIG 4.71: IOT DEVICES & GRADEAI STATION CONTROL (V022, V029-V031) ===
  file.addPage(
    buildClassPage({
      id: 'fig-4-71-cls-devices',
      tabName: 'Figure 4.71 - Class Devices & GradeAI Pi',
      figNo: 'Figure 4.71',
      title: 'UML Class Diagram — IoT Device Ingestion & GradeAI Station Control',
      subtitle: 'Features/Devices (DevicesController, StationRuntime/Control/Wifi, DeviceIngestService, DeviceAdminService · V022, V029–V031)',
      classes: [
        { key: 'c_dev', stereo: 'controller', name: 'DevicesController (X-Device-Key)', x: 36, y: 92, w: 308, attrs: ['- _ing: DeviceIngestService'], ops: ['+ Heartbeat() / OpenSession()', '+ IngestMeasurements(multipart)', '+ IngestBoxImages() / WaterReadings()', '+ Calibration() / CommandsAck()'] },
        { key: 'c_st', stereo: 'controller', name: 'StationRuntime / Control / Wifi', x: 36, y: 376, w: 308, attrs: ['- _db: AppDbContext', '- _dp: IDataProtectionProvider'], ops: ['+ PostStationState(X-Device-Key)', '+ StartWebMeasurement(12s TTL)', '+ ConfigureStationWifi(WPA2 enc)'] },
        { key: 'j_off', stereo: 'background job', name: 'DeviceOfflineJob (1m)', x: 36, y: 600, w: 308, attrs: ['- _svc: DeviceOfflineService'], ops: ['+ MarkSilentDevicesOffline()', '+ RaiseAlert(≥3 → Critical)'] },

        { key: 's_ing', stereo: 'service', name: 'DeviceIngestService', focal: true, x: 432, y: 120, w: 324, attrs: ['- _db: AppDbContext', '- _proc: GradingStationProcessor', '- _storage: IFileStorage'], ops: ['+ AuthenticateDeviceKey(SHA-256)', '+ IngestMeasurementAsync() // Δ≤0.2g', '+ IngestWaterReadingAsync()', '+ EnsureIdempotentMessageId()'] },
        { key: 's_adm', stereo: 'service', name: 'DeviceAdminService', x: 432, y: 420, w: 324, attrs: ['- _db: AppDbContext'], ops: ['+ RegisterDevice() → rawKey once', '+ RotateKey(deviceCode)', '+ RemoveDevice(deviceCode)', '+ QueueCommand(ScanRack|Park)'] },

        { key: 'e_dev', stereo: 'entity', name: 'Device', x: 856, y: 92, w: 280, attrs: ['+ DeviceCode / DeviceType (4)', '+ KeyHash (SHA-256) / Source', '+ StationStateJson (V029)', '+ Status: Active|Offline|Removed'], ops: [] },
        { key: 'e_cmd', stereo: 'entity', name: 'DeviceCommand', x: 1180, y: 92, w: 268, attrs: ['+ CommandType (6 types V031)', '+ MeasurementSessionId? (V030)', '+ ProtectedPayload (V031 WPA2)', '+ Status: Pending..Acked'], ops: [] },
        { key: 'e_wat', stereo: 'entity', name: 'WaterReading & DeviceImage', x: 856, y: 384, w: 280, attrs: ['+ TempC / Ph / EcMsCm / Quality', '+ ImageUri / BoxSlotId', '+ MessageId (idempotent)'], ops: [] },
        { key: 'e_cal', stereo: 'entity', name: 'DeviceCalibration & Message', x: 1180, y: 384, w: 268, attrs: ['+ Kind: scale|camera|ph|ec|tof', '+ ValidUntil (30-day check)', '+ Status: Accepted|Rejected'], ops: [] },
      ],
      rels: [
        { from: 'c_dev', to: 's_ing', kind: 'assoc', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'c_st', to: 'e_cmd', kind: 'dep', exitX: 1, exitY: 0.35, entryX: 0.5, entryY: 1, points: [[388, 436], [388, 344], [1314, 344]] },
        { from: 's_ing', to: 'e_dev', kind: 'dep', straight: true, exitX: 1, exitY: 0.4, entryX: 0, entryY: 0.5 },
        { from: 's_ing', to: 'e_wat', kind: 'dep', exitX: 1, exitY: 0.85, entryX: 0, entryY: 0.35, points: [[784, 296], [784, 434]] },
        { from: 'e_dev', to: 'e_cmd', kind: 'comp', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'e_dev', to: 'e_wat', kind: 'comp', straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 },
        { from: 'e_dev', to: 'e_cal', kind: 'comp', exitX: 0.85, exitY: 1, entryX: 0.35, entryY: 0 },
        { from: 'j_off', to: 'e_dev', kind: 'dep', exitX: 1, exitY: 0.5, entryX: 0.25, entryY: 1, points: [[820, 648], [820, 316], [926, 316]] },
      ],
    })
  );

  // === FIG 4.72: GRADING STANDARDS, CARAPACE AI & 2-LAYER QC ===
  file.addPage(
    buildClassPage({
      id: 'fig-4-72-cls-grading',
      tabName: 'Figure 4.72 - Class Grading & GradeAI',
      figNo: 'Figure 4.72',
      title: 'UML Class Diagram — Grading Standards, Carapace AI & 2-Layer QC Decisions',
      subtitle: 'Features/Grading (GradingStandardService, MeasurementSessionService, GradingService, GradeEngine, ICarapaceAi · V023)',
      classes: [
        { key: 'c_grd', stereo: 'controller', name: 'GradingController', x: 36, y: 100, w: 300, attrs: ['- _grd: GradingService', '- _ses: MeasurementSessionService', '- _std: GradingStandardService'], ops: ['+ OpenSession() / Remeasure(no)', '+ ManualValues() / ActivateRuleSet()', '+ Approve() / Hold() / ConfirmHold()', '+ Reject() / Revise(decisionNo)'] },
        { key: 's_ses', stereo: 'service', name: 'MeasurementSessionService', focal: true, x: 420, y: 100, w: 316, attrs: ['- _db: AppDbContext', '- _ai: ICarapaceAi'], ops: ['+ OpenAsync(batch, crab, station)', '+ RemeasureAsync(sessionNo, req)', '+ ProcessStationCaptureAsync()', '+ AddManualCaliperValuesAsync()'] },
        { key: 's_eng', stereo: 'service', name: 'GradeEngine & GradingService', focal: true, x: 420, y: 368, w: 316, attrs: ['- _hooks: IGradingHooks', '- _qc: QcAssignmentService'], ops: ['+ ComputeCIndex(weightG, clCm)', '+ EvaluateRules(ruleSet, values)', '+ DecideAsync(Approve|Hold|Reject)', '+ ReviseAsync() // block if Claim'] },

        { key: 'i_ai', stereo: 'interface', name: 'ICarapaceAi', x: 824, y: 100, w: 268, attrs: [], ops: ['+ InferAsync(whiteImg, redImg):', '  CarapaceAiOutput', '// Impls: HttpCarapaceAi,', '// Simulated, Unconfigured'] },
        { key: 'i_hk', stereo: 'interface', name: 'IGradingHooks', x: 824, y: 344, w: 268, attrs: [], ops: ['+ OnApprovedAsync(crabUnit)', '+ OnRevisedAsync(crabUnit)'] },

        { key: 'e_rs', stereo: 'entity', name: 'GradeRuleSet & GradeRule', x: 1152, y: 92, w: 292, attrs: ['+ Standard: T/SCFA 0014-2024', '+ RuleKind: Size|CIndex|Sensory', '+ ResultLabel: M|L|XL|SPECIAL|G1', '«trigger: locked when Active»'], ops: [] },
        { key: 'e_ms', stereo: 'entity', name: 'MeasurementSession & Value', x: 1152, y: 320, w: 292, attrs: ['+ Procedure: Station|Manual', '+ WeightRangeG ≤ 0.2g / DoorClosed', '+ Metric / Method / Value', '«trigger: values append-only»'], ops: [] },
        { key: 'e_gd', stereo: 'entity', name: 'GradeDecision & AiInference', x: 1152, y: 556, w: 292, attrs: ['+ VersionNo / IsCurrent (UNIQUE)', '+ ProposedGrade / FinalGrade', '+ SecondQcId <> HeldBy (CHECK)', '+ Status: Draft|Hold|Approved|Rej'], ops: [] },
      ],
      rels: [
        { from: 'c_grd', to: 's_ses', kind: 'assoc', straight: true, exitX: 1, exitY: 0.35, entryX: 0, entryY: 0.45 },
        { from: 'c_grd', to: 's_eng', kind: 'assoc', exitX: 1, exitY: 0.78, entryX: 0, entryY: 0.35 },
        { from: 's_ses', to: 'i_ai', kind: 'dep', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 's_eng', to: 'i_hk', kind: 'dep', straight: true, exitX: 1, exitY: 0.35, entryX: 0, entryY: 0.5 },
        { from: 's_ses', to: 's_eng', kind: 'dep', straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 },
        { from: 's_eng', to: 'e_gd', kind: 'dep', exitX: 1, exitY: 0.8, entryX: 0, entryY: 0.5, points: [[780, 512], [780, 628]] },
        { from: 'i_ai', to: 'e_ms', kind: 'dep', exitX: 0.5, exitY: 1, entryX: 0, entryY: 0.35, points: [[958, 280], [1116, 280], [1116, 384]] },
        { from: 'e_rs', to: 'e_gd', kind: 'assoc', exitX: 0.92, exitY: 1, entryX: 0.92, entryY: 0, points: [[1456, 280], [1456, 540]] },
      ],
    })
  );

  // === FIG 4.73: B2B PRE-ORDERS & TRANCHE LEDGER ===
  file.addPage(
    buildClassPage({
      id: 'fig-4-73-cls-sales',
      tabName: 'Figure 4.73 - Class B2B PreOrders',
      figNo: 'Figure 4.73',
      title: 'UML Class Diagram — B2B SKU Pre-Orders, Tranches & Concurrency Ledger',
      subtitle: 'Features/Sales (PreordersController, PreorderService, PreorderLedger, OrderNumber · V020)',
      classes: [
        { key: 'c_pre', stereo: 'controller', name: 'PreordersController', x: 36, y: 100, w: 300, attrs: ['- _svc: PreorderService'], ops: ['+ CreatePreorder(req)', '+ ListMine() / Get(orderNo)', '+ Cancel(orderNo) / UpdateTranches()', '+ GetBatchAvailability(code)'] },
        { key: 'j_exp', stereo: 'background job', name: 'PreorderHoldExpiryJob (1m)', x: 36, y: 400, w: 300, attrs: ['- _svc: PreorderHoldExpiryService'], ops: ['+ CancelOverduePendingDeposits()'] },

        { key: 's_pre', stereo: 'service', name: 'PreorderService', focal: true, x: 420, y: 100, w: 320, attrs: ['- _db: AppDbContext', '- _pay: PaymentRequestService'], ops: ['+ CreateAsync(req) // Serializable', '+ UpdateTranchesAsync(orderNo)', '+ CancelAsync(orderNo)', '- CheckRadiusAndConflict()'] },
        { key: 's_led', stereo: 'service', name: 'PreorderLedger & OrderNumber', focal: true, x: 420, y: 380, w: 320, attrs: ['- _db: AppDbContext', '- _ref: RefundService'], ops: ['+ OnBatchOpenedAsync(batchId)', '+ OnBatchCancelledAsync(batchId)', '+ OnDepositPaidAsync(orderId)'] },

        { key: 'e_so', stereo: 'entity', name: 'SalesOrder', x: 840, y: 92, w: 288, attrs: ['+ OrderNo / TraceCode (UNIQUE)', '+ OrderType: PreOrder|Invoiced|Final', '+ EstimatedValue / DepositRatePct', '+ HoldExpiresAt / Status'], ops: [] },
        { key: 'e_sol', stereo: 'entity', name: 'SalesOrderLine', x: 1172, y: 92, w: 272, attrs: ['+ OfferId / SpecId', '+ OrderMode: ByCount | ByKg', '+ OrderedCrabs / UnitPricePerKg'], ops: [] },
        { key: 'e_dt', stereo: 'entity', name: 'DeliveryTranche', x: 840, y: 384, w: 288, attrs: ['+ TrancheId / TrancheNo', '+ DueDate / Status (6 states)'], ops: [] },
        { key: 'e_dtl', stereo: 'entity', name: 'DeliveryTrancheLine', x: 1172, y: 384, w: 272, attrs: ['+ TrancheId / OrderLineId', '+ PlannedCrabs / PlannedKg'], ops: [] },
      ],
      rels: [
        { from: 'c_pre', to: 's_pre', kind: 'assoc', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'j_exp', to: 's_led', kind: 'dep', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 's_pre', to: 'e_so', kind: 'dep', straight: true, exitX: 1, exitY: 0.45, entryX: 0, entryY: 0.45 },
        { from: 's_led', to: 'e_so', kind: 'dep', exitX: 1, exitY: 0.25, entryX: 0, entryY: 0.8 },
        { from: 'e_so', to: 'e_sol', kind: 'comp', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'e_so', to: 'e_dt', kind: 'comp', straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 },
        { from: 'e_dt', to: 'e_dtl', kind: 'comp', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
      ],
    })
  );

  // === FIG 4.74: DELIVERY PART 1 — ALLOCATION, 2-WEIGH SHIPMENT & ACCEPTANCE ===
  file.addPage(
    buildClassPage({
      id: 'fig-4-74-cls-delivery-part1',
      tabName: 'Figure 4.74 - Class Delivery Part 1',
      figNo: 'Figure 4.74',
      title: 'UML Class Diagram — Delivery (Part 1): Auto-Allocation, 2-Weigh Shipment & Invoice',
      subtitle: 'Features/Delivery (AllocationService, DeliveryService, SalesLedger, DeliveryJobs · V024)',
      classes: [
        { key: 'c_del', stereo: 'controller', name: 'DeliveryControllers (Shipments)', x: 36, y: 100, w: 300, attrs: ['- _del: DeliveryService'], ops: ['+ CreateShipment(trancheId)', '+ DispatchWeigh1(shipNo)', '+ RecordReceiptWeigh2(shipNo)', '+ ConfirmOrRefuseAcceptance()'] },
        { key: 'j_del', stereo: 'background job', name: 'DeliveryJobs (1m)', x: 36, y: 400, w: 300, attrs: ['- _svc: DeliveryJobService'], ops: ['+ ForfeitOverdueBalancesAsync()', '+ CompleteOrdersAfter72hAsync()'] },

        { key: 's_alc', stereo: 'service', name: 'AllocationService', focal: true, x: 420, y: 100, w: 320, attrs: ['- _db: AppDbContext'], ops: ['+ OnApprovedAsync(crabUnit)', '+ AllocateEarliestDueDate()', '+ AllowHigherGradeSubstitution()', '// Implements IGradingHooks'] },
        { key: 's_del', stereo: 'service', name: 'DeliveryService & SalesLedger', focal: true, x: 420, y: 380, w: 320, attrs: ['- _db: AppDbContext', '- _pay: PaymentRequestService'], ops: ['+ DispatchWeigh1() / Receipt2()', '+ ConfirmAcceptance() // Invoice', '+ RefuseOrForfeitAsync()', '+ AppendRevenueLineAsync()'] },

        { key: 'e_alc', stereo: 'entity', name: 'InventoryAllocation', x: 840, y: 100, w: 288, attrs: ['+ TrancheId / CrabUnitId', '+ IsUpgradeSubstitution: bool', '+ Status: Active..Delivered'], ops: [] },
        { key: 'e_sh', stereo: 'entity', name: 'Shipment & ShipmentLine', x: 840, y: 360, w: 288, attrs: ['+ ShipmentNo / TrancheId', '+ DispatchedKg (Weigh 1)', '+ AcceptedKg (Weigh 2)', '+ Status: Scheduled..Accepted'], ops: [] },
        { key: 'e_acc', stereo: 'entity', name: 'DeliveryAcceptance & Invoice', x: 1172, y: 360, w: 276, attrs: ['+ GoodsValue / DepositApplied', '+ BalanceDue / InvoiceNo', '+ LegalSellerPartyId (P/T/A)'], ops: [] },
        { key: 'e_rev', stereo: 'entity', name: 'RevenueLine', x: 1172, y: 100, w: 276, attrs: ['+ SourceType (4 sources V024)', '+ GrossAmount / NetAmount', '«trigger: append-only»'], ops: [] },
      ],
      rels: [
        { from: 'c_del', to: 's_del', kind: 'assoc', exitX: 1, exitY: 0.72, entryX: 0, entryY: 0.35 },
        { from: 'j_del', to: 's_del', kind: 'dep', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.65 },
        { from: 's_alc', to: 'e_alc', kind: 'dep', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 's_del', to: 'e_sh', kind: 'dep', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'e_sh', to: 'e_acc', kind: 'comp', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'e_acc', to: 'e_rev', kind: 'dep', straight: true, exitX: 0.5, exitY: 0, entryX: 0.5, entryY: 1 },
      ],
    })
  );

  // === FIG 4.75: DELIVERY PART 2 — CLAIMS, DIRECT SALES, TRACE & RATINGS ===
  file.addPage(
    buildClassPage({
      id: 'fig-4-75-cls-delivery-part2',
      tabName: 'Figure 4.75 - Class Delivery Part 2',
      figNo: 'Figure 4.75',
      title: 'UML Class Diagram — Delivery (Part 2): Claims, Direct Sales, QR Trace & Ratings',
      subtitle: 'Features/Delivery (ClaimService, DirectSaleService, OrderTraceService, DirectSalePaymentHandler · V024)',
      classes: [
        { key: 'c_clm', stereo: 'controller', name: 'Claims, DirectSales & TraceCtrl', x: 36, y: 100, w: 300, attrs: ['- _clm: ClaimService', '- _ds: DirectSaleService', '- _trc: OrderTraceService'], ops: ['+ SubmitClaim() / Respond() / Decide()', '+ CreateInvoicedSale() / FinalOrder()', '+ GetPublicTrace(traceCode)', '+ SubmitOrderRating(orderNo)'] },
        { key: 's_clm', stereo: 'service', name: 'ClaimService', focal: true, x: 420, y: 92, w: 320, attrs: ['- _db: AppDbContext', '- _ref: RefundService', '- _storage: IFileStorage'], ops: ['+ SubmitClaimAsync(≤72h, photo)', '+ OperatorRespondAsync(48h SLA)', '+ EscalateOverdueAsync()', '+ AdminDecideAsync(refundAmt)'] },
        { key: 's_ds', stereo: 'service', name: 'DirectSaleService', focal: true, x: 420, y: 360, w: 320, attrs: ['- _db: AppDbContext', '- _pay: PaymentRequestService'], ops: ['+ CreateInvoicedSaleAsync()', '+ CreateFinalOfftakeOrderAsync()', '+ VerifyFloorPriceAndVote()'] },
        { key: 's_trc', stereo: 'service', name: 'OrderTraceService', x: 420, y: 584, w: 320, attrs: ['- _db: AppDbContext'], ops: ['+ GetPublicTraceAsync(code)', '+ MaskInternalCuCodes(BR-168)'] },

        { key: 'e_clm', stereo: 'entity', name: 'Claim', x: 848, y: 92, w: 296, attrs: ['+ ClaimNo / ShipmentId', '+ IssueType / EvidencePhotoUri', '+ OperatorSlaDueAt (48h)', '+ RefundAmount / Status (6 vals)'], ops: [] },
        { key: 'e_rat', stereo: 'entity', name: 'OrderRating', x: 1184, y: 92, w: 260, attrs: ['+ OrderId (UNIQUE)', '+ Stars (1..5) / Comment', '+ RatedAt'], ops: [] },
        { key: 'e_so', stereo: 'entity', name: 'SalesOrder (Invoiced / Final)', x: 848, y: 360, w: 296, attrs: ['+ OrderType: InvoicedSale|Final', '+ SaleReason: LowGrade|Surplus', '+ FloorPriceChecked / TraceCode'], ops: [] },
        { key: 'e_rev', stereo: 'entity', name: 'RevenueLine (Direct / Refund)', x: 848, y: 584, w: 296, attrs: ['+ NetAmount (after claim refund)', '«trigger: append-only»'], ops: [] },
      ],
      rels: [
        { from: 'c_clm', to: 's_clm', kind: 'assoc', straight: true, exitX: 1, exitY: 0.35, entryX: 0, entryY: 0.45 },
        { from: 'c_clm', to: 's_ds', kind: 'assoc', exitX: 1, exitY: 0.72, entryX: 0, entryY: 0.4 },
        { from: 'c_clm', to: 's_trc', kind: 'assoc', exitX: 0.5, exitY: 1, entryX: 0, entryY: 0.5, points: [[186, 636]] },
        { from: 's_clm', to: 'e_clm', kind: 'dep', straight: true, exitX: 1, exitY: 0.45, entryX: 0, entryY: 0.45 },
        { from: 's_ds', to: 'e_so', kind: 'dep', straight: true, exitX: 1, exitY: 0.45, entryX: 0, entryY: 0.45 },
        { from: 's_trc', to: 'e_so', kind: 'dep', exitX: 1, exitY: 0.25, entryX: 0, entryY: 0.85, points: [[788, 610], [788, 492]] },
        { from: 'e_so', to: 'e_rev', kind: 'dep', straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 },
        { from: 'e_clm', to: 'e_rat', kind: 'assoc', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
      ],
    })
  );

  // === FIG 4.76: SETTLEMENT ENGINE & COLLECTIVE DECISIONS ===
  file.addPage(
    buildClassPage({
      id: 'fig-4-76-cls-settlement',
      tabName: 'Figure 4.76 - Class Settlement & Votes',
      figNo: 'Figure 4.76',
      title: 'UML Class Diagram — Settlement Module, Pure SettlementEngine & Collective Votes',
      subtitle: 'CrabShare.SettlementEngine (Zero DB/ASP.NET deps) · Features/Settlement (Readiness, Review, Payout, CollectiveDecision · V025)',
      classes: [
        { key: 'c_set', stereo: 'controller', name: 'Settlements & AdminSettleCtrl', x: 36, y: 100, w: 300, attrs: ['- _set: SettlementService', '- _rev: SettlementReviewService', '- _pay: SettlementPayoutService'], ops: ['+ CheckReadiness(code)', '+ CalculateDraft() / Propose()', '+ SubmitFeedback() / Answer()', '+ Approve() / SendPayouts()'] },
        { key: 's_col', stereo: 'service', name: 'CollectiveDecisionService', focal: true, x: 36, y: 400, w: 300, attrs: ['- _db: AppDbContext'], ops: ['+ OpenDecision(EarlyLiq|Surplus)', '+ CastWeightedVote(Yes|No)', '+ CloseExpiredVotesAsync()'] },

        { key: 's_set', stereo: 'service', name: 'Settlement & ReadinessSvc', focal: true, x: 420, y: 100, w: 320, attrs: ['- _db: AppDbContext', '- _calc: SettlementCalculator'], ops: ['+ Verify6ReadinessGatesAsync()', '+ CalculateDraftAsync(code)', '+ ProposeAndReviewAsync(7d)', '+ ApproveAndReconcileZeroDiff()'] },
        { key: 'eng_c', stereo: 'pure engine · no DB', name: 'SettlementCalculator', focal: true, x: 828, y: 100, w: 300, attrs: ['// Fixed-point decimal VND', '// Stryker.NET 81.73% score'], ops: ['+ CalculateModeP(input): Result', '+ CalculateModeT(input): Margin', '+ CalculateModeA(input): Comm', '+ ApplyNegativePoolLossCap()'] },
        { key: 'eng_l', stereo: 'pure engine · no DB', name: 'LargestRemainderAllocator', x: 828, y: 368, w: 300, attrs: ['// Exact VND conservation'], ops: ['+ Allocate(poolVnd, shares[]):', '  long[] // Σ == poolVnd'] },

        { key: 'e_set', stereo: 'entity', name: 'Settlement & SettlementLine', x: 1180, y: 100, w: 268, attrs: ['+ Mode (P|T|A) / Basis', '+ RevenuePool / Fee / Loss', '+ PayoutAmountVnd', '«trigger: locked when Approved»'], ops: [] },
        { key: 'e_fb', stereo: 'entity', name: 'SettlementFeedback', x: 1180, y: 380, w: 268, attrs: ['+ InvestorPartyId / Question', '+ AdminAnswer / Status (7d)'], ops: [] },
        { key: 'e_dec', stereo: 'entity', name: 'CollectiveDecision & Vote', x: 420, y: 440, w: 320, attrs: ['+ Kind: EarlyLiq | SurplusSale', '+ EligibleCapital / Choice / Weight'], ops: [] },
      ],
      rels: [
        { from: 'c_set', to: 's_set', kind: 'assoc', straight: true, exitX: 1, exitY: 0.45, entryX: 0, entryY: 0.45 },
        { from: 's_set', to: 'eng_c', kind: 'dep', straight: true, exitX: 1, exitY: 0.45, entryX: 0, entryY: 0.45 },
        { from: 'eng_c', to: 'eng_l', kind: 'dep', straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 },
        { from: 'eng_c', to: 'e_set', kind: 'dep', straight: true, exitX: 1, exitY: 0.45, entryX: 0, entryY: 0.45 },
        { from: 'e_set', to: 'e_fb', kind: 'comp', straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 },
        { from: 's_col', to: 'e_dec', kind: 'dep', straight: true, exitX: 1, exitY: 0.55, entryX: 0, entryY: 0.5 },
      ],
    })
  );

  // === FIG 4.77: ALERTS, PORTFOLIO, ADMIN & CROSS-CUTTING INFRASTRUCTURE ===
  file.addPage(
    buildClassPage({
      id: 'fig-4-77-cls-infra',
      tabName: 'Figure 4.77 - Class Alerts Admin & Infra',
      figNo: 'Figure 4.77',
      title: 'UML Class Diagram — Alerts, Portfolio, Admin Dashboards, Audit Chain & Storage',
      subtitle: 'Features/Alerts · Features/Portfolio · Features/Admin · Common/Auditing · Common/Jobs · Infrastructure/Storage (Cloudinary)',
      classes: [
        { key: 'c_adm', stereo: 'controller', name: 'Alerts, Portfolio & AdminCtrl', x: 36, y: 100, w: 300, attrs: ['- _alt: AlertService', '- _port: PortfolioService', '- _dash: DashboardService'], ops: ['+ AcknowledgeAlert() / Resolve()', '+ GetPortfolio() / Notifications()', '+ GetDashboard(role) / CsvExport()', '+ ExportAuditLogs()'] },
        { key: 'j_rec', stereo: 'abstract base', name: 'RecurringJob (10 Hosted Jobs)', x: 36, y: 400, w: 300, attrs: ['# Interval: TimeSpan'], ops: ['+ ExecuteAsync(ct)', '# RunAsync(services, ct) {abstract}', '// FundingClose, Alert, DeviceOffline,', '// Delivery, AuditChainCheck, etc.'] },

        { key: 's_alt', stereo: 'service', name: 'Alert, Portfolio & DashboardSvc', focal: true, x: 420, y: 100, w: 320, attrs: ['- _db: AppDbContext', '- _csv: CsvExport'], ops: ['+ RaiseAlertAsync(IAlertRaiser)', '+ EscalateOverdueAlertsAsync()', '+ BuildRoleDashboardAsync()', '+ NotifyUserAsync()'] },
        { key: 's_aud', stereo: 'service', name: 'AuditLogService & Verifier', focal: true, x: 420, y: 380, w: 320, attrs: ['- _db: AppDbContext'], ops: ['+ LockAsync() // serialize chain', '+ WriteAsync(entity, action, json)', '+ VerifyChainIntegrityAsync()', '// AuditChainCheckJob every 6h'] },

        { key: 'i_fs', stereo: 'interface', name: 'IFileStorage', x: 840, y: 100, w: 280, attrs: [], ops: ['+ SaveAsync(stream, key, ct)', '+ OpenReadAsync(uri, ct)', '+ DeleteAsync(uri, ct)'] },
        { key: 'c_cld', stereo: 'adapter · live', name: 'CloudinaryFileStorage', x: 1172, y: 100, w: 272, attrs: ['- _http: HttpClient', '- _cloud / _apiSecret'], ops: ['+ UploadAuthenticated(≤10MB)', '+ SignedPrivateDownload(120s)', '// Image + Org Legal PDF'] },
        { key: 'c_loc', stereo: 'adapter', name: 'LocalFileStorage', x: 1172, y: 344, w: 272, attrs: ['- _rootPath: string'], ops: ['+ ReadLegacyRelativePaths()', '+ SaveLocalFallbackInDev()'] },
        { key: 'e_aud', stereo: 'entity', name: 'AuditLog (SHA-256 Chain)', x: 840, y: 380, w: 280, attrs: ['+ SequenceId (IDENTITY)', '+ Actor / Entity / OldJson / NewJson', '+ PrevHash → RowHash (SHA-256)', '«trigger: append-only»'], ops: [] },
      ],
      rels: [
        { from: 'c_adm', to: 's_alt', kind: 'assoc', straight: true, exitX: 1, exitY: 0.45, entryX: 0, entryY: 0.45 },
        { from: 'c_adm', to: 's_aud', kind: 'assoc', exitX: 1, exitY: 0.85, entryX: 0, entryY: 0.3 },
        { from: 'j_rec', to: 's_aud', kind: 'dep', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.65 },
        { from: 's_aud', to: 'e_aud', kind: 'dep', straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 },
        { from: 'c_cld', to: 'i_fs', kind: 'realize', straight: true, exitX: 0, exitY: 0.5, entryX: 1, entryY: 0.5 },
        { from: 'c_loc', to: 'i_fs', kind: 'realize', exitX: 0.5, exitY: 0, entryX: 0.5, entryY: 1, points: [[1308, 296], [980, 296]] },
      ],
    })
  );

  return file;
}

if (require.main === module) {
  const driveOut = path.resolve('D:/crabshare-work/CrabShare_Diagrams_v4_Drive/02_SDD_Report4/CrabShare_Class_Diagrams.drawio');
  const file = buildAllClassDiagrams();
  const errs = file.writeTo(driveOut);
  console.log(`Generated (${file.pages.length} pages): ${driveOut}`);
  if (errs.length) {
    console.error('VALIDATION ERRORS:\n' + errs.join('\n'));
    process.exit(1);
  } else {
    console.log('Geometry & bounds validation: PASSED (0 errors)');
  }
}

module.exports = { buildAllClassDiagrams };
