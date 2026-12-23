from flask import Flask, request, jsonify, send_from_directory, session, redirect
from flask.sessions import SecureCookieSessionInterface
from functools import wraps
from urllib.parse import urlsplit
import hashlib
import hmac
import re
import secrets
import os
import time
import math
import json
import uuid
import io
import base64
from datetime import datetime, timedelta, timezone
from threading import Thread, Lock
from werkzeug.utils import secure_filename

from ultralytics import YOLO
import campus_assistant
import visitor_pass
from PIL import Image, UnidentifiedImageError

BASE_DIR = os.path.dirname(os.path.abspath(__file__))
YOLO_MODEL_PATH = os.environ.get("YOLO_MODEL", os.path.join(BASE_DIR, "yolo11n.pt"))
GEMINI_MODEL = os.environ.get("GEMINI_MODEL", "gemini-3.8-flash")
# Tried in order when the main model is busy, too slow or over its quota.
GEMINI_BACKUP_MODELS = ("gemini-3.5-flash", "gemini-3.5-flash-lite")
GEMINI_TIMEOUT_MS = 25000


# Lazy-load Depth Anything V2 Small for relative depth estimates.
# These are relative scores, NOT calibrated metres.
depth_pipeline = None
depth_load_lock = Lock()


def load_depth_pipeline():
    global depth_pipeline
    if depth_pipeline is not None:
        return depth_pipeline
    with depth_load_lock:
        if depth_pipeline is None:
            print("Loading Depth Anything V2 Small on CPU (first use may take a little while)...")
            from transformers import pipeline
            depth_pipeline = pipeline(
                "depth-estimation",
                model="depth-anything/Depth-Anything-V2-Small-hf",
                device=-1
            )
            print("Depth model loaded.")
    return depth_pipeline


def estimate_relative_depth(frame, detections):
    """Attach a relative grayscale depth score (0-100) to each detection."""
    depth_fn = load_depth_pipeline()
    # Run model on a reduced copy to keep CPU/RAM use more manageable.
    preview = frame.copy()
    preview.thumbnail((384, 384))
    result = depth_fn(preview)
    depth_image = result.get("depth")
    if depth_image is None:
        raise RuntimeError("Depth model did not return a depth image")
    import numpy as np
    depth_map = np.asarray(depth_image.convert("L"), dtype=np.float32)
    fw, fh = frame.size
    dh, dw = depth_map.shape[:2]
    for detection in detections:
        x1, y1, x2, y2 = detection["box"]
        # Map original image coordinates into depth-map coordinates.
        xa = max(0, min(dw - 1, int(x1 * dw / fw)))
        xb = max(xa + 1, min(dw, int(x2 * dw / fw)))
        ya = max(0, min(dh - 1, int(y1 * dh / fh)))
        yb = max(ya + 1, min(dh, int(y2 * dh / fh)))
        crop = depth_map[ya:yb, xa:xb]
        if crop.size:
            detection["relative_depth_score"] = round(float(crop.mean() / 255.0 * 100.0), 1)
    return detections


# Lazy-load YOLO only when the first photo arrives to reduce idle memory use.
yolo_model = None
yolo_load_lock = Lock()


def load_yolo_model():
    global yolo_model
    if yolo_model is not None:
        return yolo_model
    with yolo_load_lock:
        if yolo_model is None:
            if not os.path.isfile(YOLO_MODEL_PATH):
                raise FileNotFoundError(
                    f"YOLO weights not found at {YOLO_MODEL_PATH}. Keep yolo11n.pt beside app.py."
                )
            print("Loading YOLO11n on CPU...")
            yolo_model = YOLO(YOLO_MODEL_PATH)
            print("YOLO model loaded.")
    return yolo_model


def detect_objects(image_path):
    model = load_yolo_model()
    # A lightweight image size keeps CPU/RAM use reasonable on an 8 GB laptop.
    results = model.predict(source=image_path, conf=0.25, imgsz=640, device="cpu", verbose=False)
    detections = []
    for result in results:
        for box in result.boxes:
            coords = [int(round(v)) for v in box.xyxy[0].cpu().tolist()]
            class_id = int(box.cls[0].item())
            label = str(result.names[class_id])
            detections.append({
                "name": label,
                "label": label,
                "confidence": round(float(box.conf[0].item()), 4),
                "box": coords,
            })
    return detections


def identify_with_gemini(image_path, detections):
    """Return an evidence-based image briefing; failures never cancel YOLO results."""
    api_key = os.environ.get("GEMINI_API_KEY")
    if not api_key:
        return "Gemini briefing is not configured on this laptop. YOLO detection still works. Set GEMINI_API_KEY in the local environment to enable it.", False

    try:
        from google import genai
        from google.genai import errors, types
        with Image.open(image_path) as opened:
            image = opened.convert("RGB")
            image.thumbnail((1600, 1600))
            client = genai.Client(api_key=api_key, http_options=types.HttpOptions(
                timeout=GEMINI_TIMEOUT_MS, retry_options=types.HttpRetryOptions(attempts=1)))
            labels = ", ".join(d["label"] for d in detections[:25]) or "No objects confidently detected by YOLO"
            prompt = (
                "You are writing a concise visual object briefing for a campus tracking demo. "
                "Describe only what is visible. For each prominent object, provide: likely identity; "
                "visible colour and features; useful basic facts. For vehicles, suggest a make/model only "
                "if visual evidence is strong, otherwise say the exact model cannot be confirmed. For plants, "
                "suggest a species only as a possibility when evidence supports it. Never invent location, "
                "exact model/species, hidden properties, or certainty. State uncertainty clearly. "
                "Use short bullet points and plain language. YOLO labels detected in the image: " + labels
            )
            models = list(dict.fromkeys((GEMINI_MODEL, *GEMINI_BACKUP_MODELS)))
            for model in models:
                try:
                    response = client.models.generate_content(model=model, contents=[prompt, image])
                    break
                except Exception as exc:
                    # A wrong key or a bad request fails on every model, so stop at once.
                    if model == models[-1] or (isinstance(exc, errors.ClientError)
                                               and exc.code not in (404, 408, 429)):
                        raise
                    print(f"Gemini {model} unavailable ({type(exc).__name__}), trying the next model")
            text = (response.text or "").strip()
            if not text:
                return "Gemini returned an empty briefing. YOLO detections are available below.", False
            return text, True
    except Exception as exc:
        print("Gemini briefing unavailable:", repr(exc))
        return f"Gemini briefing unavailable ({type(exc).__name__}). YOLO detections are still available.", False


app = Flask(__name__)
app.config["MAX_CONTENT_LENGTH"] = 12 * 1024 * 1024  # 12 MB per upload

# =====================================================================
# SECURITY
#   admin  = the map page, photos, GPS and visitor data. Either opened on this laptop
#            (http://127.0.0.1:10000) or logged in with the admin password at /login.
#   guard  = only the gate screen /gate (visitor passes). Own password at /login.
#   token  = the phone app. Sent as the X-Detection-Token header (Server button -> Token).
#   public = only what the web game needs: /detections-feed (trimmed), /tour-position,
#            /visitor-location, /visitor-leave, /health. Also /go (navigation) and /pass (gate form).
# Password and token are created on the first start and kept OUTSIDE the project folder
# (so OneDrive / GitHub never see them). Delete the file to get new ones.
# =====================================================================
DATA_DIR = os.environ.get("CAMPUS_DATA_DIR") or os.path.join(
    os.environ.get("LOCALAPPDATA") or os.path.expanduser("~"), "CampusTracker")
