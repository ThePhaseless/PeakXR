namespace PeakXR.Core.Tests;

public class SlotIntentTests
{
    const float Dt = 1f / 90f;

    static readonly Vector3 Neck = new(0f, 1.3f, 0f);

    static SlotSample At(Vector3 hand, Vector3 anchor, float yaw = 0f, Vector3? neck = null) =>
        new(hand, anchor, neck ?? Neck, UnityQuat.Euler(0f, yaw, 0f));

    /// <summary>A point 0.49 m ahead of the neck and 0.3 m under it, turned with a head at <paramref name="yaw"/>.</summary>
    static Vector3 Carried(float yaw) =>
        Neck + UnityQuat.Rotate(UnityQuat.Euler(0f, yaw, 0f), new(0.25f, -0.3f, 0.49f));

    [Fact]
    public void A_hand_reaching_into_a_still_slot_reached_in()
    {
        var anchor = new Vector3(0.2f, 0.65f, -0.05f);
        // 1 m/s toward the anchor, the anchor still.
        var was = At(anchor + new Vector3(0.12f, 0f, 0f), anchor);
        var now = At(anchor + new Vector3(0.12f - 1f * Dt, 0f, 0f), anchor);
        Assert.True(SlotIntent.ReachedIn(was, now, Dt));
    }

    [Fact]
    public void A_slot_stepping_back_onto_a_still_hanging_hand_is_no_reach()
    {
        var hand = new Vector3(0.2f, 0.6f, 0.03f);
        // The body steps back for a look down: the anchor comes 0.5 m/s onto the hand, which hangs still.
        var was = At(hand, hand + new Vector3(0f, 0f, 0.11f));
        var now = At(hand, hand + new Vector3(0f, 0f, 0.11f - 0.5f * Dt));
        Assert.False(SlotIntent.ReachedIn(was, now, Dt));
    }

    [Fact]
    public void A_hand_still_against_a_tiny_anchor_drift_is_no_reach()
    {
        // Tracking noise: the hand creeps 0.1 mm toward an anchor that does not move (the radius grew under it).
        var anchor = new Vector3(0.2f, 0.65f, 0f);
        var was = At(anchor + new Vector3(0.12f, 0f, 0f), anchor);
        var now = At(anchor + new Vector3(0.1199f, 0f, 0f), anchor);
        Assert.False(SlotIntent.ReachedIn(was, now, Dt));
        Assert.False(SlotIntent.ReachedIn(was, was, Dt));
    }

    [Fact]
    public void A_hand_carried_round_by_a_head_turn_onto_a_lagging_slot_is_no_reach()
    {
        // vr.45b turn 180: the hands turn with the head at 300 deg/s while the slots' yaw lags behind; in the room the
        // hand sweeps toward the anchor, but in the head's own frame it does not move at all.
        var anchor = Carried(100f);
        var was = At(Carried(90f), anchor, yaw: 90f);
        var now = At(Carried(90f + 300f * Dt), anchor, yaw: 90f + 300f * Dt);
        Assert.False(SlotIntent.ReachedIn(was, now, Dt));
    }

    [Fact]
    public void A_hanging_hand_a_glance_turns_past_is_no_reach()
    {
        // vr.45c hands-down: the hand hangs still in the room while the head turns; in the head's frame it sweeps
        // toward a slot that turned with the head.
        var hand = new Vector3(0.28f, 0.45f, 0.03f);
        var anchor = hand + new Vector3(0f, 0f, 0.1f);
        var was = At(hand, anchor, yaw: 0f);
        var now = At(hand, anchor, yaw: 200f * Dt);
        Assert.False(SlotIntent.ReachedIn(was, now, Dt));
    }

    [Fact]
    public void A_hand_swinging_across_the_gap_while_the_slot_closes_is_no_reach()
    {
        // The hand moves 1 m/s across the line to the anchor; only the anchor closes the gap.
        var hand = new Vector3(0.2f, 0.6f, 0f);
        var was = At(hand, hand + new Vector3(0f, 0f, 0.11f));
        var now = At(
            hand + new Vector3(1f * Dt, 0f, 0f),
            hand + new Vector3(0f, 0f, 0.11f - 0.5f * Dt)
        );
        Assert.False(SlotIntent.ReachedIn(was, now, Dt));
    }

