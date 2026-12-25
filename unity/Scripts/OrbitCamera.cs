// OrbitCamera.cs - camera follows the player from behind/above.
// PC:    hold RIGHT mouse button and drag = look around, mouse wheel = zoom.
// Phone: drag ONE finger = look around, PINCH with two fingers = zoom. (A quick tap walks.)
// Put it on the Main Camera; the networked player sets "Target" automatically.

using UnityEngine;
using UnityEngine.InputSystem;

public class OrbitCamera : MonoBehaviour
{
    public Transform target;
    public float distance = 25f;
    public float minDistance = 5f, maxDistance = 150f;
    public float yaw = 0f;            // left/right angle
    public float pitch = 40f;         // up/down angle
    public float minPitch = 10f, maxPitch = 85f;
    public float rotateSpeed = 0.25f;
    public float touchRotateSpeed = 0.2f;
    public float zoomSpeed = 0.1f;
    public float followSmooth = 10f;
    public float lookHeight = 1.5f;   // look at the character's chest, not its feet
    [Tooltip("Finger must move this many pixels before a drag starts rotating (so taps stay taps)")]
    public float dragThreshold = 20f;

    Vector3 focus;
    float lastPinch = -1f;
    Vector2 touchStart;
    bool touchDragging;

    // View from above (button in CampusYears): the camera leaves the character and shows a whole area.
    // Drag and zoom keep working; leaving it restores the old view.
    public bool FromAbove { get; private set; }
    Vector3 areaCentre;
    float oldYaw, oldPitch, oldDistance, oldMin, oldMax, oldNear, oldFar;

    /// covered = part of the screen height hidden by the panel at the bottom (0..1).
    public void ShowFromAbove(Bounds area, float covered)
    {
        var cam = GetComponent<Camera>();
        if (FromAbove || cam == null) return;
        FromAbove = true;
        oldYaw = yaw; oldPitch = pitch; oldDistance = distance; oldMin = minDistance; oldMax = maxDistance;
        oldNear = cam.nearClipPlane; oldFar = cam.farClipPlane;
        covered = Mathf.Clamp(covered, 0f, 0.6f);
        distance = FitDistance(area.extents.x, area.extents.z / (1f - covered), cam.fieldOfView, cam.aspect);
        minDistance = 60f; maxDistance = distance * 1.6f;
        yaw = 180f; pitch = 60f;                                     // north (-Z) is up, like a map
        // Look at a point further south, so that the area sits in the free part above the panel.
        float shift = covered * distance * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) / Mathf.Sin(pitch * Mathf.Deg2Rad);
        areaCentre = area.center + Vector3.forward * shift;
        cam.nearClipPlane = 5f;                                      // far away, thin layers flicker with a small value
        cam.farClipPlane = Mathf.Max(oldFar, maxDistance * 4f);
    }

    public void BackToCharacter()
    {
        if (!FromAbove) return;
        FromAbove = false;
        yaw = oldYaw; pitch = oldPitch; distance = oldDistance; minDistance = oldMin; maxDistance = oldMax;
        var cam = GetComponent<Camera>();
        cam.nearClipPlane = oldNear; cam.farClipPlane = oldFar;
        if (target != null) focus = target.position;
    }

    /// Camera distance at which an area (half width, half depth in metres) fits on the screen.
    public static float FitDistance(float halfWidth, float halfDepth, float fieldOfView, float aspect)
    {
        float t = Mathf.Tan(fieldOfView * 0.5f * Mathf.Deg2Rad);
        return Mathf.Max(halfDepth / t, halfWidth / (t * Mathf.Max(aspect, 0.2f))) * 1.05f;
    }

    void Start()
    {
        if (target != null) focus = target.position;
    }

    void LateUpdate()
    {
        if (CampusLook.Filming || (target == null && !FromAbove)) return;
        if (!FromAbove && (focus - target.position).sqrMagnitude > 200f * 200f) focus = target.position;    // just arrived

        HandleMouse();
        HandleTouch();

        focus = FromAbove ? areaCentre : Vector3.Lerp(focus, target.position, 1f - Mathf.Exp(-followSmooth * Time.deltaTime));
        Quaternion rot = Quaternion.Euler(pitch, yaw, 0f);
        Vector3 lookAt = focus + Vector3.up * lookHeight;
        transform.position = lookAt - rot * Vector3.forward * distance;
        transform.rotation = rot;
    }

    void HandleMouse()
    {
        var mouse = Mouse.current;
        if (mouse == null) return;
        if (mouse.rightButton.isPressed)
        {
            Vector2 d = mouse.delta.ReadValue();
            Rotate(d * rotateSpeed);
        }
        float scroll = mouse.scroll.ReadValue().y;
        if (Mathf.Abs(scroll) > 0.01f)
        {
            // Windows gives ~120 per notch, browsers differ: only the sign matters.
            Zoom(Mathf.Sign(scroll) * distance * zoomSpeed);
        }
    }

    void HandleTouch()
    {
        var ts = Touchscreen.current;
        if (ts == null) return;

        // Collect active touches.
        UnityEngine.InputSystem.Controls.TouchControl a = null, b = null;
        int n = 0;
        foreach (var t in ts.touches)
        {
            if (!t.press.isPressed) continue;
            if (n == 0) a = t; else if (n == 1) b = t;
            n++;
        }

        if (n >= 2)
        {
            // Pinch zoom: fingers apart = zoom in.
            float d = Vector2.Distance(a.position.ReadValue(), b.position.ReadValue());
            if (lastPinch > 0f) Zoom((d - lastPinch) * distance * 0.004f);
            lastPinch = d;
            touchDragging = false;
            return;
        }
        lastPinch = -1f;

        if (n == 1)
        {
            if (a.press.wasPressedThisFrame) { touchStart = a.position.ReadValue(); touchDragging = false; }
            if (CampusYears.OverPanel(touchStart)) return;                  // finger on the year slider
            if (!touchDragging && (a.position.ReadValue() - touchStart).magnitude > dragThreshold)
                touchDragging = true;
            if (touchDragging) Rotate(a.delta.ReadValue() * touchRotateSpeed);
        }
        else touchDragging = false;
    }

    void Rotate(Vector2 d)
    {
        yaw += d.x;
        pitch = Mathf.Clamp(pitch - d.y, minPitch, maxPitch);
    }

    void Zoom(float amount)
    {
        distance = Mathf.Clamp(distance - amount, minDistance, maxDistance);
    }
}
