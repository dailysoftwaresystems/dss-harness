using System.Globalization;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>
/// The paths C#'s implementation says a file's code makes (<see cref="CSharpPaths"/>), and which of its strings are part
/// of one and so no names of their own.
/// </summary>
public sealed class CSharpPathsTests
{
    /// <summary>
    /// A path is the names one expression joins - by <c>Path</c>'s calls, their names written out as a collection among
    /// them, by <c>+</c>, by <c>string.Concat</c>, in an interpolated string - with the numbers, the characters, the
    /// separators and the names <c>nameof</c> gives between them, through parentheses and casts, and no separator put after
    /// one; each string of it is part of it and no name of its own.
    /// </summary>
    [Fact]
    public void APath_IsTheNamesItsExpressionJoins_AndItsStringsAreNoNamesOfTheirOwn()
    {
        var extract = Read("""
            using System.IO;
            class Files
            {
                object Made(string root) => new object[]
                {
                    Path.Combine("a", "a.json"),
                    Path.Join(root, "b", "b.json"),
                    "c/" + "c.json",
                    $"d/{nameof(Files)}/{1}/d.json",
                    string.Concat("e/", "e.json"),
                    string.Concat(["f", "/", "f.json"]),
                    Path.Combine(new[] { "g", "g.json" }),
                    Path.Combine(new string[] { "h", "h.json" }),
                    "i" + Path.DirectorySeparatorChar + "i" + Path.AltDirectorySeparatorChar + "i.json",
                    "j" + '/' + (string)("j" + ".json")!,
                    root + "/k/k.json",
                    Path.GetFullPath("l.json", "l"),
                    Path.GetFullPath(path: Path.Combine("m", "m.json")),
                    Path.TrimEndingDirectorySeparator("n/n/"),
                    "o/o.json".Replace('/', Path.DirectorySeparatorChar),
                    Path.Combine(nameof(Files), $"{nameof(Made)}.json"),
                    Path.Combine([root, "q", "q.json"]),
                    Path.Combine("r:/", "r.json"),
                };
            }
            """);

        Assert.Equal(
            [
                Path("a/a.json", 6), Path("b/b.json", 7, open: true), Path("c/c.json", 8), Path("d/Files/1/d.json", 9), Path("e/e.json", 10), Path("f/f.json", 11),
                Path("g/g.json", 12), Path("h/h.json", 13), Path("i/i/i.json", 14), Path("j/j.json", 15), Path("k/k.json", 16, open: true), Path("l/l.json", 17),
                Path("m/m.json", 18), Path("n/n", 19), Path("o/o.json", 20), Path("Files/Made.json", 21), Path("q/q.json", 22, open: true),
                Path("r:/r.json", 23),
            ],
            extract.Paths);
        Assert.All(Joined(extract), literal => Assert.True(literal.Joined, literal.Value));
        Assert.Contains(("/k/k.json", true), Joined(extract));

        static ExtractPath Path(string names, int line, bool open = false) => new(names, line) { Node = "csharp:Files.Made(string)", Open = open };
    }

    /// <summary>
    /// A sum is text from its first text on - a string, one with holes, a <c>nameof</c>, what a path call or
    /// <c>string.Concat</c> gives, a sum that joins one - and so is the one value before that: a number or a character is
    /// its own text there. What else stands before the first text is added, and is not seen, but for a separator after a
    /// value that may be a text; and so is all a sum adds that joins none. A sum in parentheses is one value of another.
    /// </summary>
    [Fact]
    public void ASum_IsTextFromItsFirstTextOn_AndWhatItAddsBeforeThatIsNotSeen()
    {
        var extract = Read("""
            using System.IO;
            class Files
            {
                object Made(string root, int n) => new object[]
                {
                    "a/" + 1 + 2 + ".json",
                    1 + "b/" + 'b' + ".json",
                    'c' + "/c.json",
                    1 + 2 + "d/d.json",
                    'e' + 'e' + "e/e.json",
                    "f/" + (1 + 2) + ".json",
                    "g/" + (1 + ".json"),
                    1 + ("h/" + 2) + ".json",
                    1 + 2 + ("i" + 3) + "/i.json",
                    ("j" + 1) + 2 + "/j.json",
                    (1 + 2) + 3 + "k/k.json",
                    "l/" + (n + 1) + ".json",
                    n * 2 + "/m/m.json",
                    nameof(Files) + 1 + "/n.json",
                    $"o{1}" + 2 + "/o.json",
                    string.Concat("p", 1) + 2 + "/p.json",
                    Path.Combine("q", "q") + 1 + "/q.json",
                    root + '/' + "r" + '\\' + "r.json",
                    root + Path.DirectorySeparatorChar + "s/s.json",
                    1 + (n + 3) + '/' + "t/t.json",
                    1 + (2 + 3) + '/' + "u/u.json",
                    'v' + '/' + "v/v.json",
                    Path.DirectorySeparatorChar + Path.DirectorySeparatorChar + "w/w.json",
                    "x/" + (root + '/') + "x.json",
                    Path.Combine("y", root + '.' + "y.json"),
                    Path.Combine("z", root + 1 + ".json"),
                };
            }
            """);

        Assert.Equal(
            [
                Path("a/12.json", 6), Path("1b/b.json", 7), Path("c/c.json", 8), Path("d.json", 9, open: true), Path("e.json", 10, open: true), Path("f", 11, "**/*.json"),
                Path("g/1.json", 12), Path("1h/2.json", 13), Path("i.json", 14, open: true), Path("j12/j.json", 15), Path("k.json", 16, open: true), Path("l", 17, "**/*.json"),
                Path("m/m.json", 18, open: true), Path("Files1/n.json", 19), Path("o12/o.json", 20), Path("p12/p.json", 21), Path("q/q1/q.json", 22),
                Path("r/r.json", 23, open: true), Path("s/s.json", 24, open: true), Path("t/t.json", 25, open: true), Path("u.json", 26, open: true),
                Path("v.json", 27, open: true), Path("w.json", 28, open: true), Path("x", 29, "**/x.json"), Path("y", 30, "**/*y.json"),
                Path("z", 31, "**/*.json"),
            ],
            extract.Paths);
        Assert.All(Joined(extract), literal => Assert.True(literal.Joined, literal.Value));

        static ExtractPath Path(string names, int line, string? within = null, bool open = false) => new(names, line) { Node = "csharp:Files.Made(string,int)", Within = within, Open = open };
    }

