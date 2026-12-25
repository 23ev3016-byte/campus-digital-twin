// CampusSpawner.cs — puts objects from the ObjectTracker map server into the Unity campus scene.
//
// How it works:
//   phone app (YOLO + ARCore + Geospatial, or Measure mode) -> POST /detections -> Flask app.py
//   Unity (this script) -> GET /detections-feed every few seconds -> spawns / moves / removes prefabs
//
// Setup:
//   1. Make an empty GameObject "CampusSpawner" and add this script.
//   2. The campus model came from Blender + BlenderGIS, which projects lat/lon to UTM (EPSG:32643 =
//      UTM zone 43N) and puts the scene origin at (crs x, crs y). This script does the SAME
//      projection, so a lat/lon lands exactly where Blender would put it. Defaults below are the
//      values from the RGIPT Bangalore .blend (Scene > Custom Properties).
//   3. Scale: 1 Unity unit = 1 metre. blenderFbxAxes = true matches Blender's default FBX export
//      (Blender +X east / +Y north end up as Unity -X / -Z). Untick it if your model has
//      +X = east, +Z = north.
//   4. Fill "Prefabs": keyword -> prefab. A keyword matches a whole word in the object's name
//      (so "tree" matches "Neem tree near gate", but not "street light").
//      Dustbin, bench, chair, street light and sign board work without a prefab (SimpleProps.cs).
//   5. Put your ground / terrain on the layer selected in groundMask, so objects sit on it.
//   6. Server URL like the phone app: http://192.168.x.x:10000  or  https://xyz.ngrok-free.dev
//
// Works with the existing app.py, no server change needed.

using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Networking;

public class CampusSpawner : MonoBehaviour
{
    [Header("Server")]
    public string serverBase = "http://192.168.137.13:10000";
    public string token = "";                 // same as DETECTION_TOKEN on the server, if set
    public float pollSeconds = 3f;
    [Tooltip("Only objects seen within this many seconds (server keeps 24 h)")]
    public int maxAgeSeconds = 86400;

    [Header("Geo origin = Unity (0,0,0)  (BlenderGIS: Scene > Custom Properties)")]
    public int utmZone = 43;                  // from SRID EPSG:32643 (326xx = UTM zone xx, north)
    public double originEasting = 800953.312; // "crs x"
    public double originNorthing = 1451117.625; // "crs y"
    public bool blenderFbxAxes = true;

    [Header("What to show")]
    public List<LabelPrefab> prefabs = new List<LabelPrefab>();
    [Tooltip("Used when no keyword matches. Leave empty to skip unknown labels.")]
    public GameObject fallbackPrefab;
    [Tooltip("Skip fixes worse than this (m)")]
    public float maxUncertaintyM = 15f;
    [Tooltip("Remove objects that disappear from the feed")]
    public bool removeMissing = true;

    [Header("Alignment test (right-click the component title > Place test marker)")]
    public double testLat = 0;
    public double testLon = 0;

    [ContextMenu("Place test marker")]
    void PlaceTestMarker()
    {
        var m = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        m.name = "TEST MARKER " + testLat + ", " + testLon;
        m.transform.localScale = new Vector3(3f, 30f, 3f);         // 3 m wide, 60 m tall pole
        m.transform.position = LatLonToUnity(testLat, testLon) + Vector3.up * 30f;
#if UNITY_EDITOR
        UnityEditor.Selection.activeGameObject = m;
#endif
    }

    [Header("Ground")]
    public LayerMask groundMask = ~0;
    public float rayStartHeight = 500f;

    [Serializable]
    public class LabelPrefab
    {
        public string keyword;                // e.g. "tree", "bench", "car", "person"
        public GameObject prefab;
        [Tooltip("Optional: more models for the same keyword. One is picked per object " +
                 "(always the same one for the same object), so a row of trees looks natural.")]
        public GameObject[] variants;
        [Tooltip("Random extra size, e.g. 0.15 = up to 15% bigger or smaller")]
        public float sizeJitter = 0.15f;
        [Tooltip("Scale the prefab to the measured height_m when the server has one")]
        public bool useMeasuredHeight = true;
        [Tooltip("Height used when no measurement exists (0 = keep prefab size)")]
        public float defaultHeightM = 0f;
    }

