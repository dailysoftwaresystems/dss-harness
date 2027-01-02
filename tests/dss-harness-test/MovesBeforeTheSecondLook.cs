using DssHarness.Core.FileSystem;
using Microsoft.Win32.SafeHandles;

namespace DssHarness.Tests;

/// <summary>
/// The real file system, save that <paramref name="move"/> runs once, as the tree's root is listed again after its
/// files began to be hashed: as the second look begins, every hash taken. A tree is
/// read through held directories, so the look is seen by what lists one, never by a listing of a path.
/// </summary>
internal sealed class MovesBeforeTheSecondLook(IFileSystem inner, string root, Action move) : HeldThrough(inner, new Native(root, move))
{
    private sealed class Native(string root, Action move) : PassThroughNative
    {
        private bool _listed;
        private bool _hashing;
        private bool _moved;

        public override SafeFileHandle OpenFile(SafeFileHandle parent, string name, string path)
        {
            // Opened once the root was first listed: a file of the tree being hashed, never a setting read before the listing.
            _hashing |= _listed;
            return base.OpenFile(parent, name, path);
        }

        public override IReadOnlyList<HeldName> Entries(SafeFileHandle directory, string path)
        {
            var atRoot = string.Equals(PathOf(path), PathOf(root), StringComparison.OrdinalIgnoreCase);

            if (_hashing && !_moved && atRoot)
            {
                _moved = true;
                move();
            }

            _listed |= atRoot;

            return base.Entries(directory, path);
        }

        private static string PathOf(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }
}
