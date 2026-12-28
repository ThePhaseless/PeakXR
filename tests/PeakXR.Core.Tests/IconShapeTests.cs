using System.Collections.Generic;
using System.Linq;

namespace PeakXR.Core.Tests;

public class IconShapeTests
{
    // Loaded with the title itself, so no drawing stands in for them.
    static readonly string[] AtTheTitle = ["ScoutCampfire", "ScoutHiker"];

    // The game's own tabs (SettingsSections.IconOf).
    static readonly string[] Tabs =
    [
        "ScoutCampfire",
        "Reticle_Hand",
        "Revive",
        "PeakIcon",
        "AudioIcon3",
    ];

    public static TheoryData<string> Drawn()
    {
        var names = new TheoryData<string>();
        foreach (var name in Sections().Except(AtTheTitle))
            names.Add(name);
        return names;
    }

    static IEnumerable<string> Sections() =>
        Tabs.Concat(SettingCatalog.Children(SettingCatalog.MainPage).Select(p => p.Icon));

    [Fact]
    public void EverySection_HasAPictureAtTheTitle() =>
        Assert.All(
            Sections(),
            name => Assert.True(AtTheTitle.Contains(name) || IconShape.Pieces(name) > 0, name)
        );

    [Theory]
    [MemberData(nameof(Drawn))]
    public void EveryPiece_IsAFanInsideTheField(string name)
    {
        var points = new Vector2[IconShape.MaxPoints];
        for (int piece = 0; piece < IconShape.Pieces(name); piece++)
        {
            int count = IconShape.Outline(name, piece, points, out var centre);
            Assert.InRange(count, 3, IconShape.MaxPoints);
            float turned = 0f;
            for (int i = 0; i < count; i++)
            {
                Assert.InRange(points[i].X, 0f, IconShape.Field);
                Assert.InRange(points[i].Y, 0f, IconShape.Field);
                Vector2 a = points[i] - centre,
                    b = points[(i + 1) % count] - centre;
                float turn = MathF.Atan2(a.X * b.Y - a.Y * b.X, Vector2.Dot(a, b));
                Assert.True(turn > 0f, $"piece {piece}, point {i} turns {turn}");
                turned += turn;
            }
            Assert.Equal(2f * MathF.PI, turned, 0.001f);
        }
    }

    [Fact]
    public void UnknownNames_HaveNone()
    {
        Assert.Equal(0, IconShape.Pieces("Nothing"));
        Assert.Equal(0, IconShape.Pieces(null));
    }
}