    /// <summary>
    /// A whole number's text is its value's, in whatever base and with whatever suffix it is written; any other number's is
    /// its culture's, and a cast makes another value of any that is no text, so neither is seen. What is cast to a text is
    /// one to its sum, what is cast to a number is added as one, and what is cast to anything else may be either - but a
    /// text, which stays itself.
    /// </summary>
    [Fact]
    public void ANumber_IsItsOwnTextWhereItIsWhole_AndNoCastMakesAnotherOfIt()
    {
        var extract = Read("""
            using System.IO;
            class Files
            {
                object Made(object value, int n) => new object[]
                {
                    "a/" + 0x10 + 1_0L + 2u + 3UL + ".json",
                    "b/" + 1.5 + ".json",
                    "c/" + 1m + ".json",
                    $"d/{1.5}/{2}.json",
                    string.Concat("e/", 1, 'e', ".json"),
                    "f/" + (char)47 + "f.json",
                    "g/" + (int)'g' + ".json",
                    Path.Combine("h", (object)1 + "h.json"),
                    Path.Combine("i", (string)value + 1 + ".json"),
                    Path.Combine("j", (string?)value + 1 + ".json"),
                    Path.Combine("k", (String)value + 1 + ".json"),
                    Path.Combine("l", (Name)value + 1 + ".json"),
                    (long)n + '/' + "m/m.json",
                    (Name)1 + '/' + "n/n.json",
                    (object)"o/" + value + "/o.json",
                    (string)(object)("p/" + 1) + ".json",
                };
            }
            """);

        Assert.Equal(
            [
                Path("a/161023.json", 6), Path("b", 7, "**/*.json"), Path("c", 8, "**/*.json"), Path("d", 9, "**/2.json"), Path("e/1e.json", 10), Path("f", 11, "**/*f.json"),
                Path("g", 12, "**/*.json"), Path("h", 13, "**/*h.json"), Path("i", 14, "**/*1.json"), Path("j", 15, "**/*1.json"), Path("k", 16, "**/*1.json"),
                Path("l", 17, "**/*.json"), Path("m.json", 18, open: true), Path("n/n.json", 19, open: true), Path("o", 20, "**/o.json"), Path("p/1.json", 21),
            ],
            extract.Paths);

        static ExtractPath Path(string names, int line, string? within = null, bool open = false) => new(names, line) { Node = "csharp:Files.Made(object,int)", Within = within, Open = open };
    }

    /// <summary>
    /// A path's directory is gone up to by each call and each member that gives it - of a path, of a <c>FileInfo</c>, of a
    /// <c>DirectoryInfo</c> - as many times as they are written, and never past a name that is not seen; a <c>..</c> that
    /// climbs from where the path begins is kept, and any other takes its name away.
    /// </summary>
    [Fact]
    public void APathsDirectory_IsGoneUpTo_AndNeverPastANameNotSeen()
    {
        var extract = Read("""
            using System.IO;
            class Files
            {
                object Made(string root, string name) => new object[]
                {
                    Path.Combine(root, "a", "..", "a.json"),
                    Path.Combine(root, "..", "b", "b.json"),
                    Path.GetDirectoryName("c/d/c.json"),
                    Path.Combine(Path.GetDirectoryName("e/f/e.json")!, "g.json"),
                    Path.GetDirectoryName(Path.GetDirectoryName("h/i/j/h.json")),
                    Directory.GetParent("k/l/m")!.FullName,
                    new DirectoryInfo("n/o/p/").Parent!.Parent!.FullName,
                    new FileInfo("q/r/q.json").DirectoryName,
                    new FileInfo(Path.Combine("s", "t", "s.json")).Directory!.Parent,
                    Directory.CreateDirectory("u/v").FullName,
                    Path.GetDirectoryName(Path.Combine(root, "w", "x")),
                    Path.Combine(Path.GetDirectoryName("y.json")!, "..", "z.json"),
                    Path.Combine("docs", Path.GetDirectoryName("docs/" + name)!, "a.md"),
                    Path.Combine("docs", Path.GetDirectoryName("guides/a.md")!, "b.md"),
                    Path.GetDirectoryName(Path.Combine(root, name)),
                    Path.GetDirectoryName("alone.json"),
                };
            }
            """);

        Assert.Equal(
            [
                Path("a.json", 6, open: true), Path("../b/b.json", 7, open: true), Path("c/d", 8), Path("e/f/g.json", 9), Path("h/i", 10), Path("k/l", 11), Path("n", 12), Path("q/r", 13),
                Path("s", 14), Path("u/v", 15), Path("w", 16, open: true), Path("../z.json", 17), Path("docs/docs", 18, "**/a.md"), Path("docs/guides/b.md", 19),
            ],
            extract.Paths);
        Assert.Equal(["alone.json"], Joined(extract).Where(literal => !literal.Joined).Select(literal => literal.Value));

        static ExtractPath Path(string names, int line, string? within = null, bool open = false) => new(names, line) { Node = "csharp:Files.Made(string,string)", Within = within, Open = open };
    }

