"""PSX-style seamless texture generator for the Purge World (pure Python, no deps)."""
import math, random, struct, zlib, sys, os

OUT = sys.argv[1]
os.makedirs(OUT, exist_ok=True)

def clamp(x, a=0.0, b=1.0): return a if x < a else b if x > b else x
def lerp(a, b, t): return a + (b - a) * t
def smooth(e0, e1, x):
    t = clamp((x - e0) / (e1 - e0)) if e1 != e0 else (1.0 if x >= e1 else 0.0)
    return t * t * (3 - 2 * t)
def mix(c1, c2, t): return (lerp(c1[0], c2[0], t), lerp(c1[1], c2[1], t), lerp(c1[2], c2[2], t))
def mul(c, k): return (c[0] * k, c[1] * k, c[2] * k)

def save(name, w, h, px):
    """px: list of (r,g,b) floats, row-major from the top. Quantised to 5 bits/channel (PSX)."""
    raw = bytearray()
    for y in range(h):
        raw.append(0)
        row = px[y * w:(y + 1) * w]
        for (r, g, b) in row:
            for c in (r, g, b):
                v = int(clamp(c) * 255 + 0.5)
                v = (v >> 3) << 3 | (v >> 5)   # 15-bit colour depth, like the PS1
                raw.append(v)
    def chunk(t, d): return struct.pack('>I', len(d)) + t + d + struct.pack('>I', zlib.crc32(t + d) & 0xffffffff)
    png = b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', struct.pack('>IIBBBBB', w, h, 8, 2, 0, 0, 0)) \
        + chunk(b'IDAT', zlib.compress(bytes(raw), 9)) + chunk(b'IEND', b'')
    open(os.path.join(OUT, name + '.png'), 'wb').write(png)
    print('wrote', name, w, h)

# ---------------------------------------------------------------- tileable noise

class Noise:
    def __init__(self, w, h, period_x, period_y, seed):
        r = random.Random(seed)
        self.px, self.py = period_x, period_y
        self.g = [[r.random() for _ in range(period_x)] for _ in range(period_y)]
        self.sx, self.sy = period_x / w, period_y / h
    def at(self, x, y):
        fx, fy = x * self.sx, y * self.sy
        ix, iy = int(math.floor(fx)), int(math.floor(fy))
        tx, ty = fx - ix, fy - iy
        tx = tx * tx * (3 - 2 * tx); ty = ty * ty * (3 - 2 * ty)
        x0, x1 = ix % self.px, (ix + 1) % self.px
        y0, y1 = iy % self.py, (iy + 1) % self.py
        g = self.g
        a = g[y0][x0] + (g[y0][x1] - g[y0][x0]) * tx
        b = g[y1][x0] + (g[y1][x1] - g[y1][x0]) * tx
        return a + (b - a) * ty

def fbm_field(w, h, base, octaves, seed, stretch=(1, 1)):
    """Returns a w*h list in [0,1]. base = lattice cells across the texture at the first octave."""
    layers = []
    amp, total = 1.0, 0.0
    for o in range(octaves):
        p = base * (2 ** o)
        layers.append((Noise(w, h, max(1, int(p * stretch[0])), max(1, int(p * stretch[1])), seed * 131 + o), amp))
        total += amp
        amp *= 0.5
    out = [0.0] * (w * h)
    for y in range(h):
        for x in range(w):
            v = 0.0
            for n, a in layers:
                v += n.at(x, y) * a
            out[y * w + x] = v / total
    return out

def cracks(w, h, base, seed, density=0.5):
    """Thin, sparse crack lines in [0,1] (1 = crack)."""
    r = ridged(fbm_field(w, h, base, 4, seed))
    m = fbm_field(w, h, 3, 3, seed + 77)
    lo = 0.72 - density * 0.25
    return [smooth(0.965, 0.99, r[i]) * smooth(lo, lo + 0.1, m[i]) for i in range(w * h)]

def ridged(field):
    return [1.0 - abs(v * 2 - 1) for v in field]

# ---------------------------------------------------------------- voronoi (tileable)

