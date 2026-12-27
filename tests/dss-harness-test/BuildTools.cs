using System.Diagnostics.CodeAnalysis;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>
/// What a test that really builds needs on the machine running it: cmake, ninja, a compiler, or Visual Studio's own. And
/// what one that really runs another runner's tests needs: that runner, and what it needs itself.
/// </summary>
/// <remarks>
/// A machine without them skips such a test, since nothing about the code can be said there - and a skip is green. So a
/// machine meant to hold them says so, by setting <see cref="RequiredVariable"/> for the first and
/// <see cref="RunnersVariable"/> for the second, and fails the test instead: every continuous integration runner sets the
/// first, and one of them the second, where a runner image that lost a tool would otherwise have every test of it skipped
/// for good, and nothing say so.
/// <para>
/// The same two variables say whether a test's restore may fetch packages (<see cref="MayFetch(bool)"/>): only on a machine
/// that has so declared that tools must be there, so that no developer's machine downloads anything. Where it may, a restore
/// that fails fails its test (<see cref="LacksPackages(string)"/>).
/// </para>
/// </remarks>
internal static class BuildTools
{
    /// <summary>The environment variable a machine sets, to anything but nothing, to say it is meant to hold every build tool.</summary>
    public const string RequiredVariable = "DSSHARNESS_TESTS_REQUIRE_BUILD_TOOLS";

    /// <summary>
    /// The environment variable a machine sets, to anything but nothing, to say it is meant to hold every test runner whose
    /// tests the harness splits, and that the packages of the projects they are run over may be fetched.
    /// </summary>
    public const string RunnersVariable = "DSSHARNESS_TESTS_REQUIRE_TEST_RUNNERS";

    /// <summary>Whether this machine says it is meant to hold every test runner (<see cref="RunnersVariable"/>).</summary>
    public static bool HoldsRunners => Says(Environment.GetEnvironmentVariable, RunnersVariable);

    /// <summary>
    /// Whether a test's restore may fetch packages on this machine: only where the machine has declared, by its variable,
    /// that tools must be there - a developer's machine takes a package from what it keeps, and a test that cannot skips,
    /// naming what it lacks. A project the .NET SDK restores may fetch where the machine is meant to hold every build tool
    /// (<see cref="RequiredVariable"/>: every continuous integration runner) or every test runner
    /// (<see cref="RunnersVariable"/>); one a test runner installs, as npm does a JavaScript project, only where it is meant
    /// to hold every test runner (<paramref name="aRunnerInstalls"/>), since only such a machine installs the runner.
    /// </summary>
    /// <param name="aRunnerInstalls">Whether a test runner installs the project, as the runners' own tests have one do theirs.</param>
    public static bool MayFetch(bool aRunnerInstalls = false)
        => MayFetch(Environment.GetEnvironmentVariable, aRunnerInstalls);

    /// <inheritdoc cref="MayFetch(bool)"/>
    /// <param name="variable">What an environment variable holds, or <see langword="null"/>.</param>
    /// <param name="aRunnerInstalls">Whether a test runner installs the project, as the runners' own tests have one do theirs.</param>
    public static bool MayFetch(Func<string, string?> variable, bool aRunnerInstalls = false)
        => Says(variable, RunnersVariable) || (!aRunnerInstalls && Says(variable, RequiredVariable));

    /// <summary>
    /// Skips the test where this machine lacks one of <paramref name="programs"/>, naming each it lacks - or fails it,
    /// where the machine says it is meant to hold them.
    /// </summary>
    /// <param name="processes">Finds a program as a build would find it.</param>
    /// <param name="needs">What needs them, as the reason ends: <c>a real build</c>.</param>
    /// <param name="programs">The programs.</param>
    public static void Need(IProcessRunner processes, string needs, params string[] programs)
        => Need(program => processes.Locate(program).Path, Environment.GetEnvironmentVariable, needs, programs);

    /// <inheritdoc cref="Need(IProcessRunner, string, string[])"/>
    /// <param name="find">Where a program is, or <see langword="null"/> where this machine has none.</param>
    /// <param name="variable">What an environment variable holds, or <see langword="null"/>.</param>
    /// <param name="needs">What needs them, as the reason ends.</param>
    /// <param name="programs">The programs.</param>
    public static void Need(Func<string, string?> find, Func<string, string?> variable, string needs, params string[] programs)
    {
        var lacked = programs.Where(program => find(program) is null).ToList();

        if (lacked.Count > 0)
        {
            Lacks(variable, $"This machine lacks {string.Join(", ", lacked)}, which {needs} needs.");
        }
    }

