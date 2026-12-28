namespace DssHarness.Core.Configuration;

/// <summary>What a run may do in the repositories this one holds as submodules.</summary>
public sealed class SubmoduleSettings
{
    /// <summary>
    /// The submodules a run may change, each by its path from the repository's root. Left out, which is the default, a run may
    /// change any submodule its approved plan names; an empty list lets it change none.
    /// </summary>
    public List<string>? MayChange { get; init; }
}
