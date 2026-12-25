// CampusYears.cs - year slider: shows the campus as it was on the day of an old satellite picture.
// Starts by itself in any scene that has a CampusSpawner; nothing to drag in the Editor.
//
// For an old date:  - the ground shows the satellite picture of that day (Esri Wayback, loaded live)
//                   - buildings that did not exist are hidden, unfinished ones become a concrete frame
//                   - today's road models and measured objects (trees, bins...) are hidden
// "Today" puts everything back. "Future" shows an idea from the master plan picture (CampusFuture.cs). Only the visitor's own screen changes, not the other visitors'.
//
// Data: Assets/Resources/campus_years.json, made from campus_timeline.json of the server.
// "part" = how much of an unfinished building is drawn (0.05 = foundation). It is an estimate.

using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Networking;

public class CampusYears : MonoBehaviour
{
    [Serializable] public class Building { public string name; public string state; public float part; }
    [Serializable] public class Step { public string label; public string date; public int release; public int zoom; public string text; public Building[] buildings; }
    [Serializable] public class Data { public Step[] steps; }

    const string Tiles = "https://wayback.maptiles.arcgis.com/arcgis/rest/services/World_Imagery/WMTS/1.0.0/default028mm/MapServer/tile/";
    const float FloorM = 3f, ColumnGapM = 7f, PictureY = 0.12f;       // the road models are 0.1 m high

    static readonly string[] Names = { "Academic Block", "Boys Hostel A", "Boys Hostel B", "Canteen", "Girls Hostel", "Mess" };
    static readonly Color Concrete = new Color(0.62f, 0.61f, 0.58f);

    class Picture { public GameObject root; public int waiting, failed; }

    Step[] steps;
    int shown;                                                       // steps.Length = today, one more = the future
    int Future => steps.Length + 1;
    CampusSpawner spawner;
    Renderer ground;
    OrbitCamera orbit;
    readonly Dictionary<string, GameObject> models = new Dictionary<string, GameObject>();
    readonly List<Renderer> roads = new List<Renderer>();
    readonly Dictionary<int, Picture> pictures = new Dictionary<int, Picture>();
    GameObject frames;
    float nextHide;
    float covered;                                                   // part of the screen under the panel
    GUIStyle titleStyle, textStyle, buttonStyle, activeStyle;
    static Rect panelOnScreen;                                       // pixels, y from the top

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Begin()
    {
        panelOnScreen = default;
        if (FindAnyObjectByType<CampusSpawner>() != null && FindAnyObjectByType<CampusYears>() == null)
            new GameObject("CampusYears").AddComponent<CampusYears>();
    }

    /// Is this screen point (y from the bottom) on the slider panel? Then a click must not walk or turn the camera.
    public static bool OverPanel(Vector2 p) => panelOnScreen.Contains(new Vector2(p.x, Screen.height - p.y)) || CampusLook.OverUi(p);

    public static Step[] LoadSteps()
    {
        var file = Resources.Load<TextAsset>("campus_years");
        return file == null ? null : JsonUtility.FromJson<Data>(file.text)?.steps;
    }

