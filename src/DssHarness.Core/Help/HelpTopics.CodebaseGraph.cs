using System.Globalization;
using System.Text;
using DssHarness.Core.Ci;
using DssHarness.Core.Anchors;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Codebase;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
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
using DssHarness.Core.Secrets;
using DssHarness.Core.SetUps;
using DssHarness.Core.Space;
using DssHarness.Core.Sync;
using DssHarness.Core.Tools;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Help;

public static partial class HelpTopics
{
    private static string RenderCodebaseGraph()
    {
        var builder = new StringBuilder();
        var extractors = CodeGraphExtractors.OfThisBuild;

        builder.AppendLine("Codebase graph");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "A run's graphify-codebase step maps the repository and keeps the map in the run's directory, "
            + $"{HarnessLayout.OrchestratorsDirectoryName}/<run>/{OrchestratorLayout.GraphDirectoryName}/: every file the tree lists is a node, "
            + "and each file an implementation reads gives the declarations in it - projects, namespaces, types, members, a "
            + "document's sections - each with its lines, its header on one line and the first sentence the code writes of itself, and the "
            + $"directed edges between them, each of one kind: {string.Join("; ", CodeEdgeKinds.Described.Select(described => $"{described.Kind}, {described.Meaning}"))}. "
            + "A language with a resolver is bound by its own toolchain, and every reference of a file it binds links to what that "
            + "bound it to alone, by no name, exact - the files of the repository those the listing holds and reads, any other source "
            + "a build compiles (what a build or a generator wrote, wherever) reached through, code no source declares counted external, "
            + "a reference to a project of the repository - marked with the project by its build, or naming by its path alone a "
            + "file a build of the repository writes or copies (a HintPath) - bound to the very build of it that writes the file referenced - "
            + "never another target framework's, never that file's old bytes as code outside, and in error, naming the project and why, "
            + "where that build does not compile, or where a project whose build cannot be "
            + "read may write a file no build is told to (none a package or the framework gives) -, "
            + "a declaration of the repository the graph holds no node of never external but marked, what the toolchain cannot bind "
            + "marked with its own words (affected-tests says a file bound to nothing or in part - beside a build that binds it, "
            + "one not compiled: a target framework's build that does not compile, or that its build tool gives no command line or "
            + "item types of; "
            + "a build compiled without what its generators write; one making items of a type whose name its build tool does not "
            + "tell; one read without what its build tool refuses in its response files, where a build of it stops; "
            + "or one that depends on what is at a path the tool cannot watch that the repository "
            + "can change, or that points below its root - what decides what its evaluation imports, what a list's Exists finds -, "
            + "on what a call answers that no state the tool keeps tells, or on what a run of its build tool did not tell this sync "
            + "(each path it looks at made of each property as it held where its property pass looks, never as a target of its "
            + "build sets it after, and each path a list's Exists asks of its own items - each item it held, each a Remove after "
            + "names, made of what that pass left - watched by what is there; what the toolset's own files look at, built on its "
            + "own folders, its "
            + "version covers, and the SDKs installed beside it - the folders of the sdk folder of the dotnet root its build tool "
            + "tells, listed without a run of it, an SDK coming or going there listing each project again, a root it does not "
            + "tell or a folder that cannot be listed listing it again at the next sync -, "
            + "and what the evaluation reads that no file set before - an environment variable, one a property "
            + "function gets, in a target too, what the registry holds - by its value, none apart from an empty one; what the machine answers - its "
            + "platform, its culture, where an SDK is installed - by what the build tool answers of the whole value it is asked in, "
            + "each property it reads as it held where the call is made, "
            + "one that throws by what the build tool says of it, "
            + "once a sync, each call on its own, and where a member made of the culture is called - a string's casing or comparing, a number's "
            + "reading - by the culture's name, so asked; a value of the registry that cannot be read, a time of an item's path "
            + "and an Exists of what a list's functions made never kept, each said as a path the tool cannot watch; a call whose "
            + "answer no state the tool keeps tells, a time's, and a call of the machine made of items never kept, said as such a "
            + "call; a call of the machine the build tool does not answer, and what a property held where the property pass looks "
            + "or calls that the build tool does not tell, never kept, said as what that run did not tell; "
            + "what the build tool's response files give the evaluation - each run the graph starts, its restore too, reading none "
            + "itself, given each global property, toolset and interactive switch they set and a graph build as its property, its "
            + "restore each but the graph build and each restore property they set, no other switch of them, and each property of "
            + "its own after them, its restore's as a restore property too, so whichever it restores by takes them - by what they "
            + "give, and what the build tool refuses there, a switch it does not know among them, "
            + "never kept, naming it; a listing never kept, for any reason, asked again at the next sync, whatever moved) "
            + "-, a reference in "
            + "error, and one bound to what the "
            + "graph holds no node of marked where it is written, each choosing no test), a project "
            + "its toolchain must prepare first and is not ready ("
            + string.Join("; ", CodeGraphResolvers.ReadyWhenOfThisBuild.Select(ready => $"{ready.Language}: ready once {ready.ReadyWhen}"))
            + ") prepared by the toolchain's own command, from the repository's own sources where it names them and from the "
            + "machine's own packages alone, offline, where it names none - where the folder it would take them from alone cannot be "
            + $"told, nothing is run, and its doubt is \"{new ResolverPrepared.Unrun("language", "project", "<command>", "<folder>", "<why>").Doubt}\" - "
            + "(C#: its build's restore; "
            + "its design-time builds then "
            + "make nothing in the tree that MSBuild's and the SDK's targets make - their intermediate files, the sources they "
            + "write among them, their output folder and their documentation file's folder below the graph's own place, the "
            + "restore's outputs read where it put them; a target or a folder to make of a project's own, and a property its "
            + "build tool's response files set, make what they name, as in its build), and one that fails to a mark "
            + "naming the command and its error - and, where it ran without the secret-shaped names this tool keeps from what it "
            + "starts, those names alone, which a feed's credentials may be read from, and that where its failure is one of those the "
            + "project's own build, run with them, may prepare it - a file its resolver gives "
            + "no binding of, one whose binding is refused, and each "
            + "of a resolver that fails bound to nothing with why, asked again at the next sync, never linked by a name: "
            + string.Join("; ", CodeGraphResolvers.LanguagesOfThisBuild)
            + " (help codebase-graph-languages says how). Where what binds a language is not installed here, or fails, 'init' and the "
            + "graph's step say so, with what to do about it, and a change that comes to a project it was missing for runs every test of it "
            + "and of each project built on it (help affected-tests). What it starts of the toolchain of a tree that may hold agents' work - an "
            + "agent's worktree, a side-task's tree, a checkout below the worktrees root, the main tree once a run folded into it, and while anything a run folded or a side-task's agent left there is not committed - runs inside the isolation "
            + "their builds do (help agent-clients): it writes that tree, a cache of the isolation's own and folders the graph gives it alone, reads "
            + "the user's NuGet packages in place, is given NuGet's own default configuration where the user has none - on Windows, where the variable that would, APPDATA, moves every program's folder, the tool runs 'dotnet nuget list source' once outside, which makes theirs (help agent-clients) - and reaches no credential place; and no compiler is loaded from where agents write, a cache of the isolation's among it, or from where that cannot be told. Where "
            + "agentPolicy.isolation is required and this machine has none, nothing of it is started, and that is what is missing; under preferred it "
            + "runs without, said once a tree. While a side-task is open, what a person changes in the main tree counts as its agent's too, and a record of any of this that does not read counts as agents' work. What git ignores is told by nothing: a file an agent's build left in an obj directory of the main tree is read once their work is committed, so take those directories away first where you do not trust it. A person's own tree is asked as their build of it is. Every other language links by the names its code writes, as follows, until "
            + "its resolver is written - but php, which has no compiler that says what a call reaches: its calls are bound by "
            + "PHP's own rules, the types its code declares and those an instanceof, or PHPUnit's own assertInstanceOf, proves, and a member of a value whose class none of them says is bound to nothing, "
            + "never looked for by its name. "
            + $"An edge says how sure it is: {CodeConfidences.Exact} where the code itself says where to look, "
            + $"{CodeConfidences.Unique} where one declaration has that name and arity, {CodeConfidences.Candidates} where two or "
            + "more do: one edge to the set of them, a node of its own (kind candidates, named by its edges' kind and its members, "
            + "the same set one node however many references name it) with an exact edge to each member, however many, none picked "
            + "and none dropped - every answer reads it as an edge to each, and a walk goes through it once on each side, on by the side it came; "
            + "a declaration only generated code or the compiler declares - a C# type or member a generator wrote, an instance of a C++ template with what it is "
            + "given, a library's template too - that something names, or that runs "
            + "code of the repository's, is a node of its own too (kind generated, in no file, named by its "
            + "assembly or clang and its compiler's id of it): each reference to it is one edge to it, wherever each is "
            + "bound, and so is each written override of it (overrides), while a written member that answers it is a dispatches edge "
            + "from it and one only generated code declares a calls edge from it to a node of that kind too; what its own code names "
            + "is an edge from it each, said once, by its own project - to another such declaration by its id, never through it - "
            + "so a walk goes through generated code as through written; "
            + $"{CodeConfidences.Doubted} where the reader could not bind what the code names - a member of a value whose type it cannot tell, a name no "
            + "scope or import of the code declares, a file named from a root known only as the code runs - an edge to each declaration of the repository it may "
            + "name (to their set where several; of a language that binds names in its project, of the code its project compiles against alone), a doubt at the "
            + "site and no link, by which no test is chosen. A type or a scope named by its whole qualified name - a C# "
            + "type in no namespace is the global namespace's, which every file sees - is bound so, exact, and a project by the name it is known by in the "
            + "whole repository (a workspace package's, a .NET project's file name) is bound wherever it stands; a name the repository does not declare is "
            + "counted external. A name links by itself to a declaration of its own language or of one that shares names with it - "
            + string.Join("; ", extractors.All.Where(extractor => extractor.SharesNamesWith.Count > 0).Select(extractor => $"{extractor.Language} with {string.Join(", ", extractor.SharesNamesWith)}"))
            + " - never across languages, whose code names other code (a TypeScript Input imported from a package is no C# Input). "
            + "Through a value whose type the code does not say, a C# name links to an instance's member alone - never a static one "
            + "or a constant, nor one private to a type the code is not written in - or to a member declared to extend a type; and a "
            + "value of a type none of the repository's files declares - what a typeof or GetType() gives, a member of such a type, "
            + "what a call on one returns where nothing it is given can make that the repository's - reaches nothing the repository "
            + "declares but such an extension and what a type of the repository's built on such a type may answer with - an override, "
            + "or a value's member of a type built on one of no file - each a candidate. A member declared to extend the language's "
            + "root type - "
            + string.Join("; ", extractors.All.Where(extractor => extractor.RootTypes.Count > 0).Select(extractor => $"{extractor.Language}'s {string.Join(", ", extractor.RootTypes)}"))
            + " - is reached from a value of any type by its name. Found by its name instead: a member of a value of a type of no "
            + "file where the file's reader does not bind a value's members as C# does. What a source generator may write is "
            + "never found by its name, but signed where it is named, choosing no test: a member a type declared in parts that a "
            + "generator writes a part of does not show - one a part or a member of which bears an attribute one of .NET's own "
            + "keys on, or any where a generator no table names runs - and, where a project the code compiles against runs a "
            + "generator no table names, a member of a type of no file and any name bound to nothing. .NET's own generators are "
            + "taken by what each is documented to write, from one table naming each by its type with the attributes it keys "
            + "on; any other - a package's, an analyzer's, a project built as one, one of .NET's "
            + "the table does not name - is read from the metadata of the assemblies the project's restore - the one its build "
            + "names - brings, read again only where the project, what it takes in, or what its build reads outside the tree "
            + "moved, and what cannot be read - packages not restored, a targeting pack not found, a folder that cannot be listed, an "
            + "assembly that is no file - is said as one, never taken for none, as is each project where its resolver fails as it tells "
            + "them - said in a warning, the sync going on for every language, and told again by the graph's next. "
            + "A project file's Using items, and the namespaces an SDK "
            + "imports where ImplicitUsings may be on, are imports every C# file makes. "
            + "The keys' join gives a key of a document its reader binds to a type - the type argument of a generic deserialize "
            + "call (JsonSerializer.Deserialize<T>, YAML's Deserialize<T>, a configuration's Get<T>) given what the code reads in the "
            + "same member, below the section a GetSection names - a uses edge from the member of that type its path comes to: "
            + "its first place a field or a property of the type named as codebaseGraph.keyNaming writes the place's name, each "
            + "next one of the type the one before is declared with, as far as the path and the repository's types go, and where "
            + "the document repeats what holds the key by a reference of its own - a mapping a YAML alias merges - the member each "
            + "place that refers to it comes to too. "
            + "codebaseGraph.keyNaming applies to bound documents only, and no member of any other type is joined to a key by "
            + $"its name. A reader that binds none of what it reads gives a uses of {CodeConfidences.Doubted} to the document's "
            + "keys: a doubt at that code and no link, by which no test is chosen. A project's own MSBuild property, which is "
            + "its file's alone, is joined to none, while a key its assembly carries as metadata (an AssemblyMetadata item's, an "
            + $"AssemblyAttribute of AssemblyMetadataAttribute's) is joined, at {CodeConfidences.Candidates}, to each string of its "
            + "name in a file below the project's folder: the assembly's code, which reads it by that name. "
            + "A use is recall and never a doubt: no uses edge is counted, nor makes a node or a "
            + "file unsure. "
            + "The graph masks nothing as it reads and stores - a literal, a key's value, an element's text are kept unmasked "
            + "- and a run's secrets are masked where the graph reaches the run: each answer of the graph tool and the "
            + "codebase part of each message, as every answer and message of a run is, and a result of more than one page before "
            + "it is paged and kept; the verb answers a person's own view, unmasked. "
            + "A configuration key, an element and every node a style sheet declares - a rule, keyframes, a mixin, a function, "
            + "a font face, a variable - are reached only by what names one so - a key's join, an MSBuild $(Name), a selector, "
            + "a sheet's var(--x), $x, @x, @include, function call, animation name or font family, a use through an import's "
            + "prefix, a name an import binds that the file exports the node by (import { btn } from './x.module.css') - never "
            + "by a name alone, as code names code; a sheet's name is looked for nearest first - the sheet's own, what it "
            + "imports, then the repository's - and a CSS module's class is seen from its own file and its importers alone, "
            + "by name from its own sheet's composes or @extend, never by a class markup writes, which the module renames - a "
            + "Vue component's <style module> class through $style.x alone. "
            + "No model writes any of it: every node and edge is read from a file by a program.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            $"The files code reads. A {CodeEdgeKinds.Reads} edge is from the declaration whose code names a file to that file: by a "
            + "path - a string, or what the language's own path calls and operators make of several, the file's own directory "
            + "among them - by a directory it lists or a glob it looks for, or by the name a project embeds the file by; and an "
            + $"{CodeEdgeKinds.Includes} edge from a project to each file it embeds, copies, links or packs, by name or by glob, less "
            + "what it leaves out. A path is looked for in the directory of the file that says it, in each directory above "
            + "that holds a project - where the copies that project makes stand too - and at the tree's root, then as the end of "
            + "a longer path below the nearest project, and only then anywhere: one thing found is "
            + $"{CodeConfidences.Unique}, each of several {CodeConfidences.Candidates}, one that begins at the file's own directory "
            + $"{CodeConfidences.Exact}, and what the tree does not hold is no edge and no doubt. A file is named by its whole "
            + "name, in its own case. A directory, which is every file in it, is named where a separator says the string is one "
            + "(data/, lib/data) or the code joins or lists it, and no string is left out for how much it names. What reads a "
            + "directory or a glob reads each file of it, one added later and one taken out since: an answer names the files and "
            + "never the directory or the glob between. A text that may be a path is a value and no reference, so an answer shows what "
            + "reads a file and a change of the file chooses no test by it, nor does a change of a data file's key by the code that names it: a test that reads a file by its path is to be named. "
            + "A file a language or a build takes in - an import, an include, a project's own file - chooses those bound to it. A path made with a value the code does not show - a variable, a helper's "
            + "parameter - is any value there, and a limit each language names ('help codebase-graph-languages').");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "What it reads. The main checkout as it stands - its HEAD and whatever is uncommitted in it - listed by three calls of "
            + "git that take no lock: ls-files, status and hash-object, so a file git ignores is not in it; a path whose file git "
            + "does not look at - kept out of the checkout, as a sparse checkout or skip-worktree keeps it, or marked "
            + "assume-unchanged - is in it where its file is there, hashed and read as it stands, and a repository inside the tree "
            + "that git lists whole is not entered. Each file is read by "
            + "the one implementation that claims it: by its exact name, else by an ending codebaseGraph.claims maps, else by its "
            + "extension, else by the fallback, which lists "
            + "it; where two claim one file their tests of its whole text decide, and a file both or neither says is theirs is "
            + "listed ambiguous. Each file read is listed once more when the reads are done - git asked of it again as a sync "
            + "asks, never a hash of a file git finds clean - and what was made of it is kept only where the listing still gives "
            + "it the blob it was read under and the file still stands, size and time, as its read saw it: a file written while "
            + "it was read, or after and put back as it was, keeps nothing. "
            + "A file git hashes that goes while git hashes it is said gone, and every other is hashed. "
            + "A sync reads a file again only where its blob, the implementation that claims it, that "
            + "implementation's version, or what languages decide of it changed, or where its extract is gone; a "
            + "file it could not read is tried again at every sync, and every other file keeps its extract. What a file it "
            + "could not read, or found ambiguous, holds is untold where an implementation the graph uses claims it, never "
            + "taken for nothing: every ask of what changes affect names it, with why, and chooses no test by it unless it changed, when every test of the projects that build it runs; one only the fallback would list holds "
            + "nothing the graph says. One such file that may give settings - pytest's configuration, a pyproject.toml - gives "
            + "what is untold, never none: each file of a kind it may give at its directory or below, which a run may take it "
            + "for, is not read, its settings not known, until it reads, so what that holds is untold too; a file elsewhere is "
            + "read with the configurations that read. A run with no graph "
            + "yet starts from the newest graph of the repository - another run's, a side-task's or the main checkout's own - never a run's being deleted. Every graphify-codebase step of a run syncs the one graph, wherever the "
            + "flow puts it - each instance, visit and retry one more sync, and a sync of a tree that did not change reading "
            + "nothing but what it could not read before.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "An agent's view. With in, a graphify-codebase step syncs the view of that agent's worktree: the worktree listed the "
            + "same way and held against the base - the main checkout's graph, synced first where the run has none - as an "
            + "overlay of each file the worktree holds otherwise and each of the base's it does not hold, so no file is read "
            + "whose extract the base or an earlier sync made. An agent that only reads is served the view of its own tree too, "
            + "never the base's: its tree holds what the main checkout committed - or the commit its step names (commit, 'help "
            + "workflows') - and not the main checkout's uncommitted changes, so its reason step's view is synced, by a whole "
            + "listing held against the base, once the step's start brought the tree there - or, for an attempt an answer goes "
            + "on with, found it as that attempt left it, what it wrote there among it - and served - the declarations its "
            + "reads are given, their narrowing and its working set all of the tree it reads; a read of the main checkout "
            + "beside it is of no file the view holds. "
            + "The engine syncs on its own too, under the claim its step already holds: a reason step's view where it starts, "
            + "and a class-closure check's, which reads what the worktree still declares from it - "
            + "its agent's, or the one the step it goes on with works in - and a reader's once its tree is readied; the base by every path "
            + "the run's folds changed that it has not taken yet - after a fold or a delete-agent's fold, and before each "
            + "attempt of one - with no listing, the run's ledger of its folds saying which it took, and with every path git "
            + "names changed by what moved the checkout's HEAD since the graph's last sync, or whole where git cannot name "
            + "them; the target's view after a "
            + "refresh or a rebase, which write the agent's tree alone; and the view of each agent no longer live leaves the "
            + "graph. One of these that fails, for any cause but a stop, is said - a warning that says what takes it up again, "
            + "and a line of the sync log that says why where it names the view - and its step goes on, since the graph is a "
            + "map. Syncs "
            + "of one view wait for each other and syncs of different views run side by side, each on one snapshot of the base; "
            + "when the base moves, each view is held against it again and no file is read - one that could not be is said, and "
            + "made again by its next whole sync. Linking again finds again only the "
            + "references of the files that changed and those that read what a change altered - a name, a scope, a base, an "
            + "import, a path - and every other reference keeps what it found.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "What it does not see. The credential slots, the tool's own state and the workflows' own files (.harness-config/workflows: "
            + "the prompts, agents and schemas every step is given already, which a step's pack would otherwise match first) are never listed, so never served. A file "
            + $"with a NUL among its first {BinaryContent.Window.ToString("N0", CultureInfo.InvariantCulture)} bytes - git's own window - or a Git LFS pointer, is {CodeFileStates.Binary}; "
            + "every other file it claims is read whole, streamed, whatever its size - a view an earlier build left holding a file "
            + $"{CodeFileStates.TooLarge}, unread for its size, says so once at its next sync, which reads it; one that is neither UTF-8 nor UTF-16 by its mark, is named "
            + "in no UTF-8 or by no path relative to the tree that every machine reads alike - a drive, a leading slash or "
            + "backslash, a part empty, '.' or '..' - went or changed while it was read, could not be read, or that a content test or its implementation "
            + $"failed on is {CodeFileStates.Unreadable}, with why - an implementation's defect among them -, but for a C or C++ source, which is read in the one character set its tree's builds name (/source-charset:, -finput-charset=), or the main checkout's while a worktree has none of its own and that one is configured from the same files: where they name none or several it is unreadable, and a change of it runs every test, and an edit of one read so is written back in it, the lines not changed byte for byte as they were, or refused, naming the line, the letter the set does not hold and the set; a link, or a path one lies "
            + "along - a directory junction among them, whether or not a file is where it leads - is listed and not followed; a "
            + "submodule is listed and not entered. "
            + "Generated code is kept, its file's entry naming why it is generated, or - under generated: exclude - listed with its "
            + "declarations left out. What a program cannot bind by reading the code - reflection, a call a macro writes, a call "
            + "through a pointer, what dependency injection hands in, a program started by a path or a command in a text - is no edge; an interface's call reaches each implementation "
            + "through a dispatches edge. "
            + string.Join(" ", CodeGraphResolvers.HelpOfThisBuild));
        builder.AppendLine();
        AppendWrapped(
            builder,
            $"Each implementation this build holds - its language, its version and what it claims, what it reads, and each limit it does "
            + $"not see under its short name - is said by 'help {HelpTopicNames.CodebaseGraphLanguages}'.");
        builder.AppendLine();

