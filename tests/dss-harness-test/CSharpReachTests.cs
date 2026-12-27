using System.Globalization;
using DssHarness.Core;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>
/// A graph taken up after an edit by a process that holds nothing is the graph made whole of the tree as it then stands,
/// byte for byte - each entry, each extract and the link - though it binds the files the edit may reach alone
/// (<see cref="CSharpReach"/>). Held over a small repository of four projects, each of whose files holds lines that may be there
/// or not (<see cref="Corpus"/>): one for each way C# comes to a declaration that a change of another file moves - by a name
/// it writes, and by each construct that looks a member up and writes none. And what an edit binds is what it reaches.
/// </summary>
public sealed class CSharpReachTests
{
    /// <summary>What begins a line of <see cref="Corpus"/> that may be there or not.</summary>
    private const string Maybe = "? ";

    /// <summary>
    /// The seed of <see cref="ManyEdits.EditsMadeAtRandom_LeaveTheGraphTheWholeOneIs"/>, to run one it printed again; null for one of
    /// its own each run.
    /// </summary>
    private static readonly int? Seed = null;

    /// <summary>The repository's files, by path: each line said as it stands, one that may be there or not after <see cref="Maybe"/>.</summary>
    private static readonly (string Path, string Text)[] Corpus =
    [
        ("Base/Bag.cs", """
            using System.Collections;
            namespace Base;
            public class Bag : IEnumerable
            {
                IEnumerator IEnumerable.GetEnumerator() => new List<int>().GetEnumerator();
            ?     public List<int>.Enumerator GetEnumerator() => new();
                public void Add(long one) { }
            ?     public void Add(int one) { }
                public int this[long at] => 1;
            ?     public int this[int at] => 2;
                public int Length => 3;
            ?     public int Count => 4;
            ?     public void Deconstruct(out int one, out int two) => (one, two) = (1, 2);
            ?     public Bag Select(Func<int, int> each) => this;
            ?     public Wait GetAwaiter() => new();
            ?     public ref int GetPinnableReference() => throw new NotSupportedException();
            ?     public Bag Slice(int from, int size) => this;
            }
            """),
        ("Base/Wait.cs", """
            namespace Base;
            public struct Wait : System.Runtime.CompilerServices.INotifyCompletion
            {
                public bool IsCompleted => true;
                public int GetResult() => 1;
                public void OnCompleted(Action then) => then();
            ?     public void UnsafeOnCompleted(Action then) => then();
            }
            """),
        ("Base/BagExtensions.cs", """
            namespace Base;
            public static class BagExtensions
            {
                public static void Deconstruct(this Bag bag, out int one, out int two) => (one, two) = (3, 4);
                public static Bag Select(this Bag bag, Func<int, int> each) => bag;
                public static Bag Where(this Bag bag, Func<int, bool> each) => bag;
                public static Wait GetAwaiter(this Bag bag) => new();
            ?     public static int Twice(this Bag bag) => 2;
            ?     extension(Bag bag) { public int Thrice => 3; }
            }
            """),
        ("Base/Money.cs", """
            namespace Base;
            public class Money
            {
                public Money(long much) { }
            ?     public Money(int much) { }
            ?     public static implicit operator string(Money money) => "";
            ?     public static bool operator ==(Money one, Money two) => true;
            ?     public static bool operator !=(Money one, Money two) => false;
            ?     public static Money operator +(Money one, Money two) => one;
            ?     static Money() { Made = 1; }
                public static int Made { get; set; }
            }
            """),
        ("Base/Plain.cs", """
            namespace Base;
            public class Plain
            {
            ?     public Plain() { Size = 2; }
            ?     public Plain(int size = 1) { Size = size; }
                public int Size { get; set; }
            ?     public int Room { get; } = Constants.Large;
                public virtual void Run() { }
            ?     public virtual void Stop() { }
                public static Plain Make() => new();
            }
            """),
        ("Base/Shapes.cs", """
            namespace Base;
            public interface IRun
            {
                void Run();
            ?     void Stop();
            }
            public record Point(int Left, int Top)
            {
            ?     protected Point(Point from) { Left = from.Left; }
            ?     public int Far => Left + Top;
            }
            public enum Level
            {
                Low,
            ?     Middle,
                High,
            }
            ? public delegate void Heard(int one);
            """),
        ("Base/Constants.cs", """
            namespace Base;
            public static class Constants
            {
                public const int Small = 1;
            ?     public const int Medium = Small + 1;
                public const int Large = Small + 2;
                public const string Rows = "Rows";
            }
            """),
        ("Base/Cells.cs", """
            namespace Base;
            public struct Cell
            {
                public int One;
            ?     private string _two;
            }
            public struct Grid { public Cell Cell; }
            public static class Cells
            {
                public static Grid Make() => default;
                public static int Take<T>(T one) where T : unmanaged => 1;
                public static int Take<T>(T one, int more = 0) => 2;
            }
            """),
        ("App/Grids.cs", """
            namespace App;
            public static class Grids { public static int Go() => Base.Cells.Take(Base.Cells.Make()); }
            """),
        ("Base/Marks.cs", """
            namespace Base;
            [AttributeUsage(AttributeTargets.All, AllowMultiple = true)]
            public class MarkAttribute : Attribute
            {
                public MarkAttribute(object what) { }
            ?     public MarkAttribute(string what) { }
            ?     public int Weight { get; set; }
            }
            """),
        ("Base/Handler.cs", """
            using System.Runtime.CompilerServices;
            namespace Base;
            [InterpolatedStringHandler]
            public ref struct Handler
            {
                public Handler(int literal, int formatted) { }
                public void AppendLiteral(string text) { }
                public void AppendFormatted(object? value) { }
            ?     public void AppendFormatted(int value) { }
            }
            """),
        ("Base/Tools.cs", """
            namespace Base;
            public static class Tools
            {
                public static void Show(object what) { }
            ?     public static void Show(string what) { }
                public static void Say(Handler what) { }
                public static T Give<T>(T what) => what;
            ?     public static int Give(int what, int more = 1) => what;
            }
            """),
        ("Base/Rooms.cs", """
            namespace Base { public class Room { public int Size => 1; } public class Asking { public int Size => 1; } }
            namespace Base.Rooms { public class Room { public int Size => 2; public int Wide => 3; } public delegate int Asking(); }
            """),
        ("Base/House.cs", """
            namespace Base;
            public class House
            {
                public
            ?     Rooms.
                Room Held { get; set; } = null!;
                public
            ?     Rooms.
                Room Kept = null!;
                public
            ?     Rooms.
                Asking Asked { get; set; } = null!;
            }
            public static class HouseExtensions { public static int Asked(this House house) => 1; }
            """),
        ("Lib/Middle.cs", """
            using Base;
            namespace Lib;
            public class Middle : Plain, IRun
            {
                public const int Size2 = Constants.Large;
            ?     public override void Run() { }
            ?     public new void Stop() { }
                public Bag Bag => new() { 1, 2 };
                public Money Money() => new(1);
            }
            """),
        ("Lib/Parts.One.cs", """
            namespace Lib;
            public partial class Parts
            {
                public int One() => 1;
            ?     public int Two() => 2;
            }
            """),
        ("Lib/Parts.Two.cs", """
            namespace Lib;
            public partial class Parts
            {
            ?     public int Three() => One();
            ?     public int Four { get; set; } = 4;
            }
            """),
        ("Lib/Usings.cs", """
            ? global using Held = Base.Bag;
            ? global using static Base.Tools;
            namespace Lib;
            public static class Usings { public static int Go() => 1; }
            """),
        ("App/Houses.cs", """
            using Base;
            namespace App;
            public static class Houses
            {
                public static int Go(House house) => house.Held.Size + house.Asked();
                public static bool Is(object what) => what is House { Kept.Size: 1, Held: { } held };
            }
            """),
        ("Base/Yards.cs", """
            ? using Sized = Base.Rooms.Room;
            ? using Sized = Base.Room;
            namespace Base.Yards;
            ? using Base.Rooms;
            public static class Yard { public static Room Make() => null!; public static Sized Held => null!; }
            """),
        ("App/Yards.cs", """
            namespace App;
            public static class Yards { public static int Go() => Base.Yards.Yard.Make().Size + Base.Yards.Yard.Held.Size; }
            """),
        ("App/Halls.cs", """
            namespace App;
            public static class Held { public static int Size => 1; }
            public static class Halls { public static int Go() => Held.Size; }
            """),
        ("App/Loops.cs", """
            using Base;
            namespace App;
            public static class Loops
            {
                public static int Go(Lib.Middle middle)
                {
                    var all = 0;
                    foreach (var one in middle.Bag) { all++; }
                    var (left, right) = middle.Bag;
                    return all + left + right;
                }
            }
            """),
        ("App/Queries.cs", """
            using Base;
            namespace App;
            public static class Queries
            {
                public static object Go(Lib.Middle middle) => from one in middle.Bag where one > 1 select one;
                public static async Task<int> Wait(Lib.Middle middle) => await middle.Bag;
            }
            """),
        ("App/Places.cs", """
            using Base;
            namespace App;
            public static class Places
            {
                public static int Go(Lib.Middle middle) => middle.Bag[1] + middle.Bag[^1];
                public static bool Is(object what) => what is Bag { Length: 3 } and (1, _);
            }
            """),
        ("App/Values.cs", """
            using Base;
            namespace App;
            public static class Values
            {
                public static void Go(Lib.Middle middle)
                {
                    Tools.Show(middle.Money());
                    Tools.Say($"it is {1}");
                    Tools.Give(3);
                    var same = middle.Money() == middle.Money();
                }
                public static List<Plain> Kept() => Enumerable.Repeat(Plain.Make(), 2).ToList();
                public static Point Moved(Point point) => point with { Left = 2 };
            }
            """),
        ("App/Kinds.cs", """
            using Base;
            namespace App;
            public static class Kinds
            {
                public static Level Go() => Level.High;
                public static Tag Named() => default;
                public static int Runs(Lib.Middle middle) { middle.Run(); return new Lib.Parts().One(); }
            }
            """),
        ("Base/Weight.cs", """
            namespace Base;
            public class Weight
            {
            ?     public override string ToString() => "";
            ?     public override bool Equals(object of) => true;
            ?     public override int GetHashCode() => 1;
            }
            """),
        ("Lib/Load.cs", """
            namespace Lib;
            public record Load(Base.Weight Of);
            public struct Pallet { public (int, Base.Weight) Held; }
            """),
        ("App/Weighs.cs", """
            namespace App;
            public static class Weighs
            {
                public static bool Same(Lib.Pallet one) => one.Equals(null) && (1, one.Held.Item2).Equals(null);
                public static string Says(Lib.Load one) => one.ToString() + new { one.Of }.ToString();
            }
            """),
        ("App/Marked.cs", """
            using Base;
            namespace App;
            [Mark("one")]
            public class Marked : Lib.Middle
            {
                [Mark(Constants.Rows)] public int Go() => Size2;
            }
            """),
        ("App/Tag.cs", """
            ? namespace App { public struct Tag { public int Held; } }
            """),
        ("Base/Tag.cs", """
            namespace Base { public struct Tag { public int Of; } }
            """),
        ("App/Bodies.cs", """
            namespace App;
            public static class Bodies
            {
                public static int Go()
                {
            ?         Kinds.Go();
                    return 1;
                }
            }
            """),
        ("Tests/Shelves.cs", """
            using Xunit;
            namespace Tests;
            public abstract class ShelfTests
            {
                public static IEnumerable<object[]> Rows => [[1]];
                [Theory, MemberData(Base.Constants.Rows)] public void Holds(int size) { }
            }
            """),
        ("Tests/Small.cs", """
            namespace Tests;
            public class SmallShelfTests : ShelfTests
            {
            ?     public static new IEnumerable<object[]> Rows => [[2]];
            }
            """),
        ("Tests/Shared.cs", """
            using Xunit;
            namespace Tests;
            ? [CollectionDefinition("Db")] public class DbCollection : ICollectionFixture<Lib.Parts> { }
            [Collection("Db")] public class DbTests { [Fact] public void Reads() { } }
            """),
    ];

