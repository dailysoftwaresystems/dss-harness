namespace DssHarness.Core.FileSystem;

/// <summary>
/// A text that is no path the system takes, or a name in it that no entry can have - a character or a form the system
/// refuses in one, or more of them than a name holds: what the walk of a path's links (<see cref="HeldLinkWalk"/>) and the
/// calls it opens each name by raise for it. The system opens nothing by such a text, whoever asks, so it leads nowhere
/// (<see cref="DssHarness.Core.Results.KnownCauses.LeadsNowhere"/>) - as a word that names no place, an address or an option, read as a path
/// does - and it is told apart from a place that is there and could not be opened, which is untold
/// (<see cref="UntoldPathException"/>). An <see cref="IOException"/>, as the runtime's own file calls answer one.
/// </summary>
/// <param name="message">What is no path, and what the system says of it.</param>
/// <param name="inner">What the runtime refused the text by, where it did.</param>
public sealed class NoPathException(string message, Exception? inner = null) : IOException(message, inner);
