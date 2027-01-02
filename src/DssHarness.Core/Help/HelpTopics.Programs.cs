using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Repository;

namespace DssHarness.Core.Help;

/// <summary>What help says of the programs an agent runs by <c>run_program</c> and <c>run_programs</c>.</summary>
public static partial class HelpTopics
{
    /// <summary>What the two tools run, refuse and are held by; the tool runtime's topic holds it.</summary>
    internal static string ProgramsProse { get; } =
        $"{AgentProgramCalls.ToolName}, under run, runs one program with its arguments, each a word of its own handed to it as given, and "
        + "answers its exit code and its output, a page at a time - or, with out, the code and the file the output was written to, a place the "
        + $"agent may write and never a file git tracks. {AgentProgramCalls.ListToolName} runs a list of them in turn: the first that exits "
        + "other than 0, or is refused, stops it, and the answer says each one's code and which were not run. Neither is a shell. Refused are "
        + "a shell, by its name and by the file a link leads to; a program that only starts another or hands its words to a shell (env, xargs, "
        + "sudo, busybox, docker, watch, ssh, arch), for the call names that program itself; a verb or an option that may start one its words do not tell - npm run and every "
        + "verb of npm, pnpm and yarn but those that keep packages or start a package's program, go generate, sort --compress-program, "
        + "gcc -fplugin, find or fd with -exec; a word that is itself a command, or names a program a build tool starts - an event or a tool's path given dotnet or msbuild by -p, a value "
        + "of make's that holds a letter a shell reads, a quote and a backslash among them, or names a program refused here (CC=clang is given), a launcher or a checker of cmake's that is one, ninja -t msvc, npm's --script-shell, --git and --browser, a linker given cargo or go - where one they tell (uv run pytest, poetry run, cmake -E env) is judged as the one "
        + "the call names is, uv run git refused, and on Windows npx, poetry run, pipenv run and conda run are refused, for cmd.exe reads their words; git "
        + $"and this tool, whose work {AgentTools.GitHistory}, {AgentTools.HarnessRead} and the leg tools do; and a script a shell runs that "
        + $"lies where an agent's work can write, the repository's gradlew among them, which a runner of config.json runs through {AgentLegCalls.RunRunnerToolName}. "
        + "The systems differ in one thing: on Linux and macOS an installed script a shell runs - pyenv's python, mvn, flutter - is run, for "
        + "its words reach it one by one, and on Windows every .cmd and .bat is refused wherever it lies, npx among them, for cmd.exe "
        + "reads their words by its own grammar, but npm's and one npm or pnpm wrote for a program of a package (node_modules/.bin/eslint, pnpm), for the script it names is started with Node.js in its place, unless another program would start it (uv run, cmake -E env); there a program is started from this machine's own drives alone, never from a share, a device, "
        + "a file's stream or a drive's own directory. A script's first line is judged with every word of it, as a program the call names is. A "
        + $"file under {HarnessLayout.DownloadsDirectoryName}, which holds what was fetched from the web, is data: a program that only reads takes it "
        + "(cat, head, tail, wc, ls, diff, grep, rg, find, fd, jq, and sort without -o; sed and awk where there is isolation), and so does a script or "
        + "a program of the agent's own, named by its path, as its arguments (python tools/read.py, dotnet run --project tools --). It is never run, "
        + "built, loaded, installed or copied, whatever word names it, nor written elsewhere by out, and a directory that holds it is neither packed nor copied "
        + "whole; no program lists or unpacks an archive fetched, which web_download does itself, with unpack: true. What an agent writes "
        + "itself of what it read there is its own work. No list of names is complete: a shell copied under another name, or one a program starts by "
        + "itself, as python can, is not told, and what holds it is the isolation the program runs in - so where the machine has none, only a program the agent's own "
        + "tree holds, its work's, but no package manager put there, and one this tool knows to do its own work are run: a language's (python, node), a compiler (gcc, clang, cl), a "
        + "build, test or package tool (dotnet, cargo, go, pytest, make, ninja), a linter or formatter (ruff, eslint, clang-tidy), what reads files "
        + "(rg, find, tar, cat, jq); any other is refused, a script by what its first line has run it, and a runner of config.json starts it. There a package manager installs only where no script of "
        + "a package runs, whether it comes from a registry, a git repository, a directory, a tarball or a workspace: npm from npm 11 on, told by its own package.json beside the file started, "
        + "its environment saying so; and composer from 2.2.0 on, told by its own file, given --no-scripts and --no-plugins, so it runs no script of the project's and loads no plugin. The answer says so. Either installs in the folder directory names, npm install with directory tools/web, and an option of theirs that names one (--prefix, -C, --working-dir, -d) is refused everywhere, for npm on Windows then installs there the folder it was started in. An npm started in a folder with no package.json, which would work in the nearest above that has one, is refused everywhere too, but for a verb that only asks, as npm view, and one in a workspace of a folder above the tree, and of none of the tree, is given --no-workspaces, which the answer says; a composer.json that names a directory outside the tree is refused, and composer reads that file whatever COMPOSER names. npm keeps its cache, its logs and what it packs where it does by itself, whatever an .npmrc says; -w, --workspaces and an .npmrc that names a workspace or another file of settings are refused: install in the workspace's own folder, named in directory. An older one, one whose version cannot be read "
        + "there, as a version manager's, npm's -g, an option not known to leave the scripts off, and every other package manager - pnpm, yarn, bun, pip, uv, poetry, pipenv, pdm, hatch, conda, pixi, gem, bundle - are refused by name, "
        + "but for their verbs that only read - pnpm's and yarn's too, for either may first run another version of itself the project names, as an npm whose version cannot be read may -, and run where there is isolation; what is installed already runs: python, pytest, bundle exec, and uv run, which runs what is installed and installs nothing. bun <script>, bun test, deno run and deno test fetch nothing a script imports there, for the tool gives bun --no-install and deno --cached-only: "
        + "what is there runs, and the runtime says what is missing; one started by a script's first line or by another program, which is given no word, is refused, and so is what sets deno's packages up (deno install, deno check) where a deno.json allows scripts. A word of bun's that is no file is a script of package.json, refused everywhere. So are refused what fetches a package or an address and "
        + "runs it - npx, npm exec, pnpm dlx, uvx, pipx run, uv run --with, go run x@version, dnx, deno run of an address, a goal of mvn's by its coordinates - where the program itself is named, node_modules/.bin/<program>, once it is installed; what installs for "
        + "the whole machine (cargo install, go install, dotnet tool install -g, uv tool install); what writes settings of the user's (go env -w, dotnet nuget add source, dotnet dev-certs, flutter config); and a package manager's own script given to node, php or python. cargo foo and dotnet foo are judged as cargo-foo and dotnet-foo. "
        + "A build runs as ever, and the build code of what the project depends on - a build.rs, a NuGet package's targets, a plugin of mvn's or gradle's - runs with it, held by no isolation, as in the project's own legs. make, cmake --build, ninja and mvn run what the "
        + "project's files say, a shell among it, which their words do not tell. The program is found once - by a path, "
        + "which may lead outside the tree, or by its name on the PATH, whose directories an agent's work can write are passed over - and that "
        + "file is started. An argument that is a path, or holds one after its first =, a one-letter option, an @ or a file: - one that is whole, "
        + "climbs, holds a separator, or names what stands where the program starts - must lead where the agent may read, and a whole http or https address is none; a path inside code "
        + "or a list is not told. A program runs where the agent works, given no input, with the isolation ('help agent-clients'), environment and "
        + "masking the builds of agents' work have, all it started ended with it, held by the step's stallSeconds, timeoutMinutes and "
        + "budget, and one that builds or runs tests under one of the machine's process slots. An agent that only reads and has no tree of its own, or one that "
        + "writes named paths alone, has the tree read-only there but for .temp, as the tools' own words tell it beforehand. Where the machine has no isolation, the first is not given the tools; "
        + "the second, in a worktree of its own, runs its programs under agentPolicy.isolation preferred, and what one changed outside those paths is put back and told it; "
        + "what the program made there no fold takes, so the agent takes it back. Only the step's own worktree is looked at: with no isolation nothing holds a program from writing elsewhere, as nothing holds a build. The web capability and the Web(...) rules do not hold what a program does: it has the network "
        + "the builds of agents' work have. ";
}
