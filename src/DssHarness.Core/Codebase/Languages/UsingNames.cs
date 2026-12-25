namespace DssHarness.Core.Codebase.Languages;

/// <summary>The one reader of a using directive's names this build holds (<see cref="IUsingNameReader"/>).</summary>
internal static class UsingNames
{
    /// <summary>The C# part's reader, found by the one scan of the core's parts.</summary>
    public static IUsingNameReader CSharp => CoreImplementations<IUsingNameReader>.OfThisBuild.Single();
}