    /// The building models in the scene, by name.
    public static Dictionary<string, GameObject> FindModels()
    {
        var found = new Dictionary<string, GameObject>();
        foreach (var r in FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude))
            if (Array.IndexOf(Names, r.name) >= 0) found[r.name] = r.gameObject;
        return found;
    }

    void Start()
    {
        steps = LoadSteps();
        spawner = FindAnyObjectByType<CampusSpawner>();
        var g = GameObject.Find("Ground");
        ground = g != null ? g.GetComponent<Renderer>() : null;
        foreach (var m in FindModels()) models[m.Key] = m.Value;
        foreach (var r in FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude))
            if (r.name.EndsWith("_road")) roads.Add(r);
        if (steps == null || steps.Length == 0 || spawner == null || ground == null || models.Count == 0)
        {
            Debug.LogWarning("CampusYears: off. Data, CampusSpawner, Ground or the building models are missing.");
            enabled = false;
            return;
        }
        shown = steps.Length;
    }

    void Update()
    {
        // New objects can arrive from the server while an old date is shown.
        if (shown == steps.Length || Time.unscaledTime < nextHide) return;
        nextHide = Time.unscaledTime + 1f;
        HideObjects(true);
    }

    void HideObjects(bool hide)
    {
        foreach (var r in spawner.GetComponentsInChildren<Renderer>()) r.forceRenderingOff = hide;
        foreach (var o in spawner.GetComponentsInChildren<UnityEngine.AI.NavMeshObstacle>()) o.enabled = !hide;
    }

    public void Show(int i)
    {
        i = Mathf.Clamp(i, 0, Future);
        if (i == shown) return;
        bool wider = (i == Future) != (shown == Future);
        shown = i;
        bool today = i == steps.Length, complete = i >= steps.Length;

        foreach (var r in roads) if (r != null) r.forceRenderingOff = !complete;
        HideObjects(!today);
        CampusLook.ShowTime(today, i == Future);
        foreach (var p in pictures) p.Value.root.SetActive(p.Key == i);
        if (frames != null) Destroy(frames);
        frames = new GameObject("Buildings under construction");

        foreach (var m in models)
        {
            var b = complete ? null : Array.Find(steps[i].buildings, x => x.name == m.Key);
            bool finished = complete || (b != null && b.state == "roof");
            var r = m.Value.GetComponent<Renderer>();
            r.forceRenderingOff = !finished;
            CampusLook.ShowBuilding(m.Key, finished);
            foreach (var c in m.Value.GetComponents<Collider>()) c.enabled = finished;
            if (!finished && b != null) BuildFrame(r.bounds, b.part);
        }
        if (!complete && (!pictures.TryGetValue(i, out var old) || old.failed > 0)) LoadPicture(i);
        if (wider && orbit != null && orbit.FromAbove) { orbit.BackToCharacter(); orbit.ShowFromAbove(CampusArea(), covered); }     // the future campus is larger
    }

    /// Concrete floors and columns on the footprint of the building; a low slab for a foundation.
    void BuildFrame(Bounds b, float part)
    {
        var t = new GameObject("Frame").transform;
        t.SetParent(frames.transform, false);
        t.position = new Vector3(b.center.x, 0f, b.center.z);
        float w = b.size.x, d = b.size.z, h = b.size.y * part;
        SimpleProps.Box(t, 0, PictureY, 0, w, 0.4f, d, Concrete);
        if (h < 1f) return;
        int floors = Mathf.Max(1, Mathf.RoundToInt(h / FloorM));
        h = floors * FloorM;
        for (int f = 1; f <= floors; f++) SimpleProps.Box(t, 0, f * FloorM - 0.25f, 0, w, 0.25f, d, Concrete);
        int nx = Mathf.Max(1, Mathf.RoundToInt(w / ColumnGapM)), nz = Mathf.Max(1, Mathf.RoundToInt(d / ColumnGapM));
        for (int x = 0; x <= nx; x++)
            for (int z = 0; z <= nz; z++)
                SimpleProps.Box(t, (x / (float)nx - 0.5f) * (w - 0.5f), 0, (z / (float)nz - 0.5f) * (d - 0.5f), 0.45f, h + 1f, 0.45f, Concrete);
    }

    // ------------------------------ satellite picture on the ground ------------------------------

    /// Tile numbers (x, y) of a place, Web Mercator.
    public static void TileOf(double lat, double lon, int zoom, out double x, out double y)
    {
        double n = Math.Pow(2, zoom), r = lat * Math.PI / 180.0;
        x = (lon + 180.0) / 360.0 * n;
        y = (1.0 - Math.Log(Math.Tan(r) + 1.0 / Math.Cos(r)) / Math.PI) / 2.0 * n;
    }

    /// Place of a tile's top-left (north-west) corner.
    public static void CornerOf(int x, int y, int zoom, out double lat, out double lon)
    {
        double n = Math.Pow(2, zoom);
        lon = x / n * 360.0 - 180.0;
        lat = Math.Atan(Math.Sinh(Math.PI * (1.0 - 2.0 * y / n))) * 180.0 / Math.PI;
    }

    void LoadPicture(int i)
    {
        if (pictures.TryGetValue(i, out var before)) Destroy(before.root);
        var s = steps[i];
        var pic = pictures[i] = new Picture { root = new GameObject("Satellite " + s.date) };
        TileOf(13.1264, 77.8099, s.zoom, out double cx, out double cy);
        var area = ground.bounds;
        // Go around the campus centre and take every tile that touches the ground plane.
        for (int x = (int)cx - 3; x <= (int)cx + 3; x++)
            for (int y = (int)cy - 3; y <= (int)cy + 3; y++)
            {
                Vector3 At(int tx, int ty)
                {
                    CornerOf(tx, ty, s.zoom, out double lat, out double lon);
                    return spawner.LatLonToUnity(lat, lon) + Vector3.up * PictureY;
                }
                var corners = new[] { At(x, y), At(x + 1, y), At(x + 1, y + 1), At(x, y + 1) };     // NW NE SE SW
                var box = new Bounds(corners[0], Vector3.zero);
                foreach (var c in corners) box.Encapsulate(c);
                box.Expand(new Vector3(0, 10, 0));
                if (!box.Intersects(area)) continue;
                pic.waiting++;
                StartCoroutine(LoadTile(pic, Tiles + s.release + "/" + s.zoom + "/" + y + "/" + x, corners));
            }
    }

    IEnumerator LoadTile(Picture pic, string url, Vector3[] corners)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            using (var req = UnityWebRequest.Get(url))
            {
                req.timeout = 20;
                yield return req.SendWebRequest();
                if (pic.root == null) yield break;                   // replaced by a newer try
                if (req.result != UnityWebRequest.Result.Success) continue;
                var tex = new Texture2D(2, 2, TextureFormat.RGB24, true) { wrapMode = TextureWrapMode.Clamp, anisoLevel = 4 };
                if (!tex.LoadImage(req.downloadHandler.data, true)) { Destroy(tex); continue; }
                AddTile(pic.root.transform, tex, corners);
                pic.waiting--;
                yield break;
            }
        }
        pic.waiting--;
        pic.failed++;
    }

    void AddTile(Transform parent, Texture2D tex, Vector3[] c)
    {
        var go = new GameObject("Tile");
        go.transform.SetParent(parent, false);
        var mesh = new Mesh { vertices = c, uv = TileUv, triangles = TileTriangles };
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mat = new Material(ground.sharedMaterial);               // same shader and grain as the ground
        mat.SetTexture("_BaseMap", tex);
        mat.SetTextureScale("_DetailAlbedoMap", Vector2.one * 75f);
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    /// For corners NW NE SE SW. In the Blender axes east is -X and north is -Z; this order faces up.
    public static readonly Vector2[] TileUv = { new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0), new Vector2(0, 0) };
    public static readonly int[] TileTriangles = { 0, 1, 2, 0, 2, 3 };

    // ------------------------------ panel ------------------------------

    void OnGUI()
    {
        if (!PlayerSession.LoggedIn) { panelOnScreen = default; return; }
        if (titleStyle == null)
        {
            titleStyle = new GUIStyle(GUI.skin.label) { fontSize = 22, fontStyle = FontStyle.Bold };
            textStyle = new GUIStyle(GUI.skin.label) { fontSize = 17, wordWrap = true };
            buttonStyle = new GUIStyle(GUI.skin.button) { fontSize = 17 };
            activeStyle = new GUIStyle(buttonStyle) { fontStyle = FontStyle.Bold };
            activeStyle.normal.textColor = activeStyle.hover.textColor = new Color(1f, 0.85f, 0.3f);
        }
        float s = Mathf.Max(Screen.height / 1080f, 0.62f);           // like LoginScreen, but readable in a small window
        GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(s, s, 1));
        float w = Mathf.Min(900f, Screen.width / s - 20f), h = 196f;
        var p = new Rect((Screen.width / s - w) / 2f, Screen.height / s - h - 16f, w, h);
        panelOnScreen = new Rect(p.x * s, p.y * s, p.width * s, p.height * s);

        GUI.color = new Color(0, 0, 0, 0.72f);
        GUI.DrawTexture(p, Texture2D.whiteTexture);
        GUI.color = Color.white;

        bool today = shown == steps.Length; covered = (h + 24f) * s / Screen.height;
        GUI.Label(new Rect(p.x + 14, p.y + 6, w - 220, 32), today ? "Campus today" : shown == Future ? "Future campus (idea)" : "Campus on " + steps[shown].date, titleStyle);
        GUI.Label(new Rect(p.x + 14, p.y + 46, w - 28, 62), today ? "Move the slider to see how the campus was built." : Text(), textStyle);

        if (orbit == null) orbit = FindAnyObjectByType<OrbitCamera>();
        if (orbit != null && GUI.Button(new Rect(p.x + w - 196, p.y + 8, 184, 36), orbit.FromAbove ? "Back to walking" : "View from above", buttonStyle))
        {
            if (orbit.FromAbove) orbit.BackToCharacter(); else orbit.ShowFromAbove(CampusArea(), covered);
        }

        int next = Mathf.RoundToInt(GUI.HorizontalSlider(new Rect(p.x + 20, p.y + 112, w - 40, 24), shown, 0, Future));
        float cell = (w - 20f) / (Future + 1);
        for (int i = 0; i <= Future; i++)
            if (GUI.Button(new Rect(p.x + 10 + i * cell + 2, p.y + 142, cell - 4, 44),
                           i == steps.Length ? "Today" : i == Future ? "Future" : steps[i].label, i == shown ? activeStyle : buttonStyle)) next = i;
        if (next != shown) Show(next);
    }

    /// All six buildings with 25 m around them.
    Bounds CampusArea()
    {
        if (shown == Future) { var all = new Bounds(CampusLook.Place(-215f, -185f, 0), Vector3.zero); all.Encapsulate(CampusLook.Place(300f, 235f, 0)); return all; }
        Bounds b = default;
        bool first = true;
        foreach (var m in models.Values)
        {
            var r = m.GetComponent<Renderer>().bounds;
            if (first) { b = r; first = false; } else b.Encapsulate(r);
        }
        b.Expand(new Vector3(50f, 0f, 50f));
        b.center = new Vector3(b.center.x, 0f, b.center.z);
        return b;
    }

    string Text()
    {
        if (shown == Future) return "An idea based on a master plan picture, not an official plan. Places and sizes of new buildings are a guess. The red hill is levelled.";
        var s = steps[shown];
        string t = s.text;
        if (Array.Exists(s.buildings, b => b.state != "roof")) t += " Height of unfinished buildings is an estimate.";
        if (pictures.TryGetValue(shown, out var pic))
        {
            if (pic.waiting > 0) t += " Loading the satellite picture...";
            else if (pic.failed > 0) t += " Part of the old picture did not load; check the internet.";
        }
        return t;
    }
}
