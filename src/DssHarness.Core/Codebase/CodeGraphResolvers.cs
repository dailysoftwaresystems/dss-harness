using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.ExceptionServices;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Codebase;

/// <summary>
/// A language's resolver - the provider of the graph's bound model for that language: it binds the files of a tree its
/// language's projects compile, as the language's own toolchain binds them, into the model every reader of the graph reads
/// alone - each file's extract bound (<see cref="FileExtract.Bound"/>), each reference with what it was bound to
/// (<see cref="ExtractReference.Targets"/>, an id of the graph's or one outside it, <see cref="CodeGraphOutside"/>), where each
/// declaration begins (<see cref="ExtractNode.At"/>), the edges the binding says between declarations
/// (<see cref="FileExtract.Edges"/>) and its doubts, with why. Nothing that reads the model names a language: adding one is
/// a resolver and its entries - its preparation (<see cref="Preparation"/>) among them - and its registration
/// (<see cref="ICodeGraphResolverRegistration"/>), which one scan of the core finds, so nothing outside the language's own
/// folder names it.
/// </summary>
public interface ICodeGraphResolver
{
    /// <summary>
    /// What it is named by - its records' folder, its tags and what is said of it: the first of the languages it binds
    /// (<see cref="Languages"/>), the name of the implementation that reads its files (<see cref="ICodeGraphExtractor.Language"/>).
    /// </summary>
    string Language { get; }

    /// <summary>
    /// Every language whose files it binds, each once, its own (<see cref="Language"/>) first: one toolchain may compile files
    /// several implementations read - TypeScript's its own, JavaScript's and a component's - bound together, in one judgement and
    /// one bind, each file under its own language. No language is bound by two resolvers (<see cref="CodeGraphResolvers"/>).
    /// </summary>
    IReadOnlyList<string> Languages => [Language];

    /// <summary>
    /// What its projects need done before it can read them, run by the graph's service through the resolver's preparation
    /// (<see cref="ResolverPreparation"/>) for each project it reads again (<see cref="CodeGraphJudgement.Projects"/>); null
    /// where nothing is.
    /// </summary>
    IResolverPreparationEntry? Preparation { get; }

    /// <summary>
    /// Each file of a project of its language among the tree's with the generators its build runs that no table of its own
    /// names (<see cref="CodeGraphFile.Generators"/>), told by what each declares; every other file as it is given - each given
    /// otherwise than handed in the answer's <see cref="CodeGraphGenerated.Given"/>. Told per change from what its last telling
    /// of the tree answered (<see cref="CodeGraphGenerating.Told"/>), which keeps what it was made from: a project again where a
    /// file of the tree that tells it changed, or where what its build reads outside the tree moved since that telling - of
    /// which the resolver's own records are the one owner, whoever moved them and whatever telling came between and was not
    /// kept - so none is read again at every link; every project where none is handed, or where the one handed cannot be
    /// followed, which it says (<see cref="CodeGraphGenerating.ToldWhole"/>). The telling handed is one this very resolver made
    /// of the same place, with nothing dropped of that place by the service since (<see cref="Dropped"/>); one that lets go of
    /// what it keeps of a place by itself is the one to hold that its telling was made before. The service asks each
    /// resolver, in turn, before every link (<see cref="CodebaseGraphService"/>): one whose builds run none gives none
    /// (<see cref="CodeGraphGenerated.None"/>). One that fails stops no link: each project of its language
    /// (<see cref="IsProjectFile"/>) is said to run what could not be told (<see cref="CodeGraphResolvers.GeneratingAsync"/>).
    /// </summary>
    /// <param name="request">The tree's files, what changed of them, and what its last telling answered.</param>
    /// <param name="cancellationToken">Stops its toolchain.</param>
    Task<CodeGraphGenerated> GeneratingAsync(CodeGraphGenerating request, CancellationToken cancellationToken = default) => Task.FromResult(CodeGraphGenerated.None);

    /// <summary>
    /// Whether <paramref name="file"/> is a project of its language, whose build may run generators: each that
    /// <see cref="GeneratingAsync"/> tells, and each said untold where that fails. None of one whose builds run none.
    /// </summary>
    /// <param name="file">A file of the tree.</param>
    bool IsProjectFile(CodeGraphFile file) => false;

    /// <summary>
    /// Whether it answers each file it is asked to bind with an extract it reads of the file's text itself, bound or not, and never of the one the
    /// graph holds: a sync then leaves the file's own reading to it, and makes one only where it is asked for, or the resolver gave none.
    /// </summary>
    bool ReadsEach => false;

    /// <summary>
    /// Whether what <paramref name="file"/> holds may say which generators a project runs, so <see cref="GeneratingAsync"/> may tell otherwise where it came, went or changed: a tree that
    /// differs from another by none that does runs what that one does. No file may of a resolver that tells no generators (<see cref="GeneratingAsync"/>, whose own answer is
    /// none), so a language that has none makes no file of the tree one a telling reads; one that tells any says here which files it tells them from.
    /// </summary>
    /// <param name="file">A file of the tree, as it is or was.</param>
    bool TellsOfGenerators(CodeGraphFile file) => false;

    /// <summary>
    /// How the name of each project's file of its language ends (<see cref="IsProjectFile"/>), in any case: a tree that holds one
    /// has projects it tells the generators of, though no file of its language (<see cref="CodeGraphResolvers.MovedAsync"/>). Null
    /// of a language whose projects are no file of the tree's, or whose builds run no generator.
    /// </summary>
    string? ProjectEnding => null;

    /// <summary>
    /// What it judges of <paramref name="tree"/>, the one thing the service asks of it before it binds, once a sync
    /// (<see cref="ResolverPreparation.JudgedAsync"/>): the projects of the tree it reads of its toolchain again, by their paths from
    /// the tree's root (<see cref="CodeGraphJudgement.Projects"/>) - what the service prepares (<see cref="Preparation"/>)
    /// before it binds, each once a sync, and hands it what that ran (<see cref="CodeGraphResolveRequest.Prepared"/>), and
    /// is asked again under the bind's hold, its command run again only where it is then not ready
    /// (<see cref="CodeGraphResolveRequest.JudgedAsync"/>) - whose being
    /// any is what it read moving where no file's entry shows it - a project prepared again, a toolchain changed, a reading
    /// that failed and is asked again - so the tree is bound again though no file of it changed
    /// (<see cref="CodeGraphJudgement.Moved"/>); with whatever it read to judge so, which its bind of the same sync takes
    /// (<see cref="CodeGraphResolveRequest.Judged"/>) rather than judging again - save where, once its bind holds the place it
    /// keeps what it asks at, another process's bind of that place came after the judgement, or the index it read stood for no
    /// tree of this build's (<c>CSharpJudgement.ReadOfNoTree</c>), where it judges the tree again then
    /// (<see cref="CodeGraphResolveRequest.JudgedAsync"/>) - its toolchain asked as it judges where what it
    /// read is told by what that answers, never by a file. What it kept of a tree stands for the tree it was kept of
    /// (<see cref="CodeGraphTree.DigestFor"/>): one that judges by records a bind of another tree kept - one that stopped before
    /// the graph's manifest named that tree, the change then put back exactly - says so (<see cref="CodeGraphJudgement.KeptOfAnother"/>),
    /// for the link that stands on this tree was not made from them. One that throws fails as a bind that throws does: each
    /// file of its language bound to nothing with what it said (<see cref="CodeGraphResolvers.MovedAsync"/>).
    /// </summary>
    /// <param name="tree">The tree.</param>
    /// <param name="cancellationToken">Stops its toolchain.</param>
    Task<CodeGraphJudgement> JudgeAsync(CodeGraphTree tree, CancellationToken cancellationToken = default);

