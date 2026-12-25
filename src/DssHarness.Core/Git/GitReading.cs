namespace DssHarness.Core.Git;

/// <summary>One commit as a reader of history is told it (<see cref="IGitClient.LogAsync"/>, <see cref="IGitClient.ReadCommitAsync"/>).</summary>
/// <param name="Hash">Its full id.</param>
/// <param name="Parents">Its parents' full ids, in its order; none for a root commit.</param>
/// <param name="Author">Its author's name.</param>
/// <param name="Email">Its author's address.</param>
/// <param name="Date">When it was authored, in ISO 8601 with its offset.</param>
/// <param name="Subject">The first line of its message.</param>
/// <param name="Message">Its whole message, as git keeps it.</param>
public sealed record GitCommitEntry(string Hash, IReadOnlyList<string> Parents, string Author, string Email, string Date, string Subject, string Message);

/// <summary>One path a comparison found changed (<see cref="IGitClient.ListChangesAsync"/>), and how.</summary>
/// <param name="Kind">How, as git's <c>--name-status</c> letters it: <c>A</c> added, <c>D</c> deleted, <c>M</c> modified, <c>T</c> its type changed, <c>U</c> unmerged.</param>
/// <param name="Path">The path, as git holds it.</param>
public sealed record GitChange(char Kind, GitName Path);

/// <summary>One ref of a repository's, as <see cref="IGitClient.ListRefsAsync"/> lists it.</summary>
/// <param name="Name">Its full name, as git lists it (<c>refs/heads/main</c>).</param>
/// <param name="Object">The full id of the object it names - for a tag's own object, the object the tag names.</param>
public sealed record GitRef(string Name, string Object);

/// <summary>One line of a file as blame tells it (<see cref="IGitClient.BlameAsync"/>).</summary>
/// <param name="Line">Its number in the file, from 1.</param>
/// <param name="Commit">The full id of the commit that last changed it.</param>
/// <param name="Author">That commit's author's name.</param>
/// <param name="Date">When that commit was authored, in ISO 8601 with its offset.</param>
/// <param name="Summary">That commit's subject.</param>
/// <param name="Text">The line.</param>
public sealed record GitBlameLine(long Line, string Commit, string Author, string Date, string Summary, string Text);
