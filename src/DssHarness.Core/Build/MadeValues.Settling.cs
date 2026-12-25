namespace DssHarness.Core.Build;

/// <content>The one propagation the values settle in: what each name gains handed to each step that has gone through it.</content>
internal sealed partial class MadeValues
{
    /// <content>
    /// The propagation (<see cref="Settle"/>): each step a queue worked through whole in turn, again while any has more; each
    /// name gone through kept as it gains values (<see cref="NameLog"/>), and each that has gone through it told of each it gains
    /// in its own step - so a value, wherever from, is gone through once by each, and nothing is settled again.
    /// </content>
    internal sealed partial class Settled
    {
        /// <summary>The steps of the settling, in the order each is worked through whole (<see cref="Drain"/>).</summary>
        private enum Step
        {
            /// <summary>What is given to the names others' values are (<see cref="Name"/>).</summary>
            Named,

            /// <summary>Which of those any name's can be (<see cref="Close"/>).</summary>
            Closing,

            /// <summary>What the names that begin as another's value does are given (<see cref="Begin"/>).</summary>
            Begun,

            /// <summary>What is read by the names others' values are (<see cref="ReadThrough"/>).</summary>
            Read,

            /// <summary>Which variables that name files a command runs can name one (<see cref="Naming"/>), and the places those let go of (<see cref="Run"/>).</summary>
            Running,
        }

        /// <summary>Of each step, what is left to do in it (<see cref="Then"/>).</summary>
        private readonly Queue<Action>[] _steps = [new(), new(), new(), new(), new()];

        /// <summary>The names gone through while the values settle, each as it stands and who is told of what it gains (<see cref="Gaining"/>).</summary>
        private readonly Dictionary<string, NameLog> _logs;

        /// <summary>Of each name what names alike are given together, the names gone through that begin, or end, as it says (<see cref="Ends"/>).</summary>
        private readonly Dictionary<string, List<NameLog>> _endsOf;

        /// <summary>Of each name of what places that hold a name for themselves give it that is not given yet, that name gone through (<see cref="Held"/>).</summary>
        private readonly Dictionary<string, (NameLog Log, string Name)> _heldOf;

        /// <summary>Of what any name, or what reaches any, is given, while nothing is, the names gone through it would be given to (<see cref="OfAny"/>).</summary>
        private readonly Dictionary<string, List<NameLog>> _anyOf;

        /// <summary>Of each name given nothing yet, what waits for it to be given something (<see cref="WhenGives"/>).</summary>
        private readonly Dictionary<string, Once> _gives;

        /// <summary>Of each place not let go of yet, what goes on past it once it is (<see cref="Edge"/>).</summary>
        private readonly Dictionary<string, List<Action>> _letGo;

        /// <summary>Whether the values are settling: a name gone through is kept then, and told of what it gains (<see cref="Gaining"/>).</summary>
        private bool _live;

        /// <summary>The variables that name files a call includes, found as the values settle (<see cref="Run"/>); none where no call includes any.</summary>
        private Naming? _naming;

        /// <summary>
        /// Settles every value, in one propagation: each name whose values are names (<see cref="Name"/>), each that begins as
        /// another's value does (<see cref="Begin"/>), each read by such a name (<see cref="ReadThrough"/>), and which variables
        /// that name files a call includes can name one (<see cref="Naming"/>), each such file found letting go of the places read
        /// across its calls (<see cref="Run"/>) - whose values each step that has gone through them is then told of, as of every
        /// value a name gains, until none has more to do. The files' values are told what they gain meanwhile
        /// (<see cref="MadeValues._settling"/>), and what is watched of their ends let go of after.
        /// </summary>
        private void Settle()
        {
            _live = true;
            _of._settling = this;

            try
            {
                _named.UnionWith(_of._naming);
                _begun.UnionWith(_of._beginning);
                _read.UnionWith(_of._reading);

                foreach (var next in Work.Each(_of._naming))
                {
                    Then(Step.Named, () => Name(next));
                }

                foreach (var next in Work.Each(_of._beginning))
                {
                    Then(Step.Begun, () => Begin(next));
                }

                foreach (var by in Work.Each(_of._reading))
                {
                    Then(Step.Read, () => ReadThrough(by));
                }

                if (_of._running.Count > 0)
                {
                    Then(Step.Running, () => _naming = new(this, NamesAFile(name => name is not { Terms.Count: 0 }), Run));
                }

                Drain();
            }
            finally
            {
                _live = false;
                _of._settling = null;
                _of._heads.Unwatch();
                _of._tails.Unwatch();
            }
        }

        /// <summary>Has <paramref name="then"/> be done in <paramref name="step"/>, after what is left of it.</summary>
        private void Then(Step step, Action then) => _steps[(int)step].Enqueue(then);

        /// <summary>Works each step through whole, in turn, again while any has more to do.</summary>
        private void Drain()
        {
            for (var worked = true; worked;)
            {
                worked = false;

                foreach (var step in _steps)
                {
                    while (step.TryDequeue(out var then))
                    {
                        worked = true;
                        then();
                    }
                }
            }
        }

