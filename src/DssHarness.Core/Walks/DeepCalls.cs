using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;

namespace DssHarness.Core.Walks;

/// <summary>
/// A library's call that recurses as deep as its input nests, given the stack it needs: no depth is refused and none is cut
/// short, and memory is the only bound. A stack overflow cannot be caught in .NET - it ends the process - so a library's
/// recursion whose depth the input decides runs through here (<see cref="RunSized"/>), on one thread whose stack holds the
/// depth the input nests to, measured before the call, never on whatever stack its caller happens to have.
/// </summary>
/// <remarks>
/// <para>
/// For a recursion we cannot make anything else of. Our own walks keep what they have open on stacks of their own
/// (<see cref="Memo{TKey, TAnswer}"/>, <see cref="AskedOnce{TKey, TAnswer}"/>, <see cref="Frame{T}"/>): every collection the
/// runtime makes goes through a thread's whole stack, so a recursion that deep takes time that grows faster than its depth.
/// </para>
/// <para>
/// The call's thread is a background one, started with the caller's execution context, so what flows with it - an
/// <see cref="AsyncLocal{T}"/>, the culture - flows to the call; the caller waits for it, and what the call throws is
/// thrown on in the caller through <see cref="ExceptionDispatchInfo"/>, its type, its message and its stack trace kept.
/// A thread's stack is reserved address space, its pages committed only as the call reaches them. Nothing here asks the
/// operating system: a thread of a given stack is .NET's own, on every platform.
/// </para>
/// </remarks>
public static class DeepCalls
{
    /// <summary>
    /// What a sized call's thread holds beyond its depth's frames (<see cref="RunSized"/>): the thread's own start, the
    /// call's way down to its recursion, the work at the deepest level - a parser's own calls, an exception thrown and
    /// unwound there, a collection the runtime runs there - with room to spare.
    /// </summary>
    public const int SizedBaseBytes = 1024 * 1024;

    /// <summary>
    /// The most a sized call takes of its caller's stack (<see cref="RunSized"/>): a need this small runs where it stands
    /// when the stack holds it and an ordinary call chain beyond, so a file that nests a few levels starts no thread.
    /// Small enough to take where the runtime's check of an ordinary call chain has just passed, on a 32-bit system too.
    /// </summary>
    public const int InlineBytes = 32 * 1024;

    /// <summary>
    /// <paramref name="call"/>'s answer, run on a stack that holds <paramref name="depth"/> frames of
    /// <paramref name="frameBytes"/> each and <see cref="SizedBaseBytes"/> beyond: for a library's recursion, whose depth
    /// the input nests to and was measured before the call. A need of at most <see cref="InlineBytes"/> runs where it
    /// stands, when the caller's stack is found to hold it and an ordinary call chain beyond.
    /// </summary>
    /// <remarks>
    /// A .NET thread's stack is given as an <see cref="int"/> count of bytes - the runtime's own fact - so a depth whose
    /// stack would pass <see cref="int.MaxValue"/> bytes cannot be given one thread. It is said, never run into: an
    /// <see cref="InsufficientExecutionStackException"/> whose message names the depth, the bytes it needs and the fact,
    /// thrown before anything is called. A reader turns it into its refusal of the file.
    /// </remarks>
    /// <typeparam name="T">The answer.</typeparam>
    /// <param name="depth">How deep the call recurses: the levels its input nests to.</param>
    /// <param name="frameBytes">The most stack one level of the recursion takes, measured, with a margin.</param>
    /// <param name="call">The call.</param>
    /// <exception cref="InsufficientExecutionStackException">The stack the depth needs passes what one thread can be given.</exception>
    public static T RunSized<T>(long depth, int frameBytes, Func<T> call)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(depth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frameBytes);
        ArgumentNullException.ThrowIfNull(call);

        if (depth > (int.MaxValue - SizedBaseBytes) / frameBytes)
        {
            throw new InsufficientExecutionStackException(
                $"a call {depth} levels deep, of {frameBytes} bytes a level, needs {(Int128)depth * frameBytes + SizedBaseBytes} bytes of stack, "
                + $"and a .NET thread's stack is given as an int count of bytes, at most {int.MaxValue}: no one thread can hold it");
        }

        var need = (int)(depth * frameBytes);

        return need <= InlineBytes && Holds(need) ? call() : OnThread(call, need + SizedBaseBytes);
    }

    /// <summary>
    /// Whether the stack where this is called holds <paramref name="bytes"/> - at most <see cref="InlineBytes"/> - and an
    /// ordinary call chain beyond: the bytes are taken off the stack, here, only once the runtime's check says the stack
    /// holds an ordinary call chain, which is more than they are; and the check is asked again beyond them.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool Holds(int bytes)
    {
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
        {
            return false;
        }

        if (bytes == 0)
        {
            return true;
        }

        Span<byte> taken = stackalloc byte[bytes];
        taken[^1] = 1;

        return RuntimeHelpers.TryEnsureSufficientExecutionStack() && taken[^1] == 1;
    }

    /// <summary>
    /// <paramref name="call"/>'s answer, run on a new background thread of <paramref name="stackBytes"/> started with the
    /// caller's execution context, the caller waiting for it; what it throws is thrown on here, as it was thrown.
    /// </summary>
    private static T OnThread<T>(Func<T> call, int stackBytes)
    {
        var answer = default(T)!;
        ExceptionDispatchInfo? thrown = null;

        var thread = new Thread(
            () =>
            {
                try
                {
                    answer = call();
                }
                catch (Exception ex)
                {
                    thrown = ExceptionDispatchInfo.Capture(ex);
                }
            },
            stackBytes)
        {
            IsBackground = true,
            Name = "deep call",
        };

        thread.Start();
        thread.Join();
        thrown?.Throw();

        return answer;
    }
}
