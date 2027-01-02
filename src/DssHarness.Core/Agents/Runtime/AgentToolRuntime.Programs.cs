using System.Globalization;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents.ClaudeCode;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Text;

namespace DssHarness.Core.Agents.Runtime;

/// <summary>
/// <c>run_program</c> and <c>run_programs</c>: one program with its words, or a list of them in turn, never a shell
/// (<see cref="AgentProgramRule"/>) - each run as a phase, contained, inside the isolation of the agents' work, with the
/// environment of every child of an agent, its output streamed to a log of its own and given a page at a time or written
/// to the file the call names.
/// </summary>
public sealed partial class AgentToolRuntime
{
    /// <summary>What was said once of a program's isolation, not said again for the next program (<see cref="IsolationSaidAsync"/>).</summary>
    private readonly HashSet<string> _isolationSaid = new(StringComparer.Ordinal);

    /// <summary><c>run_program</c>: the one program the call names.</summary>
    /// <param name="callId">The call's id, which names its records.</param>
    /// <param name="input">The call's input, held to the schema.</param>
    /// <param name="cancellationToken">The hard stop.</param>
    private async Task<Answer> RunProgramAsync(string callId, JsonObject input, CancellationToken cancellationToken)
    {
        var call = AgentProgramCalls.Read(input);
        await using var lines = _records.Lines(callId);
        var ran = await OneProgramAsync(callId, AgentProgramCalls.ToolName, call, AgentCallRecords.PhaseLogFile(_run.StepDirectory, callId), lines, head: null, cancellationToken).ConfigureAwait(false);

        return ran.Denied is { } denied ? Answer.Refused(ran.Subject!, denied)
            : !ran.Ran ? Answer.NotRun(ran.Said)
            : lines.Count == 0 ? ran.Ok ? Answer.Done(ran.Said) : Answer.Failed(ran.Said)
            : await EndedAsync(callId, lines, ran.Ok, cancellationToken, ran.Said).ConfigureAwait(false);
    }

    /// <summary>
    /// <c>run_programs</c>: each program in turn, as <c>run_program</c> runs one, until one exits other than 0 or is not run -
    /// the answer saying how each came out first, those left unrun among them, then what each that ran printed under its
    /// number. A refusal is recorded as every denial is.
    /// </summary>
    /// <param name="callId">The call's id, which names its records.</param>
    /// <param name="input">The call's input, held to the schema.</param>
    /// <param name="cancellationToken">The hard stop.</param>
    private async Task<Answer> RunProgramsAsync(string callId, JsonObject input, CancellationToken cancellationToken)
    {
        IReadOnlyList<AgentProgramCall> calls = [.. input[AgentProgramCalls.ListMember]!.AsArray().Select(one => AgentProgramCalls.Read(one!.AsObject()))];
        var log = AgentCallRecords.PhaseLogFile(_run.StepDirectory, callId);
        await using var lines = _records.Lines(callId);
        var said = new List<string>();
        var anyRan = false;
        var stopped = false;

        foreach (var (index, call) in calls.Index())
        {
            var number = $"{(index + 1).ToString(CultureInfo.InvariantCulture)}. {call.Program}";

            if (stopped)
            {
                said.Add($"{number}: not run");
                continue;
            }

            var ran = await OneProgramAsync(
                callId,
                AgentProgramCalls.ListToolName,
                call,
                Path.ChangeExtension(log, $".{(index + 1).ToString(CultureInfo.InvariantCulture)}{AgentCallRecords.PhaseLogExtension}"),
                lines,
                number,
                cancellationToken).ConfigureAwait(false);

            if (ran.Denied is { } denied)
            {
                Tally.Denied();
                await _records.DeniedAsync(AgentProgramCalls.ListToolName, ran.Subject!, denied).ConfigureAwait(false);
            }

            anyRan |= ran.Ran;
            stopped = !ran.Ok;
            said.Add($"{number}: {(ran.Ran ? ran.Said : $"refused, {ran.Denied?.Reason ?? ran.Said}")}");
        }

        var each = string.Join('\n', said);

        return !anyRan ? Answer.NotRun(each)
            : lines.Count == 0 ? stopped ? Answer.Failed(each) : Answer.Done(each)
            : await EndedAsync(callId, lines, !stopped, cancellationToken, $"{each}\n{AgentProgramCalls.WhatEachPrinted.TrimEnd(':')}").ConfigureAwait(false);
    }

