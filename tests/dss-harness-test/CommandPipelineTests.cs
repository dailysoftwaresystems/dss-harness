using System.Text.Json.Nodes;
using DssHarness.Core.Application;
using DssHarness.Core.Application.Legs;
using DssHarness.Core.Composition;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Secrets;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// The lifecycle every command shares, in the one place that owns it: the document the whole of standard output from
/// the first line, the run named before anything could refuse it, what the body answered rendered as it has always
/// been, the end that runs however the command ended - and the ends an operation of its own leaves to it, each even
/// where the one before it threw.
/// </summary>
public sealed class CommandPipelineTests : IDisposable
{
    private readonly TempDirectory _tree = new();

    /// <summary>A directory refused before the body runs ends with the usage code, its document the whole of standard output.</summary>
    [Fact]
    public async Task ARefusedDirectory_EndsWithTheUsageCode_AndTheStoppedFormOfItsDocument()
    {
        var kit = Begin(
            directory: Path.Combine(_tree.Path, "not-there"),
            document: DocumentKind.Own,
            stopped: (_, exitCode, summary) => $"stopped {exitCode}: {summary}");

        var completion = await kit.Session.RunAsync((scope, _) => Task.FromResult(CommandOutcome.Ok("never reached")), CancellationToken.None);

        Assert.Equal(HarnessExit.UsageError, completion.ExitCode);
        Assert.Null(completion.Outcome);
        Assert.Equal(
            $"stopped {HarnessExit.UsageError}: Directory '{Path.Combine(_tree.Path, "not-there")}' does not exist." + kit.Output.NewLine,
            kit.Output.ToString());
        Assert.Equal(
            [$"test: FAIL - Directory '{Path.Combine(_tree.Path, "not-there")}' does not exist."],
            Lines(kit.Error));
    }

    /// <summary>
    /// A directory that could not be looked at - under a parent this user may not search - stops the command before the
    /// body runs in the code of a file failure the harness met (16), its document the whole of standard output: never a
    /// usage error saying the directory does not exist, which it may.
    /// </summary>
    [Fact]
    public async Task ADirectoryThatCouldNotBeLookedAt_EndsInTheCodeOfAFileFailure_NeverAsAUsageError()
    {
        var hidden = Path.Combine(_tree.Path, "hidden");
        var kit = Begin(
            directory: hidden,
            document: DocumentKind.Own,
            stopped: (_, exitCode, summary) => $"stopped {exitCode}: {summary}");
        kit.Services.Set(typeof(IFileSystem), new UnlookedAt(new PhysicalFileSystem(FilePermissionsFactory.Create()), hidden));

        var completion = await kit.Session.RunAsync((scope, _) => Task.FromResult(CommandOutcome.Ok("never reached")), CancellationToken.None);

        Assert.Equal(HarnessExit.FileFailed, completion.ExitCode);
        Assert.Null(completion.Outcome);
        Assert.Equal(
            $"stopped {HarnessExit.FileFailed}: Directory '{hidden}' could not be looked at: {UnlookedAt.Why}." + kit.Output.NewLine,
            kit.Output.ToString());
    }

    /// <summary>
    /// The run is named in the command's first line, before anything could refuse it - and read back by the one reader
    /// that has to find it again, wherever the command went on to fail.
    /// </summary>
    [Fact]
    public async Task TheRunIsNamedInTheFirstLine_BeforeAnythingCouldRefuseIt()
    {
        var kit = Begin(directory: Path.Combine(_tree.Path, "not-there"), beginsRun: true);

        var completion = await kit.Session.RunAsync((scope, _) => Task.FromResult(CommandOutcome.Ok("never reached")), CancellationToken.None);

        Assert.Equal(HarnessExit.UsageError, completion.ExitCode);
        Assert.NotNull(completion.Run);
        Assert.True(RunLine.TryRead(Assert.Single(Lines(kit.Output)), "test", out var run));
        Assert.Equal(completion.Run, run);
    }

    /// <summary>
    /// A program that reads the output is told the run once: by the line the command ends on where that names it, before that
    /// line where it does not, and in a line of its own once the command has gone on for a minute, for whoever would stop it.
    /// </summary>
    /// <param name="names">Whether the line the command ends on names the run.</param>
    /// <param name="goesOn">Whether the command goes on for a minute.</param>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void AProgramThatReads_IsToldTheRunOnce_OrAsTheCommandGoesOn(bool names, bool goesOn)
    {
        var clock = new TimedClock();
        var run = RunId.New();
        using var written = new StringWriter();
        var output = new ConsoleHarnessOutput(written, written, verbose: false, watched: false);
        var end = new CommandReported("test", CommandOutcome.Ok(names ? $"passed, runs/{run.Value}" : "passed"));

        output.Publish(new RunBegan("test", run));

        using (var naming = new RunNaming(output, "test", run, clock))
        {
            clock.Advance(goesOn ? RunNaming.Long : TimeSpan.FromSeconds(59));
            Assert.Equal(goesOn ? [$"test: run {run.Value}"] : Array.Empty<string>(), Lines(written));
            naming.Ends(end);
            output.Publish(end);
        }

        clock.Advance(TimeSpan.FromMinutes(5));

        Assert.Equal(
            [.. goesOn || !names ? new[] { $"test: run {run.Value}" } : [], $"test: OK - {end.Outcome.Message}"],
            Lines(written));
    }

    /// <summary>A command line that begins no run names none, and its body is handed none.</summary>
    [Fact]
    public async Task ACommandLineThatBeginsNoRun_NamesNone()
    {
        var kit = Begin();
        RunId? seen = RunId.New();

        var completion = await kit.Session.RunAsync(
            (scope, _) =>
            {
                seen = scope.Run;
                return Task.FromResult(CommandOutcome.Ok("done"));
            },
            CancellationToken.None);

        Assert.Null(seen);
        Assert.Null(completion.Run);
        Assert.Equal(["test: OK - done"], Lines(kit.Output));
    }

    /// <summary>What the body answered is rendered as it has always been: its document, its lines, and the line it ends on.</summary>
    [Fact]
    public async Task WhatTheBodyAnswered_IsRenderedAsItAlwaysWas()
    {
        var kit = Begin();

        var completion = await kit.Session.RunAsync(
            (_, _) => Task.FromResult(new CommandOutcome(HarnessExit.Success, "done") with { Data = ["one", "two"], Details = ["a detail"] }),
            CancellationToken.None);

        Assert.Equal(HarnessExit.Success, completion.ExitCode);
        Assert.Equal(["one", "two", "test: a detail", "test: OK - done"], Lines(kit.Output));
        Assert.Empty(Lines(kit.Error));
    }

    /// <summary>A body that answered with a refusal renders its failure line, as it always has.</summary>
    [Fact]
    public async Task ARefusalTheBodyReturned_RendersItsFailureLine()
    {
        var kit = Begin();

        var completion = await kit.Session.RunAsync((_, _) => Task.FromResult(CommandOutcome.Refused("nothing was changed")), CancellationToken.None);

        Assert.Equal(HarnessExit.Refused, completion.ExitCode);
        Assert.Empty(Lines(kit.Output));
        Assert.Equal(["test: FAIL - nothing was changed"], Lines(kit.Error));
    }

    /// <summary>
    /// A body that met a path whose destination could not be told, and let it through, ends refused - the harness could not
    /// run past the place, which is neither what was asked about failing nor a defect, and no trace is shown - with the
    /// stopped form of its document and the line that names the place.
    /// </summary>
    [Fact]
    public async Task AnUntoldPathTheBodyLetThrough_EndsRefused_NamingThePlace_InTheStoppedFormOfItsDocument()
    {
        var kit = Begin(document: DocumentKind.Own, stopped: (_, exitCode, summary) => $"stopped {exitCode}: {summary}");
        var untold = new UntoldPathException(Path.Combine(_tree.Path, "locked", "x"), Path.Combine(_tree.Path, "locked"), "is a directory this process may not look in");
        var refused = KnownCauses.Refusal(untold).Message;

        var completion = await kit.Session.RunAsync((_, _) => throw untold, CancellationToken.None);

        Assert.Equal(HarnessExit.Refused, completion.ExitCode);
        Assert.Equal([$"stopped {HarnessExit.Refused}: {refused}"], Lines(kit.Output));
        Assert.Equal([$"test: FAIL - {refused}"], Lines(kit.Error));
    }

