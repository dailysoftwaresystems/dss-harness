using DssHarness.Core.Execution;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>How the environment a process starts with is built from the layers that declare it.</summary>
public sealed class PhaseEnvironmentTests
{
    /// <summary>
    /// Each layer is over the ones before it, and a name is one name whatever its case: a layer that
    /// sets PATH replaces a lower layer's Path - its spelling as well as its value, as the more
    /// specific layer says what the program reads - rather than leaving the process two of them.
    /// </summary>
    [Fact]
    public void ALaterLayer_WinsAName_WhateverItsCase()
    {
        var environment = PhaseEnvironment.Layered(
            new Dictionary<string, string> { ["Path"] = "/host/bin", ["RH_HOST"] = "host" },
            new Dictionary<string, string> { ["PATH"] = "/variant/bin" });

        Assert.Equal(["PATH", "RH_HOST"], environment.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("/variant/bin", environment["PATH"]);
        Assert.Equal("host", environment["RH_HOST"]);
        Assert.Throws<NotSupportedException>(() => ((IDictionary<string, string?>)environment)["path"] = "/by/hand");
    }

    /// <summary>
    /// The harness's own variables go in as the last layer, each spelt as the harness spells it over one the environment
    /// holds in another case - so a system that tells spellings apart gives a program the harness's - and one without a
    /// value is one the process starts without; the answer is read-only, so nothing is written past the rule.
    /// </summary>
    [Fact]
    public void TheHarnessesOwnVariables_StandOverAConfiguredTwin_SpeltAsTheHarnessSpellsThem()
    {
        var environment = PhaseEnvironment.WithOwn(
            PhaseEnvironment.Layered(new Dictionary<string, string> { ["ccache_basedir"] = "/elsewhere", ["dsstest_gone"] = "set", ["RH_HOST"] = "host" }),
            new KeyValuePair<string, string?>("CCACHE_BASEDIR", "/tree"),
            new KeyValuePair<string, string?>("DSSTEST_GONE", null));

        Assert.Equal(
            [new KeyValuePair<string, string?>("CCACHE_BASEDIR", "/tree"), new KeyValuePair<string, string?>("DSSTEST_GONE", null), new KeyValuePair<string, string?>("RH_HOST", "host")],
            environment.OrderBy(pair => pair.Key, StringComparer.Ordinal));
        Assert.Equal("/tree", ProcessRunner.Sees(environment)["CCACHE_BASEDIR"]);
        Assert.False(ProcessRunner.Sees(environment).ContainsKey("DSSTEST_GONE"));
        Assert.Throws<NotSupportedException>(() => ((IDictionary<string, string?>)environment).Add("RH_MORE", "by hand"));
    }
}
