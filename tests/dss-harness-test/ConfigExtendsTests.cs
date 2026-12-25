using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>Which tool reads a configuration's <c>extends</c>, and what each finds a value of it as, each as its own source does.</summary>
public sealed class ConfigExtendsTests
{
    /// <summary>
    /// The tool that reads a file's <c>extends</c> is told by the file's path alone, as each tool names the files it reads:
    /// ESLint's legacy configuration by its data files' names, stylelint by its own and by those under a directory's
    /// <c>.config/</c>, TypeScript by <c>tsconfig</c> and <c>jsconfig</c> files ending <c>.json</c> - in their case alone -
    /// Babel by those of its configuration files it reads as JSON5, never its code ones, and every other file by none, whose
    /// format reads it.
    /// </summary>
    [Fact]
    public void TheToolThatReadsAFilesExtends_IsToldByTheFilesPath()
    {
        (string Path, ExtendsReader Reader)[] expected =
        [
            (".eslintrc.json", ExtendsReader.Eslint),
            ("app/.eslintrc.yml", ExtendsReader.Eslint),
            ("app/.eslintrc.yaml", ExtendsReader.Eslint),
            (".eslintrc", ExtendsReader.Eslint),
            ("app/.eslintrc.js", ExtendsReader.None),
            ("a/.stylelintrc.json", ExtendsReader.Stylelint),
            (".stylelintrc.yml", ExtendsReader.Stylelint),
            ("a/.config/stylelintrc.yaml", ExtendsReader.Stylelint),
            (".config/stylelintrc.json", ExtendsReader.Stylelint),
            ("a/config/stylelintrc.json", ExtendsReader.None),
            ("a/stylelintrc.json", ExtendsReader.None),
            ("tsconfig.json", ExtendsReader.TypeScript),
            ("web/jsconfig.json", ExtendsReader.TypeScript),
            ("tsconfig.base.json", ExtendsReader.TypeScript),
            ("apps/web/tsconfig.app.json", ExtendsReader.TypeScript),
            ("Tsconfig.json", ExtendsReader.None),
            ("tsconfig.yaml", ExtendsReader.None),
            (".babelrc", ExtendsReader.Babel),
            ("app/.babelrc.json", ExtendsReader.Babel),
            ("babel.config.json", ExtendsReader.Babel),
            ("app/.babelrc.js", ExtendsReader.None),
            ("babel.config.cjs", ExtendsReader.None),
            ("renovate.json", ExtendsReader.None),
            ("a/b.json", ExtendsReader.None),
        ];

        Assert.Equal(expected, expected.Select(row => (row.Path, ConfigExtends.ReaderOf(row.Path))));
    }

