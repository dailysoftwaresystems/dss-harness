namespace DssHarness.Core.Agents.Policy;

public static partial class CommandAnalysis
{
    /// <summary>
    /// The variables that choose what runs, beyond the shell's own (<see cref="ShellVariableChooses"/>): each name with what
    /// it chooses, cited from the manual of the program that reads it - where a program finds a program or a library, the
    /// code an interpreter loads, the options it starts with, the place a package manager takes what it installs from, the
    /// compiler and the flags a build runs - and the names of those programs' own that choose nothing that runs, each a
    /// value, its row's chooses null. One table, each name read in any case, as Windows reads a variable's name
    /// (<see cref="VariablesHanded"/>).
    /// </summary>
    private static readonly ChoosingVariable[] ChoosingVariables =
    [
        .. Rows("where every program the command starts loads its libraries from", "ld.so(8), glibc 2.41; dyld(1), macOS 15", "LD_LIBRARY_PATH", "DYLD_LIBRARY_PATH", "DYLD_FALLBACK_LIBRARY_PATH", "DYLD_FRAMEWORK_PATH", "DYLD_FALLBACK_FRAMEWORK_PATH"),
        .. Rows("the options bash starts with", "bash 5.3's manual, Bash Variables", "BASHOPTS"),
        .. Rows("where bash's enable loads a builtin from", "bash 5.3's manual, Bash Variables", "BASH_LOADABLES_PATH"),
        .. Rows("the directories cd finds a name in", "POSIX.1-2024, cd", "CDPATH"),
        .. Rows("where a program is found by its name", "POSIX.1-2024, Environment Variables; cmd's help, PATHEXT", "PATH", "PATHEXT"),
        .. Rows("the shell a program starts", "POSIX.1-2024, Environment Variables; cmd's help, COMSPEC", "SHELL", "COMSPEC"),
        .. Rows(
            "where a program finds its settings and what it runs as it starts",
            "POSIX.1-2024, Environment Variables; XDG Base Directory Specification 0.8; Windows' Known Folders",
            "HOME",
            "USERPROFILE",
            "APPDATA",
            "LOCALAPPDATA",
            "XDG_CONFIG_HOME",
            "XDG_CONFIG_DIRS",
            "XDG_DATA_HOME",
            "XDG_DATA_DIRS",
            "XDG_CACHE_HOME"),
        .. Rows(
            "what Python runs, or where it takes it from",
            "Python 3.14, Command line and environment",
            "PYTHONPATH",
            "PYTHONHOME",
            "PYTHONSTARTUP",
            "PYTHONWARNINGS",
            "PYTHONSAFEPATH",
            "PYTHONUSERBASE",
            "PYTHONNOUSERSITE",
            "PYTHONPLATLIBDIR",
            "PYTHONPYCACHEPREFIX",
            "PYTHONBREAKPOINT",
            "PYTHONCASEOK",
            "PYTHONEXECUTABLE",
            "PYTHON_FROZEN_MODULES"),
        .. Rows(
            null,
            "Python 3.14, Command line and environment",
            "PYTHONUNBUFFERED",
            "PYTHONDONTWRITEBYTECODE",
            "PYTHONIOENCODING",
            "PYTHONHASHSEED",
            "PYTHONUTF8",
            "PYTHONDEVMODE",
            "PYTHONFAULTHANDLER",
            "PYTHONOPTIMIZE",
            "PYTHONWARNDEFAULTENCODING",
            "PYTHON_COLORS"),
        .. Rows(
            "what Node runs, or where it takes it from",
            "Node 24, Command-line API, Environment variables",
            "NODE_OPTIONS",
            "NODE_PATH",
            "NODE_EXTRA_CA_CERTS",
            "NODE_REPL_EXTERNAL_MODULE",
            "NODE_TLS_REJECT_UNAUTHORIZED",
            "NODE_COMPILE_CACHE",
            "NODE_PRESERVE_SYMLINKS"),
        .. Rows(null, "Node 24, Command-line API, Environment variables", "NODE_ENV", "NODE_NO_WARNINGS", "NODE_DEBUG", "NODE_PENDING_DEPRECATION", "NODE_DISABLE_COLORS"),
        .. Rows("what Perl runs, or where it takes it from", "perlrun(1), Perl 5.40, ENVIRONMENT", "PERL5LIB", "PERLLIB", "PERL5OPT", "PERL5DB", "PERL5SHELL", "PERLIO"),
        .. Rows(null, "perlrun(1), Perl 5.40, ENVIRONMENT", "PERL_UNICODE", "PERL_HASH_SEED"),
        .. Rows("what Ruby runs, or where it takes it from", "ruby(1), Ruby 3.4, ENVIRONMENT", "RUBYOPT", "RUBYLIB", "RUBYPATH", "RUBYSHELL"),
        .. Rows(null, "ruby(1), Ruby 3.4, ENVIRONMENT", "RUBY_YJIT_ENABLE"),
        .. Rows(
            "where RubyGems and Bundler take the gems they run from",
            "RubyGems 3.6, gem help environment; Bundler 2.6, bundle config",
            "GEM_HOME",
            "GEM_PATH",
            "GEMRC",
            "BUNDLE_GEMFILE",
            "BUNDLE_PATH"),
        .. Rows("what Java runs, or where it takes it from", "java(1), JDK 21, Using the JDK_JAVA_OPTIONS Launcher Environment Variable", "JAVA_TOOL_OPTIONS", "JDK_JAVA_OPTIONS", "_JAVA_OPTIONS", "JAVA_HOME", "CLASSPATH"),
        .. Rows(
            "what .NET runs, or where it takes it from",
            ".NET 10, .NET environment variables",
            "DOTNET_STARTUP_HOOKS",
            "DOTNET_ADDITIONAL_DEPS",
            "DOTNET_SHARED_STORE",
            "DOTNET_ROOT",
            "DOTNET_CLI_HOME",
            "DOTNET_ROLL_FORWARD",
            "DOTNET_MULTILEVEL_LOOKUP",
            "DOTNET_HOST_PATH",
            "DOTNET_NUGET_SIGNATURE_VERIFICATION"),
        .. Rows(
            "the profiler .NET loads into what it runs",
            ".NET 10, Profiling: CORECLR_PROFILER; .NET Framework 4.8, COR_PROFILER",
            "CORECLR_PROFILER",
            "CORECLR_PROFILER_PATH",
            "CORECLR_PROFILER_PATH_32",
            "CORECLR_PROFILER_PATH_64",
            "CORECLR_ENABLE_PROFILING",
            "COR_PROFILER",
            "COR_PROFILER_PATH",
            "COR_ENABLE_PROFILING"),
        .. Rows(
            null,
            ".NET 10, .NET environment variables",
            "DOTNET_CLI_TELEMETRY_OPTOUT",
            "DOTNET_NOLOGO",
            "DOTNET_SKIP_FIRST_TIME_EXPERIENCE",
            "DOTNET_CLI_UI_LANGUAGE",
            "DOTNET_ENVIRONMENT",
            "DOTNET_SYSTEM_GLOBALIZATION_INVARIANT",
            "DOTNET_gcServer",
            "DOTNET_EnableDiagnostics"),
        .. Rows("where NuGet takes the packages it installs from", "NuGet 7, Environment variables", "NUGET_PACKAGES", "NUGET_FALLBACK_PACKAGES", "NUGET_HTTP_CACHE_PATH", "NUGET_PLUGIN_PATHS"),
        .. Rows(
            "what MSBuild imports, or where its restore takes packages from",
            "MSBuild 18, Microsoft.Common.props and Microsoft.Common.targets; NuGet 7, restore properties",
            "CustomBeforeMicrosoftCommonTargets",
            "CustomAfterMicrosoftCommonTargets",
            "CustomBeforeMicrosoftCommonProps",
            "CustomAfterMicrosoftCommonProps",
            "DirectoryBuildPropsPath",
            "DirectoryBuildTargetsPath",
            "ImportDirectoryBuildProps",
            "ImportDirectoryBuildTargets",
            "BaseIntermediateOutputPath",
            "NuGetPackageRoot",
            "RestoreSources",
            "RestoreConfigFile",
            "RestorePackagesPath",
            "RestoreAdditionalProjectSources",
            "RestoreFallbackFolders"),
        .. Rows(null, "MSBuild 18, MSBuild environment variables", "MSBUILDDISABLENODEREUSE"),
        .. Rows(
            "what Go builds and runs, or where it takes it from",
            "Go 1.25, go help environment",
            "GOFLAGS",
            "GOTOOLCHAIN",
            "GOROOT",
            "GOPATH",
            "GOBIN",
            "GOPROXY",
            "GOSUMDB",
            "GONOSUMDB",
            "GONOSUMCHECK",
            "GONOPROXY",
            "GOPRIVATE",
            "GOINSECURE",
            "GOVCS",
            "GOWORK",
            "GOENV",
            "GOEXPERIMENT",
            "GOCACHE",
            "GOMODCACHE",
            "GOOS",
            "GOARCH",
            "GOAUTH",
            "CGO_ENABLED",
            "CGO_CFLAGS",
            "CGO_CPPFLAGS",
            "CGO_CXXFLAGS",
            "CGO_FFLAGS",
            "CGO_LDFLAGS"),
        .. Rows(
            "the compiler a build runs, its flags, or the libraries it takes",
            "GNU Make 4.4, Implicit Variables; Autoconf 2.72, Preset Output Variables; pkg-config(1)",
            "CC",
            "CXX",
            "CPP",
            "LD",
            "AR",
            "FC",
            "PKG_CONFIG",
            "CFLAGS",
            "CXXFLAGS",
            "CPPFLAGS",
            "LDFLAGS",
            "PKG_CONFIG_PATH"),
        .. Rows(
            "what Cargo and rustc run, or where they take it from",
            "Cargo 1.91, Environment variables; rustup 1.28, Environment variables",
            "CARGO_HOME",
            "CARGO_TARGET_DIR",
            "RUSTC",
            "RUSTC_WRAPPER",
            "RUSTC_WORKSPACE_WRAPPER",
            "RUSTDOC",
            "RUSTFLAGS",
            "RUSTDOCFLAGS",
            "RUSTUP_TOOLCHAIN",
            "RUSTUP_HOME",
            "RUSTUP_DIST_SERVER"),
        .. Rows(
            null,
            "Cargo 1.91, Environment variables; rustc 1.91, RUST_BACKTRACE",
            "CARGO_TERM_COLOR",
            "CARGO_TERM_VERBOSE",
            "CARGO_INCREMENTAL",
            "CARGO_NET_RETRY",
            "RUST_BACKTRACE",
            "RUST_LOG"),
        .. Rows("where a package manager puts what it installs, or takes what it runs from", "pnpm 10, pnpm setup; Python 3.14, venv", "PNPM_HOME", "VIRTUAL_ENV"),
        .. Rows(
            null,
            "pip 25, Configuration; Deno 2.5, Environment variables; uv 0.9, Environment variables",
            "PIP_DISABLE_PIP_VERSION_CHECK",
            "PIP_NO_INPUT",
            "PIP_ROOT_USER_ACTION",
            "PIP_PROGRESS_BAR",
            "DENO_NO_UPDATE_CHECK",
            "DENO_NO_PROMPT",
            "UV_THREADPOOL_SIZE",
            "UV_NO_PROGRESS"),
        .. Rows("the settings PHP runs by", "PHP 8.4, The configuration file", "PHPRC", "PHP_INI_SCAN_DIR"),
        .. Rows(
            "what R loads as it starts, or where it takes packages from",
            "R 4.5, ?Startup and ?.libPaths",
            "R_LIBS",
            "R_LIBS_USER",
            "R_LIBS_SITE",
            "R_PROFILE",
            "R_PROFILE_USER",
            "R_ENVIRON",
            "R_ENVIRON_USER",
            "R_HOME"),
        .. Rows(
            "what git runs, or where it takes its settings and hooks from",
            "git(1) 2.51, ENVIRONMENT VARIABLES",
            "GIT_EXEC_PATH",
            "GIT_TEMPLATE_DIR",
            "GIT_CONFIG",
            "GIT_CONFIG_GLOBAL",
            "GIT_CONFIG_SYSTEM",
            "GIT_CONFIG_NOSYSTEM",
            "GIT_DIR",
            "GIT_COMMON_DIR",
            "GIT_WORK_TREE"),
        .. Rows("the command less runs on each file it opens", "less(1) 679, INPUT PREPROCESSOR", "LESSOPEN", "LESSCLOSE"),
        .. Rows("where PowerShell loads modules from", "PowerShell 7.5, about_PSModulePath", "PSModulePath"),
        .. Rows("the Python the py launcher runs", "Python 3.14, Using Python on Windows, the launcher", "PY_PYTHON", "PY_PYTHON3", "PY_PYTHON2"),
        .. Rows(
            "the certificates a program trusts what it downloads to run by",
            "OpenSSL 3.5, openssl-env(7); Requests 2.32, CA Certificates; curl 8, SSL CA Certificates",
            "SSL_CERT_FILE",
            "SSL_CERT_DIR",
            "REQUESTS_CA_BUNDLE",
            "CURL_CA_BUNDLE"),
        .. Rows("what OpenSSL loads", "OpenSSL 3.5, openssl-env(7)", "OPENSSL_CONF", "OPENSSL_MODULES", "OPENSSL_ENGINES"),
        .. Rows("where glibc loads its character conversions from", "glibc 2.41, iconv_open(3)", "GCONV_PATH"),
    ];

