using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Codebase.ToolServers;
using DssHarness.Core.Json;
using DssHarness.Core.Processes;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>A declaration the analyzer binds a place to.</summary>
/// <param name="Place">Where its name stands.</param>
/// <param name="Kind">What the analyzer calls it: <c>CLASS</c>, <c>METHOD</c>, <c>LOCAL_VARIABLE</c>.</param>
/// <param name="Line">The line of its file, from 1.</param>
internal readonly record struct DartTarget(CodePlace Place, string Kind, int Line);

/// <summary>An error the analyzer finds in a file.</summary>
/// <param name="At">Where, from 0.</param>
/// <param name="Line">On which line, from 1.</param>
/// <param name="Said">Its code and its words.</param>
internal readonly record struct DartFault(int At, int Line, string Said);

/// <summary>A member a file declares that overrides, or answers, others.</summary>
/// <param name="At">Where its name stands.</param>
/// <param name="Super">The member of the type its own extends that it overrides; null for none.</param>
/// <param name="Interfaces">Each member of an interface it answers.</param>
internal sealed record DartOverride(int At, DartTarget? Super, IReadOnlyList<DartTarget> Interfaces);

/// <summary>All the analyzer says of one file.</summary>
/// <param name="Links">What each place of it that names something is bound to, by where it stands.</param>
/// <param name="Overrides">Each member of it that overrides or answers another's.</param>
/// <param name="Faults">Its errors.</param>
/// <param name="Refused">Why the analyzer did not tell its links, where it failed on this file alone; null where it did.</param>
internal sealed record DartAnswer(IReadOnlyDictionary<int, IReadOnlyList<DartTarget>> Links, IReadOnlyList<DartOverride> Overrides, IReadOnlyList<DartFault> Faults, string? Refused);

/// <summary>
/// The analysis server of a Dart SDK, asked by its own protocol (<c>dart language-server --protocol=analyzer</c>), which gives every
/// link of a file in one answer - the language server protocol has one question a name, about a thousand times the work for a
/// framework of 1,700 files. Its files are asked a few at a time as those an editor shows, so what it resolves of each is kept for
/// everything asked of it: its links, its overrides, its errors and the type of a place. It is told nothing to do with telemetry,
/// keeps what it caches in the tree's own place, and is given each package's configuration without what would start a plugin.
/// </summary>
internal sealed class DartAnalyzer : IAsyncDisposable
{
    /// <summary>How many files are asked together: each kept resolved while it is asked of.</summary>
    internal const int Together = 32;

    /// <summary>The folder of its place it keeps its cache in.</summary>
    internal const string CacheFolder = "cache";

    /// <summary>The folder of its place it is given as the user's home, where it puts its settings.</summary>
    internal const string HomeFolder = "home";

    private readonly ToolServer _server;
    private readonly ConcurrentDictionary<string, JsonPart> _overrides = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, JsonPart> _faults = new(StringComparer.Ordinal);

    /// <summary>Set each time it tells something, for whoever waits on it.</summary>
    private readonly SemaphoreSlim _told = new(0);

    private volatile bool _idle;

    private DartAnalyzer(IProcessRunner runner, string program, string place, CancellationToken cancellationToken)
    {
        // Its settings and its records go where the tree's own do, never into the user's home.
        var home = Path.Combine(place, HomeFolder);
        var settings = new Dictionary<string, string>(StringComparer.Ordinal) { ["HOME"] = home, ["USERPROFILE"] = home, ["APPDATA"] = home, ["LOCALAPPDATA"] = home };

        _server = ToolServer.Start(
            runner,
            new ProcessRequest
            {
                FileName = program,
                Arguments = ["--suppress-analytics", "language-server", "--protocol=analyzer", $"--cache={Path.Combine(place, CacheFolder)}"],
                WorkingDirectory = place,
                Environment = ResolverChildren.Environment(null, settings),
            },
            new DartAnalyzerProtocol(),
            Told,
            cancellationToken: cancellationToken);
    }

