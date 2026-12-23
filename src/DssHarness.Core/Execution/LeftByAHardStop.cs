namespace DssHarness.Core.Execution;

/// <summary>
/// What the command under way may leave up where its process is ended where it stands - by the hard stop, an interrupted
/// command's second interrupt - and how each is taken down: asked of whoever has it up (<see cref="Told"/>) as the process
/// is ended, and said by the one who ends it (<see cref="CommandInterrupts"/>), since nothing else of the command says or
/// takes down anything from then on.
/// </summary>
public sealed class LeftByAHardStop : IDisposable
{
    private static readonly AsyncLocal<LeftByAHardStop?> OfTheCommand = new();

    private readonly LeftByAHardStop? _before;
    private readonly Lock _gate = new();
    private readonly LinkedList<Func<IEnumerable<string>>> _told = new();

    /// <summary>Makes this what the command under way tells, from here on until it is disposed, which puts back the one before.</summary>
    public LeftByAHardStop()
    {
        _before = OfTheCommand.Value;
        OfTheCommand.Value = this;
    }

    /// <summary>Each thing the command may leave up were its process ended now, as a clause, with how it is taken down.</summary>
    public IReadOnlyList<string> Lines
    {
        get
        {
            lock (_gate)
            {
                return [.. _told.SelectMany(left => left())];
            }
        }
    }

    /// <summary>
    /// Has the command under way tell what <paramref name="left"/> answers, asked only as its process is ended, until the
    /// answer is disposed; nothing is told outside a command whose process an interrupt ends so.
    /// </summary>
    /// <param name="left">
    /// Each thing that may be left up just then, as <see cref="Lines"/> gives it. Asked from the thread that ends the
    /// process, while what it reads may change: it waits for nothing and raises nothing.
    /// </param>
    public static IDisposable Told(Func<IEnumerable<string>> left)
    {
        ArgumentNullException.ThrowIfNull(left);
        return new Telling(OfTheCommand.Value, left);
    }

    /// <inheritdoc />
    public void Dispose() => OfTheCommand.Value = _before;

    /// <summary>One thing told, until it is disposed.</summary>
    private sealed class Telling : IDisposable
    {
        private readonly LeftByAHardStop? _command;
        private readonly LinkedListNode<Func<IEnumerable<string>>> _left;

        public Telling(LeftByAHardStop? command, Func<IEnumerable<string>> left)
        {
            _command = command;
            _left = new(left);

            if (command is not null)
            {
                lock (command._gate)
                {
                    command._told.AddLast(_left);
                }
            }
        }

        public void Dispose()
        {
            if (_command is not null)
            {
                lock (_command._gate)
                {
                    _left.List?.Remove(_left);
                }
            }
        }
    }
}
