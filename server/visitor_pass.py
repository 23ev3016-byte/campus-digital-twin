"""Gate visitor pass + navigation link.

  /go    (public)  campus map with walking route. A shared location stays in the part of the link after
                   "#", which browsers never send to the server.
  /pass  (public)  the visitor scans the gate QR, fills the form, waits for the guard, then shares GPS.
  /gate  (guard or admin)  allow / refuse / exit, live position, trail and alerts.

Trail and position are stored only AFTER the guard allowed entry, and stop at exit.
Everything is in visitor_passes.json in DATA_DIR (outside OneDrive / Git) and is deleted
automatically after PASS_KEEP_DAYS days (default 7).
"""
import hashlib
import hmac
import io
import json
import math
import os
import re
import secrets
import time
from functools import wraps
from threading import Lock, Thread

from flask import Response, jsonify, redirect, request, send_from_directory

KEEP_DAYS = max(1, int(os.environ.get("PASS_KEEP_DAYS") or 7))
WAITING_S = 30 * 60          # a form nobody answered at the gate
GPS_LOST_S = 90
MAX_WAITING = 60
MAX_PASSES = 5000
TRAIL_MAX = 3000
GOOD_ACC_M = 50              # worse fixes are not added to the trail
ZONE_ACC_M = 30              # ... and only good ones may raise an area alert
PURPOSES = {"delivery": ("Delivery", 30), "guest": ("Guest / parent", 240),
            "work": ("Repair / work", 480), "other": ("Other", 120)}      # name, allowed minutes
ACTIVE = ("waiting", "inside", "leaving")


def _dist_m(a, b):
    dy = (b[0] - a[0]) * 111_320.0
    dx = (b[1] - a[1]) * 111_320.0 * math.cos(math.radians((a[0] + b[0]) / 2))
    return math.hypot(dx, dy)


