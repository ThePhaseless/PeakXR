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

    /// <summary>The sprite, or null while the game has not loaded it. A miss searches once more per scene, for sprites
    /// that arrive after the scene itself, and the name stays wanted.</summary>
    internal static Sprite Find(string name)
    {
        if (string.IsNullOrEmpty(name))
            return null;
        if (!Has(name) && !Missed.Contains(name))
        {
            Want(name);
            Search();
            foreach (var wanted in Wanted)
                if (!Has(wanted))
                    Missed.Add(wanted);
        }
        return Has(name) ? Found[name] : null;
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
/// shows our own drawing of the same thing (<see cref="IconShape"/>), or a crooked tile with a letter, or nothing. One
/// graphic draws all of them in its own colour, so whoever tints the icon tints the tile as well. Made by
/// <see cref="LookKit.Icon"/>.
/// </summary>
internal sealed class LookIcon : Image
{
    // Of the drawing's soft edge, in units: it is drawn small.
    private const float Rim = 1f;

    private static readonly System.Numerics.Vector2[] Points = new System.Numerics.Vector2[
        IconShape.MaxPoints
    ];

    private string spriteName;
    private TMP_Text letter;
    private int seed;

    /// <summary>The graphic to colour, dim or list as a button's mark.</summary>
    internal Image Image => this;

    /// <summary>Whether it shows the game's sprite.</summary>
    internal bool HasSprite => sprite != null;

    /// <summary>Whether a letter stands in for the icon.</summary>
    internal bool HasLetter => letter != null && letter.enabled;

    internal void Set(string name, string letterFrom, TMP_FontAsset font)
    {
        spriteName = name;
        preserveAspect = true;
        GameSprites.Want(name);
        if (!string.IsNullOrEmpty(letterFrom) && IconShape.Pieces(name) == 0)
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
        sprite = GameSprites.Find(spriteName);
        if (letter != null)
            letter.enabled = !HasSprite;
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
        LookKit.Ink(letter, ink);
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
        else
            Draw(toFill);
    }

    private void Draw(VertexHelper vh)
    {
        var rect = rectTransform.rect;
        float scale = Mathf.Min(rect.width, rect.height) / IconShape.Field;
        var origin = rect.center - scale * IconShape.Field / 2f * Vector2.one;
        for (int piece = 0; piece < IconShape.Pieces(spriteName); piece++)
        {
            int count = IconShape.Outline(spriteName, piece, Points, out var middle);
            for (int i = 0; i < count; i++)
                Points[i] *= scale;
            var centre = new Vector2(middle.X, middle.Y) * scale;
            CutPlate.Fill(vh, Points, count, centre, origin, color, Rim);
        }
    }
}