    /// <summary>
    /// ESLint's legacy configuration takes a value beginning <c>eslint:</c> for its own and a <c>plugin:</c> one for the
    /// plugin package named before its last <c>/</c> - none where there is no <c>/</c> or the plugin is named by a path, relative or absolute -
    /// and finds any other as Node's <c>require.resolve</c> does: a path beginning <c>./</c> or <c>../</c>, or another
    /// <c>.</c> from its directory, as the file, with <c>.js</c>, with <c>.json</c>, and as its directory's - what its
    /// <c>package.json</c> gives by its <c>main</c>, then its <c>index.js</c> and <c>index.json</c> - its backslashes read as slashes; an absolute one so too, from the machine's root, its backslashes read as
    /// slashes (<see cref="CodeImportForms.Machine"/>); and a name as the package
    /// its prefix makes (<c>normalizePackageName</c>) - its entry where the name is the package's alone, else the name under
    /// it tried as a path is.
    /// </summary>
    [Fact]
    public void AnExtendsOfESLintsLegacyConfiguration_IsFoundAsESLintFindsIt()
    {
        static string Node(string form, string named) => $"{form} {named} | {named}.js | {named}.json | {named}/package.json by main | {named}/index.js | {named}/index.json";
        static string Under(string named) => $"{Node("address", named)} | exports:{named}";

        (string Written, string Found)[] expected =
        [
            ("airbnb", "address eslint-config-airbnb"),
            ("eslint-config-airbnb", "address eslint-config-airbnb"),
            ("airbnb/hooks", Under("eslint-config-airbnb/hooks")),
            ("@scope", "address @scope/eslint-config"),
            ("@scope/", "address @scope/eslint-config"),
            ("@scope/eslint-config", "address @scope/eslint-config"),
            ("@scope/x", "address @scope/eslint-config-x"),
            ("@scope/eslint-config-x", "address @scope/eslint-config-x"),
            ("@scope/x/strict", Under("@scope/eslint-config-x/strict")),
            ("@scope\\x", "address @scope/eslint-config-x"),
            ("plugin:react/recommended", "address eslint-plugin-react"),
            ("plugin:@scope/recommended", "address @scope/eslint-plugin"),
            ("plugin:@scope/foo/recommended", "address @scope/eslint-plugin-foo"),
            ("plugin:react", "none"),
            ("plugin:./local/recommended", "none"),
            ("plugin:/etc/x/recommended", "none"),
            ("plugin:C:\\x/recommended", "none"),
            ("eslint:recommended", "none"),
            ("./base", Node("relative", "./base")),
            ("../shared/base.json", Node("relative", "../shared/base.json")),
            (".eslintrc-base.json", Node("relative", "./.eslintrc-base.json")),
            ("..\\up\\base", Node("relative", "../up/base")),
            ("/etc/eslint.json", Node("machine", "/etc/eslint.json")),
            ("C:\\config\\eslint", Node("machine", "C:/config/eslint")),
            ("  ", "none"),
        ];

        Assert.Equal(expected, expected.Select(row => (row.Written, Found(ExtendsReader.Eslint, row.Written))));
    }

    /// <summary>
    /// stylelint finds a value as written, then with <c>.js</c>, <c>.json</c>, <c>/index.js</c> and <c>/index.json</c> after
    /// it (<c>resolveSilent</c>): a path where it begins <c>./</c> or <c>../</c>; the directory's index where it is <c>.</c> or
    /// <c>..</c>, the two of the five that are paths; a package's name - never given a prefix - else, each of the five that is
    /// a name under a package asked of what the package exports in its turn, as import-meta-resolve finds each by itself; last,
    /// where none of those is a file, what the directory's <c>package.json</c> gives by its <c>main</c>, as <c>resolveFrom.silent</c>
    /// finds it; and a path from the machine's root where it is absolute (<see cref="CodeImportForms.Machine"/>), its backslashes
    /// read as slashes, that one by the five alone.
    /// </summary>
    [Fact]
    public void AnExtendsOfStylelint_IsFoundAsStylelintFindsIt()
    {
        (string Written, string Found)[] expected =
        [
            ("stylelint-config-standard", "address stylelint-config-standard | stylelint-config-standard.js | stylelint-config-standard.json | stylelint-config-standard/index.js | exports:stylelint-config-standard/index.js | stylelint-config-standard/index.json | exports:stylelint-config-standard/index.json"),
            ("standard", "address standard | standard.js | standard.json | standard/index.js | exports:standard/index.js | standard/index.json | exports:standard/index.json"),
            ("@acme/config/strict", "address @acme/config/strict | exports:@acme/config/strict | @acme/config/strict.js | exports:@acme/config/strict.js | @acme/config/strict.json | exports:@acme/config/strict.json | @acme/config/strict/index.js | exports:@acme/config/strict/index.js | @acme/config/strict/index.json | exports:@acme/config/strict/index.json | @acme/config/strict/package.json by main"),
            (".", "relative ./index.js | ./index.json | ./package.json by main"),
            ("..", "relative ../index.js | ../index.json | ../package.json by main"),
            ("./base", "relative ./base | ./base.js | ./base.json | ./base/index.js | ./base/index.json | ./base/package.json by main"),
            ("/abs/base.json", "machine /abs/base.json | /abs/base.json.js | /abs/base.json.json | /abs/base.json/index.js | /abs/base.json/index.json"),
            ("D:\\abs\\base", "machine D:/abs/base | D:/abs/base.js | D:/abs/base.json | D:/abs/base/index.js | D:/abs/base/index.json"),
        ];

        Assert.Equal(expected, expected.Select(row => (row.Written, Found(ExtendsReader.Stylelint, row.Written))));
    }

