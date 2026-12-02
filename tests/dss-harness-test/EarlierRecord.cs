namespace DssHarness.Tests;

/// <summary>Build records as 0.5.8 wrote them, which a build directory may still hold, and which are read as they were.</summary>
internal static class EarlierRecord
{
    /// <summary>
    /// The record 0.5.8 would have written for the build this version recorded as <paramref name="record"/>, where it
    /// marked that unordered: its mark alone on the first line, then the variant, then a fingerprint line for each input,
    /// with no reason, no dates and no newest file.
    /// </summary>
    /// <param name="record">A record this version wrote.</param>
    public static string Unordered(string record)
    {
        ArgumentNullException.ThrowIfNull(record);

        var lines = record
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Skip(1)
            .Where(line => !line.StartsWith("why ", StringComparison.Ordinal))
            .ToList();

        return string.Join(
            '\n',
            ["clock-stepped", lines[0], .. lines.Skip(1).Where(line => line.StartsWith("in ", StringComparison.Ordinal))]) + "\n";
    }
}
