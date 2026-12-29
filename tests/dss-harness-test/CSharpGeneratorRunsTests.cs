using System.Text.Json.Nodes;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.Hosts;
using DssHarness.Core.Processes;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace DssHarness.Tests;

/// <summary>The program a tree's generators are run through, against a start of the compiler for each project, by the machine's own SDK.</summary>
public sealed class CSharpGeneratorRunsTests : IDisposable
{
    private static readonly string Framework = $"net{Environment.Version.Major}.{Environment.Version.Minor}";

    private readonly TempDirectory _temp = new();
    private readonly Started _machine = new(new HarnessFactory().ProcessRunner);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <inheritdoc/>
    public void Dispose() => _temp.Dispose();

    /// <summary>
    /// Every file the SDK's own generators write - of a component, a regular expression, a JSON context and a logger's messages, over two projects, one referring to the other - is byte for byte a start's, at the same path,
    /// whichever project the one process ran before, by the compiler of the newest SDK of each release this machine lists. Red where a run through it writes another file, or another text of one.
    /// </summary>
    [Theory]
    [InlineData(10)]
    [InlineData(11)]
    public async Task WhatTheSdksGeneratorsWrite_IsByteForByteWhatAStartOfTheCompilerWrites(int release)
    {
        var sdk = await CSharpBuildToolTests.NewestAsync(_machine, release);
        var framework = $"net{release}.0";
        await WriteAsync(
            ("global.json", $"{{ \"sdk\": {{ \"version\": \"{sdk}\", \"rollForward\": \"disable\" }} }}\n"),
            ("Lib/Lib.csproj", $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>{framework}</TargetFramework></PropertyGroup></Project>\n"),
            ("Lib/Lib.cs", """
                using System.Text.Json.Serialization;
                using System.Text.RegularExpressions;

                namespace Lib;

                public sealed record Order(int Id, string Name);

                [JsonSerializable(typeof(Order))] public partial class Orders : JsonSerializerContext;

                public static partial class Names { [GeneratedRegex("^[a-z]+(-[0-9]{2,4})?$")] public static partial Regex Name(); }
                """),
            ("App/App.csproj", $"<Project Sdk=\"Microsoft.NET.Sdk.Razor\"><PropertyGroup><TargetFramework>{framework}</TargetFramework></PropertyGroup><ItemGroup><FrameworkReference Include=\"Microsoft.AspNetCore.App\" /><ProjectReference Include=\"../Lib/Lib.csproj\" /></ItemGroup></Project>\n"),
            ("App/Page.razor", "@page \"/\"\n<h1>@Title</h1>\n@code { string Title => Lib.Names.Name().ToString(); }\n"),
            ("App/Said.cs", "using Microsoft.Extensions.Logging;\n\nnamespace App;\n\npublic static partial class Said { [LoggerMessage(1, LogLevel.Information, \"Order {Id} sent\")] public static partial void Sent(ILogger logger, int id); }\n"));
        string[] projects = [_temp.Combine("Lib", "Lib.csproj"), _temp.Combine("App", "App.csproj")];
        await BuildToolAsync("build", projects[0]);
        var (starts, program) = (Asker(through: null), Asker(CSharpBuildTool.Program));
        var alone = new List<string>();
        var through = new List<string>();

        foreach (var project in projects)
        {
            alone.AddRange(Written(await RunAsync(starts, await ReadAsync(project), "alone-")));
        }

        _machine.Requests.Clear();
        var bind = CodeGraphBind.Begin();

        foreach (var project in projects)
        {
            through.AddRange(Written(await RunAsync(program, await ReadAsync(project), "asked-")));
        }

        NothingSaid(await bind.EndAsync());
        Assert.Equal(alone, through);
        Assert.All(["Page_razor", "RegexGenerator", "Orders.", "LoggerMessage"], made => Assert.Contains(through, file => file.Contains(made, StringComparison.Ordinal)));
        Assert.Contains(sdk, Assert.Single(_machine.Requests, ThroughTheProgram).Arguments[^1], StringComparison.Ordinal);
        Assert.DoesNotContain(_machine.Requests, OfTheCompiler);

        // Each file's path in the run's folder, with every byte of it.
        static List<string> Written(CSharpGenerated made)
        {
            Assert.Null(made.Why);
            Assert.Null(made.Stopped);
            return [.. made.Files.Select(file => $"{file[(file.IndexOf("generated", StringComparison.Ordinal) + "generated".Length)..]}\n{Convert.ToBase64String(File.ReadAllBytes(file))}")];
        }
    }

    /// <summary>
    /// Two projects whose generators are two versions of one assembly, each beside its own version of another it calls, have each its own run, as has the first run again. Red where a run is served by the
    /// assembly of that name another loaded.
    /// </summary>
    [Fact]
    public async Task TwoVersionsOfOneGenerator_AndOfWhatItLoads_AreEachItsOwnProjects()
    {
        var read = await OneAsync();
        var (first, second) = (Generator("first", "made.AddSource(\"Made.g.cs\", \"// first \" + Helping.Word)", helper: "one"), Generator("second", "made.AddSource(\"Made.g.cs\", \"// second \" + Helping.Word)", helper: "two"));

        var (made, said) = await RunsAsync(read, first, second, first);

        NothingSaid(said);
        Assert.Equal(["// first one", "// second two", "// first one"], made.Select(Text));
        ByOneProcess(starts: 0);
    }

    /// <summary>
    /// What a run leaves of the process - a static member, the current folder, a variable, the cultures, the console's own writer - no later one finds, and what it writes to the console is no answer. Red where the
    /// second run is told anything of the first's.
    /// </summary>
    [Fact]
    public async Task WhatARunLeavesOfTheProcess_NoLaterOneFinds()
    {
        var read = await OneAsync();
        var generator = Generator("traces", """
            {
                made.AddSource("Made.g.cs", "// " + ++Ran + " " + System.IO.Path.GetFileName(System.Environment.CurrentDirectory) + " " + (System.Environment.GetEnvironmentVariable("A_TRACE") ?? "unset")
                    + " " + (System.Globalization.CultureInfo.CurrentCulture.Name == "fr-CA") + " " + (System.Globalization.CultureInfo.DefaultThreadCurrentCulture?.Name ?? "none"));
                System.Console.WriteLine("written by a generator");
                System.Console.SetOut(System.IO.TextWriter.Null);
                System.Environment.SetEnvironmentVariable("A_TRACE", "set");
                System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.DefaultThreadCurrentCulture = new("fr-CA");
                System.IO.Directory.SetCurrentDirectory(System.IO.Path.GetTempPath());
            }
            """);

        var (made, said) = await RunsAsync(read, generator, generator);

        NothingSaid(said);
        Assert.Equal(["// 1 Lib unset False none", "// 1 Lib unset False none"], made.Select(Text));
        ByOneProcess(starts: 0);
    }

    /// <summary>
    /// A generator that ends the process, by itself or by a failure on a thread of its own, or that waits for ever, as it writes or once what it left is finalized, costs its project's run alone: a start of the compiler runs it, and each later project of the same analyzers
    /// at once; the others are run by another process of the program; and it is said once. Red where the sync waits for ever, another project is left to a start, or nothing is said.
    /// </summary>
    [Theory]
    [InlineData("System.Environment.Exit(3)")]
    [InlineData("{ var failing = new System.Threading.Thread(() => throw new System.InvalidOperationException(\"no\")); failing.Start(); failing.Join(); }")]
    [InlineData("System.Threading.Thread.Sleep(-1)")]
    [InlineData("Making.Leaves()")]
    public async Task AGeneratorThatEndsTheProcess_OrNeverReturns_IsRunByAStart_TheRestGoingOn(string does)
    {
        var read = await OneAsync();
        var (ends, other) = (Generator("ends", OnlyFirst(does)), Generator("other", "made.AddSource(\"Made.g.cs\", \"// other\")"));

        var (made, said) = await RunsAsync(read, other, ends, other, ends);

        Assert.Equal(["// other", "// made", "// other", "// made"], made.Select(Text));
        Assert.Contains($"the generators of '{read.Project}' are run by a start of its compiler, as are those of each project that has the same", Assert.Single(said), StringComparison.Ordinal);
        Assert.Equal(2, _machine.Requests.Count(ThroughTheProgram));
        Assert.Equal(2, _machine.Requests.Count(OfTheCompiler));
    }

    /// <summary>
    /// A generator that fails in the program and not by its own start is that start's, and said; one that fails by both is the project's own failure, in the compiler's words, with nothing said of the program. Red where the
    /// program's failure is the project's, or either is said as the other.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AGeneratorThatFails_IsRunAgainByAStart_WhichSays(bool always)
    {
        const string Fails = "throw new System.InvalidOperationException(\"no\")";
        var read = await OneAsync();

        var (made, said) = await RunsAsync(read, Generator("fails", always ? Fails : OnlyFirst(Fails)));

        ByOneProcess(starts: 1);

        if (always)
        {
            Assert.Contains("CS8785", Assert.Single(made).Why, StringComparison.Ordinal);
            NothingSaid(said);
        }
        else
        {
            Assert.Equal("// made", Text(Assert.Single(made)));
            Assert.Contains("did not run them as that does", Assert.Single(said), StringComparison.Ordinal);
        }
    }

    /// <summary>A generator's file written again between two runs of one process is the one the second loads, and no run holds it from being written. Red where the first load serves both, or the file cannot be replaced.</summary>
    [Fact]
    public async Task AGeneratorsFileWrittenAgain_IsWhatTheNextRunLoads()
    {
        var read = await OneAsync();
        var (generator, newer) = (Generator("held", "made.AddSource(\"Made.g.cs\", \"// first\")"), Generator("newer", "made.AddSource(\"Made.g.cs\", \"// second\")"));
        var bind = CodeGraphBind.Begin();
        var asker = Asker(CSharpBuildTool.Program);
        _machine.Requests.Clear();

        var first = await RunAsync(asker, read, "a", generator);
        File.Copy(newer, generator, overwrite: true);
        var second = await RunAsync(asker, read, "b", generator);

        NothingSaid(await bind.EndAsync());
        Assert.Equal(["// first", "// second"], [Text(first), Text(second)]);
        ByOneProcess(starts: 0);
        Assert.Empty(Directory.EnumerateDirectories(_temp.Combine("graph"), "analyzers", SearchOption.AllDirectories));
    }

    /// <summary>A program whose runs took it more memory than a new one costs to begin is ended after the run, and the next is another's, nothing said. Red where one process takes all that every run leaves it.</summary>
    [Fact]
    public async Task AProgramThatItsRunsFilled_IsBegunAnewForTheNext()
    {
        var read = await OneAsync();
        var (small, large) = (Generator("small", "made.AddSource(\"Made.g.cs\", \"// small\")"), Generator("large", "{ Kept = System.GC.AllocateUninitializedArray<byte>(600 << 20); System.Array.Fill(Kept, (byte)1); made.AddSource(\"Made.g.cs\", \"// large\"); }"));

        var (made, said) = await RunsAsync(read, small, large, small);

        NothingSaid(said);
        Assert.Equal(["// small", "// large", "// small"], made.Select(Text));
        Assert.Equal(2, _machine.Requests.Count(ThroughTheProgram));
        Assert.DoesNotContain(_machine.Requests, OfTheCompiler);
    }

    /// <summary>A generator that lacks an assembly fails for it as under a start, though the tool has one of that name beside the program. Red where the program hands it the tool's own.</summary>
    [Fact]
    public async Task AGeneratorThatLacksAnAssemblyTheToolHas_FailsAsUnderAStart()
    {
        var yaml = Path.Combine(AppContext.BaseDirectory, "YamlDotNet.dll");
        var read = await OneAsync();

        var (made, said) = await RunsAsync(read, Generator("lacks", "made.AddSource(\"Made.g.cs\", \"// \" + new YamlDotNet.Serialization.SerializerBuilder().Build().Serialize(1))", references: yaml));

        Assert.Contains("YamlDotNet", Assert.Single(made).Why, StringComparison.Ordinal);
        NothingSaid(said);
    }

    /// <summary>A program that does not run leaves every project's generators to starts of the compiler, said once with why, and none is started for it again. Red where a project has no generated file for it.</summary>
    [Fact]
    public async Task AProgramThatDoesNotRun_LeavesEachRunToAStart_SaidOnce()
    {
        var read = await OneAsync();
        var generator = Generator("other", "made.AddSource(\"Made.g.cs\", \"// other\")");
        var gone = _temp.Combine("gone.dll");
        var bind = CodeGraphBind.Begin();
        var asker = Asker(gone);
        _machine.Requests.Clear();

        CSharpGenerated[] made = [await RunAsync(asker, read, "a", generator), await RunAsync(asker, read, "b", generator)];

        Assert.Contains("does not run, so each project's are run by a start of its compiler", Assert.Single(await bind.EndAsync()), StringComparison.Ordinal);
        Assert.Equal(["// other", "// other"], made.Select(Text));
        Assert.Single(_machine.Requests, request => request.Arguments.Contains(gone));
        Assert.Equal(2, _machine.Requests.Count(OfTheCompiler));
    }

    /// <summary>Two programs, of two compilers, that end uncleanly at once are each said, in the order they were begun. Red where each says it as it ends, from a thread of its own, into one list.</summary>
    /// <param name="by">What each program ends by: its input's end or the stop, whichever it would meet first.</param>
    [Theory]
    [InlineData(nameof(EndsUnwell.By.ItsInput))]
    [InlineData(nameof(EndsUnwell.By.TheStop))]
    public async Task TwoProgramsThatCannotBeEnded_AreEachSaid_InTheOrderTheyWereBegun(string by)
    {
        var compiler = (await OneAsync()).Compiler!;
        string[] compilers = [compiler, Path.Combine(Path.GetDirectoryName(compiler)!, ".", Path.GetFileName(compiler))];
        var runs = new CSharpGeneratorRuns(new Unended(_machine, Enum.Parse<EndsUnwell.By>(by)), CSharpProjects.Settings.ToDictionary(set => set.Key, set => (string?)set.Value, StringComparer.Ordinal), CSharpBuildTool.Program);

        foreach (var one in compilers)
        {
            Assert.NotNull(await runs.RunAsync(_temp.Combine("Lib", "Lib.csproj"), one, ["/help"], string.Empty, _temp.Path, Token));
        }

        var said = await runs.LetGoAsync();

        Assert.Equal(2, said.Count);
        Assert.All(compilers.Zip(said), one => Assert.Contains($"'{one.First}', did not end well", one.Second, StringComparison.Ordinal));
    }

    /// <summary>Ends none of two programs well: the first begun is said so some time after the second.</summary>
    private sealed class Unended(IProcessRunner inner, EndsUnwell.By by) : IProcessRunner
    {
        private readonly TaskCompletionSource _second = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _begun;

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            var first = Interlocked.Increment(ref _begun) == 1;

            return EndsUnwell.RunAsync(inner, request, FailsAsync, by, cancellationToken);

            async Task<Exception> FailsAsync()
            {
                if (first)
                {
                    await _second.Task.WaitAsync(Token);
                    await Task.Delay(TimeSpan.FromMilliseconds(200), Token);
                }

                _second.TrySetResult();
                return new ProcessStoppedException("a process could not be ended", cancellationToken);
            }
        }

        public ProgramLocation Locate(string command) => inner.Locate(command);

        public ProgramLocation Locate(string command, string startsIn) => inner.Locate(command, startsIn);
    }

