namespace DssHarness.Core.Processes;

/// <summary>
/// A variable the children an operation starts are given over their own environment, whatever starts them: what a command of
/// this tool among them, or started by one of them, is told of the work it runs within. It flows with the operation that
/// entered it, as <see cref="ProcessScope"/> does, so legs run at once in one process never reach each other's children.
/// </summary>
internal static class ChildrenTold
{
    private static readonly AsyncLocal<KeyValuePair<string, string>?> Ambient = new();

    /// <summary>What the children the calling operation starts are told; <see langword="null"/> where nothing is.</summary>
    public static KeyValuePair<string, string>? Current => Ambient.Value;

    /// <summary>Has the children the calling operation starts from here on given <paramref name="name"/>, until the handle returned is disposed.</summary>
    /// <param name="name">The variable.</param>
    /// <param name="value">Its value.</param>
    /// <returns>Puts back what they were told before.</returns>
    public static IDisposable Enter(string name, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var before = Ambient.Value;
        Ambient.Value = new(name, value);

        return new Left(before);
    }

    private sealed class Left(KeyValuePair<string, string>? before) : IDisposable
    {
        public void Dispose() => Ambient.Value = before;
    }
}