os.makedirs(DATA_DIR, exist_ok=True)
SECRETS_FILE = os.path.join(DATA_DIR, "secrets.json")


def _easy_code(n):
    # No 0/o, 1/l/i: easy to type on a phone.
    return "".join(secrets.choice("abcdefghjkmnpqrstuvwxyz23456789") for _ in range(n))


def _load_secrets():
    data = {}
    if os.path.isfile(SECRETS_FILE):
        # A damaged file must stop the server, not silently change the passwords.
        with open(SECRETS_FILE, "r", encoding="utf-8") as f:
            data = json.load(f)
    before = dict(data)
    data.setdefault("admin_password", _easy_code(12))
    data.setdefault("guard_password", _easy_code(10))
    data.setdefault("detection_token", _easy_code(14))
    data.setdefault("cookie_key", secrets.token_hex(32))
    if data != before:
        with open(SECRETS_FILE, "w", encoding="utf-8") as f:
            json.dump(data, f, indent=2)
    return data


_secrets = _load_secrets()
ADMIN_PASSWORD = os.environ.get("ADMIN_PASSWORD") or _secrets["admin_password"]
GUARD_PASSWORD = os.environ.get("GUARD_PASSWORD") or _secrets["guard_password"]
DETECTION_TOKEN = os.environ.get("DETECTION_TOKEN") or _secrets["detection_token"]
app.secret_key = _secrets["cookie_key"]
app.config.update(SESSION_COOKIE_NAME="campus_admin", SESSION_COOKIE_HTTPONLY=True,
                  SESSION_COOKIE_SAMESITE="Lax", PERMANENT_SESSION_LIFETIME=timedelta(days=7))


class _Sessions(SecureCookieSessionInterface):
    def get_cookie_secure(self, app):
        # https through ngrok -> Secure cookie; plain http on the laptop / Wi-Fi -> normal cookie.
        return request.headers.get("X-Forwarded-Proto", "") == "https"


app.session_interface = _Sessions()


def _same(a, b):
    return hmac.compare_digest(str(a or "").encode("utf-8"), str(b).encode("utf-8"))


def _is_local_request():
    # ngrok forwards to 127.0.0.1 too, but always adds X-Forwarded-For. The Host check stops
    # other web sites from reaching this server under their own name (DNS rebinding).
    host = urlsplit("//" + (request.host or "")).hostname
    return (request.remote_addr in ("127.0.0.1", "::1")
            and host in ("127.0.0.1", "localhost", "::1")
            and not request.headers.get("X-Forwarded-For")
            and not request.headers.get("Ngrok-Trace-Id"))


def _client_ip():
    # ngrok appends the real address last.
    fwd = request.headers.get("X-Forwarded-For", "")
    return (fwd.split(",")[-1].strip() if fwd else request.remote_addr) or "?"


def _is_admin():
    if not (_is_local_request() or _same(session.get("admin"), _admin_mark())):
        return False
    return _own_page()


def _is_guard():
    """Gate screen: the guard (own password) or the admin."""
    return _is_admin() or (_same(session.get("guard"), _guard_mark()) and _own_page())


def _own_page():
    # Changing requests must come from our own page, not from a form on another site.
    origin = request.headers.get("Origin")
    if request.method not in ("GET", "HEAD", "OPTIONS") and origin:
        return urlsplit(origin).netloc == request.host
    return True


def _admin_mark():
    # Changing the password logs everyone out.
    return hashlib.sha256((app.secret_key + ADMIN_PASSWORD).encode("utf-8")).hexdigest()


def _guard_mark():
    return hashlib.sha256((app.secret_key + "guard" + GUARD_PASSWORD).encode("utf-8")).hexdigest()


def _token_ok():
    """Phone app (token) or admin."""
    return _same(request.headers.get("X-Detection-Token"), DETECTION_TOKEN) or _is_admin()


def admin_only(fn):
    @wraps(fn)
    def inner(*a, **k):
        if not _is_admin():
            return jsonify({"error": "admin login needed", "login": "/login"}), 401
        return fn(*a, **k)
    return inner


class RateLimit:
    """At most `limit` hits per `per_s` seconds for each key."""

    def __init__(self, limit, per_s):
        self.limit, self.per_s, self.hits, self.lock = limit, per_s, {}, Lock()

    def ok(self, key):
        now = time.time()
        with self.lock:
            if len(self.hits) > 5000:
                self.hits = {k: v for k, v in self.hits.items() if v and now - v[-1] < self.per_s}
            q = [t for t in self.hits.get(key, []) if now - t < self.per_s]
            allowed = len(q) < self.limit
            if allowed:
                q.append(now)
            self.hits[key] = q
            return allowed


login_limit = RateLimit(8, 300)          # password tries per address
login_limit_all = RateLimit(60, 300)     # ... and in total
new_visitor_limit = RateLimit(80, 600)   # new visitors per address (a whole campus can share one)
MAX_VISITORS = 300

LOGIN_PAGE = """<!DOCTYPE html><html lang="en"><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1"><title>Campus admin login</title>
<style>body{margin:0;min-height:100vh;display:grid;place-items:center;background:#111827;color:#fff;font-family:Arial,sans-serif}
form{background:#1e293b;padding:28px;border-radius:12px;width:min(320px,86vw)}h1{font-size:20px;margin:0 0 16px}
label{font-size:14px}input,button{width:100%;box-sizing:border-box;font-size:17px;padding:11px;border-radius:7px;border:0;margin-top:8px}
button{background:#009fe3;color:#fff;font-weight:bold;margin-top:14px}p{color:#fca5a5;font-size:14px}</style></head>
<body><form method="post" action="/login"><h1>Campus admin login</h1><!--MSG-->
<label for="p">Admin or guard password</label><input id="p" name="password" type="password" autocomplete="current-password" autofocus required>
<button>Login</button></form></body></html>"""


@app.route("/login", methods=["GET", "POST"])
def login():
    if request.method == "GET":
        return redirect("/") if _is_admin() else redirect("/gate") if _is_guard() else LOGIN_PAGE
    if not login_limit.ok(_client_ip()) or not login_limit_all.ok("all"):
        return LOGIN_PAGE.replace("<!--MSG-->", "<p>Too many tries. Wait 5 minutes.</p>"), 429
    given = request.form.get("password", "").strip()
    if _same(given, GUARD_PASSWORD) and not _same(given, ADMIN_PASSWORD):
        session.clear()
        session["guard"] = _guard_mark()
        session.permanent = True
        return redirect("/gate")
    if not _same(given, ADMIN_PASSWORD):
        return LOGIN_PAGE.replace("<!--MSG-->", "<p>Wrong password.</p>"), 401
    session.clear()
    session["admin"] = _admin_mark()
    session.permanent = True
    return redirect("/")


@app.route("/logout", methods=["POST"])
def logout():
    session.clear()
    return redirect("/login")


