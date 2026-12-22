using System.Collections.Generic;
using System.Linq;

namespace PeakXR.Core.Tests;

public class BodySlotsTests
{
    [Fact]
    public void DeltaAngle_HalfTurnIsPositive_LikeWrapDegrees()
    {
        Assert.Equal(180f, BodySlotLayout.DeltaAngle(0f, -180f));
        Assert.Equal(180f, BodySlotLayout.DeltaAngle(0f, 180f));
    }

    static readonly Vector3 NeckPos = new(0.3f, 1.45f, -0.2f);

    static Vector3 HeadFromNeck(Quaternion headRot) =>
        NeckPos + UnityQuat.Rotate(headRot, -BodySlotLayout.NeckFromHead);

    [Theory]
    [InlineData("Belt")]
    [InlineData("Chest")]
    public void Layouts_HaveHotbarSlotsThenTwoBackAnchorsThenThePackSlot(string name)
    {
        var slots = BodySlotLayout.Create(name, 3, 0.12f, 0f);
        Assert.Equal(6, slots.Length);
        Assert.Equal(new byte[] { 0, 1, 2, 3, 3, 3 }, slots.Select(s => s.GameSlot).ToArray());
        Assert.Equal(
            new[] { false, false, false, true, true, false },
            slots.Select(s => s.Back).ToArray()
        );
        Assert.All(slots, s => Assert.Equal(s.Back, s.With(0).Back));
        Assert.All(slots.Take(3), s => Assert.Equal(0.12f, s.Radius));
        // Back anchors sit behind the neck, above the hotbar slots.
        Assert.True(slots[3].Offset.Z < 0f && slots[4].Offset.Z < 0f);
        Assert.True(slots[3].Offset.Y > slots[0].Offset.Y);
    }

    /// <summary>#444: a reordered position shows another game slot at the same place.</summary>
    [Fact]
    public void With_ChangesTheGameSlotOnly()
    {
        var slot = BodySlotLayout.Create(BodySlotLayout.Belt, 3, 0.12f, 0f)[2];
        var with = slot.With(0);
        Assert.Equal(0, with.GameSlot);
        Assert.Equal(
            (slot.Offset, slot.Radius, slot.Heading),
            (with.Offset, with.Radius, with.Heading)
        );
    }

    /// <summary>#324: a holding hand shaking 3 mm on a lit slot's edge used to leave and enter it every half wave.</summary>
    [Theory]
    [InlineData(72f)]
    [InlineData(144f)]
    public void FindHeld_AShakingHandAtTheEdgeKeepsTheSlot(float fps)
    {
        var slots = BodySlotLayout.Create(BodySlotLayout.Belt, 3, 0.12f, 0f);
        var anchors = slots.Select(s => BodySlotLayout.Anchor(NeckPos, 0f, s)).ToArray();
        const float edge = 0.12f * BodySlotLayout.ReleaseReach;
        int Held(float off, int was) =>
            BodySlotLayout.FindHeld(
                // Down, where no neighbour's reach lies.
                anchors[2] + new Vector3(0f, -off, 0f),
                anchors,
                slots,
                slots.Length,
                was,
                NeckPos,
                0f
            );

        int at = Held(edge - 0.004f, -1);
        int plain = 0;
        for (int i = 0; i < fps; i++)
        {
            float off = edge + 0.003f * MathF.Sin(2f * MathF.PI * 8f * i / fps);
            plain += Held(off, -1) < 0 ? 1 : 0;
            at = Held(off, at);
            Assert.Equal(2, at);
        }
        Assert.True(plain > 0, "the shake never crossed the edge");
        Assert.Equal(-1, Held(0.12f * BodySlotLayout.ReleaseExit + 0.001f, at));
        // The hand on the next slot is that slot's, whichever it came from.
        Assert.Equal(1, BodySlotLayout.FindHeld(anchors[1], anchors, slots, 5, 2, NeckPos, 0f));
    }

