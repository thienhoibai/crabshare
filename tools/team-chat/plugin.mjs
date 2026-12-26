/*
 * Bong bóng hỏi nghiệp vụ cho nhóm, chỉ có khi chạy `npm run dev` trên máy.
 * vite.config.ts không nạp tệp này khi build, nên web chính thức không có gì của nó.
 *
 * Mỗi câu hỏi chạy Claude Code của chính người dùng (đã đăng nhập trên máy), chỉ được đọc và tìm trong dự án.
 * Nó đọc thẳng code đang có trên máy, nên kéo develop về là câu trả lời theo code mới, không cần nạp lại gì.
 */
import { execFile, spawn } from 'node:child_process'
import { randomUUID } from 'node:crypto'
import { existsSync } from 'node:fs'
import { mkdir, readFile, readdir, rename, writeFile } from 'node:fs/promises'
import { homedir } from 'node:os'
import { delimiter, join } from 'node:path'
import { fileURLToPath } from 'node:url'

const HERE = fileURLToPath(new URL('.', import.meta.url))
const REPO = fileURLToPath(new URL('../../', import.meta.url))
const NOTES = join(HERE, 'bo-sung')
const BASE = '/__team-chat'
const TIMEOUT_MS = 4 * 60_000
const MAX_RUNNING = 3

let running = 0

/** Tìm lệnh claude: biến TEAM_CHAT_CLAUDE, chỗ cài mặc định, rồi PATH. */
function findClaude() {
  if (process.env.TEAM_CHAT_CLAUDE) return process.env.TEAM_CHAT_CLAUDE
  const names = process.platform === 'win32' ? ['claude.exe', 'claude.cmd'] : ['claude']
  const dirs = [join(homedir(), '.local', 'bin'), ...(process.env.PATH ?? '').split(delimiter).filter(Boolean)]
  for (const dir of dirs) for (const name of names) if (existsSync(join(dir, name))) return join(dir, name)
  return null
}

/** Web mở từ trong app Claude thì mang theo biến của phiên đó; bỏ đi để luôn dùng tài khoản người dùng đã đăng nhập trên máy. */
function claudeEnv() {
  if (!process.env.CLAUDECODE && !process.env.CLAUDE_CODE_ENTRYPOINT) return process.env
  return Object.fromEntries(Object.entries(process.env).filter(([k]) => k === 'CLAUDE_CONFIG_DIR' || !/^(CLAUDE|ANTHROPIC_)/i.test(k)))
}

function spawnClaude(bin, args) {
  const options = { cwd: REPO, env: claudeEnv(), windowsHide: true, stdio: ['pipe', 'pipe', 'pipe'] }
  // Bản cài bằng npm trên Windows là tệp .cmd, phải chạy qua cmd. Mọi tham số ở đây do tệp này viết ra, câu hỏi đi qua stdin.
  if (bin.endsWith('.cmd')) return spawn(`"${bin}"`, args.map((a) => `"${a}"`), { ...options, shell: true })
  return spawn(bin, args, options)
}

function stop(child) {
  if (child.exitCode !== null) return
  if (process.platform === 'win32') execFile('taskkill', ['/pid', String(child.pid), '/t', '/f'], () => {})
  else child.kill()
}

const git = (...args) => new Promise((resolve) => {
  execFile('git', args, { cwd: REPO, windowsHide: true }, (error, out) => resolve(error ? '' : out.trim()))
})

function loggedIn(bin) {
  return new Promise((resolve) => {
    const child = spawnClaude(bin, ['auth', 'status'])
    let out = ''
    child.stdout.on('data', (d) => { out += d })
    child.on('error', () => resolve(false))
    child.on('close', () => { try { resolve(!!JSON.parse(out).loggedIn) } catch { resolve(false) } })
    child.stdin.end()
  })
}

const loginCommand = (bin) => (process.platform === 'win32' ? `& "${bin}" auth login` : `"${bin}" auth login`)

