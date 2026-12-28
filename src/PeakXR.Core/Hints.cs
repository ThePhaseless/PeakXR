using System;
using System.Numerics;
using System.Text;

namespace PeakXR.Core;

/// <summary>The places a hint plate can be asked for, one plate each. A refusal, a mark or a notice uses the slot of
/// the hand it is reported for.</summary>
public enum HintSlot : byte
{
    RefusalLeft,
    RefusalRight,
    CoachLeft,
    CoachRight,
    Friend,
    SecondGrip,

    /// <summary>What the hand would take or is holding on to: also the web struggle, the lunge and the piton.</summary>
    Target,

    /// <summary>The item in the hand.</summary>
    Held,
}

/// <summary>The side of a plate its pointer stands on.</summary>
public enum HintSide : byte
{
    None,
    Bottom,
    Top,
    Left,
    Right,
}

/// <summary>One plate as <see cref="HintOrder.Choose"/> sees it, in degrees of the view.</summary>
public struct HintBox
{
    /// <summary>Somebody asks for it now. A plate that only fades out hides no other.</summary>
    public bool Wanted;

    /// <summary><see cref="HintOrder.Rank"/>: the lower one stays.</summary>
    public int Rank;
    public Vector2 Centre;
    public Vector2 Half;

    /// <summary>Hidden by a higher one's box, until it is <see cref="HintOrder.ClearDegrees"/> away. Kept between
    /// frames.</summary>
    public bool Covered;

    /// <summary>The answer.</summary>
    public bool Shown;
}

/// <summary>Which hints stay when two want one place: a refusal first, then a running bar, then what teaches.</summary>
public static class HintOrder
{
    /// <summary>Most navy plates at once. Refusals do not count.</summary>
    public const int MaxNavy = 2;

    /// <summary>How far (degrees) a hidden plate has to be from the one that hid it to come back.</summary>
    public const float ClearDegrees = 2f;

    private const int RefusalRank = 0;

    /// <summary>The place in the order, lowest first. Both hands' refusals share one, and both hands' coaching.</summary>
    public static int Rank(HintSlot slot, bool hasBar) =>
        slot switch
        {
            HintSlot.RefusalLeft or HintSlot.RefusalRight => RefusalRank,
            _ when hasBar => 1,
            HintSlot.CoachLeft or HintSlot.CoachRight => 2,
            HintSlot.Friend => 3,
            HintSlot.SecondGrip => 4,
            HintSlot.Target => 5,
            _ => 6,
        };

    /// <summary>Sets <see cref="HintBox.Shown"/> of the first <paramref name="count"/> boxes. Of two with one rank the
    /// earlier one goes first. Two refusals never hide each other: each is about its own hand.</summary>
    public static void Choose(HintBox[] boxes, int count)
    {
        for (int i = 0; i < count; i++)
            boxes[i].Shown = false;
        int navy = 0;
        for (int i = Next(boxes, count, -1); i >= 0; i = Next(boxes, count, i))
        {
            ref var box = ref boxes[i];
            if (!box.Wanted)
            {
                box.Covered = false;
                continue;
            }
            if (box.Rank == RefusalRank)
            {
                box.Shown = true;
                continue;
            }
            box.Covered = Touches(boxes, count, i, box.Covered ? ClearDegrees : 0f);
            box.Shown = !box.Covered && navy < MaxNavy;
            if (box.Shown)
                navy++;
        }
    }

    /// <summary>The box that follows <paramref name="last"/> by rank, then by index; -1 after the last one.</summary>
    private static int Next(HintBox[] boxes, int count, int last)
    {
        int next = -1;
        for (int i = 0; i < count; i++)
        {
            int rank = boxes[i].Rank;
            bool after =
                last < 0 || rank > boxes[last].Rank || (rank == boxes[last].Rank && i > last);
            if (after && (next < 0 || rank < boxes[next].Rank))
                next = i;
        }
        return next;
    }