    /// <summary>
    /// The families of names a program of the table reads as its own (<see cref="InterpreterReadings"/>): each prefix, the
    /// program, and where its manual says it reads them. A name of a family the table does not name
    /// (<see cref="ChoosingVariables"/>) is one whose meaning to that program is not told, so a value in it may be anything to
    /// it: refused as what this does not read (<see cref="HandedRun.Unread"/>).
    /// </summary>
    private static readonly (string Prefix, string Program, string Cited)[] VariableFamilies =
    [
        ("LD_", "the dynamic loader", "ld.so(8), glibc 2.41"),
        ("DYLD_", "macOS' dynamic loader", "dyld(1), macOS 15"),
        ("PYTHON", "Python", "Python 3.14, Command line and environment"),
        ("NODE_", "Node", "Node 24, Command-line API, Environment variables"),
        ("PERL", "Perl", "perlrun(1), Perl 5.40, ENVIRONMENT"),
        ("RUBY", "Ruby", "ruby(1), Ruby 3.4, ENVIRONMENT"),
        ("JAVA", "Java", "java(1), JDK 21"),
        ("JDK_", "Java", "java(1), JDK 21"),
        ("DOTNET_", ".NET", ".NET 10, .NET environment variables"),
        ("CORECLR_", ".NET", ".NET 10, runtime configuration settings"),
        ("COR_", ".NET Framework", ".NET Framework 4.8, Profiling"),
        ("NUGET_", "NuGet", "NuGet 7, Environment variables"),
        ("MSBUILD", "MSBuild", "MSBuild 18, MSBuild environment variables"),
        ("NPM_CONFIG_", "npm", "npm 11, npm config: Environment Variables"),
        ("YARN_", "Yarn", "Yarn 4, Configuration: Environment variables"),
        ("PNPM_", "pnpm", "pnpm 10, Settings"),
        ("BUN_", "Bun", "Bun 1.3, Environment variables"),
        ("DENO_", "Deno", "Deno 2.5, Environment variables"),
        ("UV_", "uv", "uv 0.9, Environment variables"),
        ("PIP_", "pip", "pip 25, Configuration: Environment Variables"),
        ("PIPX_", "pipx", "pipx 1.7, Environment variables"),
        ("GEM_", "RubyGems", "RubyGems 3.6, gem help environment"),
        ("CARGO_", "Cargo", "Cargo 1.91, Environment variables"),
        ("RUST", "rustc and rustup", "rustc 1.91; rustup 1.28, Environment variables"),
        ("CGO_", "Go's cgo", "Go 1.25, cgo"),
        ("PHP", "PHP", "PHP 8.4, The configuration file"),
        ("R_", "R", "R 4.5, ?Startup"),
    ];

