using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using DssHarness.Core.Hosts;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Results;
using DssHarness.Core.Testing;

namespace DssHarness.Core.Execution;

/// <summary>
/// The ledger as data, read back as <see cref="LedgerReport"/> writes it (<c>--json</c>): the one reader of that
/// document's shape, by the names it was written under rather than by position - another machine's answer for a leg it
/// ran, and the ledger a step of an orchestrator run keeps in its directory alike. Each leg's line reads to the
/// <see cref="LegEntry"/> it was written from (<see cref="LedgerDocumentLeg.Entry"/>), its digest through the digest's
/// own reader (<see cref="ResultDigest.Read"/>).
/// </summary>
/// <param name="Legs">Each leg's line.</param>
/// <param name="RunDirectory">Where the run keeps its records, when it got that far.</param>
/// <param name="RunId">The run the command named as it began, when it began one.</param>
/// <param name="Verdict">
/// The verdict of the run, which a run that reported on its legs names; <see langword="null"/> where something other
/// than its legs ended it, as <see cref="LedgerReport"/> writes such a run, and where a stop left a leg with no line
/// (<see cref="LedgerReport.VerdictGiven"/>).
/// </param>
/// <param name="SetUpsLeftRunning">Each set-up a leg of the run left running, where one did.</param>
/// <param name="OutageRecords">
/// Where the run kept each leg's tries of a host lost under its work, as it named them, a leg stopped with no line among
/// them (<see cref="LedgerReport.OutageRecords"/>); <see langword="null"/> where none were kept, or an earlier release wrote it.
/// </param>
/// <param name="MetBesideTheStop">
/// The refusal of the run a stopped run met beside its stop; <see langword="null"/> where it met none, and of every run that was
/// not stopped.
/// </param>
/// <param name="MetAtItsEnd">
/// Each defect of the tool the command's own ends met, in the order met, as the line it ended on says each after what its
/// work came to (<see cref="Application.CommandSession.MetAtItsEnd"/>); <see langword="null"/> where they met none. A leg's
/// line beside it keeps its verdict and says each after its own words: the code alone, a defect's either way, cannot tell a
/// leg poisoned there from a defect met beside its line.
/// </param>
/// <param name="Attempt">
/// The attempt of a workflow's step the ledger is of, as the step's own ledger names it; <see langword="null"/> of a command's answer
/// and of a leg tool's call's.
/// </param>
/// <param name="Mend">Who can mend what ended the run, where something other than its legs did and its code does not tell (<see cref="EndMends"/>); <see langword="null"/> otherwise.</param>
public sealed record LedgerDocument(
    [property: JsonPropertyName("legs")] IReadOnlyList<LedgerDocumentLeg>? Legs,
    [property: JsonPropertyName("runDirectory")] string? RunDirectory = null,
    [property: JsonPropertyName("runId")] string? RunId = null,
    [property: JsonPropertyName("verdict")] string? Verdict = null,
    [property: JsonPropertyName("setUpsLeftRunning")] IReadOnlyList<LedgerDocumentSetUpLeft>? SetUpsLeftRunning = null,
    [property: JsonPropertyName("outageRecords")] IReadOnlyList<LedgerDocumentOutageRecord>? OutageRecords = null,
    [property: JsonPropertyName("metBesideTheStop")] LedgerDocumentMet? MetBesideTheStop = null,
    [property: JsonPropertyName(Application.CommandSession.MetAtItsEnd)] IReadOnlyList<string>? MetAtItsEnd = null,
    [property: JsonPropertyName("attempt")] int? Attempt = null,
    [property: JsonPropertyName("mend")] LedgerMend? Mend = null)
{
    /// <summary>
    /// How the document is read: by the camel-cased names it is written under, at any depth (<see cref="JsonDepth"/>), a
    /// member its record declares never null refused where the document holds null for it, one its record must have
    /// (<see cref="JsonRequiredAttribute"/>) refused where the document leaves it out - of a record another owner keeps
    /// beneath a leg's line, each member every release that wrote the record wrote, as that record's own remarks say with
    /// what each other member is read as - and a list's null item refused where it stands
    /// (<see cref="Configuration.NonNullLists"/>). A constructor's parameter is never taken as required by itself: the ledger
    /// is written leaving out every member that is null, a parameter with no default among them, so only the mark says a
    /// member must be there - and the serializer takes the mark only of a member it can set, one bound to a constructor's
    /// parameter included, so every such member has a setter the reader may use. Every record type it reads is one the
    /// serializer can read by them (a row walks each).
    /// </summary>
    internal static readonly JsonSerializerOptions LedgerOptions = JsonDepth.Serializer(new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        RespectNullableAnnotations = true,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { Configuration.NonNullLists.Refuse } },
    });

    /// <summary>The ledger <paramref name="document"/> holds; <see langword="null"/> where it is JSON's null.</summary>
    /// <param name="document">The document, as <see cref="LedgerReport"/> writes it.</param>
    /// <exception cref="JsonException">The document is no ledger's shape: the message says where in it.</exception>
    public static LedgerDocument? Read(string document)
    {
        ArgumentNullException.ThrowIfNull(document);

        try
        {
            return JsonSerializer.Deserialize<LedgerDocument>(document, LedgerOptions);
        }
        catch (JsonException ex) when (FileSystem.JsonStateFile.Placed(ex) is { } placed)
        {
            // The serializer says where in the document only in its own words; a member wanting - one left out, or a word
            // no table holds - is said with the place it was wanted at as well, so whoever reads it can find the record.
            throw FileSystem.JsonStateFile.Refused(ex, placed);
        }
    }

    /// <summary>
    /// One leg's line as a run's own record keeps it as the leg ends (<see cref="RunLog"/>), in the shape it has among the
    /// ledger's.
    /// </summary>
    /// <param name="line">The line, as <see cref="LedgerReport.LegDocument"/> wrote it.</param>
    /// <exception cref="JsonException">It is no leg's line: the message says where in it.</exception>
    public static LedgerDocumentLeg ReadLeg(JsonObject line)
    {
        ArgumentNullException.ThrowIfNull(line);

        try
        {
            return line.ReadAs<LedgerDocumentLeg>(LedgerOptions)!;
        }
        catch (JsonException ex) when (FileSystem.JsonStateFile.Placed(ex) is { } placed)
        {
            throw FileSystem.JsonStateFile.Refused(ex, placed);
        }
    }

    /// <summary>
    /// The report the document was written from, as far as a document holds it: each leg's line as the entry it was
    /// written from (<see cref="LedgerDocumentLeg.Entry"/>), with where the run kept its tries of a lost host as the run
    /// named it (<see cref="LegEntry.OutagesRecord"/>), and every such record, a leg stopped with no line among them
    /// (<see cref="LedgerReport.OutageRecords"/>) - so a reader of a saved ledger names each leg's <c>outages.jsonl</c>
    /// where the run that wrote it did. The one reading of the document back into a report.
    /// </summary>
    /// <param name="said">What each text read becomes on this machine (<see cref="LedgerDocumentLeg.Entry"/>).</param>
    /// <param name="durationWarningFactor">The factor its lines are marked by; zero or less marks none.</param>
    /// <exception cref="JsonException">A line's digest is no digest's shape (<see cref="ResultDigest.Read"/>).</exception>
    public LedgerReport Report(Func<string, string> said, double durationWarningFactor)
    {
        ArgumentNullException.ThrowIfNull(said);

        var records = new LegOutageRecords();

        foreach (var kept in OutageRecords ?? [])
        {
            records.Keep(kept.Leg, kept.Record);
        }

        var entries = new List<LegEntry>();

        foreach (var line in Legs ?? [])
        {
            var entry = line.Entry(said);
            entries.Add(records.Of(entry.Leg) is { } record ? entry with { OutagesRecord = record } : entry);
        }

        return LedgerReport.From(entries, durationWarningFactor, outageRecords: records);
    }
}