    /// <summary>
    /// The bound extract of each file of the tree it is asked to bind - those of its language the graph links
    /// (<see cref="CodeGraphTree.Linked(string)"/>) that the change names (<see cref="CodeGraphResolveRequest.Changed"/>), every one
    /// where no change is told (null) - an empty change names none - and of each other whose binding's key moved: what it was bound from, which its tag holds
    /// (<see cref="CodeGraphIds.ExtractName"/>) - everything the binding read of the tree and of what is outside it, so a file
    /// whose entry holds the tag it would be given now keeps the binding the graph holds, given back or not. A file it does not
    /// answer that the change does not name keeps that binding; one the change names that it gives none of, or one whose
    /// extract is refused - not read with the compiler, or a reference of it bound to nothing the compiler said - the service
    /// binds to nothing with why (<see cref="CodeGraphResolvers.BindAsync"/>); a file the graph keeps out is never asked of it.
    /// <para>
    /// What it reads of a file the graph keeps out, and of what a build or a generator wrote, it answers of the project that
    /// compiles it: each project file whose own code it bound this time, by an extract of which only what that code reaches is
    /// read (<see cref="FileExtract.Built"/>) - none said is let go of - with the tag its binding is of, held by the project's
    /// entry beside the settings its reader read it with (<see cref="CodeGraphReadings.BuiltBy"/>).
    /// </para>
    /// </summary>
    /// <param name="request">The tree, its judgement this sync, and what its projects' preparation ran.</param>
    /// <param name="cancellationToken">Stops its toolchain.</param>
    Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BindAsync(CodeGraphResolveRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Whether it keeps nothing of <paramref name="tree"/>'s own, an agent's, which is bound as the tree it was made from is, file for file
    /// (<see cref="CodeGraphTree.MadeFrom"/>, <see cref="CodeGraphJudgement.LentWhole"/>): a version of it is bound once the tree itself is, by a bind told of no other tree.
    /// </summary>
    /// <param name="tree">The tree.</param>
    /// <param name="cancellationToken">Stops its toolchain.</param>
    Task<bool> LentAsync(CodeGraphTree tree, CancellationToken cancellationToken = default) => Task.FromResult(false);

    /// <summary>
    /// The build units each file of <paramref name="tree"/> is compiled into, by its path from the root - what its binding
    /// names a file's declarations under (C# names them assemblies) - as its last bind left the tree: what a comparison reads
    /// a side of a change under (<see cref="CodeFileInput.Units"/>), so the declarations it tells are named as the graph names
    /// them. A file the last bind bound is told by what the graph holds of it (<paramref name="held"/>) and the records that
    /// bind kept; one it never saw - added by the change - by the units whose project's own evaluation lists it, else by the
    /// projects whose folders hold it by the build's default globs. Where none of that tells them, they are untold, with why
    /// (<see cref="CodeGraphUnits.Untold"/>) - never guessed. Each told with the units whose declarations its code's names may
    /// be bound to, as those records say (<see cref="CodeGraphUnits.Sees"/>). Of a resolver whose binding names no declaration
    /// under a unit, every file is read alone, as its implementation reads it (<see cref="CodeGraphUnits.Alone"/>).
    /// </summary>
    /// <param name="tree">The tree as its last sync listed it, its place holding the records its last bind kept.</param>
    /// <param name="held">The extract the graph holds of a file now, by its path; null where it holds none.</param>
    /// <param name="changed">
    /// The files a side of the change compared holds, by their paths: a project among them is one of the tree's - whose folder
    /// holds what it compiles by default - though no sync read it.
    /// </param>
    /// <param name="cancellationToken">Stops its toolchain.</param>
    Task<Func<string, CodeGraphUnits>> UnitsOfAsync(CodeGraphTree tree, Func<string, FileExtract?> held, IReadOnlySet<string> changed, CancellationToken cancellationToken = default)
        => Task.FromResult<Func<string, CodeGraphUnits>>(_ => CodeGraphUnits.Alone);

    /// <summary>
    /// The bound extract of each file whose binding a version of some of the tree's files moves (<paramref name="version"/>): each
    /// file the version holds, each other one compiled with one of them, and each of a project that compiles against what they make
    /// another, whether or not the change touched it, bound as the build's own compilation
    /// binds it with those files' texts in place of the tree's - each project compiled as its last bind's records say it, a file
    /// the version holds none of left out of it and one it alone holds compiled by the projects whose units it is told
    /// (<see cref="UnitsOfAsync"/>), a file its generators wrote as that bind left it. Nothing is asked of the build tool, and
    /// nothing written: what a comparison's views are bound by, so a name of a side is bound by the compiler as the tree's is, never
    /// by its spelling. A resolver that cannot bind one as its toolchain would raises, saying why, as one that gives no binding of a version does, or gives each file it could not
    /// bound to nothing (<see cref="FileExtract.UnboundBy(ExtractLack)"/>), which is told alike: every test of
    /// the projects of those files, and of each built on one, then runs - never told as though nothing of the tree had named what a change took away.
    /// </summary>
    /// <param name="version">The version.</param>
    /// <param name="cancellationToken">Stops the compiler.</param>
    Task<IReadOnlyDictionary<string, FileExtract>> BindVersionAsync(CodeGraphVersion version, CancellationToken cancellationToken = default)
        => throw new CodeGraphLackingException($"nothing here binds {Language} files as they stood before a change");

    /// <summary>
    /// The folders below its place (<see cref="CodeGraphTree.Place"/>), by their names there, that what it starts writes: the only
    /// ones of the graph's a child of a tree that holds agents' work can write (<see cref="GraphToolchain"/>), so none is one its
    /// records are in, and what is read back of one is what a program of that tree wrote. A file for one child alone is made in
    /// <see cref="GraphToolchain.WrittenIn"/>'s folder, which each can write.
    /// </summary>
    IReadOnlyList<string> ChildrenWrite => [];

    /// <summary>
    /// What it lacks on this machine to bind the tree at <paramref name="root"/>, told by looking at the machine - nothing of the
    /// tree's started or read by a tool of it, though a program of the machine's own, at its fixed place, may be asked where one is installed, and a library found be loaded in a child of this tool: a tool that is nowhere, by the project it is missing for where each project has its own. What
    /// <c>init</c> says before anything is spent; what a sync finds, a tool that is there and fails among it, its bind says of
    /// each file (<see cref="FileExtract.Lack"/>). None of a resolver that needs no tool, or lacks none.
    /// </summary>
    /// <param name="root">The tree's root, absolute.</param>
    /// <param name="files">Each file of the tree, relative to it with forward separators.</param>
    /// <param name="cancellationToken">Stops the look.</param>
    Task<IReadOnlyList<ExtractLack>> LackingAsync(string root, IReadOnlyList<string> files, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<ExtractLack>>([]);

    /// <summary>
    /// The languages whose files a tree's own toolchain reads, by the implementations its reading gives
    /// (<see cref="ReadingAsync"/>) in place of the tool's own - C# and Razor, read by the compiler of the SDK the tree's build
    /// runs. Empty where every file is read by the tool's own implementations.
    /// </summary>
    IReadOnlyList<string> Reads => [];

    /// <summary>
    /// What the files of the tree at <paramref name="root"/> of the languages it reads (<see cref="Reads"/>) are read with, and
    /// the using directive's names an implementation that reads names by its language reads them with
    /// (<see cref="ICodeGraphExtractor.NamesReadBy"/>), asked once a sync of a tree that holds such a file
    /// (<see cref="CodeGraphReadings"/>); null where the tool's own implementations read them. One that cannot be had is a
    /// reading untold, with why (<see cref="CodeGraphReading.UntoldFor"/>): those files are read by nothing.
    /// </summary>
    /// <param name="root">The tree's root, where its toolchain is asked.</param>
    /// <param name="cancellationToken">Stops its toolchain.</param>
    Task<CodeGraphReading?> ReadingAsync(string root, CancellationToken cancellationToken = default) => Task.FromResult<CodeGraphReading?>(null);

    /// <summary>
    /// The languages whose files' character set the builds of a tree say (<see cref="CharsetOf"/>); empty where nothing it asks says one.
    /// </summary>
    IReadOnlyList<string> SaysCharsetsOf => [];

    /// <summary>
    /// What the builds of the tree at <paramref name="root"/> say of the character set of its files, asked where a file of <see cref="SaysCharsetsOf"/> is neither UTF-8 nor UTF-16 by its mark, or was read by what it
    /// said before, and never of another tree; at most once a sync. What it keeps of the builds' answer it answers by while they stand as they did.
    /// </summary>
    /// <param name="root">The tree's root.</param>
    /// <param name="main">The main checkout's root, whose builds may say it while the tree has none of its own (<see cref="CodeGraphTree.Main"/>); null where the tree is it.</param>
    /// <param name="place">Where it keeps what it asks of the tree (<see cref="CodeGraphTree.Place"/>).</param>
    /// <param name="isKept">Whether what the builds answer is kept there: not by one who asks beside the tree's syncs, holding none of its records.</param>
    /// <returns>One set, or why none is told; null where nothing it asks says one.</returns>
    CharacterSet? CharsetOf(string root, string? main, string place, bool isKept) => null;

    /// <summary>
    /// Forgets all it holds in memory of the tree at <paramref name="place"/> (<see cref="CodeGraphTree.Place"/>), whose records
    /// the service takes out - a view dropped (<see cref="ICodebaseGraphService.DropViewAsync"/>), or a graph a person asks to be made again whole (<see cref="CodebaseGraphSync.Rebuild"/>), whose tree is bound again after - so what a resolver keeps
    /// grows with the trees the graph holds, never with the history of those it held. Told before the place's folder is
    /// taken out, and again where a drop that did not go through is tried again; nothing on disk is the resolver's to take out.
    /// </summary>
    /// <param name="place">The place of the tree dropped.</param>
    void Dropped(string place)
    {
    }
}

/// <summary>
/// The build units a file is compiled into, as its resolver tells them (<see cref="ICodeGraphResolver.UnitsOfAsync"/>): each unit its
/// binding names the file's declarations under - C# names them assemblies - in the order its last bind read them, with the
/// units it sees (<see cref="Told"/>); none where no build binds it, which is read alone, its declarations named by their
/// names (<see cref="Alone"/>); or untold, with why (<see cref="UntoldFor"/>). Made by those three alone, each holding the
/// contract's rules - untold names no unit and is never read; a file read alone names none and may be bound to any
/// (<see cref="Sees"/> null); a file told its units names each by a name once, and sees each of them, each once - so no
/// resolver can answer a value whose parts say two things.
/// </summary>
public sealed record CodeGraphUnits
{
    private CodeGraphUnits(IReadOnlyList<string> names, IReadOnlyList<string>? sees, string? untold)
    {
        Names = names;
        Sees = sees;
        Untold = untold;
    }

    /// <summary>A file no build binds: read alone, its declarations named by their names.</summary>
    public static CodeGraphUnits Alone { get; } = new([], null, null);

    /// <summary>Each unit, by its name, once; empty where the file is read alone or its units are untold.</summary>
    public IReadOnlyList<string> Names { get; }

    /// <summary>
    /// Why the units the file is compiled into are not known, where they are not: a side of a change that cannot be named as
    /// the graph names its file is not compared (<see cref="CodeComparedFile.Uncompared"/>), so what it changed is in doubt.
    /// Null where they are known.
    /// </summary>
    public string? Untold { get; }

    /// <summary>
    /// The units whose declarations the names the file's code writes may be bound to, as the binding its units are named by
    /// says (<see cref="FileExtract.Sees"/>): each of <see cref="Names"/> and each unit a build of one of them references -
    /// C#'s assemblies of the projects its builds reference - so a side of a change read by its text alone links as its
    /// compiler binds it, never to a declaration of an assembly it cannot see. Null where any may be: a file read alone, one
    /// whose units are untold, and one whose units' builds the last bind's records do not tell all of.
    /// </summary>
    public IReadOnlyList<string>? Sees { get; }

    /// <summary>
    /// The whole name of the type the file is compiled into, where its language's text does not say it and the binding does - a
    /// Razor file's, whose class its project names by its folder: what a side of a change is read under too
    /// (<see cref="CodeFileInput.Type"/>), so its declarations are named as the graph names them. Null where the text says it, or
    /// nothing does.
    /// </summary>
    public string? Type { get; init; }

    /// <summary>What a reading under these units is of, a line each: the units, and the type the file is compiled into where that is told.</summary>
    internal IReadOnlyList<string> Lines => Type is { } type ? [.. Names, $"type {type}"] : Names;

    /// <summary>The units of a file not known, with <paramref name="why"/>: it names none, and what it may be bound to is not said (<see cref="Sees"/> null).</summary>
    /// <param name="why">Why they are not known.</param>
    public static CodeGraphUnits UntoldFor(string why)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(why);
        return new([], null, why);
    }

    /// <summary>
    /// The units <paramref name="names"/> a file is compiled into, seeing <paramref name="sees"/>: refused where it names no
    /// unit - a file no build binds is read <see cref="Alone"/> - names one by a blank name or twice, sees one by a blank name
    /// or twice, or sees a set that leaves out one of its own, which a file's code always may name.
    /// </summary>
    /// <param name="names">Each unit, by its name, once, in the order its last bind read them.</param>
    /// <param name="sees">The units its code's names may be bound to, each once; null where any may be.</param>
    public static CodeGraphUnits Told(IReadOnlyList<string> names, IReadOnlyList<string>? sees)
    {
        ArgumentNullException.ThrowIfNull(names);

        if (names.Count == 0)
        {
            throw new ArgumentException("a file told its units names one at least; one no build binds is read alone", nameof(names));
        }

        _ = Once(names, "named", nameof(names));
        var seen = sees is null ? null : Once(sees, "seen", nameof(sees));

        foreach (var name in names)
        {
            if (seen is not null && !seen.Contains(name))
            {
                throw new ArgumentException($"the unit '{name}' is not among those its file sees, which hold each of its own", nameof(sees));
            }
        }

        return new([.. names], sees is null ? null : [.. sees], null);

        // Each unit of units, by its name - a blank one, or one twice, refused.
        static HashSet<string> Once(IReadOnlyList<string> units, string what, string parameter)
        {
            var once = new HashSet<string>(StringComparer.Ordinal);

            foreach (var unit in units)
            {
                if (string.IsNullOrWhiteSpace(unit))
                {
                    throw new ArgumentException($"a unit is {what} by a blank name", parameter);
                }

                if (!once.Add(unit))
                {
                    throw new ArgumentException($"the unit '{unit}' is {what} twice", parameter);
                }
            }

            return once;
        }
    }
}

/// <summary>
/// What a resolver throws, judging or binding, where it lacks what every project of its language needs - its tool is nowhere, or
/// cannot be isolated: each file of its language is bound to nothing with its message, which says what is missing and what a
/// person does about it, as a sentence with no full stop. What one project alone lacks is that project's files' to say
/// (<see cref="CodeGraphResolvers.Lacking"/>).
/// </summary>
/// <param name="why">What is missing, and what to do about it.</param>
public sealed class CodeGraphLackingException(string why) : Exception(why);

/// <summary>
/// The registration of a language's resolver (<see cref="ICodeGraphResolver"/>), made with no argument: what help says of it,
/// which has no container to ask, and how its resolver is made of what the core gives every resolver. One is registered by
/// being written - the one scan of the core finds every one (<see cref="CoreImplementations{T}"/>) - so the registry
/// (<see cref="CodeGraphResolvers.OfThisBuild"/>), the service and help name no language.
/// </summary>
public interface ICodeGraphResolverRegistration
{
    /// <summary>What its resolver is named by (<see cref="ICodeGraphResolver.Language"/>).</summary>
    string Language { get; }

    /// <summary>Every language whose files its resolver binds (<see cref="ICodeGraphResolver.Languages"/>), as help names them, which has no resolver to ask.</summary>
    IReadOnlyList<string> Languages => [Language];

    /// <summary>
    /// What shows a project of its language is ready for its resolver's preparation (<see cref="ICodeGraphResolver.Preparation"/>),
    /// as help says it, the one place it is said; null where its resolver has none.
    /// </summary>
    string? ReadyWhen { get; }

    /// <summary>What help says its binding reads beyond what a file's extract holds: what the models of what its compiler binds say.</summary>
    string Help { get; }

    /// <summary>Its resolver, made of what the core gives every resolver.</summary>
    /// <param name="runner">Starts its toolchain.</param>
    /// <param name="fileSystem">Reads the trees' files and the toolchain's.</param>
    /// <param name="store">Reads and writes what it keeps of a project.</param>
    /// <param name="system">The system this machine is, which its toolchain runs on, as the platform seam says it.</param>
    ICodeGraphResolver Make(IProcessRunner runner, IFileSystem fileSystem, OrchestrationStore store, PlatformId system);

    /// <summary>Its resolver, given besides what lets its heavy work run: <see cref="Make(IProcessRunner, IFileSystem, OrchestrationStore, PlatformId)"/>'s where it has none.</summary>
    /// <param name="runner">Starts its toolchain.</param>
    /// <param name="fileSystem">Reads the trees' files and the toolchain's.</param>
    /// <param name="store">Reads and writes what it keeps of a project.</param>
    /// <param name="system">The system this machine is.</param>
    /// <param name="heavy">Lets its heavy work run.</param>
    ICodeGraphResolver Make(IProcessRunner runner, IFileSystem fileSystem, OrchestrationStore store, PlatformId system, CodeGraphHeavyWork heavy) => Make(runner, fileSystem, store, system);
}

/// <summary>
/// What a resolver judged of a tree once a sync (<see cref="ICodeGraphResolver.JudgeAsync"/>): the projects it reads again, and so
/// whether what it read moved, worked out here once; a resolver keeps what it read to judge so in one of its own, which its
/// bind of the same sync takes.
/// </summary>
/// <param name="projects">The projects it reads again, by their paths from the tree's root.</param>
public class CodeGraphJudgement(IReadOnlyList<string> projects)
{
    /// <summary>The projects of the tree it reads of its toolchain again, by their paths from the tree's root: what the service prepares before it binds.</summary>
    public IReadOnlyList<string> Projects { get; } = projects;

    /// <summary>
    /// Whether what its toolchain read for the tree moved where no file's entry shows it: so where it reads any project again,
    /// or where what it judged by was kept of another tree (<see cref="KeptOfAnother"/>).
    /// </summary>
    public bool Moved => Projects.Count > 0 || KeptOfAnother;

    /// <summary>
    /// Whether what it keeps of the tree, which it judged by, was kept by a bind of another tree than this one, or of none
    /// (<see cref="CodeGraphTree.DigestFor"/>) - a sync that stopped once its records were written, before the graph's manifest
    /// named its tree, the change then put back exactly: what its toolchain reads may stand as those records say, yet the link
    /// that stands on this tree was not made from them, so the tree is linked again - every file bound by them as they stand,
    /// no project read again for it.
    /// </summary>
    public bool KeptOfAnother { get; init; }

    /// <summary>
    /// Whether the tree, an agent's, is bound as the tree it was made from is (<see cref="CodeGraphTree.MadeFrom"/>): the same files, and all that
    /// tree's builds read beside them the same here too, so each file keeps the binding it holds, its toolchain asked nothing.
    /// </summary>
    public bool LentWhole { get; init; }

