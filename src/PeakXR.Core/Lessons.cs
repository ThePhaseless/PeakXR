using System;
using System.Collections.Generic;
using System.Globalization;

namespace PeakXR.Core;

/// <summary>One lesson of the training island; each has its own signpost, station and row in Help.</summary>
public enum LessonId : byte
{
    FirstSteps,
    Hands,
    Climbing,
    Camp,
    Team,
    Tools,
}

/// <summary>One thing the player does in a lesson.</summary>
public sealed class LessonStep
{
    /// <summary>Unique across all lessons, so it can name the step in a translation and in a log.</summary>
    public readonly string Id;
    public readonly string Title;

    /// <summary>What to do; goes through <see cref="LessonTable.Fill"/> before it is shown.</summary>
    public readonly string Sentence;

    /// <summary>How often it is to be done before it counts: <see cref="Hard"/> for a move that hangs on where the hand is
    /// and when it opens or closes while something moves, which works once by luck; 1 for the rest.</summary>
    public readonly int Times;

    public const int Hard = 3;

    public LessonStep(string id, string title, string sentence, int times = 1)
    {
        Id = id;
        Title = title;
        Sentence = sentence;
        Times = times;
    }
}

public sealed class Lesson
{
    public readonly LessonId Id;
    public readonly string Name;

    /// <summary>What the lesson holds, for its signpost.</summary>
    public readonly string Subtitle;

    /// <summary>Name of the game's own sprite for the signpost.</summary>
    public readonly string Sprite;
    public readonly IReadOnlyList<LessonStep> Steps;

    /// <summary>What the board shows after the last step.</summary>
    public readonly IReadOnlyList<string> Tips;

    public Lesson(
        LessonId id,
        string name,
        string subtitle,
        string sprite,
        LessonStep[] steps,
        params string[] tips
    )
    {
        Id = id;
        Name = name;
        Subtitle = subtitle;
        Sprite = sprite;
        Steps = steps;
        Tips = tips;
    }
}

/// <summary>Every word the training island shows, in one place so a translation fills one table.</summary>
public static class LessonTable
{
    public const string Island = "Training island";
    public const string NewHere = "New here? Start with First steps.";
    public const string Offer = "Try the training island?";
    public const string OfferYes = "Try it";
    public const string OfferNo = "Not now";
    public const string Skip = "Skip";
    public const string EndLesson = "End lesson";
    public const string Leave = "Leave";

    /// <summary>The hint while a hand reaches for the friend before there is a web: a title, then how.</summary>
    public const string LowerHand = "Lower your hand\nOpen it, then hold your palm out to them.";

    /// <summary>How often a step was done, of how often it is to be.</summary>
    public const string Count = "{done} / {times}";

    /// <summary>Stands in a sentence for the ping button, which differs per controller (#448).</summary>
    const string PingButton = "{ping}";

