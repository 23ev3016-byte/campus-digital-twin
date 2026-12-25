// CampusLook.cs - makes the campus look real. Starts by itself in a scene with a CampusSpawner.
//   Buildings: balconies, railings, windows, courtyard, parapets and roof tanks around the plain boxes of campus.fbx
//              (CampusPhotos.cs: as in the photos of 25 December 2026; sizes from OpenStreetMap).
//   Around it: trees and grass where the satellite is green, street lights, sky with clouds, haze.
//   Mood:      Day / Sunset / Night.   Film: a camera flight over the campus (also behind the login screen).
// Exact windows, doors, tanks and lamp positions are a likeness, not a survey.
// Materials: Assets/Resources/Look, made by the menu Campus > 3. Pictures: look_tools/make_look_assets.py

using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

public partial class CampusLook : MonoBehaviour
{
    public enum Mood { Day, Sunset, Night }
    public static bool Filming { get; private set; }

    const float Floor = 3f;
    static readonly Vector3 Centre = new Vector3(-3674.1f, 0f, -1682.6f);      // middle of the satellite picture

    static CampusLook me;
    readonly Dictionary<string, GameObject> details = new Dictionary<string, GameObject>();
    readonly Dictionary<string, Renderer> originals = new Dictionary<string, Renderer>();
    readonly Dictionary<string, Material> mats = new Dictionary<string, Material>();
    GameObject nature, glows, birds;
    Light sun;
    Camera cam;
    OrbitCamera orbit;
    Mood mood;
    float filmTime;
    bool filmWanted = true;
    static Rect uiRect;
    GUIStyle button, label;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Begin()
    {
        Filming = false; uiRect = default; me = null;
        if (FindAnyObjectByType<CampusSpawner>() != null) new GameObject("CampusLook").AddComponent<CampusLook>();
    }

    void Start()
    {
#if !UNITY_EDITOR
        // Phones keep the light settings; computers get the full sharpness.
        if (!Application.isMobilePlatform && GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)
        { urp.renderScale = 1f; urp.msaaSampleCount = 4; }
#endif
        Build(Application.isMobilePlatform ? 0.5f : 1f);
        SetMood(Mood.Day);
    }

    void OnDestroy() { if (me == this) { me = null; Filming = false; } }

    // ------------------------------ called by the other scripts ------------------------------

    /// Year slider: today's trees and lamps are hidden for an old date.
    public static void ShowToday(bool today)
    {
        ShowTime(today, false);
    }

    /// Year slider: a building is finished (show the detailed one) or not.
    public static void ShowBuilding(string name, bool finished)
    {
        if (me == null || !me.details.TryGetValue(name, out var d)) return;
        d.SetActive(finished);
        if (me.originals.TryGetValue(name, out var r) && r != null) r.forceRenderingOff = true;
    }

    /// Is this screen point (y from the bottom) on a button, or is the film running? Then a click must not walk.
    public static bool OverUi(Vector2 p) => Filming || uiRect.Contains(new Vector2(p.x, Screen.height - p.y));

    // ------------------------------ build ------------------------------

    public void Build(float amount)
    {
        me = this;
        cam = Camera.main;
        if (cam != null) { cam.farClipPlane = 3000f; orbit = cam.GetComponent<OrbitCamera>(); }
        foreach (var l in FindObjectsByType<Light>(FindObjectsInactive.Exclude)) if (l.type == LightType.Directional) sun = l;
        foreach (var m in Resources.LoadAll<Material>("Look")) mats[m.name] = new Material(m) { name = m.name };
        if (mats.Count == 0) { Debug.LogError("CampusLook: no materials. Unity menu: Campus > 3. Make look materials"); enabled = false; return; }

        // Corners in metres (east, north) from the scene origin, as in campus.blend.
        Add("Academic Block", PhotoAcademic, 3, 3740.2f, 1747.1f, 3796.6f, 1746.1f, 3797.7f, 1805.9f, 3741.3f, 1806.9f);
        Add("Boys Hostel A", (g, c, f) => PhotoHostel(g, c, f, 'A'), 4, 3570.5f, 1644.5f, 3571.8f, 1713.5f, 3556.9f, 1713.7f, 3555.7f, 1644.7f);
        Add("Boys Hostel B", (g, c, f) => PhotoHostel(g, c, f, 'B'), 5, 3591.8f, 1613.8f, 3661.1f, 1612.5f, 3661.5f, 1633.0f, 3592.2f, 1634.3f);
        Add("Girls Hostel", (g, c, f) => PhotoHostel(g, c, f, 'G'), 3, 3600.4f, 1707.8f, 3660.2f, 1706.8f, 3660.5f, 1723.0f, 3600.7f, 1724.0f);
        Add("Mess", PhotoMess, 1, 3636.8f, 1653.9f, 3659.5f, 1653.5f, 3659.9f, 1672.6f, 3637.1f, 1673.1f);
        Add("Canteen", PhotoCanteen, 1, 3675.0f, 1658.7f, 3693.9f, 1658.6f, 3693.9f, 1671.9f, 3675.1f, 1672.3f);
        BuildNow();
        BuildNature(amount);
    }

