/*
 * Bong bóng hỏi nghiệp vụ của nhóm. Đứng ngoài React và nằm trong shadow DOM, nên có mặt ở mọi trang, mọi vai trò
 * mà không đụng tới giao diện của web. Chỉ được plugin.mjs chèn vào khi chạy dev.
 */
const BASE = '/__team-chat'
const CHAT_KEY = 'team-chat'
const NAME_KEY = 'team-chat-name'

const ROLES = {
  Customer: 'Khách hàng', Investor: 'Nhà đầu tư', OperatorMember: 'Người nuôi',
  QcInspector: 'Kiểm phẩm', PlatformAdmin: 'Admin', EvidenceReviewer: 'Duyệt bằng chứng',
}

const CSS = `
:host { all: initial; --paper: #faf9f4; --line: rgba(21,19,15,.12); --ink: #15130f; --muted: #6b655a; --green: #10291f; --accent: #a43514;
  font-family: 'Be Vietnam Pro', system-ui, 'Segoe UI', sans-serif; color: var(--ink); font-size: 15px; line-height: 1.55; }
* { box-sizing: border-box; font: inherit; color: inherit; }
[hidden] { display: none !important; }
button { cursor: pointer; background: none; border: 0; padding: 0; }
button:disabled { cursor: default; opacity: .5; }
:focus-visible { outline: 2px solid #ec5a1f; outline-offset: 2px; }
.bubble { position: fixed; right: 18px; bottom: 18px; z-index: 110; width: 52px; height: 52px; border-radius: 50%; background: var(--green); color: #f3efe7;
  display: grid; place-items: center; box-shadow: 0 10px 28px -8px rgba(21,19,15,.55); }
.bubble:hover { background: #193d30; }
.bubble svg { width: 24px; height: 24px; }
.panel { position: fixed; right: 18px; bottom: 80px; z-index: 110; width: min(400px, calc(100vw - 24px)); height: min(600px, calc(100dvh - 100px));
  display: flex; flex-direction: column; background: var(--paper); border: 1px solid var(--line); border-radius: 14px; overflow: hidden;
  box-shadow: 0 24px 60px -18px rgba(21,19,15,.45); }
header { display: flex; align-items: center; gap: 14px; padding: 12px 14px; background: var(--green); color: #f3efe7; }
header b { font-weight: 600; margin-right: auto; }
header button { font-size: 13px; opacity: .85; padding: 4px 0; }
header button:hover, header button[aria-pressed=true] { opacity: 1; text-decoration: underline; text-underline-offset: 4px; }
.fresh { padding: 7px 14px; font-size: 12.5px; color: var(--muted); border-bottom: 1px solid var(--line); }
.fresh.warn { color: #9a5b00; background: #fcead9; }
.body { flex: 1; overflow-y: auto; padding: 14px; display: flex; flex-direction: column; gap: 14px; overscroll-behavior: contain; }
.q { align-self: flex-end; max-width: 85%; padding: 8px 12px; border-radius: 12px 12px 3px 12px; background: #e6ebe2; white-space: pre-wrap; overflow-wrap: anywhere; }
.a { overflow-wrap: anywhere; }
.a p { margin: 0 0 8px; } .a ul { margin: 0 0 8px; padding-left: 20px; } .a li { margin-bottom: 3px; } .a strong { font-weight: 600; }
.src { font-size: 12.5px; color: var(--muted); border-top: 1px solid var(--line); padding-top: 6px; }
.note-warn { font-size: 13px; color: #9a5b00; }
.err { color: #c2262c; }
.wait { color: var(--muted); }
.link { font-size: 13px; color: var(--accent); text-decoration: underline; text-underline-offset: 3px; margin-top: 6px; margin-right: 14px; }
.intro p { margin: 0 0 10px; } .sugg { display: grid; gap: 6px; }
.sugg button { text-align: left; padding: 8px 12px; border: 1px solid var(--line); border-radius: 10px; background: #fff; }
.sugg button:hover { border-color: var(--green); }
form { display: grid; gap: 8px; }
form.ask { grid-template-columns: 1fr auto; align-items: end; padding: 10px; border-top: 1px solid var(--line); background: #fff; }
textarea, input { width: 100%; border: 1px solid rgba(21,19,15,.22); border-radius: 10px; padding: 9px 11px; background: #fff; resize: none; }
label { display: grid; gap: 4px; font-size: 13px; color: var(--muted); } label > * { color: var(--ink); font-size: 15px; }
.go { background: var(--green); color: #fff; border-radius: 10px; padding: 9px 15px; font-weight: 600; }
.card { border: 1px solid var(--line); border-radius: 10px; padding: 11px 12px; background: #fff; }
.card b { font-weight: 600; } .card p { margin: 3px 0 5px; white-space: pre-wrap; overflow-wrap: anywhere; }
.login-note { font-size: 12.5px; color: var(--muted); } .card .go { margin: 4px 0 6px; } .card code { display: block; overflow-wrap: anywhere; user-select: all; }
small { font-size: 12.5px; color: var(--muted); }
code { font-family: ui-monospace, Consolas, monospace; font-size: 13.5px; background: #ebe6db; padding: 3px 7px; border-radius: 6px; }
@media (max-width: 900px) { .bubble { right: 12px; bottom: 88px; } .panel { right: 12px; bottom: 12px; height: min(620px, calc(100dvh - 24px)); z-index: 111; } }
@media (prefers-reduced-motion: no-preference) { .dots::after { content: ''; animation: dots 1.4s steps(4) infinite; } @keyframes dots { 25% { content: '.' } 50% { content: '..' } 75% { content: '...' } } }
`

