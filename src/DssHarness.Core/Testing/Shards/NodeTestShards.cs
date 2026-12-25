using System.Text;
using System.Text.RegularExpressions;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Text;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// The tests of Node's own runner (<c>node --test</c>) in shards, each file a unit: the files are found as Node finds them,
/// by their names under where it starts, given by their paths, and read back from a report a reporter of ours writes through
/// Node's own <c>--test-reporter</c> hook. It is known by <c>node</c> given <c>--test</c> among its own options, before
/// any file: Node's options end at the first argument that is none.
/// </summary>
/// <remarks>
/// <para>
/// Measured with Node.js 22.12.0 (<c>fixtures/shards/node</c>); its default patterns read from its own source (<see cref="Found"/>).
/// Node lists nothing without running: where its command names no file it takes every <c>.js</c>, <c>.cjs</c> and
/// <c>.mjs</c> below where it starts named <c>test</c>, or whose name ends in <c>.test</c>, <c>-test</c> or <c>_test</c> or
/// begins with <c>test-</c>, or that lies at any depth below a directory named <c>test</c> - a helper there is a test file
/// too - never one whose path holds a name that begins with <c>.</c>, and never below <c>node_modules</c>; on a Windows or a
/// macOS leg the names with a wildcard in Node's pattern whatever the case of their letters, <c>test.js</c> and the directory
/// <c>test</c> as written; and a <c>.ts</c>, <c>.mts</c> and <c>.cts</c> of those names too where it strips TypeScript's
/// types (<see cref="Typed"/>). The files are found here by the same names; a file named on the command line is taken as it
/// is, and a pattern is refused, for it would be guessed at. A shard's file whose path begins with <c>-</c> or <c>@</c> is
/// given from <c>./</c>, which names the same file, so Node never reads one as an option of its own; and from Node 21.0.0,
/// which reads each file it is given as a pattern of its glob, each character of the path that pattern reads as more than
/// itself is given as the class of it alone (<see cref="GivenAs"/>), and a path no pattern names alone is refused as the
/// files are listed (<see cref="UnnamedBecause"/>). Each file runs in a process of its own, and a file that holds
/// no test is reported as one test named by the file, which is the file's.
/// </para>
/// <para>
/// No reporter of Node's names a test's file - the <c>junit</c> reporter's class is <c>test</c> for every test, TAP's top
/// level is the <c>describe</c> suites - so the strategy gives it a reporter of its own (<see cref="ShardReporters.Node"/>),
/// by a <c>file:</c> URL (a bare path is refused on Windows), which writes the shape jest's reporter writes, with each
/// test's file, once at its end where <c>--test-reporter-destination</c> names; beside it, the reporter Node's whole run
/// prints with where its output is no terminal - <c>tap</c> below 23.0.0, <c>spec</c> from it, by the version the Node that
/// runs says (<see cref="ConsoleReporterOf"/>) - prints to the console, so the success pattern is matched as it is on the
/// whole run. A shard's files that one command line cannot hold are given over as many runs as hold them, each
/// with its own report. What chooses tests among a file's (<c>--test-only</c>, <c>--test-name-pattern</c>,
/// <c>--test-skip-pattern</c>, <c>--test-shard</c>), what does not end (<c>--watch</c>), what runs every file in one process
/// (<c>--experimental-test-isolation=none</c>) and the reporter options are refused before anything is built. A file Node
/// cannot find ends 1, so a unit the listing named and the run lost is red, never a pass.
/// </para>
/// </remarks>
public sealed class NodeTestShards : ITestShardStrategy
{
    /// <summary>What a run's report is called where the leg's command names none of its own.</summary>
    public const string ReportName = "node-reporter.json";

    /// <summary>What the reporter is written as, beside a shard's results directory.</summary>
    private const string ReporterFile = ".reporter.mjs";

    private const string Program = "node";

    private const string Test = "--test";
    private const string ReporterOption = "--test-reporter";
    private const string Destination = "--test-reporter-destination";

