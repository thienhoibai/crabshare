'use strict';
/**
 * CrabShare Logical ERD (3NF) & Physical Database Schema (TPH · 39 Tables)
 * v4.2 — Pure Monochrome · Crow's Foot · 100% English · develop@ceb45b2 (V001–V053)
 *
 * Kiến trúc dữ liệu 2 tầng chuẩn học thuật:
 *  - CrabShare_Logical_ERD.drawio  (9 trang: Fig 4.6 Core 3NF + Fig 4.6.1..4.6.8)
 *      Đọc từ .cache/schema-v34-logical.json (88 thực thể chuẩn hóa 3NF, bao gồm app_user.google_subject V034, 3 PartyTypes V035)
 *  - CrabShare_Physical_ERD.drawio (9 trang: Fig 4.7 Overview 39 tables + Fig 4.7.1..4.7.8)
 *      Đọc TRỰC TIẾP 100% từ .cache/schema-v53-physical.json (V001–V053):
 *      Chính xác 39 bảng SQL Server = 21 bảng độc lập + 18 bảng gộp TPH (*_record / grading_rule) · 16 Triggers · 4 Views!
 */

const fs = require('fs');
const path = require('path');
const {
  COLOR,
  STYLES,
  DiagramPage,
  DrawioFile,
} = require('./lib');

const LOGICAL_SNAP = JSON.parse(
  fs.readFileSync(path.join(__dirname, '.cache', 'schema-v34-logical.json'), 'utf8')
);
const PHYSICAL_SNAP = JSON.parse(
  fs.readFileSync(path.join(__dirname, '.cache', 'schema-v53-physical.json'), 'utf8')
);

const LOGICAL_SCHEMA = LOGICAL_SNAP.tables;
const PHYSICAL_SCHEMA = PHYSICAL_SNAP.tables;

// Chuyển snake_case -> PascalCase cho Logical ERD
function toPascal(s) {
  return s
    .split('_')
    .map((w) => w.charAt(0).toUpperCase() + w.slice(1))
    .join('');
}

// Quy đổi kiểu SQL Server -> kiểu dữ liệu logic gọn đẹp cho Logical ERD
function toLogicalType(sqlType, colName) {
  const t = String(sqlType || '').toUpperCase();
  if (colName === 'id' || /_id$/.test(colName)) return 'ID';
  if (t.startsWith('DECIMAL') || t.startsWith('NUMERIC')) return 'Decimal';
  if (t.startsWith('BIGINT') || t.startsWith('INT') || t.startsWith('SMALLINT') || t.startsWith('TINYINT')) return 'Integer';
  if (t.startsWith('BIT')) return 'Boolean';
  if (t.startsWith('DATETIMEOFFSET') || t.startsWith('DATETIME')) return 'DateTime';
  if (t === 'DATE') return 'Date';
  if (t === 'COMPUTED') return 'Computed';
  if (/_json$/i.test(colName)) return 'JSON';
  if (/status|type|kind|role|mode|verdict|choice|reason|flag/i.test(colName)) return 'Enum';
  return 'String';
}

// Rút gọn kiểu SQL cho Physical ERD vừa cột mà vẫn giữ nguyên độ chính xác SQL Server
function shortSqlType(sqlType, notNull) {
  const t = String(sqlType || '')
    .toUpperCase()
    .replace('DATETIMEOFFSET(0)', 'DATETIMEOFFSET')
    .replace('DATETIMEOFFSET(3)', 'DATETIMEOFFSET')
    .replace('DATETIMEOFFSET(7)', 'DATETIMEOFFSET')
    .replace('UNIQUEIDENTIFIER', 'GUID');
  return notNull ? `${t} NN` : t;
}

/**
 * Chọn cột hiển thị tối ưu cho mỗi bảng:
 * - Luôn ưu tiên PK -> record_type (TPH) -> FK -> UQ -> legacy_id -> status/code/amount
 * - Rút gọn cột phụ bằng `… (+N more cols)` để luôn vừa khổ in A4
 */
function selectColumns(schemaMap, tableName, mode, maxCols = 10) {
  const tbl = schemaMap[tableName];
  if (!tbl) throw new Error(`Missing table in ${mode} schema: ${tableName}`);
  const cols = tbl.columns;

  const score = (c, idx) => {
    if (c.pk) return 0;
    if (c.name === 'record_type') return 0.5;
    if (c.fk) return 1;
    if (c.uq) return 2;
    if (c.name === 'legacy_id') return 2.5;
    if (/google_subject|code|no|status|mode|type|kind|role|amount|price|qty|quantity|weight|grade|pool|rate|hash/i.test(c.name)) return 3;
    return 4 + idx / 1000;
  };

  const ordered = [...cols]
    .map((c, idx) => ({ ...c, _s: score(c, idx), _i: idx }))
    .sort((a, b) => a._s - b._s || a._i - b._i);

  const picked = ordered.slice(0, maxCols);
  const hiddenCount = cols.length - picked.length;

  const rows = picked.map((c) => {
    const tags = [];
    if (c.pk) tags.push('PK');
    if (c.name === 'record_type') tags.push('TPH');
    if (c.fk) tags.push('FK');
    if (c.uq && !c.pk) tags.push('UQ');
    return {
      tag: tags.join(','),
      name: mode === 'logical' ? toPascal(c.name) : c.name,
      type: mode === 'logical' ? toLogicalType(c.type, c.name) : shortSqlType(c.type, c.notNull),
      pk: c.pk,
    };
  });

  if (hiddenCount > 0) {
    rows.push({
      tag: '',
      name: `… (+${hiddenCount} more cols)`,
      type: `total ${cols.length}`,
      pk: false,
    });
  }
  return rows;
}

