using System.ComponentModel;
using System.Globalization;

namespace DssHarness.Core.Processes;

/// <summary>A process the walk of a tree could not end or hold: which, and why, so whoever asked can know it again.</summary>
/// <param name="id">The process's id.</param>
/// <param name="error">The system's error.</param>
internal sealed class ProcessUnendedException(int id, int error)
    : Win32Exception(error, $"pid {id.ToString(CultureInfo.InvariantCulture)} could not be ended: {new Win32Exception(error).Message}")
{
    /// <summary>The process's id.</summary>
    public int Id { get; } = id;
}