        /// <summary>
        /// Each value <paramref name="name"/> holds - what the files write for it (<see cref="Written"/>), where
        /// <paramref name="written"/>, else all it is given (<see cref="Of"/>) - as it stands; and, while the values settle, each it
        /// gains after, handed to <paramref name="then"/> in <paramref name="step"/>.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <param name="written">Whether only what the files write for it is asked.</param>
        /// <param name="step">The step what it gains is handed on in.</param>
        /// <param name="then">Handed each value it gains after.</param>
        private MadeValue[] Gaining(string name, bool written, Step step, Action<MadeValue> then)
        {
            if (!_live)
            {
                return [.. written ? Written(name) : Of(name)];
            }

            var log = LogOf(name);
            MadeValue[] now = [.. written ? log.Written : log.Of];

            (written ? log.WrittenTold : log.OfTold).Add((step, then));
            return now;
        }

        /// <summary>
        /// What <paramref name="name"/> holds as the values settle, made the first time it is gone through: what the files write
        /// for it and all it is given, taken from <see cref="Written"/> and <see cref="Of"/>, the one statement of each, with the
        /// name each value is the whole of as a key it holds - and where each of those can grow, what it is waited on by, each of
        /// which adds only what its clause gains: its ends, as each is added (<see cref="WatchEnds"/>); what places that hold it
        /// give, once that is given; what any name is given, once it is; whether it is given by others' values (<see cref="Linked(string)"/>).
        /// </summary>
        /// <param name="name">The name.</param>
        private NameLog LogOf(string name)
        {
            if (_logs.TryGetValue(name, out var log))
            {
                return log;
            }

            _logs[name] = log = new(this, Names);

            List<string> ends = [];

            WatchEnds(name, key =>
            {
                if (log.Made)
                {
                    EndFound(log, key);
                }
                else
                {
                    ends.Add(key);
                }
            });

            foreach (var value in Work.Each(Written(name)))
            {
                log.Written.Add(value);
                log.Of.Add(value);

                if (value.Text?.Only is { } key)
                {
                    log.WrittenKeys.Add(key);
                    log.OfKeys.Add(key);
                }
            }

            foreach (var value in Work.Each(GivenBesides(name)))
            {
                log.Of.Add(value);

                if (value.Text?.Only is { } key)
                {
                    log.OfKeys.Add(key);
                }
            }

            foreach (var key in Work.Each(ends))
            {
                (_endsOf.TryGetValue(key, out var logs) ? logs : _endsOf[key] = []).Add(log);
            }

            var held = _of.Key(Held, name);

            if (!_of.Defines(held))
            {
                _heldOf[held] = (log, name);
            }

            if (OfAny(name) is { } any && !Gives(any))
            {
                (_anyOf.TryGetValue(any, out var logs) ? logs : _anyOf[any] = []).Add(log);
            }

            if (Linked(name))
            {
                log.Linked.Hold();
            }

            log.Made = true;
            return log;
        }

        /// <summary>
        /// Has <paramref name="found"/> be told what the names that begin, or end, as <paramref name="name"/> does are given
        /// together (<see cref="Ends"/>), now and as each is added: through what that name is what reaches, where it is that.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <param name="found">Told each.</param>
        private void WatchEnds(string name, Action<string> found)
        {
            var reaching = 0;
            var root = name;

            while (Whose(root) is { } reached)
            {
                Work.Step();
                root = reached;
                reaching++;
            }

            if (!Nameable(root))
            {
                return;
            }

            _of._heads.Watch(root, Found, whole: null);
            _of._tails.Watch(root, Found, whole: null);

            if (!IsPlain(root))
            {
                Found(_of.AnyUnplain);
            }

            void Found(string key)
            {
                for (var at = 0; at < reaching; at++)
                {
                    key = _of.Reached(key);
                }

                found(key);
            }
        }

        /// <summary>Has <paramref name="log"/>'s name be found to begin, or end, as <paramref name="key"/>'s names do, after it was made.</summary>
        private void EndFound(NameLog log, string key)
        {
            (_endsOf.TryGetValue(key, out var logs) ? logs : _endsOf[key] = []).Add(log);

            if (Writes(key))
            {
                Give(log, key, written: true);
            }
            else if (_links.ContainsKey(key))
            {
                Give(log, key, written: false);
            }

            if (_links.ContainsKey(key))
            {
                log.Linked.Hold();
            }
        }

        /// <summary>Has <paramref name="log"/>'s name gain <paramref name="value"/>: of what the files write for it where <paramref name="written"/>, else only of what it is given.</summary>
        private void Gain(NameLog log, MadeValue value, bool written)
        {
            if (written)
            {
                log.Written.Add(value);
                Hand(log.WrittenTold, value);
            }

            log.Of.Add(value);
            Hand(log.OfTold, value);
        }

        /// <summary>Has <paramref name="log"/>'s name gain the value <paramref name="key"/>'s, a name of what is given to many, where it did not hold it yet.</summary>
        private void Give(NameLog log, string key, bool written)
        {
            var value = new MadeValue(MadeText.ValueOf(key));

            if (written && log.WrittenKeys.Add(key))
            {
                log.Written.Add(value);
                Hand(log.WrittenTold, value);
            }

            if (log.OfKeys.Add(key))
            {
                log.Of.Add(value);
                Hand(log.OfTold, value);
            }
        }

