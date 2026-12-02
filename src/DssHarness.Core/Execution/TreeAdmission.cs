using DssHarness.Core.Configuration;
using DssHarness.Core.Hosts;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Execution;

/// <summary>
/// The admission rule in force for a directory's tree, as a heavy leg of that tree would be admitted by it - which sections,
/// in which order (<see cref="AdmissionSection.For"/>): this machine's settings file, then the tree's config.json - and each
/// field's value (<see cref="AdmissionSettings.InForce"/>), or by the settings file alone where the directory is in no
/// initialised repository; and the repository the tree's units are charged to. The one reading of it for what admits no
/// leg of its own: <c>queue</c>, which shows the classes by it, and a program this tool starts outside any leg's work - a
/// command an agent runs, a typed up or down's line - which takes a process slot by it (<see cref="CommandSlots"/>).
/// </summary>
/// <param name="settings">This machine's settings file.</param>
/// <param name="locator">Finds the repository the directory is in, where it is in one.</param>
/// <param name="contextLoader">Loads that repository's configuration, and spells its repository.</param>
public sealed class TreeAdmission(
    MachineSettingsFile settings,
    IRepositoryLocator locator,
    IHarnessContextLoader contextLoader)
{
    private readonly MachineSettingsFile _settings = settings;
    private readonly IRepositoryLocator _locator = locator;
    private readonly IHarnessContextLoader _contextLoader = contextLoader;

    /// <summary>The rule in force for <paramref name="directory"/>'s tree; <see langword="null"/> where no section declares admission.</summary>
    /// <param name="directory">A directory of the tree.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <exception cref="HarnessException">This machine's settings file or the tree's config.json could not be read.</exception>
    public async Task<AdmissionInForce?> RuleAsync(string directory, CancellationToken cancellationToken)
        => (await ReadAsync(directory, cancellationToken).ConfigureAwait(false)).InForce;

    /// <summary>
    /// What a unit of <paramref name="directory"/>'s tree is admitted by - the rule in force, the built-in rule where no
    /// section declares admission (<see cref="AdmissionSettings.BuiltInRule"/>) - and the repository it is charged to, as
    /// its main checkout is spelt on this machine; <see langword="null"/> where the directory is in no initialised repository.
    /// </summary>
    /// <param name="directory">A directory of the tree.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <exception cref="HarnessException">This machine's settings file or the tree's config.json could not be read.</exception>
    public async Task<(AdmissionRule Rule, string? Repository)> ChargedAsync(string directory, CancellationToken cancellationToken)
    {
        var (inForce, context) = await ReadAsync(directory, cancellationToken).ConfigureAwait(false);

        return (
            inForce?.Rule ?? AdmissionSettings.BuiltInRule,
            context is null ? null : await _contextLoader.RepositoryOfAsync(context, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>The rule in force for <paramref name="directory"/>'s tree, and the tree's context where it is in an initialised repository.</summary>
    private async Task<(AdmissionInForce? InForce, HarnessContext? Context)> ReadAsync(string directory, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        var context = await _locator.LocateAsync(directory, cancellationToken).ConfigureAwait(false) is null
            ? null
            : await ContextAsync(directory, cancellationToken).ConfigureAwait(false);

        try
        {
            return (
                AdmissionSettings.InForce(
                    context is null
                        ? [AdmissionSection.SettingsFile(_settings.Read().Admission, _settings.Location ?? "nowhere")]
                        : AdmissionSection.For(HostId.Local, here: null, () => _settings.Answer(path => path), dispatched: null, context.Config)),
                context);
        }
        catch (ConfigException ex)
        {
            throw new HarnessException(HarnessExit.ConfigInvalid, ex.Message, ex);
        }
    }

    /// <summary>The context of the repository <paramref name="directory"/> is in; none where it was never initialised, which declares nothing.</summary>
    private async Task<HarnessContext?> ContextAsync(string directory, CancellationToken cancellationToken)
    {
        try
        {
            return await _contextLoader.LoadAsync(directory, cancellationToken).ConfigureAwait(false);
        }
        catch (HarnessException ex) when (ex.ExitCode == HarnessExit.NotInitialized)
        {
            return null;
        }
    }
}
