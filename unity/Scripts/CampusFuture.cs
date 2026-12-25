// CampusFuture.cs - third part of CampusLook: the "Future" button of the year slider.
// Idea: the picture "Campus Master Plan" that Manas sent on 25 December 2026. It is an artist's picture without scale, so what stands
// where on the real land, and every size, is a GUESS. The texts on the screen say so too.
// Built only when somebody opens "Future" for the first time. East/north are metres from the middle of the satellite picture.

using System;
using System.Collections.Generic;
using UnityEngine;

public partial class CampusLook
{
    GameObject future, shared;                                      // shared: what stands there today and in the future
    static readonly List<(string name, Vector3 top)> futureNames = new List<(string, Vector3)>();

    // Land that gets built on: today's trees and grass there are not shown in the future.
    static readonly float[][] FutureLand =
    {
        new[] { 24f, -52f, 94f, -22f }, new[] { 50f, -128f, 110f, -82f }, new[] { 250f, 8f, 296f, 52f }, new[] { 130f, -132f, 300f, 6f }, new[] { -216f, -42f, -146f, -4f },
        new[] { -68f, 64f, -34f, 92f }, new[] { 48f, 154f, 174f, 206f }, new[] { 178f, 146f, 218f, 194f }, new[] { -50f, 176f, 10f, 214f }, new[] { -74f, 204f, -48f, 226f },
        new[] { 12f, 20f, 162f, 60f }, new[] { 136f, 60f, 162f, 120f }, new[] { 236f, 100f, 266f, 122f },
    };
    // The red hill is levelled in the future (Manas, 25 Dec 2026): Tech Park and its roads stand on flat land.
    static readonly Vector2[][] TechRoads =
    {
        new[] { new Vector2(-4, -76), new Vector2(60, -76), new Vector2(130, -75), new Vector2(258, -75) },
        new[] { new Vector2(215, -75), new Vector2(215, -20), new Vector2(219, 8), new Vector2(223, 30) },
    };
    static readonly List<(bool tree, float e, float n)> levelled = new List<(bool, float, float)>();      // today's plants on the hill

    static bool FutureBuilt(float e, float n)
    {
        foreach (var r in FutureLand) if (e > r[0] && e < r[2] && n > r[1] && n < r[3]) return true;
        foreach (var road in TechRoads)
            for (int i = 0; i + 1 < road.Length; i++)
            {
                Vector2 a = road[i], f = road[i + 1] - a, p = new Vector2(e, n);
                if ((a + f * Mathf.Clamp01(Vector2.Dot(p - a, f) / f.sqrMagnitude) - p).magnitude < 7f) return true;
            }
        return false;
    }

    static List<Vector2> TechBlocks()
    {
        var list = new List<Vector2>();
        foreach (float n in new[] { -36f, -58f, -94f, -116f })
            foreach (float e in new[] { 146f, 171f, 196f, 234f, 259f }) if (e < 250f || n == -36f || n == -116f) list.Add(new Vector2(e, n));      // place for Auditorium 1
        return list;
    }

    /// Year slider: today, the future, or (both false) an old date.
    public static void ShowTime(bool today, bool inFuture)
    {
        if (me == null) return;
        bool any = today || inFuture;
        if (inFuture && me.future == null) me.BuildFuture();
        if (me.nature != null) me.nature.SetActive(any);
        if (me.shared != null) me.shared.SetActive(any);
        if (me.now != null) me.now.SetActive(today);
        if (me.future != null) me.future.SetActive(inFuture);
        if (me.glows != null) me.glows.SetActive(any && me.mood == Mood.Night);
    }

