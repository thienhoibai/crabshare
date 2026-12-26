'use strict';
/**
 * CrabShare Diagram Engine v4.0 — Pure Monochrome Draw.io XML Generator
 * ---------------------------------------------------------------------
 * Chuẩn áp dụng:
 * - Định dạng: Uncompressed draw.io XML (.drawio), mở/chỉnh sửa trực tiếp trên app.diagrams.net
 * - Thẩm mỹ: Pure Monochrome (Trắng - Đen - Xám trung tính print-safe, tương phản WCAG AA/AAA)
 * - Bố cục: 4px grid, Orthogonal rounded connectors (r=8), Fan attach points k/(N+1),
 *           Opaque white label masks, Legend strip ở đáy trang, Z-order chuẩn.
 * - Học thuật: UML 2.5 (Use Case, State Machine, Activity, Sequence, Class, Component, Deployment, Package),
 *              Crow's Foot ERD (Conceptual, Logical, Physical), Yourdon–DeMarco DFD Level 0.
 * - Ngôn ngữ: 100% Tiếng Anh.
 */

const fs = require('fs');
const path = require('path');

// === PURE MONOCHROME PALETTE (Print-safe, High Contrast) ===
const COLOR = {
  WHITE: '#FFFFFF',
  PAPER_SOFT: '#FAFAFA',
  GRAY_TINT: '#F3F4F6',
  GRAY_HEADER: '#E5E7EB',
  RULE: '#D4D4D4',
  BORDER_MUTED: '#737373',
  INK_MUTED: '#525252',
  INK_SUB: '#3F3F46',
  INK_DARK: '#262626',
  BLACK: '#111111',
};

const FONT_MAIN = 'Segoe UI';
const FONT_MONO = 'Consolas';

const META_VERSION = 'v4.2 · Register v1.7 · BR v1.5 · develop@ceb45b2 (V001–V053 · 39 tables)';

// === XML & HTML ESCAPING ===
const escXml = (s) =>
  String(s ?? '')
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;')
    .replace(/\n/g, '&#10;');

const escAttrHtml = (htmlStr) =>
  String(htmlStr ?? '')
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;');

const escText = (s) =>
  String(s ?? '')
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;');

const g4 = (n) => Math.round(n / 4) * 4;
const fan = (k, n) => Number((k / (n + 1)).toFixed(4));

// === STYLE BUILDERS ===
function styleStr(obj, prefix = '') {
  const body = Object.entries(obj)
    .filter(([, v]) => v !== undefined && v !== null && v !== '')
    .map(([k, v]) => `${k}=${v}`)
    .join(';');
  return (prefix ? `${prefix};` : '') + body + ';';
}

