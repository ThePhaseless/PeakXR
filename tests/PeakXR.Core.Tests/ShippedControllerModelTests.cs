using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PeakXR.Core.Tests;

/// <summary>
/// Every controller model the package ships (assets/controllers) loads, splits into the parts the hints light and
/// sits the way <see cref="GripFrame"/> says a controller does: trigger under the fingers at the thumb end, the grip
/// down the handle, face buttons on top. Pins the axis signs of the glTF-to-grip conversion, not millimetres.
/// </summary>
public class ShippedControllerModelTests
{
    static readonly VRControl[] Index =
    {
        VRControl.Trigger,
        VRControl.Primary,
        VRControl.Secondary,
        VRControl.StickClick,
        VRControl.Menu,
    };
    static readonly VRControl[] Touch =
    {
        VRControl.Trigger,
        VRControl.Grip,
        VRControl.Primary,
        VRControl.Secondary,
        VRControl.StickClick,
    };
    static readonly VRControl[] Vive =
    {
        VRControl.Trigger,
        VRControl.Grip,
        VRControl.Menu,
        VRControl.StickClick,
        VRControl.Primary,
        VRControl.Secondary,
    };
    static readonly VRControl[] Generic =
    {
        VRControl.Trigger,
        VRControl.Grip,
        VRControl.StickClick,
    };

    static string Root()
    {
        var dir = new DirectoryInfo(System.AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "PeakXR.sln")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return Path.Combine(dir.FullName, "assets", "controllers");
    }

    public static IEnumerable<object[]> Files() =>
        ControllerProfiles
            .Shipped.SelectMany(p => new[] { (p, true), (p, false) })
            .Select(x => new object[] { x.p.Id, x.Item2 });

    static ControllerProfile Profile(string id) =>
        ControllerProfiles.Shipped.Single(p => p.Id == id);

    static ControllerGhostModel Load(string id, bool left)
    {
        var path = Path.Combine(Root(), id, Profile(id).File(left));
        Assert.True(File.Exists(path), path);
        return ControllerGhostModel.Build(Glb.Read(File.ReadAllBytes(path)));
    }

    /// <summary>Controls that have a mesh part on <paramref name="id"/>; the rest of the eight are listed per case.</summary>
    static VRControl[] WithParts(string id) =>
        id switch
        {
            "valve-index" => Index,
            "htc-vive" => Vive,
            "generic-trigger-squeeze-thumbstick" => Generic,
            _ => Touch,
        };

    [Theory]
    [MemberData(nameof(Files))]
    public void Loads_WithItsGeometryNearTheGrip(string id, bool left)
    {
        var m = Load(id, left);
        Assert.True(m.Parts.Sum(p => p.Triangles.Length / 3) > 100);
        foreach (var part in m.Parts)
        {
            Assert.Equal(part.Positions.Length, part.Shade.Length);
            Assert.All(part.Positions, v => Assert.True(v.Length() < 0.2f, $"{part.Node} {v}"));
            Assert.All(part.Triangles, t => Assert.InRange(t, 0, part.Positions.Length - 1));
        }
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void HasThePartsItsProfileNames(string id, bool left)
    {
        var m = Load(id, left);
        var withParts = WithParts(id);
        foreach (var c in withParts)
        {
            Assert.True(m.PartFor(c) >= 0, $"{c} has no part");
            Assert.True(m.TrySpot(c, out _), $"{c} has no spot");
        }
        // The stick's flicks share its part.
        Assert.Equal(m.PartFor(VRControl.StickClick), m.PartFor(VRControl.StickUp));
        Assert.Equal(m.PartFor(VRControl.StickClick), m.PartFor(VRControl.StickDown));
        switch (id)
        {
            case "valve-index":
                // The Index squeeze node has no mesh of its own: a spot, lit by a marker.
                Assert.Equal(-1, m.PartFor(VRControl.Grip));
                Assert.True(m.TrySpot(VRControl.Grip, out _));
                break;
            case "htc-vive":
                break;
            case "generic-trigger-squeeze-thumbstick":
                foreach (var c in new[] { VRControl.Primary, VRControl.Secondary, VRControl.Menu })
                {
                    Assert.Equal(-1, m.PartFor(c));
                    Assert.False(m.TrySpot(c, out _), $"{c} has a spot");
                }
                break;
            default:
                Assert.Equal(-1, m.PartFor(VRControl.Menu));
                Assert.False(m.TrySpot(VRControl.Menu, out _));
                break;
        }
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void SitsInTheGripFrame(string id, bool left)
    {
        var m = Load(id, left);
        Assert.True(m.TrySpot(VRControl.Trigger, out var trigger));
        Assert.True(m.TrySpot(VRControl.Grip, out var grip));
        // Trigger under the fingers (-Y) at the thumb end (+Z); the grip lower down the handle.
        Assert.True(trigger.Y < -0.01f, $"trigger {trigger}");
        Assert.True(trigger.Z > 0.015f, $"trigger {trigger}");
        Assert.True(grip.Z < trigger.Z - 0.02f, $"grip {grip}, trigger {trigger}");
        if (m.TrySpot(VRControl.Primary, out Vector3 primary))
        {
            Assert.True(primary.Z > 0.01f, $"primary {primary}");
            // A sits toward the palm side: -X on the right hand, +X on the left.
            if (id is "valve-index" or "hp-mixed-reality")
                Assert.True(left ? primary.X > 0f : primary.X < 0f, $"primary {primary}");
        }
    }

    [Fact]
    public void EveryFolderIsAShippedProfile()
    {
        var ids = ControllerProfiles.Shipped.Select(p => p.Id).ToHashSet();
        foreach (var dir in Directory.GetDirectories(Root()))
            Assert.Contains(Path.GetFileName(dir), ids);
    }
}
