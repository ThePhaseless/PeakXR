namespace PeakXR.Core.Tests;

public class ConfigSaveTests
{
    private static readonly byte[] Start = { 1, 2, 3 };

    [Fact]
    public void StartupSavesInVrEvenWithUnboundKeys() => Assert.True(ConfigSave.AtStartup(true, 5));

    [Fact]
    public void StartupSavesFlatWhenEveryKeyIsBound() =>
        Assert.True(ConfigSave.AtStartup(false, 0));

    [Fact]
    public void StartupLeavesFlatFileWithUnboundKeys() =>
        Assert.False(ConfigSave.AtStartup(false, 3));

    [Fact]
    public void RunLeavesTheFileWhenSavingWasOff() =>
        Assert.Equal(
            ConfigSave.PutBack.Leave,
            ConfigSave.AfterRun(false, 4, true, Start, new byte[] { 9 })
        );

    [Fact]
    public void RunLeavesAnUnchangedFile() =>
        Assert.Equal(
            ConfigSave.PutBack.Leave,
            ConfigSave.AfterRun(true, 4, true, Start, new byte[] { 1, 2, 3 })
        );

    [Fact]
    public void RunLeavesAnUnchangedFileWhenARestoreFailed() =>
        Assert.Equal(
            ConfigSave.PutBack.Leave,
            ConfigSave.AfterRun(true, 4, false, Start, new byte[] { 1, 2, 3 })
        );

    [Fact]
    public void RunWritesBackAFileChangedMidRunOnceEveryValueIsBack()
    {
        Assert.Equal(
            ConfigSave.PutBack.WriteBack,
            ConfigSave.AfterRun(true, 4, true, Start, new byte[] { 1, 2 })
        );
        Assert.Equal(ConfigSave.PutBack.WriteBack, ConfigSave.AfterRun(true, 0, true, Start, null));
    }

    [Fact]
    public void RunSavesAChangedFileWhenARestoreFailed() =>
        Assert.Equal(
            ConfigSave.PutBack.Save,
            ConfigSave.AfterRun(true, 4, false, Start, new byte[] { 9 })
        );

    [Fact]
    public void RunWithoutStartBytesSavesOnlyAfterWrites()
    {
        Assert.Equal(ConfigSave.PutBack.Save, ConfigSave.AfterRun(true, 2, true, null, Start));
        Assert.Equal(ConfigSave.PutBack.Leave, ConfigSave.AfterRun(true, 0, true, null, Start));
    }
}
