using System.Reflection;
using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Hosts;

/// <summary>The package this tool is published as, which is what a host installs to run it.</summary>
public static class ToolPackage
{
    /// <summary>
    /// The NuGet package ID, as the CLI project declares it, and the name this tool is called by in
    /// anything a person reads.
    /// </summary>
    /// <remarks>
    /// Told apart from <see cref="Command"/> on purpose. The two were the same word, so prose that
    /// named the product and a path that named the shim were spelled from one constant — and the
    /// moment the shim had to be lower case for a case-sensitive filesystem, every sentence about
    /// the product would have been lower-cased with it.
    /// </remarks>
    public const string Id = "DssHarness";

    /// <summary>The command the package installs, as the CLI project declares it.</summary>
    /// <remarks>
    /// Lower case, and deliberately not the package id. A Linux filesystem is case-sensitive, so a
    /// capitalised shim is reachable by exactly one spelling, and the one people type is the other
    /// one. Measured on a consumer's host: the installed file was 'DssHarness' with no lowercase
    /// sibling, so 'dssharness &lt;verb&gt;' ran nothing there — while this tool reported the host's
    /// legs as runnable, because it invokes the absolute path and never the name.
    /// </remarks>
    public const string Command = "dssharness";

    /// <summary>Where the project lives, as the CLI project declares it (<c>PackageProjectUrl</c>): what a request this tool makes names it by.</summary>
    public const string ProjectUrl = "https://github.com/dailysoftwaresystems/dss-harness";

    /// <summary>The oldest .NET SDK major version that can install and run the tool.</summary>
    public const int MinimumSdkMajor = 11;

    /// <summary>
    /// The one feed a host installs the tool from. Named on the command line, it replaces every feed the
    /// host has configured, so none of those can supply a different package under the same name.
    /// </summary>
    public const string Source = "https://api.nuget.org/v3/index.json";

    /// <summary>
    /// What <c>dotnet</c> is given to list the tools installed for this user, or in <paramref name="toolPath"/> where one
    /// is named, as the JSON <see cref="HostProbes.TryReadToolVersion"/> reads.
    /// </summary>
    /// <param name="toolPath">The directory the tool is kept in, or <see langword="null"/> for this user's global tools.</param>
    public static IReadOnlyList<string> ListArguments(string? toolPath = null) => ["tool", "list", .. Kept(toolPath), "--format", "json"];

    /// <summary>
    /// What <c>dotnet</c> is given to install the tool, or update it, at exactly <paramref name="version"/>, from
    /// <see cref="Source"/> alone - on a host as on this machine.
    /// </summary>
    /// <param name="verb"><c>install</c> or <c>update</c>.</param>
    /// <param name="version">The release.</param>
    /// <param name="toolPath">The directory the tool is kept in, or <see langword="null"/> for this user's global tools.</param>
    public static IReadOnlyList<string> ChangeArguments(string verb, string version, string? toolPath = null)
        => ["tool", verb, .. Kept(toolPath), Id, "--version", version, "--source", Source];

    /// <summary>What <c>dotnet</c> is given to install a build of one's own in a directory of its own, from the directory its package was put in alone (<see cref="OwnBuildPlace"/>).</summary>
    /// <param name="version">The build's version.</param>
    /// <param name="toolPath">The directory.</param>
    /// <param name="source">The directory that holds its package.</param>
    public static IReadOnlyList<string> OwnArguments(string version, string toolPath, string source)
        => ["tool", "install", .. Kept(toolPath), Id, "--version", version, "--source", source];

    /// <summary>
    /// What <c>dotnet</c> is given to put exactly <paramref name="version"/> in a directory of its own, to be started there
    /// before it replaces the one installed: an update, which installs where there is none and leaves one already there.
    /// </summary>
    /// <param name="version">The release.</param>
    /// <param name="directory">The directory, from <see cref="TrialFromHome"/>.</param>
    public static IReadOnlyList<string> TrialArguments(string version, string directory) => ChangeArguments("update", version, directory);

    /// <summary>What <c>dotnet</c> is given to take away what <see cref="TrialArguments"/> put.</summary>
    /// <param name="directory">The directory it was put in.</param>
    public static IReadOnlyList<string> TrialOverArguments(string directory) => ["tool", "uninstall", .. Kept(directory), Id];

    /// <summary>The directory a release is put on trial in, below the home directory, a directory at a time.</summary>
    /// <param name="version">The release.</param>
    public static IReadOnlyList<string> TrialFromHome(string version) => [".dotnet", Command + "-trial", version];

    /// <summary>Where dotnet keeps a user's global tools, below that user's home directory, a directory at a time.</summary>
    private static readonly string[] GlobalTools = [".dotnet", "tools"];

    /// <summary>
    /// The directory the tool is kept in on this machine, which installing or updating it writes: the one
    /// <paramref name="toolPath"/> names, or this user's global tools.
    /// </summary>
    /// <param name="toolPath">The directory the tool is kept in, or <see langword="null"/> for this user's global tools.</param>
    /// <param name="home">This user's home directory.</param>
    public static string KeptIn(string? toolPath, string home)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(home);

