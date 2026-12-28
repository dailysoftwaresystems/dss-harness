using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace DssHarness.Tests;

/// <summary>
/// What ends a wait of a row on work of the harness's own that went wrong. It is a type of its own, and no
/// <see cref="TimeSpan"/>, so a task waited for under it is waited for by <see cref="TestWaits"/>, whose end says what
/// never came.
/// </summary>
internal sealed class TestBound
{
    /// <summary>
    /// How long a row waits for what is to come, before it fails rather than hold the test process: each such wait ends as
    /// what it waits for comes, so only work gone wrong meets it. It must outlast the machine under the whole suite's load - a
    /// process spawn there has been measured taking over 30 s (the stack shows the wait inside a native CreateProcess), so
    /// healthy work can pass 30 s - and it must still end work that hangs, for the suite has no hang watchdog of its own
    /// (<c>--long-running</c> only reports). 120 s: the suite's own "long running" threshold, so a test that reaches the
    /// bound was already flagged twice as slow before it failed.
    /// </summary>
    internal static readonly TestBound Hang = new(TimeSpan.FromSeconds(120));

    private TestBound(TimeSpan span) => Span = span;

    /// <summary>The time itself, for a wait that takes one: such a wait says what never came by itself.</summary>
    internal TimeSpan Span { get; }

    /// <summary>Another bound: of work measured taking longer than <see cref="Hang"/> on a loaded machine, or of a bound's own test.</summary>
    internal static TestBound Of(TimeSpan span) => new(span);
}

