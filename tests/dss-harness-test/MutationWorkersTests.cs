using System.Globalization;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Mutations;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Runs;
using DssHarness.Core.Sync;
using DssHarness.Core.Worktrees;

namespace DssHarness.Tests;

/// <summary>
/// Where a leg's mutation workers are kept, the lock a sweep of the leg takes, and the claim a sweep holds on each
/// worker: copies kept in the tree's own slot, each named by a short key of its variant and its number; a lock no build
/// of the leg meets; and a claim that never makes the copy it claims, released and said where a sweep died holding it.
/// </summary>
public sealed class MutationWorkersTests
{
    private static readonly VariantKey Variant = new("x86_64", "gcc", "debug", null);

    /// <summary>
    /// A worker is a copy kept in the tree's slot for workers, named by its variant's key, its family's mark and its
    /// number, joined as the tree is spelt - this machine's way, or a host's - and a sweep is locked by the key alone in
    /// that slot, which no worker is named.
    /// </summary>
    [Theory]
    [InlineData("/home/pi/repo", "/home/pi/repo/.m/357e24c")]
    [InlineData("/home/pi/repo/", "/home/pi/repo/.m/357e24c")]
    [InlineData("~/repo", "~/repo/.m/357e24c")]
    [InlineData("C:/src/repo", "C:/src/repo/.m/357e24c")]
    [InlineData(@"C:\src\repo", @"C:\src\repo\.m\357e24c")]
    [InlineData(@"C:\src\repo\", @"C:\src\repo\.m\357e24c")]
    public void AWorker_IsACopyKeptInItsTreesSlot_NamedByItsVariantsKeyAndItsNumber(string tree, string keyed)
    {
        Assert.Equal(keyed + "w", MutationWorkers.Of(tree, Variant).Root);
        Assert.Equal(keyed + "w-1", MutationWorkers.PathOf(tree, Variant, 1));
        Assert.Equal(keyed + "w-12", MutationWorkers.PathOf(tree, Variant, 12));
        Assert.Equal(keyed, MutationWorkers.Of(tree, Variant).SweepKey);
        Assert.Throws<ArgumentOutOfRangeException>(() => MutationWorkers.PathOf(tree, Variant, 0));
    }

    /// <summary>
    /// A variant's key is the first seven hexadecimal digits of the SHA-256 of its name, in lower case - each derived
    /// here apart from this tool - so every machine a leg is swept on, and the one that dispatched it, names its workers
    /// alike, and a variant under any other name is another's.
    /// </summary>
    [Theory]
    [InlineData("x86_64", "gcc", "debug", null, "357e24c")]
    [InlineData("x86_64", "mingw-gcc", "debug", null, "d1638ab")]
    [InlineData("x86_64", "msvc", "release", null, "ab6a19f")]
    [InlineData("x86_64", "gcc", "debug", "asan", "20b4d38")]
    [InlineData("arm64", "none", "debug", null, "aa1fa54")]
    public void AVariantsKey_IsSevenDigitsOfItsNamesHash(string processor, string toolchain, string config, string? sanitizer, string key)
    {
        Assert.Equal(7, VariantKey.CopyKeyLength);
        Assert.Equal(key, new VariantKey(processor, toolchain, config, sanitizer).CopyKey);
        Assert.Equal(key, MutationWorkers.Of("/home/pi/repo", new VariantKey(processor, toolchain, config, sanitizer)).Key);
    }

    /// <summary>
    /// A worker adds fourteen characters to its tree's path whatever its variant is called, a self-test's as its own, and
    /// builds in its own build/&lt;key&gt;, fourteen more: the key, never the variant's name, in its name and in its build
    /// directory alike - so a repository whose path budget is reckoned to the character holds a worker of each of its
    /// variants at one length. Help reads both numbers from the family (<see cref="WorkerFamily.AddedToItsTreesPath"/>,
    /// <see cref="WorkerFamily.BuildBelowItsWorker"/>), each held here to the paths the family spells, so a layout changed
    /// under them is never said by the old numbers.
    /// </summary>
    [Theory]
    [InlineData("mingw-gcc", "debug")]
    [InlineData("msvc", "release")]
    [InlineData("gcc-with-a-much-longer-toolchain-name", "relwithdebinfo")]
    public void AWorker_AddsFourteenCharactersToItsTreesPath_AndBuildsFourteenBelow_WhateverItsVariantIsCalled(string toolchain, string config)
    {
        // A tree of 38 characters, a build whose longest path below its build directory is 168, a margin of 1, under 260.
        const string tree = "C:/Source/SomeCompany/consumer-project";
        var variant = new VariantKey("x86_64", toolchain, config, null);
        var workers = MutationWorkers.Of(tree, variant);
        var selfTest = MutationWorkers.Of(tree, variant, selfTest: true);
        var worker = workers.PathOf(1);

        Assert.Equal(38, tree.Length);
        Assert.Equal(14, WorkerFamily.AddedToItsTreesPath);
        Assert.Equal(14, WorkerFamily.BuildBelowItsWorker);
        Assert.Equal(tree.Length + WorkerFamily.AddedToItsTreesPath, worker.Length);
        Assert.Equal(tree.Length + WorkerFamily.AddedToItsTreesPath, selfTest.PathOf(9).Length);
        Assert.Equal($"{worker}/build/{variant.CopyKey}", workers.BuildDirectoryOf(1));
        Assert.Equal(WorkerFamily.BuildBelowItsWorker, workers.BuildDirectoryOf(1).Length - workers.PathOf(1).Length);
        Assert.Equal(WorkerFamily.BuildBelowItsWorker, selfTest.BuildDirectoryOf(9).Length - selfTest.PathOf(9).Length);

        // What a sweep reckons a worker by: its build directory below it, the separator before it counted, and the reserve.
        var below = workers.BuildDirectoryOf(1).Length - worker.Length + 168;
        var budget = new PathBudget(new HostPlatform()).Check(worker, below, 1, 260);

        Assert.Equal(WorkerFamily.BuildBelowItsWorker + 168, below);
        Assert.True(budget.IsWithinBudget);
        Assert.Equal(tree.Length + WorkerFamily.AddedToItsTreesPath + WorkerFamily.BuildBelowItsWorker + 168 + 1 + 1, budget.RequiredLength);
    }

    /// <summary>
    /// A worker's build directory, reckoned from the layout's names, is shallower than one either earlier layout kept -
    /// beside the tree, <c>&lt;tree&gt;.mutation-&lt;key&gt;&lt;mark&gt;-1/build/&lt;variant&gt;</c>, or in its former slot,
    /// <c>&lt;tree&gt;/.mutations/&lt;key&gt;&lt;mark&gt;-1/build/&lt;variant&gt;</c> - whatever the variant is called, the
    /// shortest name a variant can have among them: a tree that fitted such a worker within the path limit fits one now. A
    /// consumer's mutant path, in the in-tree layout, came to 277 characters.
    /// </summary>
    [Theory]
    [InlineData("a", "b", "c", null)]
    [InlineData("x86_64", "gcc", "debug", null)]
    [InlineData("x86_64", "msvc", "RelWithDebInfo", "address")]
    public void AWorkersBuildDirectory_IsShallowerThanEitherEarlierLayouts(string processor, string toolchain, string config, string? sanitizer)
    {
        const string tree = "/home/pi/repo";
        var variant = new VariantKey(processor, toolchain, config, sanitizer);
        var worker = $"{variant.CopyKey}{WorkerFamily.OwnMark}-1";
        var build = $"{VariantKey.BuildRootName}/{variant.DirectoryName}";
        var beside = $"{tree}{MutationWorkers.FormerFamily}{worker}/{build}";
        var inTheFormerSlot = $"{tree}/{HarnessLayout.FormerMutationsDirectoryName}/{worker}/{build}";
        var now = MutationWorkers.Of(tree, variant).BuildDirectoryOf(1);

        Assert.Equal($"{tree}/{HarnessLayout.MutationsDirectoryName}/{worker}/{VariantKey.BuildRootName}/{variant.CopyKey}", now);
        Assert.True(now.Length < beside.Length, $"'{now}' is no shallower than '{beside}'");
        Assert.True(now.Length < inTheFormerSlot.Length, $"'{now}' is no shallower than '{inTheFormerSlot}'");
        Assert.Equal(inTheFormerSlot.Length - now.Length, HarnessLayout.FormerMutationsDirectoryName.Length - HarnessLayout.MutationsDirectoryName.Length + variant.DirectoryName.Length - VariantKey.CopyKeyLength);
        Assert.Equal(".m", HarnessLayout.MutationsDirectoryName);
    }

    /// <summary>
    /// A worker's build directory is read from its own name where only its copy is in hand, as its family spells it:
    /// <c>build/&lt;key&gt;</c> within it, joined as the worker's path is spelt; a path named as no worker is refused.
    /// </summary>
    [Fact]
    public void AWorkersBuildDirectory_IsReadFromItsName_AsItsFamilySpellsIt()
    {
        var own = MutationWorkers.Of("/home/pi/repo", Variant);
        var selfTest = MutationWorkers.Of(@"C:\src\repo", Variant, selfTest: true);

        Assert.Equal("/home/pi/repo/.m/357e24cw-2/build/357e24c", MutationWorkers.BuildDirectoryOf(own.PathOf(2)));
        Assert.Equal(own.BuildDirectoryOf(2), MutationWorkers.BuildDirectoryOf(own.PathOf(2) + "/"));
        Assert.Equal(@"C:\src\repo\.m\357e24cs-1\build\357e24c", MutationWorkers.BuildDirectoryOf(selfTest.PathOf(1)));
        Assert.Equal(selfTest.BuildDirectoryOf(1), MutationWorkers.BuildDirectoryOf(selfTest.PathOf(1)));
        Assert.Throws<ArgumentException>(() => MutationWorkers.BuildDirectoryOf("/home/pi/repo/.m/not-a-worker"));
    }

    /// <summary>
    /// A self-test's workers are a family of their own in the leg's tree, told from the variant's own by the mark after
    /// its key: none of them a worker of the variant's own family, locked as the variant's sweep is, and read back from
    /// the name they are kept under as what they are.
    /// </summary>
    [Fact]
    public void ASelfTestsWorkers_AreAFamilyOfTheirOwn_LockedAsTheVariantsSweepIs()
    {
        const string tree = "/home/pi/repo";
        var run = RunId.New();
        var own = MutationWorkers.Of(tree, Variant);
        var selfTest = MutationWorkers.Of(tree, Variant, selfTest: true);

        Assert.Equal(('w', 's'), (WorkerFamily.OwnMark, WorkerFamily.SelfTestMark));
        Assert.Equal("/home/pi/repo/.m/357e24cs-2", selfTest.PathOf(2));
        Assert.Equal(("357e24cs", "357e24cw"), (selfTest.Name, own.Name));
        Assert.Equal("/home/pi/repo/.m/357e24cs", selfTest.Root);
        Assert.Equal(("/home/pi/repo/.m/357e24c", "/home/pi/repo/.m/357e24c"), (own.SweepKey, selfTest.SweepKey));
        Assert.Equal(selfTest, WorkerFamily.Named(tree, selfTest.Name));
        Assert.Equal(own, WorkerFamily.Named(tree, own.Name));
        Assert.Equal(
            MutationWorkers.SweepLock(HostId.Local, tree, Variant, run, "check-mutations"),
            MutationWorkers.SweepLock(HostId.Local, selfTest, run, "check-mutations"));
        Assert.Throws<ArgumentOutOfRangeException>(() => selfTest.PathOf(0));
    }

    /// <summary>
    /// A sweep of a leg in a copy of its own on a host holds that copy whole, so a second sweep of the variant there is
    /// refused before its sync rewrites it; one in the host's copy holds its workers' key, as a sweep here does.
    /// </summary>
    [Fact]
    public void ASweepInACopyOfItsOwnOnAHost_HoldsThatCopyWhole()
    {
        const string tree = "/home/pi/repo";
        var host = HostId.Ssh("pi");
        var copy = LegCopies.PathOf(tree, Variant);
        var run = RunId.New();

        PlacedLeg Leg(string works) => new(
            "arm",
            new LegConfig { Os = "linux", Processor = "arm64", Config = "debug", Ssh = "pi" },
            new HostReport { Host = host, Os = "linux", Processor = "arm64" },
            null,
            Variant,
            "/here/repo",
            works,
            Variant.DirectoryOn(host, works),
            new LocalHostConfig(),
            Emulated: false);

        Assert.Equal(
            LegCopies.Whole(copy, "check-mutations", host) with { RunId = run },
            MutationWorkers.SweepLock(Leg(copy) with { KeptIn = tree }, run, "check-mutations"));
        Assert.Equal(
            MutationWorkers.SweepLock(host, tree, Variant, run, "check-mutations"),
            MutationWorkers.SweepLock(Leg(tree), run, "check-mutations"));
    }

    /// <summary>
    /// A family's name is spelt one way: a key of seven hexadecimal digits in lower case, then the mark of the variant's
    /// own workers or of its self-test's. Any other is no family's - a variant's name spelt out, above all.
    /// </summary>
    [Theory]
    [InlineData("357e24cw", "357e24c", false)]
    [InlineData("357e24cs", "357e24c", true)]
    [InlineData("0000000w", "0000000", false)]
    [InlineData("abcdef0s", "abcdef0", true)]
    [InlineData("357e24c", null, false)]
    [InlineData("357e24cx", null, false)]
    [InlineData("357e24cW", null, false)]
    [InlineData("357E24Cw", null, false)]
    [InlineData("357e24gw", null, false)]
    [InlineData("357e24ccw", null, false)]
    [InlineData("357e24cww", null, false)]
    [InlineData("357e24cw-1", null, false)]
    [InlineData("57e24cw", null, false)]
    [InlineData(" 357e24cw", null, false)]
    [InlineData("x86_64-gcc-debug", null, false)]
    [InlineData("self-test-x86_64-gcc-debug", null, false)]
    [InlineData("w", null, false)]
    [InlineData("", null, false)]
    public void AFamilysName_IsAKeyAndAMark_AndAnyOtherIsNone(string name, string? key, bool selfTest)
        => Assert.Equal(key is null ? null : WorkerFamily.Of("/home/pi/repo", key, selfTest), WorkerFamily.Named("/home/pi/repo", name));

    /// <summary>
    /// A family is made of a key that is one - seven hexadecimal digits, in lower case - and of no other: its workers'
    /// names are read back by that spelling, so a family keyed any other way would keep workers nothing finds again.
    /// </summary>
    [Theory]
    [InlineData("357e24c", true)]
    [InlineData("0000000", true)]
    [InlineData("357E24C", false)]
    [InlineData("357e24", false)]
    [InlineData("357e24cc", false)]
    [InlineData("357e24g", false)]
    [InlineData("x86_64-gcc-debug", false)]
    [InlineData("", false)]
    public void AFamily_IsMadeOfAKeyThatIsOne(string key, bool made)
    {
        if (made)
        {
            var family = WorkerFamily.Of("/home/pi/repo", key, selfTest: true);

            Assert.Equal(("/home/pi/repo", key, true, key + "s"), (family.TreeRoot, family.Key, family.SelfTest, family.Name));
            Assert.Equal(family, WorkerFamily.Named("/home/pi/repo", family.Name));
        }
        else
        {
            Assert.Throws<ArgumentException>(() => WorkerFamily.Of("/home/pi/repo", key));
        }
    }

    /// <summary>
    /// A worker's name is its family's, a hyphen and its number, in digits alone and never a leading zero; a name ending
    /// any other way is no worker's, and neither is one whose family is spelt as none.
    /// </summary>
    [Theory]
    [InlineData("357e24cw-1", "357e24cw", 1)]
    [InlineData("357e24cs-12", "357e24cs", 12)]
    [InlineData("357e24cw-23", "357e24cw", 23)]
    [InlineData("357e24cw", null, null)]
    [InlineData("357e24cw-+1", null, null)]
    [InlineData("357e24cw- 1", null, null)]
    [InlineData("357e24cw-01", null, null)]
    [InlineData("357e24cw-0", null, null)]
    [InlineData("357e24cw-", null, null)]
    [InlineData("357e24cw-99999999999", null, null)]
    [InlineData("357e24c-1", null, null)]
    [InlineData("357e24cw-1-1", null, null)]
    [InlineData("x86_64-gcc-debug-1", null, null)]
    [InlineData("self-test-x86_64-gcc-debug-12", null, null)]
    [InlineData("-1", null, null)]
    [InlineData("1", null, null)]
    [InlineData("notes", null, null)]
    [InlineData("", null, null)]
    public void AWorkersName_IsItsFamilysAndItsNumber(string name, string? family, int? number)
    {
        Assert.Equal(family is null ? null : (family, number!.Value), MutationWorkers.Named(name));

        // Read beside a tree, it is the same worker, of the family of that tree.
        var beside = MutationWorkers.Named("/home/pi/repo", name);

        Assert.Equal(family is null, beside is null);
        Assert.Equal((family is null ? null : WorkerFamily.Named("/home/pi/repo", family), number), (beside?.Family, beside?.Number));
    }

    /// <summary>
    /// A key is spelt one way - seven hexadecimal digits, in lower case - so a copy's name is read back to its variant's
    /// key or to nothing: no longer or shorter run of digits, no capital, and no other letter is one.
    /// </summary>
    [Theory]
    [InlineData("357e24c", true)]
    [InlineData("0000000", true)]
    [InlineData("357e24", false)]
    [InlineData("357e24c0", false)]
    [InlineData("357E24C", false)]
    [InlineData("357e24g", false)]
    [InlineData("357e24-", false)]
    [InlineData("", false)]
    public void AKeyIsSpeltOneWay(string key, bool spelt)
        => Assert.Equal(spelt, VariantKey.IsCopyKey(key));

    /// <summary>
    /// What a line calls a worker, and how it says a sweep still running holds one, are the claims' own words: whatever
    /// removes the copies of a family says them as the family's claims do.
    /// </summary>
    [Fact]
    public void TheClaimsOnWorkers_SayWhatAWorkerIsCalled_AndHowOneIsSaidToBeHeld()
    {
        var harness = new HarnessFactory();
        var claims = MutationWorkers.CopyClaims(harness.FileSystem, harness.Output, harness.Identity);

        Assert.Equal((KeptCopy.Worker, "mutation worker"), (claims.Copy, KeptCopyLine.Called(claims.Copy)));
        Assert.Equal("a sweep still running holds it: pid 7, run r", claims.SaidHeld("pid 7, run r"));
        Assert.Equal(MutationWorkers.SaidHeld("pid 7, run r"), claims.SaidHeld("pid 7, run r"));
    }

    /// <summary>
    /// A sweep's lock is its workers' key, whole: a build holding the leg's tree and variant never meets it, and another
    /// sweep of the leg does, as does a clean of its workers.
    /// </summary>
    [Fact]
    public async Task ASweepsLock_NeverMeetsABuildOfTheLeg_AndRefusesAnotherSweep()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var runLock = new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord);
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var cancellationToken = TestContext.Current.CancellationToken;
        var tree = temp.Combine("tree");

        await using var build = await runLock.AcquireAsync(layout, PlacedLeg.BuildLock(HostId.Local, tree, Variant, RunId.New(), "build"), cancellationToken);

        var sweep = MutationWorkers.SweepLock(HostId.Local, tree, Variant, RunId.New(), "check-mutations");

        var first = await runLock.TryAcquireAsync(layout, sweep, cancellationToken);
        var second = await runLock.TryAcquireAsync(layout, MutationWorkers.SweepLock(HostId.Local, tree, Variant, RunId.New(), "check-mutations"), cancellationToken);

        await using (HeldLock.Of(first))
        {
            Assert.NotNull(first.Handle);
            Assert.Null(second.Handle);
            Assert.Contains(sweep.RunId.Value, second.HeldBy, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A claim on a worker records its owner beside the copy, in the slot - made where it is not there yet, as in a
    /// host's copy, which no sync gives one - and never makes the copy, which the sync that makes it would
    /// then refuse as a directory it did not make; a live sweep holding it refuses another, naming it.
    /// </summary>
    [Fact]
    public void AClaimOnAWorker_MakesNoCopy_AndALiveSweepHoldsItFromAnother()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var claims = new DirectoryClaims(harness.FileSystem, harness.Output, harness.Identity, MutationWorkers.Claims("check-mutations"));
        var worker = MutationWorkers.PathOf(temp.Combine("repo"), Variant, 1);
        var mine = RunId.New();

        var claim = claims.Claim(worker, mine, LockForce.Unoffered);
        var other = claims.Claim(worker, RunId.New(), LockForce.Unoffered);

        Assert.True(claim.Taken);
        Assert.False(Directory.Exists(worker));
        Assert.True(File.Exists(worker + MutationWorkers.ClaimSuffix));
        Assert.Equal(temp.Combine("repo", HarnessLayout.MutationsDirectoryName), Path.GetDirectoryName(worker + MutationWorkers.ClaimSuffix));
        Assert.False(other.Taken);
        Assert.Contains(mine.Value, other.HeldBy, StringComparison.Ordinal);

        claims.Release(worker, mine);

        Assert.False(File.Exists(worker + MutationWorkers.ClaimSuffix));
    }

    /// <summary>
    /// A worker a sweep on this machine died holding is released before it is claimed again, and said in a worker's terms
    /// - its copy may still hold a mutated site, which the next sync puts back; one a live sweep holds is left as it is.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AWorkerASweepDiedHolding_IsReleasedAndSaid_AndOneStillHeldIsLeft(bool copyKept)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var claims = new DirectoryClaims(harness.FileSystem, harness.Output, harness.Identity, MutationWorkers.Claims("check-mutations"));
        var dead = MutationWorkers.PathOf(temp.Combine("repo"), Variant, 1);
        var live = MutationWorkers.PathOf(temp.Combine("repo"), Variant, 2);

        if (copyKept)
        {
            Directory.CreateDirectory(dead);
        }

        WriteOwner(dead, int.MaxValue - 1, "a-process-that-has-gone");
        claims.Claim(live, RunId.New(), LockForce.Unoffered);

        var released = claims.ReleaseAbandoned(dead);
        var left = claims.ReleaseAbandoned(live);
        var said = harness.StandardError.ToString();

        Assert.Equal("20250101-120000-deadbeef", released?.RunId);
        Assert.Null(left);
        Assert.False(File.Exists(dead + MutationWorkers.ClaimSuffix));
        Assert.True(File.Exists(live + MutationWorkers.ClaimSuffix));
        Assert.Contains("check-mutations: WARN - An earlier run was abandoned", said, StringComparison.Ordinal);
        Assert.Contains(
            copyKept ? $"never gave up the mutation worker at '{dead}'" : $"never gave up '{dead}', which is gone",
            said,
            StringComparison.Ordinal);
        Assert.Contains("so a site it had mutated there may still be mutated, until the worker's copy is synced again", said, StringComparison.Ordinal);
        Assert.Contains("Its claim is released.", said, StringComparison.Ordinal);
        Assert.Null(claims.ReleaseAbandoned(temp.Combine("never-claimed")));
    }

    /// <summary>
    /// A retargeted project builds the targets it is given, witnessed by what they make, and is in every other way the
    /// project it was: each of its settings carried over, whatever settings a project gains.
    /// </summary>
    [Fact]
    public void ARetargetedProject_BuildsItsTargets_WitnessedByTheirOutputs_AndIsOtherwiseTheProject()
    {
        var project = WithEverySettingSet(new Dictionary<string, string> { ["FOO"] = "1" });

        var retargeted = project.Retargeted(["fixture"], ["bin/fixture"]);

        Assert.Equal(["fixture"], retargeted.Targets);
        Assert.Equal(["bin/fixture"], retargeted.BuildOutputs.Select(output => output.For("linux")));
        AssertCarriedOver(project, retargeted, nameof(ProjectConfig.Targets), nameof(ProjectConfig.BuildOutputs));
        Assert.Throws<ArgumentException>(() => project.Retargeted([], []));
    }

    /// <summary>
    /// A project every setting of which is one a new project does not hold: so a copy that left a setting behind shows
    /// it, and a project that gains a setting fails here until this sets it - never passed as carried over for holding,
    /// in the project and its copy alike, what every project starts with.
    /// </summary>
    private static ProjectConfig WithEverySettingSet(Dictionary<string, string> cacheVars)
    {
        var project = new ProjectConfig
        {
            Name = "app",
            Type = "cmake",
            Path = "native",
            Targets = ["all_tests"],
            BuildOutputs = [BuildOutput.Everywhere("bin/app")],
            Env = { ["CC"] = "gcc" },
            CacheVars = cacheVars,
            DefaultToolchain = { ["linux"] = "gcc" },
            RebuildableFormats = [".cpp"],
            Test = new TestConfig(),
        };
        var fresh = new ProjectConfig { Name = "fresh", Type = "none" };

        Assert.All(
            typeof(ProjectConfig).GetProperties(),
            property => Assert.False(
                Equals(property.GetValue(fresh), property.GetValue(project)) || property.GetValue(project) is System.Collections.ICollection { Count: 0 },
                $"ProjectConfig.{property.Name} is left as a new project holds it, so nothing here shows whether a copy of the project carries it over"));

        return project;
    }

    /// <summary>Each setting of <paramref name="project"/> but those <paramref name="changed"/> is its copy's too: the very value, not one like it.</summary>
    private static void AssertCarriedOver(ProjectConfig project, ProjectConfig copy, params string[] changed)
    {
        foreach (var property in typeof(ProjectConfig).GetProperties().Where(property => !changed.Contains(property.Name)))
        {
            if (property.PropertyType.IsValueType)
            {
                Assert.Equal(property.GetValue(project), property.GetValue(copy));
            }
            else
            {
                Assert.Same(property.GetValue(project), property.GetValue(copy));
            }
        }
    }

    /// <summary>
    /// A project configured with cache variables beneath its own is given each it sets itself as it sets it - its spelling
    /// and its value, whatever case one given beneath is in - and each other given, and is in every other way the project
    /// it was: each of its settings carried over, whatever settings a project gains.
    /// </summary>
    [Fact]
    public void CacheVarsBeneathAProjectsOwn_AreOutrankedByItsOwn_AndItIsOtherwiseTheProject()
    {
        var project = WithEverySettingSet(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["FetchContent_Source_Dir_Json"] = "/mine/json",
            ["FOO"] = "1",
        });

        var beneath = project.WithCacheVarsBeneath(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["FETCHCONTENT_SOURCE_DIR_JSON"] = "/build/_deps/json-src",
            ["FETCHCONTENT_SOURCE_DIR_GOOGLETEST"] = "/build/_deps/googletest-src",
        });

