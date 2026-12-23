// SimpleProps.cs - ready-made simple models (dustbin, bench, street light, sign board, chair) for
// objects measured with the phone app, so they appear in the game without making a prefab first.
// A prefab set in CampusSpawner > Prefabs always wins over these.
// Uses the material Assets/Resources/PropMat.mat (so its shader is included in web builds).

using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;

public static class SimpleProps
{
    static readonly Color Green = new Color(0.10f, 0.42f, 0.22f), Steel = new Color(0.55f, 0.57f, 0.60f),
        Dark = new Color(0.16f, 0.17f, 0.19f), Wood = new Color(0.45f, 0.29f, 0.16f),
        Lamp = new Color(1.00f, 0.95f, 0.75f), Blue = new Color(0.10f, 0.25f, 0.55f);

    /// Whole-word search, so "street light" is NOT a "tree". A plural s is accepted.
    public static bool HasWord(string label, string word)
    {
        return !string.IsNullOrEmpty(label) && !string.IsNullOrEmpty(word) &&
               Regex.IsMatch(label, @"\b" + Regex.Escape(word.Trim()) + @"s?\b", RegexOptions.IgnoreCase);
    }

    static bool Any(string label, params string[] words)
    {
        foreach (var w in words) if (HasWord(label, w)) return true;
        return false;
    }

    /// Names people use for trees without writing "tree".
    public static bool IsTreeName(string label) =>
        Any(label, "neem", "peepal", "banyan", "mango", "ashoka", "gulmohar", "palm", "coconut", "ped");

    /// Builds the model with its base at (0,0,0), or returns null for a name we have no model for.
    public static GameObject Create(string label, float heightM)
    {
        Action<Transform, float> build; float normal, min, max;
        if (Any(label, "dustbin", "bin", "trash", "garbage", "kooda")) { build = Dustbin; normal = 0.95f; min = 0.4f; max = 1.8f; }
        else if (Any(label, "bench")) { build = Bench; normal = 0.85f; min = 0.4f; max = 1.3f; }
        else if (Any(label, "chair", "kursi")) { build = Chair; normal = 0.90f; min = 0.5f; max = 1.3f; }
        else if (Any(label, "light", "streetlight", "lamp", "pole", "khamba")) { build = StreetLight; normal = 6f; min = 2f; max = 14f; }
        else if (Any(label, "sign", "signboard", "board")) { build = Sign; normal = 2.2f; min = 0.8f; max = 5f; }
        else return null;

        var go = new GameObject("Prop");
        // A height far from normal is a measuring mistake: use the normal height then.
        build(go.transform, heightM >= min && heightM <= max ? heightM : normal);
        return go;
    }

    static void Dustbin(Transform t, float h)
    {
        Tube(t, 0, h * 0.08f, 0, h * 0.28f, h * 0.80f, Green);
        Tube(t, 0, h * 0.88f, 0, h * 0.31f, h * 0.12f, Dark);
        Tube(t, 0, 0, 0, h * 0.22f, h * 0.08f, Dark);
    }

    static void Bench(Transform t, float h)
    {
        float w = 1.5f, d = 0.45f, seat = h * 0.52f;
        Box(t, 0, seat, 0, w, 0.05f, d, Wood);
        Box(t, 0, h * 0.72f, -d / 2f, w, h * 0.28f, 0.04f, Wood);
        foreach (float x in new[] { -w * 0.42f, w * 0.42f })
        {
            Box(t, x, 0, d * 0.40f, 0.05f, seat, 0.05f, Dark);
            Box(t, x, 0, -d * 0.44f, 0.05f, h * 0.98f, 0.05f, Dark);
        }
    }

    static void Chair(Transform t, float h)
    {
        float w = 0.45f, seat = h * 0.5f;
        Box(t, 0, seat, 0, w, 0.04f, w, Blue);
        Box(t, 0, h * 0.65f, -w / 2f, w, h * 0.35f, 0.03f, Blue);
        foreach (float x in new[] { -w * 0.43f, w * 0.43f })
        {
            Box(t, x, 0, w * 0.43f, 0.03f, seat, 0.03f, Steel);
            Box(t, x, 0, -w * 0.46f, 0.03f, h * 0.95f, 0.03f, Steel);
        }
    }