    /// <summary>
    /// Each line that may be there or not, put in or taken out by itself, a sync by a process that holds nothing after each:
    /// the graph is the whole one's every time. The lines are one for each construct that looks a member up without writing its
    /// name - a loop, an await, a query, a deconstruction, an index and a range, a collection's initializer, a pattern, an
    /// interpolated string's handler, an operator and a conversion, a <c>with</c>, a <c>new()</c>, a base's constructor and
    /// an attribute's, a value a call outside is handed - each with what an extension, a base or another overload gave it before; and for
    /// what hides, overrides, answers, shadows and overloads, a constant's and an enum's value, a part, a using of the whole project,
    /// a test's data and a collection.
    /// </summary>
    private static async Task EachLineOfAsync(int share)
    {
        using var tree = await TreeAsync();
        var texts = Texts();
        var lines = Lines().Where((_, at) => at % 4 == share).ToList();
        Write(tree, texts);
        await tree.CommitAsync();
        await tree.ForRun("one").Restarted().SyncAsync();

        foreach (var line in lines)
        {
            texts.Flip(line);
            tree.Write(line.Path, texts.Of(line.Path));
            await SameAsync(tree, $"'{line.Path}', line {line.At.ToString(CultureInfo.InvariantCulture)}: {texts.Line(line)}");
        }
    }

