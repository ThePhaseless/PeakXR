using System.Linq;

namespace PeakXR.Core.Tests;

public class SettingPreviewTests
{
    [Theory]
    [InlineData("Comfort", "VignetteStrength", PreviewKind.Vignette)]
    [InlineData("Comfort", "Vignette", PreviewKind.Vignette)]
    [InlineData("Comfort", "TurnMode", PreviewKind.Turn)]
    [InlineData("Comfort", "SnapTurnAngle", PreviewKind.Turn)]
    [InlineData("Comfort", "SmoothTurnSpeed", PreviewKind.Turn)]
    [InlineData("Locomotion", "MoveRelativeTo", PreviewKind.MoveDirection)]
    [InlineData("Locomotion", "PhysicalCrouch", PreviewKind.Crouch)]
    [InlineData("Locomotion", "ArmSwingSprint", PreviewKind.Info)]
    [InlineData("Interaction", "RopeHandOverHand", PreviewKind.Info)]
    [InlineData("UI", "FadeSeconds", PreviewKind.Fade)]
    [InlineData("Camera", "FadeSeconds", PreviewKind.Fade)]
    [InlineData("UI.HUD", "HudMode", PreviewKind.Hud)]
    [InlineData("UI.HUD", "HudDistance", PreviewKind.Hud)]
    [InlineData("UI.HUD", "WristHand", PreviewKind.Wrist)]
    [InlineData("UI.HUD", "WristWidth", PreviewKind.Wrist)]
    [InlineData("UI", "MenuDistance", PreviewKind.MenuPlacement)]
    [InlineData("UI", "MenuTilt", PreviewKind.MenuPlacement)]
    [InlineData("UI", "StatusOverlays", PreviewKind.StatusGlow)]
    [InlineData("UI.Status", "PeripheralIntensity", PreviewKind.StatusGlow)]
    [InlineData("UI", "NameTagScale", PreviewKind.NameTag)]
    [InlineData("UI.Pointer", "HoverHaptics", PreviewKind.Haptic)]
    [InlineData("Interaction", "HapticStrength", PreviewKind.Haptic)]
    [InlineData("Inventory", "SlotRadius", PreviewKind.BeltSlots)]
    [InlineData("Inventory", "SlotHeight", PreviewKind.BeltSlots)]
    [InlineData("Inventory", "SlotDistance", PreviewKind.BeltSlots)]
    [InlineData("Inventory", "SlotLayout", PreviewKind.BeltSlots)]
    [InlineData("Inventory", "BackpackSlot", PreviewKind.BeltSlots)]
    [InlineData("Render", "RenderScale", PreviewKind.Info)]
    [InlineData("Voice", "Anything", PreviewKind.Info)]
    [InlineData("Comfort", "NoSuchKey", PreviewKind.Info)]
    [InlineData("Inventory", "NoSuchKey", PreviewKind.Info)]
    [InlineData("UI.HUD", "NoSuchKey", PreviewKind.Info)]
    public void Kind_by_section_and_key(string section, string key, PreviewKind expected)
    {
        Assert.Equal(expected, SettingPreviewTable.KindFor(section, key));
    }

    [Theory]
    [InlineData(PreviewKind.Vignette, true)]
    [InlineData(PreviewKind.Turn, true)]
    [InlineData(PreviewKind.Info, true)]
    [InlineData(PreviewKind.Fade, false)]
    [InlineData(PreviewKind.Haptic, false)]
    [InlineData(PreviewKind.MenuPlacement, false)]
    public void Hover_shows_only_passive_visuals(PreviewKind kind, bool visual)
    {
        Assert.Equal(visual, SettingPreviewTable.VisualOnHover(kind));
    }

    [Theory]
    [InlineData("XR", "DepthSubmission", true)]
    [InlineData("XR", "FallbackToOpenVR", true)]
    [InlineData("Interaction.Binoculars", "LensResolution", false)]
    [InlineData("UI", "TitleOnBeach", true)]
    [InlineData("Render", "RenderScale", true)]
    [InlineData("XR", "PauseInputOnFocusLoss", false)]
    [InlineData("Comfort", "SnapTurnAngle", false)]
    public void Apply_note_only_for_entries_that_do_not_apply_at_once(
        string section,
        string key,
        bool hasNote
    )
    {
        Assert.Equal(hasNote, SettingPreviewTable.ApplyNote(section, key) != null);
    }

    [Fact]
    public void Render_scale_note_says_it_waits_for_a_restart()
    {
        // A smaller eye size mid-session showed in a corner of the eye on SteamVR 2.19 (#316): the scale waits, and
        // the note says so, so the description need not repeat the restart (b52: it said it twice).
        Assert.Equal(
            SettingPreviewTable.ApplyNote("XR", "DepthSubmission"),
            SettingPreviewTable.ApplyNote("Render", "RenderScale")
        );
    }

    [Theory]
    [InlineData("XR", "DepthSubmission")]
    [InlineData("UI", "TitleOnBeach")]
    [InlineData("Render", "RenderScale")]
    public void Apply_notes_stay_short(string section, string key)
    {
        // The description strip holds two lines and the note runs before the description, so it stays short.
        var note = SettingPreviewTable.ApplyNote(section, key);
        Assert.NotNull(note);
        Assert.InRange(note.Length, 1, 50);
    }