    static void StreetLight(Transform t, float h)
    {
        Tube(t, 0, 0, 0, 0.14f, 0.35f, Dark);
        Tube(t, 0, 0.35f, 0, 0.06f, h - 0.35f, Steel);
        Box(t, 0, h - 0.10f, 0.55f, 0.06f, 0.06f, 1.10f, Steel);
        Box(t, 0, h - 0.16f, 1.10f, 0.22f, 0.08f, 0.50f, Dark);
        Box(t, 0, h - 0.18f, 1.10f, 0.18f, 0.02f, 0.44f, Lamp);
    }

    static void Sign(Transform t, float h)
    {
        Box(t, -0.45f, 0, 0, 0.06f, h, 0.06f, Steel);
        Box(t, 0.45f, 0, 0, 0.06f, h, 0.06f, Steel);
        Box(t, 0, h * 0.60f, 0.05f, 1.10f, h * 0.38f, 0.03f, Blue);
    }

    // ----- parts: (x, y, z) is the centre of the part's bottom face -----
    public static void Box(Transform t, float x, float y, float z, float w, float h, float d, Color c) =>
        Part(t, new Vector3(x, y, z), new Vector3(w, h, d), c, false);

    static void Tube(Transform t, float x, float y, float z, float r, float h, Color c) =>
        Part(t, new Vector3(x, y, z), new Vector3(r * 2f, h, r * 2f), c, true);

    static void Part(Transform parent, Vector3 pos, Vector3 size, Color c, bool round)
    {
        var go = new GameObject("part");
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        go.transform.localScale = size;
        go.AddComponent<MeshFilter>().sharedMesh = SharedMesh(round);
        go.AddComponent<MeshRenderer>().sharedMaterial = Paint(c);
    }

    static readonly Dictionary<Color, Material> paints = new Dictionary<Color, Material>();
    static Material Paint(Color c)
    {
        if (paints.TryGetValue(c, out var m) && m != null) return m;
        var source = Resources.Load<Material>("PropMat");
        if (source == null) { Debug.LogError("SimpleProps: Assets/Resources/PropMat.mat is missing"); return null; }
        m = new Material(source) { name = "Prop paint" };
        m.SetColor("_BaseColor", c);
        paints[c] = m;
        return m;
    }

    static Mesh boxMesh, tubeMesh;
    static Mesh SharedMesh(bool round)
    {
        if (round ? tubeMesh != null : boxMesh != null) return round ? tubeMesh : boxMesh;
        var v = new List<Vector3>(); var n = new List<Vector3>(); var tri = new List<int>();
        Prism(round ? 20 : 4, round, v, n, tri);
        var m = new Mesh { name = round ? "Prop tube" : "Prop box" };
        m.SetVertices(v); m.SetNormals(n); m.SetTriangles(tri, 0);
        m.RecalculateBounds();
        if (round) tubeMesh = m; else boxMesh = m;
        return m;
    }

    /// Unit prism (1 x 1 x 1, base at y = 0): 4 sides = box, many sides = tube.
    public static void Prism(int sides, bool smooth, List<Vector3> v, List<Vector3> n, List<int> tri)
    {
        float r = smooth ? 0.5f : 0.70710678f;                 // box: corners at +-0.5
        Vector3 P(int i, float y)
        {
            double a = 2 * Math.PI * (i + 0.5) / sides;
            return new Vector3((float)Math.Cos(a) * r, y, (float)Math.Sin(a) * r);
        }
        for (int i = 0; i < sides; i++)
        {
            Vector3 a = P(i, 0), b = P(i + 1, 0), c = P(i + 1, 1), d = P(i, 1);
            var flat = new Vector3(a.x + b.x, 0, a.z + b.z).normalized;
            int k = v.Count;
            v.Add(a); v.Add(b); v.Add(c); v.Add(d);
            var na = smooth ? new Vector3(a.x, 0, a.z).normalized : flat;
            var nb = smooth ? new Vector3(b.x, 0, b.z).normalized : flat;
            n.Add(na); n.Add(nb); n.Add(nb); n.Add(na);
            tri.AddRange(new[] { k, k + 2, k + 1, k, k + 3, k + 2 });
        }
        foreach (int y in new[] { 0, 1 })
        {
            int k = v.Count;
            for (int i = 0; i < sides; i++) { v.Add(P(i, y)); n.Add(y == 1 ? new Vector3(0, 1, 0) : new Vector3(0, -1, 0)); }
            for (int i = 1; i < sides - 1; i++)
                tri.AddRange(y == 1 ? new[] { k, k + i + 1, k + i } : new[] { k, k + i, k + i + 1 });
        }
    }
}