    /// <summary>The box is within <paramref name="gap"/> of one already shown, all of which rank higher.</summary>
    private static bool Touches(HintBox[] boxes, int count, int at, float gap)
    {
        for (int i = 0; i < count; i++)
        {
            if (!boxes[i].Shown)
                continue;
            var apart =
                Vector2.Abs(boxes[i].Centre - boxes[at].Centre) - boxes[i].Half - boxes[at].Half;
            if (apart.X < gap && apart.Y < gap)
                return true;
        }
        return false;
    }
}

/// <summary>
/// One how row of a hint. A hint is one string: its first line says what happens, each later one how, and a how line
/// that starts with <c>[X]</c> draws X as a key cap. A space before the bracket keeps it plain text
/// (<see cref="HintText.FromGame"/>).
/// </summary>
/// <param name="Key">The key cap's text, or null.</param>
/// <param name="Text">The rest of the row, empty when the key says it all.</param>
public readonly record struct HintLine(string Key, string Text)
{
    /// <summary>Rows a plate has room for.</summary>
    public const int MaxRows = 4;

    /// <summary>The title of <paramref name="text"/>. Its how rows go into <paramref name="rows"/>, which has room for
    /// <see cref="MaxRows"/>; blank ones, and any past the last place, are left out.</summary>
    public static string Split(string text, HintLine[] rows, out int count)
    {
        count = 0;
        if (string.IsNullOrEmpty(text))
            return "";
        var lines = text.Split('\n');
        for (int i = 1; i < lines.Length && count < MaxRows; i++)
        {
            string line = lines[i].Trim();
            if (line.Length > 0)
                rows[count++] = lines[i][0] == '[' ? Row(line) : new HintLine(null, line);
        }
        return lines[0].Trim();
    }

    private static HintLine Row(string line)
    {
        int end = line.IndexOf(']');
        return end > 1
            ? new HintLine(line[1..end], line[(end + 1)..].Trim())
            : new HintLine(null, line);
    }
}

/// <summary>
/// Sizes a plate around its measured texts and says where each part goes, in pixels from the plate's middle, y up. The
/// room left around the content is the same on opposite sides, counted from the deepest the crooked edge can reach.
/// Reused by its plate, so a new layout allocates nothing.
/// </summary>
public sealed class HintLayout
{
    private const float KeyPadX = 14f;

    /// <summary>Room for a letter's tail, which hangs out of the measured text (<see cref="TextHeight"/>).</summary>
    private const float KeyPadY = 14f;
    private const float KeyGap = 12f;
    private const float RowGap = 20f;

    public Vector2 Size { get; private set; }
    public Vector2 Title { get; private set; }
    public Vector2 Bar { get; private set; }
    public Vector2 BarSize { get; private set; }

    /// <summary>Middle of each row's key cap; meaningless where <see cref="KeySizes"/> is zero.</summary>
    public Vector2[] Keys { get; } = new Vector2[HintLine.MaxRows];

    /// <summary>Size of each row's key cap, zero for a row without one.</summary>
    public Vector2[] KeySizes { get; } = new Vector2[HintLine.MaxRows];

    /// <summary>Middle of each row's text.</summary>
    public Vector2[] Texts { get; } = new Vector2[HintLine.MaxRows];

    /// <summary>Width a row's text wraps at beside a key cap whose own text is <paramref name="keyText"/> wide (0
    /// without one), so that the whole row keeps to <see cref="HintLook.MaxWidth"/>.</summary>
    public static float TextWidth(float keyText) =>
        keyText > 0f ? HintLook.MaxWidth - keyText - 2f * KeyPadX - KeyGap : HintLook.MaxWidth;

    /// <summary>The height a text counts with, and the middle of it: from the top of a capital on its first line to the
    /// baseline of its last. A font's own line box stands half a letter over the capitals, and the room over a title was
    /// twice the room under the last row.</summary>
    public static float TextHeight(
        float firstBaseline,
        float lastBaseline,
        float capital,
        out float middle
    )
    {
        float top = firstBaseline + capital;
        middle = (top + lastBaseline) / 2f;
        return top - lastBaseline;
    }

