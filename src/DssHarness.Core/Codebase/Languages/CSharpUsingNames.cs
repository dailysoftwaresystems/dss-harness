namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The C# reader's own reading of a using directive's name, as a project file's reader asks it of the C# part
/// (<see cref="IUsingNameReader"/>): the very reading of the C# reader (<see cref="CSharpExtractor.NameOf(string)"/>), never another.
/// </summary>
public sealed class CSharpUsingNames : IUsingNameReader
{
    /// <inheritdoc/>
    public string Language => CSharpExtractor.Name;

    /// <inheritdoc/>
    public string? NameOf(string written)
    {
        ArgumentNullException.ThrowIfNull(written);
        return CSharpExtractor.NameOf(written);
    }
}
