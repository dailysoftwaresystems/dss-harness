using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>
/// The caches of a test's own that the package managers and runners of a test of runners are given
/// (<see cref="ShardsEndToEndTests"/>), made anew for each test in a directory of its own, which is removed with it: what
/// a package manager writes into its cache as it reads it - pub marks each project it resolves, npm adds to its index -
/// and what a runner keeps between its runs - jest's transforms and maps - is written there, and never into the cache of
/// the machine's user, which they read the packages from. A package is reached through a link into the user's cache, which
/// neither manager writes through - pub's each package directory by a directory link, as pub never writes into a package
/// it holds; npm's each content file by a file link (<see cref="TestLinks.FileLink"/>), as npm never writes over a content
/// file it holds - and what each rewrites as it reads is a copy of the user's: pub's hashes and lists of versions, npm's
/// index.
/// </summary>
/// <param name="root">The directory of the test's own the caches are made in.</param>
internal sealed class ToolCaches(string root)
{
    /// <summary>The variable dart and flutter read pub's cache from, over any of their own.</summary>
    public const string PubVariable = "PUB_CACHE";

    /// <summary>The directory of pub's cache that holds each host's packages, a directory of each host's.</summary>
    private const string Hosted = "hosted";

    /// <summary>The directory of pub's cache that holds the hash of each package it fetched, by host.</summary>
    private const string Hashes = "hosted-hashes";

    /// <summary>The directory of npm's cache that holds what it fetched: its index, and its content by its hash.</summary>
    private const string Content = "_cacache";

    /// <summary>A walk of a directory of the user's: every file below it, through no link, and none it cannot read.</summary>
    private static readonly EnumerationOptions Walk = new()
    {
        RecurseSubdirectories = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
        IgnoreInaccessible = true,
    };

    /// <summary>Pub's cache of the test's own (<see cref="Pub"/>).</summary>
    public string PubCache => Path.Combine(root, "pub");

    /// <summary>npm's cache of the test's own (<see cref="Npm"/>).</summary>
    public string NpmCache => Path.Combine(root, "npm");

    /// <summary>jest's cache of the test's own: its transforms and its maps, which it keeps between its runs.</summary>
    public string Jest => Path.Combine(root, "jest");

    /// <summary>
    /// The variable Playwright's test runner reads the directory of its transform cache from: each test file it compiles,
    /// kept between its runs, which it otherwise keeps in the machine's temporary directory (its <c>compilationCache</c>,
    /// read of 1.56.0's).
    /// </summary>
    public const string PlaywrightVariable = "PWTEST_CACHE_DIR";

    /// <summary>Playwright's transform cache of the test's own (<see cref="PlaywrightVariable"/>).</summary>
    public string Playwright => Path.Combine(root, "playwright");

    /// <summary>
    /// The pub cache <paramref name="program"/> reads where nothing names it one: the one this process's
    /// <see cref="PubVariable"/> names; else, for a program of a Flutter installation - flutter, or the dart beside it -
    /// Flutter's own, where it has one, which its scripts name to every program they start (its <c>shared</c> script,
    /// read); else pub's own default (its <c>SystemCache.defaultDir</c>, read).
    /// </summary>
    /// <param name="program">dart or flutter, whole, as it was found.</param>
    public static string UserPub(string program)
    {
        ArgumentNullException.ThrowIfNull(program);

        if (Environment.GetEnvironmentVariable(PubVariable) is { Length: > 0 } named)
        {
            return named;
        }

        var found = new FileInfo(program).ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? Path.GetFullPath(program);

        if (Path.GetDirectoryName(Path.GetDirectoryName(found)) is { } installation && Directory.Exists(Path.Combine(installation, ".pub-cache")))
        {
            return Path.Combine(installation, ".pub-cache");
        }

        return OperatingSystem.IsWindows()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pub", "Cache")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".pub-cache");
    }