    /// <summary>A title with <paramref name="count"/> how rows under it. All sizes are of the texts alone; a row
    /// without a key cap has a zero in <paramref name="keyTexts"/>.</summary>
    public void WithRows(Vector2 title, Vector2[] keyTexts, Vector2[] texts, int count)
    {
        var content = title;
        for (int i = 0; i < count; i++)
        {
            KeySizes[i] =
                keyTexts[i].X > 0f
                    ? keyTexts[i] + 2f * new Vector2(KeyPadX, KeyPadY)
                    : Vector2.Zero;
            content.X = MathF.Max(content.X, KeySizes[i].X + Gap(i) + texts[i].X);
            content.Y += RowGap + RowHeight(i);
        }
        float under = Place(title, content);
        for (int i = 0; i < count; i++)
        {
            float height = RowHeight(i);
            float y = under - RowGap - height / 2f;
            float left = -(KeySizes[i].X + Gap(i) + texts[i].X) / 2f;
            Keys[i] = new Vector2(left + KeySizes[i].X / 2f, y);
            Texts[i] = new Vector2(left + KeySizes[i].X + Gap(i) + texts[i].X / 2f, y);
            under = y - height / 2f;
        }

        float Gap(int row) => KeySizes[row].X > 0f && texts[row].X > 0f ? KeyGap : 0f;
        float RowHeight(int row) => MathF.Max(KeySizes[row].Y, texts[row].Y);
    }

    /// <summary>A title with the progress bar under it, in place of the rows.</summary>
    public void WithBar(Vector2 title)
    {
        BarSize = new Vector2(MathF.Max(title.X, HintLook.BarWidth), HintLook.BarHeight);
        float under = Place(title, new Vector2(BarSize.X, title.Y + RowGap + BarSize.Y));
        Bar = new Vector2(0f, under - RowGap - BarSize.Y / 2f);
    }

    /// <summary>Where the pointer on the middle of <paramref name="side"/> ends (<see cref="CutShape.PointTo"/>).</summary>
    public Vector2 Tip(HintSide side) =>
        side switch
        {
            HintSide.Bottom => new Vector2(0f, -Size.Y / 2f - HintLook.PointerHeight),
            HintSide.Top => new Vector2(0f, Size.Y / 2f + HintLook.PointerHeight),
            HintSide.Left => new Vector2(-Size.X / 2f - HintLook.PointerHeight, 0f),
            HintSide.Right => new Vector2(Size.X / 2f + HintLook.PointerHeight, 0f),
            _ => Vector2.Zero,
        };

    /// <summary>Sizes the plate and places the title; returns the title's lower edge.</summary>
    private float Place(Vector2 title, Vector2 content)
    {
        Size =
            content
            + 2f * new Vector2(HintLook.PadX + HintLook.Depth, HintLook.PadY + HintLook.Depth);
        Title = new Vector2(0f, (content.Y - title.Y) / 2f);
        return content.Y / 2f - title.Y;
    }
}

/// <summary>Where a plate is in the view, and which way from it something lies.</summary>
public static class HintPlace
{
    /// <summary>A direction in the head's own space (z ahead) as degrees right and up of the view. One behind the head
    /// lies more than 90 degrees to its side.</summary>
    public static Vector2 ViewDegrees(Vector3 local) =>
        new Vector2(
            MathF.Atan2(local.X, local.Z),
            MathF.Atan2(local.Y, MathF.Sqrt(local.X * local.X + local.Z * local.Z))
        ) * UnityQuat.Rad2Deg;

    /// <summary>The side of a plate at <paramref name="plate"/> that faces <paramref name="spot"/>, both in degrees of the
    /// view.</summary>
    public static HintSide Toward(Vector2 plate, Vector2 spot)
    {
        var way = spot - plate;
        if (MathF.Abs(way.X) > MathF.Abs(way.Y))
            return way.X > 0f ? HintSide.Right : HintSide.Left;
        return way.Y > 0f ? HintSide.Top : HintSide.Bottom;
    }
}

/// <summary>Colours (sRGB 0..1) and sizes (pixels of <c>SpatialRuntime.MinDegreesPerPixel</c>, 0.045 degrees, before
/// <c>UI.TextScale</c>) of the hint plates. The bar takes its colours from <see cref="UiLook"/>.</summary>
public static class HintLook
{
    public static readonly Vector3 Plate = UiLook.Window;