    // Matches the JSON from /detections-feed (only the fields we need).
    [Serializable] class Item
    {
        public string key; public string label;
        public double latitude; public double longitude;
        public float uncertainty_m; public float height_m; public float width_m;
        public string depth_source; public float age_s;
    }
    [Serializable] class Wrapper { public Item[] items; }

    readonly Dictionary<string, GameObject> spawned = new Dictionary<string, GameObject>();
    const double M_PER_DEG = 111320.0;

    [Header("Build")]
    [Tooltip("Keep asking the server for new objects while running. Untick for the web (WebGL) " +
             "build: visitors then see the objects baked into the scene with 'Bake objects from server'.")]
    public bool liveUpdates = true;

    void Start()
    {
        // Objects baked into the scene (children named "label [key]") count as already spawned,
        // so live updates move them instead of creating duplicates.
        foreach (Transform child in transform)
        {
            string n = child.name;
            int a = n.LastIndexOf('['), b = n.LastIndexOf(']');
            if (a >= 0 && b > a) spawned[n.Substring(a + 1, b - a - 1)] = child.gameObject;
        }
        if (liveUpdates) StartCoroutine(PollLoop());
    }

    static void Kill(UnityEngine.Object o)
    {
        if (Application.isPlaying) Destroy(o); else DestroyImmediate(o);
    }

#if UNITY_EDITOR
    /// Editor only: right-click the component title > "Bake objects from server".
    /// Downloads the current feed (laptop server must be running) and saves the objects into the
    /// scene, so builds show them even without the server.
    [ContextMenu("Bake objects from server")]
    void BakeFromServer()
    {
        string url = serverBase.TrimEnd('/') + "/detections-feed?max_age=" + maxAgeSeconds;
        string text;
        try
        {
            using (var wc = new System.Net.WebClient())
            {
                wc.Headers.Add("ngrok-skip-browser-warning", "true");
                if (!string.IsNullOrEmpty(token)) wc.Headers.Add("X-Detection-Token", token);
                text = wc.DownloadString(url);
            }
        }
        catch (Exception e)
        {
            Debug.LogError("Bake failed - is the server running? " + url + "\n" + e.Message);
            return;
        }
        // Start clean: remove previously baked objects.
        for (int i = transform.childCount - 1; i >= 0; i--) DestroyImmediate(transform.GetChild(i).gameObject);
        spawned.Clear();
        var w = JsonUtility.FromJson<Wrapper>("{\"items\":" + text.Replace(": null", ":-1").Replace(":null", ":-1") + "}");
        Apply(w?.items ?? new Item[0]);
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(gameObject.scene);
        Debug.Log("Baked " + transform.childCount + " objects into the scene. Press Ctrl+S to save.");
    }
#endif

    IEnumerator PollLoop()
    {
        while (true)
        {
            yield return FetchOnce();
            yield return new WaitForSeconds(pollSeconds);
        }
    }

    IEnumerator FetchOnce()
    {
        string url = serverBase.TrimEnd('/') + "/detections-feed?max_age=" + maxAgeSeconds;
        using (var req = UnityWebRequest.Get(url))
        {
            req.timeout = 5;
            req.SetRequestHeader("ngrok-skip-browser-warning", "true");
            if (!string.IsNullOrEmpty(token)) req.SetRequestHeader("X-Detection-Token", token);
            yield return req.SendWebRequest();
            if (req.result != UnityWebRequest.Result.Success)
            {
                Debug.LogWarning("CampusSpawner: " + req.error + " (" + url + ")");
                yield break;
            }
            // JsonUtility cannot read a top-level array or nulls: wrap it and turn null into -1.
            string json = "{\"items\":" + req.downloadHandler.text.Replace(": null", ":-1").Replace(":null", ":-1") + "}";
            Wrapper w;
            try { w = JsonUtility.FromJson<Wrapper>(json); }
            catch (Exception e) { Debug.LogWarning("CampusSpawner: bad JSON " + e.Message); yield break; }
            Apply(w?.items ?? new Item[0]);
        }
    }

