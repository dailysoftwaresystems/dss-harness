using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.Codebase.Pytest;

namespace DssHarness.Tests;

/// <summary>A Python project's pyproject.toml and setup.cfg, held to the contract's kit, and the rules of its own the kit does not name.</summary>
public sealed class PyprojectExtractorTests : CodeGraphExtractorContractTests<PyprojectExtractor>
{
    private const string Setuptools = """"
        [project]
        name = "shop"
        description = """
        A shop's
        cart."""
        dependencies = [
          "requests>=2",  # what it needs
        ]

        [tool.setuptools.package-dir]
        "" = "src"

        [tool.setuptools.packages.find]
        where = ["src", "./lib/"]

        [tool.pytest.ini_options]
        pythonpath = "tests/helpers"
        """";

    private const string Tools = """
        [tool.poetry]
        name = "app"
        packages = [
            { include = "app", from = "src" },
            { include = "extra" },
        ]

        [tool.hatch.build.targets.wheel]
        packages = ["lib/app", "flat"]

        [tool.pdm.build]
        package-dir = 'pdm_src'
        """;

    private const string Cfg = """
        [metadata]
        name = shop-cfg

        [options]
        package_dir =
            = src
        packages = find:

        [options.packages.find]
        where = src

        [tool:pytest]
        pythonpath = src tests
        """;

    private const string Packed = """
        [project]
        name = "tools"

        [tool.setuptools]
        package-data = { "*" = ["*.txt"], tools = ["../*.[ch]"] }

        [tool.hatch.build.targets.wheel.force-include]
        "../pkg/pyproject.toml" = "meta/project.toml"

        [tool.poetry]
        build = "../setup.cfg"
        include = [{ path = "data/*" }]
        """;

    /// <inheritdoc/>
    public override IReadOnlyList<CodeGraphFixture> Fixtures { get; } =
    [
        new("tools/pyproject.toml", Packed)
        {
            Edges =
            [
                new("pyproject:tools/pyproject.toml", "file:pkg/pyproject.toml", CodeEdgeKinds.Includes, 8, CodeConfidences.Exact),
                new("file:tools/pyproject.toml", "file:setup.cfg", CodeEdgeKinds.Imports, 11, CodeConfidences.Exact),
            ],
        },
        new("pyproject.toml", Setuptools) { Nodes = [new("pyproject:pyproject.toml", CodeNodeKinds.Project, (1, 17))] },
        new("pkg/pyproject.toml", Tools) { Nodes = [new("pyproject:pkg/pyproject.toml", CodeNodeKinds.Project, (1, 12))] },
        new("setup.cfg", Cfg) { Nodes = [new("pyproject:setup.cfg", CodeNodeKinds.Project, (1, 13))] },
        new("ci/pytest.ini", "[pytest]\naddopts = -p ci_hooks\npythonpath = helpers\n"),
        new("ci/.pytest.ini", "[pytest]\nDJANGO_SETTINGS_MODULE = site.settings\n"),
        new("ci/tox.ini", "[tox]\nenvlist = py3\n\n[pytest]\naddopts =\n    -p plugins.db\n"),
        new("ci/pytest.toml", "[pytest]\naddopts = [\"-p\", \"ci_hooks\"]\npythonpath = [\"helpers\"]\n"),
        new("ci/.pytest.toml", "[pytest]\nDJANGO_SETTINGS_MODULE = \"site.settings\"\n"),

        new("requirements.txt", "requests>=2\n-e ./pkg\n"),

        // A section pytest reads in a .cfg file alone, which says nothing in an INI file, and a testpaths entry outside the
        // configuration's directory: a change of how either is read is a change of the stored extract.
        new("lab/pytest.ini", "[tool:pytest]\npython_functions = check\n\n[pytest]\ntestpaths = tests ../suites\n"),
    ];