    /// <summary>
    /// The npm cache npm reads, started with <paramref name="environment"/> over this process's, as npm itself says it - its
    /// variables and its configuration files read - told to write no log of it and to look for no newer npm; null where it
    /// could not say. With none, the machine user's; with the test's own (<see cref="Npm"/>), the one it is told. It is given
    /// no time to say it in: a slow npm is waited for, as the run of the tests is.
    /// </summary>
    /// <param name="runner">What starts npm.</param>
    /// <param name="npm">npm, whole, as it was found.</param>
    /// <param name="start">Where it is started.</param>
    /// <param name="environment">What it is started with over this process's environment; none for the user's.</param>
    public static async Task<string?> NpmCacheAsync(IProcessRunner runner, string npm, string start, IReadOnlyDictionary<string, string?>? environment = null)
    {
        ArgumentNullException.ThrowIfNull(runner);

        var said = await runner.RunAsync(
            new ProcessRequest
            {
                FileName = npm,
                Arguments = ["config", "get", "cache", "--no-update-notifier", "--logs-max=0"],
                WorkingDirectory = start,
                Environment = environment ?? new Dictionary<string, string?>(),
            },
            TestContext.Current.CancellationToken);

        return said.ExitCode == 0 && said.StandardOutput.Trim() is { Length: > 0 } cache && Path.IsPathFullyQualified(cache) ? cache : null;
    }

    /// <summary>
    /// Makes pub's cache of the test's own of <paramref name="user"/>'s, where that is there, and says it to the program that
    /// reads it: each package of each host the user's holds a directory link to the user's (<see cref="TestLinks.DirectoryLink"/>);
    /// a directory of a host's that starts with a dot - the lists of each package's versions - and the hashes of the packages
    /// a copy, which pub may write; nothing else, so what pub writes of the projects it resolves, its notes and its
    /// temporary files land in the test's own.
    /// </summary>
    /// <param name="user">The user's pub cache (<see cref="UserPub"/>).</param>
    public IReadOnlyDictionary<string, string?> Pub(string user)
    {
        ArgumentNullException.ThrowIfNull(user);

        var own = Directory.CreateDirectory(PubCache).FullName;
        var hosted = Path.Combine(user, Hosted);

        if (Directory.Exists(hosted))
        {
            foreach (var host in Directory.EnumerateDirectories(hosted))
            {
                var mine = Directory.CreateDirectory(Path.Combine(own, Hosted, Path.GetFileName(host))).FullName;

                foreach (var package in Directory.EnumerateDirectories(host))
                {
                    var name = Path.GetFileName(package);

                    if (name.StartsWith('.'))
                    {
                        Copied(package, Path.Combine(mine, name));
                    }
                    else
                    {
                        TestLinks.DirectoryLink(Path.Combine(mine, name), package);
                    }
                }
            }
        }

        Copied(Path.Combine(user, Hashes), Path.Combine(own, Hashes));

        return new Dictionary<string, string?> { [PubVariable] = own };
    }

    /// <summary>
    /// Makes npm's cache of the test's own of <paramref name="user"/>'s, where that is there, and says it to npm: each content
    /// file the user's holds a link to the user's (<see cref="TestLinks.FileLink"/>), its index a copy, which npm adds to as
    /// it reads; nothing else, so what npm writes - a content file new to it, its temporary files - lands in the test's own.
    /// </summary>
    /// <param name="user">The user's npm cache (<see cref="NpmCacheAsync"/>); none where <see langword="null"/>.</param>
    public IReadOnlyDictionary<string, string?> Npm(string? user)
    {
        var own = Directory.CreateDirectory(NpmCache).FullName;
        var fetched = user is null ? null : Path.Combine(user, Content);

        if (fetched is not null && Directory.Exists(fetched))
        {
            Copied(Path.Combine(fetched, "index-v5"), Path.Combine(own, Content, "index-v5"));

            var content = Path.Combine(fetched, "content-v2");

            foreach (var file in Directory.Exists(content) ? Directory.EnumerateFiles(content, "*", Walk) : [])
            {
                var mine = Path.Combine(own, Content, Path.GetRelativePath(fetched, file));

                Directory.CreateDirectory(Path.GetDirectoryName(mine)!);
                TestLinks.FileLink(mine, file);
            }
        }

        return new Dictionary<string, string?> { [CliRunner.NpmCacheVariable] = own };
    }

    /// <summary>Copies every file below <paramref name="from"/>, where it is there, to the same place below <paramref name="to"/>.</summary>
    private static void Copied(string from, string to)
    {
        foreach (var file in Directory.Exists(from) ? Directory.EnumerateFiles(from, "*", Walk) : [])
        {
            var mine = Path.Combine(to, Path.GetRelativePath(from, file));

            Directory.CreateDirectory(Path.GetDirectoryName(mine)!);
            File.Copy(file, mine);
        }
    }
}
