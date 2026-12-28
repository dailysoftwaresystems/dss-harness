using System.Collections.Concurrent;
using System.Globalization;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace DssHarness.Tests;

/// <summary>
/// The files a change has the compiler asked about again (<see cref="CSharpReach"/>) held to the compiler's own word: small projects made at random - types with their constructors, what they hold and require,
/// overloads told apart by constraints, functions, collections and extensions, using directives and aliases of a file and of the project, and files that call them - one line of one file changed, and each other file bound before and after. One bound otherwise and not
/// asked is a miss, whatever C# rule brought it, so the next one is found by the machine and not by a reader. And one asked for nothing is told too: of a using directive that leaves each declaration of its
/// file what it was, and of a file given another name.
/// </summary>
public sealed class CSharpReachSearchTests
{
    /// <summary>How many projects the row makes: 400, or as many as <c>REACH_SEARCH_PROJECTS</c> says, for a search run long.</summary>
    private static readonly int Projects = Told("REACH_SEARCH_PROJECTS") ?? 400;

    /// <summary>The seed of the first project, each after it the next one's: one of its own each run, or what <c>REACH_SEARCH_SEED</c> says, to make a project it printed again.</summary>
    private static readonly int? Seed = Told("REACH_SEARCH_SEED");

    private static readonly CSharpParseOptions Preview = new(LanguageVersion.Preview);

    private static readonly CSharpCompilationOptions Library = new(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true);

    private static readonly MetadataReference[] References = [.. new[] { typeof(object).Assembly, typeof(Enumerable).Assembly, System.Reflection.Assembly.Load("System.Runtime"), System.Reflection.Assembly.Load("System.Collections") }
        .Select(assembly => MetadataReference.CreateFromFile(assembly.Location))];

    /// <summary>Of projects made at random, no file whose binding a change moved is left as it was.</summary>
    [Fact]
    public void AFileAChangeBindsOtherwise_IsAsked_WhateverTheProject() => Searched(Look);

    /// <summary>Of components made at random - each with parameters of its own, some no parameter yet, one that takes what none is named for, some built on others, some written as two -, no page is left as it was that sets one otherwise by its text.</summary>
    [Fact]
    public void APageAChangeOfAComponentSetsOtherwise_IsAsked_WhateverTheComponents() => Searched(LookAtComponents);

    /// <summary>Of constants made at random - each a number, or another file's by its type's name or by one built on it, through as many files as there are; an enum's value and a default among them -, no file is left as it was that hands one to an overload it now fits.</summary>
    [Fact]
    public void AFileAConstantOfAnotherReachesThroughOthers_IsAsked_HoweverManyStandBetween() => Searched(LookAtChains);

    /// <summary>Of calls made at random of methods whose constraint asks for a constructor, given values had in every way the maker below knows - by a call, a member, a function, a part, a local, in a function, a query or a loop -, no file is left as it was that takes another method once a type's constructor is another.</summary>
    [Fact]
    public void AFileThatInfersATypeWhoseConstructorMoved_IsAsked_HoweverTheValueIsHad() => Searched(LookAtInferred);

    /// <summary>
    /// Of types made at random whose constructors take another - a class, a structure, a record, with constructors written, a head's or none, some marked, some requiring a member, some built on a base whose own is called with no
    /// word of it -, no file is left as it was that hands one on, or writes one, where a constructor of no arguments is asked for: whichever comes, goes or is written anew, that other type, the mark's name, the base or the type.
    /// </summary>
    [Fact]
    public void AFileThatAsksForAConstructor_IsAsked_WhateverMovesOfWhatTheConstructorsAreWrittenWith() => Searched(LookAtTaken);

    private static void Searched(Func<int, (string? Miss, int Moved)> look)
    {
        var seed = Seed ?? Random.Shared.Next(1, 1_000_000_000);
        var moved = 0;
        var misses = new ConcurrentQueue<string>();

        Parallel.For(seed, seed + Projects, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = TestContext.Current.CancellationToken }, (at, loop) =>
        {
            var (miss, others) = look(at);
            Interlocked.Add(ref moved, others);

            if (miss is not null)
            {
                misses.Enqueue(miss);
                loop.Stop();
            }
        });

        TestContext.Current.TestOutputHelper?.WriteLine($"seed {seed.ToString(CultureInfo.InvariantCulture)}, {Projects.ToString(CultureInfo.InvariantCulture)} projects, {moved.ToString(CultureInfo.InvariantCulture)} files bound otherwise");
        Assert.True(misses.IsEmpty, misses.TryPeek(out var first) ? first : null);

