'use strict';
/**
 * CrabShare System Architecture, Deployment & Package Diagrams (v4.0 — Pure Monochrome · UML 2.5 · 100% English)
 * 5 trang (Report 4 — SDD §1):
 *  - Figure 4.1: Component Architecture Diagram (Left → Right: Clients/IoT → Modular Monolith API → Data & External)
 *  - Figure 4.2: Deployment Diagram (Browser/Mobile, Farm Edge Pi/ESP32, Vercel, Azure App Service/SQL, External, CI/CD)
 *  - Figure 4.3: Package Diagram — Backend (.NET 10 CrabShare.sln)
 *  - Figure 4.4: Package Diagram — Web Application (React 19 web/src)
 *  - Figure 4.5: Package Diagram — Mobile Application (Flutter 3 mobile/lib)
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

function addComp(page, key, stereo, title, subtitle, x, y, w, h, opts = {}) {
  const isFocal = opts.focal === true;
  const isSandbox = opts.status === 'sandbox';
  const isPlanned = opts.status === 'planned';
  const isDb = opts.db === true;

  const html =
    `<div style="line-height:1.28;padding:2px 6px;">` +
    (stereo
      ? `<div style="font-size:9.5px;color:${isFocal ? '#D4D4D4' : COLOR.INK_SUB};">«${escText(stereo)}»</div>`
      : '') +
    `<div style="font-size:12px;font-weight:700;color:${isFocal ? COLOR.WHITE : isPlanned ? COLOR.INK_SUB : COLOR.BLACK};">${escText(title)}</div>` +
    (subtitle
      ? `<div style="font-size:10px;color:${isFocal ? '#E5E7EB' : COLOR.INK_SUB};margin-top:2px;">${escText(subtitle)}</div>`
      : '') +
    `</div>`;

  if (isDb) {
    return page.vertex(
      html,
      styleStr({
        shape: 'cylinder3',
        whiteSpace: 'wrap',
        html: 1,
        boundedLbl: 1,
        backgroundOutline: 1,
        size: 12,
        fillColor: COLOR.GRAY_TINT,
        strokeColor: COLOR.BLACK,
        strokeWidth: 1.5,
        fontFamily: FONT_MAIN,
        align: 'center',
        verticalAlign: 'middle',
      }),
      x,
      y,
      w,
      h,
      { key }
    );
  }

  return page.vertex(
    html,
    STYLES.box({
      rounded: opts.rounded ?? 0,
      fill: isFocal ? COLOR.BLACK : isPlanned ? COLOR.PAPER_SOFT : opts.tint ? COLOR.GRAY_TINT : COLOR.WHITE,
      status: opts.status,
      focal: isFocal,
      strokeWidth: isFocal ? 2 : isPlanned ? 1.2 : 1.4,
    }),
    x,
    y,
    w,
    h,
    { key }
  );
}

/** UML Package box (tab ở góc trên trái + thân chứa danh sách module) */
function addPackage(page, key, name, items, x, y, w, h, opts = {}) {
  const isFocal = opts.focal === true;
  const bodyHtml =
    `<div style="text-align:left;padding:6px 10px;font-size:10.5px;line-height:1.5;color:${COLOR.INK_DARK};">` +
    items.map((it) => `• ${escText(it)}`).join('<br/>') +
    `</div>`;
  const st = styleStr({
    shape: 'folder',
    fontStyle: 1,
    tabWidth: Math.min(w - 24, Math.max(120, name.length * 7 + 20)),
    tabHeight: 24,
    tabPosition: 'left',
    html: 1,
    boundedLbl: 1,
    labelInHeader: 1,
    whiteSpace: 'wrap',
    fillColor: isFocal ? COLOR.GRAY_HEADER : COLOR.WHITE,
    strokeColor: COLOR.BLACK,
    strokeWidth: isFocal ? 1.6 : 1.3,
    fontFamily: FONT_MAIN,
    fontSize: 11.5,
    fontColor: COLOR.BLACK,
    align: 'left',
    verticalAlign: 'top',
    spacingLeft: 10,
    spacingTop: 4,
  });

  page.vertex(escText(name), st, x, y, w, h, { key });
  page.vertex(
    bodyHtml,
    styleStr(
      {
        html: 1,
        align: 'left',
        verticalAlign: 'top',
        whiteSpace: 'wrap',
        fillColor: 'none',
        strokeColor: 'none',
        connectable: 0,
        fontFamily: FONT_MAIN,
      },
      'text'
    ),
    0,
    28,
    w,
    h - 28,
    { key: `${key}_items`, parent: key, trackBox: false, exact: true }
  );
}

function addLink(page, src, dst, label, opts = {}) {
  const st = STYLES.edge({
    straight: opts.straight ?? false,
    dashed: opts.dashed ?? (opts.status === 'sandbox' || opts.status === 'planned'),
    status: opts.status,
    endArrow: opts.endArrow ?? 'block',
    endFill: opts.endFill ?? 1,
    endSize: 7,
    startArrow: opts.bidir ? 'block' : 'none',
    startFill: opts.bidir ? 1 : 0,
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
    offset: opts.offset ?? [0, -10],
  });
}