    [Fact]
    public void A_hand_moving_with_its_slot_closes_nothing()
    {
        // Both carried the same way (the gap unchanged): an entry here comes from the radius, not a reach.
        var d = new Vector3(0f, 0f, 1f * Dt);
        var hand = new Vector3(0.2f, 0.6f, 0f);
        var anchor = hand + new Vector3(0f, 0f, 0.11f);
        Assert.False(SlotIntent.ReachedIn(At(hand, anchor), At(hand + d, anchor + d), Dt));
    }

    [Fact]
    public void A_reach_holds_the_chest_until_the_hand_leaves_the_slot()
    {
        var s = new SlotIntent();
        Assert.False(s.Update(false, true, 0f));
        Assert.True(s.Update(true, true, 0f));
        // Resting in the slot, still, grip open: the reach still holds.
        Assert.True(s.Update(true, false, 0f));
        Assert.True(s.Update(true, false, 0f));
        Assert.False(s.Update(false, false, 0f));
        Assert.False(s.Holds);
    }

    [Fact]
    public void A_hand_the_slot_came_onto_holds_nothing_until_its_grip_closes()
    {
        var s = new SlotIntent();
        Assert.False(s.Update(true, false, 0f));
        // Only the entry counts: a later reach-like step inside the slot does not latch.
        Assert.False(s.Update(true, true, 0f));
        Assert.False(s.Update(true, false, SlotIntent.GripClosing - 0.01f));
        Assert.True(s.Update(true, false, SlotIntent.GripClosing));
        Assert.True(s.Update(true, false, 1f));
        Assert.False(s.Update(true, false, 0f));
    }

    [Fact]
    public void A_grip_held_outside_a_slot_holds_nothing()
    {
        var s = new SlotIntent();
        Assert.False(s.Update(false, false, 1f));
    }

    [Fact]
    public void A_hand_sliding_from_slot_to_slot_keeps_its_entry()
    {
        // nearSlot can go from one slot to the next without leaving: still the same entry.
        var reached = new SlotIntent();
        reached.Update(true, true, 0f);
        Assert.True(reached.Update(true, false, 0f));
        var hung = new SlotIntent();
        hung.Update(true, false, 0f);
        Assert.False(hung.Update(true, true, 0f));
    }

    [Fact]
    public void Leaving_the_slot_clears_the_reach_for_the_next_entry()
    {
        var s = new SlotIntent();
        s.Update(true, true, 0f);
        s.Update(false, false, 0f);
        Assert.False(s.Update(true, false, 0f));
        s.Reset();
        Assert.True(s.Update(true, true, 0f));
    }

    /// <summary>vr.45b's script as the rig runs it: the head turns on a neck 0.08 m behind the eyes and 0.15 m under
    /// them and the hands (<paramref name="hand"/> off the eyes, mirrored for the left) turn about the eyes, so in the
    /// head's frame they drift 0.08 m times the turn rate; eased over 0.6 s, then held 1.5 s. The belt's yaw is
    /// <paramref name="slotYaw"/>(the head's yaw, the belt's last yaw). Counts the entries into a slot and how many of
    /// them read as a reach.</summary>
    static (int Entries, int Reached) Turn(
        float to,
        Vector3 hand,
        Func<float, float, float> slotYaw
    )
    {
        var eyeOnNeck = new Vector3(0f, 0.15f, 0.08f);
        var home = new Vector3(0f, 1.6f, 0f);
        var pivot = home - eyeOnNeck;
        var slots = BodySlotLayout.Create(BodySlotLayout.Belt, 3, 0.12f, 0f);
        var anchors = new Vector3[slots.Length];
        var lastAnchors = new Vector3[slots.Length];
        var lastHand = new Vector3[2];
        int[] near = { -1, -1 };
        var lastNeck = Vector3.Zero;
        var lastYaw = Quaternion.Identity;
        float sy = 0f;
        int entries = 0;
        int reached = 0;
        for (int f = 0; f <= (int)(2.1f / Dt); f++)
        {
            float k = Math.Clamp(f * Dt / 0.6f, 0f, 1f);
            var r = UnityQuat.Euler(0f, to * k * k * (3f - 2f * k), 0f);
            var head = pivot + UnityQuat.Rotate(r, eyeOnNeck);
            var neck = HeadNeck.Point(head, r, BodySlotLayout.NeckFromHead, 1f);
            sy = slotYaw(to * k * k * (3f - 2f * k), sy);
            for (int i = 0; i < slots.Length; i++)
                anchors[i] = BodySlotLayout.Anchor(neck, sy, slots[i]);
            for (int h = 0; h < 2; h++)
            {
                var p =
                    home
                    + UnityQuat.Rotate(r, new Vector3(h == 0 ? -hand.X : hand.X, hand.Y, hand.Z));
                int n = BodySlotLayout.Find(p, anchors, slots, slots.Length, 1f, neck, sy);
                if (n >= 0 && near[h] < 0 && f > 0)
                {
                    entries++;
                    if (
                        SlotIntent.ReachedIn(
                            new SlotSample(lastHand[h], lastAnchors[n], lastNeck, lastYaw),
                            new SlotSample(p, anchors[n], neck, r),
                            Dt
                        )
                    )
                        reached++;
                }
                near[h] = n;
                lastHand[h] = p;
            }
            Array.Copy(anchors, lastAnchors, anchors.Length);
            lastNeck = neck;
            lastYaw = r;
        }
        return (entries, reached);
    }

