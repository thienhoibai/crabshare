'use strict';
/**
 * CrabShare Testing & Research Diagrams (v4.1 — Pure Monochrome · 100% English)
 * Output: D:\crabshare-work\CrabShare_Diagrams_v4_Drive\03_Testing_Research_Report5_7\CrabShare_Testing_Research_Architecture.drawio
 *  - Figure 5.1 : Risk-Based Test Strategy Pyramid & Verification Pipeline (Report 5 — Test Documentation)
 *  - Figure 5.2 : Settlement Verification Research Methodology (RQ1-RQ3, H1 — Report 7 / Final Defense)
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

function panel(page, key, title, lines, x, y, w, h, opts = {}) {
  const isFocal = opts.focal === true;
  const isTint = opts.tint === true;
  const isDashed = opts.dashed === true;
  const badge = opts.badge
    ? `<div style="font-size:8.8px;font-weight:700;letter-spacing:0.4px;color:${isFocal ? '#D4D4D4' : COLOR.INK_MUTED};margin-bottom:2px;">${escText(opts.badge)}</div>`
    : '';
  const body = lines.length
    ? `<div style="font-size:${opts.bodySize ?? 9.5}px;color:${isFocal ? '#E5E7EB' : COLOR.INK_SUB};margin-top:4px;line-height:1.32;">${lines.map(escText).join('<br/>')}</div>`
    : '';
  return page.vertex(
    `<div style="line-height:1.25;">${badge}<div style="font-size:${opts.titleSize ?? 11.5}px;font-weight:700;color:${isFocal ? COLOR.WHITE : COLOR.BLACK};">${escText(title)}</div>${body}</div>`,
    styleStr({
      rounded: 1,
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
      spacing: 8,
      spacingLeft: opts.align === 'left' ? 12 : 8,
    }),
    x,
    y,
    w,
    h,
    { key }
  );
}

function buildTestingAndResearch() {
  const file = new DrawioFile();

  // =========================================================================
  // FIGURE 5.1 — RISK-BASED TEST STRATEGY PYRAMID & VERIFICATION PIPELINE
  // =========================================================================
  {
    const p = new DiagramPage('fig-5-1-test-pyramid', 'Figure 5.1 - Test Strategy Pyramid & Pipeline', 1520, 900);
    p.addHeader(
      'Figure 5.1',
      'Risk-Based Test Strategy Pyramid & Verification Pipeline (Report 5)',
      'Multi-tier QA strategy aligned with SEP490_FA26SE229_R5_Test Documentation, CS-67 Stryker Mutation Report, CS-83 Plan & CS-88/CS-92 Validation'
    );

    p.vertex('1. FOUR-TIER RISK-BASED TEST PYRAMID (Stepped Width = Test Volume & Execution Speed)', STYLES.zone(), 24, 84, 876, 720, { key: 'zPyr', layer: 'zones', rawHtml: false, trackBox: false });
    p.vertex('2. QUALITY GATES, TOOLS & RISK FOCUS MATRIX', STYLES.zone(), 928, 84, 568, 720, { key: 'zGate', layer: 'zones', rawHtml: false, trackBox: false });

    // 4 stepped pyramid tiers (centered at x = 462)
    panel(
      p,
      't4',
      'TIER 4 — Acceptance Testing (CS-92)',
      [
        'Azure API Server Smoke (Python unittest + admin_smoke.cjs · 36 checks)',
        'Two-Phone Android Field Checks (Live Camera, GPS, QR KYC & Tag Trace)',
      ],
      242,
      132,
      440,
      112,
      { badge: 'END-TO-END RELEASE ACCEPTANCE', tint: true }
    );

    panel(
      p,
      't3',
      'TIER 3 — System, UI, Load & Security Testing',
      [
        '81 System & Integration Cases (CS-83 · WF-01..WF-07 + Auth + Audit)',
        'Playwright Web E2E (@playwright/test) · Flutter Widget/Flow Tests',
        'CrabShare.Load (50 Concurrent Checkouts → 0 Oversold) · 32 Security Role Tests (CS-88)',
      ],
      162,
      276,
      600,
      136,
      { badge: 'FULL-STACK & NON-FUNCTIONAL VERIFICATION' }
    );

    panel(
      p,
      't2',
      'TIER 2 — Database-Backed Integration Testing',
      [
        '739 Passing xUnit Backend Tests (ASP.NET WebApplicationFactory + GoogleAuth + TPH DB Tests)',
        'Isolated SQL Server LocalDB built cleanly from Migrations V001–V053 (39 Tables · 16 Triggers · 4 Views)',
        'Verified 37,731-row TPH migration across 41 test DBs (58 FK kinds) + Serializable UPDLOCK & Webhooks',
      ],
      96,
      444,
      732,
      144,
      { badge: 'REAL SQL SERVER & CONCURRENCY LAYER', tint: true }
    );

    panel(
      p,
      't1',
      'TIER 1 — Unit, Property-Based & Mutation Testing (Financial Core)',
      [
        '389 Passing Fast Unit Tests (37 CrabShare.SettlementEngine.Tests + 352 Non-DB API Tests)',
        'FsCheck Property-Based Testing (Financial Invariants: Zero-Diff Pool, Loss Cap, Permutation Invariance)',
        'Stryker.NET 5.0.0 Mutation Testing on SettlementEngine: 81.73% Mutation Score (85/104 killed/timeout · baseline 63.46%)',
      ],
      44,
      620,
      836,
      160,
      { badge: 'FASTEST · DEEPEST FINANCIAL RISK SHIELD', focal: true }
    );

    // Upward progression arrows inside pyramid
    p.edge('t1', 't2', STYLES.edge({ bold: true, exitX: 0.5, exitY: 0, entryX: 0.5, entryY: 1 }));
    p.edge('t2', 't3', STYLES.edge({ bold: true, exitX: 0.5, exitY: 0, entryX: 0.5, entryY: 1 }));
    p.edge('t3', 't4', STYLES.edge({ bold: true, exitX: 0.5, exitY: 0, entryX: 0.5, entryY: 1 }));

    // Right Column: Quality Gates & Risk Focus
    panel(
      p,
      'g_risk',
      'Risk-Based Testing Priority',
      [
        '1. Financial Risk (Highest): SettlementEngine, Loss Cap, Largest-Remainder VND,',
        '   PaymentApplication cap & Escrow Zero-Diff → Unit + PBT + Stryker ≥ 80%',
        '2. Concurrency Risk: 50 parallel Pre-Orders / Contributions → Serializable UPDLOCK',
        '3. Integrity & Security Risk: 16 SQL Triggers (TPH), SHA-256 Audit Chain, 6 RBAC Roles',
        '4. Hardware / AI Risk: GradeAI ±0.5g scale, CL ≤2% error, 30-day cal gate',
      ],
      952,
      132,
      520,
      168,
      { align: 'left', bodySize: 9.2 }
    );

    panel(
      p,
      'g_ci',
      'Automated Toolchain & CI/CD Gates',
      [
        'Backend Unit/Int: xUnit 2.9.3 · .NET 10 SDK · coverlet.collector 6.0.4',
        'Formal / Mutation: FsCheck.Xunit 3.4.0 · Stryker.NET 5.0.0',
        'Web & Mobile UI: Playwright ^1.64.0 · flutter test · Android physical devices',
        'Load & Acceptance: CrabShare.Load · tools/acceptance (Python 3 + Node)',
        'Sandbox Isolation: FakeEkyc, FakeSigning (Viettel), Sandbox VietQR Webhook',
      ],
      952,
      332,
      520,
      164,
      { align: 'left', tint: true, bodySize: 9.2 }
    );

    panel(
      p,
      'g_exit',
      'Release Exit Criteria (Defense Ready)',
      [
        '✓ 100% Unit & Non-DB API tests green (0 failures)',
        '✓ SettlementEngine Mutation Score ≥ 80% (Achieved: 81.73%)',
        '✓ 0 Oversold kg under 50 concurrent pre-orders (CrabShare.Load)',
        '✓ 100% Role-Matrix & Security checks pass (0 unauthorized access)',
        '✓ Full Batch P end-to-end demo + 12 exception branches verified',
      ],
      952,
      528,
      520,
      164,
      { align: 'left', bodySize: 9.2 }
    );

    panel(
      p,
      'g_env',
      'Execution Environment Constraint Note',
      [
        'SQL Server LocalDB tests (739 backend cases) run on Windows build agents / local',
        'Windows dev machines; Linux CI runs fast non-DB & SettlementEngine suites.',
      ],
      952,
      716,
      520,
      64,
      { align: 'left', dashed: true, bodySize: 9 }
    );

    // Connect Pyramid -> Gates cleanly with zero crossings
    p.edge('t4', 'g_risk', STYLES.edge({ dashed: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.35, points: [[912, 188], [912, 191]] }));
    p.edge('t3', 'g_ci', STYLES.edge({ dashed: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.3, points: [[912, 344], [912, 381]] }));
    p.edge('t2', 'g_ci', STYLES.edge({ dashed: true, exitX: 1, exitY: 0.4, entryX: 0, entryY: 0.72, points: [[912, 502], [912, 450]] }));
    p.edge('t1', 'g_exit', STYLES.edge({ dashed: true, exitX: 1, exitY: 0.35, entryX: 0, entryY: 0.65, points: [[912, 676], [912, 635]] }));

    p.addBottomChrome(
      `<b>Testing Pyramid Legend:</b> <b>Black base</b> = Highest-volume / deepest financial verification (Unit + PBT + Mutation) &nbsp;|&nbsp; ` +
        `<b>Solid arrows</b> = Escalation of integration scope &nbsp;|&nbsp; <b>Dashed box</b> = Known platform constraint.`
    );
    file.addPage(p);
  }

  // =========================================================================
  // FIGURE 5.2 — SETTLEMENT VERIFICATION RESEARCH METHODOLOGY (RQ1-RQ3, H1)
  // =========================================================================
  {
    const p = new DiagramPage('fig-5-2-research-method', 'Figure 5.2 - Research Methodology (RQ1-RQ3)', 1560, 880);
    p.addHeader(
      'Figure 5.2',
      'Empirical Research Methodology — Automated Verification of Revenue-Sharing Settlement',
      'Four-step experimental pipeline answering RQ1, RQ2, RQ3 & Hypothesis H1 (Phieu_FA26SE229_v1.7 §3.3 · Property-Based, Metamorphic, Model-Based & Mutation Testing)'
    );

    // Top Research Questions banner
    panel(
      p,
      'rq_bar',
      'Research Questions & Hypothesis (Scope: Mode P Settlement Engine + Batch & SalesOrder State Machines)',
      [
        'RQ1: Which executable invariants & metamorphic relations specify a correct revenue-sharing settlement engine?',
        'RQ2: At equal effort budget, do Property-Based + Metamorphic suites kill more mutants than manual Example-Based suites?',
        'RQ3: Does Model-Based Testing (from Batch & Order State Machines) catch illegal state transitions missed by example tests?   |   H1: Generated suites achieve higher mutation score.',
      ],
      28,
      88,
      1504,
      96,
      { focal: true, align: 'left', bodySize: 9.4 }
    );

    // 4-Step Horizontal Experimental Pipeline
    // Step 1
    panel(
      p,
      's1',
      'Executable Oracles',
      [
        '11 Formal Invariants (O1):',
        '• Pool & Escrow zero-diff conservation',
        '• Order-independent investor payouts',
        '• Loss cap (loss ≤ investor capital)',
        '• Exact VND largest-remainder sum',
        '• Tiered remuneration monotonicity',
        '• Floor price & single-count fee/forfeit',
        '',
        'Metamorphic Relations (MRs):',
        '• Revenue ↑ ⇒ No investor payout ↓',
        '• Proportional capital scaling',
        '• Cross-checked vs §3.2(b) hand examples',
      ],
      28,
      236,
      340,
      392,
      { badge: 'STEP 1 · SPECIFY ORACLES (RQ1)', align: 'left', vAlign: 'top', bodySize: 9.2 }
    );

    // Step 2 (3 Equal-Budget Suites inside a zone)
    p.vertex('STEP 2 · EQUAL-BUDGET TEST SUITES (O2, O3 · Effort Hours Logged)', STYLES.zone(), 404, 224, 376, 416, { key: 'zS2', layer: 'zones', rawHtml: false, trackBox: false });
    panel(
      p,
      's2_a',
      'Suite A — Example-Based Baseline',
      ['Hand-written xUnit test cases per business rule', 'Acts as experimental control group (frozen)'],
      424,
      268,
      336,
      96,
      { align: 'left', bodySize: 9.2 }
    );
    panel(
      p,
      's2_b',
      'Suite B — Property-Based + Metamorphic',
      ['Constrained FsCheck random generators + shrinking', 'Batch simulator (no historical dataset needed)', 'Checks Step 1 invariants & MRs automatically'],
      424,
      388,
      336,
      108,
      { align: 'left', tint: true, bodySize: 9.2 }
    );
    panel(
      p,
      's2_c',
      'Suite C — Model-Based State Testing',
      ['Generates valid & invalid action sequences', 'Derived directly from Fig 4.8 (Batch) & Fig 4.16 (Order)', 'Targets illegal state-transition faults (RQ3)'],
      424,
      520,
      336,
      104,
      { align: 'left', tint: true, bodySize: 9.2 }
    );

    // Step 3
    panel(
      p,
      's3',
      'Blind Mutant Injection',
      [
        'Protocol: Freeze Suites A, B, C BEFORE',
        'seeding faults; authors blind to mutants.',
        '',
        '1. Automated Mutants (Stryker.NET 5.0):',
        '   Arithmetic, boundary, conditional,',
        '   LINQ & rounding mutations.',
        '',
        '2. Domain-Seeded Financial Faults:',
        '   • Off-by-1 funded crab count',
        '   • Wrong rounding direction / lost rem',
        '   • Double-counted order / forfeit',
        '   • Missing loss cap / tier skip',
        '   • Fee on capital instead of revenue',
        '   • FinalOrder below floor price',
      ],
      816,
      236,
      344,
      392,
      { badge: 'STEP 3 · FAULT INJECTION (O4)', align: 'left', vAlign: 'top', bodySize: 9.2 }
    );

    // Step 4
    panel(
      p,
      's4',
      'Mutation Score Evaluation',
      [
        'Execution Protocol (Reproducible):',
        '• 10 fixed random seeds for Suites B & C',
        '• Report mean & variance across seeds',
        '• Exclude verified equivalent mutants',
        '',
        'Metrics by Research Question:',
        '• RQ1: % invariants automated & bugs found',
        '• RQ2: Mutation score (Suite B vs A) by class',
        '• RQ3: State-fault kill rate (Suite C vs A)',
        '',
        'Pilot Benchmark Recorded (CS-67):',
        '• Baseline 13 tests: 63.46% score',
        '• Expanded 37 tests: 81.73% (85/104 killed)',
        '• 19 survivors documented & analyzed',
      ],
      1196,
      236,
      336,
      392,
      { badge: 'STEP 4 · MEASURE & COMPARE (H1)', align: 'left', vAlign: 'top', focal: true, bodySize: 9.2 }
    );

    // Bottom Threats to Validity & Reproducibility bar
    panel(
      p,
      't_val',
      'Threats to Validity & Reproducibility Artifacts: (1) Mutants may not mirror all real-world bugs [Just et al., FSE 2014]; (2) Single implementation study; (3) Self-logged effort hours. Full artifacts (invariants, generators, mutant scripts, 10-seed logs) archived in repo.',
      [],
      28,
      676,
      1504,
      56,
      { dashed: true, titleSize: 9.8 }
    );

    // Arrows between steps (perfectly vertical drop from rq_bar, zero zone-title overlap!)
    p.edge('rq_bar', 's1', STYLES.edge({ exitX: 0.113, exitY: 1, entryX: 0.5, entryY: 0 }));
    p.edge('rq_bar', 'zS2', STYLES.edge({ exitX: 0.375, exitY: 1, entryX: 0.5, entryY: 0 }));
    p.edge('rq_bar', 's4', STYLES.edge({ dashed: true, exitX: 0.888, exitY: 1, entryX: 0.5, entryY: 0 }));

    p.edge('s1', 's2_b', STYLES.edge({ bold: true, exitX: 1, exitY: 0.53, entryX: 0, entryY: 0.5 }));
    p.edge('s2_a', 's3', STYLES.edge({ exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.22, points: [[794, 316], [794, 322]] }));
    p.edge('s2_b', 's3', STYLES.edge({ bold: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.52 }));
    p.edge('s2_c', 's3', STYLES.edge({ bold: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.82, points: [[794, 572], [794, 558]] }));
    p.edge('s3', 's4', STYLES.edge({ bold: true, exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 }), { label: 'score', offset: [0, -12] });

    p.addBottomChrome(
      `<b>Research Pipeline Legend:</b> Follows Claessen & Hughes (QuickCheck, 2000), Chen et al. (Metamorphic Testing, 2018), Utting et al. (MBT, 2012) & Jia/Harman (Mutation Analysis, 2011).`
    );
    file.addPage(p);
  }

  return file;
}

if (require.main === module) {
  const outDir = path.resolve('D:/crabshare-work/CrabShare_Diagrams_v4_Drive/03_Testing_Research_Report5_7');
  fs.mkdirSync(outDir, { recursive: true });
  const out = path.join(outDir, 'CrabShare_Testing_Research_Architecture.drawio');
  const file = buildTestingAndResearch();
  const errs = file.writeTo(out);
  console.log(`Generated Testing & Research (${file.pages.length} pages): ${out}`);
  if (errs.length) {
    console.error('VALIDATION ERRORS:\n' + errs.join('\n'));
    process.exit(1);
  } else {
    console.log('Geometry & bounds validation: PASSED (0 errors)');
  }
}

module.exports = { buildTestingAndResearch };