    /// <summary>
    /// A failure of a file the body let through - a full disk, or the system's abort of a call, raised as a cancellation
    /// nobody gave - ends the command in a file failure's code, 16 (HarnessExit.FileFailed), in its own words, alone as beside
    /// another failure of a file, the stopped form of its document carrying it: one reader at the session
    /// (CommandSession.FailAsync, KnownCauses.MeaningAmong). Never the wrapped command's failure, 20: the harness could not
    /// do its work here. Red where a lone one is read by the reader of a command's end alone, an unexpected IOException, 70,
    /// or where a file failure is coded as the wrapped command failing.
    /// </summary>
    /// <param name="how">How the failure is met: a full disk alone, the system's abort alone, or the full disk beside a pipe that closed.</param>
    [Theory]
    [InlineData("alone")]
    [InlineData("aborted")]
    [InlineData("beside")]
    public async Task AFileFailureTheBodyLetThrough_EndsSixteenInItsOwnWords_AloneAsBesideAnother(string how)
    {
        const string Full = "There is not enough space on the disk.";
        const string Closed = "The pipe has been ended.";
        var kit = Begin(document: DocumentKind.Own, stopped: (_, exitCode, summary) => $"stopped {exitCode}: {summary}");
        using var standing = new CancellationTokenSource();
        Exception raised = how switch
        {
            "alone" => new IOException(Full),
            "aborted" => new OperationCanceledException(Full, standing.Token),
            _ => KnownCauses.BesideFailure(new IOException(Full), new IOException(Closed)),
        };

        var completion = await kit.Session.RunAsync((_, _) => throw raised, CancellationToken.None);
        var said = Assert.Single(Lines(kit.Error));

        Assert.Equal(HarnessExit.FileFailed, completion.ExitCode);
        Assert.StartsWith($"test: FAIL - {Full.TrimEnd('.')}", said, StringComparison.Ordinal);
        Assert.DoesNotContain("Unexpected", said, StringComparison.Ordinal);
        Assert.Equal(how == "beside", said.Contains(Closed.TrimEnd('.'), StringComparison.Ordinal));
        Assert.Equal([$"stopped {HarnessExit.FileFailed}: {said["test: FAIL - ".Length..]}"], Lines(kit.Output));
    }

