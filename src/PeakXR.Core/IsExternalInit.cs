// Language support netstandard2.1 lacks, as plain source in one fixed order: a source generator emitted these in a
// per-process hash order, so builds of one commit differed (#279).
namespace Microsoft.CodeAnalysis
{
    /// <summary>Roslyn's marker: a type carrying it stays invisible to other assemblies, so the tests' own BCL copies win.</summary>
    [System.AttributeUsage(System.AttributeTargets.All)]
    internal sealed class EmbeddedAttribute : System.Attribute { }
}

namespace System.Runtime.CompilerServices
{
    /// <summary>Lets <c>init</c> accessors and records compile for netstandard2.1.</summary>
    [Microsoft.CodeAnalysis.Embedded]
    internal static class IsExternalInit { }
}