        // The search looks at something: a share of the changes binds another file otherwise.
        Assert.True(moved > Projects / 40, $"{moved} file(s) of {Projects} projects were bound otherwise: the search tells nothing, seed {seed}");
    }

    private static int? Told(string name) => int.TryParse(Environment.GetEnvironmentVariable(name), NumberStyles.None, CultureInfo.InvariantCulture, out var told) ? told : null;

    /// <summary>As <see cref="Look"/>, of a type whose constructors take another.</summary>
    internal static (string? Miss, int Moved) LookAtTaken(int seed)
    {
        const string Sets = "[SetsRequiredMembers] ";
        var random = new Random(seed);
        var texts = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["Makes.cs"] = "public static class Makes { public static Two Make() => default; public static Three Under() => default; public static System.Collections.Generic.List<Two> All() => null; }",
            ["Takes.cs"] = "public class Far { public Far(string one) { } } public class Box<T> where T : new() { } public static class Takes { public static void Give<T>(T one) where T : new() { } public static void Give<T>(T one, int more = 0) { }"
                + " public static T Made<T>() where T : new() => default; public static T Made<T>(int more = 0) => default; public static int Of<T>(System.Func<T> one) where T : new() => 1; public static object Of<T>(System.Func<T> one, int more = 0) => null;"
                + " public static int New(System.Func<Two> one) => 1; public static object New(System.Func<Far> one) => null; public static int Each<T>(System.Collections.Generic.List<T> one) where T : new() => 1; public static object Each<T>(System.Collections.Generic.List<T> one, int more = 0) => null; }",
            ["Rest.cs"] = "namespace N { public class Any { } } public static class Bags { public static int Take(Bag one) => 1; public static object Take(System.Collections.Generic.List<string> one) => null; public static object Take(System.Collections.Generic.List<int> one, int more = 0) => null; }",
        };

        string[] uses = ["Takes.Give(Makes.Make());", "Takes.Give(Makes.Under());", "_ = Takes.Made<Two>();", "_ = Takes.Made<Three>();", "_ = new Box<Two>();", "_ = System.Activator.CreateInstance<Two>();", "Takes.Of(() => Makes.Make());",
            "Takes.New(() => new(null));", "Takes.Each(Makes.All());", "Bags.Take([1]);", "Bags.Take([]);"];

        for (var at = 0; at < uses.Length; at++)
        {
            texts[$"Uses{at}.cs"] = $"class Uses{at} {{ void Go() {{ {uses[at]} }} }}";
        }

        Func<string>[] makers = [One, Mark, Base, Two, Bag];
        string[] paths = ["One.cs", "Mark.cs", "Base.cs", "Two.cs", "Bag.cs"];

        for (var at = 0; at < paths.Length; at++)
        {
            texts[paths[at]] = makers[at]();
        }

        var before = new SortedDictionary<string, string>(texts, StringComparer.Ordinal);
        var moved = random.Next(paths.Length);
        texts[paths[moved]] = makers[moved]();

        if (before[paths[moved]] == texts[paths[moved]])
        {
            return (null, 0);
        }

        var (otherwise, asked) = Judged(before, texts, paths[moved], out var was, out var now);

        return asked is null || otherwise.Find(file => !asked.Contains(file)) is not { } missed ? (null, otherwise.Count)
            : ($"'{missed}' is bound otherwise and is not asked, seed {seed.ToString(CultureInfo.InvariantCulture)}\nit was: {string.Join(" | ", was[missed].Said.Except(now[missed].Said, StringComparer.Ordinal))}\nit is: {string.Join(" | ", now[missed].Said.Except(was[missed].Said, StringComparer.Ordinal))}\n"
                + $"{paths[moved]} was: {before[paths[moved]]}\n{string.Join('\n', texts.Select(file => $"{file.Key}: {file.Value}"))}", otherwise.Count);

        string One() => random.Next(6) switch
        {
            0 or 1 => "",
            2 => random.Next(2) == 0 ? "public struct One { }" : "public class One : System.Collections.Generic.List<int> { }",
            3 => "namespace N { public class One { } }",
            _ => "public class One { }",
        };

        // Of the global namespace, which a name of the file is looked for in before what the file's own using directives bring.
        string Mark() => random.Next(3) == 0 ? "public class SetsRequiredMembersAttribute : System.Attribute { }" : "";

        string Base() => $"using System.Diagnostics.CodeAnalysis; public class Base {{ {Members("Base")} }}";

        string Two()
        {
            var under = " public class Three : Two { }";

            return "using System.Diagnostics.CodeAnalysis; " + (random.Next(6) switch
            {
                0 => $"public struct Two {{ {Members("Two")} }} public class Three {{ }}",
                1 => $"public record Two(One One) {{ {(random.Next(2) == 0 ? "public Two() : this((One)default) { }" : "")} }}" + under.Replace("class", "record", StringComparison.Ordinal),
                2 => $"public class Two(One one) {{ object _of = one; {(random.Next(2) == 0 ? "public Two() : this(default) { }" : "")} }}" + under,
                3 => $"public class Two : Base {{ {Members("Two")} }}" + under,
                _ => $"public class Two {{ {Members("Two")} }}" + under,
            });
        }

        // A collection a list of values makes, where it has a constructor to begin it with.
        string Bag() => $"using System.Diagnostics.CodeAnalysis; public class Bag : System.Collections.Generic.IEnumerable<int> {{ {Members("Bag")} public void Add(int one) {{ }} "
            + $"{(random.Next(3) == 0 ? "public Bag(params One all) { } " : "")}public System.Collections.Generic.IEnumerator<int> GetEnumerator() => null; System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => null; }}";

        string Members(string of) => string.Concat(new[] { "public {0}() {{ }} ", "public {0}(One one) {{ }} ", "public {0}(int one, One two = default) {{ }} ", "public {0}(string one, params One[] all) {{ }} " }
                .Where(_ => random.Next(3) == 0).Select(constructor => (random.Next(3) == 0 ? Sets : "") + string.Format(CultureInfo.InvariantCulture, constructor, of)))
            + (random.Next(3) == 0 ? $"public required int Of{of};" : "");
    }

    /// <summary>What the project of <paramref name="seed"/> shows: its first file bound otherwise and not asked, said whole - null where none is -, and how many others its change bound otherwise.</summary>
    internal static (string? Miss, int Moved) Look(int seed)
    {
        var directives = new Random(seed ^ 0x3C6EF37);
        var project = new Project(new Random(seed), directives.Next(2) == 0 ? null : directives);
        var before = project.Texts();
        var path = project.Change();
        var after = project.Texts();

        if (before.GetValueOrDefault(path) == after.GetValueOrDefault(path))
        {
            return (null, 0);
        }

        var (otherwise, asked) = Judged(before, after, path, out var was, out var now);

        if (project.Redirected && Needless(before, after, path) is { } needless)
        {
            return (Said($"a using directive changed in '{path}' {needless}"), otherwise.Count);
        }

        List<string> own = [.. after.Keys.Where(file => file != "Made.g.cs")];

        if (Renamed(after, own[new Random(seed ^ 0x5A1D).Next(own.Count)]) is { } renamed)
        {
            return (Said(renamed), otherwise.Count);
        }

        return asked is null || otherwise.Find(file => !asked.Contains(file)) is not { } missed ? (null, otherwise.Count)
            : (Said($"'{missed}' is bound otherwise and is not asked; it was: {string.Join(" | ", was[missed].Said.Except(now[missed].Said, StringComparer.Ordinal))}; it is: {string.Join(" | ", now[missed].Said.Except(was[missed].Said, StringComparer.Ordinal))}"), otherwise.Count);

        string Said(string what) => string.Join('\n', [
            $"{what}, seed {seed.ToString(CultureInfo.InvariantCulture)}",
            $"{path} was: {before.GetValueOrDefault(path)}",
            $"{path} is: {after.GetValueOrDefault(path)}",
            .. after.Where(file => file.Key != path).Select(file => $"{file.Key}: {file.Value}")]);
    }

    /// <summary>As <see cref="Look"/>, of a project of components and the pages that use them, one member of one of which came, went or is another.</summary>
    internal static (string? Miss, int Moved) LookAtComponents(int seed)
    {
        const string Blazor = "namespace Microsoft.AspNetCore.Components { public class ParameterAttribute : System.Attribute { public bool CaptureUnmatchedValues; } public class ComponentBase { } "
            + "public class Builder { public void OpenComponent<T>(int at) { } public void AddAttribute(int at, string name, object value) { } public void CloseComponent() { } } }";
        string[] kinds = ["", "[Parameter] ", "[Parameter] ", "[Parameter(CaptureUnmatchedValues = true)] "], names = ["Title", "title", "ChildContent", "Rest", "Size"], types = ["int", "object"];
        var random = new Random(seed);
        var heads = new Dictionary<string, string>(StringComparer.Ordinal);
        var members = new Dictionary<string, SortedDictionary<string, string>>(StringComparer.Ordinal);
        var pages = new Dictionary<string, string>(StringComparer.Ordinal) { ["Blazor.cs"] = Blazor };

        for (var at = 0; at < 4; at++)
        {
            var on = at > 0 && random.Next(3) > 0 ? $"C{random.Next(at)}" : "ComponentBase";
            heads[$"C{at}.cs"] = $"using Microsoft.AspNetCore.Components; public partial class C{at} : {on}";
            members[$"C{at}.cs"] = new(StringComparer.Ordinal);

            if (random.Next(3) == 0)
            {
                heads[$"C{at}.More.cs"] = $"using Microsoft.AspNetCore.Components; partial class C{at}";
                members[$"C{at}.More.cs"] = new(StringComparer.Ordinal);
            }
        }

        foreach (var file in members.Keys)
        {
            for (var many = random.Next(3); many > 0; many--)
            {
                Put(file);
            }
        }

        for (var at = 0; at < 3; at++)
        {
            pages[$"P{at}.razor"] = $"#line hidden\nclass P{at} : Microsoft.AspNetCore.Components.ComponentBase {{ void Build(Microsoft.AspNetCore.Components.Builder made) {{ "
                + string.Concat(Enumerable.Range(0, 1 + random.Next(2)).Select(_ => $"made.OpenComponent<global::C{random.Next(4)}>(0); made.AddAttribute(1, \"{(random.Next(3) == 0 ? "data-x" : names[random.Next(names.Length)])}\", 1); made.CloseComponent(); ")) + "} }";
        }

        var before = Texts();
        List<string> files = [.. members.Keys];
        var path = files[random.Next(files.Count)];

        if (random.Next(3) == 0 && members[path].Keys.ToList() is { Count: > 0 } held)
        {
            members[path].Remove(held[random.Next(held.Count)]);
        }
        else
        {
            Put(path);
        }

        var after = Texts();

        if (before[path] == after[path])
        {
            return (null, 0);
        }

        var (otherwise, asked) = Judged(before, after, path, out var was, out var now);
        return asked is null || otherwise.Find(file => !asked.Contains(file)) is not { } missed ? (null, otherwise.Count)
            : ($"'{missed}' is set otherwise and is not asked, seed {seed.ToString(CultureInfo.InvariantCulture)}\nit was: {string.Join(" | ", was[missed].Said)}\nit is: {string.Join(" | ", now[missed].Said)}\n{path} was: {before[path]}\n"
                + string.Join('\n', after.Where(file => file.Key != "Blazor.cs").Select(file => $"{file.Key}: {file.Value}")), otherwise.Count);

        void Put(string file)
        {
            // One name a class, whichever of its files declares it.
            var name = names[random.Next(names.Length)];
            var those = members.Where(one => one.Key.Split('.')[0] == file.Split('.')[0]).ToList();
            var into = those.Find(one => one.Value.ContainsKey(name)).Key ?? file;

            if (into == file)
            {
                members[file][name] = $"{kinds[random.Next(kinds.Length)]}public new {types[random.Next(types.Length)]} {name} {{ get; set; }}";
            }
        }

        Dictionary<string, string> Texts() => pages.Concat(members.Select(file => KeyValuePair.Create(file.Key, $"{heads[file.Key]} {{ {string.Join(' ', file.Value.Values)} }}"))).ToDictionary(StringComparer.Ordinal);
    }

    /// <summary>As <see cref="Look"/>, of a project of constants, each given a number or what another is, one of which is given another number.</summary>
    internal static (string? Miss, int Moved) LookAtChains(int seed)
    {
        var random = new Random(seed);
        var count = 4 + random.Next(4);
        var on = new int[count];
        var held = new List<string>[count];
        var heads = new string[count];
        var values = new Dictionary<(int Type, string Name), string>();

        for (var at = 0; at < count; at++)
        {
            on[at] = at > 0 && random.Next(3) == 0 ? random.Next(at) : -1;
            heads[at] = $"public class C{at}{(on[at] < 0 ? "" : $" : C{on[at]}")}";
            held[at] = random.Next(4) == 0 ? ["K", "L"] : [random.Next(3) == 0 ? "L" : "K"];

            foreach (var name in held[at])
            {
                values[(at, name)] = at == 0 || random.Next(6) == 0 ? "1" : Constant(at);
            }
        }

        var uses = Enumerable.Range(0, 4).ToDictionary(at => $"Uses{at}.cs", at => $"class Uses{at} {{ void Go() => Over.{random.Next(4) switch { 0 => $"Given<E{random.Next(count)}>(one => Over.Take(one))", 1 => $"Take((int)E{random.Next(count)}.One)", _ => $"Take({Constant(count)})" }}; }}", StringComparer.Ordinal);
        var before = Texts();
        var numbers = values.Where(value => value.Value == "1").Select(value => value.Key).ToList();
        var moved = numbers[random.Next(numbers.Count)];
        values[moved] = "1000";
        var after = Texts();
        var path = $"C{moved.Type}.cs";
        var (otherwise, asked) = Judged(before, after, path, out var was, out var now);

        return asked is null || otherwise.Find(file => !asked.Contains(file)) is not { } missed ? (null, otherwise.Count)
            : ($"'{missed}' is bound otherwise and is not asked, seed {seed.ToString(CultureInfo.InvariantCulture)}\nit was: {string.Join(" | ", was[missed].Said)}\nit is: {string.Join(" | ", now[missed].Said)}\n{path} was: {before[path]}\n"
                + string.Join('\n', after.Select(file => $"{file.Key}: {file.Value}")), otherwise.Count);

        // One a type before that of the number declares, named by that type or by one built on it.
        string Constant(int below)
        {
            var type = random.Next(4) > 0 ? below - 1 : random.Next(below);
            var declares = type;

            while (on[declares] >= 0 && random.Next(2) == 0)
            {
                declares = on[declares];
            }

            var name = held[declares][random.Next(held[declares].Count)];
            return $"C{type}.{name}";
        }

        Dictionary<string, string> Texts() => uses
            .Concat(Enumerable.Range(0, count).Select(at => KeyValuePair.Create(
                $"C{at}.cs", $"{heads[at]} {{ {string.Concat(held[at].Select(name => $"public new const int {name} = {values[(at, name)]}; "))}}} public enum E{at} {{ One = C{at}.{held[at][0]} }}")))
            .Append(KeyValuePair.Create("Over.cs", "public static class Over { public static int Take(byte one) => 1; public static object Take(long one) => null; public static object Take(System.Enum one) => null; public static object Given<T>(System.Func<T, object> one) => null; }"))
            .ToDictionary(StringComparer.Ordinal);
    }

    /// <summary>As <see cref="Look"/>, of a project of types, one of which is made with another constructor or requires a member, of what gives values of them, and of files that call methods of such a constraint with those.</summary>
    internal static (string? Miss, int Moved) LookAtInferred(int seed)
    {
        const string Takes = """
            using System; using System.Collections; using System.Collections.Generic; using System.Linq;
            public class Bag : IEnumerable { public IEnumerator GetEnumerator() => null; }
            public class Rows<T> { public IEnumerator<T> GetEnumerator() => null; }
            public class Heap<T> : IEnumerable<int> { public IEnumerator<int> GetEnumerator() => null; IEnumerator IEnumerable.GetEnumerator() => null; }
            public class Own : IEnumerable<object> { public IEnumerator<object> GetEnumerator() => null; IEnumerator IEnumerable.GetEnumerator() => null; public int Add<T>(T one) where T : new() => 1; public object Add(object one) => null; }
            public class Box<T> { public T Value; public T Give() => Value; public Box<U> To<U>(Func<T, U> by) => null; }
            public static class Takes
            {
                public static T Same<T>(T one) => one;
                public static T Run<T>(Func<T> one) => default;
                public static T Run<T>(Func<T> one, string more) => default;
                public static void Loop<T>(List<T> all, Action<T> each) { }
                public static void Loop<T>(List<T> all, Func<T, int> each) { }
                public static int Take<T>(T one) where T : new() => 1; public static object Take<T>(T one, int more = 0) => null;
                public static int Each<T>(List<T> one) where T : new() => 1; public static object Each<T>(List<T> one, int more = 0) => null;
                public static int Some<T>(IEnumerable<T> one) where T : new() => 1; public static object Some<T>(IEnumerable<T> one, int more = 0) => null;
                public static int Many<T>(params T[] one) where T : new() => 1; public static object Many(params object[] one) => null;
                public static int Pair<T>((T, T) one) where T : new() => 1; public static object Pair<T>((T, T) one, int more = 0) => null;
                public static int Both<T, U>(U one, T two) where T : new() => 1; public static object Both<T, U>(U one, T two, int more = 0) => null;
                public static int By<T>(Func<T> one) where T : new() => 1; public static object By<T>(Func<T> one, int more = 0) => null;
                public static int From<U, T>(U of, Func<U, T> one) where T : new() => 1; public static object From<U, T>(U of, Func<U, T> one, int more = 0) => null;
                public static int To<T>(Action<T> one) where T : new() => 1; public static object To<T>(Action<T> one, int more = 0) => null;
                public static int Boxed<T>(Box<T> one) where T : new() => 1; public static object Boxed<T>(Box<T> one, int more = 0) => null;
                public static int Keyed<T>(Dictionary<string, T> one) where T : new() => 1; public static object Keyed<T>(Dictionary<string, T> one, int more = 0) => null;
                public static int Read<T>(in T one) where T : new() => 1; public static object Read<T>(in T one, int more = 0) => null;
                public static int Lists<T>(List<T> one) where T : new() => 1; public static object Lists(List<object> one) => null;
                public static int Group<T>(Func<int, T> one) where T : new() => 1; public static object Group<T>(Func<T> one, int more = 0) => null;
                public static void Gone<T>(T one) where T : new() { } public static void Gone(object one) { }
                public static int Heaped<T>(T of, Heap<T> one) => 1; public static object Heaped<T>(T of, Bag one, int more = 0) => null;
                public static int Obj<T>(Func<T> one) where T : new() => 1; public static object Obj(Func<object> one) => null;
                public static int Add<T>(this Heap<T> heap, int one) where T : new() => 1;
                extension<T>(T one) where T : new() { public int Fresh => 1; }
                extension(object one) { public string Fresh => ""; }
                extension<T>(T one) where T : new() { public static int Still() => 1; }
                extension(object one) { public static string Still() => ""; }
                extension<T>(List<T> one) where T : new() { public static int Kin() => 1; }
                extension(object one) { public static string Kin() => ""; }
                public static int Put<T>(this T one) where T : new() => 1; public static object Put(this object one) => null;
                public static int PutAll<T>(this IEnumerable<T> one) where T : new() => 1; public static object PutAll(this IEnumerable one) => null;
                public static int Add<T>(this Bag bag, T one) where T : new() => 1; public static object Add(this Bag bag, object one) => null;
                public static int Add<T>(this Bag bag, T one, int more) where T : new() => 1; public static object Add(this Bag bag, object one, int more) => null;
            }
            """;

        var random = new Random(seed);
        var count = 3 + random.Next(3);
        var on = Enumerable.Range(0, count).Select(at => at > 0 && random.Next(3) == 0 ? random.Next(at) : -1).ToArray();
        var made = Enumerable.Range(0, count).Select(_ => random.Next(4)).ToArray();
        var kinds = Enumerable.Range(0, count).Select(at => $"T{at}").Append("int").Append("string").ToArray();
        var local = 0;

        var gives = "using System; using System.Collections.Generic; using System.Threading.Tasks; public static class Gives { " + string.Concat(kinds.Select((kind, at) =>
            $"public static {kind} Of{at}() => default; public static {kind} At{at} {{ get; set; }} public static {kind} Any(H{at} one) => default; public static List<{kind}> All{at}() => null; public static {kind}[] Row{at}; public static Box<{kind}> Box{at}() => null; "
            + $"public static ({kind} One, int Two) Pair{at}() => default; public static Func<{kind}> By{at}; public static Action<{kind}> To{at}; public static Dictionary<string, {kind}> Map{at}; public static Task<{kind}> Later{at}() => null; public static bool Try{at}(out {kind} one) {{ one = default; return true; }} public static H{at} Has{at}() => null; public static Rows<{kind}> Rows{at}() => null; public static {kind} Get{at}() => default; public static {kind} Get{at}(int one) => default; public static int Acts{at}(Action<{kind}> one) => 1; ")) + "} "
            + string.Concat(kinds.Select((kind, at) => $"public class K{at} : List<{kind}> {{ }} public class H{at} {{ public {kind} Kept; public {kind} Kin {{ get; }} public List<{kind}> Nodes; public {kind} this[int at] => default; public void Deconstruct(out {kind} one, out int two) {{ one = default; two = 0; }} public delegate {kind} Asks(); }} "));
        var uses = Enumerable.Range(0, 4).Select(at => (Path: $"Uses{at}.cs", Text: Use(at))).ToList();

        var before = Texts();
        var moved = random.Next(count);
        made[moved] = (made[moved] + 1 + random.Next(3)) % 4;
        var after = Texts();
        var path = $"T{moved}.cs";
        var (otherwise, asked) = Judged(before, after, path, out var was, out var now);

        return asked is null || otherwise.Find(file => !asked.Contains(file)) is not { } missed ? (null, otherwise.Count)
            : ($"'{missed}' is bound otherwise and is not asked, seed {seed.ToString(CultureInfo.InvariantCulture)}\nit was: {string.Join(" | ", was[missed].Said.Except(now[missed].Said, StringComparer.Ordinal))}\nit is: {string.Join(" | ", now[missed].Said.Except(was[missed].Said, StringComparer.Ordinal))}\n"
                + $"{path} was: {before[path]}\n{string.Join('\n', after.Where(file => file.Key != "Takes.cs").Select(file => $"{file.Key}: {file.Value}"))}", otherwise.Count);

        Dictionary<string, string> Texts() => uses.Append((Path: "Takes.cs", Text: Takes)).Append((Path: "Gives.cs", Text: gives))
            .Concat(Enumerable.Range(0, count).Select(at => (Path: $"T{at}.cs", Text: $"public class T{at}{(on[at] < 0 ? "" : $" : T{on[at]}")} {{ {made[at] switch { 0 => "", 1 => $"public T{at}(int one = 0) {{ }}", 2 => $"public required int Size{at} {{ get; set; }}", _ => $"public T{at}() {{ }} public T{at}(string one) {{ }}" }} }}")))
            .ToDictionary(file => file.Path, file => file.Text, StringComparer.Ordinal);

        // A class that has some of its values by a member of its own, by what it is given, or by what it is built on.
        string Use(int at)
        {
            var kept = random.Next(kinds.Length);
            var (head, ways) = random.Next(5) switch
            {
                0 => ($"class Uses{at}(H{kept} its) {{ ", "its.Kept"),
                1 => ($"class Uses{at} : H{kept} {{ ", "this[1]"),
                2 => ($"class Uses{at} {{ private readonly H{kept} _its = null; ", "_its.Kin"),
                3 => ($"class Uses{at} {{ private static H{kept} Its() => null; ", "Its()[0]"),
                _ => ($"class Uses{at} {{ ", ""),
            };
            var body = string.Concat(Enumerable.Range(0, 1 + random.Next(4)).Select(_ => State(random.Next(kinds.Length), 0)));

            return $"using System; using System.Collections.Generic; using System.Linq; {(random.Next(4) == 0 ? "using static Gives; using static Takes; " : "")}{head}{(random.Next(2) == 0 ? "async System.Threading.Tasks.Task" : "async void")} Go() {{ await System.Threading.Tasks.Task.Yield(); {body}{(ways.Length > 0 ? $"Takes.Take({ways}); " : "")}}} }}";
        }

        // A statement that may infer the kind at that place of a constraint.
        string State(int kind, int deep)
        {
            var name = $"one{local++}";
            string One() => Value(kind, deep);
            string List() => Listed(kind, deep);

            return random.Next(45) switch
            {
                0 or 1 => $"Takes.Take({One()}); ",
                2 => $"Takes.Each({List()}); ",
                3 => $"Takes.Some({List()}); ",
                4 => $"Takes.Some(Gives.Row{kind}); ",
                5 => $"Takes.Some([{One()}, {One()}]); ",
                6 => $"Takes.Many({One()}, {One()}); ",
                7 => $"Takes.Pair(({One()}, {One()})); ",
                8 => $"Takes.Both({Value(random.Next(kinds.Length), deep)}, {One()}); ",
                9 => $"Takes.By(() => {One()}); ",
                10 => $"Takes.By(() => {{ {(deep < 2 ? State(random.Next(kinds.Length), deep + 1).Replace("await ", "", StringComparison.Ordinal).Replace("async void", "void", StringComparison.Ordinal).Replace("System.Threading.Tasks.Task.Yield(); ", "", StringComparison.Ordinal) : "")}return {One()}; }}); ",
                11 => $"Takes.By(Gives.Of{kind}); ",
                12 => $"Takes.By(Gives.By{kind}); ",
                13 => $"Takes.From({Value(random.Next(kinds.Length), deep)}, {name} => {(random.Next(2) == 0 ? One() : name)}); ",
                14 => $"Takes.To(Gives.To{kind}); ",
                15 => $"Takes.Boxed(Gives.Box{kind}()); ",
                16 => $"Takes.Keyed(Gives.Map{kind}); ",
                17 => $"var {name} = {One()}; Takes.Read(in {name}); ",
                18 => $"{One()}.Put(); ",
                19 => $"Gives.Has{kind}()?.Nodes?.PutAll(); ",
                20 => $"{List()}.PutAll(); ",
                21 => $"_ = new Bag {{ {One()}, {One()} }}; ",
                22 => $"_ = new Bag {{ {{ {One()}, 1 }} }}; ",
                23 => $"var {name} = {One()}; Takes.Take({name}); ",
                24 => $"foreach (var {name} in {List()}) {{ Takes.Take({name}); }} ",
                25 => $"Takes.Loop({List()}, {name} => {{ Takes.Take({name}); }}); ",
                26 => $"_ = (from {name} in {List()} select Takes.Take({name})).ToList(); ",
                27 => $"if ({One()} is {{ }} {name}) {{ Takes.Take({name}); }} ",
                28 => $"if (Gives.Try{kind}(out var {name})) {{ Takes.Take({name}); }} ",
                29 => $"var {name} = () => {One()}; Takes.By({name}); ",
                30 => $"var ({name}, _) = {(random.Next(2) == 0 ? $"Gives.Has{kind}()" : $"Gives.Pair{kind}()")}; Takes.Take({name}); ",
                42 => $"_ = K{kind}.Still(); ",
                43 => $"_ = K{kind}.Kin(); ",
                44 => $"_ = new Own {{ {One()}, {One()} }}; ",
                34 => $"Takes.Take<{kinds[kind]}>(default); ",
                35 => $"Takes.Lists([.. Gives.Rows{kind}()]); ",
                36 => $"_ = {One()} is {{ Fresh: {{ }} }}; ",
                37 => $"_ = {One()}.Fresh; ",
                38 => $"Takes.Group(Gives.Get{kind}); ",
                39 => $"Gives.Acts{kind}(Takes.Gone); ",
                40 => $"Takes.Heaped({One()}, [1]); ",
                41 => $"Takes.Obj({(kind > count ? "int" : kinds[kind])} () => default); ",
                31 => $"Takes.Take(await Gives.Later{kind}()); ",
                32 => $"async void {name}() {{ await System.Threading.Tasks.Task.Yield(); {(deep < 2 ? State(random.Next(kinds.Length), deep + 1) : "")}}} {name}(); ",
                _ => $"_ = {List()}.Select({name} => Takes.Take({name})).ToList(); ",
            };
        }

        string Listed(int kind, int deep) => random.Next(5) switch
        {
            0 => $"Gives.Has{kind}().Nodes",
            1 when deep < 3 => $"new[] {{ {Value(kind, deep + 1)} }}.ToList()",
            2 when deep < 3 => $"{Listed(kind, deep + 1)}.Where(one{local++} => true).ToList()",
            3 => $"Gives.Map{kind}.Values.ToList()",
            _ => $"Gives.All{kind}()",
        };

        // A value of the kind at that place, had in one of the ways.
        string Value(int kind, int deep)
        {
            var name = $"one{local++}";
            string Again() => Value(kind, deep + 1);

            return random.Next(deep < 3 ? 26 : 12) switch
            {
                0 => $"Gives.Of{kind}()",
                1 => $"Gives.At{kind}",
                2 => $"Gives.Any(Gives.Has{kind}())",
                3 => $"Gives.All{kind}()[0]",
                4 => $"Gives.Row{kind}[0]",
                5 => $"Gives.Box{kind}().Give()",
                6 => $"Gives.Pair{kind}().One",
                7 => $"Gives.By{kind}()",
                8 => $"Gives.Map{kind}[\"a\"]",
                9 => $"Gives.Has{kind}().Kept",
                10 => $"Gives.Has{kind}()[0]",
                11 => $"new H{kind}().Kin",
                12 => $"Takes.Same({Again()})",
                13 => $"(DateTime.Now.Year > 1 ? {Again()} : {Again()})",
                14 => $"Takes.Run(() => {Again()})",
                15 => $"Takes.Run(() => {{ var {name} = {Again()}; return {name}; }}, \"\")",
                16 => $"({Again()}, 1).Item1",
                17 => $"new {{ Of = {Again()} }}.Of",
                18 => $"(1 switch {{ 1 => {Again()}, _ => {Again()} }})",
                19 => $"{Listed(kind, deep + 1)}.First()",
                20 => $"{Listed(kind, deep + 1)}.Select({name} => {name}).Last()",
                21 => $"Gives.Box{random.Next(kinds.Length)}().To({name} => {Again()}).Value",
                22 => $"({Again()})",
                23 => $"new List<int>().Select({name} => {Again()}).First()",
                24 => $"Gives.Later{kind}().Result",
                _ => $"Enumerable.Repeat({Again()}, 1).Single()",
            };
        }
    }

    /// <summary>
    /// What is wrong of a change of the using directives of the file at <paramref name="path"/> that leaves each declaration of it what it was - as the compiler writes each out, with every type whole -: that
    /// another file is asked. Null where none is, and where a declaration is another, or is in error, or the change is the whole project's.
    /// </summary>
    private static string? Needless(IReadOnlyDictionary<string, string> before, IReadOnlyDictionary<string, string> after, string path)
    {
        var (one, two) = (Compiled(before), Compiled(after));
        var (was, now) = (one.SyntaxTrees.Single(tree => tree.FilePath == path), two.SyntaxTrees.Single(tree => tree.FilePath == path));

        return !Global(was).SequenceEqual(Global(now), StringComparer.Ordinal) || new[] { (one, was), (two, now) }.Any(each => each.Item1.GetSemanticModel(each.Item2).GetDeclarationDiagnostics().Any(told => told.Severity == DiagnosticSeverity.Error))
            || !Written(one, was).SequenceEqual(Written(two, now), StringComparer.Ordinal)
            || new CSharpReach([new(path, Bound(one, was).Extract, Untold: false, [Surface(two, now)], [Build])]).Alone([new CSharpCompiled("Made.csproj", "net10.0", two, [], [], null)], tree => tree.FilePath)
            ? null : "leaves each declaration what it was, and asks other files";

        static IEnumerable<string> Global(SyntaxTree tree) => ((CompilationUnitSyntax)tree.GetRoot()).Usings.Where(given => given.GlobalKeyword.IsKind(SyntaxKind.GlobalKeyword)).Select(given => given.ToString());

        static IEnumerable<string> Written(CSharpCompilation compilation, SyntaxTree tree)
        {
            var model = compilation.GetSemanticModel(tree);
            return [.. tree.GetRoot().DescendantNodes().Where(node => node is MemberDeclarationSyntax or VariableDeclaratorSyntax { Parent.Parent: BaseFieldDeclarationSyntax })
                .Select(node => model.GetDeclaredSymbol(node)).OfType<ISymbol>().Select(symbol => $"{symbol.ToDisplayString(Whole)} {(symbol as IFieldSymbol)?.ConstantValue} {string.Join(',', (symbol as INamedTypeSymbol)?.Interfaces.Append(symbol is INamedTypeSymbol { BaseType: { } on } ? on : null).Select(each => each?.ToDisplayString(Whole)) ?? [])}")];
        }
    }

    /// <summary>What is wrong of the file at <paramref name="path"/> given another name, its text the same: that a file bound to nothing of it is asked, or one bound to it is not. Null where neither.</summary>
    private static string? Renamed(IReadOnlyDictionary<string, string> texts, string path)
    {
        const string Name = "Renamed.cs";
        var after = texts.ToDictionary(file => file.Key == path ? Name : file.Key, file => file.Value, StringComparer.Ordinal);
        var (one, two) = (Compiled(texts), Compiled(after));
        var held = one.SyntaxTrees.ToDictionary(tree => tree.FilePath, tree => Bound(one, tree).Extract, StringComparer.Ordinal);
        var (asked, partly) = (Asked(two, held, after.Keys, path, Name), one.SyntaxTrees.Where(tree => tree.FilePath != path && Parts(tree).Intersect(Parts(one.SyntaxTrees.Single(each => each.FilePath == path)), StringComparer.Ordinal).Any()).Select(tree => tree.FilePath).ToList());
        var bound = held.Where(file => file.Key != path && file.Value.References.Any(reference => reference.Targets!.Any(target => target.StartsWith(path + "@", StringComparison.Ordinal)))).Select(file => file.Key).ToList();

        return asked is null ? $"'{path}' given another name asks every file"
            : bound.Find(file => !asked.Contains(file)) is { } missed ? $"'{missed}' is bound to '{path}', given another name, and is not asked"
            : asked.FirstOrDefault(file => file != Name && !bound.Contains(file) && !partly.Contains(file) && held[file].Dynamic.Count == 0) is { } needless ? $"'{needless}' is bound to nothing of '{path}', given another name, and is asked"
            : null;

        static IEnumerable<string> Parts(SyntaxTree tree) => tree.GetRoot().DescendantNodes().OfType<TypeDeclarationSyntax>().Where(type => type.Modifiers.Any(SyntaxKind.PartialKeyword)).Select(type => type.Identifier.ValueText);
    }

    private static readonly SymbolDisplayFormat Whole = SymbolDisplayFormat.FullyQualifiedFormat.WithMemberOptions(SymbolDisplayMemberOptions.IncludeAccessibility | SymbolDisplayMemberOptions.IncludeContainingType | SymbolDisplayMemberOptions.IncludeModifiers | SymbolDisplayMemberOptions.IncludeParameters | SymbolDisplayMemberOptions.IncludeRef | SymbolDisplayMemberOptions.IncludeType)
        .WithParameterOptions(SymbolDisplayParameterOptions.IncludeType | SymbolDisplayParameterOptions.IncludeName | SymbolDisplayParameterOptions.IncludeParamsRefOut | SymbolDisplayParameterOptions.IncludeDefaultValue)
        .WithGenericsOptions(SymbolDisplayGenericsOptions.IncludeTypeParameters | SymbolDisplayGenericsOptions.IncludeTypeConstraints);

    /// <summary>How many files <see cref="Judged"/> was given beside those that moved, and how many of them were asked: what a search that asks every file would show.</summary>
    internal static (long Files, long Asked) Wide;

    /// <summary>
    /// The files the compiler binds otherwise once the file at <paramref name="path"/> is <paramref name="after"/>'s and not <paramref name="before"/>'s, that one apart, and those asked again for it: null where
    /// every one is, or where nothing is bound otherwise and none was looked for.
    /// </summary>
    private static (List<string> Otherwise, HashSet<string>? Asked) Judged(IReadOnlyDictionary<string, string> before, IReadOnlyDictionary<string, string> after, string path, out Dictionary<string, Binding> was, out Dictionary<string, Binding> now)
    {
        var (one, two) = (Compiled(before), Compiled(after));
        var held = was = one.SyntaxTrees.ToDictionary(tree => tree.FilePath, tree => Bound(one, tree), StringComparer.Ordinal);
        now = two.SyntaxTrees.ToDictionary(tree => tree.FilePath, tree => Bound(two, tree), StringComparer.Ordinal);
        var otherwise = now.Where(file => file.Key != path && !file.Key.EndsWith(".g.cs", StringComparison.Ordinal) && !file.Value.Said.SequenceEqual(held[file.Key].Said, StringComparer.Ordinal)).Select(file => file.Key).ToList();

        if (otherwise.Count == 0)
        {
            return (otherwise, null);
        }

        var paths = after.Keys;
        var asked = Asked(two, held.ToDictionary(file => file.Key, file => file.Value.Extract, StringComparer.Ordinal), paths, path);
        Interlocked.Add(ref Wide.Files, paths.Count(file => file != path));
        Interlocked.Add(ref Wide.Asked, asked?.Count(file => file != path) ?? paths.Count(file => file != path));
        return (otherwise, asked);
    }

    /// <summary>Whether a generator wrote <paramref name="tree"/>, by its name here: no file of the repository's.</summary>
    private static bool IsMade(SyntaxTree tree) => tree.FilePath.EndsWith(".g.cs", StringComparison.Ordinal);

    /// <summary>The files asked again of <paramref name="now"/>, where those at <paramref name="moved"/> changed since <paramref name="held"/> was bound; null where every one is.</summary>
    private static HashSet<string>? Asked(CSharpCompilation now, Dictionary<string, FileExtract> held, IEnumerable<string> files, params string[] moved)
    {
        var paths = files.ToHashSet(StringComparer.Ordinal);
        IReadOnlyList<CSharpReach.Seen> seen = [.. now.SyntaxTrees.Select(tree => new CSharpReach.Seen(IsMade(tree) ? null : tree.FilePath, moved.Contains(tree.FilePath) ? Surface(now, tree) : Surface(tree)))];
        var saying = held.ToDictionary(file => file.Key, file => ExtractBoundTo.Of(file.Value).Select(said => LinkKeyHash.Bound(said.Kind, said.Text)).ToHashSet(), StringComparer.Ordinal);
        var asked = Files(null);

        // Told which files' last bindings say what it asks, as a graph's lookups hold them, it takes the files it does by reading every one.
        Assert.Equal(asked?.Order(StringComparer.Ordinal), Files(keys => saying.Where(file => file.Value.Overlaps(keys)).Select(file => file.Key).ToHashSet(StringComparer.Ordinal))?.Order(StringComparer.Ordinal));
        return asked;

        HashSet<string>? Files(Func<IReadOnlyCollection<uint>, IReadOnlySet<string>?>? saying) => new CSharpReach([.. moved.Select(path => new CSharpReach.Moved(path, held.GetValueOrDefault(path), Untold: false, [.. seen.Where(file => file.Path == path).Select(file => file.Surface)], paths.Contains(path) ? [Build] : []))])
            .Files([new CSharpCompiled("Made.csproj", "net10.0", now, [], [], null)], seen, paths, paths, file => held.GetValueOrDefault(file), tree => IsMade(tree) ? null : tree.FilePath, TestContext.Current.CancellationToken, saying);
    }

    /// <summary>
    /// What a type holds decides a call that writes no name of it, wherever the compiler asks that (<see cref="CSharpQuestions"/>): each way it does, by the case that showed it. The call takes another method, by
    /// the compiler's own word, in a file that is asked, and one that puts no such question is not.
    /// </summary>
    [Theory]
    [InlineData("a constructor, by a constraint on a type inferred",
        "public class One { public One() { } }", "public class One { public One(int size) { } }",
        "static class Makes { public static One Make() => null; } static class Takes { public static void Take<T>(T one) where T : new() { } public static void Take<T>(T one, int more = 0) { } }",
        "Takes.Take(Makes.Make());")]
    [InlineData("a member required, by the same",
        "public class One { }", "public class One { public required int Size { get; set; } }",
        "static class Makes { public static One Make() => null; } static class Takes { public static void Take<T>(T one) where T : new() { } public static void Take<T>(T one, int more = 0) { } }",
        "Takes.Take(Makes.Make());")]
    [InlineData("a member required of a type built on it, by the same",
        "public class One { }", "public class One { public required int Size { get; set; } }",
        "public class Two : One { } static class Makes { public static Two Make() => null; } static class Takes { public static void Take<T>(T one) where T : new() { } public static void Take<T>(T one, int more = 0) { } }",
        "Takes.Take(Makes.Make());")]
    [InlineData("a member required of the base of a type written, by a constraint no parameter gives the type of",
        "public class One { }", "public class One { public required int Size { get; set; } }",
        "public class Two : One { } static class Takes { public static void Take(object one) { } public static void Take(int one) { } public static int Make<T>() where T : new() => 1; public static object Make<T>(int more = 0) => null; }",
        "Takes.Take(Takes.Make<Two>());")]
    [InlineData("a structure held no more by one it holds, which holds what is of a class as it did",
        "public struct One { public string Text; private Two _held; }", "public struct One { public string Text; }",
        "public struct Two { public One Of { get; set; } } static class Makes { public static Two Make() => default; } static class Takes { public static void Take<T>(T one) where T : unmanaged { } public static void Take<T>(T one, int more = 0) { } }",
        "Takes.Take(Makes.Make());", true)]
    [InlineData("a structure held now by one it holds, by the same",
        "public record struct One { public string Text; }", "public record struct One { public string Text; public Two Held { get; set; } }",
        "public struct Two { public One Of { get; set; } } static class Makes { public static Two Make() => default; } static class Takes { public static void Take<T>(T one) where T : unmanaged { } public static void Take<T>(T one, int more = 0) { } }",
        "Takes.Take(Makes.Make());", true)]
    [InlineData("one that held itself, by one that holds it",
        "public struct One { public string Text; private One? _held; }", "public struct One { public string Text; }",
        "public struct Two { public One Of { get; set; } } static class Makes { public static Two Make() => default; } static class Takes { public static void Take<T>(T one) where T : unmanaged { } public static void Take<T>(T one, int more = 0) { } }",
        "Takes.Take(Makes.Make());", true)]
    [InlineData("one of two that hold each other gone, by one that holds the other",
        "public struct Three { private One _held; }", "",
        "public struct One { public string Text; private Three _held; } public struct Two { public One Of { get; set; } } static class Makes { public static Two Make() => default; } static class Takes { public static void Take<T>(T one) where T : unmanaged { } public static void Take<T>(T one, int more = 0) { } }",
        "Takes.Take(Makes.Make());", true)]
    [InlineData("one that held itself through what it is made with",
        "public struct One { public string Text; private Of<One> _held; }", "public struct One { public string Text; }",
        "public struct Of<T> { private T _of; } public struct Two { public One Of { get; set; } } static class Makes { public static Two Make() => default; } static class Takes { public static void Take<T>(T one) where T : unmanaged { } public static void Take<T>(T one, int more = 0) { } }",
        "Takes.Take(Makes.Make());", true)]
    [InlineData("a member that hid one its base requires",
        "public class One : Two { public int Size { get; set; } }", "public class One : Two { }",
        "public class Two { public required int Size { get; set; } } static class Makes { public static One Make() => null; } static class Takes { public static void Take<T>(T one) where T : new() { } public static void Take<T>(T one, int more = 0) { } }",
        "Takes.Take(Makes.Make());", true)]
    [InlineData("a type in it that hides one the base of its base requires, by a type built on it",
        "public class One : Three { }", "public class One : Three { public class Size { } }",
        "public class Two { public required int Size; } public class Three : Two { } public class Four : One { } static class Makes { public static Four Make() => null; } static class Takes { public static void Take<T>(T one) where T : new() { } public static void Take<T>(T one, int more = 0) { } }",
        "Takes.Take(Makes.Make());", true)]
    [InlineData("what an alias of its file stands for, by a member of its type",
        "using L = N.One; public static class Makes { public static L Make() => null; }", "using L = M.One; public static class Makes { public static L Make() => null; }",
        "namespace N { public class One { } } namespace M { public class One { } } static class Takes { public static void Take(N.One one) { } public static void Take(M.One one) { } }",
        "Takes.Take(Makes.Make());")]
    [InlineData("the namespace a using directive of its file names, by the same",
        "using N; public static class Makes { public static One Make() => null; }", "using M; public static class Makes { public static One Make() => null; }",
        "namespace N { public class One { } } namespace M { public class One { } } static class Takes { public static void Take(N.One one) { } public static void Take(M.One one) { } }",
        "Takes.Take(Makes.Make());")]
    [InlineData("the same, in a namespace",
        "namespace P { using N; public static class Makes { public static One Held; } }", "namespace P { using M; public static class Makes { public static One Held; } }",
        "namespace N { public class One { } } namespace M { public class One { } } static class Takes { public static void Take(N.One one) { } public static void Take(M.One one) { } }",
        "Takes.Take(P.Makes.Held);")]
    [InlineData("a type whose members a using directive of its file brings, by a type written in it",
        "using static N.All; public static class Makes { public static One Make() => null; }", "using static M.All; public static class Makes { public static One Make() => null; }",
        "namespace N { public class All { public class One { } } } namespace M { public class All { public class One { } } } static class Takes { public static void Take(N.All.One one) { } public static void Take(M.All.One one) { } }",
        "Takes.Take(Makes.Make());")]
    [InlineData("a namespace named from the one it is written in",
        "namespace P { using N; public static class Makes { public static One Make() => null; } }", "namespace P { using M; public static class Makes { public static One Make() => null; } }",
        "namespace P.N { public class One { } } namespace P.M { public class One { } } static class Takes { public static void Take(P.N.One one) { } public static void Take(P.M.One one) { } }",
        "Takes.Take(P.Makes.Make());")]
    [InlineData("what a structure holds, by a type an alias of its file stands for",
        "using L = System.Int32; public struct One { private L _held; }", "using L = System.String; public struct One { private L _held; }",
        "static class Makes { public static One Make() => default; } static class Takes { public static void Take<T>(T one) where T : unmanaged { } public static void Take<T>(T one, int more = 0) { } }",
        "Takes.Take(Makes.Make());")]
    [InlineData("a type a using directive in a namespace brings by one of the whole project",
        "namespace P { using static X1; public static class Makes { public static One Make() => null; } }", "namespace P { using static X2; public static class Makes { public static One Make() => null; } }",
        "global using Q; namespace Q { public class X1 { public class One { } } public class X2 { public class One { } } } static class Takes { public static void Take(Q.X1.One one) { } public static void Take(Q.X2.One one) { } }",
        "Takes.Take(P.Makes.Make());")]
    [InlineData("the same, by an alias over the namespace",
        "using X1 = N.All; using X2 = M.All; namespace P { using static X1; public static class Makes { public static One Make() => null; } }", "using X1 = N.All; using X2 = M.All; namespace P { using static X2; public static class Makes { public static One Make() => null; } }",
        "namespace N { public class All { public class One { } } } namespace M { public class All { public class One { } } } static class Takes { public static void Take(N.All.One one) { } public static void Take(M.All.One one) { } }",
        "Takes.Take(P.Makes.Make());")]
    [InlineData("an alias of an alias, of which the one over the namespace alone is another",
        "using H = N; namespace P { using L = H.One; public static class Makes { public static L Make() => null; } }", "using H = M; namespace P { using L = H.One; public static class Makes { public static L Make() => null; } }",
        "namespace N { public class One { } } namespace M { public class One { } } static class Takes { public static void Take(N.One one) { } public static void Take(M.One one) { } }",
        "Takes.Take(P.Makes.Make());")]
    [InlineData("an alias of what a using directive over the namespace brings, that alone another",
        "using N; namespace P { using L = One; public static class Makes { public static L Make() => null; } }", "using M; namespace P { using L = One; public static class Makes { public static L Make() => null; } }",
        "namespace N { public class One { } } namespace M { public class One { } } static class Takes { public static void Take(N.One one) { } public static void Take(M.One one) { } }",
        "Takes.Take(P.Makes.Make());")]
    [InlineData("a namespace an alias over it names",
        "using H = N; namespace P { using H; public static class Makes { public static One Make() => null; } }", "using H = M; namespace P { using H; public static class Makes { public static One Make() => null; } }",
        "namespace N { public class One { } } namespace M { public class One { } } static class Takes { public static void Take(N.One one) { } public static void Take(M.One one) { } }",
        "Takes.Take(P.Makes.Make());")]
    [InlineData("a type an alias over the namespace names, by the types written in it",
        "using H = N.All; namespace P { using static H; public static class Makes { public static One Make() => null; } }", "using H = M.All; namespace P { using static H; public static class Makes { public static One Make() => null; } }",
        "namespace N { public class All { public class One { } } } namespace M { public class All { public class One { } } } static class Takes { public static void Take(N.All.One one) { } public static void Take(M.All.One one) { } }",
        "Takes.Take(P.Makes.Make());")]
    [InlineData("two blocks of one namespace whose using directives are given to each other",
        "namespace P { using N; public static class Makes { public static One Make() => null; } } namespace P { using M; public static class Other { public static One Make() => null; } }", "namespace P { using M; public static class Makes { public static One Make() => null; } } namespace P { using N; public static class Other { public static One Make() => null; } }",
        "namespace N { public class One { } } namespace M { public class One { } } static class Takes { public static void Take(N.One one) { } public static void Take(M.One one) { } }",
        "Takes.Take(P.Makes.Make());")]
    [InlineData("a type moved to another block of its namespace",
        "namespace P { using N; public static class Makes { public static One Make() => null; } } namespace P { using M; public class Other { } }", "namespace P { using N; } namespace P { using M; public class Other { } public static class Makes { public static One Make() => null; } }",
        "namespace N { public class One { } } namespace M { public class One { } } static class Takes { public static void Take(N.One one) { } public static void Take(M.One one) { } }",
        "Takes.Take(P.Makes.Make());")]
    [InlineData("a type written in the base of the one a path goes through",
        "using static N.D.In; public static class Makes { public static One Make() => null; }", "using static M.D.In; public static class Makes { public static One Make() => null; }",
        "namespace N { public class B { public class In { public class One { } } } public class D : B { } } namespace M { public class B { public class In { public class One { } } } public class D : B { } } static class Takes { public static void Take(N.B.In.One one) { } public static void Take(M.B.In.One one) { } }",
        "Takes.Take(Makes.Make());")]
    [InlineData("a using directive another build symbol gives",
        "#if ONE\nusing N;\n#else\nusing M;\n#endif\npublic static class Makes { public static One Make() => null; }", "#if !ONE\nusing N;\n#else\nusing M;\n#endif\npublic static class Makes { public static One Make() => null; }",
        "namespace N { public class One { } } namespace M { public class One { } } static class Takes { public static void Take(N.One one) { } public static void Take(M.One one) { } }",
        "Takes.Take(Makes.Make());")]
    [InlineData("what a tuple, an array and a list an alias stands for are of",
        "using L = System.Collections.Generic.List<(N.One, int)[]>; public static class Makes { public static L Make() => null; }", "using L = System.Collections.Generic.List<(M.One, int)[]>; public static class Makes { public static L Make() => null; }",
        "namespace N { public class One { } } namespace M { public class One { } } static class Takes { public static void Take(System.Collections.Generic.List<(N.One, int)[]> one) { } public static void Take(System.Collections.Generic.List<(M.One, int)[]> one) { } }",
        "Takes.Take(Makes.Make());")]
    [InlineData("the receiver of an extension's block",
        "using N; public static class Makes { extension(One one) { public int Near() => 1; } }", "using M; public static class Makes { extension(One one) { public int Near() => 1; } }",
        "namespace N { public class One { } } namespace M { public class One { } } static class More { public static int Near(this object one) => 2; }",
        "_ = new N.One().Near();")]
    [InlineData("a constructor, by a collection expression",
        "public class One : Two { public One(string name) { } }", "public class One : Two { public One(string name) { } public One() { } }",
        "public class Two : System.Collections.Generic.IEnumerable<int> { public void Add(int one) { } System.Collections.Generic.IEnumerator<int> System.Collections.Generic.IEnumerable<int>.GetEnumerator() => null; System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => null; } class Takes { public void Run(One one) { } } static class More { public static void Run(this Takes takes, Two two) { } }",
        "new Takes().Run([1, 2]);")]
    [InlineData("a constructor, by arguments listed for a collection",
        "public class One : Two { public One(string name) { } }", "public class One : Two { public One(string name) { } public One() { } }",
        "public class Two : System.Collections.Generic.IEnumerable<int> { public void Add(int one) { } System.Collections.Generic.IEnumerator<int> System.Collections.Generic.IEnumerable<int>.GetEnumerator() => null; System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => null; } class Takes { public void Run(params One one) { } } static class More { public static void Run(this Takes takes, int one, int two) { } }",
        "new Takes().Run(1, 2);", true)]
    [InlineData("what a collection is added to by, by the same",
        "public class One : Two { }", "public class One : Two { public void Add(int one) { } }",
        "public class Two : System.Collections.Generic.IEnumerable<int> { System.Collections.Generic.IEnumerator<int> System.Collections.Generic.IEnumerable<int>.GetEnumerator() => null; System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => null; } class Takes { public void Run(params One one) { } } static class More { public static void Run(this Takes takes, int one, int two) { } }",
        "new Takes().Run(1, 2);", true)]
    [InlineData("what a collection is added to by, by arguments listed for a constructor no name is written of",
        "public class One : Two { }", "public class One : Two { public void Add(int one) { } }",
        "public class Two : System.Collections.Generic.IEnumerable<int> { System.Collections.Generic.IEnumerator<int> System.Collections.Generic.IEnumerable<int>.GetEnumerator() => null; System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => null; } class Made { public Made(params One one) { } public Made(long one) { } } static class Takes { public static Made Held; }",
        "Takes.Held = new(1);", true)]
    [InlineData("what an extension adds to a collection by, by the same",
        "public static class One { public static void Add(this Two two, int one) { } }", "public static class One { }",
        "public class Two : System.Collections.Generic.IEnumerable<int> { System.Collections.Generic.IEnumerator<int> System.Collections.Generic.IEnumerable<int>.GetEnumerator() => null; System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => null; } class Made { public Made(params Two one) { } public Made(long one) { } } static class Takes { public static Made Held; }",
        "Takes.Held = new(1);", true)]
    [InlineData("what an extension adds to a collection by, gone with its class",
        "public static class One { public static void Add(this Two two, int one) { } }", "",
        "public class Two : System.Collections.Generic.IEnumerable<int> { System.Collections.Generic.IEnumerator<int> System.Collections.Generic.IEnumerable<int>.GetEnumerator() => null; System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => null; } class Made { public Made(params Two one) { } public Made(long one) { } } static class Takes { public static Made Held; }",
        "Takes.Held = new(1);", true)]
    [InlineData("what an extension's block adds to a collection by, by the same",
        "public static class One { extension(Two two) { public void Add(int one) { } } }", "public static class One { extension(Two two) { } }",
        "public class Two : System.Collections.Generic.IEnumerable<int> { System.Collections.Generic.IEnumerator<int> System.Collections.Generic.IEnumerable<int>.GetEnumerator() => null; System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => null; } class Made { public Made(params Two one) { } public Made(long one) { } } static class Takes { public static Made Held; }",
        "Takes.Held = new(1);", true)]
    [InlineData("a constructor, by an interpolated string a function gives",
        "[System.Runtime.CompilerServices.InterpolatedStringHandler] public class One { public One(int size, int holes, string more) { } public void AppendLiteral(string one) { } }",
        "[System.Runtime.CompilerServices.InterpolatedStringHandler] public class One { public One(int size, int holes) { } public void AppendLiteral(string one) { } }",
        "static class Takes { public static void Take(System.Func<One> one) { } public static void Take<T>(T one, int more = 0) { } }",
        "Takes.Take(() => $\"one\");")]
    [InlineData("a constructor, by a query's clause",
        "public class One : Two { public One() { } public One(string one) { } }", "public class One : Two { public One() { } public One(int one) { } }",
        "public class Two { public Two() { } public Two(int one) { } } class Bag { public Two Select(System.Func<int, Two> each) => null; public One Select(System.Func<int, One> each) => null; } static class Makes { public static Bag Make() => null; }",
        "_ = from one in Makes.Make() select new(1);")]
    [InlineData("a type come nearer than the one an extension's receiver was",
        "", "namespace App { public class Stream { } }",
        "public static class Other { public static int Twice(this object one) => 2; } namespace App { static class Near { extension(System.IO.Stream one) { public int Unread() => 1; } } } namespace App { using System.IO; static class Extending { extension(Stream one) { public int Twice() => 1; } } }",
        "_ = System.IO.File.OpenRead(\"one\").Twice();")]
    public void ACallDecidedByWhatATypeHolds_IsAskedAgain(string by, string before, string after, string rest, string call, bool wrong = false)
    {
        SortedDictionary<string, string> Texts(string moved) => new(StringComparer.Ordinal)
        {
            ["Moved.cs"] = moved,
            ["Rest.cs"] = rest,
            ["Uses.cs"] = $"namespace App {{ class Uses {{ void Go() {{ {call} }} }} }}",
            ["Others.cs"] = "class Others { object Go() => new Others(); }",
        };

        // The compiler refuses a list of arguments for a type no collection is made of where it is declared, and binds the calls of it all the same: so a tree between two edits stands.
        Assert.All(wrong ? [] : new[] { before, after }, moved => Assert.Empty(Compiled(Texts(moved)).GetDiagnostics(TestContext.Current.CancellationToken).Where(each => each.Severity == DiagnosticSeverity.Error)));

        var (otherwise, asked) = Judged(Texts(before), Texts(after), "Moved.cs", out _, out _);

        Assert.True(otherwise.Contains("Uses.cs", StringComparer.Ordinal), $"the compiler takes the same method: {by}");
        Assert.NotNull(asked);
        Assert.True(asked.Contains("Uses.cs"), $"the file is not asked: {by}");
        Assert.DoesNotContain("Others.cs", asked);
    }

    /// <summary>
    /// Each other constraint a type may meet is met by its own head or its bases', for which every file is asked: where a type meets it no more, or does now, the compiler takes another method in a file that names
    /// nothing that moved, and that file is asked. <c>notnull</c> refuses no method: the compiler warns of it.
    /// </summary>
    [Theory]
    [InlineData("struct", "public struct One { }", "public class One { }", "One")]
    [InlineData("class", "public class One { }", "public struct One { }", "One")]
    [InlineData("unmanaged", "public enum One { }", "public class One { }", "One")]
    [InlineData("new()", "public class One { }", "public abstract class One { }", "One")]
    [InlineData("Two", "public class One : Two { }", "public class One { }", "Three")]
    [InlineData("System.IDisposable", "public class One : System.IDisposable { public void Dispose() { } }", "public class One { public void Dispose() { } }", "Three")]
    [InlineData("allows ref struct", "public struct One { }", "public ref struct One { }", "One")]
    public void ATypeThatMeetsAConstraintNoMore_HasTheFileOfTheCallAsked_AndSoTheOtherWayRound(string constraint, string before, string after, string of)
    {
        var allows = constraint == "allows ref struct";
        SortedDictionary<string, string> Texts(string moved) => new(StringComparer.Ordinal)
        {
            ["Moved.cs"] = moved,
            ["Rest.cs"] = $"public class Two {{ }} {(of == "Three" ? "public class Three : One { }" : string.Empty)} static class Makes {{ public static {of} Make() => default; }} "
                + $"static class Takes {{ public static void Take<T>(T one) where T : {(allows ? "struct" : constraint)} {{ }} public static void Take<T>(T one, int more = 0) {(allows ? "where T : allows ref struct" : string.Empty)} {{ }} }}",
            ["Uses.cs"] = "class Uses { void Go() { Takes.Take(Makes.Make()); } }",
        };

        foreach (var (one, other) in new[] { (before, after), (after, before) })
        {
            var (otherwise, asked) = Judged(Texts(one), Texts(other), "Moved.cs", out _, out _);

            Assert.Contains("Uses.cs", otherwise);
            Assert.True(asked is null || asked.Contains("Uses.cs"), $"the file is not asked: {constraint}");
        }
    }

    /// <summary>
    /// A structure that lists others of its own, or is held by one it names in its code alone, holds none of them: what moved of it, where it holds what is of a class as it did, asks no file that hands on one that
    /// holds it. Nor does a member of a name no base requires.
    /// </summary>
    [Theory]
    [InlineData("public struct One { public string Text; public System.Collections.Generic.List<One> All; public int Size; public Two Made() => default; }", "public struct One { public string Text; public System.Collections.Generic.List<One> All; public long Size; public Two Made() => default; }")]
    [InlineData("public class One : Three { public int Size; }", "public class One : Three { public long Size; }")]
    public void WhatMovedOfATypeThatMeetsAsItDid_AsksNoFileThatHandsItOn(string before, string after)
    {
        SortedDictionary<string, string> Texts(string moved) => new(StringComparer.Ordinal)
        {
            ["Moved.cs"] = moved,
            ["Rest.cs"] = "public class Three { public required int Other; } public struct Two { public One Of; } static class Makes { public static Two Make() => default; public static One Give() => default; }",
            ["Takes.cs"] = "static class Takes { public static void Take<T>(T one) where T : unmanaged { } public static void Give<T>(T one) where T : new() { } public static void Give<T>(T one, int more = 0) { } public static void Take<T>(T one, int more = 0) { } }",
            ["Uses.cs"] = "class Uses { void Go(One one) { Say(one.Size); } void Say(int one) { } void Say(long one) { } }",
            ["Others.cs"] = "class Others { void Go() { Takes.Take(Makes.Make()); Takes.Give(Makes.Give()); } }",
        };

        var (otherwise, asked) = Judged(Texts(before), Texts(after), "Moved.cs", out _, out _);

        Assert.Equal(["Uses.cs"], otherwise);
        Assert.NotNull(asked);
        Assert.DoesNotContain("Others.cs", asked);
    }

    /// <summary>
    /// A type that comes, goes or moves where a constructor takes a value of it leaves whether that constructor's type has one of no arguments as it was: a file that hands on a value of the type to a method that asks for one is
    /// not asked. Red where a constructor there as it was is taken to answer what one come or gone does, which asks most files of a project for a type of it given another file.
    /// </summary>
    [Theory]
    [InlineData("", "public class One { }", "public class Two { public Two(One one) { } }")]
    [InlineData("public class One { }", "", "public class Two { public Two(One one) { } }")]
    [InlineData("", "public class One { }", "public class Two { public Two() { } public Two(One one) { } }")]
    [InlineData("", "public class One { }", "public class Two(One one) { public object Of() => one; }")]
    [InlineData("", "public class One { }", "public record Two(One One);")]
    [InlineData("", "public class One { }", "public struct Two { public Two(One one) { } }")]
    [InlineData("public class One { }", "", "public struct Two { public Two(One one) { } }")]
    [InlineData("", "public class One { }", "public class Base { public Base(One one = null) { } } public class Two : Base { }")]
    public void ATypeAConstructorTakes_AsksNoFileThatHandsOnWhatTheConstructorMakes(string before, string after, string two)
    {
        SortedDictionary<string, string> Texts(string moved) => new(StringComparer.Ordinal)
        {
            ["Moved.cs"] = "public class Moved { } " + moved,
            ["Rest.cs"] = two + " static class Makes { public static Two Make() => default; } static class Takes { public static void Give<T>(T one) where T : new() { } public static void Give<T>(T one, int more = 0) { } }",
            ["Uses.cs"] = "class Uses { One _one; }",
            ["Others.cs"] = "class Others { void Go() { Takes.Give(Makes.Make()); } }",
        };

        var (otherwise, asked) = Judged(Texts(before), Texts(after), "Moved.cs", out _, out _);

        Assert.Equal(["Rest.cs", "Uses.cs"], otherwise.Order(StringComparer.Ordinal));
        Assert.NotNull(asked);
        Assert.Empty(otherwise.Except(asked, StringComparer.Ordinal));
        Assert.DoesNotContain("Others.cs", asked);
    }

    /// <summary>
    /// What does change whether a type has a constructor of no arguments that requires none given asks each file that hands on a value of it, or writes it where one is asked for, though a type its constructors take comes, or
    /// goes, with it: one of no arguments come or gone, a member it or its base requires, a mark by which one requires none, whatever kind of type it is and whether a constructor is written, a record's own or a base's called
    /// with no word of it.
    /// </summary>
    /// <param name="by">What changes it.</param>
    /// <param name="before">The file that moves, as it was.</param>
    /// <param name="after">As it is, with the type a constructor takes come.</param>
    /// <param name="rest">What no change touches.</param>
    [Theory]
    [InlineData("one of no arguments comes", "public class Two { public Two(One one) { } }", "public class One { } public class Two { public Two(One one) { } public Two() { } }", "")]
    [InlineData("one of no arguments beside a head's", "public class Two(One one) { object _of = one; }", "public class One { } public class Two(One one) { object _of = one; public Two() : this(null) { } }", "")]
    [InlineData("one of no arguments beside a record's", "public record Two(One One);", "public class One { } public record Two(One One) { public Two() : this((One)null) { } }", "")]
    [InlineData("the last of them goes", "public class Two { }", "public class One { } public class Two { public Two(One one) { } }", "")]
    [InlineData("one is hidden", "public class Two { public Two() { } public Two(One one) { } }", "public class One { } public class Two { protected Two() { } public Two(One one) { } }", "")]
    [InlineData("a member is required", "public class Two { public Two() { } }", "public class One { } public class Two { public Two() { } public required One Size; }", "")]
    [InlineData("a structure's member is required", "public struct Two { public Two(One one) { } }", "public class One { } public struct Two { public Two(One one) { } public required One Size; }", "")]
    [InlineData("a mark comes", "public class Two { public Two() { } public required One Size; }",
        "public class One { } public class Two { [System.Diagnostics.CodeAnalysis.SetsRequiredMembers] public Two() { } public required One Size; }", "")]
    [InlineData("a base requires a member", "public class Base { public Base(One one = null) { } }", "public class One { } public class Base { public Base(One one = null) { } public required int Size; }", "public class Two : Base { }")]
    [InlineData("a base that requires comes", "", "public class One { } public class Base { public Base(One one = null) { } public required int Size; }", "public class Two : Base { }")]
    public void WhatChangesWhetherATypeIsMadeOfNoArguments_AsksTheFilesThatHandItOnOrWriteIt(string by, string before, string after, string rest)
    {
        SortedDictionary<string, string> Texts(string moved) => new(StringComparer.Ordinal)
        {
            ["Moved.cs"] = moved,
            ["Rest.cs"] = rest + " static class Makes { public static Two Make() => default; }"
                + " static class Takes { public static void Give<T>(T one) where T : new() { } public static void Give<T>(T one, int more = 0) { } public static T Made<T>() where T : new() => new T(); public static T Made<T>(int more = 0) => default; }",
            ["Hands.cs"] = "class Hands { void Go() { Takes.Give(Makes.Make()); } }",
            ["Writes.cs"] = "class Writes { void Go() { _ = Takes.Made<Two>(); _ = System.Activator.CreateInstance<Two>(); } }",
        };

        foreach (var (one, other) in new[] { (before, after), (after, before) })
        {
            var (otherwise, asked) = Judged(Texts(one), Texts(other), "Moved.cs", out _, out _);

            Assert.True(otherwise.Contains("Hands.cs", StringComparer.Ordinal) && otherwise.Contains("Writes.cs", StringComparer.Ordinal), $"the compiler takes the same method: {by}");
            Assert.True(asked is null || !otherwise.Except(asked, StringComparer.Ordinal).Any(), $"a file is not asked: {by}: {string.Join(", ", otherwise.Except(asked ?? [], StringComparer.Ordinal))}");
        }
    }

    /// <summary>
    /// But the one mark by which a constructor of no arguments requires nothing given: where a type comes that its name is of now, the constructor does no more, and a file that hands on a value of its type takes another
    /// method. That file is asked, though it names none of them.
    /// </summary>
    [Theory]
    [InlineData("", "")]
    [InlineData("using Sets = SetsRequiredMembersAttribute; ", "Sets")]
    public void ATypeThatTakesTheNameOfAConstructorsMark_HasTheFileThatHandsOnWhatItMakesAsked(string alias, string mark)
    {
        SortedDictionary<string, string> Texts(string moved) => new(StringComparer.Ordinal)
        {
            ["Moved.cs"] = moved,
            ["Rest.cs"] = "using System.Diagnostics.CodeAnalysis; namespace N { " + alias + $"public class Two {{ [{(mark.Length == 0 ? "SetsRequiredMembers" : mark)}] public Two() {{ }} public required int Size; }} }}",
            ["Makes.cs"] = "static class Makes { public static N.Two Make() => default; } static class Takes { public static void Give<T>(T one) where T : new() { } public static void Give<T>(T one, int more = 0) { } }",
            ["Others.cs"] = "class Others { void Go() { Takes.Give(Makes.Make()); } }",
        };

        var (otherwise, asked) = Judged(Texts("namespace N { public class Far { } }"), Texts("namespace N { public class SetsRequiredMembersAttribute : System.Attribute { } }"), "Moved.cs", out _, out _);

        Assert.Contains("Others.cs", otherwise);
        Assert.True(asked is null || asked.Contains("Others.cs"));
    }

    /// <summary>A using directive that leaves each name a declaration of its file writes what it was moves none, whatever it brings: an edit of a body that needs one, or one no code needs taken out, binds its file alone.</summary>
    [Theory]
    [InlineData("", "using System.Text; ", true)]
    [InlineData("using System; using System.Text; ", "using System.Text; using System; ", true)]
    [InlineData("using L = System.Text.StringBuilder; ", "using L = System.String; ", true)]
    [InlineData("using N; ", "", true)]
    [InlineData("using System; ", "", true)]
    [InlineData("using static N.All; ", "", true)]
    [InlineData("using N; ", "using K = N.All; ", true)]
    [InlineData("", "using R; ", false)]
    [InlineData("using R; ", "", false)]
    public void AUsingDirectiveNoDeclarationNeeds_MovesNone(string before, string after, bool alone)
    {
        var (one, two) = (Compiled(Texts(before)), Compiled(Texts(after)));
        var tree = two.SyntaxTrees.Single(each => each.FilePath == "Moved.cs");
        var reach = new CSharpReach([new("Moved.cs", Bound(one, one.SyntaxTrees.Single(each => each.FilePath == "Moved.cs")).Extract, Untold: false, [Surface(two, tree)], [Build])]);

        Assert.Equal(alone, reach.Alone([new CSharpCompiled("Made.csproj", "net10.0", two, [], [], null)], each => each.FilePath));

        static SortedDictionary<string, string> Texts(string usings) => new(StringComparer.Ordinal)
        {
            ["Moved.cs"] = usings + "namespace N { public class Moved : Two { public Two Give(One one, Far far) => null; public String Say() => null; } }",
            ["Rest.cs"] = "global using System; public class Two { } namespace N { public class One { } public class All { public class Unsaid { } } } namespace R { public class Far { } }",
        };
    }

    /// <summary>
    /// A member that comes to a type is looked up on what is of the type: of the files that write its name each is asked but one the compiler proves untouched, every place of it that writes the name being looked up on
    /// another type, however many write it. A text asks a file that says the type too, and a private member the files of its type and those with such a text alone. Red where each file that writes the name is asked, or where one the compiler binds
    /// otherwise is not.
    /// </summary>
    /// <param name="moved">What comes to the type.</param>
    /// <param name="asked">The files asked beside its own.</param>
    [Theory]
    [InlineData("public int Of(int one) => 1;", "Cited.cs", "Extended.cs", "Sourced.cs", "Under.cs")]
    [InlineData("private static int Of(string one) => 1;", "Cited.cs", "Sourced.cs", "Under.cs")]
    [InlineData("public int Any(System.Func<int, bool> one) => 1;", "Outside.cs", "Under.cs")]
    [InlineData("private sealed class Of { }", "Cited.cs", "Extended.cs", "Sourced.cs", "Under.cs")]
    [InlineData("public static int Of(int one) => 1;", "Cited.cs", "Extended.cs", "Sourced.cs", "Static.cs", "Under.cs")]
    public void AMemberThatComesToAType_AsksTheFilesItIsLookedUpIn_AndNoOtherThatWritesItsName(string moved, params string[] asked)
    {
        SortedDictionary<string, string> Texts(string more) => new(StringComparer.Ordinal)
        {
            ["Moved.cs"] = $"public class Moved : System.Collections.Generic.List<int> {{ {more} }}",
            ["Under.cs"] = "public class Under : Moved { int Go() => Far.Of(1); }",
            ["Rest.cs"] = "public static class Adds { public static int Of(this Moved on, long one) => 2; } public static class Far { public static int Of(int one) => 3; public static int Any() => 3; } public static class Holds { public static Moved Held; }",
            ["Extended.cs"] = "class Extended { int Go() => Holds.Held.Of(1); }",
            ["Outside.cs"] = "using System.Linq; class Outside { bool Go() => Holds.Held.Any(one => true); }",
            ["Static.cs"] = $"using static {(more.Contains("static int Of(int", StringComparison.Ordinal) ? "Moved" : "Far")}; class Static {{ int Go() => Of(1); }}",
            ["Others.cs"] = "class Others { public int Of; public int Any; int Go() => Far.Of(1) + Far.Any() + Of; }",
            ["Tries.cs"] = "class Tries { System.Func<Others, int> Go = one => one.Any + one.Of; }",
            ["Cited.cs"] = "class Cited { [System.Obsolete(Texts.Named)] void Go() { } }",
            ["Sourced.cs"] = "class Sourced { [System.Obsolete(\"Of Under\")] void Go() { } }",
            ["Texts.cs"] = "class Texts { [System.Obsolete(\"Of Any\")] void Go() { } public const string Named = \"Of\"; }",
            ["Apart.cs"] = "class Apart { System.Func<Others, int> Go = one => one.Any; object Other() => Holds.Held; }",
            ["Reads.cs"] = "class Reads { int Go() { var one = new Others(); return one.Of; } }",
        };

        var (before, after) = (Texts(string.Empty), Texts(moved));
        before["Static.cs"] = after["Static.cs"];
        var now = Compiled(after);
        var one = Compiled(before);
        var found = Asked(now, one.SyntaxTrees.ToDictionary(tree => tree.FilePath, tree => Bound(one, tree).Extract, StringComparer.Ordinal), after.Keys, "Moved.cs");

        Assert.Equal(asked, found!.Where(path => path != "Moved.cs").Order(StringComparer.Ordinal));
        Assert.Empty(Judged(before, after, "Moved.cs", out _, out _).Otherwise.Except(found!, StringComparer.Ordinal));
    }

    /// <summary>
    /// A method that takes a value apart, come to a type, asks each file that takes a value of the type apart, in whatever part of a tuple it stands, and none that takes a tuple apart, written with parts of no type of
    /// their own or not, or a value of another type. Red where a file is asked for a tuple alone, or where one the compiler binds otherwise is not.
    /// </summary>
    /// <param name="come">What comes to the type: a method, or two of which the compiler takes neither.</param>
    [Theory]
    [InlineData("public void Deconstruct(out int one, out object two) { one = 1; two = null; }")]
    [InlineData("public void Deconstruct(out int one, out object two) { one = 1; two = null; } public void Deconstruct(out object one, out int two) { one = null; two = 1; }")]
    public void AMethodThatTakesATypeApart_AsksNoFileThatTakesATupleApartAlone(string come)
    {
        SortedDictionary<string, string> Texts(string more) => new(StringComparer.Ordinal)
        {
            ["Moved.cs"] = $"public class Moved {{ {more} }}",
            ["Rest.cs"] = "public static class Holds { public static Moved Held; } public record Pair(int One, object Two); public interface IParts { void Deconstruct(out int one, out object two); } public static class Adds { public static void Deconstruct(this Moved on, out int one, out object two) { one = 1; two = null; } }",
            ["Given.cs"] = "class Given { int _one; object _two; void Go() { (_one, _two) = (1, null); ((_one, _two), _) = ((2, null), Holds.Held); (_one, _two) = new Pair(1, null); foreach (var (one, two) in new System.Collections.Generic.List<Pair>()) { } } }",
            ["Matched.cs"] = "class Matched { int Go(bool on, object of) => (on, of) switch { (true, null) => 1, (_, { } some) => 2, var (_, _) => 3 }; bool Is(Pair of) => of is (1, null) && (of, Holds.Held) is ((1, _), { }) && of is var (_, _) && (1, of) is var (_, (_, _)); }",
            ["AGiven.cs"] = "class AGiven { int _one; object _two; void Go() { (_, (_one, _two)) = (1, Holds.Held); } }",
            ["AMatched.cs"] = "class AMatched { bool Go() => (1, Holds.Held) is (1, (1, null)); }",
            ["AMatchedEach.cs"] = "class AMatchedEach { bool Go<T>(T one) where T : Moved, IParts => (one, 1) is ((_, _), 1); }",
            ["AGivenEach.cs"] = "class AGivenEach { int _one; object _two; void Go<T>(T one) where T : Moved, IParts { ((_one, _two), _) = (one, 1); } }",
            ["ALoopedEach.cs"] = "class ALoopedEach { void Go<T>(System.Collections.Generic.List<T> all) where T : Moved, IParts { foreach (var (one, two) in all) { } } }",
            ["AVaried.cs"] = "class AVaried { bool Go() => Holds.Held is var (_, _); }",
            ["AVariedArm.cs"] = "class AVariedArm { int Go() => Holds.Held switch { var (_, _) => 1 }; }",
            ["AVariedPart.cs"] = "class AVariedPart { bool Go() => (Holds.Held, 1) is (var (_, _), 1); }",
            ["AVariedWithin.cs"] = "class AVariedWithin { bool Go() => (Holds.Held, 1) is var ((_, _), _); }",
            ["ATried.cs"] = "class ATried { static int Take(System.Func<Moved, bool> one) => 1; static int Take(System.Func<Pair, bool> one, int more = 0) => 2; int Go() => Take(one => one is (1, null)); }",
        };

        var (before, after) = (Texts(string.Empty), Texts(come));
        var one = Compiled(before);
        var found = Asked(Compiled(after), one.SyntaxTrees.ToDictionary(tree => tree.FilePath, tree => Bound(one, tree).Extract, StringComparer.Ordinal), after.Keys, "Moved.cs");

        Assert.Equal([.. after.Keys.Where(path => path is ['A', ..])], found!.Where(path => path != "Moved.cs").Order(StringComparer.Ordinal));
        Assert.Equal([.. after.Keys.Where(path => path is ['A', ..])], Judged(before, after, "Moved.cs", out _, out _).Otherwise.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Code given to a call the compiler reads for more than one type is asked where a member come to one of those has it read for another, though what it is bound to then is no member of that type and what it was bound to is none
    /// either; and code each overload is given the same types for is not, nor one within a value given to a call of many. Red where the first is taken for untouched, or where the second is asked.
    /// </summary>
    [Fact]
    public void CodeReadForMoreThanOneType_IsAskedWhereAMemberComeHasItReadForAnother()
    {
        static SortedDictionary<string, string> Texts(string more) => new(StringComparer.Ordinal)
        {
            ["Moved.cs"] = $"public class Moved {{ {more} }}",
            ["Rest.cs"] = "public class Pair { public bool Far() => true; } public static class Adds { public static bool Far(this Moved on) => true; }"
                + " public static class Takes { public static int Take(System.Func<Moved, bool> one) => 1; public static int Take(System.Func<Pair, bool> one, int more = 0) => 2;"
                + " public static int Only(System.Func<Pair, bool> one) => 1; public static int Only(System.Func<Pair, int> one) => 2; public static int Only(System.Func<Moved, int, bool> one) => 3; public static int Only(int one, int two = 0) => 4; }"
                + " public class Made { public Made(System.Func<Moved, bool> one) { } public Made(System.Func<Pair, bool> one, int more = 0) { } }",
            ["Called.cs"] = "class Called { int Go() => Takes.Take(one => one.Far()); }",
            ["Created.cs"] = "class Created { object Go() => new Made(one => one.Far()); }",
            ["Alone.cs"] = "class Alone { int Go() => Takes.Only(one => one.Far()); }",
            ["Listed.cs"] = "using System.Linq; class Listed { int Go(System.Collections.Generic.List<Pair> of) => System.Math.Max(of.Where(one => one.Far()).Select(one => one.Far()).Count(one => one), of.Sum(one => one.Far() ? 1 : 2)); }",
        };

        var (before, after) = (Texts(string.Empty), Texts("public string Far() => null;"));
        var one = Compiled(before);
        var found = Asked(Compiled(after), one.SyntaxTrees.ToDictionary(tree => tree.FilePath, tree => Bound(one, tree).Extract, StringComparer.Ordinal), after.Keys, "Moved.cs");

        Assert.Equal(["Called.cs", "Created.cs"], Judged(before, after, "Moved.cs", out _, out _).Otherwise.Order(StringComparer.Ordinal));
        Assert.Equal(["Called.cs", "Created.cs"], found!.Where(path => path != "Moved.cs").Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A constant another file's is given the value of, through two files more, moves the call the last is handed to, and a text that names the one between beside its type is asked: neither names the type that moved.
    /// </summary>
    [Fact]
    public void AConstantThroughFilesThatNameOnlyTheNext_IsFollowedToItsEnd()
    {
        static SortedDictionary<string, string> Texts(int value) => new(StringComparer.Ordinal)
        {
            ["Moved.cs"] = $"public static class A {{ public const int K = {value.ToString(CultureInfo.InvariantCulture)}; }}",
            ["Next.cs"] = "public static class U { public const int Size = A.K; }",
            ["Third.cs"] = "public static class V { public const int Reach = U.Size; }",
            ["Fourth.cs"] = "public class X : Y { } public class Y { public const int Width = V.Reach; }",
            ["Over.cs"] = "public static class Over { public static int Take(byte one) => 1; public static object Take(long one) => null; }",
            ["Third.Uses.cs"] = "class UsesThird { void Go() => Over.Take(V.Reach); }",
            ["Fourth.Uses.cs"] = "class UsesFourth { void Go() => Over.Take(X.Width); }",
            ["Texts.cs"] = "class Texts { [System.Obsolete(\"Size\"), System.Diagnostics.DebuggerTypeProxy(typeof(U))] void Go() { } }",
            ["Others.cs"] = "class Others { [System.Obsolete(\"Size\")] int Size; int Far => Size; }",
        };

        var (otherwise, asked) = Judged(Texts(1), Texts(1000), "Moved.cs", out _, out _);

        Assert.Equal(["Fourth.Uses.cs", "Third.Uses.cs"], otherwise.Order(StringComparer.Ordinal));
        Assert.NotNull(asked);
        Assert.Empty(new[] { "Next.cs", "Third.cs", "Fourth.cs", "Third.Uses.cs", "Fourth.Uses.cs", "Texts.cs" }.Except(asked, StringComparer.Ordinal));
        Assert.DoesNotContain("Others.cs", asked);
    }

    /// <summary>
    /// Code tried for several types and given to what makes a value with no word of its type is asked where what takes it is bound otherwise, though its file names neither that nor the type that moved.
    /// </summary>
    [Fact]
    public void CodeGivenToAValueOfNoTypeWritten_IsAskedByWhatTakesTheValue()
    {
        static SortedDictionary<string, string> Texts(string more) => new(StringComparer.Ordinal)
        {
            ["Moved.cs"] = $"public class Moved {{ {more} }}",
            ["Rest.cs"] = "public class Taker { public Taker(System.Func<Moved, int> one) { } public Taker(System.Func<Others, int> one, int more = 0) { } } public class Others { public int Of; } public static class Box { public static void Set(Taker one) { } }",
            ["Uses.cs"] = "class Uses { void Go() => Box.Set(new(one => one.Of)); }",
        };

        var (otherwise, asked) = Judged(Texts(string.Empty), Texts("public int Of;"), "Moved.cs", out _, out _);

        Assert.Equal(["Uses.cs"], otherwise);
        Assert.Contains("Uses.cs", asked!);
    }

    /// <summary>
    /// What a name is bound to may be declared by no file of the repository's, or taken by a constructor no file writes the name of: a call of a generator's method another now answers better, one of an equality the
    /// compiler made of a record that writes its own now, code given to the constructor of a base in a part that does not name it, a type nested in a library's that one of its name hides now, and a member an interface
    /// has of every object. Red where such a file is not asked.
    /// </summary>
    [Theory]
    [InlineData("a generator's", "public partial class Moved {  }", "public partial class Moved { public int Tell(string one) => 1; }", "class Uses { int Go(Moved one) => one.Tell(\"\"); }")]
    [InlineData("the compiler's", "public record Moved(int A);", "public record Moved(int A) { public virtual bool Equals(Moved other) => true; }", "class Uses { bool Go(Moved one, Moved two) => one.Equals(two); }")]
    [InlineData("a base's constructor", "public class Moved { }", "public class Moved { public void Off() { } }", "partial class Sub { public Sub() : base(one => one.Off()) { } }")]
    [InlineData("a library's type", "public class Moved : System.Environment.Held { }", "public class Moved : System.Environment.Held { }", "class Uses { }", false)]
    [InlineData("a record's of what it holds", "public class Moved { }", "public class Moved { public override string ToString() => null; }", "record Uses((int, Moved)? One);")]
    [InlineData("a structure's of what it holds", "public class Moved { }", "public class Moved { public override bool Equals(object one) => true; }", "struct Uses { Moved One; }")]
    [InlineData("a text's of a value put in it", "public class Moved { }", "public class Moved { public override string ToString() => null; }", "class Uses { string Go(Moved one) => \"\" + one; string To(Moved one) => $\"{one}\"; }")]
    [InlineData("a call's that makes a text of many", "public class Moved { }", "public class Moved { public override string ToString() => null; }", "class Uses { string Go(System.Collections.Generic.List<Moved> all) => string.Join(\", \", all); }")]
    [InlineData("an object's", "public interface Moved { }", "public interface Moved { bool Equals(object one, int more = 0); bool Equals(string one); }", "class Uses { bool Go(Moved one) => one.Equals(\"\"); }")]
    public void ABindingToWhatNoFileDeclares_IsAsked(string what, string before, string after, string uses, bool moves = true)
    {
        Assert.NotEmpty(what);
        SortedDictionary<string, string> Texts(string moved) => new(StringComparer.Ordinal)
        {
            ["Moved.cs"] = moved,
            ["Moved.g.cs"] = moved.Contains("partial", StringComparison.Ordinal) ? "public partial class Moved { public int Tell(object one) => 1; }" : "",
            ["Rest.cs"] = "public class Other { public void Off() { } } public class Holder { public Holder(System.Action<Moved> one) { } public Holder(System.Action<Other> one, int more = 0) { } } partial class Sub : Holder { }",
            ["Uses.cs"] = uses,
        };

        var (otherwise, asked) = Judged(Texts(before), Texts(after), "Moved.cs", out _, out _);

        Assert.Equal(moves ? ["Uses.cs"] : [], otherwise);
        Assert.True(!moves || asked!.Contains("Uses.cs"));
    }

    /// <summary>
    /// A file given another name, or written as two, its declarations what they were, has the files bound to it asked and no other: not one that writes a name of it bound to another, nor every one for what a type is
    /// built on, for an operator or for what is said of the whole project. One a text of names a member there is asked too, and one that declares another part of a type there.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFileGivenAnotherName_HasTheFilesBoundToItAsked_AndNoOther(bool split)
    {
        const string Usings = "using System.Text; using N; ";
        string[] parts =
        [
            "[System.Obsolete] public partial class One : Two, System.IDisposable { static One() { } public One() { } public static implicit operator int(One one) => 1; public Two Give(StringBuilder one) => null; public void Dispose() { } }",
            "public struct Cell { public One Held; } public class Marked : System.Attribute { public Marked(int one) { } } public enum Sizes { Small, Large = 4 }",
        ];
        SortedDictionary<string, string> before = new(StringComparer.Ordinal)
        {
            ["Moved.cs"] = "global using G = System.Text.Rune; " + Usings + parts[0] + parts[1],
            ["Rest.cs"] = "namespace N { public class Two { } public class Three { public void Give() { } } }",
            ["Bound.cs"] = "class Bound { object Go() => new One().Give(null); }",
            ["Cells.cs"] = "class Cells { object Go() => new Cell().Held; }",
            ["Parts.cs"] = "public partial class One { }",
            ["Texts.cs"] = "class Texts { [System.Obsolete(\"Give\")] void Go() { } }",
            ["Names.cs"] = "class Names { int Give = 1; void Go(N.Three one) => one.Give(); }",
            ["Others.cs"] = "class Others { int Go() => 1 + 1; G Rune() => default; }",
        };
        SortedDictionary<string, string> after = new(before, StringComparer.Ordinal);
        after.Remove("Moved.cs");
        after["New.cs"] = "global using G = System.Text.Rune; " + Usings + parts[0] + (split ? string.Empty : parts[1]);

        if (split)
        {
            after["Other.cs"] = "using N; " + parts[1];
        }

        var (one, two) = (Compiled(before), Compiled(after));
        Assert.Empty(two.GetDiagnostics(TestContext.Current.CancellationToken).Where(each => each.Severity == DiagnosticSeverity.Error));
        var held = one.SyntaxTrees.ToDictionary(tree => tree.FilePath, tree => Bound(one, tree).Extract, StringComparer.Ordinal);

        var asked = Asked(two, held, after.Keys, ["Moved.cs", "New.cs", .. split ? new[] { "Other.cs" } : []]);

        Assert.NotNull(asked);
        Assert.Equal(["Bound.cs", "Cells.cs", "Parts.cs", "Texts.cs"], asked.Except(["Moved.cs", "New.cs", "Other.cs"]).Order(StringComparer.Ordinal));
    }

    /// <summary>What a name means is of the library that declares it: two of one whole name, told apart by the alias each library is given alone, are two - of two libraries, or of two versions of one.</summary>
    [Theory]
    [InlineData("First", "Second", "1.0")]
    [InlineData("First", "First", "2.0")]
    public void ATypeOfAnotherLibraryOfItsName_IsAnother(string one, string other, string version)
    {
        MetadataReference[] libraries = [Written(one, "1.0", "first"), Written(other, version, "second")];

        Assert.NotEqual(Told("first"), Told("second"));
        Assert.Equal(Told("first"), Told("first"));

        string Told(string of)
        {
            var compilation = Compiled(new Dictionary<string, string> { ["Moved.cs"] = $"extern alias first; extern alias second; using L = {of}::N.O.One; class Moved {{ L Held; }}" }).AddReferences(libraries);
            Assert.Empty(compilation.GetDiagnostics(TestContext.Current.CancellationToken).Where(each => each.Severity == DiagnosticSeverity.Error));
            return Held(compilation);
        }

        static MetadataReference Written(string name, string version, string alias)
        {
            using var written = new MemoryStream();

            // Two of one name are referenced side by side where each says whose it is.
            var signed = Library.WithPublicSign(true).WithCryptoPublicKey([.. typeof(object).Assembly.GetName().GetPublicKey()!]);
            Assert.True(CSharpCompilation.Create(name, [CSharpSyntaxTree.ParseText($"[assembly: System.Reflection.AssemblyVersion(\"{version}\")] namespace N.O {{ public class One {{ }} }}", cancellationToken: TestContext.Current.CancellationToken)], References, signed).Emit(written, cancellationToken: TestContext.Current.CancellationToken).Success);
            return MetadataReference.CreateFromImage(written.ToArray(), new MetadataReferenceProperties(aliases: [alias]));
        }
    }

    /// <summary>The version a build gives the sources' own assembly is no meaning of a name: one another version is given leaves each declaration what it was.</summary>
    [Fact]
    public void TheVersionOfTheSourcesOwnAssembly_IsNoMeaningOfAName()
    {
        Assert.Equal(Told("1.0"), Told("2.0"));

        static string Told(string version) => Held(Compiled(new Dictionary<string, string>
        {
            ["Moved.cs"] = "class Moved { One Held; }",
            ["Rest.cs"] = $"[assembly: System.Reflection.AssemblyVersion(\"{version}\")] class One {{ }}",
        }));
    }

    /// <summary>How a function an alias stands for is called is part of what it means: each convention its pointer is written with.</summary>
    [Fact]
    public void AFunctionPointerOfAnotherConvention_IsAnother()
    {
        string[] said = [.. new[] { "", "managed", "unmanaged", "unmanaged[Cdecl]", "unmanaged[Stdcall]", "unmanaged[Stdcall, SuppressGCTransition]", "unmanaged[Cdecl, SuppressGCTransition]" }
            .Select(convention => Held(Compiled(new Dictionary<string, string> { ["Moved.cs"] = $"using unsafe L = delegate* {convention}<int, void>; unsafe class Moved {{ L Held; }}" })))];

        // One written with none is a managed one.
        Assert.Equal(said[0], said[1]);
        Assert.Equal(said.Length - 1, said.Distinct(StringComparer.Ordinal).Count());
    }

    private static string Held(CSharpCompilation compilation)
        => Surface(compilation, compilation.SyntaxTrees.Single(tree => tree.FilePath == "Moved.cs")).Rows.Single(row => row.Name == "Held").Digest;

    /// <summary>What a name means is said whole and in work linear in what it is made with: a type written with others as deep as it goes, a dotted name, an alias at many places.</summary>
    [Fact]
    public void WhatANameMeans_IsToldInStepsOfWhatItIsMadeWith()
    {
        LinearWork.Holds(
            count =>
            {
                var deep = string.Concat(Enumerable.Repeat("One<", count)) + "int" + new string('>', count);
                var compilation = Compiled(new Dictionary<string, string>
                {
                    ["Moved.cs"] = $"using L = System.ValueTuple<{deep}, int>; class Moved {{ {deep} Held; {string.Concat(Enumerable.Range(0, count).Select(at => $"L P{at}; [System.Obsolete(nameof(N.Two.Size))] N.Two Q{at}; "))} }} class One<T> {{ }} namespace N {{ class Two {{ public const int Size = 1; }} }}",
                });
                var tree = compilation.SyntaxTrees.Single();
                return () => Assert.NotEmpty(Surface(compilation, tree).Rows);
            },
            50);
    }

    /// <summary>What a type meets is told in work linear in the types: a line of them each built on the one before, of each a member of another type now and one come and one gone, and a ring of structures each holding the next.</summary>
    [Fact]
    public void WhatATypeMeets_IsToldInStepsOfTheTypes()
    {
        LinearWork.Holds(
            count =>
            {
                string Each(Func<int, string> one) => string.Concat(Enumerable.Range(0, count).Select(at => one(at) + "\n"));
                string Moved(string of) => Each(at => $"public class T{at + 1} : T{at} {{ {of} P{at}; public int {of}{at}; }}") + $"public struct S0 {{ public string Text; {(of == "int" ? $"S{count - 1} _held; " : string.Empty)}}}";
                SortedDictionary<string, string> Texts(string of) => new(StringComparer.Ordinal)
                {
                    ["Moved.cs"] = Moved(of),
                    ["Rest.cs"] = $"public class T0 {{ {Each(at => $"public required int R{at};")} }}\n" + Each(at => $"public struct S{at + 1} {{ S{at} _held; }}"),
                };
                var (one, two) = (Compiled(Texts("int")), Compiled(Texts("long")));
                var was = Bound(one, one.SyntaxTrees.Single(tree => tree.FilePath == "Moved.cs")).Extract;
                IReadOnlyList<CSharpReach.Seen> seen = [.. two.SyntaxTrees.Select(tree => new CSharpReach.Seen(tree.FilePath, Surface(tree)))];
                var paths = seen.Select(file => file.Path!).ToHashSet(StringComparer.Ordinal);
                _ = two.GetDiagnostics(TestContext.Current.CancellationToken);
                var now = Surface(two, two.SyntaxTrees.Single(tree => tree.FilePath == "Moved.cs"));

                return () => Assert.Contains("Rest.cs", new CSharpReach([new("Moved.cs", was, Untold: false, [now], [Build])])
                    .Files([new CSharpCompiled("Made.csproj", "net10.0", two, [], [], null)], seen, paths, paths, _ => new FileExtract([]), tree => tree.FilePath, TestContext.Current.CancellationToken)!);
            },
            50);
    }

    /// <summary>Who says a type that moved is told in work linear in the code: many types moved, each of nothing the others are, as many fields whose type alone did, and as many files that write the names of the types' members with none of the types in it.</summary>
    [Fact]
    public void WhoSaysAType_IsToldInStepsOfTheCode()
    {
        LinearWork.Holds(
            count =>
            {
                SortedDictionary<string, string> Texts(string more) => new(Enumerable.Range(0, count).ToDictionary(
                    at => $"Rest{at.ToString(CultureInfo.InvariantCulture)}.cs", at => $"public class R{at} {{ int N{at}; [System.Obsolete(\"N{at}\")] int O; public const string S = nameof(N{at}); }}"), StringComparer.Ordinal)
                {
                    ["Moved.cs"] = string.Concat(Enumerable.Range(0, count).Select(at => $"public class T{at} {{ {string.Format(CultureInfo.InvariantCulture, more, at)} }} "))
                        + $"public class H {{ {string.Concat(Enumerable.Range(0, count).Select(at => $"public {(more.Length > 0 ? "long" : "int")} F{at}; "))}}}",
                    ["Uses.cs"] = "class Uses { object Go(T0 one) => one.N0; }",
                };
                var (one, two) = (Compiled(Texts(string.Empty)), Compiled(Texts("public int N{0};")));
                var was = Bound(one, one.SyntaxTrees.Single(tree => tree.FilePath == "Moved.cs")).Extract;
                IReadOnlyList<CSharpReach.Seen> seen = [.. two.SyntaxTrees.Select(tree => new CSharpReach.Seen(tree.FilePath, Surface(tree)))];
                var paths = seen.Select(file => file.Path!).ToHashSet(StringComparer.Ordinal);
                _ = two.GetDiagnostics(TestContext.Current.CancellationToken);
                var now = Surface(two, two.SyntaxTrees.Single(tree => tree.FilePath == "Moved.cs"));

                return () => Assert.Contains("Uses.cs", new CSharpReach([new("Moved.cs", was, Untold: false, [now], [Build])])
                    .Files([new CSharpCompiled("Made.csproj", "net10.0", two, [], [], null)], seen, paths, paths, _ => new FileExtract([]), tree => tree.FilePath, TestContext.Current.CancellationToken)!);
            },
            50);
    }

    /// <summary>
    /// What a method no other file can call asks of a type is put by its own file alone: a private one of a type written in one part, and a function in code. A file that calls another of the name, and hands on a value
    /// of the type that moved, is asked where the method may be called there: where its type is written in parts.
    /// </summary>
    [Theory]
    [InlineData("class Uses", "private static", false)]
    [InlineData("partial class Uses", "private static", true)]
    [InlineData("class Uses", "internal static", true)]
    public void AQuestionOfAMethodNoOtherFileCalls_IsPutByItsFileAlone(string type, string method, bool others)
    {
        SortedDictionary<string, string> Texts(string moved) => new(StringComparer.Ordinal)
        {
            ["Moved.cs"] = moved,
            ["Makes.cs"] = "static class Makes { public static One Make() => null; }",
            ["Uses.cs"] = $"{type} {{ void Go() {{ Take(Makes.Make()); }} {method} void Take<T>(T one) where T : new() {{ }} {method} void Take<T>(T one, int more = 0) {{ }} }}",
            ["Others.cs"] = "class Others { static void Take(object one) { } void Go() { Take(Makes.Make()); } }",
        };

        var (otherwise, asked) = Judged(Texts("public class One { public One() { } }"), Texts("public class One { public One(int size) { } }"), "Moved.cs", out _, out _);

        Assert.Equal(["Uses.cs"], otherwise);
        Assert.NotNull(asked);
        Assert.Contains("Uses.cs", asked);
        Assert.Equal(others, asked.Contains("Others.cs"));
    }

    /// <summary>
    /// A member of a static class that moved has the files that list arguments for a <c>params</c> collection asked where C# may take it for an extension's as it makes one, and by no other name a collection is made by.
    /// </summary>
    [Theory]
    [InlineData("Add", true)]
    [InlineData("GetEnumerator", true)]
    [InlineData("Create", false)]
    [InlineData("Count", false)]
    public void AMemberOfAStaticClass_IsTakenForAnExtensionsByTheNamesOneIsLookedUpBy(string name, bool lists)
    {
        SortedDictionary<string, string> Texts(string of) => new(StringComparer.Ordinal)
        {
            ["Moved.cs"] = $"static class One {{ public static int {name}({of} one) => 1; }}",
            ["Rest.cs"] = "public class Two : System.Collections.Generic.List<int> { } static class Listed { public static void Take(params Two one) { } }",
            ["Uses.cs"] = $"class Uses {{ int Go() => One.{name}(1); }}",
            ["Lists.cs"] = "class Lists { void Go() { Listed.Take(1); } }",
        };

        var (otherwise, asked) = Judged(Texts("int"), Texts("long"), "Moved.cs", out _, out _);

        Assert.Equal(["Uses.cs"], otherwise);
        Assert.NotNull(asked);
        Assert.Equal(lists, asked.Contains("Lists.cs"));
    }

    /// <summary>
    /// Whether a type inferred has a constructor is asked of the compiler at each call that may put it: a file that infers the type whose constructor moved is asked, by whatever a type is inferred from, and one that names what
    /// gives a value of it, and a method that puts the question, but infers another is not - but by what is of no type by itself: a function, a method, a list for a call that may make it one of its own. Red where the names alone say it: a library's <c>Add</c> asks it, and most files write that name.
    /// </summary>
    [Theory]
    [InlineData("what an argument is", "Takes.Take(Makes.Make());", "_ = Makes.Make(); Takes.Take(1);")]
    [InlineData("what an argument is made of", "Takes.Each(Makes.All());", "_ = Makes.All(); Takes.Each(new System.Collections.Generic.List<int>());")]
    [InlineData("a part of a tuple", "Takes.Pair((Makes.Make(), null));", "_ = Makes.Make(); Takes.Pair((1, string.Empty));")]
    [InlineData("what a function answers", "Takes.By(() => Makes.Make());", null)]
    [InlineData("what a function returns", "Takes.By(() => { return Makes.Make(); });", null)]
    [InlineData("what a method given as a value answers", "Takes.By(Makes.Make);", null)]
    [InlineData("the function a method is made", "Makes.Act = Takes.Gone;", null)]
    [InlineData("what a member is asked of", "Makes.Make().Put();", "_ = Makes.Make(); 1.Put();")]
    [InlineData("the same, where there may be none", "Makes.Make()?.Put();", "_ = Makes.Make(); string.Empty?.Put();")]
    [InlineData("an element of an initializer", "_ = new Bag { Makes.Make() };", "_ = Makes.Make(); _ = new Bag { 1 };")]
    [InlineData("one of two of an element", "_ = new Bag { { Makes.Make(), 1 } };", "_ = Makes.Make(); _ = new Bag { { 1, 1 } };")]
    [InlineData("what a call within answers", "Takes.Take(Takes.Same(Makes.Make()));", "_ = Makes.Make(); Takes.Take(Takes.Same(1));")]
    [InlineData("a value a private member of the type has", "", "", "private Built _kept; void Has() { Takes.Take(_kept); }")]
    [InlineData("a value the type is given", "", "", "class In(Built kept) { void Has() { Takes.Take(kept); } }")]
    [InlineData("a value of the type itself", "", "", "class In : Built { void Has() { Takes.Take(this); } }")]
    [InlineData("what is no element of a list", "Takes.Take(Makes.Make());", "_ = Makes.Make(); _ = (int[])[1]; System.ReadOnlySpan<int> one = [1]; System.Collections.Generic.IReadOnlyList<int> two = [1]; two = two ?? [];")]
    [InlineData("an anonymous type's part", "Takes.Part(new { Of = Makes.Make() }, one => one.Of);", null)]
    [InlineData("a type argument written", "Takes.Take<Built>(null);", null)]
    [InlineData("the same by another name of it", "Takes.Take<Cfg>(null);", null)]
    [InlineData("what a spread is counted out by", "Takes.Lists([.. Makes.Rows()]);", "_ = Makes.Rows(); Takes.Lists(new System.Collections.Generic.List<int>());")]
    [InlineData("a property of an extension's matched", "_ = Makes.Make() is { Fresh: 1 };", null)]
    [InlineData("the type a function writes that it answers", "Takes.Obj(Built () => null);", null, "", false)]
    [InlineData("one of two methods given as a value", "Takes.Group(Makes.Get);", null)]
    [InlineData("the function a call around it takes a method for", "Takes.To(Takes.Gone);", null)]
    [InlineData("the list a call around it takes a list for", "Takes.Fill([1]);", null)]
    [InlineData("the same, one of a choice of two", "Takes.Fill(System.DateTime.Now.Year > 1 ? [1] : [2]);", "_ = Makes.Make(); System.Collections.Generic.List<int> one = System.DateTime.Now.Year > 1 ? [1] : [2]; one = one ?? [];")]
    [InlineData("the type a static member of an extension's is asked of", "Cfg.Still();", "_ = Makes.Make(); int.Still();")]
    [InlineData("a type built on a list of the type", "Kid.Kin();", "_ = Makes.Make(); System.Collections.Generic.List<int>.Kin();")]
    public void ACallThatInfersTheTypeWhoseConstructorMoved_IsAsked_AndOneThatInfersAnotherIsNot(string by, string infers, string? another, string more = "", bool both = true)
    {
        SortedDictionary<string, string> Texts(string moved) => new(StringComparer.Ordinal)
        {
            ["Moved.cs"] = moved,
            ["Rest.cs"] = """
                using System; using System.Collections; using System.Collections.Generic;
                public static class Makes { public static One Make() => null; public static List<One> All() => null; public static int Count() => 1; public static Action<One> Act; public static Rows Rows() => null; public static Built Get() => null; public static Built Get(int one) => null; }
                public class Built : One { public Built() : base(default) { } }
                public class Kid : List<One> { }
                public class Rows { public IEnumerator<Built> GetEnumerator() => null; }
                public class Box<T> : IEnumerable { public IEnumerator GetEnumerator() => null; }
                public class Bag : IEnumerable { public void Add(string one) { } public IEnumerator GetEnumerator() => null; }
                public static class Takes
                {
                    public static T Same<T>(T one) => one;
                    public static void Take<T>(T one) where T : new() { }
                    public static void Take<T>(T one, int more = 0) { }
                    public static void Each<T>(List<T> one) where T : new() { }
                    public static void Each<T>(List<T> one, int more = 0) { }
                    public static void Pair<T>((T One, string Two) one) where T : new() { }
                    public static void Pair<T>((T One, string Two) one, int more = 0) { }
                    public static void By<T>(Func<T> one) where T : new() { }
                    public static void By<T>(Func<T> one, int more = 0) { }
                    public static void Part<TOf, T>(TOf of, Func<TOf, T> one) where T : new() { }
                    public static void Part<TOf, T>(TOf of, Func<TOf, T> one, int more = 0) { }
                    public static void Lists<T>(List<T> one) where T : new() { }
                    public static void Lists(List<object> one) { }
                    public static void Lists<T>(List<T> one, int more = 0) { }
                    public static void Group<T>(Func<int, T> one) where T : new() { }
                    public static void Group<T>(Func<T> one, int more = 0) { }
                    public static void To(Action<Built> one) { }
                    public static void To(Action<int> one, int more = 0) { }
                    public static void Fill(Box<Built> one) { }
                    public static void Fill(Bag one, int more = 0) { }
                    public static void Add<T>(this Box<T> box, int one) where T : new() { }
                    extension<T>(T one) where T : new() { public int Fresh { get => 1; set { } } }
                    extension(object one) { public int Fresh { get => 1; set { } } }
                    public static void Obj<T>(Func<T> one) where T : new() { }
                    public static void Obj(Func<object> one) { }
                    extension<T>(T one) where T : new() { public static void Still() { } }
                    extension(object one) { public static void Still() { } }
                    extension<T>(List<T> one) where T : new() { public static void Kin() { } }
                    extension(object one) { public static void Kin() { } }
                    public static void Gone<T>(T one) where T : new() { }
                    public static void Gone(object one) { }
                    public static void Put<T>(this T one) where T : new() { }
                    public static void Put(this object one) { }
                    public static void Add<T>(this Bag bag, T one) where T : new() { }
                    public static void Add(this Bag bag, object one) { }
                    public static void Add<T>(this Bag bag, T one, int more) where T : new() { }
                    public static void Add(this Bag bag, object one, int more) { }
                }
                """,
            ["Names.cs"] = "global using Cfg = Built;",
            ["Uses.cs"] = $"class Uses {{ {more} void Go() {{ {infers} }} }}",
            ["Others.cs"] = $"class Others {{ void Go() {{ {another} }} }}",
        };

        // Not both ways where the call is in error with the type held back.
        foreach (var (before, after) in new[] { ("public required int Size { get; set; }", ""), ("", "public required int Size { get; set; }") }.Take(both ? 2 : 1).Select(size => ($"public class One {{ public One(int one = 0) {{ }} public One() {{ }} {size.Item1} }}", $"public class One {{ public One(int one = 0) {{ }} public One() {{ }} {size.Item2} }}")))
        {
            Assert.Empty(Compiled(Texts(after)).GetDiagnostics(TestContext.Current.CancellationToken).Where(each => each.Severity == DiagnosticSeverity.Error));

            var (otherwise, asked) = Judged(Texts(before), Texts(after), "Moved.cs", out _, out _);

            Assert.True(otherwise.Contains("Uses.cs", StringComparer.Ordinal), $"the compiler takes the same method: {by}");
            Assert.NotNull(asked);
            Assert.True(asked.Contains("Uses.cs"), $"the file is not asked: {by}");
            Assert.DoesNotContain("Others.cs", otherwise);
            Assert.True(another is null || !asked.Contains("Others.cs"), $"the file that infers another is asked: {by}");
        }
    }

    /// <summary>
    /// Which Add a collection expression gives an element to is said by no answer of the compiler's, so a list is no proof but where it is made into what asks for none another could be. That
    /// the compiler takes another is told here by its warning of the one marked obsolete. Red where a list made one of a type's own is taken for one that adds nothing, where a type of two of its own is, and where a choice is taken for what it is
    /// now alone: it was of a type by itself while that was had.
    /// </summary>
    [Theory]
    [InlineData("an extension's", "Bag bag = [Makes.Make()];")]
    [InlineData("one of two of the type's own", "Own own = [Makes.Make()];")]
    [InlineData("the same, spread", "Own own = [.. Makes.All()];")]
    [InlineData("the same, given to a call", "Makes.Take([Makes.Make()]);")]
    [InlineData("a choice's that has no type now", "System.Collections.Generic.IEnumerable<int> all = System.DateTime.Now.Year > 1 ? [1] : Makes.Heap();")]
    [InlineData("the same, of a switch", "System.Collections.Generic.IEnumerable<int> all = System.DateTime.Now.Year switch { 1 => [1], _ => Makes.Heap() };")]
    public void ACollectionExpressionWhoseAddMoves_IsAsked(string by, string lists)
    {
        SortedDictionary<string, string> Texts(string size) => new(StringComparer.Ordinal)
        {
            ["Moved.cs"] = $"public class One {{ {size} }}",
            ["Rest.cs"] = "using System; using System.Collections; using System.Collections.Generic; public static class Makes { public static One Make() => null; public static List<One> All() => null; public static Heap<One> Heap() => null; public static void Take(Own own) { } } "
                + "public class Bag : IEnumerable { public IEnumerator GetEnumerator() => null; } public class Heap<T> : IEnumerable<int> { public IEnumerator<int> GetEnumerator() => null; IEnumerator IEnumerable.GetEnumerator() => null; } "
                + "public class Own : IEnumerable<object> { public IEnumerator<object> GetEnumerator() => null; IEnumerator IEnumerable.GetEnumerator() => null; public void Add<T>(T one) where T : new() { } [Obsolete(\"it\")] public void Add(object one) { } } "
                + "public static class Adds { public static void Add<T>(this Bag bag, T one) where T : new() { } [Obsolete(\"it\")] public static void Add(this Bag bag, object one) { } [Obsolete(\"it\")] public static void Add<T>(this Heap<T> heap, int one) where T : new() { } }",
            ["Uses.cs"] = $"class Uses {{ void Go() {{ {lists} }} }}",
            ["Others.cs"] = "class Others { void Go() { _ = Makes.Make(); System.Collections.Generic.List<int> one = [1]; one = one ?? []; int[] two = [1]; } }",
        };

        var (before, after) = (Compiled(Texts(string.Empty)), Compiled(Texts("public required int Size { get; set; }")));
        Assert.True(Obsolete(before) != Obsolete(after), $"the compiler takes the same method: {by}");

        var held = before.SyntaxTrees.ToDictionary(tree => tree.FilePath, tree => Bound(before, tree).Extract, StringComparer.Ordinal);
        var asked = Asked(after, held, held.Keys, "Moved.cs");

        Assert.NotNull(asked);
        Assert.Contains("Uses.cs", asked);
        Assert.DoesNotContain("Others.cs", asked);

        static int Obsolete(CSharpCompilation compilation) => compilation.GetDiagnostics(TestContext.Current.CancellationToken).Count(each => each.Id == "CS1062");
    }

    /// <summary>
    /// A library's method puts a question where code of the build may call it: one any may, and one internal to a library that lets the build see its own. No private one does, nor one of a private type; and one no parameter
    /// gives the type of asks it of a type written.
    /// </summary>
    [Theory]
    [InlineData("", false)]
    [InlineData("[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"Made\")] ", true)]
    [InlineData("[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"Another\")] ", false)]
    public void AQuestionOfALibrarysMethod_IsPutWhereTheBuildMayCallIt(string seen, bool ours)
    {
        using var written = new MemoryStream();
        Assert.Empty(CSharpCompilation.Create("Library", [CSharpSyntaxTree.ParseText($$"""
            {{seen}}public class Open
            {
                public static void Any<T>(T one) where T : new() { }
                public static void Written<T>() where T : new() { }
                public static void Unasked<T>(T one) where T : struct { }
                protected static void Built<T>(System.Collections.Generic.List<T> one) where T : new() { }
                internal static void Ours<T>(T one) where T : new() { }
                private static void Hidden<T>(T one) where T : new() { }
                private class Within { public static void Deep<T>(T one) where T : new() { } }
            }
            class Closed { public static void Far<T>(T one) where T : new() { } public class Under<T> where T : new() { } }
            """, Preview, cancellationToken: TestContext.Current.CancellationToken)], References, Library).Emit(written, cancellationToken: TestContext.Current.CancellationToken).Diagnostics.Where(each => each.Severity == DiagnosticSeverity.Error));
        var library = MetadataReference.CreateFromImage(written.ToArray());

        // The runtime's own library puts some beside these.
        var named = CSharpLibraryQuestions.Of([Compiled(new Dictionary<string, string>()).AddReferences(library)]);
        var put = new[] { "Any", "Written", "Unasked", "Built", "Ours", "Hidden", "Deep", "Far", "Under" }.Where(named.ContainsKey).Select(name => (name, named[name]));

        Assert.Equal(
            [("Any", CSharpQuestions.New), ("Written", CSharpQuestions.NewOfWritten), ("Built", CSharpQuestions.New), .. ours ? new[] { ("Ours", CSharpQuestions.New), ("Far", CSharpQuestions.New), ("Under", CSharpQuestions.NewOfWritten) } : []],
            put);
    }

    /// <summary>Each question has what answers it, so none of the table is put and never answered.</summary>
    [Fact]
    public void EachQuestion_IsAnsweredByAKindOfDeclaration()
        => Assert.Equal(
            Enum.GetValues<CSharpQuestions>().Aggregate((all, one) => all | one),
            ExtractSurfaceKinds.All.SelectMany(kind => new[] { CSharpSurface.Constructor, "Add", "One" }.Select(name => CSharpQuestionsAsked.AnsweredBy(kind, name))).Aggregate((all, one) => all | one));

    private const string Build = "Made.csproj|net10.0";

    private static CSharpSurface Surface(SyntaxTree tree) => new((CompilationUnitSyntax)tree.GetRoot());

    private static CSharpSurface Surface(CSharpCompilation compilation, SyntaxTree tree) => new((CompilationUnitSyntax)tree.GetRoot(), new CSharpMeaning(compilation.GetSemanticModel(tree), new CSharpAttributeClasses()));

    private static CSharpCompilation Compiled(IReadOnlyDictionary<string, string> texts)
        => CSharpCompilation.Create("Made", texts.Select(file => CSharpSyntaxTree.ParseText(file.Value, Preview, file.Key)), References, Library);

    /// <summary>Whether <paramref name="node"/> is an element a collection's initializer adds.</summary>
    private static bool IsAdded(SyntaxNode node) => node is ExpressionSyntax && node.Parent.IsKind(SyntaxKind.CollectionInitializerExpression);

    /// <summary>What <paramref name="tree"/> is bound to: each name, call and making of it, and the extract a graph holds of that - what each is bound to, and that one is bound to nothing.</summary>
    private static Binding Bound(CSharpCompilation compilation, SyntaxTree tree)
    {
        var model = compilation.GetSemanticModel(tree);
        var said = new List<string>();
        var targets = new HashSet<(string From, string Name, string To)>();
        var unbound = false;

        foreach (var node in tree.GetRoot().DescendantNodes().Where(node => IsAdded(node) || node is SimpleNameSyntax { IsVar: false } or InvocationExpressionSyntax or BaseObjectCreationExpressionSyntax or ConstructorInitializerSyntax or QueryClauseSyntax or SelectClauseSyntax))
        {
            // The method an initializer adds an element by is written nowhere.
            if (IsAdded(node))
            {
                var by = model.GetCollectionInitializerSymbolInfo((ExpressionSyntax)node).Symbol;
                unbound |= by is null;
                said.Add($"{node.SpanStart} added by {by?.OriginalDefinition.ToDisplayString() ?? "none"}");
            }

            if (IsAdded(node) && node is not (SimpleNameSyntax or InvocationExpressionSyntax or BaseObjectCreationExpressionSyntax))
            {
                continue;
            }

            var symbol = node is QueryClauseSyntax clause ? model.GetQueryClauseInfo(clause).OperationInfo.Symbol : model.GetSymbolInfo(node).Symbol;

            if (symbol is null)
            {
                // A first clause asks nothing of its own.
                unbound |= node is not (QueryClauseSyntax or SelectClauseSyntax);
                said.Add($"{node.SpanStart} none");
                continue;
            }

            // A local and a parameter are the file's own.
            if (symbol is ILocalSymbol or IParameterSymbol or IRangeVariableSymbol or INamespaceSymbol or ITypeParameterSymbol)
            {
                continue;
            }

            var meant = symbol is IMethodSymbol { ReducedFrom: { } reduced } ? reduced : symbol;
            var own = meant.OriginalDefinition.DeclaringSyntaxReferences;
            said.Add($"{node.SpanStart} {(own.Length > 0 ? meant.OriginalDefinition : meant).ToDisplayString()}");
            var from = node.FirstAncestorOrSelf<ParameterSyntax>(parameter => parameter.Parent?.Parent is RecordDeclarationSyntax) ?? (SyntaxNode?)node.FirstAncestorOrSelf<BaseFieldDeclarationSyntax>()?.Declaration.Variables[0] ?? node;
            Reaches(from, meant);
        }

        // What the compiler makes of a record, and the runtime of a structure, of each value it holds: read of the symbols, for no place of the code names it.
        foreach (var type in tree.GetRoot().DescendantNodes().OfType<TypeDeclarationSyntax>().Select(one => model.GetDeclaredSymbol(one)).OfType<INamedTypeSymbol>().Where(one => one.IsRecord || one.TypeKind == TypeKind.Struct))
        {
            foreach (var field in type.GetMembers().OfType<IFieldSymbol>().Where(one => !one.IsStatic))
            {
                foreach (var name in new[] { "Equals", "GetHashCode", "ToString" })
                {
                    said.Add($"{type.ToDisplayString()}.{name} runs of {field.Name} {string.Join(", ", RunBy(field.Type, name))}");
                }
            }
        }

        // What prints a value put in a text.
        foreach (var value in tree.GetRoot().DescendantNodes().SelectMany(node => node switch
        {
            InterpolationSyntax written => [written.Expression],
            BinaryExpressionSyntax put when put.IsKind(SyntaxKind.AddExpression) && model.GetTypeInfo(put).Type?.SpecialType == SpecialType.System_String => [put.Left, put.Right],
            InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Join" or "Concat" } } call => call.ArgumentList.Arguments.Select(argument => argument.Expression),
            _ => Array.Empty<ExpressionSyntax>(),
        }))
        {
            if (model.GetTypeInfo(value).Type is INamedTypeSymbol { Name: "List", TypeArguments: [var element] })
            {
                said.Add($"{value.SpanStart} prints each {string.Join(", ", RunBy(element, "ToString"))}");
            }
            else if (model.GetTypeInfo(value).Type is { } printed)
            {
                said.Add($"{value.SpanStart} prints {string.Join(", ", RunBy(printed, "ToString"))}");
            }
        }

        // What a Razor file's C# sets on a component by a name's text, as its binding holds it (CSharpBinder).
        foreach (var given in CSharpRazor.Is(tree.FilePath) ? new CSharpRazorTree(tree, new CSharpRazorSource(tree.FilePath, () => null)).Set : [])
        {
            var parameter = new CSharpRazorParameters().Of(model.GetTypeInfo(given.Component).Type, given.Name);
            said.Add($"{given.At.SpanStart} sets {parameter?.ToDisplayString()}");

            if (parameter is not null)
            {
                Reaches(given.At, parameter);
            }
        }

        // What takes a value apart, which no word of the code names.
        foreach (var node in tree.GetRoot().DescendantNodes())
        {
            var open = new Stack<DeconstructionInfo>(node switch
            {
                AssignmentExpressionSyntax { Left: TupleExpressionSyntax or DeclarationExpressionSyntax } taken => [model.GetDeconstructionInfo(taken)],
                ForEachVariableStatementSyntax each => [model.GetDeconstructionInfo(each)],
                _ => [],
            });

            while (open.TryPop(out var info))
            {
                if (info.Method is { } method)
                {
                    Apart(node, method);
                }

                foreach (var inner in info.Nested.IsDefault ? [] : info.Nested)
                {
                    open.Push(inner);
                }
            }

            // By "var (one, two)" too, which the compiler says of the parentheses and not of the pattern.
            if (node is RecursivePatternSyntax { PositionalPatternClause: not null } or ParenthesizedVariableDesignationSyntax && model.GetOperation(node) is IRecursivePatternOperation { DeconstructSymbol: IMethodSymbol apart })
            {
                Apart(node, apart);
            }
        }

        var surface = Surface(compilation, tree);
        return new(said, new FileExtract([.. surface.Declarations.Select(one => one.At).Distinct().Select(at => new ExtractNode(Id(tree.FilePath, at, surface.Declarations.FirstOrDefault(one => one.At == at && one.Kind == ExtractSurfaceKinds.Type)?.Name), CodeNodeKinds.Member, "one", "one", 1, 1, "one") { At = at })])
        {
            Surface = new ExtractSurface([Build], surface.Rows),
            References = [.. targets.Select(target => new ExtractReference(target.From, CodeEdgeKinds.Uses, target.Name, 1) { Targets = [target.To] })],
            Dynamic = unbound ? [new ExtractDynamic(1, "bound to nothing", CodeGraphResolverMarks.Unbound)] : [],
        });

        // The nearest override of the type and of those it is built on, of each part of one made of parts.
        static IEnumerable<string> RunBy(ITypeSymbol held, string name)
        {
            if (held is INamedTypeSymbol { IsTupleType: true } tuple)
            {
                return tuple.TupleElements.SelectMany(part => RunBy(part.Type, name));
            }

            if (held is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable)
            {
                return RunBy(nullable.TypeArguments[0], name);
            }

            for (var at = held; at is not null; at = at.BaseType)
            {
                if (at.GetMembers(name).FirstOrDefault(member => member is IMethodSymbol { IsOverride: true }) is { } ran)
                {
                    return ran.Locations.Any(location => location.IsInSource) ? [ran.ToDisplayString()] : [];
                }
            }

            return [];
        }

        void Apart(SyntaxNode from, IMethodSymbol method)
        {
            said.Add($"{from.SpanStart} is taken apart by {method.ToDisplayString()}");
            Reaches(from, method.ReducedFrom ?? method);
        }

        // Each declaration of the sources the symbol is, what the compiler makes by its type's, and one of none by its outside id.
        void Reaches(SyntaxNode from, ISymbol meant)
        {
            var name = meant.Name.Length > 0 ? meant.Name : "one";
            var own = meant.OriginalDefinition.DeclaringSyntaxReferences;
            var at = own.Length > 0 ? own : meant is IMethodSymbol { ContainingType: { } made } ? made.OriginalDefinition.DeclaringSyntaxReferences : [];
            targets.UnionWith(at.Where(declared => !IsMade(declared.SyntaxTree)).Select(declared => (IdOf(from), name, IdOf(declared.GetSyntax()))));

            // What a generator declares, or the compiler makes of a type's declaration, is known by an id of its own too.
            if (at.Length > 0 && (own.Length == 0 || own.Any(declared => IsMade(declared.SyntaxTree))) && meant.OriginalDefinition.GetDocumentationCommentId() is { Length: > 0 } documented)
            {
                targets.Add((IdOf(from), name, CodeGraphGeneratedMember.Of("Made", documented)));
            }

            if (at.Length == 0 && meant.OriginalDefinition.GetDocumentationCommentId() is { Length: > 0 } id && meant.ContainingAssembly is { } assembly)
            {
                targets.Add((IdOf(from), name, CodeGraphOutside.Of(assembly.Name, id)));
            }
        }

        // Where the row of the declaration begins: its own, a type's where its constructor is written with it or not at all.
        static string IdOf(SyntaxNode declared)
        {
            var at = declared is VariableDeclaratorSyntax or ParameterSyntax { Parent.Parent: RecordDeclarationSyntax } ? declared : declared.FirstAncestorOrSelf<MemberDeclarationSyntax>() ?? declared;
            return Id(declared.SyntaxTree.FilePath, at.SpanStart, (at as BaseTypeDeclarationSyntax)?.Identifier.ValueText ?? (at as DelegateDeclarationSyntax)?.Identifier.ValueText);
        }

        // A type's ends with its name, as its node's does.
        static string Id(string path, int at, string? type) => $"{path}@{at.ToString(CultureInfo.InvariantCulture)}:{(type is null ? "member" : CSharpSurface.Simple(type))}";
    }

    private sealed record Binding(IReadOnlyList<string> Said, FileExtract Extract);

    /// <summary>One file: what begins it, the lines a change adds, takes out or writes again, and what makes one.</summary>
    private sealed class Source(string head, string tail, Func<string> line)
    {
        public string Head { get; set; } = head;

        public List<string> Lines { get; } = [];

        public Func<string> Line => line;

        /// <summary>The using directives it begins with, those of the whole project first; those of its own in its namespace where <see cref="Inside"/> says so, but the first of them, which stands over it.</summary>
        public List<string> Usings { get; } = [];

        /// <summary>The namespace all of it is in; none where null.</summary>
        public string? Space { get; set; }

        /// <summary>Whether that is written with a block of its own, not for the whole file.</summary>
        public bool Block { get; set; }

        public bool Inside { get; set; }

        public string Text
        {
            get
            {
                var code = $"{Head} {string.Join(" ", Lines)} {tail}";
                var mine = Usings.Where(each => !IsGlobal(each)).ToList();
                var over = Inside && mine.Count > 1 ? mine[0] + " " : string.Empty;
                var (every, own) = (string.Concat(Usings.Where(IsGlobal).Select(each => each + " ")), string.Concat(mine.Skip(over.Length > 0 ? 1 : 0).Select(each => each + " ")));
                return Space is null ? every + own + code : $"{every}{(Inside ? over : own)}namespace {Space}{(Block ? " { " : "; ")}{(Inside ? own : "")}{code}{(Block ? " }" : "")}";

                static bool IsGlobal(string given) => given.StartsWith("global", StringComparison.Ordinal);
            }
        }

        public Source With(int lines)
        {
            for (var at = 0; at < lines; at++)
            {
                Add(Line());
            }

            return this;
        }

        public void Add(string made)
        {
            if (!Lines.Contains(made, StringComparer.Ordinal))
            {
                Lines.Add(made);
            }
        }
    }

    /// <summary>A project made at random.</summary>
    private sealed class Project
    {
        private const string Loops = "System.Collections.Generic.IEnumerator<int> System.Collections.Generic.IEnumerable<int>.GetEnumerator() => null; System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => null;";

        private static readonly string[] Types = ["A", "B", "C", "D"];

        private readonly Random _random;
        private readonly bool _meeting;

        /// <summary>What decides the using directives, in every other project: of its own, so a seed makes what it made before there were any.</summary>
        private readonly Random? _using;
        private readonly SortedDictionary<string, Source> _files = new(StringComparer.Ordinal);

        public Project(Random random, Random? directives)
        {
            (_random, _using) = (random, directives);

            if (directives?.Next(2) == 0)
            {
                Naming();
                Used();
                return;
            }

            if (random.Next(2) == 0)
            {
                _meeting = true;
                Meeting();
                Used();
                return;
            }

            // One of few declarations leaves a file asked by what the change is met by alone, and not by another word it writes too.
            var few = random.Next(2) == 0;

            for (var at = 0; at < Types.Length; at++)
            {
                var (type, before) = (Types[at], Types[..at]);
                _files[$"{type}.cs"] = new Source(Head(type, before), "}", () => Member(type)).With(random.Next(1, few ? 3 : 5));
            }

            _files["H.cs"] = new Source("[System.Runtime.CompilerServices.InterpolatedStringHandler] public class H { public void AppendLiteral(string one) { } public void AppendFormatted(int one) { }", "}", () => $"public H(int one, int two{Of("", ", int more = 0", ", string on")}) {{ }}").With(1);
            // An interface that answers for the types it is given to, and what a generator writes of the types.
            _files["I.cs"] = new Source("public interface I {", "}", () => $"{Of("", "", "static ")}{Any()} {Of("Go", "Run", "P")}{Of("(int one)", "()", "(object one)")} => default;".Replace("P(int one)", "P", StringComparison.Ordinal).Replace("P()", "P", StringComparison.Ordinal).Replace("P(object one)", "P", StringComparison.Ordinal)).With(few ? 1 : 2);
            var made = Of(Types);
            _files["Made.g.cs"] = new Source($"public partial {(_files[$"{made}.cs"].Head.Split(' ') is var words && words[2] == "record" ? words[3] == "struct" ? "record struct" : "record" : words[2])} {made} {{", "}", () => $"public {Any()} {Of("Go", "Run", "Take")}({Of("object", "int", "string", Type())} one) => default;").With(few ? 1 : 2);
            _files["Global.cs"] = new Source($"global using G = {Of(Types)};", "class Unnamed { }", () => string.Empty);
            _files["Near.cs"] = new Source($"namespace N {{ public class {Of(Types)} {{ public int P; }} }}", "class Unseen { }", () => string.Empty);
            _files["Nearby.cs"] = new Source("namespace N { public static class Nearby {", "} }", Extending).With(few ? 0 : 2);
            _files["Makes.cs"] = new Source("public static class Makes {", "}", Making).With(few ? 2 : 5);
            _files["Takes.cs"] = new Source("public partial class Takes {", "}", Taking).With(few ? 2 : 5);
            _files["Part.cs"] = new Source($"public partial class Part : {Of(Types)} {{", "}", () => $"public Part(byte one, {Any()} two) {{ }}").With(1);
            _files["More.cs"] = new Source("public static class More {", "}", Extending).With(few ? random.Next(2) : 3);

            _files["Hands.cs"] = new Source("public partial class Part {", "}", () => $"public Part({Any()} on) : {Of("base", "base", "this")}({Given(0)}) {{ }}").With(1);

            for (var at = 0; at < 4; at++)
            {
                _files[$"Uses{at.ToString(CultureInfo.InvariantCulture)}.cs"] = new Source($"{(at == 0 ? "namespace N; " : "")}class Uses{at.ToString(CultureInfo.InvariantCulture)} {{ async System.Threading.Tasks.Task<object> Go() {{", $"return null; }} private static object Own<T>(T one) {Constraint()} => null; private static object Own({Of("object", "int", "params int[]")} one) => null; }}", Using).With(few ? 1 : random.Next(1, 3));
            }

            Used();
        }

        /// <summary>A project where a using directive alone says what a declaration of one file is of, and a file that writes no name of it calls by that: little else asks the calling file.</summary>
        private void Naming()
        {
            string Named() => Of("Z", "Z", "Z", "L", "Y", "A", "StringBuilder", "Random");
            _files["A.cs"] = new Source("public class A { public A Next; public int P;", "}", () => $"public {Named()} Q;").With(_random.Next(2));
            _files["Makes.cs"] = new Source("public static class Makes {", "}", () => Of($"public static {Named()} Make0() => default;", $"public static {Named()} Held;", $"public static {Named()} On {{ get; set; }}", $"public static System.Func<{Named()}> Func0;",
                $"public static void Out0(out {Named()} one) => one = default;", $"public static System.Collections.Generic.List<{Named()}> All;", $"public struct Cell {{ {Named()} _held; }} public static Cell Cell0;", "public const int Much = Size;")).With(_random.Next(1, 4));
            _files["More.cs"] = new Source("public static class More {", "}", () => $"public static {Of("int", "object")} {Of("Go", "Run")}(this {Named()} on, int one = 0) => default;").With(_random.Next(0, 3));
            _files["Takes.cs"] = new Source("public class Takes {", "}", () => $"public static {Of("int", "object")} Take{Of("(U.Z one)", "(V.Z one)", "(W.One.Z one)", "(W.Two.Z one)", "(string one)", $"({Named()} one)", "(object one, int more = 0)", "<T>(T one) where T : unmanaged", "<T>(T one) where T : class", "<T>(T one) where T : new()", "<T>(T one, params int[] more)")} => default;").With(_random.Next(2, 5));

            for (var at = 0; at < 2; at++)
            {
                var value = Of("Makes.Make0()", "Makes.Held", "Makes.On", "Makes.Func0()", "Makes.All[0]", "Makes.Cell0", "new A().Q");
                _files[$"Uses{at.ToString(CultureInfo.InvariantCulture)}.cs"] = new Source($"class Uses{at.ToString(CultureInfo.InvariantCulture)} {{ void Go() {{", "} }", () => Of($"Takes.Take({value});", $"Takes.Take({value});", $"_ = {value}.P;", $"{value}.{Of("Go", "Run")}();", "Makes.Out0(out var one); Takes.Take(one);", "Takes.Take(Makes.Much);")).With(1);
            }
        }

        /// <summary>The namespaces and the types a using directive brings the types of, and files that begin with some: of one name each, so which is meant is told by the directive alone.</summary>
        private void Used()
        {
            if (_using is null)
            {
                return;
            }

            _files["Spaces.cs"] = new Source(
                "namespace U { public class Z { public Z() { } public Z(int one) { } public int P; } public class A { public string P; } public static class Adding { public static string Go(this Z on, int one = 0) => null; } } "
                + "namespace V { public struct Z { public string P; } public struct A { public int P; } public static class Adding { public static object Go(this Z on, int one = 0) => null; } } "
                + "namespace W { public static class One { public const int Size = 1; public class Z { public int R; } public class Y { } } public static class Two { public const string Size = null; public struct Z { public int R; } public class Y { private Y() { } } } } "
                + "namespace S { public class Spare { } } namespace T { public class Spare { } }",
                string.Empty,
                () => string.Empty);
            _files["Every.cs"] = new Source("class Nowhere { }", string.Empty, () => string.Empty);
            _files["Every.cs"].Usings.AddRange(["global using S;", "global using T;"]);

            foreach (var path in new[] { "Makes.cs", "Takes.cs", "More.cs" })
            {
                if (_using.Next(2) == 0)
                {
                    (_files[path].Space, _files[path].Block, _files[path].Inside) = (_using.Next(2) == 0 ? "S" : "T", _using.Next(2) == 0, _using.Next(2) == 0);
                }
            }

            foreach (var file in _files.Where(file => file.Key != "Spaces.cs").Select(file => file.Value).ToList())
            {
                for (var at = _using.Next(3); at > 0; at--)
                {
                    Directive(file);
                }
            }
        }

        private void Directive(Source file)
        {
            var made = $"{(_using!.Next(8) == 0 ? "global " : "")}using {new[] { "U", "V", "U", "V", "static W.One", "static W.Two", "L = U.Z", "L = V.Z", "L = A", "L = System.String", "System", "System.Text", "K = U", "K = V", "L = K.Z", "K", "S", "static K.Adding" }[_using.Next(18)]};";

            if (!file.Usings.Contains(made, StringComparer.Ordinal))
            {
                file.Usings.Add(made);
            }
        }

        public SortedDictionary<string, string> Texts() => new(_files.ToDictionary(file => file.Key, file => file.Value.Text), StringComparer.Ordinal);

        /// <summary>
        /// A project where what the change moves, a constructor or a member of <c>A</c> or a type of its name come nearer, meets a call that writes no name of it, and little else asks the calling file: what the compiler
        /// asks there of a type decides which of a few is taken.
        /// </summary>
        private void Meeting()
        {
            var loops = _random.Next(3) > 0;
            var on = _random.Next(3) > 0;
            _files["A.cs"] = new Source(_random.Next(4) == 0
                ? "[System.Runtime.CompilerServices.InterpolatedStringHandler] public class A { public void AppendLiteral(string one) { } public void AppendFormatted(int one) { }"
                : on ? "public class A : B {" : $"public {Of("class", "struct")} A {(loops ? ": System.Collections.Generic.IEnumerable<int>" : "")} {{ {(loops ? Loops : "")}", "}", Moving).With(_random.Next(0, 3));
            _files["Builds.cs"] = new Source("public static class Builds {", "}", () => $"public static B Make(System.ReadOnlySpan<{Of("int", "string")}> one) => null;").With(1);
            _files["B.cs"] = new Source($"{Of("", "", "[System.Runtime.CompilerServices.CollectionBuilder(typeof(Builds), \"Make\")] ")}public class B {(loops ? ": System.Collections.Generic.IEnumerable<int>" : "")} {{ {(loops ? Loops : "")} public B() {{ }} public B(int one) {{ }}", "}", () => $"public void Add({Of("int", "string")} one) {{ }}").With(_random.Next(0, 2));
            _files["C.cs"] = new Source(on && _random.Next(2) == 0 ? "public class C : A {" : "public class C {", "}", () => Of("public C(params A one) { }", "public C(long one) { }", "public C(object one) { }", "public C() { }")).With(_random.Next(0, 3));
            _files["Makes.cs"] = new Source("public class Bag { public B Select(System.Func<int, B> each) => null; public A Select(System.Func<int, A> each) => default; } public static class Makes { public static A Make0() => default; public static B Make1() => default; public static C Make2() => default; public static Bag Bag; public static C Held;", "}", () => string.Empty);
            _files["Takes.cs"] = new Source("public class Takes { public static int Made<T>() where T : new() => 1; public static object Made<T>(int more = 0) => null; public static Takes On;", "}", () => $"public {Of("static ", "")}{Of("int", "object")} Take{Asking()}").With(_random.Next(1, 4));
            _files["More.cs"] = new Source("public static class More { public static object Go(this object on, int more = 0) => null;", "}", () => $"public static object Take(this Takes on, {Of("B one", "object one", "int one, int two", "int one", "System.Func<B> one", "System.Func<object> one")}) => null;").With(_random.Next(0, 3));
            _files["Adds.cs"] = new Source("public static class Adds {", "}", () => Of($"public static void Add(this {Of("A", "B", "B")} on, {Of("int", "string")} one) {{ }}", $"extension({Of("A", "B", "B")} on) {{ public void Add({Of("int", "string")} one) {{ }} }}")).With(_random.Next(0, 2));
            _files["Near.cs"] = new Source(string.Empty, "class Unseen { }", () => string.Empty);
            _files["Nearby.cs"] = new Source("using System; namespace N { public static class Nearby {", "} }", () => Of($"extension({Of("A", "OperatingSystem", "OperatingSystem")} on) {{ public int Go() => 1; }}", $"public static int Go(this {Of("A", "OperatingSystem")} on) => 1;", $"extension(System.Collections.Generic.List<{Of("A", "B")}> on) {{ public int Go() => 1; }}")).With(1);

            for (var at = 0; at < 2; at++)
            {
                _files[$"Uses{at.ToString(CultureInfo.InvariantCulture)}.cs"] = new Source($"{(at == 0 ? "namespace N; " : "")}class Uses{at.ToString(CultureInfo.InvariantCulture)} {{ void Go() {{", "} }", () => _random.Next(6) switch
                {
                    0 => $"{Of("Makes.Make0()", "Makes.Make1()", "System.Environment.OSVersion", "System.Environment.OSVersion")}.Go();",
                    1 => $"_ = from one in Makes.Bag select {Of("new(1)", "new(\"\")", "new()", "$\"one\"", "[1]")};",
                    2 => $"Makes.Held = new({Of("1", "", "\"\"")});",
                    3 => $"Takes.On.Take(Takes.Made<{Of("B", "C")}>());",
                    _ => $"{Of("Takes", "Takes.On")}.Take({Of("[1, 2]", "[1]", "[]", "[\"\"]", "Makes.Make0()", "Makes.Make0()", "Makes.Make2()", "() => new()", "() => new(1)", "() => new(\"\")", "() => $\"one\"", "() => [1]", "1", "1, 2", "\"\"")});",
                }).With(1);
            }

            string Moving() => Of("public A() { }", "public A() { }", "public A(int one) { }", "public A(string one) { }", "public A(int one, int two) { }", "public A(int one, int two, string on) { }", "public required int R { get; set; }", $"public void Add({Of("int", "string")} one) {{ }}", "private string _held;", "private string _held;", "private int _kept;");

            string Asking() => Of("(A one) => default;", "(B one) => default;", "(params A one) => default;", "(params B one) => default;", "(System.Func<A> one) => default;", "(System.Func<B> one) => default;", "(object one) => default;", "(int one) => default;",
                "<T>(T one) where T : new() => default;", $"<T>(T one) where T : {Of("unmanaged", "class", "struct")} => default;", "<T>(T one, int more = 0) => default;", "<T>(System.Func<T> one, int more = 0) => default;");
        }

        /// <summary>Whether the change was one of using directives.</summary>
        public bool Redirected { get; private set; }

        /// <summary>Changes one line of one file no call is in, or its head, or whether it is there; answers its path.</summary>
        public string Change()
        {
            if (_using is not null && _using.Next(3) == 0)
            {
                return Redirect();
            }

            if (!_files.ContainsKey("H.cs") && !_meeting)
            {
                return Redirect();
            }

            var path = _meeting ? Of("A.cs", "A.cs", "A.cs", "A.cs", "Adds.cs", "Builds.cs", "Near.cs") : Of(_random.Next(4) > 0 ? [.. Types.Select(type => $"{type}.cs"), "H.cs", "I.cs"] : ["Makes.cs", "Takes.cs", "More.cs", "Global.cs", "Near.cs", "Nearby.cs"]);
            var file = _files[path];

            if (path == "Global.cs")
            {
                file.Head = $"global using G = {Of(Types)};";
            }
            else if (path == "Near.cs")
            {
                file.Head = file.Head.Length > 0 && _random.Next(2) == 0 ? string.Empty : $"namespace N {{ public class {(_meeting && _random.Next(2) == 0 ? "OperatingSystem" : Of(Types))} {{ public int P; }} }}";
            }
            else if (path == "Adds.cs" && _random.Next(4) == 0)
            {
                file.Head = "public static class Gone {";
            }
            else if (_meeting && path == "A.cs" && _random.Next(6) == 0)
            {
                // The same type as another kind: a structure that is built on another is refused, and bound all the same.
                file.Head = file.Head.Contains("class A", StringComparison.Ordinal) ? file.Head.Replace("class A", "struct A", StringComparison.Ordinal) : file.Head.Replace("struct A", "class A", StringComparison.Ordinal);
            }
            else if (Types.Contains(path[..^3], StringComparer.Ordinal) && !_meeting && _random.Next(12) == 0)
            {
                // A type gone, or one of its name built otherwise.
                file.Head = _random.Next(3) == 0 ? "public class Gone {" : Head(path[..1], Types[..Array.IndexOf(Types, path[..1])]);
            }
            else if (file.Lines.Count > 0 && _random.Next(3) > 0)
            {
                var at = _random.Next(file.Lines.Count);

                if (_random.Next(3) == 0)
                {
                    file.Lines.RemoveAt(at);
                }
                else
                {
                    file.Lines[at] = file.Line();
                }
            }
            else
            {
                file.Add(file.Line());
            }

            return path;
        }

        /// <summary>Changes one using directive of one file no call is in, adds one or takes one out, moves them in or out of its namespace, or gives that another name; answers its path.</summary>
        private string Redirect()
        {
            Redirected = true;
            var paths = _files.Keys.Where(path => path is not ("Spaces.cs" or "Made.g.cs") && !path.StartsWith("Uses", StringComparison.Ordinal)).ToList();
            var path = paths[_using!.Next(paths.Count)];
            var file = _files[path];
            var own = path == "Every.cs" ? 2 : 0;

            if (file.Space is { } space && _using.Next(3) == 0)
            {
                (file.Space, file.Inside, file.Block) = _using.Next(3) switch
                {
                    0 => (space == "S" ? "T" : "S", file.Inside, file.Block),
                    1 => (space, !file.Inside, file.Block),
                    _ => (space, file.Inside, !file.Block),
                };
            }
            else if (file.Usings.Count > own && _using.Next(3) > 0)
            {
                file.Usings.RemoveAt(_using.Next(own, file.Usings.Count));

                if (_using.Next(2) == 0)
                {
                    Directive(file);
                }
            }
            else
            {
                Directive(file);
            }

            return path;
        }

        private string Of(params string[] those) => those[_random.Next(those.Length)];

        private string Type()
        {
            var type = _random.Next(25) == 0 ? "H" : Of("A", "B", "C", "D", "A", "B", "C", "D", "G");
            return _using is not null && _using.Next(4) == 0 ? new[] { "Z", "Z", "L", "Y" }[_using.Next(4)] : type;
        }

        /// <summary>What a member may be of.</summary>
        private string Any() => _random.Next(3) == 0 ? Of("int", "string", "object", "long") : _random.Next(12) == 0 ? $"(int, {Type()})" : _random.Next(5) == 0 ? $"{Of("System.Collections.Generic.List<", "System.Func<", "System.Func<int, ")}{Type()}>" : Type();

        private string Head(string type, string[] before)
        {
            var kind = Of("partial class", "partial class", "partial class", "partial struct", "partial struct", "partial record", "partial record struct");
            var list = _random.Next(3) == 0;
            var on = kind == "partial class" && before.Length > 0 && _random.Next(2) == 0 ? Of(before) : null;
            string[] bases = [.. new[] { on, list ? "System.Collections.Generic.IEnumerable<int>" : null, _random.Next(3) == 0 ? "I" : null }.OfType<string>()];
            var given = kind.Contains("record", StringComparison.Ordinal) && _random.Next(2) == 0 ? "(int K, string S)" : "";

            // What a value of one may be taken for, of another declared before it.
            var converted = before.Length > 0 && on is null && _random.Next(4) == 0 ? $"public static implicit operator {Of(before)}({type} one) => default;" : "";
            return $"public {kind} {type}{given} {(bases.Length > 0 ? ": " + string.Join(", ", bases) : "")} {{ {(list ? Loops : "")} {converted}";
        }

        private string Member(string type) => _random.Next(32) switch
        {
            0 or 1 => $"public {type}() {{ }}",
            2 or 3 => $"public {type}(int one) {{ }}",
            4 or 5 => $"public {type}(string one) {{ }}",
            6 => $"public {type}(out {Type()} one) {{ one = default; }}",
            7 => $"public {type}({Of("System.Action<", "System.Func<")}{Type()}> one) {{ }}",
            8 => $"public {type}(params {Type()} one) {{ }}",
            9 or 10 => $"public new {Any()} P {{ get; set; }}",
            11 => $"public {Any()} Q {{ get; set; }}",
            12 => $"public required {Of("int", "string")} {Of("Q", "R")} {{ get; set; }}",
            13 => $"private {Any()} _held;",
            14 => $"public void Add({Of("int", "string", "object")} one) {{ }}",
            15 => $"public {Any()} Select(System.Func<int, {Type()}> each) => default;",
            16 => $"public {Any()} Select(System.Func<int, {Any()}> each, int more = 0) => default;",
            17 => $"public {Any()} Run({Parameter()} one) => default;",
            18 => $"public int this[{Any()} at] => 0;",
            20 => $"public void Deconstruct(out {Any()} one, out {Any()} two) => throw null;",
            21 => $"public System.Collections.Generic.List<{Type()}>.Enumerator GetEnumerator() => default;",
            22 => $"public System.Runtime.CompilerServices.TaskAwaiter<{Type()}> GetAwaiter() => default;",
            23 => "public void Dispose() { }",
            24 => $"public static {Type()} operator +({type} one, {Any()} two) => default;",
            25 => $"public {Any()} Where(System.Func<{Any()}, bool> each) => default;",
            26 => $"public {Any()} Go({Any()} one{Rest()}) => default;",
            27 => $"public static {Any()} Take({Parameter()} one) => default;",
            28 => $"private {type}({Of("int", "string", "")}{Of(" one", " two")}) {{ }}".Replace("( one)", "()", StringComparison.Ordinal).Replace("( two)", "()", StringComparison.Ordinal),
            29 => $"public {type}(in {Any()} one, int two = 0) {{ }}",
            30 => $"public event System.Action<{Type()}> Heard;",
            31 => Of($"public class Inner {{ public {Any()} P {{ get; set; }} }}", $"public class Inner {{ public {Any()} P {{ get; set; }} }}", $"public bool Equals({type} one) => true;", $"public bool Equals({Of("string", "int", "object")} one, int more = 0) => true;", "public override int GetHashCode() => 1;", "public override string ToString() => null;", "public override bool Equals(object one) => true;"),
            _ => _random.Next(4) == 0 ? $"public static implicit operator int({type} one) => 0;" : $"public {Any()} Held;",
        };

        private string Making()
        {
            var at = _random.Next(3).ToString(CultureInfo.InvariantCulture);
            return _random.Next(6) switch
            {
                0 or 1 => $"public static {Type()} Make{at}() => default;",
                2 => $"public static {Any()} Value{at};",
                3 => $"public static void Out{at}(out {Type()} one) => one = default;",
                4 => $"public static System.Func<{Type()}> Func{at};",
                _ => $"public static Takes Takes{at};",
            };
        }

        /// <summary>What a method may be given.</summary>
        private string Parameter() => _random.Next(9) switch
        {
            0 or 1 => $"System.Func<{Type()}>",
            2 => $"System.Func<int, {Type()}>",
            3 => $"System.Action<{Type()}>",
            4 => $"params {Type()}",
            5 => "H",
            6 => Of("object", "string", "int"),
            _ => Any(),
        };

        private string Rest() => Of("", "", ", int more = 0", ", string more = null", ", params int[] more");

        private string Taking()
            => _random.Next(3) == 0
                ? $"public static {Any()} {Of("Take", "Run")}<T>({Of("T", "T", "System.Func<T>", "System.Collections.Generic.List<T>")} one{Rest()}) {Constraint()} => default;"
                : Parameter() is var given && given.StartsWith("params", StringComparison.Ordinal) ? $"public static {Any()} {Of("Take", "Run")}({given} one) => default;"
                : $"public {Of("static ", "static ", "")}{Any()} {Of("Take", "Run")}({given} one{Rest()}) => default;";

        private string Constraint() => Of("", "where T : new()", "where T : new()", "where T : unmanaged", "where T : unmanaged", "where T : class", "where T : struct", "where T : notnull");

        private string Extending() => _random.Next(5) switch
        {
            0 => $"public static {Any()} {Of("Take", "Run", "Go")}(this {Of("Takes", "object", Type())} on, {Any()} one) => default;",
            1 => $"public static {Any()} {Of("Take", "Run", "Go")}<T>(this T on, int one = 0) {Constraint()} => default;",
            3 => $"public static {Any()} {Of("Select", "Where", "GetEnumerator", "GetAwaiter", "Add", "Deconstruct")}<T>(this T on{Of("", $", {Any()} one", $", System.Func<int, {Any()}> each", $", out {Any()} one, out {Any()} two")}) {Constraint()} => throw null;",
            2 => $"extension({Of("Takes", "object", Type())} on) {{ public {Any()} {Of("Take", "Run", "Go")}({Any()} one) => default; }}",
            _ => $"extension<T>(T on) {Constraint()} {{ public {Any()} {Of("Take", "Run", "Go")}(int one = 0) => default; }}",
        };

        private string Value()
        {
            var at = _random.Next(3).ToString(CultureInfo.InvariantCulture);
            return Of($"Makes.Make{at}()", $"Makes.Make{at}()", $"Makes.Value{at}", $"Makes.Func{at}()", $"Makes.Make{at}().P", $"Makes.Value{at}.Held");
        }

        private string Given(int deep) => _random.Next(deep > 0 ? 14 : 8) switch
        {
            0 or 1 => Value(),
            2 => Of("new()", "new(1)", "new(\"\")", "new(1) { P = 1 }"),
            3 => Of("new() { P = 1 }", "new() { P = \"\" }", "new() { Q = 1 }", "new() { P = new() }"),
            4 => Of("[1, 2]", "[]", "[\"\"]"),
            5 => Of("1", "\"\"", "default"),
            6 => "$\"{1}\"",
            7 => $"Takes.{Of("Take", "Run")}({Value()})",
            8 or 9 => $"() => {Given(deep - 1)}",
            10 => $"one => {Given(deep - 1)}",
            11 => $"(int one) => {Given(deep - 1)}",
            12 => Of("one => one.P", "one => Takes.Take(one)", "one => one.Go()", "one => one with { }", "one => one with { P = new() }", "one => one[1]", "one => one + 1", "Takes.Take", "Makes.Make0", $"(true ? {Given(0)} : {Given(0)})", $"(1 switch {{ 1 => {Given(0)}, _ => {Given(0)} }})", $"({Given(0)}, {Given(0)})", "one => { foreach (var each in one) return each; return default; }", "one => { var (left, right) = one; return left; }", "async one => await one", "one => { using (one) return 1; }"),
            _ => $"delegate {{ return {Given(0)}; }}",
        };

        private string Using() => _random.Next(20) switch
        {
            0 or 1 or 2 => $"Takes.{Of("Take", "Run")}({Given(2)});",
            3 => $"new Takes().{Of("Take", "Run")}({Given(2)});",
            4 => $"{Value()}.{Of("Take", "Run", "Go")}({Of("", "1", Given(1))});",
            5 => $"{{ Makes.Out{_random.Next(3).ToString(CultureInfo.InvariantCulture)}(out var given); Takes.{Of("Take", "Run")}(given); }}",
            6 => $"_ = from one in {Value()} select {Given(1)};",
            8 => $"foreach (var each in {Value()}) Takes.Take(each);",
            9 => Of($"{{ var (left, right) = {Value()}; Takes.Take(left); }}", $"{{ object left; object right; (left, right) = (null, {Value()}); }}", $"{{ object left; (_, (left, _)) = (1, {Value()}); (left, _) = ([], {Given(0)}); }}"),
            10 => $"Takes.Run(await {Value()});",
            11 => $"{{ using var held = {Value()}; }}",
            12 => $"Takes.Take({Value()} + {Of(Value(), "1")});",
            13 => $"_ = from one in {Value()} where one != null select {Given(1)};",
            14 => $"{Type()} said{_random.Next(1000).ToString(CultureInfo.InvariantCulture)} = {Given(1)};",
            15 => Of($"_ = {Value()} is {{ P: 1 }} or (_, 1) or [1, ..];", $"_ = ({Value()}, 1) is ({{ }}, 1);", $"_ = (1, {Value()}) is (1, (_, _));", $"_ = {Value()} is var (_, _);", $"_ = ({Value()}, 1) is (var (_, _), 1);", $"_ = (1, {Value()}) switch {{ var (_, (_, _)) => {Given(0)} }};", $"foreach (var (left, _) in new[] {{ {Value()} }}) Takes.Take(left);", $"_ = ({Value()}, 1) switch {{ ((var left, _), 1) => {Given(0)}, (_, _) => {Given(0)} }};"),
            16 => $"Own({Given(1)});",
            18 => $"Makes.Value{_random.Next(3).ToString(CultureInfo.InvariantCulture)} = {Given(0)};",
            17 => $"{{ static object Near<T>(T one) {Constraint()} => null; Takes.Run(Near({Value()})); }}",
            7 => $"{{ var held = {Value()}; {Of("held.Go()", "Takes.Take(held)", "held.Run(1)")}; }}",
            19 when _random.Next(3) == 0 => Of($"_ = \"\" + {Value()};", $"_ = $\"{{{Value()}}}\";", $"_ = $\"{{({Value()}, 1)}}\";", $"_ = string.Concat({Value()}, 1);", $"_ = string.Join(\"\", 1, {Value()});"),
            19 when _random.Next(2) == 0 => $"_ = {Value()}.{Of("Equals(" + Value() + ")", "Equals(\"\")", "GetHashCode()", "ToString()", "K", "S", "Take(1)", "Take(\"\")", "Go(\"\")")};",
            _ => $"Takes.{Of("Take", "Run")}({Of("1, 2", "1", "\"\", 1")});",
        };
    }
}
