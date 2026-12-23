using System.Globalization;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Secrets;

/// <summary>
/// Reads the connection data of one host from its own directory under <c>.harness-config</c>, and
/// refuses before anything connects when that directory is not safe to use.
/// </summary>
/// <remarks>
/// The permissions are checked here rather than left to ssh because what ssh says about either file
/// points nowhere near it: a key other users can read it silently ignores, and a file other users can
/// change it reads anyway. Both are refused with the command that fixes them.
/// </remarks>
public interface IHostSecretsStore
{
    /// <summary>Reads the ssh item <paramref name="name"/>, or says why it cannot be used.</summary>
    /// <param name="layout">Where the repository's harness state lives.</param>
    /// <param name="name">The item's name, as <c>sshItems</c> declares it.</param>
    SecretsRead<SshItem> ReadSshItem(HarnessLayout layout, string name);

    /// <summary>Reads the WSL item <paramref name="name"/>, or says why it cannot be used.</summary>
    /// <param name="layout">Where the repository's harness state lives.</param>
    /// <param name="name">The item's name, as <c>wslDistros</c> declares it.</param>
    SecretsRead<WslItem> ReadWslItem(HarnessLayout layout, string name);

    /// <summary>The command that makes <paramref name="path"/> readable and writable by its owner alone.</summary>
    string HowToProtect(string path);

    /// <summary>
    /// What <paramref name="host"/>'s item on this machine declares that is no credential - where it keeps its copy of the
    /// main checkout, and a WSL item's distribution - read as the item is read to connect, so an item that cannot be used
    /// says why; or nothing, where this machine holds no item for it.
    /// </summary>
    /// <param name="layout">Where the repository's harness state lives.</param>
    /// <param name="host">A WSL distribution or an ssh host; this machine holds no item, and has none.</param>
    ItemFacts ReadFacts(HarnessLayout layout, Hosts.HostId host);
}