    void BuildFuture()
    {
        stops.Clear(); futureNames.Clear();
        mats["Water"] = new Material(mats["BlueGlass"]) { name = "Water" }; mats["Water"].SetColor("_BaseColor", new Color(0.09f, 0.30f, 0.38f));
        mats["Lawn"] = new Material(mats["TurfDark"]) { name = "Lawn" }; mats["Lawn"].SetColor("_BaseColor", new Color(0.27f, 0.37f, 0.15f));
        mats["Led"] = new Material(mats["Lamp"]) { name = "Led" }; mats["Led"].SetColor("_BaseColor", new Color(0.30f, 0.62f, 0.95f));
        future = new GameObject("Future"); future.transform.SetParent(transform, false);
        void Make(string name, Action<Geo> fill, bool shadows = true) { var g = new Geo(); fill(g); g.ToObjects(name, future.transform, mats, shadows); }
        void Name(string text, float e, float n, float h) => futureNames.Add((text, Q(e, n) + Vector3.up * (h + 1.5f)));
        var rnd = new System.Random(31);

        Make("Lawns", g =>
        {
            foreach (var (e0, n0, e1, n1) in new[] { (14f, 21f, 134f, 59f), (137f, 21f, 160f, 118f), (252f, 38f, 294f, 50f), (-212f, -17f, -150f, -6f), (-66f, 66f, -36f, 71f), (132f, -130f, 299f, -20f), (205f, -20f, 299f, 4f) }) g.Flat("Lawn", Rect(e0, n0, e1, n1), 0.13f);
        });
        Make("Academic Block 4th floor", g =>
        {
            foreach (var r in new[] { Rect(66.6f, 64.9f, 123.2f, 80.9f), Rect(66.6f, 107.3f, 123.2f, 122.9f), Rect(66.6f, 80.9f, 82.6f, 107.3f), Rect(107.2f, 80.9f, 123.2f, 107.3f) }) Block(g, r, 3 * Floor, 1, "Sandstone", 3.4f, rnd, true);
        });
        Make("New hostels", g => { NewHostel(g, Rect(30f, -46f, 88f, -28f), 4, rnd); NewHostel(g, Rect(-211f, -38f, -151f, -20f), 4, rnd); });
        Name("Girls Hostel (proposed)", 59f, -37f, 13f); Name("Boys Hostel C (proposed)", -181f, -29f, 13f);
        Make("Guest House", GuestHouse); Name("Guest House (proposed)", 272f, 24f, 14f);
        Make("Auditorium 1", g => Auditorium(g, 283f, -76f, 14f, 20f, 11f, West)); Name("Auditorium 1", 283f, -76f, 14f);
        Make("Auditorium 2", g => Auditorium(g, 80f, -105f, 25f, 17f, 12f, North)); Name("Auditorium 2", 80f, -105f, 15f);
        Make("Dispensary", g =>
        {
            var c = Rect(-62f, 73f, -40f, 88f); Block(g, c, 0, 2, "White", 3.6f, rnd, true); var w = Side(c, South);
            g.Box("White", w, 8f, 14f, 3.0f, 3.3f, 0, 3f); foreach (float a in new[] { 8.2f, 13.6f }) { g.Box("White", w, a, a + 0.25f, 0, 3f, 2.6f, 2.85f); Stop(w, a, a + 0.25f, 2.6f, 2.85f); }
            g.Box("ClothRed", w, 10.6f, 11.4f, 3.6f, 6.0f, 0.02f, 0.14f); g.Box("ClothRed", w, 9.8f, 12.2f, 4.4f, 5.2f, 0.02f, 0.14f); g.Box("Glass", w, 9.6f, 12.4f, 0.1f, 2.5f, 0, 0.05f);
        });
        Name("Dispensary", -51f, 80f, 8f);
        Make("Faculty housing", g =>
        {
            for (int row = 0; row < 3; row++)
            {
                for (int i = 0; i < 10; i++) { float e = 50f + i * 12.4f, n = 158f + row * 18f; Block(g, Rect(e, n, e + 9f, n + 8f), 0, 2, (i + row) % 2 == 0 ? "Cream" : "Beige", 3f, rnd, true); }
                if (row < 2) g.Flat("Road", Rect(46f, 169f + row * 18f, 176f, 173f + row * 18f), 0.12f);
            }
        });
        Name("Faculty Housing", 112f, 180f, 8f);
        Make("Staff housing", g => { foreach (var r in new[] { Rect(188f, 150f, 214f, 158f), Rect(184f, 166f, 206f, 174f), Rect(180f, 182f, 195f, 190f) }) Block(g, r, 0, 3, "Beige", 3f, rnd, true); });
        Name("Staff Housing", 199f, 165f, 11f);
        Make("Tech Park", g => { foreach (var b in TechBlocks()) Block(g, Rect(b.x - 8f, b.y - 5.5f, b.x + 8f, b.y + 5.5f), 0, 4, "White", 2.5f, rnd, true); });
        Name("Tech Park", 196f, -70f, 14f);
        Make("Roads", g =>
        {
            foreach (var road in TechRoads) Ribbon(g, road, 7f);
            Ribbon(g, new[] { new Vector2(294, 78), new Vector2(297, 40), new Vector2(298, 6) }, 5f);
        });
        Make("Ponds", g =>
        {
            Pond(g, -20f, 195f, 24f, 14f); Pond(g, 251f, 111f, 11f, 6f);
            foreach (float n in new[] { 210f, 220f }) { var at = Q(-61f, n); g.Tube("Concrete", at, 4.2f, 2.4f); g.Tube("Water", at + Vector3.up * 2.4f, 3.7f, 0.05f); Stop(at, 8.2f); }
        });
        Name("Functional Pond", -20f, 195f, 1f); Name("STP / Utility", -61f, 215f, 3f);
        Make("Fountain", g => Fountain(g, 227f, 53f)); Name("LED Fountain", 227f, 53f, 12f);
        Make("Solar trees", g => { foreach (var (e, n) in new[] { (148f, 30f), (148f, 48f), (148f, 66f), (148f, 84f), (148f, 102f), (238f, 100f), (262f, 122f), (272f, 108f) }) SolarTree(g, e, n); });
        Name("Solar Tree Park", 148f, 66f, 10f);
        Make("New main gate", FutureGate); Name("Main Entrance Gate", 297f, 91.5f, 10f);
        Make("Grown trees", g =>
        {
            YoungTrees(g, 2.1f);
            void Line(float e0, float n0, float e1, float n1, float step, float h)
            {
                float L = new Vector2(e1 - e0, n1 - n0).magnitude;
                for (float a = 0; a <= L; a += step) { var at = Q(Mathf.Lerp(e0, e1, a / L) + (float)rnd.NextDouble() - 0.5f, Mathf.Lerp(n0, n1, a / L) + (float)rnd.NextDouble() - 0.5f); Stop(at, 0.4f); g.Tree(at, h * (0.85f + (float)rnd.NextDouble() * 0.35f), rnd); }
            }
            Line(-46f, 238f, 60f, 230f, 9f, 8f); Line(66f, 229f, 172f, 219f, 9f, 8f); Line(16f, 40f, 132f, 40f, 11.5f, 6f); Line(-212f, -11f, -150f, -11f, 10f, 5.5f);
            Line(-46f, 178f, 6f, 178f, 9f, 6f); Line(22f, -20f, 92f, -20f, 10f, 5.5f);
            Line(138f, -47f, 206f, -47f, 11f, 6f); Line(226f, -47f, 266f, -47f, 11f, 6f); Line(138f, -105f, 266f, -105f, 11f, 6f); Line(136f, -126f, 294f, -126f, 10f, 8f); Line(24f, -70f, 124f, -70f, 11f, 6f);
        });
        Make("Gate palms", g => { for (int i = 0; i < 6; i++) foreach (float s in new[] { -11f, 11f }) { var at = Q(253f + i * 6.6f - s * 0.566f, 61f + i * 4.5f + s * 0.825f); Stop(at, 0.4f); g.Palm(at, 7f + (float)rnd.NextDouble() * 1.5f, rnd); } });
        Make("Plants where the hill was", g =>
        {
            foreach (var (tree, e, n) in levelled)
            {
                var at = Q(e, n); if (tree) { Stop(at, 0.35f); g.Tree(at, 4.5f + (float)rnd.NextDouble() * 4.5f, rnd); }
                else for (int i = 0; i < 4; i++) g.Tuft("Grass", at + new Vector3((float)rnd.NextDouble() * 2.4f - 1.2f, 0, (float)rnd.NextDouble() * 2.4f - 1.2f), 1.2f, 0.45f, (float)rnd.NextDouble() * 180f);
            }
        });
        PutStops(future);
        SetMood(mood);                                                // the new lamps too
    }