// =========================================================================
// 1. LOGICAL 3NF AREAS (88 ACTIVE ENTITIES — Fig 4.6.1 .. Fig 4.6.8)
// =========================================================================
const LOGICAL_AREAS = [
  {
    code: 'A',
    name: 'Identity, Unified Party, Sites & QR KYC',
    sub: '16 3NF entities (V001, V018, V027, V032, V033, V034 Google OIDC, V035 3 PartyTypes)',
    tables: [
      { t: 'party', core: true, col: 1, row: 0, maxCols: 9 },
      { t: 'app_user', core: true, col: 0, row: 0, maxCols: 9 },
      { t: 'app_user_role', col: 0, row: 1, maxCols: 6 },
      { t: 'partner_role', col: 2, row: 0, maxCols: 7 },
      { t: 'party_site', col: 3, row: 0, maxCols: 8 },
      { t: 'party_document', col: 2, row: 1, maxCols: 7 },
      { t: 'related_party', col: 1, row: 1, maxCols: 7 },
      { t: 'operator', col: 3, row: 1, maxCols: 8 },
      { t: 'operator_member', col: 3, row: 2, maxCols: 6 },
      { t: 'investor', col: 0, row: 2, maxCols: 6 },
      { t: 'customer', col: 1, row: 2, maxCols: 6 },
      { t: 'kyc_check', col: 2, row: 2, maxCols: 7 },
      { t: 'kyc_handoff', col: 0, row: 3, maxCols: 7 },
      { t: 'payout_account', col: 1, row: 3, maxCols: 7 },
      { t: 'customer_address', col: 2, row: 3, maxCols: 6 },
      { t: 'platform_parameter', col: 3, row: 3, maxCols: 7 },
    ],
    maxRows: 4,
    cols: 4,
  },
  {
    code: 'B',
    name: 'Commercial Batch, Cost Plan, Pricing & SKU Offers',
    sub: '9 3NF entities (V001, V008, V009, V018, V019, V023, V025, V028)',
    tables: [
      { t: 'batch', core: true, col: 1, row: 0, maxCols: 14 },
      { t: 'batch_participant', col: 0, row: 0, maxCols: 7 },
      { t: 'remuneration_tier', col: 0, row: 1, maxCols: 7 },
      { t: 'standard_cost_version', core: true, col: 0, row: 2, maxCols: 8 },
      { t: 'standard_cost_item', col: 1, row: 2, maxCols: 8 },
      { t: 'standard_cost_tranche_plan', col: 2, row: 2, maxCols: 8 },
      { t: 'cost_actual', col: 2, row: 1, maxCols: 8 },
      { t: 'offer', core: true, col: 2, row: 0, maxCols: 9 },
      { t: 'product_specification', col: 3, row: 0, maxCols: 8 },
    ],
    maxRows: 3,
    cols: 4,
  },
  {
    code: 'C',
    name: 'Fundraising, Contracts, Payments & Disbursements',
    sub: '12 3NF entities (V001, V009, V019, V024, V025, V026)',
    tables: [
      { t: 'risk_disclosure', col: 0, row: 0, maxCols: 6 },
      { t: 'risk_acknowledgement', col: 0, row: 1, maxCols: 6 },
      { t: 'batch_account', core: true, col: 1, row: 0, maxCols: 7 },
      { t: 'contribution', core: true, col: 1, row: 1, maxCols: 9 },
      { t: 'capital_share', col: 1, row: 2, maxCols: 7 },
      { t: 'contract_template', col: 2, row: 0, maxCols: 7 },
      { t: 'investment_contract', core: true, col: 2, row: 1, maxCols: 9 },
      { t: 'contract_signature', col: 2, row: 2, maxCols: 7 },
      { t: 'payment_request', col: 3, row: 0, maxCols: 9 },
      { t: 'provider_transaction', col: 3, row: 1, maxCols: 8 },
      { t: 'payment_application', col: 3, row: 2, maxCols: 7 },
      { t: 'disbursement_tranche', col: 0, row: 2, maxCols: 9 },
    ],
    maxRows: 3,
    cols: 4,
  },
  {
    code: 'D',
    name: 'Sourcing, Incoming QC & Crab Unit Inventory',
    sub: '7 3NF entities (V021, V028)',
    tables: [
      { t: 'procurement_order', core: true, col: 0, row: 0, maxCols: 9 },
      { t: 'supply_lot', col: 1, row: 0, maxCols: 9 },
      { t: 'goods_receipt', core: true, col: 2, row: 0, maxCols: 9 },
      { t: 'qc_assignment', col: 0, row: 1, maxCols: 8 },
      { t: 'qc_inspection', col: 1, row: 1, maxCols: 10 },
      { t: 'crab_unit', core: true, col: 2, row: 1, maxCols: 11 },
      { t: 'inventory_event', col: 2, row: 2, maxCols: 8 },
    ],
    maxRows: 3,
    cols: 3,
  },
  {
    code: 'E',
    name: 'Grading Standards (T/SCFA 0014-2024), GradeAI & QC Decisions',
    sub: '7 3NF entities (V022, V023)',
    tables: [
      { t: 'grading_standard', col: 0, row: 0, maxCols: 7 },
      { t: 'grade_rule_set', core: true, col: 1, row: 0, maxCols: 8 },
      { t: 'grade_rule', col: 2, row: 0, maxCols: 10 },
      { t: 'measurement_session', core: true, col: 0, row: 1, maxCols: 10 },
      { t: 'ai_inference', col: 1, row: 1, maxCols: 10 },
      { t: 'measurement_value', col: 1, row: 2, maxCols: 8 },
      { t: 'grade_decision', core: true, col: 2, row: 1, maxCols: 12 },
    ],
    maxRows: 3,
    cols: 3,
  },
  {
    code: 'F',
    name: 'Holding, Care Logs, IoT Devices, Evidence & Alerts',
    sub: '18 3NF entities (V001, V007, V014, V017, V021, V022, V025, V029–V031)',
    tables: [
      { t: 'holding_operation', core: true, col: 0, row: 0, maxCols: 7 },
      { t: 'physical_slot', col: 1, row: 0, maxCols: 7 },
      { t: 'slot_allocation', col: 2, row: 0, maxCols: 6 },
      { t: 'box_assignment', core: true, col: 3, row: 0, maxCols: 8 },
      { t: 'production_log', col: 0, row: 1, maxCols: 8 },
      { t: 'production_threshold_version', col: 1, row: 1, maxCols: 7 },
      { t: 'evidence', core: true, col: 2, row: 1, maxCols: 9 },
      { t: 'capture_request', col: 3, row: 1, maxCols: 7 },
      { t: 'evidence_detection', col: 2, row: 2, maxCols: 7 },
      { t: 'evidence_review', col: 3, row: 2, maxCols: 7 },
      { t: 'site_visit_report', col: 0, row: 2, maxCols: 8 },
      { t: 'alert', col: 1, row: 2, maxCols: 8 },
      { t: 'device', core: true, col: 0, row: 3, maxCols: 9 },
      { t: 'device_message', col: 1, row: 3, maxCols: 7 },
      { t: 'device_image', col: 2, row: 3, maxCols: 7 },
      { t: 'water_reading', col: 3, row: 3, maxCols: 7 },
    ],
    extraNote: 'Also in Logical Area F: DeviceCalibration & DeviceCommand (merged into dbo.device_record in Physical Fig 4.7.6).',
    maxRows: 4,
    cols: 4,
  },
  {
    code: 'G',
    name: 'B2B Pre-Orders, Delivery Tranches, 2-Weigh Shipments & Claims',
    sub: '11 3NF entities (V001, V010, V020, V024)',
    tables: [
      { t: 'sales_order', core: true, col: 0, row: 0, maxCols: 12 },
      { t: 'sales_order_line', col: 1, row: 0, maxCols: 9 },
      { t: 'delivery_tranche', core: true, col: 2, row: 0, maxCols: 8 },
      { t: 'delivery_tranche_line', col: 3, row: 0, maxCols: 7 },
      { t: 'inventory_allocation', col: 3, row: 1, maxCols: 8 },
      { t: 'shipment', core: true, col: 2, row: 1, maxCols: 9 },
      { t: 'shipment_line', col: 2, row: 2, maxCols: 8 },
      { t: 'delivery_acceptance', col: 1, row: 1, maxCols: 9 },
      { t: 'invoice', col: 0, row: 1, maxCols: 8 },
      { t: 'claim', col: 1, row: 2, maxCols: 9 },
      { t: 'order_rating', col: 0, row: 2, maxCols: 6 },
    ],
    maxRows: 3,
    cols: 4,
  },
  {
    code: 'H',
    name: 'Revenue Lines, Collective Decisions, Settlement, Payouts & Audit',
    sub: '8 3NF entities (V001, V024, V025)',
    tables: [
      { t: 'revenue_line', core: true, col: 0, row: 0, maxCols: 9 },
      { t: 'settlement', core: true, col: 1, row: 0, maxCols: 14 },
      { t: 'settlement_line', col: 2, row: 0, maxCols: 9 },
      { t: 'settlement_feedback', col: 2, row: 1, maxCols: 8 },
      { t: 'payment_instruction', col: 1, row: 2, maxCols: 9 },
      { t: 'collective_decision', core: true, col: 0, row: 1, maxCols: 9 },
      { t: 'vote', col: 0, row: 2, maxCols: 7 },
      { t: 'audit_log', col: 2, row: 2, maxCols: 9 },
    ],
    maxRows: 3,
    cols: 3,
  },
];

