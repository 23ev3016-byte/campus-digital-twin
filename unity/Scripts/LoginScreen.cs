// LoginScreen.cs - simple "enter your name" screen before the campus tour.
// Put it on an empty "Game" object and drag the Player into the "Player" box.
// While the screen is open the player cannot move. After login the name floats above the character.
// Uses IMGUI (OnGUI), so no Canvas/UI setup is needed and it works in WebGL builds too.

using UnityEngine;

/// The visitor's name, readable from anywhere (multiplayer will use it later).
public static class PlayerSession
{
    public static string Name = "";
    /// One random id per visit, shared by VisitorGps and VisitorTrack, so the admin map knows that
    /// the real GPS dot and the character in the game are the same visitor.
    public static readonly string Id = System.Guid.NewGuid().ToString("N");
    public static bool LoggedIn => !string.IsNullOrEmpty(Name);
}

public class LoginScreen : MonoBehaviour
{
    [Tooltip("Multiplayer: drag the Game object (with CampusNetwork) here. Leave empty for single-player.")]
    public CampusNetwork network;
    [Tooltip("Single-player only: the Player in the scene")]
    public PlayerClickMove player;
    [Tooltip("Optional: the Game object's VisitorGps, to share real location with the admin map")]
    public VisitorGps gps;
    public string title = "RGIPT Bengaluru Campus Tour";
    public int maxNameLength = 20;

    string nameInput = "";
    string error = "";
    bool open = true;
    bool shareLocation = false;       // the visitor must tick this
    GUIStyle titleStyle, labelStyle, fieldStyle, buttonStyle, hintStyle, errorStyle, toggleStyle, noticeStyle;

    void Start()
    {
        if (player != null) player.enabled = false;
    }
    void TryLogin()
    {
        string n = nameInput.Trim();
        if (n.Length == 0) { error = "Please enter your name"; return; }
        if (n.Length > maxNameLength) n = n.Substring(0, maxNameLength);
        PlayerSession.Name = n;
        open = false;
        if (gps != null && shareLocation) gps.StartSharing(n);   // browser will ask for permission
        if (network != null)
        {
            network.Join();     // spawns my networked character when connected
            return;
        }
        if (player != null)
        {
            player.enabled = true;
            var tag = player.GetComponent<NameTag>();
            if (tag == null) tag = player.gameObject.AddComponent<NameTag>();
            tag.SetName(n);
        }
    }

    void MakeStyles()
    {
        if (titleStyle != null) return;
        titleStyle = new GUIStyle(GUI.skin.label) { fontSize = 30, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
        labelStyle = new GUIStyle(GUI.skin.label) { fontSize = 22, alignment = TextAnchor.MiddleCenter };
        fieldStyle = new GUIStyle(GUI.skin.textField) { fontSize = 26, alignment = TextAnchor.MiddleCenter };
        buttonStyle = new GUIStyle(GUI.skin.button) { fontSize = 26, fontStyle = FontStyle.Bold };
        hintStyle = new GUIStyle(GUI.skin.box) { fontSize = 18, alignment = TextAnchor.MiddleLeft, padding = new RectOffset(12, 12, 8, 8) };
        noticeStyle = new GUIStyle(hintStyle) { fontSize = 17, wordWrap = true };
        errorStyle = new GUIStyle(labelStyle) { fontSize = 18 };
        errorStyle.normal.textColor = new Color(1f, 0.45f, 0.45f);
        toggleStyle = new GUIStyle(GUI.skin.toggle) { fontSize = 17, wordWrap = true };
    }

    void OnGUI()
    {
        MakeStyles();
        // Design for 1080p and scale to the real screen, so it looks the same on every display.
        float s = Screen.height / 1080f;
        GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(s, s, 1));
        float w = Screen.width / s, h = 1080f;

        if (!open)
        {
            string online = "";
            if (network != null)
            {
                if (!string.IsNullOrEmpty(network.Status))
                {
                    GUI.Box(new Rect(w / 2 - 330, h / 2 - 30, 660, 60), network.Status, hintStyle);
                    if (network.CanRetry &&
                        GUI.Button(new Rect(w / 2 - 90, h / 2 + 40, 180, 50), "Try again", buttonStyle))
                        network.Join();
                    return;
                }
                online = $"   |   Online: {network.PlayerCount}";
            }
            GUI.Box(new Rect(20, 20, 640, 44),
                $"Hi {PlayerSession.Name}!   Left click: walk  |  Right drag: look  |  Scroll: zoom{online}", hintStyle);
            if (gps != null && !string.IsNullOrEmpty(gps.Status))
                GUI.Box(new Rect(20, 70, 640, 40), gps.Status, hintStyle);
            return;
        }

        // Dark background + centred panel.
        GUI.color = new Color(0, 0, 0, 0.25f);                      // the campus film plays behind
        GUI.DrawTexture(new Rect(0, 0, w, h), Texture2D.whiteTexture);
        GUI.color = Color.white;
        var panel = new Rect(w / 2 - 300, h / 2 - 240, 600, gps != null ? 500 : 420);
        GUI.color = new Color(0.05f, 0.08f, 0.13f, 0.82f);
        GUI.DrawTexture(panel, Texture2D.whiteTexture);
        GUI.color = Color.white;
        GUILayout.BeginArea(new Rect(panel.x + 40, panel.y + 30, panel.width - 80, panel.height - 60));
        GUILayout.Label(title, titleStyle, GUILayout.Height(60));
        GUILayout.Space(20);
        GUILayout.Label("Enter your name", labelStyle, GUILayout.Height(36));
        // Read Enter before the text field, which can use up the key in the web build.
        bool enterKey = Event.current.type == EventType.KeyDown &&
                        (Event.current.keyCode == KeyCode.Return || Event.current.keyCode == KeyCode.KeypadEnter);
        GUI.SetNextControlName("nameField");
        nameInput = GUILayout.TextField(nameInput, maxNameLength, fieldStyle, GUILayout.Height(54));
        GUI.FocusControl("nameField");
        GUILayout.Label(error, errorStyle, GUILayout.Height(30));
        if (gps != null)
        {
            shareLocation = GUILayout.Toggle(shareLocation,
                "  Share my live location with the campus admin (only the admin sees it; your browser will ask)",
                toggleStyle, GUILayout.Height(56));
        }
        GUILayout.Label("The campus admin sees your name and your path in this tour (kept 30 days).",
                        noticeStyle, GUILayout.Height(58));
        GUILayout.Space(6);
        if (GUILayout.Button("Enter Campus", buttonStyle, GUILayout.Height(60)) || enterKey)
        {
            TryLogin();
            if (enterKey) Event.current.Use();
        }
        GUILayout.EndArea();
    }
}
