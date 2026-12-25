using DssHarness.Core.Processes;

namespace DssHarness.Tests;

public sealed partial class ProgramVariablesTests
{
    /// <summary>
    /// Each row of the table read by its own role, written out here - the one place besides the table that holds it - in the
    /// table's order (<see cref="EveryRowOfTheTable_IsToldOnce"/>): its names, its role, a value its program reads as no
    /// code, and one it reads as code where its role makes one, with what the reading says.
    /// </summary>
    private static readonly Reading[] Table =
    [
        new(
            [
                "GIT_SSH_COMMAND", "GIT_EDITOR", "GIT_SEQUENCE_EDITOR", "GIT_PAGER", "GIT_ASKPASS", "GIT_EXTERNAL_DIFF",
                "GIT_PROXY_COMMAND",
            ],
            VariableRole.Command,
            "plink",
            "ssh -i key",
            ", a command line ssh reads"),
        new(["GIT_SSH"], VariableRole.Program, "plink", "/usr/bin/ssh", ", naming ssh"),
        new(["GIT_CONFIG_COUNT", "GIT_CONFIG_KEY_*", "GIT_CONFIG_VALUE_*", "GIT_CONFIG_PARAMETERS"], VariableRole.Code, "", "core.pager", ""),
        new(
            [
                "GIT_EXEC_PATH", "GIT_TEMPLATE_DIR", "GIT_CONFIG_GLOBAL", "GIT_CONFIG_SYSTEM", "GIT_CONFIG", "GIT_DIR",
                "GIT_COMMON_DIR",
            ],
            VariableRole.Files,
            "/usr/lib/git-core"),
        new(["GIT_ALLOW_PROTOCOL"], VariableRole.Settings, "https:ssh", "https:ext", ", setting 'ext'"),
        new(["EDITOR", "VISUAL", "PAGER", "SUDO_EDITOR", "RSYNC_RSH"], VariableRole.Command, "code --wait", "vim", ", a command line vim reads"),
        new(["SSH_ASKPASS", "SUDO_ASKPASS"], VariableRole.Program, "/usr/bin/ksshaskpass", "/usr/bin/env", ", naming env"),
        new(["LESSOPEN", "LESSCLOSE", "RSYNC_CONNECT_PROG"], VariableRole.Code, "", "|lesspipe %s", ""),
        new(["MAKEFLAGS", "GNUMAKEFLAGS"], VariableRole.Options, "-j4", "Ex:;sh", ", one of whose options hands make code"),
        new(["MAKEFILES"], VariableRole.Files, "/home/me/common.mk", "$(x)", ", which it expands"),
        new(["SHELL", "COMSPEC", "MAKESHELL", "RUBYSHELL", "npm_config_script_shell"], VariableRole.Shell, "/bin/bash", "/bin/sh -c id", ""),
        new(["BASH_ENV", "ENV"], VariableRole.Files, "/home/me/env.sh", "$HOME/env.sh", ", which it expands"),
        new(["BASH_FUNC_*"], VariableRole.Code, "", "() { id; }", ""),
        new(["ZDOTDIR"], VariableRole.Files, "/home/me/zsh"),
        new(["BASH_LOADABLES_PATH", "FPATH"], VariableRole.Files, "/opt/builtins"),
        new(["SHELLOPTS"], VariableRole.Settings, "errexit:pipefail", "errexit:xtrace", ", setting 'xtrace'"),
        new(["BASHOPTS"], VariableRole.Settings, "extglob", "extdebug", ", setting 'extdebug'"),
        new(
            [
                "PS0", "PS1", "PS2", "PS3", "PS4", "PROMPT", "PROMPT2", "PROMPT3", "PROMPT4", "RPS1", "RPS2", "RPROMPT", "RPROMPT2",
                "SPROMPT", "PROMPT_EOL_MARK", "MAILPATH",
            ],
            VariableRole.Text,
            "+ ",
            "\\044(id)",
            ", which it expands"),
        new(["PROMPT_COMMAND"], VariableRole.Code, "", "history -a", ""),
        new(["FCEDIT", "NULLCMD", "READNULLCMD"], VariableRole.Command, "cat", "vim", ", a command line vim reads"),
        new(
            ["NODE_OPTIONS", "npm_config_node_options"],
            VariableRole.Options,
            "--max-old-space-size=4096",
            "--import=data:text/javascript,x",
            ", one of whose options hands node code"),
        new(
            ["NODE_PATH", "NODE_REPL_EXTERNAL_MODULE", "NODE_COMPILE_CACHE", "npm_config_userconfig", "npm_config_globalconfig"],
            VariableRole.Files,
            "/opt/node_modules"),
        new(["OPENSSL_CONF"], VariableRole.Files, "/etc/ssl/openssl.cnf"),
        new(["PERL5OPT"], VariableRole.Options, "-w", "-Mstrict", ", one of whose options hands perl code"),
        new(["PERL5LIB", "PERLLIB"], VariableRole.Files, "/opt/perl5"),
        new(["PERL5DB"], VariableRole.Code, "", "BEGIN { require Devel::Trace }", ""),
        new(["PERL5SHELL"], VariableRole.Command, "cat", "bash -c", ", a command line bash reads"),
        new(["PERL_USE_UNSAFE_INC"], VariableRole.Settings, "0", "1", ", setting '1'"),
        new(
            ["PYTHONSTARTUP", "PYTHONPATH", "PYTHONHOME", "PYTHONUSERBASE", "PYTHONPYCACHEPREFIX", "PYTHONPLATLIBDIR"],
            VariableRole.Files,
            "src:lib"),
        new(["PYTHONBREAKPOINT", "PYTHON_PRESITE"], VariableRole.Code, "", "os.system", ""),
        new(["PYTHONWARNINGS"], VariableRole.Settings, "error", "ignore::pkg.Warn", ", setting 'ignore::pkg.Warn'"),
        new(["RUBYOPT"], VariableRole.Options, "-w", "-e x", ", one of whose options hands ruby code"),
        new(["RUBYLIB", "RUBYPATH"], VariableRole.Files, "/opt/ruby"),
        new(["RUBY_CRASH_REPORT"], VariableRole.Settings, "/tmp/crash-%p", "|tee /tmp/report", ", setting '|tee /tmp/report'"),
        new(
            [
                "LD_PRELOAD", "LD_AUDIT", "LD_LIBRARY_PATH", "DYLD_INSERT_LIBRARIES", "DYLD_LIBRARY_PATH", "DYLD_FRAMEWORK_PATH",
                "DYLD_FALLBACK_LIBRARY_PATH", "DYLD_FALLBACK_FRAMEWORK_PATH",
            ],
            VariableRole.Files,
            "/opt/x.so"),
        new(["GCONV_PATH"], VariableRole.Files, "/opt/gconv"),
        new(["LOCPATH"], VariableRole.Files, "/opt/locale"),
        new(["DOTNET_STARTUP_HOOKS", "DOTNET_ADDITIONAL_DEPS", "DOTNET_ROOT*", "CORECLR_PROFILER_PATH*"], VariableRole.Files, "/opt/hook.dll"),
        new(["PSModulePath"], VariableRole.Files, "/opt/modules"),
        new(
            ["JAVA_TOOL_OPTIONS", "JDK_JAVA_OPTIONS", "_JAVA_OPTIONS"],
            VariableRole.Options,
            "-Xmx2g",
            "-XX:OnError=gcore",
            ", one of whose options hands java code"),
        new(["TAR_OPTIONS"], VariableRole.Options, "--verbose", "--to-command=sh", ", one of whose options hands tar code"),
        new(["GOFLAGS"], VariableRole.Options, "-mod=mod", "-toolexec=x", ", one of whose options hands go code"),
        new(
            [
                "RUSTC_WRAPPER", "RUSTC_WORKSPACE_WRAPPER", "RUSTC", "RUSTDOC", "CARGO_BUILD_RUSTC_WRAPPER", "CARGO_BUILD_RUSTC",
                "CARGO_TARGET_*_LINKER",
            ],
            VariableRole.Program,
            "sccache",
            "/usr/bin/env",
            ", naming env"),
        new(["CARGO_TARGET_*_RUNNER"], VariableRole.Command, "qemu-aarch64", "sudo -E", ", a command line sudo reads"),
        new(["RIPGREP_CONFIG_PATH"], VariableRole.Files, "/home/me/.ripgreprc"),
        new(["PATHEXT"], VariableRole.Code, "", ".COM;.EXE;.PY", ""),
    ];

