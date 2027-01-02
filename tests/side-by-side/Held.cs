/// <summary>
/// What a test of these samples holds while it runs, over every process of the run: files, each opened as one that holds it
/// alone or as one of several, so a test that runs beside one its framework's marks keep it from is red - in one process
/// as in shards.
/// </summary>
public static class Held
{
    private static readonly string Directory = Environment.GetEnvironmentVariable("SIDE_BY_SIDE") is { Length: > 0 } given
        ? given
        : Path.Combine(Path.GetTempPath(), "side-by-side");

    /// <summary>Runs beside others, but beside none that holds one of <paramref name="keys"/>.</summary>
    public static void Beside(params string[] keys) => For([Opened("any", alone: false), .. keys.Select(key => Opened($"key-{key}", alone: true))]);

    /// <summary>Runs beside nothing.</summary>
    public static void Alone() => For([Opened("any", alone: true)]);

    /// <summary>
    /// Runs beside another that says the other way round, in one process: the framework is running classes side by side, or
    /// nothing above shows anything. Asked only of a run that is not split, whose two are then in one process.
    /// </summary>
    public static void Meets(string own, string other)
    {
        if (Environment.GetEnvironmentVariable("SIDE_BY_SIDE_MEET") != "1")
        {
            Beside();
            return;
        }

        using var any = Opened("any", alone: false);

        File.WriteAllText(At($"met-{own}"), string.Empty);

        if (!SpinWait.SpinUntil(() => File.Exists(At($"met-{other}")), TimeSpan.FromSeconds(60)))
        {
            throw new InvalidOperationException($"'{other}' never ran beside '{own}': the framework ran no two classes side by side.");
        }
    }

    private static string At(string name) => Path.Combine(System.IO.Directory.CreateDirectory(Directory).FullName, name);

    // Alone is no sharing at all; one of several only reads, for which .NET takes a shared lock on Linux and macOS.
    private static FileStream Opened(string name, bool alone)
        => new(At(name), FileMode.OpenOrCreate, alone ? FileAccess.ReadWrite : FileAccess.Read, alone ? FileShare.None : FileShare.Read);

    private static void For(IReadOnlyList<FileStream> held)
    {
        Thread.Sleep(TimeSpan.FromMilliseconds(600));

        foreach (var one in held)
        {
            one.Dispose();
        }
    }
}