    void Add(string name, Action<Geo, Vector3[], int> make, int floors, float x0, float y0, float x1, float y1,
             float x2, float y2, float x3, float y3)
    {
        var geo = new Geo(); stops.Clear();
        make(geo, new[] { P(x0, y0), P(x1, y1), P(x2, y2), P(x3, y3) }, floors);
        details[name] = geo.ToObjects(name + " details", transform, mats); PutStops(details[name]);
        if (CampusYears.FindModels().TryGetValue(name, out var box))
        {
            originals[name] = box.GetComponent<Renderer>();
            originals[name].forceRenderingOff = true;
        }
    }

    static Vector3 P(float east, float north) => new Vector3(-east, 0f, -north);
    public static Vector3 Place(float east, float north, float h) => FromCentre(east, north, h);
    static Vector3 FromCentre(float east, float north, float h) => Centre + new Vector3(-east, h, -north);

    // ------------------------------ walls: a = along the wall, y = up, z = out of the wall ------------------------------

    struct Wall
    {
        public Vector3 o, d, n; public float L;
        public Wall(Vector3 a, Vector3 b, Vector3 inside)
        {
            o = a; d = (b - a).normalized; L = (b - a).magnitude;
            n = new Vector3(d.z, 0, -d.x);
            if (Vector3.Dot(n, inside - a) > 0) n = -n;
        }
        public Vector3 At(float a, float y, float z) => o + d * a + Vector3.up * y + n * z;
    }

    static Wall[] Walls(Vector3[] c)
    {
        var mid = (c[0] + c[1] + c[2] + c[3]) / 4f;
        var w = new Wall[4];
        for (int i = 0; i < 4; i++) w[i] = new Wall(c[i], c[(i + 1) % 4], mid);
        return w;
    }

    static void Parapet(Geo g, Wall w, float h, string mat)
    {
        g.Box(mat, w, 0, w.L, h, h + 0.95f, -0.2f, 0);
        g.Box("White", w, -0.06f, w.L + 0.06f, h + 0.95f, h + 1.05f, -0.27f, 0.07f);
    }

    static void Tank(Geo g, Vector3 at)
    {
        g.Tube("Concrete", at, 1.05f, 0.35f);
        g.Tube("Tank", at + Vector3.up * 0.35f, 0.9f, 1.45f);
        g.Tube("Tank", at + Vector3.up * 1.8f, 0.35f, 0.18f);
    }

    /// Window with frame, centre bar(s) and a sunshade.
    static void Window(Geo g, Wall w, float mid, float sill, float width, float height, float z, string frame, int panes, System.Random rnd, bool shade)
    {
        float a0 = mid - width / 2f, a1 = mid + width / 2f, t = 0.07f;
        g.Box(rnd.NextDouble() < 0.45 ? "GlassLit" : "Glass", w, a0, a1, sill, sill + height, z - 0.05f, z + 0.02f);
        g.Box(frame, w, a0 - t, a1 + t, sill - t, sill, z, z + 0.09f);
        g.Box(frame, w, a0 - t, a1 + t, sill + height, sill + height + t, z, z + 0.09f);
        for (int i = 0; i <= panes; i++)
        {
            float a = Mathf.Lerp(a0 - t / 2f, a1 + t / 2f, i / (float)panes);
            g.Box(frame, w, a - t / 2f, a + t / 2f, sill, sill + height, z, z + 0.08f);
        }
        if (shade) g.Box("White", w, a0 - 0.25f, a1 + 0.25f, sill + height + 0.18f, sill + height + 0.27f, z, z + 0.6f);
    }