    /// <summary>
    /// What takes a path's directory of its text - <c>GetDirectoryName</c>, <c>GetParent</c>, a <c>FileInfo</c>'s - takes
    /// the separators that end it away first, and nothing else; a directory's parent is what is above it, whatever ends its
    /// path. One separator is trimmed where a call says so, and an empty name puts none at the end.
    /// </summary>
    [Fact]
    public void TheSeparatorsThatEndAPath_AreTakenAwayFirst_WhereItsDirectoryIsTakenOfItsText()
    {
        var extract = Read("""
            using System.IO;
            class Files
            {
                object Made() => new object[]
                {
                    Path.GetDirectoryName("a/b/"),
                    Path.GetDirectoryName(@"c\d\/"),
                    Directory.GetParent("e/f/")!.FullName,
                    Directory.GetParent("g/h/i/")!.Parent!.FullName,
                    new FileInfo("j/k/").DirectoryName,
                    new FileInfo("l/m/n/").Directory!.Parent!.FullName,
                    new DirectoryInfo("o/p/").Parent!.FullName,
                    Directory.CreateDirectory("q/r/").Parent!.FullName,
                    Path.GetDirectoryName(Path.TrimEndingDirectorySeparator("s/t/")),
                    Path.GetDirectoryName(Path.TrimEndingDirectorySeparator("u/v//")),
                    Path.GetDirectoryName(Path.Combine("w/x", "")),
                    Path.GetDirectoryName(Path.Join("y/z/", "")),
                };
            }
            """);

        Assert.Equal(
            [
                Path("a/b", 6), Path("c/d", 7), Path("e/f", 8), Path("g/h", 9), Path("j/k", 10), Path("l/m", 11), Path("o", 12), Path("q", 13), Path("s", 14), Path("u/v", 15),
                Path("w", 16), Path("y/z", 17),
            ],
            extract.Paths);

        static ExtractPath Path(string names, int line) => new(names, line) { Node = "csharp:Files.Made()" };
    }

    /// <summary>
    /// Going up any number of directories at once stops at a name that is not seen whole, whatever is written around its
    /// value, with only the names after it taken away, however they are parted; and past the first name of a path, or one
    /// that climbs, it climbs once for each directory left.
    /// </summary>
    [Fact]
    public void GoingUpAnyNumberOfDirectories_TakesOnlyTheNamesAfterOneNotSeen()
    {
        var extract = Read("""
            using System.IO;
            class Files
            {
                object Made(string root) => new object[]
                {
                    Path.Combine("a", new DirectoryInfo(Path.Combine(root, "x")).Parent!.Parent!.FullName, "a.json"),
                    Path.Combine("b", new DirectoryInfo("b/" + root + "/x//y").Parent!.Parent!.Parent!.Parent!.FullName, "b.json"),
                    Path.Combine("c", Path.GetDirectoryName(new DirectoryInfo("c" + root + "x/y").Parent!.FullName)!, "c.json"),
                    Path.Combine(new DirectoryInfo("d/e/..").Parent!.Parent!.FullName, "d.json"),
                    Path.Combine(new DirectoryInfo("e").Parent!.Parent!.FullName, "e.json"),
                    Path.Combine(new DirectoryInfo("./f").Parent!.Parent!.FullName, "f.json"),
                    Path.Combine(new DirectoryInfo("g/h//i").Parent!.Parent!.FullName, "g.json"),
                    Path.GetDirectoryName("h/" + root + "h.json"),
                };
            }
            """);

        Assert.Equal(
            [
                Path("a", 6, "**/a.json"), Path("b/b", 7, "**/b.json"), Path("c", 8, "**/c.json"), Path("../d.json", 9), Path("../e.json", 10), Path("../f.json", 11),
                Path("g/g.json", 12), Path("h", 13, "**/*h.json"),
            ],
            extract.Paths);

        static ExtractPath Path(string names, int line, string? within = null) => new(names, line) { Node = "csharp:Files.Made(string)", Within = within };
    }

    /// <summary>
    /// A long name that is not seen whole, whichever side of its value is long, is read once however many times its path is
    /// gone up from, two directories at a time, so nothing is made of it each time: reading a text of 431,572 characters
    /// allocates 8.6 megabytes - 10 bytes a character of the long name and 9 kilobytes a level of its path, measured at
    /// each alone - where the name made again a level would be 400.
    /// </summary>
    /// <param name="first">The name, its long part an <c>n</c>.</param>
    [Theory]
    [InlineData("\"n\" + x")]
    [InlineData("x + \"n\"")]
    public void ALongNameNotSeenWhole_IsReadOnce_HoweverOftenItsPathIsGoneUp(string first)
    {
        const int Length = 400_000;
        const int Depth = 500;

        var path = $"{Times("new DirectoryInfo(Path.Combine(", Depth)}{first.Replace("n", new string('n', Length), StringComparison.Ordinal)}{Times(", \"a\")).Parent!.Parent!.FullName", Depth)}";
        var text = $"class Files {{ object Made(string x) => Path.Combine({path}, \"b.json\"); }}";

        var before = GC.GetAllocatedBytesForCurrentThread();
        var extract = Read(text);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal([new ExtractPath("b.json", 1) { Node = "csharp:Files.Made(string)", Open = true }], extract.Paths);
        Assert.True(allocated < 32 * 1024 * 1024, $"allocated {allocated:N0} bytes");
    }

