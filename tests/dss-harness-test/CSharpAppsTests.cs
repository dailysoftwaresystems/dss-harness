using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.Processes;
using static DssHarness.Tests.CSharpShapes;

namespace DssHarness.Tests;

/// <summary>File-based C# apps - a <c>.cs</c> of its own project, as <c>dotnet run app.cs</c> runs one - in the graph, by the machine's own SDKs.</summary>
public sealed class CSharpAppsTests
{
    /// <summary>
    /// An app is bound as its own build compiles it: what it calls of the library it names is linked, under the constant its own <c>#:property</c> defines; a change of that library chooses the test of an app that is itself a test and none beside it, and one of
    /// the library's project every test of it; what its code or a directive says anew is read at the next sync. A file with no directive that no project compiles, and one whose directive the SDK does not take, are bound to nothing and say why.
    /// Red where an app is taken for a file no project compiles, as it was: it has no edge, and no change reaches a test of it.
    /// </summary>
    [Theory]
    [InlineData(10)]
    [InlineData(11)]
    public async Task AnApp_IsBoundByItsOwnBuild(int release)
    {
        const string Main = "csharp:/app/tools/app.cs:Program.<Main>$(string[])";
        const string Of = "csharp:/Lib/Shop.Prices.Of(int)";
        const string Apart = "csharp:/Lib/Shop.Prices.Apart(int)";
        const string App = "#!/usr/bin/env dotnet\n#:project ../Lib/Lib.csproj\n#:property DefineConstants=$(DefineConstants);SAID\n#:property PublishAot=false\n\nusing Shop;\n\n#if SAID\nConsole.WriteLine(Prices.Of(1));\n#else\nConsole.WriteLine(Prices.Apart(1));\n#endif\n";
        const string Bogus = "its project 'tools/bogus.cs' is not compiled: the SDK builds no project of it: bogus.cs(1): ";
        using var tree = await CodebaseGraphTree.CreateAsync();
        var asked = ApartFrom(tree, ("xunit.v3", XunitRelease));
        var library = await PlacedAsync(tree, release);
        tree.Write("tools/app.cs", App);
        tree.Write("tools/plain.cs", "public static class Plain\n{\n    public static int Of() => Shop.Prices.Of(1);\n}\n");
        tree.Write("tools/bogus.cs", "#:bogus it\n\nConsole.WriteLine(Shop.Prices.Of(1));\n");
        tree.Write("checks/Checks.cs", $"#:project ../Lib/Lib.csproj\n#:package xunit.v3@{XunitRelease}\n#:property PublishAot=false\n\nusing Shop;\nusing Xunit;\n\n" + Tested(("Prices", "Prices")));
        await CommittedAsync(tree);

        Assert.Equal(["Checks.cs", "app.cs", "bogus.cs"], asked.Taken());
        Assert.Equal([Of], CalledBy(tree, Main));
        Assert.Equal(
            ["contains file:tools/app.cs msbuild:tools/app.cs 1", $"{CodeEdgeKinds.ProjectReference} msbuild:tools/app.cs msbuild:Lib/Lib.csproj 2"],
            tree.Symbols().Edges.Where(edge => edge.From == "msbuild:tools/app.cs" || edge.To == "msbuild:tools/app.cs").Select(edge => $"{edge.Kind} {edge.From} {edge.To} {edge.Line}").Order(StringComparer.Ordinal));

        using (var read = (await tree.ReadOnlyAsync())!)
        {
            Assert.Null(read.Extract("tools/app.cs")!.Unbound);
            Assert.Null(read.Extract("checks/Checks.cs")!.Unbound);
            Assert.Equal("no project's build compiles it", read.Extract("tools/plain.cs")!.Unbound);
            Assert.StartsWith(Bogus, read.Extract("tools/bogus.cs")!.Unbound, StringComparison.Ordinal);
        }

        tree.Write("Lib/Prices.cs", Priced("Prices").Replace(Was, "Of(int cents) => cents + 0;", StringComparison.Ordinal));
        var answer = await AskedAsync(tree);
        Assert.Equal(["OfPrices"], answer.Tests.Select(reach => reach.Test.Name));
        Assert.Equal(["tools/plain.cs"], answer.Doubts.Select(doubt => doubt.Path));
        Assert.Empty(answer.Lacking);

        tree.Write("Lib/Prices.cs", Priced("Prices"));
        tree.Write("Lib/Lib.csproj", library.Replace("</PropertyGroup>", "<Nullable>enable</Nullable></PropertyGroup>", StringComparison.Ordinal));
        Assert.Equal(["ApartPrices", "OfPrices"], (await AskedAsync(tree)).Tests.Select(reach => reach.Test.Name).Order(StringComparer.Ordinal));
        tree.Write("Lib/Lib.csproj", library);

        // A code edit asks nothing of its build but what no sync could read before; a directive's asks the app again.
        await tree.SyncAsync();
        asked.Taken();
        tree.Write("tools/app.cs", App.Replace("Prices.Of(1)", "Prices.Of(1) + Prices.Apart(1)", StringComparison.Ordinal));
        await tree.SyncAsync();
        Assert.Equal(["bogus.cs"], asked.Taken());
        Assert.Equal([Apart, Of], CalledBy(tree, Main));
        tree.Write("tools/app.cs", App.Replace(";SAID\n", ";OTHER\n", StringComparison.Ordinal));
        await tree.SyncAsync();
        Assert.Equal(["app.cs", "bogus.cs"], asked.Taken());
        Assert.Equal([Apart], CalledBy(tree, Main));
    }