        /// <summary>Hands <paramref name="value"/> to each of <paramref name="told"/>, in its step.</summary>
        private void Hand(List<(Step Step, Action<MadeValue> Then)> told, MadeValue value)
        {
            foreach (var (step, then) in told)
            {
                Work.Step();
                Then(step, () => then(value));
            }
        }

        /// <summary>Has the files give <paramref name="name"/> a value while the values settle (<see cref="MadeValues.Give"/>): of what they write for it.</summary>
        /// <param name="name">The name.</param>
        /// <param name="value">The value.</param>
        internal void Gained(string name, MadeValue value)
        {
            if (_logs.TryGetValue(name, out var log))
            {
                Gain(log, value, written: true);
            }
        }

        /// <summary>
        /// Has the files define <paramref name="name"/> while the values settle (<see cref="MadeValues.Define"/>): what each name
        /// that begins, or ends, as it says is written for it, as is what places that hold a name give it, and it gives now; a
        /// name a variable's value can be is one a variable whose rest is made can be (<see cref="Naming"/>).
        /// </summary>
        /// <param name="name">The name.</param>
        internal void Defined(string name)
        {
            foreach (var log in Work.Each(_endsOf.GetValueOrDefault(name) ?? []))
            {
                Give(log, name, written: true);
            }

            if (_heldOf.Remove(name, out var held))
            {
                Gain(held.Log, new(MadeText.ValueOf(name), Tells: !Itself(held.Name)), written: true);
            }

            if (!_links.ContainsKey(name) && !Arriving(name).Any())
            {
                GivesNow(name);
            }

            if (Nameable(name))
            {
                _naming?.Started(name);
            }
        }

        /// <summary>Has <paramref name="key"/> name what names alike are given together while the values settle: one a variable whose rest is made can be (<see cref="Naming"/>).</summary>
        /// <param name="key">The name.</param>
        internal void Shared(string key) => _naming?.Shared(key);

        /// <summary>Has <paramref name="name"/> be given <paramref name="value"/> by others' values while they settle: of what it is given.</summary>
        private void LinkedTo(string name, MadeValue value)
        {
            if (_live && _logs.TryGetValue(name, out var log))
            {
                Gain(log, value, written: false);
            }
        }

        /// <summary>
        /// Has <paramref name="name"/> be given by others' values while they settle, where it was not before: it is given by
        /// them (<see cref="Linked(string)"/>), as is each name gone through that begins, or ends, as it says - and given it, where
        /// the files write none of it -, and it gives now; one a variable's value can be is one a variable whose rest is made can be.
        /// </summary>
        private void FirstLinked(string name)
        {
            if (!_live)
            {
                return;
            }

            if (_logs.TryGetValue(name, out var own))
            {
                own.Linked.Hold();
            }

            var writes = Writes(name);

            foreach (var log in Work.Each(_endsOf.GetValueOrDefault(name) ?? []))
            {
                if (!writes)
                {
                    Give(log, name, written: false);
                }

                log.Linked.Hold();
            }

            if (!writes)
            {
                GivesNow(name);
            }

            if (Nameable(name))
            {
                _naming?.Started(name);
            }
        }

        /// <summary>Has <paramref name="name"/> give something, where it gave nothing: each name gone through that any name's is given it, and what waits for it goes on.</summary>
        private void GivesNow(string name)
        {
            if (_anyOf.Remove(name, out var logs))
            {
                foreach (var log in Work.Each(logs))
                {
                    Give(log, name, written: false);
                }
            }

            if (_gives.Remove(name, out var once))
            {
                once.Hold();
            }
        }

        /// <summary>Does <paramref name="then"/> now where <paramref name="name"/> gives something (<see cref="Gives"/>), else in <paramref name="step"/> once it does.</summary>
        private void WhenGives(string name, Step step, Action then)
        {
            if (Gives(name))
            {
                then();
                return;
            }

            (_gives.TryGetValue(name, out var once) ? once : _gives[name] = new(this)).When(step, then);
        }

        /// <summary>
        /// Lets go of the place <paramref name="key"/> stands for, read across a call found to run a text of the tree's own
        /// (<see cref="Run"/>), where it was not yet: it is of what the variable it stands for can be too, which each that has gone
        /// through it is told, and what stood at it goes on past it (<see cref="Edge"/>).
        /// </summary>
        private void LetGo(string key)
        {
            if (!_released.Add(key))
            {
                return;
            }

            if (_logs.TryGetValue(key, out var log))
            {
                Gain(log, new(MadeText.ValueOf(_of._standing[key].Variable!)), written: true);
            }

            if (_letGo.Remove(key, out var waiting))
            {
                foreach (var then in Work.Each(waiting))
                {
                    Then(Step.Running, then);
                }
            }
        }