    /// <summary>
    /// pytest's own configuration - pytest.ini, .pytest.ini, tox.ini, pytest.toml, .pytest.toml - is no project and makes no node,
    /// and its options are read as a project file's are: its <c>pythonpath</c> its roots, and each module its options load - a
    /// plugin <c>-p</c> names, pytest-django's settings module - imported as Python finds one, from its directory and under those
    /// roots; an INI file's - a pytest.ini's, a .pytest.ini's, a tox.ini's - <c>[pytest]</c> alone, a pytest.toml's
    /// <c>[pytest]</c>, and a pyproject.toml's native <c>[tool.pytest]</c> as its <c>[tool.pytest.ini_options]</c>. Another
    /// section says nothing: an INI file's <c>[tool:pytest]</c>, which pytest reads in a .cfg file alone, among them.
    /// </summary>
    [Fact]
    public void PytestsOwnConfiguration_IsNoProject_AndWhatItsOptionsLoadIsImported()
    {
        const string Hooks = "ci_hooks.py ci_hooks/__init__.py helpers/ci_hooks.py helpers/ci_hooks/__init__.py";
        const string Settings = "site/settings.py site/settings/__init__.py";
        (string Path, string Text, string Roots, string Imports)[] read =
        [
            ("pytest.ini", "[pytest]\naddopts = -p ci_hooks\npythonpath = helpers\n", "helpers", Hooks),
            (".pytest.ini", "[pytest]\nDJANGO_SETTINGS_MODULE = site.settings\n", "", Settings),
            ("tox.ini", "[tox]\nenvlist = py3\n\n[testenv]\naddopts = -p nothing\n\n[pytest]\naddopts =\n    -pplugins.db\n", "", "plugins/db.py plugins/db/__init__.py"),
            ("pytest.toml", "[pytest]\naddopts = [\"-p\", \"ci_hooks\"]\npythonpath = [\"helpers\"]\n", "helpers", Hooks),
            (".pytest.toml", "[pytest]\nDJANGO_SETTINGS_MODULE = \"site.settings\"\n", "", Settings),
        ];

        foreach (var (path, text, roots, imports) in read)
        {
            var extract = Read(path, text);

            Assert.Empty(extract.Nodes);
            Assert.Equal(roots, string.Join(' ', extract.LayoutRoots ?? []));
            Assert.Equal(imports, string.Join(' ', extract.Imports.Select(import => import.Target)));
            Assert.True(extract.TestsBelow);
        }

        // pytest reads [tool:pytest] in a .cfg file alone: in an INI file it says nothing.
        foreach (var path in new[] { "pytest.ini", ".pytest.ini", "tox.ini" })
        {
            var section = Read(path, "[tool:pytest]\naddopts = -p ci_hooks\npythonpath = helpers\n");

            Assert.Empty(section.Imports);
            Assert.Null(section.LayoutRoots);
        }

        var native = Read("pyproject.toml", "[project]\nname = \"lab\"\n\n[tool.pytest]\naddopts = [\"-p\", \"lab_plugin\"]\n");

        Assert.Equal("lab", Assert.Single(native.Nodes).Name);
        Assert.Contains(native.Imports, import => import.Target == "lab_plugin.py");

        // pytest takes a pytest.ini or a pytest.toml that sets nothing, and a tox.ini only where it holds pytest's section; a
        // project's file is its project's, whose tests are those below it.
        (string Path, string Text)[] files =
        [
            ("pytest.ini", "# pytest's\n"), ("pytest.toml", string.Empty), ("tox.ini", "[tox]\nenvlist = py3\n"),
            ("pyproject.toml", "[tool.pytest.ini_options]\naddopts = \"-q\"\n"), ("setup.cfg", "[tool:pytest]\naddopts = -q\n"),
        ];

        Assert.Equal([true, true, false, false, false], files.Select(file => Read(file.Path, file.Text).TestsBelow));
    }

