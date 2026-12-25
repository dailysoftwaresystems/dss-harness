using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;

namespace DssHarness.Core.Hosts;

/// <summary>
/// The one recorder of how a held run's keeper ended it, in the run's journal (<see cref="HostRunJournal.RecordEnd"/>): an
/// abandonment (<see cref="Abandon"/>) or the keeper's defect (<see cref="Crash(string)"/>), each judged by what the keeper
/// itself knows of its run - whether the run's completion line was written (<see cref="Reported"/>), and what this recorder
/// recorded before - never by reading the journal back, so a stream or a record that cannot be read as the end is recorded
/// never decides it. A defect recorded stands: the first a keeper records is its run's end, and a later one - or an
/// abandonment - is never written over it. A keeper of its run makes one (<see cref="HostHeldRuns.Recorder"/>), and a
/// keeper that ends before it took its run up records through one of its own (<see cref="HostKeeperStart"/>).
/// </summary>
/// <param name="journal">The journal of this host's held runs.</param>
/// <param name="nonce">The run's nonce, as the keeper was asked for it.</param>
public sealed class HostRunRecorder(HostRunJournal journal, string nonce)
{
    private readonly HostRunJournal _journal = journal ?? throw new ArgumentNullException(nameof(journal));
    private readonly string _nonce = nonce ?? throw new ArgumentNullException(nameof(nonce));

    /// <summary>Holds what the keeper knows of its run, and each record made by it, against each other: a defect told on any thread.</summary>
    private readonly Lock _gate = new();

    // Under _gate: whether the run's completion line was written; whether an abandonment, or a defect, was recorded.
    private bool _reported;
    private bool _abandoned;
    private bool _crashed;

    /// <summary>
    /// Whether <paramref name="raised"/> is recorded as the keeper's defect, by the one rule of it: a keeper's failure is its
    /// defect exactly where the one reader of an end reads it as one over everything raised together
    /// (<see cref="KnownCauses.MeaningAmong"/>), which is exactly where it means a defect's code (70) - a defect, or a failure
    /// of the keeper's own raised in that code, a request it cannot read among them (<see cref="KnownCauses.Meaning"/>), which
    /// among whatever is raised beside it, a place too, is read as one. A part of the keeper's end, as it is met - the
    /// serving's failure before its way out runs, the way out's before the end is made of the two - is recorded then where it
    /// is one; so the first a keeper records stands, and the end whole records nothing over it (<see cref="Crash(string)"/>) -
    /// but where none stands, a defect's record refused as it was met, the end whole, what the keeper's serving and its way
    /// out come to (<see cref="HostAgentService.KeepAsync"/>), is recorded by the same rule, once the way out is done, as the
    /// keeper ends in it: a defect raised as it came in its own words.
    /// A stop, a file failure of its journal or its streams, a place: each records nothing as the keeper's defect. Met serving
    /// the run, it ends the keeper in its own code, and no defect is recorded: a run that answered and recorded no stop is read
    /// by its completion line; a stopped one, and any other, is found gone and started again, as one whose journal could not
    /// take its keeper up is; met on the way out, it leaves the run's end as its completion line, or what ended its
    /// serving, says it (<see cref="KnownCauses.MetOnTheWayOut"/>) - but a stop whose record its journal refuses, which
    /// <see cref="Abandon"/> records as the keeper's defect in that record's place, where the journal takes that, so the run
    /// is never started again.
    /// </summary>
    /// <param name="raised">What the keeper's serving raised, or its way out met, as it is met; or the keeper's end whole.</param>
    public static bool RecordsAsItsDefect(Exception raised)
        => KnownCauses.MeaningAmong(raised).Defect;

    /// <summary>
    /// The run's own completion line was written to its journal, flushed (<see cref="HostAgentService"/>): a defect recorded
    /// from now on leaves that report standing as the run's result, read before the defect is said after it
    /// (<see cref="HostRunEnd.AfterItsReport"/>) - unless an abandonment was recorded, whose run's report answers nobody.
    /// </summary>
    public void Reported()
    {
        lock (_gate)
        {
            _reported = true;
        }
    }

