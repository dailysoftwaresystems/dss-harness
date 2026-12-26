using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;

namespace DssHarness.Core.Platform;

/// <summary>Owner-only access and executability on Windows.</summary>
/// <remarks>
/// A file does not become private by being created: it inherits whatever its directory
/// grants, and a repository can sit on any volume with any permissions. Protecting a
/// file therefore disables inheritance and replaces the whole access list with a single
/// entry for the current user.
/// </remarks>
[SupportedOSPlatform("windows")]
public sealed class WindowsFilePermissions : IFilePermissions
{
    /// <summary>The right that lets an identity see a file's contents.</summary>
    private const FileSystemRights ReadRights = FileSystemRights.ReadData;

    /// <summary>The rights that let an identity change a file's contents.</summary>
    private const FileSystemRights WriteRights = FileSystemRights.WriteData | FileSystemRights.AppendData;

    public void ProtectSecret(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var file = new FileInfo(path);
        if (!file.Exists)
        {
            throw new FileNotFoundException("Cannot protect a file that does not exist.", path);
        }

        var security = new FileSecurity();

        // Inherited entries are discarded rather than copied in: copying them would keep
        // exactly the access this method exists to remove.
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(new FileSystemAccessRule(CurrentUser(), FileSystemRights.FullControl, AccessControlType.Allow));

        file.SetAccessControl(security);
    }

    public bool KeepsExecutable => false;

    public bool IsRecordedExecutable(string path) => false;

    public bool IsExecutable(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        // Windows has no execute bit. Whether a file runs is decided by its extension,
        // which the caller has already chosen - but for an entry that stands in for a program that is not there.
        return File.Exists(path) && !StandsIn(path);
    }

    /// <summary>The file of Windows' own the app execution aliases <c>python.exe</c> and <c>python3.exe</c> start where no Python is installed: it prints that none is, or opens the Store.</summary>
    private const string PythonRedirector = "AppInstallerPythonRedirector.exe";

    /// <summary>
    /// Told by what the alias starts, never by where it stands: Python's own from the Store, and its install manager's, are aliases in the same folder. An alias that cannot be read is not taken for one:
    /// its start then says what is wrong. Only an entry of Python's name is looked into.
    /// </summary>
    /// <inheritdoc/>
    public bool StandsIn(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        if (!IFilePermissions.MayStandIn(path))
        {
            return false;
        }

        try
        {
            return WindowsLinks.AliasTargetOf(Path.GetFullPath(path)) is { } starts && Path.GetFileName(starts).Equals(PythonRedirector, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return false;
        }
    }

    public void SetExecutable(string path, bool executable)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        // Nothing to set: Windows keeps no such bit with a file, and none is read or compared there either.
    }

    public void SetReadOnly(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
    }

    public void CopyMode(string from, string to)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(from);
        ArgumentException.ThrowIfNullOrWhiteSpace(to);

        // Nothing to copy: a file written in place of another takes its directory's access, as the one it replaces did.
    }

    public bool IsPrivate(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return File.Exists(path) && !GrantsOthers(path, ReadRights);
    }

    public bool IsWritableByOthers(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return File.Exists(path) && GrantsOthers(path, WriteRights);
    }

    /// <summary>
    /// Whether any access rule, explicit or inherited, allows <paramref name="rights"/> to someone
    /// other than the current user, SYSTEM or the Administrators group: the identities OpenSSH for
    /// Windows itself accepts on a private key.
    /// </summary>
    private static bool GrantsOthers(string path, FileSystemRights rights)
    {
        var accepted = new HashSet<SecurityIdentifier>
        {
            CurrentUser(),
            new(WellKnownSidType.LocalSystemSid, null),
            new(WellKnownSidType.BuiltinAdministratorsSid, null),
        };

        var rules = new FileInfo(path)
            .GetAccessControl()
            .GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier));

        foreach (FileSystemAccessRule rule in rules)
        {
            if (rule.AccessControlType == AccessControlType.Allow
                && (rule.FileSystemRights & rights) != 0
                && rule.IdentityReference is SecurityIdentifier grantee
                && !accepted.Contains(grantee))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The current user's security identifier, which outlives the identity it was read from.</summary>
    private static SecurityIdentifier CurrentUser()
    {
        using var identity = WindowsIdentity.GetCurrent();

        return identity.User
            ?? throw new InvalidOperationException("The current Windows identity has no security identifier.");
    }
}
