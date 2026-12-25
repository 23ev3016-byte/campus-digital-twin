// CampusLookTools.cs - Unity menu "Campus > 3. Make look materials" and test pictures of CampusLook.
// Test pictures without opening the Editor window:
//   Unity.exe -batchmode -projectPath ... -executeMethod CampusLookTools.Shots -shotDir <folder>   (scene is not saved)

using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class CampusLookTools
{
    const string Dir = "Assets/Resources/Look/";

    [MenuItem("Campus/3. Make look materials")]
    public static void MakeMaterials()
    {
        foreach (var f in new[] { "sky_day.jpg", "sky_sunset.jpg", "sky_night.jpg", "stone.jpg", "brick.jpg", "plaster.jpg", "land.jpg", "grass.png", "leaves.png", "glow.png",
            "sandstone.jpg", "ledger.jpg", "paver.jpg", "soilpatch.png", "road.jpg", "sheet.jpg", "signs.jpg", "palm.png", "cliff.jpg" })
        {
            if (!(AssetImporter.GetAtPath(Dir + f) is TextureImporter imp)) { Debug.LogError("CAMPUS missing " + f); continue; }
            bool sky = f.StartsWith("sky");
            imp.mipmapEnabled = !sky; imp.wrapMode = sky || f.EndsWith("png") ? TextureWrapMode.Clamp : TextureWrapMode.Repeat;
            imp.anisoLevel = 4; imp.alphaIsTransparency = f.EndsWith("png");
            imp.mipMapsPreserveCoverage = f == "grass.png" || f == "leaves.png" || f == "palm.png"; imp.alphaTestReferenceValue = 0.4f;
            imp.SaveAndReimport();
        }
        var none = new Vector2(1, 1);
        Lit("White", new Color(0.90f, 0.89f, 0.86f), "plaster.jpg", none / 4f, 0.15f);
        Lit("Cream", new Color(0.93f, 0.86f, 0.72f), "plaster.jpg", none / 4f, 0.12f);
        Lit("Beige", new Color(0.86f, 0.74f, 0.65f), "plaster.jpg", none / 4f, 0.12f);
        Lit("Tower", new Color(0.72f, 0.55f, 0.46f), "plaster.jpg", none / 4f, 0.12f);
        Lit("Roof", new Color(0.68f, 0.66f, 0.62f), "plaster.jpg", none / 9f, 0.05f);
        Lit("Paving", new Color(0.70f, 0.60f, 0.52f), "plaster.jpg", none / 6f, 0.1f);
        Lit("Concrete", new Color(0.62f, 0.61f, 0.58f), "plaster.jpg", none / 3f, 0.1f);
        Lit("Stone", Color.white, "stone.jpg", none / 5.6f, 0.2f);
        Lit("Brick", Color.white, "brick.jpg", new Vector2(1 / 4.1f, 1 / 2.6f), 0.12f);
        Lit("Land", Color.white, "land.jpg", none / 170f, 0f);
        Lit("Trim", new Color(0.17f, 0.11f, 0.09f), null, none, 0.35f);
        Lit("Maroon", new Color(0.33f, 0.13f, 0.13f), null, none, 0.3f);
        Lit("Door", new Color(0.32f, 0.21f, 0.14f), null, none, 0.3f);
        Lit("Metal", new Color(0.82f, 0.82f, 0.80f), null, none, 0.4f);
        Lit("Bars", new Color(0.82f, 0.82f, 0.80f), null, none, 0.3f);
        Lit("Tank", new Color(0.05f, 0.05f, 0.055f), null, none, 0.45f);
        Lit("ClothRed", new Color(0.62f, 0.14f, 0.16f), null, none, 0.05f);
        Lit("ClothBlue", new Color(0.16f, 0.30f, 0.55f), null, none, 0.05f);
        Lit("Glass", new Color(0.07f, 0.10f, 0.13f), null, none, 0.93f);
        Emit(Lit("GlassLit", new Color(0.09f, 0.12f, 0.15f), null, none, 0.92f));
        Emit(Lit("Lamp", new Color(0.95f, 0.93f, 0.85f), null, none, 0.3f));

        Lit("Bark", new Color(0.36f, 0.28f, 0.21f), "plaster.jpg", none, 0f);
        Lit("Road", Color.white, "road.jpg", none / 6f, 0.1f);
        // from the photos of 25 December 2026
        Lit("Sandstone", Color.white, "sandstone.jpg", new Vector2(1 / 5.6f, 1 / 13f), 0.15f);
        Lit("Ledger", new Color(0.88f, 0.87f, 0.92f), "ledger.jpg", new Vector2(1 / 3f, 1 / 4.6f), 0.1f);
        Lit("Paver", new Color(0.88f, 0.86f, 0.90f), "paver.jpg", none / 5f, 0.1f);
        Glassy(Lit("SoilPatch", Color.white, "soilpatch.png", none, 0f)); AssetDatabase.LoadAssetAtPath<Material>(Dir + "SoilPatch.mat").renderQueue = 2900;
        var soil = Mat("SoilPatch", "Universal Render Pipeline/Lit");                       // same fine grain as the ground
        soil.SetTexture("_DetailAlbedoMap", AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/ground_detail.png")); soil.SetTextureScale("_DetailAlbedoMap", Vector2.one * 24f); soil.EnableKeyword("_DETAIL_MULX2");
        Lit("Cliff", Color.white, "cliff.jpg", none / 16f, 0f);
        Lit("Sheet", new Color(0.93f, 0.91f, 0.86f), "sheet.jpg", none, 0.3f);
        Lit("SheetRoof", new Color(0.86f, 0.87f, 0.86f), "sheet.jpg", none, 0.35f);
        Lit("BlueSheet", new Color(0.20f, 0.46f, 0.82f), "sheet.jpg", none, 0.3f);
        Lit("Signs", Color.white, "signs.jpg", none, 0.2f);
        Lit("BlueGlass", new Color(0.11f, 0.32f, 0.54f), null, none, 0.93f);
        Lit("Gold", new Color(0.56f, 0.50f, 0.26f), null, none, 0.4f);
        Lit("Wood", new Color(0.25f, 0.15f, 0.11f), null, none, 0.3f);
        Lit("Granite", new Color(0.20f, 0.20f, 0.21f), "plaster.jpg", none / 2f, 0.5f);
        Lit("Blocks", new Color(0.70f, 0.71f, 0.72f), "plaster.jpg", none / 2f, 0.05f);
        Lit("Rust", new Color(0.30f, 0.18f, 0.14f), null, none, 0.1f);
        Lit("Pink", new Color(0.88f, 0.64f, 0.56f), "plaster.jpg", none / 3f, 0.05f);
        Lit("GreyBlue", new Color(0.33f, 0.36f, 0.42f), "plaster.jpg", none / 3f, 0.1f);
        Lit("Yellow", new Color(0.78f, 0.62f, 0.08f), null, none, 0.3f);
        Lit("BinGreen", new Color(0.05f, 0.27f, 0.13f), null, none, 0.4f);
        Lit("BinBlue", new Color(0.13f, 0.17f, 0.62f), null, none, 0.4f);
        Lit("Hedge", new Color(0.22f, 0.34f, 0.12f), "plaster.jpg", none, 0f);
        Lit("CourtBlue", new Color(0.27f, 0.36f, 0.45f), "plaster.jpg", none / 6f, 0.15f);
        Lit("CourtRed", new Color(0.60f, 0.28f, 0.26f), "plaster.jpg", none / 6f, 0.15f);
        Lit("TurfLight", new Color(0.33f, 0.56f, 0.12f), "plaster.jpg", none / 2f, 0f);
        Lit("TurfDark", new Color(0.13f, 0.28f, 0.08f), "plaster.jpg", none / 2f, 0f);
        Lit("NetPost", new Color(0.05f, 0.25f, 0.18f), null, none, 0.4f);
        Glassy(Lit("Net", new Color(0.05f, 0.28f, 0.22f, 0.20f), null, none, 0f));
        Glassy(Lit("NetThin", new Color(0.9f, 0.9f, 0.9f, 0.35f), null, none, 0f));
        Cutout(Lit("Palm", Color.white, "palm.png", none, 0.1f));
        Cutout(Lit("Grass", Color.white, "grass.png", none, 0f));
        Cutout(Lit("LeavesA", Color.white, "leaves.png", none, 0.1f));
        Cutout(Lit("LeavesB", new Color(1f, 0.88f, 0.72f), "leaves.png", none, 0.1f));

        var glow = Mat("Glow", "Universal Render Pipeline/Unlit");
        glow.SetTexture("_BaseMap", Tex("glow.png")); glow.SetColor("_BaseColor", new Color(1f, 0.72f, 0.36f, 0.42f));
        glow.SetFloat("_Surface", 1); glow.SetFloat("_Blend", 2); glow.SetFloat("_ZWrite", 0);
        glow.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha); glow.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
        glow.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); glow.SetOverrideTag("RenderType", "Transparent"); glow.renderQueue = 3000;

        foreach (var (name, pic, light) in new[] { ("SkyDay", "sky_day.jpg", 1.0f), ("SkySunset", "sky_sunset.jpg", 1.0f), ("SkyNight", "sky_night.jpg", 2.2f) })
        {
            var sky = Mat(name, "Skybox/Panoramic");
            sky.SetTexture("_MainTex", Tex(pic)); sky.SetFloat("_Exposure", light); sky.SetFloat("_Rotation", 90f);
        }
        AssetDatabase.SaveAssets();
        Debug.Log("CAMPUS look materials made");
    }

    static Texture2D Tex(string f) => AssetDatabase.LoadAssetAtPath<Texture2D>(Dir + f);

    static Material Mat(string name, string shader)
    {
        var m = AssetDatabase.LoadAssetAtPath<Material>(Dir + name + ".mat");
        if (m == null) { m = new Material(Shader.Find(shader)); AssetDatabase.CreateAsset(m, Dir + name + ".mat"); }
        EditorUtility.SetDirty(m);
        return m;
    }

    static Material Lit(string name, Color c, string tex, Vector2 scale, float smooth)
    {
        var m = Mat(name, "Universal Render Pipeline/Lit");
        m.SetColor("_BaseColor", c); m.SetFloat("_Smoothness", smooth);
        m.SetTexture("_BaseMap", tex == null ? null : Tex(tex)); m.SetTextureScale("_BaseMap", scale);
        return m;
    }

    static void Cutout(Material m)
    {
        m.SetFloat("_AlphaClip", 1); m.SetFloat("_Cutoff", 0.4f); m.SetFloat("_Cull", 0);
        m.EnableKeyword("_ALPHATEST_ON"); m.renderQueue = 2450; m.doubleSidedGI = true;
        m.SetOverrideTag("RenderType", "TransparentCutout");
    }

    static void Glassy(Material m)                                  // see-through, both sides
    {
        m.SetFloat("_Surface", 1); m.SetFloat("_Blend", 0); m.SetFloat("_ZWrite", 0); m.SetFloat("_Cull", 0);
        m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha); m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); m.SetOverrideTag("RenderType", "Transparent"); m.renderQueue = 3000;
    }

    static void Emit(Material m)
    {
        m.EnableKeyword("_EMISSION"); m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive; m.SetColor("_EmissionColor", Color.black);
    }

    static string Arg(string name, string normal)
    {
        var a = Environment.GetCommandLineArgs(); int i = Array.IndexOf(a, name);
        return i >= 0 && i + 1 < a.Length ? a[i + 1] : normal;
    }

    public static void Shots()
    {
        try
        {
            string dir = Arg("-shotDir", "Temp");
            QualitySettings.SetQualityLevel(0);                     // "Mobile": the level of the web build
            if (Arg("-makeMaterials", "0") == "1") MakeMaterials();
            EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
            var cam = Camera.main;
            if (Arg("-before", "0") == "1") foreach (float t in new[] { 1f, 40f }) Take(cam, dir, "before_" + t, t);
            var look = new GameObject("CampusLook").AddComponent<CampusLook>();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            look.Build(1f);
            long tris = 0; int draws = 0;
            foreach (var f in look.GetComponentsInChildren<MeshFilter>()) if (f.GetComponentInParent<LODGroup>() == null) { tris += f.sharedMesh.GetIndexCount(0) / 3; draws++; }
            Debug.Log("CAMPUS LOOK built in " + watch.ElapsedMilliseconds + " ms, own triangles " + tris + ", own objects " + draws + "");
            if (Arg("-future", "0") == "1") CampusLook.ShowTime(false, true);
            foreach (var part in Arg("-shots", "Day:1,Day:9,Day:17,Day:33,Day:41,Day:49,Sunset:12,Night:41").Split(','))
            {
                var p = part.Split(':');
                look.SetMood((CampusLook.Mood)Enum.Parse(typeof(CampusLook.Mood), p[0]));
                Take(cam, dir, p[0] + "_" + p[1], float.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture));
            }
            // Own views: a text file with "name east north height  east north height (look at)  field-of-view" on every line.
            string views = Arg("-views", "");
            if (views != "") foreach (var line in File.ReadAllLines(views))
            {
                var v = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); if (v.Length < 8) continue;
                float N(int i) => float.Parse(v[i], System.Globalization.CultureInfo.InvariantCulture);
                look.SetMood(CampusLook.Mood.Day);
                Vector3 at = CampusLook.Place(N(1), N(2), N(3)), to = CampusLook.Place(N(4), N(5), N(6)); float fov = cam.fieldOfView;
                cam.fieldOfView = N(7); Take(cam, dir, v[0], at, Quaternion.LookRotation(to - at)); cam.fieldOfView = fov;
            }
            if (Arg("-old", "0") == "1")                              // an old date of the year slider: nothing of today may be left
            {
                CampusLook.ShowToday(false);
                Take(cam, dir, "old_date", CampusLook.Place(-260, -90, 70), Quaternion.LookRotation(CampusLook.Place(-120, 0, 0) - CampusLook.Place(-260, -90, 70)));
                foreach (var part in new[] { "Only today", "Today and future", "Nature" }) Debug.Log("CAMPUS old date, " + part + " hidden: " + (GameObject.Find(part) == null));
            }
            Debug.Log("CAMPUS RESULT OK");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }
        catch (Exception e) { Debug.LogException(e); Debug.Log("CAMPUS RESULT FAILED"); if (Application.isBatchMode) EditorApplication.Exit(1); }
    }

    static void Take(Camera cam, string dir, string name, float t)
    {
        CampusLook.FilmPose(t, out var at, out var turn);
        Take(cam, dir, name, at, turn);
    }

    static void Take(Camera cam, string dir, string name, Vector3 at, Quaternion turn)
    {
        cam.transform.SetPositionAndRotation(at, turn);
        var rt = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
        cam.targetTexture = rt;
        cam.Render(); cam.Render();
        RenderTexture.active = rt;
        var pic = new Texture2D(1280, 720, TextureFormat.RGB24, false);
        pic.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
        File.WriteAllBytes(Path.Combine(dir, name + ".jpg"), pic.EncodeToJPG(88));
        cam.targetTexture = null; RenderTexture.active = null;
        UnityEngine.Object.DestroyImmediate(rt); UnityEngine.Object.DestroyImmediate(pic);
    }
}
