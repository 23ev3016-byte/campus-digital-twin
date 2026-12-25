// CampusPhotos.cs - second half of CampusLook: the buildings as they look in Manas' photos of 25 December 2026.
//   Always (also for older years): the six buildings.
//   Only "Today":  4th floor of the Academic Block and the new building (under construction), Gymkhana, sports courts,
//                  main gate, walls and fences, red paver path, coconut palms.
// Floors, window order, colours and signs are read from the photos. Sizes of the six buildings are from OpenStreetMap.
// Places and sizes of the "Today" objects are estimated from the photos (GPS, lens and buildings behind): some metres off.
// They have no colliders, but Stop() keeps the player out of them (only while "Today" is shown). East/north below are metres from the middle of the satellite picture.
// Pictures: look_tools/make_photo_assets.py. Materials: menu Campus > 3.

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

public partial class CampusLook
{
    GameObject now;
    static Bounds groundArea;

    static Vector3 Q(float east, float north) => FromCentre(east, north, 0f);

    /// A wall whose "along" runs to the right for someone who stands in front of it.
    static Wall Face(Vector3 a, Vector3 b, Vector3 inside)
    {
        var w = new Wall(a, b, inside);
        if (Vector3.Dot(w.d, Vector3.Cross(Vector3.up, -w.n)) < 0) { w.o = w.At(w.L, 0, 0); w.d = -w.d; }
        return w;
    }

    /// The wall of a four-corner building that looks to this side.
    static Wall Side(Vector3[] c, Vector3 to)
    {
        var mid = (c[0] + c[1] + c[2] + c[3]) / 4f;
        Wall best = default; float most = -2f;
        for (int i = 0; i < 4; i++)
        {
            var w = Face(c[i], c[(i + 1) % 4], mid);
            float k = Vector3.Dot(w.n, to);
            if (k > most) { most = k; best = w; }
        }
        return best;
    }

    static readonly Vector3 North = Vector3.back, South = Vector3.forward, East = Vector3.left, West = Vector3.right;
    static Wall Moved(Wall w, float z) { w.o += w.n * z; return w; }
    static Vector3[] Rect(float e0, float n0, float e1, float n1) => new[] { Q(e0, n0), Q(e1, n0), Q(e1, n1), Q(e0, n1) };

    static void Cap(Geo g, Wall w, float a0, float a1, float h, float up, string wall = "Cream")
    {
        g.Box(wall, w, a0, a1, h, h + up, -0.22f, 0);
        g.Box("Maroon", w, a0 - 0.05f, a1 + 0.05f, h + up, h + up + 0.1f, -0.28f, 0.07f);
    }

    static void Rail(Geo g, Wall w, float a0, float a1, float y, float high, float z, float gap)
    {
        g.Box("Metal", w, a0, a1, y + high - 0.05f, y + high, z - 0.03f, z + 0.03f);
        g.Box("Metal", w, a0, a1, y + 0.1f, y + 0.14f, z - 0.025f, z + 0.025f);
        int n = Mathf.Max(1, Mathf.RoundToInt((a1 - a0) / gap));
        for (int k = 1; k < n; k++) g.Bar("Bars", w, a0 + k * (a1 - a0) / n, y + 0.14f, y + high - 0.05f, z, 0.024f);
    }

    static void WhiteTank(Geo g, Vector3 at)
    {
        g.Tube("Concrete", at, 0.95f, 0.3f);
        g.Tube("White", at + Vector3.up * 0.3f, 0.85f, 1.35f);
        g.Tube("White", at + Vector3.up * 1.65f, 0.35f, 0.15f);
    }

    // ------------------------------ hostels ------------------------------

    /// Balconies of floors f0..f1-1: partitions, white sliding doors, railings; full grills on the ground floor.
    static void Rooms(Geo g, Wall w, float from, float to, int f0, int f1, int bays, string band, System.Random rnd)
    {
        const float deep = 1.5f;
        float b = (to - from) / bays;
        g.Face("Cream", w, from, to, f0 * Floor, f1 * Floor, -deep);
        for (int i = 0; i <= bays; i++) g.Box("Cream", w, from + i * b - 0.12f, from + i * b + 0.12f, f0 * Floor, f1 * Floor, -deep, 0);
        for (int f = f0; f < f1; f++)
        {
            float y = f * Floor;
            g.Box("Cream", w, from, to, y + Floor - 0.42f, y + Floor + 0.06f, -deep, 0.02f);
            if (band != null && f > 0) g.Box(band, w, from - 0.1f, to + 0.1f, y - 0.2f, y + 0.08f, 0, 0.16f);
            if (f == 0) g.Box("Cream", w, from, to, 0, 0.95f, -0.18f, 0.02f);
            for (int i = 0; i < bays; i++)
            {
                float a = from + i * b, m = a + b / 2f;
                Window(g, w, m, y + 0.1f, Mathf.Min(1.9f, b - 0.9f), 2.05f, -deep, "White", 2, rnd, false);
                if (f == 0)
                {
                    int n = Mathf.RoundToInt((b - 0.24f) / 0.2f);
                    for (int k = 1; k < n; k++) g.Bar("Bars", w, a + 0.12f + k * (b - 0.24f) / n, 0.95f, Floor - 0.42f, -0.08f, 0.024f);
                    foreach (float r in new[] { 1.05f, 1.7f, 2.4f }) g.Box("Bars", w, a + 0.12f, a + b - 0.12f, r, r + 0.03f, -0.1f, -0.06f);
                    continue;
                }
                Rail(g, w, a + 0.12f, a + b - 0.12f, y, 1.0f, -0.07f, 0.17f);
                if (rnd.NextDouble() < 0.22)
                {
                    float len = 0.45f + (float)rnd.NextDouble() * 0.35f, at = a + 0.3f + (float)rnd.NextDouble() * (b - 1.2f);
                    g.Box(rnd.Next(2) == 0 ? "ClothRed" : "ClothBlue", w, at, at + 0.6f, y + 1.05f - len, y + 1.05f, -0.04f, -0.01f);
                }
            }
        }
    }

    /// Wide low window with a maroon frame, one on each floor.
    static void Slits(Geo g, Wall w, float mid, float width, int f0, int f1, string frame, System.Random rnd)
    {
        for (int f = f0; f < f1; f++) Window(g, w, mid, f * Floor + 1.55f, width, 0.55f, 0, frame, 2, rnd, false);
    }