    /// <summary>
    /// An app that takes another file of its folder in, names another app and names a library by its folder is bound to all three, and the file it takes in is bound by its build, as the .NET 11 SDK builds them.
    /// Red where a directive's file is not of the build: that file is bound by none, and what the other app declares is not found.
    /// </summary>
    [Fact]
    public async Task AnAppOfOthers_IsBoundToEach()
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        ApartFrom(tree);
        await PlacedAsync(tree, 11);
        tree.Write("tools/caller.cs", "#:include Kit.cs\n#:ref helping.cs\n#:project ../Lib\n#:property PublishAot=false\n\nConsole.WriteLine(Kit.Of() + Helping.Of() + Shop.Prices.Of(1));\n");
        tree.Write("tools/Kit.cs", "public static class Kit\n{\n    public static int Of() => 1;\n}\n");
        tree.Write("tools/helping.cs", "#:property OutputType=Library\n#:property PublishAot=false\n\npublic static class Helping\n{\n    public static int Of() => 2;\n}\n");
        await CommittedAsync(tree);

        using (var read = (await tree.ReadOnlyAsync())!)
        {
            SaysNothing(new[] { "tools/caller.cs", "tools/Kit.cs", "tools/helping.cs" }.Select(path => read.Extract(path)!.Unbound).OfType<string>());
        }

        Assert.Equal(["Helping.Of", "Kit.Of", "Shop.Prices.Of"], tree.Symbols().Edges.Where(edge => edge.Kind == CodeEdgeKinds.Calls && edge.From.Contains("<Main>$", StringComparison.Ordinal))
            .Select(edge => edge.To[(edge.To.LastIndexOf('/') + 1)..^(edge.To.Length - edge.To.IndexOf('(', StringComparison.Ordinal))]).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// An app whose evaluation is by the folder MSBuild was started in is bound as a run of its own evaluates it, by a program started there, where the one every project shares was started in another's folder. Red where what that one
    /// does not answer leaves the app bound to nothing, as off Windows every app that names a library was: no start can be given a project that is no file.
    /// </summary>
    [Fact]
    public async Task AnAppReadByTheFolderItIsBuiltFrom_IsBoundAsARunOfItsOwn()
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        ApartFrom(tree);
        await PlacedAsync(tree, 11);
        tree.Write("Directory.Build.props", "<Project><PropertyGroup><DefineConstants>$(DefineConstants);$([System.IO.Path]::GetFileName('$(MSBuildStartupDirectory)'))</DefineConstants></PropertyGroup></Project>\n");
        tree.Write("tools/app.cs", "#:project ../Lib/Lib.csproj\n#:property PublishAot=false\n\n#if tools\nConsole.WriteLine(Shop.Prices.Of(1));\n#else\nConsole.WriteLine(Shop.Prices.Apart(1));\n#endif\n");
        await CommittedAsync(tree);

        using (var read = (await tree.ReadOnlyAsync())!)
        {
            Assert.Null(read.Extract("tools/app.cs")!.Unbound);
        }

        Assert.Equal(["csharp:/Lib/Shop.Prices.Of(int)"], CalledBy(tree, "csharp:/app/tools/app.cs:Program.<Main>$(string[])"));
    }

