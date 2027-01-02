using DssHarness.Core.Build;
using DssHarness.Core.FileSystem;

namespace DssHarness.Tests;

/// <summary>
/// The record a build keeps in its directory: read back as written, read as an earlier version wrote
/// it, and written so an earlier version still reads what it knew.
/// </summary>
public sealed class BuildRecordTests
{
    /// <summary>Every part comes back as it was written, a path holding spaces among them.</summary>
    [Fact]
    public void ARecord_ReadsBackAsItWasWritten()
    {
        var newest = new WrittenFile("obj/deep dir/app.o", new DateTime(2026, 9, 23, 10, 0, 5, DateTimeKind.Utc).AddTicks(1234567));
        var began = new DateTime(2026, 9, 23, 9, 58, 0, DateTimeKind.Utc).AddTicks(7);
        var record = new BuildRecord(
            "a moving tree: the previous build's inputs could not be shown to hold still",
            "x86_64-gcc-debug",
            newest,
            new Dictionary<string, string> { ["src/app.cpp"] = "abc123", ["docs/a guide.md"] = "def456" },
            new Dictionary<string, DateTime> { ["src/app.cpp"] = began });

        var read = BuildRecord.Parse(record.Write());

        Assert.Equal(record.Unordered, read.Unordered);
        Assert.Equal(record.Variant, read.Variant);
        Assert.Equal(newest, read.Newest);
        Assert.Equal(record.Contents.OrderBy(pair => pair.Key), read.Contents.OrderBy(pair => pair.Key));
        Assert.Equal(began, read.Written["src/app.cpp"]);
        Assert.Equal(DateTimeKind.Utc, read.Written["src/app.cpp"].Kind);
    }

    /// <summary>
    /// What the directory came to as the build finished is read back as written; a record that never said,
    /// as an earlier version's never did, says nothing about it.
    /// </summary>
    [Fact]
    public void WhatTheDirectoryCameTo_ReadsBackAsWritten_AndARecordThatNeverSaidSaysNothing()
    {
        var record = new BuildRecord(null, "x86_64-gcc-debug", null, new Dictionary<string, string>(), new Dictionary<string, DateTime>())
        {
            Bytes = 8L << 30,
            Deepest = 95,
            Resolved = FileContentHash.OfText("asked"),
            Project = "the shop 1",
        };

        Assert.Equal(FileContentHash.OfText("asked"), BuildRecord.Parse(record.Write()).Resolved);
        Assert.Null(BuildRecord.Parse("clean\nx86_64-gcc-debug\nresolved many\n").Resolved);

        Assert.Equal(8L << 30, BuildRecord.Parse(record.Write()).Bytes);
        Assert.Equal(95, BuildRecord.Parse(record.Write()).Deepest);
        Assert.Null(BuildRecord.Parse("clean\nx86_64-gcc-debug\nsize 5\n").Deepest);
        Assert.Equal("the shop 1", BuildRecord.Parse(record.Write()).Project);
        Assert.Null(BuildRecord.Parse("clean\nx86_64-gcc-debug\n").Project);
        Assert.Null(BuildRecord.Parse("clean\nx86_64-gcc-debug\nin abc123 src/app.cpp\n").Bytes);
        Assert.Null(BuildRecord.Parse("clean\nx86_64-gcc-debug\nsize many\n").Bytes);
    }

    /// <summary>
    /// What the build was given comes back by its name, spaces and all, with its hash; a record an earlier version wrote
    /// says nothing of it.
    /// </summary>
    [Fact]
    public void WhatTheBuildWasGiven_ReadsBackAsWritten_AndAnEarlierVersionsRecordSaysNothingOfIt()
    {
        var given = new Dictionary<string, string> { ["what its arguments choose"] = "abc", ["the variable 'A B'"] = "def" };
        var record = new BuildRecord(null, "v", null, new Dictionary<string, string> { ["given.cs"] = "123" }, new Dictionary<string, DateTime>()) { Given = given };
        var read = BuildRecord.Parse(record.Write());

        Assert.Equal(given.OrderBy(pair => pair.Key), read.Given.OrderBy(pair => pair.Key));
        Assert.Equal("given.cs", Assert.Single(read.Contents).Key);
        Assert.Empty(BuildRecord.Parse("clean\nx86_64-gcc-debug\nin abc123 src/app.cpp\n").Given);
    }