    /// <summary>
    /// A value that is not seen - a variable, a constant, a call, where the program runs from, a hole that is laid out - is
    /// any folder before the first name, any names between two, and the rest of a name or every file after the last; a path
    /// none of whose names is seen whole is none. What such a value holds is an expression of its own.
    /// </summary>
    [Fact]
    public void AValueNotSeen_IsAnyNames_AndWhatItHoldsIsAnExpressionOfItsOwn()
    {
        var extract = Read("""
            using System.IO;
            class Files
            {
                const string Docs = "docs";
                object Made(string root, string name, bool first) => new object[]
                {
                    Path.Combine("a", name, "a.md"),
                    Path.Combine("b", name),
                    $"c/{name}.md",
                    $"{root}/d/{name}Page.cs",
                    "e/" + name + "/e.md",
                    $"f/{1:D2}.md",
                    $"g/{1,3}/g.md",
                    Path.Combine(Docs, "h.md"),
                    Path.Combine(first ? "left" : "right", "i.md"),
                    Path.Combine(Find("j/" + "part.md"), "k.md"),
                    Path.Combine(AppContext.BaseDirectory, "..", name, "..", "l.md"),
                    root
                        + "/m"
                        + "/m.md",
                    Path.Combine(root, $"{name}.md"),
                    $"{root}/{name}",
                    root + Path.DirectorySeparatorChar,
                    other.GetFiles("n/" + "n.md"),
                };
            }
            """);

        Assert.Equal(
            [
                Path("a", 7, "**/a.md"), Path("b", 8, "**"), Path("c", 9, "**/*.md"), Path("d", 10, "**/*Page.cs", open: true), Path("e", 11, "**/e.md"), Path("f", 12, "**/*.md"),
                Path("g", 13, "**/g.md"), Path("h.md", 14, open: true), Path("i.md", 15, open: true), Path("k.md", 16, open: true), Path("j/part.md", 16), Path("l.md", 17, open: true),
                Path("m/m.md", 19, open: true), Path("n/n.md", 24),
            ],
            extract.Paths);
        Assert.Equal(["docs", ".md", "left", "right", "/"], Joined(extract).Where(literal => !literal.Joined).Select(literal => literal.Value));

        static ExtractPath Path(string names, int line, string? within = null, bool open = false) => new(names, line) { Node = "csharp:Files.Made(string,string,bool)", Within = within, Open = open };
    }

    /// <summary>
    /// A directory the code lists is what its call takes of it: its own files, or those below it too where an argument says
    /// so; every one, or what a pattern matches, with the directories that begins with; and everything below it where the
    /// call lists its directories. The pattern is part of the path, and of none where the directory is not seen.
    /// </summary>
    [Fact]
    public void ADirectoryListed_IsWhatItsCallTakesOfIt()
    {
        var extract = Read("""
            using System.IO;
            class Files
            {
                object Made(string root, string ending, SearchOption option) => new object[]
                {
                    Directory.EnumerateFiles("a"),
                    Directory.GetFiles("b", "*.json"),
                    Directory.GetFiles("c", "*.json", SearchOption.AllDirectories),
                    Directory.EnumerateFiles(searchPattern: "*.md", path: "d", searchOption: option),
                    Directory.GetFiles("e", "*.txt", SearchOption.TopDirectoryOnly),
                    Directory.EnumerateFileSystemEntries("f", "*.*", new EnumerationOptions { RecurseSubdirectories = true }),
                    Directory.GetFileSystemEntries("g", "."),
                    Directory.EnumerateDirectories("h", "v*"),
                    Directory.GetDirectories(Path.Combine(root, "i")),
                    Directory.GetFiles("j", "sub/*.sql"),
                    Directory.GetFiles("k", @"sub\*.sql", SearchOption.AllDirectories),
                    Directory.GetFiles("l", "*." + ending),
                    new DirectoryInfo("m").EnumerateFiles("*.cs", SearchOption.AllDirectories),
                    new DirectoryInfo(Path.Combine(root, "n")).GetFileSystemInfos(),
                    new DirectoryInfo("o/p").Parent!.GetDirectories(),
                    Directory.CreateDirectory("q").GetFiles(),
                    Directory.GetFiles(".", "*.settings"),
                    Directory.GetFiles(AppContext.BaseDirectory, "*.dll"),
                };
            }
            """);

        Assert.Equal(
            [
                Path("a", 6, "*"), Path("b", 7, "*.json"), Path("c", 8, "**/*.json"), Path("d", 9, "**/*.md"), Path("e", 10, "*.txt"), Path("f", 11, "**"), Path("g", 12, "*"),
                Path("h", 13, "**"), Path("i", 14, "**", open: true), Path("j", 15, "sub/*.sql"), Path("k", 16, "sub/**/*.sql"), Path("l", 17, "*"), Path("m", 18, "**/*.cs"),
                Path("n", 19, "*", open: true), Path("o", 20, "**"), Path("q", 21, "*"), Path(".", 22, "*.settings"),
            ],
            extract.Paths);
        Assert.Equal(["v*", "*.dll"], Joined(extract).Where(literal => !literal.Joined).Select(literal => literal.Value));

        static ExtractPath Path(string names, int line, string within, bool open = false) => new(names, line) { Node = "csharp:Files.Made(string,string,SearchOption)", Within = within, Open = open };
    }

    /// <summary>
    /// The globs a <c>Matcher</c> includes are each a path - one by one or in collections written out - and what it
    /// excludes none; and only in a file that uses its namespace, so another type's <c>AddInclude</c> makes none.
    /// </summary>
    [Fact]
    public void TheGlobsAMatcherIncludes_ArePaths_InAFileThatUsesItsNamespace()
    {
        const string Globs = """
            class Files
            {
                void Made(Matcher matcher, string root)
                {
                    matcher.AddInclude("a/**/*.md");
                    matcher.AddIncludePatterns(["b/*.cs", "c/c.txt"]);
                    matcher.AddIncludePatterns(new[] { "d/**" }, new string[] { "e/*" });
                    matcher.AddInclude(root + "/f/*.{json,yaml}");
                    matcher.AddExclude("g/**");
                }
            }
            """;
        var used = Read("using Microsoft.Extensions.FileSystemGlobbing; " + Globs);
        var other = Read("using Lib.Globbing; " + Globs);

        Assert.Equal(
            [Path("a", 5, "**/*.md"), Path("b", 6, "*.cs"), Path("c/c.txt", 6), Path("d", 7, "**"), Path("e", 7, "*"), Path("f", 8, "*.*", open: true)],
            used.Paths);
        Assert.Equal(["g/**"], Joined(used).Where(literal => !literal.Joined).Select(literal => literal.Value));

        // Elsewhere each is a string as any other is, but for the one the code joins.
        Assert.Equal([Path("f/*.{json,yaml}", 8, open: true)], other.Paths);
        Assert.Equal(["/f/*.{json,yaml}"], Joined(other).Where(literal => literal.Joined).Select(literal => literal.Value));

        static ExtractPath Path(string names, int line, string? within = null, bool open = false) => new(names, line) { Node = "csharp:Files.Made(Matcher,string)", Within = within, Open = open };
    }

