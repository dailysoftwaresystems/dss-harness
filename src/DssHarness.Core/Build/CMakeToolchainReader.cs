using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Text;

namespace DssHarness.Core.Build;

/// <summary>One compiler CMake configured a build with, for one language.</summary>
/// <param name="Language">The language as CMake names it: <c>C</c>, <c>CXX</c>, or another it reports.</param>
/// <param name="Id">CMake's own id for the compiler, such as <c>GNU</c>, <c>Clang</c> or <c>MSVC</c>.</param>
/// <param name="Version">The compiler's version as CMake reports it; empty where it reported none.</param>
/// <remarks>Wherever it is read back - a ledger's line among them (<see cref="Execution.LedgerDocument"/>) - each member must be there, as every release that wrote one wrote each.</remarks>
public sealed record CompilerFact([property: JsonRequired] string Language, [property: JsonRequired] string Id, [property: JsonRequired] string Version);

/// <summary>
/// A compiler as CMake's record of identifying it names it: what every configure of the build directory
/// after the first builds with, since CMake identifies a cached compiler once.
/// </summary>
/// <param name="Language">The language, as CMake names it: <c>C</c> or <c>CXX</c>.</param>
/// <param name="Id">CMake's id for the compiler, such as <c>MSVC</c> or <c>GNU</c>; empty where it identified none.</param>
/// <param name="Version">The version CMake identified it as; empty where it recorded none.</param>
/// <param name="Program">The compiler CMake runs: the whole path its record names, or empty where it names none.</param>
/// <param name="Arguments">
/// The words CMake runs it with before any of its own - the compiler a launcher such as ccache is given,
/// where the launcher is what was named - as the record keeps them.
/// </param>
/// <param name="MsvcOptions">Whether it takes MSVC's options, as cl and clang-cl do, rather than GCC's.</param>
public sealed record IdentifiedCompiler(
    string Language,
    string Id,
    string Version,
    string Program,
    IReadOnlyList<string> Arguments,
    bool MsvcOptions);

/// <summary>What CMake said about the compilers it configured a build with.</summary>
/// <param name="Compilers">One per language it identified a compiler for.</param>
/// <param name="Unread">
/// Why it said nothing, where it said nothing: no answer, or one this build cannot read.
/// </param>
public sealed record CompilerReading(IReadOnlyList<CompilerFact> Compilers, string? Unread)
{
    /// <summary>
    /// The languages CMake's answer lists without identifying their compiler, each with why, to end a
    /// sentence: the resource compiler it lists on Windows, which it never identifies, and any language
    /// whose identification could not be read where CMake keeps it, or could not be tied to the answer.
    /// </summary>
    public IReadOnlyDictionary<string, string> Unidentified { get; init; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>The version of CMake that answered, where it is older than the least whose builds are read (<see cref="CMakeToolchainReader.Oldest"/>).</summary>
    public string? TooOld { get; init; }

    /// <summary>A reading that found nothing, and why.</summary>
    /// <param name="why">Why, to end a sentence.</param>
    public static CompilerReading None(string why) => new([], why);
}

/// <summary>
/// A configure asked which compilers it resolves, with the answers its build directory already held
/// then: what that configure answers is whatever is there afterwards and was not before.
/// </summary>
/// <param name="AnsweredBefore">The file API answers the build directory held before the configure, by file name.</param>
public sealed record CompilerQuestion(IReadOnlySet<string> AnsweredBefore);

/// <summary>A compiler CMake configured a build with that is not the one its toolchain declares.</summary>
/// <param name="Language">The language, as the toolchain's <c>compilerId</c> spells it.</param>
/// <param name="Declared">The id it declares.</param>
/// <param name="Found">The compiler CMake identified.</param>
public sealed record CompilerContradiction(string Language, string Declared, CompilerFact Found);

/// <summary>A program CMake's build makes, with the files it is compiled from (<see cref="CMakeToolchainReader.Programs"/>).</summary>
/// <param name="Target">The target that makes it, as its <c>CMakeLists.txt</c> names it.</param>
/// <param name="File">The program, whole, as CMake names it to a test's command.</param>
/// <param name="Sources">Each file it is compiled from, whole, once: its own, and those of each object library whose objects it is linked of - never a static or a shared library's.</param>
public sealed record CMakeProgram(string Target, string File, IReadOnlyList<string> Sources)
{
    /// <summary>
    /// Each library of the build its link names, static or shared, in the order it does, what a shared one links kept on that one
    /// (<see cref="CMakeLibrary.Links"/>): what one is made of is the program's only as far as the program refers to it.
    /// </summary>
    public IReadOnlyList<CMakeLibrary> Links { get; init; } = [];

    /// <summary>Each library of the build CMake says it depends on otherwise than by being built after it, and that no word of its link names: whether it is linked is not told.</summary>
    public IReadOnlyList<CMakeLibrary> Unnamed { get; init; } = [];
}

/// <summary>What a library is to the programs of its build (<see cref="CMakeLibrary"/>).</summary>
public enum CMakeLibraryKind
{
    /// <summary>A static library: of it a program holds the objects it refers to, and no other.</summary>
    Static,

    /// <summary>A shared library: loaded whole with each program that links it.</summary>
    Shared,

    /// <summary>A module library: no program links it, and one that runs may open it.</summary>
    Module,
}

/// <summary>A library CMake's build makes (<see cref="CMakeProgram.Links"/>).</summary>
/// <param name="Target">The target that makes it.</param>
/// <param name="Sources">Each file it is compiled from, whole, once, those of its object libraries among them.</param>
public sealed record CMakeLibrary(string Target, IReadOnlyList<string> Sources)
{
    /// <summary>What it is to the programs of the build.</summary>
    public CMakeLibraryKind Kind { get; init; }

    /// <summary>The libraries of the build its own link names, in the order it does, kept once however many programs link it; none of a static one, which no link makes.</summary>
    public IReadOnlyList<CMakeLibrary> Links { get; init; } = [];

    /// <summary>Those it depends on that no word of its link names, as a program's are (<see cref="CMakeProgram.Unnamed"/>).</summary>
    public IReadOnlyList<CMakeLibrary> Unnamed { get; init; } = [];
}

/// <summary>The programs CMake's build makes (<see cref="CMakeToolchainReader.Programs"/>).</summary>
/// <param name="Made">Each program; none where <paramref name="Why"/> says why that is not told.</param>
/// <param name="Why">Why the programs are not told, as a sentence that names what would tell them; null where they are.</param>
public sealed record CMakePrograms(IReadOnlyList<CMakeProgram> Made, string? Why)
{
    /// <summary>Nothing told, for <paramref name="why"/>.</summary>
    /// <param name="why">Why, as a sentence.</param>
    public static CMakePrograms Untold(string why) => new([], why);

    /// <summary>Every static, shared and module library of the build, whether a program links it or none does.</summary>
    public IReadOnlyList<CMakeLibrary> Libraries { get; init; } = [];
}

/// <summary>The compilers a leg built with, as its line in a ledger names them.</summary>
public static class CompilerFacts
{
    /// <summary>Each compiler of <paramref name="compilers"/> that is not the one toolchain <paramref name="toolchainName"/> declares for its language.</summary>
    /// <param name="config">The whole configuration.</param>
    /// <param name="toolchainName">The leg's toolchain.</param>
    /// <param name="compilers">The compilers CMake identified.</param>
    public static IReadOnlyList<CompilerContradiction> Contradictions(HarnessConfig config, string toolchainName, IReadOnlyList<CompilerFact> compilers)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(toolchainName);
        ArgumentNullException.ThrowIfNull(compilers);

        return !config.Toolchains.TryGetValue(toolchainName, out var toolchain) ? [] :
        [
            .. toolchain.CompilerId
                .Select(declared => (Declared: declared, Found: compilers.FirstOrDefault(compiler => string.Equals(compiler.Language, declared.Key, StringComparison.OrdinalIgnoreCase))))
                .Where(each => each.Found is { } found && !string.Equals(found.Id, each.Declared.Value, StringComparison.OrdinalIgnoreCase))
                .Select(each => new CompilerContradiction(each.Declared.Key, each.Declared.Value, each.Found!)),
        ];
    }

    /// <summary>
    /// What a build CMake configured as <paramref name="reading"/> says has to answer for against the
    /// compilerId its toolchain declares, and for the CMake that configured it, or <see langword="null"/> where it answers for nothing.
    /// </summary>
    /// <param name="config">The whole configuration.</param>
    /// <param name="toolchainName">The leg's toolchain.</param>
    /// <param name="reading">What CMake reported about the configure.</param>
    /// <remarks>
    /// A CMake older than the least whose builds are read fails the leg, whatever its toolchain declares.
    /// A compiler CMake configured the build with that is not the one declared fails the leg: the
    /// build would compile with it, and every verdict after that describes a compiler nobody chose.
    /// A language CMake identified no compiler for is not a pass: the declaration asked for a fact
    /// nothing established - a misspelled language is never
    /// answered, and one CMake lists with no id this build can tie to its answer is no id to hold it
    /// to - so the leg is unwitnessed, naming why for each. Asked of a build that configures, and of a test run
    /// against a directory it did not configure, which holds the binaries to the same rule.
    /// </remarks>
    public static ReachedVerdict? HeldTo(HarnessConfig config, string toolchainName, CompilerReading reading)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(toolchainName);
        ArgumentNullException.ThrowIfNull(reading);

        if (reading.TooOld is { } older)
        {
            return ReachedVerdict.Of(
                LegVerdict.Failed,
                $"CMake {older} configured this build, and {CMakeToolchainReader.Oldest} is the least whose builds are read: install CMake "
                + $"{CMakeToolchainReader.Oldest} or a later one, where the leg finds it first");
        }

        if (!config.Toolchains.TryGetValue(toolchainName, out var toolchain) || toolchain.CompilerId.Count == 0)
        {
            return null;
        }

