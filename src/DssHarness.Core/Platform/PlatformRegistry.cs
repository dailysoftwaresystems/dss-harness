using System.Collections;
using System.Globalization;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace DssHarness.Core.Platform;

/// <summary>
/// The registry as the build tool reads it in a property function: a value by its key and its name, in each view asked in
/// order, the first that holds it. None but on Windows, where the build tool reads none either.
/// </summary>
public static class PlatformRegistry
{
    // The default view's name, spelt as text: a member of the registry's view type is Windows' own, and the analysis of
    // every other system refuses one named even where it is never reached.
    private const string DefaultView = "Default";

    /// <summary>
    /// What a registry read finds as it stands (<see cref="RegistryRead"/>): the value there, as text - a list of texts or of
    /// bytes each item after a <c>;</c>, as the build tool writes one; none where no value is there, and off Windows; or why it
    /// cannot be read - a hive or a view the registry does not hold, a key it may not open or whose name it refuses
    /// (<see cref="RegistryKeys"/>) - where the build tool's evaluation fails, never a value, nor none.
    /// </summary>
    /// <param name="views">The views to look in, in order, each by its name (<c>Registry32</c>, <c>Registry64</c>, <c>Default</c>, alone or after <c>RegistryView.</c>), <c>,</c> between two; none for the default.</param>
    /// <param name="key">The key, from its hive (<c>HKEY_LOCAL_MACHINE\...</c>).</param>
    /// <param name="name">The value's name; empty for the key's default one.</param>
    public static RegistryRead Value(string views, string key, string name)
    {
        ArgumentNullException.ThrowIfNull(views);
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(name);

        if (!OperatingSystem.IsWindows())
        {
            return RegistryRead.Absent;
        }

        var split = key.IndexOf('\\', StringComparison.Ordinal);
        var named = split < 0 ? key : key[..split];
        var hive = named.ToUpperInvariant() switch
        {
            "HKEY_LOCAL_MACHINE" => RegistryHive.LocalMachine,
            "HKEY_CURRENT_USER" => RegistryHive.CurrentUser,
            "HKEY_CLASSES_ROOT" => RegistryHive.ClassesRoot,
            "HKEY_USERS" => RegistryHive.Users,
            "HKEY_PERFORMANCE_DATA" => RegistryHive.PerformanceData,
            "HKEY_CURRENT_CONFIG" => RegistryHive.CurrentConfig,
            _ => (RegistryHive?)null,
        };

        if (hive is null)
        {
            return RegistryRead.Unreadable($"'{named}' is no hive of the registry");
        }

        foreach (var view in views.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).DefaultIfEmpty(DefaultView))
        {
            // A view by its own name or after its type's, its case ignored, as the build tool reads one.
            var bare = view.Replace(typeof(RegistryView).FullName + ".", string.Empty, StringComparison.Ordinal).Replace(nameof(RegistryView) + ".", string.Empty, StringComparison.Ordinal);

            if (!Enum.TryParse<RegistryView>(bare, ignoreCase: true, out var asked) || !Enum.IsDefined(asked))
            {
                return RegistryRead.Unreadable($"'{view}' is no view of the registry");
            }

            // Opened by the one owner of a key's opening, which says why one cannot be read - a name the registry refuses as
            // a key's among them, where the build tool's evaluation fails too.
            var (found, why) = Read(hive.Value, asked, split < 0 ? null : key[(split + 1)..], name);

            if (why is not null)
            {
                return RegistryRead.Unreadable(why);
            }

            if (found is not null)
            {
                return RegistryRead.Of(found);
            }
        }