@app.after_request
def _security_headers(resp):
    resp.headers.setdefault("X-Content-Type-Options", "nosniff")
    resp.headers.setdefault("X-Frame-Options", "DENY")
    resp.headers.setdefault("Referrer-Policy", "same-origin")
    return resp


def _write_json(path, data, **kw):
    """Write safely: temp file first, then swap. OneDrive can lock a file for a moment, so retry."""
    temp_path = path + ".tmp"
    with open(temp_path, "w", encoding="utf-8") as f:
        json.dump(data, f, ensure_ascii=False, **kw)
    for attempt in range(6):
        try:
            os.replace(temp_path, path)
            return
        except PermissionError:
            if attempt == 5:
                raise
            time.sleep(0.15)


def _clean_name(value, default="Visitor", limit=32):
    text = "".join(c for c in str(value or "") if c.isprintable() and c not in "<>")
    return text.strip()[:limit] or default


# The web (WebGL) campus tour runs on another site (play.unity.com) and reads the object feed
# from here, so the browser needs CORS headers. Only the read-only feeds are opened up.
CORS_PATHS = ("/detections-feed", "/health", "/visitor-location", "/visitor-leave", "/tour-position")


@app.after_request
def _cors(resp):
    if request.path in CORS_PATHS:
        resp.headers["Access-Control-Allow-Origin"] = "*"
        resp.headers["Access-Control-Allow-Methods"] = "GET, POST, OPTIONS"
        resp.headers["Access-Control-Allow-Headers"] = "ngrok-skip-browser-warning, X-Detection-Token, Content-Type"
    return resp


# ---------------------------------------------------------------------------
# Live GPS of web-tour visitors (only those who allowed location in their browser).
# Kept in memory only (never written to disk), dropped 2 minutes after the last update
# or when the visitor closes the tour. Readable ONLY by the admin (this laptop, or after login).
# ---------------------------------------------------------------------------
visitors = {}
visitors_lock = Lock()
VISITOR_TTL_S = 120


def _valid_id(value):
    vid = str(value or "")
    return vid if re.fullmatch(r"[A-Za-z0-9_-]{8,64}", vid) else None


def _room_for(store, vid, prefix):
    """Stops one person from filling the admin map with thousands of fake visitors."""
    return vid in store or (len(store) < MAX_VISITORS and new_visitor_limit.ok(prefix + _client_ip()))


def _visitor_body():
    # The tour sends text/plain (no CORS preflight) or uses sendBeacon: parse JSON regardless.
    data = request.get_json(force=True, silent=True)
    return data if isinstance(data, dict) else {}


def _drop_old_visitors(now):
    for k in [k for k, v in visitors.items() if now - v["timestamp"] > VISITOR_TTL_S]:
        del visitors[k]


@app.route("/visitor-location", methods=["POST", "OPTIONS"])
def visitor_location():
    if request.method == "OPTIONS":
        return "", 204
    d = _visitor_body()
    vid = _valid_id(d.get("id"))
    name = _clean_name(d.get("name"))
    try:
        lat, lon = float(d["latitude"]), float(d["longitude"])
        acc = float(d.get("accuracy") or 0)
        if not math.isfinite(acc) or acc < 0:
            acc = 0.0
    except (KeyError, TypeError, ValueError):
        return jsonify({"error": "latitude/longitude missing"}), 400
    if not vid or not (-90 <= lat <= 90 and -180 <= lon <= 180):
        return jsonify({"error": "bad data"}), 400
    with visitors_lock:
        _drop_old_visitors(time.time())
        if not _room_for(visitors, vid, "gps:"):
            return jsonify({"error": "too many visitors"}), 429
        visitors[vid] = {"id": vid, "name": name, "latitude": lat, "longitude": lon,
                         "accuracy": acc, "timestamp": time.time()}
    return jsonify({"status": "ok"})


@app.route("/visitor-leave", methods=["POST", "OPTIONS"])
def visitor_leave():
    if request.method == "OPTIONS":
        return "", 204
    vid = str(_visitor_body().get("id", ""))[:64]
    with visitors_lock:
        visitors.pop(vid, None)
    return jsonify({"status": "ok"})


@app.route("/visitors")
@admin_only
def visitors_feed():
    now = time.time()
    with visitors_lock:
        _drop_old_visitors(now)
        out = [dict(v, age_s=round(now - v["timestamp"], 1)) for v in visitors.values()]
    return jsonify(out)


# ---------------------------------------------------------------------------
# Where each visitor's CHARACTER is inside the 3D tour (not their real GPS).
# The game sends UTM (zone 43N) metres; we convert to lat/lon and keep a trail.
# A visitor leaves the live map 10 minutes after their last update. The walked path (name,
# time, path inside the game - never real GPS) is kept for 30 days in visitor_history.json
# in DATA_DIR, outside OneDrive. The login screen of the game tells visitors this.
# ---------------------------------------------------------------------------
tour_players = {}
tour_lock = Lock()
TOUR_TTL_S = 600
TOUR_ONLINE_S = 15
TOUR_TRAIL_MAX = 400
HISTORY_FILE = os.path.join(DATA_DIR, "visitor_history.json")
HISTORY_KEEP_S = 30 * 24 * 3600
HISTORY_MAX = 1000
UTM_ZONE = 43


def utm_to_latlon(e, n, zone=UTM_ZONE):
    """Inverse transverse Mercator (WGS84, northern hemisphere)."""
    a, f, k0 = 6378137.0, 1 / 298.257223563, 0.9996
    e2 = f * (2 - f); ep2 = e2 / (1 - e2)
    x = e - 500000.0
    mu = (n / k0) / (a * (1 - e2 / 4 - 3 * e2 ** 2 / 64 - 5 * e2 ** 3 / 256))
    e1 = (1 - math.sqrt(1 - e2)) / (1 + math.sqrt(1 - e2))
    phi1 = (mu + (3 * e1 / 2 - 27 * e1 ** 3 / 32) * math.sin(2 * mu)
            + (21 * e1 ** 2 / 16 - 55 * e1 ** 4 / 32) * math.sin(4 * mu)
            + (151 * e1 ** 3 / 96) * math.sin(6 * mu)
            + (1097 * e1 ** 4 / 512) * math.sin(8 * mu))
    s, c, t = math.sin(phi1), math.cos(phi1), math.tan(phi1)
    n1 = a / math.sqrt(1 - e2 * s * s)
    r1 = a * (1 - e2) / (1 - e2 * s * s) ** 1.5
    t1, c1 = t * t, ep2 * c * c
    d = x / (n1 * k0)
    lat = phi1 - (n1 * t / r1) * (d * d / 2 - (5 + 3 * t1 + 10 * c1 - 4 * c1 * c1 - 9 * ep2) * d ** 4 / 24
                                  + (61 + 90 * t1 + 298 * c1 + 45 * t1 * t1 - 252 * ep2 - 3 * c1 * c1) * d ** 6 / 720)
    lon0 = math.radians((zone - 1) * 6 - 180 + 3)
    lon = lon0 + (d - (1 + 2 * t1 + c1) * d ** 3 / 6
                  + (5 - 2 * c1 + 28 * t1 - 3 * c1 * c1 + 8 * ep2 + 24 * t1 * t1) * d ** 5 / 120) / c
    return math.degrees(lat), math.degrees(lon)


