using DssHarness.Core.FileSystem;

namespace DssHarness.Tests;

/// <summary>
/// A reason a tool gave writes the paths of the tree it was made in; what is said of it to an agent of another tree, and what a
/// key holds of it, names each from the tree's root, so no place of one tree's own is told and two trees that hold the same
/// files say and key it alike (<see cref="PathsInText"/>).
/// </summary>
public sealed class PathsInTextTests
{
    private static readonly string Root = Path.GetFullPath(Path.Combine(TestHost.TemporaryRoot, "paths-in-text", "main"));

    private static readonly string Place = Path.Combine(Root, ".kept", "csharp");

    private static readonly char S = Path.DirectorySeparatorChar;

    /// <summary>The root itself, before a quote or at the text's end, is said as <c>.</c>. Red where the root alone is left as it is written.</summary>
    [Fact]
    public void TheRootAlone_IsSaidAsADot()
    {
        Assert.Equal("the tree '.' holds it", Said($"the tree '{Root}' holds it"));
        Assert.Equal("it stands at .", Said($"it stands at {Root}"));
    }

    /// <summary>
    /// The root written with its separator and no name after it is the root: said as <c>.</c>, never as nothing. Red where the
    /// path below it is said whatever it holds, which leaves an empty name.
    /// </summary>
    [Fact]
    public void TheRootWithASeparatorAndNoNameAfterIt_IsSaidAsADot()
    {
        Assert.Equal("the project '.' it references", Said($"the project '{Root}{S}' it references"));
    }

    /// <summary>
    /// A path ends at a space: two paths of one reason, one after the other, are each said from the root, and what stands
    /// between them is kept. Red where a path runs on through a space, which takes the second path into the first.
    /// </summary>
    [Fact]
    public void TwoPathsOfOneReason_AreEachSaidFromTheRoot()
    {
        Assert.Equal("a.cs and b/c.cs", Said($"{Root}{S}a.cs and {Root}{S}b{S}c.cs"));
    }

    /// <summary>
    /// A build tool's error line writes its file after a colon and a space, and its project in brackets at its end: each is
    /// said from the root. Red where a path that follows a space or an opening bracket is taken as the end of a longer name and
    /// left with the main checkout's place in it.
    /// </summary>
    [Fact]
    public void ABuildToolsErrorLine_SaysItsFileAndItsProjectFromTheRoot()
    {
        Assert.Equal(
            "the build tool reads no properties of it: Lib/Lib.csproj(1,1): error MSB4025: The project file could not be loaded. [App/App.csproj]",
            Said($"the build tool reads no properties of it: {Root}{S}Lib{S}Lib.csproj(1,1): error MSB4025: The project file could not be loaded. [{Root}{S}App{S}App.csproj]"));
    }

    /// <summary>
    /// What a key holds of a build tool's error line names its file and its project by where they stand in the tree, as the
    /// saying does, so two trees whose builds said the same of the same files key it alike. Red where a path after a space or an
    /// opening bracket is not named, which keys each tree's reason apart and binds every project of a view again.
    /// </summary>
    [Fact]
    public void AKeyOfABuildToolsErrorLine_NamesItsFileAndItsProject()
    {
        Assert.Equal(
            $"reads no properties of it: @{S}Lib{S}Lib.csproj(1,1): error MSB4025: it could not be loaded. [@{S}App{S}App.csproj]",
            PathsInText.Named($"reads no properties of it: {Root}{S}Lib{S}Lib.csproj(1,1): error MSB4025: it could not be loaded. [{Root}{S}App{S}App.csproj]", Root, StringComparer.Ordinal, "@"));
    }

    /// <summary>
    /// A path below the place the resolver keeps of the tree, which stands below the main checkout's root, is said by its name
    /// alone, and the place itself by its own: never as a path into that place, which another tree does not hold. Red where the
    /// place is not looked for first, and the path is said from the root into the main checkout's place.
    /// </summary>
    [Fact]
    public void APathInTheResolversPlace_IsSaidByItsNameAlone()
    {
        Assert.Equal("its source 'App.g.cs' is not there", Said($"its source '{Place}{S}intermediate{S}App{S}obj{S}App.g.cs' is not there"));
        Assert.Equal("kept in 'csharp'", Said($"kept in '{Place}'"));
    }

    /// <summary>
    /// A path whose names run on into the root written again, with no space between, ends where the root is written again, and
    /// that path is said from the root too. Red where a path is read to the first character that ends a name: on Linux and
    /// macOS the second root is said as a path below the first, and on Windows the scan stops at its drive's colon, past where
    /// the second begins, which is then never said.
    /// </summary>
    [Fact]
    public void APathThatRunsIntoTheRootWrittenAgain_EndsThere()
    {
        Assert.Equal("a/b", Said($"{Root}{S}a{S}{Root}{S}b"));
    }