    /// <summary>
    /// Records that the run was stopped with nobody to read its end - nobody came back for it, or this host stopped its keeper:
    /// what it reports answers nobody, and a later agent answers it gone. A defect recorded already stands, and the stop
    /// records nothing over it. Where the record fails - the journal cannot take it, or a defect is met making it - the stop
    /// is never read as the run's result: the keeper's defect is recorded in its place, told with the record's failure, where
    /// the journal can take that (<see cref="Crash(Exception, string)"/>), and the failure is raised - a place met as that
    /// defect is recorded raised beside it, never in its place, so the stop's line still says the record's failure: on its
    /// run's own path the keeper ends in the code they come to - 16 for a file failure alone, 13 where a place is met by
    /// either record and no defect, 70 where a defect was met, a place beside it too - and any other as a defect (70) only by its last resort, where it is stopped before that path ends
    /// (<see cref="IHostAgentLastResort"/>); either way it never writes the stop's completion line.
    /// </summary>
    /// <exception cref="IOException">The journal could not take the record.</exception>
    /// <exception cref="UnauthorizedAccessException">The journal could not take the record.</exception>
    /// <exception cref="UntoldPathException">Where the journal leads cannot be told past a place, which is named.</exception>
    /// <exception cref="HarnessException">
    /// The journal could not take the record, nor the defect in its place, past a place the walk cannot see past: the record's
    /// failure raised with the place beside it (<see cref="KnownCauses.BesideFailure"/>).
    /// </exception>
    /// <exception cref="AggregateException">
    /// The defect recorded in the stop's place met a defect, or a defect was met making the record and its own record met a
    /// place: the two raised together, read as the defect they are (<see cref="KnownCauses.BesideFailure"/>).
    /// </exception>
    /// <exception cref="Exception">
    /// A defect met making the record, raised as it came where its own record held; where that record failed too, the two
    /// raised together (<see cref="AggregateException"/>, above).
    /// </exception>
    public void Abandon()
    {
        lock (_gate)
        {
            if (_crashed)
            {
                return;
            }

            try
            {
                _journal.RecordEnd(_nonce, HostRunEnd.Abandonment);
                _abandoned = true;
            }
            catch (Exception ex)
            {
                // Whatever failed the stop's record - the journal refusing it, a place, a defect met making it - leaves the
                // stop no result of the run's: the keeper's defect stands in its place, told with that failure.
                RecordedBeside(ex, ex.ToString());
                throw;
            }
        }
    }

    /// <summary>
    /// Records that the keeper failed as a defect, and what it said, whole: its first record of one, which stands - a later
    /// defect, met on its way out or on another thread, is raised or ends the process as it comes, never written over it -
    /// with whether its run had reported by then and no abandonment was recorded (<see cref="Reported"/>), so a report that
    /// stood before the defect is read as the run's result, the defect said after it, never dropped with it. Nothing is
    /// recorded for what names no run's journal, nor where no journal of the run is kept, which the record never begins
    /// (<see cref="HostRunJournal.RecordEnd"/>); and nothing where the journal refuses the record - nothing is recorded of
    /// the defect: a run that answered and recorded no stop is read by its completion line; a stopped one, and any other, is
    /// found gone and started again - nor is a defect taken for recorded, so a later one is.
    /// </summary>
    /// <param name="what">What the defect said: its first line as a line says it, the rest kept with it.</param>
    /// <exception cref="UntoldPathException">Where the journal leads cannot be told past a place, which is named.</exception>
    public void Crash(string what)
    {
        ArgumentNullException.ThrowIfNull(what);

        lock (_gate)
        {
            Recorded(what);
        }
    }