def _load_history():
    try:
        with open(HISTORY_FILE, "r", encoding="utf-8") as f:
            data = json.load(f)
            return data if isinstance(data, dict) else {}
    except (FileNotFoundError, json.JSONDecodeError, OSError):
        return {}


tour_history = _load_history()
history_dirty = False


def _drop_old_players(now):
    for k in [k for k, v in tour_players.items() if now - v["timestamp"] > TOUR_TTL_S]:
        del tour_players[k]


def save_history():
    """Forget old visits and write the file if something changed."""
    global history_dirty
    now = time.time()
    with tour_lock:
        old = [k for k, v in tour_history.items() if now - v["last_seen"] > HISTORY_KEEP_S]
        newest = sorted(tour_history, key=lambda k: tour_history[k]["last_seen"], reverse=True)
        for k in set(old) | set(newest[HISTORY_MAX:]):
            del tour_history[k]
            history_dirty = True
        if not history_dirty:
            return
        history_dirty = False
        snapshot = dict(tour_history)
    _write_json(HISTORY_FILE, snapshot)


def _history_loop():
    while True:
        time.sleep(20)
        try:
            save_history()
        except Exception as exc:
            print("Visitor history not saved:", repr(exc))


@app.route("/visitor-history")
@admin_only
def visitor_history():
    with tour_lock:
        items = sorted(tour_history.values(), key=lambda v: v["last_seen"], reverse=True)[:200]
        return jsonify(items)


@app.route("/visitor-history", methods=["DELETE"])
@admin_only
def clear_visitor_history():
    global history_dirty
    with tour_lock:
        tour_history.clear()
        history_dirty = True
    save_history()
    return jsonify({"status": "cleared"})


@app.route("/tour-position", methods=["POST", "OPTIONS"])
def tour_position():
    if request.method == "OPTIONS":
        return "", 204
    d = _visitor_body()
    vid = _valid_id(d.get("id"))
    name = _clean_name(d.get("name"))
    try:
        e, n = float(d["e"]), float(d["n"])
    except (KeyError, TypeError, ValueError):
        return jsonify({"error": "e/n missing"}), 400
    if not vid or not (100000 < e < 900000 and 0 < n < 9400000):
        return jsonify({"error": "bad data"}), 400
    lat, lon = utm_to_latlon(e, n)
    now = time.time()
    with tour_lock:
        _drop_old_players(now)
        if not _room_for(tour_players, vid, "tour:"):
            return jsonify({"error": "too many visitors"}), 429
        p = tour_players.get(vid)
        if p is None:
            p = tour_players[vid] = {"id": vid, "name": name, "first_seen": now, "trail": []}
        p.update(name=name, latitude=lat, longitude=lon, timestamp=now)
        trail = p["trail"]
        if not trail or abs(trail[-1][0] - lat) + abs(trail[-1][1] - lon) > 1e-5:   # ~1 m
            trail.append([round(lat, 7), round(lon, 7)])
            del trail[:-TOUR_TRAIL_MAX]
        global history_dirty
        tour_history[vid] = {"id": vid, "name": name, "first_seen": p["first_seen"], "last_seen": now,
                             "trail": list(trail)}
        history_dirty = True
    return jsonify({"status": "ok"})


@app.route("/tour-players")
@admin_only
def tour_players_feed():
    now = time.time()
    with tour_lock:
        _drop_old_players(now)
        out = [dict(v, age_s=round(now - v["timestamp"], 1),
                    online=(now - v["timestamp"]) < TOUR_ONLINE_S,
                    minutes=round((now - v["first_seen"]) / 60, 1))
               for v in tour_players.values()]
    return jsonify(out)

# Campus Assistant on /go: see campus_assistant.py
campus_assistant.register(app, BASE_DIR, client_ip=_client_ip, RateLimit=RateLimit)

# Campus growth from old satellite pictures (public, no personal data)
@app.route("/timeline")
def timeline_page():
    return send_from_directory(BASE_DIR, "timeline.html")


@app.route("/campus-timeline.json")
def timeline_data():
    return send_from_directory(BASE_DIR, "campus_timeline.json")


# Gate visitor pass (/pass, /gate) and navigation link (/go): see visitor_pass.py
start_visitor_pass = visitor_pass.register(
    app, BASE_DIR, DATA_DIR, is_guard=_is_guard, admin_only=admin_only, client_ip=_client_ip,
    clean_name=_clean_name, write_json=_write_json, RateLimit=RateLimit)

objects = {}
UPLOAD_FOLDER = os.path.join(BASE_DIR, "uploads")
PHOTO_INDEX = os.path.join(BASE_DIR, "uploaded_photos.json")
os.makedirs(UPLOAD_FOLDER, exist_ok=True)
ALLOWED_EXTENSIONS = {"jpg", "jpeg", "png", "webp", "gif", "heic"}

def load_photos():
    try:
        with open(PHOTO_INDEX, "r", encoding="utf-8") as f:
            data = json.load(f)
            return data if isinstance(data, list) else []
    except (FileNotFoundError, json.JSONDecodeError, OSError):
        return []

def save_photos(items):
    _write_json(PHOTO_INDEX, items, indent=2)


# Two uploads at once used to overwrite each other's entry in uploaded_photos.json.
photos_lock = Lock()


def update_photo(photo_id, change):
    with photos_lock:
        items = load_photos()
        for item in items:
            if item.get("id") == photo_id:
                change(item)
                break
        save_photos(items)


@app.route("/")
def home():
    if not _is_admin():
        return redirect("/login")
    return send_from_directory(BASE_DIR, "index.html")

@app.route("/photos/<path:filename>")
@admin_only
def photos(filename):
    return send_from_directory(os.path.join(BASE_DIR, "photos"), filename)

@app.route("/uploads/<path:filename>")
@admin_only
def uploaded_photo(filename):
    return send_from_directory(UPLOAD_FOLDER, filename)

def analyze_photo_background(photo_id, save_path):
    """Run local YOLO, then optional Gemini briefing; save partial results safely."""
    detections = []
    yolo_error = None
    try:
        print("YOLO analysis started:", photo_id)
        detections = detect_objects(save_path)
        print("YOLO detections:", len(detections))
    except Exception as exc:
        yolo_error = f"YOLO detection failed ({type(exc).__name__}). Check the terminal for details."
        print("YOLO ANALYSIS ERROR:", repr(exc))

    yolo_summary = ("YOLO detected " + str(len(detections)) + " object(s): "
                    + (", ".join(d["label"] for d in detections) if detections else "none"))

    # Save YOLO results first so they remain available even if Gemini takes time/fails.
    def after_yolo(item):
        item["detections"] = detections
        item["ai_status"] = "gemini_processing" if not yolo_error else "partial"
        item["ai_result"] = yolo_summary
        if yolo_error:
            item["ai_error"] = yolo_error
    update_photo(photo_id, after_yolo)

    gemini_text, gemini_ok = identify_with_gemini(save_path, detections)

    def after_gemini(item):
        item["gemini_result"] = gemini_text
        item["gemini_available"] = gemini_ok
        item["ai_result"] = yolo_summary + "\n\nGemini briefing:\n" + gemini_text
        item["ai_status"] = "completed" if not yolo_error else "partial"
        if not yolo_error:
            item.pop("ai_error", None)
    update_photo(photo_id, after_gemini)