    /// <summary>The directory Node never takes a test file from below, as a segment of a path with <c>/</c> or <c>\</c>.</summary>
    private const string Modules = "node_modules";

    /// <summary>The directory, and the file's name without its ending, Node takes a file by wherever it is.</summary>
    private const string TestName = "test";

    /// <summary>Node's own reporter of what the whole run prints where its output is no terminal, below 23.0.0.</summary>
    private const string Tap = "tap";

    /// <summary>Node's own reporter of what the whole run prints from 23.0.0, whatever its output is.</summary>
    private const string Spec = "spec";

    /// <summary>The first major version of Node whose whole run prints with <see cref="Spec"/> where its output is no terminal.</summary>
    private const int SpecByDefault = 23;

    /// <summary>Where a reporter of Node's prints to the console.</summary>
    private const string Console = "stdout";

    private static readonly string[] Endings = [".js", ".cjs", ".mjs"];

    /// <summary>What Node's runner takes beside <see cref="Endings"/> where Node strips TypeScript's types.</summary>
    private static readonly string[] TypeScriptEndings = [".ts", ".mts", ".cts"];

    /// <summary>What has Node strip TypeScript's types, and so take its files as tests too: the second implies the first.</summary>
    private static readonly string[] TypeScript = ["--experimental-strip-types", "--experimental-transform-types"];

    /// <summary>What has Node strip no types, and so take no TypeScript file as a test.</summary>
    private const string NoTypeScript = "--no-experimental-strip-types";

    /// <summary>The first Node of the 22 line that strips TypeScript's types where it is told nothing of it.</summary>
    private static readonly Version StripsIn22 = new(22, 18, 0);

    /// <summary>The first Node past the 22 line that strips TypeScript's types where it is told nothing of it, and every one after.</summary>
    private static readonly Version Strips = new(23, 6, 0);

    /// <summary>What <c>node --version</c> says.</summary>
    private static readonly Regex VersionLine = LinearRegex.Compile(@"^v(?<version>\d+\.\d+\.\d+)$");

    /// <summary>The first major version of Node whose runner reads each file it is given as a pattern of its glob.</summary>
    private const int GlobsFrom = 21;

    /// <summary>
    /// What a pattern of Node's glob reads as more than the character it is: a wildcard, a class's start, and the <c>(</c>
    /// an extglob begins with after <c>!</c>, <c>?</c>, <c>+</c>, <c>*</c> or <c>@</c> (<see cref="GivenAs"/>).
    /// </summary>
    private static readonly System.Buffers.SearchValues<char> Globbed = System.Buffers.SearchValues.Create("*?[(");

    private static readonly IReadOnlySet<string> NodeFlags = RunnerOptions.Set(
        "--test --no-warnings --warnings --enable-source-maps --source-maps --experimental-vm-modules --experimental-strip-types "
        + "--no-experimental-strip-types --experimental-transform-types --experimental-json-modules --trace-warnings --trace-uncaught "
        + "--abort-on-uncaught-exception --disallow-code-generation-from-strings --test-force-exit --test-only --watch "
        + "--watch-preserve-output --test-update-snapshots --inspect-brk --no-deprecation");

    private static readonly RunnerOptions Options = new()
    {
        EndsAtTarget = true,
        Flags = NodeFlags,
        Valued = RunnerOptions.Set(
            "-r --require --import --loader --experimental-loader -C --conditions --env-file --env-file-if-exists --title --icu-data-dir "
            + "--unhandled-rejections --experimental-default-type --disable-warning --inspect --test-concurrency --test-name-pattern "
            + "--test-skip-pattern --test-shard --test-timeout --test-reporter --test-reporter-destination --experimental-test-isolation "
            + "--watch-path --test-coverage-branches --test-coverage-exclude --test-coverage-functions --test-coverage-include "
            + "--test-coverage-lines"),
        Place = TargetPlace.Path,
    };

