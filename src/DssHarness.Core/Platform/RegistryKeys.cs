using System.Runtime.Versioning;
using System.Security;
using DssHarness.Core.Results;
using Microsoft.Win32;

namespace DssHarness.Core.Platform;

/// <summary>
/// The one opening of a key of Windows' registry, under both of its readers - a value's text as a program reads it
/// (<see cref="WindowsRegistry"/>) and a value as the build tool's property function reads it
/// (<see cref="PlatformRegistry"/>): the hive in the view asked, the key below it read only, and the key handed to the
/// reader, which keeps only how it reads a value. Each failure the system gives is caught here once, said as why.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class RegistryKeys
{
    /// <summary>
    /// What <paramref name="read"/> makes of the key <paramref name="key"/> below <paramref name="hive"/> in
    /// <paramref name="view"/> - of the hive itself where <paramref name="key"/> is null - and why it cannot be read, null
    /// where it can: <paramref name="read"/> is not asked where the key is not there. One that cannot be read - a key this
    /// account may not open, a name the registry refuses as a key's (a part longer than it holds), one that fails as it is
    /// read - gives none, with the system's words of why.
    /// </summary>
    /// <typeparam name="T">What the reader makes of a key.</typeparam>
    /// <param name="hive">The hive.</param>
    /// <param name="view">The view it is opened in.</param>
    /// <param name="key">The key below the hive; null for the hive's own.</param>
    /// <param name="read">How a value of the key is read; null where it holds none.</param>
    public static (T? Read, string? Why) Read<T>(RegistryHive hive, RegistryView view, string? key, Func<RegistryKey, T?> read)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(read);

        try
        {
            using var based = RegistryKey.OpenBaseKey(hive, view);
            using var opened = key is null ? null : based.OpenSubKey(key, writable: false);

            return ((key is null ? based : opened) is { } at ? read(at) : null, null);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is SecurityException or ArgumentException)
        {
            return (null, ex.Message.TrimEnd('.'));
        }
    }
}