    /// <summary>A hand that was at the backpack keeps it across the gate's edge, and is out of it at the cheek or the
    /// mouth, where it eats or presses instead.</summary>
    [Fact]
    public void FindHeld_AHandBroughtForwardFromTheShoulder_LeavesTheBackpack()
    {
        var slots = BodySlotLayout.Create(BodySlotLayout.Belt, 3, 0.12f, 0f);
        var anchors = slots.Select(s => BodySlotLayout.Anchor(NeckPos, 0f, s)).ToArray();
        int Held(float forward, int was) =>
            BodySlotLayout.FindHeld(
                NeckPos + new Vector3(0.16f, -0.1f, forward),
                anchors,
                slots,
                slots.Length,
                was,
                NeckPos,
                0f
            );
        Assert.Equal(4, Held(0f, -1));
        Assert.Equal(-1, Held(0.025f, -1));
        Assert.Equal(4, Held(0.025f, 4));
        Assert.Equal(-1, Held(0.05f, 4));
    }

    /// <summary>Eyes at the origin, looking along +Z.</summary>
    static readonly Vector3 EyeNeck = HeadNeck.Point(
        Vector3.Zero,
        Quaternion.Identity,
        BodySlotLayout.NeckFromHead,
        1f
    );

    static Vector3[] AnchorsOf(BodySlot[] slots) =>
        slots.Select(s => BodySlotLayout.Anchor(EyeNeck, 0f, s)).ToArray();

    static int HotbarCount(BodySlot[] slots) =>
        slots.Count(s => s.GameSlot < BodySlotLayout.MaxHotbar);

    /// <summary>First hotbar slot, or none (-2), from which a hand at <paramref name="hand"/> answers other than
    /// <paramref name="expected"/>: also a hand that was in the slot already keeps it farther out.</summary>
    static int WrongFrom(
        BodySlot[] slots,
        Vector3[] anchors,
        Vector3 hand,
        Func<int, bool> expected
    )
    {
        for (int was = -1; was < HotbarCount(slots); was++)
        {
            if (
                !expected(
                    BodySlotLayout.FindHeld(hand, anchors, slots, slots.Length, was, EyeNeck, 0f)
                )
            )
                return was;
        }
        return -2;
    }

    /// <summary>Whole centimetres between two slider ends, so neither end is lost to rounding.</summary>
    static IEnumerable<float> Steps(float min, float max)
    {
        for (int i = (int)MathF.Round(min * 100f); i <= (int)MathF.Round(max * 100f); i++)
            yield return i / 100f;
    }

    static IEnumerable<(float Radius, float Height, float Distance)> EverySetting() =>
        from r in Steps(BodySlotLayout.MinRadius, BodySlotLayout.MaxRadius)
        from h in Steps(-BodySlotLayout.MaxHeightOffset, BodySlotLayout.MaxHeightOffset)
        from d in Steps(BodySlotLayout.MinDistanceOffset, BodySlotLayout.MaxDistanceOffset)
        select (r, h, d);

    /// <summary>Degrees between the view and a slot, looking 60 degrees down with the head turned by
    /// <paramref name="turn"/>, the eyes swinging on the neck.</summary>
    static float OffView(Vector3 slot, float turn)
    {
        var look = UnityQuat.Euler(60f, turn, 0f);
        var eye = EyeNeck - UnityQuat.Rotate(look, BodySlotLayout.NeckFromHead);
        float cos = Vector3.Dot(
            Vector3.Normalize(slot - eye),
            UnityQuat.Rotate(look, Vector3.UnitZ)
        );
        return MathF.Acos(Math.Clamp(cos, -1f, 1f)) * UnityQuat.Rad2Deg;
    }