const STYLES = {
  title: () =>
    styleStr(
      {
        html: 1,
        align: 'left',
        verticalAlign: 'top',
        whiteSpace: 'wrap',
        overflow: 'hidden',
        fillColor: 'none',
        strokeColor: 'none',
        fontFamily: FONT_MAIN,
        fontSize: 16,
        fontColor: COLOR.BLACK,
        spacingLeft: 0,
        spacingTop: 0,
      },
      'text'
    ),

  zone: (opts = {}) =>
    styleStr({
      rounded: 1,
      arcSize: 4,
      whiteSpace: 'wrap',
      html: 1,
      fillColor: opts.fill ?? COLOR.PAPER_SOFT,
      strokeColor: opts.stroke ?? COLOR.INK_MUTED,
      strokeWidth: opts.strokeWidth ?? 1,
      dashed: opts.dashed === false ? 0 : 1,
      dashPattern: '6 4',
      align: opts.align ?? 'left',
      verticalAlign: 'top',
      spacingTop: 8,
      spacingLeft: 12,
      fontFamily: FONT_MAIN,
      fontSize: opts.fontSize ?? 11,
      fontStyle: 1,
      fontColor: COLOR.INK_SUB,
    }),

  dfdProcessOuter: () =>
    styleStr({
      rounded: 1,
      arcSize: 8,
      whiteSpace: 'wrap',
      html: 1,
      fillColor: COLOR.WHITE,
      strokeColor: COLOR.BLACK,
      strokeWidth: 2,
      fontFamily: FONT_MAIN,
      fontColor: COLOR.BLACK,
      verticalAlign: 'middle',
    }),

  dfdProcessHeader: () =>
    styleStr({
      rounded: 0,
      whiteSpace: 'wrap',
      html: 1,
      fillColor: COLOR.BLACK,
      strokeColor: COLOR.BLACK,
      strokeWidth: 1,
      fontFamily: FONT_MAIN,
      fontSize: 11,
      fontStyle: 1,
      fontColor: COLOR.WHITE,
      align: 'center',
      verticalAlign: 'middle',
    }),

  dfdEntity: (status = 'implemented') => {
    const isSandbox = status === 'sandbox';
    const isPlanned = status === 'planned';
    return styleStr({
      rounded: 0,
      whiteSpace: 'wrap',
      html: 1,
      fillColor: isPlanned ? COLOR.PAPER_SOFT : status === 'system' ? COLOR.GRAY_TINT : COLOR.WHITE,
      strokeColor: isPlanned ? COLOR.INK_MUTED : COLOR.BLACK,
      strokeWidth: isPlanned ? 1.2 : 1.5,
      dashed: isSandbox || isPlanned ? 1 : 0,
      dashPattern: isPlanned ? '3 3' : isSandbox ? '6 3' : '',
      fontFamily: FONT_MAIN,
      fontSize: 12,
      fontColor: isPlanned ? COLOR.INK_SUB : COLOR.BLACK,
      align: 'center',
      verticalAlign: 'middle',
      spacing: 6,
    });
  },

  dfdEntityBar: (color = COLOR.BLACK) =>
    styleStr({
      rounded: 0,
      html: 1,
      fillColor: color,
      strokeColor: 'none',
    }),

  box: (opts = {}) => {
    const isDashed = opts.dashed || opts.status === 'sandbox' || opts.status === 'planned';
    const isPlanned = opts.status === 'planned';
    return styleStr({
      rounded: opts.rounded ?? 1,
      arcSize: opts.arcSize ?? 8,
      whiteSpace: 'wrap',
      html: 1,
      fillColor: opts.fill ?? (isPlanned ? COLOR.PAPER_SOFT : opts.highlight ? COLOR.GRAY_TINT : COLOR.WHITE),
      strokeColor: opts.stroke ?? (isPlanned ? COLOR.INK_MUTED : COLOR.BLACK),
      strokeWidth: opts.strokeWidth ?? (opts.focal ? 2 : 1.3),
      dashed: isDashed ? 1 : 0,
      dashPattern: isPlanned ? '3 3' : isDashed ? '6 3' : '',
      fontFamily: FONT_MAIN,
      fontSize: opts.fontSize ?? 11.5,
      fontColor: opts.fontColor ?? (isPlanned ? COLOR.INK_SUB : COLOR.BLACK),
      align: opts.align ?? 'center',
      verticalAlign: opts.verticalAlign ?? 'middle',
      spacing: opts.spacing ?? 6,
    });
  },

  edge: (opts = {}) => {
    const isDashed = opts.dashed || opts.status === 'sandbox' || opts.status === 'planned';
    const isPlanned = opts.status === 'planned';
    const base = {
      edgeStyle: opts.straight ? 'none' : 'orthogonalEdgeStyle',
      rounded: opts.straight ? 0 : 1,
      arcSize: opts.arcSize ?? 8,
      orthogonalLoop: 1,
      jettySize: 'auto',
      html: 1,
      strokeColor: opts.strokeColor ?? (isPlanned ? COLOR.INK_MUTED : COLOR.BLACK),
      strokeWidth: opts.strokeWidth ?? (opts.bold ? 1.8 : 1.2),
      dashed: isDashed ? 1 : 0,
      dashPattern: isPlanned ? '3 3' : isDashed ? '6 3' : '',
      endArrow: opts.endArrow ?? 'block',
      endFill: opts.endFill ?? 1,
      endSize: opts.endSize ?? 7,
      startArrow: opts.startArrow ?? 'none',
      startFill: opts.startFill ?? 0,
      startSize: opts.startSize ?? 7,
      fontFamily: FONT_MAIN,
      fontSize: opts.fontSize ?? 10.5,
      fontColor: isPlanned ? COLOR.INK_SUB : COLOR.BLACK,
      labelBackgroundColor: COLOR.WHITE,
      labelBorderColor: 'none',
      align: opts.align ?? 'center',
      verticalAlign: opts.verticalAlign ?? 'middle',
    };
    if (opts.exitX !== undefined) {
      base.exitX = opts.exitX;
      base.exitY = opts.exitY;
      base.exitDx = 0;
      base.exitDy = 0;
    }
    if (opts.entryX !== undefined) {
      base.entryX = opts.entryX;
      base.entryY = opts.entryY;
      base.entryDx = 0;
      base.entryDy = 0;
    }
    if (opts.exitPerimeter !== undefined) base.exitPerimeter = opts.exitPerimeter;
    if (opts.entryPerimeter !== undefined) base.entryPerimeter = opts.entryPerimeter;
    return styleStr(base);
  },

  legendBox: () =>
    styleStr({
      rounded: 1,
      arcSize: 6,
      whiteSpace: 'wrap',
      html: 1,
      fillColor: COLOR.PAPER_SOFT,
      strokeColor: COLOR.RULE,
      strokeWidth: 1,
      align: 'left',
      verticalAlign: 'middle',
      spacingLeft: 12,
      spacingRight: 12,
      fontFamily: FONT_MAIN,
      fontSize: 10.5,
      fontColor: COLOR.INK_SUB,
    }),

  footer: () =>
    styleStr(
      {
        html: 1,
        align: 'left',
        verticalAlign: 'middle',
        fillColor: 'none',
        strokeColor: 'none',
        fontFamily: FONT_MAIN,
        fontSize: 10,
        fontColor: COLOR.INK_MUTED,
      },
      'text'
    ),
};

// === PAGE / DIAGRAM BUILDER ===
class DiagramPage {
  constructor(id, name, width = 1360, height = 860) {
    this.id = id;
    this.name = name;
    this.width = g4(width);
    this.height = g4(height);
    this.layers = {
      zones: [],
      edges: [],
      nodes: [],
      chrome: [],
    };
    this.seq = 2;
    this.boxes = new Map();
    this.ids = new Map();
  }

  _nextId(key) {
    if (key && this.ids.has(key)) return this.ids.get(key);
    const id = key ? `n_${key.replace(/[^a-zA-Z0-9_]/g, '_')}` : `c_${this.seq++}`;
    if (key) this.ids.set(key, id);
    return id;
  }

  _addCell(layer, xml) {
    this.layers[layer].push(xml);
  }

  vertex(value, style, x, y, w, h, opts = {}) {
    const id = this._nextId(opts.key);
    const parent = opts.parent ? this.ids.get(opts.parent) ?? opts.parent : '1';
    const layer = opts.layer ?? 'nodes';
    const rx = opts.exact ? x : g4(x);
    const ry = opts.exact ? y : g4(y);
    const rw = opts.exact ? w : g4(w);
    const rh = opts.exact ? h : g4(h);
    const val = opts.rawHtml === false ? escXml(value) : escAttrHtml(value);
    this._addCell(
      layer,
      `<mxCell id="${id}" value="${val}" style="${style}" vertex="1" parent="${parent}">` +
        `<mxGeometry x="${rx}" y="${ry}" width="${rw}" height="${rh}" as="geometry"/>` +
      `</mxCell>`
    );
    if (opts.key && opts.trackBox !== false && !opts.parent) {
      this.boxes.set(opts.key, { id, x: rx, y: ry, w: rw, h: rh, layer });
    }
    return id;
  }

