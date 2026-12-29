using System.Text.RegularExpressions;
using DssHarness.Core.Output;
using DssHarness.Core.Text;

namespace DssHarness.Core.Execution;

/// <summary>
/// One wait of a leg before its work goes on, told as it stands (<see cref="Say"/>) until it is disposed, which is its end. Of
/// several legs every line is every reader's. Of a run's one leg (<see cref="LegLedger.OneLeg"/>) the lines are for one who
/// watches, and a program that reads the output is told once a wait has stood for <see cref="Long"/> what is waited for and
/// who holds it, whatever of it changed until then, and after that at most once in as long, only where that is another: a caller that ends the command at a limit of its own then reads why
/// nothing had come yet.
/// </summary>
public sealed class ToldWait : IDisposable
{
    /// <summary>How long a wait stands before a program that reads the output is told of it.</summary>
    internal static readonly TimeSpan Long = TimeSpan.FromMinutes(1);

    /// <summary>What a line of a wait says of how long it has lasted, and the measures that move while it lasts: no other thing waited for.</summary>
    private static readonly Regex Moving = LinearRegex.Compile(@"\bstill |, after [^,]+ of the [^ ]+ it may wait|\bwaits for |\bhas waited [^ ]+ for |\d+(?:\.\d+)? ?(?:%|[KMGT]i?B)");

    private readonly Lock _gate = new();
    private readonly IHarnessOutput _output;
    private readonly string _command;
    private readonly string _leg;
    private readonly bool _alone;
    private readonly TimeProvider _clock;
    private ITimer? _timer;
    private string? _told;
    private string _line = string.Empty;
    private bool _ended;

    internal ToldWait(IHarnessOutput output, string command, string leg, bool alone, TimeProvider clock)
        => (_output, _command, _leg, _alone, _clock) = (output, command, leg, alone, clock);

    /// <summary>Tells where the wait stands.</summary>
    /// <param name="line">What is waited for, and who holds it where it is held.</param>
    public void Say(string line)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(line);

        _output.Publish(new LegProgressed(_command, _leg, line, WatchedOnly: _alone));

        if (!_alone)
        {
            return;
        }

        lock (_gate)
        {
            _line = line;

            // Counted from the wait's first word and never begun again: one whose words change more often would never be told.
            if (!_ended)
            {
                _timer ??= _clock.CreateTimer(_ => Lasts(), null, Long, Long);
            }
        }
    }

    /// <summary>Tells what was done, or came, while it waits, which is no wait and never stands as what is waited for.</summary>
    /// <param name="line">What was done.</param>
    public void Did(string line)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(line);

        _output.Publish(new LegProgressed(_command, _leg, line, WatchedOnly: _alone));
    }

    /// <summary>The wait has ended: nothing more is told of it.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            _ended = true;
            _timer?.Dispose();
            _timer = null;
        }
    }

    private void Lasts()
    {
        lock (_gate)
        {
            // Told under the gate, so no line of a wait comes after what the leg says once it has ended.
            var waitedFor = Moving.Replace(_line, string.Empty);

            if (!_ended && waitedFor != _told)
            {
                _told = waitedFor;
                _output.Publish(new LegWaitsLong(_command, _leg, _line));
            }
        }
    }
}

/// <summary>A run's one leg has waited for a while for one thing: told to a program that reads the output, for one who watches was told as it began.</summary>
/// <param name="Command">The command the run reports under.</param>
/// <param name="Leg">The leg.</param>
/// <param name="Message">What it waits for, and who holds it where it is held.</param>
public sealed record LegWaitsLong(string Command, string Leg, string Message) : RunEvent
{
    /// <inheritdoc/>
    public override IEnumerable<TextForm> TextForms() => [new(LineKind.Info, Command, $"{Leg}: {Message}", UnwatchedOnly: true)];
}