    /// <summary>
    /// Several things the body let through raised together - a defect beside a full disk, or beside a place the walk could
    /// not see past - are answered by what they mean together, each in its own words, the first first: a defect of this
    /// tool's, 70, the stopped form of its document written with that line
    /// (CommandSession.FailAsync, KnownCauses.MeaningAmong). Red where the session reads them by the type they were raised
    /// together as, saying an unexpected AggregateException.
    /// </summary>
    /// <param name="place">Whether what was met beside the defect is a place, rather than a full disk.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SeveralRaisedTogetherTheBodyLetThrough_AreAnsweredByWhatEachIs(bool place)
    {
        var kit = Begin(document: DocumentKind.Own, stopped: (_, exitCode, summary) => $"stopped {exitCode}: {summary}");
        var untold = new UntoldPathException(Path.Combine(_tree.Path, "locked", "x"), Path.Combine(_tree.Path, "locked"), "is a directory this process may not look in");
        var met = place ? KnownCauses.Refusal(untold).Message : "There is not enough space on the disk.";
        var raised = place
            ? KnownCauses.BesideFailure(new InvalidOperationException("the table is broken"), untold)
            : KnownCauses.BesideFailure(new InvalidOperationException("the table is broken"), new IOException("There is not enough space on the disk."));
        var line = $"Unexpected InvalidOperationException: the table is broken. Then, met beside it: {met}";

        var completion = await kit.Session.RunAsync((_, _) => throw raised, CancellationToken.None);

        Assert.Equal(HarnessExit.InternalError, completion.ExitCode);
        Assert.Equal([$"stopped {HarnessExit.InternalError}: {line}"], Lines(kit.Output));
        Assert.Equal([$"test: FAIL - {line}"], Lines(kit.Error));
        Assert.Contains(
            Prose.Words("A command ended by several things raised together (`KnownCauses.KeptBeside`) is answered by what they mean together, each in its own words (`KnownCauses.MeaningAmong`), never as the type .NET raised them together as."),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A failure the body let through as it came, carrying the stopped form of this command's document, is answered with
    /// that form - written with the code and the line the failure means, so it says what the work did before it - and the
    /// failure is read exactly as it came; one carrying another command's form is answered with this command's own, for a
    /// document is never another command's. Red where the session writes its front end's form whatever the failure carries
    /// (CommandSession.FailAsync, RaisedDocuments).
    /// </summary>
    [Theory]
    [InlineData("test", "carried")]
    [InlineData("other", "stopped")]
    public async Task AFailureTheBodyLetThrough_AnswersWithTheFormItCarriesForThisCommand_AndNoOther(string carriedFor, string answered)
    {
        var kit = Begin(document: DocumentKind.Own, stopped: (_, exitCode, summary) => $"stopped {exitCode}: {summary}");
        var raised = new HarnessException(HarnessExit.CommandFailed, "the console has gone");

        RaisedDocuments.Carry(raised, carriedFor, (exitCode, summary) => $"carried {exitCode}: {summary}");

        var completion = await kit.Session.RunAsync((_, _) => throw raised, CancellationToken.None);

        Assert.Equal(HarnessExit.CommandFailed, completion.ExitCode);
        Assert.Equal([$"{answered} {HarnessExit.CommandFailed}: the console has gone"], Lines(kit.Output));
        Assert.Equal(["test: FAIL - the console has gone"], Lines(kit.Error));
    }

    /// <summary>
    /// A body that answered without a document answers with the stopped form of the one it was asked for, so a reader
    /// of the document reads one shape whatever happened.
    /// </summary>
    [Fact]
    public async Task ABodyThatAnsweredWithoutADocument_AnswersWithTheStoppedForm()
    {
        var kit = Begin(document: DocumentKind.Own, stopped: (_, exitCode, summary) => $"stopped {exitCode}: {summary}");

        var completion = await kit.Session.RunAsync((_, _) => Task.FromResult(CommandOutcome.Refused("nothing was changed")), CancellationToken.None);

        Assert.Equal(HarnessExit.Refused, completion.ExitCode);
        Assert.Equal([$"stopped {HarnessExit.Refused}: nothing was changed"], Lines(kit.Output));
    }

    /// <summary>
    /// What the command leaves is said however it ended - the body answering, an exception, a cancellation - each in the
    /// command's own end.
    /// </summary>
    [Theory]
    [InlineData("answered")]
    [InlineData("threw")]
    [InlineData("cancelled")]
    public async Task TheCommandEnd_RunsHoweverTheCommandEnded(string ended)
    {
        var kit = Begin();
        kit.Refusals.Refused();

        var completion = ended switch
        {
            "answered" => await kit.Session.RunAsync((_, _) => Task.FromResult(CommandOutcome.Ok("done")), CancellationToken.None),
            "threw" => await kit.Session.RunAsync((_, _) => throw new HarnessException(HarnessExit.Refused, "refused"), CancellationToken.None),
            _ => await kit.Session.RunAsync((_, _) => throw new OperationCanceledException(new CancellationToken(canceled: true)), CancellationToken.None),
        };

        Assert.Equal(ended switch
        {
            "answered" => HarnessExit.Success,
            "threw" => HarnessExit.Refused,
            _ => HarnessExit.Cancelled,
        }, completion.ExitCode);
        Assert.Contains(Lines(kit.Error), line => line.Contains($"test: WARN - {HostConnector.SyncedCopyNotice}.", StringComparison.Ordinal));
    }

    /// <summary>
    /// Every end an operation of its own handed to this one is run in its own end, however it ended - its body answering,
    /// throwing or cancelled - each even where the one before it threw; and an end that met what an end is expected to
    /// meet, a host gone, is said as a warning and changes no exit code.
    /// </summary>
    [Theory]
    [InlineData("answered")]
    [InlineData("threw")]
    [InlineData("cancelled")]
    public async Task EveryDeferredEnd_IsRunByTheOuterSession_HoweverItEnded(string ended)
    {
        var kit = Begin();
        var ran = new List<string>();

        var completion = await kit.Session.RunAsync(
            (scope, _) =>
            {
                kit.Host.Defer(kit.Session.Id, () => { ran.Add("one"); return Task.CompletedTask; });
                kit.Host.Defer(kit.Session.Id, () => throw new IOException("the host is gone"));
                kit.Host.Defer(kit.Session.Id, () => { ran.Add("two"); return Task.CompletedTask; });

                return ended switch
                {
                    "answered" => Task.FromResult(CommandOutcome.Ok("done")),
                    "threw" => throw new HarnessException(HarnessExit.Refused, "refused"),
                    _ => throw new OperationCanceledException(new CancellationToken(canceled: true)),
                };
            },
            CancellationToken.None);

        Assert.Equal(
            ended switch
            {
                "answered" => HarnessExit.Success,
                "threw" => HarnessExit.Refused,
                _ => HarnessExit.Cancelled,
            },
            completion.ExitCode);
        Assert.Equal(["one", "two"], ran);
        Assert.Equal(
            [
                .. ended switch
                {
                    "answered" => Array.Empty<string>(),
                    "threw" => ["test: FAIL - refused"],
                    _ => ["test: FAIL - Interrupted before completion."],
                },
                "test: WARN - an end this operation was handed could not run: the host is gone.",
            ],
            Lines(kit.Error));
    }

    /// <summary>
    /// The operation's own end that cannot even be built - a registration missing - is a defect of this tool, and is not
    /// swallowed: said as a failure, the operation ends with the code a defect has whatever its body answered, and the
    /// ends handed to it still run.
    /// </summary>
    [Fact]
    public async Task AnOwnEndThatCannotBeBuilt_IsADefect_EndingTheOperationWithItsCode_AndTheEndsHandedToItStillRun()
    {
        var kit = Begin();
        var ran = new List<string>();
        kit.Services.Remove(typeof(CommandEnd));

        var completion = await kit.Session.RunAsync(
            (_, _) =>
            {
                kit.Host.Defer(kit.Session.Id, () => { ran.Add("handed"); return Task.CompletedTask; });
                return Task.FromResult(CommandOutcome.Ok("done"));
            },
            CancellationToken.None);

        Assert.Equal(HarnessExit.InternalError, completion.ExitCode);
        Assert.Equal(["handed"], ran);
        Assert.Equal(["test: OK - done"], Lines(kit.Output));
        Assert.Equal(
            [$"test: FAIL - this operation's own end could not run: Unexpected InvalidOperationException: No service for type '{typeof(CommandEnd).FullName}' has been registered."],
            Lines(kit.Error));
    }

    /// <summary>
    /// What an operation did that every document says (<see cref="IDocumentFacts"/>) is in whatever document it answers
    /// with, however it ends - its body's own, the stopped form where its body answered without one, where it threw, and
    /// where it stopped before its body ran - written by the session after the command, so no command can leave it out.
    /// </summary>
    [Theory]
    [InlineData("answered")]
    [InlineData("refused")]
    [InlineData("threw")]
    [InlineData("stopped")]
    public async Task WhatTheOperationDid_IsInEveryDocumentItAnswersWith_HoweverItEnds(string ending)
    {
        static string Stopped(SessionContext context, int code, string summary)
            => new JsonObject { ["exitCode"] = code, ["summary"] = summary, ["legs"] = new JsonArray() }.ToJsonString();

        var kit = Begin(
            directory: ending == "stopped" ? Path.Combine(_tree.Path, "not-there") : null,
            document: DocumentKind.Own,
            stopped: Stopped);

        kit.Services.Set(typeof(IEnumerable<IDocumentFacts>), new IDocumentFacts[] { new Did(["swept"]), new Did([]) });

        var completion = await kit.Session.RunAsync(
            (_, _) => ending switch
            {
                "answered" => Task.FromResult(CommandOutcome.Ok("done") with { Data = ["""{"exitCode":0,"summary":"done","legs":["a"]}"""], Quiet = true }),
                "refused" => Task.FromResult(CommandOutcome.Refused("nothing was changed")),
                _ => throw DssHarness.Core.Git.GitFailure.Of("git would not answer."),
            },
            CancellationToken.None);

        var (code, summary, legs) = ending switch
        {
            "answered" => (HarnessExit.Success, "done", new JsonArray("a")),
            "refused" => (HarnessExit.Refused, "nothing was changed", new JsonArray()),
            "threw" => (HarnessExit.FileFailed, "git would not answer.", new JsonArray()),
            _ => (HarnessExit.UsageError, $"Directory '{Path.Combine(_tree.Path, "not-there")}' does not exist.", new JsonArray()),
        };

        Assert.Equal(code, completion.ExitCode);
        Assert.Equal(
            new JsonObject { ["exitCode"] = code, ["summary"] = summary, ["legs"] = legs, ["did"] = new JsonArray("swept") }.ToJsonString(ReportJson.Options) + kit.Output.NewLine,
            kit.Output.ToString());
    }

    /// <summary>
    /// An operation that did nothing a document says answers with each document exactly as its command wrote it, and one
    /// that answers with no document has its answer left as it is whatever it did.
    /// </summary>
    [Fact]
    public async Task NothingADocumentSays_LeavesEveryDocumentAsItsCommandWroteIt()
    {
        const string Written = """{"exitCode":0,"summary":"done","legs":["a"]}""";

        var quiet = Begin(document: DocumentKind.Own, stopped: (_, exitCode, summary) => $"stopped {exitCode}: {summary}");
        quiet.Services.Set(typeof(IEnumerable<IDocumentFacts>), new IDocumentFacts[] { new Did([]) });
        await quiet.Session.RunAsync((_, _) => Task.FromResult(CommandOutcome.Ok("done") with { Data = [Written], Quiet = true }), CancellationToken.None);

        var none = Begin();
        none.Services.Set(typeof(IEnumerable<IDocumentFacts>), new IDocumentFacts[] { new Did(["swept"]) });
        await none.Session.RunAsync((_, _) => Task.FromResult(CommandOutcome.Ok("done") with { Data = [Written] }), CancellationToken.None);

        Assert.Equal(Written + quiet.Output.NewLine, quiet.Output.ToString());
        Assert.Equal([Written, "test: OK - done"], Lines(none.Output));
    }

    /// <summary>
    /// A document says the code the process exits with, a defect its end meets included: where a document is asked for,
    /// the end runs before it is written - the answered document's code made the defect's, its other members as the body
    /// gave them, and a stopped one's too - and the last line of standard error, which a machine that ran the command here
    /// reads how it ended off, says the defect after what its body came to (CommandSession.Concluded), as the stopped
    /// document's summary does. Each document says each defect apart too, in metAtItsEnd, in those same words: a machine that
    /// ran the command on this one tells by it a defect its end met from a leg's own, whose code is the same. So too where the
    /// operation stops before its body runs - its directory not there - and its own end cannot even be built: the stop's
    /// words, then the defect, on its last line and in its stopped document's summary. Red where the operation ends on its
    /// body's words alone, or a stop's, beside a code that says a defect, or where a document says no defect apart.
    /// </summary>
    [Fact]
    public async Task ADocument_SaysTheCodeTheProcessExitsWith_ADefectAtItsEndIncluded()
    {
        static string Stopped(SessionContext context, int code, string summary)
            => new JsonObject { ["exitCode"] = code, ["summary"] = summary, ["legs"] = new JsonArray() }.ToJsonString();

        var answered = Begin(document: DocumentKind.Own, stopped: Stopped);
        var answeredEnded = await answered.Session.RunAsync(
            (_, _) =>
            {
                answered.Host.Defer(answered.Session.Id, () => throw new InvalidOperationException("boom"));
                return Task.FromResult(CommandOutcome.Ok("done") with { Data = ["""{"exitCode":0,"summary":"done","legs":["a"]}"""], Quiet = true });
            },
            CancellationToken.None);

        var failed = Begin(document: DocumentKind.Own, stopped: Stopped);
        var failedEnded = await failed.Session.RunAsync(
            (_, _) =>
            {
                failed.Host.Defer(failed.Session.Id, () => throw new InvalidOperationException("boom"));
                throw new HarnessException(HarnessExit.Refused, "refused");
            },
            CancellationToken.None);

        var missing = Path.Combine(_tree.Path, "not-there");
        var stopped = Begin(directory: missing, document: DocumentKind.Own, stopped: Stopped);
        stopped.Services.Remove(typeof(CommandEnd));
        var stoppedEnded = await stopped.Session.RunAsync((_, _) => Task.FromResult(CommandOutcome.Ok("never run")), CancellationToken.None);

        var answeredDocument = JsonNode.Parse(answered.Output.ToString())!.AsObject();
        var failedDocument = JsonNode.Parse(failed.Output.ToString())!.AsObject();
        var stoppedDocument = JsonNode.Parse(stopped.Output.ToString())!.AsObject();

        Assert.Equal(
            (HarnessExit.InternalError, HarnessExit.InternalError, HarnessExit.InternalError),
            (answeredEnded.ExitCode, failedEnded.ExitCode, stoppedEnded.ExitCode));
        Assert.Equal(
            (HarnessExit.InternalError, "done", "a"),
            (answeredDocument["exitCode"]!.GetValue<int>(), answeredDocument["summary"]!.GetValue<string>(), answeredDocument["legs"]![0]!.GetValue<string>()));
        Assert.Equal(
            (HarnessExit.InternalError, "refused. Then, met beside it: an end this operation was handed could not run: Unexpected InvalidOperationException: boom."),
            (failedDocument["exitCode"]!.GetValue<int>(), failedDocument["summary"]!.GetValue<string>()));

        const string Met = "an end this operation was handed could not run: Unexpected InvalidOperationException: boom.";

        Assert.Equal([Met], answeredDocument[CommandSession.MetAtItsEnd]!.AsArray().Select(said => said!.GetValue<string>()));
        Assert.Equal([Met], failedDocument[CommandSession.MetAtItsEnd]!.AsArray().Select(said => said!.GetValue<string>()));
        Assert.Equal([$"test: FAIL - {Met}", $"test: FAIL - done. Then, met beside it: {Met}"], Lines(answered.Error));
        Assert.Equal([$"test: FAIL - {Met}", $"test: FAIL - refused. Then, met beside it: {Met}"], Lines(failed.Error));

        var ownEnd = $"this operation's own end could not run: Unexpected InvalidOperationException: No service for type '{typeof(CommandEnd).FullName}' has been registered.";
        var stoppedSaid = $"Directory '{missing}' does not exist. Then, met beside it: {ownEnd}";

        Assert.Equal(
            (HarnessExit.InternalError, stoppedSaid, 0),
            (stoppedDocument["exitCode"]!.GetValue<int>(), stoppedDocument["summary"]!.GetValue<string>(), stoppedDocument["legs"]!.AsArray().Count));
        Assert.Equal([ownEnd], stoppedDocument[CommandSession.MetAtItsEnd]!.AsArray().Select(said => said!.GetValue<string>()));
        Assert.Equal([$"test: FAIL - {ownEnd}", $"test: FAIL - {stoppedSaid}"], Lines(stopped.Error));
    }

    /// <summary>
    /// A handed end that fails for a defect of this tool ends the operation with the code a defect has, and shows the
    /// defect's trace under verbose, as a command's own failure does, and only there: a warning and a code of success
    /// would leave a defect nobody looks for.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AHandedEndsDefect_EndsTheOperationAsADefect_ItsTraceOnlyUnderVerbose(bool verbose)
    {
        var kit = Begin(verbose: verbose);

        var completion = await kit.Session.RunAsync(
            (_, _) =>
            {
                kit.Host.Defer(kit.Session.Id, () => throw new InvalidOperationException("boom"));
                return Task.FromResult(CommandOutcome.Ok("done"));
            },
            CancellationToken.None);

        var lines = Lines(kit.Error);

        Assert.Equal(HarnessExit.InternalError, completion.ExitCode);
        Assert.Equal("test: FAIL - an end this operation was handed could not run: Unexpected InvalidOperationException: boom.", lines[0]);
        Assert.Equal(verbose, lines.Any(line => line.StartsWith("   at ", StringComparison.Ordinal)));
        Assert.Equal(verbose ? "System.InvalidOperationException: boom" : null, lines.ElementAtOrDefault(1));
    }

    /// <summary>
    /// An end that failed for several hosts at once, raised together by the one maker of several, says each failure, each as
    /// the one reader reads it - a host gone a warning in its own words, a defect a failure - never the first alone, nor the
    /// two read as one by the type they were raised together as (CommandSession.Say). Red where Say flattens a bare
    /// AggregateException and reads each part alone by KnownCauses.Meaning.
    /// </summary>
    [Fact]
    public async Task AnEndThatFailedForSeveralHosts_SaysEachFailure()
    {
        var kit = Begin();

        var completion = await kit.Session.RunAsync(
            (_, _) =>
            {
                kit.Host.Defer(kit.Session.Id, () => throw KnownCauses.Together([new IOException("mac went"), new InvalidOperationException("mini broke")]));
                return Task.FromResult(CommandOutcome.Ok("done"));
            },
            CancellationToken.None);

        Assert.Equal(HarnessExit.InternalError, completion.ExitCode);
        Assert.Equal(
            [
                "test: WARN - an end this operation was handed could not run: mac went.",
                "test: FAIL - an end this operation was handed could not run: Unexpected InvalidOperationException: mini broke.",
            ],
            Lines(kit.Error));
    }

    /// <summary>
    /// A step whose end, handed to its run, meets a defect says it on its own output, once, and the run ends with the code
    /// a defect has: the run has no line of its own for it, and nothing of it is lost because the step had finished. Where the
    /// run answers with a document, its ends run before it says how it ended, and the line it ends on says the step's defect
    /// after its own words, in that defect's. Red where the step's words never reach the run (CommandSession.DefectSaid).
    /// </summary>
    /// <param name="document">Whether the run answers with a document.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStepsEndThatMeetsADefect_EndsItsRunAsADefect_SaidOnceByTheStep(bool document)
    {
        var kit = document ? Begin(document: DocumentKind.Own, stopped: (_, exitCode, summary) => $"stopped {exitCode}: {summary}") : Begin();
        Kit? step = null;

        var completion = await kit.Session.RunAsync(
            async (_, _) =>
            {
                step = kit.Step(kit.Session.Id);
                step.Services.Remove(typeof(CommandEnd));

                var stepEnded = await step.Session.RunAsync((_, _) => Task.FromResult(CommandOutcome.Ok("the step's answer")), CancellationToken.None);
                Assert.Equal(HarnessExit.Success, stepEnded.ExitCode);

                return CommandOutcome.Ok("the run's answer");
            },
            CancellationToken.None);

        Assert.Equal(HarnessExit.InternalError, completion.ExitCode);
        Assert.Equal(
            [$"step: FAIL - this operation's own end could not run: Unexpected InvalidOperationException: No service for type '{typeof(CommandEnd).FullName}' has been registered."],
            Lines(step!.Error));
        Assert.Equal(
            document
                ? [$"test: FAIL - the run's answer. Then, met beside it: an end this operation was handed could not run: Unexpected InvalidOperationException: No service for type '{typeof(CommandEnd).FullName}' has been registered."]
                : Array.Empty<string>(),
            Lines(kit.Error));
    }

    /// <summary>
    /// A session begun and never run still runs, when it is disposed, every end handed to it - none is lost because the
    /// operation that would have taken them never ran - and its services are disposed after them.
    /// </summary>
    [Fact]
    public async Task ASessionNeverRun_RunsTheEndsHandedToIt_WhenItIsDisposed()
    {
        var kit = Begin();
        var ran = new List<string>();

        kit.Host.Defer(kit.Session.Id, () => { ran.Add(kit.Services.Disposed ? "after its services went" : "handed"); return Task.CompletedTask; });
        kit.Host.Defer(kit.Session.Id, () => throw new IOException("the host is gone"));

        await kit.Session.DisposeAsync();

        Assert.Equal(["handed"], ran);
        Assert.True(kit.Services.Disposed);
        Assert.Equal(["test: WARN - an end this operation was handed could not run: the host is gone."], Lines(kit.Error));
    }

    /// <summary>
    /// What a front end is told of an operation that did not answer - its body threw, it was cancelled, or its directory
    /// was refused - is one sequence of events, each stamped with the operation and in order: it began, the run it named
    /// where it named one, how it failed with the code it exits with and the stopped form of its document, and that it
    /// ended.
    /// </summary>
    [Theory]
    [InlineData("threw")]
    [InlineData("cancelled")]
    [InlineData("refused its directory")]
    public async Task TheEventsOfAnOperationThatDidNotAnswer_SayHowItEnded_InOrder(string ended)
    {
        var sink = new RecordingSink();
        var missing = Path.Combine(_tree.Path, "not-there");
        var kit = Begin(
            directory: ended == "refused its directory" ? missing : null,
            beginsRun: ended == "refused its directory",
            document: DocumentKind.Own,
            stopped: (_, exitCode, summary) => $"stopped {exitCode}: {summary}",
            sink: sink);

        var completion = await kit.Session.RunAsync(
            (_, _) => ended == "threw" ? throw new HarnessException(HarnessExit.Refused, "refused") : throw new OperationCanceledException(new CancellationToken(canceled: true)),
            CancellationToken.None);
        await kit.Session.DisposeAsync();

        var (exitCode, message) = ended switch
        {
            "threw" => (HarnessExit.Refused, "refused"),
            "cancelled" => (HarnessExit.Cancelled, "Interrupted before completion."),
            _ => (HarnessExit.UsageError, $"Directory '{missing}' does not exist."),
        };

        RunEvent[] expected =
        [
            new CommandBegan("test"),
            .. completion.Run is { } run ? [new RunBegan("test", run)] : Array.Empty<RunEvent>(),
            new CommandFailed("test", exitCode, message, Defect: false, StoppedDocument: $"stopped {exitCode}: {message}"),
            new CommandEnded("test"),
        ];

        Assert.Equal(exitCode, completion.ExitCode);
        Assert.Equal(ended == "refused its directory", completion.Run is not null);
        Assert.Equal(
            expected.Select((@event, index) => @event with { Operation = kit.Session.Id, Sequence = index + 1 }),
            sink.Seen.Select(@event => @event with { At = default }));
    }

    /// <summary>
    /// Every event an operation's output publishes is stamped with that operation's own id and the operation it belongs
    /// to: the id is the session's before its services are built, so the output the tool's own registrations build for
    /// it - the command line's - carries it, and a front end never meets an event that names no operation.
    /// </summary>
    [Fact]
    public async Task EveryEvent_IsStampedWithItsOwnOperation_AndTheOneItBelongsTo()
    {
        var parent = OperationId.New();
        var session = ServiceRegistration.Host().Begin(new SessionOptions { Command = "test", Directory = _tree.Path, Prompting = false, Parent = parent });
        ConsoleHarnessOutput? output = null;

        await using (session.ConfigureAwait(false))
        {
            var completion = await session.RunAsync(
                (scope, _) =>
                {
                    output = Assert.IsType<ConsoleHarnessOutput>(scope.Services.GetRequiredService<IHarnessOutput>());
                    return Task.FromResult(CommandOutcome.Ok("done") with { Quiet = true });
                },
                CancellationToken.None);

            Assert.Equal(HarnessExit.Success, completion.ExitCode);
        }

        Assert.Equal(session.Id, output!.Operation);
        Assert.Equal(parent, output.Parent);
    }

    /// <summary>
    /// An operation's body runs under its own stop as the stop of every wait for a program that holds a file it makes with
    /// none of its own - a record's read or write in a section, a ledger's line - and the stop before it stands again once
    /// the operation ended: so no command waits past its stop for a holder that never lets go, whichever command it is.
    /// </summary>
    [Fact]
    public async Task AnOperationsBody_RunsUnderItsOwnStop_AsTheStopOfEveryWaitForAHolder()
    {
        var session = ServiceRegistration.Host().Begin(new SessionOptions { Command = "test", Directory = _tree.Path, Prompting = false });
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        CancellationToken seen = default;

        await using (session.ConfigureAwait(false))
        {
            var completion = await session.RunAsync(
                (_, _) =>
                {
                    seen = FileHolds.StopOf(CancellationToken.None);
                    return Task.FromResult(CommandOutcome.Ok("done") with { Quiet = true });
                },
                stop.Token);

            Assert.Equal(HarnessExit.Success, completion.ExitCode);
        }

        Assert.Equal(stop.Token, seen);
        Assert.Equal(CancellationToken.None, FileHolds.StopOf(CancellationToken.None));
    }

    /// <summary>
    /// The stop of a work stands for that work alone: once it ends, the stop of the work around it is the stop again, in the
    /// same frame - so the next work, or what the outer work does after, never waits under the stop of one that ended. Held
    /// in one synchronous frame, which an async method's own put-back of what it set cannot stand in for.
    /// </summary>
    [Fact]
    public void TheStopOfAWork_GivesWayToTheStopAroundIt_AsTheWorkEnds()
    {
        using var outer = new CancellationTokenSource();
        using var inner = new CancellationTokenSource();

        using (FileHolds.StoppedBy(outer.Token))
        {
            using (FileHolds.StoppedBy(inner.Token))
            {
                Assert.Equal(inner.Token, FileHolds.StopOf(CancellationToken.None));
            }

            Assert.Equal(outer.Token, FileHolds.StopOf(CancellationToken.None));
        }

        Assert.Equal(CancellationToken.None, FileHolds.StopOf(CancellationToken.None));
    }

    /// <summary>
    /// A command past a point of no return - a fold of an agent's work, which writes the main tree and then records what it
    /// wrote - interrupted once, goes on: its own token says the interrupt, and the stop of its work is the hard stop alone,
    /// so a wait for a program that holds the record it writes next is never ended there, and the record lands once the
    /// holder lets go. Any other command's work stops with its token. The choice is the command line's, as it runs the
    /// command (<see cref="CommandInterrupts.WorkStopOf"/>), and the session reads it.
    /// </summary>
    /// <param name="command">The command run.</param>
    /// <param name="pastNoReturn">Whether it passes a point of no return.</param>
    [Theory]
    [InlineData(DssHarness.Core.Orchestration.AgentService.FoldCommand, true)]
    [InlineData("test", false)]
    public async Task ACommandPastAPointOfNoReturn_InterruptedOnce_HasTheHardStopAloneForItsWorksStop(string command, bool pastNoReturn)
    {
        using var interrupt = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var root = new System.CommandLine.RootCommand("one command");
        var action = new System.CommandLine.Command(command);
        (bool Interrupted, CancellationToken Work)? seen = null;
        CancellationToken given = default;

        action.SetAction(async (_, cancellationToken) =>
        {
            given = cancellationToken;
            var session = ServiceRegistration.Host().Begin(new SessionOptions { Command = command, Directory = _tree.Path, Prompting = false });

            await using (session.ConfigureAwait(false))
            {
                var completion = await session.RunAsync(
                    async (_, token) =>
                    {
                        // The first interrupt, once the command is under way.
                        await interrupt.CancelAsync();
                        seen = (token.IsCancellationRequested, FileHolds.StopOf(CancellationToken.None));
                        return CommandOutcome.Ok("done") with { Quiet = true };
                    },
                    cancellationToken);

                return completion.ExitCode;
            }
        });
        root.Subcommands.Add(action);

        _ = await CommandInterrupts.InvokeAsync(root.Parse([command]), [command], atTheTerminal: false, TextWriter.Null, interrupt.Token);

        // The command's own token said the interrupt either way; its work's stop is that token, or none.
        Assert.Equal((true, pastNoReturn ? CancellationToken.None : given), seen);
        Assert.True(given.CanBeCanceled);
        Assert.False(FileHolds.StopOf(CancellationToken.None).CanBeCanceled);
    }

    /// <summary>
    /// A fold of an agent's work interrupted once as it records what it wrote into the main tree - another program holding
    /// the agent's seed - records it all the same once the holder lets go, and ends folded: past its point of no return the
    /// stop of its work is the hard stop alone, so the first interrupt never ends that wait part way, leaving the main tree
    /// written and the record of it not. End to end, as the command line runs the command.
    /// </summary>
    [Fact]
    public async Task AFoldInterruptedOnceAsItsSeedWaitsForAHolder_RecordsWhatItWrote_AndEndsFolded()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        using var interrupt = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var held = new SeedHeldPastTheWrites(kit.Harness.FileSystem, kit.Layout.SeedFile("ag"), Path.Combine(kit.Main, "b.txt"), "two\nagent edit\n", interrupt);
        var agents = kit.Harness.Agents(held, kit.Harness.AnchorRegistryService);
        var command = DssHarness.Core.Orchestration.AgentService.FoldCommand;
        var root = new System.CommandLine.RootCommand("one command");
        var action = new System.CommandLine.Command(command);
        CommandOutcome? folded = null;

        action.SetAction(async (_, cancellationToken) =>
        {
            var session = ServiceRegistration.Host().Begin(new SessionOptions { Command = command, Directory = kit.Main, Prompting = false });

            await using (session.ConfigureAwait(false))
            {
                var completion = await session.RunAsync(
                    async (_, token) => folded = await agents.FoldAsync(kit.Main, "o1", "ag", new DssHarness.Core.Orchestration.FoldAllowances(), apply: true, token),
                    cancellationToken);

                return completion.ExitCode;
            }
        });
        root.Subcommands.Add(action);

        _ = await CommandInterrupts.InvokeAsync(root.Parse([command]), [command], atTheTerminal: false, TextWriter.Null, interrupt.Token);

        // The interrupt came as the seed's write waited on its holder, and the wait went on to the write.
        Assert.Equal((true, false), (held.Held, held.Stopped));
        Assert.Equal(HarnessExit.Success, folded!.ExitCode);
        Assert.Equal("two\nagent edit\n", OrchestrationKit.Read(kit.Main, "b.txt"));
        Assert.Equal(["b.txt"], kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!.Paths.Keys);
    }

    /// <summary>
    /// The real file system, but that another program holds an agent's seed from the moment the main tree holds what the
    /// agent's fold writes there: the first whole write of the seed from then on presses the command's first interrupt, and
    /// waits on the holder as the real wait does - ended by the stop it was handed where that has come
    /// (<see cref="Stopped"/>), nothing written, and otherwise going on into the write as the holder lets go.
    /// </summary>
    /// <param name="inner">The file system every member passes through to.</param>
    /// <param name="seed">The agent's seed.</param>
    /// <param name="written">A file of the main tree the fold writes.</param>
    /// <param name="text">What the fold writes there.</param>
    /// <param name="interrupt">Pressed as the seed's write waits.</param>
    private sealed class SeedHeldPastTheWrites(IFileSystem inner, string seed, string written, string text, CancellationTokenSource interrupt) : PassThroughFileSystem(inner)
    {
        /// <summary>Whether a write of the seed waited on the holder.</summary>
        public bool Held { get; private set; }

        /// <summary>Whether the stop it was handed ended that wait, the seed not written.</summary>
        public bool Stopped { get; private set; }

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            if (!Held
                && string.Equals(Path.GetFullPath(path), Path.GetFullPath(seed), StringComparison.Ordinal)
                && File.Exists(written)
                && string.Equals(File.ReadAllText(written), text, StringComparison.Ordinal))
            {
                Held = true;
                interrupt.Cancel();
                Stopped = cancellationToken.IsCancellationRequested;

                if (Stopped)
                {
                    throw StoppedLeavingException.LeftUndone(StoppedWhileHeld.Undone(path), cancellationToken);
                }
            }

            base.WriteAtomic(path, write, cancellationToken);
        }
    }