    private static readonly Dictionary<string, string> Refused = new(StringComparer.Ordinal)
    {
        ["--test-only"] = "with which it runs only the tests marked only, and a shard is given whole files",
        ["--test-name-pattern"] = "with which it chooses tests inside their files again in each shard",
        ["--test-skip-pattern"] = "with which it passes over tests inside their files again in each shard",
        ["--test-shard"] = "which splits its tests again in each shard",
        ["--watch"] = "with which it does not end",
        ["--watch-path"] = "with which it does not end",
        ["--experimental-test-isolation"] = "with which it runs every file in one process, and the report names no file",
        ["--test-reporter"] = "with which it names a reporter of its own, and each shard is given the one that writes its report",
        ["--test-reporter-destination"] = "with which it names where its reporter writes, and each shard is given its own",
        ["--test-update-snapshots"] = "with which it writes the snapshots the tests compare with",
    };

    /// <inheritdoc/>
    public string Runner => "node --test";

    /// <inheritdoc/>
    public IReadOnlyList<string> Frameworks => [Codebase.CodeTestFrameworks.Node];

    /// <inheritdoc/>
    public bool Matches(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        return GivesTest(tests.Command);
    }

    /// <summary>
    /// Whether <paramref name="command"/> starts Node.js and gives it <c>--test</c> among its own options: those before the
    /// first word that is none - its script, which every word after is handed to, or the first file <c>--test</c> runs -
    /// each that takes a value with it. Read no further: no word after them is Node's own.
    /// </summary>
    private static bool GivesTest(TestCommand command)
    {
        if (!IsNode(command.Program))
        {
            return false;
        }

        var arguments = command.Arguments;

        for (var at = 0; at < arguments.Count; at++)
        {
            var argument = arguments[at];

            if (argument == Test)
            {
                return true;
            }

            if (argument is "--" or "-" || !argument.StartsWith('-'))
            {
                return false;
            }

            at += !argument.Contains('=', StringComparison.Ordinal) && Options.Valued.Contains(argument) ? 1 : 0;
        }

        return false;
    }

    /// <inheritdoc/>
    public string? Problem(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        if (StartOf(tests.Command) is not { } words)
        {
            return "its args are not node --test with its files after Node's own options";
        }

        var pattern = words.Targets.FirstOrDefault(target => target.IndexOfAny("*?".ToCharArray()) >= 0);

        return words.UnclearProblem
            ?? words.Refused(Refused)
            ?? (pattern is null ? null : $"its args name the pattern '{pattern}', and the files are found here by name as Node finds them: give the files, or none");
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The Node that runs is asked its version once (<see cref="VersionAsync"/>), on the leg's own machine beside its listing,
    /// which says the reporter its whole run prints with and whether it reads each file it is given as a pattern - both kept
    /// in the listing's <see cref="TestListing.About"/>, the reporter then the version, for each shard - and, where no option
    /// says, whether TypeScript's files are tests. A file no pattern of that Node names alone is refused, naming why.
    /// </remarks>
    public async Task<TestListing> ListAsync(SplitTests tests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var words = StartOf(tests.Command)!;
        var version = await VersionAsync(tests, cancellationToken).ConfigureAwait(false);
        var files = words.Targets.Count > 0
            ? Named(tests, words.Targets)
            : Found(tests, Typed(tests, words, version) ? [.. Endings, .. TypeScriptEndings] : Endings);

        if (files.Select(file => (File: file, Why: UnnamedBecause(file, version))).FirstOrDefault(unnamed => unnamed.Why is not null) is { Why: not null } unnamed)
        {
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"node --test would be given '{unnamed.File}', and Node {version.ToString(3)} reads each file it is given as a pattern, {unnamed.Why}: no argument names that file alone. No test was run.");
        }

        return new TestListing(new SourceFiles(tests.Files, tests.Start).Units(files), ConsoleReporterOf(version), version.ToString(3));

        // The files the command names, each as it is given, where it is a file.
        static IReadOnlyList<string> Named(SplitTests tests, IReadOnlyList<string> targets)
        {
            foreach (var target in targets)
            {
                if (!tests.Files.IsFileOrRaise(Path.GetFullPath(target, tests.Start)))
                {
                    throw new HarnessException(HarnessExit.CommandFailed, $"node --test is told to test '{target}', which is no file below where the tests start. No test was run.");
                }
            }

            return targets;
        }
    }