    private static bool ThroughTheProgram(ProcessRequest request) => request.Arguments.Contains(CSharpBuildTool.Program) && request.Arguments.Contains("compiler");

    private static bool OfTheCompiler(ProcessRequest request) => request.Arguments is ["exec", var compiler, ..] && Path.GetFileName(compiler) == "csc.dll";

    private void ByOneProcess(int starts)
    {
        Assert.Single(_machine.Requests, ThroughTheProgram);
        Assert.Equal(starts, _machine.Requests.Count(OfTheCompiler));
    }

    private static void NothingSaid(IReadOnlyList<string> said) => Assert.True(said.Count == 0, string.Join('\n', said));

    private static string Text(CSharpGenerated made)
    {
        Assert.Null(made.Why);
        Assert.Null(made.Stopped);
        return File.ReadAllText(Assert.Single(made.Files, file => Path.GetFileName(file) == "Made.g.cs"));
    }

    /// <summary>A generator's statement that does <paramref name="does"/> at its first run and, from then on, writes its file: what a mark on the disk tells it.</summary>
    private string OnlyFirst(string does)
        => $"{{ var mark = {JsonValue.Create(_temp.Combine("mark")).ToJsonString()}; if (!System.IO.File.Exists(mark)) {{ System.IO.File.WriteAllText(mark, \"\"); {does}; }} made.AddSource(\"Made.g.cs\", \"// made\"); }}";

