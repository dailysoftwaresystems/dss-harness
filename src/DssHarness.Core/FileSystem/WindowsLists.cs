using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace DssHarness.Core.FileSystem;

/// <summary>
/// The access list Windows keeps on each entry, as far as it lets the programs of containers write it. Windows asks two things of such a
/// program: that its user may, and that the container may - by what the container was made with, or by the entry's own list, where
/// that names every container, or something a container is given.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class WindowsLists
{
    /// <summary>READ_CONTROL: to read an entry's list.</summary>
    internal const uint Reads = 0x00020000;

    /// <summary>READ_CONTROL and WRITE_DAC: to read an entry's list and to write it.</summary>
    internal const uint Access = Reads | 0x00040000;

    private const int Listed = 0x4;
    private const int Protected = unchecked((int)0x80000000);
    private const int InsufficientBuffer = 122;
    private const int InvalidFunction = 1;
    private const int NotSupported = 50;

    /// <summary>How the identifier of every container, of one, and of what a container may be given each begins.</summary>
    private static readonly string[] Containers = ["S-1-15-2-", "S-1-15-3-"];

    /// <summary>What writes: its data or its attributes, an entry in it, its removal, its list or its owner; and all of them at once.</summary>
    private const int Writes = 0x2 | 0x4 | 0x10 | 0x40 | 0x100 | 0x10000 | 0x40000 | 0x80000 | 0x02000000 | 0x10000000 | 0x40000000;

    /// <summary>
    /// Takes out of the list of what <paramref name="handle"/> holds every entry by which a container's programs may write it, whatever made it, and
    /// leaves each other one: the error Windows gave, or 0. One that was inherited would come again, so what is left inherits no
    /// more. Where there is no list at all, which lets everybody in and containers too, there is one after that lets everybody in and no container.
    /// </summary>
    /// <param name="handle">An entry opened with <see cref="Access"/>.</param>
    internal static int CloseToContainers(SafeFileHandle handle)
    {
        var (error, kept) = Kept(handle);

        if (kept is null || Closed(kept) is not { } closed)
        {
            return error;
        }

        var written = new byte[closed.BinaryLength];
        closed.GetBinaryForm(written, 0);

        return SetKernelObjectSecurity(handle, closed.ControlFlags.HasFlag(ControlFlags.DiscretionaryAclProtected) ? Listed | Protected : Listed, written)
            ? 0
            : Marshal.GetLastPInvokeError();
    }

    /// <summary>Whether the list of what <paramref name="handle"/>, opened with <see cref="Reads"/>, holds lets a container's programs write it, and the error Windows gave, or 0.</summary>
    internal static (int Error, bool Lets) LetsContainersWrite(SafeFileHandle handle) => Kept(handle) is var (error, kept) && kept is not null ? (error, Closed(kept) is not null) : (error, false);

    /// <summary>
    /// The list of what <paramref name="handle"/> holds, or the error Windows gave; neither on a file system that keeps none, as what WSL shares has, which lets nobody in by one.
    /// </summary>
    /// <param name="handle">The entry, opened to read its list.</param>
    /// <param name="read">Reads it into what it is given, and answers the error and how long it is; Windows where null.</param>
    internal static (int Error, RawSecurityDescriptor? Kept) Kept(SafeFileHandle handle, Func<byte[], (int Error, int Length)>? read = null)
    {
        var kept = new byte[1024];

        while (true)
        {
            var (error, length) = read is null ? Read(kept) : read(kept);

            switch (error)
            {
                case 0:
                    return (0, new RawSecurityDescriptor(kept, 0));
                case InsufficientBuffer:
                    kept = new byte[length];
                    break;
                case InvalidFunction or NotSupported:
                    return (0, null);
                default:
                    return (error, null);
            }
        }

        (int Error, int Length) Read(byte[] into)
            => GetKernelObjectSecurity(handle, Listed, into, into.Length, out var length) ? (0, length) : (Marshal.GetLastPInvokeError(), length);
    }

    /// <summary><paramref name="kept"/> with no entry by which a container's programs may write; null where it has none.</summary>
    internal static RawSecurityDescriptor? Closed(RawSecurityDescriptor kept)
    {
        if (kept.DiscretionaryAcl is not { } list)
        {
            // Everyone is no container: Windows lets one in by an entry that names containers alone.
            var everyone = new RawAcl(GenericAcl.AclRevision, 1);
            everyone.InsertAce(0, new CommonAce(AceFlags.None, AceQualifier.AccessAllowed, (int)FileSystemRights.FullControl, new SecurityIdentifier(WellKnownSidType.WorldSid, null), isCallback: false, opaque: null));

            return new RawSecurityDescriptor(ControlFlags.DiscretionaryAclPresent | ControlFlags.DiscretionaryAclProtected, null, null, null, everyone);
        }

        var left = new RawAcl(list.Revision, list.Count);
        var inherited = false;

        foreach (var entry in list)
        {
            if (LetsAContainerWrite(entry))
            {
                inherited |= entry.IsInherited;
            }
            else
            {
                left.InsertAce(left.Count, entry);
            }
        }

        if (left.Count == list.Count)
        {
            return null;
        }

        var flags = kept.ControlFlags & (ControlFlags.DiscretionaryAclAutoInherited | ControlFlags.DiscretionaryAclProtected);

        if (inherited)
        {
            flags |= ControlFlags.DiscretionaryAclProtected;

            foreach (var entry in left)
            {
                entry.AceFlags &= ~AceFlags.Inherited;
            }
        }

        return new RawSecurityDescriptor(ControlFlags.DiscretionaryAclPresent | flags, null, null, null, left);
    }

    private static bool LetsAContainerWrite(GenericAce entry)
        => entry is QualifiedAce { AceQualifier: AceQualifier.AccessAllowed } let
            && (let.AccessMask & Writes) != 0
            && let.SecurityIdentifier.Value is var whom
            && Containers.Any(each => whom.StartsWith(each, StringComparison.Ordinal));

    [DllImport("advapi32", SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetKernelObjectSecurity(SafeFileHandle handle, int wanted, [Out] byte[] descriptor, int length, out int needed);

    [DllImport("advapi32", SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetKernelObjectSecurity(SafeFileHandle handle, int given, byte[] descriptor);
}
