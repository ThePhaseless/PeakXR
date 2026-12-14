namespace PeakXR.Core.Tests;

public class RestOffsetTests
{
    const float Start = 0.15f;

    static readonly Vector3 Forward = Vector3.UnitZ;

    /// <summary>What the lean bends for with the head at <paramref name="debt"/>.</summary>
    static Vector3 Lean(RestOffset rest, Vector3 debt, bool standing = true)
    {
        rest.Update(debt, rested: false, 0f, Start, Vector3.Zero, standing);
        return BodyStance.LeanOffset(debt, Vector3.Zero, rest.Now, 0.35f, 1f);
    }

    static RestOffset RestedOn(Vector3 left)
    {
        var rest = new RestOffset();
        rest.Update(left, rested: true, 0f, Start, Vector3.Zero, standing: true);
        Assert.Equal(left, rest.Now);
        return rest;
    }

    static void Near(Vector3 want, Vector3 got, string why = "") =>
        Assert.True(Vector3.Distance(want, got) < 1e-4f, $"{why} want {want}, got {got}");

    /// <summary>Where the head goes before it stands straight again, over a step that left the body 0.12 m
    /// behind it.</summary>
    public static TheoryData<float, float> Ways =>
        new()
        {
            { 0.08f, 0f },
            { 0f, 0f },
            { -0.1f, 0f },
            { 0.3f, 0f },
            { 0.12f, 0.25f },
            { -0.05f, -0.2f },
        };

    [Theory]
    [MemberData(nameof(Ways))]
    public void AHeadThatLeanedAndCameBack_FindsTheBodyUpright(float along, float across)
    {
        // #384: a look down, a lean back or a side lean used the leftover up, and standing straight again bent the body
        // for it: 0.05 m, 7 degrees, in half of the two-client rounds.
        var left = Forward * 0.12f;
        var rest = RestedOn(left);
        var there = new Vector3(across, 0f, along);
        for (int i = 1; i <= 20; i++)
            Lean(rest, Vector3.Lerp(left, there, i / 20f));
        for (int i = 1; i <= 20; i++)
            Lean(rest, Vector3.Lerp(there, left, i / 20f));
        Near(Vector3.Zero, Lean(rest, left), "standing straight again");
    }

    [Fact]
    public void ALeanFromTheLeftover_StillBends()
    {
        var rest = RestedOn(Forward * 0.1f);
        Near(Forward * 0.15f, Lean(rest, Forward * 0.25f), "past it");
        // Over the body nothing bends, and past it the other way all of it does.
        Near(Vector3.Zero, Lean(rest, Forward * 0.04f), "back over the body");
        Near(Forward * -0.05f, Lean(rest, Forward * -0.05f), "past the body");
        // A level side lean keeps nearly its whole bend.
        var side = Lean(rest, new Vector3(0.25f, 0f, 0.1f));
        Assert.True(side.X > 0.2f, $"side lean {side}");
    }

    [Fact]
    public void ABodyOnItsWay_UsesTheLeftoverUp()
    {
        // The stick or a step brings the body under the head: the leftover is gone, and a lean after it bends whole.
        var rest = RestedOn(Forward * 0.12f);
        Near(Vector3.Zero, Lean(rest, Forward * 0.02f, standing: false));
        Near(Forward * 0.1f, Lean(rest, Forward * 0.12f), "a new lean");
    }

    [Fact]
    public void ARigTurnAndARefusedChord_AreKeptWithTheLeftover()
    {
        var rest = RestedOn(Forward * 0.12f);
        var turned = BodyStance.TurnRest(Forward * 0.12f, 45f, Start);
        rest.Update(turned, rested: false, 45f, Start, Vector3.Zero, standing: true);
        Near(turned, rest.Now, "turned");
        var chord = new Vector3(0.1f, 0f, 0f);
        rest.Update(turned + chord, rested: false, 0f, Start, chord, standing: true);
        Near(turned + chord, rest.Now, "refused");
        rest.Reset();
        Near(Vector3.Zero, rest.Now);
        Near(Forward * 0.1f, Lean(rest, Forward * 0.1f), "after a placement");
    }
}