    /// Plain modern building: bands of windows, white floor lines, flat roof with a parapet and solar panels.
    static void Block(Geo g, Vector3[] c, float y, int floors, string wall, float bay, System.Random rnd, bool solar)
    {
        float top = y + floors * Floor;
        foreach (var w in Walls(c))
        {
            g.Face(wall, w, 0, w.L, y > 5f ? y - 1.2f : 0f, top, 0); g.Box(wall, w, 0, w.L, top, top + 0.8f, -0.2f, 0.02f);
            int n = Mathf.Max(1, Mathf.RoundToInt(w.L / bay)); float b = w.L / n;
            for (int f = 0; f < floors; f++)
            {
                g.Box("White", w, -0.15f, w.L + 0.15f, y + (f + 1) * Floor - 0.16f, y + (f + 1) * Floor + 0.06f, 0, 0.2f);
                for (int i = 0; i < n; i++) g.Face(rnd.NextDouble() < 0.45 ? "GlassLit" : "Glass", w, i * b + 0.4f, (i + 1) * b - 0.4f, y + f * Floor + 0.8f, y + f * Floor + 2.5f, 0.03f);
            }
        }
        g.Flat("Roof", c, top + 0.02f);
        if (solar)
        {
            var s = Side(c, South); float D = Side(c, East).L;
            for (float z = 1.6f; z + 1.6f < D - 0.8f; z += 2.6f) g.Quad("BlueGlass", s.At(1.4f, top + 0.35f, -z), s.At(s.L - 1.4f, top + 0.35f, -z), s.At(s.L - 1.4f, top + 0.95f, -z - 1.6f), s.At(1.4f, top + 0.95f, -z - 1.6f), (Vector3.up + s.n * 0.35f).normalized);
        }
        if (y < 1f) Stop(c);
    }

