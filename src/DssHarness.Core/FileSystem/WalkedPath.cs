using System.Runtime.CompilerServices;
using DssHarness.Core.Platform;

namespace DssHarness.Core.FileSystem;

/// <summary>
/// A path a walk makes a name at a time (<see cref="HeldLinkWalk"/>, <see cref="HeldDirectory"/>): the path one name above
/// it and that name, or - where it begins, at a root or at a path given or named whole - the start of a whole path's text;
/// so a step is one name more, a step up one name less, and nothing of the path before it is made again. Its text is made
/// once, where something asks for it (<see cref="Text"/>), from the nearest path above whose text is made, as
/// <see cref="Path.Join(string, string)"/> puts a name after a path - a step for each character made (<see cref="Work.Step"/>)
/// - so a walk that asks the text of what it ends at alone makes characters linear in the path, however deep. Two are
/// equal where they are one place as they were made (<see cref="Equals(WalkedPath)"/>), so a key made twice of one place is
/// one key, whoever made it.
/// </summary>
internal sealed class WalkedPath : IEquatable<WalkedPath>
{
    /// <summary>The whole path this one is the start of, where it began whole; null for a name after another.</summary>
    private readonly string? _source;

    /// <summary>The last name, for a name after another; null where this one began whole.</summary>
    private readonly string? _name;

    /// <summary>Its text, once made.</summary>
    private string? _text;

    /// <summary>The path above one that began whole, once asked for (<see cref="Parent"/>).</summary>
    private WalkedPath? _up;

    /// <summary>Whether <see cref="_up"/> was asked for.</summary>
    private bool _upAsked;

    /// <summary>What <see cref="_root"/> holds until it is asked.</summary>
    private const int RootUnasked = -1;

    /// <summary>What <see cref="_root"/> holds where the text of <see cref="_source"/> places no root.</summary>
    private const int RootUnplaced = -2;

    /// <summary>
    /// How long the root of <see cref="_source"/> is, as this system reads it (<see cref="PlatformPaths.Root"/>);
    /// <see cref="RootUnasked"/> until asked, <see cref="RootUnplaced"/> where its text places none.
    /// </summary>
    private int _root;

    /// <summary>Its hash, once made (<see cref="GetHashCode"/>).</summary>
    private int _hash;

    /// <summary>Whether <see cref="_hash"/> is made.</summary>
    private bool _hashed;

    private WalkedPath(WalkedPath? above, string? name, string? source, int length, int root)
    {
        Above = above;
        _name = name;
        _source = source;
        _root = root;
        Length = length;
        _text = source is not null && length == source.Length ? source : null;
        Top = above?.Top ?? this;
        Depth = above is null ? 0 : above.Depth + 1;
    }

    /// <summary>The path one name above this one; null where this one began whole.</summary>
    public WalkedPath? Above { get; }

    /// <summary>The last name; where this one began whole, its whole text.</summary>
    public string Name => _name ?? Text;

    /// <summary>How long its text is.</summary>
    public int Length { get; }

    /// <summary>The path its names are below: the one that began whole, this one itself where it did.</summary>
    public WalkedPath Top { get; }

    /// <summary>How many names it is below <see cref="Top"/>.</summary>
    public int Depth { get; }

    /// <summary>A path whose whole text is <paramref name="text"/>: where a walk begins, or a path the system named whole.</summary>
    /// <param name="text">The path.</param>
    public static WalkedPath Whole(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        return new WalkedPath(null, null, text, text.Length, RootUnasked);
    }

    /// <summary>
    /// The path <paramref name="name"/> below this one, as <see cref="Path.Join(string, string)"/> puts it: a separator
    /// between them where this one ends in none. Nothing of this one is made.
    /// </summary>
    /// <param name="name">One name, with no separator in it.</param>
    public WalkedPath Then(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);

