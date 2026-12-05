"""Local, conservative colour cue in a yellow transillumination photograph."""
from collections import deque
from math import hypot
from statistics import median

from PIL import Image, ImageFilter, ImageOps


def shell_core(image):
    """Find the thickest central dark shell region. Thin legs and ties score poorly."""
    w, h = image.size
    mask = Image.new("L", image.size)
    mask.putdata([255 if max(r, g) < 148 and b < 140 and g >= r * .56
                  else 0 for r, g, b in image.getdata()])
    mask = mask.filter(ImageFilter.MaxFilter(5)).filter(ImageFilter.MinFilter(5))
    # City-block distance from the edge, with the photo boundary treated as background.
    dist = list(mask.getdata())
    for y in range(h):
        for x in range(w):
            i = y*w+x
            if x == 0 or y == 0 or x == w-1 or y == h-1:
                dist[i] = 0
            elif dist[i]:
                dist[i] = 1 + min(dist[i-1], dist[i-w])
    for i in range(w*h-w-2, w, -1):
        if dist[i]:
            dist[i] = min(dist[i], 1 + min(dist[i+1], dist[i+w]))
    def score(i):
        x, y = i % w, i // w
        offset = hypot((x-w/2)/w, (y-h/2)/h)
        return dist[i] * max(0, 1 - 1.45*offset)
    center = max(range(w*h), key=score)
    radius = dist[center]
    if radius < max(8, min(w, h)*.065) or radius > min(w, h)*.50:
        return []
    cx, cy = center % w, center // w
    # Stay inside the shell; omit front glare, claws, straps and the tray.
    # Use local shape to orient the oval for landscape or portrait captures.
    horizontal = sum(dist[cy*w+x] > radius*.22 for x in range(max(0,cx-2*radius), min(w,cx+2*radius+1)))
    vertical = sum(dist[y*w+cx] > radius*.22 for y in range(max(0,cy-2*radius), min(h,cy+2*radius+1)))
    rx, ry = (1.23*radius, .82*radius) if horizontal >= vertical else (.82*radius, 1.23*radius)
    # A visible lamp at the rim anchors the near side. Re-centre on the shell
    # illuminated behind it rather than on a thick claw connected to the body.
    pixels = list(image.getdata())
    yellow = Image.new("L", image.size)
    yellow.putdata([255 if r > 232 and g > 208 and r-b > 45 else 0 for r, g, b in pixels])
    halo = list(yellow.filter(ImageFilter.BoxBlur(max(2, round(radius*.18)))).getdata())
    hotspots = [i for i, (r,g,b) in enumerate(pixels) if min(r,g) > 245 and b > 196
                and halo[i] > 50 and hypot(i%w-cx, i//w-cy) < 2.7*radius]
    if hotspots:
        lamp = max(hotspots, key=lambda i: halo[i]*(1-.22*hypot(i%w-w/2, i//w-h/2)/radius))
        lx, ly = lamp % w, lamp // w
        near = [i for i in hotspots if hypot(i%w-lx, i//w-ly) < .55*radius]
        lx, ly = median(i%w for i in near), median(i//w for i in near)
        shell = [i for i,(r,g,b) in enumerate(pixels) if .35*radius < hypot(i%w-lx, i//w-ly) < 1.9*radius
                 and 24 < max(r,g) < 140 and g >= r*.56 and b < g*.88]
        if len(shell) >= radius**2*.30:
            dx = sum(i%w-lx for i in shell)/len(shell)
            dy = sum(i//w-ly for i in shell)/len(shell)
            if max(abs(dx), abs(dy)) > radius*.12:
                if abs(dy) >= abs(dx):
                    cx, cy = lx, ly + (.96*radius if dy > 0 else -.96*radius)
                    rx, ry = 1.02*radius, .66*radius
                else:
                    cx, cy = lx + (.96*radius if dx > 0 else -.96*radius), ly
                    rx, ry = .66*radius, 1.02*radius
    return [y*w+x for y in range(max(0,int(cy-ry)), min(h,int(cy+ry)+1))
            for x in range(max(0,int(cx-rx)), min(w,int(cx+rx)+1))
            if ((x-cx)/rx)**2 + ((y-cy)/ry)**2 <= 1]


def detect_roe_sign(path):
    """True/False for a readable shell, None when the capture cannot be assessed."""
    with Image.open(path) as source:
        image = ImageOps.exif_transpose(source).convert("RGB")
        image.thumbnail((256, 256), Image.Resampling.LANCZOS)
    core = shell_core(image)
    if not core:
        return None
    pixels = list(image.getdata())
    readable = [i for i in core if sum(pixels[i]) >= 96 and max(pixels[i]) < 248]
    if len(readable) < .48*len(core):
        return None
    def chroma(i):
        r, g, _ = pixels[i]
        return (r-g)/max(1, r+g)
    threshold = max(.22, median(chroma(i) for i in readable) + .14)
    candidates = set()
    for i in readable:
        r, g, b = pixels[i]
        if g >= .38*r and r-g >= 18 and g-b >= 10 and chroma(i) >= threshold:
            candidates.add(i)
    # One coherent patch anywhere in the shell is sufficient, even on only one side.
    w = image.width
    while candidates:
        queue = deque([candidates.pop()])
        xs, ys = [], []
        while queue:
            i = queue.popleft()
            xs.append(i % w)
            ys.append(i // w)
            for n in (i-1, i+1, i-w, i+w):
                if n in candidates and abs(n % w - i % w) <= 1:
                    candidates.remove(n)
                    queue.append(n)
        width, height = max(xs)-min(xs)+1, max(ys)-min(ys)+1
        if (len(xs) >= max(12, len(core)*.022) and min(width, height) >= 3
                and len(xs) >= .28*width*height):
            return True
    return False
