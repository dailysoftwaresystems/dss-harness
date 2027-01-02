using DssHarness.Core.Execution;

namespace DssHarness.Core.Legs;

/// <summary>What a command's legs use of what an earlier one left on a machine, which says where a leg that names no host goes.</summary>
public enum LegUses
{
    /// <summary>Nothing it could not make again: the leg goes where it ends first.</summary>
    Nothing,

    /// <summary>The copy of its tree there, as it stands (<c>--use-staged</c>): it goes to the machine that holds it, and to no other.</summary>
    Tree,

    /// <summary>Its build there (<c>--no-build</c>): it goes to the machine that holds the newest, and to no other.</summary>
    Build,

    /// <summary>Its build there, to remove it (<c>clean</c>): it goes to the machine that holds the newest of those the configuration still declares.</summary>
    Cleans,

    /// <summary>Neither, but it makes the copy again for the commands after it (<c>sync</c>): it goes there where that machine can take it.</summary>
    Refreshes,
}

/// <summary>How a command places the legs that name no host.</summary>
/// <param name="Command">
/// The command, with what work of it each leg runs where the command alone does not tell it: what a leg's times are kept by
/// (<see cref="LegMachines"/>).
/// </param>
/// <param name="Uses">What its legs use of what an earlier command left.</param>
public sealed record LegPlacing(string Command, LegUses Uses = LegUses.Nothing);
