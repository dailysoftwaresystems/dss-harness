using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.FileSystem;

/// <summary>Where paths lead. What is at each place on the way is asked once, whether something is there or not.</summary>
/// <param name="fileSystem">Looks at what is there.</param>
/// <remarks>
/// What cannot be looked at is as what is not there, as nothing goes on through it either. A link the walk could not see
/// past (<see cref="UntoldPathException"/>) is never read as spelt: it is raised, and the build that asked refuses the
/// run naming the place, since two spellings of one file it could not match would hide a change.
/// A name of Windows's own that stands for a longer one, as a makefile names a directory that has a space in its name,
/// is the longer one.
/// </remarks>
internal sealed class RealPaths(IFileSystem fileSystem)
{
    private readonly Dictionary<string, (PathKind Kind, string Real)> _known = new(StringComparer.Ordinal);

    /// <summary>Where <paramref name="path"/> is, with each link on the way to it followed, and not what it is itself.</summary>
    /// <param name="path">A whole path.</param>
    public string PlaceOf(string path)
    {
        if (Path.GetDirectoryName(path) is not { } directory)
        {
            return path;
        }

        var place = Path.Combine(Of(directory), Path.GetFileName(path));

        return IsShort(place) && At(place) is (not PathKind.Link, var named) ? named : place;
    }

    /// <summary>
    /// Where <paramref name="path"/> leads, each link followed as far as something is there, and as it is spelt from there on:
    /// from its root as this system reads it (<see cref="PlatformPaths.Root"/>), and as it is spelt where its text cannot
    /// place that root, as nothing is looked at there.
    /// </summary>
    /// <param name="path">A whole path.</param>
    public string Of(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (PlatformPaths.Root(path) is not { } at)
        {
            return path;
        }

        var names = path[at.Length..].Split(PathContainment.Separators, StringSplitOptions.RemoveEmptyEntries);

        for (var next = 0; next < names.Length; next++)
        {
            var (kind, real) = At(Path.Combine(at, names[next]));

            if (kind is not (PathKind.Directory or PathKind.Link))
            {
                return Path.Combine([real, .. names[(next + 1)..]]);
            }

            at = real;
        }

        return at;
    }

    /// <summary>What is at <paramref name="step"/>, which no link is on the way to, and where that leads, by its own name.</summary>
    private (PathKind Kind, string Real) At(string step)
    {
        if (_known.TryGetValue(step, out var known))
        {
            return known;
        }

        PathKind kind;

        try
        {
            kind = fileSystem.KindOf(step);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            kind = PathKind.None;
        }

        // As it is, until it is known: what a link leads to has none on the way, but can be by another name.
        _known[step] = known = (kind, step);

        try
        {
            if (kind == PathKind.Link)
            {
                known.Real = Of(fileSystem.ResolveLinks(step));
            }
            else if (kind != PathKind.None && IsShort(step))
            {
                known.Real = Path.Combine(Path.GetDirectoryName(step) ?? step, Path.GetFileName(fileSystem.FinalPathAt(step)));
            }
        }
        catch (UntoldPathException)
        {
            // Never kept as spelt: asked again, it is raised again.
            _known.Remove(step);
            throw;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return known;
        }

        return _known[step] = known;
    }

    /// <summary>Whether what <paramref name="path"/> ends with can stand for a longer name.</summary>
    private static bool IsShort(string path) => Path.GetFileName(path).Contains('~', StringComparison.Ordinal);
}
