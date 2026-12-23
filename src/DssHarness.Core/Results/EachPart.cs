using System.Runtime.ExceptionServices;

namespace DssHarness.Core.Results;

/// <summary>
/// The parts of a way out - each gives something back, lets go of it or says a line of it - done every one whatever another
/// raises: a line that could not be told never leaves a slot, a turn, a room or a hold with work that has ended. What they
/// raised is raised once all are done, none hidden.
/// </summary>
internal static class EachPart
{
    /// <summary>
    /// Does each of <paramref name="parts"/>, in order, then raises what was raised first, where something was, what each
    /// after it raised beside it (<see cref="Met"/>).
    /// </summary>
    /// <param name="parts">The parts.</param>
    public static void Done(params IEnumerable<Action> parts)
    {
        if (Met(null, parts) is { } met)
        {
            ExceptionDispatchInfo.Throw(met);
        }
    }

    /// <summary>
    /// Answers what <paramref name="work"/> answers once <paramref name="wayOut"/>, each part of the way out of it, is done,
    /// whatever the work came to: what a part raises is raised beside what the work raised, never in its place
    /// (<see cref="Met"/>), as a <c>finally</c> or a disposal that raises would put it - and where the work answered, its
    /// answer and what was met are handed together to <paramref name="beside"/>, which makes the one answer that says both:
    /// raised over the answer, what was met would throw away what the work came to.
    /// </summary>
    /// <typeparam name="T">What the work answers.</typeparam>
    /// <param name="work">The work.</param>
    /// <param name="beside">The answer that says both: what the work answered, and what the way out met, every part's together.</param>
    /// <param name="wayOut">What is done once it ends: what it held let go.</param>
    public static async Task<T> AfterAsync<T>(Func<Task<T>> work, Func<T, Exception, T> beside, params IEnumerable<Action> wayOut)
    {
        ArgumentNullException.ThrowIfNull(work);
        ArgumentNullException.ThrowIfNull(beside);

        T answer;

        try
        {
            answer = await work().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            ExceptionDispatchInfo.Throw(Met(ex, wayOut)!);
            throw;
        }

        return Met(null, wayOut) is { } met ? beside(answer, met) : answer;
    }

    /// <summary>
    /// What <paramref name="parts"/>, each done in order whatever came before it, leave to be raised once all are: what each
    /// raises beside <paramref name="met"/>, raised before them - by the parts before, or by the work they are the way out of,
    /// its stop among them - and beside what each before it raised, all raised together once in one step
    /// (<see cref="KnownCauses.Together"/>); <paramref name="met"/> as it came where none of them raised anything, and
    /// <see langword="null"/> where nothing was raised.
    /// </summary>
    /// <param name="met">What was raised before them.</param>
    /// <param name="parts">The parts.</param>
    public static Exception? Met(Exception? met, params IEnumerable<Action> parts)
    {
        ArgumentNullException.ThrowIfNull(parts);

        var raised = met is null ? new List<Exception>() : [met];

        foreach (var part in parts)
        {
            try
            {
                part();
            }
            catch (Exception ex)
            {
                raised.Add(ex);
            }
        }

        return raised.Count == 0 ? null : KnownCauses.Together(raised);
    }
}