    /// <summary>
    /// TypeScript reads a value's backslashes as slashes and finds a path beginning <c>./</c> or <c>../</c> as the file, then
    /// with <c>.json</c> where it does not end so - in its case alone - an absolute one so too, from the machine's root
    /// (<see cref="CodeImportForms.Machine"/>), <c>.</c> and <c>..</c> as that directory's - what its <c>package.json</c> gives by its
    /// <c>tsconfig</c>, then its <c>tsconfig.json</c> - an empty value none, a package's name
    /// alone by what the package gives its own lookup (<see cref="ConfigExtends.TypeScriptLookup"/>), and a name under a
    /// package, as it is written, by what the package's <c>exports</c> give it - but one a <c>/</c> begins, which no key writes -
    /// then, for a package with no <c>exports</c>, as the file with <c>.json</c> in place of a <c>.json</c>, <c>.d.ts</c>, <c>.ts</c> or
    /// <c>.js</c> ending - none in place of another - then with <c>.json</c> after it, then its directory's, as <c>.</c>'s is
    /// (<see cref="ConfigExtends.TypeScriptFiles"/>).
    /// </summary>
    [Fact]
    public void AnExtendsOfTypeScript_IsFoundAsTypeScriptFindsIt()
    {
        (string Written, string Found)[] expected =
        [
            ("./base", "relative ./base | ./base.json"),
            ("../base.json", "relative ../base.json"),
            ("./base.JSON", "relative ./base.JSON | ./base.JSON.json"),
            (".\\base", "relative ./base | ./base.json"),
            ("/etc/tsconfig.json", "machine /etc/tsconfig.json"),
            ("C:\\configs\\base", "machine C:/configs/base | C:/configs/base.json"),
            (".", "relative ./package.json by configuration | ./tsconfig.json"),
            ("..", "relative ../package.json by configuration | ../tsconfig.json"),
            (string.Empty, "none"),
            ("@tsconfig/node18", "address tsconfig:@tsconfig/node18"),
            ("base", "address tsconfig:base"),
            ("pkg/", "address tsconfig:pkg"),
            ("@acme/config/strict", "address tsconfig:@acme/config/strict | tsconfig-file:@acme/config/strict.json | tsconfig-nested:@acme/config/strict/package.json by configuration | tsconfig-index:@acme/config/strict | tsconfig-file:@acme/config/strict/tsconfig.json"),
            ("@acme/config/strict.json", "address tsconfig:@acme/config/strict.json | tsconfig-file:@acme/config/strict.json | tsconfig-file:@acme/config/strict.json.json | tsconfig-nested:@acme/config/strict.json/package.json by configuration | tsconfig-index:@acme/config/strict.json | tsconfig-file:@acme/config/strict.json/tsconfig.json"),
            ("pkg/x.js", "address tsconfig:pkg/x.js | tsconfig-file:pkg/x.json | tsconfig-file:pkg/x.js.json | tsconfig-nested:pkg/x.js/package.json by configuration | tsconfig-index:pkg/x.js | tsconfig-file:pkg/x.js/tsconfig.json"),
            ("pkg/x.d.ts", "address tsconfig:pkg/x.d.ts | tsconfig-file:pkg/x.json | tsconfig-file:pkg/x.d.ts.json | tsconfig-nested:pkg/x.d.ts/package.json by configuration | tsconfig-index:pkg/x.d.ts | tsconfig-file:pkg/x.d.ts/tsconfig.json"),
            ("pkg/x.ts", "address tsconfig:pkg/x.ts | tsconfig-file:pkg/x.json | tsconfig-file:pkg/x.ts.json | tsconfig-nested:pkg/x.ts/package.json by configuration | tsconfig-index:pkg/x.ts | tsconfig-file:pkg/x.ts/tsconfig.json"),
            ("pkg/x.mjs", "address tsconfig:pkg/x.mjs | tsconfig-file:pkg/x.mjs.json | tsconfig-nested:pkg/x.mjs/package.json by configuration | tsconfig-index:pkg/x.mjs | tsconfig-file:pkg/x.mjs/tsconfig.json"),
            ("pkg/tsconfig.base", "address tsconfig:pkg/tsconfig.base | tsconfig-file:pkg/tsconfig.base.json | tsconfig-nested:pkg/tsconfig.base/package.json by configuration | tsconfig-index:pkg/tsconfig.base | tsconfig-file:pkg/tsconfig.base/tsconfig.json"),
            ("pkg/a.b/c", "address tsconfig:pkg/a.b/c | tsconfig-file:pkg/a.b/c.json | tsconfig-nested:pkg/a.b/c/package.json by configuration | tsconfig-index:pkg/a.b/c | tsconfig-file:pkg/a.b/c/tsconfig.json"),
            ("pkg\\sub\\x.json", "address tsconfig:pkg/sub/x.json | tsconfig-file:pkg/sub/x.json | tsconfig-file:pkg/sub/x.json.json | tsconfig-nested:pkg/sub/x.json/package.json by configuration | tsconfig-index:pkg/sub/x.json | tsconfig-file:pkg/sub/x.json/tsconfig.json"),
            ("pkg/a/node_modules/b.json", "address tsconfig:pkg/a/node_modules/b.json | tsconfig-file:pkg/a/node_modules/b.json | tsconfig-file:pkg/a/node_modules/b.json.json | tsconfig-nested:pkg/a/node_modules/b.json/package.json by configuration | tsconfig-index:pkg/a/node_modules/b.json | tsconfig-file:pkg/a/node_modules/b.json/tsconfig.json"),
            ("pkg//b.json", "address tsconfig-file:pkg//b.json | tsconfig-file:pkg//b.json.json | tsconfig-nested:pkg//b.json/package.json by configuration | tsconfig-index:pkg//b.json | tsconfig-file:pkg//b.json/tsconfig.json"),
            ("pkg/../b.json", "address tsconfig:pkg/../b.json | tsconfig-file:pkg/../b.json | tsconfig-file:pkg/../b.json.json | tsconfig-nested:pkg/../b.json/package.json by configuration | tsconfig-index:pkg/../b.json | tsconfig-file:pkg/../b.json/tsconfig.json"),
            ("@s/pkg/./b.json", "address tsconfig:@s/pkg/./b.json | tsconfig-file:@s/pkg/./b.json | tsconfig-file:@s/pkg/./b.json.json | tsconfig-nested:@s/pkg/./b.json/package.json by configuration | tsconfig-index:@s/pkg/./b.json | tsconfig-file:@s/pkg/./b.json/tsconfig.json"),
        ];

        Assert.Equal(expected, expected.Select(row => (row.Written, Found(ExtendsReader.TypeScript, row.Written))));
    }