    /// <summary>The plate of a refusal.</summary>
    public static readonly Vector3 Refused = new Vector3(0x7d, 0x24, 0x30) / 255f;
    public static readonly Vector3 Title = UiLook.Cream;
    public static readonly Vector3 How = UiLook.Soft;
    public static readonly Vector3 RefusedHow = new Vector3(0xf3, 0xcf, 0xd2) / 255f;
    public static readonly Vector3 Key = UiLook.Cream;
    public static readonly Vector3 KeyText = UiLook.Window;

    public const float TitlePixels = 45f;
    public const float HowPixels = 30f;

    /// <summary>Titles and rows wrap at this width.</summary>
    public const float MaxWidth = 480f;

    /// <summary>Least room between the content and the plate's crooked edge.</summary>
    public const float PadX = 30f;
    public const float PadY = 20f;

    /// <summary>The deepest a plate's side comes in from its rect.</summary>
    public const float Depth = 5.5f;

    /// <summary>A plate is cut this much smaller than it is drawn: <see cref="CutShape"/> cuts anything over 400 wide
    /// like a window, deeper than <see cref="Depth"/>, and at this scale the widest plate stays under that.</summary>
    public const float CutScale = 1.4f;

    public const float BarWidth = 400f;
    public const float BarHeight = 36f;
    public const float BarFrame = 5f;
    public const float PointerWidth = 42f;
    public const float PointerHeight = 20f;

    /// <summary>The parts of a plate that each have their own outline (<see cref="Seed"/>).</summary>
    public const int PlatePart = 0;
    public const int BarPart = 1;

    /// <summary>The first row's key cap; the other rows' follow.</summary>
    public const int KeyPart = 2;
    public const int Parts = KeyPart + HintLine.MaxRows;

    /// <summary>The fixed seed of one part of a slot's plate: no two look alike, and none changes between frames.</summary>
    public static int Seed(HintSlot slot, int part) => ((int)slot * Parts + part + 1) * 7919;
}

/// <summary>What the plate over a held item is made of (<see cref="HintText.Held"/>). The five action texts are the
/// game's own, null while it shows none.</summary>
public struct HeldPrompt
{
    public string Main;
    public string Secondary;
    public string Scroll;
    public string Drop;
    public string Throw;

    /// <summary>What the bare trigger does with the item (<see cref="ItemUse.Trigger"/>).</summary>
    public TriggerUse Route;
    public UseGesture Use;

    /// <summary>The use runs for as long as the trigger is held (<c>usingTimePrimary</c> above 0).</summary>
    public bool Hold;

    /// <summary><see cref="ItemHoldTable.CanUse"/> with the hands as they are, so that the text asks for both hands
    /// exactly when the use would be refused.</summary>
    public bool CanUse;
    public bool ItemInLeft;

    /// <summary>Opening the hand drops the item, so nothing has to be said about it.</summary>
    public bool ReleaseToDrop;

    /// <summary>The drop button (<see cref="ControllerLabels.KeyCap"/>), null for none.</summary>
    public string DropKey;
}

/// <summary>The mod's own hint lines, in the form <see cref="HintLine"/> reads. A lower-case one is a how line for a
/// title the game writes.</summary>
public static class HintText
{
    public const string Lift = "Lift\nto open the suitcase";
    public const string RaiseHand = "Raise your hand\nthe item is there,\nyour hand is too low";
    public const string ThumbsUp = "Thumbs up\ntouch and lift your thumb";

    /// <summary>A dwell that only needs the hand to rest: a bandage on the body, the Book of Bones.</summary>
    public const string HoldStill = "hold still";

    /// <summary>An amulet near its statue.</summary>
    public const string BringHere = "bring it here";

    /// <summary>A burning torch near what it lights.</summary>
    public const string HoldFlame = "hold the flame to it";
    public const string LightFirst = "[Trigger] light it first";

    /// <summary>A friend picked up with one hand.</summary>
    public const string TakeHold = "take hold with both hands";
    public const string CarryBothHands = "[Grip] with both hands";

    /// <summary>An item held out to a friend.</summary>
    public const string GiveHold = "[Trigger] hold, or keep still";

