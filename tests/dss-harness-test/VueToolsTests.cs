using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;

namespace DssHarness.Tests;

/// <summary>The Vue tools a project has installed are found where Node finds them, and refused, with how to mend it, where they cannot be asked (<see cref="VueToolsFinder"/>); and what they make is led back to a component's file (<see cref="VueMade"/>).</summary>
public sealed class VueToolsTests : IDisposable
{
    private readonly TempDirectory _tree = new();
    private readonly IFileSystem _files = new HarnessFactory().FileSystem;

    public void Dispose() => _tree.Dispose();

    /// <summary>The project's own, with its own TypeScript, before the workspace's.</summary>
    [Fact]
    public void TheNearestInstalled_IsTheProjects()
    {
        Install("node_modules/@vue/language-core", "3.1.0");
        Install("node_modules/typescript", "6.0.3");
        Install("web/node_modules/@vue/language-core", "3.4.4");
        Install("web/node_modules/typescript", "5.9.2");

        Assert.Equal(new VueTools("3.4.4", Real("web/node_modules/@vue/language-core"), Real("web/node_modules/typescript"), "5.9.2"), Find("web").Tools);
        Assert.Equal(new VueTools("3.1.0", Real("node_modules/@vue/language-core"), Real("node_modules/typescript"), "6.0.3"), Find("other/src").Tools);
    }

    /// <summary>
    /// A package manager that lays out what the project names alone keeps the tools beside what brings them: found through that package's link, with
    /// the TypeScript that stands beside them where the project's own is one Node loads no compiler of.
    /// </summary>
    [Fact]
    public void ToolsAPackageBrings_AreFoundBesideIt_WithATypeScriptNodeLoads()
    {
        const string Store = "node_modules/.pnpm/vue-tsc@3.4.4/node_modules";
        Install($"{Store}/vue-tsc", "3.4.4");
        Install($"{Store}/@vue/language-core", "3.4.4");
        Install($"{Store}/typescript", "6.0.3");
        Install("node_modules/typescript", "7.0.2");
        TestLinks.DirectoryLink(_tree.Combine("node_modules", "vue-tsc"), _tree.Combine([.. Store.Split('/'), "vue-tsc"]));

        Assert.Equal(new VueTools("3.4.4", Real($"{Store}/@vue/language-core"), Real($"{Store}/typescript"), "6.0.3"), Find(string.Empty).Tools);
    }

    /// <summary>Tools before version 2.2, tools with no TypeScript, and with version 7 alone, are none to ask, each with what mends it.</summary>
    [Theory]
    [InlineData("2.1.10", "6.0.3", "are 2.1.10, and the graph asks version 2.2 or later - install them as the project does, as with 'npm install --save-dev vue-tsc'")]
    [InlineData("3.4.4", null, "find no TypeScript to read a component's script with - install it as the project does, as with 'npm install --save-dev typescript'")]
    [InlineData("3.4.4", "7.0.2", "read a component's script with a TypeScript that Node loads, which 7.0.2 is not - install version 6 as the project's 'typescript', as with 'npm install --save-dev typescript@6'")]
    public void ToolsThatCannotBeAsked_AreNone_AndSayWhatMendsIt(string version, string? typescript, string said)
    {
        Install("node_modules/@vue/language-core", version);

        if (typescript is not null)
        {
            Install("node_modules/typescript", typescript);
        }

        var found = Find(string.Empty);

        Assert.Null(found.Tools);
        Assert.EndsWith(said, found.Missing, StringComparison.Ordinal);
    }

    /// <summary>
    /// A character of the file is each place the tools write it, the innermost first, and one of what they make stands where the file writes it: at its
    /// own offset, a name written another way by its beginning, one in quotes past them, the module and its default export where the component does, and the rest nowhere.
    /// </summary>
    [Fact]
    public void APlace_IsLedToWhatIsMade_AndBack()
    {
        const string Made = "head name; const x = lineItem; name; ({ 'wide': 1 }); export default x;";
        var made = new VueMade(".ts", Made, [new(100, 30, 5, 24), new(110, 9, 21, 8), new(100, 4, 31, 4), new(200, 4, Made.IndexOf("wide", StringComparison.Ordinal), 4)]);

        Assert.Equal([31, 5], made.MadeOf(100));
        Assert.Equal([21, 15], made.MadeOf(110));
        Assert.Equal([26], made.MadeOf(121));
        Assert.Empty(made.MadeOf(99));
        Assert.Empty(made.MadeOf(130));

        Assert.Equal(100, made.WrittenOf(5));
        Assert.Equal(110, made.WrittenOf(21));
        Assert.Equal(102, made.WrittenOf(33));
        Assert.Equal(200, made.WrittenOf(Made.IndexOf("'wide", StringComparison.Ordinal)));
        Assert.Equal(0, made.WrittenOf(0));
        Assert.Equal(0, made.WrittenOf(Made.IndexOf("export", StringComparison.Ordinal)));
        Assert.Null(made.WrittenOf(1));

        var second = new VueMade(".ts", "setup() {\nreturn {\ntotal: total as typeof total,\nother: more as typeof more,\n", []);
        Assert.Equal(second.Text.IndexOf("total as", StringComparison.Ordinal), second.ValueOf(second.Text.IndexOf("total:", StringComparison.Ordinal)));
        Assert.Null(second.ValueOf(second.Text.IndexOf("other", StringComparison.Ordinal)));
    }

    /// <summary>Each place is found in as many steps whatever stands beside it.</summary>
    [Fact]
    public void APlace_IsFoundWithoutPassingThoseBesideIt()
    {
        var made = new VueMade(".ts", new string('x', 40_000), [.. Enumerable.Range(0, 10_000).Select(at => new VuePlace(at * 4, 3, 39_996 - (at * 4), 3))]);

        Assert.InRange(DssHarness.Core.Work.Counted(() => Assert.Equal([19_997], made.MadeOf(20_001))), 1, 4);
    }

    private VueFound Find(string folder)
    {
        var compilers = new TypeScriptCompilers(_files, PlatformId.Linux, PlatformNames.X64);
        return compilers.Vue.Find(_tree.Path, folder);
    }

    private string Real(string path) => _files.ResolveLinks(_tree.Combine(path.Split('/')));

    private void Install(string package, string version) => _tree.WriteFile($"{package}/package.json", $$"""{ "version": "{{version}}" }""");
}