/** Tạo phần tử; chữ luôn đi qua textContent nên nội dung từ máy chủ không bao giờ thành HTML. */
function h(tag, props = {}, ...children) {
  const el = document.createElement(tag)
  for (const [k, v] of Object.entries(props)) {
    if (k.startsWith('on')) el.addEventListener(k.slice(2), v)
    else if (k in el && k !== 'list') el[k] = v
    else el.setAttribute(k, v)
  }
  el.append(...children.flat().filter((c) => c != null && c !== false))
  return el
}

const bold = (text) => text.split(/\*\*(.+?)\*\*/g).map((part, i) => (i % 2 ? h('strong', {}, part) : part.replaceAll('`', '')))

function splitSource(text) {
  const at = text.search(/^\**Nguồn\**:/m)
  return at < 0 ? { main: text.trim(), source: '' } : { main: text.slice(0, at).trim(), source: text.slice(at).replaceAll('*', '').replaceAll('`', '').trim() }
}

function renderAnswer(text) {
  const out = []
  let items = null
  for (const raw of text.split('\n')) {
    const line = raw.trim().replace(/^#+\s*/, '')
    const item = line.match(/^(?:[-•*]|\d+[.)])\s+(.*)/)
    if (item) {
      if (!items) out.push(items = h('ul'))
      items.append(h('li', {}, bold(item[1])))
    } else {
      items = null
      if (line) out.push(h('p', {}, bold(line)))
    }
  }
  return out
}

const store = {
  get(area, key, fallback) { try { return JSON.parse(area.getItem(key)) ?? fallback } catch { return fallback } },
  set(area, key, value) { try { area.setItem(key, JSON.stringify(value)) } catch { /* trình duyệt chặn lưu thì thôi */ } },
}

async function api(path, body) {
  const res = await fetch(BASE + path, body && { method: 'POST', headers: { 'content-type': 'application/json', 'x-team-chat': '1' }, body: JSON.stringify(body) })
  const data = await res.json()
  if (!res.ok) throw new Error(data.message ?? 'Không gọi được máy chủ web.')
  return data
}

function currentPage() {
  const roles = store.get(sessionStorage, 'crabshare-auth', {})?.state?.user?.roles ?? []
  return {
    path: location.pathname,
    title: document.querySelector('main h1, h1')?.textContent?.trim() ?? document.title,
    role: roles.map((r) => ROLES[r] ?? r).join(', '),
  }
}

const SUGGESTIONS = [
  [/deliver|orders|offtake|direct-sales/, ['Giao cua thì trả tiền lúc nào?', 'Khi nào người mua mất cọc?']],
  [/settlement|finance|disburse/, ['Quyết toán Lô P tính thế nào?', 'Lô lỗ thì nhà đầu tư nhận lại bao nhiêu?']],
  [/decision/, ['Biểu quyết cuối hạn bán hoạt động ra sao?', 'Không ai bỏ phiếu thì sao?']],
  [/grading|qc/, ['Cua thế nào là Đạt?', 'Cua Chưa đạt bán giá bao nhiêu?']],
]

