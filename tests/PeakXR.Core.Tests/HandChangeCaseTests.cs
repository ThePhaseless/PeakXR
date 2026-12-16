namespace PeakXR.Core.Tests;

public class HandChangeCaseTests
{
    [Theory]
    // No hand change: the case never came.
    [InlineData(false, false, false, false, HandChangeCase.NoPick)]
    [InlineData(false, true, true, true, HandChangeCase.NoPick)]
    // The place check refused the move onto a blocked place: the guarded case.
    [InlineData(true, true, true, true, HandChangeCase.Refused)]
    // The line check refused first, so the place check never ran.
    [InlineData(true, false, true, false, HandChangeCase.LineRefused)]
    [InlineData(true, false, true, true, HandChangeCase.LineRefused)]
    // The place was blocked and nothing refused the move: the regression.
    [InlineData(true, false, false, true, HandChangeCase.PutInWall)]
    // The place was open: a staging miss.
    [InlineData(true, false, false, false, HandChangeCase.PlaceOpen)]
    public void Read_SeparatesTheRegressionFromAStagingMiss(
        bool picked,
        bool placeRefused,
        bool mapRefused,
        bool placeBlocked,
        HandChangeCase expected
    ) =>
        Assert.Equal(
            expected,
            HandChangeCases.Read(picked, placeRefused, mapRefused, placeBlocked)
        );

    [Theory]
    [InlineData(HandChangeCase.PlaceOpen, true)]
    [InlineData(HandChangeCase.LineRefused, true)]
    [InlineData(HandChangeCase.Refused, false)]
    [InlineData(HandChangeCase.PutInWall, false)]
    [InlineData(HandChangeCase.NoPick, false)]
    public void Missed_IsOnlyAStagingMiss(HandChangeCase seen, bool missed) =>
        Assert.Equal(missed, HandChangeCases.Missed(seen));
}
