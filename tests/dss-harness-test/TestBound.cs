namespace DssHarness.Tests;

/// <summary>What ends a wait of a row on work of the harness's own that went wrong.</summary>
internal static class TestBound
{
    /// <summary>
    /// How long a row waits for what is to come, before it fails rather than hold the test process: each such wait ends as
    /// what it waits for comes, so only work gone wrong meets it. It must outlast the machine under the whole suite's load - a
    /// process spawn there has been measured taking over 30 s (the stack shows the wait inside a native CreateProcess), so
    /// healthy work can pass 30 s - and it must still end work that hangs, for the suite has no hang watchdog of its own
    /// (<c>--long-running</c> only reports). 120 s: the suite's own "long running" threshold, so a test that reaches the
    /// bound was already flagged twice as slow before it failed.
    /// </summary>
    internal static readonly TimeSpan Hang = TimeSpan.FromSeconds(120);
}