    /// <summary>
    /// The tree's files come back as written, each with every size it had and, where it is known, its date to the last tick
    /// - none of them said apart from none told - and so does where its links led; and so does what was defined, what a
    /// configure read, what was generated, and what a build wrote unsaid. A record cut short before all of the files, or of
    /// what it read, one that holds no size of a file, or one an earlier version wrote, says nothing of them.
    /// </summary>
    [Fact]
    public void TheTreesFiles_AndWhatWasDefined_ReadBackAsWritten()
    {
        var empty = new Dictionary<string, string>();
        var record = new BuildRecord(null, "v", null, empty, new Dictionary<string, DateTime>());
        var tree = new Dictionary<string, IReadOnlyList<long>> { ["a b/Directory.Build.props"] = [12], ["file 3 x"] = [0, 7], ["tree 1"] = [long.MaxValue] };
        var links = new Dictionary<string, string> { ["a b/link"] = "abc", ["link 1"] = BuildRecord.Absent };
        var defined = new Dictionary<string, string> { ["a b/CMakeLists.txt"] = "abc", ["defined x"] = "def" };
        var configured = new Dictionary<string, string> { ["a b/version.txt"] = "abc", ["C:/read me.inc"] = BuildRecord.Untold, ["read 1"] = "def" };
        var generated = new Dictionary<string, string> { ["C:/a b/made.cpp"] = "abc", ["/generated x"] = BuildRecord.Absent };
        var unsaid = new Dictionary<string, HeldContent> { ["C:/a b/unsaid x.h"] = new("abc", new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc).AddTicks(2)) };
        var dated = new Dictionary<string, DateTime> { ["file 3 x"] = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc).AddTicks(1) };
        var written = (record with
        {
            Tree = tree,
            Dated = new Dictionary<string, DateTime>(dated) { ["none of the tree's"] = DateTime.UtcNow },
            Links = links,
            Defined = defined,
            Configured = configured,
            Generated = generated,
            Unsaid = unsaid,
        }).Write();
        var read = BuildRecord.Parse(written);

        Assert.Equal(
            tree.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => (pair.Key, string.Join(' ', pair.Value))),
            read.Tree!.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => (pair.Key, string.Join(' ', pair.Value))));
        Assert.Equal(links.OrderBy(pair => pair.Key, StringComparer.Ordinal), read.Links.OrderBy(pair => pair.Key, StringComparer.Ordinal));
        Assert.Equal(defined.OrderBy(pair => pair.Key, StringComparer.Ordinal), read.Defined.OrderBy(pair => pair.Key, StringComparer.Ordinal));
        Assert.Equal(configured.OrderBy(pair => pair.Key, StringComparer.Ordinal), read.Configured!.OrderBy(pair => pair.Key, StringComparer.Ordinal));
        Assert.Equal(generated.OrderBy(pair => pair.Key, StringComparer.Ordinal), read.Generated.OrderBy(pair => pair.Key, StringComparer.Ordinal));
        Assert.Equal(unsaid, read.Unsaid);
        Assert.Equal(dated, read.Dated);
        Assert.All(["@x ", " "], date => Assert.Empty(BuildRecord.Parse(written.Replace($"unsaid abc@{unsaid.Values.Single().LastWriteTimeUtc.Ticks} ", "unsaid abc" + date, StringComparison.Ordinal)).Unsaid));
        Assert.Empty(BuildRecord.Parse(record.Write()).Generated);
        Assert.Empty(BuildRecord.Parse(record.Write()).Unsaid);
        Assert.Empty(BuildRecord.Parse((record with { Tree = new Dictionary<string, IReadOnlyList<long>>() }).Write()).Tree!);
        Assert.Empty(BuildRecord.Parse((record with { Configured = empty }).Write()).Configured!);
        Assert.Null(BuildRecord.Parse(record.Write()).Tree);
        Assert.Null(BuildRecord.Parse(record.Write()).Configured);
        Assert.Null(BuildRecord.Parse(written[..(written.LastIndexOf("\nfile ", StringComparison.Ordinal) + 1)]).Tree);
        Assert.Null(BuildRecord.Parse(written.Replace("file 0,7@", "file 0,-7@", StringComparison.Ordinal)).Tree);
        Assert.Empty(BuildRecord.Parse(written.Replace("file 0,7@", "file 0,7@x", StringComparison.Ordinal)).Dated);
        Assert.Null(BuildRecord.Parse(written[..(written.LastIndexOf("\nread ", StringComparison.Ordinal) + 1)]).Configured);

        var earlier = BuildRecord.Parse("clean\nx86_64-gcc-debug\nin abc123 src/app.cpp\n");

        Assert.Null(earlier.Tree);
        Assert.Empty(earlier.Links);
        Assert.Empty(earlier.Defined);
    }

    /// <summary>
    /// Any name comes back as it was, whatever it is the name of: with a line's end in it, or as one that has it is spelt.
    /// Each other is written as it is, as an earlier version reads it.
    /// </summary>
    [Theory]
    [InlineData("a b/100%.txt", "a b/100%.txt")]
    [InlineData("a\"b%0A.txt", "a\"b%0A.txt")]
    [InlineData("a\nb", "\"a%0Ab")]
    [InlineData("Icon\r", "\"Icon%0D")]
    [InlineData("\r\n%0A%25", "\"%0D%0A%250A%2525")]
    [InlineData("\"quoted", "\"\"quoted")]
    [InlineData("\"", "\"\"")]
    public void AName_ComesBackAsItWas(string name, string spelt)
    {
        var hashes = new Dictionary<string, string> { [name] = "abc" };
        var written = new Dictionary<string, DateTime> { [name] = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc) };
        var record = new BuildRecord(null, "v", new WrittenFile(name, written[name]), hashes, written)
        {
            Given = hashes,
            Tree = new Dictionary<string, IReadOnlyList<long>> { [name] = [3] },
            Dated = written,
            Links = hashes,
            Defined = hashes,
            Configured = hashes,
            Generated = hashes,
            Unsaid = new Dictionary<string, HeldContent> { [name] = new("abc", written[name]) },
        };
        var text = record.Write();
        var read = BuildRecord.Parse(text);

        Assert.Equal(name, read.Newest?.Path);
        Assert.All([read.Contents, read.Given, read.Links, read.Defined, read.Configured!, read.Generated], one => Assert.Equal(hashes, one));
        Assert.Equal(record.Unsaid, read.Unsaid);
        Assert.All([read.Written, read.Dated], one => Assert.Equal(written, one));
        Assert.Equal([name], read.Tree!.Keys);
        Assert.Contains($"\nin abc {spelt}\n", text, StringComparison.Ordinal);
    }

    /// <summary>What the harness keeps in directories of its own in a build directory is told from what a build left, by their names whole.</summary>
    [Theory]
    [InlineData(".harness-witness", true)]
    [InlineData(".harness-witness/witness.targets", true)]
    [InlineData(".harness-witness\\a\\made\\b.txt", true)]
    [InlineData(".harness-builds/a.json", true)]
    [InlineData(".harness-buildsome/a", false)]
    [InlineData(".harness-witnesses/a", false)]
    [InlineData("bin/.harness-witness/a", false)]
    [InlineData(".harness-build", false)]
    public void WhatTheHarnessKeeps_IsToldFromWhatABuildLeft(string below, bool held) => Assert.Equal(held, BuildRecord.Holds(below));

    /// <summary>
    /// What one project's build came to comes back as written, for that project in any case and no other; none is there
    /// until it is written, one not finished says nothing of how it ended, and one cut short says nothing at all. A link in
    /// its place is never written through.
    /// </summary>
    [Fact]
    public void WhatAProjectsBuildCameTo_ReadsBackAsWritten_ForThatProjectAlone()
    {
        using var temp = new TempDirectory();
        var fileSystem = new HarnessFactory().FileSystem;
        var directory = temp.Combine("build", "v");
        var given = new Dictionary<string, string> { ["the variable 'A B'"] = "abc", [BuildProof.Asked] = "def" };
        var defined = new Dictionary<string, string> { ["tests/a b/CMakeLists.txt"] = "123" };

        BuildProof? Of(string project) => BuildProof.Of(fileSystem, temp.Path, directory, project);

        Assert.Null(Of("main"));

        new BuildProof("Main", given).Write(fileSystem, temp.Path, directory);

        var begun = Of("main")!;

        Assert.Equal((null, null), (begun.Verdict, begun.Defined));
        Assert.Equal(given.OrderBy(pair => pair.Key), begun.Given.OrderBy(pair => pair.Key));
        Assert.Null(Of("other"));

        (begun with { Verdict = "build directory busy", Defined = defined }).Write(fileSystem, temp.Path, directory);

        Assert.Equal("build directory busy", Of("MAIN")!.Verdict);
        Assert.Equal(defined, Of("main")!.Defined);

        var file = Assert.Single(Directory.GetFiles(Path.Combine(directory, BuildProof.DirectoryName)));
        var text = File.ReadAllText(file);

        File.WriteAllText(file, text[..(text.Length / 2)]);
        Assert.Null(Of("main"));

        var users = temp.WriteFile("users.json", text);

        File.Delete(file);
        TestLinks.OrSkip(() => File.CreateSymbolicLink(file, users));
        Assert.Null(Of("main"));
        begun.Write(fileSystem, temp.Path, directory);
        Assert.Equal(text, File.ReadAllText(users));
        Assert.NotNull(Of("main"));
    }

    /// <summary>
    /// A record 0.5.8 wrote: its mark, its variant and a fingerprint line per input, nothing newer. It
    /// reads as a build that never said it finished, with nothing recorded of when its inputs were written.
    /// </summary>
    [Fact]
    public void ARecordAnEarlierVersionWrote_ReadsAsItMeant()
    {
        var read = BuildRecord.Parse("clean\nx86_64-gcc-debug\nin abc123 src/app.cpp\nin def456 VERSION\n");

        Assert.Null(read.Unordered);
        Assert.Equal("x86_64-gcc-debug", read.Variant);
        Assert.Null(read.Newest);
        Assert.Equal("abc123", read.Contents["src/app.cpp"]);
        Assert.Equal("def456", read.Contents["VERSION"]);
        Assert.Empty(read.Written);
    }

    /// <summary>
    /// A record an earlier version marked unordered said so and never why, and still starts the next
    /// build from clean, saying that much.
    /// </summary>
    [Fact]
    public void ARecordAnEarlierVersionMarkedUnordered_IsUnordered_WithoutAReason()
    {
        var read = BuildRecord.Parse("clock-stepped\r\nx86_64-gcc-debug\r\nin abc123 src/app.cpp\r\n");

        Assert.Equal(BuildRecord.Unexplained, read.Unordered);
        Assert.Equal("x86_64-gcc-debug", read.Variant);
    }

    /// <summary>
    /// Written so an earlier version still reads it: an unordered record keeps the mark 0.5.8 looks for on
    /// its first line, and each input's fingerprint is the line it always was.
    /// </summary>
    [Fact]
    public void AnUnorderedRecord_KeepsTheWordsAnEarlierVersionReads()
    {
        var lines = new BuildRecord(
                "a clock step: the previous build's 'build' phase spanned one",
                "x86_64-gcc-debug",
                new WrittenFile("bin/app", DateTime.UtcNow),
                new Dictionary<string, string> { ["src/app.cpp"] = "abc123" },
                new Dictionary<string, DateTime> { ["src/app.cpp"] = DateTime.UtcNow })
            .Write()
            .Split('\n');

        Assert.Equal("clock-stepped", lines[0]);
        Assert.Contains("in abc123 src/app.cpp", lines);
    }

    /// <summary>
    /// A first line saying neither mark - a record from a later version, or one damaged - is read as
    /// unordered, which costs one clean rebuild and nothing else; and is never said, for what wrote it
    /// can be anything.
    /// </summary>
    [Theory]
    [InlineData("from-the-future\nx86_64-gcc-debug\nin abc123 src/app.cpp\n")]
    [InlineData("")]
    public void AFirstLineSayingNeither_IsUnordered(string text)
        => Assert.Equal(
            "an unreadable record: its first line says neither that the previous build can be ordered nor that it cannot",
            BuildRecord.Parse(text).Unordered);

    /// <summary>
    /// Nothing is read as a record through a link, of which some would be said, nor where it holds what no path can: there
    /// is no record then, though a file's own text is one.
    /// </summary>
    [Fact]
    public void ALink_OrWhatNoPathHolds_IsNoRecord()
    {
        using var temp = new TempDirectory();
        var fileSystem = new HarnessFactory().FileSystem;
        const string Text = "clean\nx86_64-gcc-debug\nin abc123 src/app.cpp\n";
        var record = temp.WriteFile(BuildRecord.FileName, Text);

        Assert.Equal("x86_64-gcc-debug", BuildRecord.VariantIn(fileSystem, temp.Path));

        File.WriteAllText(record, Text.Replace("app", "a\0pp", StringComparison.Ordinal));
        Assert.Null(BuildRecord.In(fileSystem, temp.Path));

        File.Delete(record);
        Assert.Null(BuildRecord.In(fileSystem, temp.Path));

        TestLinks.OrSkip(() => File.CreateSymbolicLink(record, temp.WriteFile("users.txt", Text)));
        Assert.Null(BuildRecord.In(fileSystem, temp.Path));
    }
}