@app.route("/upload-photo", methods=["POST"])
@admin_only
def upload_photo():
    photo = request.files.get("photo")

    if photo is None or not photo.filename:
        return jsonify({"error": "Please select a photo."}), 400

    original_name = secure_filename(photo.filename)
    ext = original_name.rsplit(".", 1)[-1].lower() if "." in original_name else ""

    if ext not in ALLOWED_EXTENSIONS:
        return jsonify({
            "error": "Unsupported image type. Use JPG, PNG, WEBP, GIF, or HEIC."
        }), 400

    filename = f"{uuid.uuid4().hex}.{ext}"
    save_path = os.path.join(UPLOAD_FOLDER, filename)
    photo.save(save_path)

    item = {
        "id": uuid.uuid4().hex,
        "filename": filename,
        "original_name": original_name,
        "url": f"/uploads/{filename}",
        "object_id": (request.form.get("object_id") or "unknown")[:40],
        "latitude": request.form.get("latitude") or None,
        "longitude": request.form.get("longitude") or None,
        "accuracy": request.form.get("accuracy") or None,
        "uploaded_at": datetime.now(timezone.utc).isoformat(),
        "ai_status": "processing"
    }

    if item["latitude"] is not None:
        try:
            item["latitude"] = float(item["latitude"])
            item["longitude"] = float(item["longitude"])
            if item["accuracy"] is not None:
                item["accuracy"] = float(item["accuracy"])
        except (TypeError, ValueError):
            item["latitude"] = item["longitude"] = item["accuracy"] = None

    with photos_lock:
        items = load_photos()
        items.insert(0, item)
        save_photos(items)

    thread = Thread(
        target=analyze_photo_background,
        kwargs={
            "photo_id": item["id"],
            "save_path": save_path
        },
        daemon=True
    )
    thread.start()

    print("PHOTO UPLOADED:", item["object_id"], item["url"])
    return jsonify({"status": "ok", "photo": item}), 201
     
@app.route("/photos-feed")
@admin_only
def photos_feed():
    return jsonify(load_photos())

@app.route("/update-location", methods=["POST"])
@admin_only
def update_location():
    data = request.get_json(silent=True) or {}
    object_id = str(data.get("object_id", "A17"))
    if not re.fullmatch(r"[A-Za-z0-9_-]{1,20}", object_id):
        return jsonify({"error": "bad object_id"}), 400
    latitude, longitude, accuracy = (_num(data.get(k)) for k in ("latitude", "longitude", "accuracy"))
    if latitude is None or longitude is None or not (-90 <= latitude <= 90 and -180 <= longitude <= 180):
        return jsonify({"error": "bad position"}), 400
    if object_id not in objects and len(objects) >= 200:
        objects.pop(min(objects, key=lambda k: objects[k]["timestamp"]))
    objects[object_id] = {"object_id": object_id, "latitude": latitude, "longitude": longitude, "accuracy": accuracy, "timestamp": time.time()}
    print("GPS RECEIVED:", object_id, latitude, longitude, accuracy)
    return jsonify({"status": "ok", "object_id": object_id})

@app.route("/locations")
@admin_only
def locations():
    return jsonify(objects)

@app.route("/location")
@admin_only
def location():
    if "A17" in objects:
        return jsonify(objects["A17"])
    return jsonify({"object_id": "A17", "latitude": None, "longitude": None, "accuracy": None, "timestamp": None})

@app.errorhandler(413)
def too_large(_error):
    return jsonify({"error": "Photo is too large. Maximum size is 12 MB."}), 413

def analyze_photo(image_path):
    """Compatibility helper returning YOLO detections only."""
    detections = detect_objects(image_path)
    return {
        "detections": detections,
        "summary": "YOLO detected " + str(len(detections)) + " object(s).",
        "note": "YOLO detects general object classes; Gemini may provide cautious visual context."
    }




@app.route("/live-detect", methods=["POST"])
@admin_only
def live_detect():
    """Run local YOLO and relative depth estimation on one browser camera frame."""
    try:
        payload = request.get_json(silent=True) or {}
        image_data = payload.get("image", "")
        if not isinstance(image_data, str) or "," not in image_data:
            return jsonify({"error": "Missing camera frame data"}), 400
        header, encoded = image_data.split(",", 1)
        if not header.startswith("data:image/"):
            return jsonify({"error": "Expected an image data URL"}), 400
        raw = base64.b64decode(encoded, validate=True)
        if len(raw) > 3 * 1024 * 1024:
            return jsonify({"error": "Frame too large; reduce camera resolution"}), 413

        with Image.open(io.BytesIO(raw)) as im:
            frame = im.convert("RGB")
            width, height = frame.size
            model = load_yolo_model()
            results = model.predict(source=frame, conf=0.25, imgsz=640, device="cpu", verbose=False)
            detections = []
            for result in results:
                for box in result.boxes:
                    coords = [int(round(v)) for v in box.xyxy[0].cpu().tolist()]
                    class_id = int(box.cls[0].item())
                    label = str(result.names[class_id])
                    x1, y1, x2, y2 = coords
                    detections.append({
                        "name": label,
                        "label": label,
                        "confidence": round(float(box.conf[0].item()), 4),
                        "box": coords,
                        "center": [round((x1 + x2) / 2, 1), round((y1 + y2) / 2, 1)]
                    })

            depth_status = "relative depth unavailable"
            if detections:
                try:
                    estimate_relative_depth(frame, detections)
                    depth_status = "relative depth estimated; not metres"
                except Exception as depth_exc:
                    # Depth failure must never prevent the YOLO detections from being returned.
                    print("Depth estimation failed; YOLO continues:", repr(depth_exc))
                    depth_status = "depth unavailable (YOLO still working)"

        return jsonify({
            "ok": True, "width": width, "height": height,
            "detections": detections,
            "depth_status": depth_status,
            "note": "Relative depth score is model-derived and is NOT a distance in metres. Calibration/metric depth is still required."
        })
    except Exception as exc:
        print("Live YOLO detection failed:", repr(exc))
        return jsonify({"error": f"Live detection failed ({type(exc).__name__}). Check the server terminal."}), 500


# =====================================================================
# ARCore detections from the Android app (YOLO + ARCore Depth + Geospatial)
#
# Problem seen in the 24 Oct CSV: one bottle produced 9 different track IDs in
# 2 minutes (the tracker loses an object and gives it a new ID, and every app
# restart starts IDs again). So the server MERGES detections: a new track with
# the same label within a few metres of an existing object is treated as the
# same object.
#   - static things (bottle, chair, bench...): positions are averaged, weighted by
#     1/uncertainty^2, so precise fixes count more than sloppy ones
#   - things that move (person, vehicles, animals): the newest position wins
# =====================================================================
DETECTIONS_FILE = os.path.join(BASE_DIR, "detections.json")
DETECTION_MAX_KEEP_S = 24 * 3600
MERGE_WINDOW_S = 10 * 60          # only merge with objects seen in the last 10 min
MERGE_MIN_RADIUS_M = 3.0
MERGE_MAX_RADIUS_M = 8.0
MOBILE_LABELS = {"person", "bicycle", "car", "motorcycle", "bus", "truck",
                 "dog", "cat", "bird", "horse", "cow"}
