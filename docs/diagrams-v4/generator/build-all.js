'use strict';
/**
 * CrabShare Diagrams v4.1 — Master Build Orchestrator (Full Reports 1–7)
 * Chạy toàn bộ 13 generator (15 file .drawio · 126 trang) và tùy chọn xuất PNG @2x
 * thông qua render-png.mjs (offline diagrams.net viewer).
 *
 * Usage:
 *   node build-all.js             # Sinh 15 file .drawio + validate geometry
 *   node build-all.js --render    # Sinh 15 file .drawio + render toàn bộ 126 PNG @2x
 */

const path = require('path');
const fs = require('fs');
const { execFileSync } = require('child_process');

const GEN_DIR = __dirname;
const DRIVE_ROOT = path.resolve('D:/crabshare-work/CrabShare_Diagrams_v4_Drive');

const GENERATORS = [
  // 00_Proposal_PMP_Report1_2 (2 files · 5 pages)
  { script: 'gen-proposal-pmp.js', group: 'R1-R2' },
  // 01_SRS_Report3 (4 files · 24 pages)
  { script: 'gen-context-dfd.js', group: 'SRS' },
  { script: 'gen-usecase.js', group: 'SRS' },
  { script: 'gen-screenflow.js', group: 'SRS' },
  { script: 'gen-erd-conceptual.js', group: 'SRS' },
  // 02_SDD_Report4 (8 files · 95 pages)
  { script: 'gen-architecture.js', group: 'SDD' },
  { script: 'gen-erd-logical-physical.js', group: 'SDD' },
  { script: 'gen-sdd-tables.js', group: 'SDD' },
  { script: 'gen-state.js', group: 'SDD' },
  { script: 'gen-activity.js', group: 'SDD' },
  { script: 'gen-sequence.js', group: 'SDD' },
  { script: 'gen-class.js', group: 'SDD' },
  // 03_Testing_Research_Report5_7 (1 file · 2 pages)
  { script: 'gen-testing-research.js', group: 'R5-R7' },
];

const FOLDERS = [
  { name: '00_Proposal_PMP_Report1_2', expectedFiles: 2, expectedPages: 5 },
  { name: '01_SRS_Report3', expectedFiles: 4, expectedPages: 24 },
  { name: '02_SDD_Report4', expectedFiles: 8, expectedPages: 95 },
  { name: '03_Testing_Research_Report5_7', expectedFiles: 1, expectedPages: 2 },
];

function runStep(title, cmd, args) {
  console.log(`\n=== ${title} ===`);
  const t0 = Date.now();
  execFileSync(cmd, args, { stdio: 'inherit', cwd: GEN_DIR });
  console.log(`✓ Done in ${((Date.now() - t0) / 1000).toFixed(1)}s`);
}

function countDrawioPages(filePath) {
  const xml = fs.readFileSync(filePath, 'utf8');
  const matches = xml.match(/<diagram\b/g);
  return matches ? matches.length : 0;
}

function auditOutputs() {
  let totalFiles = 0;
  let totalPages = 0;
  let totalPngs = 0;
  let ok = true;

  console.log('\n================ OUTPUT AUDIT ================');
  for (const d of FOLDERS) {
    const folder = path.join(DRIVE_ROOT, d.name);
    const drawios = fs.existsSync(folder)
      ? fs.readdirSync(folder).filter((f) => f.endsWith('.drawio')).sort()
      : [];
    let pages = 0;
    console.log(`\n[${d.name}]`);
    for (const f of drawios) {
      const p = countDrawioPages(path.join(folder, f));
      pages += p;
      console.log(`  - ${f.padEnd(48)} : ${String(p).padStart(2)} page(s)`);
    }
    const pngDir = path.join(folder, 'png');
    const pngs = fs.existsSync(pngDir)
      ? fs.readdirSync(pngDir).filter((f) => f.endsWith('.png'))
      : [];

    console.log(`  => .drawio files: ${drawios.length}/${d.expectedFiles} | pages: ${pages}/${d.expectedPages} | PNGs: ${pngs.length}/${d.expectedPages}`);
    if (drawios.length !== d.expectedFiles || pages !== d.expectedPages) ok = false;
    totalFiles += drawios.length;
    totalPages += pages;
    totalPngs += pngs.length;
  }
  console.log(`\nTOTAL: ${totalFiles}/15 .drawio files | ${totalPages}/126 pages | ${totalPngs}/126 PNGs`);
  console.log('==============================================\n');
  return ok;
}

function main() {
  const doRender = process.argv.includes('--render');
  const doExtract = process.argv.includes('--extract');

  if (doExtract || !fs.existsSync(path.join(GEN_DIR, '.cache', 'schema-v33.json'))) {
    runStep('Extract SQL Schema V001..V033', process.execPath, [path.join(GEN_DIR, 'extract-schema.js')]);
  }

  for (const g of GENERATORS) {
    runStep(`[${g.group}] ${g.script}`, process.execPath, [path.join(GEN_DIR, g.script)]);
  }

  if (doRender) {
    for (const d of FOLDERS) {
      const folder = path.join(DRIVE_ROOT, d.name);
      const outDir = path.join(folder, 'png');
      const files = fs.readdirSync(folder).filter((f) => f.endsWith('.drawio')).sort();
      for (const f of files) {
        runStep(`Render PNG @2x: ${d.name}/${f}`, process.execPath, [
          path.join(GEN_DIR, 'render-png.mjs'),
          path.join(folder, f),
          outDir,
          '--scale=2',
        ]);
      }
    }
  }

  const ok = auditOutputs();
  if (!ok) {
    console.error('AUDIT FAILED: File or page counts mismatch!');
    process.exit(1);
  }
}

main();
