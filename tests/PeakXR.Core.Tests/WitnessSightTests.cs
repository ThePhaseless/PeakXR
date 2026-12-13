namespace PeakXR.Core.Tests;

public class WitnessSightTests
{
    [Fact]
    public void TheFriendWhoHidHalfTheFace_Covers()
    {
        // b62's fourth round, campfire-far from the side: camera, A's head bone and the host's, as the manifest had them.
        var eye = new Vector3(24.636f, 2.832f, -373.38f);
        var face = new Vector3(23.217f, 2.797f, -372.602f);
        Assert.True(WitnessSight.HeadCovers(eye, face, new Vector3(24.085f, 2.752f, -372.593f)));
        // The front picture of the same moment, which showed the whole face.
        Assert.False(
            WitnessSight.HeadCovers(
                new Vector3(22.542f, 2.832f, -370.319f),
                face,
                new Vector3(24.085f, 2.752f, -372.593f)
            )
        );
    }

    [Theory]
    [InlineData(0f, 1.2f, true)] // in the line
    [InlineData(2f, 1.2f, false)] // well beside it
    [InlineData(0f, -0.5f, false)] // behind the camera
    [InlineData(0f, 3f, false)] // behind the subject
    public void OnlyAHeadInTheWay_Covers(float beside, float ahead, bool covers) =>
        Assert.Equal(
            covers,
            WitnessSight.HeadCovers(
                Vector3.Zero,
                new Vector3(0f, 0f, 2.4f),
                new Vector3(beside, 0f, ahead)
            )
        );

    [Fact]
    public void ASliver_StillCountsAsClear()
    {
        // Two heads side by side at the same depth touch at twice the radius.
        var face = new Vector3(0f, 0f, 2.4f);
        float touch = 2f * WitnessSight.HeadRadius;
        Assert.False(
            WitnessSight.HeadCovers(Vector3.Zero, face, new Vector3(touch * 0.95f, 0f, 2.399f))
        );
        Assert.True(
            WitnessSight.HeadCovers(Vector3.Zero, face, new Vector3(touch * 0.7f, 0f, 2.399f))
        );
    }

    [Fact]
    public void AFriendSeenPastFromBelow_IsJudgedByTheHeads_NotTheirBones()
    {
        // The camera 0.2 m under two level head bones: the nearer head stands higher in the picture, and beside the face.
        var eye = new Vector3(0f, -0.2f, 0f);
        Assert.False(
            WitnessSight.HeadCovers(eye, new Vector3(0f, 0f, 2.4f), new Vector3(0.4f, 0f, 0.8f))
        );
    }
}
