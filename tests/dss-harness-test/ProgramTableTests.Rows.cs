using DssHarness.Core.Processes;

namespace DssHarness.Tests;

public sealed partial class ProgramTableTests
{
    /// <summary>What a refusal says of a wrapper whose own words hand its command no code.</summary>
    private const string Wraps = "runs a command, a package or a program its words name";

    /// <summary>
    /// Each row of the table as its programs' docs read it, written out here - the one place besides the table that holds
    /// it - in the table's order (<see cref="EveryRowOfTheTable_IsToldOnce"/>).
    /// </summary>
    private static readonly Reading[] Table =
    [
        new(
            [
                "sh", "bash", "rbash", "bash-static", "zsh", "rzsh", "zsh-static", "dash", "ash", "hush", "ksh", "rksh", "mksh",
                "lksh", "mksh-static", "pdksh", "oksh", "posh", "yash", "csh", "tcsh", "xonsh", "elvish",
            ],
            ProgramRole.InlineCode,
            "runs code its words hand it (-c; its script, its first word that is no option)",
            null,
            ["[-c] x"]),
        new(
            ["fish"],
            ProgramRole.InlineCode,
            "runs code its words hand it (-c --command -C --init-command; its script, its first word that is no option)",
            null,
            ["[-c] x", "[--command] x", "[-C] x", "[--init-command] x"]),
        new(
            ["nu"],
            ProgramRole.InlineCode,
            "runs code its words hand it (-c --commands -e --execute; its script, its first word that is no option)",
            null,
            ["[-c] x", "[--commands] x", "[-e] x", "[--execute] x"]),
        new(["cmd"], ProgramRole.InlineCode, "runs code its words hand it (/c /k /r)", "cmd", []),
        new(
            ["pwsh", "pwsh-preview", "powershell"],
            ProgramRole.InlineCode,
            "runs code its words hand it (-Command -c -CommandWithArgs -cwa -EncodedCommand -e -ec;"
                + " its first word that is no option: a script, or Windows PowerShell's code)",
            "pwsh",
            []),
        new(
            ["python", "pythonw", "pypy", "ipython"],
            ProgramRole.InlineCode,
            "runs code its words hand it (-c; its script, its first word that is no option, or the module its -m runs)",
            null,
            ["[-c] x"]),
        new(
            ["py", "pyw"],
            ProgramRole.InlineCode,
            "runs code its words hand it (-c; past the version its launcher takes as its first word, its script,"
                + " its first word that is no option, or the module its -m runs)",
            null,
            ["[-c] x"]),
        new(
            ["node", "nodejs", "tsx", "ts-node"],
            ProgramRole.InlineCode,
            "runs code its words hand it (-e --eval -p --print -pe --import=data: --loader=data: --experimental-loader=data:;"
                + " its script, its first word that is no option)",
            null,
            [
                "[-e] x", "[--eval] x", "[-p] x", "[--print] x", "[-pe] x", "[--import=data:x]", "[--loader=data:x]",
                "[--experimental-loader=data:x]",
            ]),
        new(
            ["deno"],
            ProgramRole.InlineCode,
            "runs code its words hand it (eval --eval; the script its run, serve, test or task runs)",
            null,
            ["[eval] x", "[--eval] x"]),
        new(
            ["bun"],
            ProgramRole.InlineCode,
            "runs code its words hand it (-e --eval -p --print exec; the script or package its run or x runs)",
            null,
            ["[-e] x", "[--eval] x", "[-p] x", "[--print] x", "[exec] x"]),
        new(
            ["perl", "raku"],
            ProgramRole.InlineCode,
            "runs code its words hand it (-e -E -M -m -d; its script, its first word that is no option)",
            null,
            ["[-e] x", "[-E] x", "[-M] x", "[-m] x", "[-d] x"]),
        new(
            ["ruby", "rubyw", "jruby"],
            ProgramRole.InlineCode,
            "runs code its words hand it (-e; its script, its first word that is no option)",
            null,
            ["[-e] x"]),
        new(
            ["php"],
            ProgramRole.InlineCode,
            "runs code its words hand it (-r -B -R -E --run --process-begin --process-code --process-end; its script,"
                + " its first word that is no option or its -f's)",
            null,
            [
                "[-r] x", "[-B] x", "[-R] x", "[-E] x", "[--run] x", "[--process-begin] x", "[--process-code] x",
                "[--process-end] x",
            ]),
        new(
            ["R", "Rscript"],
            ProgramRole.InlineCode,
            "runs code its words hand it (-e; its script, its first word that is no option or its -f's)",
            null,
            ["[-e] x"]),
        new(
            ["lua", "luajit"],
            ProgramRole.InlineCode,
            "runs code its words hand it (-e; its script, its first word that is no option)",
            null,
            ["[-e] x"]),
        new(
            ["julia"],
            ProgramRole.InlineCode,
            "runs code its words hand it (-e --eval -E --print -L --load -J --sysimage -H --home -m --module --machine-file --bug-report;"
                + " its script, its first word that is no option)",
            null,
            [
                "[-e] x", "[--eval] x", "[-E] x", "[--print] x", "[-L] x", "[--load] x", "[-J] x", "[--sysimage] x", "[-H] x",
                "[--home] x", "[-m] x", "[--module] x", "[--machine-file] x", "[--bug-report] x",
            ]),
        new(
            ["osascript"],
            ProgramRole.InlineCode,
            "runs code its words hand it (-e; its script, its first word that is no option)",
            null,
            ["[-e] x"]),
        new(["tclsh", "wish"], ProgramRole.InlineCode, "runs code its words hand it (its script, its first word that is no option)", null, []),
        new(["expect"], ProgramRole.InlineCode, "runs code its words hand it (-c; its script, its first word that is no option)", null, ["[-c] x"]),
        new(
            ["awk", "gawk", "mawk", "nawk"],
            ProgramRole.InlineCode,
            "runs code its words hand it (-e --source; its program, its first word that is no option)",
            "awk",
            []),
        new(
            ["sed", "gsed"],
            ProgramRole.InlineCode,
            "runs code its words hand it (-e --expression; its script, its first word that is no option,"
                + " whose e command runs a command)",
            "sed",
            []),
        new(
            ["groovy", "scala", "kotlinc", "kotlin"],
            ProgramRole.InlineCode,
            "runs code its words hand it (-e; its script, its first word that is no option)",
            null,
            ["[-e] x"]),
        new(
            ["elixir", "iex"],
            ProgramRole.InlineCode,
            "runs code its words hand it (-e --eval; its script, its first word that is no option)",
            null,
            ["[-e] x", "[--eval] x"]),
        new(
            ["erl"],
            ProgramRole.InlineCode,
            "runs code its words hand it (-eval -s -S -run -args_file -boot -make -loader -rsh; its script,"
                + " its first word that is no option)",
            null,
            ["[-eval] x", "[-s] x", "[-S] x", "[-run] x", "[-args_file] x", "[-boot] x", "[-make] x", "[-loader] x", "[-rsh] x"]),
        new(
            ["escript"],
            ProgramRole.InlineCode,
            "runs code its words hand it (-eval; its script, its first word that is no option)",
            null,
            ["[-eval] x"]),
        new(
            ["ghc", "ghci", "runghc", "runhaskell"],
            ProgramRole.InlineCode,
            "runs code its words hand it (-e --run --frontend -pgm* -F -fplugin= -fplugin-library=; its script,"
                + " its first word that is no option)",
            null,
            ["[-e] x", "[--run] x", "[--frontend] x", "[-pgmx]", "[-F] x", "[-fplugin=x]", "[-fplugin-library=x]"]),
        new(
            ["racket"],
            ProgramRole.InlineCode,
            "runs code its words hand it (-e --eval; its script, its first word that is no option)",
            null,
            ["[-e] x", "[--eval] x"]),
        new(["guile"], ProgramRole.InlineCode, "runs code its words hand it (-c; its script, its first word that is no option)", null, ["[-c] x"]),
        new(
            ["sbcl", "clisp"],
            ProgramRole.InlineCode,
            "runs code its words hand it (--eval -x; its script, its first word that is no option)",
            null,
            ["[--eval] x", "[-x] x"]),
        new(
            ["gdb"],
            ProgramRole.InlineCode,
            "runs code its words hand it (-ex --eval-command -iex --init-eval-command -eiex --early-init-eval-command -x --command -ix --init-command -eix --early-init-command;"
                + " the program its first word that is no option names)",
            null,
            [
                "[-ex] x", "[--eval-command] x", "[-iex] x", "[--init-eval-command] x", "[-eiex] x", "[--early-init-eval-command] x",
                "[-x] x", "[--command] x", "[-ix] x", "[--init-command] x", "[-eix] x", "[--early-init-command] x",
            ]),
        new(
            ["lldb"],
            ProgramRole.InlineCode,
            "runs code its words hand it (-o --one-line -O --one-line-before-file -s --source;"
                + " the program its first word that is no option names)",
            null,
            ["[-o] x", "[--one-line] x", "[-O] x", "[--one-line-before-file] x", "[-s] x", "[--source] x"]),
        new(
            ["vim", "vi", "nvim", "ex", "view", "gvim", "vimdiff"],
            ProgramRole.InlineCode,
            "runs code its words hand it (-c --cmd -S; a word of its own that starts with '+')",
            "vim",
            []),
        new(
            ["emacs"],
            ProgramRole.InlineCode,
            "runs code its words hand it (--eval -eval --execute --load -l --funcall -f --script -x --user -u --init-directory -e -funcall -load"
                + " -execute -scriptload -scripteval -script -user -init-directory --dump-file -dump-file)",
            null,
            [
                "[--eval] x", "[-eval] x", "[--execute] x", "[--load] x", "[-l] x", "[--funcall] x", "[-f] x", "[--script] x",
                "[-x] x", "[--user] x", "[-u] x", "[--init-directory] x", "[-e] x", "[-funcall] x", "[-load] x", "[-execute] x",
                "[-scriptload] x", "[-scripteval] x", "[-script] x", "[-user] x", "[-init-directory] x", "[--dump-file] x",
                "[-dump-file] x",
            ]),
        new(["script"], ProgramRole.InlineCode, "runs code its words hand it (-c --command)", null, ["[-c] x", "[--command] x"]),
        new(["watch"], ProgramRole.InlineCode, "runs code its words hand it (its command, which it runs through 'sh -c')", "watch", []),
        new(["parallel"], ProgramRole.InlineCode, "runs code its words hand it (its command, which it runs through a shell)", "parallel", []),
        new(
            ["ssh", "slogin"],
            ProgramRole.InlineCode,
            "runs code its words hand it (-o ProxyCommand|LocalCommand|KnownHostsCommand|Match|PKCS11Provider|SecurityKeyProvider|XAuthLocation|Include;"
                + " its command after its destination, which the remote host's shell reads)",
            "ssh",
            []),
        new(["su", "sg"], ProgramRole.InlineCode, "runs code its words hand it (-c --command --session-command; the shell it starts)", "su", []),
        new(
            ["tmux"],
            ProgramRole.InlineCode,
            "runs code its words hand it (the command its new-session, new-window or split-window runs through its shell)",
            "tmux",
            []),
        new(["capsh"], ProgramRole.InlineCode, "runs code its words hand it (the words after its '--', which it hands its shell)", "capsh", []),
        new(["nix-shell"], ProgramRole.InlineCode, "runs code its words hand it (--run --command; the shell it starts)", "nix-shell", []),
        new(
            ["cross-env-shell"],
            ProgramRole.InlineCode,
            "runs code its words hand it (its words after its variables, which it hands a shell as one command line)",
            "cross-env-shell",
            []),
        new(
            ["cross-env"],
            ProgramRole.InlineCode,
            "runs code its words hand it (its words after its variables,"
                + " whose variables and escapes it rewrites before it runs them)",
            "cross-env",
            []),
        new(
            ["concurrently"],
            ProgramRole.InlineCode,
            "runs code its words hand it (each of its words that is no option, which it runs through a shell)",
            "concurrently",
            []),
        new(
            ["nodemon"],
            ProgramRole.InlineCode,
            "runs code its words hand it (-x --exec; its script, its first word that is no option)",
            null,
            ["[-x] x", "[--exec] x"]),
        new(
            ["watchexec"],
            ProgramRole.InlineCode,
            "runs code its words hand it (-s --shell; its command, the words after its options,"
                + " which it runs through a shell)",
            "watchexec",
            []),
        new(
            ["cargo-watch"],
            ProgramRole.InlineCode,
            "runs code its words hand it (-x --exec -s --shell)",
            null,
            ["[-x] x", "[--exec] x", "[-s] x", "[--shell] x"]),
        new(
            ["at", "batch"],
            ProgramRole.InlineCode,
            "runs code its words hand it (-f; the commands it reads, which it runs through a shell)",
            "at",
            []),
        new(
            ["pydoc"],
            ProgramRole.InlineCode,
            "runs code its words hand it (the module its first word that is no option names, which it imports)",
            null,
            []),
        new(
            ["git"],
            ProgramRole.OptionCode,
            "runs code or a command its options hand it (-c --config-env --exec-path=, rebase -x|--exec,"
                + " difftool -x|--extcmd, clone -u|--upload-pack|-c|--config|--template, fetch --upload-pack,"
                + " fetch-pack --upload-pack|--exec, pull --upload-pack, ls-remote --upload-pack, push --receive-pack|--exec,"
                + " send-pack --receive-pack|--exec, archive --exec,"
                + " send-email --sendmail-cmd|--smtp-server|--to-cmd|--cc-cmd|--header-cmd, grep -O|--open-files-in-pager,"
                + " daemon --access-hook, svn --authors-prog, shell -c, submodule foreach, submodule--helper foreach, bisect run,"
                + " hook run, filter-branch, instaweb, merge-index, for-each-repo, remote-ext)",
            null,
            [
                "[-c] x", "[--config-env] x", "[--exec-path=x]", "rebase [-x] x", "rebase [--exec] x", "difftool [-x] x",
                "difftool [--extcmd] x", "clone [-u] x", "clone [--upload-pack] x", "clone [-c] x", "clone [--config] x",
                "clone [--template] x", "fetch [--upload-pack] x", "fetch-pack [--upload-pack] x", "fetch-pack [--exec] x",
                "pull [--upload-pack] x", "ls-remote [--upload-pack] x", "push [--receive-pack] x", "push [--exec] x",
                "send-pack [--receive-pack] x", "send-pack [--exec] x", "archive [--exec] x", "send-email [--sendmail-cmd] x",
                "send-email [--smtp-server] x", "send-email [--to-cmd] x", "send-email [--cc-cmd] x", "send-email [--header-cmd] x",
                "grep [-O] x", "grep [--open-files-in-pager] x", "daemon [--access-hook] x", "svn [--authors-prog] x",
                "shell [-c] x", "submodule [foreach] x", "submodule--helper [foreach] x", "bisect [run] x", "hook [run] x",
                "config x", "merge x", "cherry-pick x", "revert x", "mergetool x", "web--browse x", "[filter-branch] x",
                "[instaweb] x", "[merge-index] x", "[for-each-repo] x", "[remote-ext] x",
            ]),
        new(
            ["make", "gmake", "mingw32-make"],
            ProgramRole.OptionCode,
            "runs code or a command its options hand it (-E --eval SHELL= MAKESHELL= .SHELLFLAGS= !=),"
                + " or a variable its words assign, which it expands and gives every command it runs",
            null,
            ["[-E] x", "[--eval] x", "[SHELL=x]", "[MAKESHELL=x]", "[.SHELLFLAGS=x]", "[X!=x]"]),
        new(
            ["tar", "gtar", "bsdtar"],
            ProgramRole.OptionCode,
            "runs code or a command its options hand it (-I --use-compress-program --to-command -F --info-script --new-volume-script --rmt-command --rsh-command --checkpoint-action=exec)",
            null,
            [
                "[-I] x", "[--use-compress-program] x", "[--to-command] x", "[-F] x", "[--info-script] x", "[--new-volume-script] x",
                "[--rmt-command] x", "[--rsh-command] x", "[--checkpoint-action=exec=x]",
            ]),
        new(
            ["rsync"],
            ProgramRole.OptionCode,
            "runs code or a command its options hand it (-e --rsh --rsync-path -M --remote-option --dparam)",
            null,
            ["[-e] x", "[--rsh] x", "[--rsync-path] x", "[-M] x", "[--remote-option] x", "[--dparam] x"]),
        new(
            ["scp"],
            ProgramRole.OptionCode,
            "runs code or a command its options hand it (-S -D -o ProxyCommand|LocalCommand|KnownHostsCommand|Match|PKCS11Provider|SecurityKeyProvider|XAuthLocation|Include)",
            null,
            ["[-S] x", "[-D] x", "[-o] ProxyCommand=x"]),
        new(
            ["sftp"],
            ProgramRole.OptionCode,
            "runs code or a command its options hand it (-S -D -o ProxyCommand|LocalCommand|KnownHostsCommand|Match|PKCS11Provider|SecurityKeyProvider|XAuthLocation|Include)",
            null,
            ["[-S] x", "[-D] x", "[-o] ProxyCommand=x"]),
        new(
            ["rg"],
            ProgramRole.OptionCode,
            "runs code or a command its options hand it (--pre --hostname-bin)",
            null,
            ["[--pre] x", "[--hostname-bin] x"]),
        new(
            ["java", "javaw"],
            ProgramRole.OptionCode,
            "runs code or a command its options hand it (-XX:OnError= -XX:OnOutOfMemoryError= -javaagent:* -agentlib:* -agentpath:* @*)",
            null,
            ["[-XX:OnError=x]", "[-XX:OnOutOfMemoryError=x]", "[-javaagent:x]", "[-agentlib:x]", "[-agentpath:x]", "[@x]"]),
        new(["nohup"], ProgramRole.Wrapper, Wraps, null, [], "[make]"),
        new(["nice"], ProgramRole.Wrapper, Wraps, null, [], "[make]"),
        new(["time"], ProgramRole.Wrapper, Wraps, null, [], "[make]"),
        new(["timeout"], ProgramRole.Wrapper, Wraps, null, [], "1 [make]"),
        new(["exec"], ProgramRole.Wrapper, Wraps, null, [], "[make]"),
        new(["command"], ProgramRole.Wrapper, Wraps, null, [], "[make]"),
        new(["builtin"], ProgramRole.Wrapper, Wraps, null, [], "[make]"),
        new(["busybox"], ProgramRole.Wrapper, Wraps, null, [], "[make]"),
        new(
            ["xargs"],
            ProgramRole.Wrapper,
            Wraps + ", and rewrites that command's words by what it reads where these options say so (-I -i --replace)",
            null,
            ["[-I] x", "[-i] x", "[--replace] x"],
            "[make]"),
        new(["setsid"], ProgramRole.Wrapper, Wraps, null, [], "[make]"),
        new(["stdbuf"], ProgramRole.Wrapper, Wraps, null, [], "[make]"),
        new(["ionice"], ProgramRole.Wrapper, Wraps, null, [], "[make]"),
        new(["taskset"], ProgramRole.Wrapper, Wraps, null, [], "1 [make]"),
        new(
            ["flock"],
            ProgramRole.Wrapper,
            Wraps + ", and code or a command its options hand it (-c --command)",
            null,
            ["[-c] x", "[--command] x"],
            "1 [make]"),
        new(["chroot"], ProgramRole.Wrapper, Wraps, null, [], "1 [make]"),
        new(
            ["sudo"],
            ProgramRole.Wrapper,
            Wraps + ", and code or a command its options hand it (-s --shell -i --login),"
                + " or a variable its words give that command which chooses what it runs",
            null,
            ["[-s] x", "[--shell] x", "[-i] x", "[--login] x"],
            "[make]"),
        new(["doas"], ProgramRole.Wrapper, Wraps, null, [], "[make]"),
        new(["pkexec"], ProgramRole.Wrapper, Wraps, null, [], "[make]"),
        new(["gosu", "su-exec", "envuidgid", "setuidgid", "envdir"], ProgramRole.Wrapper, Wraps, null, [], "1 [make]"),
        new(["eatmydata"], ProgramRole.Wrapper, Wraps, null, [], "[make]"),
        new(["caffeinate"], ProgramRole.Wrapper, Wraps, null, [], "[make]"),
        new(["unbuffer"], ProgramRole.Wrapper, Wraps, null, [], "[make]"),
        new(["chronic"], ProgramRole.Wrapper, Wraps, null, [], "[make]"),
        new(["dumb-init"], ProgramRole.Wrapper, Wraps, null, [], "[make]"),
        new(["pgrphack", "call"], ProgramRole.Wrapper, Wraps, null, [], "[make]"),
        new(["setlock"], ProgramRole.Wrapper, Wraps, null, [], "1 [make]"),
        new(["softlimit"], ProgramRole.Wrapper, Wraps, null, [], "[make]"),
        new(["proxychains"], ProgramRole.Wrapper, Wraps, null, [], "[make]"),
        new(
            ["env"],
            ProgramRole.Wrapper,
            Wraps + ", and code or a command its options hand it (-S --split-string),"
                + " or a variable its words give that command which chooses what it runs",
            null,
            ["[-S] x", "[--split-string] x"],
            "[make]"),
        new(["find"], ProgramRole.Wrapper, Wraps, null, [], "-exec [make]"),
        new(["fd", "fdfind"], ProgramRole.Wrapper, Wraps, null, [], "-x [make]"),
        new(
            ["wsl"],
            ProgramRole.Wrapper,
            Wraps + ", and hands the words after its options to its distribution's default shell as one command line,"
                + " but those after its -e or --exec",
            "x",
            [],
            "-e [make]"),
        new(["chrt"], ProgramRole.Wrapper, Wraps, null, [], "make"),
        new(
            [
                "prlimit", "numactl", "cpulimit", "torsocks", "faketime", "ltrace", "valgrind", "dtach", "abduco",
                "setpriv", "setarch", "linux32", "linux64", "uname26", "i386", "x86_64", "xvfb-run", "dbus-run-session",
                "dbus-launch", "systemd-inhibit", "ssh-agent", "start", "screen", "fakeroot", "fakeroot-sysv", "fakeroot-tcp",
                "tini", "ifne", "sandbox-exec", "mono", "wine",
            ],
            ProgramRole.Wrapper,
            Wraps,
            null,
            [],
            "make"),
        new(["firejail"], ProgramRole.Wrapper, Wraps, null, [], "make"),
        new(["unshare"], ProgramRole.Wrapper, Wraps, null, [], "make"),
        new(["nsenter"], ProgramRole.Wrapper, Wraps, null, [], "make"),
        new(["daemonize"], ProgramRole.Wrapper, Wraps, null, [], "make"),
        new(["systemd-run"], ProgramRole.Wrapper, Wraps, null, [], "make"),
        new(
            ["run0"],
            ProgramRole.Wrapper,
            Wraps + ", and code or a command its options hand it (--via-shell -i --login)",
            null,
            ["[--via-shell] x", "[-i] x", "[--login] x", "[--lo] x", "--chdir=/x make"],
            "make"),
        new(["bwrap"], ProgramRole.Wrapper, Wraps, null, [], "make"),
        new(["chpst"], ProgramRole.Wrapper, Wraps, null, [], "make"),
        new(
            ["runuser"],
            ProgramRole.Wrapper,
            Wraps + ", and code or a command its options hand it (-c --command --session-command)",
            null,
            ["[-c] x", "[--command] x", "[--session-command] x"],
            "make"),
        new(["entr"], ProgramRole.Wrapper, Wraps + ", and code or a command its options hand it (-s)", null, ["[-s] x"], "make"),
        new(
            ["strace"],
            ProgramRole.Wrapper,
            Wraps + ", and code or a command its options hand it (-o ||! --output=||!)",
            null,
            ["[-o] |x", "[--output=|x]"],
            "make"),
        new(["docker", "podman", "nerdctl", "kubectl", "lxc", "incus", "distrobox", "toolbox"], ProgramRole.Wrapper, Wraps, null, [], "make"),
        new(
            ["nix", "nix-build", "nix-channel", "nix-collect-garbage", "nix-copy-closure", "nix-daemon", "nix-env", "nix-hash",
             "nix-instantiate", "nix-prefetch-url", "nix-store"],
            ProgramRole.Wrapper,
            Wraps,
            null,
            [],
            "make"),
        new(["bunx", "pipx", "dnx", "pdm", "pipenv", "pipenv-resolver", "hatch", "bundle", "bundler", "pip"], ProgramRole.Wrapper, Wraps, null, [], "make"),
        new(["dotnet"], ProgramRole.Wrapper, Wraps, null, [], "make"),
        new(["uv", "uvx", "uvw"], ProgramRole.Wrapper, Wraps, null, [], "make"),
        new(["poetry"], ProgramRole.Wrapper, Wraps, null, [], "make"),
        new(["conda", "mamba", "micromamba"], ProgramRole.Wrapper, Wraps, null, [], "make"),
        new(["gem"], ProgramRole.Wrapper, Wraps, null, [], "make"),
        new(["composer", "composer.phar"], ProgramRole.Wrapper, Wraps, null, [], "make"),
        new(["cmake"], ProgramRole.Wrapper, Wraps, null, [], "make"),
        new(["ctest"], ProgramRole.Wrapper, Wraps, null, [], "make"),
        new(["dart"], ProgramRole.Wrapper, Wraps, null, [], "make"),
        new(["flutter"], ProgramRole.Wrapper, Wraps, null, [], "make"),
        new(["jest"], ProgramRole.Wrapper, Wraps, null, [], "make"),
        new(["vitest"], ProgramRole.Wrapper, Wraps, null, [], "make"),
        new(["pytest", "py.test"], ProgramRole.Wrapper, Wraps, null, [], "make"),
        new(["mvn", "mvnDebug", "mvnw", "mvnwDebug"], ProgramRole.Wrapper, Wraps, null, [], "make"),
        new(["gradle", "gradlew"], ProgramRole.Wrapper, Wraps, null, [], "make"),
        new(
            ["corepack"],
            ProgramRole.Wrapper,
            Wraps + ", and runs by its up the install of the package manager its project names, which none of its words names",
            null,
            ["[up]"],
            "[make]"),
        new(["volta"], ProgramRole.InlineCode, "runs code its words hand it (the program its run starts, which this table does not read)", "volta", []),
        new(["mise"], ProgramRole.InlineCode, "runs code its words hand it (the program its exec or x starts, which this table does not read)", "mise", []),
        new(["fnm"], ProgramRole.InlineCode, "runs code its words hand it (the program its exec starts, which this table does not read)", "fnm", []),
        new(["asdf"], ProgramRole.InlineCode, "runs code its words hand it (the program its exec starts, which this table does not read)", "asdf", []),
        new(["rustup"], ProgramRole.OptionCode, "runs code or a command its options hand it (run)", null, ["[run] x", "+nightly [run] x", "component add x"]),
        new(["pyenv"], ProgramRole.OptionCode, "runs code or a command its options hand it (exec, do)", null, ["[exec] x", "[do] 3.12 x", "install x"]),
        new(["rbenv"], ProgramRole.OptionCode, "runs code or a command its options hand it (exec)", null, ["[exec] x", "install x"]),
        new(["nodenv"], ProgramRole.OptionCode, "runs code or a command its options hand it (exec)", null, ["[exec] x", "install x"]),
        new(["goenv"], ProgramRole.OptionCode, "runs code or a command its options hand it (exec)", null, ["[exec] x", "install x"]),
        new(["jenv"], ProgramRole.OptionCode, "runs code or a command its options hand it (exec)", null, ["[exec] x", "add x"]),
        new(["plenv"], ProgramRole.OptionCode, "runs code or a command its options hand it (exec)", null, ["[exec] x", "install x"]),
        new(["phpenv"], ProgramRole.OptionCode, "runs code or a command its options hand it (exec)", null, ["[exec] x", "install x"]),
        new(["luaenv"], ProgramRole.OptionCode, "runs code or a command its options hand it (exec)", null, ["[exec] x", "install x"]),
        new(["scalaenv"], ProgramRole.OptionCode, "runs code or a command its options hand it (exec)", null, ["[exec] x", "install x"]),
        new(["sbtenv"], ProgramRole.OptionCode, "runs code or a command its options hand it (exec)", null, ["[exec] x", "install x"]),
        new(["crenv"], ProgramRole.OptionCode, "runs code or a command its options hand it (exec)", null, ["[exec] x", "install x"]),
        new(["exenv"], ProgramRole.OptionCode, "runs code or a command its options hand it (exec)", null, ["[exec] x", "install x"]),
        new(["swiftenv"], ProgramRole.OptionCode, "runs code or a command its options hand it (exec)", null, ["[exec] x", "install x"]),
        new(["nvs"], ProgramRole.OptionCode, "runs code or a command its options hand it (run, exec)", null, ["[run] 20 x", "[exec] 20 x", "add x"]),
        new(
            ["n"],
            ProgramRole.OptionCode,
            "runs code or a command its options hand it (run, use, as, exec)",
            null,
            ["[run] 20 x", "[use] 20 x", "[as] 20 x", "[exec] 20 x", "--arch run [exec] 20 x", "-q [exec] 20 x", "lts x"]),
        new(
            ["nave"],
            ProgramRole.OptionCode,
            "runs code or a command its options hand it (use, auto, exit, named, test, install, usemain, cache ls)",
            null,
            [
                "[use] 20 x", "[use] 20", "[auto] web x", "[exit] x", "[named] web 20 x", "[test] 20", "[install] 20", "[usemain] 20",
                "cache [ls] -exec x ;", "cache tree", "cache clear", "ls",
            ]),
        new(
            // Its one plain word here is its own x, the short name of its exec.
            ["vfox"],
            ProgramRole.OptionCode,
            "runs code or a command its options hand it (exec, x, plugin test|run)",
            "x",
            ["[exec] nodejs@20 -- x", "[x] nodejs@20 x", "plugin [test] .", "plugin [run] . PreInstall", "plugin add x", "ls"]),
        new(
            ["zvm"],
            ProgramRole.OptionCode,
            "runs code or a command its options hand it (run, exec)",
            null,
            ["[run] 0.13.0 x", "[exec] master x", "--color off [run] x", "-color off [run] x", "--color run x", "-color run x", "ls"]),
        new(["dvm"], ProgramRole.OptionCode, "runs code or a command its options hand it (exec)", null, ["[exec] x", "ls"]),
        new(
            ["hermit"],
            ProgramRole.OptionCode,
            "runs code or a command its options hand it (exec, test)",
            null,
            ["[exec] x", "[test] x", "--level warn [exec] x", "--env CI=1 [exec] x", "--env=CI=1 [exec] x", "--env exec status", "--user-config exec status", "status"]),
        new(
            ["puro"],
            ProgramRole.OptionCode,
            "runs code or a command its options hand it (--git-executable, flutter, dart, pub, run, eval, repl, build-shell, build-env, buildenv,"
                + " engine build-shell|build-env|buildenv)",
            null,
            [
                "[flutter] x", "[dart] x", "[pub] get", "[run] x", "[eval] x", "[repl]", "[build-shell] x", "[build-env] x", "[buildenv] x",
                "engine [build-shell] dev x", "engine [build-env] dev x", "engine [buildenv] dev x", "engine prepare", "-e stable [flutter] x",
                "[--git-executable] x ls", "[--git-executable=x] ls", "--env run ls", "ls",
            ]),
        new(
            ["nodebrew"],
            ProgramRole.OptionCode,
            "runs code or a command its options hand it (exec, compile, migrate-package, migrate_package)",
            null,
            ["[exec] v20 -- x", "[compile] v20", "[migrate-package] v20", "[migrate_package] v20", "ls"]),
        new(
            ["fvm"],
            ProgramRole.OptionCode,
            "runs code or a command its options hand it (flutter, dart, exec, spawn)",
            null,
            ["[flutter] x", "[dart] x", "[exec] x", "[spawn] 3.19 x", "--verbose [exec] x", "install x"]),
        new(["elan"], ProgramRole.OptionCode, "runs code or a command its options hand it (run)", null, ["[run] stable x", "show x"]),
        new(["swiftly"], ProgramRole.OptionCode, "runs code or a command its options hand it (run)", null, ["[run] x", "install x"]),
        new(
            ["rye"],
            ProgramRole.OptionCode,
            "runs code or a command its options hand it (--env-file, run, test, build, sync, add, remove, lock, install, init, self,"
                + " tools install, toolchain register)",
            null,
            [
                "[run] x", "[test]", "[build]", "[sync]", "[add] x", "[remove] x", "[lock]", "[install] x", "[init]", "[self] update",
                "tools [install] x", "toolchain [register] x", "[--env-file] .env lint", "[--env-file=.env] lint",
                "lint x", "check x", "fmt x", "format x", "config x", "fetch x", "make-req", "pin x",
                "publish", "show", "uninstall x", "version", "list", "tools list", "tools uninstall x", "toolchain list",
                "toolchain fetch x", "toolchain remove x",
            ]),
        new(["proto"], ProgramRole.InlineCode, "runs code its words hand it (the tool its run or exec starts, which this table does not read)", "proto", []),
        new(["pkgx"], ProgramRole.InlineCode, "runs code its words hand it (the program its words name, which this table does not read)", "pkgx", []),
        new(["direnv"], ProgramRole.InlineCode, "runs code its words hand it (the .envrc its exec, export and reload evaluate, and the command its exec starts)", "direnv", []),
        new(["devbox"], ProgramRole.InlineCode, "runs code its words hand it (the script or the command its run starts, which this table does not read)", "devbox", []),
        new(["chruby-exec"], ProgramRole.InlineCode, "runs code its words hand it (the command after its '--', which it hands a login shell as a line)", "chruby-exec", []),
        new(["rvm"], ProgramRole.InlineCode, "runs code its words hand it (the command its do or exec starts, which this table does not read)", "rvm", []),
        new(["ghcup"], ProgramRole.InlineCode, "runs code its words hand it (the command its run starts, which this table does not read)", "ghcup", []),
        new(["aqua"], ProgramRole.InlineCode, "runs code its words hand it (the command its exec starts, which this table does not read)", "aqua", []),
        new(["opam"], ProgramRole.InlineCode, "runs code its words hand it (the command its exec starts, which this table does not read)", "opam", []),
        new(
            ["npx", "npm"],
            ProgramRole.Wrapper,
            Wraps + ", and code or a command its options hand it (-c --call)",
            null,
            ["[-c] x", "[--call] x"],
            "make"),
        new(
            ["pnpm", "pn", "pnpx", "pnx"],
            ProgramRole.Wrapper,
            Wraps + ", and code or a command its options hand it (-c --shell-mode)",
            null,
            ["[-c] x", "[--shell-mode] x"],
            "make"),
        new(["yarn", "yarnpkg"], ProgramRole.Wrapper, Wraps + ", and code or a command its options hand it (exec)", null, ["[exec] x"], "make"),
        new(["pixi"], ProgramRole.Wrapper, Wraps + ", and code or a command its options hand it (run)", null, ["[run] x"], "make"),
        new(
            ["go"],
            ProgramRole.Wrapper,
            Wraps + ", and code or a command its options hand it (-exec --exec -toolexec --toolexec)",
            null,
            ["[-exec] x", "[--exec] x", "[-toolexec] x", "[--toolexec] x"],
            "make"),
        new(["cargo"], ProgramRole.Wrapper, Wraps + ", and code or a command its options hand it (--config)", null, ["[--config] x"], "make"),
    ];

