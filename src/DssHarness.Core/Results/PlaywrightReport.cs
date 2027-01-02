using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Json;

namespace DssHarness.Core.Results;

/// <summary>One test of a Playwright JSON report, in one of its projects.</summary>
/// <param name="Source">Its source file, whole where the report says what its files are below.</param>
/// <param name="Below">Its source file, as the report names it.</param>
/// <param name="Defined">The file its own lines are in, as the report names it: another, where its source file has that one define it.</param>
/// <param name="Project">Its project, empty where it has no name.</param>
/// <param name="Title">Its title, after those of what it is described in.</param>
/// <param name="Skipped">Whether it is marked to be skipped as it is loaded, so it never runs; one skipped as it runs is not.</param>
/// <param name="Results">How each try of it went; none where it was never started, as in a listing.</param>
internal sealed record PlaywrightTest(
    string Source,
    string Below,
    string Defined,
    string Project,
    string Title,
    bool Skipped,
    IReadOnlyList<(string? Status, double? Seconds)> Results);

/// <summary>
/// The JSON report Playwright Test writes of a run, and of a listing, which is a report of no results: the one reader of
/// that form.
/// </summary>
/// <remarks>
/// Read from the source of Playwright 1.65.1's reporter, and held to the listings and the report 1.65.1 wrote
/// (<c>fixtures/shards/playwright</c>). Its files are named below the
/// root its configuration says, which it writes first; each is an entry of its own, in which every project's tests of it
/// stand together, nested as their descriptions are.
/// </remarks>
internal static class PlaywrightReport
{
    /// <summary>
    /// Tells <paramref name="each"/> every test of the report <paramref name="open"/> opens, one source file held at a
    /// time, and answers the directory its files are below and the Playwright that wrote it, as far as it says them, and
    /// why it could not be read whole; <see langword="null"/> where it was.
    /// </summary>
    /// <param name="open">Opens the report.</param>
    /// <param name="each">Told each test.</param>
    /// <param name="workers">Told how many workers the run it is of has, as the report says it: its command's, else its configuration's, else Playwright's own.</param>
    public static (string? Root, string? Version, string? Problem) Read(Func<Stream> open, Action<PlaywrightTest> each, Action<int>? workers = null)
    {
        ArgumentNullException.ThrowIfNull(open);
        ArgumentNullException.ThrowIfNull(each);

        using var stream = open();
        var tokens = new JsonTokens(stream);
        string? root = null, version = null;
        var found = false;

        try
        {
            if (!tokens.Read() || tokens.TokenType != JsonTokenType.StartObject)
            {
                return (null, null, "it is no report of Playwright's");
            }

            while (tokens.Read() && tokens.TokenType == JsonTokenType.PropertyName)
            {
                var name = tokens.GetString();

                tokens.Read();

                if (name == "config")
                {
                    var config = tokens.TakeNode();

                    root = ResultFiles.TextOf(ResultFiles.Member(config, "rootDir"));
                    version = ResultFiles.TextOf(ResultFiles.Member(config, "version"));

                    if (ResultFiles.Member(config, "workers") is JsonValue said && said.TryGetValue<int>(out var most))
                    {
                        workers?.Invoke(most);
                    }
                }
                else if (name == "suites" && tokens.TokenType == JsonTokenType.StartArray)
                {
                    found = true;

                    while (tokens.Read() && tokens.TokenType != JsonTokenType.EndArray)
                    {
                        TestsOf(tokens.TakeNode(), root, each);
                    }
                }
                else
                {
                    tokens.Skip();
                }
            }

            return (root, version, found ? null : "it is no report of Playwright's");
        }
        catch (JsonException ex)
        {
            return (root, version, $"it is no whole JSON document: {ex.Message}");
        }
    }

    /// <summary>Every test of one source file, however deep what describes it nests: each nested one waits its turn, on no stack of calls.</summary>
    private static void TestsOf(JsonNode? file, string? root, Action<PlaywrightTest> each)
    {
        var waiting = new Stack<(JsonNode? Suite, string Titles)>();
        var below = ResultFiles.TextOf(ResultFiles.Member(file, "file")) ?? string.Empty;
        var source = root is null ? below : $"{root.TrimEnd('/')}/{below}";

        waiting.Push((file, string.Empty));

        while (waiting.TryPop(out var next))
        {
            foreach (var spec in (ResultFiles.Member(next.Suite, "specs") as JsonArray ?? []).OfType<JsonObject>())
            {
                foreach (var test in (ResultFiles.Member(spec, "tests") as JsonArray ?? []).OfType<JsonObject>())
                {
                    each(new PlaywrightTest(
                        source,
                        below,
                        ResultFiles.TextOf(ResultFiles.Member(spec, "file")) ?? below,
                        ResultFiles.TextOf(ResultFiles.Member(test, "projectName")) ?? string.Empty,
                        next.Titles + ResultFiles.TextOf(ResultFiles.Member(spec, "title")),
                        ResultFiles.TextOf(ResultFiles.Member(test, "expectedStatus")) == "skipped",
                        [.. (ResultFiles.Member(test, "results") as JsonArray ?? []).OfType<JsonObject>()
                            .Select(result => (ResultFiles.TextOf(ResultFiles.Member(result, "status")), ResultFiles.NumberOf(ResultFiles.Member(result, "duration")) / 1000))]));
                }
            }

            foreach (var suite in (ResultFiles.Member(next.Suite, "suites") as JsonArray ?? []).OfType<JsonObject>().Reverse())
            {
                waiting.Push((suite, $"{next.Titles}{ResultFiles.TextOf(ResultFiles.Member(suite, "title"))} > "));
            }
        }
    }
}