    /// Open balconies on every floor: back wall with door and window, pillars, slabs, railings.
    static void Balconies(Geo g, Wall w, float from, float to, int floors, float bay, float deep, string wall, System.Random rnd, bool clothes)
    {
        float h = floors * Floor;
        g.Face(wall, w, from, to, 0, h, -deep);
        int n = Mathf.Max(1, Mathf.RoundToInt((to - from) / bay));
        float b = (to - from) / n;
        for (int i = 0; i <= n; i++) g.Box("White", w, from + i * b - 0.13f, from + i * b + 0.13f, 0, h, -0.3f, 0);
        g.Box("Concrete", w, from, to, 0, 0.18f, -deep, 0.1f);
        for (int f = 0; f < floors; f++)
        {
            float y = f * Floor + (f == 0 ? 0.18f : 0f);
            g.Box("White", w, from, to, (f + 1) * Floor - 0.24f, (f + 1) * Floor, -deep, 0.12f);
            if (f > 0)
            {
                g.Box("Metal", w, from, to, y + 1.0f, y + 1.06f, -0.12f, -0.05f);
                g.Box("Metal", w, from, to, y + 0.12f, y + 0.16f, -0.11f, -0.06f);
            }
            for (int i = 0; i < n; i++)
            {
                float a = from + i * b;
                g.Box("Door", w, a + 0.3f, a + 1.1f, y, y + 2.05f, -deep, -deep + 0.05f);
                Window(g, w, a + (1.25f + b - 0.25f) / 2f, y + 0.95f, b - 1.65f, 1.1f, -deep, "White", b > 2.6f ? 2 : 1, rnd, false);
                if (f == 0) continue;
                int bars = Mathf.RoundToInt((b - 0.26f) / 0.24f);
                for (int k = 1; k < bars; k++) g.Bar("Bars", w, a + 0.13f + k * (b - 0.26f) / bars, y + 0.16f, y + 1.0f, -0.085f, 0.022f);
                if (clothes && rnd.NextDouble() < 0.14)
                {
                    float at = a + 0.35f + (float)rnd.NextDouble() * (b - 1.3f), len = 0.45f + (float)rnd.NextDouble() * 0.35f;
                    g.Box(rnd.Next(2) == 0 ? "ClothRed" : "ClothBlue", w, at, at + 0.55f, y + 1.08f - len, y + 1.08f, -0.05f, -0.02f);
                }
            }
        }
    }

    // ------------------------------ trees, grass, lamps, land, birds ------------------------------

    void BuildNature(float amount)
    {
        nature = new GameObject("Nature"); nature.transform.SetParent(transform, false);
        glows = new GameObject("Lamp light"); glows.transform.SetParent(transform, false);
        var land = new Geo();
        const float R = 3000f;
        land.Quad("Land", Centre + new Vector3(-R, -0.5f, -R), Centre + new Vector3(R, -0.5f, -R), Centre + new Vector3(R, -0.5f, R), Centre + new Vector3(-R, -0.5f, R), Vector3.up);
        land.ToObjects("Far land", transform, mats);

        // The satellite shows the campus roads in light concrete; the highway stays dark asphalt.
        foreach (var r in FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude))
            if (r.name.StartsWith("14240") && r.name.EndsWith("_road") && mats.TryGetValue("Road", out var road)) r.sharedMaterial = road;