/// <summary>A refusal of the run met beside its stop, as the ledger says it.</summary>
/// <param name="ExitCode">The code it would have ended the run in by itself.</param>
/// <param name="Said">What it said.</param>
public sealed record LedgerDocumentMet(
    [property: JsonPropertyName("exitCode"), JsonRequired] int ExitCode,
    [property: JsonPropertyName("said"), JsonRequired] string Said);

/// <summary>Where a run kept one leg's tries of a host lost under its work, as the ledger names it.</summary>
/// <param name="Leg">The leg.</param>
/// <param name="Record">Its <c>outages.jsonl</c>, as the run named it.</param>
public sealed record LedgerDocumentOutageRecord(
    [property: JsonPropertyName("leg"), JsonRequired] string Leg,
    [property: JsonPropertyName("record"), JsonRequired] string Record);

/// <summary>A set-up a leg of a run left running, as the ledger names it.</summary>
/// <param name="Leg">The leg.</param>
/// <param name="SetUp">The set-up.</param>
/// <param name="Up">How it came up for the leg.</param>
/// <param name="Inputs">The values it was brought up with.</param>
/// <param name="Detail">Why it did not come down.</param>
public sealed record LedgerDocumentSetUpLeft(
    [property: JsonPropertyName("leg"), JsonRequired] string Leg,
    [property: JsonPropertyName("setUp"), JsonRequired] string SetUp,
    [property: JsonPropertyName("up")] string? Up = null,
    [property: JsonPropertyName("inputs")] IReadOnlyDictionary<string, string>? Inputs = null,
    [property: JsonPropertyName("detail")] string? Detail = null);

