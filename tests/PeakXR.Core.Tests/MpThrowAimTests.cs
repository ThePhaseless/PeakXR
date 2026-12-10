namespace PeakXR.Core.Tests;

public class MpThrowAimTests
{
    [Fact]
    public void RightHandTurnsRightFirstThenAlternatesAndWidens()
    {
        var yaws = new float[MpThrowAim.Count];
        for (int i = 0; i < yaws.Length; i++)
            yaws[i] = MpThrowAim.Heading(i, itemInLeftHand: false);

        Assert.Equal(new[] { 60f, -60f, 90f, -90f, 120f, -120f }, yaws);
    }

    [Fact]
    public void LeftHandMirrorsTheRight()
    {
        for (int i = 0; i < MpThrowAim.Count; i++)
            Assert.Equal(-MpThrowAim.Heading(i, false), MpThrowAim.Heading(i, true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NoHeadingComesNearerTheHostThanAside(bool left)
    {
        for (int i = 0; i < MpThrowAim.Count; i++)
            Assert.InRange(Math.Abs(MpThrowAim.Heading(i, left)), MpThrowAim.Aside, 180f);
    }
}