    /// <summary>
    /// An app that refers to another is built by the directives of that one and of each file that one includes, by its name or by a wildcard: one that changes there has both asked again, and one the SDK does not take leaves both bound to nothing.
    /// Their code asks neither. Red where the app's key holds nothing of what the other includes: it stays bound as before.
    /// </summary>
    [Fact]
    public async Task ADirectiveOfAFileAReferredAppIncludes_IsOneOfTheBuildThatRefersToIt()
    {
        const string Names = "#:property Marked=1\n\npublic static class Names;\n";
        const string More = "#:property Marked2=1\n\npublic static class More;\n";
        using var tree = await CodebaseGraphTree.CreateAsync();
        var asked = ApartFrom(tree);
        await PlacedAsync(tree, 11);
        tree.Write("tools/caller.cs", "#:ref ../others/helping.cs\n#:property PublishAot=false\n\nConsole.WriteLine(Helping.Of());\n");
        tree.Write("others/helping.cs", "#:include Names.cs\n#:include more/*.cs\n#:property OutputType=Library\n#:property PublishAot=false\n\npublic static class Helping\n{\n    public static int Of() => 2;\n}\n");
        tree.Write("others/Names.cs", Names);
        tree.Write("others/more/More.cs", More);
        await CommittedAsync(tree);

        using (var read = (await tree.ReadOnlyAsync())!)
        {
            Assert.Null(read.Extract("tools/caller.cs")!.Unbound);
        }

        await tree.SyncAsync();

        Assert.Equal((false, false), await AskedOnAsync("others/Names.cs", Names + "// more\n"));
        Assert.Equal((true, true), await AskedOnAsync("others/Names.cs", Names.Replace("Marked=1", "Marked=2", StringComparison.Ordinal)));
        Assert.Equal((true, true), await AskedOnAsync("others/more/More.cs", More.Replace("Marked2=1", "Marked2=2", StringComparison.Ordinal)));

        await AskedOnAsync("others/Names.cs", "#:bogus it\n" + Names);

        using (var read = (await tree.ReadOnlyAsync())!)
        {
            Assert.StartsWith("its project 'tools/caller.cs' is not compiled: the SDK builds no project of it: Names.cs(1): ", read.Extract("tools/caller.cs")!.Unbound, StringComparison.Ordinal);
        }

        // Whether the app and the one it refers to were asked of after a file was written.
        async Task<(bool Caller, bool Helping)> AskedOnAsync(string path, string text)
        {
            asked.Taken();
            tree.Write(path, text);
            await tree.SyncAsync();
            var taken = asked.Taken();
            return (taken.Contains("caller.cs"), taken.Contains("helping.cs"));
        }
    }

