using System.Globalization;
using System.Text;
using DssHarness.Core.Build;
using DssHarness.Core.FileSystem;

namespace DssHarness.Tests;

/// <summary>
/// What the response files MSBuild reads unasked give a build: each case is as MSBuild's own source reads them, and
/// <see cref="DotnetTestEndToEndTests"/> builds with one.
/// </summary>
public sealed class MSBuildResponseFilesTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly IFileSystem _fileSystem = new HarnessFactory().FileSystem;

    /// <summary>
    /// The nearest Directory.Build.rsp from what is built up is read, and no farther one, with the MSBuild.rsp beside what
    /// is built and no other; where there is neither, nothing is given. A directory that is built is where its project is.
    /// </summary>
    [Fact]
    public void TheNearestAbove_AndTheOneBeside_AreRead()
    {
        var built = _temp.WriteFile(Path.Combine("src", "app", "App.csproj"));

        Assert.Empty(Given(built));

        _temp.WriteFile("Directory.Build.rsp", "told:far");
        _temp.WriteFile("MSBuild.rsp", "told:elsewhere");
        _temp.WriteFile(Path.Combine("src", "MSBuild.rsp"), "told:above");

        Assert.Equal([("its Directory.Build.rsp", "told:far\n")], Pairs(built));

        _temp.WriteFile(Path.Combine("src", "Directory.Build.rsp"), "told:near");
        _temp.WriteFile(Path.Combine("src", "app", "MSBuild.rsp"), "told:beside");

        (string, string?)[] both = [("its Directory.Build.rsp", "told:near\n"), ("its MSBuild.rsp", "told:beside\n")];

        Assert.Equal(both, Pairs(built));
        Assert.Equal(both, Pairs(Path.GetDirectoryName(built)!));
    }

    /// <summary>
    /// What a line says is what MSBuild makes of it, however it ends: nothing for a comment, the file's own directory and
    /// each variable the build has in place of their names, which stand between two signs, and any other as it stands, an
    /// escape among them. An argument that only starts as one that names a file names none.
    /// </summary>
    [Theory]
    [InlineData("# -p:Not=%CHOSEN% @more.rsp\r\n  # nor this\r\n-p:A=1", "-p:A=1\n")]
    [InlineData("-p:A=1\r\n-p:B=2", "-p:A=1\n-p:B=2\n")]
    [InlineData("XCHOSEN%", "XCHOSEN%\n")]
    [InlineData("-v:m @ -nologo", "-v:m @ -nologo\n")]
    [InlineData("  -p:A=%CHOSEN%;%Chosen%", "-p:A=pro;pro\n")]
    [InlineData("-p:A=%UNSET%%CHOSEN%", "-p:A=%UNSET%pro\n")]
    [InlineData("-p:A=%UNSET% -p:B=50% %CHOSEN%", "-p:A=%UNSET% -p:B=50% pro\n")]
    [InlineData("-p:A=a%3Bb%%", "-p:A=a%3Bb%%\n")]
    [InlineData("-p:A=one@example", "-p:A=one@example\n")]
    [InlineData("", "\n")]
    public void ALine_SaysWhatMSBuildMakesOfIt(string text, string said)
    {
        _temp.WriteFile("Directory.Build.rsp", text);

        Assert.Equal([("its Directory.Build.rsp", said)], Pairs(_temp.Combine("App.csproj"), ("CHOSEN", "pro")));
    }

    /// <summary>The variable that names a response file's own directory is that directory, and the separator after it.</summary>
    [Fact]
    public void AResponseFilesOwnDirectory_IsItsOwn()
    {
        _temp.WriteFile(Path.Combine("src", "Directory.Build.rsp"), "-p:A=%msbuildthisfiledirectory%x");

        Assert.Equal(
            [("its Directory.Build.rsp", $"-p:A={_temp.Combine("src")}{Path.DirectorySeparatorChar}x\n")],
            Pairs(_temp.Combine("src", "App.csproj")));
    }

    /// <summary>
    /// A file a line names is read too, with what it names: from where the build starts, whichever file names it, quoted
    /// where its name holds a space, and after the line that names it.
    /// </summary>
    [Theory]
    [InlineData("-v:m @more/args.rsp -nologo")]
    [InlineData("-v:m \"@more/args.rsp\" -nologo")]
    [InlineData("-v:m @\"more/args.rsp\" -nologo")]
    [InlineData("-v:m @more\\args.rsp -nologo")]
    [InlineData("-v:m -nologo \"@more/args.rsp")]
    public void AFileALineNames_IsReadWithIt(string line)
    {
        _temp.WriteFile(Path.Combine("src", "Directory.Build.rsp"), line + "\n-p:Last=1");
        _temp.WriteFile(Path.Combine("more", "args.rsp"), "-p:Told=1\n\"@with space.rsp\"");
        _temp.WriteFile("with space.rsp", "-p:Told=2");

        Assert.Equal(
            [("its Directory.Build.rsp", $"{line}\n-p:Told=1\n\"@with space.rsp\"\n-p:Told=2\n-p:Last=1\n")],
            Pairs(_temp.Combine("src", "App.csproj")));
    }

    /// <summary>
    /// What cannot all be told is said as that, and never as a file that holds nothing: one that is not there, though a
    /// variable chose it, one that cannot be read, one named again, in any letter case, which ends the build, or a name
    /// that can be no file's. What the other says is told.
    /// </summary>
    [Theory]
    [InlineData("@missing.rsp")]
    [InlineData("@%CHOSEN%.rsp")]
    [InlineData("@Directory.Build.rsp")]
    [InlineData("@once.rsp @once.rsp")]
    [InlineData("@once.rsp @ONCE.rsp")]
    [InlineData("@unreadable.rsp")]
    [InlineData("@o\0.rsp")]
    public void WhatCannotAllBeTold_IsSaidAsThat(string text)
    {
        _temp.WriteFile("Directory.Build.rsp", "-p:A=1\n" + text);
        _temp.WriteFile("once.rsp", "-p:B=1");
        _temp.WriteFile("unreadable.rsp", "-p:C=1");
        _temp.WriteFile("MSBuild.rsp", "-p:D=1");

        var given = MSBuildResponseFiles.Given(
            new Unreadable(_fileSystem, _temp.Combine("unreadable.rsp")),
            _temp.Combine("App.csproj"),
            _temp.Path,
            name => name == "CHOSEN" ? "pro" : null);

        Assert.Equal([("its Directory.Build.rsp", null), ("its MSBuild.rsp", "-p:D=1\n")], given.Select(pair => (pair.Key, pair.Value)).Order());
    }

    /// <summary>A variable that chooses which file is read chooses what is given, and one whose value changes what a line says does.</summary>
    [Fact]
    public void AVariable_ChoosesWhatIsGiven()
    {
        _temp.WriteFile("Directory.Build.rsp", "@%CHOSEN%.rsp");
        _temp.WriteFile("pro.rsp", "-p:Edition=pro");
        _temp.WriteFile("free.rsp", "-p:Edition=free");

        foreach (var chosen in new[] { "pro", "free" })
        {
            Assert.Equal([("its Directory.Build.rsp", $"@{chosen}.rsp\n-p:Edition={chosen}\n")], Pairs(_temp.Combine("App.csproj"), ("CHOSEN", chosen)));
        }
    }

    /// <summary>
    /// A file in a place the isolation hides is not there, whichever names it: nothing of what it says is told, and what
    /// names it cannot all be, and where it is one that MSBuild reads unasked, none is there.
    /// </summary>
    [Fact]
    public void AFileInAHiddenPlace_IsNotThere()
    {
        var secret = _temp.WriteFile(Path.Combine("secrets", "args.rsp"), "-p:Password=s3cret");

        _temp.WriteFile(Path.Combine("secrets", "more.rsp"), "-p:Password=s3cret");
        _temp.WriteFile("Directory.Build.rsp", "@secrets/more.rsp");
        _temp.WriteFile("MSBuild.rsp", $"\"@{secret}\"");
        _temp.WriteFile(Path.Combine("secrets", "MSBuild.rsp"), "-p:Password=s3cret");
        Assert.All(Given(_temp.Combine("App.csproj")).Values, given => Assert.Contains("s3cret", given, StringComparison.Ordinal));

        using var held = TestIsolation.Hiding(_temp.Combine("secrets"));

        Assert.Equal([("its Directory.Build.rsp", null), ("its MSBuild.rsp", null)], Pairs(_temp.Combine("App.csproj")));
        Assert.Equal([("its Directory.Build.rsp", null)], Pairs(_temp.Combine("secrets", "App.csproj")));
    }

    /// <summary>However many files name another in turn, each is read, and what it says is told.</summary>
    [Fact]
    public void AsManyFilesAsNameAnother_AreRead()
    {
        _temp.WriteFile("Directory.Build.rsp", "@1.rsp\n-p:Last=1");

        var given = MSBuildResponseFiles.Given(new Chain(_fileSystem, 100_000), _temp.Combine("App.csproj"), _temp.Path, _ => null);
        var lines = given["its Directory.Build.rsp"]!.Split('\n');

        Assert.Equal(("@1.rsp", "@2.rsp", "@100000.rsp", "-p:End=1", "-p:Last=1", ""), (lines[0], lines[1], lines[^4], lines[^3], lines[^2], lines[^1]));
        Assert.Equal(100_003, lines.Length);
    }

    /// <inheritdoc/>
    public void Dispose() => _temp.Dispose();

    private IReadOnlyDictionary<string, string?> Given(string built, params (string Name, string Value)[] variables)
        => MSBuildResponseFiles.Given(
            _fileSystem,
            built,
            _temp.Path,
            name => variables.Where(variable => string.Equals(variable.Name, name, StringComparison.OrdinalIgnoreCase)).Select(variable => variable.Value).FirstOrDefault());

    private IEnumerable<(string, string?)> Pairs(string built, params (string Name, string Value)[] variables)
        => Given(built, variables).Select(pair => (pair.Key, pair.Value)).Order();

    /// <summary>The real file system, with one response file for each number up to <paramref name="last"/>: each names the next, and the last none.</summary>
    private sealed class Chain(IFileSystem inner, int last) : PassThroughFileSystem(inner)
    {
        public override Stream OpenRead(string path)
            => int.TryParse(Path.GetFileNameWithoutExtension(path), CultureInfo.InvariantCulture, out var at)
                ? new MemoryStream(Encoding.UTF8.GetBytes(at < last ? $"@{at + 1}.rsp" : "-p:End=1"))
                : base.OpenRead(path);
    }

    /// <summary>The real file system, except that one file cannot be read.</summary>
    private sealed class Unreadable(IFileSystem inner, string file) : PassThroughFileSystem(inner)
    {
        public override Stream OpenRead(string path)
            => Path.GetFullPath(path) == file ? throw new UnauthorizedAccessException("denied") : base.OpenRead(path);
    }
}