    /// <summary>
    /// A string that begins at an ASP.NET application's own directory, <c>~/</c>, is a path whose first folder may be any,
    /// alone or joined to others; one that holds nothing after it, or that a name follows the mark of, is none.
    /// </summary>
    [Fact]
    public void AStringThatBeginsAtTheApplicationsDirectory_IsAPathBelowAnyFolder()
    {
        var extract = Read("""
            class Files
            {
                object Made(string name) => new object[]
                {
                    Url.Content("~/css/site.css"),
                    "~/pages/" + name,
                    $"~/img/{name}.png",
                    "~/",
                    "~user/notes.txt",
                };
            }
            """);

        Assert.Equal([Path("css/site.css", 5), Path("pages", 6, "**"), Path("img", 7, "**/*.png")], extract.Paths);
        Assert.Equal(["~/", "~user/notes.txt"], Joined(extract).Where(literal => !literal.Joined).Select(literal => literal.Value));

        static ExtractPath Path(string names, int line, string? within = null) => new(names, line) { Node = "csharp:Files.Made(string)", Within = within, Open = true };
    }

    /// <summary>
    /// A character of a text that is a mark to what reads a path's text is none: a path that holds one is none, in
    /// whatever way the code writes it; what a pattern lists and what a constant says are the text itself.
    /// </summary>
    [Fact]
    public void ACharacterThatIsAPathsMark_IsNoMark()
    {
        var extract = Read("""
            using System.IO; using Microsoft.Extensions.FileSystemGlobbing;
            class Files
            {
                object Made(Matcher matcher) => new object[]
                {
                    "\x0002a/" + "a.json",
                    "b/\x0001/" + "b.json",
                    $"c/\x0001/{1}/c.json",
                    "d/" + '\x0001' + "/d.json",
                    Directory.GetFiles("e\x0001", "*"),
                    Directory.GetFiles("f", "\x0001*.json"),
                    matcher.AddInclude("g/\x0001/*.json"),
                };
            }
            """);
        var tagged = Read("""class T { [Fact, Trait("Kind", "\x0001")] void A() { } }""");

        Assert.Equal([new ExtractPath("f", 11) { Node = "csharp:Files.Made(Matcher)", Within = "\x0001*.json" }], extract.Paths);
        Assert.Equal(["f", "\x0001*.json"], Joined(extract).Where(literal => literal.Joined).Select(literal => literal.Value));
        Assert.Equal("Kind=\x0001", Assert.Single(RunnerTestRow.Of(tagged)).Tags);
    }

    /// <summary>
    /// What a path call gives is the rest of a text joined to it only after a separator, or where it begins the text:
    /// after any other text, which a message's words are, it is a path of its own, and so it is in a hole, and in a sum in
    /// parentheses that other text stands before.
    /// </summary>
    [Fact]
    public void APathCallAfterAMessagesWords_IsAPathOfItsOwn()
    {
        var extract = Read("""
            using System.IO;
            class Files
            {
                object Made(string root) => new object[]
                {
                    "missing " + Path.Combine("a", "a.json"),
                    string.Concat("missing: ", Path.Join("b", "b.json")),
                    $"missing {Path.Combine("c", "c.json")}",
                    root + "/" + Path.Combine("d", "d.json"),
                    Path.Combine("e", "e") + ".json",
                    @"f\" + Path.GetFileName("g/g.json"),
                    "missing " + (Path.Combine("h", "h.json") + "!"),
                    "i/" + (Path.Combine("i", "i") + ".json"),
                };
            }
            """);

        Assert.Equal(
            [
                Path("a/a.json", 6), Path("b/b.json", 7), Path("c/c.json", 8), Path("d/d.json", 9, open: true), Path("e/e.json", 10), Path("f", 11, "**"), Path("h/h.json", 12),
                Path("i/i/i.json", 13),
            ],
            extract.Paths);
        Assert.Equal(["missing ", "missing ", "missing ", "missing: ", "g/g.json", "!"], Joined(extract).Where(literal => !literal.Joined).Select(literal => literal.Value));

        static ExtractPath Path(string names, int line, string? within = null, bool open = false) => new(names, line) { Node = "csharp:Files.Made(string)", Within = within, Open = open };
    }

    /// <summary>
    /// The classes are told however a file names them: after their namespace, <c>global::</c> before it or not, by an alias
    /// of one or of the namespace, and left out after a <c>using static</c>, their separators with them.
    /// </summary>
    [Fact]
    public void AClass_IsToldHoweverTheFileNamesIt()
    {
        var extract = Read("""
            using static System.IO.Path; using static System.IO.SearchOption;
            using Dir = System.IO.Directory; using Info = System.IO.FileInfo; using Folder = System.IO.DirectoryInfo;
            using Sys = System.IO;
            class Files
            {
                object Made() => new object[]
                {
                    Combine("a", "a.json"),
                    "b" + DirectorySeparatorChar + "b.json",
                    Dir.GetFiles("c", "*", Sys.SearchOption.TopDirectoryOnly),
                    Sys.Path.Combine("d", "d.json"),
                    System.IO.Path.Combine("e", "e.json"),
                    global::System.IO.Path.Combine("f", "f.json"),
                    String.Concat("g/", "g.json"),
                    System.String.Concat("h/", "h.json"),
                    new Sys.FileInfo("i/i.json").FullName,
                    Dir.GetFiles("j", "*", TopDirectoryOnly),
                    new Info("k/k.json").FullName,
                    new Folder("l/l").FullName,
                };
            }
            """);

        Assert.Equal(
            [
                Path("a/a.json", 8), Path("b/b.json", 9), Path("c", 10, "*"), Path("d/d.json", 11), Path("e/e.json", 12), Path("f/f.json", 13), Path("g/g.json", 14),
                Path("h/h.json", 15), Path("i/i.json", 16), Path("j", 17, "*"), Path("k/k.json", 18), Path("l/l", 19),
            ],
            extract.Paths);

        static ExtractPath Path(string names, int line, string? within = null) => new(names, line) { Node = "csharp:Files.Made()", Within = within };
    }

