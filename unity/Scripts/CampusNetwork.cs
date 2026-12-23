// CampusNetwork.cs - joins the shared Photon Fusion room after login and spawns YOUR character.
// Everyone who opens the tour joins the same room ("RGIPT-Campus"), so you all see each other.
// Put it on the "Game" object and drag the NetPlayer prefab into "Player Prefab".

using System.Threading.Tasks;
using Fusion;
using UnityEngine;

public class CampusNetwork : MonoBehaviour
{
    public GameObject playerPrefab;               // the NetPlayer prefab
    public string roomName = "RGIPT-Campus";
    public Vector3 spawnPoint = new Vector3(-3674f, 1f, -1682f);   // crossroads near the canteen
    [Tooltip("Most visitors in the campus at the same time")]
    public int maxPlayers = 50;
    public float spawnSpread = 6f;                // so two visitors don't spawn inside each other

    public string Status { get; private set; } = "";
    public bool Connected { get; private set; }
    /// Show the "Try again" button?
    public bool CanRetry { get; private set; }

    NetworkRunner runner;

    public async void Join()
    {
        if (runner != null) return;
        Status = "Connecting to campus server...";
        CanRetry = false;
        // Own object: Fusion destroys the runner's object when it shuts down, and that must not
        // take the "Game" object (login screen, GPS) with it.
        var holder = new GameObject("NetworkRunner");
        runner = holder.AddComponent<NetworkRunner>();
        var result = await runner.StartGame(new StartGameArgs
        {
            GameMode = GameMode.Shared,
            SessionName = roomName,
            SceneManager = holder.AddComponent<NetworkSceneManagerDefault>(),
            PlayerCount = maxPlayers,
        });

        if (!result.Ok)
        {
            Status = result.ShutdownReason == ShutdownReason.GameIsFull
                ? "The campus is full right now. Try again in a few minutes."
                : "Could not connect: " + result.ShutdownReason + ". Check internet and try again.";
            CanRetry = true;
            Debug.LogError("Fusion StartGame failed: " + result.ShutdownReason);
            if (holder != null) Destroy(holder);
            runner = null;
            return;
        }

        Vector2 r = Random.insideUnitCircle * spawnSpread;
        runner.Spawn(playerPrefab, spawnPoint + new Vector3(r.x, 0f, r.y), Quaternion.identity);
        Connected = true;
        Status = "";
    }

    void Update()
    {
        // Internet dropped: say so and offer "Try again" instead of a frozen campus.
        if (!Connected || (runner != null && runner.IsRunning)) return;
        Connected = false;
        if (runner != null) Destroy(runner.gameObject);
        runner = null;
        Status = "Connection lost. Check internet and try again.";
        CanRetry = true;
    }

    /// Number of people currently on the tour (including you).
    public int PlayerCount
    {
        get
        {
            if (runner == null || !runner.IsRunning) return 0;
            int n = 0;
            foreach (var _ in runner.ActivePlayers) n++;
            return n;
        }
    }

    async void OnApplicationQuit()
    {
        if (runner != null) await runner.Shutdown();
    }
}