    /// <summary>A bandage carried from the front hold to a slot, then held there: true if its use ever started
    /// (as <see cref="SelfUseDwellTests"/> plays the belt).</summary>
    static bool CarryStartsAUse(BodySlot[] slots, Vector3[] anchors, int slot, float speed)
    {
        const float dt = 1f / 90f;
        const float torso = 0.22f;
        var to = anchors[slot];
        var from = new Vector3(to.X < 0f ? -0.1f : 0.1f, -0.45f, 0.35f);
        float length = Vector3.Distance(from, to);
        var use = new SelfUseDwell();
        int was = -1;
        for (float t = 0f; t < length / speed + 1f; t += dt)
        {
            var hand = Vector3.Lerp(from, to, MathF.Min(1f, t * speed / length));
            was = BodySlotLayout.FindHeld(hand, anchors, slots, slots.Length, was, EyeNeck, 0f);
            bool contact =
                BodyZones.TorsoDistance(hand, Vector3.Zero, Vector3.UnitZ, torso) - 0.06f <= 0.05f
                && BodyZones.HandAtTorso(hand, Vector3.Zero, Vector3.UnitZ, torso);
            if (use.Update(hand, contact, was >= 0, dt))
                return true;
        }
        return false;
    }

    /// <summary>#462: wherever the sliders put the slots, they work: apart, in reach, seen by looking down, clear of the
    /// mouth and of the pack over the shoulders, and a carry to one uses nothing up. Every centimetre, since a slot can
    /// pass a place in the middle of a range.</summary>
    [Theory]
    [InlineData("Belt")]
    [InlineData("Chest")]
    public void EverySlider_AtEveryStep_KeepsTheSlotsUsable(string layout)
    {
        var bad = new List<string>();
        var mouths = new[]
        {
            MouthGesture.DefaultOffset,
            EyeNeck + new Vector3(0.05f, 0f, 0.12f),
            EyeNeck + new Vector3(-0.05f, 0f, 0.12f),
        };
        foreach (var (radius, height, distance) in EverySetting())
        {
            var slots = BodySlotLayout.Create(layout, 3, radius, height, distance);
            var anchors = AnchorsOf(slots);
            int hotbar = HotbarCount(slots);
            void Check(bool ok, string what)
            {
                if (!ok)
                    bad.Add(
                        $"{what} at size {radius:0.00} height {height:0.00} distance {distance:0.00}"
                    );
            }

            for (int i = 0; i < hotbar; i++)
            {
                var a = anchors[i];
                Check(slots[i].Radius == radius, $"slot {i} is {slots[i].Radius:0.000} m");
                if (i > 0)
                    Check(
                        Vector3.Distance(a, anchors[i - 1])
                            >= slots[i].Radius + slots[i - 1].Radius - 1e-4f,
                        $"slots {i - 1} and {i} overlap"
                    );
                float reach = MathF.Min(
                    Vector3.Distance(a, ReachOut.Shoulder(EyeNeck, 0f, true)),
                    Vector3.Distance(a, ReachOut.Shoulder(EyeNeck, 0f, false))
                );
                Check(reach <= 0.72f, $"slot {i} is {reach:0.000} m from the shoulder");
                // A side slot may take a glance of up to 40 degrees: BodyYaw holds the slots under a look down.
                float off = MathF.Min(
                    OffView(a, 0f),
                    OffView(a, 40f * MathF.Sign(slots[i].Heading))
                );
                Check(off <= 45f, $"slot {i} is {off:0.0} degrees off the view");
                foreach (float speed in new[] { 0.2f, 0.8f })
                    Check(
                        !CarryStartsAUse(slots, anchors, i, speed),
                        $"a carry to slot {i} at {speed} m/s starts a use"
                    );
            }
            foreach (var mouth in mouths)
                Check(
                    WrongFrom(slots, anchors, mouth, at => at < 0) == -2,
                    $"a slot answers at the mouth {mouth}"
                );
            for (int i = hotbar; i < slots.Length; i++)
                Check(
                    WrongFrom(slots, anchors, anchors[i], at => at == i) == -2,
                    $"a slot takes the shoulder's place {i}"
                );
        }
        Assert.True(bad.Count == 0, $"{bad.Count} bad:\n" + string.Join("\n", bad));
    }