    /// <summary>
    /// What kept the tree, an agent's whose files are all the main checkout's, from being lent that one's binding (<see cref="LentWhole"/>), so it is
    /// asked and bound itself; null where it was lent it, and where its files are not all that one's. The sync's line says it (<see cref="CodeGraphSyncLine.NotLent"/>).
    /// </summary>
    public string? NotLent { get; internal set; }

    /// <summary>
    /// Why it judged the tree whole though it was told its change (<see cref="CodeGraphTree.Changed"/>), where it did - what it
    /// judges a change by did not stand for the entries the change is of, or the change touches what every project may read;
    /// null where it judged by the change, or was told none. A whole fallback, which the service says once with its language
    /// (<see cref="ResolverPreparation.TakeWholes"/>), never in silence.
    /// </summary>
    public string? Whole { get; init; }
}

/// <summary>What the service asks a resolver to tell the generators of a tree's projects by (<see cref="ICodeGraphResolver.GeneratingAsync"/>).</summary>
/// <param name="Tree">The tree: its root, where a restore of its projects no build named is looked for, and the place its resolver keeps what it asks of the tree's projects in, where their builds named their restores.</param>
/// <param name="Files">Each file of the tree as it is now, by its path from the root.</param>
/// <param name="Told">What the resolver's last telling of the tree answered, which keeps what it was made from; null to tell every project.</param>
/// <param name="Changed">The paths from the root whose files changed since <see cref="Told"/> - added, removed, or given as another object - each once.</param>
public sealed record CodeGraphGenerating(CodeGraphTree Tree, IReadOnlyDictionary<string, CodeGraphFile> Files, CodeGraphGenerated? Told, IReadOnlyCollection<string> Changed)
{
    /// <summary>
    /// Whether it is told for a comparison of the tree as its link holds it (<see cref="CodebaseGraphService"/>'s compare of a
    /// change's sides): what each project's build read outside the tree held as <see cref="Told"/> read it, a project told again
    /// only where a file <see cref="Changed"/> names tells it, so the comparison differs from the tree's link by its sides
    /// alone. A sync's telling is not one: each project whose reads outside the tree moved since <see cref="Told"/> is told again.
    /// </summary>
    public bool Comparing { get; init; }

    /// <summary>
    /// The files that may be among those a telling reads (<see cref="ICodeGraphResolver.TellsOfGenerators"/>), where the lookups the
    /// tree is linked over keep which do: theirs, and each file that is not the very one they were made of, held or gone. A telling of every
    /// project looks at these and at no other file; null where nothing keeps them, and it looks at every file.
    /// </summary>
    public IReadOnlyCollection<string>? Telling { get; init; }

    /// <summary>
    /// Tells why every project is told though <see cref="Told"/> was handed, where the resolver cannot follow it: the one way a
    /// resolver tells a telling's whole fallback, which the sync says as it says a bind's
    /// (<see cref="CodeGraphResolveRequest.BoundWhole"/>). Told nothing where the telling follows the one handed, or none was.
    /// </summary>
    public Action<string> ToldWhole { get; init; } = _ => { };
}

/// <summary>
/// What a resolver's telling of the generators of a tree's projects answered (<see cref="ICodeGraphResolver.GeneratingAsync"/>): each
/// file it gave otherwise than it was handed; a resolver keeps what its next telling tells per change by in one of its own,
/// which the service hands it back (<see cref="CodeGraphGenerating.Told"/>).
/// </summary>
/// <param name="given">Each file given otherwise than it was handed, by its path from the root.</param>
public class CodeGraphGenerated(IReadOnlyDictionary<string, CodeGraphFile> given)
{
    /// <summary>What a resolver whose builds run no generator answers: no file given otherwise.</summary>
    public static CodeGraphGenerated None { get; } = new(new Dictionary<string, CodeGraphFile>(StringComparer.Ordinal));

    /// <summary>
    /// What stands for a tree no resolver was asked of, as it reads none of its files (<see cref="CodeGraphResolvers.GeneratingAsync"/>):
    /// no file given otherwise, and no telling for a next one to follow - which <see cref="None"/>, a resolver's own answer, is.
    /// </summary>
    internal static CodeGraphGenerated NotAsked { get; } = new(new Dictionary<string, CodeGraphFile>(StringComparer.Ordinal));

    /// <summary>Each file given otherwise than it was handed, by its path from the root.</summary>
    public IReadOnlyDictionary<string, CodeGraphFile> Given { get; } = given ?? throw new ArgumentNullException(nameof(given));

    /// <summary>
    /// What the resolver's failure said, where it failed as it told them: each project of its language given what could not be
    /// told (<see cref="CodeGraphResolvers.GeneratingAsync"/>), no telling kept for the next to follow, which tells every project.
    /// Null where it did not fail.
    /// </summary>
    public string? Failed { get; init; }
}

/// <summary>A tree as a resolver bound it (<see cref="CodeGraphResolvers.BindAsync"/>).</summary>
/// <param name="Files">The bound extract of each file it was asked to bind, by its path from the root.</param>
/// <param name="Failed">
/// What the resolver's failure said, where it failed as it judged or bound the tree - each file of its language bound to
/// nothing with it, and what its projects' builds read outside the tree not read again, so the service tells every project's
/// generators (<see cref="ICodeGraphResolver.GeneratingAsync"/>, handed no telling); null where it did not fail.
/// </param>
public sealed record CodeGraphBinding(IReadOnlyDictionary<string, CodeGraphBoundFile> Files, string? Failed)
{
    /// <summary>
    /// Why the resolver bound every project though it was told the change and judged by it, where it did
    /// (<see cref="CodeGraphResolveRequest.BoundWhole"/>); null where it bound by the change, judged the tree whole - which its
    /// judgement says (<see cref="CodeGraphJudgement.Whole"/>) - or was told none. A whole fallback, which the service says once
    /// with its language, never in silence.
    /// </summary>
    public string? Whole { get; init; }

    /// <summary>What the resolver's programs made from nothing, or do not say, and why (<see cref="CodeGraphResolveRequest.MadeAnew"/>), in the order told.</summary>
    public IReadOnlyList<string> Anew { get; init; } = [];