        return toolPath ?? Path.Combine([home, .. GlobalTools]);
    }

    /// <summary>How <c>dotnet tool</c> is told where the tool is kept.</summary>
    private static string[] Kept(string? toolPath) => toolPath is null ? ["--global"] : ["--tool-path", toolPath];

    /// <summary>
    /// Whether <paramref name="program"/>, a path or a bare name as the system that gave it spells it, is the tool's own
    /// command (<see cref="Command"/>), by its last name there (<see cref="HostProbes.IsProgram"/>): what tells a running
    /// process of the tool's from the rest by its program's name alone, which a launcher of the same name - a script,
    /// another program's shim - shares.
    /// </summary>
    /// <param name="program">The program a process runs, a path or a bare name; null where the table gave none.</param>
    /// <param name="windows">Whether the system that gave it is Windows, where either slash parts a path's names.</param>
    public static bool IsCommand(string? program, bool windows)
        => program is not null && HostProbes.IsProgram(program, windows, Command);

    /// <summary>The file of the tool's own assembly, as the CLI project declares it (<c>AssemblyName</c>): what a runtime runs, or a host of the package loads.</summary>
    public const string Assembly = Command + ".dll";

    /// <summary>Where a dotnet tool install keeps the package, below the directory that holds the shims it writes, a directory at a time: the package's id, lower case.</summary>
    private static readonly string[] Store = [".store", Id.ToLowerInvariant()];

    /// <summary>
    /// Whether <paramref name="program"/>, the file a process runs, is a host of the tool's package: a file of the tool's
    /// command (<see cref="IsCommand"/>) beside the tool's assembly (<see cref="Assembly"/>), as a build or a publish
    /// puts it, or beside the store a dotnet tool install keeps the package in, as the shim that install writes is. A
    /// launcher of the same name anywhere else - another program's shim, which starts the tool as a child - is none.
    /// </summary>
    /// <param name="program">The whole path of the file a process runs, as this machine spells it.</param>
    /// <param name="windows">Whether this machine is Windows.</param>
    /// <param name="files">The file system the file is on.</param>
    public static bool HostsPackage(string program, bool windows, FileSystem.IFileSystem files)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(program);
        ArgumentNullException.ThrowIfNull(files);

        return IsCommand(program, windows)
            && Path.GetDirectoryName(program) is { Length: > 0 } directory
            && (files.FileExists(Path.Combine(directory, Assembly)) || files.DirectoryExists(Path.Combine([directory, .. Store])));
    }

    /// <summary>
    /// Where a global install of the tool is, from the home directory commands start in, with the extension
    /// the host's operating system needs and the separator its shell needs.
    /// </summary>
    public static string PathFromHome(bool windowsHost, RemoteShell shell)
        => string.Join(shell == RemoteShell.Cmd ? '\\' : '/', [.. GlobalTools, ProgramOn(windowsHost)]);

    /// <summary>
    /// Where a global install of the tool is, as a reader is shown it whatever shell the host runs: <c>~/</c>, then its
    /// names parted by <c>/</c>, with the extension the host's operating system needs.
    /// </summary>
    /// <param name="windowsHost">Whether the host runs Windows.</param>
    public static string ShownFromHome(bool windowsHost) => "~/" + string.Join('/', [.. GlobalTools, ProgramOn(windowsHost)]);

    /// <summary>The file of the tool's command on a host, with the extension the host's operating system needs.</summary>
    /// <param name="windowsHost">Whether the host runs Windows.</param>
    internal static string ProgramOn(bool windowsHost) => windowsHost ? Command + ".exe" : Command;
}

/// <summary>Which build of DssHarness a process is.</summary>
/// <param name="Version">The version it reports with <c>--version</c>.</param>
/// <param name="AssemblySha256">
/// The SHA-256 of its main assembly, in lower-case hex. The version alone cannot tell a build from
/// source apart from the published package of the same number, and the assembly installed from one
/// package is the same bytes on every operating system.
/// </param>
public sealed record ToolIdentity(string Version, string AssemblySha256)
{
    /// <summary>
    /// The informational version <paramref name="assembly"/> was built with - the commit it was built from after a '+',
    /// where its build names one - or its version where it declares none: the one reading of which build an assembly is.
    /// </summary>
    /// <param name="assembly">The assembly.</param>
    /// <exception cref="InvalidOperationException">It declares no version at all.</exception>
    internal static string InformationalVersionOf(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        return assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString(3)
            ?? throw new InvalidOperationException($"'{assembly.Location}' declares no version.");
    }
}

/// <summary>Identifies the build of DssHarness that is running.</summary>
public interface IToolIdentityProvider
{
    /// <summary>The running build.</summary>
    ToolIdentity Current { get; }
}

/// <inheritdoc cref="IToolIdentityProvider"/>
/// <remarks>Read from the assembly the process started with, which is the tool's own assembly.</remarks>
public sealed class EntryAssemblyToolIdentityProvider : IToolIdentityProvider
{
    private readonly Lazy<ToolIdentity> _current = new(Read, LazyThreadSafetyMode.ExecutionAndPublication);

    public ToolIdentity Current => _current.Value;

    private static ToolIdentity Read()
    {
        var assembly = Assembly.GetEntryAssembly()
            ?? throw new InvalidOperationException("The process has no entry assembly to identify.");

        var informational = ToolIdentity.InformationalVersionOf(assembly);

        using var stream = File.OpenRead(assembly.Location);

        // Anything after '+' names the commit a build came from; the version a package is published
        // under never carries it.
        return new ToolIdentity(informational.Split('+', 2)[0], FileContentHash.OfStream(stream));
    }
}