        /// <summary>
        /// Hands <paramref name="term"/> each term <paramref name="text"/> can begin, or end, with: its first, or last, and each
        /// next to a variable but one known never to be none where it stands (<see cref="Holds"/>) - and, while the values settle,
        /// those past such a one as it is let go of (<see cref="LetGo"/>).
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="tails">Whether what it ends with is asked; else what it begins with.</param>
        /// <param name="term">Handed each.</param>
        private void Edge(MadeText text, bool tails, Action<(string Literal, string? Property)> term) => EdgeFrom(text, tails, 0, term);

        /// <summary>As <see cref="Edge"/>, from the term at <paramref name="from"/> on.</summary>
        private void EdgeFrom(MadeText text, bool tails, int from, Action<(string Literal, string? Property)> term)
        {
            for (var at = from; at < text.Terms.Count; at++)
            {
                Work.Step();

                var next = text.Terms[tails ? ^(at + 1) : at];

                term(next);

                if (next.Property is not { } variable || _of._rooted.Contains(variable))
                {
                    return;
                }

                if (Holds(variable))
                {
                    if (_live)
                    {
                        var after = at + 1;

                        (_letGo.TryGetValue(variable, out var waiting) ? waiting : _letGo[variable] = []).Add(() => EdgeFrom(text, tails, after, term));
                    }

                    return;
                }
            }
        }

        /// <summary>A promise both of <paramref name="first"/> and <paramref name="second"/> keep, once both do.</summary>
        private Once Both(Once first, Once second)
        {
            var both = new Once(this);

            first.When(Step.Running, () => second.When(Step.Running, both.Hold));
            return both;
        }

        /// <summary>What a name gone through while the values settle holds (<see cref="LogOf"/>), as it gains more, and who is told of what it gains.</summary>
        /// <param name="settled">The settling.</param>
        /// <param name="names">How names are compared.</param>
        private sealed class NameLog(Settled settled, StringComparer names)
        {
            /// <summary>What the files write for it (<see cref="Settled.Written"/>).</summary>
            public List<MadeValue> Written { get; } = [];

            /// <summary>All it is given (<see cref="Settled.Of"/>).</summary>
            public List<MadeValue> Of { get; } = [];

            /// <summary>The names of what is given to many that what the files write for it holds.</summary>
            public HashSet<string> WrittenKeys { get; } = new(names);

            /// <summary>The names of what is given to many that all it is given holds.</summary>
            public HashSet<string> OfKeys { get; } = new(names);

            /// <summary>Who is told of each value the files write for it after, in which step.</summary>
            public List<(Step Step, Action<MadeValue> Then)> WrittenTold { get; } = [];

            /// <summary>Who is told of each value it is given after, in which step.</summary>
            public List<(Step Step, Action<MadeValue> Then)> OfTold { get; } = [];

            /// <summary>Kept once it is given by others' values (<see cref="Settled.Linked(string)"/>).</summary>
            public Once Linked { get; } = new(settled);

            /// <summary>Whether it is made: an end found after is one it gains.</summary>
            public bool Made { get; set; }
        }

        /// <summary>Something that comes true once and stays so, and what waits for it, each done in its step once it does.</summary>
        /// <param name="settled">The settling.</param>
        private sealed class Once(Settled settled)
        {
            /// <summary>What waits, in its step; none once it holds.</summary>
            private List<(Step Step, Action Then)>? _waiting = [];

            /// <summary>Does <paramref name="then"/> now where it holds, else in <paramref name="step"/> once it does.</summary>
            public void When(Step step, Action then)
            {
                if (_waiting is null)
                {
                    then();
                    return;
                }

                _waiting.Add((step, then));
            }

            /// <summary>Has it hold, where it did not: what waits is done, each in its step.</summary>
            public void Hold()
            {
                if (_waiting is not { } waiting)
                {
                    return;
                }

                _waiting = null;

                foreach (var (step, then) in waiting)
                {
                    Work.Step();
                    settled.Then(step, then);
                }
            }
        }