    // kind: 'A' = Boys Hostel A (gold frame, 2 glass floors), 'B' = Boys Hostel B (4 glass floors), 'G' = Girls Hostel (2 glass floors)
    void PhotoHostel(Geo g, Vector3[] c, int floors, char kind)
    {
        var rnd = new System.Random(kind);
        var front = Side(c, kind == 'A' ? East : North);
        var back = Side(c, kind == 'A' ? West : South);
        float L = front.L, D = Mathf.Abs(Vector3.Dot(back.o - front.o, front.n)), h = floors * Floor, top = h + Floor + 0.4f;
        const float tower = 6.4f, inFront = 0.5f, inBack = 2.6f;
        float core = kind == 'A' ? 18f : 15f, c0 = (L - core) / 2f, c1 = (L + core) / 2f;
        var mid = (c[0] + c[1] + c[2] + c[3]) / 4f;
        int bays = kind == 'G' ? 5 : 6;

        // wings
        g.Quad("Roof", front.At(tower, h, 0), front.At(L - tower, h, 0), front.At(L - tower, h, -D), front.At(tower, h, -D), Vector3.up);
        foreach (var (w, n, band) in new[] { (front, bays, "Maroon"), (back, kind == 'A' ? 5 : 6, (string)null) })
            foreach (var (a, b) in new[] { (tower + 0.25f, c0), (c1, L - tower - 0.25f) })
            {
                Rooms(g, w, a, b, 0, floors, n, band, rnd);
                Cap(g, w, a - 0.25f, b + 0.25f, h, 0.85f);
            }
        foreach (float a in new[] { tower, L - tower - 0.25f }) g.Box("Cream", front, a, a + 0.25f, 0, h + 0.85f, -D, 0);

        // the two higher ends
        foreach (bool left in new[] { true, false })
        {
            float a0 = left ? 0 : L - tower, a1 = a0 + tower, m = (a0 + a1) / 2f, bm = L - m;
            g.Box("Cream", front, a0, a1, 0, top, -D + inBack, -inFront);
            if (kind == 'A') g.Box("White", front, a0 - 0.02f, a1 - 0.6f, h + 0.8f, top, -D + inBack + 3f, -inFront + 0.03f);
            var f = Moved(front, -inFront); var r = Moved(back, -inBack);
            g.Box("Maroon", f, a0 - 0.08f, a1 + 0.08f, top, top + 0.12f, -(D - inBack - inFront) - 0.08f, 0.08f);
            g.Quad("Roof", f.At(a0 + 0.2f, top + 0.13f, -0.2f), f.At(a1 - 0.2f, top + 0.13f, -0.2f), f.At(a1 - 0.2f, top + 0.13f, -(D - inBack - inFront) + 0.2f), f.At(a0 + 0.2f, top + 0.13f, -(D - inBack - inFront) + 0.2f), Vector3.up);
            var end = left ? Face(front.At(0, 0, -inFront), front.At(0, 0, -D + inBack), mid) : Face(front.At(L, 0, -inFront), front.At(L, 0, -D + inBack), mid);
            if (kind == 'B')
                for (int k = 0; k <= floors; k++)                           // four small holes between two lines
                {
                    float y = k * Floor + 1.7f;
                    g.Box("Maroon", f, a0 + 0.5f, a1, y + 0.62f, y + 0.72f, 0, 0.1f); g.Box("Maroon", f, a0 + 0.5f, a1, y - 0.12f, y - 0.02f, 0, 0.1f);
                    for (int j = 0; j < 4; j++) g.Box("Glass", f, a0 + 1f + j * 1.3f, a0 + 1.5f + j * 1.3f, y + 0.02f, y + 0.55f, 0, 0.03f);
                }
            else Slits(g, f, m, 2.9f, 0, floors + 1, "Maroon", rnd);
            Slits(g, r, bm, 2.7f, 0, floors + 1, "Maroon", rnd);
            for (int k = 0; k <= floors; k++)
            {
                float y = k * Floor + 1.45f;
                foreach (float u in kind == 'B' ? new[] { 0.12f, 0.28f, 0.55f } : new[] { 0.2f, 0.52f }) Window(g, end, end.L * u, y, 0.55f, 0.6f, 0, "Maroon", 1, rnd, false);
                Window(g, end, end.L * 0.85f, y, kind == 'A' ? 0.55f : 1.2f, 0.6f, 0, "Maroon", kind == 'A' ? 1 : 2, rnd, false);
                if (k > 0) g.Box("Cream", end, 0, end.L, k * Floor - 0.03f, k * Floor + 0.03f, 0, 0.03f);
            }
            foreach (float u in new[] { 0.36f, 0.97f }) g.Box("White", end, end.L * u, end.L * u + 0.11f, 0, h, 0, 0.12f);     // drain pipes
            if (kind != 'A') continue;
            float g0 = left ? -0.25f : L - 1.0f;                            // golden frame around the front corner
            g.Box("Gold", front, g0, g0 + 1.25f, 0, h + 0.85f, -2.7f, 0.75f); Stop(front, g0, g0 + 1.25f, -2.7f, 0.75f);
            g.Box("Gold", front, left ? 0.9f : L - tower, left ? tower : L - 0.9f, h - 0.05f, h + 0.85f, -2.7f, 0.75f);
        }

        // middle part
        g.Box("Cream", front, c0, c1, 0, top, -D + 0.3f, -0.35f);
        g.Box("Cream", back, L - c1, L - c0, 0, top, -0.4f, 0);
        g.Box("Maroon", front, c0 - 0.08f, c1 + 0.08f, top, top + 0.12f, -D - 0.08f, -0.27f);
        g.Quad("Roof", front.At(c0 + 0.2f, top + 0.13f, -0.6f), front.At(c1 - 0.2f, top + 0.13f, -0.6f), front.At(c1 - 0.2f, top + 0.13f, -D + 0.25f), front.At(c0 + 0.2f, top + 0.13f, -D + 0.25f), Vector3.up);
        var cf = Moved(front, -0.35f);
        int glass = kind == 'B' ? floors - 1 : 2;
        float x0 = L / 2f - 5f, x1 = L / 2f + 4.2f, out1 = 4.6f, gt = (glass + 1) * Floor;
        for (int f = 1; f <= glass; f++)
        {
            float y = f * Floor;
            g.Box(kind == 'B' ? "White" : "Cream", cf, x0, x1, y, y + Floor, 0, out1);
            g.Box("Maroon", cf, x0 - 0.35f, x1 + 0.35f, y - 0.2f, y + 0.12f, 0, out1 + 0.4f);
            g.Box("BlueGlass", cf, x0 + 1.1f, x1 - 0.6f, y + 0.7f, y + 2.45f, out1 - 0.1f, out1 + 0.04f);
            for (int k = 1; k < 6; k++) { float a = Mathf.Lerp(x0 + 1.1f, x1 - 0.6f, k / 6f); g.Box("Trim", cf, a - 0.02f, a + 0.02f, y + 0.7f, y + 2.45f, out1, out1 + 0.06f); }
            foreach (float a in new[] { x0, x1 })
            {
                var s = Face(cf.At(a, 0, 0), cf.At(a, 0, out1), cf.At(L / 2f, 0, 1f));
                g.Box("BlueGlass", s, 0.6f, s.L - 0.5f, y + 0.7f, y + 2.45f, 0, 0.04f);
            }
        }
        g.Box("Maroon", cf, x0 - 0.35f, x1 + 0.35f, gt - 0.05f, gt + 0.22f, 0, out1 + 0.4f);
        foreach (float a in new[] { x0 - 0.3f, x1 }) g.Box("Maroon", cf, a, a + 0.3f, Floor, gt, out1 - 0.8f, out1 + 0.3f);
        Rail(g, cf, x0, x1, gt + 0.2f, 1.0f, out1, 0.2f);
        foreach (float a in new[] { x0, x1 }) Rail(g, Face(cf.At(a, 0, 0), cf.At(a, 0, out1), cf.At(L / 2f, 0, 1f)), 0, out1, gt + 0.2f, 1.0f, 0, 0.2f);
        if (kind == 'A')                                                    // a second, smaller terrace above
        {
            g.Box("Cream", cf, x0 + 1f, x1 - 1f, h + 0.0f, h + 0.3f, 0, 2.6f); g.Box("Maroon", cf, x0 + 0.9f, x1 - 0.9f, h - 0.12f, h, 0, 2.7f);
            Rail(g, cf, x0 + 1f, x1 - 1f, h + 0.3f, 1.0f, 2.5f, 0.2f);
            foreach (float a in new[] { x0 + 2.4f, x1 - 2.4f }) for (int f = 3; f <= 4; f++) Window(g, cf, a, f * Floor + 0.35f, 1.3f, 2.0f, 0, "White", 2, rnd, false);
        }
        foreach (float a in new[] { x0, x1 - 0.75f }) { g.Box("Cream", cf, a, a + 0.75f, 0, Floor, out1 - 0.75f, out1); Stop(cf, a, a + 0.75f, out1 - 0.75f, out1); }
        for (int f = 0; f <= floors; f++)
        {
            Window(g, cf, (x1 + c1) / 2f + 0.1f, f * Floor + 0.95f, 1.5f, 1.35f, 0, "White", 2, rnd, false);
            if (c1 - x1 > 2.2f) g.Box("Maroon", cf, (x1 + c1) / 2f - 1f, (x1 + c1) / 2f + 1.2f, f * Floor + 0.72f, f * Floor + 0.84f, 0, 0.16f);
        }
        float e0 = (x0 + x1) / 2f;                                          // entrance: wooden frame, dark hall, three steps
        g.Box("Wood", cf, e0 - 1.7f, e0 + 1.7f, 0.45f, 2.65f, 0, 0.07f);
        g.Box("Glass", cf, e0 - 1.15f, e0 + 1.15f, 0.45f, 2.5f, 0.02f, 0.09f);
        Stop(cf, e0 - 2.8f, e0 + 2.8f, 0, 1.9f);
        for (int s = 0; s < 3; s++) g.Box("Granite", cf, e0 - 2.6f - s * 0.1f, e0 + 2.6f + s * 0.1f, 0, 0.45f - s * 0.15f, 0, 1.2f + s * 0.35f);
        g.Quad("Paver", cf.At(x0, 0.15f, 0), cf.At(x1, 0.15f, 0), cf.At(x1, 0.15f, out1 + 2f), cf.At(x0, 0.15f, out1 + 2f), Vector3.up);
        if (kind != 'B') g.Sign(cf, e0 - 2.4f, e0 + 2.4f, 2 * Floor - 0.35f, 2 * Floor + 0.25f, out1 + 0.43f, kind == 'A' ? 3 : 4);

        // back of the middle part: ribbon windows and balconies that stand out
        var cb = back; float b0 = L / 2f - 3.7f, b1 = L / 2f + 3.7f;
        for (int f = 0; f <= floors; f++)
            foreach (float a in new[] { (L - core) / 2f + (core / 2f - 3.7f) / 2f, (L + core) / 2f - (core / 2f - 3.7f) / 2f })
                Window(g, cb, a, f * Floor + 1.35f, core / 2f - 3.7f - 0.9f, 0.85f, 0, "White", 3, rnd, false);
        int r0 = kind == 'B' ? 2 : 1, r1 = kind == 'B' ? 5 : 3;
        var bump = Moved(cb, 1.5f);
        Rooms(g, bump, b0, b1, r0, r1, 2, null, rnd);
        g.Box("Cream", cb, b0, b1, r0 * Floor - 0.25f, r0 * Floor, 0, 1.5f);
        g.Box("Cream", cb, b0, b1, r1 * Floor, r1 * Floor + (kind == 'B' ? 1.6f : 0.3f), 0, 1.5f);
        for (int f = 0; f <= floors; f++)
        {
            if (f >= r0 && f < r1) continue;
            foreach (float a in new[] { b0 + 1.9f, b1 - 1.9f })
                if (f > 0 || a < L / 2f) Window(g, cb, a, f * Floor + 0.95f, 1.5f, 1.35f, 0, "White", 2, rnd, false);
        }
        g.Box("Metal", cb, b1 - 2.4f, b1 - 1.4f, 0.1f, 2.2f, 0, 0.05f);
        for (int t = 0; t < 3; t++) WhiteTank(g, front.At(c0 + 3f + t * (core - 6f) / 2f, top, -D * 0.6f));
    }

    // ------------------------------ Academic Block ------------------------------

    // One letter = one piece of wall, left to right for someone in front of it, then its width in metres (made to fit).
    //  S stone, s stone with small windows, W big windows, C cream with stair windows, E main entrance, P plain entrance.
    //  '+' = this piece already has the finished 4th floor.
    static readonly (Vector3 to, string plan)[] AcademicWalls =
    {
        (North, "S6 W4.8 S6 W4.8 E14 W4.8 S5 W5 S6.5"),
        (East,  "s3+ C2+ s5+ C5+ S4 W4 S6 W4.5 S5 W4.5 S7 W7"),
        (South, "W5 S6 W4.5 S6.5 W4.5 S7 W5 S6 s4 C6.5+ S6+"),
        (West,  "W6.5 s5.5 C5.5+ S4 P9 W5 S6 W5 S6 W6"),
    };

    static List<(char kind, bool high, float a0, float a1)> Pieces(string plan, float L)
    {
        var list = new List<(char, bool, float, float)>(); float sum = 0;
        var parts = plan.Split(' ');
        float Width(string p) => float.Parse(p.Substring(1).TrimEnd('+'), System.Globalization.CultureInfo.InvariantCulture);
        foreach (var p in parts) sum += Width(p);
        float at = 0;
        foreach (var p in parts) { float w = Width(p) * L / sum; list.Add((p[0], p.EndsWith("+"), at, at + w)); at += w; }
        return list;
    }