// =========================================================================
// 2. PHYSICAL SQL SERVER AREAS (EXACT 39 TABLES — V001–V053 · Fig 4.7.1 .. 4.7.8)
//    9 (A) + 4 (B) + 4 (C) + 4 (D) + 3 (E) + 10 (F) + 3 (G) + 2 (H) = 39 tables!
// =========================================================================
const PHYSICAL_AREAS = [
  {
    code: 'A',
    name: 'Identity, Unified Party & User Records',
    sub: '9 SQL tables = 7 standalone + 2 TPH (V001, V018, V034 Google OIDC, V035 3 PartyTypes, V044–V045)',
    tables: [
      { t: 'app_user', core: true, col: 0, row: 0, maxCols: 10 },
      { t: 'party', core: true, col: 1, row: 0, maxCols: 10 },
      { t: 'party_record', col: 2, row: 0, maxCols: 11 },
      { t: 'user_record', col: 0, row: 1, maxCols: 11 },
      { t: 'investor', col: 1, row: 1, maxCols: 8 },
      { t: 'operator', col: 2, row: 1, maxCols: 10 },
      { t: 'customer', col: 0, row: 2, maxCols: 8 },
      { t: 'operator_member', col: 1, row: 2, maxCols: 8 },
      { t: 'platform_parameter', col: 2, row: 2, maxCols: 9 },
    ],
    extraNote: 'TPH tables: party_record [Role, Site, RelatedParty, Document] · user_record [Role, Address, KycCheck, KycHandoff, PayoutAccount].',
    maxRows: 3,
    cols: 3,
  },
  {
    code: 'B',
    name: 'Commercial Batch, Cost Records & Offer Records',
    sub: '4 SQL tables = 1 standalone + 3 TPH (V001, V019, V043, V046, V052)',
    tables: [
      { t: 'batch', core: true, col: 0, row: 0, maxCols: 16 },
      { t: 'batch_record', col: 1, row: 0, maxCols: 16 },
      { t: 'cost_record', col: 0, row: 1, maxCols: 15 },
      { t: 'offer_record', col: 1, row: 1, maxCols: 14 },
    ],
    extraNote: 'TPH: batch_record (7 types incl. Account, Participant, HoldingOp, CollectiveDecision, Vote) · cost_record (4 types · 3 lock triggers) · offer_record (Specification, Offer).',
    maxRows: 2,
    cols: 2,
  },
  {
    code: 'C',
    name: 'Fundraising, Contract Records & Payment Records',
    sub: '4 SQL tables = 2 standalone + 2 TPH (V001, V019, V047, V048)',
    tables: [
      { t: 'contribution', core: true, col: 0, row: 0, maxCols: 13 },
      { t: 'capital_share', core: true, col: 1, row: 0, maxCols: 11 },
      { t: 'contract_record', col: 0, row: 1, maxCols: 15 },
      { t: 'payment_record', col: 1, row: 1, maxCols: 15 },
    ],
    extraNote: 'TPH: contract_record (6 types: Contract, Template, Signature, RiskDisclosure/Ack, Offtake) · payment_record (5 types: Request, Instruction, Transaction, Application, Disbursement · cap trigger).',
    maxRows: 2,
    cols: 2,
  },
  {
    code: 'D',
    name: 'Sourcing, Incoming QC & Crab Unit Inventory',
    sub: '4 SQL tables = 1 standalone + 3 TPH (V021, V040–V042)',
    tables: [
      { t: 'supply_record', core: true, col: 0, row: 0, maxCols: 14 },
      { t: 'crab_unit', core: true, col: 1, row: 0, maxCols: 14 },
      { t: 'qc_record', col: 0, row: 1, maxCols: 14 },
      { t: 'inventory_record', col: 1, row: 1, maxCols: 14 },
    ],
    extraNote: 'TPH: supply_record (PO, SupplyLot, GoodsReceipt) · qc_record (Assignment, Inspection, SiteVisitReport · append-only trigger) · inventory_record (Event, BoxAssignment, Allocation · append-only trigger).',
    maxRows: 2,
    cols: 2,
  },
  {
    code: 'E',
    name: 'Grading Rules, GradeAI Measurement & QC Decisions',
    sub: '3 SQL tables = 1 standalone + 2 TPH (V022, V023, V037, V038)',
    tables: [
      { t: 'grading_rule', core: true, col: 0, row: 0, maxCols: 15 },
      { t: 'measurement_record', core: true, col: 1, row: 0, maxCols: 15 },
      { t: 'grade_decision', core: true, col: 2, row: 0, maxCols: 15 },
    ],
    extraNote: 'TPH: grading_rule (Standard, RuleSet, Rule · locked trigger) · measurement_record (Session, AiInference, Value · append-only trigger).',
    maxRows: 1,
    cols: 3,
  },
  {
    code: 'F',
    name: 'RAS Slots, IoT Devices, Evidence, Care & Compat Tables',
    sub: '10 SQL tables = 7 standalone (incl. 4 compat) + 3 TPH (V001, V015, V022, V036, V049, V053)',
    tables: [
      { t: 'physical_slot', core: true, col: 0, row: 0, maxCols: 9 },
      { t: 'slot_allocation', col: 1, row: 0, maxCols: 8 },
      { t: 'device', core: true, col: 2, row: 0, maxCols: 10 },
      { t: 'device_record', col: 3, row: 0, maxCols: 11 },
      { t: 'evidence_record', core: true, col: 0, row: 1, maxCols: 11 },
      { t: 'care_record', col: 1, row: 1, maxCols: 11 },
      { t: 'slot_event', col: 2, row: 1, maxCols: 8 },
      { t: 'slot_event_detail', col: 3, row: 1, maxCols: 8 },
      { t: 'crab_item', col: 0, row: 2, maxCols: 8 },
      { t: 'crab_tag', col: 1, row: 2, maxCols: 8 },
    ],
    extraNote: 'TPH: device_record (Command, Message, Image, WaterReading, Calibration) · evidence_record (Evidence, Detection, Review, CaptureRequest) · care_record (Log, Alert). 4 compat tables kept: slot_event*, crab_item, crab_tag.',
    maxRows: 3,
    cols: 4,
  },
  {
    code: 'G',
    name: 'B2B Pre-Orders, Sales Records & Delivery Records',
    sub: '3 SQL tables = 1 standalone + 2 TPH (V001, V020, V024, V039, V050)',
    tables: [
      { t: 'sales_order', core: true, col: 0, row: 0, maxCols: 15 },
      { t: 'sales_record', col: 1, row: 0, maxCols: 15 },
      { t: 'delivery_record', core: true, col: 2, row: 0, maxCols: 16 },
    ],
    extraNote: 'TPH: sales_record (Line, Claim, Rating, Revenue · append-only Revenue trigger) · delivery_record (Tranche, TrancheLine, Shipment, ShipmentLine, Acceptance, Invoice).',
    maxRows: 1,
    cols: 3,
  },
  {
    code: 'H',
    name: 'Settlement Records & Hash-Chained Audit Log',
    sub: '2 SQL tables = 1 standalone + 1 TPH (V001, V025, V051)',
    tables: [
      { t: 'settlement_record', core: true, col: 0, row: 0, maxCols: 16 },
      { t: 'audit_log', core: true, col: 1, row: 0, maxCols: 12 },
    ],
    extraNote: 'TPH: settlement_record (Settlement, Line, Feedback · 2 lock triggers). Related cross-area TPH tables: batch_record [CollectiveDecision, Vote], sales_record [Revenue], payment_record [Instruction]. All 18 TPH tables preserve legacy_id for audit_log continuity.',
    maxRows: 1,
    cols: 2,
  },
];

