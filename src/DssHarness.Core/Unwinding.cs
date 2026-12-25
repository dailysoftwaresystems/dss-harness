namespace DssHarness.Core;

/// <summary>
/// Goes on from an awaited work only once that work's own calls have returned. A task that ends goes on inline: what awaited it
/// runs inside the calls that ended it, so all they hold - of a bind, every compilation it made - stays in memory for as long
/// as what goes on takes, though nothing reads it again.
/// </summary>
internal static class Unwinding
{
    /// <summary>
    /// What <paramref name="work"/> answers, or how it failed, told once nothing of it is on the stack. Work that never waited
    /// has returned already, and is told as it is.
    /// </summary>
    /// <typeparam name="T">What it answers.</typeparam>
    /// <param name="work">The work, begun.</param>
    public static async Task<T> UnwoundAsync<T>(this Task<T> work)
    {
        ArgumentNullException.ThrowIfNull(work);

        if (!work.IsCompleted)
        {
            await ((Task)work).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        }

        return await work.ConfigureAwait(false);
    }
}