    /// <summary>
    /// Skips the test for what <paramref name="lacked"/> says this machine lacks - or fails it, where the machine says
    /// it is meant to hold every build tool, and this is one it could hold.
    /// </summary>
    /// <param name="lacked">What this machine lacks, a sentence: the skip's reason, and how the failure begins.</param>
    /// <param name="couldHold">
    /// Whether a machine of this kind could hold it at all: Visual Studio is Windows', and no other system is meant to
    /// hold it, whatever it says of itself.
    /// </param>
    [DoesNotReturn]
    public static void Lacks(string lacked, bool couldHold = true)
        => Lacks(Environment.GetEnvironmentVariable, lacked, couldHold);

    /// <inheritdoc cref="Lacks(string, bool)"/>
    /// <param name="variable">What an environment variable holds, or <see langword="null"/>.</param>
    /// <param name="lacked">What this machine lacks, a sentence.</param>
    /// <param name="couldHold">Whether a machine of this kind could hold it at all.</param>
    [DoesNotReturn]
    public static void Lacks(Func<string, string?> variable, string lacked, bool couldHold = true)
        => Lacks(variable, RequiredVariable, "build tool", lacked, couldHold);

    /// <summary>
    /// Skips the test for the test runner, or what one needs, that <paramref name="lacked"/> says this machine lacks - or
    /// fails it, where the machine says it is meant to hold every test runner.
    /// </summary>
    /// <param name="lacked">What this machine lacks, a sentence: the skip's reason, and how the failure begins.</param>
    [DoesNotReturn]
    public static void LacksRunner(string lacked) => LacksRunner(Environment.GetEnvironmentVariable, lacked);

    /// <inheritdoc cref="LacksRunner(string)"/>
    /// <param name="variable">What an environment variable holds, or <see langword="null"/>.</param>
    /// <param name="lacked">What this machine lacks, a sentence.</param>
    [DoesNotReturn]
    public static void LacksRunner(Func<string, string?> variable, string lacked)
        => Lacks(variable, RunnersVariable, "test runner", lacked, couldHold: true);

    /// <summary>What says that this machine's image holds a clang the tool serves, installed: set by what the image is, and not by what else it holds.</summary>
    public const string ClangVariable = "DSSHARNESS_TESTS_REQUIRE_CLANG";

    /// <summary>
    /// Fails the test where the machine says its image holds a clang the tool serves, and the tool found none, with what the tool says of that
    /// (<paramref name="unserved"/>); goes on elsewhere.
    /// </summary>
    /// <param name="unserved">Why no clang is served, as the tool says it; null where one is.</param>
    public static void NeedClang(string? unserved) => NeedClang(Environment.GetEnvironmentVariable, unserved);

    /// <inheritdoc cref="NeedClang(string)"/>
    /// <param name="variable">What an environment variable holds, or <see langword="null"/>.</param>
    /// <param name="unserved">Why no clang is served, as the tool says it; null where one is.</param>
    public static void NeedClang(Func<string, string?> variable, string? unserved)
        => Assert.False(
            unserved is not null && Says(variable, ClangVariable),
            $"{unserved}. {ClangVariable} is set, which says this machine's image holds a clang that is served: either the image lost it, or the tool no longer finds it.");

    /// <summary>
    /// Skips the test whose restore of a project the .NET SDK restores failed, for what <paramref name="lacked"/> says it could
    /// not restore - or fails it, where the machine says that restore may fetch packages (<see cref="MayFetch(bool)"/>):
    /// there none is lacked for not being kept, so what failed is the source, or what the test asks of it.
    /// </summary>
    /// <param name="lacked">What could not be restored, a sentence: the skip's reason, and how the failure begins.</param>
    [DoesNotReturn]
    public static void LacksPackages(string lacked) => LacksPackages(Environment.GetEnvironmentVariable, lacked);

    /// <inheritdoc cref="LacksPackages(string)"/>
    /// <param name="variable">What an environment variable holds, or <see langword="null"/>.</param>
    /// <param name="lacked">What could not be restored, a sentence.</param>
    [DoesNotReturn]
    public static void LacksPackages(Func<string, string?> variable, string lacked)
    {
        Assert.False(
            MayFetch(variable),
            $"{lacked} {(Says(variable, RunnersVariable) ? RunnersVariable : RequiredVariable)} is set, which says a test's restore may fetch packages on this machine.");
        Assert.Skip(lacked);
    }

    /// <summary>Skips the test, or fails it where the machine says by <paramref name="required"/> that it is meant to hold every <paramref name="held"/>.</summary>
    [DoesNotReturn]
    private static void Lacks(Func<string, string?> variable, string required, string held, string lacked, bool couldHold)
    {
        Assert.False(
            couldHold && Says(variable, required),
            $"{lacked} {required} is set, which says this machine is meant to hold every {held}: install what it lacks, or unset it.");
        Assert.Skip(lacked);
    }

    /// <summary>Whether an environment variable is set, to anything but nothing.</summary>
    private static bool Says(Func<string, string?> variable, string name) => variable(name) is { Length: > 0 };
}
