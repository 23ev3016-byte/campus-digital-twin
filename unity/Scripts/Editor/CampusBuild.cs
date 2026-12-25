// CampusBuild.cs - Unity menu "Campus": check the scene, and make a small web build for GitHub Pages.
//   Campus > 1. Check project           looks for missing links and tests the built-in props
//   Campus > 2. Small web build         smaller web textures + gzip, output: D:\UnityProjects\GitHubBuild_small
// The gzip files are unpacked by Unity's own loader, so GitHub Pages works and fix_build.py is not needed.
// Only the WEB size of textures is changed; the original pictures stay as they are.

using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class CampusBuild
{
    const string ScenePath = "Assets/Scenes/SampleScene.unity";

    static string OutDir => Path.GetFullPath(Path.Combine(Application.dataPath, "../../GitHubBuild_small"));

    [MenuItem("Campus/1. Check project")]
    public static void Check() => Finish(RunChecks());

    static bool RunChecks()
    {
        bool ok = true;
        void Test(string name, bool good) { ok &= good; Debug.Log("CAMPUS " + (good ? "PASS " : "FAIL ") + name); }

        if (Application.isBatchMode) EditorSceneManager.OpenScene(ScenePath);
        var spawner = Object.FindAnyObjectByType<CampusSpawner>(FindObjectsInactive.Include);
        var net = Object.FindAnyObjectByType<CampusNetwork>(FindObjectsInactive.Include);
        var login = Object.FindAnyObjectByType<LoginScreen>(FindObjectsInactive.Include);
        var track = Object.FindAnyObjectByType<VisitorTrack>(FindObjectsInactive.Include);
        Test("scene has CampusSpawner, Network, Login, VisitorTrack", spawner && net && login && track);
        Test("CampusSpawner uses https and live updates", spawner && spawner.serverBase.StartsWith("https://") && spawner.liveUpdates);
        Test("no token saved in the scene", spawner && string.IsNullOrEmpty(spawner.token));
        Test("Network has a player prefab, 50 players", net && net.playerPrefab && net.maxPlayers == 50);
        Test("Login is linked to Network and GPS", login && login.network && login.gps);
        Test("VisitorTrack is linked to CampusSpawner", track && track.spawner);
        int missing = Resources.FindObjectsOfTypeAll<GameObject>().Where(g => g.scene.IsValid())
            .Sum(g => GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(g));
        Test("no missing scripts in the scene", missing == 0);

        foreach (var (label, h) in new[] { ("Dustbin near gate", 1f), ("bench", 0.85f), ("chair 2", 0.9f), ("street light", 6f), ("sign board", 2.2f) })
        {
            var go = SimpleProps.Create(label, h);
            var r = go ? go.GetComponentsInChildren<Renderer>() : new Renderer[0];
            bool good = r.Length > 0 && r.All(x => x.sharedMaterial && x.sharedMaterial.shader && x.sharedMaterial.shader.isSupported);
            if (good)
            {
                var b = r[0].bounds; foreach (var x in r) b.Encapsulate(x.bounds);
                good = Mathf.Abs(b.min.y) < 0.02f && Mathf.Abs(b.size.y - h) < 0.12f * h;
            }
            Test("prop: " + label, good);
            if (go) Object.DestroyImmediate(go);
        }
        Test("street light is not a tree", !SimpleProps.HasWord("street light", "tree") && SimpleProps.HasWord("Neem trees", "tree"));
        if (spawner)
        {
            // Two points 100 m apart (north) must be 100 m apart in the scene too.
            var d = spawner.LatLonToUnity(13.1272, 77.8095) - spawner.LatLonToUnity(13.1263, 77.8095);
            Test("map scale (" + d.magnitude.ToString("F1") + " m)", Mathf.Abs(d.magnitude - 99.6f) < 0.5f);
        }
        var years = CampusYears.LoadSteps();
        Test("year slider data (5 dates)", years != null && years.Length == 5 && years.All(y => y.release > 0 && y.buildings != null));
        var models = CampusYears.FindModels();
        Test("year slider finds the 6 buildings (" + models.Count + ")", models.Count == 6);
        Test("year slider: names in the data match the models", years != null && years.All(y => y.buildings.All(b => models.ContainsKey(b.name))));
        foreach (var m in new[] { "SkyDay", "SkySunset", "SkyNight", "Stone", "Brick", "White", "GlassLit", "Grass", "LeavesA", "Glow", "Road", "Sandstone", "Ledger", "Paver", "SoilPatch", "Sheet", "Signs", "BlueGlass", "Net", "Palm", "Cliff" })
            Test("look material: " + m, Resources.Load<Material>("Look/" + m) != null);
        Test("look: list of trees, grass and lamps", Resources.Load<TextAsset>("Look/plants") != null);
        return ok;
    }

    /// Largest width/height a picture gets in the web build.
    static int WebSize(string path)
    {
        if (path.Contains("/Characters/")) return path.Contains("Diffuse") ? 1024 : 512;
        if (path.Contains("/R3DWorks/")) return path.Contains("Normal") || path.Contains("Billboard") ? 512 : 1024;
        return 2048;                                    // ground and buildings stay sharp
    }

    static void ShrinkWebTextures()
    {
        int n = 0;
        foreach (string guid in AssetDatabase.FindAssets("t:Texture2D", new[] { "Assets" }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            int size = WebSize(path);
            if (size >= 2048 || !(AssetImporter.GetAtPath(path) is TextureImporter imp)) continue;
            var web = imp.GetPlatformTextureSettings("WebGL");
            if (web.overridden && web.maxTextureSize == size) continue;
            web.overridden = true;
            web.maxTextureSize = size;
            web.format = TextureImporterFormat.Automatic;
            web.textureCompression = TextureImporterCompression.Compressed;
            imp.SetPlatformTextureSettings(web);
            imp.SaveAndReimport();
            n++;
        }
        Debug.Log("CAMPUS web textures made smaller: " + n);
    }

    [MenuItem("Campus/2. Small web build")]
    public static void SmallWebBuild()
    {
        if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        if (!RunChecks()) { Debug.LogError("CAMPUS build stopped: fix the FAIL lines first"); Finish(false); return; }
        ShrinkWebTextures();
        PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Gzip;
        PlayerSettings.WebGL.decompressionFallback = true;
        PlayerSettings.SetIl2CppCodeGeneration(NamedBuildTarget.WebGL, Il2CppCodeGeneration.OptimizeSize);

        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = new[] { ScenePath },
            locationPathName = OutDir,
            target = BuildTarget.WebGL,
            options = BuildOptions.None,
        });
        bool ok = report.summary.result == BuildResult.Succeeded;
        Debug.Log("CAMPUS BUILD " + report.summary.result + ", errors: " + report.summary.totalErrors + ", folder: " + OutDir);
        if (ok)
        {
            foreach (var f in new DirectoryInfo(Path.Combine(OutDir, "Build")).GetFiles())
                Debug.Log("CAMPUS FILE " + f.Name + " " + (f.Length / 1e6).ToString("F1") + " MB");
            foreach (var a in report.packedAssets.SelectMany(p => p.contents).GroupBy(c => c.sourceAssetPath)
                         .Select(g => (g.Key, Size: g.Sum(c => (long)c.packedSize))).OrderByDescending(x => x.Size).Take(25))
                Debug.Log("CAMPUS ASSET " + (a.Size / 1e6).ToString("F1") + " MB " + a.Key);
        }
        Finish(ok);
    }

    static void Finish(bool ok)
    {
        Debug.Log("CAMPUS RESULT " + (ok ? "OK" : "FAILED"));
        if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
    }
}
