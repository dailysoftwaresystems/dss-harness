using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DssHarness.Core.Processes;
using YamlDotNet.RepresentationModel;

namespace DssHarness.Tests;

/// <summary>
/// The caches of a test's own that the package managers and runners of a test of runners are given
/// (<see cref="ShardsEndToEndTests"/>), made anew for each test in a directory of its own, which is removed with it: what
/// a package manager writes into its cache as it reads it - pub marks each project it resolves, npm adds to its index -
/// and what a runner keeps between its runs - jest's transforms and maps - is written there, and never into the cache of
/// the machine's user, which they read the packages from. Each is made of what the project's lock names alone - the lock
/// committed with it, as a project's own is, which the manager installs it from and never changes - so what it costs grows
/// with the lock, never with the user's cache. A package is reached through a link into the user's cache, which neither
/// manager writes through - pub's each package directory by a directory link, as pub never writes into a package it holds;
/// npm's each content file by a file link (<see cref="TestLinks.FileLink"/>), as npm never writes over a content file it
/// holds - and what each rewrites as it reads is a copy of the user's: pub's hashes and lists of versions, npm's index.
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

    /// <summary>Pub's cache of the test's own (<see cref="Pub"/>).</summary>
    public string PubCache => Path.Combine(root, "pub");

    /// <summary>npm's cache of the test's own (<see cref="Npm"/>).</summary>
    public string NpmCache => Path.Combine(root, "npm");

    /// <summary>What Composer keeps for its user, of the test's own; the packages it reads from the user's cache, which it is told to write nothing to.</summary>
    public string ComposerHome => Path.Combine(root, "composer");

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
    /// Makes pub's cache of the test's own of <paramref name="user"/>'s, of what the project's lock
    /// (<paramref name="lockFile"/>, its <c>pubspec.lock</c>) names, and says it to the program that reads it: each hosted
    /// package it names that the user's holds a directory link to the user's (<see cref="TestLinks.DirectoryLink"/>), and its
    /// hash and the list of its versions a copy, which pub may write; nothing else, so what pub writes - of the projects it
    /// resolves, its notes, its temporary files - lands in the test's own, and what is made grows with the lock alone, never
    /// with the user's cache.
    /// </summary>
    /// <param name="user">The user's pub cache (<see cref="UserPub"/>).</param>
    /// <param name="lockFile">The project's lock, whole.</param>
    public IReadOnlyDictionary<string, string?> Pub(string user, string lockFile)
    {
        ArgumentNullException.ThrowIfNull(user);

        var own = Directory.CreateDirectory(PubCache).FullName;

        foreach (var (host, name, version) in PubLocked(lockFile))
        {
            var package = $"{name}-{version}";

            if (Directory.Exists(Path.Combine(user, Hosted, host, package)))
            {
                TestLinks.DirectoryLink(Path.Combine(Directory.CreateDirectory(Path.Combine(own, Hosted, host)).FullName, package), Path.Combine(user, Hosted, host, package));
            }

            Copied(Path.Combine(user, Hosted, host, ".cache", $"{name}-versions.json"), Path.Combine(own, Hosted, host, ".cache", $"{name}-versions.json"));
            Copied(Path.Combine(user, Hashes, host, $"{package}.sha256"), Path.Combine(own, Hashes, host, $"{package}.sha256"));
        }

        return new Dictionary<string, string?> { [PubVariable] = own };
    }

    /// <summary>
    /// Each package a <c>pubspec.lock</c> names that pub keeps in its cache - one of a host's, not of an SDK, a path or git -
    /// by the directory of its host there, its name and its version, as pub writes the lock: below <c>packages</c>, each
    /// package's <c>source</c>, <c>version</c> and, in its <c>description</c>, <c>name</c> and <c>url</c>.
    /// </summary>
    /// <param name="lockFile">The lock, whole.</param>
    /// <exception cref="InvalidOperationException">It names a host by an address pub names otherwise than by its name alone.</exception>
    public static IReadOnlyList<(string Host, string Name, string Version)> PubLocked(string lockFile)
    {
        var read = new YamlStream();

        using (var reader = File.OpenText(lockFile))
        {
            read.Load(reader);
        }

        var packages = (YamlMappingNode)((YamlMappingNode)read.Documents[0].RootNode)["packages"];

        return
        [
            .. packages.Children.Values.Cast<YamlMappingNode>()
                .Where(package => Of(package, "source") == "hosted")
                .Select(package => (Described: (YamlMappingNode)package["description"], Version: Of(package, "version")))
                .Select(package => (HostOf(Of(package.Described, "url")), Of(package.Described, "name"), package.Version)),
        ];

        static string Of(YamlMappingNode node, string key) => ((YamlScalarNode)node[key]).Value!;

        // pub keeps a host's packages in a directory named by its address; of an address of https alone, with no port or
        // path - every lock of these projects' names one - that is its name alone, as the user's cache holds pub.dev's.
        static string HostOf(string url)
            => new Uri(url) is { Scheme: "https", IsDefaultPort: true, AbsolutePath: "/", Query: "" } address
                ? address.Host
                : throw new InvalidOperationException($"'{url}' is an address of a host pub names its directory of otherwise than by its name, which no lock of these projects names.");
    }

    /// <summary>
    /// Makes npm's cache of the test's own of <paramref name="user"/>'s, where that is there, of what the project's lock
    /// (<paramref name="lockFile"/>, its <c>package-lock.json</c>) names, and says it to npm: of each package it names that
    /// npm fetches, the entry of npm's index its address is kept under - a copy, which npm may add to - and the content
    /// file each hash of its <c>integrity</c> names, a link to the user's (<see cref="TestLinks.FileLink"/>), where the
    /// user's holds them (<see cref="NpmIndexEntry"/>, <see cref="NpmContent"/>). Nothing else, so what npm writes lands in
    /// the test's own, and what is made grows with the lock alone, never with the user's cache.
    /// </summary>
    /// <param name="user">The user's npm cache (<see cref="NpmCacheAsync"/>); none where <see langword="null"/>.</param>
    /// <param name="lockFile">The project's lock, whole.</param>
    public IReadOnlyDictionary<string, string?> Npm(string? user, string lockFile)
    {
        var own = Directory.CreateDirectory(NpmCache).FullName;
        var fetched = user is null ? null : Path.Combine(user, Content);

        if (fetched is not null && Directory.Exists(fetched))
        {
            foreach (var (address, integrity) in NpmLocked(lockFile))
            {
                Copied(Path.Combine(fetched, NpmIndexEntry(address)), Path.Combine(own, Content, NpmIndexEntry(address)));

                foreach (var hash in integrity.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    var content = NpmContent(hash);

                    if (File.Exists(Path.Combine(fetched, content)))
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(own, Content, content))!);
                        TestLinks.FileLink(Path.Combine(own, Content, content), Path.Combine(fetched, content));
                    }
                }
            }
        }

        return new Dictionary<string, string?> { [CliRunner.NpmCacheVariable] = own };
    }

    /// <summary>
    /// Each package a <c>package-lock.json</c> names that npm fetches - below <c>packages</c>, each with a <c>resolved</c>
    /// address and an <c>integrity</c> -: its address and its integrity, once however many places the lock installs it in,
    /// as npm fetches and keeps it once. One of the project's own, or linked, is fetched from nowhere.
    /// </summary>
    /// <param name="lockFile">The lock, whole.</param>
    public static IReadOnlyList<(string Address, string Integrity)> NpmLocked(string lockFile)
    {
        using var read = JsonDocument.Parse(File.ReadAllText(lockFile));

        return
        [
            .. read.RootElement.GetProperty("packages").EnumerateObject()
                .Where(package => package.Value.TryGetProperty("resolved", out _) && package.Value.TryGetProperty("integrity", out _))
                .Select(package => (package.Value.GetProperty("resolved").GetString()!, package.Value.GetProperty("integrity").GetString()!))
                .Distinct(),
        ];
    }

    /// <summary>Each package a <c>composer.lock</c> names, by its name, with whether its archive is GitHub's of the commit it names.</summary>
    /// <param name="lockFile">The lock, whole.</param>
    public static IReadOnlyList<(string Name, bool OfGitHub)> ComposerLocked(string lockFile)
    {
        using var read = JsonDocument.Parse(File.ReadAllText(lockFile));

        return
        [
            .. new[] { "packages", "packages-dev" }
                .SelectMany(list => read.RootElement.GetProperty(list).EnumerateArray())
                .Select(package => (package.GetProperty("name").GetString()!, IsGitHubs(package))),
        ];

        static bool IsGitHubs(JsonElement package)
            => package.TryGetProperty("dist", out var dist) && dist.GetProperty("type").GetString() == "zip"
                && dist.GetProperty("reference").GetString() is { Length: 40 } commit && commit.All(char.IsAsciiHexDigitLower)
                && dist.GetProperty("url").GetString() is { } url && url.StartsWith("https://api.github.com/repos/", StringComparison.Ordinal) && url.EndsWith($"/zipball/{commit}", StringComparison.Ordinal);
    }

    /// <summary>
    /// Each package a project's lock names that is not one of a public registry's, by its key there: of a
    /// <c>package-lock.json</c>, every entry below <c>packages</c> but the project's own (the empty key) that has no
    /// <c>resolved</c> address of npm's registry, or no <c>integrity</c> - a git, a <c>file:</c>, a path or a linked
    /// dependency, which names a place of the machine the lock was made on, or another registry's; of a
    /// <c>pubspec.lock</c>, every package whose <c>source</c> is neither <c>hosted</c> at pub.dev nor an SDK's - a path or
    /// a git one, or another host's; of a <c>composer.lock</c>, every package whose archive is not GitHub's of the one commit the
    /// lock names, as Packagist gives it, which names no checksum of its own. Every entry is read, none left out before it is asked; none where every package is a
    /// public registry's.
    /// </summary>
    /// <param name="lockFile">The lock, whole: a <c>package-lock.json</c>, a <c>pubspec.lock</c> or a <c>composer.lock</c>.</param>
    public static IReadOnlyList<string> NotOfAPublicRegistry(string lockFile)
    {
        if (Path.GetFileName(lockFile) == "package-lock.json")
        {
            using var read = JsonDocument.Parse(File.ReadAllText(lockFile));

            return
            [
                .. read.RootElement.GetProperty("packages").EnumerateObject()
                    .Where(package => package.Name.Length > 0 && !OfNpmsRegistry(package.Value))
                    .Select(package => package.Name),
            ];
        }

        if (Path.GetFileName(lockFile) == "composer.lock")
        {
            return [.. ComposerLocked(lockFile).Where(package => !package.OfGitHub).Select(package => package.Name)];
        }

        var yaml = new YamlStream();

        using (var reader = File.OpenText(lockFile))
        {
            yaml.Load(reader);
        }

        return
        [
            .. ((YamlMappingNode)((YamlMappingNode)yaml.Documents[0].RootNode)["packages"]).Children
                .Where(package => !OfPubDev((YamlMappingNode)package.Value))
                .Select(package => ((YamlScalarNode)package.Key).Value!),
        ];

        static bool OfNpmsRegistry(JsonElement package)
            => package.TryGetProperty("resolved", out var resolved) && resolved.ValueKind == JsonValueKind.String
                && resolved.GetString()!.StartsWith("https://registry.npmjs.org/", StringComparison.Ordinal)
                && package.TryGetProperty("integrity", out var integrity) && integrity.ValueKind == JsonValueKind.String
                && integrity.GetString()!.StartsWith("sha", StringComparison.Ordinal) && integrity.GetString()!.Contains('-', StringComparison.Ordinal);

        static bool OfPubDev(YamlMappingNode package)
            => package.Children.TryGetValue(new YamlScalarNode("source"), out var source) && source is YamlScalarNode { Value: { } kind }
                && (kind == "sdk"
                    || (kind == "hosted"
                        && package.Children.TryGetValue(new YamlScalarNode("description"), out var described)
                        && described is YamlMappingNode description
                        && description.Children.TryGetValue(new YamlScalarNode("url"), out var url)
                        && url is YamlScalarNode { Value: "https://pub.dev" }));
    }

    /// <summary>
    /// Where npm's cache keeps, below its <c>_cacache</c>, its index's entry of what it fetched from <paramref name="address"/>:
    /// below <c>index-v5</c>, by the SHA-256 of <c>make-fetch-happen:request-cache:</c> and the address, in hexadecimal, in a
    /// directory of its first two characters and one of the next two (cacache's <c>bucketPath</c> and make-fetch-happen's
    /// <c>cacheKey</c>, read of npm 10.9.0's).
    /// </summary>
    /// <param name="address">What was fetched, as the lock names it.</param>
    public static string NpmIndexEntry(string address)
        => Segments("index-v5", Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("make-fetch-happen:request-cache:" + address))));

    /// <summary>
    /// Where npm's cache keeps, below its <c>_cacache</c>, the content <paramref name="hash"/> names - an algorithm, a dash
    /// and the hash in base 64 -: below <c>content-v2</c> and the algorithm, by the hash in hexadecimal, as its index is
    /// kept (cacache's <c>contentPath</c>, read of npm 10.9.0's, which pacote reads a package of a lock from by that hash
    /// alone).
    /// </summary>
    /// <param name="hash">One hash of an <c>integrity</c>.</param>
    public static string NpmContent(string hash)
    {
        ArgumentNullException.ThrowIfNull(hash);

        var dash = hash.IndexOf('-', StringComparison.Ordinal);

        return Segments(Path.Combine("content-v2", hash[..dash]), Convert.ToHexStringLower(Convert.FromBase64String(hash[(dash + 1)..])));
    }

    /// <summary><paramref name="hex"/> below <paramref name="under"/>, in a directory of its first two characters and one of the next two.</summary>
    private static string Segments(string under, string hex) => Path.Combine(under, hex[..2], hex[2..4], hex[4..]);

    /// <summary>Copies <paramref name="from"/>, where it is there, to <paramref name="to"/>.</summary>
    private static void Copied(string from, string to)
    {
        if (File.Exists(from))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(from, to);
        }
    }
}