def register(app, base_dir, data_dir, is_guard, admin_only, client_ip, clean_name, write_json, RateLimit):
    path = os.path.join(data_dir, "visitor_passes.json")
    with open(os.path.join(base_dir, "campus_routes.json"), encoding="utf-8") as f:
        campus = json.load(f)
    places = {p["id"]: p for p in campus["places"]}
    lock = Lock()
    state = {"dirty": False}
    new_limit = RateLimit(20, 600)           # forms per address (gate visitors may share one Wi-Fi)
    ping_limit = RateLimit(40, 60)           # per pass

    passes = {}
    if os.path.isfile(path):
        # A damaged file must stop the server, not silently erase the visitor record.
        with open(path, encoding="utf-8") as f:
            passes = json.load(f)

    def guard_only(fn):
        @wraps(fn)
        def inner(*a, **k):
            if not is_guard():
                return jsonify({"error": "guard login needed", "login": "/login"}), 401
            return fn(*a, **k)
        return inner

    def event(p, text, now):
        p["events"] = (p["events"] + [{"t": round(now), "text": text}])[-100:]

    def clean(now):
        for k in [k for k, p in passes.items() if now - p["created"] > KEEP_DAYS * 86400]:
            del passes[k]
            state["dirty"] = True
        for p in passes.values():
            if p["status"] == "waiting" and now - p["created"] > WAITING_S:
                p["status"] = "expired"
                state["dirty"] = True

    save_lock = Lock()                       # snapshot + write together, so an older one never wins

    def save(force=False):
        with save_lock:
            with lock:
                clean(time.time())
                if not (state["dirty"] or force):
                    return
                state["dirty"] = False
                snapshot = json.loads(json.dumps(passes))
            try:
                write_json(path, snapshot)
            except Exception:
                state["dirty"] = True
                raise

    def save_loop():
        while True:
            time.sleep(10)
            try:
                save()
            except Exception as exc:
                print("Visitor passes not saved:", repr(exc))

    def area_of(p, pos):
        """Name of the problem area the visitor is in, or None."""
        if _dist_m(pos, campus["centre"]) > campus["radius_m"]:
            return "Outside the campus without exit"
        for z in campus["places"]:
            if not z.get("restricted") or z["id"] == p["place"]:
                continue
            la1, lo1, la2, lo2 = z["box"]
            near = (min(max(pos[0], min(la1, la2)), max(la1, la2)), min(max(pos[1], min(lo1, lo2)), max(lo1, lo2)))
            if _dist_m(pos, near) <= 10:
                return "At " + z["name"] + " (not the destination)"
        return None

    def alerts(p, now):
        out = []
        if p["status"] == "leaving":
            out.append("Says they left: check at the gate")
        if p["status"] != "inside":
            return out
        if p["gps"] == "denied":
            out.append("GPS refused")
        elif now - (p["last"]["t"] if p.get("last") else p["allowed"]) > GPS_LOST_S:
            out.append("No GPS signal")
        if p.get("area"):
            out.append(p["area"])
        if now - p["allowed"] > PURPOSES[p["purpose"]][1] * 60:
            out.append("Longer than %d min" % PURPOSES[p["purpose"]][1])
        return out

    def view(p, now, trail=False):
        keys = ("id", "code", "name", "phone", "meet", "vehicle", "status", "gps", "created", "allowed", "closed", "last")
        d = {k: p.get(k) for k in keys}
        d.update(purpose=PURPOSES[p["purpose"]][0], place=places[p["place"]]["name"], alerts=alerts(p, now))
        if trail:
            d.update(trail=p["trail"], events=p["events"])
        return d

    def body():
        d = request.get_json(silent=True)
        return d if isinstance(d, dict) else {}

    def token_hash(t):
        return hashlib.sha256(str(t or "").encode("utf-8")).hexdigest()

    def own_pass(d):
        """The visitor's own pass (caller holds the lock), or None."""
        p = passes.get(str(d.get("id") or ""))
        return p if p and hmac.compare_digest(p["token"], token_hash(d.get("token"))) else None

    # ------------------------------ public pages ------------------------------
    @app.route("/go")
    def go_page():
        return send_from_directory(base_dir, "navigate.html")

    @app.route("/campus_nav.js")
    def nav_js():
        return send_from_directory(base_dir, "campus_nav.js")

    @app.route("/campus-routes.json")
    def nav_data():
        return jsonify(campus)

    @app.route("/pass")
    def pass_page():
        with open(os.path.join(base_dir, "pass.html"), encoding="utf-8") as f:
            return f.read().replace("{{DAYS}}", str(KEEP_DAYS))

    @app.route("/pass/new", methods=["POST"])
    def pass_new():
        d = body()
        name, meet = clean_name(d.get("name"), "", 40), clean_name(d.get("meet"), "", 60)
        phone = re.sub(r"[\s()-]", "", str(d.get("phone") or ""))
        if len(name) < 2 or len(meet) < 2:
            return jsonify({"error": "Write your name and whom you want to meet."}), 400
        if not re.fullmatch(r"\+?[0-9]{10,13}", phone):
            return jsonify({"error": "Write a correct phone number."}), 400
        if d.get("purpose") not in PURPOSES or d.get("place") not in places:
            return jsonify({"error": "Choose the purpose and the place."}), 400
        if d.get("consent") is not True:
            return jsonify({"error": "Please tick the box, or talk to the guard."}), 400
        if not new_limit.ok(client_ip()):
            return jsonify({"error": "Too many forms. Talk to the guard."}), 429
        now, token = time.time(), secrets.token_urlsafe(24)
        with lock:
            clean(now)
            if sum(p["status"] == "waiting" for p in passes.values()) >= MAX_WAITING or len(passes) >= MAX_PASSES:
                return jsonify({"error": "Too many visitors waiting. Talk to the guard."}), 429
            used = {p["code"] for p in passes.values() if p["status"] in ACTIVE}
            code = next(c for c in iter(lambda: "%04d" % secrets.randbelow(10000), None) if c not in used)
            pid = secrets.token_hex(8)
            passes[pid] = p = {
                "id": pid, "token": token_hash(token), "code": code, "name": name, "phone": phone, "meet": meet,
                "vehicle": clean_name(d.get("vehicle"), "", 20), "purpose": d["purpose"], "place": d["place"],
                "status": "waiting", "gps": "unknown", "created": now, "allowed": None, "closed": None,
                "last": None, "area": None, "area_hits": 0, "trail": [], "events": []}
            event(p, "Form filled, consent given", now)
        save(True)
        return jsonify({"id": pid, "token": token, "code": code, "status": "waiting"}), 201

    @app.route("/pass/ping", methods=["POST"])
    def pass_ping():
        d = body()
        now = time.time()
        with lock:
            clean(now)
            p = own_pass(d)
            if p is None:
                return jsonify({"error": "no such pass"}), 404
            if not ping_limit.ok(p["id"]):
                return jsonify({"error": "too fast"}), 429
            gps = d.get("gps")
            if p["status"] in ("waiting", "inside") and gps in ("ok", "denied", "error") and gps != p["gps"]:
                if p["status"] == "inside" and "denied" in (gps, p["gps"]):
                    event(p, "GPS refused" if gps == "denied" else "GPS on again", now)
                p["gps"] = gps
                state["dirty"] = True
            if p["status"] == "inside":
                take_position(p, d, now)
            return jsonify({"status": p["status"], "code": p["code"], "place": p["place"], "name": p["name"]})

    def take_position(p, d, now):
        try:
            lat, lon, acc = float(d["lat"]), float(d["lon"]), float(d["acc"])
        except (KeyError, TypeError, ValueError):
            return
        if not (-90 <= lat <= 90 and -180 <= lon <= 180 and 0 <= acc < 1e6):      # also drops NaN
            return
        last = p.get("last")
        if last and now - last["t"] > GPS_LOST_S:
            event(p, "No GPS for %d min" % max(1, round((now - last["t"]) / 60)), now)
        pos = [round(lat, 6), round(lon, 6)]
        p["last"] = {"lat": pos[0], "lon": pos[1], "acc": round(acc), "t": now}
        state["dirty"] = True
        if acc <= GOOD_ACC_M:
            t = p["trail"]
            if not t or _dist_m(t[-1], pos) > max(4, acc / 3) or now - t[-1][2] > 60:
                t.append(pos + [round(now)])
                del t[:-TRAIL_MAX]
        if acc <= ZONE_ACC_M:
            area = area_of(p, pos)
            if area == p["area"]:
                p["area_hits"] = 0
            else:
                p["area_hits"] += 1              # two fixes in a row: one GPS jump is not an alert
                if p["area_hits"] >= 2:
                    p["area"], p["area_hits"] = area, 0
                    event(p, area or "Back in a normal area", now)

    @app.route("/pass/leave", methods=["POST"])
    def pass_leave():
        now = time.time()
        with lock:
            p = own_pass(body())
            if p is None:
                return jsonify({"error": "no such pass"}), 404
            if p["status"] == "inside":
                p["status"] = "leaving"
                event(p, "Visitor pressed: I am leaving", now)
            elif p["status"] == "waiting":
                p["status"], p["closed"] = "cancelled", now
            status = p["status"]
        save(True)
        return jsonify({"status": status})

    # ------------------------------ guard ------------------------------
    @app.route("/gate")
    def gate_page():
        if not is_guard():
            return redirect("/login")
        return send_from_directory(base_dir, "gate.html")

    @app.route("/gate/passes")
    @guard_only
    def gate_passes():
        now = time.time()
        with lock:
            clean(now)
            items = [view(p, now) for p in passes.values()]
        items.sort(key=lambda p: (p["status"] not in ACTIVE, -p["created"]))
        return jsonify({"keep_days": KEEP_DAYS, "now": now, "passes": items[:300]})

    @app.route("/gate/pass/<pid>")
    @guard_only
    def gate_pass(pid):
        with lock:
            p = passes.get(pid)
            if p is None:
                return jsonify({"error": "no such pass"}), 404
            return jsonify(view(p, time.time(), trail=True))

    MOVES = {"allow": (("waiting", "leaving"), "inside", "Entry allowed"),
             "refuse": (("waiting",), "refused", "Entry refused"),
             "exit": (("inside", "leaving"), "out", "Exit confirmed at the gate")}

    @app.route("/gate/pass/<pid>/<action>", methods=["POST"])
    @guard_only
    def gate_action(pid, action):
        if action not in MOVES:
            return jsonify({"error": "unknown action"}), 404
        before, after, text = MOVES[action]
        now = time.time()
        with lock:
            p = passes.get(pid)
            if p is None:
                return jsonify({"error": "no such pass"}), 404
            if p["status"] not in before:
                return jsonify({"error": "This pass is already: " + p["status"]}), 409
            p["status"] = after
            if after == "inside":
                p["allowed"] = p["allowed"] or now
            else:
                p["closed"] = now
            event(p, text, now)
        save(True)
        return jsonify({"status": after})

    @app.route("/gate/pass/<pid>", methods=["DELETE"])
    @admin_only                                   # a guard cannot erase the record
    def gate_delete(pid):
        with lock:
            found = passes.pop(pid, None)
        if found is None:
            return jsonify({"error": "no such pass"}), 404
        save(True)
        return jsonify({"status": "deleted"})

    @app.route("/gate/qr.svg")
    @guard_only
    def gate_qr():
        import segno
        out = io.BytesIO()
        segno.make(public_url() + "/pass", error="m").save(out, kind="svg", scale=8, border=3)
        return Response(out.getvalue(), mimetype="image/svg+xml")

    @app.route("/gate/info")
    @guard_only
    def gate_info():
        return jsonify({"url": public_url()})

    def public_url():
        domain = os.environ.get("NGROK_DOMAIN")          # set by start_public.bat
        if domain:
            return "https://" + domain
        scheme = "https" if request.headers.get("X-Forwarded-Proto") == "https" else "http"
        return scheme + "://" + request.host

    def start():
        Thread(target=save_loop, daemon=True).start()
    return start