    /// <summary>A longer name that begins as the root does is no path of it, and is left as it is written. Red where the root is matched inside a longer name.</summary>
    [Fact]
    public void ALongerNameThatBeginsAsTheRootDoes_IsLeftAsItIs()
    {
        var other = $"{Root}2{S}x.cs";

        Assert.Equal($"it reads '{other}'", Said($"it reads '{other}'"));
    }

    /// <summary>
    /// A folder beside the root whose name is the root's, a space and more - a copy a file manager made, an old one kept - is no
    /// path of the root: the saying and the key leave it as it is written. Red where a space ends the root's own name, which
    /// says a file outside the tree as one at its root and keys it so in the main checkout alone.
    /// </summary>
    [Fact]
    public void ALongerNameThatGoesOnFromTheRootWithASpace_IsLeftAsItIs()
    {
        var other = $"it reads '{Root} Old{S}x.dll'";

        Assert.Equal(other, Said(other));
        Assert.Equal(other, PathsInText.Named(other, Root, StringComparer.Ordinal, "@"));
    }

    /// <summary>
    /// A path a quote opens is taken whole up to the quote that closes it, a folder whose name holds a space among it: one below
    /// the resolver's place is said by its name alone, one below the root from it as the graph names the tree's files. Red where
    /// a path a quote opens ends at a space, which says a folder's name as the file's and leaves a separator of this system.
    /// </summary>
    [Fact]
    public void APathAQuoteOpens_IsTakenWholeToTheQuoteThatClosesIt()
    {
        Assert.Equal("its source 'x.g.cs' is not there", Said($"its source '{Place}{S}intermediate{S}My App{S}obj{S}x.g.cs' is not there"));
        Assert.Equal("it reads 'My Folder/a.cs'", Said($"it reads '{Root}{S}My Folder{S}a.cs'"));
    }

    /// <summary>
    /// A double quote opens a path as a single one does, and only the quote that opened it closes it: a folder whose name holds
    /// a space, or an apostrophe, is taken whole. Red where a path a double quote opens ends at a space, or where any quote
    /// ends one a quote opens, which leaves a separator of this system in what is said.
    /// </summary>
    [Fact]
    public void APathADoubleQuoteOpens_IsTakenWholeToTheQuoteThatClosesIt_AnApostropheAmongIt()
    {
        Assert.Equal("The command \"My Tools/gen.exe\" exited", Said($"The command \"{Root}{S}My Tools{S}gen.exe\" exited"));
        Assert.Equal("it reads \"Bob's Files/a.cs\"", Said($"it reads \"{Root}{S}Bob's Files{S}a.cs\""));
    }

    /// <summary>
    /// The root written at a line's end is the root, whatever the next line says: the saying and the key name it. Red where a
    /// line's end is taken as a space a longer name may go on with, which leaves the main checkout's place in both.
    /// </summary>
    [Fact]
    public void TheRootAtALinesEnd_IsTheRoot()
    {
        Assert.Equal("it stands at .\nmore", Said($"it stands at {Root}\nmore"));
        Assert.Equal("it stands at @\nmore", PathsInText.Named($"it stands at {Root}\nmore", Root, StringComparer.Ordinal, "@"));
    }

    /// <summary>
    /// A path written after an opening round bracket is said from the root, as one after a square one is. Red where a path may
    /// not begin after a round bracket, which leaves the main checkout's place in the text.
    /// </summary>
    [Fact]
    public void APathAfterAnOpeningRoundBracket_IsSaidFromTheRoot()
    {
        Assert.Equal("it failed (Lib/Lib.cs)", Said($"it failed ({Root}{S}Lib{S}Lib.cs)"));
    }

    /// <summary>
    /// A path in the resolver's place written with a separator at its end is said by the name of the folder it names, never as
    /// nothing. Red where the separators at its end are kept, which leaves no name after the last.
    /// </summary>
    [Fact]
    public void AFolderInTheResolversPlaceWithASeparatorAtItsEnd_IsSaidByItsName()
    {
        Assert.Equal("kept in 'obj'", Said($"kept in '{Place}{S}intermediate{S}App{S}obj{S}'"));
    }

    /// <summary>
    /// A reason that writes many paths is said in work linear in its text: a step each place the root is found and each
    /// character of a path named from it. Red where a path, or the search for the next, is read again from its start.
    /// </summary>
    [Fact]
    public void AReasonOfManyPaths_IsSaidInWorkLinearInItsText()
        => LinearWork.Holds(
            size =>
            {
                var text = string.Join(" ", Enumerable.Range(0, size).Select(each => $"{Root}{S}d{each}{S}f.cs"));
                var said = string.Join(" ", Enumerable.Range(0, size).Select(each => $"d{each}/f.cs"));

                return () => Assert.Equal(said, Said(text));
            },
            100,
            "a reason's paths said from the root");

    /// <summary><paramref name="text"/> as every tree says it.</summary>
    private static string Said(string text) => PathsInText.FromRoot(text, Root, Place, StringComparer.Ordinal);
}
