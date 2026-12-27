namespace DssHarness.Core.Codebase;

/// <summary>What linking a whole tree gave, as it is written and never linked from in this process (<see cref="CodeGraphLinker.Written"/>).</summary>
/// <param name="Symbols">Every node, read by its id.</param>
/// <param name="Output">Every edge, count and sign.</param>
/// <param name="Schemes">How many of the nodes other than files' are of each scheme.</param>
/// <param name="References">How many references were found.</param>
/// <param name="Root">Where the tree stood.</param>
/// <param name="KeyNaming">The naming policies its keys were joined by.</param>
/// <param name="Keeping">What a change of the tree is linked from.</param>
internal sealed record LinkWritten(
    CodeGraphLinker.LinkedSymbols Symbols,
    WrittenOutput.Answer Output,
    IReadOnlyDictionary<string, int> Schemes,
    int References,
    CodeGraphTreeRoot Root,
    IReadOnlyList<string> KeyNaming,
    LinkKeeping Keeping);