    /// Like the hostels of today: balconies to the north and south.
    static void NewHostel(Geo g, Vector3[] c, int floors, System.Random rnd)
    {
        float h = floors * Floor; const float end = 5f;
        foreach (var to in new[] { North, South })
        {
            var w = Side(c, to); float mid = w.L / 2f;
            foreach (var (a, b) in new[] { (end, mid - 4f), (mid + 4f, w.L - end) }) Rooms(g, w, a, b, 0, floors, Mathf.RoundToInt((b - a) / 3.4f), "Maroon", rnd);
            foreach (var (a, b) in new[] { (0f, end), (w.L - end, w.L) }) { g.Box("Cream", w, a, b, 0, h, -1.5f, 0); Slits(g, w, (a + b) / 2f, 2.2f, 0, floors, "Maroon", rnd); }
            Stop(w, mid - 4f, mid + 4f, -1f, 0.46f); g.Box("Cream", w, mid - 4f, mid + 4f, 0, h + 2.2f, -1.5f, 0.4f); g.Box("Maroon", w, mid - 4.2f, mid + 4.2f, h + 2.2f, h + 2.4f, -1.6f, 0.6f);
            for (int f = 1; f < floors; f++) g.Box("BlueGlass", w, mid - 3f, mid + 3f, f * Floor + 0.5f, f * Floor + 2.6f, 0.4f, 0.46f);
            g.Box("Glass", w, mid - 1.6f, mid + 1.6f, 0.1f, 2.6f, 0.4f, 0.46f); g.Box("Maroon", w, mid - 3f, mid + 3f, 2.9f, 3.15f, 0.4f, 2.6f);
            Cap(g, w, 0, w.L, h, 0.85f);
        }
        foreach (var to in new[] { East, West }) { var w = Side(c, to); g.Face("Cream", w, 0, w.L, 0, h, 0); Slits(g, w, w.L * 0.3f, 2f, 0, floors, "Maroon", rnd); Slits(g, w, w.L * 0.7f, 2f, 0, floors, "Maroon", rnd); Cap(g, w, 0, w.L, h, 0.85f); }
        g.Flat("Roof", c, h); Stop(c);
    }