/// <summary>A red leg's tests, as its line writes them (<see cref="Testing.LegRed"/>).</summary>
/// <param name="Tests">Each test its run reported red.</param>
/// <param name="Unknown">Why which tests are red is not known, or not all of it, where it is not.</param>
/// <param name="Beyond">Why its run may have failed beyond them, where it may.</param>
/// <param name="Told">
/// Whether what wrote it was told whether its run failed beyond them: written by each line this build writes, so that one
/// without - an earlier release's, which never asked - reads as one that may have, never as one known not to.
/// </param>
/// <remarks>
/// <paramref name="Tests"/> must be there, as every writer of a red leg's line writes it; <paramref name="Unknown"/> and
/// <paramref name="Beyond"/> are left out where they are null, and read so; <paramref name="Told"/> is read as not told
/// where it is left out.
/// </remarks>
public sealed record LedgerDocumentRed(
    [property: JsonRequired] IReadOnlyList<Testing.LegRedTest> Tests,
    string? Unknown = null,
    Testing.LegRedBeyond? Beyond = null,
    bool Told = false);

/// <summary>One phase of a leg's line, and its time, as the ledger writes it.</summary>
/// <param name="Phase">The phase.</param>
/// <param name="DurationSeconds">Its time, to the millisecond.</param>
/// <param name="ClockStepped">Whether its time spanned a clock step or a host's sleep.</param>
public sealed record LedgerDocumentPhase([property: JsonRequired] string Phase, double DurationSeconds, bool ClockStepped = false);

