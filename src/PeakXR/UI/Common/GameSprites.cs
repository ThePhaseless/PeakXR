using System;
using System.Collections.Generic;
using System.Globalization;
using PeakXR.Core;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace PeakXR.UI.Common;

/// <summary>
/// The game's own icons by sprite name. Most live in one scene only, so wanted names are looked for after every scene
/// load, whether or not anything shows them then, and what is found is kept: an icon seen once at the airport is there
/// at the title too. Runs only when something asked for a sprite.
/// </summary>
internal static class GameSprites
{
    private static readonly Dictionary<string, Sprite> Found = new(StringComparer.Ordinal);
    private static readonly HashSet<string> Wanted = new(StringComparer.Ordinal);

    // Looked for in vain since the last scene load.
    private static readonly HashSet<string> Missed = new(StringComparer.Ordinal);
    private static bool listening;

    /// <summary>Names to pick up as soon as a scene that has them loads. Call it before the first
    /// <see cref="Find"/>, with all names at once: each search walks every loaded sprite.</summary>
    internal static void Want(params string[] names)
    {
        if (!listening)
        {
            listening = true;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }
        foreach (var name in names)
            if (!string.IsNullOrEmpty(name))
                Wanted.Add(name);
    }

    /// <summary>The sprite, or <paramref name="fallback"/> while the game has not loaded it. A miss searches once more
    /// per scene, for sprites that arrive after the scene itself, and the name stays wanted.</summary>
    internal static Sprite Find(string name, Sprite fallback = null)
    {
        if (string.IsNullOrEmpty(name))
            return fallback;
        if (!Has(name) && !Missed.Contains(name))
        {
            Want(name);
            Search();
            foreach (var wanted in Wanted)
                if (!Has(wanted))
                    Missed.Add(wanted);
        }
        return Has(name) ? Found[name] : fallback;
    }

    // Held references keep the sprites through an unload of unused assets; one destroyed all the same is missing again.
    private static bool Has(string name) =>
        Found.TryGetValue(name, out var sprite) && sprite != null;

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        Missed.Clear();
        foreach (var name in Wanted)
            if (!Has(name))
            {
                Search();
                return;
            }
    }

    /// <summary>One pass over the loaded sprites for every wanted name still missing. Of two with one name the larger
    /// wins.</summary>
    private static void Search()
    {
        var best = new Dictionary<string, Sprite>(StringComparer.Ordinal);
        foreach (var sprite in Resources.FindObjectsOfTypeAll<Sprite>())
        {
            var name = sprite.name;
            if (!Wanted.Contains(name) || Has(name))
                continue;
            if (!best.TryGetValue(name, out var other) || Area(sprite) > Area(other))
                best[name] = sprite;
        }
        foreach (var pair in best)
            Found[pair.Key] = pair.Value;
    }

    private static float Area(Sprite sprite) => sprite.rect.width * sprite.rect.height;
}

/// <summary>
/// An icon that may be built before its sprite is loaded: it looks again each time it is switched on. Until then it
/// shows the fallback sprite, or a crooked tile with a letter, or nothing. One graphic draws all three in its own
/// colour, so whoever tints the icon tints the tile as well. Made by <see cref="LookKit.Icon"/>.
/// </summary>
internal sealed class LookIcon : Image
{
    private string spriteName,
        fallbackName;
    private TMP_Text letter;
    private int seed;
    private bool own;

    /// <summary>The graphic to colour, dim or list as a button's mark.</summary>
    internal Image Image => this;

    /// <summary>Whether it shows its own sprite; false for the fallback.</summary>
    internal bool HasSprite => own && sprite != null;

    internal void Set(string name, string fallback, string letterFrom, TMP_FontAsset font)
    {
        spriteName = name;
        fallbackName = fallback;
        preserveAspect = true;
        GameSprites.Want(name, fallback);
        if (!string.IsNullOrEmpty(letterFrom))
        {
            seed = CutShape.Seed(letterFrom);
            letter = LookKit.Text(
                transform,
                "Letter",
                font,
                24f,
                color,
                TextAlignmentOptions.Center
            );
            letter.text = StringInfo.GetNextTextElement(letterFrom);
            letter.enableAutoSizing = true;
            letter.fontSizeMin = 1f;
            letter.fontSizeMax = 200f;
            var rect = letter.rectTransform;
            rect.anchorMin = new Vector2(0.1f, 0.1f);
            rect.anchorMax = new Vector2(0.9f, 0.9f);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            PaintLetter();
        }
        Look();
    }

    protected override void OnEnable()
    {
        base.OnEnable();
        if (spriteName != null && !HasSprite)
            Look();
    }

    private void Look()
    {
        var fallback = GameSprites.Find(fallbackName);
        var found = GameSprites.Find(spriteName, fallback);
        own = found != null && found != fallback;
        sprite = found;
        if (letter != null)
            letter.enabled = found == null;
        SetVerticesDirty();
    }

    /// <summary>Every change of colour comes through here, and the letter has to stay readable on its tile.</summary>
    public override void SetVerticesDirty()
    {
        base.SetVerticesDirty();
        PaintLetter();
    }

    private void PaintLetter()
    {
        if (letter == null)
            return;
        var ink = UiLook.IsLight(LookKit.Rgb(color)) ? LookKit.Window : LookKit.Cream;
        ink.a = color.a;
        letter.color = ink;
    }

    protected override void OnPopulateMesh(VertexHelper toFill)
    {
        if (sprite != null)
        {
            base.OnPopulateMesh(toFill);
            return;
        }
        // Without a sprite an Image would draw a plain white box.
        toFill.Clear();
        if (letter != null)
            CutPlate.Tile(toFill, seed, rectTransform.rect, color);
    }
}