    /// <summary>
    /// The current directory is read only where it is needed: a directory asked for whole is acted on without it, so a
    /// shell standing in a directory since removed - whose current directory Linux and macOS cannot read - still runs a
    /// command given one; and one asked for relative to it reads it, and is refused as a usage error, saying what to give,
    /// where it cannot be read.
    /// </summary>
    [Fact]
    public async Task ADirectoryAskedForWhole_IsActedOn_WithoutReadingTheCurrentDirectory()
    {
        var whole = Begin(directory: _tree.Path);
        whole.Services.Set(typeof(IProcessContext), new UnreadableProcessContext());
        var relative = Begin(directory: ".");
        relative.Services.Set(typeof(IProcessContext), new UnreadableProcessContext());
        string? actedOn = null;

        var wholeEnded = await whole.Session.RunAsync(
            (scope, _) =>
            {
                actedOn = scope.Directory;
                return Task.FromResult(CommandOutcome.Ok("done"));
            },
            CancellationToken.None);
        var relativeEnded = await relative.Session.RunAsync((_, _) => Task.FromResult(CommandOutcome.Ok("never reached")), CancellationToken.None);

        Assert.Equal(HarnessExit.Success, wholeEnded.ExitCode);
        Assert.Equal(_tree.Path, actedOn);
        Assert.Equal(CurrentDirectory.Read(() => new UnreadableProcessContext().CurrentDirectory, "--directory", out var unread) is null ? unread!.ExitCode : -1, relativeEnded.ExitCode);
        Assert.Equal(
            [$"test: FAIL - the current directory cannot be read ({UnreadableProcessContext.Why}); give a whole path with --directory."],
            Lines(relative.Error));
    }

