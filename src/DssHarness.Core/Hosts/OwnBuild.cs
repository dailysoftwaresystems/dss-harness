using System.IO.Compression;
using System.Reflection;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Hosts;

/// <summary>A build of this tool that was not published on nuget.org, by the package it was installed from here.</summary>
/// <param name="Package">The package's file on this machine.</param>
/// <param name="Version">The version it is.</param>
/// <param name="Sha256">The SHA-256 of the package, in lower-case hex: what a host is asked for once it holds it.</param>
public sealed record OwnBuild(string Package, string Version, string Sha256)
{
    /// <summary>How much of the package's digest names its folder on a host: enough to tell any two builds of one version apart there.</summary>
    private const int NamedBy = 12;

    /// <summary>
    /// The folder it is kept in on a host, among the others (<see cref="OwnBuildPlace.Directories"/>): its version, the start of its package's digest, and whoever
    /// handed it over, whose alone it is - so nobody else's hand-over or clearing ever meets it.
    /// </summary>
    /// <param name="by">Whoever hands it over (<see cref="OwnBuildUses.By"/>).</param>
    public string FolderOf(string by) => $"{Version}-{Sha256[..NamedBy]}-{by}";
}

/// <summary>What the running build was installed from, as far as a host needs to know it.</summary>
/// <param name="Own">The build of one's own it is, whose package a host is handed; <see langword="null"/> for a release, which a host installs from nuget.org itself.</param>
/// <param name="Refused">Why no host can be given this build; <see langword="null"/> where one can.</param>
public sealed record RunningPackage(OwnBuild? Own, string? Refused)
{
    /// <summary>A release of nuget.org.</summary>
    public static RunningPackage Release { get; } = new(null, null);
}

/// <summary>Says what the running build was installed from.</summary>
public interface IRunningPackage
{
    /// <summary>What it was installed from, read once.</summary>
    RunningPackage Current { get; }
}

/// <inheritdoc cref="IRunningPackage"/>
/// <remarks>
/// An install keeps the package it was made from in a directory above the tool's assembly, a tool directory's store and the
/// package cache <c>dotnet tool exec</c> runs from alike. nuget.org signs every package it takes, so one that holds no
/// signature came from elsewhere: a folder, or another feed, whose packages are handed to a host as a build of one's own is.
/// </remarks>
/// <param name="fileSystem">Reads the package.</param>
/// <param name="identity">Which build is running.</param>
/// <param name="assembly">The running tool's own assembly, whole; the process's entry assembly where left out.</param>
public sealed class RunningPackageReader(IFileSystem fileSystem, IToolIdentityProvider identity, string? assembly = null) : IRunningPackage
{
    /// <summary>The entry of a package that holds its signature.</summary>
    internal const string Signature = ".signature.p7s";

    private readonly Lazy<RunningPackage> _current = new(() => Read(fileSystem, identity.Current, assembly ?? Assembly.GetEntryAssembly()!.Location));

    public RunningPackage Current => _current.Value;

    private static RunningPackage Read(IFileSystem fileSystem, ToolIdentity running, string assembly)
    {
        var name = $"{ToolPackage.Id}.{running.Version}.nupkg".ToLowerInvariant();
        var package = Above(assembly).Select(directory => Path.Combine(directory, name)).FirstOrDefault(fileSystem.FileExists);

        if (package is null)
        {
            return new(null, $"the {ToolPackage.Id} {running.Version} running here at '{assembly}' was installed from no package, so no host can be given it: pack it and install it from the folder it is packed to first");
        }

        try
        {
            using (var stream = fileSystem.OpenRead(package))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true))
            {
                if (archive.GetEntry(Signature) is not null)
                {
                    return RunningPackage.Release;
                }

                var held = archive.Entries.FirstOrDefault(entry => entry.FullName.StartsWith("tools/", StringComparison.Ordinal) && entry.Name == ToolPackage.Assembly);

                if (held is null || !Holds(held, running.AssemblySha256))
                {
                    return new(null, $"'{package}' does not hold the {ToolPackage.Id} {running.Version} running here, so no host can be given it: install it anew from the package it was packed to");
                }
            }

