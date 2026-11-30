namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// How a choice of tests that is given on a command line is divided over as many runs as hold it, where a runner reads no
/// file of them: every part given once, in order, and never one cut in two.
/// </summary>
internal static class GivenText
{
    /// <summary>
    /// The most characters of a command line one run's choice of tests takes. Windows starts no command line longer than
    /// 32,767 characters, and <c>dotnet test</c> starts another that holds its filter again beside every assembly's path;
    /// the rest is room for what stands beside the choice there. Measured with the .NET SDK 10.0.115, a filter of about
    /// 32,300 characters was read whole, and with ctest 3.29.2 and 4.3.2 a pattern of about 30,000.
    /// </summary>
    public const int Longest = 24_000;

    /// <summary>
    /// <paramref name="parts"/> in their order, as many in each run as fit; or <see langword="null"/>, with the first that
    /// fits in none, where one does not.
    /// </summary>
    /// <param name="parts">What is given, each whole in one run.</param>
    /// <param name="length">How long each is, with what joins it to the next.</param>
    /// <param name="around">How long what stands around a run's parts is.</param>
    /// <param name="tooLong">The first part that fits in no run.</param>
    public static IReadOnlyList<IReadOnlyList<T>>? Divide<T>(IEnumerable<T> parts, Func<T, int> length, int around, out T? tooLong)
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(length);

        var runs = new List<IReadOnlyList<T>>();
        var run = new List<T>();
        var held = around;
        tooLong = default;

        foreach (var part in parts)
        {
            var takes = length(part);

            if (around + takes > Longest)
            {
                tooLong = part;
                return null;
            }

            if (held + takes > Longest)
            {
                runs.Add(run);
                (run, held) = ([], around);
            }

            run.Add(part);
            held += takes;
        }

        if (run.Count > 0)
        {
            runs.Add(run);
        }

        return runs;
    }
}