    /// Oval hall: glass and columns in front, solid behind, wide band and a low dome.
    static void Auditorium(Geo g, float e, float n, float re, float rn, float h, Vector3 front)
    {
        const int N = 32; var c = Q(e, n);
        Vector3 At(float t, float k, float y) => Q(e + Mathf.Cos(t) * re * k, n + Mathf.Sin(t) * rn * k) + Vector3.up * y;
        for (int i = 0; i < N; i++)
        {
            float t0 = i * 2f * Mathf.PI / N, t1 = (i + 1) * 2f * Mathf.PI / N; var w = new Wall(At(t0, 1, 0), At(t1, 1, 0), c); bool glass = Vector3.Dot(w.n, front) > 0.1f; Stop(w, -0.3f, w.L + 0.3f, -2f, 0.7f);
            g.Box("Beige", w, 0, w.L, 0, 0.7f, -0.2f, 0.15f); g.Face(glass ? (i % 3 == 0 ? "Glass" : "GlassLit") : "Cream", w, 0, w.L, 0.7f, h - 1.6f, 0);
            if (glass) foreach (float y in new[] { 0.33f, 0.66f }) g.Box("White", w, 0, w.L, h * y, h * y + 0.12f, 0, 0.08f);
            g.Box("Cream", w, -0.3f, 0.3f, 0, h - 1.6f, -0.1f, glass ? 0.7f : 0.2f); g.Box("Cream", w, -0.1f, w.L + 0.1f, h - 1.6f, h, -0.4f, 1.1f);
            float[] ring = { 1.04f, 0.8f, 0.5f, 0.2f, 0f };
            for (int r = 0; r < 4; r++)
            {
                float y0 = h + 2.8f * (1f - ring[r] * ring[r]) * 0.95f, y1 = h + 2.8f * (1f - ring[r + 1] * ring[r + 1]) * 0.95f; var up = (Vector3.up + (At((t0 + t1) / 2f, 1, 0) - c).normalized * 0.25f).normalized;
                g.Quad("White", At(t0, ring[r], y0), At(t1, ring[r], y0), At(t1, ring[r + 1], y1), At(t0, ring[r + 1], y1), up);
            }
        }
        var tip = c + front * Mathf.Abs(Vector3.Dot(front, Vector3.right) > 0.5f || Vector3.Dot(front, Vector3.left) > 0.5f ? re : rn); var side = Vector3.Cross(Vector3.up, front);
        var door = Face(tip - side * 5f, tip + side * 5f, c);
        g.Box("Cream", door, 0, 10f, 3.6f, 4.2f, -1f, 4f); foreach (float a in new[] { 0.3f, 4.8f, 9.3f }) { g.Box("Cream", door, a, a + 0.4f, 0, 3.6f, 3.3f, 3.7f); Stop(door, a, a + 0.4f, 3.3f, 3.7f); }
        g.Box("Granite", door, -0.5f, 10.5f, 0, 0.18f, -1f, 5f); g.Box("Glass", door, 3f, 7f, 0.2f, 3f, 0.1f, 0.3f);
        foreach (float turn in new[] { 0f, 30f, 60f, 90f, 120f, 150f })       // boxes turned around the middle fill the oval
        {
            float a = turn * Mathf.Deg2Rad; var d = new Vector3(-Mathf.Cos(a), 0, -Mathf.Sin(a)); float len = 2f * re * rn / Mathf.Sqrt(Mathf.Pow(rn * Mathf.Cos(a), 2) + Mathf.Pow(re * Mathf.Sin(a), 2));
            stops.Add((c + Vector3.up, d, new Vector3(Mathf.Min(re, rn) * 0.62f, 4f, len)));
        }
    }

