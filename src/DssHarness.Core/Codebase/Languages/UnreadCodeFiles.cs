namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// What code no implementation reads is written in, told by its file's name: its whole name, else its name's beginning
/// and end, else its extension, each without regard to case - and, for a file with no extension whose name says nothing,
/// the program its first line runs it by.
/// </summary>
/// <remarks>
/// A file is one of these where a change of it may change what a test does with nothing the graph reads to say so: code,
/// a script, what describes a build, what a generator makes code of - a schema, a grammar, a template - and tests of a
/// runner the graph does not see. A script and a query are, for a build, a set-up or a test runs them by itself, a whole
/// folder at a time or through a program. What is only read - a text, a document, data, an image, a font, a lock file -
/// is not: it changes a test through what reads it, which the graph follows; nor is a configuration of a language the
/// graph reads, which its project's own implementation links. Go's and Cargo's lock files are, with the rest of what
/// those describe a build by, since nothing reads the projects they are of. No name and no extension here is one another
/// implementation claims.
/// </remarks>
internal static class UnreadCodeFiles
{
    /// <summary>What stands for any characters of a name in a <see cref="UnreadCodeLanguage.Patterns">pattern</see>.</summary>
    internal const char Any = '*';

    /// <summary>Every language, with the files it is known by: each name, pattern, extension and program once.</summary>
    internal static IReadOnlyList<UnreadCodeLanguage> Languages { get; } =
    [
        // Languages of programs.
        new("ABAP") { Extensions = [".abap"] },
        new("ActionScript") { Extensions = [".as", ".mxml"] },
        new("Ada") { Extensions = [".ada", ".adb", ".ads", ".gpr"] },
        new("Agda, Idris or Lean") { Extensions = [".agda", ".idr", ".lean"] },
        new("Apex or Visual Basic") { Extensions = [".cls", ".trigger"] },
        new("assembly") { Extensions = [".asm", ".masm", ".nasm", ".s"] },
        new("AutoHotkey or AutoIt") { Extensions = [".ahk", ".au3"] },
        new("Ballerina") { Extensions = [".bal"] },
        new("C or C++") { Extensions = [".c++", ".c++m", ".ccm", ".cppm", ".cxxm", ".def", ".h++", ".i", ".ii", ".ino", ".ixx", ".mxx", ".tcc", ".tpp", ".txx"], Patterns = ["*.c.in", "*.cpp.in", "*.h.in", "*.hpp.in"] },
        new("C#") { Extensions = [".cake", ".csx", ".dib", ".il"], Programs = ["csi", "dotnet", "dotnet-script"] },
        new("Clojure") { Names = ["bb.edn", "deps.edn", "shadow-cljs.edn"], Extensions = [".clj", ".cljc", ".cljr", ".cljs"], Programs = ["bb", "clj", "clojure"] },
        new("COBOL") { Extensions = [".cbl", ".cob", ".cobol", ".cpy"] },
        new("CoffeeScript") { Extensions = [".coffee", ".iced", ".litcoffee", ".ls"], Programs = ["coffee"] },
        new("Coq, V or Verilog") { Extensions = [".sv", ".svh", ".v", ".vh", ".vhd", ".vhdl", ".vsh"] },
        new("Crystal") { Extensions = [".cr", ".ecr"], Programs = ["crystal"] },
        new("CUDA") { Extensions = [".cu", ".cuh"] },
        new("Cython") { Extensions = [".pxd", ".pxi", ".pyx"] },
        new("D") { Names = ["dub.sdl"], Extensions = [".d", ".di"], Programs = ["dub", "rdmd"] },
        new("Dart") { Programs = ["dart"] },
        new("Elixir") { Extensions = [".eex", ".ex", ".exs", ".heex", ".leex"], Programs = ["elixir"] },
        new("Elm") { Extensions = [".elm"] },
        new("Erlang") { Extensions = [".erl", ".escript", ".hrl", ".xrl", ".yrl"], Patterns = ["*.app.src"], Programs = ["escript"] },
        new("F#") { Extensions = [".fs", ".fsi", ".fsproj", ".fsx"] },
        new("Fortran") { Extensions = [".f", ".f03", ".f08", ".f18", ".f77", ".f90", ".f95", ".for", ".fpp", ".ftn", ".fypp"] },
        new("GDScript") { Extensions = [".gd"] },
        new("Gleam") { Names = ["gleam.toml"], Extensions = [".gleam"] },
        new("Go") { Names = ["go.mod", "go.sum", "go.work", "go.work.sum"], Extensions = [".go"] },
        new("Groovy") { Names = ["gradle-wrapper.properties", "gradle.properties", "Jenkinsfile", "libs.versions.toml"], Extensions = [".gradle", ".groovy", ".gsp", ".gvy"], Patterns = ["Jenkinsfile.*"], Programs = ["groovy"] },
        new("Haskell") { Names = ["cabal.project"], Extensions = [".cabal", ".chs", ".hs", ".hs-boot", ".hsc", ".lhs"], Programs = ["cabal", "runghc", "runhaskell", "stack"] },
        new("Haxe") { Extensions = [".hx", ".hxml"] },
        new("Java") { Extensions = [".java", ".jsp", ".jspf", ".jspx", ".tag", ".tagx"], Programs = ["java", "jbang"] },
        new("JavaScript") { Extensions = [".es", ".es6", ".gjs", ".gts", ".jsm"], Programs = ["bun", "deno", "node", "nodejs", "ts-node", "tsx", "zx"] },
        new("Julia") { Names = ["JuliaProject.toml", "Project.toml"], Extensions = [".jl"], Programs = ["julia"] },
        new("Kotlin") { Extensions = [".kt", ".kts"], Programs = ["kotlin", "kscript"] },
        new("Lisp or Scheme") { Extensions = [".asd", ".el", ".fnl", ".lisp", ".lsp", ".rkt", ".scm", ".sld", ".ss"], Programs = ["guile", "racket", "sbcl"] },
        new("Lua") { Extensions = [".lua", ".luau", ".moon", ".rockspec", ".teal"], Programs = ["lua", "luajit", "texlua"] },
        new("Mojo") { Extensions = [".mojo"], Programs = ["mojo"] },
        new("Nim") { Extensions = [".nim", ".nimble", ".nims"], Programs = ["nim"] },
        new("Objective-C or MATLAB") { Extensions = [".m", ".mlx", ".mm"], Programs = ["octave"] },
        new("OCaml, Reason or ReScript") { Names = ["dune", "dune-project", "dune-workspace"], Extensions = [".ml", ".mli", ".mll", ".mly", ".opam", ".re", ".rei", ".res", ".resi"], Programs = ["ocaml"] },
        new("Odin") { Extensions = [".odin"] },
        new("Pascal or Puppet") { Names = ["Puppetfile"], Extensions = [".dfm", ".dpk", ".dpr", ".dproj", ".fmx", ".lfm", ".lpi", ".lpr", ".pas", ".pp"] },
        new("Perl or Prolog") { Names = ["cpanfile"], Extensions = [".pl", ".pm", ".psgi", ".t", ".xs"], Programs = ["perl", "swipl"] },
        new("PHP") { Extensions = [".php3", ".php4", ".php5", ".php7", ".php8", ".phps", ".phpt"], Programs = ["php"] },
        new("PL/SQL or SQL") { Extensions = [".cql", ".ddl", ".dml", ".hql", ".mysql", ".pck", ".pgsql", ".pkb", ".pks", ".pls", ".plsql", ".psql", ".sql", ".sqlproj", ".tsql"] },
        new("PureScript") { Extensions = [".purs"] },
        new("Python") { Extensions = [".pth", ".rpy", ".sage"], Programs = ["pypy", "python", "uv"] },
        new("R") { Names = [".Rprofile"], Extensions = [".qmd", ".r", ".rmd", ".rnw"], Programs = ["littler", "r", "rscript"] },
        new("Raku") { Extensions = [".raku", ".rakumod", ".rakutest"], Programs = ["raku"] },
        new("Roc") { Extensions = [".roc"] },
        new("Ruby")
        {
            Names = [".rspec", ".ruby-version", "Appfile", "Berksfile", "Brewfile", "Capfile", "Cheffile", "Dangerfile", "Fastfile", "Gemfile", "Guardfile", "Podfile", "Rakefile", "Steepfile", "Thorfile", "Vagrantfile"],
            Extensions = [".builder", ".gemspec", ".jbuilder", ".podspec", ".rabl", ".rake", ".rb", ".rbi", ".rbs", ".rbw", ".ru", ".thor"],
            Programs = ["jruby", "rake", "ruby"],
        },
        new("Rust") { Names = ["Cargo.lock", "Cargo.toml", "rust-toolchain", "rust-toolchain.toml"], Extensions = [".rs"], Programs = ["cargo", "rust-script"] },
        new("SAS or Stata") { Extensions = [".ado", ".do", ".sas"] },
        new("Scala") { Extensions = [".sbt", ".sc", ".scala"], Programs = ["amm", "scala", "scala-cli"] },
        new("Smalltalk or StringTemplate") { Extensions = [".st", ".stg"] },
        new("Solidity") { Extensions = [".sol"] },
        new("Squirrel") { Extensions = [".nut"] },
        new("Stan") { Extensions = [".stan"] },
        new("Standard ML") { Extensions = [".sml"] },
        new("Swift") { Extensions = [".swift", ".swiftinterface"], Programs = ["swift"] },
        new("Tcl") { Extensions = [".exp", ".tcl", ".tk"], Programs = ["expect", "tclsh", "wish"] },
        new("Vala") { Extensions = [".vala", ".vapi"] },
        new("Vim script") { Names = [".vimrc"], Extensions = [".vim"] },
        new("Visual Basic") { Extensions = [".bas", ".frm", ".vb", ".vba", ".vbhtml", ".vbproj", ".vbs"] },
        new("WebAssembly text") { Extensions = [".wast", ".wat", ".wit"] },
        new("Xtend") { Extensions = [".xtend"] },
        new("Zig") { Extensions = [".zig", ".zon"], Programs = ["zig"] },
        new("a source others include") { Extensions = [".inc"] },
        new("a smart contract") { Extensions = [".cairo", ".clar", ".move", ".vy"] },

        // Shaders and programs a device runs.
        new("GLSL") { Extensions = [".comp", ".frag", ".geom", ".glsl", ".glslf", ".glslv", ".rchit", ".rgen", ".rmiss", ".tesc", ".tese", ".vert"] },
        new("HLSL") { Extensions = [".cginc", ".compute", ".fx", ".fxh", ".gdshader", ".hlsl", ".hlsli", ".shader", ".slang", ".usf", ".ush"] },
        new("Metal") { Extensions = [".metal"] },
        new("OpenCL") { Extensions = [".cl", ".clh"] },
        new("WGSL") { Extensions = [".wgsl"] },

        // Scripts.
        new("AWK or sed") { Extensions = [".awk", ".sed"], Programs = ["awk", "gawk", "mawk", "nawk", "sed"] },
        new("AppleScript") { Extensions = [".applescript", ".scpt"], Programs = ["osascript"] },
        new("batch") { Extensions = [".bat", ".btm", ".cmd"] },
        new("PowerShell") { Extensions = [".ps1", ".psd1", ".psm1", ".pssc"], Programs = ["powershell", "pwsh"] },
        new("shell")
        {
            Names = [".bash_profile", ".bashrc", ".envrc", ".profile", ".zshenv", ".zshrc"],
            Extensions = [".bash", ".bashrc", ".command", ".csh", ".fish", ".ksh", ".sh", ".tcsh", ".zsh"],
            Patterns = ["*.sh.in", "*.sh.tmpl"],
            Programs = ["ash", "bash", "busybox", "csh", "dash", "fish", "ksh", "nu", "sh", "tcsh", "zsh"],
        },

        // Builds.
        new("autoconf") { Names = ["configure.in"], Extensions = [".ac", ".am", ".m4"], Programs = ["m4"] },
        new("Bazel or Starlark") { Names = [".bazelrc", ".bazelversion", ".buckconfig", "BUCK", "BUILD", "Tiltfile", "WORKSPACE"], Extensions = [".bazel", ".bzl", ".bzlmod", ".star"] },
        new("CMake") { Names = ["CMakeLists.txt"], Extensions = [".cmake"], Patterns = ["*.cmake.in"], Programs = ["cmake"] },
        new("Dockerfile") { Names = [".dockerignore", "Containerfile", "Dockerfile"], Extensions = [".containerfile", ".dockerfile"], Patterns = ["Containerfile.*", "Dockerfile.*"] },
        new("Earthly") { Names = ["Earthfile"], Extensions = [".earth"] },
        new("GN or GYP") { Names = [".gn", "DEPS"], Extensions = [".gni", ".gyp", ".gypi"] },
        new("Jam") { Names = ["Jamfile", "Jamroot"], Extensions = [".jam"] },
        new("just") { Names = [".justfile", "justfile"], Extensions = [".just"], Programs = ["just"] },
        new("Make") { Names = ["BSDmakefile", "GNUmakefile", "Kbuild", "Kconfig", "Makefile"], Extensions = [".mak", ".make", ".mk"], Patterns = ["Kconfig.*", "Makefile.*"], Programs = ["make"] },
        new("Meson") { Names = ["meson.build", "meson.options", "meson_options.txt"] },
        new("MSBuild")
        {
            Extensions =
            [
                ".esproj", ".ilproj", ".njsproj", ".proj", ".projitems", ".pyproj", ".rsp", ".runsettings", ".sfproj", ".shproj", ".sln", ".slnf", ".tasks", ".vcproj", ".vcxproj", ".vdproj", ".wixproj",
            ],
        },
        new("Ninja") { Extensions = [".ninja"] },
        new("Nix") { Extensions = [".nix"], Programs = ["nix", "nix-shell"] },
        new("a package's description") { Names = ["PKGBUILD"], Extensions = [".ebuild", ".iss", ".nsh", ".nsi", ".spec"] },
        new("qmake or Qt") { Extensions = [".prf", ".pri", ".pro", ".qbs", ".qml", ".qrc", ".ui"] },
        new("resources a build compiles") { Extensions = [".rc", ".rc2", ".rgs"] },
        new("a linker's script") { Extensions = [".ld", ".lds"] },
        new("SCons, Snakemake or Waf") { Names = ["SConscript", "SConstruct", "Snakefile", "wscript"], Extensions = [".smk"], Programs = ["scons", "snakemake"] },
        new("Terraform or HCL") { Extensions = [".hcl", ".nomad", ".sentinel", ".tf", ".tfvars", ".tofu"] },
        new("Bicep") { Extensions = [".bicep", ".bicepparam"] },
        new("Tup") { Names = ["Tupfile"], Extensions = [".tup"] },
        new("a configuration language") { Extensions = [".cue", ".dhall", ".jsonnet", ".libsonnet", ".pkl", ".rego"] },

        // What code is made of.
        new("ANTLR") { Extensions = [".g", ".g3", ".g4"] },
        new("ASN.1") { Extensions = [".asn", ".asn1"] },
        new("Avro") { Extensions = [".avdl", ".avpr", ".avsc"] },
        new("Cap'n Proto") { Extensions = [".capnp"] },
        new("FlatBuffers") { Extensions = [".fbs"] },
        new("GraphQL") { Extensions = [".gql", ".graphql", ".graphqls"] },
        new("an interface's description") { Extensions = [".aidl", ".idl", ".midl", ".odl", ".smithy", ".tsp", ".webidl", ".xdr"] },
        new("a parser's grammar") { Extensions = [".cup", ".gperf", ".jflex", ".jj", ".jjt", ".l", ".lark", ".lex", ".ll", ".ne", ".peg", ".pegjs", ".re2c", ".rl", ".y", ".ypp", ".yy"] },
        new("Prisma") { Extensions = [".prisma"] },
        new("Protocol Buffers") { Extensions = [".proto"] },
        new("T4") { Extensions = [".t4", ".tt", ".ttinclude"] },
        new("Thrift") { Extensions = [".thrift"] },

        // Pages, components and templates.
        new("Astro") { Extensions = [".astro"] },
        new("ASP.NET Web Forms") { Extensions = [".asax", ".ascx", ".ashx", ".asmx", ".asp", ".aspx", ".master", ".svc"] },
        new("ColdFusion") { Extensions = [".cfc", ".cfm"] },
        new("Jupyter notebook") { Extensions = [".ipynb"] },
        new("Marko, Riot or Imba") { Extensions = [".imba", ".marko", ".riot"] },
        new("MDX") { Extensions = [".mdx"] },
        new("PostCSS or Stylus") { Extensions = [".pcss", ".postcss", ".sss", ".styl"] },
        new("Svelte") { Extensions = [".svelte"] },
        new("a template")
        {
            Extensions =
            [
                ".dotliquid", ".dust", ".ejs", ".erb", ".eta", ".ftl", ".ftlh", ".ftlx", ".gohtml", ".gotmpl", ".haml", ".handlebars", ".hbs", ".j2", ".jade", ".jinja", ".jinja2", ".latte", ".liquid", ".mako",
                ".mustache", ".njk", ".nunjucks", ".pebble", ".pug", ".rhtml", ".sbn", ".scriban", ".slim", ".soy", ".tera", ".tmpl", ".tpl", ".twig", ".vm", ".volt", ".vtl",
            ],
        },

        // Tests of runners the graph does not see.
        new("Bats") { Extensions = [".bats"], Programs = ["bats"] },
        new("Gherkin") { Extensions = [".feature"] },
        new("Hurl") { Extensions = [".hurl"], Programs = ["hurl"] },
        new("Robot Framework") { Extensions = [".robot"], Programs = ["robot"] },
    ];

