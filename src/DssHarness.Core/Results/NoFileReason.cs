namespace DssHarness.Core.Results;

/// <summary>
/// What stands at a path a sync's reading of a tree or a copy named, where no file is (<see cref="HarnessException.NoFile"/>):
/// told apart because each is answered its own way - nothing there, or a directory in its place, is a tree that moved since it
/// was read; a link at the path or on its way is what no reading goes through, which the same run again meets again.
/// </summary>
public enum NoFileReason
{
    /// <summary>A file is there, or the refusal says nothing of what is.</summary>
    None,

    /// <summary>Nothing is at the path, or along it.</summary>
    Nothing,

    /// <summary>A directory is at the path.</summary>
    Directory,

    /// <summary>A link stands at the path or on its way, which the reading never goes through.</summary>
    Link,
}