    /// <summary>What each generator, in turn, writes for <paramref name="read"/>'s one build through one program, and what the bind says.</summary>
    private async Task<(IReadOnlyList<CSharpGenerated> Made, IReadOnlyList<string> Said)> RunsAsync(CSharpProjectRead read, params IReadOnlyList<string> generators)
    {
        var bind = CodeGraphBind.Begin();
        var asker = Asker(CSharpBuildTool.Program);
        var made = new List<CSharpGenerated>();
        _machine.Requests.Clear();

        foreach (var generator in generators)
        {
            made.Add(await RunAsync(asker, read, $"run{made.Count}", generator));
        }

        return (made, await bind.EndAsync());
    }

    private Task<CSharpGenerated> RunAsync(CSharpProjects asker, CSharpProjectRead read, string place, string? generator = null)
    {
        var at = _temp.Combine("graph", place + Path.GetFileNameWithoutExtension(read.Project));
        var build = Assert.Single(read.Builds);
        return asker.GenerateAsync(read, generator is null ? build : build with { Arguments = [.. build.Arguments, .. Directory.EnumerateFiles(Path.GetDirectoryName(generator)!).Select(file => $"/analyzer:{file}")] }, at, CSharpProjectsTests.Running(at), tree: _temp.Path, cancellationToken: Token);
    }

