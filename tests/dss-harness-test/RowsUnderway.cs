using System.Reflection;
using System.Text;

using Xunit.v3;

[assembly: DssHarness.Tests.TellsRowsUnderway]

namespace DssHarness.Tests;

/// <summary>
/// What tells which rows were running where the system ends the whole test program - a fault in native code, a stack at its
/// end - and it says nothing itself: a line in the file <see cref="Variable"/> names as each row starts and as it ends,
/// each handed to the system as it is written, so it stands whatever becomes of the program. The first line is the
/// program's id. Where the variable is not set, nothing is written.
/// </summary>
internal sealed class RowsUnderway : IDisposable
{
    /// <summary>The environment variable that names the file, which this program makes anew; taken out of the environment once read, so no program a test starts writes there.</summary>
    internal const string Variable = "DSSHARNESS_TESTS_ROWS";

    private static RowsUnderway? _ofThisRun;

    private readonly Lock _writing = new();
    private readonly FileStream _file;

    /// <summary>Makes the file at <paramref name="path"/> anew, with this program's id.</summary>
    /// <param name="path">The file.</param>
    internal RowsUnderway(string path)
    {
        // No buffer of the stream's own: a line held in one would go with the program.
        _file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite, bufferSize: 0);
        Write($"= {Environment.ProcessId}");
    }

    /// <summary>Opens the file <see cref="Variable"/> names, where it names one: asked once, before the first row.</summary>
    internal static void Open()
    {
        if (Environment.GetEnvironmentVariable(Variable) is { Length: > 0 } path)
        {
            Environment.SetEnvironmentVariable(Variable, null);
            _ofThisRun = new(path);
        }
    }

    /// <summary>Tells this run's file, where it has one, that the row <paramref name="id"/> starts.</summary>
    /// <param name="id">The row's id, which holds no space.</param>
    /// <param name="name">Its name, with its values.</param>
    internal static void Starts(string id, string name) => _ofThisRun?.Started(id, name);

    /// <summary>Tells this run's file, where it has one, that the row <paramref name="id"/> ended.</summary>
    /// <param name="id">The row's id.</param>
    internal static void Ends(string id) => _ofThisRun?.Ended(id);

    /// <summary>Says that the row <paramref name="id"/> starts.</summary>
    /// <param name="id">The row's id, which holds no space.</param>
    /// <param name="name">Its name, with its values.</param>
    internal void Started(string id, string name) => Write($"+ {id} {name.ReplaceLineEndings(" ")}");

    /// <summary>Says that the row <paramref name="id"/> ended.</summary>
    /// <param name="id">The row's id.</param>
    internal void Ended(string id) => Write($"- {id}");

    /// <inheritdoc/>
    public void Dispose() => _file.Dispose();

    private void Write(string line)
    {
        var bytes = Encoding.UTF8.GetBytes(line + "\n");

        lock (_writing)
        {
            _file.Write(bytes);
        }
    }
}

/// <summary>Tells <see cref="RowsUnderway"/> of every row of the suite, as it starts and as it ends.</summary>
[AttributeUsage(AttributeTargets.Assembly)]
internal sealed class TellsRowsUnderwayAttribute : BeforeAfterTestAttribute
{
    /// <inheritdoc/>
    public override void Before(MethodInfo methodUnderTest, IXunitTest test) => RowsUnderway.Starts(test.UniqueID, test.TestDisplayName);

    /// <inheritdoc/>
    public override void After(MethodInfo methodUnderTest, IXunitTest test) => RowsUnderway.Ends(test.UniqueID);
}