    /// <summary>Each row of the table of the variables that choose what runs, by its name in any case (<see cref="ChoosingVariables"/>).</summary>
    private static readonly Dictionary<string, ChoosingVariable> ChoosingVariablesByName = ChoosingVariables.ToDictionary(
        variable => variable.Name,
        StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The variables that choose what runs and the families of names a program reads as its own, as help lists them: each
    /// name of the table that chooses what runs, the shell's own first (<see cref="ShellVariablesSaid"/>), then each family's
    /// prefix.
    /// </summary>
    internal static string VariablesSaid
        => $"{ShellVariablesSaid}, {string.Join(", ", ChoosingVariables.Where(variable => variable.Chooses is not null).Select(variable => variable.Name))}, "
            + $"and any other name of {string.Join(", ", VariableFamilies.Select(family => family.Prefix + "*"))}";

    /// <summary>
    /// What each assignment among <paramref name="assignments"/> - a command's own, a wrapper's pair (<c>env FOO=1</c>), a
    /// declaration (<c>export FOO=1</c>) - hands on, where a value would be read as what runs: the variable's name, which
    /// chooses which variable is set; and its value where the name chooses what runs - by the shell's own tables
    /// (<see cref="ShellVariableChooses"/>), or the table of the variables that choose what runs
    /// (<see cref="ChoosingVariables"/>) - or is one of a family a program reads as its own that the table does not name,
    /// whose meaning is not told (<see cref="VariableFamilies"/>, <see cref="HandedRun.Unread"/>). Every other value is data.
    /// Names are read in any case, as Windows reads them.
    /// </summary>
    /// <param name="assignments">Each assignment, <c>name=value</c> or <c>name+=value</c>.</param>
    private static IEnumerable<HandedRun> VariablesHanded(IEnumerable<string> assignments)
    {
        foreach (var assignment in assignments)
        {
            var equals = assignment.IndexOf('=', StringComparison.Ordinal);

            if (equals <= 0)
            {
                continue;
            }

            var name = AssignedName(assignment);
            var value = assignment[(equals + 1)..];

            yield return new HandedRun(name, Names: "which variable is set");

            if (ShellVariableChooses(name) is { } shell)
            {
                yield return new HandedRun(value, Names: $"{shell} by the variable '{name}'");
            }
            else if (ChoosingVariablesByName.TryGetValue(name, out var row))
            {
                // A name of the table: its value chooses what runs, or is a value.
                if (row.Chooses is { } chooses)
                {
                    yield return new HandedRun(value, Names: $"{chooses} by the variable '{name}'");
                }
            }
            else if (VariableFamilies.FirstOrDefault(family => name.StartsWith(family.Prefix, StringComparison.OrdinalIgnoreCase)) is { Prefix: not null } family)
            {
                yield return new HandedRun(value, Names: $"what the variable '{name}' says to {family.Program}")
                {
                    Unread = $"'{name}' is one of the names {family.Program} reads as its own ({family.Prefix}*, {family.Cited}), which the table of the variables that choose what runs does not name",
                };
            }
        }
    }

    /// <summary>The rows of the table of the variables that choose what runs that <paramref name="names"/> are, each choosing <paramref name="chooses"/> - none where null - as <paramref name="cited"/> says.</summary>
    private static IEnumerable<ChoosingVariable> Rows(string? chooses, string cited, params string[] names)
        => names.Select(name => new ChoosingVariable(name, chooses, cited));

    /// <summary>A row of the table of the variables that choose what runs (<see cref="ChoosingVariables"/>).</summary>
    /// <param name="Name">The variable's name.</param>
    /// <param name="Chooses">What it chooses of what runs, as a refusal says it; null where it is a value, which chooses nothing that runs.</param>
    /// <param name="Cited">Where the manual of the program that reads it says so.</param>
    private sealed record ChoosingVariable(string Name, string? Chooses, string Cited);
}
