using System.Collections;
using System.Numerics;

namespace DssHarness.Core.Agents.SideTasks;

/// <summary>
/// A side-task's turns as its work holds them, oldest first: a value, one turn added at each turn's end (<see cref="Add"/>)
/// and the last written over as its launch's ending is said of it (<see cref="WithLast"/>) - never another - each in a step
/// whatever the chat's length, as is reading a turn by its place, which counts as the step it is (<see cref="Work.Step"/>), so
/// a reader that walks every turn to reach a few counts each turn it walks. What one value holds never changes, so a keeping holds
/// the turns as it took them while the chat goes on, and tells a turn written over since by its reference alone
/// (<c>Working.Kept</c>).
/// </summary>
/// <remarks>
/// The turns before the last are kept in blocks that double in size and are never moved, the last held by the value itself:
/// the next value is made over the same blocks, writing its last turn past every turn a value made before it reads, so an
/// add writes one turn and copies none. A value added to after another was made past it - which the work never does - is
/// made over blocks of its own, its turns copied once.
/// </remarks>
internal sealed class SideTaskTurnList : IReadOnlyList<SideTaskTurn>
{
    /// <summary>How many turns the first block holds, as a power of two: each block after it holds twice the one before.</summary>
    private const int FirstShift = 4;

    private readonly Blocks _blocks;

    /// <summary>The last turn, held by this value alone; null where it holds none.</summary>
    private readonly SideTaskTurn? _last;

    private SideTaskTurnList(Blocks blocks, int count, SideTaskTurn? last)
    {
        _blocks = blocks;
        Count = count;
        _last = last;
    }

    /// <summary>A list of no turn, over blocks of its own.</summary>
    public static SideTaskTurnList Empty() => new(new Blocks(), 0, null);

    /// <summary><paramref name="turns"/>, in their order, a step each (<see cref="Add"/>).</summary>
    /// <param name="turns">The turns.</param>
    public static SideTaskTurnList Of(IEnumerable<SideTaskTurn> turns)
    {
        ArgumentNullException.ThrowIfNull(turns);

        var list = Empty();

        foreach (var turn in turns)
        {
            list = list.Add(turn);
        }

        return list;
    }

    /// <inheritdoc/>
    public int Count { get; }

    /// <summary>The turn at <paramref name="index"/>: a step (<see cref="Work.Step"/>), as is each turn gone through in turn.</summary>
    /// <param name="index">Its place.</param>
    public SideTaskTurn this[int index]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)index, (uint)Count, nameof(index));
            Work.Step();

            return index == Count - 1 ? _last! : _blocks.At(index);
        }
    }

    /// <summary>
    /// These turns and <paramref name="turn"/> after them: the last of these written into the blocks past every turn a value
    /// before it reads - a step (<see cref="Work.Step"/>) - and <paramref name="turn"/> held by the new value.
    /// </summary>
    /// <param name="turn">The turn added.</param>
    public SideTaskTurnList Add(SideTaskTurn turn)
    {
        ArgumentNullException.ThrowIfNull(turn);

        if (Count == 0)
        {
            return new SideTaskTurnList(_blocks, 1, turn);
        }

        var at = Count - 1;

        // The blocks are this value's to write past its turns only while no value was made past them: claimed, or copied.
        var blocks = Interlocked.CompareExchange(ref _blocks.Filled, at + 1, at) == at ? _blocks : _blocks.Copied(at);
        blocks.Put(at, _last!);

        return new SideTaskTurnList(blocks, Count + 1, turn);
    }

    /// <summary>These turns with <paramref name="turn"/> in the last's place: nothing written, the blocks shared.</summary>
    /// <param name="turn">The turn the last becomes.</param>
    /// <exception cref="InvalidOperationException">These turns are none.</exception>
    public SideTaskTurnList WithLast(SideTaskTurn turn)
    {
        ArgumentNullException.ThrowIfNull(turn);

        return Count == 0
            ? throw new InvalidOperationException("A list of no turn has no last turn to write over.")
            : new SideTaskTurnList(_blocks, Count, turn);
    }

    /// <inheritdoc/>
    public IEnumerator<SideTaskTurn> GetEnumerator()
    {
        for (var index = 0; index < Count; index++)
        {
            yield return this[index];
        }
    }

    /// <inheritdoc/>
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>
    /// The blocks the turns before a value's last are kept in, shared by every value made over them: block <c>b</c> holds
    /// <c>2^(b + 4)</c> turns, from the place <c>2^(b + 4) - 16</c> on, so a place's block is found by its bits.
    /// </summary>
    private sealed class Blocks
    {
        /// <summary>Each block, made as a turn is first put in it: one for each power of two a place of an <see cref="int"/> reaches.</summary>
        private readonly SideTaskTurn[]?[] _each = new SideTaskTurn[]?[32 - FirstShift];

        /// <summary>How many turns were put, the first places: the place the next is put in, claimed by the value whose last it is.</summary>
        public int Filled;

        /// <summary>The turn at <paramref name="index"/>, one put already.</summary>
        public SideTaskTurn At(int index)
        {
            var (block, offset) = Place(index);
            return _each[block]![offset];
        }

        /// <summary>Puts <paramref name="turn"/> at <paramref name="index"/>, past every turn a value before reads: a step.</summary>
        public void Put(int index, SideTaskTurn turn)
        {
            Work.Step();

            var (block, offset) = Place(index);
            (_each[block] ??= new SideTaskTurn[1 << (block + FirstShift)])[offset] = turn;
        }

        /// <summary>Blocks of their own holding the first <paramref name="count"/> turns of these, claimed up to them: a step each.</summary>
        public Blocks Copied(int count)
        {
            var copy = new Blocks { Filled = count + 1 };

            for (var index = 0; index < count; index++)
            {
                copy.Put(index, At(index));
            }

            return copy;
        }

        /// <summary>The block <paramref name="index"/> is in, and its place there.</summary>
        private static (int Block, int Offset) Place(int index)
        {
            var shifted = (uint)index + (1u << FirstShift);
            var power = BitOperations.Log2(shifted);

            return (power - FirstShift, (int)(shifted - (1u << power)));
        }
    }
}