        AppendWrapped(
            builder,
            "The workflow's codebaseGraph shapes the run's one graph, said once for the run since every graphify-codebase step "
            + $"syncs the same graph; codebaseGraph.languages names the implementations used - {string.Join(", ", extractors.Languages)} - and "
            + "a file whose claimant is left out is listed by the fallback:");
        builder.AppendLine();
        AppendKeys(builder, WorkflowKeys.CodebaseGraph);
        builder.AppendLine();
        AppendWrapped(
            builder,
            "The graph's files, under its directory: "
            + $"{OrchestratorLayout.GraphManifestFileName}, the manifest of the main checkout - every file it keeps, with its blob, "
            + $"its state and its extract - as its last whole writing left it; {OrchestratorLayout.GraphJournalFileName}, the manifest's journal - a line "
            + "for each sync by paths and each check that changed the manifest since, naming each entry it put in and each path it took "
            + "out, so such a sync writes what it changed alone, and the manifest is written whole again, its journal begun anew, once "
            + "the journal would hold more than it, or where its files were read by other readings of the tree's toolchain than it records - "
            + "the first file of a language such a reading reads among them; read with no lock, the journal before its record, so a read is never older than the manifest "
            + "on disk when it began; written by one process at a time, a sync's line following the manifest on disk, which a process knows for the one "
            + "it left or read by the names those writings put in it - the record's journal at its head, made anew by each whole writing, and "
            + "each line's own mark at the journal's end - never by the files' times or lengths, which two writings within one tick of the clock "
            + "may leave alike; its changes made again "
            + "over what another process's sync wrote since - the readings of both kept -, a file both changed this sync's only where it stands now as this sync found it - its size and time, "
            + "that time older than the record of this process's last whole sync, as a check holds a file to them - else the other's, "
            + "left to the next sync or check of it, so two processes' syncs follow each other "
            + "and the manifest never breaks, a sync made over another's linking the graph over the manifest it wrote; "
            + $"{OrchestratorLayout.GraphLookupsDirectoryName}/<digest>.json, the graph's link - every node, every edge, each count and sign, "
            + "by each name, word and file an ask looks its answer up by - of the manifest of that digest: the record of the files that hold it, <name>.bin beside it, "
            + "read by place, so an ask reads what its answer needs and no more; written by the sync that linked the graph, only over the manifest it was linked against, so it never lags "
            + "the manifest nor lands over a newer one's - by one that linked it again from a link this process holds, as a file of what that moved over the ones before, "
            + "folded with each it is not much smaller than, so a sync writes what its change moved and an ask reads few files; made again, the tree linked again, where "
            + "it is of another linker, a tree that stood elsewhere or other naming policies, where a file of it is not there or does not read; "
            + $"{OrchestratorLayout.GraphExtractsDirectoryName}/<ab>/<blob>-<path>.<language>-<version>{OrchestratorLayout.GraphExtractExtension}, "
            + "one file's extract, JSON deflated by gzip, written once and named by its blob, the whole digest of its path, its implementation and version; and "
            + $"{OrchestratorLayout.GraphViewsDirectoryName}/<agent>.json, an agent's view - the base it is held against, the "
            + "worktree's HEAD, each file it holds otherwise and each it does not hold; "
            + $"{OrchestratorLayout.GraphViewsIndexFileName} and {OrchestratorLayout.GraphViewsIndexJournalFileName}, the index of the views - "
            + "which writing of each view's record it took on and which extract each view names at each path, a line of its journal for "
            + "each view written - what its record names anew before the record is written, what it names no longer once it is, so the "
            + "index names more than the views, never less, whatever stops between - and each taken out, made whole of every view where "
            + "none reads and at each whole sync; an index that could not be kept - a view's record that does not read or could not be "
            + "read, the views not listed, the index not written - fails no sync that meets it: it is taken out - out once its record is gone - or left as it stood where "
            + "its record could not be taken out either, and said, warned, with why - which a sync by paths asks of the paths it changed alone, never every view's record: "
            + "a view's record whose first member names no writing the index took on, which an earlier release's process wrote or a "
            + "writing that stopped or failed before the index took it on left, is read, taken in and said, never taken as naming nothing - "
            + "where the index could not take it on, that is said in its stead, with why - "
            + "once: one an earlier release wrote, which names no writing, is written again as it stands under a writing of its own, "
            + "by that sync or a whole sync, which says it alike; "
            + $"{OrchestratorLayout.GraphExtractsUnreadDirectoryName}/<ab>/<name>, the mark of an extract a read found not to read and could not take out, "
            + "which the graph's next sync makes again; "
            + $"{OrchestratorLayout.GraphResolvedDirectoryName}/<view>/<language>/, what a language's resolver keeps of a view's tree, made again "
            + "from the tree - of C#, each project's record and the mark of each a read found not to read, what its generators and "
            + "design-time builds wrote, each toolset's names, the plain project its calls of the machine are asked through, and the "
            + "tree's index with its journal ('help orchestrators' names each folder); "
            + $"{OrchestratorLayout.GraphSyncsDirectoryName}/<id>, one file for each process with a sync or an answer of the graph under way, "
            + "named anew by that process and held under a machine-wide lock of its own while it has one; and "
            + $"{OrchestratorLayout.GraphSyncFileName}, a line for each sync, and for each check that looked at a file the view keeps, counting the files it could not read and, "
            + "but in the line of a check that changed nothing, the edges of each kind - counts kept from sync to sync and changed by what each changed, never counted of the whole tree again but where a sync is answered from lookups read back, of no link the process holds, which counts its edges where it reads it - saying why one failed, why one wrote the manifest "
            + "again whole where the one on disk did not read - in its read's own words, and warned - each place of the tree "
            + "a sync of the view that failed owes it - after an agent's write, or one the engine made of its own: none named for a whole sync or "
            + "a writer that may have written anywhere - each path a sync by paths took, which clears what the view owed at it or beneath it, "
            + "each file a check looked at, which clears what the view owed at that file alone, "
            + "and that a sync listed the tree whole, which clears all the view owed. Each is written whole - a line of the journal appended whole - an extract before the manifest "
            + "or view that names it, so a sync that stops part way leaves the last whole manifest, and the last sync or read to end with "
            + "none under way, a sync among them, removes each extract neither the manifest nor a view names - a sync by paths those its change stopped naming, "
            + "every extract the change's entries named and named no more, one its own read wrote that a read again under the settings the tree gives now or a resolver's binding replaced among them, and the mark of each it removes - where no other process's file "
            + $"in {OrchestratorLayout.GraphSyncsDirectoryName} is held under its lock - one whose lock no one holds is of a process that ended, and is taken out - "
            + "and one another process keeps from looking leaves it to the next sync to end; one that meets a record that does not read - the manifest or a view's - "
            + "removes nothing, the record naming nothing it can be trusted for, and says so with why, warned, leaving what it was to look at to the next sync to end; "
            + "every answer - a read's, a check's, the view a sync leaves a tool - "
            + "holds its process's file from its making until it is done, a read's from before its records are read, so no sweep takes out what it reads. "
            + "That file's lock, and the one the graph's records are written under one process at a time, are the machine's, so a run's graph is synced from the system that made the run, where its records are - "
            + "a run's verbs and its graph's read are never asked of another host, a step's graph is synced by the run's own process wherever its legs run, and a run's graph "
            + "is never synced from two systems on one machine, such as Windows and a Linux under it, over the same files; a manifest that does not read is built again whole, and never guessed at - this build reads schema "
            + $"{SchemaAlone.Reads(CodeGraphManifest.ReadSchemas())}; "
            + $"one of schema 1 to {(CodeGraphManifest.CurrentSchema - 1).ToString(CultureInfo.InvariantCulture)} - every release through 0.7.2 wrote one - does not read, and the graph is "
            + "built again whole, every file read again - and a graph "
            + "linked by another build's linker, of a tree that stood elsewhere or under other naming policies is linked again, no file read again; lookups or a resolver's record that are there and do not read are "
            + "taken as none and made again, each told - a warning naming it and why - never taken in silence for one that is not there, a C# project's record marked for the next sync to make again whichever read meets it, so the next sync by paths asks that project though its change reaches it not; an extract that is there and does not read is made again by the sync that links it - a sync that changed nothing links it where what a change changed was before it is told - and told, with both reasons, only where its file gives none either, and one a read that is no sync finds is taken out and told, and made again by the next sync - or, where it could not be taken out, told with why, marked for the next sync to make again where the mark could be written (told why where it could not) and left for the next read that meets it to try again; until then what the file holds is untold, never taken for nothing - every ask of what changes affect names it, with why, and chooses no test by it, a file whose settings it may give is not compared, and the check of the files an answer names refuses it, naming it. "
            + "delete-orchestrator removes the graph with its run, and never counts it among what "
            + "--delete-evidence guards: it is made from the tree, and made again whenever asked.");
        builder.AppendLine();
        var answers = Json.JsonDepth.ParseNode(WorkflowStepTypes.Find("graphify-codebase")!.Output!)!["properties"]!.AsObject().Select(member => member.Key).ToList();

