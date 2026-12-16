namespace PeakXR.Core.Tests;

public class WitnessSightTests
{
    /// <summary>The middle of a head's ball over an upright neck's head bone.</summary>
    static Vector3 Ball(Vector3 bone) => bone + new Vector3(0f, WitnessSight.HeadOver, 0f);

    [Fact]
    public void TheFriendWhoseShouldersHidTheFace_Covers()
    {
        // b64's first round, feed-refuse from the front: the camera, A's head bone and look as the manifest and the
        // checkpoint had them; the host's head, shoulders and hip read off the picture, where the shirt hides A's cheek and
        // mouth and the head stands just beside A's.
        var eye = new Vector3(14.715f, 2.302f, -375.372f);
        var face = Ball(new Vector3(15.375f, 2.261f, -377.641f));
        var look = new Vector3(-0.87f, 0f, 0.492f);
        var head = new Vector3(14.621f, 2.868f, -376.983f);
        var left = new Vector3(14.952f, 2.365f, -376.826f);
        var right = new Vector3(14.447f, 2.365f, -376.965f);
        var hip = new Vector3(14.672f, 1.923f, -376.977f);
        Assert.False(WitnessSight.HeadCovers(eye, face, head));
        Assert.True(WitnessSight.BodyCovers(eye, face, look, head, left, right, hip));
        // The side picture of the same moment, which showed the side of the face.
        Assert.False(
            WitnessSight.BodyCovers(
                new Vector3(16.538f, 2.302f, -375.596f),
                face,
                look,
                head,
                left,
                right,
                hip
            )
        );
    }

    [Theory]
    [InlineData(1.2f, 0f, true)] // between the camera and the face, a head shorter: the crown hides the chin
    [InlineData(1.2f, 1.2f, false)] // a step aside
    [InlineData(3.2f, 0f, false)] // behind the subject
    [InlineData(-0.6f, 0f, false)] // behind the camera
    public void OnlyABodyInTheWay_Covers(float ahead, float beside, bool covers)
    {
        var face = new Vector3(0f, 0f, 2.4f);
        var at = new Vector3(beside, -0.3f, ahead);
        Assert.Equal(
            covers,
            WitnessSight.BodyCovers(
                Vector3.Zero,
                face,
                new Vector3(0f, 0f, -1f),
                at,
                at + new Vector3(-0.261f, -0.45f, 0f),
                at + new Vector3(0.261f, -0.45f, 0f),
                at + new Vector3(0f, -0.97f, 0f)
            )
        );
    }

    [Fact]
    public void AFaceTurnedAway_IsNotCovered()
    {
        // A picture of the back of the head shows no face to hide; the heads' own check still holds.
        var at = new Vector3(0f, 0f, 1.2f);
        Assert.False(
            WitnessSight.BodyCovers(
                Vector3.Zero,
                new Vector3(0f, 0f, 2.4f),
                new Vector3(0f, 0f, 1f),
                at,
                at,
                at,
                at
            )
        );
    }

    [Fact]
    public void TheFriendWhoHidHalfTheFace_Covers()
    {
        // b62's fourth round, campfire-far from the side: camera, A's head bone and the host's, as the manifest had them.
        var eye = new Vector3(24.636f, 2.832f, -373.38f);
        var face = Ball(new Vector3(23.217f, 2.797f, -372.602f));
        var host = Ball(new Vector3(24.085f, 2.752f, -372.593f));
        Assert.True(WitnessSight.HeadCovers(eye, face, host));
        // The front picture of the same moment, which showed the whole face.
        Assert.False(WitnessSight.HeadCovers(new Vector3(22.542f, 2.832f, -370.319f), face, host));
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
        // Two heads side by side at the same depth touch at twice the radius. At a tenth of overlap the check, which reads the
        // host from its own record, already flagged pictures this called clear (b66).
        var face = new Vector3(0f, 0f, 2.4f);
        float touch = 2f * WitnessSight.HeadRadius;
        Assert.False(
            WitnessSight.HeadCovers(Vector3.Zero, face, new Vector3(touch * 0.99f, 0f, 2.399f))
        );
        Assert.True(
            WitnessSight.HeadCovers(Vector3.Zero, face, new Vector3(touch * 0.9f, 0f, 2.399f))
        );
    }

