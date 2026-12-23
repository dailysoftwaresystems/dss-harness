namespace DssHarness.Core.Results;

/// <summary>What a task that has ended raised, read without waiting on it.</summary>
internal static class TaskEnding
{
    /// <summary>
    /// What <paramref name="task"/>, ended, raised: the first exception of a fault, and of a cancellation the one it was
    /// cancelled with - on the token that stopped it, or on none where the system aborted a call it made
    /// (<see cref="KnownCauses.Stop"/>) - never one made up in its place, which would say a stop nobody gave; none where it
    /// ran to its end.
    /// </summary>
    /// <param name="task">A task that has ended.</param>
    /// <exception cref="InvalidOperationException"><paramref name="task"/> has not ended.</exception>
    internal static Exception? RaisedBy(Task task)
    {
        ArgumentNullException.ThrowIfNull(task);

        if (!task.IsCompleted)
        {
            throw new InvalidOperationException("only a task that has ended says what it raised");
        }

        if (!task.IsCanceled)
        {
            return task.Exception?.InnerException;
        }

        try
        {
            task.GetAwaiter().GetResult();
            return null;
        }
        catch (OperationCanceledException cancelled)
        {
            // Raised again as it was raised: an async method's task keeps the cancellation it ended with, token and all.
            return cancelled;
        }
    }
}