    /// <summary>#464: wherever the sliders put the item slots, the pack's slot is the size of theirs, clear of them and
    /// within an arm's reach, on the side it was asked for.</summary>
    [Theory]
    [InlineData("Belt", false)]
    [InlineData("Belt", true)]
    [InlineData("Chest", false)]
    [InlineData("Chest", true)]
    public void PackSlot_AtEverySlider_IsInReachAndClearOfTheItemSlots(string layout, bool left)
    {
        var bad = new List<string>();
        foreach (var (radius, height, distance) in EverySetting())
        {
            var slots = BodySlotLayout.Create(layout, 3, radius, height, distance, left);
            var anchors = AnchorsOf(slots);
            int pack = slots.Length - 1;
            string at = $"at size {radius:0.00} height {height:0.00} distance {distance:0.00}";
            float reach = Vector3.Distance(anchors[pack], ReachOut.Shoulder(EyeNeck, 0f, left));
            if (reach > 0.72f + 1e-4f)
                bad.Add($"{reach:0.000} m from the shoulder {at}");
            for (int i = 0; i < HotbarCount(slots); i++)
                if (Vector3.Distance(anchors[pack], anchors[i]) < 2f * radius - 1e-4f)
                    bad.Add($"overlaps slot {i} {at}");
            if (slots[pack].Radius != radius || slots[pack].Offset.X < 0f != left)
                bad.Add($"radius {slots[pack].Radius}, x {slots[pack].Offset.X} {at}");
        }
        Assert.True(bad.Count == 0, $"{bad.Count} bad:\n" + string.Join("\n", bad));
    }

    [Theory]
    [InlineData("Belt")]
    [InlineData("Chest")]
    public void PackSlot_MirrorsWithTheMainHand_AndMovesNoOtherSlot(string layout)
    {
        var right = BodySlotLayout.Create(layout, 3, 0.12f, 0f);
        var left = BodySlotLayout.Create(layout, 3, 0.12f, 0f, packLeft: true);
        Assert.Equal(right.Take(5).Select(s => s.Offset), left.Take(5).Select(s => s.Offset));
        TestUtil.Near(right[5].Offset * new Vector3(-1f, 1f, 1f), left[5].Offset);
        TestUtil.Near(-right[5].Heading, left[5].Heading);
        // Straight out to the side from the last item slot, a little farther than its neighbour.
        TestUtil.Near(right[2].Offset + new Vector3(0.29f, 0f, 0f), right[5].Offset);
    }

    /// <summary>The pack's belt slot is in front of the neck, where the shoulder anchors take no hand.</summary>
    [Fact]
    public void PackSlot_AnswersInFrontOfTheNeck()
    {
        var slots = BodySlotLayout.Create(BodySlotLayout.Belt, 3, 0.12f, 0f);
        var anchors = AnchorsOf(slots);
        int n = slots.Length;
        Assert.Equal(5, BodySlotLayout.Find(anchors[5], anchors, slots, n, 1f, EyeNeck, 0f));
        for (int was = -1; was < n; was++)
            Assert.Equal(
                5,
                BodySlotLayout.FindHeld(anchors[5], anchors, slots, n, was, EyeNeck, 0f)
            );
        // Left out of the count, as when it is hidden, it answers no hand.
        Assert.Equal(-1, BodySlotLayout.FindHeld(anchors[5], anchors, slots, 5, 5, EyeNeck, 0f));
    }