    /// <summary>
    /// Each project file whose own code was bound (<see cref="FileExtract.Built"/>): the extract the graph holds of it with what
    /// that code reaches in place of what it held of it, and the resolver's tag of it - empty where none is held any longer, a
    /// failure's (<see cref="CodeGraphResolvers.Failed"/>) where the resolver failed.
    /// </summary>
    public IReadOnlyDictionary<string, CodeGraphBoundFile> Projects { get; init; } = new Dictionary<string, CodeGraphBoundFile>(StringComparer.Ordinal);
}

/// <summary>The place a resolver keeps what it asked of another tree in, to be read and never written (<see cref="CodeGraphTree.MadeFrom"/>).</summary>
/// <param name="Place">The folder, as <see cref="CodeGraphTree.Place"/> is that tree's.</param>
/// <param name="Stays">Whether a place is there as long as the tree told of it is, whatever it then holds, so what is not needed at once may be taken later; else it is taken now or never.</param>
public sealed record CodeGraphMadeFrom(string Place, bool Stays);

/// <summary>A tree a resolver reads.</summary>
/// <param name="Root">The tree's root, full.</param>
/// <param name="Place">The folder the resolver keeps what it asks of the tree's projects in, its own and this tree's alone.</param>
/// <param name="Entries">Each file of the tree, by its path from the root.</param>
public sealed record CodeGraphTree(string Root, string Place, IReadOnlyDictionary<string, CodeGraphFileEntry> Entries)
{
    /// <summary>
    /// The files the change its build units are asked for takes out (<see cref="ICodeGraphResolver.UnitsOfAsync"/>), by their paths from the root, as the change says: never told of the disk, for a side the change adds may be kept
    /// elsewhere. Empty of any other question.
    /// </summary>
    internal IReadOnlySet<string> TakenOut { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>
    /// Which files of <see cref="Entries"/> each resolver binds, where the tree's maker keeps it beside them
    /// (<see cref="CodeGraphLinkedFiles"/>) - changed by the paths a sync changed alone - so no question of them looks at every
    /// entry; null where it keeps none, and each question looks at every entry.
    /// </summary>
    internal CodeGraphLinkedFiles? LinkedFiles { get; init; }

    /// <summary>
    /// Whether the tree lists each of these files, by their full paths, by the blob its entry holds still, and each stands as it
    /// was seen before it was read: what a resolver whose toolchain read a file asks before it keeps what it made of it, as the
    /// sync asks of its own reads. Null where the tree's maker tells it not.
    /// </summary>
    internal Func<IReadOnlyList<(string Path, FileStanding? Seen)>, CancellationToken, Task<bool>>? ListedStillAsync { get; init; }

    /// <summary>
    /// Makes each extract the graph left to the resolver (<see cref="ICodeGraphResolver.ReadsEach"/>), many at once: awaited where the resolver failed, before
    /// each of its files is bound to nothing with what the graph holds of it. Null where the graph holds each.
    /// </summary>
    internal Func<Task>? HeldAsync { get; init; }

    /// <summary>Whether the extract of the file at a path is left to the resolver, so none it gives of it is the one the graph holds: told without making that.</summary>
    internal Func<string, bool> IsLeft { get; init; } = _ => false;

    /// <summary>
    /// The change a sync made since the link the tree follows - each path whose entry or file it wrote, of any language,
    /// a file read again with settings that moved among them - by its path from the root, with each file of the resolver's
    /// language that holds a binding to nothing a failure gave and each project whose own code one let go
    /// (<see cref="Failing(string)"/>, <see cref="Following"/>), so what a failure left unbound is bound again at the next sync, by its change or whole: of its language, the files a resolver answers each of, beside
    /// each other whose binding's key moved; every other file keeps the binding that link holds
    /// (<see cref="CodeGraphResolvers.BindAsync"/>). A resolver whose own records of the tree stand for another than the one the
    /// change is of (<see cref="SinceDigest"/>) - a sync that stopped once they were written left them - cannot tell by the change
    /// what moved: it answers every file whose binding is not what its entry holds. Null where the tree follows no link: every file it binds is asked.
    /// </summary>
    public IReadOnlySet<string>? Changed { get; init; }

    /// <summary>
    /// The entries the change (<see cref="Changed"/>) is of - those of the link the tree follows - where its maker keeps them:
    /// each path the change does not name holds there the entry it holds in <see cref="Entries"/>, so what is told of the tree
    /// by its change alone (<see cref="ResolverPreparation.JudgedAsync"/>) is told of it whole. Null where it keeps none.
    /// </summary>
    internal IReadOnlyDictionary<string, CodeGraphFileEntry>? Since { get; init; }

    /// <summary>
    /// The digest of the tree as the resolver of <paramref name="languages"/> reads it - each file's path, blob and the language whose resolver binds it
    /// and what its own bindings are (<see cref="CodeGraphLinkedFiles.DigestFor"/>) - read off what its maker keeps (<see cref="LinkedFiles"/>). What a resolver's own record of a tree names the tree it stands for by, so it
    /// is used by a change only where it is of the entries the change is of (<see cref="SinceDigest"/>), and by a whole judgement
    /// or a comparison's units only where it is of this tree. Where its maker keeps none, made by a look at every entry, as
    /// <see cref="Linked(string)"/> is.
    /// </summary>
    /// <param name="languages">The languages the resolver binds.</param>
    internal string DigestFor(IReadOnlyList<string> languages) => (LinkedFiles ?? CodeGraphLinkedFiles.Of(Entries)).DigestFor(languages);

    /// <summary>
    /// The digest of the tree once it holds what the resolver of <paramref name="languages"/> answered of it (<paramref name="answer"/>),
    /// as the service puts that in its entries: each file it binds tagged by the answer's tag, each project's file by that beside
    /// what it was read with. What a resolver's record of its bind names the tree by: the graph's manifest or view then holds
    /// a tree of that digest, or the sync stopped before it did and none does. Of languages whose files are read with no settings (<see cref="ICodeGraphExtractor.Takes"/>) alone. A step each file answered.
    /// </summary>
    /// <param name="languages">The languages the resolver binds.</param>
    /// <param name="answer">What it answers of the tree, by the files' paths.</param>
    internal string DigestWith(IReadOnlyList<string> languages, IReadOnlyDictionary<string, CodeGraphBoundFile> answer)
    {
        var files = Linked(languages);
        return (LinkedFiles ?? CodeGraphLinkedFiles.Of(Entries)).With(answer
            .Where(file => Entries.GetValueOrDefault(file.Key) is { Extract: not null })
            .Select(file => (file.Key, Entries[file.Key], file.Value.Tag))
            .Select(file => (file.Key, (CodeGraphFileEntry?)file.Item2, (CodeGraphFileEntry?)(file.Item2 with { Settings = files.Contains(file.Key) ? file.Tag : CodeGraphReadings.WithBuilt(file.Item2.Settings, file.Tag) })))).DigestFor(languages);
    }

    /// <summary>
    /// The digest of the entries the change is of (<see cref="Since"/>), as <see cref="DigestFor"/> is of the tree's, where its
    /// maker keeps it beside them; null where it keeps none - no record of a resolver's is then taken for theirs.
    /// </summary>
    internal string? SinceDigest { get; init; }

    /// <summary>
    /// Where the resolver keeps what it asked of the tree this one's graph was first made from (<see cref="CodeGraphMadeFrom"/>): of an agent's,
    /// the main checkout's of its run, and of a run's that starts with another's graph, that one's. A resolver that kept nothing of its own
    /// of this tree yet takes from there what its toolchain would make again and asks it only of what is otherwise here. Null where the graph was made from no other's.
    /// A child of that tree's toolchain wrote what stands there, so it is data: copied by the harness, by <see cref="ToolFolder"/> at both ends, before a child of
    /// this tree's starts, and judged by the resolver's own keys as its own records are; never run or loaded, no full path in it taken to be this tree's, and the place
    /// told to no child, to read or to write. It is held after <see cref="Place"/>, never before, and all that is taken is taken under one hold, for its tree's next bind writes
    /// it anew. One that cannot be had is as none: what is made from nothing then is said (<see cref="CodeGraphResolveRequest.MadeAnew"/>), and no sync fails for it.
    /// </summary>
    public CodeGraphMadeFrom? MadeFrom { get; init; }

    /// <summary>
    /// The main checkout's root, full, where the tree is another worktree of it: a resolver whose files only a build says the compile of may read that checkout's, never run nor write there, where the tree
    /// has none of its own. Null of the main checkout's own tree.
    /// </summary>
    public string? Main { get; init; }

    /// <summary>
    /// How the tree was when the graph was last bound, as its records or this process hold it (<see cref="CodeGraphBefore"/>):
    /// what its files are now is held to it, file by file, so a resolver binds what changed and what that may bind
    /// otherwise, in the process that bound the tree before and in any after it alike. Null where no bind of it is known.
    /// </summary>
    public CodeGraphBefore? Before { get; init; }

    /// <summary>
    /// The files of <paramref name="language"/> whose declarations the graph links, by path: each the tree's listing holds that
    /// its implementation read and the graph keeps in (<see cref="LinkedBy"/>) - what a resolver binds a reference to a node
    /// of. Any other source a build compiles - one a build or a generator wrote, below the root or not, and generated code
    /// the graph keeps out - is no file of the repository's to a resolver, and what it declares is reached through. Read off
    /// what the tree's maker keeps where it keeps it (<see cref="LinkedFiles"/>), never by a look at every entry.
    /// </summary>
    /// <param name="language">A resolver's language.</param>
    public IReadOnlySet<string> Linked(string language)
        => LinkedFiles is { } kept ? kept.Paths.GetValueOrDefault(language) ?? CodeGraphLinkedFiles.NoPaths
            : Work.Each(Entries).Where(entry => LinkedBy(entry.Value) == language).Select(entry => entry.Key).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// The files of every one of <paramref name="languages"/> the graph links (<see cref="Linked(string)"/>), as one set: what a
    /// resolver of several is asked to bind. Of one language, that language's very set; of several, a look at each of theirs in
    /// turn, none copied, so a sync by paths still looks at no file it does not ask of.
    /// </summary>
    /// <param name="languages">The languages a resolver binds (<see cref="ICodeGraphResolver.Languages"/>).</param>
    public IReadOnlySet<string> Linked(IReadOnlyList<string> languages) => CodeGraphPathsTogether.Of(languages, Linked);

    /// <summary>How many bytes the longest file of <paramref name="languages"/> the graph links (<see cref="Linked(IReadOnlyList{string})"/>) is; 0 where it links none.</summary>
    /// <param name="languages">The languages a resolver binds.</param>
    internal long LongestOf(IReadOnlyList<string> languages) => Work.Each(Linked(languages)).Select(path => Entries.TryGetValue(path, out var entry) ? entry.Bytes : 0).DefaultIfEmpty(0).Max();

    /// <summary>
    /// The files of <paramref name="language"/> the graph links (<see cref="Linked(string)"/>) that hold a binding to nothing a failure
    /// gave (<see cref="CodeGraphResolvers.Failed"/>), and the project files whose own code a failure of its resolver let go,
    /// which are bound again, by path: read off what the tree's maker keeps where it keeps it (<see cref="LinkedFiles"/>),
    /// never by a look at every entry.
    /// </summary>
    /// <param name="language">A resolver's language.</param>
    public IReadOnlySet<string> Failing(string language)
        => LinkedFiles is { } kept ? kept.Failing.GetValueOrDefault(language) ?? CodeGraphLinkedFiles.NoPaths
            : Work.Each(Entries).Where(entry => CodeGraphResolvers.FailedBy(entry.Value) == language).Select(entry => entry.Key).ToHashSet(StringComparer.Ordinal);

    /// <summary>What a failure of the resolver of <paramref name="languages"/> left unbound (<see cref="Failing(string)"/>), of every one of them as one set.</summary>
    /// <param name="languages">The languages a resolver binds.</param>
    public IReadOnlySet<string> Failing(IReadOnlyList<string> languages) => CodeGraphPathsTogether.Of(languages, Failing);

    /// <summary>
    /// The tree told <paramref name="changed"/> as its change since <paramref name="since"/> (<see cref="Changed"/>), for the
    /// resolver of <paramref name="languages"/>: each file and each project a failure of it left unbound
    /// (<see cref="Failing(IReadOnlyList{string})"/>) put in it, so each is bound again.
    /// </summary>
    /// <param name="languages">The languages the resolver binds.</param>
    /// <param name="changed">Each path the change wrote.</param>
    /// <param name="since">The entries the change is of; null where its maker keeps none.</param>
    /// <param name="digest">The digest of those (<see cref="SinceDigest"/>); null where its maker keeps none.</param>
    internal CodeGraphTree Following(IReadOnlyList<string> languages, IReadOnlySet<string> changed, IReadOnlyDictionary<string, CodeGraphFileEntry>? since, string? digest)
        => this with
        {
            Changed = Failing(languages) is { Count: > 0 } failing ? changed.Union(Work.Each(failing), StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal) : changed,
            Since = since,
            SinceDigest = digest,
        };

    /// <summary>
    /// The language of the resolver that binds the file of <paramref name="entry"/> - its implementation's, where that read it
    /// and the graph keeps it in (<see cref="CodeFileStates.Declares"/>); null where no resolver binds it: the one rule of which
    /// files a resolver binds (<see cref="Linked(string)"/>, <see cref="CodeGraphLinkedFiles"/>).
    /// </summary>
    /// <param name="entry">A file's entry.</param>
    public static string? LinkedBy(CodeGraphFileEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.Extract is not null && CodeFileStates.Declares(entry.State) ? entry.Language : null;
    }
}

/// <summary>A tree as the graph was last bound: every file's extract bound to the others as they were then, one state of all of them.</summary>
/// <param name="Entries">Each file of it, by its path from the root.</param>
/// <param name="Extract">The extract its entry names, by the file's path; null where it does not read.</param>
public sealed record CodeGraphBefore(IReadOnlyDictionary<string, CodeGraphFileEntry> Entries, Func<string, FileExtract?> Extract);

/// <summary>
/// Which files of a tree each resolver binds (<see cref="CodeGraphTree.Linked(string)"/>), by its language, which of them hold a
/// binding to nothing a failure gave (<see cref="CodeGraphTree.Failing(string)"/>), and the digest of the tree as a resolver reads it
/// (<see cref="DigestFor"/>), with how many files it holds of each language and each ending (<see cref="Languages"/>,
/// <see cref="Endings"/>), by which a resolver is asked of it: what a tree's maker keeps beside its entries, made once by a look at each (<see cref="Of"/>) and
/// changed by the paths a sync changed alone (<see cref="With"/>) - a step each, in the depth of the sets - so a sync by paths
/// asks no resolver's question of every entry.
/// </summary>
/// <param name="Paths">The files each resolver binds, by its language, in ordinal order.</param>
/// <param name="Failing">Those of them that hold a binding to nothing a failure gave, and the project files whose own code one let go, by the resolver's language, in ordinal order; none where none does.</param>
internal sealed record CodeGraphLinkedFiles(ImmutableSortedDictionary<string, ImmutableSortedSet<string>> Paths, ImmutableSortedDictionary<string, ImmutableSortedSet<string>> Failing)
{
    /// <summary>No file: what a language no file of the tree is bound by answers.</summary>
    public static ImmutableSortedSet<string> NoPaths { get; } = ImmutableSortedSet.Create<string>(StringComparer.Ordinal);

    /// <summary>Of a tree of no entry.</summary>
    public static CodeGraphLinkedFiles None { get; } = new(ImmutableSortedDictionary.Create<string, ImmutableSortedSet<string>>(StringComparer.Ordinal), ImmutableSortedDictionary.Create<string, ImmutableSortedSet<string>>(StringComparer.Ordinal));

    /// <summary>
    /// The sum of what every resolver reads of each entry (<see cref="OrderFreeSum"/>): its path, its blob, the language whose resolver binds
    /// it (<see cref="CodeGraphTree.LinkedBy"/>), and the settings its extract holds where no resolver binds it, or where they hold the tag of
    /// what a project's own code reaches (<see cref="CodeGraphReadings.BuiltBy"/>).
    /// </summary>
    public OrderFreeSum Sum { get; init; }

    /// <summary>
    /// The sum of the settings the extracts of the files of each language hold, a resolver's tag of its binding among them, by the
    /// language: apart, for they are written by its resolver, after those bound before it ended.
    /// </summary>
    public ImmutableSortedDictionary<string, OrderFreeSum> Bindings { get; init; } = ImmutableSortedDictionary.Create<string, OrderFreeSum>(StringComparer.Ordinal);

    /// <summary>
    /// The digest of the tree as the resolver of <paramref name="languages"/> reads it, as 64 lower-case hexadecimal digits: every file's part
    /// (<see cref="Sum"/>) and what it answered of its own (<see cref="Bindings"/>). So a record of a tree whose bindings no manifest or view came to
    /// hold - a sync stopped between the two - stands for no tree a later sync follows, though no file of it changed; and what another
    /// resolver, bound after it, answered of its files leaves the record standing.
    /// </summary>
    /// <param name="languages">The languages the resolver binds.</param>
    public string DigestFor(IReadOnlyList<string> languages)
        => FileContentHash.OfText(string.Join('\n', languages.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Select(language => $"{language}\0{Bindings.GetValueOrDefault(language)}").Prepend(Sum.ToString())));

    /// <summary>How many files an implementation of each language read, by the language, the ones the graph keeps out among them; none where none did.</summary>
    public ImmutableSortedDictionary<string, int> Languages { get; init; } = ImmutableSortedDictionary.Create<string, int>(StringComparer.Ordinal);

    /// <summary>How many files have each extension, by it with its dot, in any case, whatever became of them; none where none has.</summary>
    public ImmutableSortedDictionary<string, int> Endings { get; init; } = ImmutableSortedDictionary.Create<string, int>(StringComparer.OrdinalIgnoreCase);

    /// <summary>What <paramref name="entries"/> hold: a step each.</summary>
    /// <param name="entries">A tree's entries, by path.</param>
    public static CodeGraphLinkedFiles Of(IReadOnlyDictionary<string, CodeGraphFileEntry> entries)
        => None.With(Work.Each(entries).Select(entry => (entry.Key, (CodeGraphFileEntry?)null, (CodeGraphFileEntry?)entry.Value)));

    /// <summary>What the entries hold once each path of <paramref name="changes"/> holds what it holds now in place of what it held: a step each.</summary>
    /// <param name="changes">Each path whose entry changed, with what it held before and what it holds now - none where there is none.</param>
    public CodeGraphLinkedFiles With(IEnumerable<(string Path, CodeGraphFileEntry? Before, CodeGraphFileEntry? After)> changes)
    {
        var (paths, failing, sum) = (Paths.ToBuilder(), Failing.ToBuilder(), Sum);
        var (languages, endings, bindings) = (Languages.ToBuilder(), Endings.ToBuilder(), Bindings.ToBuilder());

        foreach (var (path, before, after) in changes)
        {
            foreach (var (entry, by) in new[] { (before, -1), (after, 1) })
            {
                Work.Step();

                if (entry is null)
                {
                    continue;
                }

                var linked = CodeGraphTree.LinkedBy(entry);
                var bound = linked is not null && CodeGraphReadings.BuiltBy(entry.Settings) is null;
                var read = $"{path}\0{entry.Blob}\0{linked}\0{(bound ? null : entry.Settings)}";
                sum = by > 0 ? sum.Plus(read) : sum.Minus(read);

                if (bound && entry.Settings is { } settings)
                {
                    var held = bindings.GetValueOrDefault(linked!);
                    var tagged = $"{path}\0{settings}";
                    bindings[linked!] = by > 0 ? held.Plus(tagged) : held.Minus(tagged);
                }

                Count(endings, Path.GetExtension(path), by);

                if (entry.Extract is not null)
                {
                    Count(languages, entry.Language, by);
                }

                if (linked is { } language)
                {
                    Move(paths, language, path, by);
                }

                if (CodeGraphResolvers.FailedBy(entry) is { } failed)
                {
                    Move(failing, failed, path, by);
                }
            }
        }

        return new(paths.ToImmutable(), failing.ToImmutable()) { Sum = sum, Bindings = bindings.ToImmutable(), Languages = languages.ToImmutable(), Endings = endings.ToImmutable() };
    }

