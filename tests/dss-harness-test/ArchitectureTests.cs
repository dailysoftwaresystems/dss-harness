using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DssHarness.Core;
using DssHarness.Core.Application;
using DssHarness.Core.Codebase.Lexing;

namespace DssHarness.Tests;

/// <summary>
/// The boundaries the application layer drew, held so they cannot drift: the command line reaches Core through
/// its use cases, its output and its results alone; it builds no container; nothing in Core outside its
/// application layer reaches into it; and no command's wiring outgrows a file a person reads whole.
/// </summary>
public sealed partial class ArchitectureTests
{
    /// <summary>
    /// Every Core type the command line references is in the application layer, its help, its output or its
    /// results - or is reached from an operation of a use case, read from the metadata and never listed by hand: a
    /// request, a result, and what they are made of - or is one of the few reviewed below, each with the reason it
    /// stays where it is.
    /// </summary>
    [Fact]
    public void TheCommandLine_ReferencesTheCoreOnlyThroughItsUseCasesItsOutputAndItsResults()
    {
        var referenced = CoreTypesTheCommandLineReferences();
        var allowed = Reached.Value;
        var offenders = new List<string>();

        foreach (var type in referenced)
        {
            if (AllowedNamespaces.Any(prefix => type.StartsWith(prefix, StringComparison.Ordinal))
                || allowed.Contains(type)
                || Reviewed.ContainsKey(type))
            {
                continue;
            }

            offenders.Add(type);
        }

        Assert.Empty(offenders);

        // Each reviewed entry is a type the plan's own rules name: kept where its rule is, because Core's own
        // sentences or its wire say its name, and no second owner is made to hand it on. A type that becomes
        // reachable from a use case comes off this list rather than staying on it.
        foreach (var (type, reason) in Reviewed)
        {
            if (!referenced.Contains(type))
            {
                Assert.Fail($"'{type}' is reviewed as \"{reason}\" but the command line references it no more; take it off the list.");
            }

            if (allowed.Contains(type) || AllowedNamespaces.Any(prefix => type.StartsWith(prefix, StringComparison.Ordinal)))
            {
                Assert.Fail($"'{type}' is reviewed as \"{reason}\" but a use case reaches it now; take it off the list.");
            }
        }
    }

    /// <summary>
    /// None of the platform's seams - the file system, the program runner, git, the host platform, the loader of a
    /// repository's context - is ever a type a front end may reach: no operation of a use case takes or answers one, no
    /// reviewed entry stands for one, and none is in a namespace a front end reaches whole. A front end that resolved
    /// one would do a use case's work itself, outside every use case.
    /// </summary>
    [Fact]
    public void TheUseCases_ReachNoneOfThePlatformsSeams()
    {
        string[] seams =
        [
            Name(typeof(DssHarness.Core.FileSystem.IFileSystem)),
            Name(typeof(DssHarness.Core.Processes.IProcessRunner)),
            Name(typeof(DssHarness.Core.Git.IGitClient)),
            Name(typeof(DssHarness.Core.Platform.IHostPlatform)),
            Name(typeof(DssHarness.Core.Repository.IHarnessContextLoader)),
        ];

        Assert.DoesNotContain(seams, Reached.Value.Contains);
        Assert.DoesNotContain(seams, Reviewed.ContainsKey);
        Assert.DoesNotContain(seams, seam => AllowedNamespaces.Any(prefix => seam.StartsWith(prefix, StringComparison.Ordinal)));
    }

    /// <summary>
    /// No container is built in the command line, the hidden commands' included: the composition root lives in
    /// Core, and a front end resolves a use case without knowing how its services are held together.
    /// </summary>
    [Fact]
    public void TheCommandLine_ReferencesNoContainer()
    {
        using var stream = File.OpenRead(CliRunner.BuiltAssemblyPath);
        using var pe = new PEReader(stream);
        var md = pe.GetMetadataReader();

        foreach (var handle in md.TypeReferences)
        {
            var reference = md.GetTypeReference(handle);

            Assert.False(
                md.GetString(reference.Name) is "ServiceCollection" or "ServiceProvider" or "IServiceScopeFactory",
                $"the command line references '{md.GetString(reference.Namespace)}.{md.GetString(reference.Name)}': its composition root lives in Core");
        }
    }

    /// <summary>
    /// Every type of the core, its C# part's alike (<see cref="CoreParts.All"/>): what each guard of the core reads, so code
    /// the part holds is held to every rule the core's own is.
    /// </summary>
    internal static IReadOnlyList<Type> CoreTypes { get; } = [.. CoreParts.All.SelectMany(part => part.GetTypes())];

    /// <summary>The core's types, which each guard of it reads, hold the C# part's as the core's own (<see cref="CoreTypes"/>).</summary>
    [Fact]
    public void TheCoresTypes_AreEachPartsTypes()
    {
        Assert.Contains(typeof(IUseCase), CoreTypes);
        Assert.Contains(typeof(DssHarness.Core.Codebase.Languages.CSharpResolver), CoreTypes);
        Assert.Equal(CoreParts.All.Sum(part => part.GetTypes().Length), CoreTypes.Count);
    }

    /// <summary>
    /// A part of the core that cannot be loaded - its file not there, a type of it that cannot be loaded for an assembly it
    /// needs - leaves the core alone to be scanned and is kept with why, each cause a type load gave said once; one that
    /// loads is the core's after it. Never the end of the process that loads the core.
    /// </summary>
    [Fact]
    public void APartOfTheCoreThatCannotBeLoaded_LeavesTheCoreAlone_AndIsKeptWithWhy()
    {
        var types = new ReflectionTypeLoadException([null], [new FileNotFoundException("Microsoft.CodeAnalysis is not there."), new FileNotFoundException("Microsoft.CodeAnalysis is not there.")]);
        var (all, unloaded) = CoreParts.Load(
            ["Gone", "Broken", CoreParts.CSharp],
            name => name switch
            {
                "Gone" => throw new FileNotFoundException("the part is not there."),
                "Broken" => throw types,
                _ => Assembly.Load(new AssemblyName(name)),
            });

        Assert.Equal([typeof(CoreParts).Assembly, typeof(DssHarness.Core.Codebase.Languages.CSharpResolver).Assembly], all);
        Assert.Equal(
            [new CorePartUnloaded(Path.Combine(AppContext.BaseDirectory, "Gone.dll"), "the part is not there"), new CorePartUnloaded(Path.Combine(AppContext.BaseDirectory, "Broken.dll"), "Microsoft.CodeAnalysis is not there")],
            unloaded);
        Assert.Empty(CoreParts.Unloaded);
    }

    /// <summary>
    /// The one scan of the core's implementations of a contract takes every class the core's parts write for it, and none
    /// nested private to another - its holder's own, as an unreadable tree's reader of a using directive's names is its
    /// reading's -: the C# part's reader is the one reader of those names this build holds.
    /// </summary>
    [Fact]
    public void TheScanOfTheCoresImplementations_TakesNoneNestedPrivateToAnother()
    {
        Assert.Equal([typeof(DssHarness.Core.Codebase.Languages.CSharpUsingNames)], CoreImplementations<DssHarness.Core.Codebase.IUsingNameReader>.Types);
        Assert.Contains(CoreTypes, type => type is { IsNestedPrivate: true } && typeof(DssHarness.Core.Codebase.IUsingNameReader).IsAssignableFrom(type));
    }

    /// <summary>
    /// Every contract of the core's a part answers, and a scan looks for (<c>CoreImplementations</c>, whichever source names it),
    /// is one the parts are asked for (<see cref="CoreParts.For"/>): one answered in a part and looked for in the core alone would
    /// be left out with no word. One no scan looks for - what a record kept as a journal is, which whoever keeps it hands on
    /// itself - is left out of nothing.
    /// </summary>
    [Fact]
    public void NoPartOfTheCore_AnswersAContractItIsNotAskedFor()
    {
        var scanned = ContractsAScanLooksFor();
        var answered = CoreParts.All.Skip(1).SelectMany(part => part.GetTypes()).SelectMany(type => type.GetInterfaces())
            .Where(contract => contract.Assembly == typeof(CoreParts).Assembly && scanned.Contains(contract.Name.Split('`')[0])).Distinct().ToList();

        Assert.Contains(nameof(DssHarness.Core.Results.IBuiltInParser), scanned);
        Assert.Contains(typeof(DssHarness.Core.Codebase.ICodeGraphExtractor), answered);
        Assert.Empty(answered.Where(contract => CoreParts.For(contract).Count != CoreParts.All.Count).Select(contract => contract.FullName));
        Assert.Equal([typeof(CoreParts).Assembly], CoreParts.For(typeof(DssHarness.Core.Results.IBuiltInParser)));
    }

    /// <summary>
    /// The core references no assembly of the compiler (<c>Microsoft.CodeAnalysis*</c>): the C# language's files that name the
    /// compiler's types are the C# part's, which references it - so the core runs the same whatever SDK's compiler the part is
    /// loaded beside, and the part alone is loaded again in that SDK's load context.
    /// </summary>
    [Fact]
    public void TheCore_ReferencesNoCompilerAssembly_AndTheCSharpPartDoes()
    {
        static string[] Compilers(Assembly assembly) => [.. assembly.GetReferencedAssemblies().Select(name => name.Name!).Where(name => name.StartsWith("Microsoft.CodeAnalysis", StringComparison.Ordinal)).Order(StringComparer.Ordinal)];

        Assert.Equal([typeof(IUseCase).Assembly, Assembly.Load(new AssemblyName(CoreParts.CSharp))], CoreParts.All);
        Assert.Empty(Compilers(CoreParts.All[0]));
        Assert.Equal(["Microsoft.CodeAnalysis", "Microsoft.CodeAnalysis.CSharp"], Compilers(CoreParts.All[1]));
    }

