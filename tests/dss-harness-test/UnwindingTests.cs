using System.Runtime.CompilerServices;
using DssHarness.Core;
using DssHarness.Core.Codebase;

namespace DssHarness.Tests;

/// <summary>What a work held is let go before what awaited it goes on (<see cref="Unwinding"/>), and where a graph's syncs and comparisons rest on it.</summary>
public sealed class UnwindingTests
{
    /// <summary>What an ended work held is not reachable by what goes on after it, whether it answers or fails; what never waited is told as it is.</summary>
    [Fact]
    public Task WhatAnEndedWorkHeld_IsLetGoBeforeWhatAwaitedItGoesOn() => AfterAnEndedWorkAsync();

    /// <summary>
    /// What a resolver's bind held - a compiler's compilations - is gone as the tree's generators are told, before it is linked,
    /// and so is a version's as a comparison's are; and what the sync itself held, each extract it bound among it, is gone as its
    /// caller goes on. Red where the link, or the caller, goes on inside the calls the bind or the sync ended in.
    /// </summary>
    [Fact]
    public Task WhatABindHeld_IsLetGoBeforeTheLink_AndWhatASyncHeldBeforeItsCallerGoesOn() => AfterABindAndASyncAsync();

    // Each goes on wherever what it awaited ended, as the product's own callers do: a test method goes on in the runner's context, on calls of its own.
    private static async Task AfterAnEndedWorkAsync()
    {
        var made = new List<WeakReference>();

        Assert.Equal(1, await HoldingAsync(made, fails: false).UnwoundAsync().ConfigureAwait(false));
        Assert.False(Alive(made[0]));

        var failed = await Assert.ThrowsAsync<InvalidOperationException>(() => HoldingAsync(made, fails: true).UnwoundAsync());
        Assert.Equal("it failed", failed.Message);

        var thread = Environment.CurrentManagedThreadId;
        Assert.Equal(2, await Task.FromResult(2).UnwoundAsync().ConfigureAwait(false));
        Assert.Equal(thread, Environment.CurrentManagedThreadId);
    }

    private static async Task AfterABindAndASyncAsync()
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        var resolver = new Holding(new ToyResolver([]));
        tree.Resolving(resolver);
        tree.Write("src/a.toy", "class A\n");
        tree.Write("src/b.toy", "class B\n");
        await tree.CommitAsync();

        await tree.Service.SyncAsync(tree.Request(), TestContext.Current.CancellationToken).ConfigureAwait(false);

        Assert.Equal([1], resolver.Told);
        Assert.Equal(0, resolver.LeftAfter);
        Assert.NotEmpty(resolver.Bound);
        Assert.DoesNotContain(resolver.Bound, Alive);

        resolver.Told.Clear();
        tree.Write("src/a.toy", "class A2\n");
        var file = Path.Combine(tree.Tree, "src", "a.toy");
        var blob = (await tree.RunGitAsync("rev-parse", "HEAD:src/a.toy")).Trim();
        var compared = await tree.Service.CompareAsync(
            tree.Request(),
            [new CodeFileSides("src/a.toy", new CodeFileSide.Blob(blob), new CodeFileSide.Bytes(file, DssHarness.Core.FileSystem.FileContentHash.Of(await File.ReadAllBytesAsync(file, TestContext.Current.CancellationToken))))],
            reach: true,
            TestContext.Current.CancellationToken).ConfigureAwait(false);

        Assert.Null(compared.Unheld);
        Assert.NotEmpty(resolver.Told);
        Assert.Equal(0, resolver.LeftAfter);
    }

    /// <summary>Whether what <paramref name="made"/> refers to is still reachable, everything that is not collected first.</summary>
    private static bool Alive(WeakReference made)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        return made.IsAlive;
    }

    private static async Task<int> HoldingAsync(List<WeakReference> made, bool fails)
    {
        var held = Big(made);
        await Task.Delay(1).ConfigureAwait(false);
        GC.KeepAlive(held);
        return fails ? throw new InvalidOperationException("it failed") : 1;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static byte[] Big(List<WeakReference> made)
    {
        var big = new byte[1 << 20];
        made.Add(new WeakReference(big));
        return big;
    }

    /// <summary>A resolver that binds as <paramref name="inner"/> does, holding what it made as it does and waiting once; at each telling of the generators it counts what it made that is still reachable.</summary>
    private sealed class Holding(ICodeGraphResolver inner) : ICodeGraphResolver
    {
        private readonly List<WeakReference> _made = [];

        /// <summary>How many binds had ended at each telling.</summary>
        public List<int> Told { get; } = [];

        /// <summary>How many of what those binds made were reachable at a telling, at its most.</summary>
        public int LeftAfter { get; private set; }

        /// <summary>Each extract it answered.</summary>
        public List<WeakReference> Bound { get; } = [];

        public string Language => inner.Language;

        public IResolverPreparationEntry? Preparation => inner.Preparation;

        public Task<CodeGraphJudgement> JudgeAsync(CodeGraphTree tree, CancellationToken cancellationToken = default) => inner.JudgeAsync(tree, cancellationToken);

        public async Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BindAsync(CodeGraphResolveRequest request, CancellationToken cancellationToken = default)
        {
            var held = Big(_made);
            await Task.Delay(1, cancellationToken).ConfigureAwait(false);
            var bound = await inner.BindAsync(request, cancellationToken).ConfigureAwait(false);
            Bound.AddRange(bound.Values.Select(file => new WeakReference(file.Extract)));
            GC.KeepAlive(held);
            return bound;
        }

        public async Task<IReadOnlyDictionary<string, FileExtract>> BindVersionAsync(CodeGraphVersion version, CancellationToken cancellationToken = default)
        {
            var held = Big(_made);
            await Task.Delay(1, cancellationToken).ConfigureAwait(false);
            var bound = await inner.BindVersionAsync(version, cancellationToken).ConfigureAwait(false);
            GC.KeepAlive(held);
            return bound;
        }

        public bool TellsOfGenerators(CodeGraphFile file) => true;

        public Task<CodeGraphGenerated> GeneratingAsync(CodeGraphGenerating request, CancellationToken cancellationToken = default)
        {
            Told.Add(_made.Count);
            LeftAfter = Math.Max(LeftAfter, _made.Count(Alive));
            return inner.GeneratingAsync(request, cancellationToken);
        }
    }
}
