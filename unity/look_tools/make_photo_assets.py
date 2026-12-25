"""Pictures for CampusPhotos.cs, cut from Manas' own campus photos (25 December 2026).
Run: College_Tracking_Project\\cv_env\\Scripts\\python.exe make_photo_assets.py <building_photos folder>
Only wall, road, paving and soil pieces are used: no people, faces or number plates.
"""
import math, os, sys
import cv2
import numpy as np
from PIL import Image, ImageDraw, ImageFont

SRC = sys.argv[1]
OUT = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "CampusTwin", "Assets", "Resources", "Look")
rng = np.random.default_rng(3)


def load(name):                                          # 1500 px on the long side, like the corners below
    im = cv2.imdecode(np.fromfile(os.path.join(SRC, name), np.uint8), cv2.IMREAD_COLOR)
    return im, max(im.shape[:2]) / 1500


def cut(name, corners, w, h):                            # corners: top left, top right, bottom right, bottom left
    im, k = load(name)
    m = cv2.getPerspectiveTransform(np.float32(corners) * k, np.float32([(0, 0), (w, 0), (w, h), (0, h)]))
    return cv2.warpPerspective(im, m, (w, h), flags=cv2.INTER_AREA)


def tile(name, im, mean, size=(512, 512), soft=5, contrast=1.0):
    im = im.astype(np.float32)
    im = im / (cv2.GaussianBlur(im, (0, 0), im.shape[1] / soft) + 1)           # even light
    im = (1 + (im - 1) * contrast) * np.array(mean[::-1], np.float32)
    im = np.hstack([im, im[:, ::-1]]); im = np.vstack([im, im[::-1]])          # mirrored: repeats without a seam
    cv2.imwrite(os.path.join(OUT, name), np.clip(cv2.resize(im, size, interpolation=cv2.INTER_AREA), 0, 255).astype(np.uint8), [cv2.IMWRITE_JPEG_QUALITY, 88])


tile("sandstone.jpg", cut("WINDOWS_SAMPLE_DESIGN_ACADEMIC_BLOCK.jpg", [(268, 352), (455, 405), (447, 880), (268, 890)], 380, 900), (216, 184, 134), (1024, 1024))
tile("ledger.jpg", cut("Mess_Side_View_Ground_Floor_Only.jpg", [(516, 385), (616, 380), (608, 545), (508, 545)], 400, 640), (186, 152, 98))
tile("paver.jpg", cut("Boys_Hostel_B_Block_Front_View_5_Floors_INCLUDING_GroundFloor.jpg", [(610, 850), (890, 850), (1010, 1100), (470, 1100)], 512, 512), (190, 116, 102))
soil = cut("BESIDE_SPORTS_AREA_AND_BEHIND_BLOCK_A_BOYSHOSTEL_EMPTY_GROUND.jpg", [(120, 740), (400, 740), (400, 1000), (120, 1000)], 512, 512).astype(np.float32)
soil = 1 + (soil / (cv2.GaussianBlur(soil, (0, 0), 60) + 1) - 1) * .45                                     # fine grain only
soil = np.hstack([soil, soil[:, ::-1]]); soil = np.vstack([soil, soil[::-1]])
patch = lambda n: cv2.resize(rng.random((n, n)).astype(np.float32), (1024, 1024), interpolation=cv2.INTER_CUBIC)
cloud = patch(6) * .5 + patch(14) * .3 + patch(40) * .2
soil = soil * np.array((108, 142, 186), np.float32) * (.88 + .24 * cloud)[..., None]
yy, xx = np.mgrid[0:1024, 0:1024] / 1023.0; edge = np.minimum(np.minimum(xx, 1 - xx), np.minimum(yy, 1 - yy))
al = np.clip((edge - .015 - cloud * .07) / .05, 0, 1) * 255                                                  # soft, uneven edge
cv2.imwrite(os.path.join(OUT, "soilpatch.png"), np.clip(np.dstack([soil, al]), 0, 255).astype(np.uint8))
tile("road.jpg", cut("ROAD_IN_FRONT_OF_ACADEMIC_BLOCK.jpg", [(330, 900), (800, 900), (980, 1250), (150, 1250)], 512, 512), (194, 160, 134), soft=6, contrast=.9)

# corrugated sheet: 5 ribs in one picture
x = np.arange(320) / 64 * 2 * math.pi
v = 226 + 20 * np.clip(np.sin(x) * 2, -1, 1) - 46 * (np.sin(x + .55) > .965)
cv2.imwrite(os.path.join(OUT, "sheet.jpg"), np.clip(np.dstack([np.tile(v, (64, 1))] * 3), 0, 255).astype(np.uint8))

