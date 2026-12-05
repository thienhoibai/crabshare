const http = require('node:http');

const host = '127.0.0.1';
const port = Number(process.env.GRADEAI_LAMP_PORT || 18089);
const localOrigin = `http://${host}:${port}`;
const stationOrigin = 'http://127.0.0.1:18088';
let operationId = null;
let submitting = false;
let yellowTrial = false;
let trialNote = '';
const delay = ms => new Promise(resolve => setTimeout(resolve, ms));
const snapshot = async () => (await station('/api/state')).json();

async function demoYellow() {
  const initial = await snapshot();
  const idle = s => s.hardware_online && s.config.red_confirmed && !s.busy && !s.armed && !s.lights.red && !s.lights.white;
  if (!idle(initial)) throw new Error('Trạm cần rảnh và hai đèn đang tắt.');
  const lastId = initial.last_operation?.operation_id;
  trialNote = 'Đang giữ đèn tắt 8 giây để về đỏ…';
  const resetAt = performance.now();
  while (performance.now() - resetAt < 8000) {
    await delay(150);
    const s = await snapshot();
    if (!idle(s) || s.last_operation?.operation_id !== lastId) throw new Error('Trạm đã có thao tác khác. Thử lại từ đầu.');
  }
  const pulse = seconds => sendAction('/api/action', {
    op: 'light', channel: 'red', allow_open_door: true, duration_s: seconds,
  });
  trialNote = 'Bật lần đầu · màu dự kiến đỏ';
  const red = await pulse(1);
  const deadline = performance.now() + 4500;
  let lastOn = 0;
  for (;;) {
    const requestAt = performance.now();
    const s = await snapshot();
    if (s.busy && s.operation_id === red.operation_id && s.lights.red) lastOn = requestAt;
    if (!s.busy && !s.lights.red && s.last_operation?.operation_id === red.operation_id && s.last_operation.ok) break;
    if (performance.now() > deadline) throw new Error('Chưa xác nhận Pi đã kết thúc nhịp đỏ.');
    await delay(65);
  }
  if (!lastOn) throw new Error('Chưa quan sát được nhịp bật đầu tiên.');
  await delay(350);
  if (performance.now() - lastOn >= 2500) throw new Error('Kết nối chậm. Thử lại từ đầu.');
  const yellow = await pulse(20);
  operationId = yellow.operation_id;
  for (;;) {
    const s = await snapshot();
    const upperBound = performance.now() - lastOn;
    if (upperBound >= 3000) {
      if (s.busy && s.operation_id === operationId) await sendAction('/api/stop', { operation_id: operationId });
      throw new Error('Chưa xác nhận bật lại trong dưới 3 giây. Hãy thử lại.');
    }
    if (s.busy && s.operation_id === operationId && s.lights.red) {
      yellowTrial = true;
      return { offIntervalUpperBoundMs: Math.ceil(upperBound) };
    }
    await delay(65);
  }
}

async function station(path, options) {
  const response = await fetch(stationOrigin + path, { signal: AbortSignal.timeout(4500), ...options });
  if (!response.ok) {
    const body = await response.json().catch(() => ({}));
    throw new Error(body.error || 'Pi không phản hồi yêu cầu.');
  }
  return response;
}

async function sendAction(path, body) {
  const page = await (await station('/diagnostics')).text();
  const token = page.match(/name="gradeai-token" content="([^"]+)"/)?.[1];
  if (!token) throw new Error('Phiên điều khiển Pi không hợp lệ.');
  return (await station(path, {
    method: 'POST',
    headers: { Origin: stationOrigin, 'X-GradeAI-Token': token, 'Content-Type': 'application/json' },
    body: JSON.stringify(body),
  })).json();
}