        Assert.Equal(
            [
                ("FETCHCONTENT_SOURCE_DIR_GOOGLETEST", "/build/_deps/googletest-src"),
                ("FetchContent_Source_Dir_Json", "/mine/json"),
                ("FOO", "1"),
            ],
            beneath.CacheVars.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase).Select(pair => (pair.Key, pair.Value)));
        Assert.Equal("1", beneath.CacheVars["foo"]);
        Assert.Equal([("FetchContent_Source_Dir_Json", "/mine/json"), ("FOO", "1")], project.CacheVars.Select(pair => (pair.Key, pair.Value)));

        AssertCarriedOver(project, beneath, nameof(ProjectConfig.CacheVars));
    }

    /// <summary>
    /// What a build of a leg's variant is expected to come to - by which a leg's build is placed and a sweep's workers are
    /// counted alike: its declared buildSpaceGiB, else what its own last build recorded, else the most any other tree's copy
    /// of the variant recorded there, naming whose - the first named of those that recorded the most - and nothing where
    /// none did.
    /// </summary>
    [Theory]
    [InlineData(4.5, 7L, 9L, 11L, 4831838208L, "as its buildSpaceGiB, 4.5, declares")]
    [InlineData(null, 7L, 9L, 11L, 7L, "what its last build there came to")]
    [InlineData(null, null, 9L, null, 9L, "what the main checkout's copy of the same variant came to there")]
    [InlineData(null, null, 9L, 11L, 11L, "what worktree o1/xa's copy of the same variant came to there")]
    [InlineData(null, null, null, 11L, 11L, "what worktree o1/xa's copy of the same variant came to there")]
    [InlineData(null, null, 11L, 11L, 11L, "what the main checkout's copy of the same variant came to there")]
    [InlineData(null, null, null, null, null, null)]
    public void ABuildsExpectedSize_IsDeclared_ElseItsOwnRecord_ElseTheLargestOtherCopys(
        double? declared,
        long? own,
        long? main,
        long? agent,
        long? bytes,
        string? source)
    {
        (long Bytes, string Source)? expected = bytes is { } some ? (some, source!) : null;

        Assert.Equal(
            expected,
            LegRoom.ExpectedBuildBytes(
                new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug", BuildSpaceGiB = declared },
                own,
                [(RepositoryTree.MainCheckout, main), ("worktree o1/xa", agent)]));
    }

    /// <summary>An owner file for <paramref name="worker"/> naming a process of this machine, as a sweep's claim records one.</summary>
    private static void WriteOwner(string worker, int processId, string processStamp)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(worker)!);
        File.WriteAllText(
            worker + MutationWorkers.ClaimSuffix,
            "{ \"machine\": \"" + Environment.MachineName + "\", \"processId\": " + processId.ToString(CultureInfo.InvariantCulture)
            + ", \"processStamp\": \"" + processStamp + "\", \"runId\": \"20250101-120000-deadbeef\""
            + ", \"takenUtc\": \"" + DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture) + "\" }");
    }
}