function mount() {
  const host = h('div', { id: 'team-chat' })
  const root = host.attachShadow({ mode: 'open' })
  // Gõ trong chat không kích hoạt phím tắt hay bẫy tiêu điểm của trang bên dưới.
  for (const type of ['keydown', 'keyup', 'keypress', 'focusin']) host.addEventListener(type, (e) => e.stopPropagation())

  let messages = store.get(sessionStorage, CHAT_KEY, [])
  let view = 'chat'
  let abort = null
  let status = null
  let loginCommand = 'claude auth login'
  let loginNote = ''
  let waiting = 0

  const fresh = h('div', { className: 'fresh' }, 'Đang xem bản code trên máy…')
  const body = h('div', { className: 'body', role: 'log', ariaLive: 'polite' })
  const input = h('textarea', { rows: 2, placeholder: 'Hỏi về nghiệp vụ hoặc trang đang mở', ariaLabel: 'Câu hỏi', maxLength: 2000,
    onkeydown: (e) => { if (e.key === 'Enter' && !e.shiftKey && !e.isComposing) { e.preventDefault(); send(input.value) } } })
  const go = h('button', { className: 'go', type: 'submit' }, 'Hỏi')
  const form = h('form', { className: 'ask', onsubmit: (e) => { e.preventDefault(); if (abort) abort.abort(); else send(input.value) } }, input, go)
  const notesTab = h('button', { type: 'button', onclick: () => show(view === 'notes' ? 'chat' : 'notes') }, 'Ghi chú nhóm')
  const clear = h('button', { type: 'button', onclick: () => { abort?.abort(); messages = []; save(); show('chat'); input.focus() } }, 'Hỏi mới')
  const panel = h('section', { className: 'panel', hidden: true, role: 'dialog', ariaLabel: 'Hỏi nghiệp vụ CrabShare',
    onkeydown: (e) => { if (e.key === 'Escape') toggle(false) } },
  h('header', {}, h('b', {}, 'Hỏi nghiệp vụ'), notesTab, clear, h('button', { type: 'button', onclick: () => toggle(false) }, 'Đóng')), fresh, body, form)
  const bubble = h('button', { className: 'bubble', type: 'button', title: 'Hỏi nghiệp vụ (chỉ có trên máy nhóm)', ariaLabel: 'Hỏi nghiệp vụ', ariaExpanded: 'false', onclick: () => toggle(panel.hidden) })
  bubble.innerHTML = '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M20 11.5a7.5 7.5 0 0 1-7.5 7.5H5l1.6-2.7A7.5 7.5 0 1 1 20 11.5Z"/><path d="M10.3 9.6a2.2 2.2 0 1 1 3.1 2c-.7.3-.9.7-.9 1.3"/><path d="M12.5 15.4v.01"/></svg>'

  const save = () => store.set(sessionStorage, CHAT_KEY, messages.slice(-20))

  function toggle(open) {
    panel.hidden = !open
    bubble.ariaExpanded = String(open)
    if (open) { show(view); loadInfo(); input.focus() } else bubble.focus()
  }

  function show(next) {
    view = next
    notesTab.setAttribute('aria-pressed', String(view === 'notes'))
    form.hidden = view !== 'chat'
    if (view === 'notes') showNotes()
    else draw()
  }

  async function loadInfo() {
    try {
      const i = await api('/info')
      const date = i.developDate && new Date(i.developDate).toLocaleString('vi-VN', { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' })
      loginCommand = i.loginCommand || loginCommand
      status = !i.installed ? 'install' : !i.ready ? 'login' : null
      fresh.className = i.behind > 0 ? 'fresh warn' : 'fresh'
      fresh.textContent = i.behind > 0
        ? `Code trên máy còn thiếu ${i.behind} thay đổi mới của develop. Kéo develop về để có câu trả lời mới nhất.`
        : date ? `Trả lời theo code trên máy, có develop tới ${date}.` : 'Trả lời theo code đang có trên máy.'
      if (view === 'chat') draw()
    } catch { fresh.textContent = 'Không gọi được máy chủ web, bạn chạy lại npm run dev.' }
  }

  function loginHelp() {
    if (status === 'install') return h('div', { className: 'card' }, h('b', {}, 'Máy này chưa có Claude Code'), h('p', {}, 'Cài Claude Code và đăng nhập bằng tài khoản của bạn, rồi mở lại bong bóng này.'))
    return h('div', { className: 'card' }, h('b', {}, 'Claude Code chưa đăng nhập'),
      h('p', {}, 'Chỉ cần làm một lần, máy sẽ nhớ cho những lần sau. Mỗi câu hỏi trừ vào hạn mức gói Claude của bạn.'),
      h('button', { className: 'go', type: 'button', onclick: login }, waiting ? 'Mở lại trang đăng nhập' : 'Đăng nhập'),
      loginNote && h('p', { className: 'login-note' }, loginNote),
      // Cửa sổ đã mở thì ẩn lệnh, để không ai dán nhầm lệnh vào chỗ chờ mã.
      !waiting && h('p', { className: 'login-note' }, 'Không mở được thì chạy lệnh này trong Terminal (PowerShell):'), !waiting && h('code', {}, loginCommand))
  }

  async function login() {
    try {
      await api('/login', {})
      loginNote = 'Sang trình duyệt, bấm đồng ý trên trang Claude vừa mở. Nếu trang đưa một mã thì chép mã đó dán vào cửa sổ đen rồi Enter. Xong thì khung này tự chuyển.'
      clearInterval(waiting)
      const until = Date.now() + 10 * 60_000
      waiting = setInterval(async () => {
        const i = await api('/info').catch(() => null)
        if (!i?.ready && Date.now() < until) return
        clearInterval(waiting)
        waiting = 0
        loginNote = i?.ready ? '' : 'Chưa thấy đăng nhập xong, bạn bấm lại giúp mình.'
        if (i?.ready) status = null
        if (view === 'chat') draw()
      }, 4000)
    } catch (e) { loginNote = e.message }
    if (view === 'chat') draw()
  }

  function draw() {
    const nearEnd = body.scrollHeight - body.scrollTop - body.clientHeight < 80
    body.replaceChildren()
    if (status) body.append(loginHelp())
    if (messages.length === 0) {
      const picks = SUGGESTIONS.find(([re]) => re.test(location.pathname))?.[1] ?? ['Lô P, T, A khác nhau thế nào?', 'Khi nào người mua mất cọc?']
      body.append(h('div', { className: 'intro' },
        h('p', {}, 'Mình trả lời theo code trên máy và tài liệu của nhóm, luôn kèm nguồn. Phần nào không có, mình nói là chưa có thông tin.'),
        h('div', { className: 'sugg' }, ['Trang này dùng để làm gì?', ...picks].map((q) => h('button', { type: 'button', onclick: () => send(q) }, q)))))
    }
    messages.forEach((m) => body.append(h('div', { className: 'q' }, m.q), drawAnswer(m)))
    if (nearEnd || abort) body.scrollTop = body.scrollHeight
  }

  function drawAnswer(m) {
    const { main, source } = splitSource(m.a ?? '')
    const box = h('div', { className: 'a' }, renderAnswer(main))
    if (source) box.append(h('div', { className: 'src' }, source))
    if (m.pending) box.append(h('div', { className: 'wait dots' }, m.status ?? 'Đang tra'))
    if (m.error) box.append(h('p', { className: 'err' }, m.error))
    if (m.done && !source && !/chưa có thông tin|chỉ trả lời về/i.test(main)) box.append(h('p', { className: 'note-warn' }, 'Câu này không ghi nguồn, bạn kiểm tra lại trước khi dùng.'))
    if (m.done) box.append(h('button', { className: 'link', type: 'button', onclick: (e) => e.target.replaceWith(noteForm({ topic: m.q }, () => draw())) }, 'Sai hoặc thiếu? Bổ sung'))
    if (m.error && !m.pending) box.append(h('button', { className: 'link', type: 'button', onclick: () => { messages.splice(messages.indexOf(m), 1); send(m.q) } }, 'Hỏi lại'))
    return box
  }

  async function send(value) {
    const question = value.trim()
    if (!question || abort) return
    const turns = messages.filter((m) => m.done).slice(-3).map(({ q, a }) => ({ q, a }))
    const m = { q: question, a: '', pending: true }
    messages.push(m)
    input.value = ''
    abort = new AbortController()
    go.textContent = 'Dừng'
    if (view !== 'chat') show('chat')
    draw()
    try {
      const res = await fetch(`${BASE}/ask`, { method: 'POST', signal: abort.signal, headers: { 'content-type': 'application/json', 'x-team-chat': '1' }, body: JSON.stringify({ question, page: currentPage(), turns }) })
      if (!res.ok) throw new Error((await res.json()).message)
      const reader = res.body.pipeThrough(new TextDecoderStream()).getReader()
      let buffer = ''
      for (;;) {
        const { value: chunk, done } = await reader.read()
        if (done) break
        buffer += chunk
        const lines = buffer.split('\n')
        buffer = lines.pop()
        for (const line of lines) {
          const e = JSON.parse(line)
          if (e.type === 'status') { m.status = e.text; m.a = '' }
          if (e.type === 'text') m.a = e.text
          if (e.type === 'done') { m.a = e.text; m.done = true }
          if (e.type === 'error') { m.error = e.message; m.a = ''; if (e.code === 'login') status = 'login' }
        }
        if (view === 'chat') draw()
      }
      if (!m.done && !m.error) m.error = 'Kết nối bị ngắt giữa chừng.'
    } catch (e) {
      m.a = ''
      m.error = e.name === 'AbortError' ? 'Bạn đã dừng câu này.' : e.message
    } finally {
      delete m.pending
      delete m.status
      abort = null
      go.textContent = 'Hỏi'
      save()
      if (view === 'chat') draw()
    }
  }

  function noteForm(note, done) {
    const topic = h('input', { value: note.topic ?? '', maxLength: 300, required: true })
    const text = h('textarea', { rows: 4, value: note.text ?? '', maxLength: 2000, required: true, placeholder: 'Viết điều đúng, kèm lý do hoặc ai chốt' })
    const author = h('input', { value: store.get(localStorage, NAME_KEY, ''), maxLength: 60, required: true })
    const error = h('p', { className: 'err', role: 'alert', hidden: true })
    const el = h('form', { className: 'card', onsubmit: async (e) => {
      e.preventDefault()
      try {
        await api('/notes', { id: note.id, topic: topic.value, text: text.value, author: author.value })
        store.set(localStorage, NAME_KEY, author.value.trim())
        done(true)
      } catch (err) { error.textContent = err.message; error.hidden = false }
    } }, h('label', {}, 'Về điều gì', topic), h('label', {}, 'Nội dung đúng', text), h('label', {}, 'Tên bạn', author), error,
    h('div', {}, h('button', { className: 'go', type: 'submit' }, 'Lưu ghi chú'), ' ', h('button', { className: 'link', type: 'button', style: 'margin-left:12px', onclick: () => done(false) }, 'Bỏ')))
    return el
  }

  async function showNotes() {
    body.replaceChildren(h('p', { className: 'wait dots' }, 'Đang mở'))
    let notes
    try { notes = await api('/notes') } catch (e) { body.replaceChildren(h('p', { className: 'err' }, e.message)); return }
    if (view !== 'notes') return
    const again = () => { if (view === 'notes') showNotes() }
    const when = (at) => new Date(at).toLocaleDateString('vi-VN')
    body.replaceChildren(
      h('small', {}, 'Ghi chú được dùng ngay ở câu hỏi sau. Cả nhóm thấy khi bạn commit thư mục tools/team-chat/bo-sung.'),
      h('button', { className: 'go', type: 'button', style: 'justify-self:start;align-self:flex-start', onclick: (e) => e.target.replaceWith(noteForm({}, again)) }, 'Thêm ghi chú'),
      ...notes.map((n) => {
        const card = h('div', { className: 'card' }, h('b', {}, n.topic), h('p', {}, n.text), h('small', {}, `${n.author}, ${when(n.at)}`))
        const old = h('div', { hidden: true }, n.history.map((v) => h('p', {}, h('small', {}, `Bản cũ của ${v.author}, ${when(v.at)}: ${v.text}`))))
        const drop = h('button', { className: 'link', type: 'button', onclick: async () => {
          if (drop.dataset.sure !== '1') { drop.dataset.sure = '1'; drop.textContent = 'Bấm lần nữa để xoá'; return }
          try { await api('/notes', { id: n.id, author: store.get(localStorage, NAME_KEY, '') || n.author, deleted: true }); again() } catch (e) { card.append(h('p', { className: 'err' }, e.message)) }
        } }, 'Xoá')
        card.append(h('div', {}, h('button', { className: 'link', type: 'button', onclick: () => card.replaceWith(noteForm(n, again)) }, 'Sửa'),
          n.history.length > 0 && h('button', { className: 'link', type: 'button', onclick: () => { old.hidden = !old.hidden } }, 'Bản cũ'), drop), old)
        return card
      }),
      ...(notes.length ? [] : [h('p', { className: 'wait' }, 'Chưa có ghi chú nào.')]),
    )
  }

  root.append(h('style', {}, CSS), panel, bubble)
  document.body.append(host)
}

// Bài test tự động (Playwright) không cần bong bóng này.
if (!navigator.webdriver) mount()