    void PhotoAcademic(Geo g, Vector3[] c, int floors)
    {
        var rnd = new System.Random(5);
        float h = floors * Floor;
        Vector3 In(float u, float v) => Vector3.Lerp(Vector3.Lerp(c[0], c[1], u), Vector3.Lerp(c[3], c[2], u), v);
        var yard = new[] { In(0.29f, 0.31f), In(0.71f, 0.31f), In(0.71f, 0.69f), In(0.29f, 0.69f) };
        for (int i = 0; i < 4; i++)
        {
            int j = (i + 1) % 4;
            g.Quad("Roof", c[i] + Vector3.up * h, c[j] + Vector3.up * h, yard[j] + Vector3.up * h, yard[i] + Vector3.up * h, Vector3.up);
        }
        g.Flat("Paving", yard, 0.16f);
        foreach (var y in Walls(yard))
        {
            var w = y; w.n = -y.n;                                          // seen from the yard
            Balconies(g, w, 0, w.L, floors, 3.4f, 2.2f, "Cream", rnd, false);
            Parapet(g, w, h, "Cream");
        }
        foreach (var (to, plan) in AcademicWalls)
        {
            var w = Side(c, to);
            g.Face("Cream", w, 0, w.L, 0, h, 0); Stop(w, 0, w.L, -1f, 0.65f);
            g.Box("Cream", w, 0, w.L, h, h + 0.7f, -0.25f, 0);
            g.Box("Concrete", w, 0, w.L, 0, 0.35f, 0, 0.34f);
            foreach (var (kind, high, a0, a1) in Pieces(plan, w.L))
            {
                int fl = high ? floors + 1 : floors; float H = high ? h + 3.6f : h + 1.0f, m = (a0 + a1) / 2f, wide = a1 - a0;
                if (high) { g.Box("Cream", w, a0, a1, h, H, -7f, 0); g.Box("Trim", w, a0 - 0.05f, a1 + 0.05f, H, H + 0.12f, -7.05f, 0.35f); }
                if (kind == 'S' || kind == 's') g.Box("Sandstone", w, a0, a1, 0, H, -0.02f, 0.3f);
                for (int f = 0; f < fl; f++)
                {
                    float y = f * Floor;
                    if (kind == 's') Window(g, w, m, y + 1.7f, Mathf.Min(2.2f, wide * 0.45f), 0.6f, 0.3f, "Trim", 2, rnd, false);
                    if (kind != 'W' && kind != 'C') continue;
                    float ww = wide - (kind == 'C' ? 1.2f : 0.7f);
                    if (kind == 'W')
                    {
                        Window(g, w, m, y + 0.95f, ww, 1.75f, 0.02f, "Trim", 4, rnd, false);
                        g.Box("Trim", w, m - ww / 2f, m + ww / 2f, y + 2.2f, y + 2.27f, 0.02f, 0.1f);
                    }
                    else Window(g, w, m, y + 1.4f, ww, 1.1f, 0.02f, "Trim", 3, rnd, false);
                    g.Box("Trim", w, a0, a1, y + 0.72f, y + 0.86f, 0, 0.62f);
                    g.Box("Trim", w, a0, a1, y + 2.78f, y + 2.92f, 0, 0.62f);
                }
                if (kind == 'P')                                            // west door, at the end of the drive
                {
                    g.Box("Sandstone", w, a1 - 3.2f, a1, 0, h + 1f, -0.02f, 0.3f);
                    g.Box("Glass", w, a0 + 0.6f, a1 - 0.6f, 0.35f, 2.7f, 0, 0.32f); g.Box("Trim", w, a0 + 0.3f, a1 - 0.3f, 2.7f, 2.95f, 0, 1.4f);
                }
                if (kind == 'E') Entrance(g, w, m, wide, h);
            }
        }
        for (int t = 0; t < 2; t++) WhiteTank(g, In(0.90f, 0.22f + 0.05f * t) + Vector3.up * (h + 0.05f));
    }

    /// Five white columns with golden heads, the gable with the name, glass doors and the checked floor.
    void Entrance(Geo g, Wall w, float m, float wide, float h)
    {
        const float outer = 7.2f, high = 6.3f;
        float a0 = m - wide / 2f, a1 = m + wide / 2f;
        g.Box("Sandstone", w, a0, a1, 3.4f, h + 1f, 0, 0.32f);
        foreach (float a in new[] { a0, a1 - 1.2f }) g.Box("Sandstone", w, a, a + 1.2f, 0, 3.4f, 0, 0.32f);
        g.Box("White", w, a0 + 1.2f, a1 - 1.2f, 0.6f, 3.4f, 0, 0.08f);
        foreach (float s in new[] { m - 3.6f, m + 3.6f })
        {
            g.Box("GlassLit", w, s - 2.1f, s + 2.1f, 0.6f, 2.75f, 0.05f, 0.14f);
            for (int k = 0; k <= 3; k++) g.Box("Metal", w, s - 2.1f + k * 1.4f - 0.03f, s - 2.1f + k * 1.4f + 0.03f, 0.6f, 2.75f, 0.1f, 0.18f);
            g.Box("Metal", w, s - 2.1f, s + 2.1f, 2.72f, 2.8f, 0.1f, 0.18f);
        }
        g.Box("Wood", w, m - 1.2f, m + 1.2f, 0.6f, 3.2f, 0.05f, 0.3f);
        g.Emblem(w, m - 0.55f, 2.0f, 1.1f, 0.32f, 6);
        Stop(w, a0 + 1.2f, a1 - 1.2f, 0, 2.05f);
        for (int s = 0; s < 4; s++) g.Box("Granite", w, a0 + 1.2f, a1 - 1.2f, 0, 0.6f - s * 0.15f, 0, 1.0f + s * 0.35f);
        g.Box("Wood", w, m - 3.1f, m + 3.1f, 4.35f, 5.15f, 0.3f, 0.4f);
        g.Sign(w, m - 3f, m + 3f, 4.38f, 5.12f, 0.42f, 2);
        const float cell = 1.0f;                                            // checked floor
        for (float a = a0; a < a1 - 0.5f; a += cell)
            for (float z = 2.1f; z < outer - 0.2f; z += cell)
                g.Quad((Mathf.RoundToInt((a - a0) / cell) + Mathf.RoundToInt((z - 2.1f) / cell)) % 2 == 0 ? "Granite" : "Paving",
                    w.At(a, 0.15f, z), w.At(a + cell, 0.15f, z), w.At(a + cell, 0.15f, z + cell), w.At(a, 0.15f, z + cell), Vector3.up);
        for (int k = 0; k < 5; k++)
        {
            float a = Mathf.Lerp(a0 + 0.6f, a1 - 0.6f, k / 4f);
            g.Box("White", w, a - 0.55f, a + 0.55f, 0, 0.5f, outer - 1.35f, outer - 0.25f); Stop(w, a - 0.55f, a + 0.55f, outer - 1.35f, outer - 0.25f);
            g.Tube("White", w.At(a, 0.5f, outer - 0.8f), 0.36f, high - 1.2f);
            g.Tube("Gold", w.At(a, high - 0.7f, outer - 0.8f), 0.47f, 0.5f);
            g.Box("Gold", w, a - 0.55f, a + 0.55f, high - 0.2f, high, outer - 1.35f, outer - 0.25f);
        }
        g.Box("White", w, a0 - 0.4f, a1 + 0.4f, high, high + 0.75f, 0, outer);
        g.Box("White", w, a0 - 0.7f, a1 + 0.7f, high + 0.75f, high + 0.95f, 0, outer + 0.3f);
        float y0 = high + 0.95f;
        g.Gable("White", w, a0 - 0.7f, a1 + 0.7f, y0, y0 + 2.9f, 0, outer);
        g.Gable("Wood", w, a0 + 0.3f, a1 - 0.3f, y0, y0 + 2.5f, outer, outer + 0.05f);
        g.Sign(w, m - 4.3f, m + 4.3f, y0 + 0.08f, y0 + 1.1f, outer + 0.07f, 1);
        g.Emblem(w, m - 0.5f, y0 + 1.15f, 1.0f, outer + 0.07f, 6);
    }

    /// Today: concrete frame of the new 4th floor, unfinished block walls and the scaffolding of the south and west side.
    void FourthFloor(Geo g, Vector3[] c, float h)
    {
        foreach (var (to, plan) in AcademicWalls)
        {
            var w = Side(c, to);
            float t0 = h + 3.15f, t1 = h + 3.45f; int i = 0;
            foreach (var (kind, high, a0, a1) in Pieces(plan, w.L))
            {
                if (high) continue;
                g.Box("Concrete", w, a0, a1, t0, t1, -9f, 0.25f);
                g.Box("Concrete", w, a0, a1, h + 0.02f, t0, -9f, -8.85f);
                g.Box("Concrete", w, a0 - 0.02f, a0 + 0.45f, h + 0.02f, t0, -0.4f, 0.08f);
                g.Box("Concrete", w, a0, a0 + 0.45f, h + 0.02f, t0, -8.8f, -8.3f);
                foreach (var (x, z) in new[] { (0.06f, -0.3f), (0.36f, -0.3f), (0.06f, 0f), (0.36f, 0f) }) g.Bar("Rust", w, a0 + x, t1, t1 + 0.95f, z, 0.035f);
                bool blocks = (to == South || to == West) && kind == 'S';
                if (blocks) g.Box("Blocks", w, a0 + 0.45f, a1, h + 1f, t0, -0.25f, 0.05f);
                else if (i % 2 == 0) for (float a = a0 + 1f; a < a1; a += 0.9f) g.Bar("Rust", w, a, h + 0.05f, t0, -0.9f - (a % 1.7f), 0.06f);
                i++;
            }
            if (to != South && to != West) continue;
            float s0 = to == West ? w.L * 0.42f : -0.5f, s1 = to == West ? w.L + 0.5f : w.L - 1f, sh = h + 4.4f; Stop(w, s0, s1, 0, 2.05f);
            for (float a = s0; a <= s1; a += 2.2f) foreach (float z in new[] { 0.95f, 2.0f }) g.Bar("Rust", w, a, 0, sh, z, 0.055f);
            for (float y = 1.5f; y < sh; y += 1.6f)
                foreach (float z in new[] { 0.95f, 2.0f }) g.Box("Rust", w, s0, s1, y, y + 0.05f, z - 0.025f, z + 0.025f);
        }
    }

    // ------------------------------ Dining Hall and Canteen ------------------------------

