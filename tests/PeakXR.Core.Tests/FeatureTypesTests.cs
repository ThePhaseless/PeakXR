using System.Collections.Generic;
using System.Reflection;

namespace PeakXR.Core.Tests;

public class FeatureTypesTests
{
    [Fact]
    public void Concrete_SkipsATypeThatThrowsWhenInspected_AndKeepsTheRest()
    {
        var broken = new BrokenType();
        var reported = new List<(Type Type, Exception Error)>();

        var result = FeatureTypes.Concrete(
            new Type[] { broken, typeof(GoodFeature) },
            typeof(BaseFeature),
            (t, e) => reported.Add((t, e))
        );

        Assert.Equal(new[] { typeof(GoodFeature) }, result);
        var (type, error) = Assert.Single(reported);
        Assert.Same(broken, type);
        Assert.IsType<TypeLoadException>(error);
    }

    [Fact]
    public void Concrete_FiltersAbstractUnrelatedAndCtorlessTypes()
    {
        var result = FeatureTypes.Concrete(
            new[]
            {
                typeof(BaseFeature),
                typeof(Unrelated),
                typeof(CtorlessFeature),
                typeof(GoodFeature),
            },
            typeof(BaseFeature),
            (t, e) => Assert.Fail($"{t} reported broken: {e}")
        );

        Assert.Equal(new[] { typeof(GoodFeature) }, result);
    }

    public abstract class BaseFeature { }

    public sealed class GoodFeature : BaseFeature { }

    public sealed class CtorlessFeature : BaseFeature
    {
        public CtorlessFeature(int value) => Value = value;

        public int Value { get; }
    }

    public sealed class Unrelated { }

    /// <summary>Stands in for a type whose field type lives in an assembly Mono could not resolve: it comes back
    /// from GetTypes and throws only when inspected (#291).</summary>
    private sealed class BrokenType : TypeDelegator
    {
        public BrokenType()
            : base(typeof(object)) { }

        public override Type UnderlyingSystemType =>
            throw new TypeLoadException("Could not load type of field 'X:y'");
    }
}