    /// <summary>
    /// Babel finds an <c>extends</c> as <c>require.resolve(name, { paths: [dirname] })</c> does, with no prefix: a path where it
    /// begins <c>./</c> or <c>../</c>, with either separator, as Node tries one, and so an absolute one from the machine's root; a
    /// package's name else - <c>.x</c> among them, which Node looks up among the packages - its entry where it is the name alone;
    /// and none where Node reads it from the directory the run starts in, which no file says: <c>.</c>, <c>..</c>, <c>..x</c>.
    /// </summary>
    [Fact]
    public void AnExtendsOfBabel_IsFoundAsRequireResolveFindsIt()
    {
        static string Node(string form, string named) => $"{form} {named} | {named}.js | {named}.json | {named}/package.json by main | {named}/index.js | {named}/index.json";

        (string Written, string Found)[] expected =
        [
            ("./base", Node("relative", "./base")),
            ("..\\shared\\babel.json", Node("relative", "../shared/babel.json")),
            ("shared-config", "address shared-config"),
            ("@acme/babel-config", "address @acme/babel-config"),
            ("@acme/babel-config/web.json", $"{Node("address", "@acme/babel-config/web.json")} | exports:@acme/babel-config/web.json"),
            (".x", "address .x"),
            ("/etc/babel.json", Node("machine", "/etc/babel.json")),
            ("C:\\babel\\base", Node("machine", "C:/babel/base")),
            (".", "none"),
            ("..", "none"),
            ("..x", "none"),
            (" ", "none"),
        ];

        Assert.Equal(expected, expected.Select(row => (row.Written, Found(ExtendsReader.Babel, row.Written))));
    }