    /// <summary>Counts <paramref name="by"/> more files of <paramref name="name"/> in <paramref name="counts"/>, where there is a name; one left with none taken out.</summary>
    private static void Count(ImmutableSortedDictionary<string, int>.Builder counts, string? name, int by)
    {
        if (string.IsNullOrEmpty(name))
        {
            return;
        }

        var held = counts.GetValueOrDefault(name) + by;

        if (held == 0)
        {
            counts.Remove(name);
        }
        else
        {
            counts[name] = held;
        }
    }

    /// <summary>Puts <paramref name="path"/> in the set of <paramref name="language"/> in <paramref name="sets"/> where <paramref name="by"/> is positive, else takes it out; a set left empty taken out with it.</summary>
    private static void Move(ImmutableSortedDictionary<string, ImmutableSortedSet<string>>.Builder sets, string language, string path, int by)
    {
        var held = sets.GetValueOrDefault(language) ?? NoPaths;
        held = by > 0 ? held.Add(path) : held.Remove(path);

        if (held.Count == 0)
        {
            sets.Remove(language);
        }
        else
        {
            sets[language] = held;
        }
    }
}

/// <summary>
/// A version of some of a tree's files, as a side of a change holds them: what a resolver binds beside the tree
/// (<see cref="ICodeGraphResolver.BindVersionAsync"/>).
/// </summary>
/// <param name="Tree">The tree as its last sync left it, which the resolver's records stand for.</param>
/// <param name="Side">That tree with each file of the version as the version holds it, one it holds none of left out.</param>
/// <param name="Texts">Each file the version is of, by its path from the root, with what the version holds of it.</param>
/// <param name="Held">The extract the graph holds of a file of the side, by its path - of the version's, as it was read; null where it holds none.</param>
public sealed record CodeGraphVersion(CodeGraphTree Tree, CodeGraphTree Side, IReadOnlyDictionary<string, CodeGraphSideText> Texts, Func<string, FileExtract?> Held)
{
    /// <summary>
    /// The extract the tree's last bind left of a file, by its path, whatever text the version holds of it; null where the tree
    /// holds none: by what the two show, which other files the version binds otherwise. Where the version does not say, each file
    /// that may see one of its own is bound.
    /// </summary>
    public Func<string, FileExtract?>? Was { get; init; }

    /// <summary>
    /// The files of the tree whose last bind says one of those keys (<see cref="LinkKeyHash.Bound"/>), those of which nothing tells what it says under the key of that, so that a choice by what a file is bound to reads the
    /// extracts of those alone; one the version holds may say another thing than it did. Null, or answering null, where what is kept beside the extracts does not tell, and each is read.
    /// </summary>
    internal Func<IReadOnlyCollection<uint>, IReadOnlySet<string>?>? Saying { get; init; }
}

/// <summary>What a version of some of a tree's files holds of one of them: one of the three kinds below, and no other.</summary>
public abstract record CodeGraphSideText
{
    private CodeGraphSideText()
    {
    }

    /// <summary>No file there.</summary>
    public static CodeGraphSideText Nothing { get; } = new None();

    /// <summary>
    /// The text a compiler reads there: null where the version holds no file there. One that was not read has none to give, and
    /// is never taken for no file: a version that holds one is bound by no resolver (<see cref="CodeGraphResolvers.BindVersionAsync"/>).
    /// </summary>
    public string? Read => this switch
    {
        Whole whole => whole.Text,
        None => null,
        _ => throw new System.Diagnostics.UnreachableException("a version that holds a file that was not read is bound by no resolver"),
    };

    /// <summary>No file there (<see cref="Nothing"/>).</summary>
    public sealed record None : CodeGraphSideText;

    /// <summary>A file there, read: one the graph keeps out as generated code among them, which its build compiles all the same.</summary>
    /// <param name="Text">Its whole text.</param>
    public sealed record Whole(string Text) : CodeGraphSideText;

    /// <summary>A file there that could not be read as its language.</summary>
    /// <param name="Why">Why not, to follow its path.</param>
    public sealed record Unread(string Why) : CodeGraphSideText;
}

/// <summary>A tree a resolver binds.</summary>
/// <param name="Tree">The tree.</param>
/// <param name="Held">The extract the graph holds of a file now, by its path; null where it holds none.</param>
/// <param name="Prepared">What the preparation did for each project it read that was not ready - what it ran, or that it ran nothing and why - by the project's path from the root.</param>
/// <param name="Judged">
/// The resolver's own judgement of the tree this sync, whose projects were prepared (<see cref="ICodeGraphResolver.JudgeAsync"/>):
/// what its bind takes rather than judging again - save where, once the bind holds its place, it finds another process's bind
/// came after the judgement, or the index it read stood for no tree of this build's (<c>CSharpJudgement.ReadOfNoTree</c>),
/// and judges the tree again (<see cref="JudgedAsync"/>).
/// </param>
public sealed record CodeGraphResolveRequest(CodeGraphTree Tree, Func<string, FileExtract?> Held, IReadOnlyDictionary<string, ResolverPrepared> Prepared, CodeGraphJudgement Judged)
{
    /// <summary>The tree's root, full.</summary>
    public string Root => Tree.Root;

    /// <summary>The folder the resolver keeps what it asks of the tree's projects in.</summary>
    public string Place => Tree.Place;

    /// <summary>Each file of the tree, by its path from the root.</summary>
    public IReadOnlyDictionary<string, CodeGraphFileEntry> Entries => Tree.Entries;

    /// <summary>The change since the link the tree follows (<see cref="CodeGraphTree.Changed"/>); null where every file is asked.</summary>
    public IReadOnlySet<string>? Changed => Tree.Changed;

    /// <summary>
    /// Prepares the projects the bind comes to read again that its judgement did not name, by their paths from the root, all at once, as each it
    /// named was prepared before the bind (<see cref="Prepared"/>) and again under its hold (<see cref="JudgedAsync"/>), and
    /// answers what ran of each; one nothing ran for - the project
    /// was ready, or the resolver prepares none - is not among them. A bind that finds more to read than its judgement named reads it prepared
    /// as a judgement naming it would have it, never otherwise.
    /// </summary>
    public Func<IReadOnlyCollection<string>, CancellationToken, Task<IReadOnlyDictionary<string, ResolverPrepared>>> PrepareAsync { get; init; }
        = (_, _) => Task.FromResult<IReadOnlyDictionary<string, ResolverPrepared>>(new Dictionary<string, ResolverPrepared>(StringComparer.Ordinal));

    /// <summary>
    /// The tree's judgement and what ran to prepare each project it reads again, for a bind that holds its place across the
    /// machine's processes: where told again, the resolver's judgement made anew (<see cref="ICodeGraphResolver.JudgeAsync"/>),
    /// never one kept - another process's bind came after this sync's judgement, or the index it read stood for no tree of this
    /// build's - else this sync's (<see cref="Judged"/>); its projects
    /// prepared as the service prepares a judgement's before the bind, the one way (<see cref="CodeGraphResolvers.BindAsync"/>),
    /// once a sync: an answer kept given back only where what the project's readiness stands on did not move since
    /// (<see cref="ResolverPreparation.PrepareAsync"/>), so one another process prepared between is asked again, its command
    /// run again only where it is then not ready. Whether what a project's preparation wrote outside the tree moved since the
    /// judgement read it, whatever ran, is the resolver's own to hold against what that judgement read, in its bind
    /// (<see cref="ICodeGraphResolver.BindAsync"/>).
    /// </summary>
    public required Func<bool, CancellationToken, Task<(CodeGraphJudgement Judged, IReadOnlyDictionary<string, ResolverPrepared> Prepared)>> JudgedAsync { get; init; }

    /// <summary>
    /// Tells why the bind binds every project though it was told the change and its judgement was by the change - what it
    /// found as it bound that the change cannot be followed past: the one way a resolver tells a bind's whole fallback, which
    /// <see cref="CodeGraphResolvers.BindAsync"/> answers (<see cref="CodeGraphBinding.Whole"/>), the first told. Told nothing
    /// where it binds by the change, or its judgement was whole, which says its own why.
    /// </summary>
    public Action<string> BoundWhole { get; init; } = _ => { };

    /// <summary>
    /// Tells what a program of the resolver's made from nothing, of which projects and why, where what it kept of an earlier run would have
    /// spared it the most of that: a whole sentence but its end, which the sync says (<see cref="CodeGraphBinding.Anew"/>), whether the tree
    /// follows a link or not, for it is time the person waits. What a program it asked now does not say, of how much and why, is told so too.
    /// </summary>
    public Action<string> MadeAnew { get; init; } = _ => { };

    /// <summary>
    /// Takes a file the bind is done with while others are bound still - its path, and what the resolver answers of it - and gives what is
    /// answered in its place: held to the contract as every answer is, and its extract kept on the disk, so a bind holds the extracts of the files
    /// under way and never those of the whole tree. A resolver that gives it none answers them all at its end, which is as good an answer. Called
    /// by several threads at once, once a file, for a file the graph links alone; null where the bind follows a change, whose files are few.
    /// </summary>
    internal Func<string, CodeGraphBoundFile, CodeGraphBoundFile>? Take { get; init; }
}

/// <summary>A file's bound extract and the tag its extract is named with.</summary>
/// <param name="Extract">The extract, bound, every node's digest set.</param>
/// <param name="Tag">What its extract's name holds as the settings it was read with: what it was bound from.</param>
public sealed record CodeGraphBoundFile(FileExtract Extract, string Tag)
{
    /// <summary>The extract, bound, every node's digest set: read from the disk where it is kept there (<see cref="Kept"/>).</summary>
    public FileExtract Extract
    {
        get => Kept is null ? field : Kept.Value;
        init => (Kept, field) = (null, value);
    }
    = Extract;

    /// <summary>The extract where it is kept on the disk, this file holding none of it; null where it is held here.</summary>
    internal CodeGraphKeptExtract? Kept { get; private init; }

    /// <summary>This file with its extract as <paramref name="kept"/> keeps it on the disk, held here no more.</summary>
    internal CodeGraphBoundFile KeptAs(CodeGraphKeptExtract kept) => this with { Extract = null!, Kept = kept };
}

/// <summary>
/// The kinds of mark a resolver gives where its toolchain could not bind (<see cref="ExtractDynamic.Kind"/>), every
/// language's the same words, so what reads the graph past the contract says them of a node whatever its language: each a
/// sign of a limit of the help of the language that gives it (<see cref="CodeGraphLimit.Signs"/>).
/// </summary>
public static class CodeGraphResolverMarks
{
    /// <summary>
    /// A file no build of its language binds - none builds it, its build tool says nothing of it, or what prepares its
    /// project failed: marked once, at its first line, with why; the whole file's, no reference of it linked.
    /// </summary>
    public const string Unbound = "unbound";

    /// <summary>
    /// A file some build of its project does not bind whole: one not compiled - it does not compile, or its build tool gives
    /// no command line of it - beside one that is, one compiled without what its generators write, or one that references a
    /// project another compiler binds, and gives the metadata of, what either's code does with a value the other's gives it
    /// followed by none. Marked at its first line, once such a build, with why; bound as the builds that compile bind it, and what such a build alone would compile
    /// or be given - code only its own defines take, what its generators would write - bound by none, so the whole file's.
    /// The one place its causes are said: what reads the mark points here.
    /// </summary>
    public const string PartlyBound = "partly-bound";

    /// <summary>
    /// A reference the compiler finds in error: marked at its line with the compiler's diagnostic - and, where its build is
    /// compiled without a project of the repository it references, that project and why - not linked.
    /// </summary>
    public const string InError = "compile-error";

    /// <summary>
    /// A reference its resolver bound to a declaration of the repository the graph holds no node of - a file of a project not
    /// read again whose record holds none, one only generated code declares part of whose code its compiler gives none of, or
    /// one of a project another compiler binds that only generated code declares, no node of its own across the two:
    /// never counted external, marked at its line naming the file, the part or the project where its resolver knows it, and the sign the
    /// link gives the declaration it is made in where only the target's id says it (<see cref="CodeGraphLinked.Signs"/>); not
    /// linked.
    /// </summary>
    public const string Unplaced = "unplaced";

    /// <summary>
    /// A text that takes its name's place (<see cref="ExtractNode.Textual"/>), some use of which its resolver may not be told: marked at its line, linked to each use that is told, and a change of
    /// it is one of its file as it is loaded. No want of a binding, so none of <see cref="IsOne"/>.
    /// </summary>
    public const string UsesUntold = "uses-untold";

    /// <summary>A file the graph reads as UTF-8, which its bytes are, though its build names another character set: its names are bound as they are, and what it writes that is not ASCII may be other characters to the build. No want of a binding, so none of <see cref="IsOne"/>.</summary>
    public const string OtherCharset = "another-character-set";

    /// <summary>
    /// What each kind says of where it is - of the whole file (<see cref="IsWholeFile"/>), of a line otherwise: the one list
    /// of the kinds a resolver marks, and the words every doubt and card says each in.
    /// </summary>
    private static readonly FrozenDictionary<string, string> Words = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [Unbound] = "is bound by no build",
        [PartlyBound] = "is bound in part",
        [InError] = "is in error",
        [Unplaced] = "names what the graph holds no node of",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>Whether <paramref name="kind"/> is a kind of mark a resolver gives where its toolchain could not bind.</summary>
    /// <param name="kind">A mark's kind.</param>
    public static bool IsOne([NotNullWhen(true)] string? kind) => kind is not null && Words.ContainsKey(kind);

