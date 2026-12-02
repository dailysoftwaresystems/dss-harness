namespace DssHarness.Core.Configuration;

/// <summary>How a workflow step reads the value of one of its keys (<see cref="KeyDescription.Reading"/>).</summary>
public enum KeyReading
{
    /// <summary>As it is written: a template where the step's type fills the key, and otherwise a value read as it stands.</summary>
    AsWritten,

    /// <summary>As an expression the grammar reads, never filled as a template.</summary>
    Expression,

    /// <summary>As a list of names written out, read as they stand, or, given a single value, an expression yielding one.</summary>
    ListOrExpression,
}