    /// <summary>
    /// Babel names a preset and a plugin as <c>standardizeName</c> does before it finds it as <c>require.resolve</c> does: an
    /// absolute path as it is; <c>babel-type-</c> before a name that begins with none of <c>@</c>, <c>module:</c>, a name and a
    /// <c>/</c>, and that prefix; <c>@babel/type-x</c> for <c>@babel/x</c> where <c>x</c> begins with no <c>type-</c> and holds no
    /// <c>/</c>; <c>@o/babel-type-x</c> for another scope's <c>x</c> where it holds no <c>/</c> and no <c>babel-type</c> followed by
    /// <c>-</c> or its end; <c>@o/babel-type</c> for a scope alone, but <c>@babel</c>; and <c>module:</c> taken off last - each
    /// of the presets and of the plugins, the one prefix each's.
    /// </summary>
    [Fact]
    public void APresetOrAPluginOfBabel_IsNamedAsStandardizeNameNamesIt()
    {
        string[] written =
        [
            "foo", "babel-preset-foo", "babel-plugin-foo", "foo/bar", "./local", "../up", "/abs/x", "C:\\abs\\x",
            "@babel/env", "@babel/preset-env", "@babel/plugin-x", "@babel/x/y", "@babel",
            "@o/x", "@o/babel-preset-x", "@o/my-babel-preset", "@o/babel-preset", "@o/x/y", "@o", "@o/",
            "module:foo", "module:@babel/x", "module:./local",
        ];

        static string[] Named(string type, string[] names)
        {
            var listed = string.Join(", ", names.Select(name => $"\"{name.Replace("\\", "\\\\", StringComparison.Ordinal)}\""));

            return [.. ConfigExtends.Named(ExtendsReader.Babel, JsonOutline.LoadAny($"{{ \"{type}s\": [{listed}] }}", lenient: true, out _))
                .Select(found => $"{found.Run.Form} {found.Run.Tried[0].Named}")];
        }

        Assert.Equal(
            [
                "address babel-preset-foo", "address babel-preset-foo", "address babel-preset-babel-plugin-foo", "address foo/bar",
                "relative ./local", "relative ../up", "machine /abs/x", "machine C:/abs/x",
                "address @babel/preset-env", "address @babel/preset-env", "address @babel/preset-plugin-x", "address @babel/x/y", "address @babel",
                "address @o/babel-preset-x", "address @o/babel-preset-x", "address @o/my-babel-preset", "address @o/babel-preset", "address @o/x/y",
                "address @o/babel-preset", "address @o/babel-preset-",
                "address foo", "address @babel/x", "relative ./local",
            ],
            Named("preset", written));
        Assert.Equal(
            [
                "address babel-plugin-foo", "address babel-plugin-babel-preset-foo", "address babel-plugin-foo", "address foo/bar",
                "relative ./local", "relative ../up", "machine /abs/x", "machine C:/abs/x",
                "address @babel/plugin-env", "address @babel/plugin-preset-env", "address @babel/plugin-x", "address @babel/x/y", "address @babel",
                "address @o/babel-plugin-x", "address @o/babel-plugin-babel-preset-x", "address @o/babel-plugin-my-babel-preset", "address @o/babel-plugin-babel-preset", "address @o/x/y",
                "address @o/babel-plugin", "address @o/babel-plugin-",
                "address foo", "address @babel/x", "relative ./local",
            ],
            Named("plugin", written));
    }

