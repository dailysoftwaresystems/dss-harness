using DssHarness.Core.Execution;
using DssHarness.Core.Results;

namespace DssHarness.Core.Application.Dispatch;

/// <summary>
/// Shows this machine's dispatch queue: the use case the <c>queue</c> command answers - each class of unit, its
/// capacity, its holders and its waiting units, by tenant - read from the queue's own records, changing nothing.
/// </summary>
public interface IShowQueue : IUseCase
{
    /// <summary>
    /// The queue as it stands: each class, its capacity, who holds and who waits, the capacities by the rule a heavy leg of
    /// the tree <paramref name="directory"/> is in would be admitted by - the machine's settings file, then that tree's
    /// config.json - or by the settings file alone where it is in no initialised repository.
    /// </summary>
    /// <param name="directory">The directory the command was typed in.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <returns>The queue's classes, in the order the queue keeps them.</returns>
    /// <exception cref="HarnessException">
    /// The queue's records, this machine's settings file or the tree's config.json could not be read.
    /// </exception>
    Task<IReadOnlyList<DispatchClass>> ShowAsync(string directory, CancellationToken cancellationToken = default);
}

/// <summary>
/// Shows this machine's dispatch queue as its one owner reads it (<see cref="MachineDispatchQueue.Queue"/>), with the rule
/// in force read by the one reading of it for what admits no leg of its own (<see cref="TreeAdmission"/>) - which a command
/// an agent runs takes its process slot by too - so <c>queue</c> and <c>legs</c> never say two rules: a front end asks the
/// use case, never the owner that admits units by the same records.
/// </summary>
/// <param name="queue">The machine's dispatch queue.</param>
/// <param name="trees">Reads the rule in force for the directory's tree.</param>
public sealed class ShowQueue(MachineDispatchQueue queue, TreeAdmission trees) : IShowQueue
{
    private readonly MachineDispatchQueue _queue = queue;
    private readonly TreeAdmission _trees = trees;

    /// <inheritdoc/>
    public async Task<IReadOnlyList<DispatchClass>> ShowAsync(string directory, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        return _queue.Queue((await _trees.RuleAsync(directory, cancellationToken).ConfigureAwait(false))?.Rule);
    }
}