        var contradicted = Contradictions(config, toolchainName, reading.Compilers)
            .Select(each => $"{each.Language} with {each.Found.Id}{(each.Found.Version.Length > 0 ? " " + each.Found.Version : string.Empty)}, not {each.Declared}")
            .ToList();
        var unanswered = toolchain.CompilerId.Keys
            .Where(language => !reading.Compilers.Any(compiler => string.Equals(compiler.Language, language, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        if (contradicted.Count > 0)
        {
            return ReachedVerdict.Of(
                LegVerdict.Failed,
                $"CMake configured this build with another compiler than toolchain '{toolchainName}' declares: "
                + $"{string.Join("; ", contradicted)}. Name the compiler the toolchain means under its env or "
                + "cacheVars, where the host starts that one");
        }

        if (unanswered.Count == 0)
        {
            return null;
        }

        // A language CMake's answer does not list, and one it lists without identifying its compiler,
        // are different facts: the second is one CMake enabled, and only its compiler's identity is missing.
        var listed = unanswered.Where(reading.Unidentified.ContainsKey).ToList();
        var unlisted = unanswered.Except(listed, StringComparer.OrdinalIgnoreCase).ToList();
        var said = new List<string>();

        if (unlisted.Count > 0)
        {
            said.Add($"CMake named none for {(unlisted.Count == unanswered.Count ? Pronoun(unlisted) : ReportText.Listed(unlisted, "and"))}"
                + (reading.Unread is { } why ? $": {why}" : string.Empty));
        }

        said.AddRange(listed.Select(language =>
            $"CMake identified none for {(unanswered.Count == 1 ? "it" : language)}: {reading.Unidentified[language]}"));

        return ReachedVerdict.Of(
            LegVerdict.Unwitnessed,
            $"toolchain '{toolchainName}' declares the compiler for {ReportText.Listed(unanswered, "and")}, and "
            + $"{string.Join("; ", said)}; nothing established which compiler this build used") with { Lacks = BuildLacks.Compiler };

        static string Pronoun(List<string> languages) => languages.Count == 1 ? "it" : "them";
    }

    /// <summary>
    /// <paramref name="compilers"/> as one mark - <c>compiler: MSVC 19.51.36231 (C, CXX)</c> - or
    /// <see langword="null"/> where there are none.
    /// </summary>
    /// <param name="compilers">What CMake reported.</param>
    /// <remarks>
    /// One entry per compiler rather than per language, in the order CMake reported the first
    /// language each serves: C and C++ from one MSVC are one compiler, and naming it twice would
    /// suggest two.
    /// </remarks>
    public static string? Describe(IReadOnlyList<CompilerFact> compilers)
    {
        ArgumentNullException.ThrowIfNull(compilers);

        if (compilers.Count == 0)
        {
            return null;
        }

        var named = compilers
            .GroupBy(compiler => (compiler.Id, compiler.Version))
            .Select(group => $"{group.Key.Id}{(group.Key.Version.Length > 0 ? " " + group.Key.Version : string.Empty)} "
                + $"({string.Join(", ", group.Select(compiler => compiler.Language))})");

        return "compiler: " + string.Join(", ", named);
    }
}

/// <summary>
/// Asks CMake which compilers it configured a build directory with, and which files it read to, through
/// its file API, and reads the answers back.
/// </summary>
/// <remarks>
/// <para>
/// The compilers CMake resolved, not the ones a toolchain names: resolved by CMake, a name can reach
/// another compiler than the one it names - how a leg named msvc built with MinGW's gcc on every run.
/// The query is a file the build directory keeps, so every configure answers it, with the
/// <c>toolchains-v1</c> object; and, beside it, the ones for the files it
/// read and for what it has built, with the <c>cmakeFiles-v1</c> and <c>codemodel-v2</c> objects.
/// </para>
/// <para>
/// That answer holds what the top-level directory holds, so a language only a subdirectory enables -
/// C, where a C++ project fetches a dependency whose <c>project()</c> declares C and C++ - comes
/// without the id and the version CMake identified in that subdirectory alone: with its compiler's
/// path where CMake caches one, and under a Visual Studio generator, which caches none, without even
/// that. CMake keeps each language's identification once for the whole build directory, in
/// <c>CMakeFiles/&lt;its version&gt;/CMake&lt;language&gt;Compiler.cmake</c>, which enabling the
/// language in any directory loads - the file its configure log's "The C compiler identification is
/// MSVC" is written from - so a language the answer names no id for is identified from that record.
/// </para>
/// <para>
/// The record is held to the answer, because it can be a later configure's: one that identifies the
/// compiler again - given another, or run with <c>--fresh</c> - rewrites it, and one that then fails
/// writes no answer, which leaves the last one's beside a record of a compiler that built nothing
/// there. So the record must name the compiler the answer names, where the answer names one - the
/// program CMake makes of it, since the answer keeps a toolchain file's value as written: a list's first
/// item, a path tidied as CMake tidies it, a name alone found as a program. Measured with CMake 3.29 and
/// 4.3: MSVC through Ninja and through Visual Studio 18 2026, gcc on Windows and on Linux, toolchain
/// files naming the compiler each way the comparison lists, and a configure that failed after
/// identifying the compiler again.
/// </para>
/// <para>
/// Never by when either was written. A host whose clock steps forward for a moment stamps a file ahead
/// of one written after it - on a consumer's WSL host, two files written a fraction of a second apart
/// came out dated 24 seconds apart, just before a configure whose own record came out dated after its
/// answer - and a phase that starts and ends outside the step measures no drift, so no step anybody
/// detected marks which dates are wrong. Read for the configure that wrote it, the record can be no
/// later configure's: <see cref="Ask"/> tells that configure's answer from every earlier one, and
/// nothing configures between it and the reading. Read for a directory a leg did not configure, a later
/// configure is told apart by what CMake leaves of it: one that identified another program by the
/// program the record names, and one that failed, whatever it identified, by the error index CMake 4
/// writes in place of an answer - kept beside the last answer, where a configure that answers removes
/// every one before it, measured with CMake 4.3. A configure before CMake 4 that failed leaves nothing
/// of itself there, and its record is read as it names it, held to the program the answer names: a
/// date would tell it apart only on a clock that holds, which no verdict can rest on.
/// </para>
/// </remarks>
public sealed partial class CMakeToolchainReader(IFileSystem fileSystem, IHostPlatform platform)
{
    /// <summary>The least CMake whose builds are read: Ubuntu 24.04's. A build an older one configured fails, naming it.</summary>
    internal static readonly Version Oldest = new(3, 28);

    /// <summary>What CMake calls the question of which compilers it resolved, and its answer.</summary>
    private const string Toolchains = "toolchains-v1";

    /// <summary>What CMake calls the question of which files it read, and its answer.</summary>
    private const string Files = "cmakeFiles-v1";

    /// <summary>What CMake calls the question of what it has built, and its answer.</summary>
    private const string Built = "codemodel-v2";

    /// <summary>Where each question is a file of its name, relative to a build directory.</summary>
    private const string QueryRelativeDirectory = ".cmake/api/v1/query";

    /// <summary>Where CMake writes its answers, relative to a build directory.</summary>
    public const string ReplyRelativeDirectory = ".cmake/api/v1/reply";

    /// <summary>
    /// A line of CMake's record of identifying a language's compiler: <c>set(CMAKE_C_COMPILER_ID "MSVC")</c>,
    /// the name and the value CMake wrote between the quotes.
    /// </summary>
    private static readonly Regex RecordedSetting = LinearRegex.Compile(@"^\s*set\((?<name>CMAKE_\w+)\s+""(?<value>.*)""\)\s*$");

    private readonly IFileSystem _fileSystem = fileSystem;

    /// <summary>
    /// Says the system ninja runs a build on, which a manifest is read for (<see cref="NinjaManifest.Read"/>), and the system
    /// CMake found a compiler on, whose names it finds a program by (<see cref="SameProgram"/>).
    /// </summary>
    private readonly IHostPlatform _platform = platform;

    /// <summary>
    /// Asks the next configure of <paramref name="buildDirectory"/> which compilers it resolves, which
    /// files it reads and what it has built, noting the answers the directory holds now, so that
    /// configure's own is told apart from them.
    /// </summary>
    /// <param name="buildDirectory">The build directory, which need not exist yet.</param>
    /// <remarks>
    /// A configure that fails writes no answer about the compilers - CMake 4 writes an error index in
    /// its place - and leaves the last successful configure's where it was: read as the newest, that
    /// answer named a leg whose configure failed after the compiler changed by the compiler before.
    /// Told apart by what was there before rather than by the times in the names, which a clock that
    /// stepped back would reorder.
    /// </remarks>
    public CompilerQuestion Ask(string buildDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(buildDirectory);

        foreach (var question in new[] { Toolchains, Files, Built })
        {
            var query = Path.Combine(Relative(buildDirectory, QueryRelativeDirectory), question);

            if (!_fileSystem.FileExists(query))
            {
                _fileSystem.CreateDirectory(Path.GetDirectoryName(query)!);
                _fileSystem.WriteAllTextAtomic(query, string.Empty, CancellationToken.None);
            }
        }

        return new CompilerQuestion(Answers(buildDirectory).ToHashSet(StringComparer.Ordinal));
    }

    /// <summary>
    /// The compilers a configure of <paramref name="buildDirectory"/> resolved, one per language it
    /// identified one for, or why it said nothing: the configure <paramref name="asked"/> asked, or,
    /// without it, the last one that answered.
    /// </summary>
    /// <param name="buildDirectory">The build directory.</param>
    /// <param name="asked">
    /// What <see cref="Ask"/> noted before the configure being read; only an answer written since is
    /// that configure's. Left out, the newest answer is read, for a leg running against a directory
    /// it did not configure itself.
    /// </param>
    /// <remarks>
    /// Read from the newest index, whose name sorts last - the file API's own rule, since an index is
    /// named for the moment it was written. No stepped clock reorders two of them: measured with CMake
    /// 4.3, a configure that answers removes every answer before it, and one that fails keeps the last
    /// beside an error index of its own. A language the answer names with no id is identified from
    /// CMake's own record of it, as the remarks on this class say. One CMake identified nowhere, such as
    /// the resource compiler it lists on Windows, is not one this build can be held to: it is left out
    /// of the compilers rather than read as a mismatch, and named among the unidentified, with why.
    /// </remarks>
    public CompilerReading Read(string buildDirectory, CompilerQuestion? asked = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(buildDirectory);

        var replies = Relative(buildDirectory, ReplyRelativeDirectory);

        try
        {
            var written = Answers(buildDirectory)
                .Where(name => asked is null || !asked.AnsweredBefore.Contains(name))
                .Order(StringComparer.Ordinal)
                .ToList();

            var index = written.LastOrDefault(name => name.StartsWith(IndexPrefix, StringComparison.Ordinal));

            // What CMake 4 writes in place of an answer when a configure fails. Beside an answer, it is a
            // configure since that answer, as one that answers removes every error index before it; never
            // beside an answer a configure this build asked wrote, which writes one or the other.
            var failed = written.LastOrDefault(name => name.StartsWith(ErrorPrefix, StringComparison.Ordinal));

            if (index is null)
            {
                // What CMake wrote in its place when the configure failed, where it wrote that much.
                return failed is not null
                    ? CompilerReading.None(Error(Path.Combine(replies, failed)))
                    : CompilerReading.None(asked is null
                        ? "CMake wrote no file API answer there, as where no build of the leg configured it"
                        : $"this configure wrote no file API answer, which every CMake from version {Oldest} does");
            }

            var indexFile = Path.Combine(replies, index);

            var indexDocument = JsonDepth.ParseDocument(_fileSystem.ReadAllText(indexFile));

            // The version that answered, under which CMake keeps its record of each language it identified.
            var version = VersionIn(indexDocument);

            if (version is not null && Version.TryParse(version.Split('-')[0], out var answered) && answered < Oldest)
            {
                return CompilerReading.None($"CMake {version} answered, and {Oldest} is the least whose answer is read") with { TooOld = version };
            }

            if (!indexDocument.RootElement.TryGetProperty("reply", out var reply)
                || !reply.TryGetProperty(Toolchains, out var answer))
            {
                return CompilerReading.None("CMake's file API index holds no answer about the compilers");
            }

            if (answer.TryGetProperty("error", out var error))
            {
                return CompilerReading.None($"CMake answered that it could not say: {error.GetString()}");
            }

            if (!answer.TryGetProperty("jsonFile", out var jsonFile) || jsonFile.GetString() is not { Length: > 0 } name)
            {
                return CompilerReading.None("CMake's answer about the compilers names no file");
            }

            var file = Path.Combine(replies, name);

            if (!_fileSystem.IsFileOrUnlooked(file))
            {
                return CompilerReading.None($"CMake's answer about the compilers names '{name}', which is not there");
            }

            var toolchains = JsonDepth.ParseDocument(_fileSystem.ReadAllText(file));

            if (!toolchains.RootElement.TryGetProperty("toolchains", out var list) || list.ValueKind != JsonValueKind.Array)
            {
                return CompilerReading.None($"'{name}' lists no toolchains");
            }

            var compilers = new List<CompilerFact>();
            var unidentified = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (var toolchain in list.EnumerateArray())
            {
                if (Text(toolchain, "language") is not { } language)
                {
                    continue;
                }

                // A missing compiler object reads as one naming nothing, as an empty one does.
                var compiler = toolchain.TryGetProperty("compiler", out var named) ? named : default;

                if (Text(compiler, "id") is { } id)
                {
                    compilers.Add(new CompilerFact(language, id, Text(compiler, "version") ?? string.Empty));
                    continue;
                }

                var (fact, why) = Recorded(buildDirectory, version, language, Text(compiler, "path"), failed);

                if (fact is not null)
                {
                    compilers.Add(fact);
                }
                else
                {
                    unidentified[language] = why!;
                }
            }

            return new CompilerReading(compilers, compilers.Count == 0 ? "CMake identified no compiler" : null) { Unidentified = unidentified };
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is JsonException or InvalidOperationException)
        {
            // Nothing CMake wrote is taken on trust: an answer this build cannot read says nothing
            // about the compiler, and is reported as that rather than as any compiler at all.
            return CompilerReading.None($"CMake's file API answer could not be read: {ex.Message}");
        }
    }

    /// <summary>
    /// The files the configure <paramref name="asked"/> asked read, whole: each one it includes or finds a
    /// package by, what <c>configure_file</c> is given and <c>try_run</c> compiles, and each its files say
    /// it depends on, wherever it is - but CMake's own, and what it made of the others in the build
    /// directory. <see langword="null"/> where it
    /// did not say, as one that failed does not.
    /// </summary>
    /// <param name="buildDirectory">The build directory.</param>
    /// <param name="asked">What <see cref="Ask"/> noted before the configure: only an answer written since is that configure's; null for the last configure that answered.</param>
    /// <remarks>
    /// Measured with CMake 4.3.2. A file CMake is told nothing of, as one <c>file(READ)</c> or
    /// <c>file(STRINGS)</c> takes alone, is none of them.
    /// </remarks>
    public IReadOnlyList<string>? ConfiguredFrom(string buildDirectory, CompilerQuestion? asked = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(buildDirectory);

        try
        {
            var files = Answer(buildDirectory, Files, asked);

            if (files is null
                || !files.RootElement.TryGetProperty("paths", out var paths)
                || Text(paths, "source") is not { } source
                || !files.RootElement.TryGetProperty("inputs", out var inputs))
            {
                return null;
            }

            return [.. inputs.EnumerateArray()
                .Where(input => !Is(input, "isCMake") && !Is(input, "isGenerated"))
                .Select(input => Text(input, "path"))
                .OfType<string>()
                .Select(path => SpeltPath.WholeOrThrow(path, source))
                .Distinct(StringComparer.Ordinal)];
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is JsonException or InvalidOperationException or ArgumentException)
        {
            return null;
        }

        static bool Is(JsonPart input, string member) => input.TryGetProperty(member, out var value) && value.ValueKind == JsonValueKind.True;
    }

    /// <summary>
    /// What names the last configure of <paramref name="buildDirectory"/> that answered, or the one <paramref name="asked"/> asked alone where it is given: each writes an index of a name
    /// of its own; <see langword="null"/> where none did.
    /// </summary>
    internal string? Answered(string buildDirectory, CompilerQuestion? asked = null)
        => Answers(buildDirectory)
            .Where(name => name.StartsWith(IndexPrefix, StringComparison.Ordinal) && asked?.AnsweredBefore.Contains(name) != true)
            .Max(StringComparer.Ordinal);

    /// <summary>The generator the last configure of <paramref name="buildDirectory"/> that answered wrote for; <see langword="null"/> where none says.</summary>
    internal string? GeneratorOf(string buildDirectory)
        => Answered(buildDirectory) is { } index
            && JsonDepth.ParseDocument(_fileSystem.ReadAllText(Path.Combine(Relative(buildDirectory, ReplyRelativeDirectory), index))).RootElement is var answer
            && answer.TryGetProperty("cmake", out var cmake) && cmake.TryGetProperty("generator", out var generator) ? Text(generator, "name") : null;

    /// <summary>
    /// What <paramref name="question"/>'s answer holds, of the last configure that answered, or of the one
    /// <paramref name="asked"/> asked alone where it is given; <see langword="null"/> where there is none.
    /// </summary>
    private JsonText? Answer(string buildDirectory, string question, CompilerQuestion? asked = null)
    {
        var replies = Relative(buildDirectory, ReplyRelativeDirectory);
        var index = Answered(buildDirectory, asked);

        if (index is null)
        {
            return null;
        }

        var document = JsonDepth.ParseDocument(_fileSystem.ReadAllText(Path.Combine(replies, index)));

        return document.RootElement.TryGetProperty("reply", out var reply)
            && reply.TryGetProperty(question, out var answer)
            && Text(answer, "jsonFile") is { } file
                ? JsonDepth.ParseDocument(_fileSystem.ReadAllText(Path.Combine(replies, file)))
                : null;
    }

    /// <summary>
    /// Why what <paramref name="project"/>'s last build in <paramref name="buildDirectory"/> made is not its leg's alone, as
    /// a sentence that follows another, where it is built with CMake: some of it is outside the build directory, through any
    /// link, or that cannot be read. <see langword="null"/> where all of it is the leg's, and where nothing says.
    /// </summary>
    /// <param name="project">The leg's project.</param>
    /// <param name="treeRoot">The tree the leg is built from.</param>
    /// <param name="buildDirectory">Its build directory.</param>
    /// <param name="others">What else its build makes, or keeps what it makes in, outside that directory.</param>
    /// <remarks>
    /// ctest runs a test's program where CMake has it built, and a build tool asks of one only whether it is newer than
    /// what it is made from. Measured with CMake 4.3.2 and ninja, of two legs whose programs were one file beside the
    /// sources: the debug leg's build left the release leg's there, and its tests passed on that.
    /// </remarks>
    /// <exception cref="UntoldPathException">Where a path it names leads could not be told: never read as spelt.</exception>
    public string? NotKept(ProjectConfig project, string treeRoot, string buildDirectory, IEnumerable<string> others)
    {
        // What says that a project of ExternalProject's has its directories is kept with what says the rest of it.
        const string HasDirectories = "-mkdir";
        const string Rule = ".rule";

        ArgumentNullException.ThrowIfNull(project);
        ArgumentException.ThrowIfNullOrWhiteSpace(treeRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(buildDirectory);
        ArgumentNullException.ThrowIfNull(others);

        try
        {
            var comparison = PathCase.ComparisonOf(PathCase.In(_fileSystem, treeRoot));

            // Each is named from the build directory where it is in it, and otherwise whole. One that is not there was not
            // built: what a fetched project has built only where it is asked for is in the list too. Whether one is there is
            // judged as every filter of what a build made judges it, a link to nothing as itself. Where it would be outside
            // the tree, whether it is there is none of what a build may tell of.
            var outside = Outside(project, buildDirectory, (source, target) => In(target, "artifacts")
                    .Select(artifact => Text(artifact, "path"))
                    .OfType<string>()
                    .Concat(GeneratedBy(source, target)
                        .Where(path => path.EndsWith(HasDirectories + Rule, StringComparison.Ordinal))
                        .Select(path => path[..^Rule.Length])))
                .Where(path => !SpeltPath.Holds(treeRoot, path, comparison) || _fileSystem.OutputStandsAtName(path))
                .Union(others, StringComparer.Ordinal)
                .ToList();

            return outside.Count == 0
                ? null
                : $"its build makes {Names.All(outside)} outside the leg's build directory, where one from clean leaves what "
                    + "it finds, and any other build can make it again: whatever sets CMAKE_RUNTIME_OUTPUT_DIRECTORY, the "
                    + "directory of another kind of output, or one of a project of ExternalProject's, is to name one below "
                    + "CMAKE_BINARY_DIR, with no link on the way that leads out of it";
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is JsonException or InvalidOperationException or KeyNotFoundException or ArgumentException)
        {
            return $"what CMake says its build makes could not be read: {ex.Message.TrimEnd('.')}";
        }
    }

    /// <summary>
    /// The sources <paramref name="project"/>'s last build in <paramref name="buildDirectory"/> generated outside it, whole,
    /// where it is built with CMake: none where nothing says.
    /// </summary>
    /// <param name="project">The leg's project.</param>
    /// <param name="buildDirectory">Its build directory.</param>
    /// <exception cref="UntoldPathException">Where a path it names leads could not be told: never read as none.</exception>
    public IReadOnlyList<string> GeneratedOutside(ProjectConfig project, string buildDirectory)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentException.ThrowIfNullOrWhiteSpace(buildDirectory);

        try
        {
            return Outside(project, buildDirectory, GeneratedBy);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is JsonException or InvalidOperationException or KeyNotFoundException or ArgumentException)
        {
            return [];
        }
    }

    /// <summary>Each source of <paramref name="target"/> that is generated, whole.</summary>
    private static IEnumerable<string> GeneratedBy(string source, JsonPart target)
        => In(target, "sources")
            .Where(one => one.TryGetProperty("isGenerated", out var generated) && generated.ValueKind == JsonValueKind.True)
            .Select(one => Text(one, "path"))
            .OfType<string>()
            .Select(path => SpeltPath.WholeOrThrow(path, source));

    /// <summary>
    /// Every directory the compilers of the CMake build in <paramref name="buildDirectory"/> look in without being told to,
    /// as CMake found when it identified each.
    /// </summary>
    /// <param name="buildDirectory">A directory CMake configured.</param>
    /// <exception cref="IOException">A record of one could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read one.</exception>
    internal IReadOnlyList<string> LooksIn(string buildDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(buildDirectory);

        var records = Path.Combine(buildDirectory, "CMakeFiles");

        return _fileSystem.IsDirectoryOrUnlooked(records)
            ? [.. _fileSystem.EnumerateDirectories(records)
                .SelectMany(version => _fileSystem.EnumerateFiles(version, recursive: false))
                .Where(file => file.EndsWith("Compiler.cmake", StringComparison.Ordinal))
                .SelectMany(file => Implicit.Matches(_fileSystem.ReadAllText(file)))
                .SelectMany(match => match.Groups["directories"].Value.Split(';', StringSplitOptions.RemoveEmptyEntries))
                .Distinct(StringComparer.Ordinal)]
            : [];
    }

    /// <summary>The directories a compiler looks in by itself, as CMake keeps them in its record of it.</summary>
    private static readonly Regex Implicit = LinearRegex.Compile(@"set\(CMAKE_\w+_IMPLICIT_INCLUDE_DIRECTORIES ""(?<directories>[^""]*)""\)");

    /// <summary>
    /// What <paramref name="of"/> says of each target of the build, given where the sources are named from, that is outside
    /// the build directory, through any link, and that a build of <paramref name="project"/> makes: each once, in order. What ninja
    /// builds it says itself, in its manifest, as a target nobody asks for is listed with the rest; with another build
    /// tool, each counts.
    /// </summary>
    private List<string> Outside(ProjectConfig project, string buildDirectory, Func<string, JsonPart, IEnumerable<string>> of)
    {
        var model = Answer(buildDirectory, Built);

        if (model is null || !model.RootElement.TryGetProperty("configurations", out var configurations))
        {
            return [];
        }

        var source = (model.RootElement.TryGetProperty("paths", out var places) ? Text(places, "source") : null) ?? buildDirectory;
        var paths = PathCase.In(_fileSystem, buildDirectory);
        var comparison = PathCase.ComparisonOf(paths);
        var real = new RealPaths(_fileSystem);
        var own = real.Of(buildDirectory);
        var outside = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var file in BuiltOf(buildDirectory, configurations, null)
            .SelectMany(configuration => configuration.GetProperty("targets").EnumerateArray())
            .Select(target => Text(target, "jsonFile"))
            .OfType<string>()
            .Distinct(StringComparer.Ordinal))
        {
            var target = JsonDepth.ParseDocument(
                _fileSystem.ReadAllText(Path.Combine(Relative(buildDirectory, ReplyRelativeDirectory), file)));

            outside.UnionWith(of(source, target.RootElement)
                .Select(path => SpeltPath.WholeOrThrow(path, buildDirectory))
                .Where(path => !SpeltPath.Holds(own, real.Of(path), comparison)));
        }

        // What it does not all say leaves each one counted.
        if (outside.Count > 0 && Made(project, buildDirectory, paths).Files is { } made)
        {
            outside.RemoveWhere(path => !made.Contains(path));
        }

        return [.. outside];
    }

    /// <summary>
    /// Every file a build of <paramref name="project"/> makes in <paramref name="buildDirectory"/>, whole, as ninja's manifest
    /// says it: what the lines building the targets it asks for write. Or why that does not say: another build tool's
    /// directory, one that does not all read, or one no line of which builds them.
    /// </summary>
    /// <param name="project">The leg's project.</param>
    /// <param name="buildDirectory">Its build directory.</param>
    /// <param name="paths">How two paths of it compare.</param>
    private (IReadOnlySet<string>? Files, NinjaManifest? Manifest, string? Why) Made(ProjectConfig project, string buildDirectory, StringComparer paths)
    {
        if (!_fileSystem.IsFileOrUnlooked(Path.Combine(buildDirectory, NinjaDependencyCheck.ManifestFileName)))
        {
            return (null, null, "its generator is not Ninja, whose build files alone say which targets a build makes");
        }

        var manifest = NinjaManifest.Read(_fileSystem, buildDirectory, _platform.Current);

        if (manifest.PassedOver is [var (file, why), ..])
        {
            return (null, null, $"ninja's '{file}' was not read ({why.TrimEnd('.')}), so which targets the build makes is not all told");
        }

        IReadOnlyList<string> asked = project.Targets is { Count: > 0 } targets ? targets : [AllTarget];
        var built = manifest.Closure(asked, ordered: true);

        return built.Count == 0
            ? (null, null, $"no line of ninja's build files builds {Names.All(asked)}")
            : (built
                .Where(line => line.Rule != NinjaManifest.PhonyRule)
                .SelectMany(line => line.Outputs)
                .Select(output => SpeltPath.Whole(output, buildDirectory))
                .OfType<string>()
                .ToHashSet(paths), manifest, null);
    }

    /// <summary>
    /// The file of the target CMake's answer <paramref name="target"/> is of, of those a build makes: its path, as CMake
    /// writes it or, where CMake's name of it is one ninja only stands for another file by, as ninja's build files write
    /// that file. Null for a target the build makes no file of. Where nothing says which file is its own, or whether the
    /// build makes it, the name CMake gives it comes back as <c>Unplaced</c>.
    /// </summary>
    /// <param name="target">CMake's answer of the target.</param>
    /// <param name="buildDirectory">Its build directory.</param>
    /// <param name="made">Every file the build makes, whole.</param>
    /// <param name="manifest">Ninja's build files.</param>
    /// <remarks>
    /// CMake writes a target's name on the disk with its prefix, and that can hold directories: <c>pkg/_core.so</c>, whose
    /// artifact is then <c>lib/pkg/_core.so</c>. A framework's is <c>Foo.framework/Foo</c>, which ninja's build files stand
    /// for the file the link writes, <c>Foo.framework/Versions/A/Foo</c>.
    /// </remarks>
    private static (string? File, string? Unplaced) FileOf(JsonPart target, string buildDirectory, IReadOnlySet<string> made, NinjaManifest manifest)
    {
        if (Text(target, "nameOnDisk") is not { } name)
        {
            return (null, null);
        }

        bool IsMade(string path) => made.Contains(SpeltPath.WholeOrThrow(path, buildDirectory));

        if (OwnArtifact(target) is not { } own)
        {
            List<string> artifacts = [.. In(target, "artifacts").Select(artifact => Text(artifact, "path")).OfType<string>()];

            // Not told which of them is the target's own: a target nobody asks for says nothing by it, where ninja has a
            // line for each and the build runs none of those.
            return (null, artifacts.Count > 0 && artifacts.All(path => manifest.ArtifactOf(path) is { } built && !IsMade(built)) ? null : name);
        }

        return IsMade(own) ? (own, null)
            : manifest.ArtifactOf(own) is not { } stoodFor ? (null, name)
            : (IsMade(stoodFor) ? stoodFor : null, null);
    }

    /// <summary>
    /// The file of each target a build of <paramref name="project"/> makes, as CMake itself named it once it had configured
    /// <paramref name="buildDirectory"/>: what a build that declares no <c>buildOutputs</c> is held to.
    /// </summary>
    /// <param name="project">The leg's project.</param>
    /// <param name="buildDirectory">Its build directory, built.</param>
    /// <param name="asked">
    /// What <see cref="Ask"/> noted before the build's own configure: only an answer written since is read, its own or one of
    /// a configure ninja ran since for a file that changed. Either is of the configure that wrote the manifest beside it, so
    /// the two never speak of different builds; null where the build ran no configure, which then says nothing.
    /// </param>
    /// <remarks>
    /// CMake's model lists every target, one nobody asks for among them (<c>EXCLUDE_FROM_ALL</c>), and says of none whether
    /// a build makes it, which ninja's manifest does: the two are read together, as <see cref="NotKept"/> reads them. Of a
    /// target's artifacts the one its <c>nameOnDisk</c> names is its file (<see cref="FileOf"/>); the rest - a <c>.pdb</c>, an
    /// import library - a link may leave out and pass. A target whose file cannot be told is said, and nothing is told of
    /// the others: a build is never held to a part of what it makes as though it were all. With several configurations in one directory, it is told of the one that is
    /// built there (<see cref="BuiltOf"/>), and nothing where that is not said.
    /// </remarks>
    /// <exception cref="UntoldPathException">Where a path it names leads could not be told: never read as spelt.</exception>
    public BuildMakes Makes(ProjectConfig project, string buildDirectory, CompilerQuestion? asked)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentException.ThrowIfNullOrWhiteSpace(buildDirectory);

        if (asked is null)
        {
            return BuildMakes.Untold("this build ran no configure, so nothing CMake says is of it");
        }

        try
        {
            // What CMake 4 leaves of a configure that failed after the last that answered, whose manifest it may have begun.
            if (Answers(buildDirectory).Any(name => name.StartsWith(ErrorPrefix, StringComparison.Ordinal) && !asked.AnsweredBefore.Contains(name)))
            {
                return BuildMakes.Untold("a configure failed in its build directory after the last one that answered");
            }

            var model = Answer(buildDirectory, Built, asked);

            if (model is null || !model.RootElement.TryGetProperty("configurations", out var configurations))
            {
                return BuildMakes.Untold("this configure did not say what its targets make");
            }

            if (BuiltOf(buildDirectory, configurations, null) is not [var built])
            {
                return BuildMakes.Untold($"its build directory holds {configurations.GetArrayLength()} configurations, and nothing says which of them the build made");
            }

            var (made, manifest, why) = Made(project, buildDirectory, PathCase.In(_fileSystem, buildDirectory));

            if (made is null || manifest is null)
            {
                return BuildMakes.Untold(why!);
            }

            var files = new SortedSet<string>(StringComparer.Ordinal);
            var unplaced = new SortedSet<string>(StringComparer.Ordinal);

            foreach (var file in In(built, "targets").Select(target => Text(target, "jsonFile")).OfType<string>())
            {
                var target = JsonDepth.ParseDocument(_fileSystem.ReadAllText(Path.Combine(Relative(buildDirectory, ReplyRelativeDirectory), file)));

                switch (FileOf(target.RootElement, buildDirectory, made, manifest))
                {
                    case (File: { } makes, _):
                        _ = files.Add(makes);
                        break;
                    case (_, Unplaced: { } name):
                        _ = unplaced.Add(name);
                        break;
                }
            }

            if (unplaced.Count > 0)
            {
                return BuildMakes.Untold($"CMake names targets whose files ninja's build files do not tell ({Names.All([.. unplaced])})");
            }

            return files.Count == 0
                ? BuildMakes.Untold("no target it builds makes a program or a library, by what CMake says of each")
                : new BuildMakes([.. files], null, "CMake");
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is JsonException or InvalidOperationException or KeyNotFoundException or ArgumentException)
        {
            return BuildMakes.Untold($"what CMake says its targets make could not be read: {ex.Message.TrimEnd('.')}");
        }
    }