        var rnd = new System.Random(11);
        float R01() => (float)rnd.NextDouble();
        var file = Resources.Load<TextAsset>("Look/plants");
        var grass = new Dictionary<Vector2Int, Geo>(); var trees = new Dictionary<Vector2Int, Geo>();
        stops.Clear(); levelled.Clear(); var goneStops = new List<(Vector3, Vector3, Vector3)>();
        var goneGrass = new Dictionary<Vector2Int, Geo>(); var goneTrees = new Dictionary<Vector2Int, Geo>();
        Geo Cell(Dictionary<Vector2Int, Geo> d, Vector3 p, float size)
        {
            var k = new Vector2Int(Mathf.FloorToInt(p.x / size), Mathf.FloorToInt(p.z / size));
            return d.TryGetValue(k, out var g) ? g : d[k] = new Geo();
        }
        var lamps = new Geo(); var light = new Geo();
        foreach (var line in file == null ? new string[0] : file.text.Split('\n'))
        {
            var s = line.Trim().Split(' ');
            if (s.Length < 3) continue;
            float F(int i) => float.Parse(s[i], CultureInfo.InvariantCulture);
            if (IsClear(F(1), F(2))) continue;
            bool onHill = HillHeight(F(1), F(2)) > 0f, built = FutureBuilt(F(1), F(2));
            bool gone = s[0] != "L" && (built || onHill);                       // a future building stands here, or the hill is levelled
            if (onHill && !built && s[0] != "L") levelled.Add((s[0] == "T", F(1), F(2)));
            Vector3 at = FromCentre(F(1), F(2), s[0] == "L" ? 0f : HillHeight(F(1), F(2)));      // trees and grass stand on the red hill
            if (s[0] == "T")
            {
                if (R01() > amount) continue;
                (gone ? goneStops : stops).Add((at + Vector3.up * (1f - at.y), Vector3.forward, new Vector3(0.35f, 4f, 0.35f)));
                Cell(gone ? goneTrees : trees, at, 100f).Tree(at, 4.5f + R01() * 4.5f, rnd);
            }
            else if (s[0] == "G")
            {
                if (R01() > amount) continue;
                var g = Cell(gone ? goneGrass : grass, at, 50f);
                for (int i = 0; i < 4; i++)
                    g.Tuft("Grass", at + new Vector3(R01() * 2.4f - 1.2f, 0, R01() * 2.4f - 1.2f), 0.9f + R01() * 0.6f, 0.25f + R01() * 0.35f, R01() * 180f);
            }
            else if (s[0] == "L")
            {
                float a = F(3) * Mathf.Deg2Rad;
                var road = new Vector3(-Mathf.Sin(a), 0, -Mathf.Cos(a)); Stop(at, 0.5f);
                var w = new Wall { o = at, d = Vector3.Cross(Vector3.up, road), n = road, L = 1f };
                lamps.Box("Concrete", w, -0.25f, 0.25f, 0, 0.3f, -0.25f, 0.25f);
                lamps.Tube("Metal", at, 0.085f, 6.4f); lamps.Tube("Metal", at + Vector3.up * 6.4f, 0.06f, 1.6f);
                for (int k = 0; k < 3; k++)
                {
                    lamps.Box("Metal", w, -0.035f, 0.035f, 7.62f + k * 0.13f, 7.76f + k * 0.13f, k * 0.6f, (k + 1) * 0.6f);
                    if (k < 2) lamps.Box("Metal", w, -0.02f, 0.02f, 7.0f + k * 0.3f, 7.28f + k * 0.3f, k * 0.35f, (k + 1) * 0.35f + 0.05f);
                }
                lamps.Box("Tank", w, -0.13f, 0.13f, 7.92f, 8.02f, 1.7f, 2.4f);
                lamps.Box("Lamp", w, -0.1f, 0.1f, 7.88f, 7.92f, 1.75f, 2.35f);
                var spot = at + road * 2.2f + Vector3.up * 0.16f;
                Vector3 x = w.d * 9f, z = road * 7.5f;
                light.Quad01("Glow", spot - x - z, spot + x - z, spot + x + z, spot - x + z, Vector3.up);
            }
        }
        foreach (var g in grass) g.Value.ToObjects("Grass", nature.transform, mats, false);
        foreach (var g in trees) g.Value.ToObjects("Trees", nature.transform, mats);
        foreach (var g in goneGrass) g.Value.ToObjects("Grass", now.transform, mats, false);
        foreach (var g in goneTrees) g.Value.ToObjects("Trees", now.transform, mats);
        lamps.ToObjects("Street lights", nature.transform, mats);
        light.ToObjects("Pools of light", glows.transform, mats, false);

        PutStops(nature); stops.AddRange(goneStops); PutStops(now);