    /// <summary>
    /// Nothing in Core outside <c>Application\</c>, <c>Composition\</c> and <c>Help\</c> reaches into those
    /// layers: none takes a type of the composition root or the help, and none takes a type of the application layer
    /// that is not one of its contracts - its use cases with their requests and results, and the few points it is open
    /// to below it, each reviewed with its reason - so the layer's own machinery (its sessions, its scopes, its
    /// pipeline) can move without the machinery under it following. Read from the assembly, never from the source's
    /// text: every type each type below the layers names in its bases, its members' signatures, its locals and the
    /// instructions of its bodies, however its source spells the name - whole, relative to its namespace, or through a
    /// generic.
    /// </summary>
    [Fact]
    public void TheCoreOutsideItsApplicationLayer_NeverReachesIntoIt()
    {
        var below = CoreTypes.Where(type => !InsideItsOwnLayers(type)).ToList();
        var reaching = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var type in below)
        {
            foreach (var named in TypesNamedBy(type).Where(named => CoreParts.All.Contains(named.Assembly)))
            {
                if (named.Namespace is { } space && (Under(space, Composition) || Under(space, Help)))
                {
                    reaching.Add($"{Name(type)} takes '{Name(named)}', of {space}");
                }
                else if (named.Namespace is { } layer && Under(layer, Application)
                    && !Reached.Value.Contains(Name(named)) && !OpenBelow.ContainsKey(Name(named)))
                {
                    reaching.Add($"{Name(type)} takes '{Name(named)}', the application layer's own");
                }
            }
        }

        Assert.Empty(reaching);