    /// <summary>
    /// A configuration of pytest's gives the Python files below it what pytest collects tests by - its python_files, python_classes
    /// and python_functions, each word as pytest reads it - with its rank among pytest's files of one directory, the first pytest
    /// takes the lowest, a file of another name a workflow's claims give the reader after them all - a TOML one read the pyproject
    /// way, as pytest reads every TOML file but a pytest.toml and a .pytest.toml; one that sets none gives none
    /// of them, and a file that is no configuration of pytest's gives nothing. A table or section of pytest's a file heads makes it
    /// pytest's though it sets nothing in it, as a key there does that sets no string - but a pyproject.toml's bare
    /// <c>[tool.pytest]</c>, which pytest takes only where something is set in it - and a naming option set to an empty list sets
    /// no pattern, not pytest's default. A
    /// value the reader cannot read or apply - a quote that never closes, a python_files pattern written from a disk's root or
    /// holding a backslash - is marked a doubt of every change below the file's projects.
    /// </summary>
    [Fact]
    public void APytestConfiguration_GivesWhatPytestCollectsTestsBy()
    {
        (string Path, string Text, int? Rank, string Values)[] read =
        [
            ("pytest.ini", "[pytest]\npython_files = check_*.py tests.py\npython_classes = Check\npython_functions = check *_spec\n", 2, "python_classes:Check python_files:check_*.py,tests.py python_functions:check,*_spec"),
            ("pytest.toml", "[pytest]\npython_files = [\"check_*.py\", \"tests.py\"]\n", 0, "python_files:check_*.py,tests.py"),
            (".pytest.toml", string.Empty, 1, string.Empty),
            (".pytest.ini", "[pytest]\naddopts = -q\n", 3, string.Empty),
            ("pyproject.toml", "[project]\nname = \"shop\"\n\n[tool.pytest.ini_options]\npython_functions = \"check\"\n", 4, "python_functions:check"),
            ("tox.ini", "[pytest]\npython_classes = Check\n", 5, "python_classes:Check"),
            ("setup.cfg", "[tool:pytest]\npython_files =\n    check_*.py\n", 6, "python_files:check_*.py"),
            ("ci/pytest-ci.toml", "[tool.pytest.ini_options]\npython_classes = [\"Check\"]\n\n[pytest]\npython_functions = [\"check\"]\n", 7, "python_classes:Check"),
            ("ci/pytest-ci.toml", "[tool.pytest]\npython_functions = [\"check\"]\n", 7, "python_functions:check"),
            ("pytest.ini", "[tool:pytest]\npython_functions = check\n", 2, string.Empty),
            (".pytest.ini", "[tool:pytest]\npython_classes = Check\n", 3, string.Empty),
            ("tox.ini", "[tool:pytest]\npython_files = check_*.py\n", null, string.Empty),
            ("ci/pytest-ci.ini", "[pytest]\npython_classes = Check\n\n[tool:pytest]\npython_functions = check\n", 7, "python_classes:Check"),
            ("ci/pytest-ci.cfg", "[tool:pytest]\npython_classes = Check\n\n[pytest]\npython_functions = check\n", 7, "python_classes:Check"),
            ("ci/pytest-ci.txt", "[pytest]\npython_classes = Check\n", 7, string.Empty),
            ("pyproject.toml", "[project]\nname = \"shop\"\n\n[tool.pytest.ini_options]\npython_files = []\n", 4, "python_files:"),
            ("pytest.toml", "[pytest]\npython_classes = []\npython_functions = []\n", 0, "python_classes: python_functions:"),
            ("pytest.ini", "[pytest]\npython_functions =\n", 2, "python_functions:"),
            ("pyproject.toml", "[project]\nname = \"shop\"\n\n[tool.pytest.ini_options]\n", 4, string.Empty),
            ("pyproject.toml", "[tool.pytest]\nminversion = 9\n", 4, string.Empty),
            ("pyproject.toml", "[project]\nname = \"shop\"\n\n[tool.pytest]\n", null, string.Empty),
            ("tox.ini", "[pytest]\n", 5, string.Empty),
            ("setup.cfg", "[metadata]\nname = shop\n\n[tool:pytest]\n", 6, string.Empty),
            ("tox.ini", "[tox]\nenvlist = py3\n", null, string.Empty),
            ("pyproject.toml", "[project]\nname = \"shop\"\n", null, string.Empty),
        ];

        foreach (var (path, text, rank, values) in read)
        {
            var gives = Read(path, text).Gives;

            Assert.Equal((rank, rank is null ? null : PytestNaming.Kind), (gives?.Rank, gives?.Kind));
            Assert.Equal(values, string.Join(' ', (gives?.Values ?? new Dictionary<string, IReadOnlyList<string>>()).OrderBy(value => value.Key, StringComparer.Ordinal).Select(value => $"{value.Key}:{string.Join(',', value.Value)}")));
        }

        (string Path, string Text)[] unread =
        [
            ("pytest.ini", "[pytest]\npython_files = 'check_*.py\n"),
            ("pytest.ini", "[pytest]\npython_files = /srv/check_*.py\n"),
            ("pytest.toml", "[pytest]\npython_files = [\"tests\\\\check_*.py\"]\n"),
        ];

        foreach (var (path, text) in unread)
        {
            var mark = Assert.Single(Read(path, text).Dynamic);
            Assert.Equal((2, PyprojectExtractor.UnreadNaming), (mark.Line, mark.Kind));
        }

        Assert.Empty(Read("pytest.ini", "[pytest]\npython_files = suites/*/check_*.py\npython_functions = 'check'\n").Dynamic);

        // A value never closed sets nothing pytest reads: its setting is pytest's default where a run takes the file, not none.
        Assert.False(Read("pytest.ini", "[pytest]\npython_files = 'check_*.py\n").Gives!.Values.ContainsKey(PytestNaming.Files));
        Assert.False(Read("pytest.toml", "[pytest]\npython_files = [\n").Gives!.Values.ContainsKey(PytestNaming.Files));

        // A tox.ini that heads pytest's section is pytest's configuration, which every test below it runs with.
        Assert.True(Read("tox.ini", "[pytest]\n").TestsBelow);
    }

    /// <summary>
    /// A testpaths entry outside the configuration's directory - one whose <c>..</c> climbs above it, or one written from a
    /// disk's root - is marked, as written, for pytest collects tests
    /// there that run with what the file loads: each a mark of its own; an entry inside it, a pattern's among them, is marked nothing.
    /// </summary>
    [Fact]
    public void ATestpathsEntryOutsideTheDirectory_IsMarkedAsWritten()
    {
        (string Path, string Text, (int Line, string Folder)[] Marks)[] read =
        [
            ("ci/pytest.ini", "[pytest]\ntestpaths = tests ../suites ../../out\n", [(2, "../suites"), (2, "../../out")]),
            ("tox.ini", "[pytest]\ntestpaths =\n    tests\n    /srv/suites\n", [(2, "/srv/suites")]),
            ("pytest.toml", "[pytest]\ntestpaths = [\"tests\", \"C:/suites\"]\n", [(2, "C:/suites")]),
            ("services/api/pyproject.toml", "[project]\nname = \"api\"\n\n[tool.pytest.ini_options]\ntestpaths = [\"tests\", \"../../integration/api\"]\n", [(5, "../../integration/api")]),
            ("pyproject.toml", "[project]\nname = \"shop\"\n\n[tool.pytest.ini_options]\ntestpaths = [\"tests/*/unit\", \"a/../b\", \".\"]\n", []),
        ];

        foreach (var (path, text, expected) in read)
        {
            var marks = Read(path, text).Dynamic;

            Assert.Equal(expected.Select(one => (one.Line, $"the testpaths entry {one.Folder}, outside the configuration's directory, whose tests run with what it loads")), marks.Select(mark => (mark.Line, mark.Why)));
            Assert.All(marks, mark => Assert.Equal(PyprojectExtractor.Outside, mark.Kind));
        }
    }

