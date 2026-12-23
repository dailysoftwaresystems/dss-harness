namespace DssHarness.Core.Codebase.NodeLookup;

/// <summary>
/// What a tool's lookup takes a target a package's <c>imports</c> give a name of its own as: the contract the link reads it
/// through (<see cref="CodeImportForms.Own"/>, <see cref="ExtractImport.Through"/>), which the reading of a package's manifest
/// implements and the graph's registry holds (<see cref="CodeGraphExtractors"/>), so what a configuration's <c>extends</c>
/// finds and what the link looks for are one rule, and nothing outside the implementations' own folder names one of them.
/// </summary>
internal interface IOwnNameLookups
{
    /// <summary>
    /// What <paramref name="given"/>, a target of a package's <c>imports</c>, is tried as where the tool's
    /// <paramref name="lookup"/> takes the name - <see cref="CodeDirectoryLookups.Main"/> as Node takes one,
    /// <see cref="CodeDirectoryLookups.Configuration"/> as TypeScript's lookup of a configuration does - in order: each a path
    /// from the package's directory, or an address the tree's package roots resolve, by the lookup it says
    /// (<see cref="ExtractImport.Through"/>); <see langword="null"/> where it is asked of none.
    /// </summary>
    /// <param name="lookup">The tool's lookup.</param>
    /// <param name="given">What a key of the package's <c>imports</c> gives the name (<see cref="PackageExports.TargetsOf"/>).</param>
    IReadOnlyList<(string Named, string? Through)> OwnGiven(string lookup, PackageTarget given);
}