    /// <summary>In the order of <see cref="LessonId"/>.</summary>
    public static readonly IReadOnlyList<Lesson> All = new[]
    {
        new Lesson(
            LessonId.FirstSteps,
            "First steps",
            "walk, turn, crouch",
            "Shield",
            new LessonStep[]
            {
                new("walk", "Walk", "Push the move stick to walk where you look."),
                new(
                    "turn",
                    "Turn",
                    "Flick the turn stick; the settings pick snap or smooth turning."
                ),
                new("sprint", "Sprint", "Click the move stick while you walk."),
                new("crouch", "Crouch", "Crouch for real, or click the turn stick."),
                new(
                    "menu",
                    "Open and close the menu",
                    "Tap Menu, then point at Resume and pull the trigger."
                ),
                new("recenter", "Recenter", "Hold both sticks in until the ring fills."),
            },
            "Raise your off-hand wrist to read stamina and status.",
            "A rising note means yes. A falling note and a red sign mean no; the sign says why.",
            "If you look away, that sign waits at the edge of your view."
        ),
        new Lesson(
            LessonId.Hands,
            "Hands and items",
            "grab, throw, belt",
            "Reticle_Hand",
            new LessonStep[]
            {
                new("grab", "Pick up the apple", "Reach out and close your grip on it."),
                new("set-down", "Set it down", "Open your hand slowly."),
                new("from-sand", "Pick it up from the sand", "Stoop and grip it."),
                new(
                    "throw",
                    "Throw it",
                    "Swing your arm and open your hand, or hold the drop button and let go.",
                    LessonStep.Hard
                ),
                new("belt", "Put one on your belt", "Open your hand over a belt slot."),
                new(
                    "backpack",
                    "Put one in the backpack",
                    "Wear the pack, grip your shoulder for it, then open a full hand at a pocket."
                ),
            },
            "In the open pack, point at a pocket: grip takes the item, opening your hand puts one in.",
            "Your main hand's upper button drops an item too; hold it to throw."
        ),
        new Lesson(
            LessonId.Climbing,
            "Climbing",
            "wall, rope, piton",
            "PeakIcon",
            new LessonStep[]
            {
                new(
                    "rock",
                    "Climb the rock",
                    "Grip it and pull down, hand over hand. Open your hands to let go."
                ),
                new(
                    "rope",
                    "Climb the rope",
                    "Pull hand over hand, on vines too. Lean with the swing to swing higher."
                ),
                new(
                    "rope-to-rock",
                    "From the rope to the rock",
                    "Hold the rock with one hand, then let the rope go. Same on vines and chains.",
                    LessonStep.Hard
                ),
                new(
                    "piton",
                    "Set a piton",
                    "Hold the trigger and press it to the rock until it sits."
                ),
                new(
                    "hang",
                    "Hang from it",
                    "Grip its handle to rest. Open your hand to let go.",
                    LessonStep.Hard
                ),
            },
            "Hold the trigger and strike the piton with your free hand to set it sooner."
        ),
        new Lesson(
            LessonId.Camp,
            "Camp",
            "suitcase, cook, heal",
            "ScoutCampfire",
            new LessonStep[]
            {
                new("suitcase", "Open the suitcase", "Grip the lid and lift it slowly."),
                new(
                    "fire",
                    "Light the fire",
                    "Light the torch with the trigger, then hold it to the wood."
                ),
                new("cook", "Cook the marshmallow", "Hold it over the fire until it turns brown."),
                new("eat", "Eat it", "Hold it at your mouth. The trigger won't eat."),
                new(
                    "bandage",
                    "Bandage yourself",
                    "Your wrist shows the injury. Press the bandage to your chest or forearm."
                ),
            },
            "A lit torch or flare lights a fuse too. Touch and hold.",
            "Lay a hand on the scout statue and keep it there to bring friends back.",
            "Hold an amulet up under its altar socket to place it."
        ),
        new Lesson(
            LessonId.Team,
            "Team",
            "ping, feed, carry",
            "ScoutHiker",
            new LessonStep[]
            {
                new("ping", "Ping", "Point your hand and tap {ping}."),
                new(
                    "wave",
                    "Wave to your friend",
                    "Hold {ping}, move your hand to an emote and let go."
                ),
                new(
                    "feed",
                    "Feed your friend",
                    "Hold the food out to their face until the ring fills."
                ),
                new(
                    "web",
                    "Free them from the web",
                    "Hold an open palm out to them, then lower it.",
                    LessonStep.Hard
                ),
                new(
                    "carry",
                    "Carry them",
                    "Grip them with both hands and stand up. Grip them again to put them down.",
                    LessonStep.Hard
                ),
            },
            "Talk with a hand at your mouth. Cover your mouth with a flat palm to mute.",
            "Press a bandage to a friend's chest to heal them. Stuck in a web? Shake both hands hard.",
            "Passed out: hold both grips and triggers to give up; flick the turn stick up or down to watch another friend."
        ),
        new Lesson(
            LessonId.Tools,
            "Tools",
            "launcher, glider",
            "ArrowSide",
            new LessonStep[]
            {
                new(
                    "launcher",
                    "Shoot a rope",
                    "Grip its front with your free hand to aim, then shoot the rock.",
                    LessonStep.Hard
                ),
                new(
                    "parasol",
                    "Open the parasol",
                    "Grip the shaft with your free hand and push up."
                ),
                new(
                    "glide",
                    "Glide",
                    "Grip the wing with both hands and jump off the hill. Bank your arms to turn."
                ),
            },
            "Hold the bugle at your mouth to play it. Tilt the bell to change the note."
        ),
    };