    /// <summary>How one program of a call came out: whether it exited 0, whether it ran, what is said of it, and the refusal where it is one.</summary>
    private sealed record ProgramRan(bool Ok, bool Ran, string Said, string? Subject = null, AgentPolicyAnswer.Denied? Denied = null)
    {
        /// <summary>One not run, for a cause of the call's or the machine's.</summary>
        public static ProgramRan Not(string why) => new(false, false, why);

        /// <summary>One refused by a rule, recorded as every denial is.</summary>
        public static ProgramRan Refused(string subject, AgentPolicyAnswer.Denied denied) => new(false, false, denied.Reason, subject, denied);
    }

    /// <summary>What <c>npm.cmd</c> on <paramref name="path"/> would start, as npm itself says it (<see cref="NpmClient"/>); null where no npm there is started by Node.js.</summary>
    private async Task<(string Node, string Script)?> NpmAsync(string? path, Func<string, bool> isExecutable, CancellationToken cancellationToken)
    {
        var client = new NpmClient(_host.Phases.Processes, _host.FileSystem, isExecutable, _host.Platform, name => name == ProcessRunner.PathVariable ? path : null, _host.Clock);
        var said = new List<string>();
        var found = await client.FindAsync(said.Add, cancellationToken: cancellationToken).ConfigureAwait(false);

        foreach (var line in said)
        {
            await _events.EmitAsync(new Notice(_run.Mask.Redact(line)) { SaysLeft = true }).ConfigureAwait(false);
        }

        return found.Npm is { Leading: [var script] } npm ? (npm.Program, script) : null;
    }