    /// <summary>
    /// Ten folders with such an app each are bound, and one program of a folder's own stands at a time, whatever their number: the next folder's is started once the last one's ended. Red where each stands until the tree is bound, MSBuild loaded in
    /// as many processes as the tree has folders with an app.
    /// </summary>
    [Fact]
    public async Task AppsOfTenFolders_AreAskedOfAFoldersOwnProgram_OneStandingAtATime()
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        var asked = ApartFrom(tree);
        await PlacedAsync(tree, 11);
        tree.Write("Directory.Build.props", "<Project><PropertyGroup><DefineConstants>$(DefineConstants);$([System.IO.Path]::GetFileName('$(MSBuildStartupDirectory)'))</DefineConstants></PropertyGroup></Project>\n");
        var folders = Enumerable.Range(0, 10).Select(at => $"tools{at}").ToList();

        foreach (var folder in folders)
        {
            tree.Write($"{folder}/{folder}.cs", $"#:project ../Lib/Lib.csproj\n#:property PublishAot=false\n\n#if {folder}\nConsole.WriteLine(Shop.Prices.Of(1));\n#else\nConsole.WriteLine(Shop.Prices.Apart(1));\n#endif\n");
        }

        await CommittedAsync(tree);

        Assert.All(folders, folder => Assert.Equal(["csharp:/Lib/Shop.Prices.Of(int)"], CalledBy(tree, $"csharp:/{folder}/{folder}/{folder}.cs:Program.<Main>$(string[])")));
        Assert.Equal((folders.Count, 1), (asked.Owned, asked.Standing));
    }

    /// <summary>
    /// The .NET 11 SDK builds an app by the directives of each file it includes too, at any remove: one that changes there has the app asked again, one it does not take leaves the app bound to nothing, saying which file it is in, and
    /// one mended has it bound. Red where an app's key holds its own directives alone: it stays bound as the included file said before.
    /// Nothing moved asks no app again: its project is no file a listing could be keyed by, so it is keyed by the directives it is made of. Red where each app is asked at every sync, which hides the other.
    /// </summary>
    [Fact]
    public async Task ADirectiveOfAFileAnAppIncludes_IsOneOfItsBuild()
    {
        const string Main = "csharp:/app/tools/app.cs:Program.<Main>$(string[])";
        const string Deep = "#:property PublishAot=false\n#:property DefineConstants=$(DefineConstants);SAID\n\npublic static class Deep;\n";
        using var tree = await CodebaseGraphTree.CreateAsync();
        var asked = ApartFrom(tree);
        await PlacedAsync(tree, 11);
        tree.Write("tools/app.cs", "#:include Kit.cs\n#:project ../Lib/Lib.csproj\n\n#if SAID\nConsole.WriteLine(Shop.Prices.Of(1));\n#else\nConsole.WriteLine(Shop.Prices.Apart(1));\n#endif\n");
        tree.Write("tools/Kit.cs", "#:include Deep.cs\n\npublic static class Kit;\n");
        tree.Write("tools/Deep.cs", Deep);
        await CommittedAsync(tree);
        Assert.Equal(["csharp:/Lib/Shop.Prices.Of(int)"], CalledBy(tree, Main));

        asked.Taken();
        await tree.SyncAsync();
        Assert.Empty(asked.Taken());

        tree.Write("tools/Deep.cs", Deep.Replace("SAID", "OTHER", StringComparison.Ordinal));
        await tree.SyncAsync();
        Assert.Equal(["Deep.cs", "Kit.cs", "app.cs"], asked.Taken());
        Assert.Equal(["csharp:/Lib/Shop.Prices.Apart(int)"], CalledBy(tree, Main));

        tree.Write("tools/Deep.cs", "#:bogus it\n" + Deep);
        await tree.SyncAsync();

        using (var read = (await tree.ReadOnlyAsync())!)
        {
            Assert.StartsWith("its project 'tools/app.cs' is not compiled: the SDK builds no project of it: Deep.cs(1): ", read.Extract("tools/app.cs")!.Unbound, StringComparison.Ordinal);
        }

        tree.Write("tools/Deep.cs", Deep);
        await tree.SyncAsync();
        Assert.Equal(["csharp:/Lib/Shop.Prices.Of(int)"], CalledBy(tree, Main));
    }

    /// <summary>
    /// Reads <paramref name="tree"/>'s C# by the machine's own SDK, its restores apart from the account's: the one source its configuration names holds nothing, so no feed is asked; each package is read of the machine's own folder
    /// and none is written there, nor what an app is built to; which apps the SDK is asked of. Skipped, naming it, where that folder lacks <paramref name="needed"/>, a package the row's apps are built with.
    /// </summary>
    private static AppsAsked ApartFrom(CodebaseGraphTree tree, (string Id, string Version)? needed = null)
    {
        var machine = Environment.GetEnvironmentVariable("NUGET_PACKAGES") is { Length: > 0 } named ? named : Path.Combine(new DssHarness.Core.Platform.HostPlatform().HomeDirectory, ".nuget", "packages");

        if (needed is var (id, version) && !Directory.Exists(Path.Combine(machine, id, version)))
        {
            BuildTools.LacksPackages($"The machine's packages at '{machine}' hold no {id} {version}, which an app of this row is built with.");
        }

        var asked = new AppsAsked(tree.Harness.ProcessRunner, Path.Combine(tree.Tree, ".apart"));
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]).WithBuildTool(_ => asked);
        tree.Exclude("obj/", "bin/", ".apart/");
        tree.Write("nuget.config", $"<configuration><packageSources><clear /><add key=\"none\" value=\"{Directory.CreateDirectory(Path.Combine(tree.Tree, ".apart", "none")).FullName}\" /></packageSources><fallbackPackageFolders><clear />{(Directory.Exists(machine) ? $"<add key=\"machine\" value=\"{machine}\" />" : string.Empty)}</fallbackPackageFolders></configuration>\n");
        return asked;
    }

    /// <summary>Writes a library of one class to <paramref name="tree"/>, and the SDK of <paramref name="release"/> it is built by; the text of its project.</summary>
    /// <remarks>An app is compiled ahead of its run where nothing says otherwise, by packages not every machine holds; so each app of these rows says it is not.</remarks>
    private static async Task<string> PlacedAsync(CodebaseGraphTree tree, int release)
    {
        var library = $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net{release}.0</TargetFramework></PropertyGroup></Project>\n";
        tree.Write("global.json", $"{{ \"sdk\": {{ \"version\": \"{await CSharpBuildToolTests.NewestAsync(tree.Harness.ProcessRunner, release)}\", \"rollForward\": \"disable\" }} }}\n");
        tree.Write("Lib/Lib.csproj", library);
        tree.Write("Lib/Prices.cs", Priced("Prices"));
        return library;
    }

    private static IEnumerable<string> CalledBy(CodebaseGraphTree tree, string id)
        => tree.Symbols().Edges.Where(edge => edge.Kind == CodeEdgeKinds.Calls && edge.From == id).Select(edge => edge.To).Order(StringComparer.Ordinal);

    /// <summary>
    /// A C# file is an app of its own by a <c>#:</c> line before its first word of code, or by <c>#!</c> at its very beginning, and by nothing else: not one a comment or a text holds, nor one after code. What it says of its build
    /// is another by such a line alone, never by its code or its comments. Red where a file is taken for one by the look of a line, or an app's code moves what its build is asked again for.
    /// </summary>
    [Theory]
    [InlineData("#:project ../Lib\nC();\n", true)]
    [InlineData("\uFEFF// what it is\n\n  #:package A@1.0.0\nC();\n", true)]
    [InlineData("#!/usr/bin/env dotnet\nC();\n", true)]
    [InlineData("#nullable enable\n#:sdk Microsoft.NET.Sdk.Web\nC();\n", true)]
    [InlineData("C();\n", false)]
    [InlineData("\n#!/usr/bin/env dotnet\nC();\n", false)]
    [InlineData("/*\n#:project ../Lib\n*/\nC();\n", false)]
    [InlineData("C();\n#:project ../Lib\n", false)]
    [InlineData("var text = \"\"\"\n    #:project ../Lib\n    \"\"\";\n", false)]
    public void AFileIsAnApp_ByWhatStandsBeforeItsCodeAlone(string text, bool app)
        => Assert.Equal(app, CSharpApps.DirectivesOf(CodeText.Of(text)) is not null);

    /// <summary>What an app says of its build moves with its directives alone.</summary>
    [Fact]
    public void WhatAnAppSaysOfItsBuild_IsItsDirectives_NeverItsCode()
    {
        static string? Of(string text) => CSharpApps.DirectivesOf(CodeText.Of(text));

        var said = Of("#!/usr/bin/env dotnet\n// one\n#:package A@1.0.0\nC(1);\n");

        Assert.Equal(said, Of("#:package A@1.0.0\n\nC(2); // two\n"));
        Assert.NotEqual(said, Of("#:package A@2.0.0\nC(1);\n"));
        Assert.NotEqual(said, Of("#!/usr/bin/env dotnet\nC(1);\n"));
    }

    /// <summary>
    /// A default app asks for what compiles it ahead of its run: where this machine lacks that, what is said names the package, how to have it, and the line that needs none; a project file's restore is told nothing of a line it cannot take. Red where
    /// a user is told only that the app was not restored.
    /// </summary>
    [Theory]
    [InlineData("tools/app.cs", "Microsoft.DotNet.ILCompiler", true)]
    [InlineData("tools/app.cs", "Some.Package", false)]
    [InlineData("tools/App.csproj", "Microsoft.DotNet.ILCompiler", false)]
    public void AnAppThatLacksWhatCompilesItAheadOfItsRun_IsToldHowToHaveItAndHowToNeedNone(string project, string lacked, bool ahead)
        => Assert.Equal(
            $" - the repository names no package source, so this restore asked none and looked in this machine's packages alone: run 'dotnet restore {project}' from the tree's root once, where its packages can be had, which keeps what it lacks there"
                + (ahead ? "; the SDK compiles a file-based app ahead of its run unless it says otherwise, which takes Microsoft.DotNet.ILCompiler: one with the line '#:property PublishAot=false' is built without it" : string.Empty),
            CSharpPreparation.ToHaveIt(new ResolverPrepared.Ran("csharp", project, "dotnet restore -property:RestoreSources=none", "/r", $"error NU1101: Unable to find package {lacked}.", []), project));

    /// <summary>
    /// Where the toolchain is held inside the isolation, whose children write no folder of the user's, an app is restored to a folder of the isolation's caches and asked of there: ready once its restore ran, and its build's references told.
    /// Red where its project says one place and its restore writes another: it would be restored at every sync.
    /// </summary>
    [Fact]
    public async Task AnAppHeldInsideTheIsolation_IsBuiltInTheIsolationsOwnFolder()
    {
        using var temp = new TempDirectory();
        var machine = new AppsAsked(new HarnessFactory().ProcessRunner, temp.Combine("apart"));
        Assert.SkipUnless(machine.Locate(CSharpProjects.Dotnet).Present, "The build tool is not on this machine.");
        var app = temp.Combine("tools", "app.cs");
        Directory.CreateDirectory(temp.Combine("tools"));
        await File.WriteAllTextAsync(app, "#:property PublishAot=false\nSystem.Console.WriteLine(1);\n", Token);
        var asker = new CSharpProjects(machine, CSharpTrees.Files, TestHost.System);
        asker.AskThrough(CSharpBuildTool.Program, new CSharpCompilers(machine, CSharpTrees.Files, TestHost.System).SdkFolderAsync);
        var held = new GraphToolchain(WindowsDouble.Disks(), null, null, [], temp.Combine(".resolved"), null, (temp.Combine("caches", "nuget-packages"), temp.Combine("own")), null);
        using var decided = GraphToolchain.Enter(held);
        var bind = CodeGraphBind.Begin();

        Assert.False(await asker.ReadyAsync(app, Token));
        var command = Assert.IsType<ResolverCommand.Told>(await new CSharpPreparation(CSharpTrees.Files, asker).PrepareAsync(app, temp.Path, Token));
        Assert.Equal(["restore", app], command.Arguments.Take(2));
        var ran = await machine.RunAsync(new ProcessRequest { FileName = command.Program, Arguments = command.Arguments, WorkingDirectory = temp.Combine("tools"), Environment = CSharpProjects.Settings.ToDictionary(set => set.Key, string? (set) => set.Value) }, Token);
        Assert.True(ran.Succeeded, ran.StandardOutput + ran.StandardError);
        Assert.True(await asker.ReadyAsync(app, Token));
        var read = await asker.AskAsync(app, CSharpProjectsTests.Intermediate(app), root: temp.Path, cancellationToken: Token);

        Assert.Empty(await bind.EndAsync());
        Assert.Null(read.Why);
        Assert.Equal(app, read.Project);
        Assert.StartsWith(temp.Combine("caches", "dotnet-runfile") + Path.DirectorySeparatorChar, read.Assets, StringComparison.Ordinal);
        Assert.Contains(Assert.Single(read.Builds).Arguments, argument => argument.EndsWith("app.cs", StringComparison.Ordinal));
    }

    /// <summary>
    /// Starts each program by <paramref name="inner"/>, and keeps which apps the SDK was asked the project of. Each keeps its packages in <paramref name="folder"/>, and off Windows what NuGet is sent and where the SDK builds an app: on
    /// Windows both are below the temporary folder.
    /// </summary>
    private sealed class AppsAsked(IProcessRunner inner, string folder) : IProcessRunner
    {
        private readonly List<string> _apps = [];

        private readonly HashSet<string> _folders = new(StringComparer.Ordinal);

        private int _alive;

        /// <summary>How many folders had a program of MSBuild's of their own.</summary>
        public int Owned => _folders.Count;

        /// <summary>The most such programs alive at once.</summary>
        public int Standing { get; private set; }

        private readonly Dictionary<string, string?> _own = new(StringComparer.Ordinal)
        {
            ["NUGET_PACKAGES"] = Directory.CreateDirectory(Path.Combine(folder, "packages")).FullName,
            ["XDG_DATA_HOME"] = Directory.CreateDirectory(Path.Combine(folder, "data")).FullName,
        };

        /// <summary>The names of the apps asked of since the last taking, each as often as it was, in order.</summary>
        public IReadOnlyList<string> Taken()
        {
            lock (_apps)
            {
                string[] taken = [.. _apps.Order(StringComparer.Ordinal)];
                _apps.Clear();
                return taken;
            }
        }

        public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            if (request.Arguments is ["run-api"])
            {
                using var written = new MemoryStream();
                request.StandardInput!.WriteTo(written, cancellationToken);
                var file = System.Text.Json.JsonDocument.Parse(written.ToArray()).RootElement.GetProperty("EntryPointFileFullPath").GetString();

                lock (_apps)
                {
                    _apps.Add(Path.GetFileName(file)!);
                }
            }

            var own = request.Arguments is ["exec", _, "own", _];

            if (own)
            {
                lock (_apps)
                {
                    _folders.Add(request.WorkingDirectory!);
                    Standing = Math.Max(Standing, ++_alive);
                }
            }

            try
            {
                return await inner.RunAsync(request with { Environment = With(request.Environment) }, cancellationToken);
            }
            finally
            {
                if (own)
                {
                    lock (_apps)
                    {
                        _alive--;
                    }
                }
            }
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => inner.Locate(command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => inner.Locate(command, startsIn);

        public IReadOnlyDictionary<string, string?> Sees(IReadOnlyDictionary<string, string?> environment) => inner.Sees(With(environment));

        private Dictionary<string, string?> With(IReadOnlyDictionary<string, string?> environment)
            => environment.Where(set => !_own.ContainsKey(set.Key)).Concat(_own).ToDictionary(set => set.Key, set => set.Value, StringComparer.Ordinal);
    }
}