        /// <summary>
        /// Of each gone on to from those begun with, those that are what is sought, or go on to one that is, as each is found:
        /// each gone through once, however many go on to it, and each told of once it comes.
        /// </summary>
        /// <typeparam name="T">What is gone through.</typeparam>
        /// <param name="settled">The settling, whose last step each is opened in.</param>
        /// <param name="open">Opens one met: goes through what it holds, which finds it sought or has it go on to others.</param>
        /// <param name="came">Told each that is sought, or goes on to one that is.</param>
        private sealed class Reach<T>(Settled settled, Action<T> open, Action<T> came)
            where T : notnull
        {
            /// <summary>Of each met, those that go on to it.</summary>
            private readonly Dictionary<T, List<T>> _by = [];

            /// <summary>Those found sought themselves.</summary>
            private readonly HashSet<T> _sought = [];

            /// <summary>Those sought, or that go on to one that is.</summary>
            private readonly HashSet<T> _coming = [];

            /// <summary>Of each not coming yet, what waits for it to.</summary>
            private readonly Dictionary<T, Once> _waiting = [];

            /// <summary>Whether <paramref name="node"/> is sought, or goes on to one that is.</summary>
            public bool Has(T node) => _coming.Contains(node);

            /// <summary>Whether <paramref name="node"/> is found sought itself: what it holds after matters no more.</summary>
            public bool Sought(T node) => _sought.Contains(node);

            /// <summary>Meets <paramref name="node"/>: opened, the first time, in the last step.</summary>
            public void Meet(T node)
            {
                Work.Step();

                if (_by.TryAdd(node, []))
                {
                    settled.Then(Step.Running, () => open(node));
                }
            }

            /// <summary>Has <paramref name="from"/> go on to <paramref name="to"/>: it comes where that does, now or once it does.</summary>
            public void Goes(T from, T to)
            {
                Meet(to);
                _by[to].Add(from);

                if (_coming.Contains(to))
                {
                    Come(from);
                }
            }

            /// <summary>Has <paramref name="node"/> be found sought: it comes, and each that goes on to it.</summary>
            public void Found(T node)
            {
                if (_sought.Add(node))
                {
                    Come(node);
                }
            }

            /// <summary>Does <paramref name="then"/> now where <paramref name="node"/> comes, else in <paramref name="step"/> once it does.</summary>
            public void When(T node, Step step, Action then)
            {
                if (_coming.Contains(node))
                {
                    then();
                    return;
                }

                (_waiting.TryGetValue(node, out var once) ? once : _waiting[node] = new(settled)).When(step, then);
            }

            /// <summary>Has <paramref name="node"/> come, and each that goes on to it, each once.</summary>
            private void Come(T node)
            {
                if (!_coming.Add(node))
                {
                    return;
                }

                var coming = new Stack<T>([node]);

                while (coming.TryPop(out var next))
                {
                    came(next);

                    if (_waiting.Remove(next, out var once))
                    {
                        once.Hold();
                    }

                    foreach (var one in Work.Each(_by[next]))
                    {
                        if (_coming.Add(one))
                        {
                            coming.Push(one);
                        }
                    }
                }
            }
        }

        /// <summary>
        /// The variables that name files a command runs (<see cref="MadeValues.Runs"/>), each found as a value it can be given
        /// is found to name one a goes accepts - the one owner of which names each such variable can be: the one written whole;
        /// where its rest is made, each such a name can be that the files give a value or that is given by others', and what names
        /// alike are given together that begin, or end, as it can (<see cref="Started"/>, <see cref="Shared"/>); and whether a
        /// name made of others' values can be one of them, by how it begins and how it ends (<see cref="OneKind"/>), and, past the
        /// first variable, one of the variables their values are, or begin with, through each other (<see cref="Onward"/>). Each
        /// name gone through once, and told of each value it gains after (<see cref="Gaining"/>); one found stays so.
        /// </summary>
        private sealed class Naming
        {
            /// <summary>The settling.</summary>
            private readonly Settled _settled;

            /// <summary>Whether a value one gone through can be given is sought; has each it goes on to be gone on to.</summary>
            private readonly Goes _goes;

            /// <summary>Told each variable found; none where none is.</summary>
            private readonly Action<RunsFiles>? _found;

            /// <summary>The names gone through, from those of each variable.</summary>
            private readonly Reach<RunBy> _reach;

            /// <summary>The variables that name files a command runs.</summary>
            private readonly List<RunsFiles> _files;

            /// <summary>Of those, each whose rest is made.</summary>
            private readonly List<RunsFiles> _parts;

            /// <summary>Those of each kind of CMake's, with which made names can be one of them.</summary>
            private readonly List<OneKind> _kinds;

            /// <summary>Of each name a variable's is, those variables.</summary>
            private readonly Dictionary<RunBy, List<RunsFiles>> _startOf = [];

            /// <summary>Of each variable whose rest is made, the names it can be, so far.</summary>
            private readonly Dictionary<RunsFiles, HashSet<string>> _started = [];

            /// <summary>Of each made name, kept once it can be that of a variable (<see cref="Accepted"/>).</summary>
            private readonly Dictionary<string, Once> _accepted = new(StringComparer.Ordinal);

            /// <summary>Whether a made name can be one a value of those is of too; none till one is asked.</summary>
            private Onward? _onward;

            /// <summary>The variables found from the names gone through.</summary>
            /// <param name="settled">The settling.</param>
            /// <param name="goes">Whether a value one gone through can be given is sought; has each it goes on to be gone on to.</param>
            /// <param name="found">Told each variable found, as it is; none where none is.</param>
            public Naming(Settled settled, Goes goes, Action<RunsFiles>? found)
            {
                _settled = settled;
                _goes = goes;
                _found = found;
                _files = [.. settled._of._running.Select(run => run.Files).Distinct()];
                _parts = [.. _files.Where(file => file.After is not null)];
                _kinds = [.. _files.GroupBy(file => file.Kind, StringComparer.Ordinal).Select(kind => new OneKind(settled, [.. kind]))];
                _reach = new(settled, Open, Came);

                foreach (var file in Work.Each(_files))
                {
                    if (file.After is null)
                    {
                        Start(file, file.Name);
                    }
                }

                if (_parts.Count == 0)
                {
                    return;
                }

                foreach (var name in Work.Each(settled._of._values.Keys.Concat(settled._links.Keys).ToList()))
                {
                    Started(name);
                }

                foreach (var key in Work.Each(settled._of._shared.Keys.ToList()))
                {
                    Shared(key);
                }
            }