# one coconut leaf, stem at the left
S = (512, 192); im = Image.new("RGBA", S, (70, 92, 40, 0)); d = ImageDraw.Draw(im)
for i in range(150):
    t = i / 150; x0 = 8 + t * 485; side = -1 if i % 2 else 1; ln = 88 * math.sin(math.pi * min(1, t * .85 + .16)) ** .7
    k = rng.uniform(.75, 1.25); c = tuple(int(q * k) for q in (92, 116, 48)) + (255,)
    d.polygon([(x0 - 4, 96), (x0 + 4, 96), (x0 + 24 + rng.uniform(-4, 4), 96 + side * ln)], fill=c)
d.line([(0, 96), (500, 96)], fill=(142, 140, 74, 255), width=5); im.save(os.path.join(OUT, "palm.png"))

# signs: 8 rows, every row 8 times as wide as high
A = Image.new("RGB", (1024, 1024), (64, 38, 28)); d = ImageDraw.Draw(A)
for y in range(0, 1024, 16): d.line([(0, y), (1024, y)], fill=(56, 33, 24), width=2)
F = lambda s: ImageFont.truetype("C:/Windows/Fonts/arialbd.ttf", s)


def row(i, lines, col=(226, 214, 172)):
    for text, y, s in lines:
        while F(s).getlength(text) > 980: s -= 1
        d.text((514, i * 128 + y + 2), text, font=F(s), fill=(20, 12, 8), anchor="mm"); d.text((512, i * 128 + y), text, font=F(s), fill=col, anchor="mm")


row(0, [("RGIPT  BENGALURU  CAMPUS", 40, 66), ("(A CENTRE OF RGIPT), MoPNG, GOVT. OF INDIA", 96, 40)])
row(1, [("RGIPT BENGALURU CAMPUS  (A CENTRE OF RGIPT)", 38, 40), ("AN INSTITUTION OF NATIONAL IMPORTANCE, MoPNG, GOVT. OF INDIA", 92, 40)])
row(2, [("ACADEMIC BLOCK", 64, 104)], (206, 176, 96))
row(3, [("BOYS' HOSTEL  BLOCK-A", 64, 84)]); row(4, [("GIRLS' HOSTEL", 64, 100)]); row(5, [("DINING HALL", 64, 104)], (206, 176, 96))
# row 6: the round emblem (left square), row 7: parking board (left square)
im, k = load("MAIN_GATE_FRONT_VIEW_2.jpg"); c = [int(q * k) for q in (1343, 565, 38)]
e = Image.fromarray(cv2.cvtColor(im[c[1] - c[2]:c[1] + c[2], c[0] - c[2]:c[0] + c[2]], cv2.COLOR_BGR2RGB)).resize((124, 124), Image.LANCZOS)
m = Image.new("L", (124, 124), 0); ImageDraw.Draw(m).ellipse((3, 3, 121, 121), fill=255); A.paste(e, (2, 770), m)
d.rectangle((0, 896, 127, 1023), fill=(28, 40, 96)); d.rectangle((6, 966, 121, 992), fill=(200, 232, 232))
for t, y, s, q in (("P", 936, 56, (240, 245, 250)), ("RGIPT", 979, 24, (20, 30, 60)), ("PARKING", 906, 17, (240, 245, 250))): d.text((64, y), t, font=F(s), fill=q, anchor="mm")
A.save(os.path.join(OUT, "signs.jpg"), quality=92)
if len(sys.argv) > 2:
    fs = ("sandstone.jpg", "ledger.jpg", "paver.jpg", "soilpatch.png", "road.jpg", "signs.jpg")
    t = [cv2.resize(cv2.imread(os.path.join(OUT, f)), (480, 480)) for f in fs]; cv2.imwrite(sys.argv[2], np.vstack([np.hstack(t[:3]), np.hstack(t[3:])]))

# red cut hill: 16 x 16 m, repeats without a seam. Made here (the photos show it only from far away): rain gullies, soil layers, small stones
fx, fy = np.meshgrid(np.fft.fftfreq(1024) * 1024, np.fft.fftfreq(1024) * 1024)


def smooth(sx, sy):                                      # noise that repeats; sx, sy = how many waves in the picture
    f = np.fft.ifft2(np.fft.fft2(rng.standard_normal((1024, 1024))) * np.exp(-(fx / sx) ** 2 - (fy / sy) ** 2)).real
    return (f / f.std()).astype(np.float32)


v = 1 + .06 * smooth(4, 4) + .05 * smooth(60, 5) + .06 * smooth(120, 22) + .05 * smooth(4, 34) + .08 * smooth(260, 260) - .12 * (smooth(90, 90) > 2.4)
warm = .05 * smooth(8, 12)
im = np.dstack([56 * v * (1 - warm), 72 * v, 118 * v * (1 + warm)])
cv2.imwrite(os.path.join(OUT, "cliff.jpg"), np.clip(im, 0, 255).astype(np.uint8), [cv2.IMWRITE_JPEG_QUALITY, 86])
