using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>
/// Whom the channel a start through contain-exec is said on is open to: this user, and inside Windows' process container
/// that container too, so a program starts inside the isolation as outside it. On Linux and macOS it is a socket, which
/// none of this touches.
/// </summary>
public sealed class StartChannelTests
{
    /// <summary>The child that starts through the step from inside an isolation (<see cref="StartsFromInside"/>).</summary>
    internal const string StartsInside = "starts-through-the-step-inside";

    /// <summary>A container's identifier, well formed and no container's here.</summary>
    private const string OtherContainer = "S-1-15-2-1-2-3-4-5-6-7";

    private const string NoChannelOfWindows = "On Linux and macOS the channel is a socket, open to this user alone, inside an isolation as outside one.";

    /// <summary>
    /// Inside Windows' process container a program started contained, bound and with a UTF-8 console - each through
    /// contain-exec - starts and hands back what it printed, and a channel opened for another container refuses a process
    /// of this one. Red where the channel names the user alone: no start through the step is heard there.
    /// </summary>
    [Fact]
    public async Task EveryStartThroughTheStep_IsHeardInsideTheContainer_AndAnotherContainersChannelRefuses()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), NoChannelOfWindows);
        string said;

        // No isolation is made inside another: an agent's step is already in one, and is where the starts are made.
        if (HeldTrees.Isolated())
        {
            var here = new StringWriter();
            await StartsAsync(here, program: null, TestContext.Current.CancellationToken);
            said = here.ToString();
        }
        else
        {
            RealIsolation.NeedsADesktop();
            using var temp = new TempDirectory();
            using var home = RealIsolation.Home();
            var (work, launch) = await RealIsolation.HeldAsync(temp, home);
            var child = TestHost.ChildRequest(StartsInside, CliRunner.CliProgram);
            var inside = await RealIsolation.InsideAsync(work, launch.Worktree, child.Environment, child.FileName, [.. child.Arguments]);
            Assert.True(inside.ExitCode == 0, inside.StandardError);
            said = inside.StandardOutput;
        }

        Assert.Equal(
            "contained: 0 [started contained]\nbound: 0 [started bound]\nUTF-8 console: 0 [started UTF-8 console]\nanother container's channel: refused\n",
            said.ReplaceLineEndings("\n"));
    }

    /// <summary>
    /// The channel's access list holds this user and, given a container, that container, and no other: given one, it takes
    /// nothing from what it is made in and is owned by this user, as the step checks. The container may read and write it,
    /// and may neither make another of its name nor change who opens it.
    /// </summary>
    /// <param name="container">The container it is opened to, or none.</param>
    [Theory]
    [SupportedOSPlatform("windows")]
    [InlineData(null)]
    [InlineData(OtherContainer)]
    public void TheChannelsAccessList_HoldsTheUser_AndTheContainerGiven_AndNothingElse(string? container)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), NoChannelOfWindows);

        using var channel = ProcessRunner.StatusListener($"dh-test-{Guid.NewGuid():N}", container);
        var security = channel.GetAccessControl();
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.Owner!.Value;

        Assert.Equal(
            new[] { (Who: user, May: PipeAccessRights.FullControl), (Who: container!, May: PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize) }
                .Where(one => one.Who is not null)
                .Select(one => $"{AccessControlType.Allow} {one.Who} {one.May}")
                .Order(StringComparer.Ordinal),
            security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
                .Cast<PipeAccessRule>()
                .Select(rule => $"{rule.AccessControlType} {rule.IdentityReference.Value} {rule.PipeAccessRights}")
                .Order(StringComparer.Ordinal));
        Assert.Equal(user, security.GetOwner(typeof(SecurityIdentifier))!.Value);

        // With no container it is opened as CurrentUserOnly opens it, which asks for no protection of its own.
        if (container is not null)
        {
            Assert.True(security.AreAccessRulesProtected);
        }
    }

    /// <summary>
    /// Run inside an isolation: starts a child of the suite each way that goes through contain-exec, writing what each
    /// printed, then reaches for a channel opened to another container as contain-exec reaches its own, writing whether it
    /// was refused.
    /// </summary>
    internal static int StartsFromInside(TextWriter output, string program)
    {
        StartsAsync(output, program, CancellationToken.None).GetAwaiter().GetResult();
        return 0;
    }

    private static async Task StartsAsync(TextWriter output, string? program, CancellationToken cancellationToken)
    {
        var runner = RealIsolation.Runner(program);
        (string Way, Func<ProcessRequest, ProcessRequest> Asked)[] ways =
        [
            ("contained", request => request with { Contained = true }),
            ("bound", request => request with { Bound = true }),
            ("UTF-8 console", request => request with { Utf8Console = true }),
        ];

        foreach (var (way, asked) in ways)
        {
            var request = asked(TestHost.ChildRequest("echo-args", $"started {way}")) with { Timeout = TestBound.Hang.Span };
            var result = await runner.RunAsync(request, cancellationToken);

            await output.WriteLineAsync($"{way}: {result.ExitCode} {result.StandardOutput.TrimEnd()}{result.StandardError.TrimEnd()}");
        }

        await output.WriteLineAsync($"another container's channel: {(OperatingSystem.IsWindows() && Refuses(OtherContainer) ? "refused" : "admitted")}");
    }

    /// <summary>Whether a channel opened to <paramref name="container"/> refuses this process, reaching it as contain-exec does.</summary>
    [SupportedOSPlatform("windows")]
    private static bool Refuses(string container)
    {
        var name = $"dh-test-{Guid.NewGuid():N}";
        using var channel = ProcessRunner.StatusListener(name, container);
        using var step = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.CurrentUserOnly);

        try
        {
            step.Connect(TestBound.Hang.Span);
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
    }
}