        birds = new GameObject("Birds"); birds.transform.SetParent(transform, false);
        for (int i = 0; i < 14; i++)
        {
            var b = new Geo();
            b.Tri("Tank", new Vector3(0, 0, 0.25f), new Vector3(0, 0, -0.2f), new Vector3(0.75f, 0, -0.1f));
            b.Tri("Tank", new Vector3(0, 0, 0.25f), new Vector3(-0.75f, 0, -0.1f), new Vector3(0, 0, -0.2f));
            b.ToObjects("Bird", birds.transform, mats, false);
        }
    }

    // ------------------------------ day, sunset, night ------------------------------

    public void SetMood(Mood m)
    {
        mood = m;
        int i = (int)m;
        // Azimuth (from +Z towards +X) and height of the sun: the same numbers as in make_look_assets.py.
        float az = new[] { 40f, 80f, 40f }[i] * Mathf.Deg2Rad, el = new[] { 48f, 9f, 40f }[i] * Mathf.Deg2Rad;
        if (sun != null)
        {
            sun.transform.rotation = Quaternion.LookRotation(-new Vector3(Mathf.Cos(el) * Mathf.Sin(az), Mathf.Sin(el), Mathf.Cos(el) * Mathf.Cos(az)));
            sun.color = new[] { new Color(1f, 0.955f, 0.87f), new Color(1f, 0.70f, 0.45f), new Color(0.60f, 0.72f, 1f) }[i];
            sun.intensity = new[] { 1.75f, 2.0f, 0.9f }[i];
            sun.shadowStrength = new[] { 0.9f, 0.8f, 0.7f }[i];
        }
        if (mats.TryGetValue("Sky" + m, out var sky)) RenderSettings.skybox = sky;
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new[] { new Color(0.72f, 0.80f, 0.92f), new Color(0.66f, 0.60f, 0.74f), new Color(0.36f, 0.44f, 0.70f) }[i];
        RenderSettings.ambientEquatorColor = new[] { new Color(0.92f, 0.91f, 0.88f), new Color(0.74f, 0.60f, 0.55f), new Color(0.32f, 0.36f, 0.52f) }[i];
        RenderSettings.ambientGroundColor = new[] { new Color(0.55f, 0.48f, 0.40f), new Color(0.40f, 0.31f, 0.28f), new Color(0.12f, 0.12f, 0.16f) }[i];
        RenderSettings.reflectionIntensity = new[] { 0.9f, 0.6f, 0.06f }[i];
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.ExponentialSquared;
        RenderSettings.fogDensity = 0.0011f;
        RenderSettings.fogColor = new[] { new Color(0.76f, 0.82f, 0.87f), new Color(0.92f, 0.62f, 0.42f), new Color(0.05f, 0.065f, 0.12f) }[i];
        Glow("GlassLit", new[] { Color.black, new Color(1.0f, 0.62f, 0.25f) * 0.9f, new Color(1.0f, 0.70f, 0.34f) * 1.7f }[i]);
        Glow("Lamp", new[] { Color.black, new Color(1f, 0.8f, 0.5f) * 2f, new Color(1f, 0.82f, 0.55f) * 6f }[i]);
        Glow("Led", new[] { new Color(0.05f, 0.16f, 0.30f), new Color(0.10f, 0.42f, 1f), new Color(0.06f, 0.36f, 1f) * 1.7f }[i]);
        if (glows != null) glows.SetActive(m == Mood.Night && (nature == null || nature.activeSelf));
        if (birds != null) birds.SetActive(m != Mood.Night);
    }

    void Glow(string mat, Color c) { if (mats.TryGetValue(mat, out var m)) m.SetColor("_EmissionColor", c); }

    // ------------------------------ film ------------------------------

    // Camera (east, north, height) and the point it looks at, in metres from the middle of the campus.
    static readonly float[,] Shots =
    {
        { 265, 10, 62,   90, 80, 0 }, { 188, 62, 15,   100, 90, 5 }, { 122, 172, 15,   95, 112, 5 }, { 24, 152, 27,   95, 95, 4 },
        { 4, 72, 13,   -44, 33, 7 }, { -6, 10, 10,   -47, -55, 8 }, { -72, -18, 12,   -52, -59, 8 }, { -165, -62, 30,   -108, -5, 8 },
        { -130, 85, 46,   -44, 10, 4 }, { 30, -135, 78,   0, 20, 0 },
    };
    const float ShotSeconds = 8f;

    static Vector3 Spline(float t, int part)
    {
        int n = Shots.GetLength(0), i = Mathf.FloorToInt(t); float u = t - i;
        Vector3 K(int k) { k = ((k % n) + n) % n; return FromCentre(Shots[k, part], Shots[k, part + 1], Shots[k, part + 2]); }
        Vector3 a = K(i - 1), b = K(i), c = K(i + 1), d = K(i + 2);
        return 0.5f * (2f * b + (c - a) * u + (2f * a - 5f * b + 4f * c - d) * u * u + (3f * b - a - 3f * c + d) * u * u * u);
    }

    public static void FilmPose(float seconds, out Vector3 at, out Quaternion turn)
    {
        float t = seconds / ShotSeconds;
        at = Spline(t, 0);
        turn = Quaternion.LookRotation(Spline(t, 3) - at);
    }

    void LateUpdate()
    {
        if (birds != null && birds.activeSelf) FlyBirds(Time.time);
        RenderSettings.fogDensity = orbit != null && orbit.FromAbove ? 0.0003f : 0.0011f;            // clear view from high up
        bool ready = orbit != null && orbit.target != null;
        if (!PlayerSession.LoggedIn || !ready) filmWanted = true;    // behind the login screen
        else if (wasWaiting) filmWanted = false;                     // my character has arrived
        wasWaiting = !PlayerSession.LoggedIn || !ready;
        Filming = filmWanted && cam != null && (orbit == null || !orbit.FromAbove);
        if (!Filming) return;
        filmTime += Time.deltaTime;
        FilmPose(filmTime, out var at, out var turn);
        cam.transform.SetPositionAndRotation(at, turn);
    }
    bool wasWaiting = true;

    void FlyBirds(float t)
    {
        for (int i = 0; i < birds.transform.childCount; i++)
        {
            var b = birds.transform.GetChild(i);
            float a = t * 0.09f + (i % 7) * 0.05f + (i / 7) * 3f, r = 95f + (i * 37 % 23);
            b.position = FromCentre(20f + Mathf.Cos(a) * r, 30f + Mathf.Sin(a) * r, 34f + (i * 13 % 9) + Mathf.Sin(t * 0.5f + i) * 1.5f);
            b.rotation = Quaternion.LookRotation(new Vector3(Mathf.Sin(a), 0, -Mathf.Cos(a)));
            float flap = Mathf.Sin(t * 7f + i * 2f) * 38f;
            b.GetChild(0).localRotation = Quaternion.Euler(0, 0, flap);
            if (b.childCount > 1) b.GetChild(1).localRotation = Quaternion.Euler(0, 0, -flap);
        }
    }

    // ------------------------------ buttons and names ------------------------------

    static readonly string[] Names = { "Academic Block", "Boys Hostel A", "Boys Hostel B", "Girls Hostel", "Mess", "Canteen" };

    void OnGUI()
    {
        if (!PlayerSession.LoggedIn || orbit == null || orbit.target == null) { uiRect = default; return; }
        if (button == null)
        {
            button = new GUIStyle(GUI.skin.button) { fontSize = 18, fontStyle = FontStyle.Bold };
            label = new GUIStyle(GUI.skin.label) { fontSize = 20, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, wordWrap = false };
        }
        float s = Mathf.Max(Screen.height / 1080f, 0.62f), w = Screen.width / s;
        GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(s, s, 1));
        // Narrow phone screen: below the greeting line.
        float y = w < 1100f ? 118f : 20f;
        uiRect = new Rect((w - 350f) * s, y * s, 340f * s, 46f * s);
        if (GUI.Button(new Rect(w - 350, y, 160, 44), Filming ? "Stop film" : "Play film", button))
        {
            filmWanted = !filmWanted;
            if (filmWanted) { if (orbit.FromAbove) orbit.BackToCharacter(); filmTime = 0f; }
        }
        if (GUI.Button(new Rect(w - 180, y, 160, 44), "Time: " + mood, button)) SetMood((Mood)(((int)mood + 1) % 3));
        if (!Filming && !orbit.FromAbove) return;
        bool isFuture = future != null && future.activeSelf;
        var used = new List<Rect>();
        foreach (var n in Names) if (details.TryGetValue(n, out var d) && d.activeSelf) Tag(n, Top(d));
        if (isFuture) foreach (var (n, top) in futureNames) Tag(n, top);

        void Tag(string n, Vector3 top)
        {
            var p = cam.WorldToScreenPoint(top);
            if (p.z < 5f || p.z > (isFuture ? 900f : 420f)) return;
            float wide = label.CalcSize(new GUIContent(n)).x + 6f;
            var r = new Rect(p.x / s - wide / 2f, (Screen.height - p.y) / s - 44, wide, 26);
            for (int i = 0; i < 6 && used.Exists(q => q.Overlaps(r)); i++) r.y -= 14f;      // names do not cover each other
            used.Add(r);
            GUI.color = Color.black; GUI.Label(new Rect(r.x + 1.5f, r.y + 1.5f, r.width, r.height), n, label);
            GUI.color = Color.white; GUI.Label(r, n, label);
        }
    }

    readonly Dictionary<GameObject, Vector3> tops = new Dictionary<GameObject, Vector3>();
    Vector3 Top(GameObject d)
    {
        if (tops.TryGetValue(d, out var v)) return v;
        var r = d.GetComponentsInChildren<Renderer>();
        var b = r[0].bounds; foreach (var x in r) b.Encapsulate(x.bounds);
        return tops[d] = new Vector3(b.center.x, b.max.y + 1f, b.center.z);
    }

    // ------------------------------ mesh maker: one mesh per material ------------------------------

    partial class Geo
    {
        class Part { public readonly List<Vector3> v = new List<Vector3>(), n = new List<Vector3>(); public readonly List<Vector2> uv = new List<Vector2>(); public readonly List<int> t = new List<int>(); }
        readonly Dictionary<string, Part> parts = new Dictionary<string, Part>();
        Vector3? zero;                                              // meshes are kept near 0: the scene is 4 km from the origin

        Part Of(string mat) { if (!parts.TryGetValue(mat, out var p)) parts[mat] = p = new Part(); return p; }

        void Quad(string mat, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n, Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud)
        {
            zero ??= a;
            var p = Of(mat); int k = p.v.Count; var o = zero.Value;
            p.v.Add(a - o); p.v.Add(b - o); p.v.Add(c - o); p.v.Add(d - o);
            for (int i = 0; i < 4; i++) p.n.Add(n);
            p.uv.Add(ua); p.uv.Add(ub); p.uv.Add(uc); p.uv.Add(ud);
            bool ok = Vector3.Dot(Vector3.Cross(b - a, c - a), n) > 0;
            p.t.AddRange(ok ? new[] { k, k + 1, k + 2, k, k + 2, k + 3 } : new[] { k, k + 2, k + 1, k, k + 3, k + 2 });
        }

        static Vector2 G(Vector3 p) => new Vector2(p.x - Centre.x, p.z - Centre.z);

        /// Flat piece on the ground or a roof; the picture is in metres.
        public void Quad(string mat, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n) => Quad(mat, a, b, c, d, n, G(a), G(b), G(c), G(d));
        /// The whole picture once.
        public void Quad01(string mat, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n) =>
            Quad(mat, a, b, c, d, n, Vector2.zero, Vector2.right, Vector2.one, Vector2.up);
        public void Flat(string mat, Vector3[] c, float h)
        {
            var u = Vector3.up * h; Quad(mat, c[0] + u, c[1] + u, c[2] + u, c[3] + u, Vector3.up);
        }

        public void Face(string mat, Wall w, float a0, float a1, float y0, float y1, float z) =>
            Quad(mat, w.At(a0, y0, z), w.At(a1, y0, z), w.At(a1, y1, z), w.At(a0, y1, z), w.n,
                 new Vector2(a0, y0), new Vector2(a1, y0), new Vector2(a1, y1), new Vector2(a0, y1));

        void Sides(string mat, Wall w, float a0, float a1, float y0, float y1, float z0, float z1)
        {
            foreach (float a in new[] { a0, a1 })
                Quad(mat, w.At(a, y0, z0), w.At(a, y0, z1), w.At(a, y1, z1), w.At(a, y1, z0), a == a0 ? -w.d : w.d,
                     new Vector2(z0, y0), new Vector2(z1, y0), new Vector2(z1, y1), new Vector2(z0, y1));
        }

        public void Box(string mat, Wall w, float a0, float a1, float y0, float y1, float z0, float z1)
        {
            Face(mat, w, a0, a1, y0, y1, z1);
            var back = w; back.n = -w.n;
            Face(mat, back, a0, a1, y0, y1, -z0);
            Sides(mat, w, a0, a1, y0, y1, z0, z1);
            foreach (float y in new[] { y0, y1 })
            {
                if (y == y0 && y0 <= 0.01f) continue;               // standing on the ground
                Quad(mat, w.At(a0, y, z0), w.At(a1, y, z0), w.At(a1, y, z1), w.At(a0, y, z1), y == y1 ? Vector3.up : Vector3.down,
                     new Vector2(a0, z0), new Vector2(a1, z0), new Vector2(a1, z1), new Vector2(a0, z1));
            }
        }

        /// Thin railing bar: front, back and sides only.
        public void Bar(string mat, Wall w, float a, float y0, float y1, float z, float size)
        {
            float r = size / 2f;
            Face(mat, w, a - r, a + r, y0, y1, z + r);
            var back = w; back.n = -w.n;
            Face(mat, back, a - r, a + r, y0, y1, -(z - r));
            Sides(mat, w, a - r, a + r, y0, y1, z - r, z + r);
        }

        public void Tube(string mat, Vector3 at, float r, float h)
        {
            zero ??= at;
            var v = new List<Vector3>(); var n = new List<Vector3>(); var t = new List<int>();
            SimpleProps.Prism(14, true, v, n, t);
            var p = Of(mat); int k = p.v.Count;
            for (int i = 0; i < v.Count; i++)
            {
                p.v.Add(at - zero.Value + new Vector3(v[i].x * 2f * r, v[i].y * h, v[i].z * 2f * r)); p.n.Add(n[i]); p.uv.Add(new Vector2(v[i].x, v[i].y));
            }
            foreach (int i in t) p.t.Add(k + i);
        }

        /// Broad round tree: trunk and leaf pictures on a few balls. Normals point out of the crown, so it looks full.
        public void Tree(Vector3 at, float h, System.Random rnd)
        {
            float R() => (float)rnd.NextDouble();
            string leaves = rnd.Next(3) == 0 ? "LeavesB" : "LeavesA";
            Tube("Bark", at, h * 0.022f, h * 0.55f);
            var mid = at + Vector3.up * h * 0.64f;
            int balls = 3 + rnd.Next(2); float turn = R() * 6.28f;
            for (int b = 0; b < balls; b++)
            {
                float a = turn + b * 6.28f / (balls - 1), off = b == 0 ? 0f : h * 0.2f;
                var c = at + new Vector3(Mathf.Cos(a) * off, h * (b == 0 ? 0.74f : 0.52f + R() * 0.14f), Mathf.Sin(a) * off);
                float r = h * (0.17f + R() * 0.05f);
                for (int i = 0; i < 10; i++)
                {
                    float y = 1f - 2f * (i + 0.5f) / 10f, q = Mathf.Sqrt(1f - y * y), t = i * 2.4f + a;
                    var dir = new Vector3(Mathf.Cos(t) * q, y, Mathf.Sin(t) * q);
                    var face = Quaternion.LookRotation(dir + new Vector3(R() - .5f, R() - .5f, R() - .5f) * 0.9f) * Quaternion.Euler(0, 0, R() * 360f);
                    Vector3 p = c + dir * r * 0.72f, x = face * Vector3.right * r * 0.95f, u = face * Vector3.up * r * 0.95f;
                    var n = ((p - mid).normalized + Vector3.up * 0.5f).normalized;
                    Quad(leaves, p - x - u, p + x - u, p + x + u, p - x + u, n, Vector2.zero, Vector2.right, Vector2.one, Vector2.up);
                }
            }
        }

        /// Two crossed pictures of grass. Normals point up, so it is lit like the ground.
        public void Tuft(string mat, Vector3 at, float w, float h, float turn)
        {
            for (int i = 0; i < 2; i++)
            {
                var x = Quaternion.Euler(0, turn + i * 90f, 0) * Vector3.right * (w / 2f); var u = Vector3.up * h;
                Quad(mat, at - x, at + x, at + x + u, at - x + u, Vector3.up, Vector2.zero, Vector2.right, Vector2.one, Vector2.up);
            }
        }

        /// One bird wing, visible from both sides. Every wing is its own object, so it can flap.
        public void Tri(string mat, Vector3 a, Vector3 b, Vector3 c)
        {
            zero = Vector3.zero;
            var p = Of(mat + (parts.Count == 0 ? "" : "|2"));
            foreach (var x in new[] { a, b, c, a, b, c }) { p.v.Add(x); p.n.Add(Vector3.up); p.uv.Add(Vector2.zero); }
            p.t.AddRange(new[] { 0, 1, 2, 3, 5, 4 });
        }

        public GameObject ToObjects(string name, Transform parent, Dictionary<string, Material> mats, bool shadows = true)
        {
            var root = new GameObject(name);
            root.transform.SetParent(parent, false);
            root.transform.position = zero ?? Vector3.zero;
            foreach (var kv in parts)
            {
                string mat = kv.Key.Split('|')[0]; var p = kv.Value;
                if (!mats.TryGetValue(mat, out var m)) { Debug.LogError("CampusLook: material missing: " + mat); continue; }
                var go = new GameObject(mat);
                go.transform.SetParent(root.transform, false);
                var mesh = new Mesh { name = name + " " + mat, indexFormat = p.v.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                mesh.SetVertices(p.v); mesh.SetNormals(p.n); mesh.SetUVs(0, p.uv); mesh.SetTriangles(p.t, 0);
                mesh.UploadMeshData(true);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterial = m;
                r.shadowCastingMode = shadows && mat != "Bars" && mat != "Land" && !mat.StartsWith("Net") ? ShadowCastingMode.On : ShadowCastingMode.Off;
            }
            return root;
        }
    }
}