detections_lock = Lock()


def _load_detections():
    try:
        with open(DETECTIONS_FILE, "r", encoding="utf-8") as f:
            data = json.load(f)
            return data if isinstance(data, dict) else {}
    except (FileNotFoundError, json.JSONDecodeError, OSError):
        return {}


def _is_measure_alias(alias):
    """Measure-mode saves use track ids "M1", "M2"... -> alias "session:M1"."""
    return str(alias).split(":")[-1].startswith("M")


detections_store = _load_detections()
# Things measured by hand (Measure mode: trees, poles...) are PERMANENT: never pruned after
# 24 h and always in the feed. Older records get the flag from their aliases.
for _v in detections_store.values():
    if any(_is_measure_alias(a) for a in _v.get("aliases", [])):
        _v["permanent"] = True
# "session:track" -> key of the merged object it belongs to
track_alias = {a: k for k, v in detections_store.items() for a in v.get("aliases", [k])}


def _save_detections():
    _write_json(DETECTIONS_FILE, detections_store)


def _num(value):
    try:
        v = float(value)
        return v if math.isfinite(v) else None  # drop NaN / infinity
    except (TypeError, ValueError, OverflowError):
        return None


def _size(value):
    """Height / width in metres; nonsense values become "unknown"."""
    v = _num(value)
    return v if v is not None and 0.02 <= v <= 60 else None


def _dist_m(lat1, lon1, lat2, lon2):
    """Flat-earth distance in metres; accurate to cm over a campus."""
    dy = (lat2 - lat1) * 111_320.0
    dx = (lon2 - lon1) * 111_320.0 * math.cos(math.radians((lat1 + lat2) / 2))
    return math.hypot(dx, dy)


def _find_merge_target(label, lat, lon, sigma, now):
    """Nearest recent object with the same label that is close enough to be the same thing."""
    best_key, best_d = None, None
    for k, v in detections_store.items():
        if v.get("label") != label or now - v.get("last_seen", 0) > MERGE_WINDOW_S:
            continue
        # Merge radius grows with how uncertain both fixes are, within [3, 8] m.
        old_sigma = v.get("uncertainty_m") or sigma
        radius = min(MERGE_MAX_RADIUS_M, max(MERGE_MIN_RADIUS_M, 0.5 * (sigma + old_sigma)))
        d = _dist_m(lat, lon, v["latitude"], v["longitude"])
        if d <= radius and (best_d is None or d < best_d):
            best_key, best_d = k, d
    return best_key


def _ingest(session, camera, d, now, source="live"):
    """Add one detection to the store, merging it with an existing object if it is the same thing.
    Caller must hold detections_lock. Returns True if accepted."""
    if not isinstance(d, dict):
        return False
    lat, lon = _num(d.get("lat")), _num(d.get("lon"))
    if lat is None or lon is None or not (-90 <= lat <= 90 and -180 <= lon <= 180):
        return False
    h_acc = _num(camera.get("h_acc"))
    label = _clean_name(d.get("label"), "object", 40)
    sigma = _num(d.get("uncertainty_m")) or max(h_acc or 5.0, 1.0)
    sigma = max(sigma, 0.5)
    alias = f"{session}:{d.get('track_id', 'x')}"

    measured = _is_measure_alias(alias)
    key = track_alias.get(alias)
    if key not in detections_store:
        # Every hand measurement is its own object: two trees 2.5 m apart must stay two trees.
        # (Measured the same tree twice? Delete one in the map popup.)
        key = alias if measured else (_find_merge_target(label, lat, lon, sigma, now) or alias)
        track_alias[alias] = key
    rec = detections_store.get(key)

    if rec is not None and rec.get("permanent") and not measured:
        # The live camera saw something we already measured by hand: keep the careful measurement.
        if alias not in rec.setdefault("aliases", []):
            rec["aliases"] = (rec["aliases"] + [alias])[-50:]
        rec["last_seen"] = now
        rec["sightings"] = rec.get("sightings", 0) + 1
        return True

    if rec is None:
        rec = {"key": key, "label": label, "first_seen": now, "sightings": 0,
               "aliases": [], "weight": 0.0, "latitude": lat, "longitude": lon,
               "uncertainty_m": sigma, "source": source}
        detections_store[key] = rec
    elif label in MOBILE_LABELS:
        rec["latitude"], rec["longitude"], rec["uncertainty_m"] = lat, lon, sigma
    else:
        w_new = 1.0 / (sigma * sigma)
        # Cap old weight so a long-lived object can still move a little.
        w_old = min(rec.get("weight", w_new), 20 * w_new)
        tot = w_old + w_new
        rec["latitude"] = (w_old * rec["latitude"] + w_new * lat) / tot
        rec["longitude"] = (w_old * rec["longitude"] + w_new * lon) / tot
        rec["weight"] = tot
        # Report the best single-fix uncertainty, not 1/sqrt(total weight):
        # consecutive uploads of one track are not independent measurements.
        rec["uncertainty_m"] = min(rec.get("uncertainty_m") or sigma, sigma)
    if rec.get("weight", 0) == 0:
        rec["weight"] = 1.0 / (sigma * sigma)
    if measured:
        rec["permanent"] = True
    aliases = rec.setdefault("aliases", [])  # older records have no alias list
    if alias not in aliases:
        aliases.append(alias)
    rec.update({
        "confidence": _num(d.get("score")),
        "distance_m": _num(d.get("distance_m")),
        "depth_source": d.get("depth_source") if d.get("depth_source") in ("size", "manual", "ground") else "depth",
        "height_m": _size(d.get("height_m")),
        "width_m": _size(d.get("width_m")),
        "height_sigma_m": _num(d.get("height_sigma_m")),
        "height_method": d.get("height_method") if d.get("height_method") in ("floor", "box") else None,
        "camera_latitude": _num(camera.get("lat")),
        "camera_longitude": _num(camera.get("lon")),
        "horizontal_accuracy_m": h_acc,
        "yaw_accuracy_deg": _num(camera.get("yaw_acc")),
        "last_seen": now,
        "sightings": rec.get("sightings", 0) + 1,
    })
    return True


def _prune_and_save(now, changed):
    # Drop very old records so the file does not grow forever.
    # Permanent (hand-measured) objects are kept for good.
    for k in [k for k, v in detections_store.items()
              if not v.get("permanent") and now - v.get("last_seen", 0) > DETECTION_MAX_KEEP_S]:
        for a in detections_store[k].get("aliases", []):
            track_alias.pop(a, None)
        del detections_store[k]
    if changed:
        _save_detections()