    /// <summary>An item in a resting or hanging hand is in no slot at the default settings. A player who moves the belt
    /// onto such a place has chosen that (#462).</summary>
    [Theory]
    [InlineData("Belt")]
    [InlineData("Chest")]
    public void Defaults_KeepARestingHandOutOfTheSlots(string layout)
    {
        var poses = new List<(string Name, Vector3 Hand)>
        {
            ("front hold", new(0.1f, -0.45f, 0.35f)),
            ("front rest", new(0.25f, -0.35f, 0.4f)),
            ("idle", new(0.18f, -0.25f, 0.35f)),
            ("rest ahead", new(0.25f, -0.45f, 0.25f)),
            ("arm hanging", new(0.25f, -0.8f, 0f)),
            ("arm hanging on a walk", new(0.28f, -0.85f, 0.03f)),
            ("book held by its edge", new(0.15f, -0.08f, 0.29f)),
            // Set from the neck: beside the hips, a step behind them, and where the self-tests hang the hands.
            ("hanging beside the hip", EyeNeck + new Vector3(0.28f, -0.75f, 0.03f)),
            ("hanging wide", EyeNeck + new Vector3(0.35f, -0.75f, -0.09f)),
            ("hands aside", EyeNeck + new Vector3(0.3f, -0.7f, -0.34f)),
        };
        // The front chest slot lies where an item is pressed to the chest: that comes with slots on the chest.
        if (layout == BodySlotLayout.Belt)
            poses.Add(("body press", new(0.05f, -0.45f, 0.08f)));
        foreach (bool packLeft in new[] { false, true })
        foreach (var (name, hand) in poses)
        foreach (float side in new[] { 1f, -1f })
        {
            var slots = BodySlotLayout.Create(layout, 3, 0.12f, 0f, packLeft: packLeft);
            var anchors = AnchorsOf(slots);
            int from = WrongFrom(slots, anchors, hand * new Vector3(side, 1f, 1f), at => at < 0);
            Assert.True(from == -2, $"{name}, side {side}: in a slot, coming from {from}");
        }
    }

    /// <summary>A slider that moves nothing over part of its range would look broken.</summary>
    [Theory]
    [InlineData("Belt")]
    [InlineData("Chest")]
    public void EverySlider_MovesEverySlot(string layout)
    {
        BodySlot[] At(float radius, float height, float distance) =>
            BodySlotLayout.Create(layout, 3, radius, height, distance);
        static void Moves(BodySlot[] a, BodySlot[] b, string what)
        {
            for (int i = 0; i < HotbarCount(a); i++)
                Assert.True(
                    MathF.Abs(a[i].Radius - b[i].Radius) > 0.009f
                        || Vector3.Distance(a[i].Offset, b[i].Offset) > 0.009f,
                    $"{what} leaves slot {i} where it was"
                );
        }
        foreach (var (r, h, d) in EverySetting())
        {
            var from = At(r, h, d);
            if (r + 0.005f < BodySlotLayout.MaxRadius)
                Moves(from, At(r + 0.01f, h, d), $"size from {r}, {h}, {d}");
            if (h + 0.005f < BodySlotLayout.MaxHeightOffset)
                Moves(from, At(r, h + 0.01f, d), $"height from {r}, {h}, {d}");
            if (d + 0.005f < BodySlotLayout.MaxDistanceOffset)
                Moves(from, At(r, h, d + 0.01f), $"distance from {r}, {h}, {d}");
        }
    }

    /// <summary>#442: hung from the drawn body, 0.25 m ahead of the view, the shoulder anchors reached the eye plane,
    /// and a release at the throat went into the pack. From the tracked neck they stay behind the eyes.</summary>
    [Fact]
    public void ShoulderAnchors_StayBehindTheEyes()
    {
        var slots = BodySlotLayout.Create(BodySlotLayout.Belt, 3, 0.12f, 0f);
        var tracked = HeadNeck.Point(
            Vector3.Zero,
            Quaternion.Identity,
            BodySlotLayout.NeckFromHead,
            1f
        );
        var anchors = slots.Select(s => BodySlotLayout.Anchor(tracked, 0f, s)).ToArray();
        int n = slots.Length;
        Assert.All(
            anchors.Skip(3).Take(2),
            a => Assert.True(a.Z <= -0.15f, $"shoulder anchor at z={a.Z}")
        );
        Assert.Equal(
            -1,
            BodySlotLayout.FindHeld(
                new Vector3(0f, -0.18f, 0.02f),
                anchors,
                slots,
                n,
                -1,
                tracked,
                0f
            )
        );
        Assert.Equal(3, BodySlotLayout.FindHeld(anchors[3], anchors, slots, n, -1, tracked, 0f));
    }