/** Xây 1 trang ERD chi tiết cho 1 Area (mode = 'logical' | 'physical') — có Grid Corridor Router 0 cắt hộp */
function buildAreaErdPage(area, areaIdx, mode) {
  const isPhys = mode === 'physical';
  const schemaMap = isPhys ? PHYSICAL_SCHEMA : LOGICAL_SCHEMA;
  const figPrefix = isPhys ? 'Figure 4.7' : 'Figure 4.6';
  const figNo = `${figPrefix}.${areaIdx + 1}`;
  const tabName = `${figNo} - ${isPhys ? 'Physical' : 'Logical'} ERD Area ${area.code}`;
  const snap4 = (v) => Math.round(v / 4) * 4;

  const numCols = area.cols;
  const maxRows = area.maxRows;
  const colW = numCols === 4 ? 336 : numCols === 3 ? 428 : 540;
  const gapX = numCols === 4 ? 104 : numCols === 3 ? 116 : 136;

  // Chuẩn bị cột hiển thị & ước lượng chiều cao từng bảng / từng hàng
  const rowHeights = new Array(maxRows).fill(0);
  const tableRowsMap = new Map();
  const gridMap = new Map(); // "c,r" -> tableName
  const metaMap = new Map(); // tableName -> { col, row }

  for (const item of area.tables) {
    const rows = selectColumns(schemaMap, item.t, mode, item.maxCols ?? 10);
    tableRowsMap.set(item.t, rows);
    const estH = snap4(44 + Math.ceil(rows.length * 20) + 28);
    if (estH > rowHeights[item.row]) rowHeights[item.row] = estH;
    gridMap.set(`${item.col},${item.row}`, item.t);
    metaMap.set(item.t, { col: item.col, row: item.row });
  }

  const presentSet = new Set(area.tables.map((x) => x.t));

  // Gom toàn bộ quan hệ FK nội vùng
  const pairEdges = new Map();
  for (const item of area.tables) {
    const tbl = schemaMap[item.t];
    for (const fk of tbl.fks) {
      if (!presentSet.has(fk.refTable) || fk.refTable === item.t) continue;
      const pk = `${item.t}->${fk.refTable}`;
      if (!pairEdges.has(pk)) pairEdges.set(pk, []);
      const list = pairEdges.get(pk);
      if (!list.some((x) => x.col === fk.col)) list.push(fk);
    }
  }

  const hasBoxBetweenRow = (r, c1, c2) => {
    const lo = Math.min(c1, c2);
    const hi = Math.max(c1, c2);
    for (let c = lo + 1; c < hi; c++) {
      if (gridMap.has(`${c},${r}`)) return true;
    }
    return false;
  };
  const hasBoxBetweenCol = (c, r1, r2) => {
    const lo = Math.min(r1, r2);
    const hi = Math.max(r1, r2);
    for (let r = lo + 1; r < hi; r++) {
      if (gridMap.has(`${c},${r}`)) return true;
    }
    return false;
  };

  // PASS 1: Phân loại toàn bộ cạnh để biết trước số track trong từng hành lang ngang/dọc
  const hTracks = Array.from({ length: maxRows + 1 }, () => []);
  const vTracks = Array.from({ length: numCols + 1 }, () => []);
  const edgeSpecs = [];

  for (const [pk, fkList] of pairEdges.entries()) {
    const [srcName, dstName] = pk.split('->');
    const isBidi = pairEdges.has(`${dstName}->${srcName}`);
    const s = metaMap.get(srcName);
    const d = metaMap.get(dstName);

    const mergedList =
      fkList.length > 2
        ? [{ col: `${fkList[0].col} (+${fkList.length - 1} FKs)`, refTable: dstName, _nullable: true }]
        : fkList;

    mergedList.forEach((fk, idx) => {
      const spec = {
        srcName,
        dstName,
        fk,
        idx,
        pairCount: mergedList.length,
        isBidi,
        s,
        d,
        kind: '',
        hIdx: -1,
        vIdx: -1,
        srcSide: '',
        dstSide: '',
      };

      if (s.row === d.row && !hasBoxBetweenRow(s.row, s.col, d.col)) {
        spec.kind = 'DIRECT_H';
        spec.srcSide = s.col < d.col ? 'right' : 'left';
        spec.dstSide = s.col < d.col ? 'left' : 'right';
      } else if (s.col === d.col && !hasBoxBetweenCol(s.col, s.row, d.row)) {
        spec.kind = 'DIRECT_V';
        spec.srcSide = s.row < d.row ? 'bottom' : 'top';
        spec.dstSide = s.row < d.row ? 'top' : 'bottom';
      } else if (s.row === d.row) {
        // Nhảy cóc cùng hàng (có bảng chắn ở giữa) -> vòng qua hành lang ngang trên/dưới
        spec.kind = 'CORRIDOR_H_JUMP';
        if (maxRows === 1) {
          spec.hIdx = 1;
          spec.srcSide = 'bottom';
          spec.dstSide = 'bottom';
        } else if (s.row === 0) {
          spec.hIdx = 0;
          spec.srcSide = 'top';
          spec.dstSide = 'top';
        } else {
          spec.hIdx = s.row + 1;
          spec.srcSide = 'bottom';
          spec.dstSide = 'bottom';
        }
        hTracks[spec.hIdx].push(spec);
      } else if (s.col === d.col) {
        // Nhảy cóc cùng cột (có bảng chắn ở giữa) -> vòng qua rãnh dọc trái/phải
        spec.kind = 'CORRIDOR_V_JUMP';
        if (s.col === 0) {
          spec.vIdx = 0;
          spec.srcSide = 'left';
          spec.dstSide = 'left';
        } else if (s.col === numCols - 1) {
          spec.vIdx = numCols;
          spec.srcSide = 'right';
          spec.dstSide = 'right';
        } else {
          spec.vIdx = s.col + 1;
          spec.srcSide = 'right';
          spec.dstSide = 'right';
        }
        vTracks[spec.vIdx].push(spec);
      } else if (Math.abs(s.row - d.row) === 1) {
        // Chéo cách 1 hàng -> đi qua hành lang ngang giữa 2 hàng (0 cắt hộp!)
        spec.kind = 'DIAG_1ROW';
        spec.hIdx = Math.max(s.row, d.row);
        spec.srcSide = s.row < d.row ? 'bottom' : 'top';
        spec.dstSide = s.row < d.row ? 'top' : 'bottom';
        hTracks[spec.hIdx].push(spec);
      } else {
        // Chéo xa >= 2 hàng -> hành lang ngang sát src + rãnh dọc sát dst (0 cắt hộp!)
        spec.kind = 'DIAG_MULTIROW';
        spec.hIdx = s.row < d.row ? s.row + 1 : s.row;
        spec.vIdx = s.col < d.col ? d.col : d.col + 1;
        spec.srcSide = s.row < d.row ? 'bottom' : 'top';
        spec.dstSide = s.col < d.col ? 'left' : 'right';
        hTracks[spec.hIdx].push(spec);
        vTracks[spec.vIdx].push(spec);
      }

      edgeSpecs.push(spec);
    });
  }

  // Tính kích thước lưới thoáng theo đúng nhu cầu hành lang thực tế
  const trackStepY = 16;
  const trackStepX = 16;
  const leftMargin = snap4(Math.max(40, 28 + vTracks[0].length * trackStepX));
  const rightMargin = snap4(Math.max(40, 28 + vTracks[numCols].length * trackStepX));
  const startX = leftMargin;

  // Tùy biến độ rộng từng khe dọc nội bộ nếu có nhiều track dọc đi qua
  const colGaps = [];
  for (let c = 0; c < numCols - 1; c++) {
    const vCount = vTracks[c + 1].length;
    colGaps.push(snap4(Math.max(gapX, 44 + vCount * trackStepX)));
  }
  const colX = [];
  let cx = startX;
  for (let c = 0; c < numCols; c++) {
    colX.push(cx);
    cx += colW + (c < numCols - 1 ? colGaps[c] : 0);
  }
  const W = Math.max(1280, snap4(cx + rightMargin));

  // Chiều cao hành lang trên cùng, giữa các hàng, và dưới cùng
  const topBand = hTracks[0].length > 0 ? snap4(28 + hTracks[0].length * trackStepY) : 0;
  const rowGaps = [];
  for (let r = 0; r < maxRows - 1; r++) {
    const hCount = hTracks[r + 1].length;
    rowGaps.push(snap4(Math.max(60, 32 + hCount * trackStepY)));
  }
  const bottomBand = hTracks[maxRows].length > 0 ? snap4(32 + hTracks[maxRows].length * trackStepY) : 0;

  const rowY = [];
  let curY = snap4(88 + topBand);
  for (let r = 0; r < maxRows; r++) {
    rowY.push(curY);
    curY += rowHeights[r] + (r < maxRows - 1 ? rowGaps[r] : 0);
  }

  const H = Math.max(isPhys && maxRows === 1 ? 660 : 800, snap4(curY + bottomBand + 96));
  const page = new DiagramPage(`fig-${isPhys ? '4-7' : '4-6'}-${area.code.toLowerCase()}`, tabName, W, H);

  page.addHeader(
    figNo,
    `${isPhys ? 'Physical Database Schema (TPH)' : 'Logical ERD (3NF)'} — Area ${area.code}: ${area.name}`,
    `${area.sub} · Extracted from SQL migrations ${isPhys ? 'V001–V053 (39 tables)' : 'V001–V035 (88 3NF entities)'} on develop@ceb45b2 · Crow's Foot`
  );

  const posMap = new Map();
  for (const item of area.tables) {
    const x = colX[item.col];
    const y = rowY[item.row];
    const rows = tableRowsMap.get(item.t);
    const tbl = schemaMap[item.t];
    const title = isPhys ? `dbo.${item.t}` : toPascal(item.t);
    let sub;
    if (isPhys) {
      if (tbl.recordTypes && tbl.recordTypes.length > 0) {
        const rtList = tbl.recordTypes.join(' · ');
        const shortRt = rtList.length > 38 ? `${tbl.recordTypes.length} record_types` : rtList;
        sub = `${tbl.migration} · TPH(${tbl.recordTypes.length}): ${shortRt} · ${tbl.columns.length} cols`;
      } else {
        sub = `${tbl.migration} · Standalone · ${tbl.columns.length} cols`;
      }
    } else {
      sub = `${tbl.columns.length} attributes`;
    }

    const box = page.addErTable(item.t, title, rows, x, y, colW, {
      core: item.core,
      subtitle: sub,
      hasTagCol: true,
      rowH: 18,
    });
    posMap.set(item.t, { ...box, col: item.col, row: item.row });
  }

  // Tính tọa độ Y cho từng track ngang và X cho từng track dọc
  const hTrackYMap = new Map();
  for (let hIdx = 0; hIdx <= maxRows; hIdx++) {
    const list = hTracks[hIdx];
    if (!list.length) continue;
    // Sắp xếp track theo độ dài nhịp ngang để giảm giao cắt (nhịp ngắn gần hộp hơn)
    list.sort((a, b) => Math.abs(a.s.col - a.d.col) - Math.abs(b.s.col - b.d.col));
    let bandStart;
    let bandHeight;
    if (hIdx === 0) {
      bandStart = 80;
      bandHeight = rowY[0] - 80;
    } else if (hIdx === maxRows) {
      bandStart = rowY[maxRows - 1] + rowHeights[maxRows - 1];
      bandHeight = bottomBand;
    } else {
      bandStart = rowY[hIdx - 1] + rowHeights[hIdx - 1];
      bandHeight = rowGaps[hIdx - 1];
    }
    const step = bandHeight / (list.length + 1);
    list.forEach((spec, i) => {
      hTrackYMap.set(spec, snap4(bandStart + step * (i + 1)));
    });
  }

  const vTrackXMap = new Map();
  for (let vIdx = 0; vIdx <= numCols; vIdx++) {
    const list = vTracks[vIdx];
    if (!list.length) continue;
    list.sort((a, b) => Math.abs(a.s.row - a.d.row) - Math.abs(b.s.row - b.d.row));
    let bandStart;
    let bandWidth;
    if (vIdx === 0) {
      bandStart = 12;
      bandWidth = startX - 12;
    } else if (vIdx === numCols) {
      bandStart = colX[numCols - 1] + colW;
      bandWidth = W - 12 - bandStart;
    } else {
      bandStart = colX[vIdx - 1] + colW;
      bandWidth = colGaps[vIdx - 1];
    }
    const step = bandWidth / (list.length + 1);
    list.forEach((spec, i) => {
      vTrackXMap.set(spec, snap4(bandStart + step * (i + 1)));
    });
  }

  // Port Allocator trên 4 mặt của mỗi bảng (sắp xếp theo vị trí đích để tránh chéo dây)
  const portRegistry = new Map(); // "tableName:side" -> array of { spec, isSrc, sortKey }
  const regPort = (tableName, side, spec, isSrc, sortKey) => {
    const k = `${tableName}:${side}`;
    if (!portRegistry.has(k)) portRegistry.set(k, []);
    portRegistry.get(k).push({ spec, isSrc, sortKey });
  };

  for (const spec of edgeSpecs) {
    if (spec.kind === 'DIRECT_H' || spec.kind === 'DIRECT_V') continue; // Direct edges tự căn thẳng 1:1
    const sBox = posMap.get(spec.srcName);
    const dBox = posMap.get(spec.dstName);
    const srcSort =
      spec.srcSide === 'top' || spec.srcSide === 'bottom'
        ? dBox.x + dBox.w / 2
        : dBox.y + dBox.h / 2;
    const dstSort =
      spec.dstSide === 'top' || spec.dstSide === 'bottom'
        ? sBox.x + sBox.w / 2
        : sBox.y + sBox.h / 2;
    regPort(spec.srcName, spec.srcSide, spec, true, srcSort);
    regPort(spec.dstName, spec.dstSide, spec, false, dstSort);
  }

  const portFracMap = new Map(); // key: `${idxSpec}:${isSrc?'s':'d'}` -> { frac, absCoord }
  const specIdMap = new Map(edgeSpecs.map((sp, i) => [sp, i]));

  for (const [k, entries] of portRegistry.entries()) {
    const [tableName, side] = k.split(':');
    const box = posMap.get(tableName);
    entries.sort((a, b) => a.sortKey - b.sortKey);
    const n = entries.length;
    const isHorizFace = side === 'top' || side === 'bottom';
    const lo = isHorizFace ? 0.16 : 0.24; // tránh vùng header đen (44px trên cùng) cho mặt left/right
    const hi = 0.84;
    entries.forEach((ent, i) => {
      const fracRaw = n === 1 ? (isHorizFace ? 0.5 : 0.54) : lo + ((hi - lo) * i) / (n - 1);
      const absCoord = isHorizFace
        ? snap4(box.x + box.w * fracRaw)
        : snap4(box.y + box.h * fracRaw);
      const exactFrac = isHorizFace
        ? Number(((absCoord - box.x) / box.w).toFixed(4))
        : Number(((absCoord - box.y) / box.h).toFixed(4));
      portFracMap.set(`${specIdMap.get(ent.spec)}:${ent.isSrc ? 's' : 'd'}`, {
        frac: exactFrac,
        abs: absCoord,
      });
    });
  }

  // PASS 2: Vẽ toàn bộ cạnh theo tuyến không cắt hộp
  for (const spec of edgeSpecs) {
    const { srcName, dstName, fk, idx, pairCount, isBidi, s, d, kind } = spec;
    const tbl = schemaMap[srcName];
    const srcPos = posMap.get(srcName);
    const dstPos = posMap.get(dstName);
    const sid = specIdMap.get(spec);
    const opts = { fontSize: 9.2, offset: [0, -10] };

    if (kind === 'DIRECT_H') {
      const slotShift = pairCount > 1 ? (idx === 0 ? -0.14 : 0.14) : 0;
      const baseFrac = isBidi ? (s.col < d.col ? 0.36 : 0.66) : 0.5;
      const frac = Math.min(0.86, Math.max(0.22, baseFrac + slotShift * (isBidi ? 0.65 : 1)));
      // Đồng bộ cùng cao độ Y tuyệt đối để mũi tên ngang thẳng tắp 100% dù 2 bảng cao lệch nhau
      const minH = Math.min(srcPos.h, dstPos.h);
      const sharedY = snap4(srcPos.y + Math.max(52, minH * frac));
      const exitY = Number(((sharedY - srcPos.y) / srcPos.h).toFixed(4));
      const entryY = Number(((sharedY - dstPos.y) / dstPos.h).toFixed(4));
      opts.exitX = s.col < d.col ? 1 : 0;
      opts.exitY = exitY;
      opts.entryX = s.col < d.col ? 0 : 1;
      opts.entryY = entryY;
      opts.offset = [0, -12];
    } else if (kind === 'DIRECT_V') {
      const slotShift = pairCount > 1 ? (idx === 0 ? -0.16 : 0.16) : 0;
      const baseFrac = isBidi ? (s.row < d.row ? 0.36 : 0.64) : 0.5;
      const frac = Math.min(0.84, Math.max(0.16, baseFrac + slotShift * (isBidi ? 0.65 : 1)));
      const sharedX = snap4(srcPos.x + srcPos.w * frac);
      const exactX = Number(((sharedX - srcPos.x) / srcPos.w).toFixed(4));
      opts.exitX = exactX;
      opts.exitY = s.row < d.row ? 1 : 0;
      opts.entryX = exactX;
      opts.entryY = s.row < d.row ? 0 : 1;
      opts.offset = [0, 0];
    } else if (kind === 'CORRIDOR_H_JUMP' || kind === 'DIAG_1ROW') {
      const sp = portFracMap.get(`${sid}:s`);
      const dp = portFracMap.get(`${sid}:d`);
      const laneY = hTrackYMap.get(spec);
      opts.exitX = sp.frac;
      opts.exitY = spec.srcSide === 'bottom' ? 1 : 0;
      opts.entryX = dp.frac;
      opts.entryY = spec.dstSide === 'bottom' ? 1 : 0;
      opts.points = [
        [sp.abs, laneY],
        [dp.abs, laneY],
      ];
      opts.offset = [0, -10];
    } else if (kind === 'CORRIDOR_V_JUMP') {
      const sp = portFracMap.get(`${sid}:s`);
      const dp = portFracMap.get(`${sid}:d`);
      const laneX = vTrackXMap.get(spec);
      opts.exitX = spec.srcSide === 'left' ? 0 : 1;
      opts.exitY = sp.frac;
      opts.entryX = spec.dstSide === 'left' ? 0 : 1;
      opts.entryY = dp.frac;
      opts.points = [
        [laneX, sp.abs],
        [laneX, dp.abs],
      ];
      opts.offset = [0, -8];
    } else if (kind === 'DIAG_MULTIROW') {
      const sp = portFracMap.get(`${sid}:s`);
      const dp = portFracMap.get(`${sid}:d`);
      const laneY = hTrackYMap.get(spec);
      const laneX = vTrackXMap.get(spec);
      opts.exitX = sp.frac;
      opts.exitY = spec.srcSide === 'bottom' ? 1 : 0;
      opts.entryX = spec.dstSide === 'left' ? 0 : 1;
      opts.entryY = dp.frac;
      opts.points = [
        [sp.abs, laneY],
        [laneX, laneY],
        [laneX, dp.abs],
      ];
      opts.offset = [0, -10];
    }

    const colMeta = tbl.columns.find((c) => c.name === fk.col);
    const isNullable = fk._nullable ?? (colMeta ? !colMeta.notNull : false);
    let fkLabel = '';
    if (isPhys) {
      const firstCol = fk.col.split(',')[0].trim();
      const isComp = fk.col.includes(',');
      fkLabel = isComp ? `${firstCol}+` : firstCol;
      if (kind === 'DIRECT_H' && fkLabel.length > 16) {
        fkLabel = fkLabel
          .replace(/measurement_session_id/g, 'meas_session_id')
          .replace(/destination_slot_allocation_id/g, 'dest_slot_alloc_id')
          .replace(/_version_id/g, '_ver_id')
          .replace(/_request_id/g, '_req_id')
          .replace(/_record_id/g, '_rec_id');
        opts.fontSize = 8.4;
        opts.offset = [0, -13];
      }
    }
    page.addCrowEdge(
      srcName,
      fk.refTable,
      'ERzeroToMany',
      isNullable ? 'ERzeroToOne' : 'ERmandOne',
      fkLabel,
      opts
    );
  }

  const extra = area.extraNote ? ` &nbsp;|&nbsp; ${area.extraNote}` : '';
  page.addBottomChrome(
    isPhys
      ? `<b>Physical Schema Legend (V001–V053):</b> <b>Black header</b> = Anchor table · <b>PK</b> = Primary Key · <b>TPH</b> = <code>record_type</code> discriminator · <b>FK / UQ / NN</b>.${extra}`
      : `<b>Logical ERD Legend (3NF):</b> <b>Black header</b> = Area anchor entity · <b>PK / FK / UQ</b> with platform-independent logical types (ID, String, Decimal, Integer, Boolean, DateTime, Enum, JSON).${extra}`
  );
  return page;
}

