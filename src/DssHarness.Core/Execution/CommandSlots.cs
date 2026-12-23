using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;

namespace DssHarness.Core.Execution;

/// <summary>
/// Takes one of this machine's process slots (<see cref="DispatchClassName.Process"/>) for a program this tool starts outside
/// any leg's work whose program is heavy (<see cref="HeavyCommands"/>) - a set-up's command a typed <c>up</c> or <c>down</c>
/// runs - for exactly that program's run: asked as a shard of a leg's tests asks for its own, by the
/// rule in force for the tree it is charged to - the machine's settings file, then that tree's config.json, the built-in
/// rule where none declares admission - and charged to that tree's repository (<see cref="TreeAdmission.ChargedAsync"/>).
/// A process already under a slot takes none (<see cref="LegAdmission.UnderAProcessSlot"/>): its programs run inside the
/// unit that holds it.
/// </summary>
/// <param name="admission">Admits units onto this machine.</param>
/// <param name="rules">The rule a tree's units are admitted by, and the repository they are charged to.</param>
/// <param name="files">The file system a command's files are read on, as what tells a heavy program reads them.</param>
/// <param name="host">This machine, whose account a command starts as: whose home a program reads its own settings below.</param>
public sealed class CommandSlots(
    LegAdmission admission,
    Func<string, CancellationToken, Task<(AdmissionRule Rule, string? Repository)>> rules,
    IFileSystem files,
    IHostPlatform host)
{
    private readonly IHostPlatform _host = host ?? throw new ArgumentNullException(nameof(host));
    private readonly LegAdmission _admission = admission ?? throw new ArgumentNullException(nameof(admission));
    private readonly Func<string, CancellationToken, Task<(AdmissionRule Rule, string? Repository)>> _rules = rules ?? throw new ArgumentNullException(nameof(rules));
    private readonly IFileSystem _files = files ?? throw new ArgumentNullException(nameof(files));

    /// <summary>What production takes slots by: this machine's admission, the rule a tree reads as <c>queue</c> reads it, and its file system.</summary>
    /// <param name="admission">Admits units onto this machine.</param>
    /// <param name="trees">Reads the rule in force for a tree.</param>
    /// <param name="files">The file system a command's files are read on.</param>
    /// <param name="host">This machine, whose account a command starts as.</param>
    internal static CommandSlots Of(LegAdmission admission, TreeAdmission trees, IFileSystem files, IHostPlatform host)
    {
        ArgumentNullException.ThrowIfNull(trees);

        return new(admission, trees.ChargedAsync, files, host);
    }

    /// <summary>
    /// What <paramref name="argv"/> runs, started at <paramref name="tree"/>'s root - or at <paramref name="start"/>, where
    /// it starts elsewhere - in this process's own environment with <paramref name="environment"/> over it, assigned it
    /// (<see cref="CommandPlace.Assigned"/>), on a <paramref name="platform"/> machine: read as every command is
    /// (<see cref="HeavyCommands.Read"/>).
    /// </summary>
    /// <param name="argv">The program and its arguments, as it starts.</param>
    /// <param name="tree">The tree it works in, and starts at the root of where <paramref name="start"/> says nowhere else.</param>
    /// <param name="platform">The operating system it starts on, as a configuration names it.</param>
    /// <param name="start">Where it starts, whole; <see langword="null"/> for <paramref name="tree"/>'s root.</param>
    /// <param name="environment">What it is given over this process's environment; <see langword="null"/> for nothing.</param>
    internal CommandsRun Read(IReadOnlyList<string> argv, string tree, string platform, string? start = null, IReadOnlyDictionary<string, string>? environment = null)
    {
        var given = (environment ?? new Dictionary<string, string>()).ToDictionary(pair => pair.Key, string? (pair) => pair.Value, StringComparer.Ordinal);
        var sees = ProcessRunner.Sees(given);

        return HeavyCommands.Read(
            argv,
            new CommandPlace(start ?? tree, tree, platform, _files, name => sees.TryGetValue(name, out var value) ? value : null, () => sees, given) { AccountHome = _host.AccountHome });
    }

    /// <summary>
    /// Takes the slot, waiting for it as long as the rule allows - or, where it does not wait, only where one is free at
    /// once: the answer holds it until disposed, or says why it was not given; <see langword="null"/> where this process is
    /// under a process slot already, and nothing is asked.
    /// </summary>
    /// <param name="run">The run the program is of, which its entry records.</param>
    /// <param name="command">The command that starts it, which its entry records.</param>
    /// <param name="unit">The unit it is queued as.</param>
    /// <param name="tree">Where it starts.</param>
    /// <param name="checkout">The tree whose rule admits it and whose repository it is charged to.</param>
    /// <param name="waits">
    /// Whether it waits for a slot: false for a program whose run lowers its machine's load - a set-up's down command - which
    /// takes one free at once or runs without (<see cref="UnansweredSlots.FreeSlotAsync"/>).
    /// </param>
    /// <param name="why">
    /// Why its program is heavy, where the reading says (<see cref="CommandsRun.Why"/>): said after each line of
    /// its wait and after its refusal (<see cref="AdmissionRequest.Why"/>); <see langword="null"/> where nothing says.
    /// </param>
    /// <param name="progress">Told where the wait stands, as a leg's line is told.</param>
    /// <param name="cancellationToken">Stops the wait, giving its place back.</param>
    /// <exception cref="Results.HarnessException">The machine's records, its settings file or the tree's config.json could not be read.</exception>
    internal async Task<Admission?> TakeAsync(
        string run,
        string command,
        string unit,
        string tree,
        string checkout,
        bool waits,
        string? why,
        Action<string> progress,
        CancellationToken cancellationToken)
    {
        if (_admission.UnderAProcessSlot)
        {
            return null;
        }

        var (rule, repository) = await _rules(checkout, cancellationToken).ConfigureAwait(false);

        return await _admission
            .AdmitAsync(
                new AdmissionRequest(rule, run, command, unit, HostId.Local.ToString(), tree, Variant: null, progress, Repository: repository)
                {
                    Class = DispatchClassName.Process,
                    Waits = waits,
                    SaysAdmittedAtOnce = false,
                    Why = why,
                },
                cancellationToken)
            .ConfigureAwait(false);
    }
}
