namespace PeakXR.Core.Tests;

public class ConfigSaveTests
{
    private static readonly byte[] Start = { 1, 2, 3 };

    [Fact]
    public void StartupSavesInVr() => Assert.True(ConfigSave.AtStartup(true, true, false));

    [Fact]
    public void StartupLeavesAnExistingFlatFile() =>
        Assert.False(ConfigSave.AtStartup(false, true, false));

    [Fact]
    public void StartupCreatesAMissingFlatFile() =>
        Assert.True(ConfigSave.AtStartup(false, false, false));

    [Fact]
    public void StartupSavesAnExistingFlatFileWhenAMigrationRan() =>
        Assert.True(ConfigSave.AtStartup(false, true, true));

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
    public void RunWithoutStartBytesSavesWhenTheFileExists()
    {
        Assert.Equal(ConfigSave.PutBack.Save, ConfigSave.AfterRun(true, 2, true, null, Start));
        // A mid-run save may have left pinned values on disk.
        Assert.Equal(ConfigSave.PutBack.Save, ConfigSave.AfterRun(true, 0, true, null, Start));
        Assert.Equal(ConfigSave.PutBack.Save, ConfigSave.AfterRun(true, 2, true, null, null));
        Assert.Equal(ConfigSave.PutBack.Leave, ConfigSave.AfterRun(true, 0, true, null, null));
    }
}
