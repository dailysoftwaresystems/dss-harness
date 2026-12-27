using System.Xml;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The targets of a project as its preprocessed project writes them (<see cref="CSharpProjects.Preprocessed"/>), and which of them add a source to what its build compiles that no design-time build of it
/// runs (<see cref="Unrun"/>), and which of them making the classes of its resources would run (<see cref="Hung"/>): a sync asks <c>Compile</c>, never <c>Build</c>, so what a repository has its build run before that - a program of its own, a script - is not run by it.
/// </summary>
internal sealed class CSharpUnrunTargets
{
    /// <summary>What a design-time build of the graph's asks, and what a build does.</summary>
    private const string Compile = "Compile", Build = "Build";

    /// <summary>What compiles: a source added after it is compiled by nothing.</summary>
    private const string Compiler = "CoreCompile";

    private readonly List<Target> _targets = [];

    /// <summary>Takes the target <paramref name="reader"/> stands at, written in <paramref name="file"/>.</summary>
    public void Open(XmlReader reader, string file)
        => _targets.Add(new(reader.GetAttribute("Name") ?? string.Empty, file, reader.GetAttribute("DependsOnTargets") ?? string.Empty, reader.GetAttribute("BeforeTargets") ?? string.Empty, reader.GetAttribute("AfterTargets") ?? string.Empty, reader.GetAttribute("Condition") ?? string.Empty));

    /// <summary>Takes that the target read last adds a source: an item it includes of the type compiled, or a task's output named so.</summary>
    public void Adds() => _targets[^1].Adds = true;

    /// <summary>Each file that says a class is made of a resource (<c>StronglyTypedLanguage</c>), in a target or outside one.</summary>
    private readonly HashSet<string> _classes = new(StringComparer.Ordinal);

    /// <summary>Takes that <paramref name="file"/> says a class is made of a resource.</summary>
    public void Classes(string file) => _classes.Add(file);

    /// <summary>Whether a file <paramref name="passed"/> does not tell says a class is made of a resource, so what making it would run is asked (<see cref="Hung"/>).</summary>
    /// <param name="passed">Whether a file is one that is not told, the SDK's: its own targets name what says so.</param>
    public bool MakesClasses(Func<string, bool> passed) => _classes.Any(file => !passed(file));

    /// <summary>
    /// Each property that says when a target runs, once, its case ignored, in order: what <see cref="Unrun"/> and <see cref="Hung"/> ask the value of. Null where no file but those <paramref name="passed"/> tells adds a source
    /// in a target, nor writes one where a class is made of a resource.
    /// </summary>
    /// <param name="passed">Whether a file is one whose targets are not told, the SDK's.</param>
    public IReadOnlyList<string>? Properties(Func<string, bool> passed)
        => MakesClasses(passed) is var classes && _targets.Exists(target => (target.Adds || classes) && !passed(target.File))
            ? [.. new SortedSet<string>(_targets.SelectMany(target => new[] { target.DependsOn, target.Before, target.After }).SelectMany(PropertiesIn), StringComparer.OrdinalIgnoreCase)]
            : null;

    /// <summary>
    /// Each target written in a file <paramref name="passed"/> does not tell that adds a source, which the build runs before it compiles and the design-time build does not, in the order the build runs them: its name,
    /// its file and its condition. Each target's order is MSBuild's: those it depends on, those that come before it, itself, those that come after. Linear in the targets and in what names them.
    /// </summary>
    /// <param name="passed">Whether a file is one whose targets are not told, the SDK's.</param>
    /// <param name="valueOf">The value of a property, as the project's evaluation leaves it.</param>
    public IReadOnlyList<(string Name, string File, string Condition)> Unrun(Func<string, bool> passed, Func<string, string> valueOf)
        => Beside([Build], target => target.Adds && !passed(target.File), valueOf);