/// <summary>The waits of a row for what is to come, each ended by a <see cref="TestBound"/> that says what never came.</summary>
internal static partial class TestWaits
{
    /// <summary>Waits for <paramref name="task"/>, and fails saying <paramref name="what"/> never came where <paramref name="bound"/> ends the wait.</summary>
    /// <param name="task">What is waited for.</param>
    /// <param name="bound">What ends the wait where it never comes.</param>
    /// <param name="cancellationToken">The test's own token.</param>
    /// <param name="what">What is waited for, as the row spells it.</param>
    /// <exception cref="TimeoutException"><paramref name="task"/> had not ended by <paramref name="bound"/>.</exception>
    internal static async Task WaitAsync(this Task task, TestBound bound, CancellationToken cancellationToken = default, [CallerArgumentExpression(nameof(task))] string what = "")
    {
        try
        {
            await task.WaitAsync(bound.Span, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException) when (!task.IsCompleted)
        {
            throw NeverCame(what, bound);
        }
    }

    /// <summary>What <paramref name="task"/> gives, waited for as <see cref="WaitAsync(Task, TestBound, CancellationToken, string)"/> waits.</summary>
    /// <typeparam name="T">What the task gives.</typeparam>
    /// <param name="task">What is waited for.</param>
    /// <param name="bound">What ends the wait where it never comes.</param>
    /// <param name="cancellationToken">The test's own token.</param>
    /// <param name="what">What is waited for, as the row spells it.</param>
    /// <exception cref="TimeoutException"><paramref name="task"/> had not ended by <paramref name="bound"/>.</exception>
    internal static async Task<T> WaitAsync<T>(this Task<T> task, TestBound bound, CancellationToken cancellationToken = default, [CallerArgumentExpression(nameof(task))] string what = "")
    {
        try
        {
            return await task.WaitAsync(bound.Span, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException) when (!task.IsCompleted)
        {
            throw NeverCame(what, bound);
        }
    }

    /// <summary>
    /// Waits until <paramref name="holds"/>, for a state nothing tells of as it comes - a file another program writes, a
    /// process that ends -, looked at again a hundred times a second. What can tell of itself is waited for by its task.
    /// </summary>
    /// <param name="holds">What is waited for.</param>
    /// <param name="cancellationToken">The test's own token.</param>
    /// <param name="beside">The work it comes of, where there is one: once that ended with nothing come, nothing can.</param>
    /// <param name="seen">What stands instead, said where it never comes.</param>
    /// <param name="bound">What ends the wait, where it is not <see cref="TestBound.Hang"/>.</param>
    /// <param name="what">What is waited for, as the row spells it.</param>
    /// <exception cref="TimeoutException">It had not come by the bound, or the work it comes of ended without it.</exception>
    internal static async Task UntilAsync(
        Func<bool> holds,
        CancellationToken cancellationToken,
        Task? beside = null,
        Func<string>? seen = null,
        TestBound? bound = null,
        [CallerArgumentExpression(nameof(holds))] string what = "")
    {
        bound ??= TestBound.Hang;

        for (var since = TimeProvider.System.GetTimestamp(); ;)
        {
            // Asked before the look, so what came as the work ended, or as the bound was met, is seen.
            var (ended, met) = (beside is { IsCompleted: true }, TimeProvider.System.GetElapsedTime(since) >= bound.Span);

            if (holds())
            {
                return;
            }

            if (ended)
            {
                await beside!.ConfigureAwait(false);
                throw new TimeoutException($"'{OneLine(what)}' never came: the work it comes of ended without it{Seen(seen)}");
            }

            if (met)
            {
                throw NeverCame(what, bound, seen);
            }

            await Task.Delay(Look, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>What <paramref name="read"/> finds once it finds something, waited for as <see cref="UntilAsync"/> waits.</summary>
    /// <typeparam name="T">What is read.</typeparam>
    /// <param name="read">Reads what is waited for: null while it is not there.</param>
    /// <param name="cancellationToken">The test's own token.</param>
    /// <param name="beside">The work it comes of, where there is one.</param>
    /// <param name="seen">What stands instead, said where it never comes.</param>
    /// <param name="what">What is waited for, as the row spells it.</param>
    /// <exception cref="TimeoutException">It had not come by the bound, or the work it comes of ended without it.</exception>
    internal static async Task<T> FoundAsync<T>(
        Func<T?> read,
        CancellationToken cancellationToken,
        Task? beside = null,
        Func<string>? seen = null,
        [CallerArgumentExpression(nameof(read))] string what = "")
        where T : class
    {
        T? found = null;
        await UntilAsync(() => (found = read()) is not null, cancellationToken, beside, seen, what: what).ConfigureAwait(false);

        return found!;
    }

    /// <summary>Waits as <see cref="UntilAsync"/> does, on this thread: for a hook or a thread of a row, which can await nothing.</summary>
    /// <param name="holds">What is waited for.</param>
    /// <param name="seen">What stands instead, said where it never comes.</param>
    /// <param name="what">What is waited for, as the row spells it.</param>
    /// <exception cref="TimeoutException">It had not come by <see cref="TestBound.Hang"/>.</exception>
    internal static void Until(Func<bool> holds, Func<string>? seen = null, [CallerArgumentExpression(nameof(holds))] string what = "")
    {
        for (var since = TimeProvider.System.GetTimestamp(); ;)
        {
            var met = TimeProvider.System.GetElapsedTime(since) >= TestBound.Hang.Span;

            if (holds())
            {
                return;
            }

            if (met)
            {
                throw NeverCame(what, TestBound.Hang, seen);
            }

            Thread.Sleep(Look);
        }
    }

    /// <summary>How long after a look at what is waited for the next is made.</summary>
    internal static readonly TimeSpan Look = TimeSpan.FromMilliseconds(10);

    private static TimeoutException NeverCame(string what, TestBound bound, Func<string>? seen = null)
        => new(string.Create(CultureInfo.InvariantCulture, $"waited {bound.Span.TotalSeconds} s for '{OneLine(what)}', which never came{Seen(seen)}{TestStands.Said()}"));

    private static string Seen(Func<string>? seen) => seen is null ? string.Empty : $": {seen()}";

    private static string OneLine(string what) => Blanks().Replace(what, " ");

    [GeneratedRegex(@"\s+")]
    private static partial Regex Blanks();
}
