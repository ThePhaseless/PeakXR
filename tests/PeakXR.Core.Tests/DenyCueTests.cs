namespace PeakXR.Core.Tests;

public class DenyCueTests
{
    static readonly Vector3 Eye = new(0f, 1.6f, 0f);

    [Theory]
    [InlineData(0f, 0f)]
    [InlineData(2.5f, 2.5f)]
    [InlineData(CueLayout.MaxSoundDistance, CueLayout.MaxSoundDistance)]
    // A refused ping at the sky: 30 m away, past the 25 m where the game plays nothing.
    [InlineData(30f, CueLayout.MaxSoundDistance)]
    public void SoundSpot_KeepsANearSpot_AndPullsAFarOneCloser(float away, float heard)
    {
        var ears = new Vector3(10f, 400f, -20f);
        var direction = Vector3.Normalize(new Vector3(1f, 2f, -2f));
        var at = CueLayout.SoundSpot(ears + direction * away, ears);
        Assert.Equal(heard, Vector3.Distance(at, ears), 3);
        Assert.True(Vector3.Distance(at, ears + direction * heard) < 1e-3f);
    }

    [Fact]
    public void Fade_StaysFullWhileTheAttemptIsHeld_ThenFadesFromRelease()
    {
        Assert.Equal(1f, DenyFade.Alpha(5f, 5f), 4);
        Assert.Equal(1f, DenyFade.Alpha(10f, 10f), 4);
        Assert.Equal(0.5f, DenyFade.Alpha(10f + DenyFade.Out * 0.5f, 10f), 3);
        Assert.Equal(0f, DenyFade.Alpha(10f + DenyFade.Out + 0.01f, 10f));
        // A short hold changes nothing: the normal hold already covers it.
        Assert.Equal(DenyFade.Alpha(1.3f, 0f), DenyFade.Alpha(1.3f, 0.2f), 4);
        // Still ramps in, never a flash.
        Assert.Equal(DenyFade.Alpha(0.05f, 0f), DenyFade.Alpha(0.05f, 0.05f), 4);
    }

    [Fact]
    public void Glyphs_EveryReasonHasAShape_NoticesAndCoachingAreBareRings()
    {
        for (var r = DenyReason.None + 1; r < DenyReason.Count; r++)
        {
            var g = DenyGlyph.For(r);
            Assert.True(Enum.IsDefined(g), r.ToString());
            // The pin stood above the ring for notices; no reason draws it any more.
            Assert.NotEqual(CueGlyph.Pin, g);
        }
        Assert.Equal(CueGlyph.None, DenyGlyph.For(DenyReason.Coach));
        Assert.Equal(CueGlyph.None, DenyGlyph.For(DenyReason.HappenedHere));
        Assert.Equal(CueGlyph.Slash, DenyGlyph.For(DenyReason.NoWall));
        Assert.Equal(CueGlyph.None, DenyGlyph.For(DenyReason.NeedsTwoHands));
        Assert.Equal(CueGlyph.Slash, DenyGlyph.For(DenyReason.CantUse));
    }

    [Fact]
    public void Sizes_DenialIsReadable_HoverStaysSmaller()
    {
        Assert.True(CueLayout.DenyDegrees >= CueLayout.MinDegrees);
        Assert.True(CueLayout.HoverDegrees < CueLayout.DenyDegrees);
        float d = 2.5f;
        float r = SpatialMath.SpanMeters(d, CueLayout.DenyDegrees) * 0.5f;
        Assert.Equal(CueLayout.DenyDegrees, CueLayout.AngularDegrees(r, d), 3);
        Assert.Equal(0f, CueLayout.AngularDegrees(0.1f, 0f));
    }

    [Fact]
    public void HoldCap_TriggerOrEmptyGripHolds_ACarryingGripIsCapped()
    {
        Assert.Equal(float.PositiveInfinity, DenyFade.HoldCap(byTrigger: true, carrying: true));
        Assert.Equal(float.PositiveInfinity, DenyFade.HoldCap(byTrigger: false, carrying: false));
        float cap = DenyFade.HoldCap(byTrigger: false, carrying: true);
        Assert.InRange(cap, DenyFade.In + DenyFade.Hold, 2f);
        // Capped hold: full until the cap, then the normal fade, though the grip stays down for the whole carry.
        Assert.Equal(1f, DenyFade.Alpha(cap - 0.01f, cap));
        Assert.Equal(0f, DenyFade.Alpha(cap + DenyFade.Out + 0.01f, cap));
    }