def voronoi(w, h, cells_x, cells_y, seed, jitter=0.85):
    r = random.Random(seed)
    pts = {}
    for cy in range(cells_y):
        for cx in range(cells_x):
            pts[(cx, cy)] = ((cx + 0.5 + (r.random() - 0.5) * jitter) * w / cells_x,
                             (cy + 0.5 + (r.random() - 0.5) * jitter) * h / cells_y,
                             r.random(), r.random())
    d1s, d2s, ids = [0.0] * (w * h), [0.0] * (w * h), [None] * (w * h)
    cw, ch = w / cells_x, h / cells_y
    for y in range(h):
        cy0 = int(y / ch)
        for x in range(w):
            cx0 = int(x / cw)
            best = sec = 1e9; bid = None
            for dy in (-1, 0, 1):
                for dx in (-1, 0, 1):
                    cx, cy = cx0 + dx, cy0 + dy
                    p = pts[(cx % cells_x, cy % cells_y)]
                    ox = p[0] + (cx - cx % cells_x) * cw
                    oy = p[1] + (cy - cy % cells_y) * ch
                    d = math.hypot(x - ox, y - oy)
                    if d < best: sec = best; best = d; bid = p
                    elif d < sec: sec = d
            i = y * w + x
            d1s[i], d2s[i], ids[i] = best, sec, bid
    return d1s, d2s, ids

# ---------------------------------------------------------------- textures

def cobblestone(name='cobblestone', seed=1, cells=9, base=(0.26, 0.25, 0.23), gap=(0.07, 0.06, 0.05), blood=0.0):
    W = H = 256
    d1, d2, ids = voronoi(W, H, cells, cells, seed)
    grime = fbm_field(W, H, 4, 5, seed + 7)
    fine = fbm_field(W, H, 32, 2, seed + 9)
    stain = fbm_field(W, H, 3, 4, seed + 11)
    cell = W / cells
    px = []
    for i in range(W * H):
        edge = (d2[i] - d1[i]) / cell
        m = smooth(0.03, 0.12, edge)
        dome = clamp(1 - d1[i] / (cell * 0.7))
        tone = 0.75 + ids[i][2] * 0.45
        c = mul(base, tone * (0.65 + 0.45 * dome) * (0.8 + 0.4 * fine[i]))
        c = mix(gap, c, m)
        c = mul(c, 0.7 + 0.5 * grime[i])
        if blood > 0:
            b = smooth(0.62 - blood * 0.12, 0.72 - blood * 0.12, stain[i])
            c = mix(c, mul((0.30, 0.03, 0.03), 0.6 + 0.6 * fine[i]), b * 0.85)
        px.append(c)
    save(name, W, H, px)

def flagstone(name, seed, base, blood):
    W = H = 256
    d1, d2, ids = voronoi(W, H, 5, 5, seed, jitter=0.6)
    grime = fbm_field(W, H, 4, 5, seed + 3)
    fine = fbm_field(W, H, 24, 3, seed + 4)
    stain = fbm_field(W, H, 3, 5, seed + 5)
    crack = cracks(W, H, 6, seed + 6, 0.6)
    cell = W / 5
    px = []
    for i in range(W * H):
        edge = (d2[i] - d1[i]) / cell
        m = smooth(0.02, 0.06, edge)
        tone = 0.8 + ids[i][2] * 0.35
        c = mul(base, tone * (0.75 + 0.4 * fine[i]))
        c = mul(c, 1 - 0.5 * crack[i])
        c = mix((0.05, 0.045, 0.04), c, m)
        c = mul(c, 0.65 + 0.55 * grime[i])
        if blood:
            b = smooth(0.58, 0.66, stain[i])
            c = mix(c, mul((0.32, 0.02, 0.02), 0.55 + 0.7 * fine[i]), b * 0.9)
        px.append(c)
    save(name, W, H, px)

def blocks(name, seed, rows, per_row, base, mortar, streaks=0.5, moss=0.0, tone_var=0.3, W=256, H=256, mortar_px=3):
    grime = fbm_field(W, H, 4, 5, seed)
    fine = fbm_field(W, H, 32, 3, seed + 1)
    drip = fbm_field(W, H, 16, 3, seed + 2, stretch=(1, 0.08))
    mossn = fbm_field(W, H, 5, 4, seed + 3)
    r = random.Random(seed)
    rh = H / rows
    tones = [[0.8 + r.random() * tone_var for _ in range(per_row + 1)] for _ in range(rows)]
    px = []
    for y in range(H):
        row = int(y / rh)
        ly = y - row * rh
        off = (rh * 0) + (W / per_row * 0.5 if row % 2 else 0)
        for x in range(W):
            bw = W / per_row
            xx = (x + off) % W
            col = int(xx / bw)
            lx = xx - col * bw
            edge = min(lx, bw - lx, ly, rh - ly)
            m = smooth(mortar_px * 0.5, mortar_px * 1.6, edge)
            i = y * W + x
            bevel = smooth(0, mortar_px * 3, edge)
            c = mul(base, tones[row][col] * (0.7 + 0.45 * fine[i]) * (0.82 + 0.18 * bevel))
            c = mix(mortar, c, m)
            c = mul(c, 1 - streaks * 0.6 * smooth(0.45, 0.75, drip[i]) * (y / H * 0.6 + 0.4))
            c = mul(c, 0.7 + 0.5 * grime[i])
            if moss > 0:
                mm = smooth(0.55, 0.7, mossn[i] + (y / H) * 0.25 * moss) * moss
                c = mix(c, mul((0.13, 0.16, 0.08), 0.7 + 0.6 * fine[i]), mm)
            px.append(c)
    save(name, W, H, px)