        return new WalkedPath(this, name, null, Length + (EndsInSeparator ? 0 : 1) + name.Length, RootUnasked);
    }

    /// <summary>
    /// The path above this one, kept as it is spelt: one name up - where this one began whole, the start of its text before
    /// its last name and the separators before that, as the one reading of the place above a path reads it
    /// (<see cref="PlatformPaths.AboveEnd"/>) from the root this system reads (<see cref="PlatformPaths.Root"/>), so each
    /// step up reads that name alone, a step for each character read (<see cref="Work.Step"/>); null at a root, at a root
    /// with separators alone after it, where its text places no root, and above a path of one name with no root.
    /// </summary>
    public WalkedPath? Parent
    {
        get
        {
            if (Above is not null)
            {
                return Above;
            }

            if (_upAsked)
            {
                return _up;
            }

            var source = _source!;

            if (_root == RootUnasked)
            {
                _root = PlatformPaths.Root(source)?.Length ?? RootUnplaced;
            }

            var end = _root < 0 ? -1 : PlatformPaths.AboveEnd(source.AsSpan(0, Length), _root);

            // The characters read back: the last name and the separators before it, or those after the root.
            for (var each = end >= 0 ? end : _root >= 0 ? _root : Length; each < Length; each++)
            {
                Work.Step();
            }

            _upAsked = true;

            return _up = end > 0 ? new WalkedPath(null, null, source, end, _root) : null;
        }
    }

    /// <summary>
    /// The whole text, made once - where it is first asked for, from the nearest path above whose text is made, a step for
    /// each character made (<see cref="Work.Step"/>), those it takes from that one among them - and kept.
    /// </summary>
    public string Text
    {
        get
        {
            if (_text is { } made)
            {
                return made;
            }

            if (_source is { } source)
            {
                for (var each = 0; each < Length; each++)
                {
                    Work.Step();
                }

                return _text = source[..Length];
            }

            // The paths up to the nearest whose text is made, or that began whole.
            var way = new List<WalkedPath>();
            var from = this;

            for (; from._text is null && from._source is null; from = from.Above!)
            {
                way.Add(from);
            }

            var basis = from.Text;

            return _text = string.Create(Length, (Basis: basis, Way: way), static (into, made) =>
            {
                made.Basis.AsSpan().CopyTo(into);
                var at = made.Basis.Length;

                for (var each = made.Way.Count - 1; each >= 0; each--)
                {
                    var step = made.Way[each];

                    if (!step.Above!.EndsInSeparator)
                    {
                        into[at++] = Path.DirectorySeparatorChar;
                    }

                    step._name.AsSpan().CopyTo(into[at..]);
                    at += step._name!.Length;
                }

                for (var each = 0; each < into.Length; each++)
                {
                    Work.Step();
                }
            });
        }
    }

    /// <summary>Whether its text ends in a separator, as a root's may: a name never does.</summary>
    private bool EndsInSeparator => _source is { } source && Length > 0 && PathContainment.IsSeparator(source[Length - 1]);

    /// <summary>
    /// Whether <paramref name="other"/> is this place as it was made: the same name below the very same path above, or -
    /// where both began whole, or were read back from one that did - the same text; never by asking the path above it
    /// again, so a question of one is a name's worth, however deep.
    /// </summary>
    /// <param name="other">Another path.</param>
    public bool Equals(WalkedPath? other)
    {
        if (other is null)
        {
            return false;
        }

        if (ReferenceEquals(this, other))
        {
            return true;
        }

        // A name below a place: the same name below the very same path above.
        if (_name is not null)
        {
            return ReferenceEquals(Above, other.Above) && string.Equals(_name, other._name, StringComparison.Ordinal);
        }

        // A path begun whole, or read back from one that was: the same text.
        return other._name is null && Length == other.Length && _source.AsSpan(0, Length).SequenceEqual(other._source.AsSpan(0, other.Length));
    }

    /// <inheritdoc/>
    public override bool Equals(object? obj) => Equals(obj as WalkedPath);

    /// <summary>A hash of the place as <see cref="Equals(WalkedPath)"/> weighs it, made once.</summary>
    public override int GetHashCode()
    {
        if (!_hashed)
        {
            _hash = _name is not null
                ? HashCode.Combine(RuntimeHelpers.GetHashCode(Above), string.GetHashCode(_name, StringComparison.Ordinal))
                : string.GetHashCode(_source.AsSpan(0, Length), StringComparison.Ordinal);
            _hashed = true;
        }

        return _hash;
    }

    /// <summary>Whether <paramref name="left"/> and <paramref name="right"/> are one place as they were made (<see cref="Equals(WalkedPath)"/>).</summary>
    /// <param name="left">A path.</param>
    /// <param name="right">Another.</param>
    public static bool operator ==(WalkedPath? left, WalkedPath? right) => left is null ? right is null : left.Equals(right);

    /// <summary>Whether <paramref name="left"/> and <paramref name="right"/> are not one place as they were made.</summary>
    /// <param name="left">A path.</param>
    /// <param name="right">Another.</param>
    public static bool operator !=(WalkedPath? left, WalkedPath? right) => !(left == right);

    /// <inheritdoc/>
    public override string ToString() => Text;
}