            /// <summary>Whether a value <paramref name="from"/> can be given, as <paramref name="text"/>, is sought; has each it goes on to be gone on to by <paramref name="on"/>.</summary>
            /// <param name="from">The name gone through.</param>
            /// <param name="text">What the value is made of; none where nothing tells it.</param>
            /// <param name="own">Whether it is still of what such a variable can be itself (<see cref="Values"/>).</param>
            /// <param name="on">Has a name be gone on to.</param>
            public delegate bool Goes(RunBy from, MadeText? text, bool own, Action<RunBy> on);

            /// <summary>The variables found.</summary>
            public HashSet<RunsFiles> Found { get; } = [];

            /// <summary>The variables that name files a command runs.</summary>
            public IReadOnlyList<RunsFiles> Files => _files;

            /// <summary>The names the variables are, so far.</summary>
            public IEnumerable<RunBy> Starts => _startOf.Keys;

            /// <summary>Has <paramref name="name"/>, given a value or by others' values, be one each variable whose rest is made can be, where it can.</summary>
            /// <param name="name">The name.</param>
            public void Started(string name)
            {
                if (!Nameable(name))
                {
                    return;
                }

                foreach (var file in Work.Each(_parts))
                {
                    if (file.CanBe(name))
                    {
                        Start(file, name);
                    }
                }
            }

            /// <summary>Has what names alike are given together, <paramref name="key"/>, be one each variable whose rest is made can be, where they can begin, or end, as one does.</summary>
            /// <param name="key">Its name.</param>
            public void Shared(string key)
            {
                if (_parts.Count == 0)
                {
                    return;
                }

                var alike = _settled._of._shared[key];

                foreach (var kind in Work.Each(_kinds))
                {
                    if (alike is { } end && !kind.Meets(end.End, end.Tails))
                    {
                        continue;
                    }

                    foreach (var file in Work.Each(kind.Parts))
                    {
                        Start(file, key);
                    }
                }
            }

            /// <summary>
            /// Of each made name, kept once it can be that of a variable: it can begin and end as those of one kind do
            /// (<see cref="OneKind"/>) - never begin as one of CMake's variables and end as another, as
            /// <c>CMAKE_PROJECT_lib${V}_FILE</c> begins as a project's include and ends as the toolchain's file, and is neither.
            /// </summary>
            /// <param name="made">The made name.</param>
            public Once Accepted(string made)
            {
                if (_accepted.TryGetValue(made, out var accepted))
                {
                    return accepted;
                }

                _accepted[made] = accepted = new(_settled);

                foreach (var kind in Work.Each(_kinds))
                {
                    kind.Can(made).When(Step.Running, accepted.Hold);
                }

                return accepted;
            }

            /// <summary>
            /// Hands <paramref name="take"/> each value <paramref name="from"/> can be given, now and as it gains more, and whether it is
            /// still of what such a variable can be itself: of what names alike are given together, what a made name is where that
            /// can be one alone - one a made name is, once <paramref name="accept"/> keeps it, where it says one must.
            /// </summary>
            /// <param name="from">The name.</param>
            /// <param name="accept">Of a made name and whether <paramref name="from"/> is a variable's own, what keeps it, once it can be one asked of; none where it can.</param>
            /// <param name="take">Handed each value's text and whether it is still own.</param>
            public void Values(RunBy from, Func<string, bool, Once?> accept, Action<MadeText?, bool> take)
            {
                foreach (var value in Work.Each(_settled.Gaining(from.Name, written: false, Step.Running, value => Value(from, value, accept, take))))
                {
                    Value(from, value, accept, take);
                }
            }

            /// <summary>Hands <paramref name="take"/> one value of <paramref name="from"/>'s (<see cref="Values"/>).</summary>
            private void Value(RunBy from, MadeValue value, Func<string, bool, Once?> accept, Action<MadeText?, bool> take)
            {
                var through = value.Text?.Only;

                if (through is null || !_settled._of._made.ContainsKey(through))
                {
                    take(value.Text, from.Own && through is not null && _settled._of._shared.ContainsKey(through));
                    return;
                }

                if (accept(through, from.Own) is { } once)
                {
                    once.When(Step.Running, () => take(value.Text, false));
                    return;
                }

                take(value.Text, false);
            }

            /// <summary>Has <paramref name="name"/> be one <paramref name="file"/> can be, once.</summary>
            private void Start(RunsFiles file, string name)
            {
                if (!(_started.TryGetValue(file, out var names) ? names : _started[file] = new(_settled.Names)).Add(name))
                {
                    return;
                }

                var node = new RunBy(name, Own: true);

                (_startOf.TryGetValue(node, out var files) ? files : _startOf[node] = []).Add(file);
                _reach.Meet(node);
                _onward?.Start(node);

                if (_reach.Has(node))
                {
                    Find(file);
                }
            }

