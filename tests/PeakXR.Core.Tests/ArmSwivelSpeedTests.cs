namespace PeakXR.Core.Tests;

public class ArmSwivelSpeedTests
{
    static float Bits(Random rng, float lo, float hi) => lo + (float)rng.NextDouble() * (hi - lo);

    static Vector3 In(Random rng, float size) =>
        new(Bits(rng, -size, size), Bits(rng, -size, size), Bits(rng, -size, size));

    /// <summary>Arms all round a body of up to five shapes, some degenerate: a point shape, a zero wrist line, no
    /// swivel to hold, a hand on the shoulder, bones the hand cannot span.</summary>
    [Fact]
    public void Target_ReturnsTheSameBitsAsBeforeTheRewrite()
    {
        var rng = new Random(6);
        int others = 0;
        for (int n = 0; n < 20000; n++)
        {
            var shoulder = In(rng, 0.3f) + new Vector3(0f, 1.4f, 0f);
            var hand = n % 97 == 0 ? shoulder : shoulder + In(rng, 0.8f);
            float upper = Bits(rng, 0.15f, 0.3f);
            float fore = Bits(rng, 0.15f, 0.3f);
            var shapes = new BodyShape[rng.Next(0, 6)];
            for (int i = 0; i < shapes.Length; i++)
            {
                var a = In(rng, 0.4f) + new Vector3(0f, 1.2f, 0f);
                shapes[i] = new BodyShape(
                    a,
                    i % 3 == 2 ? a : a + In(rng, 0.4f),
                    Bits(rng, 0.05f, 0.25f),
                    i == 1
                );
            }
            var wrist = n % 5 == 0 ? Vector3.Zero : Vector3.Normalize(In(rng, 1f));
            var current = n % 4 == 0 ? Vector3.Zero : Vector3.Normalize(In(rng, 1f));
            float margin = n % 2 == 0 ? ArmSwivel.ClearMargin : BodyClearance.MaxArmMargin;
            bool left = n % 3 == 0;
            // An arm neither out to its side nor folded in front keeps the bits it had before those got weights of their
            // own (#199, #424).
            float reach = Vector3.Distance(hand, shoulder);
            var toHand = (hand - shoulder) / MathF.Max(1e-5f, reach);
            bool weighed =
                (left ? -toHand.X : toHand.X) > ArmSwivel.AsideFrom
                || ArmSwivel.Folded(reach / (upper + fore), toHand.Z) > 0f;
            others += weighed ? 0 : 1;

            var want = ArmSwivelReference.Target(
                shoulder,
                hand,
                upper,
                fore,
                wrist,
                Vector3.UnitX,
                Vector3.UnitY,
                Vector3.UnitZ,
                left,
                shapes,
                shapes.Length,
                margin,
                current,
                out float wantGap,
                poseWeights: weighed
            );
            var got = ArmSwivel.Target(
                shoulder,
                hand,
                upper,
                fore,
                wrist,
                Vector3.UnitX,
                Vector3.UnitY,
                Vector3.UnitZ,
                left,
                shapes,
                shapes.Length,
                margin,
                current,
                out float gotGap
            );
            Assert.Equal(
                (
                    BitConverter.SingleToInt32Bits(want.X),
                    BitConverter.SingleToInt32Bits(want.Y),
                    BitConverter.SingleToInt32Bits(want.Z),
                    BitConverter.SingleToInt32Bits(wantGap)
                ),
                (
                    BitConverter.SingleToInt32Bits(got.X),
                    BitConverter.SingleToInt32Bits(got.Y),
                    BitConverter.SingleToInt32Bits(got.Z),
                    BitConverter.SingleToInt32Bits(gotGap)
                )
            );
        }
        Assert.InRange(others, 8000, 19000);
    }
}