const page = `<!doctype html>
<html lang="vi"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<title>Thử đèn soi · GradeAI</title>
<style>
  body{margin:0;background:#f4f1ea;color:#221e14;font:16px system-ui,sans-serif}
  main{max-width:37rem;margin:10vh auto;padding:1.7rem;background:#fff;border:1px solid #ded9cf;border-radius:1.25rem}
  h1{margin:0 0 .6rem;font-size:1.8rem}
  p{line-height:1.5}
  #status{min-height:1.5em;padding:.75rem;background:#f4f1ea;border-radius:.65rem}
  button{border:0;border-radius:2rem;padding:.75rem 1.05rem;font:inherit;font-weight:700;cursor:pointer}
  #start{color:#fff;background:#aa3a0c}
  #stop{background:#ede8df;color:#221e14}
  button:disabled{opacity:.43;cursor:default}
  @media(max-width:44rem){main{margin:1rem}}
</style></head>
<body><main><h1>Thử đèn soi khi cửa mở</h1>
<p>Bật đèn soi để giữ sáng đến khi bấm Tắt đèn. Nút demo đưa đèn về đỏ, chuyển sang vàng rồi tự tắt sau 20 giây.</p>
<p id="status" role="status">Đang kết nối Pi…</p>
<button id="start" disabled>Bật đèn soi</button>
<button id="yellow" disabled>Demo đỏ → vàng (20 giây)</button>
<button id="stop" disabled>Tắt đèn</button>
<script>
  const start = document.getElementById('start');
  const yellow = document.getElementById('yellow');
  const stop = document.getElementById('stop');
  const status = document.getElementById('status');
  let pending = false;
  let failure = '';

  async function read(path, options) {
    const response = await fetch(path, { cache: 'no-store', ...options });
    const data = await response.json();
    if (!response.ok) throw new Error(data.error);
    return data;
  }

  async function refresh() {
    try {
      const s = await read('/state');
      start.disabled = yellow.disabled = pending || !s.canStart;
      stop.disabled = pending || !s.canStop;
      status.textContent = failure || s.message;
    } catch (error) {
      start.disabled = yellow.disabled = stop.disabled = true;
      status.textContent = error.message;
    }
  }

  async function control(path) {
    pending = true;
    failure = '';
    start.disabled = yellow.disabled = stop.disabled = true;
    try {
      await read(path, { method: 'POST', headers: { 'X-GradeAI-Lamp': '1' } });
    } catch (error) {
      failure = error.message;
    } finally {
      pending = false;
      await refresh();
    }
  }

  start.onclick = () => control('/start');
  yellow.onclick = () => control('/yellow');
  stop.onclick = () => control('/stop');
  refresh();
  setInterval(refresh, 650);
</script></main></body></html>`;

function json(response, status, body) {
  response.writeHead(status, { 'Content-Type': 'application/json; charset=utf-8', 'Cache-Control': 'no-store' });
  response.end(JSON.stringify(body));
}

http.createServer(async (request, response) => {
  if (request.headers.host !== `${host}:${port}`) return json(response, 403, { error: 'Mở trang trên địa chỉ local.' });
  if (request.method === 'GET' && request.url === '/') {
    response.writeHead(200, { 'Content-Type': 'text/html; charset=utf-8', 'Cache-Control': 'no-store' });
    return response.end(page);
  }
  try {
    if (request.method === 'GET' && request.url === '/state') {
      const s = await (await station('/api/state')).json();
      const available = s.hardware_online && s.config.red_confirmed;
      const active = Boolean(operationId && s.busy && s.operation_id === operationId);
      const finished = operationId && s.last_operation?.operation_id === operationId;
      let message = `Pi đã kết nối · Cửa ${s.inputs.door === 0 ? 'đóng' : 'mở'} · Đèn soi đang tắt`;
      if (!s.hardware_online) message = 'Pi chưa kết nối phần cứng.';
      else if (!available) message = 'Đèn soi cần được xác nhận trong Cài đặt của Pi.';
      else if (trialNote) message = trialNote;
      else if (active) message = s.lights.red ? (yellowTrial ? 'Màu dự kiến vàng · Kiểm tra màu thực tế trên đèn' : 'Đèn soi đang bật') : 'Đang gửi lệnh tới Pi…';
      else if (s.busy || s.armed) message = 'Trạm đang bận với thao tác khác.';
      else if (finished && !s.last_operation.ok) message = s.last_operation.message;
      return json(response, 200, { canStart: available && !s.busy && !s.armed && !submitting, canStop: active && !submitting, message });
    }
    if (request.method !== 'POST' || !['/start', '/yellow', '/stop'].includes(request.url)) return json(response, 404, {});
    if (request.headers.origin !== localOrigin || request.headers['x-gradeai-lamp'] !== '1') {
      return json(response, 403, { error: 'Bấm nút từ trang thử đèn local.' });
    }
    if (submitting) return json(response, 409, { error: 'Đang gửi lệnh tới Pi.' });
    submitting = true;
    try {
      if (request.url === '/yellow') return json(response, 200, await demoYellow());
      if (request.url === '/start') {
        yellowTrial = false;
        const result = await sendAction('/api/action', { op: 'light', channel: 'red', hold_until_stopped: true, allow_open_door: true });
        operationId = result.operation_id;
      } else {
        if (!operationId) return json(response, 409, { error: 'Chưa có lượt thử đèn trên trang này.' });
        await sendAction('/api/stop', { operation_id: operationId });
      }
      return json(response, 200, { accepted: true });
    } finally {
      trialNote = '';
      submitting = false;
    }
  } catch (error) {
    return json(response, 409, { error: error.cause || error.name === 'TimeoutError' ? 'Không kết nối được với Pi.' : error.message });
  }
}).listen(port, host, () => console.log(`GradeAI lamp test: ${localOrigin}/`));