    /// <summary>
    /// Whether a resolver's mark of <paramref name="kind"/> stands for its whole file, at its first line - what no build or
    /// only some builds bind - rather than for the line it is at.
    /// </summary>
    /// <param name="kind">A mark's kind.</param>
    public static bool IsWholeFile(string? kind) => kind is Unbound or PartlyBound;

    /// <summary>What a resolver's mark of <paramref name="kind"/> says of its file or line: "is bound by no build", "is in error"...</summary>
    /// <param name="kind">A kind of mark a resolver gives (<see cref="IsOne"/>); any other is refused.</param>
    public static string Said(string? kind)
        => kind is not null && Words.TryGetValue(kind, out var said) ? said : throw new ArgumentException($"'{kind}' is no kind of mark a resolver gives", nameof(kind));
}

/// <summary>
/// What a resolver keeps of a project between syncs, in the store's folder of the graph's resolved records: its own record,
/// read and written through the store by its own type (<see cref="OrchestrationStore.ReadGraphResolved{T}(string, string)"/>), so the store
/// names no language.
/// </summary>
public interface ICodeGraphResolvedRecord
{
    /// <summary>
    /// What is wrong with this record; null where nothing is. A record that does not read as one is asked again, and told:
    /// the store says it (<see cref="OrchestrationStore.ReadGraphResolved{T}(string, string)"/>, made again).
    /// </summary>
    string? Problem();
}

/// <summary>Every resolver of this build, by its language: the one place a language's provider is registered.</summary>
/// <param name="all">Each resolver.</param>
/// <param name="runner">Starts what the resolver's preparation runs.</param>
public sealed class CodeGraphResolvers(IReadOnlyList<ICodeGraphResolver> all, IProcessRunner runner)
{
    /// <summary>
    /// What begins the tag of a file its resolver gave no binding of that holds, or whose resolver failed: bound to nothing with
    /// why, and bound again at the next sync; and of a project whose own code a resolver that failed let go
    /// (<see cref="Failing"/>), the resolver's language after it, for a project's file is of another.
    /// </summary>
    public const string Failed = "failed:";

    /// <summary>Why a resolver's answer for a file that is not read with the compiler is refused (<see cref="FileExtract.Bound"/>).</summary>
    public const string NotBound = "it is read with no compiler, and a resolver gives each file it binds read with one, or bound to nothing with why";

    /// <summary>
    /// Why a resolver's answer whose tag is empty or begins with <see cref="Failed"/> is refused: that tag is the service's
    /// own, a file bound to nothing that is bound again at the next sync (<see cref="MovedAsync"/>), and a resolver's binding is
    /// never read as one.
    /// </summary>
    public const string NotOwnTag = "its tag is empty or begins with failed:, the tag of a file the service binds to nothing and binds again at the next sync";

    /// <summary>
    /// Why a resolver's answer for a project whose tag begins with <see cref="Failed"/> is refused: that tag is the service's
    /// own, a project whose own code a failure let go, bound again at the next sync (<see cref="Failing"/>), and a resolver's
    /// answer is never read as one. An empty tag is a project's own code holding nothing (<see cref="CodeGraphReadings.WithBuilt"/>).
    /// </summary>
    public const string NotOwnProjectTag = "its tag begins with failed:, the tag of a project whose own code the service let go as its resolver failed and binds again at the next sync";

    /// <summary>A preparation of the projects of one sync: each project prepared once in it (<see cref="ResolverPreparation"/>).</summary>
    public ResolverPreparation Preparation() => new(runner);

    /// <summary>
    /// What ran to prepare each of <paramref name="projects"/>, by its path from the root, by <paramref name="resolver"/>'s entry through the
    /// sync's preparation (<see cref="ResolverPreparation.PrepareAllAsync"/>), those one command prepares by one: the one way a judgement's
    /// projects (<see cref="CodeGraphJudgement.Projects"/>) are prepared, before a bind and under its hold alike
    /// (<see cref="CodeGraphResolveRequest.JudgedAsync"/>), and those a bind comes to read. One nothing ran for is not among them, nor is any where the resolver prepares none.
    /// </summary>
    private static async Task<IReadOnlyDictionary<string, ResolverPrepared>> PreparedAsync(ICodeGraphResolver resolver, CodeGraphTree tree, IReadOnlyCollection<string> projects, ResolverPreparation preparation, CancellationToken cancellationToken)
    {
        var prepared = new Dictionary<string, ResolverPrepared>(StringComparer.Ordinal);

        if (resolver.Preparation is not { } entry)
        {
            return prepared;
        }

        var full = Work.Each(projects).Select(project => (Project: project, Full: FullPath(tree, project))).ToList();
        var ran = await preparation.PrepareAllAsync(entry, [.. full.Select(one => one.Full)], tree.Root, cancellationToken).ConfigureAwait(false);

        foreach (var (project, at) in full)
        {
            if (ran[at] is { } one)
            {
                prepared[project] = one;
            }
        }

        return prepared;
    }

    /// <summary>The full path of the file at <paramref name="path"/> from the root of <paramref name="tree"/>.</summary>
    private static string FullPath(CodeGraphTree tree, string path) => Path.GetFullPath(Path.Combine(tree.Root, path.Replace('/', Path.DirectorySeparatorChar)));

    /// <summary>
    /// The one way a tree is bound by <paramref name="resolver"/>, the contract's rules held here and not by each provider:
    /// each project it reads again prepared first (<see cref="CodeGraphJudgement.Projects"/>, <paramref name="preparation"/>) and
    /// what ran handed it, with its judgement of the tree this sync, which the preparation keeps where the sync asked it
    /// whether its reading moved (<see cref="ResolverPreparation.TakeAsync"/>), so it is judged once a sync - a resolver's bind
    /// judging it again only where another process's bind of its place came after that judgement, or the index it read stood
    /// for no tree of this build's (<see cref="ICodeGraphResolver.BindAsync"/>); then each file it
    /// is asked to bind - of its language, the graph linking it (<see cref="CodeGraphTree.Linked(string)"/>), the one owner of which
    /// files a resolver binds, and named by the change (<see cref="CodeGraphTree.Changed"/>) - each a failure bound to nothing
    /// among them -, every one where the tree follows no link - and each other it answers given its bound extract, a step each; every other file keeps the binding the link
    /// the tree follows holds, never looked at - or, where the resolver gives none of a file it is asked, gives one not read
    /// with the compiler (<see cref="NotBound"/>), one tagged with the
    /// service's own tag or none (<see cref="NotOwnTag"/>) or one its own checks refuse
    /// (<see cref="FileExtract.Problem"/>: a reference of it the compiler did not bind among them), bound to nothing with why
    /// (<see cref="FileExtract.UnboundBy(string, bool)"/>), tagged so it is bound again at the next sync; where it fails as it runs (anything
    /// but a stop, or a place it could not see past, which passes as an extractor's does and ends the sync naming it -
    /// <see cref="UntoldPathException"/>), each such file is bound to nothing with what it said (<see cref="Unbound"/>). A file the graph keeps out - generated code under <c>generated: exclude</c> - is never asked: it keeps
    /// the extract its implementation read - one the graph linked before is read again by it as the graph comes to keep it
    /// out - and is judged moved by what it holds alone. No file of a resolver's language is ever linked by a name, and a
    /// resolver that fails stops no other language's. What it says a project's own code reaches is held to the same checks:
    /// one unsound by its own (<see cref="ExtractBuilt.Problem"/>) or tagged with the service's own tag
    /// (<see cref="NotOwnProjectTag"/>) is refused, the project reaching nothing sure by it and marked with why - one so tagged
    /// let go as a failure lets it go, bound again at the next sync. With the files, what its failure said where it failed
    /// (<see cref="CodeGraphBinding.Failed"/>), so the service tells every project's generators
    /// (<see cref="ICodeGraphResolver.GeneratingAsync"/>).
    /// </summary>
    /// <param name="resolver">The resolver.</param>
    /// <param name="tree">The tree.</param>
    /// <param name="held">The extract the graph holds of a file now, by its path; null where it holds none.</param>
    /// <param name="preparation">The sync's preparation, each project prepared once in it and the resolver's judgement of the tree kept by it.</param>
    /// <param name="cancellationToken">Stops the resolver's toolchain.</param>
    /// <param name="keep">Keeps on the disk the extract of a file the resolver is done with (<see cref="CodeGraphResolveRequest.Take"/>), and gives the file with it kept there; what it raises ends the bind as it is, never as the resolver's failure. Null where each is held until the bind ends.</param>
    public async Task<CodeGraphBinding> BindAsync(ICodeGraphResolver resolver, CodeGraphTree tree, Func<string, FileExtract?> held, ResolverPreparation preparation, CancellationToken cancellationToken = default, Func<string, CodeGraphBoundFile, CodeGraphBoundFile>? keep = null)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(held);
        ArgumentNullException.ThrowIfNull(preparation);

        if (!Holds(resolver, tree))
        {
            return new(new Dictionary<string, CodeGraphBoundFile>(StringComparer.Ordinal), null);
        }

        IReadOnlyDictionary<string, CodeGraphBoundFile> answer = new Dictionary<string, CodeGraphBoundFile>(StringComparer.Ordinal);
        string? whole = null, failed = null;
        var anew = new List<string>();
        var linked = tree.Linked(resolver.Languages);
        ExceptionDispatchInfo? unkept = null;

        // What the resolver keeps running for this tree is this bind's alone, and ends with it however it ends.
        var bind = CodeGraphBind.Begin();

