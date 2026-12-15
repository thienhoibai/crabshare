/**
 * Render mỗi trang trong file .drawio thành PNG độ phân giải cao (@2 / @3)
 * bằng chính engine diagrams.net (viewer-static.min.js local cache) + Playwright Chromium.
 * 100% offline, siêu nhanh (~0.3s/trang), giống 100% khi mở trên app.diagrams.net.
 *
 * Cách chạy:
 *   node render-png.mjs <input.drawio|dir> <output-dir> [--scale=2]
 */
import fs from 'fs';
import path from 'path';
import http from 'http';
import { fileURLToPath } from 'url';
import { createRequire } from 'module';

const require = createRequire(import.meta.url);
const { chromium } = require('D:/crabshare/web/node_modules/playwright');

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const VIEWER_JS = path.join(__dirname, '.cache', 'viewer-static.min.js');

function parsePages(drawioXml) {
  const pages = [];
  const re = /<diagram\b([^>]*)>([\s\S]*?)<\/diagram>/g;
  let m;
  let idx = 0;
  while ((m = re.exec(drawioXml)) !== null) {
    idx++;
    const attrs = m[1];
    const nameMatch = attrs.match(/name="([^"]*)"/);
    const idMatch = attrs.match(/id="([^"]*)"/);
    const pwMatch = m[2].match(/pageWidth="(\d+)"/);
    const phMatch = m[2].match(/pageHeight="(\d+)"/);
    const name = (nameMatch ? nameMatch[1] : `Page_${idx}`)
      .replace(/&amp;/g, '&')
      .replace(/&lt;/g, '<')
      .replace(/&gt;/g, '>')
      .replace(/&quot;/g, '"');
    const id = idMatch ? idMatch[1] : `page-${idx}`;
    const pageWidth = pwMatch ? Number(pwMatch[1]) : 1440;
    const pageHeight = phMatch ? Number(phMatch[1]) : 860;
    const singleXml = `<mxfile host="app.diagrams.net" type="device">${m[0]}</mxfile>`;
    pages.push({ idx, id, name, pageWidth, pageHeight, singleXml });
  }
  return pages;
}

