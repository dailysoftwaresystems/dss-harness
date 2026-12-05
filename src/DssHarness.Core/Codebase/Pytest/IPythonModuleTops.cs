namespace DssHarness.Core.Codebase.Pytest;

/// <summary>
/// What the top of a Python module binds, as the graph's reading of Python reads it: the contract a reader outside the graph's
/// implementations reads it through - pytest's shards, of each <c>conftest.py</c> pytest may load and each module it may import -
/// which the implementation that reads Python implements and the graph's registry holds (<see cref="CodeGraphExtractors"/>), so
/// Python's code has one reading and nothing outside the implementations' own folder names one of them.
/// </summary>
internal interface IPythonModuleTops
{
    /// <summary>
    /// The names the top of the module <paramref name="input"/> binds - what it declares and what it imports alike, the names its
    /// module holds of its own as it is loaded, and each a <c>global</c> statement declares - or, where they are not read, none and
    /// why.
    /// </summary>
    /// <param name="input">The module.</param>
    (IReadOnlyList<string> Names, string? Unread) TopNames(CodeFileInput input);
}
