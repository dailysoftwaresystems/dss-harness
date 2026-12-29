using System.Runtime.Versioning;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;

namespace DssHarness.Core.Processes;

/// <summary>
/// What one program's container is granted to write by its path, looked at as the program is started: each writable root,
/// and each entry of a directory held read alone (<see cref="MxcProcessContainer.Files"/>). A grant is of the place its path
/// names, itself: an entry is granted only where it is itself a file or a directory, and a root only where no link stands
/// at it. Windows takes a grant by its path, so each is looked at again once the container is made.
/// </summary>
/// <remarks>
/// A directory's entries are told by one listing through the handle that holds it, each with what it is itself, and listed
/// through the same handle again: linear in the entries, and nothing is opened of any of them, so no program that moves,
/// removes or replaces one meanwhile is refused for the look.
/// </remarks>
/// <param name="roots">The writable roots.</param>
[SupportedOSPlatform("windows")]
internal sealed class ContainerGrants(IReadOnlyList<string> roots) : IDisposable
{
    private string? _untold;
    private readonly List<(HeldDirectory Held, string Directory, HashSet<string> Granted)> _held = [];

    /// <summary>
    /// The entries of <paramref name="directory"/> that are themselves a file or a directory, by their whole paths: a link of
    /// any kind, a folder a volume is mounted on among them, is none, nor is any entry of a directory a link stands at, or
    /// of one that cannot be listed. One of which it cannot be told whether a link stands there is what <see cref="Led"/> says.
    /// </summary>
    /// <param name="directory">The directory, whole.</param>
    public IEnumerable<string> Entries(string directory)
    {
        HeldDirectory? held = null;

        try
        {
            if (!Directory.Exists(directory) || LeadsAway(directory))
            {
                return [];
            }

            held = HeldDirectory.Hold(directory, directory, make: false);
            var granted = held.Entries().Where(entry => entry.Kind is PathKind.File or PathKind.Directory).Select(entry => entry.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            _held.Add((held, directory, granted));
            held = null;

            return [.. granted.Select(name => Path.Join(directory, name))];
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return [];
        }
        catch (UntoldPathException ex)
        {
            _untold ??= Untold(directory, ex);
            return [];
        }
        finally
        {
            held?.Dispose();
        }
    }

    /// <summary>
    /// The first root or granted entry a link stands at now, or of which that cannot be told, as a sentence says it; null
    /// where each is itself what was granted, or is gone.
    /// </summary>
    public string? Led()
    {
        if (_untold is { } untold)
        {
            return untold;
        }

        foreach (var root in roots)
        {
            try
            {
                if (LeadsAway(root))
                {
                    return IsLink(root);
                }
            }
            catch (Exception ex) when (KnownCauses.FileFailureOrUntoldPlace(ex))
            {
                return Untold(root, ex);
            }
        }

        foreach (var (held, directory, granted) in _held)
        {
            try
            {
                if (held.Entries().FirstOrDefault(entry => entry.Kind == PathKind.Link && granted.Contains(entry.Name)) is { } link)
                {
                    return IsLink(Path.Join(directory, link.Name));
                }
            }
            catch (Exception ex) when (KnownCauses.FileFailureOrUntoldPlace(ex))
            {
                return Untold(directory, ex);
            }
        }

        return null;

        static string IsLink(string place) => $"'{place}', which it writes, is a link, and what a link leads to is not its to write; put a file or a directory in its place";
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (var (held, _, _) in _held)
        {
            held.Dispose();
        }

        _held.Clear();
    }

    /// <summary>Why it cannot be told whether a link stands at <paramref name="place"/>, as a sentence says it.</summary>
    private static string Untold(string place, Exception why) => $"whether a link stands at '{place}', which it writes, cannot be told: {why.Message.TrimEnd('.')}";

    /// <summary>Whether a link stands at <paramref name="place"/> that leads elsewhere: a folder a volume is mounted on is told as a link, and is that place itself.</summary>
    private static bool LeadsAway(string place)
        => WindowsLinks.IsLink(place) && !PathContainment.AreSame(LinkPaths.Resolve(place), place, PathCase.Compared);
}