def slate_roof(name='slate_roof', seed=21, base=(0.15, 0.16, 0.19), rows=10, per_row=7):
    W = H = 256
    fine = fbm_field(W, H, 24, 3, seed)
    grime = fbm_field(W, H, 4, 4, seed + 1)
    r = random.Random(seed)
    rh = H / rows
    tones = [[0.75 + r.random() * 0.45 for _ in range(per_row + 1)] for _ in range(rows)]
    px = []
    for y in range(H):
        row = int(y / rh); ly = (y - row * rh) / rh
        off = (W / per_row * 0.5) if row % 2 else 0
        for x in range(W):
            bw = W / per_row
            xx = (x + off) % W
            col = int(xx / bw); lx = (xx - col * bw) / bw
            # rounded bottom of each slate; gaps between slates
            curve = 0.82 + 0.18 * math.sqrt(max(0.0, 1 - (lx * 2 - 1) ** 2))
            inside = ly < curve and 0.04 < lx < 0.96
            i = y * W + x
            shade = 0.55 + 0.45 * ly   # shadow of the row above at the top
            c = mul(base, tones[row][col] * shade * (0.75 + 0.4 * fine[i]))
            if not inside:
                c = mul(base, 0.35)
            c = mul(c, 0.75 + 0.45 * grime[i])
            px.append(c)
    save(name, W, H, px)