    static void GuestHouse(Geo g)
    {
        var rnd = new System.Random(12); var c = Rect(254f, 15f, 290f, 33f); Block(g, c, 0, 3, "Cream", 3.6f, rnd, false);
        var w = Side(c, North); float h = 3 * Floor;
        for (int i = 0; i < 14; i++)                                          // curved roof over the whole house
        {
            float a0 = -1.5f + i * (w.L + 3f) / 14f, a1 = -1.5f + (i + 1) * (w.L + 3f) / 14f; float Y(float a) { float u = (a - w.L / 2f) / (w.L / 2f + 1.5f); return h + 0.9f + 3f * (1f - u * u); }
            g.Quad("White", w.At(a0, Y(a0) + 0.4f, 2.5f), w.At(a1, Y(a1) + 0.4f, 2.5f), w.At(a1, Y(a1) + 0.4f, -19f), w.At(a0, Y(a0) + 0.4f, -19f), Vector3.up);
            g.Quad("Cream", w.At(a0, Y(a0), 2.5f), w.At(a1, Y(a1), 2.5f), w.At(a1, Y(a1), -19f), w.At(a0, Y(a0), -19f), Vector3.down);
            foreach (var (z, n) in new[] { (2.5f, w.n), (-19f, -w.n) }) g.Quad("White", w.At(a0, Y(a0), z), w.At(a1, Y(a1), z), w.At(a1, Y(a1) + 0.4f, z), w.At(a0, Y(a0) + 0.4f, z), n);
            foreach (var (z, n) in new[] { (0.05f, w.n), (-18.05f, -w.n) }) g.Quad("GlassLit", w.At(Mathf.Max(a0, 0), h + 0.8f, z), w.At(Mathf.Min(a1, w.L), h + 0.8f, z), w.At(Mathf.Min(a1, w.L), Y(a1), z), w.At(Mathf.Max(a0, 0), Y(a0), z), n);
        }
        for (int i = 0; i <= 6; i++) g.Box("Cream", w, i * (w.L - 0.7f) / 6f, i * (w.L - 0.7f) / 6f + 0.7f, 0, h + 1.1f, 1.3f, 2f);
        g.Box("Granite", w, 12f, 24f, 0, 0.18f, 0, 5f); g.Box("Cream", w, 13f, 23f, 3.2f, 3.6f, 0, 4.6f);
        Stop(w, 0, w.L, 0, 2f);
    }

    static void Pond(Geo g, float e, float n, float re, float rn)
    {
        const int N = 28; var c = Q(e, n);
        for (int i = 0; i < N; i++)
        {
            Vector3 At(int k, float s, float y) { float t = k * 2f * Mathf.PI / N, r = s * (1f + 0.07f * Mathf.Sin(3f * t + e)); return Q(e + Mathf.Cos(t) * re * r, n + Mathf.Sin(t) * rn * r) + Vector3.up * y; }
            Stop(new Wall(At(i, 1.05f, 0), At(i + 1, 1.05f, 0), c), 0, (At(i, 1.05f, 0) - At(i + 1, 1.05f, 0)).magnitude, -1.5f, 0);
            g.Quad("Water", c + Vector3.up * 0.2f, At(i, 1, 0.2f), At(i + 1, 1, 0.2f), At(i + 1, 1, 0.2f), Vector3.up);
            g.Quad("Paving", At(i, 1, 0.26f), At(i + 1, 1, 0.26f), At(i + 1, 1.12f, 0.14f), At(i, 1.12f, 0.14f), Vector3.up);
        }
        Stop(Rect(e - re * 0.95f, n - rn * 0.55f, e + re * 0.95f, n + rn * 0.55f)); Stop(Rect(e - re * 0.6f, n - rn * 0.95f, e + re * 0.6f, n + rn * 0.95f));
    }