    /// <summary>
    /// A project is named by its name - <c>[project]</c>'s, <c>[tool.poetry]</c>'s, <c>[metadata]</c>'s - its header the line that names
    /// it, and declares each root of the layout its words name, each once and in the order the file writes them: setuptools'
    /// <c>package-dir</c> root and <c>packages.find</c>'s <c>where</c>, pytest's <c>pythonpath</c>, Poetry's <c>packages</c>' <c>from</c>,
    /// the directory of each of Hatch's wheel <c>packages</c> - one that stands in the file's own directory none - and PDM's
    /// <c>package-dir</c>; a multi-line string, an array over lines and a comment in it read as TOML reads them, and a setup.cfg's
    /// option continued on the lines indented under it.
    /// </summary>
    [Fact]
    public void AProject_IsNamedByItsName_AndDeclaresEachRootItsWordsName()
    {
        var setuptools = Read("pyproject.toml", Setuptools);
        var node = Assert.Single(setuptools.Nodes);

        Assert.Equal(("shop", "name = \"shop\""), (node.Name, node.Signature));
        Assert.Equal(["src", "lib", "tests/helpers"], setuptools.LayoutRoots!);
        Assert.Empty(setuptools.Dynamic);

        var tools = Read("pkg/pyproject.toml", Tools);

        Assert.Equal("app", Assert.Single(tools.Nodes).Name);
        Assert.Equal(["src", "lib", "pdm_src"], tools.LayoutRoots!);

        var cfg = Read("setup.cfg", Cfg);

        Assert.Equal(("shop-cfg", "name = shop-cfg"), (Assert.Single(cfg.Nodes).Name, cfg.Nodes[0].Signature));
        Assert.Equal(["src", "tests"], cfg.LayoutRoots!);
    }

    /// <summary>
    /// What a project says it depends on is a reference to the project of that name, in each table a tool reads one from, by the name its
    /// requirement begins with; one whose build reads its dependencies elsewhere says that they are not all in it.
    /// </summary>
    [Fact]
    public void WhatAProjectDependsOn_IsAReferenceByItsName_AndOneThatReadsItElsewhereSaysSo()
    {
        var toml = Read("pyproject.toml", """
            [project]
            name = "app"
            dependencies = ["shop-lib[fast]>=1.0", "Other_Lib @ file:../other", " spaced ; python_version > '3'"]

            [project.optional-dependencies]
            docs = ["docs-lib"]

            [dependency-groups]
            dev = ["dev.lib", { include-group = "docs" }]

            [tool.uv]
            dev-dependencies = ["uv-lib"]

            [tool.uv.sources]
            shop-lib = { path = "../lib" }

            [tool.pdm.dev-dependencies]
            test = ["pdm-lib"]

            [tool.poetry.dependencies]
            poetry-lib = { path = "../poetry" }

            [tool.poetry.group.dev.dependencies]
            grouped-lib = "^1"
            """);

        Assert.Equal(["shop-lib", "Other_Lib", "spaced", "docs-lib", "dev.lib", "uv-lib", "pdm-lib", "poetry-lib", "grouped-lib"], toml.References.Select(reference => reference.Name));
        Assert.All(toml.References, reference => Assert.Equal((CodeEdgeKinds.ProjectReference, toml.Nodes[0].Id), (reference.Kind, reference.From)));
        Assert.False(toml.ProjectsUnseen);

        var cfg = Read("setup.cfg", "[metadata]\nname = app\n\n[options]\ninstall_requires =\n    shop-lib>=1\n    other-lib\n\n[options.extras_require]\ndocs = docs-lib; extra-lib\n");
        Assert.Equal(["shop-lib", "other-lib", "docs-lib", "extra-lib"], cfg.References.Select(reference => reference.Name));

        Assert.True(Read("pyproject.toml", "[project]\nname = \"app\"\ndynamic = [\"version\", \"dependencies\"]\n").ProjectsUnseen);
        Assert.False(Read("pyproject.toml", "[project]\nname = \"app\"\ndynamic = [\"version\"]\n").ProjectsUnseen);
    }