/** Xây trang Core Logical ERD Overview (Fig 4.6 — 30 thực thể lõi 3NF với PK/FK, kiểu logic & Crow's Foot) */
function buildLogicalCoreOverview() {
  const W = 1852;
  const H = 1172;
  const page = new DiagramPage('fig-4-6-lerd-overview', 'Figure 4.6 - Logical ERD Overview', W, H);

  page.addHeader(
    'Figure 4.6',
    'Core Logical ERD — 3NF Normalized Model (30 Core Entities · PK/FK & Logical Types)',
    'Resolves Conceptual M:N (Fig 3.8) via BatchParticipant, Offer & InventoryAllocation · Full 88 3NF entities in Fig 4.6.1–4.6.8 (mapped to 39 Physical TPH tables in Fig 4.7)'
  );

  page.vertex('AREA A · IDENTITY & PARTY (Fig 4.6.1 · 16)', STYLES.zone(), 36, 92, 384, 444, { key: 'zA', layer: 'zones', rawHtml: false, trackBox: false });
  page.vertex('AREA B · BATCH, COSTING & SKU (Fig 4.6.2 · 9)', STYLES.zone(), 444, 92, 644, 444, { key: 'zB', layer: 'zones', rawHtml: false, trackBox: false });
  page.vertex('AREA C · FUNDING & ESCROW (Fig 4.6.3 · 12)', STYLES.zone(), 1112, 92, 716, 444, { key: 'zC', layer: 'zones', rawHtml: false, trackBox: false });
  page.vertex('AREAS D & F · SOURCING, CRABUNIT & IOT (Fig 4.6.4/6 · 25)', STYLES.zone(), 36, 608, 764, 468, { key: 'zDF', layer: 'zones', rawHtml: false, trackBox: false });
  page.vertex('AREAS E & G · GRADING & B2B ORDERS (Fig 4.6.5/7 · 18)', STYLES.zone(), 824, 608, 656, 468, { key: 'zEG', layer: 'zones', rawHtml: false, trackBox: false });
  page.vertex('AREA H · VOTES & SETTLEMENT (8)', STYLES.zone(), 1504, 608, 324, 468, { key: 'zH', layer: 'zones', rawHtml: false, trackBox: false });

  const addEnt = (key, title, rows, x, y, w, core = false) =>
    page.addErTable(key, title, rows, x, y, w, { core, hasTagCol: true, rowH: 15 });

  // Area A
  addEnt('l_user', 'AppUser', [
    { tag: 'PK', name: 'UserId', type: 'ID', pk: true },
    { tag: 'FK', name: 'PartyId', type: 'ID' },
    { tag: 'UQ', name: 'Email', type: 'String' },
    { tag: 'UQ', name: 'GoogleSubject', type: 'String' },
  ], 48, 128, 170);
  addEnt('l_party', 'Party', [
    { tag: 'PK', name: 'PartyId', type: 'ID', pk: true },
    { tag: 'UQ', name: 'PartyCode', type: 'String' },
    { tag: '', name: 'PartyType (3)', type: 'Enum' },
    { tag: '', name: 'VerifyStatus', type: 'Enum' },
  ], 238, 128, 170, true);
  addEnt('l_kyc', 'KycHandoff', [
    { tag: 'PK', name: 'HandoffId', type: 'ID', pk: true },
    { tag: 'FK', name: 'UserId', type: 'ID' },
    { tag: '', name: 'TokenHash', type: 'String' },
    { tag: '', name: 'Status', type: 'Enum' },
  ], 48, 336, 170);
  addEnt('l_pdoc', 'PartyDocument', [
    { tag: 'PK', name: 'DocId', type: 'ID', pk: true },
    { tag: 'FK', name: 'PartyId', type: 'ID' },
    { tag: '', name: 'DocType', type: 'Enum' },
    { tag: '', name: 'FileUri', type: 'String' },
  ], 238, 336, 170);

  // Area B
  addEnt('l_part', 'BatchParticipant', [
    { tag: 'PK', name: 'ParticipantId', type: 'ID', pk: true },
    { tag: 'FK', name: 'BatchId', type: 'ID' },
    { tag: 'FK', name: 'PartyId', type: 'ID' },
    { tag: '', name: 'Role', type: 'Enum' },
  ], 460, 128, 180);
  addEnt('l_batch', 'Batch', [
    { tag: 'PK', name: 'BatchId', type: 'ID', pk: true },
    { tag: 'FK', name: 'OperatorId', type: 'ID' },
    { tag: 'FK', name: 'RuleSetId', type: 'ID' },
    { tag: 'UQ', name: 'BatchCode', type: 'String' },
    { tag: '', name: 'Mode / Status', type: 'Enum' },
  ], 664, 128, 192, true);
  addEnt('l_offer', 'Offer', [
    { tag: 'PK', name: 'OfferId', type: 'ID', pk: true },
    { tag: 'FK', name: 'BatchId', type: 'ID' },
    { tag: 'FK', name: 'SpecId', type: 'ID' },
    { tag: '', name: 'PricePerKg', type: 'Decimal' },
  ], 900, 128, 172);
  addEnt('l_costv', 'StandardCostVersion', [
    { tag: 'PK', name: 'CostVerId', type: 'ID', pk: true },
    { tag: 'FK', name: 'BatchId', type: 'ID' },
    { tag: 'UQ', name: 'VersionNo', type: 'Integer' },
    { tag: '', name: 'Status', type: 'Enum' },
  ], 460, 336, 180);
  addEnt('l_cact', 'CostActual', [
    { tag: 'PK', name: 'CostActualId', type: 'ID', pk: true },
    { tag: 'FK', name: 'BatchId', type: 'ID' },
    { tag: 'FK', name: 'CostItemId', type: 'ID' },
    { tag: '', name: 'Amount', type: 'Decimal' },
  ], 668, 356, 180);
  addEnt('l_spec', 'ProductSpecification', [
    { tag: 'PK', name: 'SpecId', type: 'ID', pk: true },
    { tag: 'UQ', name: 'SpecCode', type: 'String' },
    { tag: '', name: 'Size / Grade', type: 'Enum' },
    { tag: '', name: 'GradeRank', type: 'Integer' },
  ], 900, 336, 172);

  // Area C
  addEnt('l_contrib', 'Contribution', [
    { tag: 'PK', name: 'ContribId', type: 'ID', pk: true },
    { tag: 'FK', name: 'BatchId', type: 'ID' },
    { tag: 'FK', name: 'InvestorId', type: 'ID' },
    { tag: '', name: 'Amount / Status', type: 'Decimal' },
  ], 1132, 128, 200);
  addEnt('l_contract', 'InvestmentContract', [
    { tag: 'PK', name: 'ContractId', type: 'ID', pk: true },
    { tag: 'FK', name: 'ContribId', type: 'ID' },
    { tag: 'UQ', name: 'ContractNo', type: 'String' },
    { tag: '', name: 'Status', type: 'Enum' },
  ], 1376, 128, 200);
  addEnt('l_bacc', 'BatchAccount', [
    { tag: 'PK', name: 'AccountId', type: 'ID', pk: true },
    { tag: 'FK', name: 'BatchId', type: 'ID' },
    { tag: 'UQ', name: 'AccountNo', type: 'String' },
    { tag: '', name: 'Status', type: 'Enum' },
  ], 1132, 336, 200);
  addEnt('l_tranche', 'DisbursementTranche', [
    { tag: 'PK', name: 'TrancheId', type: 'ID', pk: true },
    { tag: 'FK', name: 'BatchId', type: 'ID' },
    { tag: '', name: 'Milestone', type: 'Enum' },
    { tag: '', name: 'Status', type: 'Enum' },
  ], 1376, 336, 200);
  addEnt('l_preq', 'PaymentRequest', [
    { tag: 'PK', name: 'PayReqId', type: 'ID', pk: true },
    { tag: 'FK', name: 'AccountId', type: 'ID' },
    { tag: '', name: 'Purpose', type: 'Enum' },
    { tag: '', name: 'Amount', type: 'Decimal' },
  ], 1616, 336, 196);

  // Areas D & F
  addEnt('l_po', 'ProcurementOrder', [
    { tag: 'PK', name: 'PoId', type: 'ID', pk: true },
    { tag: 'FK', name: 'BatchId', type: 'ID' },
    { tag: 'FK', name: 'SupplierId', type: 'ID' },
    { tag: '', name: 'Status', type: 'Enum' },
  ], 52, 640, 204);
  addEnt('l_gr', 'GoodsReceipt', [
    { tag: 'PK', name: 'ReceiptId', type: 'ID', pk: true },
    { tag: 'FK', name: 'SupplyLotId', type: 'ID' },
    { tag: '', name: 'AcceptedQty', type: 'Integer' },
    { tag: '', name: 'Status', type: 'Enum' },
  ], 296, 640, 204);
  addEnt('l_crab', 'CrabUnit', [
    { tag: 'PK', name: 'CrabUnitId', type: 'ID', pk: true },
    { tag: 'FK', name: 'BatchId', type: 'ID' },
    { tag: 'FK', name: 'ReceiptId', type: 'ID' },
    { tag: 'UQ', name: 'CrabCode', type: 'String' },
    { tag: '', name: 'InvStatus', type: 'Enum' },
  ], 544, 640, 236, true);
  addEnt('l_hold', 'HoldingOperation', [
    { tag: 'PK', name: 'HoldingId', type: 'ID', pk: true },
    { tag: 'FK', name: 'BatchId', type: 'ID' },
    { tag: '', name: 'StockedAt', type: 'DateTime' },
    { tag: '', name: 'Status', type: 'Enum' },
  ], 52, 868, 204);
  addEnt('l_dev', 'Device', [
    { tag: 'PK', name: 'DeviceId', type: 'ID', pk: true },
    { tag: 'FK', name: 'OperatorId', type: 'ID' },
    { tag: '', name: 'DeviceType', type: 'Enum' },
    { tag: '', name: 'Status', type: 'Enum' },
  ], 296, 868, 204);
  addEnt('l_evid', 'Evidence', [
    { tag: 'PK', name: 'EvidenceId', type: 'ID', pk: true },
    { tag: 'FK', name: 'BatchId', type: 'ID' },
    { tag: 'FK', name: 'CrabUnitId', type: 'ID' },
    { tag: '', name: 'Sha256 / Status', type: 'String' },
  ], 544, 868, 236);

  // Areas E & G
  addEnt('l_mses', 'MeasurementSession', [
    { tag: 'PK', name: 'SessionId', type: 'ID', pk: true },
    { tag: 'FK', name: 'CrabUnitId', type: 'ID' },
    { tag: 'FK', name: 'DeviceId', type: 'ID' },
    { tag: '', name: 'Status', type: 'Enum' },
  ], 840, 640, 196);
  addEnt('l_gdec', 'GradeDecision', [
    { tag: 'PK', name: 'DecisionId', type: 'ID', pk: true },
    { tag: 'FK', name: 'SessionId', type: 'ID' },
    { tag: 'FK', name: 'RuleSetId', type: 'ID' },
    { tag: '', name: 'FinalGrade', type: 'Enum' },
  ], 840, 868, 196);
  addEnt('l_ord', 'SalesOrder', [
    { tag: 'PK', name: 'OrderId', type: 'ID', pk: true },
    { tag: 'FK', name: 'BatchId', type: 'ID' },
    { tag: 'FK', name: 'BuyerPartyId', type: 'ID' },
    { tag: '', name: 'OrderType', type: 'Enum' },
  ], 1068, 640, 188);
  addEnt('l_alloc', 'InventoryAllocation', [
    { tag: 'PK', name: 'AllocId', type: 'ID', pk: true },
    { tag: 'FK', name: 'TrancheId', type: 'ID' },
    { tag: 'FK', name: 'CrabUnitId', type: 'ID' },
    { tag: '', name: 'Status', type: 'Enum' },
  ], 1280, 640, 184);
  addEnt('l_dtr', 'DeliveryTranche', [
    { tag: 'PK', name: 'TrancheId', type: 'ID', pk: true },
    { tag: 'FK', name: 'OrderId', type: 'ID' },
    { tag: '', name: 'DueDate', type: 'Date' },
    { tag: '', name: 'Status', type: 'Enum' },
  ], 1068, 868, 188);
  addEnt('l_ship', 'Shipment', [
    { tag: 'PK', name: 'ShipmentId', type: 'ID', pk: true },
    { tag: 'FK', name: 'TrancheId', type: 'ID' },
    { tag: '', name: 'Weigh2Kg', type: 'Decimal' },
    { tag: '', name: 'Status', type: 'Enum' },
  ], 1280, 868, 184);

  // Area H
  addEnt('l_vote', 'CollectiveDecision', [
    { tag: 'PK', name: 'DecisionId', type: 'ID', pk: true },
    { tag: 'FK', name: 'BatchId', type: 'ID' },
    { tag: '', name: 'Kind / Status', type: 'Enum' },
  ], 1528, 636, 280);
  addEnt('l_rev', 'RevenueLine', [
    { tag: 'PK', name: 'RevLineId', type: 'ID', pk: true },
    { tag: 'FK', name: 'BatchId', type: 'ID' },
    { tag: 'FK', name: 'OrderId', type: 'ID' },
    { tag: '', name: 'NetAmount', type: 'Decimal' },
  ], 1528, 772, 280);
  addEnt('l_settle', 'Settlement', [
    { tag: 'PK', name: 'SettlementId', type: 'ID', pk: true },
    { tag: 'FK', name: 'BatchId', type: 'ID' },
    { tag: '', name: 'Mode / Basis', type: 'Enum' },
    { tag: '', name: 'RevenuePool', type: 'Decimal' },
  ], 1528, 924, 280, true);

  const e = (s, d, sc, dc, opts) => page.addCrowEdge(s, d, sc, dc, '', opts);
  e('l_user', 'l_party', 'ERzeroToMany', 'ERmandOne', { exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
  e('l_user', 'l_kyc', 'ERmandOne', 'ERzeroToMany', { exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });
  e('l_party', 'l_pdoc', 'ERmandOne', 'ERzeroToMany', { exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });
  e('l_party', 'l_part', 'ERmandOne', 'ERzeroToMany', { exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
  e('l_batch', 'l_part', 'ERmandOne', 'ERoneToMany', { exitX: 0, exitY: 0.5, entryX: 1, entryY: 0.5 });
  e('l_batch', 'l_offer', 'ERmandOne', 'ERoneToMany', { exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
  e('l_spec', 'l_offer', 'ERmandOne', 'ERzeroToMany', { exitX: 0.5, exitY: 0, entryX: 0.5, entryY: 1 });
  e('l_batch', 'l_costv', 'ERmandOne', 'ERoneToMany', { exitX: 0.22, exitY: 1, entryX: 1, entryY: 0.35, points: [[706, 384]] });
  e('l_batch', 'l_cact', 'ERmandOne', 'ERzeroToMany', { exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });
  e('l_batch', 'l_contrib', 'ERmandOne', 'ERzeroToMany', { exitX: 0.85, exitY: 0, entryX: 0, entryY: 0.3, points: [[827, 76], [1100, 76], [1100, 168]] });
  e('l_contrib', 'l_contract', 'ERmandOne', 'ERzeroToOne', { exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
  e('l_batch', 'l_bacc', 'ERmandOne', 'ERmandOne', { exitX: 0.82, exitY: 1, entryX: 0, entryY: 0.5, points: [[821, 304], [1100, 304], [1100, 396]] });
  e('l_bacc', 'l_tranche', 'ERmandOne', 'ERzeroToMany', { exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
  e('l_tranche', 'l_preq', 'ERzeroToOne', 'ERzeroToMany', { exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
  e('l_batch', 'l_po', 'ERmandOne', 'ERzeroToMany', { exitX: 0.08, exitY: 1, entryX: 0, entryY: 0.35, points: [[679, 312], [432, 312], [432, 556], [18, 556], [18, 684]] });
  e('l_batch', 'l_ord', 'ERmandOne', 'ERzeroToMany', { exitX: 0.9, exitY: 1, entryX: 0.72, entryY: 0, points: [[836, 320], [868, 320], [868, 576], [1203, 576]] });
  e('l_batch', 'l_vote', 'ERmandOne', 'ERzeroToMany', { exitX: 0.96, exitY: 1, entryX: 0.84, entryY: 0, points: [[848, 312], [884, 312], [884, 556], [1763, 556]] });
  e('l_po', 'l_gr', 'ERmandOne', 'ERoneToMany', { exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
  e('l_gr', 'l_crab', 'ERmandOne', 'ERzeroToMany', { exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
  e('l_hold', 'l_crab', 'ERzeroToOne', 'ERzeroToMany', { exitX: 0.5, exitY: 0, entryX: 0.25, entryY: 1, points: [[154, 816], [603, 816]] });
  e('l_dev', 'l_hold', 'ERzeroToMany', 'ERzeroToOne', { exitX: 0, exitY: 0.5, entryX: 1, entryY: 0.5 });
  e('l_crab', 'l_evid', 'ERmandOne', 'ERzeroToMany', { exitX: 0.65, exitY: 1, entryX: 0.65, entryY: 0 });
  e('l_crab', 'l_mses', 'ERmandOne', 'ERzeroToMany', { exitX: 1, exitY: 0.45, entryX: 0, entryY: 0.45 });
  e('l_mses', 'l_gdec', 'ERmandOne', 'ERzeroToMany', { exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });
  e('l_ord', 'l_dtr', 'ERmandOne', 'ERoneToMany', { exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });
  e('l_dtr', 'l_alloc', 'ERmandOne', 'ERzeroToMany', { exitX: 0.8, exitY: 0, entryX: 0.5, entryY: 1, points: [[1218, 828], [1372, 828]] });
  e('l_dtr', 'l_ship', 'ERmandOne', 'ERzeroToOne', { exitX: 1, exitY: 0.5, entryX: 0, entryY: 0.5 });
  e('l_ord', 'l_rev', 'ERmandOne', 'ERzeroToMany', { exitX: 0.85, exitY: 1, entryX: 0, entryY: 0.5, points: [[1228, 796], [1488, 796], [1488, 836]] });
  e('l_rev', 'l_settle', 'ERoneToMany', 'ERmandOne', { exitX: 0.5, exitY: 1, entryX: 0.5, entryY: 0 });

  page.addBottomChrome(
    `<b>Core Logical ERD (3NF · 30 Core Entities):</b> Evolves Conceptual ERD (<code>Fig 3.8</code>) into DBMS-independent 3NF entities with <code>PK / FK / UQ</code>. ` +
      `All <b>88 active 3NF entities</b> (<code>Fig 4.6.1–4.6.8</code>) are physically consolidated via EF Core TPH into <b>39 SQL Server tables</b> in <code>Fig 4.7</code> (V001–V053).`
  );
  return page;
}

/** Xây trang Physical Schema Overview (Fig 4.7 — kiểm kê đủ 100% 39 bảng SQL Server + 16 Triggers + 4 Views) */
function buildPhysicalOverview() {
  const W = 1520;
  const H = 960;
  const page = new DiagramPage('fig-4-7-perd-overview', 'Figure 4.7 - Physical Schema Overview', W, H);

  page.addHeader(
    'Figure 4.7',
    'Physical Database Schema Overview — SQL Server V001–V053 (39 Tables · 16 Triggers · 4 Views)',
    'Complete physical accounting after V035–V053 TPH consolidation: 21 standalone tables + 18 TPH *_record tables (72 sub-entity types) · Detailed DDL in Fig 4.7.1–4.7.8'
  );

  const colW = 340;
  const gapX = 32;
  const startX = 32;

  PHYSICAL_AREAS.forEach((a, idx) => {
    const col = idx % 4;
    const row = Math.floor(idx / 4);
    const x = startX + col * (colW + gapX);
    const y = row === 0 ? 96 : 384;
    const list = a.tables.map((item) => {
      const tbl = PHYSICAL_SCHEMA[item.t];
      const isTph = tbl.recordTypes && tbl.recordTypes.length > 0;
      return {
        tag: isTph ? `TPH·${tbl.recordTypes.length}` : item.core ? 'CORE' : tbl.migration,
        name: `dbo.${item.t}`,
        type: `${tbl.columns.length}c`,
        pk: item.core || isTph,
      };
    });
    page.addErTable(`p_area_${a.code}`, `Area ${a.code} · ${a.name.split(',')[0]}`, list, x, y, colW, {
      core: a.code === 'B' || a.code === 'H',
      subtitle: `Fig 4.7.${idx + 1} · ${a.tables.length} SQL tables`,
      hasTagCol: true,
      rowH: 18,
    });
  });

  // TPH Consolidation & Integrity Summary Band
  const summaryText =
    `<b>V035–V053 Physical Consolidation Architecture (109 → 93 → 39 SQL Tables · Zero API/Functional Change):</b><br/>` +
    `• <b>V035 Cleanup:</b> Dropped 16 unused V001–V017 legacy tables &amp; 5 legacy views; retained 4 compat tables (<code>crab_item</code>, <code>crab_tag</code>, <code>slot_event</code>, <code>slot_event_detail</code>) in Area F.<br/>` +
    `• <b>V036–V053 EF Core TPH Pattern:</b> Merged 72 sub-tables into <b>18 <code>*_record</code> / <code>grading_rule</code> tables</b> discriminated by <code>record_type</code>; every merged table keeps <code>legacy_id</code> for append-only <code>audit_log</code> lookup.<br/>` +
    `• <b>Database Integrity Layer:</b> <b>16 SQL Triggers</b> rewritten on merged tables (immutable cost/settlement/audit/revenue/measurement/qc/inventory + payment cap) &amp; <b>4 SQL Views</b> (<code>v_batch_funding_progress</code>, <code>v_investor_portfolio</code>, <code>v_overdue_alerts</code>, <code>v_settlement_reconciliation</code>).`;

  page.vertex(
    summaryText,
    STYLES.box({ rounded: 0, fill: COLOR.PAPER_SOFT, dashed: true, strokeColor: COLOR.INK_MUTED, align: 'left', fontSize: 9.8 }),
    32,
    732,
    W - 64,
    128,
    { key: 'tph_summary', layer: 'nodes', trackBox: false }
  );

  page.addBottomChrome(
    `<b>Exact 39-Table Physical Accounting (V001–V053):</b> 9 (A) + 4 (B) + 4 (C) + 4 (D) + 3 (E) + 10 (F) + 3 (G) + 2 (H) = <b>39 SQL Server tables</b> ` +
      `(<b>21 standalone</b> + <b>18 TPH</b>, excluding DbUp <code>dbo.SchemaVersions</code>) · Verified on 739/739 backend tests &amp; 37,731-row migration audit.`
  );
  return page;
}

function buildLogicalAndPhysical() {
  // Verify exact 39 physical tables coverage at build time!
  const listedPhys = new Set(PHYSICAL_AREAS.flatMap((a) => a.tables.map((t) => t.t)));
  const actualPhys = new Set(Object.keys(PHYSICAL_SCHEMA));
  const missingPhys = [...actualPhys].filter((t) => !listedPhys.has(t));
  const extraPhys = [...listedPhys].filter((t) => !actualPhys.has(t));
  if (missingPhys.length || extraPhys.length || listedPhys.size !== 39) {
    throw new Error(
      `Physical 39-table coverage mismatch! count=${listedPhys.size}, missing=[${missingPhys}], extra=[${extraPhys}]`
    );
  }

  const logicalFile = new DrawioFile();
  const physicalFile = new DrawioFile();

  logicalFile.addPage(buildLogicalCoreOverview());
  physicalFile.addPage(buildPhysicalOverview());

  LOGICAL_AREAS.forEach((a, idx) => {
    logicalFile.addPage(buildAreaErdPage(a, idx, 'logical'));
  });
  PHYSICAL_AREAS.forEach((a, idx) => {
    physicalFile.addPage(buildAreaErdPage(a, idx, 'physical'));
  });

  return { logicalFile, physicalFile };
}

if (require.main === module) {
  const { logicalFile, physicalFile } = buildLogicalAndPhysical();
  const outL = path.resolve('D:/crabshare-work/CrabShare_Diagrams_v4_Drive/02_SDD_Report4/CrabShare_Logical_ERD.drawio');
  const outP = path.resolve('D:/crabshare-work/CrabShare_Diagrams_v4_Drive/02_SDD_Report4/CrabShare_Physical_ERD.drawio');
  const errL = logicalFile.writeTo(outL);
  const errP = physicalFile.writeTo(outP);
  console.log(`Generated Logical (${logicalFile.pages.length} pages · 88 3NF entities): ${outL}`);
  console.log(`Generated Physical (${physicalFile.pages.length} pages · 39 SQL tables): ${outP}`);
  const all = [...errL, ...errP];
  if (all.length) {
    console.warn('VALIDATION NOTES:\n' + all.join('\n'));
  } else {
    console.log('Geometry & bounds validation: PASSED (0 errors)');
  }
}

module.exports = { buildLogicalAndPhysical };
