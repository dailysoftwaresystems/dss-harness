using System.Globalization;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace DssHarness.Core.Platform;

/// <summary>
/// A registry value as a program reading its text reads it (<see cref="Of"/>, <see cref="IHostPlatform.RegistryValue"/>) - or
/// one there may be that this account cannot read, with why (<see cref="Unreadable"/>): never taken for none. Made by those
/// two alone, so it never holds a text beside why it cannot be read.
/// </summary>
public sealed record WindowsRegistryValue
{
    private WindowsRegistryValue(string? text, string? unread)
    {
        Text = text;
        Unread = unread;
    }

    /// <summary>
    /// Its text: a string's as it is, an expandable string's with the variables it names expanded in this process's
    /// environment, which every child inherits, a 32-bit number's in its decimal digits; null for a value of any other kind,
    /// no text a reader can tell, and for one that cannot be read. A program reading it through the registry's ANSI functions
    /// holds it through the system's ANSI code page (<see cref="IHostPlatform.AnsiCodePage"/>).
    /// </summary>
    public string? Text { get; }

    /// <summary>
    /// Why the value, or its key, cannot be read - a key this account may not open, a name the registry refuses as a key's,
    /// one that fails as it is read (<see cref="RegistryKeys"/>) - its text none; null where it was read.
    /// </summary>
    public string? Unread { get; }

    /// <summary>A value that was read, its text <paramref name="text"/> (<see cref="Text"/>).</summary>
    /// <param name="text">Its text; null for a value of no text a reader can tell.</param>
    public static WindowsRegistryValue Of(string? text) => new(text, unread: null);

    /// <summary>A value there may be that cannot be read, for <paramref name="why"/>: no text, and never none.</summary>
    /// <param name="why">The system's words of why.</param>
    public static WindowsRegistryValue Unreadable(string why)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(why);

        return new(text: null, why);
    }
}

/// <summary>Where a registry key is read from (<see cref="IHostPlatform.RegistryValue"/>): a hive, and the view it is read in.</summary>
public enum RegistryRoot
{
    /// <summary><c>HKEY_CURRENT_USER</c>, in this process's view: the user's software keys are one in either.</summary>
    User,

    /// <summary><c>HKEY_LOCAL_MACHINE</c> in the view 64-bit programs read.</summary>
    Machine64,

    /// <summary><c>HKEY_LOCAL_MACHINE</c> in the view 32-bit programs read, which 64-bit Windows keeps apart.</summary>
    Machine32,
}

/// <summary>How 64-bit Windows keeps the machine's hive's two views apart: the one owner of where the 32-bit view's keys are.</summary>
public static class RegistryViews
{
    /// <summary>The key 64-bit Windows keeps the 32-bit view's software keys under, below <see cref="Software"/>.</summary>
    public const string ThirtyTwoBit = "WOW6432Node";

    /// <summary>The machine's software key, which 64-bit Windows keeps apart for the 32-bit view.</summary>
    public const string Software = "Software";

    /// <summary>
    /// Where 64-bit Windows keeps <paramref name="key"/> of the machine's hive in the view 32-bit programs read, as the
    /// 64-bit view shows it: a key below <see cref="Software"/>, whatever its case, below its <see cref="ThirtyTwoBit"/>; any
    /// other as it is, which both views share.
    /// </summary>
    /// <param name="key">The key below the hive, as each view reads it.</param>
    public static string ThirtyTwoBitKey(string key)
    {
        ArgumentNullException.ThrowIfNull(key);

        return key.Equals(Software, StringComparison.OrdinalIgnoreCase)
                || key.StartsWith(Software + @"\", StringComparison.OrdinalIgnoreCase)
            ? $@"{key[..Software.Length]}\{ThirtyTwoBit}{key[Software.Length..]}"
            : key;
    }
}

/// <summary>
/// Windows' registry, read for <see cref="HostPlatform.RegistryValue"/>: a value's text as its readers read it.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class WindowsRegistry
{
    /// <summary>
    /// The value <paramref name="name"/> of the key <paramref name="key"/> below <paramref name="root"/>, as a program
    /// reading its text reads it; null where the key or the value is not there; where it cannot be read, why
    /// (<see cref="WindowsRegistryValue.Unreadable"/>, said by <see cref="RegistryKeys"/>) - never none.
    /// </summary>
    /// <param name="root">The hive, and the view it is read in.</param>
    /// <param name="key">The key below the hive.</param>
    /// <param name="name">The value's name.</param>
    public static WindowsRegistryValue? Read(RegistryRoot root, string key, string name)
    {
        var (hive, view) = root switch
        {
            RegistryRoot.User => (RegistryHive.CurrentUser, RegistryView.Default),
            RegistryRoot.Machine64 => (RegistryHive.LocalMachine, RegistryView.Registry64),
            RegistryRoot.Machine32 => (RegistryHive.LocalMachine, RegistryView.Registry32),
            _ => throw new ArgumentOutOfRangeException(nameof(root)),
        };

        // Opened by the one owner of a key's opening (RegistryKeys), which says why one cannot be read - a key this account
        // may not open, one whose name the registry refuses, one that fails as it is read: so said, never taken for none,
        // as what cannot be read now may be read by a program later.
        var (read, why) = RegistryKeys.Read(hive, view, key, opened => opened.GetValue(name) is { } value
            ? WindowsRegistryValue.Of(opened.GetValueKind(name) switch
            {
                RegistryValueKind.String or RegistryValueKind.ExpandString => (string)value,
                RegistryValueKind.DWord => unchecked((uint)(int)value).ToString(CultureInfo.InvariantCulture),
                _ => null,
            })
            : null);

        return why is null ? read : WindowsRegistryValue.Unreadable(why);
    }
}