    [Fact]
    public void Read_seconds_give_a_long_card_time_to_be_read()
    {
        // 40 words at 4 a second, plus a second to find the card.
        var text = string.Join(' ', Enumerable.Repeat("word", 40));
        Assert.Equal(11f, PreviewClock.ReadSeconds(text), 3);
    }

    [Fact]
    public void Read_seconds_never_drop_below_a_change_preview()
    {
        Assert.Equal(PreviewClock.ChangeSeconds, PreviewClock.ReadSeconds("Short."));
        Assert.Equal(PreviewClock.ChangeSeconds, PreviewClock.ReadSeconds(null));
    }

    [Fact]
    public void Read_seconds_count_words_not_spaces()
    {
        Assert.Equal(
            PreviewClock.ReadSeconds("one two three four five six seven eight nine"),
            PreviewClock.ReadSeconds("  one two\nthree   four five six seven eight nine "),
            3
        );
    }

    [Fact]
    public void A_hover_never_shortens_a_card_on_show()
    {
        // b52: a card held for reading must not drop to the 1.2 s hover when the laser rests on a row meanwhile.
        var clock = new PreviewClock();
        clock.Play(10f);
        clock.HoverEnter();
        Assert.False(clock.Tick(PreviewClock.HoverDwell + 0.01f));
        Assert.False(clock.FromHover);
        clock.Tick(5f);
        Assert.True(clock.Active);
        TestUtil.Near(5f + PreviewClock.HoverDwell + 0.01f, clock.Elapsed);
    }

    [Fact]
    public void End_stops_a_card_its_row_cannot_show_and_lets_the_waiting_hover_start()
    {
        // A rail switch or a closed menu after a restart-note change: the hidden card must not hold hovers for 15 s.
        var clock = new PreviewClock();
        clock.Play(15f);
        clock.HoverEnter();
        Assert.False(clock.Tick(PreviewClock.HoverDwell));
        clock.End();
        Assert.False(clock.Active);
        Assert.True(clock.Tick(0.01f));
        Assert.True(clock.FromHover);
    }

    [Fact]
    public void A_hover_that_waited_starts_when_the_card_ends()
    {
        var clock = new PreviewClock();
        clock.Change();
        clock.HoverEnter();
        Assert.False(clock.Tick(PreviewClock.HoverDwell));
        Assert.True(clock.Tick(PreviewClock.ChangeSeconds));
        Assert.True(clock.FromHover);
        Assert.True(clock.Active);
    }

    [Fact]
    public void Change_shows_at_once_then_ends()
    {
        var clock = new PreviewClock();
        clock.Change();
        Assert.True(clock.Active);
        Assert.False(clock.FromHover);
        clock.Tick(PreviewClock.ChangeSeconds + 0.01f);
        Assert.False(clock.Active);
        Assert.Equal(0f, clock.Alpha);
    }

    [Fact]
    public void Hover_starts_after_dwell()
    {
        var clock = new PreviewClock();
        clock.HoverEnter();
        Assert.False(clock.Tick(PreviewClock.HoverDwell * 0.5f));
        Assert.False(clock.Active);
        Assert.True(clock.Tick(PreviewClock.HoverDwell));
        Assert.True(clock.Active);
        Assert.True(clock.FromHover);
        Assert.False(clock.Tick(0.01f));
    }

    [Fact]
    public void Sweeping_past_a_row_shows_nothing()
    {
        var clock = new PreviewClock();
        clock.HoverEnter();
        clock.Tick(PreviewClock.HoverDwell * 0.5f);
        clock.HoverExit();
        Assert.False(clock.Tick(PreviewClock.HoverDwell));
        Assert.False(clock.Active);
    }

    [Fact]
    public void Change_cancels_a_pending_hover()
    {
        var clock = new PreviewClock();
        clock.HoverEnter();
        clock.Change();
        Assert.False(clock.Tick(PreviewClock.HoverDwell));
        Assert.False(clock.FromHover);
    }

    [Fact]
    public void Fades_out_over_the_last_moment()
    {
        var clock = new PreviewClock();
        clock.Change();
        Assert.Equal(1f, clock.Alpha);
        clock.Tick(PreviewClock.ChangeSeconds - PreviewClock.FadeOut * 0.5f);
        Assert.InRange(clock.Alpha, 0.45f, 0.55f);
        Assert.InRange(clock.Elapsed, 1.5f, PreviewClock.ChangeSeconds);
    }

    [Fact]
    public void Ramp_in_reaches_full_after_ramp_time()
    {
        var clock = new PreviewClock();
        clock.Change();
        Assert.Equal(0f, clock.RampIn(0.15f));
        clock.Tick(0.075f);
        Assert.InRange(clock.RampIn(0.15f), 0.45f, 0.55f);
        clock.Tick(0.2f);
        Assert.Equal(1f, clock.RampIn(0.15f));
    }

    [Fact]
    public void Stop_ends_at_once()
    {
        var clock = new PreviewClock();
        clock.Change();
        clock.Stop();
        Assert.False(clock.Active);
    }

    [Fact]
    public void Play_RunsForTheGivenSeconds_ForAGuideDemo()
    {
        var clock = new PreviewClock();
        clock.Play(6f);
        Assert.True(clock.Active);
        Assert.False(clock.FromHover);
        clock.Tick(5.9f);
        Assert.True(clock.Active);
        TestUtil.Near(5.9f, clock.Elapsed);
        clock.Tick(0.2f);
        Assert.False(clock.Active);
    }
}