    /// <summary>
    /// A requirements.txt says the directories pip installs a project from, however it writes one, each once and from the file's own directory,
    /// and nothing else: no name, no address, nothing of the machine's own disk or that a variable computes, no option but the editable, no comment.
    /// </summary>
    [Fact]
    public void ARequirementsFile_SaysTheDirectoriesItInstallsProjectsFrom_AndNoOther()
    {
        var extract = Read("app/requirements.txt", """
            # -e ../commented
            requests>=2
            shop-lib
            ./dotted          # beside it
            ../extras[dev,docs]; python_version > '3.8'
            libs/plain --hash=sha256:00
            libs\back
            -e ../editable
            -e../close
            --editable=../equal
            --editable "../in quotes" --config-settings x=y
            file:../address#egg=address
            -e file:../again%20it#egg=it
            Shop.Lib[fast] @ file:../named ; sys_platform == 'linux'
            -e \
              ../continued
            ../editable
            -r ../other/requirements.txt
            -c ../constraints/all.txt
            --find-links ../wheels
            --extra-index-url https://example.org/simple
            git+https://example.org/shop.git@main#egg=shop
            shop @ https://example.org/shop.zip
            file:///opt/shop
            /opt/shop
            C:/shop
            ${LIBS}/shop
            ../../../outside
            """);

        Assert.Equal(["dotted", "../extras", "libs/plain", "libs/back", "../editable", "../close", "../equal", "../in quotes", "../address", "../again it", "../named", "../continued"], extract.ProjectsAt!);
        Assert.Empty(extract.Nodes);

        // The requirements file it takes in, which installs what that says; one of constraints installs nothing.
        Assert.Equal(["../other/requirements.txt"], extract.Imports.Select(import => import.Target));
        Assert.Empty(extract.Dynamic);
        Assert.False(extract.TestsBelow);
        Assert.Null(Read("requirements.txt", "requests\n").ProjectsAt);
    }

    /// <summary>
    /// A value no string writes, a directory <c>package-dir</c> maps one package to and one a setup.cfg's interpolation computes name no
    /// root, and a file that names none declares none, named by its file's name where it names no project; a value whose bracket never
    /// closes is read to the file's end, the line it begins on marked.
    /// </summary>
    [Fact]
    public void AValueNoStringWrites_OrOneTheFileComputes_NamesNoRoot_AndOneThatNeverCloses_IsMarked()
    {
        var none = Read("pyproject.toml", "[tool.setuptools.package-dir]\npkg = \"lib/pkg\"\n\n[tool.pytest.ini_options]\npythonpath = 3\n");

        Assert.Null(none.LayoutRoots);
        Assert.Equal("pyproject.toml", Assert.Single(none.Nodes).Name);
        Assert.Null(Read("setup.cfg", "[options]\npackage_dir =\n    = %(base)s/src\n").LayoutRoots);

        var open = Read("pyproject.toml", "[tool.setuptools.packages.find]\nwhere = [\"src\",\n");

        Assert.Equal(["src"], open.LayoutRoots!);
        Assert.Equal([(2, PytestConfiguration.Unclosed)], open.Dynamic.Select(mark => (mark.Line, mark.Kind)));
        CodeGraphContract.Signed(new PyprojectExtractor(), open, "pyproject.toml");
    }

    /// <summary>
    /// Arrays nested five thousand deep are read whole on the reading's own stack, nothing marked - in a child given a small stack,
    /// which a reading by recursion would overflow.
    /// </summary>
    [Fact]
    public async Task AnArrayFiveThousandDeep_IsReadWhole()
        => Assert.Equal(
            new ChildRunAnswer(0, "src; 0 dynamic", ""),
            await ChildRun.MethodAsync(typeof(PyprojectExtractorTests), nameof(ArraysFiveThousandDeep), TestContext.Current.CancellationToken));

    /// <summary>The child of <see cref="AnArrayFiveThousandDeep_IsReadWhole"/>: the roots read and how much is marked dynamic.</summary>
    internal static string ArraysFiveThousandDeep() => SmallStack.Run(() =>
    {
        const int Depth = 5_000;
        var deep = Read("pyproject.toml", "[tool.setuptools.packages.find]\nwhere = " + new string('[', Depth) + "\"src\"" + new string(']', Depth) + "\n");

        return $"{string.Join(',', deep.LayoutRoots ?? [])}; {deep.Dynamic.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)} dynamic";
    });