    private string? _compiler;

    /// <summary>A generator that does <paramref name="writes"/> as it writes, as <c>Making.dll</c> in a folder of its own; with <paramref name="helper"/>, beside a <c>Helping.dll</c> whose word that is.</summary>
    private string Generator(string folder, string writes, string? helper = null, params IReadOnlyList<string> references)
    {
        var place = Directory.CreateDirectory(_temp.Combine("generators", folder)).FullName;
        var with = references.ToList();

        if (helper is not null)
        {
            with.Add(Compiled("Helping", $"public static class Helping {{ public static string Word => \"{helper}\"; }}", place, []));
        }

        return Compiled(
            "Making",
            $$"""
            [Microsoft.CodeAnalysis.Generator] public sealed class Making : Microsoft.CodeAnalysis.IIncrementalGenerator
            {
                public static int Ran;
                public static byte[] Kept;

                // Its finalizer waits for ever.
                private sealed class Left { ~Left() { System.Threading.Thread.Sleep(-1); } }
                [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)] public static void Leaves() => _ = new Left();
                public void Initialize(Microsoft.CodeAnalysis.IncrementalGeneratorInitializationContext context)
                    => context.RegisterSourceOutput(context.CompilationProvider, (made, _) => {{writes}});
            }
            """,
            place,
            [.. with, Path.Combine(Path.GetDirectoryName(_compiler)!, "Microsoft.CodeAnalysis.dll")]);
    }