    /// <summary>
    /// A step whose run has already taken its ends - or that names no operation this host began - runs its own end at
    /// once: handed to nobody, it would never run at all.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AStepWhoseRunTookItsEndsAlready_RunsItsOwnAtOnce(bool parentRan)
    {
        var kit = Begin();

        if (parentRan)
        {
            await kit.Session.RunAsync((_, _) => Task.FromResult(CommandOutcome.Ok("the run's answer")), CancellationToken.None);
        }

        var step = kit.Step(parentRan ? kit.Session.Id : OperationId.New());
        step.Refusals.Refused();

        var stepEnded = await step.Session.RunAsync((_, _) => Task.FromResult(CommandOutcome.Ok("the step's answer")), CancellationToken.None);

        Assert.Equal(HarnessExit.Success, stepEnded.ExitCode);
        Assert.Equal([$"step: WARN - {HostConnector.SyncedCopyNotice}."], Lines(step.Error));
    }

    /// <summary>
    /// A step's end runs on its own services, though its session is disposed as real code disposes it: they are kept for
    /// that end, and disposed once it has run - so what it says reaches the step's own output, never one already closed.
    /// </summary>
    [Fact]
    public async Task AStepsHandedEnd_RunsOnItsOwnServices_DisposedOnlyOnceItHasRun()
    {
        var kit = Begin();
        var sink = new RecordingSink();
        var stepOutput = new EventHarnessOutput(sink, OperationId.New());
        var refusals = new SyncedCopyRefusals(stepOutput);
        refusals.Refused();
        var stepServices = new Services(new Dictionary<Type, object?>
        {
            [typeof(IHarnessOutput)] = stepOutput,
            [typeof(IProcessContext)] = new FixedProcessContext(),
            [typeof(IFileSystem)] = new PhysicalFileSystem(FilePermissionsFactory.Create()),
            [typeof(CommandEnd)] = new CommandEnd(refusals, new HoldAwakeRegistry(Substitute.For<IHostCommandRunner>(), stepOutput)),
        });
        var keptWhileTheRunWent = false;

        var completion = await kit.Session.RunAsync(
            async (_, _) =>
            {
                NextServices = _ => stepServices;
                var step = kit.Host.Begin(new SessionOptions { Command = "step", Parent = kit.Session.Id, DefersCommandEnd = true });

                await using (step.ConfigureAwait(false))
                {
                    await step.RunAsync((_, _) => Task.FromResult(CommandOutcome.Ok("the step's answer")), CancellationToken.None);
                }

                keptWhileTheRunWent = !stepServices.Disposed;
                return CommandOutcome.Ok("the run's answer");
            },
            CancellationToken.None);

        Assert.Equal(HarnessExit.Success, completion.ExitCode);
        Assert.True(keptWhileTheRunWent, "the step's services were disposed with its session, before its end had run on them");
        Assert.True(stepServices.Disposed);
        Assert.Equal(
            [typeof(CommandBegan), typeof(CommandReported), typeof(TextLine), typeof(CommandEnded)],
            sink.Seen.Select(@event => @event.GetType()));
        Assert.Equal(new TextLine(LineKind.Warn, "step", HostConnector.SyncedCopyNotice + "."), sink.Seen[2] with { Operation = null, Sequence = 0, At = default });
    }