        try
        {
            // Judged once a sync: what the judgement whether it moved read, where the sync asked it of this tree, is taken here,
            // so the projects prepared are those it binds again, read once.
            var judged = await preparation.TakeAsync(resolver, tree, cancellationToken).ConfigureAwait(false);

            // Every file holds its binding already, of the tree it was made from.
            if (judged.LentWhole)
            {
                return new(answer, null);
            }

            var prepared = await PreparedAsync(resolver, tree, judged.Projects, preparation, cancellationToken).ConfigureAwait(false);

            answer = await resolver.BindAsync(new CodeGraphResolveRequest(tree, held, prepared, judged)
            {
                PrepareAsync = (projects, token) => PreparedAsync(resolver, tree, projects, preparation, token),
                JudgedAsync = async (again, token) =>
                {
                    var now = again ? await resolver.JudgeAsync(tree, token).ConfigureAwait(false) : judged;
                    return (now, await PreparedAsync(resolver, tree, now.Projects, preparation, token).ConfigureAwait(false));
                },
                BoundWhole = why => whole ??= why,
                MadeAnew = anew.Add,
                Take = keep is null || tree.Changed is not null ? null : Take,
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception) when (unkept is not null)
        {
            // An extract that could not be kept is the graph's own failure, whatever the resolver made of it.
            unkept.Throw();
            throw;
        }
        catch (Exception ex) when (!KnownCauses.Stop(ex) && !KnownCauses.OutOfMemory(ex, Longest(resolver, tree)) && ex is not (UntoldPathException or CodeGraphExtractUnreadException))
        {
            if (tree.HeldAsync is { } heldAsync)
            {
                await heldAsync().ConfigureAwait(false);
            }

            failed = FailedWith(ex, resolver, tree);

            // A tool that is not here is said of each file, and by init before anything is spent; a fault is this sync's alone, and said by it.
            if (ex is not CodeGraphLackingException)
            {
                bind.Say($"every {resolver.Language} file is bound to nothing until the next sync asks again: {CodeGraphBind.OnOneLine(failed)}");
            }
        }
        finally
        {
            anew.AddRange(await bind.EndAsync().ConfigureAwait(false));
        }

        if (failed is not null)
        {
            return Failing(resolver, tree, held, failed) with { Anew = anew };
        }

        var bound = new Dictionary<string, CodeGraphBoundFile>(StringComparer.Ordinal);

        // The files the resolver is asked to bind - of the change, where the tree follows a link - and each other of them it
        // answers, and no other: one the graph keeps out - generated code under generated: exclude - is never asked, keeps the
        // extract its implementation read, and is judged moved by what it holds.
        var asked = tree.Changed is { } changed
            ? Work.Each(changed).Where(linked.Contains).Concat(Work.Each(answer.Keys).Where(linked.Contains)).ToHashSet(StringComparer.Ordinal)
            : linked;

        foreach (var path in asked)
        {
            Work.Step();

            bound[path] = answer.GetValueOrDefault(path) is { } said ? Answered(path, said) : UnboundAt(path, held, "its resolver gave no binding of it");
        }

        var projects = new Dictionary<string, CodeGraphBoundFile>(StringComparer.Ordinal);

        // What a project's own code reaches is held to the same check of its tag: one in the service's failed: space is refused,
        // the project let go with why as a failure lets it go - filed as a failure of its own resolver, under the service's tag
        // and why, never under the language or the words the tag it gave names.
        foreach (var (path, given) in answer)
        {
            Work.Step();

            if (!linked.Contains(path) && tree.Entries.ContainsKey(path) && held(path) is { } own)
            {
                projects[path] = InFailedSpace(given.Tag)
                    ? new(WithBuilt(own, null, resolver.Language, NotOwnProjectTag), FailedTag(resolver.Language, RefusedWith(NotOwnProjectTag)))
                    : new(WithBuilt(own, given.Extract.Built, resolver.Language), given.Tag);
            }
        }

        return new(bound, null) { Whole = whole, Projects = projects, Anew = anew };

        // Every answer is held to the contract here, whichever provider gave it: read with the compiler - bound, or bound to
        // nothing with why - and sound by the extract's own checks, each of its references bound, to none where the compiler
        // binds it to nothing - tagged in its own space, never the service's failed: tag. One that breaks it is told, never
        // linked by a name. One taken as the bind went on was held to it then.
        CodeGraphBoundFile Answered(string path, CodeGraphBoundFile said)
        {
            if (said.Kept is not null)
            {
                return said;
            }

            var given = said with { Extract = said.Extract.LackAsMarked() };
            var refused = given.Extract.Bound && (string.IsNullOrEmpty(given.Tag) || (InFailedSpace(given.Tag) && given.Extract.Lack is null)) ? NotOwnTag
                : Refused(given.Extract, tree.Entries[path]);

            return refused is null ? given : UnboundAt(path, held, RefusedWith(refused));
        }

        // What the resolver is done with, as it is answered: kept where the graph links the file. A stop is the caller's, no failure to keep.
        CodeGraphBoundFile Take(string path, CodeGraphBoundFile said)
        {
            if (!linked.Contains(path))
            {
                return said;
            }

            var file = Answered(path, said);

            try
            {
                return keep!(path, file);
            }
            catch (Exception ex) when (!KnownCauses.Stop(ex))
            {
                Interlocked.CompareExchange(ref unkept, ExceptionDispatchInfo.Capture(ex), null);
                throw;
            }
        }
    }

    /// <summary>
    /// The extract <paramref name="held"/> of a project's file with <paramref name="built"/>, what its resolver of <paramref name="language"/> says its own code
    /// reaches - one unsound by its own checks (<see cref="ExtractBuilt.Problem"/>), or an answer the contract refuses as
    /// <paramref name="refused"/> says, refused, so the project reaches nothing sure by it and is marked with why; the very
    /// extract where it holds that very answer.
    /// </summary>
    private static FileExtract WithBuilt(FileExtract held, ExtractBuilt? built, string language, string? refused = null)
        => refused is null && ReferenceEquals(held.Built, built) ? held
            : held with
            {
                Built = (refused ?? built?.Problem()) is { } problem ? new ExtractBuilt(language, [], []) { Dynamic = [new ExtractDynamic(1, RefusedWith(problem), CodeGraphResolverMarks.Unbound)] } : built,
            };

    /// <summary>
    /// The tree as a failure of <paramref name="resolver"/> that said <paramref name="why"/> binds it: each file it is asked to bind
    /// bound to nothing (<see cref="Unbound"/>), and what each project's own code reaches, which a bind that failed told nothing
    /// of, let go and tagged so (<see cref="Failed"/>), so what a file the graph keeps out reaches is a doubt again, and is
    /// bound at the next sync.
    /// </summary>
    /// <param name="resolver">The resolver that failed.</param>
    /// <param name="tree">The tree.</param>
    /// <param name="held">The extract the graph holds of a file now, by its path; null where it holds none.</param>
    /// <param name="why">What its failure said.</param>
    public static CodeGraphBinding Failing(ICodeGraphResolver resolver, CodeGraphTree tree, Func<string, FileExtract?> held, string why)
    {
        var projects = new Dictionary<string, CodeGraphBoundFile>(StringComparer.Ordinal);
        var bound = Unbound(resolver, tree, held, why);

        // A project another resolver bound the code of is that one's, whose answer of it stands.
        foreach (var (path, entry) in Work.Each(tree.Entries))
        {
            if (CodeGraphReadings.BuiltBy(entry.Settings) is not null && held(path) is { } own && (own.Built is null || own.Built.Language == resolver.Language))
            {
                projects[path] = new(WithBuilt(own, null, resolver.Language), FailedTag(resolver.Language, why));
            }
        }

        return new(bound, why) { Projects = projects };
    }

    /// <summary>
    /// The tree as a failure of <paramref name="resolver"/> binds it - one as it binds (<see cref="BindAsync"/>), or as it
    /// judges whether what it read moved (<see cref="MovedAsync"/>): each file it is asked to bind (<see cref="CodeGraphTree.Linked(string)"/>)
    /// bound to nothing with <paramref name="why"/>, said lacking the whole language (<see cref="ExtractLack"/>), and tagged
    /// (<see cref="Lacking"/>) so it is bound again at the next sync; no other language's file.
    /// </summary>
    /// <param name="resolver">The resolver that failed.</param>
    /// <param name="tree">The tree.</param>
    /// <param name="held">The extract the graph holds of a file now, by its path; null where it holds none.</param>
    /// <param name="why">What its failure said.</param>
    public static IReadOnlyDictionary<string, CodeGraphBoundFile> Unbound(ICodeGraphResolver resolver, CodeGraphTree tree, Func<string, FileExtract?> held, string why)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(held);
        ArgumentException.ThrowIfNullOrEmpty(why);

        var bound = new Dictionary<string, CodeGraphBoundFile>(StringComparer.Ordinal);

        foreach (var path in tree.Linked(resolver.Languages))
        {
            Work.Step();
            bound[path] = Lacking(held(path) ?? new FileExtract([]), new ExtractLack(resolver.Language, why));
        }

        return bound;
    }

    /// <summary>
    /// Whether what <paramref name="resolver"/> read for <paramref name="tree"/> moved where no file's entry shows it
    /// (<see cref="CodeGraphJudgement.Moved"/>), or a failure left a file it binds (<see cref="CodeGraphTree.Linked(string)"/>), or a
    /// project's own code, unbound (<see cref="CodeGraphTree.Failing(string)"/>), which is bound again. A file it is never asked of is no sign. A judgement
    /// that fails as it runs (anything but a stop, or a place it could not see past, which passes - <see cref="UntoldPathException"/>)
    /// is the resolver's failure, as one as it binds is: moved, and what it said
    /// given back (<c>Failed</c>), with which the sync binds each file of its language to nothing
    /// (<see cref="Unbound"/>) and lets go what each project's own code reaches, tagged so (<see cref="Failing"/>) - asked
    /// again at the next - while the other languages bind on.
    /// </summary>
    /// <param name="resolver">The resolver.</param>
    /// <param name="tree">The tree.</param>
    /// <param name="preparation">
    /// The sync's preparation: the resolver's judgement of the tree is the one it keeps (<see cref="ResolverPreparation.JudgedAsync"/>)
    /// for the bind of the same tree.
    /// </param>
    /// <param name="cancellationToken">Stops the resolver's toolchain.</param>
    /// <returns>Whether it moved, and what the judgement's failure said where it failed - null where it did not.</returns>
    public static async Task<(bool Moved, string? Failed)> MovedAsync(ICodeGraphResolver resolver, CodeGraphTree tree, ResolverPreparation preparation, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(preparation);

        if (!Holds(resolver, tree))
        {
            return (false, null);
        }

        if (tree.Failing(resolver.Languages).Count > 0)
        {
            return (true, null);
        }

        try
        {
            return ((await preparation.JudgedAsync(resolver, tree, cancellationToken).ConfigureAwait(false)).Moved, null);
        }
        catch (Exception ex) when (!KnownCauses.Stop(ex) && !KnownCauses.OutOfMemory(ex, Longest(resolver, tree)) && ex is not (UntoldPathException or CodeGraphExtractUnreadException))
        {
            return (true, FailedWith(ex, resolver, tree));
        }
    }

    /// <summary>
    /// The one way the generators of a tree's projects are told by <paramref name="resolver"/>
    /// (<see cref="ICodeGraphResolver.GeneratingAsync"/>), its failure held here and not by each provider: where it fails as it runs
    /// (anything but a stop, or a place it could not see past, which passes - <see cref="UntoldPathException"/>), each project
    /// of its language (<see cref="ICodeGraphResolver.IsProjectFile"/>) is given what its failure said as the one thing its
    /// build runs (<see cref="CodeGraphFile.Generators"/>) - what one no table names may write is in doubt there, never taken
    /// for none - and the answer says it failed (<see cref="CodeGraphGenerated.Failed"/>), so the link goes on for every
    /// language and the next telling of the tree tells every project. A comparison of a tree whose own telling failed asks
    /// nothing: each project among what changed is said untold as the tree's are, so the two differ by the change alone. A tree
    /// it reads nothing of, its change with it, is told none of it (<see cref="CodeGraphGenerated.NotAsked"/>), and the first
    /// telling of one that comes to hold a file it reads tells every project.
    /// </summary>
    /// <param name="resolver">The resolver.</param>
    /// <param name="request">What it is told.</param>
    /// <param name="cancellationToken">Stops its toolchain.</param>
    public static async Task<CodeGraphGenerated> GeneratingAsync(ICodeGraphResolver resolver, CodeGraphGenerating request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(request);

        if (!Holds(resolver, request.Tree, () => Work.Each(request.Changed).Any(path => request.Files.GetValueOrDefault(path) is { } file && Reads(resolver, file.Language, path))))
        {
            return CodeGraphGenerated.NotAsked;
        }

        // What stands for a tree it was not asked of is no telling of its own: the one after it tells every project.
        if (ReferenceEquals(request.Told, CodeGraphGenerated.NotAsked))
        {
            request = request with { Told = null, Changed = [] };
        }

        if (request is { Comparing: true, Told.Failed: { } untold })
        {
            return Untold(request.Changed.Select(path => request.Files.GetValueOrDefault(path)).OfType<CodeGraphFile>(), untold);
        }

        try
        {
            return await resolver.GeneratingAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!KnownCauses.Stop(ex) && !KnownCauses.OutOfMemory(ex, Longest(resolver, request.Tree)) && ex is not (UntoldPathException or CodeGraphExtractUnreadException))
        {
            return Untold(request.Files.Values, FailedWith(ex, resolver, request.Tree));
        }

        // Each project of files said to run what could not be told, for why: a step a file.
        CodeGraphGenerated Untold(IEnumerable<CodeGraphFile> files, string why)
            => new(Work.Each(files).Where(resolver.IsProjectFile).ToDictionary(file => file.Path, file => file with { Generators = [why] }, StringComparer.Ordinal)) { Failed = why };
    }

    /// <summary>
    /// The one way the build units a side of a change is read under are asked of <paramref name="resolver"/>
    /// (<see cref="ICodeGraphResolver.UnitsOfAsync"/>): of a tree that holds a file it reads, or whose change does, alone - every
    /// file of any other read alone (<see cref="CodeGraphUnits.Alone"/>), its toolchain never asked. A resolver whose toolchain is missing, or may not run, leaves them untold, with why.
    /// </summary>
    /// <param name="resolver">The resolver.</param>
    /// <param name="tree">The side's tree.</param>
    /// <param name="held">The extract the graph holds of a file now, by its path; null where it holds none.</param>
    /// <param name="changed">The paths the side changes.</param>
    /// <param name="languagesOf">The languages of the implementations that may read the file at a path (<see cref="CodeGraphExtractors.LanguagesOf"/>): what a path no sync read is judged by.</param>
    /// <param name="cancellationToken">Stops its toolchain.</param>
    public static async Task<Func<string, CodeGraphUnits>> UnitsOfAsync(ICodeGraphResolver resolver, CodeGraphTree tree, Func<string, FileExtract?> held, IReadOnlySet<string> changed, Func<string, IReadOnlyList<string>> languagesOf, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(changed);
        ArgumentNullException.ThrowIfNull(languagesOf);

        if (!Holds(resolver, tree, () => Work.Each(changed).Any(path => Reads(resolver, null, path) || languagesOf(path).Any(language => Reads(resolver, language, path)))))
        {
            return _ => CodeGraphUnits.Alone;
        }

        try
        {
            return await resolver.UnitsOfAsync(tree, held, changed, cancellationToken).ConfigureAwait(false);
        }
        catch (CodeGraphLackingException ex)
        {
            // What tells them is not here, or may not run: the files of the change are read by nothing, with why, and not the question ended.
            return _ => CodeGraphUnits.UntoldFor(ex.Message);
        }
    }

    /// <summary>
    /// The one way a version of some of a tree's files is bound by <paramref name="resolver"/>
    /// (<see cref="ICodeGraphResolver.BindVersionAsync"/>), the contract's rules held here as a bind's are: of a version that holds a
    /// file it reads alone; each file it answers that breaks them (<see cref="Refused"/>) bound to nothing with why; each project
    /// file it answers the extract the version holds of it with what its own code reaches (<see cref="FileExtract.Built"/>). Where it
    /// fails as it runs, the version is not bound, and that is passed on with what it said: a version bound to nothing in its own
    /// files alone would leave each file beside them the tree's binding, which may be to what the version does not hold. Nor is one
    /// that holds a file that was not read (<see cref="CodeGraphSideText.Unread"/>), which a compiler would take for no file.
    /// </summary>
    /// <exception cref="VersionNotBoundException">A file of the version was not read, or the resolver failed, as it says; a stop, or a place it could not see past, passes as it is.</exception>
    /// <param name="resolver">The resolver.</param>
    /// <param name="version">The version.</param>
    /// <param name="cancellationToken">Stops the compiler.</param>
    /// <param name="say">Says what is to be said of the programs asked (<see cref="CodeGraphBind.EndAsync"/>), each a whole sentence but its end; null to pass it over.</param>
    public static async Task<IReadOnlyDictionary<string, FileExtract>> BindVersionAsync(ICodeGraphResolver resolver, CodeGraphVersion version, CancellationToken cancellationToken, Action<string>? say = null)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(version);

        var bound = new Dictionary<string, FileExtract>(StringComparer.Ordinal);

        if (version.Texts.Count == 0 || !Holds(resolver, version.Side))
        {
            return bound;
        }