    [Theory]
    [InlineData(1, new byte[] { 0, 3, 3, 3 })]
    [InlineData(2, new byte[] { 0, 1, 3, 3, 3 })]
    [InlineData(5, new byte[] { 0, 1, 2, 3, 3, 3 })]
    public void HotbarCount_FollowsTheGameUpToThreeKeys(int count, byte[] expected)
    {
        var slots = BodySlotLayout.Create(BodySlotLayout.Belt, count, 0.12f, 0f);
        Assert.Equal(expected, slots.Select(s => s.GameSlot).ToArray());
    }

    [Theory]
    [InlineData("nope")]
    [InlineData("Mixed")]
    [InlineData("Hips")]
    public void UnknownOrOldLayout_FallsBackToBelt(string name)
    {
        var a = BodySlotLayout.Create(name, 3, 0.1f, 0f);
        var b = BodySlotLayout.Create(BodySlotLayout.Belt, 3, 0.1f, 0f);
        Assert.Equal(a.Select(s => s.Offset), b.Select(s => s.Offset));
        Assert.Equal(BodySlotLayout.Belt, BodySlotLayout.Names[0]);
    }

    [Fact]
    public void Belt_IsAnArcInFrontOfTheHips()
    {
        var slots = BodySlotLayout.Create(BodySlotLayout.Belt, 3, 0.12f, 0f);
        var center = BodySlotLayout.BeltCenter;
        for (int i = 0; i < 3; i++)
        {
            var o = slots[i].Offset;
            var flat = new Vector2(o.X - center.X, o.Z - center.Z);
            TestUtil.Near(BodySlotLayout.BeltRadius, flat.Length());
            TestUtil.Near(center.Y, o.Y);
            // In front of the neck pivot, so they are seen when looking down and reached without twisting.
            Assert.True(o.Z > 0.1f, $"slot {i} at z {o.Z}");
            // Each slot faces straight out from the arc centre.
            TestUtil.Near(MathF.Atan2(flat.X, flat.Y) * UnityQuat.Rad2Deg, slots[i].Heading, 0.01f);
        }
        // Left to right, the middle one straight ahead, mirrored sides.
        Assert.True(slots[0].Offset.X < 0f && slots[2].Offset.X > 0f);
        TestUtil.Near(0f, slots[1].Offset.X);
        TestUtil.Near(-slots[0].Offset.X, slots[2].Offset.X);
        TestUtil.Near(slots[0].Offset.Z, slots[2].Offset.Z);
    }

    [Theory]
    [InlineData(0.06f)]
    [InlineData(0.12f)]
    [InlineData(0.25f)]
    public void Neighbours_NeverOverlap(float radius)
    {
        foreach (var name in BodySlotLayout.Names)
        {
            var slots = BodySlotLayout.Create(name, 3, radius, 0f);
            for (int i = 0; i < 2; i++)
            {
                float gap = Vector3.Distance(slots[i].Offset, slots[i + 1].Offset);
                Assert.True(gap >= BodySlotLayout.MinSpacing - 1e-4f, $"{name} gap {gap}");
                Assert.True(
                    gap >= slots[i].Radius + slots[i + 1].Radius - 1e-4f,
                    $"{name} gap {gap} radius {slots[i].Radius}"
                );
            }
        }
    }

    [Fact]
    public void Chest_SitsAboveBelt()
    {
        var belt = BodySlotLayout.Create(BodySlotLayout.Belt, 3, 0.12f, 0f);
        var chest = BodySlotLayout.Create(BodySlotLayout.Chest, 3, 0.12f, 0f);
        Assert.True(chest[0].Offset.Y > belt[0].Offset.Y + 0.15f);
    }

    [Fact]
    public void HeightOffset_MovesHotbarSlotsOnly()
    {
        var a = BodySlotLayout.Create(BodySlotLayout.Belt, 3, 0.1f, 0f);
        var b = BodySlotLayout.Create(BodySlotLayout.Belt, 3, 0.1f, 0.1f);
        TestUtil.Near(a[0].Offset + new Vector3(0, 0.1f, 0), b[0].Offset);
        TestUtil.Near(a[3].Offset, b[3].Offset);
    }

