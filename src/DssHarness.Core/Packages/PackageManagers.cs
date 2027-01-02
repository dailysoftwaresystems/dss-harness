namespace DssHarness.Core.Packages;

/// <summary>
/// A package manager whose packages <c>prebuild</c> brings: its files, and its own official command that installs exactly what its
/// lock file says. No configuration line and no agent gives a word of that command.
/// </summary>
/// <param name="Name">Its name, which a <c>package.json</c>'s <c>packageManager</c> gives it too, and its directory under <c>.packages</c>.</param>
/// <param name="Program">The program that is started.</param>
/// <param name="Arguments">What it is started with.</param>
/// <param name="Page">The official page of that command.</param>
internal sealed record PackageManager(string Name, string Program, IReadOnlyList<string> Arguments, string Page)
{
    /// <summary>The files that are its lock, the one it reads first where several stand in one directory first.</summary>
    public IReadOnlyList<string> Locks { get; init; } = [];

    /// <summary>The command that writes its lock file and installs nothing.</summary>
    public string WritesLock { get; init; } = string.Empty;

    /// <summary>The files beside its lock that hold its settings, or code it runs.</summary>
    public IReadOnlyList<string> Settings { get; init; } = [];

    /// <summary>The directories beside its lock whose every file it may run or apply.</summary>
    public IReadOnlyList<string> SettingsBelow { get; init; } = [];

    /// <summary>The program it runs on, whose version what it installs depends on too; null where it is its own.</summary>
    public string? RunsOn { get; init; }

    /// <summary>How it is asked which version it is.</summary>
    public IReadOnlyList<string> VersionArguments { get; init; } = ["--version"];

    /// <summary>The command as it is typed.</summary>
    public string Command => string.Join(' ', [Program, .. Arguments]);
}

/// <summary>The package managers <c>prebuild</c> knows.</summary>
internal static class PackageManagers
{
    /// <summary>npm.</summary>
    public static PackageManager Npm { get; } = new("npm", "npm", ["ci"], "https://docs.npmjs.com/cli/commands/npm-ci")
    {
        Locks = ["npm-shrinkwrap.json", "package-lock.json"],
        WritesLock = "npm install --package-lock-only",
        Settings = [".npmrc"],
        RunsOn = "node",
    };

    /// <summary>pnpm. Copied, never linked: a link's file is the store's own, and a build that writes one would write the store.</summary>
    public static PackageManager Pnpm { get; } = new("pnpm", "pnpm", ["install", "--frozen-lockfile", "--package-import-method=copy"], "https://pnpm.io/cli/install")
    {
        Locks = ["pnpm-lock.yaml"],
        WritesLock = "pnpm install --lockfile-only",
        Settings = [".npmrc", "pnpm-workspace.yaml", ".pnpmfile.cjs", ".pnpmfile.mjs"],
        RunsOn = "node",
    };

    /// <summary>Yarn from version 2 on.</summary>
    public static PackageManager Yarn { get; } = new("yarn", "yarn", ["install", "--immutable"], "https://yarnpkg.com/cli/install")
    {
        Locks = ["yarn.lock"],
        WritesLock = "yarn install --mode=update-lockfile",
        Settings = [".yarnrc.yml"],
        SettingsBelow = [".yarn/patches/", ".yarn/plugins/", ".yarn/releases/"],
        RunsOn = "node",
    };

    /// <summary>.NET, whose projects the configuration names.</summary>
    public static PackageManager Dotnet { get; } = new("dotnet", "dotnet", ["restore"], "https://learn.microsoft.com/dotnet/core/tools/dotnet-restore")
    {
        VersionArguments = ["--list-sdks"],
    };

    /// <summary>The managers of <c>package.json</c>.</summary>
    public static IReadOnlyList<PackageManager> OfPackageJson { get; } = [Npm, Pnpm, Yarn];

    /// <summary>The lock files of managers <c>prebuild</c> does not know: a package one covers is that manager's, and nothing is said of it.</summary>
    public static IReadOnlyList<string> OthersLocks { get; } = ["bun.lock", "bun.lockb", "deno.lock"];

    /// <summary>
    /// What a manager is asked its version with. It is started outside every project, and each of these holds it to the copy this
    /// machine starts: none fetches, or runs, another one a project's files or an older start name.
    /// </summary>
    public static IReadOnlyDictionary<string, string?> AskedWith { get; } = new Dictionary<string, string?>(StringComparer.Ordinal)
    {
        ["COREPACK_ENABLE_NETWORK"] = "0",
        ["COREPACK_ENABLE_PROJECT_SPEC"] = "0",
        ["YARN_IGNORE_PATH"] = "1",
        ["npm_config_manage_package_manager_versions"] = "false",
        ["npm_config_update_notifier"] = "false",
    };
}