/// <summary>One leg's line of a ledger, as its document writes it.</summary>
public sealed record LedgerDocumentLeg(
    string? Verdict,
    string? Detail,
    double DurationSeconds,
    double CommandSeconds,
    int? TestCount,
    IReadOnlyList<string>? TimingNotes,
    IReadOnlyList<string>? SkippedSteps = null,
    IReadOnlyList<Build.CompilerFact>? Compilers = null,
    DeveloperEnvironmentFact? DeveloperEnvironment = null,
    string? Project = null,
    string? TestSet = null,
    IReadOnlyList<string>? LogTail = null,
    IReadOnlyList<string>? ManualSteps = null,
    IReadOnlyList<string>? UnselectedSteps = null,
    IReadOnlyList<string>? RanSteps = null,
    BuildSpace? Space = null,
    IReadOnlyList<string>? KeptOutputs = null,
    KeptOnFailure? KeptOnFailure = null,
    AdmissionFact? Admission = null,
    IReadOnlyList<LedgerDocumentArm>? Arms = null,
    IReadOnlyList<LedgerDocumentProof>? Proofs = null,
    string? Records = null,
    IReadOnlyList<PhaseLogFile>? Logs = null,
    PendingSweep? PendingSweep = null,
    IReadOnlyList<LedgerDocumentControl>? Controls = null,
    IReadOnlyList<SetUps.SetUpFact>? SetUps = null,
    string? TailPhase = null,
    long? LogTailEnds = null,
    bool CutShort = false,
    Build.FailedUnits? FailedUnits = null,
    IReadOnlyList<string>? Named = null,
    string? Unwitnessed = null,
    LedgerMend? Mend = null,
    bool PathTooLong = false,
    JsonObject? Digest = null,
    string? Leg = null,
    IReadOnlyList<LedgerDocumentPhase>? Phases = null,
    string? RunDirectory = null,
    string? HostRunId = null,
    string? LogBroughtBack = null,
    Testing.Shards.LegShards? Shards = null,
    Testing.Affected.AffectedLeg? Affected = null,
    LedgerDocumentRed? Red = null,
    IReadOnlyList<Testing.Affected.LegAgainTest>? Again = null,
    IReadOnlyList<HostOutage>? Outages = null,
    IReadOnlyList<Testing.Affected.LegListedUnit>? Listed = null,
    Testing.LegReported? Reported = null,
    IReadOnlyList<string>? NotRunIsolated = null,
    IReadOnlyList<Testing.Affected.LegAgainTest>? Asked = null,
    string? HostLedger = null,
    int? ExitCode = null,
    LegChosen? Placed = null)
{
    /// <summary>
    /// The line as the entry it was written from: every member the ledger writes of a leg's work, read back - its phases
    /// with their times, its digest whole (<see cref="ResultDigest.Read"/>) - and each text a program or a host's harness
    /// wrote about the leg read through <paramref name="said"/>, as each line another machine's work printed is read on
    /// this one. A verdict this build does not know is read as <c>poisoned</c>: the line says nothing it can stand on; and
    /// so is a line whose word for what a work item's changes chose of the leg's tests cannot be
    /// (<see cref="Testing.Affected.AffectedLeg.Problem"/>), saying what, with no choice of its own - a leg whose choice is
    /// not known fails, loudly, and is never read as skipped or passed. The tree the leg worked in is never read back, for
    /// it is the placing run's own to say (<see cref="LegEntry.Tree"/>). The code its verdict was reached in, where the line
    /// carries one (<see cref="ExitCode"/>), is read back beside the verdict it was written with, so a leg a host cleaned keeps
    /// the host's code here; a line whose verdict is read as <c>poisoned</c> for what it says keeps none.
    /// </summary>
    /// <param name="said">What each text read becomes on this machine.</param>
    /// <exception cref="JsonException">
    /// The line's digest is no digest's shape (<see cref="ResultDigest.Read"/>), or a try of a lost host it names is no kind
    /// of try a stage makes (<see cref="HostOutage.Problem"/>), or it carries a code no line is written with
    /// (<see cref="CodeProblem"/>), or a space none is (<see cref="BuildSpace.Problem"/>): the message says so, of which leg.
    /// </exception>
    public LegEntry Entry(Func<string, string> said)
    {
        ArgumentNullException.ThrowIfNull(said);

        ResultDigest? digest;

        try
        {
            digest = ResultDigest.Read(Digest, said);
        }
        catch (JsonException ex)
        {
            throw new JsonException($"its digest of leg '{Leg}': {ReportText.Sentence(ex.Message)}", ex);
        }

        // Another machine's tries of a lost host, held to the kinds of try a stage makes before anything counts them.
        if ((Outages ?? []).Select(outage => outage.Problem()).FirstOrDefault(problem => problem is not null) is { } untrue)
        {
            throw new JsonException($"its tries of a lost host of leg '{Leg}': {untrue}");
        }

        // Another machine's word for its leg's choice, held to what a choice can be before anything reads it: one that
        // cannot be leaves the leg's verdict standing on nothing.
        var impossible = Affected?.Problem();
        var written = impossible is null ? Verdicts.Parse(Verdict) : null;

        // The code is held to the verdict it was written beside before anything ranks it: a line carries one only where its
        // verdict does not say it.
        if (written is { } verdict && CodeProblem(verdict) is { } carried)
        {
            throw new JsonException($"its code of leg '{Leg}': {carried}");
        }

        if (Space?.Problem() is { } spaced)
        {
            throw new JsonException($"its space of leg '{Leg}': {spaced}");
        }

        return new LegEntry
        {
            Leg = Leg ?? string.Empty,
            Verdict = written ?? LegVerdict.Poisoned,
            ExitCode = written is null ? null : ExitCode,
            Detail = impossible is null ? said(Detail ?? string.Empty)
                : $"its line says a choice of its tests that cannot be ({said(impossible)}), so its verdict stands on nothing{(Detail is { Length: > 0 } was ? $"; it said: {said(was)}" : string.Empty)}",
            Named = [.. Named ?? []],

            // A line an earlier release wrote says nothing of it, and a word of a later one's reads as none.
            Lacks = written is LegVerdict.Unwitnessed ? BuildLack.Read(Unwitnessed) : null,
            Mend = written is null ? null : Mend?.Read(),
            PathTooLong = PathTooLong,
            Duration = TimeSpan.FromSeconds(DurationSeconds),
            CommandTime = TimeSpan.FromSeconds(CommandSeconds),
            TestCount = TestCount,
            Project = Project,
            TestSet = TestSet,
            TimingNotes = [.. TimingNotes ?? []],
            Phases = [.. (Phases ?? []).Select(phase => new PhaseRecord(phase.Phase, TimeSpan.FromSeconds(phase.DurationSeconds), phase.ClockStepped))],
            RunDirectory = RunDirectory,
            HostRunId = HostRunId is { } id && Execution.RunId.TryParse(id, out var run) ? run : null,
            Records = Records,
            Logs = Logs is null ? null : [.. Logs.Select(log => new PhaseLogFile(log.Phase, log.File))],
            LogBroughtBack = LogBroughtBack,
            HostLedger = HostLedger,
            SkippedSteps = [.. SkippedSteps ?? []],
            RanSteps = [.. RanSteps ?? []],
            ManualSteps = [.. ManualSteps ?? []],
            UnselectedSteps = [.. UnselectedSteps ?? []],
            LogTail = [.. (LogTail ?? []).Select(said)],
            TailPhase = TailPhase,
            LogTailEnds = LogTailEnds,
            CutShort = CutShort,
            Compilers = [.. Compilers ?? []],
            DeveloperEnvironment = DeveloperEnvironment,
            SetUps = [.. SetUps ?? []],
            Admission = Admission,

            // A line an earlier release wrote says nothing of why the leg ran where it did.
            Chosen = Placed,
            Space = Space,
            KeptOutputs = [.. KeptOutputs ?? []],
            KeptOnFailure = KeptOnFailure,
            Shards = Shards is { } shards
                ? shards with
                {
                    Ran = [.. shards.Ran.Select(shard => shard with { Detail = shard.Detail is { } why ? said(why) : null })],
                    Whole = shards.Whole is { } whole ? whole with { Detail = whole.Detail is { } wrong ? said(wrong) : null } : null,
                }
                : null,
            Affected = impossible is null ? Affected?.Through(said) : null,

            // A line an earlier release wrote names no red tests, and reads as one that named none, as it did; one that names red
            // tests and does not say it was told whether its run failed beyond them reads as one that may have (LegRed.Unsaid).
            Red = Red is { } red
                ? new Testing.LegRed([.. red.Tests], red.Unknown is { } unknown ? said(unknown) : null)
                {
                    Beyond = red.Beyond is { } beyond ? beyond with { Why = said(beyond.Why) }
                        : red.Told || red.Tests is not [_, ..] ? null
                        : new Testing.LegRedBeyond(null, Testing.LegRed.Unsaid),
                }
                : null,

            // A line an earlier release wrote ran nothing again, and reads as one that did not.
            Again = Again is { } again ? [.. again] : null,

            // A line an earlier release wrote ran no tests named to run, and reads as one that said nothing of each.
            Asked = Asked is { } asked ? [.. asked] : null,

            // A line an earlier release wrote listed nothing for a call, and reads as one that did not.
            Listed = Listed is { } listed ? [.. listed] : null,

            // A line an earlier release wrote kept no test a run under a filter reported, and reads as one that kept none; one
            // that kept none apart as skipped reads as one where none was.
            Reported = Reported?.Through(said),
            NotRunIsolated = [.. (NotRunIsolated ?? []).Select(said)],

            // A line an earlier release wrote lost no host, and reads as one that lost none. Where the run kept the tries is
            // the document's to say, beside the lines (LedgerDocument.Report).
            Outages = [.. (Outages ?? []).Select(outage => outage with { Cause = outage.Cause is { } cause ? said(cause) : null })],
            FailedUnits = FailedUnits is { } failed
                ? failed with { Unread = failed.Unread is { } unread ? said(unread) : null }
                : null,
            Digest = digest,
            Arms = [.. (Arms ?? []).Select(arm => new ArmEntry
            {
                Arm = arm.Arm ?? string.Empty,
                Verdict = Verdicts.Parse(arm.Verdict) ?? LegVerdict.Poisoned,
                Detail = said(arm.Detail ?? string.Empty),
                Duration = TimeSpan.FromSeconds(arm.DurationSeconds),
                Worker = arm.Worker,
                Cases = arm.Cases,
                DeclaredCases = arm.DeclaredCases,
                Reds = arm.Reds,
                DeclaredReds = [.. arm.DeclaredReds ?? []],
                Records = arm.Records,
                Key = arm.Key,
                Held = arm.Held,
                Pending = arm.Pending is { } pending ? pending with { Said = said(pending.Said) } : null,
            })],
            Proofs = [.. (Proofs ?? []).Select(proof => proof.Entry(said))],
            PendingSweep = PendingSweep,
            Controls = [.. (Controls ?? []).Select(control => new ControlEntry(
                control.Runner ?? string.Empty,
                control.Verdict ?? string.Empty,
                said(control.Detail ?? string.Empty),
                [.. control.Reds ?? []],
                control.Records ?? string.Empty,
                control.Ctest is { } ctest
                    ? new CtestControl(
                        ctest.Matched,
                        ctest.Unread is { } unread ? said(unread) : null,
                        [.. ctest.Tests ?? []])
                    : null))],
        };
    }

    /// <summary>
    /// Why the code the line carries (<see cref="ExitCode"/>) is one no line is written with beside
    /// <paramref name="verdict"/>; <see langword="null"/> where it carries none, or one a line may: a line's
    /// <c>--json</c> carries only the code the one rule of a line's code gives (<see cref="Verdicts.CodeCarried"/>,
    /// <see cref="LedgerLine.ExitCode"/>), so a code that rule gives none for - beside a pass, the code of success, or the
    /// verdict's own - is a line no build of this tool writes, refused as it is read, never ranked as the run's.
    /// </summary>
    /// <param name="verdict">The verdict the line was written with.</param>
    internal string? CodeProblem(LegVerdict verdict)
        => ExitCode is not { } code ? null
            : Verdicts.CodeCarried(verdict, code) is null
                ? $"{code.ToString(System.Globalization.CultureInfo.InvariantCulture)} beside its verdict, {Verdicts.Display(verdict)}, which no line carries: a line carries the code its verdict was reached in only where that verdict is not passed and does not give it"
                : null;
}

