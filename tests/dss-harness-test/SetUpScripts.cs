using DssHarness.Core.Configuration;

namespace DssHarness.Tests;

/// <summary>
/// A script a set-up's commands run in a test: after waiting as many seconds as its third argument says, if it says any, it
/// adds its first argument as a line to <c>setups.log</c> in the directory it runs in, and exits with its second, or
/// zero - a <c>.cmd</c> on Windows and a <c>.sh</c> elsewhere, each named by the command for its platform, as a repository
/// whose scripts differ by platform names them.
/// </summary>
public static class SetUpScripts
{
    /// <summary>The file each script adds its line to, in the directory it runs in.</summary>
    public const string LogName = "setups.log";

    /// <summary>Writes both scripts under <paramref name="root"/>'s <c>scripts</c>, the POSIX one executable.</summary>
    /// <param name="root">The tree the commands run in.</param>
    public static void Write(string root)
    {
        var scripts = Path.Combine(root, "scripts");

        Directory.CreateDirectory(scripts);
        File.WriteAllText(Path.Combine(scripts, "mark.cmd"), "@echo off\r\nif not \"%~3\"==\"\" ping -n %~3 127.0.0.1 >nul\r\n>>" + LogName + " echo %~1\r\nexit /b %2\r\n");

        var shell = Path.Combine(scripts, "mark.sh");

        File.WriteAllText(shell, "#!/bin/sh\n[ -n \"$3\" ] && sleep \"$3\"\necho \"$1\" >> " + LogName + "\nexit \"${2:-0}\"\n");

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(shell, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    /// <summary>The command that runs the script with <paramref name="arguments"/>, the script its platform's.</summary>
    /// <param name="arguments">What the command gives the script, one word each.</param>
    public static SetUpLine Line(params string[] arguments)
        => SetUpLine.Keyed([new("windows", SetUpSequence.Of(["scripts/mark.cmd", .. arguments])), new("all", SetUpSequence.Of(["scripts/mark.sh", .. arguments]))]);

    /// <summary>The commands that run the script once for each of <paramref name="commands"/>, in turn, the script its platform's.</summary>
    /// <param name="commands">What each command gives the script, one word each.</param>
    public static SetUpLine Lines(params string[][] commands)
    {
        SetUpSequence Each(string script) => SetUpSequence.InOrder(commands.Select(arguments => SetUpCommand.Of([script, .. arguments])));

        return SetUpLine.Keyed([new("windows", Each("scripts/mark.cmd")), new("all", Each("scripts/mark.sh"))]);
    }

    /// <summary>
    /// A set-up named <paramref name="name"/> whose up command logs <c>up-&lt;name&gt;</c> and whose down command logs
    /// <c>down-&lt;name&gt;</c>, each exiting as asked.
    /// </summary>
    /// <param name="name">The set-up's name.</param>
    /// <param name="upExit">What its up command exits with.</param>
    /// <param name="downExit">What its down command exits with.</param>
    /// <param name="downSeconds">How long its down command waits before it logs, where it is to take a while.</param>
    /// <param name="upSeconds">How long its up command waits before it logs, where it is to take a while.</param>
    public static SetUpConfig SetUp(string name, int upExit = 0, int downExit = 0, int? downSeconds = null, int? upSeconds = null)
        => new() { Up = Line(Marks($"up-{name}", upExit, upSeconds)), Down = Line(Marks($"down-{name}", downExit, downSeconds)) };

    /// <summary>What the script is given: what it logs, its exit code, and how long it waits where it is to wait.</summary>
    private static string[] Marks(string logged, int exit, int? seconds)
        => seconds is { } wait
            ? [logged, exit.ToString(System.Globalization.CultureInfo.InvariantCulture), wait.ToString(System.Globalization.CultureInfo.InvariantCulture)]
            : [logged, exit.ToString(System.Globalization.CultureInfo.InvariantCulture)];

    /// <summary>The lines the scripts logged in <paramref name="root"/>, in order; none where none ran.</summary>
    /// <param name="root">The directory they ran in.</param>
    public static IReadOnlyList<string> Logged(string root)
    {
        var log = Path.Combine(root, LogName);

        return File.Exists(log) ? [.. File.ReadAllLines(log).Select(line => line.Trim()).Where(line => line.Length > 0)] : [];
    }
}
