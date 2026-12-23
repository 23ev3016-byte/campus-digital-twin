// CharacterAnimator.cs - plays Idle when standing and Walking when moving.
// Speed is measured from how far the character moved each frame, so it works the same for
// YOUR character (moved by NavMesh) and OTHER visitors (moved by the network).
// Put it on the NetPlayer prefab root. The Animator is on the Remy model (child).

using UnityEngine;

public class CharacterAnimator : MonoBehaviour
{
    public Animator animator;              // Remy's Animator (child); found automatically if empty
    public string speedParameter = "Speed";
    [Tooltip("Walk animation looks right at this speed (m/s); faster movement plays it faster")]
    public float walkAnimSpeed = 1.5f;
    public float smoothing = 10f;

    Vector3 lastPos;
    float speed;

    void Start()
    {
        if (animator == null) animator = GetComponentInChildren<Animator>();
        if (animator != null) animator.applyRootMotion = false;   // NavMesh/network moves us, not the animation
        lastPos = transform.position;
    }

    void Update()
    {
        if (animator == null || Time.deltaTime <= 0f) return;

        Vector3 delta = transform.position - lastPos;
        delta.y = 0f;
        lastPos = transform.position;
        float raw = delta.magnitude / Time.deltaTime;
        speed = Mathf.Lerp(speed, raw, 1f - Mathf.Exp(-smoothing * Time.deltaTime));

        animator.SetFloat(speedParameter, speed);
        // Our walking speed (8 m/s) is faster than a real walk: speed the legs up so feet don't slide.
        animator.speed = speed > 0.2f ? Mathf.Clamp(speed / walkAnimSpeed, 1f, 4f) : 1f;

        // Face the direction we are walking (other visitors' rotation is not sent over the network).
        if (delta.sqrMagnitude > 0.0004f)
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(delta),
                                                  1f - Mathf.Exp(-12f * Time.deltaTime));
    }
}
