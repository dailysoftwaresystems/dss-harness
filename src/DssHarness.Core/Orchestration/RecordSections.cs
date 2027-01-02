using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration;

/// <summary>
/// The sections the repository's orchestrator and run records are decided in, each named by one file, with no other process
/// inside the same file's section at once: one orchestrator's own - its record's (<see cref="OrchestrationStore.Exclusively{T}"/>) -
/// and the repository's one across its runs (<see cref="OrchestrationStore.AcrossRuns{T}(HarnessLayout, Func{T}, CancellationToken, FileSystem.GivenNone)"/>),
/// whose files the store alone names. The one seam every section is held through: the store holds it, every service holds the
/// sections through the store, and nothing else enters one.
/// </summary>
public interface IRecordSections
{
    /// <summary>
    /// Runs <paramref name="work"/> with no other process inside the section of <paramref name="file"/>, waiting for another
    /// process's for as long as it holds it; a section this thread holds already is held again at once, so work inside one
    /// that enters it again goes on inside it.
    /// </summary>
    /// <typeparam name="T">What the work answers.</typeparam>
    /// <param name="file">The file the section is of.</param>
    /// <param name="work">The reading, the decision and the writing, all synchronous.</param>
    /// <param name="cancellationToken">Ends the wait, before the work begins.</param>
    /// <exception cref="HarnessException">The section could not be entered, said in the refusal's own words; nothing was read or changed.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> ended the wait; nothing was read or changed.</exception>
    T Within<T>(string file, Func<T> work, CancellationToken cancellationToken);
}

/// <inheritdoc cref="IRecordSections"/>
/// <remarks>
/// Each section is the machine-wide lock of its file (<see cref="MachineWideFile"/>): another process's is waited for for as
/// long as it holds it - a holder that ended holding it is let go by the system - told after five seconds and then every five minutes naming the file,
/// and ended by the token; never refused for how long another took.
/// </remarks>
/// <param name="fileSystem">Tells where a section's file is, however its path is spelt (<see cref="RecordMutex.NamesOf"/>).</param>
/// <param name="output">Told where a wait for another process's section stands.</param>
/// <param name="clock">The clock each wait is measured and told on: its store's; the system's where none is given.</param>
public sealed class MachineWideSections(IFileSystem fileSystem, IHarnessOutput output, TimeProvider? clock = null) : IRecordSections
{
    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly IHarnessOutput _output = output;
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    /// <inheritdoc/>
    public T Within<T>(string file, Func<T> work, CancellationToken cancellationToken)
        => MachineWideFile.Update(_fileSystem, file, MachineWideFile.Window, told => _output.Info(ToolPackage.Id, told.Line()), _clock, work, cancellationToken);
}