    /// <summary>
    /// A call by a method's name alone is read in work linear in the file, however many classes it names its members of:
    /// those this reader knows no member of are passed over once, never asked of each call.
    /// </summary>
    [Fact]
    public void ACallByItsNameAlone_IsReadInLinearWork_HoweverManyClassesTheFileUses()
    {
        static string Text(int many)
            => string.Concat(Enumerable.Range(0, many).Select(at => $"using static C{at.ToString(CultureInfo.InvariantCulture)};\n"))
                + $"using static System.IO.Path;\nclass Files {{ object[] Made() => [{Times("Call(), ", many)}Combine(\"a\", \"a.json\")]; }}";

        LinearWork.Holds(many => () => Read(Text(many)), 200);

        Assert.Equal([new ExtractPath("a/a.json", 202) { Node = "csharp:Files.Made()" }], Read(Text(200)).Paths);
    }

    /// <summary>
    /// What joins no path makes none, and leaves each string its own: a class of another library named as one that does,
    /// by an alias of any number of names among them, a call by a method's name alone, a method of a value, a helper, a
    /// text put together for a reader, an address, a sum of numbers, a string of one alone, and a string alone.
    /// </summary>
    [Fact]
    public void WhatMakesNoPath_LeavesEachStringItsOwn()
    {
        var extract = Read("""
            using Path = Lib.Path; using Directory = Lib.Files.Of.Any.Directory;
            using static Lib.Directory;
            class Files
            {
                object Made(Thing thing) => new object[]
                {
                    Path.Combine("a", "a.json"), Directory.GetFiles("n", "*.n"),
                    Lib.File.Path.Combine("b", "b.json"),
                    Combine("c", "c.json"),
                    Lib.Directory.GetFiles("d/d", "*.d"),
                    thing.Combine("e", "e.json"),
                    thing.GetFiles("f/*.f"),
                    thing.Directory.FullName,
                    new Lib.FileInfo("g/g.json").FullName,
                    string.Join("/", "h", "h.json"),
                    string.Format("i/{0}", "i.json"),
                    Document("j", "j.json"),
                    "k/k".Replace("k", "l"),
                    "http://example.com/" + thing,
                    "Hello " + thing + ", welcome",
                    $"{thing}", $"{1}", $"plain text", $"{thing}-{thing}",
                    1 + 2,
                    "m/m.json",
                };
            }
            """);

        Assert.Null(extract.Paths);
        Assert.Equal(
            [
                "a", "a.json", "n", "*.n", "b", "b.json", "c", "c.json", "d/d", "*.d", "e", "e.json", "f/*.f", "g/g.json", "/", "h", "h.json", "i/{0}", "i.json", "j", "j.json",
                "k/k", "k", "l", "http://example.com/", "Hello ", ", welcome", "plain text", "-", "m/m.json",
            ],
            Joined(extract).Select(literal => literal.Value));
        Assert.DoesNotContain(Joined(extract), literal => literal.Joined);
    }

    /// <summary>
    /// A path that begins at a folder of the machine's own - its temporary one, a user's or the system's - names nothing of
    /// the tree, and neither does the path a call writes, makes anew or deletes by, nor a string that is that path alone:
    /// the code reads nothing of what it writes. Its strings are part of it all the same; what else the call is given is
    /// read as ever.
    /// </summary>
    [Fact]
    public void APathElsewhere_AndOneTheCodeWritesTo_NameNothingOfTheTree()
    {
        var extract = Read("""
            using System;
            using System.IO;
            class Files
            {
                void Made(string root, string text)
                {
                    _ = Path.Combine(Path.GetTempPath(), "a", "a.json");
                    _ = Path.Combine(System.IO.Path.GetTempFileName(), "b.json");
                    _ = Path.Combine(Directory.CreateTempSubdirectory("c").FullName, "c.json");
                    _ = $"{Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)}/.d/d.json";
                    File.WriteAllText(Path.Combine(root, "e.json"), text);
                    File.WriteAllText("f.json", Path.Combine("g", "g.json"));
                    File.Delete(path: "h/h.json");
                    Directory.Delete(Path.Combine("i", "i"));
                }
            }
            """);

        Assert.Equal([new ExtractPath("g/g.json", 12) { Node = "csharp:Files.Made(string,string)" }], extract.Paths);
        Assert.Equal(["c"], Joined(extract).Where(literal => !literal.Joined).Select(literal => literal.Value));
    }

    /// <summary>
    /// A generic deserialize call binds what it is given to read to its type argument: the path the code makes and the
    /// string a variable, an await and a call's arguments bring to it, each to the reference of the type the call names;
    /// a configuration's <c>Get</c> below the sections its <c>GetSection</c>s name, whose strings are none of what it reads;
    /// and nothing a read gives no deserialize call, nor what a <c>Get</c> on a value of no read is called on.
    /// </summary>
    [Fact]
    public void ADeserializeCall_BindsWhatItIsGivenToReadToItsTypeArgument()
    {
        var extract = Read("""
            using System.IO;
            using System.Text.Json;
            using System.Threading.Tasks;
            using Microsoft.Extensions.Configuration;
            class Loader
            {
                Options Load()
                {
                    var text = File.ReadAllText(Path.Combine("config", "app.json"));
                    return JsonSerializer.Deserialize<Options>(text)!;
                }

                async Task<Settings?> ReadAsync()
                {
                    await using var stream = File.OpenRead("settings.json");
                    return await JsonSerializer.DeserializeAsync<Settings>(stream);
                }

                object? Section() => new ConfigurationBuilder().AddJsonFile("appsettings.json").Build().GetSection("Payments").GetSection("Retry").Get<Payments>();

                string Plain() => File.ReadAllText("notes.json");

                IService Service(Context context) => context.Get<IService>();
            }
            """);

        int At(string type, int line) => extract.References.Select((reference, at) => (reference, at)).Single(pair => pair.reference.Kind == CodeEdgeKinds.References && pair.reference.Name == type && pair.reference.Line == line).at;

        Assert.Equal([new ExtractPath("config/app.json", 9) { Node = "csharp:Loader.Load()", Binds = new ExtractBinding(At("Options", 10)) }], extract.Paths);
        Assert.Equal(
            [("settings.json", new ExtractBinding(At("Settings", 16))), ("appsettings.json", new ExtractBinding(At("Payments", 19)) { Under = "Payments.Retry" })],
            (extract.Literals ?? []).SelectMany(literal => literal.Places.Where(place => place.Binds is not null).Select(place => (literal.Value, place.Binds!))));
        Assert.Null(extract.Problem("csharp", 24));
    }