    void PhotoMess(Geo g, Vector3[] c, int floors)
    {
        var rnd = new System.Random(8);
        const float h = 4.5f;
        Wall north = Side(c, North), south = Side(c, South), east = Side(c, East), west = Side(c, West);
        g.Flat("Roof", c, h);
        foreach (var w in new[] { north, south, east, west })
        {
            g.Face("Cream", w, 0, w.L, 0, h, 0);
            Cap(g, w, 0, w.L, h, 0.4f);
            Rail(g, w, 0.3f, w.L - 0.3f, h + 0.5f, 0.45f, -0.1f, 2.5f);
            g.Box("Concrete", w, 0, w.L, 0, 0.3f, 0, 0.1f);
        }
        void Stone(Wall w, params float[] at) { for (int i = 0; i < at.Length; i += 2) g.Box("Ledger", w, at[i] * w.L, at[i + 1] * w.L, 0, h + 0.75f, -0.25f, 0.1f); }
        void Framed(Wall w, float a, float y, float width, float high)
        {
            Window(g, w, a, y, width, high, 0.06f, "White", 2, rnd, false);
            foreach (float s in new[] { a - width / 2f - 0.32f, a + width / 2f + 0.07f }) g.Box("Maroon", w, s, s + 0.25f, y - 0.3f, y + high + 0.32f, 0, 0.32f);
            foreach (float s in new[] { y - 0.32f, y + high + 0.07f }) g.Box("Maroon", w, a - width / 2f - 0.32f, a + width / 2f + 0.32f, s, s + 0.25f, 0, 0.32f);
        }
        // north: the porch with the name
        Stone(north, 0f, 0.13f, 0.95f, 1f);
        float p0 = north.L * 0.14f, p1 = north.L * 0.66f, pm = (p0 + p1) / 2f;
        g.Box("Ledger", north, p0 + 1.2f, p1, 0.5f, h, 0, 0.08f);
        Framed(north, north.L * 0.065f, 1.7f, 1.3f, 1.3f);
        foreach (float a in new[] { p0 + 1.0f, pm - 2.6f, pm + 2.6f, north.L * 0.74f, north.L * 0.88f }) Framed(north, a, 1.1f, 1.5f, 1.4f);
        g.Box("Wood", north, pm - 1.0f, pm + 1.0f, 0.5f, 2.75f, 0.05f, 0.16f);
        g.Box("Trim", north, pm - 0.02f, pm + 0.02f, 0.5f, 2.75f, 0.1f, 0.18f);
        g.Sign(north, pm - 2.0f, pm + 2.0f, 3.0f, 3.5f, 0.2f, 5);
        Stop(north, p0, p1, 0, 4.5f); Stop(north, pm - 1.7f, pm + 1.7f, 4f, 4.8f);
        g.Box("Granite", north, p0 + 0.4f, p1 - 0.2f, 0, 0.5f, 0, 4.0f);
        for (int s = 0; s < 2; s++) g.Box("Granite", north, pm - 1.7f, pm + 1.7f, 0, 0.33f - s * 0.16f, 4.0f, 4.4f + s * 0.35f);
        foreach (float a in new[] { p0, p1 - 0.7f }) g.Box("Cream", north, a, a + 0.7f, 0, h, 3.4f, 4.5f);
        g.Box("Cream", north, p0, p1, h - 0.75f, h + 0.05f, 0, 4.5f);
        g.Box("Maroon", north, p0 - 0.9f, p1 + 0.3f, h + 0.05f, h + 0.35f, 0, 5.0f);
        Rail(g, north, p0, p1, h + 0.35f, 0.5f, 4.7f, 2.5f);
        // west: three doors under one roof
        Stone(west, 0f, 0.07f, 0.31f, 0.41f, 0.6f, 0.74f, 0.96f, 1f);
        Window(g, west, west.L * 0.155f, 2.3f, 3.2f, 0.6f, 0.02f, "Trim", 4, rnd, false);
        foreach (float u in new[] { 0.665f, 0.88f }) Window(g, west, west.L * u, 2.9f, 0.8f, 0.7f, 0.11f, "White", 1, rnd, false);
        foreach (var (u, mat) in new[] { (0.44f, "Trim"), (0.565f, "White"), (0.79f, "White") }) g.Box(mat, west, west.L * u - 0.5f, west.L * u + 0.5f, 0.35f, 2.35f, 0, 0.12f);
        g.Box("Maroon", west, west.L * 0.38f, west.L * 0.86f, 2.5f, 2.65f, 0, 1.0f);
        g.Box("Concrete", west, west.L * 0.36f, west.L * 0.88f, 0, 0.35f, 0, 1.5f); Stop(west, west.L * 0.36f, west.L * 0.88f, 0, 1.5f);
        // south: the kitchen
        Stone(south, 0.17f, 0.23f, 0.47f, 0.55f);
        foreach (float u in new[] { 0.13f, 0.28f, 0.42f, 0.62f }) { Framed(south, south.L * u, 1.3f, 1.6f, 0.95f); g.Box("Trim", south, south.L * u - 0.8f, south.L * u - 0.3f, 2.85f, 3.35f, 0, 0.05f); }
        Framed(south, south.L * 0.9f, 1.5f, 0.8f, 0.8f);
        foreach (float u in new[] { 0.06f, 0.35f, 0.77f }) g.Box("White", south, south.L * u, south.L * u + 0.14f, 0, h - 0.4f, 0, 0.15f);
        Stone(east, 0.28f, 0.38f, 0.9f, 1f);
        foreach (float u in new[] { 0.33f, 0.5f, 0.66f, 0.8f }) Framed(east, east.L * u, 1.1f, 1.5f, 1.4f);
        g.Box("Wood", east, east.L * 0.15f, east.L * 0.15f + 1.1f, 0.3f, 2.4f, 0, 0.08f); g.Box("Maroon", east, east.L * 0.12f, east.L * 0.26f, 2.6f, 2.75f, 0, 1.0f);
        // sheet-metal room on the roof, over the south-west corner
        float sw = 8.5f, sd = west.L * 0.5f;
        g.Box("Sheet", south, 0, sw, h + 0.4f, h + 3.0f, -sd, 0.03f);
        g.Box("SheetRoof", south, -0.3f, sw + 0.4f, h + 3.0f, h + 3.12f, -sd - 0.3f, 0.4f);
        for (int t = 0; t < 2; t++) WhiteTank(g, north.At(2f + 2.2f * t, h + 0.05f, -3f));
    }

    void PhotoCanteen(Geo g, Vector3[] c, int floors)
    {
        Wall north = Side(c, North), south = Side(c, South), east = Side(c, East), west = Side(c, West);
        const float veranda = 4.2f; float L = north.L, D = west.L;
        g.Quad("Paving", north.At(0, 0.32f, 0), north.At(L, 0.32f, 0), north.At(L, 0.32f, -D), north.At(0, 0.32f, -D), Vector3.up);
        g.Box("Concrete", north, 0, L, 0, 0.32f, -0.15f, 0);
        var inner = Moved(north, -veranda);
        void Painted(Wall w, float a0, float a1, float top)                 // pink with grey diamonds
        {
            g.Box("Pink", w, a0, a1, 0, top, -0.2f, 0);
            float mid = 1.75f; int n = Mathf.Max(1, Mathf.RoundToInt((a1 - a0) / 2.6f)); float s = (a1 - a0) / n;
            for (int i = 0; i < n; i++)
            {
                float a = a0 + (i + 0.5f) * s;
                g.Quad("GreyBlue", w.At(a - s * 0.46f, mid, 0.02f), w.At(a, mid + 1.3f, 0.02f), w.At(a + s * 0.46f, mid, 0.02f), w.At(a, mid - 1.3f, 0.02f), w.n);
            }
        }
        Painted(south, 0, L, 3.0f);
        Painted(east, 0, D, 3.0f);
        Painted(west, 0, D - 1.2f, 3.0f);
        Painted(inner, 0, L * 0.42f, 3.0f);
        g.Box("Wood", inner, L * 0.42f, L * 0.74f, 0.32f, 3.0f, -0.5f, -0.4f);          // the counter
        g.Box("Trim", inner, L * 0.42f, L * 0.74f, 0.32f, 1.35f, -0.35f, 0.1f);
        g.Box("Pink", inner, L * 0.74f, L, 0, 3.0f, -0.2f, 0); g.Box("GreyBlue", inner, L * 0.74f, L, 1.1f, 1.7f, 0, 0.02f);
        for (int i = 0; i <= 5; i++) g.Box("Metal", north, i * (L - 0.16f) / 5f, i * (L - 0.16f) / 5f + 0.16f, 0.1f, 3.15f, -0.25f, -0.09f);
        for (int i = 0; i < 5; i++) if (i != 1) Rail(g, north, i * L / 5f + 0.2f, (i + 1) * L / 5f, 0.32f, 0.95f, -0.17f, 0.4f);
        g.Box("Metal", north, 0, L, 3.0f, 3.2f, -0.3f, -0.05f);
        // one sloping sheet roof, higher at the back
        Vector3 A(float a, float y, float z) => north.At(a, y, z);
        foreach (float d in new[] { 0f, 0.1f })
            g.Quad("SheetRoof", A(-0.8f, 3.2f + d, 1.2f), A(L + 0.8f, 3.2f + d, 1.2f), A(L + 0.8f, 4.1f + d, -D - 0.6f), A(-0.8f, 4.1f + d, -D - 0.6f), d == 0 ? Vector3.down : Vector3.up);
        g.Box("Tank", north, -0.8f, L + 0.8f, 3.14f, 3.32f, 1.15f, 1.22f);
        foreach (var (at, col) in new[] { (0.12f, "Yellow"), (0.3f, "Yellow"), (0.55f, "ClothRed"), (0.68f, "Yellow"), (0.9f, "ClothRed") })
        {
            float a = at * L;                                               // plastic chairs
            g.Box(col, north, a, a + 0.45f, 0.74f, 0.79f, -1.9f, -1.45f); g.Box(col, north, a, a + 0.45f, 0.79f, 1.2f, -1.93f, -1.88f);
            foreach (var (x, z) in new[] { (0.03f, -1.85f), (0.42f, -1.85f), (0.03f, -1.5f), (0.42f, -1.5f) }) g.Bar(col, north, a + x, 0.32f, 0.74f, z, 0.04f);
        }
    }

    // ------------------------------ only today ------------------------------

    static float[][] clear;                                                 // no trees and grass here: east, north, east, north

    static bool IsClear(float e, float n)
    {
        clear ??= new[]
        {
            new[] { -230f, -42f, -119f, 40f }, new[] { -119f, -72f, -92f, -40f }, new[] { -54f, -48f, -42f, 2f }, new[] { 22f, -52f, 96f, -8f },
            new[] { -92f, 1f, -11f, 53f }, new[] { 60f, 126f, 130f, 134f }, new[] { 268f, 66f, 300f, 110f }, new[] { 252f, 14f, 292f, 40f },
        };
        foreach (var r in clear) if (e > r[0] && e < r[2] && n > r[1] && n < r[3]) return true;
        return false;
    }

    static readonly List<(Vector3 at, Vector3 front, Vector3 size)> stops = new List<(Vector3, Vector3, Vector3)>();

    /// The player walks on the baked NavMesh, which does not know the "Today" objects: this cuts a hole into it.
    static void Stop(Wall w, float a0, float a1, float z0, float z1)
    {
        float thick = Mathf.Max(z1 - z0, 0.3f);
        stops.Add((w.At((a0 + a1) / 2f, 1f, (z0 + z1) / 2f), w.n, new Vector3(a1 - a0, 4f, thick)));
    }
    static void Stop(Vector3 at, float wide) => stops.Add((at + Vector3.up, Vector3.forward, new Vector3(wide, 4f, wide)));
    static void Stop(Vector3[] rect) { var w = Side(rect, North); Stop(w, 0, w.L, -Side(rect, East).L, 0); }