/// <summary>One control of a sweep that did not pass, beneath its leg's line.</summary>
public sealed record LedgerDocumentControl(
    string? Runner,
    string? Verdict,
    string? Detail,
    IReadOnlyList<string>? Reds = null,
    string? Records = null,
    LedgerDocumentCtest? Ctest = null);

/// <summary>What ctest registered for a control's red cases.</summary>
public sealed record LedgerDocumentCtest(
    string? Matched = null,
    string? Unread = null,
    IReadOnlyList<CtestTestLine>? Tests = null);

/// <summary>One arm's proof of the affected tests, beneath its leg's line (<see cref="Mutations.ProofEntry"/>).</summary>
/// <remarks>A member every writer of a proof wrote must be there; one left out where it is null is read so.</remarks>
public sealed record LedgerDocumentProof(
    [property: JsonRequired] string Arm,
    [property: JsonRequired] string Verdict,
    [property: JsonRequired] string Detail,
    [property: JsonRequired] IReadOnlyList<string> Selected,
    [property: JsonRequired] IReadOnlyList<string> Red,
    [property: JsonRequired] IReadOnlyList<Mutations.ProofMiss> Missed,
    [property: JsonRequired] IReadOnlyList<Mutations.ProofReach> Reached,
    int? Listed = null,
    string? WholeBecause = null,
    double? SelectedSeconds = null,
    double? WholeSeconds = null,
    string? Records = null)
{
    /// <summary>
    /// The proof as the entry it was written from. A verdict this build does not know is read as
    /// <see cref="Mutations.ProofVerdicts.Unjudged"/>, saying the word: the arm is held by nothing this build can stand on.
    /// </summary>
    /// <param name="said">What each text read becomes on this machine.</param>
    internal Mutations.ProofEntry Entry(Func<string, string> said)
    {
        var known = Mutations.ProofVerdicts.All.Contains(Verdict, StringComparer.Ordinal);

        return new Mutations.ProofEntry
        {
            Arm = Arm,
            Verdict = known ? Verdict : Mutations.ProofVerdicts.Unjudged,
            Detail = known ? said(Detail) : $"its line says '{Verdict}' of it, which is no verdict of a proof",
            Listed = Listed,
            Selected = [.. Selected],
            WholeBecause = WholeBecause is { } why ? said(why) : null,
            Red = [.. Red],
            Missed = [.. Missed.Select(miss => miss with { Known = miss.Known is { } where ? said(where) : null })],
            Reached = [.. Reached.Select(reach => reach with { Path = [.. reach.Path.Select(said)] })],
            SelectedSeconds = SelectedSeconds,
            WholeSeconds = WholeSeconds,
            Records = Records,
        };
    }
}

/// <summary>One arm's line of a sweep, beneath its leg's.</summary>
public sealed record LedgerDocumentArm(
    string? Arm,
    string? Verdict,
    string? Detail,
    double DurationSeconds,
    int? Worker,
    int? Cases,
    int DeclaredCases,
    IReadOnlyList<string>? Reds,
    IReadOnlyList<string>? DeclaredReds,
    string? Records,
    string? Key = null,
    ArmHeld? Held = null,
    ArmPending? Pending = null);
