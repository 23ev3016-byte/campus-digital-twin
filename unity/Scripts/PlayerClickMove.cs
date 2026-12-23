// PlayerClickMove.cs - click (PC) or TAP (phone) on the ground and the character walks there.
// A tap only counts if the finger/mouse barely moved, so dragging to look around never makes
// the character walk. Uses the new Input System; Pointer covers mouse, touch and pen.

using UnityEngine;
using UnityEngine.AI;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

[RequireComponent(typeof(NavMeshAgent))]
public class PlayerClickMove : MonoBehaviour
{
    [Tooltip("Walking speed in m/s (campus is big, so faster than real walking)")]
    public float speed = 8f;
    [Tooltip("Optional: small object shown where you clicked")]
    public Transform clickMarker;
    [Tooltip("Max finger/mouse movement (pixels) for a press to count as a tap")]
    public float tapMaxMove = 20f;
    [Tooltip("Max press time (s) for a tap")]
    public float tapMaxTime = 0.5f;

    NavMeshAgent agent;
    Camera cam;
    OrbitCamera orbit;
    Vector2 downPos;
    float downTime;
    bool pressed;

    void Awake()
    {
        agent = GetComponent<NavMeshAgent>();
        agent.speed = speed;
        agent.acceleration = 40f;
        agent.angularSpeed = 720f;
        cam = Camera.main;
    }

    void Start()
    {
        // Snap onto the NavMesh in case the player was placed slightly above/below it.
        if (NavMesh.SamplePosition(transform.position, out var hit, 20f, NavMesh.AllAreas))
            agent.Warp(hit.position);
    }

    void Update()
    {
        // Two fingers on screen = pinch zoom, never a tap.
        var ts = Touchscreen.current;
        if (ts != null && CountTouches(ts) > 1) { pressed = false; return; }

        var p = Pointer.current;
        if (p == null) return;
        // Mouse: only the LEFT button walks (right button is for looking around).
        var press = p is Mouse m ? m.leftButton : p.press;

        if (press.wasPressedThisFrame)
        {
            if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) return;
            if (CampusYears.OverPanel(p.position.ReadValue())) return;      // the year slider
            if (orbit == null && cam != null) orbit = cam.GetComponent<OrbitCamera>();
            if (orbit != null && orbit.FromAbove) return;                   // looking from above: do not walk
            pressed = true;
            downPos = p.position.ReadValue();
            downTime = Time.unscaledTime;
        }
        if (pressed && press.wasReleasedThisFrame)
        {
            pressed = false;
            Vector2 up = p.position.ReadValue();
            if ((up - downPos).magnitude <= tapMaxMove && Time.unscaledTime - downTime <= tapMaxTime)
                WalkTo(up);
        }
    }

    static int CountTouches(Touchscreen ts)
    {
        int n = 0;
        foreach (var t in ts.touches) if (t.press.isPressed) n++;
        return n;
    }

    void WalkTo(Vector2 screenPos)
    {
        if (cam == null) cam = Camera.main;
        if (cam == null || !agent.enabled) return;
        Ray ray = cam.ScreenPointToRay(screenPos);
        if (!Physics.Raycast(ray, out var rayHit, 5000f)) return;
        // Nearest walkable point to where the tap landed (tapping a building -> walk next to it).
        if (NavMesh.SamplePosition(rayHit.point, out var navHit, 15f, NavMesh.AllAreas))
        {
            agent.SetDestination(navHit.position);
            if (clickMarker != null) clickMarker.position = navHit.position + Vector3.up * 0.05f;
        }
    }

    /// True while the character is walking (used for the walk animation).
    public bool IsMoving => agent.velocity.sqrMagnitude > 0.1f;
}