    /// <summary>
    /// A session that would ignore what it is asked, or could not keep it, is refused before any service is built for it:
    /// an end left to nobody, a document with no stopped form, a stopped form for an operation that answers with no
    /// document - which would answer a stop with a document nobody asked for - and the options and parts of a front end this
    /// build does not honour yet - each said, never run without a word.
    /// </summary>
    [Fact]
    public void ASessionThatWouldIgnoreWhatItIsAsked_IsRefused_BeforeAnyServiceIsBuilt()
    {
        var built = 0;
        var host = new DssHarnessHost((_, _) =>
        {
            built++;
            return new Services([]);
        });

        Assert.Equal(
            "'test' leaves its end to the operation it is a step of, and names none (Parent): nobody would ever run it.",
            Assert.Throws<InvalidOperationException>(() => host.Begin(new SessionOptions { Command = "test", DefersCommandEnd = true })).Message);
        Assert.Equal(
            "'test' answers with a document of its own, and its front end supplies no stopped form (Stopped) to answer a stop with.",
            Assert.Throws<InvalidOperationException>(() => host.Begin(new SessionOptions { Command = "test", Document = DocumentKind.Own })).Message);
        Assert.Equal(
            "'test' answers with no document (DocumentKind.None), and its front end supplies a stopped form (Stopped) it would answer a stop with "
                + "all the same: a document nobody asked for.",
            Assert.Throws<InvalidOperationException>(() => host.Begin(
                new SessionOptions { Command = "test" },
                new SessionFrontEnd(Stopped: (_, exitCode, _) => $"stopped {exitCode}"))).Message);
        Assert.Equal(
            "A front end's own Output is honoured once a front end other than the command line builds an operation's services, which this "
                + "build does not have yet: an operation writes and asks through the services its host builds.",
            Assert.Throws<NotSupportedException>(() => host.Begin(
                new SessionOptions { Command = "test" },
                new SessionFrontEnd(Output: _ => new EventHarnessOutput(new TextRunEvents(TextWriter.Null, TextWriter.Null, verbose: false))))).Message);
        Assert.Equal(
            "A front end's own Prompt is honoured once a front end other than the command line builds an operation's services, which this "
                + "build does not have yet: an operation writes and asks through the services its host builds.",
            Assert.Throws<NotSupportedException>(() => host.Begin(
                new SessionOptions { Command = "test" },
                new SessionFrontEnd(Prompt: _ => Substitute.For<ISuperuserPrompt>()))).Message);
        Assert.Equal(0, built);
    }

