using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Runs;

/// <summary>
/// Turns a run's state (<see cref="RunState"/>) into what is printed of it - lines for a person, one JSON object for a program
/// or an agent - for <c>read-run-state</c> and for whoever says a run's state within an answer of its own. Counts come first,
/// each thing is said once, and what is not told is said with why.
/// </summary>
public static class RunStateReports
{
    /// <summary>The run as one JSON object: what is null of it left out, and what is not told under <c>untold</c>, each reason once with all it is of.</summary>
    /// <param name="run">The run.</param>
    /// <param name="shown">How a path of this machine is said to whoever reads the answer.</param>
    public static JsonObject Node(RunState run, Func<string, string> shown)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(shown);

        var node = new JsonObject { ["run"] = run.Run, ["runDirectory"] = shown(run.RunDirectory) };

        Put(node, "command", run.Command);
        node["state"] = Word(run.State);

        if (run.Dispatcher is { } dispatcher)
        {
            node["dispatcher"] = new JsonObject
            {
                ["named"] = dispatcher.Named,
                ["processId"] = dispatcher.ProcessId,
                ["here"] = dispatcher.Here,
                ["stands"] = dispatcher.Stands,
            };
        }

        Put(node, "seconds", run.For.Seconds);
        Put(node, "runExitCode", run.ExitCode);
        Put(node, "verdict", run.Verdict);
        Put(node, "runSummary", run.Summary);
        node["legs"] = new JsonArray([.. run.Legs.Select(leg => (JsonNode)LegNode(leg, run.Run, shown))]);
        PutUntold(node, [("runExitCode", run.EndUntold), ("seconds", run.For.Untold), .. run.Untold.Select(why => ("legs", (string?)why))]);

