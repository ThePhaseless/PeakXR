using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace PeakXR.Core.Tests;

public class JitWarmTests
{
    private static class Sample
    {
        internal static readonly Dictionary<(int, int), int> Cache = [];

        internal static IEnumerable<int> Steps()
        {
            yield return 1;
        }

        internal static Func<int, int> Add(int k) => x => x + k;

        internal static T Echo<T>(T v) => v;
    }

    private abstract class Base
    {
        public abstract void Go();

        public virtual void Run()
        {
            // A concrete body, so the warm-up takes it beside the abstract Go.
        }
    }

    [Fact]
    public void Methods_TakeIteratorsOfTheType() =>
        Assert.Contains(
            JitWarm.Methods([typeof(Sample)]),
            m => m.Name == "MoveNext" && m.DeclaringType.DeclaringType == typeof(Sample)
        );

    [Fact]
    public void Methods_TakeLambdaClosures() =>
        Assert.Contains(
            JitWarm.Methods([typeof(Sample)]),
            m =>
                m.DeclaringType.DeclaringType == typeof(Sample)
                && m.DeclaringType.IsDefined(typeof(CompilerGeneratedAttribute), false)
                && !m.DeclaringType.GetInterfaces().Contains(typeof(IEnumerator<int>))
                && m.Name.Contains("Add", StringComparison.Ordinal)
        );

    [Fact]
    public void Methods_TakeClosedGenericFieldTypes() =>
        Assert.Contains(
            JitWarm.Methods([typeof(Sample)]),
            m => m.Name == "TryGetValue" && m.DeclaringType == typeof(Dictionary<(int, int), int>)
        );

    [Fact]
    public void Methods_SkipOpenGenerics()
    {
        var methods = JitWarm.Methods([typeof(Sample)]);
        Assert.DoesNotContain(methods, m => m.ContainsGenericParameters);
        Assert.DoesNotContain(methods, m => m.Name == nameof(Sample.Echo));
    }

    [Fact]
    public void Methods_SkipAbstract()
    {
        var methods = JitWarm.Methods([typeof(Base)]);
        Assert.Contains(methods, m => m.Name == nameof(Base.Run));
        Assert.DoesNotContain(methods, m => m.Name == nameof(Base.Go));
    }

    [Fact]
    public void Run_CompilesWithoutFailures()
    {
        var (compiled, failed, first) = JitWarm.Run([typeof(Sample)]);
        Assert.True(compiled > 0);
        Assert.Equal(0, failed);
        Assert.Null(first);
    }
}
