namespace DssHarness.Tests;

/// <summary>What a test that looks again and again holds by (<see cref="Must"/>).</summary>
public sealed class MustTests
{
    /// <summary>
    /// A look that holds makes nothing of what it would say: no value its text names is read. One that does not fails with
    /// the whole text. Red where the text is made before the look is asked.
    /// </summary>
    [Fact]
    public void WhatALookSays_IsMadeOnlyWhereItFails()
    {
        var made = 0;

        Must.Hold(true, $"the {Named("first")} look, {made} made");
        Assert.Equal(0, made);

        var failed = Record.Exception(() => Must.Hold(made > 0, $"the {Named("second")} look, {made} made, {(string?)null}."));
        Assert.Equal("the second look, 1 made, .", failed?.Message);

        string Named(string look)
        {
            made++;
            return look;
        }
    }
}