    /// <summary>The first name of each row read here, a row of the theory each.</summary>
    public static TheoryData<string> RowNames() => new(Table.Select(reading => reading.Names[0]));

    /// <summary>
    /// Each row of the table is told by each of its names and read as its programs' docs say: what it does with its words
    /// and what a refusal says of it - the options that hand it code or a command, its subcommands' and their actions', the
    /// place it takes code from besides; whether its one plain word is code - the program's own name where any word of it
    /// may be code (cmd, awk, ssh, watch), the word itself where a wrapper hands its words to a shell (wsl), none where only
    /// its options hand it code (a shell's or an interpreter's script, a debugger's program); each of its code options and
    /// each of its subcommands' handing it code, the word in brackets the one that does, and none where a subcommand's words
    /// only choose what runs (git config, merge); and, for a wrapper, where its command begins past its own words - at the
    /// word in brackets, untold where its row does not read its words. Red where a row, a name of it, its role, its
    /// optionsOnly, one of its code options or a wrapper's start is gone or changed.
    /// </summary>
    /// <param name="program">The row's first name.</param>
    [Theory]
    [MemberData(nameof(RowNames))]
    public void EachRow_IsToldByEachOfItsNames_AndReadAsItsDocsSay(string program)
    {
        var reading = Table.Single(each => each.Names[0] == program);
        var row = ProgramTable.RowOf(program) ?? throw new InvalidOperationException($"'{program}' is in no row");

        Assert.Equal(reading.Names, row.Names);
        Assert.All(reading.Names, name => Assert.Same(row, ProgramTable.RowOf(name)));
        Assert.Equal((reading.Role, reading.Said), (row.Role, row.Said));
        Assert.Equal(reading.Plain, ProgramTable.HandsCode(row, [program, "x"]));
        Assert.All(
            reading.Hands,
            probe =>
            {
                var (words, at) = Marked(probe);

                Assert.Equal(at < 0 ? null : words[at], ProgramTable.HandsCode(row, [program, .. words]));
            });

        if (row.Role == ProgramRole.Wrapper)
        {
            var (words, at) = Marked(reading.Begins!);
            var start = CommandAt([program, .. words]);

            Assert.Equal<(bool, int?, string?)>((at >= 0, at < 0 ? null : at + 1, null), (start.Read, start.Index, start.Handing));
        }
    }