def plaster(name='plaster', seed=31, base=(0.42, 0.39, 0.33)):
    W = H = 256
    n = fbm_field(W, H, 4, 6, seed)
    fine = fbm_field(W, H, 40, 2, seed + 1)
    crack = cracks(W, H, 5, seed + 2, 0.6)
    damp = fbm_field(W, H, 6, 3, seed + 3, stretch=(1, 0.3))
    brick = fbm_field(W, H, 3, 4, seed + 4)
    px = []
    for y in range(H):
        for x in range(W):
            i = y * W + x
            c = mul(base, 0.7 + 0.45 * n[i] + 0.08 * fine[i])
            c = mul(c, 1 - 0.55 * crack[i])
            c = mix(c, mul((0.2, 0.19, 0.15), 1), smooth(0.5, 0.8, damp[i] * 0.6 + (y / H) * 0.5) * 0.7)
            # chunks of plaster fallen off showing dark brick
            if brick[i] > 0.72:
                bx = (x // 16 + (y // 8) % 2) % 2
                c = mix(c, (0.22, 0.12, 0.09) if (y % 8) > 1 and (x % 16) > 1 else (0.1, 0.09, 0.08), 0.85)
            px.append(c)
    save(name, W, H, px)

def planks(name='planks', seed=41, base=(0.24, 0.2, 0.16), count=6, vertical=True, W=256, H=256):
    grain = fbm_field(W, H, 8, 4, seed, stretch=(1, 0.06) if vertical else (0.06, 1))
    grime = fbm_field(W, H, 4, 4, seed + 1)
    rot = fbm_field(W, H, 3, 4, seed + 2)
    r = random.Random(seed)
    tones = [0.7 + r.random() * 0.5 for _ in range(count)]
    offs = [r.random() for _ in range(count)]
    px = []
    for y in range(H):
        for x in range(W):
            u, v = (x, y) if vertical else (y, x)
            pw = W / count
            k = int(u / pw); lu = u - k * pw
            i = y * W + x
            g = grain[i]
            c = mul(base, tones[k] * (0.6 + 0.7 * g))
            gap = smooth(0, 2.5, min(lu, pw - lu))
            c = mul(c, 0.25 + 0.75 * gap)
            # plank ends
            if int((v / H + offs[k]) * 2) != int(((v + 1) / H + offs[k]) * 2):
                c = mul(c, 0.3)
            # nails
            if (abs(lu - pw * 0.5) < 2 and (v + int(offs[k] * 97)) % 64 < 3):
                c = (0.08, 0.07, 0.06)
            c = mul(c, 0.7 + 0.45 * grime[i])
            c = mix(c, (0.08, 0.08, 0.05), smooth(0.7, 0.85, rot[i]) * 0.6)
            px.append(c)
    save(name, W, H, px)

def rusted_iron(name='rusted_iron', seed=51):
    W = H = 256
    n = fbm_field(W, H, 4, 6, seed)
    rust = fbm_field(W, H, 5, 5, seed + 1)
    streak = fbm_field(W, H, 20, 3, seed + 2, stretch=(1, 0.05))
    fine = fbm_field(W, H, 48, 2, seed + 3)
    px = []
    for y in range(H):
        for x in range(W):
            i = y * W + x
            c = mul((0.2, 0.2, 0.21), 0.7 + 0.5 * n[i] + 0.1 * fine[i])
            rr = smooth(0.58, 0.72, rust[i] + streak[i] * 0.2)
            c = mix(c, mul((0.26, 0.13, 0.06), 0.6 + 0.7 * fine[i]), rr * 0.85)
            # plate seams and rivets
            sx, sy = x % 128, y % 128
            if sx < 2 or sy < 2: c = mul(c, 0.4)
            for rx, ry in ((8, 8), (120, 8), (8, 120), (120, 120), (64, 8), (8, 64), (120, 64), (64, 120)):
                d = math.hypot(sx - rx, sy - ry)
                if d < 3.2: c = mul(mix(c, (0.3, 0.29, 0.28), 0.5), 1.2 - d * 0.15)
            px.append(c)
    save(name, W, H, px)

def corrugated(name='corrugated', seed=61):
    W = H = 256
    rust = fbm_field(W, H, 4, 5, seed)
    streak = fbm_field(W, H, 24, 3, seed + 1, stretch=(1, 0.04))
    fine = fbm_field(W, H, 40, 2, seed + 2)
    px = []
    for y in range(H):
        for x in range(W):
            i = y * W + x
            ridge = 0.6 + 0.4 * math.sin(x / W * math.pi * 2 * 16)
            c = mul((0.3, 0.31, 0.28), ridge * (0.8 + 0.3 * fine[i]))
            c = mix(c, mul((0.27, 0.13, 0.06), ridge), smooth(0.58, 0.72, rust[i] + streak[i] * 0.25 - (1 - y / H) * 0.1) * 0.85)
            px.append(c)
    save(name, W, H, px)

def sandbags(name='sandbags', seed=71):
    W = H = 256
    rows, per = 6, 3
    weave = [((x // 2 + y // 2) % 2) * 0.08 for y in range(4) for x in range(4)]
    fine = fbm_field(W, H, 40, 2, seed)
    dirt = fbm_field(W, H, 4, 4, seed + 1)
    rh = H / rows
    px = []
    for y in range(H):
        row = int(y / rh); ly = (y - row * rh) / rh
        off = (W / per * 0.5) if row % 2 else 0
        for x in range(W):
            bw = W / per
            xx = (x + off) % W
            lx = ((xx % bw) / bw)
            # pillow shape
            ex, ey = lx * 2 - 1, ly * 2 - 1
            d = ex ** 4 + ey ** 2
            i = y * W + x
            shade = clamp(1.1 - d) * 0.8 + 0.2
            c = mul((0.42, 0.36, 0.25), shade * (0.8 + 0.25 * fine[i]) + weave[(y % 4) * 4 + x % 4])
            if d > 1: c = (0.08, 0.07, 0.05)
            c = mul(c, 0.7 + 0.45 * dirt[i])
            px.append(c)
    save(name, W, H, px)

def concrete(name='concrete', seed=81):
    W = H = 256
    n = fbm_field(W, H, 4, 6, seed)
    fine = fbm_field(W, H, 48, 2, seed + 1)
    crack = cracks(W, H, 4, seed + 2, 0.5)
    stain = fbm_field(W, H, 10, 3, seed + 3, stretch=(1, 0.1))
    px = []
    for y in range(H):
        for x in range(W):
            i = y * W + x
            c = mul((0.36, 0.36, 0.34), 0.75 + 0.35 * n[i] + 0.15 * fine[i])
            c = mul(c, 1 - 0.6 * crack[i])
            c = mul(c, 1 - 0.4 * smooth(0.55, 0.8, stain[i]))
            if y % 64 < 1: c = mul(c, 0.7)
            px.append(c)
    save(name, W, H, px)

def canvas(name='canvas_tarp', seed=91, base=(0.23, 0.25, 0.16)):
    W = H = 256
    folds = fbm_field(W, H, 3, 3, seed)
    fine = fbm_field(W, H, 64, 1, seed + 1)
    stain = fbm_field(W, H, 5, 4, seed + 2)
    px = []
    for y in range(H):
        for x in range(W):
            i = y * W + x
            weave = 0.06 if (x + y) % 2 else -0.04
            c = mul(base, 0.7 + 0.5 * folds[i] + weave + 0.1 * fine[i])
            c = mul(c, 1 - 0.45 * smooth(0.6, 0.75, stain[i]))
            px.append(c)
    save(name, W, H, px)

def ground(name, seed, base, var, spots=None, blades=False, char=False, pebbles=False):
    W = H = 256
    n = fbm_field(W, H, 4, 6, seed)
    fine = fbm_field(W, H, 48, 2, seed + 1)
    sp = fbm_field(W, H, 6, 4, seed + 2)
    bl = fbm_field(W, H, 48, 2, seed + 3, stretch=(1, 0.25)) if blades else None
    r = random.Random(seed)
    peb = set()
    if pebbles:
        for _ in range(140):
            cx, cy, rad = r.randrange(W), r.randrange(H), r.uniform(1.2, 3.2)
            for yy in range(int(cy - rad) - 1, int(cy + rad) + 2):
                for xx in range(int(cx - rad) - 1, int(cx + rad) + 2):
                    if math.hypot(xx - cx, yy - cy) < rad: peb.add(((yy % H) * W + xx % W))
    px = []
    for i in range(W * H):
        c = mul(base, 1 - var + 2 * var * n[i] + 0.15 * (fine[i] - 0.5))
        if spots: c = mix(c, spots, smooth(0.6, 0.72, sp[i]) * 0.8)
        if blades: c = mul(c, 0.75 + 0.5 * bl[i])
        if char and fine[i] > 0.7: c = mul(c, 0.35)
        if i in peb: c = mix(c, (0.3, 0.29, 0.27), 0.8)
        px.append(c)
    save(name, W, H, px)

def rock(name='rock_cliff', seed=101):
    W = H = 256
    strata = fbm_field(W, H, 6, 4, seed, stretch=(0.15, 1))
    n = fbm_field(W, H, 5, 5, seed + 1)
    crack = cracks(W, H, 5, seed + 2, 0.9)
    px = []
    for i in range(W * H):
        c = mul((0.29, 0.28, 0.26), 0.6 + 0.35 * strata[i] + 0.35 * n[i])
        c = mul(c, 1 - 0.6 * crack[i])
        px.append(c)
    save(name, W, H, px)

def bark(name='bark', seed=111):
    W = H = 256
    f = ridged(fbm_field(W, H, 10, 4, seed, stretch=(1, 0.12)))
    n = fbm_field(W, H, 4, 4, seed + 1)
    px = []
    for i in range(W * H):
        c = mul((0.16, 0.14, 0.12), 0.5 + 0.7 * f[i] * (0.7 + 0.5 * n[i]))
        px.append(c)
    save(name, W, H, px)

def bone(name='bone', seed=121):
    W = H = 256
    n = fbm_field(W, H, 5, 5, seed)
    crack = cracks(W, H, 7, seed + 1, 0.5)
    px = []
    for i in range(W * H):
        c = mul((0.6, 0.56, 0.46), 0.7 + 0.4 * n[i])
        c = mul(c, 1 - 0.55 * crack[i])
        px.append(c)
    save(name, W, H, px)

def water(name, seed, base):
    W = H = 128
    n = fbm_field(W, H, 4, 4, seed)
    rip = fbm_field(W, H, 16, 2, seed + 1, stretch=(1, 0.4))
    px = [mul(base, 0.7 + 0.5 * n[i] + 0.2 * rip[i]) for i in range(W * H)]
    save(name, W, H, px)

# ---------------------------------------------------------------- shaped textures

def arch_shape(u, v, top=0.62):
    """Pointed (gothic) arch in a 0..1 box: v=0 bottom, 1 top. Inside if True."""
    if v <= top: return True
    # two circle arcs meeting at the apex
    r = 0.9
    t = (v - top) / (1 - top)
    yy = t * (1 - top)
    # circle centred on the opposite side
    cx1, cx2 = 0.5 + (r - 0.5), 0.5 - (r - 0.5)
    h = math.sqrt(max(0.0, r * r - yy * yy * 4.5))
    return (u > cx1 - h) and (u < cx2 + h)

def window(name, mode, seed):
    """mode: lit, dark, boarded, lit_emit."""
    W, H = 128, 256
    fine = fbm_field(W, H, 24, 2, seed)
    grime = fbm_field(W, H, 4, 4, seed + 1)
    r = random.Random(seed)
    broken = set((r.randrange(4), r.randrange(8)) for _ in range(5 if mode == 'dark' else 1))
    px = []
    for y in range(H):
        v = 1 - y / H
        for x in range(W):
            u = x / W
            i = y * W + x
            inner = arch_shape((u - 0.12) / 0.76, (v - 0.06) / 0.88) and 0.12 < u < 0.88 and 0.06 < v
            outer = arch_shape((u - 0.04) / 0.92, (v - 0.02) / 0.96) and 0.04 < u < 0.96 and 0.02 < v
            stone = mul((0.33, 0.32, 0.3), 0.7 + 0.4 * fine[i])
            if not outer:
                c = (0, 0, 0) if mode == 'lit_emit' else mul((0.2, 0.19, 0.18), 0.6 + 0.4 * fine[i])
            elif not inner:
                c = (0, 0, 0) if mode == 'lit_emit' else stone
            else:
                gu, gv = (u - 0.12) / 0.76, (v - 0.06) / 0.88
                col, row = int(gu * 4), int(gv * 8)
                lead = (abs(gu * 4 - round(gu * 4)) < 0.06) or (abs(gv * 8 - round(gv * 8)) < 0.05) or abs(gu - 0.5) < 0.02
                if mode in ('lit', 'lit_emit'):
                    glow = 0.75 + 0.35 * (1 - abs(gu - 0.5) * 2) * (1 - abs(gv - 0.45))
                    g = mul((1.0, 0.62, 0.24), glow * (0.85 + 0.25 * fine[i]))
                    if (col, row) in broken: g = mul(g, 0.35)
                    c = (0.03, 0.02, 0.01) if lead else g
                    if mode == 'lit_emit' and lead: c = (0, 0, 0)
                elif mode == 'dark':
                    g = mul((0.06, 0.07, 0.08), 0.8 + 0.6 * fine[i] + 0.4 * gv)
                    if (col, row) in broken: g = (0.01, 0.01, 0.01)
                    c = (0.02, 0.02, 0.02) if lead else g
                else:  # boarded
                    c = (0.02, 0.02, 0.02)
                    for k, (yc, ang) in enumerate(((0.25, 0.15), (0.5, -0.1), (0.75, 0.08))):
                        if abs(gv - (yc + (gu - 0.5) * ang)) < 0.07:
                            c = mul((0.27, 0.22, 0.17), 0.6 + 0.6 * fine[i] * (0.8 + k * 0.1))
            if mode != 'lit_emit':
                c = mul(c, 0.75 + 0.35 * grime[i])
            px.append(c)
    save('window_' + mode, W, H, px)

def door(name='door_gothic', seed=131):
    W, H = 128, 256
    grain = fbm_field(W, H, 8, 4, seed, stretch=(1, 0.06))
    fine = fbm_field(W, H, 24, 2, seed + 1)
    px = []
    for y in range(H):
        v = 1 - y / H
        for x in range(W):
            u = x / W; i = y * W + x
            inner = arch_shape((u - 0.1) / 0.8, v / 0.95) and 0.1 < u < 0.9
            outer = arch_shape((u - 0.02) / 0.96, v / 0.99) and 0.02 < u < 0.98
            if not outer:
                c = mul((0.2, 0.19, 0.18), 0.6 + 0.4 * fine[i])
            elif not inner:
                c = mul((0.33, 0.32, 0.3), 0.7 + 0.4 * fine[i])
            else:
                pu = (u - 0.1) / 0.8
                k = int(pu * 5); lu = pu * 5 - k
                c = mul((0.2, 0.15, 0.11), (0.6 + 0.7 * grain[i]) * (0.4 + 0.6 * smooth(0, 0.08, min(lu, 1 - lu))))
                if abs(v - 0.25) < 0.025 or abs(v - 0.62) < 0.025:
                    c = mul((0.12, 0.11, 0.11), 0.8 + 0.5 * fine[i])
                if math.hypot(u - 0.72, v - 0.42) < 0.035: c = (0.15, 0.14, 0.12)
            px.append(c)
    save(name, W, H, px)

def emblem(name='corps_banner', seed=141):
    """The Corps banner: a bone-white sword point-down through a ring, on oxblood."""
    W, H = 128, 256
    fine = fbm_field(W, H, 16, 3, seed)
    folds = fbm_field(W, H, 2, 3, seed + 1, stretch=(1, 0.2))
    px = []
    for y in range(H):
        v = y / H
        for x in range(W):
            u = x / W; i = y * W + x
            # banner tail: a swallowtail cut at the bottom
            if v > 0.86 and abs(u - 0.5) < (v - 0.86) * 2.6:
                px.append((0, 0, 0)); continue
            c = mul((0.3, 0.04, 0.04), 0.65 + 0.4 * fine[i])
            # border
            if u < 0.07 or u > 0.93 or v < 0.04: c = mul((0.12, 0.1, 0.08), 0.8 + 0.4 * fine[i])
            white = mul((0.78, 0.74, 0.64), 0.75 + 0.35 * fine[i])
            # ring
            d = math.hypot(u - 0.5, (v - 0.36) * 0.5)
            if 0.2 < d < 0.25: c = white
            # sword: blade, guard, pommel
            if abs(u - 0.5) < 0.04 * (1 - smooth(0.62, 0.72, v)) + 0.004 and 0.18 < v < 0.72: c = white
            if abs(v - 0.24) < 0.018 and abs(u - 0.5) < 0.2: c = white
            if math.hypot(u - 0.5, (v - 0.14) * 0.5) < 0.04: c = white
            c = mul(c, 0.75 + 0.4 * folds[i])
            px.append(c)
    save(name, W, H, px)

def clock(name='clock_face', seed=151):
    W = H = 128
    fine = fbm_field(W, H, 16, 2, seed)
    px = []
    for y in range(H):
        for x in range(W):
            i = y * W + x
            u, v = x / W - 0.5, 0.5 - y / H
            d = math.hypot(u, v)
            a = math.atan2(u, v)
            c = mul((0.22, 0.2, 0.18), 0.7 + 0.4 * fine[i])
            if d < 0.46: c = mul((0.62, 0.58, 0.48), 0.75 + 0.3 * fine[i])
            if 0.44 < d < 0.47: c = (0.1, 0.09, 0.08)
            # hour marks
            if 0.36 < d < 0.43 and abs(((a / (math.pi * 2)) * 12 + 0.5) % 1 - 0.5) < 0.06: c = (0.08, 0.07, 0.06)
            # hands frozen at 11:52
            for ang, ln, wd in ((-0.36, 0.22, 0.02), (-0.08 * math.pi * 2 * 0.0 - 0.1, 0.34, 0.012)):
                hx, hy = math.sin(ang * math.pi * 2 / 1), math.cos(ang * math.pi * 2 / 1)
                t = u * hx + v * hy
                perp = abs(u * hy - v * hx)
                if 0 < t < ln and perp < wd: c = (0.06, 0.05, 0.05)
            px.append(c)
    save(name, W, H, px)

def lamp_glow(name='lamp_glow'):
    W = H = 32
    px = []
    for y in range(H):
        for x in range(W):
            d = math.hypot(x / W - 0.5, y / H - 0.5)
            px.append(mul((1.0, 0.7, 0.32), clamp(1.15 - d * 1.2)))
    save(name, W, H, px)

def ember(name='embers', seed=161):
    W = H = 128
    n = fbm_field(W, H, 8, 4, seed)
    px = []
    for i in range(W * H):
        t = smooth(0.45, 0.8, n[i])
        px.append(mix((0.05, 0.03, 0.02), (1.0, 0.45, 0.1), t))
    save(name, W, H, px)

def flesh(name='flesh_growth', seed=171):
    """Monster growth crawling over ruins."""
    W = H = 256
    n = fbm_field(W, H, 5, 5, seed)
    vein = cracks(W, H, 6, seed + 1, 1.0)
    px = []
    for i in range(W * H):
        c = mul((0.3, 0.1, 0.1), 0.6 + 0.6 * n[i])
        c = mix(c, (0.5, 0.28, 0.24), vein[i])
        px.append(c)
    save(name, W, H, px)

def reeds(name='dead_reeds'):
    """Cut-out reeds/grass card: black where transparent (used with alpha clip via luminance)."""
    W, H = 128, 128
    r = random.Random(181)
    px = [(0, 0, 0)] * (W * H)
    px = list(px)
    for _ in range(40):
        x0 = r.uniform(4, W - 4); hgt = r.uniform(0.4, 0.98) * H; lean = r.uniform(-0.25, 0.25)
        col = mul((0.36, 0.32, 0.2), r.uniform(0.6, 1.1))
        for yy in range(int(hgt)):
            xx = int(x0 + lean * yy)
            wd = 1 if yy > hgt * 0.6 else 2
            for k in range(wd):
                if 0 <= xx + k < W:
                    px[(H - 1 - yy) * W + xx + k] = mul(col, 0.6 + 0.4 * yy / hgt)
    save(name, W, H, px)

which = sys.argv[2:] or None
jobs = {
    'cobblestone': lambda: cobblestone(),
    'cobblestone_bloody': lambda: cobblestone('cobblestone_bloody', seed=2, blood=1.0),
    'flagstone': lambda: flagstone('flagstone', 3, (0.3, 0.29, 0.27), False),
    'flagstone_bloody': lambda: flagstone('flagstone_bloody', 4, (0.27, 0.25, 0.23), True),
    'gothic_stone': lambda: blocks('gothic_stone', 11, 8, 4, (0.27, 0.26, 0.24), (0.08, 0.075, 0.07), streaks=0.6, moss=0.35),
    'ashlar': lambda: blocks('ashlar', 12, 4, 2, (0.4, 0.39, 0.36), (0.14, 0.13, 0.12), streaks=0.8, moss=0.0, tone_var=0.2),
    'brick_dark': lambda: blocks('brick_dark', 13, 16, 6, (0.24, 0.13, 0.1), (0.1, 0.09, 0.08), streaks=0.5, moss=0.2, mortar_px=2),
    'charred_stone': lambda: blocks('charred_stone', 14, 8, 4, (0.12, 0.11, 0.1), (0.04, 0.04, 0.04), streaks=0.9, moss=0.0),
    'slate_roof': lambda: slate_roof(),
    'slate_roof_red': lambda: slate_roof('slate_roof_red', 22, (0.2, 0.1, 0.09)),
    'plaster': lambda: plaster(),
    'plaster_green': lambda: plaster('plaster_green', 32, (0.3, 0.34, 0.28)),
    'planks': lambda: planks(),
    'planks_rotten': lambda: planks('planks_rotten', 42, (0.17, 0.16, 0.13), 8),
    'rusted_iron': lambda: rusted_iron(),
    'corrugated': lambda: corrugated(),
    'sandbags': lambda: sandbags(),
    'concrete': lambda: concrete(),
    'canvas_tarp': lambda: canvas(),
    'ground_mud': lambda: ground('ground_mud', 201, (0.16, 0.12, 0.09), 0.35, spots=(0.06, 0.05, 0.04), pebbles=True),
    'ground_deadgrass': lambda: ground('ground_deadgrass', 202, (0.26, 0.24, 0.15), 0.35, spots=(0.15, 0.12, 0.08), blades=True),
    'ground_ash': lambda: ground('ground_ash', 203, (0.28, 0.27, 0.26), 0.3, spots=(0.1, 0.1, 0.1), char=True),
    'ground_bloodsoil': lambda: ground('ground_bloodsoil', 204, (0.19, 0.07, 0.05), 0.4, spots=(0.08, 0.02, 0.02), pebbles=True),
    'rock_cliff': lambda: rock(),
    'bark': lambda: bark(),
    'bone': lambda: bone(),
    'water_murky': lambda: water('water_murky', 211, (0.05, 0.07, 0.06)),
    'water_blood': lambda: water('water_blood', 212, (0.17, 0.02, 0.02)),
    'window_lit': lambda: window('window_lit', 'lit', 301),
    'window_lit_emit': lambda: window('window_lit_emit', 'lit_emit', 301),
    'window_dark': lambda: window('window_dark', 'dark', 302),
    'window_boarded': lambda: window('window_boarded', 'boarded', 303),
    'door_gothic': lambda: door(),
    'corps_banner': lambda: emblem(),
    'clock_face': lambda: clock(),
    'lamp_glow': lambda: lamp_glow(),
    'embers': lambda: ember(),
    'flesh_growth': lambda: flesh(),
    'dead_reeds': lambda: reeds(),
}
for k, f in jobs.items():
    if which is None or k in which:
        f()
