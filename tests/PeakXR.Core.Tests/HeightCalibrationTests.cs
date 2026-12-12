namespace PeakXR.Core.Tests;

public class HeightCalibrationTests
{
    [Fact]
    public void Standing_MapsRealEyeToAvatarEye()
    {
        TestUtil.Near(-0.1f, HeightCalibration.YOffset(HeightMode.Standing, 1.7f, 1.6f), 1e-6f);
    }

    [Theory]
    [InlineData(1.15f, 1.15f)] // seated: the screen at the seated eyes, not at a standing adult's
    [InlineData(1.8f, 1.8f)]
    [InlineData(0.1f, 0.5f)]
    [InlineData(5f, 2.2f)]
    [InlineData(float.NaN, 1.6f)]
    [InlineData(float.PositiveInfinity, 1.6f)]
    public void ARoomWithNoBody_IsLaidOutForTheTrackedHead(float headY, float eye) =>
        Assert.Equal(eye, HeightCalibration.LayoutEye(headY, 1.6f));

    [Fact]
    public void Seated_MapsSeatedHeadToAvatarStandingEye()
    {
        TestUtil.Near(0.4f, HeightCalibration.YOffset(HeightMode.Seated, 1.2f, 1.6f), 1e-6f);
    }

    [Fact]
    public void ImplausibleMeasurement_UsesModeDefault()
    {
        TestUtil.Near(
            1.6f - HeightCalibration.DefaultStandingEyeHeight,
            HeightCalibration.YOffset(HeightMode.Standing, 0f, 1.6f),
            1e-6f
        );
        TestUtil.Near(
            1.6f - HeightCalibration.DefaultSeatedEyeHeight,
            HeightCalibration.YOffset(HeightMode.Seated, float.NaN, 1.6f),
            1e-6f
        );
        TestUtil.Near(
            1.6f - HeightCalibration.DefaultStandingEyeHeight,
            HeightCalibration.YOffset(HeightMode.Standing, 4f, 1.6f),
            1e-6f
        );
    }

    [Theory]
    [InlineData(1.6f, false, 0f, 1.6f)]
    [InlineData(1.15f, true, 0f, 1.15f)]
    // A headset under 0.5 m: lying on the floor (or nothing says it is worn) keeps the old layout; a worn one brings
    // the room down, so the eyes stand where the screen is laid out for.
    [InlineData(0.2f, false, 0f, 0.5f)]
    [InlineData(0.2f, true, -0.3f, 0.5f)]
    [InlineData(0f, true, 0f, 0.5f)]
    [InlineData(float.NaN, true, 0f, 1.6f)]
    public void WithAFloor_ARoomStandsOnIt(float headY, bool worn, float floor, float eye)
    {
        float y = HeightCalibration.LayoutFloor(true, headY, worn);
        TestUtil.Near(floor, y, 1e-6f);
        TestUtil.Near(eye, HeightCalibration.LayoutEye(headY - y, 1.6f), 1e-6f);
    }

    [Theory]
    [InlineData(0f)] // device-relative tracking starts at the head
    [InlineData(-0.4f)]
    [InlineData(0.3f)]
    public void WithoutAFloor_ARoomStandsAStandingEyeUnderTheHead(float headY)
    {
        float y = HeightCalibration.LayoutFloor(false, headY, worn: false);
        TestUtil.Near(headY - HeightCalibration.DefaultStandingEyeHeight, y, 1e-6f);
        TestUtil.Near(
            HeightCalibration.DefaultStandingEyeHeight,
            HeightCalibration.LayoutEye(headY - y, 1.6f),
            1e-6f
        );
        Assert.Equal(0f, HeightCalibration.LayoutFloor(false, float.NaN, worn: false));
    }

    [Fact]
    public void LowHeadset_IsMeasuredOnlyWhenWorn()
    {
        // Lying on the floor with the headset on: the eyes go to the avatar's eyes, not 1.45 m under them.
        TestUtil.Near(
            1.4f,
            HeightCalibration.YOffset(HeightMode.Standing, 0.2f, 1.6f, worn: true),
            1e-6f
        );
        TestUtil.Near(
            1.6f - HeightCalibration.DefaultStandingEyeHeight,
            HeightCalibration.YOffset(HeightMode.Standing, 0.2f, 1.6f, worn: false),
            1e-6f
        );
        // At or under the floor is no head, worn or not: an unset pose, or a floor calibrated wrong.
        TestUtil.Near(
            1.6f - HeightCalibration.DefaultStandingEyeHeight,
            HeightCalibration.YOffset(HeightMode.Standing, 0f, 1.6f, worn: true),
            1e-6f
        );
        TestUtil.Near(
            0.2f,
            RigMath.TrackedEyeHeight(
                RigMath.HeightOffset(true, HeightMode.Standing, 0.2f, worn: true)
            ),
            1e-6f
        );
    }
}