    public static Lesson Get(LessonId id) => All[(int)id];

    /// <summary>The <see cref="Count"/> beside a step's name. Allocates; call when it changes.</summary>
    public static string Counted(string count, int done, int times) =>
        count
            .Replace(
                "{done}",
                done.ToString(CultureInfo.InvariantCulture),
                StringComparison.Ordinal
            )
            .Replace(
                "{times}",
                times.ToString(CultureInfo.InvariantCulture),
                StringComparison.Ordinal
            );

    /// <summary>The sentence with the ping hand's side and button name, as printed on the controller in hand. A null
    /// <paramref name="pingGlyph"/> (a Vive wand or WMR clicks its pad, <see cref="ControllerLabels.PrintedGlyph"/>)
    /// names that hand's pad. Allocates; call when the text is built.</summary>
    public static string Fill(string sentence, bool pingLeft, string pingGlyph)
    {
        string side = pingLeft ? "left " : "right ";
        return sentence.Replace(
            PingButton,
            pingGlyph == null ? "the " + side + "pad" : side + pingGlyph,
            StringComparison.Ordinal
        );
    }
}

public enum LessonPhase : byte
{
    /// <summary>No lesson.</summary>
    None,

    /// <summary>Waiting for the player to do the current step.</summary>
    Step,

    /// <summary>The step was done, or one of its times: the success cue plays before the next one.</summary>
    Confirm,

    /// <summary>Every step done or skipped: the tips stay until the lesson is stopped.</summary>
    Done,
}

/// <summary>Order and timing of one lesson at a time. A lesson always starts at its first step.</summary>
public sealed class LessonFlow
{
    public const float ConfirmSeconds = 1.4f;

    float timer;

    public LessonPhase Phase { get; private set; }

    /// <summary>The lesson taken, also while its tips show; null without one.</summary>
    public Lesson Lesson { get; private set; }

    /// <summary>The current step's place; the number of steps when done.</summary>
    public int Index { get; private set; }

    /// <summary>Steps the player did, without the skipped ones.</summary>
    public int Completed { get; private set; }

    /// <summary>How often the player has done the current step, of <see cref="LessonStep.Times"/>.</summary>
    public int Times { get; private set; }

    /// <summary>Null without a lesson and after its last step.</summary>
    public LessonStep Step =>
        Phase is LessonPhase.Step or LessonPhase.Confirm ? Lesson.Steps[Index] : null;

    public void Start(LessonId lesson)
    {
        Stop();
        Lesson = LessonTable.Get(lesson);
        Phase = LessonPhase.Step;
    }

    public void Stop()
    {
        Lesson = null;
        Index = Completed = Times = 0;
        Phase = LessonPhase.None;
    }

    public void Succeed()
    {
        if (Phase != LessonPhase.Step)
            return;
        if (++Times == Step.Times)
            Completed++;
        Phase = LessonPhase.Confirm;
        timer = ConfirmSeconds;
    }

    /// <summary>Skips the step with all its times; in the pause after a finished one, only the pause.</summary>
    public void Skip()
    {
        if (Phase is LessonPhase.Step or LessonPhase.Confirm)
            Next();
    }

    public void Tick(float dt)
    {
        if (Phase != LessonPhase.Confirm)
            return;
        timer -= dt;
        if (timer > 0f)
            return;
        if (Times < Step.Times)
            Phase = LessonPhase.Step;
        else
            Next();
    }

    /// <summary>0..1 for the board's bar; <paramref name="partial"/> is how much of the current time is done.</summary>
    public float Progress(float partial) =>
        Phase switch
        {
            LessonPhase.None => 0f,
            LessonPhase.Done => 1f,
            _ => Math.Clamp((Index + (Times + partial) / Step.Times) / Lesson.Steps.Count, 0f, 1f),
        };

    void Next()
    {
        Index++;
        Times = 0;
        Phase = Index < Lesson.Steps.Count ? LessonPhase.Step : LessonPhase.Done;
    }
}