    /// <summary>Starts the analyzer <paramref name="program"/> of an SDK, over <paramref name="files"/>.</summary>
    /// <param name="runner">Starts it.</param>
    /// <param name="program">The SDK's <c>dart</c>.</param>
    /// <param name="place">The folder what it keeps is put in, made already with what it writes of it (<see cref="DartResolver.Written"/>).</param>
    /// <param name="files">Each file it is asked of, absolute: it analyses these and what they import, and no other.</param>
    /// <param name="texts">The text each of some files is read as in place of what stands there, by its absolute path.</param>
    /// <param name="cancellationToken">Ends it.</param>
    public static async Task<DartAnalyzer> StartAsync(IProcessRunner runner, string program, string place, IReadOnlyList<string> files, IReadOnlyDictionary<string, string> texts, CancellationToken cancellationToken)
    {
        var analyzer = new DartAnalyzer(runner, program, place, cancellationToken);

        try
        {
            var given = new JsonObject();

            foreach (var (path, text) in texts)
            {
                given[path] = new JsonObject { ["type"] = "add", ["content"] = text };
            }

            await analyzer._server.AskAsync("server.setSubscriptions", new JsonObject { ["subscriptions"] = new JsonArray("STATUS") }, cancellationToken).ConfigureAwait(false);
            await analyzer._server.AskAsync("analysis.updateContent", new JsonObject { ["files"] = given }, cancellationToken).ConfigureAwait(false);
            await analyzer._server.AskAsync("analysis.setAnalysisRoots", new JsonObject { ["included"] = Listed(files), ["excluded"] = new JsonArray() }, cancellationToken).ConfigureAwait(false);
            return analyzer;
        }
        catch
        {
            await analyzer.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>All it says of each of <paramref name="files"/>, which it holds resolved until it is asked of others.</summary>
    /// <param name="files">Each file, absolute, with how much of its text is asked of: never past its end, of which the analyzer says nothing at all.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    public async Task<IReadOnlyDictionary<string, DartAnswer>> AskAsync(IReadOnlyList<(string File, int Length)> files, CancellationToken cancellationToken)
    {
        var names = files.Select(file => file.File).ToList();
        _overrides.Clear();

        await _server.AskAsync("analysis.setSubscriptions", new JsonObject { ["subscriptions"] = new JsonObject { ["OVERRIDES"] = Listed(names) } }, cancellationToken).ConfigureAwait(false);
        await _server.AskAsync("analysis.setPriorityFiles", new JsonObject { ["files"] = Listed(names) }, cancellationToken).ConfigureAwait(false);

        var links = files.Select(file => (file.File, Asked: _server.AskAsync("analysis.getNavigation", new JsonObject { ["file"] = file.File, ["offset"] = 0, ["length"] = file.Length }, cancellationToken))).ToList();
        var answers = new Dictionary<string, (IReadOnlyDictionary<int, IReadOnlyList<DartTarget>> Links, string? Refused)>(StringComparer.Ordinal);

        foreach (var (file, asked) in links)
        {
            try
            {
                answers[file] = (await asked.ConfigureAwait(false) is { } told ? LinksOf(told) : new Dictionary<int, IReadOnlyList<DartTarget>>(), null);
            }
            catch (ToolServerException ex) when (ex.Refused is { } refused)
            {
                // It fails on a file it finds a fault of its own in, and goes on with the others.
                answers[file] = (new Dictionary<int, IReadOnlyList<DartTarget>>(), refused);
            }
        }

        await ToldOfAsync(names, cancellationToken).ConfigureAwait(false);

        return answers.ToDictionary(
            answer => answer.Key,
            answer =>
            {
                var told = _overrides.TryRemove(answer.Key, out var overrides);
                return new DartAnswer(
                    answer.Value.Links,
                    told ? OverridesOf(overrides) : [],
                    _faults.TryRemove(answer.Key, out var faults) ? FaultsOf(faults) : [],
                    answer.Value.Refused ?? (told ? null : "it told nothing of what its members override"));
            },
            StringComparer.Ordinal);
    }

    /// <summary>
    /// Whether what stands at each of <paramref name="places"/> of <paramref name="file"/> is of the type <c>dynamic</c>, which Dart looks a member of up
    /// as it runs: what tells a name it binds to nothing for that from one that names a record's field, or a function's own call.
    /// </summary>
    /// <param name="file">One of the files asked last.</param>
    /// <param name="places">Each place.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    public async Task<IReadOnlySet<int>> DynamicAsync(string file, IReadOnlyList<int> places, CancellationToken cancellationToken)
    {
        var found = new HashSet<int>();

        // One at a time: the analyzer lets go of such a question once another comes, as an editor's pointer moves on, and answers it with nothing.
        foreach (var at in places)
        {
            Work.Step();

            try
            {
                if (await _server.AskAsync("analysis.getHover", new JsonObject { ["file"] = file, ["offset"] = at }, cancellationToken).ConfigureAwait(false) is { } told && told.TryGetProperty("hovers", out var hovers) && hovers.EnumerateArray().Any(each => each.TryGetProperty("staticType", out var type) && type.GetString() == "dynamic"))
                {
                    found.Add(at);
                }
            }
            catch (ToolServerException ex) when (ex.Refused is not null)
            {
                // What it cannot tell of a place it bound to nothing is what cannot be told: a doubt.
                found.Add(at);
            }
        }

        return found;
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await _server.DisposeAsync().ConfigureAwait(false);
        _told.Dispose();
    }

    /// <summary>Waits until it told the overrides of each of <paramref name="files"/>, or has nothing left to do: a file it failed on is told of never.</summary>
    private async Task ToldOfAsync(IReadOnlyList<string> files, CancellationToken cancellationToken)
    {
        while (!files.All(_overrides.ContainsKey))
        {
            if (_idle)
            {
                // What it told before it said so has come by the time it answers this.
                await _server.AskAsync("server.getVersion", null, cancellationToken).ConfigureAwait(false);

                if (_idle)
                {
                    return;
                }
            }

            using var waiting = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var told = _told.WaitAsync(waiting.Token);
            var first = await Task.WhenAny(told, _server.Ended).ConfigureAwait(false);

            if (first != told)
            {
                await waiting.CancelAsync().ConfigureAwait(false);
            }

            await first.ConfigureAwait(false);
        }
    }

    /// <summary>Takes what it tells of itself, on the thread that reads it.</summary>
    private void Told(string name, JsonPart? parameters)
    {
        switch (name)
        {
            case "analysis.overrides" when parameters is { } told:
                _overrides[told.GetProperty("file").GetString()!] = told.GetProperty("overrides");
                break;

            case "analysis.errors" when parameters is { } told:
                _faults[told.GetProperty("file").GetString()!] = told.GetProperty("errors");
                return;

            case "server.status" when parameters is { } told && told.TryGetProperty("analysis", out var analysis):
                _idle = !analysis.GetProperty("isAnalyzing").GetBoolean();
                break;

            default:
                return;
        }

        _told.Release();
    }

    private static JsonArray Listed(IEnumerable<string> files) => new([.. files.Select(file => (JsonNode)file)]);

    private static Dictionary<int, IReadOnlyList<DartTarget>> LinksOf(JsonPart told)
    {
        var files = told.GetProperty("files").EnumerateArray().Select(file => file.GetString()!).ToList();
        var targets = told.GetProperty("targets").EnumerateArray()
            .Select(target => new DartTarget(new CodePlace(files[target.GetProperty("fileIndex").GetInt32()], target.GetProperty("offset").GetInt32()), string.Intern(target.GetProperty("kind").GetString()!), target.GetProperty("startLine").GetInt32()))
            .ToList();
        var links = new Dictionary<int, IReadOnlyList<DartTarget>>();

        foreach (var region in told.GetProperty("regions").EnumerateArray())
        {
            Work.Step();
            links[region.GetProperty("offset").GetInt32()] = [.. region.GetProperty("targets").EnumerateArray().Select(target => targets[target.GetInt32()]).Distinct()];
        }

        return links;
    }

    private static List<DartOverride> OverridesOf(JsonPart told)
        => [.. told.EnumerateArray().Select(each => new DartOverride(
            each.GetProperty("offset").GetInt32(),
            each.TryGetProperty("superclassMember", out var super) ? MemberOf(super) : null,
            each.TryGetProperty("interfaceMembers", out var interfaces) ? [.. interfaces.EnumerateArray().Select(MemberOf).OfType<DartTarget>()] : []))];

    private static DartTarget? MemberOf(JsonPart member)
        => member.GetProperty("element") is var element && element.TryGetProperty("location", out var place)
            ? new DartTarget(new CodePlace(place.GetProperty("file").GetString()!, place.GetProperty("offset").GetInt32()), element.GetProperty("kind").GetString()!, place.GetProperty("startLine").GetInt32())
            : null;

    private static List<DartFault> FaultsOf(JsonPart told)
        => [.. told.EnumerateArray().Where(error => error.GetProperty("severity").GetString() == "ERROR").Select(error => new DartFault(
            error.GetProperty("location").GetProperty("offset").GetInt32(),
            error.GetProperty("location").GetProperty("startLine").GetInt32(),
            $"{error.GetProperty("code").GetString()}: {error.GetProperty("message").GetString()}"))];
}
