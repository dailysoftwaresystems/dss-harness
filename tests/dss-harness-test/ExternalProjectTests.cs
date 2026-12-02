using DssHarness.Core.Build;

namespace DssHarness.Tests;

/// <summary>Which projects ExternalProject builds in a build directory, read from what CMake writes there.</summary>
public sealed class ExternalProjectTests
{
    /// <summary>
    /// Each has the directories its <c>-mkdirs.cmake</c> names, in order, whole and in any spelling of the separator, and
    /// the files that say it is configured, or built: in a directory of its own, or, where a generator builds several
    /// configurations, in one of each below that. Another project's, or a file of that name elsewhere, is none of its own.
    /// What its steps make is in each of its own but that of its sources, and in that too where nothing is in the one it is
    /// said to be built in, as it is built there then.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EachProject_HasItsDirectories_AndWhatSaysItIsConfigured_OrBuilt(bool sourceApart)
    {
        using var temp = new TempDirectory();
        var one = Project(temp, "one", sourceApart);
        var two = Project(temp, "two", sourceApart, "Debug", "Release");
        var built = new[] { "Debug", "Release" }.Select(configuration => temp.WriteFile(Path.Combine("two-prefix", "src", "two-stamp", configuration, "two-build"))).ToList();
        string[] files = [.. one, .. two, .. built, temp.WriteFile(Path.Combine("one-prefix", "src", "one-build", "a", "b.o")), temp.WriteFile(Path.Combine("elsewhere", "two-build")), temp.WriteFile(Path.Combine("elsewhere", "one-configure")), temp.WriteFile(Path.Combine("one-prefix", "src", "one-stamp", "a", "b", "one-configure"))];

        var found = Among(files);

        Assert.Equal(["one", "two"], found.Select(project => project.Name));
        Assert.Equal(Directories(temp, "one"), found[0].Directories);
        Assert.Equal((temp.Combine("one source"), temp.Combine("one-prefix", "src", "one-build")), (found[0].Source, found[0].Binary));
        Assert.Equal(Directories(temp, "one").Skip(1).Take(4), found[0].Kept);
        Assert.Equal(temp.Combine("two source"), found[1].Binary);
        Assert.Equal(Directories(temp, "two").Skip(1).Take(4).Append(temp.Combine("two source")), found[1].Kept);
        Assert.Equal([one[1]], found[0].Configured);
        Assert.Equal(two.Skip(1), found[1].Configured);
        Assert.Equal([one[0], two[0]], found.Select(project => project.Said));
        Assert.Empty(found[0].Built);
        Assert.Equal(built, found[1].Built);
    }

    /// <summary>One whose configure failed, or never ran, is among them: the next build configures it, over the cache it has.</summary>
    [Fact]
    public void OneThatIsNotConfigured_IsAmongThem()
    {
        using var temp = new TempDirectory();
        var found = Assert.Single(Among(Project(temp, "one", sourceApart: true)[..1]));

        Assert.Equal("one", found.Name);
        Assert.Equal(temp.Combine("one-prefix", "src", "one-stamp"), found.Directories[^1]);
        Assert.Empty(found.Configured);
    }