    void BuildNow()
    {
        stops.Clear();
        var ground = GameObject.Find("Ground"); var gr = ground != null ? ground.GetComponent<Renderer>() : null;     // the hill top shows the ground picture
        if (gr != null) { groundArea = gr.bounds; mats["HillTop"] = gr.sharedMaterial; } else { groundArea = new Bounds(Centre, Vector3.one * 700f); mats["HillTop"] = mats["Land"]; }
        shared = new GameObject("Today and future"); shared.transform.SetParent(transform, false); var home = shared;
        void Make(string name, Action<Geo> fill, bool shadows = true) { var g = new Geo(); fill(g); g.ToObjects(name, home.transform, mats, shadows); }
        Make("Gymkhana", g => Shed(g, Rect(-111f, -67f, -98f, -45f), 3.5f, 4.7f, true));
        Make("Shed behind the cricket net", g => Shed(g, Rect(-224f, 10f, -212f, 26f), 3.4f, 4.6f, false));
        Make("Sports", Sports);
        Make("Walls", Boundary);
        Make("Paths", Paths);
        Make("Small things", SmallThings);
        Make("Water tank", WaterTank);
        Make("Palms", Palms);
        PutStops(shared);

        now = new GameObject("Only today"); now.transform.SetParent(transform, false); home = now;
        Make("4th floor", g => FourthFloor(g, new[] { P(3740.2f, 1747.1f), P(3796.6f, 1746.1f), P(3797.7f, 1805.9f), P(3741.3f, 1806.9f) }, 3 * Floor));
        Make("New building", NewBuilding);
        Make("Blue fence", BlueFence);
        Make("Main gate", MainGate);
        Make("Young trees", g => YoungTrees(g, 1f));
        Make("Red hill", Hill);
        Make("Red hill plants", HillPlants, false);
        PutStops(now);
    }

    /// The collected stops become holes in the NavMesh while this group is shown.
    static void PutStops(GameObject group)
    {
        var parent = new GameObject("Stops").transform; parent.SetParent(group.transform, false);
        foreach (var (at, front, size) in stops)
        {
            var o = new GameObject("Stop").AddComponent<NavMeshObstacle>();
            o.transform.SetParent(parent, false); o.transform.SetPositionAndRotation(at, Quaternion.LookRotation(front));
            o.shape = NavMeshObstacleShape.Box; o.center = Vector3.zero; o.size = size; o.carveOnlyStationary = false; o.carving = true;
        }
        stops.Clear();
    }

    /// White sheet-metal hall with a low ridge along its long side.
    static void Shed(Geo g, Vector3[] c, float eaves, float ridge, bool doors)
    {
        Stop(c);
        Wall n = Side(c, North), s = Side(c, South), e = Side(c, East), w = Side(c, West);
        foreach (var x in new[] { n, s, e, w })
        {
            g.Box("White", x, 0, x.L, 0, 0.85f, -0.2f, 0.02f);
            g.Face("Sheet", x, 0, x.L, 0.85f, eaves, 0);
        }
        foreach (var x in new[] { n, s }) g.Gable("Sheet", x, 0, x.L, eaves, ridge, -0.1f, 0);
        foreach (var x in new[] { e, w })                                   // two roof sides
        {
            var up = (Vector3.up * n.L / 2f + x.n * (ridge - eaves)).normalized; float half = n.L / 2f;
            g.Quad("SheetRoof", x.At(-0.4f, eaves - 0.02f, 0.5f), x.At(x.L + 0.4f, eaves - 0.02f, 0.5f), x.At(x.L + 0.4f, ridge + 0.1f, -half), x.At(-0.4f, ridge + 0.1f, -half), up);
            g.Quad("SheetRoof", x.At(-0.4f, eaves - 0.07f, 0.5f), x.At(x.L + 0.4f, eaves - 0.07f, 0.5f), x.At(x.L + 0.4f, ridge + 0.05f, -half), x.At(-0.4f, ridge + 0.05f, -half), -up);
        }
        foreach (float u in new[] { 0.35f, 0.8f }) { var p = e.At(e.L * u, ridge - 0.1f, -n.L / 2f); g.Tube("Metal", p, 0.3f, 0.35f); g.Tube("Metal", p + Vector3.up * 0.35f, 0.42f, 0.35f); }
        if (!doors) return;
        g.Box("Metal", e, 3.2f, 5.2f, 0.05f, 2.25f, 0, 0.05f);              // closed door left, open door right
        g.Box("Trim", e, e.L - 3.2f, e.L - 2.0f, 0.05f, 2.25f, 0, 0.04f); g.Box("Metal", e, e.L - 2.0f, e.L - 1.95f, 0.05f, 2.25f, 0, 1.0f); Stop(e, e.L - 2.05f, e.L - 1.9f, 0, 1.0f);
    }

    static void Sports(Geo g)
    {
        Soil(g, -236f, -46f, -116f, 42f);
        // the courts run north-south, next to each other from Hostel A to the west
        Court(g, -136f, 3f, -122f, 33f, 4f, 't'); Court(g, -150f, 3f, -139f, 24f, 4f, 'v'); Court(g, -164f, 3f, -153f, 24f, 4f, 'v');
        Court(g, -183f, 3f, -167f, 32f, 4f, 'b'); Court(g, -204f, 3f, -187f, 33f, 7f, 'c');
    }

    /// Bare red earth with a soft, uneven edge.
    static void Soil(Geo g, float e0, float n0, float e1, float n1)
    {
        var u = Vector3.up * 0.115f;
        g.Quad01("SoilPatch", Q(e0, n0) + u, Q(e1, n0) + u, Q(e1, n1) + u, Q(e0, n1) + u, Vector3.up);
    }

    static void Court(Geo g, float e0, float n0, float e1, float n1, float high, char kind)
    {
        const float y = 0.14f; float em = (e0 + e1) / 2f, nm = (n0 + n1) / 2f;
        void Area(string mat, float a0, float b0, float a1, float b1, float up) => g.Flat(mat, Rect(a0, b0, a1, b1), y + up);
        void Line(float a0, float b0, float a1, float b1) => Area("White", Mathf.Min(a0, a1) - 0.03f, Mathf.Min(b0, b1) - 0.03f, Mathf.Max(a0, a1) + 0.03f, Mathf.Max(b0, b1) + 0.03f, 0.02f);
        void Frame(float a0, float b0, float a1, float b1) { Line(a0, b0, a1, b0); Line(a0, b1, a1, b1); Line(a0, b0, a0, b1); Line(a1, b0, a1, b1); }
        void Ring(float ce, float cn, float r, float from, float to)
        {
            Vector3 at(float t, float q) => Q(ce + Mathf.Cos(t * Mathf.Deg2Rad) * q, cn + Mathf.Sin(t * Mathf.Deg2Rad) * q) + Vector3.up * (y + 0.02f);
            for (float t = from; t < to - 1f; t += 10f) g.Quad("White", at(t, r - 0.03f), at(t, r + 0.03f), at(t + 10f, r + 0.03f), at(t + 10f, r - 0.03f), Vector3.up);
        }
        void Net(float top, float low)
        {
            var w = Face(Q(e0 + 1.7f, nm), Q(e1 - 1.7f, nm), Q(em, nm + 5f)); Stop(w, -0.1f, w.L + 0.1f, -0.1f, 0.1f);      // way round at both ends
            foreach (float a in new[] { 0f, w.L }) { g.Tube("Tank", w.At(a, 0.1f, 0), 0.06f, top * 0.55f); g.Tube("White", w.At(a, 0.1f + top * 0.55f, 0), 0.06f, top * 0.5f); }
            g.Box("White", w, 0, w.L, top - 0.07f, top, -0.01f, 0.01f); g.Face("NetThin", w, 0, w.L, low, top, 0);
        }
        if (kind == 'c')                                                    // striped lawn with a pitch
        {
            for (int i = 0; i < 9; i++) Area(i % 2 == 0 ? "TurfLight" : "TurfDark", e0 + i * (e1 - e0) / 9f, n0, e0 + (i + 1) * (e1 - e0) / 9f, n1, 0);
            Area("TurfDark", em - 1.3f, nm - 9f, em + 1.3f, nm + 9f, 0.01f);
        }
        else Area("CourtBlue", e0, n0, e1, n1, 0);
        if (kind == 'v') { Area("CourtRed", e0 + 1f, nm - 3f, e1 - 1f, nm + 3f, 0.01f); Frame(e0 + 1f, n0 + 1.2f, e1 - 1f, n1 - 1.2f); Line(e0 + 1f, nm - 3f, e1 - 1f, nm - 3f); Line(e0 + 1f, nm + 3f, e1 - 1f, nm + 3f); Line(e0 + 1f, nm, e1 - 1f, nm); Net(2.35f, 1.4f); }
        if (kind == 't')
        {
            float a0 = em - 5.5f, a1 = em + 5.5f, b0 = nm - 11.9f, b1 = nm + 11.9f;
            Frame(a0, b0, a1, b1); Line(a0 + 1.37f, b0, a0 + 1.37f, b1); Line(a1 - 1.37f, b0, a1 - 1.37f, b1);
            foreach (float s in new[] { -6.4f, 6.4f }) Line(a0 + 1.37f, nm + s, a1 - 1.37f, nm + s); Line(em, nm - 6.4f, em, nm + 6.4f); Net(1.05f, 0.15f);
        }
        if (kind == 'b')
        {
            Frame(e0 + 0.5f, n0 + 0.6f, e1 - 0.5f, n1 - 0.6f); Line(e0 + 0.5f, nm, e1 - 0.5f, nm); Ring(em, nm, 1.8f, 0, 360);
            foreach (int s in new[] { 1, -1 })
            {
                float b = s > 0 ? n0 + 0.6f : n1 - 0.6f, k = b + s * 5.8f;
                Area("CourtRed", em - 2.45f, Mathf.Min(b, k), em + 2.45f, Mathf.Max(b, k), 0.01f); Frame(em - 2.45f, Mathf.Min(b, k), em + 2.45f, Mathf.Max(b, k));
                Ring(em, k, 1.8f, s > 0 ? 0 : 180, s > 0 ? 180 : 360); Ring(em, b + s * 1.5f, 6.6f, s > 0 ? 0 : 180, s > 0 ? 180 : 360);
                // stand outside the net, board and ring over the court
                var w = Face(Q(em - 1f, b), Q(em + 1f, b), Q(em, b - s * 5f)); float o = -1.7f;
                g.Tube("White", w.At(1f, 0, o), 0.13f, 3.45f); Stop(w.At(1f, 0, o), 0.3f); g.Box("White", w, 0.88f, 1.12f, 3.25f, 3.48f, o, 1.1f);
                g.Box("White", w, 0.1f, 1.9f, 2.95f, 4.0f, 1.1f, 1.13f); g.Box("BlueGlass", w, 0.16f, 1.84f, 3.01f, 3.94f, 1.09f, 1.14f);
                g.Tube("ClothRed", w.At(1f, 3.05f, 1.38f), 0.23f, 0.03f);
            }
        }
        var c = Rect(e0 - 0.4f, n0 - 0.4f, e1 + 0.4f, n1 + 0.4f);           // green posts, rails and netting
        for (int i = 0; i < 4; i++)
        {
            var w = Face(c[i], c[(i + 1) % 4], Q(em, nm)); int k = Mathf.RoundToInt(w.L / 3.6f);
            for (int j = 0; j <= k; j++) g.Bar("NetPost", w, j * w.L / k, 0, high, 0, 0.09f);
            foreach (float r in new[] { high * 0.5f, high - 0.06f }) g.Box("NetPost", w, 0, w.L, r, r + 0.06f, -0.03f, 0.03f);
            bool door = i == 0; float d0 = door ? w.L / k : w.L, d1 = door ? 2f * w.L / k : w.L;       // way in: second field of the south side
            foreach (var (a0, a1) in new[] { (0f, d0), (d1, w.L) })
            {
                if (a1 - a0 < 0.01f) continue;
                g.Box("NetPost", w, a0, a1, 0.1f, 0.16f, -0.03f, 0.03f); g.Face("Net", w, a0, a1, 0.1f, high, 0); Stop(w, a0, a1, -0.1f, 0.1f);
            }
            if (door) g.Face("Net", w, d0, d1, high * 0.5f, high, 0);
        }
    }