    /// <summary>
    /// Every row of the table is read above, once, in the table's order, and no other: a row added to the table and not read
    /// there, or read there and gone from the table, is red.
    /// </summary>
    [Fact]
    public void EveryRowOfTheTable_IsToldOnce()
        => Assert.Equal(ProgramTable.Rows.Select(row => row.Names[0]), Table.Select(reading => reading.Names[0]));

    /// <summary>
    /// A package manager or a package runner is known by every name its package installs it under, each read as the program
    /// it starts: npm's package installs npm and npx (npm/cli's package.json bin); pnpm's pnpm, pn, pnpx and pnx (pnpm
    /// 11.29.0's pnpm11/pnpm/package.json bin, pnpm 12.28.0's pnpm/npm/pnpm/package.json bin); yarn's yarn and yarnpkg (yarn
    /// 1.22.22's package.json bin, @yarnpkg/cli-dist 4.9.2's); bun's bun, and bunx, its x as a runner of a package of its own
    /// (the bun package's bin); uv's uv, uvx and uvw (uv's crates/uv/src/bin); corepack's corepack, and pnpm, pnpx, yarn
    /// and yarnpkg, each its manager's (corepack 0.37.0's package.json bin); Composer's composer.phar, its installer's, and
    /// composer, a global install's (getcomposer.org/doc/00-intro.md); pipx's pipx (pipx 1.8.0's pyproject.toml scripts),
    /// pdm's pdm (pdm 2.26.1's), pipenv's pipenv and pipenv-resolver (pipenv 2025.0.4's), hatch's hatch (hatch 1.14.2's),
    /// poetry's poetry (poetry 2.2.1's), conda's conda (conda 25.9.1's); pip's pip, and pip3 and pip3.X, which pip writes
    /// for itself, read as pip by the version after its name (pip 25.3's pyproject.toml scripts, its
    /// operations/install/wheel.py); mamba's mamba and micromamba, one program (mamba 2.3.2's micromamba/CMakeLists.txt);
    /// RubyGems' gem (3.7.2's commands/setup_command.rb); the bundler gem's bundle and bundler (its bundler.gemspec);
    /// pixi's pixi (pixi 0.58.0's crates/pixi/Cargo.toml); cargo's cargo (cargo 0.99.0's Cargo.toml [[bin]]); nix's nix and,
    /// as links to it, nix-build, nix-channel, nix-collect-garbage, nix-copy-closure, nix-daemon, nix-env, nix-hash,
    /// nix-instantiate, nix-prefetch-url and nix-store, each the command of nix's own its name starts, and nix-shell, which
    /// runs a shell command and is a row of its own (nix 2.36.0's src/nix/meson.build nix_symlinks, src/nix/main.cc); and the
    /// .NET SDK's dotnet, and dnx, the dnx.cmd beside dotnet.exe
    /// that runs a tool package by dotnet's dnx (dotnet/sdk v10.0.100's src/Layout/redist/dnx.cmd); the test runners' and
    /// build tools' own: pytest's pytest and py.test (pytest 9.2.0's pyproject.toml scripts), jest's jest (jest 30.5.2's
    /// packages/jest/package.json bin), vitest's vitest (vitest 5.1.2's packages/vitest/package.json bin), the Flutter
    /// SDK's dart and flutter (Flutter 3.38.5's bin), Maven's mvn and mvnDebug, which starts mvn with its words (Maven
    /// 3.10.3's apache-maven/src/bin), its wrapper's mvnw and mvnwDebug (Maven Wrapper 3.3.4's
    /// maven-wrapper-distribution/src/resources), Gradle's gradle (Gradle 9.9.4's installation guide) and its wrapper's
    /// gradlew (its repository's). The names of one program share its row. Red where a name its package installs is read as
    /// a program the table does not know, or as another program than the one it starts.
    /// </summary>
    /// <param name="program">The names its package installs that start the program itself, read by one row.</param>
    /// <param name="ownRunners">The names its package installs that run something else of its own, each read by a row.</param>
    /// <param name="versions">The names its package installs that are the program's with a version after it, read by its row.</param>
    [Theory]
    [InlineData(new[] { "npm", "npx" }, new string[0], new string[0])]
    [InlineData(new[] { "pnpm", "pn", "pnpx", "pnx" }, new string[0], new string[0])]
    [InlineData(new[] { "yarn", "yarnpkg" }, new string[0], new string[0])]
    [InlineData(new[] { "bun" }, new[] { "bunx" }, new string[0])]
    [InlineData(new[] { "uv", "uvx", "uvw" }, new string[0], new string[0])]
    [InlineData(new[] { "corepack" }, new[] { "pnpm", "pnpx", "yarn", "yarnpkg" }, new string[0])]
    [InlineData(new[] { "composer", "composer.phar" }, new string[0], new string[0])]
    [InlineData(new[] { "pipx" }, new string[0], new string[0])]
    [InlineData(new[] { "pdm" }, new string[0], new string[0])]
    [InlineData(new[] { "pipenv", "pipenv-resolver" }, new string[0], new string[0])]
    [InlineData(new[] { "hatch" }, new string[0], new string[0])]
    [InlineData(new[] { "poetry" }, new string[0], new string[0])]
    [InlineData(new[] { "conda" }, new string[0], new string[0])]
    [InlineData(new[] { "pip" }, new string[0], new[] { "pip3", "pip3.14" })]
    [InlineData(new[] { "mamba", "micromamba" }, new string[0], new string[0])]
    [InlineData(new[] { "gem" }, new string[0], new string[0])]
    [InlineData(new[] { "bundle", "bundler" }, new string[0], new string[0])]
    [InlineData(new[] { "pixi" }, new string[0], new string[0])]
    [InlineData(new[] { "cargo" }, new string[0], new string[0])]
    [InlineData(
        new[]
        {
            "nix", "nix-build", "nix-channel", "nix-collect-garbage", "nix-copy-closure", "nix-daemon", "nix-env", "nix-hash",
            "nix-instantiate", "nix-prefetch-url", "nix-store",
        },
        new[] { "nix-shell" },
        new string[0])]
    [InlineData(new[] { "dotnet" }, new[] { "dnx" }, new string[0])]
    [InlineData(new[] { "pytest", "py.test" }, new string[0], new string[0])]
    [InlineData(new[] { "jest" }, new string[0], new string[0])]
    [InlineData(new[] { "vitest" }, new string[0], new string[0])]
    [InlineData(new[] { "dart" }, new string[0], new string[0])]
    [InlineData(new[] { "flutter" }, new string[0], new string[0])]
    [InlineData(new[] { "mvn", "mvnDebug" }, new string[0], new string[0])]
    [InlineData(new[] { "mvnw", "mvnwDebug" }, new string[0], new string[0])]
    [InlineData(new[] { "gradle" }, new string[0], new string[0])]
    [InlineData(new[] { "gradlew" }, new string[0], new string[0])]
    public void EachPackage_IsKnownByEveryNameItInstalls(string[] program, string[] ownRunners, string[] versions)
    {
        var row = Assert.IsType<ProgramRow>(ProgramTable.RowOf(program[0]));

        Assert.All(program, name => Assert.Same(row, ProgramTable.RowOf(name)));
        Assert.All(program, name => Assert.Contains(name, row.Names));
        Assert.All(ownRunners, name => Assert.Contains(name, Assert.IsType<ProgramRow>(ProgramTable.RowOf(name)).Names));
        Assert.All(versions, name => Assert.Same(row, ProgramTable.RowOf(name)));
        Assert.All(versions, name => Assert.DoesNotContain(name, row.Names));
    }

