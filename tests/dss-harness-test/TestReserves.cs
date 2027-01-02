using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Worktrees;

namespace DssHarness.Tests;

/// <summary>The reserves a test's builds are counted by.</summary>
internal static class TestReserves
{
    /// <summary>The reserve of a test whose settings declare none, as long as what a CMake build never made is counted by.</summary>
    public const int Longest = CMakeAdapter.MeasuredOfOneProject;

    /// <summary>The reserves of a repository nothing of which was built here, every variant counted by what <paramref name="settings"/> declare, or by <see cref="Longest"/>.</summary>
    public static PathReserves Of(WorktreeSettings settings)
        => PathReserves.Of(
            new WorktreeSettings { PathBudgetReserve = settings.PathBudgetReserve ?? Longest },
            [],
            new HarnessConfig(),
            new HarnessFactory().FileSystem,
            [],
            new UnbuiltTree([], _ => null));
}
