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
        Install("node_modules/@vue/language-core", "3.2.0");
        Install("node_modules/typescript", "6.0.3");
        Install("web/node_modules/@vue/language-core", "3.4.4");
        Install("web/node_modules/typescript", "6.0.1");

        Assert.Equal(new VueTools("3.4.4", Real("web/node_modules/@vue/language-core"), Real("web/node_modules/typescript"), "6.0.1"), Find("web").Tools);
        Assert.Equal(new VueTools("3.2.0", Real("node_modules/@vue/language-core"), Real("node_modules/typescript"), "6.0.3"), Find("other/src").Tools);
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

    /// <summary>The tools a project's <c>vue-tsc</c> loads are its own, whatever another package brought to the root: a copy below it, else what stands beside or above it. One that finds none is said.</summary>
    [Fact]
    public void ToolsTheProjectsVueTscLoads_AreItsOwn_WhateverStandsAtTheRoot()
    {
        Install("node_modules/@vue/language-core", "2.2.12");
        Install("node_modules/typescript", "6.0.3");
        Install("node_modules/vue-tsc", "3.4.4");
        Install("node_modules/vue-tsc/node_modules/@vue/language-core", "3.4.4");
        Install("web/node_modules/@vue/language-core", "3.2.0");

        VueTools own = new("3.4.4", Real("node_modules/vue-tsc/node_modules/@vue/language-core"), Real("node_modules/typescript"), "6.0.3");
        Assert.Equal(own, Find(string.Empty).Tools);
        Assert.Equal(own, Find("web").Tools);

        Install("other/node_modules/vue-tsc", "3.3.0");
        Install("other/node_modules/@vue/language-core", "3.3.0");
        Assert.Equal("3.3.0", Find("other").Tools?.Version);

        // What the project's own loads is said where it is too old, though a newer one stands nearer.
        Install("node_modules/vue-tsc/node_modules/@vue/language-core", "3.1.8");
        Assert.Contains("are 3.1.8, and the graph asks version 3.2 or later", Find("web").Missing, StringComparison.Ordinal);

        Directory.Delete(_tree.Combine("node_modules", "vue-tsc", "node_modules"), recursive: true);
        Directory.Delete(_tree.Combine("node_modules", "@vue"), recursive: true);
        Assert.Equal(
            $"the 'vue-tsc' at '{_tree.Combine("node_modules", "vue-tsc")}' finds no '@vue/language-core', which it loads - {VueToolsFinder.Installing}",
            Find(string.Empty).Missing);
    }

    /// <summary>Tools before version 3.2, tools with no TypeScript, and with another than version 6 alone, are none to ask, each with what mends it.</summary>
    [Theory]
    [InlineData("2.2.12", "6.0.3", "are 2.2.12, and the graph asks version 3.2 or later - install them as the project does, as with 'npm install --save-dev vue-tsc'")]
    [InlineData("3.1.8", "6.0.3", "are 3.1.8, and the graph asks version 3.2 or later - install them as the project does, as with 'npm install --save-dev vue-tsc'")]
    [InlineData("3.4.4", null, "find no TypeScript to read a component's script with - install it as the project does, as with 'npm install --save-dev typescript'")]
    [InlineData("3.4.4", "7.0.2", "read a component's script with TypeScript 6, which 7.0.2 is not - install it as the project's 'typescript', as with 'npm install --save-dev typescript@6'")]
    [InlineData("3.4.4", "5.9.3", "read a component's script with TypeScript 6, which 5.9.3 is not - install it as the project's 'typescript', as with 'npm install --save-dev typescript@6'")]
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
    }

    /// <summary>
    /// A component given out by another's name is given out as itself, of that one's type, each place of the text where it then stands; one that gives itself out, or whose line is in a comment,
    /// a text or another expression, is as the tools made it.
    /// </summary>
    [Theory]
    [InlineData(".ts", "import a from './a.js';\nexport default a;\nlet b;\n", "import a from './a.js';\nconst __VLS_itself = {} as typeof a; type __VLS_itself = InstanceType<typeof a>; export default __VLS_itself;\nlet b;\n")]
    [InlineData(".ts", "export default a\nconst b = 1;\n", "const __VLS_itself = {} as typeof a; type __VLS_itself = InstanceType<typeof a>; export default __VLS_itself\nconst b = 1;\n")]
    [InlineData(".js", "// b\nexport default a;\nlet b;\n", "// b\nconst __VLS_itself = /** @type {typeof a} */ ({}); /** @typedef {InstanceType<typeof a>} __VLS_itself */ export default __VLS_itself;\nlet b;\n")]
    [InlineData(".ts", "export * from './a.js';\nexport { default } from './a.js';\nlet b;\n", "export * from './a.js';\nimport __VLS_given from './a.js';\nconst __VLS_itself = {} as typeof __VLS_given; type __VLS_itself = InstanceType<typeof __VLS_given>; export default __VLS_itself;\nlet b;\n")]
    [InlineData(".ts", "export default {} as typeof a;\nlet b;\n", null)]
    [InlineData(".ts", "/*\nexport default a;\n*/ let b = `\nexport default a;\n`;\n", null)]
    [InlineData(".ts", "export default a.b;\nlet b;\n", null)]
    [InlineData(".ts", "@A\nexport default class C extends V { }\nlet b;\n", "@A\nclass C extends V { }\nlet b;\n\nconst __VLS_itself = {} as typeof C; type __VLS_itself = InstanceType<typeof C>; export default __VLS_itself;\n")]
    [InlineData(".ts", "export default @A @B.b({ c }) @(d) class C { }\nlet b;\n", "@A @B.b({ c }) @(d) class C { }\nlet b;\n\nconst __VLS_itself = {} as typeof C; type __VLS_itself = InstanceType<typeof C>; export default __VLS_itself;\n")]
    [InlineData(".ts", "export default class C { }\nlet b;\nexport default {} as typeof __VLS_export;\nb;\n", "class C { }\nlet b;\nvoid {} as typeof __VLS_export;\nb;\n\nconst __VLS_itself = {} as typeof C; type __VLS_itself = InstanceType<typeof C>; export default __VLS_itself;\n")]
    [InlineData(".ts", "export default abstract class { }\nlet b;\n", "abstract class __VLS_given { }\nlet b;\n\nconst __VLS_itself = {} as typeof __VLS_given; type __VLS_itself = InstanceType<typeof __VLS_given>; export default __VLS_itself;\n")]
    [InlineData(".js", "export default class extends V { }\nlet b;\n", "class __VLS_given extends V { }\nlet b;\n\nconst __VLS_itself = /** @type {typeof __VLS_given} */ ({}); /** @typedef {InstanceType<typeof __VLS_given>} __VLS_itself */ export default __VLS_itself;\n")]
    [InlineData(".ts", "export default a\n  .b;\n", null)]
    public void AComponentGivenOutByAnothersName_IsGivenOutAsItself(string extension, string text, string? given)
    {
        var made = VueShown.Of(extension, text, [new(100, text.Length, 0, text.Length), new(7, 0, text.LastIndexOf('b'), 0)]);

        Assert.Equal(given ?? text, made.Text);
        Assert.Equal(given is null ? null : given.IndexOf("typeof ", given.IndexOf("const __VLS_itself", StringComparison.Ordinal), StringComparison.Ordinal) + 7, made.GivesOn);
        Assert.Equal([made.Text.LastIndexOf('b')], made.MadeOf(7));
        Assert.Equal(100 + text.LastIndexOf('b'), made.WrittenOf(made.Text.LastIndexOf('b')));
        Assert.All(Enumerable.Range(0, made.Text.Length), at => Assert.True(made.WrittenOf(at) is not (>= 100 and var held) || text[held - 100] == made.Text[at]));

        // What was made so is left as it is.
        Assert.Equal(made.Text, VueShown.Of(extension, made.Text, []).Text);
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