        if (Work.Each(version.Texts).Select(text => text.Value is CodeGraphSideText.Unread unread ? $"'{text.Key}', {unread.Why}" : null).FirstOrDefault(said => said is not null) is { } notRead)
        {
            throw new VersionNotBoundException(Named(resolver), $"one of them was not read: {notRead}");
        }

        var linked = version.Side.Linked(resolver.Languages);
        var bind = CodeGraphBind.Begin();

        try
        {
            foreach (var (path, given) in await resolver.BindVersionAsync(version, cancellationToken).ConfigureAwait(false))
            {
                Work.Step();
                var extract = given.LackAsMarked();

                if (linked.Contains(path))
                {
                    bound[path] = Refused(extract, version.Side.Entries[path]) is { } refused ? extract.UnboundBy(RefusedWith(refused)) : extract;
                }
                else if (extract.Built is { } built && version.Side.Entries.ContainsKey(path) && version.Held(path) is { } own)
                {
                    bound[path] = WithBuilt(own, built, resolver.Language);
                }
            }
        }
        catch (Exception ex) when (!KnownCauses.Stop(ex) && !KnownCauses.OutOfMemory(ex, Longest(resolver, version.Side)) && ex is not (UntoldPathException or CodeGraphExtractUnreadException))
        {
            throw new VersionNotBoundException(Named(resolver), FailedWith(ex, resolver, version.Side), ex);
        }
        finally
        {
            foreach (var said in await bind.EndAsync().ConfigureAwait(false))
            {
                say?.Invoke(said);
            }
        }

        return bound;
    }

    /// <summary>
    /// Why the extract <paramref name="extract"/> a resolver gave of the file <paramref name="entry"/> is of - a file it binds, so
    /// one an implementation read, in whose language its ids are - is refused, whatever it was bound of: not read with the
    /// compiler - bound, or bound to nothing with why - or not sound by
    /// the extract's own checks, a reference of it the compiler did not bind among them; null where it stands.
    /// </summary>
    private static string? Refused(FileExtract extract, CodeGraphFileEntry entry)
        => !extract.Bound ? NotBound : extract.Problem(entry.Language!, entry.Lines ?? 1);

    /// <summary>The languages <paramref name="resolver"/> binds, as a sentence of its files names them.</summary>
    /// <param name="resolver">The resolver.</param>
    internal static string Named(ICodeGraphResolver resolver) => ReportText.Listed(resolver.Languages, "and");

    /// <summary>What a file whose binding is refused, as <paramref name="refused"/> says, is bound to nothing with.</summary>
    private static string RefusedWith(string refused) => $"its resolver's binding of it is refused: {refused}";

    /// <summary>
    /// Whether <paramref name="tree"/> holds a file <paramref name="resolver"/> reads (<see cref="Reads"/>) - one it binds, one the
    /// graph keeps out, or a project of its language -, or <paramref name="changed"/>, a question of what its change holds
    /// beside it, says so, asked where the tree holds none: one that holds none is never judged, bound, told or asked of it
    /// (<see cref="MovedAsync"/>, <see cref="BindAsync"/>, <see cref="GeneratingAsync"/>, <see cref="UnitsOfAsync"/>), so no
    /// toolchain is asked for a tree that does not need it. Read off what the tree's maker keeps
    /// (<see cref="CodeGraphLinkedFiles.Languages"/>, <see cref="CodeGraphLinkedFiles.Endings"/>), never by a look at every entry.
    /// </summary>
    private static bool Holds(ICodeGraphResolver resolver, CodeGraphTree tree, Func<bool>? changed = null)
    {
        var kept = tree.LinkedFiles ?? CodeGraphLinkedFiles.Of(tree.Entries);
        return resolver.Languages.Any(kept.Languages.ContainsKey)
            || resolver.Reads.Any(kept.Languages.ContainsKey)
            || (resolver.ProjectEnding is { } ending && kept.Endings.ContainsKey(ending))
            || changed?.Invoke() == true;
    }

    /// <summary>Whether the file at <paramref name="path"/>, of <paramref name="language"/> (null where that is not known), is one <paramref name="resolver"/> reads: of a language it binds or one its toolchain reads (<see cref="ICodeGraphResolver.Reads"/>), or named as a project of it (<see cref="ICodeGraphResolver.ProjectEnding"/>).</summary>
    private static bool Reads(ICodeGraphResolver resolver, string? language, string path)
        => (language is not null && (resolver.Languages.Contains(language, StringComparer.Ordinal) || resolver.Reads.Contains(language, StringComparer.Ordinal)))
            || (resolver.ProjectEnding is { } ending && path.EndsWith(ending, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The language of the resolver a failure of which left <paramref name="entry"/> unbound, so it is bound again at the next
    /// sync: a file bound to nothing with one's tag (<see cref="Failed"/>), its own; a project whose own code one let go, the
    /// one the tag names. Null of any other.
    /// </summary>
    /// <param name="entry">A file's entry.</param>
    internal static string? FailedBy(CodeGraphFileEntry entry)
        => InFailedSpace(CodeGraphReadings.BoundBy(entry.Settings)) ? CodeGraphTree.LinkedBy(entry)
            : CodeGraphReadings.BuiltBy(entry.Settings) is { } tag ? FailedLanguage(tag)
            : null;

    /// <summary>
    /// Whether <paramref name="tag"/> is in the service's own space (<see cref="Failed"/>): the one check of every tag, a file's
    /// and a project's, a resolver gives (<see cref="NotOwnTag"/>, <see cref="NotOwnProjectTag"/>) and the service reads.
    /// </summary>
    private static bool InFailedSpace(string? tag) => tag?.StartsWith(Failed, StringComparison.Ordinal) == true;

    /// <summary>The service's tag of a file a failure that said <paramref name="why"/> bound to nothing (<see cref="UnboundAt"/>): the one maker of it.</summary>
    private static string FailedTag(string why) => Failed + Digest(why);

    /// <summary>The service's tag of a file its resolver lacked <paramref name="lack"/> to bind (<see cref="Lacking"/>): of all it says - an extract is written where its tag moves - and never one of a failure that says no lack.</summary>
    private static string LackingTag(ExtractLack lack) => Failed + Digest($"lacking\0{lack.Language}\0{lack.Project}\0{lack.Why}");

    /// <summary>
    /// The service's tag of a project whose own code a failure of the resolver of <paramref name="language"/>, or a refusal of its
    /// answer, that said <paramref name="why"/> let go (<see cref="Failing"/>): the one maker of it, read by <see cref="FailedLanguage"/>.
    /// </summary>
    private static string FailedTag(string language, string why) => $"{Failed}{language}:{Digest(why)}";

    /// <summary>
    /// The language a project's tag made by <see cref="FailedTag(string, string)"/> names; null of any other tag - one outside the
    /// service's space, or in it with no language named - and never a throw, whatever the tag holds.
    /// </summary>
    private static string? FailedLanguage(string tag)
    {
        if (!InFailedSpace(tag))
        {
            return null;
        }

        var at = tag.LastIndexOf(':');
        return at > Failed.Length ? tag[Failed.Length..at] : null;
    }

    /// <summary>What a resolver that threw <paramref name="ex"/> as it ran over <paramref name="tree"/> said, the sync going on past it (<see cref="KnownCauses.OfItsLength"/>): the one wording of a resolver's failure.</summary>
    private static string FailedWith(Exception ex, ICodeGraphResolver resolver, CodeGraphTree tree)
        => ex is CodeGraphLackingException lacking ? lacking.Message : $"its resolver failed: {(KnownCauses.OutOfMemory(ex) ? $"of its longest file, {KnownCauses.OfItsLength(ex, Longest(resolver, tree))}" : HarnessException.CauseOf(ex).TrimEnd('.'))}";

    /// <summary>How many bytes the longest file of <paramref name="tree"/> that <paramref name="resolver"/> binds is: past the largest object .NET makes, no memory of a machine's is enough for one made of it.</summary>
    private static long Longest(ICodeGraphResolver resolver, CodeGraphTree tree)
        => tree.LongestOf(resolver.Languages);

    /// <summary>The file at <paramref name="path"/> bound to nothing with <paramref name="why"/>, tagged so it is bound again at the next sync.</summary>
    private static CodeGraphBoundFile UnboundAt(string path, Func<string, FileExtract?> held, string why)
        => new((held(path) ?? new FileExtract([])).UnboundBy(why), FailedTag(why));

    /// <summary>
    /// The file whose extract is <paramref name="extract"/> bound to nothing as its resolver lacked <paramref name="lack"/> to bind
    /// its project, tagged so it is asked of its resolver again at every sync until that binds it: what a resolver answers of
    /// each file of such a project, and the service of each file of one that failed whole.
    /// </summary>
    /// <param name="extract">The extract its implementation read.</param>
    /// <param name="lack">What was lacking.</param>
    public static CodeGraphBoundFile Lacking(FileExtract extract, ExtractLack lack)
    {
        ArgumentNullException.ThrowIfNull(extract);
        ArgumentNullException.ThrowIfNull(lack);
        return new(extract.UnboundBy(lack), LackingTag(lack));
    }

    /// <summary>The digest of <paramref name="text"/> cut to half, as its owner cuts one (<see cref="FileContentHash.HalfOf"/>).</summary>
    private static string Digest(string text) => FileContentHash.HalfOf(FileContentHash.OfText(text));

    /// <summary>Each resolver, in order.</summary>
    public IReadOnlyList<ICodeGraphResolver> All { get; } = all ?? throw new ArgumentNullException(nameof(all));

    /// <summary>
    /// The resolver that binds each language's files (<see cref="ICodeGraphResolver.Languages"/>): one each. Two of one language,
    /// or one that names its own not among those it binds, is wiring that cannot be, refused where the resolvers are put together.
    /// </summary>
    private readonly FrozenDictionary<string, ICodeGraphResolver> _binding = BindingOf(all);

    /// <summary>The resolver that binds the files of <paramref name="language"/>; null where none does, whose files link by the names their code writes.</summary>
    /// <param name="language">An implementation's language; null of a file none reads.</param>
    public ICodeGraphResolver? Of(string? language) => language is null ? null : _binding.GetValueOrDefault(language);

    /// <summary>These, each asked nothing of a tree until what holds its toolchain is decided (<see cref="HeldResolver"/>): what a graph's service asks alone.</summary>
    internal CodeGraphResolvers Held() => new([.. All.Select(resolver => new HeldResolver(resolver))], runner);

    /// <summary>Each language of <paramref name="all"/> with the resolver that binds it.</summary>
    private static FrozenDictionary<string, ICodeGraphResolver> BindingOf(IReadOnlyList<ICodeGraphResolver> all)
    {
        var binding = new Dictionary<string, ICodeGraphResolver>(StringComparer.Ordinal);

        foreach (var resolver in all)
        {
            if (resolver.Languages is not [var first, ..] || first != resolver.Language)
            {
                throw new ArgumentException($"the resolver of the language '{resolver.Language}' names another first among those it binds", nameof(all));
            }

            foreach (var language in resolver.Languages)
            {
                if (!binding.TryAdd(language, resolver))
                {
                    throw new ArgumentException($"the language '{language}' is bound by two resolvers, or twice by one: '{binding[language].Language}' and '{resolver.Language}'", nameof(all));
                }
            }
        }

        return binding.ToFrozenDictionary(StringComparer.Ordinal);
    }

    /// <summary>
    /// Each resolver this build registers (<see cref="ICodeGraphResolverRegistration"/>), found by the one scan of the core and
    /// made with no argument, in the order of their full names: a language's provider is added by being written.
    /// </summary>
    private static IReadOnlyList<ICodeGraphResolverRegistration> Registered => CoreImplementations<ICodeGraphResolverRegistration>.OfThisBuild;

    /// <summary>
    /// What shows a project of each language of this build's resolvers that has a preparation is ready, as its registration
    /// says it, by its language: what help says.
    /// </summary>
    public static IReadOnlyList<(string Language, string ReadyWhen)> ReadyWhenOfThisBuild => [.. Registered.Where(registered => registered.ReadyWhen is not null).Select(registered => (registered.Language, registered.ReadyWhen!))];

    /// <summary>The languages this build's resolvers bind, in order: what help says is bound by its own toolchain.</summary>
    public static IReadOnlyList<string> LanguagesOfThisBuild => [.. Registered.SelectMany(registered => registered.Languages)];

    /// <summary>What help says each of this build's resolvers' binding reads beyond what a file's extract holds, in order.</summary>
    public static IReadOnlyList<string> HelpOfThisBuild => [.. Registered.Select(registered => registered.Help)];

    /// <summary>This build's resolvers, each made by its registration.</summary>
    /// <param name="runner">Starts each toolchain.</param>
    /// <param name="fileSystem">Reads the trees' files and the toolchains'.</param>
    /// <param name="store">Reads and writes what each resolver keeps of a project.</param>
    /// <param name="system">The system this machine is, which each toolchain runs on, as the platform seam says it.</param>
    /// <param name="heavy">Lets what is heavy of their work run; null where nothing admits it.</param>
    public static CodeGraphResolvers OfThisBuild(IProcessRunner runner, IFileSystem fileSystem, OrchestrationStore store, PlatformId system, CodeGraphHeavyWork? heavy = null)
        => new([.. Registered.Select(registered => registered.Make(runner, fileSystem, store, system, heavy ?? CodeGraphHeavyWork.Unheld))], runner);
}
