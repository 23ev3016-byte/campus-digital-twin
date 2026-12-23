// NameTag.cs - shows a name above a character, always facing the camera.
// LoginScreen adds it to the Player automatically; multiplayer avatars will use it too.

using UnityEngine;

public class NameTag : MonoBehaviour
{
    public float height = 2.6f;
    public Color color = Color.white;

    TextMesh text;
    Transform label;

    public void SetName(string n)
    {
        if (text == null) Build();
        text.text = n;
    }

    void Build()
    {
        var go = new GameObject("NameTag");
        label = go.transform;
        label.SetParent(transform, false);
        label.localPosition = Vector3.up * height;
        text = go.AddComponent<TextMesh>();
        var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        text.font = font;
        go.GetComponent<MeshRenderer>().sharedMaterial = font.material;
        text.fontSize = 64;
        text.characterSize = 0.06f;
        text.anchor = TextAnchor.MiddleCenter;
        text.alignment = TextAlignment.Center;
        text.color = color;
    }

    void LateUpdate()
    {
        var cam = Camera.main;
        if (label == null || cam == null) return;
        // Face the camera (billboard) and keep a readable size when zoomed out.
        label.rotation = Quaternion.LookRotation(label.position - cam.transform.position);
        float d = Vector3.Distance(cam.transform.position, label.position);
        label.localScale = Vector3.one * Mathf.Clamp(d / 25f, 1f, 6f);
    }
}