    /// <summary>
    /// pytest's <c>pythonpath</c> written as one string names each word it writes, as pytest splits a string of paths - its blanks part
    /// them, a quoted run one word with its blanks, a backslash taking the character after it - in a pyproject.toml and a setup.cfg
    /// alike, an array's each string as written; a quote that never closes, which pytest refuses, names none. A setup.cfg's
    /// <c>where</c> is the first entry of its list, the one directory setuptools looks in.
    /// </summary>
    [Fact]
    public void PytestsPythonpath_IsSplitAsPytestSplitsIt_AndASetupCfgsWhereIsItsFirstEntry()
    {
        Assert.Equal(["src", "tests", "my lib", "a b"], Read("pyproject.toml", "[tool.pytest.ini_options]\npythonpath = \"src  tests 'my lib' a\\\\ b\"\n").LayoutRoots!);
        Assert.Equal(["src tests"], Read("pyproject.toml", "[tool.pytest.ini_options]\npythonpath = [\"src tests\"]\n").LayoutRoots!);
        Assert.Equal(["src", "lib"], Read("pyproject.toml", "[tool.pytest.ini_options]\npythonpath = \"\"\"src\n  lib\"\"\"\n").LayoutRoots!);
        Assert.Null(Read("pyproject.toml", "[tool.pytest.ini_options]\npythonpath = \"src 'lib\"\n").LayoutRoots);
        Assert.Equal(["src,tests", "my lib"], Read("setup.cfg", "[tool:pytest]\npythonpath = src,tests \"my lib\"\n").LayoutRoots!);
        Assert.Equal(["src"], Read("setup.cfg", "[options.packages.find]\nwhere = src, lib\n").LayoutRoots!);
        Assert.Equal(["src"], Read("setup.cfg", "[options.packages.find]\nwhere =\n    src\n    lib\n").LayoutRoots!);
    }

    /// <summary>The file is outlined: no key of it is a node and no value a literal, so the sites operation searches it by its text.</summary>
    [Fact]
    public void AProjectFile_IsOutlined() => Assert.True(new PyprojectExtractor().Outlines);

    /// <summary>
    /// A string's value is TOML's - a multi-line one's too, its line break right after its opener none of it, a quote before its closer
    /// its own, a backslash that ends a line's text taking the blanks and the line break after it, and an escape of two hexadecimal
    /// digits a character - and a one-line string that never closes on its line is read to its line's end, the line marked, the file
    /// going on past it; a setup.cfg's option is continued by a line indented deeper than the one that set it alone, and a section's
    /// name is the text from its <c>[</c> to its last <c>]</c>, as configparser reads them.
    /// </summary>
    [Fact]
    public void AStringsValue_IsTomls_AndASetupCfgsOptions_AreConfigparsers()
    {
        var toml = Read("pyproject.toml", "[project]\nname = \"\"\"shop\"\"\"\"\n\n[tool.pytest.ini_options]\npythonpath = [\"\"\"\nsrc\"\"\", '''lib''',\"\"\"te\\\n    sts\"\"\", \"\\x61pp\"]\n");

        Assert.Equal("shop\"", Assert.Single(toml.Nodes).Name);
        Assert.Equal(["src", "lib", "tests", "app"], toml.LayoutRoots!);
        Assert.Empty(toml.Dynamic);

        var open = Read("pyproject.toml", "[tool.pytest.ini_options]\npythonpath = \"src\n\n[project]\nname = \"shop\"\n");

        Assert.Null(open.LayoutRoots);
        Assert.Equal("shop", Assert.Single(open.Nodes).Name);
        Assert.Equal([(2, "a string that never closes on its line: the rest of the line is read as it", PytestConfiguration.UnclosedOnItsLine)], open.Dynamic.Select(mark => (mark.Line, mark.Why, mark.Kind)));
        CodeGraphContract.Signed(new PyprojectExtractor(), open, "pyproject.toml");

        var cfg = Read("setup.cfg", "[options.packages.find]\n  where = src\n  exclude = tests\n[tool:pytest]  ; pytest's\npythonpath = lib\n");

        Assert.Equal(["src", "lib"], cfg.LayoutRoots!);
    }

    /// <summary>
    /// A project imports what its tools look for, a pyproject.toml's and a setup.cfg's alike: beside it what they look for
    /// there alone, and there and in each directory above it what pytest, tox, uv, pipenv and Python's version managers do.
    /// </summary>
    [Fact]
    public void WhatTheProjectsToolsLookFor_IsImported_AtEachLevelWhereTheyLookThere()
    {
        string[] beside =
        [
            "setup.py", "MANIFEST.in", "requirements.txt", "poetry.lock", "poetry.toml", "pdm.lock", "pdm.toml", "pdm_build.py", "hatch.toml", "hatch_build.py",
            "pixi.toml", "pixi.lock", "environment.yml", "environment.yaml", "pylock.toml", "noxfile.py", "toxfile.py",
        ];
        string[] above =
        [
            "pytest.toml", ".pytest.toml", "pytest.ini", ".pytest.ini", "tox.ini", "tox.toml", "uv.lock", "uv.toml", "Pipfile", "Pipfile.lock", ".python-version",
        ];

        ProjectExtracts.Found(new PyprojectExtractor(), "pyproject.toml", "[project]\nname = \"shop\"\n", beside, above);
        ProjectExtracts.Found(new PyprojectExtractor(), "services/shop/setup.cfg", "[metadata]\nname = shop\n", beside, above);
    }