    [Theory]
    [InlineData(40f)]
    [InlineData(90f)]
    [InlineData(180f)]
    [InlineData(-180f)]
    public void A_head_turn_carries_no_hand_into_a_slot_as_a_reach(float to)
    {
        // vr.45b's hands ahead (0.25 m out, 0.4 m ahead, 0.3 m under the eyes) and hands at the belt carried with the
        // head (0.2 m out, at the neck, 0.62 m under the eyes), the worst case for a belt that lags; the belt frozen,
        // following the head at 180 deg/s, and following it outright.
        int entries = 0;
        foreach (
            var hand in new[] { new Vector3(0.25f, -0.3f, 0.4f), new Vector3(0.2f, -0.62f, -0.08f) }
        )
        {
            foreach (
                var slotYaw in new Func<float, float, float>[]
                {
                    (_, last) => last,
                    (head, last) => last + Math.Clamp(head - last, -180f * Dt, 180f * Dt),
                    (head, _) => head,
                }
            )
            {
                var (e, reached) = Turn(to, hand, slotYaw);
                entries += e;
                Assert.Equal(0, reached);
            }
        }
        // The belt-height hands pass through slots: the case is no empty one.
        Assert.True(entries > 0);
    }

    [Theory]
    [InlineData(0f, false)]
    [InlineData(0f, true)]
    [InlineData(120f, false)]
    [InlineData(120f, true)]
    public void A_reach_over_the_shoulder_to_the_pack_reads_as_a_reach(float yaw, bool left)
    {
        // vr.45c-pack: head, hands and belt turned to yaw and settled; one hand goes from its rest ahead (0.25 m out,
        // 0.25 m ahead, 0.45 m under the eyes) to its back anchor over 0.5 s, eased. It must enter, through the radius
        // or across the back gate, as a reach.
        var r = UnityQuat.Euler(0f, yaw, 0f);
        var head = new Vector3(0f, 1.6f, 0f);
        var neck = HeadNeck.Point(head, r, BodySlotLayout.NeckFromHead, 1f);
        var slots = BodySlotLayout.Create(BodySlotLayout.Belt, 3, 0.12f, 0f);
        var anchors = new Vector3[slots.Length];
        for (int i = 0; i < slots.Length; i++)
            anchors[i] = BodySlotLayout.Anchor(neck, yaw, slots[i]);
        int target = Array.FindIndex(slots, s => s.Back && s.Offset.X < 0f == left);
        var from = head + UnityQuat.Rotate(r, new Vector3(left ? -0.25f : 0.25f, -0.45f, 0.25f));
        var to = anchors[target];
        var last = from;
        var intent = new SlotIntent();
        int near = -1;
        for (int f = 0; f <= (int)(0.5f / Dt); f++)
        {
            float k = Math.Clamp(f * Dt / 0.5f, 0f, 1f);
            var p = Vector3.Lerp(from, to, k * k * (3f - 2f * k));
            int n = BodySlotLayout.Find(p, anchors, slots, slots.Length, 1f, neck, yaw);
            bool reached =
                n >= 0
                && near < 0
                && SlotIntent.ReachedIn(
                    new SlotSample(last, anchors[n], neck, r),
                    new SlotSample(p, anchors[n], neck, r),
                    Dt
                );
            intent.Update(n >= 0, reached, 0f);
            near = n;
            last = p;
        }
        Assert.Equal(target, near);
        Assert.True(intent.Holds);
    }
}
