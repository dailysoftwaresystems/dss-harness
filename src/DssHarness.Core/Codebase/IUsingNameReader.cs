namespace DssHarness.Core.Codebase;

/// <summary>
/// The C# language's own reading of a name as a using directive writes it, which a project file's reader asks of it (a
/// <c>Using</c> item's <c>Include</c> and <c>Alias</c>), with the name of the language it reads for: a contract of the
/// codebase graph's, which a file's input (<see cref="CodeFileInput.Names"/>) and a tree's reading
/// (<see cref="CodeGraphReading.Names"/>) carry. The C# part answers it (<see cref="CoreParts.CSharp"/>), found by the one scan of the core's parts, so the
/// reader reads each name as the C# reader reads the using directive it stands for, and names none of that part's code.
/// </summary>
public interface IUsingNameReader
{
    /// <summary>The name of the implementation that reads C# (<see cref="ICodeGraphExtractor.Language"/>).</summary>
    string Language { get; }

    /// <summary>
    /// The name <paramref name="written"/> is - a namespace, a type or an alias as a project file's <c>Using</c> item writes
    /// it - read as a using directive's name is, as one dotted name; null where it is no such name, whole.
    /// </summary>
    /// <param name="written">The text, as the project file gives it.</param>
    string? NameOf(string written);

    /// <summary>
    /// Why it reads no name at all, where it is the reader of a tree whose reading of <see cref="Language"/> cannot be had
    /// (<see cref="CodeGraphReading.UntoldFor"/>): what a <c>Using</c> item's doubt says of it. Null where it reads names.
    /// </summary>
    string? Untold => null;
}