    /// <summary>
    /// A use case its operation's services do not build is a defect said by name - which registration is missing - never
    /// a null reference nobody can trace.
    /// </summary>
    [Fact]
    public async Task AUseCaseNotRegistered_IsADefectSaidByName()
    {
        var kit = Begin();

        var completion = await kit.Session.RunAsync((scope, _) => Task.FromResult(scope.Use<IBuildLegs>() is null ? CommandOutcome.Ok("none") : CommandOutcome.Ok("one")), CancellationToken.None);

        Assert.Equal(HarnessExit.InternalError, completion.ExitCode);
        Assert.Equal(
            [$"test: FAIL - Unexpected InvalidOperationException: No service for type '{typeof(IBuildLegs).FullName}' has been registered."],
            Lines(kit.Error));
    }

    /// <summary>
    /// A machine this build cannot run on is told why in the failure line, which the machine that asked a host reads:
    /// the output that line is written through is built whatever the machine is, so the session begins, its body's
    /// failure is reported, and its end that cannot run either is said, as the failure it is - never a trace the command
    /// line prints and an exit code that collides with verify-git's.
    /// </summary>
    [Fact]
    public async Task AMachineThisBuildCannotRunOn_IsToldWhy_InTheFailureLine()
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var options = new SessionOptions { Command = HostAgentProtocol.CommandName, Prompting = false, Origin = CommandOrigin.Agent };
        var host = new DssHarnessHost(
            (_, operation) => TestRegistrations.Of(options, operation, output: provider => new ConsoleHarnessOutput(output, error, verbose: false, provider.GetRequiredService<HomeShorthand>()))
                .AddSingleton<IHostPlatform>(_ => throw new PlatformNotSupportedException("DssHarness supports Windows, Linux and macOS only."))
                .BuildServiceProvider());

        var session = host.Begin(options);

        await using (session.ConfigureAwait(false))
        {
            var completion = await session.RunAsync(
                (scope, _) => Task.FromResult(scope.Services.GetRequiredService<HostAgentService>() is null ? CommandOutcome.Ok("none") : CommandOutcome.Ok("served")),
                CancellationToken.None);

            Assert.Equal(HarnessExit.InternalError, completion.ExitCode);
        }