            using var whole = fileSystem.OpenRead(package);

            return new(new OwnBuild(package, running.Version, FileContentHash.OfStream(whole)), null);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is InvalidDataException)
        {
            return new(null, $"the package this {ToolPackage.Id} {running.Version} was installed from, '{package}', could not be read, so no host can be given it: {ex.Message.TrimEnd('.')}");
        }
    }

    private static bool Holds(ZipArchiveEntry entry, string sha256)
    {
        using var stream = entry.Open();

        return string.Equals(FileContentHash.OfStream(stream), sha256, StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<string> Above(string path)
    {
        for (var directory = Path.GetDirectoryName(path); directory is not null; directory = Path.GetDirectoryName(directory))
        {
            yield return directory;
        }
    }
}

/// <summary>A program run on a host, its arguments - every one a word each shell reads literally - and what it reads on its standard input.</summary>
/// <param name="Program">The program.</param>
/// <param name="Arguments">Its arguments.</param>
/// <param name="Input">Its standard input.</param>
internal sealed record OwnBuildAsk(string Program, IReadOnlyList<string> Arguments, string Input);

/// <summary>
/// Where a host keeps the builds of one's own it was handed, and what it is asked to keep one: <c>sh</c> and <c>dd</c> on
/// Linux and macOS, Windows PowerShell on Windows, each of which such a host holds before anything of this tool is there.
/// </summary>
/// <remarks>
/// Below the home directory, beside the released tool's directory and never in it, so the release a host has is neither read nor
/// changed. Each build is made in a folder of its hand-over's own and only then named what a build there is named, its mark
/// in it, so a folder of that name that holds the mark is whole, and a connection cut before leaves none. Every folder's name says whose it
/// is, a machine's and user's, and only a hand-over of theirs touches it, one at a time (<see cref="OwnBuildHandOver"/>): it takes away what an earlier one
/// that was cut left, and, once a new build is laid, those no longer needed.
/// </remarks>
internal static class OwnBuildPlace
{
    /// <summary>The file in a build's folder that says this tool made it, written as it was laid.</summary>
    public const string Mark = "dssharness-own-build";

    /// <summary>How much of an identifier of its own names a hand-over's folder, and one a build is taken away by: no longer than it was made by.</summary>
    public const int NamedBy = 12;

    /// <summary>What the name of a folder a hand-over makes a build in starts with.</summary>
    public const string Coming = "coming-";

    /// <summary>The directory below a hand-over's folder the package is put in, the one source it is installed from.</summary>
    private const string PackageDirectory = "package";

    /// <summary>How many of whoever's builds stay on a host, those laid last: the one laid now and the one before it.</summary>
    public const int Kept = 2;

    /// <summary>What <see cref="Asking"/> answers where the build is there.</summary>
    public const string There = "there";

    /// <summary>What <see cref="Asking"/> answers where it is not, once the folder it is to be made in stands.</summary>
    public const string Room = "room";

    /// <summary>The directory the builds are kept in, below the home directory, a directory at a time.</summary>
    public static IReadOnlyList<string> Directories { get; } = [".dotnet", ToolPackage.Command + "-own"];

    /// <summary>The directory in a build's folder that holds the records it keeps for itself (<see cref="UserState.Own"/>): it goes with the folder, and stays while a process runs from it.</summary>
    public const string RecordsDirectory = "records";

    /// <summary>
    /// Where the build <paramref name="assembly"/> is of keeps its own records, where it was handed over: told by the place it runs from alone, so every
    /// process of it finds the one place whatever environment it was started with, and no other program is told of it. <see langword="null"/> for any other.
    /// </summary>
    /// <param name="assembly">The tool's assembly, whole.</param>
    public static string? RecordsOf(string? assembly) => Below(assembly, Directories[1], RecordsDirectory);

    /// <summary>
    /// The directory the builds on trial are kept in, a folder for each, below one named as <see cref="Directories"/>'s first is: a build that works over trees
    /// nobody else's tool works over, as those this tool's tests start are.
    /// </summary>
    public const string TrialDirectory = ToolPackage.Command + "-trial";

    /// <summary>The directory in the folder of a build on trial that stands for the account's isolation directory (<see cref="UserState.AccountIsolationDirectory"/>).</summary>
    public const string TrialAccount = "account";

    /// <summary>
    /// What stands for the account's isolation directory for the build <paramref name="assembly"/> is of, where it is one on trial: told, as <see cref="RecordsOf"/>
    /// is, by the place it runs from alone, and by no variable - so a tool installed anywhere else keeps to the account's whatever a program that
    /// starts it, or the work it launches, sets. <see langword="null"/> for any other.
    /// </summary>
    /// <param name="assembly">The tool's assembly, whole.</param>
    public static string? TrialAccountOf(string? assembly) => Below(assembly, TrialDirectory, TrialAccount);

    /// <summary>The directory <paramref name="kept"/> in the folder of the build <paramref name="assembly"/> is of, where that folder is one of <paramref name="builds"/>'s.</summary>
    private static string? Below(string? assembly, string builds, string kept)
    {
        for (var folder = Path.GetDirectoryName(assembly); folder is not null; folder = Path.GetDirectoryName(folder))
        {
            if (Path.GetDirectoryName(folder) is { } at && Path.GetFileName(at) == builds && Path.GetFileName(Path.GetDirectoryName(at)) == Directories[0])
            {
                return Path.Combine(folder, kept);
            }
        }

        return null;
    }

    /// <summary>A path below the home directory, as a command there is given it.</summary>
    /// <param name="shell">The shell the host hands a command line to.</param>
    /// <param name="names">Its names below <see cref="Directories"/>.</param>
    public static string At(RemoteShell shell, params ReadOnlySpan<string> names)
        => string.Join(shell == RemoteShell.Cmd ? '\\' : '/', (IEnumerable<string>)[.. Directories, .. names]);

    /// <summary>The package's own place in a hand-over's folder.</summary>
    /// <param name="build">The build.</param>
    /// <param name="coming">The hand-over's folder.</param>
    /// <param name="shell">The shell the host hands a command line to.</param>
    public static string PackageAt(OwnBuild build, string coming, RemoteShell shell) => At(shell, coming, PackageDirectory, $"{ToolPackage.Id}.{build.Version}.nupkg");

    /// <summary>The package's directory in a hand-over's folder.</summary>
    /// <param name="coming">The hand-over's folder.</param>
    /// <param name="shell">The shell the host hands a command line to.</param>
    public static string SourceAt(string coming, RemoteShell shell) => At(shell, coming, PackageDirectory);

    /// <summary>Asks whether the build <paramref name="folder"/> names is there, and otherwise makes <paramref name="coming"/> for it, taking away what an earlier hand-over of <paramref name="by"/> left.</summary>
    /// <param name="folder">The build's folder (<see cref="OwnBuild.FolderOf"/>).</param>
    /// <param name="by">Whoever hands it over (<see cref="OwnBuildUses.By"/>).</param>
    /// <param name="coming">The folder it is made in.</param>
    /// <param name="windows">Whether the host is Windows.</param>
    public static OwnBuildAsk Asking(string folder, string by, string coming, bool windows) => windows
        ? Shell($$"""
            {{Start(folder)}}
            if ([IO.File]::Exists($m)) { '{{There}}'; exit 0 }
            [void][IO.Directory]::CreateDirectory($r)
            if ((New-Object IO.DirectoryInfo $r).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "'$r' is a link" }
            foreach ($o in [IO.Directory]::GetDirectories($r, '{{Coming}}{{by}}-*')) { [IO.Directory]::Delete($o, $true) }
            [void][IO.Directory]::CreateDirectory("$r\{{coming}}\{{PackageDirectory}}")
            '{{Room}}'
            """)
        : Shell($$"""
            {{StartPosix(folder)}}
            if [ -f "$m" ]; then echo {{There}}; exit 0; fi
            umask 077
            mkdir -p "$r" || exit 1
            if [ -L "$r" ]; then echo "'$r' is a link" >&2; exit 1; fi
            for o in "$r"/{{Coming}}{{by}}-*; do if [ -d "$o" ] && [ ! -L "$o" ]; then rm -rf "$o" || exit 1; fi; done
            mkdir "$r/{{coming}}" "$r/{{coming}}/{{PackageDirectory}}" || exit 1
            echo {{Room}}
            """, posix: true);

    /// <summary>What writes its standard input, every byte as it is, to the package's place.</summary>
    /// <param name="build">The build.</param>
    /// <param name="coming">The folder it is made in.</param>
    /// <param name="windows">Whether the host is Windows.</param>
    public static OwnBuildAsk Taking(OwnBuild build, string coming, bool windows) => windows
        ? Shell($$"""
            {{Root(windows: true)}}
            $i = [Console]::OpenStandardInput()
            $o = [IO.File]::Create("$r\{{coming}}\{{PackageDirectory}}\{{ToolPackage.Id}}.{{build.Version}}.nupkg")
            try { $i.CopyTo($o, 65536) } finally { $o.Dispose() }
            """)
        : new("dd", [$"of={PackageAt(build, coming, RemoteShell.Standard)}", "bs=65536"], string.Empty);

    /// <summary>Asks the SHA-256 of the package as it stands on the host, which is the answer's first word in lower or upper case.</summary>
    /// <param name="build">The build.</param>
    /// <param name="coming">The folder it is made in.</param>
    /// <param name="windows">Whether the host is Windows.</param>
    public static OwnBuildAsk Digesting(OwnBuild build, string coming, bool windows) => windows
        ? Shell($$"""
            {{Root(windows: true)}}
            $i = [IO.File]::OpenRead("$r\{{coming}}\{{PackageDirectory}}\{{ToolPackage.Id}}.{{build.Version}}.nupkg")
            try { [BitConverter]::ToString([Security.Cryptography.SHA256]::Create().ComputeHash($i)).Replace('-', '') } finally { $i.Dispose() }
            """)
        : Shell($$"""
            {{Root(windows: false)}}
            p="$r/{{coming}}/{{PackageDirectory}}/{{ToolPackage.Id}}.{{build.Version}}.nupkg"
            if command -v sha256sum >/dev/null 2>&1; then sha256sum < "$p"; else shasum -a 256 < "$p"; fi
            """, posix: true);

    /// <summary>
    /// Names the build made in <paramref name="coming"/> what a build there is named, its package taken away and its mark in it:
    /// one step of the file system's, so it is there whole or not at all. Windows refuses it in the same words while a scanner holds a file just written there and where this user may
    /// rename no folder: told apart by an empty folder made beside it, which nothing holds. Where that one is not renamed either, it is refused, saying so; else it is
    /// tried again until the holder lets go, and whoever waits for the answer is told so. Answers <see cref="There"/> once a whole one stands.
    /// </summary>
    /// <param name="build">The build.</param>
    /// <param name="folder">The build's folder (<see cref="OwnBuild.FolderOf"/>).</param>
    /// <param name="coming">The folder it was made in.</param>
    /// <param name="windows">Whether the host is Windows.</param>
    public static OwnBuildAsk Naming(OwnBuild build, string folder, string coming, bool windows) => windows
        ? Shell($$"""
            {{Start(folder)}}
            $n = "$r\{{coming}}"
            [IO.Directory]::Delete("$n\{{PackageDirectory}}", $true)
            [IO.File]::WriteAllText("$n\{{Mark}}", "{{build.Sha256}}`n")
            while ([IO.Directory]::Exists($n)) {
                if ([IO.Directory]::Exists($f)) { throw "'$f' stands there, and is no build this tool made" }
                try { [IO.Directory]::Move($n, $f) } catch [IO.IOException], [UnauthorizedAccessException] {
                    $why = $_.Exception.Message
                    [void][IO.Directory]::CreateDirectory("$n-try")
                    try { [IO.Directory]::Move("$n-try", "$n-tried") } catch { throw "this user may rename no folder in '$r': $why" }
                    [IO.Directory]::Delete("$n-tried")
                    [Threading.Thread]::Sleep(200)
                }
            }
            '{{There}}'
            """)
        : Shell($$"""
            {{StartPosix(folder)}}
            n="$r/{{coming}}"
            rm -rf "$n/{{PackageDirectory}}" || exit 1
            echo {{build.Sha256}} > "$n/{{Mark}}" || exit 1
            if [ -e "$f" ] || [ -L "$f" ]; then echo "'$f' stands there, and is no build this tool made" >&2; exit 1; fi
            mv "$n" "$f" || exit 1
            echo {{There}}
            """, posix: true);

    /// <summary>
    /// Takes away the builds <paramref name="by"/> handed over but the <see cref="Kept"/> laid last, those <paramref name="used"/> and those a process there runs from -
    /// a run held on the host goes on once the command that asked it has ended. Only a folder of its name that holds this tool's mark and is no link. Each is
    /// first given a hand-over's name, by which nothing starts it and the next hand-over takes away what a cut left of it. Windows renames a folder a process
    /// runs from, but opens no program that runs to be written, whoever runs it: that is how one is told there.
    /// </summary>
    /// <param name="by">Whoever handed them over (<see cref="OwnBuildUses.By"/>).</param>
    /// <param name="used">The folders commands still use, whoever handed them over and on whichever host: those of another are never asked about.</param>
    /// <param name="windows">Whether the host is Windows.</param>
    public static OwnBuildAsk Clearing(string by, IReadOnlyList<string> used, bool windows) => windows
        ? Shell($$"""
            {{Root(windows: true)}}
            $used = @({{string.Join(", ", Of(by, used).Select(folder => $"'{folder}'"))}})
            (New-Object IO.DirectoryInfo $r).GetDirectories('*-{{by}}') |
                Where-Object { -not $_.Name.StartsWith('{{Coming}}') -and -not ($_.Attributes -band [IO.FileAttributes]::ReparsePoint) -and [IO.File]::Exists("$($_.FullName)\{{Mark}}") } |
                Sort-Object { [IO.File]::GetLastWriteTimeUtc("$($_.FullName)\{{Mark}}") } -Descending | Select-Object -Skip {{Kept}} |
                Where-Object { $used -notcontains $_.Name } | ForEach-Object {
                    $gone = "$r\{{Coming}}{{by}}-$([Guid]::NewGuid().ToString('N').Substring(0, {{NamedBy}}))"
                    $x = "$($_.FullName)\{{ToolPackage.ProgramOn(windowsHost: true)}}"
                    try { if ([IO.File]::Exists($x)) { [IO.File]::Open($x, 'Open', 'Write', 'None').Dispose() } } catch [IO.IOException], [UnauthorizedAccessException] { return }
                    try { [IO.Directory]::Move($_.FullName, $gone) } catch [IO.IOException], [UnauthorizedAccessException] { return }
                    [IO.Directory]::Delete($gone, $true)
                }
            """)
        : Shell($$"""
            {{Root(windows: false)}}
            cd "$r" || exit 1
            runs=$(ps -A -ww -o args=) || exit 1
            kept=0
            for m in $(ls -t -- *-{{by}}/{{Mark}}); do
              o=${m%/*}
              case "$o" in {{Coming}}*) continue;; esac
              if [ -L "$o" ]; then continue; fi
              kept=$((kept + 1))
              if [ "$kept" -le {{Kept}} ]; then continue; fi
              case " {{string.Join(' ', Of(by, used))}} " in *" $o "*) continue;; esac
              case "$runs" in *"$o/"*) continue;; esac
              mv "$o" "{{Coming}}{{by}}-$o" && rm -rf "{{Coming}}{{by}}-$o" || exit 1
            done
            """, posix: true);

    /// <summary>The folders among <paramref name="used"/> that <paramref name="by"/> handed over (<see cref="OwnBuild.FolderOf"/>).</summary>
    private static IEnumerable<string> Of(string by, IReadOnlyList<string> used) => used.Where(folder => folder.EndsWith($"-{by}", StringComparison.Ordinal));

    /// <summary>What each script starts with: the directory of the builds - on Windows whole, whatever directory .NET takes for the current one.</summary>
    private static string Root(bool windows) => windows
        ? $$"""
            $ErrorActionPreference = 'Stop'; $ProgressPreference = 'SilentlyContinue'
            $r = [IO.Path]::GetFullPath([IO.Path]::Combine((Get-Location -PSProvider FileSystem).ProviderPath, '{{string.Join('\\', Directories)}}'))
            """
        : $"r={string.Join('/', Directories)}";

    /// <summary>What a script about one build starts with: the directory of the builds, the build's folder and its mark.</summary>
    private static string Start(string folder) => $"{Root(windows: true)}; $f = \"$r\\{folder}\"; $m = \"$f\\{Mark}\"";

    /// <summary>The same for a POSIX shell.</summary>
    private static string StartPosix(string folder) => $"{Root(windows: false)}; f=\"$r/{folder}\"; m=\"$f/{Mark}\"";

    private static OwnBuildAsk Shell(string script, bool posix = false) => posix
        ? new("sh", ["-s"], script.ReplaceLineEndings("\n") + "\n")
        : new(WindowsHostProcesses.Program, WindowsHostProcesses.Encoded(script), string.Empty);
}

/// <summary>
/// Hands the running build to a host, where it is one of one's own (<see cref="OwnBuild"/>): its package over the connection's own standard input,
/// installed there by the host's <c>dotnet</c> from that package alone, in a folder of its own.
/// </summary>
/// <param name="ask">Runs a program on the host that changes the tool there, told what was under way for where the host is lost under it.</param>
/// <param name="fileSystem">Reads the package.</param>
/// <param name="uses">Who hands it over, and which builds of theirs are in use.</param>
/// <param name="warn">Says a line.</param>
internal sealed class OwnBuildHandOver(
    Func<OwnBuildAsk, ChildInput, string, CancellationToken, Task<ProcessResult>> ask,
    IFileSystem fileSystem,
    OwnBuildUses uses,
    Action<string> warn)
{
    /// <summary>
    /// Brings <paramref name="build"/> to the host where it is not there. One hand-over at a time goes from this machine's user to one place, so a
    /// second waits and takes what the first laid.
    /// </summary>
    /// <param name="build">The build.</param>
    /// <param name="connection">The connection, whose <c>dotnet</c> installs it.</param>
    /// <param name="windows">Whether the host is Windows.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>Why the host has not got it, or what bringing it there took, if anything.</returns>
    public async Task<(string? Reason, string? Action)> BringAsync(OwnBuild build, HostConnection connection, bool windows, CancellationToken cancellationToken)
    {
        var by = uses.By(connection);
        var folder = build.FolderOf(by);

        using var hold = await MachineWideMutex.HoldAsync(
            MachineWideMutex.NameFor("own-build", [Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile, Environment.SpecialFolderOption.DoNotVerify), by)], ignoreCase: false),
            $"the hand-over of {ToolPackage.Id} {build.Version} to {connection.Host}",
            Timeout.InfiniteTimeSpan,
            cancellationToken).ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();

        // Said before the build is looked for: from here on no clearing of another command of this machine's takes it.
        var used = uses.Using(folder);
        var coming = $"{OwnBuildPlace.Coming}{by}-{Guid.NewGuid().ToString("N")[..OwnBuildPlace.NamedBy]}";
        var what = $"{ToolPackage.Id} {build.Version}, a build of this machine's own,";
        var doing = $"as {what} was being handed to it";
        var asked = await ScriptAsync(OwnBuildPlace.Asking(folder, by, coming, windows)).ConfigureAwait(false);

        if (Says(asked, OwnBuildPlace.There))
        {
            return (null, null);
        }

        if (!Says(asked, OwnBuildPlace.Room))
        {
            return Failed("no folder could be made for it there", asked);
        }

        var taking = OwnBuildPlace.Taking(build, coming, windows);
        var taken = await ask(taking, ChildInput.WrittenBy(stream =>
        {
            using var package = fileSystem.OpenRead(build.Package);
            package.CopyTo(stream);
        }), doing, cancellationToken).ConfigureAwait(false);

        if (!taken.Succeeded)
        {
            return Failed("its package could not be written there", taken);
        }

        var digest = await ScriptAsync(OwnBuildPlace.Digesting(build, coming, windows)).ConfigureAwait(false);

        if (!digest.Succeeded)
        {
            return Failed("its package could not be read back there", digest);
        }

        if (!digest.StandardOutput.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Contains(build.Sha256, StringComparer.OrdinalIgnoreCase))
        {
            return Failed("its package did not arrive there as it is here, and nothing was installed from it", digest);
        }

        var directory = OwnBuildPlace.At(connection.Shell, coming);
        var installed = await ask(
            new OwnBuildAsk(connection.Spell(HostInspector.DotnetProgram), ToolPackage.OwnArguments(build.Version, directory, OwnBuildPlace.SourceAt(coming, connection.Shell)), string.Empty),
            string.Empty,
            doing,
            cancellationToken).ConfigureAwait(false);

        if (!installed.Succeeded)
        {
            return Failed("it could not be installed there from its package", installed);
        }

        var started = await ask(new OwnBuildAsk(OwnBuildPlace.At(connection.Shell, coming, ToolPackage.ProgramOn(windows)), ["--version"], string.Empty), string.Empty, doing, cancellationToken).ConfigureAwait(false);

        if (!ToolTrial.Runs(started, build.Version))
        {
            return Failed($"it does not run there; {ToolTrial.Remedy}", started);
        }

        var named = await ScriptAsync(OwnBuildPlace.Naming(build, folder, coming, windows)).ConfigureAwait(false);

        if (!Says(named, OwnBuildPlace.There))
        {
            return Failed("it could not be put in its place there", named);
        }

        var cleared = await ScriptAsync(OwnBuildPlace.Clearing(by, used, windows)).ConfigureAwait(false);

        if (!cleared.Succeeded)
        {
            warn($"{connection.Host}: {HostProbes.Failure("builds of this machine's own no longer needed there could not all be taken away, and the next one handed to it tries again", cleared, connection)}");
        }

        return (null, $"handed {what} to '~/{string.Join('/', OwnBuildPlace.Directories)}/{folder}' there, the {ToolPackage.Id} installed there left as it is");

        Task<ProcessResult> ScriptAsync(OwnBuildAsk script) => ask(script, script.Input, doing, cancellationToken);

        (string?, string?) Failed(string why, ProcessResult result) => (HostProbes.Failure($"{what} was not handed to it: {why}", result, connection), null);
    }

    /// <summary>Whether a script ended well with <paramref name="word"/> as its last line.</summary>
    private static bool Says(ProcessResult result, string word)
        => result.Succeeded && LineSplitter.LinesOf(result.StandardOutput).Select(line => line.Trim()).LastOrDefault(line => line.Length > 0) == word;
}
