import http.server, json, re, signal, subprocess, threading, time, urllib.request
from camera_preview import JpegFrames
origin = 'http://127.0.0.1:8088'
port = 18091
def read(path):
    with urllib.request.urlopen(origin+path, timeout=3) as r: return r.read()
def state(): return json.loads(read('/api/state'))
def post(path, data):
    token = re.search(rb'name="gradeai-token" content="([^"]+)"',read('/diagnostics')).group(1).decode()
    req=urllib.request.Request(origin+path, data=json.dumps(data).encode(), headers={'Content-Type':'application/json','Origin':origin,'X-GradeAI-Token':token})
    with urllib.request.urlopen(req,timeout=4) as r: return json.load(r)
def lamp(**opts):
    return post('/api/action', dict(op='light',channel='red',allow_open_door=True,**opts))['operation_id']
def idle(s):
    return s['hardware_online'] and not any((s['busy'],s['armed'],s['lights']['red'],s['lights']['white'],s.get('camera_enabled')))
def yellow():
    global operation
    start=time.monotonic(); initial=state()
    if not idle(initial): raise RuntimeError('Station busy or camera on')
    while time.monotonic()-start<8.2:
        s=state()
        if not idle(s) or s['last_operation']!=initial['last_operation']: raise RuntimeError('Station changed')
        time.sleep(.12)
    red=lamp(duration_s=1)
    last_on=0; limit=time.monotonic()+5
    while time.monotonic()<limit:
        t=time.monotonic(); s=state()
        if s['busy'] and s['operation_id']==red and s['lights']['red']: last_on=t
        if not s['busy'] and (s['last_operation'] or {}).get('operation_id')==red and s['last_operation']['ok']: break
        time.sleep(.05)
    else: raise RuntimeError('No red transition')
    time.sleep(.35)
    if time.monotonic()-last_on>2: raise RuntimeError('Missed quick toggle')
    operation=lamp(hold_until_stopped=True)
    while time.monotonic()-last_on<3:
        s=state()
        if s['operation_id']==operation and s['lights']['red']: return
        time.sleep(.04)
    raise RuntimeError('Missed yellow transition')
html="""<!doctype html><html lang=vi><meta charset=utf-8><meta name=viewport content="width=device-width,initial-scale=1"><title>GradeAI · Camera trực tiếp</title><style>*{box-sizing:border-box}body{margin:0;background:#171917;color:white;font:16px system-ui}main{padding:12px;max-width:1150px;margin:auto}header{display:flex;align-items:center;justify-content:space-between;gap:12px}button{font:inherit;padding:8px;border-radius:8px;cursor:pointer}img{display:block;margin:12px auto;width:100%;max-height:78vh;object-fit:contain}p{font-size:14px}</style><main><header><b>GradeAI · Camera trực tiếp</b><button id=stop>Tắt đèn và camera</button></header><img id=cam alt="Hình từ camera Pi"><p id=note>Đang nhận hình…</p></main><script>
let live=true,last=0,url,ms=0;const cam=document.querySelector('#cam'),note=document.querySelector('#note');
async function frames(){while(live){try{const r=await fetch('/frame?after='+last,{cache:'no-store'});if(!r.ok)throw Error();const next=URL.createObjectURL(await r.blob());if(!live){URL.revokeObjectURL(next);break}cam.src=next;await cam.decode();if(url)URL.revokeObjectURL(url);url=next;last=Number(r.headers.get('X-Frame'));if(live)note.textContent='Trực tiếp · Khung '+last;}catch{if(live){note.textContent='Đang chờ camera…';await new Promise(r=>setTimeout(r,500));}}}}
document.querySelector('#stop').onclick=async()=>{try{const r=await fetch('/stop',{method:'POST',headers:{'X-GradeAI-View':'1'}});if(!r.ok)throw Error();live=false;note.textContent='Đã dừng xem';document.querySelector('#stop').disabled=true}catch{note.textContent='Chưa nhận được lệnh dừng';}};frames();</script></html>""".encode()
stop=threading.Event(); cond=threading.Condition(); latest=b''; seq=0; operation=None; proc=None
class Handler(http.server.BaseHTTPRequestHandler):
    def log_message(self,*args): pass
    def reply(self,status,body=b'',kind='text/plain',n=0):
        self.send_response(status); self.send_header('Content-Type',kind); self.send_header('Cache-Control','no-store'); self.send_header('Content-Length',str(len(body))); self.send_header('X-Frame',str(n)); self.end_headers(); self.wfile.write(body)
    def do_GET(self):
        if self.headers.get('Host')!='127.0.0.1:18091': return self.reply(403)
        if self.path=='/': return self.reply(200,html,'text/html; charset=utf-8')
        if not re.fullmatch(r'/frame\?after=\d+', self.path): return self.reply(404)
        after=int(self.path.split('=')[1])
        with cond:
            cond.wait_for(lambda: seq>after or stop.is_set(),timeout=3)
            data,n=latest,seq
        if n<=after or stop.is_set(): return self.reply(503)
        self.reply(200,data,'image/jpeg',n)
    def do_POST(self):
        if (self.path!='/stop' or self.headers.get('Host')!='127.0.0.1:18091' or self.headers.get('Origin')!='http://127.0.0.1:18091' or self.headers.get('X-GradeAI-View')!='1'): return self.reply(403)
        stop.set();self.reply(200)
def camera():
    global latest,seq
    parser=JpegFrames()
    try:
        while not stop.is_set():
            chunk=proc.stdout.read1(65536)
            if not chunk: break
            for frame in parser.feed(chunk):
                with cond:
                    latest=frame; seq+=1; cond.notify_all()
    finally: stop.set()
def halt(*args): stop.set()
server=http.server.ThreadingHTTPServer(('127.0.0.1',port),Handler)
try:
    yellow()
    print('YELLOW ACTIVE',flush=True)
    for sig in [signal.SIGHUP,signal.SIGTERM,signal.SIGINT]: signal.signal(sig,halt)
    proc=subprocess.Popen(['rpicam-vid','--nopreview','-t','0','--codec','mjpeg','--mode','1640:1232','--width','800','--height','600','--framerate','8','--quality','77','--awbgains','1.6,1.5','--flush','--verbose','0','-o','-'],stdout=subprocess.PIPE)
    threading.Thread(target=camera,daemon=True).start()
    threading.Thread(target=server.serve_forever,daemon=True).start()
    while not stop.wait(.65):
        s=state()
        if s.get('operation_id')!=operation or not s['busy'] or not s['lights']['red']: break
finally:
    stop.set()
    if proc is not None:
        proc.terminate()
        try: proc.wait(timeout=3)
        except subprocess.TimeoutExpired: proc.kill();proc.wait()
    if operation and state().get('operation_id')==operation: post('/api/stop',{'operation_id':operation})
    server.server_close()