/** Mở cửa sổ đăng nhập của Claude Code. Người dùng tự bấm đồng ý trên trình duyệt; Claude Code tự lưu, lần sau không hỏi lại. */
function openLogin(bin) {
  if (process.platform !== 'win32') throw new Error('Máy này chưa mở cửa sổ đăng nhập tự động được, bạn chạy lệnh bên dưới trong Terminal.')
  return new Promise((resolve, reject) => {
    const child = spawn('cmd.exe', ['/d', '/s', '/c', `"start "Dang nhap Claude Code" "${bin}" auth login"`],
      { cwd: REPO, env: claudeEnv(), windowsHide: true, windowsVerbatimArguments: true, stdio: 'ignore' })
    child.on('error', reject)
    child.on('close', (code) => (code ? reject(new Error('Không mở được cửa sổ đăng nhập, bạn chạy lệnh bên dưới trong Terminal.')) : resolve()))
  })
}

async function info() {
  const bin = findClaude()
  const [ready, branch, codeDate, behind] = await Promise.all([
    bin ? loggedIn(bin) : false,
    git('branch', '--show-current'),
    git('merge-base', 'HEAD', 'origin/develop').then((sha) => (sha ? git('log', '-1', '--format=%cI', sha) : '')),
    git('rev-list', '--count', 'HEAD..origin/develop'),
  ])
  return { installed: !!bin, ready, loginCommand: bin ? loginCommand(bin) : '', branch, developDate: codeDate, behind: Number(behind) || 0 }
}

/* ---------- Ghi chú của nhóm: mỗi ghi chú một tệp, để hai người cùng thêm không bị xung đột khi gộp code ---------- */

async function readNotes() {
  if (!existsSync(NOTES)) return []
  const files = (await readdir(NOTES)).filter((f) => f.endsWith('.json'))
  const notes = await Promise.all(files.map(async (f) => {
    try { return JSON.parse(await readFile(join(NOTES, f), 'utf8')) } catch { return null }
  }))
  return notes.filter((n) => n?.id && n.text).sort((a, b) => b.at.localeCompare(a.at))
}

async function saveNote({ id, topic, text, author, deleted }) {
  const clean = (v, max) => String(v ?? '').trim().slice(0, max)
  if (!clean(author, 60)) throw new Error('Bạn điền tên để nhóm biết ai sửa.')
  if (!deleted && !clean(text, 2000)) throw new Error('Bạn chưa nhập nội dung.')
  const old = id ? (await readNotes()).find((n) => n.id === id) : null
  if (id && !old) throw new Error('Không còn ghi chú này, bạn mở lại danh sách.')
  const note = {
    id: old?.id ?? randomUUID(),
    topic: clean(topic, 300) || old?.topic || '',
    text: deleted ? old.text : clean(text, 2000),
    author: clean(author, 60),
    at: new Date().toISOString(),
    deleted: !!deleted,
    // Giữ bản cũ để xem lại khi ai đó sửa nhầm.
    history: old ? [{ text: old.text, author: old.author, at: old.at, deleted: old.deleted }, ...(old.history ?? [])].slice(0, 20) : [],
  }
  await mkdir(NOTES, { recursive: true })
  const file = join(NOTES, `${note.id}.json`)
  await writeFile(`${file}.tmp`, `${JSON.stringify(note, null, 2)}\n`)
  await rename(`${file}.tmp`, file)
  return note
}

/* ---------- Hỏi ---------- */

