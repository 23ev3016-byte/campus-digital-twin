// GeoTracker.jslib - browser GPS for the web (WebGL) campus tour.
// Put this file in Assets/Plugins/WebGL/ . Called from VisitorGps.cs.
// Uses navigator.geolocation (the browser asks the visitor for permission) and posts the
// position to the laptop server. Status messages go back to Unity: Game.OnGeoStatus(text).
mergeInto(LibraryManager.library, {

  GeoStart: function (urlPtr, idPtr, namePtr, objPtr) {
    var base = UTF8ToString(urlPtr).replace(/\/+$/, "");
    var id = UTF8ToString(idPtr);
    var name = UTF8ToString(namePtr);
    var obj = UTF8ToString(objPtr);

    function status(text) {
      try { SendMessage(obj, "OnGeoStatus", text); } catch (e) {}
    }
    function post(path, body) {
      // text/plain = "simple" request: no CORS preflight, works through ngrok.
      return fetch(base + path, {
        method: "POST",
        headers: { "Content-Type": "text/plain", "ngrok-skip-browser-warning": "true" },
        body: JSON.stringify(body),
        keepalive: true
      });
    }

    if (!("geolocation" in navigator)) { status("GPS: not supported by this browser"); return; }
    if (window.__geoWatch != null) navigator.geolocation.clearWatch(window.__geoWatch);

    var lastSent = 0;
    status("GPS: asking for permission...");
    window.__geoWatch = navigator.geolocation.watchPosition(
      function (p) {
        var now = Date.now();
        if (now - lastSent < 4000) return;          // at most one update every 4 s
        lastSent = now;
        post("/visitor-location", {
          id: id, name: name,
          latitude: p.coords.latitude, longitude: p.coords.longitude,
          accuracy: p.coords.accuracy
        }).then(function (r) {
          status(r.ok ? ("GPS: sharing (±" + Math.round(p.coords.accuracy) + " m)")
                      : ("GPS: server error " + r.status));
        }).catch(function () { status("GPS: server not reachable"); });
      },
      function (err) {
        if (err.code === 1) status("GPS: permission denied (blocked by browser or page)");
        else if (err.code === 2) status("GPS: position unavailable");
        else status("GPS: timeout, retrying...");
      },
      { enableHighAccuracy: true, maximumAge: 5000, timeout: 20000 }
    );

    // Remove the visitor from the admin map when the tab is closed.
    window.addEventListener("pagehide", function () {
      try {
        navigator.sendBeacon(base + "/visitor-leave", JSON.stringify({ id: id }));
      } catch (e) {}
    });
  },

  GeoStop: function () {
    if (window.__geoWatch != null) {
      navigator.geolocation.clearWatch(window.__geoWatch);
      window.__geoWatch = null;
    }
  }
});