/// <inheritdoc cref="IHostSecretsStore"/>
public sealed class HostSecretsStore(IFileSystem fileSystem, IFilePermissions filePermissions, IHostPlatform platform)
    : IHostSecretsStore
{
    /// <summary>The key naming the machine an ssh item reaches.</summary>
    public const string AddressKey = "ADDRESS";

    /// <summary>The key naming the user ssh logs in as.</summary>
    public const string UserKey = "USER";

    /// <summary>The key naming the port ssh connects to; left out, it is <see cref="SshItem.DefaultPort"/>.</summary>
    public const string PortKey = "PORT";

    /// <summary>The key naming the distribution a WSL item reaches.</summary>
    public const string DistributionKey = "DISTRO";

    /// <summary>
    /// The key holding the superuser credential a privileged install needs. Optional: a host whose
    /// superuser needs no password declares none, and one that does is refused by name rather than
    /// attempted with an empty password, which locks an account that counts failures.
    /// </summary>
    public const string SuperuserKey = "SUDO_PASSWORD";

    /// <summary>
    /// The key naming where the host keeps its copy of the main checkout for whoever's machine holds the item, over the
    /// <c>repositoryPath</c> config.json declares for it, which stays the default a fresh clone uses. Optional, and held to
    /// the rule that path is (<see cref="Configuration.RepositoryPaths"/>).
    /// </summary>
    public const string RepositoryPathKey = "REPOSITORY_PATH";

    /// <summary>The keys an ssh item's <c>.env</c> declares.</summary>
    private static readonly ItemKey[] SshKeys =
    [
        new(AddressKey, "the machine's address"),
        new(UserKey, "the user ssh logs in as"),
        new(PortKey, "the port ssh connects to", SshItem.DefaultPort.ToString(CultureInfo.InvariantCulture)),
        new(SuperuserKey, "the superuser credential a privileged install needs", Secret: true, Optional: true),
        new(RepositoryPathKey, "where this host keeps its copy of the main checkout, over config.json's repositoryPath", Optional: true),
    ];

    /// <summary>The keys a WSL item's <c>.env</c> declares.</summary>
    private static readonly ItemKey[] WslKeys =
    [
        new(DistributionKey, "the distribution, spelt as WSL lists it"),
        new(SuperuserKey, "the superuser credential a privileged install needs", Secret: true, Optional: true),
        new(RepositoryPathKey, "where this distribution keeps its copy of the main checkout, over config.json's repositoryPath", Optional: true),
    ];

    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly IFilePermissions _filePermissions = filePermissions;
    private readonly IHostPlatform _platform = platform;

    /// <summary>The rules an item's environment file is held to, in one place.</summary>
    private readonly ItemEnvironment _environment = new(fileSystem, filePermissions);

    public SecretsRead<SshItem> ReadSshItem(HarnessLayout layout, string name)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var directory = layout.SshItemDirectory(name);
        var keyFile = Path.Combine(directory, HarnessLayout.ItemKeyFileName);
        var knownHostsFile = Path.Combine(directory, HarnessLayout.ItemKnownHostsFileName);

        try
        {
            var (values, problem) = ReadEnvironment(layout, directory, SshKeys);

            if (values is null)
            {
                return new SecretsRead<SshItem>(null, problem);
            }

            if (Absent(layout, keyFile, "it holds the private key ssh offers this host") is { } noKey)
            {
                return new SecretsRead<SshItem>(null, noKey);
            }

            if (Absent(layout, knownHostsFile, "it holds the host keys ssh may accept for this host") is { } noHostKeys)
            {
                return new SecretsRead<SshItem>(null, noHostKeys);
            }

            // A key other users can read, ssh ignores, with a warning that says nothing about what that
            // does to the connection.
            if (!_filePermissions.IsPrivate(keyFile))
            {
                return new SecretsRead<SshItem>(
                    null,
                    $"other users can read '{Show(layout, keyFile)}', so ssh ignores it; {HowToProtect(keyFile)}");
            }

            // Whoever can change the known hosts can add a key and have another machine answer as this one.
            if (_filePermissions.IsWritableByOthers(knownHostsFile))
            {
                return new SecretsRead<SshItem>(
                    null,
                    $"other users can change '{Show(layout, knownHostsFile)}', and whoever can change it can have "
                    + $"another machine answer as this host; {HowToProtect(knownHostsFile)}");
            }

            var declaredPort = values[PortKey];

            if (!int.TryParse(declaredPort, NumberStyles.None, CultureInfo.InvariantCulture, out var port)
                || port is < 1 or > 65535)
            {
                return new SecretsRead<SshItem>(
                    null,
                    $"'{PortKey}' in '{Show(layout, EnvironmentFile(directory))}' is '{declaredPort}', which is not a "
                    + $"port number; give it a number from 1 to 65535, or leave it out for {SshItem.DefaultPort}");
            }

            // Handed to ssh as a word of its own, and by ssh to whatever its configuration runs with them - a ProxyCommand
            // given %h or %r - where one that starts with '-' is read as an option: no address or user name starts with one.
            foreach (var key in new[] { AddressKey, UserKey })
            {
                if (values[key].StartsWith('-'))
                {
                    return new SecretsRead<SshItem>(
                        null,
                        $"'{key}' in '{Show(layout, EnvironmentFile(directory))}' starts with '-', which ssh, or a command its "
                        + "configuration runs with it, would read as an option of its own: no address or user name starts with one");
                }
            }

            // An ssh host may run Windows, so a drive or a share names its copy too, as in config.json.
            if (RepositoryPathProblem(layout, directory, values, allowWindowsPaths: true) is { } badPath)
            {
                return new SecretsRead<SshItem>(null, badPath);
            }

            return new SecretsRead<SshItem>(
                new SshItem
                {
                    Name = name,
                    Address = values[AddressKey],
                    User = values[UserKey],
                    Port = port,
                    KeyFile = keyFile,
                    KnownHostsFile = knownHostsFile,
                    Superuser = Credential(values),
                    RepositoryPath = RepositoryPath(values),
                },
                string.Empty);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // This host's problem, not every host's: a file this user cannot read, or whose permissions
            // cannot be read, stops only the hosts that depend on it.
            return new SecretsRead<SshItem>(null, $"'{Show(layout, directory)}' could not be read: {ex.Message}");
        }
    }

    public SecretsRead<WslItem> ReadWslItem(HarnessLayout layout, string name)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var directory = layout.WslDistroDirectory(name);

        try
        {
            var (values, problem) = ReadEnvironment(layout, directory, WslKeys);

            if (values is null)
            {
                return new SecretsRead<WslItem>(null, problem);
            }

            return RepositoryPathProblem(layout, directory, values, allowWindowsPaths: false) is { } badPath
                ? new SecretsRead<WslItem>(null, badPath)
                : new SecretsRead<WslItem>(
                    new WslItem { Name = name, Distribution = values[DistributionKey], Superuser = Credential(values), RepositoryPath = RepositoryPath(values) },
                    string.Empty);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return new SecretsRead<WslItem>(null, $"'{Show(layout, directory)}' could not be read: {ex.Message}");
        }
    }

    public string HowToProtect(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        return ItemEnvironment.HowToProtect(_platform, path);
    }

    /// <summary>
    /// Reads an item's <c>.env</c> into its declared keys, filling in the default of every key that has
    /// one, or names the one thing to fix: the directory, the file, its permissions, or the key that is
    /// absent or blank.
    /// </summary>
    private (Dictionary<string, string>? Values, string Problem) ReadEnvironment(
        HarnessLayout layout,
        string directory,
        IReadOnlyList<ItemKey> expected)
    {
        var file = EnvironmentFile(directory);
        var required = ReportText.Listed(expected.Where(key => key.Required).Select(key => key.Name), "and");

        if (!_fileSystem.IsDirectory(directory, out var unlooked))
        {
            if (LookedFiles.MayBeThere(unlooked))
            {
                return (null, Unlooked(layout, directory, unlooked));
            }

            // In a copy on a host it is absent by design, not left undone: connection data is gitignored and
            // never transferred, so that a host holds no key of its own. Telling the reader to create it there
            // would have the host reach a machine over ssh - itself, where it is the host the leg names. So
            // the fact is said alone, and the connector says why, as it does for every kind of host a copy
            // cannot reach (HostConnector.SyncedCopyNotice).
            return _fileSystem.FileExists(layout.SyncedCopyMarkerFile)
                ? (null, $"'{Show(layout, directory)}' does not exist")
                : (null, $"'{Show(layout, directory)}' does not exist; create it, with a "
                    + $"'{HarnessLayout.ItemEnvFileName}' declaring {required}");
        }

        if (Absent(layout, file, $"it declares {required}") is { } noFile)
        {
            return (null, noFile);
        }

        return _environment.Read(
            file,
            Show(layout, file),
            HowToProtect(file),
            "and whoever can change it can point this host at another machine",
            "this host's",
            expected);
    }

    /// <summary>Why the file at <paramref name="path"/> is none to read - not there, or not to be looked at, which is never said as not there; null where it is there.</summary>
    private string? Absent(HarnessLayout layout, string path, string purpose)
        => _fileSystem.IsFile(path, out var unlooked) ? null
            : !LookedFiles.MayBeThere(unlooked) ? $"'{Show(layout, path)}' does not exist; {purpose}"
            : $"{Unlooked(layout, path, unlooked)}; {purpose}";

    /// <summary>That what is at <paramref name="path"/> could not be looked at, and why.</summary>
    private static string Unlooked(HarnessLayout layout, string path, Exception unlooked)
        => $"'{Show(layout, path)}' could not be looked at: {unlooked.Message.TrimEnd('.')}";

    private static HostCredential? Credential(IReadOnlyDictionary<string, string> values)
        => values.TryGetValue(SuperuserKey, out var value) && value.Length > 0 ? new HostCredential(value) : null;

    /// <summary>The repository path the item sets, or <see langword="null"/> where it leaves the key out or blank.</summary>
    private static string? RepositoryPath(IReadOnlyDictionary<string, string> values)
        => values.TryGetValue(RepositoryPathKey, out var value) && value.Length > 0 ? value : null;

    /// <summary>
    /// Why the repository path the item sets cannot be where its host keeps a copy, by the rule config.json's is held to,
    /// naming the file to fix; <see langword="null"/> where it sets none, or a good one.
    /// </summary>
    private static string? RepositoryPathProblem(HarnessLayout layout, string directory, IReadOnlyDictionary<string, string> values, bool allowWindowsPaths)
        => RepositoryPath(values) is { } path && Configuration.RepositoryPaths.Problem(path, allowWindowsPaths) is { } problem
            ? $"{RepositoryPathKey} '{path}' in '{Show(layout, EnvironmentFile(directory))}' {problem}"
            : null;

    /// <inheritdoc/>
    public ItemFacts ReadFacts(HarnessLayout layout, Hosts.HostId host)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(host);

        if (host.Kind == Hosts.HostKind.Local)
        {
            return new ItemFacts();
        }

        var file = EnvironmentFile(host.Kind == Hosts.HostKind.Wsl ? layout.WslDistroDirectory(host.Name) : layout.SshItemDirectory(host.Name));
        var shown = Show(layout, file);

        // An item this machine does not hold declares nothing here, and its host's copies are where config.json says: a
        // host's own copy of the tree holds none, by design, and a host never reached from here has none to read.
        if (!_fileSystem.IsFileOrUnlooked(file))
        {
            return new ItemFacts { File = shown };
        }

        if (host.Kind == Hosts.HostKind.Wsl)
        {
            var wsl = ReadWslItem(layout, host.Name);

            return wsl.Item is { } item
                ? new ItemFacts { File = shown, Present = true, RepositoryPath = item.RepositoryPath, Distribution = item.Distribution }
                : new ItemFacts { File = shown, Present = true, Problem = wsl.Problem };
        }

        var ssh = ReadSshItem(layout, host.Name);

        return ssh.Item is { } read
            ? new ItemFacts { File = shown, Present = true, RepositoryPath = read.RepositoryPath }
            : new ItemFacts { File = shown, Present = true, Problem = ssh.Problem };
    }

    private static string EnvironmentFile(string directory) => Path.Combine(directory, HarnessLayout.ItemEnvFileName);

    /// <summary>A path as this repository spells it, which is where the reader has to go to fix it.</summary>
    private static string Show(HarnessLayout layout, string path)
        => PathContainment.Forward(Path.GetRelativePath(layout.MainCheckoutRoot, path));
}