    /// <summary>The same for an item that only the trigger gives (<see cref="HandOver.SqueezeOnly"/>).</summary>
    public const string GiveTrigger = "[Trigger] hold";
    public const string PushCard = "push the card in here";

    // Refusals whose site needs other words than DenyText's (all in Refusals).
    public const string FireNotLit = "Fire not lit\nLight the fire first";

    /// <summary>A flare cap let go too early.</summary>
    public const string CapPulledShort = "Not lit\nPull the cap further";

    /// <summary>A cursed item's trigger away from the face.</summary>
    public const string CursedToEyes = "Careful, it harms you\nHold it at your eyes to use it";

    /// <summary>The same item already at the face, from a low hand.</summary>
    public const string CursedRaiseHand = "Careful, it harms you\nRaise your hand to use it";
    public const string InviteOnDesktop = "Invite window is open\nLook at your desktop";
    public const string RopeNotYours = "Someone else's rope\nOnly they can swing it";
    public const string RopeTooFlat = "Rope hangs too flat\nGrab a steeper part";
    public const string FeedFromFront = "Wrong side\nStand in front of them";
    public const string FeedFromBehind = "Wrong side\nStand behind them";

    /// <summary>A friend's worn pack, reached for from their front.</summary>
    public const string PackFromBehind = "Wrong side\nGo behind them";

    /// <summary>At the friend, before the feed.</summary>
    public const string FeedPetrifies = "Would petrify you\n[Trigger] hold to do it anyway";

    /// <summary>The other hand's trigger, which feeds with no hand-over.</summary>
    public const string FeedHoldOut = "Would petrify you\nHold it out to them first";
    public const string PingSky = "Nothing to ping there\nPoint at the ground";
    public const string PitonNotSelected = "Can't place this one\nTake it from its slot again";
    public const string PitonKnockedDown = "Not now\nGet back up first";
    public const string KeyFieldFull = "No room left\nDelete a letter first";
    public const string KeyRejected = "Not allowed here\nTry another key";
    public const string PokeCovered = "Something covers it\nTouch the button itself";
    public const string PokeDrag = "Can't drag by touch\nUse the laser";
    public const string CardLoading = "Already loading\nWait a moment";
    public const string CardCantBoard = "Can't board now\nTry again in a moment";
    public const string GiveUpFistsClosed = "Not yet\nOpen your hands first";
    public const string PackInTheirHand = "They are holding it\nWait until they wear it";
    public const string WatchNobody = "No one there\nPoint at a friend";
    public const string WatchRefused = "Can't watch them\nPoint at someone else";

    /// <summary>The head is too far from a body that cannot follow.</summary>
    public const string BodyStays = "Your body stays here\nStep back to it";
    public const string RecenterNoRig = "Can't recenter now\nTry again in a moment";
    public const string ReportSaving = "Still saving\nWait a moment";
    public const string ReportNotSaved = "Report not saved\nThe log says why";

    /// <summary>Spectating with nobody to switch to: the one refusal with nothing the player can do.</summary>
    public const string WatchNoOneElse = "No one else to watch";

    // Notices.
    public const string PocketsFullSwapped = "Pockets full\nSwapped into your hand";
    public const string ClimbWithGrip = "Climb\n[Grip]";
    public const string BodyWaits = "Your body waits here\nStep back to it";
    public const string LongCrouch = "Still crouched\nStand up, or hold both sticks in to recenter";
    public const string SandboxRun = "Sandbox run\nProgress is not saved";

    /// <summary>Every refusal text a site brings in place of <see cref="DenyText"/>'s.</summary>
    public static readonly string[] Refusals =
    {
        FireNotLit,
        CapPulledShort,
        CursedToEyes,
        CursedRaiseHand,
        InviteOnDesktop,
        RopeNotYours,
        RopeTooFlat,
        FeedFromFront,
        FeedFromBehind,
        PackFromBehind,
        FeedPetrifies,
        FeedHoldOut,
        PingSky,
        PitonNotSelected,
        PitonKnockedDown,
        KeyFieldFull,
        KeyRejected,
        PokeCovered,
        PokeDrag,
        CardLoading,
        CardCantBoard,
        GiveUpFistsClosed,
        PackInTheirHand,
        WatchNobody,
        WatchRefused,
        BodyStays,
        RecenterNoRig,
        ReportSaving,
        ReportNotSaved,
        WatchNoOneElse,
    };

