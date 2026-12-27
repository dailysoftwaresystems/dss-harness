namespace DssHarness.Core.Codebase;

/// <summary>
/// No version of a tree's files of one language is bound (<see cref="CodeGraphResolvers.BindVersionAsync"/>): one of them was
/// not read, or its resolver failed as it ran. Raised for that alone, so what tells a view before changes takes it by its
/// name for a lack of the projects of those files (<see cref="GraphBefore.Lacking"/>) - every other failure, a defect among them, passing on as it is.
/// </summary>
public sealed class VersionNotBoundException : Exception
{
    /// <summary>No version of the tree's <paramref name="language"/> files is bound, for <paramref name="why"/>.</summary>
    /// <param name="language">The language of the files.</param>
    /// <param name="why">Why: a file not read, or what the resolver said.</param>
    /// <param name="innerException">What the resolver raised; none where a file was not read.</param>
    public VersionNotBoundException(string language, string why, Exception? innerException = null)
        : base($"no version of the tree's {language} files is bound: {why}", innerException)
    {
        Why = why;
    }

    /// <summary>Why, as a sentence with no full stop.</summary>
    public string Why { get; }
}