@app.route("/detections", methods=["POST"])
def post_detections():
    if not _token_ok():
        return jsonify({"error": "bad token"}), 401
    payload = request.get_json(silent=True)
    payload = payload if isinstance(payload, dict) else {}
    session_id = _clean_name(payload.get("session"), "unknown", 40)
    camera = payload.get("camera")
    camera = camera if isinstance(camera, dict) else {}
    items = payload.get("detections") or []
    if not isinstance(items, list):
        return jsonify({"error": "detections must be a list"}), 400
    now = time.time()
    with detections_lock:
        accepted = sum(1 for d in items[:50] if _ingest(session_id, camera, d, now))
        _prune_and_save(now, accepted > 0)
    return jsonify({"status": "ok", "accepted": accepted})


# ---------------------------------------------------------------------
# CSV import: put detections recorded on the phone (detections.csv or
# detections_v2.csv) on the map later, e.g. when the phone could not reach
# this laptop during a field test. The same quality gates as the app are
# applied, so old CSVs recorded before those gates existed are cleaned too.
# ---------------------------------------------------------------------
IMPORT_WARMUP_S = 5.0     # ignore the first seconds of every session (garbage depth)
IMPORT_MAX_HACC_M = 10.0  # ignore fixes worse than this


def _uncertainty(h_acc, yaw_deg, dist_m):
    h = h_acc or 5.0
    if dist_m is None:
        return h
    yaw = math.radians(min(yaw_deg if yaw_deg is not None else 30.0, 90.0))
    return math.sqrt(h * h + (dist_m * math.sin(yaw)) ** 2 + (0.1 * dist_m) ** 2)


def _already_measured(d):
    """The phone already uploaded this very measurement (same name, same spot to within 30 cm)."""
    lat, lon, label = _num(d.get("lat")), _num(d.get("lon")), _clean_name(d.get("label"), "object", 40)
    return lat is not None and lon is not None and any(
        v.get("permanent") and v.get("label") == label
        and _dist_m(lat, lon, v["latitude"], v["longitude"]) < 0.3 for v in detections_store.values())


@app.route("/import-csv", methods=["POST"])
def import_csv():
    import csv
    if not _token_ok():
        return jsonify({"error": "bad token"}), 401
    f = request.files.get("file")
    if f is None:
        return jsonify({"error": "Attach a CSV file as 'file'."}), 400
    try:
        raw_csv = f.read()
        text = raw_csv.decode("utf-8-sig", errors="replace")
        rows = list(csv.DictReader(io.StringIO(text)))
    except Exception as exc:
        return jsonify({"error": f"Could not read CSV ({type(exc).__name__})"}), 400
    # measurements.csv (measure mode): "name" instead of label/track_id, one row per measurement.
    is_measure = bool(rows) and "name" in rows[0] and "label" not in rows[0]
    if is_measure:
        for i, r in enumerate(rows):
            r["label"] = r.get("name") or "object"
            r["track_id"] = f"M{int(_num(r.get('time_ms')) or i)}"   # stays the same on re-import
            r["depth_source"] = "ground" if r.get("dist_source") == "ground" else "manual"
    needed = {"time_ms", "track_id", "label", "obj_lat", "obj_lon"}
    if not rows or not needed.issubset(rows[0].keys()):
        return jsonify({"error": "Not a detections CSV (missing columns: " +
                        ", ".join(sorted(needed - set(rows[0].keys() if rows else []))) + ")"}), 400

    rows.sort(key=lambda r: _num(r.get("time_ms")) or 0)
    has_session = "session" in rows[0]
    # Same file (or same phone session) imported again -> same ids -> no duplicate objects.
    tag = "csv" if has_session else "csv-" + hashlib.sha1(raw_csv).hexdigest()[:8]
    stats = {"skipped_duplicate": 0, "rows": len(rows), "accepted": 0, "skipped_warmup": 0, "skipped_accuracy": 0, "skipped_bad": 0}
    session_start, prev_t, gap_session = {}, None, 0
    now = time.time()
    with detections_lock:
        for r in rows:
            t = _num(r.get("time_ms"))
            if t is None:
                stats["skipped_bad"] += 1
                continue
            if has_session:
                s = r.get("session") or "x"
            else:  # old CSV: a gap of more than a minute starts a new session
                if prev_t is None or t - prev_t > 60_000:
                    gap_session += 1
                s = str(gap_session)
            prev_t = t
            row_session = f"{tag}-{s}"
            if not is_measure and t - session_start.setdefault(row_session, t) < IMPORT_WARMUP_S * 1000:
                stats["skipped_warmup"] += 1
                continue
            h_acc = _num(r.get("cam_h_acc_m"))
            if h_acc is None or h_acc > IMPORT_MAX_HACC_M:
                stats["skipped_accuracy"] += 1
                continue
            yaw = _num(r.get("cam_yaw_acc_deg"))
            dist = _num(r.get("distance_m"))
            unc = _num(r.get("uncertainty_m"))
            if not unc or unc <= 0:
                unc = _uncertainty(h_acc, yaw, dist)
            d = {"track_id": r.get("track_id"), "label": r.get("label"), "score": r.get("score"),
                 "depth_source": r.get("dist_source") or r.get("depth_source") or "depth",
                 "height_m": r.get("height_m"), "width_m": r.get("width_m"),
                 "height_sigma_m": r.get("height_sigma_m"), "height_method": r.get("height_method"),
                 "distance_m": dist, "lat": r.get("obj_lat"), "lon": r.get("obj_lon"), "uncertainty_m": unc}
            camera = {"lat": r.get("cam_lat"), "lon": r.get("cam_lon"), "h_acc": h_acc, "yaw_acc": yaw}
            if is_measure and _already_measured(d):
                stats["skipped_duplicate"] += 1
                continue
            if _ingest(row_session, camera, d, now, source="csv"):
                stats["accepted"] += 1
            else:
                stats["skipped_bad"] += 1
        _prune_and_save(now, stats["accepted"] > 0)
        stats["objects_on_map"] = len(detections_store)
    return jsonify({"status": "ok", **stats})


PUBLIC_FIELDS = ("key", "label", "latitude", "longitude", "uncertainty_m", "height_m", "width_m", "depth_source")


@app.route("/detections-feed")
def detections_feed():
    max_age = _num(request.args.get("max_age")) or 1800  # seconds
    now = time.time()
    admin = _is_admin()
    with detections_lock:
        items = []
        for v in detections_store.values():
            if not v.get("permanent") and now - v["last_seen"] > max_age:
                continue
            item = {k: val for k, val in v.items() if k not in ("aliases", "weight")}
            if not admin:
                # Public (web game): no phone position, no people.
                if v.get("label") == "person":
                    continue
                item = {k: item.get(k) for k in PUBLIC_FIELDS}
            item["age_s"] = round(now - v["last_seen"], 1)
            item["merged_tracks"] = len(v.get("aliases", [])) or 1
            items.append(item)
    items.sort(key=lambda v: v["age_s"])
    return jsonify(items)


@app.route("/detections", methods=["DELETE"])
def clear_detections():
    if not _token_ok():
        return jsonify({"error": "bad token"}), 401
    # Default: clear live detections but KEEP permanent (measured) objects like trees.
    # DELETE /detections?all=1 wipes everything.
    wipe_all = request.args.get("all") == "1"
    with detections_lock:
        gone = [k for k, v in detections_store.items() if wipe_all or not v.get("permanent")]
        for k in gone:
            for a in detections_store[k].get("aliases", []):
                track_alias.pop(a, None)
            del detections_store[k]
        _save_detections()
    return jsonify({"status": "cleared", "removed": len(gone), "kept": len(detections_store)})


