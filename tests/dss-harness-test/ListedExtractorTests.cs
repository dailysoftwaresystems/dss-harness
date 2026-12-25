using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>
/// The fallback, held to the contract's kit: every file no other implementation claims is listed, nothing in it read -
/// and said to be code of a language none reads, where its name or its first line says which.
/// </summary>
public sealed class ListedExtractorTests : CodeGraphExtractorContractTests<ListedExtractor>
{
    /// <inheritdoc/>
    public override IReadOnlyList<CodeGraphFixture> Fixtures { get; } =
    [
        new("LICENSE", "Permission is granted.\n\n# not read\n"),
        new("assets/notes.txt", "class Looks { void Like(); }\n"),
        new("Makefile", "all:\n\techo done\n"),
        new("tools/deploy", "#!/usr/bin/env bash\necho done\n"),
    ];

    /// <summary>Whatever a file holds, the fallback declares nothing in it: it is a node, and an agent reads it whole.</summary>
    [Fact]
    public void WhateverAFileHolds_NothingInItIsDeclared()
    {
        Assert.All(Fixtures.Take(2), fixture => Assert.Same(FileExtract.Empty, Extractor.Extract(new CodeFileInput(fixture.Path, fixture.Text))));
        Assert.All(Fixtures, fixture => Assert.Empty(Extractor.Extract(new CodeFileInput(fixture.Path, fixture.Text)).Nodes));
        Assert.True(Extractor.Claims.Fallback);
        Assert.False(Extractor.Outlines);
    }

    /// <summary>
    /// A file is code of a language none reads by its whole name, else by how its name begins and ends, else by its
    /// extension, whatever case each is in: a program's, a script's, a shader's, a build's, what code is made of, a
    /// component's, a template's, a notebook's and a test's.
    /// </summary>
    [Theory]
    [InlineData("go.mod", "Go")]
    [InlineData("go.sum", "Go")]
    [InlineData("sub/Cargo.lock", "Rust")]
    [InlineData("CMakeLists.txt", "CMake")]
    [InlineData("sub/makefile", "Make")]
    [InlineData("Makefile.am", "Make")]
    [InlineData("configure.ac", "autoconf")]
    [InlineData("Dockerfile", "Dockerfile")]
    [InlineData("Dockerfile.dev", "Dockerfile")]
    [InlineData("config.H.IN", "C or C++")]
    [InlineData("src/Main.java", "Java")]
    [InlineData("src/Main.KT", "Kotlin")]
    [InlineData("Shop.fsproj", "F#")]
    [InlineData("Shop.sln", "MSBuild")]
    [InlineData("tools/run.ps1", "PowerShell")]
    [InlineData("tools/run.cmd", "batch")]
    [InlineData("db/schema.sql", "PL/SQL or SQL")]
    [InlineData("glow.frag", "GLSL")]
    [InlineData("main.tf", "Terraform or HCL")]
    [InlineData("api.proto", "Protocol Buffers")]
    [InlineData("Names.tt", "T4")]
    [InlineData("App.svelte", "Svelte")]
    [InlineData("page.html.j2", "a template")]
    [InlineData("study.ipynb", "Jupyter notebook")]
    [InlineData("login.feature", "Gherkin")]
    public void ACodesNameOrExtension_SaysTheLanguageNothingReads(string path, string language)
        => Assert.Equal(language, Extractor.Extract(new CodeFileInput(path, "x\n")).Unread);

    /// <summary>
    /// A text, a document, data, an image, a font, a licence, a lock file, a configuration of a language the graph reads
    /// and a snapshot are no code none reads; nor is a name that only begins with a dot one with an extension, or one that
    /// holds no more than a pattern's two ends.
    /// </summary>
    [Theory]
    [InlineData("README")]
    [InlineData("LICENSE")]
    [InlineData("notes.txt")]
    [InlineData("guide.rst")]
    [InlineData("rows.csv")]
    [InlineData("settings.toml")]
    [InlineData("logo.svg")]
    [InlineData("text.woff2")]
    [InlineData("yarn.lock")]
    [InlineData("poetry.lock")]
    [InlineData("Gemfile.lock")]
    [InlineData("requirements.txt")]
    [InlineData(".babelrc")]
    [InlineData(".gitignore")]
    [InlineData("cart.test.js.snap")]
    [InlineData(".sh")]
    [InlineData("run.sh.bak")]
    [InlineData("Dockerfile.")]
    [InlineData(".h.in")]
    public void WhatIsOnlyRead_IsNoCode(string path)
        => Assert.Same(FileExtract.Empty, Extractor.Extract(new CodeFileInput(path, "text\n")));

