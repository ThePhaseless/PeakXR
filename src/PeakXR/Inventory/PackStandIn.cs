using UnityEngine;

namespace PeakXR.Inventory;

/// <summary>
/// A local, non-networked copy of a pack's held mesh, drawn at a hand while the real pack stays worn (#257): the local
/// player's Worn carry, and a modded peer's. Only the mesh is copied (<c>heldMesh</c>, Backpack.cs:18, else
/// <c>groundMesh</c>), stripped of every behaviour, collider and body, so it never touches the network, physics or
/// the real pack. Pocket items and cook tint are not copied. One instance per owner, rebuilt only when the prefab
/// changes.
/// </summary>
internal sealed class PackStandIn
{
    private readonly string name;
    private GameObject root;
    private Backpack built;
    private bool warned;

    public PackStandIn(string name) => this.name = name;

    /// <summary>The copy is drawn this frame.</summary>
    public bool Showing => root != null && root.activeSelf;

    /// <summary>Draws a copy of <paramref name="prefab"/> with its item frame at <paramref name="pos"/>,
    /// <paramref name="rot"/> (<c>AvatarPoseDriver.PackWorldPose</c>).</summary>
    public void Show(Backpack prefab, Vector3 pos, Quaternion rot)
    {
        if (prefab == null)
        {
            Hide();
            return;
        }
        // The copy dies with its scene while the prefab (an asset) stays the same: rebuild then too.
        if (root == null || built != prefab)
            Build(prefab);
        if (root == null)
            return;
        root.transform.SetPositionAndRotation(pos, rot);
        if (!root.activeSelf)
            root.SetActive(true);
    }

    public void Hide()
    {
        if (root != null && root.activeSelf)
            root.SetActive(false);
    }

    /// <summary>Destroys the copy (its owner is gone); a later <see cref="Show"/> builds a new one.</summary>
    public void Destroy()
    {
        if (root != null)
            Object.Destroy(root);
        root = null;
        built = null;
    }

    private void Build(Backpack prefab)
    {
        if (root != null)
            Object.Destroy(root);
        root = null;
        built = prefab;
        var part = prefab.heldMesh != null ? prefab.heldMesh : prefab.groundMesh;
        if (part == null)
        {
            if (!warned)
                Plugin.Log.LogWarning(
                    $"[inventory] {prefab.name} has no held or ground mesh: no stand-in for it"
                );
            warned = true;
            return;
        }
        root = new GameObject(name);
        root.SetActive(false);
        root.transform.localScale = prefab.transform.localScale;
        // Instantiate wakes a copy at once: it wakes under the inactive root only once it is stripped.
        var copy = Object.Instantiate(part, root.transform, false);
        Strip<MonoBehaviour>(copy);
        Strip<Joint>(copy);
        Strip<Collider>(copy);
        Strip<Rigidbody>(copy);
        // The part's pose in the item frame, so the root stands where the pack's own transform would.
        var frame = prefab.transform;
        var t = copy.transform;
        t.localPosition = frame.InverseTransformPoint(part.transform.position);
        t.localRotation = Quaternion.Inverse(frame.rotation) * part.transform.rotation;
        var lossy = part.transform.lossyScale;
        var rootScale = frame.lossyScale;
        t.localScale = new Vector3(
            lossy.x / rootScale.x,
            lossy.y / rootScale.y,
            lossy.z / rootScale.z
        );
        // heldMesh is inactive on a prefab (the ground mesh shows there).
        copy.SetActive(true);
    }

    private static void Strip<T>(GameObject go)
        where T : Component
    {
        foreach (var part in go.GetComponentsInChildren<T>(true))
            Object.DestroyImmediate(part);
    }
}
