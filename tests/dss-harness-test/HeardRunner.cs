using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>Runs through <paramref name="inner"/>, keeping what each child is written.</summary>
internal sealed class HeardRunner(IProcessRunner inner) : IProcessRunner
{
    /// <summary>How many children were started.</summary>
    public int Starts { get; private set; }

    /// <summary>The files a server of TypeScript was told since the last asking, by the ends of their names, in order.</summary>
    public IReadOnlyList<string> Opened()
    {
        var said = Said.ToString();
        Said.Clear();
        return [.. System.Text.RegularExpressions.Regex.Matches(said, "(?:\"file\":\"(?<file>[^\"]*)\",\"fileContent\")|(?:didOpen\",\"params\":\\{\"textDocument\":\\{\"uri\":\"(?<file>[^\"]*)\")").Select(match => Path.GetFileName(match.Groups["file"].Value)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
    }

    public System.Text.StringBuilder Said { get; } = new();

    /// <summary>The arguments the last child that is written to, a server, was started with.</summary>
    public IReadOnlyList<string> Started { get; private set; } = [];

    public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
    {
        Starts++;
        Started = request.StandardInput is null ? Started : request.Arguments;
        return inner.RunAsync(request.StandardInput is not { } input ? request : request with { StandardInput = ChildInput.WrittenBy((stream, exited) => input.WriteTo(new Kept(stream, Said), exited)) }, cancellationToken);
    }

    public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => inner.Locate(command);

    public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => inner.Locate(command, startsIn);

    private sealed class Kept(Stream to, System.Text.StringBuilder said) : MemoryStream
    {
        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            said.Append(System.Text.Encoding.UTF8.GetString(buffer));
            to.Write(buffer);
        }

        public override void Flush() => to.Flush();
    }
}