    /// <summary>
    /// Each target written in a file <paramref name="passed"/> does not tell that a design-time build that runs <paramref name="asked"/> before its compile would run and one that compiles alone does not, told as <see cref="Unrun"/>
    /// tells one: one hung on them, or one they depend on, which may start any program.
    /// </summary>
    /// <param name="asked">The targets run first, in their order.</param>
    /// <param name="passed">Whether a file is one whose targets are not told, the SDK's.</param>
    /// <param name="valueOf">The value of a property, as the project's evaluation leaves it.</param>
    public IReadOnlyList<(string Name, string File, string Condition)> Hung(IEnumerable<string> asked, Func<string, bool> passed, Func<string, string> valueOf)
        => Beside([.. asked, Compile], target => !passed(target.File), valueOf);

    /// <summary>Those <paramref name="told"/> tells of the targets run before what compiles where <paramref name="asked"/> are, and not where <see cref="Compile"/> alone is, in the order they run.</summary>
    private IReadOnlyList<(string Name, string File, string Condition)> Beside(IReadOnlyList<string> asked, Func<Target, bool> told, Func<string, string> valueOf)
    {
        // The last written of a name is the one that runs, and those that name it before or after are taken in the order written.
        var named = new Dictionary<string, Target>(StringComparer.OrdinalIgnoreCase);

        foreach (var target in _targets)
        {
            named[target.Name] = target;
        }

        var before = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var after = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var target in _targets.Where(target => named[target.Name] == target))
        {
            Hook(before, target.Before, target.Name);
            Hook(after, target.After, target.Name);
        }

        var ours = Ran([Compile]).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. Ran(asked).Where(name => !ours.Contains(name) && told(named[name])).Select(name => (named[name].Name, named[name].File, named[name].Condition))];

        void Hook(Dictionary<string, List<string>> hooks, string on, string name)
        {
            foreach (var one in Names(on))
            {
                (hooks.TryGetValue(one, out var held) ? held : hooks[one] = []).Add(name);
            }
        }

        // Each target run up to the one that compiles, that one left out, in the order they run.
        List<string> Ran(IReadOnlyList<string> targets)
        {
            var ran = new List<string>();
            var met = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var left = new Stack<(string Name, bool Itself)>();

            foreach (var target in targets.Reverse())
            {
                left.Push((target, false));
            }

            while (left.TryPop(out var next))
            {
                Work.Step();

                if (next.Itself)
                {
                    if (string.Equals(next.Name, Compiler, StringComparison.OrdinalIgnoreCase))
                    {
                        break;
                    }

                    ran.Add(next.Name);
                }
                else if (named.TryGetValue(next.Name, out var target) && met.Add(next.Name))
                {
                    foreach (var name in after.GetValueOrDefault(next.Name, []).AsEnumerable().Reverse())
                    {
                        left.Push((name, false));
                    }

                    left.Push((next.Name, true));

                    foreach (var name in Names(target.DependsOn).Concat(before.GetValueOrDefault(next.Name, [])).Reverse())
                    {
                        left.Push((name, false));
                    }
                }
            }

            return ran;
        }

        IEnumerable<string> Names(string written)
        {
            foreach (var name in PropertiesIn(written).Distinct(StringComparer.OrdinalIgnoreCase).ToList())
            {
                written = written.Replace($"$({name})", valueOf(name), StringComparison.OrdinalIgnoreCase);
            }

            return written.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        }
    }

    /// <summary>The name of each property <paramref name="written"/> names alone (<c>$(Name)</c>); a function's is none.</summary>
    private static IEnumerable<string> PropertiesIn(string written)
    {
        for (var at = written.IndexOf("$(", StringComparison.Ordinal); at >= 0; at = written.IndexOf("$(", at + 2, StringComparison.Ordinal))
        {
            var end = written.IndexOf(')', at);

            if (end > at + 2 && written.AsSpan(at + 2, end - at - 2) is var name && !name.ContainsAnyExcept(NameOf))
            {
                yield return name.ToString();
            }
        }
    }

    private static readonly System.Buffers.SearchValues<char> NameOf = System.Buffers.SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_-");

    private sealed record Target(string Name, string File, string DependsOn, string Before, string After, string Condition)
    {
        public bool Adds { get; set; }
    }
}
