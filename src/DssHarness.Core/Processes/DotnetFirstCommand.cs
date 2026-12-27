using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Build;
using DssHarness.Core.Codebase;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.Processes;

/// <summary>
/// The first command of a .NET SDK in the user's account, run before work that is started inside the isolation, where the account is read-only and that command
/// fails: <c>dotnet</c> writes its first-use mark there (<c>~/.dotnet/&lt;version&gt;.dotnetFirstUseSentinel</c>), which no setting stops, and NuGet its own
/// configuration, where neither is there yet. One command makes both, <c>dotnet nuget list source</c>: it reads NuGet's configuration alone, reaches no network and
/// builds nothing. It runs once for an SDK, only for the one <c>dotnet</c> chooses in a tree the work is over, from an empty folder of the harness's: of the
/// tree's <c>global.json</c> it is given which version is asked and how it rolls forward, never a folder of SDKs the tree names (<c>sdk.paths</c>), so nothing of the tree
/// runs; an SDK that stands in such a folder and has run no command is said instead. <see cref="DotnetFirstRun.Settings"/> keep it from the PATH and the certificate, and a variable from the check of the workloads.
/// </summary>
/// <param name="runner">Finds <c>dotnet</c> and runs it.</param>
/// <param name="fileSystem">Looks at the marks and the trees, and writes the empty folder's <c>global.json</c>.</param>
/// <param name="host">The account's home.</param>
/// <param name="variables">The environment this process was given.</param>
public sealed class DotnetFirstCommand(IProcessRunner runner, IFileSystem fileSystem, IHostPlatform host, Func<string, string?>? variables = null)
{
    private const string Dotnet = "dotnet";

    /// <summary>The command, as a person would run it.</summary>
    public const string Command = "dotnet nuget list source";

    /// <summary>What it runs with: the settings of every child inside, nothing told of it, and no check of the workloads.</summary>
    public static IReadOnlyDictionary<string, string?> Environment { get; } = new Dictionary<string, string?>(
        DotnetFirstRun.Settings.Select(set => KeyValuePair.Create(set.Key, (string?)set.Value)), StringComparer.Ordinal)
    {
        ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
        ["DOTNET_NOLOGO"] = "1",
        ["DOTNET_SKIP_WORKLOAD_INTEGRITY_CHECK"] = "true",
    };

    private readonly Func<string, string?> _variables = variables ?? System.Environment.GetEnvironmentVariable;

    /// <summary>The SDK each choice made: <c>dotnet</c>, what is asked of it, and the SDKs installed as it was asked.</summary>
    private readonly ConcurrentDictionary<string, string> _chosen = new(StringComparer.Ordinal);

    /// <summary>What is said of each SDK whose first command failed in this process, which is not tried again.</summary>
    private readonly ConcurrentDictionary<string, string> _failed = new(StringComparer.Ordinal);

