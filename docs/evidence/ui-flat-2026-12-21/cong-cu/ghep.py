"""Ghép ảnh trước/sau: python ghep.py <thư mục trước> <thư mục sau> <thư mục ra>. Cần Pillow."""
import json, os, re, sys, unicodedata
from PIL import Image, ImageDraw, ImageFont
sys.stdout.reconfigure(encoding='utf8'); a, b, out = sys.argv[1:4]; os.makedirs(out, exist_ok=True)
rows = {}
for d in (b, a):
    for l in open(f'{d}/log.jsonl', encoding='utf8'):
        r = json.loads(l); rows[r['id']] = r
def slug(t):
    t = unicodedata.normalize('NFD', t.replace('đ', 'd').replace('Đ', 'D')).encode('ascii', 'ignore').decode()
    return re.sub(r'[^a-zA-Z0-9]+', '-', t).strip('-').lower()
f = ImageFont.truetype('C:/Windows/Fonts/segoeuib.ttf', 28); n = 0; le = []
for i, r in sorted(rows.items(), key=lambda x: x[1]['path']):
    pa, pb = f'{a}/{i}.jpg', f'{b}/{i}.jpg'
    name = slug(r['path'] + ' ' + r['tabs'])[:60] or 'trang-chu'
    if r['dialog']: name += '-hop-thoai'
    if not (os.path.exists(pa) and os.path.exists(pb)): le.append(f"{name} {i}: thiếu ảnh {'sau' if os.path.exists(pa) else 'trước'}"); continue
    x, y = Image.open(pa).convert('RGB'), Image.open(pb).convert('RGB')
    o = Image.new('RGB', (x.width + y.width + 30, max(x.height, y.height) + 48), '#c9cfcc'); g = ImageDraw.Draw(o)
    for px, t, m in ((0, 'TRƯỚC', x), (x.width + 30, 'SAU', y)): g.text((px + 12, 5), t, font=f, fill='#17211d'); o.paste(m, (px, 48))
    o.save(f'{out}/{name}-{i}.jpg', quality=80); n += 1
print(n, 'cặp ảnh'); print(*le, sep='\n')
