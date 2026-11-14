namespace PeakXR.Core.Tests;

public class HeadNeckTests
{
    static readonly Vector3 Offset = new(0f, -0.1f, -0.09f);
    const float EyeY = 1.6f;

    /// <summary>The eyes of a head pitched about the neck a level head at <see cref="EyeY"/> turns on.</summary>
    static Vector3 Pitched(float pitch, float scale, out Quaternion rot)
    {
        rot = UnityQuat.Euler(pitch, 30f, 0f);
        var neck = new Vector3(0.2f, EyeY, -0.4f) + Offset * scale;
        return neck - UnityQuat.Rotate(rot, Offset) * scale;
    }

    [Fact]
    public void LevelHeadRisesByItsHeight()
    {
        var head = new Vector3(0.2f, 1.7f, -0.4f);
        Assert.Equal(0.1f, HeadNeck.Rise(head, Quaternion.Identity, Offset, 1f, EyeY), 1e-5f);
    }

    [Theory]
    [InlineData(45f)]
    [InlineData(-45f)]
    [InlineData(80f)]
    [InlineData(-80f)]
    public void PitchOnTheNeckLowersNothing(float pitch)
    {
        var head = Pitched(pitch, 1f, out var rot);
        Assert.Equal(0f, HeadNeck.Rise(head, rot, Offset, 1f, EyeY), 1e-4f);
    }

    [Fact]
    public void DropWithNoPitchReadsTheDrop()
    {
        var head = new Vector3(0.2f, EyeY - 0.1f, -0.4f);
        Assert.Equal(-0.1f, HeadNeck.Rise(head, Quaternion.Identity, Offset, 1f, EyeY), 1e-5f);
    }

    [Fact]
    public void ScaleScalesTheOffset()
    {
        var head = Pitched(45f, 1.5f, out var rot);
        Assert.Equal(0f, HeadNeck.Rise(head, rot, Offset, 1.5f, EyeY), 1e-4f);
        // The unscaled neck misreads the same pose.
        Assert.NotEqual(0f, HeadNeck.Rise(head, rot, Offset, 1f, EyeY), 1e-3f);
    }
}
