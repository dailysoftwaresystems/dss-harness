using System.Collections;

namespace DssHarness.Core.Codebase;

/// <summary>
/// Names a runner lists a test by, in order: those of the groups around it, outermost first
/// (<see cref="ExtractTest.Groups"/>), the tags it carries (<see cref="ExtractTest.Tags"/>). Held as the names before the
/// last and the last, so what tests share is held once: groups nested any depth, and every test in them, cost what each
/// adds, and never each name once for each test under it. Each name made and each name walked to counts a step
/// (<see cref="Work.Step"/>), so what this costs is told by counted steps, never by a clock. Two are equal where their
/// names are.
/// </summary>
/// <typeparam name="T">A string: one that may be <see langword="null"/> where code may make a name.</typeparam>
internal sealed class CodeTestNames<T> : IReadOnlyList<T>, IEquatable<CodeTestNames<T>>
    where T : class?
{
    private CodeTestNames(CodeTestNames<T>? before, T name)
    {
        Before = before;
        Name = name;
        Count = (before?.Count ?? 0) + 1;
    }

    /// <summary>The names before the last; <see langword="null"/> where there are none.</summary>
    public CodeTestNames<T>? Before { get; }

    /// <summary>The last name.</summary>
    public T Name { get; }

    /// <inheritdoc/>
    public int Count { get; }

    /// <inheritdoc/>
    public T this[int index]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfNegative(index);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);

            var at = this;

            while (at.Count - 1 > index)
            {
                Work.Step();
                at = at.Before!;
            }

            return at.Name;
        }
    }

    /// <summary><paramref name="before"/> and then <paramref name="name"/>: a step of the work a reader does.</summary>
    /// <param name="before">The names before it; <see langword="null"/> where there are none.</param>
    /// <param name="name">The last name.</param>
    public static CodeTestNames<T> After(CodeTestNames<T>? before, T name)
    {
        Work.Step();
        return new(before, name);
    }

    /// <summary><paramref name="names"/>, held so - as they are, where they are already; <see langword="null"/> where there is none.</summary>
    /// <param name="names">The names.</param>
    public static CodeTestNames<T>? Of(IReadOnlyList<T>? names)
        => names as CodeTestNames<T> ?? names?.Aggregate((CodeTestNames<T>?)null, After);

    /// <summary>Each last name of <paramref name="lists"/>, with the names before it, and each before that in turn: each once however many of them begin with it, and after what is before it.</summary>
    /// <param name="lists">Names held so; one that is <see langword="null"/> is passed over.</param>
    public static IEnumerable<CodeTestNames<T>> Each(IEnumerable<IReadOnlyList<T>?> lists)
    {
        ArgumentNullException.ThrowIfNull(lists);

        return Met(lists);

        static IEnumerable<CodeTestNames<T>> Met(IEnumerable<IReadOnlyList<T>?> lists)
        {
            var met = new HashSet<CodeTestNames<T>>(ReferenceEqualityComparer.Instance);

            foreach (var whole in lists.OfType<CodeTestNames<T>>())
            {
                var later = new Stack<CodeTestNames<T>>();

                for (var names = whole; names is not null && met.Add(names); names = names.Before)
                {
                    Work.Step();
                    later.Push(names);
                }

                foreach (var names in later)
                {
                    yield return names;
                }
            }
        }
    }

    /// <inheritdoc/>
    public IEnumerator<T> GetEnumerator()
    {
        var names = new T[Count];

        for (var at = this; at is not null; at = at.Before)
        {
            Work.Step();
            names[at.Count - 1] = at.Name;
        }

        return ((IEnumerable<T>)names).GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <inheritdoc/>
    public bool Equals(CodeTestNames<T>? other)
    {
        if (other is null || Count != other.Count)
        {
            return false;
        }

        // What the two share is equal to itself, however far up it goes.
        for (CodeTestNames<T>? one = this, two = other; one is not null && !ReferenceEquals(one, two); (one, two) = (one.Before, two.Before))
        {
            Work.Step();

            if (!EqualityComparer<T>.Default.Equals(one.Name, two!.Name))
            {
                return false;
            }
        }

        return true;
    }

    /// <inheritdoc/>
    public override bool Equals(object? obj) => Equals(obj as CodeTestNames<T>);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Count, Name);
}