    /// <summary>
    /// A snapshot a test runner finds by the name of its test - a name the snapshots limit lists, in any case - is data
    /// whatever its first line says: one that begins with a #! line is no code, so a change of it affects no test but those of
    /// what reads it. Red where a snapshot's first line is read for what runs it, as a script's is.
    /// </summary>
    /// <param name="path">The snapshot.</param>
    [Theory]
    [InlineData("Tests/Gen.verified.txt")]
    [InlineData("Tests/Gen.VERIFIED.TXT")]
    [InlineData("__snapshots__/cart.test.js.snap")]
    public void ASnapshot_IsNoCode_WhateverItsFirstLineSays(string path)
    {
        Assert.Same(FileExtract.Empty, Extractor.Extract(new CodeFileInput(path, "#!/bin/bash\necho made\n")));
        Assert.Equal(
            "a snapshot a test runner finds by the name of its test (.snap, *.verified.txt): data, which nothing is seen to read, whatever its first line says",
            Extractor.Help.DoesNotSee.Single(limit => limit.Name == "snapshots").Says);
    }

    /// <summary>
    /// The first line of a file whose name says nothing - with no extension, or one that says no language, as a .txt or a
    /// .conf - says what runs it: past <c>env</c>, its options and the variables it sets, whatever the program's version, and
    /// the program itself where nothing is known of it - nix by every name its package installs it under (ProgramTable's nix
    /// row). No other line says it, and none of a file whose extension says a language. Red where an extension that says no
    /// language is read as one that says none is no code.
    /// </summary>
    [Theory]
    [InlineData("tool", "#!/bin/sh\nset -e\n", "shell")]
    [InlineData("tool", "#! /usr/bin/env -S node --test\n", "JavaScript")]
    [InlineData("tool", "#!/usr/bin/env NODE_ENV=test node", "JavaScript")]
    [InlineData("tool", "#!/usr/local/bin/python3.12 -u\n", "Python")]
    [InlineData("tool", "#!/opt/shop/runs-it --fast\n", "runs-it")]
    [InlineData("tool", "#!/usr/bin/env nix-build\n", "Nix")]
    [InlineData("tool", "#!/nix/var/nix/profiles/default/bin/nix-instantiate --eval\n", "Nix")]
    [InlineData("tool", "#!/usr/bin/env nix-shell\n", "Nix")]
    [InlineData(".hook", "#!/bin/bash\n", "shell")]
    [InlineData("Makefile", "#!/bin/bash\n", "Make")]
    [InlineData("tool", "#!\n", null)]
    [InlineData("tool", "#!/usr/bin/env\n", null)]
    [InlineData("tool", "\n#!/bin/sh\n", null)]
    [InlineData("tool.txt", "#!/bin/sh\n", "shell")]
    [InlineData("site.conf", "#!/usr/bin/env python3\n", "Python")]
    [InlineData("site.conf", "listen 80;\n", null)]
    [InlineData("orders.sql", "#!/bin/sh\n", "PL/SQL or SQL")]
    [InlineData("verified.txt", "#!/bin/sh\n", "shell")]
    [InlineData(".snap", "#!/bin/sh\n", "shell")]
    public void AFirstLine_SaysWhatRunsAFileWithNoExtension(string path, string text, string? language)
        => Assert.Equal(language, Extractor.Extract(new CodeFileInput(path, text)).Unread);

    /// <summary>
    /// Nothing the fallback knows code by is another implementation's to claim, and each name, pattern, extension and
    /// program is one language's alone, which a file of it is said to be in.
    /// </summary>
    [Fact]
    public void WhatCodeIsKnownBy_IsClaimedByNoOther_AndIsOneLanguagesAlone()
    {
        static IEnumerable<string> Twice(Func<UnreadCodeLanguage, IEnumerable<string>> known)
            => UnreadCodeFiles.Languages.SelectMany(known).GroupBy(one => one, StringComparer.OrdinalIgnoreCase).Where(same => same.Count() > 1).Select(same => same.Key);

        Assert.Empty(Twice(language => language.Names));
        Assert.Empty(Twice(language => language.Patterns));
        Assert.Empty(Twice(language => language.Extensions));
        Assert.Empty(Twice(language => language.Programs));
        Assert.Empty(Twice(language => [language.Name]));
        Assert.All(UnreadCodeFiles.Languages.SelectMany(language => language.Patterns), pattern => Assert.True(pattern.Split(UnreadCodeFiles.Any).Length == 2, pattern));
        Assert.All(UnreadCodeFiles.Languages.SelectMany(language => language.Extensions), extension => Assert.True(extension.Length > 1 && extension.LastIndexOf('.') == 0, extension));

        foreach (var language in UnreadCodeFiles.Languages)
        {
            IReadOnlyList<(string Path, string Text)> files =
            [
                .. language.Names.Select(name => (name, "x\n")),
                .. language.Patterns.Select(pattern => (pattern.Replace(UnreadCodeFiles.Any, 'x'), "x\n")),
                .. language.Extensions.Select(extension => ($"x{extension}", "x\n")),
                .. language.Programs.Select(program => ("x", $"#!/bin/{program}\n")),
            ];

            Assert.NotEmpty(files);
            Assert.All(files, file => Assert.Empty(CodeGraphExtractors.OfThisBuild.ClaimantsOf(file.Path)));
            Assert.All(files, file => Assert.Equal((file.Path, language.Name), (file.Path, Extractor.Extract(new CodeFileInput(file.Path, file.Text)).Unread)));
        }
    }
}
