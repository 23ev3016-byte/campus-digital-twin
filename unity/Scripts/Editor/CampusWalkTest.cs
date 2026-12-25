// CampusWalkTest.cs - can the player walk through things? Runs the real game (Play mode) and asks the NavMesh.
//   Unity.exe -batchmode -projectPath D:/UnityProjects/CampusTwin -executeMethod CampusWalkTest.Run -logFile <file>
// The log has one "WALK PASS/FAIL" line for every place and "WALK RESULT" at the end.

using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;

public static class CampusWalkTest
{
    static int frames, step;
    static bool ok = true;

    public static void Run()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
        SessionState.SetBool("CampusWalkTest", true);
        AfterReload();                                              // this project enters Play mode without a script reload
        EditorApplication.EnterPlaymode();
    }

    [InitializeOnLoadMethod]
    static void AfterReload() { if (Application.isBatchMode && SessionState.GetBool("CampusWalkTest", false)) { EditorApplication.update -= Tick; EditorApplication.update += Tick; } }

    static void Tick()
    {
        if (!EditorApplication.isPlaying || ++frames < 60) return;
        frames = 0; step++;
        try
        {
            if (step == 1) { Touch("today"); Today(); }
            if (step == 2) { Old(); CampusLook.ShowToday(true); }
            if (step == 3) { Test("Today again: Gymkhana stops the player", !Reach(-104.5f, -56f)); CampusLook.ShowTime(false, true); }
            if (step == 4) { Touch("future"); Future(); }
        }
        catch (System.Exception e) { Debug.LogException(e); ok = false; step = 4; }
        if (step < 4) return;
        EditorApplication.update -= Tick; SessionState.EraseBool("CampusWalkTest");
        Debug.Log("WALK RESULT " + (ok ? "OK" : "FAILED")); EditorApplication.Exit(ok ? 0 : 1);
    }

    static void Test(string name, bool good) { ok &= good; Debug.Log("WALK " + (good ? "PASS " : "FAIL ") + name); }

    static Vector3 Spawn => Object.FindAnyObjectByType<CampusNetwork>(FindObjectsInactive.Include).spawnPoint;

    static bool Near(Vector3 p, float r, out Vector3 at)
    {
        bool found = NavMesh.SamplePosition(new Vector3(p.x, 0.1f, p.z), out var h, r, NavMesh.AllAreas); at = h.position;
        return found && new Vector2(at.x - p.x, at.z - p.z).magnitude <= r;
    }

    /// Is there a complete way from the start of the game to this place?
    static bool Reach(Vector3 to, float r = 0.4f)
    {
        var path = new NavMeshPath();
        return NavMesh.SamplePosition(Spawn, out var s, 20f, NavMesh.AllAreas) && Near(to, r, out var t)
            && NavMesh.CalculatePath(s.position, t, NavMesh.AllAreas, path) && path.status == NavMeshPathStatus.PathComplete;
    }
    static bool Reach(float e, float n) => Reach(CampusLook.Place(e, n, 0));

    static bool Line(float e0, float n0, float e1, float n1)
        => Near(CampusLook.Place(e0, n0, 0), 1.5f, out var a) && Near(CampusLook.Place(e1, n1, 0), 1.5f, out var b) && !NavMesh.Raycast(a, b, out _, NavMesh.AllAreas);

    static void Today()
    {
        var stops = Object.FindObjectsByType<NavMeshObstacle>(FindObjectsSortMode.None); int open = 0;
        foreach (var o in stops) if (Near(o.transform.position, 0.25f, out _)) { open++; if (open < 6) Debug.Log("WALK open stop at " + o.transform.position + " size " + o.size); }
        Test("nobody can stand in the " + stops.Length + " stops (open: " + open + ")", stops.Length > 50 && open == 0);
        foreach (var m in CampusYears.FindModels())
        {
            var b = m.Value.GetComponent<Renderer>().bounds; Test("building stops the player: " + m.Key, !Reach(new Vector3(b.center.x, 0, b.center.z)));
        }
        foreach (var (name, e, n) in new[] { ("Gymkhana", -104.5f, -56f), ("shed at the cricket net", -218f, 18f), ("new building", 60f, -37f), ("frame near the gate", 272f, 25f), ("water tank", 11.5f, -114.5f), ("red hill, middle", 230f, -70f), ("red hill, west", 160f, -80f), ("red hill, south side", 200f, -160f), ("red hill, corner", 284f, -14f) })
            Test("stops the player: " + name, !Reach(e, n));
        Test("no way through the blue fence", !Line(100f, -5f, 100f, -22f));
        Test("no way through the Girls Hostel wall (east)", !Line(-8f, 40f, -17f, 40f));
        Test("no way through the north wall", !Line(0f, 234f, 0f, 246f));
        Test("no way through the court net (west)", !Line(-208f, 18f, -199f, 18f));
        Test("no way through the black gates", !Reach(297f, 91.5f));
        foreach (var (name, e, n) in new[] { ("tennis south", -129f, 8f), ("tennis north", -129f, 29f), ("volleyball 1", -144.5f, 18f), ("volleyball 2", -158.5f, 18f), ("basketball", -175f, 17f), ("cricket net", -195.5f, 25f),
            ("Girls Hostel yard north", -44f, 47f), ("Girls Hostel yard south", -44f, 6f), ("parking", 26f, 180f), ("roundabout road", 215f, 60f), ("inside the main gate", 283f, 81.5f), ("outside the main gate", 312f, 101.5f), ("behind Hostel A", -120f, -30f), ("foot of the red hill, north", 262f, 4f), ("foot of the red hill, west", 122f, -60f) })
            Test("can go to: " + name, Reach(CampusLook.Place(e, n, 0), 2f));
        int stuck = 0;
        for (int i = 0; i < 200; i++)                               // every start place must lead to the road and to the gate
        {
            var r = Random.insideUnitCircle * 6f; var path = new NavMeshPath();
            if (!NavMesh.SamplePosition(Spawn + new Vector3(r.x, 0, r.y), out var a, 20f, NavMesh.AllAreas) || !Near(CampusLook.Place(215f, 60f, 0), 2f, out var t)
                || !NavMesh.CalculatePath(a.position, t, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete) stuck++;
        }
        Test("start places that are stuck: " + stuck + " of 200", stuck == 0);
        CampusLook.ShowToday(false);
    }

    /// Walks a 0.5 m grid over the campus: wherever the player can stand, his body (0.25 to 1.8 m high, 0.5 m wide) must not touch anything solid.
    static void Touch(string when)
    {
        var skip = new[] { "Grass", "LeavesA", "LeavesB", "Palm", "Glow", "SoilPatch", "HillTop", "Land", "Lawn", "Water" };
        var made = new System.Collections.Generic.List<GameObject>(); const int layer = 31;
        foreach (var f in Object.FindObjectsByType<MeshFilter>(FindObjectsSortMode.None))
        {
            var r = f.GetComponent<MeshRenderer>();
            if (r == null || !r.enabled || r.forceRenderingOff || f.sharedMesh == null || f.name == "Ground" || f.name.EndsWith("_road") || System.Array.IndexOf(skip, f.name) >= 0 || f.GetComponentInParent<UnityEngine.AI.NavMeshAgent>() != null) continue;
            if (f.transform.parent != null && f.transform.parent.name == "Bird") continue;
            if (f.GetComponentInParent<CampusSpawner>() != null && r.bounds.size.y > 2.5f) continue;                             // crown of a measured tree
            var go = new GameObject(f.transform.parent != null ? f.transform.parent.name + " / " + f.name : f.name) { layer = layer };
            go.transform.SetPositionAndRotation(f.transform.position, f.transform.rotation); go.transform.localScale = f.transform.lossyScale; go.AddComponent<MeshCollider>().sharedMesh = f.sharedMesh; made.Add(go);
        }
        Physics.SyncTransforms();
        int stand = 0, bad = 0; var seen = new System.Collections.Generic.HashSet<Vector2Int>(); var by = new System.Collections.Generic.Dictionary<string, string>();
        for (float e = -238f; e < 299f; e += 0.5f)
            for (float n = -192f; n < 240f; n += 0.5f)
            {
                var p = CampusLook.Place(e, n, 0.1f);
                if (!NavMesh.SamplePosition(p, out var h, 0.15f, NavMesh.AllAreas) || Mathf.Abs(h.position.x - p.x) > 0.02f || Mathf.Abs(h.position.z - p.z) > 0.02f) continue;
                stand++;
                var hits = Physics.OverlapCapsule(new Vector3(p.x, 0.5f, p.z), new Vector3(p.x, 1.55f, p.z), 0.25f, 1 << layer);
                if (hits.Length == 0) continue;
                var cell = new Vector2Int(Mathf.FloorToInt(e / 2f), Mathf.FloorToInt(n / 2f)); if (!seen.Add(cell)) continue;
                if (!Reach(e, n)) continue;                                  // inside a closed building
                bad++; by.TryGetValue(hits[0].name, out var list); if ((list ?? "").Length < 90) by[hits[0].name] = list + " (" + e + "," + n + ")";
            }
        foreach (var go in made) Object.DestroyImmediate(go);
        foreach (var k in by) Debug.Log("WALK touches, " + when + ": " + k.Key + k.Value);
        Test(when + ": body touches nothing solid (" + stand + " places, " + made.Count + " meshes, touching " + bad + ")", bad == 0 && stand > 100000);
    }

    static int Open()
    {
        int open = 0; foreach (var o in Object.FindObjectsByType<NavMeshObstacle>(FindObjectsSortMode.None)) if (Near(o.transform.position, 0.25f, out _)) { open++; if (open < 6) Debug.Log("WALK open stop at " + (o.transform.position - CampusLook.Place(0, 0, 0)) + " size " + o.size); }
        return open;
    }

    static void Future()
    {
        int open = Open(); Test("future: nobody can stand in the stops (open: " + open + ")", open == 0);
        foreach (var (name, e, n) in new[] { ("Guest House", 272f, 24f), ("Auditorium 1", 282f, -82f), ("Auditorium 2", 80f, -105f), ("new hostel", 59f, -37f), ("Boys Hostel C", -181f, -29f), ("Dispensary", -51f, 80f),
            ("faculty house", 54.5f, 162f), ("staff house", 200f, 154f), ("fountain", 227f, 53f), ("pond", -20f, 195f), ("Tech Park", 171f, -58f) })
            Test("future: stops the player: " + name, !Reach(e, n));
        foreach (var (name, e, n) in new[] { ("where the blue fence was", 100f, -17f), ("through the arch of the new gate", 312f, 101.5f), ("faculty housing lane", 110f, 171f), ("staff housing", 200f, 162f), ("dispensary door", -51f, 68f),
            ("solar tree park", 143f, 57f), ("Guest House door", 272f, 42f), ("basketball", -175f, 17f), ("Auditorium 2 door", 80f, -80f), ("Boys Hostel C door", -181f, -14f), ("roundabout road", 215f, 65f), ("Tech Park, where the hill was", 215f, -50f), ("Tech Park road", 150f, -75f), ("Auditorium 1 door", 260f, -76f) })
            Test("future: can go to: " + name, Reach(CampusLook.Place(e, n, 0), 2f));
        bool Free() { var path = new NavMeshPath(); return Near(CampusLook.Place(288f, 85.3f, 0), 1.5f, out var a) && Near(CampusLook.Place(299f, 92.9f, 0), 0.6f, out var b) && !Hit(a, b); }
        bool Hit(Vector3 a, Vector3 b) { bool hit = NavMesh.Raycast(a, b, out var h, NavMesh.AllAreas); if (hit) Debug.Log("WALK stopped at (minus east, minus north) " + (h.position - CampusLook.Place(0, 0, 0)) + " from " + (a - CampusLook.Place(0, 0, 0)) + " to " + (b - CampusLook.Place(0, 0, 0))); return hit; }
        Test("future: straight way through the arch", Free());
    }

    static void Old()
    {
        Test("old date: way is free where the Gymkhana will be", Reach(-104.5f, -56f));
        Test("old date: way is free where the new building will be", Reach(60f, -37f));
        Test("old date: way is free where the red hill is", Reach(230f, -70f));
    }
}