    /// <summary>
    /// Where a project is built is told by what its steps run, whether they have yet or not: each first goes there, as a
    /// shell's, cmd's or nmake's way is, and the list of its directories has another where that is its sources. Where none
    /// says one that is there, whole, it is the one that is listed.
    /// </summary>
    [Theory]
    [InlineData("C:\\WINDOWS\\system32\\cmd.exe /C \"cd /D \"{0}\" && \"C:\\cmake.exe\" --build .\"", "-build", true)]
    [InlineData("\tcd /d \"{0}\" && cmake --build .\n\tcd /d \"C:\\\" && cmake -E touch a", "-configure", true)]
    [InlineData("cd {1} && /usr/bin/cmake --build .", "-configure", true)]
    [InlineData("\techo a\n\tcd {1}\n\tcmake --build .\n\tcd /", "-build", true)]
    [InlineData("cd \"{0}\" && a", "-install", false)]
    [InlineData("cd \"{0}/none\" && a", "-build", false)]
    [InlineData("cd built && a", "-build", false)]
    [InlineData("abcd \"{0}\" && a", "-build", false)]
    public void WhereItIsBuilt_IsToldByWhatItsStepsRun(string recipe, string step, bool told)
    {
        using var temp = new TempDirectory();
        var built = Directory.CreateDirectory(temp.Combine("built in it")).FullName;
        var listed = temp.Combine("one-prefix", "src", "one-build");
        var says = string.Format(System.Globalization.CultureInfo.InvariantCulture, recipe, built, built.Replace(" ", "\\ ", StringComparison.Ordinal));
        var stamp = temp.Combine("one-prefix", "src", "one-stamp", "one" + step);
        var mkdirs = Project(temp, "one", sourceApart: true)[0];
        var other = temp.WriteFile(Path.Combine("one-prefix", "src", "one-build", "a.o"));

        // What a name that is not whole would be, from beside what says that the project is there.
        Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(mkdirs)!, "built"));

        foreach (var files in new[] { [mkdirs, other], new[] { mkdirs, other, temp.WriteFile(Path.GetRelativePath(temp.Path, stamp)) } })
        {
            var found = Assert.Single(Among(files, file => file == stamp ? says : null));

            Assert.Equal(told ? built : listed, found.Binary);
            Assert.Equal(told ? [.. Directories(temp, "one").Skip(1).Take(4), built] : Directories(temp, "one").Skip(1).Take(4), found.Kept);
        }
    }

    /// <summary>
    /// Where a generator builds several configurations, what each runs says where the project is built, by what records it:
    /// its configure, and its build.
    /// </summary>
    [Theory]
    [InlineData("configure")]
    [InlineData("build")]
    public void WhereItIsBuilt_IsToldOfAConfiguration(string step)
    {
        using var temp = new TempDirectory();
        var built = Directory.CreateDirectory(temp.Combine("built")).FullName;
        var mkdirs = Project(temp, "one", sourceApart: true)[0];
        var stamp = temp.WriteFile(Path.Combine("one-prefix", "src", "one-stamp", "Debug", "one-" + step));

        Assert.Equal(built, Assert.Single(Among([mkdirs, stamp], file => file == stamp ? $"cd \"{built}\" && a" : null)).Binary);
    }

    /// <summary>
    /// Which directory is which is told by their order alone. So where one of the first is missing, or can be no directory,
    /// none is known, and each file that says one of that name is configured, or built, can be its own; one after them says
    /// nothing; and so where it names none, whatever else it says.
    /// </summary>
    [Theory]
    [InlineData("SAIBN", true)]
    [InlineData("SAIB", false)]
    [InlineData("SA\0IBN", false)]
    [InlineData("SAIBNx\0y", true)]
    [InlineData("", false)]
    public void ItsDirectories_AreToldByTheirOrder(string names, bool told)
    {
        using var temp = new TempDirectory();
        var first = names.Split('x');
        var said = names.Length == 0 ? [] : first[0].Split('\0') is [var before, var after]
            ? [.. before.Select(one => $"{one}"), "\0", .. after[1..].Select(one => $"{one}")]
            : first[0].Select(one => $"{one}").Concat(first.Skip(1)).ToList();
        var file = temp.WriteFile("one-mkdirs.cmake", $"{(names.Length == 0 ? "if(NOT EXISTS)\n" : string.Empty)}file(MAKE_DIRECTORY {string.Join(' ', said.Select(one => $"\"{temp.Combine(one).Replace('\\', '/')}\""))})");
        var elsewhere = temp.WriteFile(Path.Combine("elsewhere", "one-build"));
        var found = Assert.Single(Among([file, elsewhere]));

        Assert.Equal(told ? [temp.Combine("S"), temp.Combine("A"), temp.Combine("I"), temp.Combine("B"), temp.Combine("N")] : [], found.Directories);
        Assert.Equal((told ? temp.Combine("S") : null, told ? temp.Combine("S") : null), (found.Source, found.Binary));
        Assert.Equal(told ? temp.Combine("A") : null, Assert.Single(Among([file, elsewhere, temp.WriteFile(Path.Combine("A", "made"))])).Binary);
        Assert.Equal(told ? [] : [elsewhere], found.Built);
    }

    /// <summary>
    /// An older CMake leaves no <c>-mkdirs.cmake</c>: what its rules run to make a project's directories names them, in the
    /// same order. Where they do not, one whose files say that they are made and that it is configured and built, all in
    /// one directory, is a project whose directories nothing says; and a file with one of those names alone is none. Where
    /// the rules name some, it is one though it is not configured, and is built where its steps go, though none has run.
    /// Measured with CMake 3.22.1.
    /// </summary>
    [Fact]
    public void OneOfAnOlderCMake_IsToldByWhatMakesItsDirectories()
    {
        using var temp = new TempDirectory();
        var stamps = temp.Combine("one-prefix", "src", "one-stamp");
        string[] all = [.. new[] { "mkdir", "configure", "build", "install" }.Select(step => temp.WriteFile(Path.Combine("one-prefix", "src", "one-stamp", "one-" + step)))];
        string[] debug = [.. new[] { "mkdir", "configure", "build" }.Select(step => temp.WriteFile(Path.Combine("one-prefix", "src", "one-stamp", "Debug", "one-" + step)))];
        string[] others =
        [
            temp.WriteFile(Path.Combine("a", "none-mkdir")),
            temp.WriteFile(Path.Combine("a", "none-configure")),
            temp.WriteFile(Path.Combine("b", "none-build")),
            temp.WriteFile(Path.Combine("c", "more-mkdir")),
            temp.WriteFile(Path.Combine("c", "more-build")),
        ];

        string Recipe(string quote, string space) => string.Join(
            " && ",
            Directories(temp, "one").Select(directory => $"/usr/bin/cmake -E make_directory {quote}{directory.Replace('\\', '/').Replace(" ", space, StringComparison.Ordinal)}{quote}")
                .Append($"/usr/bin/cmake -E touch {quote}{stamps}/one-mkdir{quote}"));

        foreach (var recipe in new[] { Recipe("\"", " "), Recipe(string.Empty, "\\ ") })
        {
            var found = Assert.Single(Among([.. all, .. others], file => file == all[0] ? recipe : null));

            Assert.Equal(Directories(temp, "one"), found.Directories);
            Assert.Equal(("one", all[0]), (found.Name, found.Said));
            Assert.Equal((all[1], all[2]), (Assert.Single(found.Configured), Assert.Single(found.Built)));
            Assert.Equal(Directories(temp, "one"), Assert.Single(Among([all[0]], _ => recipe)).Directories);
            Assert.Equal(stamps, Assert.Single(Among([all[0]], file => file == all[0] ? recipe : file == all[2] ? $"cd \"{stamps}\" && a" : null)).Binary);
        }

        var untold = Among([.. all, .. debug, .. others]);

        Assert.Equal([(all[0], all[1], all[2]), (debug[0], debug[1], debug[2])], untold.Select(project => (project.Said, project.Configured[0], project.Built[0])));
        Assert.All(untold, project => Assert.Equal((null, null, 0, 0), (project.Source, project.Binary, project.Directories.Count, project.Kept.Count())));
        Assert.Empty(Among([.. others, all[0]], _ => "/usr/bin/cmake -E make_directory /a"));
    }

    /// <summary>
    /// One that a newer CMake's <c>-mkdirs.cmake</c> says is that one alone, though what says it is built is there as an
    /// older's leaves it; one of that name elsewhere is another.
    /// </summary>
    [Fact]
    public void OneThatIsSaidByBoth_IsOne()
    {
        using var temp = new TempDirectory();
        string[] files =
        [
            .. Project(temp, "one", sourceApart: true),
            temp.WriteFile(Path.Combine("one-prefix", "src", "one-stamp", "one-mkdir")),
            temp.WriteFile(Path.Combine("one-prefix", "src", "one-stamp", "one-build")),
        ];

        Assert.Equal(files[0], Assert.Single(Among(files, _ => "cmake -E make_directory /a")).Said);

        string[] elsewhere = [.. new[] { "mkdir", "configure", "build" }.Select(step => temp.WriteFile(Path.Combine("elsewhere", "one-" + step)))];

        Assert.Equal([files[0], elsewhere[0]], Among([.. files, .. elsewhere]).Select(project => project.Said));
    }

    private static IReadOnlyList<ExternalProject> Among(IReadOnlyCollection<string> files, Func<string, string?>? recipeOf = null)
        => ExternalProject.Among(new HarnessFactory().FileSystem, files, StringComparer.Ordinal, recipeOf ?? (_ => null));

    /// <summary>The directories that CMake makes for a project, in order.</summary>
    private static string[] Directories(TempDirectory temp, string name)
        =>
        [
            temp.Combine(name + " source"),
            temp.Combine(name + "-prefix", "src", name + "-build"),
            temp.Combine(name + "-prefix"),
            temp.Combine(name + "-prefix", "tmp"),
            temp.Combine(name + "-prefix", "src", name + "-stamp"),
            temp.Combine(name + "-prefix", "src"),
            temp.Combine(name + "-prefix", "src", name + "-stamp"),
        ];

    /// <summary>
    /// What CMake writes of a project: the file that makes its directories, and then each one that says it is configured.
    /// From 4.0 that of its sources is made apart, and only where it is not there.
    /// </summary>
    private static string[] Project(TempDirectory temp, string name, bool sourceApart, params string[] configurations)
    {
        var directories = Directories(temp, name).Select(directory => $"\"{directory.Replace('\\', '/')}\"").ToList();

        return
        [
            temp.WriteFile(
                Path.Combine(name + "-prefix", "tmp", name + "-mkdirs.cmake"),
                $$"""
                # What CMake writes
                {{(sourceApart ? $"if(NOT EXISTS {directories[0]})\n  file(MAKE_DIRECTORY {directories[0]})\nendif()" : "file(MAKE_DIRECTORY " + directories[0] + ")")}}
                file(MAKE_DIRECTORY
                  {{string.Join("\n  ", directories.Skip(1)).Replace("-build\"", "-build/\"", StringComparison.Ordinal)}}
                )
                set(configSubDirs {{string.Join(';', configurations)}})
                foreach(subDir IN LISTS configSubDirs)
                  file(MAKE_DIRECTORY "relative/${subDir}")
                endforeach()
                """),
            .. configurations.DefaultIfEmpty(string.Empty).Select(configuration => temp.WriteFile(Path.Combine(name + "-prefix", "src", name + "-stamp", configuration, name + "-configure"))),
        ];
    }
}