    /// <summary>
    /// Runs the first command of the SDK each of <paramref name="trees"/> is built by where the account holds no sign of one: what is said of each whose command could
    /// not be run or left no mark, of each a tree brings itself, and of a file of the account's or the folder's that could not be written or looked at, for the work goes on without; nothing
    /// where none is needed.
    /// </summary>
    /// <param name="trees">The trees the work is over.</param>
    /// <param name="written">Every place agents write: a <c>dotnet</c> that stands in one is not run.</param>
    /// <param name="empty">The folder to run from: made where one is needed, and left to the caller to take away.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <param name="nuGetAlone">
    /// Whether the work writes no mark and needs NuGet's configuration alone, as the graph's does (<see cref="DotnetFirstRun"/>): nothing is run where that is there, nor where a home of the
    /// harness's own gives the work one (<see cref="DotnetHome.StandIn"/>), which on Windows none does. The configuration is one for every SDK, so whichever the trees ask, any of the
    /// machine's makes it, and what a tree brings itself is said only where none did.
    /// </param>
    public async Task<IReadOnlyList<string>> ReadyAsync(IReadOnlyList<string> trees, IReadOnlyList<string> written, string empty, CancellationToken cancellationToken, bool nuGetAlone = false)
    {
        ArgumentNullException.ThrowIfNull(trees);
        ArgumentNullException.ThrowIfNull(written);
        ArgumentException.ThrowIfNullOrEmpty(empty);

        if (runner.Locate(Dotnet) is not { Present: true, Path: { } path })
        {
            return [];
        }

        var said = new List<string>();

        try
        {
            if (nuGetAlone && (host.RoamingApplicationData is null || fileSystem.IsFileOrUnlooked(NuGetConfiguration)))
            {
                return [];
            }

            await ReadyAsync(path, [.. trees.Select(AskedIn)], written, empty, said, nuGetAlone, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            said.Add(
                $"whether the .NET SDK of the work has run a command in this account could not be made sure of outside the isolation ({ex.Message.TrimEnd('.')}): a dotnet command fails inside it until one has, for it writes to '{Marks}'; "
                + $"run '{Command}' yourself where the account can be written");
        }

        return said;
    }

    /// <summary>What <see cref="ReadyAsync(IReadOnlyList{string}, IReadOnlyList{string}, string, CancellationToken, bool)"/> does with the <c>dotnet</c> at <paramref name="path"/>, each thing said added to <paramref name="said"/> as it is met.</summary>
    private async Task ReadyAsync(string path, IReadOnlyList<(string Asked, IReadOnlyList<string> Folders)> trees, IReadOnlyList<string> written, string empty, List<string> said, bool nuGetAlone, CancellationToken cancellationToken)
    {
        var stands = fileSystem.ResolveLinks(path);

        if (written.Any(place => IsolationProfile.Covers(fileSystem.ResolveLinks(place), stands)))
        {
            return;
        }

        var installed = SdksIn(Path.GetDirectoryName(stands)!);

        if (nuGetAlone)
        {
            await RunAsync(stands, installed, [Asking([])], empty, said, cancellationToken).ConfigureAwait(false);

            if (fileSystem.IsFileOrUnlooked(NuGetConfiguration))
            {
                return;
            }
        }

        foreach (var folder in trees.SelectMany(tree => tree.Folders).Distinct(PathCase.Comparer))
        {
            foreach (var sdk in SdksIn(folder).Where(sdk => !Ran(sdk)))
            {
                said.Add(
                    $".NET SDK {ReportText.Printable(sdk)}, which the tree's global.json has dotnet look for in '{ReportText.Printable(folder)}', has run no command in this account, and what a tree brings is not run outside the isolation: a dotnet command of it fails inside until one has, "
                    + $"for it writes to '{Marks}'; where you trust that SDK, run '{Command}' with it yourself, where the account can be written");
            }
        }

        if (!nuGetAlone && !(installed.Count > 0 && installed.All(Ran)))
        {
            await RunAsync(stands, installed, trees.Select(tree => tree.Asked).Distinct(StringComparer.Ordinal), empty, said, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Runs the first command of the SDK the <c>dotnet</c> at <paramref name="stands"/> chooses for each of <paramref name="asks"/>, a <c>global.json</c>'s text, where that has run none.</summary>
    private async Task RunAsync(string stands, IReadOnlyList<string> installed, IEnumerable<string> asks, string empty, List<string> said, CancellationToken cancellationToken)
    {
        foreach (var asked in asks)
        {
            fileSystem.CreateDirectory(empty);
            fileSystem.WriteAllTextAtomic(Path.Combine(empty, UpwardLookups.GlobalJson), asked, cancellationToken);
            var choice = string.Join('\0', [stands, asked, .. installed]);

            if (!_chosen.TryGetValue(choice, out var sdk))
            {
                var (output, _) = await AskAsync(["--version"], empty, cancellationToken).ConfigureAwait(false);

                // No SDK of the machine answers for the tree: one it brings itself is said above, and where it brings none dotnet says so inside.
                if (output is null || LineSplitter.LinesOf(output).Select(line => line.Trim()).LastOrDefault(line => line.Length > 0) is not { } named)
                {
                    continue;
                }

                _chosen[choice] = sdk = named;
            }

            if (Ran(sdk))
            {
                continue;
            }

            if (!_failed.TryGetValue(sdk, out var why))
            {
                var (_, failed) = await AskAsync(["nuget", "list", "source"], empty, cancellationToken).ConfigureAwait(false);

                if (Ran(sdk))
                {
                    continue;
                }

                _failed[sdk] = why = failed ?? $"it left no mark in '{Marks}'";
            }

            said.Add(
                $".NET SDK {sdk} has run no command in this account, and its first could not be run outside the isolation ({why}): a dotnet command fails inside it until one has, for it writes to '{Marks}'; "
                + $"run '{Command}' yourself where the account can be written");
        }
    }

    /// <summary>The folder of the account <c>dotnet</c> leaves its marks in.</summary>
    private string Marks => Path.Combine(DotnetHome.Of(host, _variables), ".dotnet");

    /// <summary>NuGet's configuration of the account, which it makes where it is not there.</summary>
    private string NuGetConfiguration => DotnetHome.NuGetConfiguration(host, _variables);

    /// <summary>Whether the account holds the mark of <paramref name="sdk"/>'s first command and NuGet's configuration, each looked for as <c>dotnet</c> itself does before it writes it.</summary>
    private bool Ran(string sdk) => fileSystem.FileExists(Path.Combine(Marks, $"{sdk}.dotnetFirstUseSentinel")) && fileSystem.FileExists(NuGetConfiguration);

    /// <summary>The SDKs that stand in <paramref name="root"/>, the folder of a <c>dotnet</c> or one laid out as it is; none where they cannot be listed, as beside a script of a package manager's.</summary>
    private IReadOnlyList<string> SdksIn(string root)
    {
        var folder = Path.Combine(root, "sdk");

        try
        {
            return fileSystem.IsDirectoryOrUnlooked(folder)
                ? [.. fileSystem.EnumerateDirectories(folder).Select(one => Path.GetFileName(one)).Where(name => char.IsAsciiDigit(name[0])).Order(StringComparer.Ordinal)]
                : [];
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return [];
        }
    }

    /// <summary>
    /// A <c>global.json</c> that asks of <c>dotnet</c> the SDK the one nearest <paramref name="tree"/>'s root does: its version, how that rolls forward and whether a
    /// preview will do; asking nothing where there is none, or none that can be read. Beside it, each folder that file names to look for SDKs in (<c>sdk.paths</c>) but the
    /// <c>dotnet</c>'s own (<c>$host$</c>), from the file's own folder: never one of another machine, which looking alone would reach.
    /// </summary>
    private (string Asked, IReadOnlyList<string> Folders) AskedIn(string tree)
    {
        var asked = new JsonObject();
        var folders = new List<string>();

        try
        {
            for (var folder = tree; folder is not null; folder = Path.GetDirectoryName(folder))
            {
                var file = Path.Combine(folder, UpwardLookups.GlobalJson);

                if (!fileSystem.IsFileOrUnlooked(file))
                {
                    continue;
                }

                using var opened = fileSystem.OpenRead(file);
                var root = JsonDepth.ParseDocument(opened, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }).RootElement;

                if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("sdk", out var sdk) && sdk.ValueKind == JsonValueKind.Object)
                {
                    foreach (var name in new[] { "version", "rollForward" })
                    {
                        if (sdk.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String)
                        {
                            asked[name] = value.GetString();
                        }
                    }

                    if (sdk.TryGetProperty("allowPrerelease", out var preview) && preview.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    {
                        asked["allowPrerelease"] = preview.GetBoolean();
                    }

                    if (sdk.TryGetProperty("paths", out var paths) && paths.ValueKind == JsonValueKind.Array)
                    {
                        folders.AddRange(paths.EnumerateArray()
                            .Where(one => one.ValueKind == JsonValueKind.String)
                            .Select(one => one.GetString()!)
                            .Where(named => named is not ("" or "$host$") && !named.Contains('\0', StringComparison.Ordinal))
                            .Select(named => Path.GetFullPath(named, folder))
                            .Where(named => !CodeGraphTreeRoot.IsNetwork(named) || CodeGraphTreeRoot.IsNetwork(folder)));
                    }
                }

                break;
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is JsonException)
        {
            asked = [];
            folders = [];
        }

        return (Asking(asked), folders);
    }

    /// <summary>A <c>global.json</c> that asks <paramref name="sdk"/>; any SDK of the machine where that says nothing, whatever a file above it asks.</summary>
    private static string Asking(JsonObject sdk) => new JsonObject { ["sdk"] = sdk }.ToText();

    private async Task<(string? Output, string? Failed)> AskAsync(IReadOnlyList<string> arguments, string folder, CancellationToken cancellationToken)
    {
        try
        {
            var result = await runner.RunAsync(
                new ProcessRequest { FileName = Dotnet, Arguments = [.. arguments], WorkingDirectory = folder, Environment = Environment },
                cancellationToken).ConfigureAwait(false);

            return result.Succeeded
                ? (result.StandardOutput, null)
                : (null, LineSplitter.LinesOf(result.StandardError + "\n" + result.StandardOutput).Select(line => line.Trim()).FirstOrDefault(line => line.Length > 0)?.TrimEnd('.') ?? $"it ended with {result.ExitCode}");
        }
        catch (ProgramStartException ex)
        {
            return (null, ex.Message.TrimEnd('.'));
        }
    }
}
