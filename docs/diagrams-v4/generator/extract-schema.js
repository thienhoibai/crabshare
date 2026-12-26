'use strict';
/**
 * Trích xuất schema SQL Server thực tế từ database/migrations/V001..V053 (develop@ceb45b2):
 *  - .cache/schema-v34-logical.json : Schema 3NF đầy đủ (sau V034 Google Auth & V035 bỏ Cooperative, TRƯỚC TPH merge) cho Logical ERD (88 thực thể)
 *  - .cache/schema-v53-physical.json: Schema vật lý thực tế (sau V035–V053) gồm chính xác 39 bảng SQL Server (21 core + 18 TPH *_record), triggers & views
 */
const fs = require('fs');
const path = require('path');

const MIG_DIR = 'D:/crabshare/database/migrations';
const OUT_LOGICAL = path.join(__dirname, '.cache', 'schema-v34-logical.json');
const OUT_PHYSICAL = path.join(__dirname, '.cache', 'schema-v53-physical.json');

const files = fs
  .readdirSync(MIG_DIR)
  .filter((f) => /^V\d+__.*\.sql$/i.test(f))
  .sort((a, b) => {
    const na = Number(a.match(/^V(\d+)/)[1]);
    const nb = Number(b.match(/^V(\d+)/)[1]);
    return na !== nb ? na - nb : a.localeCompare(b);
  });