        return node;
    }

    /// <summary>The run as lines: its own first, then each leg's, each leg's tests and phases under it, and where its records are.</summary>
    /// <param name="run">The run.</param>
    /// <param name="shown">How a path of this machine is said to whoever reads the answer.</param>
    /// <param name="indent">What each line begins with.</param>
    public static IReadOnlyList<string> Lines(RunState run, Func<string, string> shown, string indent = "")
    {
        ArgumentNullException.ThrowIfNull(indent);

        return [.. LinesOf(Node(run, shown)).Select(line => indent + line)];
    }

    /// <summary>The run's own line: its command, how it stands and for how long, and what it ended in.</summary>
    /// <param name="run">The run.</param>
    public static string Line(RunState run) => LineOf(Node(run, path => path));

    /// <summary>What a raw reading of a run's file gave: each line as it was written, a line of JSON as its value and a damaged one as its text.</summary>
    /// <param name="file">The file, as whoever reads the answer is told it.</param>
    /// <param name="part">What was read.</param>
    /// <param name="json">Whether its lines are JSON.</param>
    public static JsonObject RawNode(string file, LogPart part, bool json)
    {
        ArgumentNullException.ThrowIfNull(part);

        return new JsonObject
        {
            ["file"] = file,
            ["first"] = part.First,
            ["lines"] = new JsonArray([.. part.Lines.Select(line => json ? JsonDepth.NodeOrText(line) : JsonValue.Create(line))]),
            ["next"] = part.Next,
            ["more"] = part.More,
        };
    }

    /// <summary>The document of <c>read-run-state</c>: how it ended, the run, and what was read raw, with the same members on every exit.</summary>
    /// <param name="exitCode">The code the command exits with.</param>
    /// <param name="summary">The line it ends on.</param>
    /// <param name="run">The run's state, as <see cref="Node"/> gives it; <see langword="null"/> where none was read.</param>
    /// <param name="raw">What was read raw, as <see cref="RawNode"/> gives it; <see langword="null"/> where nothing was.</param>
    public static string Document(int exitCode, string summary, JsonObject? run = null, JsonObject? raw = null)
        => ReportJson.Stopped(exitCode, summary, new JsonObject { ["run"] = run, ["raw"] = raw });

    /// <summary>
    /// The lines of a run as its JSON holds it (<see cref="Node"/>), whichever machine wrote that: the one text of a run's
    /// state, so what a host answers of its own run is said in the words this machine says its own in.
    /// </summary>
    private static IEnumerable<string> LinesOf(JsonObject run)
        =>
        [
            LineOf(run),
            .. Why(run, "legs") is { } why ? [$"untold: {why}"] : Array.Empty<string>(),
            .. Each(run, "legs").SelectMany(LegLines),
            $"records: {Text(run, "runDirectory")}",
        ];

    private static string LineOf(JsonObject run)
        => $"run {Text(run, "run")}: {(Text(run, "command") is { } command ? $"{command}, " : string.Empty)}" + Text(run, "state") switch
        {
            "running" => $"running {Spanned("for", run)} ({Text((run["dispatcher"] as JsonObject)!, "named")})",
            "abandoned" => "abandoned: its dispatcher ended without writing how the run ended",
            _ when Text(run, "runExitCode") is { } code =>
                $"ended {(Text(run, "verdict") is { } verdict ? $"{verdict}, " : string.Empty)}exit {code} "
                + $"{Spanned("after", run)}{(Text(run, "runSummary") is { } summary ? $": {summary}" : string.Empty)}",
            _ => $"how it ended is untold: {Why(run, "runExitCode")}",
        };

    private static IEnumerable<string> LegLines(JsonObject leg)
    {
        var name = Text(leg, "leg");
        var host = Text(leg, "host") is { } on ? $" on {on}" : string.Empty;

        yield return $"{name}  " + Text(leg, "state") switch
        {
            "ended" => $"{Text(leg, "verdict")}{host}{(Seconds(leg, "seconds") is { } seconds ? $" in {Said(seconds)}" : string.Empty)}{(Text(leg, "detail") is { } detail ? $": {detail}" : string.Empty)}",
            "onAHost" => $"running{host}: run {Text(leg, "hostRun")} in '{Text(leg, "hostTree")}'",
            "unfinished" => $"unfinished{host}: {LeftAt(leg)}",
            "admitting" => $"waiting{host} for its machine",
            "placed" => $"placed{host}: nothing of its work has begun",
            _ => $"running{host}",
        };

        foreach (var wait in Each(leg, "waiting"))
        {
            yield return $"  waiting: {(Text(wait, "asking") is { } asking && asking != name ? $"{asking}, " : string.Empty)}{Waits(wait)}";
        }

        if (leg["waited"] is JsonArray { Count: > 0 })
        {
            yield return $"  waited to be let start: {LegWaits.Said(Each(leg, "waited").Select(wait => (Text(wait, "for")!, Seconds(wait, "seconds") ?? 0)))}";
        }

        // Those of a leg left unfinished are on its own line, as they stood by then.
        if (leg["tests"] is JsonObject tests && Text(leg, "state") != "unfinished")
        {
            yield return $"  tests: {Counts(tests)}";

            foreach (var test in Each(tests, "current"))
            {
                yield return $"  now: {ReportText.Printable(Text(test, "test")!)} {(Seconds(test, "seconds") is { } ran ? $"for {Said(ran)}" : $"for a time untold: {Why(test, "seconds") ?? Why(tests, "seconds")}")}";
            }
        }

        foreach (var phase in Each(leg, "phases"))
        {
            yield return PhaseLine(phase);

            if (phase["last"] is JsonObject last)
            {
                yield return $"    last: {ReportText.Printable(Text(last, "text")!)} (line {Text(last, "line")}{(Seconds(last, "secondsAgo") is { } ago ? $", {Said(ago)} ago" : string.Empty)})";
            }
        }

        if (leg["there"] is JsonObject there)
        {
            foreach (var line in LinesOf(there))
            {
                yield return $"  {line}";
            }
        }

        foreach (var read in leg["readLogs"] as JsonArray ?? [])
        {
            yield return $"  read its log there: {read!.ToWords()}";
        }

        foreach (var untold in Each(leg, "untold"))
        {
            yield return $"  untold: {Text(untold, "why")}";
        }
    }

    /// <summary>
    /// Each leg of <paramref name="run"/> that ended with no line of its own, as whoever stopped the run is told it: how far it
    /// had come, then the log of what it was in. Never a verdict: what was not red by then is not said to have passed.
    /// </summary>
    /// <param name="run">The run.</param>
    /// <param name="shown">How a path of this machine is said to whoever reads the answer.</param>
    public static IReadOnlyList<string> LeftUnfinished(RunState run, Func<string, string> shown)
        =>
        [
            .. LegsLeft(run, shown).Select(leg =>
            {
                var host = Text(leg, "host") is { } on ? $" on {on}" : string.Empty;
                var logs = leg["logsBrought"] is JsonArray brought ? [.. brought.Select(log => log!.ToWords())] : LeftOpen(leg).Select(phase => Text(phase, "log")).OfType<string>().ToList();
                var untold = Text(leg, "host") is null ? null : ReportText.Apart(Each(leg, "untold").Select(why => Text(why, "why")));

                return $"{Text(leg, "leg")}{host}: {LeftAt(leg)}{(untold is { Length: > 0 } ? $"; {untold}" : string.Empty)}{string.Concat((leg["readLogs"] as JsonArray ?? []).Select(read => $"; read it with '{read!.ToWords()}'"))}{(logs.Count > 0 ? $"; {(logs.Count == 1 ? "log" : "logs")} {string.Join(", ", logs.Select(log => $"'{log}'"))}" : string.Empty)}";
            }),
        ];

    /// <summary>The same legs, each as the JSON of a run's state holds it (<see cref="Node"/>).</summary>
    /// <param name="run">The run.</param>
    /// <param name="shown">How a path of this machine is said to whoever reads the answer.</param>
    public static IReadOnlyList<JsonObject> LegsLeft(RunState run, Func<string, string> shown)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(shown);

        return [.. run.Legs.Where(leg => leg.State == LegStanding.Unfinished).Select(leg => LegNode(leg, run.Run, shown))];
    }

    /// <summary>The phases a host's run of one leg was in as it was left, of the document the host answered with; none where it left none open.</summary>
    /// <param name="answer">The document of <c>read-run-state</c>.</param>
    internal static IReadOnlyList<string> LeftOpenThere(JsonObject answer)
        => TheirLeg(answer["run"]) is { } leg ? [.. LeftOpen(leg).Select(phase => Text(phase, "phase")!)] : [];

    /// <summary>Whether the run a host's document tells of still runs there.</summary>
    /// <param name="answer">The document of <c>read-run-state</c>.</param>
    internal static bool RunsStill(JsonObject answer) => answer["run"] is JsonObject run && Text(run, "state") == Word(RunStanding.Running);

    /// <summary>The one leg a host's run was asked of.</summary>
    private static JsonObject? TheirLeg(JsonNode? run) => run is JsonObject there ? Each(there, "legs").FirstOrDefault() : null;

    /// <summary>The phases a leg was in as it was left.</summary>
    private static IReadOnlyList<JsonObject> LeftOpen(JsonObject leg)
        => [.. Each(leg, "phases").Where(phase => Text(phase, "stop") == "cut" || Text(phase, "state") == "unfinished")];

    /// <summary>
    /// How far a leg that was left with no line of its own had come: what it was in and for how long, how many of its tests had
    /// ended, which were red by then and which ran - and why, of what its runner does not say.
    /// </summary>
    private static string LeftAt(JsonObject leg)
    {
        // Of a leg a host ran, its host's own word of it: what it had come to there is told of the run there, once that has ended. One
        // that ended there as the stop came has a verdict there and none here.
        if (TheirLeg(leg["there"]) is { } theirs)
        {
            if (Text((JsonObject)leg["there"]!, "state") == Word(RunStanding.Running))
            {
                return "this run ended with no line of it, and its host's run of it goes on there";
            }

            return Text(theirs, "state") == "ended" ? "the stop came as its host's run of it ended, and its line did not reach this machine" : LeftAt(theirs);
        }

        var open = LeftOpen(leg);

        if (open.Count == 0)
        {
            return Each(leg, "phases").LastOrDefault() is { } last ? $"stopped after its {Text(last, "phase")}, with none of its phases open"
                : Text(leg, "host") is not null ? "the run ended with no line of it"
                : "stopped before any of its work began";
        }

        var ran = open.Select(phase => Seconds(phase, "seconds")).Max();
        var said = $"stopped {(ran is { } seconds ? $"after {Said(seconds)} " : string.Empty)}in {ReportText.Listed(open.Select(phase => Text(phase, "phase")!), "and")}";

        return leg["tests"] is JsonObject tests ? $"{said}: {ByThen(tests, [.. open.SelectMany(phase => (phase["red"] as JsonArray ?? []).Select(test => test!.ToWords())).Distinct(StringComparer.Ordinal)])}" : said;
    }

    private static string ByThen(JsonObject tests, IReadOnlyList<string> named)
    {
        long? Count(string name) => tests[name] is JsonValue value && long.TryParse(value.ToText(), NumberStyles.None, CultureInfo.InvariantCulture, out var count) ? count : null;

        var ended = Count("ended") ?? Count("passed") + Count("failed") + Count("skipped");
        var red = Math.Max(Count("failed") ?? 0, named.Count);
        var running = Each(tests, "current").Select(test => ReportText.Printable(Text(test, "test")!)).ToList();

        return ReportText.Apart(
        [
            ended is { } many ? $"{ReportText.Counted(many, "test")} had ended{(Count("total") is { } total ? $" of {total}" : string.Empty)}"
                : $"how many of its tests had ended is untold: {Why(tests, "passed") ?? Why(tests, "failed") ?? Why(tests, "skipped")}",
            red > 0 ? $"{red} red by then{(named.Count > 0 ? $": {string.Join(", ", named.Select(ReportText.Printable))}" : string.Empty)}"
                : Count("failed") is not null ? "none red by then"
                : "none printed as red by then",
            .. running.Count > 0 ? [$"running: {string.Join(", ", running)}"] : Array.Empty<string>(),
        ]);
    }

    private static string PhaseLine(JsonObject phase)
    {
        var state = Text(phase, "state");
        var exit = Text(phase, "exitCode");
        var line = $"  {(Text(phase, "of") is { } of ? $"{of}/" : string.Empty)}{Text(phase, "phase")} " + state switch
        {
            "running" => $"running {Spanned("for", phase)}",
            "unfinished" => "unfinished",
            _ => $"{Ended(phase)} {Spanned("after", phase)}",
        };

        // A phase holds counts of its own only where they are not its leg's.
        if (phase["tests"] is JsonObject tests)
        {
            line += $": {Counts(tests)}";
        }

        if (Why(phase, "log") is { } why)
        {
            line += $" ({why})";
        }

        // Where to look further, of a phase there is a reason to look into.
        return Text(phase, "log") is { } log && !(state == "ended" && exit == "0") ? $"{line}, log '{log}'" : line;
    }

    private static string Ended(JsonObject phase)
        => Text(phase, "stop") switch
        {
            "silence" => "stopped by its silence bound",
            "wallClock" => "stopped by its wall-clock bound",
            "cut" => "cut",
            _ => $"exit {Text(phase, "exitCode")}",
        };

    private static string Waits(JsonObject wait)
        => Text(wait, "stage") switch
        {
            "memory" => "for its machine's memory in use to fall",
            "room" => "for the room its build needs on its machine's disk",
            _ when wait["ahead"] is JsonArray { Count: > 0 } ahead => $"in its machine's queue, behind {ReportText.Listed(ahead.Select(tenant => tenant!.ToWords()), "and")}",
            _ => "in its machine's queue",
        };

    /// <summary>The counts told, then those that are not, each reason once.</summary>
    private static string Counts(JsonObject tests)
    {
        var told = string.Join(
            ", ",
            [
                .. new[] { "passed", "failed", "skipped" }.Where(name => tests[name] is not null).Select(name => $"{Text(tests, name)} {name}"),
                .. Text(tests, "ended") is { } ended ? [$"{ended} ended"] : Array.Empty<string>(),
                .. Text(tests, "total") is { } total ? [$"of {total}"] : Array.Empty<string>(),
            ]);

        // How long a test has run is said where the test is.
        var untold = Each(tests, "untold")
            .Select(group => (Of: (group["of"] as JsonArray ?? []).Select(name => name!.ToWords()).Where(name => name != "seconds").ToList(), Why: Text(group, "why")))
            .Where(group => group.Of.Count > 0)
            .Select(group => $"{ReportText.Listed(group.Of, "and")} untold: {group.Why}");

        return ReportText.Apart([.. told.Length > 0 ? [told] : Array.Empty<string>(), .. untold]);
    }

    private static string Spanned(string word, JsonObject of) => Seconds(of, "seconds") is { } seconds ? $"{word} {Said(seconds)}" : $"{word} a time untold: {Why(of, "seconds")}";

    private static string Said(double seconds) => LedgerReport.SaidDuration(TimeSpan.FromSeconds(seconds));

    /// <summary>The member as the text or the number it is; <see langword="null"/> where it is not there.</summary>
    private static string? Text(JsonObject node, string name) => node[name] is JsonValue value ? value.ToWords() : null;

    private static double? Seconds(JsonObject node, string name)
        => node[name] is JsonValue value && double.TryParse(value.ToText(), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) ? seconds : null;

    private static IEnumerable<JsonObject> Each(JsonObject node, string name) => (node[name] as JsonArray ?? []).OfType<JsonObject>();

    /// <summary>Why the member <paramref name="of"/> names is not told; <see langword="null"/> where nothing says.</summary>
    private static string? Why(JsonObject node, string of)
        => Each(node, "untold").Where(group => group["of"] is JsonArray names && names.Any(name => name?.ToWords() == of)).Select(group => Text(group, "why")).ToList() is { Count: > 0 } whys
            ? ReportText.Apart(whys)
            : null;

    /// <summary>Whether each phase's counts are said beside the leg's: where they are not those same counts.</summary>
    private static bool Apart(LegState leg) => leg.Tests is null || leg.Phases.Count(phase => phase.Tests is not null) > 1;

    private static JsonObject LegNode(LegState leg, string run, Func<string, string> shown)
    {
        var node = new JsonObject { ["leg"] = leg.Leg, ["state"] = Word(leg.State) };

        Put(node, "host", leg.Host);
        Put(node, "hostRun", leg.HostRun);
        Put(node, "hostTree", leg.HostTree);
        Put(node, "verdict", leg.Verdict);
        Put(node, "detail", leg.Detail);
        Put(node, "seconds", leg.Seconds);

        if (leg.Tests is { } tests)
        {
            node["tests"] = TestsNode(tests, phased: leg.Phases.Count > 1);
        }

        if (leg.Waiting.Count > 0)
        {
            node["waiting"] = new JsonArray([.. leg.Waiting.Select(WaitNode)]);
        }

        if (leg.Waited.Count > 0)
        {
            node["waited"] = new JsonArray([.. leg.Waited.Select(wait => (JsonNode)LegWaits.Node(wait.Stage, wait.Seconds))]);
        }

        if (leg.Phases.Count > 0)
        {
            var apart = Apart(leg);

            node["phases"] = new JsonArray([.. leg.Phases.Select(phase => (JsonNode)PhaseNode(phase, apart, shown))]);
        }

        if (leg.Brought.Count > 0)
        {
            node["logsBrought"] = new JsonArray([.. leg.Brought.Select(log => (JsonNode)shown(log))]);
        }

        var told = (leg.There ?? leg.Left)?.Document;

        Put(node, "there", told?["run"]?.Copy());

        // Nothing is copied here by a reading, so it names the command that reads each log where it is.
        if (told is not null && leg.Brought.Count == 0 && LeftOpenThere(told) is { Count: > 0 } open)
        {
            node["readLogs"] = new JsonArray([.. open.Select(phase => (JsonNode)$"{Hosts.ToolPackage.Command} {RunStateService.CommandName} {run} --raw {RunStateService.RawLog} --phase \"{leg.Leg}/{phase}\" --hosts")]);
        }

        PutUntold(node, leg.Untold.Select(why => ("phases", (string?)why)));

        return node;
    }

    private static JsonNode WaitNode((string Asking, AdmissionTold Told) wait)
    {
        var node = new JsonObject { ["asking"] = wait.Asking, ["stage"] = Word(wait.Told.Stage) };

        if (wait.Told.Ahead is { } ahead)
        {
            node["ahead"] = new JsonArray([.. ahead.Tenants.Select(tenant => (JsonNode)tenant)]);
        }

        return node;
    }

    private static JsonObject PhaseNode(PhaseState phase, bool apart, Func<string, string> shown)
    {
        var node = new JsonObject { ["phase"] = phase.Phase };

        Put(node, "of", phase.Of);
        node["state"] = Word(phase.State);
        Put(node, "exitCode", phase.ExitCode);
        Put(node, "stop", phase.Stop is { } stop ? Word(stop) : null);
        Put(node, "seconds", phase.For.Seconds);

        if (apart && phase.Tests is { } tests)
        {
            node["tests"] = TestsNode(tests with { Current = null }, phased: false);
        }

        if (phase.Red.Count > 0)
        {
            node["red"] = new JsonArray([.. phase.Red.Select(test => (JsonNode)test)]);
        }

        if (phase.Last is { } last)
        {
            var said = new JsonObject { ["text"] = last.Text, ["line"] = last.Line };

            Put(said, "secondsAgo", last.Ago.Seconds);
            node["last"] = said;
        }

        Put(node, "log", phase.Log is { } log ? shown(log) : null);
        PutUntold(node, [("seconds", phase.For.Untold), .. phase.Untold.Select(why => ("log", (string?)why))]);

        return node;
    }

    /// <summary>The counts as one object.</summary>
    /// <param name="tests">The counts.</param>
    /// <param name="phased">Whether each test running now names the phase that runs it.</param>
    private static JsonObject TestsNode(TestCounts tests, bool phased)
    {
        var node = new JsonObject();

        Put(node, "passed", tests.Passed);
        Put(node, "failed", tests.Failed);
        Put(node, "skipped", tests.Skipped);
        Put(node, "ended", tests.EndedSoFar);
        Put(node, "total", tests.Total);
        Put(node, "totalSaid", tests.TotalSaid);

        // Why a running test's time is untold is said once where it is every one's, and else on the test it is of.
        var current = tests.Current ?? [];
        var shared = current.Select(test => test.For.Untold).Distinct(StringComparer.Ordinal).ToList() is [var only] ? only : null;

        if (current.Count > 0)
        {
            node["current"] = new JsonArray([.. current.Select(test => CurrentNode(test, phased, shared is null))]);
        }

        PutUntold(node, [.. tests.Untold.Select(why => (why.Key, (string?)why.Value)), ("seconds", shared)]);

        return node;
    }

    private static JsonNode CurrentNode(CurrentTest test, bool phased, bool apart)
    {
        var node = new JsonObject { ["test"] = test.Test, ["line"] = test.Line };

        Put(node, "seconds", test.For.Seconds);
        Put(node, "phase", phased ? test.Phase : null);
        PutUntold(node, [("seconds", apart ? test.For.Untold : null)]);

        return node;
    }

    private static void Put(JsonObject node, string name, JsonNode? value)
    {
        if (value is not null)
        {
            node[name] = value;
        }
    }

    /// <summary>Puts what is not told and why, each reason once with the names of all it is of; nothing where all is told.</summary>
    private static void PutUntold(JsonObject node, IEnumerable<(string Of, string? Why)> untold)
    {
        var said = ByReason(untold);

        if (said.Count > 0)
        {
            node["untold"] = new JsonArray(
                [.. said.Select(group => (JsonNode)new JsonObject { ["of"] = new JsonArray([.. group.Of.Select(name => (JsonNode)name)]), ["why"] = group.Why })]);
        }
    }

    private static List<(string Why, IReadOnlyList<string> Of)> ByReason(IEnumerable<(string Of, string? Why)> untold)
        => [.. untold.Where(one => one.Why is not null).GroupBy(one => one.Why!, StringComparer.Ordinal).Select(group => (group.Key, (IReadOnlyList<string>)[.. group.Select(one => one.Of)]))];

    private static string Word<T>(T standing)
        where T : struct, Enum
        => JsonNamingPolicy.CamelCase.ConvertName(standing.ToString());
}
