using System;

namespace PeakXR.Core;

/// <summary>
/// Decides whether the second MultiPass eye can sample the main-light shadow map the first eye drew this frame instead
/// of drawing its own (#6). URP draws the map once per eye pass. With shared eye culling both eyes fit the same cascades,
/// so the second draw repeats the first. The decision goes by content, not by eye index: the second eye reuses the map
/// only when the same camera drew it this frame, its render function actually ran, and the shadow values (map size,
/// cascades, their matrices and spheres) are bit for bit the same, as shared culling makes them: the second eye shades
/// with its own matrices, so any difference would sample the map off its texels. Anything else draws as vanilla does.
/// Allocation-free after construction.
/// </summary>
public sealed class ShadowMapShare
{
    /// <summary>What the eye's shadow pass does with the kept map.</summary>
    public enum Mode
    {
        /// <summary>Draws its own map, as vanilla.</summary>
        Draw,

        /// <summary>Draws into the kept map, for the second eye to reuse.</summary>
        Write,

        /// <summary>Samples the kept map and draws no casters.</summary>
        Reuse,
    }

    /// <summary>Why the last second-eye pass drew its own map.</summary>
    public enum Miss
    {
        /// <summary>It reused the map.</summary>
        None,

        /// <summary>No first eye kept values this frame.</summary>
        NoFirstEye,

        /// <summary>The first eye's render function never drew into the kept map.</summary>
        NotDrawn,

        /// <summary>Another camera drew the kept map.</summary>
        OtherCamera,

        /// <summary>The eyes fitted different cascades or map sizes.</summary>
        OtherShadows,

        /// <summary>The reuse was decided, but the kept map was gone when the pass recorded its texture.</summary>
        NoKeptMap,
    }

    /// <summary>The most values one eye can keep.</summary>
    public const int MaxValues = 256;

    private readonly float[] kept = new float[MaxValues];
    private int keptLength;
    private int keptFrame = int.MinValue;
    private int keptCamera;
    private int drawnFrame = int.MinValue;

    /// <summary>Second-eye passes that reused the first eye's map.</summary>
    public int Reused { get; private set; }

    /// <summary>Second-eye passes that drew their own map.</summary>
    public int Drawn { get; private set; }

    /// <summary>Why the last second-eye pass drew, or <see cref="Miss.None"/>.</summary>
    public Miss LastMiss { get; private set; }

    /// <summary>The shadow pass of eye <paramref name="eye"/> (multipassId) of <paramref name="camera"/> is recorded with
    /// <paramref name="shadows"/>. Eye 0 keeps them and writes; any other eye reuses when they match.</summary>
    public Mode Decide(int eye, int frame, int camera, ReadOnlySpan<float> shadows)
    {
        if (eye == 0)
        {
            drawnFrame = int.MinValue;
            if (shadows.Length > MaxValues)
            {
                keptFrame = int.MinValue;
                return Mode.Draw;
            }
            shadows.CopyTo(kept);
            keptLength = shadows.Length;
            keptFrame = frame;
            keptCamera = camera;
            return Mode.Write;
        }
        var miss =
            keptFrame != frame ? Miss.NoFirstEye
            : drawnFrame != frame ? Miss.NotDrawn
            : camera != keptCamera ? Miss.OtherCamera
            : !shadows.SequenceEqual(kept.AsSpan(0, keptLength)) ? Miss.OtherShadows
            : Miss.None;
        LastMiss = miss;
        if (miss == Miss.None)
        {
            Reused++;
            return Mode.Reuse;
        }
        Drawn++;
        return Mode.Draw;
    }

    /// <summary>The last <see cref="Mode.Reuse"/> could not import the kept map and drew its own after all.</summary>
    public void FellBack()
    {
        Reused--;
        Drawn++;
        LastMiss = Miss.NoKeptMap;
    }

    /// <summary>The first eye's render function drew into the kept map on <paramref name="frame"/>.</summary>
    public void Written(int frame)
    {
        if (frame == keptFrame)
            drawnFrame = frame;
    }
}