    private static string Compiled(string name, string source, string place, IReadOnlyList<string> references)
    {
        var file = Path.Combine(place, name + ".dll");
        var made = CSharpCompilation.Create(
            name,
            [CSharpSyntaxTree.ParseText(source, cancellationToken: Token)],
            CSharpTrees.Framework.Concat(references).Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)).Emit(file, cancellationToken: Token);
        Assert.True(made.Success, string.Join("; ", made.Diagnostics));
        return file;
    }

    /// <summary>One library, restored and read, whose compiler each generator of a row is compiled against.</summary>
    private async Task<CSharpProjectRead> OneAsync()
    {
        await WriteAsync(("Lib/Lib.csproj", $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>{Framework}</TargetFramework></PropertyGroup></Project>\n"), ("Lib/Lib.cs", "public class Lib;\n"));
        var read = await ReadAsync(_temp.Combine("Lib", "Lib.csproj"));
        _compiler = read.Compiler;
        return read;
    }

    private async Task<CSharpProjectRead> ReadAsync(string project)
    {
        var read = await Asker(through: null).AskAsync(project, CSharpProjectsTests.Intermediate(project), root: _temp.Path, cancellationToken: Token);
        Assert.Null(read.Why);
        return read;
    }

    /// <summary>The files, and each project restored from no source.</summary>
    private async Task WriteAsync(params IReadOnlyList<(string Path, string Text)> files)
    {
        Assert.SkipUnless(_machine.Locate(CSharpProjects.Dotnet).Present, "The build tool is not on this machine.");
        _ = CSharpTrees.Write(_temp, [.. files, ("Directory.Build.props", "<Project />\n"), ("Directory.Build.targets", "<Project />\n"), ("Directory.Packages.props", "<Project />\n"), ("nuget.config", "<configuration><packageSources><clear /></packageSources></configuration>\n")]);

        foreach (var (path, _) in files.Where(file => file.Path.EndsWith(".csproj", StringComparison.Ordinal)))
        {
            await BuildToolAsync("restore", _temp.Combine(path));
        }
    }

    private async Task BuildToolAsync(string verb, string project)
    {
        var run = await _machine.RunAsync(new ProcessRequest { FileName = CSharpProjects.Dotnet, Arguments = [verb, project, "-nologo"], WorkingDirectory = _temp.Path, Environment = CSharpProjects.Settings.ToDictionary(set => set.Key, set => (string?)set.Value) }, Token);
        Assert.True(run.Succeeded, run.StandardOutput + run.StandardError);
    }

    private CSharpProjects Asker(string? through)
    {
        var asker = new CSharpProjects(_machine, CSharpTrees.Files, TestHost.System);

        if (through is not null)
        {
            asker.AskThrough(through, new CSharpCompilers(_machine, CSharpTrees.Files, TestHost.System).SdkFolderAsync);
        }

        return asker;
    }

    /// <summary>The machine's own programs, what was started of them kept.</summary>
    private sealed class Started(IProcessRunner inner) : IProcessRunner
    {
        public List<ProcessRequest> Requests { get; } = [];

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            return inner.RunAsync(request, cancellationToken);
        }

        public ProgramLocation Locate(string command) => inner.Locate(command);

        public ProgramLocation Locate(string command, string startsIn) => inner.Locate(command, startsIn);
    }
}
