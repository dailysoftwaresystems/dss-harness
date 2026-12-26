using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.Orchestration;

namespace DssHarness.Tests;

/// <summary>What a bind of Python keeps, as a record and the lines after it.</summary>
public sealed class PythonBindRecordTests
{
    /// <summary>
    /// A line says what one bind left otherwise and nothing that stayed: each list's new, moved and gone things, a project that came or went, and what is in no list; the lines after a
    /// record leave the very record they were made of. Red where a list is left out of either.
    /// </summary>
    [Fact]
    public void TheLinesAfterARecord_LeaveWhatTheLastBindKept()
    {
        var first = Record(("app", Project("1", "a", "b")), ("lib", Project("1", "c")));
        PythonBindRecord[] next =
        [
            Record(("app", Project("2", "b", "d")), ("lib", first.Projects["lib"])),
            Record(("app", Project("2", "b", "d") with { Untold = "it does not say", Cached = false })) with { Broken = new Dictionary<string, string> { ["lib"] = "broken" } },
            Record(("app", Project("2", "b", "d") with { Files = new Dictionary<string, PythonReadFile> { ["b"] = new() { Blob = "3" } } }), ("new", Project("1", "e"))),
        ];
        var (lines, last) = (new List<PythonBindChange>(), first);

        foreach (var record in next)
        {
            lines.Add(record.Since(last, "journal"));
            Assert.Null(lines[^1].Problem());
            last = record;
        }

        Assert.Equal(["app"], lines[0].Put.Keys);
        Assert.Equal(["d"], lines[0].Put["app"].Put.Others.Keys);
        Assert.Equal(["b", "d"], lines[0].Put["app"].Put.Blobs.Keys.Order(StringComparer.Ordinal));
        Assert.All(["blobs", "facts", "others", "tests", "given", "checked", "modules", "unparsed"], list => Assert.Equal(["a"], lines[0].Put["app"].Gone![list]));
        Assert.Equal(["lib"], lines[1].Removed);
        Assert.Equal(0, lines[1].Put["app"].Put.Size);

        var left = JournalLines.Replayed(first with { Journal = "journal" }, [.. lines.Select(Read)], out var problem);
        Assert.Null(problem);
        Assert.Equal(Said(last), Said(left));
        Assert.Null(left.Problem());
        Assert.Empty(last.Since(last, "journal").Put);

        static PythonBindChange Read(PythonBindChange line) => System.Text.Json.JsonSerializer.Deserialize<PythonBindChange>(System.Text.Json.JsonSerializer.Serialize(line))!;

        static string Said(PythonBindRecord record) => string.Join('\n', record.Broken.Select(one => $"{one}").Concat(record.Projects.OrderBy(project => project.Key, StringComparer.Ordinal).Select(project => $"{project.Key} {project.Value.Checker} {project.Value.Untold} {project.Value.Cached} " + string.Join(' ',
            new[]
            {
                Each(project.Value.Blobs, one => one), Each(project.Value.Facts, one => one.Of), Each(project.Value.Others, one => one), Each(project.Value.Tests, one => one.Key), Each(project.Value.Files, one => one.Blob), Each(project.Value.Given, one => one),
                Each(project.Value.Checked, one => one.Key), Each(project.Value.Modules, one => one.Stamp), Each(project.Value.Unparsed, one => one),
            }))));

        static string Each<T>(IReadOnlyDictionary<string, T>? list, Func<T, string> of) => list is null ? "none" : $"[{string.Join(' ', list.OrderBy(one => one.Key, StringComparer.Ordinal).Select(one => $"{one.Key}={of(one.Value)}"))}]";
    }

    /// <summary>A project what is otherwise of which is said, and that is not there, is no line of the record.</summary>
    [Fact]
    public void ALineOfAProjectThatIsNotThere_IsRefused()
    {
        var line = Record(("app", Project("2", "a"))).Since(Record(("app", Project("1", "a"))), "journal");
        _ = JournalLines.Replayed(Record() with { Journal = "journal" }, [line], out var problem);
        Assert.Equal("its journal's line 1: it says what is otherwise of the project at 'app', which is not there", problem);
    }

    /// <summary>Many lines are taken on in steps as many as what they hold and what the record does once, not the record again for each.</summary>
    [Fact]
    public void ManyLines_AreTakenOnInStepsLinearInWhatTheyHold()
        => LinearWork.HoldsAtAnyWidth(size =>
        {
            var first = Record(("app", Project("1", [.. Enumerable.Range(0, size).Select(at => $"f{at}")]))) with { Journal = "journal" };
            var lines = Enumerable.Range(0, size).Select(at => new PythonBindChange("journal", new Dictionary<string, PythonProjectChange> { ["app"] = new(Project("2", $"f{at}"), new Dictionary<string, IReadOnlyList<string>>()) }, [], new Dictionary<string, string>(), JournalLines.MadeName())).ToList();
            return () => Assert.All(JournalLines.Replayed(first, lines, out _).Projects["app"].Facts.Values, facts => Assert.Equal("2", facts.Of));
        });

    private static PythonBindRecord Record(params (string Folder, PythonBoundProject Project)[] projects) => new() { Projects = projects.ToDictionary(one => one.Folder, one => one.Project, StringComparer.Ordinal) };

    /// <summary>A project that holds each of <paramref name="files"/> in every list, as <paramref name="held"/> but for the module another project's is.</summary>
    private static PythonBoundProject Project(string held, params string[] files)
    {
        return new()
        {
            Checker = "mypy",
            Configuration = "mypy.ini",
            Blobs = Each(held),
            Facts = Each(new PythonFileFacts { Of = held }),
            Others = Each("module"),
            Tests = Each(new PythonTestFile { Key = held }),
            Given = Each(held),
            Checked = Each(new PythonCheckedFile { Key = held }),
            Modules = Each(new MypyCheckedModule { Path = "a.py", Stamp = held }),
            Unparsed = Each(held),
        };

        Dictionary<string, T> Each<T>(T value) => files.ToDictionary(file => file, _ => value, StringComparer.Ordinal);
    }
}
