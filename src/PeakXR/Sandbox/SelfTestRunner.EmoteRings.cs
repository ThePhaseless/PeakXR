using System;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using PeakXR.Core;
using PeakXR.Emotes;
using PeakXR.Framework;
using PeakXR.UI.Common;
using PeakXR.UI.Wheels;
using PeakXR.UI.World;
using PeakXR.VR;
using UnityEngine;
using UnityEngine.UI;
using Vector3 = UnityEngine.Vector3;

namespace PeakXR.Sandbox;

/// <summary>The emote wheel's two rings, all 16 emotes at once (#439).</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Most the body may move level (m) and the rig may turn (degrees) while sticks are pushed.</summary>
    const float EmoteRingsWalk = 0.1f;
    const float EmoteRingsTurn = 1f;

    /// <summary>Farthest a drawn point of the wheel may sit from the direction to its centre, degrees.</summary>
    const float EmoteRingsHalfView = 45f;

    /// <summary>Points sampled along each side of a slice's drawn wedge.</summary>
    const int EmoteRingsGrid = 13;

    /// <summary>Most a gap between two slices may differ from the inner ring's, as a share of a slice's width: 0.6 mm on
    /// the default wheel.</summary>
    const float EmoteRingsGapSlack = 0.002f;

    /// <summary>How far up the body is warped, m: about 0.8 s of fall.</summary>
    const float EmoteRingsDrop = 3f;

    const string EmoteRingsWave = "A_Scout_Emote_Wave";

    // Resolved by the step: a member the game renamed fails it, not the whole runner.
    AccessTools.FieldRef<CharacterAnimations, bool> emoteRingsEmoting;

    /// <summary>What <see cref="EmoteRingsWatch"/> saw at every end of frame since <see cref="Begin"/>.</summary>
    sealed class EmoteRingsSeen
    {
        public bool On = true;

        /// <summary>Frames of the whole step a page button of the game showed on the open wheel, and all open frames.</summary>
        public int Buttons;
        public int Open;

        /// <summary>Times the chosen emote changed.</summary>
        public int Changes;
        public float Walked;
        public float Turned;
        public bool Emoted;

        EmoteWheelData chosen;
        Vector3 from;
        float yaw;

        public void Begin(EmoteWheel wheel)
        {
            Changes = 0;
            Walked = Turned = 0f;
            Emoted = false;
            chosen = UIWheelsFeature.Chosen(wheel);
            from = Character.localCharacter.Center;
            yaw = VRRig.Instance.Origin.eulerAngles.y;
        }

        public void Sample(EmoteWheel wheel, bool open, bool emoting)
        {
            if (open)
            {
                Open++;
                if (
                    wheel.nextButton.gameObject.activeSelf || wheel.prevButton.gameObject.activeSelf
                )
                    Buttons++;
            }
            var now = UIWheelsFeature.Chosen(wheel);
            if (now != chosen)
                Changes++;
            chosen = now;
            Walked = Mathf.Max(Walked, FlatDistance(Character.localCharacter.Center, from));
            Turned = Mathf.Max(
                Turned,
                Mathf.Abs(Mathf.DeltaAngle(yaw, VRRig.Instance.Origin.eulerAngles.y))
            );
            Emoted |= emoting;
        }
    }

    IEnumerator EmoteRingsWatch(EmoteWheel wheel, EmoteRingsSeen seen)
    {
        var endOfFrame = new WaitForEndOfFrame();
        while (true)
        {
            yield return endOfFrame;
            // Asked after the wait: the step may have ended, or stopped VR, in the frame that just closed.
            if (!seen.On || wheel == null || Character.localCharacter == null)
                yield break;
            seen.Sample(
                wheel,
                GUIManager.instance.emoteWheel.activeInHierarchy,
                emoteRingsEmoting(Character.localCharacter.refs.animations)
            );
        }
    }

    /// <summary>
    /// vr.674 (#439): the emote wheel shows both of the game's pages at once, each hand opening it in turn. The inner ring
    /// is page 1 at the wheel's set size and the outer one page 2 with the same pictures, closed like the inner one, and no
    /// slice lies over another, also while one is hovered. The hand picks all 16 and nothing in the centre or past the
    /// edge; at rest it looks no name up; between the rings it does not flicker. The other hand's laser picks both rings,
    /// an outer slice up to its sides, and nothing in the narrow gap between two, and the choice stays when the hand takes
    /// over from it. The sticks do nothing. Letting go plays the emote. The backflip, which needs the ground, is grey in
    /// the air, wakes under a resting hand on landing and is refused when let go before. Last, VR stops with the wheel
    /// open, and flat play has the game's own pages back.
    /// </summary>
    IEnumerator EmoteRingsStep()
    {
        var gui = GUIManager.instance;
        var pointer = UIWorldFeature.Settings?.PointerHand;
        var wheel =
            gui != null && gui.emoteWheel != null
                ? gui.emoteWheel.GetComponentInChildren<EmoteWheel>(true)
                : null;
        if (
            wheel == null
            || wheel.pages != 2
            || wheel.slices.Length != 8
            || pointer == null
            || !Plugin.Settings.TryGetEntry<string>("Input", "DominantHand", out var dominant)
        )
        {
            Fail(
                $"needs the emote wheel with 2 pages of 8 (has {(wheel != null ? $"{wheel.pages} of {wheel.slices.Length}" : "no wheel")}) and the PointerHand and DominantHand settings"
            );
            yield break;
        }
        emoteRingsEmoting = GameMember.Field<CharacterAnimations, bool>("emoting");
        EmotePlayPin();
        string handWas = dominant.Value;
        var pointerWas = pointer.Value;
        var seen = new EmoteRingsSeen();
        OnRestore(() =>
        {
            seen.On = false;
            dominant.Value = handWas;
            pointer.Value = pointerWas;
            // The step sets page 2 before each open; one that stopped there leaves flat play on page 1.
            if (wheel != null)
                UIWheelsFeature.WheelPage(wheel) = 0;
        });
        seen.Begin(wheel);
        StartCoroutine(EmoteRingsWatch(wheel, seen));
        var notes = new List<string>();
        foreach (bool main in new[] { false, true })
        {
            dominant.Value = main ? "Left" : "Right";
            yield return Frames(3);
            if (VRInput.LeftHanded != main)
            {
                Fail($"Input.DominantHand {dominant.Value} did not make that the main hand");
                yield break;
            }
            pointer.Value = main ? PointerHandMode.Left : PointerHandMode.Right;
            // The wheel opens on the hand that is not the main one.
            bool hand = !main;
            var start = Script(hand).Position;
            yield return EmoteRingsOpen(hand, wheel);
            if (!stepOk)
                yield break;
            yield return EmoteRingsDrawn(hand, wheel, start, notes);
            if (!stepOk)
                yield break;
            yield return EmoteRingsPicks(hand, wheel, seen, start);
            if (!stepOk)
                yield break;
            yield return EmoteRingsLaser(hand, wheel, start);
            if (!stepOk)
                yield break;
            yield return EmoteRingsSticks(hand, wheel, seen, start, notes);
            if (!stepOk)
                yield break;
            yield return EmoteRingsPlay(hand, wheel, start, notes);
            if (!stepOk)
                yield break;
            yield return EmoteRingsAir(hand, wheel, seen, start, notes);
            if (!stepOk)
                yield break;
        }
        pointer.Value = pointerWas;
        if (seen.Open == 0 || seen.Buttons > 0)
        {
            Fail($"the game's page buttons showed on {seen.Buttons} of {seen.Open} open frames");
            yield break;
        }
        notes.Add($"no page button on {seen.Open} open frames");
        // The game's buttons come back from here on.
        seen.On = false;
        yield return EmoteRingsFlat(!VRInput.LeftHanded, wheel, notes);
        if (stepOk)
            stepNote = string.Join("; ", notes);
    }

    /// <summary>Holds the emote button until the wheel, left on page 2 as flat play may, is up and has settled.</summary>
    IEnumerator EmoteRingsOpen(bool hand, EmoteWheel wheel)
    {
        UIWheelsFeature.WheelPage(wheel) = 1;
        Script(hand).Secondary = true;
        yield return Until(
            () => GUIManager.instance.emoteWheel.activeInHierarchy,
            2f,
            "emote wheel did not open"
        );
        yield return Wait(0.3f);
    }

    IEnumerator EmoteRingsClose(bool hand)
    {
        Script(hand).Secondary = false;
        yield return Until(
            () => !GUIManager.instance.emoteWheel.activeInHierarchy,
            1f,
            "emote wheel did not close"
        );
    }

    /// <summary>Waits for a standing, conscious body that plays no emote.</summary>
    IEnumerator EmoteRingsStand(string when)
    {
        var c = Character.localCharacter;
        yield return Until(
            () =>
                !c.warping
                && c.data.isGrounded
                && c.data.fallSeconds <= 0f
                && c.data.fullyConscious
                && !emoteRingsEmoting(c.refs.animations),
            8f,
            $"{when}: the body did not come to stand"
        );
    }

    /// <summary>Tracking-space spot <paramref name="travel"/> m from the wheel's centre toward a slice.</summary>
    static Vector3 EmoteRingsSpot(Vector3 start, UIWheelSlice slice, float travel) =>
        start
        + VRRig.Instance.Origin.InverseTransformVector(
            Quaternion.AngleAxis(EmotePlaySliceTurn, slice.transform.forward)
                * slice.transform.up
                * travel
        );

    /// <summary>Moves the hand from the centre at <paramref name="start"/> onto the middle of slice
    /// <paramref name="index"/>.</summary>
    IEnumerator EmoteRingsOnto(bool hand, Vector3 start, int index, float seconds = 0.15f)
    {
        var slices = RadialWheels.EmoteSlices;
        if (index >= slices.Length)
        {
            Fail($"the wheel closed before the hand reached slice {index}");
            yield break;
        }
        yield return MoveTrack(
            hand,
            EmoteRingsSpot(
                start,
                slices[index],
                WheelSegment.Reach(UIWheelsFeature.Size.Value * 0.5f, index / 8)
            ),
            seconds
        );
    }

    /// <summary>Fails the step unless letting go now would play <paramref name="want"/> (null: nothing).</summary>
    void EmoteRingsExpect(EmoteWheel wheel, EmoteWheelData want, string when)
    {
        var got = UIWheelsFeature.Chosen(wheel);
        if (got != want)
            Fail(
                $"{when}: chosen '{(got != null ? got.anim : "nothing")}', not '{(want != null ? want.anim : "nothing")}'"
            );
        else if (string.IsNullOrEmpty(wheel.selectedEmoteName.text) != (want == null))
            Fail($"{when}: the name label reads '{wheel.selectedEmoteName.text}'");
        else if (want != null)
        {
            // White letters over sunlit sand read only on their dark plate, and only where it reaches.
            var shown = wheel.selectedEmoteName;
            var at = shown.transform.parent.Find("PeakXR_EmoteNamePlate");
            var plate = at != null ? at.GetComponent<UnityEngine.UI.Image>() : null;
            var room = plate != null ? plate.rectTransform.rect : default;
            if (
                plate == null
                || !plate.isActiveAndEnabled
                || !room.Contains(
                    at.InverseTransformPoint(shown.transform.TransformPoint(shown.textBounds.min))
                )
                || !room.Contains(
                    at.InverseTransformPoint(shown.transform.TransformPoint(shown.textBounds.max))
                )
            )
                Fail($"{when}: the name '{shown.text}' has no dark plate behind it");
        }
    }

    /// <summary>Where a slice draws a point of the wedge's art, in the world: share of its width out and degrees
    /// round.</summary>
    static Vector3 EmoteRingsPoint(UIWheelSlice slice, float fraction, float degrees)
    {
        var rect = (RectTransform)slice.transform;
        var spot = WheelSegment.OnRing(fraction, degrees, RingWedge.RingOf(slice));
        return rect.TransformPoint(new Vector3(spot.X, spot.Y, 0f) * rect.rect.width);
    }

    /// <summary>A point by the border between a slice and its clockwise neighbour, in the world: as deep in the ring as
    /// <paramref name="fraction"/> is in the inner one, and <paramref name="across"/> of a slice's width past the
    /// border.</summary>
    static Vector3 EmoteRingsBorder(UIWheelSlice slice, float fraction, float across)
    {
        var rect = (RectTransform)slice.transform;
        int ring = RingWedge.RingOf(slice);
        var centre = WheelSegment.RingOffset(ring, 1f);
        return rect.TransformPoint(
            new Vector3(
                across - centre.X,
                fraction + ring * WheelSegment.RingStepFraction - centre.Y,
                0f
            ) * rect.rect.width
        );
    }

    static Vector3 EmoteRingsMiddle(UIWheelSlice slice) =>
        EmoteRingsPoint(slice, WheelSegment.MidFraction, WheelSegment.MidDegrees);

    /// <summary>The slice other than <paramref name="skip"/> whose drawn wedge covers a point, or -1.</summary>
    static int EmoteRingsUnder(UIWheelSlice[] slices, Vector3 point, int skip = -1)
    {
        for (int i = 0; i < slices.Length; i++)
        {
            if (i == skip)
                continue;
            if (RingWedge.Contains(slices[i], point))
                return i;
        }
        return -1;
    }

    /// <summary>Fails the step when a drawn point of one slice lies on another; gives the farthest point's angle from the
    /// wheel's centre as the eye sees it.</summary>
    float EmoteRingsClear(UIWheelSlice[] slices, string when)
    {
        var eye = VRRig.Instance.Head.position;
        var centre = slices[0].transform.position - eye;
        float widest = 0f;
        for (int i = 0; i < slices.Length; i++)
        for (int r = 0; r < EmoteRingsGrid; r++)
        for (int a = 0; a < EmoteRingsGrid; a++)
        {
            var point = EmoteRingsPoint(
                slices[i],
                Mathf.Lerp(
                    WheelSegment.InnerFraction,
                    WheelSegment.OuterFraction,
                    r / (EmoteRingsGrid - 1f)
                ),
                Mathf.Lerp(
                    WheelSegment.StartDegrees,
                    WheelSegment.EndDegrees,
                    a / (EmoteRingsGrid - 1f)
                )
            );
            widest = Mathf.Max(widest, Vector3.Angle(centre, point - eye));
            int under = EmoteRingsUnder(slices, point, i);
            if (under >= 0)
            {
                Fail($"{when}: slice {i} is drawn over slice {under}");
                return widest;
            }
        }
        if (widest > EmoteRingsHalfView)
            Fail(F($"{when}: the wheel reaches {widest:0.0} deg from its centre"));
        return widest;
    }

    /// <summary>A slice's wedge as its mesh and the sprite's alpha draw it, whatever the hit test says.</summary>
    sealed class EmoteRingsArt
    {
        readonly Transform at;
        readonly Texture2D art;
        readonly Vector3[] spots;
        readonly Vector2[] uv;
        readonly int[] triangles;

        public EmoteRingsArt(UIWheelSlice slice)
        {
            var image = (Image)slice.GetComponentInChildren<Mask>(true).graphic;
            at = image.transform;
            art = image.sprite.texture;
            var rect = image.rectTransform.rect;
            var outer = UnityEngine.Sprites.DataUtility.GetOuterUV(image.sprite);
            // Image's own quad, then the effects on it, as Graphic.DoMeshGeneration does.
            using var vh = new VertexHelper();
            vh.AddVert(
                new Vector3(rect.xMin, rect.yMin),
                Color.white,
                new Vector2(outer.x, outer.y)
            );
            vh.AddVert(
                new Vector3(rect.xMin, rect.yMax),
                Color.white,
                new Vector2(outer.x, outer.w)
            );
            vh.AddVert(
                new Vector3(rect.xMax, rect.yMax),
                Color.white,
                new Vector2(outer.z, outer.w)
            );
            vh.AddVert(
                new Vector3(rect.xMax, rect.yMin),
                Color.white,
                new Vector2(outer.z, outer.y)
            );
            vh.AddTriangle(0, 1, 2);
            vh.AddTriangle(2, 3, 0);
            foreach (var effect in image.GetComponents<BaseMeshEffect>())
                effect.ModifyMesh(vh);
            var mesh = new Mesh();
            vh.FillMesh(mesh);
            spots = mesh.vertices;
            uv = mesh.uv;
            triangles = mesh.triangles;
            UnityEngine.Object.Destroy(mesh);
        }

        /// <summary>Whether the wedge is solid at a world point.</summary>
        public bool Draws(Vector3 world)
        {
            Vector2 p = at.InverseTransformPoint(world);
            for (int i = 0; i < triangles.Length; i += 3)
            {
                int a = triangles[i],
                    b = triangles[i + 1],
                    c = triangles[i + 2];
                Vector2 ab = spots[b] - spots[a],
                    ac = spots[c] - spots[a],
                    ap = p - (Vector2)spots[a];
                float area = ab.x * ac.y - ab.y * ac.x;
                float s = (ap.x * ac.y - ap.y * ac.x) / area;
                float t = (ab.x * ap.y - ab.y * ap.x) / area;
                if (s < 0f || t < 0f || s + t > 1f)
                    continue;
                var spot = uv[a] + s * (uv[b] - uv[a]) + t * (uv[c] - uv[a]);
                return art.GetPixelBilinear(spot.x, spot.y).a >= 0.5f;
            }
            return false;
        }
    }

    /// <summary>Fails the step unless both rings are closed: at three depths, the gap between every two neighbours is as
    /// wide as between the first two inner slices.</summary>
    void EmoteRingsClosed(UIWheelSlice[] slices, string side, List<string> notes)
    {
        const float Step = 0.0005f;
        var art = Array.ConvertAll(slices, s => new EmoteRingsArt(s));
        foreach (float fraction in new[] { 0.25f, WheelSegment.MidFraction, 0.43f })
        {
            float like = 0f,
                widest = 0f;
            for (int i = 0; i < slices.Length; i++)
            {
                var self = slices[i].transform;
                var clockwise = Quaternion.AngleAxis(-45f, self.forward) * self.up;
                int first = i / 8 * 8;
                int next = Array.FindIndex(
                    slices,
                    first,
                    8,
                    s => Vector3.Angle(s.transform.up, clockwise) < 1f
                );
                float gap = 0f;
                for (float across = -0.03f; next >= 0 && across <= 0.03f; across += Step)
                {
                    var point = EmoteRingsBorder(slices[i], fraction, across);
                    if (!art[i].Draws(point) && !art[next].Draws(point))
                        gap += Step;
                }
                if (i == 0)
                    like = gap;
                widest = Mathf.Max(widest, gap);
                if (next < 0 || gap <= 0f || Mathf.Abs(gap - like) > EmoteRingsGapSlack)
                {
                    Fail(
                        F(
                            $"{side}: slices {i} and {next} are {gap * 100f:0.0} % of a slice apart at {fraction:0.00}, the first inner two {like * 100f:0.0} %"
                        )
                    );
                    return;
                }
            }
            notes.Add(
                F(
                    $"{side}: gaps at {fraction:0.00} up to {widest * 100f:0.0} % of a slice, inner {like * 100f:0.0} %"
                )
            );
        }
    }

    /// <summary>Fails the step unless every outer picture is the inner ring's: as big, turned the same, and straight out
    /// by the ring's step.</summary>
    void EmoteRingsPictures(UIWheelSlice[] slices, float width, string side)
    {
        for (int i = 8; i < slices.Length; i++)
        {
            var picture = ((EmoteWheelSlice)slices[i]).image.rectTransform;
            var like = ((EmoteWheelSlice)slices[i - 8]).image.rectTransform;
            Vector2 size = Vector3.Scale(picture.rect.size, picture.lossyScale);
            Vector2 want = Vector3.Scale(like.rect.size, like.lossyScale);
            float turned = Quaternion.Angle(picture.rotation, like.rotation);
            float step = Vector3.Distance(picture.position, like.position) / width;
            if (
                Mathf.Abs(size.x / want.x - 1f) > 0.01f
                || Mathf.Abs(size.y / want.y - 1f) > 0.01f
                || turned > 0.5f
                || Mathf.Abs(step - WheelSegment.RingStepFraction) > 0.003f
            )
                Fail(
                    F(
                        $"{side}: picture {i} is {size.x:0.0000} x {size.y:0.0000} m, turned {turned:0.0} deg and {step:0.000} of a slice farther out, not {want.x:0.0000} x {want.y:0.0000} m, 0 deg and {WheelSegment.RingStepFraction:0.000}"
                    )
                );
        }
    }

    /// <summary>Both rings as they open, then with an inner and an outer slice hovered, each with its shot.</summary>
    IEnumerator EmoteRingsDrawn(bool hand, EmoteWheel wheel, Vector3 start, List<string> notes)
    {
        string side = Side(hand);
        var slices = RadialWheels.EmoteSlices;
        int page = UIWheelsFeature.WheelPage(wheel);
        if (page != 0 || slices.Length != wheel.data.Length || slices.Length != 16)
        {
            Fail(
                $"{side}: opened on page {page + 1} with {slices.Length} slices for {wheel.data.Length} emotes, not page 1 with 16"
            );
            yield break;
        }
        for (int i = 0; i < slices.Length; i++)
        {
            var slice = slices[i] as EmoteWheelSlice;
            if (
                slice == null
                || !slice.isActiveAndEnabled
                || slice.image == null
                || !slice.image.isActiveAndEnabled
                || UIWheelsFeature.SliceEmote(slice) != wheel.data[i]
            )
            {
                Fail($"{side}: slice {i} is not shown with '{wheel.data[i].anim}' and its picture");
                yield break;
            }
        }
        EmoteRingsExpect(wheel, null, $"{side}: just opened");

        static float Width(UIWheelSlice s) =>
            ((RectTransform)s.transform).rect.width * Mathf.Abs(s.transform.lossyScale.x);
        float width = Width(slices[0]);
        for (int i = 1; i < slices.Length; i++)
            if (Mathf.Abs(Width(slices[i]) / width - 1f) > 0.01f)
                Fail(
                    F(
                        $"{side}: slice {i}'s rect is {Width(slices[i]):0.0000} m wide, not {width:0.0000}"
                    )
                );
        var rig = VRRig.Instance;
        var eye = rig.Head.position;
        var centre = slices[0].transform.position;
        // The wheel is drawn nearer the eye than the hand and shrunk to look as big as WheelSize there.
        float seenSize =
            2f
            * WheelSegment.OuterFraction
            * width
            / Mathf.Max(0.01f, Vector3.Distance(eye, centre));
        float wanted =
            UIWheelsFeature.Size.Value
            / Mathf.Max(0.01f, Vector3.Distance(eye, rig.Hand(hand).position));
        if (Mathf.Abs(seenSize / wanted - 1f) > 0.02f)
            Fail(F($"{side}: the inner ring looks {seenSize / wanted:0.000} times its set size"));
        if (!OnTop.IsOnTop(slices[8].GetComponentInChildren<UnityEngine.UI.Graphic>()))
            Fail($"{side}: the outer slices are depth tested");
        var wrist = HudSplit.WristRoot;
        if (wrist != null && wrist.gameObject.activeInHierarchy)
        {
            int below = wrist.GetComponentInParent<Canvas>().sortingOrder;
            int order = slices[8].GetComponentInParent<Canvas>().sortingOrder;
            if (order <= below)
                Fail($"{side}: the wheel sorts at {order}, the wrist display at {below}");
        }
        float half = EmoteRingsClear(slices, $"{side}: at rest");
        EmoteRingsClosed(slices, side, notes);
        EmoteRingsPictures(slices, width, side);
        float Seen(UIWheelSlice s) =>
            Vector3.Angle(
                EmoteRingsPoint(s, WheelSegment.MidFraction, WheelSegment.StartDegrees) - eye,
                EmoteRingsPoint(s, WheelSegment.MidFraction, WheelSegment.EndDegrees) - eye
            );
        notes.Add(
            F(
                $"{side}: half-angle {half:0.0} deg, a slice {Seen(slices[0]):0.0} deg wide in the inner ring, {Seen(slices[8]):0.0} in the outer"
            )
        );
        if (!stepOk)
            yield break;

        foreach (int i in new[] { 0, 8 })
        {
            string ring = i == 0 ? "inner" : "outer";
            yield return EmoteRingsOnto(hand, start, i);
            // The game's animator grows the hovered slice.
            yield return Wait(0.4f);
            EmoteRingsExpect(wheel, wheel.data[i], $"{side}: hand on the first {ring} slice");
            EmoteRingsClear(slices, $"{side}: with an {ring} slice hovered");
            notes.Add(F($"{side}: hovered {ring} slice {Width(slices[i]) / width:0.00} times"));
            yield return ShotAt($"vr-674-{ring}-{side}", WheelAim(wheel));
            if (!stepOk)
                yield break;
        }
        yield return MoveTrack(hand, start, 0.2f);
    }

    /// <summary>The hand on every slice, past the edge and in the centre; at rest on a slice; and slowly across the
    /// border between the rings.</summary>
    IEnumerator EmoteRingsPicks(bool hand, EmoteWheel wheel, EmoteRingsSeen seen, Vector3 start)
    {
        string side = Side(hand);
        var slices = RadialWheels.EmoteSlices;
        for (int i = 0; i < slices.Length; i++)
        {
            yield return EmoteRingsOnto(hand, start, i);
            yield return Wait(0.15f);
            EmoteRingsExpect(wheel, wheel.data[i], $"{side}: hand on slice {i}");
            if (!stepOk)
                yield break;
        }

        // Still on the last slice: a hover in any of these frames would write the emote's name over the marker.
        const string Marker = "PeakXR";
        wheel.selectedEmoteName.text = Marker;
        yield return Frames(5);
        if (wheel.selectedEmoteName.text != Marker)
            Fail($"{side}: the resting hand looked its emote's name up again");

        float outer = UIWheelsFeature.Size.Value * 0.5f;
        yield return MoveTrack(
            hand,
            EmoteRingsSpot(start, slices[8], (outer + WheelSegment.RingStep(outer)) * 1.2f),
            0.15f
        );
        yield return Wait(0.15f);
        EmoteRingsExpect(wheel, null, $"{side}: hand past the outer edge");
        yield return MoveTrack(hand, start, 0.2f);
        yield return Wait(0.15f);
        EmoteRingsExpect(wheel, null, $"{side}: hand back in the centre");
        if (!stepOk)
            yield break;

        // 14 to 18 cm on the default wheel: either side of the border and its hysteresis.
        float near = outer * (0.14f / 0.15f);
        float far = outer * (0.18f / 0.15f);
        yield return MoveTrack(hand, EmoteRingsSpot(start, slices[0], near), 0.2f);
        yield return Wait(0.15f);
        EmoteRingsExpect(wheel, wheel.data[0], $"{side}: hand near the inner ring's edge");
        foreach (bool going in new[] { true, false })
        {
            string way = going ? "out" : "back in";
            seen.Begin(wheel);
            float began = Now;
            while (Now - began < 2f)
            {
                float t = (Now - began) / 2f;
                float travel = Mathf.Lerp(going ? near : far, going ? far : near, t);
                float tremor = 0.002f * Mathf.Sin((Now - began) * 14f * Mathf.PI);
                SetHand(hand, EmoteRingsSpot(start, slices[0], travel + tremor));
                yield return null;
            }
            yield return Frames(3);
            EmoteRingsExpect(wheel, wheel.data[going ? 8 : 0], $"{side}: slowly {way}");
            if (seen.Changes != 1)
                Fail($"{side}: slowly {way}, the choice changed {seen.Changes} times, not once");
            if (!stepOk)
                yield break;
        }
        yield return MoveTrack(hand, start, 0.2f);
        yield return Wait(0.15f);
    }

    /// <summary>The other hand's laser on both rings, by an outer slice's sides and in the gap to the next one, then
    /// the wheel's hand onto the slice the laser rests on.</summary>
    IEnumerator EmoteRingsLaser(bool hand, EmoteWheel wheel, Vector3 start)
    {
        string side = Side(hand);
        var slices = RadialWheels.EmoteSlices;
        var rest = Script(!hand).Position;
        // From beside the eye, so the ray meets the wheel about as the eye does.
        HeadFrame(out var head, out var forward, out _);
        yield return MoveTrack(!hand, head + Vector3.down * 0.2f + forward * 0.1f, 0.3f);
        IEnumerator Aim(Vector3 world)
        {
            HoldTurn(
                !hand,
                HandLook(
                    VRRig.Instance.Origin.InverseTransformPoint(world) - Script(!hand).Position,
                    Vector3.up
                )
            );
            yield return Wait(0.3f);
        }

        yield return Aim(EmoteRingsMiddle(slices[0]));
        EmoteRingsExpect(wheel, wheel.data[0], $"{side}: laser on an inner slice");
        yield return Aim(EmoteRingsMiddle(slices[8]));
        EmoteRingsExpect(wheel, wheel.data[8], $"{side}: laser on an outer slice");
        // The parts by its sides, which only the widened wedge covers.
        foreach (
            float degrees in new[] { WheelSegment.StartDegrees + 3f, WheelSegment.EndDegrees - 3f }
        )
        {
            yield return Aim(EmoteRingsPoint(slices[8], WheelSegment.MidFraction, degrees));
            EmoteRingsExpect(
                wheel,
                wheel.data[8],
                F($"{side}: laser on an outer slice near its side at {degrees:0} deg")
            );
        }
        // Off the slices first: a hovered one is grown and reaches into the gap.
        yield return Aim(slices[0].transform.position);
        EmoteRingsExpect(wheel, null, $"{side}: laser in the centre");
        var gap = EmoteRingsBorder(
            slices[8],
            WheelSegment.MidFraction,
            (WheelSegment.EndMargin - WheelSegment.StartMargin) * 0.5f
        );
        int under = EmoteRingsUnder(slices, gap);
        if (under >= 0)
            Fail($"{side}: could not set up: slice {under} fills the gap between two outer slices");
        yield return Aim(gap);
        EmoteRingsExpect(wheel, null, $"{side}: laser in the gap between two outer slices");
        yield return Aim(EmoteRingsMiddle(slices[0]));
        EmoteRingsExpect(wheel, wheel.data[0], $"{side}: laser back on the inner slice");
        if (!stepOk)
            yield break;
        // An inner slice: on the way to an outer one the hand would pick, and hide the laser, before it got there.
        yield return EmoteRingsOnto(hand, start, 0);
        yield return Wait(0.3f);
        if (LaserPointer.ForceShow)
            Fail($"{side}: the laser stayed on with the hand on a slice");
        EmoteRingsExpect(wheel, wheel.data[0], $"{side}: hand on the slice the laser rested on");
        FreeTurn(!hand);
        yield return MoveTrack(!hand, rest, 0.3f);
        yield return MoveTrack(hand, start, 0.2f);
        yield return Wait(0.15f);
    }

    /// <summary>Each stick pushed four ways, with the hand in the centre and on an outer slice.</summary>
    IEnumerator EmoteRingsSticks(
        bool hand,
        EmoteWheel wheel,
        EmoteRingsSeen seen,
        Vector3 start,
        List<string> notes
    )
    {
        string side = Side(hand);
        var items = Character.localCharacter.refs.items;
        var slot = items.currentSelectedSlot;
        var last = items.lastSelectedSlot;
        float walked = 0f,
            turned = 0f;
        foreach (bool centre in new[] { true, false })
        {
            if (!centre)
            {
                yield return EmoteRingsOnto(hand, start, 8);
                yield return Wait(0.15f);
            }
            string when =
                $"{side}: sticks with the hand {(centre ? "in the centre" : "on an outer slice")}";
            EmoteRingsExpect(wheel, centre ? null : wheel.data[8], when);
            seen.Begin(wheel);
            foreach (bool stick in new[] { true, false })
            foreach (var push in new[] { Vector2.right, Vector2.left, Vector2.up, Vector2.down })
            {
                Script(stick).Stick = push;
                yield return Wait(0.2f);
                Script(stick).Stick = Vector2.zero;
                yield return Wait(0.1f);
            }
            EmoteRingsExpect(wheel, centre ? null : wheel.data[8], when);
            if (seen.Changes > 0 || UIWheelsFeature.WheelPage(wheel) != 0)
                Fail(
                    $"{when}: the choice changed {seen.Changes} times, page {UIWheelsFeature.WheelPage(wheel) + 1}"
                );
            if (!slot.Equals(items.currentSelectedSlot) || !last.Equals(items.lastSelectedSlot))
                Fail($"{when}: the hotbar slot switched");
            if (seen.Walked >= EmoteRingsWalk || seen.Turned >= EmoteRingsTurn || seen.Emoted)
                Fail(
                    F(
                        $"{when}: walked {seen.Walked:0.00} m, turned {seen.Turned:0.0} deg, emote played {seen.Emoted}"
                    )
                );
            walked = Mathf.Max(walked, seen.Walked);
            turned = Mathf.Max(turned, seen.Turned);
            if (!stepOk)
                yield break;
        }
        notes.Add(F($"{side}: sticks walked {walked:0.00} m, turned {turned:0.0} deg"));
    }

    /// <summary>Lets go on the outer ring's wave: the game plays it.</summary>
    IEnumerator EmoteRingsPlay(bool hand, EmoteWheel wheel, Vector3 start, List<string> notes)
    {
        var c = Character.localCharacter;
        string side = Side(hand);
        int wave = Array.FindIndex(wheel.data, 8, d => d != null && d.anim == EmoteRingsWave);
        if (wave < 0)
        {
            Fail($"could not set up: no '{EmoteRingsWave}' in the outer ring");
            yield break;
        }
        yield return EmoteRingsOnto(hand, start, wave);
        yield return Wait(0.15f);
        EmoteRingsExpect(wheel, wheel.data[wave], $"{side}: hand on the wave before letting go");
        if (!stepOk)
            yield break;
        yield return EmoteRingsClose(hand);
        if (!stepOk)
            yield break;
        yield return Until(
            () =>
                emoteRingsEmoting(c.refs.animations)
                && c.refs.animator.GetCurrentAnimatorStateInfo(0).IsName(EmoteRingsWave),
            1f,
            $"{side}: letting go on '{EmoteRingsWave}' did not play it"
        );
        if (!stepOk)
            yield break;
        notes.Add($"{side}: played '{EmoteRingsWave}' from the outer ring");
        yield return MoveTrack(hand, start, 0.2f);
        yield return EmoteRingsStand($"{side}: after the wave");
    }

    /// <summary>Lifts the body and moves the hand onto slice <paramref name="index"/> while it falls. A landing before the
    /// hand is there is a setup failure: nothing in the air was seen.</summary>
    IEnumerator EmoteRingsFall(bool hand, EmoteWheel wheel, Vector3 start, int index, string when)
    {
        var c = Character.localCharacter;
        if (!SandboxActions.Warp(c, c.Center + Vector3.up * EmoteRingsDrop))
        {
            Fail($"{when}: could not set up: the warp was refused");
            yield break;
        }
        // The warp takes a few physics steps; the fall starts once it is done.
        yield return Until(
            () => !c.warping && !c.data.isGrounded,
            2f,
            $"{when}: could not set up: the body never left the ground"
        );
        yield return Frames(2);
        if (!stepOk)
            yield break;
        bool grey = !wheel.slices[0].button.interactable;
        bool awake =
            RadialWheels.EmoteSlices is { Length: 16 } open && open[index].button.interactable;
        if (!c.data.isGrounded && (grey || awake))
            Fail(
                $"{when}: in the air the backflip can be picked {awake}, an inner emote cannot {grey}"
            );
        if (!stepOk)
            yield break;
        yield return EmoteRingsOnto(hand, start, index, 0.1f);
        yield return Frames(2);
        if (c.data.isGrounded)
            Fail($"{when}: could not set up: landed before the hand was on the backflip");
        else
            EmoteRingsExpect(wheel, null, $"{when}: hand on the grey backflip in the air");
    }

    /// <summary>The backflip (it needs the ground) under a hand that waits for the landing, then let go before it.</summary>
    IEnumerator EmoteRingsAir(
        bool hand,
        EmoteWheel wheel,
        EmoteRingsSeen seen,
        Vector3 start,
        List<string> notes
    )
    {
        var c = Character.localCharacter;
        string side = Side(hand);
        int flip = Array.FindIndex(
            wheel.data,
            8,
            d => d != null && d.requireGrounded && d.anim == EmotesFeature.PlayEmote.BackFlip
        );
        if (flip < 0)
        {
            Fail("could not set up: no backflip that needs the ground in the outer ring");
            yield break;
        }
        yield return EmoteRingsOpen(hand, wheel);
        if (!stepOk)
            yield break;
        seen.Begin(wheel);
        yield return EmoteRingsFall(hand, wheel, start, flip, $"{side}: falling");
        if (!stepOk)
            yield break;
        float end = Now + 6f;
        while (!c.data.isGrounded && Now < end)
        {
            EmoteRingsExpect(wheel, null, $"{side}: waiting on the grey backflip in the air");
            if (!stepOk)
                yield break;
            yield return null;
        }
        if (!c.data.isGrounded)
        {
            Fail($"{side}: could not set up: the body did not land in 6 s");
            yield break;
        }
        float landed = Now;
        yield return Until(
            () => UIWheelsFeature.Chosen(wheel) == wheel.data[flip],
            0.3f,
            $"{side}: the backflip did not wake under the resting hand on landing"
        );
        float woke = Now - landed;
        EmoteRingsExpect(wheel, wheel.data[flip], $"{side}: landed with the hand on the backflip");
        if (!stepOk)
            yield break;
        // A greyed slice ignores the hand leaving it (EmoteWheelSlice.cs:45), so the hand goes once the body stands.
        yield return EmoteRingsStand($"{side}: after the first fall");
        yield return MoveTrack(hand, start, 0.2f);
        yield return Wait(0.15f);
        EmoteRingsExpect(wheel, null, $"{side}: back in the centre after the fall");
        if (!stepOk)
            yield break;

        yield return EmoteRingsFall(hand, wheel, start, flip, $"{side}: falling again");
        if (!stepOk)
            yield break;
        float mark = CueMark();
        yield return EmoteRingsClose(hand);
        if (!stepOk)
            yield break;
        if (c.data.isGrounded)
        {
            Fail($"{side}: could not set up: landed before the hand let go of the backflip");
            yield break;
        }
        yield return ExpectBuzz(hand, DenyReason.NeedsGround, mark);
        string refused = cueNote;
        yield return MoveTrack(hand, start, 0.2f);
        yield return EmoteRingsStand($"{side}: after the second fall");
        if (seen.Emoted)
            Fail($"{side}: an emote played in or after the falls");
        notes.Add(
            F($"{side}: backflip woke {woke:0.00} s after landing, let go in the air: {refused}")
        );
    }

    /// <summary>VR stops with an outer slice hovered: the game's page buttons are back before the next frame, the copies go
    /// and nothing plays. Then a wheel opened flat shows its two pages as in the vanilla game.</summary>
    IEnumerator EmoteRingsFlat(bool hand, EmoteWheel wheel, List<string> notes)
    {
        var c = Character.localCharacter;
        var root = GUIManager.instance.emoteWheel;
        var start = Script(hand).Position;
        yield return EmoteRingsOpen(hand, wheel);
        if (!stepOk)
            yield break;
        yield return EmoteRingsOnto(hand, start, 8);
        yield return Wait(0.15f);
        EmoteRingsExpect(wheel, wheel.data[8], "hand on an outer slice before VR stops");
        if (!stepOk)
            yield break;
        string Shown()
        {
            int wrong = 0;
            int from = 8 * UIWheelsFeature.WheelPage(wheel);
            for (int i = 0; i < wheel.slices.Length; i++)
                if (UIWheelsFeature.SliceEmote(wheel.slices[i]) != wheel.data[from + i])
                    wrong++;
            return $"emotes from {from} ({wrong} wrong), next {wheel.nextButton.gameObject.activeSelf}, previous {wheel.prevButton.gameObject.activeSelf}";
        }
        const string First = "emotes from 0 (0 wrong), next True, previous False";
        const string Second = "emotes from 8 (0 wrong), next False, previous True";
        OnRestore(() => VRSession.SetActive(true));
        VRSession.SetActive(false);
        // Before any yield: the handlers ran inside the call, and the game shuts the wheel on its next Update.
        string stopped = Shown();
        Script(hand).Secondary = false;
        // The copies' Destroy lands at the end of the frame.
        yield return Frames(2);
        bool left = false;
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
            left |= t.name.StartsWith("PeakXR", StringComparison.Ordinal);
        bool emoted = false;
        float end = Now + 0.5f;
        while (Now < end)
        {
            emoted |= emoteRingsEmoting(c.refs.animations);
            yield return null;
        }
        UIWheelsFeature.WheelPage(wheel) = 0;
        root.SetActive(true);
        string flat = Shown();
        wheel.nextButton.onClick.Invoke();
        string next = Shown();
        UIWheelsFeature.WheelPage(wheel) = 0;
        root.SetActive(false);
        VRSession.SetActive(true);
        yield return Wait(1.5f);
        if (stopped != First)
            Fail($"VR stopped with the wheel open: {stopped}, not {First}");
        if (left)
            Fail("VR stopped with the wheel open and left a PeakXR object under it");
        if (emoted)
            Fail("VR stopped with an outer slice hovered and an emote played");
        if (flat != First)
            Fail($"the wheel opened flat: {flat}, not {First}");
        if (next != Second)
            Fail($"the wheel's next page flat: {next}, not {Second}");
        notes.Add($"VR stop: {stopped}; flat: {flat}; next page: {next}");
    }
}
