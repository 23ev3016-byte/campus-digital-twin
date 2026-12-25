"""Makes the pictures and the plant list for CampusLook.cs (Assets/Resources/Look).
Run: College_Tracking_Project\\cv_env\\Scripts\\python.exe make_look_assets.py <folder with campus_routes.json>
Stone, brick: cut from Manas' own facade photos. Sky, plaster, grass: drawn here.
Trees and grass: placed where the satellite picture is green, away from roads and buildings.
"""
import json, math, os, sys
import cv2
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
OUT = os.path.join(ROOT, "CampusTwin", "Assets", "Resources", "Look")
FAC = os.path.join(ROOT, "facades")
rng = np.random.default_rng(7)
save = lambda n, im, q=90: cv2.imwrite(os.path.join(OUT, n), np.clip(im, 0, 255).astype(np.uint8), [cv2.IMWRITE_JPEG_QUALITY, q])


def noise(size, cells):                                  # tileable smooth noise, 0..1
    g = rng.random((cells, cells)).astype(np.float32)
    g = np.pad(g, 2, mode="wrap")
    k = size // cells
    big = cv2.resize(g, None, fx=k, fy=k, interpolation=cv2.INTER_CUBIC)
    return big[2 * k:2 * k + size, 2 * k:2 * k + size]


def fbm(size, first, octaves, gain=0.5):
    s, a, t = 0, 1.0, 0
    for o in range(octaves):
        s = s + a * noise(size, first * 2 ** o); t += a; a *= gain
    return s / t


# ---------------- walls ----------------
def tile(im, mean):                                      # mean = wanted colour, BGR: the photos were taken in weak light
    im = im.astype(np.float32)
    low = cv2.GaussianBlur(im, (0, 0), im.shape[1] / 5)
    im = im / low * np.array(mean, np.float32)            # even light, then mirror so it repeats without a seam
    im = np.hstack([im, im[:, ::-1]])
    return cv2.resize(np.vstack([im, im[::-1]]), (1024, 1024), interpolation=cv2.INTER_AREA)


a = cv2.imread(os.path.join(FAC, "facade_academic.png")); save("stone.jpg", tile(a[8:464, 70:505], (142, 186, 214)))
m = cv2.imread(os.path.join(FAC, "facade_mess.png")); save("brick.jpg", tile(m[450:800, 445:1000], (112, 148, 186)))
p = 232 + 34 * (fbm(512, 4, 6) - .5) + rng.normal(0, 3, (512, 512))
save("plaster.jpg", np.dstack([p] * 3))

# ---------------- sky (equirectangular, looking along +Z in the middle) ----------------
N = 2048
CLOUD = fbm(N, 4, 9, .55); CLOUD = (CLOUD - CLOUD.min()) / (CLOUD.max() - CLOUD.min())