    // b66's c1s round, ping-seen from the side: the camera from the manifest, A's head bone from its checkpoint and B's
    // torso from B's own record, which mp-check held 0.08 m too near the line at the point 0.45 m over the torso.
    static readonly Vector3 C1sEye = new(16.501f, 3.209f, -374.605f);
    static readonly Vector3 C1sHead = new(16.4f, 3.175f, -373.005f);
    static readonly Vector3 C1sTorso = new(15.927f, 3.016f, -373.425f);

    [Fact]
    public void TheColumn_IsMpChecksLine()
    {
        Assert.Equal(-0.082f, WitnessSight.ColumnOff(C1sEye, Ball(C1sHead), C1sTorso), 3);
        // Straight ahead, the point level with the line halfway there: 0.38 m plus 0.266 m for half the way.
        var face = new Vector3(0f, 0f, 2f);
        Assert.Equal(
            0.6f - 0.38f - 0.133f,
            WitnessSight.ColumnOff(Vector3.Zero, face, new Vector3(0.6f, -0.3f, 1f)),
            3
        );
        // Every point beyond the face, or within the tenth of the way next to the camera, is outside the check.
        Assert.Equal(
            float.PositiveInfinity,
            WitnessSight.ColumnOff(Vector3.Zero, face, new Vector3(0.6f, -0.3f, 2.1f))
        );
        Assert.Equal(
            float.PositiveInfinity,
            WitnessSight.ColumnOff(Vector3.Zero, face, new Vector3(0.6f, -0.3f, 0.1f))
        );
    }

    [Fact]
    public void ThePictureMpCheckFailed_IsNotClear() =>
        Assert.True(WitnessSight.ColumnCovers(C1sEye, C1sHead, C1sTorso));

    [Theory]
    [InlineData(0.6f, true)] // mp-check passes it by 0.09 m, less than the friend's copy often stands off
    [InlineData(1f, false)]
    public void ACopyGapFromTheLimit_IsNotClear(float beside, bool covers) =>
        Assert.Equal(
            covers,
            WitnessSight.ColumnCovers(
                Vector3.Zero,
                new Vector3(0f, -WitnessSight.HeadOver, 2f),
                new Vector3(beside, -0.3f, 1f)
            )
        );

    [Fact]
    public void BesideThatFriend_SomeHeadingIsClear()
    {
        // The camera's places about A's torso in the c1s picture, 0.25 m up: the four headings away from the friend stay free
        // at both distances, and one more from afar; from 1.6 m it stands within the copy gap of mp-check's limit.
        var torso = new Vector3(16.405f, 2.959f, -373.007f);
        int clear = 0;
        for (int h = 0; h < 8; h++)
            foreach (float d in new[] { 2.4f, 1.6f })
            {
                float a = h * MathF.PI / 4f;
                var eye = torso + new Vector3(MathF.Sin(a) * d, 0.25f, MathF.Cos(a) * d);
                if (!WitnessSight.ColumnCovers(eye, C1sHead, C1sTorso))
                    clear++;
            }
        Assert.Equal(9, clear);
    }

    [Fact]
    public void AFriendSeenPastFromBelow_IsJudgedByTheHeads_NotTheirBones()
    {
        // The camera 0.2 m under two level head bones: the nearer head stands higher in the picture, and beside the face.
        var eye = new Vector3(0f, -0.2f, 0f);
        var face = new Vector3(0f, 0f, 2.4f);
        var other = new Vector3(0.4f, 0f, 0.8f);
        Assert.False(WitnessSight.HeadCovers(eye, Ball(face), Ball(other)));
        Assert.True(WitnessSight.HeadCovers(eye, face, other));
    }
}
