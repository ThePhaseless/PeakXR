using System;
using System.Collections;
using Peak;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.Interact;
using PeakXR.Interact.Physical;
using PeakXR.UI.Affordances;
using PeakXR.UI.Passport;
using PeakXR.VR;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PeakXR.Sandbox;

/// <summary>Hand checks from the #220 list: the Book of Bones carried past a skeleton, the amulet raised to its
/// altar socket, and the guidebook held at hand.</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>
    /// vr.584 (#148): the open Book of Bones carried past a skeleton's hips starts nothing. Only a still hand over a
    /// still body runs the revive (WorldHolds.cs:190-209, <c>BookRevive</c>): (a) the book hand swept across 0.4 m
    /// above the hips at about 1 m/s, (b) the body strafed both ways with the hand held there, and a control last: the
    /// hand held still over the hips does start the hold, stopped at its first progress. The bones are a local
    /// <c>Resources/Skeleton</c> with no owner, as in vr.84.
    /// </summary>
    IEnumerator HandCheckBookPastStep()
    {
        if (!Setting("Interaction", "BookOverBones", true))
        {
            stepSkip = "Interaction.BookOverBones is off";
            yield break;
        }
        Item book = null;
        foreach (var it in SandboxActions.Items)
        {
            if (it != null && it.CompareTag("BookOfBones"))
            {
                book = it;
                break;
            }
        }
        var prefab = Resources.Load("Skeleton") as GameObject;
        if (book == null || prefab == null)
        {
            stepSkip = book == null ? "no Book of Bones item" : "no Resources/Skeleton prefab";
            yield break;
        }
        var me = Character.localCharacter;
        bool wasSkeleton = me != null && me.data.isSkeleton;
        Skelleton skeleton = null;
        bool move = OffLeft;
        try
        {
            // The book first, then the bones: the rest pose with the book can sit inside the revive zone of bones
            // 0.55 m ahead (up to 0.9 m over the hips), and a dwell there would spoil the negatives.
            yield return GiveAndHold(book);
            if (!stepOk)
                yield break;
            var held = HeldItem();
            bool left = LocalHold.ItemInLeftHand;
            yield return GripTo(left, 1f, 0.1f);
            // As vr.84: a given book can have its ItemUses entry created empty before Item.Start fills it.
            var uses = held.GetData<OptionableIntItemData>(DataEntryKey.ItemUses);
            if (!uses.HasData && held.totalUses > 0)
            {
                uses.HasData = true;
                uses.Value = held.totalUses;
            }
            var rig = VRRig.Instance;
            var interaction = Interaction.instance;
            HeadFrame(out _, out _, out var right);
            // The sweep starts on the book hand's own side and crosses in front of the body.
            float side = left ? -1f : 1f;
            var rightWorld = Flat(rig.Origin.TransformDirection(right));
            var sideWorld = rightWorld * side;
            var spot = SandboxActions.FrontPoint(0.55f);
            if (Terrain(spot + Vector3.up * 2f, Vector3.down, 5f, out var ground))
                spot = ground.point;
            yield return ReachDown(left, () => spot + Vector3.up * 0.5f + sideWorld * 0.6f, 0.6f);
            skeleton = Object
                .Instantiate(prefab, spot + Vector3.up * 0.3f, Quaternion.identity)
                .GetComponent<Skelleton>();
            yield return Wait(1f);
            var bones = skeleton;
            Vector3 Over() => bones.Center() + Vector3.up * 0.4f;
            var startT = rig.Origin.InverseTransformPoint(Over() + sideWorld * 0.6f);
            var endT = rig.Origin.InverseTransformPoint(Over() - sideWorld * 0.6f);
            yield return MoveTrack(left, startT, 0.3f);
            if (OverReach(left) is { } farStart)
            {
                Fail(F($"sweep start: {farStart}, stooped {headDrop:0.00} m"));
                yield break;
            }
            // A clean start: nothing held on the bones before the hand moves.
            yield return WaitFor(
                () =>
                    WorldHolds.BookTarget == null
                    && !ReferenceEquals(interaction.currentHeldInteractible, bones),
                2f
            );
            if (
                WorldHolds.BookTarget != null
                || ReferenceEquals(interaction.currentHeldInteractible, bones)
            )
            {
                SetupSkip("the bones were already held before the sweep started");
                yield break;
            }

            float zoneMin = float.MaxValue;
            float zoneNow = float.MaxValue;
            float progressMax = 0f;
            bool heldOn = false;
            void Sample()
            {
                var hand = rig.Hand(left).position;
                zoneNow = HeatZone.Distance(
                    hand.N(),
                    bones.Center().N(),
                    ReadZone.ReviveRadius,
                    0f,
                    ReadZone.ReviveUp
                );
                zoneMin = Mathf.Min(zoneMin, zoneNow);
                heldOn |= ReferenceEquals(interaction.currentHeldInteractible, bones);
                progressMax = Mathf.Max(progressMax, interaction.constantInteractableProgress);
            }
            string Verdict(string pass, float mark)
            {
                if (zoneMin > 0f)
                    return F(
                        $"{pass} never brought the book hand into the revive zone (closest {zoneMin:0.00} m)"
                    );
                if (heldOn)
                    return $"{pass} held interact on the bones";
                if (progressMax > 0f)
                    return F($"{pass} ran interact progress to {progressMax:0.00}");
                return CueLog.Capture.Felt(left, CueFeel.Progress, mark, out var felt)
                    ? $"{pass} gave the book hand a progress ramp ({felt})"
                    : null;
            }

            // (a) The hand sweep: 1.2 m in 1.2 s.
            Affordance.ResetGate();
            float mark = CueMark();
            var sweep = MoveTrack(left, endT, 1.2f);
            while (sweep.MoveNext())
            {
                Sample();
                yield return sweep.Current;
            }
            for (float end = Now + 0.3f; Now < end; )
            {
                Sample();
                yield return null;
            }
            if (OverReach(left) is { } farEnd)
            {
                Fail(F($"sweep end: {farEnd}, stooped {headDrop:0.00} m"));
                yield break;
            }
            if (Verdict("the hand sweep", mark) is { } sweepWrong)
            {
                if (zoneMin > 0f)
                    SetupSkip(sweepWrong);
                else
                    Fail(sweepWrong);
                yield break;
            }
            string sweepNote = F($"sweep closest {zoneMin:0.00} m");

            // (b) The walk past: the hand stays at the sweep's end (fixed to the body) while the body strafes so the
            // hand crosses the hips, then back. The stick lets go only once the hand is past the zone's exit (0.55 m),
            // since a stop with the hand inside is a still body under a resting hand: the revive's own start.
            zoneMin = float.MaxValue;
            progressMax = 0f;
            heldOn = false;
            Affordance.ResetGate();
            mark = CueMark();
            float crossSpeed = 0f;
            foreach (float way in new[] { side, -side })
            {
                // The stick's x walks along the level right: +side carries the hand from the sweep's end across.
                var dir = rightWorld * way;
                Script(move).Stick = new Vector2(way, 0f);
                for (float end = Now + 4f; Now < end; )
                {
                    SetHand(left, endT);
                    Sample();
                    if (zoneNow <= 0f)
                    {
                        var v = me.data.avarageVelocity;
                        crossSpeed = Mathf.Max(crossSpeed, new Vector2(v.x, v.z).magnitude);
                    }
                    if (
                        Vector3.Dot(HandCheckFlat(rig.Hand(left).position - bones.Center()), dir)
                        >= 0.7f
                    )
                        break;
                    yield return null;
                }
                Script(move).Stick = Vector2.zero;
                for (float end = Now + 0.6f; Now < end; )
                {
                    SetHand(left, endT);
                    Sample();
                    yield return null;
                }
            }
            if (Verdict("the walk past", mark) is { } walkWrong)
            {
                if (zoneMin > 0f)
                    SetupSkip(walkWrong);
                else
                    Fail(walkWrong);
                yield break;
            }
            string walkNote = F($"walk closest {zoneMin:0.00} m at up to {crossSpeed:0.00} m/s");

            // The control: the same book held still over the hips does start the revive; stopped at its first
            // progress (the book dropped, the hand taken away). Without it the negatives prove nothing.
            yield return WaitFor(
                () =>
                    new Vector2(me.data.avarageVelocity.x, me.data.avarageVelocity.z).magnitude
                    < 0.05f,
                2f
            );
            yield return ReachDown(left, Over, 0.6f);
            if (OverReach(left) is { } farControl)
            {
                Fail(F($"control: {farControl}, stooped {headDrop:0.00} m"));
                yield break;
            }
            float started = 0f;
            for (float end = Now + 3f; Now < end && started <= 0f; )
            {
                SetHand(left, rig.Origin.InverseTransformPoint(Over()));
                if (ReferenceEquals(interaction.currentHeldInteractible, bones))
                    started = interaction.constantInteractableProgress;
                if (started <= 0f)
                    yield return null;
            }
            Script(left).Grip = 0f;
            float peak = started;
            var away = MoveTrack(left, Script(left).Position + right * side * 0.5f, 0.3f);
            while (away.MoveNext())
            {
                if (ReferenceEquals(interaction.currentHeldInteractible, bones))
                    peak = Mathf.Max(peak, interaction.constantInteractableProgress);
                yield return away.Current;
            }
            if (started <= 0f)
            {
                Fail(
                    $"control did not start: the negative proves nothing ({sweepNote}; {walkNote}; book target {Label(WorldHolds.BookTarget)}, hold on {Label(interaction.currentHeldInteractible)})"
                );
                yield break;
            }
            if (peak > 0.1f)
            {
                Fail(F($"control: the revive hold ran on to {peak:0.00} after its start"));
                yield break;
            }
            stepNote = F(
                $"{sweepNote}; {walkNote}; control started at {started:0.00}, stopped by {peak:0.00}"
            );
        }
        finally
        {
            Script(move).Stick = Vector2.zero;
            if (skeleton != null)
                Object.Destroy(skeleton.gameObject);
            if (me != null && !wasSkeleton && me.data.isSkeleton)
            {
                Fail("the book turned the local body into a skeleton: " + BodyState(me));
                me.data.SetSkeleton(false);
            }
        }
    }

    /// <summary>The level part of <paramref name="v"/>, length kept (<see cref="Flat"/> normalizes).</summary>
    static Vector3 HandCheckFlat(Vector3 v) => new(v.x, 0f, v.z);

    /// <summary>
    /// vr.585: the amulet raised to its socket (<see cref="WorldHolds.SocketDistance"/>, WorldHolds.Summit.cs:40;
    /// the Peak altar's 2.7 m sockets held up over the head under them, <see cref="AltarSocket.Reach"/>) runs the
    /// statue's hold with the progress ramp on the amulet hand until it goes in (RPC_InsertAmulet,
    /// Peak/ScoutStatue.cs:172-185). The free hand stays at rest and nothing points: this is the raise, not vr.89b's
    /// pointed grip. The altar is emptied locally and restored. Peak only.
    /// </summary>
    IEnumerator HandCheckAmuletRaisedStep()
    {
        if (!Setting("Interaction", "AmuletInSocket", true))
        {
            stepSkip = "Interaction.AmuletInSocket is off";
            yield break;
        }
        var statue = Object.FindFirstObjectByType<ScoutStatue>();
        var slots =
            statue != null ? GameMember.Field<ScoutStatue, int[]>("hasAmulets")(statue) : null;
        AmuletBase amulet = null;
        foreach (var it in SandboxActions.Items)
        {
            if (
                slots != null
                && it != null
                && (it.itemTags & Item.ItemTags.ScoutAmulet) != 0
                && it.TryGetComponent(out AmuletBase a)
                && a.amuletIndex >= 0
                && a.amuletIndex < slots.Length
            )
            {
                amulet = a;
                break;
            }
        }
        if (statue == null || amulet == null || statue.amuletObjects == null)
        {
            stepSkip =
                statue == null
                    ? "no scout statue loaded (Peak only)"
                    : "no amulet with a socket index";
            yield break;
        }
        var saved = (int[])slots.Clone();
        try
        {
            // An empty altar: the amulet's own type's socket (AltarSocket.For).
            for (int i = 0; i < slots.Length; i++)
                slots[i] = -1;
            int socket = amulet.amuletIndex;
            var socketAt = WorldHolds.SocketCenter(statue.amuletObjects[socket]);
            var front = StatueFront(statue);
            // As vr.89b: given and gripped 2.5 m out, aimed at the ground, then carried in (a grip closed fresh
            // beside the statue resolves to the statue, vr72).
            yield return WarpBeside(socketAt, 2.5f, front);
            var me = Character.localCharacter;
            yield return Landed(me);
            yield return GiveAndHold(amulet.GetComponent<Item>());
            if (!stepOk)
                yield break;
            var held = HeldItem();
            bool left = LocalHold.ItemInLeftHand;
            bool free = !left;
            HeadFrame(out _, out var level, out _);
            // Both hands turned away from the statue for the whole step: a closed scripted grip reads as a point
            // (GripIntent.IsPointing), and the amulet hand aimed at the statue would be vr.89b again.
            HoldTurn(left, HandLook(-level, Vector3.up));
            HoldTurn(free, HandLook(Vector3.down, level));
            LookAtPoint(Feet(me));
            yield return Wait(0.3f);
            yield return GripTo(left, 1f, 0.1f);
            yield return Wait(0.2f);
            yield return WarpBeside(socketAt, 0.7f, front);
            yield return Landed(me);
            var interaction = Interaction.instance;
            if (
                ReferenceEquals(interaction.currentHeldInteractible, statue)
                || !ReferenceEquals(HeldItem(), held)
            )
            {
                Fail(
                    $"the statue's hold ran before the raise ({PhysicalInteraction.LastGripNote})"
                );
                yield break;
            }
            var rig = VRRig.Instance;
            int holdsBefore = WorldHolds.StatueHolds;
            LookAtHand(left);
            float mark = CueMark();
            float interact = GameTiming.InteractSeconds(statue, me);
            // The raise is sampled from its first frame: the hold may start (socket reach and dwell) before the
            // 0.6 s move ends, and only a hand still outside the reach then makes it early.
            const float raise = 0.6f;
            var from = Script(left).Position;
            float start = Now;
            float end = start + raise + interact + 2f;
            float closest = float.MaxValue;
            bool reached = false;
            bool inReach = false;
            bool earlyHold = false;
            bool targeted = false;
            bool pointed = false;
            bool guarded = false;
            float progress = 0f;
            bool Inserted() =>
                Array.IndexOf(slots, socket) >= 0 || !ReferenceEquals(HeldItem(), held);
            while (Now < end && !Inserted())
            {
                float t = (Now - start) / raise;
                var goal = rig.Origin.InverseTransformPoint(AmuletOffer(socketAt));
                SetHand(left, HandScript.Along(from.N(), goal.N(), t).U());
                if (t >= 1f && !guarded)
                {
                    guarded = true;
                    if (OverReach(left) is { } far)
                    {
                        Fail("reach guard: " + far);
                        yield break;
                    }
                }
                float d = WorldHolds.SocketDistance(rig.Hand(left).position, socketAt);
                closest = Mathf.Min(closest, d);
                reached |= d <= 0f;
                inReach |= d <= WorldHolds.SocketReach;
                earlyHold |= !inReach && WorldHolds.StatueHolds > holdsBefore;
                targeted |= WorldHolds.SocketTarget == socket;
                pointed |=
                    PhysicalInteraction.HandAction(true) == GripPressAction.Interact
                    || PhysicalInteraction.HandAction(false) == GripPressAction.Interact;
                if (ReferenceEquals(interaction.currentHeldInteractible, statue))
                    progress = Mathf.Max(progress, interaction.constantInteractableProgress);
                yield return null;
            }
            bool inserted = Inserted();
            bool holdStarted = progress > 0f || WorldHolds.StatueHolds > holdsBefore;
            var where = F(
                $"socket {socketAt.y - Feet(me).y:0.00} m over the feet, raised hand closest {closest:0.00} m from its offer spot, socket picked {targeted}, hold {progress:0.00} of {interact:0.0} s, inserted {inserted}"
            );
            if (!reached)
                Fail("the raised hand never reached the socket's offer spot: " + where);
            else if (earlyHold)
                Fail(
                    $"the statue's hold started before the raise came within {WorldHolds.SocketReach:0.00} m of the socket: {where}"
                );
            else if (pointed)
                Fail(
                    $"a pointed grip pressed interact during the raise ({PhysicalInteraction.LastGripNote}): {where}"
                );
            else if (!targeted)
                Fail($"WorldHolds never picked socket {socket}: {where}");
            else if (!holdStarted)
                Fail("the raise did not start the statue's hold: " + where);
            else if (!inserted)
                Fail("the statue's hold ran but the amulet did not go in: " + where);
            if (!stepOk)
                yield break;
            yield return ExpectFeel(left, CueFeel.Progress, mark, within: CueMark() - mark + 1f);
            if (stepOk)
                stepNote = $"{where}; {cueNote}";
        }
        finally
        {
            Array.Copy(saved, slots, slots.Length);
        }
    }

    /// <summary>
    /// vr.587: the guidebook opened by its trigger (Action_Guidebook) is posed at the book hand, not in front of the
    /// camera where vanilla lerps it (A/Guidebook.cs LateUpdate). ui.passport moves <c>guidebook.bookTransform</c>
    /// in <c>OnBeforeRender</c> (PoseGuidebook) to <c>HandBook.GuidebookTarget</c>, which puts the live open centre on
    /// the <c>HandBook.TryPose</c> centre; the item root stays in the hand. Still, read at the end of
    /// <see cref="GuidebookFrames"/> frames and judged on the medians (<see cref="GuidebookEdgeMedian"/>): the book on
    /// its pose and the hand bone at the open book's outer edge (its edge hold's hand point,
    /// <see cref="GuidebookEdgeWorld"/>) unless the hand sat too near the eyes for the edge on most of those frames
    /// (the count noted), and the open centre no nearer the eyes than <c>BookPose.OpenNearest</c>; the page as the left
    /// eye sees it logged (<see cref="PageView"/>, <c>[selftest] page-view Guidebook &lt;hand&gt;</c>), not judged
    /// against master at this pose under the chin (vr.598 judges it at the natural hold); then after a 0.3 m sideways
    /// hand move, read again in the same phase, the book within <see cref="GuidebookOnPose"/> of its pose (median) and
    /// its travel within <see cref="GuidebookOnPose"/> of the pose's own, which itself travels at least
    /// <see cref="GuidebookMinPoseTravel"/>: near the chin the 0.25 m eye floor (option B) moves the pose less than the
    /// hand, so the hand's 0.3 m is no measure of the book's.
    /// </summary>
    IEnumerator HandCheckGuidebookStep()
    {
        if (PassportFeature.Settings == null || !PassportFeature.Settings.GuidebookAtHand.Value)
        {
            stepSkip = "UI.Passport GuidebookAtHand is off";
            yield break;
        }
        yield return GiveAndHold(FindItem(SandboxActions.Items, "Guidebook"));
        if (!stepOk)
            yield break;
        if (HeldItem() is not Guidebook guidebook)
        {
            Fail($"the held {Label(HeldItem())} is no Guidebook");
            yield break;
        }
        bool left = LocalHold.ItemInLeftHand;
        yield return ReadyHand(left);
        yield return GripForUse(left);
        // Held until it opens, released at once: the use toggles, so a long hold could shut it again.
        Script(left).TriggerTouch = true;
        Script(left).Trigger = 1f;
        yield return WaitFor(
            () => HandBook.OpenGuidebook() != null,
            GameTiming.Budget(GameTiming.UseSeconds(guidebook), 1f)
        );
        Script(left).Trigger = 0f;
        if (HandBook.OpenGuidebook() == null)
        {
            Fail($"the trigger did not open the guidebook (use way {WayOf(guidebook)})");
            yield break;
        }
        // The free hand out of the page's view (both builds park it alike), then settle the opening animation and the
        // glance before measuring.
        yield return ParkFreeHand(left);
        LookAtHand(left);
        yield return GlanceSettled(1f);
        yield return Wait(0.3f);
        // Read in one phase (each frame's end, as rendered) and judged on the median of several frames: the first
        // frame under the bound was biased low, and a frame read between the pose and the controller's next move high.
        var info = new ItemHoldInfo();
        bool bookLeft = HandBook.BookInLeftHand();
        bool grips = info.Bind(guidebook) && info.IsBook;
        yield return GuidebookEdgeMedian(guidebook, bookLeft);
        float gap = guidebookPoseGap;
        if (!(gap <= 0.05f))
        {
            Fail(
                F(
                    $"the open guidebook sits {gap:0.00} m from its pose at the hand (median of {GuidebookFrames} frames)"
                )
            );
            yield break;
        }
        // Where the book and its pose were in that phase: the follow below is judged against the pose's own travel.
        var at = guidebookAt;
        var wantAt = guidebookWant;
        // Under the chin the book is drawn smaller rather than nearer: its centre stays BookPose.OpenNearest away.
        float near = grips ? GuidebookCentreFromEyes(guidebook) : float.NaN;
        // Not judged against master here (NaN), so any reason it returns is that the page was not measured.
        var viewWhy = GuidebookPageViewJudge(
            guidebook,
            bookLeft,
            float.NaN,
            float.NaN,
            "the chin, looking at the hand (vr.587)",
            out var view
        );
        if (viewWhy != null)
        {
            Fail(viewWhy);
            yield break;
        }
        if (grips && !(near >= BookPose.OpenNearest - OpenNearestSlack))
        {
            Fail(
                F(
                    $"the open guidebook's centre is {near:0.000} real m from the eyes, nearer than {BookPose.OpenNearest:0.00} (drawn at {HandBook.GuidebookScale(guidebook):0.00} of its size){view}"
                )
            );
            yield break;
        }
        // The hand bone at the open book's outer edge, where the edge hold puts it (HandBook.TryPose's hand point).
        float edgeOff = grips ? guidebookEdgeOff : float.NaN;
        string moved = grips ? guidebookMoved : null;
        if (moved == null && !(edgeOff <= BookOnOpenEdge))
        {
            Fail(
                F(
                    $"the hand bone sits {edgeOff:0.000} m from the open guidebook's outer edge (median of {GuidebookFrames} frames, pose gap {gap:0.000} m; book grips {info.IsBook})"
                )
            );
            yield break;
        }
        // A page turned and back must be the page it was: its canvas once shrank with the book in the hand, and the text
        // with it (#377).
        var pages = guidebook.renderCamera.targetTexture;
        var asOpened = Pixels(pages);
        bool turned = HandBook.FlipPage(1);
        yield return Wait(1.2f);
        bool back = HandBook.FlipPage(-1);
        yield return Wait(1.2f);
        int changed = PixelsChanged(asOpened, Pixels(pages));
        string turnNote = F(
            $"; a page turned and back changed {100f * changed / asOpened.Length:0.00} % of its pixels"
        );
        Plugin.Log.LogInfo("[selftest] page-turn" + turnNote);
        if (!turned || !back || changed > asOpened.Length / 500)
        {
            Fail(
                $"the guidebook's pages are not what they were (turned {turned}, back {back})"
                    + turnNote
            );
            yield break;
        }
        // Again with the eyes on the page, as it is read: looking at the hand, the step missed the glove over it (#377).
        yield return GloveSweep(guidebook, left);
        yield return LookAtGuidebookPage(guidebook, exact: true);
        yield return new WaitForEndOfFrame();
        var hiddenWhy = PagesHidden(
            guidebook,
            "the chin, looking at the page (vr.587)",
            out var pagesNote
        );
        pagesNote += F(
            $"; the glove {GloveGap(guidebook, left) * 1000f:0} mm off the page's edge, at least {gloveSwept * 1000f:0} mm while the body turned to it"
        );
        // Into the text past the border of its page (half the spread).
        float border = 0.5f * PageBorder * Vector3.Distance(pageCorners[0], pageCorners[3]);
        if (hiddenWhy == null && !(gloveSwept > -border))
            hiddenWhy = "the glove swept over the page's text as the body turned to it";
        yield return ShotAt("vr-587-page", guidebook.bookTransform.position);
        if (hiddenWhy != null)
        {
            Fail(hiddenWhy + pagesNote);
            yield break;
        }
        bool Pages(Vector3[] c) => GuidebookPage(guidebook, c);
        yield return WristBehindPage(!left, Pages, guidebook.bookTransform, "vr-587-wrist-behind");
        if (!stepOk)
            yield break;
        var heldAt = Script(left).Position;
        yield return PageOverSlot(left, Pages, guidebook.bookTransform, "vr-587-over-slot");
        if (!stepOk)
            yield break;
        pagesNote += wristNote + faceNote;
        yield return MoveTrack(left, heldAt, 0.3f);
        // The look went to the page for the shot: back to the hand, as the first read had it.
        LookAtHand(left);
        yield return GlanceSettled(1f);
        yield return Wait(0.3f);
        HeadFrame(out _, out _, out var right);
        var to = Script(left).Position + right * (left ? -0.3f : 0.3f);
        yield return MoveTrack(left, to, 0.2f);
        yield return Wait(0.3f);
        // Read in the same phase as before the move (each frame's end, medians): under option B the book keeps its
        // centre 0.25 m from the eyes, so it travels as far as its pose does, not as far as the hand.
        yield return GuidebookEdgeMedian(guidebook, bookLeft);
        float after = guidebookPoseGap;
        float shifted = Vector3.Distance(guidebookAt, at);
        float poseTravel = Vector3.Distance(guidebookWant, wantAt);
        var note = F(
            $"{gap:0.000} m from the pose at the hand, hand bone {edgeOff:0.000} m from the outer edge's hand point (medians of {GuidebookFrames} frames, the hand too near the eyes for the edge on {guidebookMovedFrames} of {GuidebookFrames} frames){(moved != null ? " (" + moved + ", not judged)" : "")}, centre {near:0.000} real m from the eyes (rig x{VRRig.Instance.Scale:0.000}) at {HandBook.GuidebookScale(guidebook):0.00} of its size{view}{turnNote}{pagesNote}; after a 0.3 m hand move {after:0.000} m from the new pose (median of {GuidebookFrames} frames), moved {shifted:0.000} m against the pose's own {poseTravel:0.000} m (PoseGuidebook, HandBook.GuidebookTarget)"
        );
        if (
            !(after <= GuidebookOnPose)
            || !(Mathf.Abs(shifted - poseTravel) <= GuidebookOnPose)
            || !(poseTravel >= GuidebookMinPoseTravel)
        )
        {
            Fail("the guidebook did not follow the hand: " + note);
            yield break;
        }
        // #394: the hand pulled in under the chin, the head level.
        yield return NearPose(
            bookLeft,
            false,
            "Guidebook",
            c => GuidebookPage(guidebook, c),
            guidebook.bookTransform
        );
        if (!stepOk)
            yield break;
        // Closed again by the trigger, held for the use time as the open was (a 0.15 s tap never finishes the cast).
        Script(left).Trigger = 1f;
        bool using2 = false;
        float cast2 = 0f;
        float squeeze = Now;
        yield return WaitFor(
            () =>
            {
                using2 |= guidebook.isUsingPrimary;
                cast2 = Mathf.Max(cast2, guidebook.castProgress);
                return HandBook.OpenGuidebook() == null;
            },
            GameTiming.Budget(GameTiming.UseSeconds(guidebook), 1f)
        );
        Script(left).Trigger = 0f;
        if (HandBook.OpenGuidebook() != null)
            Fail(
                F(
                    $"the second trigger squeeze did not close the guidebook: held {Now - squeeze:0.00} s, primary use started {using2}, cast progress {cast2:0.00} of {GameTiming.UseSeconds(guidebook):0.00} s"
                )
            );
        else
        {
            yield return Frames(2);
            var cover = guidebook.bookTransform.GetComponentInChildren<Renderer>();
            if (cover.sortingOrder != 0 || cover.sharedMaterial.renderQueue > 2500)
                Fail("the closed guidebook still draws over the hand UI");
            else
            {
                stepNote = F($"{note}; closed by a {Now - squeeze:0.00} s squeeze");
                // #396: last, as it takes the book.
                yield return DestroyOpenGuidebook(guidebook, left);
            }
        }
    }
}