    /// <summary>The words a probe writes, and the index among them of the one in brackets; -1 where none is.</summary>
    /// <param name="probe">The words, parted by blanks, one of them in brackets or none.</param>
    private static (string[] Words, int At) Marked(string probe)
    {
        var words = probe.Split(' ');
        var at = Array.FindIndex(words, word => word.StartsWith('[') && word.EndsWith(']'));

        if (at >= 0)
        {
            words[at] = words[at][1..^1];
        }

        return (words, at);
    }

    /// <summary>A row of the table as its programs' docs read it.</summary>
    /// <param name="Names">Its names, in the table's order.</param>
    /// <param name="Role">What the program does with its words.</param>
    /// <param name="Said">What a refusal says of it.</param>
    /// <param name="Plain">
    /// The word that hands it code where its one word is a plain one (<c>x</c>): its name, where any word of it may be code,
    /// or that word, where a wrapper hands its words to a shell; none where none does.
    /// </param>
    /// <param name="Hands">Its words that hand it code or a command, the one that does in brackets (<c>rebase [-x] x</c>); none in brackets where none does.</param>
    /// <param name="Begins">
    /// A wrapper's words up to its command's first, that one in brackets; none in brackets where its row does not read where
    /// its command begins. None for a program that is no wrapper.
    /// </param>
    private sealed record Reading(string[] Names, ProgramRole Role, string Said, string? Plain, string[] Hands, string? Begins = null);
}