            /// <summary>Goes through what <paramref name="from"/> can be given: a made name once it can be a variable's own, or, past the first, one a value of those is of.</summary>
            private void Open(RunBy from)
                => Values(from, (made, own) => own ? Accepted(made) : (_onward ??= new(this, _settled)).Accepted(made), (text, own) => Take(from, text, own));

            /// <summary>Whether a value <paramref name="from"/> can be given is sought, where it is not found so yet.</summary>
            private void Take(RunBy from, MadeText? text, bool own)
            {
                if (!_reach.Sought(from) && _goes(from, text, own, next => _reach.Goes(from, next)))
                {
                    _reach.Found(from);
                }
            }

            /// <summary>Has <paramref name="node"/> come: each variable it is a name of is found.</summary>
            private void Came(RunBy node)
            {
                foreach (var file in Work.Each(_startOf.GetValueOrDefault(node) ?? []))
                {
                    Find(file);
                }
            }

            /// <summary>Has <paramref name="file"/> be found, once.</summary>
            private void Find(RunsFiles file)
            {
                if (Found.Add(file))
                {
                    _found?.Invoke(file);
                }
            }
        }

        /// <summary>
        /// The variables of one kind that name files a command runs (<see cref="RunsFiles.Kind"/>), and which made names can be
        /// one of them: one that can begin as one does and end as one does (<see cref="Meeting"/>).
        /// </summary>
        private sealed class OneKind
        {
            /// <summary>The settling.</summary>
            private readonly Settled _settled;

            /// <summary>Whether a made name can begin as one of them does.</summary>
            private readonly Meeting _begins;

            /// <summary>Whether a made name can end as one of them does.</summary>
            private readonly Meeting _ends;

            /// <summary>The variables of one kind.</summary>
            /// <param name="settled">The settling.</param>
            /// <param name="files">The variables.</param>
            public OneKind(Settled settled, IReadOnlyList<RunsFiles> files)
            {
                _settled = settled;
                _begins = new(settled, files, tails: false, grows: false);
                _ends = new(settled, files, tails: true, grows: false);
                Parts = [.. files.Where(file => file.After is not null)];
            }

            /// <summary>Those of them whose rest is made.</summary>
            public IReadOnlyList<RunsFiles> Parts { get; }

            /// <summary>Whether what begins, or ends, with <paramref name="end"/> can be one of them.</summary>
            /// <param name="end">What names begin, or end, with.</param>
            /// <param name="tails">Whether they end with it.</param>
            public bool Meets(string end, bool tails) => (tails ? _ends : _begins).Meets(end);

            /// <summary>Of <paramref name="made"/>, a made name, kept once it can begin and end as one of them does.</summary>
            /// <param name="made">The made name.</param>
            public Once Can(string made) => _settled.Both(_begins.Can(made), _ends.Can(made));
        }

        /// <summary>
        /// Whether a made name can begin, or end, as one of some names does (<see cref="Can"/>): by its first, or last, term, and each
        /// next to a variable but one known never to be none where it stands (<see cref="Edge"/>),
        /// one that is a variable by each that variable can be, through each other - any where one is not told - and one written
        /// as far as both are told: one written whole goes on as what is written does, one whose rest is made as either does. Each
        /// asked of as a made name is, each variable gone through once and told of what it gains after.
        /// </summary>
        private sealed class Meeting
        {
            /// <summary>The settling.</summary>
            private readonly Settled _settled;

            /// <summary>Whether what names end with is asked; else what they begin with.</summary>
            private readonly bool _tails;

            /// <summary>Whether names are added after it is made (<see cref="Add"/>), so what meets none yet can meet one after.</summary>
            private readonly bool _grows;

            /// <summary>The names written whole.</summary>
            private readonly NameEnds _whole;

            /// <summary>Of the names whose rest is made, what each begins, or ends, with.</summary>
            private readonly NameEnds _part;

            /// <summary>The variables whose value can begin, or end, one.</summary>
            private readonly Reach<string> _by;

            /// <summary>Of each made name asked of, kept once it can.</summary>
            private readonly Dictionary<string, Once> _can = new(StringComparer.Ordinal);

            /// <summary>Whether made names can begin, or end, as <paramref name="those"/> do.</summary>
            /// <param name="settled">The settling.</param>
            /// <param name="those">The names.</param>
            /// <param name="tails">Whether what names end with is asked; else what they begin with.</param>
            /// <param name="grows">Whether names are added after (<see cref="Add"/>).</param>
            public Meeting(Settled settled, IEnumerable<RunsFiles> those, bool tails, bool grows)
            {
                _settled = settled;
                _tails = tails;
                _grows = grows;
                _whole = new(tails);
                _part = new(tails);

                foreach (var file in Work.Each(those))
                {
                    (file.After is null ? _whole : _part).Add(tails && file.After is { } after ? after : file.Name, file.Name);
                }

                _by = new(settled, Open, _ => { });
            }

            /// <summary>Adds a name written whole.</summary>
            /// <param name="name">The name.</param>
            public void Add(string name) => _whole.Add(name, name);

            /// <summary>Whether <paramref name="written"/> can begin, or end, one, as the names stand: as far as both are told.</summary>
            /// <param name="written">What is written.</param>
            public bool Meets(string written) => _whole.Begins(written) || _part.Begins(written) || _part.Ended(written);