function buildArchitectureDiagrams() {
  const file = new DrawioFile();

  // =========================================================================
  // FIGURE 4.1 — COMPONENT ARCHITECTURE DIAGRAM (LEFT -> RIGHT)
  // =========================================================================
  {
    const p = new DiagramPage('fig-4-1-component', 'Figure 4.1 - Component Architecture', 1520, 880);
    p.addHeader(
      'Figure 4.1',
      'System Component Architecture Diagram',
      'Left → Right data flow: Clients & Field IoT → ASP.NET Core .NET 10 Modular Monolith → SQL Server V053 (39 Tables) & External Ports'
    );

    // 3 tier zones
    p.vertex('1 · CLIENTS & FIELD HARDWARE', STYLES.zone(), 24, 80, 296, 704, { key: 'z1', layer: 'zones', rawHtml: false, trackBox: false });
    p.vertex('2 · CRABSHARE BACKEND (.NET 10 MODULAR MONOLITH)', STYLES.zone({ fill: COLOR.WHITE, stroke: COLOR.BLACK, dashed: false, strokeWidth: 1.4 }), 448, 80, 560, 704, { key: 'z2', layer: 'zones', rawHtml: false, trackBox: false });
    p.vertex('3 · DATA STORES & EXTERNAL SERVICES', STYLES.zone(), 1144, 80, 352, 704, { key: 'z3', layer: 'zones', rawHtml: false, trackBox: false });

    // Tier 1: Clients & Hardware
    addComp(p, 'web', 'subsystem · SPA', 'Web Application', 'React 19 · Vite · TypeScript\nPublic, Customer, Investor, Operator, QC, Admin', 44, 124, 256, 92);
    addComp(p, 'mobile', 'subsystem · Mobile', 'Mobile Application', 'Flutter 3 · Riverpod · GoRouter\nCustomer, Investor (QR KYC), Operator, QC', 44, 276, 256, 92);
    addComp(p, 'pi', 'hardware · live', 'GradeAI Station (Pi)', 'HX711 Load Cell · White/Red LEDs · Cam\nLAN Stream (:8088) · network_status.py', 44, 444, 256, 96, { tint: true });
    addComp(p, 'esp32', 'hardware · IoT', 'ESP32 Water & Rack Cams', 'DS18B20 Temp · pH · EC (5-min ingest)\nBox / Rail IR Camera Simulator', 44, 608, 256, 92, { tint: true });

    // Tier 2: Backend internals
    addComp(p, 'api_gw', 'pipeline · security', 'API Controllers, JWT & Auth Policies', '23 Feature Modules · Live DB Status Check · 6 RBAC Roles\nX-Device-Key SHA-256 · HMAC Webhook · DataProtection', 476, 120, 504, 80, { focal: true });

    addComp(p, 'slice_core', 'vertical slices', 'Identity, Parties, Batches & Funding', 'Auth (JWT + Google OIDC) · Accounts (QR KYC)\nParties (3 Types) · Operators · Batches · Funding', 476, 232, 240, 108);
    addComp(p, 'slice_ops', 'vertical slices', 'Sourcing, Holding, IoT & Grading', 'Sourcing · Holding · Quality (SiteVisit) · Production\nEvidence · Alerts · Devices · Grading (GradeEngine)', 740, 232, 240, 108);
    addComp(p, 'slice_sales', 'vertical slices', 'B2B Pre-Orders, Delivery & Finance', 'Sales (PreOrder) · Delivery (2-Weigh, Claims, QR)\nPayments · Disbursements · Settlement · Admin', 476, 372, 240, 104);
    addComp(p, 'jobs', 'hosted services', '10 Background Recurring Jobs', 'FundingClose · PreorderExpiry · DeviceOffline\nDeliveryJob · SettlementReadiness · AlertJob · AuditChain', 740, 372, 240, 104, { tint: true });

    addComp(p, 'engine', 'pure library · no DB', 'CrabShare.SettlementEngine', 'Fixed-Point Decimal · SettlementCalculator\nLargestRemainderAllocator · Verified by PBT / Mutation', 476, 512, 240, 96, { tint: true });
    addComp(p, 'infra', 'persistence & ports', 'EF Core 10, DbUp & Integration Ports', 'AppDbContext · AuditLog Hash-Chain · IFileStorage\nIPaymentGateway · ISigning · IEkyc · ICarapaceAi', 740, 512, 240, 96);
    addComp(p, 'audit_box', 'cross-cutting', 'Append-Only Audit & Immutability Layer', 'SHA-256 PrevHash→RowHash Chain · 16 SQL Triggers (TPH)\nLocking: StandardCost, CapitalShare, RevenueLine · legacy_id', 476, 644, 504, 72, { tint: true });

    // Tier 3: Data Stores & External Services
    addComp(p, 'sql', 'database', 'SQL Server / Azure SQL', 'Migrations V001–V053\n39 tables (21 core + 18 TPH) · 16 triggers · 4 views', 1172, 116, 296, 92, { db: true });
    addComp(p, 'cloud', 'external · live', 'Cloudinary & Google OIDC', 'Authenticated Media/PDF (120s signed URL)\nGoogle ID Token Verify (GoogleTokenVerifier · V034)', 1172, 232, 296, 76, { tint: true });
    addComp(p, 'carapace', 'external · live/http', 'Carapace AI Service', 'HttpCarapaceAi (multipart White + Red)\nCL, CW, Area, EdgeBandMm · Caliper fallback', 1172, 332, 296, 76, { tint: true });
    addComp(p, 'psp', 'external · sandbox', 'Payment Service Provider', 'FakePaymentGateway (VietQR) + Real HMAC Webhook', 1172, 432, 296, 68, { status: 'sandbox' });
    addComp(p, 'sign', 'external · sandbox', 'Viettel Digital Signature', 'FakeSigningService · Sequential Operator → Investor', 1172, 524, 296, 68, { status: 'sandbox' });
    addComp(p, 'ekyc', 'external · sandbox', 'eKYC & Bank Matcher', 'FakeEkycProvider · Ephemeral ID/Selfie Stream', 1172, 616, 296, 68, { status: 'sandbox' });
    addComp(p, 'yolo', 'planned · ML', 'ONNX Box Crab Detector', 'NoopCrabDetector on main (YOLO → ONNX)', 1172, 704, 296, 60, { status: 'planned' });

    // Left -> Center links
    addLink(p, 'web', 'api_gw', 'HTTPS JSON · JWT', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.45 });
    addLink(p, 'mobile', 'api_gw', 'HTTPS JSON · JWT', { exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.85, points: [[376, 322], [376, 188]] });
    addLink(p, 'pi', 'slice_ops', 'X-Device-Key · Poll/Ingest', { exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5, points: [[396, 492], [396, 356], [724, 356], [724, 286]] });
    addLink(p, 'esp32', 'slice_ops', 'X-Device-Key · Telemetry', { exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.85, points: [[416, 654], [416, 364], [730, 364], [730, 324]] });

    // Internal Backend links (vertical crisp flow)
    addLink(p, 'api_gw', 'slice_core', '', { straight: true, exitX: 0.25, exitY: 1, entryX: 0.5, entryY: 0 });
    addLink(p, 'api_gw', 'slice_ops', '', { straight: true, exitX: 0.75, exitY: 1, entryX: 0.5, entryY: 0 });
    addLink(p, 'slice_core', 'slice_sales', '', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });
    addLink(p, 'slice_ops', 'jobs', '', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });
    addLink(p, 'slice_sales', 'engine', 'in-process', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });
    addLink(p, 'jobs', 'infra', '', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });
    addLink(p, 'engine', 'audit_box', '', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.25, entryY: 0 });
    addLink(p, 'infra', 'audit_box', '', { straight: true, exitX: 0.5, exitY: 1, entryX: 0.75, entryY: 0 });

    // Center -> Right links (fan out cleanly from infra & z2 right boundary)
    addLink(p, 'infra', 'sql', 'TDS 1433 · TLS', { exitX: 1, exitY: 0.12, entryX: 0, entryY: 0.5, points: [[1040, 524], [1040, 162]] });
    addLink(p, 'infra', 'cloud', 'HTTPS Auth', { exitX: 1, exitY: 0.28, entryX: 0, entryY: 0.5, points: [[1056, 540], [1056, 270]] });
    addLink(p, 'infra', 'carapace', 'Multipart HTTP', { exitX: 1, exitY: 0.44, entryX: 0, entryY: 0.5, points: [[1072, 556], [1072, 370]] });
    addLink(p, 'infra', 'psp', 'REST + Webhook', { status: 'sandbox', bidir: true, exitX: 1, exitY: 0.58, entryX: 0, entryY: 0.5, points: [[1088, 568], [1088, 466]] });
    addLink(p, 'infra', 'sign', 'PDF Sign', { status: 'sandbox', exitX: 1, exitY: 0.72, entryX: 0, entryY: 0.5, points: [[1088, 580], [1088, 558]] });
    addLink(p, 'infra', 'ekyc', 'Stream OCR', { status: 'sandbox', exitX: 1, exitY: 0.85, entryX: 0, entryY: 0.5, points: [[1064, 594], [1064, 650]] });
    addLink(p, 'infra', 'yolo', 'in-process', { status: 'planned', exitX: 1, exitY: 0.96, entryX: 0, entryY: 0.5, points: [[1044, 604], [1044, 734]] });

    p.addBottomChrome(
      `<b>Architecture Style:</b> Modular Monolith with Vertical Slices (<code>Features/*</code>) and a pure, DB-free <code>CrabShare.SettlementEngine</code>. ` +
        `Old <code>/api/ingest/v1</code> route was replaced by <code>/api/devices/ingest/*</code> (V022–V031).`
    );
    file.addPage(p);
  }

  // =========================================================================
  // FIGURE 4.2 — DEPLOYMENT DIAGRAM (ENVIRONMENTS, EDGE HARDWARE & CI/CD)
  // =========================================================================
  {
    const p = new DiagramPage('fig-4-2-deployment', 'Figure 4.2 - Deployment Diagram', 1480, 860);
    p.addHeader(
      'Figure 4.2',
      'Deployment Diagram — Cloud Production, Farm Edge & CI/CD',
      'Physical topology: Vercel SPA · Azure App Service (.NET 10) · Azure SQL Managed Identity · Raspberry Pi / ESP32 Edge · GitHub Actions'
    );

    // 5 deployment zones
    p.vertex('USER DEVICES (PUBLIC INTERNET)', STYLES.zone(), 24, 80, 320, 260, { key: 'z_user', layer: 'zones', rawHtml: false, trackBox: false });
    p.vertex('FARM EDGE ZONE (LOCAL LAN / WI-FI)', STYLES.zone(), 24, 360, 320, 264, { key: 'z_farm', layer: 'zones', rawHtml: false, trackBox: false });
    p.vertex('CLOUD HOSTING — VERCEL & AZURE', STYLES.zone({ fill: COLOR.WHITE, stroke: COLOR.BLACK, dashed: false, strokeWidth: 1.4 }), 424, 80, 624, 544, { key: 'z_cloud', layer: 'zones', rawHtml: false, trackBox: false });
    p.vertex('EXTERNAL CLOUD APIS', STYLES.zone(), 1128, 80, 328, 544, { key: 'z_ext', layer: 'zones', rawHtml: false, trackBox: false });
    p.vertex('CI / CD PIPELINE (GITHUB ACTIONS)', STYLES.zone({ fill: COLOR.GRAY_TINT }), 24, 644, 1432, 120, { key: 'z_ci', layer: 'zones', rawHtml: false, trackBox: false });

    // User devices
    addComp(p, 'browser', 'device', 'Desktop / Mobile Browser', 'HTTPS · SPA + QR KYC Display', 48, 120, 272, 76);
    addComp(p, 'phone', 'device', 'Android / iOS Smartphone', 'CrabShare Flutter App\nCamera eKYC · Live Evidence · QR', 48, 224, 272, 92);

    // Farm Edge
    addComp(p, 'pi_node', 'edge node · Linux ARM', 'Raspberry Pi — GradeAI Station', 'GradeAI App 1.2 + network_status.py\nLoad Cell HX711 · Pi Cam · White/Red LED\nLocal MJPEG :8088 · Outbound HTTPS Poll', 48, 400, 272, 112, { tint: true });
    addComp(p, 'esp_node', 'edge node · MCU', 'ESP32 Water Sensor Node', 'DS18B20 · pH · EC Probes (Wi-Fi)\nPOST /api/devices/ingest/water-readings', 48, 532, 272, 72, { tint: true });

    // Cloud Hosting (Vercel + Azure)
    addComp(p, 'vercel', 'CDN / Static Edge', 'Vercel Hosting', 'Artifact: web/dist (React 19 SPA)\nTLS 1.3 · SPA Fallback Rewrites', 456, 124, 560, 84);
    addComp(p, 'app_svc', 'PaaS · Linux Container', 'Azure App Service (.NET 10)', 'Artifact: CrabShare.Api.dll + SettlementEngine.dll\nDbUp V001–V053 Auto-Migrate · 10 Hosted Jobs\nASP.NET DataProtection Keys · Google OIDC · Swagger', 456, 256, 560, 128, { focal: true });
    addComp(p, 'az_sql', 'Managed Database', 'Azure SQL Database', 'Schema V001–V053 (39 tables · 16 triggers · 4 views)\nAuth: Azure Managed Identity (TLS 1.2+)', 456, 444, 268, 120, { db: true });
    addComp(p, 'docker_loc', 'Optional Self-Host', 'Docker Compose + Caddy', 'deploy/compose.yml + Caddyfile\nLocal / Staging TLS Reverse Proxy', 756, 456, 260, 100, { status: 'sandbox' });

    // External Cloud APIs
    addComp(p, 'ext_cloud', 'SaaS · live', 'Cloudinary & Google OIDC', 'api.cloudinary.com (Authenticated Media/PDF)\naccounts.google.com (OIDC ID Token Verify)', 1152, 128, 280, 84, { tint: true });
    addComp(p, 'ext_ai', 'HTTP · configurable', 'Carapace AI Inference Host', 'Grading:Ai:Mode = Http | Simulated | None\nPOST multipart White + Red (20s timeout)', 1152, 248, 280, 92, { tint: true });
    addComp(p, 'ext_pay', 'Sandbox / External', 'Payment, Viettel Sign & eKYC', 'VietQR + Signed Webhook (HMAC-SHA256)\nSequential Signing · Ephemeral eKYC', 1152, 376, 280, 96, { status: 'sandbox' });
    addComp(p, 'ext_gh', 'Registry / Repo', 'GitHub Repository (develop/main)', 'Branch Protection · PR Reviews\nSecret Scanning & Env Vars', 1152, 504, 280, 84);

    // CI/CD bar
    addComp(p, 'ci_be', 'workflow', 'Backend CI & Research Tests', 'dotnet test (xUnit, FsCheck PBT, Stryker)', 48, 684, 304, 60);
    addComp(p, 'ci_fe', 'workflow', 'Web & Mobile CI', 'Vite build · Playwright E2E · Flutter analyze', 404, 684, 304, 60);
    addComp(p, 'ci_chk', 'workflow', 'Cloudinary & Smoke Checks', 'check-cloudinary.yml · deploy/smoke.py', 760, 684, 304, 60);
    addComp(p, 'ci_dep', 'CD deploy', 'Automated Release', 'Deploy Web → Vercel · API → Azure App Svc', 1116, 684, 316, 60, { tint: true });

    // Connections
    addLink(p, 'browser', 'vercel', 'HTTPS 443', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.45 });
    addLink(p, 'browser', 'app_svc', 'REST HTTPS', { exitX: 1, exitY: 0.85, entryX: 0, entryY: 0.2, points: [[384, 184], [384, 282]] });
    addLink(p, 'phone', 'app_svc', 'REST HTTPS · JWT', { exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.45, points: [[372, 270], [372, 314]] });
    addLink(p, 'pi_node', 'app_svc', 'HTTPS · X-Device-Key', { exitX: 1, exitY: 0.4, entryX: 0, entryY: 0.72, points: [[384, 444], [384, 348]] });
    addLink(p, 'esp_node', 'app_svc', 'HTTPS · X-Device-Key', { exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.88, points: [[400, 568], [400, 368]] });
    addLink(p, 'app_svc', 'az_sql', 'TDS 1433 · Managed ID', { straight: true, exitX: 0.25, exitY: 1, entryX: 0.5, entryY: 0 });
    addLink(p, 'app_svc', 'ext_cloud', 'HTTPS', { exitX: 1, exitY: 0.25, entryX: 0, entryY: 0.5, points: [[1076, 288], [1076, 170]] });
    addLink(p, 'app_svc', 'ext_ai', 'HTTP', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addLink(p, 'app_svc', 'ext_pay', 'HTTPS / Webhook', { status: 'sandbox', bidir: true, exitX: 1, exitY: 0.78, entryX: 0, entryY: 0.5, points: [[1076, 356], [1076, 424]] });
    addLink(p, 'ci_be', 'ci_fe', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addLink(p, 'ci_fe', 'ci_chk', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addLink(p, 'ci_chk', 'ci_dep', '', { straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });

    p.addBottomChrome(
      `<b>Deployment Notes:</b> Live demo runs on <b>Vercel + Azure App Service + Azure SQL + Cloudinary</b>. ` +
        `Operator browser accesses Pi LAN camera directly on local network (<code>192.168.137.2:8088</code>) while control commands relay securely through Azure API.`
    );
    file.addPage(p);
  }

  // =========================================================================
  // FIGURE 4.3 — PACKAGE DIAGRAM: BACKEND (CrabShare.sln)
  // =========================================================================
  {
    const p = new DiagramPage('fig-4-3-pkg-backend', 'Figure 4.3 - Package Diagram Backend', 1480, 840);
    p.addHeader(
      'Figure 4.3',
      'Package Diagram — Backend Solution (CrabShare.sln)',
      'ASP.NET Core .NET 10 Modular Monolith · 23 Feature Vertical Slices · Pure SettlementEngine · Research Verification Tests'
    );

    addPackage(p, 'common', 'CrabShare.Api :: Common', [
      'Auth/ (Roles.cs, Policies, JWT live check)',
      'Auditing/ (IAuditLog, AuditChainCheckJob)',
      'Errors/ (ProblemDetails, ApiException)',
      'Jobs/ (RecurringJob base, TimeProvider)',
      'FeatureRegistry & LegalNames.cs',
    ], 36, 92, 344, 180);

    addPackage(p, 'f_core', 'Features :: Core & Funding (8)', [
      'Auth (+ GoogleTokenVerifier · V034)',
      'Accounts (+ KycHandoffService · V033)',
      'Parties (3 Types V035 · PartyDoc · Params)',
      'Operators · Boxes · Batches (P/T/A)',
      'Funding (+ FundingCloseJob)',
      'Contracts (CT-2026-02, PdfRenderer)',
    ], 428, 92, 344, 180, { focal: true });

    addPackage(p, 'f_ops', 'Features :: Ops, IoT & Grading (7)', [
      'Sourcing (PO, SupplyLot, GoodsReceipt)',
      'Holding (BoxAssignment, BatchProgress)',
      'Quality (SiteVisitService, GPS ≤2km)',
      'Production (CareLogs, Thresholds, Timeline)',
      'Evidence · Alerts',
      'Devices (Ingest, StationRuntime/Control/Wifi)',
      'Grading (GradeEngine, Standards, Decisions)',
    ], 812, 92, 344, 196, { focal: true });

    addPackage(p, 'f_sales', 'Features :: Sales, Finance & Admin (8)', [
      'Sales (PreOrder by Spec & Tranches)',
      'Delivery (Allocation, 2-Weigh Shipment)',
      'Delivery (Claims, DirectSales, OrderTrace)',
      'Payments (Webhook HMAC, Disbursements)',
      'Settlement (+ CollectiveDecisionService)',
      'Portfolio · Admin (Dashboards, Audit) · Health',
    ], 1192, 92, 260, 196, { focal: true });

    addPackage(p, 'infra', 'CrabShare.Api :: Infrastructure', [
      'Persistence/ (AppDbContext + EF Core TPH *Record)',
      'Storage/ (CloudinaryFileStorage, Local)',
      'Payments/ (FakePaymentGateway)',
      'Signing/ (FakeSigningService)',
      'Ekyc/ (FakeEkycProvider, BankNameMatcher)',
      'Detection/ (NoopCrabDetector)',
      'Security/ (PayoutAccountProtection)',
    ], 428, 356, 368, 200);

    addPackage(p, 'engine', 'CrabShare.SettlementEngine (Pure Library)', [
      'Zero EF Core / ASP.NET dependencies',
      'SettlementCalculator (Modes P / T / A)',
      'LargestRemainderAllocator (exact VND)',
      'Negative-pool loss cap & remuneration tiers',
    ], 864, 356, 368, 152, { focal: true });

    addPackage(p, 'db', 'database/ (DbUp SQL Migrations)', [
      'migrations/V001..V053 (39 tables · 16 triggers · 4 views)',
      'V035–V053: 21 core + 18 TPH *_record tables',
      'reference/ (CT-2026-01/02) · rollback/ (pre-V036)',
    ], 36, 356, 344, 152);

    addPackage(p, 'tests', 'CrabShare.Api.Tests & Research Suites', [
      'Unit & Integration Tests (Br15/*, Features)',
      'FsCheck Property-Based & Metamorphic Tests',
      'Model-Based State Machine Tests (Batch/Order)',
      'Stryker.NET Mutation Testing Config',
    ], 428, 608, 804, 128);

    // Dependency arrows (dashed open arrow = UML «use» / dependency)
    const dep = { dashed: true, endArrow: 'open', endFill: 0 };
    addLink(p, 'f_core', 'common', '«use»', { ...dep, straight: true, exitX: 0, exitY: 0.5, entryX: 1, entryY: 0.5 });
    addLink(p, 'f_ops', 'f_core', '«use»', { ...dep, straight: true, exitX: 0, exitY: 0.45, entryX: 1, entryY: 0.45 });
    addLink(p, 'f_sales', 'f_ops', '«use»', { ...dep, straight: true, exitX: 0, exitY: 0.45, entryX: 1, entryY: 0.45 });
    addLink(p, 'f_core', 'infra', '«use»', { ...dep, straight: true, exitX: 0.5, exitY: 1, entryX: 0.45, entryY: 0 });
    addLink(p, 'f_ops', 'infra', '«use»', { ...dep, exitX: 0.25, exitY: 1, entryX: 0.85, entryY: 0, points: [[898, 320], [740, 320]] });
    addLink(p, 'f_sales', 'engine', '«use»', { ...dep, exitX: 0.35, exitY: 1, entryX: 0.8, entryY: 0, points: [[1284, 320], [1158, 320]] });
    addLink(p, 'infra', 'db', 'DbUp V001–V053', { ...dep, straight: true, exitX: 0, exitY: 0.42, entryX: 1, entryY: 0.55 });
    addLink(p, 'tests', 'infra', 'tests', { ...dep, straight: true, exitX: 0.25, exitY: 0, entryX: 0.5, entryY: 1 });
    addLink(p, 'tests', 'engine', 'PBT / Mutation', { ...dep, straight: true, exitX: 0.78, exitY: 0, entryX: 0.5, entryY: 1 });

    p.addBottomChrome(
      `<b>Dependency Rule:</b> <code>CrabShare.SettlementEngine</code> has zero inbound framework/DB dependencies. ` +
        `All 23 feature slices share <code>Common</code> and persist through <code>Infrastructure/Persistence/AppDbContext</code>.`
    );
    file.addPage(p);
  }

  // =========================================================================
  // FIGURE 4.4 — PACKAGE DIAGRAM: WEB (web/src)
  // =========================================================================
  {
    const p = new DiagramPage('fig-4-4-pkg-web', 'Figure 4.4 - Package Diagram Web', 1440, 820);
    p.addHeader(
      'Figure 4.4',
      'Package Diagram — Web Application (web/src)',
      'React 19 · TypeScript · Vite · Role-based Feature Modules & Shared Console/Kit Layer (develop@ceb45b2)'
    );

    addPackage(p, 'app', 'web/src/app', [
      'router.tsx (Role guards & lazy routes)',
      'authStore.ts (6 roles + profile gate)',
      'index.css (Design tokens & typography)',
      'main.tsx (App bootstrap)',
    ], 48, 100, 320, 152, { focal: true });

    addPackage(p, 'pub', 'features/landing, public, auth, accounts', [
      'landing/ (Landing v2, Batches, Farms, Wholesale)',
      'public/ (Explore, GradingStandard, Trace, TermsPage)',
      'auth/ (Login, Register, GoogleSignIn, TermsDialog, Setup)',
      'accounts/ (KycVerification + QR Handoff, kycApi)',
    ], 436, 100, 444, 152);

    addPackage(p, 'cust_inv', 'features/customer & features/investor', [
      'customer/ (MyOrders, PreorderBuilder, Tranches)',
      'customer/ (OrderDetail 4-tab, Deliveries, Sites)',
      'investor/ (Overview, Contribute 5-step parallel)',
      'investor/ (Portfolio 5-tab, Decisions, Contracts)',
    ], 944, 100, 444, 152);

    addPackage(p, 'oper', 'features/operator (+ devices/ GradeAI)', [
      'OperatorDashboard · Registration · Partners · Staff',
      'batch/BatchWorkspace.tsx (10 dynamic tabs)',
      'devices/ (GradeAiOpenSession, StationStart/Wifi)',
      'devices/ (StationRuntime, Connection, Live LAN Cam)',
      'sales/ (Preorders, Shipments, Claims, Disburse)',
    ], 48, 324, 444, 180, { focal: true });

    addPackage(p, 'qc_adm', 'features/qc & features/admin', [
      'qc/ (QcTasks, Incoming, GradingBatch, SiteVisit)',
      'admin/ (Parties, Operators, Users/KYC, QC Pool)',
      'admin/ (AdminBatchReview 6-tab, Parameters, Audit)',
      'admin/quality/ (RuleSets, Devices, EvidenceQueue)',
      'admin/finance/ (Tranches, Finance, Settlements)',
    ], 556, 324, 444, 180, { focal: true });

    addPackage(p, 'shared', 'web/src/shared', [
      'api/ (Fetch client, JWT refresh, ProblemDetails)',
      'ui/console/ (ConsoleLayout, nav.ts, status.ts, v15.css)',
      'ui/kit/ (Reusable buttons, tables, dialogs)',
      'payments/ (VietQR renderer) · settlement/ (Statement)',
    ], 48, 568, 952, 148);

    addPackage(p, 'e2e', 'web/tests (Playwright E2E)', [
      'landing, auth, admin-party-verification',
      'investor-ux, batch-review, evidence-review',
      'gradeai-* (batch, connection, grading, completion)',
    ], 1064, 324, 324, 392);

    const dep = { dashed: true, endArrow: 'open', endFill: 0 };
    addLink(p, 'app', 'pub', 'routes', { ...dep, straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addLink(p, 'pub', 'cust_inv', '', { ...dep, straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addLink(p, 'app', 'oper', 'routes', { ...dep, straight: true, exitX: 0.5, exitY: 1, entryX: 0.35, entryY: 0 });
    addLink(p, 'app', 'qc_adm', 'routes', { ...dep, exitX: 0.85, exitY: 1, entryX: 0.35, entryY: 0, points: [[320, 288], [712, 288]] });
    addLink(p, 'oper', 'shared', '«use»', { ...dep, straight: true, exitX: 0.5, exitY: 1, entryX: 0.25, entryY: 0 });
    addLink(p, 'qc_adm', 'shared', '«use»', { ...dep, straight: true, exitX: 0.5, exitY: 1, entryX: 0.78, entryY: 0 });
    addLink(p, 'e2e', 'qc_adm', 'E2E tests', { ...dep, straight: true, exitX: 0, exitY: 0.25, entryX: 1, entryY: 0.5 });

    p.addBottomChrome(
      `<b>Frontend Architecture:</b> Feature-sliced folders inside <code>web/src/features/*</code> consume shared API/UI primitives from <code>web/src/shared/*</code>. Zero cross-role feature coupling.`
    );
    file.addPage(p);
  }

  // =========================================================================
  // FIGURE 4.5 — PACKAGE DIAGRAM: MOBILE (mobile/lib)
  // =========================================================================
  {
    const p = new DiagramPage('fig-4-5-pkg-mobile', 'Figure 4.5 - Package Diagram Mobile', 1420, 780);
    p.addHeader(
      'Figure 4.5',
      'Package Diagram — Mobile Application (mobile/lib)',
      'Flutter 3 · Riverpod · GoRouter StatefulShellRoute · 4 Role Shells + Camera eKYC / Live Evidence / QR Scanner'
    );

    addPackage(p, 'm_app', 'mobile/lib/app', [
      'router.dart & routes.dart (GoRouter 4 shells)',
      'app_theme.dart (Bricolage Grotesque theme)',
      'Deep link handler: crabshare://app/i/kyc?ref=...',
    ], 48, 100, 392, 140, { focal: true });

    addPackage(p, 'm_core', 'mobile/lib/core', [
      'HTTP API client (Bearer JWT + error mapping)',
      'Auth state & multi-role shell switcher',
      'Camera capture (gallery blocked for proofs)',
      'GPS location + QR scanner utilities',
    ], 512, 100, 424, 140);

    addPackage(p, 'm_shared', 'features/onboarding, auth, trace, account', [
      'OnboardingPage · LoginPage (+ demo switcher)',
      'ScanPage (FAB) · TraceResultPage (/trace/:code)',
      'BatchDetailPage · PayoutAccountPage · AccountPage',
    ], 992, 100, 380, 140);

    addPackage(p, 'm_cust', 'features/customer (/c/*)', [
      'CustomerOrdersPage · CustomerBatchesPage',
      'CustomerDeliveriesPage · CustomerOrderPage',
      'ClaimFormPage (live camera) · ClaimDetailPage',
    ], 48, 336, 308, 168);

    addPackage(p, 'm_inv', 'features/investor (/i/*)', [
      'InvestorHomePage · BatchExplorePage',
      'KycPage + kyc_camera.dart (QR Handoff)',
      'PortfolioDetailPage (5 pill tabs)',
      'ContractsPage · VotesPage · SettlementsPage',
    ], 388, 336, 316, 168, { focal: true });

    addPackage(p, 'm_op', 'features/operator (/o/*)', [
      'OperatorTodayPage · OperatorBatchesPage',
      'OperatorBatchPage (BoxTile, CrabSheet)',
      'MeasurePage (GradeAI / manual caliper)',
      'CapturePage (live proof) · ShipmentPage · Logs',
    ], 736, 336, 316, 168, { focal: true });

    addPackage(p, 'm_qc', 'features/qc (/q/*)', [
      'QcTasksPage · IncomingList/ReceiptPage',
      'GradingListPage · GradingBatchPage',
      'SiteVisitsPage · SiteVisitReportPage (GPS)',
    ], 1084, 336, 288, 168, { focal: true });

    addPackage(p, 'm_plat', 'Platform Channels & Native Plugins', [
      'CameraX / AVFoundation (no gallery picker)',
      'Geolocator (GPS ≤2,000m site visit check)',
      'Mobile Scanner (QR) · Secure Token Storage',
    ], 48, 568, 1324, 108);

    const dep = { dashed: true, endArrow: 'open', endFill: 0 };
    addLink(p, 'm_app', 'm_core', '«use»', { ...dep, straight: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
    addLink(p, 'm_app', 'm_cust', 'routes', { ...dep, exitX: 0.2, exitY: 1, entryX: 0.5, entryY: 0, points: [[126, 288], [202, 288]] });
    addLink(p, 'm_app', 'm_inv', 'routes', { ...dep, exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0, points: [[244, 288], [546, 288]] });
    addLink(p, 'm_app', 'm_op', 'routes', { ...dep, exitX: 0.75, exitY: 1, entryX: 0.5, entryY: 0, points: [[342, 288], [894, 288]] });
    addLink(p, 'm_app', 'm_qc', 'routes', { ...dep, exitX: 0.92, exitY: 1, entryX: 0.5, entryY: 0, points: [[408, 288], [1228, 288]] });
    addLink(p, 'm_cust', 'm_plat', 'camera / QR', { ...dep, straight: true, exitX: 0.5, exitY: 1, entryX: 0.12, entryY: 0 });
    addLink(p, 'm_inv', 'm_plat', 'camera eKYC', { ...dep, straight: true, exitX: 0.5, exitY: 1, entryX: 0.38, entryY: 0 });
    addLink(p, 'm_op', 'm_plat', 'live proof / GPS', { ...dep, straight: true, exitX: 0.5, exitY: 1, entryX: 0.64, entryY: 0 });
    addLink(p, 'm_qc', 'm_plat', 'site visit GPS', { ...dep, straight: true, exitX: 0.5, exitY: 1, entryX: 0.89, entryY: 0 });

    p.addBottomChrome(
      `<b>Mobile Separation:</b> Business logic is isolated in Riverpod providers &amp; API services outside UI widgets. ` +
        `<code>PlatformAdmin</code> and <code>EvidenceReviewer</code> are excluded from mobile (routed to <code>UnsupportedRolePage</code>).`
    );
    file.addPage(p);
  }

  return file;
}

if (require.main === module) {
  const driveOut = path.resolve('D:/crabshare-work/CrabShare_Diagrams_v4_Drive/02_SDD_Report4/CrabShare_Architecture_Deployment_Package.drawio');
  const file = buildArchitectureDiagrams();
  const errs = file.writeTo(driveOut);
  console.log(`Generated (${file.pages.length} pages): ${driveOut}`);
  if (errs.length) {
    console.error('VALIDATION ERRORS:\n' + errs.join('\n'));
    process.exit(1);
  } else {
    console.log('Geometry & bounds validation: PASSED (0 errors)');
  }
}

module.exports = { buildArchitectureDiagrams };