    void Apply(Item[] items)
    {
        var seen = new HashSet<string>();
        foreach (var it in items)
        {
            if (string.IsNullOrEmpty(it.key)) continue;
            if (it.uncertainty_m > maxUncertaintyM) continue;
            var rule = FindRule(it.label);
            // Same key -> same "random" numbers every time (stable look across reloads/builds).
            var rnd = new System.Random(StableHash(it.key));
            GameObject prefab = PickModel(rule, rnd);
            bool have = spawned.TryGetValue(it.key, out var go) && go != null;
            GameObject prop = null;
            if (prefab == null && !have)
            {
                prop = SimpleProps.Create(it.label, it.height_m);     // built-in dustbin, bench, ...
                if (prop == null) continue;                           // a name we have no model for
            }
            seen.Add(it.key);

            Vector3 pos = GroundPoint(LatLonToUnity(it.latitude, it.longitude));
            if (!have)
            {
                var turn = Quaternion.Euler(0, (float)rnd.NextDouble() * 360f, 0);
                if (prop != null)
                {
                    go = prop;
                    go.transform.SetParent(transform, false);
                    go.transform.SetPositionAndRotation(pos, turn);
                }
                else go = Instantiate(prefab, pos, turn, transform);
                go.name = it.label + " [" + it.key + "]";
                // Spawned objects are visuals only: without this the ground raycast hits the
                // object's own collider on the next poll and it climbs up every few seconds.
                foreach (var c in go.GetComponentsInChildren<Collider>()) Kill(c);
                float jitter = rule != null ? rule.sizeJitter : 0f;
                FitHeight(go, rule, it.height_m, 1f + jitter * ((float)rnd.NextDouble() * 2f - 1f));
                MakeSolid(go, it.label);
                spawned[it.key] = go;
            }
            else
            {
                // Server merges repeat sightings; follow its updated position smoothly.
                go.transform.position = Vector3.Lerp(go.transform.position, pos, 0.5f);
            }
        }
        if (!removeMissing) return;
        var gone = new List<string>();
        foreach (var kv in spawned) if (!seen.Contains(kv.Key)) gone.Add(kv.Key);
        foreach (var k in gone) { if (spawned[k] != null) Kill(spawned[k]); spawned.Remove(k); }
    }

