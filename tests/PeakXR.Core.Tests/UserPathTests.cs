namespace PeakXR.Core.Tests;

public class UserPathTests
{
    [Theory]
    [InlineData(
        @"Runtime files: C:\Users\Sam K\AppData\Roaming\r2modmanPlus-local\PEAK\profiles\Default\BepInEx\patchers",
        @"Runtime files: C:\Users\[user]\AppData\Roaming\r2modmanPlus-local\PEAK\profiles\Default\BepInEx\patchers"
    )]
    [InlineData(
        @"already loaded from Z:\home\sam\.local\share\Steam\x.dll",
        @"already loaded from Z:\home\[user]\.local\share\Steam\x.dll"
    )]
    [InlineData("/home/sam/a and /Users/sam/b", "/home/[user]/a and /Users/[user]/b")]
    [InlineData(
        @"Could not find file 'C:\Users\sam\x.txt'.",
        @"Could not find file 'C:\Users\[user]\x.txt'."
    )]
    public void Redact_ReplacesTheAccountInHomeFolderPaths(string text, string expected) =>
        Assert.Equal(expected, UserPath.Redact(text));

    [Theory]
    [InlineData(@"D:\SteamLibrary\steamapps\common\PEAK\PEAK_Data")]
    [InlineData("")]
    [InlineData(null)]
    public void Redact_LeavesOtherTextAlone(string text) =>
        Assert.Equal(text, UserPath.Redact(text));
}
