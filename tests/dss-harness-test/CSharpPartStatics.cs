using System.Reflection;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>
/// How much each static collection of the C# part holds, in every copy of the part this process loaded - the one beside the
/// compiler the tool ships with, and one beside each compiler of an SDK, kept until the process ends. What a sync reads of a
/// tree belongs to that sync, so none of them grows by one; only the compilers a process met
/// (<see cref="CSharpCompilers.CompilerContext"/>) are the process's.
/// </summary>
internal static class CSharpPartStatics
{
    /// <summary>The part's name.</summary>
    private static readonly string? Part = typeof(CSharpGenerators).Assembly.GetName().Name;

    /// <summary>
    /// The static fields of each copy of the part the process holds now, each with the copy it is of; none of a copy beside a
    /// compiler that lacks what the part names, which binds nothing (<see cref="CSharpCompilers.Lacking"/>).
    /// </summary>
    public static IReadOnlyList<(int Copy, FieldInfo Field)> Fields()
    {
        const BindingFlags Statics = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        return
        [
            .. AppDomain.CurrentDomain.GetAssemblies()
                .Where(assembly => assembly.GetName().Name == Part)
                .SelectMany((assembly, copy) => FieldsOf(assembly).Select(field => (copy, field))),
        ];

        static IReadOnlyList<FieldInfo> FieldsOf(Assembly assembly)
        {
            try
            {
                return
                [
                    .. assembly.GetTypes()
                        .Where(type => !type.ContainsGenericParameters && type.FullName != typeof(CSharpCompilers.CompilerContext).FullName)
                        .SelectMany(type => type.GetFields(Statics))
                        .Where(field => !field.IsLiteral && field.FieldType != typeof(string)),
                ];
            }
            catch (Exception ex) when (ex is ReflectionTypeLoadException or TypeLoadException)
            {
                // A type of it, or a field's, is not in the compiler it stands beside.
                return [];
            }
        }
    }

    /// <summary>Each of <paramref name="fields"/> that is a collection, with how much it holds now, in order.</summary>
    /// <param name="fields">The fields, of the copies of the part the process held then (<see cref="Fields"/>).</param>
    public static IReadOnlyList<string> Held(IReadOnlyList<(int Copy, FieldInfo Field)> fields)
        => [.. fields.Select(held => (held.Copy, held.Field, Count: CountOf(held.Field.GetValue(null)))).Where(held => held.Count is not null).Select(held => $"{held.Copy} {held.Field.DeclaringType!.FullName}.{held.Field.Name}: {held.Count}")];

    /// <summary>How much <paramref name="value"/> holds, where it is a collection that says it.</summary>
    private static int? CountOf(object? value)
        => value is Array array ? array.Length : value?.GetType().GetProperty("Count", typeof(int))?.GetValue(value) as int?;
}