    /// <summary>
    /// Every file below where the tests start that Node takes by its name, as Node 22.12.0 finds them where its command names
    /// none, from its own source: the default pattern <c>**/{test,test/**/*,test-*,*[._-]test}.{js,mjs,cjs}</c> and TypeScript's
    /// endings beside them where it strips types (<c>lib/internal/test_runner/utils.js</c> lines 56-61), globbed by
    /// <c>createTestFileList</c> with <c>node_modules</c> excluded by its name (<c>lib/internal/test_runner/runner.js</c> lines
    /// 109-118) through Node's own <c>Glob</c> (<c>lib/internal/fs/glob.js</c>): its matchers are made with
    /// <c>nocase: isWindows || isMacOS</c> and <c>nocaseMagicOnly: true</c> (lines 220-226), so a segment with a wildcard -
    /// <c>test-*.js</c>, <c>*[._-]test.js</c>, the <c>*.js</c> below <c>test/</c> - is matched whatever the case of its ASCII letters
    /// on a Windows or a macOS leg, while a plain one - <c>test.js</c>, the directory <c>test</c> - stays the text it is (the
    /// minimatch it bundles keeps a segment with no wildcard a string under <c>nocaseMagicOnly</c>, <c>AST.toMMPattern</c>),
    /// compared with <c>===</c> (<c>Pattern.test</c>); and its walk of <c>**</c> passes over every entry whose name begins with
    /// <c>.</c> and the excluded one (line 351), so it never enters such a directory nor takes such a file. The lines are
    /// 22.12.0's; 23.5.0's source says each alike. A directory reached through a link is not walked here, as no walk of this
    /// tool's goes through one.
    /// </summary>
    /// <param name="tests">The leg's tests.</param>
    /// <param name="endings">The endings of the files Node takes.</param>
    private static IReadOnlyList<string> Found(SplitTests tests, IReadOnlyList<string> endings)
    {
        var folded = PlatformNames.Same(tests.Platform, PlatformNames.Windows) || PlatformNames.Same(tests.Platform, PlatformNames.MacOs);
        var found = new List<string>();
        var directories = new Stack<(string Path, bool BelowTest)>([(tests.Start, false)]);

        while (directories.TryPop(out var directory))
        {
            foreach (var file in tests.Files.EnumerateFiles(directory.Path, recursive: false))
            {
                Work.Step();

                if (IsTestFile(Path.GetFileName(file), directory.BelowTest, endings, folded))
                {
                    found.Add(PathContainment.Forward(Path.GetRelativePath(tests.Start, file)));
                }
            }

            foreach (var below in tests.Files.EnumerateDirectories(directory.Path))
            {
                Work.Step();

                var name = Path.GetFileName(below);

                if (!Passed(name) && !tests.Files.IsLink(below))
                {
                    directories.Push((below, directory.BelowTest || name == TestName));
                }
            }
        }

        return [.. found.Order(StringComparer.Ordinal)];
    }

    /// <summary>Whether Node's walk passes over an entry of the name <paramref name="name"/>: one that begins with <c>.</c>, and <c>node_modules</c>.</summary>
    private static bool Passed(string name) => name.StartsWith('.') || name == Modules;

    /// <summary>
    /// Whether Node takes the file <paramref name="name"/> by its name (<see cref="Found"/>): below a directory named
    /// <c>test</c>, any of its endings; else named <c>test</c> and an ending as written, or <c>test-</c> and more, or more and
    /// <c>.test</c>, <c>_test</c> or <c>-test</c>, before an ending - those with a wildcard, whatever the case of their ASCII
    /// letters where <paramref name="folded"/>. Never one Node's walk passes over.
    /// </summary>
    /// <param name="name">The file's name.</param>
    /// <param name="belowTest">Whether a directory named <c>test</c> is above it, below where the tests start.</param>
    /// <param name="endings">The endings of the files Node takes.</param>
    /// <param name="folded">Whether the leg is a Windows or a macOS one, where Node matches a segment with a wildcard so.</param>
    internal static bool IsTestFile(string name, bool belowTest, IReadOnlyList<string> endings, bool folded)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(endings);

