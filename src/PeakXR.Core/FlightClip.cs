using System;

namespace PeakXR.Core;

/// <summary>Where the flight screen's Animator stands (controller LoadingScreenPlane).</summary>
public enum FlightPart
{
    /// <summary>No flight screen.</summary>
    None,

    /// <summary>LoadingScreenPlaneIn, 8.02 s: the plane flies from 1.3 s, vanishes at 4.85 s, and the question marks
    /// stand in its place from 6.5 s.</summary>
    In,

    /// <summary>LoadingScreenPlaneLoop: the question marks pulse until the load is over.</summary>
    Loop,

    /// <summary>LoadingScreenPlaneOut: black after 1 s.</summary>
    Out,
}

/// <summary>
/// The rules that let the player see the whole flight clip. The clip is as long as the game made it, but a level often
/// loads faster, and the first frame of the level stands still for seconds. So the level's scene may only wake once the
/// question marks stand, where a still picture is calm, and the room stays until the clip has faded out, as the flat
/// screen does. Every wait has a limit in real time, since the clip follows the game's time.
/// </summary>
public static class FlightClip
{
    /// <summary>Seconds into <see cref="FlightPart.In"/> when the question marks have popped in (their last key is at
    /// 6.5 s).</summary>
    public const float MarksUp = 6.6f;

    /// <summary>Seconds into <see cref="FlightPart.Out"/> when the clip's Fade is black.</summary>
    public const float OutBlack = 1f;

    /// <summary>The longest the scene waits, from the start of its load. The game starts it 2 s into the clip.</summary>
    public const float HoldLimit = 6f;

    /// <summary>The longest the room stays after the load: as long as the flat game keeps its screen
    /// (LoadingScreen.cs:96 <c>Destroy(gameObject, 6f)</c>).</summary>
    public const float RoomLimit = 6f;

    /// <summary>Whether the loaded scene still waits. <paramref name="roomUp"/>: the player sees the flight in the
    /// headset. <paramref name="othersWait"/>: friends cannot start before this player is there.
    /// <paramref name="held"/>: seconds since the scene load started.</summary>
    public static bool HoldsScene(
        bool roomUp,
        bool othersWait,
        FlightPart part,
        float clip,
        float held
    ) => roomUp && !othersWait && part == FlightPart.In && clip < MarksUp && held < HoldLimit;

    /// <summary>Whether the flight room stays <paramref name="sinceLoad"/> seconds after the load ended.</summary>
    public static bool RoomStays(FlightPart part, float clip, float sinceLoad) =>
        sinceLoad < RoomLimit
        && (
            part is FlightPart.In or FlightPart.Loop || (part == FlightPart.Out && clip < OutBlack)
        );

    /// <summary>The clip's own fade to black (its Fade image, which the room hides), 0 to 1.</summary>
    public static float Dim(FlightPart part, float clip) =>
        part == FlightPart.Out ? Math.Clamp(clip / OutBlack, 0f, 1f) : 0f;
}