    [Theory]
    [InlineData(0.2f, 1.2f, 0.35f)]
    [InlineData(0f, 1.45f, 0.15f)] // hand right under the eye
    [InlineData(-0.3f, 0.9f, 0.1f)]
    public void HandAnchor_ClearsTheHandAndKeepsAComfortableFocus(float x, float y, float z)
    {
        var hand = new Vector3(x, y, z);
        var a = CueLayout.HandAnchor(hand, Eye);
        Assert.True(a.Y > hand.Y + 0.04f, $"anchor {a} not above hand {hand}");
        Assert.True(Vector3.Distance(a, hand) < 0.25f, $"anchor {a} strays from hand {hand}");
        Assert.True(Vector3.Distance(a, Eye) >= CueLayout.MinEyeDistance - 1e-4f);
    }

    [Fact]
    public void Readable_NeedsSizeAndToBeNearTheAction()
    {
        var action = new Vector3(0f, 1.3f, 0.4f);
        float d = Vector3.Distance(Eye, action);
        float big = SpatialMath.SpanMeters(d, CueLayout.DenyDegrees) * 0.5f;
        float tiny = SpatialMath.SpanMeters(d, 1.8f) * 0.5f;

        Assert.True(CueLayout.Readable(Eye, action, action, big, out var why), why);
        Assert.False(CueLayout.Readable(Eye, action, action, tiny, out why));
        Assert.Contains("small", why);
        // Drawn at a spot far from where the player looks for it.
        var off = Eye + new Vector3(1f, 0f, 0.1f);
        Assert.False(CueLayout.Readable(Eye, action, off, big, out why));
        Assert.Contains("off", why);
    }

    [Theory]
    [InlineData(30f, true)]
    [InlineData(1f, false)]
    public void Readable_ASmallRingPassesOnlyFarOut(float distance, bool readable)
    {
        var action = Eye + new Vector3(0f, 0f, distance);
        float r = SpatialMath.SpanMeters(distance, 2f) * 0.5f;
        Assert.Equal(readable, CueLayout.Readable(Eye, action, action, r, out _));
    }

    [Fact]
    public void IsTinted_AcceptsTheValuesReadBackInGame()
    {
        // VR run 28 [ui.affordance] tint lines: what the renderers' blocks read back right after the write.
        Assert.True(DenyTintMath.IsTinted(Vector4.One, new Vector4(1f, 0.3f, 0.26f, 1f)));
        var claw = new Vector4(0.4339623f, 0.4339623f, 0.4339623f, 1f);
        Assert.True(DenyTintMath.IsTinted(claw, new Vector4(0.434f, 0.130f, 0.113f, 1f)));
        var ghost = new Vector4(0f, 2.06029f, 10.68063f, 0f);
        Assert.True(DenyTintMath.IsPreview(ghost, new Vector4(10.769f, 1.088f, 0.870f, 0f)));
    }

    [Fact]
    public void Tint_FullStrengthIsRed_ZeroIsTheOriginal()
    {
        var white = Vector4.One;
        var full = DenyTintMath.Tint(white, 1f);
        Assert.True(full.X > 0.9f && full.Y < 0.4f && full.Z < 0.4f, full.ToString());
        Assert.Equal(white, DenyTintMath.Tint(white, 0f));
        Assert.Equal(white, DenyTintMath.Tint(white, -1f));
        Assert.Equal(full, DenyTintMath.Tint(white, 3f));
        // The base (a cooked item's darker tint) is kept, only pulled to red; alpha untouched.
        var cooked = new Vector4(0.6f, 0.5f, 0.4f, 1f);
        var t = DenyTintMath.Tint(cooked, 1f);
        Assert.Equal(cooked.X, t.X, 3);
        Assert.Equal(1f, t.W);
        var half = DenyTintMath.Tint(white, 0.5f);
        Assert.InRange(half.Y, full.Y, 1f);
    }

    [Fact]
    public void Tint_IsTinted_TellsTheRedFromTheOriginal()
    {
        var b = new Vector4(0.8f, 0.8f, 0.8f, 1f);
        Assert.True(DenyTintMath.IsTinted(b, DenyTintMath.Tint(b, 1f)));
        Assert.False(DenyTintMath.IsTinted(b, b));
        Assert.False(DenyTintMath.IsTinted(b, DenyTintMath.Tint(b, 0.2f)));
    }

    [Fact]
    public void PreviewTint_TurnsTheGamesBluePlacementGhostRed()
    {
        // Scouts/ItemPreview's _Color0 on ItemPreviewValid: an HDR blue with alpha 0.
        var blue = new Vector4(0f, 2.06f, 10.681f, 0f);
        var red = DenyTintMath.Preview(blue, 1f);
        Assert.True(red.X > 5f * red.Y && red.X > 5f * red.Z, red.ToString());
        Assert.True(red.Length() > 0.8f * blue.Length(), "keeps the HDR glow strength");
        Assert.Equal(blue.W, red.W);
        Assert.Equal(blue, DenyTintMath.Preview(blue, 0f));
        Assert.True(DenyTintMath.IsPreview(blue, red));
        Assert.False(DenyTintMath.IsPreview(blue, blue));
    }
}