    /// Concrete frame south of the road, in line with Hostel B; a smaller one next to the gate; the grey water tank.
    static void NewBuilding(Geo g)
    {
        void Frame(float e0, float n0, float e1, float n1, int nx, int nz, Func<float, int> floors)
        {
            Stop(Rect(e0, n0, e1, n1));
            var w = Side(Rect(e0, n0, e1, n1), North); float D = n1 - n0, s = w.L / nx;
            for (int i = 0; i <= nx; i++)
                for (int j = 0; j <= nz; j++)
                {
                    int f = floors((i - 0.01f) / nx); float a = i * s, z = -j * D / nz, top = f * 3.4f;
                    g.Box("Concrete", w, a - 0.22f, a + 0.22f, 0, top + (f == 1 ? 2.3f : 0.4f), z - 0.22f, z + 0.22f);
                    foreach (var (x, y) in new[] { (-0.14f, -0.14f), (0.14f, -0.14f), (-0.14f, 0.14f), (0.14f, 0.14f) }) g.Bar("Rust", w, a + x, top, top + (f == 1 ? 3.6f : 1.6f), z + y, 0.035f);
                }
            for (int i = 0; i < nx; i++)
                for (int f = 1; f <= floors((i + 0.5f) / nx); f++)
                {
                    g.Box("Concrete", w, i * s - 0.2f, (i + 1) * s + 0.2f, f * 3.4f - 0.3f, f * 3.4f, -D - 0.4f, 0.4f);
                    for (float a = i * s + 0.8f; a < (i + 1) * s; a += 1.1f) foreach (float z in new[] { -1.5f, -D * 0.5f, -D + 1.5f }) g.Bar("Rust", w, a, (f - 1) * 3.4f, f * 3.4f - 0.3f, z, 0.06f);
                }
        }
        Soil(g, 20f, -56f, 100f, -12f);
        Frame(30f, -46f, 88f, -28f, 13, 4, u => u < 0.52f ? 2 : 1);         // seen from the north: left (east) half has two floors
        Soil(g, 242f, 6f, 298f, 46f);
        Frame(254f, 16f, 290f, 34f, 8, 3, u => u < 0.2f ? 2 : 1);
    }

    static void WaterTank(Geo g)
    {
        var t = Side(Rect(8f, -118f, 15f, -111f), North); Stop(Rect(8f, -118f, 15f, -111f));
        foreach (float a in new[] { 0f, 3.3f, 6.6f }) foreach (float z in new[] { -0.4f, -3.5f, -7f }) g.Box("Concrete", t, a, a + 0.4f, 0, 4f, z, z + 0.4f);
        g.Box("GreyBlue", t, 0, 7f, 4f, 9f, -7f, 0); foreach (float z in new[] { 0f, -7f }) Rail(g, t, 0, 7f, 9f, 0.9f, z, 1.2f);
    }

    static readonly Vector2[] BlueLine =
    {
        new Vector2(23f, -30f), new Vector2(23f, -13f), new Vector2(153f, -16f), new Vector2(208f, 20f), new Vector2(222f, 25f), new Vector2(240f, 28f), new Vector2(254f, 43f), new Vector2(300f, 79f),
    };

    static void BlueFence(Geo g)
    {
        var inside = Q(100f, -60f);
        for (int i = 0; i + 1 < BlueLine.Length; i++)
        {
            var w = Face(Q(BlueLine[i].x, BlueLine[i].y), Q(BlueLine[i + 1].x, BlueLine[i + 1].y), inside);
            g.Box("BlueSheet", w, 0, w.L, -0.4f, 3.6f, -0.04f, 0.04f); Stop(w, 0, w.L, -0.2f, 0.1f);
            for (float a = 1.5f; a < w.L; a += 3.2f) g.Box("Yellow", w, a, a + 0.12f, 0, 5.6f, -0.2f, -0.06f);
        }
    }

    static void Boundary(Geo g)
    {
        // white wall with maroon pillars around the Girls Hostel, a gate to the north and to the south
        var yard = Rect(-90f, 2.5f, -12.5f, 51f);
        for (int i = 0; i < 4; i++)
        {
            var w = Face(yard[i], yard[(i + 1) % 4], Q(-50f, 27f)); int n = Mathf.RoundToInt(w.L / 4f); float s = w.L / n;
            int gate = i % 2 == 1 ? -1 : Mathf.Clamp(Mathf.FloorToInt(Vector3.Dot(Q(-44f, 0f) - w.o, w.d) / s), 0, n - 1);
            if (gate < 0) Stop(w, 0, w.L, -0.2f, 0); else { Stop(w, 0, gate * s + 0.6f, -0.2f, 0); Stop(w, (gate + 1) * s - 0.6f, w.L, -0.2f, 0); }
            for (int k = 0; k <= n; k++) g.Box("Maroon", w, k * s - 0.17f, k * s + 0.17f, 0, 2.1f, -0.2f, 0.07f);
            for (int k = 0; k < n; k++)
            {
                if (k == gate) { foreach (float a in new[] { k * s + 0.6f, (k + 1) * s - 0.65f }) { g.Box("Tank", w, a, a + 0.05f, 0.1f, 2.0f, -1.5f, -0.2f); Stop(w, a, a + 0.05f, -1.5f, -0.2f); }  // open gate, two wings
                    g.Box("White", w, k * s, k * s + 0.6f, 0, 2.4f, -0.2f, 0); g.Box("White", w, (k + 1) * s - 0.6f, (k + 1) * s, 0, 2.4f, -0.2f, 0); continue; }
                g.Box("White", w, k * s, (k + 1) * s, 0, 2.0f, -0.15f, 0); g.Box("Maroon", w, k * s, (k + 1) * s, 2.0f, 2.08f, -0.18f, 0.03f);
                Rail(g, w, k * s, (k + 1) * s, 2.05f, 0.85f, -0.07f, 0.25f);
            }
        }
        // grey boundary wall in the north
        var pts = new[] { new Vector2(-50f, 244f), new Vector2(60f, 236f), new Vector2(175f, 225f), new Vector2(236f, 140f) };
        for (int i = 0; i + 1 < pts.Length; i++)
        {
            var w = Face(Q(pts[i].x, pts[i].y), Q(pts[i + 1].x, pts[i + 1].y), Q(60f, 0f));
            g.Box("Concrete", w, 0, w.L, 0, 2.3f, -0.1f, 0.1f); Stop(w, 0, w.L, -0.1f, 0.1f); for (float a = 0; a < w.L; a += 3f) g.Box("Concrete", w, a - 0.12f, a + 0.12f, 0, 2.6f, -0.18f, 0.18f);
        }
    }

    static void MainGate(Geo g)
    {
        // Across the road from the roundabout to the highway; seen from outside: portal left, guard room right.
        Vector3 at = Q(297f, 91.5f), road = (Q(326f, 111f) - Q(240f, 52f)).normalized, side = Vector3.Cross(Vector3.up, road);
        var w = Face(at - side * 5.5f, at + side * 5.5f, at - road * 5f);
        const float b = -0.5f;
        // the two black gates are closed; the way in and out is the opening for people on foot (14.2 to 17 m)
        Stop(w, -14f, 0.6f, -0.3f, 0); Stop(w, -0.1f, 11f, -2.6f, 0); Stop(w, 11f, 14.2f, -3.2f, 0.25f); Stop(w, 17f, 17.4f, -3.2f, 0.25f); Stop(w, 17.4f, 34f, -0.3f, 0.1f);
        foreach (float a in new[] { 0f, 5.2f, 10.3f }) g.Box("Cream", w, a - 0.1f, a + 0.7f, b, 5.4f, a == 5.2f ? -0.9f : -2.6f, 0);
        g.Box("Cream", w, -0.3f, 11.3f, 5.2f, 6.3f, -2.8f, 0.3f); g.Box("Maroon", w, -0.4f, 11.4f, 6.3f, 6.4f, -2.9f, 0.4f);
        g.Box("Wood", w, -0.1f, 11.9f, 6.4f, 8.4f, -0.6f, 0.1f);
        g.Quad("Road", w.At(-9f, 0.13f, 26f), w.At(20f, 0.13f, 26f), w.At(14f, 0.13f, 0.3f), w.At(-1f, 0.13f, 0.3f), Vector3.up);   // the place in front
        g.Emblem(w, 0.3f, 6.7f, 1.4f, 0.12f, 6); g.Sign(w, 1.8f, 11.6f, 6.75f, 7.98f, 0.12f, 0);
        foreach (var (g0, g1) in new[] { (0.6f, 5.1f), (5.9f, 10.2f) })     // two black gates
        {
            g.Box("Tank", w, g0, g1, 0.1f, 0.35f, -0.5f, -0.42f); g.Box("Tank", w, g0, g1, 2.5f, 2.62f, -0.5f, -0.42f); g.Box("Metal", w, g0, g1, 1.5f, 1.8f, -0.5f, -0.41f);
            for (float a = g0; a <= g1; a += 0.16f) g.Bar("Tank", w, a, 0.1f, 2.6f, -0.46f, 0.05f);
        }
        g.Box("White", w, 11.0f, 14.2f, b, 3.9f, -3.2f, 0.25f);             // guard room and the opening for people on foot
        g.Box("Glass", w, 12f, 13.2f, 0.9f, 2.4f, 0.2f, 0.28f); g.Box("White", w, 14.2f, 17.4f, 2.8f, 3.9f, -3.2f, 0.25f); g.Box("Cream", w, 17.0f, 17.4f, b, 2.8f, -3.2f, 0.25f);
        g.Box("Maroon", w, 10.95f, 17.5f, 3.9f, 4.0f, -3.3f, 0.35f);
        g.Box("White", w, 17.4f, 34f, b, 2.7f, -0.3f, 0); g.Box("White", w, -14f, -0.1f, b, 2.7f, -0.3f, 0);
        g.Box("Concrete", w, 20.6f, 31.4f, 0.4f, 2.6f, 0, 0.08f); g.Box("Wood", w, 20.8f, 31.2f, 0.55f, 2.45f, 0, 0.12f);
        g.Emblem(w, 21.0f, 0.8f, 1.4f, 0.14f, 6); g.Sign(w, 22.6f, 31f, 0.95f, 2.0f, 0.14f, 0);
        g.Box("Wood", w, -12.5f, -2.5f, 0.6f, 2.3f, 0, 0.12f); g.Emblem(w, -12.3f, 0.85f, 1.2f, 0.14f, 6); g.Sign(w, -11f, -2.8f, 0.9f, 1.92f, 0.14f, 0);
    }