        // Each point the layer is open to is an interface of the layer that a service below it implements: one nothing
        // below implements any more comes off the list rather than staying open.
        foreach (var (point, reason) in OpenBelow)
        {
            var open = CoreTypes.SingleOrDefault(type => Name(type) == point);

            if (open is not { IsInterface: true, Namespace: { } space } || !Under(space, Application)
                || !below.Any(type => type.GetInterfaces().Contains(open)))
            {
                Assert.Fail($"'{point}' is open below the application layer as \"{reason}\" but nothing below it implements it; take it off the list.");
            }
        }
    }

    /// <summary>
    /// The points the application layer is open to below it, each with its reason: an interface of the layer that a
    /// service below it implements, for the layer's machinery to call what the service did - the one way the layer
    /// below may name a type of the layer that no use case hands it.
    /// </summary>
    private static readonly Dictionary<string, string> OpenBelow = new(StringComparer.Ordinal)
    {
        ["DssHarness.Core.Application.IDocumentFacts"] = "what an operation did that every document it answers with says, which the service that did it fills and the session writes",
        ["DssHarness.Core.Application.IEndWrites"] = "what an operation writes at its end once its work has stopped, which the service that writes it answers and a terminal's second interrupt says is still to come",
    };

    /// <summary>
    /// Each command file stays within a budget a person reads whole, the two that declare several commands'
    /// options apart: wiring is all a command is, and wiring that outgrows its file has work hiding in it.
    /// </summary>
    [Fact]
    public void EachCommandFile_StaysWithinItsLineBudget()
    {
        var commands = Path.Combine(Prose.RepositoryRoot(), "src", "DssHarness.Cli", "Commands");

        foreach (var file in Directory.EnumerateFiles(commands, "*.cs"))
        {
            if (OverBudgetByDesign.Contains(Path.GetFileName(file)))
            {
                continue;
            }

            var lines = File.ReadLines(file).Count();

            Assert.True(lines <= Budget, $"{file} holds {lines} lines, past the {Budget} a command's wiring takes");
        }
    }

    /// <summary>
    /// A reading of a room that tells it is read through its own answer for both its cases - whether it was measured, the
    /// room or why not (<see cref="DssHarness.Core.Hosts.RoomReading.Told.IsMeasured"/>) - never by a cast to one of them,
    /// which a case added would compile past and throw at: no line of the source casts a reading to a case, by
    /// parentheses or by <c>as</c>.
    /// </summary>
    [Fact]
    public void NoReaderOfARoomReading_CastsItToOneOfItsCases()
    {
        var cast = new Regex(@"\(\s*RoomReading\s*\.\s*\w+\s*\)\s*[\w(]|\bas\s+RoomReading\s*\.\s*\w+", RegexOptions.CultureInvariant);

        Assert.Empty(SourcesUnderSrc()
            .SelectMany(source => source.Lines
                .Where(line => cast.IsMatch(line))
                .Select(line => $"{source.Relative}: {line.Trim()}")));
    }

    /// <summary>
    /// Each library's model is said in one place (<see cref="DssHarness.Core.Codebase.Languages.CSharpLibraries"/>), where
    /// every model that is a set of ids is made by its one maker, which refuses an id said twice: no line of the source
    /// outside it writes a documentation id - a type's, a method's, a field's, a property's or an event's - so a model said
    /// anywhere else, as a set that drops an id said twice, goes red here.
    /// </summary>
    [Fact]
    public void EveryLibrarysModel_IsSaidInCSharpLibrariesAlone()
    {
        var id = new Regex("\"[TMFPE]:[A-Za-z_][\\w`]*\\.", RegexOptions.CultureInvariant);

        Assert.Empty(SourcesUnderSrc()
            .Where(source => !string.Equals(source.Relative, @"DssHarness.Core\Codebase\Languages\CSharpLibraries.cs", StringComparison.Ordinal))
            .SelectMany(source => source.Lines
                .Where(line => id.IsMatch(line))
                .Select(line => $"{source.Relative}: {line.Trim()}")));
    }

    /// <summary>
    /// Where a copy's marker is, relative to the copy, is spelt in one place
    /// (<see cref="DssHarness.Core.Repository.HarnessLayout.SyncedCopyMarkerRelative"/>): no line of the source outside the
    /// layout puts the marker's name together with anything, and what a sync writes, what a removal leaves to last and what a
    /// tree is told a copy by are that one path. Red where any of them is joined again from the directory's name and the
    /// marker's.
    /// </summary>
    [Fact]
    public void WhereACopysMarkerIs_IsSpeltByTheLayoutAlone()
    {
        var joined = new Regex(@"\b(?:MarkerFileName|SyncedCopyMarkerName)\b", RegexOptions.CultureInvariant);

        Assert.Equal(
            [@"DssHarness.Core\Sync\LocalSyncTransport.cs: public const string MarkerFileName = HarnessLayout.SyncedCopyMarkerName;"],
            SourcesUnderSrc()
                .Where(source => !string.Equals(source.Relative, @"DssHarness.Core\Repository\HarnessLayout.cs", StringComparison.Ordinal))
                .SelectMany(source => source.Lines
                    .Where(line => joined.IsMatch(line))
                    .Select(line => $"{source.Relative}: {line.Trim()}")));
        Assert.Equal(".harness-config/synced-copy.json", DssHarness.Core.Repository.HarnessLayout.SyncedCopyMarkerRelative);
        Assert.Equal(
            [".harness-config/synced-copy.json", ".harness-config/sync-pieces/synced-copy.json.origin"],
            DssHarness.Core.Sync.LocalSyncTransport.MarkerPaths);
        Assert.Equal(
            Path.Combine("tree", ".harness-config", "synced-copy.json"),
            DssHarness.Core.Repository.HarnessLayout.SyncedCopyMarkerIn("tree"));
    }

    /// <summary>
    /// A record of a schema this build does not read is said one way, by its one owner
    /// (<see cref="DssHarness.Core.FileSystem.SchemaAlone"/>): no line of the source outside it says a schema it met, so a record
    /// that spells its own - "reads 4 to 5" where another says "reads 4 and 5" - goes red here.
    /// </summary>
    [Fact]
    public void ASchemaARecordDoesNotRead_IsSaidByItsOneOwnerAlone()
    {
        var said = new Regex(@"schema is \{", RegexOptions.CultureInvariant);

        Assert.Empty(SourcesUnderSrc()
            .Where(source => !string.Equals(source.Relative, @"DssHarness.Core\FileSystem\JsonStateFile.cs", StringComparison.Ordinal))
            .SelectMany(source => source.Lines
                .Where(line => said.IsMatch(line))
                .Select(line => $"{source.Relative}: {line.Trim()}")));
        Assert.Equal("its schema is 6, and this build reads 4 and 5", new DssHarness.Core.FileSystem.SchemaAlone(6).Problem(4, 5));
        Assert.Equal("their schema is 2, and this build reads 1", new DssHarness.Core.FileSystem.SchemaAlone(2).TheirProblem(1));
        Assert.Null(new DssHarness.Core.FileSystem.SchemaAlone(5).Problem(4, 5));
    }

    /// <summary>
    /// What an orchestrator does never turns on which system it runs on: what differs between them is asked of the
    /// platform's own layers - its file system, its permissions - which answer it.
    /// </summary>
    [Fact]
    public void TheOrchestration_NeverAsksWhichSystemItRunsOn()
    {
        string[] asking = ["PlatformId.", "OperatingSystem.", "RuntimeInformation."];

        Assert.Empty(SourcesUnderSrc()
            .Where(source => source.Relative.StartsWith(@"DssHarness.Core\Orchestration\", StringComparison.Ordinal))
            .SelectMany(source => source.Lines
                .Where(line => asking.Any(asked => line.Contains(asked, StringComparison.Ordinal)))
                .Select(line => $"{source.Relative}: {line.Trim()}")));
    }

    /// <summary>
    /// No regex is made outside the one owner of the code's patterns: no member of any of Core's types but the owner's own
    /// (<c>Text\LinearRegex.cs</c>) is a source-generated pattern (<c>[GeneratedRegex]</c>), and no instruction of theirs
    /// reaches a <see cref="Regex"/>'s constructor - a construction, however its source spells it, <c>new Regex(</c> or a
    /// target-typed <c>new(</c>, or a derived type's own constructor, as the type the generator makes of a pattern has -
    /// calls one of <see cref="Regex"/>'s static matches, each of which compiles its pattern by its own rule, or hands a
    /// <see cref="RegexOptions"/> to any member of .NET's regular expressions; and no line of the command line's source
    /// does any of these or names <see cref="RegexOptions"/>. A pattern compiled by its own rule has a timeout or an engine
    /// of its own - the generator's backtracks - and the linear engine's refusal of what it cannot run in a line never
    /// reaches it. The owner compiles every pattern the code makes as <c>NonBacktracking</c> with no timeout; nothing else
    /// constructs one, so the walk holds no exception - a regex made anywhere else goes red here. Read from Core's own
    /// metadata and instructions, never from its source's text, which a target-typed construction hides from.
    /// </summary>
    [Fact]
    public void NoRegexIsMadeOutsideLinearRegex()
    {
        const BindingFlags Everything = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var owner = typeof(DssHarness.Core.Text.LinearRegex);
        var made = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var type in CoreTypes.Where(type => OutermostOf(type) != owner))
        {
            foreach (var generated in type.GetMembers(Everything).Where(member => member.IsDefined(typeof(GeneratedRegexAttribute), inherit: false)))
            {
                made.Add($"{Name(type)}.{generated.Name}: [GeneratedRegex]");
            }

            foreach (var method in type.GetMethods(Everything).Cast<MethodBase>().Concat(type.GetConstructors(Everything)))
            {
                if (method.GetMethodBody() is not { } body)
                {
                    continue;
                }

                var typeArguments = type.IsGenericTypeDefinition ? type.GetGenericArguments() : null;
                var methodArguments = method.IsGenericMethodDefinition ? method.GetGenericArguments() : null;

                foreach (var (_, token) in OperandsIn(body.GetILAsByteArray() ?? []))
                {
                    var compiles = type.Module.ResolveMember(token, typeArguments, methodArguments) switch
                    {
                        ConstructorInfo constructed when constructed.DeclaringType == typeof(Regex) => true,
                        MethodInfo { IsStatic: true } called when called.DeclaringType == typeof(Regex) && StaticMatches.Contains(called.Name) => true,
                        MethodBase handed => handed.DeclaringType?.Namespace == typeof(Regex).Namespace
                            && handed.GetParameters().Any(parameter => parameter.ParameterType == typeof(RegexOptions)),
                        _ => false,
                    };

                    if (compiles)
                    {
                        made.Add($"{Name(type)}.{method.Name}");
                    }
                }
            }
        }

        foreach (var (relative, lines) in SourcesUnderSrc().Where(source => source.Relative.StartsWith(@"DssHarness.Cli\", StringComparison.Ordinal)))
        {
            for (var i = 0; i < lines.Count; i++)
            {
                if (RegexMadeInText.Match(lines[i]).Success)
                {
                    made.Add($"{relative}:{i + 1}: {lines[i].Trim()}");
                }
            }
        }

        Assert.Empty(made);
    }

    /// <summary>The static members of <see cref="Regex"/> that compile the pattern they are handed, each by its own rule.</summary>
    private static readonly HashSet<string> StaticMatches =
        ["IsMatch", "Match", "Matches", "Replace", "Split", "Count", "EnumerateMatches", "EnumerateSplits"];

    /// <summary>
    /// A line of source that makes a regex: <c>new Regex(</c>, a target-typed <c>new(</c> a regex is given, one of its
    /// static matches, a source-generated pattern, or a <see cref="RegexOptions"/> named.
    /// </summary>
    private static readonly Regex RegexMadeInText = DssHarness.Core.Text.LinearRegex.Compile(
        @"new\s+(System\.Text\.RegularExpressions\.)?Regex\s*\(|\bRegex\??\s+\w+\s*(\{[^}]*\}\s*)?=\s*new\s*\(|(^|[^.\w])Regex\.(IsMatch|Match|Matches|Replace|Split|Count|EnumerateMatches|EnumerateSplits)\s*\(|\bGeneratedRegex\b|\bRegexOptions\b");

    /// <summary>The type a nested type is nested in at the outermost; the type itself where it is nested in none.</summary>
    private static Type OutermostOf(Type type) => type.DeclaringType is { } outer ? OutermostOf(outer) : type;

    /// <summary>
    /// No JSON is parsed or written without the one owner of its options: every <c>JsonSerializer</c> call and every
    /// <c>Utf8JsonReader</c> takes options that hold no depth of the reader's own (<c>JsonDepth</c>, or the options of an
    /// owner that already wraps it), so a document nests as deep as it nests and is refused for what its shape cannot
    /// hold, never for how deep; a document or a node is made by the owner alone
    /// (<see cref="NoJsonDocumentOrNodeIsMadeOutsideJsonDepth"/>). The exceptions stand named below, each with why its
    /// call bounds nothing; an exception whose file no longer makes a JSON call comes off the list.
    /// </summary>
    [Fact]
    public void NoJsonIsParsedWithoutJsonDepth()
    {
        var bare = new List<string>();

        foreach (var (relative, lines) in SourcesUnderSrc())
        {
            if (JsonDepthExceptions.ContainsKey(relative))
            {
                continue;
            }

            for (var i = 0; i < lines.Count; i++)
            {
                var trimmed = lines[i].TrimStart();

                if (trimmed.StartsWith("///", StringComparison.Ordinal) || trimmed.StartsWith("//", StringComparison.Ordinal))
                {
                    continue;
                }

                if (!JsonCall.Match(CodeOf(lines[i])).Success)
                {
                    continue;
                }

                // The statement runs to the line its semicolon ends, however long its initializer is.
                var statement = lines[i];
                var at = i;

                while (!statement.TrimEnd().EndsWith(";", StringComparison.Ordinal) && at + 1 < lines.Count && at - i < 60)
                {
                    at++;
                    statement += " " + lines[at].Trim();
                }

                if (!JsonOptionsNamed.Match(statement).Success)
                {
                    bare.Add($"{relative}:{i + 1}: {lines[i].Trim()}");
                }
            }
        }

        Assert.Empty(bare);

        // Each exception still makes a JSON call, or its reason is stale and it comes off the list.
        foreach (var relative in JsonDepthExceptions.Keys)
        {
            Assert.True(
                File.ReadLines(Path.Combine(Src(), relative.Replace('\\', Path.DirectorySeparatorChar))).Any(line => JsonCall.Match(CodeOf(line)).Success),
                $"'{relative}' is excepted as \"{JsonDepthExceptions[relative]}\" but makes no JSON call any more; take it off the list.");
        }
    }

    /// <summary>
    /// No JSON document or node is made outside the one owner of how JSON is read (<c>Json\JsonDepth.cs</c>): no instruction
    /// of any of Core's types but the owner's own calls a parse of .NET's (<see cref="MakesADocumentOrNode"/>) - of a
    /// <see cref="JsonDocument"/>, a <see cref="JsonElement"/>, a <see cref="JsonNode"/> or a node of its kind - nor the
    /// serializer's reading into one of those, and no line of the
    /// command line's source does either. Such a parse reads past a string that is no Unicode text, and the document holds
    /// it to throw an <see cref="InvalidOperationException"/> wherever its text is first asked for; the owner's parse reads
    /// every such string as it makes the document, so it is a break of the document, said where the document is read.
    /// Read from Core's own metadata and instructions, as the guard of the regexes reads them, so no spelling hides one.
    /// </summary>
    [Fact]
    public void NoJsonDocumentOrNodeIsMadeOutsideJsonDepth()
    {
        const BindingFlags Everything = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var owner = typeof(DssHarness.Core.Json.JsonDepth);
        var made = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var type in CoreTypes.Where(type => OutermostOf(type) != owner))
        {
            foreach (var method in type.GetMethods(Everything).Cast<MethodBase>().Concat(type.GetConstructors(Everything)))
            {
                if (method.GetMethodBody() is not { } body)
                {
                    continue;
                }

                var typeArguments = type.IsGenericTypeDefinition ? type.GetGenericArguments() : null;
                var methodArguments = method.IsGenericMethodDefinition ? method.GetGenericArguments() : null;

                foreach (var (_, token) in OperandsIn(body.GetILAsByteArray() ?? []))
                {
                    if (type.Module.ResolveMember(token, typeArguments, methodArguments) is MethodBase called && MakesADocumentOrNode(called))
                    {
                        made.Add($"{Name(type)}.{method.Name}: {called.DeclaringType!.Name}.{called.Name}");
                    }
                }
            }
        }

        foreach (var (relative, lines) in SourcesUnderSrc().Where(source => source.Relative.StartsWith(@"DssHarness.Cli\", StringComparison.Ordinal)))
        {
            for (var i = 0; i < lines.Count; i++)
            {
                if (DocumentOrNodeMadeInText.Match(lines[i]).Success)
                {
                    made.Add($"{relative}:{i + 1}: {lines[i].Trim()}");
                }
            }
        }

        Assert.Empty(made);
    }

    /// <summary>
    /// Whether <paramref name="called"/> makes a JSON document or node by .NET's own parse: <c>Parse</c>, <c>ParseAsync</c>,
    /// <c>ParseValue</c> or <c>TryParseValue</c> of a <see cref="JsonDocument"/> or a <see cref="JsonElement"/>, <c>Parse</c>
    /// or <c>ParseAsync</c> of a <see cref="JsonNode"/> or a node of its kind, or a reading of the serializer's whose type is
    /// one of those.
    /// </summary>
    private static bool MakesADocumentOrNode(MethodBase called)
        => called.DeclaringType is { } declaring
            && (((declaring == typeof(JsonDocument) || declaring == typeof(JsonElement)) && called.Name is "Parse" or "ParseAsync" or "ParseValue" or "TryParseValue")
                || (typeof(JsonNode).IsAssignableFrom(declaring) && called.Name is "Parse" or "ParseAsync")
                || (declaring == typeof(JsonSerializer) && called.Name.StartsWith("Deserialize", StringComparison.Ordinal)
                    && called.IsGenericMethod && IsDocumentOrNode(called.GetGenericArguments()[0])));

    /// <summary>Whether <paramref name="type"/> is a JSON document, an element of one (nullable or not), or a node.</summary>
    private static bool IsDocumentOrNode(Type type)
        => (Nullable.GetUnderlyingType(type) ?? type) is var held
            && (held == typeof(JsonDocument) || held == typeof(JsonElement) || typeof(JsonNode).IsAssignableFrom(held));

    /// <summary>A line of source that makes a JSON document or node: a parse of .NET's, or the serializer's reading into one.</summary>
    private static readonly Regex DocumentOrNodeMadeInText = DssHarness.Core.Text.LinearRegex.Compile(
        @"\bJson(Document|Element|Node|Object|Array|Value)\s*\.\s*(Try)?Parse(Value|Async)?\s*\(|\bJsonSerializer\s*\.\s*Deserialize\w*\s*<\s*(System\.Text\.Json\.)?(Nodes\.)?Json(Document|Element|Node|Object|Array|Value)\b");

    /// <summary>
    /// Every constant named like a cap - Most, Max, Least, Limit, Bound, Budget - is either an external fact the tool
    /// keeps and names (the design's E1-E11) or a planned rule the record holds (its P1-P21), a page size or a
    /// partition that loses nothing, a presentation shape, or one retired and left for the owner of its file. The walk
    /// reads the source itself, so a cap added anywhere under <c>src</c> that no list here names turns this red: whoever
    /// adds one names it a fact, a plan, or takes it back out - and a listed cap nothing declares any more comes off
    /// the list the same way.
    /// </summary>
    [Fact]
    public void EveryMostMaxOrLeastConstant_IsANamedFactOrAPlannedRule()
    {
        var unnamed = new List<string>();
        var declaredNames = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (relative, lines) in SourcesUnderSrc())
        {
            foreach (var line in lines)
            {
                if (CapConstant.Match(line) is { Success: true } one)
                {
                    declaredNames.Add($"{relative}|{one.Groups["name"].Value}");
                }
            }

            for (var i = 0; i < lines.Count; i++)
            {
                if (CapConstant.Match(lines[i]) is not { Success: true } declared
                    || declared.Groups["type"].Value.Contains("string", StringComparison.Ordinal)
                    || !CapName.Match(declared.Groups["name"].Value).Success)
                {
                    continue;
                }

                var key = $"{relative}|{declared.Groups["name"].Value}";

                if (!NamedFactsAndPlannedRules.ContainsKey(key))
                {
                    unnamed.Add(key);
                }
            }
        }

        Assert.Empty(unnamed);
        Assert.Empty(NamedFactsAndPlannedRules.Keys.Except(declaredNames).ToList());
    }

    /// <summary>Every C# file under <c>src</c>, by its path relative to <c>src</c> and its lines.</summary>
    internal static IEnumerable<(string Relative, List<string> Lines)>
        SourcesUnderSrc() => Directory.EnumerateFiles(Src(), "*.cs", SearchOption.AllDirectories)
            .Select(path => (Path.GetRelativePath(Src(), path).Replace('/', '\\'), File.ReadAllLines(path).ToList()));

    /// <summary>The repository's <c>src</c> folder, where every file the guards walk lives.</summary>
    private static string Src() => Path.Combine(Prose.RepositoryRoot(), "src");

    /// <summary>
    /// The code <paramref name="line"/> writes: what each string written out on it holds blanked, for a call a string names -
    /// the help's prose of one - is no call; an interpolated string's text kept with its holes, which are code, and a
    /// verbatim or a raw string's kept as it is.
    /// </summary>
    private static string CodeOf(string line)
    {
        var code = new System.Text.StringBuilder(line.Length);
        var inside = Quoted.None;
        var depth = 0;

        for (var at = 0; at < line.Length; at++)
        {
            var character = line[at];

            switch (inside)
            {
                case Quoted.Plain when character == '\\' && at + 1 < line.Length:
                    code.Append("  ");
                    at++;
                    continue;

                case Quoted.Plain:
                    inside = character == '"' ? Quoted.None : inside;
                    code.Append(character == '"' ? '"' : ' ');
                    continue;

                case Quoted.Verbatim when character == '"' && at + 1 < line.Length && line[at + 1] == '"':
                    code.Append("\"\"");
                    at++;
                    continue;

                case Quoted.Verbatim:
                    inside = character == '"' ? Quoted.None : inside;
                    code.Append(character);
                    continue;

                case Quoted.Interpolated when character == '\\' && at + 1 < line.Length:
                    code.Append(line, at, 2);
                    at++;
                    continue;

                case Quoted.Interpolated:
                    depth += character == '{' ? 1 : character == '}' && depth > 0 ? -1 : 0;
                    inside = character == '"' && depth == 0 ? Quoted.None : inside;
                    code.Append(character);
                    continue;
            }

            // A character written out, a quote among them, is no string.
            if (character == '\'' && line.IndexOf('\'', at + 1) is > 0 and var closed && closed - at <= 3)
            {
                code.Append(line, at, closed - at + 1);
                at = closed;
                continue;
            }

            if (character == '"')
            {
                var run = 1;

                while (at + run < line.Length && line[at + run] == '"')
                {
                    run++;
                }

                // A raw string's quotes, three or more, and an empty string's two.
                if (run >= 2)
                {
                    code.Append(line, at, run);
                    at += run - 1;
                    continue;
                }

                var prefix = line.AsSpan(0, at);
                var marks = prefix[(prefix.TrimEnd("$@").Length)..];
                inside = marks.Contains('$') ? Quoted.Interpolated : marks.Contains('@') ? Quoted.Verbatim : Quoted.Plain;
                depth = 0;
            }

            code.Append(character);
        }

        return code.ToString();
    }

    /// <summary>What kind of string a place of a line is inside, where it is in one (<see cref="CodeOf"/>).</summary>
    private enum Quoted
    {
        None,
        Plain,
        Verbatim,
        Interpolated,
    }

    /// <summary>
    /// A call that parses or writes JSON by the serializer's or the reader's own rules; a document or a node is made by the
    /// owner alone, held by <see cref="NoJsonDocumentOrNodeIsMadeOutsideJsonDepth"/>.
    /// </summary>
    private static readonly Regex JsonCall = new(
        @"JsonSerializer\.(Deserialize|Serialize|SerializeToNode|SerializeToElement|SerializeToUtf8Bytes)|new Utf8JsonReader\(",
        RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture);

    /// <summary>An options argument: the depth's own owner, or an options-holding name the caller passes.</summary>
    private static readonly Regex JsonOptionsNamed = new(
        @"JsonDepth|\bOptions\b|\boptions\b|JsonOptions|LineOptions|LineReading|JsonConfigOptions|\bFrozen\b|\bWritten\b|\bJson\b|\bLine\b|LedgerOptions|_json",
        RegexOptions.CultureInvariant);

    /// <summary>The files whose JSON calls bound nothing, each with why.</summary>
    private static readonly Dictionary<string, string> JsonDepthExceptions = new(StringComparer.Ordinal)
    {
        // The owner itself: every other call names it.
        [@"DssHarness.Core\Json\JsonDepth.cs"] = "the one owner of the options every other call is held to name",

        [@"DssHarness.Core\Json\JsonDepth.Nodes.cs"] = "the same owner's other file, whose readers are given options made of JsonDepth.Reader",

        // A literal's writing: a number, a boolean, a null - nothing nests, so no options are passed.
        [@"DssHarness.Core\Json\JsonPathParser.cs"] = "SerializeToElement of a literal operand, which holds no nesting",
        [@"DssHarness.Core\Json\JsonPathEvaluator.cs"] = "SerializeToElement of a number, which holds no nesting",

        // A streamed reader whose state is a JsonReaderState(JsonDepth.Reader) made once, outside the loop.
        [@"DssHarness.Core\Agents\Http\ApiAnswers.cs"] = "a Utf8JsonReader over a refusal's body, its state made of JsonDepth.Reader",
        [@"DssHarness.Core\Codebase\Languages\JsonOutline.cs"] = "a Utf8JsonReader over a JSON file's bytes, its state made of JsonDepth.Reader",
        [@"DssHarness.Core\Json\JsonTokens.cs"] = "a Utf8JsonReader over each block a stream gives, its state made of JsonDepth.Reader",

        // A digest's input: four flat strings, one array, nothing that can nest.
        [@"DssHarness.Core\Web\Index\SitemapSettings.cs"] = "the writing of four flat strings whose bytes are hashed",
    };

    /// <summary>A constant a cap's name could hide behind: a number or a time, not a word.</summary>
    private static readonly Regex CapConstant = new(
        @"^\s*(?:(?:public|internal|private|protected)\s+)?(?:const|static\s+readonly)\s+(?<type>[\w.<>\[\], ?]+?)\s+(?<name>[A-Za-z_]\w*)\s*=",
        RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture);

    /// <summary>A name spelled like a cap: the word at its start, or at any hump inside it.</summary>
    private static readonly Regex CapName = new(
        @"^(Default)?(Most|Max|Least|Limit|Bound|Budget)|[a-z](Most|Max|Least|Limit|Bound|Budget)",
        RegexOptions.CultureInvariant);

    /// <summary>
    /// Every cap the walk finds, by the file it lives in and its name: the external facts (E1-E11), the planned rules
    /// (P1-P21), the page sizes and partitions that lose nothing, and the retired ones left for the owner of their
    /// file. A cap not here goes red; a here nothing declares comes off.
    /// </summary>
    private static readonly Dictionary<string, string> NamedFactsAndPlannedRules = new(StringComparer.Ordinal)
    {
        [@"DssHarness.Core\Orchestration\Flow\FlowIssueGroup.cs|Most"] = "a partition: how many small issues one visit of a triage checks, five by the user's word; the next go with another visit, and none is left out",
        [@"DssHarness.Core\Orchestration\Flow\OlderIssueSize.cs|MostDays"] = "the user's word of what a small mend is, two hours of a person's work: a larger one is asked about, and none is left out",
        // External facts, E1-E11, each kept and named as the fact it is.
        [@"DssHarness.Core\Waiting\Waits.cs|LeastPause"] = "E8: .NET's timers are asked for a millisecond at least",
        [@"DssHarness.Core\Agents\ClaudeApi\ClaudeApiRequest.cs|MostLeastItems"] = "E10: Claude's structured outputs take minItems 0 or 1 and no maxItems",
        [@"DssHarness.Core\Codebase\Lexing\CFamilyLexer.cs|MostRawDelimiter"] = "E1: the C++ raw-string delimiter is at most 16 characters",
        [@"DssHarness.Core\Codebase\Languages\MarkupText.cs|MostCharacters"] = "AngleSharp's buffered source is held whole, so a markup text over int.MaxValue characters is unread",
        [@"DssHarness.Core\Codebase\Languages\MarkdownInlines.cs|MostLabel"] = "CommonMark: a link label holds at most 999 characters between its brackets",
        [@"DssHarness.Core\Execution\ILineMask.cs|MostReference"] = "E6: WHATWG's longest named character reference is 32 characters with its semicolon",
        [@"DssHarness.Core\Git\GitMerge.cs|MostConflictsCounted"] = "E5: git-merge-file's exit code is truncated at 127, so the conflicts are counted in the text",
        [@"DssHarness.Core\FileSystem\TreeMirror.cs|MaximumIncludeDepth"] = "git's own MAX_INCLUDE_DEPTH: it follows configuration includes ten deep and refuses the eleventh",
        [@"DssHarness.Core\Testing\Shards\MochaShards.cs|Most"] = "mocha ends with how many failures it counted, 255 for any more: a run that ended so says no count to hold to its report's",
        [@"DssHarness.Core\Json\JsonPathParser.cs|MostInteger"] = "E7: JSON and JSONPath integers are exact only up to 2^53-1 (I-JSON)",
        [@"DssHarness.Core\Mutations\PristineJudge.cs|LongestBound"] = "E8: .NET's timer maximum of uint.MaxValue-1 milliseconds",
        [@"DssHarness.Core\Platform\HostPlatform.cs|WindowsMaxPath"] = "E9: Windows MAX_PATH is 260",
        [@"DssHarness.Core\Web\WebFileName.cs|MostOfAName"] = "E9: a file system's longest name is 255, less the hash a downloaded file's begins with",
        [@"DssHarness.Core\Agents\Runtime\TarReading.cs|MostOfAName"] = "E9: the longest path any system opens is 32,767 characters, each of three bytes at the most",
        [@"DssHarness.Core\Platform\MacSandboxHost.cs|MostPathBytes"] = "E9: macOS PATH_MAX is 1024",
        [@"DssHarness.Core\Processes\Containment.cs|JobObjectExtendedLimit"] = "E9: the Windows information class a job's limits are set through, the interop's own value",
        [@"DssHarness.Core\Orchestration\Flow\Runners\PublishStepRunners.cs|BodyLimit"] = "GitHub takes a pull request's text of at most 65,536 characters: what is longer says that its rest stands in the run's records",
        [@"DssHarness.Core\Orchestration\Flow\Runners\PublishStepRunners.cs|TitleLimit"] = "GitHub takes a pull request's title of at most 256 characters: a longer one stands whole in the text",
        [@"DssHarness.Core\Web\Index\SitemapDocument.cs|MostEntries"] = "E11: a sitemap holds at most 50,000 URLs (sitemaps.org)",
        [@"DssHarness.Core\Web\Index\SitemapDocument.cs|MostBytes"] = "E11: a sitemap holds at most 50 MiB (sitemaps.org)",

        // Planned rules, P1-P21, the record the user confirmed.
        [@"DssHarness.Core\Agents\AgentRunner.cs|MostBackoffSeconds"] = "P1: the workflow backoff's ceiling, 900, aliased to the engine's one owner",
        [@"DssHarness.Core\Agents\ClaudeCode\ClaudeCodeClient.cs|InterruptBound"] = "P11: Claude Code's interrupt has 10 s",
        [@"DssHarness.Core\Agents\IAgentClient.cs|DefaultHandoffBound"] = "P1: handoffSeconds' default, 180",
        [@"DssHarness.Core\Agents\Loop\ToolLoop.cs|MostNudges"] = "P12: continue nudges twice",
        [@"DssHarness.Core\Agents\Loop\ToolLoop.cs|DefaultMaxRetries"] = "P13: maxRetries' default, 6",
        [@"DssHarness.Core\Agents\Loop\ToolLoop.cs|DefaultMaxRetryWait"] = "P13: maxRetryWaitSeconds' default, 300",
        [@"DssHarness.Core\Agents\Runtime\AgentTools.cs|MostDeletedEntries"] = "P15: delete_directory refuses more than 2,000 entries",
        [@"DssHarness.Core\Ci\GhProcess.cs|Limit"] = "P6: a gh call at 5 min",
        [@"DssHarness.Core\Ci\CiLegsService.cs|DefaultLimit"] = "the ci legs' own default: runs read when nothing says otherwise, the newest one",
        [@"DssHarness.Core\Configuration\AdmissionSettings.cs|MostSeconds"] = "P18: the admission ceilings, settle and poll at most 3,600 s",
        [@"DssHarness.Core\Configuration\AdmissionSettings.cs|MostWaitMinutes"] = "P18: maxWaitMinutes at most 10,080",
        [@"DssHarness.Core\Configuration\AdmissionSettings.cs|DefaultMaxMemoryPercent"] = "P18: the admission defaults, 76%",
        [@"DssHarness.Core\Configuration\AdmissionSettings.cs|DefaultSettleLeastSeconds"] = "P18: the admission defaults, settle 15-90 s",
        [@"DssHarness.Core\Configuration\AdmissionSettings.cs|DefaultSettleMostSeconds"] = "P18: the admission defaults, settle 15-90 s",
        [@"DssHarness.Core\Configuration\AdmissionSettings.cs|DefaultMaxWaitMinutes"] = "P18: the admission defaults, wait 60 min",
        [@"DssHarness.Core\Configuration\PolicyModels.cs|DefaultMaxDeleteFraction"] = "the default of the user's own safety rule sync.maxDeleteFraction, a refusal that names every deletion, not a cut",
        [@"DssHarness.Core\Execution\LegAdmission.cs|DropsAtMostEvery"] = "P18: a WSL cache drop at most once a minute, a cadence",
        [@"DssHarness.Core\Git\GitPublisher.cs|CommitLimit"] = "P6: a commit bounded at 15 min",
        [@"DssHarness.Core\Git\GitPublisher.cs|PushLimit"] = "P6: a push at 5 min",
        [@"DssHarness.Core\Orchestration\Flow\AgentSkills.cs|BodyLimit"] = "P8: a skill body over 64,000 characters is refused",
        [@"DssHarness.Core\Orchestration\Flow\AgentSkills.cs|FileLimit"] = "P8: a skill folder of more than 500 files is refused",
        [@"DssHarness.Core\Orchestration\Flow\AgentSkills.cs|SizeLimit"] = "P8: a skill folder of more than 16 MB is refused",
        [@"DssHarness.Core\Orchestration\Flow\WorkflowModels.cs|MostVisits"] = "P1: recover.maxVisits 1-99",
        [@"DssHarness.Core\Orchestration\Flow\WorkflowModels.cs|MostTimeoutMinutes"] = "P1: timeoutMinutes 1-1,440",
        [@"DssHarness.Core\Orchestration\Flow\WorkflowModels.cs|MostBackoffSeconds"] = "P1: backoffSeconds 1-900, the doubling held at 900",
        [@"DssHarness.Core\Orchestration\Flow\WorkflowModels.cs|MostGraphPromptTokens"] = "P16: graphPromptTokens 0-20,000",
        [@"DssHarness.Core\Orchestration\Flow\WorkflowModels.cs|DefaultMaxInstances"] = "P1: maxInstances' default, 5,000",
        [@"DssHarness.Core\Orchestration\Flow\WorkflowModels.cs|DefaultMaxRetries"] = "P1: retries' default, 3",
        [@"DssHarness.Core\Orchestration\Flow\WorkflowModels.cs|DefaultMaxVisits"] = "P1: a handler's maxVisits default, 3",
        [@"DssHarness.Core\Orchestration\Flow\WorkflowModels.cs|DefaultMaxAddedIterations"] = "P1: maxAddedIterations 0-10, default 1",
        [@"DssHarness.Core\Orchestration\Flow\WorkflowModels.cs|DefaultBlockersLimitRounds"] = "P1: blockersLimitRounds 1-20",
        [@"DssHarness.Core\Web\Search\WebSearchSources.cs|MostMaxPerStep"] = "P17: maxPerStep 1-1,000",
        [@"DssHarness.Core\Web\Search\WebSearchSources.cs|DefaultMaxPerStep"] = "P17: maxPerStep's default, 60",
        [@"DssHarness.Core\Web\Search\Kinds\SitemapKind.cs|MostRefreshDays"] = "a Range: the clock's whole span, refreshDays any number of days",
        [@"DssHarness.Core\Configuration\AdmissionSettings.cs|MostAgeAfterMinutes"] = "a Range: the clock's whole span, ageAfterMinutes any number of minutes",
        [@"DssHarness.Core\Agents\Runtime\AgentTools.cs|MostWhereNoneIsSaid"] = "a Range: a long's whole span, a tool's whole number any a long holds where nothing smaller bounds it",
        [@"DssHarness.Core\Execution\DispatchOrder.cs|LeastPriority"] = "the run's priority, 1 by default, the least a run has",
        [@"DssHarness.Core\Testing\Shards\ShardDealer.cs|Most"] = "a planned range: a leg's tests are asked to run in 1-64 shards, and every unit of them runs however many there are",
        [@"DssHarness.Core\Codebase\CodebaseGraphShape.cs|MostMapTokens"] = "P16: the repository map's tokens 0-2,000",

        // Page sizes and partitions: every entry stays reachable, so none bounds anything.
        [@"DssHarness.Core\Agents\Runtime\CodebaseGraphTool.cs|MostCharacters"] = "paging: PageRoom.GraphAnswer, the graph answer's page size",
        [@"DssHarness.Core\Codebase\GraphPages.cs|LeastRoom"] = "paging: PageRoom.Least, the least a page is given",
        [@"DssHarness.Core\Pages\PageRoom.cs|Least"] = "paging: the least a page is given",
        [@"DssHarness.Core\Pages\Pieces.cs|Least"] = "paging: the room the least piece of an entry takes, which a head given again leaves so no page passes its room",
        [@"DssHarness.Core\Sync\SyncServe.cs|MostFilesInABatch"] = "partition: files cross in batches, every one of them",
        [@"DssHarness.Core\Web\Index\SitemapFill.cs|MostStaleLines"] = "compaction: fill.jsonl is written anew once its stale lines outnumber those kept, never emptied",

        // The longest of what is read: what is longer is none of it, so nothing that is read is left out.
        [@"DssHarness.Core\Codebase\Languages\CSharpPaths.cs|MostNames"] = "the longest name read, System.IO's classes by their whole names: a longer chain names none of them",
        [@"DssHarness.Core\Codebase\Languages\PyprojectFiles.cs|MostKeys"] = "the most keys a value read stands under, a Hatch target's custom hook: a value under more is none of them",

        // A floor, not a cap: the least a wait is, which only ever waits longer and keeps a verdict from resting on a busy
        // machine's own delay, or the least a count of a list's first entries is; nothing is cut or left out by it.
        [@"DssHarness.Core\Mutations\PristineJudge.cs|LeastBound"] = "floor: a mutated run is waited for ten seconds at least, past what one measurement of a short run says",
        [@"DssHarness.Core\Orchestration\Flow\FlowRunReport.cs|LeastTop"] = "floor: top, the caller's own count of the steps each signal names, counts from the first of a list, 1; any larger count names more",

        // Presentation, not a cap: a derived label's shape.
        [@"DssHarness.Core\Web\WebFileName.cs|MostOfAnEnding"] = "presentation: the ending kept of a downloaded file's name longer than a file system holds; the bytes are kept whole",
        [@"DssHarness.Core\Agents\SideTasks\SideTaskService.cs|MostNameCharacters"] = "presentation: the label of a derived side-task name; the prompt is kept whole",

        // The caller's own selection, no ceiling of the tool's.
        [@"DssHarness.Cli\Commands\CheckCiLegsCommand.cs|LimitOption"] = "the caller's own --limit, a selection the person asks for",
    };

    /// <summary>The namespaces a front end may reach of Core directly.</summary>
    private static readonly string[] AllowedNamespaces =
    [
        "DssHarness.Core.Application",
        "DssHarness.Core.Help",
        "DssHarness.Core.Output",
        "DssHarness.Core.Results",
    ];

    /// <summary>
    /// The documents say the boundaries these tests enforce, in the terms the tests hold: the seam a front end
    /// reaches Core through, the reviewed few and why each stays, the layer below sharing only the layer's
    /// contracts, the one composition root, the budget a command's wiring keeps - so a reader of the documents
    /// and a reader of the tests are told the same thing.
    /// </summary>
    [Fact]
    public void TheLayeringTheDocumentsState_IsTheOneTheTestsHold()
    {
        var architecture = Prose.Document("docs", "architecture.md");

        Assert.Contains(
            "The seam a front end reaches Core through is narrower still, and held by tests rather than discipline",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "or is one of a few reviewed types, each with its reason on the list",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "A reviewed entry nothing references any more, or one a use case reaches, is taken off the list - the test demands both",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "The services a command only calls are marked as the use cases they are",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "the layer below shares the layer's contracts but never its machinery",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            Prose.Words(
                $"None of the platform's seams (`{nameof(DssHarness.Core.FileSystem.IFileSystem)}`, `{nameof(DssHarness.Core.Processes.IProcessRunner)}`, "
                + $"`{nameof(DssHarness.Core.Git.IGitClient)}`, `{nameof(DssHarness.Core.Platform.IHostPlatform)}`, "
                + $"`{nameof(DssHarness.Core.Repository.IHarnessContextLoader)}`) is ever among them"),
            Prose.Words(architecture),
            StringComparison.Ordinal);
        Assert.Contains(
            Prose.Words("That is read from the core's own metadata, not its source's text"),
            Prose.Words(architecture),
            StringComparison.Ordinal);
        Assert.Contains(
            Prose.Words($"the few points it is open to below it, each reviewed with its reason - the facts every document of an operation says (`{nameof(DssHarness.Core.Application.IDocumentFacts)}`)"),
            Prose.Words(architecture),
            StringComparison.Ordinal);
        Assert.Contains(
            Prose.Words($"what an operation writes at its end once its work has stopped (`{nameof(DssHarness.Core.Application.IEndWrites)}`), which the service that writes it answers and a terminal's second interrupt says is still to come"),
            Prose.Words(architecture),
            StringComparison.Ordinal);
        Assert.Contains("The command line builds no container", architecture, StringComparison.Ordinal);
        Assert.Contains(
            "no command's wiring outgrows 220 lines but the two files that declare several commands' options",
            architecture,
            StringComparison.Ordinal);

        var readme = Prose.Words(File.ReadAllText(Path.Combine(Prose.RepositoryRoot(), "README.md")));

        Assert.Contains(
            "everything a command does lives in the Core library behind a use case - one interface per operation, its request and its report the contract",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            "the boundary is enforced by tests that read the built command line itself",
            readme,
            StringComparison.Ordinal);
    }

    /// <summary>Lines a command's wiring takes; wiring past it has work hiding in it.</summary>
    private const int Budget = 220;

    /// <summary>The two files that declare several commands' options, over the budget by design.</summary>
    private static readonly HashSet<string> OverBudgetByDesign = ["AnchorCommands.cs", "AgentCommands.cs"];

    /// <summary>
    /// The types the plan keeps where their rules are, each with its reason: a name Core's own sentences or
    /// wire say, a program the tool publishes as itself, a prompt the machine's own console asks, a status a
    /// command's whole contract is, or the rendering of the report a command's use case answers.
    /// </summary>
    private static readonly Dictionary<string, string> Reviewed = new(StringComparer.Ordinal)
    {
        // The composition root every front end calls once.
        ["DssHarness.Core.Composition.ServiceRegistration"] = "the composition root, called once by the console's host as every front end calls it",

        // The host wire and the hidden commands that speak it.
        ["DssHarness.Core.Processes.ContainedPlaces"] = "the places a contained child may write, which the hidden command that places one builds",

        // The console's own pieces, which only a front end can be or show.
        ["DssHarness.Core.Orchestration.Flow.FlowTerminal"] = "the console's own counting of a run session's interrupts, which only a front end can take",
        ["DssHarness.Core.Execution.CommandInterrupts"] = "the console's own first Ctrl+C and second, which only a front end can take; every command runs between them",

        // The anchor commands' option names, kept where Core's own refusal sentences say them.
        ["DssHarness.Core.Anchors.AnchorCellNames"] = "the cells' names and the option that selects them all, which Core's own sentences name",

        // The run and its origins: named by every command that reports one.
        ["DssHarness.Core.Repository.CommandOrigin"] = "how a command line came to run, which the host agent's own serving of one sets",

        // What a front end may not do for itself: prompt a person.
        ["DssHarness.Core.Secrets.ISuperuserPrompt"] = "the console's own prompt, which only a front end can ask",
        ["DssHarness.Core.Secrets.PromptAvailability"] = "whether a prompt can be asked at all, which the console alone knows",
        ["DssHarness.Core.Secrets.MaskedPassword"] = "reading what a person types without echoing it, which only the console can",
        ["DssHarness.Core.Agents.SideTasks.SideTaskTerminal"] = "the console's own terminal for a side-task's chat, which only a front end can show",
        ["DssHarness.Core.Execution.TerminalLines"] = "the lines a person types at the console, an interrupt that ends a reading told from the input's end, which only a front end can read",

        // The renderers of the reports their commands' use cases answer: the text is the report's own, the
        // document kind is the session's, and neither is the command's to write.
        ["DssHarness.Core.Legs.LegsReports"] = "renders the report the legs command's use case answers",
        ["DssHarness.Core.Tools.ToolProvisionReports"] = "renders the report the install-missing-tools command's use case answers",
        ["DssHarness.Core.Packages.PrebuildReports"] = "renders the report the prebuild command's use case answers",
        ["DssHarness.Core.Agents.AgentProviderReports"] = "renders the report the list-agent-providers command's use case answers",
        ["DssHarness.Core.Anchors.AnchorReports"] = "renders the report the anchor commands' use case answers",
        ["DssHarness.Core.Anchors.AnchorCitationReports"] = "renders the report the check-anchor-citations command's use case answers",
        ["DssHarness.Core.Ci.CiLegsReports"] = "renders the report the check-ci-legs command's use case answers",
        ["DssHarness.Core.Ci.CiFailuresReports"] = "renders the report the read-ci-failures command's use case answers",
        ["DssHarness.Core.Orchestration.Flow.WorkflowExportReports"] = "renders the report the export-workflow command's use case answers",
        ["DssHarness.Core.Orchestration.Flow.ReadinessReports"] = "renders the report the check command's use case answers",
        ["DssHarness.Core.Orchestration.Flow.WorkflowValidationReports"] = "renders the report the validate-workflow command's use case answers",
        ["DssHarness.Core.Orchestration.Flow.WorkflowCacheReports"] = "renders the report the workflow-cache command's use case answers",
        ["DssHarness.Core.Codebase.CodebaseGraphQueryReports"] = "renders the report the query-codebase-graph command's use case answers",
        ["DssHarness.Core.LineEndings.LineEndingReports"] = "renders the report the fix-line-endings command's use case answers",
        ["DssHarness.Core.Orchestration.Flow.FlowReports"] = "renders the report the flow verbs' use case answers",
        ["DssHarness.Core.Orchestration.OrchestrationReports"] = "renders the report the orchestrator and agent verbs' use case answers",
        ["DssHarness.Core.SetUps.SetUpReports"] = "renders the report the set-up commands' use case answers",
        ["DssHarness.Core.Agents.SideTasks.SideTaskReports"] = "renders the report the side-task commands' use case answers",
        ["DssHarness.Core.Runs.RunStateReports"] = "renders the report the read-run-state command's use case answers",
        ["DssHarness.Core.Orchestration.Flow.OrchestratorStateReports"] = "renders the report the read-orchestrator-state command's use case answers",
        ["DssHarness.Core.Runs.RunStopReports"] = "renders the report the stop-run command's use case answers",
        ["DssHarness.Core.Worktrees.WorktreeReports"] = "renders the report the worktree commands' use case answers",
        ["DssHarness.Core.Execution.QueueReports"] = "renders the report the queue command's use case answers",

        // The hidden process commands the program starts for its own machinery.
        ["DssHarness.Core.Processes.ContainExec"] = "the hidden command that places a contained child, which the program runs for itself",
        ["DssHarness.Core.Processes.IsolateExec"] = "the hidden command that starts an isolated child's place on Windows, which the program runs for itself",
        ["DssHarness.Core.Codebase.CodeGraphReadingChildren"] = "the hidden command that reads a language by a library of its own, which the program runs for itself",
        ["DssHarness.Core.Hosts.HangUp"] = "the hang-up a held machine waits out, which the hidden hold's own wiring takes",
        ["DssHarness.Core.Hosts.HostKeeperStart"] = "the hidden keeper's start, which records what ends it before its session's services are built, so only that command's own wiring can make it",

        // The owners of an option's name, kept where its rule is because Core's own sentences name the option.
        ["DssHarness.Core.Runners.CommandLineInputs"] = "the option that gives a runner its command line, which Core's own sentences name",
        ["DssHarness.Core.Runners.StepSelection"] = "the option that selects a runner's steps, which Core's own sentences name",

        // The owners of an option's values, which Core's own sentences name.
        ["DssHarness.Core.Codebase.GraphRelations"] = "the graph's own edge names, which the option that follows one lists as its values",
        ["DssHarness.Core.Orchestration.Flow.FlowRunReport"] = "what a report's dollars may be grouped by (Groupings), which --by lists as its values and Core's own refusal of another names",
        ["DssHarness.Core.Orchestration.Flow.OrchestratorStateService"] = "the records read-orchestrator-state gives raw (RawNames, RawLogs), which --raw and --from list as their values and Core's own refusals name",
        ["DssHarness.Core.Orchestration.Flow.WorkflowTemplates"] = "the workflows this tool ships (ShippedWorkflows), which export-workflow's --shipped takes as its value and Core's own help names",
    };

    /// <summary>The application layer's namespace, its use cases and their machinery.</summary>
    private const string Application = "DssHarness.Core.Application";

    /// <summary>The composition root's namespace.</summary>
    private const string Composition = "DssHarness.Core.Composition";

    /// <summary>The help's namespace.</summary>
    private const string Help = "DssHarness.Core.Help";

    /// <summary>The types the use cases reach, computed once for every test that asks.</summary>
    private static readonly Lazy<HashSet<string>> Reached = new(TypesReachedFromTheUseCases);

    /// <summary>Every opcode by its value, for reading a method's instructions.</summary>
    private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(field => (OpCode)field.GetValue(null)!)
        .ToDictionary(code => code.Value);

    /// <summary>Whether <paramref name="space"/> is <paramref name="layer"/> or a namespace inside it.</summary>
    private static bool Under(string space, string layer)
        => string.Equals(space, layer, StringComparison.Ordinal) || space.StartsWith(layer + ".", StringComparison.Ordinal);

    /// <summary>Whether a type of Core is inside the application layer, its composition or its help, nested types by their outermost.</summary>
    private static bool InsideItsOwnLayers(Type type)
        => type.Namespace is { } space && (Under(space, Application) || Under(space, Composition) || Under(space, Help));

    /// <summary>
    /// Every type <paramref name="type"/> names: its bases and interfaces, its generic parameters' constraints, the
    /// signatures of its fields, properties, events, methods and constructors, and in each body its locals, the
    /// exceptions it catches and every type, method and field its instructions name - with their signatures - each
    /// taken apart into what it is made of: an array's element, a generic's definition and arguments.
    /// </summary>
    private static HashSet<Type> TypesNamedBy(Type type)
    {
        const BindingFlags Everything = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var named = new HashSet<Type>();

        if (type.BaseType is { } baseType)
        {
            Take(baseType);
        }

        foreach (var implemented in type.GetInterfaces())
        {
            Take(implemented);
        }

        foreach (var parameter in type.IsGenericTypeDefinition ? type.GetGenericArguments() : [])
        {
            foreach (var constraint in parameter.GetGenericParameterConstraints())
            {
                Take(constraint);
            }
        }

        foreach (var field in type.GetFields(Everything))
        {
            Take(field.FieldType);
        }

        foreach (var property in type.GetProperties(Everything))
        {
            Take(property.PropertyType);
        }

        foreach (var raised in type.GetEvents(Everything))
        {
            Take(raised.EventHandlerType!);
        }

        foreach (var method in type.GetMethods(Everything).Cast<MethodBase>().Concat(type.GetConstructors(Everything)))
        {
            Signature(method);

            foreach (var parameter in method.IsGenericMethodDefinition ? method.GetGenericArguments() : [])
            {
                foreach (var constraint in parameter.GetGenericParameterConstraints())
                {
                    Take(constraint);
                }
            }

            if (method.GetMethodBody() is not { } body)
            {
                continue;
            }

            foreach (var local in body.LocalVariables)
            {
                Take(local.LocalType);
            }

            foreach (var clause in body.ExceptionHandlingClauses.Where(clause => clause.Flags == ExceptionHandlingClauseOptions.Clause))
            {
                Take(clause.CatchType!);
            }

            var typeArguments = type.IsGenericTypeDefinition ? type.GetGenericArguments() : null;
            var methodArguments = method.IsGenericMethodDefinition ? method.GetGenericArguments() : null;

            foreach (var (_, token) in OperandsIn(body.GetILAsByteArray() ?? []))
            {
                switch (type.Module.ResolveMember(token, typeArguments, methodArguments))
                {
                    case Type referenced:
                        Take(referenced);
                        break;

                    case MethodBase called:
                        Take(called.DeclaringType!);
                        Signature(called);

                        foreach (var argument in called.IsGenericMethod ? called.GetGenericArguments() : [])
                        {
                            Take(argument);
                        }

                        break;

                    case FieldInfo field:
                        Take(field.DeclaringType!);
                        Take(field.FieldType);
                        break;
                }
            }
        }

        return named;

        void Signature(MethodBase method)
        {
            if (method is MethodInfo returning)
            {
                Take(returning.ReturnType);
            }

            foreach (var parameter in method.GetParameters())
            {
                Take(parameter.ParameterType);
            }
        }

        void Take(Type taken)
        {
            if (taken.HasElementType)
            {
                Take(taken.GetElementType()!);
            }
            else if (taken.IsGenericParameter)
            {
                return;
            }
            else if (taken.IsConstructedGenericType)
            {
                Take(taken.GetGenericTypeDefinition());

                foreach (var argument in taken.GetGenericArguments())
                {
                    Take(argument);
                }
            }
            else
            {
                named.Add(taken);
            }
        }
    }

    /// <summary>The metadata tokens an IL body's instructions carry for a type, a method or a field, each with the instruction that carries it, in order.</summary>
    private static IEnumerable<(OpCode Code, int Token)> OperandsIn(byte[] il)
    {
        var at = 0;

        while (at < il.Length)
        {
            var code = OpCodesByValue[il[at] == 0xFE ? unchecked((short)(0xFE00 | il[at + 1])) : il[at]];

            at += code.Size;

            switch (code.OperandType)
            {
                case OperandType.InlineField or OperandType.InlineMethod or OperandType.InlineTok or OperandType.InlineType:
                    yield return (code, BitConverter.ToInt32(il, at));
                    at += 4;
                    break;

                case OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar:
                    at += 1;
                    break;

                case OperandType.InlineVar:
                    at += 2;
                    break;

                case OperandType.InlineBrTarget or OperandType.InlineI or OperandType.InlineSig or OperandType.InlineString or OperandType.ShortInlineR:
                    at += 4;
                    break;

                case OperandType.InlineI8 or OperandType.InlineR:
                    at += 8;
                    break;

                case OperandType.InlineSwitch:
                    at += 4 + (4 * BitConverter.ToInt32(il, at));
                    break;
            }
        }
    }

    /// <summary>
    /// Every type of Core the command line's own assembly references, read from its metadata: each type its
    /// types, fields and calls name, nested types spelled as the metadata spells them.
    /// </summary>
    private static HashSet<string> CoreTypesTheCommandLineReferences()
    {
        using var stream = File.OpenRead(CliRunner.BuiltAssemblyPath);
        using var pe = new PEReader(stream);
        var md = pe.GetMetadataReader();
        var referenced = new HashSet<string>(StringComparer.Ordinal);

        foreach (var handle in md.TypeReferences)
        {
            var reference = md.GetTypeReference(handle);

            if (ScopeNamesTheCore(md, reference.ResolutionScope))
            {
                referenced.Add(FullName(md, handle));
            }
        }

        foreach (var handle in md.MemberReferences)
        {
            var member = md.GetMemberReference(handle);

            if (member.Parent.Kind == HandleKind.TypeReference)
            {
                var parent = (TypeReferenceHandle)member.Parent;
                var reference = md.GetTypeReference(parent);

                if (ScopeNamesTheCore(md, reference.ResolutionScope))
                {
                    referenced.Add(FullName(md, parent));
                }
            }
        }

        return referenced;
    }

    /// <summary>Whether a type reference's scope resolves, however deeply nested it is, to the Core assembly.</summary>
    private static bool ScopeNamesTheCore(MetadataReader md, EntityHandle scope)
        => scope.Kind switch
        {
            HandleKind.AssemblyReference => CoreParts.All.Any(part => Ordinal(
                md.GetString(md.GetAssemblyReference((AssemblyReferenceHandle)scope).Name),
                part.GetName().Name!)),
            HandleKind.TypeReference => ScopeNamesTheCore(
                md,
                md.GetTypeReference((TypeReferenceHandle)scope).ResolutionScope),
            _ => false,
        };

    /// <summary>String equality the metadata's own way.</summary>
    private static bool Ordinal(string left, string right) => string.Equals(left, right, StringComparison.Ordinal);

    /// <summary>A type reference's full name, nested types spelled <c>Ns.Outer/Inner</c> as the metadata does.</summary>
    private static string FullName(MetadataReader md, TypeReferenceHandle handle)
    {
        var reference = md.GetTypeReference(handle);
        var name = md.GetString(reference.Name);

        return reference.ResolutionScope.Kind == HandleKind.TypeReference
            ? $"{FullName(md, (TypeReferenceHandle)reference.ResolutionScope)}/{name}"
            : $"{md.GetString(reference.Namespace)}.{name}";
    }

    /// <summary>
    /// The types a front end may reach through the use cases, read from the assemblies themselves and never listed by
    /// hand: each use case - an interface deriving <see cref="IUseCase"/>, or a class marked as one with no such
    /// interface of its own - and the marker they share; the requests and results of each instance operation a use case
    /// declares; and from those only what data is made of - each type's public instance properties and fields, its bases
    /// and interfaces, a delegate's signature, and an array's element or a generic's arguments. A static helper beside a
    /// use case is no operation of it, a method of a request or a result is no part of what it is made of, and a
    /// constructor's parameters are a record's own properties already and a service's dependencies otherwise - a service
    /// a request carries is handed over made, never made by a front end - so none of them widens what a front end may
    /// reach.
    /// </summary>
    private static HashSet<string> TypesReachedFromTheUseCases()
    {
        const BindingFlags Declared = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        var reached = new HashSet<string>(StringComparer.Ordinal) { Name(typeof(IUseCase)) };
        var frontier = new Queue<Type>();

        foreach (var useCase in CoreTypes.Where(IsUseCase))
        {
            reached.Add(Name(useCase));

            foreach (var operation in useCase.GetMethods(Declared))
            {
                Signature(operation);
            }
        }

        while (frontier.Count > 0)
        {
            var type = frontier.Dequeue();

            foreach (var property in type.GetProperties(Declared))
            {
                Add(property.PropertyType);
            }

            foreach (var field in type.GetFields(Declared))
            {
                Add(field.FieldType);
            }

            if (type.BaseType is { } baseType)
            {
                Add(baseType);
            }

            foreach (var implemented in type.GetInterfaces())
            {
                Add(implemented);
            }

            if (typeof(Delegate).IsAssignableFrom(type) && type.GetMethod("Invoke") is { } invoke)
            {
                Signature(invoke);
            }
        }

        return reached;

        void Signature(MethodBase method)
        {
            if (method is MethodInfo returning)
            {
                Add(returning.ReturnType);
            }

            foreach (var parameter in method.GetParameters())
            {
                Add(parameter.ParameterType);
            }
        }

        void Enqueue(Type type)
        {
            if (CoreParts.All.Contains(type.Assembly) && reached.Add(Name(type)))
            {
                frontier.Enqueue(type);
            }
        }

        void Add(Type type)
        {
            if (type.HasElementType)
            {
                Add(type.GetElementType()!);
                return;
            }

            if (type.IsGenericParameter)
            {
                return;
            }

            if (type.IsConstructedGenericType)
            {
                foreach (var argument in type.GetGenericArguments())
                {
                    Add(argument);
                }

                Enqueue(type.GetGenericTypeDefinition());
                return;
            }

            Enqueue(type);
        }
    }

    /// <summary>
    /// Whether a type of Core is a use case a front end resolves: an interface deriving <see cref="IUseCase"/>, or a class
    /// marked as one that implements no such interface - where it does, the interface is the use case.
    /// </summary>
    private static bool IsUseCase(Type type)
        => type != typeof(IUseCase)
            && typeof(IUseCase).IsAssignableFrom(type)
            && (type.IsInterface || !type.GetInterfaces().Any(implemented => implemented != typeof(IUseCase) && typeof(IUseCase).IsAssignableFrom(implemented)));

    /// <summary>A type's full name as the metadata spells it, nested types apart with <c>/</c>.</summary>
    private static string Name(Type type)
        => type.IsNested
            ? $"{Name(type.DeclaringType!)}/{type.Name}"
            : $"{type.Namespace}.{type.Name}";
}
