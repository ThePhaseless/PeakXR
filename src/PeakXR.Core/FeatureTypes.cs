using System;
using System.Collections.Generic;

namespace PeakXR.Core;

/// <summary>
/// Picks the feature classes out of a plugin's types. On Mono, <c>GetTypes</c> can return a type whose field
/// type lives in an assembly that failed to resolve; it throws only when inspected. One such type must not stop
/// the scan, or no feature installs at all (#291).
/// </summary>
public static class FeatureTypes
{
    /// <summary>The non-abstract types assignable to <paramref name="baseType"/> with a public parameterless
    /// constructor. A type that throws while being checked goes to <paramref name="onBroken"/> and is left out.</summary>
    public static IReadOnlyList<Type> Concrete(
        IEnumerable<Type> types,
        Type baseType,
        Action<Type, Exception> onBroken
    )
    {
        var result = new List<Type>();
        foreach (var type in types)
        {
            try
            {
                if (
                    !type.IsAbstract
                    && baseType.IsAssignableFrom(type)
                    && type.GetConstructor(Type.EmptyTypes) != null
                )
                    result.Add(type);
            }
            catch (Exception e)
            {
                onBroken(type, e);
            }
        }
        return result;
    }
}