    // ------------------------------ red cut hill south of the roundabout ------------------------------
    // Edge of the cut: traced from the satellite picture (25 Dec 2025). Height: from the two "Pahaad" photos, 13 m in the north-east
    // to 19 m in the west, about 2 m unsure. The south side is a likeness: in reality the high land goes on there.
    static readonly float[] HillEdge =
    {
        136,-102, 139,-90, 139,-76, 138,-64, 144,-56, 153,-52, 163,-52, 174,-53, 179,-59, 190,-61, 202,-61, 206,-54, 206,-44, 209,-35, 215,-29, 218,-22, 216,-17,
        224,-15, 229,-17, 234,-21, 242,-20, 250,-17, 258,-14, 266,-12, 274,-8, 284,-6, 290,-7, 292,-18, 296,-32, 298,-43, 290,-46, 284,-55, 276,-60, 270,-70,
        263,-78, 259,-88, 257,-95, 259,-104, 262,-112, 266,-118,
    };
    static readonly Vector2[] HillRidge = { new Vector2(160, -128), new Vector2(200, -135), new Vector2(240, -132) };
    static readonly Vector2[] HillFoot = { new Vector2(112, -128), new Vector2(135, -178), new Vector2(200, -192), new Vector2(262, -182), new Vector2(292, -140) };
    static readonly List<Vector3[]> hillTop = new List<Vector3[]>();        // triangles: east, height, north

    static float HillPlane(float e) => 13f + (290f - e) * 0.04f;

    /// Height of the ground here: 0, or the top of the hill.
    static float HillHeight(float e, float n)
    {
        foreach (var t in hillTop)
        {
            float d = (t[1].z - t[2].z) * (t[0].x - t[2].x) + (t[2].x - t[1].x) * (t[0].z - t[2].z); if (Mathf.Abs(d) < 1e-4f) continue;
            float a = ((t[1].z - t[2].z) * (e - t[2].x) + (t[2].x - t[1].x) * (n - t[2].z)) / d, b = ((t[2].z - t[0].z) * (e - t[2].x) + (t[0].x - t[2].x) * (n - t[2].z)) / d;
            if (a >= -1e-3f && b >= -1e-3f && a + b <= 1.001f) return a * t[0].y + b * t[1].y + (1 - a - b) * t[2].y;
        }
        return 0f;
    }

    static float Cross(Vector2 a, Vector2 b, Vector2 c) => (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);

    /// The cut from its west end to its east end, in steps of about 3 m, slightly uneven.
    static List<Vector3> HillRim()
    {
        var rnd = new System.Random(8); var rim = new List<Vector3>(); int n = HillEdge.Length / 2;
        var pts = new List<Vector3> { new Vector3(HillFoot[0].x, 0, HillFoot[0].y) };
        for (int i = 0; i < n; i++) pts.Add(new Vector3(HillEdge[2 * i], HillPlane(HillEdge[2 * i]), HillEdge[2 * i + 1]));
        pts.Add(new Vector3(HillFoot[4].x, 0, HillFoot[4].y));
        for (int i = 0; i + 1 < pts.Count; i++)
        {
            Vector3 a = pts[i], b = pts[i + 1], f = b - a; f.y = 0; int k = Mathf.Max(1, Mathf.RoundToInt(f.magnitude / 3f)); var side = new Vector3(-f.z, 0, f.x).normalized;
            for (int j = 0; j < k; j++) rim.Add(Vector3.Lerp(a, b, j / (float)k) + (j == 0 ? Vector3.zero : side * ((float)rnd.NextDouble() - 0.5f) * 0.9f));
        }
        rim.Add(pts[pts.Count - 1]); return rim;
    }

    static void Hill(Geo g)
    {
        hillTop.Clear();
        var rim = HillRim(); int west = Mathf.RoundToInt((new Vector2(136, -102) - HillFoot[0]).magnitude / 3f), east = rim.Count - 1 - Mathf.RoundToInt((new Vector2(266, -118) - HillFoot[4]).magnitude / 3f);

        // flat top: cut off one ear after the other
        var ring = new List<Vector2>(); for (int i = west; i <= east; i++) ring.Add(new Vector2(rim[i].x, rim[i].z));
        for (int i = HillRidge.Length - 1; i >= 0; i--) ring.Add(HillRidge[i]);
        Vector3 Up(Vector2 p) => new Vector3(p.x, HillPlane(p.x), p.y);
        for (int guard = 0; ring.Count > 2 && guard < 2000; guard++)
        {
            bool cut = false;
            for (int i = 0; i < ring.Count && !cut; i++)
            {
                Vector2 a = ring[(i + ring.Count - 1) % ring.Count], b = ring[i], c = ring[(i + 1) % ring.Count];
                if (Cross(a, b, c) >= 0) continue;                          // the ring runs clockwise
                bool free = true; foreach (var p in ring) if (p != a && p != b && p != c && Cross(a, b, p) <= 0 && Cross(b, c, p) <= 0 && Cross(c, a, p) <= 0) { free = false; break; }
                if (!free) continue;
                hillTop.Add(new[] { Up(a), Up(b), Up(c) }); ring.RemoveAt(i); cut = true;
            }
            if (!cut) { Debug.LogError("CampusLook: hill top not closed"); break; }
        }
        // gentle south side, with the wings to both ends of the cut
        var ridge = new List<Vector3> { rim[west] }; foreach (var p in HillRidge) ridge.Add(Up(p)); ridge.Add(rim[east]);
        for (int i = 0; i + 1 < ridge.Count; i++)
        {
            Vector3 f0 = new Vector3(HillFoot[i].x, 0, HillFoot[i].y), f1 = new Vector3(HillFoot[i + 1].x, 0, HillFoot[i + 1].y);
            hillTop.Add(new[] { ridge[i], ridge[i + 1], f1 }); hillTop.Add(new[] { ridge[i], f1, f0 });
        }
        foreach (var t in hillTop)
        {
            Vector3 a = Q(t[0].x, t[0].z) + Vector3.up * t[0].y, b = Q(t[1].x, t[1].z) + Vector3.up * t[1].y, c = Q(t[2].x, t[2].z) + Vector3.up * t[2].y;
            var n = Vector3.Cross(b - a, c - a).normalized; g.GroundPiece("HillTop", a, b, c, n.y < 0 ? -n : n);
        }

        // the cut face: five rows, steep above, loose soil at the foot
        var rnd = new System.Random(5); float[] down = { 0f, 0.12f, 0.5f, 0.85f, 1f }, outw = { 0f, 0.35f, 1.0f, 1.7f, 3.4f };
        var rows = new Vector3[rim.Count, 5]; var along = new float[rim.Count];
        for (int i = 0; i < rim.Count; i++)
        {
            var f = rim[Mathf.Min(i + 1, rim.Count - 1)] - rim[Mathf.Max(i - 1, 0)]; var o = new Vector3(-f.z, 0, f.x).normalized;       // left of a clockwise ring is outside
            if (i > 0) along[i] = along[i - 1] + new Vector2(rim[i].x - rim[i - 1].x, rim[i].z - rim[i - 1].z).magnitude;
            for (int r = 0; r < 5; r++)
            {
                float s = rim[i].y / 14f, wob = r == 0 ? 0 : ((float)rnd.NextDouble() - 0.5f) * 0.9f * s; var p = rim[i] + o * (outw[r] * s + wob);
                rows[i, r] = Q(p.x, p.z) + Vector3.up * (r == 4 ? -0.2f : rim[i].y * (1 - down[r]));
            }
        }
        for (int i = 0; i + 1 < rim.Count; i++)
            for (int r = 0; r < 4; r++) g.CliffPiece("Cliff", rows[i, r], rows[i + 1, r], rows[i + 1, r + 1], rows[i, r + 1], along[i], along[i + 1], Q(rim[i].z - rim[i + 1].z, rim[i + 1].x - rim[i].x) - Q(0, 0));

        // the player walks around it: thin stops along the outline, thick ones inside
        var line = new List<Vector2>(); for (int i = 0; i < rim.Count - 1; i += 3) line.Add(new Vector2(rim[i].x, rim[i].z));
        int foot = line.Count; for (int i = 4; i > 0; i--) line.Add(HillFoot[i]);
        for (int i = 0; i < line.Count; i++)
        {
            Vector2 a = line[i], b = line[(i + 1) % line.Count], o = new Vector2(a.y - b.y, b.x - a.x).normalized, m = (a + b) / 2f - o * 5f;
            var w = new Wall(Q(a.x, a.y), Q(b.x, b.y), Q(m.x, m.y)); Stop(w, -2.5f, w.L + 2.5f, -1f, i >= foot && i < line.Count - 1 ? 0.3f : 5.4f);
        }
        for (float n = -188f; n < -8f; n += 6f)
        {
            var hit = new List<float>();
            for (int i = 0; i < line.Count; i++) { Vector2 a = line[i], b = line[(i + 1) % line.Count]; if (a.y > n != b.y > n) hit.Add(a.x + (n - a.y) / (b.y - a.y) * (b.x - a.x)); }
            hit.Sort();
            for (int i = 0; i + 1 < hit.Count; i += 2) if (hit[i + 1] - hit[i] > 4f) Stop(Rect(hit[i] + 1f, n - 3.2f, hit[i + 1] - 1f, n + 3.2f));
        }
    }

