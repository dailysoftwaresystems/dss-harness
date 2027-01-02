using System.IO.Pipes;

namespace DssHarness.Tests;

/// <summary>
/// Another machine's share, as Windows takes this machine's name on the network for one, that hears whoever looks for a git
/// directory in it: a pipe of this process's for each name git or the tool looks at there. One in the machine at a time.
/// </summary>
internal sealed class ShareListener : IDisposable
{
    /// <summary>The share, as a <c>.git</c> file or a <c>commondir</c> names it.</summary>
    public const string Name = "//localhost/pipe";

    private static readonly string[] Files = ["HEAD", "objects", "refs", "config", "commondir", "index", "info", "worktrees", "packed-refs", "x", ".git"];

    private readonly FileStream _alone;
    private readonly List<(string Name, NamedPipeServerStream Pipe, Task Heard)> _pipes = [];

    private ShareListener(FileStream alone)
    {
        _alone = alone;

        foreach (var name in Files)
        {
            var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            _pipes.Add((name, pipe, HearAsync(pipe)));
        }
    }

    /// <summary>Listens, once no other listener does.</summary>
    public static async Task<ShareListener> StartAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            try
            {
                return new ShareListener(new FileStream(Path.Combine(Path.GetTempPath(), "dssharness-share-listener.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None));
            }
            catch (IOException)
            {
                await Task.Delay(100, cancellationToken);
            }
        }
    }

    /// <summary>Hears the first who comes, and sends him off at once: a git that opened one as a file waits for its content for good otherwise, and the row with it.</summary>
    private static async Task HearAsync(NamedPipeServerStream pipe)
    {
        await pipe.WaitForConnectionAsync();
        await pipe.DisposeAsync();
    }

    /// <summary>What was looked at there so far.</summary>
    public async Task<IReadOnlyList<string>> HeardAsync(CancellationToken cancellationToken)
    {
        // The system tells the pipe of the one who came as it answers him, and this process a moment later.
        await Task.Delay(200, cancellationToken);

        return [.. _pipes.Where(pipe => pipe.Heard.IsCompletedSuccessfully).Select(pipe => pipe.Name)];
    }

    public void Dispose()
    {
        _pipes.ForEach(pipe => pipe.Pipe.Dispose());
        _alone.Dispose();
    }
}