    /// <summary>
    /// The rows of <see cref="EachLineOfAsync"/>, in two classes, and the edits at random in a third: each takes minutes, and
    /// a class is what a runner's shard takes whole.
    /// </summary>
    public sealed class FirstLines
    {
        /// <summary>As <see cref="EachLineOfAsync"/> says, of every fourth line from <paramref name="share"/>.</summary>
        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        public Task EachLineAnotherFileIsBoundBy_PutInOrTakenOut_LeavesTheGraphTheWholeOneIs(int share) => EachLineOfAsync(share);
    }

    /// <summary>The rest of the rows <see cref="FirstLines"/> begins.</summary>
    public sealed class LastLines
    {
        /// <summary>As <see cref="EachLineOfAsync"/> says, of every fourth line from <paramref name="share"/>.</summary>
        [Theory]
        [InlineData(2)]
        [InlineData(3)]
        public Task EachLineAnotherFileIsBoundBy_PutInOrTakenOut_LeavesTheGraphTheWholeOneIs(int share) => EachLineOfAsync(share);
    }

    /// <summary>Edits of many lines, one after another.</summary>
    public sealed class ManyEdits
    {
        /// <summary>
        /// Edits made at random, one to three lines at once, a file taken out, put back or put in another project, each followed
        /// by a sync of a process that holds nothing: the graph is the whole one's after each. The seed is printed, and said where a
        /// row fails.
        /// </summary>
        [Fact]
        public async Task EditsMadeAtRandom_LeaveTheGraphTheWholeOneIs()
        {
            var seed = Seed ?? Random.Shared.Next();
            var random = new Random(seed);
            TestContext.Current.TestOutputHelper?.WriteLine($"the seed is {seed.ToString(CultureInfo.InvariantCulture)}");

            using var tree = await TreeAsync();
            var texts = Texts();
            var lines = Lines();
            Write(tree, texts);
            await tree.CommitAsync();
            await tree.ForRun("one").Restarted().SyncAsync();
            var gone = new HashSet<string>(StringComparer.Ordinal);
            var said = new List<string>();

            for (var step = 0; step < 24; step++)
            {
                var edit = new List<string>();

                foreach (var _ in Enumerable.Range(0, random.Next(1, 4)))
                {
                    var line = lines[random.Next(lines.Count)];
                    texts.Flip(line);
                    edit.Add($"'{line.Path}', line {line.At.ToString(CultureInfo.InvariantCulture)}");

                    if (!gone.Contains(line.Path))
                    {
                        tree.Write(line.Path, texts.Of(line.Path));
                    }
                }

                if (random.Next(4) == 0)
                {
                    var path = Corpus[random.Next(Corpus.Length)].Path;
                    edit.Add($"'{path}' gone or back");

                    if (gone.Remove(path))
                    {
                        tree.Write(path, texts.Of(path));
                    }
                    else
                    {
                        gone.Add(path);
                        File.Delete(Path.Combine(tree.Tree, path));
                    }
                }

                if (random.Next(6) == 0)
                {
                    var moved = Path.Combine(tree.Tree, "Lib", "Bag.cs");
                    edit.Add("'Lib/Bag.cs' written or gone, the text of 'Base/Bag.cs'");

                    if (File.Exists(moved))
                    {
                        File.Delete(moved);
                    }
                    else
                    {
                        tree.Write("Lib/Bag.cs", texts.Of("Base/Bag.cs"));
                    }
                }

                said.Add(string.Join("; ", edit));
                await SameAsync(tree, $"seed {seed.ToString(CultureInfo.InvariantCulture)}, after the edits: {string.Join(" | ", said)}");
            }
        }
    }