  edge(srcKey, dstKey, style, opts = {}) {
    const id = this._nextId(opts.key);
    const parent = opts.parent ? this.ids.get(opts.parent) ?? opts.parent : '1';
    const src = this.ids.get(srcKey) ?? srcKey;
    const dst = this.ids.get(dstKey) ?? dstKey;
    const val = opts.rawHtml === false ? escXml(opts.label ?? '') : escAttrHtml(opts.label ?? '');
    const ptsXml = (opts.points ?? []).length
      ? `<Array as="points">${opts.points.map(([px, py]) => `<mxPoint x="${g4(px)}" y="${g4(py)}"/>`).join('')}</Array>`
      : '';
    const offsetXml = opts.offset
      ? `<mxPoint x="${opts.offset[0]}" y="${opts.offset[1]}" as="offset"/>`
      : '';
    const xAttr = opts.relX !== undefined ? ` x="${opts.relX}"` : '';
    const yAttr = opts.relY !== undefined ? ` y="${opts.relY}"` : '';
    const layer = opts.layer ?? 'edges';
    this._addCell(
      layer,
      `<mxCell id="${id}" value="${val}" style="${style}" edge="1" parent="${parent}" source="${src}" target="${dst}">` +
        `<mxGeometry${xAttr}${yAttr} relative="1" as="geometry">${ptsXml}${offsetXml}</mxGeometry>` +
      `</mxCell>`
    );
    return id;
  }

  freeEdge(x1, y1, x2, y2, style, opts = {}) {
    const id = this._nextId(opts.key);
    const parent = opts.parent ? this.ids.get(opts.parent) ?? opts.parent : '1';
    const val = opts.rawHtml === false ? escXml(opts.label ?? '') : escAttrHtml(opts.label ?? '');
    const ptsXml = (opts.points ?? []).length
      ? `<Array as="points">${opts.points.map(([px, py]) => `<mxPoint x="${px}" y="${py}"/>`).join('')}</Array>`
      : '';
    const offsetXml = opts.offset
      ? `<mxPoint x="${opts.offset[0]}" y="${opts.offset[1]}" as="offset"/>`
      : '';
    const xAttr = opts.relX !== undefined ? ` x="${opts.relX}"` : '';
    const yAttr = opts.relY !== undefined ? ` y="${opts.relY}"` : '';
    const layer = opts.layer ?? 'edges';
    const xml =
      `<mxCell id="${id}" value="${val}" style="${style}" edge="1" parent="${parent}">` +
        `<mxGeometry${xAttr}${yAttr} relative="1" as="geometry">` +
          `<mxPoint x="${x1}" y="${y1}" as="sourcePoint"/>` +
          `<mxPoint x="${x2}" y="${y2}" as="targetPoint"/>` +
          `${ptsXml}${offsetXml}` +
        `</mxGeometry>` +
      `</mxCell>`;
    if (opts.prepend) {
      this.layers[layer].unshift(xml);
    } else {
      this._addCell(layer, xml);
    }
    return id;
  }

  addHeader(figureNo, title, subtitle) {
    const html =
      `<div style="line-height:1.3">` +
      `<span style="font-size:16px;font-weight:700;color:${COLOR.BLACK}">${escText(figureNo)} — ${escText(title)}</span><br/>` +
      `<span style="font-size:11px;font-weight:400;color:${COLOR.INK_SUB}">${escText(subtitle)}</span>` +
      `</div>`;
    this.vertex(html, STYLES.title(), 24, 16, this.width - 48, 48, {
      key: '__header',
      layer: 'chrome',
      trackBox: false,
    });
    this.vertex(
      '',
      styleStr({ strokeWidth: 1, strokeColor: COLOR.RULE, fillColor: 'none', html: 1 }, 'line'),
      24,
      64,
      this.width - 48,
      4,
      { key: '__header_rule', layer: 'chrome', trackBox: false }
    );
  }

  addBottomChrome(legendHtml, metaText = META_VERSION) {
    const legendY = this.height - 76;
    this.vertex(legendHtml, STYLES.legendBox(), 24, legendY, this.width - 48, 40, {
      key: '__legend',
      layer: 'chrome',
      trackBox: false,
    });
    this.vertex(
      `CrabShare · SEP490 FA26SE229 · ${metaText}`,
      STYLES.footer(),
      24,
      this.height - 30,
      this.width - 48,
      20,
      { key: '__footer', layer: 'chrome', trackBox: false, rawHtml: false }
    );
  }