    /// <summary>
    /// Babel reads options at each place it may - the configuration, each <c>env</c>'s, each of its <c>overrides</c> and each of
    /// those's <c>env</c>'s - and nowhere else: an <c>extends</c> that is a string, a preset or a plugin named by a string alone
    /// or first of a list - never an object, a list whose first is none, or a list for an <c>extends</c> - and a
    /// <c>browserslistConfigFile</c>, a path from the configuration's directory as it is written, none from a disk's own
    /// directory; what an <c>env</c> in an <c>env</c>, an override's <c>overrides</c> or a preset's options hold is none of them.
    /// </summary>
    [Fact]
    public void AConfigurationOfBabel_NamesWhatItReadsAtEachPlaceItReadsOptions()
    {
        var configuration = JsonOutline.LoadAny(
            """
            {
              "extends": "./base",
              "presets": [["env", { "extends": "./no" }], [{ "x": 1 }], { "y": 2 }, ""],
              "plugins": ["a"], "browserslistConfigFile": "config/browsers",
              "env": { "test": { "plugins": [["b", {}, "named"]], "env": { "deep": { "plugins": ["no"] } } }, "off": 1 },
              "overrides": [
                { "extends": ["./no"], "presets": ["c"], "env": { "ci": { "browserslistConfigFile": "/etc/browsers" } } },
                { "browserslistConfigFile": "C:browsers", "overrides": [{ "plugins": ["no"] }] },
                "no"
              ]
            }
            """,
            lenient: true,
            out _);

        Assert.Equal(
            [
                "2: relative ./base | ./base.js | ./base.json | ./base/package.json by main | ./base/index.js | ./base/index.json",
                "3: address babel-preset-env",
                "4: address babel-plugin-a",
                "4: relative config/browsers",
                "5: address babel-plugin-b",
                "7: address babel-preset-c",
                "7: machine /etc/browsers",
            ],
            ConfigExtends.Named(ExtendsReader.Babel, configuration).Select(found => $"{found.Line}: {found.Run.Form} {Tried(found.Run)}"));
    }

