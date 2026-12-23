using DssHarness.Core.Processes;

namespace DssHarness.Core.Execution;

/// <summary>
/// The isolation is not held: a place of its own - a tree, a root it lets work write, its temporary directory - stands by a
/// drive letter whose device this tool can neither place on a disk of this machine nor read as a share's
/// (<see cref="SpeltPath.DriveOf(string, Platform.IDriveLetters)"/>). While isolation is held, a path by that letter is hidden as
/// another machine's, so the tool could not work over what is its own there: refused by name, the device and the place, before
/// any work is held over it (<see cref="PhaseIsolation.Enter(ProcessIsolation, Platform.IWindowsPlaces)"/>).
/// </summary>
/// <param name="place">The place, as the isolation names it.</param>
/// <param name="letter">The drive letter it stands by, with its colon.</param>
/// <param name="device">What the letter is linked to, as Windows names it; null where nothing is.</param>
public sealed class IsolationNotHeldException(string place, string letter, string? device)
    : Exception($"Isolation is not held: '{place}' is on drive {letter}, whose device is {(device is null ? "none this tool can find" : $"'{device}'")}"
        + ", neither a disk of this machine as Windows names one nor a share's; while isolation is held, a path by that letter would be"
        + " hidden, so no work is held over it.")
{
    /// <summary>The place, as the isolation names it.</summary>
    public string Place { get; } = place;

    /// <summary>The drive letter it stands by, with its colon.</summary>
    public string Letter { get; } = letter;

    /// <summary>What the letter is linked to, as Windows names it; null where nothing is.</summary>
    public string? Device { get; } = device;
}