    [Fact]
    public void DistanceOffset_MovesHotbarSlotsOnly()
    {
        var a = BodySlotLayout.Create(BodySlotLayout.Belt, 3, 0.1f, 0f);
        var b = BodySlotLayout.Create(BodySlotLayout.Belt, 3, 0.1f, 0f, 0.05f);
        TestUtil.Near(a[1].Offset + new Vector3(0, 0, 0.05f), b[1].Offset);
        for (int i = 0; i < 3; i++)
            Assert.True(b[i].Offset.Z > a[i].Offset.Z, $"slot {i} did not move away");
        TestUtil.Near(a[3].Offset, b[3].Offset);
        TestUtil.Near(a[4].Offset, b[4].Offset);
    }

    [Theory]
    [InlineData(-60f)]
    [InlineData(0f)]
    [InlineData(45f)]
    [InlineData(80f)]
    public void Neck_IgnoresHeadPitch(float pitch)
    {
        var rot = UnityQuat.Euler(pitch, 30f, 0f);
        TestUtil.Near(
            NeckPos,
            HeadNeck.Point(HeadFromNeck(rot), rot, BodySlotLayout.NeckFromHead, 1f),
            1e-4f
        );
    }

    [Fact]
    public void Anchor_RotatesWithBodyYawOnly()
    {
        var slot = new BodySlot(0, new Vector3(0.2f, -0.6f, 0f), 0.1f);
        TestUtil.Near(new Vector3(0.5f, 0.85f, -0.2f), BodySlotLayout.Anchor(NeckPos, 0f, slot));
        // Facing +X (yaw 90): body right is -Z.
        TestUtil.Near(new Vector3(0.3f, 0.85f, -0.4f), BodySlotLayout.Anchor(NeckPos, 90f, slot));
    }

    [Fact]
    public void Find_ReturnsNearestSlotInsideItsRadius()
    {
        var slots = BodySlotLayout.Create(BodySlotLayout.Belt, 3, 0.1f, 0f);
        var anchors = new Vector3[slots.Length];
        for (int i = 0; i < slots.Length; i++)
            anchors[i] = BodySlotLayout.Anchor(NeckPos, 0f, slots[i]);

        Assert.Equal(
            1,
            BodySlotLayout.Find(
                anchors[1] + new Vector3(0, 0.05f, 0),
                anchors,
                slots,
                slots.Length,
                1f
            )
        );
        Assert.Equal(
            -1,
            BodySlotLayout.Find(
                anchors[1] + new Vector3(0, 0.2f, 0),
                anchors,
                slots,
                slots.Length,
                1f
            )
        );
        // A larger scale (e.g. release) widens the catch radius.
        Assert.Equal(
            1,
            BodySlotLayout.Find(
                anchors[1] + new Vector3(0, 0.15f, 0),
                anchors,
                slots,
                slots.Length,
                2f
            )
        );
    }

    [Fact]
    public void GhostAlpha_FullInsideFadesToZero()
    {
        Assert.Equal(1f, BodySlotLayout.GhostAlpha(0.05f, 0.1f, 0.3f));
        TestUtil.Near(0.5f, BodySlotLayout.GhostAlpha(0.2f, 0.1f, 0.3f));
        Assert.Equal(0f, BodySlotLayout.GhostAlpha(0.4f, 0.1f, 0.3f));
    }

    [Theory]
    [InlineData(0f, 0f)]
    [InlineData(30f, 90f)]
    [InlineData(-45f, -120f)]
    [InlineData(89f, 60f)]
    public void HeadYawAndPitch(float pitch, float yaw)
    {
        var rot = UnityQuat.Euler(pitch, yaw, 0f);
        TestUtil.Near(0f, BodySlotLayout.DeltaAngle(yaw, BodySlotLayout.HeadYawDeg(rot)), 0.5f);
        TestUtil.Near(pitch, BodySlotLayout.HeadPitchDeg(rot), 0.5f);
    }

    [Fact]
    public void DeltaAngle_Wraps()
    {
        TestUtil.Near(20f, BodySlotLayout.DeltaAngle(350f, 10f));
        TestUtil.Near(-20f, BodySlotLayout.DeltaAngle(10f, -10f));
        TestUtil.Near(180f, MathF.Abs(BodySlotLayout.DeltaAngle(0f, 180f)));
    }
}