function stripComments(sql) {
  return sql.replace(/\/\*[\s\S]*?\*\//g, '').replace(/--[^\r\n]*/g, '');
}

function splitTopLevelCommas(body) {
  const parts = [];
  let cur = '';
  let depth = 0;
  let inStr = false;
  for (let i = 0; i < body.length; i++) {
    const ch = body[i];
    if (ch === "'" && body[i - 1] !== '\\') {
      inStr = !inStr;
      cur += ch;
      continue;
    }
    if (!inStr) {
      if (ch === '(') depth++;
      else if (ch === ')') depth = Math.max(0, depth - 1);
      else if (ch === ',' && depth === 0) {
        if (cur.trim()) parts.push(cur.trim());
        cur = '';
        continue;
      }
    }
    cur += ch;
  }
  if (cur.trim()) parts.push(cur.trim());
  return parts;
}

function cleanIdent(s) {
  return s.replace(/[\[\]`"]/g, '').replace(/^dbo\./i, '').trim().toLowerCase();
}

function parseTableBody(tbl, body) {
  const items = splitTopLevelCommas(body);
  for (const raw of items) {
    const line = raw.replace(/\s+/g, ' ').trim();
    if (!line) continue;

    // Extract optional constraint name
    const cnameM = line.match(/^CONSTRAINT\s+(\[?[\w]+\]?)\s+/i);
    const cname = cnameM ? cleanIdent(cnameM[1]) : null;

    if (/^(CONSTRAINT\s+\S+\s+)?PRIMARY\s+KEY/i.test(line)) {
      const m = line.match(/PRIMARY\s+KEY(?:\s+(?:CLUSTERED|NONCLUSTERED))?\s*\(([^)]+)\)/i);
      if (m) {
        m[1].split(',').forEach((c) => {
          const cn = cleanIdent(c.replace(/\b(ASC|DESC)\b/gi, ''));
          if (!tbl.pks.includes(cn)) tbl.pks.push(cn);
        });
      }
      continue;
    }
    if (/^(CONSTRAINT\s+\S+\s+)?FOREIGN\s+KEY/i.test(line)) {
      const m = line.match(/FOREIGN\s+KEY\s*\(([^)]+)\)\s*REFERENCES\s+([\w.\[\]]+)\s*\(([^)]+)\)/i);
      if (m) {
        tbl.fks.push({
          name: cname,
          col: m[1].split(',').map((x) => cleanIdent(x)).join(','),
          refTable: cleanIdent(m[2]),
          refCol: m[3].split(',').map((x) => cleanIdent(x)).join(','),
        });
      }
      continue;
    }
    if (/^(CONSTRAINT\s+\S+\s+)?UNIQUE/i.test(line)) {
      const m = line.match(/UNIQUE(?:\s+(?:CLUSTERED|NONCLUSTERED))?\s*\(([^)]+)\)/i);
      if (m) {
        m[1].split(',').forEach((c) => {
          const cn = cleanIdent(c.replace(/\b(ASC|DESC)\b/gi, ''));
          if (!tbl.uniques.includes(cn)) tbl.uniques.push(cn);
        });
      }
      continue;
    }
    if (/^(CONSTRAINT\s+\S+\s+)?CHECK\b/i.test(line)) {
      const rtM = line.match(/record_type\s+IN\s*\(([^)]+)\)/i);
      if (rtM) {
        tbl.recordTypes = rtM[1]
          .split(',')
          .map((s) => s.replace(/['"\s]/g, ''))
          .filter(Boolean);
      }
      continue;
    }
    if (/^(CONSTRAINT\s+\S+\s+)?DEFAULT\b/i.test(line)) {
      continue;
    }

    // Column definition
    const colMatch = line.match(/^(\[?[\w]+\]?)\s+(AS\s+[\s\S]+|[\w]+(?:\s*\([^)]+\))?)/i);
    if (!colMatch) continue;
    const colName = cleanIdent(colMatch[1]);
    if (['constraint', 'primary', 'foreign', 'unique', 'check', 'default', 'index'].includes(colName)) continue;

    let sqlType = colMatch[2].replace(/\s+/g, '');
    sqlType = /^AS/i.test(colMatch[2]) ? 'COMPUTED' : sqlType.toUpperCase();

    const notNull = /\bNOT\s+NULL\b/i.test(line);
    const isPk = /\bPRIMARY\s+KEY\b/i.test(line);
    const isUq = /\bUNIQUE\b/i.test(line);
    const refMatch = line.match(/\bREFERENCES\s+([\w.\[\]]+)\s*\(([^)]+)\)/i);

    if (isPk && !tbl.pks.includes(colName)) tbl.pks.push(colName);
    if (isUq && !tbl.uniques.includes(colName)) tbl.uniques.push(colName);
    if (refMatch) {
      const fkNameM = line.match(/\bCONSTRAINT\s+(\[?[\w]+\]?)\s+REFERENCES/i);
      tbl.fks.push({
        name: fkNameM ? cleanIdent(fkNameM[1]) : null,
        col: colName,
        refTable: cleanIdent(refMatch[1]),
        refCol: cleanIdent(refMatch[2]),
      });
    }

    const existing = tbl.columns.find((c) => c.name === colName);
    if (!existing) {
      tbl.columns.push({ name: colName, type: sqlType, notNull: notNull || isPk });
    }
  }
}

function applyMigration(state, fileName) {
  const mig = fileName.match(/^(V\d+)/i)[1].toUpperCase();
  const sql = stripComments(fs.readFileSync(path.join(MIG_DIR, fileName), 'utf8'));

  // Split by GO batches to preserve sequential statement order
  const batches = sql.split(/^\s*GO\s*$/gim);
  for (const batch of batches) {
    // 1. CREATE TABLE
    const createRe = /CREATE\s+TABLE\s+([\w.\[\]]+)\s*\(/gi;
    let cm;
    while ((cm = createRe.exec(batch)) !== null) {
      const tName = cleanIdent(cm[1]);
      let i = createRe.lastIndex;
      let depth = 1;
      let inStr = false;
      while (i < batch.length && depth > 0) {
        const ch = batch[i];
        if (ch === "'" && batch[i - 1] !== '\\') inStr = !inStr;
        else if (!inStr) {
          if (ch === '(') depth++;
          else if (ch === ')') depth--;
        }
        i++;
      }
      const body = batch.slice(createRe.lastIndex, i - 1);
      const tbl = (state.tables[tName] = {
        name: tName,
        migration: mig,
        columns: [],
        pks: [],
        fks: [],
        uniques: [],
        recordTypes: [],
      });
      parseTableBody(tbl, body);
    }

    // 2. ALTER TABLE ... DROP CONSTRAINT [IF EXISTS] ...
    const dropConRe = /ALTER\s+TABLE\s+([\w.\[\]]+)\s+DROP\s+CONSTRAINT\s+(?:IF\s+EXISTS\s+)?([^;]+)/gi;
    let dc;
    while ((dc = dropConRe.exec(batch)) !== null) {
      const tName = cleanIdent(dc[1]);
      const tbl = state.tables[tName];
      if (!tbl) continue;
      const names = dc[2].split(',').map((s) => cleanIdent(s)).filter(Boolean);
      const dropSet = new Set(names);
      tbl.fks = tbl.fks.filter((fk) => !fk.name || !dropSet.has(fk.name));
    }

    // 3. ALTER TABLE ... DROP COLUMN [IF EXISTS] ...
    const dropColRe = /ALTER\s+TABLE\s+([\w.\[\]]+)\s+DROP\s+COLUMN\s+(?:IF\s+EXISTS\s+)?([^;]+)/gi;
    let dcol;
    while ((dcol = dropColRe.exec(batch)) !== null) {
      const tName = cleanIdent(dcol[1]);
      const tbl = state.tables[tName];
      if (!tbl) continue;
      const cols = new Set(dcol[2].split(',').map((s) => cleanIdent(s)).filter(Boolean));
      tbl.columns = tbl.columns.filter((c) => !cols.has(c.name));
      tbl.fks = tbl.fks.filter((fk) => !cols.has(fk.col));
      tbl.uniques = tbl.uniques.filter((u) => !cols.has(u));
    }

    // 4. ALTER TABLE ... ADD ...
    const alterAddRe = /ALTER\s+TABLE\s+([\w.\[\]]+)\s+ADD\s+([^;]+)/gi;
    let aa;
    while ((aa = alterAddRe.exec(batch)) !== null) {
      const tName = cleanIdent(aa[1]);
      const tbl = state.tables[tName];
      if (!tbl) continue;
      parseTableBody(tbl, aa[2]);
    }

    // 5. CREATE UNIQUE INDEX ... ON tbl (col)
    const uqIdxRe = /CREATE\s+UNIQUE\s+(?:NONCLUSTERED\s+)?INDEX\s+[\w.\[\]]+\s+ON\s+([\w.\[\]]+)\s*\(([^)]+)\)/gi;
    let ui;
    while ((ui = uqIdxRe.exec(batch)) !== null) {
      const tName = cleanIdent(ui[1]);
      const tbl = state.tables[tName];
      if (!tbl) continue;
      const cols = ui[2].split(',').map((c) => cleanIdent(c.replace(/\b(ASC|DESC)\b/gi, '')));
      if (cols.length === 1 && !tbl.uniques.includes(cols[0])) {
        tbl.uniques.push(cols[0]);
      }
    }

    // 6. DROP TABLE [IF EXISTS] ...
    const dropTblRe = /DROP\s+TABLE\s+(?:IF\s+EXISTS\s+)?([\w.\[\]]+)/gi;
    let dt;
    while ((dt = dropTblRe.exec(batch)) !== null) {
      const tName = cleanIdent(dt[1]);
      delete state.tables[tName];
      // Also drop any triggers attached to that table
      for (const [trName, trTbl] of Object.entries(state.triggers)) {
        if (trTbl === tName) delete state.triggers[trName];
      }
    }

    // 7. CREATE [OR ALTER] TRIGGER name ON tbl
    const trigRe = /CREATE\s+(?:OR\s+ALTER\s+)?TRIGGER\s+([\w.\[\]]+)\s+ON\s+([\w.\[\]]+)/gi;
    let tr;
    while ((tr = trigRe.exec(batch)) !== null) {
      state.triggers[cleanIdent(tr[1])] = cleanIdent(tr[2]);
    }
    const dropTrigRe = /DROP\s+TRIGGER\s+(?:IF\s+EXISTS\s+)?([\w.\[\]]+)/gi;
    let dtr;
    while ((dtr = dropTrigRe.exec(batch)) !== null) {
      delete state.triggers[cleanIdent(dtr[1])];
    }

    // 8. CREATE [OR ALTER] VIEW name
    const viewRe = /CREATE\s+(?:OR\s+ALTER\s+)?VIEW\s+([\w.\[\]]+)/gi;
    let vw;
    while ((vw = viewRe.exec(batch)) !== null) {
      state.views.add(cleanIdent(vw[1]));
    }
    const dropViewRe = /DROP\s+VIEW\s+(?:IF\s+EXISTS\s+)?([\w.\[\]]+)/gi;
    let dvw;
    while ((dvw = dropViewRe.exec(batch)) !== null) {
      state.views.delete(cleanIdent(dvw[1]));
    }
  }
}

function finalizeSnapshot(state) {
  const tablesOut = {};
  for (const [k, raw] of Object.entries(state.tables)) {
    // Keep only FKs referencing still-existing tables
    const fks = raw.fks.filter((fk) => Boolean(state.tables[fk.refTable]));
    const fkCols = new Set(fks.flatMap((x) => x.col.split(',')));
    const pkCols = new Set(raw.pks);
    const uqCols = new Set(raw.uniques);
    tablesOut[k] = {
      name: raw.name,
      migration: raw.migration,
      recordTypes: raw.recordTypes,
      pks: [...raw.pks],
      fks,
      uniques: [...raw.uniques],
      columns: raw.columns.map((c) => ({
        ...c,
        pk: pkCols.has(c.name),
        fk: fkCols.has(c.name),
        uq: uqCols.has(c.name),
      })),
    };
  }
  return {
    tableCount: Object.keys(tablesOut).length,
    triggerCount: Object.keys(state.triggers).length,
    viewCount: state.views.size,
    triggers: { ...state.triggers },
    views: [...state.views].sort(),
    tables: tablesOut,
  };
}

// Run 1: Logical 3NF snapshot (V001..V034 + V035__remove_cooperative_party_type.sql — before TPH merge)
const logicalState = { tables: {}, triggers: {}, views: new Set() };
for (const f of files) {
  const num = Number(f.match(/^V(\d+)/)[1]);
  if (num <= 34 || f === 'V035__remove_cooperative_party_type.sql') {
    applyMigration(logicalState, f);
  }
}
const logicalSnap = finalizeSnapshot(logicalState);

// Run 2: Full Physical snapshot (V001..V053 — exact 39 SQL Server tables)
const physState = { tables: {}, triggers: {}, views: new Set() };
for (const f of files) {
  applyMigration(physState, f);
}
const physSnap = finalizeSnapshot(physState);

fs.mkdirSync(path.dirname(OUT_LOGICAL), { recursive: true });
fs.writeFileSync(OUT_LOGICAL, JSON.stringify(logicalSnap, null, 2), 'utf8');
fs.writeFileSync(OUT_PHYSICAL, JSON.stringify(physSnap, null, 2), 'utf8');

console.log(`Logical 3NF snapshot : ${logicalSnap.tableCount} tables | ${logicalSnap.triggerCount} triggers | ${logicalSnap.viewCount} views -> ${OUT_LOGICAL}`);
console.log(`Physical V053 snapshot: ${physSnap.tableCount} tables | ${physSnap.triggerCount} triggers | ${physSnap.viewCount} views -> ${OUT_PHYSICAL}`);
console.log('Physical views:', physSnap.views.join(', '));
console.log('Physical triggers:', Object.keys(physSnap.triggers).sort().join(', '));
const tph = Object.values(physSnap.tables).filter((t) => t.recordTypes.length > 0).map((t) => `${t.name}(${t.recordTypes.length})`);
const standalone = Object.values(physSnap.tables).filter((t) => t.recordTypes.length === 0).map((t) => t.name);
console.log(`TPH tables (${tph.length}):`, tph.join(', '));
console.log(`Standalone tables (${standalone.length}):`, standalone.sort().join(', '));