    /// Dry grass on the edge, bushes where the photos show them.
    static void HillPlants(Geo g)
    {
        var rnd = new System.Random(6); float R() => (float)rnd.NextDouble(); var rim = HillRim();
        for (int i = 0; i + 1 < rim.Count; i++)
        {
            if (rim[i].y < 8f) continue;
            var f = rim[i + 1] - rim[i]; var inward = new Vector3(f.z, 0, -f.x).normalized;
            for (int k = 0; k < 7; k++)
            {
                var p = rim[i] + f * R() + inward * (0.25f + R() * R() * 5f); if (HillHeight(p.x, p.z) < 6f) continue;
                g.Tuft("Grass", Q(p.x, p.z) + Vector3.up * (HillHeight(p.x, p.z) - 0.05f), 0.8f + R() * 0.7f, 0.35f + R() * 0.6f, R() * 180f);
            }
        }
        void Bush(float e, float n, float size) { Stop(Q(e, n), 0.35f); g.Tree(Q(e, n) + Vector3.up * (HillHeight(e, n) - size * 0.42f), size, rnd); }
        foreach (var (e, n) in new[] { (217f, -20f), (221f, -18f), (225f, -19f), (229f, -21f), (214f, -33f), (219f, -25f), (258f, -18f), (280f, -11f), (150f, -58f), (158f, -57f), (166f, -58f), (186f, -65f) }) Bush(e, n, 2.6f + R() * 1.4f);
        foreach (var (e, n) in new[] { (236f, -13f), (241f, -12f), (246f, -10f), (262f, -5f), (184f, -51f), (192f, -52f), (199f, -50f), (203f, -28f) }) Bush(e, n, 2.2f + R() * 1.2f);
    }

    static void Paths(Geo g)
    {
        g.Flat("Paver", Rect(-51f, -42f, -44.8f, -5.5f), 0.125f);           // Hostel B - road
        g.Flat("Paver", Rect(-98f, -8f, -90f, 0f), 0.125f);
        foreach (float e in new[] { -57.5f, -55f }) { var w = Side(Rect(e, -44f, e + 0.25f, -8f), East); g.Box("Concrete", w, 0, w.L, 0, 0.3f, -0.25f, 0); Stop(w, 0, w.L, -0.25f, 0); }
        g.Flat("Road", Rect(0f, 94.5f, 66f, 100f), 0.12f);                  // drive to the west door
        g.Flat("Road", Rect(12f, 143f, 40f, 205f), 0.12f);                  // parking
        g.Flat("TurfDark", Rect(76f, 131.8f, 112f, 135.6f), 0.13f);          // lawn and hedges in front of the Academic Block
        foreach (var (e, n) in new[] { (76f, 131.4f), (100f, 131.4f), (76f, 135.4f), (90f, 135.4f), (101f, 135.4f) }) { var w = Side(Rect(e, n, e + 11f, n + 0.7f), North); g.Box("Hedge", w, 0, w.L, 0, 0.65f, -0.7f, 0); Stop(w, 0, w.L, -0.7f, 0); }
    }

    static void SmallThings(Geo g)
    {
        // green and blue bin in one frame, camera pole behind (corner south-west of the roundabout, and near the courts)
        void Bins(float e, float n, Vector3 to, bool pole)
        {
            var w = Side(Rect(e, n, e + 1.4f, n + 1.4f), to); Stop(w, 0, 1.4f, pole ? -1.4f : -0.3f, 0.3f);
            foreach (float a in new[] { 0f, 0.7f, 1.4f }) g.Bar("Tank", w, a, 0, 1.25f, 0, 0.05f);
            g.Box("Tank", w, 0, 1.4f, 1.22f, 1.27f, -0.03f, 0.03f);
            foreach (var (a, m) in new[] { (0.08f, "BinGreen"), (0.78f, "BinBlue") }) { g.Box(m, w, a + 0.04f, a + 0.5f, 0.12f, 0.95f, -0.24f, 0.24f); g.Box(m, w, a, a + 0.54f, 0.95f, 1.2f, -0.29f, 0.29f); g.Box("Tank", w, a + 0.12f, a + 0.42f, 1.0f, 1.12f, 0.28f, 0.3f); }
            if (!pole) return;
            g.Tube("White", w.At(0.9f, 0, -1.2f), 0.09f, 4.8f); g.Box("White", w, 0.45f, 1.25f, 1.9f, 2.4f, -1.4f, -0.95f);
            foreach (float s in new[] { -0.55f, 0.4f }) { g.Box("White", w, 0.9f, 0.9f + s, 4.4f, 4.48f, -1.24f, -1.16f); g.Box("White", w, 0.9f + s, 0.9f + s + 0.16f, 4.25f, 4.6f, -1.3f, -1.0f); }
        }
        Bins(202f, 45f, East, true); Bins(-124f, -12f, West, false); Bins(284f, 92f, South, false);
        var p = Side(Rect(9f, 141f, 10.4f, 142f), South);                   // parking board
        g.Tube("ClothRed", p.At(0.7f, 0, -0.1f), 0.05f, 2.9f); Stop(p, 0.05f, 1.35f, -0.2f, 0); g.Box("White", p, 0.05f, 1.35f, 1.75f, 3.05f, -0.03f, 0); g.Emblem(p, 0.1f, 1.8f, 1.2f, 0.02f, 7);
    }

    /// Young trees along the campus roads, as in the photos (places are a likeness).
    static void YoungTrees(Geo g, float size)
    {
        var rnd = new System.Random(21); float R() => (float)rnd.NextDouble();
        foreach (var (e0, n0, e1, n1) in new[]
        {
            (6f, 16f, 6f, 88f), (6f, 106f, 6f, 130f), (-13f, 60f, -13f, 134f), (12f, 90f, 56f, 90f), (12f, 104.5f, 56f, 104.5f), (12f, 14f, 146f, 14f),
            (46f, 148f, 166f, 148f), (136f, 131f, 160f, 131f), (164f, 124f, 200f, 70f), (180f, 136f, 216f, 82f), (158f, 18f, 200f, 44f),
        })
        {
            float L = Mathf.Sqrt((e1 - e0) * (e1 - e0) + (n1 - n0) * (n1 - n0));
            for (float a = 0; a <= L; a += 8f + R() * 4f)
            {
                float t = a / L; var at = Q(Mathf.Lerp(e0, e1, t) + R() * 2f - 1f, Mathf.Lerp(n0, n1, t) + R() * 2f - 1f); Stop(at, 0.3f); g.Tree(at, (2.3f + R() * 1.7f) * size, rnd);
            }
        }
    }

    /// Coconut palms behind the north wall, and the wide flat tree next to them.
    static void Palms(Geo g)
    {
        var rnd = new System.Random(4); float R() => (float)rnd.NextDouble();
        for (int i = 0; i < 24; i++) { var at = Q(-62f + i * 6.4f + R() * 4f, 250f + R() * 24f); Stop(at, 0.4f); g.Palm(at, 7f + R() * 5f, rnd); }
        foreach (var (e, n) in new[] { (24f, 214f), (48f, 219f) }) { Stop(Q(e, n), 0.4f); g.Palm(Q(e, n), 10f, rnd); }
    }

    partial class Geo
    {
        /// One row of signs.jpg (8 rows from the top). The wall must come from Face(), or the text is mirrored.
        public void Sign(Wall w, float a0, float a1, float y0, float y1, float z, int row) => Picture(w, a0, a1, y0, y1, z, row, 1f);
        public void Emblem(Wall w, float a, float y, float size, float z, int row) => Picture(w, a, a + size, y, y + size, z, row, 0.125f);

        void Picture(Wall w, float a0, float a1, float y0, float y1, float z, int row, float u1)
        {
            float v1 = 1f - row / 8f - 0.002f, v0 = 1f - (row + 1) / 8f + 0.002f;
            Quad("Signs", w.At(a0, y0, z), w.At(a1, y0, z), w.At(a1, y1, z), w.At(a0, y1, z), w.n, new Vector2(0, v0), new Vector2(u1, v0), new Vector2(u1, v1), new Vector2(0, v1));
        }

        /// Triangle that shows the same satellite picture as the ground below it.
        public void GroundPiece(string mat, Vector3 a, Vector3 b, Vector3 c, Vector3 n)
        {
            Vector2 U(Vector3 p) => new Vector2((groundArea.max.x - p.x) / groundArea.size.x, (groundArea.max.z - p.z) / groundArea.size.z);
            Quad(mat, a, b, c, c, n, U(a), U(b), U(c), U(c));
        }

        /// a, b above, c, d below; the picture runs along the cut and with the height.
        public void CliffPiece(string mat, Vector3 a, Vector3 b, Vector3 c, Vector3 d, float u0, float u1, Vector3 outside)
        {
            var n = Vector3.Cross(b - a, d - a).normalized; outside = outside.normalized; if (Vector3.Dot(n, outside) < 0) n = -n;
            n = (n + outside * 1.5f).normalized;                          // softer light on the uneven face
            Quad(mat, a, b, c, d, n, new Vector2(u0, a.y), new Vector2(u1, b.y), new Vector2(u1, c.y), new Vector2(u0, d.y));
        }

        /// Triangle on top of a wall with its two roof sides.
        public void Gable(string mat, Wall w, float a0, float a1, float y0, float y1, float z0, float z1)
        {
            float m = (a0 + a1) / 2f; Vector2 U(float a, float y) => new Vector2(a, y);
            foreach (var (z, n) in new[] { (z1, w.n), (z0, -w.n) })
                Quad(mat, w.At(a0, y0, z), w.At(a1, y0, z), w.At(m, y1, z), w.At(m, y1, z), n, U(a0, y0), U(a1, y0), U(m, y1), U(m, y1));
            foreach (float a in new[] { a0, a1 })
            {
                var n = (Vector3.up * (m - a0) + (a == a0 ? -w.d : w.d) * (y1 - y0)).normalized;
                Quad(mat, w.At(a, y0, z0), w.At(a, y0, z1), w.At(m, y1, z1), w.At(m, y1, z0), n, U(z0, 0), U(z1, 0), U(z1, m - a0), U(z0, m - a0));
            }
        }

        public void Palm(Vector3 at, float h, System.Random rnd)
        {
            float R() => (float)rnd.NextDouble();
            var lean = new Vector3(R() - .5f, 0, R() - .5f) * 0.9f; Vector3 p = at;
            for (int i = 0; i < 4; i++) { Tube("Bark", p, 0.17f - i * 0.02f, h / 4f + 0.05f); p += Vector3.up * (h / 4f) + lean * (0.1f + i * 0.12f); }
            for (int i = 0; i < 17; i++)
            {
                float t = i * 137.5f * Mathf.Deg2Rad, rise = Mathf.Lerp(1.1f, -0.5f, i / 16f), len = 3.3f + R() * 0.8f;
                var dir = new Vector3(Mathf.Cos(t), 0, Mathf.Sin(t)); var side = new Vector3(-dir.z, 0, dir.x) * 0.75f;
                Vector3 At(float s) => p + dir * (len * s * 0.9f) + Vector3.up * (len * (rise * s - 0.95f * s * s));
                for (int k = 0; k < 3; k++)
                {
                    float s0 = k / 3f, s1 = (k + 1) / 3f;
                    Quad("Palm", At(s0) - side, At(s1) - side, At(s1) + side, At(s0) + side, (dir * 0.4f + Vector3.up).normalized,
                        new Vector2(s0, 0), new Vector2(s1, 0), new Vector2(s1, 1), new Vector2(s0, 1));
                }
            }
        }
    }
}
