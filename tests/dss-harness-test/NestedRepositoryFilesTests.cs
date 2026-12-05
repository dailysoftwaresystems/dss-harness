using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// The files of a repository in the tree are listed by its own index and its own ignore rules, with those of the person.
/// git is handed copies of each, kept only as long as it lists, and is never named a path in the repository's git directory.
/// Against real git, which is asked for the person's settings as someone of the test's own.
/// </summary>
public sealed class NestedRepositoryFilesTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly List<string> _warned = [];
    private readonly Person _person;
    private readonly CountingProcesses _processes;
    private readonly HarnessFactory _harness;
    private readonly string _root;

    public NestedRepositoryFilesTests()
    {
        _person = new Person(_temp.Combine("home"));
        _processes = new CountingProcesses(_person);
        _harness = new HarnessFactory(processes: runner =>
        {
            _person.Runner = runner;

            return _processes;
        });
        _root = _temp.Combine("tree");
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// What a repository in the tree ignores is what git ignores there: what its work tree's own files say, then what its
    /// own <c>info/exclude</c> does, which its worktrees share, and then what the person does, each outranking those after
    /// it. What the tree's <c>info/exclude</c> says is none of it, though the names are the same.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatARepositoryIgnores_IsWhatGitIgnoresThere(bool worktree)
    {
        var inner = await RepositoryAsync("inner", worktree);
        var own = worktree ? _temp.Combine("of", "inner", ".git") : Path.Combine(inner, ".git");

        Write("trees.txt\ninner/trees.txt\n", _root, ".git", "info", "exclude");
        Write("persons.txt\nboth.txt\n", _temp.Path, "home", ".config", "git", "ignore");
        Write("own.txt\n!both.txt\nkept.txt\n", own, "info", "exclude");
        Write("rule.txt\n!kept.txt\n", inner, ".gitignore");

        foreach (var name in new[] { "both.txt", "kept.txt", "own.txt", "persons.txt", "rule.txt", "trees.txt" })
        {
            Write(name, inner, name);
        }

        Assert.Equal((".gitignore README.md both.txt kept.txt trees.txt", "own.txt persons.txt rule.txt"), await ListAsync(inner));
    }

    /// <summary>
    /// The person's own configuration says which file holds their rules: from their home, or from the repository's work
    /// tree; or it says that there is none. Where it says nothing, it is the one in the directory that their environment
    /// names for what they configure, or else in their home. The tree's configuration never says which.
    /// </summary>
    [Theory]
    [InlineData(null, false, "home")]
    [InlineData(null, true, "configured")]
    [InlineData("~/rules", true, "named")]
    [InlineData("rules", true, "there")]
    [InlineData("", true, "")]
    public async Task ThePersonsRules_AreTheOnesTheyName(string? named, bool configured, string ignored)
    {
        var inner = await RepositoryAsync("inner");

        Write("home\n", _temp.Path, "home", ".config", "git", "ignore");
        Write("configured\n", _temp.Path, "configured", "git", "ignore");
        Write("named\n", _temp.Path, "home", "rules");
        Write("there\n", inner, "rules");
        Write("trees\n", _root, "rules");
        await _harness.RunGitAsync(_root, ["config", "core.excludesFile", Path.Combine(_root, "rules").Replace('\\', '/')], Token);

        if (named is not null)
        {
            Write($"[core]\n\texcludesFile = {named}\n", _temp.Path, "home", ".gitconfig");
        }

        foreach (var name in new[] { "configured", "home", "named", "there", "trees" })
        {
            Write(name, inner, name);
        }

        var (listed, left) = await ListAsync(inner, configured ? _temp.Combine("configured") : string.Empty);

        Assert.Equal(ignored, left);
        Assert.Equal(
            new[] { "README.md", "configured", "home", "named", "rules", "there", "trees" }.Where(name => name != ignored),
            listed.Split(' '));
    }

    /// <summary>
    /// A file of rules that the tool is not shown says nothing: neither the repository's own where its git directory is
    /// hidden, nor the person's where that is.
    /// </summary>
    [Fact]
    public async Task RulesInAHiddenPlace_SayNothing()
    {
        var inner = await RepositoryAsync("inner");

        Write("persons.txt\n", _temp.Path, "home", ".config", "git", "ignore");
        Write("own.txt\n", inner, ".git", "info", "exclude");
        Write("text", inner, "persons.txt");
        Write("text", inner, "own.txt");
        MoveGitDirectory(inner);
        Assert.Equal(("README.md", "own.txt persons.txt"), await ListAsync(inner));

        using var held = TestIsolation.Hiding(_temp.Combine("secrets"), _temp.Combine("home"));

        Assert.Equal(("README.md own.txt persons.txt", string.Empty), await ListAsync(inner));
    }

    /// <summary>
    /// By its index, a file is listed though its directory is ignored. One that is not there, or that git cannot read from a
    /// copy of it, as one damaged, one split in two or one that names its objects another way, is as none: that file is not
    /// listed, and the others are. So is one in a hidden place, though it is hidden only as it is opened, and a link in an
    /// index's place, which is the same whether it leads to that very index or to nothing. git is never named the index, and
    /// the copies are gone.
    /// </summary>
    [Theory]
    [InlineData("there", true)]
    [InlineData("gone", false)]
    [InlineData("damaged", false)]
    [InlineData("split", false)]
    [InlineData("otherwise", false)]
    [InlineData("linked", false)]
    [InlineData("dangling", false)]
    [InlineData("hidden", false)]
    [InlineData("hidden since", false)]
    public async Task AnIndex_IsReadByTheTool_AndCopiedForGit(string how, bool read)
    {
        var inner = await RepositoryAsync("inner");
        var git = Path.Combine(inner, ".git");
        var index = Path.Combine(git, "index");
        IFileSystem files = _harness.FileSystem;
        IDisposable? held = null;

        Write("whole/\n", inner, ".gitignore");
        Write("text", inner, "whole", "o.txt");
        await _harness.RunGitAsync(inner, ["add", "--force", "--", "whole/o.txt"], Token);

        switch (how)
        {
            case "gone":
                File.Delete(index);
                break;

            case "damaged":
                Write("no index", index);
                break;

            case "split":
                await _harness.RunGitAsync(inner, ["update-index", "--split-index"], Token);
                break;

            case "otherwise":
                await File.AppendAllTextAsync(Path.Combine(git, "config"), "[extensions]\n\tobjectFormat = sha256\n", Token);
                break;

            case "linked" or "dangling":
                File.Move(index, _temp.Combine("aside"));
                TestLinks.OrSkip(() => File.CreateSymbolicLink(index, _temp.Combine(how == "linked" ? "aside" : "none")));
                break;

            case "hidden" or "hidden since":
                git = MoveGitDirectory(inner);
                files = new Opening(files, how == "hidden since" ? git : null);
                held = TestIsolation.Hiding(Path.GetDirectoryName(git)!);
                break;
        }

        using (held)
        {
            Assert.Equal((read ? ".gitignore README.md whole/o.txt" : ".gitignore README.md", string.Empty), await ListAsync(inner, files: files));
        }

        Assert.Equal(how == "hidden since", files is Opening { Held: true });
        AssertOnlyCopies();
    }

    /// <summary>The copies are gone after git fails to list, which is raised.</summary>
    [Fact]
    public async Task TheCopies_AreGone_WhereGitFails()
    {
        var inner = await RepositoryAsync("inner");

        Write("own.txt\n", inner, ".git", "info", "exclude");
        _person.Fails = true;

        Assert.Equal(HarnessExit.CommandFailed, (await Assert.ThrowsAsync<HarnessException>(() => ListAsync(inner))).ExitCode);
        AssertOnlyCopies();
    }

    /// <summary>
    /// git is started twice for each repository, as for a tree, and once more for a tree's, to say where the person's rules
    /// are, which is asked only where there is a repository in it. Where it cannot say, those are none.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ThePersonsRules_AreAskedForOnce(bool refused)
    {
        string[] inner = [await RepositoryAsync("first"), await RepositoryAsync("second")];
        var files = Files(_harness.FileSystem);
        var before = _processes.Started.Count;

        Write("persons.txt\n", _temp.Path, "home", ".config", "git", "ignore");
        _person.Unsaid = refused;

        foreach (var repository in inner)
        {
            Write("text", repository, "persons.txt");
            Assert.Equal(refused ? ("README.md persons.txt", string.Empty) : ("README.md", "persons.txt"), await ListAsync(repository, files));
        }

        Assert.Equal(
            ["git config", "git ls-files", "git ls-files", "git ls-files", "git ls-files"],
            _processes.Started.Skip(before).Select(CountingProcesses.Named));
    }

    /// <inheritdoc/>
    public void Dispose() => _temp.Dispose();

    private static void Write(string content, params string[] path)
    {
        var file = Path.Combine(path);

        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, content);
    }

    /// <summary>A repository at <paramref name="name"/> in the tree, itself or a worktree of one outside it.</summary>
    private async Task<string> RepositoryAsync(string name, bool worktree = false)
    {
        var inner = Path.Combine(_root, name);

        if (!Directory.Exists(_root))
        {
            Directory.CreateDirectory(_root);
            await _harness.InitializeGitRepositoryAsync(_root, Token);
        }

        var made = Directory.CreateDirectory(worktree ? _temp.Combine("of", name) : inner).FullName;

        await _harness.InitializeGitRepositoryAsync(made, Token);

        if (worktree)
        {
            await _harness.RunGitAsync(made, ["worktree", "add", "--quiet", "--detach", inner], Token);
        }

        return inner;
    }

    /// <summary>Moves the git directory of <paramref name="inner"/> to a place outside the tree that a file there names, and says which.</summary>
    private string MoveGitDirectory(string inner)
    {
        var moved = Path.Combine(Directory.CreateDirectory(_temp.Combine("secrets")).FullName, "git");

        Directory.Move(Path.Combine(inner, ".git"), moved);
        Write($"gitdir: {moved}\n", inner, ".git");

        return moved;
    }

    /// <summary>What lists the repositories in the tree, for someone whose environment says <paramref name="configured"/> is where what they configure is.</summary>
    private NestedRepositoryFiles Files(IFileSystem fileSystem, string configured = "")
        => new(_harness.GitClient, fileSystem, _root, _warned.Add, name => name == UserCredentials.ConfigHomeVariable ? configured : null);

    private Task<(string Listed, string Ignored)> ListAsync(string inner, string configured = "", IFileSystem? files = null)
        => ListAsync(inner, Files(files ?? _harness.FileSystem, configured));

    private async Task<(string Listed, string Ignored)> ListAsync(string inner, NestedRepositoryFiles files)
    {
        var (listed, ignored) = await files.ListAsync(await NestedRepository.AtAsync(_harness.FileSystem, inner, Token), Token);

        return (Texts(listed), Texts(ignored));

        static string Texts(IEnumerable<GitName> names)
            => string.Join(' ', names.Select(name => name.Text).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
    }

    /// <summary>Asserts that each path git was handed was one of the tool's own copies, and that none of them is left.</summary>
    private void AssertOnlyCopies()
    {
        var copies = _processes.Started
            .Where(request => request.Environment.GetValueOrDefault("GIT_INDEX_FILE") is not null)
            .SelectMany(request => request.Arguments
                .Where(argument => argument.StartsWith("--exclude-from=", StringComparison.Ordinal))
                .Select(argument => argument["--exclude-from=".Length..])
                .Append(request.Environment["GIT_INDEX_FILE"]!))
            .ToList();

        Assert.NotEmpty(copies);
        Assert.All(copies, copy =>
        {
            Assert.StartsWith(Path.Combine(Path.GetTempPath(), ScratchDirectory.Prefix + "nested-"), copy, StringComparison.Ordinal);
            Assert.False(Directory.Exists(Path.GetDirectoryName(copy)), copy);
        });
        Assert.Empty(_warned);
    }

    /// <summary>
    /// Runs each program as another does. git asked for a setting is asked by someone whose home is <paramref name="home"/>,
    /// on a machine that sets none.
    /// </summary>
    private sealed class Person(string home) : IProcessRunner
    {
        /// <summary>What runs each program.</summary>
        public IProcessRunner Runner { get; set; } = null!;

        /// <summary>Whether git fails to list anything.</summary>
        public bool Fails { get; set; }

        /// <summary>Whether git fails to say any setting.</summary>
        public bool Unsaid { get; set; }

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            var asked = request.Arguments.Contains("--get-regexp");

            return (asked && Unsaid) || (Fails && request.Arguments.Contains("ls-files"))
                ? Task.FromResult(new ProcessResult(128, string.Empty, "fatal: refused", TimeSpan.Zero, TimedOut: false))
                : Runner.RunAsync(asked ? Asked(request) : request, cancellationToken);
        }

        public string? FindExecutable(string command) => Runner.FindExecutable(command);

        private ProcessRequest Asked(ProcessRequest request)
            => request with
            {
                Environment = new Dictionary<string, string?>(request.Environment, StringComparer.Ordinal)
                {
                    ["HOME"] = home,
                    [UserCredentials.ConfigHomeVariable] = null,
                    ["GIT_CONFIG_GLOBAL"] = null,
                    ["GIT_CONFIG_NOSYSTEM"] = "1",
                },
            };
    }

    /// <summary>
    /// A file system that says whether anything in a hidden git directory is opened. It says that
    /// <paramref name="shown"/>, which is hidden, is there, as it does of what is only swapped for that later.
    /// </summary>
    private sealed class Opening(IFileSystem inner, string? shown) : PassThroughFileSystem(inner)
    {
        /// <summary>Whether a directory was held to open something in it.</summary>
        public bool Held { get; private set; }

        public override bool DirectoryExists(string path) => path == shown || base.DirectoryExists(path);

        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
        {
            Held = true;

            return base.Hold(anchor, directory, make, asked);
        }
    }
}
