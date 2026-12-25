namespace DssHarness.Core.Build;

/// <summary>What a file held, and when.</summary>
/// <param name="Hash">The hash of what it held.</param>
/// <param name="LastWriteTimeUtc">The date it had with that.</param>
public readonly record struct HeldContent(string Hash, DateTime LastWriteTimeUtc);