    /// <summary>The first name of each row read here, a row of the theory each.</summary>
    public static TheoryData<string> RowNames() => new(Table.Select(reading => reading.Names[0]));

    /// <summary>
    /// Each row of the table is told by each of its names - a '*' in one any text there - and read by its own role: a value
    /// its program reads as no code is none (a plain program or command line, options and settings none of which runs
    /// code, a prompt with nothing to expand, the places a row of files names, an empty value), and one it reads as code is
    /// said as its role reads it (a command line or a program naming one the table of programs runs code by, options that
    /// hand their program code, a setting its docs say runs code, a value expanded first, a shell given more than its name,
    /// any value of code). Red where a row, a name of it or its role is gone or changed.
    /// </summary>
    /// <param name="variable">The row's first name.</param>
    [Theory]
    [MemberData(nameof(RowNames))]
    public void EachRow_IsToldByEachOfItsNames_AndReadByItsOwnRole(string variable)
    {
        var reading = Table.Single(each => each.Names[0] == variable);
        var row = ProgramVariables.RowOf(Spelt(variable)) ?? throw new InvalidOperationException($"'{variable}' is in no row");

        Assert.Equal(reading.Names, row.Names);
        Assert.All(reading.Names, name => Assert.Same(row, ProgramVariables.RowOf(Spelt(name))));
        Assert.Equal(reading.Role, row.Role);
        Assert.Null(ProgramVariables.Hands(row, reading.Plain));
        Assert.Equal(reading.Why, reading.Code is { } code ? ProgramVariables.Hands(row, code) : null);
    }

    /// <summary>
    /// Every row of the table is read above, once, in the table's order, and no other: a row added to the table and not read
    /// there, or read there and gone from the table, is red.
    /// </summary>
    [Fact]
    public void EveryRowOfTheTable_IsToldOnce()
        => Assert.Equal(ProgramVariables.Rows.Select(row => row.Names[0]), Table.Select(reading => reading.Names[0]));

    /// <summary>A row's name as a variable spells it, its '*' standing for some text.</summary>
    /// <param name="name">The row's name.</param>
    private static string Spelt(string name) => name.Replace("*", "X", StringComparison.Ordinal);

    /// <summary>A row of the table read by its own role.</summary>
    /// <param name="Names">Its names, in the table's order.</param>
    /// <param name="Role">How its programs read its value.</param>
    /// <param name="Plain">A value its program reads as no code.</param>
    /// <param name="Code">A value its program reads as code; none where its role makes none (a row of files).</param>
    /// <param name="Why">What the reading says of that value after the row's own words.</param>
    private sealed record Reading(string[] Names, VariableRole Role, string Plain, string? Code = null, string? Why = null);
}
