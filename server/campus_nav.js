// campus_nav.js - campus map + walking route, used by navigate.html (/go) and pass.html (/pass).
// The route is calculated on the phone; nothing is sent to the server from here.
const CampusNav = (() => {
    const M = 111320;
    const dist = (a, b) => Math.hypot((b[0] - a[0]) * M, (b[1] - a[1]) * M * Math.cos((a[0] + b[0]) * Math.PI / 360));

    /** Nearest point on any road. */
    function snap(data, p) {
        const k = Math.cos(p[0] * Math.PI / 180);
        let best = null;
        for (const [i, j] of data.edges) {
            const a = data.nodes[i], b = data.nodes[j];
            const bx = (b[1] - a[1]) * k, by = b[0] - a[0], px = (p[1] - a[1]) * k, py = p[0] - a[0];
            const len = bx * bx + by * by;
            const t = len ? Math.max(0, Math.min(1, (px * bx + py * by) / len)) : 0;
            const at = [a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t];
            const d = dist(p, at);
            if (!best || d < best.d) best = { d, at, i, j };
        }
        return best;
    }

    /** Shortest walk: {points: [[lat, lon], ...], meters}. */
    function route(data, from, to) {
        const straight = { points: [from, to], meters: dist(from, to) };
        const s = snap(data, from), e = snap(data, to);
        if (!s || !e || straight.meters < 25) return straight;
        const n = data.nodes.length, S = n, E = n + 1;
        const pos = i => i === S ? s.at : i === E ? e.at : data.nodes[i];
        const near = Array.from({ length: n + 2 }, () => []);
        const link = (i, j) => { const d = dist(pos(i), pos(j)); near[i].push([j, d]); near[j].push([i, d]); };
        data.edges.forEach(([i, j]) => link(i, j));
        link(S, s.i); link(S, s.j); link(E, e.i); link(E, e.j);
        if (s.i === e.i && s.j === e.j) link(S, E);
        const cost = Array(n + 2).fill(Infinity), prev = Array(n + 2).fill(-1), done = Array(n + 2).fill(false);
        cost[S] = 0;
        for (;;) {
            let u = -1;
            for (let i = 0; i < n + 2; i++) if (!done[i] && cost[i] < Infinity && (u < 0 || cost[i] < cost[u])) u = i;
            if (u < 0 || u === E) break;
            done[u] = true;
            for (const [v, d] of near[u]) if (cost[u] + d < cost[v]) { cost[v] = cost[u] + d; prev[v] = u; }
        }
        const meters = s.d + cost[E] + e.d;
        // Close to each other across a lawn: walking straight beats a long way round by road.
        if (!(meters < Infinity) || (straight.meters < 60 && meters > 2.5 * straight.meters)) return straight;
        const points = [to];
        for (let u = E; u !== -1; u = prev[u]) points.push(pos(u));
        points.push(from);
        return { points: points.reverse(), meters };
    }

    /** Map with "me", destination and route. onInfo gets {meters, arrived, far, minutes}. */
    function createMap(el, data, onInfo) {
        const map = L.map(el, { zoomControl: false }).setView(data.centre, 17);
        L.control.zoom({ position: "bottomright" }).addTo(map);
        L.tileLayer("https://server.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer/tile/{z}/{y}/{x}",
            { maxZoom: 20, maxNativeZoom: 18, attribution: "Tiles © Esri | Roads © OpenStreetMap contributors" }).addTo(map);
        const marks = data.places.map(p => L.circleMarker(p.at, { radius: 5, color: "#fff", weight: 2, fillColor: "#f59e0b", fillOpacity: 1 })
            .bindTooltip(p.name, { permanent: true, direction: "top", offset: [0, -6] }).addTo(map));
        // Zoomed out, the names would cover each other: then only the destination keeps its name.
        const names = () => marks.forEach((m, i) => {
            const isGoal = there && dist(there, data.places[i].at) < 3;
            if (map.getZoom() >= 18 && !isGoal) m.openTooltip(); else m.closeTooltip();
        });
        map.on("zoomend", names);
        const casing = L.polyline([], { color: "#fff", weight: 10, opacity: .9 }).addTo(map);
        const line = L.polyline([], { color: "#1d6ff2", weight: 6 }).addTo(map);
        let me = null, ring = null, goal = null, here = null, there = null, fitted = false, moved = false;
        const fit = pts => map.fitBounds(L.latLngBounds(pts), { padding: [45, 45], maxZoom: 19, animate: false });
        map.on("dragstart", () => { moved = true; });
        // Text above or below the map changes its height: keep the route in view.
        new ResizeObserver(() => { map.invalidateSize({ animate: false }); if (fitted && !moved && line.getLatLngs().length) fit(line.getLatLngs()); }).observe(map.getContainer());

        function draw() {
            if (!there) return;
            if (!here) { onInfo({}); return; }
            const direct = dist(here, there);
            const far = dist(here, data.centre) > 1500;
            const r = far ? null : route(data, here, there);
            casing.setLatLngs(r ? r.points : []); line.setLatLngs(r ? r.points : []);
            if (r && !fitted) { fit(r.points); fitted = true; }
            onInfo({ far, arrived: direct < 18, meters: r ? r.meters : direct, minutes: r ? Math.max(1, Math.round(r.meters / 75)) : null });
        }
        return {
            map,
            setGoal(at, name) {
                there = at; fitted = moved = false;
                if (goal) map.removeLayer(goal);
                const label = document.createElement("b"); label.textContent = name;       // text only, never HTML
                goal = L.marker(at).bindTooltip(label, { permanent: true, direction: "right" }).addTo(map);
                if (!here) map.setView(at, 18, { animate: false });
                names(); draw();
            },
            setMe(at, acc) {
                here = at;
                if (!me) {
                    ring = L.circle(at, { radius: acc, color: "#1d6ff2", weight: 1, fillOpacity: .12 }).addTo(map);
                    me = L.circleMarker(at, { radius: 9, color: "#fff", weight: 3, fillColor: "#1d6ff2", fillOpacity: 1 }).addTo(map);
                }
                me.setLatLng(at); ring.setLatLng(at).setRadius(acc);
                draw();
            },
            centreOnMe() { moved = true; if (here) map.setView(here, 19); }
        };
    }

    const gmaps = at => "https://www.google.com/maps/dir/?api=1&destination=" + at[0] + "," + at[1];
    const load = () => fetch("/campus-routes.json", { headers: { "ngrok-skip-browser-warning": "true" } }).then(r => r.json());
    return { dist, route, createMap, gmaps, load };
})();
if (typeof module !== "undefined") module.exports = CampusNav;