        if (Passed(name))
        {
            return false;
        }

        // test.js and its like: a plain segment, the text it is.
        if (endings.Any(ending => name.Length == TestName.Length + ending.Length && name.StartsWith(TestName, StringComparison.Ordinal) && name.EndsWith(ending, StringComparison.Ordinal)))
        {
            return true;
        }

        if (endings.FirstOrDefault(ending => name.Length > ending.Length && Alike(name.AsSpan(name.Length - ending.Length), ending)) is not { } ending)
        {
            return false;
        }

        var stem = name.AsSpan(0, name.Length - ending.Length);
        var dashed = $"{TestName}-";

        return belowTest
            || (stem.Length >= dashed.Length && Alike(stem[..dashed.Length], dashed))
            || (stem.Length > TestName.Length && Alike(stem[^TestName.Length..], TestName) && stem[^(TestName.Length + 1)] is '.' or '_' or '-');

        // A segment with a wildcard is a regular expression of JavaScript's, case-blind where folded: an ASCII letter of it alone
        // matches a letter of the other case, for no letter beyond ASCII folds to one within it.
        bool Alike(ReadOnlySpan<char> written, string pattern) => folded ? Ascii.EqualsIgnoreCase(written, pattern) : written.SequenceEqual(pattern);
    }

    /// <summary>
    /// What the Node that runs is, by its version, asked of it once (<c>node --version</c>): what decides the reporter its whole
    /// run prints with (<see cref="ConsoleReporterOf"/>) and, where no option says, whether it takes TypeScript's files as tests
    /// (<see cref="Typed"/>).
    /// </summary>
    /// <param name="tests">The leg's tests.</param>
    /// <param name="cancellationToken">Stops the asking.</param>
    /// <exception cref="HarnessException">Node did not say its version.</exception>
    private static async Task<Version> VersionAsync(SplitTests tests, CancellationToken cancellationToken)
    {
        var answer = await tests.Ask(tests.Command with { Arguments = ["--version"] }, cancellationToken).ConfigureAwait(false);

        if (answer.ExitCode != 0 || VersionLine.Match(answer.Output.Trim()) is not { Success: true } line)
        {
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"node did not say which version it is - {answer.Said} - which says the reporter its whole run prints with, whether it reads "
                + "each file it is given as a pattern, and whether it takes TypeScript's files as tests. No test was run.");
        }

        return Version.Parse(line.Groups["version"].Value);
    }

    /// <summary>
    /// The reporter Node prints a run with where it is given none, its output being no terminal, as the whole run's is: in
    /// 22.12.0 <c>kDefaultReporter = process.stdout.isTTY ? 'spec' : 'tap'</c>, so <c>tap</c>; in 23.5.0
    /// <c>kDefaultReporter = 'spec'</c> whatever its output is (<c>lib/internal/test_runner/utils.js</c> line 127 of each, read in
    /// its own source). The change of what every run prints is semver-major, which Node ships in a major version alone, never
    /// in a minor or a patch one: 22.12.0 reads <c>tap</c> and 23.5.0 <c>spec</c>, so the change is in no 22 and came with
    /// 23.0.0, the one major version between them - reasoned from those two versions read, as 23.0.0's own source was not.
    /// </summary>
    /// <param name="version">The Node that runs.</param>
    internal static string ConsoleReporterOf(Version version)
    {
        ArgumentNullException.ThrowIfNull(version);

        return version.Major >= SpecByDefault ? Spec : Tap;
    }

    /// <summary>
    /// What Node <paramref name="version"/> is given the file at <paramref name="path"/> - from where the tests start, with
    /// <c>/</c> between - as, so it takes that file alone: from 21.0.0 its runner hands each file it is given to its glob
    /// (<c>createTestFileList</c>, <c>lib/internal/test_runner/runner.js</c>), whose matchers minimatch makes
    /// (<c>lib/internal/fs/glob.js</c>, read in 22.12.0, which bundles minimatch 10.0.1), so each of <c>* ? [ (</c> is
    /// written as the class of its one character, <c>[*]</c>: minimatch 10.0.1's <c>parseClass</c>
    /// (<c>src/brace-expressions.ts</c>) reads a class of one character as that character alone, and no pattern of it as
    /// magic, so no case is folded; its parser (<c>src/ast.ts</c>) begins an extglob only at one of <c>! ? + * @</c> right
    /// before a <c>(</c>, and reads what a class holds as text. A <c>]</c> outside a class, and a <c>!</c> or a <c>#</c>
    /// that begins it - Node's glob says <c>nonegate</c> and <c>nocomment</c> - are each themselves. Below 21.0.0 the path
    /// is given as it is.
    /// </summary>
    /// <param name="path">The file, as the listing names it.</param>
    /// <param name="version">The Node that runs, as it said.</param>
    internal static string GivenAs(string path, Version version)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(version);

        if (version.Major < GlobsFrom || path.AsSpan().IndexOfAny(Globbed) < 0)
        {
            return path;
        }

        var given = new StringBuilder(path.Length + 8);

        foreach (var character in path)
        {
            if (Globbed.Contains(character))
            {
                given.Append('[').Append(character).Append(']');
            }
            else
            {
                given.Append(character);
            }
        }

        return given.ToString();
    }

    /// <summary>
    /// Why no pattern of Node <paramref name="version"/>'s glob names the file at <paramref name="path"/> alone; null where one
    /// does (<see cref="GivenAs"/>): from 21.0.0 its glob gives minimatch <c>windowsPathsNoEscape</c>, which reads each
    /// <c>\</c> as <c>/</c> before anything else, so no character is escaped by one, and minimatch hands the whole pattern
    /// to brace-expansion wherever a <c>{</c> stands before a <c>}</c> (<c>braceExpand</c>, <c>src/index.ts</c>) before it
    /// reads a class, so no class keeps a brace from it.
    /// </summary>
    /// <param name="path">The file, as the listing names it.</param>
    /// <param name="version">The Node that runs, as it said.</param>
    internal static string? UnnamedBecause(string path, Version version)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(version);

        var open = path.IndexOf('{', StringComparison.Ordinal);

        return version.Major < GlobsFrom ? null
            : path.Contains('\\', StringComparison.Ordinal) ? "which reads each '\\' in it as '/' between names"
            : open >= 0 && path.IndexOf('}', open + 1) > open ? "whose braces it expands before it reads anything else, which no class or escape keeps them from"
            : null;
    }

    /// <summary>
    /// Whether Node takes TypeScript's files as tests too, as its runner's default pattern does where it strips their types
    /// (<c>lib/internal/test_runner/utils.js</c>, read in 22.12.0: <c>.ts</c>, <c>.mts</c> and <c>.cts</c> beside the others,
    /// where <c>--experimental-strip-types</c> holds). The last of <see cref="TypeScript"/> and <see cref="NoTypeScript"/>
    /// given says - in <c>NODE_OPTIONS</c>, which Node reads before its command line, then on the line; where none is, the
    /// Node that runs says by its version: it strips types of itself from 22.18.0 of the 22 line and from 23.6.0 on, read
    /// from Node's releases, not measured.
    /// </summary>
    /// <param name="tests">The leg's tests.</param>
    /// <param name="words">Its command, read as Node's.</param>
    /// <param name="version">The Node that runs.</param>
    private static bool Typed(SplitTests tests, RunnerWords words, Version version)
    {
        bool? said = null;

        foreach (var option in EnvironmentOptions(tests.Variable("NODE_OPTIONS")).Concat(words.Options.Select(option => option.Name)))
        {
            said = TypeScript.Contains(option, StringComparer.Ordinal) ? true : option == NoTypeScript ? false : said;
        }

        return said ?? (version >= Strips || (version.Major == StripsIn22.Major && version >= StripsIn22));
    }

    /// <summary>
    /// The words of <c>NODE_OPTIONS</c>, as Node reads them: apart where a blank stands outside quotes, a <c>"</c> beginning
    /// and ending what is quoted, and a backslash within quotes giving the character after it.
    /// </summary>
    /// <param name="options">What the variable holds; none where it is not set.</param>
    private static IEnumerable<string> EnvironmentOptions(string? options)
    {
        var word = new System.Text.StringBuilder();
        var (quoted, begun) = (false, false);

        for (var at = 0; at < (options?.Length ?? 0); at++)
        {
            var character = options![at];

            if (character == '\\' && quoted && at + 1 < options.Length)
            {
                character = options[++at];
            }
            else if (character == ' ' && !quoted)
            {
                if (begun)
                {
                    yield return word.ToString();
                    (word, begun) = (new System.Text.StringBuilder(), false);
                }

                continue;
            }
            else if (character == '"')
            {
                quoted = !quoted;
                continue;
            }

            word.Append(character);
            begun = true;
        }

        if (begun)
        {
            yield return word.ToString();
        }
    }

    /// <inheritdoc/>
    public IReadOnlyList<ShardRun> Give(SplitTests tests, TestListing listing, IReadOnlyList<TestUnit> units, Func<ShardRun> next)
    {
        ArgumentNullException.ThrowIfNull(tests);
        ArgumentNullException.ThrowIfNull(units);
        ArgumentNullException.ThrowIfNull(next);
        ArgumentOutOfRangeException.ThrowIfZero(units.Count);
        ArgumentNullException.ThrowIfNull(listing);

        // The reporter the whole run prints with, and the version of the Node that listed the files, as it said.
        var (printed, version) = listing.About is [var reporter, var said] && Version.TryParse(said, out var read)
            ? (reporter, read)
            : throw new ArgumentException("A listing of node --test's names the reporter its whole run prints with, then the version of the Node that listed it.", nameof(listing));

        // As many runs as hold the files, each with its own report, and Node's own report of the whole run on its console.
        return GivenText.Runs(
            Runner,
            units,
            unit => Options.Placed(GivenAs(unit.Given!, version)),
            GivenText.RoomOf(tests.Command),
            files =>
            {
                var run = next();
                var report = Path.Combine(run.Results, ReportName);
                var reporter = ShardReporters.UrlOf(ShardReporters.Write(tests.Files, run, ShardReporters.Node, ReporterFile));

                return run with
                {
                    Command = run.Command with
                    {
                        Arguments = StartOf(run.Command)!.With(
                            [$"{ReporterOption}={printed}", $"{Destination}={Console}", $"{ReporterOption}={reporter}", $"{Destination}={report}"],
                            [.. files]),
                    },
                    Report = ShardReports.At(tests, report),
                };
            });
    }

    /// <inheritdoc/>
    public IEnumerable<string> ListedAs(ReportedTest test) => SourceFiles.ListedAs(test);

    /// <inheritdoc/>
    public IEnumerable<TestUnit> Holding(TestListing listing, AffectedTest test) => SourceFiles.Holding(listing, test);

    /// <inheritdoc/>
    /// <remarks>A unit that names no file (<see cref="SourceFiles.MayHold"/>): a test whose file no unit is, no unit holds.</remarks>
    public IEnumerable<UntoldUnit> MayHold(TestListing listing, UntoldAsk ask) => SourceFiles.MayHold(listing);

    /// <summary>
    /// The command's own arguments read as Node's, where it is <c>node</c> with options and files; null where its program is
    /// another or an argument no set names takes what follows it.
    /// </summary>
    /// <param name="command">The command.</param>
    private static RunnerWords? StartOf(TestCommand command)
        => IsNode(command.Program)
            ? Options.Read([.. command.Arguments.Where(argument => argument != "--")])
            : null;

    /// <summary>Whether <paramref name="program"/> is Node.js's, by its name or its path, as the one reading of a program's name reads it (<see cref="ProgramTable.IsNamed"/>).</summary>
    private static bool IsNode(string program) => ProgramTable.IsNamed(program, Program);
}
