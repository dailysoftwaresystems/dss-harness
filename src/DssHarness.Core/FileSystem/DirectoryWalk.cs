using System.Collections;
using System.IO.Enumeration;

namespace DssHarness.Core.FileSystem;

/// <summary>
/// The entries of a directory, or of all it holds, listed as the runtime lists them, passing over a directory beneath it that
/// is being deleted: Windows refuses to open one, in words no option of the runtime passes over, where every other system says
/// it is not there. One that stands and is refused is refused as before.
/// </summary>
/// <remarks>Its root is opened as this is made, so what refuses the root is met there; each walk after the first opens it again.</remarks>
/// <typeparam name="T">What each entry is read into.</typeparam>
internal sealed class DirectoryWalk<T> : IEnumerable<T>
{
    private readonly Func<Walking> _open;
    private Walking? _first;

    /// <summary>Opens the walk of <paramref name="root"/>.</summary>
    /// <param name="root">The directory.</param>
    /// <param name="include">Whether an entry is given.</param>
    /// <param name="transform">What an entry is read into.</param>
    /// <param name="recurse">Whether a directory met is walked too.</param>
    /// <param name="options">How it is listed.</param>
    public DirectoryWalk(
        string root,
        FileSystemEnumerable<T>.FindPredicate include,
        FileSystemEnumerable<T>.FindTransform transform,
        FileSystemEnumerable<T>.FindPredicate recurse,
        EnumerationOptions options)
    {
        _open = () => new Walking(root, include, transform, recurse, options);
        _first = _open();
    }

    /// <inheritdoc/>
    public IEnumerator<T> GetEnumerator() => Interlocked.Exchange(ref _first, null) ?? _open();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    private sealed class Walking(
        string root,
        FileSystemEnumerable<T>.FindPredicate include,
        FileSystemEnumerable<T>.FindTransform transform,
        FileSystemEnumerable<T>.FindPredicate recurse,
        EnumerationOptions options) : FileSystemEnumerator<T>(root, options)
    {
        /// <summary>
        /// The directory being opened: the one met last, from when it is said to be walked until it is asked whether it is given,
        /// which Windows' walk asks right after it opened it, or was refused it. No other failure is weighed by it.
        /// </summary>
        private string? _met;

        protected override bool ShouldIncludeEntry(ref FileSystemEntry entry)
        {
            _met = null;

            return include(ref entry);
        }

        protected override T TransformEntry(ref FileSystemEntry entry) => transform(ref entry);

        protected override bool ShouldRecurseIntoEntry(ref FileSystemEntry entry)
        {
            if (!recurse(ref entry))
            {
                return false;
            }

            _met = entry.ToFullPath();
            return true;
        }

        protected override bool ContinueOnError(int error) => _met is { } met && FileHolds.BeingDeleted(met);
    }
}
