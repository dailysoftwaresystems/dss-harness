using System.Collections;
using System.Runtime.Versioning;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using Microsoft.Mxc.Sdk.V1;

namespace DssHarness.Core.Processes;

/// <summary>
/// The step that starts a program inside MXC's process container (<see cref="MxcProcessContainer"/>): the contained step
/// starts this tool as <c>isolate-exec</c> in the child's place, inside the step's job, and this starts the program inside
/// a container of its own - its places as the step was handed them, its working directory this process's own, its
/// environment this process's own with the profile's variables set over it - hands it this process's input, hands its output and errors back as they come, and ends with its exit code.
/// </summary>
/// <remarks>
/// Not a command anyone uses: nobody types it, help does not list it, and no host is ever asked to run it. Where the
/// container cannot be made - or what the program read or wrote could be handed on only in part, which makes nothing it
/// ended with a result - the step says why on its error stream and ends with <see cref="ContainExec.Failed"/>, never
/// with a code the program could end with.
/// </remarks>
[SupportedOSPlatform("windows")]
public static class IsolateExec
{
    /// <summary>
    /// Starts <paramref name="program"/> inside a container over <paramref name="places"/>, and waits for it.
    /// </summary>
    /// <param name="places">The profile's places.</param>
    /// <param name="program">The program, by its whole path.</param>
    /// <param name="arguments">Its arguments.</param>
    /// <param name="variables">The profile's variables, set over this process's environment in the container's.</param>
    /// <param name="error">Where a failure of the step's own is said.</param>
    /// <param name="cancellationToken">Stops the wait; the job the step is in ends the program.</param>
    /// <returns>The program's own exit code, or <see cref="ContainExec.Failed"/> where no container was made, or where part of what the program read or wrote was not handed on.</returns>
    public static async Task<int> RunAsync(ContainedPlaces places, string program, IReadOnlyList<string> arguments, IReadOnlyList<KeyValuePair<string, string>> variables, TextWriter error, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(places);
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(variables);
        ArgumentNullException.ThrowIfNull(error);

        if (!Path.IsPathFullyQualified(program))
        {
            error.WriteLine($"{MxcProcessContainer.CommandName} was given '{program}', which is no whole path; the process runner names every program by its whole path.");
            return ContainExec.Failed;
        }

        MxcProcess process;
        using var grants = new ContainerGrants(places.Writable);

        try
        {
            // What no program inside can start by is given to none (PosixRuntimes): of the program's PATH, and of its own folder.
            var environment = Variables(variables);
            var drives = Drives();
            var runtimes = PosixRuntimes.Of($"{environment.GetValueOrDefault("PATH")};{Path.GetDirectoryName(program)}", places.Writable, drives, File.Exists);
            var request = MxcProcessContainer.Request(places with { Hidden = [.. places.Hidden, .. runtimes] }, program, arguments, Environment.CurrentDirectory, environment, drives, grants.Entries);

            if (grants.Led() is { } led)
            {
                error.WriteLine($"{MxcProcessContainer.CommandName} did not start '{program}': {led}.");
                return ContainExec.Failed;
            }

            // Asks MXC for none of its optional telemetry. It does not stop the Required events MXC writes of every start
            // to Windows event tracing, which no setting stops: they are said (MxcProcessContainer.EventsWritten).
            process = await MxcContainer.SpawnAsync(request, new SpawnOptions { Telemetry = new TelemetryConfig { Enabled = false } }, cancellationToken).ConfigureAwait(false);
        }
        catch (MxcException ex)
        {
            error.WriteLine($"{MxcProcessContainer.CommandName} could not start '{program}' inside MXC's process container: {ex.Message.TrimEnd('.')} ({ex.Code}).");
            return ContainExec.Failed;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or TypeInitializationException)
        {
            error.WriteLine($"{MxcProcessContainer.CommandName} could not load MXC's library to start '{program}': {ReportText.Sentence(ex.Message)}");
            return ContainExec.Failed;
        }

        using (process)
        {
            var handing = new Handing(process, program, error);
            var same = false;

            // MXC took each grant by its path as it made the container: one that is no longer the place granted leaves the program no result.
            try
            {
                if (grants.Led() is { } since)
                {
                    error.WriteLine($"{MxcProcessContainer.CommandName} ended '{program}' as it started, and it has no result: {since}.");
                    return ContainExec.Failed;
                }

                same = true;
                grants.Dispose();
            }
            finally
            {
                if (!same)
                {
                    handing.End();
                }
            }

            return await handing
                .ToTheEndAsync(Console.OpenStandardInput(), Console.OpenStandardOutput(), Console.OpenStandardError(), cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// What the step hands on between itself and the program it started, to the program's end: its input as it comes, and
    /// what the program writes back. Part of either that could not be handed on - the system ended a read or a write with
    /// the program there - is said as it happens, and leaves the program no result: the step answers its own failure,
    /// whatever the program ends with. The program never waits on a pipe nobody reads: what it writes is read to its end,
    /// handed back or not, and where it can be read no more - or its input was cut, which it would take for a whole one -
    /// the program is ended.
    /// </summary>
    /// <param name="process">The program.</param>
    /// <param name="program">The program, by its whole path, as it is said.</param>
    /// <param name="error">Where what could not be handed on is said.</param>
    internal sealed class Handing(IMxcProcess process, string program, TextWriter error)
    {
        private readonly TaskCompletionSource _unended = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Lock _saying = new();
        private int _cut;

        /// <summary>Hands everything on, and waits for the program.</summary>
        /// <param name="input">This step's input.</param>
        /// <param name="output">This step's output.</param>
        /// <param name="errors">This step's error output.</param>
        /// <param name="cancellationToken">Stops the wait.</param>
        /// <returns>The program's own exit code, or <see cref="ContainExec.Failed"/> where part of what it read or wrote was not handed on.</returns>
        public async Task<int> ToTheEndAsync(Stream input, Stream output, Stream errors, CancellationToken cancellationToken)
        {
            // Input is handed on as it comes and closed at its end; the program's end does not wait for it.
            if (process.StandardInput is { } taken)
            {
                _ = InAsync(input, taken);
            }

            var back = Task.WhenAll(BackAsync(process.StandardOutput, output), BackAsync(process.StandardError, errors));
            var ended = process.WaitAsync(cancellationToken);

            // A program the step could not end may wait for ever on what nobody reads: not waited for.
            if (await Task.WhenAny(ended, _unended.Task).ConfigureAwait(false) == _unended.Task)
            {
                return ContainExec.Failed;
            }

            var result = await ended.ConfigureAwait(false);

            await back.ConfigureAwait(false);

            return Volatile.Read(ref _cut) == 0 ? result.ExitCode : ContainExec.Failed;
        }

        /// <summary>
        /// Hands the program its input, to its end, and closes the program's. A write MXC refuses is a program that reads no
        /// more - its library gives a closed input and a failed write one failure - as one to any child's closed input is.
        /// </summary>
        private async Task InAsync(Stream input, Stream taken)
        {
            var buffer = new byte[4096];

            try
            {
                int read;

                while ((read = await input.ReadAsync(buffer).ConfigureAwait(false)) > 0)
                {
                    try
                    {
                        await taken.WriteAsync(buffer.AsMemory(0, read)).ConfigureAwait(false);
                        await taken.FlushAsync().ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is IOException or MxcException)
                    {
                        return;
                    }
                }
            }
            catch (ObjectDisposedException)
            {
                // The step's wait was given up, and the program let go of with it.
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                // One already ended read all it was to: its result stands.
                if (!Ended())
                {
                    Cut($"handed '{program}' only part of its input", ex);
                    End();
                }
            }
            finally
            {
                await taken.DisposeAsync().ConfigureAwait(false);
            }
        }

        /// <summary>
        /// Hands back what the program writes on one of its streams, to its end: read on to it once it can be handed back no
        /// more, so the program never waits on a full pipe.
        /// </summary>
        private async Task BackAsync(Stream? written, Stream to)
        {
            if (written is null)
            {
                return;
            }

            var buffer = new byte[4096];
            var handed = true;

            while (true)
            {
                int read;

                try
                {
                    read = await written.ReadAsync(buffer).ConfigureAwait(false);
                }
                catch (ObjectDisposedException)
                {
                    // As for its input.
                    return;
                }
                catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is MxcException)
                {
                    Cut(InPart, ex);
                    End();
                    return;
                }

                if (read == 0)
                {
                    return;
                }

                if (!handed)
                {
                    continue;
                }

                try
                {
                    await to.WriteAsync(buffer.AsMemory(0, read)).ConfigureAwait(false);
                    await to.FlushAsync().ConfigureAwait(false);
                }
                catch (Exception ex) when (KnownCauses.FileFailure(ex))
                {
                    handed = false;
                    Cut(InPart, ex);
                }
            }
        }

        /// <summary>What is said where part of what the program wrote was not handed back.</summary>
        private string InPart => $"handed back what '{program}' wrote only in part";

        /// <summary>Says what was not handed on whole, and leaves the program no result.</summary>
        private void Cut(string what, Exception why)
        {
            Volatile.Write(ref _cut, 1);
            Say($"{what}: {ReportText.Sentence(why.Message)}");
        }

        /// <summary>Whether the program has ended, or was let go of; not where MXC would not say.</summary>
        private bool Ended()
        {
            try
            {
                return process.TryGetExitCode(out _);
            }
            catch (Exception ex) when (ex is MxcException or ObjectDisposedException)
            {
                return ex is ObjectDisposedException;
            }
        }

        /// <summary>Ends the program, whose result is none; one that cannot be ended is said, and no longer waited for.</summary>
        internal void End()
        {
            try
            {
                process.Kill();
            }
            catch (Exception ex) when (ex is MxcException or ObjectDisposedException)
            {
                if (!Ended())
                {
                    Say($"could not end '{program}', which goes on: {ReportText.Sentence(ex.Message)}");
                    _unended.TrySetResult();
                }
            }
        }

        private void Say(string what)
        {
            lock (_saying)
            {
                error.WriteLine($"{MxcProcessContainer.CommandName} {what}");
            }
        }
    }

    /// <summary>
    /// This process's environment, whole - the child's, as the step was given it - with <paramref name="set"/> set over it,
    /// its names compared as Windows, the system it runs on, compares them (<see cref="EnvironmentVariables.Of"/>).
    /// </summary>
    private static EnvironmentVariables Variables(IReadOnlyList<KeyValuePair<string, string>> set)
        => EnvironmentVariables.Of(PlatformId.Windows, [.. Own(), .. set]);

    /// <summary>This process's environment, each variable that holds a value.</summary>
    private static IEnumerable<KeyValuePair<string, string>> Own()
    {
        foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            if (entry.Key is string name && entry.Value is string value)
            {
                yield return new(name, value);
            }
        }
    }

    /// <summary>The root of every fixed drive of this machine, the system's among them.</summary>
    private static IReadOnlyList<string> Drives()
    {
        var system = PlatformPaths.Root(Environment.SystemDirectory);

        return [.. DriveInfo.GetDrives()
            .Where(drive => drive.DriveType == DriveType.Fixed)
            .Select(drive => drive.RootDirectory.FullName)
            .Prepend(system ?? string.Empty)
            .Where(root => root.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)];
    }
}
