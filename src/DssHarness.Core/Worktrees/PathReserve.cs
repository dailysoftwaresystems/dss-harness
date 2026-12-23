using DssHarness.Core.Configuration;
using DssHarness.Core.Platform;

namespace DssHarness.Core.Worktrees;

/// <summary>
/// What a refusal of a path too long for this machine says of <c>worktrees.pathBudgetReserve</c>, the one part of the
/// length the repository's own configuration chooses: its value, and the longest it may be for the path to fit.
/// </summary>
public static class PathReserve
{
    /// <summary>
    /// The sentence, led by a space, that follows <see cref="PathBudgetResult.Describe"/>; empty where no reserve lets the
    /// path fit - a file the repository tracks is too deep of itself, or what stands above the build is - and where it fits.
    /// </summary>
    /// <param name="settings">The repository's worktree settings, whose reserve was counted.</param>
    /// <param name="over">What the check answered with that reserve.</param>
    /// <param name="with">The same check with another reserve: what says that a shorter one mends it.</param>
    /// <remarks>
    /// It says the length and never that the build keeps to it: only the repository knows how deep its builds go, and each
    /// build warns when one goes past the reserve.
    /// </remarks>
    public static string Mend(WorktreeSettings settings, PathBudgetResult over, Func<int, PathBudgetResult> with)
        => Fits(settings, over, with) is { } fits
            ? $" {settings.PathBudgetReserve} of those characters are worktrees.pathBudgetReserve, the longest path a build makes below "
                + $"its build directory: where no build of yours makes one longer than {fits}, set it to {fits} in config.json, and this fits."
            : string.Empty;

    /// <summary>
    /// The longest reserve the path fits with; null where none lets it fit, and where it fits as it is.
    /// </summary>
    /// <param name="settings">The repository's worktree settings, whose reserve was counted.</param>
    /// <param name="over">What the check answered with that reserve.</param>
    /// <param name="with">The same check with another reserve.</param>
    public static int? Fits(WorktreeSettings settings, PathBudgetResult over, Func<int, PathBudgetResult> with)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(over);
        ArgumentNullException.ThrowIfNull(with);

        if (over.IsWithinBudget || over.Limit is not { } limit)
        {
            return null;
        }

        // The longest path stays under the limit, never at it, as the check itself holds it.
        var fits = settings.PathBudgetReserve - (over.RequiredLength - (limit - 1));

        return fits > 0 && with(fits).IsWithinBudget ? fits : null;
    }
}
