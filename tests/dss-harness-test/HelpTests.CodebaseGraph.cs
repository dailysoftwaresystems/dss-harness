using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using DssHarness.Core.Anchors;
using DssHarness.Core.Ci;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Help;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Mutations;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;
using DssHarness.Core.Runs;
using DssHarness.Core.Sync;

namespace DssHarness.Tests;

public sealed partial class HelpTests
{
    /// <summary>
    /// The codebase-graph topic says how long a declaration's hash is from the one constant that holds it
    /// (CodeGraphIds.HashLength), never by a word of its own for the number, so a hash of another length is never said as
    /// the old one.
    /// </summary>
    [Fact]
    public void TheCodebaseGraphTopic_SaysANodesHashLength_FromItsOneConstant()
    {
        var prose = Prose.Words(HelpText.Of("codebase-graph").StandardOutput);

        Assert.Contains(
            Prose.Words($"Every node an answer names by its handle carries path:start-end - a declaration # with the first {DssHarness.Core.Codebase.CodeGraphIds.HashLength.ToString(CultureInfo.InvariantCulture)} characters of its digest too, a file its lines - and no answer of a read is cut"),
            prose,
            StringComparison.Ordinal);
    }

    /// <summary>The codebase-graph topic, and the architecture, say how an edit's written lines are found again: by each line's hash, linear, else where written.</summary>
    [Fact]
    public void TheCodebaseGraphTopic_SaysAnEditsLinesAreFoundByEachLinesHash()
    {
        Assert.Contains(
            Prose.Words("or an edit wrote, by its lines where they stand once in the file now - found by each line's hash in work linear in the file and in them, and told by the hash of them all - else where it wrote them"),
            Prose.Words(HelpText.Of("codebase-graph").StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains(
            Prose.Words("found by each line's hash (`GraphWrittenLines.LineHashes`, `CodeGraphIds.LineHashes`) in one match linear in the file and in them (`CodebaseWorkingSet.WrittenAt`, each of the file's lines hashed once) and told by the hash of them all, else where it wrote them"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>The codebase-graph topic says the context pack's seeds, walk, weights and pages, and find's ties, as the code holds them.</summary>
    [Fact]
    public void TheCodebaseGraphTopic_SaysTheContextPacksSeedsWalkAndPages_FromTheCode()
    {
        var prose = Prose.Words(HelpText.Of("codebase-graph").StandardOutput);

        Assert.Contains(Prose.Words("and every node its words match, each at its score's share of the best match's weight."), prose, StringComparison.Ordinal);
        Assert.Contains(Prose.Words("every site and home of the classes of the work item it is an instance of, where its prompt shows them ({input.item.classes}; a placeholder that only tests them, as {!empty(input.item.classes)} does, shows none), each site's declaration at the weight of a node named and its file's declarations at a named file's where it names no symbol its file carries, so a fresh agent holds every site's declaration"), prose, StringComparison.Ordinal);
        Assert.Contains(Prose.Words("From all of them at once the walk goes best first over calls both ways, the type relations, tests and the types a node names, with no count of hops"), prose, StringComparison.Ordinal);
        Assert.Contains(Prose.Words($"({string.Join(", ", DssHarness.Core.Codebase.CodeConfidences.All.Select(confidence => $"{confidence} {DssHarness.Core.Codebase.CodebaseContextPack.Confidence(confidence).ToString(System.Globalization.CultureInfo.InvariantCulture)}"))})"), prose, StringComparison.Ordinal);
        Assert.Contains(Prose.Words("so a hub is gone through and its many neighbours are ranked down by how many they are, never cut."), prose, StringComparison.Ordinal);
        Assert.Contains(Prose.Words($"or which page it is, that more follows and how to ask for the next - graph's {DssHarness.Core.Agents.Runtime.CodebaseGraphTool.NameOf(DssHarness.Core.Agents.Runtime.GraphOp.Pack)} with page - each page laid when it is first asked, going on from the one before in the graph as the step began with it, whatever was edited or synced since, and the last saying it is;"), prose, StringComparison.Ordinal);
        Assert.Contains(Prose.Words("graphPromptTokens 0 gives a step whose graph is map no pack, and so does a size that cannot hold a page's first and last lines."), prose, StringComparison.Ordinal);
        Assert.Contains(Prose.Words($"Pull, not push: a step whose graph is tools is pushed none of it - graph's {DssHarness.Core.Agents.Runtime.CodebaseGraphTool.NameOf(DssHarness.Core.Agents.Runtime.GraphOp.Pack)} gives its pages, from page 1, when asked - unless its graphPromptTokens says a size, which pushes page 1 at that size at the head of its first message"), prose, StringComparison.Ordinal);
        Assert.Contains(Prose.Words($"a step whose graph is map, which has no tool, is pushed page 1 at its graphPromptTokens, {WorkflowStep.DefaultGraphPromptTokens.ToString(CultureInfo.InvariantCulture)} where it says none."), prose, StringComparison.Ordinal);
        Assert.Contains(Prose.Words("A step whose graph is tools is pushed no map: no step with the tool was measured asking it for a page. Every launch of a step whose graph is map that begins a conversation of its own is given it as the <repository-map> part ahead of its context pack"), prose, StringComparison.Ordinal);
        Assert.Contains(Prose.Words("A step that starts from its changes is packed first from the declarations its work item changed itself, folded or not, and nothing its agent was handed - with where the lines of one its tree alone holds yet differ, and one taken out by its file - or, for a step of no item, from the declarations its tree changed against its base - an agent's where its worktree was made or last moved to, the main checkout's the run's start - each with where its lines differ"), prose, StringComparison.Ordinal);
        Assert.Contains(Prose.Words("A changed file that could not be compared - generated, or not read, as it was or as it is - and any other doubt of what an item changed, what an earlier release or a command run by hand took among them, is listed under"), prose, StringComparison.Ordinal);
        Assert.Contains(Prose.Words("then their impact walked the same way from them - their tests, carried whole, first, then their callers, overrides, implementations and dispatches, and derived types, as far as it goes - then from the task; where nothing changed, its first line says so and the task's seeds stand in."), prose, StringComparison.Ordinal);
        Assert.Contains(Prose.Words($"It is laid in pages of the step's graphPromptTokens, or of {DssHarness.Core.Codebase.CodebaseContextPack.DefaultTokens} estimated tokens - bytes over {DssHarness.Core.Codebase.EstimatedTokens.BytesPerToken} - where it says none, or 0 on a step with the tool, best first"), prose, StringComparison.Ordinal);
        Assert.Contains(Prose.Words($"is listed under '{DssHarness.Core.Codebase.CodebaseContextPack.NotCompared}' with why, and nothing in it is said unchanged."), prose, StringComparison.Ordinal);
        Assert.Contains(Prose.Words($"and, where its step pushes its pack, the nodes of its own pack the conversation was not given, every one, told in pages of the step's pack's size, page 1 in the message and each later page by graph's {DssHarness.Core.Agents.Runtime.CodebaseGraphTool.NameOf(DssHarness.Core.Agents.Runtime.GraphOp.Changes)} with page"), prose, StringComparison.Ordinal);
        Assert.Contains(Prose.Words("a tie broken by how near the step's own work each is - its context pack or a working set it was given, a file it writes, a file its agent changed, a path or a name its prompt holds - then by id"), prose, StringComparison.Ordinal);
        Assert.Contains(Prose.Words($"each node it {string.Join(", ", DssHarness.Core.Codebase.WorkingSetUses.All.SkipLast(1))} or {DssHarness.Core.Codebase.WorkingSetUses.All[^1]}, with its handle, file, lines and hash at the step's end, every one however many,"), prose, StringComparison.Ordinal);
        Assert.Contains(Prose.Words("A reason step's pack is to be given the working sets of the step it goes on with (resume), of each step it depends on directly, a group by each reason step in it, and of its own earlier visits of the same work item, newest first"), prose, StringComparison.Ordinal);
        Assert.Contains(Prose.Words("edited first, then by how often each was touched; a node the view no longer holds kept by its id, marked gone"), prose, StringComparison.Ordinal);
        Assert.Contains(Prose.Words("by where its new text stands once there - every place, with replace_all - else by the lines it names"), prose, StringComparison.Ordinal);
        Assert.Contains(Prose.Words("a deletion writes no lines, and is counted with the writes placed nowhere, as a whole file's write is where the file does not read as the step left it."), prose, StringComparison.Ordinal);
        Assert.Contains(Prose.Words("body and edit reach a file only inside the tree, each link resolved, never through a link out of it."), prose, StringComparison.Ordinal);
        Assert.Contains(Prose.Words($"{DssHarness.Core.Agents.Runtime.CodebaseGraphTool.NameOf(DssHarness.Core.Agents.Runtime.GraphOp.Sites)} - every place that decides data - a symbol as node takes one, its handle, its id, a path:line or a name, the node a handle, an id or a path:line names asked of alone and searched for by its name as a source writes it, never read as a key path, a name written with its scopes searched for by its last part, as code writes it - this[ of Canvas.this[], an operator's name spaced or not (operator+ or operator + of operator+), each word of it whole and parted from the next where the name parts them (operator unsigned int, never operator unsignedint), a setter's without its = (current of current=), Dart's unnamed constructor by its type's name and a parenthesis or its own name (Cart( or Cart.new of Cart.new, never new alone) where the node is Dart's or, with no node, Dart reads the file searched, and a member named new of any other language by new whole too, beside Cart.new and Cart::new; a key path, dotted - a key whose own name holds a dot or a bracket quoted in brackets, in double or single quotes, Logging.LogLevel[\"Microsoft.AspNetCore\"] or Logging.LogLevel['Microsoft.AspNetCore'], or with its names' own dots as they are, Logging.LogLevel.Microsoft.AspNetCore, which asks of every key it may mean - or as .NET's configuration writes one (Payments:TimeoutSeconds, Payments__TimeoutSeconds, Logging:LogLevel:Microsoft.AspNetCore), asked of every key that names it in any spelling - one whose own name spells it, an environment variable's, among them - searched for by its last key, as data writes it, and by the path of every key it names as an environment variable writes one, however many - a name spelt so read as a key path where it names a key, where only the path it spells finds its definers, code's members, none a key (Secret of JwtSettings:Secret, as the options pattern binds a section), or where nothing names it, and as the name code declares where a definer, none of them a key, is found by it as it is written - by its name, its qualified name or with some of its scopes (RETRY__LIMIT of Retry.RETRY__LIMIT, __validate of Foo.__validate); a diagnostic id; a rule's selector as a rule writes it (.btn, #main, .card__title), never a key path, asked by its name as a class list writes it too; or a quoted literal, asked by its value alone:"), prose, StringComparison.Ordinal);
        Assert.Contains(Prose.Words("a text search of what the graph does not answer of it, each file read as its language compares names - SQL's in any case, a literal as it is written -: the files the view does not hold, those it holds in a state no implementation of a language read them in - listed only, for no extractor reads their language, unreadable, ambiguous - those whose extract it no longer holds, those it is unsure of, those it outlines, whose values and text no literal of it holds, those whose nodes make a reference of the data's name it bound to nothing of that name, and, for a quoted literal, every file;"), prose, StringComparison.Ordinal);
        Assert.Contains(Prose.Words("what defines it, holds it as a key, calls it, uses it, makes it, names it by its kind - a type mention, an isinstance, an instanceof, a catch - inherits it or mixes it in, implements it or answers it for a type, overrides it or is overridden by it"), prose, StringComparison.Ordinal);
        Assert.Contains(Prose.Words("the places by file, each declaration once by its name and its lines with every way it decides, an edge's other than exact with how sure it is, and the lines a literal or a text hit stands on;"), prose, StringComparison.Ordinal);
        Assert.Contains(Prose.Words("a name nothing declares that is written after another is searched for by the lines that hold both, and the lines that hold its last name alone are counted"), prose, StringComparison.Ordinal);
        Assert.Contains(Prose.Words("every place held to the step's reads, those they do not reach counted;"), prose, StringComparison.Ordinal);
        Assert.Contains(Prose.Words("with the coverage lines that end every such answer - how many files of each kind of what the graph does not answer were searched once they were read, with their hits, the forms a selector and a key path were searched in - and one line that names what the languages of its files do not see, 'help codebase-graph-languages' saying each in full;"), prose, StringComparison.Ordinal);
        Assert.Contains(Prose.Words("--body <symbol>... or --sites <data>, any of them with --page <n>"), prose, StringComparison.Ordinal);
    }

    /// <summary>
    /// The codebase-graph topic says what view an agent that only reads is served: its own tree's, never the base's - the
    /// tree at the main checkout's HEAD or the commit its step names, synced once the step's start brought it there, or as
    /// the attempt an answer goes on with left it - so
    /// what its reads are told of a file, their narrowing and its working set are of the tree it reads.
    /// </summary>
    [Fact]
    public void TheCodebaseGraphTopic_SaysAReader_IsServedItsOwnTreesView()
    {
        var prose = Prose.Words(HelpText.Of("codebase-graph").StandardOutput);

        Assert.Contains(
            Prose.Words(
                "An agent that only reads is served the view of its own tree too, never the base's: its tree holds what the main checkout committed - or the commit its step "
                + "names (commit, 'help workflows') - and not the main checkout's uncommitted changes, so its reason step's view is synced, by a whole listing held against the "
                + "base, once the step's start brought the tree there - or, for an attempt an answer goes on with, found it as that attempt left it, what it wrote there "
                + "among it - and served - the declarations its reads are given, their narrowing and its working set all of the tree it "
                + "reads; a read of the main checkout beside it is of no file the view holds."),
            prose,
            StringComparison.Ordinal);
        Assert.DoesNotContain("is served the base", prose, StringComparison.Ordinal);
    }

    /// <summary>
    /// The topic says what the keys' join links a key to - only the member of the type its reader binds the document to that
    /// its path comes to, never a member or a literal by its name alone - and that a reader binding none of what it reads
    /// is a doubt at that code, each confidence read from the code, so a later wording change is held.
    /// </summary>
    [Fact]
    public void TheCodebaseGraphTopic_SaysWhatTheKeysJoinBinds_AndThatAnUnboundReaderIsADoubt()
    {
        var prose = Prose.Words(HelpText.Of("codebase-graph").StandardOutput);

        Assert.Contains(
            Prose.Words(
                "The keys' join gives a key of a document its reader binds to a type - the type argument of a generic deserialize "
                + "call (JsonSerializer.Deserialize<T>, YAML's Deserialize<T>, a configuration's Get<T>) given what the code reads in the "
                + "same member, below the section a GetSection names - a uses edge from the member of that type its path comes to"),
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            Prose.Words(
                "codebaseGraph.keyNaming applies to bound documents only, and no member of any other type is joined to a key by its name. "
                + $"A reader that binds none of what it reads gives a uses of {DssHarness.Core.Codebase.CodeConfidences.Doubted} to the document's "
                + "keys: a doubt at that code and no link, by which no test is chosen."),
            prose,
            StringComparison.Ordinal);
        Assert.DoesNotContain("holding a string literal of its last segment", prose, StringComparison.Ordinal);
    }

    /// <summary>
    /// The topic says which schema of the graph's manifest this build reads, named from the code, and that one of an older schema, which every release
    /// through 0.7.2 wrote, does not read, the graph built again whole.
    /// </summary>
    [Fact]
    public void TheCodebaseGraphTopic_SaysWhichSchemaOfTheManifestItReads_AndThatAnOlderOneIsBuiltAgainWhole()
    {
        var prose = Prose.Words(HelpText.Of("codebase-graph").StandardOutput);
        var older = (DssHarness.Core.Codebase.CodeGraphManifest.CurrentSchema - 1).ToString(CultureInfo.InvariantCulture);

        Assert.Contains(
            Prose.Words(
                "a manifest that does not read is built again whole, and never guessed at - this build reads schema "
                + $"{DssHarness.Core.FileSystem.SchemaAlone.Reads(DssHarness.Core.Codebase.CodeGraphManifest.ReadSchemas())}; "
                + $"one of schema 1 to {older} - every release through 0.7.2 wrote one - does not read, and the graph "
                + "is built again whole, every file read again - and a graph linked by another build's linker"),
            prose,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The codebase-graph topic says a lambda, a local function and a method named as a value are reached from the member that
    /// writes or names them, that what is done with the value is not followed, and that a construction is of the constructor
    /// the compiler binds it to.
    /// </summary>
    [Fact]
    public void TheCodebaseGraphTopic_SaysAFunctionNamedAsAValueBelongsToTheMemberThatWritesIt()
    {
        var prose = Prose.Words(HelpText.Of("codebase-graph").StandardOutput);

        Assert.Contains(
            Prose.Words(
                "Each lambda and each local function is a node of its own, reached from the member that writes it, and a method named as a "
                + "value is a link to it from the member that names it: where a delegate goes and what invokes it is not followed. "
                + "A handler an event's or a delegate's -= takes out is no link of what it runs. "
                + "A deconstruction - var (a, b) = x, a positional pattern - calls x's Deconstruct: a written one, or the one the compiler "
                + "makes of a positional record, which reads each positional property. "
                + "A construction is a link to the constructor the compiler binds it to, said or not in the code, and one that names its "
                + "type alone - as a declaration's type - makes no value of it."),
            prose,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The codebase-graph topic says what shows each language's project is ready, as its registration says it of each language
    /// whose resolver has a preparation, where its restore takes its packages from - and that where the folder it would take
    /// them from alone cannot be told nothing runs, its doubt in the words the preparation says it in - and that what a
    /// resolver cannot bind is bound to nothing with why and asked again.
    /// </summary>
    [Fact]
    public void TheCodebaseGraphTopic_SaysWhenAProjectIsReady_AsTheRegistrationSaysItOfEachLanguageThatPrepares()
    {
        var prose = Prose.Words(HelpText.Of("codebase-graph").StandardOutput);
        var harness = new HarnessFactory();
        var resolvers = DssHarness.Core.Codebase.CodeGraphResolvers.OfThisBuild(harness.ProcessRunner, harness.FileSystem, harness.OrchestrationStore, TestHost.System);

        Assert.Equal(
            DssHarness.Core.Codebase.CodeGraphResolvers.ReadyWhenOfThisBuild.Select(ready => ready.Language),
            resolvers.All.Where(resolver => resolver.Preparation is not null).Select(resolver => resolver.Language));
        Assert.Contains(
            Prose.Words(
                "a project its toolchain must prepare first and is not ready (csharp: ready once "
                + DssHarness.Core.Codebase.Languages.CSharpPreparation.Ready
                + ") prepared by the toolchain's own command, from the repository's own sources where it names them and from the "
                + "machine's own packages alone, offline, where it names none - where the folder it would take them from alone cannot be "
                + "told, nothing is run, and its doubt is \"'<command>' in '<folder>' was not run: <why>\" - (C#: its build's restore; "
                + "its design-time builds then "
                + "make nothing in the tree that MSBuild's and the SDK's targets make - their intermediate files, the sources they "
                + "write among them, their output folder and their documentation file's folder below the graph's own place, the "
                + "restore's outputs read where it put them; a target or a folder to make of a project's own, and a property its "
                + "build tool's response files set, make what they name, as in its build), and one that fails to a mark "
                + "naming the command and its error - and, where it ran without the secret-shaped names this tool keeps from what it "
                + "starts, those names alone, which a feed's credentials may be read from, and that where its failure is one of those the "
                + "project's own build, run with them, may prepare it - a file its resolver gives "
                + "no binding of, one whose binding is refused, and each "
                + "of a resolver that fails bound to nothing with why, asked again at the next sync, never linked by a name:"),
            prose,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The codebase-graph topic says a reference to a project of the repository is bound to the very build of it that writes
    /// the file referenced - never another framework's, never the file's old bytes - and in error naming the project where
    /// that build does not compile, and that a file bound in part - beside a build that binds it, one not compiled, or one
    /// compiled without what its generators write - is a doubt, said in an answer about a node.
    /// </summary>
    [Fact]
    public void TheCodebaseGraphTopic_SaysAProjectReferenceIsTheBuildThatWritesItsFile_AndAFileBoundInPartIsADoubt()
    {
        var prose = Prose.Words(HelpText.Of("codebase-graph").StandardOutput);

        Assert.Contains(
            Prose.Words(
                "a reference to a project of the repository - marked with the project by its build, or naming by its path alone a "
                + "file a build of the repository writes or copies (a HintPath) - bound to the very build of it that writes the file referenced - "
                + "never another target framework's, never that file's old bytes as code outside, and in error, naming the project and why, "
                + "where that build does not compile, or where a project whose build cannot be "
                + "read may write a file no build is told to (none a package or the framework gives) -,"),
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            Prose.Words("(affected-tests says a file bound to nothing or in part - beside a build that binds it, one not compiled: a target framework's build that does not compile, or that its build tool gives no command line or item types of; a build compiled without what its generators write; one making items of a type whose name its build tool does not tell; one read without what its build tool refuses in its response files, where a build of it stops; or one that depends on what is at a path the tool cannot watch that the repository can change, or that points below its root - what decides what its evaluation imports, what a list's Exists finds -, on what a call answers that no state the tool keeps tells, or on what a run of its build tool did not tell this sync (each path it looks at made of each property as it held where its property pass looks, never as a target of its build sets it after, and each path a list's Exists asks of its own items - each item it held, each a Remove after names, made of what that pass left - watched by what is there; what the toolset's own files look at, built on its own folders, its version covers, and the SDKs installed beside it - the folders of the sdk folder of the dotnet root its build tool tells, listed without a run of it, an SDK coming or going there listing each project again, a root it does not tell or a folder that cannot be listed listing it again at the next sync -, and what the evaluation reads that no file set before - an environment variable, one a property function gets, in a target too, what the registry holds - by its value, none apart from an empty one; what the machine answers - its platform, its culture, where an SDK is installed - by what the build tool answers of the whole value it is asked in, each property it reads as it held where the call is made, one that throws by what the build tool says of it, once a sync, each call on its own, and where a member made of the culture is called - a string's casing or comparing, a number's reading - by the culture's name, so asked; a value of the registry that cannot be read, a time of an item's path and an Exists of what a list's functions made never kept, each said as a path the tool cannot watch; a call whose answer no state the tool keeps tells, a time's, and a call of the machine made of items never kept, said as such a call; a call of the machine the build tool does not answer, and what a property held where the property pass looks or calls that the build tool does not tell, never kept, said as what that run did not tell; what the build tool's response files give the evaluation - each run the graph starts, its restore too, reading none itself, given each global property, toolset and interactive switch they set and a graph build as its property, its restore each but the graph build and each restore property they set, no other switch of them, and each property of its own after them, its restore's as a restore property too, so whichever it restores by takes them - by what they give, and what the build tool refuses there, a switch it does not know among them, never kept, naming it; a listing never kept, for any reason, asked again at the next sync, whatever moved) -, a reference in error,"),
            prose,
            StringComparison.Ordinal);
        Assert.Contains(Prose.Words("with why: that no build binds its file, or that one of its builds does not, and each place"), prose, StringComparison.Ordinal);
    }

    /// <summary>
    /// The codebase-graph topic says reflection is a mark in the declaration its call is part of and no link, which call finds
    /// by reflection's model of the members the compiler binds, never a name, and that what the call names by <c>typeof</c>, a type
    /// argument or <c>nameof</c> is a link as any other.
    /// </summary>
    [Fact]
    public void TheCodebaseGraphTopic_SaysReflectionIsAMark_ByItsModelOfTheMembersTheCompilerBinds()
    {
        var prose = Prose.Words(HelpText.Of("codebase-graph").StandardOutput);

        // What reflection's model says, its members written out where the help names them, never a placeholder of its own text.
        Assert.Contains(
            Prose.Words(
                "Reflection is a mark, in the declaration its call is part of though a lambda begins on its line: the call is linked to "
                + "the member the compiler binds it to, and what it finds as it runs is no link; which call finds or makes declarations is "
                + $"what reflection's model says of that member, never a name the code writes: {DssHarness.Core.Codebase.Languages.CSharpLibraries.ReflectionSaid} - none"),
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            Prose.Words(
                "each assembly given to code outside the repository, which may look through its types; and each call of a library's scanner, "
                + $"as its model says it by the members the compiler binds - {DssHarness.Core.Codebase.Languages.CSharpLibraries.ScannersSaid}. "
                + "A type named by typeof, a type argument or nameof is a link to it wherever it is written"),
            prose,
            StringComparison.Ordinal);
        Assert.DoesNotContain("{SaidOf(", prose, StringComparison.Ordinal);
        Assert.Contains("Assembly.GetTypes, Assembly.GetExportedTypes", prose, StringComparison.Ordinal);
        Assert.Contains("ActivatorUtilities.GetServiceOrCreateInstance", prose, StringComparison.Ordinal);
        Assert.Contains("FluentValidation's ServiceCollectionExtensions.AddValidatorsFromAssemblyContaining", prose, StringComparison.Ordinal);
    }

    /// <summary>
    /// Each library's scanner is said by its members, a list of its own ended by and, each library's clause after a semicolon, so
    /// no list's commas run into another's.
    /// </summary>
    [Fact]
    public void TheScannersRegistrations_AreSaidEachListEndedByItsWord()
        => Assert.Equal(
            "FluentValidation's ServiceCollectionExtensions.AddValidatorsFromAssemblyContaining, ServiceCollectionExtensions.AddValidatorsFromAssembly "
                + "and ServiceCollectionExtensions.AddValidatorsFromAssemblies; MediatR's "
                + "MediatRServiceConfiguration.RegisterServicesFromAssemblyContaining, MediatRServiceConfiguration.RegisterServicesFromAssembly, "
                + "MediatRServiceConfiguration.RegisterServicesFromAssemblies and ServiceCollectionExtensions.AddMediatR; AutoMapper's ServiceCollectionExtensions.AddAutoMapper and IMapperConfigurationExpression.AddMaps; "
                + "Scrutor's IAssemblySelector.FromAssemblyOf, IAssemblySelector.FromAssembliesOf, IAssemblySelector.FromAssemblies, "
                + "IAssemblySelector.FromCallingAssembly, IAssemblySelector.FromExecutingAssembly, IAssemblySelector.FromEntryAssembly, "
                + "IAssemblySelector.FromApplicationDependencies, IAssemblySelector.FromAssemblyDependencies and IAssemblySelector.FromDependencyContext",
            DssHarness.Core.Codebase.Languages.CSharpLibraries.ScannersSaid);

    /// <summary>
    /// The codebase-graph-languages topic, under each of its names, says every implementation this build holds - its version, what
    /// it claims, what it reads and each limit it does not see under its short name, the name a sites answer gives a limit no file
    /// it read shows the sign of - each read from the code; and the codebase-graph topic points to it.
    /// </summary>
    [Fact]
    public void TheCodebaseGraphLanguagesTopic_SaysEveryImplementationAndEachLimitUnderItsName_FromTheCode()
    {
        var topic = HelpText.Of(DssHarness.Core.Output.HelpTopicNames.CodebaseGraphLanguages).StandardOutput;
        var prose = Prose.Words(topic);

        Assert.Equal(topic, HelpText.Of("graph-languages").StandardOutput);

        foreach (var extractor in DssHarness.Core.Codebase.CodeGraphExtractors.OfThisBuild.All)
        {
            Assert.Contains($"{extractor.Language} (version {extractor.Version.ToString(CultureInfo.InvariantCulture)};", topic, StringComparison.Ordinal);
            Assert.Contains(Prose.Words($"reads {extractor.Help.Reads}."), prose, StringComparison.Ordinal);
            Assert.All(extractor.Help.DoesNotSee, limit => Assert.Contains(Prose.Words($"{limit.Name}: does not see {limit.Says}."), prose, StringComparison.Ordinal));
        }

        Assert.Contains("listed (version 3; every file no other claims)", topic, StringComparison.Ordinal);
        Assert.Contains("markdown (version 4; .md)", topic, StringComparison.Ordinal);
        Assert.Contains("    fenced-headings: does not see a heading inside a fenced block, which is code.", topic, StringComparison.Ordinal);
        Assert.Contains(HelpTopics.Described, described => described.Name == DssHarness.Core.Output.HelpTopicNames.CodebaseGraphLanguages);
        Assert.Contains(Prose.Words("Each implementation this build holds - its language, its version and what it claims, what it reads, and each limit it does not see under its short name - is said by 'help codebase-graph-languages'."), Prose.Words(HelpText.Of("codebase-graph").StandardOutput), StringComparison.Ordinal);
    }

    /// <summary>
    /// The check every pipeline runs of a package it built (<c>.github/actions/verify-tool-package</c>) lists the graph's
    /// languages through the installed tool and requires the C# language - an assembly of its own beside the core, which a
    /// package could lose and still run every other command, its codebase graph refused naming the part
    /// (<see cref="DssHarness.Core.CoreParts.Unloaded"/>) - by a pattern the topic's line for it alone matches.
    /// </summary>
    [Fact]
    public void ThePackagesCheck_RequiresTheCSharpLanguage_ByTheLineTheTopicSaysItBy()
    {
        var action = File.ReadAllText(Path.Combine(Prose.RepositoryRoot(), ".github", "actions", "verify-tool-package", "action.yml"));
        var pattern = Regex.Match(action, "grep -qE '([^']+)' <<< \"\\$languages\"").Groups[1].Value;
        var lines = HelpText.Of("graph-languages").StandardOutput.Split('\n').Select(line => line.TrimEnd('\r'));
        var csharp = DssHarness.Core.Codebase.CodeGraphExtractors.OfThisBuild.All.Single(extractor => extractor.Language == DssHarness.Core.Codebase.Languages.CSharpExtractor.Name);

        Assert.Contains("languages=$(\"$tool\" help graph-languages)", action, StringComparison.Ordinal);
        Assert.Equal([$"  csharp (version {csharp.Version.ToString(CultureInfo.InvariantCulture)}; .cs)"], lines.Where(line => Regex.IsMatch(line, pattern)));
    }

    /// <summary>
    /// The same check starts the program the graph asks MSBuild through by the name the tool starts it by: a package without it binds every tree, slowly, and nothing else would show it.
    /// </summary>
    [Fact]
    public void ThePackagesCheck_StartsTheProgramMSBuildIsAskedThrough_ByItsName()
    {
        var action = File.ReadAllText(Path.Combine(Prose.RepositoryRoot(), ".github", "actions", "verify-tool-package", "action.yml"));
        var program = DssHarness.Core.Codebase.Languages.CSharpBuildTool.Program;

        Assert.Contains($"-name {Path.GetFileName(program)} -print -quit)", action, StringComparison.Ordinal);
        Assert.Contains("dotnet exec \"$program\" . < /dev/null", action, StringComparison.Ordinal);
        Assert.All(new[] { program, Path.ChangeExtension(program, ".runtimeconfig.json") }, file => Assert.True(File.Exists(file), file));
    }

    /// <summary>C#'s help says a handler an event's <c>+=</c> stores is named by the member that writes it, whatever raises the event.</summary>
    [Fact]
    public void CSharpsHelp_SaysAHandlerAnEventStoresIsNamedByTheMemberThatWritesIt()
        => Assert.Contains("a handler an event's += stores is named by the member that writes it;", Prose.Words(new DssHarness.Core.Codebase.Languages.CSharpExtractor().Help.Reads), StringComparison.Ordinal);

    /// <summary>
    /// The codebase-graph topic, under each of its names, says every key of codebaseGraph, the graph's files, the step's output,
    /// its failOn and its time limit, each read from the code; and the orchestrators topic lists the graph's files - both
    /// saying when the sync file gets a line: for each sync, and for each check that looked at a file the view keeps.
    /// </summary>
    [Fact]
    public void TheCodebaseGraphTopic_SaysEveryImplementationKeyAndFile_FromTheCode()
    {
        var topic = HelpText.Of("codebase-graph").StandardOutput;
        var prose = Prose.Words(topic);

        Assert.Equal(topic, HelpText.Of("graph").StandardOutput);
        Assert.Equal(topic, HelpText.Of("graphify-codebase").StandardOutput);
        Assert.All(WorkflowKeys.CodebaseGraph, key => Assert.Contains(key.Name, topic, StringComparison.Ordinal));
        Assert.Contains($"failOn: {WorkflowStepTypes.GraphIncomplete}, which fails it ({HarnessExit.CommandFailed.ToString(CultureInfo.InvariantCulture)})", prose, StringComparison.Ordinal);
        Assert.Contains("30 minutes where it says no timeoutMinutes", prose, StringComparison.Ordinal);
        Assert.Contains($"{HarnessLayout.OrchestratorsDirectoryName}/<run>/{OrchestratorLayout.GraphDirectoryName}/", prose, StringComparison.Ordinal);
        Assert.Contains(OrchestratorLayout.GraphManifestFileName, prose, StringComparison.Ordinal);
        Assert.Contains(Prose.Words($"{OrchestratorLayout.GraphJournalFileName}, the manifest's journal - a line for each sync by paths and each check that changed the manifest since"), prose, StringComparison.Ordinal);
        Assert.Contains(OrchestratorLayout.GraphSyncFileName, prose, StringComparison.Ordinal);
        Assert.Contains(
            Prose.Words($"{OrchestratorLayout.GraphSyncFileName}, a line for each sync, and for each check that looked at a file the view keeps,"),
            prose,
            StringComparison.Ordinal);
        var answers = System.Text.Json.Nodes.JsonNode.Parse(WorkflowStepTypes.Find("graphify-codebase")!.Output!)!["properties"]!.AsObject().Select(member => member.Key).ToList();
        Assert.Contains("seconds", answers);
        Assert.Contains($"A graphify-codebase step answers {string.Join(", ", answers)}:", prose, StringComparison.Ordinal);
        Assert.Contains($"one of every {DssHarness.Core.Codebase.CodebaseGraphService.ReadShare.ToString(CultureInfo.InvariantCulture)} of the machine's processors", prose, StringComparison.Ordinal);
        Assert.Contains($"first {DssHarness.Core.FileSystem.BinaryContent.Window.ToString("N0", CultureInfo.InvariantCulture)} bytes - git's own window", prose, StringComparison.Ordinal);
        Assert.Contains(Prose.Words($"{OrchestratorLayout.GraphViewsDirectoryName}/<agent>.json, an agent's view"), prose, StringComparison.Ordinal);
        Assert.Contains(
            Prose.Words($"{OrchestratorLayout.GraphSyncsDirectoryName}/<id>, one file for each process with a sync or an answer of the graph under way, named anew by that process and held under a machine-wide lock of its own while it has one"),
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            Prose.Words($"{OrchestratorLayout.GraphResolvedDirectoryName}/<view>/<language>/, what a language's resolver keeps of a view's tree, made again from the tree"),
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            Prose.Words($"{OrchestratorLayout.GraphExtractsUnreadDirectoryName}/<ab>/<name>, the mark of an extract a read found not to read and could not take out"),
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            Prose.Words("every answer - a read's, a check's, the view a sync leaves a tool - holds its process's file from its making until it is done, a read's from before its records are read, so no sweep takes out what it reads."),
            prose,
            StringComparison.Ordinal);
        Assert.Contains(Prose.Words("with in, its view is that agent's - the base for one that only reads - and its output's view names the one it synced"), prose, StringComparison.Ordinal);
        Assert.All(DssHarness.Core.Codebase.CodeEdgeKinds.Described, described => Assert.Contains(Prose.Words($"{described.Kind}, {described.Meaning}"), prose, StringComparison.Ordinal));
        Assert.Contains(Prose.Words("a file it could not read is tried again at every sync"), prose, StringComparison.Ordinal);
        Assert.Contains(Prose.Words($"{OrchestratorLayout.GraphLookupsDirectoryName}/<digest>.json, the graph's link - every node, every edge, each count and sign, by each name, word and file an ask looks its answer up by"), prose, StringComparison.Ordinal);
        Assert.Contains(Prose.Words("written by the sync that linked the graph, only over the manifest it was linked against, so it never lags the manifest nor lands over a newer one's"), prose, StringComparison.Ordinal);
        Assert.Contains(Prose.Words("What a file it could not read, or found ambiguous, holds is untold where an implementation the graph uses claims it, never taken for nothing: every ask of what changes affect names it, with why, and chooses no test by it unless it changed, when every test of the projects that build it runs; one only the fallback would list holds nothing the graph says."), prose, StringComparison.Ordinal);
        Assert.Contains(Prose.Words("One such file that may give settings - pytest's configuration, a pyproject.toml - gives what is untold, never none: each file of a kind it may give at its directory or below, which a run may take it for, is not read, its settings not known, until it reads, so what that holds is untold too; a file elsewhere is read with the configurations that read."), prose, StringComparison.Ordinal);
        Assert.Contains(HelpTopics.Described, described => described.Name == "codebase-graph");

        var layout = HelpText.Of("orchestrators").StandardOutput;

        foreach (var file in new[] { OrchestratorLayout.GraphManifestFileName, OrchestratorLayout.GraphJournalFileName, OrchestratorLayout.GraphLookupsDirectoryName, OrchestratorLayout.GraphExtractsDirectoryName, OrchestratorLayout.GraphSyncFileName })
        {
            Assert.Contains($"{OrchestratorLayout.GraphDirectoryName}/{file}", layout, StringComparison.Ordinal);
        }

        // The sync file's row says what this topic says of it: a failed sync owes the view, an agent's or the engine's own.
        Assert.Contains(
            Prose.Words("what a sync of a view that failed - after an agent's write, or one the engine made of its own - owes the view among them"),
            Prose.Words(layout),
            StringComparison.Ordinal);
        Assert.Contains(
            Prose.Words("a line for each sync of the graph, and for each check that looked at a file the view keeps -"),
            Prose.Words(layout),
            StringComparison.Ordinal);
    }
}
