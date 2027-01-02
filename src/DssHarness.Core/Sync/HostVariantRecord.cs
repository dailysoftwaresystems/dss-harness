using System.Text.Json;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Repository;

namespace DssHarness.Core.Sync;

/// <summary>A variant that was built for this machine in a copy a host keeps.</summary>
/// <param name="Host">The host, as <see cref="Hosts.HostId.ToString"/> spells it.</param>
/// <param name="Path">Where the host keeps the copy.</param>
/// <param name="Tree">The tree on this machine it is a copy of.</param>
/// <param name="Variant">The variant's directory name (<see cref="Build.VariantKey.DirectoryName"/>).</param>
public sealed record HostVariant(string Host, string Path, string Tree, string Variant);

/// <summary>
/// Which variants this machine had built in which host's copy: what tells, once no leg names a variant any more, that a build of it
/// lies there, for no host can say which of its builds the settings here still name. One small file for each, named by what it says,
/// so two commands that record beside each other never write over one another; written again at each use, so when it was last written
/// is when the variant was last sent there. Kept with the record of the hosts' copies, and as disposable: without a file, a build
/// there is only left where it is.
/// </summary>
/// <param name="fileSystem">Reads and writes the files.</param>
public sealed class HostVariantRecord(IFileSystem fileSystem)
{
    private const string DirectoryName = "variants";

    /// <summary>Records that <paramref name="variants"/> are about to be built on their hosts.</summary>
    /// <param name="layout">The repository.</param>
    /// <param name="variants">The variants.</param>
    /// <exception cref="IOException">A file could not be written.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not write it.</exception>
    public void Used(HarnessLayout layout, IEnumerable<HostVariant> variants)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(variants);

        foreach (var variant in variants.Distinct())
        {
            fileSystem.CreateDirectory(DirectoryOf(layout));

            if (!fileSystem.FileExists(layout.HostCopiesIgnoreFile))
            {
                fileSystem.WriteAllTextAtomic(layout.HostCopiesIgnoreFile, HarnessLayout.SelfIgnoreRule, CancellationToken.None);
            }

            fileSystem.WriteAllTextAtomic(FileOf(layout, variant), JsonSerializer.Serialize(variant, JsonStateFile.LineOptions), CancellationToken.None);
        }
    }

    /// <summary>Every variant recorded, each with when it was last sent; a file that does not read is passed over, for it names nothing to remove.</summary>
    /// <param name="layout">The repository.</param>
    /// <exception cref="IOException">The files could not be listed or read.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read them.</exception>
    public IReadOnlyList<(HostVariant Variant, DateTimeOffset LastSent)> All(HarnessLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);

        if (!fileSystem.IsDirectoryOrUnlooked(DirectoryOf(layout)))
        {
            return [];
        }

        var all = new List<(HostVariant, DateTimeOffset)>();

        foreach (var file in fileSystem.EnumerateFiles(DirectoryOf(layout), recursive: false).Where(file => Path.GetExtension(file) == ".json").Order(StringComparer.Ordinal))
        {
            try
            {
                if (JsonSerializer.Deserialize<HostVariant>(fileSystem.ReadAllText(file), JsonStateFile.LineOptions) is { Host.Length: > 0, Path.Length: > 0, Tree.Length: > 0, Variant.Length: > 0 } variant)
                {
                    all.Add((variant, new DateTimeOffset(fileSystem.LastWriteTimeUtc(file), TimeSpan.Zero)));
                }
            }
            catch (JsonException)
            {
                // Nothing it could name is known: the build it was of stays where it is.
            }
            catch (FileNotFoundException)
            {
                // Another command forgot it meanwhile.
            }
        }

        return all;
    }

    /// <summary>Forgets <paramref name="variant"/>: no build of it is left there, or its copy is gone.</summary>
    /// <param name="layout">The repository.</param>
    /// <param name="variant">The variant, as <see cref="All"/> gave it.</param>
    /// <exception cref="IOException">Its file could not be removed.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not remove it.</exception>
    public void Forget(HarnessLayout layout, HostVariant variant)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(variant);

        fileSystem.DeleteFile(FileOf(layout, variant));
    }

    private static string DirectoryOf(HarnessLayout layout) => Path.Combine(layout.HostCopiesDirectory, DirectoryName);

    private static string FileOf(HarnessLayout layout, HostVariant variant)
        => Path.Combine(DirectoryOf(layout), FileContentHash.OfText($"{variant.Host}\n{variant.Path}\n{variant.Tree}\n{variant.Variant}")[..16] + ".json");
}