    /// <summary>
    /// A project imports what its build reads by a path a pyproject.toml writes: the files setuptools takes its dynamic
    /// version and dependencies from, its readme none of them, and the scripts Poetry, Hatch and PDM build it with.
    /// </summary>
    [Fact]
    public void WhatTheBuildReads_IsImported()
    {
        Assert.Equal(
            [
                "2: VERSION", "4: requirements/base.txt", "4: requirements/more.txt", "5: requirements/dev.txt",
                "7: build_ext.py", "9: hooks/build.py", "11: hooks/wheel.py", "13: hooks/pdm.py",
            ],
            ProjectExtracts.Written(new PyprojectExtractor(), "pyproject.toml", """
                [tool.setuptools.dynamic]
                version = { file = "VERSION" }
                readme = { file = ["README.md"] }
                dependencies = { file = ["requirements/base.txt", "requirements/more.txt"] }
                optional-dependencies.dev = { file = ["requirements/dev.txt"] }
                [tool.poetry.build]
                script = "build_ext.py"
                [tool.hatch.build.hooks.custom]
                path = "hooks/build.py"
                [tool.hatch.build.targets.wheel.hooks.custom]
                path = "hooks/wheel.py"
                [tool.pdm.build]
                custom-hook = "hooks/pdm.py"
                """));
        Assert.Equal(["2: build.py"], ProjectExtracts.Written(new PyprojectExtractor(), "pyproject.toml", "[tool.poetry]\nbuild = \"build.py\"\n"));
    }

    /// <summary>
    /// What a pyproject.toml says a project is packed with besides its packages is what it takes in, each as its tool
    /// reads it: setuptools' package-data in any directory of the package's name, or of any name; a path from the
    /// project's directory, a directory's everything in it; Hatch's patterns as Git reads them, one with no separator at
    /// any depth; and what Hatch puts somewhere, a file there by that name or a directory's files below it. What a tool
    /// leaves out, its packages, and what is no glob a set of files holds, are none.
    /// </summary>
    [Fact]
    public void WhatAProjectIsPackedWith_IsWhatItTakesIn_AsItsToolReadsIt()
        => Assert.Equal(
            [
                "2: **/*.txt",
                "3: **/shop/data/*.json",
                "3: **/shop/py.typed",
                "4: **/shop/api/*.*s",
                "6: data/a.txt, data/a.txt/**",
                "8: CHANGELOG.md, CHANGELOG.md/**",
                "8: tests, tests/**",
                "12: **/*.so, **/*.so/**",
                "12: made, made/**",
                "13: src, src/**",
                "15: docs/*.md, docs/*.md/**",
                "16: lib/gen, lib/gen/**",
                "17: only, only/**",
                "19: ../shared/data -> shop/data copied",
                "19: ../shared/data/** -> shop/data/{dir}{name}{ext} copied",
                "21: a.txt -> {name}{ext} copied",
                "21: a.txt/** -> {dir}{name}{ext} copied",
                "22: b.txt, b.txt/**",
                "23: c.txt, c.txt/**",
                "26: external, external/**",
                "28: doc, doc/**",
                "31: pkg/**/*.json, pkg/**/*.json/**",
                "32: tests, tests/**",
                "35: scripts/**",
                "36: data/x.txt, data/x.txt/**",
            ],
            ProjectExtracts.Items(Read("app/pyproject.toml", """
                [tool.setuptools.package-data]
                "*" = ["*.txt"]
                shop = ["data/*.json", "py.typed"]
                "shop.api" = ["*.[jt]s"]
                [tool.setuptools.data-files]
                "share/shop" = ["data/a.txt"]
                [tool.poetry]
                include = ["CHANGELOG.md", { path = "tests", format = "sdist" }]
                packages = [{ include = "shop", from = "../lib" }]
                exclude = ["no.txt"]
                [tool.hatch.build]
                artifacts = ["*.so", "/made/", "!no.so", "/"]
                only-include = ["src"]
                [tool.hatch.build.targets.sdist]
                include = ["docs/*.md"]
                artifacts = ["lib/gen"]
                only-include = ["only"]
                [tool.hatch.build.force-include]
                "../shared/data" = "shop/data"
                [tool.hatch.build.targets.wheel.force-include]
                "a.txt" = "/"
                "b.txt" = "../b.txt"
                "c.txt" = "{c}"
                "/etc/d" = "d"
                [tool.flit.external-data]
                directory = "external"
                [tool.flit.sdist]
                include = ["doc/"]
                exclude = ["doc/no"]
                [tool.pdm.build]
                includes = ["pkg/**/*.json"]
                source-includes = ["tests"]
                excludes = ["x"]
                [tool.pdm.build.wheel-data]
                scripts = ["scripts/*"]
                data = [{ path = "data/x.txt", relative-to = "." }]
                [tool.hatch.build.targets.sdist.force-include]
                "e**e" = "e"
                [tool.hatch.build.hooks.custom.force-include]
                "f.txt" = "f"
                [tool.hatch.build.targets.sdist.hooks.custom.path]
                include = ["g.txt"]
                """).Items));

