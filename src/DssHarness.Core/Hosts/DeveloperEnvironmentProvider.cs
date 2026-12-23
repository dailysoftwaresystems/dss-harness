using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Hosts;

/// <summary>Which developer environment a leg's run was set up with.</summary>
/// <param name="Name">The environment, as <c>developerEnvironments</c> names it.</param>
/// <param name="InstallationPath">The Visual Studio instance it came from.</param>
/// <param name="InstallationVersion">That instance's version, as its installer reports it.</param>
/// <param name="ToolsVersion">The C++ tools version it set up, as <c>VCToolsVersion</c> says.</param>
/// <param name="Architecture">
/// What vcvarsall.bat was asked for: <c>amd64</c> for a leg built for the machine's own processor, or
/// the two joined, such as <c>amd64_arm64</c>, to cross-compile.
/// </param>
/// <remarks>Wherever it is read back - a ledger's line among them (<see cref="Execution.LedgerDocument"/>) - each member must be there, as every release that wrote one wrote each.</remarks>
public sealed record DeveloperEnvironmentFact(
    [property: JsonRequired] string Name,
    [property: JsonRequired] string InstallationPath,
    [property: JsonRequired] string InstallationVersion,
    [property: JsonRequired] string ToolsVersion,
    [property: JsonRequired] string Architecture)
{
    /// <summary>The fact as a leg's line names it.</summary>
    public string Describe()
        => $"developer environment: {Name} (Visual Studio {InstallationVersion}, MSVC {ToolsVersion}, {Architecture})";
}

/// <summary>A developer environment set up for one leg, or why it could not be.</summary>
/// <remarks>
/// Made by its two factories and nothing else, so it is one or the other: set up, with the instance
/// it came from, or failed, with why. What it set is frozen, because one setup is handed to every leg
/// sharing its instance, processor and host environment.
/// </remarks>
public sealed class DeveloperEnvironmentSetup
{
    private DeveloperEnvironmentSetup(EnvironmentVariables environment, DeveloperEnvironmentFact? fact, string? failure)
    {
        Environment = environment;
        Fact = fact;
        Failure = failure;
    }

    /// <summary>What it adds to, or changes in, the environment every process of the leg starts with; empty where it failed.</summary>
    public EnvironmentVariables Environment { get; }

    /// <summary>Which instance and tools it came from; <see langword="null"/> where it failed.</summary>
    public DeveloperEnvironmentFact? Fact { get; }

    /// <summary>Why it could not be set up, naming what went wrong; <see langword="null"/> where it was.</summary>
    public string? Failure { get; }

    /// <summary>Whether it could not be set up.</summary>
    [MemberNotNullWhen(true, nameof(Failure))]
    [MemberNotNullWhen(false, nameof(Fact))]
    public bool HasFailed => Failure is not null;

    /// <summary>One set up: what it changed, and where it came from.</summary>
    /// <param name="environment">What it adds to, or changes in, a process's environment.</param>
    /// <param name="fact">Which instance and tools it came from.</param>
    public static DeveloperEnvironmentSetup Ready(IReadOnlyDictionary<string, string> environment, DeveloperEnvironmentFact fact)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(fact);

        return new(new EnvironmentVariables(environment), fact, null);
    }

    /// <summary>One that could not be set up, and why.</summary>
    /// <param name="why">Why, naming what went wrong.</param>
    public static DeveloperEnvironmentSetup Failed(string why)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(why);

        return new(new EnvironmentVariables(), null, why);
    }
}