    /// <summary>
    /// What CMake and its generator's tool say of each file of <paramref name="buildDirectory"/>, by its path from there: its
    /// own where it is one of theirs (<see cref="CMakeBuilds.IsTheToolsOwn"/>); made where ninja's build files say a build of
    /// <paramref name="project"/> makes it - or, with another generator, where it is the file CMake names as a target's own -
    /// and unsaid otherwise, as every file is where neither can be read.
    /// </summary>
    /// <param name="project">The leg's project.</param>
    /// <param name="buildDirectory">Its build directory, built.</param>
    public Func<string, BuiltFileKind> KindsIn(ProjectConfig project, string buildDirectory)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentException.ThrowIfNullOrWhiteSpace(buildDirectory);

        IReadOnlySet<string> made;

        try
        {
            var paths = PathCase.In(_fileSystem, buildDirectory);
            made = Made(project, buildDirectory, paths).Files ?? NamedByCMake(buildDirectory, paths);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is JsonException or InvalidOperationException or KeyNotFoundException or ArgumentException)
        {
            made = new HashSet<string>();
        }

        return path => CMakeBuilds.IsTheToolsOwn(path) ? BuiltFileKind.Own
            : SpeltPath.Whole(path, buildDirectory) is { } whole && made.Contains(whole) ? BuiltFileKind.Made
            : BuiltFileKind.Unsaid;
    }

    /// <summary>The file CMake names as each target's own in <paramref name="buildDirectory"/>, whole, in the configuration built there; none where its model was not answered.</summary>
    private HashSet<string> NamedByCMake(string buildDirectory, StringComparer paths)
    {
        var model = Answer(buildDirectory, Built);
        var named = new HashSet<string>(paths);

        if (model is null)
        {
            return named;
        }

        foreach (var file in (model.RootElement.TryGetProperty("configurations", out var configurations) ? BuiltOf(buildDirectory, configurations, null) : [])
            .SelectMany(configuration => In(configuration, "targets"))
            .Select(target => Text(target, "jsonFile"))
            .OfType<string>()
            .Distinct(StringComparer.Ordinal))
        {
            var target = JsonDepth.ParseDocument(_fileSystem.ReadAllText(Path.Combine(Relative(buildDirectory, ReplyRelativeDirectory), file)));

            if (OwnArtifact(target.RootElement) is { } own && SpeltPath.Whole(own, buildDirectory) is { } whole)
            {
                _ = named.Add(whole);
            }
        }

        return named;
    }

    /// <summary>
    /// Of the <paramref name="configurations"/> CMake answers of <paramref name="buildDirectory"/>, the one <paramref name="asked"/> names, or, where that is null, the one that is built there
    /// (<see cref="CMakeCache.BuiltIn"/>). Each of them where that names none.
    /// </summary>
    private List<JsonPart> BuiltOf(string buildDirectory, JsonPart configurations, string? asked)
    {
        var held = configurations.EnumerateArray().ToList();

        if (held.Count < 2)
        {
            return held;
        }

        asked ??= CMakeCache.BuiltIn(_fileSystem, buildDirectory);
        var named = held.Where(one => string.Equals(Text(one, "name"), asked, StringComparison.OrdinalIgnoreCase)).ToList();
        return named.Count > 0 ? named : held;
    }

    /// <summary>
    /// Of <paramref name="files"/>, those another configuration of <paramref name="buildDirectory"/> makes and the one that is built there does not, each with that other's name: what an earlier build of it left would stand
    /// there. A target's are told by CMake, and what a command of the project's own makes by what its generator writes for each configuration, ninja's or Visual Studio's. One none of these names is not told, and none is where nothing says which
    /// configuration is built.
    /// </summary>
    /// <param name="buildDirectory">The build directory, configured.</param>
    /// <param name="files">The files, whole.</param>
    public (string? Built, IReadOnlyDictionary<string, string> Files) OfAnother(string buildDirectory, IReadOnlyList<string> files)
    {
        ArgumentNullException.ThrowIfNull(files);

        var paths = PathCase.In(_fileSystem, buildDirectory);
        var told = new Dictionary<string, string>(paths);

        try
        {
            if (Answer(buildDirectory, Built) is not { } model || !model.RootElement.TryGetProperty("configurations", out var configurations) || configurations.GetArrayLength() < 2
                || BuiltOf(buildDirectory, configurations, null) is not [var built])
            {
                return (null, told);
            }

            var name = Text(built, "name");
            var generator = CMakeCache.In(_fileSystem, buildDirectory, "CMAKE_GENERATOR")[0];
            var own = ArtifactsOf(built);
            var left = files.Where(file => !own.Contains(file)).ToHashSet(paths);

            // What the built one's own commands make is known first, or what another's do says nothing of it.
            var ownSteps = left.Count == 0 ? null : OwnStepsOf(name, generator);
            left.ExceptWith(ownSteps ?? []);

            foreach (var other in left.Count == 0 ? [] : configurations.EnumerateArray().Where(one => Text(one, "name") != name))
            {
                foreach (var file in ArtifactsOf(other).Concat(ownSteps is null ? [] : OwnStepsOf(Text(other, "name"), generator) ?? []).Where(left.Contains))
                {
                    _ = told.TryAdd(file, Text(other, "name")!);
                }
            }

            return (name, told);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is JsonException or InvalidOperationException or KeyNotFoundException or ArgumentException)
        {
            // Nothing told of any: the build is held to its files being there, as with any other generator.
            return (null, new Dictionary<string, string>(paths));
        }

        // Null where they are not all read: then what the targets say is all that is told.
        IReadOnlyList<string>? OwnStepsOf(string? configuration, string? generator)
        {
            try
            {
                return configuration is null ? null
                    : VisualStudioSteps.Generates(generator) ? [.. VisualStudioSteps.OutputsOf(_fileSystem, buildDirectory, configuration)]
                    : CMakeAdapter.IsNinjaOfSeveral(generator) ? [.. NinjaManifest.MadeBy(_fileSystem, buildDirectory, NinjaManifest.FileOf(configuration), _platform.Current)]
                    : null;
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                return null;
            }
        }

        HashSet<string> ArtifactsOf(JsonPart configuration)
            => In(configuration, "targets").Select(target => Text(target, "jsonFile")).OfType<string>().Distinct(StringComparer.Ordinal)
                .SelectMany(file => In(JsonDepth.ParseDocument(_fileSystem.ReadAllText(Path.Combine(Relative(buildDirectory, ReplyRelativeDirectory), file))).RootElement, "artifacts"))
                .Select(artifact => Text(artifact, "path")).OfType<string>().Select(path => SpeltPath.WholeOrThrow(path, buildDirectory)).ToHashSet(paths);
    }

    /// <summary>
    /// Why tests ctest runs as of <paramref name="configuration"/> would be another build's: <paramref name="buildDirectory"/> holds several configurations, and another is the one built there. Null where it is that one, or none CMake says the
    /// directory holds, which ctest may be told only to choose among its tests.
    /// </summary>
    /// <param name="buildDirectory">The build directory, configured.</param>
    /// <param name="configuration">What ctest's -C names, as written.</param>
    public string? TestsOfAnother(string buildDirectory, string configuration)
    {
        try
        {
            return Answer(buildDirectory, Built) is { } model && model.RootElement.TryGetProperty("configurations", out var configurations) && configurations.GetArrayLength() > 1
                && configurations.EnumerateArray().Any(one => string.Equals(Text(one, "name"), configuration, StringComparison.OrdinalIgnoreCase))
                && BuiltOf(buildDirectory, configurations, null) is [var built] && Text(built, "name") is { } own && !string.Equals(own, configuration, StringComparison.OrdinalIgnoreCase)
                    ? $"ctest was told -C {configuration}, and the build, whose generator '{GeneratorOf(buildDirectory)}' holds several configurations, is of '{own}', so what it tested is another build's; write '-C', '{{{Execution.LegPathNames.BuildType}}}'"
                    : null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is JsonException or InvalidOperationException or KeyNotFoundException or ArgumentException)
        {
            return $"what CMake says of the configurations of its build could not be read, so whether ctest's -C {configuration} is the one built is not known: {ex.Message.TrimEnd('.')}";
        }
    }

    /// <summary>The artifact of <paramref name="target"/>, as CMake answers it, that its <c>nameOnDisk</c> names; null where none is.</summary>
    private static string? OwnArtifact(JsonPart target)
        => Text(target, "nameOnDisk") is { } name
            ? In(target, "artifacts")
                .Select(artifact => Text(artifact, "path"))
                .OfType<string>()
                .FirstOrDefault(path => string.Equals(path, name, StringComparison.Ordinal) || path.EndsWith("/" + name, StringComparison.Ordinal))
            : null;

    /// <summary>
    /// Each program of the CMake build in <paramref name="buildDirectory"/> with the files it is compiled from, as the last
    /// configure that answered says it: what a test's command that names the program runs. A program is linked of each
    /// object library whose objects are among its sources, so those files are its own too; a static or a shared library is
    /// said beside them (<see cref="CMakeProgram.Links"/>), for only what the program refers to of it is the program's, which
    /// its code says. A step for each source and each library a link gives (<see cref="Work.Step"/>).
    /// </summary>
    /// <param name="buildDirectory">The build directory.</param>
    /// <param name="configuration">
    /// The configuration asked for, where the directory holds several and one is named: its programs alone. <see langword="null"/> for that of the one built there (<see cref="BuiltOf"/>). Where nothing says that one, or
    /// the directory holds none of the name, each configuration's, told apart by where each program is.
    /// </param>
    /// <remarks>
    /// Measured with CMake 4.3.2, by Ninja and Ninja Multi-Config: <c>$&lt;TARGET_OBJECTS&gt;</c> and an object library a
    /// program links to list the same object files among the program's sources, named from the source directory, that the
    /// library lists as its artifacts, named from the build directory. A program's link names each library's file, those of the
    /// static libraries it links behind them too, from the build directory - by MinGW Makefiles from its target's own - with
    /// a name of a blank in quotes; a shared library's own libraries are in its own link alone, and one
    /// <c>add_dependencies</c> names is among the dependencies and in no link, the command said by the dependency's backtrace.
    /// On Linux a shared library with a <c>VERSION</c> or a <c>SOVERSION</c> has the artifact <c>libcalc.so</c>, and what links
    /// it names <c>libcalc.so.1</c>: such a word is held to the libraries the target depends on
    /// (<see cref="Unversioned"/>), and one of those that no word names is said (<see cref="CMakeProgram.Unnamed"/>).
    /// </remarks>
    /// <exception cref="UntoldPathException">Where a path it names leads could not be told: never read as spelt.</exception>
    public CMakePrograms Programs(string buildDirectory, string? configuration)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(buildDirectory);

        try
        {
            var model = Answer(buildDirectory, Built);

            if (model is null || !model.RootElement.TryGetProperty("configurations", out var configurations) || !model.RootElement.TryGetProperty("paths", out var places))
            {
                return CMakePrograms.Untold($"CMake said nothing of the programs '{buildDirectory}' makes: a build of the leg configures it asking");
            }

            var source = Text(places, "source") ?? buildDirectory;
            var build = Text(places, "build") ?? buildDirectory;
            var paths = PathCase.In(_fileSystem, buildDirectory);
            var asked = BuiltOf(buildDirectory, configurations, configuration);
            var objects = new Dictionary<string, IReadOnlyList<string>>(paths);
            var libraries = new Dictionary<string, Linked>(paths);
            var byId = new Dictionary<(int Configuration, string Id), Linked>();
            var links = new List<Linked>();

            // A target has one id in every configuration, and a file of its own in each.
            foreach (var (file, configurationAt) in asked
                .SelectMany((one, at) => In(one, "targets").Select(target => (File: Text(target, "jsonFile"), At: at)))
                .Where(one => one.File is not null)
                .DistinctBy(one => one.File, StringComparer.Ordinal))
            {
                Work.Step();

                var target = JsonDepth.ParseDocument(_fileSystem.ReadAllText(Path.Combine(Relative(buildDirectory, ReplyRelativeDirectory), file!)));

                var root = target.RootElement;
                var type = Text(root, "type");

                if (type is not ("EXECUTABLE" or "OBJECT_LIBRARY" or "STATIC_LIBRARY" or "SHARED_LIBRARY" or "MODULE_LIBRARY"))
                {
                    continue;
                }

                IReadOnlyList<string> sources = [.. Work.Each(In(root, "sources")).Select(one => Text(one, "path")).OfType<string>().Select(path => SpeltPath.WholeOrThrow(path, source))];
                var artifacts = In(root, "artifacts").Select(artifact => Text(artifact, "path")).OfType<string>();

                if (type == "OBJECT_LIBRARY")
                {
                    // One list for every object of it: a program linked of them all takes the library's files once.
                    foreach (var artifact in Work.Each(artifacts))
                    {
                        objects[SpeltPath.WholeOrThrow(artifact, build)] = sources;
                    }
                }
                else if (type != "EXECUTABLE")
                {
                    var library = new Linked(Text(root, "name") ?? string.Empty, null, sources, FilesLinked(root), Needed(root))
                    {
                        Configuration = configurationAt,
                        Kind = type switch { "STATIC_LIBRARY" => CMakeLibraryKind.Static, "SHARED_LIBRARY" => CMakeLibraryKind.Shared, _ => CMakeLibraryKind.Module },
                    };

                    links.Add(library);

                    if (library.Kind == CMakeLibraryKind.Module)
                    {
                        continue;
                    }

                    if (Text(root, "id") is { } id)
                    {
                        byId[(configurationAt, id)] = library;
                    }

                    foreach (var artifact in Work.Each(artifacts))
                    {
                        libraries[SpeltPath.WholeOrThrow(artifact, build)] = library;
                    }
                }
                else if (OwnArtifact(root) is { } program)
                {
                    // The name may hold a directory, as one an OUTPUT_NAME gives does; what a link leaves beside it is not it.
                    links.Add(new Linked(Text(root, "name") ?? program, SpeltPath.WholeOrThrow(program, build), sources, FilesLinked(root), Needed(root)) { Configuration = configurationAt });
                }
            }

            // Each library once, and then what each links, which is told of it alone, however many programs link it.
            var linkedBy = links.ToDictionary<Linked, Linked, (List<CMakeLibrary> Links, List<CMakeLibrary> Unnamed)>(one => one, _ => ([], []), ReferenceEqualityComparer.Instance);
            var made = links.Where(one => one.Program is null).ToDictionary<Linked, Linked, CMakeLibrary>(
                one => one,
                one => new CMakeLibrary(one.Target, OwnOf(one.Sources)) { Kind = one.Kind, Links = linkedBy[one].Links, Unnamed = linkedBy[one].Unnamed },
                ReferenceEqualityComparer.Instance);

            // A static library is made by no link: what it needs is in the link of what links it.
            foreach (var one in links.Where(one => one.Program is not null || one.Kind != CMakeLibraryKind.Static))
            {
                var (named, unnamed) = Joined(one);

                linkedBy[one].Links.AddRange(named.Select(library => made[library]));
                linkedBy[one].Unnamed.AddRange(unnamed.Select(library => made[library]));
            }

            return new CMakePrograms([.. links.Where(one => one.Program is not null).Select(one => new CMakeProgram(one.Target, one.Program!, OwnOf(one.Sources)) { Links = linkedBy[one].Links, Unnamed = linkedBy[one].Unnamed })], null)
            {
                Libraries = [.. made.Values],
            };

            // What each target needs otherwise than by being built after it: what CMake says it depends on, but for what a command says that
            // only orders the build.
            IReadOnlyList<string> Needed(JsonPart root)
            {
                var graph = root.TryGetProperty("backtraceGraph", out var told) ? told : default;
                IReadOnlyList<string?> commands = [.. Work.Each(In(graph, "commands")).Select(command => command.ValueKind == JsonValueKind.String ? command.GetString() : null)];
                IReadOnlyList<int?> commandOf = [.. Work.Each(In(graph, "nodes")).Select(node => Number(node, "command"))];

                return
                [
                    .. Work.Each(In(root, "dependencies"))
                        .Where(needed => Number(needed, "backtrace") is not { } at || commandOf.ElementAtOrDefault(at) is not { } command || !OrdersAlone.Contains(commands.ElementAtOrDefault(command) ?? string.Empty))
                        .Select(needed => Text(needed, "id"))
                        .OfType<string>(),
                ];
            }

            // The files a target's link names, each word that is a path or ends with one, whole: from the build directory, and
            // from the target's own, which some generators' links start in.
            IReadOnlyList<(string FromTop, string FromOwn)> FilesLinked(JsonPart root)
            {
                var start = SpeltPath.WholeOrThrow(root.TryGetProperty("paths", out var own) ? Text(own, "build") ?? "." : ".", build);

                return
                [
                    .. (root.TryGetProperty("link", out var link) ? In(link, "commandFragments") : [])
                        .Where(fragment => Text(fragment, "role") == "libraries")
                        .SelectMany(fragment => LinkWord.Matches(Text(fragment, "fragment") ?? string.Empty).Select(word => word.Value.Replace("\"", string.Empty, StringComparison.Ordinal)))
                        .Where(word => word.Length > 0)
                        .Select(word => word[0] == '-' ? word[(word.LastIndexOfAny([',', '=']) + 1)..] : word[0] == '/' ? word[(word.IndexOf(':', StringComparison.Ordinal) + 1)..] : word)
                        .Where(word => word.Length > 0 && word[0] != '-')
                        .Select(word => (SpeltPath.Whole(word, build), SpeltPath.Whole(word, start)))
                        .Where(word => word is (not null, not null))
                        .Select(word => (word.Item1!, word.Item2!)),
                ];
            }

            // The libraries a target's link names, each once, in its order; and those it needs that no word of the link names.
            (IReadOnlyList<Linked> Named, IReadOnlyList<Linked> Unnamed) Joined(Linked target)
            {
                var needed = Work.Each(target.Needs).Select(id => byId.GetValueOrDefault((target.Configuration, id))).OfType<Linked>().ToHashSet<Linked>(ReferenceEqualityComparer.Instance);
                var named = new List<Linked>();
                var met = new HashSet<Linked>(ReferenceEqualityComparer.Instance);

                foreach (var (fromTop, fromOwn) in Work.Each(target.Links))
                {
                    var library = libraries.GetValueOrDefault(fromTop) ?? libraries.GetValueOrDefault(fromOwn)
                        ?? Unversioned(fromTop).Concat(Unversioned(fromOwn)).Select(path => libraries.GetValueOrDefault(path)).OfType<Linked>()
                            .FirstOrDefault(one => one.Kind == CMakeLibraryKind.Shared && needed.Contains(one));

                    if (library is not null && met.Add(library))
                    {
                        named.Add(library);
                    }
                }

                return (named, [.. needed.Where(one => !met.Contains(one))]);
            }

            IReadOnlyList<string> OwnOf(IReadOnlyList<string> sources)
            {
                var own = new List<string>();
                var taken = new HashSet<IReadOnlyList<string>>(ReferenceEqualityComparer.Instance);

                foreach (var path in Work.Each(sources))
                {
                    if (!objects.TryGetValue(path, out var library))
                    {
                        own.Add(path);
                    }
                    else if (taken.Add(library))
                    {
                        own.AddRange(Work.Each(library));
                    }
                }

                return [.. own.Distinct(paths)];
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is JsonException or InvalidOperationException or KeyNotFoundException or ArgumentException)
        {
            return CMakePrograms.Untold($"what CMake says of the programs '{buildDirectory}' makes could not be read: {ex.Message.TrimEnd('.')}");
        }
    }

    /// <summary>
    /// The files CMake may call a shared library's own, whose link names the file at <paramref name="path"/>, the longest first: its
    /// name less each version that may end it - <c>libcalc.so.3.2.1</c> is <c>libcalc.so</c>, and <c>libcalc.3.dylib</c>
    /// <c>libcalc.dylib</c> - and a framework's by the name its versions are linked to, <c>Calc.framework/Calc</c> for
    /// <c>Calc.framework/Versions/A/Calc</c>. A step for each of them.
    /// </summary>
    /// <param name="path">A file a link names, whole.</param>
    private static IEnumerable<string> Unversioned(string path)
    {
        var directory = Path.GetDirectoryName(path) ?? string.Empty;
        var name = Path.GetFileName(path);
        var ending = name.EndsWith(Dylib, StringComparison.Ordinal) ? Dylib : string.Empty;

        for (var at = name.Length - ending.Length; at > 0 && name.LastIndexOf('.', at - 1) is > 0 and var before; at = before)
        {
            Work.Step();
            yield return Path.Combine(directory, name[..before] + ending);
        }

        if (Path.GetDirectoryName(directory) is { } versions && Path.GetFileName(versions) == "Versions" && Path.GetDirectoryName(versions) is { } framework && framework.EndsWith(".framework", StringComparison.Ordinal))
        {
            yield return Path.Combine(framework, name);
        }
    }

    /// <summary>What ends the name of a shared library on macOS, after its version.</summary>
    private const string Dylib = ".dylib";

    /// <summary>The commands that have one target built after another, or run with it built, and link neither to the other.</summary>
    private static readonly IReadOnlySet<string> OrdersAlone = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "add_dependencies", "add_custom_command", "add_custom_target" };

    /// <summary>The number the member <paramref name="member"/> of <paramref name="element"/> is; null where it is none.</summary>
    private static int? Number(JsonPart element, string member)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(member, out var number) && number.ValueKind == JsonValueKind.Number && number.TryGetInt32(out var value) ? value : null;

    /// <summary>A word of a link's part, a blank in quotes no end of it.</summary>
    private static readonly Regex LinkWord = LinearRegex.Compile(@"(?:""[^""]*""|[^\s""])+");

    /// <summary>A target that is linked, or a static library, as its answer says it: its program's file, where it makes one, what it is compiled from, what its link names, and what it needs, by CMake's ids.</summary>
    private sealed record Linked(string Target, string? Program, IReadOnlyList<string> Sources, IReadOnlyList<(string FromTop, string FromOwn)> Links, IReadOnlyList<string> Needs)
    {
        /// <summary>Which of the configurations read it is of.</summary>
        public int Configuration { get; init; }

        /// <summary>What it is, where it is a library.</summary>
        public CMakeLibraryKind Kind { get; init; }
    }

    /// <summary>The target CMake's build builds where none is asked for.</summary>
    private const string AllTarget = "all";

    /// <summary>What the list <paramref name="member"/> of <paramref name="element"/> holds; nothing where there is none.</summary>
    private static IEnumerable<JsonPart> In(JsonPart element, string member)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(member, out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray()
            : [];

    /// <summary>
    /// The C and C++ compilers the next configure of <paramref name="buildDirectory"/> builds with, as
    /// CMake's records of identifying them name them, under the version of CMake that last answered
    /// there; and, for any record that could not be read, why, to end a sentence.
    /// </summary>
    /// <param name="buildDirectory">The build directory.</param>
    /// <remarks>
    /// CMake identifies a cached compiler once, when the directory is first configured, and every
    /// configure after that loads the record: what it names is what builds there, whatever is at its
    /// path now. A directory no configure has answered in comes back with none, as does a language whose
    /// record is not there: nothing was identified that a configure would load. A compiler CMake could
    /// not identify comes back as recorded, with an empty id and version: which compilers can be asked
    /// anything is the asker's to decide, and one of no id it knows is one it never asks, so it is never
    /// one that could not be read. A record missing a line CMake always writes is one that could not.
    /// </remarks>
    public (IReadOnlyList<IdentifiedCompiler> Compilers, IReadOnlyList<string> Unread) Identified(string buildDirectory)
    {
        var (compilers, unread) = Records(buildDirectory);

        return (compilers, [.. unread.Select(record => record.Why)]);
    }

    /// <summary>
    /// What <see cref="Identified"/> reads, each thing that could not be read with the language whose record it is -
    /// <see langword="null"/> where it is CMake's answer as a whole, which says nothing of any language.
    /// </summary>
    private (IReadOnlyList<IdentifiedCompiler> Compilers, IReadOnlyList<(string? Language, string Why)> Unread) Records(string buildDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(buildDirectory);

        string? version;

        try
        {
            version = Answers(buildDirectory)
                .Where(name => name.StartsWith(IndexPrefix, StringComparison.Ordinal))
                .Order(StringComparer.Ordinal)
                .LastOrDefault() is { } index
                ? VersionThatAnswered(Path.Combine(Relative(buildDirectory, ReplyRelativeDirectory), index))
                : null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is JsonException or InvalidOperationException)
        {
            return ([], [(null, $"CMake's file API answer could not be read: {ex.Message.TrimEnd('.')}")]);
        }

        if (version is null)
        {
            return ([], []);
        }

        var compilers = new List<IdentifiedCompiler>();
        var unread = new List<(string? Language, string Why)>();

        foreach (var language in new[] { "C", "CXX" })
        {
            var record = Path.Combine(buildDirectory, "CMakeFiles", version, $"CMake{language}Compiler.cmake");

            try
            {
                if (!_fileSystem.IsFileOrUnlooked(record))
                {
                    continue;
                }

                var settings = Settings(record);

                string? Setting(string suffix) => settings.GetValueOrDefault($"CMAKE_{language}_COMPILER{suffix}");

                // CMake writes these three lines in every such record, each empty where it identified nothing:
                // one missing is a record CMake did not write whole, and none of it can be relied on.
                if (Setting(string.Empty) is not { } program || Setting("_ID") is not { } id || Setting("_VERSION") is not { } identified)
                {
                    unread.Add((language, $"'{record}' lacks a line CMake writes in every record of a compiler: its path, id or version, for {language}"));
                    continue;
                }

                compilers.Add(new IdentifiedCompiler(
                    language,
                    id,
                    identified,
                    program,
                    (Setting("_ARG1") ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries),
                    Setting("_FRONTEND_VARIANT") == "MSVC"));
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                unread.Add((language, $"'{record}' could not be read: {ex.Message.TrimEnd('.')}"));
            }
        }

        return (compilers, unread);
    }

    /// <summary>
    /// Why no build of <paramref name="project"/> identifies a compiler, as a refusal ends; <see langword="null"/> where
    /// one does: a project CMake builds.
    /// </summary>
    /// <param name="project">The leg's project, or <see langword="null"/> for a leg that builds nothing.</param>
    /// <remarks>
    /// The one place that says which legs have a compiler their build identified: a run reads it before any host is
    /// measured, a test before its leg is built, and both once the leg is built - so none of them refuses a leg another
    /// would fill in.
    /// </remarks>
    public static string? IdentifiesNone(ProjectConfig? project)
    {
        if (project is null)
        {
            return "its leg builds nothing, so no build identifies a compiler";
        }

        return BuildAdapters.Find(project.Type) switch
        {
            CMakeAdapter => null,
            { } adapter => Other(adapter.Program),
            null => Other($"'{project.Type}'"),
        };

        string Other(string builder)
            => $"project '{project.Name}' is built by {builder}, which identifies no compiler: only a build CMake configures records one";
    }

    /// <summary>
    /// What the names of a leg's compilers are filled in with ahead of its build: nothing yet, each standing as written,
    /// where the build of <paramref name="project"/> will identify them - and none, saying why, where no build of it does.
    /// </summary>
    /// <param name="project">The leg's project, or <see langword="null"/> for a leg that builds nothing.</param>
    public static LegCompilers BeforeTheBuild(ProjectConfig? project)
        => IdentifiesNone(project) is { } why ? LegCompilers.None(why) : LegCompilers.AheadOfTheBuild;

    /// <summary>
    /// What the names of a leg's compilers are filled in with once <paramref name="project"/> is built in
    /// <paramref name="buildDirectory"/>: what <see cref="Named"/> reads there, read where a line first names one, and
    /// once - or none, saying why, where no build of the project identifies one.
    /// </summary>
    /// <param name="project">The leg's project, or <see langword="null"/> for a leg that builds nothing.</param>
    /// <param name="buildDirectory">The leg's build directory.</param>
    public LegCompilers NamedFor(ProjectConfig? project, string buildDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(buildDirectory);

        return IdentifiesNone(project) is { } why ? LegCompilers.None(why) : LegCompilers.ReadBy(() => Named(buildDirectory));
    }

    /// <summary>
    /// What a line naming the compiler of each language is filled in with for the leg built in
    /// <paramref name="buildDirectory"/>, by the language as CMake names it: the program its record of identifying that
    /// compiler names, as this machine spells a path - or why none fills the name in.
    /// </summary>
    /// <param name="buildDirectory">The leg's build directory.</param>
    /// <remarks>
    /// What built the leg, never what a toolchain declares: read, as <see cref="Identified"/> reads it, from the record
    /// every configure of the directory after the first loads, the one the build's own witness is held to. A compiler
    /// the build runs with words after it - a launcher such as ccache given its compiler, or a compiler given options -
    /// fills no name in: the name is a program alone, and the program alone is not what built the leg, so the two are
    /// named rather than one of them handed over as the whole.
    /// </remarks>
    public IReadOnlyDictionary<string, LegCompiler> Named(string buildDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(buildDirectory);

        var (identified, records) = Records(buildDirectory);
        var named = new Dictionary<string, LegCompiler>(StringComparer.Ordinal);

        foreach (var (_, language) in LegPathNames.Compilers)
        {
            // What could not be read of this language's own record, or of the answer every language's is found by:
            // another language's record that could not be read says nothing of this one.
            List<string> unread = [.. records.Where(record => record.Language is null || string.Equals(record.Language, language, StringComparison.Ordinal)).Select(record => record.Why)];

            named[language] = identified.FirstOrDefault(compiler => string.Equals(compiler.Language, language, StringComparison.Ordinal)) switch
            {
                null when unread.Count > 0 => LegCompiler.None($"which {language} compiler its build identified could not be read: {ReportText.Apart(unread)}"),
                null => LegCompiler.None($"its build identified no {language} compiler: '{buildDirectory}' holds no record of CMake identifying one"),
                { Program: var program } when string.IsNullOrWhiteSpace(program) || program.Contains('\0', StringComparison.Ordinal)
                    => LegCompiler.None($"CMake's record of its build's {language} compiler names no program"),
                { Arguments.Count: > 0 } launched => LegCompiler.None(
                    $"its build runs its {language} compiler as '{launched.Program}' followed by '{string.Join(' ', launched.Arguments)}' - a launcher "
                    + "given a compiler, or a compiler given options - while the name is filled in with a program alone, which would "
                    + "start something other than what built the leg. Take those words out of the toolchain's compiler, or write the "
                    + "line's program and words as they are"),
                { } compiler => LegCompiler.Of(AsThisMachineSpells(compiler.Program)),
            };
        }

        return named;
    }

    /// <summary>
    /// <paramref name="program"/> as this machine spells a path, where it is a whole one here: CMake writes a path with
    /// '/' on every system, and a run line is handed the leg's directories as its machine spells them. One that is no
    /// whole path here is handed over as its record names it.
    /// </summary>
    private static string AsThisMachineSpells(string program)
        => Path.IsPathFullyQualified(program) ? SpeltPath.ByName(program) : program;

    /// <summary>
    /// What <paramref name="buildDirectory"/> was last configured with, where <paramref name="project"/>
    /// is built with CMake; <see langword="null"/> otherwise.
    /// </summary>
    /// <param name="project">The leg's project.</param>
    /// <param name="buildDirectory">Its build directory.</param>
    /// <remarks>
    /// For a leg that runs against a build it does not make itself, such as <c>test --no-build</c>:
    /// its verdict is about binaries the last configure's compilers produced.
    /// </remarks>
    public CompilerReading? Configured(ProjectConfig? project, string buildDirectory)
        => project is not null && BuildAdapters.Find(project.Type) is CMakeAdapter
            ? Read(buildDirectory)
            : null;

    /// <summary>The first word of an index CMake writes when a configure answered.</summary>
    private const string IndexPrefix = "index-";

    /// <summary>The first word of the index CMake 4 writes in its place when a configure failed.</summary>
    private const string ErrorPrefix = "error-";

    /// <summary>The answers <paramref name="buildDirectory"/> holds, by file name: every index, and every error index.</summary>
    private IEnumerable<string> Answers(string buildDirectory)
    {
        var replies = Relative(buildDirectory, ReplyRelativeDirectory);

        return _fileSystem.IsDirectoryOrUnlooked(replies)
            ? _fileSystem.EnumerateFiles(replies, recursive: false)
                .Select(Path.GetFileName)
                .OfType<string>()
                .Where(name => (name.StartsWith(IndexPrefix, StringComparison.Ordinal) || name.StartsWith(ErrorPrefix, StringComparison.Ordinal))
                    && Path.GetExtension(name) == ".json")
            : [];
    }

    /// <summary>The version of CMake that wrote the index at <paramref name="indexFile"/>, or <see langword="null"/> where it names none.</summary>
    private string? VersionThatAnswered(string indexFile)
    {
        var index = JsonDepth.ParseDocument(_fileSystem.ReadAllText(indexFile));

        return VersionIn(index);
    }

    /// <summary>The version of CMake an index names, under which CMake keeps its record of each language it identified.</summary>
    private static string? VersionIn(JsonText index)
        => index.RootElement.TryGetProperty("cmake", out var cmake) && cmake.TryGetProperty("version", out var version)
            ? Text(version, "string")
            : null;

    /// <summary>
    /// The settings a record of identifying a compiler holds, by name: each <c>set(NAME "value")</c> line's
    /// name and the value between its quotes.
    /// </summary>
    private Dictionary<string, string> Settings(string record)
    {
        var settings = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var line in _fileSystem.ReadAllText(record).Split('\n'))
        {
            // A line CRLF ends keeps its '\r', which the pattern's closing spaces take.
            if (RecordedSetting.Match(line) is { Success: true } setting)
            {
                settings[setting.Groups["name"].Value] = setting.Groups["value"].Value;
            }
        }

        return settings;
    }

    /// <summary>Why a configure CMake answered with an error index said nothing about the compilers.</summary>
    private string Error(string file)
    {
        var document = JsonDepth.ParseDocument(_fileSystem.ReadAllText(file));

        return document.RootElement.TryGetProperty("reply", out var reply)
            && reply.TryGetProperty("toolchains-v1", out var answer)
            && answer.TryGetProperty("error", out var error)
            && error.ValueKind == JsonValueKind.String
            ? $"CMake answered that it could not say: {error.GetString()}"
            : "the configure failed, and CMake's answer names no reason";
    }

    /// <summary>
    /// <paramref name="language"/>'s compiler as CMake's own record of identifying it names it, for an
    /// answer that names no id for it - or, where that record does not identify it, why, to end a sentence.
    /// </summary>
    /// <param name="buildDirectory">The build directory.</param>
    /// <param name="version">The CMake version that answered, whose directory holds the record; <see langword="null"/> where its index named none.</param>
    /// <param name="language">The language, as CMake names it.</param>
    /// <param name="path">The compiler the answer names for it, as the top-level directory spells it; <see langword="null"/> where it names none.</param>
    /// <param name="failedSince">
    /// The error index a configure that failed since the answer left beside it, by file name; <see langword="null"/> where none did.
    /// </param>
    /// <remarks>
    /// Held to the answer, as the remarks on this class say: to the compiler it names, where it names
    /// one, and to no configure having failed since it - never to when either was written.
    /// </remarks>
    private (CompilerFact? Fact, string? Why) Recorded(string buildDirectory, string? version, string language, string? path, string? failedSince)
    {
        var answered = $"its answer names {(path is null ? "no compiler" : $"'{path}'")} for {language} and no id, and";

        if (version is null)
        {
            return (null, $"{answered} its index names no CMake version, which its record of identifying {language}'s compiler is kept under");
        }

        var record = Path.Combine(buildDirectory, "CMakeFiles", version, $"CMake{language}Compiler.cmake");
        var of = $"{answered} its record of identifying {language}'s compiler, '{record}',";

        try
        {
            if (!_fileSystem.IsFileOrUnlooked(record))
            {
                return (null, $"{of} is not there");
            }

            var settings = Settings(record);

            if (settings.GetValueOrDefault($"CMAKE_{language}_COMPILER_ID") is not { Length: > 0 } id)
            {
                return (null, $"{of} names no id either");
            }

            if (path is not null)
            {
                if (settings.GetValueOrDefault($"CMAKE_{language}_COMPILER") is not { Length: > 0 } recorded)
                {
                    return (null, $"{of} names no compiler");
                }

                if (!SameProgram(path, recorded, _platform.Current))
                {
                    return (null, $"{of} names '{recorded}', another compiler");
                }
            }

            if (failedSince is not null)
            {
                return (null, $"{of} can be a later configure's: CMake's '{failedSince}' says one failed since that answer");
            }

            return (new CompilerFact(language, id, settings.GetValueOrDefault($"CMAKE_{language}_COMPILER_VERSION") ?? string.Empty), null);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // Fails as unidentified, never as any compiler: a record this build cannot read says nothing.
            return (null, $"{of} could not be read: {ex.Message.TrimEnd('.')}");
        }
    }

    /// <summary>
    /// Whether <paramref name="recorded"/>, the compiler a record names, is the one <paramref name="answered"/>
    /// names, as CMake makes a compiler of what a toolchain file sets: the first item of a list, the rest of
    /// which are its arguments; a path, tidied of <c>.</c>, <c>..</c> and doubled separators
    /// (<see cref="PlatformPaths.Tidied"/>); and a name alone, found as a program. Each is read as
    /// <paramref name="system"/> reads it, never as this process's own system does: where it is Windows, at either
    /// separator, and a name alone with <c>.com</c> or <c>.exe</c> after it too.
    /// </summary>
    /// <remarks>
    /// The answer keeps what the toolchain file set, and the record what CMake made of it, in
    /// <c>Modules/CMakeDetermineCompiler.cmake</c>: measured with CMake 3.29 and 4.3, a toolchain file's
    /// <c>C:\Strawberry\c\bin\gcc.exe</c>, <c>C:/Strawberry/c/bin/../bin/gcc.exe</c>,
    /// <c>c:/Strawberry/c/bin//gcc.exe</c>, <c>C:/Strawberry/c/bin/gcc.exe;-m64</c>, <c>gcc</c> and
    /// <c>x86_64-w64-mingw32-gcc-13.2.0</c> left each as written in the answer and the file it tidied or
    /// found in the record, in the case written. Both sides are tidied, as a CMake that tidies nothing
    /// leaves the two alike.
    /// </remarks>
    /// <param name="answered">The compiler the answer names, as the toolchain file set it.</param>
    /// <param name="recorded">The compiler CMake's record of identifying the language names.</param>
    /// <param name="system">The system CMake found the compiler on, as the platform seam says it.</param>
    private static bool SameProgram(string answered, string recorded, PlatformId system)
    {
        // The list's first item. Off Windows, CMake splits the value at ':' as well, reading it as a search
        // path; a compiler's path holding one is left whole here, since CMake could not find that compiler.
        var program = answered.Split(';')[0];

        // A NUL names no file, and no path holding one can be tidied.
        if (program.Contains('\0', StringComparison.Ordinal) || recorded.Contains('\0', StringComparison.Ordinal))
        {
            return false;
        }

        var windows = system == PlatformId.Windows;

        if (SpeltPath.LastNameOn(program, windows) != program)
        {
            return string.Equals(PlatformPaths.Tidied(program, windows), PlatformPaths.Tidied(recorded, windows), StringComparison.Ordinal);
        }

        var file = SpeltPath.LastNameOn(recorded, windows);

        return string.Equals(program, file, StringComparison.Ordinal)
            || (windows
                && (string.Equals($"{program}.com", file, StringComparison.Ordinal) || string.Equals($"{program}.exe", file, StringComparison.Ordinal)));
    }

    /// <summary>A string member's value, or <see langword="null"/> where it is absent, not a string, or empty.</summary>
    private static string? Text(JsonPart element, string member)
        => element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(member, out var value)
            && value.ValueKind == JsonValueKind.String
            && value.GetString() is { Length: > 0 } text
            ? text
            : null;

    private static string Relative(string buildDirectory, string relative)
        => Path.Combine(buildDirectory, relative.Replace('/', Path.DirectorySeparatorChar));
}