function safeFileName(name) {
  return name
    .replace(/[<>:"/\\|?*]+/g, '')
    .replace(/\s+/g, '_')
    .replace(/_+/g, '_')
    .replace(/^_|_$/g, '');
}

function findBrowserExe() {
  const candidates = [
    'C:/Program Files/Google/Chrome/Application/chrome.exe',
    'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',
    'C:/Program Files/Microsoft/Edge/Application/msedge.exe',
    path.join(process.env.LOCALAPPDATA || '', 'ms-playwright/chromium-1169/chrome-win/chrome.exe'),
  ];
  for (const c of candidates) {
    if (c && fs.existsSync(c)) return c;
  }
  return undefined;
}

function startLocalServer() {
  const viewerBuf = fs.readFileSync(VIEWER_JS);
  return new Promise((resolve) => {
    const srv = http.createServer((req, res) => {
      if (req.url === '/viewer-static.min.js') {
        res.writeHead(200, { 'Content-Type': 'application/javascript; charset=utf-8' });
        res.end(viewerBuf);
        return;
      }
      if (req.url === '/render.html') {
        res.writeHead(200, { 'Content-Type': 'text/html; charset=utf-8' });
        res.end(`<!doctype html>
<html>
<head>
  <meta charset="utf-8">
  <style>
    html, body { margin: 0; padding: 0; background: #ffffff; }
    #host { display: block; padding: 16px; background: #ffffff; }
    .geDiagramContainer { border: 0 !important; box-shadow: none !important; background: #ffffff !important; }
    .geDiagramContainer > div:not(:first-child) { display: none !important; }
  </style>
  <script src="/viewer-static.min.js"></script>
</head>
<body>
  <div id="host"></div>
  <script>
    window.__renderXml = (xml, w) => {
      const host = document.getElementById('host');
      host.style.width = (w + 32) + 'px';
      host.innerHTML = '';
      const div = document.createElement('div');
      div.className = 'mxgraph';
      div.style.maxWidth = '100%';
      div.setAttribute('data-mxgraph', JSON.stringify({
        highlight: '#111111',
        nav: false,
        resize: true,
        lightbox: false,
        xml
      }));
      host.appendChild(div);
      GraphViewer.processElements();
    };
  </script>
</body>
</html>`);
        return;
      }
      res.writeHead(404);
      res.end('Not found');
    });
    srv.listen(0, '127.0.0.1', () => {
      const addr = srv.address();
      resolve({ srv, baseUrl: `http://127.0.0.1:${addr.port}` });
    });
  });
}

async function renderDrawioFiles(inputFiles, outDir, scale = 2) {
  if (!fs.existsSync(VIEWER_JS)) {
    throw new Error(`Missing cached viewer script: ${VIEWER_JS}`);
  }
  fs.mkdirSync(outDir, { recursive: true });

  const { srv, baseUrl } = await startLocalServer();
  const executablePath = findBrowserExe();
  const browser = await chromium.launch({ headless: true, executablePath });

  try {
    const context = await browser.newContext({
      viewport: { width: 1800, height: 1200 },
      deviceScaleFactor: scale,
    });
    const page = await context.newPage();
    await page.goto(`${baseUrl}/render.html`, { waitUntil: 'load' });
    await page.waitForFunction(() => typeof window.GraphViewer === 'function', null, { timeout: 15000 });

    const outputs = [];
    for (const inputFile of inputFiles) {
      const xml = fs.readFileSync(inputFile, 'utf8');
      const pages = parsePages(xml);
      for (const p of pages) {
        const vw = Math.max(1200, p.pageWidth + 80);
        const vh = Math.max(800, p.pageHeight + 80);
        await page.setViewportSize({ width: vw, height: vh });
        await page.evaluate(({ x, w }) => window.__renderXml(x, w), { x: p.singleXml, w: p.pageWidth });
        await page.waitForSelector('#host svg', { state: 'attached', timeout: 10000 });
        await page.waitForTimeout(200);

        const targetEl = page.locator('#host svg').first();
        const box = await targetEl.boundingBox({ timeout: 5000 });
        if (!box || box.width < 20 || box.height < 20) {
          throw new Error(`Render produced empty bounding box for "${p.name}"`);
        }

        const outPng = path.join(outDir, `${safeFileName(p.name)}.png`);
        await page.locator('#host').screenshot({ path: outPng, type: 'png' });
        const sizeKb = (fs.statSync(outPng).size / 1024).toFixed(1);
        console.log(`Exported PNG (${Math.round(box.width * scale)}x${Math.round(box.height * scale)}, ${sizeKb} KB): ${outPng}`);
        outputs.push(outPng);
      }
    }
    return outputs;
  } finally {
    await browser.close();
    srv.close();
  }
}

const args = process.argv.slice(2);
const flags = args.filter((a) => a.startsWith('--'));
const pos = args.filter((a) => !a.startsWith('--'));
if (pos.length < 2) {
  console.error('Usage: node render-png.mjs <input.drawio|dir> <output-dir> [--scale=2]');
  process.exit(1);
}
const scaleArg = flags.find((a) => a.startsWith('--scale='));
const scale = scaleArg ? Number(scaleArg.split('=')[1]) : 2;

const inputTarget = path.resolve(pos[0]);
const outDir = path.resolve(pos[1]);
const files = fs.statSync(inputTarget).isDirectory()
  ? fs.readdirSync(inputTarget).filter((f) => f.endsWith('.drawio')).sort().map((f) => path.join(inputTarget, f))
  : [inputTarget];

renderDrawioFiles(files, outDir, scale).catch((err) => {
  console.error('Render failed:', err);
  process.exit(1);
});