    /// <summary>Where to stand to feed an item whose feed window is centred <paramref name="feedAngle"/> degrees off the
    /// friend's front.</summary>
    public static string WrongSide(float feedAngle) =>
        MathF.Abs(feedAngle) > 90f ? FeedFromBehind : FeedFromFront;

    /// <summary>The hint at an item's second grip.</summary>
    /// <param name="oneHandEnough"><see cref="ItemHoldTable.CanUse"/> without the second hand.</param>
    public static string SecondHand(bool oneHandEnough) =>
        oneHandEnough
            ? "Hold with both hands\n[Grip] to steady your aim"
            : "Hold with both hands\n[Grip] to use it";

    /// <summary>The game's own text as part of a hint: a line of it that starts with <c>[</c>, such as a player's name with
    /// a clan tag, is no key. The same instance when there is none.</summary>
    public static string FromGame(string text) =>
        text?.Replace("\n[", "\n [", StringComparison.Ordinal);

    /// <summary>A friend's plate at the target while nothing is fed by hand (<c>Social.FeedAtMouth</c> off): what a grip
    /// does with them, if anything, and what the free hand's trigger does with the held item. Builds strings.</summary>
    /// <param name="action">The game's words for the grip, or null.</param>
    /// <param name="feed">The game's words for the item on them ("heal Bob").</param>
    public static string OnFriend(string action, string how, string feed, bool triggerLeft)
    {
        var text = new StringBuilder();
        if (Has(action))
            text.Append(action).Append('\n').Append(how);
        Row(text, ControllerLabels.KeyCap("TRIGGER", triggerLeft), feed, " hold");
        return text.ToString();
    }

    /// <summary>What the held item does and how, or null when there is nothing to say. Its first action is the title.
    /// Builds strings: call it only when something in <paramref name="item"/> changed.</summary>
    public static string Held(in HeldPrompt item)
    {
        var text = new StringBuilder();
        if (Has(item.Main))
            text.Append(item.Main).Append('\n').Append(MainHow(item));
        // A '#' left in it stands for a friend's name: that action is the friend's plate.
        if (Has(item.Secondary) && !item.Secondary.Contains('#'))
            Row(text, ControllerLabels.KeyCap("TRIGGER", !item.ItemInLeft), item.Secondary);
        if (Has(item.Scroll))
            Row(text, "Stick", item.Scroll);
        if (!item.ReleaseToDrop && item.DropKey != null)
            DropRow(text, item);
        return text.Length > 0 ? text.ToString() : null;
    }

    private static string MainHow(in HeldPrompt item)
    {
        if (!item.CanUse)
            return "[Grip] hold it with both hands";
        return item.Route switch
        {
            TriggerUse.Mouth => "hold it at your mouth",
            TriggerUse.Gesture => item.Use == UseGesture.Commune
                ? "hold it eye to eye"
                : "hold it up to your eyes",
            _ => item.Hold ? "[Trigger] hold" : "[Trigger]",
        };
    }

    private static void DropRow(StringBuilder text, in HeldPrompt item)
    {
        bool first = text.Length == 0;
        bool drop = Has(item.Drop);
        if (drop)
            Row(text, item.DropKey, item.Drop);
        if (!Has(item.Throw))
            return;
        if (drop && !first)
            text.Append(", hold: ").Append(item.Throw);
        else if (drop || !first)
            Row(text, item.DropKey, "hold: " + item.Throw);
        else
            Row(text, item.DropKey, item.Throw, " hold");
    }

    /// <summary>One action with its key. The first one becomes the title, with its key alone under it, or with
    /// <paramref name="how"/>.</summary>
    private static void Row(StringBuilder text, string key, string action, string how = "")
    {
        if (text.Length == 0)
            text.Append(action).Append("\n[").Append(key).Append(']').Append(how);
        else
            text.Append("\n[").Append(key).Append("] ").Append(action);
    }

    private static bool Has(string text) => !string.IsNullOrWhiteSpace(text);
}
