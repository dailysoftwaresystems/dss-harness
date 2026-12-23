namespace DssHarness.Core.Processes;

/// <summary>
/// The .NET tool runners - <c>dotnet tool run</c>, <c>dotnet tool exec</c> and <c>dnx</c>, and dotnet running a local tool by
/// its command (<c>dotnet dssharness</c>) - read by their own words alone: where the tool each runs begins among them
/// (<see cref="ToolAt"/>), and whether a word names this tool (<see cref="NamesThisTool"/>). The one owner of both.
/// </summary>
internal static class ToolRunners
{
    /// <summary>The options of <c>dotnet tool exec</c> and <c>dnx</c> that take the next word as their value: the one owner of them.</summary>
    internal static readonly IReadOnlyList<string> Valued = ["--version", "--source", "--add-source", "--configfile", "--verbosity", "-v"];

    /// <summary>
    /// Whether <paramref name="word"/>, read as a program's name from a package's spec (<see cref="ProgramTable.SpecName"/>),
    /// is this tool: its command - which its package's name, as a .NET tool runner is told it, is but for case
    /// (<see cref="Hosts.ToolPackage"/>) - in any case, by any path, and with the version a runner is told after an <c>@</c>
    /// (<c>dnx DssHarness@0.7.2</c>).
    /// </summary>
    /// <param name="word">The word.</param>
    internal static bool NamesThisTool(string word)
    {
        ArgumentNullException.ThrowIfNull(word);

        return ProgramTable.SpecName(word).Equals(Hosts.ToolPackage.Command, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Where the tool a .NET tool runner runs begins among <paramref name="words"/>, the runner's own name first:
    /// <c>dotnet tool run</c>'s command, <c>dotnet tool exec</c>'s and <c>dnx</c>'s package past their own options
    /// (<see cref="Valued"/>), and this tool by the command dotnet runs a local tool by (<c>dotnet dssharness</c>). Null for
    /// another program, and for any other of dotnet's commands, whose words it runs none of. Each word looked at once.
    /// </summary>
    /// <param name="words">The runner's name and its words.</param>
    internal static int? ToolAt(IReadOnlyList<string> words)
    {
        ArgumentNullException.ThrowIfNull(words);

        if (words.Count == 0)
        {
            return null;
        }

        var name = ProgramTable.Name(words[0]);
        var at = 1;

        if (name.Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            if (at < words.Count && NamesThisTool(words[at]))
            {
                return at;
            }

            if (at + 2 >= words.Count || words[at] != "tool" || words[at + 1] is not ("run" or "exec"))
            {
                return null;
            }

            if (words[at + 1] == "run")
            {
                return at + 2;
            }

            at += 2;
        }
        else if (!name.Equals("dnx", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        while (at < words.Count && words[at].StartsWith('-'))
        {
            Work.Step();
            at += Valued.Contains(words[at], StringComparer.Ordinal) ? 2 : 1;
        }

        return at < words.Count ? at : null;
    }
}