@app.route("/detections/<path:key>", methods=["DELETE"])
def delete_detection(key):
    """Remove ONE object (e.g. a wrongly measured tree): DELETE /detections/<key>.
    The key is shown in Unity as the part in [brackets], e.g. 8cba031d:M2."""
    if not _token_ok():
        return jsonify({"error": "bad token"}), 401
    with detections_lock:
        rec = detections_store.pop(key, None)
        if rec is None:
            return jsonify({"error": "no such object", "key": key}), 404
        for a in rec.get("aliases", []):
            track_alias.pop(a, None)
        _save_detections()
    return jsonify({"status": "deleted", "key": key, "label": rec.get("label")})


# =====================================================================
# Tap-to-segment (measure mode): MobileSAM via Ultralytics.
# The phone sends one camera frame (JPEG) and the tapped point(s); SAM returns
# up to 3 candidate outlines (part / larger part / whole object), best first.
# The image embedding is cached, so another tap on the same frame is fast.
# First use downloads mobile_sam.pt (~40 MB) once.
# =====================================================================
SAM_MODEL_PATH = os.environ.get("SAM_MODEL", "mobile_sam.pt")
sam_predictor = None
sam_lock = Lock()
sam_last_key = None


def load_sam():
    global sam_predictor
    if sam_predictor is None:
        from ultralytics.models.sam import Predictor as SAMPredictor
        print("Loading MobileSAM (first use may download ~40 MB)...")
        sam_predictor = SAMPredictor(overrides=dict(model=SAM_MODEL_PATH, conf=0.0, save=False, verbose=False))
    return sam_predictor


def _mask_candidate(mask, score):
    import numpy as np
    import cv2
    h, w = mask.shape
    area = float(mask.mean())
    ys, xs = np.nonzero(mask)
    if len(xs) < 20:
        return None
    contours, _ = cv2.findContours(mask.astype(np.uint8), cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_SIMPLE)
    poly = []
    if contours:
        c = max(contours, key=cv2.contourArea)
        c = cv2.approxPolyDP(c, 0.004 * cv2.arcLength(c, True), True)
        step = max(1, len(c) // 120)
        poly = [[round(float(p[0][0]) / w, 4), round(float(p[0][1]) / h, 4)] for p in c[::step]]
    sw, sh = max(1, w // 4), max(1, h // 4)
    small = cv2.resize(mask.astype(np.uint8), (sw, sh), interpolation=cv2.INTER_NEAREST)
    return {
        "score": round(float(score), 4),
        "area": round(area, 5),
        "bbox": [round(xs.min() / w, 4), round(ys.min() / h, 4), round((xs.max() + 1) / w, 4), round((ys.max() + 1) / h, 4)],
        "polygon": poly,
        "mask": {"w": sw, "h": sh, "data": base64.b64encode(small.tobytes()).decode("ascii")},
    }


@app.route("/segment", methods=["POST"])
def segment():
    global sam_last_key
    if not _token_ok():
        return jsonify({"error": "bad token"}), 401
    import numpy as np
    import cv2
    payload = request.get_json(silent=True)
    payload = payload if isinstance(payload, dict) else {}
    data = payload.get("image") or ""
    if "," in data and data.startswith("data:"):
        data = data.split(",", 1)[1]
    try:
        raw = base64.b64decode(data, validate=True)
    except Exception:
        return jsonify({"error": "image must be base64 JPEG"}), 400
    if not raw or len(raw) > 4 * 1024 * 1024:
        return jsonify({"error": "missing or too large image"}), 400
    img = cv2.imdecode(np.frombuffer(raw, np.uint8), cv2.IMREAD_COLOR)
    if img is None:
        return jsonify({"error": "could not decode image"}), 400
    H, W = img.shape[:2]
    pts = payload.get("points") or []
    pts = [p for p in pts if isinstance(p, (list, tuple)) and len(p) == 2][:8]
    if not pts:
        return jsonify({"error": "points: [[x, y], ...] normalized 0..1"}), 400
    labels = payload.get("labels") or [1] * len(pts)
    t0 = time.time()
    try:
        with sam_lock:
            p = load_sam()
            key = hashlib.sha1(raw).hexdigest()
            if key != sam_last_key:
                p.set_image(img)
                sam_last_key = key
            r = p(points=[[float(x) * W, float(y) * H] for x, y in pts], labels=[int(l) for l in labels[:len(pts)]],
                  multimask_output=True)[0]
    except Exception as exc:
        print("SAM failed:", repr(exc))
        return jsonify({"error": f"segmentation failed ({type(exc).__name__})"}), 500
    if r.masks is None:
        return jsonify({"ok": True, "candidates": [], "ms": round((time.time() - t0) * 1000)})
    masks = r.masks.data.cpu().numpy() > 0.5
    scores = r.boxes.conf.cpu().numpy() if r.boxes is not None else [1.0] * len(masks)
    cands = []
    for m, sc in zip(masks, scores):
        if m.mean() > 0.6:          # "everything" masks (sky, floor) are not objects
            continue
        c = _mask_candidate(m, sc)
        if c:
            cands.append(c)
    cands.sort(key=lambda c: -c["score"])
    return jsonify({"ok": True, "image_w": W, "image_h": H, "candidates": cands,
                    "ms": round((time.time() - t0) * 1000)})


# Model files for the app (e.g. yolov8n-seg.tflite exported on this laptop).
@app.route("/models/<path:filename>")
def model_file(filename):
    if not _token_ok():
        return jsonify({"error": "bad token"}), 401
    if not filename.endswith(".tflite") or "/" in filename or ".." in filename:
        return jsonify({"error": "not found"}), 404
    if not os.path.isfile(os.path.join(BASE_DIR, filename)):
        return jsonify({"error": "model file not found next to app.py"}), 404
    return send_from_directory(BASE_DIR, filename)


@app.route("/health")
def health():
    if not _is_admin():
        return jsonify({"status": "ok"})
    return jsonify({
        "status": "ok",
        "yolo_weights_found": os.path.isfile(YOLO_MODEL_PATH),
        "gemini_configured": bool(os.environ.get("GEMINI_API_KEY")),
        "gemini_model": GEMINI_MODEL
    })


if __name__ == "__main__":
    port = int(os.environ.get("PORT", 10000))
    Thread(target=_history_loop, daemon=True).start()
    start_visitor_pass()
    print("=" * 64)
    print("  Admin map on this laptop :  http://127.0.0.1:%d   (no password)" % port)
    print("  Admin map from the phone :  <public link>/login")
    print("  ADMIN PASSWORD           : ", ADMIN_PASSWORD)
    print("  GUARD PASSWORD (/gate)   : ", GUARD_PASSWORD)
    print("  PHONE APP TOKEN          : ", DETECTION_TOKEN, "  (app: Server -> Token)")
    print("  Do not share a screenshot of this window.")
    print("=" * 64)
    # HOST=0.0.0.0 lets the phone reach this laptop over the same Wi-Fi.
    host = os.environ.get("HOST", "127.0.0.1")
    app.run(host=host, port=port, debug=False, threaded=True)