            /// <summary>Of <paramref name="made"/>, a made name, kept once it can begin, or end, as one does.</summary>
            /// <param name="made">The made name.</param>
            public Once Can(string made)
            {
                if (_can.TryGetValue(made, out var can))
                {
                    return can;
                }

                _can[made] = can = new(_settled);

                _settled.Edge(_settled._of._made[made].Text, _tails, term =>
                {
                    if (term.Property is { } through)
                    {
                        _by.Meet(through);
                        _by.When(through, Step.Running, can.Hold);
                    }
                    else
                    {
                        Meets(term.Literal, can.Hold);
                    }
                });

                return can;
            }

            /// <summary>Does <paramref name="then"/> now where <paramref name="written"/> can begin, or end, one, else, where names are added after, once it can.</summary>
            private void Meets(string written, Action then)
            {
                if (Meets(written))
                {
                    then();
                }
                else if (_grows)
                {
                    _whole.Watch(written, ended: null, whole: () => _settled.Then(Step.Running, then));
                }
            }

            /// <summary>Goes through what a variable can be given, where its value can begin, or end, one: a path from a root ends one alone.</summary>
            private void Open(string name)
            {
                if (!_tails && _settled._of._rooted.Contains(name))
                {
                    return;
                }

                if (_settled.Beyond(name))
                {
                    _by.Found(name);
                    return;
                }

                foreach (var value in Work.Each(_settled.Gaining(name, written: false, Step.Running, value => Value(name, value))))
                {
                    Value(name, value);
                }
            }

            /// <summary>Whether a value of <paramref name="name"/>'s can begin, or end, one, where it is not found so yet: one nothing tells can.</summary>
            private void Value(string name, MadeValue value)
            {
                if (_by.Sought(name))
                {
                    return;
                }

                if (value.Text is null)
                {
                    _by.Found(name);
                    return;
                }

                _settled.Edge(value.Text, _tails, term =>
                {
                    if (term.Property is { } through)
                    {
                        _by.Goes(name, through);
                    }
                    else
                    {
                        Meets(term.Literal, () => _by.Found(name));
                    }
                });
            }
        }

        /// <summary>
        /// Whether a made name can be one a value of a variable that names a file a command runs is of too (<see cref="Naming"/>):
        /// one of those variables, or of the variables their values are, or begin with, through each other - gone through from
        /// them all, as each is found and told of what it gains after - by how it begins and how it ends (<see cref="Meeting"/>).
        /// </summary>
        private sealed class Onward
        {
            /// <summary>The variables, and what their values can be.</summary>
            private readonly Naming _naming;

            /// <summary>The settling.</summary>
            private readonly Settled _settled;

            /// <summary>The names gone through, as what each is what reaches where it is that.</summary>
            private readonly HashSet<string> _asked;

            /// <summary>Whether a made name can begin as one of the variables, or one gone through, does.</summary>
            private readonly Meeting _begun;

            /// <summary>Whether a made name can end so.</summary>
            private readonly Meeting _ended;

            /// <summary>The names gone through.</summary>
            private readonly Reach<RunBy> _walk;

            /// <summary>Of each made name asked of, kept once it can be one.</summary>
            private readonly Dictionary<string, Once> _accepted = new(StringComparer.Ordinal);

            /// <summary>Goes through the names the values of <paramref name="naming"/>'s variables are, or begin with, from theirs.</summary>
            /// <param name="naming">The variables.</param>
            /// <param name="settled">The settling.</param>
            public Onward(Naming naming, Settled settled)
            {
                _naming = naming;
                _settled = settled;
                _asked = new(settled.Names);
                _begun = new(settled, naming.Files, tails: false, grows: true);
                _ended = new(settled, naming.Files, tails: true, grows: true);
                _walk = new(settled, Open, _ => { });

                foreach (var start in Work.Each(naming.Starts))
                {
                    _walk.Meet(start);
                }
            }

            /// <summary>Has a name a variable can be be gone through.</summary>
            /// <param name="node">The name.</param>
            public void Start(RunBy node) => _walk.Meet(node);

            /// <summary>Of <paramref name="made"/>, a made name, kept once it can begin and end as one does.</summary>
            /// <param name="made">The made name.</param>
            public Once Accepted(string made)
                => _accepted.TryGetValue(made, out var accepted) ? accepted : _accepted[made] = _settled.Both(_begun.Can(made), _ended.Can(made));

            /// <summary>Has <paramref name="from"/> be gone through: asked of, and each variable a value of it begins with gone on to, but one the files do not say all of.</summary>
            private void Open(RunBy from)
            {
                var name = _settled.Whose(from.Name) ?? from.Name;

                if (_asked.Add(name) && Nameable(name))
                {
                    _begun.Add(name);
                    _ended.Add(name);
                }

                _naming.Values(from, (made, own) => own ? _naming.Accepted(made) : null, (text, own) =>
                {
                    if (text?.Terms is [{ Property: { } next }, ..] && !_settled.Beyond(next))
                    {
                        _walk.Meet(new(next, own));
                    }
                });
            }
        }
    }
}
