using UnityEngine;
using UnityEngine.UI;

namespace PeakXR.UI.Common;

/// <summary>The two steps every hand-built PeakXR panel repeats: a child graphic that takes no rays, and a rect that
/// fills its parent.</summary>
internal static class UIBuild
{
    internal static T Child<T>(Transform parent, string name)
        where T : Graphic
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var graphic = go.AddComponent<T>();
        graphic.raycastTarget = false;
        return graphic;
    }

    /// <summary>Fills the parent, inset by <paramref name="padding"/> on every side.</summary>
    internal static void Stretch(RectTransform rect, float padding = 0f)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(padding, padding);
        rect.offsetMax = new Vector2(-padding, -padding);
    }
}
