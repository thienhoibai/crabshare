'use strict';
/**
 * Figure 1.1 — Business Context Diagram (DFD Level 0)
 * Chuẩn: Yourdon–DeMarco DFD Level 0 (Central Circle Process 0 + Rectangular External Entities)
 * Thẩm mỹ: Pure Monochrome · 100% English · 0 crossings · Orthogonal rounded elbows (r=8)
 * Nguồn: Register v1.7 (09/11/2026) · BR v1.5 · main@fc6e356 (V001–V033)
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

function buildContextDfd() {
  const W = 1520;
  const H = 884;
  const page = new DiagramPage('fig-1-1-context-dfd', 'Figure 1.1 - Business Context Diagram', W, H);

  page.addHeader(
    'Figure 1.1',
    'Business Context Diagram (DFD Level 0)',
    'System boundary, external entities, and aggregated data flows · Yourdon–DeMarco notation · Pure Monochrome'
  );

  // === LAYOUT CONSTANTS (4px grid) ===
  const ZONE_Y = 80;
  const ZONE_H = 708;

  const LEFT_ZONE_X = 24;
  const LEFT_ZONE_W = 236;
  const ENT_LEFT_X = 36;
  const ENT_W = 212;
  const ENT_H = 100;

  // Central Circle Process 0 (perfect circle D = 368, R = 184)
  const CX = 760;
  const CY = 436;
  const R = 184;
  const D = R * 2; // 368
  const SYS_X = CX - R; // 576
  const SYS_Y = CY - R; // 252

  const RIGHT_ZONE_X = 1260;
  const RIGHT_ZONE_W = 236;
  const ENT_RIGHT_X = 1272;

  // 5 hàng đối xứng qua CY = 436
  // Row 0 (top): 112..212 | Row 1: 248..348 | Row 2 (mid): 386..486 | Row 3: 524..624 | Row 4 (bot): 660..760
  const ROW_Y = [112, 248, 384, 520, 656];

  // === 1. ZONES (Z-order: bottom) ===
  page.vertex(
    'HUMAN ACTORS (EXTERNAL ENTITIES)',
    STYLES.zone({ fill: COLOR.PAPER_SOFT, stroke: COLOR.BORDER_MUTED }),
    LEFT_ZONE_X,
    ZONE_Y,
    LEFT_ZONE_W,
    ZONE_H,
    { key: 'zone_actors', layer: 'zones', rawHtml: false, trackBox: false }
  );

  page.vertex(
    'EXTERNAL SYSTEMS & IOT HARDWARE',
    STYLES.zone({ fill: COLOR.PAPER_SOFT, stroke: COLOR.BORDER_MUTED }),
    RIGHT_ZONE_X,
    ZONE_Y,
    RIGHT_ZONE_W,
    ZONE_H,
    { key: 'zone_systems', layer: 'zones', rawHtml: false, trackBox: false }
  );

  // === 2. CENTRAL PROCESS CIRCLE (Yourdon–DeMarco DFD Level 0) ===
  const circleHtml =
    `<div style="line-height:1.4;padding:8px 18px;">` +
    `<div style="display:inline-block;padding:2px 12px;border:1.2px solid ${COLOR.BLACK};background:${COLOR.BLACK};color:${COLOR.WHITE};font-size:11px;font-weight:700;letter-spacing:0.06em;margin-bottom:10px;">0</div>` +
    `<div style="font-size:20px;font-weight:700;color:${COLOR.BLACK};margin-bottom:4px;">CrabShare System</div>` +
    `<div style="font-size:11px;color:${COLOR.INK_SUB};margin-bottom:12px;">Revenue-Sharing Investment &amp; B2B Wholesale Platform for RAS Crab Farming</div>` +
    `<div style="border-top:1px solid ${COLOR.RULE};padding-top:10px;font-size:10.5px;color:${COLOR.INK_DARK};line-height:1.55;">` +
    `<b>Modes:</b> P (Partner) · T (Trade) · A (Agency)<br/>` +
    `Onboarding &amp; QR KYC · Locked Cost &amp; Funding<br/>` +
    `B2B Pre-Order · Sourcing, QC &amp; Holding<br/>` +
    `GradeAI &amp; T/SCFA · 2-Weigh Delivery &amp; Trace<br/>` +
    `Collective Votes · Settlement Engine` +
    `</div>` +
    `</div>`;

  const circleStyle = styleStr(
    {
      aspect: 'fixed',
      whiteSpace: 'wrap',
      html: 1,
      fillColor: COLOR.WHITE,
      strokeColor: COLOR.BLACK,
      strokeWidth: 2,
      fontFamily: FONT_MAIN,
      fontColor: COLOR.BLACK,
      align: 'center',
      verticalAlign: 'middle',
    },
    'ellipse'
  );

  page.vertex(circleHtml, circleStyle, SYS_X, SYS_Y, D, D, {
    key: 'sys',
    layer: 'nodes',
  });

  // === Helper: Rectangular External Entity (Yourdon–DeMarco, crisp monochrome with left bar) ===
  function addEntity(key, title, subtitle, x, y, opts = {}) {
    const status = opts.status ?? 'implemented';
    const isSandbox = status === 'sandbox';
    const isPlanned = status === 'planned';
    const barColor = isPlanned
      ? COLOR.BORDER_MUTED
      : status === 'system' || isSandbox
        ? COLOR.INK_SUB
        : COLOR.BLACK;
    const bodyFill = isPlanned
      ? COLOR.PAPER_SOFT
      : status === 'system'
        ? COLOR.GRAY_TINT
        : COLOR.WHITE;

    const entStyle = styleStr(
      {
        horizontal: 0,
        startSize: 8,
        rounded: 0,
        whiteSpace: 'wrap',
        html: 1,
        fillColor: barColor,
        swimlaneFillColor: bodyFill,
        strokeColor: isPlanned ? COLOR.INK_MUTED : COLOR.BLACK,
        strokeWidth: isPlanned ? 1.2 : 1.5,
        dashed: isSandbox || isPlanned ? 1 : 0,
        dashPattern: isPlanned ? '3 3' : isSandbox ? '6 3' : '',
        collapsible: 0,
      },
      'swimlane'
    );

    page.vertex('', entStyle, x, y, ENT_W, ENT_H, {
      key,
      layer: 'nodes',
      rawHtml: false,
    });

    const stereo = isSandbox
      ? `<div style="font-size:10px;color:${COLOR.INK_SUB};letter-spacing:0.02em;margin-bottom:2px;">«external · sandbox»</div>`
      : isPlanned
        ? `<div style="font-size:10px;color:${COLOR.INK_MUTED};letter-spacing:0.02em;margin-bottom:2px;">«external · planned»</div>`
        : opts.stereotype
          ? `<div style="font-size:10px;color:${COLOR.INK_SUB};letter-spacing:0.02em;margin-bottom:2px;">${escText(opts.stereotype)}</div>`
          : '';

    const labelHtml =
      `<div style="line-height:1.3;padding:4px 8px;">` +
      stereo +
      `<div style="font-size:13px;font-weight:700;color:${COLOR.BLACK};">${escText(title)}</div>` +
      (subtitle
        ? `<div style="font-size:10.5px;color:${COLOR.INK_SUB};margin-top:3px;">${escText(subtitle)}</div>`
        : '') +
      `</div>`;

    page.vertex(
      labelHtml,
      styleStr(
        {
          html: 1,
          whiteSpace: 'wrap',
          align: 'center',
          verticalAlign: 'middle',
          fillColor: 'none',
          strokeColor: 'none',
          connectable: 0,
          fontFamily: FONT_MAIN,
        },
        'text'
      ),
      8,
      0,
      ENT_W - 8,
      ENT_H,
      {
        key: `${key}_lbl`,
        parent: key,
        layer: 'nodes',
        trackBox: false,
      }
    );
  }

  // === Geometry helpers on exact circle boundary (perimeter=0) ===
  function circlePointAtY(y, side) {
    const dy = y - CY;
    const dx = Math.sqrt(Math.max(0, R * R - dy * dy));
    const px = side === 'left' ? CX - dx : CX + dx;
    return {
      px,
      py: y,
      relX: Number(((px - SYS_X) / D).toFixed(4)),
      relY: Number(((y - SYS_Y) / D).toFixed(4)),
    };
  }

  function circlePointAtX(x, half) {
    const dx = x - CX;
    const dy = Math.sqrt(Math.max(0, R * R - dx * dx));
    const py = half === 'top' ? CY - dy : CY + dy;
    return {
      px: x,
      py,
      relX: Number(((x - SYS_X) / D).toFixed(4)),
      relY: Number(((py - SYS_Y) / D).toFixed(4)),
    };
  }

  /**
   * Nối External Entity với vòng tròn Process 0:
   * - Hàng 1, 2, 3 (nằm trong dải Y của vòng tròn): chạy THẲNG NGANG chạm đúng biên đường tròn.
   * - Hàng 0 (trên) & Hàng 4 (dưới): chạy ngang rồi bẻ ĐÚNG 1 góc vuông bo tròn (r=8)
   *   chạm thẳng đứng vào cung trên/dưới vòng tròn — 0 giao cắt!
   */
  function addCircleFlow(entKey, side, rowIdx, slot, dir, label, status = 'implemented') {
    const isLeft = side === 'left';
    const rowTop = ROW_Y[rowIdx];

    // Chọn độ cao Y cho 2 dây của từng hàng sao cho hàng 1..3 nằm đẹp bên trong [CY-152, CY+152]
    let lineY;
    if (rowIdx === 1) lineY = slot === 0 ? rowTop + 36 : rowTop + 76; // 284, 324 (trong vòng tròn y>=252)
    else if (rowIdx === 3) lineY = slot === 0 ? rowTop + 24 : rowTop + 64; // 544, 584 (trong vòng tròn y<=620)
    else lineY = slot === 0 ? rowTop + 30 : rowTop + 70;

    const entRelY = Number(((lineY - rowTop) / ENT_H).toFixed(4));
    const entEdgeX = isLeft ? 1 : 0;

    let circlePt;
    let points = [];
    let isStraight = true;
    let relX = 0;

    if (rowIdx === 0) {
      // Top L-bend: slot 0 (y=142) đi xa hơn tới dx=28, slot 1 (y=182) rẽ gần hơn tại dx=68
      const turnX = isLeft ? (slot === 0 ? CX - 28 : CX - 68) : (slot === 0 ? CX + 28 : CX + 68);
      circlePt = circlePointAtX(turnX, 'top');
      points = [[turnX, lineY]];
      isStraight = false;
      // Đặt nhãn trên đoạn ngang chính (cân giữa từ cạnh entity tới vùng rẽ)
      relX = dir === 'in' ? -0.22 : 0.22;
    } else if (rowIdx === 4) {
      // Bottom L-bend: slot 0 (y=686) rẽ gần hơn tại dx=68, slot 1 (y=726) đi xa hơn tới dx=28
      const turnX = isLeft ? (slot === 0 ? CX - 68 : CX - 28) : (slot === 0 ? CX + 68 : CX + 28);
      circlePt = circlePointAtX(turnX, 'bottom');
      points = [[turnX, lineY]];
      isStraight = false;
      relX = dir === 'in' ? -0.22 : 0.22;
    } else {
      // Rows 1, 2, 3: pure straight horizontal to exact circle circumference
      circlePt = circlePointAtY(lineY, side);
      isStraight = true;
      relX = 0;
    }

    const src = dir === 'in' ? entKey : 'sys';
    const dst = dir === 'in' ? 'sys' : entKey;

    const exitX = dir === 'in' ? entEdgeX : circlePt.relX;
    const exitY = dir === 'in' ? entRelY : circlePt.relY;
    const entryX = dir === 'in' ? circlePt.relX : entEdgeX;
    const entryY = dir === 'in' ? circlePt.relY : entRelY;

    const isDashed = status === 'sandbox' || status === 'planned';
    const isPlanned = status === 'planned';

    const st = styleStr({
      edgeStyle: 'none',
      rounded: isStraight ? 0 : 1,
      arcSize: 10,
      html: 1,
      strokeColor: isPlanned ? COLOR.INK_MUTED : COLOR.BLACK,
      strokeWidth: 1.2,
      dashed: isDashed ? 1 : 0,
      dashPattern: isPlanned ? '3 3' : isDashed ? '6 3' : '',
      endArrow: 'block',
      endFill: 1,
      endSize: 7,
      fontFamily: FONT_MAIN,
      fontSize: 10.5,
      fontColor: isPlanned ? COLOR.INK_SUB : COLOR.BLACK,
      labelBackgroundColor: COLOR.WHITE,
      labelBorderColor: 'none',
      align: 'center',
      verticalAlign: 'middle',
      exitX,
      exitY,
      exitDx: 0,
      exitDy: 0,
      exitPerimeter: 0,
      entryX,
      entryY,
      entryDx: 0,
      entryDy: 0,
      entryPerimeter: 0,
    });

    page.edge(src, dst, st, {
      label,
      rawHtml: false,
      points,
      relX,
      offset: [0, -10],
    });
  }

  // === 3. LEFT SIDE: 5 HUMAN ACTORS ===
  const actors = [
    {
      key: 'investor',
      title: 'Investor',
      sub: 'Individual / Organization Party',
      stereo: '«actor»',
      inFlow: 'KYC / legal docs, pledge, sign, vote, feedback',
      outFlow: 'Batch terms, contract, progress & proofs, payout',
    },
    {
      key: 'customer',
      title: 'Customer',
      sub: 'B2B Wholesale Buyer',
      stereo: '«actor»',
      inFlow: 'SKU pre-order, tranches, payment, acceptance, claim',
      outFlow: 'Offers, allocation, invoice, QR trace, claim verdict',
    },
    {
      key: 'operator',
      title: 'Operator',
      sub: 'Farm Owner / Staff Member',
      stereo: '«actor»',
      inFlow: 'Batch & cost setup, sourcing, logs, proofs, dispatch',
      outFlow: 'Approval, alerts, capture reqs, orders, tranches',
    },
    {
      key: 'qc',
      title: 'QC Inspector',
      sub: 'Independent Quality Pool',
      stereo: '«actor»',
      inFlow: 'Incoming check, grade verdict, site visit report',
      outFlow: 'Random QC tasks, GradeAI metrics, 2nd-review queue',
    },
    {
      key: 'admin',
      title: 'Platform Administrator',
      sub: 'incl. Evidence Reviewer',
      stereo: '«actor»',
      inFlow: 'Approvals, rule sets, params, releases, settlement',
      outFlow: 'Dossiers, flagged proofs, escalations, audit export',
    },
  ];

  actors.forEach((a, i) => {
    addEntity(a.key, a.title, a.sub, ENT_LEFT_X, ROW_Y[i], {
      status: 'implemented',
      stereotype: a.stereo,
    });
    addCircleFlow(a.key, 'left', i, 0, 'in', a.inFlow, 'implemented');
    addCircleFlow(a.key, 'left', i, 1, 'out', a.outFlow, 'implemented');
  });

  // === 4. RIGHT SIDE: 5 EXTERNAL SYSTEMS & IOT HARDWARE ===
  const systems = [
    {
      key: 'psp',
      title: 'Payment Service Provider',
      sub: 'VietQR & HMAC Webhook',
      status: 'sandbox',
      outFlow: 'Batch account, VietQR request, payout & refund',
      inFlow: 'Signed payment webhook, transfer reconciliation',
    },
    {
      key: 'signing',
      title: 'Digital Signature Service',
      sub: 'Viettel Sequential Signing',
      status: 'sandbox',
      outFlow: 'Contract PDF (CT-2026-02), sequential sign reqs',
      inFlow: 'Signed PDF (Operator → Investor), SHA-256 hash',
    },
    {
      key: 'ekyc',
      title: 'eKYC Provider',
      sub: 'ID OCR & Face Matching',
      status: 'sandbox',
      outFlow: 'ID card front/back & selfie stream (ephemeral)',
      inFlow: 'Verification verdict, extracted legal name',
    },
    {
      key: 'cloudinary',
      title: 'Cloud Storage & OIDC',
      sub: 'Cloudinary Media · Google Auth',
      status: 'system',
      stereo: '«external · live»',
      outFlow: 'Media/PDF upload (Cloudinary) · Google ID token check',
      inFlow: 'Signed download URL (120s TTL) · Verified OIDC subject',
    },
    {
      key: 'iot',
      title: 'GradeAI Station & IoT',
      sub: 'Pi Scale/Cam, Carapace AI, ESP32',
      status: 'system',
      stereo: '«external · live/http»',
      outFlow: 'Start measure & Wi-Fi cmds, Carapace AI req',
      inFlow: 'Weight & White/Red photos, AI, water & box data',
    },
  ];

  systems.forEach((s, i) => {
    addEntity(s.key, s.title, s.sub, ENT_RIGHT_X, ROW_Y[i], {
      status: s.status,
      stereotype: s.stereo,
    });
    addCircleFlow(s.key, 'right', i, 0, 'out', s.outFlow, s.status);
    addCircleFlow(s.key, 'right', i, 1, 'in', s.inFlow, s.status);
  });

  // === 5. BOTTOM LEGEND & FOOTER ===
  const legendHtml =
    `<b>Legend &amp; Notes:</b> ` +
    `<b>Circle (0)</b> = System Process (Yourdon–DeMarco DFD Lv0) &nbsp;|&nbsp; ` +
    `<b>Solid line / border</b> = Implemented on <code>develop@ceb45b2</code> &nbsp;|&nbsp; ` +
    `<b>Dashed («sandbox»)</b> = Sandbox adapter (VietQR, Viettel Sign, eKYC) &nbsp;|&nbsp; ` +
    `<b>External Partner Roles</b> (<i>Supplier</i>, <i>Offtake Buyer</i>) are non-login Party records &nbsp;|&nbsp; ` +
    `<b>«planned»</b>: Price Suggestion, ONNX box detector.`;

  page.addBottomChrome(legendHtml);

  const file = new DrawioFile();
  file.addPage(page);
  return file;
}

if (require.main === module) {
  const driveOut = path.resolve('D:/crabshare-work/CrabShare_Diagrams_v4_Drive/01_SRS_Report3/CrabShare_Business_Context_DFD.drawio');
  const file = buildContextDfd();
  const errs = file.writeTo(driveOut);
  console.log(`Generated: ${driveOut}`);
  if (errs.length) {
    console.error('VALIDATION ERRORS:\n' + errs.join('\n'));
    process.exit(1);
  } else {
    console.log('Geometry & bounds validation: PASSED (0 errors)');
  }
}

module.exports = { buildContextDfd };