  // === UML 2.5 USE CASE PRIMITIVES ===
  addActor(key, name, subtitle, x, y, opts = {}) {
    if (opts.secondary) {
      // Secondary / External System Actor (chuẩn UML 2.5 box «actor · system»)
      const w = opts.w ?? 168;
      const h = opts.h ?? 64;
      const isSandbox = opts.status === 'sandbox';
      const isPlanned = opts.status === 'planned';
      const stereo = isSandbox
        ? '«actor · sandbox»'
        : isPlanned
          ? '«actor · planned»'
          : '«actor · system»';
      const html =
        `<div style="line-height:1.25;">` +
        `<div style="font-size:9.5px;color:${COLOR.INK_SUB};">${stereo}</div>` +
        `<div style="font-size:12px;font-weight:700;color:${COLOR.BLACK};">${escText(name)}</div>` +
        (subtitle ? `<div style="font-size:10px;color:${COLOR.INK_SUB};">${escText(subtitle)}</div>` : '') +
        `</div>`;
      return this.vertex(
        html,
        STYLES.box({
          rounded: 0,
          fill: isPlanned ? COLOR.PAPER_SOFT : COLOR.GRAY_TINT,
          status: opts.status,
          strokeWidth: 1.4,
        }),
        x,
        y,
        w,
        h,
        { key }
      );
    }
    // Human Primary Actor (stick figure đúng chuẩn tỷ lệ 32x60 — không bao giờ bẹp!)
    const lbl = subtitle
      ? `<b>${escText(name)}</b><br/><span style="font-size:10px;color:${COLOR.INK_SUB}">${escText(subtitle)}</span>`
      : `<b>${escText(name)}</b>`;
    const st = styleStr({
      shape: 'umlActor',
      verticalLabelPosition: 'bottom',
      verticalAlign: 'top',
      html: 1,
      outlineConnect: 0,
      fillColor: COLOR.WHITE,
      strokeColor: COLOR.BLACK,
      strokeWidth: 1.5,
      fontFamily: FONT_MAIN,
      fontSize: 11.5,
      fontColor: COLOR.BLACK,
      spacingTop: 4,
    });
    return this.vertex(lbl, st, x, y, 32, 60, { key, exact: true });
  }

  addSystemBoundary(key, title, x, y, w, h) {
    const st = styleStr({
      rounded: 0,
      whiteSpace: 'wrap',
      html: 1,
      fillColor: COLOR.WHITE,
      strokeColor: COLOR.BLACK,
      strokeWidth: 1.5,
      align: 'center',
      verticalAlign: 'top',
      spacingTop: 10,
      fontFamily: FONT_MAIN,
      fontSize: 13,
      fontStyle: 1,
      fontColor: COLOR.BLACK,
    });
    return this.vertex(escText(title), st, x, y, w, h, { key, layer: 'zones', trackBox: false });
  }

  addUseCase(key, code, name, x, y, w = 224, h = 56, status = 'implemented') {
    const isPlanned = status === 'planned';
    const tag = isPlanned ? ` <span style="font-size:9.5px;color:${COLOR.INK_MUTED}">«planned»</span>` : '';
    const html =
      `<div style="line-height:1.25;padding:0 10px;">` +
      `<span style="font-size:10.5px;font-weight:700;color:${COLOR.INK_SUB};">${escText(code)}</span>${tag}<br/>` +
      `<span style="font-size:11px;font-weight:600;color:${isPlanned ? COLOR.INK_SUB : COLOR.BLACK};">${escText(name)}</span>` +
      `</div>`;
    const st = styleStr(
      {
        whiteSpace: 'wrap',
        html: 1,
        fillColor: isPlanned ? COLOR.PAPER_SOFT : COLOR.WHITE,
        strokeColor: isPlanned ? COLOR.INK_MUTED : COLOR.BLACK,
        strokeWidth: isPlanned ? 1.2 : 1.4,
        dashed: isPlanned ? 1 : 0,
        dashPattern: isPlanned ? '4 3' : '',
        fontFamily: FONT_MAIN,
        align: 'center',
        verticalAlign: 'middle',
      },
      'ellipse'
    );
    return this.vertex(html, st, x, y, w, h, { key });
  }

  // === UML STATE MACHINE PRIMITIVES ===
  addInitialState(key, x, y) {
    return this.vertex(
      '',
      styleStr(
        { aspect: 'fixed', fillColor: COLOR.BLACK, strokeColor: COLOR.BLACK, strokeWidth: 1, html: 1 },
        'ellipse'
      ),
      x,
      y,
      16,
      16,
      { key, rawHtml: false, exact: true }
    );
  }

  /** Chuẩn UML 2.5 Final State Bullseye (vòng ngoài 24x24 trắng viền đen + tâm 14x14 đen đặc) */
  addFinalState(key, x, y) {
    const outerId = this.vertex(
      '',
      styleStr(
        { aspect: 'fixed', fillColor: COLOR.WHITE, strokeColor: COLOR.BLACK, strokeWidth: 1.5, html: 1 },
        'ellipse'
      ),
      x,
      y,
      24,
      24,
      { key, rawHtml: false, exact: true }
    );
    this.vertex(
      '',
      styleStr(
        { aspect: 'fixed', fillColor: COLOR.BLACK, strokeColor: COLOR.BLACK, strokeWidth: 1, connectable: 0, html: 1 },
        'ellipse'
      ),
      5,
      5,
      14,
      14,
      { key: `${key}_dot`, parent: key, rawHtml: false, exact: true, trackBox: false }
    );
    return outerId;
  }

