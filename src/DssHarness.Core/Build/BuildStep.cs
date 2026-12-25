namespace DssHarness.Core.Build;

/// <summary>One step of a CMake build, as its rules say it.</summary>
/// <param name="Makes">What it makes, whole, there or not.</param>
/// <param name="From">What it is run again for, whole, there or not: what it recorded that it read is apart.</param>
/// <param name="Configures">Whether it is CMake's configure, which makes the rules again.</param>
internal sealed record BuildStep(IReadOnlyList<string> Makes, IReadOnlyList<string> From, bool Configures);