    /// <summary>
    /// A configuration's <c>extends</c> is read where its tool reads one, whatever holds the configuration - the tool's own file in
    /// JSON or in YAML, or a <c>package.json</c>'s member: a string, or each string of a list, in the configuration and in its
    /// <c>overrides</c>, ESLint's however deep, stylelint's its own alone, TypeScript's in the configuration alone - never in a
    /// rule's options, a setting, a list in the list or an object. Only a file no tool here reads has one read wherever it stands.
    /// Red where a tool's own file is read as any other data file is, or a package's member otherwise than the tool's file.
    /// </summary>
    [Fact]
    public void AConfigurationsExtends_IsReadWhereItsToolReadsOne_WhateverHoldsTheConfiguration()
    {
        const string Text = """
            {
              "extends": ["./a.js", ["./no.js"], { "extends": "./no.js" }],
              "settings": { "extends": "./no.js" },
              "rules": { "r": ["error", { "extends": "./no.js" }] },
              "overrides": [
                { "files": ["*.x"], "extends": "./b.js", "overrides": [{ "files": ["y.x"], "extends": "./c.js" }] },
                { "extends": { "path": "./no.js" } }, "./no.js"
              ]
            }
            """;

        // The first target of each run.
        static string[] Named(ICodeGraphExtractor extractor, string path, string text)
            => [.. ProjectExtracts.Written(extractor, path, text).Select(run => run.Split(" | ")[0])];

        Assert.Equal(["2: a.js", "6: b.js", "6: c.js"], Named(new JsonExtractor(), "app/.eslintrc.json", Text));
        Assert.Equal(["2: a.js", "6: b.js", "6: c.js"], Named(new YamlExtractor(), "app/.eslintrc.yml", Text));
        Assert.Equal(["2: a.js", "6: b.js", "6: c.js"], Named(new YamlExtractor(), "app/.eslintrc", Text));
        Assert.Equal(["2: a.js", "6: b.js", "6: c.js"], Named(new NpmExtractor(), "app/package.json", $$"""{ "eslintConfig": {{Text}} }"""));
        Assert.Equal(["2: a.js", "6: b.js"], Named(new JsonExtractor(), "app/.stylelintrc.json", Text));
        Assert.Equal(["2: a.js", "6: b.js"], Named(new YamlExtractor(), "app/.config/stylelintrc.yaml", Text));
        Assert.Equal(["2: a.js", "6: b.js"], Named(new YamlExtractor(), "app/.stylelintrc", Text));
        Assert.Equal(["2: a.js", "6: b.js"], Named(new NpmExtractor(), "app/package.json", $$"""{ "stylelint": {{Text}} }"""));

        const string Project = """{ "extends": ["./a.json", ["./no.json"]], "overrides": [{ "extends": "./no.json" }], "compilerOptions": { "plugins": [{ "extends": "./no.json" }] } }""";

        Assert.Equal(["1: a.json"], Named(new JsonExtractor(), "app/tsconfig.base.json", Project));
        Assert.Equal(["1: a.json"], Named(new TsconfigExtractor(), "app/tsconfig.json", Project));

        // A file no tool here reads names what it extends as its format names any other file - a reference, as a $ref is -
        // never as a tool's configuration names what it loads: each import as written, its line and what it names first, the
        // file its format would add an ending to standing in for it after.
        static IEnumerable<string> Referenced(ICodeGraphExtractor extractor, string path, string text)
            => extractor.Extract(new CodeFileInput(path, text)).Imports.Where(import => !import.Fallback).Select(import => $"{import.Line}: {import.Target}").Distinct();

        Assert.Equal(["2: a.js", "2: no.js", "3: no.js", "4: no.js", "6: b.js", "6: c.js"], Referenced(new JsonExtractor(), "app/other.json", Text));
        Assert.Equal(["2: a.js", "2: no.js", "3: no.js", "4: no.js", "6: b.js", "6: c.js"], Referenced(new YamlExtractor(), "app/other.yml", Text));
    }

    /// <summary>A file no tool here reads has its <c>extends</c> read by its format, never by a tool's reading.</summary>
    [Fact]
    public void AnExtendsOfAFileNoToolHereReads_IsNoToolsToFind()
        => Assert.Throws<ArgumentOutOfRangeException>(() => ConfigExtends.Read(ExtendsReader.None, "base"));

    /// <summary>What <paramref name="reader"/> finds <paramref name="written"/> as: its form and what it tries in turn, or none.</summary>
    private static string Found(ExtendsReader reader, string written)
        => ConfigExtends.Read(reader, written) is { } run ? $"{run.Form} {Tried(run)}" : "none";

    /// <summary>What <paramref name="run"/> tries, in turn, each as a row writes it (<see cref="ProjectExtracts.Target"/>).</summary>
    private static string Tried(ExtendsRun run) => string.Join(" | ", run.Tried.Select(tried => ProjectExtracts.Target(tried.Named, tried.Through)));
}
