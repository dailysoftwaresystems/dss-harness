using System.Text.Json.Serialization;
using DssHarness.Core.Output;

namespace DssHarness.Core.Execution;

/// <summary>What one machine was reckoned to need for a leg: never measured of the leg itself, so every number is an estimate.</summary>
/// <param name="Host">The machine, as its host is spelt.</param>
/// <param name="WaitMinutes">How long the leg would wait there to be let start; null where its line could not be read.</param>
/// <param name="WorkMinutes">How long its work would take there; null where nothing known says.</param>
/// <param name="Cold">Whether no build of its variant is there, so it would build from nothing.</param>
/// <param name="Guess">Whether no run of this kind was ever kept of the leg there, so its time is another machine's or another kind's.</param>
public sealed record LegWeighed(
    [property: JsonRequired] string Host,
    double? WaitMinutes,
    double? WorkMinutes,
    [property: JsonRequired] bool Cold,
    [property: JsonRequired] bool Guess)
{
    /// <summary>When it would end there, in minutes from now; null where the wait or the work is not known.</summary>
    public double? EndsInMinutes => WaitMinutes + WorkMinutes;

    /// <summary>The machine and its end as a line says them.</summary>
    internal string Said()
        => EndsInMinutes is not { } ends ? $"{Host} not known"
            : $"{Host} {Minutes(ends)}{(WaitMinutes >= 1 ? $", {Minutes(WaitMinutes.Value)} of it waiting" : string.Empty)}{(Cold ? ", from nothing" : string.Empty)}{(Guess ? ", a guess" : string.Empty)}";

    private static string Minutes(double minutes) => LedgerReport.SaidDuration(TimeSpan.FromMinutes(minutes));
}

/// <summary>Why a leg that names no host was placed where it was, where that was not simply the first machine that takes it.</summary>
/// <param name="Host">The machine it was placed on.</param>
/// <param name="Because">Why, in words.</param>
/// <param name="Weighed">Each machine weighed for it, the one it was placed on first; empty where it went where its earlier work is.</param>
public sealed record LegChosen([property: JsonRequired] string Host, [property: JsonRequired] string Because, [property: JsonRequired] IReadOnlyList<LegWeighed> Weighed)
{
    /// <summary>Why, as the leg's line says it: <c>placed on ssh mac, where it ends first (about: ssh mac 12m40s; local 31m, 19m of it waiting)</c>.</summary>
    public string Describe()
        => $"placed on {Host}, {Because}{(Weighed.Count > 0 ? $" (about: {ReportText.Apart(Weighed.Select(one => one.Said()))})" : string.Empty)}";
}
