using DssHarness.Core.Application;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// The directory a command acts on, resolved once before its body runs: the one it was asked for, or the current one
/// where it was asked for none, absolute and there - or the problem with it, in the line every command refuses by.
/// </summary>
public sealed class CommandDirectoryTests : IDisposable
{
    private readonly TempDirectory _current = new();
    private readonly PhysicalFileSystem _fileSystem = new(FilePermissionsFactory.Create());

    /// <summary>
    /// A current directory the system cannot read - a shell standing in a directory since removed - leaves a command given
    /// no whole --directory nowhere to stand: it is refused, saying so and what to give, in the code of a file failure the
    /// harness met (16) its one owner gives (<see cref="KnownCauses.UnplacedInOtherWords"/>), never a usage error made by hand
    /// nor a defect of the tool.
    /// </summary>
    [Fact]
    public void ACurrentDirectoryThatCannotBeRead_IsRefused_SayingWhatToGive()
    {
        var unread = CommandDirectory.Resolve(null, () => throw new FileNotFoundException("gone."), new PhysicalFileSystem(FilePermissionsFactory.Create()));
        var relative = CommandDirectory.Resolve("sub", () => throw new FileNotFoundException("gone."), new PhysicalFileSystem(FilePermissionsFactory.Create()));
        var said = new DirectoryUnresolved("the current directory cannot be read (gone); give a whole path with --directory.", HarnessExit.FileFailed);

        Assert.Equal(((string?)null, said), (unread.Directory, unread.Problem));
        Assert.Equal(((string?)null, said), (relative.Directory, relative.Problem));
    }

    /// <summary>
    /// What resolving a directory answers is one of the two, never both and never neither, by construction: made by its two
    /// factories alone, each taking the one it answers, so no reader of a problem finds none.
    /// </summary>
    [Fact]
    public void AResolvedDirectory_IsTheDirectoryOrTheProblem_NeverBothNorNeither()
    {
        var problem = new DirectoryUnresolved("no.", HarnessExit.UsageError);

        Assert.Equal(
            (true, "/tree", (DirectoryUnresolved?)null, false, (string?)null, problem),
            (ResolvedDirectory.Of("/tree").Holds, ResolvedDirectory.Of("/tree").Directory, ResolvedDirectory.Of("/tree").Problem,
                ResolvedDirectory.Unresolved(problem).Holds, ResolvedDirectory.Unresolved(problem).Directory, ResolvedDirectory.Unresolved(problem).Problem));
        Assert.Empty(typeof(ResolvedDirectory).GetConstructors());
        Assert.Throws<ArgumentNullException>(() => ResolvedDirectory.Unresolved(null!));
        Assert.Throws<ArgumentNullException>(() => ResolvedDirectory.Of(null!));
    }

    /// <summary>A directory asked for relative is answered absolute, against the current one.</summary>
    [Fact]
    public void ADirectoryAskedForRelative_IsAnsweredAbsolute_AgainstTheCurrentOne()
    {
        var answer = CommandDirectory.Resolve(".", () => _current.Path, _fileSystem);

        Assert.True(answer.Holds);
        Assert.Equal(Path.GetFullPath(_current.Path), answer.Directory);
        Assert.Null(answer.Problem);
    }

    /// <summary>Where no directory is asked for, the current one is acted on.</summary>
    [Fact]
    public void WhereNoDirectoryIsAskedFor_TheCurrentOneIsActedOn()
    {
        var answer = CommandDirectory.Resolve(null, () => _current.Path, _fileSystem);

        Assert.True(answer.Holds);
        Assert.Equal(Path.GetFullPath(_current.Path), answer.Directory);
    }

    /// <summary>
    /// A directory that is not there is refused by the line every command refuses by, naming the directory absolute -
    /// not the fragment that was typed, which would send a reader looking for a directory that is spelled two ways.
    /// </summary>
    [Fact]
    public void ADirectoryThatIsNotThere_IsRefused_NamingItAbsolute()
    {
        var answer = CommandDirectory.Resolve("not-there", () => _current.Path, _fileSystem);

        Assert.False(answer.Holds);
        Assert.Null(answer.Directory);
        Assert.Equal(new DirectoryUnresolved($"Directory '{Path.GetFullPath(Path.Combine(_current.Path, "not-there"))}' does not exist.", HarnessExit.UsageError), answer.Problem);
    }