    /// <summary>
    /// What a deserialize call is given to read is followed through every form that gives a variable a value - an <c>out</c>
    /// argument's call, a coalescing and a compound assignment's operand, a deconstruction declared and one of variables there
    /// before, an <c>out var</c>, a pattern's tested value - and, of a file its compiler binds, by the variable the compiler
    /// binds each name to: one of the same name in another lambda gives it nothing.
    /// </summary>
    [Fact]
    public void ADeserializeCall_FollowsAVariableThroughEveryFormThatGivesIt_ByTheVariableItsCompilerBinds()
    {
        var extract = AffectedTree.BoundExtracts(("src/Loader.cs", """
            using System;
            using System.IO;
            using System.Text.Json;

            public class Options { }

            public class Loader
            {
                static void Named(string name, out string path) => path = name;

                static string Root() => string.Empty;

                object ByOut() { string path; Named("out.json", out path); return JsonSerializer.Deserialize<Options>(File.ReadAllText(path)); }

                object ByCoalescing(string path) { path ??= "coalesced.json"; return JsonSerializer.Deserialize<Options>(File.ReadAllText(path)); }

                object ByCompound() { var path = Root(); path += "compound.json"; return JsonSerializer.Deserialize<Options>(File.ReadAllText(path)); }

                object ByDeclaredParts() { var (path, _) = ("declared.json", 1); return JsonSerializer.Deserialize<Options>(File.ReadAllText(path)); }

                object ByParts() { string path; int count; (path, count) = ("parts.json", 1); return JsonSerializer.Deserialize<Options>(File.ReadAllText(path)); }

                object ByOutVar() { Named("outvar.json", out var path); return JsonSerializer.Deserialize<Options>(File.ReadAllText(path)); }

                object ByPattern() { object given = "pattern.json"; return given is string path ? JsonSerializer.Deserialize<Options>(File.ReadAllText(path)) : null; }

                object InLambdas()
                {
                    Func<Options> read = () => { var path = "mine.json"; return JsonSerializer.Deserialize<Options>(File.ReadAllText(path)); };
                    Func<string> other = () => { var path = "other.json"; return path; };
                    return read();
                }
            }
            """))["src/Loader.cs"];

        Assert.Equal(
            ["coalesced.json 15", "compound.json 17", "declared.json 19", "mine.json 29", "out.json 13", "outvar.json 23", "parts.json 21", "pattern.json 25"],
            (extract.Literals ?? []).SelectMany(literal => literal.Places.Where(place => place.Binds is not null).Select(place => $"{literal.Value} {extract.References[place.Binds!.Reference].Line}")).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A deserialize call that stands in a lambda or a local function, at any depth, is given what a variable of its member
    /// holds, and one of the member what a lambda gives the variable: the string and the path are bound to the reference of
    /// the call's own node, and the file is read, bound by its compiler or not. Red where a binding is asked to be of the
    /// very node that holds the string, which refuses the whole file. One of another member's reference is refused.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ADeserializeCallInALambda_BindsWhatItsMemberGivesIt_AndTheFileIsRead(bool bound)
    {
        const string Text = """
            using System;
            using System.IO;
            using System.Text.Json;

            public class Options { }

            public class Loader
            {
                void ByString()
                {
                    var text = "text.json";
                    Action read = () => JsonSerializer.Deserialize<Options>(text);
                }

                void ByPath()
                {
                    var path = Path.Combine("config", "app.json");
                    Action read = () => { object Local() => JsonSerializer.Deserialize<Options>(File.ReadAllText(path)); };
                }

                void ByLambda()
                {
                    string given = null;
                    Action set = () => given = "given.json";
                    JsonSerializer.Deserialize<Options>(given);
                }
            }

            """;
        var extract = bound ? AffectedTree.BoundExtracts(("src/Loader.cs", Text))["src/Loader.cs"] : Read(Text);
        var lines = Text.Split('\n').Length;

        int LineOf(ExtractBinding binds) => extract.References[binds.Reference].Line;

        Assert.Null(extract.Problem("csharp", lines));
        Assert.Equal([("config/app.json", 18)], (extract.Paths ?? []).Where(path => path.Binds is not null).Select(path => (path.Names, LineOf(path.Binds!))));
        Assert.Equal(
            [("given.json", 25), ("text.json", 12)],
            (extract.Literals ?? []).SelectMany(literal => literal.Places.Where(place => place.Binds is not null).Select(place => (literal.Value, LineOf(place.Binds!)))).OrderBy(one => one.Value, StringComparer.Ordinal));

        var other = extract.References.Select((reference, at) => (reference, at)).Single(one => one.reference.Kind == CodeEdgeKinds.References && one.reference.Name == "Options" && one.reference.Line == 25).at;
        var crossed = extract with { Paths = [.. extract.Paths!.Select(path => path.Binds is null ? path : path with { Binds = new ExtractBinding(other) })] };

        Assert.EndsWith($"binds what it reads to its reference {other}, which no code of the member that reads makes", crossed.Problem("csharp", lines), StringComparison.Ordinal);
    }

    /// <summary>A path is held by the node whose code makes it, as a string is: an attribute's by what carries it, the top-level statements' by the program, the assembly's attributes' by theirs, a local function's by its own.</summary>
    [Fact]
    public void APath_IsHeldByTheNodeWhoseCodeMakesIt()
    {
        var extract = Read("""
            [assembly: Data("a/" + "a.json")]

            var made = "b/" + "b.json";

            [Data("c/" + "c.json")]
            class Files
            {
                string Field = "d/" + "d.json";
                string Property => "e/" + "e.json";
                Files() { string Local() => "f/" + "f.json"; }
            }
            """);

        Assert.Equal(
            [
                new ExtractPath("a/a.json", 1) { Node = "csharp:src/Files.cs:[assembly]" },
                new ExtractPath("b/b.json", 3) { Node = "csharp:src/Files.cs:Program.<Main>$(string[])" },
                new ExtractPath("c/c.json", 5) { Node = "csharp:Files" },
                new ExtractPath("d/d.json", 8) { Node = "csharp:Files.Field" },
                new ExtractPath("e/e.json", 9) { Node = "csharp:Files.Property" },
                new ExtractPath("f/f.json", 10) { Node = "csharp:Files.Files().<Local>" },
            ],
            extract.Paths);
        Assert.Null(extract.Problem("csharp", 11));
    }

    /// <summary>
    /// An expression of any length and any depth makes its path whole - a sum of twenty thousand strings, as many
    /// <c>Parent</c>s of a directory and of a value that is none, two thousand calls in one another, which join and which go
    /// up, and as many sums, which join a text and which join none - in a child given a small stack: read by recursion it
    /// would overflow it, and end the child.
    /// </summary>
    [Fact]
    public async Task AnExpressionOfAnyLengthAndDepth_MakesItsPathWhole()
        => Assert.Equal(new ChildRunAnswer(0, "40001 3 4001 1 2001 1", ""), await ChildRun.MethodAsync(typeof(CSharpPathsTests), nameof(LongAndDeep), TestContext.Current.CancellationToken));

    /// <summary>The child of <see cref="AnExpressionOfAnyLengthAndDepth_MakesItsPathWhole"/>: how long each path made is.</summary>
    internal static string LongAndDeep() => SmallStack.Run(() =>
    {
        const int Length = 20_000;
        const int Depth = 2_000;

        var sum = $"{Times("\"a/\" + ", Length)}\"b\"";
        var parents = $"new DirectoryInfo(\"{Times("a/", Length)}b\"){Times(".Parent", Length - 1)}.FullName";
        var none = $"value{Times(".Parent", Length)}";
        var joins = $"{Times("Path.Combine((", Depth)}\"a\"{Times("), \"b\")", Depth)}";
        var rises = $"{Times("Path.GetDirectoryName(", Depth)}\"{Times("a/", Depth)}b\"{Times(")", Depth)}";
        var sums = $"{Times("1 + (", Depth)}\"a\"{Times(")", Depth)}";
        var numbers = $"\"a/\" + {Times("x + (", Depth)}1{Times(")", Depth)}";
        var extract = new CSharpExtractor().Extract(new CodeFileInput("src/Files.cs", $"class Files {{ object[] Made() => [{sum}, {parents}, {none}, {joins}, {rises}, {sums}, {numbers}]; }}"));

        return string.Join(' ', extract.Paths!.Select(path => path.Names.Length.ToString(CultureInfo.InvariantCulture)));
    });

    /// <summary>
    /// Of a file its compiler binds, a path's separator and a search's option are what the compiler binds them to: a class of
    /// the code's own that shares <c>Path</c>'s name and a separator's is none of them, though the file writes them as
    /// <c>System.IO</c>'s - and <c>System.IO</c>'s own, written whole, still is. A file no compiler binds reads them by the
    /// names it writes. Red where a bound file tells them by name: its own class's character is read a separator.
    /// </summary>
    [Fact]
    public void APathsSeparatorOrASearchsOption_OfABoundFile_IsWhatItsCompilerBindsItTo_NeverANamesake()
    {
        const string Text = """
            using System.IO;

            namespace App
            {
                static class Path { public const char DirectorySeparatorChar = '-'; }

                static class SearchOption { public const System.IO.SearchOption TopDirectoryOnly = System.IO.SearchOption.AllDirectories; }

                class Files
                {
                    object Made() => new object[]
                    {
                        "a" + Path.DirectorySeparatorChar + "a.json",
                        "b" + System.IO.Path.DirectorySeparatorChar + "b.json",
                        Directory.GetFiles("c", "*.txt", SearchOption.TopDirectoryOnly),
                        Directory.GetFiles("d", "*.txt", System.IO.SearchOption.TopDirectoryOnly),
                    };
                }
            }
            """;
        using var temp = new TempDirectory();
        var bound = CSharpTrees.Binding(temp.Combine("tree"), ("Files.cs", Text))().Single(file => file.Key.EndsWith("Files.cs", StringComparison.Ordinal)).Value;
        var read = Read(Text);

        Assert.DoesNotContain(bound.Paths!, path => path.Names == "a/a.json");
        Assert.Contains(bound.Paths!, path => path.Names == "b/b.json");
        Assert.Contains(bound.Paths!, path => path is { Names: "c", Within: "**/*.txt" });
        Assert.Contains(bound.Paths!, path => path is { Names: "d", Within: "*.txt" });
        Assert.Contains(read.Paths!, path => path.Names == "a/a.json");
        Assert.Contains(read.Paths!, path => path is { Names: "c", Within: "*.txt" });
    }

    private static FileExtract Read(string text) => new CSharpExtractor().Extract(new CodeFileInput("src/Files.cs", text));

    private static string Times(string text, int count) => string.Concat(Enumerable.Repeat(text, count));

    /// <summary>Each place each literal of <paramref name="extract"/> is written, and whether it is part of a path there.</summary>
    private static List<(string Value, bool Joined)> Joined(FileExtract extract)
        => [.. (extract.Literals ?? []).SelectMany(literal => literal.Places.Select(place => (literal.Value, place.Joined)))];
}