        Assert.Equal(
            [
                $"{HostAgentProtocol.CommandName}: FAIL - Unexpected PlatformNotSupportedException: DssHarness supports Windows, Linux and macOS only.",
                $"{HostAgentProtocol.CommandName}: FAIL - this operation's own end could not run: Unexpected PlatformNotSupportedException: DssHarness supports Windows, Linux and macOS only.",
            ],
            Lines(error));
        Assert.Empty(Lines(output));
    }

    /// <summary>
    /// Windows is asked when it started only as a record of zeros is read, on Windows and in a WSL distribution of it, through the operation's own service - and what asks it is
    /// built no sooner. Red where an operation builds it as it begins, which ends one on a machine this build cannot run on before it can say so, or where a record is judged by nobody.
    /// </summary>
    [Fact]
    public async Task WhatAsksWindows_IsBuiltOnlyAsARecordOfZerosIsRead()
    {
        using var temp = new TempDirectory(AppContext.BaseDirectory, "asks-windows-");
        var path = temp.WriteFile("lock.json", new string('\0', 64));
        File.SetLastWriteTimeUtc(path, new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc));

        var files = new HarnessFactory().FileSystem;
        var windows = Substitute.For<IWindowsHost>();
        windows.StartAsync(Arg.Any<CancellationToken>()).Returns(new WindowsStartTold(DateTime.UtcNow, "ABCDEFGHIJKLMNOPQRSTUVWXYZ", null));
        var built = 0;
        var error = new StringWriter();
        var options = new SessionOptions { Command = HostAgentProtocol.CommandName, Prompting = false, Origin = CommandOrigin.Agent };
        var host = new DssHarnessHost(
            (_, operation) => TestRegistrations.Of(options, operation, output: provider => new ConsoleHarnessOutput(new StringWriter(), error, verbose: false, provider.GetRequiredService<HomeShorthand>()))
                .AddSingleton(_ =>
                {
                    built++;
                    return windows;
                })
                .BuildServiceProvider());
        var asks = OperatingSystem.IsWindows() || (OperatingSystem.IsLinux() && WslKernel.Says(PlatformId.Linux, files)) ? 1 : 0;
        (int Before, int After)? seen = null;
        List<string>? held = ["unread"];

        var session = host.Begin(options);

        await using (session.ConfigureAwait(false))
        {
            var completion = await session.RunAsync(
                (_, _) =>
                {
                    var before = built;
                    held = MachineWideFile.ReadHolds<List<string>>(files, path, why => $"It could not be read: {why.Message}.", "Remove it.");
                    seen = (before, built);
                    return Task.FromResult(CommandOutcome.Ok("read"));
                },
                TestContext.Current.CancellationToken);

            Assert.True(completion.ExitCode == HarnessExit.Success, error.ToString());
        }

        // Read as the body ends: what an operation's own end builds is its own matter.
        Assert.Equal((0, asks), seen);
        Assert.Null(held);
        await windows.Received(asks).StartAsync(Arg.Any<CancellationToken>());
        Assert.Contains("holds nothing but zeros", error.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A host whose home leads past a place its walk of links cannot see past serves what it is asked all the same: the
    /// output every line is written through is built before the lifecycle that would say what went wrong, so it is built
    /// whatever the home is, and says once, under <c>--verbose</c>, why a path may still spell the home.
    /// </summary>
    [Fact]
    public async Task AHostWhoseHomeCannotBeFollowed_ServesAllTheSame_SayingWhyUnderVerbose()
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var options = new SessionOptions { Command = HostAgentProtocol.CommandName, Prompting = false, Verbose = true, Origin = CommandOrigin.Agent };
        var home = Path.TrimEndingDirectorySeparator(Elevation.User.HomeDirectory);
        var files = new UnseenHome(home);
        var host = new DssHarnessHost(
            (_, operation) => TestRegistrations.Of(options, operation, output: provider => new ConsoleHarnessOutput(output, error, verbose: true, provider.GetRequiredService<HomeShorthand>()))
                .AddSingleton<IFileSystem>(files)
                .BuildServiceProvider());

        var session = host.Begin(options);

        // Only as the output is built, which nothing later asks again: what follows is the operation's own.
        files.Told = true;

        await using (session.ConfigureAwait(false))
        {
            var completion = await session.RunAsync((_, _) => Task.FromResult(CommandOutcome.Ok("served")), CancellationToken.None);

            Assert.Equal(HarnessExit.Success, completion.ExitCode);
        }

        var said = $"{HostAgentProtocol.CommandName}: a path spelt by where this machine's home leads is written as it stands, and its home as ~ only as its system names it: "
            + "Where '~' leads cannot be told past '~', which is a link whose target could not be read.";
        Assert.Equal([said], Lines(output).Where(line => line.Contains("this machine's home", StringComparison.Ordinal)));
        Assert.Empty(Lines(error));
    }

    /// <summary>A file system whose walk of the links along <paramref name="home"/> cannot see past it, until it is <see cref="Told"/>.</summary>
    private sealed class UnseenHome(string home) : PassThroughFileSystem(new HarnessFactory().FileSystem)
    {
        /// <summary>Whether the walk sees past it.</summary>
        public bool Told { get; set; }

        public override string ResolveLinks(string path)
            => !Told && string.Equals(Path.TrimEndingDirectorySeparator(path), home, PathCase.Compared)
                ? throw new UntoldPathException(home, home, "is a link whose target could not be read")
                : base.ResolveLinks(path);
    }

    /// <summary>
    /// An operation begun as a step of a run leaves its end to that run: the step's own end - what it says and leaves
    /// on the hosts it reached - runs in the run's end, never cut short by the step finishing.
    /// </summary>
    [Fact]
    public async Task AStepOfARun_LeavesItsEndToTheRun_ToAwaitHoweverTheRunEnded()
    {
        var kit = Begin();
        Kit? step = null;

        var completion = await kit.Session.RunAsync(
            async (scope, _) =>
            {
                step = kit.Step(kit.Session.Id);
                step.Refusals.Refused();

                var stepEnded = await step.Session.RunAsync((_, _) => Task.FromResult(CommandOutcome.Ok("the step's answer")), CancellationToken.None);
                Assert.Equal(HarnessExit.Success, stepEnded.ExitCode);

                // The step has finished; its end has not run - nothing of it has been said yet.
                Assert.Empty(Lines(step.Error));

                return CommandOutcome.Ok("the run's answer");
            },
            CancellationToken.None);

        Assert.Equal(HarnessExit.Success, completion.ExitCode);

        // The run's own end ran the step's, after its own.
        Assert.True(
            Lines(step!.Error).Any(line => line.Contains($"step: WARN - {HostConnector.SyncedCopyNotice}.", StringComparison.Ordinal)),
            $"step said: [{string.Join(" | ", Lines(step.Error))}]; run said: [{string.Join(" | ", Lines(kit.Error))}]");
    }

    /// <summary>Two sessions share no document scope and no output: one's document never holds the other's progress.</summary>
    [Fact]
    public async Task TwoSessions_NeverShareADocumentScope_OrAnOutput()
    {
        var first = Begin(document: DocumentKind.Own, stopped: (_, exitCode, _) => $"first {exitCode}");
        var second = Begin();

        await first.Session.RunAsync((scope, _) =>
        {
            Output(scope).Info("test", "progress under a document goes to standard error");
            return Task.FromResult(CommandOutcome.Ok("done"));
        }, CancellationToken.None);

        await second.Session.RunAsync((scope, _) =>
        {
            Output(scope).Info("test", "progress without a document goes to standard output");
            return Task.FromResult(CommandOutcome.Ok("done"));
        }, CancellationToken.None);

        Assert.Equal([$"first {HarnessExit.Success}"], Lines(first.Output));
        Assert.Equal(
            ["test: progress under a document goes to standard error", "test: OK - done"],
            Lines(first.Error));
        Assert.Equal(["test: progress without a document goes to standard output", "test: OK - done"], Lines(second.Output));
        Assert.Empty(Lines(second.Error));
    }

    /// <summary>A defect's trace is there under verbose, where someone is actually diagnosing it, and nowhere else.</summary>
    [Fact]
    public async Task TheDefectTrace_ShowsOnlyUnderVerbose()
    {
        var quiet = Begin(verbose: false);
        var verbose = Begin(verbose: true);

        var quietEnded = await quiet.Session.RunAsync((_, _) => throw new InvalidOperationException("boom"), CancellationToken.None);
        var verboseEnded = await verbose.Session.RunAsync((_, _) => throw new InvalidOperationException("boom"), CancellationToken.None);

        Assert.Equal(HarnessExit.InternalError, quietEnded.ExitCode);
        Assert.Equal(HarnessExit.InternalError, verboseEnded.ExitCode);
        Assert.Equal(["test: FAIL - Unexpected InvalidOperationException: boom."], Lines(quiet.Error));
        Assert.Contains(Lines(verbose.Error), line => line.StartsWith("   at ", StringComparison.Ordinal));
    }

    /// <summary>The services built for an operation are disposed with it, whatever it ended by.</summary>
    [Fact]
    public async Task TheServicesBuiltForAnOperation_AreDisposedWithIt()
    {
        var kit = Begin();
        Assert.False(kit.Services.Disposed);

        await kit.Session.RunAsync((_, _) => Task.FromResult(CommandOutcome.Ok("done")), CancellationToken.None);
        Assert.False(kit.Services.Disposed);

        await kit.Session.DisposeAsync();
        Assert.True(kit.Services.Disposed);
    }

    /// <inheritdoc/>
    public void Dispose() => _tree.Dispose();

    /// <summary>The services the shared host's next session is built over, given its id, set by the kit being begun.</summary>
    internal Func<OperationId, IServiceProvider>? NextServices { get; set; }

    private static List<string> Lines(StringWriter writer)
        => [.. writer.ToString().Split(writer.NewLine, StringSplitOptions.RemoveEmptyEntries)];

    private static IHarnessOutput Output(CommandScope scope)
        => (IHarnessOutput)scope.Services.GetService(typeof(IHarnessOutput))!;

    /// <summary>Begins one operation over hand-built services: the host, its session, its writers and its end's pieces.</summary>
    private Kit Begin(
        string? directory = null,
        bool beginsRun = false,
        bool verbose = false,
        DocumentKind document = DocumentKind.None,
        Func<SessionContext, int, string, string>? stopped = null,
        string command = "test",
        RecordingSink? sink = null)
        => new(command, defers: false, parent: null, verbose, directory, beginsRun, document, stopped, this, sharedHost: null, sink);

    /// <summary>
    /// One operation over hand-built services: real output, a real file system in the test's own tree, and a real end -
    /// its notice said once, which is how a test sees that the end ran. The host is shared with the operation a step
    /// belongs to, as one process shares one host; the services are built per session, as the command line's own root
    /// builds them - its output, where a sink is given, the one a front end of its own would have, stamped with the id
    /// the host gave the operation.
    /// </summary>
    private sealed class Kit
    {
        internal Kit(
            string command,
            bool defers,
            OperationId? parent,
            bool verbose,
            string? directory,
            bool beginsRun,
            DocumentKind document,
            Func<SessionContext, int, string, string>? stopped,
            CommandPipelineTests owner,
            DssHarnessHost? sharedHost,
            RecordingSink? sink = null)
        {
            Output = new StringWriter();
            Error = new StringWriter();
            Refusals = new SyncedCopyRefusals(new EventHarnessOutput(new TextRunEvents(Output, Error, verbose)));
            Services = new Services(new Dictionary<Type, object?>
            {
                [typeof(IHarnessOutput)] = new EventHarnessOutput(new TextRunEvents(Output, Error, verbose)),
                [typeof(IProcessContext)] = new FixedProcessContext(),
                [typeof(IFileSystem)] = new PhysicalFileSystem(FilePermissionsFactory.Create()),
                [typeof(CommandEnd)] = new CommandEnd(Refusals, new HoldAwakeRegistry(Substitute.For<IHostCommandRunner>(), new EventHarnessOutput(new TextRunEvents(Output, Error, verbose)))),
            });
            Host = sharedHost ?? new DssHarnessHost((_, operation) => owner.NextServices!(operation));
            owner.NextServices = operation =>
            {
                if (sink is not null)
                {
                    Services.Set(typeof(IHarnessOutput), new EventHarnessOutput(sink, operation, parent));
                }

                return Services;
            };
            _owner = owner;
            Session = Host.Begin(
                new SessionOptions
                {
                    Command = command,
                    Directory = directory,
                    Verbose = verbose,
                    BeginsRun = beginsRun,
                    Document = document,
                    Parent = parent,
                    DefersCommandEnd = defers,
                },
                new SessionFrontEnd(Stopped: stopped));
        }

        internal DssHarnessHost Host { get; }

        internal CommandSession Session { get; }

        internal Services Services { get; }

        internal SyncedCopyRefusals Refusals { get; }

        internal StringWriter Output { get; }

        internal StringWriter Error { get; }

        private readonly CommandPipelineTests _owner;

        /// <summary>Begins an operation of this kit's own host: a step of the operation the kit's session runs.</summary>
        internal Kit Step(OperationId parent, string command = "step")
            => new(command, defers: true, parent: parent, verbose: false, directory: null, beginsRun: false, document: DocumentKind.None, stopped: null, owner: _owner, sharedHost: Host);
    }

    /// <summary>What an operation did, as a document says it: <c>did</c>, holding each thing, where it did any.</summary>
    private sealed class Did(string[] things) : IDocumentFacts
    {
        public bool HasAny => things.Length > 0;

        public void WriteInto(JsonObject document) => document["did"] = new JsonArray([.. things.Select(thing => (JsonNode?)thing)]);
    }

    /// <summary>
    /// An operation's services, built by hand: each asked for by its type, and on disposal each that is disposable
    /// disposed, as a provider disposes the singletons it built.
    /// </summary>
    private sealed class Services(Dictionary<Type, object?> singletons) : IServiceProvider, IAsyncDisposable
    {
        private readonly Dictionary<Type, object?> _singletons = singletons;

        public bool Disposed { get; private set; }

        public object? GetService(Type serviceType) => _singletons.TryGetValue(serviceType, out var service) ? service : null;

        /// <summary>Takes a service away, as a registration missing from the root would leave it.</summary>
        public void Remove(Type serviceType) => _singletons.Remove(serviceType);

        /// <summary>Puts a service in the place of the one registered for its type.</summary>
        public void Set(Type serviceType, object service) => _singletons[serviceType] = service;

        public ValueTask DisposeAsync()
        {
            Disposed = true;

            foreach (var disposable in _singletons.Values.OfType<IDisposable>())
            {
                disposable.Dispose();
            }

            return ValueTask.CompletedTask;
        }
    }

    /// <summary>A front end's sink of events, keeping each as it is given.</summary>
    private sealed class RecordingSink : IRunEvents
    {
        public List<RunEvent> Seen { get; } = [];

        public void Emit(RunEvent @event) => Seen.Add(@event);
    }
}