    /// <summary>
    /// Records <paramref name="defect"/> as the keeper's defect, whole (<see cref="Crash(string)"/>), for its caller to raise as
    /// it came once recorded: a defect the keeper's serving met, or its way out however the serving ended, or the keeper's
    /// end whole where that means a defect's code (<see cref="HostAgentService.KeepAsync"/>,
    /// <see cref="RecordsAsItsDefect"/>) - but where a defect stands recorded already, which stands. Where the record meets a place the walk cannot see past, or a
    /// defect of its own, the defect is raised here with that beside it (<see cref="KnownCauses.BesideFailure"/>) - never
    /// what the record met in its place, which would end the keeper 13 with its defect neither recorded nor raised, or
    /// lose it behind the second.
    /// </summary>
    /// <param name="defect">What the keeper met, as it was raised.</param>
    public void Crash(Exception defect)
    {
        ArgumentNullException.ThrowIfNull(defect);

        Crash(defect, defect.ToString());
    }

    /// <summary>
    /// Records <paramref name="what"/> as the keeper's defect, whole (<see cref="Crash(string)"/>), for <paramref name="ended"/>,
    /// what its caller raises - or ends in - once it is recorded: the keeper's defect as it was raised
    /// (<see cref="Crash(Exception)"/>), or the exit code a keeper ended in before it took its run up, in what it said of it
    /// (<see cref="HostKeeperStart"/>). Where the record meets a place the walk cannot see past, or a defect, <paramref name="ended"/> is
    /// raised here with that beside it (<see cref="KnownCauses.BesideFailure"/>), so the one reader of an end keeps
    /// its words, and its code where a place beside it leaves it standing (<see cref="KnownCauses.MeaningAmong"/>) - never
    /// what the record met in its place, which would end the keeper 13 with what ended it neither recorded nor raised, or
    /// lose it behind a defect of the record's.
    /// </summary>
    /// <param name="ended">What ended the keeper, as its caller raises it.</param>
    /// <param name="what">What is recorded of it: its first line as a line says it, the rest kept with it.</param>
    public void Crash(Exception ended, string what)
    {
        ArgumentNullException.ThrowIfNull(ended);
        ArgumentNullException.ThrowIfNull(what);

        lock (_gate)
        {
            RecordedBeside(ended, what);
        }
    }

    /// <summary>
    /// Records <paramref name="what"/> as the keeper's defect, under <see cref="_gate"/> (<see cref="Recorded"/>), raising
    /// <paramref name="ended"/> with whatever the record meets beside it - a place, a defect - never that alone in its place:
    /// the one rule of what a failure met as an end is recorded comes to, for a defect raised
    /// (<see cref="Crash(Exception, string)"/>) and a stop whose record failed (<see cref="Abandon"/>) alike, so neither the
    /// end nor what its record met is lost behind the other. A file failure of the record raises nothing: nothing is
    /// recorded, as <see cref="Crash(string)"/> says.
    /// </summary>
    private void RecordedBeside(Exception ended, string what)
    {
        try
        {
            Recorded(what);
        }
        catch (Exception met)
        {
            // What the record met beyond a file failure, which it takes - a place, a defect - raised beside the end it was
            // recording, the two read together by the one reader of an end.
            throw KnownCauses.BesideFailure(ended, met);
        }
    }

    /// <summary>
    /// Records <paramref name="what"/> as the keeper's defect, under <see cref="_gate"/>, as <see cref="Crash(string)"/> says:
    /// the one place a defect is recorded, and nothing recorded for what names no run's journal.
    /// </summary>
    private void Recorded(string what)
    {
        if (_crashed || !HostRunJournal.IsNonce(_nonce))
        {
            return;
        }

        try
        {
            _journal.RecordEnd(_nonce, HostRunEnd.Crashed(what, afterItsReport: _reported && !_abandoned));
            _crashed = true;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // The journal refused the record - the disk full, its directory read-only: nothing is recorded, see Crash.
        }
    }
}