  addState(key, name, subtitle, x, y, w = 156, h = 52, opts = {}) {
    const isTerminal = opts.terminal;
    const isFocal = opts.focal;
    const isLegacy = opts.legacy;
    const html =
      `<div style="line-height:1.25;">` +
      `<div style="font-size:12px;font-weight:700;color:${isFocal ? COLOR.WHITE : isLegacy ? COLOR.INK_MUTED : COLOR.BLACK};">${escText(name)}</div>` +
      (subtitle
        ? `<div style="font-size:9.5px;color:${isFocal ? '#E5E7EB' : COLOR.INK_SUB};margin-top:2px;">${escText(subtitle)}</div>`
        : '') +
      `</div>`;
    return this.vertex(
      html,
      styleStr({
        rounded: 1,
        arcSize: 22,
        whiteSpace: 'wrap',
        html: 1,
        fillColor: isFocal ? COLOR.BLACK : isTerminal ? COLOR.GRAY_TINT : isLegacy ? COLOR.PAPER_SOFT : COLOR.WHITE,
        strokeColor: isLegacy ? COLOR.INK_MUTED : COLOR.BLACK,
        strokeWidth: isFocal || isTerminal ? 1.8 : 1.3,
        dashed: isLegacy ? 1 : 0,
        dashPattern: isLegacy ? '4 3' : '',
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

  addDecision(key, x, y, size = 32, label = '') {
    return this.vertex(
      escText(label),
      styleStr(
        {
          whiteSpace: 'wrap',
          html: 1,
          fillColor: COLOR.WHITE,
          strokeColor: COLOR.BLACK,
          strokeWidth: 1.4,
          fontFamily: FONT_MAIN,
          fontSize: 10,
          fontColor: COLOR.BLACK,
        },
        'rhombus'
      ),
      x,
      y,
      size,
      size,
      { key, exact: true }
    );
  }

  addForkBar(key, x, y, w = 120, h = 6) {
    return this.vertex(
      '',
      styleStr({ rounded: 0, fillColor: COLOR.BLACK, strokeColor: COLOR.BLACK, html: 1 }),
      x,
      y,
      w,
      h,
      { key, rawHtml: false, exact: true }
    );
  }

  // === ERD & PHYSICAL SCHEMA PRIMITIVES (Crow's Foot chuẩn) ===
  /**
   * Bảng thực thể (Conceptual / Logical / Physical) tự tính chiều cao chính xác — không cắt chữ!
   * rows: [{ tag: 'PK'|'FK'|'PK,FK'|'UQ'|'', name: 'col', type: 'BIGINT NN', bold?: bool }]
   */
  addErTable(key, title, rows, x, y, w = 236, opts = {}) {
    const isCore = opts.core === true;
    const isLegacy = opts.legacy === true;
    const sub = opts.subtitle ? `<div style="font-size:9.5px;font-weight:400;opacity:0.85;">${escText(opts.subtitle)}</div>` : '';
    const headerH = opts.subtitle ? 40 : 28;
    const rowH = opts.rowH ?? 19;
    const bodyH = rows.length ? Math.ceil(rows.length * (rowH + 1.6)) + 24 : 28;
    const totalH = g4(headerH + bodyH);

    const hdrHtml =
      `<div style="line-height:1.2;">` +
      `<span style="font-size:11.5px;font-weight:700;">${escText(title)}</span>` +
      sub +
      `</div>`;

    const tblStyle = styleStr(
      {
        startSize: headerH,
        rounded: 0,
        whiteSpace: 'wrap',
        html: 1,
        fillColor: isCore ? COLOR.BLACK : isLegacy ? COLOR.PAPER_SOFT : COLOR.GRAY_TINT,
        fontColor: isCore ? COLOR.WHITE : isLegacy ? COLOR.INK_MUTED : COLOR.BLACK,
        swimlaneFillColor: isLegacy ? COLOR.PAPER_SOFT : COLOR.WHITE,
        strokeColor: isLegacy ? COLOR.INK_MUTED : COLOR.BLACK,
        strokeWidth: isCore ? 1.6 : 1.2,
        dashed: isLegacy ? 1 : 0,
        dashPattern: isLegacy ? '4 3' : '',
        fontFamily: FONT_MAIN,
        align: 'center',
        verticalAlign: 'middle',
        collapsible: 0,
      },
      'swimlane'
    );

    this.vertex(hdrHtml, tblStyle, x, y, w, totalH, { key });

    if (rows.length) {
      const lines = rows
        .map((r) => {
          const tagHtml = r.tag
            ? `<span style="display:inline-block;min-width:32px;font-family:${FONT_MONO};font-size:9px;font-weight:700;color:${COLOR.BLACK};">${escText(r.tag)}</span>`
            : opts.hasTagCol
              ? `<span style="display:inline-block;min-width:32px;"></span>`
              : '';
          const nameStyle =
            r.pk || r.bold
              ? `font-weight:700;color:${COLOR.BLACK};`
              : `font-weight:400;color:${COLOR.INK_DARK};`;
          const nameTxt = r.pk ? `<u>${escText(r.name)}</u>` : escText(r.name);
          const typeHtml = r.type
            ? `<span style="float:right;font-family:${FONT_MONO};font-size:9.5px;color:${COLOR.INK_SUB};margin-left:8px;">${escText(r.type)}</span>`
            : '';
          return `<div style="height:${rowH}px;line-height:${rowH}px;white-space:nowrap;overflow:hidden;border-bottom:1px solid #F0F0F0;">${tagHtml}<span style="${nameStyle}">${nameTxt}</span>${typeHtml}</div>`;
        })
        .join('');

      const bodyHtml = `<div style="padding:4px 8px;font-size:10.5px;text-align:left;">${lines}</div>`;
      this.vertex(
        bodyHtml,
        styleStr(
          {
            html: 1,
            align: 'left',
            verticalAlign: 'top',
            fillColor: 'none',
            strokeColor: 'none',
            connectable: 0,
            fontFamily: FONT_MAIN,
            overflow: 'hidden',
          },
          'text'
        ),
        0,
        headerH,
        w,
        totalH - headerH,
        { key: `${key}_cols`, parent: key, trackBox: false, exact: true }
      );
    }

    return { id: this.ids.get(key), x: g4(x), y: g4(y), w: g4(w), h: totalH };
  }

  /** Quan hệ ERD Crow's Foot chuẩn: srcCard / dstCard ∈ 'ERone'|'ERmandOne'|'ERzeroToOne'|'ERmany'|'ERoneToMany'|'ERzeroToMany' */
  addCrowEdge(srcKey, dstKey, srcCard, dstCard, label = '', opts = {}) {
    const st = STYLES.edge({
      ...opts,
      startArrow: srcCard,
      startFill: 0,
      startSize: 9,
      endArrow: dstCard,
      endFill: 0,
      endSize: 9,
      fontSize: opts.fontSize ?? 10,
    });
    return this.edge(srcKey, dstKey, st, {
      label,
      rawHtml: false,
      points: opts.points,
      offset: opts.offset,
      relX: opts.relX,
      relY: opts.relY,
    });
  }

  // === UML 2.5 CLASS DIAGRAM PRIMITIVES (không bao giờ cắt tiêu đề!) ===
  addUmlClass(key, stereotype, name, attrs = [], ops = [], x, y, w = 260, opts = {}) {
    const isInterface = stereotype && /interface/i.test(stereotype);
    const isFocal = opts.focal === true;
    const headerH = stereotype ? 44 : 28;
    const lineH = 16;
    const attrH = attrs.length ? attrs.length * lineH + 12 : 16;
    const opsH = ops.length ? ops.length * lineH + 12 : 16;
    const totalH = g4(headerH + attrH + opsH);

    const hdrHtml =
      `<div style="line-height:1.25;">` +
      (stereotype
        ? `<div style="font-size:9.5px;font-weight:400;opacity:0.85;">«${escText(stereotype)}»</div>`
        : '') +
      `<div style="font-size:12px;font-weight:700;${isInterface ? 'font-style:italic;' : ''}">${escText(name)}</div>` +
      `</div>`;

    const clsStyle = styleStr(
      {
        startSize: headerH,
        rounded: 0,
        whiteSpace: 'wrap',
        html: 1,
        fillColor: isFocal ? COLOR.BLACK : isInterface ? COLOR.PAPER_SOFT : COLOR.GRAY_TINT,
        fontColor: isFocal ? COLOR.WHITE : COLOR.BLACK,
        swimlaneFillColor: COLOR.WHITE,
        strokeColor: COLOR.BLACK,
        strokeWidth: isFocal ? 1.6 : 1.3,
        dashed: isInterface ? 1 : 0,
        dashPattern: isInterface ? '5 3' : '',
        fontFamily: FONT_MAIN,
        align: 'center',
        verticalAlign: 'middle',
        collapsible: 0,
      },
      'swimlane'
    );

    this.vertex(hdrHtml, clsStyle, x, y, w, totalH, { key });

    // Compartment 2: Attributes
    const attrLines = attrs.length
      ? attrs.map((a) => `<div style="height:${lineH}px;line-height:${lineH}px;white-space:nowrap;overflow:hidden;">${escText(a)}</div>`).join('')
      : `<div style="height:10px;"></div>`;
    this.vertex(
      `<div style="padding:4px 8px;font-family:${FONT_MONO};font-size:9.8px;color:${COLOR.INK_DARK};">${attrLines}</div>`,
      styleStr(
        {
          html: 1,
          align: 'left',
          verticalAlign: 'top',
          fillColor: 'none',
          strokeColor: 'none',
          connectable: 0,
          overflow: 'hidden',
        },
        'text'
      ),
      0,
      headerH,
      w,
      attrH,
      { key: `${key}_attrs`, parent: key, trackBox: false, exact: true }
    );

    // Hairline divider between Attributes and Operations
    this.vertex(
      '',
      styleStr({ strokeWidth: 1, strokeColor: COLOR.BLACK, fillColor: 'none', connectable: 0, html: 1 }, 'line'),
      0,
      headerH + attrH - 2,
      w,
      4,
      { key: `${key}_div`, parent: key, trackBox: false, exact: true }
    );

    // Compartment 3: Operations
    const opLines = ops.length
      ? ops.map((o) => `<div style="height:${lineH}px;line-height:${lineH}px;white-space:nowrap;overflow:hidden;">${escText(o)}</div>`).join('')
      : `<div style="height:10px;"></div>`;
    this.vertex(
      `<div style="padding:4px 8px;font-family:${FONT_MONO};font-size:9.8px;color:${COLOR.BLACK};">${opLines}</div>`,
      styleStr(
        {
          html: 1,
          align: 'left',
          verticalAlign: 'top',
          fillColor: 'none',
          strokeColor: 'none',
          connectable: 0,
          overflow: 'hidden',
        },
        'text'
      ),
      0,
      headerH + attrH,
      w,
      totalH - headerH - attrH,
      { key: `${key}_ops`, parent: key, trackBox: false, exact: true }
    );

    return { id: this.ids.get(key), x: g4(x), y: g4(y), w: g4(w), h: totalH };
  }

  validate() {
    const errors = [];
    const nodes = [...this.boxes.entries()].filter(([, b]) => b.layer === 'nodes');
    for (const [k, b] of nodes) {
      if (b.x < 8 || b.y < 60 || b.x + b.w > this.width - 8 || b.y + b.h > this.height - 76) {
        errors.push(`[Bounds] Node "${k}" (${b.x},${b.y},${b.w}x${b.h}) exceeds safe area of ${this.width}x${this.height}`);
      }
    }
    for (let i = 0; i < nodes.length; i++) {
      for (let j = i + 1; j < nodes.length; j++) {
        const [ka, a] = nodes[i];
        const [kb, b] = nodes[j];
        const overlapX = a.x < b.x + b.w && a.x + a.w > b.x;
        const overlapY = a.y < b.y + b.h && a.y + a.h > b.y;
        if (overlapX && overlapY) {
          errors.push(`[Overlap] Nodes "${ka}" and "${kb}" overlap!`);
        }
      }
    }
    return errors;
  }

  toXml() {
    const ordered = [
      ...this.layers.zones,
      ...this.layers.edges,
      ...this.layers.nodes,
      ...this.layers.chrome,
    ].join('\n        ');

    return `  <diagram id="${escXml(this.id)}" name="${escXml(this.name)}">
    <mxGraphModel dx="1422" dy="820" grid="1" gridSize="4" guides="1" tooltips="1" connect="1" arrows="1" fold="1" page="1" pageScale="1" pageWidth="${this.width}" pageHeight="${this.height}" math="0" shadow="0">
      <root>
        <mxCell id="0"/>
        <mxCell id="1" parent="0"/>
        ${ordered}
      </root>
    </mxGraphModel>
  </diagram>`;
  }
}

// === UML 2.5 SEQUENCE DIAGRAM BUILDER (≤ 6 lifelines, zero overlaps, clean fragments) ===
class SequenceBuilder {
  constructor(page, lifelines, opts = {}) {
    this.page = page;
    this.lifelines = lifelines; // [{ key, stereo, name, status?, actor? }]
    this.topY = opts.topY ?? 88;
    this.boxW = opts.boxW ?? 172;
    this.boxH = opts.boxH ?? 52;
    this.marginX = opts.marginX ?? 44;
    this.stepY = opts.stepY ?? 40;
    this.curY = this.topY + this.boxH + 28;
    this.cx = new Map();

    const usableW = page.width - 2 * this.marginX;
    const n = lifelines.length;
    const span = n > 1 ? (usableW - this.boxW) / (n - 1) : 0;

    lifelines.forEach((lf, i) => {
      const bx = g4(this.marginX + i * span);
      const centerX = bx + Math.round(this.boxW / 2);
      this.cx.set(lf.key, centerX);

      const isSandbox = lf.status === 'sandbox';
      const isHighlight = lf.highlight;
      const html =
        `<div style="line-height:1.25;">` +
        (lf.stereo ? `<div style="font-size:9.5px;color:${isHighlight ? '#E5E7EB' : COLOR.INK_SUB};">«${escText(lf.stereo)}»</div>` : '') +
        `<div style="font-size:11.5px;font-weight:700;color:${isHighlight ? COLOR.WHITE : COLOR.BLACK};">${escText(lf.name)}</div>` +
        `</div>`;

      page.vertex(
        html,
        STYLES.box({
          rounded: 0,
          fill: isHighlight ? COLOR.BLACK : lf.stereo === 'external' || isSandbox ? COLOR.GRAY_TINT : COLOR.WHITE,
          status: lf.status,
          strokeWidth: 1.4,
        }),
        bx,
        this.topY,
        this.boxW,
        this.boxH,
        { key: `lf_${lf.key}`, layer: 'nodes', trackBox: false }
      );
    });
  }

  /** Vẽ đường lifeline dọc kéo xuống cuối (gọi ở cuối cùng sau khi đã vẽ hết messages) */
  finishLifelines() {
    const endY = Math.min(this.page.height - 92, Math.max(this.curY + 24, this.page.height - 104));
    for (const lf of this.lifelines) {
      const x = this.cx.get(lf.key);
      this.page.freeEdge(
        x,
        this.topY + this.boxH,
        x,
        endY,
        styleStr({
          edgeStyle: 'none',
          html: 1,
          strokeColor: COLOR.BORDER_MUTED,
          strokeWidth: 1,
          dashed: 1,
          dashPattern: '5 4',
          endArrow: 'none',
        }),
        { layer: 'zones', prepend: true }
      );
    }
  }

  /** Thêm activation bar trên 1 lifeline từ yStart tới yEnd (nằm trên lifeline, dưới edges/labels) */
  activation(key, yStart, yEnd, depth = 0) {
    const x = this.cx.get(key) - 5 + depth * 5;
    this.page.vertex(
      '',
      styleStr({
        rounded: 0,
        fillColor: depth > 0 ? COLOR.WHITE : COLOR.GRAY_HEADER,
        strokeColor: COLOR.BLACK,
        strokeWidth: 1,
        html: 1,
      }),
      x,
      yStart,
      10,
      Math.max(16, yEnd - yStart),
      { layer: 'zones', rawHtml: false, exact: true, trackBox: false }
    );
  }

  /** Vẽ thông điệp giữa 2 lifeline */
  msg(fromKey, toKey, label, opts = {}) {
    const y = opts.y ?? this.curY;
    const x1 = this.cx.get(fromKey);
    const x2 = this.cx.get(toKey);
    const dir = x2 >= x1 ? 1 : -1;

    if (fromKey === toKey) {
      // Self-call sạch bên phải lifeline, nhãn đặt hẳn sang phải không đè lên lifeline
      const loopW = 36;
      const loopH = 24;
      const st = styleStr({
        edgeStyle: 'none',
        rounded: 1,
        arcSize: 4,
        html: 1,
        strokeColor: COLOR.BLACK,
        strokeWidth: 1.2,
        endArrow: 'block',
        endFill: 1,
        endSize: 6,
      });
      this.page.freeEdge(x1 + 5, y, x1 + 5, y + loopH, st, {
        points: [
          [x1 + 5 + loopW, y],
          [x1 + 5 + loopW, y + loopH],
        ],
        layer: 'edges',
      });
      this.page.vertex(
        escText(label),
        styleStr(
          {
            html: 1,
            align: 'left',
            verticalAlign: 'middle',
            fillColor: COLOR.WHITE,
            strokeColor: 'none',
            fontFamily: FONT_MAIN,
            fontSize: 10,
            fontColor: COLOR.BLACK,
          },
          'text'
        ),
        x1 + loopW + 10,
        y - 2,
        210,
        loopH + 4,
        { layer: 'chrome', exact: true, trackBox: false }
      );
      if (opts.y === undefined) this.curY += this.stepY + 6;
      return y;
    }

    const isReturn = opts.kind === 'return';
    const isAsync = opts.kind === 'async';
    const isBold = opts.bold === true;
    const st = styleStr({
      edgeStyle: 'none',
      html: 1,
      strokeColor: opts.status === 'planned' ? COLOR.INK_MUTED : COLOR.BLACK,
      strokeWidth: isBold ? 1.8 : 1.2,
      dashed: isReturn || opts.dashed ? 1 : 0,
      dashPattern: '5 3',
      endArrow: isReturn || isAsync ? 'open' : 'block',
      endFill: isReturn || isAsync ? 0 : 1,
      endSize: 7,
      fontFamily: FONT_MAIN,
      fontSize: 10,
      fontStyle: isBold ? 1 : 0,
      fontColor: COLOR.BLACK,
      labelBackgroundColor: COLOR.WHITE,
      labelBorderColor: 'none',
    });

    this.page.freeEdge(x1 + dir * 5, y, x2 - dir * 5, y, st, {
      label,
      rawHtml: false,
      offset: [0, -11],
      layer: 'edges',
    });

    if (opts.y === undefined) this.curY += opts.gap ?? this.stepY;
    return y;
  }

  /** Vẽ Combined Fragment (alt / opt / loop / par) chuẩn UML 2.5 không bao giờ đè guard */
  fragment(operator, guardText, fromIdx, toIdx, yTop, yBot, dividers = []) {
    const xLeft = this.cx.get(this.lifelines[fromIdx].key) - Math.round(this.boxW / 2) + 8;
    const xRight = this.cx.get(this.lifelines[toIdx].key) + Math.round(this.boxW / 2) - 8;
    const w = xRight - xLeft;
    const h = yBot - yTop;

    // Outer frame
    this.page.vertex(
      '',
      styleStr({
        rounded: 0,
        fillColor: 'none',
        strokeColor: COLOR.BLACK,
        strokeWidth: 1.2,
        html: 1,
      }),
      xLeft,
      yTop,
      w,
      h,
      { layer: 'zones', rawHtml: false, exact: true, trackBox: false }
    );

    // Operator pentagon/tag at top-left
    const tabW = Math.max(48, operator.length * 9 + 20);
    this.page.vertex(
      `<b>${escText(operator)}</b>`,
      styleStr({
        rounded: 0,
        fillColor: COLOR.GRAY_HEADER,
        strokeColor: COLOR.BLACK,
        strokeWidth: 1.2,
        fontFamily: FONT_MAIN,
        fontSize: 10,
        fontColor: COLOR.BLACK,
        align: 'center',
        verticalAlign: 'middle',
        html: 1,
      }),
      xLeft,
      yTop,
      tabW,
      20,
      { layer: 'chrome', exact: true, trackBox: false }
    );

    // Guard label placed cleanly to the RIGHT of the tab (tight box so it never masks messages below)
    if (guardText) {
      const gw = Math.min(w - tabW - 16, Math.max(96, Math.round(guardText.length * 6.5) + 18));
      this.page.vertex(
        `[${escText(guardText)}]`,
        styleStr(
          {
            html: 1,
            align: 'left',
            verticalAlign: 'middle',
            fillColor: COLOR.WHITE,
            strokeColor: 'none',
            fontFamily: FONT_MAIN,
            fontSize: 10,
            fontStyle: 1,
            fontColor: COLOR.INK_DARK,
          },
          'text'
        ),
        xLeft + tabW + 8,
        yTop + 1,
        gw,
        18,
        { layer: 'chrome', exact: true, trackBox: false }
      );
    }

    // Else / branch dividers inside `alt`
    for (const div of dividers) {
      this.page.freeEdge(
        xLeft,
        div.y,
        xRight,
        div.y,
        styleStr({
          edgeStyle: 'none',
          strokeColor: COLOR.BLACK,
          strokeWidth: 1,
          dashed: 1,
          dashPattern: '5 3',
          endArrow: 'none',
          html: 1,
        }),
        { layer: 'zones' }
      );
      if (div.guard) {
        const dgw = Math.min(w - 20, Math.max(96, Math.round(div.guard.length * 6.5) + 18));
        this.page.vertex(
          `[${escText(div.guard)}]`,
          styleStr(
            {
              html: 1,
              align: 'left',
              verticalAlign: 'middle',
              fillColor: COLOR.WHITE,
              strokeColor: 'none',
              fontFamily: FONT_MAIN,
              fontSize: 10,
              fontStyle: 1,
              fontColor: COLOR.INK_DARK,
            },
            'text'
          ),
          xLeft + 10,
          div.y + 3,
          dgw,
          18,
          { layer: 'chrome', exact: true, trackBox: false }
        );
      }
    }
  }
}

// === MULTI-PAGE .DRAWIO FILE ===
class DrawioFile {
  constructor() {
    this.pages = [];
  }

  addPage(page) {
    this.pages.push(page);
    return page;
  }

  validateAll() {
    const allErrors = [];
    for (const p of this.pages) {
      const errs = p.validate();
      for (const e of errs) allErrors.push(`[Page: ${p.name}] ${e}`);
    }
    return allErrors;
  }

  toXml() {
    const body = this.pages.map((p) => p.toXml()).join('\n');
    return `<mxfile host="app.diagrams.net" modified="${new Date().toISOString()}" agent="CrabShare-DiagramEngine-v4" version="24.7.0" type="device">\n${body}\n</mxfile>\n`;
  }

  writeTo(filePath) {
    const errs = this.validateAll();
    fs.mkdirSync(path.dirname(filePath), { recursive: true });
    fs.writeFileSync(filePath, this.toXml(), 'utf8');
    return errs;
  }
}

module.exports = {
  COLOR,
  FONT_MAIN,
  FONT_MONO,
  META_VERSION,
  STYLES,
  styleStr,
  escXml,
  escAttrHtml,
  escText,
  g4,
  fan,
  DiagramPage,
  SequenceBuilder,
  DrawioFile,
};