    /// <summary>
    /// A directory that could not be looked at - under a parent this user may not search - may be there: never said not to
    /// exist, which sends the person to make it, but answered in the code of what kept it, a file failure the harness met
    /// (16), naming it absolute; README and the architecture say so.
    /// </summary>
    [Fact]
    public void ADirectoryThatCouldNotBeLookedAt_EndsInTheCodeOfAFileFailure_NeverSaidNotToExist()
    {
        var hidden = Path.GetFullPath(Path.Combine(_current.Path, "hidden"));

        var answer = CommandDirectory.Resolve("hidden", () => _current.Path, new UnlookedAt(_fileSystem, hidden));

        Assert.False(answer.Holds);
        Assert.Equal(new DirectoryUnresolved($"Directory '{hidden}' could not be looked at: {UnlookedAt.Why}.", HarnessExit.FileFailed), answer.Problem);
        Assert.Equal(HarnessExit.UsageError, CommandDirectory.Resolve("not-there", () => _current.Path, _fileSystem).Problem!.Code);
        Assert.Contains(
            "a `--directory` that is not there is a usage error (10), and one that could not be looked at - under a parent this user may not search - ends 16, never said not to exist;",
            Prose.Document("README.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            Prose.Words(
                "one that is not there is a usage error (`10`), and one that could not be looked at - under a parent this user may "
                + "not search - ends in the code of what kept it (`16`, `CommandDirectory.Resolve` through `KnownCauses.Unwalked`), "
                + "never said not to exist;"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A path that cannot be used at all - text the platform cannot express - says so, naming what was asked for and the
    /// reason, so the reader is not sent after a missing directory that was never spelled: the command line's to put right,
    /// a usage error (10) its one owner gives (<see cref="KnownCauses.Unwalked(Exception, int, Func{string, string})"/>).
    /// </summary>
    [Fact]
    public void APathThatCannotBeUsed_SaysSo_NamingWhatWasAskedFor()
    {
        var refused = Assert.ThrowsAny<ArgumentException>(() => Path.GetFullPath("not\0a\0directory", _current.Path));

        var answer = CommandDirectory.Resolve("not\0a\0directory", () => _current.Path, _fileSystem);

        Assert.False(answer.Holds);
        Assert.Null(answer.Directory);
        Assert.Equal(new DirectoryUnresolved($"'not\0a\0directory' is not a usable directory path: {ReportText.Sentence(refused.Message)}", HarnessExit.UsageError), answer.Problem);
    }

    /// <summary>
    /// A directory whose way holds a link that cannot be told past a place - one into a directory this user may not search -
    /// is answered as a problem in the code its one owner gives such a place, refused (13) naming it
    /// (<see cref="KnownCauses.Meaning"/>), so the command stops as for any other problem with what it was asked: never raised
    /// past the answer, which would end the command before what it was asked to write on every exit was held.
    /// </summary>
    [Fact]
    public void ADirectoryWhoseWayCannotBeToldPastAPlace_IsAProblemInThePlacesCode()
    {
        var linked = Path.GetFullPath(Path.Combine(_current.Path, "linked"));
        var place = new UntoldPathException(linked, _current.Path, "is a directory this process may not look in");

        var answer = CommandDirectory.Resolve("linked", () => _current.Path, new LinkUntoldAt(_fileSystem, linked, place));

        Assert.False(answer.Holds);
        Assert.Equal(new DirectoryUnresolved(KnownCauses.Meaning(place).Message, HarnessExit.Refused), answer.Problem);
        Assert.Contains(
            "one whose way holds a link that cannot be told past a place is refused (13) naming it, and a current directory that cannot be read - a shell standing in a directory since removed - ends 16, "
            + "each stopping the command as any problem with its directory does, the zip `--output-logs` asks for written; it is read only for a path relative to it",
            Prose.Document("README.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            Prose.Words(
                "one whose way holds a link that cannot be told past a place is refused naming it (`13`, `KnownCauses.Meaning`), and a "
                + "current directory that cannot be read - a shell standing in a directory since removed - ends `16` "
                + "(`KnownCauses.UnplacedInOtherWords`), read only for a path relative to it, by its one owner for `--directory` and `--output-logs` alike "
                + $"(`CurrentDirectory.Read`): each is the directory's problem with its words and code as one (`{nameof(DirectoryUnresolved)}`), "
                + "so the command stops as for any other, the zip `--output-logs` asks for held first and written."),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A directory asked for blank names none, and is refused naming what was asked for - never made whole against the
    /// current directory, which would act on a tree nobody asked for.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void ADirectoryAskedForBlank_IsRefused_NeverTakenForTheCurrentOne(string blank)
    {
        var answer = CommandDirectory.Resolve(blank, () => _current.Path, _fileSystem);

        Assert.False(answer.Holds);
        Assert.Null(answer.Directory);
        Assert.Equal(new DirectoryUnresolved($"'{blank}' is not a usable directory path: it names no directory.", HarnessExit.UsageError), answer.Problem);
    }

    /// <summary>
    /// A directory asked for whole is resolved without the current directory being read at all: a shell standing in a
    /// directory since removed, whose current directory Linux and macOS cannot read, still runs a command given another.
    /// </summary>
    [Fact]
    public void ADirectoryAskedForWhole_IsResolved_WithoutTheCurrentDirectoryBeingRead()
    {
        var read = 0;

        var answer = CommandDirectory.Resolve(
            _current.Path,
            () =>
            {
                read++;
                throw new FileNotFoundException("the directory this process stands in was removed");
            },
            _fileSystem);

        Assert.Equal(ResolvedDirectory.Of(Path.GetFullPath(_current.Path)), answer);
        Assert.Equal(0, read);
    }

    /// <inheritdoc/>
    public void Dispose() => _current.Dispose();
}