        return RegistryRead.Absent;
    }

    /// <summary>
    /// All a key of the registry holds, down to its last key below, of the machine's hive and the user's in both views: each value by its
    /// place, its name and its text, in order. <see langword="null"/> where any of it cannot be read; nothing where there is no registry.
    /// </summary>
    /// <param name="key">The key below each hive.</param>
    public static IReadOnlyList<(string Place, string Name, string Text)>? Below(string key)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);

        var held = new List<(string Place, string Name, string Text)>();

        if (!OperatingSystem.IsWindows())
        {
            return held;
        }

        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
        {
            foreach (var view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
            {
                var keys = new Stack<string>([key]);

                while (keys.TryPop(out var at))
                {
                    var (read, why) = RegistryKeys.Read(hive, view, at, Holding);

                    if (why is not null)
                    {
                        return null;
                    }

                    if (read is null)
                    {
                        continue;
                    }

                    foreach (var (name, text) in read.Values)
                    {
                        held.Add(($"{hive}\\{view}\\{at}", name, text));
                    }

                    foreach (var below in read.Below)
                    {
                        keys.Push($"{at}\\{below}");
                    }
                }
            }
        }

        held.Sort((one, other) => (one.Place, one.Name).CompareTo((other.Place, other.Name)));
        return held;
    }

    /// <summary>What one key holds: the names of the keys below it, and each value's name and text.</summary>
    private sealed record KeyHolds(IReadOnlyList<string> Below, IReadOnlyList<(string Name, string Text)> Values);

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static KeyHolds Holding(RegistryKey opened)
    {
        var values = new List<(string Name, string Text)>();

        foreach (var name in opened.GetValueNames())
        {
            values.Add((name, opened.GetValue(name) is { } value ? Text(value) : string.Empty));
        }

        return new(opened.GetSubKeyNames(), values);
    }

    /// <summary>
    /// The value <paramref name="name"/> of <paramref name="key"/> below <paramref name="hive"/> in <paramref name="view"/>,
    /// as text (<see cref="Text"/>) - null where it is not there - or why it cannot be read (<see cref="RegistryKeys"/>).
    /// </summary>
    [SupportedOSPlatform("windows")]
    private static (string? Value, string? Why) Read(RegistryHive hive, RegistryView view, string? key, string name)
        => RegistryKeys.Read(hive, view, key, opened => opened.GetValue(name) is { } value ? Text(value) : null);

    /// <summary>A value of the registry as text: a list's items, each as text, after a <c>;</c> each but the first; any other as itself.</summary>
    private static string Text(object found)
        => found is IEnumerable items and not string
            ? string.Join(';', items.Cast<object>().Select(item => Convert.ToString(item, CultureInfo.InvariantCulture)))
            : Convert.ToString(found, CultureInfo.InvariantCulture) ?? string.Empty;
}

/// <summary>What a read of the registry found (<see cref="RegistryRead"/>).</summary>
public enum RegistryFound
{
    /// <summary>No value is there.</summary>
    Absent,

    /// <summary>A value is there: an empty one is one.</summary>
    Value,

    /// <summary>It cannot be read, with why: no value, nor none.</summary>
    Unreadable,
}

/// <summary>What a read of the registry found (<see cref="PlatformRegistry.Value"/>): a value, none, or why it cannot be read - each its own.</summary>
public sealed record RegistryRead
{
    private RegistryRead(RegistryFound found, string text)
    {
        Found = found;
        Text = text;
    }

    /// <summary>What it found.</summary>
    public RegistryFound Found { get; }

    /// <summary>The value, as text, where one is there; why it cannot be read, where it cannot; empty where none is there.</summary>
    public string Text { get; }

    /// <summary>No value is there.</summary>
    public static RegistryRead Absent { get; } = new(RegistryFound.Absent, string.Empty);

    /// <summary>The value <paramref name="value"/> is there.</summary>
    /// <param name="value">The value, as text.</param>
    public static RegistryRead Of(string value) => new(RegistryFound.Value, value ?? throw new ArgumentNullException(nameof(value)));

    /// <summary>It cannot be read, for <paramref name="why"/>.</summary>
    /// <param name="why">Why.</param>
    public static RegistryRead Unreadable(string why) => new(RegistryFound.Unreadable, why ?? throw new ArgumentNullException(nameof(why)));
}
