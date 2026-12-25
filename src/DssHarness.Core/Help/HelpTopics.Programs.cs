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
        + "gcc -fplugin, find or fd with -exec - where one they tell (uv run pytest, poetry run, npx eslint, cmake -E env) is judged as the one "
        + "the call names is, uv run git refused, and on Windows npx, poetry run, pipenv run and conda run are refused, for cmd.exe reads their words; git "
        + $"and this tool, whose work {AgentTools.GitHistory}, {AgentTools.HarnessRead} and the leg tools do; and a script a shell runs that "
        + $"lies where an agent's work can write, the repository's gradlew among them, which a runner of config.json runs through {AgentLegCalls.RunRunnerToolName}. "
        + "The systems differ in one thing: on Linux and macOS an installed script a shell runs - pyenv's python, mvn, flutter - is run, for "
        + "its words reach it one by one, and on Windows every .cmd and .bat is refused wherever it lies, npm and npx among them, for cmd.exe "
        + "reads their words by its own grammar; there a program is started from this machine's own drives alone, never from a share, a device, "
        + "a file's stream or a drive's own directory. A script's first line is judged with every word of it, as a program the call names is. A "
        + $"file under {HarnessLayout.DownloadsDirectoryName}, which holds what was fetched from the web, is data: a program that only reads takes it "
        + "(cat, head, tail, wc, ls, diff, grep, rg, find, fd, jq, and sort without -o; sed and awk where there is isolation), and so does a script or "
        + "a program of the agent's own, named by its path, as its arguments (python tools/read.py, dotnet run --project tools --). It is never run, "
        + "built, loaded, installed or copied, whatever word names it, nor written elsewhere by out, and a directory that holds it is neither packed nor copied "
        + "whole; no program lists or unpacks an archive fetched. What an agent writes "
        + "itself of what it read there is its own work. No list of names is complete: a shell copied under another name, or one a program starts by "
        + "itself, as python can, is not told, and what holds it is the isolation the program runs in - so where the machine has none, only a program the agent's own "
        + "tree holds, its work's, but no package manager put there, and one this tool knows to do its own work are run: a language's (python, node), a compiler (gcc, clang, cl), a "
        + "build, test or package tool (dotnet, cargo, go, pytest, make, ninja), a linter or formatter (ruff, eslint, clang-tidy), what reads files "
        + "(rg, find, tar, cat, jq); any other is refused, a script by what its first line has run it, and a runner of config.json starts it. There npm and npx are "
        + "kept from their packages' hooks, which the answer says, and what pnpm, yarn, bun and composer install is refused. make, cmake --build, ninja and mvn run what the "
        + "project's files say, a shell among it, which their words do not tell. The program is found once - by a path, "
        + "which may lead outside the tree, or by its name on the PATH, whose directories an agent's work can write are passed over - and that "
        + "file is started. An argument that is a path, or holds one after its first =, a one-letter option, an @ or a file: - one that is whole, "
        + "climbs, holds a separator, or names what stands where the program starts - must lead where the agent may read, and a whole http or https address is none; a path inside code "
        + "or a list is not told. A program runs where the agent works, given no input, with the isolation ('help isolation'), environment and "
        + "masking the builds of agents' work have, all it started ended with it, held by the step's stallSeconds, timeoutMinutes and "
        + "budget, and one that builds or runs tests under one of the machine's process slots. An agent that does not write its tree, or "
        + "writes named paths of it alone, has it read-only there, and where the machine has no isolation its program is refused, under "
        + "agentPolicy.isolation preferred too. The web capability and the Web(...) rules do not hold what a program does: it has the network "
        + "the builds of agents' work have. ";
}