    private static readonly Dictionary<string, string> Names = By(language => language.Names);

    private static readonly Dictionary<string, string> Extensions = By(language => language.Extensions);

    private static readonly Dictionary<string, string> Programs = By(language => language.Programs);

    private static readonly List<(string Begins, string Ends, string Language)> Patterns =
        [.. Languages.SelectMany(language => language.Patterns.Select(pattern => (pattern[..pattern.IndexOf(Any, StringComparison.Ordinal)], pattern[(pattern.IndexOf(Any, StringComparison.Ordinal) + 1)..], language.Name)))];

    /// <summary>What the file <paramref name="input"/>, which no implementation claims, is code of; <see langword="null"/> where its name and its first line say none.</summary>
    /// <param name="input">The file.</param>
    public static string? LanguageOf(CodeFileInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var name = CodeGraphIds.FileName(input.Path);

        if (Names.TryGetValue(name, out var named))
        {
            return named;
        }

        foreach (var (begins, ends, language) in Patterns)
        {
            if (name.Length > begins.Length + ends.Length && name.StartsWith(begins, StringComparison.OrdinalIgnoreCase) && name.EndsWith(ends, StringComparison.OrdinalIgnoreCase))
            {
                return language;
            }
        }

        // A name that only begins with a dot has no extension, as the registry reads one.
        return name.LastIndexOf('.') is var dot and > 0 ? Extensions.GetValueOrDefault(name[dot..]) : Run(input);
    }