/// <summary>
/// Sets up a developer environment on the machine that runs the leg: runs the <c>vcvarsall.bat</c> of
/// the Visual Studio instance the survey of this machine found, for the leg's processor and with the
/// MSVC toolset the survey found where the environment names one, and keeps what that changed in the
/// environment - once per environment, instance, toolset, architecture and host environment, however
/// many legs share them.
/// </summary>
/// <remarks>
/// <para>
/// What <c>vcvarsall.bat</c> sets is read from <c>cmd.exe</c> itself, running a batch file the
/// harness writes for the purpose: <c>set</c> before, <c>call vcvarsall.bat</c>, its exit code, and
/// <c>set</c> after, each to a file of its own in UTF-16 (<c>/u</c>), so a path the console's code
/// page cannot spell arrives whole. The instance's path and vcvarsall.bat's arguments - the
/// architecture, and <c>-vcvars_ver=</c> with the toolset where there is one - reach the batch file in
/// its environment rather than in its text, and are expanded only by <c>call</c>'s own, last pass -
/// written <c>%%NAME%%</c>, which the first pass turns into <c>%NAME%</c> - so a path holding
/// <c>%</c>, <c>^</c> or <c>&amp;</c> is used as it is, never expanded twice or read as syntax. This
/// is the one place the harness runs a batch file, which has no interpreter but cmd.exe.
/// </para>
/// <para>
/// vcvarsall.bat can report a failure and exit 0, so its own output is read for its
/// <c>[ERROR</c> lines as well as its exit code, <c>VSCMD_ARG_TGT_ARCH</c> must name the
/// processor asked for - an environment set up for another processor builds code for that one - and
/// <c>VCToolsVersion</c> the toolset asked for, where one was: a build with another is the one the
/// environment names its toolset to keep out.
/// </para>
/// </remarks>
public sealed class DeveloperEnvironmentProvider(
    IHostPlatform platform,
    IProcessRunner processRunner,
    IFileSystem fileSystem,
    IHarnessOutput output,
    TimeProvider? clock = null)
{
    /// <summary>What this reports under.</summary>
    public const string CommandName = "developer-environment";

    /// <summary>What the batch file is given the instance's vcvarsall.bat in.</summary>
    internal const string ScriptVariable = "DSSHARNESS_VCVARSALL";

    /// <summary>
    /// What the batch file is given vcvarsall.bat's arguments in: the architecture, then
    /// <c>-vcvars_ver=</c> and the toolset where one is set up. Only letters, digits and
    /// <c>_ - = .</c> and spaces, so call's expansion of it reads nothing in it as syntax.
    /// </summary>
    internal const string ArgumentsVariable = "DSSHARNESS_VCVARSALL_ARGUMENTS";

    /// <summary>
    /// What has Visual Studio's own batch files send nothing of how they are used. Measured with Visual Studio 2026: a
    /// PowerShell that they start to send it outlives them by nearly three seconds. The log of the capture is where its
    /// errors go, and where that could not be removed, nor could the capture's directory.
    /// </summary>
    internal const string SendsNothingVariable = "VSCMD_SKIP_SENDTELEMETRY";

    /// <summary>
    /// The batch file: each <c>set</c> to its own file beside it, and the exit code redirected first,
    /// so a code of 1 is never read as a redirect of handle 1. The call names its variables with
    /// doubled percent signs, so they are expanded by call's own pass alone; see the remarks above.
    /// </summary>
    internal const string CaptureScript =
        "@echo off\r\n"
        + "set > \"%~dp0before.env\"\r\n"
        + "call \"%%" + ScriptVariable + "%%\" %%" + ArgumentsVariable + "%% > \"%~dp0vcvarsall.log\" 2>&1\r\n"
        + "> \"%~dp0exit.txt\" echo %ERRORLEVEL%\r\n"
        + "set > \"%~dp0after.env\"\r\n";

    private readonly IHostPlatform _platform = platform;
    private readonly IProcessRunner _processRunner = processRunner;
    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly IHarnessOutput _output = output;
    private readonly TimeProvider? _clock = clock;
    private readonly ConcurrentDictionary<(string Name, string Instance, string Toolset, string Architecture, string Over), Lazy<Task<DeveloperEnvironmentSetup>>> _captured = new();

    /// <summary>
    /// Sets up the developer environment <paramref name="name"/> from the instance
    /// <paramref name="found"/> names, for a leg built for <paramref name="processor"/>, over
    /// <paramref name="hostEnvironment"/>.
    /// </summary>
    /// <param name="name">The environment, as <c>developerEnvironments</c> names it.</param>
    /// <param name="found">What the survey of this machine found for it: the instance that is set up.</param>
    /// <param name="processor">The processor the leg is built for.</param>
    /// <param name="hostEnvironment">What the host declares under <c>env</c>, which it is set up over.</param>
    /// <param name="cancellationToken">Stops the setup.</param>
    /// <remarks>
    /// From the survey's answer rather than a look of its own, so the instance and toolset set up are
    /// the ones the survey reported and placed the leg by. One removed since is refused here, by
    /// vcvarsall.bat gone or by vcvarsall.bat itself.
    /// </remarks>
    /// <exception cref="ArgumentException">
    /// <paramref name="found"/> names no instance - a leg is only ever placed where one was found - or
    /// a toolset by what is no toolset's name, which no survey answers.
    /// </exception>
    public Task<DeveloperEnvironmentSetup> SetUpAsync(
        string name,
        DeveloperEnvironmentCheck found,
        string processor,
        IReadOnlyDictionary<string, string> hostEnvironment,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(found);
        ArgumentException.ThrowIfNullOrWhiteSpace(processor);
        ArgumentNullException.ThrowIfNull(hostEnvironment);

        if (!found.CanSetUp || found.InstallationPath is not { } instance)
        {
            throw new ArgumentException($"Developer environment '{name}' was set up where the survey found no instance of it.", nameof(found));
        }

        // Expanded by call's own pass into vcvarsall.bat's command line, so held to a toolset's name here, whoever made
        // the answer: nothing else may reach that line.
        if (found.ToolsVersion is { } toolset && !VisualStudioToolsets.IsToolset(toolset))
        {
            throw new ArgumentException($"Developer environment '{name}' was set up with toolset '{toolset}', which is no MSVC toolset's name.", nameof(found));
        }

        return SetUpCoreAsync(name, found, instance, processor, hostEnvironment, cancellationToken);
    }

    /// <summary>
    /// Forgets every setup of <paramref name="name"/> so far, so the next one runs vcvarsall.bat again:
    /// after an install, which may have changed what it sets up - a component added to its instance.
    /// </summary>
    /// <param name="name">The environment, as <c>developerEnvironments</c> names it.</param>
    public void Forget(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        foreach (var key in _captured.Keys.Where(key => string.Equals(key.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            _captured.TryRemove(key, out _);
        }
    }

    private async Task<DeveloperEnvironmentSetup> SetUpCoreAsync(
        string name,
        DeveloperEnvironmentCheck found,
        string instance,
        string processor,
        IReadOnlyDictionary<string, string> hostEnvironment,
        CancellationToken cancellationToken)
    {
        if (VisualStudioArchitecture.For(_platform.Processor, processor) is not { } architecture)
        {
            return DeveloperEnvironmentSetup.Failed(
                $"developer environment '{name}' has no vcvarsall.bat architecture for a {processor} leg on a {_platform.Processor} host");
        }

        var vcvars = new VcvarsCall(architecture, found.ToolsVersion);

        // Once per environment, instance, toolset, architecture and the environment it is set up over:
        // legs sharing them share what vcvarsall.bat set, and running it again for each would only take
        // longer to say the same thing. The toolset is part of the key because it is what vcvarsall.bat
        // is asked for besides the architecture - none, for its default - and the host's environment
        // because what vcvarsall.bat sets is built on it: a PATH it puts Visual Studio's directories
        // ahead of is the PATH it was given. The name is, because what was set up is reported, and
        // refused, under it.
        var key = (name, instance, vcvars.Toolset ?? string.Empty, architecture, Over(hostEnvironment));

        while (true)
        {
            var captured = _captured.GetOrAdd(
                key,
                _ => new Lazy<Task<DeveloperEnvironmentSetup>>(
                    () => CaptureAsync(name, instance, found.InstallationVersion, vcvars, hostEnvironment, cancellationToken)));

            try
            {
                return await captured.Value.ConfigureAwait(false);
            }
            catch (OperationCanceledException ex) when (KnownCauses.Stop(ex) && !cancellationToken.IsCancellationRequested)
            {
                // Stopped by the caller that started it, not by this one, which still wants it: that
                // capture is forgotten - only if it is still the one kept - and this caller runs its own.
                _captured.TryRemove(new KeyValuePair<(string, string, string, string, string), Lazy<Task<DeveloperEnvironmentSetup>>>(key, captured));
            }
        }
    }

    /// <summary>
    /// <paramref name="hostEnvironment"/> as one string, the same for the same variables in any order
    /// or spelling of their names (<see cref="EnvironmentVariables.ConfiguredName"/>).
    /// </summary>
    private static string Over(IReadOnlyDictionary<string, string> hostEnvironment)
        => string.Join(
            "\0",
            hostEnvironment
                .Select(pair => (Name: EnvironmentVariables.ConfiguredName(pair.Key), pair.Value))
                .OrderBy(pair => pair.Name, StringComparer.Ordinal)
                .Select(pair => pair.Name + "=" + pair.Value));

    /// <summary>Runs <paramref name="instance"/>'s vcvarsall.bat once and keeps what it changed.</summary>
    private async Task<DeveloperEnvironmentSetup> CaptureAsync(
        string name,
        string instance,
        string? version,
        VcvarsCall vcvars,
        IReadOnlyDictionary<string, string> hostEnvironment,
        CancellationToken cancellationToken)
    {
        var vcvarsall = Path.Combine(instance, "VC", "Auxiliary", "Build", "vcvarsall.bat");

        if (!_fileSystem.IsFile(vcvarsall, out var unlooked))
        {
            return DeveloperEnvironmentSetup.Failed(
                $"developer environment '{name}' found Visual Studio at '{instance}', "
                + (!LookedFiles.MayBeThere(unlooked) ? $"which has no '{vcvarsall}'" : $"whose '{vcvarsall}' could not be looked at: {unlooked.Message.TrimEnd('.')}"));
        }

        using var scratch = new ScratchDirectory(
            _fileSystem,
            "vcvars",
            why => _output.Warn(CommandName, $"developer environment '{name}': {why}"));

        try
        {
            return await CaptureInAsync(name, instance, version, vcvars, vcvarsall, scratch.Path, hostEnvironment, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // A temporary directory this user cannot write, or a disk that is full: said, naming the
            // directory, rather than escaping as a defect in this tool.
            return DeveloperEnvironmentSetup.Failed(
                $"developer environment '{name}': the capture of vcvarsall.bat {vcvars.Arguments} in '{scratch.Path}' could not be "
                + $"written or read: {ex.Message.TrimEnd().TrimEnd('.')}");
        }
    }

    /// <summary>Writes the batch file into <paramref name="scratch"/>, runs it there, and reads what it left.</summary>
    private async Task<DeveloperEnvironmentSetup> CaptureInAsync(
        string name,
        string instance,
        string? version,
        VcvarsCall vcvars,
        string vcvarsall,
        string scratch,
        IReadOnlyDictionary<string, string> hostEnvironment,
        CancellationToken cancellationToken)
    {
        _fileSystem.CreateDirectory(scratch);
        _fileSystem.WriteAllTextAtomic(Path.Combine(scratch, "capture.bat"), CaptureScript, cancellationToken);

        // There before the first set too, so it is none of what is kept for the legs; the script and its arguments the
        // harness's own, its last layer.
        var environment = PhaseEnvironment.WithOwn(
            PhaseEnvironment.Layered([KeyValuePair.Create(SendsNothingVariable, "1")], hostEnvironment),
            new KeyValuePair<string, string?>(ScriptVariable, vcvarsall),
            new KeyValuePair<string, string?>(ArgumentsVariable, vcvars.Arguments));

        var shell = System.Environment.GetEnvironmentVariable("ComSpec") is { Length: > 0 } comSpec ? comSpec : "cmd.exe";
        ProcessResult result;

        try
        {
            // Started by a relative path from its own directory, so the scratch directory's name -
            // a user's profile can hold spaces and brackets - never reaches cmd.exe's command line. Waited for to its end,
            // and told while it lasts: measured, a vcvarsall.bat on a cold disk took four minutes, and is no failure.
            result = await ProgramWait
                .ToItsEndAsync(
                    token => _processRunner.RunAsync(
                        new ProcessRequest
                        {
                            FileName = shell,
                            Arguments = ["/d", "/u", "/c", @".\capture.bat"],
                            WorkingDirectory = scratch,
                            Environment = environment,
                        },
                        token).SayingUnreached($"developer environment '{name}': vcvarsall.bat {vcvars.Arguments}", line => _output.Warn(CommandName, line)),
                    $"vcvarsall.bat {vcvars.Arguments} of developer environment '{name}' to end",
                    ProgramWait.Told(_output, CommandName),
                    _clock,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ProgramStartException ex)
        {
            return DeveloperEnvironmentSetup.Failed(
                $"developer environment '{name}': vcvarsall.bat {vcvars.Arguments} could not be run, because '{shell}' could not be started: {ex.Message.TrimEnd().TrimEnd('.')}");
        }

        return Read(name, instance, version, vcvars, scratch, result);
    }

    /// <summary>What one run of the batch file left beside it, read into a setup or a refusal.</summary>
    private DeveloperEnvironmentSetup Read(
        string name,
        string instance,
        string? version,
        VcvarsCall vcvars,
        string scratch,
        ProcessResult result)
    {
        string Written(string file) => Path.Combine(scratch, file);

        if (!_fileSystem.IsFileOrUnlooked(Written("before.env")) || !_fileSystem.IsFileOrUnlooked(Written("after.env")) || !_fileSystem.IsFileOrUnlooked(Written("exit.txt")))
        {
            return DeveloperEnvironmentSetup.Failed(
                $"developer environment '{name}': vcvarsall.bat {vcvars.Arguments} could not be run: {HostProbes.Failure("cmd.exe", result)}");
        }

        var log = _fileSystem.IsFileOrUnlooked(Written("vcvarsall.log")) ? ReadBytes(Written("vcvarsall.log")) : [];
        var exit = Unicode(ReadBytes(Written("exit.txt"))).Trim();

        if (!int.TryParse(exit, NumberStyles.Integer, CultureInfo.InvariantCulture, out var code) || code != 0)
        {
            var said = Said(log);

            return DeveloperEnvironmentSetup.Failed(
                $"developer environment '{name}': vcvarsall.bat {vcvars.Arguments} exited {exit}"
                + (said.Length > 0 ? $": {said}" : " and printed nothing"));
        }

        if (ReportsAnError(log))
        {
            return DeveloperEnvironmentSetup.Failed(
                $"developer environment '{name}': vcvarsall.bat {vcvars.Arguments} reported an error: {Said(log)}");
        }

        var before = Variables(Unicode(ReadBytes(Written("before.env"))));
        var after = Variables(Unicode(ReadBytes(Written("after.env"))));
        var target = VisualStudioArchitecture.Target(vcvars.Architecture);

        if (!after.TryGetValue("VSCMD_ARG_TGT_ARCH", out var reported) || !string.Equals(reported, target, StringComparison.OrdinalIgnoreCase))
        {
            return DeveloperEnvironmentSetup.Failed(
                $"developer environment '{name}': vcvarsall.bat {vcvars.Arguments} set up VSCMD_ARG_TGT_ARCH '{reported ?? string.Empty}', "
                + $"where '{target}' was asked for");
        }

        var toolsVersion = after.GetValueOrDefault("VCToolsVersion");

        // The toolset asked for, exactly as the survey found it. vcvarsall.bat given one it lacks says so, as an
        // [ERROR; one that set up another without a word - a vcvarsall.bat older than -vcvars_ver, or one handed a
        // VCToolsVersion it kept - would build every target of the leg with the compiler the environment names its
        // toolset to keep out.
        if (vcvars.Toolset is { } toolset && !string.Equals(toolsVersion, toolset, StringComparison.Ordinal))
        {
            return DeveloperEnvironmentSetup.Failed(
                $"developer environment '{name}': vcvarsall.bat {vcvars.Arguments} set up VCToolsVersion '{toolsVersion ?? string.Empty}', "
                + $"where '{toolset}' was asked for");
        }

        // What it added or changed, and nothing else: the process's own environment is inherited by
        // every child anyway, and carrying it twice would make this machine's whole environment part
        // of what a leg reports it was set up with.
        var changed = new EnvironmentVariables(after.Where(pair => !before.TryGetValue(pair.Key, out var was) || !string.Equals(was, pair.Value, StringComparison.Ordinal)));

        return DeveloperEnvironmentSetup.Ready(
            changed,
            new DeveloperEnvironmentFact(
                name,
                instance,
                version ?? after.GetValueOrDefault("VSCMD_VER") ?? "unknown",
                toolsVersion ?? "unknown",
                vcvars.Architecture));
    }

    private byte[] ReadBytes(string path)
    {
        using var stream = _fileSystem.OpenRead(path);
        using var memory = new MemoryStream();
        stream.CopyTo(memory);

        return memory.ToArray();
    }

    /// <summary>What cmd.exe wrote under <c>/u</c>: UTF-16, little-endian.</summary>
    private static string Unicode(byte[] bytes) => Encoding.Unicode.GetString(bytes);

    /// <summary>The variables <c>set</c> listed, one <c>NAME=value</c> to a line, named as Windows names them (<see cref="EnvironmentVariables.Of"/>).</summary>
    internal static EnvironmentVariables Variables(string listing)
    {
        var variables = EnvironmentVariables.Of(PlatformId.Windows, []);

        foreach (var text in LineSplitter.LinesOf(listing))
        {
            var separator = text.IndexOf('=', StringComparison.Ordinal);

            // A name cannot be empty; a line with none, or starting with '=', is not a variable.
            if (separator > 0)
            {
                variables.Set(text[..separator], text[(separator + 1)..]);
            }
        }

        return variables;
    }

    /// <summary>
    /// Whether vcvarsall.bat printed one of its <c>[ERROR</c> lines, which it does and still exits 0.
    /// </summary>
    /// <remarks>
    /// Its output is two encodings in one file: its own lines are cmd.exe's, in UTF-16 under
    /// <c>/u</c>, and what the programs it starts print is in the console's code page. So the bytes
    /// are searched for both spellings rather than decoded one way.
    /// </remarks>
    internal static bool ReportsAnError(byte[] log)
        => Contains(log, Encoding.ASCII.GetBytes("[ERROR")) || Contains(log, Encoding.Unicode.GetBytes("[ERROR"));

    /// <summary>What vcvarsall.bat said, for a refusal: the text of either encoding, its NULs dropped.</summary>
    internal static string Said(byte[] log)
        => HostProbes.Excerpt(Encoding.Latin1.GetString(log).Replace("\0", string.Empty, StringComparison.Ordinal));

    private static bool Contains(byte[] haystack, byte[] needle) => haystack.AsSpan().IndexOf(needle) >= 0;
}

/// <summary>What vcvarsall.bat is asked for: an architecture, and an MSVC toolset where one is.</summary>
/// <param name="Architecture">
/// The architecture: <c>amd64</c> for a leg built for the machine's own processor, or the two joined, such as
/// <c>amd64_arm64</c>, to cross-compile.
/// </param>
/// <param name="Toolset">
/// The toolset, as <c>VC\Tools\MSVC</c> names it, or <see langword="null"/> for the one vcvarsall.bat sets up by default.
/// </param>
internal sealed record VcvarsCall(string Architecture, string? Toolset)
{
    /// <summary>
    /// vcvarsall.bat's arguments, as the batch file hands them over and a refusal names them: the architecture alone, or
    /// then <c>-vcvars_ver=</c> and the toolset.
    /// </summary>
    public string Arguments => Toolset is null ? Architecture : $"{Architecture} -vcvars_ver={Toolset}";
}

/// <summary>What vcvarsall.bat is asked for, and what it reports having set up.</summary>
internal static class VisualStudioArchitecture
{
    private static readonly Dictionary<string, string> Tokens = new(StringComparer.OrdinalIgnoreCase)
    {
        [PlatformNames.X64] = "amd64",
        [PlatformNames.Arm64] = "arm64",
        ["x86"] = "x86",
        ["arm"] = "arm",
    };

    /// <summary>
    /// The argument vcvarsall.bat takes for building on a <paramref name="host"/> machine for a
    /// <paramref name="target"/> leg - <c>amd64</c>, or <c>amd64_arm64</c> to cross-compile - or
    /// <see langword="null"/> for a processor it has no word for.
    /// </summary>
    public static string? For(string host, string target)
        => Tokens.TryGetValue(host, out var from) && Tokens.TryGetValue(target, out var to)
            ? (from == to ? to : $"{from}_{to}")
            : null;

    /// <summary>What <c>VSCMD_ARG_TGT_ARCH</c> says after vcvarsall.bat is given <paramref name="architecture"/>.</summary>
    public static string Target(string architecture)
        => (architecture.Contains('_', StringComparison.Ordinal) ? architecture[(architecture.IndexOf('_', StringComparison.Ordinal) + 1)..] : architecture) switch
        {
            "amd64" => "x64",
            var other => other,
        };
}