async function buildPrompt({ question, page, turns }) {
  const decisions = await readFile(join(REPO, '.ai-memory', 'decisions.md'), 'utf8').catch(() => '')
  const notes = (await readNotes()).filter((n) => !n.deleted)
  const line = (v, max) => String(v ?? '').replace(/\s+/g, ' ').trim().slice(0, max)
  return [
    decisions && `# Điều nhóm đã chốt (nguồn ghi là "Điều nhóm đã chốt" kèm ngày)\n${decisions}`,
    notes.length > 0 && `# Ghi chú nhóm bổ sung trong chat\n${notes.map((n) => `- [${n.author}, ${n.at.slice(0, 10)}] ${n.topic ? `${n.topic}: ` : ''}${n.text}`).join('\n')}`,
    `# Đang mở\nĐường dẫn: ${line(page?.path, 200)}\nTiêu đề trang: ${line(page?.title, 200)}\nVai trò đang đăng nhập: ${line(page?.role, 100) || 'chưa đăng nhập'}`,
    turns.length > 0 && `# Vừa trao đổi\n${turns.map((t) => `Hỏi: ${t.q}\nĐáp: ${t.a}`).join('\n\n')}`,
    `# Câu hỏi\n${question}`,
  ].filter(Boolean).join('\n\n')
}

const toolText = (name, input) => {
  const target = String(input?.file_path ?? input?.path ?? '').replaceAll('\\', '/').split('/').pop()
  if (name === 'Read') return `Đang đọc ${target}`
  return 'Đang tìm trong code và tài liệu'
}

async function ask(body, req, res) {
  const question = String(body.question ?? '').trim().slice(0, 2000)
  if (!question) return json(res, 400, { message: 'Bạn chưa nhập câu hỏi.' })
  const bin = findClaude()
  if (!bin) return json(res, 503, { code: 'not_installed', message: 'Máy này chưa cài Claude Code.' })
  if (running >= MAX_RUNNING) return json(res, 429, { message: 'Đang trả lời nhiều câu cùng lúc, bạn đợi một chút.' })

  running++
  let child
  try {
    const turns = (Array.isArray(body.turns) ? body.turns : []).slice(-3)
      .map((t) => ({ q: String(t?.q ?? '').slice(0, 1000), a: String(t?.a ?? '').slice(0, 3000) }))
    const prompt = await buildPrompt({ question, page: body.page, turns })
    res.writeHead(200, { 'content-type': 'application/x-ndjson; charset=utf-8', 'cache-control': 'no-store' })
    const send = (event) => { if (!res.writableEnded) res.write(`${JSON.stringify(event)}\n`) }

    const args = [
      '-p', '--safe-mode', '--restricted', '--strict-mcp-config', '--no-session-persistence',
      '--tools', 'Read,Grep,Glob', '--permission-prompts', 'none',
      '--settings', join(HERE, 'quyen-doc.json'), '--system-prompt-file', join(HERE, 'huong-dan.md'),
      '--effort', 'low', '--output-format', 'stream-json', '--include-partial-messages', '--verbose',
    ]
    if (process.env.TEAM_CHAT_MODEL) args.push('--model', process.env.TEAM_CHAT_MODEL)
    child = spawnClaude(bin, args)
    const timer = setTimeout(() => { send({ type: 'error', message: 'Câu này tra quá lâu nên đã dừng. Bạn hỏi hẹp lại giúp mình.' }); stop(child) }, TIMEOUT_MS)
    res.on('close', () => stop(child))

    let text = ''
    let finished = false
    const onEvent = (event) => {
      if (event.type === 'stream_event') {
        // Mỗi lượt của mô hình là một tin mới; chỉ lượt cuối là câu trả lời.
        if (event.event?.type === 'message_start') text = ''
        if (event.event?.delta?.type === 'text_delta') { text += event.event.delta.text; send({ type: 'text', text }) }
      } else if (event.type === 'assistant') {
        for (const part of event.message?.content ?? []) if (part.type === 'tool_use') send({ type: 'status', text: toolText(part.name, part.input) })
      } else if (event.type === 'result') {
        finished = true
        const answer = String(event.result ?? '')
        if (!event.is_error) send({ type: 'done', text: answer })
        else if (/not logged in|\/login|authenticat|oauth/i.test(answer)) send({ type: 'error', code: 'login', message: 'Claude Code trên máy này chưa đăng nhập.' })
        else send({ type: 'error', message: `Claude Code báo lỗi: ${answer.slice(0, 300) || event.subtype}` })
      }
    }
    let buffer = ''
    let stderr = ''
    child.stdout.setEncoding('utf8')
    child.stdout.on('data', (chunk) => {
      buffer += chunk
      const lines = buffer.split('\n')
      buffer = lines.pop()
      for (const l of lines) if (l.trim()) { try { onEvent(JSON.parse(l)) } catch { /* dòng không phải JSON thì bỏ qua */ } }
    })
    child.stderr.on('data', (d) => { stderr = (stderr + d).slice(-500) })
    child.stdin.on('error', () => {})
    child.stdin.end(prompt)
    await new Promise((resolve) => { child.on('close', resolve); child.on('error', (e) => { stderr = e.message; resolve() }) })
    clearTimeout(timer)
    if (!finished) send({ type: 'error', message: `Claude Code dừng giữa chừng. ${stderr.trim()}`.trim() })
    res.end()
  } finally {
    running--
  }
}