def sky(w, h, top, mid, low, sun_az, sun_el, sun_col, cover, lit, dark, glow, stars=0):
    v, u = np.mgrid[0:h, 0:w].astype(np.float32)
    el = (0.5 - (v + .5) / h) * math.pi; az = ((u + .5) / w - .5) * 2 * math.pi
    d = np.dstack([np.cos(el) * np.sin(az), np.sin(el), np.cos(el) * np.cos(az)])
    sa, se = math.radians(sun_az), math.radians(sun_el)
    s = np.array([math.cos(se) * math.sin(sa), math.sin(se), math.cos(se) * math.cos(sa)])
    y = np.clip(d[..., 1], 0, 1)[..., None]
    c = lambda x: np.array(x, np.float32)
    f = np.clip(y / .28, 0, 1) ** .7; g = np.clip((y - .2) / .8, 0, 1) ** .8
    im = (c(low) * (1 - f) + c(mid) * f) * (1 - g) + c(top) * g
    ds = np.clip((d * s).sum(-1), 0, 1)[..., None]
    im = im + c(sun_col) * (glow * ds ** 6 + .5 * ds ** 60)
    if stars:
        n = int(w * h * .0009); yy, xx = rng.integers(0, h // 2, n), rng.integers(0, w, n)
        im[yy, xx] += (rng.random(n) ** 3 * 230)[:, None]
    # clouds lie on a flat layer above, so they get smaller towards the horizon
    q = 1.0 / (d[..., 1].clip(0) + .13)
    def at(ox, oz):
        mx = ((d[..., 0] * q * .105 + ox) % 1 * N).astype(np.float32); my = ((d[..., 2] * q * .105 + oz) % 1 * N).astype(np.float32)
        return cv2.remap(CLOUD, mx, my, cv2.INTER_LINEAR, borderMode=cv2.BORDER_WRAP)
    n0 = at(.3, .6); n1 = at(.3 + s[0] * .012, .6 + s[2] * .012)
    dens = np.clip((n0 - (1 - cover)) / .22, 0, 1) ** .8
    shade = np.clip(.62 + (n0 - n1) * 6 - dens * .25, 0, 1)[..., None]
    fade = np.clip((d[..., 1] - .015) / .10, 0, 1)
    al = (dens * fade * .95)[..., None]
    cl = c(dark) * (1 - shade) + c(lit) * shade + c(sun_col) * .35 * ds ** 8
    im = im * (1 - al) + cl * al
    im = np.where(ds > math.cos(math.radians(.9)), c([255, 255, 255]) * (0 if stars else 1) + c([225, 235, 240]) * (1 if stars else 0), im)
    im[d[..., 1] < 0] = low
    return im[..., ::-1]                                   # RGB -> BGR


# The sun must agree with CampusLook.cs (azimuth from +Z towards +X, height).
save("sky_day.jpg", sky(2048, 1024, (48, 104, 190), (120, 172, 224), (206, 220, 230), 40, 48, (70, 60, 40), .47, (255, 255, 255), (150, 164, 184), .5), 92)
save("sky_sunset.jpg", sky(2048, 1024, (62, 74, 128), (176, 128, 148), (250, 176, 112), 80, 9, (150, 80, 10), .56, (255, 178, 120), (92, 78, 116), .8), 92)
save("sky_night.jpg", sky(2048, 1024, (6, 10, 26), (12, 20, 44), (34, 42, 66), 40, 40, (30, 34, 44), .42, (44, 52, 76), (12, 16, 30), .35, 1), 92)

# ---------------- grass blades with alpha, lamp glow ----------------
S = 512
rgb = np.zeros((S, S, 3), np.float32); rgb[:] = (58, 118, 104); al = np.zeros((S, S), np.uint8)
for i in range(150):
    x0 = S / 2 + rng.normal(0, S * .17); lean = rng.normal(0, S * .16) + (x0 - S / 2) * .5; h = S * rng.uniform(.35, .95)
    wid = rng.uniform(4, 8); t = np.linspace(0, 1, 14)
    cx = x0 + lean * t ** 2; cy = S - h * t; hw = wid * (1 - t) ** .7 + .4
    poly = np.concatenate([np.c_[cx - hw, cy], np.c_[cx + hw, cy][::-1]]).astype(np.int32)
    k = rng.uniform(.7, 1.3); dry = rng.random() < .25
    cv2.fillPoly(rgb, [poly], tuple(float(z) * k for z in ((84, 138, 150) if dry else (46, 100, 88)))); cv2.fillPoly(al, [poly], 255)
rgb *= np.linspace(1.15, .5, S)[:, None, None]
cv2.imwrite(os.path.join(OUT, "grass.png"), np.dstack([np.clip(rgb, 0, 255).astype(np.uint8), al]))
# leaves of one branch end
rgb = np.zeros((S, S, 3), np.float32); rgb[:] = (34, 84, 62); al = np.zeros((S, S), np.uint8)
for i in range(420):
    r, t = S * .43 * math.sqrt(rng.random()), rng.uniform(0, 2 * math.pi); k = rng.uniform(.55, 1.35) * (.75 + .25 * i / 420)
    e = ((int(S / 2 + r * math.cos(t)), int(S / 2 + r * math.sin(t))), (int(rng.uniform(17, 27)), int(rng.uniform(6, 10))), math.degrees(t) + rng.normal(0, 40), 0, 360)
    cv2.ellipse(rgb, *e, tuple(float(z) * k for z in (40, 104, 78)), -1); cv2.ellipse(al, *e, 255, -1)
cv2.imwrite(os.path.join(OUT, "leaves.png"), np.dstack([np.clip(rgb, 0, 255).astype(np.uint8), al]))
yy, xx = np.mgrid[-1:1:128j, -1:1:128j]; g = np.clip(1 - np.hypot(xx, yy), 0, 1) ** 2
cv2.imwrite(os.path.join(OUT, "glow.png"), np.dstack([np.full((128, 128, 3), 255, np.uint8), (g * 255).astype(np.uint8)]))

# ---------------- satellite: far land, trees, grass, lamps ----------------
sat = cv2.imread(os.path.join(ROOT, "CampusTwin", "Assets", "ground_satellite.png")); H = sat.shape[0]; MPP = 600 / H
far = cv2.resize(sat[int(H * .72):, :int(H * .55)], (512, 512)).astype(np.float32); low = cv2.GaussianBlur(far, (0, 0), 60)
far = (far * .5 + low.mean((0, 1)) * .5); far = np.vstack([np.hstack([far, far[:, ::-1]]), np.hstack([far, far[:, ::-1]])[::-1]])
save("land.jpg", far)

nav = json.load(open(os.path.join(sys.argv[1], "campus_routes.json"), encoding="utf-8"))
LAT, LON = 13.126302, 77.809555
mlat, mlon = 110631.0, 111320 * math.cos(math.radians(LAT)) * 1.0017
xy = lambda p: ((p[1] - LON) * mlon, (p[0] - LAT) * mlat)  # metres east / north of the picture centre
nodes = [xy(n) for n in nav["nodes"]]
edges = [(np.array(nodes[a]), np.array(nodes[b])) for a, b in nav["edges"]]
boxes = []
for q in nav["places"]:
    if "box" in q:
        (x1, y1), (x2, y2) = xy(q["box"][:2]), xy(q["box"][2:]); boxes.append((x1, y1, x2, y2))


def road_dist(p):
    best = 1e9
    for a, b in edges:
        d = b - a; t = np.clip(np.dot(p - a, d) / max(np.dot(d, d), 1e-6), 0, 1); best = min(best, np.hypot(*(p - a - t * d)))
    return best


box_dist = lambda p: min(math.hypot(max(x1 - p[0], 0, p[0] - x2), max(y1 - p[1], 0, p[1] - y2)) for x1, y1, x2, y2 in boxes)
hsv = cv2.cvtColor(cv2.GaussianBlur(sat, (0, 0), 3), cv2.COLOR_BGR2HSV).astype(np.float32)
green = ((hsv[..., 0] > 32) & (hsv[..., 0] < 95) & (hsv[..., 1] > 55)).astype(np.float32)
soft = cv2.GaussianBlur(green, (0, 0), 5); value = cv2.GaussianBlur(hsv[..., 2], (0, 0), 4)


def look(img, p):
    c, r = int((p[0] + 300) / MPP), int((300 - p[1]) / MPP)
    return img[r, c] if 0 <= r < H and 0 <= c < H else 0


def scatter(count, tries, gap, ok):
    pts, grid = [], {}
    for _ in range(tries):
        p = rng.uniform(-292, 292, 2); k = (int(p[0] // gap), int(p[1] // gap))
        if any(np.hypot(*(p - o)) < gap for i in (-1, 0, 1) for j in (-1, 0, 1) for o in grid.get((k[0] + i, k[1] + j), [])): continue
        if not ok(p): continue
        pts.append(p); grid.setdefault(k, []).append(p)
        if len(pts) >= count: break
    return pts


trees = scatter(1000, 14000, 6.5, lambda p: look(soft, p) > .62 and look(value, p) < 105 and box_dist(p) > 11 and road_dist(p) > 8)
grass = scatter(5200, 45000, 1.4, lambda p: look(soft, p) > .5 and rng.random() < look(soft, p) and box_dist(p) > 3 and 5 < road_dist(p) < 75)
lamps = []
for a, b in edges:
    d = b - a; L = np.hypot(*d); mid = (a + b) / 2
    if L < 20 or np.hypot(*mid) > 260: continue
    n = np.array([-d[1], d[0]]) / L; k = max(1, round(L / 30))
    for i in range(k):
        p = a + d * (i + .5) / k + n * 5.2
        if box_dist(p) > 3 and all(np.hypot(*(p - np.array(o[:2]))) > 14 for o in lamps): lamps.append((p[0], p[1], math.degrees(math.atan2(-n[0], -n[1]))))
f = lambda v: "%.1f" % v
with open(os.path.join(OUT, "plants.txt"), "w") as fh:
    for t, ps in (("T", trees), ("G", grass), ("L", lamps)):
        fh.write("\n".join(t + " " + " ".join(f(v) for v in p) for p in ps) + "\n")
print("trees", len(trees), "grass", len(grass), "lamps", len(lamps), "boxes", [[round(v) for v in b] for b in boxes][:1])
S0 = sys.argv[2] if len(sys.argv) > 2 else None
if S0:
    v = sat.copy()
    for ps, c, r in ((grass, (0, 255, 255), 1), (trees, (0, 0, 255), 5), (lamps, (255, 0, 255), 5)):
        for p in ps: cv2.circle(v, (int((p[0] + 300) / MPP), int((300 - p[1]) / MPP)), r, c, -1)
    rs = lambda n, w, h: cv2.resize(cv2.imread(os.path.join(OUT, n)), (w, h))
    cv2.imwrite(S0 + "/assets.jpg", np.hstack([cv2.resize(v, (1000, 1000)), np.vstack([rs("sky_day.jpg", 800, 300), rs("sky_sunset.jpg", 800, 300), np.hstack([rs("stone.jpg", 400, 400), rs("brick.jpg", 400, 400)])])]))