    /// <summary>
    /// One program run: its words, its output's file and the program itself decided first; then the isolation of the agents'
    /// work, which <c>required</c> refuses without; the machine's slot where the program is heavy; the main tree's lock for a
    /// side-task, taken once the slot is held; and the program, whose output is written where the call says once it has ended.
    /// </summary>
    /// <param name="callId">The call's id, by which it is told of while it goes on.</param>
    /// <param name="tool">The tool called, which what follows its writes is said by.</param>
    /// <param name="call">The program.</param>
    /// <param name="log">The log its output is streamed to.</param>
    /// <param name="lines">The answer's lines, which take the output where the call names no file.</param>
    /// <param name="head">What heads the output among the answer's lines, where the call runs several; null for one.</param>
    /// <param name="cancellationToken">The hard stop.</param>
    private async Task<ProgramRan> OneProgramAsync(string callId, string tool, AgentProgramCall call, string log, ResultLines lines, string? head, CancellationToken cancellationToken)
    {
        var programs = _run.Legs!.Programs!;
        var going = _goingOn.GetValueOrDefault(callId);
        var line = string.Join(' ', [call.Program, .. call.Arguments, .. new[] { call.Out, call.Directory }.OfType<string>()]);

        // The command line reaches the machine's process list and the program's log, and nothing secret does.
        if (_run.Mask.Holds(line))
        {
            return ProgramRan.Refused(_run.Mask.Redact(line), new AgentPolicyAnswer.Denied(
                MaskRule,
                AgentPolicySource.Builtin,
                "the call holds a secret of this run's, which a program's command line never carries"));
        }

        var (output, unwritten) = await OutputPlaceAsync(call.Out, cancellationToken).ConfigureAwait(false);

        if (unwritten is not null)
        {
            return unwritten;
        }

        var directory = _run.Ground!.WorkingDirectory;
        var windows = _host.Platform.Current == PlatformId.Windows;

        // What a program keeps in the agent's scratch is ignored by git from the first of it; a side-task's tree, which is the
        // person's, is given one only where a call names it.
        if (!_run.Ground.SideTask && (programs.WritesTree || programs.WritesNamed))
        {
            AgentScratch.Ready(_host.FileSystem, directory);
        }

        // Decided before the program is judged, for what it writes is among the places an agent's work can write.
        using var held = await programs.Isolate(call.Program, cancellationToken).ConfigureAwait(false);
        var environment = AgentChildEnvironment.Of(_host.Environment().Keys, _run.Withheld, _run.Child.KeepEnvironment);
        var sees = ProcessRunner.Sees(environment);
        string? Variable(string name) => sees.TryGetValue(name, out var value) ? value : null;

        ProgramGround ground;
        ProgramJudged judged;
        AgentPolicyAnswer.Denied? outside = null;

        try
        {
            ground = new ProgramGround(
                _host.FileSystem,
                windows,
                Variable("PATH"),
                directory,
                programs.IsExecutable,
                [.. programs.AgentPlaces
                    .Append(_host.FileSystem.TemporaryDirectory)
                    .Append(UserState.IsolationDirectory(_host.Platform.HomeDirectory, _host.Platform.Current, name => _host.Environment().GetValueOrDefault(name)))
                    .Concat(held.Profile?.Writes.Where(place => place.Writable).Select(place => place.Path) ?? [])
                    .Select(place => PathContainment.PlaceOf(_host.FileSystem, place))
                    .Distinct(PathCase.Comparer)])
            {
                StandsIn = programs.StandsIn,
                Tree = PathContainment.PlaceOf(_host.FileSystem, programs.Tree),
                Downloads = PathContainment.PlaceOf(_host.FileSystem, Path.Combine(_run.Workspace.MainCheckout, HarnessLayout.DownloadsDirectoryName)),
                Out = output?.Full,
            };

            if (call.Directory is { } folder)
            {
                if (ReadPlace(folder).Denied is { } unread)
                {
                    return ProgramRan.Refused(folder, unread);
                }

                if (!AgentProgramRule.IsOwnFolder(ground, folder))
                {
                    return ProgramRan.Refused(line, Program($"directory '{ReportText.Printable(folder)}' is no folder of your own tree, or holds what was fetched: name one of your tree by its path"));
                }

                directory = PathContainment.PlaceOf(_host.FileSystem, Path.GetFullPath(folder, directory));

                if (_host.FileSystem.KindOf(directory) != PathKind.Directory)
                {
                    return ProgramRan.Not($"directory '{ReportText.Printable(folder)}' is no directory: make it first");
                }

                ground = ground.In(directory);
            }

            if (windows && !ProcessRunner.IsPath(call.Program) && ProgramTable.IsNamed(call.Program, "npm"))
            {
                ground = ground with { Npm = await NpmAsync(AgentProgramRule.PathOutside(ground), programs.IsExecutable, cancellationToken).ConfigureAwait(false) };
            }

            judged = AgentProgramRule.Judge(call.Program, call.Arguments, ground);

            for (var at = 0; judged.File is not null && outside is null && at < call.Arguments.Count; at++)
            {
                outside = judged.Texts?.Contains(at) != true && AgentProgramPaths.Refusal(call.Arguments[at], directory, _host.FileSystem, windows, _reach) is { } denied
                    ? denied with { Reason = $"the argument '{ReportText.Printable(call.Arguments[at])}' names a path your call may not reach: {denied.Reason}; {WayOfCode(judged)}keep scripts and outputs under {AgentScratch.DirectoryName}/" }
                    : null;
            }

            // Found once, and started by its whole path; what it starts by a name in turn is looked for on the same PATH.
            environment["PATH"] = AgentProgramRule.PathOutside(ground);
            sees = ProcessRunner.Sees(environment);
        }
        catch (Exception untold) when (KnownCauses.FileFailureOrUntoldPlace(untold))
        {
            await SystemSaidAsync(call.Program, untold).ConfigureAwait(false);
            return ProgramRan.Refused(line, Program(
                $"'{call.Program}' is refused: {(untold is UntoldPathException { Place: var place } ? $"what stands at '{ReportText.Printable(place)}', which it or a word it is given leads through," : "where it, or a word it is given, leads")} could not be looked at; "
                + $"give each file by its path in your tree, and put code in a script under {AgentScratch.DirectoryName}/, named by its path"));
        }

        if (judged.File is not { } file)
        {
            return judged.Missing ? ProgramRan.Not(judged.Refusal!) : ProgramRan.Refused(line, Program(judged.Refusal!));
        }

        // What it runs, read as every command this tool starts is: this tool by a .NET tool runner among it, and a program
        // that builds or runs tests. A batch file no one starts still names what is run.
        IReadOnlyList<string> argv = [judged.By?.Batch ?? file, .. call.Arguments];
        var reads = HeavyCommands.Read(
            argv,
            new CommandPlace(directory, programs.Tree, _host.Platform.PlatformKey, _host.FileSystem, Variable, () => sees) { AccountHome = _host.Platform.AccountHome });

        if (reads.Tool is { } own)
        {
            return ProgramRan.Refused(line, Program($"'{call.Program}' runs '{own}', this tool, whose verbs {AgentTools.HarnessRead} runs and whose legs {AgentLegCalls.Named} run"));
        }

        if (outside is not null)
        {
            return ProgramRan.Refused(line, outside);
        }

        if (held.Refusal($"'{call.Program}'") is { } unisolated)
        {
            return ProgramRan.Not($"{unisolated}. Nothing was run");
        }

        if (!programs.WritesTree && !programs.WritesNamed && held.ForProcess is null)
        {
            return ProgramRan.Not(
                $"'{call.Program}' is refused: this step does not write '{programs.Tree}', or writes named paths alone of a tree that is not its own, and this machine has no isolation to hold a program to that"
                + $"{(held.Without is { } without ? $" ({without})" : string.Empty)}. Nothing was run");
        }

        if (held.ForProcess is null && judged is { Known: true, Unheld: { } unheld })
        {
            return ProgramRan.Not(
                $"'{call.Program}' is refused: {unheld}, and this machine has no isolation, in which it would run{(held.Without is { } lacking ? $" ({lacking})" : string.Empty)}. Nothing was run");
        }

        // What no isolation holds is kept from running at all: a package's script, which a shell reads.
        var kept = held.ForProcess is null ? judged.Kept : null;

        foreach (var (name, value) in kept?.Set ?? new Dictionary<string, string>())
        {
            // The person's own is given by the one name the others are read by.
            environment[name] = AgentProgramStarts.Persons.TryGetValue(name, out var other) && new[] { Variable(name), Variable(other) }.FirstOrDefault(own => own is { Length: > 0 }) is { } its ? its : value;
        }

        if (held.ForProcess is null && !judged.Known)
        {
            return ProgramRan.Not(
                $"'{call.Program}' is refused: it is no program this tool knows, which may start any other, and this machine has no isolation to hold it"
                + $"{(held.Without is { } none ? $" ({none})" : string.Empty)}. A program your tree holds, a language's own (python, node), a compiler, a build or test tool (dotnet, cargo, go, pytest) and a linter run here, and any other where a runner of config.json starts it ({AgentLegCalls.RunRunnerToolName}). Nothing was run");
        }

        IReadOnlyList<string> given = kept is { Given: { } by } ? kept.First ? [.. by, .. call.Arguments] : [call.Arguments[0], .. by, .. call.Arguments.Skip(1)] : call.Arguments;

        if (judged.By is { } node)
        {
            (file, given) = (node.Node, [file, .. given]);

            if (node.Modules is { } modules)
            {
                environment["NODE_PATH"] = Variable("NODE_PATH") is { Length: > 0 } before ? $"{modules};{before}" : modules;
            }
        }

        await IsolationSaidAsync(held).ConfigureAwait(false);

        IDisposable? tree = null;
        var beyond = !programs.WritesTree && _run.Ground.StepStart is { } start && (held.ForProcess is null || start.ScratchTracked.Count > 0)
            ? new WritesOutside(_host.FileSystem, _host.Git, _host.Clock, _run.StepDirectory, start, _policy)
            : null;
        var began = false;
        PhaseResult result;

        try
        {
            try
            {
                result = await _host.Phases.RunAsync(
                    new PhaseRequest
                    {
                        Leg = ChildLeg,
                        Phase = tool,
                        FileName = file,
                        Arguments = given,
                        LogFile = log,
                        WorkingDirectory = directory,
                        Environment = environment,
                        StallSeconds = _run.Limits.StallSeconds ?? 0,
                        Mask = _run.Mask,
                        Contained = true,
                        Isolation = held.ForProcess,
                        EndAsked = going?.EndAsked.Token ?? CancellationToken.None,
                        OnLine = _ => going?.Wrote = _host.Clock.GetTimestamp(),
                        SessionRecord = _host.Sessions.For(_run.StepDirectory),
                        ProcessSlot = reads.Slotted is not null && programs.TakeSlot is { } take ? token => take(directory, reads.Why, Waited, token) : null,

                        // A side-task's program works in the main tree: its lock is taken once the program's slot is held,
                        // never while it waits for one, so the engine's folds wait only for its work.
                        Starting = async (_, token) =>
                        {
                            tree = LegTreeHold is { } hold ? await hold(token).ConfigureAwait(false) : null;

                            // Held to the step's named paths by nothing: what stands outside them is read, to be put right after it.
                            if (beyond is not null && await beyond.LookAsync(token).ConfigureAwait(false) is { } earlier)
                            {
                                await _events.EmitAsync(new Notice(_run.Mask.Redact($"'{call.Program}': {earlier}")) { SaysLeft = true }).ConfigureAwait(false);
                            }

                            going?.Starts(_host.Clock.GetTimestamp());
                            began = true;
                        },
                    },
                    cancellationToken).ConfigureAwait(false);
            }
            catch (ProgramStartException ex)
            {
                return ProgramRan.Not($"'{call.Program}' could not be started: {await ToldAsync(call.Program, ex, ex.NoRoom ? "this machine has no room for one more process now: call it again later" : "the system refused to, as one that is no program of this machine's form, or may not be run here").ConfigureAwait(false)}");
            }
            catch (ProcessSlotRefusedException ex)
            {
                return ProgramRan.Not($"'{call.Program}' was not started: {await ToldAsync(call.Program, ex, Unstarted).ConfigureAwait(false)}");
            }
            catch (HarnessException ex) when (!began && KnownCauses.Answerable(ex))
            {
                return ProgramRan.Not($"'{call.Program}' was not started: {await ToldAsync(call.Program, ex, Unstarted).ConfigureAwait(false)}");
            }
            catch (Exception ex)
            {
                if (KnownCauses.FirstEnd(ex) is ProcessStoppedException { Uncontained: { } unreached })
                {
                    await LeftRunningAsync(line, unreached).ConfigureAwait(false);
                }

                // Stopped, or failed beside its run: what it left is still looked at, and said, before the end goes on.
                if (began)
                {
                    if (beyond is not null && await beyond.PutBackAsync().ConfigureAwait(false) is { } outsideLeft)
                    {
                        await _events.EmitAsync(new Notice(_run.Mask.Redact($"'{call.Program}': {outsideLeft}")) { SaysLeft = true }).ConfigureAwait(false);
                    }

                    if (await held.AfterwardAsync(CancellationToken.None).ConfigureAwait(false) is { } leaving)
                    {
                        await _events.EmitAsync(new Notice(_run.Mask.Redact(leaving)) { SaysLeft = true }).ConfigureAwait(false);
                    }

                    await FollowedAsync(AgentGraphWrite.Command(tool)).ConfigureAwait(false);
                }

                throw;
            }

            if (result.Uncontained is { } left)
            {
                await LeftRunningAsync(line, left).ConfigureAwait(false);
            }

            // Asked before anything else of the tool's goes on over the tree the program wrote.
            var made = await held.AfterwardAsync(CancellationToken.None).ConfigureAwait(false);
            var righted = beyond is null ? null : await beyond.PutBackAsync().ConfigureAwait(false);
            var ok = made is null && result.Stopped == PhaseStop.None && result.ExitCode == 0;
            var ended = result.Stopped == PhaseStop.Silence
                ? NotByItself(going, $"stopped, for it printed nothing for {result.StallSeconds.ToString(CultureInfo.InvariantCulture)} s", result.Duration, saysHowLong: false)
                : result.Stopped == PhaseStop.Asked ? NotByItself(going, $"ended as you asked, {LedgerReport.FormatDuration(result.Duration)} in", result.Duration, saysHowLong: true)
                : ChildEnd.Killed(result.ExitCode) ? NotByItself(going, $"exit {result.ExitCode.ToString(CultureInfo.InvariantCulture)}: as something outside a program ends one", result.Duration, saysHowLong: false)
                : $"exit {result.ExitCode.ToString(CultureInfo.InvariantCulture)}";

            var printed = await PrintedAsync(result, output, lines, head, cancellationToken).ConfigureAwait(false);

            await FollowedAsync(AgentGraphWrite.Command(tool)).ConfigureAwait(false);

            return new ProgramRan(ok && printed.Kept, true, $"{ended}{printed.Said}{(made is null ? string.Empty : $"; {made.TrimEnd('.')}")}{(righted is null ? string.Empty : $"; {righted}")}{kept?.Said}");
        }
        finally
        {
            tree?.Dispose();
        }
    }

    /// <summary>
    /// Writes what a program printed where the call says - masked already, as its log keeps it, read back from there a line at
    /// a time - and says so: into the file the call names, or the answer's lines, under <paramref name="head"/> where one is given.
    /// </summary>
    private async Task<(bool Kept, string Said)> PrintedAsync(PhaseResult result, (string Asked, string Full, HeldBaseline Over)? output, ResultLines lines, string? head, CancellationToken cancellationToken)
    {
        try
        {
            if (output is not { } file)
            {
                var any = false;

                foreach (var printed in result.Output.Lines())
                {
                    if (!any && head is not null)
                    {
                        await lines.HeadAsync($"{head}:", cancellationToken).ConfigureAwait(false);
                    }

                    any = true;
                    await (head is null ? lines.LineAsync(printed, cancellationToken) : lines.BlockLineAsync(printed, cancellationToken)).ConfigureAwait(false);
                }

                return (true, any ? string.Empty : "; it printed nothing");
            }

            // Decided again as it lands, held from its root with no link on the way: a link the program put there leads nowhere.
            var refused = _host.Files.Write(
                _paths.WritableRootOf(file.Full),
                file.Full,
                into =>
                {
                    foreach (var printed in result.Output.Lines())
                    {
                        into.Write(Utf8Text.Encode(printed + "\n"));
                    }
                },
                landing => OpenedPlace(landing, write: true).Denied,
                file.Over,
                cancellationToken);

            if (refused is not null)
            {
                return (false, $"; its output was not written to '{Said(file.Full)}': {refused.Reason.TrimEnd('.')}");
            }

            Tally.Wrote(file.Full);

            return (true, $"; its output is in '{Said(file.Full)}'");
        }
        catch (PhaseOutputUnreadException unread)
        {
            return (false, $"; its output could not be read back: {await ToldAsync("its log", unread, $"the system would not read its log; {Again}").ConfigureAwait(false)}");
        }
        catch (Exception unkept) when (output is not null && KnownCauses.FileFailure(unkept))
        {
            return (false, $"; its output was not written to '{Said(output.Value.Full)}': {await ToldAsync(output.Value.Asked, unkept, $"the system would not write it; {Again}").ConfigureAwait(false)}");
        }
    }

    /// <summary>
    /// Where a program's output is written: a place the agent may write, that is no directory and no file git tracks - whose
    /// content the call would replace unseen - with what stood there as it was decided; or why the program is not run.
    /// </summary>
    private async Task<((string Asked, string Full, HeldBaseline Over)? Place, ProgramRan? Refused)> OutputPlaceAsync(string? asked, CancellationToken cancellationToken)
    {
        if (asked is null)
        {
            return (null, null);
        }

        var place = WritePlace(asked);

        if (place.Denied is { } denied)
        {
            return (null, ProgramRan.Refused(asked, denied));
        }

        var full = place.Full!;
        var kind = _host.FileSystem.KindOf(full);

        if (kind == PathKind.Directory)
        {
            return (null, ProgramRan.Not($"out '{Said(full)}' is a directory: name a file"));
        }

        if (kind != PathKind.None && await TrackedAsync(full, cancellationToken).ConfigureAwait(false) is { } tracked)
        {
            return (null, ProgramRan.Not($"out '{Said(full)}' {tracked}: name another, such as one under {AgentScratch.DirectoryName}/"));
        }

        return ((asked, full, kind == PathKind.None ? HeldBaseline.Of(digest: null) : HeldBaseline.AsFound), null);
    }

    /// <summary>Why the file at <paramref name="full"/>, which is there, is not written over: git tracks it, or could not say; null where git tracks no such file.</summary>
    private async Task<string?> TrackedAsync(string full, CancellationToken cancellationToken)
    {
        try
        {
            // By the name the file system holds it by, which git's index is asked by exactly.
            var stands = _host.FileSystem.FinalPathAt(full);

            return (await _host.Git.ListIndexAsync(Path.GetDirectoryName(stands)!, [Path.GetFileName(stands)], cancellationToken).ConfigureAwait(false)).Count > 0
                ? "is a file git tracks, which a program's output never replaces"
                : null;
        }
        catch (HarnessException untold) when (KnownCauses.Answerable(untold))
        {
            return $"is there already, and git could not say whether it tracks it ({await ToldAsync(full, untold, "the system would not let it be looked at").ConfigureAwait(false)})";
        }
    }

    private const string Unstarted = "the system refused something this tool asks of it first: call it again";

    private const string Again = "call it again with out naming another file under " + AgentScratch.DirectoryName + "/";

    /// <summary>How the program <paramref name="judged"/> allows is given its code by a file, for the refusal of a word that may have been that code; empty where it takes none in its words.</summary>
    private static string WayOfCode(ProgramJudged judged)
        => judged.Texts is not null ? $"code goes into a script under {AgentScratch.DirectoryName}/, named by its path; "
            : judged.CodeFile is var (option, ending) ? $"its program goes into a file under {AgentScratch.DirectoryName}/, as {option} {AgentScratch.DirectoryName}/x.{ending}; "
            : string.Empty;

    /// <summary>
    /// What the agent is told of <paramref name="met"/>: its own words, where this tool wrote them all; else <paramref name="otherwise"/>, for they hold the system's, in the language of the machine, which are the person's
    /// (<see cref="SystemSaidAsync"/>).
    /// </summary>
    /// <param name="of">What it was met at.</param>
    /// <param name="met">What was met.</param>
    /// <param name="otherwise">The same in this tool's words, as a clause.</param>
    private async Task<string> ToldAsync(string of, Exception met, string otherwise)
    {
        for (var at = met; at is not null; at = at.InnerException)
        {
            if (at is System.ComponentModel.Win32Exception || KnownCauses.FileFailureOrUntoldPlace(at))
            {
                await SystemSaidAsync(of, met).ConfigureAwait(false);
                return otherwise;
            }
        }

        // Its wait for a slot among them, whose holders are other runs' of the machine.
        return SlotEntry.Unnamed(met.Message).TrimEnd('.');
    }

    /// <summary>Says to the person what the system said, which the agent's answer leaves out.</summary>
    private async Task SystemSaidAsync(string of, Exception met)
        => await _events.EmitAsync(new Notice(_run.Mask.Redact($"'{of}', of an agent's program: {met.Message.TrimEnd('.')}")) { SaysLeft = true }).ConfigureAwait(false);

    /// <summary>A refusal of a program by what it is.</summary>
    private static AgentPolicyAnswer.Denied Program(string why) => new(AgentProgramRule.Rule, AgentPolicySource.Builtin, why);

    /// <summary>Says where a program's wait for a slot of the machine stands.</summary>
    private void Waited(string said) => _events.EmitAsync(new Notice(_run.Mask.Redact(said))).AsTask().GetAwaiter().GetResult();

    /// <summary>
    /// Says what a leg's line says of its isolation - that there is none, or what it leaves reached - each once for the run's
    /// calls, however many programs they run.
    /// </summary>
    private async Task IsolationSaidAsync(ExecutionIsolation held)
    {
        foreach (var said in new[] { held.Notice }.OfType<string>().Concat(held.LinkedWorktrees).Concat(held.HiddenOnADrive).Concat(held.UnreadiedSdks).Concat(held.UnlaidPackages))
        {
            if (_isolationSaid.Add(said))
            {
                await _events.EmitAsync(new Notice(said)).ConfigureAwait(false);
            }
        }

        held.Told = Waited;
    }
}