        AppendWrapped(
            builder,
            $"A graphify-codebase step answers {string.Join(", ", answers)}: edgeKinds gives how many edges are of each kind the graph holds one of, "
            + "languages each implementation's files and nodes, "
            + "skipped every file the graph holds no declaration of, with its state and why, "
            + "and notes what its sync did whole though it was told its change, with why, as the sync's text says it, once - which a step's, that lists the whole tree, never is. A graph is a map, never red: a file it could not read leaves the step done, listing it, "
            + $"unless the step says failOn: {WorkflowStepTypes.GraphIncomplete}, which fails it ({HarnessExit.CommandFailed}) naming each. git that "
            + $"could not be started fails it ({HarnessExit.ToolMissing}), git that failed to list the tree fails it "
            + $"({LegExit.InputsMoved}, run again) where it could not find the repository and ({GitFailure.Exit}) otherwise, saying what git said, and so does a time limit passed ({HarnessExit.Incomplete}; "
            + $"{WorkflowStepTypes.Find("graphify-codebase")!.DefaultTimeoutMinutes} minutes where it says no timeoutMinutes). Its extraction "
            + $"runs in the engine's process on one of every {CodebaseGraphService.ReadShare} of the machine's processors, so a build beside it is not starved; it "
            + "runs no leg and counts against no limit; with in, its view is that agent's - the base for one that only reads - "
            + "and its output's view names the one it synced.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "What an agent asks of the graph is one tool, graph, whose op says what is asked - a node named, after every reading of a name as it is written, by its name as its language compares it, PHP's class, function or method (the letters A to Z alone of it) and MSBuild's property keys in any case: "
            + $"{CodebaseGraphTool.NameOf(GraphOp.Uses)} - every use of one or more names in one answer: each file once, each declaration in it that uses one with its own lines, and each line that does, with its text and what it does there ({string.Join(", ", GraphUseHows.Edges.Select(one => one.How).Distinct())}) - a type with its members, of the types inside it too, and the methods that extend it, a member with what it overrides or answers for its type and what overrides or answers it, a declaration outside the repository by its name, a quoted text by the lines that hold it - then how many lines hold a name in a comment or a text or name another declaration so called, and each line of code bound to nothing that writes it; with also, only the members that use one of symbols and each name of also, a line each with its uses in the order of its lines, then those that reach some of them only through the members they call, however far, each with the nearest way, and how many use some of them alone; "
            + $"{CodebaseGraphTool.NameOf(GraphOp.Find)} - the nodes whose name holds the whole of the query, its words in their order: the name itself first, then one that begins with it, then one with it inside, from where a word begins to where one ends - of a query written with its places, the qualified name -; where none does, those whose qualified name, summary and path hold every word of it, best first, and one word of several alone is no answer; generated code after every other, a tie broken by how near the step's own work each is - its context pack or a working set it was given, a file it writes, a file its agent changed, a path or a name its prompt holds - then by id, {CodebaseGraphTool.FindLines} a page; "
            + $"{CodebaseGraphTool.NameOf(GraphOp.Node)} - a node's card; what names it, one hop off: how many references, in how many files, by project - by top directory where one project holds them all -, then each file once and each declaration of it that makes one with the lines that do, but the line a type built on it is declared on, which that type's card gives; what it names and is built on by kind, {CodebaseGraphTool.NodeLinesAKind} of each a page; and what its language's resolver could not bind of it, with why: that no build binds its file, or that one of its builds does not, and each place in its lines the compiler found in error or bound to a declaration the graph holds no node of; "
            + $"{CodebaseGraphTool.NameOf(GraphOp.Related)} - the nodes one relation reaches ({string.Join("; ", GraphRelations.Described.Select(relation => $"{relation.Name}, {relation.Meaning}"))}), one hop off by its references, as node gives them, where the relation's nodes name the node in their code - {string.Join(", ", GraphRelations.All.Where(GraphRelations.Names))} -, else by cards; as many hops as asked, from 1, by distance - every node reached gone through and reached once, so a hop that reaches nothing new ends the walk, every other part of a declaration walked as the node itself but by {GraphRelations.Parts}; what calls, reads or writes, names or tests a member it overrides, or an interface's member it answers for its type, reaches it as the code runs: listed with it by {GraphRelations.Callers}, {GraphRelations.Users}, {GraphRelations.References} and {GraphRelations.Tests}, by node and around, and counted in a card's callers, each such line after 'through' and that member - by the edges the graph holds, never by a name; node and related take a declaration outside the repository too, by its name or its last places (System.IO.Directory.EnumerateFiles, Directory.EnumerateFiles, msvcrt.getwch, hasattr), every overload one name, an extension method by the type it extends too (IServiceCollection.AddSingleton), as its compiler bound each reference or, of a file no compiler binds, as the file's imports name it - shown, never an edge, so it chooses no test - and a path that keeps the references and the cards of one file or of a directory's files; "
            + $"{CodebaseGraphTool.NameOf(GraphOp.Outline)} - a directory's files, its subdirectories' too, a section for each directory by path - each file one result: its path and its lines with the language that read it, or the state none read it in, and test where it is test code, then each of its top declarations, a type or a member no type or member of the file holds, with what it and the declarations inside it test where the graph's tests edges say so - a file's or a type's declarations, or, with neither, the repository's, the root's own files outlined as a directory's are; {CodebaseGraphTool.OutlineLines} a page; "
            + $"{CodebaseGraphTool.NameOf(GraphOp.Around)} - a node's place: what it is declared in, outermost first - its file, its namespace, its type - its siblings in the nearest of those, its members, the declarations just before and just after it in its file, and its callers and callees, {CodebaseGraphTool.NodeLinesAKind} of each a page; "
            + $"{CodebaseGraphTool.NameOf(GraphOp.Impact)} - what a change of a node reaches, by the one walk the change-first pack leads with: what calls or makes it at every distance, what reads or writes it, what names it, what it overrides and what overrides it, its implementations, the interface members that dispatch to it and its derived types, what reads, imports or takes in a file, and every test that reaches any of them - of a type, with what reaches each member it declares, for a type is changed with them - each under the relation whose edge reached it, with how many edges its best path has and that path, nearest first, {CodebaseGraphTool.RelatedLines} of each a page; "
            + $"{CodebaseGraphTool.NameOf(GraphOp.Body)} - the lines of the nodes named, one or more - each node served once and each file read once, again only where its lines moved - read fresh, whatever the file holds, and numbered as view_file numbers them, a type's members' bodies left out unless full - each member's signature line kept - {CodebaseGraphTool.BodyLines} lines a page; "
            + $"{CodebaseGraphTool.NameOf(GraphOp.Sites)} - every place that decides data - a symbol as node takes one, its handle, its id, a path:line or a name, the node a handle, an id or a path:line names asked of alone and searched for by its name as a source writes it, never read as a key path, a name written with its scopes searched for by its last part, as code writes it - this[ of Canvas.this[], an operator's name spaced or not (operator+ or operator + of operator+), each word of it whole and parted from the next where the name parts them (operator unsigned int, never operator unsignedint), a setter's without its = (current of current=), Dart's unnamed constructor by its type's name and a parenthesis or its own name (Cart( or Cart.new of Cart.new, never new alone) where the node is Dart's or, with no node, Dart reads the file searched, and a member named new of any other language by new whole too, beside Cart.new and Cart::new; a key path, dotted - a key whose own name holds a dot or a bracket quoted in brackets, in double or single quotes, Logging.LogLevel[\"Microsoft.AspNetCore\"] or Logging.LogLevel['Microsoft.AspNetCore'], or with its names' own dots as they are, Logging.LogLevel.Microsoft.AspNetCore, which asks of every key it may mean - or as .NET's configuration writes one (Payments:TimeoutSeconds, Payments__TimeoutSeconds, Logging:LogLevel:Microsoft.AspNetCore), asked of every key that names it in any spelling - one whose own name spells it, an environment variable's, among them - searched for by its last key, as data writes it, and by the path of every key it names as an environment variable writes one, however many - a name spelt so read as a key path where it names a key, where only the path it spells finds its definers, code's members, none a key (Secret of JwtSettings:Secret, as the options pattern binds a section), or where nothing names it, and as the name code declares where a definer, none of them a key, is found by it as it is written - by its name, its qualified name or with some of its scopes (RETRY__LIMIT of Retry.RETRY__LIMIT, __validate of Foo.__validate); a diagnostic id; a rule's selector as a rule writes it (.btn, #main, .card__title), never a key path, asked by its name as a class list writes it too; or a quoted literal, asked by its value alone: what defines it, holds it as a key, calls it, uses it, makes it, names it by its kind - a type mention, an isinstance, an instanceof, a catch - inherits it or mixes it in, implements it or answers it for a type, overrides it or is overridden by it - only the definers' own edges and those of each member they answer walked, one hop each, so a caller through an interface member a card counts is listed and a hub is listed and never walked through - every literal that holds it as a whole word, and, joined to them, a text search of what the graph does not answer of it, each file read as its language compares names - SQL's in any case, a literal as it is written -: the files the view does not hold, those it holds in a state no implementation of a language read them in - listed only, for no extractor reads their language, unreadable, ambiguous - those whose extract it no longer holds, those it is unsure of, those it outlines, whose values and text no literal of it holds, those whose nodes make a reference of the data's name it bound to nothing of that name, and, for a quoted literal, every file; the places by file, each declaration once by its name and its lines with every way it decides, an edge's other than exact with how sure it is, and the lines a literal or a text hit stands on; every place held to the step's reads, those they do not reach counted; with the coverage lines that end every such answer - how many files of each kind of what the graph does not answer were searched once they were read, with their hits, the forms a selector and a key path were searched in - and one line that names what the languages of its files do not see, 'help {HelpTopicNames.CodebaseGraphLanguages}' saying each in full; "
            + $"{CodebaseGraphTool.NameOf(GraphOp.Edit)} - a node's lines replaced where the hash given is its hash now - a node spread over files in the part that hash names - the file's encoding, line endings and final newline kept, and nothing written where it changed; "
            + $"{CodebaseGraphTool.NameOf(GraphOp.WholeFile)} - the narrowing of reads lifted for one file, with why; "
            + $"{CodebaseGraphTool.NameOf(GraphOp.Pack)} - a page of the step's context pack, by page - given where the pack has a page its first message does not hold: every page, from page 1, where none was pushed; "
            + $"{CodebaseGraphTool.NameOf(GraphOp.Changes)} - a page of the codebase changes a conversation gone on with is told, by page - given where they go on past its message's; "
            + $"{CodebaseGraphTool.NameOf(GraphOp.Map)} - a page of the repository map, by page, from page 1 - given wherever the workflow asks for one, made as it is first asked where none is kept yet, for none is pushed to a step with the tool. "
            + $"An answer that asks what names a node, or what it names ({string.Join(", ", new[] { GraphOp.Node, GraphOp.Related, GraphOp.Around, GraphOp.Impact, GraphOp.Sites }.Select(CodebaseGraphTool.NameOf))}), begins with '{CodebaseGraphTool.NotWhole}' where code that is not bound could add to it - "
            + "a language whose tool is not here or failed, in one project or in all; a build that binds its files in part, as one without what its generators write; a file no build binds, or a place in error, that writes the very name, or that of a node a walk went on from; a file not read -, "
            + "each reason once, with how many files, the first of them and what to do about it, of the node's language and of those that share its names, and of the files the answer may give, and only then says none, or gives what is bound. A file no build binds that writes the name of a macro whose text names the node counts as one that writes the node's. A C# file that writes the name under an #if no build takes is said too, for no build runs that code and no test is chosen by it. Those that write neither are counted "
            + $"where the answer is none, or the node is one code may run with no name - an operator, an indexer, a constructor, what ends a value, what a loop or a with calls -, and not said of any other that gives some. A node's line says '0 known caller(s)' where one of these may hold a caller, and 'dynamic at line N', the first, where its own lines hold a use nothing could bind, 'dynamic from line N on' where it ends past a place after which its file may be read wrong, and 'dynamic' alone where its whole file, or a part no line tells, is bound to nothing; the answer about that node says each, with why. {CodebaseGraphTool.NameOf(GraphOp.Find)} says so of files not read alone, for a declaration is found whether or not it is bound, and a context pack's first line names each language, or its project, that is bound to nothing. None stands alone only where all that could name the node was bound. --json lists each as notBound, null where the symbol is no one node or the page is past the last, for nothing was answered. "
            + "body and edit reach a file only inside the tree, each link resolved, never through a link out of it. "
            + "A step whose graph is tools is offered the tool - the API clients among their own, Claude Code through the engine's tool server - with the read operations, wholeFile only where its reads are narrowed and edit only on the API clients (the probe measured Claude Code takes an Edit after a ranged Read, so an agent that means to change a body reads its lines and Edits them), its schema naming those alone, and query-codebase-graph below runs its read operations by hand. "
            + $"The reads such a step makes already answer from the graph too ('help agent-clients'), so the graph costs it no turn of its own: {Agents.Runtime.AgentTools.SearchFiles} gives each hit inside a declaration of a file the graph parsed beneath that declaration's name and lines, the innermost that holds it, a range of {Agents.Runtime.AgentTools.ViewFile} says first which declarations it is a part of, and where its reads are narrowed a whole {Agents.Runtime.AgentTools.ViewFile} of a file the graph parsed over {CodebaseGraphTool.NarrowLines} lines is answered with the file's outline in its place - each declaration checked against the file as it stands, as a body is. "
            + "An operation given a member it does not read, one the schema does not take - of the wrong type, an array holding other than texts, a relation outside its choices, a whole number below its least or past its most - or missing one it needs, is refused with a usage line. "
            + $"Every node an answer names by its handle carries path:start-end - a declaration # with the first {CodeGraphIds.HashLength.ToString(CultureInfo.InvariantCulture)} characters of its digest too, a file its lines - and no answer of a read is cut: each is pages of whole entries (GraphPages), every page's entries within {CodebaseGraphTool.MostCharacters} characters less what the pages reserve - an entry wider than that given in pieces, a page each, each marked with … where it goes on - and a block's head on the page that serves its first line; an answer of more than one page starts with the line 'page k of n', which gives the exact total and how to ask for the next on every page but the last, which says it is the last, and any page is asked with page, from 1, an answer with no header holding all of it; a page past the last is refused with the answer's range, and the totals a header says are counted, never estimated. An edit's answer and a wholeFile's are one page, said once it is done, and neither takes page. "
            + $"The page that computes an answer of more than one page keeps its whole result - under the digest of the graph the view answers from, its link result and every file as the view holds it, so the step's own writes move it as a fold does, in {OrchestratorLayout.StepPagesDirectoryName}/ under the step's directory or the side-task's, every result kept for the conversation's life whatever it holds, packed - its one line compressed - and put away when the conversation ends: a step done whose work no later step goes on with, every step of a run that is done - and a later page, a resumed conversation and a step that goes on with the work read pages of that one result, each under the read rules it was computed under; an answer of one page is never kept, and page 1 never reads what was. A later page asked after the graph moved, or with no result of page 1 that reads, is made again on the graph as it stands, and its header says which. The last page of every answer ends naming the files whose extract the graph no longer holds, if any. Where the graph is not sure - no node matched, a name it does not hold, "
            + $"a node every way to which is of {CodeConfidences.Candidates} - one an edge sure of it reaches is sure, however many sets of candidates reach it too - but a use's, which is recall and never a doubt, a node named with external callees or in a file dynamic or generated - the answer adds text: lines that hold the name as a whole word, "
            + $"searched as search_files searches but in every file whatever it holds and never timed, each path:line with no hash and its line whole, a section of their own, {CodebaseGraphTool.TextHits} of each word a page, all of them paged - nothing left out - and the files it did not read said; a name nothing declares that is written after another is searched for by the lines that hold both, and the lines that hold its last name alone are counted; a path or a path:line is searched for by no word.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "A reason step that has a graph has a context pack - the part of the graph its work touches, made from its view as the step began with it and what the step says alone, at its start where it is pushed and else as the graph tool is first asked for a page of it, "
            + "so the same step on the same tree is given the same pack. Its task is what the run handed its prompt - the values the prompt was filled with: the request, the work item, "
            + "the upstream outputs it reads, with a handoff - never the prompt's own words, which every run of the workflow is given alike. Its seeds are what that task names exactly - a symbol or a path in backquotes (a symbol several nodes the step may read carry seeding every one of them, however many, the weight of a name written shared among them), a qualified name or its last parts (Order.Total), "
            + $"a handle, a path:line as a stack frame or a compiler writes one - every site and home of the classes of the work item it is an instance of, where its prompt shows them ({{input.item.classes}}; a placeholder that only tests them, as {{!empty(input.item.classes)}} does, shows none), each site's declaration at the weight of a node named and its file's declarations at a named file's where it names no symbol its file carries, so a fresh agent holds every site's declaration - the working sets it is given, the declarations of the files its writes covers, and every node its words match, each at its score's share of the best match's weight. "
            + "From all of them at once the walk goes best first over calls both ways, the type relations, tests and the types a node names, with no count of hops: each node is reached once, at its best score - its seed's weight "
            + $"halved at each edge, weighed by the edge's confidence ({string.Join(", ", CodeConfidences.All.Select(confidence => $"{confidence} {CodebaseContextPack.Confidence(confidence).ToString(CultureInfo.InvariantCulture)}"))}) "
            + "and shared among the neighbours of that kind the node it was reached from has, so a hub is gone through and its many neighbours are ranked down by how many they are, never cut. "
            + $"It is laid in pages of the step's graphPromptTokens, or of {CodebaseContextPack.DefaultTokens.ToString(CultureInfo.InvariantCulture)} estimated tokens - bytes over {EstimatedTokens.BytesPerToken} - where it says none, or 0 on a step with the tool, best first, "
            + "a page's lines of the task by file, one line each as find gives it with how it stands to the node it was reached from - a member reached from one it answers, an interface's or one it overrides, without its callers where they are all that one's and it calls nothing: the line of the nearest member up that chain of answers whose line says its callers counts them. Pull, not push: a step whose graph is tools is pushed none of it - "
            + $"graph's {CodebaseGraphTool.NameOf(GraphOp.Pack)} gives its pages, from page 1, when asked - unless its graphPromptTokens says a size, which pushes page 1 at that size at the head of its first message, "
            + $"for a step with the tool was measured using almost none of a pack pushed to it; a step whose graph is map, which has no tool, is pushed page 1 at its graphPromptTokens, {WorkflowStep.DefaultGraphPromptTokens.ToString(CultureInfo.InvariantCulture)} where it says none. "
            + "Page 1's last line says how many nodes and tokens it holds and either that nothing is left out "
            + $"or which page it is, that more follows and how to ask for the next - graph's {CodebaseGraphTool.NameOf(GraphOp.Pack)} with page - each page laid when it is first asked, going on from the one before in the graph as the step began with it, whatever was edited or synced since, and the last saying it is; a step whose graph is not tools is told the rest is on pages a step with the tool asks for. "
            + "graphPromptTokens 0 gives a step whose graph is map no pack, and so does a size that cannot hold a page's first and last lines. A step that starts from its changes is packed first from "
            + "the declarations its work item changed itself, folded or not, and nothing its agent was handed - with where the lines of one its tree alone holds yet differ, and one taken out by its file - or, "
            + "for a step of no item, from the declarations its tree changed against its base - an agent's where its worktree was made or last moved to, the main checkout's the run's start - each with where its lines differ, "
            + "and one taken out as the base held it; one moved between files is said moved; then their impact walked the same way from them - their tests, carried whole, first, then their callers, overrides, implementations and "
            + $"dispatches, and derived types, as far as it goes - then from the task; where nothing changed, its first line says so and the task's seeds stand in. A changed file that could not be compared - "
            + "generated, or not read, as it was or as it is - and any other doubt of what an item changed, what an earlier release or a command run by hand took among them, "
            + $"is listed under '{CodebaseContextPack.NotCompared}' with why, and nothing in it is said unchanged.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "The run's repository map is the tree at a glance: a header line - the commit it is of, how many files and "
            + "declarations the graph holds, and that the graph tool answers for the tree as it is now - the projects and "
            + "top directories with their counts, then the most central declarations one line each as find gives it, a "
            + "declaration's centrality the number of files other than its own and a test's whose references bind to it, raised by how "
            + "its name matches the run's task as find weighs a name's words - the share of the task's words its name holds "
            + "whole, each weighed by how often the task says it and how rare it is among the view's names, a name that "
            + $"holds them all raised as far as {Codebase.CodebaseGraphQueries.TaskRaise.ToString(CultureInfo.InvariantCulture)} more such files would raise it - no "
            + $"declaration of a file that declares a test and nothing generated. It is {FlowStepGraph.MapsKept} with what it was made from in "
            + $"{OrchestratorLayout.GraphMapMetaFileName} under the run's graph, made under its own lock so steps that need it together keep one - the second waits for the first's, said every five minutes it lasts - and never made again in the run, a resumed run included - the base moves as folds land and the map does not - paged at whole lines under "
            + $"codebaseGraph.mapTokens ({Codebase.CodebaseGraphShape.DefaultMapTokens.ToString(CultureInfo.InvariantCulture)} by default; 0 gives no map), no line dropped: page 1 holds the header and the whole lines that fit that size, and ends, where more pages follow, with a line naming which page of how many - what a kept map's count is read from - and its pages are asked of the graph tool's "
            + $"{CodebaseGraphTool.NameOf(GraphOp.Map)}, from page 1 - the one wording of that line serving every step of the map's ground of reads, with the tool and without it, for the map is one file every step of the ground reads. One that cannot be made or read is said - to a step with the tool as the answer of its ask - and the step goes on without it. "
            + "A step whose graph is tools is pushed no map: no step with the tool was measured asking it for a page. Every launch of a step whose graph is map that begins a conversation of its own is given it as the <repository-map> part ahead of its "
            + "context pack, the same bytes for every step that reads alike, so a client that caches a prefix reads it from the "
            + "cache ('help agent-clients' says where each client sets its marks). A launch that goes on with a stored "
            + "conversation on the API clients is told, in its one new user message, <codebase-changes> instead: the "
            + "declarations its view changed since what that conversation was told of them - its pack and every delta after it - moved or changed with their new "
            + "range and hash, removed - and, where its step pushes its pack, the nodes of its own pack the conversation was not given, every one, told in pages of the step's pack's size, page 1 in the message and each later page by "
            + $"graph's {CodebaseGraphTool.NameOf(GraphOp.Changes)} with page, a page never too small to hold its first and last lines and a line; never a map or a "
            + "pack again whole, for a conversation's prefix is never changed, and no earlier message, tool result, map or "
            + "pack is ever sent changed; a step that pushes no pack, whose conversation holds no declaration of the codebase, is told none. A launch the walk of the step's order moves to another client or provider begins a "
            + "conversation of its own, and is given what its step pushes, as Claude Code, whose every launch begins one, "
            + "is. Each launch's first message is a line of the step's graph.jsonl - what of the graph it was pushed and what "
            + "that cost, or why it was given no pack - and the step's figures are its last launch's, with the pages of the map and the pack its tool was asked for counted apart, "
            + "the pack's with the nodes its pages listed and how many of them the step then used, counted as the pushed pack's are.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            $"When a reason step that has a graph ends, the engine writes its working set, {OrchestratorLayout.StepWorkingSetFileName} - never the model: "
            + $"each node it {ReportText.Listed(WorkingSetUses.All, "or")}, with its handle, file, lines and hash at the step's end, every one however many, "
            + "edited first, then by how often each was touched; a node the view no longer holds kept by its id, marked gone. It is made from the step's "
            + $"{OrchestratorLayout.StepGraphFileName} - each node a graph call asked about by name (found), a line of which body gave (served), or an edit wrote, by its lines where they stand once in the file now - found by each line's hash in work linear in the file and in them, and told by the hash of them all - else where it wrote them, never one a pack page only listed - and the tool calls its stored stream holds, "
            + "on every client's form: a read (Read, view_file) by where the lines its answer gave stand once in the file as the step left it, else by their numbers, a write "
            + "(Edit, replace_in_file, insert_in_file) by where its new text stands once there - every place, with replace_all - else by the lines it names, a whole file's "
            + "write (Write, create_file) by every line - each matched to the declarations whose own lines it meets, a member's lines never its type's; a deletion writes "
            + "no lines, and is counted with the writes placed nowhere, as a whole file's write is where the file does not read as the step left it. A reason step's pack is to be given the working sets of the step it goes on with (resume), of each step it depends on "
            + "directly, a group by each reason step in it, and of its own earlier visits of the same work item, newest first: each node a seed named exactly, weighed by how often the work touched it, an edited one above the rest.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            $"{ToolPackage.Command} {CodebaseGraphQueryService.CommandName} <run> runs one of the read operations by hand - --uses <name>... [--also <name>...], --find <query>, --node <symbol>, "
            + "--related <symbol> --relation <relation> [--depth <n>], --outline [<path, directory or symbol>], --around <symbol>, --impact <symbol>, --body <symbol>... or --sites <data>, any of them with --page <n> - on the run's graph, the base or with "
            + "--agent <agent> that agent's view, and prints the answer an agent would be given, its page's header naming the pages; --json the same in one document holding the digest of the graph answered from, the page, the pages, the whole answer's total and the page's entries, each with what it counts toward the total, its section's caption and its node. Each call counts its page on the graph as it stands, keeping nothing: a script that reads page after page compares the digest to know they are of one graph. It reads only - no sync "
            + "but of an agent's view left standing on a base that is gone, made again by the workflow as the run froze it and in the agent's worktree, or refused naming which of them is not there or does not read, no gate, nothing else written but an extract found that does not read, taken out and said, which the graph's next sync makes again - or said with why it could not be taken out, and marked for the graph's next sync to make again where the mark could be written (said why where it could not), as a stop (Ctrl+C) leaves it where its take-out waits while another program holds its file, each wait told - and its name among the graph's syncs under way while it reads, so no sync's sweep takes out what it reads and the run is not deleted meanwhile - the main checkout's run and configuration wherever it is typed, a misuse told before anything is read, in the words the graph tool tells it - --page and --depth whole numbers as JSON writes them, 2.0 the 2, held as whole numbers and to the tool's bounds, --relation to its choices, and --relation and --depth to --related, which needs --relation, as an agent's call is, in its words - and a view not made yet said and the base answered. It ends 0, "
            + $"{HarnessExit.Refused} where the run has no graph, and {HarnessExit.UsageError} for a usage error; no host is asked to run it.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            $"{CodebaseGraphQueryService.CommandName} with no run asks the same of the checkout it is typed in, by a graph of its own: kept in "
            + $"{HarnessLayout.CodebaseGraphDirectoryRelative}/ of that checkout - a linked worktree's in the worktree - which ignores itself, whatever the .gitignore says, "
            + "and goes with the checkout, or when you delete it. The first ask makes it, from the newest graph of the repository where there is one and else reading every file, which "
            + "takes minutes in a large tree; every ask syncs it first, reading again only the files that changed, committed or not, and asking C#'s compiler again only of those and of the files what they show may bind otherwise: an edit inside a body its own file alone, a change of a name many files write each of those. The line 'graph: <directory>' says where it is before anything is "
            + "read, and --json says it as graphDirectory, a run's too, wherever the command found it. Two asks at once are both answered. --path narrows an operation that reads one, with a run too; --agent is a run's.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            $"{CodebaseGraphQueryService.CommandName} {CodebaseGraphServer.Option} serves the checkout's own graph to your own agent, as an MCP server over standard input and output: {Agents.AgentGraphSupport.ToolName}, "
            + $"with the read operations alone - and beside it {FreeDiskTools.ListTool} and {FreeDiskTools.DeleteTool} ('{ToolPackage.Command} help space') -, each call answered as the verb answers it, of the files as they are then. The graph is loaded once, at the first call. To give it to Claude Code, type in the checkout:");
        builder.AppendLine();
        builder.AppendLine($"  {CodebaseGraphServer.Registration}");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "It serves the checkout it is started in, or the one -C names, and is given alone. Standard output holds the protocol and nothing else; what the command says goes to standard error. A call whose client gives a progressToken is told of as it runs, by the files read of how many. "
            + "A line that is no message is answered with JSON-RPC's error, a call that fails with why, and the server goes on. Between calls it holds the graph in memory, and gives back what an edit's compiling took. It ends once its input is closed, which stops a call still running.");

        return builder.ToString();
    }
}