    /// The player walks around the object. Tall things (tree, lamp, sign) only stop at the trunk or pole.
    static void MakeSolid(GameObject go, string label)
    {
        var turn = go.transform.rotation; go.transform.rotation = Quaternion.identity;       // measure it unturned
        var rs = go.GetComponentsInChildren<Renderer>();
        if (rs.Length > 0)
        {
            var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds);
            bool pole = b.size.y > 1.9f || SimpleProps.IsTreeName(label);
            var middle = pole ? go.transform.position : b.center; var size = pole ? new Vector3(0.45f, 4f, 0.45f) : new Vector3(Mathf.Clamp(b.size.x, 0.3f, 5f), 4f, Mathf.Clamp(b.size.z, 0.3f, 5f));
            var o = new GameObject("Stop").AddComponent<UnityEngine.AI.NavMeshObstacle>();
            o.transform.SetParent(go.transform, true); o.transform.position = new Vector3(middle.x, go.transform.position.y + 1f, middle.z); o.transform.rotation = Quaternion.identity;
            var k = o.transform.lossyScale; o.shape = UnityEngine.AI.NavMeshObstacleShape.Box; o.center = Vector3.zero;
            o.size = new Vector3(size.x / Mathf.Max(1e-4f, Mathf.Abs(k.x)), size.y / Mathf.Max(1e-4f, Mathf.Abs(k.y)), size.z / Mathf.Max(1e-4f, Mathf.Abs(k.z)));
            o.carveOnlyStationary = false; o.carving = true;
        }
        go.transform.rotation = turn;
    }

    LabelPrefab FindRule(string label)
    {
        if (string.IsNullOrEmpty(label)) return null;
        foreach (var r in prefabs)
            if (HasModel(r) && SimpleProps.HasWord(label, r.keyword)) return r;
        if (SimpleProps.IsTreeName(label))                            // "Neem near gate"
            foreach (var r in prefabs)
                if (HasModel(r) && SimpleProps.HasWord("tree", r.keyword)) return r;
        return null;
    }

    static bool HasModel(LabelPrefab r)
    {
        if (r.prefab != null) return true;
        if (r.variants != null) foreach (var v in r.variants) if (v != null) return true;
        return false;
    }

    /// Main prefab + variants, pick one with the object's own random generator.
    GameObject PickModel(LabelPrefab rule, System.Random rnd)
    {
        if (rule == null) return fallbackPrefab;
        var pool = new List<GameObject>();
        if (rule.prefab != null) pool.Add(rule.prefab);
        if (rule.variants != null) foreach (var v in rule.variants) if (v != null) pool.Add(v);
        return pool.Count == 0 ? fallbackPrefab : pool[rnd.Next(pool.Count)];
    }

    /// string.GetHashCode differs between runs/platforms; this one never changes.
    static int StableHash(string s)
    {
        unchecked
        {
            int h = 23;
            foreach (char c in s) h = h * 31 + c;
            return h;
        }
    }

    /// lat/lon -> UTM (same as BlenderGIS) -> metres from the scene origin -> Unity position.
    public Vector3 LatLonToUnity(double lat, double lon)
    {
        LatLonToUtm(lat, lon, utmZone, out double e, out double n);
        float east = (float)(e - originEasting);
        float north = (float)(n - originNorthing);
        return blenderFbxAxes ? new Vector3(-east, 0f, -north) : new Vector3(east, 0f, north);
    }

    /// WGS84 lat/lon -> UTM easting/northing (northern hemisphere), Snyder's series. mm accuracy.
    public static void LatLonToUtm(double latDeg, double lonDeg, int zone, out double easting, out double northing)
    {
        const double a = 6378137.0, f = 1 / 298.257223563, k0 = 0.9996;
        double e2 = f * (2 - f), ep2 = e2 / (1 - e2);
        double lat = latDeg * Math.PI / 180.0;
        double lon0 = ((zone - 1) * 6 - 180 + 3) * Math.PI / 180.0;
        double dl = lonDeg * Math.PI / 180.0 - lon0;
        double sin = Math.Sin(lat), cos = Math.Cos(lat), tan = Math.Tan(lat);
        double N = a / Math.Sqrt(1 - e2 * sin * sin);
        double T = tan * tan, C = ep2 * cos * cos, A = cos * dl;
        double e4 = e2 * e2, e6 = e4 * e2;
        double M = a * ((1 - e2 / 4 - 3 * e4 / 64 - 5 * e6 / 256) * lat
                      - (3 * e2 / 8 + 3 * e4 / 32 + 45 * e6 / 1024) * Math.Sin(2 * lat)
                      + (15 * e4 / 256 + 45 * e6 / 1024) * Math.Sin(4 * lat)
                      - (35 * e6 / 3072) * Math.Sin(6 * lat));
        easting = k0 * N * (A + (1 - T + C) * Math.Pow(A, 3) / 6
                  + (5 - 18 * T + T * T + 72 * C - 58 * ep2) * Math.Pow(A, 5) / 120) + 500000.0;
        northing = k0 * (M + N * tan * (A * A / 2 + (5 - T + 9 * C + 4 * C * C) * Math.Pow(A, 4) / 24
                  + (61 - 58 * T + T * T + 600 * C - 330 * ep2) * Math.Pow(A, 6) / 720));
    }

    Vector3 GroundPoint(Vector3 p)
    {
        var start = new Vector3(p.x, rayStartHeight, p.z);
        // The object called "Ground" wins: a tree 2 m off must not stand on a building's roof.
        // Otherwise the highest hit that is NOT one of our own spawned objects.
        var hits = Physics.RaycastAll(start, Vector3.down, rayStartHeight * 2f, groundMask, QueryTriggerInteraction.Ignore);
        float bestY = float.NegativeInfinity;
        foreach (var h in hits) if (h.collider.name == "Ground") return new Vector3(p.x, h.point.y, p.z);
        foreach (var h in hits)
            if (!h.collider.transform.IsChildOf(transform) && h.point.y > bestY) bestY = h.point.y;
        return float.IsNegativeInfinity(bestY) ? p : new Vector3(p.x, bestY, p.z);
    }

    /// Uniformly scale the object so its rendered height = measured height (or the default).
    static void FitHeight(GameObject go, LabelPrefab rule, float measured, float extra = 1f)
    {
        if (rule == null) return;
        float target = (rule.useMeasuredHeight && measured > 0.05f) ? measured : rule.defaultHeightM;
        var rends = go.GetComponentsInChildren<Renderer>();
        if (rends.Length == 0) return;
        Bounds b = rends[0].bounds;
        foreach (var r in rends) b.Encapsulate(r.bounds);
        if (b.size.y < 0.01f) return;
        float factor = target > 0f ? target / b.size.y : 1f;
        go.transform.localScale *= factor * extra;
        // Keep the base on the ground after scaling.
        b = rends[0].bounds; foreach (var r in rends) b.Encapsulate(r.bounds);
        go.transform.position += Vector3.up * (go.transform.position.y - b.min.y);
    }
}
