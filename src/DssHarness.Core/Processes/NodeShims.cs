namespace DssHarness.Core.Processes;

/// <summary>What one batch file a package manager wrote starts: a script of a package's, which Node.js runs.</summary>
/// <param name="Script">The script, whole.</param>
/// <param name="Modules">What the file puts before <c>NODE_PATH</c>, where Node.js looks for a package a script does not hold itself; null where it sets none.</param>
public sealed record NodeShim(string Script, string? Modules);

/// <summary>
/// The batch files a package manager writes on Windows for the programs of the packages it installs
/// (<c>node_modules\.bin\eslint.cmd</c>, <c>pnpm.cmd</c>): each starts Node.js with one script and hands it its words. Read
/// here, so that the script is started and the batch file, whose words cmd.exe would read again, never is.
/// </summary>
/// <remarks>
/// A file is read only where it is, to the letter, one of the forms npm's and pnpm's own writers give for a script Node.js
/// runs and that takes no word of its own; any other says nothing, for what cmd would do with it is not told here.
/// <c>npm.cmd</c> and <c>npx.cmd</c> are none of them: which npm they start npm itself says (<see cref="Agents.ClaudeCode.NpmClient"/>).
/// </remarks>
public static class NodeShims
{
    private const string Target = " %*\n";

    /// <summary>What the batch file at <paramref name="file"/>, holding <paramref name="text"/>, starts; null where it is in none of the forms read. Linear in the text.</summary>
    /// <param name="file">The batch file, whole.</param>
    /// <param name="text">What it holds.</param>
    public static NodeShim? Read(string file, string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(file);
        ArgumentNullException.ThrowIfNull(text);

        var held = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        string? modules = null;

        // The last quoted word before the call's own is the script, in every form.
        if (!held.TrimEnd('\n', ')').EndsWith(" %*", StringComparison.Ordinal) || held.LastIndexOf(Target, StringComparison.Ordinal) is var end && (end < 2 || held[end - 1] != '"')
            || held.LastIndexOf('"', end - 2) is var begin && begin < 0)
        {
            return null;
        }

        var word = held[(begin + 1)..(end - 1)];

        if (ByNpm(word) != held)
        {
            const string Before = "@SETLOCAL\n@IF NOT DEFINED NODE_PATH (\n  @SET \"NODE_PATH=";

            if (held.StartsWith(Before, StringComparison.Ordinal) && held.IndexOf('"', Before.Length) is var closes and > 0)
            {
                modules = held[Before.Length..closes];
            }

            if (ByPnpm(word, modules) != held || modules?.Contains('%', StringComparison.Ordinal) == true)
            {
                return null;
            }
        }

        return Beside(file, word) is { } script ? new NodeShim(script, modules) : null;
    }

    /// <summary>
    /// The program the batch file at <paramref name="file"/>, holding <paramref name="text"/>, starts by itself, where it is to the letter the one
    /// npm writes for a package's program that no Node.js runs - pnpm's own from 12 on; null where it is not. cmd finds that
    /// program by its name with an end put after it, and so its <c>.exe</c> is answered.
    /// </summary>
    /// <param name="file">The batch file, whole.</param>
    /// <param name="text">What it holds.</param>
    public static string? ReadProgram(string file, string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(file);
        ArgumentNullException.ThrowIfNull(text);

        const string Head = "@ECHO off\nGOTO start\n:find_dp0\nSET dp0=%~dp0\nEXIT /b\n:start\nSETLOCAL\nCALL :find_dp0\n\"";
        const string Tail = "\"   %*\n";
        var held = text.Replace("\r\n", "\n", StringComparison.Ordinal);

        if (!held.StartsWith(Head, StringComparison.Ordinal) || !held.EndsWith(Tail, StringComparison.Ordinal) || held.Length <= Head.Length + Tail.Length)
        {
            return null;
        }

        var word = held[Head.Length..^Tail.Length];

        return word.Contains('"', StringComparison.Ordinal) || Beside(file, word) is not { } program
            ? null
            : Path.GetExtension(program).Equals(".exe", StringComparison.OrdinalIgnoreCase) ? program : program + ".exe";
    }

    /// <summary>The file <paramref name="word"/> names, as npm and pnpm write one beside the batch file <paramref name="file"/>; null where it names none beside it.</summary>
    private static string? Beside(string file, string word)
    {
        const string Npm = "%dp0%\\";
        const string Pnpm = "%~dp0\\";
        var beside = word.StartsWith(Npm, StringComparison.Ordinal) ? word[Npm.Length..] : word.StartsWith(Pnpm, StringComparison.Ordinal) ? word[Pnpm.Length..] : null;

        // A '%' is cmd's to read, and a script on another drive, in a file's stream or from a root is none beside the file.
        return beside is not { Length: > 0 } || beside.AsSpan().ContainsAny('%', ':') || Path.IsPathRooted(beside) || Path.GetDirectoryName(file) is not { } directory
            ? null
            : Path.GetFullPath(Path.Combine(directory, beside));
    }

    /// <summary>The file npm writes for the script <paramref name="word"/>.</summary>
    private static string ByNpm(string word)
        => "@ECHO off\nGOTO start\n:find_dp0\nSET dp0=%~dp0\nEXIT /b\n:start\nSETLOCAL\nCALL :find_dp0\n\n"
            + "IF EXIST \"%dp0%\\node.exe\" (\n  SET \"_prog=%dp0%\\node.exe\"\n) ELSE (\n  SET \"_prog=node\"\n  SET PATHEXT=%PATHEXT:;.JS;=;%\n)\n\n"
            + $"endLocal & goto #_undefined_# 2>NUL || title %COMSPEC% & \"%_prog%\"  \"{word}\"{Target}";

    /// <summary>The file pnpm, and Node.js for corepack's, write for the script <paramref name="word"/>, with what is put before <c>NODE_PATH</c>.</summary>
    private static string ByPnpm(string word, string? modules)
        => "@SETLOCAL\n"
            + (modules is null ? string.Empty : $"@IF NOT DEFINED NODE_PATH (\n  @SET \"NODE_PATH={modules}\"\n) ELSE (\n  @SET \"NODE_PATH={modules};%NODE_PATH%\"\n)\n")
            + $"@IF EXIST \"%~dp0\\node.exe\" (\n  \"%~dp0\\node.exe\"  \"{word}\"{Target}) ELSE (\n  @SET PATHEXT=%PATHEXT:;.JS;=;%\n  node  \"{word}\"{Target})\n";
}