public class BodyYawTests
{
    [Fact]
    public void StartsAtHeadYaw()
    {
        var b = new BodyYaw();
        Assert.Equal(40f, b.Update(40f, 0f, 0.01f));
    }

    [Fact]
    public void LookingDown_HoldsYawInsideDeadzone()
    {
        var b = new BodyYaw();
        b.Update(0f, 0f, 0.01f);
        for (int i = 0; i < 100; i++)
            b.Update(40f, 50f, 0.02f);
        Assert.Equal(0f, b.Yaw);
    }

    [Fact]
    public void LookingDown_ClampsToDeadzone()
    {
        var b = new BodyYaw { Deadzone = 60f };
        b.Update(0f, 0f, 0.01f);
        b.Update(100f, 50f, 0.02f);
        TestUtil.Near(40f, b.Yaw);
    }

    [Fact]
    public void LookingLevel_FollowsAtLimitedSpeed()
    {
        var b = new BodyYaw { FollowSpeed = 90f };
        b.Update(0f, 0f, 0.01f);
        b.Update(30f, 0f, 0.1f);
        TestUtil.Near(9f, b.Yaw);
        for (int i = 0; i < 20; i++)
            b.Update(30f, 0f, 0.1f);
        TestUtil.Near(30f, b.Yaw);
    }

    [Fact]
    public void FollowsAcrossWrap()
    {
        var b = new BodyYaw { FollowSpeed = 1000f };
        b.Update(170f, 0f, 0.01f);
        b.Update(-170f, 0f, 0.1f);
        TestUtil.Near(0f, BodySlotLayout.DeltaAngle(190f, b.Yaw), 0.01f);
    }
}

public class BackReachTests
{
    static readonly Vector3 NeckPos = new(0.3f, 1.45f, -0.2f);

    static int FindAt(Vector3 point, float yaw = 0f)
    {
        var slots = BodySlotLayout.Create(BodySlotLayout.Belt, 3, 0.12f, 0f);
        var anchors = new Vector3[slots.Length];
        for (int i = 0; i < slots.Length; i++)
            anchors[i] = BodySlotLayout.Anchor(NeckPos, yaw, slots[i]);
        return BodySlotLayout.Find(point, anchors, slots, slots.Length, 1f, NeckPos, yaw);
    }

    [Theory]
    // Palm on top of the right shoulder, just behind it.
    [InlineData(0.17f, -0.15f, -0.05f)]
    // Reaching further down the back.
    [InlineData(0.12f, -0.25f, -0.2f)]
    // Over the left shoulder.
    [InlineData(-0.2f, -0.1f, -0.1f)]
    public void ReachOverTheShoulder_FindsTheBackpack(float x, float y, float z)
    {
        int i = FindAt(NeckPos + new Vector3(x, y, z));
        Assert.True(i >= 3, $"found {i}");
    }

    [Theory]
    // Hand at the mouth, in front of the neck.
    [InlineData(0.05f, 0f, 0.12f)]
    // Beside the ear and in front of the neck pivot.
    [InlineData(0.15f, 0.1f, 0.06f)]
    // Raised above the head.
    [InlineData(0.15f, 0.3f, -0.1f)]
    // On the collarbone, in front of the shoulder: inside the zone's sphere, but not reaching back.
    [InlineData(0.16f, -0.1f, 0.05f)]
    public void HandsNearTheHeadButNotBehindIt_DoNotFindTheBackpack(float x, float y, float z) =>
        Assert.Equal(-1, FindAt(NeckPos + new Vector3(x, y, z)));

    [Fact]
    public void BackGate_TurnsWithTheBody()
    {
        // Facing +X: behind is -X. The same over-the-shoulder reach, turned.
        Assert.True(FindAt(NeckPos + new Vector3(-0.05f, -0.15f, -0.17f), 90f) >= 3);
        Assert.Equal(-1, FindAt(NeckPos + new Vector3(0.12f, 0f, -0.05f), 90f));
    }
}
