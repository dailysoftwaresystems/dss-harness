using DssHarness.Core.FileSystem;
using DssHarness.Core.Repository;

namespace DssHarness.Core.Processes;

/// <summary>
/// Node's cache of compiled code, which a tool turns on for itself - TypeScript from version 5.7, npm, vite - and Node keeps in the
/// machine's temporary folder by the path each file stands at, where nothing ever removes it. In a checkout a person keeps it is
/// written once and read by each run after. In a tree the tool makes for one agent or one step and takes away, no path comes
/// back: each such tree would leave its tools' compiled code behind for good, megabytes a tool.
/// </summary>
internal static class NodeCompiledCode
{
    /// <summary>The variable that has Node keep no compiled code, whatever a tool asks of it. A start is a tenth of a second or so the slower.</summary>
    public const string Off = "NODE_DISABLE_COMPILE_CACHE";

    /// <summary>The variable a person names the cache's own folder by.</summary>
    private const string Folder = "NODE_COMPILE_CACHE";

    /// <summary>Has a process started in <paramref name="startsIn"/> keep none where a tree the tool takes away again holds it.</summary>
    /// <param name="environment">The process's whole environment: one that names either variable already stands, the person's choice.</param>
    /// <param name="beneathWorktrees">Whether it starts beneath a worktrees root (<see cref="Git.GitCeilings.Over"/>).</param>
    /// <param name="startsIn">Where it starts; null where that is this process's own directory.</param>
    public static void Give(IDictionary<string, string?> environment, bool beneathWorktrees, string? startsIn)
    {
        ArgumentNullException.ThrowIfNull(environment);

        if ((beneathWorktrees || InARunsOwn(startsIn)) && !environment.ContainsKey(Off) && !environment.ContainsKey(Folder))
        {
            environment[Off] = "1";
        }
    }

    /// <summary>Whether <paramref name="directory"/> lies in an orchestrator's records, where a step's copy of a tree is made and taken away with it.</summary>
    private static bool InARunsOwn(string? directory)
    {
        for (var at = string.IsNullOrEmpty(directory) ? null : Path.GetFullPath(directory); at is not null; at = Path.GetDirectoryName(at))
        {
            if (string.Equals(Path.GetFileName(at), HarnessLayout.OrchestratorsDirectoryName, PathCase.Compared))
            {
                return true;
            }
        }

        return false;
    }
}