    /// Round basin with a ring of jets; five LED ribbons twist up to a globe.
    static void Fountain(Geo g, float e, float n)
    {
        var c = Q(e, n); var up = Vector3.up;
        g.Tube("Paving", c, 10.6f, 0.2f); g.Tube("White", c, 8.6f, 0.8f); g.Tube("Water", c + up * 0.8f, 8.1f, 0.04f); g.Tube("White", c, 3.4f, 1.7f); g.Tube("Water", c + up * 1.7f, 3.1f, 0.04f);
        for (int k = 0; k < 5; k++)
            for (int i = 0; i < 14; i++)
            {
                Vector3 P(float t, float w) { float a = k * 1.2566f + t * 2.2f + w, r = 0.7f + 1.7f * Mathf.Sin(Mathf.PI * Mathf.Min(1f, t * 0.92f + 0.08f)); return c + new Vector3(Mathf.Cos(a) * r, 1.7f + t * 7.4f, Mathf.Sin(a) * r); }
                float t0 = i / 14f, t1 = (i + 1) / 14f; Vector3 a0 = P(t0, -0.24f), a1 = P(t1, -0.24f), b1 = P(t1, 0.24f), b0 = P(t0, 0.24f); var o = (a0 + b1) / 2f - c; o.y = 0; o = o.normalized;
                g.Quad("Led", a0, a1, b1, b0, o); g.Quad(k % 2 == 0 ? "Gold" : "Metal", a0, a1, b1, b0, -o);
            }
        Vector3 Ball(int i, int j) { float a = i * Mathf.PI / 6f, b = -Mathf.PI / 2f + j * Mathf.PI / 8f; return new Vector3(Mathf.Cos(a) * Mathf.Cos(b), Mathf.Sin(b), Mathf.Sin(a) * Mathf.Cos(b)); }
        for (int i = 0; i < 12; i++) for (int j = 0; j < 8; j++) g.Quad("Led", c + up * 10.1f + Ball(i, j) * 1.4f, c + up * 10.1f + Ball(i + 1, j) * 1.4f, c + up * 10.1f + Ball(i + 1, j + 1) * 1.4f, c + up * 10.1f + Ball(i, j + 1) * 1.4f, (Ball(i, j) + Ball(i + 1, j + 1)).normalized);
        for (int k = 0; k < 18; k++)
        {
            float a = k * Mathf.PI / 9f; var d = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)); var s = new Vector3(-d.z, 0, d.x);
            for (int i = 0; i < 6; i++) { Vector3 J(float t) => c + d * Mathf.Lerp(7.4f, 3.6f, t) + up * (0.85f + 9f * t * (1f - t) + t * 0.9f); g.Quad("NetThin", J(i / 6f) - s * 0.1f, J((i + 1) / 6f) - s * 0.1f, J((i + 1) / 6f) + s * 0.1f, J(i / 6f) + s * 0.1f, up); }
        }
        foreach (float t in new[] { 0f, 45f }) stops.Add((c + up, Quaternion.Euler(0, t, 0) * Vector3.forward, new Vector3(17.4f, 4f, 17.4f)));
    }

    static void SolarTree(Geo g, float e, float n)
    {
        var c = Q(e, n); var up = Vector3.up; g.Tube("Paving", c, 3.2f, 0.17f); g.Tube("White", c, 0.32f, 6.6f); g.Tube("Lamp", c + up * 0.17f, 0.6f, 0.25f);
        for (int k = 0; k < 10; k++)
        {
            float a = k * Mathf.PI / 5f; var d = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)); var s = new Vector3(-d.z, 0, d.x);
            Vector3 B(float r, float w, float lift = 0) => c + d * r + s * w + up * (6.3f + r * 0.42f + lift);
            foreach (var v in new[] { up, -up }) { g.Quad(v == up ? "White" : "Lamp", B(0.2f, -0.09f), B(4.8f, -0.09f), B(4.8f, 0.09f), B(0.2f, 0.09f), v); g.Quad(v == up ? "BlueGlass" : "Metal", B(2.1f, -0.55f, 0.06f), B(4.9f, -1.25f, 0.06f), B(4.9f, 1.25f, 0.06f), B(2.1f, 0.55f, 0.06f), v); }
        }
        Stop(c, 1f);
    }

    /// Wide cream gate with an arch in the middle and open wings, at the place of today's gate.
    static void FutureGate(Geo g)
    {
        Vector3 at = Q(297f, 91.5f), road = (Q(326f, 111f) - Q(240f, 52f)).normalized, side = Vector3.Cross(Vector3.up, road); const float b = -0.5f;
        var w = Face(at - side * 20f, at + side * 20f, at - road * 5f);
        g.Quad("Road", w.At(5.5f, 0.13f, 26f), w.At(34.5f, 0.13f, 26f), w.At(28.5f, 0.13f, -3f), w.At(11.5f, 0.13f, -3f), Vector3.up);
        foreach (var (a, wide) in new[] { (0f, 1.4f), (7f, 1f), (14.4f, 1.8f), (23.8f, 1.8f), (32f, 1f), (38.6f, 1.4f) }) { g.Box("Cream", w, a, a + wide, b, 6.2f, -2.4f, 0); g.Box("Maroon", w, a - 0.08f, a + wide + 0.08f, 0.9f, 1.05f, -2.48f, 0.08f); Stop(w, a, a + wide, -2.4f, 0); }
        foreach (var (a, z) in new[] { (0f, 14.4f), (25.6f, 40f) }) { g.Box("Cream", w, a - 0.4f, z, 5.2f, 6.3f, -2.7f, 0.3f); g.Box("Maroon", w, a - 0.5f, z, 6.3f, 6.45f, -2.8f, 0.4f); }
        for (int i = 0; i < 16; i++)
        {
            float a0 = 16.2f + i * 7.6f / 16f, a1 = a0 + 7.6f / 16f, u = ((a0 + a1) / 2f - 20f) / 3.8f; g.Box("Cream", w, a0, a1, 4.2f + 2.4f * Mathf.Sqrt(Mathf.Max(0, 1f - u * u)), 8.9f, -2.4f, 0);
        }
        foreach (float a in new[] { 14.4f, 23.8f }) g.Box("Cream", w, a, a + 1.8f, 6.2f, 8.9f, -2.4f, 0);
        g.Box("Maroon", w, 14.1f, 25.9f, 8.9f, 9.1f, -2.7f, 0.3f); g.Box("Wood", w, 14.6f, 25.4f, 7.2f, 8.6f, 0, 0.12f); g.Emblem(w, 14.8f, 7.3f, 1.2f, 0.14f, 6); g.Sign(w, 16.2f, 25.2f, 7.35f, 8.45f, 0.14f, 0);
        foreach (var (a, z) in new[] { (40f, 49f) }) { g.Box("Cream", w, a, z, b, 2.6f, -0.3f, 0); Stop(w, a, z, -0.3f, 0); }
    }

    /// Smooth road through these points.
    static void Ribbon(Geo g, Vector2[] pts, float wide)
    {
        var line = new List<Vector2>();
        for (int i = 0; i + 1 < pts.Length; i++)
        {
            Vector2 K(int k) => pts[Mathf.Clamp(k, 0, pts.Length - 1)]; Vector2 a = K(i - 1), b = K(i), c = K(i + 1), d = K(i + 2); int n = Mathf.Max(2, Mathf.RoundToInt((c - b).magnitude / 2f));
            for (int k = 0; k < n; k++) { float u = k / (float)n; line.Add(0.5f * (2f * b + (c - a) * u + (2f * a - 5f * b + 4f * c - d) * u * u + (3f * b - a - 3f * c + d) * u * u * u)); }
        }
        line.Add(pts[pts.Length - 1]);
        Vector3 At(int i, float s)
        {
            var f = (line[Mathf.Min(i + 1, line.Count - 1)] - line[Mathf.Max(i - 1, 0)]).normalized; var p = line[i] + new Vector2(-f.y, f.x) * s * wide / 2f; return Q(p.x, p.y) + Vector3.up * 0.22f;
        }
        for (int i = 0; i + 1 < line.Count; i++)
            for (int k = 0; k < 4; k++) { float s0 = -1f + k * 0.5f, s1 = s0 + 0.5f; g.Quad("Road", At(i, s0), At(i + 1, s0), At(i + 1, s1), At(i, s1), Vector3.up); }
    }
}
