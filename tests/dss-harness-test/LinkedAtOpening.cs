using DssHarness.Core.FileSystem;

namespace DssHarness.Tests;

/// <summary>
/// A file system that makes <paramref name="directory"/> a real link to <paramref name="target"/> - the directory moved
/// aside, to its name with <c>-was</c> after it - the <paramref name="at"/>-th time a file under it is opened to be
/// read, after its path was decided: a link put on a file's way once what came before read the file whole, as one an
/// agent still at work puts there between the weighing of a change and the writing of it.
/// </summary>
/// <param name="inner">The file system every other member passes through to.</param>
/// <param name="directory">The directory made a link, absolute.</param>
/// <param name="target">The directory the link leads to, absolute.</param>
/// <param name="at">Which open of a file under it makes the link, from 1.</param>
internal sealed class LinkedAtOpening(IFileSystem inner, string directory, string target, int at) : OpeningFileSystem(inner)
{
    private int _opens;

    /// <inheritdoc/>
    protected override void Opening(string path)
    {
        if (!Path.GetFullPath(path).StartsWith(directory + Path.DirectorySeparatorChar, StringComparison.Ordinal) || IsLink(directory))
        {
            return;
        }

        if (++_opens == at)
        {
            Directory.Move(directory, directory + "-was");
            TestLinks.DirectoryLink(directory, target);
        }
    }
}