    /// <summary>
    /// What the file's first line says runs it (<c>#!</c>), where it says so: past <c>env</c>, its options and the
    /// variables it sets, the program's name without its version's digits - what it runs, where that is known, else the
    /// program itself.
    /// </summary>
    private static string? Run(CodeFileInput input)
    {
        if (!input.Text.StartsWith("#!"))
        {
            return null;
        }

        var words = input.Lines[0][2..].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).AsEnumerable();

        if (words.FirstOrDefault() is { } first && CodeGraphIds.FileName(first) == "env")
        {
            words = words.Skip(1).SkipWhile(word => word[0] == '-' || word.Contains('=', StringComparison.Ordinal));
        }

        var program = ExtractText.Whole(CodeGraphIds.FileName(words.FirstOrDefault() ?? string.Empty));

        return program.Length == 0 ? null
            : Programs.GetValueOrDefault(program) ?? Programs.GetValueOrDefault(program.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9', '.', '-')) ?? program;
    }

    /// <summary>Each language by what <paramref name="known"/> says it is known by.</summary>
    private static Dictionary<string, string> By(Func<UnreadCodeLanguage, IReadOnlyList<string>> known)
    {
        var by = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var language in Languages)
        {
            foreach (var one in known(language))
            {
                by[one] = language.Name;
            }
        }

        return by;
    }
}

/// <summary>A language no implementation reads, or several that share their files' names, with what its files are known by.</summary>
/// <param name="Name">Its name, as a file's extract says it (<see cref="FileExtract.Unread"/>).</param>
internal sealed record UnreadCodeLanguage(string Name)
{
    /// <summary>Whole names of its files.</summary>
    public IReadOnlyList<string> Names { get; init; } = [];

    /// <summary>How names of its files begin and end, with one <see cref="UnreadCodeFiles.Any"/> between them, for at least one character.</summary>
    public IReadOnlyList<string> Patterns { get; init; } = [];

    /// <summary>The extensions of its files, each with its dot and no other.</summary>
    public IReadOnlyList<string> Extensions { get; init; } = [];

    /// <summary>The programs that run its files, without their version's digits.</summary>
    public IReadOnlyList<string> Programs { get; init; } = [];
}
