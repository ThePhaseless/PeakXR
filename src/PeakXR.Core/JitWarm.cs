using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace PeakXR.Core;

/// <summary>
/// Compiles code ahead of its first call. On Unity's Mono a method compiles on its first call, inside the frame that
/// makes it, so the session's first hold paid ~18 ms of JIT (#266). <c>RuntimeHelpers.PrepareMethod</c> is an empty
/// body in the game's mscorlib; asking for a method's native entry point (<c>GetFunctionPointer</c>) compiles it.
/// </summary>
public static class JitWarm
{
    private const BindingFlags All =
        BindingFlags.DeclaredOnly
        | BindingFlags.Instance
        | BindingFlags.Static
        | BindingFlags.Public
        | BindingFlags.NonPublic;

    /// <summary>
    /// The concrete, closed methods and instance constructors of <paramref name="types"/>, their nested types (closures,
    /// iterators, local functions) and the closed generic types of their fields, such as a cache's dictionary.
    /// </summary>
    public static IReadOnlyList<MethodBase> Methods(IEnumerable<Type> types) =>
        MethodsOf(Types(types));

    /// <summary>
    /// Runs the static constructors of everything <see cref="Methods"/> visits, then compiles each method. A member
    /// that fails is counted and keeps compiling on its first call, as before.
    /// </summary>
    public static (int Compiled, int Failed, string FirstFailure) Run(IEnumerable<Type> types)
    {
        var all = Types(types);
        int compiled = 0;
        int failed = 0;
        string first = null;
        foreach (var t in all)
        {
            try
            {
                RuntimeHelpers.RunClassConstructor(t.TypeHandle);
            }
            catch (Exception e)
            {
                failed++;
                first ??= $"{t.FullName}..cctor: {e.Message}";
            }
        }
        foreach (var m in MethodsOf(all))
        {
            try
            {
                m.MethodHandle.GetFunctionPointer();
                compiled++;
            }
            catch (Exception e)
            {
                failed++;
                first ??= $"{m.DeclaringType?.FullName}.{m.Name}: {e.Message}";
            }
        }
        return (compiled, failed, first);
    }

    private static List<Type> Types(IEnumerable<Type> roots)
    {
        var seen = new HashSet<Type>();
        var own = new Stack<Type>(roots);
        while (own.Count > 0)
        {
            var t = own.Pop();
            if (t.ContainsGenericParameters || !seen.Add(t))
                continue;
            foreach (var n in t.GetNestedTypes(All))
                own.Push(n);
            // One level only: a BCL field type adds its own methods, never its nested types or fields.
            foreach (var f in t.GetFields(All))
            {
                if (f.FieldType.IsGenericType && !f.FieldType.ContainsGenericParameters)
                    seen.Add(f.FieldType);
            }
        }
        return [.. seen];
    }

    private static List<MethodBase> MethodsOf(List<Type> types)
    {
        var methods = new List<MethodBase>();
        foreach (var t in types)
        {
            foreach (var m in t.GetMethods(All))
            {
                if (!m.IsAbstract && !m.ContainsGenericParameters)
                    methods.Add(m);
            }
            // The static constructor is left out: Run runs it through RunClassConstructor.
            foreach (var c in t.GetConstructors(All))
            {
                if (!c.IsStatic)
                    methods.Add(c);
            }
        }
        return methods;
    }
}
