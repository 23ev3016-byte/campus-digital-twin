// VisitorGps.cs - shares the visitor's real GPS (browser permission) with the admin map.
// Put it on the "Game" object. LoginScreen calls StartSharing() after login when the visitor
// ticked "Share my location". Works only in the web (WebGL) build; in the Editor it just says so.

using System.Runtime.InteropServices;
using UnityEngine;

public class VisitorGps : MonoBehaviour
{
    [Tooltip("Same public link as CampusSpawner's Server Base")]
    public string serverBase = "https://your-name.ngrok-free.dev";

    public string Status { get; private set; } = "";

#if UNITY_WEBGL && !UNITY_EDITOR
    [DllImport("__Internal")] static extern void GeoStart(string url, string id, string name, string obj);
    [DllImport("__Internal")] static extern void GeoStop();
#endif

    public void StartSharing(string visitorName)
    {
        string id = PlayerSession.Id;
#if UNITY_WEBGL && !UNITY_EDITOR
        GeoStart(serverBase, id, visitorName, gameObject.name);
#else
        Status = "GPS: only in the web build";
#endif
    }

    // Called from the browser (GeoTracker.jslib) via SendMessage.
    public void OnGeoStatus(string text) => Status = text;

    void OnDestroy()
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        GeoStop();
#endif
    }
}
