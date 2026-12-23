// VisitorTrack.cs - tells the laptop server where MY character is walking inside the 3D tour,
// so the admin map shows a blue dot + path for every visitor. (Game position only, not real GPS.)
// Put it on the "Game" object and drag the CampusSpawner object into "Spawner".

using System.Collections;
using UnityEngine;
using UnityEngine.Networking;

public class VisitorTrack : MonoBehaviour
{
    [Tooltip("Gives the server address and the geo origin (UTM) of the scene")]
    public CampusSpawner spawner;
    public float sendEverySeconds = 3f;
    [Tooltip("Also send at least this often while standing still, so the admin sees you are online")]
    public float keepAliveSeconds = 10f;

    Vector3 lastSentPos = new Vector3(float.NaN, 0, 0);
    float lastSentTime = -999f;

    void Start()
    {
        StartCoroutine(Loop());
    }

    IEnumerator Loop()
    {
        var wait = new WaitForSeconds(sendEverySeconds);
        while (true)
        {
            yield return wait;
            if (spawner == null || !PlayerSession.LoggedIn) continue;
            var cam = FindAnyObjectByType<OrbitCamera>();
            if (cam == null || cam.target == null) continue;          // my character not spawned yet

            Vector3 p = cam.target.position;
            bool moved = float.IsNaN(lastSentPos.x) || (p - lastSentPos).sqrMagnitude > 1f;   // > 1 m
            if (!moved && Time.time - lastSentTime < keepAliveSeconds) continue;

            // Unity -> metres east/north of the scene origin -> UTM (inverse of CampusSpawner.LatLonToUnity)
            double east = spawner.blenderFbxAxes ? -p.x : p.x;
            double north = spawner.blenderFbxAxes ? -p.z : p.z;
            double e = spawner.originEasting + east;
            double n = spawner.originNorthing + north;
            string json = "{\"id\":\"" + PlayerSession.Id + "\",\"name\":\"" + Escape(PlayerSession.Name) +
                          "\",\"e\":" + e.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) +
                          ",\"n\":" + n.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + "}";

            string url = spawner.serverBase.TrimEnd('/') + "/tour-position";
            using (var req = new UnityWebRequest(url, "POST"))
            {
                req.uploadHandler = new UploadHandlerRaw(System.Text.Encoding.UTF8.GetBytes(json));
                req.downloadHandler = new DownloadHandlerBuffer();
                // text/plain = "simple" request: no CORS preflight, works through ngrok.
                req.SetRequestHeader("Content-Type", "text/plain");
                req.SetRequestHeader("ngrok-skip-browser-warning", "true");
                req.timeout = 5;
                yield return req.SendWebRequest();
                if (req.result == UnityWebRequest.Result.Success)
                {
                    lastSentPos = p;
                    lastSentTime = Time.time;
                }
            }
        }
    }

    static string Escape(string s) => (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");
}