    /// <summary>
    /// What can be no name is none: a project called by a blank or over several lines is named by its file, and a root
    /// that is a blank once it is cleaned is none. A place longer than any path is none, so what stands below it is not
    /// put there.
    /// </summary>
    [Fact]
    public void WhatCanBeNoName_IsNone_AndAPlaceLongerThanAnyPathIsNone()
    {
        foreach (var name in new[] { " ", "a\\nb" })
        {
            var text = $"[project]\nname = \"{name}\"\n[tool.pytest.ini_options]\npythonpath = [\"/ /\", \"src\"]\n[tool.hatch.build.targets.wheel]\npackages = [\"/ /shop\", \"lib/shop\"]\n";
            var extract = Read("pyproject.toml", text);

            Assert.Equal("pyproject.toml", Assert.Single(extract.Nodes).Name);
            Assert.Equal(["src", "lib"], extract.LayoutRoots!);
            Assert.Null(extract.WithDigests(text).Problem("pyproject", 6));
        }

        string[] Forced(int length) => ProjectExtracts.Items(Read("pyproject.toml", $"[tool.hatch.build.force-include]\n\"a\" = \"{new string('b', length)}\"\n").Items);

        var longest = ProjectFiles.LongestPath - "/{dir}{name}{ext}".Length;

        Assert.Equal([$"2: a -> {new string('b', longest)} copied", $"2: a/** -> {new string('b', longest)}/{{dir}}{{name}}{{ext}} copied"], Forced(longest));
        Assert.Equal([$"2: a -> {new string('b', longest + 1)} copied"], Forced(longest + 1));
    }

    /// <summary>
    /// A table under twenty thousand keys is passed over with all it holds - a value below its header, its inline tables
    /// and what is under their own keys - and what follows it is read.
    /// </summary>
    [Fact]
    public void WhatStandsUnderMoreKeysThanAnyValueThatIsRead_IsPassedOver_AndWhatFollowsItIsRead()
    {
        var deep = string.Join('.', Enumerable.Repeat("a", 20_000));

        Assert.Equal(
            ["src"],
            Read("pyproject.toml", $"[{deep}]\n{string.Concat(Enumerable.Repeat("b = [{ c = \"d\" }]\n", 1_000))}[tool]\npdm = {{ build.package-dir = \"src\", {deep} = {{ {deep} = \"e\" }} }}\n").LayoutRoots!);
    }

    /// <summary>
    /// A setup.cfg says the same in setuptools' words: the version and the dependencies a <c>file:</c> reads are imported,
    /// the long description and any other section's none; its package_data - each package's name as written - and its
    /// data_files are taken in, a list its lines or its parts between commas; and what an interpolation computes is
    /// neither.
    /// </summary>
    [Fact]
    public void ASetupCfg_SaysTheSameInItsOwnWords()
    {
        const string Text = """
            [metadata]
            Version = file: VERSION
            long_description = file: README.md
            [options]
            install-requires = file: requirements/base.txt, requirements/more.txt
            [options.extras_require]
            dev = file:
                requirements/dev.txt
            [options.package_data]
            * = *.txt, *.rst
            My-Shop.api =
                data/*.json
                py.typed
            [options.data_files]
            share/shop = data/a.txt
                data/b.txt
            [options.exclude_package_data]
            * = no.txt
            [other]
            x = file: y.txt
            """;

        Assert.Equal(
            ["2: VERSION", "5: requirements/base.txt", "5: requirements/more.txt", "7: requirements/dev.txt"],
            ProjectExtracts.Written(new PyprojectExtractor(), "setup.cfg", Text));
        Assert.Equal(
            ["10: **/*.txt, **/*.rst", "11: **/My-Shop/api/data/*.json, **/My-Shop/api/py.typed", "15: data/a.txt, data/b.txt"],
            ProjectExtracts.Items(Read("setup.cfg", Text).Items));

        const string Computed = "[options]\ninstall_requires = file: %(a)s.txt\n[options.package_data]\n* = %(b)s.txt\n";

        Assert.Empty(ProjectExtracts.Written(new PyprojectExtractor(), "setup.cfg", Computed));
        Assert.Null(Read("setup.cfg", Computed).Items);
    }

    /// <summary>
    /// Each mark of a value that never closes says that what follows it is not read: a string's of one line, by the kind that stands
    /// for its line alone, one's of several, and a bracket's, in a pytest.toml as in a pyproject.toml.
    /// </summary>
    [Fact]
    public void AValueThatNeverCloses_IsMarkedAsNotRead()
    {
        foreach (var path in new[] { "pyproject.toml", "pytest.toml" })
        {
            foreach (var (text, kind) in new[] { ("a = \"b\n", PytestConfiguration.UnclosedOnItsLine), ("a = \"\"\"b\n", PytestConfiguration.Unclosed), ("a = [\n", PytestConfiguration.Unclosed) })
            {
                Assert.Equal([(1, kind, true)], Read(path, text).Dynamic.Select(mark => (mark.Line, mark.Kind, mark.Unread)));
            }
        }
    }

    private static FileExtract Read(string path, string text) => new PyprojectExtractor().Extract(new CodeFileInput(path, text));
}