/* ---------- Máy chủ ---------- */

function json(res, status, body) {
  res.writeHead(status, { 'content-type': 'application/json; charset=utf-8', 'cache-control': 'no-store' })
  res.end(JSON.stringify(body))
}

/** Chỉ nhận từ trang web đang mở trên chính máy này: trang khác không gọi nhờ được Claude Code của người dùng. */
function allowed(req) {
  const local = /^(::1|127\.|::ffff:127\.)/.test(req.socket.remoteAddress ?? '')
  const host = req.headers.host ?? ''
  const hostOk = /^(([a-z0-9-]+\.)*localhost|127\.0\.0\.1|\[::1\])(:\d+)?$/i.test(host)
  const origin = req.headers.origin
  const originOk = !origin || origin === `http://${host}` || origin === `https://${host}`
  return local && hostOk && originOk && (req.method === 'GET' || req.headers['x-team-chat'] === '1')
}

async function readBody(req) {
  let raw = ''
  req.setEncoding('utf8')
  for await (const chunk of req) {
    raw += chunk
    if (raw.length > 40_000) throw new Error('Nội dung quá dài.')
  }
  return JSON.parse(raw || '{}')
}

async function handle(req, res) {
  const path = req.url.split('?')[0]
  if (!allowed(req)) return json(res, 403, { message: 'Chỉ dùng được từ web đang chạy trên máy này.' })
  if (req.method === 'GET' && path === '/widget.js') {
    res.writeHead(200, { 'content-type': 'text/javascript; charset=utf-8', 'cache-control': 'no-store' })
    return res.end(await readFile(join(HERE, 'widget.js')))
  }
  if (req.method === 'GET' && path === '/info') return json(res, 200, await info())
  if (req.method === 'GET' && path === '/notes') return json(res, 200, (await readNotes()).filter((n) => !n.deleted))
  if (req.method === 'POST' && path === '/notes') {
    try { return json(res, 200, await saveNote(await readBody(req))) } catch (e) { return json(res, 400, { message: e.message }) }
  }
  if (req.method === 'POST' && path === '/login') {
    const bin = findClaude()
    if (!bin) return json(res, 503, { message: 'Máy này chưa cài Claude Code.' })
    await openLogin(bin)
    return json(res, 200, {})
  }
  if (req.method === 'POST' && path === '/ask') return ask(await readBody(req), req, res)
  return json(res, 404, { message: 'Không có đường dẫn này.' })
}

export default function teamChat() {
  return {
    name: 'crabshare-team-chat',
    apply: 'serve',
    configureServer(server) {
      server.middlewares.use(BASE, (req, res) => {
        handle(req, res).catch((e) => { if (res.headersSent) res.end(); else json(res, 500, { message: e.message }) })
      })
    },
    transformIndexHtml: () => [{ tag: 'script', attrs: { type: 'module', src: `${BASE}/widget.js` }, injectTo: 'body' }],
  }
}
