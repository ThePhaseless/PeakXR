namespace PeakXR.Core.Tests;

public class SettingTextTests
{
    [Theory]
    [InlineData("FIELD OF VIEW", "Field of view")]
    [InlineData("SFX VOLUME", "SFX volume")]
    [InlineData("MAX FPS", "Max FPS")]
    [InlineData("KBM", "KBM")]
    [InlineData("VSYNC", "VSync")]
    [InlineData("WINDOWED FULLSCREEN", "Windowed fullscreen")]
    [InlineData("ON", "On")]
    [InlineData("OFF", "Off")]
    [InlineData("AVEC", "Avec")]
    [InlineData("PLEIN ÉCRAN FENÊTRÉ", "Plein écran fenêtré")]
    [InlineData("ВКЛ.", "Вкл.")]
    [InlineData("ЗАГАЛЬНІ ПАРАМЕТРИ", "Загальні параметри")]
    [InlineData("INVERT X", "Invert X")]
    [InlineData("INVERT Y", "Invert Y")]
    [InlineData("TECLADO Y RATÓN", "Teclado y ratón")]
    [InlineData("(BETA) MODE", "(Beta) mode")]
    public void AllCapitals_BecomeSentenceCase(string text, string expected) =>
        Assert.Equal(expected, SettingText.Sentence(text, false));

    [Theory]
    [InlineData("English")]
    [InlineData("Français")]
    [InlineData("Português (BR)")]
    [InlineData("1280x720")]
    [InlineData("144")]
    [InlineData("마우스 감도")]
    [InlineData("音量")]
    [InlineData("")]
    [InlineData(null)]
    public void AnyOtherText_StaysAsItIs(string text) =>
        Assert.Equal(text, SettingText.Sentence(text, false));

    [Fact]
    public void KeepCapitals_ChangesNothing() =>
        Assert.Equal("ALLGEMEIN", SettingText.Sentence("ALLGEMEIN", true));
}
