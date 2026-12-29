using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace DssHarness.Core.Agents.Runtime;

/// <summary>
/// The files the agent was shown, each by the digest it had then: what an edit is checked against. What a call that only
/// reads notes is its own until its answer is given (<see cref="Call.Seen"/>): one held back (<see cref="AgentContextFill.Takes"/>)
/// showed the agent nothing, whatever the calls beside it were given of the same file. What any other notes stands at once.
/// </summary>
/// <param name="paths">How the machine compares paths.</param>
internal sealed class ViewedFiles(StringComparer paths)
{
    private readonly ConcurrentDictionary<string, string> _digests = new(paths);
    private readonly AsyncLocal<Call?> _call = new();

    /// <summary>The digest <paramref name="path"/> had as it was shown.</summary>
    /// <param name="path">The file.</param>
    public string this[string path]
    {
        set => (_call.Value?.Noting ?? _digests)[path] = value;
    }

    /// <summary>Whether <paramref name="path"/> was shown.</summary>
    /// <param name="path">The file.</param>
    public bool ContainsKey(string path) => _digests.ContainsKey(path);

    /// <summary>The digest <paramref name="path"/> had as it was shown, where it was.</summary>
    /// <param name="path">The file.</param>
    /// <param name="digest">The digest.</param>
    public bool TryGetValue(string path, [MaybeNullWhen(false)] out string digest) => _digests.TryGetValue(path, out digest);

    /// <summary>Forgets <paramref name="path"/>: it is gone, or moved.</summary>
    /// <param name="path">The file.</param>
    /// <param name="digest">The digest it had as it was shown.</param>
    public bool TryRemove(string path, [MaybeNullWhen(false)] out string digest) => _digests.TryRemove(path, out digest);

    /// <summary>A call that only reads begins: what is noted from here on, by it and by what it awaits, is its own until its answer is given.</summary>
    public Call Begin() => _call.Value = new Call(this, paths);

    /// <summary>What one call noted.</summary>
    internal sealed class Call(ViewedFiles files, StringComparer paths)
    {
        /// <summary>The files it noted.</summary>
        internal ConcurrentDictionary<string, string> Noting { get; } = new(paths);

        /// <summary>Whether it noted a file as shown.</summary>
        public bool Noted => !Noting.IsEmpty;

        /// <summary>Its answer is given: the agent saw each file it noted.</summary>
        public void Seen()
        {
            foreach (var (path, digest) in Noting)
            {
                files._digests[path] = digest;
            }
        }
    }
}