    /// <summary>
    /// What an edit gives another binding is what it writes, and no other extract is written: an edit inside a body the file's alone,
    /// however many files name what it declares; an overload come the files that write its name; a type come that no file
    /// writes the name of its own.
    /// </summary>
    [Fact]
    public async Task AnEdit_WritesTheExtractsOfTheFilesItReachesAlone()
    {
        using var tree = await TreeAsync();
        tree.Write("Base/Thing.cs", "namespace Base;\npublic static class Thing { public static int Make(object of) => 1; public static int Hold() => 2; }\n");

        foreach (var at in Enumerable.Range(0, 6))
        {
            tree.Write($"App/Use{at}.cs", $"namespace App;\npublic static class Use{at} {{ public static int Go() => Base.Thing.{(at < 2 ? "Make(\"\")" : "Hold()")}; }}\n");
        }

        await tree.CommitAsync();
        await tree.ForRun("one").Restarted().SyncAsync();

        Assert.Equal(["Base/Thing.cs"], await WrittenAsync("namespace Base;\npublic static class Thing { public static int Make(object of) => 3; public static int Hold() => 2; }\n"));
        Assert.Equal(["App/Use0.cs", "App/Use1.cs", "Base/Thing.cs"], await WrittenAsync("namespace Base;\npublic static class Thing { public static int Make(object of) => 3; public static int Make(string of) => 3; public static int Hold() => 2; }\n"));
        Assert.Equal(["Base/Thing.cs"], await WrittenAsync("namespace Base;\npublic static class Thing { public static int Make(object of) => 3; public static int Make(string of) => 3; public static int Hold() => 2; }\npublic class Unnamed { public int Hold() => 1; }\n"));

        // The files whose extract the sync of the edit wrote anew.
        async Task<IReadOnlyList<string>> WrittenAsync(string text)
        {
            var before = tree.Manifest().Files;
            tree.Write("Base/Thing.cs", text);
            await tree.Restarted().SyncAsync();
            return [.. tree.Manifest().Files.Where(file => file.Value.Extract != before.GetValueOrDefault(file.Key)?.Extract).Select(file => file.Key)];
        }
    }

    /// <summary>
    /// A namespace the project file alone imports, by a source its build writes and the repository holds none of, is told too: taken out and put back, the graph taken up is the whole one's, where a file of another
    /// project hands on a value of a type one brings.
    /// </summary>
    [Fact]
    public async Task ANamespaceTheProjectFileImports_IsTold_WhereNoFileOfTheRepositoryChanged()
    {
        using var tree = await TreeAsync();
        tree.Write("Base/Works.cs", "namespace Base;\npublic static class Works { public static Random Make() => null!; }\n");
        tree.Write("Base/Takes.cs", "namespace Base;\npublic static class Takes { public static void Take(System.Random one) { } public static void Take(object one, int more = 0) { } }\n");
        tree.Write("App/Uses.cs", "namespace App;\npublic static class Uses { public static void Go() => Base.Takes.Take(Base.Works.Make()); }\n");
        await tree.CommitAsync();
        await tree.ForRun("one").Restarted().SyncAsync();
        var bound = Graph(tree)["extract App/Uses.cs"];

        tree.Project("Base/Base.csproj", new MsbuildProject { LangVersion = "preview", BuildWrites = false });
        await SameAsync(tree, "with no namespace the project imports");
        Assert.NotEqual(bound, Graph(tree)["extract App/Uses.cs"]);

        tree.Project("Base/Base.csproj", new MsbuildProject { LangVersion = "preview" });
        await SameAsync(tree, "with them again");
        Assert.Equal(bound, Graph(tree)["extract App/Uses.cs"]);
    }

    /// <summary>
    /// A property or a field that is of another type now is found wherever it was, so the files bound to it are asked, and one a text of an attribute may name
    /// and one that writes its name in a lambda whose parameters say no type, which the compiler tries for several - never each that writes its name of something else, before a dot on no value among them, nor what calls a member written with its name. Where what a member is of may decide which is found or
    /// called now - one that may be called, one of its type's own name, one that is more than of another type -, each that writes its name is asked but one the compiler proves to mean another by it; and all that write it, where C# looks it up and no code writes it.
    /// </summary>
    [Theory]
    [InlineData("Room Folder { get; set; }", "Hall Folder { get; set; }", "Folder", "bound")]
    [InlineData("Room Folder => null!;", "Hall Folder => null!;", "Folder", "bound")]
    [InlineData("Room Folder;", "Hall Folder;", "Folder", "bound")]
    [InlineData("Room Folder { get; set; }", "System.Action Folder { get; set; }", "Folder", "looked up")]
    [InlineData("Room Folder { get; set; }", "Hall Folder { get; }", "Folder", "looked up")]
    [InlineData("Room Folder { get; set; }", "Hall Folder;", "Folder", "looked up")]
    [InlineData("Room Room { get; set; }", "Hall Room { get; set; }", "Room", "named")]
    [InlineData("Room Hall { get; set; }", "Hall Hall { get; set; }", "Hall", "named")]
    [InlineData("Room Current { get; set; }", "Hall Current { get; set; }", "Current", "written")]
    [InlineData("Room Folder() => null!;", "Hall Folder() => null!;", "Folder", "looked up")]
    public void AMemberOfAnotherType_IsAskedOfTheFilesBoundToIt(string before, string after, string name, string by)
    {
        static string House(string member) => $"public class House {{ public {member} }}";
        (string Path, string Text)[] tree =
        [
            ("House.cs", House(after)),
            ("Rooms.cs", "public class Room { } public class Hall { }"),
            ("Uses.cs", $"class Uses {{ object Go(House house) => house.{name}; }}"),
            ("Texts.cs", $"class Texts {{ [System.Obsolete(\"{name}\")] void Go() {{ }} }}"),
            ("Names.cs", $"class Names {{ int {name} = 1; }}"),
            ("Tries.cs", $"class Tries {{ System.Func<Tries, int> Go = one => one.{name}; }}"),
            ("Alone.cs", $"class Alone {{ System.Func<string, int> Go = one => {name}.Of(one) + (one is {{ Length: 1 }} ? 1 : 0); }}"),
            ("Patterns.cs", $"class Patterns {{ System.Func<House, bool> Go = one => one is {{ {name}.Length: 1 }}; }}"),
            ("Said.cs", $"class Said {{ [System.Obsolete(nameof(House.{name}))] public void Named() {{ }} }}"),
            ("Calls.cs", "class Calls { void Go(Other one) => one.Named(); }"),
            ("Typed.cs", "class Typed { System.Func<string, int> Go = (string one) => one.Length; }"),
            ("Others.cs", "class Others { }"),
        ];
        var trees = tree.Select(file => (Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree)Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(file.Text, path: file.Path)).ToList();
        var compiled = new CSharpCompiled("House.csproj", "net10.0", Microsoft.CodeAnalysis.CSharp.CSharpCompilation.Create("House", trees,
            [Microsoft.CodeAnalysis.MetadataReference.CreateFromFile(typeof(object).Assembly.Location)]), [], [], null);
        IReadOnlyList<CSharpReach.Seen> seen = [.. trees.Select(file => new CSharpReach.Seen(file.FilePath, new CSharpSurface(file.GetCompilationUnitRoot())))];
        var rows = Rows(House(before));
        var was = new FileExtract([new ExtractNode("t:House.Of", CodeNodeKinds.Member, name, $"House.{name}", 1, 1, name) { At = rows.Single(row => row.Kind == ExtractSurfaceKinds.Member).At }])
        {
            Surface = new ExtractSurface(["House.csproj|net10.0"], rows),
        };
        var uses = new FileExtract([]) { References = [new ExtractReference("t:Uses.Go", CodeEdgeKinds.Uses, "Of", 1) { Targets = ["t:House.Of"] }] };

        var asked = new CSharpReach([new("House.cs", was, Untold: false, [seen[0].Surface], ["House.csproj|net10.0"])])
            .Files([compiled], seen, [.. tree.Select(file => file.Path)], tree.Select(file => file.Path).ToHashSet(StringComparer.Ordinal), path => path == "Uses.cs" ? uses : new FileExtract([]), tree => tree.FilePath, TestContext.Current.CancellationToken);

        Assert.NotNull(asked);
        Assert.Equal(by switch
        {
            "written" => ["Alone.cs", "Calls.cs", "Names.cs", "Patterns.cs", "Said.cs", "Texts.cs", "Tries.cs", "Uses.cs"],
            "looked up" => ["Alone.cs", "Calls.cs", "Patterns.cs", "Said.cs", "Tries.cs", "Uses.cs"],
            "named" => ["Calls.cs", "Patterns.cs", "Said.cs", "Tries.cs", "Uses.cs"],
            _ => (IEnumerable<string>)["Patterns.cs", "Said.cs", "Texts.cs", "Tries.cs", "Uses.cs"],
        }, asked.Except(["House.cs", "Rooms.cs"]).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A generic that makes otherwise of what it is given, by its code alone, has every file asked: one that hands its own type
    /// parameter on to it makes as it does, and no word of that one changed. One whose code changed and makes as it did has
    /// none asked, and so has one that came.
    /// </summary>
    [Theory]
    [InlineData("public static object Go<T>() => null!;", "public static object Go<T>() => System.Activator.CreateInstance<T>()!;", true)]
    [InlineData("public static object Go<T>() => System.Activator.CreateInstance<T>()!;", "public static object Go<T>() => null!;", true)]
    [InlineData("public static object Go<T>() => null!;", "public static object Go<T>() => typeof(T).Name;", false)]
    [InlineData("public static object Go<T>() => System.Activator.CreateInstance<T>()!;", "public static object Go<T>() { return System.Activator.CreateInstance<T>()!; }", false)]
    [InlineData("", "public static object Go<T>() => System.Activator.CreateInstance<T>()!;", false)]
    [InlineData("public static object Go<T>() => System.Activator.CreateInstance<T>()!; public static object Go<T>(int n) => n;", "public static object Go<T>() => System.Activator.CreateInstance<T>()!; public static object Go<T>(int n) => System.Activator.CreateInstance<T>()!;", true)]
    [InlineData("public static object Go<T>() => System.Activator.CreateInstance<T>()!; public static object Go<T>(int n) => n;", "public static object Go<T>() => 1; public static object Go<T>(int n) => System.Activator.CreateInstance<T>()!;", true)]
    [InlineData("public interface IGo { object Go<T>(); }", "public interface IGo { object Go<T>(); } public class Gone : IGo { public object Go<T>() => System.Activator.CreateInstance<T>()!; }", true)]
    [InlineData("public interface IGo { object Go<T>(); } public class A { public object Go<T>() => System.Activator.CreateInstance<T>()!; }", "public interface IGo { object Go<T>(); } public class A { public object Go<T>() => System.Activator.CreateInstance<T>()!; } public class B : A, IGo { }", true)]
    public void AGenericThatMakesOtherwiseOfWhatItIsGiven_HasEveryFileAsked(string before, string after, bool every)
    {
        static Microsoft.CodeAnalysis.CSharp.CSharpCompilation Compiled(string code) => Microsoft.CodeAnalysis.CSharp.CSharpCompilation.Create(
            "Made",
            [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText($"public static class Made {{ {code} }}", path: "Made.cs"), Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText("class Other { }", path: "Other.cs")],
            [Microsoft.CodeAnalysis.MetadataReference.CreateFromFile(typeof(object).Assembly.Location)]);
        static CSharpSurface Shown(Microsoft.CodeAnalysis.CSharp.CSharpCompilation compilation, int at)
            => new((Microsoft.CodeAnalysis.CSharp.Syntax.CompilationUnitSyntax)compilation.SyntaxTrees[at].GetRoot(TestContext.Current.CancellationToken), new CSharpMeaning(compilation.GetSemanticModel(compilation.SyntaxTrees[at]), new CSharpAttributeClasses()));
        var now = Compiled(after);
        var was = new FileExtract([]) { Surface = new ExtractSurface(["Made.csproj|net10.0"], Shown(Compiled(before), 0).Rows) };

        var asked = new CSharpReach([new("Made.cs", was, Untold: false, [Shown(now, 0)], ["Made.csproj|net10.0"])])
            .Files([new CSharpCompiled("Made.csproj", "net10.0", now, [], [], null)], [new("Made.cs", Shown(now, 0)), new("Other.cs", Shown(now, 1))], ["Made.cs", "Other.cs"], new HashSet<string>(StringComparer.Ordinal) { "Made.cs", "Other.cs" }, _ => new FileExtract([]), tree => tree.FilePath, TestContext.Current.CancellationToken);

        Assert.Equal(every, asked is null);
        Assert.DoesNotContain("Other.cs", asked ?? []);
    }

    /// <summary>What each generic method of a type answers is told in work linear in them, and in the members of the interface they answer.</summary>
    [Fact]
    public void WhatATypesGenericsAnswer_IsShownInWorkLinearInThem()
        => LinearWork.Holds(
            size =>
            {
                var compilation = Microsoft.CodeAnalysis.CSharp.CSharpCompilation.Create(
                    "Answers",
                    [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText($"interface IGo {{ {string.Concat(Enumerable.Range(0, size).Select(at => $"void Go{at}<T>(); "))} }} class Go : IGo {{ {string.Concat(Enumerable.Range(0, size).Select(at => $"public void Go{at}<T>() {{ }} "))} }}")],
                    [Microsoft.CodeAnalysis.MetadataReference.CreateFromFile(typeof(object).Assembly.Location)]);
                var methods = compilation.GetTypeByMetadataName("Go")!.GetMembers().OfType<Microsoft.CodeAnalysis.IMethodSymbol>().Where(method => method.IsGenericMethod).ToList();
                var makers = CSharpMakers.Of(compilation);

                return () => Assert.All(methods, method => Assert.Contains(CSharpMakers.Answering, makers.Shown(method, method.TypeParameters)!, StringComparison.Ordinal));
            },
            50,
            "what a type's generics answer");

    /// <summary>
    /// What a structure holds decides whether it is <c>unmanaged</c>, and so which method a call given one takes: where that may be otherwise, each file that writes the name of
    /// anything written with it is asked - one it is held in, one a member gives, one a delegate does -, and never where it holds what is of a class whatever moved.
    /// </summary>
    [Theory]
    [InlineData("struct Inner { private int _one; }", "struct Inner { private string _one; }", true)]
    [InlineData("struct Inner { private string _one; }", "struct Inner { }", true)]
    [InlineData("struct Inner { int One { get; } }", "struct Inner { string One { get; } }", true)]
    [InlineData("struct Inner { string One { get => \"\"; } }", "struct Inner { string One { get => field; } }", true)]
    [InlineData("struct Inner(string one) { int Go() => 1; }", "struct Inner(string one) { int Go() => one.Length; }", true)]
    [InlineData("record struct Inner(int One);", "record struct Inner(string One);", true)]
    [InlineData("struct Inner { private int _one; private string _two; }", "struct Inner { private long _one; private string _two; }", false)]
    [InlineData("struct Inner { private int _one; }", "struct Inner { private int _one; static string Two; }", false)]
    [InlineData("struct Inner { int Go() => 1; }", "struct Inner { int Go() => 2; }", false)]
    [InlineData("class Inner { private int _one; }", "class Inner { private string _one; }", false)]
    public void AStructureThatMayBeUnmanagedOtherwise_IsAskedOfWhateverIsWrittenWithIt(string before, string after, bool every)
    {
        (string Path, string Text)[] tree =
        [
            ("Inner.cs", after),
            ("Outer.cs", "struct Outer { public Inner Held; } struct Sure { public Inner Held; public string Other; } delegate Outer Gives();"),
            ("Makes.cs", "class Makes { public static Outer Make() => default; public static Gives Given; }"),
            ("Calls.cs", "class Calls { void Go() => Takes.Take(Makes.Make()); }"),
            ("Raises.cs", "class Raises { void Go() => Takes.Take(Makes.Given()); }"),
            ("Sures.cs", "class Sures { void Go(Sure one) => Takes.Take(one); }"),
            ("Takes.cs", "class Takes { public static void Take<T>(T one) where T : unmanaged { } }"),
        ];
        var trees = tree.Select(file => (Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree)Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(file.Text, path: file.Path)).ToList();
        var compiled = new CSharpCompiled("Inner.csproj", "net10.0", Microsoft.CodeAnalysis.CSharp.CSharpCompilation.Create("Inner", trees,
            [Microsoft.CodeAnalysis.MetadataReference.CreateFromFile(typeof(object).Assembly.Location)]), [], [], null);
        IReadOnlyList<CSharpReach.Seen> seen = [.. trees.Select(file => new CSharpReach.Seen(file.FilePath, new CSharpSurface(file.GetCompilationUnitRoot())))];
        var was = new FileExtract([]) { Surface = new ExtractSurface(["Inner.csproj|net10.0"], Rows(before)) };

        var asked = new CSharpReach([new("Inner.cs", was, Untold: false, [seen[0].Surface], ["Inner.csproj|net10.0"])])
            .Files([compiled], seen, [.. tree.Select(file => file.Path)], tree.Select(file => file.Path).ToHashSet(StringComparer.Ordinal), _ => new FileExtract([]), tree => tree.FilePath, TestContext.Current.CancellationToken);

        Assert.NotNull(asked);
        Assert.Equal(every ? ["Calls.cs", "Makes.cs", "Outer.cs", "Raises.cs"] : [], asked.Except(["Inner.cs"]).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A file whose call the compiler gives another method once a file it never names changed is asked, though its last binding says nothing of what moved: one that makes a value of no
    /// type it writes - by a member it gives it, or a constructor - in a function whatever its parameters say, for the compiler tries that for each type it may be; one given a structure by a constructor; one that
    /// writes a structure by an alias of the whole project. That the call takes another method, and that both trees compile, is the compiler's own word.
    /// </summary>
    [Theory]
    [InlineData("class B : A { public new string P { get; set; } }", "class B : A { public new int P { get; set; } }", "Takes.Run(() => new() { P = 1 });")]
    [InlineData("class B : A { public new string P { get; set; } }", "class B : A { public new int P { get; set; } }", "Takes.Run(delegate { return new() { P = 1 }; });")]
    [InlineData("class B : A { public new string P { get; set; } }", "class B : A { public new int P { get; set; } }", "Takes.Run((int one) => new() { P = one });")]
    [InlineData("class B : A { public new string P { get; set; } }", "class B : A { public new int P { get; set; } }", "Takes.Run(() => { return true ? new() { P = 1 } : null; });")]
    [InlineData("class B : A { public new D In { get; } = new(); } class D { public string P { get; set; } }", "class B : A { public new D In { get; } = new(); } class D { public int P { get; set; } }", "Takes.Run(() => new() { In = { P = 1 } });")]
    [InlineData("class B : A { public B() { } public B(string one) { } }", "class B : A { public B() { } public B(int one) { } }", "Takes.Run(() => new(1));")]
    [InlineData("class B : A { public B() { } public B(string one) { } }", "class B : A { public B() { } public B(int one) { } }", "Takes.Run((int one) => new(one));")]
    [InlineData("class B : A { }", "class B : A { public required string Q { get; set; } }", "Takes.Run(() => new());")]
    [InlineData("struct Cell { int _one; }", "struct Cell { string _one; }", "new Reader(out var cell); Takes.Take(cell);")]
    [InlineData("struct Cell { int _one; }", "struct Cell { string _one; }", "new Reader(one => Takes.Take(one));")]
    [InlineData("struct Cell { int _one; }", "struct Cell { string _one; }", "P one = default; Takes.Take(one);")]
    [InlineData("struct Cell { int _one; }", "struct Cell { string _one; }", "Takes.Take(Makes.Make());")]
    public void ACallThatTakesAnotherMethod_IsAskedAgain_ThoughItsFileNamesNothingThatMoved(string before, string after, string call)
    {
        var token = TestContext.Current.CancellationToken;
        var given = call.Contains("(int one) =>", StringComparison.Ordinal) ? "System.Func<int, {0}>" : "System.Func<{0}>";
        var cell = before.StartsWith("struct", StringComparison.Ordinal);
        (string Path, string Text)[] Tree(string moved) =>
        [
            ("Moved.cs", moved),
            ("Global.cs", cell ? "global using P = Cell;" : "class E { public int P { get; set; } }"),
            ("A.cs", "class A { public A() { } public A(int one) { } public int P { get; set; } public E In { get; } = new(); }".Replace("public E In { get; } = new();", cell ? "" : "public E In { get; } = new();", StringComparison.Ordinal)),
            ("Takes.cs", cell
                ? "static class Takes { public static void Take<T>(T one) where T : unmanaged { } public static void Take<T>(T one, int more = 0) { } }"
                : $"static class Takes {{ public static void Run({string.Format(CultureInfo.InvariantCulture, given, "A")} one) {{ }} public static void Run({string.Format(CultureInfo.InvariantCulture, given, "B")} one) {{ }} }}"),
            ("Makes.cs", cell ? "struct Outer { P Held; } class Makes { public static Outer Make() => default; }" : "class Makes { }"),
            ("Reader.cs", cell ? "class Reader { public Reader(out Cell cell) => cell = default; public Reader(System.Action<Cell> one) { } }" : "class Reader { }"),
            ("Uses.cs", $"class Uses {{ void Go() {{ {call} }} }}"),
            ("Others.cs", "class Others { object Go() => new Others(); Others Other(System.Func<Others> one) => Other(() => new Others { Zed = 1 }); int Zed; Others Made() => new() { Zed = 2 }; }"),
        ];
        Microsoft.CodeAnalysis.CSharp.CSharpCompilation Compiled(string moved)
            => Microsoft.CodeAnalysis.CSharp.CSharpCompilation.Create(
                "Moved",
                Tree(moved).Select(file => Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(file.Text, path: file.Path, cancellationToken: token)),
                [Microsoft.CodeAnalysis.MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
                new Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions(Microsoft.CodeAnalysis.OutputKind.DynamicallyLinkedLibrary));
        string[] Taken(string moved)
        {
            var compilation = Compiled(moved);
            Assert.Empty(compilation.GetDiagnostics(token).Where(each => each.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error));
            var uses = compilation.SyntaxTrees.Single(file => file.FilePath == "Uses.cs");
            var model = compilation.GetSemanticModel(uses);
            return [.. uses.GetRoot(token).DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.InvocationExpressionSyntax>().Select(each => Microsoft.CodeAnalysis.CSharp.CSharpExtensions.GetSymbolInfo(model, each, token).Symbol!.OriginalDefinition.ToDisplayString())];
        }

        Assert.NotEqual(Taken(before), Taken(after));

        var now = Compiled(after);
        IReadOnlyList<CSharpReach.Seen> seen = [.. now.SyntaxTrees.Select(file => new CSharpReach.Seen(file.FilePath, new CSharpSurface((Microsoft.CodeAnalysis.CSharp.Syntax.CompilationUnitSyntax)file.GetRoot(token))))];
        var was = new FileExtract([]) { Surface = new ExtractSurface(["Moved.csproj|net10.0"], Rows(before)) };
        var paths = Tree(after).Select(file => file.Path).ToList();

        var asked = new CSharpReach([new("Moved.cs", was, Untold: false, [seen[0].Surface], ["Moved.csproj|net10.0"])])
            .Files([new CSharpCompiled("Moved.csproj", "net10.0", now, [], [], null)], seen, paths, paths.ToHashSet(StringComparer.Ordinal), _ => new FileExtract([]), tree => tree.FilePath, TestContext.Current.CancellationToken);

        Assert.NotNull(asked);
        Assert.Contains("Uses.cs", asked);
        Assert.DoesNotContain("Others.cs", asked);
    }

    /// <summary>
    /// Which structures may be <c>unmanaged</c> otherwise is told in work linear in what they hold: a structure of many fields, each of another structure that moved, is read once, whatever comes of its fields.
    /// </summary>
    [Fact]
    public void WhatAStructureHolds_IsFollowedInStepsOfItsFields()
    {
        LinearWork.Holds(
            fields =>
            {
                string Inner(string held) => string.Concat(Enumerable.Range(0, fields).Select(at => $"struct S{at.ToString(CultureInfo.InvariantCulture)} {{ {held} _one; }} "));
                var outer = $"struct Outer {{ string _last; {string.Concat(Enumerable.Range(0, fields).Select(at => $"S{at.ToString(CultureInfo.InvariantCulture)} _f{at.ToString(CultureInfo.InvariantCulture)}; "))}}} "
                    + $"struct Every {{ {string.Concat(Enumerable.Range(0, fields).Select(at => $"S{at.ToString(CultureInfo.InvariantCulture)} _f{at.ToString(CultureInfo.InvariantCulture)}; "))}}}";
                var trees = new[] { ("Inner.cs", Inner("string")), ("Outer.cs", outer) }.Select(file => Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(file.Item2, path: file.Item1)).ToList();
                var compiled = new CSharpCompiled("Inner.csproj", "net10.0", Microsoft.CodeAnalysis.CSharp.CSharpCompilation.Create("Inner", trees, [Microsoft.CodeAnalysis.MetadataReference.CreateFromFile(typeof(object).Assembly.Location)]), [], [], null);
                IReadOnlyList<CSharpReach.Seen> seen = [.. trees.Select(file => new CSharpReach.Seen(file.FilePath, new CSharpSurface((Microsoft.CodeAnalysis.CSharp.Syntax.CompilationUnitSyntax)file.GetRoot())))];
                var was = new FileExtract([]) { Surface = new ExtractSurface(["Inner.csproj|net10.0"], Rows(Inner("int"))) };
                _ = compiled.Compilation!.GlobalNamespace.GetTypeMembers("Outer").Single().GetMembers();
                return () => Assert.Contains("Outer.cs", new CSharpReach([new("Inner.cs", was, Untold: false, [seen[0].Surface], ["Inner.csproj|net10.0"])])
                    .Files([compiled], seen, ["Inner.cs", "Outer.cs"], new HashSet<string>(["Inner.cs", "Outer.cs"], StringComparer.Ordinal), _ => new FileExtract([]), tree => tree.FilePath, CancellationToken.None)!);
            },
            100);
    }

    /// <summary>
    /// Who is asked for a constructor that moved is told in work linear in the code: types each built on the one before are looked at once, whatever stands above each, and a method's constraints are read once,
    /// however many it has.
    /// </summary>
    [Fact]
    public void WhoIsAskedForAConstructor_IsToldInStepsOfTheCode()
    {
        LinearWork.Holds(
            types =>
            {
                static string Each(int count, string between, Func<string, string> one) => string.Join(between, Enumerable.Range(0, count).Select(at => one(at.ToString(CultureInfo.InvariantCulture))));
                const string Moved = "class T0 { public T0(int one) { } }";
                var texts = new[]
                {
                    ("Moved.cs", "class T0 { public T0() { } }"),
                    ("Types.cs", string.Concat(Enumerable.Range(1, types).Select(at => $"class T{at.ToString(CultureInfo.InvariantCulture)} : T{(at - 1).ToString(CultureInfo.InvariantCulture)} {{ }} "))),
                    ("Takes.cs", $"static class Takes {{ public static T0 Held; public static void Take<{Each(types, ", ", at => $"P{at}")}>({Each(types, ", ", at => $"P{at} one{at}")}) {Each(types, " ", at => $"where P{at} : new()")} {{ }} }}"),
                    ("Uses.cs", "class Uses { void Go() { Takes.Take(Takes.Held); } }"),
                };
                var trees = texts.Select(file => Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(file.Item2, path: file.Item1)).ToList();
                var compiled = new CSharpCompiled("Types.csproj", "net10.0", Microsoft.CodeAnalysis.CSharp.CSharpCompilation.Create("Types", trees, [Microsoft.CodeAnalysis.MetadataReference.CreateFromFile(typeof(object).Assembly.Location)]), [], [], null);
                var was = new FileExtract([]) { Surface = new ExtractSurface(["Types.csproj|net10.0"], Rows(Moved)) };
                var paths = texts.Select(file => file.Item1).ToHashSet(StringComparer.Ordinal);
                _ = CSharpLibraryQuestions.Of([compiled.Compilation!]);

                return () =>
                {
                    IReadOnlyList<CSharpReach.Seen> seen = [.. trees.Select(file => new CSharpReach.Seen(file.FilePath, new CSharpSurface((Microsoft.CodeAnalysis.CSharp.Syntax.CompilationUnitSyntax)file.GetRoot())))];
                    Assert.Contains("Uses.cs", new CSharpReach([new("Moved.cs", was, Untold: false, [seen[0].Surface], ["Types.csproj|net10.0"])])
                        .Files([compiled], seen, [.. paths], paths, _ => new FileExtract([]), tree => tree.FilePath, CancellationToken.None)!);
                };
            },
            100);
    }

    /// <summary>
    /// Of several errors one is told, the same whatever order the compiler gives them in: what is said of it is part of a project's key, by which its files are bound again.
    /// </summary>
    [Fact]
    public void TheErrorTold_IsTheFirstInTheCode_WhateverOrderTheCompilerGivesThemIn()
    {
        var errors = Microsoft.CodeAnalysis.CSharp.CSharpCompilation.Create("Errors", [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText("class One { Second of; First on; }", cancellationToken: TestContext.Current.CancellationToken)]).GetDiagnostics(TestContext.Current.CancellationToken);
        var told = CSharpCompilations.FirstError(errors);

        Assert.NotNull(told);
        Assert.True(errors.Count(error => error.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error) > 2);
        Assert.Equal(told.ToString(), CSharpCompilations.FirstError(errors.Reverse())?.ToString());
        Assert.Null(CSharpCompilations.FirstError([]));
    }

    /// <summary>
    /// What a file shows is read in work linear in the file: a step each token.
    /// </summary>
    [Fact]
    public void WhatAFileShows_IsReadInStepsOfItsTokens()
    {
        LinearWork.Holds(
            members =>
            {
                var text = $"class Thing {{ {string.Concat(Enumerable.Range(0, members).Select(at => $"public int M{at.ToString(CultureInfo.InvariantCulture)}(int of) => of; "))} }}";
                return () => Rows(text);
            },
            200);
    }

    /// <summary>
    /// What a file shows another moves by what a binding of another file reads of it alone: a body, a comment, a local and a
    /// line moved show nothing new; a member's type, its parameter's name, whether it is given a value, a constant's value and
    /// whether a constructor hands its making on do.
    /// </summary>
    [Theory]
    [InlineData("int Go() => 1;", "int Go() { var one = 2; return one; }", false)]
    [InlineData("int Go() => 1;", "\n\n/* said */ int Go() => 1;", false)]
    [InlineData("int Go() => 1;", "async int Go() => 1;", false)]
    [InlineData("int Go() => 1;", "long Go() => 1;", true)]
    [InlineData("int Go(int one) => 1;", "int Go(int two) => 1;", true)]
    [InlineData("int Go(int one = 1) => 1;", "int Go(int one = 2) => 1;", true)]
    [InlineData("int go;", "int go = 1;", true)]
    [InlineData("int go = 1;", "int go = 2;", false)]
    [InlineData("const int Go = 1;", "const int Go = 2;", true)]
    [InlineData("Thing() { } Thing(int one) { }", "Thing() : this(1) { } Thing(int one) { }", true)]
    [InlineData("Thing() { } Thing(int one) { }", "Thing() : base() { } Thing(int one) { }", false)]
    [InlineData("int Go { get => 1; }", "int Go => 2;", false)]
    [InlineData("int Go { get; }", "int Go { get; set; }", true)]
    public void WhatAFileShows_MovesByWhatAnotherFileReadsOfIt(string before, string after, bool moves)
        => Assert.Equal(moves, !Rows($"class Thing {{ {before} }}").Select(Alike).SequenceEqual(Rows($"class Thing {{ {after} }}").Select(Alike)));

    private static (string, string, string, string) Alike(ExtractSurfaceRow row) => (row.Kind, row.In, row.Name, row.Digest);

    private static IReadOnlyList<ExtractSurfaceRow> Rows(string text)
        => new CSharpSurface(Microsoft.CodeAnalysis.CSharp.SyntaxFactory.ParseCompilationUnit(text)).Rows;

    /// <summary>A tree of the four projects, each referencing those before it, and nothing they compile yet.</summary>
    private static async Task<CodebaseGraphTree> TreeAsync()
    {
        var tree = await CodebaseGraphTree.CreateAsync();
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        tree.Project("Base/Base.csproj", new MsbuildProject { LangVersion = "preview" });
        tree.Project("Lib/Lib.csproj", new MsbuildProject { LangVersion = "preview", References = ["../Base/Base.csproj"] });
        tree.Project("App/App.csproj", new MsbuildProject { LangVersion = "preview", References = ["../Base/Base.csproj", "../Lib/Lib.csproj"] });
        tree.Project("Tests/Tests.csproj", new MsbuildProject { LangVersion = "preview", Packages = ["xunit.v3"], References = ["../Base/Base.csproj", "../Lib/Lib.csproj"] });
        return tree;
    }

    /// <summary>
    /// The graph a process that holds nothing takes up of the tree as it stands, held to the one made whole of it by another:
    /// the manifest's entries, each extract and the link's record as they are on disk.
    /// </summary>
    private static async Task SameAsync(CodebaseGraphTree tree, string after)
    {
        await tree.ForRun("one").Restarted().SyncAsync();
        var one = Graph(tree);
        await tree.ForRun("whole").Restarted().SyncAsync(rebuild: true);
        var whole = Graph(tree);

        foreach (var (name, text) in whole)
        {
            Assert.True(one.TryGetValue(name, out var held), $"the graph taken up holds no '{name}', {after}");
            Assert.True(text == held, $"the graph taken up holds '{name}' otherwise than the whole one, {after}\nwhole: {text}\ntaken up: {held}");
        }

        Assert.True(one.Count == whole.Count, $"the graph taken up holds {string.Join(", ", one.Keys.Except(whole.Keys, StringComparer.Ordinal))} besides, {after}");
    }

    /// <summary>What the run's graph holds: each entry of its manifest, each extract one names, and each node and edge of its link.</summary>
    private static SortedDictionary<string, string> Graph(CodebaseGraphTree tree)
    {
        var graph = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var symbols = tree.Symbols();

        foreach (var (path, entry) in tree.Manifest().Files)
        {
            // When its file was last written is no part of what is bound: one edited and put back keeps the time it was read at.
            graph[$"entry {path}"] = (entry with { Mtime = null }).ToString();
            graph[$"extract {path}"] = entry.Extract is { } name ? CodebaseGraphTree.ExtractText(tree.Run.GraphExtractFile(name)) : string.Empty;
        }

        foreach (var node in symbols.Nodes)
        {
            graph[$"node {node.Id}"] = $"{node.Handle} {node.Kind} {string.Join(", ", node.Paths)}";
        }

        foreach (var from in symbols.Edges.GroupBy(edge => edge.From, StringComparer.Ordinal))
        {
            graph[$"edges {from.Key}"] = string.Join('\n', from);
        }

        graph["external"] = string.Join('\n', symbols.External);
        graph["signs"] = string.Join('\n', symbols.Signs.Select(signs => $"{signs.Key}: {string.Join("; ", signs.Value)}"));
        return graph;
    }

    private static void Write(CodebaseGraphTree tree, CorpusTexts texts)
    {
        foreach (var (path, _) in Corpus)
        {
            tree.Write(path, texts.Of(path));
        }
    }

    /// <summary>Each line of the corpus that may be there or not.</summary>
    private static List<(string Path, int At)> Lines()
        => [.. Corpus.SelectMany(file => file.Text.Split('\n').Select((line, at) => (file.Path, At: at, Line: line))).Where(line => line.Line.StartsWith(Maybe, StringComparison.Ordinal)).Select(line => (line.Path, line.At))];

    /// <summary>The corpus with every other line that may be there or not in it.</summary>
    private static CorpusTexts Texts() => new([.. Lines().Where((_, at) => at % 2 == 0)]);

    /// <summary>The corpus's texts, with the lines that are there now of those that may be.</summary>
    /// <param name="there">The lines there.</param>
    private sealed class CorpusTexts(HashSet<(string Path, int At)> there)
    {
        public void Flip((string Path, int At) line)
        {
            if (!there.Remove(line))
            {
                there.Add(line);
            }
        }

        /// <summary>What <paramref name="line"/> says, and whether it is there.</summary>
        public string Line((string Path, int At) line)
            => $"{(there.Contains(line) ? "in" : "out")}: {Corpus.Single(file => file.Path == line.Path).Text.Split('\n')[line.At]}";

        public string Of(string path)
            => string.Concat(Corpus.Single(file => file.Path == path).Text.Split('\n')
                .Select((line, at) => (Line: line.TrimEnd('\r'), At: at))
                .Where(line => !line.Line.StartsWith(Maybe, StringComparison.Ordinal) || there.Contains((path, line.At)))
                .Select(line => (line.Line.StartsWith(Maybe, StringComparison.Ordinal) ? line.Line[Maybe.Length..] : line.Line) + "\n"));
    }
}
